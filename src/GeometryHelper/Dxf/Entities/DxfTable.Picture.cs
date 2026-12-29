using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    // A table made in code, and the anonymous block it is drawn with drawn anew from its cells.
    public sealed partial class DxfTable
    {
        /// <summary>The layer AutoCAD draws the lines of a table that are not drawn on.</summary>
        private const string Defpoints = "Defpoints";

        /// <summary>
        /// Initializes a table in no file, as AutoCAD's <c>new Table()</c> given its <c>Position</c> and <c>SetSize</c>: rows of
        /// one height and columns of one width, every cell an empty text cell that takes its look from the table style, to be
        /// added to a drawing by <see cref="DxfBlockTableRecord.AppendEntity(DxfEntity)"/>. Added, it names the drawing's current
        /// table style (<see cref="DxfDatabase.Tablestyle"/>, else Standard, which a drawing of neither is given), its first row
        /// is merged across the table
        /// as AutoCAD's title is, and it is drawn in a new anonymous block (<c>*T1</c> and on) by
        /// <see cref="RecomputeTableBlock"/>: <c>new DxfTable(new GeoPoint3(0, 0, 0), 6, 5, 9, 63.5)</c> is a table 317.5 wide
        /// and 54 high, its top left at the origin, its title, header and four rows of data in five columns.
        /// </summary>
        /// <param name="position">The top left corner, in world coordinates.</param>
        /// <param name="numRows">The number of rows, one or more.</param>
        /// <param name="numColumns">The number of columns, one or more.</param>
        /// <param name="rowHeight">The height of each row, a finite number above nought.</param>
        /// <param name="columnWidth">The width of each column, a finite number above nought.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the rows or the columns are fewer than one, or a size is not a finite number above nought.</exception>
        /// <exception cref="ArgumentException">Thrown when the point is not finite.</exception>
        public DxfTable(GeoPoint3 position, int numRows, int numColumns, double rowHeight, double columnWidth)
            : base("ACAD_TABLE", MadeGroups(position, numRows, numColumns, rowHeight, columnWidth)) { }

        /// <summary>
        /// Draws the table anew in the anonymous block it is drawn with, as AutoCAD's <c>RecomputeTableBlock</c>: the block's
        /// entities erased and, from its cells, the fill of each filled cell (a SOLID), the lines of its grid (a LINE for each
        /// run of a line of one look along a row or column of cells, none inside a block of merged cells; an edge not drawn a
        /// line all the same, on the layer Defpoints, colour 8 and lineweight 0), the text of each cell
        /// (an MTEXT at the cell's attachment point, as wide as the cell less its margins) and the block of each block cell (an
        /// INSERT, its extents, turned and scaled, aligned in the cell by its alignment, in from the cell's sides by the margins;
        /// the scale of a cell fitted to its block, <see cref="SetAutoScale(int, int, bool)"/>, the one that fits those extents
        /// into the cell less its margins: a block 10 by 40 in a cell 30 wide and 8 high is drawn at 0.125; an ATTRIB follows the
        /// INSERT for each attribute definition of the block that is not constant, with the value the cell gives it or its own words;
        /// a block whose definitions the drawing's fonts measure is aligned by the box of their words in Arial and fitted by the wider
        /// of that and the box of the words in the definitions' own fonts), all on the table's layer but the lines on Defpoints,
        /// the lines by block in linetype, the texts and the blocks of the table's linetype and lineweight, the fills of its
        /// linetype, every one transparent by block, and last a line of no length on Defpoints, not visible, as AutoCAD 2021
        /// draws them. Words of a turned cell are turned and as wide as the cell is high less its margins; a cell
        /// with a field and no text of its own shows what the field last showed. A block flat one way is not fitted. The
        /// linetype of a line, a double line and its spacing, and the margins of a single cell, which AutoCAD 2021 keeps in the
        /// table's TABLECONTENT and its style's CELLSTYLEMAP, are drawn: a double line of spacing 2 as two lines 1 to each side
        /// of the grid line, closed into the inner and outer corners where it meets another, a single line that meets it stopping
        /// at the nearer of the two; a line's linetype by name, else by block; a cell's own margin above and below (its top
        /// margin) and left and right (its horizontal margin). The line between two cells takes what either says of it, else is
        /// hidden where the style of either hides it; a block of merged cells takes its first cell's top and left all along; the table's own line inside is drawn
        /// only with an outer one beside it. Each look is the cell's own, else the table's own of its kind of row, else its table
        /// style's (<see cref="DxfTableStyle"/>), else AutoCAD's Standard's. A table that names no block of the drawing, or one
        /// another entity names too, is given a block of its own. The table of rows 10, 8 and 8 high and columns 40 and 30 wide,
        /// its title merged across, is drawn with 7 lines, the last of no length, and 4 texts.
        /// </summary>
        /// <remarks>
        /// First each row lower than its cells ask is raised, as AutoCAD 2021 lays a table out, where the drawing's fonts
        /// (<see cref="DxfDatabase.FontSearchPath"/>) measure the words: the words of a cell wrapped in its width less its
        /// margins and turned, or its block at its scale, and the margins above and below; a row never less than one line,
        /// four thirds of the text height, of its first cell; a block of merged cells across rows raises them in proportion
        /// to their heights. A row is never lowered. Words turned a quarter are wrapped in their cell's height and widen their
        /// column to hold their lines, as AutoCAD 2021 does ("alpha beta" of txt.shx 4.5 high turned a quarter in a row of 9
        /// widens a column of 9.12 to 34.62), and words turned otherwise ask both. The words are measured at their text style's
        /// width factor and oblique angle, their codes of height, width, tabs, fonts and stacks among them, a word longer than
        /// the cell broken between its letters. In a cell 30 wide with text 4.5 high and margins 0.06, eight words that
        /// wrap to eight lines raise a row of 9 to 57.12. A table of 100 rows of 20 columns is drawn in some tens of
        /// milliseconds.
        /// </remarks>
        /// <exception cref="InvalidOperationException">Thrown when the table is in no drawing, or is erased.</exception>
        public void RecomputeTableBlock() => DrawPicture(null, true);

        /// <summary>
        /// Draws the table anew as <see cref="RecomputeTableBlock()"/> does, knowing the block <paramref name="fresh"/> names,
        /// where it is one the table was given a moment ago, to be the table's alone: no entity of the drawing names a block
        /// made just now, so that the drawing's entities are not walked to count those that do, which 1 600 tables added one
        /// after another did once each.
        /// </summary>
        private void DrawPicture(string fresh, bool growRows)
        {
            CheckEditable();

            if (!IsResident || Item.File.Database == null)
            {
                throw new InvalidOperationException("The table is in no drawing to draw it in: add it to one first.");
            }

            DxfDatabase database = Item.File.Database;
            DxfBlockTableRecord picture = BlockTableRecord;

            if (
                picture == null
                || !(
                    (fresh != null && string.Equals(picture.Name, fresh, StringComparison.OrdinalIgnoreCase))
                    || PictureAlone(picture)
                )
            )
            {
                picture = new DxfBlockTableRecord { Name = "*T" };
                database.BlockTable.Add(picture);
                DxfDimGroups g = Own();
                g.Set(2, picture.Name, g.Base, Order);
                g.Set(343, picture.Handle, Head(g), Order);
                g.Write(Order);
            }

            // A field of a cell's words is held by the words the block shows it with: given on to those drawn anew, or
            // erased with the old ones it would leave the cell with none, here and in AutoCAD.
            Dictionary<string, DxfEntity> holders = FieldHolders(picture);
            var moves = new List<KeyValuePair<DxfEntity, DxfEntity>>();

            // All that can fail comes before the parts the block holds are erased. The columns too narrow for words turned a
            // quarter are widened first and the rows their cells have no room in raised then, asked of the columns as widened
            // (a title that wrapped in the narrower table raised its row for nothing). Words turned by another angle ask their
            // row and their column of the sizes the table has (AutoCAD: 32.29 at 45 degrees, not the 32.91 of the widened
            // column). The table is drawn over again where one grew.
            List<RowAsk> asks = growRows && database.Fonts != null ? new List<RowAsk>() : null;
            List<RowAsk> widths = asks == null ? null : new List<RowAsk>();
            List<RowAsk> slanted = asks == null ? null : new List<RowAsk>();
            List<DxfEntity> parts = Picture(
                holders: holders,
                moves: moves,
                asks: asks,
                widths: widths,
                slanted: slanted
            );

            bool wider = asks != null && Grow(widths, true);

            if (wider)
            {
                holders = FieldHolders(picture);
                moves.Clear();
                asks.Clear();
                widths.Clear();
                slanted.Clear();
                parts = Picture(holders: holders, moves: moves, asks: asks, widths: widths, slanted: slanted);
            }

            if (asks != null && (Grow(asks, false) | Grow(slanted, true) | wider))
            {
                holders = FieldHolders(picture);
                moves.Clear();
                parts = Picture(holders: holders, moves: moves);
            }

            // A drawing with no tables of layers and linetypes takes no record: AutoCAD makes the layer of the lines itself.
            if (
                !database.LayerTable.Has(Defpoints)
                && Item.File.TableItem("LAYER") != null
                && Item.File.TableItem("LTYPE") != null
            )
            {
                // A layer's linetype must be in the file, which may lack Continuous, as a save would give it.
                if (!database.LinetypeTable.Has("Continuous"))
                {
                    database.LinetypeTable.Add(new DxfLinetypeTableRecord { Name = "Continuous" });
                }

                database.LayerTable.Add(new DxfLayerTableRecord { Name = Defpoints });
            }

            List<DxfEntity> drawn = picture.ToList();

            foreach (DxfEntity part in parts)
            {
                picture.AppendEntity(part);
            }

            foreach (KeyValuePair<DxfEntity, DxfEntity> move in moves)
            {
                move.Key.MoveExtensionDictionaryTo(move.Value);
            }

            foreach (DxfEntity old in drawn)
            {
                old.Erase();
            }
        }

        /// <summary>The words of the block that hold a field, by the field's handle: the first where two name one.</summary>
        private static Dictionary<string, DxfEntity> FieldHolders(DxfBlockTableRecord picture)
        {
            var holders = new Dictionary<string, DxfEntity>(StringComparer.OrdinalIgnoreCase);

            foreach (DxfEntity entity in picture)
            {
                if (entity is DxfMText && entity.GetField() is DxfField field && !holders.ContainsKey(field.Handle))
                {
                    holders.Add(field.Handle, entity);
                }
            }

            return holders;
        }

        /// <summary>
        /// Prepares a table before it is appended to a drawing: rejects R12 (which has no tables), gives a table made in code
        /// its <c>*T</c> block (groups 2 and 343), current table style (342), and <c>ACAD_TABLE</c> class entry, and downgrades
        /// version-280 and post-R2004 cell groups when appending into an older drawing. A copy into a drawing of the same or
        /// newer version keeps its bytes as copied.
        /// </summary>
        internal override void Appending(DxfBlockTableRecord owner)
        {
            DxfFile file = owner.File;
            DxfDatabase database = file?.Database;

            if (database == null || !file.HasMarkers)
            {
                throw new ArgumentException(
                    "A DXF " + (file?.Version ?? "R12") + " has no tables, which came with R13 (AC1012) and later.",
                    "entity"
                );
            }

            bool madeInCode = Item.File.IsMadeInCode;
            _clonedFields = _copiedFrom != null && !FieldsComeWithCaller ? FieldPointers() : null;

            if (madeInCode)
            {
                CheckShownWhenAdded(database);
            }

            DxfDimGroups g = Own();
            bool changed = false;

            if (madeInCode)
            {
                var picture = new DxfBlockTableRecord { Name = "*T" };
                database.BlockTable.Add(picture);
                g.Set(2, picture.Name, g.Base, Order);
                g.Set(342, StyleForNew(database).Handle, BeforeFlags(g), Order);

                g.Set(343, picture.Handle, BeforeFlags(g), Order);
                _freshPicture = picture.Name;
                changed = true;
            }

            // The version number of the table's record (280) is AutoCAD's from R2010: a table made for an older drawing has none.
            // It comes before the table style (342): a 280 after that is the table's own word on its title, which a copy keeps.
            int version = file.Supports(1024) ? -1 : g.Find(280, Head(g));

            if (version >= 0 && version < g.Find(342, Head(g)))
            {
                g.List.RemoveAt(version);
                changed = true;
            }

            if (!file.Supports(1021))
            {
                // Before R2007 a cell uses the pre-R2007 form (177, text in 3/1 right after 145, then overrides, no 92 or
                // CELL_VALUE), converted by the same CellDown rules as DxfVersionConverter.
                var layout = new Layout(g);
                var converted = new List<KeyValuePair<int, string>>();

                for (int k = layout.CellStart.Count - 1; k >= 0; k--)
                {
                    int from = layout.CellStart[k];
                    int to = k + 1 < layout.CellStart.Count ? layout.CellStart[k + 1] : layout.CellsEnd;
                    converted.Clear();

                    if (
                        DxfVersionConverter.TryCellDown(
                            g.List.GetRange(from, to - from),
                            k + 1 == layout.CellStart.Count,
                            file.IsPadded,
                            h => file.ObjectItem(h)?.Type == "FIELD",
                            converted
                        )
                    )
                    {
                        g.List.RemoveRange(from, to - from);
                        g.List.InsertRange(from, converted);
                        changed = true;
                    }
                }
            }
            else if (!g.List.Exists(group => group.Key == 301))
            {
                // A copy from a drawing before R2007 holds its cells in that form, which AutoCAD 2021 reads as empty cells
                // from a DXF of R2007 or later: they are given the newer form, all of them or, where one holds more than the
                // converter knows, none.
                var layout = new Layout(g);
                var converted = new List<List<KeyValuePair<int, string>>>();
                bool all = true;

                for (int k = 0; k < layout.CellStart.Count && all; k++)
                {
                    int from = layout.CellStart[k];
                    int to = k + 1 < layout.CellStart.Count ? layout.CellStart[k + 1] : layout.CellsEnd;
                    converted.Add(new List<KeyValuePair<int, string>>());
                    all = DxfVersionConverter.TryCellUp(
                        g.List.GetRange(from, to - from),
                        file.IsPadded,
                        h => true,
                        converted[k]
                    );
                }

                for (int k = converted.Count - 1; k >= 0 && all; k--)
                {
                    int from = layout.CellStart[k];
                    int to = k + 1 < layout.CellStart.Count ? layout.CellStart[k + 1] : layout.CellsEnd;
                    g.List.RemoveRange(from, to - from);
                    g.List.InsertRange(from, converted[k]);
                    changed = true;
                }
            }

            if (changed)
            {
                g.Write(Order);
            }

            if (madeInCode)
            {
                file.AddClass("ACAD_TABLE", "AcDbTable", 1025, entity: true);
                file.CountClass("ACAD_TABLE");
            }
        }

        /// <summary>Names in the table's 342 the style a new table of its drawing takes.</summary>
        internal void NameAStyle(DxfDatabase database)
        {
            DxfDimGroups g = Own();
            g.Set(342, StyleForNew(database).Handle, Head(g), Order);
            g.Write(Order);
        }

        /// <summary>
        /// The table style a new table takes: the current one, else Standard, which a drawing of neither is given, as AutoCAD
        /// always has one: a table in a DWG that names no style crashed AutoCAD 2021 as it was read.
        /// </summary>
        private static DxfDBObject StyleForNew(DxfDatabase database)
        {
            if (database.TableStyleDictionary == null)
            {
                database.NamedObjectsDictionary.SetAt("ACAD_TABLESTYLE", new DxfDBDictionary());
            }

            DxfDBDictionary styles = database.TableStyleDictionary;
            string current = database.Tablestyle;

            if (styles.Contains(current) && styles[current] != null)
            {
                return styles[current];
            }

            if (!styles.Contains("Standard") || styles["Standard"] == null)
            {
                styles.SetAt("Standard", new DxfTableStyle());
            }

            return styles["Standard"];
        }

        // The head before its flags (90): a table given a title of its own before it is added holds that 280 after them, which
        // the order of the groups would take for the version's and place the style after.
        private static DxfDimGroups.Range BeforeFlags(DxfDimGroups g)
        {
            DxfDimGroups.Range head = Head(g);
            int flags = g.Find(90, head);
            return new DxfDimGroups.Range(head.From, flags < 0 ? head.To : flags);
        }

        /// <summary>The AcDbTable header range before the first cell (171), so setting 342/343 never lands inside a cell's group 2 text chunk.</summary>
        private static DxfDimGroups.Range Head(DxfDimGroups g)
        {
            int firstCell = g.Find(171, g.Sub);
            return new DxfDimGroups.Range(g.Sub.From, firstCell < 0 ? g.Sub.To : firstCell);
        }

        /// <summary>A table made in code, now in its drawing: its first row merged across as AutoCAD's title, and drawn in its block.</summary>
        internal override void Appended(bool madeInCode)
        {
            // A copy of Clone appended by itself is given fields of its own, as AutoCAD 2021's deep clone gives them: its
            // cells name the original's, which within a drawing go with the original and in another are no fields at all.
            if (_clonedFields?.Count > 0)
            {
                Item.File.CopyClonedFields(_copiedFrom.Item.File, _copiedFrom, this, _clonedFields);
            }

            // In a drawing now, its style is its own: nothing keeps the drawing it was copied from, or what was read there.
            _clonedFields = null;
            _copiedFrom = null;
            List<HeldData> data = _copiedData;
            _copiedData = null;
            _layout = null;
            _pending.Clear();
            _styleFlags = null;
            _laidWords = null;

            if (!madeInCode)
            {
                BreakAsCopied();

                if (data != null)
                {
                    WriteHeldData(data);
                }

                return;
            }

            ShowWhatWasSetShown();

            if (NumColumns > 1 && !IsTitleSuppressed)
            {
                MergeCells(new DxfCellRange(0, 0, 0, NumColumns - 1));
            }

            string fresh = _freshPicture;
            _freshPicture = null;
            DrawPicture(fresh, true);
        }

        /// <summary>
        /// Whether this table is the one entity of the drawing that names its block, as <see cref="NamesAlone"/> tells it, the
        /// entities of the block itself passed over, which name no block of a table.
        /// </summary>
        private bool PictureAlone(DxfBlockTableRecord picture)
        {
            int count = 0;

            foreach (DxfBlockTableRecord owner in Item.File.Database.BlockTable)
            {
                if (ReferenceEquals(owner, picture))
                {
                    continue;
                }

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

                    if (
                        named != null
                        && string.Equals(named, picture.Name, StringComparison.OrdinalIgnoreCase)
                        && ++count > 1
                    )
                    {
                        return false;
                    }
                }
            }

            return count == 1;
        }

        /// <summary>The groups of a table made in code after its AcDbEntity: from R2007 on in form, as AutoCAD writes a new one.</summary>
        private static IEnumerable<DxfTypedValue> MadeGroups(
            GeoPoint3 position,
            int numRows,
            int numColumns,
            double rowHeight,
            double columnWidth
        )
        {
            Guard.Argument(
                Guard.IsFinite(position.X) && Guard.IsFinite(position.Y) && Guard.IsFinite(position.Z),
                nameof(position),
                "A table stands at a finite point."
            );

            if (numRows < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(numRows), numRows, "A table has one row or more.");
            }

            if (numColumns < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(numColumns),
                    numColumns,
                    "A table has one column or more."
                );
            }

            CheckCells(numRows, numColumns, nameof(numRows));
            Guard.Positive(rowHeight, nameof(rowHeight), "A row's height has to be a finite number above nought.");
            Guard.Positive(
                columnWidth,
                nameof(columnWidth),
                "A column's width has to be a finite number above nought."
            );
            string Text(double value) => Numbers.Exact(value + 0.0);
            var groups = new List<DxfTypedValue>
            {
                new DxfTypedValue(100, "AcDbBlockReference"),
                new DxfTypedValue(2, string.Empty),
                new DxfTypedValue(10, Text(position.X)),
                new DxfTypedValue(20, Text(position.Y)),
                new DxfTypedValue(30, Text(position.Z)),
                new DxfTypedValue(100, "AcDbTable"),
                new DxfTypedValue(280, "0"),
                new DxfTypedValue(11, "1.0"),
                new DxfTypedValue(21, "0.0"),
                new DxfTypedValue(31, "0.0"),
                new DxfTypedValue(90, "22"),
                new DxfTypedValue(91, numRows.ToString(CultureInfo.InvariantCulture)),
                new DxfTypedValue(92, numColumns.ToString(CultureInfo.InvariantCulture)),
                new DxfTypedValue(93, "0"),
                new DxfTypedValue(94, "0"),
                new DxfTypedValue(95, "0"),
                new DxfTypedValue(96, "0"),
            };

            for (int row = 0; row < numRows; row++)
            {
                groups.Add(new DxfTypedValue(141, AsReal(rowHeight)));
            }

            for (int column = 0; column < numColumns; column++)
            {
                groups.Add(new DxfTypedValue(142, AsReal(columnWidth)));
            }

            List<KeyValuePair<int, string>> cell = NewCell(true);

            for (int k = 0; k < numRows * numColumns; k++)
            {
                groups.AddRange(cell.Select(g => new DxfTypedValue(g.Key, g.Value)));
            }

            return groups;
        }

        /// <summary>
        /// The entities the table would be drawn with were its rows the heights given and the words of one cell left out, in no
        /// file and not in its block, in the system of the block placed at the table's point: what an editor typing in that cell
        /// previews, the table itself untouched. A table of rows 10, 9 and 9 given 10, 30 and 9, the words of its cell (1, 0)
        /// left out, is drawn with its second row 30 high and the third 21 lower than it stands.
        /// </summary>
        /// <param name="rowHeights">The height of each row, as many as the table has.</param>
        /// <param name="row">The row of the cell whose words are left out.</param>
        /// <param name="column">The column of the cell whose words are left out.</param>
        internal List<DxfEntity> PicturePreview(IReadOnlyList<double> rowHeights, int row, int column)
        {
            Guard.Argument(
                rowHeights != null && rowHeights.Count == NumRows,
                nameof(rowHeights),
                "A height is given for each row."
            );
            return Picture(rowHeights, row, column);
        }

        /// <summary>
        /// The entities the table is drawn with, in no file, in the system of the block placed at the table's point: fills, then
        /// lines, then texts and blocks; where heights are given, with those for the rows', and with the words of the cell
        /// (<paramref name="skipRow"/>, <paramref name="skipColumn"/>) left out. A cell whose field one of
        /// <paramref name="holders"/> holds is drawn with words, empty or not, and the pair is added to
        /// <paramref name="moves"/>.
        /// </summary>
        private List<DxfEntity> Picture(
            IReadOnlyList<double> heights = null,
            int skipRow = -1,
            int skipColumn = -1,
            Dictionary<string, DxfEntity> holders = null,
            List<KeyValuePair<DxfEntity, DxfEntity>> moves = null,
            List<RowAsk> asks = null,
            List<RowAsk> widths = null,
            List<RowAsk> slanted = null
        )
        {
            Layout layout = Read();
            DxfDatabase database = Item.File.Database;
            int rows = layout.Rows;
            int columns = layout.Columns;
            Frame(layout, out GeoVector3 normal, out GeoPoint3 origin, out GeoVector3 along, out GeoVector3 down);
            GeoPoint3 seenOrigin = WorldToOcs(normal, origin);
            GeoPoint3 tip = WorldToOcs(normal, origin.Add(along));
            double turn = Math.Atan2(tip.Y - seenOrigin.Y, tip.X - seenOrigin.X);

            // Where the rows being drawn stand: nought, but for the later pieces of a broken table.
            double shiftX = 0.0;
            double shiftY = 0.0;

            // A point of the table, so far along its rows and so far down them, in the block's system.
            GeoPoint3 At(double x, double y)
            {
                GeoPoint3 p = WorldToOcs(normal, origin.Add(along.Multiply(x + shiftX)).Add(down.Multiply(y + shiftY)));
                return new GeoPoint3(p.X - seenOrigin.X, p.Y - seenOrigin.Y, 0.0);
            }

            var xs = new double[columns + 1];
            var ys = new double[rows + 1];

            for (int c = 0; c < columns; c++)
            {
                xs[c + 1] = xs[c] + Real(layout.Groups, layout.ColumnAt[c]);
            }

            for (int r = 0; r < rows; r++)
            {
                ys[r + 1] = ys[r] + (heights != null ? heights[r] : Real(layout.Groups, layout.RowAt[r]));
            }

            // The top left cell of the block of merged cells each cell is in, by row * columns + column.
            int count = Math.Min(rows * columns, layout.CellStart.Count);
            int[] owner = Owners(layout);

            var kinds = RowKindsByPlace(rows);

            // The looks of each kind: the table's own, read once, else its style's.
            var colours = new PictureColours();
            string[][] style = StyleLooks();
            List<KeyValuePair<int, string>>[] own = OwnLooks(layout);
            string[][][] lines = StyleLines(colours);
            var styleColours = StyleColours();
            var ends = new string[3][][];
            // The kind whose formats of the table style a row takes (double lines, linetypes, margins): that of the built-in cell
            // style it is given, where its TABLECONTENT says so; its colours, lineweights and showing stay those of its place.
            var formatKinds = (int[])kinds.Clone();
            CellFormat[] formats = CellFormats(columns, formatKinds);
            CellFormat[] styled = StyleFormats();

            for (int kind = 0; kind < 3; kind++)
            {
                ends[kind] = new string[3][];

                for (int slot = 0; slot < KindLookCodes.Length; slot++)
                {
                    int code = KindLookCodes[slot];
                    int at = own[kind].FindIndex(g => g.Key == code);
                    style[kind][slot] = at >= 0 ? own[kind][at].Value : style[kind][slot];

                    if (code == 63 || code == 64)
                    {
                        // A true colour of the table's own, else the style's where the table gives the kind none.
                        DxfColor ofStyle = styleColours?[kind, code - 63];
                        style[kind][slot] =
                            at >= 0 ? colours.Text(style[kind][slot], OwnColour(layout, RowLooks[code] + kind))
                            : ofStyle != null && ofStyle.IsByColor ? colours.Text(ofStyle)
                            : style[kind][slot];
                    }
                }

                for (int part = 0; part < 3; part++)
                {
                    var given = new string[6];

                    for (int line = 0; line < 6; line++)
                    {
                        given[line] = TableLine(part, line, kind);

                        if (part == 0 && given[line] != null)
                        {
                            given[line] = colours.Text(given[line], OwnColour(layout, 100 + kind * 6 + line));
                        }
                    }

                    ends[kind][part] = new[] { given[0], given[2] };

                    // AutoCAD 2021 draws the table's own line down inside (4) only where the table says the same of its left or
                    // right; alone it is not drawn. Its own line across inside (1) it never draws: the top the table gives a kind
                    // is that of each row of the kind, and its bottom the bottom of each.
                    given[4] = given[3] == null && given[5] == null ? null : given[4];
                    given[1] = given[0] ?? given[2];

                    for (int line = 0; line < 6; line++)
                    {
                        lines[kind][part][line] = given[line] ?? lines[kind][part][line];
                    }
                }

                // The linetype, line style and spacing of the style's lines, after their colours, lineweights and showing.
                lines[kind] = new[]
                {
                    lines[kind][0],
                    lines[kind][1],
                    lines[kind][2],
                    styled[kind]?.Linetypes ?? new string[6],
                    styled[kind]?.LineStyles ?? new string[6],
                    styled[kind]?.Spacings ?? new string[6],
                };
            }

            var margins = new CellMarginRules(this, formats, styled, formatKinds, columns);
            bool up = FlowDirection == DxfFlowDirection.BottomToTop;
            var fills = new List<DxfEntity>();
            var laying = new Dictionary<string, (DxfFont Font, DxfFonts.Big Big)>(StringComparer.Ordinal);
            var texts = new List<DxfEntity>();
            List<PictureWindow> windows = PictureWindows(along, down, ys, out List<GeoVector3> pieces);

            foreach (
                (PictureWindow window, int k) in windows.SelectMany(w => Enumerable.Range(0, count).Select(k => (w, k)))
            )
            {
                if (owner[k] != k || k / columns < window.First || k / columns > window.Last)
                {
                    continue;
                }

                shiftX = window.X;
                shiftY = window.Y;
                int r0 = k / columns;
                int c0 = k % columns;
                int r1 = r0,
                    c1 = c0;

                while (r1 + 1 < rows && owner[(r1 + 1) * columns + c0] == k)
                {
                    r1++;
                }

                while (c1 + 1 < columns && owner[r0 * columns + c1 + 1] == k)
                {
                    c1++;
                }

                CellView cell = layout.CellAt(r0, c0);
                int kind = kinds[r0];
                CellFormat format = formats?[k];
                margins.Of(k, out double hMargin, out double vMargin);
                string Look(int code, int bit, int slot) =>
                    cell.Override(code, bit) is string given
                        ? (code == 63 || code == 64 ? colours.Text(given, cell.WithColour(code)) : given)
                        : style[kind][slot];
                double left = xs[c0],
                    right = xs[c1 + 1],
                    top = ys[r0],
                    bottom = ys[r1 + 1];

                if ((Look(283, 0x02, 3) ?? "1").Trim() == "0")
                {
                    var fill = new DxfSolid(At(left, top), At(left, bottom), At(right, top), At(right, bottom));
                    Paint(fill, colours.Of(WholeOf(Look(63, 0x04, 2), 7)));
                    fills.Add(fill);
                }

                // The content stands in from the cell's sides by the margins, as its alignment says, the top the cell's top as seen.
                int alignment = WholeOf(Look(170, 0x01, 0), kind == 2 ? 2 : 5);
                alignment = alignment >= 1 && alignment <= 9 ? alignment : 1;
                int across = (alignment - 1) % 3;
                int upDown = (alignment - 1) / 3;
                double x =
                    across == 0 ? left + hMargin
                    : across == 1 ? (left + right) / 2.0
                    : right - hMargin;
                double seenTop = up ? bottom : top;
                double sign = up ? -1.0 : 1.0;
                double y =
                    upDown == 0 ? seenTop + sign * vMargin
                    : upDown == 1 ? (top + bottom) / 2.0
                    : seenTop + sign * (bottom - top - vMargin);
                GeoPoint3 at = At(x, y);

                if (cell.Whole(171, 1) == 2)
                {
                    DxfBlockTableRecord block = GetBlockTableRecord(r0, c0);

                    if (block != null)
                    {
                        double scale = BlockScale(r0, c0);
                        double angle = BlockRotation(r0, c0);
                        GeoPoint3 place = at;

                        // The block's extents, not its insertion point, are aligned in the cell, in from its sides by the
                        // margins; a block fitted to its cell takes the scale that fits the box they fill, turned, in the cell
                        // less its margins: the wider of the box of the words of its definitions in their own fonts and in Arial.
                        if (TryBlockBoxes(block, r0, c0, out double[] ink, out double[] box))
                        {
                            if (cell.Whole(174, 0) != 0)
                            {
                                scale = FittedScale(
                                    Widest(ink, box),
                                    angle,
                                    right - left,
                                    bottom - top,
                                    hMargin,
                                    vMargin
                                ) ?? scale;
                            }

                            double[] seen = TurnedBox(box, scale, angle);

                            if (cell.Whole(174, 0) == 0)
                            {
                                asks?.Add(new RowAsk(r0, r1, seen[3] - seen[1] + 2.0 * vMargin));
                            }

                            double ix =
                                across == 0 ? x - seen[0]
                                : across == 1 ? x - (seen[0] + seen[2]) / 2.0
                                : x - seen[2];
                            double rise =
                                upDown == 0 ? seen[3]
                                : upDown == 1 ? (seen[1] + seen[3]) / 2.0
                                : seen[1];

                            // AutoCAD sets a block turned by exactly a quarter off that box by the block's own width and
                            // height, as it measured 90, 180 and 270 degrees.
                            double wide = scale * (box[2] - box[0]);
                            double high = scale * (box[3] - box[1]);
                            DxfRotationAngle quarter = Quarters(angle);

                            if (quarter == DxfRotationAngle.Degrees090)
                            {
                                rise += wide;
                            }
                            else if (quarter == DxfRotationAngle.Degrees180)
                            {
                                ix += wide;
                                rise += high;
                            }
                            else if (quarter == DxfRotationAngle.Degrees270)
                            {
                                ix += high;
                            }

                            place = At(ix, y + sign * rise);
                        }

                        if (scale > 0.0 && Guard.IsFinite(scale))
                        {
                            var insert = new DxfBlockReference(place, block)
                            {
                                Rotation = turn + angle,
                                ScaleFactors = new GeoVector3(scale, scale, scale),
                            };
                            Paint(insert, colours.Of(WholeOf(Look(64, 0x08, 4), 0)));
                            AddAttributes(insert, block, r0, c0);
                            texts.Add(insert);
                        }
                    }

                    continue;
                }

                string words = cell.Words();

                // A cell of a field may hold no text of its own: AutoCAD 2021 writes the words the field last showed.
                if (words.Length == 0 && cell.Head(344) != null)
                {
                    words = FieldWords(cell.Head(344));
                }

                DxfEntity holder = null;
                string fieldHandle = cell.Head(344)?.Trim();

                if (fieldHandle != null && holders != null && holders.TryGetValue(fieldHandle, out holder))
                {
                    holders.Remove(fieldHandle);
                }

                if ((words.Length == 0 && holder == null) || (r0 == skipRow && c0 == skipColumn))
                {
                    continue;
                }

                // Words turned a quarter run up or down their cell, and are as wide as it is high less its margins.
                double spin = BlockRotation(r0, c0);
                DxfRotationAngle quarters = Quarters(spin);
                double room =
                    quarters == DxfRotationAngle.Degrees090 || quarters == DxfRotationAngle.Degrees270
                        ? bottom - top - 2.0 * vMargin
                        : right - left - 2.0 * hMargin;
                double height =
                    Numbers.TryRead(Look(140, 0x20, 5), out double h) && Guard.IsFinite(h) && h > 0.0 ? h : 4.5;
                string styleName = DxfReader.NameOf(Look(7, 0x10, 1) ?? "Standard").Trim();
                DxfColor wordColour = colours.Of(WholeOf(Look(64, 0x08, 4), 0));
                var groups = new List<DxfTypedValue>
                {
                    new DxfTypedValue(62, wordColour.ColorIndex.ToString(CultureInfo.InvariantCulture)),
                    new DxfTypedValue(100, "AcDbMText"),
                    new DxfTypedValue(10, Numbers.Exact(at.X + 0.0)),
                    new DxfTypedValue(20, Numbers.Exact(at.Y + 0.0)),
                    new DxfTypedValue(30, "0"),
                    new DxfTypedValue(40, Numbers.Exact(height)),
                    new DxfTypedValue(41, Numbers.Exact(Math.Max(0.0, room) + 0.0)),
                    new DxfTypedValue(71, alignment.ToString(CultureInfo.InvariantCulture)),
                };

                // A true colour stands beside the index, among the groups of every entity.
                if (wordColour.IsByColor)
                {
                    groups.Insert(
                        1,
                        new DxfTypedValue(420, wordColour.ColorValue.ToString(CultureInfo.InvariantCulture))
                    );

                    if (!string.IsNullOrEmpty(wordColour.ColorName))
                    {
                        groups.Insert(2, new DxfTypedValue(430, wordColour.ColorName));
                    }
                }

                // Words of one piece of ASCII are written with the rest; others by Contents, in pieces as it writes them.
                string written = DxfReader.InCaretForm(words);
                bool onePiece = written.Length <= 250 && written.All(ch => ch >= ' ' && ch < 127);
                groups.Add(new DxfTypedValue(1, onePiece ? written : string.Empty));

                if (
                    styleName.Length > 0
                    && !string.Equals(styleName, "Standard", StringComparison.OrdinalIgnoreCase)
                    && database.TextStyleTable.Has(styleName)
                )
                {
                    groups.Add(new DxfTypedValue(7, styleName));
                }

                DxfMText mtext = DxfMText.OfGroups(groups);

                if (!onePiece)
                {
                    mtext.Contents = words;
                }

                // Words turned in their cell stand in from its sides by the box they fill turned, as AutoCAD 2021 lays them:
                // "Hg" 2 high turned a quarter in a cell of top left alignment has its box's left and top at the margins.
                mtext.MeasuredIn = database;

                if (asks != null && words.Length > 0)
                {
                    (double high, double wide) = WordsNeed(k, words, mtext, spin, styleName, laying);

                    if (high > 0.0)
                    {
                        asks.Add(new RowAsk(r0, r1, high + 2.0 * vMargin));
                    }

                    if (wide > 0.0)
                    {
                        // Words turned a quarter ask their column alone.
                        (high > 0.0 ? slanted : widths).Add(new RowAsk(c0, c1, wide + 2.0 * hMargin));
                    }
                }

                if (spin != 0.0)
                {
                    double[] turned = TurnedWords(mtext, spin);
                    double aside =
                        across == 0 ? turned[0]
                        : across == 1 ? (turned[0] + turned[2]) / 2.0
                        : turned[2];
                    double rise =
                        upDown == 0 ? turned[3]
                        : upDown == 1 ? (turned[1] + turned[3]) / 2.0
                        : turned[1];
                    mtext.Location = At(x - aside, y + sign * rise);
                }

                if (turn + spin != 0.0)
                {
                    mtext.Rotation = turn + spin;
                }

                if (holder != null)
                {
                    moves.Add(new KeyValuePair<DxfEntity, DxfEntity>(holder, mtext));
                }

                texts.Add(mtext);
            }

            // The first cell of each row, whatever it holds and whatever merge hides it, asks one line of its text height for
            // its row alone.
            for (int r = 0; asks != null && r < rows && r * columns < count; r++)
            {
                CellView first = layout.CellAt(r, 0);
                string given = first.Override(140, 0x20) ?? style[kinds[r]][5];
                double line = Numbers.TryRead(given, out double h) && Guard.IsFinite(h) && h > 0.0 ? h : 4.5;
                margins.Of(r * columns, out _, out double vMargin);
                asks.Add(new RowAsk(r, r, line * 4.0 / 3.0 + 2.0 * vMargin));
            }

            // All on the table's layer, as AutoCAD 2021 draws them, and transparent by block; the words and the blocks of its
            // linetype and lineweight, the fills of its linetype; the lines not drawn on Defpoints. AutoCAD ends every table's
            // lines with one of no length there, not visible, at the table's point.
            string layer = Layer;
            string linetype = Linetype;
            DxfLineWeight weight = LineWeight;

            foreach (DxfEntity text in texts)
            {
                text.Linetype = linetype;
                text.LineWeight = weight;
            }

            foreach (DxfEntity fill in fills)
            {
                fill.Linetype = linetype;
            }

            var parts = new List<DxfEntity>(fills.Count + texts.Count + rows + columns + 3);
            parts.AddRange(fills);

            foreach (PictureWindow window in windows)
            {
                shiftX = window.X;
                shiftY = window.Y;
                parts.AddRange(
                    GridLines(
                        layout,
                        window.First,
                        window.Last + 1,
                        columns,
                        xs,
                        ys,
                        owner,
                        kinds,
                        formatKinds,
                        lines,
                        ends,
                        formats,
                        At,
                        colours
                    )
                );
            }

            parts.AddRange(texts);

            foreach (DxfEntity part in parts)
            {
                // The lines not drawn are on Defpoints already.
                part.Layer = part is DxfLine && part.Layer == Defpoints ? Defpoints : layer;
            }

            // Each piece of a broken table ends with one of its own.
            foreach (GeoVector3 piece in pieces)
            {
                shiftX = piece.X;
                shiftY = piece.Y;
                parts.Add(
                    new DxfLine(At(0.0, 0.0), At(0.0, 0.0))
                    {
                        Color = DxfColor.OfIndex(8),
                        LineWeight = DxfLineWeight.LineWeight000,
                        Layer = Defpoints,
                        Visible = false,
                    }
                );
            }

            // Transparency came with R2004.
            if (Item.File.Supports(1018))
            {
                foreach (DxfEntity part in parts)
                {
                    part.Transparency = DxfTransparency.ByBlock;
                }
            }

            return parts;
        }

        // A run of rows drawn together: the labels of a piece, or its rows; and how far from their place in the whole table.
        private struct PictureWindow
        {
            internal int First;
            internal int Last;
            internal double X;
            internal double Y;
        }

        // The runs of rows the table is drawn by, all of them as they stand where it is not broken, and where each piece
        // stands, along the rows and down them.
        private List<PictureWindow> PictureWindows(
            GeoVector3 along,
            GeoVector3 down,
            double[] ys,
            out List<GeoVector3> pieces
        )
        {
            var windows = new List<PictureWindow>();
            pieces = new List<GeoVector3>();
            List<BreakPiece> broken = BreakPieces();
            GeoVector3 x = DxfOcsTransform.Normalized(along);
            GeoVector3 y = DxfOcsTransform.Normalized(down);

            foreach (BreakPiece piece in broken)
            {
                double dx = piece.Offset.DotProduct(x);
                double dy = piece.Offset.DotProduct(y);
                pieces.Add(new GeoVector3(dx, dy, 0.0));
                double high = 0.0;

                // Every piece repeats the rows before the first one's: the labels.
                foreach ((int first, int last) in new[] { (0, broken[0].First - 1), (piece.First, piece.Last) })
                {
                    if (last >= first)
                    {
                        windows.Add(
                            new PictureWindow
                            {
                                First = first,
                                Last = last,
                                X = dx,
                                Y = dy + high - ys[first],
                            }
                        );
                        high += ys[last + 1] - ys[first];
                    }
                }
            }

            return windows;
        }

        /// <summary>
        /// The words the field of a handle last showed (<see cref="DxfField.ShownValue"/>), or for a text with fields in it
        /// that keeps none, its code with each field's place taken by that field's words. Empty where the handle names no field.
        /// </summary>
        private string FieldWords(string handle)
        {
            DxfItem item = Item.File.ObjectItem(handle);

            if (item?.Type != "FIELD")
            {
                return string.Empty;
            }

            var field = (DxfField)OfObject(item);
            string words = field.ShownValue();

            if (words.Length == 0 && field.IsTextField)
            {
                words = field.GetFieldCode();
                DxfField[] children = field.GetChildren();

                for (int i = 0; i < children.Length; i++)
                {
                    words = words.Replace(
                        "%<\\_FldIdx " + i.ToString(CultureInfo.InvariantCulture) + ">%",
                        DxfDBText.AsContents(children[i]?.ShownValue() ?? string.Empty)
                    );
                }
            }
            else if (!field.IsTextField)
            {
                words = DxfDBText.AsContents(words);
            }

            return DxfReader.Decode(DxfReader.Carets(words));
        }

        /// <summary>
        /// The box the words of a text not turned, standing at a point, fill once turned about that point, from the point: its
        /// least x and y and its greatest x and y. The words are wrapped in the text's width; those the drawing's fonts do not
        /// measure are taken as one line of their height and no length. A word of no space and no format code longer than the
        /// width is taken as broken between its letters into as many lines as it needs (<see cref="Broken"/>).
        /// </summary>
        private static double[] TurnedWords(DxfMText mtext, double angle)
        {
            double height = mtext.TextHeight;
            int held = (int)mtext.Attachment - 1;
            DxfMText measured = Broken(mtext) ?? mtext;
            double length = measured.ActualWidth;
            double high = measured.ActualHeight;

            // Words of a style of a width factor or an oblique angle are measured as a table's cell's alone.
            if (
                !(length > Tolerance.Default.EqualPoint && high > Tolerance.Default.EqualPoint)
                && !mtext.TryLaidSize(out length, out high, true)
            )
            {
                length = 0.0;
                high = height;
            }
            else
            {
                // AutoCAD 2021 gives the words 0.1 more than they measure along their line: "Hg" 2 high in txt.shx, 3.333
                // wide, is laid in its cell as 3.433, and "r2c1" 0.18 high, 0.6 wide, as 0.7.
                length += 0.1;
            }

            double left = -(held % 3) * length / 2.0;
            double top = (held / 3) * high / 2.0;
            var words = new[] { left, top - high, left + length, top };

            return TurnedBox(words, 1.0, angle);
        }

        /// <summary>
        /// The text as AutoCAD 2021 lays words too long for its cell: each starts a line of its own and is broken between its
        /// letters, each piece the most letters that fit the text's width, one at least; the words after it go on from its last
        /// piece. "ABCDEFGHIJKLMNOPQRSTUVWXYZABCDEFGHIJKL" 2 high in txt.shx, 75.33 long, in a width of 29.88 is three lines;
        /// "ii epsilonepsilon" in arial.ttf 4.5 high and 12 wide is five. Null for a text of format codes other than <c>\P</c>,
        /// and one whose words all fit.
        /// </summary>
        private static DxfMText Broken(DxfMText mtext)
        {
            string text = mtext.Contents;
            double room = mtext.Width;
            double slack = Tolerance.Default.EqualPoint;

            if (
                !(room > slack)
                || text.Length < 2
                || text.Replace("\\P", " ").IndexOfAny(new[] { '\\', '{', '}', '^', '%' }) >= 0
                || !(mtext.ActualWidth > room + slack)
            )
            {
                return null;
            }

            var probe = (DxfMText)mtext.Clone();
            probe.MeasuredIn = mtext.MeasuredIn;
            probe.Width = 0.0;

            bool TooLong(string word)
            {
                probe.Contents = word;
                return probe.ActualWidth > room + slack;
            }

            bool broke = false;
            var paragraphs = new List<string>();

            foreach (string paragraph in text.Split(new[] { "\\P" }, StringSplitOptions.None))
            {
                var made = new StringBuilder();

                foreach (string word in paragraph.Split(' '))
                {
                    if (word.Length < 2 || !TooLong(word))
                    {
                        made.Append(made.Length == 0 ? word : " " + word);
                        continue;
                    }

                    broke = true;
                    made.Append(made.Length == 0 ? string.Empty : "\\P");

                    for (int from = 0; from < word.Length; )
                    {
                        // The longest piece from here that fits, found by halving; one letter where none does.
                        int fits = 1,
                            over = word.Length - from + 1;

                        while (over - fits > 1)
                        {
                            int half = (fits + over) / 2;

                            if (TooLong(word.Substring(from, half)))
                            {
                                over = half;
                            }
                            else
                            {
                                fits = half;
                            }
                        }

                        made.Append(from == 0 ? string.Empty : "\\P").Append(word, from, fits);
                        from += fits;
                    }
                }

                paragraphs.Add(made.ToString());
            }

            if (!broke)
            {
                return null;
            }

            probe.Width = room;
            probe.Contents = string.Join("\\P", paragraphs);
            return probe;
        }

        /// <summary>
        /// The boxes the entities of a block fill in its own system, from its base point, as AutoCAD lays a block cell out by:
        /// the least x and y and the greatest x and y of the extents of its entities, an attribute definition among them as
        /// the cell shows it (<see cref="AttributeExtents"/>). <paramref name="ink"/> counts a definition's words in the font of
        /// its own style, as AutoCAD fits a block to its cell; <paramref name="arial"/> counts those of a definition that is not
        /// constant in Arial, as AutoCAD asks the room it takes and aligns the block in its cell by: the two are one box for a
        /// block with no such definition. False where the block holds no entity with extents.
        /// </summary>
        private bool TryBlockBoxes(DxfBlockTableRecord block, int row, int column, out double[] ink, out double[] arial)
        {
            ink = null;
            arial = null;

            foreach (DxfEntity entity in block)
            {
                GeoAabb3 own;
                GeoAabb3 wide;

                try
                {
                    if (entity is DxfAttributeDefinition definition)
                    {
                        if (!AttributeExtents(definition, row, column, out own, out wide))
                        {
                            continue;
                        }
                    }
                    else
                    {
                        own = wide = entity.GeometricExtents;
                    }
                }
                catch (InvalidOperationException)
                {
                    continue;
                }

                Include(ref ink, own);
                Include(ref arial, wide);
            }

            if (ink == null)
            {
                return false;
            }

            GeoPoint3 origin = block.Origin;

            foreach (double[] box in new[] { ink, arial })
            {
                box[0] -= origin.X;
                box[1] -= origin.Y;
                box[2] -= origin.X;
                box[3] -= origin.Y;
            }

            return true;
        }

        /// <summary>A box widened to hold the extents given; made of them where it is null.</summary>
        private static void Include(ref double[] box, GeoAabb3 extents)
        {
            if (box == null)
            {
                box = new[] { extents.Min.X, extents.Min.Y, extents.Max.X, extents.Max.Y };
                return;
            }

            box[0] = Math.Min(box[0], extents.Min.X);
            box[1] = Math.Min(box[1], extents.Min.Y);
            box[2] = Math.Max(box[2], extents.Max.X);
            box[3] = Math.Max(box[3], extents.Max.Y);
        }

        /// <summary>
        /// The boxes an attribute definition of a block cell's block fills, as AutoCAD 2021 counts it in the block's extents
        /// (probed in its console with margins 1.5): the box of the words the cell shows for it, those the cell gives it
        /// (<see cref="GetBlockAttributeValue"/>) or, where it gives none, the definition's own, measured as
        /// <see cref="DxfDBText.GeometricExtents"/> measures a text in the fonts of the drawing (<paramref name="ink"/>), and
        /// the same words measured in Arial (<paramref name="arial"/>), which AutoCAD asks the room of a definition that is not
        /// constant by, whatever the font of its style: "AB" of 2.5 high is 4.17 wide in txt.shx and 4.66 in Arial. A definition
        /// drawn from the block's own words (a constant one) counts them in its own font in both; one that is invisible, and
        /// one whose words are empty, count nothing. False for those, and where the words cannot be measured (no font found, or
        /// lines of an MTEXT); where the drawing finds no arial.ttf the two boxes are one.
        /// </summary>
        private bool AttributeExtents(
            DxfAttributeDefinition definition,
            int row,
            int column,
            out GeoAabb3 ink,
            out GeoAabb3 arial
        )
        {
            ink = arial = default(GeoAabb3);

            if (definition.Invisible)
            {
                return false;
            }

            string words = definition.Constant ? null : GetBlockAttributeValue(row, column, definition);
            words = words ?? definition.TextString;

            if (words.Length == 0)
            {
                return false;
            }

            var shown = (DxfAttributeDefinition)definition.Clone();
            shown.TextString = words;
            ink = shown.GeometricExtents;
            arial = !definition.Constant && shown.TryArialExtents(out GeoAabb3 measured) ? measured : ink;
            return true;
        }

        /// <summary>The box of a block's extents scaled and turned about its base point: the least x and y and the greatest x and y of their four corners.</summary>
        private static double[] TurnedBox(double[] box, double scale, double angle)
        {
            double cos = Math.Cos(angle);
            double sin = Math.Sin(angle);
            double[] turned = null;

            for (int corner = 0; corner < 4; corner++)
            {
                double x = box[(corner & 1) == 0 ? 0 : 2];
                double y = box[(corner & 2) == 0 ? 1 : 3];
                double tx = scale * (x * cos - y * sin);
                double ty = scale * (x * sin + y * cos);

                if (turned == null)
                {
                    turned = new[] { tx, ty, tx, ty };
                    continue;
                }

                turned[0] = Math.Min(turned[0], tx);
                turned[1] = Math.Min(turned[1], ty);
                turned[2] = Math.Max(turned[2], tx);
                turned[3] = Math.Max(turned[3], ty);
            }

            return turned;
        }

        /// <summary>
        /// The scale that fits a block's extents, turned, into a cell less its margins, as AutoCAD fits a block cell: the least of
        /// the cell's width less its two margins over the box's width and its height less its two over the box's height;
        /// null where the box has no width or no height, or the cell holds none within its margins.
        /// </summary>
        private static double? FittedScale(
            double[] box,
            double angle,
            double width,
            double height,
            double hMargin,
            double vMargin
        )
        {
            double[] unit = TurnedBox(box, 1.0, angle);
            double wide = unit[2] - unit[0];
            double high = unit[3] - unit[1];
            double slack = Tolerance.Default.EqualPoint;

            // A block flat one way, a single line, is not fitted: it keeps its scale, as AutoCAD 2021 draws it.
            if (!(wide > slack && high > slack))
            {
                return null;
            }

            double fit = Math.Min((width - 2.0 * hMargin) / wide, (height - 2.0 * vMargin) / high);
            return fit > 0.0 && Guard.IsFinite(fit) ? fit : (double?)null;
        }

        /// <summary>
        /// The width and height a block cell's block asks of its cell without its margins, as AutoCAD grows its row and column
        /// to hold it: the box its extents fill at the cell's scale and turn, the words of its definitions in Arial. False for a
        /// cell that holds no block, one fitted to its cell, which asks nothing, and a block with no extents.
        /// </summary>
        internal bool TryBlockSize(int row, int column, out double width, out double height)
        {
            width = 0.0;
            height = 0.0;
            CellView cell = Cell(row, column);

            if (cell.Whole(171, 1) != (int)DxfTableCellType.BlockCell || cell.Whole(174, 0) != 0)
            {
                return false;
            }

            DxfBlockTableRecord block = GetBlockTableRecord(row, column);

            if (block == null || !TryBlockBoxes(block, row, column, out _, out double[] box))
            {
                return false;
            }

            double[] seen = TurnedBox(box, BlockScale(row, column), BlockRotation(row, column));
            width = seen[2] - seen[0];
            height = seen[3] - seen[1];
            return true;
        }

        /// <summary>
        /// The width and height a block cell's block fitted to its cell asks of the cell at the scale one pass of AutoCAD's layout
        /// fits it at, without its margins: the box of its extents with its definitions' words in Arial, turned, at the scale that
        /// fits the box of the words in their own fonts into the cell as it stands (probed in AutoCAD 2021's console: a block 20
        /// by 10 with "AB" of 2.5 high at x 22 in a cell 40 wide makes the scale 37 over 26.17, 1.41401, and widens the column to
        /// hold 26.66 of Arial at that scale, 40.69607). <paramref name="scale"/> is that scale; <paramref name="laid"/> the one
        /// <see cref="RecomputeTableBlock"/> fits the block at in the cell as it stands, by the wider of the two boxes, which is
        /// <paramref name="scale"/> where the cell has been widened for the block as above and is its own where it has not. False
        /// for a cell that holds no block or one that is not fitted, and a block with no extents.
        /// </summary>
        internal bool TryFittedSize(
            int row,
            int column,
            out double width,
            out double height,
            out double scale,
            out double laid
        )
        {
            width = 0.0;
            height = 0.0;
            scale = 0.0;
            laid = 0.0;
            CellView cell = Cell(row, column);

            if (cell.Whole(171, 1) != (int)DxfTableCellType.BlockCell || cell.Whole(174, 0) == 0)
            {
                return false;
            }

            DxfBlockTableRecord block = GetBlockTableRecord(row, column);

            if (block == null || !TryBlockBoxes(block, row, column, out double[] ink, out double[] arial))
            {
                return false;
            }

            DxfCellRange range = GetMergeRange(row, column);
            double wide = 0.0;
            double high = 0.0;

            for (int c = range.LeftColumn; c <= range.RightColumn; c++)
            {
                wide += ColumnWidth(c);
            }

            for (int r = range.TopRow; r <= range.BottomRow; r++)
            {
                high += RowHeight(r);
            }

            double angle = BlockRotation(row, column);
            double? fit = FittedScale(ink, angle, wide, high, HorizontalCellMargin, VerticalCellMargin);

            if (!fit.HasValue)
            {
                return false;
            }

            scale = fit.Value;
            laid = FittedScale(Widest(ink, arial), angle, wide, high, HorizontalCellMargin, VerticalCellMargin)
                ?? scale;
            double[] seen = TurnedBox(arial, scale, angle);
            width = seen[2] - seen[0];
            height = seen[3] - seen[1];
            return true;
        }

        /// <summary>The box that holds both the boxes given: the least of their lower corners and the greatest of their upper.</summary>
        private static double[] Widest(double[] one, double[] other) =>
            new[]
            {
                Math.Min(one[0], other[0]),
                Math.Min(one[1], other[1]),
                Math.Max(one[2], other[2]),
                Math.Max(one[3], other[3]),
            };

        /// <summary>
        /// Gives an INSERT just made for a block cell its attributes, as AutoCAD 2021 draws them in the table's block: an ATTRIB
        /// for each definition of the block that is not constant, an invisible one too, in the order of the block, filled from the
        /// definition as the INSERT command fills one and placed by the INSERT's transformation, its words the value the cell
        /// gives the definition (<see cref="GetBlockAttributeValue"/>) or the definition's own.
        /// </summary>
        private void AddAttributes(DxfBlockReference insert, DxfBlockTableRecord block, int row, int column)
        {
            foreach (DxfEntity entity in block)
            {
                if (!(entity is DxfAttributeDefinition definition) || definition.Constant)
                {
                    continue;
                }

                var attribute = new DxfAttributeReference();
                attribute.SetAttributeFromBlock(definition, insert.BlockTransform);
                string value = GetBlockAttributeValue(row, column, definition);

                if (value != null)
                {
                    attribute.TextString = value;
                }

                insert.AttributeCollection.AppendAttribute(attribute);
            }
        }

        /// <summary>
        /// The lines of the grid: along each line across between rows (and down between columns), the run of cells' edges of one
        /// look drawn as one LINE, an edge inside a block of merged cells not drawn. The edge between two cells takes the lower (or
        /// right) cell's own top (or left), else the other's own bottom (or right), the top and left of a merged block being its
        /// first cell's all along; else the table's own of the lower cell's row kind, or between two kinds its own bottom of the
        /// upper (<paramref name="ends"/>, the table's own top and bottom of each kind), else its style's. A line no cell says of is not drawn, and
        /// lies on Defpoints, where the style of either cell hides it. The line of a style is: a row's top line where it is the first of its kind, its
        /// bottom where the last, else its line inside; a column's left at the table's left, its right at its right. A double
        /// line is two lines, half its spacing to each side, their ends at each corner of the grid moved as
        /// <see cref="Trim"/> says.
        /// </summary>
        private IEnumerable<DxfEntity> GridLines(
            Layout layout,
            int first,
            int rows,
            int columns,
            double[] xs,
            double[] ys,
            int[] owner,
            int[] kinds,
            int[] formatKinds,
            string[][][] style,
            string[][][] ends,
            CellFormat[] formats,
            Func<double, double, GeoPoint3> at,
            PictureColours colours
        )
        {
            var made = new List<DxfEntity>();
            int count = Math.Min(rows * columns, layout.CellStart.Count);

            // Each cell's own edges, read once: whether it holds each of its four, top, right, bottom and left, and the colour,
            // lineweight and showing it gives each.
            // And the linetype, line style and spacing of the edges it gives them (3, 4 and 5), from its TABLECONTENT.
            var holds = new bool[count * 4];
            var texts = new string[count * 24];
            int[] lineOfSide = { 0, 5, 2, 3 };

            for (int k = 0; k < count; k++)
            {
                CellView cell = layout.CellAt(k / columns, k % columns);

                for (int edge = 0; edge < 4; edge++)
                {
                    bool held = cell.HoldsEdge(edge);
                    holds[4 * k + edge] = held;

                    for (int part = 0; part < 3 && held; part++)
                    {
                        string text = cell.EdgeText(edge, part);
                        texts[24 * k + 6 * edge + part] =
                            part == 0 && text != null ? colours.Text(text, cell.WithColour(EdgeCodes[0][edge])) : text;
                    }

                    CellFormat format = formats?[k];

                    if (format != null)
                    {
                        int line = lineOfSide[edge];
                        texts[24 * k + 6 * edge + 3] = format.Linetypes[line];
                        texts[24 * k + 6 * edge + 4] = format.LineStyles[line];
                        texts[24 * k + 6 * edge + 5] = format.Spacings[line];
                        holds[4 * k + edge] |=
                            format.Linetypes[line] != null
                            || format.LineStyles[line] != null
                            || format.Spacings[line] != null;
                    }
                }
            }

            // The own text of a part of an edge of a cell, as EdgeOverride reads it: the line between two cells is the edge of
            // the one below or right of it where that holds it, else the other's. The top and left of a merged block are its
            // first cell's all along, as AutoCAD 2021 draws them, its bottom and right those of each cell along them, or on the
            // table's own edge those of the first cell along it.
            string Held(int row, int column, int edge, int part)
            {
                if (edge == 0 || edge == 3)
                {
                    int block = owner[row * columns + column];
                    row = block / columns;
                    column = block % columns;
                }
                else if (edge == 2 && row == rows - 1)
                {
                    column = owner[row * columns + column] % columns;
                }
                else if (edge == 1 && column == columns - 1)
                {
                    row = owner[row * columns + column] / columns;
                }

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
                int own = row * columns + column;
                int beside = r >= 0 && r < rows && c >= 0 && c < columns ? r * columns + c : -1;

                // A cell covered by another block speaks for that block through its first cell, not through itself.
                if (beside >= 0 && owner[beside] != beside && owner[beside] != owner[own])
                {
                    beside = -1;
                }
                bool ownFirst = edge == 0 || edge == 3;
                int first = ownFirst ? own : beside;
                int then = ownFirst ? beside : own;
                int firstEdge = ownFirst ? edge : (edge + 2) % 4;
                int thenEdge = ownFirst ? (edge + 2) % 4 : edge;

                // Each property by itself: one cell may give the edge its colour and the other its lineweight.
                string given =
                    first >= 0 && first < count && holds[4 * first + firstEdge]
                        ? texts[24 * first + 6 * firstEdge + part]
                        : null;
                return given
                    ?? (
                        then >= 0 && then < count && holds[4 * then + thenEdge]
                            ? texts[24 * then + 6 * thenEdge + part]
                            : null
                    );
            }

            // The line style of an edge of a cell: of its row's kind, the line along the top, bottom, left or right, else inside.
            int LineOfEdge(int[] of, int row, int column, int edge)
            {
                int kind = of[row];
                return edge == 0 ? (row == 0 || of[row - 1] != kind ? 0 : 1)
                    : edge == 2 ? (row == rows - 1 || of[row + 1] != kind ? 2 : 1)
                    : edge == 3 ? (column == 0 ? 3 : 4)
                    : (column == columns - 1 ? 5 : 4);
            }

            // The look of the line on an edge of a cell, drawn or not, its colour index and lineweight: that of the override
            // either cell on it holds, else the style's of this cell; hidden where no override says and the style of either
            // cell hides it, as AutoCAD 2021 hides the line between a header and data whichever of the two styles does.
            Edge Of(int row, int column, int edge)
            {
                int kind = kinds[row];
                int line = LineOfEdge(kinds, row, column, edge);

                // Between two kinds of row the table's own top of the lower, else its own bottom of the upper.
                string Between(int part) =>
                    edge == 0 && row > 0 && kinds[row - 1] != kind
                        ? ends[kind][part][0] ?? ends[kinds[row - 1]][part][1]
                        : null;

                // AutoCAD 2021 draws the line between two kinds of row, where the style gives the top of the lower one by block
                // (its colour, its lineweight), as the bottom of the upper one: a red bottom of the header under a data whose
                // top is by block is a red line.
                string Styled(int part)
                {
                    int none = part == 0 ? 0 : -2;
                    bool between = part < 2 && edge == 0 && row > 0 && kinds[row - 1] != kind;
                    return between && WholeOf(style[kind][part][line], none) == none
                        ? style[kinds[row - 1]][part][2]
                        : style[kind][part][line];
                }

                string Part(int part) =>
                    Held(row, column, edge, part) ?? Across(row, column, edge, part) ?? Between(part) ?? Styled(part);
                string shown = Held(row, column, edge, 2) ?? Across(row, column, edge, 2) ?? Between(2);

                if (shown == null)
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
                    bool hidden = WholeOf(style[kind][2][line], 1) == 0;

                    if (r >= 0 && r < rows && c >= 0 && c < columns)
                    {
                        hidden |= WholeOf(style[kinds[r]][2][LineOfEdge(kinds, r, c, (edge + 2) % 4)], 1) == 0;
                    }

                    shown = hidden ? "0" : "1";
                }

                // Between two kinds of row a line the lower one's style says nothing of is the bottom of the upper one's: the
                // line under a title given double lines is double.
                int formatKind = formatKinds[row];
                string Format(int part) =>
                    Held(row, column, edge, part)
                    ?? Across(row, column, edge, part)
                    ?? style[formatKind][part][LineOfEdge(formatKinds, row, column, edge)]
                    ?? (
                        edge == 0 && row > 0 && formatKinds[row - 1] != formatKind
                            ? style[formatKinds[row - 1]][part][2]
                            : null
                    );
                double half = 0.0;

                if (WholeOf(Format(4), 1) == 2)
                {
                    half =
                        Numbers.TryRead(Format(5), out double spacing) && Guard.IsFinite(spacing) && spacing > 0.0
                            ? spacing / 2.0
                            : 0.0;
                }

                // A line that is not drawn is drawn all the same as AutoCAD 2021 draws it, to be seen and not plotted: all of one
                // look, on the layer Defpoints. One that is double shapes the lines that meet it all the same.
                if (WholeOf(shown, 1) == 0)
                {
                    return new Edge(false, 8, 0, "ByBlock", 0.0, half);
                }

                string linetype = Format(3);

                return new Edge(
                    true,
                    WholeOf(Part(0), 0),
                    WholeOf(Part(1), (int)DxfLineWeight.ByBlock),
                    linetype != null && NameOfLinetype(linetype) is string name ? name : "ByBlock",
                    half,
                    half
                );
            }

            Dictionary<string, string> linetypes = null;

            string NameOfLinetype(string handle)
            {
                linetypes = linetypes ?? LinetypeNames();
                return linetypes.TryGetValue(handle, out string name) ? name : null;
            }

            // The override the cell across an edge holds of it, where a merged block's first cell gives it for the block.
            string Across(int row, int column, int edge, int part)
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
                return r >= 0 && r < rows && c >= 0 && c < columns ? Held(r, c, (edge + 2) % 4, part) : null;
            }

            // The edge of the grid across (between rows r - 1 and r, along column c) and down (between columns c - 1 and c,
            // along row r); null for one inside a block of merged cells, and past the grid.
            var across = new Edge?[rows + 1, columns];
            var down = new Edge?[columns + 1, rows];

            for (int r = first; r <= rows; r++)
            {
                for (int c = 0; c < columns; c++)
                {
                    if (!(r > first && r < rows && owner[(r - 1) * columns + c] == owner[r * columns + c]))
                    {
                        across[r, c] = r < rows ? Of(r, c, 0) : Of(r - 1, c, 2);
                    }
                }
            }

            for (int c = 0; c <= columns; c++)
            {
                for (int r = first; r < rows; r++)
                {
                    if (!(c > 0 && c < columns && owner[r * columns + c - 1] == owner[r * columns + c]))
                    {
                        down[c, r] = c < columns ? Of(r, c, 3) : Of(r, c - 1, 1);
                    }
                }
            }

            // The edge at a corner, as the lines that meet it see it: one inside a block of merged cells is there all the same,
            // drawn by no line; none past the grid.
            var inside = new Edge(false, 8, 0, "ByBlock", 0.0, 0.0);
            Edge? Level(int r, int c) => c >= 0 && c < columns ? across[r, c] ?? inside : (Edge?)null;
            Edge? Upright(int c, int r) => r >= first && r < rows ? down[c, r] ?? inside : (Edge?)null;
            var runs = new List<Run>();

            // The last piece of the line on each side of the grid line, its place among the runs; -1 where there is none.
            int[] last = { -1, -1 };

            // Across: along each line between rows, column by column, the lines on its upper side (-1) and lower (1) apart.
            for (int r = first; r <= rows; r++)
            {
                last[0] = last[1] = -1;

                for (int c = 0; c < columns; c++)
                {
                    if (across[r, c] is Edge here)
                    {
                        for (int side = -1; side <= 1; side += 2)
                        {
                            Edge? upLeft = Upright(c, r - 1),
                                downLeft = Upright(c, r),
                                upRight = Upright(c + 1, r - 1),
                                downRight = Upright(c + 1, r);
                            double from =
                                xs[c]
                                + Trim(
                                    here,
                                    side < 0 ? upLeft : downLeft,
                                    side < 0 ? downLeft : upLeft,
                                    Level(r, c - 1),
                                    side < 0
                                );
                            double to =
                                xs[c + 1]
                                - Trim(
                                    here,
                                    side < 0 ? upRight : downRight,
                                    side < 0 ? downRight : upRight,
                                    Level(r, c + 1),
                                    side < 0
                                );

                            Add(runs, ref last[(side + 1) / 2], here, ys[r] + side * here.Half, from, to, true);

                            if (!(here.Half > 0.0))
                            {
                                break;
                            }
                        }
                    }
                }

                foreach (Run run in runs)
                {
                    made.Add(LineOf(at(run.From, run.At), at(run.To, run.At), run.Look, colours));
                }

                runs.Clear();
            }

            // Down: along each line between columns, row by row, the lines on its left side (-1) and right (1) apart.
            for (int c = 0; c <= columns; c++)
            {
                last[0] = last[1] = -1;

                for (int r = first; r < rows; r++)
                {
                    if (down[c, r] is Edge here)
                    {
                        for (int side = -1; side <= 1; side += 2)
                        {
                            Edge? leftAbove = Level(r, c - 1),
                                rightAbove = Level(r, c),
                                leftBelow = Level(r + 1, c - 1),
                                rightBelow = Level(r + 1, c);
                            double from =
                                ys[r]
                                + Trim(
                                    here,
                                    side < 0 ? leftAbove : rightAbove,
                                    side < 0 ? rightAbove : leftAbove,
                                    Upright(c, r - 1),
                                    side < 0
                                );
                            double to =
                                ys[r + 1]
                                - Trim(
                                    here,
                                    side < 0 ? leftBelow : rightBelow,
                                    side < 0 ? rightBelow : leftBelow,
                                    Upright(c, r + 1),
                                    side < 0
                                );

                            // The pieces of the right line of a double one AutoCAD 2021 leaves each to its row.
                            bool joined = side < 0 || !(here.Half > 0.0);
                            Add(runs, ref last[(side + 1) / 2], here, xs[c] + side * here.Half, from, to, joined);

                            if (!(here.Half > 0.0))
                            {
                                break;
                            }
                        }
                    }
                }

                foreach (Run run in runs)
                {
                    made.Add(LineOf(at(run.At, run.From), at(run.At, run.To), run.Look, colours));
                }

                runs.Clear();
            }

            return made;
        }

        /// <summary>
        /// How far from a corner of the grid a line of an edge begins, along the edge (less than nought: beyond the corner), as
        /// AutoCAD 2021 draws it. <paramref name="near"/> is the edge at the corner that leaves to the side of the line (of a
        /// single line, to the left or above), <paramref name="far"/> the one to the other side, <paramref name="opposite"/>
        /// the edge straight on. A line of a double line stops short by half the spacing of a double edge on its side, else
        /// reaches past the corner by half that of one on the other side, but that a double line that goes straight
        /// on as one, where its side has no edge, runs to the corner (to one line of the double one across where the two
        /// spacings differ), and its left or upper line (<paramref name="first"/>) runs to the corner where the edge of its side
        /// is single or not drawn. A single line stops at the nearer
        /// line of a double one that crosses it, or meets it where there is an edge across on the other side too; where there
        /// is none, it runs through unless it goes on as a double line, and one that only turns into a double line goes on to
        /// its farther line; of two double lines of unlike
        /// spacings it takes the left or upper one's. A line not drawn is left whole.
        /// </summary>
        private static double Trim(Edge line, Edge? near, Edge? far, Edge? opposite, bool first)
        {
            if (!line.Shown)
            {
                return 0.0;
            }

            double here = near?.Shape ?? 0.0;
            double there = far?.Shape ?? 0.0;

            if (line.Half > 0.0)
            {
                if (here > 0.0)
                {
                    return here;
                }

                if (!(opposite?.Shape > 0.0))
                {
                    return -there;
                }

                // Straight on as a double line: where its side has no edge at all, the wider of the two goes on to the farther
                // line of the one it meets and the narrower stops there; else its left or upper line ends at the corner.
                if (!near.HasValue)
                {
                    return Math.Sign(opposite.Value.Shape - line.Half) * there;
                }

                return first ? 0.0 : -there;
            }

            double half = here > 0.0 ? here : there;

            if (opposite.HasValue)
            {
                // With no edge across on one side, as at the table's own sides, it runs straight on through a double line that
                // only meets it, unless it goes on as a double line itself.
                return near.HasValue && far.HasValue || opposite.Value.Shape > 0.0 ? half : 0.0;
            }

            // Turning, or ending at a line: to the farther line, but to the nearer where the double line leaves to its left (or
            // upper) side and the edge across goes on to the other.
            return near.HasValue && far.HasValue && here > 0.0 ? half : -half;
        }

        /// <summary>
        /// A piece of a line of the grid added to those made along it: where <paramref name="joined"/> allows, joined to the
        /// piece before it on its side (<paramref name="last"/>, its place among the runs) where that is of the same look and
        /// place and ends where this begins.
        /// </summary>
        private static void Add(List<Run> runs, ref int last, Edge look, double at, double from, double to, bool joined)
        {
            double slack = Tolerance.Default.EqualPoint;

            if (joined && last >= 0)
            {
                Run run = runs[last];

                if (run.Look.Equals(look) && Math.Abs(run.At - at) <= slack && Math.Abs(from - run.To) <= slack)
                {
                    runs[last] = new Run(run.Look, run.At, run.From, to);
                    return;
                }
            }

            last = runs.Count;
            runs.Add(new Run(look, at, from, to));
        }

        private static DxfLine LineOf(GeoPoint3 start, GeoPoint3 end, Edge look, PictureColours colours)
        {
            var line = new DxfLine(start, end) { Linetype = look.Linetype };
            Paint(line, colours.Of(look.Colour));

            if (!look.Shown)
            {
                line.Layer = Defpoints;
            }

            if (look.Weight != (int)DxfLineWeight.ByLayer && Enum.IsDefined(typeof(DxfLineWeight), look.Weight))
            {
                line.LineWeight = (DxfLineWeight)look.Weight;
            }

            return line;
        }

        /// <summary>
        /// The lines the table style gives each kind of row, the title's, the header's and the data's, each its colours (0),
        /// lineweights (1) and showing (2) of the six lines, as the table's own are read; AutoCAD's Standard's, every line drawn
        /// by block, where the drawing has no style.
        /// </summary>
        /// <summary>The fill (0) and the words' colour (1) the table style gives each kind of row; null without a style.</summary>
        private DxfColor[,] StyleColours()
        {
            DxfItem item = IsResident ? StyleItem() : null;

            if (!((item == null ? null : OfObject(item)) is DxfTableStyle found))
            {
                return null;
            }

            var colours = new DxfColor[3, 2];
            DxfRowType[] types = { DxfRowType.TitleRow, DxfRowType.HeaderRow, DxfRowType.DataRow };

            for (int kind = 0; kind < 3; kind++)
            {
                colours[kind, 0] = found.BackgroundColor(types[kind]);
                colours[kind, 1] = found.Color(types[kind]);
            }

            return colours;
        }

        private string[][][] StyleLines(PictureColours colours)
        {
            var lines = new string[3][][];
            DxfItem item = IsResident ? StyleItem() : null;
            var style = item == null ? null : OfObject(item) as DxfTableStyle;
            DxfRowType[] types = { DxfRowType.TitleRow, DxfRowType.HeaderRow, DxfRowType.DataRow };

            for (int kind = 0; kind < 3; kind++)
            {
                lines[kind] = new[] { new string[6], new string[6], new string[6] };

                for (int line = 0; line < 6; line++)
                {
                    var type = (DxfGridLineType)(1 << line);
                    lines[kind][0][line] = style == null ? "0" : colours.Text(style.GridColor(type, types[kind]));
                    lines[kind][1][line] =
                        style == null
                            ? "-2"
                            : ((int)style.GridLineWeight(type, types[kind])).ToString(CultureInfo.InvariantCulture);
                    lines[kind][2][line] =
                        style == null ? "1"
                        : style.GridVisibility(type, types[kind]) ? "1"
                        : "0";
                }
            }

            return lines;
        }

        private static int WholeOf(string text, int otherwise) =>
            int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
                ? value
                : otherwise;

        /// <summary>The look of an edge of a cell: whether it is drawn, its colour index, lineweight, linetype and, for a double line, half its spacing (nought for a single one).</summary>
        private readonly struct Edge : IEquatable<Edge>
        {
            internal Edge(bool shown, int colour, int weight, string linetype, double half, double shape)
            {
                Shown = shown;
                Colour = colour;
                Weight = weight;
                Linetype = linetype;
                Half = half;
                Shape = shape;
            }

            internal bool Shown { get; }

            internal int Colour { get; }

            internal int Weight { get; }

            internal string Linetype { get; }

            internal double Half { get; }

            /// <summary>Half the spacing the edge has for the lines that meet it, a double line's even where it is not drawn.</summary>
            internal double Shape { get; }

            public bool Equals(Edge other) =>
                Shown == other.Shown
                && Colour == other.Colour
                && Weight == other.Weight
                && string.Equals(Linetype, other.Linetype, StringComparison.Ordinal)
                && Math.Abs(Half - other.Half) <= Tolerance.Default.EqualPoint;

            public override bool Equals(object obj) => obj is Edge other && Equals(other);

            public override int GetHashCode() => (Colour * 397) ^ Weight ^ (Shown ? 1 : 0);
        }

        /// <summary>A line of the grid being made: its look, where it stands across the grid line, and how far it runs along it.</summary>
        private readonly struct Run
        {
            internal Run(Edge look, double at, double from, double to)
            {
                Look = look;
                At = at;
                From = from;
                To = to;
            }

            internal Edge Look { get; }

            internal double At { get; }

            internal double From { get; }

            internal double To { get; }
        }
    }
}
