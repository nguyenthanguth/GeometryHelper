using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The seam of a closed spline by control points under <c>SetControlPointAt</c> and <c>MoveGripPointsAt</c>, as
    /// AutoCAD 2021 measured it on its SPLINE Close of control vertices: eight control points, the first and the last at the
    /// seam, half way between the second and the seventh.
    /// </summary>
    public class DxfSplineSeamTests
    {
        private static readonly double[] Smooth = { -2.5, 4, 0, 0, 10, 0, 15, 8, 10, 16, 0, 16, -5, 8, -2.5, 4 };

        // A move by (3, 2) of the grip or grips named, and the control points AutoCAD 2021 left.
        [Theory]
        [InlineData("0", new[] { 0.5, 6, 3, 2, 10, 0, 15, 8, 10, 16, 0, 16, -2, 10, 0.5, 6 })]
        [InlineData("1", new[] { -1.0, 5, 3, 2, 10, 0, 15, 8, 10, 16, 0, 16, -5, 8, -1, 5 })]
        [InlineData("6", new[] { -1.0, 5, 0, 0, 10, 0, 15, 8, 10, 16, 0, 16, -2, 10, -1, 5 })]
        [InlineData("0,1", new[] { 0.5, 6, 3, 2, 10, 0, 15, 8, 10, 16, 0, 16, -2, 10, 0.5, 6 })]
        public void ASmoothSeam_StaysSmoothUnderItsGrips(string grips, double[] expected)
        {
            DxfSpline spline = Closed(Smooth);

            spline.MoveGripPointsAt(grips.Split(',').Select(int.Parse).ToList(), new GeoVector3(3, 2, 0));

            Same(expected, spline);
            Assert.True(spline.Closed);
        }

        [Fact]
        public void ASmoothSeam_StaysSmoothUnderSetControlPointAt()
        {
            DxfSpline spline = Closed(Smooth);

            spline.SetControlPointAt(1, new GeoPoint3(3, 2, 0));

            Same(new[] { -1.0, 5, 3, 2, 10, 0, 15, 8, 10, 16, 0, 16, -5, 8, -1, 5 }, spline);
        }

        // The weights of the second and the seventh count in where the seam stands.
        [Fact]
        public void ARationalSmoothSeam_StaysSmooth()
        {
            DxfSpline spline = Closed(
                new[] { -2.5, 4, 0, 0, 10, 0, 15, 8, 10, 16, 0, 16, -5, 8, -2.5, 4 },
                new double[] { 1, 2, 1, 1, 1, 1, 2, 1 }
            );

            spline.SetControlPointAt(1, new GeoPoint3(3, 2, 0));

            Same(new[] { -1.0, 5, 3, 2, 10, 0, 15, 8, 10, 16, 0, 16, -5, 8, -1, 5 }, spline);
        }

        // The last knot span twice the first: the seam stands two thirds of the way from the seventh point to the second.
        [Fact]
        public void ASmoothSeamOfUnequalSpans_StaysSmooth()
        {
            DxfSpline spline = Closed(
                new double[] { 0, 0, 6, 0, 10, 0, 10, 8, 0, 16, -5, 8, -12, 0, 0, 0 },
                lastKnot: 6
            );

            spline.SetControlPointAt(1, new GeoPoint3(9, 3, 0));

            Same(new double[] { 2, 2, 9, 3, 10, 0, 10, 8, 0, 16, -5, 8, -12, 0, 2, 2 }, spline);
        }

        // A corner at the seam is not tied: the one point moves, and where the ends part AutoCAD 2021 answers Closed false.
        [Fact]
        public void ACornerAtTheSeam_MovesThePointAloneAndOpensTheSpline()
        {
            double[] kink = { 0, 0, 10, 0, 15, 8, 10, 16, 0, 16, -5, 8, -8, 2, 0, 0 };
            DxfSpline spline = Closed(kink);

            spline.SetControlPointAt(1, new GeoPoint3(13, 2, 0));
            Assert.True(spline.Closed);
            Assert.Equal(new GeoPoint3(0, 0, 0), spline.GetControlPointAt(0));

            spline.SetControlPointAt(0, new GeoPoint3(3, 2, 0));
            Assert.False(spline.Closed);
            Assert.Equal(new GeoPoint3(0, 0, 0), spline.GetControlPointAt(7));
        }

        private static DxfSpline Closed(double[] xy, double[] weights = null, double lastKnot = 5)
        {
            var points = new List<GeoPoint3>();

            for (int i = 0; i < xy.Length; i += 2)
            {
                points.Add(new GeoPoint3(xy[i], xy[i + 1], 0));
            }

            var drawing = new DxfDatabase("AC1032");
            var spline = new DxfSpline();
            spline.SetNurbsData(
                3,
                weights != null,
                true,
                false,
                points,
                new List<double> { 0, 0, 0, 0, 1, 2, 3, 4, lastKnot, lastKnot, lastKnot, lastKnot },
                weights?.ToList()
            );
            drawing.ModelSpace.AppendEntity(spline);
            return spline;
        }

        private static void Same(double[] xy, DxfSpline spline)
        {
            Assert.Equal(xy.Length / 2, spline.NumControlPoints);

            for (int i = 0; i < spline.NumControlPoints; i++)
            {
                Assert.Equal(xy[2 * i], spline.GetControlPointAt(i).X, 9);
                Assert.Equal(xy[2 * i + 1], spline.GetControlPointAt(i).Y, 9);
            }
        }
    }
}
