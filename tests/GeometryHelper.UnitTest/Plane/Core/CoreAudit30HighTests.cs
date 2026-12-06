using System;
using GeometryHelper.Core;
using GeometryHelper.Enums;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Plane.Core
{
    public class CoreAudit30HighTests
    {
        [Fact]
        public void SegmentCuttingJustInsideEllipseRim_ReturnsBothCrossingsWhenHalfChordExceedsTolerance()
        {
            var ellipse = new GeoEllipse2(GeoPoint2.Origin, GeoVector2.XAxis, 300.0, 100.0);
            var tol = Tolerance.Default;

            var line = new GeoLine2(new GeoPoint2(-400.0, 99.9995), new GeoPoint2(400.0, 99.9995));
            GeoPoint2[] pts = Ellipse2.GetIntersections(ellipse, line, tol);

            double expectedX = 300.0 * Math.Sqrt(1.0 - (99.9995 / 100.0) * (99.9995 / 100.0));
            Assert.Equal(2, pts.Length);
            Assert.InRange(Math.Abs(pts[0].X - (-expectedX)), 0.0, 1e-3);
            Assert.InRange(Math.Abs(pts[1].X - expectedX), 0.0, 1e-3);
        }

        [Fact]
        public void SegmentStartingPastFootJustInsideEllipseRim_ReturnsSingleCrossing()
        {
            var ellipse = new GeoEllipse2(GeoPoint2.Origin, GeoVector2.XAxis, 300.0, 100.0);
            var tol = Tolerance.Default;

            var line = new GeoLine2(new GeoPoint2(0.5, 99.9995), new GeoPoint2(400.0, 99.9995));
            bool hit = Ellipse2.TryIntersectWith(ellipse, line, out GeoPoint2[] pts, tol);

            double expectedX = 300.0 * Math.Sqrt(1.0 - (99.9995 / 100.0) * (99.9995 / 100.0));
            Assert.True(hit);
            Assert.Single(pts);
            Assert.InRange(Math.Abs(pts[0].X - expectedX), 0.0, 1e-3);
        }

        [Fact]
        public void CurvedChainSplitWithinTolerancePastJointVertex_SplitsIntoTwoChains()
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

        [Fact]
        public void NearFlatArcIntersectingSegment_ReturnsTrueCrossingNotEndpoint()
        {
            var arc = GeoArc2.FromBulge(new GeoPoint2(0.0, 0.0), new GeoPoint2(1000.0, 0.0), 1e-12);
            var line = new GeoLine2(new GeoPoint2(499.0, -0.99), new GeoPoint2(501.0, 1.01));
            var tol = Tolerance.Default;

            bool hit = Arc2.TryIntersectWith(arc, line, out GeoPoint2[] pts, tol);
            Assert.True(hit);
            Assert.Single(pts);
            Assert.InRange(pts[0].DistanceTo(new GeoPoint2(499.99, 0.0)), 0.0, tol.EqualPoint);
        }

        [Fact]
        public void ZeroRadiusCircleShortestLineToArc_MatchesDistanceWithoutThrowing()
        {
            var arc = new GeoArc2(GeoPoint2.Origin, 10.0, 0.0, Math.PI);
            var circle = new GeoCircle2(new GeoPoint2(5.0, 5.0), 0.0);
            var tol = Tolerance.Default;

            GeoLine2 arcLine = Arc2.GetShortestLineTo(arc, circle, tol);
            Assert.InRange(Math.Abs(arcLine.Length - Arc2.DistanceTo(arc, circle, tol)), 0.0, 1e-9);
            Assert.True(arcLine.EndPoint.IsEqualTo(circle.Center, tol));
        }

        [Fact]
        public void ZeroRadiusCircleShortestLineToEdge_MatchesDistanceWithoutThrowing()
        {
            var edge = new GeoEdge2(GeoPoint2.Origin, new GeoPoint2(10.0, 0.0));
            var circle = new GeoCircle2(new GeoPoint2(5.0, 5.0), 0.0);
            var tol = Tolerance.Default;

            GeoLine2 edgeLine = edge.GetShortestLineTo(circle, tol);
            Assert.InRange(Math.Abs(edgeLine.Length - 5.0), 0.0, 1e-9);
            Assert.True(edgeLine.StartPoint.IsEqualTo(new GeoPoint2(5.0, 0.0), tol));
            Assert.True(edgeLine.EndPoint.IsEqualTo(circle.Center, tol));
        }

        [Fact]
        public void EllipseToRectangleWithShortSide_MeasuresExactEdgeNotStartPoint()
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

        [Fact]
        public void HugeSegmentMissingLargeCircle_ReturnsFalseWithoutOverflow()
        {
            var circle = new GeoCircle2(new GeoPoint2(5e199, 3e199), 1e199);
            var line = new GeoLine2(GeoPoint2.Origin, new GeoPoint2(1e200, 0.0));

            Assert.False(Intersection2.TryIntersectWith(circle, line, out GeoPoint2[] pts, Tolerance.Default));
            Assert.Empty(pts);
        }

        [Fact]
        public void HugeSegmentMissingSmallCircle_ReturnsFalseWithoutOverflow()
        {
            var circle = new GeoCircle2(0.0, 0.0, 10.0);
            var line = new GeoLine2(new GeoPoint2(-1e160, 100.0), new GeoPoint2(1e160, 100.0));

            Assert.False(Intersection2.TryIntersectWith(circle, line, out GeoPoint2[] pts, Tolerance.Default));
            Assert.Empty(pts);
        }

        [Fact]
        public void HugeSegmentCrossingEllipse_ReturnsFiniteAccurateCrossings()
        {
            var ellipse = new GeoEllipse2(GeoPoint2.Origin, GeoVector2.XAxis, 300.0, 100.0);
            var line = new GeoLine2(new GeoPoint2(-1e160, 0.0), new GeoPoint2(1e160, 0.0));

            bool hit = Ellipse2.TryIntersectWith(ellipse, line, out GeoPoint2[] pts, Tolerance.Default);
            Assert.True(hit);
            Assert.Equal(2, pts.Length);
            Assert.True(pts[0].IsValid);
            Assert.True(pts[1].IsValid);
            Assert.InRange(Math.Abs(pts[0].X - (-300.0)), 0.0, 1e-3);
            Assert.InRange(Math.Abs(pts[1].X - 300.0), 0.0, 1e-3);
        }

        [Fact]
        public void TwoHugeEqualCircles_IntersectAtFiniteCrossings()
        {
            var c1 = new GeoCircle2(GeoPoint2.Origin, 1e200);
            var c2 = new GeoCircle2(new GeoPoint2(1e200, 0.0), 1e200);

            bool hit = Intersection2.TryIntersectWith(c1, c2, out GeoPoint2[] pts, Tolerance.Default);
            Assert.True(hit);
            Assert.Equal(2, pts.Length);
            Assert.All(pts, p => Assert.True(p.IsValid));
            Assert.InRange(Math.Abs(pts[0].X - 5e199) / 1e200, 0.0, 1e-12);
        }

        [Fact]
        public void TwoHugeSlightlyOffsetCircles_IntersectAtFiniteCrossings()
        {
            var c1 = new GeoCircle2(GeoPoint2.Origin, 1e160);
            var c2 = new GeoCircle2(new GeoPoint2(100.0, 0.0), 1e160);

            bool hit = Intersection2.TryIntersectWith(c1, c2, out GeoPoint2[] pts, Tolerance.Default);
            Assert.True(hit);
            Assert.Equal(2, pts.Length);
            Assert.All(pts, p => Assert.True(p.IsValid));
            Assert.InRange(Math.Abs(pts[0].X - 50.0), 0.0, 1e-6);
            Assert.InRange(Math.Abs(Math.Abs(pts[0].Y) - 1e160) / 1e160, 0.0, 1e-12);
        }

        [Fact]
        public void ConvexHullAtLargeCoordinates_StaysConvexInCounterClockwiseOrder()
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
            Assert.True(hull[0].IsEqualTo(new GeoPoint2(0.0, 0.0), tol));
            Assert.True(hull[1].IsEqualTo(new GeoPoint2(2e155, 1e155), tol));
            Assert.True(hull[2].IsEqualTo(new GeoPoint2(2e155, 3e155), tol));
            Assert.True(hull[3].IsEqualTo(new GeoPoint2(1e155, 2e155), tol));
        }

        [Fact]
        public void PolygonContainmentAtLargeCoordinates_DetectsInteriorPoint()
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
            var inside = new GeoPoint2(0.0, 1.5e200);

            Assert.True(Containment2.Contains(diamond, inside, tol));
            Assert.Equal(PointLocation.Inside, Containment2.Locate(diamond, inside, tol));
        }

        [Fact]
        public void TriangleLocateAtLargeCoordinates_DetectsInteriorPoint()
        {
            var tri = new GeoTriangle2(new GeoPoint2(0.0, 0.0), new GeoPoint2(1e200, 0.0), new GeoPoint2(0.0, 1e200));

            Assert.Equal(
                PointLocation.Inside,
                Containment2.Locate(tri, new GeoPoint2(2e199, 2e199), Tolerance.Default)
            );
        }

        [Fact]
        public void LineGetSideAtLargeCoordinates_ReturnsLeftWithoutOverflow()
        {
            var hugeLine = new GeoLine2(new GeoPoint2(0.0, 0.0), new GeoPoint2(1e200, 1e200));

            Assert.Equal(LineSide.Left, Containment2.GetSide(hugeLine, new GeoPoint2(1e200, 2e200), Tolerance.Default));
        }

        [Fact]
        public void LineGetSideWithNaNPoint_ThrowsArgumentException()
        {
            var line = new GeoLine2(new GeoPoint2(0.0, 0.0), new GeoPoint2(10.0, 0.0));

            Assert.Throws<ArgumentException>(() =>
                Containment2.GetSide(line, new GeoPoint2(double.NaN, 0.0), Tolerance.Default)
            );
        }

        [Fact]
        public void SplitFaceNearCornerWithFineTolerance_HonoursCallerTolerance()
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

            bool split = Splition2.TrySplitBy(
                face,
                cornerCutter,
                out GeoFace2[] leftFaces,
                out GeoFace2[] rightFaces,
                fineTol
            );
            Assert.True(split);
            Assert.NotEmpty(leftFaces);
            Assert.NotEmpty(rightFaces);
        }

        [Fact]
        public void SplitPolygonWithTinyCutterAtUltraFineTolerance_Succeeds()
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
            var tinyCutter = new GeoLine2(new GeoPoint2(5.0, 0.0), new GeoPoint2(5.0, 1e-6));
            var ultraFineTol = new Tolerance(1e-9, 1e-9);

            bool split = Splition2.TrySplitBy(
                square,
                tinyCutter,
                out GeoPolygon2[] leftPolys,
                out GeoPolygon2[] rightPolys,
                ultraFineTol
            );
            Assert.True(split);
            Assert.NotEmpty(leftPolys);
            Assert.NotEmpty(rightPolys);
        }
    }
}
