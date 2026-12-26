using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;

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
            MendBlocks(blocks, model, paper, ref next, log);
            MendDictionary(ref next, log);
            MendCurrent("CLAYER", "LAYER", "0", records);
            MendCurrent("TEXTSTYLE", "STYLE", "Standard", records);
            MendCurrent("DIMSTYLE", "DIMSTYLE", "Standard", records);
            MendCurrent("CELTYPE", "LTYPE", "ByLayer", records);
            MendReferences(log);
            _header.Set("HANDSEED", Math.Max(_header.Handle("HANDSEED"), Highest() + 1));
        }

        // What names a record or an object that is lost: AutoCAD refuses a drawing, or its AUDIT finds errors in it, where
        // such a name stands. The name is taken out; an entity that cannot be drawn without what is lost is left out.
        private void MendReferences(DwgSalvage log)
        {
            var lost = new List<(DwgObject, string)>();
            int applications = 0;

            foreach (DwgObject one in _objects)
            {
                if (!one.Decoded)
                {
                    continue;
                }

                if (one.XDictionary != 0 && Find(one.XDictionary) == null)
                {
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
                        group.Value is ulong target
                        && (
                            group.Code == 347 && Find(target)?.Name != "MATERIAL"
                            || group.Code == 390 && Find(target)?.Name != "ACDBPLACEHOLDER"
                        )
                    );
                }

                string why = one.IsEntity ? CannotStand(one) : null;

                if (why != null)
                {
                    lost.Add((one, why));
                }
            }

            foreach ((DwgObject one, string why) in lost)
            {
                CountBroken(one.Name, one.Handle, new FormatException(why));
                one.Decoded = false;
                _byHandle.Remove(one.Handle);
            }

            if (applications > 0)
            {
                log.Lost(
                    "Extended data of "
                        + applications.ToString(CultureInfo.InvariantCulture)
                        + " lost applications was left out."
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
            DwgObject space = Find(_header.Handle(variable));

            if (!IsBlockRecord(space))
            {
                space = blocks.Find(one => string.Equals(RecordNameOf(one), name, StringComparison.OrdinalIgnoreCase));
            }

            if (space == null)
            {
                byte[] written = Encoding.ASCII.GetBytes(name);
                space = new DwgObject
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
                Made(space, ref next);
                Find(_header.Handle("_BLOCKS"))?.Entries.Add(space.Handle);
                blocks.Add(space);
                log.Rebuilt("The block record " + name + " was lost and was made anew, so that its entities show.");
            }

            _header.Set(variable, space.Handle);
            return space;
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
                    root.Body.Add(new DwgGroup(3, entry.Key));
                    root.Body.Add(new DwgGroup(350, entry.Value.Handle));
                    entry.Value.Owner = root.Handle;
                }

                log.Rebuilt("The named object dictionary was lost and was made anew from the dictionaries found.");
            }

            _header.Set("_NAMEDOBJECTS", root.Handle);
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

        private void MendCurrent(
            string variable,
            string table,
            string name,
            Dictionary<string, List<DwgObject>> records
        )
        {
            DwgObject current = Find(_header.Handle(variable));

            if ((current != null && current.Name == table) || !records.TryGetValue(table, out List<DwgObject> found))
            {
                return;
            }

            DwgObject named = found.Find(one =>
                string.Equals(RecordNameOf(one), name, StringComparison.OrdinalIgnoreCase)
            );

            if (named != null)
            {
                _header.Set(variable, named.Handle);
            }
        }
    }
}
