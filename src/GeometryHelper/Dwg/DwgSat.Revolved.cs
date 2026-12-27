using System;
using System.Collections.Generic;

namespace GeometryHelper.Dwg
{
    // A spline turned about an axis (rotsur), which ACIS 4.00 holds as the curve, the axis and the bounds, and ASM as these
    // and the exact spline surface they make. Going up the surface is built as AutoCAD 2021 builds it: the profile along u,
    // and along v a rational quadratic of equal arcs of at most a quarter turn each.
    internal static partial class DwgSat
    {
        /// <summary>The surface <c>rotsur</c> of ACIS 4.00: the curve, a point of the axis and its direction, the four bounds and the six lists.</summary>
        private const string Acis4Turn = "/ CURVE / P V / I I I I / A / A / A / A / A / A";

        /// <summary>A curve as a surface takes it along u or v: degree, closure, distinct knots, points and weights (null where all are one).</summary>
        private sealed class Profile
        {
            public int Degree;
            public int Closure;
            public readonly List<double> Knots = new List<double>();
            public readonly List<long> Counts = new List<long>();
            public readonly List<double[]> Points = new List<double[]>();
            public List<double> Weights;

            /// <summary>The fit tolerance AutoCAD writes of the exact surface: 1e-6, and 1e-8 of an ellipse.</summary>
            public double Fit = 1E-6;
        }

        /// <summary>
        /// Gives each <c>rotsur</c> of a record read of ACIS 4.00 the spline surface ASM holds, in place of its bounds; false
        /// for one whose curve is neither an exact spline nor an ellipse, or is named by reference.
        /// </summary>
        private static bool TurnToSurface(List<Token> record)
        {
            for (int i = 0; i + 1 < record.Count; i++)
            {
                if (record[i].Kind != '{' || record[i + 1].Kind != 'N' || record[i + 1].Text != "rotsur")
                {
                    continue;
                }

                int close = Close(record, i);
                int at = i + 2;

                if (close < 0 || !ProfileAt(record, at, out Profile profile, out int axis))
                {
                    return false;
                }

                int bounds = axis + 2;

                // Four bounds, each set: those of u come from the curve, those of v are the angles turned.
                if (
                    record[axis].Kind != 'P'
                    || record[axis + 1].Kind != 'V'
                    || bounds + 8 >= close
                    || record[bounds + 4].Kind != 'b'
                    || record[bounds + 5].Kind != 'd'
                    || record[bounds + 6].Kind != 'b'
                    || record[bounds + 7].Kind != 'd'
                )
                {
                    return false;
                }

                double from = record[bounds + 5].Real;
                double to = record[bounds + 7].Real;

                if (!(to > from) || !(to - from <= 2.0 * Math.PI + 1E-9))
                {
                    return false;
                }

                List<Token> surface = Turned(profile, record[axis].Triple, record[axis + 1].Triple, from, to);

                if (surface == null)
                {
                    return false;
                }

                record.RemoveRange(bounds, 8);
                record.InsertRange(bounds, surface);
            }

            return true;
        }

        // The curve that begins at a token, and where what follows it begins.
        private static bool ProfileAt(List<Token> record, int at, out Profile profile, out int after)
        {
            profile = null;
            after = 0;

            if (at + 8 >= record.Count || record[at].Kind != 'N')
            {
                return false;
            }

            if (record[at].Text == "ellipse")
            {
                // The center, the normal, the major axis, the ratio and the two angles, both set.
                if (
                    record[at + 1].Kind != 'P'
                    || record[at + 4].Kind != 'd'
                    || record[at + 5].Kind != 'b'
                    || record[at + 6].Kind != 'd'
                    || record[at + 7].Kind != 'b'
                    || record[at + 8].Kind != 'd'
                )
                {
                    return false;
                }

                double[] normal = record[at + 2].Triple;
                double[] major = record[at + 3].Triple;
                double ratio = record[at + 4].Real;
                double[] minor = Times(Cross(normal, major), ratio);
                double from = record[at + 6].Real;
                double to = record[at + 8].Real;

                if (!(to > from) || !(to - from <= 2.0 * Math.PI + 1E-9))
                {
                    return false;
                }

                profile = Arcs(record[at + 1].Triple, major, minor, from, to);
                after = at + 9;
                return true;
            }

            if (record[at].Text != "intcurve" || record[at + 1].Kind != 'b' || record[at + 2].Kind != '{')
            {
                return false;
            }

            int close = Close(record, at + 2);
            int spline = at + 5;

            if (close < 0 || record[at + 3].Text != "exactcur" || record[spline].Kind != 'N')
            {
                return false;
            }

            bool rational = record[spline].Text == "nurbs";
            var read = new Profile
            {
                Degree = (int)record[spline + 1].Whole,
                Closure = (int)record[spline + 2].Whole,
                Weights = rational ? new List<double>() : null,
            };
            long knots = record[spline + 3].Whole;
            int next = spline + 4;
            long sum = 0;

            if (knots < 2 || knots > (close - next) / 2)
            {
                return false;
            }

            for (int i = 0; i < knots; i++, next += 2)
            {
                read.Knots.Add(record[next].Real);
                read.Counts.Add(record[next + 1].Whole);
                sum += record[next + 1].Whole;
            }

            int size = rational ? 4 : 3;
            long points = sum - read.Degree + 1;

            if (points < 2 || points > (close - next) / size)
            {
                return false;
            }

            for (int i = 0; i < points; i++, next += size)
            {
                read.Points.Add(new[] { record[next].Real, record[next + 1].Real, record[next + 2].Real });
                read.Weights?.Add(record[next + 3].Real);
            }

            // A curve taken backwards: its knots negated, everything in the other order.
            if (record[at + 1].Whole != 0)
            {
                read.Knots.Reverse();
                read.Counts.Reverse();
                read.Points.Reverse();
                read.Weights?.Reverse();

                for (int i = 0; i < read.Knots.Count; i++)
                {
                    read.Knots[i] = -read.Knots[i];
                }
            }

            profile = read;

            // The bounds of the curve follow its sense and braces.
            after = Bounds(record, close + 1, 2);
            return true;
        }

        // An arc of an ellipse as a rational quadratic, of equal pieces of a quarter turn at most.
        private static Profile Arcs(double[] center, double[] major, double[] minor, double from, double to)
        {
            int pieces = Math.Max(1, (int)Math.Ceiling((to - from) / (Math.PI / 2.0) - 1E-9));
            double step = (to - from) / pieces;
            var arc = new Profile
            {
                Fit = 1E-8,
                Degree = 2,
                Closure = 0,
                Weights = new List<double>(),
            };

            for (int i = 0; i <= pieces; i++)
            {
                arc.Knots.Add(i == pieces ? to : from + i * step);
                arc.Counts.Add(2);
            }

            for (int j = 0; j <= 2 * pieces; j++)
            {
                double angle = from + j * step / 2.0;
                double weight = j % 2 == 0 ? 1.0 : Math.Cos(step / 2.0);
                double[] spoke = Plus(Times(major, Math.Cos(angle)), Times(minor, Math.Sin(angle)));
                arc.Points.Add(Plus(center, Times(spoke, 1.0 / weight)));
                arc.Weights.Add(weight);
            }

            return arc;
        }

        // The exact spline surface of a profile turned about an axis, from one angle to another, as the values of SAB; null
        // where the axis has no direction.
        private static List<Token> Turned(Profile profile, double[] root, double[] direction, double from, double to)
        {
            double length = Math.Sqrt(Dot(direction, direction));

            if (!(length > 0.0) || double.IsInfinity(length))
            {
                return null;
            }

            double[] axis = Times(direction, 1.0 / length);
            bool full = Math.Abs(to - from - 2.0 * Math.PI) < 1E-9;
            int pieces = Math.Max(1, (int)Math.Ceiling((to - from) / (Math.PI / 2.0) - 1E-9));
            double step = (to - from) / pieces;

            bool OnAxis(double[] point)
            {
                double[] spoke = Minus(point, root);
                return Near(spoke, Times(axis, Dot(spoke, axis)));
            }

            // 1 where the first point of the profile is on the axis (the surface comes to a point there), 2 where the last is.
            int singular =
                (OnAxis(profile.Points[0]) ? 1 : 0) + (OnAxis(profile.Points[profile.Points.Count - 1]) ? 2 : 0);

            Token Whole(long value) => new Token { Kind = 'i', Whole = value };
            Token Word(long value) => new Token { Kind = 'e', Whole = value };
            Token Real(double value) => new Token { Kind = 'd', Real = value == 0.0 ? 0.0 : value };

            var surface = new List<Token>
            {
                Word(0),
                new Token { Kind = 'N', Text = "nurbs" },
                Whole(profile.Degree),
                Whole(2),
                new Token { Kind = 'N', Text = profile.Weights == null ? "v" : "both" },
                Word(profile.Closure),
                Word(full ? 2 : 0),
                Word(singular),
                Word(0),
                Whole(profile.Knots.Count),
                Whole(pieces + 1),
            };

            for (int i = 0; i < profile.Knots.Count; i++)
            {
                surface.Add(Real(profile.Knots[i]));
                surface.Add(Whole(profile.Counts[i]));
            }

            for (int i = 0; i <= pieces; i++)
            {
                surface.Add(Real(i == pieces ? to : from + i * step));
                surface.Add(Whole(2));
            }

            for (int j = 0; j <= 2 * pieces; j++)
            {
                double angle = from + j * step / 2.0;
                double weight = j % 2 == 0 ? 1.0 : Math.Cos(step / 2.0);

                for (int i = 0; i < profile.Points.Count; i++)
                {
                    double[] spoke = Minus(profile.Points[i], root);
                    double[] along = Times(axis, Dot(spoke, axis));
                    double[] out_ = Minus(spoke, along);
                    double[] turned = Plus(Times(out_, Math.Cos(angle)), Times(Cross(axis, out_), Math.Sin(angle)));
                    double[] point = Plus(Plus(root, along), Times(turned, 1.0 / weight));
                    surface.Add(Real(point[0]));
                    surface.Add(Real(point[1]));
                    surface.Add(Real(point[2]));
                    surface.Add(Real(weight * (profile.Weights?[i] ?? 1.0)));
                }
            }

            surface.Add(Real(profile.Fit));
            return surface;
        }

        /// <summary>
        /// Turns each <c>rotsur</c> and <c>sumsur</c> of a record that holds its spline surface into the form of ACIS 4.00: the
        /// bounds of the surface's knots and its lists in place of the surface; false where it is not laid out so.
        /// </summary>
        private static bool SurfaceToBounds(List<Token> record)
        {
            for (int i = 0; i + 1 < record.Count; i++)
            {
                if (
                    record[i].Kind != '{'
                    || record[i + 1].Kind != 'N'
                    || (record[i + 1].Text != "rotsur" && record[i + 1].Text != "sumsur")
                )
                {
                    continue;
                }

                int close = Close(record, i);
                int depth = 0;
                int surface = -1;

                // The spline of the surface is the one between the subtype's own braces, not one of its curves.
                for (int at = i; at < close && surface < 0; at++)
                {
                    depth +=
                        record[at].Kind == '{' ? 1
                        : record[at].Kind == '}' ? -1
                        : 0;

                    if (
                        depth == 1
                        && record[at].Kind == 'N'
                        && (record[at].Text == "nubs" || record[at].Text == "nurbs")
                    )
                    {
                        surface = at;
                    }
                }

                // One made of the sum of a cylinder is held as ACIS 4.00 has it already. A turned surface that holds no spline
                // is given its bounds and lists alone: the word for none before them and the closures after them go.
                if (surface < 0)
                {
                    if (record[i + 1].Text == "rotsur")
                    {
                        DropClosures(record, i, close);
                    }

                    continue;
                }

                if (
                    record[surface - 1].Kind != 'e'
                    || !KnotBounds(record, surface, out List<Token> bounds, out int lists)
                )
                {
                    return false;
                }

                int end = lists;

                for (int list = 0; list < 6; list++)
                {
                    if (end >= close || record[end].Kind != 'i')
                    {
                        return false;
                    }

                    end += 1 + (int)record[end].Whole;
                }

                bounds.AddRange(record.GetRange(lists, end - lists));
                record.RemoveRange(surface - 1, close - surface + 1);
                record.InsertRange(surface - 1, bounds);
            }

            return true;
        }

        /// <summary>
        /// Takes out of a turned surface with no spline, between <paramref name="open"/> and <paramref name="close"/>, the
        /// word for none (2) and the four closures after its four bounds, and the flag that ends it, which ACIS 4.00 has not.
        /// </summary>
        private static void DropClosures(List<Token> record, int open, int close)
        {
            for (int at = open + 2; at + 1 < close; at++)
            {
                if (record[at].Kind != 'e' || record[at].Whole != 2 || record[at + 1].Kind != 'b')
                {
                    continue;
                }

                int end = at + 1;

                for (int bound = 0; bound < 4 && end < close && record[end].Kind == 'b'; bound++)
                {
                    end += record[end].Whole != 0 ? 2 : 1;
                }

                if (end + 4 < close && record.GetRange(end, 4).TrueForAll(t => t.Kind == 'e'))
                {
                    if (record[close - 1].Kind == 'b')
                    {
                        record.RemoveAt(close - 1);
                    }

                    record.RemoveRange(end, 4);
                    record.RemoveAt(at);
                }

                return;
            }
        }

        private static double[] Plus(double[] a, double[] b) => new[] { a[0] + b[0], a[1] + b[1], a[2] + b[2] };

        private static double[] Times(double[] a, double by) => new[] { a[0] * by, a[1] * by, a[2] * by };

        private static double[] Cross(double[] a, double[] b) =>
            new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };
    }
}
