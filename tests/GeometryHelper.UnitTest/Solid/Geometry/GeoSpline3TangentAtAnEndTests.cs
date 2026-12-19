using GeometryHelper;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Solid
{
    /// <summary>
    /// The direction of a spline in space that comes to rest at its end: it arrives the way it was going.
    /// </summary>
    public class GeoSpline3TangentAtAnEndTests
    {
        private static readonly Tolerance Tol = Tolerance.Default;

        private static readonly double[] BezierKnots = { 0, 0, 0, 0, 1, 1, 1, 1 };

        [Fact]
        public void WhereTheLastTwoControlPointsCoincide_TheCurveArrivesAlongTheLastLeg()
        {
            var spline = new GeoSpline3(
                3,
                new[]
                {
                    new GeoPoint3(0, 0, 100),
                    new GeoPoint3(0, 0, 100),
                    new GeoPoint3(0, 100, 100),
                    new GeoPoint3(0, 100, 0),
                    new GeoPoint3(0, 100, 0),
                },
                new double[] { 0, 0, 0, 0, 0.5, 1, 1, 1, 1 }
            );

            Assert.True(spline.GetTangentAtKnot(1.0).IsEqualTo(new GeoVector3(0, 0, -1), Tol));
            Assert.True(spline.GetTangentAtKnot(0.0).IsEqualTo(new GeoVector3(0, 1, 0), Tol));
        }
    }
}
