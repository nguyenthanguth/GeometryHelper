using System;
using System.Collections.Generic;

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

        private readonly AcisSurface _surface;
        private readonly int _orientation;
        private readonly List<Step> _steps = new List<Step>();
        private readonly HashSet<int> _seamSteps = new HashSet<int>();
        private readonly double? _seamU;
        private readonly double? _seamV;

        internal AcisTrimmedFace(AcisFrameFace face)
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
        private List<Crossing> Crossings(bool constantU, double value)
        {
            var crossings = new List<Crossing>();
            double period = constantU ? _surface.UPeriod : _surface.VPeriod;

            // A hair to one side, so that no vertex lies on the line.
            value += 1.234E-9;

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
                double u = step.U0;
                double v = step.V0;

                for (int i = 0; i < 40; i++)
                {
                    double t = 0.5 * (low + high);
                    u = step.U0;
                    v = step.V0;

                    if (!_surface.TryParam(step.Piece.At(t), ref u, ref v))
                    {
                        break;
                    }

                    double here = a + Near(constantU ? u : v, from, period) - from;

                    if ((here < 0.0) == (a < 0.0))
                    {
                        low = t;
                    }
                    else
                    {
                        high = t;
                    }
                }

                // With the face on the left of its loops, a loop running to greater u has the face at greater v.
                double turn = change * step.Sense * _orientation;
                crossings.Add(new Crossing(constantU ? v : u, constantU ? turn > 0.0 : turn < 0.0));
            }

            // An edge walked both ways, a slit in the face, is crossed in and out at one place: neither counts.
            for (int i = crossings.Count - 1; i > 0; i--)
            {
                for (int j = i - 1; j >= 0; j--)
                {
                    if (
                        crossings[i].Enters != crossings[j].Enters
                        && Math.Abs(crossings[i].At - crossings[j].At) <= 1E-7 * (1.0 + Math.Abs(crossings[i].At))
                    )
                    {
                        crossings.RemoveAt(i);
                        crossings.RemoveAt(j);
                        i--;
                        break;
                    }
                }
            }

            return crossings;
        }

        /// <summary>The parts of the line of constant u (or v) that lie on the face, as ranges of the other parameter.</summary>
        internal List<KeyValuePair<double, double>> Intervals(bool constantU, double value)
        {
            var parts = new List<KeyValuePair<double, double>>();
            double period = constantU ? _surface.VPeriod : _surface.UPeriod;
            Bounds(!constantU, out double min, out double max);
            List<Crossing> crossings = Crossings(constantU, value);

            if (crossings.Count == 0)
            {
                if (Contains(constantU ? value : double.NaN, constantU ? double.NaN : value))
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
            // tells which.
            foreach (Step step in _steps)
            {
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
            double period = ofU ? _surface.UPeriod : _surface.VPeriod;
            double? seam = ofU ? _seamU : _seamV;
            Bounds(ofU, out double min, out double max);
            whole = false;

            var covered = new List<KeyValuePair<double, double>>();

            foreach (Step step in _steps)
            {
                double a = ofU ? step.U0 : step.V0;
                double b = ofU ? step.U1 : step.V1;
                double low = Math.Min(a, b);
                double high = Math.Max(a, b);

                if (period > 0.0)
                {
                    double shift = period * Math.Floor(low / period);
                    low -= shift;
                    high -= shift;

                    if (high > period)
                    {
                        covered.Add(new KeyValuePair<double, double>(0.0, high - period));
                        high = period;
                    }
                }

                covered.Add(new KeyValuePair<double, double>(low, high));
            }

            covered.Sort((a, b) => a.Key != b.Key ? a.Key.CompareTo(b.Key) : a.Value.CompareTo(b.Value));

            if (period > 0.0)
            {
                from = 0.0;
                to = period;
                double widest = 0.0;
                double reach = covered.Count == 0 ? 0.0 : covered[0].Value;

                for (int i = 1; i <= covered.Count; i++)
                {
                    double next = i < covered.Count ? covered[i].Key : covered[0].Key + period;
                    double gap = next - reach;

                    // A gap the face does not reach into bounds it.
                    if (gap > 1E-6 && gap > widest && Intervals(ofU, reach + 0.5 * gap).Count == 0)
                    {
                        widest = gap;
                        from = next - period * Math.Floor(next / period);
                        to = from + period - gap;
                    }

                    if (i < covered.Count)
                    {
                        reach = Math.Max(reach, covered[i].Value);
                    }
                }

                if (widest == 0.0)
                {
                    if (seam.HasValue)
                    {
                        from = seam.Value;
                        to = from + period;
                    }
                    else
                    {
                        whole = true;
                    }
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

            for (int k = 1; k <= count; k++)
            {
                if (whole)
                {
                    double start = _surface is AcisSphereSurface || _surface is AcisTorusSurface ? 0.5 : 0.0;
                    yield return (ofU ? _surface.UPeriod : _surface.VPeriod) * (start + (double)k / count);
                }
                else
                {
                    yield return from + (to - from) * k / (count + 1);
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
            return Math.Max(1, (int)Math.Round(count * (to - from) / Turn, MidpointRounding.AwayFromZero));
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
                    alongU = Share(false, density.V);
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
                    foreach (KeyValuePair<double, double> part in Intervals(constantU, at))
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

        /// <summary>
        /// Gives the points inside the face where its surface reaches farthest along a direction, the edges aside.
        /// </summary>
        internal void Reach(AcisVec direction, Action<AcisVec> take)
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

                    if (Math.Abs(up) > 1.0 - 1E-12)
                    {
                        // Along the axis the farthest points are the two circles on top and below the tube.
                        foreach (double v in new[] { Math.PI / 2.0, 3.0 * Math.PI / 2.0 })
                        {
                            List<KeyValuePair<double, double>> parts = Intervals(false, v);

                            if (parts.Count > 0)
                            {
                                take(torus.Point(parts[0].Key, v));
                            }
                        }

                        break;
                    }

                    double turn = torus.FarthestU(unit);

                    foreach (double u in new[] { turn, turn + Math.PI })
                    {
                        double v = Math.Atan2(up, unit.Dot(torus.Out(u)));

                        foreach (double at in new[] { v, v + Math.PI })
                        {
                            if (Contains(u, at))
                            {
                                take(torus.Point(u, at));
                            }
                        }
                    }

                    break;
                }
                case AcisSplineSurface spline:
                    // AutoCAD bounds a spline face by the control points of its surface, not by the surface.
                    foreach (AcisVec point in spline.ControlPoints)
                    {
                        take(point);
                    }

                    break;
            }
        }
    }
}
