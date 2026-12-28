using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The offset of a spline that crosses itself or bends tighter than the distance, trimmed as AutoCAD 2021's
    /// GetOffsetCurves trims it: what comes nearer the spline than the distance goes, and each part left is a spline of its
    /// own. Every number is AutoCAD's, of splines made in its own console by a .NET probe.
    /// </summary>
    public class DxfSplineOffsetTrimTests
    {
        [Fact]
        public void ATightBend_LosesItsLoop_AndGivesTwoSplinesThatMeet()
        {
            // The parabola y = 2x - x^2/10, of radius 5 at its top, offset inwards by 7.
            IReadOnlyList<DxfCurve> offsets = Parabola().GetOffsetCurves(7.0);

            Same(offsets, (6.8688, 6.2610, -3.1305, 10, 2.6), (6.8689, 10, 2.6, 13.7390, -3.1305));
            Assert.All(offsets.Cast<DxfSpline>(), s => Assert.False(s.Closed));
        }

        [Fact]
        public void ABendOfferingNothing_GivesNoCurve() => Assert.Empty(Parabola().GetOffsetCurves(20.0));

        [Fact]
        public void TheOuterSide_IsOneCurveStill() => Assert.Single(Parabola().GetOffsetCurves(-7.0));

        [Fact]
        public void ASplineThatCrossesItself_GivesThePartsAutoCadGives_InItsOrder()
        {
            DxfSpline loop = Bezier(
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(30, 20, 0),
                new GeoPoint3(-10, 20, 0),
                new GeoPoint3(20, 0, 0)
            );

            // The start, then the end, then the loop between them, whichever side.
            Same(
                loop.GetOffsetCurves(1.0),
                (12.2988, 0.5547, -0.8321, 10, 6.9914),
                (12.2988, 10, 6.9914, 19.4453, -0.8321),
                (18.7951, 11.2570, 8.6000, 8.7430, 8.6000)
            );
            Same(
                loop.GetOffsetCurves(-1.0),
                (12.1537, -0.5547, 0.8321, 8.7430, 8.6000),
                (12.1537, 11.2570, 8.6000, 20.5547, 0.8321),
                (8.6645, 10, 10.3370, 10, 10.3370)
            );
        }

        [Fact]
        public void AClosedSmoothSpline_IsCutAtItsSeamToo_AndStartsWithItsLastPart()
        {
            DxfSpline closed = Periodic(
                2,
                new GeoPoint3(12.51, 0.0, 0),
                new GeoPoint3(5.37, 16.53, 0),
                new GeoPoint3(-10.99, 7.99, 0),
                new GeoPoint3(-13.12, -9.53, 0),
                new GeoPoint3(6.25, -19.23, 0)
            );

            IReadOnlyList<DxfCurve> offsets = closed.GetOffsetCurves(-8.0);

            Same(
                offsets,
                (13.2410, 1.5245, -7.8146, 1.5958, 5.0927),
                (0.3742, 1.5958, 5.0927, 1.4403, 5.4328),
                (18.5570, 1.4403, 5.4328, 1.5245, -7.8146)
            );
        }

        [Fact]
        public void AnEllipseOffsetInsidePastItsBend_GivesTheTwoCurvesAutoCadGives()
        {
            var ellipse = new DxfEllipse(
                new GeoPoint3(0, 0, 0),
                new GeoVector3(0, 0, 1),
                new GeoVector3(20, 0, 0),
                0.25,
                0.0,
                2.0 * System.Math.PI
            );

            IReadOnlyList<DxfCurve> offsets = ellipse.GetOffsetCurves(-3.0);

            Assert.Equal(2, offsets.Count);
            Assert.All(offsets.Cast<DxfSpline>(), s => Assert.Equal(31.3711, Length(s), 2));
            Assert.Empty(ellipse.GetOffsetCurves(-6.0));
        }

        [Fact]
        public void AClosedSplineWithACornerAtItsSeam_GivesTheRingsAlone_AsAutoCadGivesNoPartLeftOpen()
        {
            // Closed by its ends alone, so that its offset has a part about its corner that comes round to nowhere.
            var closed = new DxfSpline(
                3,
                false,
                true,
                false,
                new[]
                {
                    new GeoPoint3(30.29, 6.08, 0),
                    new GeoPoint3(19.56, 1.57, 0),
                    new GeoPoint3(26.73, 30.58, 0),
                    new GeoPoint3(22.92, 35.02, 0),
                    new GeoPoint3(12.55, 27.81, 0),
                    new GeoPoint3(30.29, 6.08, 0),
                },
                new[] { 0.0, 0, 0, 0, 1, 2, 3, 3, 3, 3 },
                null,
                0,
                0
            );

            Same(
                closed.GetOffsetCurves(0.5),
                (10.0665, 23.4106, 14.3285, 29.4713, 6.2942),
                (13.1991, 29.4713, 6.2942, 23.4106, 14.3285)
            );
            Same(closed.GetOffsetCurves(-0.5), (34.7966, 22.7252, 17.1702, 22.7252, 17.1702));
            Assert.Empty(closed.GetOffsetCurves(5.0));
        }

        [Fact]
        public void APartShorterThanThePointsTried_IsFoundBetweenTwoCrossings()
        {
            DxfSpline spline = Cubic(
                new GeoPoint3(20.24, 12.76, 0),
                new GeoPoint3(1.47, 7.28, 0),
                new GeoPoint3(6.45, 37.46, 0),
                new GeoPoint3(27.19, 35.82, 0),
                new GeoPoint3(6.75, 31.39, 0),
                new GeoPoint3(4.6, 21.23, 0),
                new GeoPoint3(25.45, 14.39, 0),
                new GeoPoint3(34.92, 22.21, 0)
            );

            Same(
                spline.GetOffsetCurves(5.0),
                (14.2662, 25.2387, 12.6470, 38.1037, 18.3546),
                (6.6515, 4.7368, 32.7703, 1.7949, 26.9538),
                (0.2803, 12.2625, 25.9150, 12.3981, 26.1603)
            );
        }

        [Fact]
        public void APartNearerBetweenTwoPointsThatKeepTheDistance_IsTrimmedToo()
        {
            // Degree 4: between two points tried, 1.5 apart and both keeping 3, a stretch 1.48 long came 0.17 nearer and was
            // given as part of one curve 48.08 long, where AutoCAD gives two of 34.68 and 11.92.
            var spline = new DxfSpline(
                4,
                false,
                false,
                false,
                new[]
                {
                    new GeoPoint3(25.41, 15.79, 0),
                    new GeoPoint3(15.13, 16.6, 0),
                    new GeoPoint3(15.14, 39.59, 0),
                    new GeoPoint3(23.58, 39.29, 0),
                    new GeoPoint3(30.31, 5.46, 0),
                    new GeoPoint3(26.9, 39.92, 0),
                    new GeoPoint3(38.02, 36.38, 0),
                    new GeoPoint3(19.47, 32.21, 0),
                },
                new[] { 0.0, 0, 0, 0, 0, 1, 2, 3, 4, 4, 4, 4, 4 },
                null,
                0,
                0
            );

            Same(
                spline.GetOffsetCurves(3.0),
                (13.7378, 25.6457, 18.7807, 19.3476, 29.2125),
                (34.6814, 27.2667, 18.1464, 23.6368, 36.3096),
                (11.9164, 20.9240, 29.4641, 25.9277, 18.7450)
            );
        }

        [Fact]
        public void ARationalSplineWithSuchAPart_GivesTheThreeCurvesAutoCadGives()
        {
            var spline = new DxfSpline(
                4,
                true,
                false,
                false,
                new[]
                {
                    new GeoPoint3(37.89, 24.16, 0),
                    new GeoPoint3(34.55, 37.13, 0),
                    new GeoPoint3(11.4, 36.48, 0),
                    new GeoPoint3(34.61, 3.43, 0),
                    new GeoPoint3(5.33, 20.35, 0),
                    new GeoPoint3(27.38, 32.26, 0),
                },
                new[] { 0.0, 0, 0, 0, 0, 1, 2, 2, 2, 2, 2 },
                new[] { 1, 0.5, 1, 1, 0.5, 1 },
                0,
                0
            );

            Same(
                spline.GetOffsetCurves(3.0),
                (17.1100, 40.7952, 24.9081, 28.1396, 35.1623),
                (4.4507, 24.7992, 25.9938, 27.9423, 29.1040),
                (12.8067, 27.1779, 35.2532, 18.7887, 27.5939)
            );
        }

        [Fact]
        public void ASplineWithACornerInside_IsTrimmedAsAutoCadTrimsIt_FourCurvesAndTwo()
        {
            // Degree 2 on (0, 0), (10, 20), (20, 0), (30, 0), (40, 0), a corner at (20, 0). AutoCAD 2021: at 7 two splines that
            // meet at (10, 2.6), an arc about the corner and a spline; at -7 two curves.
            var spline = new DxfSpline(
                2,
                false,
                false,
                false,
                new[]
                {
                    new GeoPoint3(0, 0, 0),
                    new GeoPoint3(10, 20, 0),
                    new GeoPoint3(20, 0, 0),
                    new GeoPoint3(30, 0, 0),
                    new GeoPoint3(40, 0, 0),
                },
                new[] { 0.0, 0, 0, 1, 1, 2, 2, 2 },
                null,
                1E-10,
                1E-9
            );

            var right = spline.GetOffsetCurves(7.0);
            var left = spline.GetOffsetCurves(-7.0);

            Assert.Equal(4, right.Count);
            var arc = Assert.IsType<DxfArc>(right[2]);
            Assert.Equal(20.0, arc.Center.X, 9);
            Assert.Equal(0.0, arc.Center.Y, 9);
            Assert.Equal(7.75004102455863, arc.GetDistanceAtParameter(arc.EndParam), 6);
            Assert.Equal(2, left.Count);
        }

        [Fact]
        public void AClosedSplineWithCornersInside_StartsAfterTheLastPlaceItWasCut_AsAutoCadDoes()
        {
            // A square of side 20 as a spline of degree 2, offset inwards by 4: AutoCAD starts with the left side, the last
            // one, and not with the bottom the spline starts on.
            GeoPoint3[] points = new[]
            {
                (0, 0),
                (10, 0),
                (20, 0),
                (20, 10),
                (20, 20),
                (10, 20),
                (0, 20),
                (0, 10),
                (0, 0),
            }
                .Select(p => new GeoPoint3(p.Item1, p.Item2, 0))
                .ToArray();
            var square = new DxfSpline(
                2,
                false,
                true,
                false,
                points,
                new double[] { 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 4 },
                null,
                1E-10,
                1E-9
            );

            var offsets = square.GetOffsetCurves(-4.0).Cast<DxfSpline>().ToList();

            var starts = new[] { (4, 16), (4, 4), (16, 4), (16, 16) };
            Assert.Equal(starts.Length, offsets.Count);

            for (int i = 0; i < starts.Length; i++)
            {
                Assert.Equal(starts[i].Item1, offsets[i].StartPoint.X, 3);
                Assert.Equal(starts[i].Item2, offsets[i].StartPoint.Y, 3);
            }
        }

        [Fact]
        public void ASplineOfDegreeOneWhoseOffsetWouldCrossItself_IsRefused()
        {
            // A slit 1 wide and 10 high in a line: offset by 1 to its right its two walls change places and cross; to its left
            // they part.
            var slit = new DxfSpline(
                1,
                false,
                false,
                false,
                new[]
                {
                    new GeoPoint3(0, 0, 0),
                    new GeoPoint3(10, 0, 0),
                    new GeoPoint3(10, 10, 0),
                    new GeoPoint3(11, 10, 0),
                    new GeoPoint3(11, 0, 0),
                    new GeoPoint3(21, 0, 0),
                },
                new[] { 0.0, 0, 1, 2, 3, 4, 5, 5 },
                null,
                1E-10,
                1E-9
            );

            Assert.Single(slit.GetOffsetCurvesGivenPlaneNormal(GeoVector3.ZAxis, -1.0));
            Assert.Throws<InvalidOperationException>(() => slit.GetOffsetCurvesGivenPlaneNormal(GeoVector3.ZAxis, 1.0));
        }

        [Fact]
        public void ACircleAsASpline_OffsetByItsRadius_GivesNoCurve()
        {
            // It threw "stands still": every point of the offset is the centre. AutoCAD 2021 throws eInvalidOffset.
            var circle = new DxfEllipse(
                new GeoPoint3(0, 0, 0),
                new GeoVector3(0, 0, 1),
                new GeoVector3(10, 0, 0),
                1.0,
                0.0,
                2.0 * System.Math.PI
            );

            Assert.Empty(circle.GetOffsetCurves(-10.0));
        }

        private static DxfSpline Cubic(params GeoPoint3[] points)
        {
            var knots = new double[points.Length + 4];

            for (int i = 0; i < knots.Length; i++)
            {
                knots[i] = System.Math.Min(System.Math.Max(i - 3, 0), points.Length - 3);
            }

            return new DxfSpline(3, false, false, false, points, knots, null, 0, 0);
        }

        private static DxfSpline Parabola() =>
            Bezier(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 20, 0), new GeoPoint3(20, 0, 0));

        private static DxfSpline Bezier(params GeoPoint3[] points)
        {
            var knots = Enumerable.Repeat(0.0, points.Length).Concat(Enumerable.Repeat(1.0, points.Length));
            return new DxfSpline(points.Length - 1, false, false, false, points, knots.ToArray(), null, 0, 0);
        }

        // The closed spline of a periodic control frame, clamped at its seam as the probe made it for AutoCAD.
        private static DxfSpline Periodic(int degree, params GeoPoint3[] frame)
        {
            int n = frame.Length;
            var points = Enumerable.Range(0, n + degree).Select(i => frame[i % n]).ToArray();
            var knots = Enumerable.Range(-degree, n + 2 * degree + 1).Select(k => (double)k).ToArray();
            var spline = new DxfSpline(degree, false, true, true, points, knots, null, 0, 0);
            return spline;
        }

        private static double Length(DxfSpline spline) => spline.GetDistanceAtParameter(spline.EndParam);

        private static void Same(
            IReadOnlyList<DxfCurve> offsets,
            params (double Length, double X0, double Y0, double X1, double Y1)[] expected
        )
        {
            Assert.Equal(expected.Length, offsets.Count);
            var near = new Tolerance(0.002, 1E-5);

            for (int i = 0; i < expected.Length; i++)
            {
                var spline = (DxfSpline)offsets[i];
                Assert.InRange(Length(spline), expected[i].Length - 0.003, expected[i].Length + 0.003);
                Assert.True(
                    spline.StartPoint.IsEqualTo(new GeoPoint3(expected[i].X0, expected[i].Y0, 0), near),
                    i + " starts at " + spline.StartPoint
                );
                Assert.True(
                    spline.EndPoint.IsEqualTo(new GeoPoint3(expected[i].X1, expected[i].Y1, 0), near),
                    i + " ends at " + spline.EndPoint
                );
            }
        }
    }
}
