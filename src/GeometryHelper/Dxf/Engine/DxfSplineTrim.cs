using System;
using System.Collections.Generic;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// The parts of the true offset of a smooth spline that keep the distance from all of it: what comes nearer, the loop of a
    /// tight bend or the stretch across another part of the spline, is trimmed away, as AutoCAD 2021 trims its offsets.
    /// </summary>
    /// <remarks>
    /// Each point of the true offset is tried against the spline, through a tree of boxes over a chain of points of it, each
    /// stretch of the chain near enough tried on the spline itself by Newton's steps. The points tried are twelve to a span,
    /// more where they lie more than half the distance apart, and the middle of each stretch that folds back (where
    /// the bend is tighter than the distance); where one point keeps the distance and the next does not, the cut is found by
    /// halving. Two points trimmed may have a part between them that keeps the distance, as the 0.28 AutoCAD leaves between two
    /// crossings, and two that keep it a part between them that does not: the distance to the spline changes no faster than the
    /// point moves, so the stretch is halved wherever it is longer than the two depths, or the two clearances, together. The
    /// clearance of a point is what the rest of the spline, past the arc it stands on, has to spare.
    /// <para>
    /// Most of the spline is not tried at all: an arc that nowhere bends tighter than the distance toward the offset, its
    /// direction turning less than a right angle from the point's own, comes no nearer the point than the distance.
    /// </para>
    /// </remarks>
    internal sealed class DxfSplineTrim
    {
        private const int Chain = 32;
        private const int Tried = 12;
        private const int MostTried = 256;

        // The shortest stretch between two trimmed points still looked into.
        private const double Narrowest = 0.01;

        // How often a stretch between two points that keep the distance is halved in the search for a part that does not.
        private const int Halvings = 6;

        private readonly DxfNurbs _nurbs;
        private readonly GeoVector3 _normal;
        private readonly double _distance;
        private readonly double _nearer;

        // The chain: parameters and points, how far the spline strays from each stretch, and the boxes of the tree.
        private readonly List<double> _t = new List<double>();
        private readonly List<GeoPoint3> _p = new List<GeoPoint3>();
        private double[] _stray;
        private double[] _box;

        // Up to each point of the chain, how far the spline's direction has turned and how many stretches before it bend
        // tighter than the distance or nearly so.
        private double[] _turned;
        private int[] _tight;

        // The stretches no nearer the point now tried than the distance, from the first to before the last.
        private int _from;
        private int _until;

        // Of a spline with corners, the ends of the smooth piece whose offset is being tried: a point at one of them is moved
        // square to the spline as it is within the piece.
        private double _low = double.NegativeInfinity;
        private double _high = double.PositiveInfinity;

        private DxfSplineTrim(
            DxfNurbs nurbs,
            List<double> spans,
            GeoVector3 normal,
            double distance,
            List<double> corners = null
        )
        {
            _nurbs = nurbs;
            _normal = normal;
            _distance = distance;
            double scale = 0.0;
            int stretches = (spans.Count - 1) * Chain;
            _stray = new double[stretches];
            _turned = new double[stretches + 1];
            _tight = new int[stretches + 1];
            var middles = new GeoPoint3[stretches];
            GeoVector3 way = default;
            bool before = false;

            // One evaluation at each point of the chain and at the middle of each stretch: the point, the way and the bend.
            for (int s = 0; s + 1 < spans.Count; s++)
            {
                for (int k = s == 0 ? 0 : 1; k <= Chain; k++)
                {
                    double t = k == Chain ? spans[s + 1] : spans[s] + (spans[s + 1] - spans[s]) * k / Chain;

                    if (_t.Count == 0)
                    {
                        before = Bend(t, out GeoPoint3 first, out way) < Easy;
                        Keep(t, first);
                        continue;
                    }

                    int i = _t.Count - 1;
                    bool within = Bend(0.5 * (_t[i] + t), out middles[i], out GeoVector3 half) < Easy;
                    bool after = Bend(t, out GeoPoint3 point, out GeoVector3 next) < Easy;
                    _turned[i + 1] = _turned[i] + Angle(way, half) + Angle(half, next);
                    // Beside a corner the spline bends tighter than any distance.
                    bool cornered = corners != null && (corners.Contains(_t[i]) || corners.Contains(t));
                    _tight[i + 1] = _tight[i] + (before || within || after || cornered ? 1 : 0);
                    way = next;
                    before = after;
                    Keep(t, point);
                }
            }

            // Under this a point is nearer than the distance: well above the rounding of its evaluation.
            _nearer = Math.Abs(distance) - Math.Max(1E-7, scale * 1E-12);

            for (int i = 0; i < stretches; i++)
            {
                _stray[i] = 2.0 * middles[i].DistanceTo(Along(i, Share(middles[i], i)));
            }

            _box = new double[24 * stretches];
            Build(1, 0, stretches);

            void Keep(double t, GeoPoint3 point)
            {
                scale = Math.Max(scale, Math.Max(Math.Abs(point.X), Math.Max(Math.Abs(point.Y), Math.Abs(point.Z))));
                _t.Add(t);
                _p.Add(point);
            }
        }

        // The point of the spline at a parameter and its direction there, and 1 + distance * curvature: how the offset runs
        // beside it, below nought where it folds back.
        private double Bend(double t, out GeoPoint3 point, out GeoVector3 way)
        {
            _nurbs.Evaluate(t, out point, out GeoVector3 first, out GeoVector3 second);
            double speed = first.Length;

            if (speed > 0.0)
            {
                way = first;
                return 1.0 + _distance * first.CrossProduct(second).DotProduct(_normal) / (speed * speed * speed);
            }

            way = DxfSplineOffset.Direction(_nurbs, t, 1);
            return 1.0;
        }

        // Below this 1 + distance * curvature a stretch is tried, however straight it runs.
        private const double Easy = 0.05;

        private static double Angle(GeoVector3 a, GeoVector3 b) =>
            Math.Atan2(a.CrossProduct(b).Length, a.DotProduct(b));

        // The stretches about a parameter that need no trying.
        private void Own(double t)
        {
            int at = _t.BinarySearch(t);
            int i = Math.Min(_stray.Length - 1, Math.Max(0, at >= 0 ? at : ~at - 1));
            int low = 0;
            int high = i;

            // The first stretch from which to this one none is tight and the direction turns less than a quarter turn.
            while (low < high)
            {
                int middle = (low + high) / 2;

                if (_tight[i + 1] == _tight[middle] && _turned[i + 1] - _turned[middle] < Math.PI / 2.0)
                {
                    high = middle;
                }
                else
                {
                    low = middle + 1;
                }
            }

            _from = low;
            low = i;
            high = _stray.Length;

            while (low < high)
            {
                int middle = (low + high + 1) / 2;

                if (_tight[middle] == _tight[i] && _turned[middle] - _turned[i] < Math.PI / 2.0)
                {
                    low = middle;
                }
                else
                {
                    high = middle - 1;
                }
            }

            _until = low;
        }

        /// <summary>
        /// The parts of the spline's domain whose offset keeps the distance, in order; null where all of it does, and nothing
        /// is trimmed. A part whose offset stays within two point tolerances of its start is none.
        /// </summary>
        internal static List<(double From, double To)> Kept(
            DxfNurbs nurbs,
            List<double> spans,
            GeoVector3 normal,
            double distance,
            bool round
        )
        {
            // Most splines offset keep the distance everywhere, which their control points show at a small part of the cost.
            if (DxfSplineClear.KeepsAll(nurbs, spans, normal, distance, round))
            {
                return null;
            }

            return new DxfSplineTrim(nurbs, spans, normal, distance).Parts(spans, 0);
        }

        /// <summary>
        /// The trimming of a spline with corners inside its domain (<paramref name="corners"/>, its ends among them), whose
        /// smooth pieces' offsets and the arcs about its corners are then asked for by <see cref="Piece"/> and
        /// <see cref="Arc"/>: each keeps the distance from all of the spline.
        /// </summary>
        internal static DxfSplineTrim Cornered(
            DxfNurbs nurbs,
            List<double> spans,
            GeoVector3 normal,
            double distance,
            List<double> corners
        ) => new DxfSplineTrim(nurbs, spans, normal, distance, corners);

        /// <summary>The parts of one smooth piece, between two corners, whose offset keeps the distance.</summary>
        internal List<(double From, double To)> Piece(List<double> spans, double low, double high)
        {
            _low = low;
            _high = high;
            int first = spans.IndexOf(low);
            List<double> within = spans.GetRange(first, spans.IndexOf(high) - first + 1);
            List<(double From, double To)> kept = Parts(within, first);
            return kept ?? new List<(double From, double To)> { (low, high) };
        }

        /// <summary>
        /// The parts of an arc about a corner, from an angle of its own over a sweep, that keep the distance from all of the
        /// spline, as shares of the sweep.
        /// </summary>
        internal List<(double From, double To)> Arc(Func<double, GeoPoint3> at, double length)
        {
            const int Steps = 64;
            double Clear(double share)
            {
                double most = _nearer + 0.5 * Math.Abs(_distance);
                double best = most;
                _from = 0;
                _until = 0;
                Near(at(share), 1, 0, _stray.Length, ref best);
                return best - _nearer;
            }

            double Cut(double keeping, double trimmed)
            {
                for (int i = 0; i < 60; i++)
                {
                    double middle = 0.5 * (keeping + trimmed);

                    if (Clear(middle) >= 0.0)
                    {
                        keeping = middle;
                    }
                    else
                    {
                        trimmed = middle;
                    }
                }

                return keeping;
            }

            var kept = new List<(double, double)>();
            double from = 0.0;
            bool keeps = Clear(0.0) >= 0.0;

            void Add(double to)
            {
                if ((to - from) * length > 2.0 * Tolerance.Default.EqualPoint)
                {
                    kept.Add((from, to));
                }
            }

            for (int i = 1; i <= Steps; i++)
            {
                double share = (double)i / Steps;

                if (Clear(share) >= 0.0 == keeps)
                {
                    continue;
                }

                double before = (double)(i - 1) / Steps;

                if (keeps)
                {
                    Add(Cut(before, share));
                }
                else
                {
                    from = Cut(share, before);
                }

                keeps = !keeps;
            }

            if (keeps)
            {
                Add(1.0);
            }

            return kept;
        }

        // The parts of the domain the spans cover whose offset keeps the distance; null where all of it does.
        private List<(double From, double To)> Parts(List<double> spans, int first)
        {
            DxfSplineTrim trim = this;
            List<double> tried = trim.Parameters(spans, first);
            var spare = new double[tried.Count];
            bool all = true;

            for (int i = 0; i < tried.Count; i++)
            {
                spare[i] = trim.Spare(tried[i]);
                all &= spare[i] >= 0.0;
            }

            var found = new List<(double T, bool Keeps)>();

            for (int i = 0; i + 1 < tried.Count; i++)
            {
                trim.Between(tried[i], spare[i], tried[i + 1], spare[i + 1], Halvings, found);
            }

            if (all && found.Count == 0)
            {
                // Offset by its radius, a circle's spline keeps the distance at its centre alone: no curve.
                GeoPoint3 start = trim.Moved(tried[0], 1);
                return tried.TrueForAll(t => Moved(t, 0).DistanceTo(start) <= Tolerance.Default.EqualPoint)
                    ? new List<(double, double)>()
                    : null;
            }

            var keeps = new List<bool>(tried.Count + found.Count);

            foreach (double value in spare)
            {
                keeps.Add(value >= 0.0);
            }

            foreach ((double t, bool keeping) in found)
            {
                int at = ~tried.BinarySearch(t);

                if (at >= 0)
                {
                    tried.Insert(at, t);
                    keeps.Insert(at, keeping);
                }
            }

            var kept = new List<(double, double)>();
            double from = tried[0];

            for (int i = 1; i < tried.Count; i++)
            {
                if (keeps[i] == keeps[i - 1])
                {
                    continue;
                }

                if (keeps[i])
                {
                    from = trim.Cut(tried[i], tried[i - 1]);
                }
                else
                {
                    trim.Add(kept, from, trim.Cut(tried[i - 1], tried[i]));
                }
            }

            if (keeps[tried.Count - 1])
            {
                trim.Add(kept, from, tried[tried.Count - 1]);
            }

            return kept;
        }

        // A part whose points all lie within the point tolerance of its start gives no curve: two tolerances, as the fit's own
        // points are not these.
        private void Add(List<(double, double)> kept, double from, double to)
        {
            GeoPoint3 start = Moved(from, 1);

            for (int i = 1; i <= 4; i++)
            {
                GeoPoint3 point = Moved(i == 4 ? to : from + (to - from) * i / 4, i == 4 ? -1 : 0);

                if (start.DistanceTo(point) > 2.0 * Tolerance.Default.EqualPoint)
                {
                    kept.Add((from, to));
                    return;
                }
            }
        }

        // The parameters between two tried that are not as they are: keeping the distance between two that do not, or not
        // keeping it between two that do, where there can be any.
        private void Between(double a, double spareA, double b, double spareB, int left, List<(double, bool)> found)
        {
            bool keeping = spareA >= 0.0;

            // One of each: the cut between them is found. Two that keep it with next to nothing to spare touch the rest.
            // A stretch kept is halved some times only: where the offset runs along another part with next to nothing to spare,
            // halving down to 0.01 took 4 s for a spline 10 000 across.
            if (
                keeping != spareB >= 0.0
                || (keeping && (left == 0 || Math.Max(spareA, spareB) <= Tolerance.Default.EqualPoint))
            )
            {
                return;
            }

            double middle = 0.5 * (a + b);
            GeoPoint3 q = Moved(middle, 0);
            double length = Moved(a, 0).DistanceTo(q) + q.DistanceTo(Moved(b, 0));

            if (length <= Math.Max(Narrowest, Math.Abs(spareA + spareB)) || middle == a || middle == b)
            {
                return;
            }

            double spare = Spare(middle);

            if (spare >= 0.0 != keeping)
            {
                found.Add((middle, !keeping));

                // Of a part trimmed one point is enough to cut it out; of a part kept too.
                return;
            }

            Between(a, spareA, middle, spare, left - 1, found);
            Between(middle, spare, b, spareB, left - 1, found);
        }

        // The parameter where the offset stops keeping the distance, between one that keeps it and one that does not.
        private double Cut(double keeping, double trimmed)
        {
            for (int i = 0; i < 60; i++)
            {
                double middle = 0.5 * (keeping + trimmed);

                if (middle == keeping || middle == trimmed)
                {
                    break;
                }

                if (Spare(middle) >= 0.0)
                {
                    keeping = middle;
                }
                else
                {
                    trimmed = middle;
                }
            }

            return keeping;
        }

        private GeoPoint3 Moved(double t, int side) =>
            DxfSplineOffset.Moved(
                _nurbs,
                t,
                t == _low ? 1
                    : t == _high ? -1
                    : side,
                _normal,
                _distance
            );

        // The parameters tried, in order.
        private List<double> Parameters(List<double> spans, int first)
        {
            var tried = new List<double> { spans[0] };
            double apart = Math.Abs(_distance) / 2.0;

            for (int s = 0; s + 1 < spans.Count; s++)
            {
                double length = 0.0;

                for (int k = (first + s) * Chain; k < (first + s + 1) * Chain; k++)
                {
                    length += _p[k].DistanceTo(_p[k + 1]);
                }

                int count = (int)Math.Min(MostTried, Math.Max(Tried, Math.Ceiling(length / apart)));

                for (int k = 1; k <= count; k++)
                {
                    tried.Add(k == count ? spans[s + 1] : spans[s] + (spans[s + 1] - spans[s]) * k / count);
                }
            }

            // A fold narrower than the points tried: where the offset comes nearest folding between them, and the middle of
            // each stretch that folds back.
            var turn = new double[tried.Count];

            for (int i = 0; i < tried.Count; i++)
            {
                turn[i] = Turn(tried[i]);
            }

            var more = new List<double>();
            int folded = -1;

            for (int i = 0; i < tried.Count; i++)
            {
                if (turn[i] < 0.0)
                {
                    folded = folded < 0 ? i : folded;

                    if (i + 1 == tried.Count || turn[i + 1] >= 0.0)
                    {
                        more.Add(0.5 * (tried[folded] + tried[i]));
                        folded = -1;
                    }
                }
                else if (
                    i > 0
                    && i + 1 < tried.Count
                    && turn[i] < 0.5
                    && turn[i] < turn[i - 1]
                    && turn[i] <= turn[i + 1]
                )
                {
                    double low = tried[i - 1];
                    double high = tried[i + 1];

                    for (int k = 0; k < 40; k++)
                    {
                        double a = low + (high - low) / 3.0;
                        double b = high - (high - low) / 3.0;

                        if (Turn(a) < Turn(b))
                        {
                            high = b;
                        }
                        else
                        {
                            low = a;
                        }
                    }

                    more.Add(low);
                }
            }

            tried.AddRange(more);
            tried.Sort();
            return tried;
        }

        private double Turn(double t) => Bend(t, out _, out _);

        // Below nought how much nearer than the distance the spline comes to the offset's point at a parameter; else what the
        // spline past the point's own arc has to spare, as far as half the distance: the points tried lie no further apart.
        private double Spare(double t)
        {
            double most = _nearer + 0.5 * Math.Abs(_distance);
            double best = most;
            Own(t);
            Near(Moved(t, 0), 1, 0, _stray.Length, ref best);
            return best - _nearer;
        }

        // The square of a point's distance from the box of a node.
        private double Away(GeoPoint3 q, int node)
        {
            double dx = Math.Max(0.0, Math.Max(_box[6 * node] - q.X, q.X - _box[6 * node + 3]));
            double dy = Math.Max(0.0, Math.Max(_box[6 * node + 1] - q.Y, q.Y - _box[6 * node + 4]));
            double dz = Math.Max(0.0, Math.Max(_box[6 * node + 2] - q.Z, q.Z - _box[6 * node + 5]));
            return dx * dx + dy * dy + dz * dz;
        }

        // Lowers best to the distance of the spline from q over the stretches from first to end, the nearer half first.
        private void Near(GeoPoint3 q, int node, int first, int end, ref double best)
        {
            if ((first >= _from && end <= _until) || Away(q, node) >= best * best)
            {
                return;
            }

            if (end - first > 1)
            {
                int middle = (first + end) / 2;

                if (Away(q, 2 * node) <= Away(q, 2 * node + 1))
                {
                    Near(q, 2 * node, first, middle, ref best);
                    Near(q, 2 * node + 1, middle, end, ref best);
                }
                else
                {
                    Near(q, 2 * node + 1, middle, end, ref best);
                    Near(q, 2 * node, first, middle, ref best);
                }

                return;
            }

            double share = Share(q, first);

            if (Along(first, share).DistanceTo(q) - _stray[first] >= best)
            {
                return;
            }

            // On the spline itself: from the chain's nearest point, to where the line to q is square to the spline.
            best = Math.Min(best, Math.Min(_p[first].DistanceTo(q), _p[end].DistanceTo(q)));
            double t = _t[first] + (_t[end] - _t[first]) * share;

            for (int i = 0; i < 8; i++)
            {
                _nurbs.Evaluate(t, out GeoPoint3 at, out GeoVector3 d1, out GeoVector3 d2);
                best = Math.Min(best, at.DistanceTo(q));
                GeoVector3 to = q.GetVectorTo(at);
                double down = d1.DotProduct(d1) + to.DotProduct(d2);

                if (!(down > 0.0))
                {
                    break;
                }

                double next = Math.Min(_t[end], Math.Max(_t[first], t - to.DotProduct(d1) / down));

                if (Math.Abs(next - t) <= 1E-12 * (_t[end] - _t[first]))
                {
                    break;
                }

                t = next;
            }
        }

        // The share along a stretch of the chain of its point nearest another.
        private double Share(GeoPoint3 q, int i)
        {
            GeoVector3 along = _p[i].GetVectorTo(_p[i + 1]);
            double length = along.DotProduct(along);
            return length > 0.0 ? Math.Min(1.0, Math.Max(0.0, _p[i].GetVectorTo(q).DotProduct(along) / length)) : 0.0;
        }

        private GeoPoint3 Along(int i, double share) => _p[i].Add(_p[i].GetVectorTo(_p[i + 1]).Multiply(share));

        // The box of the stretches from first to end, each with how far the spline strays from it, in the node's place.
        private void Build(int node, int first, int end)
        {
            if (end - first > 1)
            {
                int middle = (first + end) / 2;
                Build(2 * node, first, middle);
                Build(2 * node + 1, middle, end);

                for (int a = 0; a < 3; a++)
                {
                    _box[6 * node + a] = Math.Min(_box[12 * node + a], _box[12 * node + 6 + a]);
                    _box[6 * node + 3 + a] = Math.Max(_box[12 * node + 3 + a], _box[12 * node + 9 + a]);
                }

                return;
            }

            GeoPoint3 p = _p[first];
            GeoPoint3 q = _p[end];
            double stray = _stray[first];
            _box[6 * node] = Math.Min(p.X, q.X) - stray;
            _box[6 * node + 1] = Math.Min(p.Y, q.Y) - stray;
            _box[6 * node + 2] = Math.Min(p.Z, q.Z) - stray;
            _box[6 * node + 3] = Math.Max(p.X, q.X) + stray;
            _box[6 * node + 4] = Math.Max(p.Y, q.Y) + stray;
            _box[6 * node + 5] = Math.Max(p.Z, q.Z) + stray;
        }
    }
}
