using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The scale factors, angle and normal of an INSERT mirrored, or left by EXPLODE of a block that holds it mirrored, as
    /// AutoCAD 2021 writes them: its factor along x turned round, the one along y kept (probe G20, 60 nestings of mirrored,
    /// turned and tilted inserts; the cases here are four of them).
    /// </summary>
    public class DxfExplodeNestedMirrorTests
    {
        private static void Is(DxfBlockReference insert, GeoVector3 factors, double angle, GeoVector3 normal)
        {
            Assert.Equal(factors.X, insert.ScaleFactors.X, 9);
            Assert.Equal(factors.Y, insert.ScaleFactors.Y, 9);
            Assert.Equal(factors.Z, insert.ScaleFactors.Z, 9);
            Assert.Equal(angle, insert.Rotation, 7);
            Assert.Equal(normal.X, insert.Normal.X, 6);
            Assert.Equal(normal.Y, insert.Normal.Y, 6);
            Assert.Equal(normal.Z, insert.Normal.Z, 6);
        }

        private static DxfBlockReference Insert(
            DxfBlockTableRecord owner,
            DxfBlockTableRecord block,
            GeoVector3 factors,
            double angle,
            GeoVector3 normal
        )
        {
            var insert = new DxfBlockReference(new GeoPoint3(100, 50, 0), block);
            owner.AppendEntity(insert);
            insert.Normal = normal;
            insert.ScaleFactors = factors;
            insert.Rotation = angle;
            return insert;
        }

        [Theory]
        // Inner: factors, angle; outer: factors, angle, normal; then what AutoCAD leaves.
        [InlineData(
            new double[] { -2, 2, 2, 4.71238898038469, -1, -1, -1, 0.5235987755982988, 0, 0, 1 },
            new double[] { 2, 2, 2, 4.1887902, 0, 0, -1 }
        )]
        [InlineData(
            new double[] { -1, 1, -1, 0.5235987755982988, -0.5, 0.5, 0.5, 0.5235987755982988, 0, 0, 1 },
            new double[] { 0.5, 0.5, -0.5, 0, 0, 0, 1 }
        )]
        [InlineData(
            new double[]
            {
                -2,
                -2,
                -2,
                3.141592653589793,
                -0.5,
                -0.5,
                -0.5,
                0.5319709898605254,
                -0.5430394809483406,
                -0.6568208841761553,
                0.5231581484039128,
            },
            new double[] { 1, -1, -1, 5.75121432, 0.54303948, 0.65682088, -0.52315815 }
        )]
        [InlineData(
            new double[] { -2, 2, 2, 1.5707963267948966, 2, 2, -2, 4.71238898038469, 0, 0, 1 },
            new double[] { 4, 4, 4, 3.14159265, 0, 0, 1 }
        )]
        public void ExplodedOutOfAMirroredInsert_ItIsWrittenAsAutoCADWritesIt(double[] given, double[] left)
        {
            var db = new DxfDatabase("AC1032");
            var inner = new DxfBlockTableRecord { Name = "A" };
            var outer = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(inner);
            db.BlockTable.Add(outer);
            inner.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 3, 1)));
            // Case 24 of the probe held its inner INSERT with the normal turned down.
            var down = given[0] == -2 && given[7] == 4.71238898038469 ? -1 : 1;
            Insert(outer, inner, new GeoVector3(given[0], given[1], given[2]), given[3], new GeoVector3(0, 0, down));
            DxfBlockReference placed = Insert(
                db.ModelSpace,
                outer,
                new GeoVector3(given[4], given[5], given[6]),
                given[7],
                new GeoVector3(given[8], given[9], given[10])
            );

            DxfBlockReference piece = placed.Explode().OfType<DxfBlockReference>().Single();

            Is(piece, new GeoVector3(left[0], left[1], left[2]), left[3], new GeoVector3(left[4], left[5], left[6]));
        }

        [Theory]
        [InlineData(0, 1, -1, 1, 0.0)]
        [InlineData(1, 0, -1, 1, Math.PI)]
        [InlineData(1, 1, -1, 1, 1.5 * Math.PI)]
        public void Mirrored_ItsFactorAlongXIsTurned(double x, double y, double sx, double sy, double angle)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "A" };
            db.BlockTable.Add(block);
            DxfBlockReference insert = Insert(db.ModelSpace, block, new GeoVector3(1, 1, 1), 0, GeoVector3.ZAxis);
            var across = new GeoVector3(-y, x, 0).Normalize();

            insert.TransformBy(GeoTransform3.Mirror(new GeoPlane3(new GeoPoint3(0, 0, 0), across)));

            Is(insert, new GeoVector3(sx, sy, 1), angle, GeoVector3.ZAxis);
        }
    }
}
