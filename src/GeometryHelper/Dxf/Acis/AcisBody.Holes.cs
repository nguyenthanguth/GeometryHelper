using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    // Whether the holes of a face lie inside its outer loop and apart from one another. They may touch it and each other, as
    // what a boolean takes away from inside does; one that goes further than the tolerance over is refused, since the area
    // would be that of no shape.
    internal sealed partial class AcisBody
    {
        // A loop as chords: its points, how far the loop strays from them, its box, and the chords sorted into bands of y.
        private sealed class Outline
        {
            private readonly List<int>[] _bands;
            private readonly double _height;

            internal Outline(
                IReadOnlyList<AcisCurve> chain,
                Func<AcisVec, GeoPoint2> to2,
                double sagitta,
                List<double>[] coarse,
                ref int number
            )
            {
                foreach (AcisCurve curve in chain)
                {
                    List<double> at = coarse?[number];
                    number++;
                    List<AcisVec> cut =
                        at == null || curve.IsLine ? AcisFlat.Points(curve, sagitta) : at.ConvertAll(curve.PointAt);

                    for (int i = 0; i + 1 < cut.Count; i++)
                    {
                        Points.Add(to2(cut[i]));
                    }

                    if (curve.IsConic)
                    {
                        double step = (curve.T1 - curve.T0) / (AcisFlat.Grid(curve, sagitta).Count - 1);
                        double radius = curve.Major.Length * Math.Max(1.0, curve.Ratio);
                        Stray = Math.Max(Stray, radius * (1.0 - Math.Cos(0.5 * step)));
                    }
                    else if (curve.IsSpline)
                    {
                        Stray = Math.Max(Stray, sagitta);
                    }
                }

                foreach (GeoPoint2 p in Points)
                {
                    Low = new GeoPoint2(Math.Min(Low.X, p.X), Math.Min(Low.Y, p.Y));
                    High = new GeoPoint2(Math.Max(High.X, p.X), Math.Max(High.Y, p.Y));
                }

                _bands = new List<int>[Math.Max(1, Points.Count / 4)];
                _height = Math.Max((High.Y - Low.Y) / _bands.Length, double.Epsilon);

                for (int i = 0; i < Points.Count; i++)
                {
                    double a = Points[i].Y;
                    double b = Points[(i + 1) % Points.Count].Y;

                    for (int band = Band(Math.Min(a, b)); band <= Band(Math.Max(a, b)); band++)
                    {
                        (_bands[band] ?? (_bands[band] = new List<int>())).Add(i);
                    }
                }
            }

            internal List<GeoPoint2> Points { get; } = new List<GeoPoint2>();

            internal double Stray { get; }

            internal GeoPoint2 Low { get; } = new GeoPoint2(double.MaxValue, double.MaxValue);

            internal GeoPoint2 High { get; } = new GeoPoint2(double.MinValue, double.MinValue);

            private int Band(double y) => (int)Math.Max(0.0, Math.Min(_bands.Length - 1.0, (y - Low.Y) / _height));

            // Where a segment crosses the outline, as shares of the segment.
            internal void Crossings(GeoPoint2 a, GeoPoint2 b, List<double> shares)
            {
                for (int band = Band(Math.Min(a.Y, b.Y)); band <= Band(Math.Max(a.Y, b.Y)); band++)
                {
                    foreach (int i in _bands[band] ?? (IEnumerable<int>)Array.Empty<int>())
                    {
                        GeoPoint2 c = Points[i];
                        GeoPoint2 d = Points[(i + 1) % Points.Count];
                        double det = (b.X - a.X) * (d.Y - c.Y) - (b.Y - a.Y) * (d.X - c.X);

                        if (det == 0.0)
                        {
                            continue;
                        }

                        double s = ((c.X - a.X) * (d.Y - c.Y) - (c.Y - a.Y) * (d.X - c.X)) / det;
                        double t = ((c.X - a.X) * (b.Y - a.Y) - (c.Y - a.Y) * (b.X - a.X)) / det;

                        if (s > 0.0 && s < 1.0 && t >= 0.0 && t <= 1.0)
                        {
                            shares.Add(s);
                        }
                    }
                }
            }

            // Which side of the outline a point is on: 1 inside, -1 outside, 0 within a distance of it.
            internal int Side(GeoPoint2 p, double within)
            {
                for (int band = Band(p.Y - within); band <= Band(p.Y + within); band++)
                {
                    foreach (int i in _bands[band] ?? (IEnumerable<int>)Array.Empty<int>())
                    {
                        GeoPoint2 a = Points[i];
                        GeoPoint2 b = Points[(i + 1) % Points.Count];
                        double dx = b.X - a.X;
                        double dy = b.Y - a.Y;
                        double length = dx * dx + dy * dy;
                        double t = length > 0.0 ? ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / length : 0.0;
                        t = Math.Max(0.0, Math.Min(1.0, t));
                        double ex = a.X + t * dx - p.X;
                        double ey = a.Y + t * dy - p.Y;

                        if (ex * ex + ey * ey <= within * within)
                        {
                            return 0;
                        }
                    }
                }

                bool inside = false;

                foreach (int i in _bands[Band(p.Y)] ?? (IEnumerable<int>)Array.Empty<int>())
                {
                    GeoPoint2 a = Points[i];
                    GeoPoint2 b = Points[(i + 1) % Points.Count];

                    if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < a.X + (p.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y))
                    {
                        inside = !inside;
                    }
                }

                return inside ? 1 : -1;
            }

            // Whether a box lies inside the outline with all the outline's chords further from it than they stray and the
            // tolerance.
            internal bool Holds(GeoPoint2 low, GeoPoint2 high, double tolerance)
            {
                double within = tolerance + Stray;
                double x0 = low.X - within;
                double y0 = low.Y - within;
                double x1 = high.X + within;
                double y1 = high.Y + within;

                for (int band = Band(y0); band <= Band(y1); band++)
                {
                    foreach (int i in _bands[band] ?? (IEnumerable<int>)Array.Empty<int>())
                    {
                        GeoPoint2 a = Points[i];
                        GeoPoint2 b = Points[(i + 1) % Points.Count];

                        // A chord whose box meets the box is taken to meet it: the hole is then cut and looked at closely.
                        if (
                            Math.Max(a.X, b.X) >= x0
                            && Math.Min(a.X, b.X) <= x1
                            && Math.Max(a.Y, b.Y) >= y0
                            && Math.Min(a.Y, b.Y) <= y1
                        )
                        {
                            return false;
                        }
                    }
                }

                return Side(low, 0.0) > 0;
            }

            // Whether any of this outline lies on a side of another, further from it than both stray and the tolerance.
            internal bool Reaches(Outline other, int side, double tolerance)
            {
                double within = tolerance + Stray + other.Stray;
                var shares = new List<double>();

                for (int i = 0; i < Points.Count; i++)
                {
                    GeoPoint2 a = Points[i];
                    GeoPoint2 b = Points[(i + 1) % Points.Count];
                    shares.Clear();
                    shares.Add(0.0);
                    shares.Add(1.0);
                    other.Crossings(a, b, shares);
                    shares.Sort();

                    // Each piece between two crossings lies on one side: its start and its middle say which, and how far.
                    for (int k = 0; k + 1 < shares.Count; k++)
                    {
                        double middle = 0.5 * (shares[k] + shares[k + 1]);

                        if (
                            other.Side(At(a, b, shares[k]), within) == side
                            || other.Side(At(a, b, middle), within) == side
                        )
                        {
                            return true;
                        }
                    }
                }

                return false;
            }

            private static GeoPoint2 At(GeoPoint2 a, GeoPoint2 b, double s) =>
                new GeoPoint2(a.X + (b.X - a.X) * s, a.Y + (b.Y - a.Y) * s);
        }

        // The box of a loop, no smaller than it: of an arc that of its whole ellipse, of a spline that of its control points.
        private static void Box(
            IReadOnlyList<AcisCurve> chain,
            Func<AcisVec, GeoPoint2> to2,
            out GeoPoint2 low,
            out GeoPoint2 high
        )
        {
            double minX = double.MaxValue;
            double minY = double.MaxValue;
            double maxX = double.MinValue;
            double maxY = double.MinValue;

            void Take(AcisVec p, double reach)
            {
                GeoPoint2 q = to2(p);
                minX = Math.Min(minX, q.X - reach);
                minY = Math.Min(minY, q.Y - reach);
                maxX = Math.Max(maxX, q.X + reach);
                maxY = Math.Max(maxY, q.Y + reach);
            }

            foreach (AcisCurve curve in chain)
            {
                if (curve.IsConic)
                {
                    Take(curve.Center, curve.Major.Length * Math.Max(1.0, curve.Ratio));
                    continue;
                }

                foreach (AcisVec p in PointsOf(curve))
                {
                    Take(p, 0.0);
                }
            }

            low = new GeoPoint2(minX, minY);
            high = new GeoPoint2(maxX, maxY);
        }

        // Refuses a hole that goes outside the outer loop, and two holes that cover some of the same; the loops are the holes
        // in their order and then the outer one.
        private static void CheckHoles(List<AcisLoop> loops, AcisVec normal, double tolerance)
        {
            if (loops.Count < 2)
            {
                return;
            }

            AcisLoop outer = loops[loops.Count - 1];
            AcisVec origin = outer.Curves[0].Start;
            AcisVec x = ArbitraryX(normal);
            AcisVec y = normal.Cross(x);
            GeoPoint2 To2(AcisVec p) => new GeoPoint2((p - origin).Dot(x), (p - origin).Dot(y));
            double sagitta = 0.25 * tolerance;
            List<AcisCurve> curves = loops.SelectMany(l => l.Curves).ToList();

            // Very large curves are cut fine only where they come near one another, as the loops' own check cuts them.
            List<double>[] coarse = AcisFlat.Adaptive(curves, c => AcisFlat.Grid(curves[c], sagitta), To2, sagitta);
            int number = curves.Count - outer.Curves.Count;
            var around = new Outline(outer.Curves, To2, sagitta, coarse, ref number);
            var holes = new Outline[loops.Count - 1];
            var lows = new GeoPoint2[holes.Length];
            var highs = new GeoPoint2[holes.Length];
            var starts = new int[holes.Length];
            number = 0;

            // A hole is cut into chords only where its box does not already answer: far from the outer loop's sides and from
            // the other holes, as most are.
            Outline Cut(int i)
            {
                int at = starts[i];
                return holes[i] ?? (holes[i] = new Outline(loops[i].Curves, To2, sagitta, coarse, ref at));
            }

            for (int i = 0; i < holes.Length; i++)
            {
                starts[i] = number;
                number += loops[i].Curves.Count;
                Box(loops[i].Curves, To2, out lows[i], out highs[i]);

                if (!around.Holds(lows[i], highs[i], tolerance) && Cut(i).Reaches(around, -1, tolerance))
                {
                    throw new ArgumentException(
                        "Hole "
                            + (i + 1).ToString(CultureInfo.InvariantCulture)
                            + " does not lie inside the outer loop.",
                        "holes"
                    );
                }
            }

            // By where their boxes start, so that only holes whose boxes meet are tried.
            var order = new int[holes.Length];

            for (int i = 0; i < order.Length; i++)
            {
                order[i] = i;
            }

            Array.Sort(order, (a, b) => lows[a].X != lows[b].X ? lows[a].X.CompareTo(lows[b].X) : a - b);

            for (int a = 0; a < order.Length; a++)
            {
                int i = order[a];

                for (int b = a + 1; b < order.Length && lows[order[b]].X < highs[i].X - tolerance; b++)
                {
                    int j = order[b];

                    if (lows[j].Y >= highs[i].Y - tolerance || lows[i].Y >= highs[j].Y - tolerance)
                    {
                        continue;
                    }

                    Outline one = Cut(i);
                    Outline two = Cut(j);

                    // One goes inside the other, or one of them goes nowhere outside it, as a hole given twice does.
                    if (
                        one.Reaches(two, 1, tolerance)
                        || two.Reaches(one, 1, tolerance)
                        || !one.Reaches(two, -1, tolerance)
                        || !two.Reaches(one, -1, tolerance)
                    )
                    {
                        int first = Math.Min(i, j) + 1;
                        int second = Math.Max(i, j) + 1;
                        throw new ArgumentException(
                            "Holes "
                                + first.ToString(CultureInfo.InvariantCulture)
                                + " and "
                                + second.ToString(CultureInfo.InvariantCulture)
                                + " overlap.",
                            "holes"
                        );
                    }
                }
            }
        }
    }
}
