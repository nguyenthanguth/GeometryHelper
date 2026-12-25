using System.IO;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The table's own lines of its rows on the cells of a saved drawing, as AutoCAD 2021 holds them in a table of 5 rows and
    /// 4 columns it made itself: reading a DXF of the table's lines alone, it draws them on the first row of each kind only.
    /// </summary>
    public class DxfTableKindLinesOnCellsTests
    {
        private static readonly DxfColor Teal = DxfColor.FromRgb(44, 55, 66);
        private static readonly DxfColor Red = DxfColor.FromColorIndex(DxfColorMethod.ByAci, 1);

        private static DxfColor Aci(int index) => DxfColor.FromColorIndex(DxfColorMethod.ByAci, (short)index);

        private static DxfTable Table(out DxfDatabase db)
        {
            db = new DxfDatabase("AC1032");
            db.NamedObjectsDictionary.SetAt("ACAD_TABLESTYLE", new DxfDBDictionary());
            db.TableStyleDictionary.SetAt("Standard", new DxfTableStyle());
            var table = new DxfTable(GeoPoint3.Origin, 5, 4, 15.0, 30.0);
            db.ModelSpace.AppendEntity(table);
            return table;
        }

        // Saved as a DXF, which gives the cells their lines, and read again; the drawing saved from is left as it was.
        private static DxfTable Again(DxfDatabase db)
        {
            string before = db.ToText();
            var stream = new MemoryStream();
            db.Save(stream);
            Assert.Equal(before, db.ToText());
            stream.Position = 0;
            return DxfDatabase.Open(stream).ModelSpace.OfType<DxfTable>().Single();
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheLeftLineOfTheData_IsGivenEveryDataRow(bool cellFirst)
        {
            DxfTable table = Table(out DxfDatabase db);

            if (cellFirst)
            {
                table.SetGridColor(3, 0, DxfGridLineType.HorizontalTop, Red);
                table.SetGridColor(Teal, DxfGridLineType.VerticalLeft, DxfRowType.DataRow);
            }
            else
            {
                table.SetGridColor(Teal, DxfGridLineType.VerticalLeft, DxfRowType.DataRow);
                table.SetGridColor(3, 0, DxfGridLineType.HorizontalTop, Red);
            }

            DxfTable read = Again(db);

            Assert.All(new[] { 2, 3, 4 }, r =>
                Assert.Equal(Teal, read.GetGridColor(r, 0, DxfGridLineType.VerticalLeft))
            );
            Assert.Equal(Red, read.GetGridColor(3, 0, DxfGridLineType.HorizontalTop));
            Assert.Null(read.GetGridColor(1, 0, DxfGridLineType.VerticalLeft));
            Assert.Null(read.GetGridColor(3, 1, DxfGridLineType.VerticalRight));
        }

        [Fact]
        public void EachEdgeIsGivenTheLineOfItsPlace()
        {
            DxfTable table = Table(out DxfDatabase db);
            var lines = new[]
            {
                DxfGridLineType.HorizontalTop,
                DxfGridLineType.HorizontalInside,
                DxfGridLineType.HorizontalBottom,
                DxfGridLineType.VerticalLeft,
                DxfGridLineType.VerticalInside,
                DxfGridLineType.VerticalRight,
            };
            var kinds = new[] { DxfRowType.DataRow, DxfRowType.TitleRow, DxfRowType.HeaderRow };

            for (int k = 0; k < 3; k++)
            {
                for (int l = 0; l < 6; l++)
                {
                    table.SetGridColor(Aci(k * 10 + l + 1), lines[l], kinds[k]);
                }
            }

            DxfTable read = Again(db);
            int Colour(int r, int c, DxfGridLineType line) => read.GetGridColor(r, c, line).ColorIndex;

            // The header's lines between it and the title (21) and the data (23), the data's bottom between its rows (3, never
            // the inside line 2), its left, between the columns and right (4, 5, 6).
            Assert.Equal(11, Colour(0, 0, DxfGridLineType.HorizontalTop));
            Assert.Equal(21, Colour(0, 0, DxfGridLineType.HorizontalBottom));
            Assert.Equal(23, Colour(1, 1, DxfGridLineType.HorizontalBottom));
            Assert.Equal(23, Colour(2, 1, DxfGridLineType.HorizontalTop));
            Assert.All(new[] { 2, 3, 4 }, r => Assert.Equal(3, Colour(r, 1, DxfGridLineType.HorizontalBottom)));
            Assert.All(new[] { 3, 4 }, r => Assert.Equal(3, Colour(r, 1, DxfGridLineType.HorizontalTop)));
            Assert.Equal(4, Colour(4, 0, DxfGridLineType.VerticalLeft));
            Assert.Equal(5, Colour(4, 1, DxfGridLineType.VerticalLeft));
            Assert.Equal(6, Colour(4, 3, DxfGridLineType.VerticalRight));
        }

        [Fact]
        public void TheTopOfTheData_StandsBetweenItsRows_WhereItHasNoBottom()
        {
            DxfTable table = Table(out DxfDatabase db);
            table.SetGridColor(Teal, DxfGridLineType.HorizontalTop, DxfRowType.DataRow);

            DxfTable read = Again(db);

            Assert.Equal(Teal, read.GetGridColor(1, 2, DxfGridLineType.HorizontalBottom));
            Assert.Equal(Teal, read.GetGridColor(3, 2, DxfGridLineType.HorizontalBottom));
            Assert.Null(read.GetGridColor(4, 2, DxfGridLineType.HorizontalBottom));
        }

        [Fact]
        public void ATableWithATableContent_IsGivenNone()
        {
            DxfTable table = Table(out DxfDatabase db);
            table.SetCellState(2, 0, DxfCellState.ContentLocked);
            table.SetGridColor(Teal, DxfGridLineType.VerticalLeft, DxfRowType.DataRow);

            DxfTable read = Again(db);

            Assert.Null(read.GetGridColor(4, 0, DxfGridLineType.VerticalLeft));
        }

        // The lines of the data rows set, the drawing saved and opened again, and set otherwise: every data row follows.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ALineOfTheRowsSetAfterOpeningAgain_MovesEveryRow(bool weightFirst)
        {
            DxfTable table = Table(out DxfDatabase db);

            if (weightFirst)
            {
                table.SetGridLineWeight(DxfLineWeight.LineWeight050, DxfGridLineType.VerticalLeft, DxfRowType.DataRow);
            }
            else
            {
                table.SetGridColor(Teal, DxfGridLineType.VerticalLeft, DxfRowType.DataRow);
            }

            DxfTable read = Again(db);
            read.SetGridColor(Red, DxfGridLineType.VerticalLeft, DxfRowType.DataRow);
            read.SetGridLineWeight(DxfLineWeight.LineWeight030, DxfGridLineType.VerticalLeft, DxfRowType.DataRow);
            read.SetGridVisibility(false, DxfGridLineType.VerticalLeft, DxfRowType.DataRow);

            Assert.All(new[] { 2, 3, 4 }, r =>
            {
                Assert.Equal(Red, read.GetGridColor(r, 0, DxfGridLineType.VerticalLeft));
                Assert.Equal(DxfLineWeight.LineWeight030, read.GetGridLineWeight(r, 0, DxfGridLineType.VerticalLeft));
                Assert.False(read.GetGridVisibility(r, 0, DxfGridLineType.VerticalLeft));
            });
        }

        [Fact]
        public void AnEdgeOfACellsOwnColour_TakesTheLineweightOfItsRows()
        {
            DxfTable table = Table(out DxfDatabase db);
            table.SetGridLineWeight(DxfLineWeight.LineWeight050, DxfGridLineType.HorizontalTop, DxfRowType.DataRow);
            table.SetGridColor(3, 0, DxfGridLineType.HorizontalTop, Red);

            DxfTable read = Again(db);

            Assert.Equal(Red, read.GetGridColor(3, 0, DxfGridLineType.HorizontalTop));
            Assert.Equal(DxfLineWeight.LineWeight050, read.GetGridLineWeight(3, 0, DxfGridLineType.HorizontalTop));
            Assert.Null(read.GetGridVisibility(3, 0, DxfGridLineType.HorizontalTop));
        }

        [Fact]
        public void AnEdgeOfACellsOwnColour_IsHiddenWhereTheLineOfItsRowsIs()
        {
            DxfTable table = Table(out DxfDatabase db);
            table.SetGridVisibility(false, DxfGridLineType.HorizontalTop, DxfRowType.DataRow);
            table.SetGridColor(3, 0, DxfGridLineType.HorizontalTop, Red);

            DxfTable read = Again(db);

            Assert.False(read.GetGridVisibility(3, 0, DxfGridLineType.HorizontalTop));
        }

        // AutoCAD 2021 draws them in its own table of the same setting, and in our DWG of the table's lines alone.
        [Fact]
        public void TheLinesBetweenTheColumns_AreNotHiddenOnTheCells()
        {
            DxfTable table = Table(out DxfDatabase db);
            table.SetGridVisibility(false, DxfGridLineType.VerticalInside, DxfRowType.DataRow);
            DxfTable read = Again(db);

            Assert.Null(read.GetGridVisibility(3, 1, DxfGridLineType.VerticalLeft));

            table.SetGridColor(Teal, DxfGridLineType.VerticalInside, DxfRowType.DataRow);
            table.SetGridVisibility(true, DxfGridLineType.VerticalInside, DxfRowType.DataRow);
            read = Again(db);

            Assert.Equal(Teal, read.GetGridColor(4, 1, DxfGridLineType.VerticalLeft));
            Assert.Null(read.GetGridVisibility(4, 1, DxfGridLineType.VerticalLeft));
        }

        // AutoCAD 2021's own table of the same two lines draws the line between data rows teal and 0.50 wide.
        [Fact]
        public void TheLineBetweenTwoRows_TakesEachPropertyFromTheLineThatHasIt()
        {
            DxfTable table = Table(out DxfDatabase db);
            table.SetGridColor(Teal, DxfGridLineType.HorizontalTop, DxfRowType.DataRow);
            table.SetGridLineWeight(DxfLineWeight.LineWeight050, DxfGridLineType.HorizontalBottom, DxfRowType.DataRow);

            DxfTable read = Again(db);

            Assert.Equal(Teal, read.GetGridColor(3, 1, DxfGridLineType.HorizontalTop));
            Assert.Equal(DxfLineWeight.LineWeight050, read.GetGridLineWeight(3, 1, DxfGridLineType.HorizontalTop));
        }

        [Fact]
        public void TheColourTheStyleGivesALine_GoesWhole()
        {
            DxfTable table = Table(out DxfDatabase db);
            var style = (DxfTableStyle)db.TableStyleDictionary.GetAt("Standard");
            style.SetGridColor(Teal, DxfGridLineType.VerticalLeft, DxfRowType.DataRow);
            table.SetGridLineWeight(DxfLineWeight.LineWeight050, DxfGridLineType.VerticalLeft, DxfRowType.DataRow);

            DxfTable read = Again(db);

            Assert.Equal(Teal, read.GetGridColor(4, 0, DxfGridLineType.VerticalLeft));
        }

        [Fact]
        public void ASecondSave_AddsNothing()
        {
            DxfTable table = Table(out DxfDatabase db);
            table.SetGridColor(Teal, DxfGridLineType.VerticalLeft, DxfRowType.DataRow);
            table.SetGridColor(3, 0, DxfGridLineType.HorizontalTop, Red);
            var first = new MemoryStream();
            db.Save(first);
            var second = new MemoryStream();
            DxfDatabase.Open(new MemoryStream(first.ToArray())).Save(second);

            Assert.Equal(first.ToArray(), second.ToArray());
        }

        [Fact]
        public void ATableOfNoLinesOfItsOwn_IsWrittenAsBefore()
        {
            DxfTable table = Table(out DxfDatabase db);
            table.SetGridColor(3, 0, DxfGridLineType.HorizontalTop, Red);

            DxfTable read = Again(db);

            Assert.Null(read.GetGridColor(3, 0, DxfGridLineType.VerticalLeft));
            Assert.Null(read.GetGridColor(3, 1, DxfGridLineType.VerticalRight));
        }
    }
}
