using System;
using System.Collections.Generic;

namespace GeometryHelper.Dxf
{
    public sealed partial class DxfDatabase
    {
        /// <summary>
        /// The drawing's file as it is saved when it holds tables or table styles written in this session that AutoCAD 2021 would
        /// have to build the round trip of when it reads the file, or embedded multiline attributes downgraded for pre-R2018
        /// (<c>AC1015</c> to <c>AC1027</c>) DXF: a copy of the file with those adjustments applied. The drawing itself is not
        /// changed. Null (cached per <c>EditCount</c> and target version) where nothing needs to be adjusted; dictionary
        /// entries and persistent reactors pointing at unread DWG handles are left out as the file is written.
        /// </summary>
        private DxfFile Completed(int target = 0)
        {
            DxfFile whole = Whole();

            if (whole != null && IsR12)
            {
                return whole;
            }

            if (whole != null)
            {
                return new DxfDatabase(whole) { FontSearchPath = FontSearchPath }.Completed(target) ?? whole;
            }

            int effectiveTarget = target > 0 ? target : DxfVersions.Number(File.Version);
            bool needTables = File.Supports(1021);
            bool mayNeedMlatt = effectiveTarget >= 1015 && effectiveTarget < 1032;

            if (!needTables && !mayNeedMlatt)
            {
                return null;
            }

            // A drawing saved again as it stands (to another version, say) is completed once: what was made is kept, weakly, for as
            // long as the file has had no change since.
            if (_completedAt == File.EditCount && _completedTarget == effectiveTarget)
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

            if (!needTables && !needMlatt)
            {
                _completedAt = File.EditCount;
                _completedTarget = effectiveTarget;
                _completedFile = null;
                return null;
            }

            DxfFile made = needTables ? Complete() : null;

            if (needMlatt)
            {
                DxfFile source = made ?? File;
                string text = File.HasSkippedHandles
                    ? source.ToTextWithoutSkipped(File.SkippedHandles)
                    : source.ToText();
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

            _completedAt = File.EditCount;
            _completedTarget = effectiveTarget;
            _completedFile = made == null ? null : new WeakReference<DxfFile>(made);
            return made;
        }

        /// <summary>The sentence a save says where <see cref="Whole()"/> put something in.</summary>
        private const string WholeSaid =
            "The file lacked what AutoCAD needs to open it (a section, a table, a record, a handle or a marker): it was put in.";

        /// <summary>
        /// A copy of the drawing's file with what AutoCAD 2021 needs and it lacks put in; null where it lacks nothing, as a
        /// drawing AutoCAD wrote does. The drawing itself is not changed. Made once until the next change.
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

            if (File.LacksForAutoCad())
            {
                // One that names no version is completed as of R2018 where its block records have the groups R2007 brought,
                // else as of R2000.
                int version =
                    File.Version != null ? DxfVersions.Number(File.Version)
                    : File.HasBlockRecordsOf2007() ? 1032
                    : 1015;

                // The empty drawing of R2000 is the oldest there is: R13 and R14 are completed from it.
                string skeleton = R12Skeletons.GetOrAdd(DxfVersions.Name(Math.Max(1015, version)), R12Skeleton);

                try
                {
                    made = DxfVersionConverter.Complete(File, version, skeleton);
                }
                catch (OverflowException e)
                {
                    GeometryHelperLog.Warn(
                        "DxfDatabase: saved without what it lacks, no handle being left: " + e.Message
                    );
                }

                if (made != null)
                {
                    GeometryHelperLog.Info("DxfDatabase: " + WholeSaid);
                }
            }

            // A drawing of R12 written anew: one not changed is saved with its own bytes.
            if (IsR12 && !File.IsDetached && File.EditCount != 0)
            {
                made = DxfVersionConverter.WithViewData(File);
            }

            _wholeAt = File.EditCount;
            _wholeFile = made == null ? null : new WeakReference<DxfFile>(made);
            return made;
        }

        private WeakReference<DxfFile> _wholeFile;
        private int _wholeAt = -1;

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

        /// <summary>The copy of the file with the content of its tables and styles made, as <see cref="Completed"/> describes it; null where there is nothing to make.</summary>
        private DxfFile Complete()
        {
            List<string> written = File.WrittenHandles("ACAD_TABLE", "TABLESTYLE");
            bool needed = false;

            // The tables are found among the drawing's records by their type, one walk in which no other entity's handle is read:
            // TryGetObject indexes every entity by its handle, which for 100 000 of them took 55 ms of the first save after an edit.
            Dictionary<string, DxfItem> inDrawing = written.Count == 0 ? null : WrittenTables(written);

            foreach (string handle in written)
            {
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

            // The copy is opened from the bytes the file saves as, where they are its text; the text is the way where they are not.
            DxfFile bytes = File.CopyFromBytes();
            DxfDatabase copy = bytes != null ? new DxfDatabase(bytes) : Parse(File.ToText());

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
