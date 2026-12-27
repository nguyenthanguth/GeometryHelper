using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>How many isolines a face is drawn with, each way.</summary>
    internal readonly struct AcisDensity
    {
        private AcisDensity(int u, int v, bool surface)
        {
            U = u;
            V = v;
            IsSurface = surface;
        }

        internal int U { get; }

        internal int V { get; }

        internal bool IsSurface { get; }

        /// <summary>A solid or a region, drawn by the drawing's ISOLINES.</summary>
        internal static AcisDensity Solid(int isolines) => new AcisDensity(isolines, isolines, false);

        /// <summary>A surface, drawn by its own U and V isolines (groups 71 and 72).</summary>
        internal static AcisDensity Surface(int u, int v) => new AcisDensity(u, v, true);
    }

    /// <summary>
    /// A face in the parameters of its surface: its loops as short steps in <c>(u, v)</c>, against which a line of constant
    /// <c>u</c> or <c>v</c> is cut to the parts that lie on the face, the face on the left of its loops as seen from outside.
    /// </summary>
    internal sealed class AcisTrimmedFace
    {
        private const double Turn = 2.0 * Math.PI;

        // The most steps the loops of one face are cut into; broken data stops here.
        private const int MaxSteps = 200000;

        // How far to one side of a line it is cut, so that no vertex lies on it.
        private const double Hair = 1.234E-9;

        private readonly struct Step
        {
            internal Step(AcisPiece piece, int sense, double t0, double t1, double u0, double v0, double u1, double v1)
            {
                Piece = piece;
                Sense = sense;
                T0 = t0;
                T1 = t1;
                U0 = u0;
                V0 = v0;
                U1 = u1;
                V1 = v1;
            }

            internal readonly AcisPiece Piece;
            internal readonly int Sense;
            internal readonly double T0;
            internal readonly double T1;
            internal readonly double U0;
            internal readonly double V0;
            internal readonly double U1;
            internal readonly double V1;
        }

        private readonly struct Crossing
        {
            internal Crossing(double at, bool enters)
            {
                At = at;
                Enters = enters;
            }

            internal readonly double At;

            /// <summary>Whether the line goes into the face here, as its parameter grows.</summary>
            internal readonly bool Enters;
        }

        private sealed class FaceRange
        {
            internal double From;
            internal double To;
            internal bool Whole;
        }

        private readonly AcisSurface _surface;
        private readonly int _orientation;
        private readonly List<Step> _steps = new List<Step>();

        // The steps that start at a corner of the loops, once asked for.
        private List<Step> _corners;
        private readonly HashSet<int> _seamSteps = new HashSet<int>();
        private readonly double? _seamU;
        private readonly double? _seamV;
        private List<AcisPiece> _patch;
        private readonly FaceRange[] _ranges = new FaceRange[2];
        private readonly List<double>[] _along = new List<double>[2];

        internal AcisTrimmedFace(AcisFrameFace face, AcisFrame frame)
        {
            _surface = face.Surface;
            _orientation = _surface.Inward != face.Reversed ? -1 : 1;
            var first = new Dictionary<AcisFrameEdge, KeyValuePair<int, int>>();

            foreach (List<AcisCoedge> loop in face.Loops)
            {
                foreach (AcisCoedge coedge in loop)
                {
                    AcisPiece piece = coedge.Edge.Piece;

                    if (piece == null)
                    {
                        continue;
                    }

                    int from = _steps.Count;
                    Walk(piece, coedge.Reversed ? -1 : 1);
                    frame.Walk(_steps.Count - from);
                    var walked = new KeyValuePair<int, int>(from, _steps.Count);

                    if (!first.TryGetValue(coedge.Edge, out KeyValuePair<int, int> before))
                    {
                        first.Add(coedge.Edge, walked);
                        continue;
                    }

                    // An edge a face uses twice is its seam: where it runs at one u (or v), the face starts there.
                    if (IsSeam(true, before, walked, out double u))
                    {
                        _seamU = u;
                    }
                    else if (IsSeam(false, before, walked, out double v))
                    {
                        _seamV = v;
                    }
                    else
                    {
                        continue;
                    }

                    // The two ways along a seam cross a line at one place, one in and one out: neither counts.
                    for (int i = before.Key; i < before.Value; i++)
                    {
                        _seamSteps.Add(i);
                    }

                    for (int i = walked.Key; i < walked.Value; i++)
                    {
                        _seamSteps.Add(i);
                    }
                }
            }

            _seamU = Bounding(true, _seamU);
            _seamV = Bounding(false, _seamV);
        }

        // A seam a face starts at runs right across it. An edge walked both ways that ends within the face, as one imprinted
        // on it, is a slit: the face goes round behind its ends and starts where a face without a seam does.
        private double? Bounding(bool ofU, double? seam)
        {
            if (!seam.HasValue)
            {
                return null;
            }

            double walked = 0.0;
            double across = 0.0;

            for (int i = 0; i < _steps.Count; i++)
            {
                if (_seamSteps.Contains(i))
                {
                    walked += 0.5 * Math.Abs(ofU ? _steps[i].V1 - _steps[i].V0 : _steps[i].U1 - _steps[i].U0);
                }
            }

            foreach (KeyValuePair<double, double> part in Intervals(ofU, seam.Value))
            {
                across += part.Value - part.Key;
            }

            return walked < 0.98 * across ? null : seam;
        }

        // Whether both walks of an edge stay at one u (or v) of a closed surface, the ends aside, where a pole says nothing;
        // the value is the middle one of what they give.
        private bool IsSeam(bool ofU, KeyValuePair<int, int> one, KeyValuePair<int, int> other, out double at)
        {
            double period = ofU ? _surface.UPeriod : _surface.VPeriod;
            at = 0.0;

            if (!(period > 0.0))
            {
                return false;
            }

            var values = new List<double>();

            foreach (KeyValuePair<int, int> walk in new[] { one, other })
            {
                for (int i = walk.Key + 1; i < walk.Value - 1; i++)
                {
                    double value = ofU ? _steps[i].U1 : _steps[i].V1;
                    values.Add(values.Count == 0 ? value : Near(value, values[0], period));
                }
            }

            if (values.Count == 0)
            {
                return false;
            }

            values.Sort();
            at = values[values.Count / 2];
            double slack = 1E-3 * period;

            return at - values[0] <= slack && values[values.Count - 1] - at <= slack;
        }

        private int Samples(AcisPiece piece)
        {
            if (piece.Spline != null)
            {
                return Math.Max(36, Math.Min(2000, 3 * (piece.Spline.Points.Count - piece.Spline.Degree)));
            }

            return piece.Conic.IsLine ? 8 : Math.Max(4, (int)Math.Ceiling((piece.T1 - piece.T0) / (Math.PI / 36.0)));
        }

        private void Walk(AcisPiece piece, int sense)
        {
            int count = Samples(piece);
            double u = 0.0;
            double v = 0.0;
            double t = piece.T0;
            bool known = _surface.TryParam(piece.At(t), ref u, ref v);

            for (int i = 1; i <= count && _steps.Count < MaxSteps; i++)
            {
                double next = piece.T0 + (piece.T1 - piece.T0) * i / count;
                double nu = u;
                double nv = v;
                bool nextKnown = _surface.TryParam(piece.At(next), ref nu, ref nv);
                Add(piece, sense, t, next, u, v, known, nu, nv, nextKnown, 0);
                t = next;
                u = nu;
                v = nv;
                known = nextKnown;
            }
        }

        private static double Near(double value, double to, double period) =>
            period > 0.0 ? to + Math.IEEERemainder(value - to, period) : value;

        private void Add(
            AcisPiece piece,
            int sense,
            double t0,
            double t1,
            double u0,
            double v0,
            bool known0,
            double u1,
            double v1,
            bool known1,
            int depth
        )
        {
            // At a pole u says nothing: the step ends at the u it came from.
            if (!known0 && !known1)
            {
                return;
            }

            u0 = known0 ? u0 : u1;
            u1 = known1 ? Near(u1, u0, _surface.UPeriod) : u0;
            v1 = Near(v1, v0, _surface.VPeriod);
            bool wide =
                (_surface.UPeriod == Turn && Math.Abs(u1 - u0) > 0.2)
                || (_surface.VPeriod == Turn && Math.Abs(v1 - v0) > 0.2);

            if (wide && depth < 24 && _steps.Count < MaxSteps)
            {
                double t = 0.5 * (t0 + t1);
                double u = u0;
                double v = v0;
                bool known = _surface.TryParam(piece.At(t), ref u, ref v);
                Add(piece, sense, t0, t, u0, v0, true, u, v, known, depth + 1);
                Add(piece, sense, t, t1, u, v, known, u1, v1, true, depth + 1);
                return;
            }

            // A step that still jumps passes through a pole: it crosses no line.
            if (!wide)
            {
                _steps.Add(new Step(piece, sense, t0, t1, u0, v0, u1, v1));
            }
        }

        // The crossings of the loops with the line of constant u (or v) at a value.
        private List<Crossing> Crossings(bool constantU, double value, double hair = Hair)
        {
            var crossings = new List<Crossing>();
            double period = constantU ? _surface.UPeriod : _surface.VPeriod;

            // The parameters of a spline come from an iteration that rests at a ten-thousand-millionth of its range.
            Bounds(constantU, out double least, out double most);
            double close = _surface is AcisSplineSurface ? 1E-10 * (most - least) : 1E-13 * (1.0 + Math.Abs(value));

            value += hair;

            for (int index = 0; index < _steps.Count; index++)
            {
                if (_seamSteps.Contains(index))
                {
                    continue;
                }

                Step step = _steps[index];
                double from = constantU ? step.U0 : step.V0;
                double change = (constantU ? step.U1 : step.V1) - from;
                double a = period > 0.0 ? Math.IEEERemainder(from - value, period) : from - value;

                if ((a < 0.0) == (a + change < 0.0))
                {
                    continue;
                }

                double low = step.T0;
                double high = step.T1;
                double atLow = a;
                double atHigh = a + change;
                double u = step.U0;
                double v = step.V0;
                int kept = 0;

                // By the chord between the two ends, an end that stays twice counted half (the Illinois rule).
                for (int i = 0; i < 40; i++)
                {
                    double share = atLow / (atLow - atHigh);
                    double t = low + (high - low) * (share > 0.0 && share < 1.0 ? share : 0.5);
                    u = step.U0;
                    v = step.V0;

                    if (!_surface.TryParam(step.Piece.At(t), ref u, ref v))
                    {
                        break;
                    }

                    double here = a + Near(constantU ? u : v, from, period) - from;

                    if (Math.Abs(here) <= close || t <= low || t >= high)
                    {
                        break;
                    }

                    if ((here < 0.0) == (a < 0.0))
                    {
                        low = t;
                        atLow = here;
                        atHigh = kept > 0 ? 0.5 * atHigh : atHigh;
                        kept = 1;
                    }
                    else
                    {
                        high = t;
                        atHigh = here;
                        atLow = kept < 0 ? 0.5 * atLow : atLow;
                        kept = -1;
                    }
                }

                // With the face on the left of its loops, a loop running to greater u has the face at greater v.
                double turn = change * step.Sense * _orientation;
                crossings.Add(new Crossing(constantU ? v : u, constantU ? turn > 0.0 : turn < 0.0));
            }

            // An edge walked both ways, a slit in the face, is crossed in and out at one place: neither counts.
            crossings.Sort((x, y) => x.At != y.At ? x.At.CompareTo(y.At) : x.Enters.CompareTo(y.Enters));
            var left = new List<Crossing>(crossings.Count);

            foreach (Crossing crossing in crossings)
            {
                Crossing before = left.Count > 0 ? left[left.Count - 1] : default(Crossing);

                if (
                    left.Count > 0
                    && before.Enters != crossing.Enters
                    && crossing.At - before.At <= 1E-7 * (1.0 + Math.Abs(crossing.At))
                )
                {
                    left.RemoveAt(left.Count - 1);
                }
                else
                {
                    left.Add(crossing);
                }
            }

            return left;
        }

        /// <summary>The parts of the line of constant u (or v) that lie on the face, as ranges of the other parameter.</summary>
        internal List<KeyValuePair<double, double>> Intervals(bool constantU, double value, double hair = Hair)
        {
            var parts = new List<KeyValuePair<double, double>>();
            double period = constantU ? _surface.VPeriod : _surface.UPeriod;
            Bounds(!constantU, out double min, out double max);
            List<Crossing> crossings = Crossings(constantU, value, hair);

            if (crossings.Count == 0)
            {
                // Asked on the side the line is cut on: a line along an edge of the face, as the meridian of a sphere in the
                // side of a box added to it, is on neither side of it as it stands.
                if (Contains(constantU ? value + hair : double.NaN, constantU ? double.NaN : value + hair))
                {
                    if (period > 0.0)
                    {
                        parts.Add(new KeyValuePair<double, double>(0.0, period));
                    }
                    else if (!double.IsInfinity(min) && !double.IsInfinity(max))
                    {
                        parts.Add(new KeyValuePair<double, double>(min, max));
                    }
                }

                return parts;
            }

            if (period > 0.0)
            {
                for (int i = 0; i < crossings.Count; i++)
                {
                    double at = crossings[i].At - period * Math.Floor(crossings[i].At / period);
                    crossings[i] = new Crossing(at, crossings[i].Enters);
                }
            }

            crossings.Sort((a, b) => a.At != b.At ? a.At.CompareTo(b.At) : a.Enters.CompareTo(b.Enters));

            if (period > 0.0)
            {
                for (int i = 0; i < crossings.Count; i++)
                {
                    if (!crossings[i].Enters)
                    {
                        continue;
                    }

                    // Where the next crossing leaves, the part between is on the face.
                    Crossing other = crossings[(i + 1) % crossings.Count];

                    if (!other.Enters)
                    {
                        double end = i + 1 >= crossings.Count ? other.At + period : other.At;
                        parts.Add(new KeyValuePair<double, double>(crossings[i].At, end));
                    }
                }

                return parts;
            }

            double open = crossings[0].Enters ? double.NaN : min;

            foreach (Crossing crossing in crossings)
            {
                if (crossing.Enters)
                {
                    open = crossing.At;
                }
                else
                {
                    if (!double.IsNaN(open) && !double.IsInfinity(open))
                    {
                        parts.Add(new KeyValuePair<double, double>(open, crossing.At));
                    }

                    open = double.NaN;
                }
            }

            if (!double.IsNaN(open) && !double.IsInfinity(max))
            {
                parts.Add(new KeyValuePair<double, double>(open, max));
            }

            return parts;
        }

        private void Bounds(bool ofU, out double min, out double max)
        {
            if (!ofU)
            {
                min = _surface.VMin;
                max = _surface.VMax;
            }
            else if (_surface is AcisSplineSurface spline)
            {
                min = spline.UMin;
                max = spline.UMax;
            }
            else
            {
                min = double.NegativeInfinity;
                max = double.PositiveInfinity;
            }
        }

        // Whether the point (u, v) lies on the face, from the nearest crossing of the line through it; NaN for a parameter the
        // whole line of which is asked about.
        internal bool Contains(double u, double v)
        {
            if (_steps.Count == 0)
            {
                return true;
            }

            if (!double.IsNaN(v) && Side(false, v, double.IsNaN(u) ? 0.0 : u, out bool inside))
            {
                return inside;
            }

            if (!double.IsNaN(u) && Side(true, u, double.IsNaN(v) ? 0.0 : v, out inside))
            {
                return inside;
            }

            // Neither line meets a loop: along the one asked about the face is all or nothing, and a line that crosses a loop
            // tells which. A step of a seam crosses none that counts; broken data may have no other, so a few are asked.
            int asked = 0;

            for (int i = 0; i < _steps.Count && asked < 64; i++)
            {
                if (_seamSteps.Contains(i))
                {
                    continue;
                }

                asked++;
                Step step = _steps[i];

                if (!double.IsNaN(u) && step.V0 != step.V1 && Side(false, 0.5 * (step.V0 + step.V1), u, out inside))
                {
                    return inside;
                }

                if (!double.IsNaN(v) && step.U0 != step.U1 && Side(true, 0.5 * (step.U0 + step.U1), v, out inside))
                {
                    return inside;
                }
            }

            return true;
        }

        private bool Side(bool constantU, double value, double at, out bool inside)
        {
            double period = constantU ? _surface.VPeriod : _surface.UPeriod;
            double ahead = double.PositiveInfinity;
            double behind = double.NegativeInfinity;
            bool aheadEnters = false;
            bool behindEnters = false;
            List<Crossing> crossings = Crossings(constantU, value);

            foreach (Crossing crossing in crossings)
            {
                double off = crossing.At - at;

                if (period > 0.0)
                {
                    off -= period * Math.Floor(off / period);
                }

                if (off >= 0.0 && off < ahead)
                {
                    ahead = off;
                    aheadEnters = crossing.Enters;
                }
                else if (off < 0.0 && off > behind)
                {
                    behind = off;
                    behindEnters = crossing.Enters;
                }
            }

            inside = double.IsPositiveInfinity(ahead) ? behindEnters : !aheadEnters;
            return crossings.Count > 0;
        }

        /// <summary>
        /// The range of u (or v) the face spans, and whether it is a whole turn that starts nowhere in particular.
        /// </summary>
        internal void Range(bool ofU, out double from, out double to, out bool whole)
        {
            FaceRange known = _ranges[ofU ? 0 : 1];

            if (known == null)
            {
                known = new FaceRange();
                Span(ofU, out known.From, out known.To, out known.Whole);
                _ranges[ofU ? 0 : 1] = known;
            }

            from = known.From;
            to = known.To;
            whole = known.Whole;
        }

        // How far the loops turn back in u (or v) between the ends of two steps, which the steps alone would cut off.
        private void Turns(bool ofU, List<KeyValuePair<double, double>> covered)
        {
            double period = ofU ? _surface.UPeriod : _surface.VPeriod;

            for (int i = 1; i < _steps.Count; i++)
            {
                Step one = _steps[i - 1];
                Step other = _steps[i];

                if (one.Piece != other.Piece || one.T1 != other.T0)
                {
                    continue;
                }

                double a = ofU ? one.U0 : one.V0;
                double middle = ofU ? one.U1 : one.V1;
                double b = middle + (ofU ? other.U1 - other.U0 : other.V1 - other.V0);
                double side = middle > a ? 1.0 : -1.0;

                // An edge along u (or v) wavers by less than anything drawn.
                if (!((middle - a) * side > 1E-5 && (middle - b) * side > 1E-5))
                {
                    continue;
                }

                double low = one.T0;
                double high = other.T1;
                double farthest = middle;

                double Side(double t)
                {
                    double u = one.U1;
                    double v = one.V1;
                    double here = _surface.TryParam(one.Piece.At(t), ref u, ref v)
                        ? Near(ofU ? u : v, middle, period)
                        : middle;
                    farthest = here * side > farthest * side ? here : farthest;
                    return here * side;
                }

                for (int k = 0; k < 20; k++)
                {
                    double t0 = low + (high - low) / 3.0;
                    double t1 = high - (high - low) / 3.0;

                    if (Side(t0) < Side(t1))
                    {
                        low = t0;
                    }
                    else
                    {
                        high = t1;
                    }
                }

                covered.Add(new KeyValuePair<double, double>(Math.Min(middle, farthest), Math.Max(middle, farthest)));
            }
        }

        private void Span(bool ofU, out double from, out double to, out bool whole)
        {
            double period = ofU ? _surface.UPeriod : _surface.VPeriod;
            double? seam = ofU ? _seamU : _seamV;
            Bounds(ofU, out double min, out double max);
            whole = false;

            var covered = new List<KeyValuePair<double, double>>();

            foreach (Step step in _steps)
            {
                double a = ofU ? step.U0 : step.V0;
                double b = ofU ? step.U1 : step.V1;
                covered.Add(new KeyValuePair<double, double>(Math.Min(a, b), Math.Max(a, b)));
            }

            Turns(ofU, covered);

            if (period > 0.0)
            {
                for (int i = covered.Count - 1; i >= 0; i--)
                {
                    double low = covered[i].Key;
                    double high = covered[i].Value;
                    double shift = period * Math.Floor(low / period);
                    low -= shift;
                    high -= shift;

                    if (high > period)
                    {
                        covered.Add(new KeyValuePair<double, double>(0.0, high - period));
                        high = period;
                    }

                    covered[i] = new KeyValuePair<double, double>(low, high);
                }
            }

            covered.Sort((a, b) => a.Key != b.Key ? a.Key.CompareTo(b.Key) : a.Value.CompareTo(b.Value));

            if (period > 0.0)
            {
                from = 0.0;
                to = period;
                whole = true;
                var gaps = new List<KeyValuePair<double, double>>();
                double reach = covered.Count == 0 ? 0.0 : covered[0].Value;

                for (int i = 1; i <= covered.Count; i++)
                {
                    double next = i < covered.Count ? covered[i].Key : covered[0].Key + period;

                    if (next - reach > 1E-6)
                    {
                        gaps.Add(new KeyValuePair<double, double>(next, next - reach));
                    }

                    if (i < covered.Count)
                    {
                        reach = Math.Max(reach, covered[i].Value);
                    }
                }

                gaps.Sort((a, b) => a.Value != b.Value ? b.Value.CompareTo(a.Value) : a.Key.CompareTo(b.Key));

                // The widest gap the face does not reach into bounds it; those of broken data are not all asked.
                for (int i = 0; i < gaps.Count && i < 64; i++)
                {
                    double gap = gaps[i].Value;

                    if (Intervals(ofU, gaps[i].Key - 0.5 * gap).Count == 0)
                    {
                        from = gaps[i].Key - period * Math.Floor(gaps[i].Key / period);
                        to = from + period - gap;
                        whole = false;
                        return;
                    }
                }

                if (seam.HasValue)
                {
                    from = seam.Value;
                    to = from + period;
                    whole = false;
                }

                return;
            }

            from = double.PositiveInfinity;
            to = double.NegativeInfinity;

            foreach (KeyValuePair<double, double> part in covered)
            {
                from = Math.Min(from, part.Key);
                to = Math.Max(to, part.Value);
            }

            if (covered.Count == 0)
            {
                from = min;
                to = max;
                return;
            }

            // Past the loops the face may run on to a pole, an apex or the edge of its surface.
            double slack = 1E-6 * Math.Max(1.0, to - from);

            if (!double.IsInfinity(min) && from - min > slack && Intervals(ofU, 0.5 * (min + from)).Count > 0)
            {
                from = min;
            }

            if (!double.IsInfinity(max) && max - to > slack && Intervals(ofU, 0.5 * (to + max)).Count > 0)
            {
                to = max;
            }
        }

        // Evenly: a whole turn from where AutoCAD starts it, which an odd count shows (half way round on a sphere and a torus,
        // at nought on a cone and a cylinder); a range with a line short of each end.
        private IEnumerable<double> Places(bool ofU, int count)
        {
            if (count <= 0)
            {
                yield break;
            }

            Range(ofU, out double from, out double to, out bool whole);

            if (double.IsInfinity(from) || double.IsInfinity(to))
            {
                yield break;
            }

            // A face turned about an axis is divided by its angle, which a spline's parameter is not quite.
            double first = ofU ? from : _surface.AngleOf(from);
            double last = ofU ? to : _surface.AngleOf(to);

            for (int k = 1; k <= count; k++)
            {
                if (whole)
                {
                    double start = _surface is AcisSphereSurface || _surface is AcisTorusSurface ? 0.5 : 0.0;
                    double at = (ofU ? _surface.UPeriod : _surface.VPeriod) * (start + (double)k / count);
                    yield return ofU ? at : _surface.AtAngle(at);
                }
                else
                {
                    double at = first + (last - first) * k / (count + 1);
                    yield return ofU ? at : _surface.AtAngle(at);
                }
            }
        }

        // The share of a count an angle takes, as AutoCAD rounds it: at least one line.
        private int Share(bool ofU, int count)
        {
            if (count <= 0)
            {
                return 0;
            }

            Range(ofU, out double from, out double to, out _);

            // Half a line counts as one. On a cylinder, a cone or a sphere the last digit of the angle decides, in AutoCAD as
            // here (a quarter turn is 7 of 30 lines on the rounded edge of a box, 2 of 6 on a turned quarter); a torus has 8.
            double share = count * (to - from) / Turn + (_surface is AcisTorusSurface ? 1E-6 : 0.0);
            return Math.Max(1, (int)Math.Round(share, MidpointRounding.AwayFromZero));
        }

        /// <summary>The isolines of the face, cut to it: those of constant u first, then those of constant v.</summary>
        internal IEnumerable<AcisPiece> Isolines(AcisDensity density)
        {
            int alongV; // lines of constant u
            int alongU; // lines of constant v

            switch (_surface)
            {
                case AcisConeSurface _:
                    alongV = Share(true, density.U);
                    alongU = density.IsSurface ? density.V : 0;
                    break;
                case AcisSphereSurface _:
                    alongV = Share(true, density.U);
                    alongU =
                        density.IsSurface ? density.V
                        : density.U > 0 ? 2 * (3 * density.U / 8) + 1
                        : 0;
                    break;
                case AcisTorusSurface _:
                    alongV = Share(true, density.U);
                    // An apple or a lemon runs from tip to tip, not round its tube.
                    alongU = _surface.VPeriod > 0.0 ? Share(false, density.V) : density.V;
                    break;
                case AcisSplineSurface _:
                    // A solid's spline face has four lines fewer each way than ISOLINES; a surface as many as its U and V.
                    alongV = density.IsSurface ? density.V : Math.Max(0, density.U - 4);
                    alongU = density.IsSurface ? density.U : Math.Max(0, density.V - 4);
                    break;
                default:
                    // A flat face of a solid has none; a flat surface U lines along its u and V along its v.
                    alongV = density.IsSurface ? density.V : 0;
                    alongU = density.IsSurface ? density.U : 0;
                    break;
            }

            foreach (bool constantU in new[] { true, false })
            {
                foreach (double at in Places(constantU, constantU ? alongV : alongU))
                {
                    foreach (KeyValuePair<double, double> part in Parts(constantU, at))
                    {
                        AcisPiece piece = constantU
                            ? _surface.AlongV(at, part.Key, part.Value)
                            : _surface.AlongU(at, part.Key, part.Value);

                        if (piece != null)
                        {
                            yield return piece;
                        }
                    }
                }
            }
        }

        // The parts of a line to draw: those on the face, and, where the line runs along an edge, the face on one of its sides
        // alone, that part as a line of its own, as AutoCAD 2021 draws it.
        private List<KeyValuePair<double, double>> Parts(bool constantU, double value)
        {
            List<KeyValuePair<double, double>> one = Intervals(constantU, value);

            if (!RunsAlong(constantU, value))
            {
                return CutAtCorners(constantU, value, one);
            }

            // Farther to the other side: the hair the line is cut at is added again where the loops are asked.
            List<KeyValuePair<double, double>> other = Intervals(constantU, value, -100.0 * Hair);
            List<KeyValuePair<double, double>> onlyOne = Apart(one, other, constantU).ToList();
            var parts = Apart(one, onlyOne, constantU).ToList();
            parts.AddRange(onlyOne);
            parts.AddRange(Apart(other, one, constantU));
            return parts;
        }

        // The parts of a line, cut at a corner of the loops they pass through: AutoCAD 2021 draws a meridian through the
        // corner of a cut sphere in two pieces. A line that closes on itself is cut between two corners or more only: a
        // circle through one corner stays one.
        private List<KeyValuePair<double, double>> CutAtCorners(
            bool constantU,
            double value,
            List<KeyValuePair<double, double>> parts
        )
        {
            double period = constantU ? _surface.UPeriod : _surface.VPeriod;
            double other = constantU ? _surface.VPeriod : _surface.UPeriod;

            // A corner is where a step starts that does not carry the one before on along its edge; found once for the face,
            // as every line asks.
            if (_corners == null)
            {
                _corners = _steps.Where((s, i) => i == 0 || _steps[i - 1].Piece != s.Piece).ToList();
            }

            List<double> corners = null;

            foreach (Step step in _corners)
            {
                double off = (constantU ? step.U0 : step.V0) - value;
                off = period > 0.0 ? Math.IEEERemainder(off, period) : off;

                if (Math.Abs(off) <= 1E-5)
                {
                    (corners ?? (corners = new List<double>())).Add(constantU ? step.V0 : step.U0);
                }
            }

            if (corners == null)
            {
                return parts;
            }

            var cut = new List<KeyValuePair<double, double>>(parts.Count);

            foreach (KeyValuePair<double, double> part in parts)
            {
                double from = part.Key;
                double to = part.Value;
                bool closed = other > 0.0 && to - from > other - 1E-3;
                var at = new List<double>();

                // The corners within the part, along it, each once; of a closed one its start is within it too.
                foreach (
                    double corner in corners
                        .Select(c => other > 0.0 ? c - other * Math.Floor((c - from) / other) : c)
                        .OrderBy(c => c)
                )
                {
                    if (
                        (closed || (corner - from > 1E-3 && to - corner > 1E-3))
                        && (at.Count == 0 || corner - at[at.Count - 1] > 1E-3)
                    )
                    {
                        at.Add(corner);
                    }
                }

                if (closed && at.Count > 1 && at[0] + other - at[at.Count - 1] <= 1E-3)
                {
                    at.RemoveAt(at.Count - 1);
                }

                if (at.Count == 0 || (closed && at.Count == 1))
                {
                    cut.Add(part);
                    continue;
                }

                double last = closed ? at[0] : from;

                for (int k = closed ? 1 : 0; k < at.Count; k++)
                {
                    cut.Add(new KeyValuePair<double, double>(last, at[k]));
                    last = at[k];
                }

                cut.Add(new KeyValuePair<double, double>(last, closed ? at[0] + other : to));
            }

            return cut;
        }

        // Whether some edge of the face runs along the line.
        private bool RunsAlong(bool constantU, double value)
        {
            double period = constantU ? _surface.UPeriod : _surface.VPeriod;

            foreach (double at in Along(constantU))
            {
                if (Math.Abs(period > 0.0 ? Math.IEEERemainder(at - value, period) : at - value) < 1E-6)
                {
                    return true;
                }
            }

            return false;
        }

        // The values of u (or v) some step of the loops stays at, found once: most faces have few, and every line asks.
        private List<double> Along(bool ofU)
        {
            List<double> found = _along[ofU ? 0 : 1];

            if (found != null)
            {
                return found;
            }

            found = new List<double>();

            for (int i = 0; i < _steps.Count; i++)
            {
                Step step = _steps[i];
                double from = ofU ? step.U0 : step.V0;
                double to = ofU ? step.U1 : step.V1;

                if (
                    !_seamSteps.Contains(i)
                    && Math.Abs(to - from) < 1E-6
                    && (found.Count == 0 || Math.Abs(from - found[found.Count - 1]) >= 1E-7)
                )
                {
                    found.Add(from);
                }
            }

            _along[ofU ? 0 : 1] = found;
            return found;
        }

        // What of some ranges of a line other ranges do not cover.
        private IEnumerable<KeyValuePair<double, double>> Apart(
            List<KeyValuePair<double, double>> ranges,
            List<KeyValuePair<double, double>> had,
            bool constantU
        )
        {
            double period = constantU ? _surface.VPeriod : _surface.UPeriod;

            foreach (KeyValuePair<double, double> one in ranges)
            {
                var left = new List<KeyValuePair<double, double>> { one };

                foreach (KeyValuePair<double, double> part in had)
                {
                    // A range past the end of a turn stands at its start too.
                    foreach (double turn in period > 0.0 ? new[] { -period, 0.0, period } : new[] { 0.0 })
                    {
                        double from = part.Key + turn;
                        double to = part.Value + turn;

                        for (int i = left.Count - 1; i >= 0; i--)
                        {
                            KeyValuePair<double, double> rest = left[i];

                            if (to <= rest.Key || from >= rest.Value)
                            {
                                continue;
                            }

                            left.RemoveAt(i);

                            if (to < rest.Value)
                            {
                                left.Insert(i, new KeyValuePair<double, double>(to, rest.Value));
                            }

                            if (from > rest.Key)
                            {
                                left.Insert(i, new KeyValuePair<double, double>(rest.Key, from));
                            }
                        }
                    }
                }

                // What is left of a whole turn runs on over the place the turn starts at.
                if (
                    period > 0.0
                    && left.Count > 1
                    && one.Value - one.Key >= period - 1E-9
                    && left[0].Key == one.Key
                    && left[left.Count - 1].Value == one.Value
                )
                {
                    left[left.Count - 1] = new KeyValuePair<double, double>(
                        left[left.Count - 1].Key,
                        left[0].Value + period
                    );
                    left.RemoveAt(0);
                }

                // The two sides of a crossing differ by the hair, over the slope of the edge there.
                foreach (KeyValuePair<double, double> rest in left)
                {
                    if (rest.Value - rest.Key > 1E-4)
                    {
                        yield return rest;
                    }
                }
            }
        }

        /// <summary>
        /// Gives the points inside the face where its surface reaches farthest along a direction, the edges aside; those that
        /// reach no farther than <paramref name="known"/> may be left out.
        /// </summary>
        internal void Reach(AcisVec direction, double known, Action<AcisVec> take)
        {
            switch (_surface)
            {
                case AcisConeSurface cone:
                {
                    double u = cone.FarthestU(direction);

                    foreach (double at in new[] { u, u + Math.PI })
                    {
                        foreach (KeyValuePair<double, double> part in Intervals(true, at))
                        {
                            take(cone.Point(at, part.Key));
                            take(cone.Point(at, part.Value));
                        }
                    }

                    break;
                }
                case AcisSphereSurface sphere:
                {
                    foreach (double side in new[] { 1.0, -1.0 })
                    {
                        AcisVec point = sphere.Center + direction.Unit * (side * sphere.Radius);
                        double u = 0.0;
                        double v = 0.0;

                        if (!sphere.TryParam(point, ref u, ref v))
                        {
                            u = double.NaN;
                        }

                        if (Contains(u, v))
                        {
                            take(point);
                        }
                    }

                    break;
                }
                case AcisTorusSurface torus:
                {
                    AcisVec unit = direction.Unit;
                    double up = unit.Dot(torus.Axis);

                    // The ends of an apple or a lemon, or where the face stops short of them.
                    void Tips(double u)
                    {
                        if (torus.VPeriod == 0.0)
                        {
                            foreach (KeyValuePair<double, double> part in Intervals(true, u))
                            {
                                take(torus.Point(u, part.Key));
                                take(torus.Point(u, part.Value));
                            }
                        }
                    }

                    if (Math.Abs(up) > 1.0 - 1E-12)
                    {
                        // Along the axis the farthest points are the two circles on top and below the tube.
                        foreach (double v in new[] { Math.PI / 2.0, 3.0 * Math.PI / 2.0 })
                        {
                            double within = v > Math.PI && torus.VPeriod == 0.0 ? v - Turn : v;

                            if (within < torus.VMin || within > torus.VMax)
                            {
                                continue;
                            }

                            List<KeyValuePair<double, double>> parts = Intervals(false, within);

                            if (parts.Count > 0)
                            {
                                take(torus.Point(parts[0].Key, v));
                            }
                        }

                        Tips(0.0);
                        break;
                    }

                    double turn = torus.FarthestU(unit);

                    foreach (double u in new[] { turn, turn + Math.PI })
                    {
                        double v = Math.Atan2(up, unit.Dot(torus.Out(u)));
                        Tips(u);

                        foreach (double at in new[] { v, v + Math.PI })
                        {
                            double within = torus.VPeriod > 0.0 ? at : Math.IEEERemainder(at, Turn);

                            if (within >= torus.VMin && within <= torus.VMax && Contains(u, within))
                            {
                                take(torus.Point(u, at));
                            }
                        }
                    }

                    break;
                }
                case AcisSplineSurface spline:
                    if (_patch == null)
                    {
                        Range(true, out double u0, out double u1, out _);
                        Range(false, out double v0, out double v1, out _);
                        _patch = spline.Patch(u0, u1, v0, v1);
                    }

                    // AutoCAD bounds a spline face by the control points of its surface; a turned one by the arcs they run by.
                    foreach (AcisPiece column in _patch)
                    {
                        if (spline.IsTurned)
                        {
                            column.Reach(direction, known, take);
                            continue;
                        }

                        foreach (GeoPoint3 point in column.Spline.Points)
                        {
                            take(new AcisVec(point.X, point.Y, point.Z));
                        }
                    }

                    break;
            }
        }
    }
}
