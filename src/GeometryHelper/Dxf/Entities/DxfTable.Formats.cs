using System;
using System.Collections.Generic;
using GeometryHelper.Export;

namespace GeometryHelper.Dxf
{
    // What the ACAD_TABLE has no groups for and AutoCAD 2021 draws a table with all the same: the linetype, the double line and
    // its spacing of each line of the grid, and the margins of a single cell, kept cell by cell in the TABLECONTENT
    // (CELLTABLEFORMAT) and kind of row by kind of row in the table style's CELLSTYLEMAP.
    public sealed partial class DxfTable
    {
        // The bits of the override flags (91) of a cell's TABLEFORMAT for the margins AutoCAD draws by: the one above and
        // below (the first 40) and the one left and right (the second).
        private const int VerticalMarginFlag = 0x800;
        private const int HorizontalMarginFlag = 0x400;

        // The bits of the override flags (90) of a GRIDFORMAT: the line single or double, its linetype and the spacing.
        private const int LineStyleFlag = 1;
        private const int LinetypeFlag = 4;
        private const int SpacingFlag = 32;

        /// <summary>
        /// The looks of a TABLEFORMAT the picture takes: for each of the six lines of a grid (by the edge mask 95 less its bit's
        /// place: top, inside across, bottom, left, inside down, right) the linetype's handle, the line style (1 single, 2
        /// double) and the spacing of a double line, and the two margins; null for each not given.
        /// </summary>
        private sealed class CellFormat
        {
            internal string[] Linetypes { get; } = new string[6];

            internal string[] LineStyles { get; } = new string[6];

            internal string[] Spacings { get; } = new string[6];

            internal double? VerticalMargin { get; set; }

            internal double? HorizontalMargin { get; set; }

            internal double? BottomMargin { get; set; }

            internal double? RightMargin { get; set; }
        }

        /// <summary>
        /// The formats the cells of the table hold in its TABLECONTENT, row by row, only what each overrides; null for a cell
        /// that overrides none of them, and for a table with no TABLECONTENT of its rows and columns. And the kind of row the
        /// TABLECONTENT gives each row by its built-in cell style (<paramref name="kinds"/>: 0 the title's, 1 the header's, 2
        /// the data's) is put over the one given, which is by the row's place: AutoCAD 2021 draws the third row of a table
        /// styled _HEADER with the margins and double lines of a header.
        /// </summary>
        private CellFormat[] CellFormats(int columns, int[] kinds)
        {
            int rows = kinds.Length;
            DxfItem content = IsResident ? ContentItem() : null;

            if (content == null)
            {
                return null;
            }

            ContentGrid grid = HeldContent(content, false)?.Grid ?? ContentGrid.Read(Item.File.MapTail(content));

            if (grid == null || grid.Rows.Count != rows)
            {
                return null;
            }

            CellFormat[] formats = null;

            for (int r = 0; r < rows; r++)
            {
                List<ContentGridCell> cells = grid.Rows[r].Cells;
                int style = WholeOf(StyleOf(grid.Rows[r]), 0);

                if (style >= 1 && style <= 3)
                {
                    kinds[r] = style - 1;
                }

                for (int c = 0; c < columns && c < cells.Count; c++)
                {
                    ContentGridCell cell = cells[c];
                    int length = cell.Length;
                    int at = 0;

                    while ((at = cell.NextCode(at, length, 300)) < length && !cell.IsAt(at, 300, "CELLTABLEFORMAT"))
                    {
                        at++;
                    }

                    CellFormat format =
                        at < length ? ReadFormat(cell.CodeAt, cell.ValueAt, at + 1, length, true) : null;

                    if (format != null)
                    {
                        if (formats == null)
                        {
                            formats = new CellFormat[rows * columns];
                        }

                        formats[r * columns + c] = format;
                    }
                }
            }

            return formats;
        }

        /// <summary>
        /// The formats the table style gives each kind of row, the title's, the header's and the data's, as its CELLSTYLEMAP
        /// holds them (the cell styles of the ids 1, 2 and 3); null for a kind with none.
        /// </summary>
        private CellFormat[] StyleFormats()
        {
            var formats = new CellFormat[3];
            DxfItem item = IsResident ? StyleItem() : null;
            var style = item == null ? null : OfObject(item) as DxfTableStyle;

            foreach (KeyValuePair<int, List<DxfTypedValue>> one in style?.CellStyleFormats() ?? NoCellStyles)
            {
                if (one.Key >= 1 && one.Key <= 3)
                {
                    List<DxfTypedValue> groups = one.Value;
                    formats[one.Key - 1] = ReadFormat(
                        i => groups[i].TypeCode,
                        i => groups[i].Value,
                        0,
                        groups.Count,
                        false
                    );
                }
            }

            return formats;
        }

        private static readonly List<KeyValuePair<int, List<DxfTypedValue>>> NoCellStyles =
            new List<KeyValuePair<int, List<DxfTypedValue>>>();

        /// <summary>
        /// The TABLEFORMAT that begins at or after a place of the groups; where <paramref name="overridden"/> asks, only what its
        /// flags say it overrides, else all it holds. Null where it gives nothing.
        /// </summary>
        private static CellFormat ReadFormat(
            Func<int, int> code,
            Func<int, string> value,
            int from,
            int to,
            bool overridden
        )
        {
            int i = from;

            while (i < to && !(code(i) == 1 && value(i).Trim() == "TABLEFORMAT_BEGIN"))
            {
                i++;
            }

            // Its kind (90), whether it holds anything (170), then the flags of what it overrides (91).
            if (i + 3 >= to || code(i + 2) != 170 || WholeOf(value(i + 2), 0) == 0 || code(i + 3) != 91)
            {
                return null;
            }

            int flags = WholeOf(value(i + 3), 0);
            CellFormat format = null;

            for (i += 4; i < to && !(code(i) == 309 && value(i).Trim() == "TABLEFORMAT_END"); i++)
            {
                if (code(i) == 1 && value(i).Trim() == "CELLMARGIN_BEGIN" && i + 2 < to)
                {
                    if (
                        (!overridden || (flags & VerticalMarginFlag) != 0)
                        && Numbers.TryRead(value(i + 1), out double vertical)
                        && vertical >= 0.0
                    )
                    {
                        (format ?? (format = new CellFormat())).VerticalMargin = vertical;
                    }

                    if (
                        (!overridden || (flags & HorizontalMarginFlag) != 0)
                        && Numbers.TryRead(value(i + 2), out double horizontal)
                        && horizontal >= 0.0
                    )
                    {
                        (format ?? (format = new CellFormat())).HorizontalMargin = horizontal;
                    }

                    if (
                        i + 4 < to
                        && (!overridden || (flags & MarginSideFlags[2]) != 0)
                        && Numbers.TryRead(value(i + 3), out double bottom)
                        && bottom >= 0.0
                    )
                    {
                        (format ?? (format = new CellFormat())).BottomMargin = bottom;
                    }

                    if (
                        i + 4 < to
                        && (!overridden || (flags & MarginSideFlags[3]) != 0)
                        && Numbers.TryRead(value(i + 4), out double right)
                        && right >= 0.0
                    )
                    {
                        (format ?? (format = new CellFormat())).RightMargin = right;
                    }
                }
                else if (code(i) == 95 && i + 2 < to && code(i + 1) == 302 && value(i + 1).Trim() == "GRIDFORMAT")
                {
                    int edges = WholeOf(value(i), 0);
                    int given = 0;
                    string lineStyle = null,
                        linetype = null,
                        spacing = null;

                    for (i += 2; i < to && !(code(i) == 309 && value(i).Trim() == "GRIDFORMAT_END"); i++)
                    {
                        switch (code(i))
                        {
                            case 90:
                                given = overridden ? WholeOf(value(i), 0) : LineStyleFlag | LinetypeFlag | SpacingFlag;
                                break;
                            case 91:
                                lineStyle = value(i).Trim();
                                break;
                            case 340:
                                linetype = value(i).Trim();
                                break;
                            case 40:
                                spacing = value(i);
                                break;
                        }
                    }

                    if ((given & (LineStyleFlag | LinetypeFlag | SpacingFlag)) == 0)
                    {
                        continue;
                    }

                    format = format ?? new CellFormat();

                    for (int line = 0; line < 6; line++)
                    {
                        if ((edges & (1 << line)) == 0)
                        {
                            continue;
                        }

                        format.LineStyles[line] = (given & LineStyleFlag) != 0 ? lineStyle : format.LineStyles[line];
                        format.Linetypes[line] =
                            (given & LinetypeFlag) != 0 && linetype != "0" ? linetype : format.Linetypes[line];

                        // A line made double and given no spacing holds the one it is drawn at all the same.
                        format.Spacings[line] =
                            (given & (LineStyleFlag | SpacingFlag)) != 0 ? spacing : format.Spacings[line];
                    }
                }
            }

            return format;
        }

        /// <summary>
        /// Scales the margins the TABLECONTENT holds, those of cells, columns, rows and the table (the six 40 after each
        /// CELLMARGIN_BEGIN), as AutoCAD 2021's <c>TransformBy</c> scales them: a cell of margins 0.7 and 0.4 scaled by 2 has
        /// 1.4 and 0.8. AutoCAD reads the margins of a table with a TABLECONTENT from it and not from the table's own (40, 41),
        /// so a format of the table that holds none (<c>170 0</c>) is given the table's, scaled, and so is the format of a cell
        /// whose kind of row the table's style gives margins of its own: a table of a style of margins 1 and 0.8 scaled by 2
        /// read <c>40 2.0</c> with its words still 1 from the sides before. <paramref name="margins"/> are the table's before
        /// scaling, left and right and above and below. Nothing for a table with no TABLECONTENT.
        /// </summary>
        private void ScaleContentMargins(double scale, double[] margins)
        {
            DxfItem content = IsResident ? ContentItem() : null;

            if (content == null)
            {
                return;
            }

            List<DxfTypedValue> all = Item.File.TailOf(content, 0);
            var groups = new List<KeyValuePair<int, string>>(all.Count);
            int first = -1;
            int left = 0;

            foreach (DxfTypedValue group in all)
            {
                string value = group.Value;

                if (left > 0 && group.TypeCode == 40 && Numbers.TryRead(value, out double margin))
                {
                    left--;
                    value = AsReal(margin * scale);
                }
                else if (group.TypeCode == 91 && value.Trim() == MarginsOnly)
                {
                    value = MarginsAndSpacing;
                    first = first < 0 ? groups.Count : first;
                }
                else
                {
                    left = group.TypeCode == 1 && value.Trim() == "CELLMARGIN_BEGIN" ? 6 : 0;
                    first = left > 0 && first < 0 ? groups.Count : first;
                }

                groups.Add(new KeyValuePair<int, string>(group.TypeCode, value));
            }

            if (!double.IsNaN(margins[0]) && !double.IsNaN(margins[1]))
            {
                int at = GiveMargins(groups, scale, margins);
                first = first < 0 || (at >= 0 && at < first) ? at : first;
            }

            if (first >= 0)
            {
                Item.File.ReplaceTail(content, first, groups.GetRange(first, groups.Count - first));
            }
        }

        /// <summary>
        /// Puts the margins, scaled, into each format of the TABLECONTENT that holds nothing and is to hold them: the table's
        /// (after <c>100 AcDbFormattedTableData</c>), and a cell's where its row's kind has margins other than the table's in
        /// its style. Gives the place of the first group changed; -1 where none was.
        /// </summary>
        private int GiveMargins(List<KeyValuePair<int, string>> groups, double scale, double[] margins)
        {
            bool Is(int i, int code, string text) => groups[i].Key == code && groups[i].Value.Trim() == text;

            ContentGrid grid = ContentGrid.Read(Item.File, ContentItem());
            CellFormat[] styled = StyleFormats();
            var formats = new List<KeyValuePair<int, double[]>>();
            int row = -1;

            for (int i = 0; i + 3 < groups.Count; i++)
            {
                if (Is(i, 301, "ROW"))
                {
                    row++;
                }
                else if (Is(i, 100, "AcDbFormattedTableData"))
                {
                    int at = i;

                    while (at + 3 < groups.Count && !Is(at, 1, "TABLEFORMAT_BEGIN"))
                    {
                        at++;
                    }

                    formats.Add(new KeyValuePair<int, double[]>(at, margins));
                    break;
                }
                else if (Is(i, 300, "CELLTABLEFORMAT") && grid != null && row >= 0 && row < grid.Rows.Count)
                {
                    // The kind of row is that of its built-in cell style, else of its place.
                    int style = WholeOf(StyleOf(grid.Rows[row]), 0);
                    DxfRowType type = RowType(row);
                    int kind =
                        style >= 1 && style <= 3 ? style - 1
                        : type == DxfRowType.TitleRow ? 0
                        : type == DxfRowType.HeaderRow ? 1
                        : 2;
                    var own = new[]
                    {
                        styled[kind]?.HorizontalMargin ?? margins[0],
                        styled[kind]?.VerticalMargin ?? margins[1],
                    };

                    if (
                        Math.Abs(own[0] - margins[0]) > Tolerance.Default.EqualPoint
                        || Math.Abs(own[1] - margins[1]) > Tolerance.Default.EqualPoint
                    )
                    {
                        formats.Add(new KeyValuePair<int, double[]>(i + 1, own));
                    }
                }
            }

            bool metric = Item.File.Database == null || Item.File.Database.Measurement == DxfMeasurementValue.Metric;
            double standard = metric ? 4.5 : 0.18;
            int changed = -1;

            // From the last on, so that the places of those before stay.
            for (int k = formats.Count - 1; k >= 0; k--)
            {
                int at = formats[k].Key;

                // A format that holds something (170 1) has its margins, or none to be given.
                if (
                    at + 3 >= groups.Count
                    || !Is(at, 1, "TABLEFORMAT_BEGIN")
                    || groups[at + 2].Key != 170
                    || WholeOf(groups[at + 2].Value, 1) != 0
                )
                {
                    continue;
                }

                int end = at + 3;

                while (end < groups.Count && !Is(end, 309, "TABLEFORMAT_END"))
                {
                    end++;
                }

                if (end == groups.Count)
                {
                    continue;
                }

                groups.RemoveRange(at + 2, end - at - 2);
                groups.InsertRange(
                    at + 2,
                    MarginFormat(
                        AsReal(formats[k].Value[1] * scale),
                        AsReal(formats[k].Value[0] * scale),
                        AsReal(standard * scale),
                        AsReal(standard)
                    )
                );
                changed = at;
            }

            return changed;
        }

        // The flags of a format that overrides the four margins alone (0x400 to 0x2000), and those two spacings too (0x20000,
        // 0x40000), which AutoCAD 2021 gives a table it scales: its Borders.Vertical.Margin of 0.18 read 1.08 scaled by 6.
        private const string MarginsOnly = "15360";
        private const string MarginsAndSpacing = "408576";

        /// <summary>
        /// A format that overrides the four margins and two spacings (<c>91 408576</c>), as AutoCAD 2021 writes a scaled
        /// table's, from its 170 to before its TABLEFORMAT_END.
        /// </summary>
        private static IEnumerable<KeyValuePair<int, string>> MarginFormat(
            string vertical,
            string horizontal,
            string spacing,
            string height
        )
        {
            KeyValuePair<int, string> G(int code, string value) => new KeyValuePair<int, string>(code, value);

            return new[]
            {
                G(170, "1"),
                G(91, MarginsAndSpacing),
                G(92, "0"),
                G(62, "257"),
                G(93, "1"),
                G(300, "CONTENTFORMAT"),
                G(1, "CONTENTFORMAT_BEGIN"),
                G(90, "0"),
                G(91, "0"),
                G(92, "512"),
                G(93, "0"),
                G(300, ""),
                G(40, "0.0"),
                G(140, "1.0"),
                G(94, "1"),
                G(62, "0"),
                G(340, "0"),
                G(144, height),
                G(309, "CONTENTFORMAT_END"),
                G(171, "1"),
                G(301, "MARGIN"),
                G(1, "CELLMARGIN_BEGIN"),
                G(40, vertical),
                G(40, horizontal),
                G(40, vertical),
                G(40, horizontal),
                G(40, spacing),
                G(40, spacing),
                G(309, "CELLMARGIN_END"),
                G(94, "0"),
            };
        }

        /// <summary>The names of the drawing's linetypes by their handles, the letters of a handle in either case.</summary>
        private Dictionary<string, string> LinetypeNames()
        {
            var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (DxfLinetypeTableRecord record in Item.File.Database.LinetypeTable)
            {
                names[record.Handle] = record.Name;
            }

            return names;
        }
    }
}
