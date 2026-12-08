using System;
using System.Collections.Generic;

namespace GeometryHelper.Dxf
{
    public sealed partial class DxfDatabase
    {
        /// <summary>
        /// The drawing's file as it is saved when it holds tables or table styles written in this session that AutoCAD 2021 would
        /// have to build the round trip of when it reads the file: a copy of the file in which each such table has its
        /// TABLECONTENT, TABLEGEOMETRY and extension dictionary (<see cref="DxfTable"/>) and each such style, and the style a
        /// table names, its map of cell styles (<see cref="DxfTableStyle"/>). The drawing itself is not changed. Null where there
        /// is nothing to make: no table or style written, a drawing before R2007, or every one written already has its own.
        /// </summary>
        private DxfFile Completed(int target = 0)
        {
            int effectiveTarget = target > 0 ? target : DxfVersions.Number(File.Version);
            bool needTables = File.Supports(1021);
            bool needMlatt = effectiveTarget >= 1015 && effectiveTarget < 1032 && File.HasEmbeddedMTextAttribute();

            if (!needTables && !needMlatt)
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

            DxfFile made = needTables ? Complete() : null;

            if (needMlatt)
            {
                byte[] converted = DxfVersionConverter.ConvertToBytes(
                    (made ?? File).ToText(),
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

                IReadOnlyList<DxfTypedValue> xrecGroups = File.ObjectGroupsOf(mlatt.Item);

                if (
                    !DxfVersionConverter.ParseAcadMlatt(
                        xrecGroups,
                        out _,
                        out int reallyLocked,
                        out List<string> extraHandles,
                        out string originalTag,
                        out List<DxfTypedValue> mtextGroups
                    )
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

                foreach (string extraHandle in extraHandles)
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
                }

                dict.Remove(DxfVersionConverter.MTextAttributeEntry);

                if (!mlatt.IsErased)
                {
                    mlatt.Erase();
                }

                if (
                    dict.Contains("ACAD_XREC_ROUNDTRIP")
                    && dict.GetAt("ACAD_XREC_ROUNDTRIP") is DxfXrecord rt
                    && IsOnlyMTextHeightRoundTrip(File.ObjectGroupsOf(rt.Item))
                )
                {
                    dict.Remove("ACAD_XREC_ROUNDTRIP");

                    if (!rt.IsErased)
                    {
                        rt.Erase();
                    }
                }

                if (dict.Count == 0)
                {
                    ownerObj.ReleaseExtensionDictionary();
                }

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
        }

        private static bool IsOnlyMTextHeightRoundTrip(IReadOnlyList<DxfTypedValue> groups)
        {
            bool sawMarker = false;
            bool sawData = false;
            int start = 0;

            for (int i = 0; i < groups.Count; i++)
            {
                if (groups[i].TypeCode == 100 && groups[i].Value.Trim() == "AcDbXrecord")
                {
                    start = i + 1;
                    break;
                }
            }

            for (int i = start; i < groups.Count; i++)
            {
                int code = groups[i].TypeCode;

                if (code == 280)
                {
                    continue;
                }

                if (code == 102 && groups[i].Value == DxfVersionConverter.MTextAttributeHeightMarker)
                {
                    sawMarker = true;

                    if (i + 1 < groups.Count && groups[i + 1].TypeCode == 140)
                    {
                        i++;
                    }

                    continue;
                }

                sawData = true;
                break;
            }

            return sawMarker && !sawData;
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
