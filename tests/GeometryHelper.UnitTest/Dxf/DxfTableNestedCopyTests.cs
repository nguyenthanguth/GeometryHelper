using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A table placed as AutoCAD 2021's <c>NCOPY</c> places one it takes out of a block inserted at (100, 100) with a scale:
    /// the values are AutoCAD's in its console.
    /// </summary>
    public class DxfTableNestedCopyTests
    {
        private static DxfTable Table(out DxfDatabase db)
        {
            db = new DxfDatabase("AC1032");
            db.SetHeader("$MEASUREMENT", new DxfTypedValue(70, "1"));
            db.FontSearchPath = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            db.TextStyleTable["Standard"].FileName = "arial.ttf";
            db.NamedObjectsDictionary.SetAt("ACAD_TABLESTYLE", new DxfDBDictionary());
            db.TableStyleDictionary.SetAt(
                "Standard",
                new DxfTableStyle { HorizontalCellMargin = 1.0, VerticalCellMargin = 0.8 }
            );
            var table = new DxfTable(GeoPoint3.Origin, 3, 2, 10.0, 30.0);
            db.ModelSpace.AppendEntity(table);
            table.SetTextString(1, 0, "head");
            table.SetTextString(2, 1, "data words here");
            table.RecomputeTableBlock();
            return table;
        }

        private static GeoTransform3 Placing(double x, double y) =>
            GeoTransform3.Translation(new GeoVector3(100, 100, 0)) * GeoTransform3.Scaling(x, y, 1.0);

        [Theory]
        [InlineData(2.0, 3.0, 60.0, 30.0, 30.0, 63.52101, 18.0, 13.5)]
        [InlineData(3.0, 2.0, 90.0, 20.0, 20.0, 42.34734, 12.0, 9.0)]
        [InlineData(2.0, 2.0, 60.0, 20.0, 20.0, 42.34734, 12.0, 9.0)]
        [InlineData(0.5, 0.5, 15.0, 5.6, 5.0, 11.38683, 3.0, 2.25)]
        public void ColumnsTakeTheScaleAlongThem_RowsAndHeightsTheOneDown_AndMarginsStay(
            double x,
            double y,
            double wide,
            double title,
            double head,
            double data,
            double titleHeight,
            double dataHeight
        )
        {
            DxfTable table = Table(out DxfDatabase db);

            table.PlaceAsNestedCopy(Placing(x, y));

            DxfTable read = DxfDatabase.Parse(db.ToText()).ModelSpace.OfType<DxfTable>().Single();
            Assert.Equal(100.0, read.Position.X, 9);
            Assert.Equal(wide, read.ColumnWidth(0), 9);
            Assert.Equal(title, read.RowHeight(0), 4);
            Assert.Equal(head, read.RowHeight(1), 4);
            Assert.Equal(data, read.RowHeight(2), 4);
            Assert.Equal(1.0, read.HorizontalCellMargin, 9);
            Assert.Equal(0.8, read.VerticalCellMargin, 9);
            Assert.DoesNotContain(DxfTableStyleOverride.HorizontalCellMargin, read.TableStyleOverrides());
            DxfMText[] words = table.BlockTableRecord.OfType<DxfMText>().ToArray();
            Assert.Equal(titleHeight, read.TextHeight(0, 0).Value, 9);
            Assert.All(words, w => Assert.Equal(dataHeight, w.TextHeight, 9));
        }

        [Fact]
        public void AMirroredPlacing_TurnsTheTable()
        {
            DxfTable table = Table(out _);

            table.PlaceAsNestedCopy(Placing(-2.0, 2.0));

            Assert.Equal(-1.0, table.Direction.X, 9);
            Assert.Equal(1.0, table.Normal.Z, 9);
            Assert.Equal(60.0, table.ColumnWidth(0), 9);
        }

        [Fact]
        public void AShearedPlacing_IsRefused_AndNothingIsChanged()
        {
            DxfTable table = Table(out DxfDatabase db);
            string before = db.ToText();
            var shear = new GeoTransform3(
                new double[,]
                {
                    { 1, 0.5, 0, 0 },
                    { 0, 1, 0, 0 },
                    { 0, 0, 1, 0 },
                    { 0, 0, 0, 1 },
                }
            );

            Assert.Throws<ArgumentException>(() => table.PlaceAsNestedCopy(shear));
            Assert.Equal(before, db.ToText());
        }
    }
}
