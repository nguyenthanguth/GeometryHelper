using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using GeometryHelper.Dxf;

namespace GeometryHelper.Dwg
{
    /// <content>
    /// What a damaged file lost and the drawing cannot do without, made before it is written as DXF: the control objects of
    /// the tables, model space and paper space, the BLOCK and ENDBLK of a block, the named object dictionary. What can be
    /// mended in the DXF is left to the repair of a DXF (<see cref="Dxf.DxfDatabase.Recover(string, out Dxf.DxfRepairReport)"/>).
    /// </content>
    internal sealed partial class DwgTranscoder
    {
        // Every object left out: its handle (0 where it has none to tell), its kind and what was wrong with it.
        private readonly List<(ulong Handle, string Name, string Fault)> _leftOut = new List<(ulong, string, string)>();

        // The extension dictionaries named by what was read, and not in the file.
        private readonly List<ulong> _lostDictionaries = new List<ulong>();

        // What is told of the file where it is a damaged one, mended before it is written; null for a sound one.
        private DwgSalvage _salvage;

        /// <summary>A damaged file on its way to DXF: what is found wrong is told to the log it carries.</summary>
        internal sealed class DwgSalvaged
        {
            public DwgSalvaged(DwgSalvage log) => Log = log;

            public DwgSalvage Log { get; }

            public void Mend(DwgTranscoder transcoder) => transcoder.Mend(Log);

            public void Take(DwgTranscoder transcoder)
            {
                transcoder._leftOut.Sort((a, b) => a.Handle.CompareTo(b.Handle));

                foreach ((ulong handle, string name, string fault) in transcoder._leftOut)
                {
                    Log.LostObject(handle, name, fault ?? "what it belongs to is lost.");
                }

                transcoder.SayEntitiesMissed(Log);
            }
        }

        /// <summary>
        /// The DXF of the parts of a file for its recovery: of a damaged one, what is found told to <paramref name="log"/>;
        /// where that is null, of a sound one.
        /// </summary>
        internal static byte[] Recovered(
            DwgContainer container,
            DwgSalvage log,
            CancellationToken stop,
            out int length,
            out Dxf.DxfColor currentColor,
            out HashSet<ulong> skippedHandles,
            out List<DwgRawObject> rawObjects,
            out IReadOnlyDictionary<string, int> brokenObjects,
            out int isolines,
            out Dictionary<ulong, DwgMTextSize> textSizes,
            IList<string> supportFolders
        ) =>
            Transcode(
                    container,
                    supportFolders,
                    null,
                    stop,
                    out currentColor,
                    out skippedHandles,
                    out rawObjects,
                    out brokenObjects,
                    out isolines,
                    out textSizes,
                    true,
                    log == null ? null : new DwgSalvaged(log)
                )
                .Take(out length);

        private void Mend(DwgSalvage log)
        {
            _salvage = log;
            ulong next = 0;
            var records = new Dictionary<string, List<DwgObject>>(StringComparer.Ordinal);

            foreach (DwgObject one in _objects)
            {
                if (one.Decoded && one.IsTableRecord)
                {
                    if (!records.TryGetValue(one.Name, out List<DwgObject> ofTable))
                    {
                        records[one.Name] = ofTable = new List<DwgObject>();
                    }

                    ofTable.Add(one);
                }
            }

            MendTables(records, ref next, log);
            records.TryGetValue("BLOCK_RECORD", out List<DwgObject> blocks);
            blocks = blocks ?? new List<DwgObject>();
            DwgObject model = MendSpace("_MODELSPACE", "*Model_Space", blocks, ref next, log);
            DwgObject paper = MendSpace("_PAPERSPACE", "*Paper_Space", blocks, ref next, log);
            MendSheets(blocks, ref next, log);
            MendBlocks(blocks, model, paper, ref next, log);
            MendDictionary(ref next, log);
            ListLayoutsAgain(ref next, log);
            MendCurrentDimensionStyle(records);
            MendReferences(log);
            MendOrphans();
            _header.Set("HANDSEED", Math.Max(_header.Handle("HANDSEED"), Highest() + 1));
        }

        // What a damaged file left of the data of a dynamic block or of constraints that lean on each other, left out whole
        // with the part of it that is lost: named, as nothing else would say the block is an ordinary one now. Only what
        // leans on a loss is named: of a sound drawing some is left out too, or kept as it is (the history of a solid).
        private void SayLeftOutWithWhatIsLost(HashSet<ulong> dropped)
        {
            if (_salvage == null)
            {
                return;
            }

            var lost = new HashSet<ulong>(Told(_salvage));
            lost.UnionWith(_leftOut.ConvertAll(one => one.Handle));

            bool Lost(object target) =>
                target is ulong at && at != 0 && (lost.Contains(at) || !_byHandle.ContainsKey(at));

            var waiting = new List<ulong>(dropped);
            waiting.Sort();
            bool more = true;

            while (more)
            {
                more = false;

                foreach (ulong handle in waiting)
                {
                    DwgObject one = lost.Contains(handle) ? null : Find(handle);

                    if (
                        one != null
                        && (
                            Lost(one.Owner)
                            || one.Body.Exists(group => (group.Code == 330 || group.Code == 360) && Lost(group.Value))
                        )
                    )
                    {
                        lost.Add(handle);
                        _leftOut.Add((handle, one.Name, "the dynamic or constraint data it is part of is not whole."));
                        more = true;
                    }
                }
            }
        }

        // The handles the log has named already.
        private static IEnumerable<ulong> Told(DwgSalvage log)
        {
            foreach (DxfRepair one in log.Repairs)
            {
                if (one.Handle != null)
                {
                    yield return ulong.Parse(one.Handle, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                }
            }
        }

        // A block of paper space whose layout is lost, which the recovery makes anew: its viewports are numbered in the order
        // of their handles, the one that shows the paper first. Without a viewport numbered 1 AutoCAD makes one of its own.
        private void NumberViewportsOfLostLayouts(ulong active)
        {
            if (_salvage == null)
            {
                return;
            }

            var laidOut = new HashSet<ulong>();

            foreach (DwgObject one in _objects)
            {
                if (one.Decoded && one.Name == "LAYOUT")
                {
                    laidOut.Add(Owned330(one));
                }
            }

            foreach (DwgObject block in _objects)
            {
                if (
                    !IsBlockRecord(block)
                    || laidOut.Contains(block.Handle)
                    || !RecordNameOf(block).StartsWith("*Paper_Space", StringComparison.OrdinalIgnoreCase)
                )
                {
                    continue;
                }

                List<DwgObject> order = _objects.FindAll(one =>
                    one.Type == 0x22 && one.Decoded && InBlock(one, block.Handle, active)
                );
                order.Sort((a, b) => a.Handle.CompareTo(b.Handle));
                PutThePaperFirst(order);
                Assign(order);
            }
        }

        // What names a record or an object that is lost: AutoCAD refuses a drawing, or its AUDIT finds errors in it, where
        // such a name stands. The name is taken out; an entity that cannot be drawn without what is lost is left out.
        // A record of data or a dictionary whose owner is lost and that no dictionary lists is left out and named, as AutoCAD
        // 2021 leaves out an object whose owner is not in the file when it opens a drawing: kept, it names an owner that no
        // record has, which Audit counts. What it owned goes with it.
        private void MendOrphans()
        {
            var gone = new HashSet<ulong>(_leftOut.ConvertAll(one => one.Handle));
            bool more = true;

            while (more)
            {
                more = false;

                // Listed by a dictionary that stays: one left out in the pass before lists nothing any more.
                var listed = new HashSet<ulong>();

                foreach (DwgObject one in _objects)
                {
                    if (one.Decoded && (one.Name == "DICTIONARY" || one.Name == "ACDBDICTIONARYWDFLT"))
                    {
                        foreach (DwgGroup group in one.Body)
                        {
                            if ((group.Code == 350 || group.Code == 360) && group.Value is ulong target)
                            {
                                listed.Add(target);
                            }
                        }
                    }
                }

                foreach (DwgObject one in _objects)
                {
                    if (
                        one.Decoded
                        && (one.Name == "XRECORD" || one.Name == "DICTIONARY")
                        && one.Owner != 0
                        && (Find(one.Owner) == null || gone.Contains(one.Owner))
                        && !listed.Contains(one.Handle)
                    )
                    {
                        one.Decoded = false;
                        one.Raw = null;
                        gone.Add(one.Handle);
                        _leftOut.Add((one.Handle, one.Name, null));
                        more = true;
                    }
                }
            }
        }

        private void MendReferences(DwgSalvage log)
        {
            var lost = new List<(DwgObject, string)>();
            int applications = 0;
            int materials = 0;
            int plotStyles = 0;
            var unnamed = new SortedDictionary<(string What, ulong Handle), int>();

            foreach (DwgObject one in _objects)
            {
                if (!one.Decoded)
                {
                    continue;
                }

                if (one.XDictionary != 0 && Find(one.XDictionary) == null)
                {
                    _lostDictionaries.Add(one.XDictionary);
                    one.XDictionary = 0;
                }

                if (one.XDataIfAny != null)
                {
                    applications += DropLostApplications(one.XData);
                }

                if (one.Name == "LAYER" && one.IsTableRecord)
                {
                    // A material and a plot style are objects of classes: with the classes lost they are not the drawing's.
                    one.Body.RemoveAll(group =>
                    {
                        if (!(group.Value is ulong target) || group.Code != 347 && group.Code != 390)
                        {
                            return false;
                        }

                        bool gone = Find(target)?.Name != (group.Code == 347 ? "MATERIAL" : "ACDBPLACEHOLDER");
                        materials += gone && group.Code == 347 && target != 0 ? 1 : 0;
                        plotStyles += gone && group.Code == 390 && target != 0 ? 1 : 0;
                        return gone;
                    });
                }

                string why = one.IsEntity ? CannotStand(one) : null;

                if (why != null)
                {
                    lost.Add((one, why));
                }
                else
                {
                    CountLostLooks(one, unnamed);
                }
            }

            foreach (KeyValuePair<(string What, ulong Handle), int> looks in unnamed)
            {
                SayLostLooks(looks.Key.What, looks.Key.Handle, looks.Value, log);
            }

            foreach ((DwgObject one, string why) in lost)
            {
                CountBroken(one.Name, one.Handle, new FormatException(why));
                one.Decoded = false;
                _byHandle.Remove(one.Handle);
            }

            SayLayersWithout("material", materials, log);
            SayLayersWithout("plot style", plotStyles, log);

            if (applications > 0)
            {
                log.Lost(
                    "Extended data of "
                        + applications.ToString(CultureInfo.InvariantCulture)
                        + " lost applications was left out."
                );
            }
        }

        // The layer, linetype and styles an entity or a layer names whose records are lost: it is written with the usual ones,
        // which changes how it looks, and no audit of the DXF can know.
        private void CountLostLooks(DwgObject one, SortedDictionary<(string What, ulong Handle), int> lost)
        {
            void Count(string what, ulong handle)
            {
                if (handle != 0 && NameOf(handle) == null)
                {
                    lost.TryGetValue((what, handle), out int count);
                    lost[(what, handle)] = count + 1;
                }
            }

            if (one.IsEntity)
            {
                Count("layer", one.Layer);
            }
            else if (one.Name != "LAYER" || !one.IsTableRecord)
            {
                return;
            }

            foreach (List<DwgGroup> groups in new[] { one.CommonIfAny, one.BodyIfAny })
            {
                foreach (DwgGroup group in groups ?? new List<DwgGroup>())
                {
                    // The names an entity or a layer gives by code: its linetype, text style and dimension style.
                    if (group.Value is DwgName name && (group.Code == 6 || group.Code == 7 || group.Code == 3))
                    {
                        Count(
                            group.Code == 6 ? "linetype"
                                : group.Code == 7 ? "text style"
                                : "dimension style",
                            name.Handle
                        );
                    }
                }
            }
        }

        private static void SayLostLooks(string what, ulong handle, int count, DwgSalvage log)
        {
            string usual =
                what == "layer" ? "the layer 0"
                : what == "linetype" ? "the usual linetype"
                : "Standard";
            log.Lost(
                "The "
                    + what
                    + " "
                    + handle.ToString("X", CultureInfo.InvariantCulture)
                    + " is lost; "
                    + (
                        count == 1
                            ? "the one object that had it has "
                            : "the " + count.ToString(CultureInfo.InvariantCulture) + " objects that had it have "
                    )
                    + usual
                    + " instead."
            );
        }

        private static void SayLayersWithout(string what, int count, DwgSalvage log)
        {
            if (count > 0)
            {
                log.Lost(
                    "The "
                        + what
                        + " of "
                        + (count == 1 ? "1 layer" : count.ToString(CultureInfo.InvariantCulture) + " layers")
                        + " is lost; "
                        + (count == 1 ? "it has" : "they have")
                        + " none of "
                        + (count == 1 ? "its" : "their")
                        + " own now."
                );
            }
        }

        private int DropLostApplications(List<DwgGroup> data)
        {
            int dropped = 0;
            bool keeping = true;
            data.RemoveAll(group =>
            {
                if (group.Code == 1001 && group.Value is DwgName application)
                {
                    keeping = NameOf(application.Handle) != null;
                    dropped += keeping ? 0 : 1;
                }

                return !keeping;
            });
            return dropped;
        }

        // Why an entity that was read cannot be drawn without what is lost of the drawing; null where it can.
        private string CannotStand(DwgObject one)
        {
            if (one.BodyIfAny == null)
            {
                return null;
            }

            switch (one.Name)
            {
                case "INSERT":
                case "DIMENSION":
                    foreach (DwgGroup group in one.Body)
                    {
                        if (group.Code == 2 && group.Value is DwgName block && !IsBlockRecord(Find(block.Handle)))
                        {
                            return "its block is lost.";
                        }
                    }

                    return null;
                case "MLINE":
                case "MULTILEADER":
                    foreach (DwgGroup group in one.Body)
                    {
                        if (group.Code == 340)
                        {
                            return group.Value is ulong style && Find(style) == null ? "its style is lost." : null;
                        }
                    }

                    return null;
                case "POLYLINE":
                    return IsShortOfVertices(one) ? "its vertices are lost." : null;
                default:
                    return null;
            }
        }

        // A polyline of no vertex is none, and a mesh says how many it has, which AUDIT holds it to.
        private bool IsShortOfVertices(DwgObject mesh)
        {
            bool grid = false;
            bool faces = false;
            int first = 0;
            int second = 0;

            foreach (DwgGroup group in mesh.Body)
            {
                if (group.Code == 100 && group.Value is string subclass)
                {
                    grid |= subclass == "AcDbPolygonMesh";
                    faces |= subclass == "AcDbPolyFaceMesh";
                }
                else if (group.Code == 71 || group.Code == 72)
                {
                    int value = Convert.ToInt32(group.Value, CultureInfo.InvariantCulture);
                    first = group.Code == 71 ? value : first;
                    second = group.Code == 72 ? value : second;
                }
            }

            int found = 0;

            foreach (ulong handle in OrderOf(mesh.Handle))
            {
                DwgObject vertex = Find(handle);
                found += vertex != null && vertex.Decoded && vertex.Name == "VERTEX" ? 1 : 0;
            }

            return found == 0
                || found
                    < (
                        grid ? (long)first * second
                        : faces ? (long)first + second
                        : 1
                    );
        }

        // The entities a block, an insert or a polyline names that the file no longer holds anywhere, where the object map
        // that named them is lost with them: what names them is all that tells they were there.
        private void SayEntitiesMissed(DwgSalvage log)
        {
            var missed = new SortedSet<ulong>();
            var lasts = new HashSet<ulong>();

            void Expect(ulong handle)
            {
                if (handle != 0 && !_byHandle.ContainsKey(handle))
                {
                    missed.Add(handle);
                }
            }

            foreach (ulong handle in _lostDictionaries)
            {
                Expect(handle);
            }

            foreach (DwgObject one in _objects)
            {
                if (!one.Decoded)
                {
                    continue;
                }

                lasts.Add(one.Last);
                Expect(one.First);
                Expect(one.Last);

                foreach (ulong handle in one.Owned ?? new List<ulong>())
                {
                    Expect(handle);
                }
            }

            // Before AutoCAD 2004 each entity names the next; the last of a block names none that is there.
            foreach (DwgObject one in _objects)
            {
                if (_version < 1018 && one.Decoded && one.IsEntity && !lasts.Contains(one.Handle))
                {
                    if (one.EntityMode != 0 || IsBlockRecord(Find(one.Owner)))
                    {
                        Expect(one.Next);
                    }
                }
            }

            missed.ExceptWith(Told(log));

            foreach (ulong handle in missed)
            {
                log.LostObject(handle, null, "it could not be found in the file.");
            }
        }

        private ulong Highest()
        {
            ulong highest = 0;

            foreach (DwgObject one in _objects)
            {
                highest = Math.Max(highest, one.Handle);
            }

            return highest;
        }

        private DwgObject Made(DwgObject one, ref ulong next)
        {
            if (next == 0)
            {
                next = Highest() + 1;
            }

            one.Handle = NextFreeHandle(ref next);
            one.Decoded = true;
            _objects.Add(one);
            _byHandle[one.Handle] = one;
            return one;
        }

        private void MendTables(Dictionary<string, List<DwgObject>> records, ref ulong next, DwgSalvage log)
        {
            foreach (string[] table in Tables)
            {
                DwgObject control = Find(_header.Handle(table[1]));

                if (control == null || !control.Decoded || !control.IsControl || control.Name != table[0])
                {
                    control = _objects.Find(one => one.Decoded && one.IsControl && one.Name == table[0]);
                }

                if (control == null)
                {
                    control = Made(new DwgObject { Name = table[0], IsControl = true }, ref next);

                    // The head of the table of dimension styles has a subclass of its own, which AutoCAD asks for.
                    if (table[0] == "DIMSTYLE")
                    {
                        control.Body.Add(new DwgGroup(100, "AcDbDimStyleTable"));
                        control.Body.Add(DwgGroup.Whole(71, 0));
                    }

                    log.Rebuilt("The " + table[0] + " table was lost and was made anew from the records found.");
                }

                records.TryGetValue(table[0], out List<DwgObject> found);
                var listed = new HashSet<ulong>(control.Entries);

                foreach (DwgObject one in found ?? new List<DwgObject>())
                {
                    if (!listed.Contains(one.Handle))
                    {
                        control.Entries.Add(one.Handle);
                    }
                }

                _header.Set(table[1], control.Handle);
            }
        }

        private string RecordNameOf(DwgObject one) =>
            one.RecordName == null ? string.Empty : Latin1.GetString(one.RecordName);

        private bool IsBlockRecord(DwgObject one) =>
            one != null && one.Decoded && one.IsTableRecord && one.BlockBody != null;

        private DwgObject MendSpace(
            string variable,
            string name,
            List<DwgObject> blocks,
            ref ulong next,
            DwgSalvage log
        )
        {
            ulong named = _header.Handle(variable);
            DwgObject space = Find(named);

            // Every block of paper space is *Paper_Space in a DWG: where the header says which record was the current one and
            // that record is lost, another of the name is another sheet's. Where the header is lost, its BLOCK tells the
            // current one, which paper space itself holds.
            if (!IsBlockRecord(space) && (named == 0 || variable == "_MODELSPACE"))
            {
                List<DwgObject> found = blocks.FindAll(one =>
                    string.Equals(RecordNameOf(one), name, StringComparison.OrdinalIgnoreCase)
                );
                space = found.Find(one => Find(one.BlockEntity)?.EntityMode != 0)
                    ?? (found.Count > 0 ? found[0] : null);
            }
            else if (!IsBlockRecord(space))
            {
                space = null;
            }

            space = space ?? MakeSpace(named, name, blocks, ref next, log);
            _header.Set(variable, space.Handle);
            return space;
        }

        private DwgObject MakeSpace(ulong named, string name, List<DwgObject> blocks, ref ulong next, DwgSalvage log)
        {
            byte[] written = Encoding.ASCII.GetBytes(name);
            var space = new DwgObject
            {
                Name = "BLOCK_RECORD",
                IsTableRecord = true,
                RecordName = written,
                BlockBody = new List<DwgGroup>
                {
                    new DwgGroup(2, written),
                    new DwgGroup(70, 0),
                    new DwgGroup(10, 0.0),
                    new DwgGroup(20, 0.0),
                    new DwgGroup(30, 0.0),
                    new DwgGroup(3, written),
                    new DwgGroup(1, new byte[0]),
                },
            };
            space.Body.Add(new DwgGroup(100, "AcDbBlockTableRecord"));
            space.Body.Add(new DwgGroup(2, written));

            // Under the handle it had, where nothing stands there: its layout and its entities name it still.
            if (named != 0 && !_byHandle.ContainsKey(named))
            {
                space.Handle = named;
                space.Decoded = true;
                _objects.Add(space);
                _byHandle[named] = space;
            }
            else
            {
                Made(space, ref next);
            }

            Find(_header.Handle("_BLOCKS"))?.Entries.Add(space.Handle);
            blocks.Add(space);
            log.Rebuilt("The block record " + name + " was lost and was made anew, so that its entities show.");
            return space;
        }

        // A sheet other than the current one whose block record is lost, its layout naming it: made anew under its handle.
        private void MendSheets(List<DwgObject> blocks, ref ulong next, DwgSalvage log)
        {
            List<ulong> lost = _objects
                .FindAll(one => one.Decoded && one.Name == "LAYOUT")
                .ConvertAll(Owned330)
                .FindAll(handle => handle != 0 && !_byHandle.ContainsKey(handle));
            lost.Sort();

            foreach (ulong handle in lost)
            {
                if (!_byHandle.ContainsKey(handle))
                {
                    MakeSpace(handle, "*Paper_Space", blocks, ref next, log);
                }
            }
        }

        private void MendBlocks(
            List<DwgObject> blocks,
            DwgObject model,
            DwgObject paper,
            ref ulong next,
            DwgSalvage log
        )
        {
            DwgObject zero = _objects.Find(one => one.Decoded && one.Name == "LAYER" && RecordNameOf(one) == "0");

            // The entities of each block that says nothing of them any more, in the order of their handles.
            var owned = new Dictionary<ulong, List<ulong>>();

            foreach (DwgObject one in _objects)
            {
                if (!one.IsEntity || !one.Decoded || one.Type == 0x04 || one.Type == 0x05 || one.Type == 0x06)
                {
                    continue;
                }

                ulong owner =
                    one.EntityMode == 2 ? model.Handle
                    : one.EntityMode == 1 ? paper.Handle
                    : one.Owner;

                if (!owned.TryGetValue(owner, out List<ulong> list))
                {
                    owned[owner] = list = new List<ulong>();
                }

                list.Add(one.Handle);
            }

            foreach (DwgObject block in blocks)
            {
                foreach ((int type, string name) in new[] { (4, "BLOCK"), (5, "ENDBLK") })
                {
                    DwgObject end = Find(type == 4 ? block.BlockEntity : block.EndBlock);

                    if (end != null && end.Decoded && end.Name == name)
                    {
                        continue;
                    }

                    end = Made(
                        new DwgObject
                        {
                            Type = type,
                            Name = name,
                            IsEntity = true,
                            Owner = block.Handle,
                            Layer = zero?.Handle ?? 0,
                        },
                        ref next
                    );

                    if (type == 5)
                    {
                        end.Body.Add(new DwgGroup(100, "AcDbBlockEnd"));
                    }

                    if (type == 4)
                    {
                        block.BlockEntity = end.Handle;
                    }
                    else
                    {
                        block.EndBlock = end.Handle;
                    }

                    log.Rebuilt(
                        "The " + name + " of the block " + RecordNameOf(block) + " was lost and was made anew."
                    );
                }

                if (!owned.TryGetValue(block.Handle, out List<ulong> entities))
                {
                    continue;
                }

                if (block.Owned != null)
                {
                    var listed = new HashSet<ulong>(block.Owned);
                    block.Owned.AddRange(entities.FindAll(handle => !listed.Contains(handle)));
                }
                else if (block.First == 0 && block.Last == 0)
                {
                    block.Owned = entities;
                }
            }
        }

        // The named object dictionary, without which layouts, groups and styles of a drawing are not found.
        private void MendDictionary(ref ulong next, DwgSalvage log)
        {
            DwgObject root = Find(_header.Handle("_NAMEDOBJECTS"));

            if (root != null && root.Decoded && root.Name == "DICTIONARY")
            {
                return;
            }

            root = _objects.Find(one => one.Decoded && one.Name == "DICTIONARY" && one.Owner == 0);

            if (root == null)
            {
                root = new DwgObject { Name = "DICTIONARY" };
                root.Body.Add(new DwgGroup(100, "AcDbDictionary"));
                root.Body.Add(new DwgGroup(281, 1));
                Made(root, ref next);
                var named = new SortedDictionary<string, DwgObject>(StringComparer.Ordinal);

                // Each dictionary that stood under the lost one, known by what it lists.
                foreach (DwgObject one in _objects)
                {
                    if (!one.Decoded || one.Name != "DICTIONARY" || one == root || Find(one.Owner) != null)
                    {
                        continue;
                    }

                    foreach (DwgGroup group in one.Body)
                    {
                        string name =
                            (group.Code == 350 || group.Code == 360) && group.Value is ulong target
                                ? DictionaryOf(Find(target)?.Name)
                                : null;

                        if (name != null)
                        {
                            if (!named.ContainsKey(name))
                            {
                                named.Add(name, one);
                            }

                            break;
                        }
                    }
                }

                foreach (KeyValuePair<string, DwgObject> entry in named)
                {
                    root.Body.Add(new DwgGroup(3, Encoding.ASCII.GetBytes(entry.Key)));
                    root.Body.Add(new DwgGroup(350, entry.Value.Handle));
                    entry.Value.Owner = root.Handle;
                }

                log.Rebuilt("The named object dictionary was lost and was made anew from the dictionaries found.");
            }

            _header.Set("_NAMEDOBJECTS", root.Handle);
        }

        // The layouts that stand in the file and no dictionary lists, their own lost: listed again under their names.
        private void ListLayoutsAgain(ref ulong next, DwgSalvage log)
        {
            var listed = new HashSet<ulong>();

            foreach (DwgObject one in _objects)
            {
                if (one.Decoded && one.Name == "DICTIONARY")
                {
                    foreach (DwgGroup group in one.Body)
                    {
                        if (group.Value is ulong target)
                        {
                            listed.Add(target);
                        }
                    }
                }
            }

            List<DwgObject> unlisted = _objects.FindAll(one =>
                one.Decoded && one.Name == "LAYOUT" && !listed.Contains(one.Handle)
            );
            DwgObject root = Find(_header.Handle("_NAMEDOBJECTS"));

            if (unlisted.Count == 0 || root == null)
            {
                return;
            }

            DwgObject layouts = null;

            for (int i = 0; i + 1 < root.Body.Count; i++)
            {
                if (
                    root.Body[i].Code == 3
                    && root.Body[i].Value is byte[] key
                    && Latin1.GetString(key) == "ACAD_LAYOUT"
                    && root.Body[i + 1].Value is ulong at
                )
                {
                    layouts = Find(at);

                    if (layouts == null || !layouts.Decoded)
                    {
                        root.Body.RemoveRange(i, 2);
                        layouts = null;
                    }

                    break;
                }
            }

            if (layouts == null)
            {
                layouts = new DwgObject { Name = "DICTIONARY", Owner = root.Handle };
                layouts.Body.Add(new DwgGroup(100, "AcDbDictionary"));
                layouts.Body.Add(new DwgGroup(281, 1));
                Made(layouts, ref next);
                root.Body.Add(new DwgGroup(3, Encoding.ASCII.GetBytes("ACAD_LAYOUT")));
                root.Body.Add(new DwgGroup(350, layouts.Handle));
            }

            unlisted.Sort((a, b) => a.Handle.CompareTo(b.Handle));

            foreach (DwgObject one in unlisted)
            {
                layouts.Body.Add(new DwgGroup(3, one.RecordName));
                layouts.Body.Add(new DwgGroup(350, one.Handle));
                one.Owner = layouts.Handle;
            }

            log.Rebuilt("The dictionary of the layouts was lost; the layouts found were listed again.");
        }

        private static string DictionaryOf(string kind)
        {
            switch (kind)
            {
                case "LAYOUT":
                    return "ACAD_LAYOUT";
                case "GROUP":
                    return "ACAD_GROUP";
                case "MLINESTYLE":
                    return "ACAD_MLINESTYLE";
                case "MLEADERSTYLE":
                    return "ACAD_MLEADERSTYLE";
                case "TABLESTYLE":
                    return "ACAD_TABLESTYLE";
                case "MATERIAL":
                    return "ACAD_MATERIAL";
                case "VISUALSTYLE":
                    return "ACAD_VISUALSTYLE";
                case "SCALE":
                    return "ACAD_SCALELIST";
                case "PLOTSETTINGS":
                    return "ACAD_PLOTSETTINGS";
                default:
                    return null;
            }
        }

        // A current dimension style that is lost: Standard. A lost current layer, text style or linetype is written by the
        // usual name as it is (NameWhereNoneIsNamed), which a dimension style has not.
        private void MendCurrentDimensionStyle(Dictionary<string, List<DwgObject>> records)
        {
            DwgObject current = Find(_header.Handle("DIMSTYLE"));

            if (current?.Name == "DIMSTYLE" || !records.TryGetValue("DIMSTYLE", out List<DwgObject> found))
            {
                return;
            }

            DwgObject standard = found.Find(one =>
                string.Equals(RecordNameOf(one), "Standard", StringComparison.OrdinalIgnoreCase)
            );

            if (standard != null)
            {
                _header.Set("DIMSTYLE", standard.Handle);
            }
        }
    }
}
