using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper;
using GeometryHelper.Core;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Plane
{
    /// <summary>
    /// Booleans of two polygons whose answer has a hole that touches its outer boundary: the hole is kept, and the areas
    /// of the union, the overlap and the differences add up to the areas of the two polygons.
    /// </summary>
    /// <remarks>
    /// The shapes are a square with a notch in two opposite sides, the two tips a hair apart, and a square closing the
    /// notch on the right from a thousandth inside it, so that its corner stands on the side of the notch.
    /// </remarks>
    public class Boolean2NotchTests
    {
        private static readonly Tolerance Fine = new Tolerance(1E-3, 1E-3, Tolerance.DefaultEqualAngleRad, 1E-3);

        private static GeoPolygon2 Turned(int quarters, double size, params double[] xy)
        {
            var points = new GeoPoint2[xy.Length / 2];
            for (int i = 0; i < points.Length; i++)
            {
                double x = xy[2 * i],
                    y = xy[2 * i + 1];
                for (int q = 0; q < quarters; q++)
                {
                    (x, y) = (size - y, x);
                }
                points[i] = new GeoPoint2(x, y);
            }
            return new GeoPolygon2(points, points.Length);
        }

        private static GeoPolygon2 Notched(int quarters, double s, double waist) =>
            Turned(quarters, s, 0, 0, s, 0, s / 2, (s - waist) / 2, s, s, 0, s, s / 2, (s + waist) / 2);

        private static GeoPolygon2 Closing(int quarters, double s, double near) =>
            Turned(quarters, s, s - near, -near, 2 * s, -near, 2 * s, s - near, s - near, s - near);

        private static double Area(GeoFace2[] faces) => faces.Sum(f => f.Area);

        private static List<string> Breaches(GeoPolygon2 a, GeoPolygon2 b, string name)
        {
            double union = Area(Boolean2.Union(a, b, Fine));
            double common = Area(Boolean2.Intersect(a, b, Fine));
            double less = Area(Boolean2.Subtract(a, b, Fine));
            double either = Area(Boolean2.Xor(a, b, Fine));
            double slack = 0.002 * (a.Length + b.Length);
            var breaches = new List<string>();

            if (Math.Abs(a.Area + b.Area - union - common) > slack)
                breaches.Add($"{name}: union {union}, overlap {common}, the two {a.Area + b.Area}");
            if (Math.Abs(a.Area - less - common) > slack)
                breaches.Add($"{name}: less {less}, overlap {common}, the first {a.Area}");
            if (Math.Abs(either - union + common) > slack)
                breaches.Add($"{name}: xor {either}, union {union}, overlap {common}");

            return breaches;
        }

        [Theory]
        [InlineData(0.0015)]
        [InlineData(0.003)]
        [InlineData(0.01)]
        public void ANotchClosedByASquare_StaysAHoleOfTheUnion(double waist)
        {
            GeoPolygon2 a = Notched(0, 30000, waist);
            GeoPolygon2 b = Closing(0, 30000, 0.001);

            GeoFace2 face = Assert.Single(Boolean2.Union(a, b, Fine));
            GeoPolygon2 hole = Assert.Single(face.Holes);

            Assert.InRange(hole.Area, 224.9e6, 225.1e6);
            Assert.False(face.Contains(new GeoPoint2(25000, 15000)));
            Assert.Empty(Breaches(a, b, "notch"));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void AnIslandWithItsCornerAtTheMiddleOfASideOfTheHole_DoesNotTakeTheHole(int quarters)
        {
            // A square of 100 with a triangular hole, and a triangle standing in the hole, one corner halfway along a side of
            // it: the hole was given to the island, and the square came back without one.
            GeoPolygon2 square = Turned(quarters, 100, 0, 0, 100, 0, 100, 100, 0, 100);
            GeoPolygon2 hole = Turned(quarters, 100, 20, 20, 80, 30, 40, 80);
            GeoPolygon2 island = Turned(quarters, 100, 50, 25, 50, 45, 40, 40);
            var holed = new GeoFace2(square, new[] { hole });

            GeoFace2[] union = Boolean2.Union(holed, new GeoFace2(island), Fine);

            Assert.Equal(2, union.Length);
            Assert.Equal(square.Area - hole.Area, union[0].Area, 6);
            Assert.Equal(hole.Area, Assert.Single(union[0].Holes).Area, 6);
            Assert.Equal(island.Area, union[1].Area, 6);
            Assert.Empty(union[1].Holes);
        }

        [Theory]
        [InlineData(1.0)]
        [InlineData(0.01)]
        public void ATriangleLaidAlongTheSidesOfANotchedShape_AddsOnlyItsOwnArea(double scale)
        {
            // The two share sides and overlap nowhere. A crumb where the output crossed itself was answered by a copied point
            // (Clipper2's micro self-intersection, taken out upstream by #1067), and the union measured 1.2 times the two.
            GeoPolygon2 a = Scaled(
                scale,
                2744323.5892543206,
                2066827.170581942,
                9848775.558336824,
                -5519643.681980366,
                10737380.240200762,
                -5060969.811600231,
                8659158.63901798,
                1508805.1549376426,
                13699395.84641388,
                -3532056.9103331133,
                11630370.40789368,
                6653565.874383295
            );
            GeoPolygon2 b = Scaled(
                scale,
                7331062.293055673,
                -6819219.648057416,
                20803847.815496385,
                -11118527.762895422,
                16217109.111695033,
                -2232480.944256064
            );

            double union = Area(Boolean2.Union(a, b, Fine));
            double common = Area(Boolean2.Intersect(a, b, Fine));

            Assert.InRange(union + common, (a.Area + b.Area) * (1 - 1e-9), (a.Area + b.Area) * (1 + 1e-9));
        }

        [Fact]
        public void APartOfAMetreAlongTheSidesOfAnother_AddsOnlyItsOwnArea()
        {
            // The same fault at a metre: a hexagon and a triangle whose sides lie along each other, turned. The union and
            // the overlap came to 1.2 million square units where the two are 1.02 million.
            GeoPolygon2 a = Scaled(
                1,
                440.2850221098797,
                887.2080631028898,
                169.26090901240792,
                -75.36449526335036,
                217.38953693071994,
                -88.91570091822393,
                500.49477154139856,
                486.09831358520626,
                538.2470563861333,
                -179.2570719507146,
                1083.704839460336,
                -332.83740270594853
            );
            GeoPolygon2 b = Scaled(
                1,
                -23.2536026608401,
                -21.15967264385597,
                446.76901725759933,
                -1192.3830301979533,
                1228.090723215272,
                -373.49101967056936
            );

            double union = Area(Boolean2.Union(a, b, Fine));
            double common = Area(Boolean2.Intersect(a, b, Fine));

            Assert.InRange(union + common, a.Area + b.Area - 1, a.Area + b.Area + 1);
        }

        private static GeoPolygon2 Scaled(double scale, params double[] xy)
        {
            var points = new GeoPoint2[xy.Length / 2];
            for (int i = 0; i < points.Length; i++)
            {
                points[i] = new GeoPoint2(xy[2 * i] * scale, xy[2 * i + 1] * scale);
            }
            return new GeoPolygon2(points, points.Length);
        }

        [Fact]
        public void NotchesOfManySizesTurnedAndClosed_KeepTheAreas()
        {
            var breaches = new List<string>();

            foreach (double size in new[] { 100.0, 1000, 30000, 100000 })
            foreach (double waist in new[] { 0.0015, 0.003, 0.006, 0.01 })
            foreach (double near in new[] { 0.0005, 0.001, 0.0015, 0.003 })
                for (int quarters = 0; quarters < 4; quarters++)
                {
                    breaches.AddRange(
                        Breaches(
                            Notched(quarters, size, waist),
                            Closing(quarters, size, near),
                            $"size {size}, waist {waist}, near {near}, turned {quarters}"
                        )
                    );
                }

            Assert.Empty(breaches);
        }
    }
}
