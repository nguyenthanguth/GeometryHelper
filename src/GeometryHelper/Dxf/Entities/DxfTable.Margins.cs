using System;
using System.Collections.Generic;
using System.Globalization;
using GeometryHelper.Export;
using GeometryHelper.Internal;

namespace GeometryHelper.Dxf
{
    // The margins a cell's content is drawn with, and one override of the table's own taken back.
    public sealed partial class DxfTable
    {
        // What CellMargins worked out last, kept while the drawing is not changed, as StyleMargins keeps the style's: an
        // editor asks for the margins of every cell of a table in turn.
        private CellMarginRules _cellMargins;

        /// <summary>
        /// The margins of a cell's content left and right (<paramref name="across"/>) and above and below
        /// (<paramref name="down"/>) as <see cref="RecomputeTableBlock"/> draws it, those of the block of merged cells it is
        /// in: the cell's own (its TABLECONTENT), else the table's own, else those its table style's CELLSTYLEMAP gives the
        /// kind of row where they are not AutoCAD's Standard's, else the style's. A table of a style of margins 1 by 0.8 whose
        /// map gives the data rows 2.5 by 2 draws its title 1 by 0.8 and its data 2.5 by 2.
        /// </summary>
        internal void CellMargins(int row, int column, out double across, out double down)
        {
            DxfFile file = Item.File;
            int edits = IsResident ? file.EditCount : -1;
            CellMarginRules rules = _cellMargins;

            if (rules == null || edits < 0 || rules.Edits != edits || !ReferenceEquals(rules.File, file))
            {
                rules = ReadMarginRules(file, edits);
                _cellMargins = rules;
            }

            CheckIndex(row, rules.Rows, nameof(row), "row");
            CheckIndex(column, rules.Columns, nameof(column), "column");
            int owner = rules.Owners[row * rules.Columns + column];
            rules.Of(owner, out across, out down);
        }

        private CellMarginRules ReadMarginRules(DxfFile file, int edits)
        {
            Layout layout = Read();
            int rows = layout.RowAt.Count;
            int columns = layout.ColumnAt.Count;
            int[] formatKinds = RowKindsByPlace(rows);
            CellFormat[] formats = CellFormats(columns, formatKinds);
            var rules = new CellMarginRules(this, formats, StyleFormats(), formatKinds, columns)
            {
                Rows = rows,
                Owners = Owners(layout),
                Edits = edits,
                File = file,
            };
            return rules;
        }

        // The kind of each row as RowType tells it: the title (0) first and the header (1) next, where the table shows them,
        // the rest data (2).
        private int[] RowKindsByPlace(int rows)
        {
            var kinds = new int[rows];
            bool titleOn = !IsTitleSuppressed;
            bool headerOn = !IsHeaderSuppressed;

            for (int r = 0; r < rows; r++)
            {
                int first = titleOn ? 1 : 0;
                kinds[r] =
                    titleOn && r == 0 ? 0
                    : headerOn && r == first ? 1
                    : 2;
            }

            return kinds;
        }

        // The top left cell of the block of merged cells each cell is in, by row * columns + column.
        private static int[] Owners(Layout layout)
        {
            int rows = layout.RowAt.Count;
            int columns = layout.ColumnAt.Count;
            int count = Math.Min(rows * columns, layout.CellStart.Count);
            var owner = new int[rows * columns];
            int[] spans = layout.Spans();

            for (int k = 0; k < owner.Length; k++)
            {
                owner[k] = k;
            }

            for (int k = 0; k < count; k++)
            {
                int width = Math.Max(1, spans[2 * k]);
                int height = Math.Max(1, spans[2 * k + 1]);

                if ((width > 1 || height > 1) && owner[k] == k)
                {
                    int r0 = k / columns;
                    int c0 = k % columns;

                    for (int r = r0; r <= LastOfSpan(r0, height, rows); r++)
                    {
                        for (int c = c0; c <= LastOfSpan(c0, width, columns); c++)
                        {
                            owner[r * columns + c] = k;
                        }
                    }
                }
            }

            return owner;
        }

        /// <summary>
        /// Takes back one thing the table holds of its own over its table style, one of those a scaled or mirrored table is
        /// given: the flow direction, a cell margin or the text height of a kind of row. The table is left with its style's,
        /// its cells untouched; a margin's place in the TABLECONTENT, which AutoCAD reads before the table's own, is the
        /// style's again. A table of a style of margins 1 by 0.8 scaled by 2 holds 2 by 1.6 of its own, and after both are
        /// taken back reads 1 by 0.8. The others are <see cref="ClearTableStyleOverrides(int)"/>'s; nothing is done where
        /// the table holds none of its own.
        /// </summary>
        /// <exception cref="ArgumentException">Thrown for any other override.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the table is erased.</exception>
        internal void RemoveTableStyleOverride(DxfTableStyleOverride held)
        {
            int code;

            switch (held)
            {
                case DxfTableStyleOverride.FlowDirection:
                    code = 70;
                    break;
                case DxfTableStyleOverride.HorizontalCellMargin:
                    code = 40;
                    break;
                case DxfTableStyleOverride.VerticalCellMargin:
                    code = 41;
                    break;
                case DxfTableStyleOverride.TitleRowTextHeight:
                case DxfTableStyleOverride.HeaderRowTextHeight:
                case DxfTableStyleOverride.DataRowTextHeight:
                    code = 140;
                    break;
                default:
                    throw new ArgumentException(
                        "The override " + held + " is not taken back on its own; ClearTableStyleOverrides takes all.",
                        nameof(held)
                    );
            }

            if (Array.IndexOf(TableStyleOverrides(), held) < 0)
            {
                return;
            }

            CheckEditable();
            DxfDimGroups g = ReadToWrite().Groups;
            DropOwn(g, code, (int)held - 1);
            g.Write(Order);

            if (code == 40 || code == 41)
            {
                RestoreContentMargins(code == 40 ? 1 : 0, StyleMargins()[code - 40]);
            }
        }

        // Takes the table's own group of a code out of its head and from behind its cells, with its bit of 93; an override's
        // number less one is that bit, and its rank among the table's own groups, which tells the three heights of 140 apart.
        private void DropOwn(DxfDimGroups g, int code, int rank)
        {
            var layout = new Layout(g);
            bool cells = layout.CellStart.Count > 0;
            int headTo = cells ? layout.CellStart[0] : layout.CellsEnd;
            int tailFrom = cells ? layout.CellsEnd : g.List.Count;
            int[] headRanks = HeadRanks(g, headTo, out int headFrom, out int headEnd);
            int[] tailRanks = TailRanks(g, headTo, tailFrom, out int tailEnd);
            bool Is(int i, int at) => g.List[i].Key == code && (code != 140 || at == rank);

            // From the last back, so that the places of those before stay.
            for (int i = tailEnd - 1; i >= tailFrom; i--)
            {
                if (Is(i, tailRanks[i - tailFrom]))
                {
                    g.RemoveAt(i);
                }
            }

            for (int i = headEnd - 1; i >= headFrom; i--)
            {
                if (Is(i, headRanks[i - headFrom]))
                {
                    g.RemoveAt(i);
                    headTo--;
                }
            }

            var head = new DxfDimGroups.Range(g.Sub.From, headTo);

            if (g.Find(93, head) >= 0)
            {
                g.Set(93, (g.Whole(93, head, 0) & ~(1 << rank)).ToString(CultureInfo.InvariantCulture), head, Order);
            }
        }

        // Puts the style's margin, left and right (side 1) or above and below (0), back into the formats of the TABLECONTENT
        // that hold margins and nothing else, as ScaleContentMargins gives them to a scaled table; a format that then holds
        // only the style's own is left holding nothing (170 0), as it was before.
        private void RestoreContentMargins(int side, double margin)
        {
            DxfItem content = IsResident ? ContentItem() : null;

            if (content == null)
            {
                return;
            }

            List<DxfTypedValue> all = Item.File.TailOf(content, 0);
            var groups = new List<KeyValuePair<int, string>>(all.Count);

            foreach (DxfTypedValue group in all)
            {
                groups.Add(new KeyValuePair<int, string>(group.TypeCode, group.Value));
            }

            var form = new List<KeyValuePair<int, string>>(MarginFormat("", "", "", ""));
            double[] style = StyleMargins();
            CellFormat[] styled = StyleFormats();
            ContentGrid grid = ContentGrid.Read(Item.File, content);
            int row = -1;
            var found = new List<KeyValuePair<int, int>>();

            for (int i = 0; i + 3 < groups.Count; i++)
            {
                if (groups[i].Key == 301 && groups[i].Value.Trim() == "ROW")
                {
                    row++;
                    continue;
                }

                if (
                    groups[i].Key != 1
                    || groups[i].Value.Trim() != "TABLEFORMAT_BEGIN"
                    || !IsMargins(groups, i + 2, form)
                )
                {
                    continue;
                }

                // The kind of row whose margins a cell's format stands for; -1 for the table's own format.
                int kind = -1;

                if (i > 0 && groups[i - 1].Value.Trim() == "CELLTABLEFORMAT" && grid != null && row < grid.Rows.Count)
                {
                    int cellStyle = row < 0 ? 0 : WholeOf(StyleOf(grid.Rows[row]), 0);
                    DxfRowType type = RowType(Math.Max(0, row));
                    kind =
                        cellStyle >= 1 && cellStyle <= 3 ? cellStyle - 1
                        : type == DxfRowType.TitleRow ? 0
                        : type == DxfRowType.HeaderRow ? 1
                        : 2;
                }

                found.Add(new KeyValuePair<int, int>(i + 2, kind));
            }

            int first = -1;

            // From the last on, so that the places of those before stay.
            for (int k = found.Count - 1; k >= 0; k--)
            {
                int at = found[k].Key;
                int kind = found[k].Value;
                int margins = at + form.FindIndex(g => g.Key == 1 && g.Value == "CELLMARGIN_BEGIN") + 1;
                double? Of(int direction) =>
                    kind < 0 ? null
                    : direction == 0 ? styled[kind]?.VerticalMargin
                    : styled[kind]?.HorizontalMargin;
                double[] wanted = { Of(0) ?? style[1], Of(1) ?? style[0] };
                wanted[side] = Of(side) ?? margin;

                bool back = true;

                for (int n = 0; n < 4; n++)
                {
                    if (n % 2 == side)
                    {
                        groups[margins + n] = new KeyValuePair<int, string>(40, AsReal(wanted[side]));
                    }

                    back &=
                        Numbers.TryRead(groups[margins + n].Value, out double value)
                        && Math.Abs(value - wanted[n % 2]) <= Tolerance.Default.EqualPoint;
                }

                if (back)
                {
                    groups.RemoveRange(at, form.Count);
                    groups.Insert(at, new KeyValuePair<int, string>(170, "0"));
                }

                first = at;
            }

            if (first >= 0)
            {
                Item.File.ReplaceTail(content, first, groups.GetRange(first, groups.Count - first));
            }
        }

        // Whether the groups from a place on are a format of margins alone, as MarginFormat makes it, then its end.
        private static bool IsMargins(
            List<KeyValuePair<int, string>> groups,
            int at,
            List<KeyValuePair<int, string>> form
        )
        {
            if (at + form.Count >= groups.Count || groups[at + form.Count].Value.Trim() != "TABLEFORMAT_END")
            {
                return false;
            }

            for (int i = 0; i < form.Count; i++)
            {
                if (groups[at + i].Key != form[i].Key)
                {
                    return false;
                }
            }

            return groups[at + 1].Value.Trim() == MarginsAndSpacing;
        }

        // The margins of the cells of a table: the values read once, then asked for a cell at a time.
        private sealed class CellMarginRules
        {
            // AutoCAD's margin of a kind the style's map gives none, where its data rows have margins of their own.
            private const double DefaultCellMargin = 0.06;

            private readonly CellFormat[] _formats;
            private readonly CellFormat[] _styled;
            private readonly int[] _kinds;
            private readonly int _columns;
            private readonly double _across;
            private readonly double _down;
            private readonly bool _ownAcross;
            private readonly bool _ownDown;
            private readonly double _standard;

            internal CellMarginRules(
                DxfTable table,
                CellFormat[] formats,
                CellFormat[] styled,
                int[] formatKinds,
                int columns
            )
            {
                _formats = formats;
                _styled = styled;
                _kinds = formatKinds;
                _columns = columns;
                _across = table.HorizontalCellMargin;
                _down = table.VerticalCellMargin;
                _ownAcross = table.TableReal(40, double.NaN) >= 0.0;
                _ownDown = table.TableReal(41, double.NaN) >= 0.0;
                _standard = table.StandardMargin();
            }

            internal int Rows { get; set; }

            internal int Columns => _columns;

            internal int[] Owners { get; set; }

            internal int Edits { get; set; }

            internal DxfFile File { get; set; }

            // The margins of the cell of an index, row * columns + column: the block's top left one for merged cells.
            internal void Of(int index, out double across, out double down)
            {
                CellFormat format = _formats?[index];
                int kind = _kinds[index / _columns];
                across = Margin(
                    format?.HorizontalMargin,
                    _ownAcross,
                    _styled[kind]?.HorizontalMargin,
                    _styled[2]?.HorizontalMargin,
                    _across
                );
                down = Margin(
                    format?.VerticalMargin,
                    _ownDown,
                    _styled[kind]?.VerticalMargin,
                    _styled[2]?.VerticalMargin,
                    _down
                );
            }

            // One side of a cell's margins: its own, else the table's and the style's for the pair it is of (top and bottom as
            // the top, left and right as the left), the style's own right or bottom for its kind of row where the table has none.
            internal double Side(int index, int side)
            {
                CellFormat format = _formats?[index];
                int kind = _kinds[index / _columns];
                double? own =
                    side == 0 ? format?.VerticalMargin
                    : side == 1 ? format?.HorizontalMargin
                    : side == 2 ? format?.BottomMargin
                    : format?.RightMargin;

                if (own.HasValue)
                {
                    return own.Value;
                }

                if (side == 0 || side == 2)
                {
                    double? ofKind = side == 0 ? _styled[kind]?.VerticalMargin : _styled[kind]?.BottomMargin;
                    double? ofData = side == 0 ? _styled[2]?.VerticalMargin : _styled[2]?.BottomMargin;
                    return Margin(null, _ownDown, ofKind, ofData, _down);
                }

                double? across = side == 1 ? _styled[kind]?.HorizontalMargin : _styled[kind]?.RightMargin;
                double? data = side == 1 ? _styled[2]?.HorizontalMargin : _styled[2]?.RightMargin;
                return Margin(null, _ownAcross, across, data, _across);
            }

            // A cell's margin: its own, else the table's own, else the one the style gives its kind of row where that is not
            // AutoCAD's own Standard's, else the style's. Where the style's data rows have margins of their own, the style's
            // (40, 41) are theirs, and a kind the map gives none has AutoCAD's 0.06.
            private double Margin(double? cell, bool own, double? ofKind, double? ofData, double table)
            {
                bool Own(double? margin) =>
                    margin.HasValue && Math.Abs(margin.Value - _standard) > Tolerance.Default.EqualPoint;

                return cell
                    ?? (
                        own ? table
                        : Own(ofKind) ? ofKind.Value
                        : Own(ofData) ? DefaultCellMargin
                        : table
                    );
            }
        }
    }
}
