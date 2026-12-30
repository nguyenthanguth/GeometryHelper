using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;

namespace GeometryHelper.Dxf
{
    public sealed partial class DxfDatabase
    {
        private static bool LacksSheetViewport(DxfLayout layout)
        {
            if (layout.ModelType || layout.BlockTableRecord == null)
            {
                return false;
            }

            IReadOnlyList<DxfViewport> viewports = layout.GetViewports();
            return viewports.Count > 0 && viewports.All(v => v.Id != 1);
        }

        /// <summary>
        /// The drawing's file as it is saved when it holds tables or table styles written in this session that AutoCAD 2021 would
        /// have to build the round trip of when it reads the file, or embedded multiline attributes downgraded for pre-R2018
        /// (<c>AC1015</c> to <c>AC1027</c>) DXF, or whose extended data names an application the table of applications does not
        /// list: a copy of the file with those adjustments applied. The drawing itself is not
        /// changed. Null (cached per <c>EditCount</c> and target version) where nothing needs to be adjusted; dictionary
        /// entries and persistent reactors pointing at unread DWG handles are left out as the file is written. A step of an undo
        /// list (<paramref name="forState"/>) is read back by the library alone: the pointers to the objects kept as the DWG
        /// holds them stay, and no application is added.
        /// </summary>
        private DxfFile Completed(
            int target = 0,
            bool forState = false,
            int written = 0,
            CancellationToken stop = default
        )
        {
            // A step of an undo list is the drawing's own, whatever it lacks: nothing is made whole at every edit.
            DxfFile whole = forState ? null : Whole();

            if (whole != null)
            {
                // What else a save does is done to the whole file, which holds the pointers to what was not read as this one
                // does, and is not made whole again.
                var completed = new DxfDatabase(whole) { FontSearchPath = FontSearchPath };
                completed.File.SetSkippedHandles(File.SkippedHandles);
                completed.File.MTextSizes = File.MTextSizes;
                completed._wholeAt = completed.File.EditCount;
                return completed.Completed(target, false, written) ?? whole;
            }

            // A modeler object with no data is left out of a DXF: AutoCAD 2021 throws the file away with it. R12 has none.
            List<KeyValuePair<string, string>> empty = forState ? null : File.ModelersWithoutData(written);

            if (empty != null && empty.Count > 0)
            {
                var without = new DxfDatabase(DxfFile.Parse(File.ToText())) { FontSearchPath = FontSearchPath };
                without.File.SetSkippedHandles(File.SkippedHandles);
                without.File.MTextSizes = File.MTextSizes;
                without._seedAlone = _seedAlone;

                foreach (KeyValuePair<string, string> modeler in empty)
                {
                    if (without.TryGetObject(modeler.Key, out DxfDBObject found))
                    {
                        found.Erase();
                    }
                }

                GeometryHelperLog.Warn(ModelersSaid(empty));
                return without.Completed(target, false, written) ?? without.File;
            }

            // A layout with viewports and none of its sheet, which only code makes, AutoCAD 2021 audits an error in: it is
            // given its viewport 1 in a copy, as Initialize gives it, so that the caller's drawing is not changed.
            if (!forState && _newDrawing && Layouts.Any(LacksSheetViewport))
            {
                DxfDatabase sheeted = CopyToWrite();

                foreach (DxfLayout layout in sheeted.Layouts.Where(LacksSheetViewport))
                {
                    layout.Initialize();
                }

                return sheeted.Completed(target, false, written) ?? sheeted.File;
            }

            int effectiveTarget = target > 0 ? target : DxfVersions.Number(File.Version);
            // A state holds no TABLECONTENT or cell style map a save makes: the drawing has none, and the state says which
            // tables were written (DxfFile.NoteWrittenAfter).
            bool needTables = !forState && effectiveTarget != DxfVersions.R12 && File.Supports(1021);
            bool mayNeedMlatt = effectiveTarget >= 1015 && effectiveTarget < 1032;

            // A drawing saved again as it stands (to another version, say) is completed once: what was made is kept, weakly, for as
            // long as the file has had no change since.
            if (_completedAt == File.EditCount && _completedTarget == (forState ? -effectiveTarget : effectiveTarget))
            {
                if (_completedFile == null)
                {
                    return null;
                }

                if (_completedFile.TryGetTarget(out DxfFile kept))
                {
                    return kept;
                }
            }

            bool needMlatt = mayNeedMlatt && File.HasEmbeddedMTextAttribute();
            List<string> applications = forState ? null : File.UnregisteredApplications();
            bool oldStyles =
                !forState
                && effectiveTarget == 1015
                && DxfVersions.Number(File.Version) == 1015
                && File.HasTableColoursOfR2004();

            // A step of an undo list is read by the library alone, which takes the blocks in any order.
            DxfFile ordered = forState || needTables || needMlatt ? null : File.ConstraintBlocksFirst();

            int number = DxfVersions.Number(File.Version);
            bool oldActions = !forState && number < 1027 && effectiveTarget == number && File.HasActionsOfR2013();

            if (!needTables && !needMlatt && applications == null && ordered == null && !oldStyles && !oldActions)
            {
                _completedAt = File.EditCount;
                _completedTarget = forState ? -effectiveTarget : effectiveTarget;
                _completedFile = null;
                return null;
            }

            DxfFile made = needTables ? Complete(stop) : ordered;

            if (needMlatt)
            {
                stop.ThrowIfCancellationRequested();
                DxfFile source = made ?? File;
                HashSet<ulong> left = forState ? File.SkippedNotKept : File.SkippedHandles;
                string text =
                    left != null && left.Count > 0 ? source.ToTextWithoutSkipped(left, !forState) : source.ToText();
                byte[] converted = DxfVersionConverter.ConvertToBytes(
                    text,
                    effectiveTarget,
                    null,
                    FontSearchPath,
                    out int convertedLength,
                    out string convertedText,
                    out _
                );
                made = converted != null ? DxfFile.OpenText(converted, convertedLength) : DxfFile.Parse(convertedText);
            }

            // A DXF of R2000 has no true colours in its tables and their styles; the drawing keeps what a DWG it was read from holds.
            if (oldStyles)
            {
                made = DxfVersionConverter.WithoutTableColoursOfR2004(made ?? File) ?? made;
            }

            // Actions written in the form of R2013 into an older drawing (a center mark tied to its circle) take its form.
            if (oldActions)
            {
                made = DxfVersionConverter.ActionsOfBefore2013(made ?? File) ?? made;
            }

            // The blocks the constraints name are put first in what was made above, too.
            if (!forState && (needTables || needMlatt))
            {
                made = (made ?? File).ConstraintBlocksFirst() ?? made;
            }

            // An application that extended data names and the table of applications lacks gets its record, as AutoCAD's AUDIT
            // gives it one: AutoCAD 2021 refuses the file without ("Invalid application name in 1001 group").
            if (applications != null)
            {
                made = made ?? File.CopyFromBytes() ?? DxfFile.Parse(File.ToText());

                foreach (string application in applications)
                {
                    made.EnsureApplication(application);
                }
            }

            _completedAt = File.EditCount;
            _completedTarget = forState ? -effectiveTarget : effectiveTarget;
            _completedFile = made == null ? null : new WeakReference<DxfFile>(made);
            return made;
        }

        /// <summary>The sentence a save says where <see cref="Whole()"/> put something in.</summary>
        private const string WholeSaid =
            "The file lacked what AutoCAD needs to open it (a section, a table, a record, a handle or a marker): it was put in.";

        /// <summary>
        /// What the last <see cref="Save(string)"/> of the drawing as it stands put in that AutoCAD 2021 needs, as a sentence
        /// for the person who saves; null where it put nothing in, or the drawing has been changed since. A save to another
        /// version says it in its result.
        /// </summary>
        internal string CompletedBySave =>
            _wholeAt == File.EditCount && _wholeFile != null && !_seedAlone ? WholeSaid : null;

        /// <summary>
        /// A copy of the drawing's file with what AutoCAD 2021 needs and it lacks put in; null where there is nothing to put
        /// in, as for a drawing AutoCAD wrote. A file read and not changed is made whole only where AutoCAD would crash on it
        /// or discard it. The drawing itself is not changed. Made once until the next change.
        /// </summary>
        private DxfFile Whole()
        {
            if (_wholeAt == File.EditCount)
            {
                if (_wholeFile == null)
                {
                    return null;
                }

                if (_wholeFile.TryGetTarget(out DxfFile kept))
                {
                    return kept;
                }
            }

            DxfFile made = null;
            bool changed = File.EditCount != 0;
            _seedAlone = false;

            try
            {
                if (IsR12)
                {
                    // A drawing of R12 written anew is looked at whole; one not changed only where its records say so.
                    if (!File.IsDetached && (changed || File.LacksForAutoCadInR12()))
                    {
                        made = DxfVersionConverter.RepairR12(File);
                    }
                }
                else
                {
                    AutoCadLacks lacks = File.LacksForAutoCad();

                    if ((lacks & AutoCadLacks.Refused) != 0 || (changed && (lacks & AutoCadLacks.Tolerated) != 0))
                    {
                        // One that names no version is completed as the version what it holds speaks of.
                        int version =
                            File.Version != null ? DxfVersions.Number(File.Version) : File.VersionOfWhatItHolds();

                        // The empty drawing of R2000 is the oldest there is: R13 and R14 are completed from it.
                        string skeleton = R12Skeletons.GetOrAdd(DxfVersions.Name(Math.Max(1015, version)), R12Skeleton);
                        made = DxfVersionConverter.Complete(File, version, skeleton);
                        made = WithNamesAutoCadOpens(made ?? File) ?? made;
                    }
                    else if ((lacks & AutoCadLacks.Seed) != 0)
                    {
                        made = DxfVersionConverter.RaiseSeed(File, File.SeedPastHandles());
                        _seedAlone = true;
                    }
                }
            }
            catch (OverflowException e)
            {
                GeometryHelperLog.Warn("DxfDatabase: saved without what it lacks, no handle being left: " + e.Message);
            }

            if (made != null && !_seedAlone)
            {
                GeometryHelperLog.Info("DxfDatabase: " + WholeSaid);
            }

            _wholeAt = File.EditCount;
            _wholeFile = made == null ? null : new WeakReference<DxfFile>(made);
            return made;
        }

        /// <summary>A copy of the drawing as it is saved, for a writer to change on the way out.</summary>
        internal DxfDatabase CopyToWrite()
        {
            var copy = new DxfDatabase(File.CopyFromBytes() ?? DxfFile.Parse(File.ToText()))
            {
                FontSearchPath = FontSearchPath,
            };
            copy.File.CurrentTrueColor = File.CurrentTrueColor;
            copy.File.DwgIsolines = File.DwgIsolines;
            copy.File.MTextSizes = File.MTextSizes;
            copy.File.CarriedHandles = File.CarriedHandles;
            return copy;
        }

        /// <summary>
        /// The drawing a DWG is written of: a copy made whole, as a save makes one, where the file gives a handle twice or a
        /// table the handle 0, or holds a name AutoCAD 2021 refuses it for; the drawing itself otherwise. A drawing read from
        /// a DWG that keeps objects of the DWG is left as it is.
        /// </summary>
        internal DxfDatabase ForDwg()
        {
            if (File.RawObjects != null || !File.LacksForDwg())
            {
                return this;
            }

            DxfFile whole = Whole();

            if (whole == null)
            {
                return this;
            }

            // What the memory alone holds, and a DWG takes.
            whole.CurrentTrueColor = File.CurrentTrueColor;
            whole.DwgIsolines = File.DwgIsolines;
            return new DxfDatabase(whole) { FontSearchPath = FontSearchPath };
        }

        /// <summary>
        /// A copy of a file with each record of a table whose name AutoCAD 2021 refuses the drawing for renamed, with what
        /// names it: an underscore for each character it refuses and for a space at an end, as AutoCAD 2021 writes a drawing
        /// as R12, and a number after it where the table has that name; null where no name is refused.
        /// </summary>
        private DxfFile WithNamesAutoCadOpens(DxfFile file)
        {
            string[] tables =
            {
                "LTYPE",
                "LAYER",
                "STYLE",
                "DIMSTYLE",
                "BLOCK_RECORD",
                "UCS",
                "VIEW",
                "VPORT",
                "APPID",
            };

            if (tables.All(table => file.RefusedRecords(table).Count == 0))
            {
                return null;
            }

            DxfFile made = file.CopyFromBytes() ?? DxfFile.Parse(file.ToText());
            var copy = new DxfDatabase(made) { FontSearchPath = FontSearchPath };
            var said = new List<string>();

            foreach (string table in tables)
            {
                List<(DxfFile.Rec Record, string Name)> refused = made.RefusedRecords(table);

                if (refused.Count == 0)
                {
                    continue;
                }

                var held = new HashSet<string>(made.TableRecordNames(table), StringComparer.OrdinalIgnoreCase);

                foreach ((DxfFile.Rec record, string written) in refused)
                {
                    // What names "AB " cannot be told from what names AB beside it, a sound record: neither is renamed.
                    if (made.HasTwin(table, written))
                    {
                        GeometryHelperLog.Warn(
                            "DxfDatabase: AutoCAD 2021 refuses the "
                                + table
                                + " record '"
                                + written
                                + "', not renamed for another record of the same name."
                        );
                        continue;
                    }

                    string old = DxfReader.NameOf(written);
                    string name = Sanitized(table, DxfReader.Decode(written));

                    for (int i = 1; held.Contains(name); i++)
                    {
                        name =
                            Sanitized(table, DxfReader.Decode(written))
                            + "_"
                            + i.ToString(CultureInfo.InvariantCulture);
                    }

                    held.Add(name);
                    copy.RenameRefused(table, old, name);
                    said.Add(table + " " + old + " to " + name);
                }
            }

            if (said.Count == 0)
            {
                return null;
            }

            GeometryHelperLog.Warn(
                "DxfDatabase: saved with names AutoCAD 2021 opens: " + string.Join(", ", said) + "."
            );
            return copy.File;
        }

        // Every record of the name, and what names it, as a bind renames those of an external reference.
        private void RenameRefused(string table, string old, string name)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { { old, name } };

            if (table == "LAYER" || table == "LTYPE" || table == "STYLE" || table == "DIMSTYLE")
            {
                RenameRecords(File, table, map);
                RenameDependentReferences(table, map, map.Values);

                if (table == "LAYER" || table == "LTYPE")
                {
                    RenameHeaderReference(table == "LAYER" ? "$CLAYER" : "$CELTYPE", table == "LAYER" ? 8 : 6, map);
                }

                return;
            }

            if (table == "BLOCK_RECORD")
            {
                // As the true name of a dynamic block is given: no name is refused here but by AutoCAD.
                List<DxfBlockTableRecord> blocks = BlockTable
                    .Cast<DxfBlockTableRecord>()
                    .Where(block => string.Equals(block.Name, old, StringComparison.OrdinalIgnoreCase))
                    .Take(1)
                    .ToList();
                DxfBlockTableRecord.Rename(File, blocks, map, false);
                return;
            }

            if (table == "UCS")
            {
                foreach (DxfUcsTableRecord record in UcsTable.Cast<DxfUcsTableRecord>().ToList())
                {
                    if (string.Equals(record.Name, old, StringComparison.OrdinalIgnoreCase))
                    {
                        record.Name = name;
                        return;
                    }
                }

                return;
            }

            if (table == "VIEW")
            {
                // A layout and a page setup name the view they plot.
                File.Rename(
                    new[] { "OBJECTS" },
                    (type, code) => code == 6 && (type == "LAYOUT" || type == "PLOTSETTINGS"),
                    -1,
                    old,
                    name
                );
            }

            // A view, a viewport and an application have their own names besides, and the last the groups 1001 of extended
            // data.
            File.Rename(
                new[] { "TABLES", "ENTITIES", "BLOCKS", "OBJECTS" },
                (type, code) => code == 2 && type == table,
                table == "APPID" ? 1001 : -1,
                old,
                name
            );
        }

        // A name with what AutoCAD 2021 refuses in it turned into underscores.
        private static string Sanitized(string table, string name)
        {
            var made = new StringBuilder(name);

            for (int i = 0; i < made.Length; i++)
            {
                char c = made[i];
                bool end = c == ' ' && (i == 0 || i == made.Length - 1);
                bool first = c == '*' && i == 0 && (table == "BLOCK_RECORD" || table == "LAYER");

                if (end || (!first && (c < ' ' || c == '\x7f' || "<>/\\\":;?*=,`^|".IndexOf(c) >= 0)))
                {
                    made[i] = '_';
                }
            }

            return made.ToString();
        }

        private WeakReference<DxfFile> _wholeFile;
        private int _wholeAt = -1;

        // Whether what Whole made last differs in $HANDSEED alone, which no sentence is said of.
        private bool _seedAlone;

        // What Completed made last, and the count of changes of the file once it had.
        private WeakReference<DxfFile> _completedFile;
        private int _completedAt = -1;
        private int _completedTarget = -1;

        /// <summary>
        /// Reassembles multiline attributes stored via AutoCAD's <c>ACAD_MLATT</c> round-trip XRECORD (R2000 to R2013 DXF
        /// and DWG) into the single inline embedded-MTEXT representation used in memory, erasing the split <c>_002</c>+
        /// helper entities and cleaning up the round-trip XRECORDs, as AutoCAD 2021 does on opening.
        /// </summary>
        private void ReassembleMTextAttributes()
        {
            if (!File.Supports(1015) || !File.HoldsObjects)
            {
                return;
            }

            List<string> dictHandles = File.AcadMlattDictionaryHandles();

            if (dictHandles.Count == 0)
            {
                return;
            }

            foreach (string dictHandle in dictHandles)
            {
                if (
                    !(ObjectByHandle(dictHandle) is DxfDBDictionary dict)
                    || !dict.Contains(DxfVersionConverter.MTextAttributeEntry)
                    || !(dict.GetAt(DxfVersionConverter.MTextAttributeEntry) is DxfXrecord mlatt)
                )
                {
                    continue;
                }

                string ownerHandle = dict.OwnerHandle;

                if (
                    string.IsNullOrEmpty(ownerHandle)
                    || !TryGetObject(ownerHandle, out DxfDBObject ownerObj)
                    || !(ownerObj is DxfDBText attr)
                    || !(ownerObj is DxfAttributeDefinition || ownerObj is DxfAttributeReference)
                )
                {
                    continue;
                }

                DxfVersionConverter.ReassembleOneMTextAttribute(
                    File.ObjectGroupsOf(mlatt.Item),
                    extraHandle =>
                    {
                        if (
                            TryGetObject(extraHandle, out DxfDBObject extraObj)
                            && extraObj is DxfEntity extraEntity
                            && !extraEntity.IsErased
                        )
                        {
                            if (extraEntity.ExtensionDictionary is DxfDBDictionary extraDict && extraDict.Count == 0)
                            {
                                extraEntity.ReleaseExtensionDictionary();
                            }

                            extraEntity.Erase();
                        }
                    },
                    () =>
                    {
                        dict.Remove(DxfVersionConverter.MTextAttributeEntry);

                        if (!mlatt.IsErased)
                        {
                            mlatt.Erase();
                        }
                    },
                    () => StripRoundTripHeight(dict),
                    () =>
                    {
                        if (dict.Count == 0)
                        {
                            ownerObj.ReleaseExtensionDictionary();
                        }
                    },
                    (_, reallyLocked, originalTag, mtextGroups) =>
                    {
                        if (originalTag != null)
                        {
                            if (ownerObj is DxfAttributeDefinition def)
                            {
                                def.Tag = originalTag;
                            }
                            else if (ownerObj is DxfAttributeReference att)
                            {
                                att.Tag = originalTag;
                            }
                        }

                        attr.RestoreEmbeddedMText(mtextGroups, reallyLocked);
                    }
                );
            }
        }

        private static void StripRoundTripHeight(DxfDBDictionary dict)
        {
            if (
                !dict.Contains(DxfVersionConverter.RoundTripXrecordEntry)
                || !(dict.GetAt(DxfVersionConverter.RoundTripXrecordEntry) is DxfXrecord rt)
            )
            {
                return;
            }

            var data = new List<DxfTypedValue>(rt.Data);

            if (
                !DxfVersionConverter.StripRoundTripHeight(
                    data,
                    0,
                    data.Count,
                    g => g.TypeCode,
                    g => g.Value,
                    out bool hasOtherData
                )
            )
            {
                return;
            }

            if (!hasOtherData)
            {
                dict.Remove(DxfVersionConverter.RoundTripXrecordEntry);

                if (!rt.IsErased)
                {
                    rt.Erase();
                }
            }
            else
            {
                rt.SetKept(data);
            }
        }

        // What a save says of the modeler objects it leaves out, the types in order.
        private static string ModelersSaid(List<KeyValuePair<string, string>> empty) =>
            "Left out of the drawing, having no ACIS data: "
            + string.Join(
                ", ",
                empty
                    .GroupBy(e => e.Value)
                    .OrderBy(g => g.Key, StringComparer.Ordinal)
                    .Select(g => g.Key + " " + g.Count().ToString(CultureInfo.InvariantCulture))
            )
            + ".";

        /// <summary>The copy of the file with the content of its tables and styles made, as <see cref="Completed"/> describes it; null where there is nothing to make.</summary>
        private DxfFile Complete(CancellationToken stop)
        {
            List<string> written = File.WrittenHandles("ACAD_TABLE", "TABLESTYLE");
            bool needed = false;

            // The tables are found among the drawing's records by their type, one walk in which no other entity's handle is read:
            // TryGetObject indexes every entity by its handle, which for 100 000 of them took 55 ms of the first save after an edit.
            Dictionary<string, DxfItem> inDrawing = written.Count == 0 ? null : WrittenTables(written);

            foreach (string handle in written)
            {
                stop.ThrowIfCancellationRequested();
                DxfDBObject found = inDrawing.TryGetValue(handle, out DxfItem item)
                    ? DxfEntity.Of(item)
                    : ObjectByHandle(handle) ?? (TryGetObject(handle, out DxfDBObject other) ? other : null);

                if (found != null && !found.IsErased && Needs(found))
                {
                    needed = true;
                    break;
                }
            }

            if (!needed)
            {
                return null;
            }

            stop.ThrowIfCancellationRequested();

            // The copy is opened from the bytes the file saves as, where they are its text; the text is the way where they are not.
            DxfFile bytes = File.CopyFromBytes();
            DxfDatabase copy = new DxfDatabase(bytes ?? DxfFile.Parse(File.ToText()));

            // The tables written are found in the copy's records, not among its every entity.
            Dictionary<string, DxfItem> tables = copy.File.TableEntitiesByHandle(written);
            var styles = new List<string>();
            bool made = false;

            // The tables are listed in the drawing's ACDB_RECOMPOSE_DATA all at once, once each has been made.
            copy.File.RecomposeBatch = new List<string>();

            try
            {
                foreach (string handle in written)
                {
                    stop.ThrowIfCancellationRequested();
                    DxfDBObject found = tables.TryGetValue(handle, out DxfItem item)
                        ? DxfEntity.Of(item)
                        : copy.ObjectByHandle(handle)
                            ?? (copy.TryGetObject(handle, out DxfDBObject other) ? other : null);

                    if (found != null && found.IsErased)
                    {
                        found = null;
                    }

                    if (found is DxfTable table && table.MakeContent(out string style))
                    {
                        made = true;

                        if (style != null && !styles.Contains(style))
                        {
                            styles.Add(style);
                        }
                    }
                    else if (found is DxfTableStyle && !styles.Contains(handle))
                    {
                        styles.Add(handle);
                    }
                }

                foreach (string handle in styles)
                {
                    if (copy.ObjectByHandle(handle) is DxfTableStyle style && style.MakeCellStyleMap())
                    {
                        made = true;
                    }
                }

                DxfTable.EndRecompose(copy.File);
            }
            finally
            {
                copy.File.RecomposeBatch = null;
            }

            return made ? copy.File : null;
        }

        /// <summary>
        /// The ACAD_TABLEs of the handles given among the entities of every block, found by their type in one walk of the
        /// records, the first of a handle kept as <see cref="TryGetObject"/> keeps it; the key is the handle as it was given.
        /// The handle of an entity of another kind is not read.
        /// </summary>
        private Dictionary<string, DxfItem> WrittenTables(List<string> handles)
        {
            var wanted = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (string handle in handles)
            {
                wanted[handle.Trim()] = handle;
            }

            var found = new Dictionary<string, DxfItem>(StringComparer.OrdinalIgnoreCase);

            foreach (DxfBlockTableRecord block in BlockTable)
            {
                foreach (DxfItem item in block.AllItems())
                {
                    if (
                        item.Type == "ACAD_TABLE"
                        && item.Handle is string own
                        && wanted.TryGetValue(own, out string handle)
                        && !found.ContainsKey(handle)
                    )
                    {
                        found.Add(handle, item);
                    }
                }
            }

            return found;
        }

        private static bool Needs(DxfDBObject found) =>
            found is DxfTable table ? table.NeedsContent : found is DxfTableStyle style && style.NeedsCellStyleMap;
    }
}
