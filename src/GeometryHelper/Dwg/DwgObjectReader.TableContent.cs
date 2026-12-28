using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GeometryHelper.Dwg
{
    /// <content>
    /// The table content of R2010 and later (<see cref="DwgTableContent"/>), which an ACAD_TABLE holds in place of the cells
    /// of R2007, and the cell styles a TABLESTYLE holds.
    /// </content>
    internal sealed partial class DwgObjectReader
    {
        // Set where a table content read holds a part no test drawing has shown in DXF yet.
        private bool _unseen;

        // The TABLECONTENT of the object being read that the DXF leaves out, for its raw object.
        private DwgTableContent _leftContent;

        // The cell styles of the table style read last, by id; and those of each table style a table asked for.
        private Dictionary<int, DwgCellStyle> _readStyles;
        private Dictionary<ulong, Dictionary<int, DwgCellStyle>> _stylesOf;

        /// <summary>
        /// The cell styles of the table style of a handle, by id, read once by a reader of its own; none where the object
        /// map is not given or the style cannot be read.
        /// </summary>
        private Dictionary<int, DwgCellStyle> StylesOf(ulong handle)
        {
            _stylesOf = _stylesOf ?? new Dictionary<ulong, Dictionary<int, DwgCellStyle>>();

            if (_stylesOf.TryGetValue(handle, out Dictionary<int, DwgCellStyle> found))
            {
                return found;
            }

            found = new Dictionary<int, DwgCellStyle>();
            long? at = OffsetOf?.Invoke(handle);

            if (at != null)
            {
                var other = new DwgObjectReader(_file, _classList, _versionName);

                try
                {
                    if (other.Read(handle, at.Value).Decoded && other._readStyles != null)
                    {
                        found = other._readStyles;
                    }
                }
                catch (FormatException)
                {
                    // A style that cannot be read gives no looks to push into the cells.
                }
            }

            _stylesOf[handle] = found;
            return found;
        }

        /// <summary>
        /// The CELLSTYLEMAP AutoCAD writes in DXF for a table style, which a DWG does not hold: each of its cell styles, its
        /// format, then its id, class and name; kept on the style for the transcoder to put under its extension dictionary.
        /// </summary>
        private void AddCellStyleMap(List<object[]> styles)
        {
            DwgObject style = _object;
            _object = new DwgObject { Name = "CELLSTYLEMAP", Decoded = true };
            AddCellStyleGroups(styles);
            style.CellStyleMap = _object;
            _object = style;
        }

        private void AddCellStyleGroups(List<object[]> styles)
        {
            _object.Add(100, "AcDbCellStyleMap");
            _object.Add(90, styles.Count);

            foreach (object[] one in styles)
            {
                _object.Add(300, "CELLSTYLE");
                AddTableFormat((DwgCellStyle)one[0]);
                _object.Add(1, "CELLSTYLE_BEGIN");
                _object.Add(90, (int)one[1]);
                _object.Add(91, (int)one[2]);
                _object.Add(300, TextBytes((string)one[3]));
                _object.Add(309, "CELLSTYLE_END");
            }
        }

        /// <summary>
        /// The CELLSTYLEMAP object of a DWG of R2007 and before, which keeps the cell styles of a table style that a DXF of
        /// AutoCAD 2007 does not hold in its rows: a count, then each style as a table style of R2010 and later holds it (its id, kind
        /// and name after it).
        /// </summary>
        private void ReadCellStyleMapObject()
        {
            int count = Count(_data.BitLong());
            var styles = new List<object[]>(InitialCapacity(count));

            for (int i = 0; i < count; i++)
            {
                DwgCellStyle style = ReadCellStyle();
                int id = _data.BitLong();
                int kind = _data.BitLong();
                styles.Add(new object[] { style, id, kind, Text() });
            }

            AddCellStyleGroups(styles);
        }

        /// <summary>The properties of a cell's looks, in the order AutoCAD 2021 writes a cell's own: 170, 7, 63, 64, 283, 140.</summary>
        private sealed class Looks
        {
            public int? Alignment;
            public ulong? TextStyle;
            public int? Background;
            public string BackgroundName;
            public int? Colour;
            public string ColourName;
            public double? Height;

            /// <summary>Takes from a cell style or a content format the properties its flags override that are not taken yet.</summary>
            public void Take(int overrides, DwgContentFormat format, int background, string backgroundName)
            {
                Alignment = Alignment ?? ((overrides & 0x10) != 0 ? format.Alignment : (int?)null);
                ColourName = Colour == null && (overrides & 0x20) != 0 ? format.ColourName : ColourName;
                Colour = Colour ?? ((overrides & 0x20) != 0 ? format.Colour : (int?)null);
                TextStyle = TextStyle ?? ((overrides & 0x40) != 0 ? format.TextStyle : (ulong?)null);
                Height = Height ?? ((overrides & 0x80) != 0 ? format.Height : (double?)null);
                BackgroundName = Background == null && (overrides & 0x200) != 0 ? backgroundName : BackgroundName;
                Background = Background ?? ((overrides & 0x200) != 0 ? background : (int?)null);
            }

            /// <summary>Takes the properties of a cell style of its own that differ from those of the kind of row, not taken yet.</summary>
            public void TakeDiffering(DwgCellStyle own, DwgCellStyle kind)
            {
                int differing =
                    (own.Format.Alignment != kind.Format.Alignment ? 0x10 : 0)
                    | (own.Format.Colour != kind.Format.Colour ? 0x20 : 0)
                    | (own.Format.TextStyle != kind.Format.TextStyle ? 0x40 : 0)
                    | (own.Format.Height != kind.Format.Height ? 0x80 : 0)
                    | (own.Background != kind.Background ? 0x200 : 0);
                Take(differing, own.Format, own.Background, own.BackgroundName);
            }
        }

        private Encoding TextEncoding => R2007Plus ? Encoding.UTF8 : DwgTranscoder.Latin1;

        private string Text() => TextEncoding.GetString(T());

        private byte[] TextBytes(string text) => TextEncoding.GetBytes(text);

        /// <summary>
        /// An ACAD_TABLE of R2010 and later after its block reference: a version and two values of no known use, its
        /// content, its direction and its break data; written as DXF writes it, in the groups of R2007: the table's own
        /// overrides (93 to 96 and their groups), its rows and columns with their sizes, then each cell with how it is
        /// merged, its overrides and its value.
        /// </summary>
        private void ReadTable2010(ulong block)
        {
            long tableStart = _data.Position;
            int version = _data.RawChar();
            H();
            _data.BitLong();

            if (R2013Plus)
            {
                _data.BitLong();
            }
            else
            {
                _data.Bit();
            }

            DwgTableContent content = ReadTableContent();

            // Warned here, not where the content is read: the TABLECONTENT record holds the same ranges, and a warning
            // of its own would name it, not the table.
            if (content.Outside > 0)
            {
                GeometryHelperLog.Warn(
                    $"DwgReader: the table {_object.Handle:X} of {content.Rows.Count} rows and {content.Columns.Count} "
                        + $"columns lists {content.Outside} merged range(s) reaching outside its cells."
                );
            }

            _data.BitShort();
            double[] direction = _data.Point3();

            if (_data.BitLong() != 0)
            {
                _data.BitLong();
                _data.BitLong();
                _data.BitDouble();
                _data.BitLong();
                _data.BitLong();
                int heights = Count(_data.BitLong());

                for (int i = 0; i < heights; i++)
                {
                    _data.Point3();
                    _data.BitDouble();
                    _data.BitLong();
                }
            }

            int ranges = Count(_data.BitLong());

            for (int i = 0; i < ranges; i++)
            {
                _data.Point3();
                _data.BitLong();
                _data.BitLong();
            }

            _object.Add(100, "AcDbTable");
            _object.Add(280, version);
            _object.Add(342, content.TableStyle);
            _object.Add(343, block);
            _object.AddPoint(11, direction);
            _object.Add(90, 22);
            _object.Add(91, content.Rows.Count);
            _object.Add(92, content.Columns.Count);
            AddTableOverrides(content);

            foreach (DwgTableLine row in content.Rows)
            {
                _object.Add(141, row.Size);
            }

            foreach (DwgTableLine column in content.Columns)
            {
                _object.Add(142, column.Size);
            }

            long tableBits = _data.Position - tableStart;

            if ((long)content.Rows.Count * content.Columns.Count > Math.Max(1024L, tableBits))
            {
                throw new FormatException("The table names more cells than its data can hold.");
            }

            Dictionary<int, DwgCellStyle> styles = StylesOf(content.TableStyle);

            for (int r = 0; r < content.Rows.Count; r++)
            {
                for (int c = 0; c < content.Columns.Count; c++)
                {
                    AddTableCell(content, styles, r, c);
                }
            }
        }

        /// <summary>
        /// The table's own overrides of R2007, as AutoCAD 2021 writes them from R2010: the flags 93 to 96, then their groups
        /// in its head, the margins of the table's own cell style (40 horizontal, 41 vertical), then of the first row of each
        /// kind (data, title, header, <see cref="GeometryHelper.Dxf.DxfTable.KindsInFile"/>) the looks and the lines its cell style overrides, by property: heights, alignments,
        /// fills, colours, the lines' colours and showing, whether filled, text styles and the lines' lineweights; each line
        /// of a kind in the order top, inside horizontal, bottom, left, inside vertical, right.
        /// </summary>
        private void AddTableOverrides(DwgTableContent content)
        {
            var flags = new int[4];
            var groups = new List<DwgGroup>();
            DwgCellStyle table = content.Style;

            // Whether the title and the header are shown is in the rows' cell styles alone: the title is the first row, of
            // style 1, and the header the next, of style 2. A table that leaves one out says so as its own (bits 1 and 2 of
            // 93, then 280 and 281), as AutoCAD 2021 reads its DWG, whose table styles suppress nothing. A row of a style
            // of its own says nothing.
            bool Plain(int row, int kind) =>
                content.Rows[row].StyleId >= 1 && content.Rows[row].StyleId <= 3 && content.Rows[row].StyleId != kind;
            int rows = content.Rows.Count;
            bool noTitle = rows > 0 && Plain(0, 1);
            int header = rows > 0 && content.Rows[0].StyleId == 1 ? 1 : 0;
            bool noHeader = header < rows ? Plain(header, 2) : rows > 0;

            if (noTitle)
            {
                flags[0] |= 1;
                groups.Add(new DwgGroup(280, 1));
            }

            if (noHeader)
            {
                flags[0] |= 2;
                groups.Add(new DwgGroup(281, 1));
            }

            // The flow of the table's own, such as the one MIRROR over a horizontal line gives: 1 from bottom to top.
            if (table.HasData && (table.Overrides & 0x10000) != 0)
            {
                flags[0] |= 4;
                groups.Add(new DwgGroup(70, (table.Merge & 0x10000) != 0 ? 1 : 0));
            }

            if (table.HasData && (table.Overrides & 0x400) != 0)
            {
                flags[0] |= 8;
                groups.Add(new DwgGroup(40, table.Margins[1]));
            }

            if (table.HasData && (table.Overrides & 0x800) != 0)
            {
                flags[0] |= 16;
                groups.Add(new DwgGroup(41, table.Margins[0]));
            }

            var kinds = new DwgCellStyle[3];

            foreach (DwgTableLine row in content.Rows)
            {
                if (row.StyleId >= 1 && row.StyleId <= 3 && kinds[row.StyleId - 1] == null && row.Style.HasData)
                {
                    kinds[row.StyleId - 1] = row.Style;
                }
            }

            int[] lineColours = { 64, 65, 66, 63, 68, 69 };

            // Each property in turn: 140 (bits 20 on), 170 (14), 63 (11), 64 (5), the lines' colours (94) and showing (96),
            // 283 (8), 7 (17), the lines' lineweights (95).
            for (int property = 0; property < 9; property++)
            {
                foreach (int k in GeometryHelper.Dxf.DxfTable.KindsInFile)
                {
                    DwgCellStyle style = kinds[k];

                    if (style == null)
                    {
                        continue;
                    }

                    int o = style.Overrides;
                    DwgContentFormat format = style.Format;
                    bool none = ((style.Background >> 24) & 0xFF) == 0xC8;

                    switch (property)
                    {
                        case 0 when (o & 0x80) != 0:
                            flags[0] |= 1 << (20 + k);
                            groups.Add(new DwgGroup(140, format.Height));
                            break;
                        case 1 when (o & 0x10) != 0:
                            flags[0] |= 1 << (14 + k);
                            groups.Add(new DwgGroup(170, format.Alignment));
                            break;
                        case 2 when (o & 0x200) != 0 && !none:
                            flags[0] |= 1 << (11 + k);
                            AddOwnColour(groups, 63, style.Background, style.BackgroundName);
                            break;
                        case 3 when (o & 0x20) != 0:
                            flags[0] |= 1 << (5 + k);
                            AddOwnColour(groups, 64, format.Colour, format.ColourName);
                            break;
                        case 4:
                        case 5:
                        case 8:
                            int kind =
                                property == 4 ? 0
                                : property == 5 ? 2
                                : 1;
                            int bit =
                                property == 4 ? 8
                                : property == 5 ? 0x10
                                : 2;

                            for (int line = 0; line < 6; line++)
                            {
                                DwgCellBorder border = style.Borders.Find(b => b.Edge == 1 << line);

                                if (border == null || (border.Overrides & bit) == 0)
                                {
                                    continue;
                                }

                                flags[kind + 1] |= 1 << (k * 6 + line);

                                if (kind == 0)
                                {
                                    AddOwnColour(groups, lineColours[line], border.Colour, border.ColourName);
                                    continue;
                                }

                                groups.Add(
                                    kind == 1
                                        ? new DwgGroup(274 + line, border.LineWeight)
                                        : new DwgGroup(284 + line, border.Invisible != 0 ? 0 : 1)
                                );
                            }

                            break;
                        case 6 when (o & 0x200) != 0:
                            flags[0] |= 1 << (8 + k);
                            groups.Add(new DwgGroup(283, none ? 1 : 0));
                            break;
                        case 7 when (o & 0x40) != 0:
                            flags[0] |= 1 << (17 + k);
                            groups.Add(new DwgGroup(7, new DwgName(format.TextStyle, "Standard")));
                            break;
                    }
                }
            }

            for (int code = 93; code <= 96; code++)
            {
                _object.Add(code, flags[code - 93]);
            }

            _object.Body.AddRange(groups);
        }

        /// <summary>
        /// How the cell of row <paramref name="r"/> and column <paramref name="c"/> is merged, as groups 173, 175 and 176
        /// give it: whether another cell covers it, and the columns and rows it spans.
        /// </summary>
        private static int[] MergeOf(DwgTableContent content, int r, int c)
        {
            foreach (int[] range in content.Covering)
            {
                if (r < range[0] || r > range[2] || c < range[1] || c > range[3])
                {
                    continue;
                }

                // A span past what an int holds, of a broken file, stays the largest one.
                return r == range[0] && c == range[1]
                    ? new[]
                    {
                        0,
                        (int)Math.Min(int.MaxValue, (long)range[3] - range[1] + 1),
                        (int)Math.Min(int.MaxValue, (long)range[2] - range[0] + 1),
                    }
                    : new[] { 1, 1, 1 };
            }

            return new[] { 0, 1, 1 };
        }

        /// <summary>The merged range (top row, left column, bottom row, right column) that holds a cell; null for none.</summary>
        private static int[] RangeOf(DwgTableContent content, int r, int c) =>
            content.Covering.Find(range => r >= range[0] && r <= range[2] && c >= range[1] && c <= range[3]);

        /// <summary>Whether a cell keeps borders, and overrides the colour, lineweight or showing of none of them.</summary>
        private static bool BordersOfNoLooks(DwgTableCell cell) =>
            cell.Style.HasData
            && cell.Style.Borders.Exists(border => border.Overrides != 0)
            && !cell.Style.Borders.Exists(border => (border.Overrides & LineLooks) != 0);

        /// <summary>
        /// A cell in the groups of R2007: its kind, edges, merging, flags, rotation, block, the overrides AutoCAD 2021 writes
        /// for it and its value. Its looks are its content's own, else its cell style's, its row's, its column's, else those
        /// of a cell style of its own (101 on, of the cell, else its column, else its row) where they differ from those of
        /// its kind of row; written 170, 7, 63, 64, 283, 140. Its edges are its top and left, and its right and bottom in the
        /// last column and row: each its own border, else the one its neighbour shares, else its row's outer one where the
        /// edge is the row's, else, at the top of a row of another style than the cell above, the bottom border of that
        /// style; written right, bottom, left, top, each a lineweight, whether hidden where that is overridden (1 hidden)
        /// and a colour. A cell of a
        /// merged range gives its own edges as if nothing were merged, as AutoCAD 2021 does, and the line under a range of one
        /// row, or right of one of one column, is its first cell's all along (<see cref="Far"/>). The last cell of a range,
        /// in a column of another cell style than the range's first cell takes, gives the edges of the range at its corner as
        /// that style has them: a title over three columns, the third of a style of its own, its top and right on its third
        /// cell. The last cell of a range that reaches outside the table is the last one the table has.
        /// </summary>
        private void AddTableCell(DwgTableContent table, Dictionary<int, DwgCellStyle> styles, int r, int c)
        {
            List<DwgTableCell> cells = table.Rows[r].Cells;
            DwgTableCell cell = c < cells.Count ? cells[c] : new DwgTableCell();
            int[] merge = MergeOf(table, r, c);
            DwgCellContent content = cell.Contents.Count > 0 ? cell.Contents[0] : null;
            bool block = content != null && content.Type == 4;
            DwgTableLine row = table.Rows[r];
            DwgTableLine column = table.Columns[c];
            var looks = new Looks();

            if (content?.Format != null)
            {
                looks.Take(content.Format.Overrides, content.Format, 0, null);
            }

            foreach (DwgCellStyle style in new[] { cell.Style, row.Style, column.Style })
            {
                if (style.HasData)
                {
                    looks.Take(style.Overrides, style.Format, style.Background, style.BackgroundName);
                }
            }

            int own = OwnStyleOf(table, r, c);
            int kind = KindOf(table, r);

            if (
                own != kind
                && own >= 1
                && styles.TryGetValue(own, out DwgCellStyle custom)
                && styles.TryGetValue(kind, out DwgCellStyle ofKind)
            )
            {
                looks.TakeDiffering(custom, ofKind);
            }

            // A cell a merged range covers gives its value, and the flag of its content's format, only where the value holds
            // something: words kept under a merge are written, an empty value is not, and a field is kept, as AutoCAD 2021
            // keeps one a cell is given after it was merged over.
            bool shown = merge[0] == 0 || content?.Type == 2 || (content?.Type == 1 && (content.Value.Flags & 1) == 0);
            int flags = content?.Format != null && shown ? 0x40000 : 0;
            var groups = new List<DwgGroup>();

            if (looks.Alignment != null)
            {
                flags |= 1;
                groups.Add(new DwgGroup(170, looks.Alignment.Value));
            }

            if (looks.TextStyle != null)
            {
                flags |= 0x10;
                groups.Add(new DwgGroup(7, new DwgName(looks.TextStyle.Value, "Standard")));
            }

            bool none = looks.Background != null && ((looks.Background.Value >> 24) & 0xFF) == 0xC8;

            if (looks.Background != null && !none)
            {
                flags |= 4;
                AddOwnColour(groups, 63, looks.Background.Value, looks.BackgroundName);
            }

            if (looks.Colour != null)
            {
                flags |= 8;
                AddOwnColour(groups, 64, looks.Colour.Value, looks.ColourName);
            }

            if (looks.Background != null)
            {
                flags |= 2;
                groups.Add(new DwgGroup(283, none ? 1 : 0));
            }

            if (looks.Height != null)
            {
                flags |= 0x20;
                groups.Add(new DwgGroup(140, looks.Height.Value));
            }

            // The edges right, bottom, left, top: their bit of 172, of the flags (colour; lineweight and showing on by 4
            // and 8 places), and their groups. A cell of a merged range gives its own, as if nothing were merged
            // (EdgesOf).
            int edges = 0;
            DwgCellBorder[] borders = EdgesOf(table, styles, r, c);
            int[] edgeBits = { 2, 4, 8, 1 };
            int[] flagBits = { 0x80, 0x100, 0x200, 0x40 };
            int[] codes = { 5, 6, 8, 9 };

            for (int i = 0; i < 4; i++)
            {
                DwgCellBorder border = borders[i];

                if (border == null)
                {
                    continue;
                }

                edges |= edgeBits[i];
                flags |= flagBits[i] | (flagBits[i] << 4) | (flagBits[i] << 8);

                // AutoCAD 2021 writes all three of a line a cell overrides one of: the others are the table style's, which the
                // cell would lose to by block and -2 written for them.
                DwgCellBorder under = Under(table, styles, r, c, i);
                (int weight, int colour, string named) = WrittenOf(border, under);
                groups.Add(new DwgGroup(270 + codes[i], weight));

                if ((border.Overrides & 0x10) != 0)
                {
                    groups.Add(new DwgGroup(280 + codes[i], border.Invisible != 0 ? 0 : 1));
                }

                AddOwnColour(groups, 60 + codes[i], colour, named);
            }

            _object.Add(171, block ? 2 : 1);
            _object.Add(172, edges);
            _object.Add(173, merge[0]);
            _object.Add(174, block && ((content.Format?.Flags ?? 0) & DwgContentFormat.AutoScale) != 0 ? 1 : 0);
            _object.Add(175, merge[1]);
            _object.Add(176, merge[2]);
            _object.Add(91, flags);
            _object.Add(178, 0);
            _object.Add(145, content?.Format?.Rotation ?? 0.0);

            // The field of a cell (344), which then holds no words of its own: an empty string, as AutoCAD writes it.
            bool field = content != null && content.Type == 2;

            if (block)
            {
                _object.Add(340, content.Handle);
                _object.Add(144, content.Format?.Scale ?? 1.0);

                if (content.Attributes.Count > 0)
                {
                    _object.Add(179, content.Attributes.Count);

                    foreach (object[] attribute in content.Attributes)
                    {
                        _object.Add(331, (ulong)attribute[0]);
                        _object.Add(300, attribute[1]);
                    }
                }
            }
            else if (field)
            {
                _object.Add(344, content.Handle);
            }

            _object.Body.AddRange(groups);
            _object.Add(92, 0);
            DwgCellValue value =
                content != null && content.Type == 1 && shown ? content.Value
                : field ? new DwgCellValue { Type = 4 }
                : new DwgCellValue { Flags = 7 };
            _object.Add(301, "CELL_VALUE");
            AddValue(value);
        }

        /// <summary>
        /// The borders a cell's edges are written of, right, bottom, left and top, as <see cref="AddTableCell"/> writes them
        /// (see there); null for a side with none.
        /// </summary>
        internal static DwgCellBorder[] EdgesOf(
            DwgTableContent table,
            Dictionary<int, DwgCellStyle> styles,
            int r,
            int c
        )
        {
            DwgTableCell cell = CellAt(table, r, c);
            DwgTableLine row = table.Rows[r];
            int own = OwnStyleOf(table, r, c);
            int[] range = RangeOf(table, r, c);

            // The last cell of a range that takes another cell style than its first, whose borders say nothing of their looks:
            // the lines of the range at its corner are those of its own style. The last cell of a range that reaches outside
            // the table is the last of it that the table has.
            if (
                range != null
                && r == Math.Min(range[2], table.Rows.Count - 1)
                && c == Math.Min(range[3], table.Columns.Count - 1)
                && own != OwnStyleOf(table, range[0], range[1])
                && BordersOfNoLooks(CellAt(table, range[0], range[1]))
            )
            {
                List<DwgCellBorder> kept = CellAt(table, range[0], range[1]).Style.Borders;
                return new[]
                {
                    c == table.Columns.Count - 1 ? kept.Find(b => b.Edge == 0x20) : null,
                    r == table.Rows.Count - 1 ? kept.Find(b => b.Edge == 4) : null,
                    c == range[1] ? kept.Find(b => b.Edge == 8) : null,
                    r == range[0] ? kept.Find(b => b.Edge == 1) : null,
                };
            }

            var edges = new[]
            {
                c == table.Columns.Count - 1 ? Over(Far(table, r, c, 0x20), Outer(row, 0x20)) : null,
                r == table.Rows.Count - 1 ? Over(Far(table, r, c, 4), Outer(row, 4)) : null,
                Over(Own(cell, 8) ?? (c > 0 ? Far(table, r, c - 1, 0x20) : null), c > 0 ? Inside(row) : Outer(row, 8)),
                Over(
                    Own(cell, 1) ?? (r > 0 ? Far(table, r - 1, c, 4) : null),
                    Over(Outer(row, 1), r > 0 ? Outer(table.Rows[r - 1], 4) : null)
                ) ?? (r > 0 && own == KindOf(table, r) ? Boundary(table, styles, r, c, own) : null),
            };

            // An edge nothing else gives is that of a built-in cell style that is not the one of the row's kind.
            bool[] written = { c == table.Columns.Count - 1, r == table.Rows.Count - 1, true, true };

            for (int side = 0; side < 4; side++)
            {
                edges[side] = edges[side] ?? (written[side] ? OfGivenStyle(table, styles, r, c, side) : null);
            }

            return edges;
        }

        /// <summary>
        /// The kind of a row as the groups of R2007 tell it, by its place: the title first (1) and the header next (2), where
        /// the row is of that style or of a user's own, else a data row (3), whatever built-in cell style it is given.
        /// </summary>
        private static int KindOf(DwgTableContent table, int r)
        {
            int style = table.Rows[r].StyleId;
            bool builtIn = style >= 1 && style <= 3;
            return r == 0 && (!builtIn || style == 1) ? 1
                : r <= 1 && (builtIn ? style == 2 : r == 1) ? 2
                : 3;
        }

        /// <summary>The colour by block, as a CMC colour of one number.</summary>
        private const int ByBlock = unchecked((int)0xC1000000);

        /// <summary>The built-in cell style a cell is given, itself or by its column, that is not its row's kind; else 0.</summary>
        private static int GivenStyle(DwgTableContent table, int r, int c)
        {
            int cell = CellAt(table, r, c).StyleId;
            int given = cell != 0 ? cell : table.Columns[c].StyleId;
            return given >= 1 && given <= 3 && given != KindOf(table, r) ? given : 0;
        }

        /// <summary>
        /// The line of a side (right, bottom, left, top) that a built-in cell style gives, where it is not the one of the
        /// row's kind: a cell given the title's style among data rows of red lines has its four lines by block, as AutoCAD
        /// 2021 writes them, the lines it shares with its neighbours too. A row given such a style gives its sides and the
        /// bottom of the table, and leaves the line it shares with the row above. Null for none.
        /// </summary>
        private static DwgCellBorder OfGivenStyle(
            DwgTableContent table,
            Dictionary<int, DwgCellStyle> styles,
            int r,
            int c,
            int side
        )
        {
            int[] edge = { 0x20, 4, 8, 1 };
            int id = GivenStyle(table, r, c);
            int line = edge[side];

            if (id == 0 && side == 2 && c > 0)
            {
                id = GivenStyle(table, r, c - 1);
                line = 0x20;
            }
            else if (id == 0 && side == 3 && r > 0)
            {
                id = GivenStyle(table, r - 1, c);
                line = 4;
            }

            int row = table.Rows[r].StyleId;

            if (id == 0 && side != 3 && row >= 1 && row <= 3 && row != KindOf(table, r))
            {
                id = row;
                line = side == 2 && c > 0 ? 0x10 : edge[side];
            }

            if (
                id == 0
                || !styles.TryGetValue(id, out DwgCellStyle given)
                || !styles.TryGetValue(KindOf(table, r), out DwgCellStyle ofKind)
            )
            {
                return null;
            }

            // A style that says nothing of a line has it by block, of the default lineweight, shown (see AddRowStyle).
            DwgCellBorder border = given.Borders.Find(b => b.Edge == line);
            DwgCellBorder usual = ofKind.Borders.Find(b => b.Edge == line);
            int colour = border?.Colour ?? ByBlock;
            int lineWeight = border?.LineWeight ?? -2;
            int invisible = border?.Invisible ?? 0;

            if (
                IndexOf(colour) == IndexOf(usual?.Colour ?? ByBlock)
                && lineWeight == (usual?.LineWeight ?? -2)
                && invisible == (usual?.Invisible ?? 0)
            )
            {
                return null;
            }

            return new DwgCellBorder
            {
                Edge = edge[side],
                // Its colour and lineweight, and that it is hidden where it is.
                Overrides = 8 | 2 | (invisible != 0 ? 0x10 : 0),
                Colour = colour,
                ColourName = border?.ColourName,
                LineWeight = lineWeight,
                Invisible = invisible,
            };
        }

        /// <summary>
        /// The border a cell overrides of its bottom (4) or right (0x20) line; for a cell a merged range of one row, or of one
        /// column, covers, that of the range's first cell, which AutoCAD 2021 draws along the whole range: the line under a
        /// title given red borders is red from side to side. Null for none.
        /// </summary>
        private static DwgCellBorder Far(DwgTableContent table, int r, int c, int edge)
        {
            DwgCellBorder border = Own(CellAt(table, r, c), edge);

            if (border != null || table.Covering.Count == 0)
            {
                return border;
            }

            int[] range = RangeOf(table, r, c);
            return range != null && (edge == 4 ? range[0] == range[2] : range[1] == range[3])
                ? Own(CellAt(table, range[0], range[1]), edge)
                : null;
        }

        /// <summary>
        /// A border with the colour, lineweight and showing it does not override taken from the one under it, as AutoCAD 2021
        /// writes a cell of a table whose data lines are red, given a bottom of 0.50 of its own: red and 0.50.
        /// </summary>
        private static DwgCellBorder Over(DwgCellBorder border, DwgCellBorder under)
        {
            int taken = border == null || under == null ? 0 : under.Overrides & ~border.Overrides & LineLooks;
            return border == null ? under
                : taken == 0 ? border
                : new DwgCellBorder
                {
                    Edge = border.Edge,
                    Overrides = border.Overrides | taken,
                    Colour = (taken & 8) != 0 ? under.Colour : border.Colour,
                    ColourName = (taken & 8) != 0 ? under.ColourName : border.ColourName,
                    LineWeight = (taken & 2) != 0 ? under.LineWeight : border.LineWeight,
                    Invisible = (taken & 0x10) != 0 ? under.Invisible : border.Invisible,
                };
        }

        /// <summary>
        /// The line down inside a row: what its cell style overrides of it that it overrides of its left or right line too, as
        /// AutoCAD 2021 draws it and writes it on its cells; alone, it is not drawn. Null for none.
        /// </summary>
        private static DwgCellBorder Inside(DwgTableLine row)
        {
            DwgCellBorder inside = Outer(row, 0x10);

            if (inside == null)
            {
                return null;
            }

            int drawn =
                inside.Overrides & ((Outer(row, 8)?.Overrides ?? 0) | (Outer(row, 0x20)?.Overrides ?? 0)) & LineLooks;
            return drawn == 0
                ? null
                : new DwgCellBorder
                {
                    Edge = inside.Edge,
                    Overrides = drawn,
                    Colour = inside.Colour,
                    ColourName = inside.ColourName,
                    LineWeight = inside.LineWeight,
                    Invisible = inside.Invisible,
                };
        }

        /// <summary>
        /// The lineweight, the colour and the name of the colour an edge of a cell is written with, of a border: its own where it
        /// overrides it, else that of the line under it (<see cref="Under"/>).
        /// </summary>
        internal static (int LineWeight, int Colour, string ColourName) WrittenOf(
            DwgCellBorder border,
            DwgCellBorder under
        ) =>
            (
                (border.Overrides & 2) != 0 || under == null ? border.LineWeight : under.LineWeight,
                (border.Overrides & 8) != 0 || under == null ? border.Colour : under.Colour,
                (border.Overrides & 8) != 0 || under == null ? border.ColourName : under.ColourName
            );

        /// <summary>
        /// The line of a side of a cell (right, bottom, left, top) as it is with nothing of the cell's own: of the cell style the
        /// cell takes, an inside line where the cell beyond takes the same, else an outer one; null where the style has none.
        /// </summary>
        internal static DwgCellBorder Under(
            DwgTableContent table,
            Dictionary<int, DwgCellStyle> styles,
            int r,
            int c,
            int side
        )
        {
            int own = OwnStyleOf(table, r, c);

            if (!styles.TryGetValue(own, out DwgCellStyle style))
            {
                return null;
            }

            bool inside =
                side == 0 ? c < table.Columns.Count - 1
                : side == 2 ? c > 0
                : side == 1 ? r < table.Rows.Count - 1 && OwnStyleOf(table, r + 1, c) == own
                : r > 0 && OwnStyleOf(table, r - 1, c) == own;
            int edge =
                inside ? (side == 0 || side == 2 ? 0x10 : 2)
                : side == 0 ? 0x20
                : side == 1 ? 4
                : side == 2 ? 8
                : 1;
            return style.Borders.Find(border => border.Edge == edge);
        }

        /// <summary>The cell of a row and column; an empty one where the row holds fewer cells.</summary>
        private static DwgTableCell CellAt(DwgTableContent table, int r, int c)
        {
            List<DwgTableCell> cells = table.Rows[r].Cells;
            return c < cells.Count ? cells[c] : new DwgTableCell();
        }

        /// <summary>The cell style a cell takes: its own, else its column's, else its row's.</summary>
        internal static int OwnStyleOf(DwgTableContent table, int r, int c)
        {
            int cell = CellAt(table, r, c).StyleId;
            int column = table.Columns[c].StyleId;
            return cell != 0 ? cell
                : column != 0 ? column
                : table.Rows[r].StyleId;
        }

        /// <summary>The border of an edge a cell overrides itself; null for none.</summary>
        private static DwgCellBorder Own(DwgTableCell cell, int edge) => Overridden(cell.Style, edge);

        /// <summary>The outer border of an edge a row's cell style overrides; null for none.</summary>
        private static DwgCellBorder Outer(DwgTableLine row, int edge) => Overridden(row.Style, edge);

        private static DwgCellBorder Overridden(DwgCellStyle style, int edge) =>
            style.HasData ? style.Borders.Find(b => b.Edge == edge && (b.Overrides & LineLooks) != 0) : null;

        // What a border overrides of a line that the groups of R2007 give: its lineweight, colour and showing. AutoCAD 2021
        // keeps on each cell of a table borders that override the type, linetype and spacing alone (0x25), and writes none of
        // them in DXF.
        private const int LineLooks = 2 | 8 | 0x10;

        /// <summary>
        /// The bottom border of the style of the cell above where it is not the default and the top border of the
        /// cell's own style, a style of a kind of row, is, as AutoCAD writes the line under a title of lineweight 0.35 on each
        /// cell of the header below; null where there is none to write.
        /// </summary>
        private static DwgCellBorder Boundary(
            DwgTableContent table,
            Dictionary<int, DwgCellStyle> styles,
            int r,
            int c,
            int own
        )
        {
            int above = OwnStyleOf(table, r - 1, c);

            if (
                own > 3
                || above == own
                || !styles.TryGetValue(above, out DwgCellStyle upper)
                || !styles.TryGetValue(own, out DwgCellStyle lower)
            )
            {
                return null;
            }

            DwgCellBorder bottom = upper.Borders.Find(b => b.Edge == 4);
            DwgCellBorder top = lower.Borders.Find(b => b.Edge == 1);

            if (bottom == null || IsDefault(bottom) || (top != null && !IsDefault(top)))
            {
                return null;
            }

            return new DwgCellBorder
            {
                Edge = 1,
                // Its colour and lineweight, and that it is hidden where it is.
                Overrides = 8 | 2 | (bottom.Invisible != 0 ? 0x10 : 0),
                Colour = bottom.Colour,
                ColourName = bottom.ColourName,
                LineWeight = bottom.LineWeight,
                Invisible = bottom.Invisible,
            };
        }

        /// <summary>Whether a border of a cell style is drawn, BYBLOCK of lineweight -2.</summary>
        private static bool IsDefault(DwgCellBorder border) =>
            border.LineWeight == -2 && border.Colour == unchecked((int)0xC1000000) && border.Invisible == 0;

        /// <summary>A value in DXF, after the group that names it: its flags, type, the value, unit, format and text.</summary>
        private void AddValue(DwgCellValue value) => AddFieldValue(value);

        /// <summary>
        /// A TABLESTYLE of R2010 and later: a version, its description, its flags, the next number of a cell style of its
        /// own and the cell styles Table, _TITLE, _HEADER and _DATA; written as DXF writes it, in the groups of R2007: its
        /// direction and margins from Table, then the data, title and header rows, each its text, colours, format and six
        /// borders (top, inside horizontal, bottom, left, inside vertical, right).
        /// </summary>
        private void ReadTableStyle2010()
        {
            int version = _data.RawChar();
            byte[] description = T();
            int flags = _data.BitLong();
            _data.BitLong();
            H();
            DwgCellStyle table = ReadCellStyle();
            _data.BitLong();
            _data.BitLong();
            T();
            var styles = new Dictionary<int, DwgCellStyle>();
            var named = new List<object[]>();
            int count = Count(_data.BitLong());

            for (int i = 0; i < count; i++)
            {
                _data.BitLong();
                DwgCellStyle style = ReadCellStyle();
                int id = _data.BitLong();
                int kind = _data.BitLong();
                string name = Text();
                styles[id] = style;
                named.Add(new object[] { style, id, kind, name });
            }

            _readStyles = styles;

            if (named.Exists(one => (int)one[1] >= 101 || HoldsMoreThanRows((DwgCellStyle)one[0], table)))
            {
                AddCellStyleMap(named);
            }

            _object.Add(100, "AcDbTableStyle");
            _object.Add(280, version);
            _object.Add(3, description);
            _object.Add(70, (table.Merge & 0x10000) != 0 ? 1 : 0);
            _object.Add(71, flags);
            bool margins = (table.MarginFlags & 1) != 0;
            _object.Add(40, margins ? table.Margins[1] : 0.06);
            _object.Add(41, margins ? table.Margins[0] : 0.06);
            _object.Add(280, 0);
            _object.Add(281, 0);

            // The rows of R2007 in their order: data (3), title (1), header (2).
            foreach (int id in new[] { 3, 1, 2 })
            {
                styles.TryGetValue(id, out DwgCellStyle style);
                AddRowStyle(style ?? new DwgCellStyle());
            }
        }

        /// <summary>
        /// Whether a cell style holds what a row of R2007 cannot: a double line or a linetype, or margins other than those of
        /// the table's own style. AutoCAD 2021 draws them from the CELLSTYLEMAP, which such a style is then given.
        /// </summary>
        private static bool HoldsMoreThanRows(DwgCellStyle style, DwgCellStyle table)
        {
            double Margin(DwgCellStyle of, int i) => (of.MarginFlags & 1) != 0 ? of.Margins[i] : 0.06;
            return style.Borders.Exists(border => border.Type == 2 || border.Linetype != 0)
                || Math.Abs(Margin(style, 0) - Margin(table, 0)) > Tolerance.Default.EqualPoint
                || Math.Abs(Margin(style, 1) - Margin(table, 1)) > Tolerance.Default.EqualPoint;
        }

        /// <summary>A row style of R2007 from a cell style: its text, colours, format and borders.</summary>
        private void AddRowStyle(DwgCellStyle style)
        {
            DwgContentFormat format = style.Format;

            if (format.TextStyle != 0)
            {
                _object.Add(7, new DwgName(format.TextStyle, "Standard"));
            }

            _object.Add(140, format.Height);
            _object.Add(170, format.Alignment);
            AddCellColour(62, IndexOf(format.Colour), 420, format.Colour, format.ColourName);
            bool filled = ((style.Background >> 24) & 0xFF) != 0xC8;
            AddCellColour(63, filled ? IndexOf(style.Background) : 7, 421, style.Background, style.BackgroundName);
            _object.Add(283, filled ? 1 : 0);
            _object.Add(90, format.DataType);
            _object.Add(91, format.UnitType);
            _object.Add(1, TextBytes(format.FormatString));

            // The borders of R2007 (top, inside horizontal, bottom, left, inside vertical, right) by the lines of R2010, of
            // AutoCAD's GridLineType; a border not given is by block, of the default lineweight, shown.
            for (int i = 0; i < 6; i++)
            {
                DwgCellBorder border = style.Borders.Find(b => b.Edge == 1 << i);
                _object.Add(274 + i, border?.LineWeight ?? -2);
                _object.Add(284 + i, border != null && border.Invisible != 0 ? 0 : 1);
                AddCellColour(
                    64 + i,
                    border != null ? IndexOf(border.Colour) : 0,
                    422 + i,
                    border?.Colour ?? 0,
                    border?.ColourName
                );
            }
        }

        /// <summary>
        /// Adds the groups of a colour a table or a cell overrides, as AutoCAD 2021 writes them: its index, the true colour 358
        /// codes on and the name of a colour of a book 368 on.
        /// </summary>
        private void AddOwnColour(List<DwgGroup> groups, int code, int raw, string name) =>
            AddCellColour(groups, code, IndexOf(raw), code + 358, raw, name);

        /// <summary>The colour index of a CMC colour given as its one number: 256 by layer, 0 by block, else its index.</summary>
        internal static int IndexOf(int raw)
        {
            switch ((raw >> 24) & 0xFF)
            {
                case 0xC0:
                    return 256;
                case 0xC1:
                    return 0;
                case 0xC2:
                    return GeometryHelper.Dxf.DxfColor.OfRgb(raw & 0xFFFFFF, null).ColorIndex;
                default:
                    return raw & 0xFF;
            }
        }

        private DwgTableContent ReadTableContent()
        {
            var content = new DwgTableContent { Name = Text(), Description = Text() };
            int columns = Count(_data.BitLong());

            for (int i = 0; i < columns; i++)
            {
                var column = new DwgTableLine { Name = Text(), Custom = _data.BitLong() };
                ReadCustomData(column.Items);
                column.Style = ReadCellStyle();
                column.StyleId = _data.BitLong();
                column.Size = _data.BitDouble();
                content.Columns.Add(column);
            }

            int rows = Count(_data.BitLong());

            for (int i = 0; i < rows; i++)
            {
                var row = new DwgTableLine();
                int cells = Count(_data.BitLong());

                for (int j = 0; j < cells; j++)
                {
                    row.Cells.Add(ReadTableCell2010());
                }

                row.Custom = _data.BitLong();
                ReadCustomData(row.Items);
                row.Style = ReadCellStyle();
                row.StyleId = _data.BitLong();
                row.Size = _data.BitDouble();
                content.Rows.Add(row);
            }

            int fields = Count(_data.BitLong());

            for (int i = 0; i < fields; i++)
            {
                content.Fields.Add(H());
            }

            content.Style = ReadCellStyle();
            int merged = Count(_data.BitLong());

            for (int i = 0; i < merged; i++)
            {
                int top = _data.BitLong();
                int left = _data.BitLong();
                int bottom = _data.BitLong();
                int right = _data.BitLong();

                if (top < 0 || left < 0 || bottom < top || right < left)
                {
                    throw new FormatException("The table has a merged range outside its cells.");
                }

                // AutoCAD 2021 keeps a range that reaches outside the cells, and a table of its own -TABLE can hold one:
                // the range is kept as read, and merges the cells from its first where that one is in the table.
                if (bottom >= content.Rows.Count || right >= content.Columns.Count)
                {
                    content.Outside++;
                }

                var range = new[] { top, left, bottom, right };
                content.Merged.Add(range);

                if (top < content.Rows.Count && left < content.Columns.Count)
                {
                    content.Covering.Add(range);
                }
            }

            content.TableStyle = H();
            return content;
        }

        private DwgTableCell ReadTableCell2010()
        {
            var cell = new DwgTableCell
            {
                State = _data.BitLong(),
                Tooltip = Text(),
                Custom = _data.BitLong(),
            };
            ReadCustomData(cell.Items);

            // The flags of linked data are 3 where the cell is linked in AutoCAD 2021's files, not the 1 the specification gives.
            if ((_data.BitLong() & 1) != 0)
            {
                // Linked data: the data link, its rows, its columns and a number.
                cell.Linked = true;
                cell.LinkHandle = H();
                cell.LinkRows = _data.BitLong();
                cell.LinkColumns = _data.BitLong();
                cell.LinkExtra = _data.BitLong();
            }

            int contents = Count(_data.BitLong());

            for (int i = 0; i < contents; i++)
            {
                var content = new DwgCellContent { Type = _data.BitLong() };

                switch (content.Type)
                {
                    case 1:
                        content.Value = ReadValue();
                        break;
                    case 2:
                    case 4:
                        content.Handle = H();
                        break;
                }

                int attributes = Count(_data.BitLong());
                for (int j = 0; j < attributes; j++)
                {
                    content.Attributes.Add(new object[] { H(), Text(), _data.BitLong() });
                }

                if (_data.BitShort() != 0)
                {
                    content.Format = ReadContentFormat();
                }

                cell.Contents.Add(content);
            }

            cell.Style = ReadCellStyle();
            cell.StyleId = _data.BitLong();

            int measured = _data.BitLong();

            if (measured != 0)
            {
                var extent = new DwgCellExtent
                {
                    Flag = measured,
                    Extra = _data.BitLong(),
                    Width = _data.BitDouble(),
                    Height = _data.BitDouble(),
                };
                int geometry = _data.BitLong();
                extent.Handle = H();
                cell.Extent = geometry == 0 ? extent : null;

                if (geometry != 0)
                {
                    _unseen = true;
                    _data.Point3();
                    _data.Point3();

                    for (int i = 0; i < 4; i++)
                    {
                        _data.BitDouble();
                    }

                    _data.BitLong();
                }
            }

            return cell;
        }

        /// <summary>A collection of custom data: its count, then for each a name and a value.</summary>
        private void ReadCustomData(List<KeyValuePair<string, DwgCellValue>> items)
        {
            int count = Count(_data.BitLong());

            for (int i = 0; i < count; i++)
            {
                string name = Text();
                items.Add(new KeyValuePair<string, DwgCellValue>(name, ReadValue()));
            }
        }

        /// <summary>A value (20.4.99): its flags, its type, the value unless it holds nothing, its unit, format and text, as a field's is.</summary>
        private DwgCellValue ReadValue() => ReadFieldValue();

        /// <summary>A content format (20.4.101.3).</summary>
        private DwgContentFormat ReadContentFormat()
        {
            var format = new DwgContentFormat
            {
                Overrides = _data.BitLong(),
                Flags = _data.BitLong(),
                DataType = _data.BitLong(),
                UnitType = _data.BitLong(),
                FormatString = Text(),
                Rotation = _data.BitDouble(),
                Scale = _data.BitDouble(),
                Alignment = _data.BitLong(),
                Colour = ReadCellColour(out string named),
                TextStyle = H(),
                Height = _data.BitDouble(),
            };
            format.ColourName = named;
            return format;
        }

        /// <summary>A cell style (20.4.101.4): its type and, where it has data, what it overrides.</summary>
        private DwgCellStyle ReadCellStyle()
        {
            var style = new DwgCellStyle { Type = _data.BitLong(), HasData = _data.BitShort() != 0 };

            if (!style.HasData)
            {
                return style;
            }

            style.Overrides = _data.BitLong();
            style.Merge = _data.BitLong();
            style.Background = ReadCellColour(out style.BackgroundName);
            style.Layout = _data.BitLong();
            style.Format = ReadContentFormat();
            style.MarginFlags = _data.BitShort();

            if ((style.MarginFlags & 1) != 0)
            {
                for (int i = 0; i < 6; i++)
                {
                    style.Margins[i] = _data.BitDouble();
                }
            }

            int borders = Count(_data.BitLong());

            for (int i = 0; i < borders; i++)
            {
                var border = new DwgCellBorder { Edge = _data.BitLong() };

                if (border.Edge != 0)
                {
                    border.Overrides = _data.BitLong();
                    border.Type = _data.BitLong();
                    border.Colour = ReadCellColour(out border.ColourName);
                    border.LineWeight = _data.BitLong();
                    border.Linetype = H();
                    border.Invisible = _data.BitLong();
                    border.Spacing = _data.BitDouble();
                }

                style.Borders.Add(border);
            }

            return style;
        }

        /// <summary>
        /// A TABLECONTENT, which AutoCAD keeps under a table's round-trip record (ACAD_ROUNDTRIP_2008_TABLE_ENTITY) as its
        /// content: the same content an ACAD_TABLE of R2010 holds, written as AutoCAD 2021 writes it in DXF, its columns,
        /// rows and cells each in their linked, formatted and table parts. A file of R2000 or R2004 lays it out as one of
        /// R2007 but for its values, which are their type and value alone, and its colours, which are the long form of
        /// R2004 even in R2000. False where it holds what no test drawing has shown in DXF yet (a cell's cached geometry
        /// with that of its contents), which is left out.
        /// </summary>
        private bool ReadTableContentObject()
        {
            _unseen = false;
            DwgTableContent content = ReadTableContent();

            if (_unseen)
            {
                _leftContent = content;
                return false;
            }

            _object.Add(100, "AcDbLinkedData");
            _object.Add(1, TextBytes(content.Name));
            _object.Add(300, TextBytes(content.Description));
            _object.Add(100, "AcDbLinkedTableData");
            _object.Add(90, content.Columns.Count);

            foreach (DwgTableLine column in content.Columns)
            {
                _object.Add(300, "COLUMN");
                _object.Add(1, "LINKEDTABLEDATACOLUMN_BEGIN");
                _object.Add(300, TextBytes(column.Name));
                _object.Add(91, column.Custom);
                AddCustomData(column.Items);
                _object.Add(309, "LINKEDTABLEDATACOLUMN_END");
                AddFormatted("FORMATTEDTABLEDATACOLUMN", "COLUMNTABLEFORMAT", column.Style);
                _object.Add(1, "TABLECOLUMN_BEGIN");
                _object.Add(90, column.StyleId);
                _object.Add(40, column.Size);
                _object.Add(309, "TABLECOLUMN_END");
            }

            _object.Add(91, content.Rows.Count);

            foreach (DwgTableLine row in content.Rows)
            {
                _object.Add(301, "ROW");
                _object.Add(1, "LINKEDTABLEDATAROW_BEGIN");
                _object.Add(90, row.Cells.Count);

                foreach (DwgTableCell cell in row.Cells)
                {
                    AddContentCell(cell);
                }

                _object.Add(91, row.Custom);
                AddCustomData(row.Items);
                _object.Add(309, "LINKEDTABLEDATAROW_END");
                AddFormatted("FORMATTEDTABLEDATAROW", "ROWTABLEFORMAT", row.Style);
                _object.Add(1, "TABLEROW_BEGIN");
                _object.Add(90, row.StyleId);
                _object.Add(40, row.Size);
                _object.Add(309, "TABLEROW_END");
            }

            _object.Add(92, content.Fields.Count);

            foreach (ulong field in content.Fields)
            {
                _object.Add(360, field);
            }

            _object.Add(100, "AcDbFormattedTableData");
            _object.Add(300, "TABLEFORMAT");
            AddTableFormat(content.Style);
            _object.Add(90, content.Merged.Count);

            foreach (int[] range in content.Merged)
            {
                for (int i = 0; i < 4; i++)
                {
                    _object.Add(91 + i, range[i]);
                }
            }

            _object.Add(100, "AcDbTableContent");
            _object.Add(340, content.TableStyle);
            return true;
        }

        /// <summary>A cell of a TABLECONTENT in DXF: its linked part with its contents, its format and its style.</summary>
        private void AddContentCell(DwgTableCell cell)
        {
            _object.Add(300, "CELL");
            _object.Add(1, "LINKEDTABLEDATACELL_BEGIN");
            _object.Add(90, cell.State);
            _object.Add(300, TextBytes(cell.Tooltip));
            _object.Add(91, cell.Custom);
            AddCustomData(cell.Items);
            _object.Add(92, cell.Linked ? 1 : 0);

            if (cell.Linked)
            {
                _object.Add(340, cell.LinkHandle);
                _object.Add(93, cell.LinkRows);
                _object.Add(94, cell.LinkColumns);
                _object.Add(96, cell.LinkExtra);
            }

            _object.Add(95, cell.Contents.Count);

            foreach (DwgCellContent content in cell.Contents)
            {
                _object.Add(302, "CONTENT");
                _object.Add(1, "CELLCONTENT_BEGIN");
                _object.Add(90, content.Type);

                if (content.Type == 1)
                {
                    _object.Add(300, "VALUE");
                    AddValue(content.Value);
                }
                else
                {
                    _object.Add(340, content.Handle);
                }

                // The attributes of a block: each its definition, its words and its place, as AutoCAD 2021 writes them in DXF.
                _object.Add(91, content.Attributes.Count);

                foreach (object[] attribute in content.Attributes)
                {
                    _object.Add(330, (ulong)attribute[0]);
                    _object.Add(301, attribute[1]);
                    _object.Add(92, Convert.ToInt32(attribute[2], CultureInfo.InvariantCulture));
                }

                _object.Add(309, "CELLCONTENT_END");
                _object.Add(1, "FORMATTEDCELLCONTENT_BEGIN");
                _object.Add(170, content.Format != null ? 1 : 0);

                if (content.Format != null)
                {
                    _object.Add(300, "CONTENTFORMAT");
                    AddContentFormat(content.Format);
                }

                _object.Add(309, "FORMATTEDCELLCONTENT_END");
            }

            _object.Add(309, "LINKEDTABLEDATACELL_END");
            AddFormatted("FORMATTEDTABLEDATACELL", "CELLTABLEFORMAT", cell.Style);
            _object.Add(1, "TABLECELL_BEGIN");
            _object.Add(90, cell.StyleId);
            _object.Add(91, cell.Extent?.Flag ?? 0);

            if (cell.Extent != null)
            {
                _object.Add(91, cell.Extent.Extra);
                _object.Add(40, cell.Extent.Width);
                _object.Add(41, cell.Extent.Height);
                _object.Add(330, cell.Extent.Handle);
                _object.Add(92, 0);
            }

            _object.Add(309, "TABLECELL_END");
        }

        /// <summary>The custom data in DXF: its count, then each item its name and its value.</summary>
        private void AddCustomData(List<KeyValuePair<string, DwgCellValue>> items)
        {
            _object.Add(301, "CUSTOMDATA");
            _object.Add(1, "DATAMAP_BEGIN");
            _object.Add(90, items.Count);

            foreach (KeyValuePair<string, DwgCellValue> item in items)
            {
                _object.Add(300, TextBytes(item.Key));
                _object.Add(301, "DATAMAP_VALUE");
                AddValue(item.Value);
            }

            _object.Add(309, "DATAMAP_END");
        }

        /// <summary>The formatted part of a column, row or cell: its cell style of overrides between its two marks.</summary>
        private void AddFormatted(string part, string name, DwgCellStyle style)
        {
            _object.Add(1, part + "_BEGIN");
            _object.Add(300, name);
            AddTableFormat(style);
            _object.Add(309, part + "_END");
        }

        /// <summary>
        /// A cell style in DXF (TABLEFORMAT): its type and, where it has data, its overrides, merging, background (257 for
        /// none), layout, content format, margins and borders, each border a GRIDFORMAT.
        /// </summary>
        private void AddTableFormat(DwgCellStyle style)
        {
            _object.Add(1, "TABLEFORMAT_BEGIN");
            _object.Add(90, style.Type);
            _object.Add(170, style.HasData ? 1 : 0);

            if (style.HasData)
            {
                _object.Add(91, style.Overrides);
                _object.Add(92, style.Merge);
                int background = ((style.Background >> 24) & 0xFF) == 0xC8 ? 257 : IndexOf(style.Background);
                AddCellColour(62, background, 420, style.Background, style.BackgroundName);
                _object.Add(93, style.Layout);
                _object.Add(300, "CONTENTFORMAT");
                AddContentFormat(style.Format);
                _object.Add(171, style.MarginFlags);

                if ((style.MarginFlags & 1) != 0)
                {
                    _object.Add(301, "MARGIN");
                    _object.Add(1, "CELLMARGIN_BEGIN");

                    foreach (double margin in style.Margins)
                    {
                        _object.Add(40, margin);
                    }

                    _object.Add(309, "CELLMARGIN_END");
                }

                _object.Add(94, style.Borders.Count);

                foreach (DwgCellBorder border in style.Borders)
                {
                    _object.Add(95, border.Edge);

                    if (border.Edge == 0)
                    {
                        continue;
                    }

                    _object.Add(302, "GRIDFORMAT");
                    _object.Add(1, "GRIDFORMAT_BEGIN");
                    _object.Add(90, border.Overrides);
                    _object.Add(91, border.Type);
                    AddCellColour(62, IndexOf(border.Colour), 420, border.Colour, border.ColourName);
                    _object.Add(92, border.LineWeight);
                    _object.Add(340, border.Linetype);
                    _object.Add(93, border.Invisible);
                    _object.Add(40, border.Spacing);
                    _object.Add(309, "GRIDFORMAT_END");
                }
            }

            _object.Add(309, "TABLEFORMAT_END");
        }

        /// <summary>A content format in DXF (CONTENTFORMAT) between its two marks.</summary>
        private void AddContentFormat(DwgContentFormat format)
        {
            _object.Add(1, "CONTENTFORMAT_BEGIN");
            _object.Add(90, format.Overrides);
            _object.Add(91, format.Flags);
            _object.Add(92, format.DataType);
            _object.Add(93, format.UnitType);
            _object.Add(300, TextBytes(format.FormatString));
            _object.Add(40, format.Rotation);
            _object.Add(140, format.Scale);
            _object.Add(94, format.Alignment);
            AddCellColour(62, IndexOf(format.Colour), 420, format.Colour, format.ColourName);
            _object.Add(340, format.TextStyle);
            _object.Add(144, format.Height);
            _object.Add(309, "CONTENTFORMAT_END");
        }

        /// <summary>
        /// A DATATABLE (ACDBDATATABLE in a DXF of R2000), which AutoCAD 2000 and 2004 keep under a table's round-trip record
        /// where later versions keep a TABLECONTENT: its version, columns and rows, its name, then each column its kind, its
        /// name and one value per row, as the DXF of AutoCAD gives it (groups 70, 90, 91, 1, then 92, 2 and 93, 40 or 360 by
        /// the kind). Read are the kinds a drawing of AutoCAD 2021 has shown: 1 a whole number, 2 a real and 6 a handle of
        /// an XRECORD the table owns; a column of another kind leaves the object out.
        /// </summary>
        private bool ReadDataTable()
        {
            int version = _data.BitShort();
            int columns = Count(_data.BitLong());
            int rows = Count(_data.BitLong());
            byte[] name = T();
            var groups = new List<DwgGroup>
            {
                new DwgGroup(100, _object.Name == "ACDBDATATABLE" ? "ACDBDATATABLE" : "AcDbDataTable"),
                new DwgGroup(70, version),
                new DwgGroup(90, columns),
                new DwgGroup(91, rows),
                new DwgGroup(1, name),
            };

            for (int c = 0; c < columns; c++)
            {
                int kind = _data.BitLong();
                groups.Add(new DwgGroup(92, kind));
                groups.Add(new DwgGroup(2, T()));

                for (int r = 0; r < rows; r++)
                {
                    switch (kind)
                    {
                        case 1:
                            groups.Add(new DwgGroup(93, _data.BitLong()));
                            break;
                        case 2:
                            groups.Add(new DwgGroup(40, _data.BitDouble()));
                            break;
                        case 6:
                            groups.Add(new DwgGroup(360, H()));
                            break;
                        default:
                            return false;
                    }
                }
            }

            _object.Body.AddRange(groups);
            return true;
        }

        /// <summary>
        /// A TABLEGEOMETRY, which AutoCAD keeps beside a table's round-trip TABLECONTENT: its rows, columns and cells, each
        /// its flags, size, a handle and the places of its contents, as AutoCAD 2021 writes it in DXF.
        /// </summary>
        private void ReadTableGeometry()
        {
            _object.Add(100, "AcDbTableGeometry");
            _object.Add(90, _data.BitLong());
            _object.Add(91, _data.BitLong());
            int cells = Count(_data.BitLong());
            _object.Add(92, cells);

            for (int i = 0; i < cells; i++)
            {
                _object.Add(93, _data.BitLong());
                _object.Add(40, _data.BitDouble());
                _object.Add(41, _data.BitDouble());
                _object.Add(330, H());
                int contents = Count(_data.BitLong());
                _object.Add(94, contents);

                for (int j = 0; j < contents; j++)
                {
                    _object.AddPoint(10, _data.Point3());
                    _object.AddPoint(11, _data.Point3());

                    for (int code = 43; code <= 46; code++)
                    {
                        _object.Add(code, _data.BitDouble());
                    }

                    _object.Add(95, _data.BitLong());
                }
            }
        }
    }
}
