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
    /// The areas of the booleans of two polygons checked against each other over pairs made at random, where they come
    /// within thousandths of each other: a waist 0 to 10 tolerances wide, a corner of one on a side of the other or a
    /// hair off it. Nothing but the polygons themselves says what is right.
    /// </summary>
    public class Boolean2IdentityTests
    {
        private static readonly Tolerance Fine = new Tolerance(1E-3, 1E-3, Tolerance.DefaultEqualAngleRad, 1E-3);
        private static readonly double[] Waists = { 0, 0.0015, 0.002, 0.003, 0.005, 0.01 };
        private static readonly double[] Offsets =
        {
            0,
            0.0003,
            -0.0003,
            0.001,
            -0.001,
            0.0015,
            -0.0015,
            0.003,
            -0.003,
        };

        private static GeoPolygon2 Polygon(IEnumerable<GeoPoint2> points) => new GeoPolygon2(points.ToArray());

        private static List<GeoPoint2> Points(params double[] xy) =>
            Enumerable.Range(0, xy.Length / 2).Select(i => new GeoPoint2(xy[2 * i], xy[2 * i + 1])).ToList();

        // A square with a waist, a notch in its right side, or a comb.
        private static List<GeoPoint2> First(Random random, double s)
        {
            double waist = Waists[random.Next(Waists.Length)];
            switch (random.Next(3))
            {
                case 0:
                    return Points(0, 0, s, 0, s / 2, (s - waist) / 2, s, s, 0, s, s / 2, (s + waist) / 2);
                case 1:
                    double tip = random.Next(2) == 0 ? s / 2 : s * (0.1 + 0.8 * random.NextDouble());
                    return Points(0, 0, s, 0, tip, s / 2, s, s, 0, s);
                default:
                    double t = s / 5;
                    return Points(
                        0,
                        0,
                        s,
                        0,
                        s,
                        s,
                        4 * t,
                        s,
                        4 * t,
                        t,
                        3 * t,
                        t,
                        3 * t,
                        s,
                        2 * t,
                        s,
                        2 * t,
                        t,
                        t,
                        t,
                        t,
                        s,
                        0,
                        s
                    );
            }
        }

        // A box closing the right side from a little inside it, or a quadrilateral with a corner or two on sides.
        private static List<GeoPoint2> Second(Random random, List<GeoPoint2> first, double s)
        {
            double Off() => Offsets[random.Next(Offsets.Length)];

            if (random.Next(2) == 0)
            {
                double near = Math.Abs(Off()),
                    low = Off(),
                    high = s + Off();
                return Points(s - near, low, 2 * s, low, 2 * s, high, s - near, high);
            }

            GeoPoint2 OnSide()
            {
                int side = random.Next(first.Count);
                GeoPoint2 from = first[side],
                    to = first[(side + 1) % first.Count];
                double t = random.Next(2) == 0 ? 0.5 : random.NextDouble();
                double off = Off() / from.DistanceTo(to);
                return new GeoPoint2(
                    from.X + t * (to.X - from.X) - off * (to.Y - from.Y),
                    from.Y + t * (to.Y - from.Y) + off * (to.X - from.X)
                );
            }

            double angle = random.Next(4) * Math.PI / 2 + (random.Next(2) == 0 ? 0 : random.NextDouble());
            double x = s * Math.Cos(angle),
                y = s * Math.Sin(angle);
            GeoPoint2 one = OnSide();
            GeoPoint2 two = random.Next(2) == 0 ? OnSide() : new GeoPoint2(one.X - y, one.Y + x);

            return new List<GeoPoint2>
            {
                one,
                new GeoPoint2(one.X + x, one.Y + y),
                new GeoPoint2(two.X + x, two.Y + y),
                two,
            };
        }

        private static double Area(GeoFace2[] faces) => faces.Sum(f => f.Area);

        [Fact]
        public void PairsMadeAtRandom_KeepTheAreasOfTheirBooleans()
        {
            double[] sizes = { 10, 1000, 30000, 100000 };
            var breaches = new List<string>();
            int tried = 0;

            for (int seed = 0; seed < 4000; seed++)
            {
                var random = new Random(seed);
                double s = sizes[random.Next(sizes.Length)];
                List<GeoPoint2> first = First(random, s);
                GeoPolygon2 a = Polygon(first);
                List<GeoPoint2> second = Second(random, first, s);

                // Two corners set on one point make no polygon.
                if (second.Where((point, i) => point.DistanceTo(second[(i + 1) % second.Count]) < 0.01).Any())
                    continue;

                GeoPolygon2 b = Polygon(second);

                // A quadrilateral crossing itself covers less than its area says.
                if (!b.IsSimple())
                    continue;

                tried++;
                double union = Area(Boolean2.Union(a, b, Fine));
                double common = Area(Boolean2.Intersect(a, b, Fine));
                double less = Area(Boolean2.Subtract(a, b, Fine));
                double either = Area(Boolean2.Xor(a, b, Fine));
                double swapped = Area(Boolean2.Union(b, a, Fine));
                double slack = 0.002 * (a.Length + b.Length) + 1E-9 * (a.Area + b.Area);

                double worst = new[]
                {
                    a.Area + b.Area - union - common,
                    a.Area - less - common,
                    either - union + common,
                    union - swapped,
                }.Max(Math.Abs);

                if (worst > slack)
                    breaches.Add($"seed {seed}: {worst} over {slack}");
            }

            Assert.True(tried > 2000, $"only {tried} pairs tried");
            Assert.Empty(breaches);
        }
    }
}
