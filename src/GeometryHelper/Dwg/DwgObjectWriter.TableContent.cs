using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;

namespace GeometryHelper.Dwg
{
    /// <content>
    /// The ACAD_TABLE and the TABLESTYLE of R2010 and later, the mirror of the reader's: DXF keeps a table in the groups of
    /// R2007, its cells one by one, and the file keeps its content (<see cref="DwgTableContent"/>) with rows, columns,
    /// cells and merged ranges; a table style keeps its rows as the cell styles _TITLE, _HEADER and _DATA beside Table.
    /// </content>
    internal sealed partial class DwgObjectWriter
    {
        /// <summary>
        /// Whether a record is one AutoCAD writes in DXF alone, not in a DWG of R2010 and later, where the table style holds
        /// its cell styles: a CELLSTYLEMAP, and the extension dictionary of a table style that holds it under
        /// <c>ACAD_ROUNDTRIP_2008_TABLESTYLE_CELLSTYLEMAP</c>.
        /// </summary>
        public static bool IsOfDxfAlone(DwgRecord record)
        {
            // The DATATABLE of a table of AutoCAD 2000 or 2004 is a TABLECONTENT from R2007.
            if (record.Type == "CELLSTYLEMAP" || record.Type == "DATATABLE" || record.Type == "ACDBDATATABLE")
            {
                return true;
            }

            if (record.Type != "DICTIONARY")
            {
                return false;
            }

            List<string> keys = record.Of("AcDbDictionary").Each(3);
            return keys.Count > 0
                && keys.TrueForAll(key => key.Trim() == "ACAD_ROUNDTRIP_2008_TABLESTYLE_CELLSTYLEMAP");
        }

        /// <summary>
        /// An ACAD_TABLE from R2010: its block reference, a version and two values of no known use, its content made of the
        /// groups of R2007, its direction, no break data and one range of rows.
        /// </summary>
        private void WriteTable()
        {
            WriteInsert(false);
            var table = new Cursor(_record.Of("AcDbTable"));
            int version = table.Int(280);
            ulong style = table.Handle(342);
            table.Handle(343);
            double[] direction = table.At(11) ? table.Point(11) : new[] { 1.0, 0.0, 0.0 };
            table.Int(90);
            DwgTableContent content = TableContentOf(table, style, false);
            _data.RawChar(version);
            _handles.Handle(4, 0);
            _data.BitLong(0);

            if (R2013Plus)
            {
                _data.BitLong(0);
            }
            else
            {
                _data.Bit(true);
            }

            WriteTableContent(content);
            _data.BitShort(6);
            _data.Point3(direction);
            _data.BitLong(0);
            _data.BitLong(1);
            _data.Point3(new double[3]);
            _data.BitLong(0);
            _data.BitLong(Math.Max(0, content.Rows.Count - 1));
        }

        /// <summary>Whether the table of the record is one of a DWG that showed its title (<see cref="DwgMTextSize.ShownTitle"/>).</summary>
        private bool ShowsTitle =>
            _drawing.MTextSizes != null
            && _drawing.MTextSizes.TryGetValue(_record.Handle, out DwgMTextSize kept)
            && kept.TitleShown;

        /// <summary>Whether the TABLECONTENT of the table of the record has a title row, as a title shown over its style does.</summary>
        private bool ContentShowsTitle()
        {
            DwgRecord roundTrip = RoundTripOf(_record);
            DwgTableContent kept = roundTrip == null ? null : ContentOfDxf(roundTrip) ?? roundTrip.LeftContent;
            return kept != null && kept.Rows.Exists(row => row.StyleId == 1);
        }

        /// <summary>Whether a table style leaves the title (its second 280) and the header (281) out.</summary>
        private (bool Title, bool Header) LeftOutByStyle(ulong style)
        {
            DwgGroups groups = (_drawing.Find(style) ?? _record).Of("AcDbTableStyle");
            List<string> titles = groups.Each(280);
            return (titles.Count > 0 && DwgRecord.Int(titles[titles.Count - 1]) != 0, groups.Int(281) != 0);
        }

        /// <summary>
        /// The content of a table from its groups of R2007, at the row count (91): its sizes, then each cell, its merging
        /// (173, 175, 176) giving the merged ranges and its CELL_VALUE its content; rows by the cell style of their place,
        /// the first the title and the second the header unless the table style suppresses them.
        /// </summary>
        private DwgTableContent TableContentOf(Cursor table, ulong style, bool whole)
        {
            int rows = table.Count(91);
            int columns = table.Count(92);

            if (rows > 0 && columns > 0 && (long)rows * columns > table.Remaining)
            {
                rows = table.Remaining / columns;
            }
            var content = new DwgTableContent { TableStyle = style };
            var flags = new int[4];

            for (int code = 93; code <= 96; code++)
            {
                flags[code - 93] = table.Int(code);
            }

            // The table's own overrides, which AutoCAD 2021 writes in the head before the heights.
            var own = new List<KeyValuePair<int, string>>();

            while (table.Code >= 0 && table.Code != 141 && table.Code != 142 && table.Code != 171)
            {
                int code = table.Code;
                own.Add(new KeyValuePair<int, string>(code, table.Text(code)));
            }

            (bool noTitle, bool noHeader) = LeftOutByStyle(style);

            // A title a DWG before R2010 shows over its style stays one.
            noTitle &= !(ShowsTitle && own.Exists(group => group.Key == 280 && DwgRecord.Int(group.Value) == 0));

            // A row is left out where the table style or the table's own says so, an own 0 not bringing it back, as
            // AutoCAD 2021 reads both; the rows' cell styles are where DWG says it.
            foreach (KeyValuePair<int, string> group in own)
            {
                noTitle |= group.Key == 280 && DwgRecord.Int(group.Value) != 0;
                noHeader |= group.Key == 281 && DwgRecord.Int(group.Value) != 0;
            }

            var ids = new List<int>();

            if (!noTitle)
            {
                ids.Add(1);
            }

            if (!noHeader)
            {
                ids.Add(2);
            }

            for (int r = 0; r < rows; r++)
            {
                content.Rows.Add(
                    new DwgTableLine
                    {
                        Size = table.Double(141),
                        StyleId = r < ids.Count ? ids[r] : 3,
                        Style = new DwgCellStyle { Type = 2 },
                    }
                );
            }

            for (int c = 0; c < columns; c++)
            {
                content.Columns.Add(
                    new DwgTableLine
                    {
                        Size = table.Double(142),
                        Style = new DwgCellStyle { Type = 3 },
                    }
                );
            }

            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < columns; c++)
                {
                    content.Rows[r].Cells.Add(TableCellOf(table, content, r, c));
                }
            }

            DwgRecord roundTrip = RoundTripOf(_record);
            DwgTableContent kept = roundTrip == null ? null : ContentOfDxf(roundTrip) ?? roundTrip.LeftContent;

            if (kept != null && kept.Rows.Count == rows && kept.Columns.Count == columns)
            {
                TakeStyles(content, kept, OwnStyleIdsOf(style));
                TakeOwnLines(content, flags, own);

                // The flow turned since the content was kept, as a mirroring turns it, is the groups' own.
                KeyValuePair<int, string> flow = own.FindLast(group => group.Key == 70);

                if (flow.Key == 70 && RunsUp(content) != (DwgRecord.Int(flow.Value) != 0))
                {
                    content.Style.Merge &= ~0x10000;
                    TableOverride(content, null, 2, flow.Value);
                }
            }
            else
            {
                TableOverrides(content, flags, own);
            }

            if (kept != null && whole)
            {
                TakeWholeCells(content, kept);
            }

            content.Covering.AddRange(content.Merged);
            TakeGivenLines(content, RowStylesOf(style));
            TakeToMerged(content);
            JoinRowLines(content);

            // The table owns the fields of its cells: those its round trip record lists, else those the cells name.
            if (content.Fields.Count == 0)
            {
                foreach (DwgTableLine row in content.Rows)
                {
                    foreach (DwgTableCell cell in row.Cells)
                    {
                        content.Fields.AddRange(
                            cell.Contents.FindAll(one => one.Type == 2).ConvertAll(one => one.Handle)
                        );
                    }
                }
            }

            return content;
        }

        /// <summary>
        /// Gives back to the cells made of the groups what these hold as a block alone: the contents of a cell of several, which
        /// AutoCAD 2021 writes in the groups as a block cell naming an anonymous block of them. The cells are taken in their
        /// order, so that rows and columns put in or taken out elsewhere move none; where one of them is gone or a new one has
        /// come, the groups stand.
        /// </summary>
        private void TakeWholeCells(DwgTableContent content, DwgTableContent kept)
        {
            List<DwgTableCell> whole = kept
                .Rows.SelectMany(row => row.Cells)
                .Where(cell => cell.Contents.Count > 1)
                .ToList();
            List<DwgTableCell> blocks = content
                .Rows.SelectMany(row => row.Cells)
                .Where(cell =>
                    cell.Contents.Count == 1 && cell.Contents[0].Type == 4 && IsAnonymousBlock(cell.Contents[0].Handle)
                )
                .ToList();

            if (whole.Count != blocks.Count)
            {
                return;
            }

            for (int i = 0; i < whole.Count; i++)
            {
                blocks[i].Contents.Clear();
                blocks[i].Contents.AddRange(whole[i].Contents);
            }
        }

        /// <summary>
        /// What the groups of R2007 cannot hold, from the TABLECONTENT AutoCAD keeps for the table's round trip, as AutoCAD
        /// reads it: the cell style and overrides of the whole table, of each row and column, and of each cell that gives
        /// none of its own in its groups, and the cell style each takes; one of the table style's own (101 on) that the
        /// style does not hold (<paramref name="held"/>) is left for a row as it stands by its place, for a column or a cell
        /// as none.
        /// </summary>
        private static void TakeStyles(DwgTableContent content, DwgTableContent kept, HashSet<int> held)
        {
            content.Style = kept.Style;

            for (int c = 0; c < content.Columns.Count; c++)
            {
                content.Columns[c].Style = kept.Columns[c].Style;
                content.Columns[c].StyleId = Held(kept.Columns[c].StyleId, held) ? kept.Columns[c].StyleId : 0;
            }

            for (int r = 0; r < content.Rows.Count; r++)
            {
                DwgTableLine row = content.Rows[r];
                row.Style = kept.Rows[r].Style;
                row.StyleId = Held(kept.Rows[r].StyleId, held) ? kept.Rows[r].StyleId : row.StyleId;

                for (int c = 0; c < row.Cells.Count && c < kept.Rows[r].Cells.Count; c++)
                {
                    DwgTableCell cell = row.Cells[c];
                    DwgTableCell was = kept.Rows[r].Cells[c];
                    cell.StyleId = Held(was.StyleId, held) ? was.StyleId : 0;

                    // The alignment and the fill are in the groups wherever a cell has them; what the groups have not was taken back.
                    if (!cell.Style.HasData)
                    {
                        cell.Style = was.Style;
                        cell.Style.Overrides &= ~0x210;
                    }
                    else
                    {
                        // The groups give a line's colour, weight and showing, and nothing of its style or linetype.
                        TakeLineStyles(cell.Style, was.Style);
                        TakeMargins(cell.Style, was.Style);
                    }

                    // The link to data is not in the groups of R2007; a field's looks are the content format it kept.
                    cell.State = was.State;
                    cell.Linked = was.Linked;
                    cell.LinkHandle = was.LinkHandle;
                    cell.LinkRows = was.LinkRows;
                    cell.LinkColumns = was.LinkColumns;
                    cell.LinkExtra = was.LinkExtra;

                    if (
                        cell.Contents.Count == was.Contents.Count
                        && cell.Contents.Count > 0
                        && cell.Contents[0].Type == 2
                        && was.Contents[0].Type == 2
                        && was.Contents[0].Format != null
                    )
                    {
                        cell.Contents[0].Format = was.Contents[0].Format;
                    }
                }
            }

            content.Fields.AddRange(kept.Fields);
        }

        /// <summary>
        /// Gives a style the line styles, the linetypes and the spacings of the lines of one kept: what the groups of R2007 do
        /// not hold. A line the style has none of is added by block, of the default lineweight, shown.
        /// </summary>
        private static void TakeLineStyles(DwgCellStyle style, DwgCellStyle kept)
        {
            foreach (DwgCellBorder line in kept.Borders)
            {
                if (line.Edge == 0 || (line.Type != 2 && line.Linetype == 0))
                {
                    continue;
                }

                DwgCellBorder border = style.Borders.Find(one => one.Edge == line.Edge);

                if (border == null)
                {
                    // A line of the default look: by block, the default lineweight, shown.
                    border = new DwgCellBorder
                    {
                        Edge = line.Edge,
                        Colour = unchecked((int)0xC1000000),
                        LineWeight = -2,
                    };
                    style.Borders.Add(border);
                    style.Borders.Sort((a, b) => a.Edge.CompareTo(b.Edge));
                }

                // The bits of its line style, its linetype and its spacing.
                border.Overrides |= line.Overrides & (1 | 4 | 0x20);
                border.Type = line.Type;
                border.Linetype = line.Linetype;
                border.Spacing = line.Spacing;
            }
        }

        /// <summary>
        /// The table's own overrides of R2007 (93 to 96 and their groups) as AutoCAD 2021 keeps them from R2010: the margins
        /// in the table's own cell style, the looks and lines of a kind of row in the cell style of each row of that kind.
        /// The groups are read as AutoCAD writes them, each group of a code taking the next flag of that code, the data's, the
        /// title's, then the header's (<see cref="DxfTable.KindsInFile"/>): those of 93
        /// first (64 the colours of the rows, 63 their fills), then the lines' colours (94), lineweights (95) and showing
        /// (96, 0 hidden), each line of a kind of row in the order top, inside horizontal, bottom, left, inside vertical,
        /// right.
        /// </summary>
        private void TableOverrides(DwgTableContent content, int[] flags, List<KeyValuePair<int, string>> own)
        {
            int[] looks = { 64, 283, 63, 170, 7, 140 };
            int[][] lines =
            {
                new[] { 64, 65, 66, 63, 68, 69 },
                new[] { 274, 275, 276, 277, 278, 279 },
                new[] { 284, 285, 286, 287, 288, 289 },
            };
            var seen = new Dictionary<int, int>();
            var kinds = new DwgCellStyle[3];

            for (int i = 0; i < 3; i++)
            {
                kinds[i] = new DwgCellStyle { Type = 2 };
            }

            for (int at = 0; at < own.Count; at++)
            {
                KeyValuePair<int, string> group = own[at];

                // The slots of the code: the single ones, those of 93, then those of the lines.
                var slots = new List<int>();
                int single = Array.IndexOf(new[] { 280, 281, 70, 40, 41 }, group.Key);

                if (single >= 0)
                {
                    slots.Add(single);
                }

                int look = Array.IndexOf(looks, group.Key);

                foreach (int rowKind in DxfTable.KindsInFile)
                {
                    if (look >= 0 && (flags[0] & (1 << (5 + 3 * look + rowKind))) != 0)
                    {
                        slots.Add(5 + 3 * look + rowKind);
                    }
                }

                for (int kind = 0; kind < 3; kind++)
                {
                    int line = Array.IndexOf(lines[kind], group.Key);

                    foreach (int rowKind in DxfTable.KindsInFile)
                    {
                        if (line >= 0 && (flags[kind + 1] & (1 << (rowKind * 6 + line))) != 0)
                        {
                            slots.Add((kind + 1) * 100 + rowKind * 6 + line);
                        }
                    }
                }

                seen.TryGetValue(group.Key, out int n);
                seen[group.Key] = n + 1;

                if (n < slots.Count)
                {
                    TableOverride(content, kinds, slots[n], group.Value, OwnColourAt(own, at, out string named), named);
                }
            }

            foreach (DwgTableLine row in content.Rows)
            {
                if (row.StyleId >= 1 && row.StyleId <= 3 && kinds[row.StyleId - 1].HasData)
                {
                    row.Style = kinds[row.StyleId - 1];
                    row.Style.Borders.Sort((a, b) => a.Edge.CompareTo(b.Edge));
                }
            }
        }

        /// <summary>One override of the table's own, of its slot: 3 and 4 the margins, 5 to 22 the looks of 93, 100 on the lines.</summary>
        private void TableOverride(
            DwgTableContent content,
            DwgCellStyle[] kinds,
            int slot,
            string text,
            int colour = 0,
            string named = null
        )
        {
            if (slot >= 2 && slot <= 4)
            {
                DwgCellStyle table = content.Style;

                if (!table.HasData)
                {
                    table.HasData = true;
                    table.Format = new DwgContentFormat
                    {
                        DataType = 512,
                        Alignment = 1,
                        Height = 0.18,
                    };
                    table.Margins = new[] { 0.06, 0.06, 0.06, 0.06, 0.18, 0.18 };
                }

                // The flow: 70 is 1 from bottom to top.
                if (slot == 2)
                {
                    table.Overrides |= 0x10000;
                    table.Merge |= DwgRecord.Int(text) != 0 ? 0x10000 : 0;
                    return;
                }

                double margin = DwgRecord.Double(text);
                table.MarginFlags = 1;
                table.Overrides |= slot == 3 ? 0x1400 : 0x2800;
                table.Margins[slot == 3 ? 1 : 0] = margin;
                table.Margins[slot == 3 ? 3 : 2] = margin;
                return;
            }

            if (slot < 5 || (slot > 22 && slot < 100))
            {
                return;
            }

            if (slot < 100)
            {
                DwgCellStyle looks = KindOf(kinds[(slot - 5) % 3]);
                int value = DwgRecord.Int(text);

                switch ((slot - 5) / 3)
                {
                    case 0:
                        looks.Overrides |= 0x20;
                        looks.Format.Colour = colour;
                        looks.Format.ColourName = named;
                        break;
                    case 1:
                        looks.Overrides |= 0x200;

                        if (value != 0)
                        {
                            looks.Background = unchecked((int)0xC8000000);
                            looks.BackgroundName = null;
                        }

                        break;
                    case 2:
                        looks.Overrides |= 0x200;
                        looks.Background = colour;
                        looks.BackgroundName = named;
                        break;
                    case 3:
                        looks.Overrides |= 0x10;
                        looks.Format.Alignment = value;
                        break;
                    case 4:
                        looks.Overrides |= 0x40;
                        looks.Format.TextStyle = _drawing.HandleOf("STYLE", text);
                        break;
                    default:
                        looks.Overrides |= 0x80;
                        looks.Format.Height = DwgRecord.Double(text);
                        break;
                }

                return;
            }

            int kind = slot / 100 - 1;
            int bit = slot % 100;
            DwgCellBorder border = BorderOf(KindOf(kinds[bit / 6]), 1 << (bit % 6));
            SetBorder(border, kind, text, colour, named);
        }

        /// <summary>
        /// The one number of the colour whose index stands at a place of a table's groups, with the true colour (358 codes on)
        /// and the name of a colour of a book (368 on) AutoCAD 2021 writes after it.
        /// </summary>
        private static int OwnColourAt(List<KeyValuePair<int, string>> groups, int at, out string named)
        {
            int code = groups[at].Key;
            var after = new Cursor(groups, at + 1);
            return after.Raw(DwgRecord.Int(groups[at].Value), code + 358, out named);
        }

        /// <summary>The cell style of a kind of row, given data on first use.</summary>
        private static DwgCellStyle KindOf(DwgCellStyle style)
        {
            if (!style.HasData)
            {
                style.HasData = true;
                style.Format = new DwgContentFormat
                {
                    DataType = 512,
                    Alignment = 1,
                    Height = 0.18,
                };
            }

            return style;
        }

        /// <summary>The border of an edge of a cell style, put in where it has none.</summary>
        private static DwgCellBorder BorderOf(DwgCellStyle style, int edge)
        {
            DwgCellBorder border = style.Borders.Find(b => b.Edge == edge);

            if (border == null)
            {
                border = new DwgCellBorder { Edge = edge, Colour = unchecked((int)0xC1000000) };
                style.Borders.Add(border);
            }

            return border;
        }

        /// <summary>One property of a border from a group of R2007: its colour (0), lineweight (1) or showing (2, 0 hidden).</summary>
        private static void SetBorder(DwgCellBorder border, int kind, string text, int colour, string named)
        {
            int value = DwgRecord.Int(text);

            switch (kind)
            {
                case 0:
                    border.Overrides |= 8;
                    border.Colour = colour;
                    border.ColourName = named;
                    break;
                case 1:
                    border.Overrides |= 2;
                    border.LineWeight = value;
                    break;
                default:
                    // Showing is 1 drawn and 0 hidden in DXF; the border keeps whether it is hidden.
                    border.Overrides |= 0x10;
                    border.Invisible = value == 0 ? 1 : 0;
                    break;
            }
        }

        /// <summary>The groups a cell's overrides begin with, and its value or the next cell does.</summary>
        private static readonly int[] CellOverrideOrValue =
        {
            171,
            301,
            170,
            7,
            63,
            64,
            283,
            140,
            69,
            65,
            66,
            68,
            279,
            275,
            276,
            278,
            289,
            285,
            286,
            288,
        };

        /// <summary>One cell from its groups of R2007, 171 to <c>304 ACVALUE_END</c>, its merging added to the ranges.</summary>
        private DwgTableCell TableCellOf(Cursor table, DwgTableContent content, int r, int c)
        {
            var cell = new DwgTableCell();
            int type = table.Int(171, 1);
            int edges = table.Int(172);
            table.Int(173);
            bool fitted = table.Int(174) != 0;
            int across = table.Int(175, 1);
            int down = table.Int(176, 1);

            // A cell of a width or a height above one begins a block, whatever its 173, as GetMergeRange reads it, unless a
            // block found before holds it.
            if (
                (across > 1 || down > 1)
                && !content.Merged.Exists(m => r >= m[0] && r <= m[2] && c >= m[1] && c <= m[3])
            )
            {
                int bottom = (int)Math.Min((long)content.Rows.Count - 1, (long)r + Math.Max(1, down) - 1);
                int right = (int)Math.Min((long)content.Columns.Count - 1, (long)c + Math.Max(1, across) - 1);

                if (bottom > r || right > c)
                {
                    content.Merged.Add(new[] { r, c, bottom, right });
                }
            }

            int flags = table.Int(91);

            // A cell read from a DWG of before R2010 has its overrides here, before its turn; one of AutoCAD's DXF after it.
            var looks = new DwgContentFormat();
            table.SkipTo(145, CellOverrideOrValue);
            int lookFlags = OwnOverrides(table, cell, looks, edges);
            table.SkipTo(145, 171, 301);
            double rotation = table.Double(145);
            ulong block = table.Handle(340);
            double scale = table.Double(144, 1.0);
            var attributes = new List<object[]>();
            AttributesOf(table, attributes);
            ulong field = table.Handle(344);
            lookFlags |= OwnOverrides(table, cell, looks, edges);

            // A block cell of AutoCAD 2021's DXF gives its block after its overrides and its 92: 92 0, 340, 144, 179, then each attribute's 331 and 300.
            table.Int(92);

            if (block == 0)
            {
                block = table.Handle(340);
                scale = table.Double(144, scale);
                AttributesOf(table, attributes);
            }

            // A table of a DXF before AutoCAD 2007 gives a cell's words in group 1 (with 3 chunks before it past 250 chars), with no CELL_VALUE.
            table.SkipTo(3, 1, 171, 301);
            string words = table.At(3) || table.At(1) ? ReadChunkedText(table, 3, 1) : null;

            // Before R2007 the overrides stand after the words.
            if (words != null)
            {
                lookFlags |= OwnOverrides(table, cell, looks, edges);
            }

            table.SkipTo(301, 171);
            var value = new DwgCellValue();

            if (!table.At(301) && words != null)
            {
                value = new DwgCellValue
                {
                    Flags = 0,
                    Type = 4,
                    Text = words,
                    Shown = words,
                };
            }
            else if (table.At(301))
            {
                table.Text(301);
                value.Flags = table.Int(93);
                value.Type = table.Int(90);

                if ((value.Flags & 1) == 0)
                {
                    ReadCellValuePayload(table, value);
                }

                value.Unit = table.Int(94);
                value.Format = table.Words(300);
                value.Shown = ReadChunkedText(table, 303, 302);
                table.SkipTo(304, 171);
                table.Text(304);
            }

            // A look the library copies to a cell, as InsertRowsAndInherit does, stands after its value, where AutoCAD reads it
            // too: left unread, the cell after it was taken for an empty one and every cell from there on was a place late.
            lookFlags |= OwnOverrides(table, cell, looks, edges);
            table.SkipTo(171);

            DwgContentFormat format =
                (flags & 0x40000) == 0
                    ? null
                    : new DwgContentFormat
                    {
                        Overrides = 3,
                        DataType = value.Type,
                        Rotation = rotation,
                        Scale = scale,
                        Alignment = 1,
                        Height = 0.18,
                    };

            // The turn and the block's scale of a cell are its content's own (4 and 8), which AutoCAD draws it anew from.
            int turned = (rotation != 0.0 ? 4 : 0) | (type == 2 && block != 0 && scale != 1.0 ? 8 : 0);

            if (turned != 0)
            {
                format = format
                    ?? new DwgContentFormat
                    {
                        DataType = value.Type,
                        Rotation = rotation,
                        Scale = scale,
                        Alignment = 1,
                        Height = 0.18,
                    };
                format.Overrides |= turned;
            }

            if (type == 2 && block != 0)
            {
                // A block fitted to its cell, as AutoCAD 2021 keeps it: overridden, and flagged.
                if (fitted)
                {
                    format = format
                        ?? new DwgContentFormat
                        {
                            DataType = value.Type,
                            Rotation = rotation,
                            Scale = scale,
                            Alignment = 1,
                            Height = 0.18,
                        };
                    format.Overrides |= DwgContentFormat.AutoScale | 8;
                    format.Flags |= DwgContentFormat.AutoScale;
                }

                var held = new DwgCellContent
                {
                    Type = 4,
                    Handle = block,
                    Format = format,
                };
                held.Attributes.AddRange(attributes);
                cell.Contents.Add(held);
            }
            else if (field != 0)
            {
                cell.Contents.Add(
                    new DwgCellContent
                    {
                        Type = 2,
                        Handle = field,
                        Format = format,
                    }
                );
            }
            else if ((value.Flags & 1) == 0)
            {
                cell.Contents.Add(
                    new DwgCellContent
                    {
                        Type = 1,
                        Value = value,
                        Format = format,
                    }
                );
            }

            // The colour, text style and height of a cell's own are its content's where it has one, as AutoCAD keeps them;
            // else its cell style's.
            if (lookFlags != 0)
            {
                DwgContentFormat into;
                DwgCellContent first = cell.Contents.Count > 0 ? cell.Contents[0] : null;

                if (first != null)
                {
                    first.Format = first.Format
                        ?? new DwgContentFormat
                        {
                            DataType = value.Type,
                            Rotation = rotation,
                            Scale = scale,
                            Alignment = 1,
                            Height = 0.18,
                        };
                    first.Format.Overrides |= lookFlags;
                    into = first.Format;
                }
                else
                {
                    KindOf(cell.Style).Overrides |= lookFlags;
                    into = cell.Style.Format;
                }

                into.Colour = (lookFlags & 0x20) != 0 ? looks.Colour : into.Colour;
                into.ColourName = (lookFlags & 0x20) != 0 ? looks.ColourName : into.ColourName;
                into.TextStyle = (lookFlags & 0x40) != 0 ? looks.TextStyle : into.TextStyle;
                into.Height = (lookFlags & 0x80) != 0 ? looks.Height : into.Height;
            }

            return cell;
        }

        /// <summary>The words a block cell gives the attributes of its block (179, then a 331 and a 300 each): ATTDEF, words, number from 1.</summary>
        private static void AttributesOf(Cursor table, List<object[]> attributes)
        {
            table.Int(179);

            while (table.At(331))
            {
                attributes.Add(new object[] { table.Handle(331), table.Words(300), attributes.Count + 1 });
            }
        }

        /// <summary>
        /// The overrides of a cell's own after its turn (and its block), as AutoCAD 2021 writes them in the order 170, 7, 63,
        /// 64, 283, 140 and its edges right, bottom, left, top, each a lineweight, whether drawn (0 hidden) and a colour:
        /// its alignment, fill and borders into its cell style, its colour, text style and height into
        /// <paramref name="looks"/>, whose flags of R2010 it returns. An edge takes an override where its group is not the
        /// default: a colour not by block, a lineweight not -2, and whether drawn where it is given at all. What the groups give
        /// of an edge the cell's flags hold (<paramref name="held"/>, its 172), default or not, is kept too
        /// (<see cref="DwgTableCell.Given"/>).
        /// </summary>
        private int OwnOverrides(Cursor table, DwgTableCell cell, DwgContentFormat looks, int held)
        {
            int lookFlags = 0;
            int? background = null;
            string backgroundName = null;
            int fill = -1;
            int[] codes = { 69, 65, 66, 68, 279, 275, 276, 278, 289, 285, 286, 288 };
            int[] edges = { 1, 0x20, 4, 8 };

            while (table.Code >= 0)
            {
                int code = table.Code;
                int edge = Array.IndexOf(codes, code);

                if (code == 170)
                {
                    KindOf(cell.Style).Overrides |= 0x10;
                    cell.Style.Format.Alignment = table.Int(170);
                }
                else if (code == 63)
                {
                    background = table.Raw(table.Int(63), 421, out backgroundName);
                }
                else if (code == 283)
                {
                    fill = table.Int(283);
                }
                else if (code == 64)
                {
                    lookFlags |= 0x20;
                    looks.Colour = table.Raw(table.Int(64), 422, out looks.ColourName);
                }
                else if (code == 7)
                {
                    lookFlags |= 0x40;
                    looks.TextStyle = _drawing.HandleOf("STYLE", table.Text(7));
                }
                else if (code == 140)
                {
                    lookFlags |= 0x80;
                    looks.Height = table.Double(140);
                }
                else if (edge >= 0)
                {
                    string text = table.Text(code);
                    int value = DwgRecord.Int(text);
                    int kind = edge / 4;
                    string named = null;
                    int colour = kind == 0 ? table.Raw(value, code + 358, out named) : 0;

                    // The groups' order of sides is top, right, bottom, left, and of kinds colour, lineweight, showing.
                    if ((held & (1 << (edge % 4))) != 0)
                    {
                        cell.Given[
                            3 * ((edge + 3) % 4)
                                + (
                                    kind == 0 ? 2
                                    : kind == 1 ? 0
                                    : 1
                                )
                        ] = value;

                        if (colour != 0 && colour != RawOf(value))
                        {
                            cell.GivenColours = cell.GivenColours ?? new KeyValuePair<int, string>[4];
                            cell.GivenColours[(edge + 3) % 4] = new KeyValuePair<int, string>(colour, named);
                        }
                    }

                    if (kind == 2 || (kind == 0 && value != 0) || (kind == 1 && value != -2))
                    {
                        SetBorder(BorderOf(KindOf(cell.Style), edges[edge % 4]), kind, text, colour, named);
                    }
                }
                else
                {
                    break;
                }
            }

            if (background != null || fill >= 0)
            {
                KindOf(cell.Style).Overrides |= 0x200;
                bool filled = fill <= 0 && background != null;
                cell.Style.Background = filled ? background.Value : unchecked((int)0xC8000000);
                cell.Style.BackgroundName = filled ? backgroundName : null;
            }

            cell.Style.Borders.Sort((a, b) => a.Edge.CompareTo(b.Edge));
            return lookFlags;
        }

        private void WriteTableContent(DwgTableContent content)
        {
            T(content.Name);
            T(content.Description);
            _data.BitLong(content.Columns.Count);

            foreach (DwgTableLine column in content.Columns)
            {
                T(column.Name);
                _data.BitLong(column.Custom);
                WriteCustomData(column.Items);
                WriteCellStyle(column.Style);
                _data.BitLong(column.StyleId);
                _data.BitDouble(column.Size);
            }

            _data.BitLong(content.Rows.Count);

            foreach (DwgTableLine row in content.Rows)
            {
                _data.BitLong(row.Cells.Count);

                foreach (DwgTableCell cell in row.Cells)
                {
                    WriteTableCell(cell);
                }

                _data.BitLong(row.Custom);
                WriteCustomData(row.Items);
                WriteCellStyle(row.Style);
                _data.BitLong(row.StyleId);
                _data.BitDouble(row.Size);
            }

            List<ulong> fields = content.Fields.FindAll(handle => _written.Contains(handle));
            _data.BitLong(fields.Count);

            foreach (ulong field in fields)
            {
                H(3, field);
            }

            WriteCellStyle(content.Style);
            _data.BitLong(content.Merged.Count);

            foreach (int[] range in content.Merged)
            {
                foreach (int index in range)
                {
                    _data.BitLong(index);
                }
            }

            H(5, content.TableStyle);
        }

        private void WriteTableCell(DwgTableCell cell)
        {
            _data.BitLong(cell.State);
            T(cell.Tooltip);
            _data.BitLong(cell.Custom);
            WriteCustomData(cell.Items);

            if (cell.Linked)
            {
                // AutoCAD 2021 writes 3 for linked data, where the specification says 1.
                _data.BitLong(3);
                H(5, cell.LinkHandle);
                _data.BitLong(cell.LinkRows);
                _data.BitLong(cell.LinkColumns);
                _data.BitLong(cell.LinkExtra);
            }
            else
            {
                _data.BitLong(0);
            }

            _data.BitLong(cell.Contents.Count);

            foreach (DwgCellContent content in cell.Contents)
            {
                _data.BitLong(content.Type);

                if (content.Type == 1)
                {
                    WriteValue(content.Value);
                }
                else if (content.Type == 2 || content.Type == 4)
                {
                    H(5, content.Handle);
                }

                _data.BitLong(content.Attributes.Count);

                foreach (object[] attribute in content.Attributes)
                {
                    H(4, (ulong)attribute[0]);
                    T((string)attribute[1]);
                    _data.BitLong((int)attribute[2]);
                }

                _data.BitShort(content.Format != null ? 1 : 0);

                if (content.Format != null)
                {
                    WriteContentFormat(content.Format);
                }
            }

            WriteCellStyle(cell.Style);
            _data.BitLong(cell.StyleId);
            _data.BitLong(cell.Extent?.Flag ?? 0);

            if (cell.Extent != null)
            {
                _data.BitLong(cell.Extent.Extra);
                _data.BitDouble(cell.Extent.Width);
                _data.BitDouble(cell.Extent.Height);
                _data.BitLong(0);
                H(4, cell.Extent.Handle);
            }
        }

        /// <summary>
        /// A TABLECONTENT of the round-trip data of a table (its extension dictionary's ACAD_XREC_ROUNDTRIP, an XRECORD
        /// naming it). The content the drawing keeps is written as it stands where its table is as it was; where the table
        /// has been changed, one is made of the table's own groups as its ACAD_TABLE is: AutoCAD 2021 draws a table of a DWG
        /// anew from this content, so that a word changed in the groups alone was lost.
        /// </summary>
        private void WriteTableContentObject()
        {
            // Null where it holds what no test drawing has shown.
            DwgTableContent parsed = ContentOfDxf(_record);
            DwgRecord table = _drawing.Find(_record.Owner);

            for (int up = 0; up < 3 && table != null && table.Type != "ACAD_TABLE"; up++)
            {
                table = _drawing.Find(table.Owner);
            }

            DwgTableContent content = null;

            if (table != null)
            {
                DwgRecord own = _record;
                table = WithPieces(table, _drawing.Find(own.Owner));
                _record = table;
                var groups = new Cursor(table.Of("AcDbTable"));
                groups.Int(280);
                ulong style = groups.Handle(342);
                groups.SkipTo(91);
                content = TableContentOf(groups, style, true);
                _record = own;
            }

            if (
                parsed != null
                && (
                    content == null
                    || (
                        !_drawing.IsChanged(_drawing.Find(table.Handle))
                        && Shows(parsed, content, RowStylesOf(content.TableStyle))
                    )
                )
            )
            {
                WriteTableContent(WithoutOwnStyles(parsed, OwnStyleIdsOf(parsed.TableStyle)));
                return;
            }

            if (content == null)
            {
                WriteTableContent(new DwgTableContent());
                return;
            }

            // What the TABLE entity does not hold, the custom data of each row and column and each cell's tooltip and custom
            // data, is taken from the TABLECONTENT as it is.
            if (parsed != null && parsed.Rows.Count == content.Rows.Count)
            {
                TakeLineData(content.Rows, parsed.Rows);
            }

            if (parsed != null && parsed.Columns.Count == content.Columns.Count)
            {
                TakeLineData(content.Columns, parsed.Columns);
            }

            List<CellData> held = CellDataOf(_record);
            int at = 0;

            foreach (DwgTableLine row in content.Rows)
            {
                foreach (DwgTableCell cell in row.Cells)
                {
                    if (at < held.Count)
                    {
                        cell.Tooltip = held[at].Tooltip;
                        cell.Custom = held[at].Custom;
                        cell.Items.AddRange(held[at++].Items);
                    }
                }
            }

            WriteTableContent(content);
        }

        private static void TakeLineData(List<DwgTableLine> lines, List<DwgTableLine> held)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                lines[i].Custom = held[i].Custom;
                lines[i].Items.Clear();
                lines[i].Items.AddRange(held[i].Items);
            }
        }

        /// <summary>
        /// The record of a broken table with the rows of its pieces put after its own, the labels a piece repeats left out:
        /// the content of a broken table holds every row, where its record holds those of the first piece alone. The record
        /// itself where the XRECORD of breaks names no piece.
        /// </summary>
        private DwgRecord WithPieces(DwgRecord table, DwgRecord breaks)
        {
            List<KeyValuePair<int, string>> run = breaks?.Body;
            int spacing = run?.FindIndex(g => g.Key == 40) ?? -1;

            if (spacing < 0 || !run.Exists(g => g.Key == 102 && g.Value.Trim() == "ACAD_ROUNDTRIP_2008_TABLE_ENTITY"))
            {
                return table;
            }

            int labels = DwgRecord.Int(run[spacing + 1].Value);
            var body = new List<KeyValuePair<int, string>>(table.Body);
            int rows = 0;

            foreach (KeyValuePair<int, string> named in run.FindAll(g => g.Key == 330))
            {
                DwgRecord piece = _drawing.Find(DwgRecord.Hex(named.Value));

                if (piece == null || piece.Type != "ACAD_TABLE")
                {
                    continue;
                }

                List<int> heights = Places(piece.Body, 141);
                List<int> cells = Places(piece.Body, 171);
                int columns = Places(piece.Body, 142).Count;

                if (columns == 0 || labels >= heights.Count || cells.Count != heights.Count * columns)
                {
                    continue;
                }

                // Where the cells end, in the groups of R2004 and before as in those of R2007, which alone have CELL_VALUEs.
                int end = DxfTable.EndOfCells(piece.Body, cells[cells.Count - 1]);
                List<int> mine = Places(body, 141);
                List<int> own = Places(body, 171);
                int last = DxfTable.EndOfCells(body, own[own.Count - 1]);
                body.InsertRange(last, piece.Body.GetRange(cells[labels * columns], end - cells[labels * columns]));
                body.InsertRange(
                    mine[mine.Count - 1] + 1,
                    heights.GetRange(labels, heights.Count - labels).ConvertAll(at => piece.Body[at])
                );
                rows += heights.Count - labels;
            }

            if (rows == 0)
            {
                return table;
            }

            int count = body.FindIndex(g => g.Key == 91);
            body[count] = new KeyValuePair<int, string>(
                91,
                (DwgRecord.Int(body[count].Value) + rows).ToString(CultureInfo.InvariantCulture)
            );
            return new DwgRecord
            {
                Type = table.Type,
                Body = body,
                Handle = table.Handle,
                Owner = table.Owner,
                XDictionary = table.XDictionary,
            };

            List<int> Places(List<KeyValuePair<int, string>> groups, int code)
            {
                var found = new List<int>();

                for (int i = 0; i < groups.Count; i++)
                {
                    if (groups[i].Key == code)
                    {
                        found.Add(i);
                    }
                }

                return found;
            }
        }

        /// <summary>
        /// Whether a content shows a table as its groups have it: the way its rows run, its rows and columns and their sizes, its merged cells
        /// and the words, number, field, block and own look (turn and block's scale included) of each cell, and its lines. A drawing
        /// changed and saved as a DXF is read again with no table marked as changed, its content as it was before the change.
        /// </summary>
        private bool Shows(DwgTableContent kept, DwgTableContent table, Dictionary<int, DwgCellStyle> styles)
        {
            if (
                RunsUp(kept) != RunsUp(table)
                || kept.Rows.Count != table.Rows.Count
                || kept.Columns.Count != table.Columns.Count
                || !SameSizes(kept.Rows, table.Rows)
                || !SameSizes(kept.Columns, table.Columns)
                || !Ranges(kept).SetEquals(Ranges(table))
            )
            {
                return false;
            }

            HashSet<(int, int)> covered = CoveredBy(table);

            for (int r = 0; r < table.Rows.Count; r++)
            {
                if (kept.Rows[r].Cells.Count != table.Rows[r].Cells.Count)
                {
                    return false;
                }

                for (int c = 0; c < table.Rows[r].Cells.Count; c++)
                {
                    if (!covered.Contains((r, c)) && !Shows(kept, r, c, table.Rows[r].Cells[c], styles))
                    {
                        return false;
                    }
                }
            }

            return SameLines(kept, table, styles);
        }

        /// <summary>Whether a content runs its rows from bottom to top, as MIRROR over a horizontal line leaves a table.</summary>
        private static bool RunsUp(DwgTableContent content) =>
            (content.Style.Overrides & 0x10000) != 0 && (content.Style.Merge & 0x10000) != 0;

        /// <summary>
        /// The table's own lines of the rows of a kind (<see cref="TableOverrides"/>) over those of the kept rows, which were
        /// taken: where the first row of a kind does not have one as the groups give it, set since the content was made, every
        /// row of the kind is given it. A showing the kept row has of its own is left: AutoCAD 2021's DXFOUT writes the table's
        /// own showing of lines the other way round (1 hidden), so that the groups do not tell one that was changed.
        /// </summary>
        private void TakeOwnLines(DwgTableContent content, int[] flags, List<KeyValuePair<int, string>> own)
        {
            var scratch = new DwgTableContent();

            foreach (DwgTableLine row in content.Rows)
            {
                scratch.Rows.Add(
                    new DwgTableLine
                    {
                        StyleId = row.StyleId,
                        Style = new DwgCellStyle { Type = 2 },
                    }
                );
            }

            TableOverrides(scratch, flags, own);

            for (int kind = 1; kind <= 3; kind++)
            {
                int first = content.Rows.FindIndex(row => row.StyleId == kind);

                if (first < 0)
                {
                    continue;
                }

                foreach (DwgCellBorder border in scratch.Rows[first].Style.Borders)
                {
                    DwgCellBorder was = content.Rows[first].Style.Borders.Find(b => b.Edge == border.Edge);
                    int differs = border.Overrides & ~(was?.Overrides ?? 0);

                    if (was != null)
                    {
                        differs |=
                            border.Overrides
                            & (
                                (DwgObjectReader.IndexOf(was.Colour) != DwgObjectReader.IndexOf(border.Colour) ? 8 : 0)
                                | (was.LineWeight != border.LineWeight ? 2 : 0)
                            );
                    }

                    if (differs == 0)
                    {
                        continue;
                    }

                    foreach (DwgTableLine row in content.Rows.FindAll(one => one.StyleId == kind))
                    {
                        DwgCellBorder into = BorderOf(KindOf(row.Style), border.Edge);
                        into.Overrides |= differs;
                        into.Colour = (differs & 8) != 0 ? border.Colour : into.Colour;
                        into.ColourName = (differs & 8) != 0 ? border.ColourName : into.ColourName;
                        into.LineWeight = (differs & 2) != 0 ? border.LineWeight : into.LineWeight;
                        into.Invisible = (differs & 0x10) != 0 ? border.Invisible : into.Invisible;
                        row.Style.Borders.Sort((a, b) => a.Edge.CompareTo(b.Edge));
                    }
                }
            }
        }

        /// <summary>The cell styles of the rows of a table style, by their ids (1 title, 2 header, 3 data).</summary>
        private Dictionary<int, DwgCellStyle> RowStylesOf(ulong style)
        {
            var styles = new Dictionary<int, DwgCellStyle>();
            DwgRecord record = _drawing.Find(style);

            if (record != null)
            {
                foreach (NamedCellStyle one in RowCellStylesOf(record))
                {
                    styles[one.Id] = one.Style;
                }
            }

            return styles;
        }

        // The edge of a border of each side of a cell, right, bottom, left and top (DwgTableCell.Given).
        private static readonly int[] SideEdges = { 0x20, 4, 8, 1 };

        /// <summary>
        /// What one side of a cell reads as from a content: its lineweight, showing (0 hidden) and colour's index, in that order
        /// (<see cref="DwgTableCell.Given"/>), whether <see cref="DwgObjectReader"/> writes the side at all, and the lineweight
        /// and colour its border holds where neither it overrides them nor a line under it gives them.
        /// </summary>
        private struct Side
        {
            public bool Written;

            // Whether the reader writes the showing of the side: only where its border overrides it.
            public bool ShowingWritten;
            public int LineWeight;
            public int Shown;
            public int Colour;
            public int HeldWeight;
            public int HeldColour;

            public int this[int kind] =>
                kind == 0 ? LineWeight
                : kind == 1 ? Shown
                : Colour;

            public bool IsDefault(int kind) =>
                this[kind]
                == (
                    kind == 0 ? -2
                    : kind == 1 ? 1
                    : 0
                );

            // What the line under the side gives, of the table style; null where it has none.
            public DwgCellBorder Under;

            public bool IsUnder(int kind) =>
                Under != null
                && this[kind]
                    == (
                        kind == 0 ? Under.LineWeight
                        : kind == 1 ? (Under.Invisible != 0 ? 0 : 1)
                        : DwgObjectReader.IndexOf(Under.Colour)
                    );

            /// <summary>Whether a value the groups give is the one read here.</summary>
            public bool Is(int kind, int given) =>
                kind == 0 ? given == LineWeight || (LineWeight == -2 && given == HeldWeight)
                : kind == 1 ? (given != 0) == (Shown != 0)
                : given == Colour || (Colour == 0 && given == HeldColour);
        }

        /// <summary>
        /// A side of a cell as <see cref="DwgObjectReader"/> writes it from a content: of the border it is written of, with what
        /// that does not override taken from the line under it; where it is written of none, of the line under it.
        /// </summary>
        private static Side SideOf(
            DwgTableContent content,
            Dictionary<int, DwgCellStyle> styles,
            DwgCellBorder[] borders,
            int r,
            int c,
            int side
        )
        {
            DwgCellBorder under = DwgObjectReader.Under(content, styles, r, c, side);
            DwgCellBorder border = borders[side];
            var read = new Side
            {
                Written = borders[side] != null,
                LineWeight = -2,
                Shown = 1,
                HeldWeight = -2,
                Under = under,
            };

            if (under != null)
            {
                read.LineWeight = under.LineWeight;
                read.Shown = under.Invisible != 0 ? 0 : 1;
                read.Colour = DwgObjectReader.IndexOf(under.Colour);
            }

            if (border == null)
            {
                return read;
            }

            (int weight, int colour, _) = DwgObjectReader.WrittenOf(border, under);
            read.HeldWeight = weight;
            read.HeldColour = DwgObjectReader.IndexOf(colour);
            read.LineWeight = (border.Overrides & 2) != 0 || under != null ? weight : -2;
            read.Colour = (border.Overrides & 8) != 0 || under != null ? read.HeldColour : 0;
            read.ShowingWritten = read.Written && (border.Overrides & 0x10) != 0;
            read.Shown = (border.Overrides & 0x10) != 0 ? (border.Invisible != 0 ? 0 : 1) : read.Shown;
            return read;
        }

        /// <summary>The four sides of every cell of a content, read once.</summary>
        private static Side[][][] SidesOf(DwgTableContent content, Dictionary<int, DwgCellStyle> styles)
        {
            var all = new Side[content.Rows.Count][][];

            for (int r = 0; r < all.Length; r++)
            {
                all[r] = new Side[Math.Min(content.Columns.Count, content.Rows[r].Cells.Count)][];

                for (int c = 0; c < all[r].Length; c++)
                {
                    DwgCellBorder[] borders = DwgObjectReader.EdgesOf(content, styles, r, c);
                    all[r][c] = new Side[4];

                    for (int side = 0; side < 4; side++)
                    {
                        all[r][c][side] = SideOf(content, styles, borders, r, c, side);
                    }
                }
            }

            return all;
        }

        /// <summary>
        /// Whether what the groups give of one property (0 lineweight, 1 showing, 2 colour) of a side of a cell is what the
        /// content reads there. A value given is the side's, or, on a side the reader writes none of, that of the side of the
        /// cell beside which is the same line. One not given is the default, or the table style's (AutoCAD 2021 leaves some of
        /// those out), or given by the cell beside, or a covered cell's of
        /// a merge (<paramref name="covered"/>), which AutoCAD 2021 gives the top of alone.
        /// </summary>
        private static bool Gives(
            Side[][][] read,
            DwgTableContent table,
            int r,
            int c,
            int side,
            int kind,
            bool covered
        )
        {
            Side own = read[r][c][side];
            int? given = table.Rows[r].Cells[c].Given[3 * side + kind];

            // The cell beside, right, bottom, left or top, and its side that is the same line.
            int rr =
                r
                + (
                    side == 1 ? 1
                    : side == 3 ? -1
                    : 0
                );
            int cc =
                c
                + (
                    side == 0 ? 1
                    : side == 2 ? -1
                    : 0
                );
            bool beside = rr >= 0 && rr < read.Length && cc >= 0 && cc < read[rr].Length;

            if (given == null)
            {
                return covered
                    || !own.Written
                    || (kind == 1 && !own.ShowingWritten)
                    || own.IsDefault(kind)
                    || own.IsUnder(kind)
                    || (beside && table.Rows[rr].Cells[cc].Given[3 * ((side + 2) % 4) + kind] != null);
            }

            if (own.Is(kind, given.Value))
            {
                return true;
            }

            if (own.Written || !beside)
            {
                return false;
            }

            Side other = read[rr][cc][(side + 2) % 4];
            return other.Written && other.Is(kind, given.Value);
        }

        /// <summary>
        /// Gives the cells of a content what the groups give of their edges where the content would read otherwise: a line set
        /// back to BYBLOCK, lineweight -2 or drawn, over a row's or a table style's that is not, which
        /// <see cref="OwnOverrides"/> does not take for an override, or whose kept cell style was taken.
        /// </summary>
        private static void TakeGivenLines(DwgTableContent content, Dictionary<int, DwgCellStyle> styles)
        {
            if (
                content.Rows.TrueForAll(row =>
                    row.Cells.TrueForAll(cell => Array.TrueForAll(cell.Given, g => g == null))
                )
            )
            {
                return;
            }

            // Every cell is read before one is changed: a line of one cell is read from the cell beside it too.
            Side[][][] read = SidesOf(content, styles);
            var changes = new List<(DwgTableCell Cell, int Edge, int Kind, int Value)>();

            for (int r = 0; r < read.Length; r++)
            {
                for (int c = 0; c < read[r].Length; c++)
                {
                    DwgTableCell cell = content.Rows[r].Cells[c];

                    for (int side = 0; side < 4; side++)
                    {
                        for (int kind = 0; kind < 3; kind++)
                        {
                            int? given = cell.Given[3 * side + kind];

                            if (given != null && !Gives(read, content, r, c, side, kind, false))
                            {
                                // By the kinds of SetBorder: colour, lineweight, showing.
                                changes.Add(
                                    (
                                        cell,
                                        side,
                                        kind == 0 ? 1
                                        : kind == 1 ? 2
                                        : 0,
                                        given.Value
                                    )
                                );
                            }
                        }
                    }
                }
            }

            foreach ((DwgTableCell cell, int side, int kind, int value) in changes)
            {
                KeyValuePair<int, string> held =
                    kind == 0 && cell.GivenColours != null ? cell.GivenColours[side] : default;
                SetBorder(
                    BorderOf(KindOf(cell.Style), SideEdges[side]),
                    kind,
                    value.ToString(CultureInfo.InvariantCulture),
                    held.Key != 0 ? held.Key : RawOf(value),
                    held.Value
                );
                cell.Style.Borders.Sort((a, b) => a.Edge.CompareTo(b.Edge));
            }
        }

        /// <summary>
        /// Puts the line between two kinds of row in one border, as AutoCAD 2021 keeps it: where the row above gives its bottom a
        /// property that the row below does not give its top, what the top gives goes to that bottom and the top gives none.
        /// AutoCAD reads the top alone of the two, so that a title of blue lines over a header of lineweight -2 lost its bottom
        /// one.
        /// </summary>
        private static void JoinRowLines(DwgTableContent content)
        {
            const int Looks = 2 | 8 | 0x10;

            for (int r = 1; r < content.Rows.Count; r++)
            {
                DwgCellStyle upper = content.Rows[r - 1].Style;
                DwgCellStyle lower = content.Rows[r].Style;
                DwgCellBorder bottom = upper.HasData ? upper.Borders.Find(b => b.Edge == 4) : null;
                DwgCellBorder top = lower.HasData ? lower.Borders.Find(b => b.Edge == 1) : null;

                if (
                    content.Rows[r - 1].StyleId == content.Rows[r].StyleId
                    || bottom == null
                    || top == null
                    || (top.Overrides & Looks) == 0
                    || (bottom.Overrides & ~top.Overrides & Looks) == 0
                )
                {
                    continue;
                }

                bottom.Colour = (top.Overrides & 8) != 0 ? top.Colour : bottom.Colour;
                bottom.ColourName = (top.Overrides & 8) != 0 ? top.ColourName : bottom.ColourName;
                bottom.LineWeight = (top.Overrides & 2) != 0 ? top.LineWeight : bottom.LineWeight;
                bottom.Invisible = (top.Overrides & 0x10) != 0 ? top.Invisible : bottom.Invisible;
                bottom.Overrides |= top.Overrides;
                lower.Borders.Remove(top);
            }
        }

        /// <summary>
        /// Moves the lines under a merged range and right of it from the cells beyond, whose top and left they are, to the
        /// cells of the range, whose bottom and right they are too: AutoCAD 2021 opens a DWG with those of the range alone, and
        /// a line only the cell beyond has is gone: the red line under a title was red under its first column alone. Only
        /// where each cell beyond holds one, as those of the range's first cell are drawn along the whole of it.
        /// </summary>
        private static void TakeToMerged(DwgTableContent content)
        {
            foreach (int[] m in content.Merged)
            {
                var below = new List<(int Row, int Column)>();
                var right = new List<(int Row, int Column)>();

                for (int c = Math.Max(0, m[1]); c <= m[3] && c < content.Columns.Count; c++)
                {
                    below.Add((m[2], c));
                }

                for (int r = Math.Max(0, m[0]); r <= m[2] && r < content.Rows.Count; r++)
                {
                    right.Add((r, m[3]));
                }

                MoveLines(content, below, 1, 0, 1, 4);
                MoveLines(content, right, 0, 1, 8, 0x20);
            }
        }

        // The lines of an edge of the cells beside those given moved to them as their other edge, where each overrides one.
        private static void MoveLines(
            DwgTableContent content,
            List<(int Row, int Column)> cells,
            int down,
            int across,
            int edge,
            int other
        )
        {
            var lines = new List<DwgCellBorder>();

            foreach ((int row, int column) in cells)
            {
                DwgCellStyle from =
                    row >= 0
                    && column >= 0
                    && row + down < content.Rows.Count
                    && column < content.Rows[row].Cells.Count
                    && column + across < content.Rows[row + down].Cells.Count
                        ? content.Rows[row + down].Cells[column + across].Style
                        : null;
                DwgCellBorder line = from?.HasData == true ? from.Borders.Find(b => b.Edge == edge) : null;

                if (line == null || (line.Overrides & (2 | 8 | 0x10)) == 0)
                {
                    return;
                }

                lines.Add(line);
            }

            for (int i = 0; i < cells.Count; i++)
            {
                DwgCellStyle style = KindOf(content.Rows[cells[i].Row].Cells[cells[i].Column].Style);
                DwgCellBorder into = BorderOf(style, other);
                into.Overrides = lines[i].Overrides;
                into.Colour = lines[i].Colour;
                into.ColourName = lines[i].ColourName;
                into.LineWeight = lines[i].LineWeight;
                into.Invisible = lines[i].Invisible;
                style.Borders.Sort((a, b) => a.Edge.CompareTo(b.Edge));
                content.Rows[cells[i].Row + down].Cells[cells[i].Column + across].Style.Borders.Remove(lines[i]);
            }
        }

        /// <summary>The cells a merged range of a content covers, its first left out.</summary>
        private static HashSet<(int, int)> CoveredBy(DwgTableContent table)
        {
            var covered = new HashSet<(int, int)>();

            foreach (int[] m in table.Merged)
            {
                for (int r = Math.Max(0, m[0]); r <= m[2] && r < table.Rows.Count; r++)
                {
                    for (int c = Math.Max(0, m[1]); c <= m[3] && c < table.Columns.Count; c++)
                    {
                        if (r > m[0] || c > m[1])
                        {
                            covered.Add((r, c));
                        }
                    }
                }
            }

            return covered;
        }

        /// <summary>
        /// Whether the colours, lineweights and hidden lines of a table's groups are those its kept content reads as: the rows'
        /// lines are the content's, with the table's own over them (<see cref="TakeOwnLines"/>), and, side by side of its cells,
        /// the groups give what the content would give there (<see cref="Gives"/>).
        /// </summary>
        private static bool SameLines(DwgTableContent kept, DwgTableContent table, Dictionary<int, DwgCellStyle> styles)
        {
            for (int r = 0; r < kept.Rows.Count; r++)
            {
                if (!SameBorders(kept.Rows[r].Style, table.Rows[r].Style))
                {
                    return false;
                }
            }

            kept.Covering.Clear();
            kept.Covering.AddRange(kept.Merged);
            Side[][][] read = SidesOf(kept, styles);
            HashSet<(int, int)> covered = CoveredBy(table);

            for (int r = 0; r < read.Length; r++)
            {
                for (int c = 0; c < read[r].Length && c < table.Rows[r].Cells.Count; c++)
                {
                    // A cell style of the user's own (101 on) gives lines the groups have in the cell, and in the cells beside
                    // it, and the content does not.
                    if (DwgObjectReader.OwnStyleOf(kept, r, c) > 100)
                    {
                        continue;
                    }

                    for (int side = 0; side < 4; side++)
                    {
                        // The cell beside, right, bottom, left or top.
                        int rr =
                            r
                            + (
                                side == 1 ? 1
                                : side == 3 ? -1
                                : 0
                            );
                        int cc =
                            c
                            + (
                                side == 0 ? 1
                                : side == 2 ? -1
                                : 0
                            );

                        if (
                            rr >= 0
                            && rr < read.Length
                            && cc >= 0
                            && cc < read[rr].Length
                            && DwgObjectReader.OwnStyleOf(kept, rr, cc) > 100
                        )
                        {
                            continue;
                        }

                        for (int kind = 0; kind < 3; kind++)
                        {
                            if (!Gives(read, table, r, c, side, kind, covered.Contains((r, c))))
                            {
                                return false;
                            }
                        }
                    }
                }
            }

            return true;
        }

        private static bool SameBorders(DwgCellStyle a, DwgCellStyle b) =>
            a.Borders.Count == b.Borders.Count
            && a.Borders.TrueForAll(one =>
                b.Borders.Exists(other =>
                    other.Edge == one.Edge
                    && other.Overrides == one.Overrides
                    && other.Colour == one.Colour
                    && other.LineWeight == one.LineWeight
                    && other.Invisible == one.Invisible
                )
            );

        private static bool SameSizes(List<DwgTableLine> a, List<DwgTableLine> b)
        {
            for (int i = 0; i < a.Count; i++)
            {
                if (Math.Abs(a[i].Size - b[i].Size) > Tolerance.Default.EqualPoint)
                {
                    return false;
                }
            }

            return true;
        }

        private static HashSet<(int, int, int, int)> Ranges(DwgTableContent content) =>
            new HashSet<(int, int, int, int)>(content.Merged.ConvertAll(m => (m[0], m[1], m[2], m[3])));

        private bool Shows(
            DwgTableContent all,
            int row,
            int column,
            DwgTableCell cell,
            Dictionary<int, DwgCellStyle> rowStyles
        )
        {
            DwgTableCell kept = all.Rows[row].Cells[column];

            if (!SameLook(all, row, column, cell, rowStyles))
            {
                return false;
            }

            // AutoCAD 2021 writes a cell of several contents in the groups as a block cell, naming an anonymous block it makes
            // of them: the content holds them as they are.
            if (kept.Contents.Count > 1 && cell.Contents.Count == 1 && cell.Contents[0].Type == 4)
            {
                return IsAnonymousBlock(cell.Contents[0].Handle);
            }

            // A cell of nothing stands otherwise in the two: with no content, or with a value of no words.
            if (cell.Contents.TrueForAll(now => now.Type == 1 && WordsOf(now.Value).Length == 0))
            {
                return kept.Contents.TrueForAll(was => was.Type == 1 && ShowsWords(kept, was.Value, ""));
            }

            for (int i = 0; i < cell.Contents.Count; i++)
            {
                DwgCellContent now = cell.Contents[i];

                if (i >= kept.Contents.Count || kept.Contents[i].Type != now.Type)
                {
                    return false;
                }

                DwgCellContent was = kept.Contents[i];

                // A block fitted to its cell since the content was made, or no longer fitted.
                if (
                    now.Type == 4
                    && (((was.Format?.Flags ?? 0) ^ (now.Format?.Flags ?? 0)) & DwgContentFormat.AutoScale) != 0
                )
                {
                    return false;
                }

                // A field of the content is its own, not the one the groups name.
                if (now.Type != 1 ? now.Type == 4 && was.Handle != now.Handle : !SameValue(kept, was.Value, now.Value))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Whether a handle names a block record whose name is an anonymous one, <c>*U4</c> and the like.</summary>
        private bool IsAnonymousBlock(ulong handle)
        {
            DwgRecord record = _drawing.Find(handle);
            return record?.Body.Find(group => group.Key == 2).Value?.StartsWith("*U", StringComparison.Ordinal) == true;
        }

        /// <summary>
        /// Whether a value of the content is that of the groups. Where the groups hold a text, the words shown are compared: in
        /// a drawing written as an older one a number or a date is a text there. Else the type and the value are.
        /// </summary>
        private static bool SameValue(DwgTableCell kept, DwgCellValue was, DwgCellValue now) =>
            IsText(now)
                ? ShowsWords(kept, was, WordsOf(now))
                : was.Type == now.Type
                    && was.Long == now.Long
                    && was.Double.Equals(now.Double)
                    && was.Point.SequenceEqual(now.Point)
                    && (was.Bytes ?? Array.Empty<byte>()).SequenceEqual(now.Bytes ?? Array.Empty<byte>());

        /// <summary>
        /// Whether a value of a cell of the content shows some words. A number or a date in the form before R2007 holds none to
        /// compare: the checksum of its words, which AutoCAD keeps beside it to know a cell changed since, tells.
        /// </summary>
        private static bool ShowsWords(DwgTableCell kept, DwgCellValue was, string words)
        {
            string shown = WordsOf(was);

            if (shown.Length > 0 || IsText(was) || was.Type == 0)
            {
                return shown == words;
            }

            int sum = kept.Items.FindIndex(item => item.Key == "ACAD_ROUNDTRIP_2008_CELL_CHECKSUM");
            return sum < 0 || kept.Items[sum].Value.Double == DxfField.Checksum(words);
        }

        /// <summary>
        /// Whether the alignment, fill, colour, text style, text height, turn and block's scale a cell gives in the groups are the
        /// content's: the cell's own there, or its row's, its column's or the table's; and whether no look of the content's own
        /// format is gone from the groups, taken back since. A cell given the style of the table's title or header where it
        /// stands in another row takes its looks from that row style of the table style, which the content does not repeat.
        /// </summary>
        private bool SameLook(
            DwgTableContent all,
            int row,
            int column,
            DwgTableCell cell,
            Dictionary<int, DwgCellStyle> rowStyles
        )
        {
            DwgTableCell kept = all.Rows[row].Cells[column];

            // A cell style of the user's own (101 on) gives looks the groups have in the cell and the content does not.
            if (kept.StyleId > 100 || all.Rows[row].StyleId > 100 || all.Columns[column].StyleId > 100)
            {
                return true;
            }

            var styles = new List<DwgCellStyle>
            {
                kept.Style,
                all.Rows[row].Style,
                all.Columns[column].Style,
                all.Style,
            };

            if (rowStyles.TryGetValue(kept.StyleId, out DwgCellStyle taken))
            {
                styles.Add(taken);
            }

            List<DwgContentFormat> formats = styles.ConvertAll(style => style.Format);
            DwgContentFormat had = kept.Contents.Count > 0 ? kept.Contents[0].Format : null;

            if (had != null)
            {
                formats.Insert(0, had);
            }

            DwgCellStyle own = cell.Style;
            DwgContentFormat look = cell.Contents.Count > 0 ? cell.Contents[0].Format ?? own.Format : own.Format;
            return (had == null || (had.Overrides & ~look.Overrides & 0xEC) == 0)
                && (kept.Style.Overrides & ~own.Overrides & 0x210) == 0
                && ((look.Overrides & 4) == 0 || formats.Exists(f => Near(f.Rotation, look.Rotation)))
                && ((look.Overrides & 8) == 0 || formats.Exists(f => Near(f.Scale, look.Scale)))
                && ((own.Overrides & 0x10) == 0 || styles.Exists(s => s.Format.Alignment == own.Format.Alignment))
                && ((own.Overrides & 0x200) == 0 || styles.Exists(s => SameColour(s.Background, own.Background)))
                && ((look.Overrides & 0x20) == 0 || formats.Exists(f => SameColour(f.Colour, look.Colour)))
                && ((look.Overrides & 0x40) == 0 || formats.Exists(f => f.TextStyle == look.TextStyle))
                && ((look.Overrides & 0x80) == 0 || formats.Exists(f => Near(f.Height, look.Height)));
        }

        /// <summary>
        /// Whether a colour of the content is that of the groups. A drawing of R2000, read or written, holds in one of the two
        /// the index nearest a true colour of the other: a cell filled 200,10,20 read as changed, so that its content was made
        /// anew from the groups and its second content lost. A table changed here is not asked.
        /// </summary>
        private static bool SameColour(int kept, int given) =>
            kept == given
            || (
                ((kept >> 24 & 0xFF) == 0xC2) != ((given >> 24 & 0xFF) == 0xC2)
                && DwgObjectReader.IndexOf(kept) == DwgObjectReader.IndexOf(given)
            );

        private static bool Near(double a, double b) => Math.Abs(a - b) <= Tolerance.Default.EqualPoint;

        private static bool IsText(DwgCellValue value) => value.Type == 4 || value.Type == 512;

        /// <summary>The words a value shows: its text where it holds one, else the text it was last shown as.</summary>
        private static string WordsOf(DwgCellValue value) =>
            !string.IsNullOrEmpty(value.Text) ? value.Text : value.Shown ?? string.Empty;

        /// <summary>What a cell of a TABLECONTENT holds that its TABLE entity does not.</summary>
        private sealed class CellData
        {
            public string Tooltip = string.Empty;
            public int Custom;
            public readonly List<KeyValuePair<string, DwgCellValue>> Items =
                new List<KeyValuePair<string, DwgCellValue>>();
        }

        /// <summary>
        /// The data of each cell of a TABLECONTENT in DXF, in the order of the cells: between its
        /// <c>LINKEDTABLEDATACELL_BEGIN</c> and its end, the tooltip, the custom data's number and the items of its
        /// <c>DATAMAP</c>, each a name (300) and a value between <c>DATAMAP_VALUE</c> and <c>ACVALUE_END</c>.
        /// </summary>
        private static List<CellData> CellDataOf(DwgRecord content)
        {
            var cells = new List<CellData>();
            List<KeyValuePair<int, string>> groups = content.Body;
            CellData cell = null;

            for (int i = 0; i < groups.Count; i++)
            {
                string value = groups[i].Value.Trim();

                if (groups[i].Key == 1 && value == "LINKEDTABLEDATACELL_BEGIN")
                {
                    cell = new CellData();
                    cells.Add(cell);

                    // The cell's state (90), its tooltip (300) and its custom data's number (91) follow.
                    if (i + 3 < groups.Count && groups[i + 2].Key == 300 && groups[i + 3].Key == 91)
                    {
                        cell.Tooltip = DxfReader.Carets(groups[i + 2].Value);
                        cell.Custom = DwgRecord.Int(groups[i + 3].Value);
                        i += 3;
                    }
                }
                else if (groups[i].Key == 309 && value == "LINKEDTABLEDATACELL_END")
                {
                    cell = null;
                }
                else if (
                    cell != null
                    && groups[i].Key == 300
                    && i + 1 < groups.Count
                    && groups[i + 1].Key == 301
                    && groups[i + 1].Value.Trim() == "DATAMAP_VALUE"
                )
                {
                    string name = DxfReader.Carets(groups[i].Value);
                    // The value alone, up to its ACVALUE_END: all the groups after it for each cell took a time that grew with the
                    // square of the cells.
                    int end = groups.FindIndex(i + 2, group => group.Key == 304);
                    var item = new Cursor(groups.GetRange(i + 2, (end < 0 ? groups.Count : end) - i - 2));
                    var found = new DwgCellValue { Flags = item.Int(93), Type = item.Int(90) };

                    if ((found.Flags & 1) == 0)
                    {
                        ReadCellValuePayload(item, found);
                    }

                    found.Unit = item.Int(94);
                    found.Format = item.Words(300);
                    found.Shown = ReadChunkedText(item, 303, 302);
                    cell.Items.Add(new KeyValuePair<string, DwgCellValue>(name, found));
                }
            }

            return cells;
        }

        /// <summary>A collection of custom data: its count, then for each item its name and its value.</summary>
        private void WriteCustomData(List<KeyValuePair<string, DwgCellValue>> items)
        {
            _data.BitLong(items.Count);

            foreach (KeyValuePair<string, DwgCellValue> item in items)
            {
                T(item.Key);
                WriteValue(item.Value);
            }
        }

        /// <summary>A TABLEGEOMETRY: its rows, columns and cells, each its flags, sizes and the places of its contents.</summary>
        private void WriteTableGeometry()
        {
            var geometry = new Cursor(_record.Of("AcDbTableGeometry"));
            _data.BitLong(geometry.Int(90));
            _data.BitLong(geometry.Int(91));
            int cells = geometry.Count(92);
            _data.BitLong(cells);

            for (int i = 0; i < cells; i++)
            {
                _data.BitLong(geometry.Int(93));
                _data.BitDouble(geometry.Double(40));
                _data.BitDouble(geometry.Double(41));
                H(4, geometry.Handle(330));
                int contents = geometry.Count(94);
                _data.BitLong(contents);

                for (int j = 0; j < contents; j++)
                {
                    _data.Point3(geometry.Point(10));
                    _data.Point3(geometry.Point(11));
                    _data.BitDouble(geometry.Double(43));
                    _data.BitDouble(geometry.Double(44));
                    _data.BitDouble(geometry.Double(45));
                    _data.BitDouble(geometry.Double(46));
                    _data.BitLong(geometry.Int(95));
                }
            }
        }

        /// <summary>A value (20.4.99): its flags, type and, unless flag 1 says it holds nothing, the value; its unit, format and text.</summary>
        private void WriteValue(DwgCellValue value) => WriteFieldValue(value);

        private void WriteContentFormat(DwgContentFormat format)
        {
            _data.BitLong(format.Overrides);
            _data.BitLong(format.Flags);
            _data.BitLong(format.DataType);
            _data.BitLong(format.UnitType);
            T(format.FormatString);
            _data.BitDouble(format.Rotation);
            _data.BitDouble(format.Scale);
            _data.BitLong(format.Alignment);
            WriteRawColour(format.Colour, true, format.ColourName);
            H(5, format.TextStyle);
            _data.BitDouble(format.Height);
        }

        private void WriteCellStyle(DwgCellStyle style)
        {
            _data.BitLong(style.Type);
            _data.BitShort(style.HasData ? 1 : 0);

            if (!style.HasData)
            {
                return;
            }

            _data.BitLong(style.Overrides);
            _data.BitLong(style.Merge);
            WriteRawColour(style.Background, true, style.BackgroundName);
            _data.BitLong(style.Layout);
            WriteContentFormat(style.Format);
            _data.BitShort(style.MarginFlags);

            if ((style.MarginFlags & 1) != 0)
            {
                foreach (double margin in style.Margins)
                {
                    _data.BitDouble(margin);
                }
            }

            _data.BitLong(style.Borders.Count);

            foreach (DwgCellBorder border in style.Borders)
            {
                _data.BitLong(border.Edge);

                if (border.Edge == 0)
                {
                    continue;
                }

                _data.BitLong(border.Overrides);
                _data.BitLong(border.Type);
                WriteRawColour(border.Colour, true, border.ColourName);
                _data.BitLong(border.LineWeight);
                H(5, border.Linetype);
                _data.BitLong(border.Invisible);
                _data.BitDouble(border.Spacing);
            }
        }

        /// <summary>
        /// A TABLESTYLE before R2010, the mirror of the reader's: its description, flow, flags, margins and the two bits that
        /// suppress the title and the header, then its data, title and header rows, each a height, alignment, text colour,
        /// fill, whether it is filled and six borders, from R2007 also a data type, a unit type and a format; each row's text
        /// style is a pointer. The colours are of the form of R2004 in every version, as the reader takes them.
        /// </summary>
        private void WriteTableStyleOfR2007()
        {
            var style = new Cursor(_record.Of("AcDbTableStyle"));
            style.Int(280);
            T(style.Words(3));
            _data.BitShort(style.Int(70));
            _data.BitShort(style.Int(71));
            _data.BitDouble(style.Double(40, 0.06));
            _data.BitDouble(style.Double(41, 0.06));
            _data.Bit(style.Int(280) != 0);
            _data.Bit(style.Int(281) != 0);
            var textStyles = new ulong[3];

            for (int row = 0; row < 3; row++)
            {
                // A row that names no text style is one AUDIT cannot repair: it has Standard.
                textStyles[row] = _drawing.HandleOf("STYLE", style.At(7) ? style.Text(7) : "Standard");
                _data.BitDouble(style.Double(140));
                _data.BitShort(style.Int(170));
                WriteColour(style.Int(62), style.TrueColour(420, out string named), named, true);
                WriteColour(style.Int(63, 7), style.TrueColour(421, out string filled), filled, true);
                _data.Bit(style.Int(283) != 0);
                int dataType = style.Int(90, 512);
                int unitType = style.Int(91);
                string format = style.Words(1);

                for (int i = 0; i < 6; i++)
                {
                    _data.BitShort(style.Int(274 + i, -2));
                    _data.Bit(style.Int(284 + i, 1) != 0);
                    WriteColour(style.Int(64 + i), style.TrueColour(422 + i, out string line), line, true);
                }

                if (R2007Plus)
                {
                    _data.BitLong(dataType);
                    _data.BitLong(unitType);
                    T(format);
                }
            }

            foreach (ulong textStyle in textStyles)
            {
                H(5, textStyle);
            }
        }

        /// <summary>
        /// The CELLSTYLEMAP of a table style of R2007 and before, the mirror of the reader's: a count, then each cell style,
        /// its id, kind and name.
        /// </summary>
        private void WriteCellStyleMap()
        {
            List<NamedCellStyle> named = CellStyleMapStyles.TryGetValue(_record.Handle, out DwgRecord style)
                ? RowCellStylesOf(style)
                : CellStylesIn(_record);
            _data.BitLong(named.Count);

            foreach (NamedCellStyle one in named)
            {
                WriteCellStyle(one.Style);
                _data.BitLong(one.Id);
                _data.BitLong(one.Kind);
                T(one.Name);
            }
        }

        /// <summary>
        /// A TABLESTYLE from R2010, made of its groups of R2007: its direction, flags and margins in the cell style Table,
        /// its data, title and header rows as the cell styles _DATA, _TITLE and _HEADER, a border written where it is not
        /// the default (by block, the default lineweight, shown); then the cell styles of its own (101 on) its CELLSTYLEMAP
        /// holds, as the map gives them.
        /// </summary>
        private void WriteTableStyle()
        {
            var style = new Cursor(_record.Of("AcDbTableStyle"));
            int version = style.Int(280);
            string description = style.Words(3);
            int flow = style.Int(70);
            int flags = style.Int(71);
            double horizontal = style.Double(40, 0.06);
            double vertical = style.Double(41, 0.06);
            style.Int(280);
            style.Int(281);
            List<NamedCellStyle> named = RowCellStyles(style, flow, horizontal, vertical, out DwgCellStyle table);

            // AutoCAD 2021 writes 101 here also where the style holds 101 and 102.
            _data.RawChar(version);
            T(description);
            _data.BitLong(flags);
            _data.BitLong(101);
            _handles.Handle(3, 0);
            WriteCellStyle(table);
            _data.BitLong(4);
            _data.BitLong(2);
            T("Table");

            // What its CELLSTYLEMAP gives the rows beyond their groups, then the cell styles of its own (101 on) it holds.
            List<NamedCellStyle> mapped = CellStylesOf(_record);
            KeepOfMap(named, mapped);
            named.AddRange(mapped.FindAll(one => one.Id >= 101));

            // Each cell style after its own id, as AutoCAD writes it: the ids 4 and 5 there crashed AutoCAD 2021.
            _data.BitLong(named.Count);

            foreach (NamedCellStyle one in named)
            {
                _data.BitLong(one.Id);
                WriteCellStyle(one.Style);
                _data.BitLong(one.Id);
                _data.BitLong(one.Kind);
                T(one.Name);
            }
        }

        /// <summary>
        /// Gives the three row styles what the groups of R2007 cannot say and the style's CELLSTYLEMAP keeps: the double
        /// lines, their spacing and the linetypes of the grid, and the margins of a kind of row that are not 0.06, as the
        /// picture of a table takes them. The colours, lineweights and showing of the lines stay those of the groups, which
        /// an edit changes. AutoCAD 2021 draws a table of R2018 written without them with 11 lines for 28.
        /// </summary>
        private static void KeepOfMap(List<NamedCellStyle> rows, List<NamedCellStyle> mapped)
        {
            bool Own(DwgCellStyle style, int i) =>
                style != null
                && (style.MarginFlags & 1) != 0
                && Math.Abs(style.Margins[i] - 0.06) > Tolerance.Default.EqualPoint;
            DwgCellStyle data = mapped.Find(one => one.Id == 3)?.Style;

            foreach (NamedCellStyle row in rows)
            {
                DwgCellStyle kept = mapped.Find(one => one.Id == row.Id)?.Style;

                if (kept == null || !kept.HasData)
                {
                    continue;
                }

                // The margins above and below (0 and 2) and left and right (1 and 3).
                for (int i = 0; i < 4; i++)
                {
                    if (Own(kept, i) || Own(data, i))
                    {
                        row.Style.MarginFlags = 1;
                        row.Style.Margins[i] = Own(kept, i) ? kept.Margins[i] : 0.06;
                    }
                }

                TakeLineStyles(row.Style, kept);
            }
        }

        // A cell's own margins are in the TABLECONTENT alone, not in the groups of R2007: kept with their override flags.
        private static void TakeMargins(DwgCellStyle style, DwgCellStyle was)
        {
            const int Sides = 0x3C00;

            if (was != null && was.HasData && (was.MarginFlags & 1) != 0 && (was.Overrides & Sides) != 0)
            {
                style.MarginFlags = was.MarginFlags;
                style.Margins = (double[])was.Margins.Clone();
                style.Overrides |= was.Overrides & Sides;
            }
        }

        /// <summary>
        /// The cell style Table of a table style (<paramref name="table"/>) and the three of its rows, from its groups after
        /// the margins (the cursor stands at the first row): the rows of DXF are data, title and header; the file holds title
        /// (1), header (2) and data (3), always from the groups, which an edit changes.
        /// </summary>
        private List<NamedCellStyle> RowCellStyles(
            Cursor style,
            int flow,
            double horizontal,
            double vertical,
            out DwgCellStyle table
        )
        {
            bool margins = horizontal != 0.06 || vertical != 0.06;
            var rows = new DwgCellStyle[3];

            for (int i = 0; i < 3; i++)
            {
                rows[i] = RowStyleOf(style);
            }

            table = new DwgCellStyle
            {
                Type = 5,
                HasData = true,
                Merge = flow != 0 ? 0x10000 : 0,
                Format = new DwgContentFormat
                {
                    DataType = 512,
                    Alignment = 1,
                    Height = 0.18,
                },
            };

            foreach (DwgCellStyle one in new[] { table, rows[0], rows[1], rows[2] })
            {
                one.MarginFlags = margins ? 1 : 0;
                one.Margins = new[] { vertical, horizontal, vertical, horizontal, 0.18, 0.18 };
            }

            DwgCellStyle[] ordered = { rows[1], rows[2], rows[0] };
            string[] names = { "_TITLE", "_HEADER", "_DATA" };
            ordered[0].Merge = 0x8000;
            var named = new List<NamedCellStyle>();

            for (int i = 0; i < 3; i++)
            {
                named.Add(
                    new NamedCellStyle
                    {
                        Id = i + 1,
                        Kind = i == 2 ? 2 : 1,
                        Name = names[i],
                        Style = ordered[i],
                    }
                );
            }

            return named;
        }

        /// <summary>
        /// The cell styles AutoCAD keeps in the CELLSTYLEMAP of a table style that has none of its own in the file, as the
        /// file writer makes one for it before R2010: its three rows, from the style's groups.
        /// </summary>
        private List<NamedCellStyle> RowCellStylesOf(DwgRecord record)
        {
            var style = new Cursor(record.Of("AcDbTableStyle"));
            style.Int(280);
            style.Text(3);
            int flow = style.Int(70);
            style.Int(71);
            double horizontal = style.Double(40, 0.06);
            double vertical = style.Double(41, 0.06);
            style.Int(280);
            style.Int(281);
            return RowCellStyles(style, flow, horizontal, vertical, out _);
        }

        /// <summary>A cell style of a table style: its id (1 to 3 its rows, 101 on its own), kind, name and looks.</summary>
        private sealed class NamedCellStyle
        {
            public int Id;
            public int Kind;
            public string Name;
            public DwgCellStyle Style;
        }

        /// <summary>
        /// The cell styles of the CELLSTYLEMAP a table style holds in DXF under its extension dictionary
        /// (<c>ACAD_ROUNDTRIP_2008_TABLESTYLE_CELLSTYLEMAP</c>), in its order; none where it has none or its groups are
        /// not of AutoCAD's order.
        /// </summary>
        private List<NamedCellStyle> CellStylesOf(DwgRecord style)
        {
            DwgRecord map = EntryOf(_drawing.Find(style.XDictionary), 3, "ACAD_ROUNDTRIP_2008_TABLESTYLE_CELLSTYLEMAP");
            return map == null || map.Type != "CELLSTYLEMAP" ? new List<NamedCellStyle>() : CellStylesIn(map);
        }

        /// <summary>The cell styles of a CELLSTYLEMAP, in its order; none where its groups are not of AutoCAD's order.</summary>
        private List<NamedCellStyle> CellStylesIn(DwgRecord map)
        {
            var named = new List<NamedCellStyle>();

            try
            {
                var g = new Cursor(map.Of("AcDbCellStyleMap"));
                int count = g.Count(90);

                for (int i = 0; i < count; i++)
                {
                    Need(g, 300);
                    DwgCellStyle looks = TableFormatOf(g);

                    // A cell style that names no text style (one made in code without it) is one AUDIT cannot repair, as a row is.
                    if (looks.HasData && looks.Format.TextStyle == 0)
                    {
                        looks.Format.TextStyle = _drawing.HandleOf("STYLE", "Standard");
                    }

                    Need(g, 1);
                    named.Add(
                        new NamedCellStyle
                        {
                            Style = looks,
                            Id = g.Int(90),
                            Kind = g.Int(91),
                            Name = g.Text(300),
                        }
                    );
                    Need(g, 309);
                }
            }
            catch (FormatException)
            {
                named.Clear();
            }

            return named;
        }

        /// <summary>A row of a table style, its groups 7 to the last border, as a cell style.</summary>
        private DwgCellStyle RowStyleOf(Cursor style)
        {
            // A row that names no text style (a style made in code without one) is one AUDIT cannot repair: it has Standard.
            ulong textStyle = _drawing.HandleOf("STYLE", style.At(7) ? style.Text(7) : "Standard");
            var format = new DwgContentFormat
            {
                Height = style.Double(140),
                Alignment = style.Int(170),
                Colour = style.Raw(style.Int(62), 420, out string named),
                TextStyle = textStyle,
            };
            format.ColourName = named;
            int fill = style.Raw(style.Int(63, 7), 421, out string fillName);
            bool filled = style.Int(283) != 0;
            format.DataType = style.Int(90, 512);
            format.UnitType = style.Int(91);
            format.FormatString = style.Words(1);
            var row = new DwgCellStyle
            {
                Type = 5,
                HasData = true,
                Background = filled ? fill : unchecked((int)0xC8000000),
                BackgroundName = filled ? fillName : null,
                Format = format,
            };

            // The borders of DXF: top, inside horizontal, bottom, left, inside vertical, right, each its line of AutoCAD's
            // GridLineType; a cell style of a table style holds a border that is not the default with no flags of overrides.
            for (int i = 0; i < 6; i++)
            {
                int weight = style.Int(274 + i, -2);
                bool shown = style.Int(284 + i, 1) != 0;
                int colour = style.Int(64 + i);
                int raw = style.Raw(colour, 422 + i, out string line);

                if (weight != -2 || raw != RawOf(0) || !shown)
                {
                    row.Borders.Add(
                        new DwgCellBorder
                        {
                            Edge = 1 << i,
                            Colour = raw,
                            ColourName = line,
                            LineWeight = weight,
                            Invisible = shown ? 0 : 1,
                        }
                    );
                }
            }

            return row;
        }

        /// <summary>
        /// The TABLECONTENT AutoCAD keeps for a table's round trip: under its extension dictionary's
        /// <c>ACAD_XREC_ROUNDTRIP</c>, the XRECORD's <c>ACAD_ROUNDTRIP_2008_TABLE_ENTITY</c>. Null where there is none.
        /// </summary>
        private DwgRecord RoundTripOf(DwgRecord table)
        {
            DwgRecord found = EntryOf(_drawing.Find(table.XDictionary), 3, "ACAD_XREC_ROUNDTRIP");
            found = EntryOf(found, 102, "ACAD_ROUNDTRIP_2008_TABLE_ENTITY");
            return found != null && found.Type == "TABLECONTENT" ? found : null;
        }

        /// <summary>The record named by the 360 after the group of <paramref name="code"/> that holds <paramref name="name"/>.</summary>
        private DwgRecord EntryOf(DwgRecord record, int code, string name)
        {
            List<KeyValuePair<int, string>> groups = record?.Body ?? new List<KeyValuePair<int, string>>();

            for (int i = 0; i + 1 < groups.Count; i++)
            {
                if (groups[i].Key == code && groups[i].Value.Trim() == name && groups[i + 1].Key == 360)
                {
                    return _drawing.Find(DwgRecord.Hex(groups[i + 1].Value));
                }
            }

            return null;
        }

        /// <summary>
        /// The content of a TABLECONTENT from its DXF, the mirror of the reader's: its columns, rows, cells with their values,
        /// formats and custom data, its own cell style, merged ranges and table style. Null where it holds what no test drawing
        /// has shown (a cell's geometry with that of its contents) or its groups are not of that order.
        /// </summary>
        private static DwgTableContent ContentOfDxf(DwgRecord record)
        {
            try
            {
                var g = new Cursor(record.Body);
                g.SkipTo(100);
                Need(g, 100);
                var content = new DwgTableContent { Name = g.Text(1), Description = g.Words(300) };
                g.SkipTo(100);
                Need(g, 100);
                int columns = g.Count(90);

                for (int i = 0; i < columns; i++)
                {
                    Need(g, 300);
                    Need(g, 1);
                    var column = new DwgTableLine { Name = g.Text(300), Custom = g.Int(91) };
                    CustomDataOf(g, column.Items);
                    Need(g, 309);
                    column.Style = FormattedOf(g);
                    Need(g, 1);
                    column.StyleId = g.Int(90);
                    column.Size = g.Double(40);
                    Need(g, 309);
                    content.Columns.Add(column);
                }

                int rows = g.Count(91);

                for (int i = 0; i < rows; i++)
                {
                    Need(g, 301);
                    Need(g, 1);
                    var row = new DwgTableLine();
                    int cells = g.Count(90);

                    for (int j = 0; j < cells; j++)
                    {
                        row.Cells.Add(CellOfDxf(g));
                    }

                    row.Custom = g.Int(91);
                    CustomDataOf(g, row.Items);
                    Need(g, 309);
                    row.Style = FormattedOf(g);
                    Need(g, 1);
                    row.StyleId = g.Int(90);
                    row.Size = g.Double(40);
                    Need(g, 309);
                    content.Rows.Add(row);
                }

                int fields = g.Count(92);

                for (int i = 0; i < fields; i++)
                {
                    content.Fields.Add(g.Handle(360));
                }

                Need(g, 100);
                Need(g, 300);
                content.Style = TableFormatOf(g);
                int merged = g.Count(90);

                for (int i = 0; i < merged; i++)
                {
                    content.Merged.Add(new[] { g.Int(91), g.Int(92), g.Int(93), g.Int(94) });
                }

                Need(g, 100);
                content.TableStyle = g.Handle(340);
                return content;
            }
            catch (FormatException)
            {
                return null;
            }
        }

        /// <summary>A cell of a TABLECONTENT from its DXF: its linked part with its contents, its format and its style.</summary>
        private static DwgTableCell CellOfDxf(Cursor g)
        {
            Need(g, 300);
            Need(g, 1);
            var cell = new DwgTableCell
            {
                State = g.Int(90),
                Tooltip = g.Words(300),
                Custom = g.Int(91),
            };
            CustomDataOf(g, cell.Items);

            if (g.Int(92) != 0)
            {
                cell.Linked = true;
                cell.LinkHandle = g.Handle(340);
                cell.LinkRows = g.Int(93);
                cell.LinkColumns = g.Int(94);
                cell.LinkExtra = g.Int(96);
            }

            int contents = g.Count(95);

            for (int i = 0; i < contents; i++)
            {
                Need(g, 302);
                Need(g, 1);
                var content = new DwgCellContent { Type = g.Int(90) };

                if (content.Type == 1)
                {
                    Need(g, 300);
                    content.Value = ValueOf(g);
                }
                else
                {
                    content.Handle = g.Handle(340);
                }

                int attributes = g.Count(91);

                for (int j = 0; j < attributes; j++)
                {
                    if (!g.At(330))
                    {
                        throw new FormatException("The table content is not in the order of AutoCAD's DXF.");
                    }

                    content.Attributes.Add(new object[] { g.Handle(330), g.Words(301), g.Int(92) });
                }

                Need(g, 309);
                Need(g, 1);

                if (g.Int(170) != 0)
                {
                    Need(g, 300);
                    content.Format = ContentFormatOf(g);
                }

                Need(g, 309);
                cell.Contents.Add(content);
            }

            Need(g, 309);
            cell.Style = FormattedOf(g);
            Need(g, 1);
            cell.StyleId = g.Int(90);

            int measured = g.Int(91);

            if (measured != 0)
            {
                cell.Extent = new DwgCellExtent
                {
                    Flag = measured,
                    Extra = g.Int(91),
                    Width = g.Double(40),
                    Height = g.Double(41),
                    Handle = g.Handle(330),
                };

                if (g.Int(92) != 0)
                {
                    throw new FormatException("The geometry of a cell's contents is not read.");
                }
            }

            Need(g, 309);
            return cell;
        }

        /// <summary>Custom data from DXF: <c>CUSTOMDATA</c>, its count, then each item its name and its value.</summary>
        private static void CustomDataOf(Cursor g, List<KeyValuePair<string, DwgCellValue>> items)
        {
            Need(g, 301);
            Need(g, 1);
            int count = g.Count(90);

            for (int i = 0; i < count; i++)
            {
                string name = DxfReader.Carets(g.Text(300));
                Need(g, 301);
                items.Add(new KeyValuePair<string, DwgCellValue>(name, ValueOf(g)));
            }

            Need(g, 309);
        }

        /// <summary>
        /// A value from DXF, from its flags (93) to <c>ACVALUE_END</c>; where it has no flags, as a TABLECONTENT of a file of
        /// R2004 or before holds one, the type and the value alone. The record tells which, not the version being written: a
        /// drawing of R2000 written as R2018 keeps its records' form.
        /// </summary>
        private static DwgCellValue ValueOf(Cursor g)
        {
            if (!g.At(93))
            {
                var kept = new DwgCellValue
                {
                    Flags = 0,
                    Old = true,
                    Type = g.Int(90),
                };

                ReadCellValuePayload(g, kept);
                return kept;
            }

            var value = new DwgCellValue { Flags = g.Int(93), Type = g.Int(90) };

            if ((value.Flags & 1) == 0)
            {
                ReadCellValuePayload(g, value);
            }

            value.Unit = g.Int(94);
            value.Format = g.Words(300);
            value.Shown = ReadChunkedText(g, 303, 302);
            Need(g, 304);
            return value;
        }

        /// <summary>Reads the typed payload of a <see cref="DwgCellValue"/> from <paramref name="g"/>: integer (0/1), double (2), date (8), 2D/3D point (16/32), object handle (64) or chunked string (default).</summary>
        private static void ReadCellValuePayload(Cursor g, DwgCellValue value)
        {
            switch (value.Type)
            {
                case 0:
                case 1:
                    value.Long = g.Int(91);
                    break;
                case 2:
                    value.Double = g.Double(140);
                    break;
                case 8:
                case 16:
                case 32:
                    PointOrDateOf(g, value);
                    break;
                case 64:
                    value.Handle = g.Handle(330);
                    break;
                default:
                    value.Text = ReadChunkedText(g, 2, 1);
                    break;
            }
        }

        /// <summary>Reads a text split into 250-character chunks under <paramref name="pieceCode"/> followed by its last part under <paramref name="lastCode"/>.</summary>
        private static string ReadChunkedText(Cursor g, int pieceCode, int lastCode)
        {
            var words = new StringBuilder();

            while (g.At(pieceCode))
            {
                words.Append(g.Text(pieceCode));
            }

            // The pieces are cut where they are, a caret from the character it escapes: read them joined.
            return DxfReader.Carets(words.Append(g.Text(lastCode)).ToString());
        }

        /// <summary>
        /// The data of a value of a date (8: its bytes, after their count in 92), a 2D point (16: 10 and 20) or a 3D point
        /// (32: 11, 21 and 31), from its DXF.
        /// </summary>
        private static void PointOrDateOf(Cursor g, DwgCellValue value)
        {
            if (value.Type == 8)
            {
                if (g.At(92))
                {
                    g.Text(92);
                }

                value.Bytes = g.At(310) ? Unhex(g.Text(310)) : new byte[0];
                return;
            }

            int first = value.Type == 16 ? 10 : 11;
            value.Point[0] = g.Double(first);
            value.Point[1] = g.Double(first + 10);
            value.Point[2] = value.Type == 32 ? g.Double(31) : 0.0;
        }

        /// <summary>The formatted part of a column, row or cell from DXF: its name and its cell style between two marks.</summary>
        private static DwgCellStyle FormattedOf(Cursor g)
        {
            Need(g, 1);
            Need(g, 300);
            DwgCellStyle style = TableFormatOf(g);
            Need(g, 309);
            return style;
        }

        /// <summary>A cell style from its DXF (TABLEFORMAT), the mirror of the reader's.</summary>
        private static DwgCellStyle TableFormatOf(Cursor g)
        {
            Need(g, 1);
            var style = new DwgCellStyle { Type = g.Int(90), HasData = g.Int(170) != 0 };

            if (style.HasData)
            {
                style.Overrides = g.Int(91);
                style.Merge = g.Int(92);
                style.Background = g.Raw(g.Int(62), 420, out style.BackgroundName);
                style.Layout = g.Int(93);
                Need(g, 300);
                style.Format = ContentFormatOf(g);
                style.MarginFlags = g.Int(171);

                if ((style.MarginFlags & 1) != 0)
                {
                    Need(g, 301);
                    Need(g, 1);

                    for (int i = 0; i < 6; i++)
                    {
                        style.Margins[i] = g.Double(40);
                    }

                    Need(g, 309);
                }

                int borders = g.Count(94);

                for (int i = 0; i < borders; i++)
                {
                    var border = new DwgCellBorder { Edge = g.Int(95) };

                    if (border.Edge != 0)
                    {
                        Need(g, 302);
                        Need(g, 1);
                        border.Overrides = g.Int(90);
                        border.Type = g.Int(91);
                        border.Colour = g.Raw(g.Int(62), 420, out border.ColourName);
                        border.LineWeight = g.Int(92);
                        border.Linetype = g.Handle(340);
                        border.Invisible = g.Int(93);
                        border.Spacing = g.Double(40);
                        Need(g, 309);
                    }

                    style.Borders.Add(border);
                }
            }

            Need(g, 309);
            return style;
        }

        /// <summary>A content format from its DXF (CONTENTFORMAT), between its two marks.</summary>
        private static DwgContentFormat ContentFormatOf(Cursor g)
        {
            Need(g, 1);
            var format = new DwgContentFormat
            {
                Overrides = g.Int(90),
                Flags = g.Int(91),
                DataType = g.Int(92),
                UnitType = g.Int(93),
                FormatString = g.Words(300),
                Rotation = g.Double(40),
                Scale = g.Double(140, 1.0),
                Alignment = g.Int(94),
                Colour = g.Raw(g.Int(62), 420, out string named),
                TextStyle = g.Handle(340),
                Height = g.Double(144),
            };
            format.ColourName = named;
            Need(g, 309);
            return format;
        }

        /// <summary>
        /// The content without the cell styles of a table style's own (101 on) that the style does not hold
        /// (<paramref name="held"/>, see <see cref="CellStylesOf"/>): a row of one takes the data's (3), a column or a cell
        /// none.
        /// </summary>
        private static DwgTableContent WithoutOwnStyles(DwgTableContent content, HashSet<int> held)
        {
            foreach (DwgTableLine column in content.Columns)
            {
                column.StyleId = Held(column.StyleId, held) ? column.StyleId : 0;
            }

            foreach (DwgTableLine row in content.Rows)
            {
                row.StyleId = Held(row.StyleId, held) ? row.StyleId : 3;

                foreach (DwgTableCell cell in row.Cells)
                {
                    cell.StyleId = Held(cell.StyleId, held) ? cell.StyleId : 0;
                }
            }

            return content;
        }

        /// <summary>Whether a cell style id is written: one of the rows (1 to 3), none (0), or one the style holds.</summary>
        private static bool Held(int id, HashSet<int> held) => id < 101 || held.Contains(id);

        /// <summary>The ids of the cell styles a table style of a handle holds in its CELLSTYLEMAP; none where it has none.</summary>
        private HashSet<int> OwnStyleIdsOf(ulong style)
        {
            var ids = new HashSet<int>();
            DwgRecord record = _drawing.Find(style);

            if (record != null)
            {
                foreach (NamedCellStyle one in CellStylesOf(record))
                {
                    ids.Add(one.Id);
                }
            }

            return ids;
        }

        /// <summary>Takes the next group, which must be of <paramref name="code"/>.</summary>
        private static void Need(Cursor g, int code)
        {
            if (!g.At(code))
            {
                throw new FormatException("The table content is not in the order of AutoCAD's DXF.");
            }

            g.Text(code);
        }

        /// <summary>The one number of a CMC colour of an index: 0xC0 by layer (256), 0xC1 by block (0), else 0xC3 and the index.</summary>
        private static int RawOf(int index) =>
            index == 256 ? unchecked((int)0xC0000000)
            : index == 0 ? unchecked((int)0xC1000000)
            : unchecked((int)0xC3000000) | (index & 0xFF);
    }
}
