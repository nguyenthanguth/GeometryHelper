using System;
using GeometryHelper.Core;
using GeometryHelper.Enums;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Plane.Core
{
    public class CoreAudit30HighTests
    {
        // Row 8: Core/Ellipse2.Intersection.cs:596-601 (Crossings)
        [Fact]
        public void Row08_EllipseLineCrossingJustInsideRim_ReturnsTwoDistinctIntersections()
        {
            var ellipse = new GeoEllipse2(GeoPoint2.Origin, GeoVector2.XAxis, 300.0, 100.0);
            var tol = Tolerance.Default;

            var line1 = new GeoLine2(new GeoPoint2(-400.0, 99.9995), new GeoPoint2(400.0, 99.9995));
            GeoPoint2[] pts1 = Ellipse2.GetIntersections(ellipse, line1, tol);
            Assert.Equal(2, pts1.Length);
            double expectedX = 300.0 * Math.Sqrt(1.0 - (99.9995 / 100.0) * (99.9995 / 100.0));
            Assert.InRange(Math.Abs(pts1[0].X - (-expectedX)), 0.0, 1e-3);
            Assert.InRange(Math.Abs(pts1[1].X - expectedX), 0.0, 1e-3);

            var line2 = new GeoLine2(new GeoPoint2(0.5, 99.9995), new GeoPoint2(400.0, 99.9995));
            bool hit = Ellipse2.TryIntersectWith(ellipse, line2, out GeoPoint2[] pts2, tol);
            Assert.True(hit);
            Assert.Single(pts2);
            Assert.InRange(Math.Abs(pts2[0].X - expectedX), 0.0, 1e-3);
        }

        // Row 9: Core/ArcChain2.cs:1156 (SplitAt)
        [Fact]
        public void Row09_ArcChainSplitJustPastJointVertex_SplitsIntoTwoChains()
        {
            var chain = new GeoPolylineArc2(
                new[] { new GeoPoint2(0.0, 0.0), new GeoPoint2(10.0, 0.0), new GeoPoint2(20.0, 0.0) }
            );
            var tol = Tolerance.Default;

            GeoPolylineArc2[] byDist = chain.SplitAtDistances(new[] { 10.0005 }, tol);
            Assert.Equal(2, byDist.Length);
            Assert.True(byDist[0].EndPoint.IsEqualTo(new GeoPoint2(10.0, 0.0), tol));
            Assert.True(byDist[1].StartPoint.IsEqualTo(new GeoPoint2(10.0, 0.0), tol));

            var cutter = new GeoLine2(new GeoPoint2(10.0005, -5.0), new GeoPoint2(10.0005, 5.0));
            bool split = chain.TrySplitBy(cutter, out GeoPolylineArc2[] byLine, tol);
            Assert.True(split);
            Assert.Equal(2, byLine.Length);
        }

        // Row 10: Core/Arc2.cs:253-260, 348, 356-359 (TryIntersectWith near-flat arc & line)
        [Fact]
        public void Row10_NearFlatArcLineIntersection_ReturnsTrueCrossingNotEndpoint()
        {
            var arc = GeoArc2.FromBulge(new GeoPoint2(0.0, 0.0), new GeoPoint2(1000.0, 0.0), 1e-12);
            var line = new GeoLine2(new GeoPoint2(499.0, -0.99), new GeoPoint2(501.0, 1.01));
            var tol = Tolerance.Default;

            bool hit = Arc2.TryIntersectWith(arc, line, out GeoPoint2[] pts, tol);
            Assert.True(hit);
            Assert.Single(pts);
            Assert.InRange(pts[0].DistanceTo(new GeoPoint2(499.99, 0.0)), 0.0, tol.EqualPoint);
        }

        // Row 11: Core/Arc2.cs:138, 1032-1035; Geometry/GeoEdge2.Projection.cs:113-119 (zero-radius circle)
        [Fact]
        public void Row11_ZeroRadiusCircleGetShortestLineToArcAndEdge_DoesNotThrow()
        {
            var arc = new GeoArc2(GeoPoint2.Origin, 10.0, 0.0, Math.PI);
            var edge = new GeoEdge2(GeoPoint2.Origin, new GeoPoint2(10.0, 0.0));
            var circle = new GeoCircle2(new GeoPoint2(5.0, 5.0), 0.0);
            var tol = Tolerance.Default;

            GeoLine2 arcLine = Arc2.GetShortestLineTo(arc, circle, tol);
            Assert.InRange(Math.Abs(arcLine.Length - Arc2.DistanceTo(arc, circle, tol)), 0.0, 1e-9);
            Assert.True(arcLine.EndPoint.IsEqualTo(circle.Center, tol));

            GeoLine2 edgeLine = edge.GetShortestLineTo(circle, tol);
            Assert.InRange(Math.Abs(edgeLine.Length - 5.0), 0.0, 1e-9);
            Assert.True(edgeLine.StartPoint.IsEqualTo(new GeoPoint2(5.0, 0.0), tol));
            Assert.True(edgeLine.EndPoint.IsEqualTo(circle.Center, tol));
        }

        // Row 12: Core/Ellipse2.* multi-edge shapes should not apply Stub2.ReadsAsStart to own short sides
        [Fact]
        public void Row12_EllipseToRectangleWithShortSide_MeasuresExactEdgeNotStartPoint()
        {
            var ellipse = new GeoEllipse2(GeoPoint2.Origin, GeoVector2.XAxis, 10.0, 5.0);
            var rect = new GeoRectangle2(new GeoPoint2(15.009, 0.0), 10.0, 0.01, 0.0);
            var tol = new Tolerance(0.01, 1e-5);

            double dist = Ellipse2.DistanceTo(ellipse, rect, tol);
            Assert.InRange(Math.Abs(dist - 0.009), 0.0, 1e-6);
            Assert.True(Ellipse2.CollidesWith(ellipse, rect, tol));

            var nearEdgeRect = new GeoRectangle2(new GeoPoint2(15.009998, 0.0), 10.0, 0.01, 0.0);
            Assert.True(Ellipse2.CollidesWith(ellipse, nearEdgeRect, tol));

            var clearRect = new GeoRectangle2(new GeoPoint2(15.015, 0.0), 10.0, 0.01, 0.0);
            GeoLine2 shortest = Ellipse2.GetShortestLineTo(ellipse, clearRect, tol);
            Assert.InRange(Math.Abs(shortest.Length - 0.015), 0.0, 1e-6);
        }

        // Row 13: Core/Intersection2.cs & Core/Ellipse2.Intersection.cs large segment overflow -> NaN/false hit
        [Fact]
        public void Row13_HugeSegmentAgainstCircleAndEllipse_NoOverflowOrNaN()
        {
            var tol = Tolerance.Default;

            var circle1 = new GeoCircle2(new GeoPoint2(5e199, 3e199), 1e199);
            var line1 = new GeoLine2(GeoPoint2.Origin, new GeoPoint2(1e200, 0.0));
            Assert.False(Intersection2.TryIntersectWith(circle1, line1, out GeoPoint2[] pts1, tol));
            Assert.Empty(pts1);

            var circle2 = new GeoCircle2(0.0, 0.0, 10.0);
            var line2 = new GeoLine2(new GeoPoint2(-1e160, 100.0), new GeoPoint2(1e160, 100.0));
            Assert.False(Intersection2.TryIntersectWith(circle2, line2, out GeoPoint2[] pts2, tol));
            Assert.Empty(pts2);

            var ellipse = new GeoEllipse2(GeoPoint2.Origin, GeoVector2.XAxis, 300.0, 100.0);
            var line3 = new GeoLine2(new GeoPoint2(-1e160, 0.0), new GeoPoint2(1e160, 0.0));
            bool hit3 = Ellipse2.TryIntersectWith(ellipse, line3, out GeoPoint2[] pts3, tol);
            Assert.True(hit3);
            Assert.Equal(2, pts3.Length);
            Assert.True(pts3[0].IsValid);
            Assert.True(pts3[1].IsValid);
            Assert.InRange(Math.Abs(pts3[0].X - (-300.0)), 0.0, 1e-3);
            Assert.InRange(Math.Abs(pts3[1].X - 300.0), 0.0, 1e-3);
        }

        // Row 14: Core/Intersection2.cs:698-714 (TryIntersectWith two huge circles)
        [Fact]
        public void Row14_TwoHugeCirclesIntersection_ReturnsFiniteCrossings()
        {
            var tol = Tolerance.Default;

            var c1 = new GeoCircle2(GeoPoint2.Origin, 1e200);
            var c2 = new GeoCircle2(new GeoPoint2(1e200, 0.0), 1e200);
            bool hit1 = Intersection2.TryIntersectWith(c1, c2, out GeoPoint2[] pts1, tol);
            Assert.True(hit1);
            Assert.Equal(2, pts1.Length);
            Assert.All(pts1, p => Assert.True(p.IsValid));
            Assert.InRange(Math.Abs(pts1[0].X - 5e199) / 1e200, 0.0, 1e-12);

            var c3 = new GeoCircle2(GeoPoint2.Origin, 1e160);
            var c4 = new GeoCircle2(new GeoPoint2(100.0, 0.0), 1e160);
            bool hit2 = Intersection2.TryIntersectWith(c3, c4, out GeoPoint2[] pts2, tol);
            Assert.True(hit2);
            Assert.Equal(2, pts2.Length);
            Assert.All(pts2, p => Assert.True(p.IsValid));
            Assert.InRange(Math.Abs(pts2[0].X - 50.0), 0.0, 1e-6);
            Assert.InRange(Math.Abs(Math.Abs(pts2[0].Y) - 1e160) / 1e160, 0.0, 1e-12);
        }

        // Row 15: Core/ConvexHull2.cs:93-98, 159-160, 238-247 (Cross & DistanceToSegment overflow)
        [Fact]
        public void Row15_ConvexHullAtLargeCoordinates_StaysConvexAndNonSelfIntersecting()
        {
            var tol = Tolerance.Default;
            var pts = new[]
            {
                new GeoPoint2(0.0, 0.0),
                new GeoPoint2(1e155, 2e155),
                new GeoPoint2(2e155, 1e155),
                new GeoPoint2(2e155, 3e155),
            };

            bool ok = ConvexHull2.TryOf(pts, out GeoPolygon2 hull, tol);
            Assert.True(ok);
            Assert.Equal(4, hull.VertexCount);
            // Lower chain must skip (1e155, 2e155): CCW order is (0,0) -> (2e155, 1e155) -> (2e155, 3e155) -> (1e155, 2e155)
            Assert.True(hull[0].IsEqualTo(new GeoPoint2(0.0, 0.0), tol));
            Assert.True(hull[1].IsEqualTo(new GeoPoint2(2e155, 1e155), tol));
            Assert.True(hull[2].IsEqualTo(new GeoPoint2(2e155, 3e155), tol));
            Assert.True(hull[3].IsEqualTo(new GeoPoint2(1e155, 2e155), tol));
        }

        // Row 16: Core/Containment2.cs:266, 439, 631-635, 654-655, 871-886
        [Fact]
        public void Row16_ContainmentAtLargeCoordinatesAndNaN_ReturnsAccurateResults()
        {
            var tol = Tolerance.Default;

            var diamond = new GeoPolygon2(
                new[]
                {
                    new GeoPoint2(0.0, 0.0),
                    new GeoPoint2(1e200, 1e200),
                    new GeoPoint2(0.0, 2e200),
                    new GeoPoint2(-1e200, 1e200),
                }
            );
            var insideDiamond = new GeoPoint2(0.0, 1.5e200);
            Assert.True(Containment2.Contains(diamond, insideDiamond, tol));
            Assert.Equal(PointLocation.Inside, Containment2.Locate(diamond, insideDiamond, tol));

            var tri = new GeoTriangle2(new GeoPoint2(0.0, 0.0), new GeoPoint2(1e200, 0.0), new GeoPoint2(0.0, 1e200));
            Assert.Equal(PointLocation.Inside, Containment2.Locate(tri, new GeoPoint2(2e199, 2e199), tol));

            var hugeLine = new GeoLine2(new GeoPoint2(0.0, 0.0), new GeoPoint2(1e200, 1e200));
            Assert.Equal(LineSide.Left, Containment2.GetSide(hugeLine, new GeoPoint2(1e200, 2e200), tol));

            var normalLine = new GeoLine2(new GeoPoint2(0.0, 0.0), new GeoPoint2(10.0, 0.0));
            Assert.Throws<ArgumentException>(() =>
                Containment2.GetSide(normalLine, new GeoPoint2(double.NaN, 0.0), tol)
            );
        }

        // Row 17: Core/Splition2.Area.cs:162, 175-176, 272-280, 356-366
        [Fact]
        public void Row17_SplitFaceAndPolygonWithFineTolerance_DoesNotThrowGlobalToleranceErrors()
        {
            var square = new GeoPolygon2(
                new[]
                {
                    new GeoPoint2(0.0, 0.0),
                    new GeoPoint2(10.0, 0.0),
                    new GeoPoint2(10.0, 10.0),
                    new GeoPoint2(0.0, 10.0),
                }
            );
            var face = new GeoFace2(square);
            var cornerCutter = new GeoLine2(new GeoPoint2(0.0005, 0.0), new GeoPoint2(0.0, 0.0005));
            var fineTol = new Tolerance(1e-6, 1e-6, Tolerance.DefaultEqualAngleRad, 1e-6);

            bool faceSplit = Splition2.TrySplitBy(
                face,
                cornerCutter,
                out GeoFace2[] leftFaces,
                out GeoFace2[] rightFaces,
                fineTol
            );
            Assert.True(faceSplit);
            Assert.NotEmpty(leftFaces);
            Assert.NotEmpty(rightFaces);

            var tinyCutter = new GeoLine2(new GeoPoint2(5.0, 0.0), new GeoPoint2(5.0, 1e-6));
            var ultraFineTol = new Tolerance(1e-9, 1e-9);
            bool polySplit = Splition2.TrySplitBy(
                square,
                tinyCutter,
                out GeoPolygon2[] leftPolys,
                out GeoPolygon2[] rightPolys,
                ultraFineTol
            );
            Assert.True(polySplit);
            Assert.NotEmpty(leftPolys);
            Assert.NotEmpty(rightPolys);
        }
    }
}
