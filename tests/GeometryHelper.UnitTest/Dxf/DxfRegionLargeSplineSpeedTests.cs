using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Regions edged by splines a kilometre across: cut fine only where their edges come near one another, they are made and
    /// combined in the time of the same shapes 40 across, and are those shapes. Cut fine everywhere they had 200 000 chords,
    /// and the five steps took ten seconds and more; the limit here is many times what they take.
    /// </summary>
    public class DxfRegionLargeSplineSpeedTests
    {
        private static readonly Tolerance Tolerance = new Tolerance(1E-3, 1E-5);

        // A closed cubic spline round (x, y), about 30 across, scaled.
        private static DxfSpline Blob(double scale, double x, double y)
        {
            (double X, double Y)[] at =
            {
                (15, 0),
                (11, 12),
                (-2, 14),
                (-16, 9),
                (-13, -3),
                (-9, -15),
                (4, -11),
                (15, 0),
            };
            return new DxfSpline(
                3,
                false,
                true,
                false,
                at.Select(p => new GeoPoint3(scale * (x + p.X), scale * (y + p.Y), 0.0)),
                new[] { 0.0, 0.0, 0.0, 0.0, 1.0, 2.0, 3.0, 4.0, 5.0, 5.0, 5.0, 5.0 },
                null,
                1E-10,
                1E-9
            );
        }

        private static (double[] Areas, TimeSpan Took) Combined(double scale)
        {
            var watch = Stopwatch.StartNew();
            DxfRegionShape a = DxfRegionShape.Create(new DxfCurve[] { Blob(scale, 0, 0) }, null, Tolerance);
            var circle = new DxfCircle(new GeoPoint3(scale * 12, scale * 5, 0), GeoVector3.ZAxis, scale * 9);
            DxfRegionShape b = DxfRegionShape.Create(new DxfCurve[] { Blob(scale, 9, 4) }, null, Tolerance);
            DxfRegionShape c = DxfRegionShape.Create(new DxfCurve[] { circle }, null, Tolerance);
            var made = new List<DxfRegionShape>
            {
                DxfRegionShape.Unite(new[] { a, b }, Tolerance),
                DxfRegionShape.Intersect(new[] { a, b }, Tolerance),
                DxfRegionShape.Subtract(new[] { a }, new[] { b }, Tolerance),
                DxfRegionShape.Subtract(new[] { a }, new[] { c }, Tolerance),
                DxfRegionShape.Intersect(new[] { b, c }, Tolerance),
            };
            watch.Stop();
            return (made.Select(s => s.Area / (scale * scale)).ToArray(), watch.Elapsed);
        }

        [Fact]
        public void BooleansOfSplinesAKilometreAcross_TakeSecondsAtMost_AndGiveTheShapesOfTheSmallOnes()
        {
            double[] small = Combined(1.0).Areas;

            (double[] large, TimeSpan took) = Combined(30000.0);

            Assert.True(took.TotalSeconds < 5.0, "The booleans took " + took);

            for (int i = 0; i < small.Length; i++)
            {
                Assert.InRange(large[i], small[i] * (1.0 - 1E-6), small[i] * (1.0 + 1E-6));
            }
        }

        // Each side of an answer lies on the edge of one of the shapes, between the chords as well as on them.
        [Fact]
        public void TheEdgesOfAnAnswerOfLargeSplines_LieOnTheSplines()
        {
            DxfSpline one = Blob(30000.0, 0, 0);
            DxfSpline other = Blob(30000.0, 9, 4);
            DxfRegionShape common = DxfRegionShape.Intersect(
                new[]
                {
                    DxfRegionShape.Create(new DxfCurve[] { one }, null, Tolerance),
                    DxfRegionShape.Create(new DxfCurve[] { other }, null, Tolerance),
                },
                Tolerance
            );

            foreach (DxfCurve edge in common.Loops.SelectMany(l => l.Curves))
            {
                for (int i = 0; i <= 8; i++)
                {
                    GeoPoint3 p = edge.GetPointAtParameter(
                        edge.StartParam + (edge.EndParam - edge.StartParam) * i / 8.0
                    );
                    double off = Math.Min(
                        one.GetClosestPointTo(p, false).DistanceTo(p),
                        other.GetClosestPointTo(p, false).DistanceTo(p)
                    );
                    Assert.True(off <= 1E-3, "An edge lies " + off + " off the splines.");
                }
            }
        }

        // A box 900 000 by 300 000 whose top dips to its bottom as a parabola: 0.0005 above it, it touches the bottom and is
        // refused; 0.01 above it, it does not.
        [Theory]
        [InlineData(0.0005, false)]
        [InlineData(0.01, true)]
        public void ALargeSplineThatAllButTouchesALine_IsRefusedWithinTheToleranceOnly(double gap, bool made)
        {
            const double S = 30000.0;
            GeoPoint3 P(double x, double y) => new GeoPoint3(x, y, 0);

            // The lowest point of a parabola from a height of 10 S with its control point at 2 gap - 10 S is at the gap.
            var dip = new DxfSpline(
                2,
                false,
                false,
                false,
                new[] { P(20 * S, 10 * S), P(15 * S, 2 * gap - 10 * S), P(10 * S, 10 * S) },
                new[] { 0.0, 0.0, 0.0, 1.0, 1.0, 1.0 },
                null,
                1E-10,
                1E-9
            );
            var loop = new DxfCurve[]
            {
                new DxfLine(P(0, 0), P(30 * S, 0)),
                new DxfLine(P(30 * S, 0), P(30 * S, 10 * S)),
                new DxfLine(P(30 * S, 10 * S), P(20 * S, 10 * S)),
                dip,
                new DxfLine(P(10 * S, 10 * S), P(0, 10 * S)),
                new DxfLine(P(0, 10 * S), P(0, 0)),
            };

            if (made)
            {
                Assert.NotNull(DxfRegionShape.Create(loop, null, Tolerance));
            }
            else
            {
                Assert.Throws<ArgumentException>(() => DxfRegionShape.Create(loop, null, Tolerance));
            }
        }
    }
}
