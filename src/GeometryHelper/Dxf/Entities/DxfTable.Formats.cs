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
