using System;
using System.Collections.Generic;

namespace GeometryHelper.Dwg
{
    internal sealed partial class DwgDrawing
    {
        /// <summary>
        /// Leaves out the anonymous blocks nothing names, as AutoCAD 2021 leaves them out of a DWG it saves (and keeps them
        /// in a DXF): a block whose name starts with * and is no layout's, which no record outside it names by its handle or
        /// its name, and which is no dynamic block's definition; a block <paramref name="named"/> in the drawing itself, which a
        /// version before R2010 makes anonymous, stays too. A block named only by a block itself left out stays, as
        /// AutoCAD kept it; so does one named only by a pointer of an XRECORD or of extended data, which AutoCAD drops:
        /// in doubt a block stays.
        /// </summary>
        /// <param name="named">The handles of the block records whose own names do not start with *.</param>
        public void DropUnusedAnonymousBlocks(ICollection<ulong> named)
        {
            var names = new Dictionary<ulong, string>();

            foreach (DwgRecord record in Table("BLOCK_RECORD")?.Records ?? new List<DwgRecord>())
            {
                string name = (record.Body.Find(g => g.Key == 2).Value ?? string.Empty).Trim();

                if (
                    record.Handle != 0
                    && !named.Contains(record.Handle)
                    && name.StartsWith("*", StringComparison.Ordinal)
                    && !name.StartsWith("*Model_Space", StringComparison.OrdinalIgnoreCase)
                    && !name.StartsWith("*Paper_Space", StringComparison.OrdinalIgnoreCase)
                    && !(
                        Find(record.XDictionary)?.Body.Exists(g => g.Key == 3 && g.Value == "ACAD_ENHANCEDBLOCK")
                        ?? false
                    )
                )
                {
                    names[record.Handle] = name;
                }
            }

            if (names.Count == 0)
            {
                return;
            }

            var called = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);

            foreach (KeyValuePair<ulong, string> pair in names)
            {
                called[pair.Value] = pair.Key;
            }

            // What stands in each block: its BLOCK, its entities, their vertices and attributes, and its ENDBLK.
            var home = new Dictionary<DwgRecord, ulong>();

            void Stands(DwgRecord record, ulong block)
            {
                home[record] = block;

                foreach (DwgRecord owned in record.Owned ?? new List<DwgRecord>())
                {
                    Stands(owned, block);
                }
            }

            foreach (DwgRecord block in Blocks)
            {
                string name = (block.Body.Find(g => g.Key == 2).Value ?? string.Empty).Trim();

                if (called.TryGetValue(name, out ulong handle))
                {
                    Stands(block, handle);

                    foreach (DwgRecord entity in block.Entities ?? new List<DwgRecord>())
                    {
                        Stands(entity, handle);
                    }
                }
            }

            ulong HomeOf(DwgRecord record)
            {
                for (int up = 0; up < 16 && record != null; up++)
                {
                    if (home.TryGetValue(record, out ulong block))
                    {
                        return block;
                    }

                    if (record.Type == "BLOCK_RECORD")
                    {
                        return record.Handle;
                    }

                    record = Find(record.Owner);
                }

                return 0;
            }

            var used = new HashSet<ulong>();
            var pointed = new HashSet<ulong>();

            void Uses(DwgRecord record, List<KeyValuePair<int, string>> groups, ulong from)
            {
                foreach (KeyValuePair<int, string> group in groups)
                {
                    int code = group.Key;

                    if (
                        (code >= 320 && code <= 369)
                        || (code >= 390 && code <= 399)
                        || code == 480
                        || code == 481
                        || code == 1005
                    )
                    {
                        ulong target = HandleIn(group.Value);

                        if (target != from)
                        {
                            used.Add(target);
                        }
                    }
                    else if (code == 2 && called.TryGetValue(group.Value.Trim(), out ulong target) && target != from)
                    {
                        used.Add(target);
                    }
                }
            }

            foreach (DwgRecord record in All)
            {
                ulong from = HomeOf(record);
                Uses(record, record.Body, from);
                Uses(record, record.XData, from);

                if (record.Raw != null)
                {
                    pointed.Clear();
                    record.Raw.AddNamedHandles(pointed);
                    pointed.Remove(from);
                    used.UnionWith(pointed);
                }
            }

            var dropped = new HashSet<ulong>();

            foreach (ulong handle in names.Keys)
            {
                if (!used.Contains(handle))
                {
                    dropped.Add(handle);
                }
            }

            if (dropped.Count == 0)
            {
                return;
            }

            var gone = new HashSet<DwgRecord>();

            foreach (DwgRecord record in All)
            {
                if (dropped.Contains(HomeOf(record)))
                {
                    gone.Add(record);
                }
            }

            All.RemoveAll(gone.Contains);
            Objects.RemoveAll(gone.Contains);
            Blocks.RemoveAll(gone.Contains);
            Table("BLOCK_RECORD").Records.RemoveAll(gone.Contains);

            foreach (DwgRecord record in gone)
            {
                if (ByHandle.TryGetValue(record.Handle, out DwgRecord held) && held == record)
                {
                    ByHandle.Remove(record.Handle);
                }
            }

            foreach (ulong handle in dropped)
            {
                Owned.Remove(handle);
                BlockEnds.Remove(handle);
                GeometryHelperLog.Info(
                    "DwgWriter: left out the anonymous block " + names[handle] + ", which nothing places."
                );
            }
        }
    }
}
