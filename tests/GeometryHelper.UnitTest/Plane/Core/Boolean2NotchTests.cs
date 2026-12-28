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
