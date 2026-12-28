using System;
using System.Collections.Generic;
using GeometryHelper.Core;
using GeometryHelper.Geometry;
using GeometryHelper.Internal;

namespace GeometryHelper.Dxf
{
    // Where the chords alone lose what two bodies share. A chord strays from its curve by a quarter of the point tolerance, so
    // two circles that overlap by twice the tolerance overlap by little more than the tolerance as polygons, and the booleans,
    // which drop a loop whose area over perimeter is half the tolerance, gave nothing and said nothing; of a circle of radius
    // 5 000 km, whose grid stops at chords that stray 0.005, the chords cross so far from where the curves do that no loop
    // closed. So the meetings of the curves are found on the curves themselves, and where they are needed both outlines are
    // cut there: the two meetings of a thin lens and the middle of each of its sides, or any meeting of coarse chords. Where
    // neither holds, which is every other case, nothing is changed.
    internal static partial class AcisBoolean
    {
        // A lens between two meetings this many point tolerances thick is left to the chords.
        private const double ThinLens = 4.0;

        // Two chords at a meeting that stray together by more than this many point tolerances, more than two fine chords do:
        // the outlines are cut there.
        private const double CoarseStray = 0.75;

        // Curves with more chords near one another than this run along each other rather than cross; where the answer could not
        // be traced back, they are looked at however long they run.
        private const int MostNear = 64;
        private const int MostNearAgain = 4096;

        // Of lines and arcs alone, no lens or corner is thin where every two of them meet at an angle whose sine is this or
        // more, stand this many point tolerances apart where they do not, and keep their meetings and ends as far from one
        // another as the second of these.
        private const double Square = 0.3;
        private const double Clearance = 10.0;
        private const double Spacing = 40.0;

        /// <summary>A meeting of the curves of two bodies: the curves, its parameter on each, and the point.</summary>
        private readonly struct Meeting
        {
            internal Meeting(int a, int b, double s, double t, AcisVec point, double stray)
            {
                A = a;
                B = b;
                S = s;
                T = t;
                Point = point;
                Stray = stray;
            }

            internal int A { get; }

            internal int B { get; }

            internal double S { get; }

            internal double T { get; }

            internal AcisVec Point { get; }

            /// <summary>How far the two chords there stray from their curves together.</summary>
            internal double Stray { get; }
        }

        /// <summary>A point an outline has to be cut at beside its own: where on the curve, and whether two curves meet there.</summary>
        private readonly struct Imprint
        {
            internal Imprint(double parameter, GeoPoint2 point, bool meets)
            {
                Parameter = parameter;
                Point = point;
                Meets = meets;
            }

            internal double Parameter { get; }

            internal GeoPoint2 Point { get; }

            internal bool Meets { get; }
        }

        /// <summary>
        /// The points the outlines have to be cut at beside their own, by the number of the curve; null where the chords serve.
        /// <paramref name="thin"/> says that a lens thinner than the booleans' own measure of a loop is among them; with
        /// <paramref name="every"/>, every meeting is one. <paramref name="coarse"/> says that chords at a meeting stray far.
        /// </summary>
        private static Dictionary<int, List<Imprint>> Imprints(
            Sources sources,
            List<int> owners,
            Frame frame,
            double tolerance,
            bool every,
            out bool thin,
            out bool coarse
        )
        {
            thin = false;
            coarse = false;

            // Where the chords cross tells roughly what is there, at the price of crossing segments: only where that shows
            // something thin, or coarse chords, are the meetings worked out on the curves. Of lines and arcs that meet squarely
            // enough and far enough apart there is nothing thin to look for.
            if (!every)
            {
                if (Clear(sources, owners, frame, tolerance))
                {
                    return null;
                }

                List<Meeting> rough = Meetings(sources, owners, frame, tolerance, MostNear, false, out bool far);

                if (!far && !Thin(sources, rough, frame, tolerance))
                {
                    return null;
                }
            }

            List<Meeting> meetings = Meetings(
                sources,
                owners,
                frame,
                tolerance,
                every ? MostNearAgain : MostNear,
                true,
                out _
            );

            if (meetings.Count == 0)
            {
                return null;
            }

            var extra = new Dictionary<int, List<Imprint>>();

            void Add(int curve, double parameter, AcisVec point, bool meets = false)
            {
                if (!extra.TryGetValue(curve, out List<Imprint> list))
                {
                    extra.Add(curve, list = new List<Imprint>());
                }

                list.Add(new Imprint(parameter, frame.To2(point), meets));
            }

            void Both(Meeting m)
            {
                Add(m.A, m.S, m.Point, true);
                Add(m.B, m.T, m.Point, true);
            }

            foreach (Meeting meeting in meetings)
            {
                coarse |= meeting.Stray > CoarseStray * tolerance;

                if (every || meeting.Stray > CoarseStray * tolerance)
                {
                    Both(meeting);
                }
            }

            foreach (
                (int c, Meeting first, Meeting second, double p, double q) in Neighbours(sources, meetings, tolerance)
            )
            {
                AcisCurve curve = sources.Curves[c];
                double middle = Within(curve, 0.5 * (p + q));
                AcisVec at = curve.PointAt(middle);
                int one = first.A == c ? first.B : first.A;
                int other = second.A == c ? second.B : second.A;
                double width = Math.Min(
                    Apart(sources.Curves[one], at, out double onOne),
                    Apart(sources.Curves[other], at, out double onOther)
                );

                double stray = Math.Max(first.Stray, second.Stray);

                if (!(width > tolerance && width <= Math.Max(ThinLens * tolerance, 2.0 * stray)))
                {
                    continue;
                }

                // A lens or a corner no thicker than this may be taken for nothing by the booleans' measure of a loop.
                thin |= width <= 2.5 * tolerance;
                Both(first);
                Both(second);
                Add(c, middle, at);
                Add(one, onOne, sources.Curves[one].PointAt(onOne));

                if (other != one)
                {
                    Add(other, onOther, sources.Curves[other].PointAt(onOther));
                }

                // Past the two meetings too, at doubling steps until the sides are well apart: a long chord from a meeting
                // may cross the other side's, whose turn is as large as the angle the two sides leave one another at.
                Ladder(sources, c, p, -0.5 * (q - p), one, 3.0 * tolerance + stray, Add);
                Ladder(sources, c, q, 0.5 * (q - p), other, 3.0 * tolerance + stray, Add);
            }

            return extra.Count == 0 ? null : extra;
        }

        // A line segment, or a circle, of which an arc is taken as the whole with its own ends.
        private readonly struct Simple
        {
            internal Simple(GeoPoint2 a, GeoPoint2 b, double radius, bool closed)
            {
                A = a;
                B = b;
                Radius = radius;
                Closed = closed;
            }

            // The ends of a line or an arc; the centre of a circle twice.
            internal GeoPoint2 A { get; }

            internal GeoPoint2 B { get; }

            internal double Radius { get; }

            internal bool Closed { get; }
        }

        // Whether the curves of the bodies are lines, circles and arcs that nowhere come near to making something thin with
        // one another: then the chords need not be asked.
        private static bool Clear(Sources sources, List<int> owners, Frame frame, double tolerance)
        {
            int n = sources.Curves.Count;
            var shapes = new Simple[n];
            var centres = new GeoPoint2[n];
            var boxes = new double[n][];
            double apart = Clearance * tolerance;
            double spacing = Spacing * tolerance;

            for (int c = 0; c < n; c++)
            {
                AcisCurve curve = sources.Curves[c];
                GeoPoint2 a = frame.To2(curve.Start);
                GeoPoint2 b = frame.To2(curve.End);

                if (curve.IsLine)
                {
                    shapes[c] = new Simple(a, b, 0.0, false);
                    boxes[c] = new[] { Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y) };
                    continue;
                }

                double radius = curve.IsConic ? curve.Major.Length : 0.0;

                // Chords of a circle of a hundred metres and more stray too far to be judged here; a circle of a few
                // tolerances turns too much between its meetings.
                if (!curve.IsConic || Math.Abs(curve.Ratio - 1.0) >= 1E-12 || !(radius >= spacing && radius <= 1E5))
                {
                    return false;
                }

                centres[c] = frame.To2(curve.Center);
                shapes[c] = new Simple(a, b, radius, curve.IsFull);
                boxes[c] = new[]
                {
                    centres[c].X - radius,
                    centres[c].Y - radius,
                    centres[c].X + radius,
                    centres[c].Y + radius,
                };
            }

            var order = new int[n];

            for (int c = 0; c < n; c++)
            {
                order[c] = c;
            }

            Array.Sort(order, (x, y) => boxes[x][0] != boxes[y][0] ? boxes[x][0].CompareTo(boxes[y][0]) : x - y);
            var marks = new List<GeoPoint2>[n];

            void Mark(int c, GeoPoint2 p) => (marks[c] ?? (marks[c] = new List<GeoPoint2>())).Add(p);

            // How far a point is from a line or an arc taken whole.
            double Off(int c, GeoPoint2 p)
            {
                Simple shape = shapes[c];

                if (shape.Radius > 0.0)
                {
                    return Math.Abs(centres[c].DistanceTo(p) - shape.Radius);
                }

                double dx = shape.B.X - shape.A.X;
                double dy = shape.B.Y - shape.A.Y;
                double length = dx * dx + dy * dy;
                double t = length > 0.0 ? ((p.X - shape.A.X) * dx + (p.Y - shape.A.Y) * dy) / length : 0.0;
                t = Math.Max(0.0, Math.Min(1.0, t));
                double ex = shape.A.X + t * dx - p.X;
                double ey = shape.A.Y + t * dy - p.Y;
                return Math.Sqrt(ex * ex + ey * ey);
            }

            // An end of one beside the other says nothing is certain.
            bool Ends(int of, int to) =>
                !shapes[of].Closed && (Off(to, shapes[of].A) <= spacing || Off(to, shapes[of].B) <= spacing);

            bool Pair(int i, int j)
            {
                if (Ends(i, j) || Ends(j, i))
                {
                    return false;
                }

                Simple one = shapes[i];
                Simple two = shapes[j];

                if (one.Radius > 0.0 && two.Radius > 0.0)
                {
                    double d = centres[i].DistanceTo(centres[j]);

                    if (
                        Math.Abs(d - one.Radius - two.Radius) <= apart
                        || Math.Abs(d - Math.Abs(one.Radius - two.Radius)) <= apart
                    )
                    {
                        return false;
                    }

                    if (d > one.Radius + two.Radius || d < Math.Abs(one.Radius - two.Radius))
                    {
                        return true;
                    }

                    double along = (one.Radius * one.Radius - two.Radius * two.Radius + d * d) / (2.0 * d);
                    double high = Math.Sqrt(Math.Max(0.0, one.Radius * one.Radius - along * along));

                    if (d * high < Square * one.Radius * two.Radius)
                    {
                        return false;
                    }

                    double ux = (centres[j].X - centres[i].X) / d;
                    double uy = (centres[j].Y - centres[i].Y) / d;

                    for (int side = -1; side <= 1; side += 2)
                    {
                        var at = new GeoPoint2(
                            centres[i].X + along * ux - side * high * uy,
                            centres[i].Y + along * uy + side * high * ux
                        );
                        Mark(i, at);
                        Mark(j, at);
                    }

                    return true;
                }

                if (one.Radius > 0.0 || two.Radius > 0.0)
                {
                    int circle = one.Radius > 0.0 ? i : j;
                    int line = circle == i ? j : i;
                    double radius = shapes[circle].Radius;
                    double dx = shapes[line].B.X - shapes[line].A.X;
                    double dy = shapes[line].B.Y - shapes[line].A.Y;
                    double length = Math.Sqrt(dx * dx + dy * dy);

                    if (!(length > 0.0))
                    {
                        return false;
                    }

                    double fx = centres[circle].X - shapes[line].A.X;
                    double fy = centres[circle].Y - shapes[line].A.Y;
                    double foot = (fx * dx + fy * dy) / length;
                    double off = Math.Abs(fx * dy - fy * dx) / length;

                    if (Math.Abs(off - radius) <= apart)
                    {
                        return false;
                    }

                    if (off > radius)
                    {
                        return true;
                    }

                    double half = Math.Sqrt(radius * radius - off * off);

                    for (int side = -1; side <= 1; side += 2)
                    {
                        double t = foot + side * half;

                        if (t >= 0.0 && t <= length)
                        {
                            if (half < Square * radius)
                            {
                                return false;
                            }

                            var at = new GeoPoint2(
                                shapes[line].A.X + dx * t / length,
                                shapes[line].A.Y + dy * t / length
                            );
                            Mark(circle, at);
                            Mark(line, at);
                        }
                    }

                    return true;
                }

                var first = new GeoEdge2(one.A, one.B, 0.0);
                var second = new GeoEdge2(two.A, two.B, 0.0);

                if (ArcChain2.Gap(first, second, default(Tolerance)) > 0.0)
                {
                    return true;
                }

                double ax = one.B.X - one.A.X;
                double ay = one.B.Y - one.A.Y;
                double bx = two.B.X - two.A.X;
                double by = two.B.Y - two.A.Y;
                double cross = ax * by - ay * bx;

                if (!(Math.Abs(cross) >= Square * Math.Sqrt((ax * ax + ay * ay) * (bx * bx + by * by))))
                {
                    return false;
                }

                double s = ((two.A.X - one.A.X) * by - (two.A.Y - one.A.Y) * bx) / cross;
                var where = new GeoPoint2(one.A.X + s * ax, one.A.Y + s * ay);
                Mark(i, where);
                Mark(j, where);
                return true;
            }

            for (int a = 0; a < n; a++)
            {
                double[] one = boxes[order[a]];

                for (int b = a + 1; b < n && boxes[order[b]][0] <= one[2] + spacing; b++)
                {
                    double[] two = boxes[order[b]];

                    if (
                        owners[order[a]] != owners[order[b]]
                        && two[1] <= one[3] + spacing
                        && one[1] <= two[3] + spacing
                        && !Pair(order[a], order[b])
                    )
                    {
                        return false;
                    }
                }
            }

            // Two meetings close together on one curve, as where three curves all but pass through one point.
            foreach (List<GeoPoint2> on in marks)
            {
                if (on == null)
                {
                    continue;
                }

                on.Sort((p, q) => p.X != q.X ? p.X.CompareTo(q.X) : p.Y.CompareTo(q.Y));

                for (int i = 0; i < on.Count; i++)
                {
                    for (int j = i + 1; j < on.Count && on[j].X - on[i].X <= spacing; j++)
                    {
                        if (on[i].DistanceTo(on[j]) <= spacing)
                        {
                            return false;
                        }
                    }
                }
            }

            return true;
        }

        // The points that cut the coarse chords near another body's down to the stray of a fine one, and the meetings of the
        // curves found there; null where no chord is coarse.
        private static Dictionary<int, List<Imprint>> Finer(
            Sources sources,
            List<int> owners,
            Frame frame,
            double tolerance
        )
        {
            var coarse = new SortedDictionary<int, double>();
            List<Meeting> meetings = Meetings(sources, owners, frame, tolerance, MostNearAgain, true, out _, coarse);
            var extra = new Dictionary<int, List<Imprint>>();
            double fine = tolerance * ChordShare;

            void Add(int curve, double parameter, AcisVec point, bool meets)
            {
                if (!extra.TryGetValue(curve, out List<Imprint> list))
                {
                    extra.Add(curve, list = new List<Imprint>());
                }

                list.Add(new Imprint(parameter, frame.To2(point), meets));
            }

            foreach (KeyValuePair<int, double> near in coarse)
            {
                Chord chord = sources.Chords[near.Key];
                AcisCurve curve = sources.Curves[chord.Curve];
                double from = chord.From;
                double to = chord.To;

                if (!curve.IsSpline)
                {
                    from = curve.ParameterOf(frame.To3(chord.A));
                    to = from + Math.IEEERemainder(curve.ParameterOf(frame.To3(chord.B)) - from, 2.0 * Math.PI);
                }

                // The stray of a chord goes with the square of its length.
                int parts = (int)Math.Min(64.0, Math.Ceiling(Math.Sqrt(near.Value / fine)));

                for (int k = 1; k < parts; k++)
                {
                    double t = from + (to - from) * k / parts;

                    if (curve.IsConic)
                    {
                        t = Within(curve, t);
                    }

                    Add(chord.Curve, t, curve.PointAt(t), false);
                }
            }

            foreach (Meeting m in meetings)
            {
                Add(m.A, m.S, m.Point, true);
                Add(m.B, m.T, m.Point, true);
            }

            return extra.Count == 0 ? null : extra;
        }

        // Each two meetings that follow one another along a curve, with their parameters on it, the second past the first.
        private static IEnumerable<(int Curve, Meeting First, Meeting Second, double P, double Q)> Neighbours(
            Sources sources,
            List<Meeting> meetings,
            double tolerance
        )
        {
            var on = new SortedDictionary<int, List<KeyValuePair<double, int>>>();

            void Note(int curve, double parameter, int meeting)
            {
                if (!on.TryGetValue(curve, out List<KeyValuePair<double, int>> list))
                {
                    on.Add(curve, list = new List<KeyValuePair<double, int>>());
                }

                list.Add(new KeyValuePair<double, int>(parameter, meeting));
            }

            for (int i = 0; i < meetings.Count; i++)
            {
                Note(meetings[i].A, meetings[i].S, i);
                Note(meetings[i].B, meetings[i].T, i);
            }

            foreach (KeyValuePair<int, List<KeyValuePair<double, int>>> pair in on)
            {
                List<KeyValuePair<double, int>> list = pair.Value;
                list.Sort((x, y) => x.Key != y.Key ? x.Key.CompareTo(y.Key) : x.Value - y.Value);
                double period = Period(sources.Curves[pair.Key]);
                int count = period > 0.0 && list.Count > 1 ? list.Count : list.Count - 1;

                for (int k = 0; k < count; k++)
                {
                    Meeting first = meetings[list[k].Value];
                    Meeting second = meetings[list[(k + 1) % list.Count].Value];

                    if (first.Point.DistanceTo(second.Point) > tolerance)
                    {
                        double q = list[(k + 1) % list.Count].Key + (k + 1 == list.Count ? period : 0.0);
                        yield return (pair.Key, first, second, list[k].Key, q);
                    }
                }
            }
        }

        // Whether the meetings, as the chords give them, leave a lens or a corner that may be a few tolerances thick: wider
        // bounds than the curves' own are asked for, each chord being a quarter of the tolerance from its curve.
        private static bool Thin(Sources sources, List<Meeting> meetings, Frame frame, double tolerance)
        {
            // The chords of a curve stand together, in its own order.
            var first = new int[sources.Curves.Count];
            var last = new int[sources.Curves.Count];

            for (int i = sources.Chords.Count - 1; i >= 0; i--)
            {
                int c = sources.Chords[i].Curve;
                first[c] = i;
                last[c] = Math.Max(last[c], i + 1);
            }

            double Off(int curve, GeoPoint2 p)
            {
                double best = double.MaxValue;

                for (int i = first[curve]; i < last[curve]; i++)
                {
                    Chord chord = sources.Chords[i];
                    double dx = chord.B.X - chord.A.X;
                    double dy = chord.B.Y - chord.A.Y;
                    double length = dx * dx + dy * dy;
                    double t = length > 0.0 ? ((p.X - chord.A.X) * dx + (p.Y - chord.A.Y) * dy) / length : 0.0;
                    t = Math.Max(0.0, Math.Min(1.0, t));
                    double ex = chord.A.X + t * dx - p.X;
                    double ey = chord.A.Y + t * dy - p.Y;
                    best = Math.Min(best, ex * ex + ey * ey);
                }

                return Math.Sqrt(best);
            }

            foreach ((int c, Meeting one, Meeting two, double p, double q) in Neighbours(sources, meetings, tolerance))
            {
                AcisCurve curve = sources.Curves[c];
                GeoPoint2 at = frame.To2(curve.PointAt(Within(curve, 0.5 * (p + q))));
                double width = Math.Min(Off(one.A == c ? one.B : one.A, at), Off(two.A == c ? two.B : two.A, at));

                // A quarter of the tolerance each way for the chord the width is measured to.
                if (width > 0.5 * tolerance && width <= (ThinLens + 1.0) * tolerance)
                {
                    return true;
                }
            }

            return false;
        }

        private static void Ladder(
            Sources sources,
            int c,
            double from,
            double step,
            int other,
            double enough,
            Action<int, double, AcisVec, bool> add
        )
        {
            AcisCurve curve = sources.Curves[c];
            double period = Period(curve);

            for (int i = 0; i < 6; i++, step *= 2.0)
            {
                double u = from + step;

                if (period <= 0.0 && (u <= Low(curve) || u >= High(curve)))
                {
                    return;
                }

                u = Within(curve, u);
                AcisVec at = curve.PointAt(u);
                double apart = Apart(sources.Curves[other], at, out double t);
                add(c, u, at, false);
                add(other, t, sources.Curves[other].PointAt(t), false);

                if (apart > enough)
                {
                    return;
                }
            }
        }

        private static double Low(AcisCurve curve) => curve.IsLine ? 0.0 : curve.T0;

        private static double High(AcisCurve curve) => curve.IsLine ? 1.0 : curve.T1;

        // The length of one turn of a closed curve's parameter; nought for an open one.
        private static double Period(AcisCurve curve)
        {
            if (curve.IsFull)
            {
                return 2.0 * Math.PI;
            }

            return curve.IsSpline && curve.Start.DistanceTo(curve.End) <= 1E-6 ? curve.T1 - curve.T0 : 0.0;
        }

        // A parameter brought onto the curve's own: turned into its range on a closed one, clamped on an open one.
        private static double Within(AcisCurve curve, double t)
        {
            double low = Low(curve);
            double high = High(curve);
            double turn = curve.IsConic ? 2.0 * Math.PI : Period(curve);

            if (turn > 0.0)
            {
                t -= turn * Math.Floor((t - low) / turn);

                // Past the end of an open arc, nearer round again to its start than past its end.
                if (t > high && t - high > low + turn - t)
                {
                    return low;
                }
            }

            return Math.Max(low, Math.Min(high, t));
        }

        private static double Apart(AcisCurve curve, AcisVec point, out double parameter)
        {
            parameter = Within(curve, curve.ParameterOf(point));
            return curve.PointAt(parameter).DistanceTo(point);
        }

        // Every place where a curve of one body meets one of another, found from the chords near one another.
        private static List<Meeting> Meetings(
            Sources sources,
            List<int> owners,
            Frame frame,
            double tolerance,
            int most,
            bool exact,
            out bool far,
            SortedDictionary<int, double> coarse = null
        )
        {
            far = false;
            List<Chord> chords = sources.Chords;
            int n = chords.Count;
            double fine = tolerance * ChordShare;
            var stray = new double[n];
            var usual = new double[sources.Curves.Count];

            for (int c = 0; c < usual.Length; c++)
            {
                AcisCurve curve = sources.Curves[c];

                if (curve.IsSpline)
                {
                    usual[c] = fine;
                }
                else if (curve.IsConic)
                {
                    // What a chord of the fine grid strays, which stops short of the tolerance for a radius past 250 m.
                    double radius = curve.Major.Length * Math.Max(1.0, curve.Ratio);
                    usual[c] = radius * (1.0 - Math.Cos(Math.PI / Steps(radius, fine)));
                }
            }

            var low = new double[2][] { new double[n], new double[n] };
            var high = new double[2][] { new double[n], new double[n] };

            for (int i = 0; i < n; i++)
            {
                Chord chord = chords[i];
                stray[i] = chord.Stray > 0.0 ? chord.Stray : usual[chord.Curve];
                double pad = stray[i] + tolerance;
                low[0][i] = Math.Min(chord.A.X, chord.B.X) - pad;
                high[0][i] = Math.Max(chord.A.X, chord.B.X) + pad;
                low[1][i] = Math.Min(chord.A.Y, chord.B.Y) - pad;
                high[1][i] = Math.Max(chord.A.Y, chord.B.Y) + pad;
            }

            // Only the chords of curves whose boxes come to another body's: of a slab and the holes inside it, none.
            int[] order = Reaching(sources, owners, low, high);
            int count = order.Length;

            long Pairs(int axis)
            {
                var lows = new double[count];
                var highs = new double[count];

                for (int k = 0; k < count; k++)
                {
                    lows[k] = low[axis][order[k]];
                    highs[k] = high[axis][order[k]];
                }

                Array.Sort(lows);
                return Sweeps.Tried(lows, highs);
            }

            int along = Pairs(0) <= Pairs(1) ? 0 : 1;
            int across = 1 - along;
            var starts = new double[count];

            for (int k = 0; k < count; k++)
            {
                starts[k] = low[along][order[k]];
            }

            // What is found is sorted by its curves and chords after, so the order of chords that start together says nothing.
            Array.Sort(starts, order);

            var near = new SortedDictionary<long, List<KeyValuePair<int, int>>>();

            for (int a = 0; a < count; a++)
            {
                int i = order[a];

                for (int b = a + 1; b < count && low[along][order[b]] <= high[along][i]; b++)
                {
                    int j = order[b];

                    if (
                        owners[chords[i].Curve] == owners[chords[j].Curve]
                        || low[across][j] > high[across][i]
                        || low[across][i] > high[across][j]
                    )
                    {
                        continue;
                    }

                    var edge = new GeoEdge2(chords[i].A, chords[i].B, 0.0);
                    var against = new GeoEdge2(chords[j].A, chords[j].B, 0.0);

                    if (ArcChain2.Gap(edge, against, default(Tolerance)) > stray[i] + stray[j] + tolerance)
                    {
                        continue;
                    }

                    far |= stray[i] + stray[j] > CoarseStray * tolerance;

                    if (coarse != null && stray[i] + stray[j] > CoarseStray * tolerance)
                    {
                        // Lines are straight already.
                        foreach (int k in new[] { i, j })
                        {
                            if (!sources.Curves[chords[k].Curve].IsLine)
                            {
                                coarse[k] = stray[k];
                            }
                        }
                    }

                    int first = chords[i].Curve < chords[j].Curve ? i : j;
                    int second = first == i ? j : i;
                    long key = ((long)chords[first].Curve << 32) | (uint)chords[second].Curve;

                    if (!near.TryGetValue(key, out List<KeyValuePair<int, int>> list))
                    {
                        near.Add(key, list = new List<KeyValuePair<int, int>>());
                    }

                    if (list.Count <= most)
                    {
                        list.Add(new KeyValuePair<int, int>(first, second));
                    }
                }
            }

            var found = new List<Meeting>();

            foreach (List<KeyValuePair<int, int>> list in near.Values)
            {
                if (list.Count > most)
                {
                    continue;
                }

                int a = chords[list[0].Key].Curve;
                int b = chords[list[0].Value].Curve;
                AcisCurve first = sources.Curves[a];
                AcisCurve second = sources.Curves[b];

                // Two lines cross at one place at most, where their chords cross too.
                if (exact && first.IsLine && second.IsLine)
                {
                    continue;
                }

                int start = found.Count;
                list.Sort((x, y) => x.Key != y.Key ? x.Key - y.Key : x.Value - y.Value);

                // A place these two curves were already found to meet at is not noted again.
                void Keep(Meeting meeting)
                {
                    for (int m = start; m < found.Count; m++)
                    {
                        if (found[m].Point.DistanceTo(meeting.Point) <= tolerance)
                        {
                            return;
                        }
                    }

                    found.Add(meeting);
                }

                foreach (KeyValuePair<int, int> pair in list)
                {
                    Chord one = chords[pair.Key];
                    Chord two = chords[pair.Value];

                    if (!exact)
                    {
                        if (Crossing(one, two, out double u, out double v))
                        {
                            AcisVec p = frame.To3(
                                new GeoPoint2(one.A.X + (one.B.X - one.A.X) * u, one.A.Y + (one.B.Y - one.A.Y) * u)
                            );
                            double on = first.IsSpline ? one.From + (one.To - one.From) * u : first.ParameterOf(p);
                            double of = second.IsSpline ? two.From + (two.To - two.From) * v : second.ParameterOf(p);
                            Keep(new Meeting(a, b, on, of, p, stray[pair.Key] + stray[pair.Value]));
                        }

                        continue;
                    }

                    // From the two ends and the middle of the one chord: a lens has a meeting on either side of its middle.
                    for (int k = 0; k < 3; k++)
                    {
                        AcisVec from = frame.To3(
                            new GeoPoint2(one.A.X + (one.B.X - one.A.X) * k / 2, one.A.Y + (one.B.Y - one.A.Y) * k / 2)
                        );
                        double s = first.IsSpline ? Near(first, from, one) : first.ParameterOf(from);
                        double t = second.IsSpline ? Near(second, from, two) : second.ParameterOf(from);

                        if (!Meet(first, second, ref s, ref t, tolerance))
                        {
                            continue;
                        }

                        AcisVec point = (first.PointAt(s) + second.PointAt(t)) * 0.5;
                        Keep(new Meeting(a, b, s, t, point, stray[pair.Key] + stray[pair.Value]));
                    }
                }
            }

            return found;
        }

        // The chords that lie where the box of their curve, all its chords', meets the box of a curve of another body, in their
        // order: of a slab and the holes inside it none, of two circles that overlap those about the overlap.
        private static int[] Reaching(Sources sources, List<int> owners, double[][] low, double[][] high)
        {
            int n = sources.Chords.Count;
            int curves = sources.Curves.Count;
            var box = new double[curves][];

            for (int i = 0; i < n; i++)
            {
                int c = sources.Chords[i].Curve;
                double[] b = box[c]
                    ?? (box[c] = new[] { double.MaxValue, double.MaxValue, double.MinValue, double.MinValue });
                b[0] = Math.Min(b[0], low[0][i]);
                b[1] = Math.Min(b[1], low[1][i]);
                b[2] = Math.Max(b[2], high[0][i]);
                b[3] = Math.Max(b[3], high[1][i]);
            }

            var order = new List<int>(curves);

            for (int c = 0; c < curves; c++)
            {
                if (box[c] != null)
                {
                    order.Add(c);
                }
            }

            order.Sort((a, b) => box[a][0] != box[b][0] ? box[a][0].CompareTo(box[b][0]) : a - b);

            // The places where the box of a curve meets another body's, as boxes; past eight of them, the box of them all.
            var windows = new List<double[]>[curves];

            void Open(int c, double x0, double y0, double x1, double y1)
            {
                List<double[]> list = windows[c] ?? (windows[c] = new List<double[]>(2));

                if (list.Count < 8)
                {
                    list.Add(new[] { x0, y0, x1, y1 });
                    return;
                }

                double[] all = list[0];

                foreach (double[] w in list)
                {
                    all[0] = Math.Min(all[0], w[0]);
                    all[1] = Math.Min(all[1], w[1]);
                    all[2] = Math.Max(all[2], w[2]);
                    all[3] = Math.Max(all[3], w[3]);
                }

                list.RemoveRange(1, list.Count - 1);
                list.Add(new[] { x0, y0, x1, y1 });
            }

            for (int a = 0; a < order.Count; a++)
            {
                double[] one = box[order[a]];

                for (int b = a + 1; b < order.Count && box[order[b]][0] <= one[2]; b++)
                {
                    double[] two = box[order[b]];

                    if (owners[order[a]] != owners[order[b]] && two[1] <= one[3] && one[1] <= two[3])
                    {
                        double x1 = Math.Min(one[2], two[2]);
                        double y0 = Math.Max(one[1], two[1]);
                        double y1 = Math.Min(one[3], two[3]);
                        Open(order[a], two[0], y0, x1, y1);
                        Open(order[b], two[0], y0, x1, y1);
                    }
                }
            }

            var chords = new List<int>();

            for (int i = 0; i < n; i++)
            {
                List<double[]> list = windows[sources.Chords[i].Curve];

                for (int k = 0; list != null && k < list.Count; k++)
                {
                    double[] w = list[k];

                    if (low[0][i] <= w[2] && high[0][i] >= w[0] && low[1][i] <= w[3] && high[1][i] >= w[1])
                    {
                        chords.Add(i);
                        break;
                    }
                }
            }

            return chords.ToArray();
        }

        // Where two chords cross, as a share of each.
        private static bool Crossing(Chord one, Chord two, out double u, out double v)
        {
            double ax = one.B.X - one.A.X;
            double ay = one.B.Y - one.A.Y;
            double bx = two.B.X - two.A.X;
            double by = two.B.Y - two.A.Y;
            double det = ax * by - ay * bx;
            double dx = two.A.X - one.A.X;
            double dy = two.A.Y - one.A.Y;
            u = det != 0.0 ? (dx * by - dy * bx) / det : -1.0;
            v = det != 0.0 ? (dx * ay - dy * ax) / det : -1.0;
            return u >= 0.0 && u <= 1.0 && v >= 0.0 && v <= 1.0;
        }

        // Newton's steps from a parameter of each curve to where the two meet: false where they run alike, or do not meet on both.
        private static bool Meet(AcisCurve first, AcisCurve second, ref double s, ref double t, double tolerance)
        {
            for (int i = 0; i < 40; i++)
            {
                AcisVec gap = first.PointAt(s) - second.PointAt(t);
                AcisVec u = first.VelocityAt(s);
                AcisVec v = second.VelocityAt(t) * -1.0;
                double uu = u.Dot(u);
                double uv = u.Dot(v);
                double vv = v.Dot(v);
                double det = uu * vv - uv * uv;

                if (!(det > 1E-14 * uu * vv))
                {
                    return false;
                }

                double gu = -gap.Dot(u);
                double gv = -gap.Dot(v);
                double ds = (gu * vv - gv * uv) / det;
                double dt = (uu * gv - uv * gu) / det;
                s += ds;
                t += dt;

                if (first.IsSpline)
                {
                    s = Math.Max(first.T0, Math.Min(first.T1, s));
                }

                if (second.IsSpline)
                {
                    t = Math.Max(second.T0, Math.Min(second.T1, t));
                }

                if (Math.Abs(ds) * Math.Sqrt(uu) + Math.Abs(dt) * Math.Sqrt(vv) < 1E-3 * tolerance)
                {
                    break;
                }
            }

            return Onto(first, ref s, tolerance)
                && Onto(second, ref t, tolerance)
                && first.PointAt(s).DistanceTo(second.PointAt(t)) <= 0.01 * tolerance;
        }

        // A parameter brought onto the curve's own, where its point is one the curve has.
        private static bool Onto(AcisCurve curve, ref double t, double tolerance)
        {
            AcisVec point = curve.PointAt(t);
            double on = Within(curve, t);

            if (curve.PointAt(on).DistanceTo(point) > tolerance)
            {
                return false;
            }

            t = on;
            return true;
        }

        // The cuts of one curve with the extra ones among them, in order, the meetings first: a cut of its own all but on an
        // extra one goes, an extra one all but on another or on an end of the curve is left out.
        private static void Merge(List<double> at, List<GeoPoint2> points, List<Imprint> extra, double tolerance)
        {
            double near = 0.5 * tolerance;
            extra.Sort(
                (x, y) =>
                    x.Meets != y.Meets ? (x.Meets ? -1 : 1)
                    : x.Parameter != y.Parameter ? x.Parameter.CompareTo(y.Parameter)
                    : x.Point.X != y.Point.X ? x.Point.X.CompareTo(y.Point.X)
                    : x.Point.Y.CompareTo(y.Point.Y)
            );
            var own = new List<bool>(at.Count);

            for (int i = 0; i < at.Count; i++)
            {
                own.Add(i > 0 && i < at.Count - 1);
            }

            foreach (Imprint cut in extra)
            {
                if (!(cut.Parameter > at[0] && cut.Parameter < at[at.Count - 1]))
                {
                    continue;
                }

                // Between the two cuts about it.
                int after = at.BinarySearch(cut.Parameter);
                after = after < 0 ? ~after : after;
                int close =
                    points[after - 1].DistanceTo(cut.Point) <= near ? after - 1
                    : points[after].DistanceTo(cut.Point) <= near ? after
                    : -1;

                if (close < 0)
                {
                    at.Insert(after, cut.Parameter);
                    points.Insert(after, cut.Point);
                    own.Insert(after, false);
                }
                else if (own[close])
                {
                    at.RemoveAt(close);
                    points.RemoveAt(close);
                    own.RemoveAt(close);
                    after = at.BinarySearch(cut.Parameter);
                    after = after < 0 ? ~after : after;
                    at.Insert(after, cut.Parameter);
                    points.Insert(after, cut.Point);
                    own.Insert(after, false);
                }
            }
        }
    }
}
