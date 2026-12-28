using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Regions that overlap by little more than the tolerance, circles of 5 000 km and holes that leave their outer loop:
    /// nothing is lost in silence. The areas are AutoCAD 2021's <c>INTERSECT</c> and <c>UNION</c> of the same circles.
    /// </summary>
    public class DxfRegionThinOverlapTests
    {
        private static readonly Tolerance Tol = Tolerance.Default;

        private static DxfCircle Circle(double x, double y, double radius) =>
            new DxfCircle(new GeoPoint3(x, y, 0), GeoVector3.ZAxis, radius);

        private static DxfRegionShape Disc(double x, double y, double radius) =>
            DxfRegionShape.Create(new DxfCurve[] { Circle(x, y, radius) }, null, Tol);

        private static DxfCurve[] Ring(params double[] xy)
        {
            int n = xy.Length / 2;
            return Enumerable
                .Range(0, n)
                .Select(i =>
                    (DxfCurve)
                        new DxfLine(
                            new GeoPoint3(xy[2 * i], xy[2 * i + 1], 0),
                            new GeoPoint3(xy[2 * ((i + 1) % n)], xy[2 * ((i + 1) % n) + 1], 0)
                        )
                )
                .ToArray();
        }

        private static double Area(DxfRegionShape shape) => shape?.Area ?? 0.0;

        // What the two cover together and in common add up to what they cover each, within the tolerance along the shared edge.
        private static void AddsUp(DxfRegionShape a, DxfRegionShape b, DxfRegionShape common)
        {
            double union = Area(DxfRegionShape.Unite(new[] { a, b }, Tol));
            double shared = common.Perimeter / 2.0;
            Assert.Equal(a.Area + b.Area, union + common.Area, Tol.EqualPoint * shared + 1E-12 * (a.Area + b.Area));
        }

        [Theory]
        [InlineData(1.0, 0.002, 0.0, 1.192390686587E-04)]
        [InlineData(1.0, 0.01, 0.3, 1.332332886470E-03)]
        [InlineData(1000.0, 0.002, 0.0, 3.771235600652E-03)]
        [InlineData(1000.0, 0.01, 1.234567, 4.216367051049E-02)]
        [InlineData(5E6, 0.002, 0.0, 2.666667103767E-01)]
        [InlineData(5E6, 0.002, 0.3, 2.663108259439E-01)]
        [InlineData(5E6, 0.01, 1.234567, 2.981863498688E+00)]
        public void TwoCirclesThatOverlapByALittle_HaveTheLensAutoCadHas(
            double radius,
            double overlap,
            double turn,
            double lens
        )
        {
            double apart = 2.0 * radius - overlap;
            DxfRegionShape a = Disc(0, 0, radius);
            DxfRegionShape b = Disc(apart * Math.Cos(turn), apart * Math.Sin(turn), radius);

            DxfRegionShape common = DxfRegionShape.Intersect(new[] { a, b }, Tol);

            Assert.NotNull(common);
            Assert.Equal(lens, common.Area, 0.02 * lens);
            AddsUp(a, b, common);
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(0.3)]
        [InlineData(1.234567)]
        public void TwoCirclesOfRadius5E6HalfOverOneAnother_UniteAndIntersectAsAutoCadDoes(double turn)
        {
            DxfRegionShape a = Disc(0, 0, 5E6);
            DxfRegionShape b = Disc(5E6 * Math.Cos(turn), 5E6 * Math.Sin(turn), 5E6);

            DxfRegionShape union = DxfRegionShape.Unite(new[] { a, b }, Tol);
            DxfRegionShape common = DxfRegionShape.Intersect(new[] { a, b }, Tol);

            Assert.Equal(1.263703902143E+14, union.Area, 1E5);
            Assert.Equal(3.070924246522E+13, common.Area, 1E5);
        }

        [Theory]
        [InlineData(1.0, 0.0015)]
        [InlineData(1000.0, 0.002)]
        public void ACircleThatDipsIntoABoxByALittle_LeavesItsSegmentThere(double radius, double dip)
        {
            DxfRegionShape box = DxfRegionShape.Create(
                Ring(-radius, 0, radius, 0, radius, radius, -radius, radius),
                null,
                Tol
            );
            DxfRegionShape disc = Disc(0, dip - radius, radius);

            DxfRegionShape common = DxfRegionShape.Intersect(new[] { box, disc }, Tol);

            Assert.NotNull(common);
            double half = Math.Acos((radius - dip) / radius);
            double segment = radius * radius * (half - Math.Sin(half) * Math.Cos(half));
            Assert.Equal(segment, common.Area, 0.02 * segment);
            AddsUp(box, disc, common);
        }

        [Theory]
        [InlineData(0.0, 0.0015)]
        [InlineData(0.3, 0.0015)]
        [InlineData(2.0, 0.002)]
        public void ACornerThatDipsIntoACubic10000KmAcross_LeavesTheTriangleThere(double turn, double dip)
        {
            // The sides of what they share are some 0.005 long on a spline 10 000 km long: a few ten billionths of it.
            double c = Math.Cos(turn);
            double s = Math.Sin(turn);
            GeoPoint3 At(double x, double y) => new GeoPoint3(c * x - s * y, s * x + c * y, 0);
            var cubic = new DxfSpline(
                3,
                false,
                false,
                false,
                new[] { At(-5E6, 2E6), At(-2E6, -2E6 / 3), At(2E6, -2E6 / 3), At(5E6, 2E6) },
                new[] { 0.0, 0.0, 0.0, 0.0, 1.0, 1.0, 1.0, 1.0 },
                null,
                1E-10,
                1E-9
            );
            DxfRegionShape bowl = DxfRegionShape.Create(
                new DxfCurve[]
                {
                    cubic,
                    new DxfLine(cubic.EndPoint, At(5E6, 5E6)),
                    new DxfLine(At(5E6, 5E6), At(-5E6, 5E6)),
                    new DxfLine(At(-5E6, 5E6), cubic.StartPoint),
                },
                null,
                Tol
            );
            DxfRegionShape wedge = DxfRegionShape.Create(
                new DxfCurve[]
                {
                    new DxfLine(At(0, dip), At(-4E6, dip - 3.6E6)),
                    new DxfLine(At(-4E6, dip - 3.6E6), At(4E6, dip - 3.6E6)),
                    new DxfLine(At(4E6, dip - 3.6E6), At(0, dip)),
                },
                null,
                Tol
            );

            DxfRegionShape common = DxfRegionShape.Intersect(new[] { bowl, wedge }, Tol);

            // Below the corner the sides fall 9 in 10: the two meet the cubic, level there, dip / 0.9 each way.
            Assert.NotNull(common);
            Assert.Equal(dip * dip / 0.9, common.Area, 0.05 * dip * dip);
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(0.3)]
        public void ACornerThatDipsIntoAHugeCubicAtOneOfItsKnots_LeavesTheTriangleThere(double turn)
        {
            double c = Math.Cos(turn);
            double s = Math.Sin(turn);
            GeoPoint3 At(double x, double y) => new GeoPoint3(c * x - s * y, s * x + c * y, 0);
            var cubic = new DxfSpline(
                3,
                false,
                false,
                false,
                new[] { At(-5E6, 2.5E6), At(-2.5E6, 0), At(0, 0), At(2.5E6, 0), At(5E6, 2.5E6) },
                new[] { 0.0, 0.0, 0.0, 0.0, 0.5, 1.0, 1.0, 1.0, 1.0 },
                null,
                1E-10,
                1E-9
            );
            DxfRegionShape bowl = DxfRegionShape.Create(
                new DxfCurve[]
                {
                    cubic,
                    new DxfLine(cubic.EndPoint, At(5E6, 5E6)),
                    new DxfLine(At(5E6, 5E6), At(-5E6, 5E6)),
                    new DxfLine(At(-5E6, 5E6), cubic.StartPoint),
                },
                null,
                Tol
            );
            DxfRegionShape wedge = DxfRegionShape.Create(
                new DxfCurve[]
                {
                    new DxfLine(At(0, 0.0015), At(-4E6, -3.6E6)),
                    new DxfLine(At(-4E6, -3.6E6), At(4E6, -3.6E6)),
                    new DxfLine(At(4E6, -3.6E6), At(0, 0.0015)),
                },
                null,
                Tol
            );

            DxfRegionShape common = DxfRegionShape.Intersect(new[] { bowl, wedge }, Tol);

            Assert.NotNull(common);
            Assert.Equal(0.0015 * 0.0015 / 0.9, common.Area, 0.05 * 0.0015 * 0.0015);
        }

        [Theory]
        [InlineData(40.0, 15.0)]
        [InlineData(60.0, 15.0)]
        public void AHoleThatIsNotInsideTheOuterLoop_IsRefused(double x, double y)
        {
            ArgumentException refused = Assert.Throws<ArgumentException>(() =>
                DxfRegionShape.Create(
                    Ring(0, 0, 40, 0, 40, 30, 0, 30),
                    new[] { new DxfCurve[] { Circle(x, y, 5) } },
                    Tol
                )
            );

            Assert.Contains("Hole 1 does not lie inside the outer loop", refused.Message);
        }

        [Fact]
        public void AHoleThatCrossesANarrowNotch_WithNoCornerInIt_IsRefused()
        {
            DxfCurve[] notched = Ring(0, 0, 19, 0, 19, 25, 21, 25, 21, 0, 40, 0, 40, 30, 0, 30);

            Assert.Throws<ArgumentException>(() =>
                DxfRegionShape.Create(notched, new[] { Ring(10, 10, 30, 10, 30, 20, 10, 20) }, Tol)
            );
        }

        [Theory]
        [InlineData(18.0)]
        [InlineData(10.0)]
        public void HolesThatCrossOrHoldOneAnother_AreRefused(double x)
        {
            ArgumentException refused = Assert.Throws<ArgumentException>(() =>
                DxfRegionShape.Create(
                    Ring(0, 0, 40, 0, 40, 30, 0, 30),
                    new[] { new DxfCurve[] { Circle(10, 15, 8) }, new DxfCurve[] { Circle(x, 15, 5) } },
                    Tol
                )
            );

            Assert.Contains("overlap", refused.Message);
        }

        [Fact]
        public void HolesThatTouchTheOuterLoopAndOneAnother_AreTaken()
        {
            DxfRegionShape shape = DxfRegionShape.Create(
                Ring(0, 0, 40, 0, 40, 30, 0, 30),
                new[] { new DxfCurve[] { Circle(5, 15, 5) }, new DxfCurve[] { Circle(15, 15, 5) } },
                Tol
            );
            DxfRegionShape ring = DxfRegionShape.Create(
                new DxfCurve[] { Circle(0, 0, 5E6) },
                new[] { new DxfCurve[] { Circle(1E6, 0, 4E6) } },
                Tol
            );

            Assert.Equal(1200.0 - 50.0 * Math.PI, shape.Area, 6);
            Assert.Equal(9.0 * Math.PI * 1E12, ring.Area, 1E3);
        }
    }
}
