using System;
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
    }
}
