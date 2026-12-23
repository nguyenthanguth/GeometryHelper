using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace GeometryHelper.Dxf
{
    // The block properties table AutoCAD's BTABLE changes: its record written anew, the columns it has kept as they are,
    // and its ties to the parameters and attribute definitions of its columns.
    internal static partial class DxfDynamicBlockWriter
    {
        /// <summary>A column of a block properties table, as AutoCAD writes one.</summary>
        private static List<KeyValuePair<int, string>> ColumnGroups(DxfBlockPropertiesTableColumn column)
        {
            var groups = new List<KeyValuePair<int, string>>
            {
                Pair2(340, column.Handle),
                Pair2(170, Int(column.Part)),
                Pair2(171, "-1"),
                Pair2(300, string.Empty),
                Pair2(301, column.Connection),
                Pair2(90, Int(column.Node)),
                Pair2(170, "-9999"),
            };
            groups.AddRange(Variant(column.UnmatchedValue));
            groups.Add(Pair2(290, "0"));
            groups.Add(Pair2(291, "1"));
            groups.Add(Pair2(292, "1"));
            groups.Add(Pair2(293, column.IsAngle ? "1" : "0"));
            groups.Add(Pair2(294, column.Definition != null ? "1" : "0"));
            groups.Add(Pair2(302, string.Empty));
            groups.Add(Pair2(340, "0"));
            return groups;
        }

        /// <summary>A row of a block properties table: the number it is kept by, then a value for each column.</summary>
        private static List<KeyValuePair<int, string>> RowGroups(int id, DxfBlockPropertiesTableRow row)
        {
            var groups = new List<KeyValuePair<int, string>> { Pair2(90, Int(id)) };

            foreach (object value in row.Values)
            {
                groups.AddRange(Variant(value));
            }

            return groups;
        }

        /// <summary>A group of a whole number: as the file has it where it holds the number already.</summary>
        private static KeyValuePair<int, string> Numbered(KeyValuePair<int, string> now, int value) =>
            Number(now.Value) == value ? now : Pair2(now.Key, Int(value));

        /// <summary>A value as AutoCAD writes one: its type (170), then a real (140) or a text (300); -9999 alone for none.</summary>
        private static KeyValuePair<int, string>[] Variant(object value) =>
            value == null ? new[] { Pair2(170, "-9999") }
            : value is string text ? new[] { Pair2(170, "1"), Pair2(300, text) }
            : new[] { Pair2(170, "40"), Pair2(140, Real((double)value)) };

        /// <summary>
        /// Writes the block properties table of a block anew. A column the table has keeps its groups, but for a value of no
        /// match that changed; the table's flags after must match are kept. A row read from the table keeps its number, a new
        /// one is numbered from the next the table gave, and the next is one above the largest, as AutoCAD's samples all have
        /// it. Where the parameters of the columns, or how many columns each has, change, the pairs of edges between the table
        /// and them are made anew; a parameter or an attribute definition no column has left loses the table from its
        /// reactors, a new one is given it.
        /// </summary>
        internal static void SetPropertiesTable(
            DxfBlockTableRecord block,
            string name,
            string description,
            bool mustMatch,
            List<DxfBlockPropertiesTableColumn> columns,
            List<DxfBlockPropertiesTableRow> rows
        )
        {
            DxfFile file = block.File;
            DxfItem table = NodeOf(block, "BLOCKPROPERTIESTABLE");
            DxfPropertiesTable old = DxfPropertiesTable.Of(table.Groups);
            List<DxfTypedValue> groups = file.TailOf(table, 0);
            int start = groups.FindIndex(g => g.TypeCode == 100 && g.Value?.Trim() == "AcDbBlockPropertiesTable") + 1;

            // The section is read whole (old is not null): 90, 300, 301, 91, the columns, 92, the rows, 93, 290. What does
            // not change is written back as the file has it, so that a table given back as read leaves the file as it was.
            List<KeyValuePair<int, string>> own = groups.Skip(start).Select(g => Pair2(g.TypeCode, g.Value)).ToList();
            int at = 4;
            var kept = new List<List<KeyValuePair<int, string>>>();

            foreach (DxfPropertiesTable.Column _ in old.Columns)
            {
                int from = at;
                at = own.FindIndex(at, g => g.Key == 302) + 2;
                kept.Add(own.GetRange(from, at - from));
            }

            int count = at++;
            var rowsKept = new Dictionary<int, List<KeyValuePair<int, string>>>();

            for (int r = 0; r < old.Rows.Count; r++)
            {
                int from = at++;

                for (int c = 0; c < old.Columns.Count; c++)
                {
                    at += own[at].Value.Trim() == "-9999" ? 1 : 2;
                }

                rowsKept[old.RowIds[r]] = own.GetRange(from, at - from);
            }

            var written = new List<KeyValuePair<int, string>>
            {
                own[0],
                Pair2(300, name),
                Pair2(301, description),
                Numbered(own[3], columns.Count),
            };

            foreach (DxfBlockPropertiesTableColumn column in columns)
            {
                int k = old.Columns.FindIndex(c =>
                    DxfDatabase.SameHandle(c.Handle, column.Handle) && c.Connection == column.Connection
                );

                if (k < 0)
                {
                    written.AddRange(ColumnGroups(column));
                    continue;
                }

                var slice = new List<KeyValuePair<int, string>>(kept[k]);

                if (column.Part == 1 && slice[1].Value.Trim() == "0")
                {
                    // A y or a polar angle of place 0 is of a table the library wrote before it wrote places: AutoCAD puts
                    // its cells into the x or the distance.
                    slice[1] = Pair2(170, "1");
                }

                if (!Equals(old.Columns[k].Unmatched, column.UnmatchedValue))
                {
                    // 340, 170, 171, 300, 301, 90, the default value, then the value of no match.
                    int unmatched = slice[6].Value.Trim() == "-9999" ? 7 : 8;
                    slice.RemoveRange(unmatched, slice[unmatched].Value.Trim() == "-9999" ? 1 : 2);
                    slice.InsertRange(unmatched, Variant(column.UnmatchedValue));
                }

                written.AddRange(slice);
            }

            written.Add(Numbered(own[count], rows.Count));
            int next = old.RowIds.Count == 0 ? 0 : old.RowIds.Max() + 1;
            var taken = new HashSet<int>();
            var ids = new int[rows.Count];

            for (int r = 0; r < rows.Count; r++)
            {
                ids[r] = rows[r].Id >= 0 && taken.Add(rows[r].Id) ? rows[r].Id : -1;
                next = Math.Max(next, ids[r] + 1);
            }

            for (int r = 0; r < rows.Count; r++)
            {
                ids[r] = ids[r] < 0 ? next++ : ids[r];
                int was = old.RowIds.IndexOf(ids[r]);

                written.AddRange(
                    was >= 0 && old.Rows[was].SequenceEqual(rows[r].Values)
                        ? rowsKept[ids[r]]
                        : RowGroups(ids[r], rows[r])
                );
            }

            written.Add(Numbered(own[at], ids.Max() + 1));
            written.Add(Numbered(own[at + 1], mustMatch ? 1 : 0));
            written.AddRange(own.Skip(at + 2));
            file.ReplaceTail(table, start, written);

            Retie(block, table, old, columns);
        }

        private static void Retie(
            DxfBlockTableRecord block,
            DxfItem table,
            DxfPropertiesTable old,
            List<DxfBlockPropertiesTableColumn> columns
        )
        {
            // The parameters of the columns, in the order of their first columns, each with how many it has.
            var was = old
                .Columns.Where(c => !c.IsAttribute)
                .GroupBy(c => Number(c.Node))
                .ToDictionary(g => g.Key, g => g.Count());
            var now = columns
                .Where(c => c.Kind != DxfBlockPropertiesTableColumnKind.Attribute)
                .GroupBy(c => c.Node)
                .Select(g => new KeyValuePair<int, int>(g.Key, g.Count()))
                .ToList();

            if (was.Count != now.Count || now.Any(n => !was.TryGetValue(n.Key, out int count) || count != n.Value))
            {
                Graph graph = Graph.Of(block);
                int id = NodeId(table);
                graph.Unpair(id, was.Keys.Concat(now.Select(n => n.Key)));
                now.ForEach(n => graph.LinkPair(id, n.Key, n.Value));
                graph.Write();
            }

            var handles = new HashSet<string>(columns.Select(c => c.Handle), StringComparer.OrdinalIgnoreCase);
            var before = new HashSet<string>(old.Columns.Select(c => c.Handle), StringComparer.OrdinalIgnoreCase);
            Untie(block, table, old.Columns.Select(c => c.Handle).Where(h => !handles.Contains(h)));
            Tie(block, table, columns.Select(c => c.Handle).Where(h => !before.Contains(h)), true);
        }

        /// <summary>Takes a table off the reactors of the objects of the handles.</summary>
        private static void Untie(DxfBlockTableRecord block, DxfItem table, IEnumerable<string> handles) =>
            Tie(block, table, handles ?? Enumerable.Empty<string>(), false);

        private static void Tie(DxfBlockTableRecord block, DxfItem table, IEnumerable<string> handles, bool tie)
        {
            DxfFile file = block.File;

            foreach (string handle in handles.ToList())
            {
                // An attribute definition is an entity of the block, the rest are objects.
                DxfItem target = file.ObjectItem(handle)
                    ?? block.FirstOrDefault(e => DxfDatabase.SameHandle(e.Handle, handle))?.Item;

                if (target != null)
                {
                    file.SetReactor(target, table.Handle, tie);
                }
            }
        }

        private static int Number(string node) =>
            int.TryParse(node, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) ? id : -1;

        private sealed partial class Graph
        {
            /// <summary>Takes the edges between a node and each of the others, both ways, by their ids.</summary>
            internal void Unpair(int id, IEnumerable<int> others)
            {
                int at = _nodes.FindIndex(n => n[1] == id);
                var places = new HashSet<int>(others.Select(o => _nodes.FindIndex(n => n[1] == o)));
                Unlink(edge => edge[2] == at && places.Contains(edge[3]) || edge[3] == at && places.Contains(edge[2]));
            }
        }
    }
}
