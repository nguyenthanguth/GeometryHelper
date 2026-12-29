using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// A table of a DXF file, as AutoCAD's <c>Table</c>: an ACAD_TABLE, its rows and columns, the text, value, kind and look of
    /// each cell, the cells merged, and the anonymous block (<c>*T12</c>) AutoCAD drew it with.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The table of three rows 10, 8 and 8 high and two columns 40 and 30 wide at (300, -100, 0), its title Parts merged across
    /// both columns, has <see cref="NumRows"/> 3, <see cref="NumColumns"/> 2, <see cref="Height"/> 26, <see cref="Width"/> 70,
    /// <see cref="TextString(int, int)"/> of (0, 0) Parts and <see cref="GetMergeRange(int, int)"/> of (0, 1) the range (0, 0)
    /// to (0, 1). Rows and columns count from nought, rows from the top, as AutoCAD counts them.
    /// </para>
    /// <para>
    /// The file holds the cells one after another, row by row, each from its group 171: its kind, flags, merging (173, 175,
    /// 176), the overrides it has of its own (177, or 91 from R2007 on), and its text in groups 3 and 1 in a file before R2007,
    /// or between <c>301 CELL_VALUE</c> and <c>304 ACVALUE_END</c> from R2007 on, its text in 303 and 302. A cell's look AutoCAD takes
    /// from the table style (<see cref="DxfTableStyle"/>): <see cref="Alignment(int, int)"/>, <see cref="TextHeight(int, int)"/>
    /// and the other reads of a cell's look give its own override, null where it has none.
    /// </para>
    /// <para>
    /// <see cref="SetTextString(int, int, string)"/>, <see cref="SetValue(int, int, object)"/>,
    /// <see cref="SetRowHeight(int, double)"/>, <see cref="SetColumnWidth(int, double)"/>, the setters of a cell's look
    /// (<see cref="SetAlignment(int, int, DxfCellAlignment)"/> and the others, each the cell's own override with its flag) and the
    /// rest write the table's data, every other group kept; the block AutoCAD drew the table
    /// with is not drawn anew, as its <c>RecomputeTableBlock</c> would draw it: AutoCAD draws the table anew from its data when
    /// it next updates it, and until then shows the old picture. Moved, turned, mirrored or scaled alike in every direction by
    /// <see cref="DxfEntity.TransformBy(GeoTransform3)"/>, its sizes scaled with it, a table carries its block's entities with it
    /// where it alone names that block; where another entity shares it, as a
    /// copy of the table in its own drawing does, the table moved is first given a copy of the block for itself. A copy added to another drawing keeps the
    /// values its block cells give their blocks' attributes where the block comes with it, as it does to a drawing that has no
    /// block of its name: each pointer to an attribute definition (331) names the copy of that definition, as AutoCAD's deep
    /// clone maps it. Where the drawing has a block of the name, which the cell then shows, a pointer is left out with its
    /// value (300) and the cell's count (179) made to agree, as AutoCAD reads the pairs by that count. <c>WblockCloneObjects</c>,
    /// <c>CloneWithConstraints</c> and <c>Insert</c> give the copy fields of its own (344) and its data links, as AutoCAD
    /// 2021's deep clone does. A copy of <see cref="DxfEntity.Clone"/> appended by itself is given fields of its own as well,
    /// those its original has when it is appended, and no data link.
    /// </para>
    /// <para>
    /// AutoCAD 2021 merges across a table some rows it reads unmerged, the first among them, when it loads a file, and saves
    /// them merged whether the table was edited or not (D33c e05). The first edit of a table while its drawing is open, a
    /// value, a look, a row, a fill or a move, or a change of its own colour, layer, linetype, lineweight, linetype scale,
    /// visibility or transparency as an entity (D33c e02), merges them first, as <see cref="DeleteRows"/> describes, so that
    /// the edit is made on what AutoCAD holds; a table read and not edited is written as it was read.
    /// </para>
    /// </remarks>
    public sealed partial class DxfTable : DxfEntity
    {
        // The groups of AcDbBlockReference and AcDbTable in the order AutoCAD writes them, the table's head.
        private static readonly IReadOnlyList<int> Order = Array.AsReadOnly(
            new[] { 100, 2, 10, 20, 30, 100, 280, 342, 343, 11, 21, 31, 90, 91, 92, 93, 94, 95, 96, 70, 141, 142 }
        );

        private const string RowHeightMessage = "A row's height has to be a finite number above nought.";
        private const string ColumnWidthMessage = "A column's width has to be a finite number above nought.";

        private static readonly GeoPoint3 Origin = new GeoPoint3(0.0, 0.0, 0.0);

        private Layout _layout;
        private byte[] _layoutBytes;
        private int _layoutStart;
        private int _layoutEnd;

        // The cells written into the record's bytes (SpliceCell) since the layout was read, each its place and its groups, in the
        // order they were written, and the record they left: put into the layout when it is next read (Patched).
        private const int MostPending = 128;
        private readonly List<KeyValuePair<int, List<KeyValuePair<int, string>>>> _pending =
            new List<KeyValuePair<int, List<KeyValuePair<int, string>>>>();
        private byte[] _pendingBytes;
        private int _pendingStart;
        private int _pendingEnd;

        // The record the table's lines were last written into by SetLines, whose own groups all stand as the file writes a group
        // (what rewriting every group would leave them as), and where each stands in it: two byte places to a group, its start
        // and the start of the next, from the record's start. Null once the record is another (WrittenRecord, SpliceLines).
        private byte[] _writtenBytes;
        private int _writtenStart;
        private int _writtenEnd;
        private List<int> _writtenPlaces;
        private MarginsRead _styleMargins;

        // Whether the table's style leaves the title and the header out, kept as the margins are.
        private FlagsRead _styleFlags;

        // The normal as it was read of the record of a layout.
        private Layout _normalOf;
        private GeoVector3 _normal;

        // The table of a drawing this one in no file was copied from, whose style gives it what a scaling makes its own.
        private DxfTable _copiedFrom;

        // Set while GetTransformedCopy moves the copy, which leaves its margins as they are.
        private bool _marginsKept;

        // Whether the rows AutoCAD 2021 merges when it loads the file have been merged, at the table's first edit (MergeAsLoaded).
        private bool _mergedAsLoaded;

        // What each cell went through while the drawing is open, by row * columns + column (SessionEmptied, SessionReset and the
        // flags 0x08, 0x10, 0x20 of the looks a reset kept as the table's), the marks following the cells as rows and columns go
        // in and out (Rebuild); null where no cell is marked. Read only for a table of _sessionColumns columns and as many cells
        // as it holds.
        private byte[] _session;
        private int _sessionColumns;

        // A cell emptied in the session, by ResetValue, an empty text, a merge, or put in, which ClearTableStyleOverrides of 0 or
        // 2 keeps of none; and one whose content's looks ResetValue weighed, which ClearTableStyleOverrides of 1 takes away
        // where they are the table's.
        private const byte SessionEmptied = 1;
        private const byte SessionReset = 2;

        // The looks each row keeps of its own while the drawing is open, by row, as AutoCAD 2021 keeps them with the row (its
        // ROWTABLEFORMAT), the table's own looks of a kind being those of its first row of that kind: null for a row that keeps
        // the table's own of its kind, as each row read from the file does; none for a row InsertRows or SetSize put in, and a
        // row put in taking the look of another those that row keeps; the table's own looks of the data, for a row of data that
        // rows put in before the first row of data, or that row taken out, took them from. ClearTableStyleOverrides of 2,
        // RemoveAllOverrides and the cells of columns put in give them; of 0 and 1 they go (D33f a01 to a14, D33g). Read only
        // for a table of as many rows; null where no row keeps looks of its own.
        private List<KeyValuePair<int, string>>[] _rowLooks;

        private DxfTable(DxfItem item)
            : base(item) { }

        #region The table

        /// <summary>Gets the number of rows (group 91 of the table's head), as AutoCAD's <c>NumRows</c>.</summary>
        public int NumRows => Outside().Rows;

        /// <summary>Gets the number of columns (group 92 of the table's head), as AutoCAD's <c>NumColumns</c>.</summary>
        public int NumColumns => Outside().Columns;

        /// <summary>Gets the height of the table, its rows' heights together, as AutoCAD's <c>Height</c>: 26 for rows 10, 8 and 8 high.</summary>
        public double Height
        {
            get
            {
                Layout layout = Outside();
                double sum = 0.0;

                foreach (int at in layout.RowAt)
                {
                    sum += Real(layout.Groups, at);
                }

                return sum;
            }
        }

        /// <summary>Gets the width of the table, its columns' widths together, as AutoCAD's <c>Width</c>: 70 for columns 40 and 30 wide.</summary>
        public double Width
        {
            get
            {
                Layout layout = Outside();
                double sum = 0.0;

                foreach (int at in layout.ColumnAt)
                {
                    sum += Real(layout.Groups, at);
                }

                return sum;
            }
        }

        /// <summary>
        /// Gets the point the table stands at, its top left corner (groups 10, 20, 30), as AutoCAD's <c>Position</c>: in world
        /// coordinates; the origin where the record gives none.
        /// </summary>
        public GeoPoint3 Position
        {
            get
            {
                DxfDimGroups g = Outside().Groups;
                return OcsToWorld(Normal, g.Point(10, g.Base, Origin));
            }
        }

        /// <summary>Gets the direction of the table's rows (groups 11, 21, 31), as AutoCAD's <c>Direction</c>; (1, 0, 0) where the record gives none.</summary>
        public GeoVector3 Direction
        {
            get
            {
                DxfDimGroups g = Outside().Groups;
                GeoPoint3 d = g.Point(11, g.Sub, new GeoPoint3(1.0, 0.0, 0.0));
                return new GeoVector3(d.X, d.Y, d.Z);
            }
        }

        /// <summary>Gets the normal of the plane the table lies in (groups 210, 220, 230), as AutoCAD's <c>Normal</c>; (0, 0, 1) where the record gives none.</summary>
        public GeoVector3 Normal
        {
            get
            {
                // A table gives its 210 rarely, and it is looked for to the record's end: once for a layout.
                Layout layout = Outside();

                if (!ReferenceEquals(layout, _normalOf))
                {
                    _normal = GetNormal();
                    _normalOf = layout;
                }

                return _normal;
            }
        }

        /// <summary>
        /// Gets the anonymous block AutoCAD drew the table with (group 2), as AutoCAD's <c>BlockTableRecord</c> gives its id:
        /// <c>*T12</c>; null where the drawing has no block of its name.
        /// </summary>
        public DxfBlockTableRecord BlockTableRecord
        {
            get
            {
                DxfDimGroups g = Outside().Groups;
                string name = DxfReader.NameOf(g.Text(2, g.Base) ?? string.Empty);
                DxfDatabase database = (IsResident ? Item.File : Item.File.Origin)?.Database;
                return name.Length == 0 || database == null || !database.BlockTable.Has(name)
                    ? null
                    : database.BlockTable[name];
            }
        }

        /// <summary>
        /// Gets the name of the table style (the entry of the dictionary ACAD_TABLESTYLE the table's 342 names), as AutoCAD's
        /// <c>TableStyleName</c>; null where the table names none the drawing has.
        /// </summary>
        public string TableStyleName
        {
            get
            {
                DxfDimGroups g = Outside().Groups;
                string handle = g.Text(342, g.Sub)?.Trim();
                return handle == null || !IsResident ? null : StyleName(Item.File, handle);
            }
        }

        /// <summary>
        /// Gets whether the table leaves its title out (its own 280, after its cells or in its head, as
        /// <see cref="HorizontalCellMargin"/> reads it), as AutoCAD's <c>IsTitleSuppressed</c>, or its table style leaves it
        /// out (<see cref="DxfTableStyle.IsTitleSuppressed"/>), as AutoCAD 2021 reads a table: one of no flag of its own in a
        /// style that leaves the title out was read with its first row the header (<c>_HEADER</c>) and the rest data, and one
        /// of its own <c>280 0</c> the same. False where neither leaves it out.
        /// But a table of a DWG of AutoCAD 2000 to 2007 whose record says its title is shown shows it over such a style, as
        /// AutoCAD 2021 shows it, and a copy of the table does; no DXF holds that, so the drawing read from a DXF of it leaves
        /// it out again, as AutoCAD's own DXF of it does.
        /// </summary>
        /// <value>Set, the table's own flag, none where its style says the same, and the kinds of its rows with it, as AutoCAD 2021
        /// writes them; the block the table is drawn with stays as it is until <see cref="RecomputeTableBlock"/>. Set false on a
        /// table in no drawing, it is shown once added over a style that leaves it out, which a drawing older than R2007 refuses
        /// as the table is added. A DWG of R2007 keeps the title shown over its style, not the header.</value>
        /// <exception cref="InvalidOperationException">Thrown when set on a table that is erased.</exception>
        public bool IsTitleSuppressed
        {
            get => LeftOut(280);
            set => SetSuppressed(280, value);
        }

        /// <summary>
        /// Gets whether the table leaves its header out (its own 281, after its cells or in its head, where AutoCAD 2021 wrote
        /// <c>93 2</c> ... <c>96 0</c>, <c>281 1</c>), as AutoCAD's <c>IsHeaderSuppressed</c>, or its table style leaves it
        /// out (<see cref="DxfTableStyle.IsHeaderSuppressed"/>), as <see cref="IsTitleSuppressed"/> reads the title.
        /// </summary>
        /// <value>Set as <see cref="IsTitleSuppressed"/> is.</value>
        /// <exception cref="InvalidOperationException">Thrown when set on a table that is erased.</exception>
        public bool IsHeaderSuppressed
        {
            get => LeftOut(281);
            set => SetSuppressed(281, value);
        }

        /// <summary>
        /// Gets which way the rows follow one another (its own 70, after its cells or in its head: 0 down, 1 up), as AutoCAD's
        /// <c>FlowDirection</c>: <see cref="DxfFlowDirection.TopToBottom"/> or <see cref="DxfFlowDirection.BottomToTop"/>; where
        /// the table gives none of its own, its table style's, and down where it has no style.
        /// </summary>
        /// <value>Set, the table's own, or none of its own where that is its style's, as AutoCAD 2021 leaves one mirrored
        /// twice. The block the table is drawn with stays as it is until <see cref="RecomputeTableBlock"/>.</value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the direction set is not top to bottom or bottom to top.</exception>
        public DxfFlowDirection FlowDirection
        {
            get =>
                TableWhole(70, ReadStyleFlags()?.Up == true ? 1 : 0) == 1
                    ? DxfFlowDirection.BottomToTop
                    : DxfFlowDirection.TopToBottom;
            set
            {
                if (value != DxfFlowDirection.TopToBottom && value != DxfFlowDirection.BottomToTop)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        "A table runs from the top to the bottom or from the bottom to the top."
                    );
                }

                if (value == FlowDirection)
                {
                    return;
                }

                DxfDimGroups g = Own();
                FlipFlow(g);
                g.Write(Order);
            }
        }

        /// <summary>
        /// Gets the margin left and right of a cell's content (its own 40), as AutoCAD's <c>HorizontalCellMargin</c>; where the
        /// table gives none of its own, its table style's (the style's 40), and where the drawing has no style, that of
        /// AutoCAD's own Standard, 1.5 in a drawing of millimetres and 0.06 in one of inches, as AutoCAD 2021 read a table of
        /// none of its own by its style's margin of 2 as 2 and by its Standard as 1.5 (D28d h10). The library writes the
        /// table's own overrides after its last cell; AutoCAD 2021 writes them in its head, after its flags (93 to 96) and
        /// before its heights, a margin of 3 as <c>93 8</c> ... <c>96 0</c>, <c>40 3.0</c>, <c>141 ...</c> (D28b s3), and both
        /// are read.
        /// </summary>
        /// <value>Set, the table's own, written in its record and in its TABLECONTENT, which AutoCAD reads it from.</value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the margin set is not a finite number of nought or more.</exception>
        /// <exception cref="InvalidOperationException">Thrown when set on a table that is erased.</exception>
        public double HorizontalCellMargin
        {
            get => Margin(40);
            set => SetTableMargin(40, value);
        }

        /// <summary>
        /// Gets the margin above and below a cell's content (its own 41, after its cells or in its head, as
        /// <see cref="HorizontalCellMargin"/> reads it), as AutoCAD's <c>VerticalCellMargin</c>; where the table gives none of
        /// its own, its table style's (the style's 41), else AutoCAD's own Standard's, 1.5 in a drawing of millimetres and 0.06
        /// in one of inches.
        /// </summary>
        /// <value>Set as <see cref="HorizontalCellMargin"/> is.</value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the margin set is not a finite number of nought or more.</exception>
        /// <exception cref="InvalidOperationException">Thrown when set on a table that is erased.</exception>
        public double VerticalCellMargin
        {
            get => Margin(41);
            set => SetTableMargin(41, value);
        }

        /// <summary>Gets the height of a row (the row's group 141), as AutoCAD's <c>RowHeight</c>: 10 for the title row of the table above.</summary>
        /// <param name="row">The row, from nought.</param>
        /// <returns>The height.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the row is not one of the table's.</exception>
        public double RowHeight(int row)
        {
            Layout layout = Outside();
            CheckIndex(row, layout.RowAt.Count, nameof(row), "row");
            return Real(layout.Groups, layout.RowAt[row]);
        }

        /// <summary>Gets the width of a column (the column's group 142), as AutoCAD's <c>ColumnWidth</c>.</summary>
        /// <param name="col">The column, from nought.</param>
        /// <returns>The width.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the column is not one of the table's.</exception>
        public double ColumnWidth(int col)
        {
            Layout layout = Outside();
            CheckIndex(col, layout.ColumnAt.Count, nameof(col), "column");
            return Real(layout.Groups, layout.ColumnAt[col]);
        }

        /// <summary>
        /// Gets what a row is, as AutoCAD's <c>RowType</c> tells it: the first the title and the next the header, each where
        /// the table does not leave it out (<see cref="IsTitleSuppressed"/>, <see cref="IsHeaderSuppressed"/>), the rest data.
        /// A row put in before the title or the header leaves it out, as AutoCAD 2021 writes it (<see cref="InsertRows"/>), so
        /// that the table given a row before its title reads every row as data, as AutoCAD read it (D28d r1); the title or the
        /// header taken out leaves it out too (<see cref="DeleteRows"/>).
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <returns>What it is.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the row is not one of the table's.</exception>
        public DxfRowType RowType(int row)
        {
            CheckIndex(row, NumRows, nameof(row), "row");
            int first = 0;

            if (!IsTitleSuppressed)
            {
                if (row == 0)
                {
                    return DxfRowType.TitleRow;
                }

                first = 1;
            }

            return !IsHeaderSuppressed && row == first ? DxfRowType.HeaderRow : DxfRowType.DataRow;
        }

        #endregion

        #region The cells

        /// <summary>Gets what a cell holds (its group 171), as AutoCAD's <c>CellType</c>.</summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="col">The column, from nought.</param>
        /// <returns>What it holds.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        public DxfTableCellType CellType(int row, int col) => (DxfTableCellType)Cell(row, col).Whole(171, 0);

        /// <summary>
        /// Gets the text of a cell, as AutoCAD's <c>TextString</c>: from R2007 on the text of its value, its pieces (303) and its
        /// last (302) one after another, before R2007 its groups 3 or 2 and 1, each escape of four digits read as the letter it
        /// stands for, as AutoCAD 2021 reads it, <c>B\U+0110</c> giving BĐ, and each multibyte code of a letter of two bytes
        /// (<c>\M+</c>) that letter, and each caret form of a control character as the character, as a TEXT's (<c>^I</c> a tab,
        /// <c>^ </c> a caret); empty for a cell of no text, as a block cell.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="col">The column, from nought.</param>
        /// <returns>The text, with its codes, as <c>\P</c> for a new line.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        public string TextString(int row, int col) => Shown(row, col).Words();

        /// <summary>
        /// Gets the text of a cell as the editor opens it, as AutoCAD 2021's <c>GetTextString(FormatOption.ForEditing)</c>: a
        /// number as it is to 16 figures, its zeros and the places of its format left off, 1.5 for a cell that shows 1.5000,
        /// 0.333333333333333 for a third, 1.000000000000000E+03 for 1000 in powers of ten, 10923/32768 for a third in fractions,
        /// 1'-0 1/2" for 12.5 in feet and inches and 1, 5, 0 for a point; the format's unit is its <c>%lu</c> (6, the
        /// drawing's, follows LUNITS) and a cell of none is in decimals. The thousands, prefix and suffix of a format are left
        /// out. A date is the date alone where it has no time, the time alone where it is on the day of a time (30 December
        /// 1899) and both otherwise, whatever its format: 1/1/2020, 12:30:00 PM, 1/1/2020 12:30:00 PM in the culture of the
        /// machine. Any other cell, a text, a block or one before R2007, gives its <see cref="TextString(int, int)"/>.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="col">The column, from nought.</param>
        /// <returns>The text.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        public string TextStringForEditing(int row, int col)
        {
            CellView cell = Shown(row, col);

            if (cell.ValueFrom < 0 || cell.Whole(171, 1) == (int)DxfTableCellType.BlockCell)
            {
                return TextString(row, col);
            }

            switch (KindOf(cell))
            {
                case DxfDataType.Long:
                    return cell.Value() is int whole
                        ? whole.ToString(CultureInfo.InvariantCulture)
                        : TextString(row, col);
                case DxfDataType.Double:
                    return cell.Value() is double real
                        ? EditingText(real, EditingUnits(cell.InValue(300)))
                        : TextString(row, col);
                case DxfDataType.Point3d:
                    return
                        Numbers.TryRead(cell.InValue(11), out double x)
                        && Numbers.TryRead(cell.InValue(21), out double y)
                        && Numbers.TryRead(cell.InValue(31), out double z)
                        ? DxfTableEditingText.Point(x, y, z)
                        : TextString(row, col);
                case DxfDataType.Date:
                    return DxfTableDate.TryFromBytes(cell.InValue(310), out DateTime date)
                        ? DxfTableDate.Editing(date, CultureInfo.CurrentCulture)
                        : TextString(row, col);
                default:
                    return TextString(row, col);
            }
        }

        /// <summary>Gets the text of a cell as the file holds it, as AutoCAD's <c>TextStringConst</c>: the same as <see cref="TextString(int, int)"/>.</summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="col">The column, from nought.</param>
        /// <returns>The text.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        public string TextStringConst(int row, int col) => TextString(row, col);

        /// <summary>Gets the text of a content of a cell, as AutoCAD's <c>GetTextString(row, column, contentIndex)</c>: a cell of a file holds one content, nought.</summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="column">The column, from nought.</param>
        /// <param name="contentIndex">The content, nought.</param>
        /// <returns>The text.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's, or the content is not nought.</exception>
        public string GetTextString(int row, int column, int contentIndex)
        {
            CheckContent(contentIndex);
            return TextString(row, column);
        }

        /// <summary>
        /// Gets the value of a cell, as AutoCAD's <c>Value</c>: from R2007 on of the kind its value says (90: 1 a long, 2 a
        /// double, 4 a text, 8 a date), an <see cref="int"/>, a <see cref="double"/>, a <see cref="string"/> or a
        /// <see cref="DateTime"/>; before R2007 its text. A text is read as <see cref="TextString(int, int)"/> reads it, its
        /// escapes as letters. A date or a time is the <see cref="DateTime"/> AutoCAD 2021 gave (the console's <c>Value</c>):
        /// 1/1/2020 12:30 the 1st of January 2020 at 12:30, 12:30 alone the 30th of December 1899 at 12:30, to the second.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="col">The column, from nought.</param>
        /// <returns>The value.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        public object Value(int row, int col)
        {
            CellView cell = Shown(row, col);

            // A date or a time is the DateTime AutoCAD 2021's Value gave (D42): 1/1/2020 12:30 the 1st of January 2020 at 12:30,
            // 12:30 alone the 30th of December 1899 at 12:30.
            if (
                cell.ValueFrom >= 0
                && cell.Whole(171, 1) != (int)DxfTableCellType.BlockCell
                && KindOf(cell) == DxfDataType.Date
                && DxfTableDate.TryFromBytes(cell.InValue(310), out DateTime day)
            )
            {
                return day;
            }

            object value = cell.Value();
            return value is string text ? DxfReader.Decode(DxfReader.Carets(text)) : value;
        }

        /// <summary>Gets the value of a content of a cell, as AutoCAD's <c>GetValue(row, column, contentIndex)</c>: of its one content, nought.</summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="column">The column, from nought.</param>
        /// <param name="contentIndex">The content, nought.</param>
        /// <returns>The value, as <see cref="Value(int, int)"/>.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's, or the content is not nought.</exception>
        public object GetValue(int row, int column, int contentIndex)
        {
            CheckContent(contentIndex);
            return Value(row, column);
        }

        /// <summary>Gets whether a cell holds nothing, as AutoCAD's <c>IsEmpty</c>: a text cell of no text.</summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="column">The column, from nought.</param>
        /// <returns>Whether it is empty.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        public bool IsEmpty(int row, int column) =>
            CellType(row, column) != DxfTableCellType.BlockCell && TextString(row, column).Length == 0;

        /// <summary>Gets how many contents a cell holds, as AutoCAD's <c>GetNumberOfContents</c>: 1, nought for an empty one.</summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="column">The column, from nought.</param>
        /// <returns>The count.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        public int GetNumberOfContents(int row, int column) => IsEmpty(row, column) ? 0 : 1;

        /// <summary>
        /// Gets whether a cell is one of a block of cells merged into one, as AutoCAD's <c>IsMergedCell</c>, and that block: the
        /// cell whose 175 and 176 span it, columns and rows, its top left, as <see cref="GetMergeRange(int, int)"/> reads it.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="col">The column, from nought.</param>
        /// <param name="range">The block of cells; the cell alone where it is merged with none.</param>
        /// <returns>Whether it is merged with others.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        public bool IsMergedCell(int row, int col, out DxfCellRange range)
        {
            range = GetMergeRange(row, col);
            return range.TopRow != range.BottomRow || range.LeftColumn != range.RightColumn;
        }

        /// <summary>
        /// Gets the block of merged cells a cell is in, as AutoCAD's <c>GetMergeRange</c>: the title of two columns, (0, 0) to (0,
        /// 1), whose cell <c>range[0, 0]</c> is the table's; the cell alone where it is merged with none. A block is read from the
        /// width and height in cells (175, 176) of its top left cell alone, as AutoCAD 2021 reads it: AutoCAD writes that cell
        /// 173 0 and the others of the block 173 1, and read a 173 of 1 in a cell of no spans as no merge.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="column">The column, from nought.</param>
        /// <returns>The range.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        public DxfCellRange GetMergeRange(int row, int column)
        {
            Layout layout = Outside();
            CheckCell(row, column, layout.Rows, layout.Columns, layout.CellStart.Count);

            SortedDictionary<int, long> all = Spanned();
            int[] owners = SpanOwners(layout.Rows, layout.Columns);

            if (owners != null)
            {
                int owner = owners[row * layout.Columns + column] - 1;

                if (owner < 0)
                {
                    return new DxfCellRange(this, row, column, row, column);
                }

                long span = all[owner];
                int top = owner / layout.Columns;
                int left = owner % layout.Columns;
                return new DxfCellRange(
                    this,
                    top,
                    left,
                    LastOfSpan(top, (int)span, layout.Rows),
                    LastOfSpan(left, (int)(span >> 32), layout.Columns)
                );
            }

            // The cells that span others, in their order: the first whose block reaches the cell asked for is its own.
            foreach (KeyValuePair<int, long> spanned in all)
            {
                int r = spanned.Key / layout.Columns;
                int c = spanned.Key % layout.Columns;

                if (r > row)
                {
                    break;
                }

                if (c <= column)
                {
                    // A stale merge may reach past the table: the block ends at its last row and column.
                    int bottom = LastOfSpan(r, (int)spanned.Value, layout.Rows);
                    int right = LastOfSpan(c, (int)(spanned.Value >> 32), layout.Columns);

                    if (row <= bottom && column <= right)
                    {
                        return new DxfCellRange(this, r, c, bottom, right);
                    }
                }
            }

            return new DxfCellRange(this, row, column, row, column);
        }

        /// <summary>
        /// Gets every block of merged cells of the table once, row by row by the top left cell: each the range
        /// <see cref="GetMergeRange(int, int)"/> gives of its top left. A table of a title over three columns and the cells
        /// (1, 0) and (2, 0) merged gives (0, 0) to (0, 2) and (1, 0) to (2, 0). Empty for a table with no merged cells.
        /// </summary>
        /// <remarks>
        /// The blocks are read once: asking <see cref="GetMergeRange(int, int)"/> of every cell to find them answers each block
        /// as often as it has cells.
        /// </remarks>
        /// <returns>The ranges.</returns>
        public IReadOnlyList<DxfCellRange> GetMergedRanges()
        {
            Layout layout = Outside();
            int rows = layout.Rows;
            int columns = layout.Columns;
            var ranges = new List<DxfCellRange>();

            // The cells some block before reaches: a spanning cell among them is part of that block, as GetMergeRange reads it.
            var reached = new bool[rows * columns];

            foreach (KeyValuePair<int, long> spanned in Spanned())
            {
                int top = spanned.Key / columns;
                int left = spanned.Key % columns;

                if (top >= rows)
                {
                    break;
                }

                bool own = !reached[spanned.Key];
                int bottom = LastOfSpan(top, (int)spanned.Value, rows);
                int right = LastOfSpan(left, (int)(spanned.Value >> 32), columns);

                for (int r = top; r <= bottom; r++)
                {
                    for (int c = left; c <= right; c++)
                    {
                        reached[r * columns + c] = true;
                    }
                }

                if (own && (bottom > top || right > left))
                {
                    ranges.Add(new DxfCellRange(this, top, left, bottom, right));
                }
            }

            return ranges;
        }

        /// <summary>
        /// The last row or column of a span of cells (175, 176) from <paramref name="first"/>: cut at the last of the
        /// <paramref name="count"/> the table has, a span below one being one.
        /// </summary>
        private static int LastOfSpan(int first, int span, int count) =>
            (int)Math.Min(count - 1, first + (long)Math.Max(1, span) - 1);

        /// <summary>Gets where a cell's content stands, as AutoCAD's <c>Alignment</c>: the cell's own (170); null where it has none, its table style's then.</summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="col">The column, from nought.</param>
        /// <returns>The alignment, or null.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        public DxfCellAlignment? Alignment(int row, int col)
        {
            string text = Cell(row, col).Override(170, 0x01);
            return int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
                ? (DxfCellAlignment)value
                : (DxfCellAlignment?)null;
        }

        /// <summary>Gets the height of a cell's text, as AutoCAD's <c>TextHeight</c>: the cell's own (140); null where it has none.</summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="col">The column, from nought.</param>
        /// <returns>The height, or null.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        public double? TextHeight(int row, int col) =>
            Numbers.TryRead(Cell(row, col).Override(140, 0x20), out double value) && Guard.IsFinite(value)
                ? value
                : (double?)null;

        /// <summary>Gets the text style of a cell's text, as AutoCAD's <c>TextStyle</c> gives its id: the cell's own (7, by name); null where it has none, or names one the drawing has not.</summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="col">The column, from nought.</param>
        /// <returns>The style, or null.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        public DxfTextStyleTableRecord TextStyle(int row, int col)
        {
            string name = Cell(row, col).Override(7, 0x10);
            DxfDatabase database = IsResident ? Item.File.Database : null;
            return name == null || database == null || !database.TextStyleTable.Has(DxfReader.NameOf(name))
                ? null
                : database.TextStyleTable[DxfReader.NameOf(name)];
        }

        /// <summary>Gets the colour of a cell's content, as AutoCAD's <c>ContentColor</c>: the cell's own (64, of the index); null where it has none.</summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="col">The column, from nought.</param>
        /// <returns>The colour, or null.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        public DxfColor ContentColor(int row, int col)
        {
            CellView cell = Cell(row, col);
            return ColourFrom(cell.Override(64, 0x08), cell.WithColour(64));
        }

        /// <summary>Gets the colour of a cell's background, as AutoCAD's <c>BackgroundColor</c>: the cell's own (63, of the index); null where it has none.</summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="col">The column, from nought.</param>
        /// <returns>The colour, or null.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        public DxfColor BackgroundColor(int row, int col)
        {
            CellView cell = Cell(row, col);
            return ColourFrom(cell.Override(63, 0x04), cell.WithColour(63));
        }

        /// <summary>
        /// Gets whether a cell's background is left unfilled, as AutoCAD's <c>IsBackgroundColorNone</c>: the cell's own 283, 1
        /// unfilled and 0 filled, as AutoCAD 2021 read a cell of <c>63 3</c>, <c>283 0</c> green and one of <c>283 1</c> unfilled
        /// (D28e v17, v18), where the library read them the other way about; null where it has none.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="col">The column, from nought.</param>
        /// <returns>Whether it is, or null.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        public bool? IsBackgroundColorNone(int row, int col)
        {
            string text = Cell(row, col).Override(283, 0x02);
            return text == null ? (bool?)null : text.Trim() != "0";
        }

        /// <summary>
        /// Gets what a cell holds of its own over its table style, as AutoCAD's <c>CellStyleOverrides</c>: by its flags (177, or
        /// 91 from R2007 on), bit k the override numbered 130 + k as AutoCAD's own enum orders them: its alignment 130 (flag 1),
        /// its fill 131 and 132, its colour 133, its text style 134 and height 135 (flag 0x20), then its borders grouped by what
        /// they hold, the colours of the top, right, bottom and left 136 to 139 (flags 0x40 to 0x200), their lineweights 140 to 143
        /// (0x400 to 0x2000) and whether they are drawn 144 to 147 (0x4000 to 0x20000); the cell of flags 49 holds 130, 134 and
        /// 135, and one of 0x80 the colour of its right border.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="col">The column, from nought.</param>
        /// <returns>The overrides, in the order of their numbers.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        public DxfTableStyleOverride[] CellStyleOverrides(int row, int col)
        {
            int flags = Cell(row, col).Flags ?? 0;
            var found = new List<DxfTableStyleOverride>();

            for (int bit = 0; bit < 18; bit++)
            {
                if ((flags & (1 << bit)) != 0)
                {
                    found.Add((DxfTableStyleOverride)(130 + bit));
                }
            }

            return found.ToArray();
        }

        /// <summary>
        /// Gets the block a block cell draws (its 340), as AutoCAD's <c>BlockTableRecordId(row, col)</c> and
        /// <c>GetBlockTableRecordId</c> give its id; null for a text cell, or a block the drawing has not.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="column">The column, from nought.</param>
        /// <returns>The block, or null.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        public DxfBlockTableRecord GetBlockTableRecord(int row, int column)
        {
            string handle = Cell(row, column).Head(340)?.Trim();
            DxfDatabase database = IsResident ? Item.File.Database : null;

            if (string.IsNullOrEmpty(handle) || database == null)
            {
                return null;
            }

            foreach (DxfBlockTableRecord block in database.BlockTable)
            {
                if (DxfDatabase.SameHandle(block.Handle, handle))
                {
                    return block;
                }
            }

            return null;
        }

        /// <summary>Gets the scale of a block cell's block (its 144), as AutoCAD's <c>BlockScale</c>; 1 where it gives none.</summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="col">The column, from nought.</param>
        /// <returns>The scale.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        public double BlockScale(int row, int col) =>
            Numbers.TryRead(Cell(row, col).Head(144), out double scale) && Guard.IsFinite(scale) ? scale : 1.0;

        /// <summary>Gets the turn of a block cell's block (its 145), as AutoCAD's <c>BlockRotation</c>, in radians; nought where it gives none.</summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="col">The column, from nought.</param>
        /// <returns>The angle.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        public double BlockRotation(int row, int col) =>
            Numbers.TryRead(Cell(row, col).Head(145), out double angle) && Guard.IsFinite(angle) ? angle : 0.0;

        /// <summary>Gets the turn of a cell's content (its 145), as AutoCAD's <c>GetRotation(row, column, contentIndex)</c>, in radians.</summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="column">The column, from nought.</param>
        /// <param name="contentIndex">The content, nought.</param>
        /// <returns>The angle.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's, or the content is not nought.</exception>
        public double GetRotation(int row, int column, int contentIndex)
        {
            CheckContent(contentIndex);
            return BlockRotation(row, column);
        }

        /// <summary>
        /// Gets the value a block cell gives an attribute of its block, as AutoCAD's <c>GetBlockAttributeValue</c>: the 300 after
        /// the 331 that points at the definition, its escapes read as letters as <see cref="TextString(int, int)"/> reads them;
        /// null where the cell gives it none.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="col">The column, from nought.</param>
        /// <param name="attributeDefinition">The definition, an ATTDEF of the cell's block.</param>
        /// <returns>The value, or null.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the definition is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        public string GetBlockAttributeValue(int row, int col, DxfAttributeDefinition attributeDefinition)
        {
            if (attributeDefinition == null)
            {
                throw new ArgumentNullException(nameof(attributeDefinition));
            }

            CellView cell = Cell(row, col);
            string handle = attributeDefinition.Handle;

            for (int i = cell.From; handle != null && i + 1 < cell.To; i++)
            {
                if (
                    cell.Groups.List[i].Key == 331
                    && DxfDatabase.SameHandle(cell.Groups.List[i].Value.Trim(), handle)
                    && cell.Groups.List[i + 1].Key == 300
                )
                {
                    return DxfReader.Decode(cell.Groups.List[i + 1].Value);
                }
            }

            return null;
        }

        /// <summary>Gets the height of the text of a content of a cell, as AutoCAD's <c>GetTextHeight(row, column, contentIndex)</c>: of its one content, nought, as <see cref="TextHeight(int, int)"/>.</summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="column">The column, from nought.</param>
        /// <param name="contentIndex">The content, nought.</param>
        /// <returns>The height, or null where the cell has none of its own.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's, or the content is not nought.</exception>
        public double? GetTextHeight(int row, int column, int contentIndex)
        {
            CheckContent(contentIndex);
            return TextHeight(row, column);
        }

        /// <summary>Gets the colour of a content of a cell, as AutoCAD's <c>GetContentColor(row, column, contentIndex)</c>: of its one content, nought, as <see cref="ContentColor(int, int)"/>.</summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="column">The column, from nought.</param>
        /// <param name="contentIndex">The content, nought.</param>
        /// <returns>The colour, or null where the cell has none of its own.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's, or the content is not nought.</exception>
        public DxfColor GetContentColor(int row, int column, int contentIndex)
        {
            CheckContent(contentIndex);
            return ContentColor(row, column);
        }

        /// <summary>Gets the scale of a content of a cell, as AutoCAD's <c>GetScale(row, column, contentIndex)</c>: of its one content, nought, as <see cref="BlockScale(int, int)"/>.</summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="column">The column, from nought.</param>
        /// <param name="contentIndex">The content, nought.</param>
        /// <returns>The scale.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's, or the content is not nought.</exception>
        public double GetScale(int row, int column, int contentIndex)
        {
            CheckContent(contentIndex);
            return BlockScale(row, column);
        }

        /// <summary>
        /// Gets the box the table fills, as AutoCAD's <c>GeometricExtents</c>: of a table read with the block it is drawn with,
        /// the box of that; of one with none, as one made in code, the box of its grid, from its point along its direction by the
        /// widths of its columns and down (up where its rows flow up) by the heights of its rows, piece by piece where it is
        /// broken. Three rows of 9 and three columns of 30 from (10, 20) reach (10, -7) to (100, 20), as AutoCAD 2021 gives it.
        /// The heights are those the table holds: AutoCAD, drawing a table anew, makes a row too low for its words taller, so
        /// that its box then reaches further, as a title row of 9 it draws 11 high.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the table has no block to measure and no rows or columns of a size.</exception>
        public override GeoAabb3 GeometricExtents
        {
            get
            {
                if (GetGeometry().Count > 0)
                {
                    return base.GeometricExtents;
                }

                Layout layout = Read();
                double width = 0.0;

                for (int c = 0; c < layout.ColumnAt.Count; c++)
                {
                    width += Real(layout.Groups, layout.ColumnAt[c]);
                }

                GeoVector3 along = DxfOcsTransform.Normalized(Direction);
                GeoVector3 down = DxfOcsTransform.Normalized(
                    Normal.CrossProduct(along).Multiply(FlowDirection == DxfFlowDirection.BottomToTop ? 1.0 : -1.0)
                );

                // The title and header rows a later piece repeats stand above the rows of every piece.
                IReadOnlyList<DxfTableBreakPiece> pieces = GetBreakPieces();
                double labels = 0.0;

                for (int r = 0; pieces.Count > 0 && r < pieces[0].FirstRow && r < layout.RowAt.Count; r++)
                {
                    labels += Real(layout.Groups, layout.RowAt[r]);
                }

                var corners = new List<GeoPoint3>();

                foreach (DxfTableBreakPiece piece in pieces)
                {
                    double height = labels;

                    for (int r = piece.FirstRow; r <= piece.LastRow && r < layout.RowAt.Count; r++)
                    {
                        height += Real(layout.Groups, layout.RowAt[r]);
                    }

                    GeoPoint3 origin = Position.Add(piece.Offset);
                    corners.Add(origin);
                    corners.Add(origin.Add(along.Multiply(width)));
                    corners.Add(origin.Add(down.Multiply(height)));
                    corners.Add(origin.Add(along.Multiply(width)).Add(down.Multiply(height)));
                }

                if (!(width > 0.0) || corners.Count == 0)
                {
                    return base.GeometricExtents;
                }

                return new GeoAabb3(
                    new GeoPoint3(corners.Min(p => p.X), corners.Min(p => p.Y), corners.Min(p => p.Z)),
                    new GeoPoint3(corners.Max(p => p.X), corners.Max(p => p.Y), corners.Max(p => p.Z))
                );
            }
        }

        /// <summary>
        /// Gets the corners of a cell, as AutoCAD's <c>GetCellExtents</c> gives them: from the table's point along its direction
        /// by the widths of the columns before it, and down (up where its rows flow up) by the heights of the rows before it, in
        /// the plane of its normal; the cell (1, 1) of columns 40 and 30 wide and rows 10 and 8 high from (300, -100, 0) is
        /// (340, -110, 0), (370, -110, 0), (370, -118, 0) and (340, -118, 0).
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="col">The column, from nought.</param>
        /// <param name="isOuterCell">Whether the corners are those of the block of merged cells it is in, as <see cref="GetMergeRange(int, int)"/> gives it.</param>
        /// <returns>The four corners, the top left first, then about the cell.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        public IReadOnlyList<GeoPoint3> GetCellExtents(int row, int col, bool isOuterCell)
        {
            Layout layout = Read();
            layout.CellOf(row, col);
            DxfCellRange range = isOuterCell ? GetMergeRange(row, col) : new DxfCellRange(row, col, row, col);
            double left = 0.0,
                right = 0.0,
                top = 0.0,
                bottom = 0.0;

            for (int c = 0; c <= range.RightColumn && c < layout.ColumnAt.Count; c++)
            {
                double width = Real(layout.Groups, layout.ColumnAt[c]);
                left += c < range.LeftColumn ? width : 0.0;
                right += width;
            }

            for (int r = 0; r <= range.BottomRow && r < layout.RowAt.Count; r++)
            {
                double height = Real(layout.Groups, layout.RowAt[r]);
                top += r < range.TopRow ? height : 0.0;
                bottom += height;
            }

            GeoVector3 along = DxfOcsTransform.Normalized(Direction);
            GeoVector3 down = Normal
                .CrossProduct(along)
                .Multiply(FlowDirection == DxfFlowDirection.BottomToTop ? 1.0 : -1.0);
            GeoPoint3 origin = Position.Add(ShiftOfRow(layout, range.TopRow, DxfOcsTransform.Normalized(down)));
            GeoPoint3 Corner(double x, double y) => origin.Add(along.Multiply(x)).Add(down.Multiply(y));
            return new[] { Corner(left, top), Corner(right, top), Corner(right, bottom), Corner(left, bottom) };
        }

        /// <summary>
        /// Gets or sets the table style of the table (its 342), as AutoCAD's <c>TableStyle</c> gives its id: the TABLESTYLE object
        /// of the dictionary ACAD_TABLESTYLE, a <see cref="DxfTableStyle"/>; null where the table names none the drawing has.
        /// </summary>
        /// <value>Set, a table style of the table's drawing, its handle written in the 342; the block the table is drawn with is
        /// not drawn anew (<see cref="RecomputeTableBlock"/>).</value>
        /// <exception cref="ArgumentNullException">Thrown when the style set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the style set is not a <see cref="DxfTableStyle"/> of the table's drawing.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the table is in no drawing, or is erased.</exception>
        public DxfDBObject TableStyle
        {
            get
            {
                DxfDimGroups g = Outside().Groups;
                string handle = g.Text(342, g.Sub)?.Trim();
                DxfItem style = handle == null || !IsResident ? null : Item.File.ObjectItem(handle);
                return style == null ? null : OfObject(style);
            }
            set
            {
                if (value == null)
                {
                    throw new ArgumentNullException(nameof(value));
                }

                CheckEditable();

                if (!IsResident)
                {
                    throw new InvalidOperationException(
                        "The table is in no drawing to take a table style of: add it to one first."
                    );
                }

                if (
                    !(value is DxfTableStyle)
                    || !value.IsResident
                    || value.IsErased
                    || !ReferenceEquals(value.Item.File, Item.File)
                )
                {
                    throw new ArgumentException(
                        "A table takes a table style of its own drawing: " + value + " is not one.",
                        nameof(value)
                    );
                }

                MergeAsLoaded();
                DxfDimGroups g = Own();
                g.Set(342, value.Handle, g.Sub, Order);
                g.Write(Order);
            }
        }

        #endregion

        #region Editing

        /// <summary>Sets the scale of a block cell's block (its 144), as AutoCAD's <c>SetBlockScale</c>; the block AutoCAD drew the table with is not drawn anew.</summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="col">The column, from nought.</param>
        /// <param name="scale">The scale, a finite number above nought.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's, or the scale is not a finite number above nought.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the cell is not a block cell, or the table is erased.</exception>
        public void SetBlockScale(int row, int col, double scale)
        {
            SetBlockValue(row, col, 144, scale, 1.0, () =>
                Guard.Positive(scale, nameof(scale), "A block's scale has to be a finite number above nought.")
            );
        }

        /// <summary>Sets the turn of a block cell's block (its 145), as AutoCAD's <c>SetBlockRotation</c>, in radians; the block AutoCAD drew the table with is not drawn anew.</summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="col">The column, from nought.</param>
        /// <param name="rotationalAngle">The angle, in radians.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's, or the angle is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the cell is not a block cell, or the table is erased.</exception>
        public void SetBlockRotation(int row, int col, double rotationalAngle)
        {
            SetBlockValue(row, col, 145, rotationalAngle, 0.0, () =>
                Guard.Finite(rotationalAngle, nameof(rotationalAngle), "An angle has to be a finite number.")
            );
        }

        /// <summary>
        /// Sets the value a block cell gives an attribute of its block, as AutoCAD's <c>SetBlockAttributeValue</c>: the 300 after
        /// the 331 that points at the definition; the block AutoCAD drew the table with is not drawn anew.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="col">The column, from nought.</param>
        /// <param name="attributeDefinition">The definition, an ATTDEF of the cell's block that the cell gives a value.</param>
        /// <param name="value">The value.</param>
        /// <exception cref="ArgumentNullException">Thrown when the definition or the value is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        /// <exception cref="ArgumentException">Thrown when the cell gives the definition no value, or the value has a line break.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the table is erased.</exception>
        public void SetBlockAttributeValue(int row, int col, DxfAttributeDefinition attributeDefinition, string value)
        {
            if (attributeDefinition == null)
            {
                throw new ArgumentNullException(nameof(attributeDefinition));
            }

            if (value == null)
            {
                throw new ArgumentNullException(nameof(value));
            }

            if (value.IndexOf('\n') >= 0 || value.IndexOf('\r') >= 0)
            {
                throw new ArgumentException("A value is written on one line.", nameof(value));
            }

            CellView cell = CellToEdit(row, col);
            string handle = attributeDefinition.Handle;

            for (int i = cell.From; handle != null && i + 1 < cell.To; i++)
            {
                if (
                    cell.Groups.List[i].Key == 331
                    && DxfDatabase.SameHandle(cell.Groups.List[i].Value.Trim(), handle)
                    && cell.Groups.List[i + 1].Key == 300
                )
                {
                    if (!string.Equals(cell.Groups.List[i + 1].Value, value, StringComparison.Ordinal))
                    {
                        CheckEditable();
                        cell.Groups.List[i + 1] = new KeyValuePair<int, string>(300, value);
                        cell.Groups.Write(Order);
                    }

                    return;
                }
            }

            throw new ArgumentException(
                "The cell ("
                    + row.ToString(CultureInfo.InvariantCulture)
                    + ", "
                    + col.ToString(CultureInfo.InvariantCulture)
                    + ") gives the attribute "
                    + attributeDefinition.Tag
                    + " no value.",
                nameof(attributeDefinition)
            );
        }

        /// <summary>Writes a number of a block cell's head in place, nothing where it is the one read, <paramref name="absent"/> where the cell gives none.</summary>
        private void SetBlockValue(int row, int col, int code, double value, double absent, Action check)
        {
            CellView cell = CellToEdit(row, col);

            if (cell.Whole(171, 1) != (int)DxfTableCellType.BlockCell)
            {
                throw new InvalidOperationException(
                    "The cell ("
                        + row.ToString(CultureInfo.InvariantCulture)
                        + ", "
                        + col.ToString(CultureInfo.InvariantCulture)
                        + ") holds a text, not a block."
                );
            }

            // The value the cell has changes nothing, whatever the file holds; another is checked before it is written.
            double now = Numbers.TryRead(cell.Head(code), out double read) && Guard.IsFinite(read) ? read : absent;

            if (Same(value, now))
            {
                return;
            }

            check();
            CheckEditable();
            int end = cell.ValueFrom >= 0 ? cell.ValueFrom : cell.To;
            int at = -1;

            for (int i = cell.From; i < end && at < 0; i++)
            {
                at = cell.Groups.List[i].Key == code ? i : -1;
            }

            string text = AsReal(value);

            if (at >= 0)
            {
                cell.Groups.List[at] = new KeyValuePair<int, string>(code, text);
            }
            else
            {
                // Before the block's handle (340), the scale after it, as AutoCAD writes them.
                int handle = -1;

                for (int i = cell.From; i < end && handle < 0; i++)
                {
                    handle = cell.Groups.List[i].Key == 340 ? i : -1;
                }

                cell.Groups.Insert(
                    code == 145 ? (handle >= 0 ? handle : end) : (handle >= 0 ? handle + 1 : end),
                    new KeyValuePair<int, string>(code, text)
                );
            }

            cell.Groups.Write(Order);
        }

        /// <summary>
        /// Sets the text of a cell, as AutoCAD's <c>SetTextString</c>: before R2007 its groups written anew, as AutoCAD 2021
        /// writes them, the text in pieces of 250 letters in groups 3, the last in 1, a letter the file's code page lacks
        /// written as its escape within its piece and an escape given counted as its one letter, so that 300 D with stroke,
        /// given as letters or as escapes, are a 3 of 250 escapes and a 1 of 50 (AutoCAD reads a cell in groups 2 as empty, and
        /// the escapes of each piece alone); from R2007 on its value written as a text (90 of 4), in pieces of 2 and a last 1, and
        /// its text in pieces of 303 and a last 302, the value's flags (93) made 6 where they had the flag 1 of no value, which
        /// AutoCAD 2021 reads as none whatever the text (a block cell made a text cell and given M16 read empty), and the cell
        /// given the flag of its kind of value (91 262144) where it has it not, as AutoCAD 2021 gave a cell reset (D33e w10).
        /// An empty text
        /// is, from R2007 on, the value of none <see cref="ResetValue"/> leaves, as AutoCAD 2021 wrote it (93 7, 90 0, the flag
        /// 0x40000 taken out, D33c r09, D33d s01 to s10), the looks of the content gone with it as there, whatever the cell held:
        /// B-12, 1.5 or the empty text of the title's hidden cell given an empty text are of no value. A pointer to a
        /// field (344) is taken out, the text being the cell's own now, and the field erased with its children where the table
        /// owns it and nothing else of the file points at it, a copy of the table among them. The words the cell has, as they
        /// are written or as they read, change nothing. A caret and a control character are written in their caret form, as
        /// AutoCAD writes them: <c>x^2 a</c> and a tab as <c>x^ 2 a^I</c>. The block AutoCAD drew the table with is not drawn anew.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="col">The column, from nought.</param>
        /// <param name="value">The text, with its codes, as <c>\P</c> for a new line; a line break is kept, as AutoCAD 2021 keeps it,
        /// written <c>^J</c> or <c>^M</c> in the file.</param>
        /// <exception cref="ArgumentNullException">Thrown when the text is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the cell is a block cell, or the table is erased.</exception>
        public void SetTextString(int row, int col, string value)
        {
            if (value == null)
            {
                throw new ArgumentNullException(nameof(value));
            }

            CellView cell = CellToEdit(row, col);

            if (cell.Whole(171, 1) == (int)DxfTableCellType.BlockCell)
            {
                throw new InvalidOperationException(
                    "The cell ("
                        + row.ToString(CultureInfo.InvariantCulture)
                        + ", "
                        + col.ToString(CultureInfo.InvariantCulture)
                        + ") holds a block, not a text."
                );
            }

            // From R2007 on an empty text is the value of none ResetValue leaves, as AutoCAD 2021 wrote it (D33c r09, D33d s01 to s10).
            if (value.Length == 0 && cell.ValueFrom >= 0)
            {
                ResetValue(row, col);
                return;
            }

            if (cell.Holds(value) && cell.Head(344) == null)
            {
                return;
            }

            CheckEditable();
            string field = cell.Head(344);
            Typed(cell);
            cell.SetText(DxfReader.InCaretForm(value));
            cell.Groups.Write(Order);
            EraseFields(new[] { field });
        }

        /// <summary>Sets the text of a content of a cell, as AutoCAD's <c>SetTextString(row, column, contentIndex, text)</c>: of its one content, nought, as <see cref="SetTextString(int, int, string)"/>.</summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="column">The column, from nought.</param>
        /// <param name="contentIndex">The content, nought.</param>
        /// <param name="text">The text.</param>
        /// <exception cref="ArgumentNullException">Thrown when the text is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's, or the content is not nought.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the cell is a block cell, or the table is erased.</exception>
        public void SetTextString(int row, int column, int contentIndex, string text)
        {
            CheckContent(contentIndex);
            SetTextString(row, column, text);
        }

        /// <summary>Sets the height of a row (its 141), as AutoCAD's <c>SetRowHeight</c>; the block AutoCAD drew the table with is not drawn anew.</summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="height">The height, above nought.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the row is not one of the table's, or the height is not a finite number above nought.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the table is erased.</exception>
        public void SetRowHeight(int row, double height)
        {
            if (SetSizesAlone(false, row, height, nameof(height), RowHeightMessage))
            {
                return;
            }

            Layout layout = ReadToWrite();
            CheckIndex(row, layout.RowAt.Count, nameof(row), "row");
            SetSizes(layout, new[] { layout.RowAt[row] }, height, nameof(height), RowHeightMessage);
        }

        /// <summary>Sets the height of every row, as AutoCAD's <c>SetRowHeight(height)</c>.</summary>
        /// <param name="height">The height, above nought.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the height is not a finite number above nought.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the table is erased.</exception>
        public void SetRowHeight(double height)
        {
            if (SetSizesAlone(false, null, height, nameof(height), RowHeightMessage))
            {
                return;
            }

            Layout layout = ReadToWrite();
            SetSizes(layout, layout.RowAt, height, nameof(height), RowHeightMessage);
        }

        /// <summary>Sets the width of a column (its 142), as AutoCAD's <c>SetColumnWidth</c>; the block AutoCAD drew the table with is not drawn anew.</summary>
        /// <param name="col">The column, from nought.</param>
        /// <param name="width">The width, above nought.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the column is not one of the table's, or the width is not a finite number above nought.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the table is erased.</exception>
        public void SetColumnWidth(int col, double width)
        {
            if (SetSizesAlone(true, col, width, nameof(width), ColumnWidthMessage))
            {
                return;
            }

            Layout layout = ReadToWrite();
            CheckIndex(col, layout.ColumnAt.Count, nameof(col), "column");
            SetSizes(layout, new[] { layout.ColumnAt[col] }, width, nameof(width), ColumnWidthMessage);
        }

        /// <summary>Sets the width of every column, as AutoCAD's <c>SetColumnWidth(width)</c>.</summary>
        /// <param name="width">The width, above nought.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the width is not a finite number above nought.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the table is erased.</exception>
        public void SetColumnWidth(double width)
        {
            if (SetSizesAlone(true, null, width, nameof(width), ColumnWidthMessage))
            {
                return;
            }

            Layout layout = ReadToWrite();
            SetSizes(layout, layout.ColumnAt, width, nameof(width), ColumnWidthMessage);
        }

        /// <summary>
        /// Moves, turns, scales or mirrors the table, as AutoCAD's <c>TransformBy</c> carries one: its point moved, its direction
        /// and normal turned, and the entities of the block AutoCAD drew it with carried by the same transformation, seen from the
        /// system of its normal, as the block is placed at the table's point, where the table is the one entity of the drawing
        /// that names the block; a block another entity names too, as a copy of the table in its own drawing, is left as drawn,
        /// for AutoCAD to draw anew. The record is written once, the rows AutoCAD merges on load merged first where this is the
        /// table's first edit (D33c e01), as <see cref="DeleteRows"/> merges them.
        /// </summary>
        /// <remarks>
        /// A scale alike in every direction scales what the table holds of its own sizes: the heights of its rows, the widths of
        /// its columns, its cell margins and those of its cells, and the text heights and block scales it and its cells override;
        /// and each cell that has no text height of its own is given the height of its kind of row, the table's own or its table
        /// style's, scaled, as AutoCAD keeps it. A table that has no margins or no heights of its kinds of rows of its own takes
        /// those of its style, scaled, as its own, as AutoCAD 2021's <c>SCALE</c> and <c>TransformBy</c> leave it: a table of
        /// rows 10, 8 and 8 high scaled by 2 has rows 20, 16 and 16 high, and, of AutoCAD's Standard of millimetres, margins of
        /// 3 for 1.5, the cells of its title 12 high and the others 9. <see cref="DxfEntity.GetTransformedCopy(GeoTransform3)"/>
        /// leaves the margins as they were, as AutoCAD 2021's does. A mirror leaves the table readable, as AutoCAD 2021's
        /// <c>TransformBy</c> leaves it: its normal the mirror's image of the normal, not turned round, its direction the image
        /// of its direction reversed, and its point the image of the far end of its top edge, so that it fills the box the
        /// mirror makes of it, its first column still first along its direction. The table at (300, -100, 0), 70 wide, mirrored
        /// in the plane x = 280 stands at (190, -100, 0), its normal (0, 0, 1) and its direction (1, 0, 0), as AutoCAD's does.
        /// </remarks>
        /// <param name="transform">The transformation: one that scales alike in every direction, if it scales, as a move, a turn,
        /// a mirror and a scale.</param>
        /// <exception cref="ArgumentNullException">Thrown when the transformation is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the transformation shears, scales unlike along its axes or flattens,
        /// which would make the table's cells other than the rectangles AutoCAD lays it out in.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the table is erased.</exception>
        private protected override void TransformEntity(GeoTransform3 transform)
        {
            if (transform == null)
            {
                throw new ArgumentNullException(nameof(transform));
            }

            if (DxfOcsTransform.IsIdentity(transform))
            {
                return;
            }

            GeoVector3 x = transform.Transform(new GeoVector3(1.0, 0.0, 0.0));
            GeoVector3 y = transform.Transform(new GeoVector3(0.0, 1.0, 0.0));
            GeoVector3 z = transform.Transform(new GeoVector3(0.0, 0.0, 1.0));
            double scale = x.Length;
            double slack = 1E-9 * scale;

            if (
                !(scale > 0.0)
                || double.IsInfinity(scale)
                || Math.Abs(y.Length - scale) > slack
                || Math.Abs(z.Length - scale) > slack
                || Math.Abs(x.DotProduct(y)) > slack * scale
                || Math.Abs(x.DotProduct(z)) > slack * scale
                || Math.Abs(y.DotProduct(z)) > slack * scale
            )
            {
                throw new ArgumentException(
                    "A table is moved, turned, mirrored and scaled alike in every direction only: a shear or a scale unlike along its axes would make its cells other than the rectangles AutoCAD lays it out in.",
                    nameof(transform)
                );
            }

            CheckEditable();
            MergeAsLoaded();
            bool mirrored = x.CrossProduct(y).DotProduct(z) < 0.0;
            bool scaled = Math.Abs(scale - 1.0) > 1E-9;
            GeoVector3 normal = Normal;
            GeoVector3 turnedNormal = DxfOcsTransform.Normalized(transform.Transform(normal));
            GeoVector3 along = Direction;
            GeoPoint3 position = transform.Transform(Position);
            GeoVector3 direction = transform.Transform(along);
            direction = scaled ? direction.Divide(scale) : direction;

            GeoTransform3 linear = transform;

            // Mirrored, the table whose direction's image still reads left to right or upwards, seen from the tip of its normal,
            // stands at the image of its point along that image, its rows running the other way (its flow turned over), as
            // AutoCAD 2021's TransformBy leaves one mirrored in a level line or one at 45 degrees. Any other is the one a turn
            // puts in the box the mirror makes of it, as AutoCAD keeps it readable: its direction reversed from the image, its
            // point the image of the far end of its top edge.
            GeoPoint3 seen = WorldToOcs(turnedNormal, new GeoPoint3(direction.X, direction.Y, direction.Z));
            double eps = Tolerance.Default.EqualVector * direction.Length;
            bool flipFlow = mirrored && (seen.X > eps || (Math.Abs(seen.X) <= eps && seen.Y > 0.0));

            if (mirrored && !flipFlow)
            {
                double width = 0.0;

                for (int col = 0; col < NumColumns; col++)
                {
                    width += ColumnWidth(col);
                }

                GeoVector3 unit = along.Divide(along.Length);
                position = transform.Transform(Position + unit.Multiply(width));
                direction = new GeoVector3(-direction.X, -direction.Y, -direction.Z);

                // The flip of the table across its own column of rows, before the mirror: the turn the block is carried by.
                var flip = new GeoTransform3(
                    new double[,]
                    {
                        { 1.0 - 2.0 * unit.X * unit.X, -2.0 * unit.X * unit.Y, -2.0 * unit.X * unit.Z, 0.0 },
                        { -2.0 * unit.Y * unit.X, 1.0 - 2.0 * unit.Y * unit.Y, -2.0 * unit.Y * unit.Z, 0.0 },
                        { -2.0 * unit.Z * unit.X, -2.0 * unit.Z * unit.Y, 1.0 - 2.0 * unit.Z * unit.Z, 0.0 },
                        { 0.0, 0.0, 0.0, 1.0 },
                    }
                );
                linear = transform * flip;
            }

            DxfDimGroups g = Own();

            // The sizes first, each in its place, before a point is written where the record had none. The margins are read
            // before: those of the style are not of the record.
            if (scaled)
            {
                double[] margins = _marginsKept ? null : EffectiveMargins();
                var layout = new Layout(g);
                ScaleSizes(layout, scale, !_marginsKept);
                OwnScaledSizes(layout, ScaleStyleHeights(layout, scale), margins, scale);

                if (!_marginsKept)
                {
                    ScaleContentMargins(scale, margins);
                }
            }

            if (flipFlow)
            {
                FlipFlow(g);
            }

            g.SetPoint(10, WorldToOcs(turnedNormal, position), g.Base, Order, Origin);
            g.SetPoint(
                11,
                new GeoPoint3(direction.X, direction.Y, direction.Z),
                g.Sub,
                Order,
                new GeoPoint3(1.0, 0.0, 0.0)
            );

            foreach (KeyValuePair<int, string> group in NormalGroups(turnedNormal))
            {
                g.Set(group.Key, group.Value, g.Base, new[] { 100, 2, 10, 20, 30, 210, 220, 230 });
            }

            g.Write(Order);
            TransformBreaks(mirrored ? null : linear, scale);
            DxfBlockTableRecord block = IsResident ? BlockTableRecord : null;

            if (block == null)
            {
                return;
            }

            // The block's entities stand in the system of the table's normal, placed at its point: turned by the transformation
            // seen from that system, without its move, which the point carries.
            var turn = new GeoTransform3(
                new double[,]
                {
                    { linear[0, 0], linear[0, 1], linear[0, 2], 0.0 },
                    { linear[1, 0], linear[1, 1], linear[1, 2], 0.0 },
                    { linear[2, 0], linear[2, 1], linear[2, 2], 0.0 },
                    { 0.0, 0.0, 0.0, 1.0 },
                }
            );

            turn = DxfDimension.Frame(turnedNormal, true) * turn * DxfDimension.Frame(normal, false);

            // A block another table draws by too is left to it: this one is given a copy of its own to turn. Where the move
            // alone changes, the block's entities do not, and it stays shared, as a copy of a table in its drawing shares it.
            if (!NamesAlone(block.Name))
            {
                if (turn.IsIdentity(Tolerance.Default))
                {
                    return;
                }

                block = DxfFile.CopyOfPicture(Item.File.Database, block, "*T");
                DxfDimGroups own = Own();
                own.Set(2, block.Name, own.Base, Order);
                own.Set(343, block.Handle, Head(own), Order);
                own.Write(Order);
            }

            foreach (DxfEntity entity in block)
            {
                try
                {
                    entity.TransformBy(turn);
                }
                catch (Exception e) when (e is NotSupportedException || e is ArgumentException)
                {
                    GeometryHelperLog.Debug(
                        "DxfTable: an entity of the block "
                            + block.Name
                            + " could not be turned with the table: "
                            + e.Message
                    );
                }
            }
        }

        /// <summary>A copy moved by <see cref="DxfEntity.GetTransformedCopy(GeoTransform3)"/> keeps its margins, as AutoCAD 2021's does.</summary>
        private protected override void MoveCopy(GeoTransform3 transform)
        {
            _marginsKept = true;

            try
            {
                TransformBy(transform);
            }
            finally
            {
                _marginsKept = false;
            }
        }

        /// <summary>A copy in no file remembers the table of a drawing it came from, for the looks its style gives it.</summary>
        private protected override void Copied(DxfEntity original)
        {
            var source = (DxfTable)original;
            _copiedBreaks = source.IsResident && !source.MayBeBroken() ? null : source.ReadBreaks()?.OfCopy();
            _copiedFrom = source.IsResident ? source : source._copiedFrom;
            _copiedData = source.IsResident ? source.HeldCellData() : source._copiedData?.ToList();
        }

        // The fields the cells of a copy named as it was appended, records of the drawing of the table it was copied from, of
        // which it is given its own once it is in a drawing.
        private List<(int Row, int Column, string Handle)> _clonedFields;

        /// <summary>Set on a copy whose caller copies the fields of its cells itself, as <c>WblockCloneObjects</c> does.</summary>
        internal bool FieldsComeWithCaller { get; set; }

        /// <summary>The table whose style gives this one its looks: itself in a drawing, else the one it was copied from; null where neither is in a drawing.</summary>
        private DxfTable Styled =>
            IsResident ? this
            : _copiedFrom != null && _copiedFrom.IsResident && !_copiedFrom.IsErased ? _copiedFrom
            : null;

        /// <summary>
        /// The margins of the table, left and right and above and below: its own, else those its style gives; NaN for one of its
        /// style where there is no drawing to read it from.
        /// </summary>
        private double[] EffectiveMargins()
        {
            double[] margins = { TableReal(40, double.NaN), TableReal(41, double.NaN) };
            DxfTable styled = Styled;

            for (int i = 0; i < 2; i++)
            {
                if (!(margins[i] >= 0.0))
                {
                    margins[i] = styled == null ? double.NaN : styled.StyleMargins()[i];
                }
            }

            return margins;
        }

        /// <summary>
        /// Gives the head of a scaled table the margins (40, 41, the bits 8 and 16 of 93) and the text heights of its kinds of
        /// rows (140, the bits from 20 on) it has none of there, scaled, after its flags, where AutoCAD 2021 writes and reads
        /// them: its <c>SCALE</c> of a table of a style of margins 1.5 by 2 left it with <c>93 7340056</c>, <c>40 3.0</c>,
        /// <c>41 3.0</c> and three 140. One the table holds after its last cell, which AutoCAD does not read there, is given
        /// to the head too.
        /// </summary>
        private void OwnScaledSizes(Layout layout, double[] heights, double[] margins, double scale)
        {
            DxfDimGroups g = layout.Groups;
            int headTo = layout.CellStart.Count > 0 ? layout.CellStart[0] : layout.CellsEnd;
            var wanted = new List<KeyValuePair<int, int>>();
            var values = new List<double>();

            for (int i = 0; margins != null && i < 2; i++)
            {
                if (!double.IsNaN(margins[i]))
                {
                    wanted.Add(new KeyValuePair<int, int>(40 + i, 3 + i));
                    values.Add(margins[i] * scale);
                }
            }

            foreach (int rowKind in KindsInFile)
            {
                if (heights != null && !double.IsNaN(heights[rowKind]))
                {
                    wanted.Add(new KeyValuePair<int, int>(140, RowLooks[140] + rowKind));
                    values.Add(heights[rowKind]);
                }
            }

            // Each a code and its rank in the head, which is its bit of 93 too.
            for (int i = 0; i < wanted.Count; i++)
            {
                int code = wanted[i].Key;
                int rank = wanted[i].Value;
                int[] held = HeadRanks(g, headTo, out int from, out int to);

                if (Array.IndexOf(held, rank) >= 0)
                {
                    continue;
                }

                g.Insert(
                    PlaceOf(g, held, from, to, code, rank),
                    new KeyValuePair<int, string>(code, AsReal(values[i]))
                );
                headTo++;
                var head = new DxfDimGroups.Range(g.Sub.From, headTo);
                bool had = g.Find(93, head) >= 0;
                g.Set(93, (g.Whole(93, head, 0) | (1 << rank)).ToString(CultureInfo.InvariantCulture), head, Order);
                headTo += had ? 0 : 1;
            }
        }

        /// <summary>
        /// Scales the sizes the table holds of its own, each in its place: its rows' heights (141) and columns' widths (142); each
        /// cell's text height (140) and block scale (144) outside its value; and its cell margins (40, 41), where asked, and text
        /// heights (140) after its last cell, or in its head after its flags, where AutoCAD 2021 writes them.
        /// </summary>
        private static void ScaleSizes(Layout layout, double scale, bool margins)
        {
            List<KeyValuePair<int, string>> list = layout.Groups.List;
            var places = new List<int>(layout.RowAt);
            places.AddRange(layout.ColumnAt);

            for (int k = 0; k < layout.CellStart.Count; k++)
            {
                int to = k + 1 < layout.CellStart.Count ? layout.CellStart[k + 1] : layout.CellsEnd;
                bool value = false;

                for (int i = layout.CellStart[k] + 1; i < to; i++)
                {
                    int code = list[i].Key;
                    value =
                        code == 301 && list[i].Value.Trim() == "CELL_VALUE" ? true
                        : code == 304 ? false
                        : value;

                    if (!value && (code == 140 || code == 144))
                    {
                        places.Add(i);
                    }
                }
            }

            int own = layout.CellStart.Count > 0 ? layout.CellsEnd : list.Count;
            HeadOwn(
                layout.Groups,
                layout.CellStart.Count > 0 ? layout.CellStart[0] : layout.CellsEnd,
                out int ownFrom,
                out int ownTo
            );

            for (int i = ownFrom; i < ownTo; i++)
            {
                int code = list[i].Key;

                if (code == 140 || (margins && (code == 40 || code == 41)))
                {
                    places.Add(i);
                }
            }

            for (int i = own; i < layout.Groups.Sub.To; i++)
            {
                int code = list[i].Key;

                if (code == 140 || (margins && (code == 40 || code == 41)))
                {
                    places.Add(i);
                }
            }

            foreach (int at in places)
            {
                if (Numbers.TryRead(list[at].Value, out double size) && Guard.IsFinite(size))
                {
                    list[at] = new KeyValuePair<int, string>(list[at].Key, AsReal(size * scale));
                }
            }
        }

        /// <summary>
        /// Gives each cell that has no text height of its own the height of its kind of row, scaled, as its own (its 140, its
        /// flag 0x20), as AutoCAD 2021's <c>TransformBy</c> leaves a table it scales: the table of point 54, in a drawing of no
        /// table style, scaled by 2, keeps 12 in the cells of its title, 9 in those of its header and its data, and 7 in the cell
        /// (1, 0), whose own 3.5 is doubled with the table's other sizes. The height of a kind of row is the table's own of that
        /// kind (its 140 after its last cell, or in its head where AutoCAD 2021 writes it, its flag in 93 from bit 20 on, the
        /// title's, the header's, the data's), scaled with it, else its table style's scaled. The style is the one the table names (342), else the drawing's Standard, else
        /// AutoCAD's own Standard, which it makes where the drawing has none: the data and the header 4.5 and the title 6 in a
        /// drawing of millimetres (<c>$MEASUREMENT</c> 1), 0.18 and 0.25 in one of inches, as 43 drawings AutoCAD 2021 saved give
        /// it. <see cref="OwnScaledSizes"/> makes them the table's own too, in its head: AutoCAD 2021 read those written after
        /// the last cell of a scaled table as 0.18 in every cell.
        /// A table in no drawing has its style read by the table it was copied from; one copied from none has no style to read.
        /// Gives the three heights, scaled, NaN for one there is none of; null where there is no drawing to read them from.
        /// </summary>
        private double[] ScaleStyleHeights(Layout layout, double scale)
        {
            DxfTable styled = Styled;

            if (styled == null)
            {
                return null;
            }

            double[] style = null;
            var heights = new double[3];

            for (int rowKind = 0; rowKind < 3; rowKind++)
            {
                heights[rowKind] = OwnHeight(layout, rowKind);

                if (double.IsNaN(heights[rowKind]))
                {
                    style = style ?? styled.StyleTextHeights();
                    heights[rowKind] = style[rowKind] * scale;
                }
            }

            var kinds = new int[layout.Rows];

            for (int row = 0; row < layout.Rows; row++)
            {
                DxfRowType type = RowType(row);
                kinds[row] =
                    type == DxfRowType.TitleRow ? 0
                    : type == DxfRowType.HeaderRow ? 1
                    : 2;
            }

            // From the last cell back, so that what is put in a cell leaves the places of the cells before it as they were.
            int flagsCode = Item.File.Supports(1021) ? 91 : 177;

            for (int index = Math.Min(layout.CellStart.Count, layout.Rows * layout.Columns) - 1; index >= 0; index--)
            {
                CellView cell = layout.CellAt(index / layout.Columns, index % layout.Columns);
                double height = heights[kinds[index / layout.Columns]];

                if (cell.Override(140, Layout.CellOverrides[140]) == null && !double.IsNaN(height))
                {
                    cell.SetOverride(140, AsReal(height), flagsCode);
                }
            }

            return heights;
        }

        /// <summary>
        /// The text heights a table style gives the title, the header and the data, in that order, NaN for one it gives none: a
        /// TABLESTYLE gives them as the 140 of each of its three kinds of cell, the data's, the title's and the header's, in
        /// that order, as AutoCAD writes its Standard (0.18, 0.25, 0.18).
        /// </summary>
        private double[] StyleTextHeights()
        {
            DxfFile file = Item.File;
            DxfItem style = StyleItem();

            if (style == null)
            {
                bool metric = file.Database == null || file.Database.Measurement == DxfMeasurementValue.Metric;
                return metric ? new[] { 6.0, 4.5, 4.5 } : new[] { 0.25, 0.18, 0.18 };
            }

            var found = new List<double>(3);
            bool inStyle = false;

            foreach (DxfTypedValue group in file.ObjectGroupsOf(style))
            {
                if (group.TypeCode == 100)
                {
                    inStyle = group.Value.Trim() == "AcDbTableStyle";
                }
                else if (inStyle && group.TypeCode == 140 && found.Count < 3)
                {
                    found.Add(
                        Numbers.TryRead(group.Value, out double height) && Guard.IsFinite(height) && height > 0.0
                            ? height
                            : double.NaN
                    );
                }
            }

            while (found.Count < 3)
            {
                found.Add(double.NaN);
            }

            return new[] { found[1], found[2], found[0] };
        }

        /// <summary>
        /// The text height the table gives a kind of row of its own (its 140 of that kind, flagged in 93 from bit 20 on, after its
        /// last cell or in its head, where AutoCAD 2021 writes it); NaN where it gives none above nought.
        /// </summary>
        private static double OwnHeight(Layout layout, int rowKind) =>
            Numbers.TryRead(OwnText(layout, RowLooks[140] + rowKind), out double own)
            && Guard.IsFinite(own)
            && own > 0.0
                ? own
                : double.NaN;

        /// <summary>The TABLESTYLE of the table: the one it names (342), else the drawing's Standard; null where there is none.</summary>
        private DxfItem StyleItem()
        {
            DxfFile file = Item.File;

            // The record as read and kept (Read), not parsed anew: a style is looked for once a cell of 400 rows is set.
            DxfDimGroups own = Outside().Groups;
            string handle = own.Text(342, own.Sub)?.Trim();
            DxfItem style = handle == null ? null : file.ObjectItem(handle);

            if (style == null)
            {
                string root = file.RootDictionaryHandle();
                string styles =
                    root == null
                        ? null
                        : Entry(file, root, e =>
                            string.Equals(e.Key, "ACAD_TABLESTYLE", StringComparison.OrdinalIgnoreCase)
                        );
                string standard =
                    styles == null
                        ? null
                        : Entry(file, styles, e =>
                            string.Equals(e.Key, "Standard", StringComparison.OrdinalIgnoreCase)
                        );
                style = standard == null ? null : file.ObjectItem(standard);
            }

            return style;
        }

        /// <summary>
        /// The width AutoCAD 2021's <c>SetSize</c> gives each column it puts in: the text height of the first row whose new cell
        /// is merged with none, and the margin either side of a cell's content. The title merged across the table takes the
        /// new cell in, so that is the header: 4.5 and twice 1.5 of AutoCAD's Standard, 7.5, whatever the widths of the other
        /// columns or the text heights of the title and the data (D28b s1 to s12); 12 for a header of 9, its own or its style's
        /// (s16, s9); 10.5 for margins of 3 (s3); the data's 4.5 where the header is left out (s15); and the title's 6, 9 wide,
        /// where the title is unmerged (s14). The height of a kind of row is the table's own (its 140 after its last cell, or
        /// before its heights where AutoCAD 2021 writes it, flagged in 93), else its style's, as
        /// <see cref="ScaleStyleHeights"/> reads them; the margin the table's own (its 40, after its last cell or before its
        /// heights), else its style's first 40, else AutoCAD's own Standard's, 1.5 in a drawing of millimetres and 0.06 in one
        /// of inches. A table of one row, its title merged across it, has no row whose new cell is merged with none: AutoCAD
        /// 2021 made that column 1 wide (D28c w1). Null where they give no width above nought, or the table is in no drawing.
        /// </summary>
        private string NewColumnWidth(Layout layout, bool titleAcross)
        {
            if (!IsResident)
            {
                return null;
            }

            if (titleAcross && layout.Rows == 1)
            {
                return AsReal(1.0);
            }

            DxfRowType type = RowType(titleAcross ? 1 : 0);
            int rowKind =
                type == DxfRowType.TitleRow ? 0
                : type == DxfRowType.HeaderRow ? 1
                : 2;
            double text = OwnHeight(layout, rowKind);
            text = double.IsNaN(text) ? StyleTextHeights()[rowKind] : text;
            double width = text + 2.0 * Margin(40);
            return Guard.IsFinite(width) && width > 0.0 ? AsReal(width) : null;
        }

        /// <summary>
        /// The height AutoCAD 2021's <c>SetSize</c> gives each row it puts in: 4/3 of the text height its table style gives the
        /// data and twice the margin above and below a cell's content (<see cref="VerticalCellMargin"/>), 9 for AutoCAD's
        /// Standard of 4.5 and 1.5, whatever the heights of the rows above or the table's own text heights (D28d h1 to h9, o1).
        /// Null where they give no height above nought.
        /// </summary>
        private string NewRowHeight()
        {
            double height = 4.0 / 3.0 * StyleTextHeights()[2] + 2.0 * Margin(41);
            return Guard.IsFinite(height) && height > 0.0 ? AsReal(height) : null;
        }

        /// <summary>
        /// A margin of a cell's content, left and right (40) or above and below (41): the table's own, else its style's, else
        /// AutoCAD's own Standard's, 1.5 in a drawing of millimetres (or of no header) and 0.06 in one of inches.
        /// </summary>
        private double Margin(int code)
        {
            double margin = TableReal(code, double.NaN);
            return margin >= 0.0 ? margin : StyleMargins()[code - 40];
        }

        /// <summary>
        /// The margins the table's style gives, left and right (its 40) and above and below (its 41), AutoCAD's own Standard's
        /// where it gives none (<see cref="StandardMargin"/>); read once and kept while the drawing is not changed, as the
        /// file counts its changes (<see cref="DxfFile.EditCount"/>): a change to the table, its style, the style it names or
        /// the drawing's units reads them again. A margin read on a table of none of its own reads its style once, not each
        /// time.
        /// </summary>
        private double[] StyleMargins()
        {
            DxfFile file = Item.File;
            int edits = IsResident ? file.EditCount : -1;
            MarginsRead kept = _styleMargins;

            if (kept != null && edits >= 0 && kept.Edits == edits && ReferenceEquals(kept.File, file))
            {
                return kept.Margins;
            }

            var margins = new[] { double.NaN, double.NaN };
            DxfItem style = IsResident ? StyleItem() : null;
            bool inStyle = false;

            foreach (
                DxfTypedValue group in style == null ? Enumerable.Empty<DxfTypedValue>() : file.ObjectGroupsOf(style)
            )
            {
                inStyle = group.TypeCode == 100 ? group.Value.Trim() == "AcDbTableStyle" : inStyle;
                int slot = inStyle && (group.TypeCode == 40 || group.TypeCode == 41) ? group.TypeCode - 40 : -1;

                if (slot >= 0 && double.IsNaN(margins[slot]))
                {
                    margins[slot] =
                        Numbers.TryRead(group.Value, out double read) && Guard.IsFinite(read) && read >= 0.0
                            ? read
                            : StandardMargin();
                }
            }

            for (int slot = 0; slot < 2; slot++)
            {
                margins[slot] = double.IsNaN(margins[slot]) ? StandardMargin() : margins[slot];
            }

            if (edits >= 0)
            {
                _styleMargins = new MarginsRead(file, edits, margins);
            }

            return margins;
        }

        /// <summary>
        /// Whether the table leaves its title (280) or its header (281) out: where its own says so, or its style does, as
        /// AutoCAD 2021 read a table of its own <c>93 1</c>, <c>280 0</c> in a style that leaves the title out without its
        /// title all the same.
        /// </summary>
        private bool LeftOut(int code) =>
            TableWhole(code, 0) != 0 || (StyleLeavesOut(code) && !ShownOverStyle(code) && !ShownByItsOwn(Read(), code));

        /// <summary>Whether the table leaves its title (280) or its header (281) out, its own read of a layout of its record.</summary>
        private bool LeftOut(Layout layout, int code) =>
            TableWhole(layout, code, 0) != 0
            || (StyleLeavesOut(code) && !ShownOverStyle(code) && !ShownByItsOwn(layout, code));

        // Its own 280 0 or 281 0 over a style that leaves it out, where a row of its TABLECONTENT is of that kind: AutoCAD
        // 2021 wrote a table so for one shown over such a style and read it shown (probe of G55).
        private bool ShownByItsOwn(Layout layout, int code)
        {
            if (TableText(layout, code)?.Trim() != "0")
            {
                return false;
            }

            DxfItem content = IsResident ? ContentItem() : null;
            ContentKinds kinds = content == null ? null : ContentKindsOf(content);
            return kinds != null && (code == 280 ? kinds.Titles : kinds.Headers) > 0;
        }

        // The title a table of a DWG of R2000 to R2007 shows over a style that leaves titles out (DxfFile.ShowsTitle).
        private bool ShownOverStyle(int code) => code == 280 && IsResident && Item.File.ShowsTitle(Item);

        /// <summary>
        /// Whether the table's style leaves the title (280) or the header (281) out; false for a table of no style. Read once
        /// and kept while the drawing is not changed, as <see cref="StyleMargins"/> keeps the margins.
        /// </summary>
        private bool StyleLeavesOut(int code)
        {
            FlagsRead read = ReadStyleFlags();
            return read != null && (code == 280 ? read.Title : read.Header);
        }

        /// <summary>What the table's style says of its title, header and flow, read once a change of the drawing; null off a drawing.</summary>
        private FlagsRead ReadStyleFlags()
        {
            DxfFile file = IsResident ? Item.File : null;

            if (file == null)
            {
                return null;
            }

            FlagsRead kept = _styleFlags;

            if (kept == null || kept.Edits != file.EditCount || !ReferenceEquals(kept.File, file))
            {
                DxfItem item = StyleItem();
                var style = item == null ? null : OfObject(item) as DxfTableStyle;
                kept = new FlagsRead(
                    file,
                    file.EditCount,
                    style != null && style.IsTitleSuppressed,
                    style != null && style.IsHeaderSuppressed,
                    style != null && style.FlowDirection == DxfFlowDirection.BottomToTop
                );
                _styleFlags = kept;
            }

            return kept;
        }

        /// <summary>Whether a table's style leaves the title and the header out, with the file and its count of changes they were read at.</summary>
        private sealed class FlagsRead
        {
            internal FlagsRead(DxfFile file, int edits, bool title, bool header, bool up)
            {
                File = file;
                Edits = edits;
                Title = title;
                Header = header;
                Up = up;
            }

            internal DxfFile File { get; }

            internal int Edits { get; }

            internal bool Title { get; }

            internal bool Header { get; }

            internal bool Up { get; }
        }

        /// <summary>The margins of a table's style as read, with the file and its count of changes they were read at.</summary>
        private sealed class MarginsRead
        {
            internal MarginsRead(DxfFile file, int edits, double[] margins)
            {
                File = file;
                Edits = edits;
                Margins = margins;
            }

            internal DxfFile File { get; }

            internal int Edits { get; }

            internal double[] Margins { get; }
        }

        private double StandardMargin() =>
            Item.File.Database == null || Item.File.Database.Measurement == DxfMeasurementValue.Metric ? 1.5 : 0.06;

        #endregion

        #region Reading

        /// <summary>
        /// Gets the entities the table is drawn with, as AutoCAD's <c>Explode</c>: those of its block
        /// (<see cref="BlockTableRecord"/>, <c>*T12</c>), the lines of its cells and their words, placed where the table draws
        /// them, at its <see cref="Position"/> in the plane of its <see cref="Normal"/>, as AutoCAD 2021's EXPLODE gives them: each on
        /// the table's layer, the hidden lines of the layer Defpoints too, and a colour, linetype, lineweight or transparency by
        /// block the table's own, so that a line by block of a red table is red and one of a table by layer by layer. The block is
        /// the picture AutoCAD drew last: a cell's text set since is not in it.
        /// </summary>
        /// <returns>The entities, in no file, to be added to a drawing by <see cref="DxfBlockTableRecord.AppendEntity(DxfEntity)"/>.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the drawing has no block of the name the table is drawn by.</exception>
        public override IReadOnlyList<DxfEntity> Explode()
        {
            DxfBlockTableRecord block = BlockTableRecord
                ?? throw new InvalidOperationException(
                    "The drawing has no block " + PictureName + " the table is drawn with, to explode it into."
                );
            GeoTransform3 placing =
                GeoTransform3.Translation(Position.ToVector())
                * DxfDimension.Frame(Normal, false)
                * GeoTransform3.Translation(block.Origin.ToVector().Negate());
            List<DxfEntity> parts = PlacedCopies(block, placing);
            string layer = Layer;
            DxfColor color = Color;
            string linetype = Linetype;
            DxfLineWeight weight = LineWeight;
            DxfTransparency transparency = Transparency;

            foreach (DxfEntity part in parts)
            {
                part.Layer = layer;

                if (part.Color.IsByBlock)
                {
                    part.Color = color;
                }

                if (string.Equals(part.Linetype, "ByBlock", StringComparison.OrdinalIgnoreCase))
                {
                    part.Linetype = linetype;
                }

                if (part.LineWeight == DxfLineWeight.ByBlock)
                {
                    part.LineWeight = weight;
                }

                if (part.Transparency.IsByBlock)
                {
                    part.Transparency = transparency;
                }
            }

            return parts.AsReadOnly();
        }

        [DxfType("ACAD_TABLE")]
        internal static DxfEntity Create(DxfItem item) => new DxfTable(item);

        /// <summary>
        /// The table's own groups, to be changed and written: read from the record, or copied from the layout read last where
        /// that is of the record as it stands (a record just written has its layout kept, <see cref="Rebuild"/>, and the cells
        /// written one by one since are put into it, <see cref="Patched"/>), which costs
        /// a copy of its list and not a reading of every group.
        /// </summary>
        private DxfDimGroups Own()
        {
            DxfFile.Rec record = Item.File.RecordAt(Item, 0);

            // The cells written one by one since the layout was read are put into it, as any reading of the table does.
            return _layout != null && (HeldLayout(record) || HeldPatched(record))
                ? new DxfDimGroups(Item, Read().Groups)
                : new DxfDimGroups(Item);
        }

        /// <summary>
        /// The table's layout, read once for the record as it stands: kept while the record's bytes are the same, as every
        /// writing gives a record new ones, so that reading every cell of a table of 1 000 rows reads its record once.
        /// </summary>
        private Layout Read()
        {
            DxfFile.Rec record = Item.File.RecordAt(Item, 0);

            if (
                _layout == null
                || !ReferenceEquals(_layoutBytes, record.Bytes)
                || _layoutStart != record.Start
                || _layoutEnd != record.End
            )
            {
                Keep(Patched(record) ?? new Layout(Own()), record);
            }

            return _layout;
        }

        /// <summary>The name of the block the table is drawn with (its 2); empty where it names none.</summary>
        private string PictureName
        {
            get
            {
                // Read from the bytes up to the group, not from a list of every group of the record: of every table of a drawing.
                if (Item.File.TryBaseTextOf(Item, 2, out string name))
                {
                    return DxfReader.NameOf(name ?? string.Empty);
                }

                DxfDimGroups g = Own();
                return DxfReader.NameOf(g.Text(2, g.Base) ?? string.Empty);
            }
        }

        /// <summary>
        /// Whether this table is the one entity of the drawing that names a block: no other table, INSERT or dimension, in model
        /// space, paper space or a block, names it too, as a copy of the table in its own drawing does.
        /// </summary>
        private bool NamesAlone(string name)
        {
            DxfDatabase database = Item.File.Database;

            if (database == null)
            {
                return false;
            }

            int count = 0;

            foreach (DxfBlockTableRecord owner in database.BlockTable)
            {
                foreach (DxfItem item in owner.AllItems())
                {
                    if (!DxfFile.NamesABlock(item.Type))
                    {
                        continue;
                    }

                    DxfEntity entity = DxfEntity.Of(item);
                    string named =
                        entity is DxfTable table ? table.PictureName
                        : entity is DxfBlockReference insert ? insert.Name
                        : entity is DxfDimension dimension ? dimension.PictureName
                        : null;

                    if (named != null && string.Equals(named, name, StringComparison.OrdinalIgnoreCase) && ++count > 1)
                    {
                        return false;
                    }
                }
            }

            return count == 1;
        }

        /// <summary>The rows AutoCAD 2021 merges on load merged before the table's own look changes, as at any edit of it (<see cref="MergeAsLoaded"/>, D33c e02).</summary>
        private protected override void LookChanging() => MergeAsLoaded();

        /// <summary>The table's layout read anew, to be changed and written, the rows AutoCAD merges on load merged first (<see cref="MergeAsLoaded"/>).</summary>
        private Layout ReadToWrite() => MergeAsLoaded() ?? new Layout(Own());

        /// <summary>A cell to be read: of the layout where that is of the record as it stands, else read from its own bytes where they are known (<see cref="ReadCells"/>).</summary>
        private CellView Cell(int row, int col)
        {
            ICells cells = ReadCells();
            CheckCell(row, col, cells.Rows, cells.Columns, cells.Count);
            return cells.CellAt(row, col);
        }

        private CellView CellToWrite(int row, int col) => ReadToWrite().CellOf(row, col);

        private void CheckEditable()
        {
            if (IsErased)
            {
                throw new InvalidOperationException(
                    "The ACAD_TABLE " + (Handle ?? string.Empty) + " is erased, and is not changed."
                );
            }
        }

        /// <summary>A whole number of the table's own after its cells; the fallback where it has none.</summary>
        private int TableWhole(int code, int fallback) => TableWhole(Outside(), code, fallback);

        /// <summary>A whole number of the table's own after its cells, in a layout of its record; the fallback where it has none.</summary>
        private static int TableWhole(Layout layout, int code, int fallback)
        {
            string text = TableText(layout, code);
            return int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
                ? value
                : fallback;
        }

        private double TableReal(int code, double fallback) =>
            Numbers.TryRead(TableText(code), out double value) && Guard.IsFinite(value) ? value : fallback;

        /// <summary>
        /// The text of the last group of a code after the table's last cell, where the library writes the table's own overrides;
        /// where there is none there, the last of its head after its flags (93 to 96) and before its heights, where AutoCAD 2021
        /// writes them: its flow (70) of a table it mirrored, its margins (40, 41), its title and header left out (280, 281).
        /// </summary>
        private string TableText(int code) => TableText(Outside(), code);

        /// <summary>The text of such a group in a layout of the table's record.</summary>
        private static string TableText(Layout layout, int code)
        {
            int from = layout.CellStart.Count > 0 ? layout.CellsEnd : layout.Groups.List.Count;

            for (int i = layout.Groups.List.Count - 1; i >= from; i--)
            {
                if (layout.Groups.List[i].Key == code)
                {
                    return layout.Groups.List[i].Value;
                }
            }

            DxfDimGroups g = layout.Groups;
            HeadOwn(
                g,
                layout.CellStart.Count > 0 ? layout.CellStart[0] : layout.CellsEnd,
                out int ownFrom,
                out int ownTo
            );

            for (int i = ownTo - 1; i >= ownFrom; i--)
            {
                if (g.List[i].Key == code)
                {
                    return g.List[i].Value;
                }
            }

            return null;
        }

        /// <summary>
        /// Turns the table's flow over (its 70, 0 down and 1 up): where the table gives its own after its last cell, there; else
        /// in its head after 96, its flag 0x04 set in 93, where AutoCAD 2021 writes the flow of a table it mirrored.
        /// </summary>
        private void FlipFlow(DxfDimGroups g)
        {
            bool up = FlowDirection != DxfFlowDirection.BottomToTop;

            // Turned back to its style's way, the table holds none of its own, as AutoCAD 2021 leaves one mirrored twice.
            if (up == (ReadStyleFlags()?.Up == true))
            {
                DropOwn(g, 70, (int)DxfTableStyleOverride.FlowDirection - 1);
                return;
            }

            string turned = up ? "1" : "0";
            var layout = new Layout(g);

            for (int i = g.List.Count - 1; layout.CellStart.Count > 0 && i >= layout.CellsEnd; i--)
            {
                if (g.List[i].Key == 70)
                {
                    g.List[i] = new KeyValuePair<int, string>(70, turned);
                    return;
                }
            }

            int headTo = layout.CellStart.Count > 0 ? layout.CellStart[0] : layout.CellsEnd;
            var head = new DxfDimGroups.Range(g.Sub.From, headTo);
            bool had = g.Find(93, head) >= 0;
            g.Set(93, (g.Whole(93, head, 0) | 0x04).ToString(CultureInfo.InvariantCulture), head, Order);
            head = new DxfDimGroups.Range(g.Sub.From, had ? headTo : headTo + 1);
            g.Set(70, turned, head, Order);
        }

        /// <summary>
        /// Gives rows or columns a size: nothing where each has it already, whatever the file holds, as a row of height 0; else the
        /// size checked, above nought, and written where it differs.
        /// </summary>
        private void SetSizes(Layout layout, IReadOnlyList<int> places, double size, string parameter, string message)
        {
            bool differs = false;

            foreach (int at in places)
            {
                differs |= !Same(Real(layout.Groups, at), size);
            }

            if (!differs)
            {
                return;
            }

            Guard.Positive(size, parameter, message);
            CheckEditable();
            string text = AsReal(size);
            var changed = new List<int>();

            foreach (int at in places)
            {
                if (!Same(Real(layout.Groups, at), size))
                {
                    layout.Groups.List[at] = new KeyValuePair<int, string>(layout.Groups.List[at].Key, text);
                    changed.Add(at);
                }
            }

            // The sizes are put in the place of the bytes they were read from where the record is one this table wrote whole,
            // which keeps the places of its cells for the edits that follow.
            if (!SpliceChanged(layout, changed))
            {
                layout.Groups.Rewrote = NoteWritten;
                layout.Groups.Write(Order);
            }
        }

        private static double Real(DxfDimGroups groups, int at) =>
            Numbers.TryRead(groups.List[at].Value, out double value) && Guard.IsFinite(value) ? value : 0.0;

        private static void CheckIndex(int index, int count, string parameter, string what)
        {
            if (index < 0 || index >= count)
            {
                throw new ArgumentOutOfRangeException(
                    parameter,
                    index,
                    "The table has " + count.ToString(CultureInfo.InvariantCulture) + " of " + what + "s, from nought."
                );
            }
        }

        /// <summary>A cell's row and column checked against the table's rows and columns and the cells its record holds, as <see cref="Layout.CellOf"/> checks them.</summary>
        private static void CheckCell(int row, int col, int rows, int columns, int count)
        {
            CheckIndex(row, rows, nameof(row), "row");
            CheckIndex(col, columns, nameof(col), "column");

            if (row * columns + col >= count)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(row),
                    row,
                    "The table's record holds "
                        + count.ToString(CultureInfo.InvariantCulture)
                        + " cells, fewer than its rows by its columns."
                );
            }
        }

        private static void CheckContent(int contentIndex)
        {
            if (contentIndex != 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(contentIndex),
                    contentIndex,
                    "A cell of a file holds one content, nought."
                );
            }
        }

        /// <summary>The name of the table style of a handle: the key of the entry of ACAD_TABLESTYLE that points at it; null where none does.</summary>
        private static string StyleName(DxfFile file, string handle)
        {
            string root = file.RootDictionaryHandle();
            string styles =
                root == null
                    ? null
                    : Entry(file, root, e =>
                        string.Equals(e.Key, "ACAD_TABLESTYLE", StringComparison.OrdinalIgnoreCase)
                    );
            return styles == null ? null : Key(file, styles, handle);
        }

        private static string Entry(DxfFile file, string dictionary, Func<KeyValuePair<string, string>, bool> wanted)
        {
            foreach (KeyValuePair<string, string> entry in Entries(file, dictionary))
            {
                if (wanted(entry))
                {
                    return entry.Value;
                }
            }

            return null;
        }

        private static string Key(DxfFile file, string dictionary, string handle)
        {
            foreach (KeyValuePair<string, string> entry in Entries(file, dictionary))
            {
                if (DxfDatabase.SameHandle(entry.Value, handle))
                {
                    return entry.Key;
                }
            }

            return null;
        }

        /// <summary>The entries of a DICTIONARY: each name (3) with the handle (350 or 360) after it.</summary>
        private static IEnumerable<KeyValuePair<string, string>> Entries(DxfFile file, string dictionary)
        {
            DxfItem item = file.ObjectItem(dictionary);

            if (item == null)
            {
                yield break;
            }

            string name = null;

            foreach (DxfTypedValue group in file.ObjectGroupsOf(item))
            {
                if (group.TypeCode == 3)
                {
                    name = group.Value;
                }
                else if ((group.TypeCode == 350 || group.TypeCode == 360) && name != null)
                {
                    yield return new KeyValuePair<string, string>(name.Trim(), group.Value.Trim());
                    name = null;
                }
            }
        }

        /// <summary>The table's head and cells, as the list of its own groups places them.</summary>
        private sealed class Layout : ICells
        {
            private Layout(Layout like)
            {
                Groups = new DxfDimGroups(like.Groups, new List<KeyValuePair<int, string>>(like.Groups.List));
                Rows = like.Rows;
                Columns = like.Columns;
                RowAt = like.RowAt;
                ColumnAt = like.ColumnAt;
                CellStart = like.CellStart;
                CellsEnd = like.CellsEnd;
            }

            /// <summary>This layout with a list of groups of its own, its places the same, to be changed where it stands.</summary>
            internal Layout OfItsOwn() => new Layout(this);

            internal Layout(DxfDimGroups groups)
            {
                Groups = groups;
                DxfDimGroups.Range sub = groups.Sub;
                int first = groups.Find(171, sub);
                var head = new DxfDimGroups.Range(sub.From, first < 0 ? sub.To : first);
                Rows = groups.Whole(91, head, 0);
                Columns = groups.Whole(92, head, 0);

                for (int i = head.From; i < head.To; i++)
                {
                    int code = groups.List[i].Key;

                    if (code == 141)
                    {
                        RowAt.Add(i);
                    }
                    else if (code == 142)
                    {
                        ColumnAt.Add(i);
                    }
                }

                for (int i = first; first >= 0 && i < sub.To; i++)
                {
                    if (groups.List[i].Key == 171)
                    {
                        CellStart.Add(i);
                    }
                }

                CellsEnd =
                    CellStart.Count == 0 ? head.To : EndOfLast(groups.List, CellStart[CellStart.Count - 1], sub.To);
            }

            // The groups of a cell before its own overrides: its kind, flags, merging, turn, field, text, block and attributes.
            private static readonly HashSet<int> CellHead = new HashSet<int>
            {
                172,
                173,
                174,
                175,
                176,
                177,
                91,
                178,
                145,
                92,
                344,
                1,
                2,
                3,
                340,
                144,
                179,
                331,
                300,
            };

            // The groups of a cell's own overrides, each with its flag in the cell's 177 or 91.
            internal static readonly Dictionary<int, int> CellOverrides = new Dictionary<int, int>
            {
                [170] = 0x01,
                [283] = 0x02,
                [63] = 0x04,
                [64] = 0x08,
                [7] = 0x10,
                [140] = 0x20,
                [69] = 0x40,
                [65] = 0x80,
                [66] = 0x100,
                [68] = 0x200,
                [279] = 0x400,
                [275] = 0x800,
                [276] = 0x1000,
                [278] = 0x2000,
                [289] = 0x4000,
                [285] = 0x8000,
                [286] = 0x10000,
                [288] = 0x20000,
            };

            /// <summary>
            /// The code of the colour a group goes with, as AutoCAD 2021 writes a colour of a cell or of a table's own that is a
            /// true one (its index in 63 to 69, the colour 358 codes on) or of a book (its name 368 on); nought for any other group.
            /// </summary>
            internal static int ColourOf(int code) =>
                code >= 421 && code <= 427 ? code - 358
                : code >= 431 && code <= 437 ? code - 368
                : 0;

            /// <summary>The place after the colour at a place and the groups that go with it (<see cref="ColourOf"/>).</summary>
            internal static int AfterColour(List<KeyValuePair<int, string>> list, int at)
            {
                int after = at + 1;

                while (after < list.Count && ColourOf(list[after].Key) == list[at].Key)
                {
                    after++;
                }

                return after;
            }

            /// <summary>
            /// Where the last cell ends and the table's own part begins: after its head, its value (301 to 304) and the overrides
            /// its flags give it, each once; the first group of no cell, or an override its flags do not give, is the table's. The
            /// link to data of a text cell, straight after its odd 92 (340, 93, 94, 96), is the cell's; a 93 anywhere else is not.
            /// The groups are a list's, the cell's first at <paramref name="from"/>, read up to <paramref name="to"/>: the table's
            /// own, or those of a cell as it is to be written with those that follow it.
            /// </summary>
            internal static int EndOfLast(List<KeyValuePair<int, string>> list, int from, int to)
            {
                int? flags = null;
                var taken = new HashSet<int>();
                int i = from + 1;

                while (i < to)
                {
                    int code = list[i].Key;

                    if (code == 301 && list[i].Value.Trim() == "CELL_VALUE")
                    {
                        while (i < to && list[i].Key != 304)
                        {
                            i++;
                        }

                        i++;
                        continue;
                    }

                    if (CellHead.Contains(code))
                    {
                        if (
                            (code == 177 || code == 91)
                            && flags == null
                            && int.TryParse(
                                list[i].Value.Trim(),
                                NumberStyles.Integer,
                                CultureInfo.InvariantCulture,
                                out int read
                            )
                        )
                        {
                            flags = read;
                        }

                        i += code == 92 && IsTextCell(list, from) ? 1 + LinkRun(list, i, to) : 1;
                        continue;
                    }

                    if (
                        CellOverrides.TryGetValue(code, out int bit)
                        && (flags == null || (flags.Value & bit) != 0)
                        && taken.Add(code)
                    )
                    {
                        i = AfterColour(list, i);
                        continue;
                    }

                    break;
                }

                return Math.Min(i, to);
            }

            /// <summary>Where the last cell ends: the table's own part, its overrides, from here on.</summary>
            internal int CellsEnd { get; }

            internal DxfDimGroups Groups { get; }

            internal int Rows { get; }

            internal int Columns { get; }

            internal List<int> RowAt { get; } = new List<int>();

            internal List<int> ColumnAt { get; } = new List<int>();

            internal List<int> CellStart { get; } = new List<int>();

            private int[] _spans;

            /// <summary>
            /// The width and height in cells (175, 176) of each cell the record holds, row by row, two to a cell, nought where it
            /// gives none: read once for the layout, as the layout is kept while the record is the same.
            /// </summary>
            internal int[] Spans()
            {
                if (_spans == null)
                {
                    var spans = new int[2 * CellStart.Count];

                    for (int k = 0; k < CellStart.Count; k++)
                    {
                        new CellView(Groups, CellStart[k], k + 1 < CellStart.Count ? CellStart[k + 1] : CellsEnd).Spans(
                            out spans[2 * k],
                            out spans[2 * k + 1]
                        );
                    }

                    _spans = spans;
                }

                return _spans;
            }

            /// <summary>A cell of the table, its row and column checked.</summary>
            /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
            internal CellView CellOf(int row, int col)
            {
                CheckCell(row, col, Rows, Columns, CellStart.Count);
                return CellAt(row, col);
            }

            int ICells.Rows => Rows;

            int ICells.Columns => Columns;

            int ICells.Count => CellStart.Count;

            CellView ICells.CellAt(int row, int col) => CellAt(row, col);

            /// <summary>The cell of a row and a column, from its 171 to the next cell's, the last up to the table's own part.</summary>
            internal CellView CellAt(int row, int col)
            {
                int index = row * Columns + col;
                int to = index + 1 < CellStart.Count ? CellStart[index + 1] : CellsEnd;
                return new CellView(Groups, CellStart[index], to);
            }
        }

        /// <summary>A cell, as the groups from its 171 to the next cell's.</summary>
        private sealed class CellView
        {
            // The groups of a cell's head in the order AutoCAD writes them: its flags in 177 before R2007 and in 91 from R2007
            // on, in the one place; its field (344) after its turn (145) and before its 92, as AutoCAD 2021 wrote the formula of
            // its cell (1, 0) (point 78); its text, before R2007, in 2 and 1.
            private static readonly int[] HeadOrder =
            {
                171,
                172,
                173,
                174,
                175,
                176,
                177,
                91,
                178,
                145,
                344,
                92,
                2,
                1,
                3,
                340,
                144,
                179,
                331,
                300,
            };

            // The groups of a cell's own overrides in the order of the DXF reference, after its head and its value.
            private static readonly int[] OverrideOrder =
            {
                7,
                140,
                170,
                64,
                63,
                69,
                65,
                66,
                68,
                279,
                275,
                276,
                278,
                283,
                289,
                285,
                286,
                288,
            };

            // The groups of a cell's own overrides in the order AutoCAD 2021 writes them in its head before its 92 (D33 s30 to
            // s35, D28e v27): its alignment, text style, background, colour, fill and height, then the right, bottom, left and
            // top edge, each its lineweight, showing and colour.
            private static readonly int[] HeadOverrideOrder =
            {
                170,
                7,
                63,
                64,
                283,
                140,
                275,
                285,
                65,
                276,
                286,
                66,
                278,
                288,
                68,
                279,
                289,
                69,
            };

            internal CellView(DxfDimGroups groups, int from, int to)
            {
                Groups = groups;
                From = from;
                To = to;
                ValueFrom = -1;
                ValueTo = -1;

                for (int i = from; i < to; i++)
                {
                    if (groups.List[i].Key == 301 && groups.List[i].Value.Trim() == "CELL_VALUE" && ValueFrom < 0)
                    {
                        ValueFrom = i;
                    }
                    else if (groups.List[i].Key == 304 && ValueFrom >= 0 && ValueTo < 0)
                    {
                        ValueTo = i;
                    }
                }
            }

            internal DxfDimGroups Groups { get; }

            internal int From { get; }

            internal int To { get; set; }

            /// <summary>Where its value of R2007 opens (301 CELL_VALUE); -1 where it has none.</summary>
            internal int ValueFrom { get; private set; }

            /// <summary>Where that value closes (304 ACVALUE_END); -1 where it has none.</summary>
            internal int ValueTo { get; private set; }

            /// <summary>The flags of its overrides: 91 from R2007 on, 177 before; null where it gives none.</summary>
            internal int? Flags
            {
                get
                {
                    string text = Head(91) ?? Head(177);
                    return int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int flags)
                        ? flags
                        : (int?)null;
                }
            }

            /// <summary>The first group of a code of the cell before its value (or its text, before R2007).</summary>
            internal string Head(int code)
            {
                int end = ValueFrom >= 0 ? ValueFrom : To;

                for (int i = From; i < end; i++)
                {
                    if (Groups.List[i].Key == code)
                    {
                        return Groups.List[i].Value;
                    }
                }

                return null;
            }

            internal int Whole(int code, int fallback) =>
                int.TryParse(Head(code)?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
                    ? value
                    : fallback;

            /// <summary>The width and height in cells of the block the cell is the top left of (its 175 and 176, nought where it gives none), read in one pass of its head.</summary>
            internal void Spans(out int width, out int height)
            {
                int end = ValueFrom >= 0 ? ValueFrom : To;
                string wide = null;
                string high = null;

                for (int i = From; i < end && (wide == null || high == null); i++)
                {
                    int key = Groups.List[i].Key;
                    wide = key == 175 && wide == null ? Groups.List[i].Value : wide;
                    high = key == 176 && high == null ? Groups.List[i].Value : high;
                }

                width = int.TryParse(wide?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int w)
                    ? w
                    : 0;
                height = int.TryParse(high?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int h)
                    ? h
                    : 0;
            }

            /// <summary>The cell's own override of a code, outside its value; null where its flags say it has none, or it has no such group.</summary>
            internal string Override(int code, int bit)
            {
                int? flags = Flags;

                if (flags.HasValue && (flags.Value & bit) == 0)
                {
                    return null;
                }

                for (int i = From + 1; i < To; i++)
                {
                    if ((ValueFrom < 0 || i < ValueFrom || i > ValueTo) && Groups.List[i].Key == code)
                    {
                        return Groups.List[i].Value;
                    }
                }

                return null;
            }

            /// <summary>
            /// The true colour and the name of the cell's own override of a colour (<see cref="Layout.ColourOf"/>), outside its
            /// value; null where it is an index alone, or not given.
            /// </summary>
            internal List<KeyValuePair<int, string>> WithColour(int code)
            {
                if (Override(code, Layout.CellOverrides[code]) == null)
                {
                    return null;
                }

                int at = From + 1;

                while (Groups.List[at].Key != code || (ValueFrom >= 0 && at >= ValueFrom && at <= ValueTo))
                {
                    at++;
                }

                int after = Math.Min(To, Layout.AfterColour(Groups.List, at));
                return after > at + 1 ? Groups.List.GetRange(at + 1, after - at - 1) : null;
            }

            /// <summary>The cell's text: the 303s and 302 of its value from R2007 on, else its 3s or 2s and 1 one after another.</summary>
            internal string Text()
            {
                if (ValueFrom >= 0)
                {
                    int end = ValueTo >= 0 ? ValueTo : To;
                    string pieces = null;

                    for (int i = ValueFrom; i < end; i++)
                    {
                        int code = Groups.List[i].Key;

                        if (code == 303)
                        {
                            pieces += Groups.List[i].Value;
                        }
                        else if (code == 302)
                        {
                            string shown = pieces == null ? Groups.List[i].Value : pieces + Groups.List[i].Value;

                            // A cell saved before R2008 holds its text in its 1 and an empty 302, as AutoCAD 2021 writes it.
                            return shown.Length > 0 ? shown : Joined(ValueFrom, end);
                        }
                    }

                    return Joined(ValueFrom, end);
                }

                return Joined(From, To);
            }

            /// <summary>
            /// The cell's text as AutoCAD holds it, the letters of its characters: the caret forms of control characters and the
            /// escapes of four digits read, as <see cref="DxfTable.TextString(int, int)"/> gives it, and as the checksum of a cell is
            /// worked out of it.
            /// </summary>
            internal string Words() => DxfReader.Decode(DxfReader.Carets(Text()));

            /// <summary>Whether the cell's text is the one given, as the file writes it or as it reads, its escapes as letters.</summary>
            internal bool Holds(string text)
            {
                string now = Text();
                return string.Equals(text, now, StringComparison.Ordinal)
                    || string.Equals(text, DxfReader.Decode(now), StringComparison.Ordinal)
                    || string.Equals(text, DxfReader.Decode(DxfReader.Carets(now)), StringComparison.Ordinal);
            }

            /// <summary>The cell's value: of the kind its value says from R2007 on, else its text.</summary>
            internal object Value()
            {
                if (ValueFrom < 0)
                {
                    return Text();
                }

                int end = ValueTo >= 0 ? ValueTo : To;
                int kind = 4;
                string number = null;
                string real = null;

                for (int i = ValueFrom; i < end; i++)
                {
                    int code = Groups.List[i].Key;

                    if (code == 90)
                    {
                        int.TryParse(
                            Groups.List[i].Value.Trim(),
                            NumberStyles.Integer,
                            CultureInfo.InvariantCulture,
                            out kind
                        );
                    }
                    else if (code == 91)
                    {
                        number = number ?? Groups.List[i].Value;
                    }
                    else if (code == 140)
                    {
                        real = real ?? Groups.List[i].Value;
                    }
                }

                if (
                    kind == 1
                    && int.TryParse(number?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int whole)
                )
                {
                    return whole;
                }

                if (kind == 2 && Numbers.TryRead(real, out double value) && Guard.IsFinite(value))
                {
                    return value;
                }

                return Text();
            }

            /// <summary>Writes the cell's text into the list: its value as a text from R2007 on, else its 3s and 1; a 344 taken out.</summary>
            internal void SetText(string text)
            {
                if (ValueFrom >= 0)
                {
                    WriteValue("4", Pieces(text, 2, 1), text, null, null, true);
                }
                else
                {
                    int at = -1;

                    for (int i = To - 1; i > From; i--)
                    {
                        int code = Groups.List[i].Key;

                        if (code == 1 || code == 2 || code == 3)
                        {
                            Groups.RemoveAt(i);
                            at = i;
                        }
                    }

                    if (at < 0)
                    {
                        // After the cell's turn (145), where AutoCAD writes a cell's text.
                        at = From + 1;

                        for (int i = From + 1; i < To; i++)
                        {
                            if (Groups.List[i].Key == 145 || Groups.List[i].Key == 344)
                            {
                                at = i + 1;
                            }
                        }
                    }

                    List<KeyValuePair<int, string>> pieces = Pieces(text, 3, 1);

                    for (int k = 0; k < pieces.Count; k++)
                    {
                        Groups.Insert(at + k, pieces[k]);
                    }
                }

                DropField();
            }

            /// <summary>Takes out the cell's pointer to a field (344): its text is its own now, not a field's.</summary>
            internal void DropField()
            {
                for (int i = From; i < Groups.List.Count && (i == From || Groups.List[i].Key != 171); i++)
                {
                    if (Groups.List[i].Key == 344)
                    {
                        Groups.RemoveAt(i);
                        break;
                    }
                }
            }

            /// <summary>
            /// Makes the cell's value one of none, as AutoCAD 2021 writes a cell it empties (its <c>ResetValue</c>,
            /// <c>SetCellType</c> and <c>MergeCells</c>, D28e v10, v19, p8): from R2007 on of the flags 7 and the kind 0, no data
            /// and an empty text, its unit and format kept, before R2007 its text empty; its kind of value (0x40000) taken out of
            /// its flags, as AutoCAD wrote <c>91 0</c>, and a 344 taken out. The view is not kept up with the groups.
            /// </summary>
            internal void SetNoValue()
            {
                int? flags = Flags;

                if (flags.HasValue && (flags.Value & DataTypeFlag) != 0)
                {
                    SetFlags(flags.Value & ~DataTypeFlag, 177);
                }

                if (ValueFrom < 0)
                {
                    SetText(string.Empty);
                    return;
                }

                WriteValue("0", new List<KeyValuePair<int, string>>(), string.Empty, null, null);
                Groups.List[ValueFrom + 1] = new KeyValuePair<int, string>(93, "7");
                DropField();
            }

            /// <summary>Whether the cell holds no value: from R2007 one of the flag 1 (AutoCAD's 7) and no text, before an empty text; and no field, nor its kind of value (0x40000).</summary>
            internal bool HoldsNoValue()
            {
                bool none =
                    ValueFrom >= 0
                        ? int.TryParse(
                            InValue(93)?.Trim(),
                            NumberStyles.Integer,
                            CultureInfo.InvariantCulture,
                            out int read
                        )
                            && (read & 1) != 0
                            && Text().Length == 0
                        : Text().Length == 0;
                return none && Head(344) == null && ((Flags ?? 0) & DataTypeFlag) == 0;
            }

            /// <summary>
            /// Writes the cell's value of R2007 anew, from its 301 to its 304: its flags (93) kept, or made 6 for a value given
            /// where they have the flag 1 of no value, or those given, its kind (90), its data, its unit (94) and format (300), each
            /// kept where null is given, and its text in pieces of 303 and a last 302, as AutoCAD 2021 writes a text longer than
            /// 250 letters.
            /// </summary>
            internal void WriteValue(
                string kind,
                IEnumerable<KeyValuePair<int, string>> data,
                string text,
                string unit,
                string format,
                bool given = false,
                string flagsGiven = null
            )
            {
                int end = ValueTo >= 0 ? ValueTo : To - 1;
                var value = new List<KeyValuePair<int, string>> { Groups.List[ValueFrom] };
                string flags = null;
                string unitNow = null;
                string formatNow = null;

                for (int i = ValueFrom + 1; i < end; i++)
                {
                    int code = Groups.List[i].Key;
                    flags = code == 93 && flags == null ? Groups.List[i].Value : flags;
                    unitNow = code == 94 && unitNow == null ? Groups.List[i].Value : unitNow;
                    formatNow = code == 300 && formatNow == null ? Groups.List[i].Value : formatNow;
                }

                // A value given where the cell held one of the flag 1, which AutoCAD reads as no value whatever it holds, takes the flags 6 AutoCAD writes for a value it is given.
                bool none =
                    flags != null
                    && int.TryParse(flags.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int read)
                    && (read & 1) != 0;
                value.Add(new KeyValuePair<int, string>(93, flagsGiven ?? (given && none ? "6" : flags ?? "6")));
                value.Add(new KeyValuePair<int, string>(90, kind));
                value.AddRange(data);
                value.Add(new KeyValuePair<int, string>(94, unit ?? unitNow ?? "0"));
                value.Add(new KeyValuePair<int, string>(300, format ?? formatNow ?? string.Empty));
                value.AddRange(Pieces(text, 303, 302));

                for (int i = end - 1; i >= ValueFrom; i--)
                {
                    Groups.RemoveAt(i);
                }

                for (int k = 0; k < value.Count; k++)
                {
                    Groups.Insert(ValueFrom + k, value[k]);
                }
            }

            /// <summary>The first group of a code within the cell's value of R2007; null where it has none, or no value.</summary>
            internal string InValue(int code)
            {
                int end = ValueTo >= 0 ? ValueTo : To;

                for (int i = ValueFrom + 1; ValueFrom >= 0 && i < end; i++)
                {
                    if (Groups.List[i].Key == code)
                    {
                        return Groups.List[i].Value;
                    }
                }

                return null;
            }

            /// <summary>The groups of the cell's value of R2007 that carry its data: all but its flags, kind, unit, format and text (303 and 302).</summary>
            internal List<KeyValuePair<int, string>> ValueData()
            {
                var data = new List<KeyValuePair<int, string>>();
                int end = ValueTo >= 0 ? ValueTo : To - 1;

                for (int i = ValueFrom + 1; i < end; i++)
                {
                    int code = Groups.List[i].Key;

                    if (code != 93 && code != 90 && code != 94 && code != 300 && code != 302 && code != 303)
                    {
                        data.Add(Groups.List[i]);
                    }
                }

                return data;
            }

            /// <summary>Where the cell's own overrides begin: after its value from R2007 on, else at the first of them, else at its end.</summary>
            internal int OverridesFrom
            {
                get
                {
                    if (ValueFrom >= 0)
                    {
                        return ValueTo >= 0 ? ValueTo + 1 : To;
                    }

                    for (int i = From + 1; i < To; i++)
                    {
                        if (Layout.CellOverrides.ContainsKey(Groups.List[i].Key))
                        {
                            return i;
                        }
                    }

                    return To;
                }
            }

            /// <summary>
            /// Gives a group of the cell's head a text: in place where it has one, else put in after the last group of the head
            /// whose code comes before it in the order AutoCAD writes them.
            /// </summary>
            internal void SetHead(int code, string text)
            {
                int end = ValueFrom >= 0 ? ValueFrom : OverridesFrom;
                int rank = Array.IndexOf(HeadOrder, code);
                int after = From;

                for (int i = From + 1; i < end; i++)
                {
                    int key = Groups.List[i].Key;

                    if (key == code)
                    {
                        Groups.List[i] = new KeyValuePair<int, string>(code, text);
                        return;
                    }

                    int their = Array.IndexOf(HeadOrder, key);
                    after = their >= 0 && their < rank ? i : after;
                }

                // A text cell's link to data stays straight after its 92: what goes after the 92 goes after the link.
                if (Groups.List[after].Key == 92 && IsTextCell(Groups.List, From))
                {
                    after += LinkRun(Groups.List, after, end);
                }

                Groups.Insert(after + 1, new KeyValuePair<int, string>(code, text));
                To++;

                // The value stands after the head: its places move on with the group put in.
                if (ValueFrom >= 0)
                {
                    ValueFrom++;
                    ValueTo += ValueTo >= 0 ? 1 : 0;
                }
            }

            /// <summary>
            /// Gives the cell an override of its own and sets its flag; a cell of no flags given the flags of the overrides it
            /// holds, in a group of the code given (91 from R2007 on, 177 before). From R2007 on its overrides are written in its
            /// head before its 92, where AutoCAD 2021 writes them, in its order (<see cref="HeadOverrideOrder"/>), those the cell
            /// held after its value moved there with it, the first of each code kept, as the library reads it (D33 s30 to s35,
            /// o7); before R2007, where AutoCAD writes them after the cell's text, the group is written in place, wherever it
            /// stands, or put in among the cell's overrides in the order of the DXF reference. A colour is given with its true
            /// colour and name (<paramref name="with"/>, <see cref="WithColour"/>), null for an index alone; those it had go.
            /// </summary>
            internal void SetOverride(int code, string text, int flagsCode, List<KeyValuePair<int, string>> with = null)
            {
                int? flags = Flags;
                int now = flags ?? Held();
                int bit = Layout.CellOverrides[code];

                if (ValueFrom >= 0)
                {
                    PutInHead(code, text, with);

                    if (flags != (now | bit))
                    {
                        SetFlags(now | bit, flagsCode);
                    }

                    return;
                }

                int start = OverridesFrom;
                int rank = Array.IndexOf(OverrideOrder, code);
                int at = -1;
                int after = -1;

                // The group the cell reads its override from, as Override finds it: the first of its code outside its value.
                for (int i = From + 1; i < start && at < 0; i++)
                {
                    at = Groups.List[i].Key == code && (ValueFrom < 0 || i < ValueFrom || i > ValueTo) ? i : at;
                }

                for (int i = start; i < To; i++)
                {
                    int key = Groups.List[i].Key;
                    at = key == code && at < 0 ? i : at;
                    int their = Array.IndexOf(OverrideOrder, key);
                    after = their >= 0 && their < rank ? i : after;
                }

                if (at >= 0)
                {
                    Groups.List[at] = new KeyValuePair<int, string>(code, text);

                    for (int i = Layout.AfterColour(Groups.List, at) - 1; i > at; i--)
                    {
                        Groups.RemoveAt(i);
                        To--;
                    }
                }
                else
                {
                    at = after >= 0 ? Layout.AfterColour(Groups.List, after) : start;
                    Groups.Insert(at, new KeyValuePair<int, string>(code, text));
                    To++;
                }

                foreach (KeyValuePair<int, string> group in with ?? new List<KeyValuePair<int, string>>())
                {
                    Groups.Insert(++at, group);
                    To++;
                }

                if (flags != (now | bit))
                {
                    SetFlags(now | bit, flagsCode);
                }
            }

            /// <summary>
            /// Writes the cell's own overrides of R2007, the one given among them, in its head before its 92 in AutoCAD 2021's
            /// order, each code once, the first the cell held of it outside its value kept where none is given for it.
            /// </summary>
            private void PutInHead(int code, string text, List<KeyValuePair<int, string>> with)
            {
                var own = new Dictionary<int, string>();
                var colours = new Dictionary<int, List<KeyValuePair<int, string>>>();

                for (int i = From + 1; i < To; i++)
                {
                    int key = Groups.List[i].Key;

                    if (
                        (i < ValueFrom || i > ValueTo)
                        && Layout.CellOverrides.ContainsKey(key)
                        && !own.ContainsKey(key)
                    )
                    {
                        own[key] = Groups.List[i].Value;
                        int after = Layout.AfterColour(Groups.List, i);
                        colours[key] = after > i + 1 ? Groups.List.GetRange(i + 1, after - i - 1) : null;
                    }
                }

                own[code] = text;
                colours[code] = with;

                for (int i = To - 1; i > From; i--)
                {
                    if ((i < ValueFrom || i > ValueTo) && IsOverride(Groups.List[i].Key))
                    {
                        bool before = i < ValueFrom;
                        Groups.RemoveAt(i);
                        To--;

                        if (before)
                        {
                            ValueFrom--;
                            ValueTo -= ValueTo >= 0 ? 1 : 0;
                        }
                    }
                }

                int at = ValueFrom;

                for (int i = From + 1; i < ValueFrom; i++)
                {
                    if (Groups.List[i].Key == 92)
                    {
                        at = i;
                        break;
                    }
                }

                foreach (int key in HeadOverrideOrder)
                {
                    if (own.TryGetValue(key, out string value))
                    {
                        Put(new KeyValuePair<int, string>(key, value));

                        foreach (
                            KeyValuePair<int, string> group in colours[key] ?? new List<KeyValuePair<int, string>>()
                        )
                        {
                            Put(group);
                        }
                    }
                }

                void Put(KeyValuePair<int, string> group)
                {
                    Groups.Insert(at++, group);
                    To++;
                    ValueFrom++;
                    ValueTo += ValueTo >= 0 ? 1 : 0;
                }
            }

            // Whether a group is an override of a cell's own, or the true colour or name of one.
            private static bool IsOverride(int code) =>
                Layout.CellOverrides.ContainsKey(code) || Layout.ColourOf(code) != 0;

            /// <summary>Takes out the cell's own overrides whose flags are in a mask, their groups and their flags; the other flags kept.</summary>
            internal void RemoveOverrides(int mask)
            {
                var marked = new bool[Groups.List.Count];
                MarkOverrides(mask, marked);
                int before = 0;

                for (int i = From; i < ValueFrom; i++)
                {
                    before += marked[i] ? 1 : 0;
                }

                ValueFrom -= before;
                ValueTo -= before;
                To -= Groups.RemoveMarked(marked);
            }

            /// <summary>
            /// Marks the cell's own overrides whose flags are in a mask to be taken out, wherever they stand outside its value
            /// (AutoCAD 2021 writes them before its 92, the library after its value), and takes their flags away, the other flags
            /// kept, and an edge none of whose overrides is left out of its edge flags (172), as AutoCAD 2021's
            /// <c>RemoveAllOverrides</c> writes them: every group stays where it stands until the groups marked of every cell are
            /// taken out together.
            /// </summary>
            internal void MarkOverrides(int mask, bool[] marked)
            {
                for (int i = From + 1; i < To; i++)
                {
                    if (
                        (ValueFrom < 0 || i < ValueFrom || i > ValueTo)
                        && Layout.CellOverrides.TryGetValue(
                            Layout.ColourOf(Groups.List[i].Key) != 0
                                ? Layout.ColourOf(Groups.List[i].Key)
                                : Groups.List[i].Key,
                            out int bit
                        )
                        && (bit & mask) != 0
                    )
                    {
                        marked[i] = true;
                    }
                }

                int? flags = Flags;
                int left = (flags ?? Held()) & ~mask;

                if (flags.HasValue && (flags.Value & mask) != 0)
                {
                    SetFlags(flags.Value & ~mask, 177);
                }

                int edges = Whole(172, 0);
                int kept = edges;

                for (int edge = 0; edge < 4; edge++)
                {
                    kept &= (left & EdgeFlags(edge)) == 0 && (mask & EdgeFlags(edge)) != 0 ? ~(1 << edge) : ~0;
                }

                for (int i = From + 1; kept != edges && i < (ValueFrom >= 0 ? ValueFrom : To); i++)
                {
                    if (Groups.List[i].Key == 172)
                    {
                        Groups.List[i] = new KeyValuePair<int, string>(
                            172,
                            kept.ToString(CultureInfo.InvariantCulture)
                        );
                        break;
                    }
                }
            }

            /// <summary>The flags of the overrides of an edge of a cell, top (0), right, bottom or left: of its colour, lineweight and showing.</summary>
            internal static int EdgeFlags(int edge) =>
                Layout.CellOverrides[EdgeCodes[0][edge]]
                | Layout.CellOverrides[EdgeCodes[1][edge]]
                | Layout.CellOverrides[EdgeCodes[2][edge]];

            /// <summary>
            /// Whether the cell holds a line of its own at an edge, top (0), right, bottom or left, as AutoCAD 2021 reads one: its
            /// edge flags (172) name the edge, and it holds one of the edge's overrides at least, with its flag.
            /// </summary>
            internal bool HoldsEdge(int edge) =>
                (Whole(172, 0) & (1 << edge)) != 0
                && (EdgeText(edge, 0) != null || EdgeText(edge, 1) != null || EdgeText(edge, 2) != null);

            /// <summary>The cell's own override of an edge, its colour (0), lineweight (1) or showing (2); null where it has none.</summary>
            internal string EdgeText(int edge, int kind)
            {
                int code = EdgeCodes[kind][edge];
                return Override(code, Layout.CellOverrides[code]);
            }

            /// <summary>The flags of the overrides the cell holds among its own, wherever they stand outside its value, for a cell that gives none.</summary>
            internal int Held()
            {
                int held = 0;

                for (int i = From + 1; i < To; i++)
                {
                    held |=
                        (ValueFrom < 0 || i < ValueFrom || i > ValueTo)
                        && Layout.CellOverrides.TryGetValue(Groups.List[i].Key, out int bit)
                            ? bit
                            : 0;
                }

                return held;
            }

            /// <summary>Writes the flags of the cell's overrides: in its 91, else its 177, else in a new group of the code given.</summary>
            internal void SetFlags(int flags, int code)
            {
                string text = flags.ToString(CultureInfo.InvariantCulture);
                int end = ValueFrom >= 0 ? ValueFrom : To;

                foreach (int which in new[] { 91, 177 })
                {
                    for (int i = From + 1; i < end; i++)
                    {
                        if (Groups.List[i].Key == which)
                        {
                            Groups.List[i] = new KeyValuePair<int, string>(which, text);
                            return;
                        }
                    }
                }

                SetHead(code, text);
            }

            /// <summary>
            /// A text in pieces of 250 letters, as AutoCAD 2021 writes a long one: a group of the one code for each but the last,
            /// of the other for that; 3 and 1 for a cell before R2007, 2 and 1 for the data of a value, 303 and 302 for its text.
            /// An escape (<c>\U+0110</c>) or a multibyte code (<c>\M+182A0</c>) counts as the one letter it stands for and is
            /// never cut, as AutoCAD cuts the letters before it writes their escapes and reads the escapes of each piece of a cell
            /// alone: 250 escapes given are one 1 of 1 750 characters, as AutoCAD writes 250 letters its code page lacks. A caret is not cut
            /// from the character it goes with (<c>^ </c>, <c>^I</c>): a piece ends one letter short of it.
            /// </summary>
            internal static List<KeyValuePair<int, string>> Pieces(string text, int code, int last)
            {
                var pieces = new List<KeyValuePair<int, string>>();
                int at = 0;

                while (true)
                {
                    int end = at;

                    for (int letters = 0; letters < 250 && end < text.Length; letters++)
                    {
                        end += LetterLength(text, end);
                    }

                    if (end >= text.Length)
                    {
                        break;
                    }

                    // A piece does not end between a caret and the character it goes with, as the DXF writer cuts an MTEXT.
                    int carets = 0;

                    while (carets < end - at && text[end - 1 - carets] == '^')
                    {
                        carets++;
                    }

                    end -= carets & 1;
                    pieces.Add(new KeyValuePair<int, string>(code, text.Substring(at, end - at)));
                    at = end;
                }

                pieces.Add(new KeyValuePair<int, string>(last, text.Substring(at)));
                return pieces;
            }

            /// <summary>How many characters the letter at a place of a text is written in: 7 for an escape, 8 for a multibyte code, else 1.</summary>
            private static int LetterLength(string text, int at)
            {
                if (text[at] != '\\' || at + 7 > text.Length || text[at + 2] != '+')
                {
                    return 1;
                }

                char kind = text[at + 1];

                if ((kind == 'U' || kind == 'u') && Hex(text, at + 3, 4))
                {
                    return 7;
                }

                return
                    (kind == 'M' || kind == 'm')
                    && at + 8 <= text.Length
                    && text[at + 3] >= '1'
                    && text[at + 3] <= '5'
                    && Hex(text, at + 4, 4)
                    ? 8
                    : 1;
            }

            private static bool Hex(string text, int from, int count)
            {
                for (int i = from; i < from + count; i++)
                {
                    if (!Uri.IsHexDigit(text[i]))
                    {
                        return false;
                    }
                }

                return true;
            }

            private string Joined(int from, int to)
            {
                var text = new StringBuilder();

                for (int i = from + 1; i < to; i++)
                {
                    int code = Groups.List[i].Key;

                    if (code == 1 || code == 2 || code == 3)
                    {
                        text.Append(Groups.List[i].Value);
                    }
                }

                return text.ToString();
            }
        }

        #endregion
    }
}
