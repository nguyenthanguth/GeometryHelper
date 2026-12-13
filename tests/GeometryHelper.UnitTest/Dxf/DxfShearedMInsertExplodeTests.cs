using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// An INSERT stretched unlike along its axes that holds a turned MINSERT shears it, which no INSERT holds, so the MINSERT is
    /// exploded in its turn: every cell of it comes out, not the first alone.
    /// </summary>
    public class DxfShearedMInsertExplodeTests
    {
        private static DxfBlockReference Outer(DxfDatabase db, bool array)
        {
            // BOLT holds a CIRCLE of radius 3 at the origin. OUTER holds BOLT turned by 30 degrees, in 3 columns 20 apart by 2 rows
            // 15 apart when array is true. OUTER inserted stretched 2 by 1 by 1 shears it.
            var bolt = new DxfBlockTableRecord { Name = "BOLT" };
            db.BlockTable.Add(bolt);
            bolt.AppendEntity(new DxfCircle(GeoPoint3.Origin, new GeoVector3(0, 0, 1), 3.0));
            var outer = new DxfBlockTableRecord { Name = "OUTER" };
            db.BlockTable.Add(outer);
            double turn = 30.0 * (Math.PI / 180.0);
            outer.AppendEntity(
                array
                    ? new DxfMInsertBlock(GeoPoint3.Origin, bolt, 3, 2, 20.0, 15.0) { Rotation = turn }
                    : new DxfBlockReference(GeoPoint3.Origin, bolt) { Rotation = turn }
            );
            var insert = new DxfBlockReference(GeoPoint3.Origin, outer)
            {
                ScaleFactors = new GeoVector3(2.0, 1.0, 1.0),
            };
            db.ModelSpace.AppendEntity(insert);
            return insert;
        }

        [Fact]
        public void AnInsertStretched2To1_HoldingATurnedMInsertOf3By2_ExplodesIntoSixEllipsesWhereTheCellsStand()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockReference insert = Outer(db, true);

            IReadOnlyList<DxfEntity> parts = insert.Explode();

            Assert.Equal(6, parts.Count);
            Assert.All(parts, p => Assert.IsType<DxfEllipse>(p));
            // The cell at column c and row r is c * 20 along the turned x axis plus r * 15 along the turned y axis, then
            // stretched to twice the width.
            double cos = Math.Cos(30.0 * (Math.PI / 180.0));
            double sin = Math.Sin(30.0 * (Math.PI / 180.0));
            var wanted = new List<GeoPoint3>();

            for (int row = 0; row < 2; row++)
            {
                for (int column = 0; column < 3; column++)
                {
                    double x = column * 20.0 * cos - row * 15.0 * sin;
                    double y = column * 20.0 * sin + row * 15.0 * cos;
                    wanted.Add(new GeoPoint3(2.0 * x, y, 0.0));
                }
            }

            GeoPoint3[] centres = parts
                .Cast<DxfEllipse>()
                .Select(e => e.Center)
                .OrderBy(c => c.X)
                .ThenBy(c => c.Y)
                .ToArray();
            GeoPoint3[] expected = wanted.OrderBy(c => c.X).ThenBy(c => c.Y).ToArray();

            for (int i = 0; i < 6; i++)
            {
                Assert.True(expected[i].DistanceTo(centres[i]) < 1e-6, "cell " + i + " at " + centres[i]);
            }
        }

        [Fact]
        public void AnInsertStretched2To1_HoldingATurnedMInsertOf3By2_MeasuresEveryCell_AsItsExplodedPartsDo()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockReference insert = Outer(db, true);

            GeoAabb3 measured = insert.GeometryExtentsBestFit(GeoTransform3.Identity);
            GeoAabb3 exploded = GeoAabb3.Empty;

            foreach (DxfEntity part in insert.Explode())
            {
                exploded = exploded.Union(part.GeometricExtents);
            }

            Assert.True(measured.Min.DistanceTo(exploded.Min) < 1e-3);
            Assert.True(measured.Max.DistanceTo(exploded.Max) < 1e-3);
        }

        [Fact]
        public void AnInsertStretched2To1_HoldingATurnedPlainInsert_ExplodesIntoOneEllipse()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockReference insert = Outer(db, false);

            Assert.IsType<DxfEllipse>(Assert.Single(insert.Explode()));
        }
    }
}
