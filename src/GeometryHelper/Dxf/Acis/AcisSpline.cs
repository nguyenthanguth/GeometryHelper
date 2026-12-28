using System;
using System.Collections.Generic;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// The spline ACIS data gives of an edge or of an isoline: a clamped B-spline, rational where the weights are not all one.
    /// </summary>
    internal sealed class AcisSpline
    {
        private readonly DxfNurbs _curve;

        internal AcisSpline(int degree, List<double> knots, List<GeoPoint3> points, List<double> weights)
        {
            Degree = degree;
            Knots = knots;
            Points = points;
            Weights = weights;
            _curve = new DxfNurbs(degree, knots, points, weights);
        }

        /// <summary>The same spline as the walker of SPLINE records has it.</summary>
        internal DxfNurbs Nurbs => _curve;

        internal int Degree { get; }

        internal List<double> Knots { get; }

        internal List<GeoPoint3> Points { get; }

        /// <summary>One weight to each point; null for a spline that is not rational.</summary>
        internal List<double> Weights { get; }

        internal double Start => Knots[Degree];

        internal double End => Knots[Points.Count];

        internal AcisVec At(double t)
        {
            GeoPoint3 p = _curve.PointAt(Math.Max(Start, Math.Min(End, t)));
            return new AcisVec(p.X, p.Y, p.Z);
        }

        internal AcisVec VelocityAt(double t)
        {
            _curve.Evaluate(Math.Max(Start, Math.Min(End, t)), out _, out GeoVector3 first, out _);
            return new AcisVec(first.X, first.Y, first.Z);
        }

        /// <summary>The length of the spline.</summary>
        internal double Length => _curve.Length;

        /// <summary>
        /// Half the integral of the position crossed with its step along the spline, as <see cref="AcisCurve.AreaVector"/> gives
        /// it: span by span, by Gauss-Legendre of eight points, which is exact to a degree of eight, a rational span halved until
        /// the halves agree with the whole.
        /// </summary>
        internal AcisVec AreaVector(AcisVec from = default(AcisVec))
        {
            AcisVec origin = At(Start);
            AcisVec sum = default(AcisVec);

            // What two halves may differ from their whole by: a share of the square of the spline's size, and of what the
            // round-off of coordinates far from (0, 0) leaves. Not a share of a piece's own integral, which is all noise where
            // the piece lies at the start.
            double size = 0.0;

            foreach (GeoPoint3 point in Points)
            {
                size = Math.Max(size, new AcisVec(point.X, point.Y, point.Z).DistanceTo(origin));
            }

            double tiny = size * (1E-13 * size + 1E-15 * origin.Length);

            for (int k = Degree; k < Points.Count; k++)
            {
                double a = Knots[k];
                double b = Knots[k + 1];

                if (b > a)
                {
                    sum += Swept(a, b, origin, Sweep(a, b, origin), tiny, 0);
                }
            }

            return (sum + (origin - from).Cross(At(End) - origin)) * 0.5;
        }

        // The integral of (p - origin) x dp over a piece of a span, halved where the halves do not agree with the whole.
        private AcisVec Swept(double a, double b, AcisVec origin, AcisVec whole, double tiny, int depth)
        {
            if (Weights == null && Degree <= 8)
            {
                return whole;
            }

            double middle = 0.5 * (a + b);
            AcisVec left = Sweep(a, middle, origin);
            AcisVec right = Sweep(middle, b, origin);
            AcisVec both = left + right;

            // Negated, so that data of no number stops at once too.
            return depth >= 20 || !((both - whole).Length > tiny)
                ? both
                : Swept(a, middle, origin, left, tiny, depth + 1) + Swept(middle, b, origin, right, tiny, depth + 1);
        }

        private AcisVec Sweep(double a, double b, AcisVec origin)
        {
            double half = 0.5 * (b - a);
            double middle = 0.5 * (a + b);
            AcisVec sum = default(AcisVec);

            for (int i = 0; i < SweepNodes.Length; i++)
            {
                _curve.Evaluate(middle + half * SweepNodes[i], out GeoPoint3 p, out GeoVector3 d, out _);
                AcisVec at = new AcisVec(p.X, p.Y, p.Z) - origin;
                sum += at.Cross(new AcisVec(d.X, d.Y, d.Z)) * (SweepWeights[i] * half);
            }

            return sum;
        }

        private static readonly double[] SweepNodes =
        {
            -0.9602898564975363,
            -0.7966664774136267,
            -0.5255324099163290,
            -0.1834346424956498,
            0.1834346424956498,
            0.5255324099163290,
            0.7966664774136267,
            0.9602898564975363,
        };

        private static readonly double[] SweepWeights =
        {
            0.1012285362903763,
            0.2223810344533745,
            0.3137066458778873,
            0.3626837833783620,
            0.3626837833783620,
            0.3137066458778873,
            0.2223810344533745,
            0.1012285362903763,
        };

        /// <summary>The parameter of the point of the spline nearest a point.</summary>
        internal double ParameterOf(AcisVec point) => _curve.Closest(new GeoPoint3(point.X, point.Y, point.Z), out _);

        /// <summary>The piece between two parameters, cut by putting knots in (the curve is kept).</summary>
        internal AcisSpline Piece(double from, double to)
        {
            from = Math.Max(Start, from);
            to = Math.Min(End, to);

            // No end is moved onto a knot by more than a quarter of the piece, nor by more than 0.0001 along the curve: of a spline
            // 10,000 km long a billionth of it is 0.01, and both ends of a side 0.006 long at a knot were moved onto the knot; of
            // one whose last span runs 7 km to a unit of its parameter, an end was moved 0.05 to the seam.
            double tiny = Math.Min(1E-9 * (End - Start), 0.25 * Math.Max(to - from, 0.0));

            if (from - Start <= tiny && End - to <= tiny)
            {
                return this;
            }

            var knots = new List<double>(Knots);
            List<double[]> pw = DxfNurbsEdit.Homogeneous(Points, Weights);
            from = Snap(knots, from, Within(from, tiny));
            to = Snap(knots, to, Within(to, tiny));

            // Each end stands as many times as the degree: the control polygon then passes through it.
            foreach (double cut in new[] { from, to })
            {
                if (cut > Start && cut < End)
                {
                    int has = DxfNurbsEdit.Multiplicity(knots, cut);

                    if (has < Degree)
                    {
                        DxfNurbsEdit.InsertKnot(Degree, knots, pw, cut, Degree - has);
                    }
                }
            }

            int first = from > Start ? knots.FindIndex(k => k == from) - 1 : 0;
            int last = to < End ? knots.FindIndex(k => k == to) - 1 : pw.Count - 1;
            var piece = new List<double>(last - first + Degree + 2) { from };

            for (int i = first + 1; i <= last + Degree; i++)
            {
                piece.Add(Math.Max(from, Math.Min(to, knots[i])));
            }

            piece.Add(to);
            return FromHomogeneous(Degree, piece, pw.GetRange(first, last - first + 1), Weights != null);
        }

        // The parameters of 0.0001 along the curve at one of its places, where that is less than a given number of them.
        private double Within(double t, double most)
        {
            double speed = VelocityAt(t).Length;
            return speed > 0.0 ? Math.Min(most, 1E-4 / speed) : most;
        }

        // A cut within a whisker of a knot is that knot, so that no span of no length is made.
        private static double Snap(List<double> knots, double cut, double tiny)
        {
            foreach (double knot in knots)
            {
                if (Math.Abs(knot - cut) <= tiny)
                {
                    return knot;
                }
            }

            return cut;
        }

        /// <summary>The curve run the other way.</summary>
        internal AcisSpline Reversed()
        {
            var knots = new List<double>(Knots);
            List<double[]> pw = DxfNurbsEdit.Homogeneous(Points, Weights);
            DxfNurbsEdit.Reverse(knots, pw);
            return FromHomogeneous(Degree, knots, pw, Weights != null);
        }

        /// <summary>This curve with another of the same degree run after it, from where this one ends.</summary>
        internal AcisSpline Then(AcisSpline next)
        {
            var knots = new List<double>(Knots);
            knots.RemoveAt(knots.Count - 1);
            double shift = End - next.Start;

            for (int i = next.Degree + 1; i < next.Knots.Count; i++)
            {
                knots.Add(next.Knots[i] + shift);
            }

            var points = new List<GeoPoint3>(Points);
            points.AddRange(next.Points.GetRange(1, next.Points.Count - 1));
            List<double> weights = null;

            if (Weights != null || next.Weights != null)
            {
                weights = new List<double>(points.Count);

                for (int i = 0; i < Points.Count; i++)
                {
                    weights.Add(Weights?[i] ?? 1.0);
                }

                for (int i = 1; i < next.Points.Count; i++)
                {
                    weights.Add(next.Weights?[i] ?? 1.0);
                }
            }

            return new AcisSpline(Degree, knots, points, weights);
        }

        internal static AcisSpline FromHomogeneous(int degree, List<double> knots, List<double[]> pw, bool rational)
        {
            DxfNurbsEdit.Split(pw, out List<GeoPoint3> points, out List<double> weights);
            return new AcisSpline(degree, knots, points, rational ? weights : null);
        }

        internal AcisSpline Transformed(GeoTransform3 transform)
        {
            var points = new List<GeoPoint3>(Points.Count);

            foreach (GeoPoint3 point in Points)
            {
                points.Add(transform.Transform(point));
            }

            return new AcisSpline(Degree, Knots, points, Weights);
        }
    }

    /// <summary>
    /// A wire of a body: a line, an arc of an ellipse or a spline, run from <see cref="T0"/> to <see cref="T1"/>.
    /// </summary>
    internal sealed class AcisPiece
    {
        private AcisVec[] _atKnots;

        internal AcisPiece(AcisCurve conic)
        {
            Conic = conic;
            T0 = conic.IsLine ? 0.0 : conic.T0;
            T1 = conic.IsLine ? 1.0 : conic.T1;
        }

        internal AcisPiece(AcisSpline spline)
        {
            Spline = spline;
            T0 = spline.Start;
            T1 = spline.End;
        }

        internal AcisCurve Conic { get; }

        internal AcisSpline Spline { get; }

        internal double T0 { get; }

        internal double T1 { get; }

        internal AcisVec At(double t) => Spline != null ? Spline.At(t) : Conic.PointAt(t);

        internal AcisPiece Transformed(GeoTransform3 transform, bool mirrors) =>
            Spline != null
                ? new AcisPiece(Spline.Transformed(transform))
                : new AcisPiece(Conic.Transformed(transform, mirrors));

        /// <summary>The same edge run the other way, the first point last.</summary>
        internal AcisPiece Reversed() =>
            Spline != null ? new AcisPiece(Spline.Reversed()) : new AcisPiece(Conic.Reversed());

        private AcisVec[] AtKnots()
        {
            if (_atKnots == null)
            {
                _atKnots = new AcisVec[Spline.Points.Count - Spline.Degree + 1];

                for (int i = 0; i < _atKnots.Length; i++)
                {
                    _atKnots[i] = At(Spline.Knots[Spline.Degree + i]);
                }
            }

            return _atKnots;
        }

        // The farthest point of a span along a direction: between knots a spline turns at most a few times, so the farthest
        // of nine samples, then closed in on by the golden section.
        private AcisVec Farthest(double a, double b, AcisVec direction)
        {
            const double Golden = 0.6180339887498949;
            AcisVec best = At(a);
            int nearest = 0;

            for (int i = 1; i <= 8; i++)
            {
                AcisVec sample = At(a + (b - a) * i / 8.0);

                if (sample.Dot(direction) > best.Dot(direction))
                {
                    best = sample;
                    nearest = i;
                }
            }

            double low = a + (b - a) * Math.Max(0, nearest - 1) / 8.0;
            double high = a + (b - a) * Math.Min(8, nearest + 1) / 8.0;
            double t0 = high - Golden * (high - low);
            double t1 = low + Golden * (high - low);
            AcisVec p0 = At(t0);
            AcisVec p1 = At(t1);

            for (int i = 0; i < 18; i++)
            {
                if (p0.Dot(direction) < p1.Dot(direction))
                {
                    low = t0;
                    t0 = t1;
                    p0 = p1;
                    t1 = low + Golden * (high - low);
                    p1 = At(t1);
                }
                else
                {
                    high = t1;
                    t1 = t0;
                    p1 = p0;
                    t0 = high - Golden * (high - low);
                    p0 = At(t0);
                }
            }

            foreach (AcisVec point in new[] { p0, p1 })
            {
                best = point.Dot(direction) > best.Dot(direction) ? point : best;
            }

            return best;
        }

        // The farthest of the control points that span k of the spline is made of.
        private double Hull(int k, AcisVec direction)
        {
            double far = double.NegativeInfinity;

            for (int i = k - Spline.Degree; i <= k; i++)
            {
                GeoPoint3 p = Spline.Points[i];
                far = Math.Max(far, new AcisVec(p.X, p.Y, p.Z).Dot(direction));
            }

            return far;
        }

        /// <summary>
        /// Gives the points where the wire can reach farthest along a direction, its ends and its turns, but for those of a
        /// spline that reach no farther than <paramref name="known"/>, a reach already found.
        /// </summary>
        internal void Reach(AcisVec direction, double known, Action<AcisVec> take)
        {
            take(At(T0));
            take(At(T1));

            if (Spline != null)
            {
                AcisVec? turn = null;

                foreach (AcisVec knot in AtKnots())
                {
                    if (knot.Dot(direction) > known)
                    {
                        known = knot.Dot(direction);
                        turn = knot;
                    }
                }

                double slack = 1E-10 * (1.0 + Math.Abs(known));

                for (int k = Spline.Degree; k < Spline.Points.Count; k++)
                {
                    double a = Spline.Knots[k];
                    double b = Spline.Knots[k + 1];

                    // A span stays within its control points: one whose points reach no farther than known is passed over.
                    if (!(b > a) || Hull(k, direction) <= known + slack)
                    {
                        continue;
                    }

                    AcisVec far = Farthest(a, b, direction);

                    if (far.Dot(direction) > known)
                    {
                        known = far.Dot(direction);
                        turn = far;
                    }
                }

                if (turn.HasValue)
                {
                    take(turn.Value);
                }
            }
            else if (!Conic.IsLine)
            {
                double turn = Math.Atan2(Conic.Minor.Dot(direction), Conic.Major.Dot(direction));

                if (turn < T0)
                {
                    turn += 2.0 * Math.PI * Math.Ceiling((T0 - turn) / (2.0 * Math.PI));
                }
                else
                {
                    turn -= 2.0 * Math.PI * Math.Floor((turn - T0) / (2.0 * Math.PI));
                }

                if (turn <= T1)
                {
                    take(At(turn));
                }
            }
        }
    }
}
