using System;
using System.Collections.Generic;
using System.Globalization;

namespace GeometryHelper.Dxf
{
    // The lines of a table's grid, as AutoCAD's Table reads and sets them: the edges of a cell, each the cell's own
    // override with its flag, and the lines of the rows of a kind, the table's own with its flags 94 to 96.
    public sealed partial class DxfTable
    {
        // The groups of a cell's edges, top, right, bottom and left: their colours, lineweights and showing.
        private static readonly int[][] EdgeCodes =
        {
            new[] { 69, 65, 66, 68 },
            new[] { 279, 275, 276, 278 },
            new[] { 289, 285, 286, 288 },
        };

        // The lines of a cell's edges, top, right, bottom and left, alone and inside a block of cells.
        private static readonly DxfGridLineType[] EdgeOuter =
        {
            DxfGridLineType.HorizontalTop,
            DxfGridLineType.VerticalRight,
            DxfGridLineType.HorizontalBottom,
            DxfGridLineType.VerticalLeft,
        };

        // The groups of the table's lines of the rows of a kind, after its last cell, in the order of AutoCAD's GridLineType
        // (top, inside and bottom across, left, inside and right down): colours with the flags of 94, lineweights of 95,
        // showing of 96.
        private static readonly int[][] LineCodes =
        {
            new[] { 64, 65, 66, 63, 68, 69 },
            new[] { 274, 275, 276, 277, 278, 279 },
            new[] { 284, 285, 286, 287, 288, 289 },
        };

        // The table's row colours (64), fills (283, 63), alignments (170), text styles (7) and heights (140) by row kind, after
        // its last cell before the lines, each with its flag in 93 from the bit given on, as the DXF reference lists them.
        private static readonly Dictionary<int, int> RowLooks = new Dictionary<int, int>
        {
            [64] = 5,
            [283] = 8,
            [63] = 11,
            [170] = 14,
            [7] = 17,
            [140] = 20,
        };

        /// <summary>
        /// The kinds of row (0 the title, 1 the header, 2 the data, as the flags of 93 to 96 number them) in the order the groups
        /// of one code stand in for them in the table's own part of a file: the data's, the title's, the header's. AutoCAD 2021
        /// wrote a table whose title, header and data have inside lines of colours 2, 12 and 22 as <c>65 22</c>, <c>65 2</c>,
        /// <c>65 12</c>, heights, fills and the rest so too, and read them so.
        /// </summary>
        internal static readonly int[] KindsInFile = { 2, 0, 1 };

        #region The edges of a cell

        /// <summary>
        /// Gets the colour of a line of a cell, as AutoCAD's <c>GetGridColor(row, column, gridLineType)</c>: the own of the edge
        /// that holds the line, its top (69), right (65), bottom (66) or left (68), a true colour where the cell gives one; null where it has none, its
        /// table's then. AutoCAD 2021 reads a line between two cells as the top or left edge of the one below or right of it
        /// where that cell holds the edge, its edge flag (172: 1 top, 2 right, 4 bottom, 8 left) set and one of the edge's
        /// overrides at least given with its flag, else as the bottom or right edge of the other where it holds it: the top
        /// of (2, 1) green reads as the bottom of (1, 1), whatever (1, 1) gives; the top of (2, 1) of a colour alone and the
        /// bottom of (1, 1) of a lineweight alone read no lineweight (D28c B1 to B15). A cell's own override without its edge
        /// flag, or its flag, holds no line.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="column">The column, from nought.</param>
        /// <param name="gridLineType">The line: one of <see cref="DxfGridLineType.HorizontalTop"/>, <see cref="DxfGridLineType.HorizontalBottom"/>, <see cref="DxfGridLineType.VerticalLeft"/> and <see cref="DxfGridLineType.VerticalRight"/>.</param>
        /// <returns>The colour, or null.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's, or the line is not one of a cell's four.</exception>
        public DxfColor GetGridColor(int row, int column, DxfGridLineType gridLineType) =>
            LineColour(row, column, EdgeOf(gridLineType, nameof(gridLineType)));

        /// <summary>
        /// Gets the lineweight of a line of a cell, as AutoCAD's <c>GetGridLineWeight(row, column, gridLineType)</c>: the cell's
        /// own of the edge that holds the line, its top (279), right (275), bottom (276) or left (278), as
        /// <see cref="GetGridColor(int, int, DxfGridLineType)"/> reads it; null where it has none.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="column">The column, from nought.</param>
        /// <param name="gridLineType">The line: one of a cell's four.</param>
        /// <returns>The lineweight, or null.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's, or the line is not one of a cell's four.</exception>
        public DxfLineWeight? GetGridLineWeight(int row, int column, DxfGridLineType gridLineType) =>
            Weight(EdgeOverride(row, column, EdgeOf(gridLineType, nameof(gridLineType)), 1));

        /// <summary>
        /// Gets whether a line of a cell is drawn, as AutoCAD's <c>GetGridVisibility(row, column, gridLineType)</c>: the cell's
        /// own of the edge that holds the line, its top (289), right (285), bottom (286) or left (288), as
        /// <see cref="GetGridColor(int, int, DxfGridLineType)"/> reads it, 0 not drawn and any other drawn (AutoCAD 2021 read 0
        /// hidden, 1 and 2 drawn, D28c B5 to B7); null where it has none.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="column">The column, from nought.</param>
        /// <param name="gridLineType">The line: one of a cell's four.</param>
        /// <returns>Whether it is drawn, or null.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's, or the line is not one of a cell's four.</exception>
        public bool? GetGridVisibility(int row, int column, DxfGridLineType gridLineType) =>
            Shown(EdgeOverride(row, column, EdgeOf(gridLineType, nameof(gridLineType)), 2));

        /// <summary>
        /// Gets what a line of a cell holds of its own, as AutoCAD's <c>GetGridProperty(row, column, gridLineType)</c>: its
        /// colour, lineweight and showing where the edge that holds the line (<see cref="GetGridColor(int, int, DxfGridLineType)"/>)
        /// has them, each named in the mask; the mask
        /// <see cref="DxfGridProperties.Invalid"/> for a line of none, which takes all from its table.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="column">The column, from nought.</param>
        /// <param name="gridLineType">The line: one of a cell's four.</param>
        /// <returns>The properties.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's, or the line is not one of a cell's four.</exception>
        public DxfGridPropertyParameter GetGridProperty(int row, int column, DxfGridLineType gridLineType)
        {
            int edge = EdgeOf(gridLineType, nameof(gridLineType));
            var found = new DxfGridPropertyParameter();
            DxfColor color = LineColour(row, column, edge);
            DxfLineWeight? weight = Weight(EdgeOverride(row, column, edge, 1));
            bool? shown = Shown(EdgeOverride(row, column, edge, 2));

            if (color != null)
            {
                found.PropertyMask |= DxfGridProperties.Color;
                found.Color = color;
            }

            if (weight.HasValue)
            {
                found.PropertyMask |= DxfGridProperties.LineWeight;
                found.LineWeight = weight.Value;
            }

            if (shown.HasValue)
            {
                found.PropertyMask |= DxfGridProperties.Visibility;
                found.Visible = shown.Value;
            }

            return found;
        }

        /// <summary>Gets the colour of an edge of a cell, as AutoCAD's <c>GridColor(row, col, edge)</c>: as <see cref="GetGridColor(int, int, DxfGridLineType)"/>.</summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="col">The column, from nought.</param>
        /// <param name="edge">The edge, one of the four.</param>
        /// <returns>The colour, or null where the cell has none of its own.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's, or the edge is not one of the four.</exception>
        public DxfColor GridColor(int row, int col, DxfCellEdgeMasks edge) =>
            LineColour(row, col, EdgeOf(edge, nameof(edge)));

        /// <summary>Gets the lineweight of an edge of a cell, as AutoCAD's <c>GridLineWeight(row, col, edge)</c>: as <see cref="GetGridLineWeight(int, int, DxfGridLineType)"/>.</summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="col">The column, from nought.</param>
        /// <param name="edge">The edge, one of the four.</param>
        /// <returns>The lineweight, or null where the cell has none of its own.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's, or the edge is not one of the four.</exception>
        public DxfLineWeight? GridLineWeight(int row, int col, DxfCellEdgeMasks edge) =>
            Weight(EdgeOverride(row, col, EdgeOf(edge, nameof(edge)), 1));

        /// <summary>Gets whether an edge of a cell is drawn, as AutoCAD's <c>GridVisibility(row, col, edge)</c>: as <see cref="GetGridVisibility(int, int, DxfGridLineType)"/>.</summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="col">The column, from nought.</param>
        /// <param name="edge">The edge, one of the four.</param>
        /// <returns>Whether it is drawn, or null where the cell has none of its own.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's, or the edge is not one of the four.</exception>
        public bool? GridVisibility(int row, int col, DxfCellEdgeMasks edge) =>
            Shown(EdgeOverride(row, col, EdgeOf(edge, nameof(edge)), 2));

        /// <summary>
        /// Sets the colour of lines of a cell, as AutoCAD's <c>SetGridColor(row, column, gridLineType, color)</c>: the cell's own
        /// of each edge the lines name (top 69, right 65, bottom 66, left 68), of the index, its flag (0x40 to 0x200) set in its
        /// 177 (91 from R2007 on), and the edge in the cell's edge flags (172: 1 top, 2 right, 4 bottom, 8 left), without which
        /// AutoCAD 2021 reads no line of a cell, wherever its group stands: the bottom of (1, 1) set red, 172 4 and 66 1;
        /// <see cref="DxfGridLineType.OuterGridLines"/> gives all four, the lines inside, a block's, none of a cell alone. AutoCAD
        /// writes a line between two cells as the top or the left of the cell below or right of it, and reads it from that cell
        /// where it holds the line (<see cref="GetGridColor(int, int, DxfGridLineType)"/>): the bottom or right of a cell set is
        /// set on that cell too where it holds the line, so that the bottom of (1, 1) set red reads red beside a top of (2, 1)
        /// green; and a top or left the cell does not hold takes first the properties of the line the cell above or left of it
        /// holds, so that it keeps those not set. Set on the top left cell of a block of merged cells, a line is given to the cells
        /// along the block as AutoCAD reads a block from a file: the top (and the left) along its first row (column), the bottom
        /// along a block of one row and the right along one of one column, a line another cell holds of its own kept: the top of
        /// (1, 1) merged with (1, 2) set 50 reads 50 at (1, 2) too. The block AutoCAD drew the table with is not drawn anew.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="column">The column, from nought.</param>
        /// <param name="gridLineType">The lines, one or more of the cell's four.</param>
        /// <param name="color">The colour: of the index, BYLAYER, BYBLOCK or a true colour, which may be one of a book.</param>
        /// <exception cref="ArgumentNullException">Thrown when the colour is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's, or the lines hold a flag none of <see cref="DxfGridLineType"/> has.</exception>
        /// <exception cref="ArgumentException">Thrown when the lines name none of the cell's four, or the colour is none.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the table is erased, or a true colour is set in a drawing older than R2004 (AC1018).</exception>
        public void SetGridColor(int row, int column, DxfGridLineType gridLineType, DxfColor color) =>
            SetLines(
                OneCell(row, column),
                gridLineType,
                new[] { LineText(color, nameof(color), out var with), null, null },
                nameof(gridLineType),
                nameof(row),
                with
            );

        /// <summary>
        /// Sets the lineweight of lines of a cell, as AutoCAD's <c>SetGridLineWeight(row, column, gridLineType, lineWeight)</c>:
        /// the cell's own of each edge the lines name (top 279, right 275, bottom 276, left 278), its flag (0x400 to 0x2000)
        /// set, as <see cref="SetGridColor(int, int, DxfGridLineType, DxfColor)"/> sets a colour.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="column">The column, from nought.</param>
        /// <param name="gridLineType">The lines, one or more of the cell's four.</param>
        /// <param name="lineWeight">The lineweight: one of AutoCAD's widths, BYLAYER, BYBLOCK or the default.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's, the lines hold a flag none of <see cref="DxfGridLineType"/> has, or the lineweight is none DXF writes.</exception>
        /// <exception cref="ArgumentException">Thrown when the lines name none of the cell's four.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the table is erased.</exception>
        public void SetGridLineWeight(int row, int column, DxfGridLineType gridLineType, DxfLineWeight lineWeight) =>
            SetLines(
                OneCell(row, column),
                gridLineType,
                new[] { null, WeightText(lineWeight, nameof(lineWeight)), null },
                nameof(gridLineType),
                nameof(row)
            );

        /// <summary>
        /// Sets whether lines of a cell are drawn, as AutoCAD's <c>SetGridVisibility(row, column, gridLineType, visibility)</c>:
        /// the cell's own of each edge the lines name (top 289, right 285, bottom 286, left 288), 1 drawn and 0 not, its flag
        /// (0x4000 to 0x20000) set and the edge in the cell's edge flags (172), as <see cref="SetGridColor(int, int, DxfGridLineType, DxfColor)"/>.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="column">The column, from nought.</param>
        /// <param name="gridLineType">The lines, one or more of the cell's four.</param>
        /// <param name="visible">Whether they are drawn.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's, or the lines hold a flag none of <see cref="DxfGridLineType"/> has.</exception>
        /// <exception cref="ArgumentException">Thrown when the lines name none of the cell's four.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the table is erased.</exception>
        public void SetGridVisibility(int row, int column, DxfGridLineType gridLineType, bool visible) =>
            SetLines(
                OneCell(row, column),
                gridLineType,
                new[] { null, null, visible ? "1" : "0" },
                nameof(gridLineType),
                nameof(row)
            );

        /// <summary>
        /// Sets properties of lines of a cell, as AutoCAD's <c>SetGridProperty(row, column, gridLineType, gridProperty)</c>: those
        /// the mask names, each as its own setter writes it; a mask of the line style, the linetype or the spacing of a double
        /// line, for which a file of these versions has no groups, is refused.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="column">The column, from nought.</param>
        /// <param name="gridLineType">The lines, one or more of the cell's four.</param>
        /// <param name="gridProperty">The properties, those of its mask written.</param>
        /// <exception cref="ArgumentNullException">Thrown when the properties are null, or a colour named is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's, the lines or the mask hold a flag none of their kind has, or a lineweight is none DXF writes.</exception>
        /// <exception cref="ArgumentException">Thrown when the lines name none of the cell's four, the mask names a property of no group, or a colour is none.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the table is erased, or a true colour is set in a drawing older than R2004 (AC1018).</exception>
        public void SetGridProperty(
            int row,
            int column,
            DxfGridLineType gridLineType,
            DxfGridPropertyParameter gridProperty
        )
        {
            DxfCellRange cell = OneCell(row, column);
            string[] texts = PropertyTexts(gridProperty, nameof(gridProperty), out var with);
            SetLines(cell, gridLineType, texts, nameof(gridLineType), nameof(row), with);
        }

        /// <summary>
        /// Sets properties of the lines of a block of cells, as AutoCAD's <c>SetGridProperty(rangeIn, gridLineTypes,
        /// gridProp)</c>: the lines round the block on the outer edges of its outer cells, and the lines inside on the edges of
        /// the cells either side of each, so that the range (1, 0) to (2, 1) given <see cref="DxfGridLineType.HorizontalInside"/>
        /// sets the bottom edges of (1, 0) and (1, 1) and the top edges of (2, 0) and (2, 1). The cells are written in one
        /// writing of the record, so that the lines of a table of 16 000 rows are set in time linear in its groups.
        /// </summary>
        /// <param name="rangeIn">The block of cells, within the table.</param>
        /// <param name="gridLineTypes">The lines, one or more of the six.</param>
        /// <param name="gridProp">The properties, those of its mask written.</param>
        /// <exception cref="ArgumentNullException">Thrown when the range or the properties are null, or a colour named is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the range reaches past the table, the lines or the mask hold a flag none of their kind has, or a lineweight is none DXF writes.</exception>
        /// <exception cref="ArgumentException">Thrown when the lines name none of the block's, the mask names a property of no group, or a colour is none.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the table is erased, or a true colour is set in a drawing older than R2004 (AC1018).</exception>
        public void SetGridProperty(
            DxfCellRange rangeIn,
            DxfGridLineType gridLineTypes,
            DxfGridPropertyParameter gridProp
        )
        {
            if (rangeIn == null)
            {
                throw new ArgumentNullException(nameof(rangeIn));
            }

            string[] texts = PropertyTexts(gridProp, nameof(gridProp), out var with);
            SetLines(rangeIn, gridLineTypes, texts, nameof(gridLineTypes), nameof(rangeIn), with);
        }

        #endregion

        #region The lines of the rows of a kind

        /// <summary>
        /// Gets the colour of a line of the rows of a kind, as AutoCAD's <c>GridColor(gridlineType, type)</c>: the table's own,
        /// after its last cell, or in its head after its flags and before its heights where AutoCAD 2021 writes the table's own
        /// overrides, of the index (64, 65, 66, 63, 68, 69 for the lines across top, inside and bottom and down left,
        /// inside and right), its flag in 94; null where it has none, its table style's then. The groups of one code are read
        /// as AutoCAD 2021 writes and reads them, the data's, the title's, then the header's, and after the table's colours of its
        /// rows (64 and 63 with their flags in 93).
        /// </summary>
        /// <param name="gridlineType">The line: one of the six.</param>
        /// <param name="type">The rows: one of <see cref="DxfRowType.TitleRow"/>, <see cref="DxfRowType.HeaderRow"/> and <see cref="DxfRowType.DataRow"/>.</param>
        /// <returns>The colour, or null.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the line is not one of the six, or the rows not of one kind.</exception>
        public DxfColor GridColor(DxfGridLineType gridlineType, DxfRowType type) =>
            TableLineColour(LineOf(gridlineType, nameof(gridlineType)), RowOf(type, nameof(type)));

        /// <summary>
        /// Gets the lineweight of a line of the rows of a kind, as AutoCAD's <c>GridLineWeight(gridlineType, type)</c>: the
        /// table's own (274 to 279 in the order of the lines), its flag in 95, as <see cref="GridColor(DxfGridLineType, DxfRowType)"/>
        /// reads a colour; null where it has none.
        /// </summary>
        /// <param name="gridlineType">The line: one of the six.</param>
        /// <param name="type">The rows: one kind.</param>
        /// <returns>The lineweight, or null.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the line is not one of the six, or the rows not of one kind.</exception>
        public DxfLineWeight? GridLineWeight(DxfGridLineType gridlineType, DxfRowType type) =>
            Weight(TableLine(1, LineOf(gridlineType, nameof(gridlineType)), RowOf(type, nameof(type))));

        /// <summary>
        /// Gets whether a line of the rows of a kind is drawn, as AutoCAD's <c>GridVisibility(gridlineType, type)</c>: the
        /// table's own (284 to 289, 1 drawn and 0 not), its flag in 96; null where it has none.
        /// </summary>
        /// <param name="gridlineType">The line: one of the six.</param>
        /// <param name="type">The rows: one kind.</param>
        /// <returns>Whether it is drawn, or null.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the line is not one of the six, or the rows not of one kind.</exception>
        public bool? GridVisibility(DxfGridLineType gridlineType, DxfRowType type) =>
            Shown(TableLine(2, LineOf(gridlineType, nameof(gridlineType)), RowOf(type, nameof(type))));

        /// <summary>
        /// Sets the colour of lines of the rows of kinds, as AutoCAD's <c>SetGridColor(color, borders, rows)</c>: the table's
        /// own of each line and kind, of the index, written in place or put in its head after its flags in the order AutoCAD
        /// writes them, its flag set in 94, as AutoCAD 2021 wrote and read them in a drawing of R2018 and of R2000 alike, where
        /// it read those the library put in after the last cell as none (D28e v27); after the last cell only where the table
        /// holds its own there already: the title's lines across the top and inside, <c>SetGridColor(color, HorizontalTop |
        /// HorizontalInside, TitleRow)</c>, set the flags 1 and 2. A table read from a DWG, or from a DXF of AutoCAD's, gives each
        /// cell the lines of its rows as its own, a colour and a lineweight both: such an edge of a cell of the rows that has what
        /// the line had is given the new one, as AutoCAD 2021 does, and one that has another is the cell's own and stays. So does
        /// an edge a setter of one cell gave one of the two alone, the value of its rows though it has: AutoCAD 2021 kept the
        /// blue bottom of a cell set on blue rows when the rows were set yellow. The block AutoCAD drew the table with is not
        /// drawn anew.
        /// </summary>
        /// <param name="color">The colour: of the index, BYLAYER, BYBLOCK or a true colour, which may be one of a book.</param>
        /// <param name="borders">The lines, one or more of the six.</param>
        /// <param name="rows">The rows, one or more of the title, the header and the data.</param>
        /// <exception cref="ArgumentNullException">Thrown when the colour is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the lines or the rows are none, or hold a flag none of their kind has.</exception>
        /// <exception cref="ArgumentException">Thrown when the colour is none.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the table is erased, or a true colour is set in a drawing older than R2004 (AC1018).</exception>
        public void SetGridColor(DxfColor color, DxfGridLineType borders, DxfRowType rows)
        {
            string text = LineText(color, nameof(color), out var with);
            SetTableLines(0, text, borders, rows, with);
        }

        /// <summary>
        /// Sets the lineweight of lines of the rows of kinds, as AutoCAD's <c>SetGridLineWeight(lineWeight, borders, rows)</c>:
        /// the table's own (274 to 279), its flag set in 95, as <see cref="SetGridColor(DxfColor, DxfGridLineType, DxfRowType)"/>
        /// sets a colour.
        /// </summary>
        /// <param name="lineWeight">The lineweight: one of AutoCAD's widths, BYLAYER, BYBLOCK or the default.</param>
        /// <param name="borders">The lines, one or more of the six.</param>
        /// <param name="rows">The rows, one or more of the three kinds.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the lines or the rows are none or hold a flag none of their kind has, or the lineweight is none DXF writes.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the table is erased.</exception>
        public void SetGridLineWeight(DxfLineWeight lineWeight, DxfGridLineType borders, DxfRowType rows) =>
            SetTableLines(1, WeightText(lineWeight, nameof(lineWeight)), borders, rows);

        /// <summary>
        /// Sets whether lines of the rows of kinds are drawn, as AutoCAD's <c>SetGridVisibility(visible, borders, rows)</c>: the
        /// table's own (284 to 289, 1 drawn and 0 not), its flag set in 96.
        /// </summary>
        /// <param name="visible">Whether they are drawn.</param>
        /// <param name="borders">The lines, one or more of the six.</param>
        /// <param name="rows">The rows, one or more of the three kinds.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the lines or the rows are none, or hold a flag none of their kind has.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the table is erased.</exception>
        public void SetGridVisibility(bool visible, DxfGridLineType borders, DxfRowType rows) =>
            SetTableLines(2, visible ? "1" : "0", borders, rows);

        #endregion

        #region Reading and writing the lines

        private DxfCellRange OneCell(int row, int column)
        {
            // A record written whole is not read for it: the cells written and not yet put in the record stay apart from it.
            CellBytes cells = AloneCells(out _);

            if (cells != null)
            {
                CheckCell(row, column, cells.Rows, cells.Columns, cells.From.Length - 1);
            }
            else
            {
                Read().CellOf(row, column);
            }

            return new DxfCellRange(row, column, row, column);
        }

        /// <summary>
        /// A property of a line of a cell, its colour (0), lineweight (1) or showing (2), as AutoCAD 2021 reads it: the line
        /// between two cells is the top or left edge of the one below or right of it where that cell holds the edge (its edge
        /// flag in 172 and one of the edge's overrides at least), else the bottom or right edge of the other where it holds
        /// it, each property of the edge that holds the line, null for one it does not give.
        /// </summary>
        private string EdgeOverride(int row, int column, int edge, int kind) =>
            EdgeOverride(Read(), row, column, edge, kind);

        /// <summary>A property of a line of a cell as <see cref="EdgeOverride(int, int, int, int)"/> reads it, from the layout given.</summary>
        private static string EdgeOverride(Layout layout, int row, int column, int edge, int kind)
        {
            (CellView cell, int side) = EdgeHolder(layout, row, column, edge);
            return cell?.EdgeText(side, kind);
        }

        // The cell that holds a line of a cell, and which of its edges the line is; null where neither cell beside it does.
        private static (CellView Cell, int Edge) EdgeHolder(Layout layout, int row, int column, int edge)
        {
            CellView own = layout.CellOf(row, column);
            CellView beside = Beside(layout, row, column, edge);

            // The cell below or right of the line first: the cell itself for its top and left, the one beside it for its
            // bottom and right.
            CellView first = edge == 0 || edge == 3 ? own : beside;
            CellView then = edge == 0 || edge == 3 ? beside : own;
            int firstEdge = first == own ? edge : (edge + 2) % 4;
            int thenEdge = then == own ? edge : (edge + 2) % 4;

            if (first != null && first.HoldsEdge(firstEdge))
            {
                return (first, firstEdge);
            }

            return then != null && then.HoldsEdge(thenEdge) ? (then, thenEdge) : (null, 0);
        }

        /// <summary>The true colour and the name of the colour <see cref="EdgeOverride(Layout, int, int, int, int)"/> reads; null for none.</summary>
        private static List<KeyValuePair<int, string>> EdgeColour(Layout layout, int row, int column, int edge)
        {
            (CellView cell, int side) = EdgeHolder(layout, row, column, edge);
            return cell?.WithColour(EdgeCodes[0][side]);
        }

        /// <summary>The cell across an edge of a cell, top (0), right, bottom or left, from the cells given; null at the table's rim.</summary>
        private static CellView Beside(ICells cells, int row, int column, int edge)
        {
            int r =
                row
                + (
                    edge == 0 ? -1
                    : edge == 2 ? 1
                    : 0
                );
            int c =
                column
                + (
                    edge == 3 ? -1
                    : edge == 1 ? 1
                    : 0
                );
            return r >= 0 && r < cells.Rows && c >= 0 && c < cells.Columns && (long)r * cells.Columns + c < cells.Count
                ? cells.CellAt(r, c)
                : null;
        }

        /// <summary>The edge of a cell a line is, top, right, bottom or left: one of the cell's four alone.</summary>
        private static int EdgeOf(DxfGridLineType line, string parameter)
        {
            int edge = Array.IndexOf(EdgeOuter, line);

            if (edge < 0)
            {
                throw new ArgumentOutOfRangeException(
                    parameter,
                    line,
                    "A line of a cell is one of its four, HorizontalTop, VerticalRight, HorizontalBottom or VerticalLeft; the lines inside are a block's."
                );
            }

            return edge;
        }

        private static int EdgeOf(DxfCellEdgeMasks edge, string parameter)
        {
            switch (edge)
            {
                case DxfCellEdgeMasks.TopMask:
                    return 0;
                case DxfCellEdgeMasks.RightMask:
                    return 1;
                case DxfCellEdgeMasks.BottomMask:
                    return 2;
                case DxfCellEdgeMasks.LeftMask:
                    return 3;
                default:
                    throw new ArgumentOutOfRangeException(
                        parameter,
                        edge,
                        "An edge of a cell is one of TopMask, RightMask, BottomMask and LeftMask."
                    );
            }
        }

        /// <summary>The place of a line among the six, as AutoCAD's GridLineType orders them: one line alone.</summary>
        private static int LineOf(DxfGridLineType line, string parameter)
        {
            for (int k = 0; k < 6; k++)
            {
                if ((int)line == 1 << k)
                {
                    return k;
                }
            }

            throw new ArgumentOutOfRangeException(
                parameter,
                line,
                "A line of the rows of a kind is one of the six of DxfGridLineType alone."
            );
        }

        /// <summary>The place of a kind of rows among the flags of the table: the title's 0, the header's 1, the data's 2.</summary>
        private static int RowOf(DxfRowType type, string parameter)
        {
            switch (type)
            {
                case DxfRowType.TitleRow:
                    return 0;
                case DxfRowType.HeaderRow:
                    return 1;
                case DxfRowType.DataRow:
                    return 2;
                default:
                    throw new ArgumentOutOfRangeException(
                        parameter,
                        type,
                        "The rows are of one kind: TitleRow, HeaderRow or DataRow."
                    );
            }
        }

        private static DxfLineWeight? Weight(string text) =>
            int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int weight)
                ? (DxfLineWeight)weight
                : (DxfLineWeight?)null;

        private static bool? Shown(string text) =>
            int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int shown)
                ? shown != 0
                : (bool?)null;

        /// <summary>A line's colour as its group of the index holds it, a true colour's other groups with it (<see cref="ColourTexts"/>).</summary>
        private string LineText(DxfColor color, string parameter, out List<KeyValuePair<int, string>> with) =>
            ColourTexts(color, EdgeCodes[0][0], Item.File.TakesTrueColours, parameter, out with);

        /// <summary>The colour of a line of a cell (<see cref="EdgeOverride(int, int, int, int)"/>), true where it is; null where it has none.</summary>
        private DxfColor LineColour(int row, int column, int edge)
        {
            Layout layout = Read();
            return ColourFrom(EdgeOverride(layout, row, column, edge, 0), EdgeColour(layout, row, column, edge));
        }

        /// <summary>The colour of the table's own line of the rows of a kind; null where it has none.</summary>
        private DxfColor TableLineColour(int line, int rowKind)
        {
            Layout layout = Read();
            int wanted = 100 + rowKind * 6 + line;
            return ColourFrom(OwnText(layout, wanted), OwnColour(layout, wanted));
        }

        private static string WeightText(DxfLineWeight weight, string parameter)
        {
            int value = (int)weight;

            if (!(value >= -3 && value <= -1) && !DxfShape.IsLineweight(value))
            {
                throw new ArgumentOutOfRangeException(
                    parameter,
                    weight,
                    "A line's lineweight is one of AutoCAD's widths, ByLayer, ByBlock or ByLineWeightDefault."
                );
            }

            return value.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>The texts of the properties a mask names, colour, lineweight and showing; null for one not named.</summary>
        private string[] PropertyTexts(
            DxfGridPropertyParameter properties,
            string parameter,
            out List<KeyValuePair<int, string>> with
        )
        {
            if (properties == null)
            {
                throw new ArgumentNullException(parameter);
            }

            DxfGridProperties mask = properties.PropertyMask;

            if (((int)mask & ~0x3F) != 0)
            {
                throw new ArgumentOutOfRangeException(
                    parameter,
                    mask,
                    "The mask is made of the flags of DxfGridProperties."
                );
            }

            if (
                (
                    mask
                    & (DxfGridProperties.LineStyle | DxfGridProperties.Linetype | DxfGridProperties.DoubleLineSpacing)
                ) != 0
            )
            {
                throw new ArgumentException(
                    "A line's style, linetype and the spacing of a double line have no groups in a file of these versions that the DXF reference or ezdxf gives: the mask names "
                        + mask
                        + ".",
                    parameter
                );
            }

            with = null;
            return new[]
            {
                (mask & DxfGridProperties.Color) != 0 ? LineText(properties.Color, parameter, out with) : null,
                (mask & DxfGridProperties.LineWeight) != 0 ? WeightText(properties.LineWeight, parameter) : null,
                (mask & DxfGridProperties.Visibility) != 0 ? (properties.Visible ? "1" : "0") : null,
            };
        }

        /// <summary>
        /// Writes the edges of the cells of a block that its lines name: each the cell's own override of each property given
        /// (its colour, lineweight, showing; null for one not given) with its flag, where it differs, and the edge in the cell's
        /// edge flags (172), where they do not name it; every cell changed copied apart and the record written once.
        /// </summary>
        private void SetLines(
            DxfCellRange range,
            DxfGridLineType lines,
            string[] texts,
            string parameter,
            string rangeParameter,
            List<KeyValuePair<int, string>> colour = null
        )
        {
            if (lines == DxfGridLineType.InvalidGridLine || ((int)lines & ~(int)DxfGridLineType.AllGridLines) != 0)
            {
                throw new ArgumentOutOfRangeException(
                    parameter,
                    lines,
                    "The lines are one or more of the six of DxfGridLineType."
                );
            }

            ICells cells = CellsToSet(out CellBytes alone, out bool written, out Layout layout);
            CheckRange(range, cells.Rows, cells.Columns, rangeParameter);

            if ((long)range.BottomRow * cells.Columns + range.RightColumn >= cells.Count)
            {
                throw new ArgumentOutOfRangeException(
                    rangeParameter,
                    range,
                    "The table's record holds "
                        + cells.Count.ToString(CultureInfo.InvariantCulture)
                        + " cells, fewer than its rows by its columns."
                );
            }

            int flagsCode = Item.File.Supports(1021) ? 91 : 177;
            var made = new Dictionary<int, List<KeyValuePair<int, string>>>();
            bool applies = false;
            bool any = false;

            for (int r = range.TopRow; r <= range.BottomRow; r++)
            {
                for (int c = range.LeftColumn; c <= range.RightColumn; c++)
                {
                    DxfGridLineType[] edges =
                    {
                        r == range.TopRow ? DxfGridLineType.HorizontalTop : DxfGridLineType.HorizontalInside,
                        c == range.RightColumn ? DxfGridLineType.VerticalRight : DxfGridLineType.VerticalInside,
                        r == range.BottomRow ? DxfGridLineType.HorizontalBottom : DxfGridLineType.HorizontalInside,
                        c == range.LeftColumn ? DxfGridLineType.VerticalLeft : DxfGridLineType.VerticalInside,
                    };

                    for (int edge = 0; edge < 4; edge++)
                    {
                        if ((lines & edges[edge]) == 0)
                        {
                            continue;
                        }

                        applies = true;
                        int nr =
                            r
                            + (
                                edge == 0 ? -1
                                : edge == 2 ? 1
                                : 0
                            );
                        int nc =
                            c
                            + (
                                edge == 3 ? -1
                                : edge == 1 ? 1
                                : 0
                            );
                        int across = (edge + 2) % 4;
                        bool beside = Beside(cells, r, c, edge) != null;

                        // AutoCAD reads the line from the cell below or right of it where that cell holds it: the bottom or
                        // right of a cell is set on that cell too where it does, so that the line reads as set.
                        if (beside && (edge == 1 || edge == 2) && Now(cells, made, nr, nc).HoldsEdge(across))
                        {
                            any |= PutEdge(cells, made, nr, nc, across, texts, flagsCode, colour);
                        }

                        // A top or left the cell does not hold, read from the cell above or left of it, takes that line's
                        // properties first, so that it keeps those not set.
                        if (
                            beside
                            && (edge == 0 || edge == 3)
                            && !Now(cells, made, r, c).HoldsEdge(edge)
                            && Now(cells, made, nr, nc).HoldsEdge(across)
                        )
                        {
                            CellView held = Now(cells, made, nr, nc);
                            any |= PutEdge(
                                cells,
                                made,
                                r,
                                c,
                                edge,
                                new[] { held.EdgeText(across, 0), held.EdgeText(across, 1), held.EdgeText(across, 2) },
                                flagsCode,
                                held.WithColour(EdgeCodes[0][across])
                            );
                        }

                        string[] was =
                        {
                            Now(cells, made, r, c).EdgeText(edge, 0),
                            Now(cells, made, r, c).EdgeText(edge, 1),
                            Now(cells, made, r, c).EdgeText(edge, 2),
                        };
                        any |= PutEdge(cells, made, r, c, edge, texts, flagsCode, colour);
                        any |= GiveAlongBlock(cells, made, r, c, edge, texts, was, flagsCode, colour);
                    }
                }
            }

            if (!applies)
            {
                throw new ArgumentException(
                    "The lines "
                        + lines
                        + " name no line of the cells "
                        + range
                        + ": the lines inside are those between a block's rows and columns.",
                    parameter
                );
            }

            if (any)
            {
                WriteCells(alone, written, layout, made);
            }
        }

        /// <summary>
        /// The cells a setter of their lines reads and changes. A record this table wrote whole is read cell by cell from its own
        /// bytes (<paramref name="alone"/>), and the cells that change are written into their places (<see cref="SpliceCell"/>)
        /// as the setters of one cell write them; a record written otherwise is read as the layout gives it, and written whole
        /// (<see cref="SpliceLines"/>).
        /// </summary>
        private ICells CellsToSet(out CellBytes alone, out bool written, out Layout layout)
        {
            alone = AloneCells(out DxfFile.PendingCells pending);
            written = alone != null || (_mergedAsLoaded && IsWritten(Item.File.RecordAt(Item, 0)));
            layout =
                alone != null ? null
                : written ? Read()
                : ReadToWrite();
            return alone != null ? new AloneCellSource(this, alone, pending) : layout;
        }

        /// <summary>Writes the cells changed of those <see cref="CellsToSet"/> gave into the record.</summary>
        private void WriteCells(
            CellBytes alone,
            bool written,
            Layout layout,
            Dictionary<int, List<KeyValuePair<int, string>>> made
        )
        {
            CheckEditable();

            // Each cell that changed is written into its place, in the order of the cells (SpliceCell).
            if (alone != null)
            {
                var changed = new List<int>(made.Keys);
                changed.Sort();

                foreach (int index in changed)
                {
                    SpliceCell(alone, index, made[index]);
                }

                return;
            }

            // The cells as the layout gives them.
            var all = new List<KeyValuePair<int, string>>[layout.CellStart.Count];

            foreach (KeyValuePair<int, List<KeyValuePair<int, string>>> cell in made)
            {
                all[cell.Key] = cell.Value;
            }

            if (!written || !SpliceLines(layout, all))
            {
                // The record written whole, every group as the file writes one; the cells' own bytes alone from then on.
                if (Splice(written ? new Layout(Own()) : layout, all))
                {
                    DxfFile.Rec record = Item.File.RecordAt(Item, 0);
                    _writtenBytes = record.Bytes;
                    _writtenStart = record.Start;
                    _writtenEnd = record.End;
                    _writtenPlaces = null;
                }
            }
        }

        /// <summary>Whether a record is the one <see cref="SetLines"/> wrote last, in its very bytes.</summary>
        private bool IsWritten(DxfFile.Rec record) =>
            _writtenBytes != null
            && ReferenceEquals(_writtenBytes, record.Bytes)
            && _writtenStart == record.Start
            && _writtenEnd == record.End;

        /// <summary>
        /// Where each own group of the record stands in its bytes, two places to a group (<see cref="_writtenPlaces"/>); an
        /// empty array where the record holds, among its own groups, bytes that are none of theirs (a group of an application,
        /// a comment), which a writing of every group would have moved.
        /// </summary>
        private List<int> PlacesOf(Layout layout)
        {
            var places = new List<int>();
            Item.File.OwnGroupsOf(Item, 0, places);
            int first = layout.Groups.Marked ? 1 : 0;
            int count = layout.Groups.List.Count + first;

            if (places.Count != 2 * count)
            {
                return new List<int>();
            }

            for (int i = first; i + 1 < count; i++)
            {
                if (places[2 * i + 1] != places[2 * i + 2])
                {
                    return new List<int>();
                }
            }

            return places;
        }

        /// <summary>
        /// Writes the cells <see cref="SetLines"/> changed into a record it wrote whole before, in the place of the bytes of the
        /// cells from the first changed to the last, the rest of the record copied as it is, and keeps the layout and the places
        /// of the groups for the record it makes: the lines of the cells of a table of 1 000 rows set one by one cost a copy
        /// of its bytes each, not a reading and a writing of every group of it. The bytes are those a writing of every group
        /// would give, as the groups left as they are stand as the file writes them. False, nothing written, where the places
        /// of the groups are not known.
        /// </summary>
        private bool SpliceLines(Layout layout, List<KeyValuePair<int, string>>[] made)
        {
            List<int> places = _writtenPlaces ?? (_writtenPlaces = PlacesOf(layout));

            if (places.Count == 0)
            {
                return false;
            }

            DxfDimGroups g = layout.Groups;
            List<KeyValuePair<int, string>> was = g.List;
            int first = g.Marked ? 1 : 0;
            int count = layout.CellStart.Count;
            int firstCell = -1;
            int lastCell = -1;

            for (int k = 0; k < count; k++)
            {
                if (made[k] != null)
                {
                    firstCell = firstCell < 0 ? k : firstCell;
                    lastCell = k;
                }
            }

            int groupFrom = layout.CellStart[firstCell];
            int groupTo = lastCell + 1 < count ? layout.CellStart[lastCell + 1] : layout.CellsEnd;
            var middle = new List<KeyValuePair<int, string>>(groupTo - groupFrom + 32);

            for (int k = firstCell; k <= lastCell; k++)
            {
                if (made[k] != null)
                {
                    middle.AddRange(made[k]);
                    continue;
                }

                int end = k + 1 < count ? layout.CellStart[k + 1] : layout.CellsEnd;

                for (int i = layout.CellStart[k]; i < end; i++)
                {
                    middle.Add(was[i]);
                }
            }

            DxfFile file = Item.File;
            int byteFrom = places[2 * (groupFrom + first)];
            int byteTo = places[2 * (groupTo - 1 + first) + 1];
            int bytes = file.SpliceRecord(Item, 0, byteFrom, byteTo, middle, false);

            // The groups and their places as the new record has them: the cells' put in the place of the old ones, the groups
            // after them moved on, in a list of their own, as the layout read before is still held by whoever read it.
            int removed = groupTo - groupFrom;
            var groups = new List<KeyValuePair<int, string>>(Math.Max(was.Count, was.Count - removed + middle.Count));
            groups.AddRange(was);
            groups.RemoveRange(groupFrom, removed);
            groups.InsertRange(groupFrom, middle);

            var placed = new int[2 * middle.Count];
            int at = byteFrom;

            for (int i = 0; i < middle.Count; i++)
            {
                placed[2 * i] = at;
                at += file.GroupLength(middle[i].Key, middle[i].Value);
                placed[2 * i + 1] = at;
            }

            int shift = at - byteTo;
            places.RemoveRange(2 * (groupFrom + first), 2 * removed);
            places.InsertRange(2 * (groupFrom + first), placed);

            for (int i = 2 * (groupFrom + first + middle.Count); shift != 0 && i < places.Count; i++)
            {
                places[i] += shift;
            }

            DxfFile.Rec record = file.RecordAt(Item, 0);
            _layout = new Layout(new DxfDimGroups(g, groups));
            _pending.Clear();
            _layoutBytes = record.Bytes;
            _layoutStart = record.Start;
            _layoutEnd = record.End;
            _writtenBytes = record.Bytes;
            _writtenStart = record.Start;
            _writtenEnd = record.End;

            // Places that do not add up to the bytes written are read again from the record at the next change.
            _writtenPlaces = at - byteFrom == bytes ? places : null;
            return true;
        }

        /// <summary>
        /// Gives the cells along an edge of a block of merged cells the properties set on the edge of its top left cell, as
        /// AutoCAD 2021 reads a block from a file: the block's top (its top left cell's) over the cells of its first row, its
        /// left down the cells of its first column, its bottom along a block of one row and its right down a block of one
        /// column (the right and bottom of a block of more are the lines inside it, read as the left and top of the next
        /// cell). Each property is given to a cell that holds none of its own, or one equal to the value the top left cell
        /// had before, so that a line another cell holds of its own is kept whatever the order they were set in. Whether any
        /// cell changed.
        /// </summary>
        private static bool GiveAlongBlock(
            ICells cells,
            Dictionary<int, List<KeyValuePair<int, string>>> made,
            int row,
            int column,
            int edge,
            string[] texts,
            string[] was,
            int flagsCode,
            List<KeyValuePair<int, string>> colour
        )
        {
            if ((long)row * cells.Columns + column >= cells.Count)
            {
                return false;
            }

            cells.CellAt(row, column).Spans(out int wide, out int high);
            int across = Math.Max(1, wide);
            int down = Math.Max(1, high);
            int stepRow = 0;
            int stepColumn = 0;
            int count = 0;

            if ((edge == 0 && across > 1) || (edge == 2 && down == 1 && across > 1))
            {
                stepColumn = 1;
                count = across - 1;
            }
            else if ((edge == 3 && down > 1) || (edge == 1 && across == 1 && down > 1))
            {
                stepRow = 1;
                count = down - 1;
            }

            bool any = false;

            for (int k = 1; k <= count; k++)
            {
                int r = row + stepRow * k;
                int c = column + stepColumn * k;

                if (r >= cells.Rows || c >= cells.Columns || (long)r * cells.Columns + c >= cells.Count)
                {
                    break;
                }

                CellView target = Now(cells, made, r, c);
                var give = new string[3];
                bool given = false;

                for (int kind = 0; kind < 3; kind++)
                {
                    if (texts[kind] == null)
                    {
                        continue;
                    }

                    string own = target.HoldsEdge(edge) ? target.EdgeText(edge, kind) : null;

                    if (own == null || (was[kind] != null && SameWhole(own, was[kind])))
                    {
                        give[kind] = texts[kind];
                        given = true;
                    }
                }

                if (given)
                {
                    any |= PutEdge(cells, made, r, c, edge, give, flagsCode, colour);
                }
            }

            return any;
        }

        /// <summary>
        /// Gives every cell the table's own lines of its rows, as AutoCAD 2021 holds them: reading a DXF of the table's lines
        /// alone, it draws them on the first row of each kind only, so that a data row further down lost them. A cell's left or
        /// right is the rows' left, right or line between the columns; its top or bottom is the rows' top at the table's top,
        /// their bottom at its bottom, and between two rows the upper one's bottom, else the lower one's top, a header's before
        /// either (the lines inside a kind of rows are none of a cell's). An edge is given the colour, the lineweight and the
        /// showing together, each the line's own or else the style's, as the cells of AutoCAD's tables hold them: a setter of a
        /// kind of rows moves only the edges that hold a colour and a lineweight, and a showing it can tell, so that lines
        /// given by halves stayed as they were after the drawing was opened again. A line between the columns is given no
        /// showing: AutoCAD 2021 draws it whatever the table says of it. What a cell, or the cell beside it, holds of its own
        /// stays; an edge a cell holds is given the colour and lineweight it lacks, and a showing only to hide it. Whether a
        /// cell lacks one; they are given only where <paramref name="write"/> is true, in a copy of the drawing made to be
        /// saved. A table with a TABLECONTENT is left as it is.
        /// </summary>
        internal bool CarryKindLines(bool write)
        {
            // A table that holds a TABLECONTENT, as every one AutoCAD wrote does, keeps what it draws there, and lines given to
            // its cells could hide what AutoCAD shows: its DWG's table of vertical lines hidden by its kinds of row shows them.
            if (ContentItem() != null)
            {
                return false;
            }

            Layout layout = write ? ReadToEdit() : Read();
            var lines = new string[3, 6][];
            var colours = new List<KeyValuePair<int, string>>[3, 6];
            var style = TableStyle as DxfTableStyle;
            var says = new bool[3, 6];
            bool given = false;

            for (int rowKind = 0; rowKind < 3; rowKind++)
            {
                // The top (0), bottom (2), left (3), between the columns (4) and right (5) lines: the colour, lineweight and
                // showing of each.
                foreach (int line in new[] { 0, 2, 3, 4, 5 })
                {
                    for (int part = 0; part < 3; part++)
                    {
                        int rank = (part + 1) * 100 + rowKind * 6 + line;

                        if (OwnText(layout, rank) is string text)
                        {
                            lines[rowKind, line] = lines[rowKind, line] ?? new string[3];
                            lines[rowKind, line][part] = text;

                            if (part == 0)
                            {
                                colours[rowKind, line] = OwnColour(layout, rank);
                            }
                        }
                    }

                    string[] parts = lines[rowKind, line];

                    if (parts == null)
                    {
                        continue;
                    }

                    // AutoCAD 2021 draws the lines between the columns whatever the table's own showing of them says, in its
                    // own tables and in a DWG, so that no showing of one goes to a cell; and one the table hides is given to
                    // none, whose colour AutoCAD draws it without.
                    if (line == 4)
                    {
                        if (Shown(parts[2]) == false)
                        {
                            lines[rowKind, line] = null;
                            continue;
                        }

                        parts[2] = null;
                    }

                    // A line that says no more than that it is shown as the style shows it is what a cell draws anyway, and
                    // AutoCAD gives it none.
                    says[rowKind, line] =
                        parts[0] != null
                        || parts[1] != null
                        || (parts[2] != null && Shown(parts[2]) != (StyleLine(style, 2, line, rowKind) != 0));
                    given |= says[rowKind, line];
                }
            }

            if (!given)
            {
                return false;
            }

            // What the style gives a line, for what neither line of the table at an edge does.
            var styled = new string[3, 6][];
            var styledColours = new List<KeyValuePair<int, string>>[3, 6];

            string[] Styled(int rowKind, int line)
            {
                if (styled[rowKind, line] == null)
                {
                    DxfRowType row =
                        rowKind == 0 ? DxfRowType.TitleRow
                        : rowKind == 1 ? DxfRowType.HeaderRow
                        : DxfRowType.DataRow;

                    styled[rowKind, line] = new[]
                    {
                        // A true colour of the style's goes whole, which its index alone would not.
                        style != null
                        && Item.File.TakesTrueColours
                            ? LineText(
                                style.GridColor((DxfGridLineType)(1 << line), row),
                                nameof(write),
                                out styledColours[rowKind, line]
                            )
                            : StyleLine(style, 0, line, rowKind).ToString(CultureInfo.InvariantCulture),
                        StyleLine(style, 1, line, rowKind).ToString(CultureInfo.InvariantCulture),
                        line == 4 ? null : StyleLine(style, 2, line, rowKind).ToString(CultureInfo.InvariantCulture),
                    };
                }

                return styled[rowKind, line];
            }

            ICells cells = layout;
            int columns = cells.Columns;
            int flagsCode = Item.File.Supports(1021) ? 91 : 177;
            var made = new Dictionary<int, List<KeyValuePair<int, string>>>();
            bool any = false;
            var kinds = new int[cells.Rows];

            for (int r = 0; r < kinds.Length; r++)
            {
                DxfRowType type = RowType(r);
                kinds[r] =
                    type == DxfRowType.TitleRow ? 0
                    : type == DxfRowType.HeaderRow ? 1
                    : 2;
            }

            for (int r = 0; r < cells.Rows && (long)(r + 1) * columns <= cells.Count; r++)
            {
                for (int c = 0; c < columns; c++)
                {
                    for (int edge = 0; edge < 4; edge++)
                    {
                        // The line of the table at the edge, and between two rows the other row's line at it too.
                        int kind = kinds[r];
                        int line;
                        int otherKind = -1;
                        int otherLine = 0;

                        if (edge == 1 || edge == 3)
                        {
                            line =
                                edge == 3 ? (c == 0 ? 3 : 4)
                                : c == columns - 1 ? 5
                                : 4;
                        }
                        else
                        {
                            // The rows above and below the line, one of them missing at the table's top and bottom.
                            int upper = edge == 0 ? r - 1 : r;
                            int lower = upper + 1;

                            if (upper < 0)
                            {
                                line = 0;
                            }
                            else if (lower >= cells.Rows)
                            {
                                line = 2;
                            }
                            else
                            {
                                // The upper row's bottom line, else the lower one's top; the lower first under a header.
                                bool ofLower = kinds[lower] == 1 && kinds[upper] != 1;
                                kind = kinds[ofLower ? lower : upper];
                                line = ofLower ? 0 : 2;
                                otherKind = kinds[ofLower ? upper : lower];
                                otherLine = ofLower ? 2 : 0;
                            }
                        }

                        // Each property is the first line's, else the other's, else the style's: AutoCAD 2021 drew a line
                        // between data rows in the colour of their top and the lineweight of their bottom.
                        if (otherKind >= 0 && !says[kind, line])
                        {
                            (kind, line, otherKind, otherLine) = (otherKind, otherLine, kind, line);
                        }

                        if (!says[kind, line])
                        {
                            continue;
                        }

                        // A line the cell beside holds alone is its own; the cells as the record gives them, so that a line
                        // between two cells that hold nothing is given to both.
                        CellView own = cells.CellAt(r, c);
                        bool held = own.HoldsEdge(edge);

                        if (!held && Beside(cells, r, c, edge) is CellView beside && beside.HoldsEdge((edge + 2) % 4))
                        {
                            continue;
                        }

                        string[] first = lines[kind, line];
                        string[] other = otherKind < 0 ? null : lines[otherKind, otherLine];
                        string[] style0 = Styled(kind, line);
                        var give = new[]
                        {
                            first[0] ?? other?[0] ?? style0[0],
                            first[1] ?? other?[1] ?? style0[1],
                            first[2] ?? other?[2] ?? style0[2],
                        };
                        List<KeyValuePair<int, string>> colour =
                            first[0] != null ? colours[kind, line]
                            : other?[0] != null ? colours[otherKind, otherLine]
                            : styledColours[kind, line];

                        if (held)
                        {
                            // Only what the edge does not give is added to it, its showing only to hide it: AutoCAD's cells
                            // give none where the line is shown, and a table it wrote is saved as it was.
                            give[0] = own.EdgeText(edge, 0) == null ? give[0] : null;
                            give[1] = own.EdgeText(edge, 1) == null ? give[1] : null;
                            give[2] = own.EdgeText(edge, 2) == null && Shown(give[2]) == false ? give[2] : null;
                        }

                        any |= PutEdge(cells, made, r, c, edge, give, flagsCode, colour);

                        // Asked only whether one is lacking: the first says it.
                        if (any && !write)
                        {
                            return true;
                        }
                    }
                }
            }

            if (any)
            {
                WriteCells(null, false, layout, made);
            }

            return any;
        }

        /// <summary>
        /// Gives each cell that shows its bottom or left line, and gives it no lineweight, the lineweight the line has: the
        /// table's own for its kind of row, else the style's. A drawing before R2007 tells of such a line by its lineweight
        /// alone, which the conversion then gives by block, so that a line of a style 0.50 wide was drawn by block in R2000.
        /// Whether a cell lacks one; they are given only where <paramref name="write"/> is true, in a copy of the drawing
        /// made to be saved.
        /// </summary>
        internal bool CarryShownWeights(bool write)
        {
            Layout layout = write ? ReadToEdit() : Read();
            ICells cells = layout;
            int columns = cells.Columns;
            var made = new Dictionary<int, List<KeyValuePair<int, string>>>();
            var style = TableStyle as DxfTableStyle;
            bool any = false;
            int KindOf(int row) =>
                RowType(row) == DxfRowType.TitleRow ? 0
                : RowType(row) == DxfRowType.HeaderRow ? 1
                : 2;

            for (int r = 0; r < cells.Rows && (long)(r + 1) * columns <= cells.Count; r++)
            {
                for (int c = 0; c < columns; c++)
                {
                    for (int edge = 2; edge < 4; edge++)
                    {
                        CellView cell = Now(cells, made, r, c);

                        if (
                            !cell.HoldsEdge(edge)
                            || cell.EdgeText(edge, 1) != null
                            || Shown(cell.EdgeText(edge, 2)) != true
                        )
                        {
                            continue;
                        }

                        // The line of the table this edge is: of the rows' own bottom or the lines between them, of the
                        // first column's left or the lines between the columns.
                        int kind = KindOf(r);
                        int line =
                            edge == 2 ? (r == cells.Rows - 1 || KindOf(r + 1) != kind ? 2 : 1)
                            : c == 0 ? 3
                            : 4;
                        string weight = OwnText(layout, 200 + kind * 6 + line)
                            ?? (
                                style == null
                                    ? null
                                    : StyleLine(style, 1, line, kind).ToString(CultureInfo.InvariantCulture)
                            );

                        if (Weight(weight) is DxfLineWeight found && found != DxfLineWeight.ByBlock)
                        {
                            var texts = new string[3];
                            texts[1] = weight;
                            any |= PutEdge(cells, made, r, c, edge, texts, Item.File.Supports(1021) ? 91 : 177);
                        }
                    }
                }
            }

            if (any && write)
            {
                WriteCells(null, false, layout, made);
            }

            return any;
        }

        /// <summary>A cell as it stands in the edit: its groups changed so far, else the record's.</summary>
        private static CellView Now(
            ICells cells,
            Dictionary<int, List<KeyValuePair<int, string>>> made,
            int row,
            int column
        ) =>
            made.TryGetValue(row * cells.Columns + column, out List<KeyValuePair<int, string>> groups)
                ? View(groups)
                : cells.CellAt(row, column);

        /// <summary>
        /// Gives an edge of a cell the properties given (its colour, lineweight, showing; null for one not given), each its own
        /// override with its flag where it differs, and the edge in the cell's edge flags (172), where they do not name it;
        /// the cell copied apart into the edit where it changes. A colour takes the groups of a true one with it
        /// (<paramref name="colour"/>). Whether it changed.
        /// </summary>
        private static bool PutEdge(
            ICells cells,
            Dictionary<int, List<KeyValuePair<int, string>>> made,
            int row,
            int column,
            int edge,
            string[] texts,
            int flagsCode,
            List<KeyValuePair<int, string>> colour = null
        )
        {
            int index = row * cells.Columns + column;
            CellView cell = Now(cells, made, row, column);
            CellView apart = null;
            int edgeBit = 1 << edge;

            for (int kind = 0; kind < 3; kind++)
            {
                int code = EdgeCodes[kind][edge];

                if (texts[kind] == null)
                {
                    continue;
                }

                bool same =
                    SameWhole((apart ?? cell).Override(code, Layout.CellOverrides[code]), texts[kind])
                    && (kind != 0 || SameColour((apart ?? cell).WithColour(code), colour));

                if (same && ((apart ?? cell).Whole(172, 0) & edgeBit) != 0)
                {
                    continue;
                }

                apart = apart ?? (made.ContainsKey(index) ? cell : View(Slice(cell)));

                if (!same)
                {
                    apart.SetOverride(code, texts[kind], flagsCode, kind == 0 ? ColourFor(colour, code) : null);
                }

                // AutoCAD reads a line of a cell only where the cell's edge flags (172) name its edge.
                int edgeFlags = apart.Whole(172, 0);

                if ((edgeFlags & edgeBit) == 0)
                {
                    apart.SetHead(172, (edgeFlags | edgeBit).ToString(CultureInfo.InvariantCulture));
                }
            }

            if (apart == null)
            {
                return false;
            }

            made[index] = apart.Groups.List;
            return true;
        }

        private static bool SameWhole(string now, string text) =>
            int.TryParse(now?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int a)
            && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int b)
            && a == b;

        /// <summary>Writes the record with the cells given in the place of theirs, the others as they stand, in one writing; whether it wrote.</summary>
        private bool Splice(Layout layout, IList<List<KeyValuePair<int, string>>> cells)
        {
            DxfDimGroups g = layout.Groups;
            var list = new List<KeyValuePair<int, string>>(g.List.Count + 64);
            int first = layout.CellStart[0];

            for (int i = 0; i < first; i++)
            {
                list.Add(g.List[i]);
            }

            for (int k = 0; k < layout.CellStart.Count; k++)
            {
                if (cells[k] != null)
                {
                    list.AddRange(cells[k]);
                    continue;
                }

                int to = k + 1 < layout.CellStart.Count ? layout.CellStart[k + 1] : layout.CellsEnd;

                for (int i = layout.CellStart[k]; i < to; i++)
                {
                    list.Add(g.List[i]);
                }
            }

            for (int i = layout.CellsEnd; i < g.List.Count; i++)
            {
                list.Add(g.List[i]);
            }

            g.List.Clear();
            g.List.AddRange(list);
            return g.Write(Order);
        }

        /// <summary>The text of the table's own group of a line of the rows of a kind: its colour (0), lineweight (1) or showing (2); null where it has none.</summary>
        private string TableLine(int kind, int line, int rowKind)
        {
            return OwnText(Read(), (kind + 1) * 100 + rowKind * 6 + line);
        }

        /// <summary>
        /// The text of the table's own group of a rank (<see cref="TailRanks"/>): after its last cell, where the library writes
        /// it, else in its head, where AutoCAD 2021 writes it; null where it has none.
        /// </summary>
        private static string OwnText(Layout layout, int wanted)
        {
            int at = OwnAt(layout, wanted);
            return at < 0 ? null : layout.Groups.List[at].Value;
        }

        /// <summary>The true colour and the name of the colour of the table's own group of a rank; null for none.</summary>
        private static List<KeyValuePair<int, string>> OwnColour(Layout layout, int wanted)
        {
            int at = OwnAt(layout, wanted);
            int after = at < 0 ? 0 : Layout.AfterColour(layout.Groups.List, at);
            return after > at + 1 ? layout.Groups.List.GetRange(at + 1, after - at - 1) : null;
        }

        /// <summary>The place of the table's own group of a rank, as <see cref="OwnText"/> finds it; -1 where it has none.</summary>
        private static int OwnAt(Layout layout, int wanted)
        {
            int headTo = layout.CellStart.Count > 0 ? layout.CellStart[0] : layout.CellsEnd;
            int[] ranks = TailRanks(layout.Groups, headTo, layout.CellsEnd, out int to);

            for (int i = layout.CellsEnd; i < to; i++)
            {
                if (ranks[i - layout.CellsEnd] == wanted)
                {
                    return i;
                }
            }

            int[] inHead = HeadRanks(layout.Groups, headTo, out int from, out _);
            int at = Array.IndexOf(inHead, wanted);
            return at < 0 ? -1 : from + at;
        }

        /// <summary>
        /// Writes the table's own groups of the lines and the kinds of rows given, each in place where it has one, else put in
        /// its head after its flags (after its last cell where it holds its own there, or its head has no flags) in the order
        /// AutoCAD writes them, with its flag in 94 (colours), 95 (lineweights) or 96 (showing); the record written once,
        /// nothing where each has the value already.
        /// </summary>
        private void SetTableLines(
            int kind,
            string text,
            DxfGridLineType borders,
            DxfRowType rows,
            List<KeyValuePair<int, string>> colour = null
        )
        {
            if (borders == DxfGridLineType.InvalidGridLine || ((int)borders & ~(int)DxfGridLineType.AllGridLines) != 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(borders),
                    borders,
                    "The lines are one or more of the six of DxfGridLineType."
                );
            }

            if (rows == DxfRowType.UnknownRow || ((int)rows & ~7) != 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(rows),
                    rows,
                    "The rows are one or more of TitleRow, HeaderRow and DataRow."
                );
            }

            // A record this table wrote whole has the groups it changes written into their places alone (SetTableLinesAlone);
            // else its every group is read, and written once noting the record as one written whole, so that the next call
            // is the first.
            var set = new LinesSet();

            if (SetTableLinesAlone(kind, text, borders, rows, set, colour))
            {
                FollowRows(kind, text, set, colour);
                return;
            }

            Layout layout = ReadToEdit();
            DxfDimGroups g = layout.Groups;
            int headTo = layout.CellStart.Count > 0 ? layout.CellStart[0] : layout.CellsEnd;
            int cellsEnd = layout.CellsEnd;
            EditTableLines(g, ref headTo, ref cellsEnd, kind, text, borders, rows, set, colour);

            if (!g.Same())
            {
                CheckEditable();
                g.Write(Order);
            }

            FollowRows(kind, text, set, colour);
        }

        /// <summary>
        /// What a setter of the table's own lines set of one property (colour, lineweight or showing): of the six lines of each
        /// kind of row, the title's, the header's, then the data's, in the order of <see cref="LineCodes"/>, which were set, and
        /// what the table gave each before; whether the table itself leaves its title and header out, and its table style's handle.
        /// </summary>
        private sealed class LinesSet
        {
            internal readonly bool[] Set = new bool[18];
            internal readonly string[] Was = new string[18];
            internal bool Any;
            internal bool NoTitle;
            internal bool NoHeader;
            internal string Style;
        }

        // A line of a cell that is not a whole number, or not given.
        private const int NoText = int.MinValue;

        /// <summary>
        /// Gives each edge of a cell that has a line of its rows as its own the text the line was set to (see
        /// <see cref="SetGridColor(DxfColor, DxfGridLineType, DxfRowType)"/>). The top of a cell is the top line of its kind of
        /// row and the bottom line of the kind of the row above, its left the left line in the first column and the one down
        /// inside the rows in the others, as AutoCAD 2021 draws and sets them. An edge follows only where it gives a colour and a
        /// lineweight both and what the line had before, and where at least half the cells along that line give one so: a file
        /// of AutoCAD's gives each cell of a kind of row its lines, and an edge given to a cell here stands alone.
        /// </summary>
        private void FollowRows(int kind, string text, LinesSet set, List<KeyValuePair<int, string>> colour)
        {
            // A table none of whose cells holds an edge has no line of its rows on a cell, whatever is set.
            if (!set.Any || AloneCells(out _)?.Edged?.Count == 0)
            {
                return;
            }

            ICells cells = CellsToSet(out CellBytes alone, out bool written, out Layout layout);
            int columns = cells.Columns;
            int count = (int)Math.Min((long)cells.Rows * columns, cells.Count);
            List<int> edged = alone?.Edged;

            if (edged == null)
            {
                edged = new List<int>();

                for (int index = 0; index < count; index++)
                {
                    if ((cells.CellAt(index / columns, index % columns).Whole(172, 0) & 15) != 0)
                    {
                        edged.Add(index);
                    }
                }
            }

            if (edged.Count == 0)
            {
                if (alone != null)
                {
                    alone.Edged = edged;
                }

                return;
            }

            // The kind of each row: the title is the first and the header the next, each where the table does not leave it out
            // (RowType).
            DxfItem styleItem = set.Style == null || !IsResident ? null : Item.File.ObjectItem(set.Style);
            var style = styleItem == null ? null : OfObject(styleItem) as DxfTableStyle;
            int title = set.NoTitle || (style?.IsTitleSuppressed == true && !ShownOverStyle(280)) ? 0 : 1;
            int header = set.NoHeader || style?.IsHeaderSuppressed == true ? 0 : 1;
            int KindOf(int row) =>
                row < title ? 0
                : row < title + header ? 1
                : 2;

            // The cells along each line that give it, and all its cells: by the edge, the kind of row and whether the line is one
            // inside the rows of a kind.
            var given = new int[24];
            var places = new int[24];
            var perRow = new int[cells.Rows][];

            for (int r = 0; r < cells.Rows; r++)
            {
                perRow[r] = new int[4];

                for (int edge = 0; edge < 4; edge++)
                {
                    int beside = r + (edge == 0 ? -1 : 1);
                    bool inside = edge % 2 == 0 && beside >= 0 && beside < cells.Rows && KindOf(beside) == KindOf(r);
                    perRow[r][edge] = edge * 6 + KindOf(r) * 2 + (inside ? 1 : 0);
                    places[perRow[r][edge]] += edge % 2 == 0 ? columns : 1;
                    places[perRow[r][edge] + 1] += edge % 2 == 0 ? 0 : columns - 1;
                }
            }

            int PlaceOf(int r, int c, int edge) =>
                perRow[r][edge] + (edge % 2 == 1 && c != (edge == 1 ? columns - 1 : 0) ? 1 : 0);

            foreach (int index in edged)
            {
                int[] edges = EdgesOf(cells, alone, index);

                for (int edge = 0; edge < 4; edge++)
                {
                    if (edges[3 * edge] != NoText && edges[3 * edge + 1] != NoText)
                    {
                        given[PlaceOf(index / columns, index % columns, edge)]++;
                    }
                }
            }

            // What each line had before, by the same places: the kind's own line, and that of the kind of the row beside.
            var was = new int[24][];
            var made = new Dictionary<int, List<KeyValuePair<int, string>>>();
            var give = new string[3];
            give[kind] = text;
            int flagsCode = Item.File.Supports(1021) ? 91 : 177;
            bool any = false;

            foreach (int index in edged)
            {
                int r = index / columns;
                int c = index % columns;
                int[] edges = null;

                for (int edge = 0; edge < 4; edge++)
                {
                    int place = PlaceOf(r, c, edge);

                    if (given[place] == 0 || 2 * given[place] < places[place])
                    {
                        continue;
                    }

                    int beside = r + (edge == 0 ? -1 : 1);
                    was[place] = was[place]
                        ?? Before(
                            style,
                            set,
                            kind,
                            edge,
                            KindOf(r),
                            edge % 2 == 1 || beside < 0 || beside >= cells.Rows ? -1 : KindOf(beside),
                            edge % 2 == 1 && place != perRow[r][edge]
                        );

                    if (was[place].Length == 0)
                    {
                        continue;
                    }

                    edges = edges ?? EdgesOf(cells, alone, index);

                    if (
                        edges[3 * edge] != NoText
                        && edges[3 * edge + 1] != NoText
                        && edges[3 * edge + kind] != NoText
                        && Array.IndexOf(was[place], edges[3 * edge + kind]) >= 0
                    )
                    {
                        any |= PutEdge(cells, made, r, c, edge, give, flagsCode, colour);
                    }
                }
            }

            if (any)
            {
                WriteCells(alone, written, layout, made);
            }

            // Only edges of cells that had one were given a line, so that the cells with an edge are those they were.
            if (alone != null)
            {
                alone.Edged = edged;
            }
        }

        /// <summary>
        /// What the line of an edge of the cells of a kind of row had of one property before it was set: what the table gave of
        /// its own for the kind's line and for that of the kind of the row beside (-1 for none), else the table style's. Empty
        /// where neither line was set.
        /// </summary>
        private static int[] Before(
            DxfTableStyle style,
            LinesSet set,
            int kind,
            int edge,
            int rowKind,
            int beside,
            bool insideColumns
        )
        {
            // The places of the lines among the six: top 0, inside across 1, bottom 2, left 3, inside down 4, right 5.
            int line =
                insideColumns ? 4
                : edge == 0 ? 0
                : edge == 1 ? 5
                : edge == 2 ? 2
                : 3;
            int own = rowKind * 6 + line;
            int other = beside < 0 ? -1 : beside * 6 + 2 - line;

            if (!set.Set[own] && (other < 0 || !set.Set[other]))
            {
                return new int[0];
            }

            var before = new List<int>();

            foreach (int one in new[] { own, other })
            {
                if (
                    one >= 0
                    && set.Was[one] != null
                    && int.TryParse(
                        set.Was[one].Trim(),
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out int value
                    )
                )
                {
                    before.Add(value);
                }
            }

            if (before.Count == 0)
            {
                // Between two kinds of row the line above's, where it is not the default and the one below's is.
                int ofOwn = StyleLine(style, kind, beside == rowKind ? 1 : line, rowKind);
                int ofOther = beside < 0 || beside == rowKind ? ofOwn : StyleLine(style, kind, 2 - line, beside);
                int none = StyleLine(null, kind, 0, 0);
                bool swapped = edge == 0 ? ofOwn == none : ofOther != none;
                before.Add(swapped ? ofOther : ofOwn);
            }

            return before.ToArray();
        }

        /// <summary>
        /// The colour, lineweight and showing each edge of a cell gives, its top, right, bottom and left; <see cref="NoText"/> for
        /// each it does not, or of an edge its flags (172) do not name. Kept with the bytes of the cells where those are known.
        /// </summary>
        private static int[] EdgesOf(ICells cells, CellBytes alone, int index)
        {
            int[] edges = alone?.Edges?[index];

            if (edges != null)
            {
                return edges;
            }

            CellView cell = cells.CellAt(index / cells.Columns, index % cells.Columns);
            int flags = cell.Whole(172, 0);
            edges = new int[12];

            for (int i = 0; i < 12; i++)
            {
                edges[i] =
                    (flags & (1 << (i / 3))) != 0
                    && int.TryParse(
                        cell.EdgeText(i / 3, i % 3)?.Trim(),
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out int value
                    )
                        ? value
                        : NoText;
            }

            if (alone != null)
            {
                alone.Edges = alone.Edges ?? new int[cells.Count][];
                alone.Edges[index] = edges;
            }

            return edges;
        }

        /// <summary>What a table style gives one of the six lines of the rows of a kind; the default without a style.</summary>
        private static int StyleLine(DxfTableStyle style, int kind, int line, int rowKind)
        {
            var type = (DxfGridLineType)(1 << line);
            DxfRowType row =
                rowKind == 0 ? DxfRowType.TitleRow
                : rowKind == 1 ? DxfRowType.HeaderRow
                : DxfRowType.DataRow;
            return style == null
                    ? (
                        kind == 0 ? 0
                        : kind == 1 ? -2
                        : 1
                    )
                : kind == 0 ? style.GridColor(type, row).ColorIndex
                : kind == 1 ? (int)style.GridLineWeight(type, row)
                : style.GridVisibility(type, row) ? 1
                : 0;
        }

        /// <summary>
        /// Gives the table's own groups of the lines and the kinds of rows given their texts, in the list of groups <paramref name="g"/>:
        /// each in place where it has one, else put in with its flag as <see cref="SetTableLines"/> says. The head of the table
        /// ends at <paramref name="headTo"/> and the cells at <paramref name="cellsEnd"/>, both moved on by the groups put into
        /// the head.
        /// </summary>
        private static void EditTableLines(
            DxfDimGroups g,
            ref int headTo,
            ref int cellsEnd,
            int kind,
            string text,
            DxfGridLineType borders,
            DxfRowType rows,
            LinesSet set,
            List<KeyValuePair<int, string>> colour
        )
        {
            DxfRowType[] kinds = { DxfRowType.TitleRow, DxfRowType.HeaderRow, DxfRowType.DataRow };
            int[] ranks = TailRanks(g, headTo, cellsEnd, out int to);
            int[] headRanks = HeadRanks(g, headTo, out int ownFrom, out int ownTo);
            set.Style = g.Text(342, g.Sub)?.Trim();

            // What the table gives of its own: after its last cell, else in its head.
            for (int i = 0; i < headRanks.Length + ranks.Length; i++)
            {
                bool inHead = i < headRanks.Length;
                int rank = inHead ? headRanks[i] : ranks[i - headRanks.Length];
                string held = g.List[inHead ? ownFrom + i : cellsEnd + i - headRanks.Length].Value;

                if (rank == 0 || rank == 1)
                {
                    bool leaves = !SameWhole(held, "0");
                    set.NoTitle = rank == 0 ? leaves : set.NoTitle;
                    set.NoHeader = rank == 1 ? leaves : set.NoHeader;
                }
                else if (rank / 100 == kind + 1)
                {
                    set.Was[rank % 100] = held;
                }
            }

            for (int rowKind = 0; rowKind < 3; rowKind++)
            {
                for (int line = 0; line < 6; line++)
                {
                    if ((rows & kinds[rowKind]) == 0 || ((int)borders & (1 << line)) == 0)
                    {
                        continue;
                    }

                    int bit = rowKind * 6 + line;
                    int wanted = (kind + 1) * 100 + bit;
                    int code = LineCodes[kind][line];
                    int at = Array.IndexOf(ranks, wanted);
                    int inHead = Array.IndexOf(headRanks, wanted);
                    at =
                        at >= 0 ? cellsEnd + at
                        : inHead >= 0 ? ownFrom + inHead
                        : -1;

                    int with = at < 0 ? 0 : Layout.AfterColour(g.List, at) - at - 1;
                    int added = colour?.Count ?? 0;
                    bool changes =
                        at < 0
                        || !SameWhole(g.List[at].Value, text)
                        || !SameColour(with > 0 ? g.List.GetRange(at + 1, with) : null, ColourFor(colour, code));

                    if (changes)
                    {
                        set.Set[bit] = true;
                        set.Any = true;
                    }

                    if (at >= 0)
                    {
                        if (!changes)
                        {
                            continue;
                        }

                        g.List[at] = new KeyValuePair<int, string>(code, text);

                        // The true colour and the name the line had go with the colour it had, those of the new one come with it.
                        for (int i = 0; i < with; i++)
                        {
                            g.RemoveAt(at + 1);
                        }

                        for (int i = 0; i < added; i++)
                        {
                            g.Insert(at + 1 + i, ColourFor(colour, code)[i]);
                        }

                        if (added != with)
                        {
                            headTo += at < headTo ? added - with : 0;
                            cellsEnd += at < cellsEnd ? added - with : 0;
                            ranks = TailRanks(g, headTo, cellsEnd, out to);
                            headRanks = HeadRanks(g, headTo, out ownFrom, out ownTo);
                        }

                        continue;
                    }

                    // In the head after its flags, where AutoCAD 2021 writes and reads them (D28e v27: the data's red lines put in
                    // after the last cell it read as none, in the head as red on each cell of the data); after its last cell only
                    // where the table holds its own there already, or its head has no flags, so that the groups of a code stay in
                    // their order (KindsInFile).
                    bool tailHeld = Array.Exists(ranks, rank => rank >= 0);
                    var flagged = new DxfDimGroups.Range(g.Sub.From, headTo);
                    bool headPlaced =
                        ownTo > ownFrom
                        || (
                            !tailHeld
                            && (
                                g.Find(93, flagged) >= 0
                                || g.Find(94, flagged) >= 0
                                || g.Find(95, flagged) >= 0
                                || g.Find(96, flagged) >= 0
                            )
                        );
                    int place = headPlaced
                        ? PlaceOf(g, headRanks, ownFrom, ownTo, code, wanted)
                        : PlaceOf(g, ranks, cellsEnd, to, code, wanted);
                    g.Insert(place, new KeyValuePair<int, string>(code, text));

                    for (int i = 0; i < added; i++)
                    {
                        g.Insert(place + 1 + i, ColourFor(colour, code)[i]);
                    }

                    headTo += headPlaced ? 1 + added : 0;
                    cellsEnd += headPlaced ? 1 + added : 0;
                    var head = new DxfDimGroups.Range(g.Sub.From, headTo);
                    int flagsCode = 94 + kind;
                    bool had = g.Find(flagsCode, head) >= 0;
                    g.Set(
                        flagsCode,
                        (g.Whole(flagsCode, head, 0) | (1 << bit)).ToString(CultureInfo.InvariantCulture),
                        head,
                        Order
                    );

                    if (!had)
                    {
                        headTo++;
                        cellsEnd++;
                    }

                    ranks = TailRanks(g, headTo, cellsEnd, out to);
                    headRanks = HeadRanks(g, headTo, out ownFrom, out ownTo);
                }
            }
        }

        /// <summary>
        /// Writes the lines of the rows of a kind into a record this table wrote whole, as <see cref="SetTableLines"/> does, the
        /// groups of its head and of its own part after its cells changed in the place of their own bytes and the cells copied as
        /// they are: a call on a table of 931 cells costs the copy of its bytes, not a reading and a writing of every group of
        /// it. The groups are those a writing of every group would give, as those left as they are stand as the file writes
        /// them. False, nothing written, where the places of the cells are not known (<see cref="AloneCells"/>), the table holds
        /// no cell, or its record gives no subclass of the table's own.
        /// </summary>
        private bool SetTableLinesAlone(
            int kind,
            string text,
            DxfGridLineType borders,
            DxfRowType rows,
            LinesSet set,
            List<KeyValuePair<int, string>> colour
        )
        {
            CellBytes cells = AloneCells(out DxfFile.PendingCells pending);

            // The cells written and not yet put in the record are put in it first, the places of the cells moved with them.
            if (cells != null && pending != null)
            {
                Item.File.RecordAt(Item, 0);
                cells = AloneCells(out _);
            }

            if (cells == null || cells.From.Length < 2)
            {
                return false;
            }

            DxfFile file = Item.File;
            DxfFile.Rec record = file.RecordAt(Item, 0);
            int last = cells.From.Length - 1;
            int ownEnd = record.End - record.Start - cells.Trailing;
            List<KeyValuePair<int, string>> head = file.GroupsBetween(record, cells.HeadFrom, cells.From[0]);
            List<KeyValuePair<int, string>> tail = file.GroupsBetween(record, cells.From[last], ownEnd);
            int split = head.FindIndex(group => group.Key == 100);

            if (split < 0)
            {
                return false;
            }

            // The head and the part after the cells as one list, the cells left out, which is all the lines read or change.
            var all = new List<KeyValuePair<int, string>>(head.Count + tail.Count + 16);
            all.AddRange(head);
            all.AddRange(tail);
            var g = new DxfDimGroups(all, split);
            int headTo = head.Count;
            int cellsEnd = head.Count;
            EditTableLines(g, ref headTo, ref cellsEnd, kind, text, borders, rows, set, colour);

            List<KeyValuePair<int, string>> headMade = all.GetRange(0, headTo);
            List<KeyValuePair<int, string>> tailMade = all.GetRange(headTo, all.Count - headTo);
            bool tailChanged = !SameGroups(tail, tailMade);
            bool headChanged = !SameGroups(head, headMade);

            if (!tailChanged && !headChanged)
            {
                return true;
            }

            CheckEditable();

            // The tail first, so that the places of the head stand.
            if (tailChanged)
            {
                file.SpliceRecord(Item, 0, cells.From[last], ownEnd, tailMade, false);
            }

            int shift = 0;

            if (headChanged)
            {
                shift =
                    file.SpliceRecord(Item, 0, cells.HeadFrom, cells.From[0], headMade, false)
                    - (cells.From[0] - cells.HeadFrom);
            }

            for (int k = 0; shift != 0 && k < cells.From.Length; k++)
            {
                cells.From[k] += shift;
            }

            DxfFile.Rec written = file.RecordAt(Item, 0);
            cells.Held(written);
            NoteWritten(written);

            // The layout read before is of the record as it stood, and the cells noted for it with it.
            _noting = false;
            _pending.Clear();
            return true;
        }

        /// <summary>
        /// Where a new group of the table's own goes after its last cell: after the last of a lower rank in the order AutoCAD
        /// writes them, else before the first of a higher, else at the end of that part; never before a group of its code of a
        /// lower rank, nor after one of a higher, so that the groups of a code stay in the order they are read in
        /// (<see cref="KindsInFile"/>).
        /// </summary>
        private static int PlaceOf(DxfDimGroups g, int[] ranks, int from, int to, int code, int wanted)
        {
            wanted = InFile(wanted);
            int lower = -1;
            int higher = -1;
            int sameLower = -1;
            int sameHigher = -1;

            for (int i = from; i < to; i++)
            {
                if (ranks[i - from] < 0)
                {
                    continue;
                }

                int rank = InFile(ranks[i - from]);
                lower = rank < wanted ? i : lower;
                higher = rank > wanted && higher < 0 ? i : higher;
                sameLower = rank < wanted && g.List[i].Key == code ? i : sameLower;
                sameHigher = rank > wanted && g.List[i].Key == code && sameHigher < 0 ? i : sameHigher;
            }

            int at =
                lower >= 0 ? lower + 1
                : higher >= 0 ? higher
                : to;
            at = sameHigher >= 0 ? Math.Min(at, sameHigher) : at;
            at = sameLower >= 0 ? Math.Max(at, sameLower + 1) : at;
            return at > from ? Layout.AfterColour(g.List, at - 1) : at;
        }

        /// <summary>A rank (<see cref="TailRanks"/>) with its kind of row in the place it has in a file (<see cref="KindsInFile"/>).</summary>
        private static int InFile(int rank) =>
            rank >= 100 ? rank / 100 * 100 + Array.IndexOf(KindsInFile, rank % 100 / 6) * 6 + rank % 100 % 6
            : rank >= 5 ? rank - (rank - 5) % 3 + Array.IndexOf(KindsInFile, (rank - 5) % 3)
            : rank;

        /// <summary>
        /// The rank of each of the table's own groups after its last cell, -1 for one of no
        /// rank: its title and header (280, 281), flow and margins (70, 40, 41) 0 to 4, its looks by row kind 5 to 22 by their
        /// flags in 93, then the colours, lineweights and showing of its lines 100, 200 and 300 on by their flags in 94, 95 and
        /// 96, the title's six lines, the header's, the data's; the groups of a code read one after another, the data's first
        /// (<see cref="KindsInFile"/>).
        /// </summary>
        private static int[] TailRanks(DxfDimGroups g, int headTo, int from, out int to)
        {
            to = from;

            while (to < g.List.Count && g.List[to].Key != 100)
            {
                to++;
            }

            var seen = new Dictionary<int, int>();
            HeadOwn(g, headTo, out int ownFrom, out int ownTo);
            Ranks(g, headTo, ownFrom, ownTo, seen);
            return Ranks(g, headTo, from, to, seen);
        }

        /// <summary>
        /// The rank of each of the table's own groups in its head, where AutoCAD 2021 writes them (<see cref="HeadOwn"/>), as
        /// <see cref="TailRanks"/> ranks those after its last cell: the groups of a code in the head read before those after
        /// the cells.
        /// </summary>
        private static int[] HeadRanks(DxfDimGroups g, int headTo, out int from, out int to)
        {
            HeadOwn(g, headTo, out from, out to);
            return Ranks(g, headTo, from, to, new Dictionary<int, int>());
        }

        /// <summary>
        /// Where the table's own groups stand in its head, as AutoCAD 2021 writes them: after its flags (93 to 96) and before its
        /// heights and widths (141, 142), the table's own header of 9 <c>93 2097152</c> ... <c>96 0</c>, <c>140 9.0</c>,
        /// <c>141 ...</c>; an empty range where its head gives no flags.
        /// </summary>
        private static void HeadOwn(DxfDimGroups g, int headTo, out int from, out int to)
        {
            from = -1;
            to = headTo;

            for (int i = g.Sub.From; i < headTo; i++)
            {
                int key = g.List[i].Key;

                if (key == 141 || key == 142)
                {
                    to = i;
                    break;
                }

                from = key >= 93 && key <= 96 ? i + 1 : from;
            }

            from = from < 0 ? to : from;
        }

        /// <summary>The ranks of the groups of a range of the table's own, by the flags of its head, the groups of each code counted on from those seen.</summary>
        private static int[] Ranks(DxfDimGroups g, int headTo, int from, int to, Dictionary<int, int> seen)
        {
            var head = new DxfDimGroups.Range(g.Sub.From, headTo);
            int looks = g.Whole(93, head, 0);
            int[] lineFlags = { g.Whole(94, head, 0), g.Whole(95, head, 0), g.Whole(96, head, 0) };
            var ranks = new int[to - from];

            for (int i = from; i < to; i++)
            {
                int code = g.List[i].Key;
                seen.TryGetValue(code, out int n);
                seen[code] = n + 1;
                List<int> slots = Slots(code, looks, lineFlags);
                ranks[i - from] = n < slots.Count ? slots[n] : -1;
            }

            return ranks;
        }

        /// <summary>The ranks the groups of a code take after the table's last cell, one after another, by the flags of its head.</summary>
        private static List<int> Slots(int code, int looks, int[] lineFlags)
        {
            var slots = new List<int>();
            int single = Array.IndexOf(new[] { 280, 281, 70, 40, 41 }, code);

            if (single >= 0)
            {
                slots.Add(single);
                return slots;
            }

            if (RowLooks.TryGetValue(code, out int firstBit))
            {
                foreach (int rowKind in KindsInFile)
                {
                    if ((looks & (1 << (firstBit + rowKind))) != 0)
                    {
                        slots.Add(firstBit + rowKind);
                    }
                }
            }

            for (int kind = 0; kind < 3; kind++)
            {
                int line = Array.IndexOf(LineCodes[kind], code);

                foreach (int rowKind in KindsInFile)
                {
                    int bit = rowKind * 6 + line;

                    if (line >= 0 && (lineFlags[kind] & (1 << bit)) != 0)
                    {
                        slots.Add((kind + 1) * 100 + bit);
                    }
                }
            }

            return slots;
        }

        #endregion
    }
}
