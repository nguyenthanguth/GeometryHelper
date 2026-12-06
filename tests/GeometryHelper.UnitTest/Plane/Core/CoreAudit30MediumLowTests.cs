using System;
using System.Collections.Generic;
using GeometryHelper.Core;
using GeometryHelper.Enums;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Plane.Core
{
    public class CoreAudit30MediumLowTests
    {
        [Fact]
        public void CurvedLoopWithNaNBulge_ReturnsEmptyIntersectionsAndFalseContainment()
        {
            var tol = Tolerance.Default;
            var line = new GeoLine2(new GeoPoint2(5.0, -5.0), new GeoPoint2(5.0, 5.0));
            var badBulgeLoop = new GeoPolygonArc2(
                new[] { new GeoPoint2(0.0, 0.0), new GeoPoint2(10.0, 0.0), new GeoPoint2(10.0, 10.0) },
                new[] { 0.0, double.NaN, 0.0 }
            );

            Assert.Empty(Intersection2.GetIntersections(badBulgeLoop, line, tol));
            Assert.False(Containment2.Contains(badBulgeLoop, new GeoPoint2(5.0, 5.0), tol));
        }

        [Fact]
        public void CurvedLoopWithNaNVertex_ReturnsNoIntersectionsConsistently()
        {
            var tol = Tolerance.Default;
            var line = new GeoLine2(new GeoPoint2(5.0, -5.0), new GeoPoint2(5.0, 5.0));
            var badVertexLoop = new GeoPolygonArc2(
                new[] { new GeoPoint2(0.0, 0.0), new GeoPoint2(10.0, 0.0), new GeoPoint2(double.NaN, 10.0) },
                new[] { 0.0, 0.0, 0.0 }
            );

            Assert.False(Intersection2.TryIntersectWith(badVertexLoop, line, out _, tol));
            Assert.Empty(Intersection2.GetIntersections(badVertexLoop, line, tol));
        }

        [Fact]
        public void TryOffsetCircleAndRectangleBeyondDoubleMax_ReturnsFalse()
        {
            var tol = Tolerance.Default;

            Assert.False(Offset2.TryOffset(new GeoCircle2(GeoPoint2.Origin, 1e308), 1e308, out _, tol));
            Assert.False(Offset2.TryOffset(new GeoRectangle2(GeoPoint2.Origin, 1e308, 10.0), 1e308, out _, tol));
        }

        [Fact]
        public void OffsetHugeSegment_ShiftsPerpendicularlyWithoutOverflow()
        {
            var hugeLine = new GeoLine2(GeoPoint2.Origin, new GeoPoint2(1e308, 1e308));
            GeoLine2 shifted = Offset2.Offset(hugeLine, 10.0, Tolerance.Default);

            Assert.InRange(Math.Abs(shifted.StartPoint.X - (-10.0 / Math.Sqrt(2.0))), 0.0, 1e-6);
            Assert.InRange(Math.Abs(shifted.StartPoint.Y - (10.0 / Math.Sqrt(2.0))), 0.0, 1e-6);
        }

        [Fact]
        public void OffsetSegmentWithNaNEndpoint_ReturnsNaNSegmentWithoutThrowing()
        {
            var nanLine = new GeoLine2(new GeoPoint2(double.NaN, 0.0), new GeoPoint2(10.0, 0.0));
            GeoLine2 shifted = Offset2.Offset(nanLine, 5.0, Tolerance.Default);

            Assert.False(shifted.IsValid);
        }

        [Fact]
        public void OffsetThroughWithNaNPoint_ThrowsArgumentException()
        {
            var line = new GeoLine2(GeoPoint2.Origin, new GeoPoint2(10.0, 0.0));

            Assert.Throws<ArgumentException>(() =>
                Offset2.OffsetThrough(line, new GeoPoint2(double.NaN, 0.0), Tolerance.Default)
            );
        }

        [Fact]
        public void RectangleCornerOutsideEuclideanTolerance_IsClassifiedOutside()
        {
            var rect = new GeoRectangle2(GeoPoint2.Origin, 10.0, 10.0);
            var point = new GeoPoint2(5.0009, 5.0009);
            var tol = Tolerance.Default;

            Assert.False(Containment2.Contains(rect, point, tol));
            Assert.Equal(PointLocation.OutSide, Containment2.Locate(rect, point, tol));
        }

        [Fact]
        public void MergePolylinesFormingHairpin_PreservesMiddleVertex()
        {
            var fineTol = new Tolerance(1e-6, 1e-6);
            var p1 = new GeoPolyline2(new[] { new GeoPoint2(0.0, 0.0), new GeoPoint2(0.0, 0.0005) }, fineTol);
            var p2 = new GeoPolyline2(new[] { new GeoPoint2(0.0, 0.0005), new GeoPoint2(0.0, 0.0) }, fineTol);

            GeoPolyline2 merged = Merge2.Polylines(p1, p2, Tolerance.Default);
            Assert.NotNull(merged);
            Assert.Equal(3, merged.VertexCount);
            Assert.True(merged[1].IsEqualTo(new GeoPoint2(0.0, 0.0005), fineTol));
        }

        [Fact]
        public void MergeJoinWithNaNSegment_ReturnsEmptyArray()
        {
            GeoPolyline2[] joined = Merge2.Join(
                new[] { new GeoLine2(new GeoPoint2(double.NaN, 0.0), new GeoPoint2(10.0, 0.0)) },
                Tolerance.Default
            );

            Assert.Empty(joined);
        }

        [Fact]
        public void ProjectNaNPointToCircle_ReturnsInvalidPoint()
        {
            GeoPoint2 onCircle = Projection2.ProjectToCircle(
                new GeoCircle2(GeoPoint2.Origin, 10.0),
                new GeoPoint2(double.NaN, 0.0),
                Tolerance.Default
            );

            Assert.False(onCircle.IsValid);
        }

        [Fact]
        public void ProjectPointToLargeCoordinatePolygon_ReturnsNearestCorner()
        {
            var tol = Tolerance.Default;
            var poly = new GeoPolygon2(
                new[]
                {
                    new GeoPoint2(0.0, 0.0),
                    new GeoPoint2(1e160, 0.0),
                    new GeoPoint2(1e160, 1e160),
                    new GeoPoint2(0.0, 1e160),
                }
            );

            GeoPoint2 projPoly = Projection2.ProjectToPolygon(poly, new GeoPoint2(1e160, 1e160 + 1e155), tol);
            Assert.True(projPoly.IsEqualTo(new GeoPoint2(1e160, 1e160), tol));
        }

        [Fact]
        public void ProjectHugeVectorOntoItself_ReturnsOriginalVectorWithoutOverflow()
        {
            GeoVector2 projVec = Projection2.Project(
                new GeoVector2(1e200, 0.0),
                new GeoVector2(1e200, 0.0),
                Tolerance.Default
            );

            Assert.True(projVec.IsValid);
            Assert.InRange(Math.Abs(projVec.X - 1e200) / 1e200, 0.0, 1e-12);
        }

        [Fact]
        public void MinimumBoundingRectangleAtLargeCoordinates_MatchesExactTriangleDimensionsAndCenter()
        {
            GeoRectangle2 fit = GeoRectangle2.Fit(
                new[] { new GeoPoint2(0.0, 0.0), new GeoPoint2(1e200, 0.0), new GeoPoint2(0.0, 1e200) },
                Tolerance.Default
            );

            double expectedLong = Math.Sqrt(2.0) * 1e200;
            double expectedShort = 0.5 * expectedLong;
            Assert.InRange(Math.Abs(Math.Max(fit.Width, fit.Height) - expectedLong) / expectedLong, 0.0, 1e-12);
            Assert.InRange(Math.Abs(Math.Min(fit.Width, fit.Height) - expectedShort) / expectedShort, 0.0, 1e-12);
            Assert.InRange(Math.Abs(fit.Center.X - 2.5e199) / 1e200, 0.0, 1e-12);
            Assert.InRange(Math.Abs(fit.Center.Y - 2.5e199) / 1e200, 0.0, 1e-12);
        }

        [Fact]
        public void LineParameterAtMidpointOfHugeSegment_ReturnsHalfWithoutOverflow()
        {
            double t = Parametrization2.GetParameterAtPoint(
                new GeoLine2(GeoPoint2.Origin, new GeoPoint2(1e200, 0.0)),
                new GeoPoint2(5e199, 0.0),
                Tolerance.Default
            );

            Assert.InRange(Math.Abs(t - 0.5), 0.0, 1e-12);
        }

        [Fact]
        public void IntersectingRaysWhoseMeetingPointOverflows_ReturnsFalse()
        {
            var ray1 = new GeoRay2(new GeoPoint2(-1e308, 0.0), new GeoVector2(1.0, 1.0));
            var ray2 = new GeoRay2(new GeoPoint2(1e308, 0.0), new GeoVector2(-1.0, 1.0));

            Assert.False(Intersection2.TryIntersectWith(ray1, ray2, out _, Tolerance.Default));
        }

        [Fact]
        public void IntersectingXLinesWhoseMeetingPointOverflows_ReturnsFalse()
        {
            var xline1 = new GeoXLine2(new GeoPoint2(1e308, 0.0), new GeoVector2(1.0, 0.0));
            var xline2 = new GeoXLine2(new GeoPoint2(1e308, -1e308), new GeoVector2(1.0, 1.0));

            Assert.False(Intersection2.TryIntersectWith(xline1, xline2, out _, Tolerance.Default));
        }

        [Fact]
        public void RayIntersectingCurvedChainWithNearFlatArc_AgreesWithXLineWithoutSpuriousHit()
        {
            var tol = Tolerance.Default;
            var chain = new GeoPolylineArc2(
                new[]
                {
                    new GeoPoint2(0.0, 0.0),
                    new GeoPoint2(100.0, 0.0),
                    new GeoPoint2(100.0, 20.0),
                    new GeoPoint2(200.0, 20.0),
                },
                new[] { 0.0, 0.0, 1e-7 }
            );
            Assert.True(chain.GetEdgeAt(2).IsArc);

            var ray = new GeoRay2(new GeoPoint2(0.0, -5e-7), new GeoVector2(1.0, 1e-8));
            var xline = new GeoXLine2(ray.Origin, ray.Direction);

            GeoPoint2[] xlineHits = Intersection2.GetIntersections(chain, xline, tol);
            GeoPoint2[] rayHits = Intersection2.GetIntersections(chain, ray, tol);

            Assert.Single(xlineHits);
            Assert.Single(rayHits);
            Assert.True(rayHits[0].IsEqualTo(xlineHits[0], tol));
        }

        [Fact]
        public void FullTurnArcSweepsAngleWithNaN_ReturnsFalse()
        {
            var full = new GeoArc2(GeoPoint2.Origin, 10.0, 0.0, 0.0);

            Assert.False(Arc2.SweepsAngle(full, double.NaN));
        }

        [Fact]
        public void ShortestLineBetweenNearConcentricArcAndCircle_MatchesExactGap()
        {
            var arc = new GeoArc2(GeoPoint2.Origin, 10.0, Math.PI / 4.0, 3.0 * Math.PI / 4.0);
            var circle = new GeoCircle2(new GeoPoint2(0.0, -0.05), 20.0);
            var coarseTol = new Tolerance(0.1, 1e-5);

            GeoLine2 seg = Arc2.GetShortestLineTo(arc, circle, coarseTol);
            Assert.InRange(Math.Abs(seg.Length - 9.95), 0.0, 1e-6);
        }

        [Fact]
        public void ShortestLineFromTinyArcToOtherArc_DoesNotSnapToStartPoint()
        {
            var tiny = new GeoArc2(GeoPoint2.Origin, 0.0005, 0.0, Math.PI);
            var upper = new GeoArc2(new GeoPoint2(0.0, 10.0), 1.0, Math.PI, 2.0 * Math.PI);

            GeoLine2 seg = Arc2.GetShortestLineTo(tiny, upper, Tolerance.Default);
            Assert.InRange(seg.StartPoint.DistanceTo(new GeoPoint2(0.0, 0.0005)), 0.0, 1e-9);
            Assert.InRange(seg.EndPoint.DistanceTo(new GeoPoint2(0.0, 9.0)), 0.0, 1e-9);
        }

        [Fact]
        public void DegenerateShortTriangle_MeasuresExactHullWithoutCollapsingToStart()
        {
            var triangle = new GeoTriangle2(GeoPoint2.Origin, GeoPoint2.Origin, new GeoPoint2(0.0005, 0.0));

            Assert.Equal(0.0, triangle.DistanceTo(triangle.C), 12);
            Assert.True(triangle.GetClosestPointOnBoundary(triangle.C).IsEqualTo(triangle.C, default(Tolerance)));
        }

        [Fact]
        public void DegenerateTriangleSignedDistanceOnSidePoint_ReturnsZero()
        {
            var triangle = new GeoTriangle2(GeoPoint2.Origin, GeoPoint2.Origin, new GeoPoint2(10.0, 0.0));
            var point = new GeoPoint2(5.0, 0.0005);

            Assert.Equal(PointLocation.OnSide, triangle.Locate(point, Tolerance.Default));
            Assert.Equal(0.0, triangle.SignedDistanceTo(point, Tolerance.Default), 12);
        }

        [Fact]
        public void SplineDistanceAndCollisionWithDefaultXLine_ReturnsZeroAndTrue()
        {
            var spline = GeoSpline2.FromControlPoints(1, new[] { new GeoPoint2(-10.0, 0.0), new GeoPoint2(10.0, 0.0) });

            Assert.Equal(0.0, spline.DistanceTo(default(GeoXLine2)), 9);
            Assert.True(spline.CollidesWith(default(GeoXLine2), Tolerance.Default));
        }

        [Fact]
        public void SplineDistanceToNaNCircle_ReturnsNaN()
        {
            var spline = GeoSpline2.FromControlPoints(1, new[] { new GeoPoint2(-10.0, 0.0), new GeoPoint2(10.0, 0.0) });

            Assert.True(double.IsNaN(spline.DistanceTo(new GeoCircle2(double.NaN, 0.0, 5.0))));
        }

        [Fact]
        public void HugeEllipseAndCircle_FindBothCrossingsWithoutOverflow()
        {
            var ellipse = new GeoEllipse2(GeoPoint2.Origin, GeoVector2.XAxis, 1e77, 5e76);
            var circle = new GeoCircle2(new GeoPoint2(1e77, 0.0), 1e77);

            GeoPoint2[] hits = Ellipse2.GetIntersections(ellipse, circle, Tolerance.Default);
            Assert.Equal(2, hits.Length);
        }

        [Fact]
        public void HugeEllipseContainmentAndFlatten_SucceedWithoutOverflow()
        {
            var ellipse = new GeoEllipse2(GeoPoint2.Origin, GeoVector2.XAxis, 1e160, 1e160);

            Assert.True(Ellipse2.Contains(ellipse, new GeoPoint2(5e159, 0.0), Tolerance.Default));
            GeoPolygon2 poly = ellipse.ToPolygon();
            Assert.True(poly.VertexCount >= 3);
        }

        [Fact]
        public void EllipseClosestPointForHugeQueryPoint_ReturnsFirstQuadrantPoint()
        {
            var ellipse = new GeoEllipse2(GeoPoint2.Origin, GeoVector2.XAxis, 100.0, 50.0);

            GeoPoint2 closest = Ellipse2.GetClosestPointOnBoundary(ellipse, new GeoPoint2(1e160, 1e160));
            Assert.True(closest.X > 0.0 && closest.Y > 0.0);
        }

        [Fact]
        public void TwoTangentEllipsesAtZeroTolerance_FindBothTouchesWithoutStalling()
        {
            var e1 = new GeoEllipse2(GeoPoint2.Origin, GeoVector2.XAxis, 300.0, 100.0);
            var e2 = new GeoEllipse2(GeoPoint2.Origin, GeoVector2.XAxis, 200.0, 100.0);

            GeoPoint2[] hits = Ellipse2.GetIntersections(e1, e2, default(Tolerance));
            Assert.Equal(2, hits.Length);
        }

        [Fact]
        public void PolygonIsSimpleWithShortNonAdjacentEdgeNearSide_ReturnsFalse()
        {
            var tol = new Tolerance(0.01, 1e-5);
            var poly = new GeoPolygon2(
                new[]
                {
                    new GeoPoint2(0.0, 0.0),
                    new GeoPoint2(10.0, 0.0),
                    new GeoPoint2(10.0, 5.0),
                    new GeoPoint2(15.0, 5.0),
                    new GeoPoint2(15.0, 0.005),
                    new GeoPoint2(10.009, 0.005),
                    new GeoPoint2(10.009, -0.005),
                    new GeoPoint2(15.0, -0.005),
                    new GeoPoint2(15.0, -5.0),
                    new GeoPoint2(0.0, -5.0),
                },
                new Tolerance(1e-6, 1e-6)
            );

            Assert.False(Intersection2.IsSimple(poly, tol));
        }

        [Fact]
        public void PolygonIsSimpleWithNaNVertex_ReturnsFalse()
        {
            var nanPoly = new GeoPolygon2(
                new[]
                {
                    new GeoPoint2(0.0, 0.0),
                    new GeoPoint2(10.0, 0.0),
                    new GeoPoint2(10.0, 10.0),
                    new GeoPoint2(double.NaN, 10.0),
                },
                4
            );

            Assert.False(Intersection2.IsSimple(nanPoly, Tolerance.Default));
        }

        [Fact]
        public void FaceCollidesWithCircleNearShortHoleEdge_ReturnsTrue()
        {
            var tol = new Tolerance(0.1, 1e-5);
            var fineTol = new Tolerance(1e-6, 1e-6);
            var outer = new GeoPolygon2(
                new[]
                {
                    new GeoPoint2(0.0, 0.0),
                    new GeoPoint2(100.0, 0.0),
                    new GeoPoint2(100.0, 100.0),
                    new GeoPoint2(0.0, 100.0),
                }
            );
            var hole = new GeoPolygon2(
                new[]
                {
                    new GeoPoint2(50.0, 49.95),
                    new GeoPoint2(50.0, 50.05),
                    new GeoPoint2(49.0, 60.0),
                    new GeoPoint2(70.0, 60.0),
                    new GeoPoint2(70.0, 40.0),
                    new GeoPoint2(49.0, 40.0),
                },
                fineTol
            );
            var face = new GeoFace2(outer, new[] { hole });
            var circle = new GeoCircle2(new GeoPoint2(50.2, 50.0), 0.105);

            Assert.InRange(Face2.DistanceTo(face, circle, tol), 0.094, 0.096);
            Assert.True(Face2.CollidesWith(face, circle, tol));
        }

        [Fact]
        public void CurveMeetStretchClockwiseArcToStartPoint_ProducesZeroBulge()
        {
            var edge = new GeoEdge2(new GeoPoint2(10.0, 0.0), new GeoPoint2(0.0, -10.0), -Math.Tan(Math.PI / 8.0));
            GeoEdge2 stretched = CurveMeet2.Stretch(edge, edge.StartPoint, true);

            Assert.InRange(Math.Abs(stretched.Bulge), 0.0, 1e-9);
        }

        [Fact]
        public void CurveMeetCirclesExternallyTangentWithinTolerance_FindsTouchPoint()
        {
            var found = new List<GeoPoint2>();
            CurveMeet2.Circles(
                found,
                GeoPoint2.Origin,
                10.0,
                new GeoPoint2(20.0 + 1e-12, 0.0),
                10.0,
                Tolerance.Default
            );

            Assert.NotEmpty(found);
        }

        [Fact]
        public void FullCircleSplitAtTinyParameterZeroTolerance_ReturnsFalse()
        {
            var full = new GeoArc2(GeoPoint2.Origin, 100.0, 0.0, 0.0);
            bool split = Arc2.TrySplitAt(full, 5e-17, out GeoArc2[] pieces, default(Tolerance));

            Assert.False(split);
            Assert.Single(pieces);
        }

        [Fact]
        public void SplineDistanceToDefaultEllipse_ReturnsNaN()
        {
            var spline = GeoSpline2.FromControlPoints(1, new[] { new GeoPoint2(-10.0, 0.0), new GeoPoint2(10.0, 0.0) });

            Assert.True(double.IsNaN(spline.DistanceTo(default(GeoEllipse2))));
        }
    }
}
