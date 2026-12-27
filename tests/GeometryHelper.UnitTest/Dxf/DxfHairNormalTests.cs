using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfLines;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A normal a hair off an axis, as AutoCAD 2021 writes (0, 0, 0.9999999999999998) for some ellipses on the floor, is
    /// the axis: the entity is read in the plane. A normal that is truly tilted stays refused.
    /// </summary>
    public class DxfHairNormalTests
    {
        private static readonly double[][] Hairs =
        {
            new[] { 0.0, 0.0, 0.9999999999999998 },
            new[] { 0.0, 0.0, -0.9999999999999998 },
            new[] { 1E-16, -2E-17, 1.0 },
        };

        private static readonly double[][] Tilted = { new[] { 0.000001, 0.0, 1.0 }, new[] { 0.0, 0.6, 0.8 } };

        private static string Drawing(double[] n) => R2000(Entities(n));

        private static string Entities(double[] n) =>
            G(
                0,
                "ELLIPSE",
                5,
                "10",
                100,
                "AcDbEntity",
                8,
                "0",
                100,
                "AcDbEllipse",
                10,
                10.0,
                20,
                20.0,
                30,
                0.0,
                11,
                5.0,
                21,
                0.0,
                31,
                0.0,
                210,
                n[0],
                220,
                n[1],
                230,
                n[2],
                40,
                0.5,
                41,
                0.0,
                42,
                6.283185307179586
            )
            + G(
                0,
                "CIRCLE",
                5,
                "11",
                100,
                "AcDbEntity",
                8,
                "0",
                100,
                "AcDbCircle",
                10,
                10.0,
                20,
                20.0,
                30,
                0.0,
                40,
                5.0,
                210,
                n[0],
                220,
                n[1],
                230,
                n[2]
            )
            + G(
                0,
                "ARC",
                5,
                "12",
                100,
                "AcDbEntity",
                8,
                "0",
                100,
                "AcDbCircle",
                10,
                10.0,
                20,
                20.0,
                30,
                0.0,
                40,
                5.0,
                210,
                n[0],
                220,
                n[1],
                230,
                n[2],
                100,
                "AcDbArc",
                50,
                0.0,
                51,
                90.0
            )
            + G(
                0,
                "LWPOLYLINE",
                5,
                "13",
                100,
                "AcDbEntity",
                8,
                "0",
                100,
                "AcDbPolyline",
                90,
                3,
                70,
                1,
                10,
                0.0,
                20,
                0.0,
                10,
                1000.0,
                20,
                0.0,
                10,
                1000.0,
                20,
                1000.0,
                210,
                n[0],
                220,
                n[1],
                230,
                n[2]
            );

        [Fact]
        public void AnEllipseACircleAnArcAndAPolylineOfANormalAHairOffTheAxis_AreOfThePlane()
        {
            foreach (double[] n in Hairs)
            {
                DxfDatabase db = DxfDatabase.Parse(Drawing(n));
                double side = n[2] > 0.0 ? 1.0 : -1.0;

                GeoEllipse2 ellipse = ByHandle<DxfEllipse>(db, "10").ToGeoEllipse2();
                Assert.Equal(10.0, ellipse.Center.X);
                Assert.Equal(20.0, ellipse.Center.Y);
                // A circle's centre is in the system of its normal, whose x is the world's -x seen from below.
                Assert.Equal(10.0 * side, ByHandle<DxfCircle>(db, "11").ToGeoCircle2().Center.X);
                Assert.Equal(10.0 * side, ByHandle<DxfArc>(db, "12").ToGeoArc2().Center.X);
                Assert.Equal(1000.0 * side, ByHandle<DxfPolyline>(db, "13").ToGeoPolyline2().Vertices[1].X);
            }
        }

        [Fact]
        public void AnEntityTrulyTilted_IsStillRefusedInThePlane()
        {
            foreach (double[] n in Tilted)
            {
                DxfDatabase db = DxfDatabase.Parse(Drawing(n));

                foreach (
                    Action convert in new Action[]
                    {
                        () => ByHandle<DxfEllipse>(db, "10").ToGeoEllipse2(),
                        () => ByHandle<DxfCircle>(db, "11").ToGeoCircle2(),
                        () => ByHandle<DxfArc>(db, "12").ToGeoArc2(),
                        () => ByHandle<DxfPolyline>(db, "13").ToGeoPolyline2(),
                    }
                )
                {
                    Assert.Contains(
                        "does not lie on the floor",
                        Assert.Throws<InvalidOperationException>(convert).Message
                    );
                }
            }
        }

        [Fact]
        public void AReadingOfThePlane_TakesAHairNormalAsTheAxis()
        {
            var shapes = DxfReader
                .Parse(Drawing(Hairs[0]), new DxfReadOptions { PlanAs2D = true })
                .Shapes.Select(s => s.Shape)
                .ToList();

            Assert.IsType<GeoEllipse2>(shapes[0]);
            Assert.IsType<GeoCircle2>(shapes[1]);
            Assert.IsType<GeoArc2>(shapes[2]);
        }

        // The same entities in a block: the placed plane is the floor within the same hair.
        [Fact]
        public void APlacedCircleOfAHairNormal_IsReadInThePlane()
        {
            string text = File(
                "AC1015",
                4,
                string.Empty,
                G(0, "INSERT", 5, "20", 100, "AcDbEntity", 8, "0", 100, "AcDbBlockReference", 2, "B", 10, 5.0, 20, 0.0)
            );
            string block =
                G(0, "SECTION", 2, "BLOCKS", 0, "BLOCK", 8, "0", 2, "B", 70, 0, 10, 0.0, 20, 0.0, 30, 0.0)
                + Entities(Hairs[2])
                + G(0, "ENDBLK", 8, "0", 0, "ENDSEC");
            text = text.Insert(text.IndexOf(G(0, "SECTION", 2, "ENTITIES"), StringComparison.Ordinal), block);

            var shapes = DxfReader
                .Parse(text, new DxfReadOptions { PlanAs2D = true })
                .Shapes.Select(s => s.Shape)
                .ToList();

            Assert.Equal(15.0, shapes.OfType<GeoCircle2>().Single().Center.X, 9);
            Assert.Single(shapes.OfType<GeoArc2>());
        }
    }
}
