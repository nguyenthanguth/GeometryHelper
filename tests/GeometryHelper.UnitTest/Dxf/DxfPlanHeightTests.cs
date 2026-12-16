using System;
using System.Collections.Generic;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfLines;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// What <see cref="DxfReadOptions.PlanAs2D"/> reads as lying on the floor: a drawing moved and turned leaves a height of
    /// nought as 2E-15, which AutoCAD takes as on the plane, so a height within the point tolerance of nought is on the floor
    /// and one of 0.01 (ten times the default tolerance) is not.
    /// </summary>
    public class DxfPlanHeightTests
    {
        private static readonly Tolerance Tol = Tolerance.Default;
        private static readonly GeoVector3 Up = new GeoVector3(0, 0, 1);

        private static GeoPoint3 P3(double x, double y, double z) => new GeoPoint3(x, y, z);

        [Theory]
        [InlineData(0.0)]
        [InlineData(2E-15)]
        [InlineData(-2E-15)]
        [InlineData(5E-4)]
        public void ALineWhoseEndsLieWithinTheToleranceOfTheFloor_IsALineOfThePlane(double height)
        {
            var line = new DxfLine(P3(1, 2, height), P3(11, 2, -height));

            GeoLine2 flat = line.ToGeoLine2(Tol);

            Assert.Equal(new GeoPoint2(1, 2), flat.StartPoint);
            Assert.Equal(new GeoPoint2(11, 2), flat.EndPoint);
        }

        [Theory]
        [InlineData(0.01)]
        [InlineData(5.0)]
        public void ALineWhoseEndLiesBeyondTheToleranceOfTheFloor_IsNotALineOfThePlane(double height)
        {
            var line = new DxfLine(P3(1, 2, 0.0), P3(11, 2, height));

            Assert.Throws<InvalidOperationException>(() => line.ToGeoLine2(Tol));
            Assert.Equal(height, line.ToGeoLine3().EndPoint.Z);
        }

        [Theory]
        [InlineData(2E-15)]
        [InlineData(5E-4)]
        public void ACircleAnArcAndAPolylineWithinTheToleranceOfTheFloor_AreShapesOfThePlane(double height)
        {
            var circle = new DxfCircle(P3(10, 10, height), Up, 5.0);
            var arc = new DxfArc(P3(10, 10, height), 5.0, 0.0, 1.5);
            var polyline = new DxfPolyline { Closed = true, Elevation = height };
            polyline.AddVertexAt(0, new GeoPoint2(0, 0), 0.0, 0.0, 0.0);
            polyline.AddVertexAt(1, new GeoPoint2(10, 0), 0.0, 0.0, 0.0);
            polyline.AddVertexAt(2, new GeoPoint2(10, 10), 0.0, 0.0, 0.0);

            Assert.Equal(new GeoPoint2(10, 10), circle.ToGeoCircle2(Tol).Center);
            Assert.Equal(new GeoPoint2(10, 10), arc.ToGeoArc2(Tol).Center);
            Assert.Equal(3, polyline.ToGeoPolygonArc2(Tol).Vertices.Count);
        }

        [Theory]
        [InlineData(0.01)]
        [InlineData(5.0)]
        public void ACircleAnArcAndAPolylineBeyondTheToleranceOfTheFloor_AreNotShapesOfThePlane(double height)
        {
            var circle = new DxfCircle(P3(10, 10, height), Up, 5.0);
            var arc = new DxfArc(P3(10, 10, height), 5.0, 0.0, 1.5);
            var polyline = new DxfPolyline { Closed = true, Elevation = height };
            polyline.AddVertexAt(0, new GeoPoint2(0, 0), 0.0, 0.0, 0.0);
            polyline.AddVertexAt(1, new GeoPoint2(10, 0), 0.0, 0.0, 0.0);
            polyline.AddVertexAt(2, new GeoPoint2(10, 10), 0.0, 0.0, 0.0);

            Assert.Throws<InvalidOperationException>(() => circle.ToGeoCircle2(Tol));
            Assert.Throws<InvalidOperationException>(() => arc.ToGeoArc2(Tol));
            Assert.Throws<InvalidOperationException>(() => polyline.ToGeoPolygonArc2(Tol));
        }

        [Fact]
        public void ALineOfAFileAt2eMinus15_IsReadAsALineOfThePlaneAndOneAt0Point01IsNot()
        {
            string Line(string z) => R2000(G(0, "LINE", 8, "0", 10, "1", 20, "2", 30, z, 11, "11", 21, "2", 31, z));

            DxfDocument near = DxfReader.Parse(Line("2E-15"), new DxfReadOptions { PlanAs2D = true, Tolerance = Tol });
            DxfDocument off = DxfReader.Parse(Line("0.01"), new DxfReadOptions { PlanAs2D = true, Tolerance = Tol });

            Assert.IsType<GeoLine2>(Assert.Single(near.Shapes).Shape);
            Assert.IsType<GeoLine3>(Assert.Single(off.Shapes).Shape);
        }

        // ----- A file read with PlanAs2D, in the space and in a block -----------------------------------------------------

        private static DxfDocument Plan(string text, Tolerance tolerance) =>
            DxfReader.Parse(text, new DxfReadOptions { PlanAs2D = true, Tolerance = tolerance });

        /// <summary>The records of the kinds a plan reads, each at a height (group 30, or 38 for a polyline), with the shapes of the plane and of space they are read as.</summary>
        public static IEnumerable<object[]> Records()
        {
            yield return new object[] { "a circle", typeof(GeoCircle2), typeof(GeoCircle3) };
            yield return new object[] { "an arc", typeof(GeoArc2), typeof(GeoArc3) };
            yield return new object[] { "an ellipse", typeof(GeoEllipse2), typeof(GeoEllipse3) };
            yield return new object[] { "a polyline with a bulge", typeof(GeoPolygonArc2), typeof(GeoPolygonArc3) };
            yield return new object[] { "a solid", typeof(GeoPolygon2), typeof(GeoPolygon3) };
            yield return new object[] { "a ray", typeof(GeoRay2), typeof(GeoRay3) };
        }

        private static string Record(string kind, string height)
        {
            switch (kind)
            {
                case "a circle":
                    return G(0, "CIRCLE", 8, "0", 10, "5", 20, "5", 30, height, 40, "3");
                case "an arc":
                    return G(0, "ARC", 8, "0", 10, "5", 20, "5", 30, height, 40, "3", 50, "0", 51, "90");
                case "an ellipse":
                    return G(
                        0,
                        "ELLIPSE",
                        8,
                        "0",
                        10,
                        "5",
                        20,
                        "5",
                        30,
                        height,
                        11,
                        "6",
                        21,
                        "0",
                        31,
                        "0",
                        40,
                        "0.5",
                        41,
                        "0",
                        42,
                        "6.283185307179586"
                    );
                case "a polyline with a bulge":
                    return G(
                        0,
                        "LWPOLYLINE",
                        8,
                        "0",
                        90,
                        3,
                        70,
                        1,
                        38,
                        height,
                        10,
                        "0",
                        20,
                        "0",
                        42,
                        "0.5",
                        10,
                        "10",
                        20,
                        "0",
                        10,
                        "10",
                        20,
                        "10"
                    );
                case "a solid":
                    return G(
                        0,
                        "SOLID",
                        8,
                        "0",
                        10,
                        "0",
                        20,
                        "0",
                        30,
                        height,
                        11,
                        "4",
                        21,
                        "0",
                        31,
                        height,
                        12,
                        "0",
                        22,
                        "4",
                        32,
                        height,
                        13,
                        "4",
                        23,
                        "4",
                        33,
                        height
                    );
                case "a ray":
                    return G(0, "RAY", 8, "0", 10, "1", 20, "2", 30, height, 11, "1", 21, "0", 31, "0");
                default:
                    throw new ArgumentOutOfRangeException(nameof(kind), kind, "not a kind");
            }
        }

        private static string InBlock(string record) =>
            G(0, "SECTION", 2, "BLOCKS")
            + G(0, "BLOCK", 8, "0", 2, "B", 70, 0, 10, "0", 20, "0", 30, "0", 3, "B")
            + record
            + G(0, "ENDBLK", 8, "0")
            + G(0, "ENDSEC");

        private static string BlockFile(string record) =>
            File("AC1015", 4, InBlock(record), G(0, "INSERT", 8, "0", 2, "B", 10, "100", 20, "50", 30, "0"));

        [Theory]
        [MemberData(nameof(Records))]
        public void AnEntityAt2eMinus15_IsAShapeOfThePlane_InTheSpaceAndInABlock(string kind, Type plane, Type space)
        {
            Assert.Equal(plane, Plan(R2000(Record(kind, "2E-15")), Tol).Shapes[0].Shape.GetType());
            Assert.Equal(plane, Plan(BlockFile(Record(kind, "2E-15")), Tol).Shapes[0].Shape.GetType());
            Assert.Equal(plane, Plan(R2000(Record(kind, "-2E-15")), Tol).Shapes[0].Shape.GetType());
            Assert.Equal(plane, Plan(BlockFile(Record(kind, "5E-4")), Tol).Shapes[0].Shape.GetType());
            Assert.NotEqual(space, plane);
        }

        [Theory]
        [MemberData(nameof(Records))]
        public void AnEntityAt0Point01_IsAShapeOfSpace_InTheSpaceAndInABlock(string kind, Type plane, Type space)
        {
            Assert.Equal(space, Plan(R2000(Record(kind, "0.01")), Tol).Shapes[0].Shape.GetType());
            Assert.Equal(space, Plan(BlockFile(Record(kind, "0.01")), Tol).Shapes[0].Shape.GetType());
            Assert.NotEqual(space, plane);
        }

        [Theory]
        [MemberData(nameof(Records))]
        public void AnEntityAt2eMinus15_IsAShapeOfSpace_WhereTheToleranceIsSmallerThanThat(
            string kind,
            Type plane,
            Type space
        )
        {
            var tight = new Tolerance(1E-16, 1E-9);

            Assert.Equal(space, Plan(R2000(Record(kind, "2E-15")), tight).Shapes[0].Shape.GetType());
            Assert.Equal(space, Plan(BlockFile(Record(kind, "2E-15")), tight).Shapes[0].Shape.GetType());
            Assert.NotEqual(space, plane);
        }

        [Fact]
        public void ADirectionThatRisesBy2eMinus15_IsNotLevel_ForARayAndTheMajorAxisOfAnEllipse()
        {
            string ray = G(0, "RAY", 8, "0", 10, "1", 20, "2", 30, "0", 11, "1", 21, "0", 31, "2E-15");
            string ellipse = G(
                0,
                "ELLIPSE",
                8,
                "0",
                10,
                "5",
                20,
                "5",
                30,
                "0",
                11,
                "6",
                21,
                "0",
                31,
                "2E-15",
                40,
                "0.5",
                41,
                "0",
                42,
                "6.283185307179586"
            );

            Assert.IsType<GeoRay3>(Plan(R2000(ray), Tol).Shapes[0].Shape);
            Assert.IsType<GeoEllipse3>(Plan(R2000(ellipse), Tol).Shapes[0].Shape);
        }

        [Fact]
        public void AFaceWithEveryCornerWithinTheToleranceOfTheFloor_IsAPolygonOfThePlane()
        {
            DxfFace Face(double z0, double z1) =>
                new DxfFace(P3(0, 0, z0), P3(10, 0, z1), P3(10, 8, z0), P3(0, 8, z1), true, true, true, true);

            Assert.Equal(4, Face(2E-15, -2E-15).ToGeoPolygon2().VertexCount);
            Assert.Equal(4, Face(4E-4, 4E-4).ToGeoPolygon2(Tol).VertexCount);
            Assert.Throws<InvalidOperationException>(() => Face(0.01, 0.01).ToGeoPolygon2());
            Assert.Throws<InvalidOperationException>(() =>
                Face(2E-15, 2E-15).ToGeoPolygon2(new Tolerance(1E-16, 1E-9))
            );
        }

        [Fact]
        public void ALineAt2eMinus15_IsALineInSpace_WhereTheToleranceIsSmallerThanThat()
        {
            var line = new DxfLine(P3(1, 2, 2E-15), P3(11, 2, 2E-15));

            Assert.Throws<InvalidOperationException>(() => line.ToGeoLine2(new Tolerance(1E-16, 1E-9)));
            Assert.Equal(new GeoPoint2(1, 2), line.ToGeoLine2(Tol).StartPoint);
        }
    }
}
