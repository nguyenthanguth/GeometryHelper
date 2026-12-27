using System;
using System.Collections.Generic;
using System.Diagnostics;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The length along a spline, integrated about the spline's own middle and kept while the spline stands unchanged: a spline
    /// 1.5E6 from the origin is measured as quickly and to as many places as one at it, and an edit elsewhere in the drawing
    /// keeps what has been worked out.
    /// </summary>
    public class DxfSplineFarLengthTests
    {
        private static DxfSpline Cubic(DxfDatabase db, double at, int count, bool rational = false)
        {
            var points = new List<GeoPoint3>();
            var weights = new List<double>();
            var knots = new List<double> { 0, 0, 0, 0 };

            for (int i = 0; i < count; i++)
            {
                points.Add(new GeoPoint3(at + 37.0 * i, at + (i % 2 == 0 ? 0.0 : 61.3) + 0.7 * (i % 5), 0));
                weights.Add(1.0 + 0.25 * (i % 3));
            }

            for (int i = 1; i < count - 3; i++)
            {
                knots.Add(i);
            }

            for (int i = 0; i < 4; i++)
            {
                knots.Add(count - 3);
            }

            var spline = new DxfSpline(
                3,
                rational,
                false,
                false,
                points,
                knots,
                rational ? weights : null,
                1E-10,
                1E-10
            );
            db.ModelSpace.AppendEntity(spline);
            return spline;
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ASplineFarFromTheOrigin_IsMeasuredAsOneAtIt_AndNoSlower(bool rational)
        {
            var db = new DxfDatabase("AC1032");
            var near = new List<DxfSpline>();
            var far = new List<DxfSpline>();

            for (int i = 0; i < 10; i++)
            {
                near.Add(Cubic(db, 0, 8 + i, rational));
                far.Add(Cubic(db, 1.5E6, 8 + i, rational));
            }

            var watch = Stopwatch.StartNew();
            var lengths = new double[10];
            var halves = new double[10];

            for (int i = 0; i < 10; i++)
            {
                lengths[i] = far[i].GetDistanceAtParameter(far[i].EndParam);
                halves[i] = far[i].GetParameterAtDistance(0.5 * lengths[i]);
            }

            // A tenth of a second at most as measured; more than a minute integrated from the origin.
            Assert.True(watch.Elapsed.TotalSeconds < 3.0, watch.Elapsed.ToString());

            for (int i = 0; i < 10; i++)
            {
                double length = near[i].GetDistanceAtParameter(near[i].EndParam);
                Assert.Equal(length, lengths[i], 1E-7);
                Assert.Equal(near[i].GetParameterAtDistance(0.5 * length), halves[i], 1E-9);
                Assert.Equal(0.5 * length, far[i].GetDistanceAtParameter(halves[i]), 1E-7);
            }
        }

        [Fact]
        public void TheLengthOfASplineWithACusp_IsThatOfItsTwoHalves()
        {
            // A cubic that goes out and comes back the way it went: its speed is nought at the middle, where it turns. Each
            // half is (0, 0) to (75, 0), 150 in all.
            var spline = new DxfSpline(
                3,
                false,
                false,
                false,
                new[]
                {
                    new GeoPoint3(0, 0, 0),
                    new GeoPoint3(100, 0, 0),
                    new GeoPoint3(100, 0, 0),
                    new GeoPoint3(0, 0, 0),
                },
                new double[] { 0, 0, 0, 0, 1, 1, 1, 1 },
                null,
                1E-10,
                1E-10
            );

            Assert.Equal(150.0, spline.GetDistanceAtParameter(1.0), 1E-9);
            Assert.Equal(75.0, spline.GetDistanceAtParameter(0.5), 1E-9);
        }

        [Fact]
        public void AnEditElsewhere_KeepsTheLengthsWorkedOut()
        {
            var db = new DxfDatabase("AC1032");
            DxfSpline spline = Cubic(db, 1000.0, 4000, true);
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 0, 0));
            db.ModelSpace.AppendEntity(line);

            var watch = Stopwatch.StartNew();
            double length = spline.GetDistanceAtParameter(spline.EndParam);
            TimeSpan first = watch.Elapsed;

            watch.Restart();

            for (int i = 0; i < 40; i++)
            {
                line.EndPoint = new GeoPoint3(2 + i, 0, 0);
                Assert.Equal(length, spline.GetDistanceAtParameter(spline.EndParam));
            }

            // Forty readings of the record, not forty integrations of its 3 997 spans.
            Assert.True(
                watch.Elapsed.TotalMilliseconds < 20 * first.TotalMilliseconds,
                first + " then " + watch.Elapsed
            );

            // Its own points moved, it is measured anew.
            spline.SetControlPointAt(0, new GeoPoint3(0, 0, 0));
            Assert.True(spline.GetDistanceAtParameter(spline.EndParam) > length + 100);
        }
    }
}
