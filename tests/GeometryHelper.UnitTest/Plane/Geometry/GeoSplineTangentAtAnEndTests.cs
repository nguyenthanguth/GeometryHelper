using GeometryHelper;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Plane
{
    /// <summary>
    /// The direction of a spline that comes to rest at its end: it arrives the way it was going, not the way it would
    /// have gone back.
    /// </summary>
    public class GeoSplineTangentAtAnEndTests
    {
        private static readonly Tolerance Tol = Tolerance.Default;

        private static readonly double[] BezierKnots = { 0, 0, 0, 0, 1, 1, 1, 1 };

        [Fact]
        public void WhereTheLastTwoControlPointsCoincide_TheCurveArrivesAlongTheLastLeg()
        {
            // From (0, 100) over (100, 100) down to (100, 0), which it reaches with no speed: it is going down.
            var spline = new GeoSpline2(
                3,
                new[] { new GeoPoint2(0, 100), new GeoPoint2(100, 100), new GeoPoint2(100, 0), new GeoPoint2(100, 0) },
                BezierKnots
            );

            Assert.True(spline.GetDerivativeAtKnot(1.0, 1).IsEqualTo(GeoVector2.Zero, Tol));
            Assert.True(spline.GetTangentAtKnot(1.0).IsEqualTo(new GeoVector2(0, -1), Tol));
            Assert.True(spline.GetTangentAtParameter(1.0).IsEqualTo(new GeoVector2(0, -1), Tol));
        }

        [Fact]
        public void OfDegreeTwo_WhereTheLastTwoControlPointsCoincide_TheCurveArrivesAlongTheLastLeg()
        {
            var spline = new GeoSpline2(
                2,
                new[] { new GeoPoint2(0, 100), new GeoPoint2(100, 100), new GeoPoint2(100, 0), new GeoPoint2(100, 0) },
                new double[] { 0, 0, 0, 0.5, 1, 1, 1 }
            );

            Assert.True(spline.GetDerivativeAtKnot(1.0, 1).IsEqualTo(GeoVector2.Zero, Tol));
            Assert.True(spline.GetTangentAtKnot(1.0).IsEqualTo(new GeoVector2(0, -1), Tol));
        }

        [Fact]
        public void Rational_WhereTheLastTwoControlPointsCoincide_TheCurveArrivesAlongTheLastLeg()
        {
            var spline = new GeoSpline2(
                3,
                new[] { new GeoPoint2(0, 100), new GeoPoint2(100, 100), new GeoPoint2(100, 0), new GeoPoint2(100, 0) },
                BezierKnots,
                new double[] { 1, 2, 1, 1 }
            );

            Assert.True(spline.GetDerivativeAtKnot(1.0, 1).IsEqualTo(GeoVector2.Zero, Tol));
            Assert.True(spline.GetTangentAtKnot(1.0).IsEqualTo(new GeoVector2(0, -1), Tol));
        }

        [Fact]
        public void WhereTheFirstTwoControlPointsCoincide_TheCurveLeavesAlongTheFirstLeg()
        {
            var spline = new GeoSpline2(
                3,
                new[] { new GeoPoint2(0, 100), new GeoPoint2(0, 100), new GeoPoint2(100, 100), new GeoPoint2(100, 0) },
                BezierKnots
            );

            Assert.True(spline.GetTangentAtKnot(0.0).IsEqualTo(new GeoVector2(1, 0), Tol));
        }

        [Fact]
        public void WhereTheLastThreeControlPointsCoincide_TheCurveArrivesAlongTheThirdDerivativesWay()
        {
            // The first and second derivatives are nought at the end; it comes in along +B'''(1), which is P3 - 3 P2 + 3 P1 - P0.
            var spline = new GeoSpline2(
                3,
                new[] { new GeoPoint2(0, 0), new GeoPoint2(100, 0), new GeoPoint2(100, 0), new GeoPoint2(100, 0) },
                BezierKnots
            );

            Assert.True(spline.GetTangentAtKnot(1.0).IsEqualTo(new GeoVector2(1, 0), Tol));
        }

        [Fact]
        public void WhereTheCurveIsMovingAtItsEnd_TheTangentIsTheFirstDerivativeAsBefore()
        {
            var spline = new GeoSpline2(
                3,
                new[] { new GeoPoint2(0, 0), new GeoPoint2(0, 100), new GeoPoint2(100, 100), new GeoPoint2(100, 0) },
                BezierKnots
            );

            Assert.True(spline.GetTangentAtKnot(1.0).IsEqualTo(new GeoVector2(0, -1), Tol));
        }
    }
}
