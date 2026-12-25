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
