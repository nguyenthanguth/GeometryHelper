using System;
using System.Collections.Generic;
using System.Globalization;
using GeometryHelper.Export;

namespace GeometryHelper.Dxf
{
    // The TABLECONTENT, TABLEGEOMETRY and round trip AutoCAD 2021 makes of a table when it reads the file, made when the
    // drawing is saved (DxfDatabase.Save(string)), so that AutoCAD has nothing to build or mend.
    //
    // AutoCAD gives every table of a file that holds none its extension dictionary, with ACAD_XREC_ROUNDTRIP and in it
    // the XRECORD of ACAD_ROUNDTRIP_2008_TABLE_ENTITY: the TABLECONTENT of the table's columns and rows, each cell with
    // its content (value, format) and its look (alignment, fill, the lines it sets), and the TABLEGEOMETRY of its cells. What a
    // cell holds is read from the cell's own groups as AutoCAD reads them.
    public sealed partial class DxfTable
    {
        // A cell's flags of overrides as AutoCAD's own content format names them (the 90 of its CONTENTFORMAT): the kind and the
        // format of the value, the turn, the text colour, style and height.
        private const int ContentKind = 3;
        private const int ContentRotation = 4;
        private const int ContentColour = 32;
        private const int ContentTextStyle = 64;
        private const int ContentHeight = 128;

        // And the 91 of its table format: the alignment and the fill.
        private const int FormatAlignment = 16;
        private const int FormatFill = 512;

        // The edges of a cell (top 0, right 1, bottom 2, left 3) in the order AutoCAD lists the lines of a cell in its TABLEFORMAT:
        // the top, the bottom, the left and the right, each by the number of its line (95).
        private static readonly int[] ListedEdges = { 0, 2, 3, 1 };
        private static readonly int[] ListedLines = { 1, 4, 8, 32 };

        /// <summary>
        /// Whether AutoCAD 2021 builds a TABLECONTENT for the table when it reads the file: a table of a drawing of R2007 or later
        /// that has no extension dictionary.
        /// </summary>
        internal bool NeedsContent =>
            Item != null && !IsErased && Item.File.Supports(1021) && Item.File.ExtensionDictionaryOf(Item) == null;

        /// <summary>
        /// Makes the table's extension dictionary, its XRECORD of <c>ACAD_ROUNDTRIP_2008_TABLE_ENTITY</c>, its TABLECONTENT and
        /// its TABLEGEOMETRY as AutoCAD 2021 makes them, lists the table and its style in ACDB_RECOMPOSE_DATA and makes the
        /// classes. A table whose cells hold more than text and values AutoCAD keeps in its content (a block, a field, a link),
        /// or that holds overrides of its own, is left as it is.
        /// </summary>
        /// <param name="styleHandle">The handle of the table style the table names or takes (the drawing's Standard); null where there is none.</param>
        /// <returns>Whether the table was given them.</returns>
        internal bool MakeContent(out string styleHandle)
        {
            styleHandle = null;

            if (!NeedsContent)
            {
                return false;
            }

            Layout layout = Read();

            if (!Holds(layout) || TableStyleOverrides().Length > 0 || !HoldsCells(layout))
            {
                return false;
            }

            string style = StyleHandle();
            styleHandle = style == "0" ? null : style;

            // The kinds of rows are read now: the record is written below, and the layout read of it anew for each.
            var kinds = new DxfRowType[layout.Rows];

            for (int r = 0; r < kinds.Length; r++)
            {
                kinds[r] = RowType(r);
            }

            DxfFile file = Item.File;
            var blocks = new CellBlocks(file);
            MakeExtensionDictionary(file, Item, false);
            DxfItem record = ExtensionDictionary.Add("ACAD_XREC_ROUNDTRIP", "XRECORD", b =>
            {
                b.Group(100, "AcDbXrecord");
                b.Group(280, "1");
                b.Group(102, "ACAD_ROUNDTRIP_2008_TABLE_ENTITY");
                b.Group(360, "0");
                b.Group(70, "2");
                b.Group(90, "1");
                b.Group(10, "0.0");
                b.Group(20, "0.0");
                b.Group(30, "0.0");
                b.Group(90, "0");
                b.Group(90, layout.Columns.ToString(CultureInfo.InvariantCulture));
                b.Group(361, "0");
            });
            DxfItem made = file.AddObject("TABLECONTENT", null, b =>
            {
                b.Group(330, record.Handle);
                b.Group(100, "AcDbLinkedData");
                b.Group(1, string.Empty);
                b.Group(300, string.Empty);
                b.Group(100, "AcDbLinkedTableData");
                b.Reserve((int)Math.Min(1 << 27, (long)layout.Rows * layout.Columns * 1100 + 4096));
                WriteContent(b, layout, style, kinds, blocks);
            });
            DxfItem geometry = file.AddObject("TABLEGEOMETRY", null, b =>
            {
                b.Group(330, record.Handle);
                b.Group(100, "AcDbTableGeometry");
                b.Group(90, layout.Rows.ToString(CultureInfo.InvariantCulture));
                b.Group(91, layout.Columns.ToString(CultureInfo.InvariantCulture));
                b.Group(92, (layout.Rows * layout.Columns).ToString(CultureInfo.InvariantCulture));

                for (int k = 0; k < layout.Rows * layout.Columns; k++)
                {
                    b.Bytes(blocks.Geometry);
                }
            });

            // The lines of the cells are written once the TABLECONTENT has been made from the cells as they were.
            NormalizeEdges(layout, style, kinds);

            // The XRECORD's 360 and 361 made the TABLECONTENT's and the TABLEGEOMETRY's, their handles known now.
            IReadOnlyList<DxfTypedValue> now = file.GroupsOf(record);
            int at = 0;

            while (at < now.Count && !(now[at].TypeCode == 360 && now[at].Value.Trim() == "0"))
            {
                at++;
            }

            List<KeyValuePair<int, string>> tail = file.TailOf(record, at)
                .ConvertAll(g => new KeyValuePair<int, string>(g.TypeCode, g.Value));
            tail[0] = new KeyValuePair<int, string>(360, file.HandleOfObject(made));
            tail[tail.Count - 1] = new KeyValuePair<int, string>(361, file.HandleOfObject(geometry));
            file.ReplaceTail(record, at, tail);
            Recompose(style);
            file.AddClass("TABLECONTENT", "AcDbTableContent", 1152);
            file.AddClass("TABLEGEOMETRY", "AcDbTableGeometry", 1152);
            file.CountClassBy("TABLECONTENT", 1);
            file.CountClassBy("TABLEGEOMETRY", 1);
            return true;
        }

        /// <summary>Whether every cell of the table is one the content is built for here (<see cref="HoldsText"/>).</summary>
        private static bool HoldsCells(Layout layout)
        {
            for (int r = 0; r < layout.Rows; r++)
            {
                for (int c = 0; c < layout.Columns; c++)
                {
                    if (!HoldsText(layout.CellAt(r, c)))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        /// <summary>
        /// Writes the groups of a TABLECONTENT for the table as it stands, from the count of its columns on, as AutoCAD 2021
        /// builds it from an ACAD_TABLE it reads: each column of its width, each row of its kind (1 the title, 2 the header, 3
        /// data) and height and of one cell for each column, each cell with the checksum of its text, its content, its look and
        /// its lines; the merged cells; the table style. The groups every cell repeats are one block written once, so that a
        /// table of 10 000 cells is not 1 000 000 groups in lists first. The table's cells are those of <paramref name="layout"/>
        /// as they were read: none of them is written yet.
        /// </summary>
        private void WriteContent(DxfFile.Builder b, Layout layout, string style, DxfRowType[] kinds, CellBlocks blocks)
        {
            int rows = layout.Rows;
            int columns = layout.Columns;
            string[][][] edges = ContentEdges(layout);
            b.Group(90, columns);

            foreach (int place in layout.ColumnAt)
            {
                foreach (
                    KeyValuePair<int, string> group in ColumnGroups(ContentNumber(layout.Groups.List[place].Value))
                )
                {
                    b.Group(group.Key, group.Value);
                }
            }

            b.Group(91, rows);
            var merges = new List<int[]>();

            for (int r = 0; r < rows; r++)
            {
                b.Group(301, "ROW");
                b.Group(1, "LINKEDTABLEDATAROW_BEGIN");
                b.Group(90, columns);

                for (int c = 0; c < columns; c++)
                {
                    CellView cell = layout.CellAt(r, c);
                    WriteCell(b, blocks, cell, edges[r * columns + c]);
                    int wide = cell.Whole(175, 0);
                    int high = cell.Whole(176, 0);

                    if (wide > 1 || high > 1)
                    {
                        merges.Add(new[] { r, c, LastOfSpan(r, high, rows), LastOfSpan(c, wide, columns) });
                    }
                }

                DxfRowType type = kinds[r];
                string kind =
                    type == DxfRowType.TitleRow ? "1"
                    : type == DxfRowType.HeaderRow ? "2"
                    : "3";

                foreach (
                    KeyValuePair<int, string> group in RowTail(
                        kind,
                        ContentNumber(layout.Groups.List[layout.RowAt[r]].Value)
                    )
                )
                {
                    b.Group(group.Key, group.Value);
                }
            }

            var rest = new List<KeyValuePair<int, string>>
            {
                G(92, 0),
                G(100, "AcDbFormattedTableData"),
                G(300, "TABLEFORMAT"),
                G(1, "TABLEFORMAT_BEGIN"),
                G(90, 4),
                G(170, 0),
                G(309, "TABLEFORMAT_END"),
            };
            ContentGrid.AddMerges(rest, merges);
            rest.Add(G(100, "AcDbTableContent"));
            rest.Add(G(340, style));

            foreach (KeyValuePair<int, string> group in rest)
            {
                b.Group(group.Key, group.Value);
            }
        }

        private static KeyValuePair<int, string> G(int code, string value) =>
            new KeyValuePair<int, string>(code, value);

        /// <summary>Whether a cell is one the content is built for here: a text cell with a value, no link, no field, no block.</summary>
        private static bool HoldsText(CellView cell) =>
            cell.Whole(171, 1) == (int)DxfTableCellType.TextCell
            && cell.Whole(92, 0) == 0
            && cell.Head(344) == null
            && cell.ValueFrom >= 0
            && cell.ValueTo >= 0;

        /// <summary>
        /// The groups every cell of the TABLECONTENT repeats as AutoCAD 2021 builds them, each run of them written once as the
        /// bytes the table's file writes them in (its line end and padding), and the cell's look where it has none of its own.
        /// </summary>
        private sealed class CellBlocks
        {
            internal CellBlocks(DxfFile file)
            {
                // The cell from its 300 CELL to the 90 of its checksum's value, and from after the checksum to its 92 of no link.
                Head = Block(
                    file,
                    G(300, "CELL"),
                    G(1, "LINKEDTABLEDATACELL_BEGIN"),
                    G(90, "0"),
                    G(300, string.Empty),
                    G(91, "0"),
                    G(301, "CUSTOMDATA"),
                    G(1, "DATAMAP_BEGIN"),
                    G(90, "1"),
                    G(300, "ACAD_ROUNDTRIP_2008_CELL_CHECKSUM"),
                    G(301, "DATAMAP_VALUE"),
                    G(93, "2"),
                    G(90, "2")
                );
                Middle = Block(
                    file,
                    G(94, "0"),
                    G(300, string.Empty),
                    G(302, string.Empty),
                    G(304, "ACVALUE_END"),
                    G(309, "DATAMAP_END"),
                    G(92, "0")
                );
                ContentOpen = Block(
                    file,
                    G(95, "1"),
                    G(302, "CONTENT"),
                    G(1, "CELLCONTENT_BEGIN"),
                    G(90, "1"),
                    G(300, "VALUE")
                );
                ContentMid = Block(
                    file,
                    G(91, "0"),
                    G(309, "CELLCONTENT_END"),
                    G(1, "FORMATTEDCELLCONTENT_BEGIN"),
                    G(170, "1"),
                    G(300, "CONTENTFORMAT"),
                    G(1, "CONTENTFORMAT_BEGIN")
                );
                ContentClose = Block(file, G(309, "CONTENTFORMAT_END"), G(309, "FORMATTEDCELLCONTENT_END"));
                CellEnd = Block(file, G(309, "LINKEDTABLEDATACELL_END"));
                LookOpen = Block(
                    file,
                    G(1, "FORMATTEDTABLEDATACELL_BEGIN"),
                    G(300, "CELLTABLEFORMAT"),
                    G(1, "TABLEFORMAT_BEGIN"),
                    G(90, "1"),
                    G(170, "1")
                );
                LookNoFlags = Block(file, G(92, "0"));
                LookFormat = Block(
                    file,
                    G(93, "1"),
                    G(300, "CONTENTFORMAT"),
                    G(1, "CONTENTFORMAT_BEGIN"),
                    G(90, "0"),
                    G(91, "0"),
                    G(92, "512"),
                    G(93, "0"),
                    G(300, string.Empty),
                    G(40, "0.0"),
                    G(140, "1.0")
                );
                LookFormatEnd = Block(
                    file,
                    G(62, "0"),
                    G(340, "0"),
                    G(144, "0.18"),
                    G(309, "CONTENTFORMAT_END"),
                    G(171, "0")
                );
                LookClose = Block(file, G(309, "TABLEFORMAT_END"), G(309, "FORMATTEDTABLEDATACELL_END"));
                Tail = Block(file, G(1, "TABLECELL_BEGIN"), G(90, "0"), G(91, "0"), G(309, "TABLECELL_END"));
                Geometry = Block(file, G(93, "0"), G(40, "0.0"), G(41, "0.0"), G(330, "0"), G(94, "0"));
            }

            internal byte[] Head { get; }

            internal byte[] Middle { get; }

            internal byte[] ContentOpen { get; }

            internal byte[] ContentMid { get; }

            internal byte[] ContentClose { get; }

            internal byte[] CellEnd { get; }

            internal byte[] LookOpen { get; }

            internal byte[] LookNoFlags { get; }

            internal byte[] LookFormat { get; }

            internal byte[] LookFormatEnd { get; }

            internal byte[] LookClose { get; }

            internal byte[] Tail { get; }

            /// <summary>The cell of a TABLEGEOMETRY before the table is laid out: no size, no owner.</summary>
            internal byte[] Geometry { get; }

            private static byte[] Block(DxfFile file, params KeyValuePair<int, string>[] groups)
            {
                var b = new DxfFile.Builder(file);

                foreach (KeyValuePair<int, string> group in groups)
                {
                    b.Group(group.Key, group.Value);
                }

                return b.ToArray();
            }
        }

        /// <summary>
        /// Writes one cell of the TABLECONTENT as AutoCAD 2021 builds it from the cell of the ACAD_TABLE: its checksum, its
        /// content (the cell's value as it stands, and its format: the kind of the value, its turn, text colour, text style and
        /// height) unless a merged block hides the cell, its look (alignment, fill) and the lines it sets.
        /// </summary>
        private void WriteCell(DxfFile.Builder b, CellBlocks blocks, CellView cell, string[][] edges)
        {
            bool hidden = cell.Whole(173, 0) == 1;
            b.Bytes(blocks.Head);
            b.Group(140, hidden ? "0.0" : Checksum(cell.Words()));
            b.Bytes(blocks.Middle);

            if (hidden)
            {
                b.Group(95, 0);
            }
            else
            {
                b.Bytes(blocks.ContentOpen);
                IReadOnlyList<KeyValuePair<int, string>> value = cell.Groups.List;

                for (int i = cell.ValueFrom + 1; i <= cell.ValueTo; i++)
                {
                    b.Group(value[i].Key, value[i].Value);
                }

                b.Bytes(blocks.ContentMid);
                WriteContentFormat(b, cell, cell.Flags ?? 0);
                b.Bytes(blocks.ContentClose);
            }

            b.Bytes(blocks.CellEnd);
            WriteCellFormat(b, blocks, cell, edges);
            b.Bytes(blocks.Tail);
        }

        /// <summary>Writes the CONTENTFORMAT of a cell's content: its flags, the unit, kind and format of its value, its turn, colour, text style and height.</summary>
        private void WriteContentFormat(DxfFile.Builder b, CellView cell, int flags)
        {
            int mask = (flags & 0x40000) != 0 ? ContentKind : 0;
            string turn = cell.Head(145);
            double angle = 0.0;
            bool turned = turn != null && Numbers.TryRead(turn, out angle) && Guard.IsFinite(angle) && angle != 0.0;
            string colour = cell.Override(64, 0x08);
            string textStyle = cell.Override(7, 0x10);
            string height = cell.Override(140, 0x20);
            mask |= turned ? ContentRotation : 0;
            mask |= colour != null ? ContentColour : 0;
            mask |= textStyle != null ? ContentTextStyle : 0;
            mask |= height != null ? ContentHeight : 0;
            string kind = "512";
            string unit = "0";
            string pattern = string.Empty;

            for (int i = cell.ValueFrom + 1; i < cell.ValueTo; i++)
            {
                KeyValuePair<int, string> group = cell.Groups.List[i];

                if (group.Key == 90)
                {
                    kind = group.Value.Trim() == "0" ? "512" : group.Value.Trim();
                }
                else if (group.Key == 94)
                {
                    unit = group.Value.Trim();
                }
                else if (group.Key == 300)
                {
                    pattern = group.Value;
                }
            }

            b.Group(90, mask);
            b.Group(91, unit);
            b.Group(92, kind);
            b.Group(93, 0);
            b.Group(300, pattern);
            b.Group(40, turned ? turn.Trim() : "0.0");
            b.Group(140, "1.0");
            b.Group(94, 1);
            b.Group(62, colour != null ? colour.Trim() : "0");
            b.Group(340, textStyle != null ? TextStyleHandle(textStyle) : "0");
            b.Group(144, height != null ? ContentNumber(height) : "0.18");
        }

        /// <summary>The handle of the text style of a name in the table's drawing; nought where it has none.</summary>
        private string TextStyleHandle(string name)
        {
            DxfTextStyleTable styles = Item.File.Database.TextStyleTable;
            string key = DxfReader.Decode(name.Trim());
            return styles.Has(key) ? styles[key].Handle ?? "0" : "0";
        }

        /// <summary>
        /// Writes the table format of a cell (FORMATTEDTABLEDATACELL): the flags of its own look (the alignment and the fill),
        /// the fill, the content format with the alignment, and the lines the cell sets, each with the properties it gives, as
        /// AutoCAD 2021 builds them from the groups of the cell.
        /// </summary>
        private void WriteCellFormat(DxfFile.Builder b, CellBlocks blocks, CellView cell, string[][] edges)
        {
            string align = cell.Override(170, 0x01);
            string fill = cell.Override(283, 0x02);
            string colour = cell.Override(63, 0x04);
            int mask = align != null ? FormatAlignment : 0;
            int background = 257;

            if (colour != null || fill != null)
            {
                bool none = fill != null && fill.Trim() == "1";
                mask |= FormatFill;
                background = none || colour == null ? 257 : ColourIndex(colour);
            }

            b.Bytes(blocks.LookOpen);
            b.Group(91, mask);
            b.Bytes(blocks.LookNoFlags);
            b.Group(62, background);
            b.Bytes(blocks.LookFormat);
            b.Group(94, align != null ? align.Trim() : "1");
            b.Bytes(blocks.LookFormatEnd);

            // The lines in the order AutoCAD lists them, top, bottom, left and right, each by the number of the line (95).
            int count = 0;

            for (int k = 0; edges != null && k < 4; k++)
            {
                count += edges[ListedEdges[k]] != null ? 1 : 0;
            }

            b.Group(94, count);

            for (int k = 0; count > 0 && k < 4; k++)
            {
                string[] held = edges[ListedEdges[k]];

                if (held == null)
                {
                    continue;
                }

                int lines = (held[0] != null ? 8 : 0) | (held[1] != null ? 2 : 0) | (held[2] != null ? 16 : 0);
                b.Group(95, ListedLines[k]);
                b.Group(302, "GRIDFORMAT");
                b.Group(1, "GRIDFORMAT_BEGIN");
                b.Group(90, lines);
                b.Group(91, 1);
                b.Group(62, held[0] != null ? WholeOf(held[0]) : 0);
                b.Group(92, held[1] != null ? WholeOf(held[1]) : 0);
                b.Group(340, "0");
                b.Group(93, held[2] != null && WholeOf(held[2]) == 0 ? 1 : 0);
                b.Group(40, "0.045");
                b.Group(309, "GRIDFORMAT_END");
            }

            b.Bytes(blocks.LookClose);
        }

        /// <summary>
        /// The lines of each cell as AutoCAD 2021 lists them in the TABLECONTENT it builds, by cell (row by row), then edge (top 0,
        /// right 1, bottom 2, left 3): each the texts of its colour, lineweight and showing (null for one not given), null where
        /// the cell lists no line there; null for a cell that lists none. A line is listed once, with the cell above or left of
        /// it: where both cells hold it the line is the bottom or right of the cell above or left, its properties those of the
        /// cell below or right of it, which AutoCAD reads the line from; a line one cell alone holds is listed with that cell.
        /// </summary>
        private string[][][] ContentEdges(Layout layout)
        {
            int rows = layout.Rows;
            int columns = layout.Columns;
            var own = new string[rows * columns][][];
            var hidden = new bool[rows * columns];

            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < columns; c++)
                {
                    CellView cell = layout.CellAt(r, c);
                    string[][] held = null;
                    hidden[r * columns + c] = cell.Whole(173, 0) == 1;

                    for (int edge = 0; cell.Whole(172, 0) != 0 && edge < 4; edge++)
                    {
                        if (cell.HoldsEdge(edge))
                        {
                            held = held ?? new string[4][];
                            held[edge] = new[]
                            {
                                cell.EdgeText(edge, 0),
                                cell.EdgeText(edge, 1),
                                cell.EdgeText(edge, 2),
                            };
                        }
                    }

                    own[r * columns + c] = held;
                }
            }

            var listed = new string[rows * columns][][];

            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < columns; c++)
                {
                    string[][] mine = own[r * columns + c];
                    string[][] above = r > 0 ? own[(r - 1) * columns + c] : null;
                    string[][] below = r + 1 < rows ? own[(r + 1) * columns + c] : null;
                    string[][] left = c > 0 ? own[r * columns + c - 1] : null;
                    string[][] right = c + 1 < columns ? own[r * columns + c + 1] : null;
                    bool inside = hidden[r * columns + c];
                    string[] top =
                        r > 0 && (EdgeHeld(above, 2) != null || inside || hidden[(r - 1) * columns + c])
                            ? null
                            : EdgeHeld(mine, 0);
                    string[] west =
                        c > 0 && (EdgeHeld(left, 1) != null || inside || hidden[r * columns + c - 1])
                            ? null
                            : EdgeHeld(mine, 3);
                    string[] bottom =
                        EdgeHeld(mine, 2) != null && r + 1 < rows && EdgeHeld(below, 0) != null ? EdgeHeld(below, 0)
                        : r + 1 < rows && hidden[(r + 1) * columns + c] && !inside ? null
                        : EdgeHeld(mine, 2);
                    string[] east =
                        EdgeHeld(mine, 1) != null && c + 1 < columns && EdgeHeld(right, 3) != null ? EdgeHeld(right, 3)
                        : c + 1 < columns && hidden[r * columns + c + 1] && !inside ? null
                        : EdgeHeld(mine, 1);

                    if (top != null || east != null || bottom != null || west != null)
                    {
                        listed[r * columns + c] = new[] { top, east, bottom, west };
                    }
                }
            }

            return listed;
        }

        private static string[] EdgeHeld(string[][] cell, int edge) => cell?[edge];

        // The lines wanted of a cell that is to have none: one list for every such cell, which is only read.
        private static readonly string[][] NoEdges = new string[4][];

        // The flags of the lines of a cell (colour, lineweight and showing of its four edges), as one mask.
        private static int EdgeBits =>
            CellView.EdgeFlags(0) | CellView.EdgeFlags(1) | CellView.EdgeFlags(2) | CellView.EdgeFlags(3);

        /// <summary>
        /// Writes the lines of the table's cells as AutoCAD 2021 writes them when it has read the table: the line between two
        /// cells is the top or left of the cell below or right of it, read as <see cref="EdgeOverride(int, int, int, int)"/> reads it, and the bottom
        /// and right of the cells on the table's rim stay with them; each line holds all three properties, its flags set, its
        /// lineweight and colour written (by block where it had none) and its showing written where it is hidden. A line
        /// between rows of two kinds that the style of the cell below leaves as its default takes the style of the cell above's
        /// bottom: the line under a red title is the header's top, red. A cell is written anew where its lines change.
        /// </summary>
        private void NormalizeEdges(Layout layout, string styleHandle, DxfRowType[] kinds)
        {
            int rows = layout.Rows;
            int columns = layout.Columns;
            DxfTableStyle style = Item.File.Database.ObjectByHandle(styleHandle) as DxfTableStyle;
            // The true colour and the name of the colour of each edge wanted, by cell and edge.
            var colours = new Dictionary<int, List<KeyValuePair<int, string>>>();
            var wanted = new string[rows * columns][][];

            // What the style gives the line between rows of two kinds, read once for each pair of kinds.
            var between = new Dictionary<int, (string[] Texts, List<KeyValuePair<int, string>> Colour)>();

            // A cell that sets no line of its own, beside none that does, and not at the top of a row of another kind, reads none.
            var sets = new bool[rows * columns];

            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < columns; c++)
                {
                    sets[r * columns + c] = layout.CellAt(r, c).Whole(172, 0) != 0;
                }
            }

            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < columns; c++)
                {
                    bool aside =
                        sets[r * columns + c]
                        || (r > 0 && sets[(r - 1) * columns + c])
                        || (r + 1 < rows && sets[(r + 1) * columns + c])
                        || (c > 0 && sets[r * columns + c - 1])
                        || (c + 1 < columns && sets[r * columns + c + 1]);
                    bool boundary = r > 0 && style != null && kinds[r] != kinds[r - 1];

                    if (!aside && !boundary)
                    {
                        wanted[r * columns + c] = NoEdges;
                        continue;
                    }

                    var edges = new string[4][];

                    for (int edge = 0; edge < 4; edge++)
                    {
                        bool kept =
                            edge == 0 || edge == 3 || (edge == 2 && r == rows - 1) || (edge == 1 && c == columns - 1);

                        if (!kept)
                        {
                            continue;
                        }

                        var texts = new[]
                        {
                            EdgeOverride(layout, r, c, edge, 0),
                            EdgeOverride(layout, r, c, edge, 1),
                            EdgeOverride(layout, r, c, edge, 2),
                        };

                        List<KeyValuePair<int, string>> styled = null;

                        if (edge == 0 && r > 0 && style != null && kinds[r] != kinds[r - 1])
                        {
                            int pair = (int)kinds[r - 1] * 8 + (int)kinds[r];

                            if (!between.TryGetValue(pair, out var given))
                            {
                                given.Texts = LineBetweenKinds(style, kinds[r - 1], kinds[r], out given.Colour);
                                between[pair] = given;
                            }

                            styled = texts[0] == null ? given.Colour : null;
                            texts[0] = texts[0] ?? given.Texts[0];
                            texts[1] = texts[1] ?? given.Texts[1];
                            texts[2] = texts[2] ?? given.Texts[2];
                        }

                        edges[edge] = IsDefaultLine(texts) ? null : texts;
                        List<KeyValuePair<int, string>> colour =
                            edges[edge] == null ? null : styled ?? EdgeColour(layout, r, c, edge);

                        if (colour != null)
                        {
                            colours[(r * columns + c) * 4 + edge] = colour;
                        }
                    }

                    wanted[r * columns + c] = edges;
                }
            }

            var made = new List<KeyValuePair<int, string>>[layout.CellStart.Count];
            bool any = false;

            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < columns; c++)
                {
                    CellView cell = layout.CellAt(r, c);
                    string[][] edges = wanted[r * columns + c];
                    bool has = cell.Whole(172, 0) != 0 || ((cell.Flags ?? 0) & EdgeBits) != 0;
                    bool wants = edges[0] != null || edges[1] != null || edges[2] != null || edges[3] != null;

                    bool fill = cell.Override(63, 0x04) != null && cell.Override(283, 0x02) == null;

                    if (!has && !wants && !fill)
                    {
                        continue;
                    }

                    CellView apart = View(Slice(cell));
                    apart.RemoveOverrides(EdgeBits);

                    // A cell that gives a colour for its background is filled with it: AutoCAD writes the fill (283 of 0) beside it.
                    if (fill)
                    {
                        apart.SetOverride(283, "0", 91);
                    }

                    int bits = 0;

                    for (int edge = 0; edge < 4; edge++)
                    {
                        string[] texts = edges[edge];

                        if (texts == null)
                        {
                            continue;
                        }

                        bits |= 1 << edge;
                        apart.SetOverride(EdgeCodes[1][edge], texts[1] ?? "-2", 91);
                        colours.TryGetValue((r * columns + c) * 4 + edge, out List<KeyValuePair<int, string>> colour);
                        apart.SetOverride(EdgeCodes[0][edge], texts[0] ?? "0", 91, colour);

                        if (texts[2] != null && WholeOf(texts[2]) == 0)
                        {
                            apart.SetOverride(EdgeCodes[2][edge], "0", 91);
                        }

                        apart.SetFlags((apart.Flags ?? 0) | Layout.CellOverrides[EdgeCodes[2][edge]], 91);
                    }

                    apart.SetHead(172, bits.ToString(CultureInfo.InvariantCulture));
                    made[r * columns + c] = apart.Groups.List;
                    any = true;
                }
            }

            if (any)
            {
                Splice(layout, made);
            }
        }

        /// <summary>Whether a line holds no property that differs from the default: colour by block, lineweight by block, drawn. AutoCAD keeps no such line.</summary>
        private static bool IsDefaultLine(string[] texts) =>
            (texts[0] == null || WholeOf(texts[0]) == 0)
            && (texts[1] == null || WholeOf(texts[1]) == -2)
            && (texts[2] == null || WholeOf(texts[2]) != 0);

        /// <summary>
        /// The properties AutoCAD 2021 takes from the style for a line between the rows of two kinds where the cell below leaves
        /// them as its default (colour by block, lineweight by block, drawn): those of the bottom of the kind above where they
        /// are not. Each as the text of the colour, lineweight or showing (0) it gives; null for one the style leaves alone.
        /// The groups of a true colour go with it in <paramref name="with"/>, in a drawing that takes them.
        /// </summary>
        private string[] LineBetweenKinds(
            DxfTableStyle style,
            DxfRowType above,
            DxfRowType below,
            out List<KeyValuePair<int, string>> with
        )
        {
            var given = new string[3];
            DxfColor bottom = style.GridColor(DxfGridLineType.HorizontalBottom, above);
            with = null;

            if (style.GridColor(DxfGridLineType.HorizontalTop, below).ColorIndex == 0 && bottom.ColorIndex != 0)
            {
                given[0] = bottom.ColorIndex.ToString(CultureInfo.InvariantCulture);

                if (bottom.IsByColor && Item.File.TakesTrueColours)
                {
                    ColourTexts(bottom, EdgeCodes[0][0], true, nameof(style), out with);
                }
            }

            DxfLineWeight lower = style.GridLineWeight(DxfGridLineType.HorizontalTop, below);
            DxfLineWeight upper = style.GridLineWeight(DxfGridLineType.HorizontalBottom, above);

            if (lower == DxfLineWeight.ByBlock && upper != DxfLineWeight.ByBlock)
            {
                given[1] = ((int)upper).ToString(CultureInfo.InvariantCulture);
            }

            if (
                style.GridVisibility(DxfGridLineType.HorizontalTop, below)
                && !style.GridVisibility(DxfGridLineType.HorizontalBottom, above)
            )
            {
                given[2] = "0";
            }

            return given;
        }

        private static int WholeOf(string text) =>
            int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 0;

        private static int ColourIndex(string text) => WholeOf(text);

        /// <summary>
        /// Gives an object the extension dictionary AutoCAD 2021 gives a table or a table style it builds the round trip of: an
        /// empty DICTIONARY owned hard by the object (280 of 1) that names it as its owner but not as its reactor, the group
        /// <c>{ACAD_XDICTIONARY</c> in the object's record, first of a style, as AutoCAD writes them. It is the one AutoCAD
        /// gives a TEXT, an INSERT or a HATCH made annotative or copied, and the dictionary is given back.
        /// </summary>
        internal static DxfItem MakeExtensionDictionary(DxfFile file, DxfItem owner, bool beforeReactors)
        {
            DxfItem made = file.AddObject("DICTIONARY", null, b =>
            {
                b.Group(330, owner.Handle);
                b.Group(100, "AcDbDictionary");
                b.Group(280, "1");
                b.Group(281, "1");
            });
            file.SetExtensionDictionary(owner, made.Handle, beforeReactors);
            return made;
        }
    }
}
