using System;
using System.Collections.Generic;
using GeometryHelper.Geometry;
using GeometryHelper.Internal;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// Where a spline comes to within the tolerance of where it has been, for <see cref="DxfSpline.GetSelfIntersections"/> and
    /// the check of a region's loops.
    /// </summary>
    /// <remarks>
    /// Each span is halved, as a Bezier curve, until its control polygon turns by less than a quarter turn, which such a curve
    /// cannot cross itself in. Two pieces are looked at where their boxes are within the tolerance and the spline turns by more
    /// than 149 degrees from the start of the one to the end of the other (with less, two places within the tolerance have
    /// nothing two tolerances away between them), so a piece is not tried against its neighbours
    /// where the spline runs on smoothly; they are halved until straight within a quarter of the tolerance, and the nearest
    /// places of the two are then found on the spline itself by Newton's steps. A place found is given where no step along
    /// either side comes nearer, and where the spline leaves it by more than two tolerances in between: the two sides of a
    /// corner come together at the corner alone, and are not given.
    /// </remarks>
    internal sealed class DxfSplineSelf
    {
        private const int Deepest = 40;
        private const int MostPairs = 4000000;

        private readonly DxfNurbs _nurbs;
        private readonly double _tolerance;
        private readonly bool _closed;
        private readonly double _turns;
        private readonly List<(double S, double T, GeoPoint3 At)> _found = new List<(double, double, GeoPoint3)>();
        private int _tried;

        // From a place of the spline to the same place less its first control point, as the parts have it.
        private readonly GeoVector3 _back;

        // A part of a span as a Bezier curve in homogeneous form, less the spline's first control point.
        private sealed class Part
        {
            internal double[][] Points;
            internal double T0;
            internal double T1;

            // The knots of the span it is a part of.
            internal double From;
            internal double To;

            // How far the spline has turned before it, and how far it turns itself.
            internal double Before;
            internal double Turn;

            internal readonly double[] Low = new double[3];
            internal readonly double[] High = new double[3];
        }

        private DxfSplineSelf(DxfNurbs nurbs, IReadOnlyList<double> knots, double tolerance)
        {
            _nurbs = nurbs;
            _tolerance = tolerance;
            GeoPoint3 origin = nurbs.Origin;
            _back = new GeoVector3(-origin.X, -origin.Y, -origin.Z);
            _closed = nurbs.PointAt(nurbs.Start).DistanceTo(nurbs.PointAt(nurbs.End)) <= tolerance;
            var parts = new List<Part>();
            double last = nurbs.Start;

            for (int i = 0; i < knots.Count; i++)
            {
                double knot = Math.Min(knots[i], nurbs.End);

                if (knot > last)
                {
                    Cut(Make(nurbs.Bezier(last, knot), last, knot, last, knot), 0, parts);
                    last = knot;
                }
            }

            // The turning along the whole spline: each part's own, and the corner between it and the next.
            double turned = 0.0;
            GeoVector3? way = null;
            GeoVector3? first = null;

            foreach (Part part in parts)
            {
                Ends(part.Points, out GeoVector3? starts, out GeoVector3? ends);

                if (starts.HasValue)
                {
                    turned += way.HasValue ? Angle(way.Value, starts.Value) : 0.0;
                    first = first ?? starts;
                    way = ends;
                }

                part.Before = turned;
                turned += part.Turn;
            }

            _turns = turned + (_closed && way.HasValue ? Angle(way.Value, first.Value) : 0.0);
            Search(parts);
        }

        /// <summary>
        /// The places where a spline meets itself, with the parameters of the two passes, the first below the second, in order
        /// of the first.
        /// </summary>
        internal static List<(double S, double T, GeoPoint3 At)> Find(
            DxfNurbs nurbs,
            IReadOnlyList<double> knots,
            double tolerance
        )
        {
            List<(double S, double T, GeoPoint3 At)> found = new DxfSplineSelf(nurbs, knots, tolerance)._found;
            found.Sort((a, b) => a.S != b.S ? a.S.CompareTo(b.S) : a.T.CompareTo(b.T));
            var kept = new List<(double S, double T, GeoPoint3 At)>();

            foreach ((double S, double T, GeoPoint3 At) place in found)
            {
                if (!kept.Exists(k => k.At.DistanceTo(place.At) <= 2.0 * tolerance))
                {
                    kept.Add(place);
                }
            }

            return kept;
        }

        private static Part Make(double[][] points, double t0, double t1, double from, double to)
        {
            var part = new Part
            {
                Points = points,
                T0 = t0,
                T1 = t1,
                From = from,
                To = to,
            };

            for (int k = 0; k < 3; k++)
            {
                double low = double.MaxValue;
                double high = double.MinValue;

                foreach (double[] p in points)
                {
                    double v = p[k] / p[3];
                    low = Math.Min(low, v);
                    high = Math.Max(high, v);
                }

                part.Low[k] = low;
                part.High[k] = high;
            }

            part.Turn = Turning(points);
            return part;
        }

        private static GeoVector3 Edge(double[] a, double[] b) =>
            new GeoVector3(b[0] / b[3] - a[0] / a[3], b[1] / b[3] - a[1] / a[3], b[2] / b[3] - a[2] / a[3]);

        private static double Angle(GeoVector3 a, GeoVector3 b) =>
            Math.Atan2(a.CrossProduct(b).Length, a.DotProduct(b));

        private static double Turning(double[][] points)
        {
            double turn = 0.0;
            GeoVector3 before = default;
            bool some = false;

            for (int i = 0; i + 1 < points.Length; i++)
            {
                GeoVector3 edge = Edge(points[i], points[i + 1]);

                if (edge.Length > 0.0)
                {
                    turn += some ? Angle(before, edge) : 0.0;
                    before = edge;
                    some = true;
                }
            }

            return turn;
        }

        private static void Ends(double[][] points, out GeoVector3? first, out GeoVector3? last)
        {
            first = null;
            last = null;

            for (int i = 0; i + 1 < points.Length; i++)
            {
                GeoVector3 edge = Edge(points[i], points[i + 1]);

                if (edge.Length > 0.0)
                {
                    first = first ?? edge;
                    last = edge;
                }
            }
        }

        private static void Halve(Part part, out Part first, out Part second)
        {
            int n = part.Points.Length;
            var left = new double[n][];
            var right = new double[n][];
            var row = (double[][])part.Points.Clone();

            for (int r = 0; r < n; r++)
            {
                left[r] = row[0];
                right[n - 1 - r] = row[n - 1 - r];

                for (int i = 0; i + 1 < n - r; i++)
                {
                    var p = new double[4];

                    for (int k = 0; k < 4; k++)
                    {
                        p[k] = 0.5 * (row[i][k] + row[i + 1][k]);
                    }

                    row[i] = p;
                }
            }

            double middle = 0.5 * (part.T0 + part.T1);
            first = Make(left, part.T0, middle, part.From, part.To);
            second = Make(right, middle, part.T1, part.From, part.To);
            first.Before = part.Before;
            second.Before = part.Before + first.Turn;
        }

        private static void Cut(Part part, int depth, List<Part> parts)
        {
            if (part.Turn < 0.5 * Math.PI || depth >= 30)
            {
                parts.Add(part);
                return;
            }

            Halve(part, out Part first, out Part second);
            Cut(first, depth + 1, parts);
            Cut(second, depth + 1, parts);
        }

        private bool Apart(Part a, Part b)
        {
            for (int k = 0; k < 3; k++)
            {
                if (a.Low[k] - b.High[k] > _tolerance || b.Low[k] - a.High[k] > _tolerance)
                {
                    return true;
                }
            }

            return false;
        }

        // Whether the spline turns too little between two parts, the first before the second, for them to meet.
        private bool Straight(Part a, Part b)
        {
            double between = b.Before + b.Turn - a.Before;

            if (_closed)
            {
                between = Math.Min(between, _turns - b.Before + a.Before + a.Turn);
            }

            // Two places within the tolerance with the spline two tolerances away between them: it turns by 150 degrees.
            return between <= 2.6;
        }

        private void Search(List<Part> parts)
        {
            int n = parts.Count;
            int along = 0;
            long fewest = long.MaxValue;

            for (int axis = 0; axis < 3; axis++)
            {
                var lows = new double[n];
                var highs = new double[n];

                for (int i = 0; i < n; i++)
                {
                    lows[i] = parts[i].Low[axis];
                    highs[i] = parts[i].High[axis] + _tolerance;
                }

                Array.Sort(lows);
                long pairs = Sweeps.Tried(lows, highs);

                if (pairs < fewest)
                {
                    fewest = pairs;
                    along = axis;
                }
            }

            var order = new int[n];

            for (int i = 0; i < n; i++)
            {
                order[i] = i;
            }

            Array.Sort(order, (a, b) =>
                parts[a].Low[along] != parts[b].Low[along] ? parts[a].Low[along].CompareTo(parts[b].Low[along]) : a - b
            );

            for (int a = 0; a < n; a++)
            {
                Part one = parts[order[a]];
                double reach = one.High[along] + _tolerance;

                for (int b = a + 1; b < n && parts[order[b]].Low[along] <= reach; b++)
                {
                    Part two = parts[order[b]];

                    if (order[a] < order[b])
                    {
                        Meet(one, two, 0);
                    }
                    else
                    {
                        Meet(two, one, 0);
                    }
                }
            }
        }

        // Whether two parts that follow one another lie on two sides of a plane through the point they share, and so meet
        // there alone: the two strokes of a sharp turn, which would be halved down to the point.
        private static bool Hinged(Part a, Part b)
        {
            if (a.T1 != b.T0)
            {
                return false;
            }

            GeoPoint3 joint = Point(b.Points[0]);
            GeoVector3 back = joint.GetVectorTo(Point(a.Points[0]));
            GeoVector3 on = joint.GetVectorTo(Point(b.Points[b.Points.Length - 1]));

            if (!(back.Length > 0.0) || !(on.Length > 0.0))
            {
                return false;
            }

            GeoVector3 across = back.Multiply(1.0 / back.Length) - on.Multiply(1.0 / on.Length);

            for (int i = 0; i + 1 < a.Points.Length; i++)
            {
                if (!(joint.GetVectorTo(Point(a.Points[i])).DotProduct(across) > 0.0))
                {
                    return false;
                }
            }

            for (int i = 1; i < b.Points.Length; i++)
            {
                if (!(joint.GetVectorTo(Point(b.Points[i])).DotProduct(across) < 0.0))
                {
                    return false;
                }
            }

            return true;
        }

        // Whether all of one part lies to a side of all of another, seen square to the other's chord: strokes that run side by
        // side have boxes that overlap all the way, and are told apart here without being halved.
        private bool Aside(Part a, Part b)
        {
            GeoPoint3 start = Point(a.Points[0]);
            GeoVector3 chord = start.GetVectorTo(Point(a.Points[a.Points.Length - 1]));
            GeoVector3 toward = start.GetVectorTo(Point(b.Points[b.Points.Length / 2]));
            double squared = chord.DotProduct(chord);

            if (!(squared > 0.0))
            {
                return false;
            }

            GeoVector3 across = toward.CrossProduct(chord).CrossProduct(chord).Multiply(-1.0 / squared);
            double length = across.Length;

            if (!(length > _tolerance))
            {
                return false;
            }

            double reach = double.MinValue;

            foreach (double[] p in a.Points)
            {
                reach = Math.Max(reach, start.GetVectorTo(Point(p)).DotProduct(across) / length);
            }

            foreach (double[] p in b.Points)
            {
                if (!(start.GetVectorTo(Point(p)).DotProduct(across) / length > reach + _tolerance))
                {
                    return false;
                }
            }

            return true;
        }

        // How far the control points stand off the chord of a part, and so the curve no further.
        private static double Off(Part part, out GeoPoint3 a, out GeoPoint3 b)
        {
            a = Point(part.Points[0]);
            b = Point(part.Points[part.Points.Length - 1]);
            double off = 0.0;

            for (int i = 1; i + 1 < part.Points.Length; i++)
            {
                GeoPoint3 p = Point(part.Points[i]);
                off = Math.Max(off, p.DistanceTo(Along(a, b, Share(p, a, b))));
            }

            return off;
        }

        private static GeoPoint3 Point(double[] p) => new GeoPoint3(p[0] / p[3], p[1] / p[3], p[2] / p[3]);

        private static double Share(GeoPoint3 p, GeoPoint3 a, GeoPoint3 b)
        {
            GeoVector3 side = a.GetVectorTo(b);
            double squared = side.DotProduct(side);
            return squared > 0.0 ? Math.Max(0.0, Math.Min(1.0, a.GetVectorTo(p).DotProduct(side) / squared)) : 0.0;
        }

        private static GeoPoint3 Along(GeoPoint3 a, GeoPoint3 b, double share) =>
            a.Add(a.GetVectorTo(b).Multiply(share));

        private void Meet(Part a, Part b, int depth)
        {
            if (Apart(a, b) || Straight(a, b) || Hinged(a, b) || Aside(a, b) || Aside(b, a) || ++_tried > MostPairs)
            {
                return;
            }

            double offA = Off(a, out GeoPoint3 a0, out GeoPoint3 a1);
            double offB = Off(b, out GeoPoint3 b0, out GeoPoint3 b1);
            double flat = 0.25 * _tolerance;

            if ((offA <= flat && offB <= flat) || depth >= Deepest)
            {
                Chords(a0, a1, b0, b1, a.T1 == b.T0, out double s, out double t);

                GeoPoint3 near = Along(a0, a1, s);

                // A place already given is not looked for again from the parts beside it.
                if (
                    near.DistanceTo(Along(b0, b1, t)) <= _tolerance + offA + offB
                    && !_found.Exists(f => f.At.Add(_back).DistanceTo(near) <= _tolerance)
                )
                {
                    Refine(a, b, a.T0 + (a.T1 - a.T0) * s, b.T0 + (b.T1 - b.T0) * t);
                }

                return;
            }

            // The one that bends further is halved.
            if (offA >= offB)
            {
                Halve(a, out Part first, out Part second);
                Meet(first, b, depth + 1);
                Meet(second, b, depth + 1);
            }
            else
            {
                Halve(b, out Part first, out Part second);
                Meet(a, first, depth + 1);
                Meet(a, second, depth + 1);
            }
        }

        // The shares of two segments where they are nearest: an end of one and its foot on the other, or where their lines
        // pass each other, inside both. Of two that follow one another the point they share is left out: it is no meeting, and
        // where one runs straight back along the other it would be taken before the places they do share.
        private static void Chords(
            GeoPoint3 a0,
            GeoPoint3 a1,
            GeoPoint3 b0,
            GeoPoint3 b1,
            bool joined,
            out double s,
            out double t
        )
        {
            double best = double.MaxValue;
            double bestS = 0.0;
            double bestT = 0.0;

            void Try(double u, double v)
            {
                double apart = Along(a0, a1, u).DistanceTo(Along(b0, b1, v));

                if (apart < best && !(joined && u >= 1.0 && v <= 0.0))
                {
                    best = apart;
                    bestS = u;
                    bestT = v;
                }
            }

            Try(0.0, Share(a0, b0, b1));
            Try(1.0, Share(a1, b0, b1));
            Try(Share(b0, a0, a1), 0.0);
            Try(Share(b1, a0, a1), 1.0);
            GeoVector3 d = a0.GetVectorTo(a1);
            GeoVector3 e = b0.GetVectorTo(b1);
            GeoVector3 w = b0.GetVectorTo(a0);
            double dd = d.DotProduct(d);
            double de = d.DotProduct(e);
            double ee = e.DotProduct(e);
            double det = dd * ee - de * de;

            if (det > 1E-18 * dd * ee)
            {
                double u = (de * e.DotProduct(w) - ee * d.DotProduct(w)) / det;
                double v = (dd * e.DotProduct(w) - de * d.DotProduct(w)) / det;

                if (u >= 0.0 && u <= 1.0 && v >= 0.0 && v <= 1.0)
                {
                    Try(u, v);
                }
            }

            s = bestS;
            t = bestT;
        }

        // The point and derivatives at a parameter of a span, at its end as the spline arrives there.
        private void At(double t, double to, out GeoPoint3 point, out GeoVector3 first, out GeoVector3 second)
        {
            if (t >= to)
            {
                _nurbs.EvaluateArriving(t, out point, out first, out second);
            }
            else
            {
                _nurbs.Evaluate(t, out point, out first, out second);
            }
        }

        // Newton's steps to the nearest places of the two spans, each step taken only where it comes nearer.
        private void Refine(Part a, Part b, double s, double t)
        {
            for (int i = 0; i < 60; i++)
            {
                At(s, a.To, out GeoPoint3 p, out GeoVector3 u, out GeoVector3 uu);
                At(t, b.To, out GeoPoint3 q, out GeoVector3 v, out GeoVector3 vv);
                GeoVector3 d = q.GetVectorTo(p);
                double gs = d.DotProduct(u);
                double gt = -d.DotProduct(v);
                double hss = u.DotProduct(u) + d.DotProduct(uu);
                double htt = v.DotProduct(v) - d.DotProduct(vv);
                double hst = -u.DotProduct(v);

                if (!(hss > 0.0 && hss * htt - hst * hst > 1E-12 * hss * htt))
                {
                    double damp = 1E-9 * (u.DotProduct(u) + v.DotProduct(v));
                    hss = u.DotProduct(u) + damp;
                    htt = v.DotProduct(v) + damp;
                }

                double det = hss * htt - hst * hst;

                if (!(det > 0.0))
                {
                    break;
                }

                // A parameter at an end of its span that the slope pushes out stays there, and the other moves alone.
                bool holdS = (s <= a.From && gs > 0.0) || (s >= a.To && gs < 0.0);
                bool holdT = (t <= b.From && gt > 0.0) || (t >= b.To && gt < 0.0);
                double ds =
                    holdS ? 0.0
                    : holdT ? -gs / hss
                    : -(gs * htt - gt * hst) / det;
                double dt =
                    holdT ? 0.0
                    : holdS ? -gt / htt
                    : -(hss * gt - hst * gs) / det;
                double value = d.DotProduct(d);
                bool moved = false;

                for (int half = 0; half < 30 && !moved; half++, ds *= 0.5, dt *= 0.5)
                {
                    double ns = Math.Max(a.From, Math.Min(a.To, s + ds));
                    double nt = Math.Max(b.From, Math.Min(b.To, t + dt));
                    GeoVector3 next = _nurbs.PointAt(nt).GetVectorTo(_nurbs.PointAt(ns));

                    if (next.DotProduct(next) < value)
                    {
                        moved = Math.Abs(ns - s) * u.Length + Math.Abs(nt - t) * v.Length > 1E-6 * _tolerance;
                        s = ns;
                        t = nt;
                        break;
                    }
                }

                if (!moved)
                {
                    break;
                }
            }

            double first = Math.Min(s, t);
            double last = Math.Max(s, t);
            GeoPoint3 at = _nurbs.PointAt(first);
            GeoPoint3 other = _nurbs.PointAt(last);

            if (at.DistanceTo(other) <= _tolerance && Leaves(first, last) && Nearest(first, last))
            {
                _found.Add((first, last, Along(at, other, 0.5)));
            }
        }

        // Whether the spline goes away from a place between two passes of it, either way round where it is closed.
        private bool Leaves(double s, double t)
        {
            GeoPoint3 at = _nurbs.PointAt(s);
            bool Away(double from, double length)
            {
                for (int i = 1; i < 32; i++)
                {
                    double u = from + length * i / 32.0;
                    u = u > _nurbs.End ? u - (_nurbs.End - _nurbs.Start) : u;

                    if (_nurbs.PointAt(u).DistanceTo(at) > 2.0 * _tolerance)
                    {
                        return true;
                    }
                }

                return false;
            }

            return t > s && Away(s, t - s) && (!_closed || Away(t, _nurbs.End - _nurbs.Start - (t - s)));
        }

        // Whether two places are as near as any a step along the spline from them: a crossing is, the two sides of a corner
        // short of the corner are not.
        private bool Nearest(double s, double t)
        {
            GeoPoint3 p = _nurbs.PointAt(s);
            GeoPoint3 q = _nurbs.PointAt(t);
            double apart = p.DistanceTo(q);

            if (apart <= 0.01 * _tolerance)
            {
                return true;
            }

            GeoVector3 d = q.GetVectorTo(p);

            bool Settled(double u, double sign)
            {
                // The slope of the distance towards each side of the parameter the spline has.
                if (u > _nurbs.Start)
                {
                    _nurbs.EvaluateArriving(u, out _, out GeoVector3 back, out _);

                    if (sign * d.DotProduct(back) > 1E-3 * apart * back.Length)
                    {
                        return false;
                    }
                }

                if (u < _nurbs.End)
                {
                    _nurbs.Evaluate(u, out _, out GeoVector3 on, out _);

                    if (sign * d.DotProduct(on) < -1E-3 * apart * on.Length)
                    {
                        return false;
                    }
                }

                return true;
            }

            return Settled(s, 1.0) && Settled(t, -1.0);
        }
    }
}
