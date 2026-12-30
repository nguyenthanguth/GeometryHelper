using System;
using System.Collections.Generic;
using System.Globalization;
using GeometryHelper.Export;

namespace GeometryHelper.Dxf
{
    // A cell's tooltip and custom data, which AutoCAD 2021 keeps in the cell of the TABLECONTENT alone:
    // 1 LINKEDTABLEDATACELL_BEGIN, its state (90), the tooltip (300), the whole number of SetCustomData (91), and a DATAMAP of
    // a count (90) and each item its key (300), 301 DATAMAP_VALUE, 93 2, its kind (90: 1 a whole number in 91, 2 a number in
    // 140, 4 words in 1), 94 0, 300, 302 and 304 ACVALUE_END; the checksum of the cell is the first item.
    public sealed partial class DxfTable
    {
        private const string Reserved = "ACAD_ROUNDTRIP";

        /// <summary>
        /// Gets the tooltip of a cell, as AutoCAD's <c>GetToolTip</c>: the words shown when the pointer rests on it; empty where
        /// it has none.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="column">The column, from nought.</param>
        /// <returns>The words.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        public string GetToolTip(int row, int column)
        {
            List<KeyValuePair<int, string>> cell = DataOfCell(row, column);
            int at = cell == null ? -1 : TipAt(cell);
            return at < 0 ? string.Empty : DxfReader.Decode(DxfReader.Carets(cell[at].Value));
        }

        /// <summary>
        /// Sets the tooltip of a cell, as AutoCAD's <c>SetToolTip</c>; an empty one takes it away. It is kept in the table's
        /// TABLECONTENT, which a table made in code is given here, as AutoCAD 2007 and later keep it.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="column">The column, from nought.</param>
        /// <param name="tooltip">The words; a line break is kept, as AutoCAD 2021 keeps it, a DXF writing <c>^J</c> and
        /// <c>^M</c>.</param>
        /// <exception cref="ArgumentNullException">Thrown when the words are null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the table is erased or in no drawing, or is of a drawing
        /// before R2007 (AC1021), which keeps no tooltip.</exception>
        public void SetToolTip(int row, int column, string tooltip)
        {
            if (tooltip == null)
            {
                throw new ArgumentNullException(nameof(tooltip));
            }

            EditCellData(row, column, cell =>
            {
                int at = TipAt(cell);
                return at >= 0 && Set(cell, at, 300, DxfReader.InCaretForm(tooltip));
            });
        }

        /// <summary>
        /// Gets the whole number of a cell's custom data, as AutoCAD's <c>GetCustomData(row, column)</c>; nought where none was
        /// set.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="column">The column, from nought.</param>
        /// <returns>The number.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        public int GetCustomData(int row, int column)
        {
            List<KeyValuePair<int, string>> cell = DataOfCell(row, column);
            int at = cell == null ? -1 : NumberAt(cell);
            return at >= 0 && int.TryParse(cell[at].Value.Trim(), out int value) ? value : 0;
        }

        /// <summary>Sets the whole number of a cell's custom data, as AutoCAD's <c>SetCustomData(row, column, value)</c>.</summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="column">The column, from nought.</param>
        /// <param name="value">The number.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the table is erased or in no drawing, or is of a drawing
        /// before R2007 (AC1021), which keeps no custom data.</exception>
        public void SetCustomData(int row, int column, int value) => EditCellData(row, column, cell =>
            {
                int at = NumberAt(cell);
                return at >= 0 && Set(cell, at, 91, value.ToString(CultureInfo.InvariantCulture));
            });

        /// <summary>
        /// Gets an item of a cell's custom data by its key, as AutoCAD's <c>GetCustomData(row, column, key)</c>: an
        /// <see cref="int"/>, a <see cref="double"/> or a <see cref="string"/>. Keys are told apart by their case, as AutoCAD
        /// tells them.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="column">The column, from nought.</param>
        /// <param name="key">The key.</param>
        /// <returns>The value.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the key is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        /// <exception cref="KeyNotFoundException">Thrown when the cell has no item of the key, or one of another kind than the three.</exception>
        public object GetCustomData(int row, int column, string key)
        {
            if (key == null)
            {
                throw new ArgumentNullException(nameof(key));
            }

            if (TryGetItem(DataOfCell(row, column), key, out object held))
            {
                return held;
            }

            throw NoItem(
                "The cell ("
                    + row.ToString(CultureInfo.InvariantCulture)
                    + ", "
                    + column.ToString(CultureInfo.InvariantCulture)
                    + ")",
                key
            );
        }

        private static KeyNotFoundException NoItem(string of, string key) =>
            new KeyNotFoundException(
                of + " has no custom data of the key " + key + " that is a whole number, a number or words."
            );

        // The value of the item of a key among the groups that hold a DATAMAP: a cell's, a row's or a column's.
        private static bool TryGetItem(List<KeyValuePair<int, string>> groups, string key, out object held)
        {
            held = null;

            if (groups == null || !FindItem(groups, key, out int from, out int to))
            {
                return false;
            }

            for (int i = from; i + 1 < to; i++)
            {
                if (groups[i].Key != 90)
                {
                    continue;
                }

                string kind = groups[i].Value.Trim();
                KeyValuePair<int, string> value = groups[i + 1];

                if (kind == "1" && value.Key == 91 && int.TryParse(value.Value.Trim(), out int whole))
                {
                    held = whole;
                }
                else if (kind == "2" && value.Key == 140 && Numbers.TryRead(value.Value, out double real))
                {
                    held = real;
                }
                else if (kind == "4" && value.Key == 1)
                {
                    held = DxfReader.Decode(DxfReader.Carets(value.Value));
                }

                break;
            }

            return held != null;
        }

        /// <summary>
        /// Sets an item of a cell's custom data, as AutoCAD's <c>SetCustomData(row, column, key, value)</c>: an
        /// <see cref="int"/>, a <see cref="double"/> or a <see cref="string"/>, in place of the item of the key or after the
        /// last. It is kept in the table's TABLECONTENT, which a table made in code is given here.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="column">The column, from nought.</param>
        /// <param name="key">The key: one line, not empty, and none of AutoCAD's own, which start <c>ACAD_ROUNDTRIP</c>.</param>
        /// <param name="value">The value.</param>
        /// <exception cref="ArgumentNullException">Thrown when the key or the value is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the key is empty, has a line break or is AutoCAD's own, or the value
        /// is of another type or a number that is not finite.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the table is erased or in no drawing, or is of a drawing
        /// before R2007 (AC1021), which keeps no custom data.</exception>
        public void SetCustomData(int row, int column, string key, object value)
        {
            List<KeyValuePair<int, string>> item = ItemOf(key, value);
            EditCellData(row, column, cell =>
            {
                if (MapAt(cell, out _) < 0)
                {
                    return false;
                }

                PutItem(cell, key, item);
                return true;
            });
        }

        // The groups of an item of custom data, its key and value checked.
        private static List<KeyValuePair<int, string>> ItemOf(string key, object value)
        {
            if (key == null)
            {
                throw new ArgumentNullException(nameof(key));
            }

            if (value == null)
            {
                throw new ArgumentNullException(nameof(value));
            }

            DxfTypedValue.CheckSingleLine(key, nameof(key));
            Guard.Argument(
                key.Length > 0 && !key.StartsWith(Reserved, StringComparison.OrdinalIgnoreCase),
                nameof(key),
                "A key of custom data is not empty, and none of AutoCAD's own, which start ACAD_ROUNDTRIP."
            );
            string kind;
            KeyValuePair<int, string> held;

            switch (value)
            {
                case int whole:
                    kind = "1";
                    held = new KeyValuePair<int, string>(91, whole.ToString(CultureInfo.InvariantCulture));
                    break;
                case double real when Guard.IsFinite(real):
                    kind = "2";
                    held = new KeyValuePair<int, string>(140, AsReal(real));
                    break;
                case string words:
                    kind = "4";
                    held = new KeyValuePair<int, string>(1, DxfReader.InCaretForm(words));
                    break;
                default:
                    throw new ArgumentException(
                        "Custom data of a table is a whole number (int), a finite number (double) or words (string).",
                        nameof(value)
                    );
            }

            return new List<KeyValuePair<int, string>>
            {
                new KeyValuePair<int, string>(300, DxfReader.InCaretForm(key)),
                new KeyValuePair<int, string>(301, "DATAMAP_VALUE"),
                new KeyValuePair<int, string>(93, "2"),
                new KeyValuePair<int, string>(90, kind),
                held,
                new KeyValuePair<int, string>(94, "0"),
                new KeyValuePair<int, string>(300, string.Empty),
                new KeyValuePair<int, string>(302, string.Empty),
                new KeyValuePair<int, string>(304, "ACVALUE_END"),
            };
        }

        // The tooltips and custom data of the table a copy was made of, kept until the copy is in a drawing: its cells are in
        // the TABLE, which holds neither, and its TABLECONTENT is made anew.
        private List<HeldData> _copiedData;

        // A cell's, a row's own (Column -1) or a column's own (Row -1).
        private sealed class HeldData
        {
            public int Row;
            public int Column;
            public int Style;
            public string Tip;
            public string Number;
            public List<(string Key, List<KeyValuePair<int, string>> Groups)> Items;
        }

        /// <summary>The tooltips and custom data of the cells that have any, and the styles and custom data rows and columns have of their own; null where none has.</summary>
        private List<HeldData> HeldCellData()
        {
            ContentGrid grid = ContentToRead();
            List<HeldData> all = null;

            for (int r = 0; grid != null && r < grid.Rows.Count; r++)
            {
                for (int c = 0; c < grid.Rows[r].Cells.Count; c++)
                {
                    List<KeyValuePair<int, string>> cell = grid.Rows[r].Cells[c].Groups;
                    int tip = TipAt(cell);
                    int number = NumberAt(cell);
                    List<(string Key, List<KeyValuePair<int, string>> Groups)> items = ItemsOf(cell);

                    var held = new HeldData
                    {
                        Row = r,
                        Column = c,
                        Tip = tip < 0 ? string.Empty : cell[tip].Value,
                        Number = number < 0 ? "0" : cell[number].Value.Trim(),
                        Items = items,
                    };

                    if (held.Tip.Length > 0 || held.Number != "0" || items.Count > 0)
                    {
                        (all ?? (all = new List<HeldData>())).Add(held);
                    }
                }
            }

            for (int r = 0; grid != null && r < grid.Rows.Count && r < NumRows; r++)
            {
                // A row's style is its own where it is not that of its kind, which a table made anew gives it.
                int style = StyleIdOf(grid.Rows[r].Tail, "TABLEROW_BEGIN");
                DxfRowType type = RowType(r);
                int usual =
                    type == DxfRowType.TitleRow ? 1
                    : type == DxfRowType.HeaderRow ? 2
                    : 3;
                Hold(ref all, r, -1, style == usual ? 0 : style, grid.Rows[r].Tail);
            }

            for (int c = 0; grid != null && c < grid.Columns.Count; c++)
            {
                Hold(ref all, -1, c, StyleIdOf(grid.Columns[c], "TABLECOLUMN_BEGIN"), grid.Columns[c]);
            }

            return all;
        }

        private static void Hold(
            ref List<HeldData> all,
            int row,
            int column,
            int style,
            List<KeyValuePair<int, string>> groups
        )
        {
            List<(string Key, List<KeyValuePair<int, string>> Groups)> items = ItemsOf(groups);

            if (style > 0 || items.Count > 0)
            {
                (all ?? (all = new List<HeldData>())).Add(
                    new HeldData
                    {
                        Row = row,
                        Column = column,
                        Style = style,
                        Items = items,
                    }
                );
            }
        }

        // The items of custom data of a cell, a row or a column, but AutoCAD's own, a cell's checksum among them, which are
        // of the content they stand in.
        private static List<(string Key, List<KeyValuePair<int, string>> Groups)> ItemsOf(
            List<KeyValuePair<int, string>> groups
        )
        {
            var items = new List<(string, List<KeyValuePair<int, string>>)>();
            int begin = MapAt(groups, out int end);

            for (int from = begin + 2, to; begin >= 0 && from + 1 < end; from = to)
            {
                to = groups.FindIndex(from, g => g.Key == 304 && g.Value.Trim() == "ACVALUE_END") + 1;

                if (to <= from || to > end)
                {
                    break;
                }

                string key = groups[from].Value;

                if (groups[from].Key == 300 && !key.StartsWith(Reserved, StringComparison.OrdinalIgnoreCase))
                {
                    items.Add((key, groups.GetRange(from, to - from)));
                }
            }

            return items;
        }

        /// <summary>Takes the data a copy holds along as rows or columns go into it or out of it before it is in a drawing.</summary>
        private void MoveHeldData(bool rowsOf, Func<int, int, int[]> lines)
        {
            for (int i = _copiedData.Count - 1; i >= 0; i--)
            {
                HeldData held = _copiedData[i];
                int line = rowsOf ? held.Row : held.Column;

                // A column's own stays as rows go in and out, and a row's as columns do.
                if (line < 0)
                {
                    continue;
                }

                int[] now = lines(line, line);

                if (now == null)
                {
                    _copiedData.RemoveAt(i);
                    continue;
                }

                // A copy of this copy shares the items, not the place.
                _copiedData[i] = new HeldData
                {
                    Row = rowsOf ? now[0] : held.Row,
                    Column = rowsOf ? held.Column : now[0],
                    Style = held.Style,
                    Tip = held.Tip,
                    Number = held.Number,
                    Items = held.Items,
                };
            }
        }

        /// <summary>
        /// Gives a copy now in a drawing the tooltips and custom data of its original, as AutoCAD 2021's deep clone keeps
        /// them; a drawing before R2007 keeps none.
        /// </summary>
        private void WriteHeldData(List<HeldData> all)
        {
            if (!Item.File.Supports(1021))
            {
                return;
            }

            if (ContentItem() == null)
            {
                NewContent();
            }

            EditContent(false, null, grid =>
            {
                foreach (HeldData held in all)
                {
                    if (held.Row < 0 || held.Column < 0)
                    {
                        WriteHeldLine(grid, held);
                        continue;
                    }

                    if (held.Row >= grid.Rows.Count || held.Column >= grid.Rows[held.Row].Cells.Count)
                    {
                        continue;
                    }

                    ContentGridCell cell = grid.Rows[held.Row].Cells[held.Column];
                    List<KeyValuePair<int, string>> groups = cell.Groups;
                    int tip = TipAt(groups);
                    int number = NumberAt(groups);

                    if (tip < 0 || number < 0 || MapAt(groups, out _) < 0)
                    {
                        continue;
                    }

                    Set(groups, tip, 300, held.Tip);
                    Set(groups, number, 91, held.Number);

                    foreach ((string key, List<KeyValuePair<int, string>> item) in held.Items)
                    {
                        PutItem(groups, DxfReader.Decode(DxfReader.Carets(key)), item);
                    }

                    cell.Dirty = true;
                    grid.Changed = true;
                }
            });
        }

        private static void WriteHeldLine(ContentGrid grid, HeldData held)
        {
            bool rowsOf = held.Column < 0;
            List<KeyValuePair<int, string>> groups = rowsOf
                ? RowGroups(grid, held.Row)
                : ColumnGroupsOf(grid, held.Column);

            if (groups == null || MapAt(groups, out _) < 0)
            {
                return;
            }

            foreach ((string key, List<KeyValuePair<int, string>> item) in held.Items)
            {
                PutItem(groups, DxfReader.Decode(DxfReader.Carets(key)), item);
            }

            int at = LineStyleAt(groups, rowsOf ? "TABLEROW_BEGIN" : "TABLECOLUMN_BEGIN");

            if (held.Style > 0 && at >= 0)
            {
                groups[at] = new KeyValuePair<int, string>(90, held.Style.ToString(CultureInfo.InvariantCulture));
            }

            if (rowsOf)
            {
                grid.Rows[held.Row].Start = -1;
            }
            else
            {
                grid.HeadStartByte = -1;
            }

            grid.Changed = true;
        }

        // Puts an item of custom data into a cell's map, in place of the item of its key or after the last.
        private static void PutItem(
            List<KeyValuePair<int, string>> cell,
            string key,
            List<KeyValuePair<int, string>> item
        )
        {
            int begin = MapAt(cell, out int end);

            if (FindItem(cell, key, out int from, out int to))
            {
                cell.RemoveRange(from, to - from);
                cell.InsertRange(from, item);
                return;
            }

            cell.InsertRange(end, item);
            int count = int.Parse(cell[begin + 1].Value.Trim(), CultureInfo.InvariantCulture) + 1;
            cell[begin + 1] = new KeyValuePair<int, string>(90, count.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>The groups of a cell in the TABLECONTENT, to read; null where the table has none, or none of its size.</summary>
        private List<KeyValuePair<int, string>> DataOfCell(int row, int column)
        {
            Cell(row, column);
            ContentGrid grid = ContentToRead();
            return grid != null && row < grid.Rows.Count && column < grid.Rows[row].Cells.Count
                ? grid.Rows[row].Cells[column].Groups
                : null;
        }

        /// <summary>
        /// Changes the groups of a cell of the TABLECONTENT, which a table with none is given first; <paramref name="change"/>
        /// says whether it changed anything.
        /// </summary>
        private void EditCellData(int row, int column, Func<List<KeyValuePair<int, string>>, bool> change)
        {
            Cell(row, column);

            if (!IsResident)
            {
                throw new InvalidOperationException(
                    "A tooltip and custom data are kept beside the table in its drawing: add the table to one first."
                );
            }

            CheckEditable();

            if (!Item.File.Supports(1021))
            {
                throw new InvalidOperationException(
                    "A drawing before R2007 (AC1021) keeps no tooltip and no custom data of a table's cell."
                );
            }

            if (ContentItem() == null)
            {
                NewContent();
            }

            List<KeyValuePair<int, string>> held = DataOfCell(row, column);

            if (held == null || TipAt(held) < 0 || NumberAt(held) < 0 || MapAt(held, out _) < 0)
            {
                throw new InvalidOperationException(
                    "The TABLECONTENT of the table "
                        + Handle
                        + " does not hold its cells as AutoCAD writes them, and is left as it is."
                );
            }

            EditContent(false, null, grid =>
            {
                ContentGridCell cell = grid.Rows[row].Cells[column];

                if (change(cell.Groups))
                {
                    cell.Dirty = true;
                    grid.Changed = true;
                }
            });
        }

        private static bool Set(List<KeyValuePair<int, string>> cell, int at, int code, string value)
        {
            if (string.Equals(cell[at].Value, value, StringComparison.Ordinal))
            {
                return false;
            }

            cell[at] = new KeyValuePair<int, string>(code, value);
            return true;
        }

        // Where the tooltip (300) stands: after 1 LINKEDTABLEDATACELL_BEGIN and the cell's state; -1 where it does not.
        private static int TipAt(List<KeyValuePair<int, string>> cell)
        {
            int begin = cell.FindIndex(g => g.Key == 1 && g.Value.Trim() == "LINKEDTABLEDATACELL_BEGIN");
            return begin >= 0 && begin + 3 < cell.Count && cell[begin + 2].Key == 300 ? begin + 2 : -1;
        }

        // Where the whole number (91) stands: after the tooltip; -1 where it does not.
        private static int NumberAt(List<KeyValuePair<int, string>> cell)
        {
            int tip = TipAt(cell);
            return tip >= 0 && cell[tip + 1].Key == 91 ? tip + 1 : -1;
        }

        // Where 1 DATAMAP_BEGIN stands, its count after it, and its 309 DATAMAP_END; -1 where the cell has no such map.
        private static int MapAt(List<KeyValuePair<int, string>> cell, out int end)
        {
            int begin = cell.FindIndex(g => g.Key == 1 && g.Value.Trim() == "DATAMAP_BEGIN");
            end = begin < 0 ? -1 : cell.FindIndex(begin, g => g.Key == 309 && g.Value.Trim() == "DATAMAP_END");
            return end > begin + 1 && cell[begin + 1].Key == 90 && int.TryParse(cell[begin + 1].Value.Trim(), out _)
                ? begin
                : -1;
        }

        // The groups of the item of a key, from its 300 to after its 304 ACVALUE_END.
        private static bool FindItem(List<KeyValuePair<int, string>> cell, string key, out int from, out int to)
        {
            int begin = MapAt(cell, out int end);

            for (from = begin + 2; begin >= 0 && from + 1 < end; from = to)
            {
                to = cell.FindIndex(from, g => g.Key == 304 && g.Value.Trim() == "ACVALUE_END") + 1;

                if (to <= from || to > end)
                {
                    break;
                }

                if (
                    cell[from].Key == 300
                    && string.Equals(
                        DxfReader.Decode(DxfReader.Carets(cell[from].Value)),
                        key,
                        StringComparison.Ordinal
                    )
                )
                {
                    return true;
                }
            }

            to = from;
            return false;
        }
    }
}
