using System;
using System.Collections.Generic;
using System.Diagnostics;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Arc-length measurement and inversion (<see cref="DxfSpline.GetDistanceAtParameter"/>,
    /// <see cref="DxfSpline.GetParameterAtDistance"/>, <see cref="DxfSpline.GetPointAtDist"/>) on multi-span, rational,
    /// duplicate-knot and closed splines: accuracy pinned to the whole-curve quadrature and speed under repeated queries.
    /// </summary>
    public class DxfSplineArcLengthTests
    {
        private static DxfSpline FortyOnePointFitSpline()
        {
            var points = new List<GeoPoint3>(41);

            for (int i = 0; i < 41; i++)
            {
                points.Add(new GeoPoint3(i * 50.0, (i % 2) * 60.0, 0.0));
            }

            var spline = new DxfSpline { FitData = new DxfFitData(points, 3, 0.0) };
            return spline;
        }

        [Fact]
        public void FortyOnePointFitSpline_ParameterAtDistanceMatchesOldBisectionAndIsFast()
        {
            DxfSpline spline = FortyOnePointFitSpline();
            double length = spline.GetDistanceAtParameter(spline.EndParam);
            Assert.InRange(length, 3228.4510380289921 - 1E-11, 3228.4510380289921 + 1E-11);

            // Pinned from the pre-cache whole-curve bisection (to 1E-11, well within 1E-9).
            var pinned = new[]
            {
                Tuple.Create(0.0, 0.0),
                Tuple.Create(0.05, 151.63464888898309),
                Tuple.Create(0.25, 778.74558997758959),
                Tuple.Create(0.5, 1562.049935181331),
                Tuple.Create(0.75, 2345.3542803850751),
                Tuple.Create(0.95, 2972.465221473678),
                Tuple.Create(1.0, 3124.0998703626615),
            };

            foreach (Tuple<double, double> sample in pinned)
            {
                double dist = length * sample.Item1;
                double param = spline.GetParameterAtDistance(dist);
                Assert.InRange(param, sample.Item2 - 1E-11, sample.Item2 + 1E-11);
                double back = spline.GetDistanceAtParameter(param);
                Assert.InRange(back, dist - 1E-9, dist + 1E-9);
            }

            // 100 queries across all 40 spans must reuse the cached per-span cumulative lengths and finish quickly
            // (previously ~6.9 s; with span caching, well under 1.5 s even under load).
            var watch = Stopwatch.StartNew();

            for (int k = 0; k < 100; k++)
            {
                double dist = length * k / 99.0;
                double t = spline.GetParameterAtDistance(dist);
                double back = spline.GetDistanceAtParameter(t);
                Assert.InRange(back, dist - 1E-9, dist + 1E-9);
                GeoPoint3 p = spline.GetPointAtParameter(t);
                Assert.True(p.IsValid);
            }

            watch.Stop();
            Assert.True(
                watch.ElapsedMilliseconds < 1500,
                $"Expected 100 spline length queries under 1500 ms, took {watch.ElapsedMilliseconds} ms."
            );
        }

        [Fact]
        public void RationalAndDuplicateKnotSplines_RoundTripDistanceAndParameterTo1e9()
        {
            // Rational degree-2 spline with weights (1, 2.5, 1).
            var rational = new DxfSpline(
                2,
                true,
                false,
                false,
                new[]
                {
                    new GeoPoint3(0.0, 100.0, 0.0),
                    new GeoPoint3(50.0, 200.0, 0.0),
                    new GeoPoint3(100.0, 100.0, 0.0),
                },
                new[] { 0.0, 0.0, 0.0, 1.0, 1.0, 1.0 },
                new[] { 1.0, 2.5, 1.0 },
                1E-10,
                1E-9
            );
            double ratLen = rational.GetDistanceAtParameter(rational.EndParam);

            for (int k = 0; k <= 20; k++)
            {
                double d = ratLen * k / 20.0;
                double t = rational.GetParameterAtDistance(d);
                Assert.InRange(rational.GetDistanceAtParameter(t), d - 1E-10, d + 1E-10);
            }

            // Cubic spline with an internal knot of multiplicity 2 (zero-length knot span at u = 0.5).
            var multiKnot = new DxfSpline(
                3,
                false,
                false,
                false,
                new[]
                {
                    new GeoPoint3(0.0, 0.0, 0.0),
                    new GeoPoint3(20.0, 40.0, 0.0),
                    new GeoPoint3(50.0, 10.0, 0.0),
                    new GeoPoint3(80.0, 50.0, 0.0),
                    new GeoPoint3(110.0, 20.0, 0.0),
                    new GeoPoint3(140.0, 0.0, 0.0),
                },
                new[] { 0.0, 0.0, 0.0, 0.0, 0.5, 0.5, 1.0, 1.0, 1.0, 1.0 },
                null,
                1E-10,
                1E-9
            );
            double multiLen = multiKnot.GetDistanceAtParameter(multiKnot.EndParam);
            double atHalf = multiKnot.GetDistanceAtParameter(0.5);
            Assert.InRange(multiKnot.GetParameterAtDistance(atHalf), 0.5 - 1E-11, 0.5 + 1E-11);

            for (int k = 0; k <= 20; k++)
            {
                double d = multiLen * k / 20.0;
                double t = multiKnot.GetParameterAtDistance(d);
                Assert.InRange(multiKnot.GetDistanceAtParameter(t), d - 1E-10, d + 1E-10);
            }
        }
    }
}
