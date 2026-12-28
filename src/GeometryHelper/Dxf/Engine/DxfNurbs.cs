using System;
using System.Collections.Generic;
using System.Threading;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// A spline as a SPLINE record gives it, walked by its knot value as AutoCAD walks one: its degree, knots, control points
    /// and weights as they are, clamped or not, the curve running from the knot of index degree to that of index count of the
    /// control points.
    /// </summary>
    /// <remarks>
    /// The point and its derivatives are worked out by de Boor's basis functions and their derivatives (Piegl and Tiller,
    /// The NURBS Book, A2.1, A2.3 and A4.2); the length by Gauss-Legendre quadrature of 20 points over each knot span, halved
    /// until the halves agree with the whole to 1E-13 of it, or to 1E-14 of the spline's size. The speed integrated is that of
    /// the control points measured from the middle of their box, so that a spline 1.5E6 from the origin is integrated as one at
    /// the origin: measured from the origin, the derivative is a difference of numbers a million times its size, the halves
    /// never agreed, and the length of one cubic took seconds.
    /// </remarks>
    internal sealed class DxfNurbs
    {
        private static readonly double[] Nodes;
        private static readonly double[] NodeWeights;

        private readonly int _p;
        private readonly double[] _u;
        private readonly GeoPoint3[] _points;
        private readonly double[] _w;
        private readonly bool _rational;

        // The control points less the middle of their box, whose speed is integrated, and the length two halves of a piece may
        // differ by whatever its own: the rounding of a spline of this size.
        private readonly GeoVector3[] _local;
        private readonly double _floor;

        // The lengths to the knots, worked out at the first asking: the spline's data are fixed once made.
        private double[] _knotLengths;
        private double[] _exactKnotLengths;

        // How near the halves of a piece agree with the whole for a length worked out loosely, as for cuts.
        private const double Loose = 1E-9;

        static DxfNurbs()
        {
            const int N = 20;
            Nodes = new double[N];
            NodeWeights = new double[N];

            for (int i = 0; i < N; i++)
            {
                double x = Math.Cos(Math.PI * (i + 0.75) / (N + 0.5));
                double dp = 0.0;

                for (int iteration = 0; iteration < 100; iteration++)
                {
                    double p0 = 1.0;
                    double p1 = x;

                    for (int k = 2; k <= N; k++)
                    {
                        double p2 = ((2.0 * k - 1.0) * x * p1 - (k - 1.0) * p0) / k;
                        p0 = p1;
                        p1 = p2;
                    }

                    dp = N * (x * p1 - p0) / (x * x - 1.0);
                    double step = p1 / dp;
                    x -= step;

                    if (Math.Abs(step) < 1E-16)
                    {
                        break;
                    }
                }

                Nodes[i] = x;
                NodeWeights[i] = 2.0 / ((1.0 - x * x) * dp * dp);
            }
        }

        /// <summary>The spline of a degree, knots, control points and weights (null for a spline that is not rational).</summary>
        /// <exception cref="InvalidOperationException">Thrown when the counts do not make a spline: fewer control points than the degree and one, or knots not that count and the degree and one, or weights not one to each point, or knots that go down.</exception>
        internal DxfNurbs(
            int degree,
            IReadOnlyList<double> knots,
            IReadOnlyList<GeoPoint3> points,
            IReadOnlyList<double> weights
        )
        {
            int n = points.Count;

            if (
                degree < 1
                || n < degree + 1
                || knots.Count != n + degree + 1
                || (weights != null && weights.Count != 0 && weights.Count != n)
            )
            {
                throw new InvalidOperationException(
                    "The spline's degree, knots, control points and weights do not make a spline: degree "
                        + degree
                        + ", "
                        + knots.Count
                        + " knots, "
                        + n
                        + " control points."
                );
            }

            for (int i = 0; i < knots.Count; i++)
            {
                if (!Guard.IsFinite(knots[i]))
                {
                    throw new InvalidOperationException("The knots of the spline must be finite numbers.");
                }

                if (i > 0 && !(knots[i] >= knots[i - 1]))
                {
                    throw new InvalidOperationException("The knots of the spline go down.");
                }
            }

            _p = degree;
            _u = new double[knots.Count];
            _points = new GeoPoint3[n];
            _w = new double[n];

            for (int i = 0; i < knots.Count; i++)
            {
                _u[i] = knots[i];
            }

            bool rational = false;
            double firstWeight = 0.0;

            for (int i = 0; i < n; i++)
            {
                _points[i] = points[i];
                double weight = weights == null || weights.Count == 0 ? 1.0 : weights[i];

                if (!Guard.IsFinite(weight) || weight == 0.0)
                {
                    throw new InvalidOperationException("The weights of the spline must be finite non-zero numbers.");
                }

                if (i == 0)
                {
                    firstWeight = weight;
                }
                else if (weight != firstWeight)
                {
                    rational = true;
                }

                _w[i] = weight;
            }

            _rational = rational;

            if (!(End > Start))
            {
                throw new InvalidOperationException("The spline runs over no span of its knots.");
            }

            double minX = double.PositiveInfinity,
                minY = double.PositiveInfinity,
                minZ = double.PositiveInfinity;
            double maxX = double.NegativeInfinity,
                maxY = double.NegativeInfinity,
                maxZ = double.NegativeInfinity;

            foreach (GeoPoint3 c in _points)
            {
                minX = Math.Min(minX, c.X);
                minY = Math.Min(minY, c.Y);
                minZ = Math.Min(minZ, c.Z);
                maxX = Math.Max(maxX, c.X);
                maxY = Math.Max(maxY, c.Y);
                maxZ = Math.Max(maxZ, c.Z);
            }

            var middle = new GeoPoint3(0.5 * (minX + maxX), 0.5 * (minY + maxY), 0.5 * (minZ + maxZ));
            _local = new GeoVector3[n];

            for (int i = 0; i < n; i++)
            {
                _local[i] = middle.GetVectorTo(_points[i]);
            }

            _floor = 1E-14 * ((maxX - minX) + (maxY - minY) + (maxZ - minZ));
        }

        /// <summary>Whether another spline has this one's degree, knots, control points and weights, number for number.</summary>
        internal bool SameAs(DxfNurbs other)
        {
            if (_p != other._p || _u.Length != other._u.Length || _points.Length != other._points.Length)
            {
                return false;
            }

            for (int i = 0; i < _u.Length; i++)
            {
                if (!_u[i].Equals(other._u[i]))
                {
                    return false;
                }
            }

            for (int i = 0; i < _points.Length; i++)
            {
                GeoPoint3 a = _points[i];
                GeoPoint3 b = other._points[i];

                if (!a.X.Equals(b.X) || !a.Y.Equals(b.Y) || !a.Z.Equals(b.Z) || !_w[i].Equals(other._w[i]))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>The parameter at the start: the knot of index degree.</summary>
        internal double Start => _u[_p];

        /// <summary>The parameter at the end: the knot of index count of the control points.</summary>
        internal double End => _u[_points.Length];

        /// <summary>The control points of the spline, in the world.</summary>
        internal IReadOnlyList<GeoPoint3> ControlPoints => _points;

        /// <summary>
        /// The area enclosed by the spline in the plane of the orthonormal axes <paramref name="u"/> and <paramref name="v"/>,
        /// by Green's theorem over each knot span with the origin shifted to the first control point and an open spline closed by
        /// the chord from its end to its start. Polynomial pieces of degree up to 20 are integrated exactly by the 20-point
        /// Gauss-Legendre rule; rational or higher-degree spans are halved adaptively until they settle.
        /// </summary>
        internal double Area(GeoVector3 u, GeoVector3 v)
        {
            int n = _points.Length;
            GeoPoint3 origin = _points[0];
            var xs = new double[n];
            var ys = new double[n];
            double scale = 0.0;

            for (int i = 0; i < n; i++)
            {
                double dx = _points[i].X - origin.X;
                double dy = _points[i].Y - origin.Y;
                double dz = _points[i].Z - origin.Z;
                double x = dx * u.X + dy * u.Y + dz * u.Z;
                double y = dx * v.X + dy * v.Y + dz * v.Z;
                xs[i] = x;
                ys[i] = y;
                double r2 = x * x + y * y;

                if (r2 > scale)
                {
                    scale = r2;
                }
            }

            if (!(scale > 0.0))
            {
                return 0.0;
            }

            bool exactSinglePass = !_rational && _p <= Nodes.Length;
            var scratch = new BasisScratch(_p, 1);
            double signedArea = 0.0;

            for (int k = _p; k < n; k++)
            {
                double a = _u[k];
                double b = _u[k + 1];

                if (!(b > a))
                {
                    continue;
                }

                signedArea += exactSinglePass
                    ? GaussAreaSpan(k, a, b, xs, ys, scratch)
                    : IntegrateAreaSpan(k, a, b, 0, xs, ys, scale, scratch);
            }

            Point2DInSpan(Span(Start), Start, xs, ys, scratch, out double xStart, out double yStart);
            Point2DInSpan(Span(End), End, xs, ys, scratch, out double xEnd, out double yEnd);
            signedArea += 0.5 * (xEnd * yStart - yEnd * xStart);
            return Math.Abs(signedArea);
        }

        /// <summary>The length of the whole spline.</summary>
        internal double Length
        {
            get
            {
                double[] lengths = ExactKnotLengths();
                return lengths[lengths.Length - 1];
            }
        }

        /// <summary>Whether the spline, clamped at its ends, has a periodic form, as <see cref="DxfNurbsEdit.IsPeriodicForm(int, List{double}, List{double[]})"/> reads one.</summary>
        internal bool HasPeriodicForm()
        {
            var u = new List<double>(_u);
            List<double[]> pw = DxfNurbsEdit.Homogeneous(_points, _w);
            DxfNurbsEdit.Clamp(_p, u, pw);
            return DxfNurbsEdit.IsPeriodicForm(_p, u, pw);
        }

        /// <summary>The periodic form of the spline, as <see cref="DxfNurbsEdit.TryPeriodicForm"/> gives it.</summary>
        internal bool TryPeriodicForm(out List<double> knots, out List<GeoPoint3> points, out List<double> weights)
        {
            var u = new List<double>(_u);
            List<double[]> pw = DxfNurbsEdit.Homogeneous(_points, _w);
            DxfNurbsEdit.Clamp(_p, u, pw);
            points = null;
            weights = null;

            if (!DxfNurbsEdit.TryPeriodicForm(_p, u, pw, out knots, out List<double[]> polygon))
            {
                return false;
            }

            DxfNurbsEdit.Split(polygon, out points, out weights);
            return true;
        }

        /// <summary>The point, first and second derivatives by the parameter at a parameter of the domain.</summary>
        internal void Evaluate(double t, out GeoPoint3 point, out GeoVector3 first, out GeoVector3 second)
        {
            t = Math.Max(Start, Math.Min(End, t));
            Evaluate(t, Span(t), out point, out first, out second);
        }

        /// <summary>
        /// The point, first and second derivatives by the parameter at a parameter of the domain as the spline arrives there:
        /// at a knot those of the span before it, which differ from <see cref="Evaluate(double, out GeoPoint3, out GeoVector3, out GeoVector3)"/>'s
        /// where the spline bends sharply there; elsewhere the same.
        /// </summary>
        internal void EvaluateArriving(double t, out GeoPoint3 point, out GeoVector3 first, out GeoVector3 second)
        {
            t = Math.Max(Start, Math.Min(End, t));
            int span = Span(t);

            if (t > Start)
            {
                while (span > _p && !(_u[span] < t))
                {
                    span--;
                }
            }

            Evaluate(t, span, out point, out first, out second);
        }

        /// <summary>The point, first and second derivatives by the parameter at a parameter, of a span.</summary>
        private void Evaluate(double t, int span, out GeoPoint3 point, out GeoVector3 first, out GeoVector3 second)
        {
            double[,] ders = Derivatives(span, t, 2);
            double ax = 0,
                ay = 0,
                az = 0,
                aw = 0,
                dx = 0,
                dy = 0,
                dz = 0,
                dw = 0,
                ex = 0,
                ey = 0,
                ez = 0,
                ew = 0;

            for (int j = 0; j <= _p; j++)
            {
                int i = span - _p + j;
                double w = _w[i];
                GeoPoint3 c = _points[i];
                ax += ders[0, j] * w * c.X;
                ay += ders[0, j] * w * c.Y;
                az += ders[0, j] * w * c.Z;
                aw += ders[0, j] * w;
                dx += ders[1, j] * w * c.X;
                dy += ders[1, j] * w * c.Y;
                dz += ders[1, j] * w * c.Z;
                dw += ders[1, j] * w;
                ex += ders[2, j] * w * c.X;
                ey += ders[2, j] * w * c.Y;
                ez += ders[2, j] * w * c.Z;
                ew += ders[2, j] * w;
            }

            double px = ax / aw,
                py = ay / aw,
                pz = az / aw;
            double fx = (dx - dw * px) / aw,
                fy = (dy - dw * py) / aw,
                fz = (dz - dw * pz) / aw;
            double sx = (ex - 2.0 * dw * fx - ew * px) / aw;
            double sy = (ey - 2.0 * dw * fy - ew * py) / aw;
            double sz = (ez - 2.0 * dw * fz - ew * pz) / aw;
            point = new GeoPoint3(px, py, pz);
            first = new GeoVector3(fx, fy, fz);
            second = new GeoVector3(sx, sy, sz);
        }

        /// <summary>The first control point, which <see cref="Bezier"/> measures from.</summary>
        internal GeoPoint3 Origin => _points[0];

        /// <summary>The degree.</summary>
        internal int Degree => _p;

        /// <summary>
        /// The control points, in homogeneous form and less the first control point, of the Bezier curve that is the spline
        /// from one parameter to another of one knot span: each the blossom of the span at those two, by de Boor's steps.
        /// </summary>
        internal double[][] Bezier(double a, double b)
        {
            int span = Span(0.5 * (a + b));
            GeoPoint3 origin = _points[0];
            var result = new double[_p + 1][];
            var d = new double[_p + 1][];

            for (int j = 0; j <= _p; j++)
            {
                for (int i = 0; i <= _p; i++)
                {
                    int at = span - _p + i;
                    double w = _w[at];
                    GeoPoint3 c = _points[at];
                    d[i] = new[] { w * (c.X - origin.X), w * (c.Y - origin.Y), w * (c.Z - origin.Z), w };
                }

                for (int r = 1; r <= _p; r++)
                {
                    double x = r <= _p - j ? a : b;

                    for (int i = _p; i >= r; i--)
                    {
                        double low = _u[span - _p + i];
                        double share = (x - low) / (_u[span + 1 + i - r] - low);

                        for (int k = 0; k < 4; k++)
                        {
                            d[i][k] = (1.0 - share) * d[i - 1][k] + share * d[i][k];
                        }
                    }
                }

                result[j] = d[_p];
            }

            return result;
        }

        /// <summary>The point at a parameter.</summary>
        internal GeoPoint3 PointAt(double t)
        {
            Evaluate(t, out GeoPoint3 point, out _, out _);
            return point;
        }

        /// <summary>The length from the start to a parameter.</summary>
        internal double LengthTo(double t)
        {
            t = Math.Max(Start, Math.Min(End, t));
            double[] lengths = ExactKnotLengths();

            if (t <= Start)
            {
                return 0.0;
            }

            if (t >= End)
            {
                return lengths[lengths.Length - 1];
            }

            int span = Span(t);
            double a = _u[span];
            double prefix = lengths[span - _p];
            return t > a ? prefix + IntegrateSpan(span, a, t, 0, new BasisScratch(_p, 1)) : prefix;
        }

        /// <summary>
        /// The length between two parameters, the second above the first, worked out span by span from the first: each piece
        /// halved until the halves agree with the whole to 1E-9 of a unit, a millionth of the point tolerance, rather than the
        /// 1E-15 of it <see cref="LengthTo"/> holds to, for cutting at many parameters in one walk along the spline.
        /// </summary>
        internal double LengthBetween(double a, double b)
        {
            a = Math.Max(Start, Math.Min(End, a));
            b = Math.Max(Start, Math.Min(End, b));

            if (!(b > a))
            {
                return 0.0;
            }

            double length = 0.0;
            double from = a;

            for (int k = Span(a) + 1; k <= _points.Length && from < b; k++)
            {
                double to = Math.Min(_u[k], b);

                if (to > from)
                {
                    length += Integrate(from, to, Loose);
                    from = to;
                }
            }

            return from < b ? length + Integrate(from, b, Loose) : length;
        }

        /// <summary>The length of the whole spline as <see cref="LengthBetween"/> measures it, each span measured once and kept.</summary>
        internal double LooseLength
        {
            get
            {
                double[] lengths = KnotLengths();
                return lengths[lengths.Length - 1];
            }
        }

        /// <summary>
        /// The parameter at a length from the start, the length measured as <see cref="LengthBetween"/> measures it: the span
        /// found among the lengths to the knots, kept once worked out, and Newton's steps taken within it alone, halving where a
        /// step would leave what is left of it, until the length is within 1E-9 of a unit, so that a hundred lengths along 200
        /// spans cost a hundred walks over one span each rather than over all of them.
        /// </summary>
        internal double ParameterAtLooseLength(double length)
        {
            double[] lengths = KnotLengths();

            if (length <= 0.0)
            {
                return Start;
            }

            if (length >= lengths[lengths.Length - 1])
            {
                return End;
            }

            // The last knot reached by the length, and the first beyond it: a span of some length.
            int lo = 0;
            int hi = lengths.Length - 1;

            while (hi - lo > 1)
            {
                int middle = (lo + hi) / 2;

                if (lengths[middle] <= length)
                {
                    lo = middle;
                }
                else
                {
                    hi = middle;
                }
            }

            double a = _u[_p + lo];
            double low = a;
            double high = _u[_p + hi];
            double target = length - lengths[lo];
            double t = a + (high - a) * target / (lengths[hi] - lengths[lo]);

            for (int i = 0; i < 100; i++)
            {
                double f = (t > a ? Integrate(a, t, Loose) : 0.0) - target;

                if (Math.Abs(f) <= Loose)
                {
                    return t;
                }

                if (f > 0.0)
                {
                    high = t;
                }
                else
                {
                    low = t;
                }

                double speed = SpeedInSpan(Span(t), t, new BasisScratch(_p, 1));
                double next = speed > 0.0 ? t - f / speed : 0.5 * (low + high);

                if (!(next > low && next < high))
                {
                    next = 0.5 * (low + high);
                }

                if (next == t || high - low <= 1E-15 * Math.Max(1.0, Math.Abs(t)))
                {
                    return next;
                }

                t = next;
            }

            return t;
        }

        /// <summary>Whether the control points lie within a box whose diagonal is a distance at most, the spline in it.</summary>
        internal bool SpreadWithin(double distance)
        {
            double minX = double.PositiveInfinity,
                minY = double.PositiveInfinity,
                minZ = double.PositiveInfinity;
            double maxX = double.NegativeInfinity,
                maxY = double.NegativeInfinity,
                maxZ = double.NegativeInfinity;

            foreach (GeoPoint3 c in _points)
            {
                minX = Math.Min(minX, c.X);
                minY = Math.Min(minY, c.Y);
                minZ = Math.Min(minZ, c.Z);
                maxX = Math.Max(maxX, c.X);
                maxY = Math.Max(maxY, c.Y);
                maxZ = Math.Max(maxZ, c.Z);
            }

            double dx = maxX - minX,
                dy = maxY - minY,
                dz = maxZ - minZ;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz) <= distance;
        }

        /// <summary>The lengths from the start to each knot of the domain, from the knot of index degree on, as <see cref="LengthBetween"/> measures them.</summary>
        private double[] KnotLengths()
        {
            double[] kept = Volatile.Read(ref _knotLengths);

            if (kept != null)
            {
                return kept;
            }

            var lengths = new double[_points.Length - _p + 1];

            for (int k = _p; k < _points.Length; k++)
            {
                double a = _u[k];
                double b = _u[k + 1];
                lengths[k - _p + 1] = lengths[k - _p] + (b > a ? Integrate(a, b, Loose) : 0.0);
            }

            Volatile.Write(ref _knotLengths, lengths);
            return lengths;
        }

        /// <summary>The exact cumulative lengths from the start to each knot of the domain, worked out once per spline.</summary>
        private double[] ExactKnotLengths()
        {
            double[] kept = Volatile.Read(ref _exactKnotLengths);

            if (kept != null)
            {
                return kept;
            }

            var lengths = new double[_points.Length - _p + 1];
            var scratch = new BasisScratch(_p, 1);

            for (int k = _p; k < _points.Length; k++)
            {
                double a = _u[k];
                double b = _u[k + 1];
                lengths[k - _p + 1] = lengths[k - _p] + (b > a ? IntegrateSpan(k, a, b, 0, scratch) : 0.0);
            }

            Volatile.Write(ref _exactKnotLengths, lengths);
            return lengths;
        }

        /// <summary>The parameter at a length from the start, found in its single knot span by halving and Newton's steps until it no longer moves.</summary>
        internal double ParameterAtLength(double length)
        {
            double[] lengths = ExactKnotLengths();

            if (length <= 0.0)
            {
                return Start;
            }

            if (length >= lengths[lengths.Length - 1])
            {
                return End;
            }

            int lo = 0;
            int hi = lengths.Length - 1;

            while (hi - lo > 1)
            {
                int middle = (lo + hi) / 2;

                if (lengths[middle] <= length)
                {
                    lo = middle;
                }
                else
                {
                    hi = middle;
                }
            }

            double a = _u[_p + lo];
            double low = a;
            double high = _u[_p + hi];
            double target = length - lengths[lo];

            if (target <= 0.0)
            {
                return a;
            }

            int span = _p + lo;
            var scratch = new BasisScratch(_p, 1);
            double t = a + (high - a) * target / (lengths[hi] - lengths[lo]);

            for (int i = 0; i < 200; i++)
            {
                double f = (t > a ? IntegrateSpan(span, a, t, 0, scratch) : 0.0) - target;

                if (f > 0.0)
                {
                    high = t;
                }
                else
                {
                    low = t;
                }

                double speed = SpeedInSpan(span, t, scratch);
                double next = speed > 0.0 ? t - f / speed : 0.5 * (low + high);

                if (!(next > low && next < high))
                {
                    next = 0.5 * (low + high);
                }

                if (
                    Math.Abs(next - t) <= 1E-15 * Math.Max(1.0, Math.Abs(t))
                    || high - low <= 1E-15 * Math.Max(1.0, Math.Abs(t))
                )
                {
                    return next;
                }

                t = next;
            }

            return t;
        }

        /// <summary>The parameter of the point of the spline nearest a point, and that point: the least parameter where two are as near.</summary>
        internal double Closest(GeoPoint3 q, out GeoPoint3 nearest)
        {
            double best = double.PositiveInfinity;
            double bestT = Start;
            const int Samples = 16;

            for (int k = _p; k < _points.Length; k++)
            {
                double a = _u[k];
                double b = _u[k + 1];

                if (!(b > a))
                {
                    continue;
                }

                for (int s = 0; s <= Samples; s++)
                {
                    double t = Refine(q, a + (b - a) * s / Samples, a, b);
                    double d = PointAt(t).GetVectorTo(q).LengthSquared;

                    if (d < best)
                    {
                        best = d;
                        bestT = t;
                    }
                }
            }

            nearest = PointAt(bestT);
            return bestT;
        }

        /// <summary>Newton's steps towards the nearest point from a start, kept within a span.</summary>
        private double Refine(GeoPoint3 q, double t, double a, double b)
        {
            for (int i = 0; i < 50; i++)
            {
                Evaluate(t, out GeoPoint3 c, out GeoVector3 d1, out GeoVector3 d2);
                GeoVector3 r = q.GetVectorTo(c);
                double f = r.DotProduct(d1);
                double g = d1.DotProduct(d1) + r.DotProduct(d2);

                if (!(g > 0.0))
                {
                    break;
                }

                double next = Math.Max(a, Math.Min(b, t - f / g));

                if (Math.Abs(next - t) <= 1E-15 * Math.Max(1.0, Math.Abs(t)))
                {
                    return next;
                }

                t = next;
            }

            return t;
        }

        private double SpeedInSpan(int span, double t, BasisScratch scratch)
        {
            Derivatives(span, t, 1, scratch);
            double[,] ders = scratch.Ders;
            double ax = 0,
                ay = 0,
                az = 0,
                aw = 0,
                dx = 0,
                dy = 0,
                dz = 0,
                dw = 0;

            for (int j = 0; j <= _p; j++)
            {
                int i = span - _p + j;
                double w = _w[i];
                GeoVector3 c = _local[i];
                double n0 = ders[0, j] * w;
                double n1 = ders[1, j] * w;
                ax += n0 * c.X;
                ay += n0 * c.Y;
                az += n0 * c.Z;
                aw += n0;
                dx += n1 * c.X;
                dy += n1 * c.Y;
                dz += n1 * c.Z;
                dw += n1;
            }

            double px = ax / aw,
                py = ay / aw,
                pz = az / aw;
            double fx = (dx - dw * px) / aw,
                fy = (dy - dw * py) / aw,
                fz = (dz - dw * pz) / aw;
            return Math.Sqrt(fx * fx + fy * fy + fz * fz);
        }

        private double IntegrateSpan(int span, double a, double b, int depth, BasisScratch scratch, double loose = 0.0)
        {
            double whole = GaussSpan(span, a, b, scratch);
            double middle = 0.5 * (a + b);
            double halves = GaussSpan(span, a, middle, scratch) + GaussSpan(span, middle, b, scratch);

            if (
                depth > 30
                || middle == a
                || middle == b
                || !Guard.IsFinite(whole)
                || !Guard.IsFinite(halves)
                || Settled(whole, halves, loose)
            )
            {
                return halves;
            }

            return IntegrateSpan(span, a, middle, depth + 1, scratch, loose)
                + IntegrateSpan(span, middle, b, depth + 1, scratch, loose);
        }

        private double GaussSpan(int span, double a, double b, BasisScratch scratch)
        {
            double h = 0.5 * (b - a);
            double m = 0.5 * (a + b);
            double sum = 0.0;

            for (int i = 0; i < Nodes.Length; i++)
            {
                sum += NodeWeights[i] * SpeedInSpan(span, m + h * Nodes[i], scratch);
            }

            return h * sum;
        }

        private double AreaIntegrandInSpan(int span, double t, double[] xs, double[] ys, BasisScratch scratch)
        {
            Derivatives(span, t, 1, scratch);
            double[,] ders = scratch.Ders;
            double ax = 0.0,
                ay = 0.0,
                aw = 0.0,
                dx = 0.0,
                dy = 0.0;

            for (int j = 0; j <= _p; j++)
            {
                int i = span - _p + j;
                double w = _w[i];
                double n0 = ders[0, j] * w;
                double n1 = ders[1, j] * w;
                double px = xs[i];
                double py = ys[i];
                ax += n0 * px;
                ay += n0 * py;
                aw += n0;
                dx += n1 * px;
                dy += n1 * py;
            }

            // (x * y' - y * x') / 2 simplifies to (ax * dy - ay * dx) / (2 * aw^2) because the dw terms cancel identically.
            return aw == 0.0 ? 0.0 : 0.5 * (ax * dy - ay * dx) / (aw * aw);
        }

        private void Point2DInSpan(
            int span,
            double t,
            double[] xs,
            double[] ys,
            BasisScratch scratch,
            out double x,
            out double y
        )
        {
            Derivatives(span, t, 0, scratch);
            double[,] ders = scratch.Ders;
            double ax = 0.0,
                ay = 0.0,
                aw = 0.0;

            for (int j = 0; j <= _p; j++)
            {
                int i = span - _p + j;
                double n0 = ders[0, j] * _w[i];
                ax += n0 * xs[i];
                ay += n0 * ys[i];
                aw += n0;
            }

            if (aw == 0.0)
            {
                x = 0.0;
                y = 0.0;
                return;
            }

            x = ax / aw;
            y = ay / aw;
        }

        private double GaussAreaSpan(int span, double a, double b, double[] xs, double[] ys, BasisScratch scratch)
        {
            double h = 0.5 * (b - a);
            double m = 0.5 * (a + b);
            double sum = 0.0;

            for (int i = 0; i < Nodes.Length; i++)
            {
                sum += NodeWeights[i] * AreaIntegrandInSpan(span, m + h * Nodes[i], xs, ys, scratch);
            }

            return h * sum;
        }

        private double IntegrateAreaSpan(
            int span,
            double a,
            double b,
            int depth,
            double[] xs,
            double[] ys,
            double scale,
            BasisScratch scratch
        )
        {
            double whole = GaussAreaSpan(span, a, b, xs, ys, scratch);
            double middle = 0.5 * (a + b);
            double halves =
                GaussAreaSpan(span, a, middle, xs, ys, scratch) + GaussAreaSpan(span, middle, b, xs, ys, scratch);
            double reference = double.IsInfinity(scale) ? Math.Abs(halves) : Math.Max(scale, Math.Abs(halves));

            if (
                depth > 30
                || middle == a
                || middle == b
                || !Guard.IsFinite(whole)
                || !Guard.IsFinite(halves)
                || Math.Abs(whole - halves) <= 1E-15 * reference
            )
            {
                return halves;
            }

            return IntegrateAreaSpan(span, a, middle, depth + 1, xs, ys, scale, scratch)
                + IntegrateAreaSpan(span, middle, b, depth + 1, xs, ys, scale, scratch);
        }

        private sealed class BasisScratch
        {
            internal readonly double[,] Ndu;
            internal readonly double[] Left;
            internal readonly double[] Right;
            internal readonly double[,] Ders;
            internal readonly double[,] A;

            internal BasisScratch(int degree, int order)
            {
                Ndu = new double[degree + 1, degree + 1];
                Left = new double[degree + 1];
                Right = new double[degree + 1];
                Ders = new double[order + 1, degree + 1];
                A = new double[2, degree + 1];
            }
        }

        // Whether the halves of a piece agree with the whole.
        private bool Settled(double whole, double halves, double loose) =>
            Math.Abs(whole - halves) <= Math.Max(Math.Max(loose, _floor), 1E-13 * Math.Abs(halves));

        // The length of a piece that lies within one knot span.
        private double Integrate(double a, double b, double loose) =>
            IntegrateSpan(Span(0.5 * (a + b)), a, b, 0, new BasisScratch(_p, 1), loose);

        /// <summary>The span k of a parameter, u[k] &lt;= t &lt; u[k + 1], of non-zero length; the last such for the end.</summary>
        private int Span(double t)
        {
            int n = _points.Length - 1;

            if (t >= _u[n + 1])
            {
                int k = n;

                while (k > _p && !(_u[k + 1] > _u[k]))
                {
                    k--;
                }

                return k;
            }

            int low = _p;
            int high = n + 1;
            int mid = (low + high) / 2;

            while (t < _u[mid] || t >= _u[mid + 1])
            {
                if (t < _u[mid])
                {
                    high = mid;
                }
                else
                {
                    low = mid;
                }

                mid = (low + high) / 2;
            }

            return mid;
        }

        /// <summary>The basis functions of a span and their derivatives up to an order, The NURBS Book's A2.3.</summary>
        private double[,] Derivatives(int span, double t, int order)
        {
            var scratch = new BasisScratch(_p, order);
            Derivatives(span, t, order, scratch);
            return scratch.Ders;
        }

        /// <summary>Computes the basis functions of a span and their derivatives up to an order into reusable scratch arrays.</summary>
        private void Derivatives(int span, double t, int order, BasisScratch scratch)
        {
            int p = _p;
            double[,] ndu = scratch.Ndu;
            double[] left = scratch.Left;
            double[] right = scratch.Right;
            ndu[0, 0] = 1.0;

            for (int j = 1; j <= p; j++)
            {
                left[j] = t - _u[span + 1 - j];
                right[j] = _u[span + j] - t;
                double saved = 0.0;

                for (int r = 0; r < j; r++)
                {
                    ndu[j, r] = right[r + 1] + left[j - r];
                    double temp = ndu[r, j - 1] / ndu[j, r];
                    ndu[r, j] = saved + right[r + 1] * temp;
                    saved = left[j - r] * temp;
                }

                ndu[j, j] = saved;
            }

            double[,] ders = scratch.Ders;

            for (int j = 0; j <= p; j++)
            {
                ders[0, j] = ndu[j, p];
            }

            double[,] a = scratch.A;

            for (int r = 0; r <= p; r++)
            {
                int s1 = 0;
                int s2 = 1;
                a[0, 0] = 1.0;

                for (int k = 1; k <= order; k++)
                {
                    double d = 0.0;
                    int rk = r - k;
                    int pk = p - k;

                    if (r >= k)
                    {
                        a[s2, 0] = a[s1, 0] / ndu[pk + 1, rk];
                        d = a[s2, 0] * ndu[rk, pk];
                    }

                    int j1 = rk >= -1 ? 1 : -rk;
                    int j2 = r - 1 <= pk ? k - 1 : p - r;

                    for (int j = j1; j <= j2; j++)
                    {
                        a[s2, j] = (a[s1, j] - a[s1, j - 1]) / ndu[pk + 1, rk + j];
                        d += a[s2, j] * ndu[rk + j, pk];
                    }

                    if (r <= pk)
                    {
                        a[s2, k] = -a[s1, k - 1] / ndu[pk + 1, r];
                        d += a[s2, k] * ndu[r, pk];
                    }

                    ders[k, r] = d;
                    int swap = s1;
                    s1 = s2;
                    s2 = swap;
                }
            }

            int factor = p;

            for (int k = 1; k <= order; k++)
            {
                for (int j = 0; j <= p; j++)
                {
                    ders[k, j] *= factor;
                }

                factor *= p - k;
            }
        }
    }
}
