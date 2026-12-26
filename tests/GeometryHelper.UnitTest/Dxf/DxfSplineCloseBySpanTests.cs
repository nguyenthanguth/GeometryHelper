using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A spline of control points closed by one span, as AutoCAD 2021's <c>Closed</c> and SPLINEDIT Close close one. Every
    /// number is the one AutoCAD wrote in its console.
    /// </summary>
    public class DxfSplineCloseBySpanTests
    {
        // Each row: the four control points (x, y), then the two handles AutoCAD added.
        [Theory]
        // Both tangents meet ahead: 0.64 of the way to the nearer meeting.
        [InlineData(new double[] { 0, 0, 30, 90, 130, 60, 60, 0 }, new double[] { 24.16, -30.72, -15.36, -46.08 })]
        // Both meet behind: the handles are 12 times the legs.
        [InlineData(new double[] { 0, 0, 30, 90, 30, 90, 60, 0 }, new double[] { 420, -1080, -360, -1080 })]
        // Only the start's meets ahead, 8 legs away: no further than 3.
        [InlineData(new double[] { 0, 0, 30, 90, -540, -1440, 60, 0 }, new double[] { 1212, 2764.8, -57.6, -172.8 })]
        public void TheSpanThatClosesACubic_HasTheHandlesAutoCadGivesIt(double[] points, double[] handles)
        {
            DxfSpline spline = Cubic(points);

            spline.CloseBySpan();

            double chord = 60.0;
            Assert.True(spline.Closed);
            Assert.False(spline.IsPeriodic);
            Assert.Equal(new[] { 0.0, 0, 0, 0, 1, 1, 1, 1 + chord, 1 + chord, 1 + chord, 1 + chord }, spline.Knots);
            IReadOnlyList<GeoPoint3> closed = spline.ControlPoints;
            Assert.Equal(7, closed.Count);
            Near(handles[0], handles[1], closed[4]);
            Near(handles[2], handles[3], closed[5]);
            Near(0, 0, closed[6]);
        }

        [Fact]
        public void ASplineOfDegreeTwo_IsRaisedToThreeAndClosed()
        {
            var spline = new DxfSpline();
            spline.SetNurbsData(
                2,
                false,
                false,
                false,
                new[] { new GeoPoint3(0, 0, 0), new GeoPoint3(30, 90, 0), new GeoPoint3(60, 0, 0) },
                new[] { 0.0, 0, 0, 1, 1, 1 },
                null
            );
            new DxfDatabase("AC1032").ModelSpace.AppendEntity(spline);

            spline.CloseBySpan();

            Assert.Equal(3, spline.Degree);
            Near(20, 60, spline.ControlPoints[1]);
            Near(40, 60, spline.ControlPoints[2]);
            Near(300, -720, spline.ControlPoints[4]);
            Near(-240, -720, spline.ControlPoints[5]);
        }

        [Fact]
        public void TheAddedPointsOfAWeightedSpline_TakeTheWeightOfItsEnd()
        {
            DxfSpline spline = Cubic(new double[] { 0, 0, 30, 90, 130, 60, 60, 0 }, new[] { 1.0, 1, 3, 4 });

            spline.CloseBySpan();

            Assert.Equal(new[] { 1.0, 1, 3, 4, 4, 4, 4 }, spline.Weights);
            Near(33.12, -23.04, spline.ControlPoints[4]);
            Near(-15.36, -46.08, spline.ControlPoints[5]);
        }

        [Fact]
        public void TheCurveItHad_ComesBackWhenItIsSplitAtItsOldEnd()
        {
            DxfSpline spline = Cubic(new double[] { 0, 0, 30, 90, 130, 60, 60, 0 });
            IReadOnlyList<GeoPoint3> open = spline.ControlPoints.ToArray();

            spline.CloseBySpan();

            var first = (DxfSpline)spline.GetSplitCurves(new[] { 0.0, 1.0 })[0];
            Assert.Equal(open.Count, first.ControlPoints.Count);
            Assert.All(open.Zip(first.ControlPoints, (a, b) => a.DistanceTo(b)), d => Assert.Equal(0.0, d, 6));
        }

        [Fact]
        public void ASplineWhoseEndsAlreadyMeet_IsOnlyFlaggedClosed()
        {
            DxfSpline spline = Cubic(new double[] { 0, 0, 30, 90, 130, 60, 0, 0 });

            spline.CloseBySpan();

            Assert.True(spline.Closed);
            Assert.Equal(4, spline.ControlPoints.Count);
        }

        private static DxfSpline Cubic(double[] xy, double[] weights = null)
        {
            var spline = new DxfSpline();
            spline.SetNurbsData(
                3,
                weights != null,
                false,
                false,
                Enumerable.Range(0, 4).Select(i => new GeoPoint3(xy[2 * i], xy[2 * i + 1], 0)),
                new[] { 0.0, 0, 0, 0, 1, 1, 1, 1 },
                weights
            );
            new DxfDatabase("AC1032").ModelSpace.AppendEntity(spline);
            return spline;
        }

        private static void Near(double x, double y, GeoPoint3 point)
        {
            Assert.Equal(x, point.X, 6);
            Assert.Equal(y, point.Y, 6);
        }
    }
}
