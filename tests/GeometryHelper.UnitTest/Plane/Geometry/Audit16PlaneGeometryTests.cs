using System;
using System.Collections.Generic;
using GeometryHelper;
using GeometryHelper.Enums;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Plane
{
    /// <summary>
    /// Regression tests for 2D geometry findings from audit16 (rows 2, 3, 7, 8, 11, 12, 13, 18, 23, 25, 36).
    /// </summary>
    public class Audit16PlaneGeometryTests
    {
        private static readonly Tolerance DefaultTol = Tolerance.Default;
        private static readonly Tolerance Tight = new Tolerance(1E-9, 1E-9);

        [Fact]
        public void Row2_GeoArc2IsEqualTo_DistinguishesFullTurnFromTinyArc()
        {
            var full = new GeoArc2(GeoPoint2.Origin, 10.0, 0.0, 0.0);
            var tiny = new GeoArc2(GeoPoint2.Origin, 10.0, 0.0, 1E-5);

            Assert.False(full.IsEqualTo(tiny, DefaultTol));
            Assert.False(tiny.IsEqualTo(full, DefaultTol));

            var almostFull = new GeoArc2(GeoPoint2.Origin, 10.0, 0.0, Math.PI * 2.0 - 1E-5);
            Assert.False(almostFull.IsEqualTo(tiny, DefaultTol));
        }

        [Fact]
        public void Row3_GeoEdge2TransformBy_KeepsRoundPreservesEndpointsAndBulgeDirectly()
        {
            var shallow = new GeoEdge2(new GeoPoint2(0, 0), new GeoPoint2(100, 0), 1E-12);
            GeoEdge2 movedShallow = shallow.TransformBy(GeoTransform2.Identity);

            Assert.True(movedShallow.IsEqualTo(shallow, DefaultTol));
            Assert.Equal(shallow.StartPoint, movedShallow.StartPoint);
            Assert.Equal(shallow.EndPoint, movedShallow.EndPoint);
            Assert.Equal(shallow.Bulge, movedShallow.Bulge);

            var hugeBulge = new GeoEdge2(new GeoPoint2(0, 0), new GeoPoint2(10, 0), 1E13);
            GeoEdge2 movedHuge = hugeBulge.TransformBy(GeoTransform2.Identity);

            Assert.Equal(hugeBulge.StartPoint, movedHuge.StartPoint);
            Assert.Equal(hugeBulge.EndPoint, movedHuge.EndPoint);
            Assert.Equal(hugeBulge.Bulge, movedHuge.Bulge);

            var chain = new GeoPolylineArc2(
                new[] { new GeoPoint2(0, 0), new GeoPoint2(100, 0), new GeoPoint2(200, 0) },
                new[] { 1E-7, 0.0, 0.0 }
            );
            GeoPolylineArc2 scaled = chain.TransformBy(GeoTransform2.Scaling(1E6));

            Assert.Equal(3, scaled.VertexCount);
            Assert.Equal(new GeoPoint2(1E8, 0), scaled[1]);
        }

        [Fact]
        public void Row7_GeoEdge2WithZeroChordAndNonZeroBulge_DoesNotCrashQueries()
        {
            var pointEdge = new GeoEdge2(GeoPoint2.Origin, GeoPoint2.Origin, 1.0);
            var bigBulgePointEdge = new GeoEdge2(GeoPoint2.Origin, GeoPoint2.Origin, 5.0);

            foreach (GeoEdge2 edge in new[] { pointEdge, bigBulgePointEdge })
            {
                Assert.False(edge.IsArc);
                Assert.Equal(0.0, edge.Length);
                Assert.Equal(GeoPoint2.Origin, edge.MidPoint);
                Assert.Equal(5.0, edge.DistanceTo(new GeoPoint2(3, 4), DefaultTol), 12);
                Assert.True(edge.IsPointOn(GeoPoint2.Origin, DefaultTol));
                Assert.False(edge.TrySplitAtParameter(0.5, out _, out _, DefaultTol));
                Assert.False(edge.TryTrimTo(GeoPoint2.Origin, LineEnd.End, out _, DefaultTol));
                Assert.Equal(edge, edge.TransformBy(GeoTransform2.Identity));
            }
        }

        [Fact]
        public void Row8_GeoArc2RotateByWrapsAndValidatesAngle_WhileFromBulgeKeepsExactStartPoint()
        {
            var arc = new GeoArc2(GeoPoint2.Origin, 10.0, 1.5 * Math.PI, 2.0 * Math.PI);

            GeoArc2 rotatedForward = arc.RotateBy(2.0, GeoPoint2.Origin);
            Assert.InRange(rotatedForward.StartAngle, 0.0, Math.PI * 2.0);
            Assert.Equal(1.5 * Math.PI + 2.0 - Math.PI * 2.0, rotatedForward.StartAngle, 12);

            GeoArc2 rotatedBack = arc.RotateBy(-2.0 * Math.PI - 0.5, GeoPoint2.Origin);
            Assert.InRange(rotatedBack.StartAngle, 0.0, Math.PI * 2.0);
            Assert.Equal(1.5 * Math.PI - 0.5, rotatedBack.StartAngle, 12);

            Assert.Throws<ArgumentOutOfRangeException>(() => arc.RotateBy(double.NaN, GeoPoint2.Origin));
            Assert.Throws<ArgumentOutOfRangeException>(() => arc.RotateBy(double.PositiveInfinity, GeoPoint2.Origin));

            // FromBulge and TransformBy keep raw atan2 StartAngle in (-pi, pi] so derived endpoints stay bit-for-bit exact.
            GeoArc2 fromBulge = GeoArc2.FromBulge(new GeoPoint2(0, -10), new GeoPoint2(10, 0), 1.0);
            Assert.InRange(fromBulge.StartAngle, -Math.PI, Math.PI);
            Assert.Equal(new GeoPoint2(0, -10), fromBulge.StartPoint);

            GeoArc2 moved = arc.TransformBy(GeoTransform2.Identity);
            Assert.InRange(moved.StartAngle, -Math.PI, Math.PI);
            Assert.True(moved.IsEqualTo(arc, Tight));
        }

        [Fact]
        public void Row11_GeoCircle2TriangulateSurfaceAndZeroRadiusApproximation()
        {
            var tiny = new GeoCircle2(0, 0, 0.0005);

            Assert.Empty(tiny.TriangulateSurface(0.0, DefaultTol));

            var fineTol = new Tolerance(1E-6, 1E-9);
            GeoTriangle2[] fineTriangles = tiny.TriangulateSurface(0.0, fineTol);
            Assert.NotEmpty(fineTriangles);

            var coarseAreaTol = new Tolerance(1E-6, 1E-6);
            Assert.Empty(tiny.TriangulateSurface(0.0, coarseAreaTol));

            var zero = new GeoCircle2(0, 0, 0.0);
            Assert.Throws<ArgumentOutOfRangeException>(() => zero.ToPolygon());
            Assert.Throws<ArgumentOutOfRangeException>(() => zero.ToPolygonByChordTolerance(0.1));
            Assert.Throws<ArgumentOutOfRangeException>(() => zero.ToPolygonBySpacing(1.0));
            Assert.Throws<ArgumentOutOfRangeException>(() => zero.ToPolygon(8));
            Assert.Throws<ArgumentOutOfRangeException>(() => zero.ToPolyline());
            Assert.Throws<ArgumentOutOfRangeException>(() => zero.ToPolylineByChordTolerance(0.1));
            Assert.Throws<ArgumentOutOfRangeException>(() => zero.ToPolylineBySpacing(1.0));
            Assert.Throws<ArgumentOutOfRangeException>(() => zero.ToPolyline(8));
        }

        [Fact]
        public void Row12_GeoSpline2GetIntersections_AppliesStubRuleConsistentlyWithDistanceAndCollision()
        {
            GeoSpline2 spline = GeoSpline2.FromControlPoints(1, new[] { new GeoPoint2(0, -10), new GeoPoint2(0, 10) });
            var stub = new GeoLine2(new GeoPoint2(0.0015, 0), new GeoPoint2(0.0006, 0));

            Assert.Equal(0.0015, spline.DistanceTo(stub, DefaultTol), 9);
            Assert.False(spline.CollidesWith(stub, DefaultTol));
            Assert.Empty(spline.GetIntersections(stub, DefaultTol));
            Assert.False(spline.TryIntersectWith(stub, out _, DefaultTol));

            var stubEdge = new GeoEdge2(new GeoPoint2(0.0015, 0), new GeoPoint2(0.0006, 0));
            Assert.Empty(spline.GetIntersections(stubEdge, DefaultTol));
            Assert.False(spline.TryIntersectWith(stubEdge, out _, DefaultTol));

            // A stub that truly crosses the spline still reports the crossing.
            var crossingStub = new GeoLine2(new GeoPoint2(-0.0004, 0), new GeoPoint2(0.0005, 0));
            GeoPoint2 hit = Assert.Single(spline.GetIntersections(crossingStub, DefaultTol));
            Assert.True(hit.IsEqualTo(GeoPoint2.Origin, Tight));
        }

        [Fact]
        public void Row13_GeoEdge2IsEqualTo_ChecksGeometryRatherThanRawBulgeDifference()
        {
            // False positive: midpoints are 0.5 apart (500x EqualPoint).
            var straight = new GeoEdge2(new GeoPoint2(0, 0), new GeoPoint2(100000, 0), 0.0);
            var bowed = new GeoEdge2(new GeoPoint2(0, 0), new GeoPoint2(100000, 0), 1E-5);

            Assert.False(straight.IsEqualTo(bowed, DefaultTol));

            // False negative: nearly full circles of radius ~2.5 whose midpoints differ by 5e-8.
            var nearCircleA = new GeoEdge2(new GeoPoint2(0, 0), new GeoPoint2(1E-4, 0), 1E5);
            var nearCircleB = new GeoEdge2(new GeoPoint2(0, 0), new GeoPoint2(1E-4, 0), 1E5 + 1E-3);

            Assert.True(nearCircleA.IsEqualTo(nearCircleB, DefaultTol));
        }

        [Fact]
        public void Row18_GeoArc2FromBulge_RefusesInfiniteBulgeAndAvoidsOverflow()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                GeoArc2.FromBulge(new GeoPoint2(0, 0), new GeoPoint2(10, 0), double.PositiveInfinity)
            );
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                GeoArc2.FromBulge(new GeoPoint2(0, 0), new GeoPoint2(10, 0), double.NegativeInfinity)
            );

            // Small finite bulge whose radius = 2.5e160 would overflow radius * radius.
            GeoArc2 shallow = GeoArc2.FromBulge(new GeoPoint2(0, 0), new GeoPoint2(10, 0), 1E-160);
            Assert.True(shallow.IsValid);
            Assert.Equal(2.5E160, shallow.Radius, 1E150);
            Assert.Equal(5.0, shallow.Center.X, 12);
            Assert.Equal(2.5E160, shallow.Center.Y, 1E150);

            // Huge finite bulge where 4.0 * bulge would overflow to infinity.
            GeoArc2 steep = GeoArc2.FromBulge(new GeoPoint2(0, 0), new GeoPoint2(10, 0), 5E307);
            Assert.True(steep.IsValid);
            Assert.Equal(1.25E308, steep.Radius, 1E298);
            Assert.Equal(-1.25E308, steep.Center.Y, 1E298);

            // Finite bulge whose resulting radius itself overflows double range is refused.
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                GeoArc2.FromBulge(new GeoPoint2(0, 0), new GeoPoint2(10, 0), double.MaxValue)
            );
        }

        [Fact]
        public void Row23_GeoSpline2TranslateAndTransformBy_RefuseCollapseAndOverflow()
        {
            GeoSpline2 unit = GeoSpline2.FromControlPoints(1, new[] { new GeoPoint2(0, 0), new GeoPoint2(1, 0) });
            Assert.Throws<InvalidOperationException>(() => unit.Translate(new GeoVector2(1E20, 0)));

            GeoSpline2 huge = GeoSpline2.FromControlPoints(1, new[] { new GeoPoint2(0, 0), new GeoPoint2(1E308, 0) });
            Assert.Throws<InvalidOperationException>(() => huge.Translate(new GeoVector2(1E308, 0)));

            GeoSpline2 large = GeoSpline2.FromControlPoints(1, new[] { new GeoPoint2(0, 0), new GeoPoint2(1E200, 0) });
            Assert.Throws<InvalidOperationException>(() => large.TransformBy(GeoTransform2.Scaling(1E200)));
        }

        [Fact]
        public void Row25_NonFinitePointQueries_ReturnNaNInsteadOfStart()
        {
            var nanPoint = new GeoPoint2(double.NaN, double.NaN);
            var arc = new GeoArc2(GeoPoint2.Origin, 10.0, 0.0, Math.PI * 0.5);

            Assert.True(double.IsNaN(arc.GetParameterAtPoint(nanPoint, DefaultTol)));
            Assert.True(double.IsNaN(arc.GetParameterAtPoint(new GeoPoint2(double.PositiveInfinity, 0), DefaultTol)));

            GeoSpline2 spline = GeoSpline2.FromControlPoints(1, new[] { new GeoPoint2(10, 20), new GeoPoint2(50, 20) });

            Assert.True(double.IsNaN(spline.GetKnotAtPoint(nanPoint)));
            Assert.True(double.IsNaN(spline.GetParameterAtPoint(nanPoint, DefaultTol)));
            Assert.True(double.IsNaN(spline.GetDistanceAtPoint(nanPoint, DefaultTol)));
            Assert.False(spline.GetClosestPointOnBoundary(nanPoint).IsValid);
            Assert.True(double.IsNaN(spline.GetShortestLineTo(nanPoint, DefaultTol).Length));
        }

        [Fact]
        public void Row36_GeoSpline2FromArcAndFromCircle_RejectDefaultWithOwnParamName()
        {
            var arcEx = Assert.Throws<ArgumentException>(() => GeoSpline2.FromArc(default(GeoArc2)));
            Assert.Equal("arc", arcEx.ParamName);

            var circleEx = Assert.Throws<ArgumentException>(() => GeoSpline2.FromCircle(default(GeoCircle2)));
            Assert.Equal("circle", circleEx.ParamName);
        }
    }
}
