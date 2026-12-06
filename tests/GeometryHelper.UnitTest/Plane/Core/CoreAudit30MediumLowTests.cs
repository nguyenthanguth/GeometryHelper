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
        // Row 30: Core/Intersection2.cs & Core/ArcChain2.cs (non-finite vertices/bulges in loop/chain)
        [Fact]
        public void Row30_NonFiniteArcLoopIntersectionsAndContainment_DoNotThrowOrDisagree()
        {
            var tol = Tolerance.Default;
            var line = new GeoLine2(new GeoPoint2(5.0, -5.0), new GeoPoint2(5.0, 5.0));

            var badBulgeLoop = new GeoPolygonArc2(
                new[] { new GeoPoint2(0.0, 0.0), new GeoPoint2(10.0, 0.0), new GeoPoint2(10.0, 10.0) },
                new[] { 0.0, double.NaN, 0.0 }
            );
            Assert.Empty(Intersection2.GetIntersections(badBulgeLoop, line, tol));
            Assert.False(Containment2.Contains(badBulgeLoop, new GeoPoint2(5.0, 5.0), tol));

            var badVertexLoop = new GeoPolygonArc2(
                new[] { new GeoPoint2(0.0, 0.0), new GeoPoint2(10.0, 0.0), new GeoPoint2(double.NaN, 10.0) },
                new[] { 0.0, 0.0, 0.0 }
            );
            Assert.False(Intersection2.TryIntersectWith(badVertexLoop, line, out _, tol));
            Assert.Empty(Intersection2.GetIntersections(badVertexLoop, line, tol));
        }

        // Row 32: Core/Offset2.cs:457-465, 499-508, 654-662, 87-94
        [Fact]
        public void Row32_OffsetOverflowAndInvalidInputs_HandledCleanly()
        {
            var tol = Tolerance.Default;

            Assert.False(Offset2.TryOffset(new GeoCircle2(GeoPoint2.Origin, 1e308), 1e308, out _, tol));
            Assert.False(Offset2.TryOffset(new GeoRectangle2(GeoPoint2.Origin, 1e308, 10.0), 1e308, out _, tol));

            var hugeLine = new GeoLine2(GeoPoint2.Origin, new GeoPoint2(1e308, 1e308));
            GeoLine2 shifted = Offset2.Offset(hugeLine, 10.0, tol);
            Assert.InRange(Math.Abs(shifted.StartPoint.X - (-10.0 / Math.Sqrt(2.0))), 0.0, 1e-6);
            Assert.InRange(Math.Abs(shifted.StartPoint.Y - (10.0 / Math.Sqrt(2.0))), 0.0, 1e-6);

            Assert.Throws<ArgumentException>(() =>
                Offset2.OffsetThrough(
                    new GeoLine2(GeoPoint2.Origin, new GeoPoint2(10.0, 0.0)),
                    new GeoPoint2(double.NaN, 0.0),
                    tol
                )
            );
        }

        // Row 33: Core/Containment2.cs:202-221, 355-398 (Euclidean corner tolerance on GeoRectangle2)
        [Fact]
        public void Row33_RectangleCornerOutsideEuclideanTolerance_IsOutside()
        {
            var rect = new GeoRectangle2(GeoPoint2.Origin, 10.0, 10.0);
            var point = new GeoPoint2(5.0009, 5.0009);
            var tol = Tolerance.Default;

            Assert.False(Containment2.Contains(rect, point, tol));
            Assert.Equal(PointLocation.OutSide, Containment2.Locate(rect, point, tol));
        }

        // Row 34: Core/Merge2.cs:91-136, 228-241, 468, 517-520
        [Fact]
        public void Row34_MergePolylinesHairpinAndJoinNaN_ProduceValidPolylines()
        {
            var fineTol = new Tolerance(1e-6, 1e-6);
            var p1 = new GeoPolyline2(new[] { new GeoPoint2(0.0, 0.0), new GeoPoint2(0.0, 0.0005) }, fineTol);
            var p2 = new GeoPolyline2(new[] { new GeoPoint2(0.0, 0.0005), new GeoPoint2(0.0, 0.0) }, fineTol);

            GeoPolyline2 merged = Merge2.Polylines(p1, p2, Tolerance.Default);
            Assert.NotNull(merged);
            Assert.Equal(3, merged.VertexCount);
            Assert.True(merged[1].IsEqualTo(new GeoPoint2(0.0, 0.0005), fineTol));

            GeoPolyline2[] joined = Merge2.Join(
                new[] { new GeoLine2(new GeoPoint2(double.NaN, 0.0), new GeoPoint2(10.0, 0.0)) },
                Tolerance.Default
            );
            Assert.Empty(joined);
        }

        // Row 35: Core/Projection2.cs:110-120, 219-236, 322-339, 363-373
        [Fact]
        public void Row35_ProjectionNaNAndLargeCoordinates_ReturnsAccurateResult()
        {
            var tol = Tolerance.Default;

            GeoPoint2 onCircle = Projection2.ProjectToCircle(
                new GeoCircle2(GeoPoint2.Origin, 10.0),
                new GeoPoint2(double.NaN, 0.0),
                tol
            );
            Assert.False(onCircle.IsValid);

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

            GeoVector2 projVec = Projection2.Project(new GeoVector2(1e200, 0.0), new GeoVector2(1e200, 0.0), tol);
            Assert.True(projVec.IsValid);
            Assert.InRange(Math.Abs(projVec.X - 1e200) / 1e200, 0.0, 1e-12);
        }

        // Row 36: Core/BoxFit.cs:130-132, 164-169; Core/Parametrization2.cs:54-57
        [Fact]
        public void Row36_BoxFitAndLineParametrizationAtLargeCoordinates_DoNotOverflow()
        {
            var tol = Tolerance.Default;

            GeoRectangle2 fit = GeoRectangle2.Fit(
                new[] { new GeoPoint2(0.0, 0.0), new GeoPoint2(1e200, 0.0), new GeoPoint2(0.0, 1e200) },
                tol
            );
            Assert.True(fit.Width > 1e199);
            Assert.True(fit.Height > 1e199);

            double t = Parametrization2.GetParameterAtPoint(
                new GeoLine2(GeoPoint2.Origin, new GeoPoint2(1e200, 0.0)),
                new GeoPoint2(5e199, 0.0),
                tol
            );
            Assert.InRange(Math.Abs(t - 0.5), 0.0, 1e-12);
        }

        // Row 37: Core/Ray2.cs:218-230; Core/XLine2.cs:287-305, 371-374; Core/Intersection2.XLine.cs:114
        [Fact]
        public void Row37_RayAndXLineOverflowIntersection_ReturnsFalseNotInfinity()
        {
            var tol = Tolerance.Default;

            var ray1 = new GeoRay2(new GeoPoint2(-1e308, 0.0), new GeoVector2(1.0, 1.0));
            var ray2 = new GeoRay2(new GeoPoint2(1e308, 0.0), new GeoVector2(-1.0, 1.0));
            Assert.False(Intersection2.TryIntersectWith(ray1, ray2, out GeoPoint2 pt1, tol));

            var xline1 = new GeoXLine2(new GeoPoint2(1e308, 0.0), new GeoVector2(1.0, 0.0));
            var xline2 = new GeoXLine2(new GeoPoint2(1e308, -1e308), new GeoVector2(1.0, 1.0));
            Assert.False(Intersection2.TryIntersectWith(xline1, xline2, out GeoPoint2 pt2, tol));
        }

        // Row 38: Core/Ray2.cs:60-61, 134-135, 155-156 (CutPast on near-flat arc)
        [Fact]
        public void Row38_RayCutPastNearFlatArcInChain_AgreesWithXLineNoSpuriousHit()
        {
            var tol = Tolerance.Default;
            // Edge 0 is straight along X from (0,0) to (100,0); Edge 2 is a near-flat arc (R ~ 2.5e8) far off at y=20.
            // Without ArcReach, Ray2.CutPast inflates the ray segment to ~2.5e8, causing IsParallelOver on Edge 0
            // to report a spurious crossing at (50, 0) while XLine2 returns only the real crossing at (100, 0).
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

        // Row 39: Core/Arc2.cs:995, 1010-1011 (GetShortestLineTo near-concentric and tiny radius arcs)
        [Fact]
        public void Row39_ArcGetShortestLineToNearConcentricAndTinyArc_MatchesDistance()
        {
            var arc = new GeoArc2(GeoPoint2.Origin, 10.0, Math.PI / 4.0, 3.0 * Math.PI / 4.0);
            var circle = new GeoCircle2(new GeoPoint2(0.0, -0.05), 20.0);
            var coarseTol = new Tolerance(0.1, 1e-5);

            GeoLine2 seg1 = Arc2.GetShortestLineTo(arc, circle, coarseTol);
            Assert.InRange(Math.Abs(seg1.Length - 9.95), 0.0, 1e-6);

            var tiny = new GeoArc2(GeoPoint2.Origin, 0.0005, 0.0, Math.PI);
            var upper = new GeoArc2(new GeoPoint2(0.0, 10.0), 1.0, Math.PI, 2.0 * Math.PI);
            GeoLine2 seg2 = Arc2.GetShortestLineTo(tiny, upper, Tolerance.Default);
            Assert.InRange(seg2.StartPoint.DistanceTo(new GeoPoint2(0.0, 0.0005)), 0.0, 1e-9);
            Assert.InRange(seg2.EndPoint.DistanceTo(new GeoPoint2(0.0, 9.0)), 0.0, 1e-9);
        }

        // Row 40: Core/Triangle2.cs:260-262, 276-279, 545-548, 574-580
        [Fact]
        public void Row40_DegenerateTriangleShortHullAndSignedDistance_MatchesLocateAndExactSide()
        {
            var t1 = new GeoTriangle2(GeoPoint2.Origin, GeoPoint2.Origin, new GeoPoint2(0.0005, 0.0));
            Assert.Equal(0.0, t1.DistanceTo(t1.C), 12);
            Assert.True(t1.GetClosestPointOnBoundary(t1.C).IsEqualTo(t1.C, default(Tolerance)));

            var t2 = new GeoTriangle2(GeoPoint2.Origin, GeoPoint2.Origin, new GeoPoint2(10.0, 0.0));
            var p = new GeoPoint2(5.0, 0.0005);
            Assert.Equal(PointLocation.OnSide, t2.Locate(p, Tolerance.Default));
            Assert.Equal(0.0, t2.SignedDistanceTo(p, Tolerance.Default), 12);
        }

        // Row 41: Core/Spline2.cs:85-117, 500
        [Fact]
        public void Row41_SplineDistanceToDefaultXLineAndNaNCircle_ReturnsZeroAndNaN()
        {
            var spline = GeoSpline2.FromControlPoints(1, new[] { new GeoPoint2(-10.0, 0.0), new GeoPoint2(10.0, 0.0) });

            Assert.Equal(0.0, spline.DistanceTo(default(GeoXLine2)), 9);
            Assert.True(spline.CollidesWith(default(GeoXLine2), Tolerance.Default));
            Assert.True(double.IsNaN(spline.DistanceTo(new GeoCircle2(double.NaN, 0.0, 5.0))));
        }

        // Row 42: Core/Ellipse2.cs:756-758, 929, 945; Core/Ellipse2.Numerics.cs:262-296, 403-405
        [Fact]
        public void Row42_EllipseLargeCoordinates_IntersectionsContainmentFlattenAndClosestPoint()
        {
            var tol = Tolerance.Default;

            var e1 = new GeoEllipse2(GeoPoint2.Origin, GeoVector2.XAxis, 1e77, 5e76);
            var c1 = new GeoCircle2(new GeoPoint2(1e77, 0.0), 1e77);
            GeoPoint2[] hits = Ellipse2.GetIntersections(e1, c1, tol);
            Assert.Equal(2, hits.Length);

            var e2 = new GeoEllipse2(GeoPoint2.Origin, GeoVector2.XAxis, 1e160, 1e160);
            Assert.True(Ellipse2.Contains(e2, new GeoPoint2(5e159, 0.0), tol));
            GeoPolygon2 poly = e2.ToPolygon();
            Assert.True(poly.VertexCount >= 3);

            var e3 = new GeoEllipse2(GeoPoint2.Origin, GeoVector2.XAxis, 100.0, 50.0);
            GeoPoint2 closest = Ellipse2.GetClosestPointOnBoundary(e3, new GeoPoint2(1e160, 1e160));
            Assert.True(closest.X > 0.0 && closest.Y > 0.0);
        }

        // Row 43: Core/Ellipse2.Intersection.cs:1107-1151 (Touches stall at EqualPoint == 0.0)
        [Fact]
        public void Row43_TwoEllipsesTouchingAtZeroTolerance_DoesNotStallAndFindsBothTouches()
        {
            // Two ellipses concentric at origin with same MinorRadius=100, MajorRadius=300 and 200:
            // they are tangent at (0, 100) and (0, -100) with zero crossings.
            var e1 = new GeoEllipse2(GeoPoint2.Origin, GeoVector2.XAxis, 300.0, 100.0);
            var e2 = new GeoEllipse2(GeoPoint2.Origin, GeoVector2.XAxis, 200.0, 100.0);

            GeoPoint2[] hits = Ellipse2.GetIntersections(e1, e2, default(Tolerance));
            Assert.Equal(2, hits.Length);
        }

        // Row 44: Core/Intersection2.cs:1297 (IsSimple short non-adjacent edge and NaN vertices)
        [Fact]
        public void Row44_IsSimpleWithShortNonAdjacentEdgeAndNaNVertex_ReturnsFalse()
        {
            var tol = new Tolerance(0.01, 1e-5);
            // Edge 0: (0,0)->(10,0). Non-adjacent short edge: (10.009, 0.005)->(10.009, -0.005) (len=0.01, gap=0.009<=0.01)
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

        // Row 45: Core/Face2.cs:885 (NearDisc passes tolerance instead of Exactly to hole edge)
        [Fact]
        public void Row45_FaceCollidesWithCircleNearShortHoleEdge_ReturnsTrue()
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
            // Hole with a vertical edge at x=50 from y=49.95 to y=50.05 (length 0.1 <= tol),
            // whose neighbours lean left so both endpoints are ~0.10115 > 0.1 from the circle inside the hole,
            // while the circle centre (50.2, 50) is 0.2 > 0.1 inside the hole (swallowed) and gap to midpoint is 0.095 <= 0.1.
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

        // Row 46: Core/CurveMeet2.cs:325-336, 236-237 (Swept CW zero-angle & Circles tangent tolerance)
        [Fact]
        public void Row46_CurveMeetStretchCwToStartAndTangentCircles_Succeed()
        {
            var edge = new GeoEdge2(new GeoPoint2(10.0, 0.0), new GeoPoint2(0.0, -10.0), -Math.Tan(Math.PI / 8.0));
            GeoEdge2 stretched = CurveMeet2.Stretch(edge, edge.StartPoint, true);
            Assert.InRange(Math.Abs(stretched.Bulge), 0.0, 1e-9);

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

        // Row 57: Core/Arc2.cs:517 (TrySplitAt full circle with 5e-17 parameter at zero tolerance)
        [Fact]
        public void Row57_FullCircleSplitAtTinyParameterZeroTolerance_ReturnsFalse()
        {
            var full = new GeoArc2(GeoPoint2.Origin, 100.0, 0.0, 0.0);
            bool split = Arc2.TrySplitAt(full, 5e-17, out GeoArc2[] pieces, default(Tolerance));
            Assert.False(split);
            Assert.Single(pieces);
        }

        // Row 58: Core/Spline2.cs:307; Core/Spline2.Ellipse.cs:17-36 (default GeoEllipse2)
        [Fact]
        public void Row58_SplineDistanceToDefaultEllipse_ReturnsNaN()
        {
            var spline = GeoSpline2.FromControlPoints(1, new[] { new GeoPoint2(-10.0, 0.0), new GeoPoint2(10.0, 0.0) });

            Assert.True(double.IsNaN(spline.DistanceTo(default(GeoEllipse2))));
        }
    }
}
