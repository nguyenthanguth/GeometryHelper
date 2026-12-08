using System;
using System.Collections.Generic;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The area enclosed by a <see cref="DxfSpline"/> (closed, open, periodic, rational, planar in 3D, non-planar and far
    /// from the origin) against AutoCAD 2021's <c>AREA Object</c> / <c>vlax-curve-getArea</c>, and the precision of
    /// <see cref="DxfPolyline.Area"/> and <see cref="DxfPolyline2d.Area"/> far from the origin.
    /// </summary>
    public class DxfSplineAreaTests
    {
        private static readonly Tolerance AreaTolerance = new Tolerance(1E-6, 1E-5, 1E-5, 1E-6);

        private static void AssertArea(double expected, double actual, Tolerance tolerance)
        {
            Assert.True(
                Math.Abs(expected - actual) <= tolerance.EqualPoint,
                $"Expected area {expected:R} within {tolerance.EqualPoint:G}, got {actual:R} (diff {Math.Abs(expected - actual):G})."
            );
        }

        private static DxfSpline FitSpline(IEnumerable<GeoPoint3> points, bool periodic)
        {
            var spline = new DxfSpline();
            spline.FitData = new DxfFitData(points, 3, 0.0) { Periodic = periodic };
            return spline;
        }

        [Fact]
        public void ClosedFitSpline_MatchesAutoCadArea()
        {
            // AutoCAD 2021: SPLINE _M _F (20,60)-(30,60)-(30,70)-(20,70)-_C (70=1067) -> AREA=151.8783110557296.
            var closedFit = new DxfSpline(
                3,
                false,
                true,
                true,
                new[]
                {
                    new GeoPoint3(20.0, 60.0, 0.0),
                    new GeoPoint3(22.631174057921, 57.953531288284, 0.0),
                    new GeoPoint3(32.443782546605, 57.305629447878, 0.0),
                    new GeoPoint3(32.5, 72.5, 0.0),
                    new GeoPoint3(17.556217453395, 72.694370552122, 0.0),
                    new GeoPoint3(17.368825942079, 62.046468711716, 0.0),
                    new GeoPoint3(20.0, 60.0, 0.0),
                },
                new[] { 0.0, 0.0, 0.0, 0.0, 10.0, 20.0, 30.0, 40.0, 40.0, 40.0, 40.0 },
                null,
                1E-10,
                1E-10
            );
            AssertArea(151.8783110557296, closedFit.Area, AreaTolerance);

            // AutoCAD 2021: periodic cubic fit through the same 10x10 square (70=3115) -> AREA=152.5000000000000.
            DxfSpline periodicFit = FitSpline(
                new[]
                {
                    new GeoPoint3(20, 60, 0),
                    new GeoPoint3(30, 60, 0),
                    new GeoPoint3(30, 70, 0),
                    new GeoPoint3(20, 70, 0),
                },
                periodic: true
            );
            AssertArea(152.5, periodicFit.Area, AreaTolerance);

            periodicFit.ReverseCurve();
            AssertArea(152.5, periodicFit.Area, AreaTolerance);
        }

        [Fact]
        public void ClosedCvPeriodicAndNonPeriodicSplines_MatchAutoCadArea()
        {
            // AutoCAD 2021: SPLINE _M _C (0,0)-(10,0)-(10,10)-(0,10)-_C -> AREA=65.0 (64.99999999994312).
            var periodicCv = new DxfSpline(
                3,
                false,
                true,
                true,
                new[]
                {
                    new GeoPoint3(0, 5, 0),
                    new GeoPoint3(0, 0, 0),
                    new GeoPoint3(10, 0, 0),
                    new GeoPoint3(10, 10, 0),
                    new GeoPoint3(0, 10, 0),
                    new GeoPoint3(0, 5, 0),
                },
                new[] { 0.0, 0.0, 0.0, 0.0, 1.0, 2.0, 3.0, 3.0, 3.0, 3.0 },
                null,
                1E-10,
                1E-10
            );
            AssertArea(65.0, periodicCv.Area, AreaTolerance);

            // AutoCAD 2021: non-periodic closed cubic (70=9) -> AREA=110.425 (110.4249999997985).
            var nonPeriodicCv = new DxfSpline(
                3,
                false,
                true,
                false,
                new[]
                {
                    new GeoPoint3(0, 0, 0),
                    new GeoPoint3(10, 0, 0),
                    new GeoPoint3(12, 10, 0),
                    new GeoPoint3(5, 15, 0),
                    new GeoPoint3(-2, 8, 0),
                    new GeoPoint3(0, 0, 0),
                },
                new[] { 0.0, 0.0, 0.0, 0.0, 1.0, 2.0, 3.0, 3.0, 3.0, 3.0 },
                null,
                1E-10,
                1E-10
            );
            AssertArea(110.425, nonPeriodicCv.Area, AreaTolerance);
        }

        [Fact]
        public void OpenFitAndCvSplines_MatchAutoCadAreaClosedByChord()
        {
            // AutoCAD 2021: SPLINE _M _F (0,60)-(5,65)-(10,60) -> AREA=31.25.
            DxfSpline openFitSym = FitSpline(
                new[] { new GeoPoint3(0, 60, 0), new GeoPoint3(5, 65, 0), new GeoPoint3(10, 60, 0) },
                periodic: false
            );
            AssertArea(31.25, openFitSym.Area, AreaTolerance);

            // AutoCAD 2021: SPLINE _M _F (0,0)-(10,20)-(25,18)-(40,5) -> AREA=522.6469016052012.
            DxfSpline openFitOneSide = FitSpline(
                new[]
                {
                    new GeoPoint3(0, 0, 0),
                    new GeoPoint3(10, 20, 0),
                    new GeoPoint3(25, 18, 0),
                    new GeoPoint3(40, 5, 0),
                },
                periodic: false
            );
            AssertArea(522.6469016052012, openFitOneSide.Area, AreaTolerance);

            // AutoCAD 2021: SPLINE _M _C (0,0)-(10,20)-(25,18)-(40,5) -> AREA=339.0.
            var openCvOneSide = new DxfSpline(
                3,
                false,
                false,
                false,
                new[]
                {
                    new GeoPoint3(0, 0, 0),
                    new GeoPoint3(10, 20, 0),
                    new GeoPoint3(25, 18, 0),
                    new GeoPoint3(40, 5, 0),
                },
                new[] { 0.0, 0.0, 0.0, 0.0, 1.0, 1.0, 1.0, 1.0 },
                null,
                1E-10,
                1E-10
            );
            AssertArea(339.0, openCvOneSide.Area, AreaTolerance);

            // AutoCAD 2021: vlax-curve-getArea on open cubic (0,0)-(10,20)-(25,5)-(40,15) -> 112.5 (signed Green's theorem).
            var openCvCrossing = new DxfSpline(
                3,
                false,
                false,
                false,
                new[]
                {
                    new GeoPoint3(0, 0, 0),
                    new GeoPoint3(10, 20, 0),
                    new GeoPoint3(25, 5, 0),
                    new GeoPoint3(40, 15, 0),
                },
                new[] { 0.0, 0.0, 0.0, 0.0, 1.0, 1.0, 1.0, 1.0 },
                null,
                1E-10,
                1E-10
            );
            AssertArea(112.5, openCvCrossing.Area, AreaTolerance);
        }

        [Fact]
        public void PeriodicUnclampedAndSplineditClosedSplines_MatchAutoCadArea()
        {
            // AutoCAD 2021: unclamped periodic cubic around 10x10 square (knots -3..7) -> AREA=610/9 = 67.77777777777778.
            var unclamped = new DxfSpline(
                3,
                false,
                true,
                true,
                new[]
                {
                    new GeoPoint3(0, 0, 0),
                    new GeoPoint3(10, 0, 0),
                    new GeoPoint3(10, 10, 0),
                    new GeoPoint3(0, 10, 0),
                    new GeoPoint3(0, 0, 0),
                    new GeoPoint3(10, 0, 0),
                    new GeoPoint3(10, 10, 0),
                },
                new[] { -3.0, -2.0, -1.0, 0.0, 1.0, 2.0, 3.0, 4.0, 5.0, 6.0, 7.0 },
                null,
                1E-10,
                1E-10
            );
            AssertArea(610.0 / 9.0, unclamped.Area, AreaTolerance);

            // AutoCAD 2021: fit (0,0)-(30,0)-(30,15)-(20,15) closed via SPLINEDIT _C (70=1067) -> AREA=559.4135745775283.
            var splineditClosed = new DxfSpline(
                3,
                false,
                true,
                true,
                new[]
                {
                    new GeoPoint3(0.0, 0.0, 0.0),
                    new GeoPoint3(5.547001962252, -8.320502943378, 0.0),
                    new GeoPoint3(32.884869196457, -10.415920509383, 0.0),
                    new GeoPoint3(33.304716116651, 17.587594412919, 0.0),
                    new GeoPoint3(15.114817254525, 14.526621380460, 0.0),
                    new GeoPoint3(-4.622501635210, 6.933752452815, 0.0),
                    new GeoPoint3(0.0, 0.0, 0.0),
                },
                new[] { 0.0, 0.0, 0.0, 0.0, 30.0, 45.0, 55.0, 80.0, 80.0, 80.0, 80.0 },
                null,
                1E-10,
                1E-10
            );
            AssertArea(559.4135745775283, splineditClosed.Area, AreaTolerance);
        }

        [Fact]
        public void RationalSplines_CircleAndWeightedOpen_MatchAutoCadArea()
        {
            double w = Math.Sqrt(0.5);

            // AutoCAD 2021: rational quadratic circle R=10 -> AREA=314.1592653589729 (exact 100*pi).
            var circle = new DxfSpline(
                2,
                true,
                true,
                false,
                new[]
                {
                    new GeoPoint3(10, 0, 0),
                    new GeoPoint3(10, 10, 0),
                    new GeoPoint3(0, 10, 0),
                    new GeoPoint3(-10, 10, 0),
                    new GeoPoint3(-10, 0, 0),
                    new GeoPoint3(-10, -10, 0),
                    new GeoPoint3(0, -10, 0),
                    new GeoPoint3(10, -10, 0),
                    new GeoPoint3(10, 0, 0),
                },
                new[] { 0.0, 0.0, 0.0, 0.25, 0.25, 0.5, 0.5, 0.75, 0.75, 1.0, 1.0, 1.0 },
                new[] { 1.0, w, 1.0, w, 1.0, w, 1.0, w, 1.0 },
                1E-10,
                1E-10
            );
            AssertArea(100.0 * Math.PI, circle.Area, new Tolerance(1E-10, 1E-5, 1E-5, 1E-6));

            // AutoCAD 2021: rational quadratic open spline with weights 1,2,1,3,1 -> AREA=106.2105995334332.
            var weightedOpen = new DxfSpline(
                2,
                true,
                false,
                false,
                new[]
                {
                    new GeoPoint3(0, 0, 0),
                    new GeoPoint3(5, 10, 0),
                    new GeoPoint3(10, 2, 0),
                    new GeoPoint3(15, 12, 0),
                    new GeoPoint3(20, 0, 0),
                },
                new[] { 0.0, 0.0, 0.0, 0.5, 0.5, 1.0, 1.0, 1.0 },
                new[] { 1.0, 2.0, 1.0, 3.0, 1.0 },
                1E-10,
                1E-10
            );
            AssertArea(106.2105995334332, weightedOpen.Area, AreaTolerance);
        }

        [Fact]
        public void SplineFarFromOrigin_PreservesPrecision()
        {
            const double far = 1_000_000.0;

            // AutoCAD 2021: periodic fit 10x10 square at (1e6, 1e6) -> 152.5.
            DxfSpline farClosed = FitSpline(
                new[]
                {
                    new GeoPoint3(far + 20, far + 60, 0),
                    new GeoPoint3(far + 30, far + 60, 0),
                    new GeoPoint3(far + 30, far + 70, 0),
                    new GeoPoint3(far + 20, far + 70, 0),
                },
                periodic: true
            );
            AssertArea(152.5, farClosed.Area, AreaTolerance);

            // AutoCAD 2021: open fit at (1e6, 1e6) -> 31.25.
            DxfSpline farOpen = FitSpline(
                new[]
                {
                    new GeoPoint3(far, far + 60, 0),
                    new GeoPoint3(far + 5, far + 65, 0),
                    new GeoPoint3(far + 10, far + 60, 0),
                },
                periodic: false
            );
            AssertArea(31.25, farOpen.Area, new Tolerance(1E-8, 1E-5, 1E-5, 1E-6));

            // Small rational circle (R = 0.1) at (7e6, 7e6): without origin shift, x*dy cancels to garbage.
            const double site = 7_000_000.0;
            const double r = 0.1;
            double w = Math.Sqrt(0.5);
            var tinyFarCircle = new DxfSpline(
                2,
                true,
                true,
                false,
                new[]
                {
                    new GeoPoint3(site + r, site, 0),
                    new GeoPoint3(site + r, site + r, 0),
                    new GeoPoint3(site, site + r, 0),
                    new GeoPoint3(site - r, site + r, 0),
                    new GeoPoint3(site - r, site, 0),
                    new GeoPoint3(site - r, site - r, 0),
                    new GeoPoint3(site, site - r, 0),
                    new GeoPoint3(site + r, site - r, 0),
                    new GeoPoint3(site + r, site, 0),
                },
                new[] { 0.0, 0.0, 0.0, 0.25, 0.25, 0.5, 0.5, 0.75, 0.75, 1.0, 1.0, 1.0 },
                new[] { 1.0, w, 1.0, w, 1.0, w, 1.0, w, 1.0 },
                1E-10,
                1E-10
            );
            AssertArea(Math.PI * r * r, tinyFarCircle.Area, new Tolerance(1E-9, 1E-5, 1E-5, 1E-6));
        }

        [Fact]
        public void Planar3DSplines_InXzAndTiltedPlanes_MatchAutoCadArea()
        {
            // AutoCAD 2021: XZ plane open cubic (0,0,0)-(10,0,20)-(20,0,20)-(30,0,0) -> AREA=300.0.
            var xzOpen = new DxfSpline(
                3,
                false,
                false,
                false,
                new[]
                {
                    new GeoPoint3(0, 0, 0),
                    new GeoPoint3(10, 0, 20),
                    new GeoPoint3(20, 0, 20),
                    new GeoPoint3(30, 0, 0),
                },
                new[] { 0.0, 0.0, 0.0, 0.0, 1.0, 1.0, 1.0, 1.0 },
                null,
                1E-10,
                1E-10
            );
            AssertArea(300.0, xzOpen.Area, AreaTolerance);

            // AutoCAD 2021: closed cubic in plane z = x -> AREA=156.1645326247641 (110.425 * sqrt(2)).
            var tiltedClosed = new DxfSpline(
                3,
                false,
                true,
                false,
                new[]
                {
                    new GeoPoint3(0, 0, 0),
                    new GeoPoint3(10, 0, 10),
                    new GeoPoint3(12, 10, 12),
                    new GeoPoint3(5, 15, 5),
                    new GeoPoint3(-2, 8, -2),
                    new GeoPoint3(0, 0, 0),
                },
                new[] { 0.0, 0.0, 0.0, 0.0, 1.0, 2.0, 3.0, 3.0, 3.0, 3.0 },
                null,
                1E-10,
                1E-10
            );
            AssertArea(110.425 * Math.Sqrt(2.0), tiltedClosed.Area, AreaTolerance);
        }

        [Fact]
        public void NonPlanar3DNullAndCollinearSplines_ReturnZeroArea()
        {
            // AutoCAD 2021 rejects non-planar 3D closed spline ("Selected object does not have an area").
            var nonPlanar = new DxfSpline(
                3,
                false,
                true,
                false,
                new[]
                {
                    new GeoPoint3(0, 0, 0),
                    new GeoPoint3(10, 0, 0),
                    new GeoPoint3(10, 10, 5),
                    new GeoPoint3(0, 10, 10),
                    new GeoPoint3(-5, 5, 2),
                    new GeoPoint3(0, 0, 0),
                },
                new[] { 0.0, 0.0, 0.0, 0.0, 1.0, 2.0, 3.0, 3.0, 3.0, 3.0 },
                null,
                1E-10,
                1E-10
            );
            Assert.Equal(0.0, nonPlanar.Area);

            Assert.Equal(0.0, new DxfSpline().Area);

            var straight = new DxfSpline(
                1,
                false,
                false,
                false,
                new[] { new GeoPoint3(0, 0, 0), new GeoPoint3(30, 40, 0) },
                new[] { 0.0, 0.0, 1.0, 1.0 },
                null,
                1E-10,
                1E-10
            );
            AssertArea(0.0, straight.Area, AreaTolerance);
        }

        [Fact]
        public void Degree1AndDegree5Splines_MatchAutoCadArea()
        {
            // AutoCAD 2021: degree-1 rectangle 10x5 -> AREA=50.0.
            var rect = new DxfSpline(
                1,
                false,
                true,
                false,
                new[]
                {
                    new GeoPoint3(0, 0, 0),
                    new GeoPoint3(10, 0, 0),
                    new GeoPoint3(10, 5, 0),
                    new GeoPoint3(0, 5, 0),
                    new GeoPoint3(0, 0, 0),
                },
                new[] { 0.0, 0.0, 1.0, 2.0, 3.0, 4.0, 4.0 },
                null,
                1E-10,
                1E-10
            );
            AssertArea(50.0, rect.Area, AreaTolerance);

            // AutoCAD 2021: degree-5 open Bezier -> AREA=290.1587301588306 (exact 18280/63 = 290.15873015873015).
            var deg5 = new DxfSpline(
                5,
                false,
                false,
                false,
                new[]
                {
                    new GeoPoint3(0, 0, 0),
                    new GeoPoint3(4, 12, 0),
                    new GeoPoint3(12, 18, 0),
                    new GeoPoint3(22, 14, 0),
                    new GeoPoint3(28, 8, 0),
                    new GeoPoint3(30, 0, 0),
                },
                new[] { 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0 },
                null,
                1E-10,
                1E-10
            );
            AssertArea(18280.0 / 63.0, deg5.Area, AreaTolerance);

            // Elevating the same curve past degree 20 exercises adaptive Gauss-Legendre while keeping the exact same area.
            deg5.ElevateDegree(22);
            AssertArea(18280.0 / 63.0, deg5.Area, AreaTolerance);
        }

        [Fact]
        public void DxfPolylineAndPolyline2dFarFromOrigin_PreserveAreaPrecision()
        {
            const double far = 7_000_000.0;
            var tight = new Tolerance(1E-8, 1E-5, 1E-5, 1E-6);

            // A 0.1 x 0.02 right triangle 7 km out: exact area 0.001.
            var lwTri = new DxfPolyline { Closed = true };
            lwTri.AddVertexAt(0, new GeoPoint2(far, far), 0.0, 0.0, 0.0);
            lwTri.AddVertexAt(1, new GeoPoint2(far + 0.1, far), 0.0, 0.0, 0.0);
            lwTri.AddVertexAt(2, new GeoPoint2(far, far + 0.02), 0.0, 0.0, 0.0);
            AssertArea(0.001, lwTri.Area, tight);

            // An 18 x 0.05 thin strip 7 km out: exact area 0.9 (without origin shift came out 0.8984375).
            var lwStrip = new DxfPolyline { Closed = true };
            lwStrip.AddVertexAt(0, new GeoPoint2(far + 0.37, far + 0.71), 0.0, 0.0, 0.0);
            lwStrip.AddVertexAt(1, new GeoPoint2(far + 18.37, far + 0.71), 0.0, 0.0, 0.0);
            lwStrip.AddVertexAt(2, new GeoPoint2(far + 18.37, far + 0.76), 0.0, 0.0, 0.0);
            lwStrip.AddVertexAt(3, new GeoPoint2(far + 0.37, far + 0.76), 0.0, 0.0, 0.0);
            AssertArea(0.9, lwStrip.Area, new Tolerance(1E-6, 1E-5, 1E-5, 1E-6));

            // Heavy 2D polyline with semicircular bulge far from origin: 10x10 square + semicircle of R=5.
            var poly2d = new DxfPolyline2d(
                DxfPoly2dType.SimplePoly,
                new[]
                {
                    new GeoPoint3(far, far, 0),
                    new GeoPoint3(far + 10.0, far, 0),
                    new GeoPoint3(far + 10.0, far + 10.0, 0),
                    new GeoPoint3(far, far + 10.0, 0),
                },
                0.0,
                true,
                0.0,
                0.0,
                new[] { 0.0, 1.0, 0.0, 0.0 }
            );
            AssertArea(100.0 + 12.5 * Math.PI, poly2d.Area, new Tolerance(1E-6, 1E-5, 1E-5, 1E-6));
        }
    }
}
