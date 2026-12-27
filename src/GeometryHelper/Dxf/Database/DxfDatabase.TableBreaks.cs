using System.Collections.Generic;
using System.Linq;

namespace GeometryHelper.Dxf
{
    // A broken table is one table in the drawing and several in its file, as AutoCAD 2021 has it: joined as the drawing is
    // opened, split as it is saved.
    public sealed partial class DxfDatabase
    {
        private List<DxfTable> AllTables() =>
            _blockTable
                .SelectMany(b => b.AllItems())
                .Where(item => item.Type == "ACAD_TABLE")
                .ToList()
                .Select(item => (DxfTable)DxfEntity.Of(item))
                .ToList();

        // Each table with its later pieces in the file given their rows, the pieces erased, as AutoCAD 2021 reads it.
        private void JoinBrokenTables()
        {
            if (!File.Supports(1015) || !File.HoldsObjects || !File.HasBrokenTables())
            {
                return;
            }

            foreach (DxfTable table in AllTables())
            {
                DxfTable.TableBreaks breaks = table.IsErased ? null : table.ReadBreaks();

                if (breaks == null || breaks.Kind != 1 || breaks.Handles.Count == 0)
                {
                    continue;
                }

                var pieces = new List<DxfTable>();

                foreach (string handle in breaks.Handles)
                {
                    if (
                        TryGetObject(handle, out DxfDBObject found)
                        && found is DxfTable piece
                        && !piece.IsErased
                        && piece.Handle != table.Handle
                        && pieces.All(other => other.Handle != piece.Handle)
                    )
                    {
                        pieces.Add(piece);
                    }
                }

                if (pieces.Count == breaks.Handles.Count && pieces.Count == breaks.Pieces.Count - 1)
                {
                    table.Join(pieces, breaks);
                }
            }
        }

        /// <summary>
        /// A copy of the drawing's file, to be written, in which every broken table is split into its pieces as AutoCAD 2021
        /// writes one; a table as it was opened is put back byte for byte. Null where there is none to split.
        /// </summary>
        internal DxfFile WithTableBreaks(DxfFile file)
        {
            Dictionary<string, DxfFile.JoinedTable> joined = File.JoinedTables;

            if (!file.Supports(1015) || (joined == null && !File.HasBrokenTables()))
            {
                return null;
            }

            var split = new List<string>();
            var asJoined = new HashSet<string>();

            foreach (DxfTable table in AllTables())
            {
                if (table.IsErased)
                {
                    continue;
                }

                if (joined != null && joined.TryGetValue(table.Handle, out DxfFile.JoinedTable was))
                {
                    split.Add(table.Handle);

                    if (table.IsAsJoined(was))
                    {
                        asJoined.Add(table.Handle);
                    }
                }
                else if (table.BreakPieces().Count > 1)
                {
                    split.Add(table.Handle);
                }
            }

            if (split.Count == 0)
            {
                return null;
            }

            var copy = new DxfDatabase(file.Copy(), true) { FontSearchPath = FontSearchPath };
            var back = new List<string>();

            foreach (string handle in split)
            {
                if (asJoined.Contains(handle))
                {
                    back.Add(handle);
                }
                else if (copy.TryGetObject(handle, out DxfDBObject found) && found is DxfTable table)
                {
                    table.Split();
                }
            }

            if (back.Count == 0)
            {
                return copy.File;
            }

            // Put back last, into a file read again where tables were split: a record put back is not told to its items.
            var last = back.Count == split.Count ? copy : new DxfDatabase(copy.File.Copy(), true);
            var records = new List<(DxfItem, DxfFile.JoinedTable)>();

            foreach (string handle in back)
            {
                if (last.TryGetObject(handle, out DxfDBObject found) && found is DxfTable table)
                {
                    records.Add((table.Record, joined[handle]));
                }
            }

            // The copy is not told of the other tables joined: it asks this drawing's.
            last.File.JoinedTables = joined;
            last.File.PutBack(records);
            return last.File;
        }
    }
}
