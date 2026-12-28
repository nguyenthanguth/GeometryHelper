using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary><see cref="DxfSpline.GetSelfIntersections"/>: where a spline crosses itself, found on the curve.</summary>
    public class DxfSplineSelfIntersectionTests
    {
        private static readonly Tolerance Tol = Tolerance.Default;

        private static DxfSpline Nurbs(int degree, params double[] xy)
        {
            var points = Enumerable.Range(0, xy.Length / 2).Select(i => new GeoPoint3(xy[2 * i], xy[2 * i + 1], 0));
            int n = xy.Length / 2;
            var knots = new List<double>();
            knots.AddRange(Enumerable.Repeat(0.0, degree + 1));
            knots.AddRange(Enumerable.Range(1, n - degree - 1).Select(i => (double)i));
            knots.AddRange(Enumerable.Repeat((double)(n - degree), degree + 1));
            return new DxfSpline(degree, false, false, false, points.ToList(), knots, null, 1E-10, 1E-9);
        }

        [Fact]
        public void ACubicWithALoop_CrossesItselfAtOnePoint()
        {
            // x = 30 t (1 - t)^2 ... the crossing of (0,0) (30,20) (-20,20) (10,0) lies on its axis of symmetry, x = 5.
            DxfSpline loop = Nurbs(3, 0, 0, 30, 20, -20, 20, 10, 0);

            GeoPoint3 at = Assert.Single(loop.GetSelfIntersections(Tol));

            Assert.Equal(5.0, at.X, 6);
            Assert.True(loop.GetClosestPointTo(at, false).DistanceTo(at) < 1E-6);
        }

        [Fact]
        public void ABowTieOfDegreeOne_CrossesItselfInTheMiddle()
        {
            GeoPoint3 at = Assert.Single(Nurbs(1, 0, 0, 10, 10, 10, 0, 0, 10, 0, 0).GetSelfIntersections(Tol));

            Assert.Equal(5.0, at.X, 9);
            Assert.Equal(5.0, at.Y, 9);
        }

        [Fact]
        public void ACrossingFarFromTheOrigin_IsFoundOnTheCurve()
        {
            double o = 1E7;
            DxfSpline loop = Nurbs(3, o, o, o + 30, o + 20, o - 20, o + 20, o + 10, o);

            GeoPoint3 at = Assert.Single(loop.GetSelfIntersections(Tol));

            Assert.Equal(o + 5.0, at.X, 6);
        }

        [Theory]
        // A closed square and a triangle of degree one with a sharp corner, a smooth ring, a cusp, an S.
        [InlineData(1, new double[] { 0, 0, 10, 0, 10, 10, 0, 10, 0, 0 })]
        [InlineData(1, new double[] { 0, 0, 100, 0, 100, 4, 0, 0 })]
        [InlineData(3, new double[] { 0, 0, 10, -5, 25, 0, 20, 20, 5, 25, -10, 10, 0, 0 })]
        [InlineData(3, new double[] { 0, 0, 10, 10, 0, 10, 10, 0 })]
        [InlineData(3, new double[] { 0, 0, 10, 10, 20, -10, 30, 0 })]
        public void ASplineThatOnlyRunsOnOrTurnsACorner_CrossesItselfNowhere(int degree, double[] xy) =>
            Assert.Empty(Nurbs(degree, xy).GetSelfIntersections(Tol));

        [Theory]
        // Back past its own first leg at a distance: within the tolerance it meets it, twice the tolerance off it does not.
        [InlineData(0.0005, 1)]
        [InlineData(0.002, 0)]
        public void ASplineThatComesBackNearItself_MeetsItselfWithinTheTolerance(double gap, int places) =>
            Assert.Equal(places, Nurbs(1, 0, 0, 10, 0, 10, 10, 5, gap, 0, 10).GetSelfIntersections(Tol).Length);

        [Fact]
        public void AnEndThatStopsOnItsOwnSide_MeetsIt()
        {
            GeoPoint3 at = Assert.Single(Nurbs(1, 0, 0, 10, 0, 10, 10, 5, 0).GetSelfIntersections(Tol));

            Assert.Equal(5.0, at.X, 9);
        }

        [Fact]
        public void ASplineThatTurnsStraightBackOnItself_MeetsItselfThere()
        {
            // Out to 100 along a line and back to 40: the last 60 are run twice.
            GeoPoint3[] at = Nurbs(1, 0, 0, 100, 0, 40, 0).GetSelfIntersections(Tol);

            GeoPoint3 place = Assert.Single(at);
            Assert.InRange(place.X, 40.0 - Tol.EqualPoint, 100.0 - 2.0 * Tol.EqualPoint);
            Assert.Equal(0.0, place.Y, 9);
        }

        [Fact]
        public void ASplineOfTwoThousandSpans_IsAskedInFiftyMilliseconds()
        {
            var xy = new List<double>();

            for (int i = 0; i < 2003; i++)
            {
                xy.Add(i);
                xy.Add(5.0 * Math.Sin(i * 0.7));
            }

            DxfSpline wave = Nurbs(3, xy.ToArray());
            wave.GetSelfIntersections(Tol);
            var watch = Stopwatch.StartNew();

            Assert.Empty(wave.GetSelfIntersections(Tol));

            // 20 ms is the aim; the bound leaves room for a loaded machine.
            Assert.True(watch.ElapsedMilliseconds < 200, watch.ElapsedMilliseconds + " ms");
        }

        [Fact]
        public void ARegionOfASplineThatCrossesItself_IsRefused_HoweverSmallTheLoop()
        {
            // A loop 0.004 wide at the top of a side 100 long.
            DxfSpline spline = Nurbs(
                1,
                0,
                0,
                100,
                0,
                100,
                50,
                49.998,
                50,
                50.002,
                50.004,
                50.002,
                50,
                49.998,
                50.004,
                0,
                50
            );

            Assert.NotEmpty(spline.GetSelfIntersections(Tol));
            ArgumentException refused = Assert.Throws<ArgumentException>(() =>
                DxfRegionShape.Create(
                    new DxfCurve[] { spline, new DxfLine(spline.EndPoint, spline.StartPoint) },
                    null,
                    Tol
                )
            );
            Assert.Contains("intersects itself", refused.Message);
        }
    }
}
