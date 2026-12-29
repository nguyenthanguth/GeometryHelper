using System;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The extents of a table that has no block drawn with it, as one made in code: those of its grid, as AutoCAD 2021 gives them.
    /// </summary>
    public class DxfTableExtentsTests
    {
        private static void Equal(GeoAabb3 box, double left, double bottom, double right, double top)
        {
            Assert.Equal(left, box.Min.X, 6);
            Assert.Equal(bottom, box.Min.Y, 6);
            Assert.Equal(right, box.Max.X, 6);
            Assert.Equal(top, box.Max.Y, 6);
        }

        private static DxfTable Made(DxfDatabase db, double x, double y, int rows, int columns, double width)
        {
            var table = new DxfTable(new GeoPoint3(x, y, 0.0), rows, columns, 9.0, width);
            db.ModelSpace.AppendEntity(table);
            return table;
        }

        [Fact]
        public void ATableMadeInCode_HasTheExtentsOfItsGrid()
        {
            // AutoCAD 2021: three rows of 9 and three columns of 30 from (10, 20) reach (10, -7) to (100, 20).
            var db = new DxfDatabase("AC1032");
            Equal(Made(db, 10.0, 20.0, 3, 3, 30.0).GeometricExtents, 10.0, -7.0, 100.0, 20.0);
        }

        [Fact]
        public void ATableTurned_HasTheBoxOfItsTurnedGrid()
        {
            // AutoCAD 2021: the same turned 0.5 rad reaches (10, -3.694729) to (101.92692, 63.148298).
            var db = new DxfDatabase("AC1032");
            DxfTable table = Made(db, 10.0, 20.0, 3, 3, 30.0);
            table.TransformBy(
                GeoTransform3.RotationAxis(new GeoPoint3(10.0, 20.0, 0.0), new GeoVector3(0.0, 0.0, 1.0), 0.5)
            );
            Equal(table.GeometricExtents, 10.0, -3.694729, 101.92692, 63.148298);
        }

        [Fact]
        public void ATableWhoseRowsFlowUp_ReachesUpFromItsPoint()
        {
            var db = new DxfDatabase("AC1032");
            DxfTable table = Made(db, 0.0, 0.0, 3, 2, 10.0);
            table.FlowDirection = DxfFlowDirection.BottomToTop;
            Equal(table.GeometricExtents, 0.0, 0.0, 20.0, 27.0);
        }

        [Fact]
        public void ABrokenTable_HasTheBoxOfItsPieces()
        {
            // AutoCAD 2021: six rows of 9 broken at 30 high and 5 apart, two columns of 10 from (100, 0): (100, -27) to (145, 0).
            var db = new DxfDatabase("AC1032");
            DxfTable table = Made(db, 100.0, 0.0, 6, 2, 10.0);
            table.BreakSpacing = 5.0;
            table.BreakEnabled = true;
            table.SetBreakHeight(0, 30.0);
            Equal(table.GeometricExtents, 100.0, -27.0, 145.0, 0.0);
        }

        [Fact]
        public void ATableReadFromTheSavedFile_GivesTheSameBox()
        {
            var db = new DxfDatabase("AC1032");
            Made(db, 10.0, 20.0, 3, 3, 30.0);

            foreach (DxfEntity entity in DxfDatabase.Parse(db.ToText()).ModelSpace)
            {
                Equal(entity.GeometricExtents, 10.0, -7.0, 100.0, 20.0);
            }
        }
    }
}
