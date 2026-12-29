using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;
using GeometryHelper.Core;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// The union, difference and intersection of planar bodies (regions in one plane), keeping arcs and ellipses as arcs and
    /// ellipses where it can, and splines as the pieces of them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The library's booleans (<see cref="Boolean2"/>) know straight edges only. Each curve is cut into chords first, a circle
    /// on a grid of angles that depends on its radius alone, so that two regions sharing an arc of one circle cut it alike and
    /// leave no sliver between them; the booleans are run on the chords; then every edge of the answer is traced back to the
    /// chord, and so the curve, it lies on. A run of edges on one curve is one line, arc or ellipse again, its ends the exact
    /// meeting of the two curves it lies between (found by Newton's method from the point the booleans gave) or the end of an
    /// input curve where it is within the point tolerance of one. A whole circle or ellipse that no cut touched stays one edge.
    /// A spline is cut where <see cref="AcisFlat"/> says, each chord knowing its parameters; a run on it is the piece of the
    /// spline between the two meetings, cut by putting knots in. As AutoCAD does, a closed spline is left in two where the
    /// answer goes over its seam.
    /// </para>
    /// <para>
    /// An edge that lies on no chord (the booleans moved a point further than the tolerance) is kept straight.
    /// </para>
    /// </remarks>
    internal static partial class AcisBoolean
    {
        /// <summary>The share of the point tolerance a chord may stray from its arc (a quarter of it).</summary>
        private const double ChordShare = 0.25;

        /// <summary>The frame of the plane the bodies lie in: an origin, two axes and the normal.</summary>
        private sealed class Frame
        {
            internal Frame(AcisVec origin, AcisVec normal)
            {
                Origin = origin;
                Normal = normal;
                X = AcisBody.ArbitraryX(normal);
                Y = normal.Cross(X);
            }

            internal AcisVec Origin { get; }

            internal AcisVec Normal { get; }

            internal KeyValuePair<AcisVec, AcisVec> Plane => new KeyValuePair<AcisVec, AcisVec>(Origin, Normal);

            internal AcisVec X { get; }

            internal AcisVec Y { get; }

            internal GeoPoint2 To2(AcisVec p)
            {
                AcisVec d = p - Origin;
                return new GeoPoint2(d.Dot(X), d.Dot(Y));
            }

            internal AcisVec To3(GeoPoint2 p) => Origin + X * p.X + Y * p.Y;
        }

        /// <summary>A straight piece of an input curve: the two points and the curve it lies on.</summary>
        private readonly struct Chord
        {
            internal Chord(GeoPoint2 a, GeoPoint2 b, int curve, double from = 0.0, double to = 0.0, double stray = 0.0)
            {
                Stray = stray;
                A = a;
                B = b;
                Curve = curve;
                From = from;
                To = to;
            }

            internal GeoPoint2 A { get; }

            internal GeoPoint2 B { get; }

            internal int Curve { get; }

            /// <summary>The parameters of the two points on a spline.</summary>
            internal double From { get; }

            internal double To { get; }

            /// <summary>How far the curve strays from a coarse chord; nought for a fine one.</summary>
            internal double Stray { get; }
        }

        /// <summary>Everything the pieces of the answer are traced back to: the input curves, their chords and an index over the chords.</summary>
        private sealed class Sources
        {
            private sealed class Grid
            {
                internal readonly double CellSize;
                internal readonly Dictionary<long, List<int>> Cells = new Dictionary<long, List<int>>(
                    PackedKeys.Instance
                );

                internal Grid(double cellSize)
                {
                    CellSize = cellSize;
                }

                internal long Cell(double v) => (long)Math.Floor(v / CellSize);

                internal static long Key(long x, long y) => (x << 32) ^ (y & 0xFFFFFFFFL);
            }

            internal readonly List<AcisCurve> Curves = new List<AcisCurve>();

            /// <summary>The parameters of the curves of regions too large to be cut fine everywhere, in the order they are flattened; null for the rest.</summary>
            internal List<double>[] Cuts;

            /// <summary>The points curves are cut at beside their own, where the chords alone would lose what two bodies share.</summary>
            internal Dictionary<int, List<Imprint>> Extra;

            /// <summary>The first chord of each spline and the one after its last, by the number of its curve.</summary>
            internal readonly Dictionary<int, KeyValuePair<int, int>> SplineChords =
                new Dictionary<int, KeyValuePair<int, int>>();
            internal readonly List<Chord> Chords = new List<Chord>();
            internal readonly List<AcisVec> Ends = new List<AcisVec>();
            private List<Grid> _grids;
            private List<int> _long;
            private int[] _stamp;
            private int _stamped;

            /// <summary>Builds a multi-scale grid index over the chords so both fine arcs and medium/long polygon edges resolve in O(1) cell lookups.</summary>
            internal void Index(double tolerance)
            {
                _grids = new List<Grid>();
                _stamp = new int[Chords.Count];
                double pad = tolerance * (1.0 + 1E-9);
                var remaining = new List<int>(Chords.Count);

                for (int i = 0; i < Chords.Count; i++)
                {
                    remaining.Add(i);
                }

                for (int level = 0; level < 4 && remaining.Count > 16; level++)
                {
                    var spans = new double[remaining.Count];

                    for (int k = 0; k < remaining.Count; k++)
                    {
                        Chord chord = Chords[remaining[k]];
                        spans[k] = Math.Max(Math.Abs(chord.A.X - chord.B.X), Math.Abs(chord.A.Y - chord.B.Y));
                    }

                    Array.Sort(spans);
                    double cellSize = Math.Max(4.0 * spans[spans.Length / 2], 20.0 * tolerance);
                    var grid = new Grid(cellSize);
                    var overflow = new List<int>();

                    foreach (int i in remaining)
                    {
                        Chord chord = Chords[i];
                        double minX = (Math.Min(chord.A.X, chord.B.X) - pad) / cellSize;
                        double maxX = (Math.Max(chord.A.X, chord.B.X) + pad) / cellSize;
                        double minY = (Math.Min(chord.A.Y, chord.B.Y) - pad) / cellSize;
                        double maxY = (Math.Max(chord.A.Y, chord.B.Y) + pad) / cellSize;

                        if (
                            !(Math.Abs(minX) < 4E18)
                            || !(Math.Abs(maxX) < 4E18)
                            || !(Math.Abs(minY) < 4E18)
                            || !(Math.Abs(maxY) < 4E18)
                        )
                        {
                            overflow.Add(i);
                            continue;
                        }

                        long x0 = (long)Math.Floor(minX);
                        long x1 = (long)Math.Floor(maxX);
                        long y0 = (long)Math.Floor(minY);
                        long y1 = (long)Math.Floor(maxY);

                        if ((x1 - x0) >= 64 || (y1 - y0) >= 64 || (x1 - x0 + 1) * (y1 - y0 + 1) > 64)
                        {
                            overflow.Add(i);
                            continue;
                        }

                        for (long x = x0; x <= x1; x++)
                        {
                            for (long y = y0; y <= y1; y++)
                            {
                                long key = Grid.Key(x, y);

                                if (!grid.Cells.TryGetValue(key, out List<int> list))
                                {
                                    grid.Cells.Add(key, list = new List<int>());
                                }

                                list.Add(i);
                            }
                        }
                    }

                    if (grid.Cells.Count == 0)
                    {
                        break;
                    }

                    _grids.Add(grid);
                    remaining = overflow;
                }

                _long = remaining;
            }

            /// <summary>The chord an edge lies on: the one whose farther end is nearest it, within the tolerance; -1 where none.</summary>
            internal int Find(GeoPoint2 u, GeoPoint2 v, double tolerance, out bool forward)
            {
                _stamped++;
                int best = -1;
                double bestScore = tolerance;
                bool along = true;

                void Try(int i)
                {
                    if (_stamp[i] == _stamped)
                    {
                        return;
                    }

                    _stamp[i] = _stamped;
                    Chord chord = Chords[i];
                    double score = Math.Max(Distance(u, chord), Distance(v, chord));

                    if (score < bestScore || (score == bestScore && best >= 0 && i < best))
                    {
                        best = i;
                        bestScore = score;
                        along = (v.X - u.X) * (chord.B.X - chord.A.X) + (v.Y - u.Y) * (chord.B.Y - chord.A.Y) >= 0.0;
                    }
                }

                foreach (int i in _long)
                {
                    Try(i);
                }

                // Every indexed chord within tolerance of u was inserted into every cell covering its box expanded by pad,
                // so it is guaranteed to lie in u's cell at its grid level.
                foreach (Grid grid in _grids)
                {
                    double ux = u.X / grid.CellSize;
                    double uy = u.Y / grid.CellSize;

                    if (
                        Math.Abs(ux) < 4E18
                        && Math.Abs(uy) < 4E18
                        && grid.Cells.TryGetValue(
                            Grid.Key((long)Math.Floor(ux), (long)Math.Floor(uy)),
                            out List<int> list
                        )
                    )
                    {
                        foreach (int i in list)
                        {
                            Try(i);
                        }
                    }
                }

                forward = along;
                return best;
            }

            private static double Distance(GeoPoint2 p, Chord chord)
            {
                double dx = chord.B.X - chord.A.X;
                double dy = chord.B.Y - chord.A.Y;
                double length2 = dx * dx + dy * dy;
                double t = length2 <= 0.0 ? 0.0 : ((p.X - chord.A.X) * dx + (p.Y - chord.A.Y) * dy) / length2;
                t = Math.Max(0.0, Math.Min(1.0, t));
                double ex = chord.A.X + t * dx - p.X;
                double ey = chord.A.Y + t * dy - p.Y;
                return Math.Sqrt(ex * ex + ey * ey);
            }
        }

        /// <summary>The bodies less the tools, the bodies taken as their union first; null where nothing is left.</summary>
        /// <exception cref="ArgumentException">Thrown when the bodies and tools do not lie in one plane.</exception>
        internal static AcisBody Subtract(
            IReadOnlyList<AcisBody> bodies,
            IReadOnlyList<AcisBody> tools,
            Tolerance tolerance
        ) => Run(bodies, tools, Kind.Subtract, tolerance);

        /// <summary>What every one of the bodies covers; null where nothing is.</summary>
        /// <exception cref="ArgumentException">Thrown when the bodies do not lie in one plane.</exception>
        internal static AcisBody Intersect(IReadOnlyList<AcisBody> bodies, Tolerance tolerance) =>
            Run(bodies, Array.Empty<AcisBody>(), Kind.Intersect, tolerance);

        private enum Kind
        {
            Union,
            Subtract,
            Intersect,
        }

        private static AcisBody Run(
            IReadOnlyList<AcisBody> bodies,
            IReadOnlyList<AcisBody> tools,
            Kind kind,
            Tolerance tolerance,
            Frame planed = null
        )
        {
            AcisFace first = bodies.SelectMany(b => b.Faces).First();
            Frame frame = planed ?? new Frame(first.Origin, first.Normal);
            double point = tolerance.EqualPoint;

            foreach (AcisBody body in bodies.Concat(tools))
            {
                if (!Lies(body, frame, point))
                {
                    throw new ArgumentException("The regions do not lie in one plane.");
                }
            }

            bool coarse = false;

            try
            {
                return Answer(bodies, tools, kind, tolerance, frame, Cutting.Needed, ref coarse);
            }
            catch (ArgumentException refused)
            {
                // Where the answer cannot be traced back, as of two splines a hair apart whose chords say otherwise than they
                // do, the booleans run once more on outlines cut at every meeting of their curves, and then on outlines cut at
                // none; not where chords at a meeting stray far, since outlines not cut there lose what is thin in silence.
                // Last of these, chords that stray far are cut finer still: the chords of two circles thousands of kilometres
                // across that lie two thousandths apart cross though the circles do not.
                foreach (
                    Cutting cutting in coarse
                        ? new[] { Cutting.Every, Cutting.Finer }
                        : new[] { Cutting.Every, Cutting.None, Cutting.Finer }
                )
                {
                    try
                    {
                        AcisBody again = Answer(bodies, tools, kind, tolerance, frame, cutting, ref coarse);

                        // Nothing, of chords that stray far, is not taken for an answer: what was refused may be thin.
                        if (again != null || !coarse)
                        {
                            return again;
                        }
                    }
                    catch (ArgumentException) { }
                }

                // Last, the loops that pass within the tolerance of one of their own corners are taken apart there, as two
                // triangles that touch at a point are two loops; nothing is changed where no loop does.
                try
                {
                    AcisBody apart = Answer(bodies, tools, kind, tolerance, frame, Cutting.Needed, ref coarse, true);

                    if (apart != null || !coarse)
                    {
                        return apart;
                    }
                }
                catch (ArgumentException) { }

                ExceptionDispatchInfo.Capture(refused).Throw();
                throw;
            }
        }

        // At which meetings of the curves of two bodies the outlines are cut before they are flattened into the booleans.
        private enum Cutting
        {
            Needed,
            Every,
            None,
            Finer,
        }

        // The booleans run on the chords and traced back.
        private static AcisBody Answer(
            IReadOnlyList<AcisBody> bodies,
            IReadOnlyList<AcisBody> tools,
            Kind kind,
            Tolerance tolerance,
            Frame frame,
            Cutting cutting,
            ref bool coarse,
            bool pinched = false
        )
        {
            double point = tolerance.EqualPoint;
            var sources = new Sources();
            sources.Cuts = Cuts(bodies.Concat(tools), frame, point);
            var operands = bodies.Select(b => Faces(b, frame, sources, point)).ToList();
            var toolFaces = tools.Select(b => Faces(b, frame, sources, point)).ToList();
            List<int> owners = bodies
                .Concat(tools)
                .SelectMany((b, i) => b.Faces.SelectMany(f => f.Loops).SelectMany(l => l.Curves).Select(c => i))
                .ToList();
            bool thin = false;
            Dictionary<int, List<Imprint>> extra = null;

            if (cutting != Cutting.None)
            {
                bool far = false;
                extra =
                    cutting == Cutting.Finer
                        ? Finer(sources, owners, frame, point)
                        : Imprints(sources, owners, frame, point, cutting == Cutting.Every, out thin, out far);
                coarse |= far;
            }
            Tolerance booleans = tolerance;

            if (extra != null)
            {
                // Cut again, at the meetings too. A lens thinner than a few tolerances is a loop whose area over perimeter the
                // booleans take for nothing, so they are run finer for it.
                sources = new Sources { Cuts = sources.Cuts, Extra = extra };
                operands = bodies.Select(b => Faces(b, frame, sources, point)).ToList();
                toolFaces = tools.Select(b => Faces(b, frame, sources, point)).ToList();

                if (thin)
                {
                    booleans = new Tolerance(
                        0.25 * point,
                        tolerance.EqualVector,
                        tolerance.EqualAngleRad,
                        tolerance.EqualPlanar
                    );
                }
            }

            sources.Index(point);
            GeoFace2[] answer;

            switch (kind)
            {
                case Kind.Union:
                    answer = Boolean2.Union(operands.SelectMany(f => f), booleans);
                    break;
                case Kind.Subtract:
                    GeoFace2[] held = Boolean2.Union(operands.SelectMany(f => f), booleans);
                    GeoFace2[] gone = Boolean2.Union(toolFaces.SelectMany(f => f), booleans);
                    var left = new List<GeoFace2>();

                    foreach (GeoFace2 face in held)
                    {
                        left.AddRange(gone.Length == 0 ? new[] { face } : Boolean2.Subtract(face, gone, booleans));
                    }

                    answer = left.ToArray();
                    break;
                default:
                    GeoFace2[] kept = Boolean2.Union(operands[0], booleans);

                    for (int i = 1; i < operands.Count && kept.Length > 0; i++)
                    {
                        GeoFace2[] other = Boolean2.Union(operands[i], booleans);
                        var common = new List<GeoFace2>();

                        foreach (GeoFace2 a in kept)
                        {
                            foreach (GeoFace2 b in other)
                            {
                                common.AddRange(Boolean2.Intersect(a, b, booleans));
                            }
                        }

                        kept = Boolean2.Union(common, booleans);
                    }

                    answer = kept;
                    break;
            }

            return Build(answer, frame, sources, tolerance, pinched);
        }

        /// <summary>Whether every edge of a body lies in the plane of the first face of another, within a tolerance.</summary>
        internal static bool Coplanar(AcisBody body, AcisBody other, double tolerance)
        {
            AcisFace face = other.Faces[0];
            return Lies(body, new Frame(face.Origin, face.Normal), tolerance);
        }

        private static bool Lies(AcisBody body, Frame frame, double tolerance)
        {
            foreach (AcisFace face in body.Faces)
            {
                foreach (AcisLoop loop in face.Loops)
                {
                    foreach (AcisCurve curve in loop.Curves)
                    {
                        if (!InPlane(curve, frame, tolerance))
                        {
                            return false;
                        }
                    }
                }
            }

            return true;
        }

        private static bool InPlane(AcisCurve curve, Frame frame, double tolerance)
        {
            bool flat =
                Math.Abs((curve.Start - frame.Origin).Dot(frame.Normal)) <= tolerance
                && Math.Abs((curve.End - frame.Origin).Dot(frame.Normal)) <= tolerance;

            if (curve.IsConic)
            {
                flat =
                    flat
                    && Math.Abs((curve.Center - frame.Origin).Dot(frame.Normal)) <= tolerance
                    && curve.Normal.Cross(frame.Normal).Length <= 1E-6;
            }
            else if (curve.IsSpline)
            {
                foreach (GeoPoint3 p in curve.Spline.Points)
                {
                    flat = flat && Math.Abs((new AcisVec(p.X, p.Y, p.Z) - frame.Origin).Dot(frame.Normal)) <= tolerance;
                }
            }

            return flat;
        }

        #region Cutting the curves into chords

        /// <summary>The faces of a body as faces of polygons in the plane, the chords of every curve noted in <paramref name="sources"/>.</summary>
        private static List<GeoFace2> Faces(AcisBody body, Frame frame, Sources sources, double tolerance)
        {
            var faces = new List<GeoFace2>();

            foreach (AcisFace face in body.Faces)
            {
                GeoPolygon2 outer = null;
                var holes = new List<GeoPolygon2>();

                foreach (AcisLoop loop in face.Loops)
                {
                    GeoPolygon2 polygon = Flatten(loop, frame, sources, tolerance);

                    if (loop.IsHole)
                    {
                        holes.Add(polygon);
                    }
                    else
                    {
                        outer = polygon;
                    }
                }

                if (outer != null)
                {
                    faces.Add(new GeoFace2(outer, holes));
                }
            }

            return faces;
        }

        private static GeoPolygon2 Flatten(AcisLoop loop, Frame frame, Sources sources, double tolerance)
        {
            var points = new List<GeoPoint2>();

            foreach (AcisCurve curve in loop.Curves)
            {
                int id = sources.Curves.Count;
                sources.Curves.Add(curve);
                sources.Ends.Add(curve.Start);
                sources.Ends.Add(curve.End);
                List<GeoPoint2> cut;

                List<double> coarse = sources.Cuts?[id];
                List<Imprint> more = null;
                sources.Extra?.TryGetValue(id, out more);

                if (curve.IsSpline)
                {
                    List<double> at = coarse ?? AcisFlat.Parameters(curve.Spline, tolerance * ChordShare);
                    cut = at.ConvertAll(t => frame.To2(curve.Spline.At(t)));

                    if (more != null)
                    {
                        at = new List<double>(at);
                        Merge(at, cut, more, tolerance);
                    }

                    sources.SplineChords[id] = new KeyValuePair<int, int>(
                        sources.Chords.Count,
                        sources.Chords.Count + cut.Count - 1
                    );

                    for (int i = 0; i + 1 < cut.Count; i++)
                    {
                        double stray = coarse == null ? 0.0 : Strayed(curve, at[i], at[i + 1], tolerance);
                        sources.Chords.Add(new Chord(cut[i], cut[i + 1], id, at[i], at[i + 1], stray));
                    }
                }
                else
                {
                    bool some = coarse != null && curve.IsConic;
                    cut = some
                        ? coarse.ConvertAll(t => frame.To2(curve.At(t)))
                        : Cut(curve, frame, tolerance * ChordShare);
                    List<double> at = some ? coarse : null;

                    if (more != null)
                    {
                        at =
                            curve.IsLine ? new List<double> { 0.0, 1.0 }
                            : some ? new List<double>(coarse)
                            : CutAt(curve, frame, tolerance * ChordShare);
                        Merge(at, cut, more, tolerance);
                    }

                    for (int i = 0; i + 1 < cut.Count; i++)
                    {
                        double stray = some ? Strayed(curve, at[i], at[i + 1], tolerance) : 0.0;
                        sources.Chords.Add(new Chord(cut[i], cut[i + 1], id, stray: stray));
                    }
                }

                points.AddRange(cut.Take(cut.Count - 1));
            }

            return new GeoPolygon2(points);
        }

        // The cuts of the curves of all the bodies, in the order Flatten takes them; null where they are to be cut fine.
        private static List<double>[] Cuts(IEnumerable<AcisBody> bodies, Frame frame, double tolerance)
        {
            List<AcisCurve> curves = bodies
                .SelectMany(b => b.Faces)
                .SelectMany(f => f.Loops)
                .SelectMany(l => l.Curves)
                .ToList();
            return AcisFlat.Adaptive(
                curves,
                c => CutAt(curves[c], frame, tolerance * ChordShare),
                frame.To2,
                tolerance * ChordShare
            );
        }

        // The stray of a chord, where it is coarser than the chords near another curve are.
        private static double Strayed(AcisCurve curve, double from, double to, double tolerance)
        {
            double stray = AcisFlat.StrayBetween(curve, from, to);
            return stray > tolerance * ChordShare ? stray : 0.0;
        }

        /// <summary>
        /// The points a curve is cut at, both its ends among them: a line has none between; a circle's lie on a grid of angles about
        /// its centre counted from the plane's x axis, as many as its radius asks of a stray of <paramref name="sagitta"/> (a
        /// multiple of four, so that the quarter points are cut at); an ellipse's on a grid of its own parameter.
        /// </summary>
        private static List<GeoPoint2> Cut(AcisCurve curve, Frame frame, double sagitta)
        {
            var cut = new List<GeoPoint2> { frame.To2(curve.Start) };

            if (!curve.IsLine)
            {
                List<double> at = CutAt(curve, frame, sagitta);

                for (int i = 1; i + 1 < at.Count; i++)
                {
                    cut.Add(frame.To2(curve.At(at[i])));
                }
            }

            cut.Add(frame.To2(curve.End));
            return cut;
        }

        // The parameters an arc or an ellipse is cut at, its two ends among them.
        private static List<double> CutAt(AcisCurve curve, Frame frame, double sagitta)
        {
            var cut = new List<double> { curve.T0 };

            {
                bool circle = Math.Abs(curve.Ratio - 1.0) < 1E-12;
                double radius = curve.Major.Length * Math.Max(1.0, curve.Ratio);
                int steps = Steps(radius, sagitta);

                if (!circle)
                {
                    steps = Math.Min(steps, 1 << 16);
                }
                double step = 2.0 * Math.PI / steps;

                // The circle's parameter is the angle of its point from its major axis, turning
                // as its normal does, so the grid of angles about the plane's x axis is a grid of parameters.
                double offset = 0.0;
                double sign = 1.0;

                if (circle)
                {
                    AcisVec major = curve.Major;
                    offset = Math.Atan2(major.Dot(frame.Y), major.Dot(frame.X));
                    sign = curve.Normal.Dot(frame.Normal) >= 0.0 ? 1.0 : -1.0;
                }

                // The grid in the frame's angles (a circle) or in the parameter itself (an ellipse), the numbers of its lines
                // between the two ends, and the parameter each stands for.
                double low = circle ? offset + Math.Min(sign * curve.T0, sign * curve.T1) : curve.T0;
                double high = circle ? offset + Math.Max(sign * curve.T0, sign * curve.T1) : curve.T1;
                var inside = new List<double>();

                for (int k = (int)Math.Ceiling(low / step); k <= (int)Math.Floor(high / step); k++)
                {
                    double t = circle ? sign * (k * step - offset) : k * step;

                    if (t > curve.T0 + 1E-9 && t < curve.T1 - 1E-9)
                    {
                        inside.Add(t);
                    }
                }

                inside.Sort();
                cut.AddRange(inside);
            }

            cut.Add(curve.T1);
            return cut;
        }

        /// <summary>How many chords a whole turn of radius <paramref name="radius"/> is cut into to stray no further than <paramref name="sagitta"/>: a multiple of four, 16 at least.</summary>
        private static int Steps(double radius, double sagitta)
        {
            double ratio = Math.Min(1.0, Math.Max(1E-9, sagitta / Math.Max(radius, 1E-12)));
            double half = Math.Acos(1.0 - ratio);
            int steps = (int)Math.Ceiling(Math.PI / Math.Max(half, 1E-6));
            steps = Math.Max(16, Math.Min(steps, 1 << 18));
            return (steps + 3) / 4 * 4;
        }

        #endregion

        #region Tracing the answer back to the curves

        /// <summary>One edge of a loop of the answer: where it runs from and to (the loop's points), the curve it lies on (-1 for none) and whether it runs with that chord.</summary>
        private struct Piece
        {
            internal int Curve;
            internal bool Forward;
            internal int Chord;
        }

        private static AcisBody Build(
            GeoFace2[] answer,
            Frame frame,
            Sources sources,
            Tolerance tolerance,
            bool pinched
        )
        {
            var built = new List<KeyValuePair<GeoPoint2, AcisFace>>();

            foreach (GeoFace2 face in answer)
            {
                IReadOnlyList<AcisCurve> outer = Trace(face.Boundary.Vertices, false, frame, sources, tolerance);
                var holes = new List<KeyValuePair<GeoPoint2, IReadOnlyList<AcisCurve>>>();

                foreach (GeoPolygon2 hole in face.Holes)
                {
                    IReadOnlyList<AcisCurve> chain = Trace(hole.Vertices, true, frame, sources, tolerance);

                    if (chain.Count > 0)
                    {
                        holes.Add(new KeyValuePair<GeoPoint2, IReadOnlyList<AcisCurve>>(Corner(hole.Vertices), chain));
                    }
                }

                if (outer.Count == 0)
                {
                    continue;
                }

                var outers = new List<KeyValuePair<GeoPoint2, IReadOnlyList<AcisCurve>>>
                {
                    new KeyValuePair<GeoPoint2, IReadOnlyList<AcisCurve>>(Corner(face.Boundary.Vertices), outer),
                };

                if (pinched)
                {
                    TakeApart(outers, holes, frame, tolerance.EqualPoint);
                }

                // The holes in the order AutoCAD lists them, the latest cut first: from the right, then from the top (a stable
                // sort, so that two on one corner keep the order the booleans gave them).
                IReadOnlyList<IReadOnlyList<AcisCurve>> ordered = holes
                    .OrderByDescending(h => h.Key.X)
                    .ThenByDescending(h => h.Key.Y)
                    .Select(h => h.Value)
                    .ToList();
                foreach (KeyValuePair<GeoPoint2, IReadOnlyList<AcisCurve>> loop in outers)
                {
                    // A face of chords taken apart has no one face to be checked against: its parts are checked by none.
                    AcisBody one =
                        sources.SplineChords.Count == 0 || outers.Count > 1
                            ? AcisBody.Create(
                                loop.Value,
                                ordered,
                                tolerance.EqualPoint,
                                checkSimple: false,
                                plane: frame.Plane,
                                inOrder: pinched
                            )
                            : Followed(face, loop.Value, ordered, sources, tolerance.EqualPoint, frame.Plane, pinched);
                    built.Add(new KeyValuePair<GeoPoint2, AcisFace>(loop.Key, one.Faces[0]));
                }
            }

            if (built.Count == 0)
            {
                return null;
            }

            // The faces from the left, then from the bottom, a stable sort again.
            return new AcisBody(built.OrderBy(b => b.Key.X).ThenBy(b => b.Key.Y).Select(b => b.Value).ToList());
        }

        // Takes a face's loops apart where they pass within the tolerance of a corner of their own: the parts of the outline
        // that run as it does are outlines, those that run the other way holes; a hole's parts are holes.
        private static void TakeApart(
            List<KeyValuePair<GeoPoint2, IReadOnlyList<AcisCurve>>> outers,
            List<KeyValuePair<GeoPoint2, IReadOnlyList<AcisCurve>>> holes,
            Frame frame,
            double tolerance
        )
        {
            bool Ccw(IReadOnlyList<AcisCurve> loop) => AcisLoop.AreaVector(loop).Dot(frame.Normal) > 0.0;
            GeoPoint2 Key(IReadOnlyList<AcisCurve> loop) => Corner(loop.Select(c => frame.To2(c.Start)).ToList());

            var inside = new List<KeyValuePair<GeoPoint2, IReadOnlyList<AcisCurve>>>();

            foreach (KeyValuePair<GeoPoint2, IReadOnlyList<AcisCurve>> hole in holes)
            {
                List<IReadOnlyList<AcisCurve>> of = Parts(hole.Value, tolerance);

                // A hole with an island in it is not made here.
                if (of.Count > 1 && of.Exists(Ccw))
                {
                    throw new ArgumentException("A hole of the answer passes through itself.");
                }

                inside.AddRange(
                    of.Select(p => new KeyValuePair<GeoPoint2, IReadOnlyList<AcisCurve>>(
                        of.Count == 1 ? hole.Key : Key(p),
                        p
                    ))
                );
            }

            List<IReadOnlyList<AcisCurve>> parts = Parts(outers[0].Value, tolerance);

            List<IReadOnlyList<AcisCurve>> around = parts.FindAll(Ccw);
            List<IReadOnlyList<AcisCurve>> through = parts.FindAll(p => !Ccw(p));

            // Which of several outlines a hole lies in is not asked here.
            if (around.Count == 0 || (around.Count > 1 && (through.Count > 0 || inside.Count > 0)))
            {
                throw new ArgumentException("The outline of the answer passes through itself.");
            }

            outers.Clear();
            outers.AddRange(around.Select(p => new KeyValuePair<GeoPoint2, IReadOnlyList<AcisCurve>>(Key(p), p)));
            inside.AddRange(through.Select(p => new KeyValuePair<GeoPoint2, IReadOnlyList<AcisCurve>>(Key(p), p)));

            holes.Clear();
            holes.AddRange(inside);
        }

        // The loops a loop of edges in order is made of, cut wherever an edge starts within the tolerance of where another does
        // and both parts are longer than a few tolerances: an edge of half a thousandth stays in its loop. Where the ends of a
        // part are apart, a line joins them: AutoCAD 2021 takes the area of a region from its lines as they are written, and lost
        // 7 units of a triangle of 53 000 000 whose ends stood 0.00045 apart. A part no longer than a few tolerances is no loop.
        private static List<IReadOnlyList<AcisCurve>> Parts(IReadOnlyList<AcisCurve> loop, double tolerance)
        {
            bool Short(IEnumerable<AcisCurve> edges) => edges.Sum(c => c.Length) <= 4.0 * tolerance;

            for (int i = 0; i < loop.Count; i++)
            {
                for (int j = i + 1; j < loop.Count; j++)
                {
                    if (loop[i].Start.DistanceTo(loop[j].Start) > tolerance)
                    {
                        continue;
                    }

                    List<AcisCurve> one = loop.Skip(i).Take(j - i).ToList();
                    List<AcisCurve> other = loop.Skip(j).Concat(loop.Take(i)).ToList();

                    if (!Short(one) && !Short(other))
                    {
                        List<IReadOnlyList<AcisCurve>> parts = Parts(one, tolerance);
                        parts.AddRange(Parts(other, tolerance));
                        return parts;
                    }
                }
            }

            var whole = new List<IReadOnlyList<AcisCurve>>();

            if (!Short(loop))
            {
                List<AcisCurve> closed = loop.ToList();
                AcisVec end = closed[closed.Count - 1].End;

                if (end.DistanceTo(closed[0].Start) > 1E-9)
                {
                    closed.Add(AcisCurve.Line(end, closed[0].Start));
                }

                whole.Add(closed);
            }

            return whole;
        }

        /// <summary>
        /// The face of the edges traced back where splines are among the curves, checked against the face of chords they were
        /// traced from: each side of it is within the tolerance of its curve, so their areas are within the tolerance along
        /// the outline of each other. An answer that is not is refused rather than given with a wrong area.
        /// </summary>
        private static AcisBody Followed(
            GeoFace2 chords,
            IReadOnlyList<AcisCurve> outer,
            IReadOnlyList<IReadOnlyList<AcisCurve>> holes,
            Sources sources,
            double tolerance,
            KeyValuePair<AcisVec, AcisVec> plane,
            bool inOrder
        )
        {
            const string Refused = "The regions cannot be combined: the answer cannot be traced back to their splines.";
            AcisBody one;

            try
            {
                one = AcisBody.Create(outer, holes, tolerance, checkSimple: false, plane: plane, inOrder: inOrder);
            }
            catch (ArgumentException e)
            {
                throw new ArgumentException(Refused, e);
            }

            double off = Math.Abs(one.Faces[0].Area - chords.Area);

            double coarse = sources.Cuts == null ? 0.0 : Coarseness(chords, sources, tolerance);

            if (!(off <= 2.0 * tolerance * chords.Length + 1E-9 * chords.Area + coarse))
            {
                throw new ArgumentException(Refused);
            }

            return one;
        }

        // The area between the sides of an answer on coarse chords and their curves, at most.
        private static double Coarseness(GeoFace2 face, Sources sources, double tolerance)
        {
            double area = 0.0;

            foreach (GeoPolygon2 loop in new[] { face.Boundary }.Concat(face.Holes))
            {
                IReadOnlyList<GeoPoint2> at = loop.Vertices;

                for (int i = 0; i < at.Count; i++)
                {
                    GeoPoint2 next = at[(i + 1) % at.Count];
                    int chord = sources.Find(at[i], next, tolerance, out _);

                    if (chord >= 0)
                    {
                        area += sources.Chords[chord].Stray * at[i].DistanceTo(next);
                    }
                }
            }

            return area;
        }

        /// <summary>The lower left corner of the box of a loop.</summary>
        private static GeoPoint2 Corner(IReadOnlyList<GeoPoint2> loop) =>
            new GeoPoint2(loop.Min(p => p.X), loop.Min(p => p.Y));

        /// <summary>
        /// The edges of one loop of the answer, a counter-clockwise outer loop or a clockwise hole: each run of its sides on one
        /// input curve is that curve between the two points the run ends at, a side on none a line.
        /// </summary>
        private static IReadOnlyList<AcisCurve> Trace(
            IReadOnlyList<GeoPoint2> vertices,
            bool hole,
            Frame frame,
            Sources sources,
            Tolerance tolerance
        )
        {
            var ring = new List<GeoPoint2>(vertices);
            double area = 0.0;

            for (int i = 0; i < ring.Count; i++)
            {
                GeoPoint2 a = ring[i];
                GeoPoint2 b = ring[(i + 1) % ring.Count];
                area += a.X * b.Y - b.X * a.Y;
            }

            if ((area > 0.0) == hole)
            {
                ring.Reverse();
            }

            double point = tolerance.EqualPoint;
            int n = ring.Count;
            var pieces = new Piece[n];

            for (int i = 0; i < n; i++)
            {
                pieces[i].Curve = -1;
                int chord = sources.Find(ring[i], ring[(i + 1) % n], point, out bool forward);

                if (chord < 0 && sources.Extra != null)
                {
                    chord = Spanning(sources, ring[i], ring[(i + 1) % n], frame, point, out forward);
                }

                if (chord < 0)
                {
                    chord = Straight(sources, ring[i], ring[(i + 1) % n], frame, point, out forward);
                }

                if (chord >= 0)
                {
                    pieces[i].Curve = sources.Chords[chord].Curve;
                    pieces[i].Forward = forward;
                    pieces[i].Chord = chord;
                }
            }

            Keep(pieces, ring, frame, sources, point);

            // The runs: from a side where the curve changes, round the loop. A loop whose sides all lie on one curve is that
            // curve whole, where it is a closed one.
            int start = -1;

            for (int i = 0; i < n && start < 0; i++)
            {
                if (pieces[i].Curve != pieces[(i + n - 1) % n].Curve || pieces[i].Curve < 0)
                {
                    start = i;
                }
            }

            // A closed spline is left at its seam, where the chords' parameters start again, so a run starts there.
            for (int i = 0; i < n && start < 0; i++)
            {
                if (Restarts(pieces[(i + n - 1) % n], pieces[i], sources))
                {
                    start = i;
                }
            }

            var curves = new List<AcisCurve>();

            if (start < 0)
            {
                AcisCurve whole = sources.Curves[pieces[0].Curve];

                if (whole.IsFull)
                {
                    // A circle or ellipse that no cut touched, run the way the loop runs.
                    curves.Add(pieces[0].Forward ? whole : whole.Reversed());
                    return curves;
                }

                start = 0;
            }
            else if (curves.Count == 0 && WholeSpline(pieces, sources) is AcisCurve spline)
            {
                // A closed spline that no cut touched, whose seam is the only break in it: the spline itself.
                curves.Add(pieces[start].Forward ? spline : spline.Reversed());
                return curves;
            }

            var runs = new List<int[]>();

            for (int s = 0; s < n; )
            {
                int index = (start + s) % n;
                int curve = pieces[index].Curve;
                int length = 1;

                // A run goes on while the next side lies on the same curve (an arc, the way it turns the same too).
                while (
                    curve >= 0
                    && s + length < n
                    && pieces[(start + s + length) % n].Curve == curve
                    && (
                        sources.Curves[curve].IsLine
                        || pieces[(start + s + length) % n].Forward == pieces[index].Forward
                    )
                    && !Restarts(pieces[(start + s + length - 1) % n], pieces[(start + s + length) % n], sources)
                )
                {
                    length++;
                }

                runs.Add(new[] { index, length });
                s += length;
            }

            // The points the runs meet at: each the exact meeting of its two curves, or the end of an input curve it is near.
            var meets = new List<AcisVec>();

            for (int r = 0; r < runs.Count; r++)
            {
                int[] next = runs[r];
                int[] before = runs[(r + runs.Count - 1) % runs.Count];
                AcisVec at = frame.To3(ring[next[0]]);
                int a = pieces[before[0]].Curve;
                int b = pieces[next[0]].Curve;
                int last = (before[0] + before[1] - 1) % n;
                AcisVec back = frame.To3(ring[(next[0] + n - 1) % n]);
                AcisVec on = frame.To3(ring[(next[0] + 1) % n]);
                meets.Add(Meet(at, back, on, a, b, sources, point, pieces[last].Chord, pieces[next[0]].Chord));
            }

            for (int r = 0; r < runs.Count; r++)
            {
                int[] run = runs[r];
                AcisVec from = meets[r];
                AcisVec to = meets[(r + 1) % runs.Count];
                int curve = pieces[run[0]].Curve;
                AcisCurve made;

                if (curve < 0 || sources.Curves[curve].IsLine)
                {
                    made = AcisCurve.Line(from, to);
                }
                else if (sources.Curves[curve].IsSpline)
                {
                    double along = 0.0;

                    for (int i = 0; i < run[1]; i++)
                    {
                        along += ring[(run[0] + i) % n].DistanceTo(ring[(run[0] + i + 1) % n]);
                    }

                    AcisCurve of = sources.Curves[curve];

                    // One run round the whole of a closed spline, from a point back to it, as where all its sides were taken as
                    // those of one spline of two that lie within the tolerance of each other: the spline itself.
                    if (runs.Count == 1 && along > 0.5 * of.Length && of.Start.DistanceTo(of.End) <= 1E-6)
                    {
                        curves.Add(pieces[run[0]].Forward ? of : of.Reversed());
                        return curves;
                    }

                    made = Part(
                        of,
                        pieces[run[0]],
                        pieces[(run[0] + run[1] - 1) % n],
                        from,
                        to,
                        along < 0.5 * of.Length,
                        sources,
                        point
                    );
                }
                else
                {
                    made = Arc(sources.Curves[curve], ring, run, from, to, frame);
                }

                if (made != null && (made.IsFull || made.Length > point * 0.01))
                {
                    curves.Add(made);
                }
            }

            return curves;
        }

        // A side over several chords of one curve: cut at the meetings too, a curve has chords so short that they lie in a line,
        // and the booleans make one side of them. The curve of the chord its middle lies on, where both its ends are on it.
        private static int Spanning(
            Sources sources,
            GeoPoint2 u,
            GeoPoint2 v,
            Frame frame,
            double tolerance,
            out bool forward
        )
        {
            var middle = new GeoPoint2(0.5 * (u.X + v.X), 0.5 * (u.Y + v.Y));
            int chord = sources.Find(middle, middle, tolerance, out _);
            forward = true;

            if (chord < 0)
            {
                return -1;
            }

            AcisCurve curve = sources.Curves[sources.Chords[chord].Curve];

            if (Apart(curve, frame.To3(u), out _) > tolerance || Apart(curve, frame.To3(v), out _) > tolerance)
            {
                return -1;
            }

            GeoPoint2 a = sources.Chords[chord].A;
            GeoPoint2 b = sources.Chords[chord].B;
            forward = (v.X - u.X) * (b.X - a.X) + (v.Y - u.Y) * (b.Y - a.Y) >= 0.0;
            return chord;
        }

        // A side over two lines that run on straight, which the booleans make one side of: the line its middle lies on, where both
        // its ends are on that line run on. A box whose bottom is two lines, united with a circle, ended its arc 0.00004 short
        // of the bottom without it, at the chord's point.
        private static int Straight(
            Sources sources,
            GeoPoint2 u,
            GeoPoint2 v,
            Frame frame,
            double tolerance,
            out bool forward
        )
        {
            var middle = new GeoPoint2(0.5 * (u.X + v.X), 0.5 * (u.Y + v.Y));
            int chord = sources.Find(middle, middle, tolerance, out _);
            forward = true;

            if (chord < 0 || !sources.Curves[sources.Chords[chord].Curve].IsLine)
            {
                return -1;
            }

            GeoPoint2 a = sources.Chords[chord].A;
            GeoPoint2 b = sources.Chords[chord].B;
            double dx = b.X - a.X;
            double dy = b.Y - a.Y;
            double length = Math.Sqrt(dx * dx + dy * dy);

            if (
                !(length > tolerance)
                || Math.Abs((u.X - a.X) * dy - (u.Y - a.Y) * dx) > tolerance * length
                || Math.Abs((v.X - a.X) * dy - (v.Y - a.Y) * dx) > tolerance * length
            )
            {
                return -1;
            }

            forward = (v.X - u.X) * dx + (v.Y - u.Y) * dy >= 0.0;
            return chord;
        }

        // Where the chords of two splines lie within the tolerance of each other, as two pieces of one curve do, a side is as
        // near to either: it goes on the spline given first, so that a spline is followed to where it ends, as AutoCAD keeps
        // the first region's edge to its end and takes the next one's from there.
        private static void Keep(Piece[] pieces, List<GeoPoint2> ring, Frame frame, Sources sources, double tolerance)
        {
            int n = pieces.Length;

            // Along the loop and back, twice round each, for a run that goes over the first side.
            foreach (int step in new[] { 1, -1 })
            {
                for (int k = 1; k < 2 * n; k++)
                {
                    int i = ((step * k % n) + n) % n;
                    Piece before = pieces[(i - step + n) % n];

                    if (
                        before.Curve < 0
                        || pieces[i].Curve <= before.Curve
                        || !sources.Curves[before.Curve].IsSpline
                        || !sources.Curves[pieces[i].Curve].IsSpline
                    )
                    {
                        continue;
                    }

                    AcisCurve curve = sources.Curves[before.Curve];
                    AcisVec u = frame.To3(ring[i]);
                    AcisVec v = frame.To3(ring[(i + 1) % n]);
                    Chord hint = sources.Chords[before.Chord];
                    double a = Near(curve, u, hint);
                    double b = Near(curve, v, hint);

                    // Its middle too: a long side of another edge may run from one point of the spline to another.
                    AcisVec half = (u + v) * 0.5;

                    if (
                        curve.Spline.At(a).DistanceTo(u) > tolerance
                        || curve.Spline.At(b).DistanceTo(v) > tolerance
                        || curve.Spline.At(Near(curve, half, hint)).DistanceTo(half) > tolerance
                    )
                    {
                        continue;
                    }

                    KeyValuePair<int, int> chords = sources.SplineChords[before.Curve];
                    double middle = 0.5 * (a + b);

                    // A side over the seam of a closed spline has its two parameters at the two ends of it.
                    if (Math.Abs(b - a) > 0.5 * (curve.T1 - curve.T0) && curve.Start.DistanceTo(curve.End) <= 1E-6)
                    {
                        middle = a > b ? 0.5 * (a + curve.T1) : 0.5 * (a + curve.T0);
                        b = a + (a > b ? 1.0 : -1.0);
                    }

                    // The first of the spline's chords, which stand in the order of their parameters, that reaches the middle.
                    int low = chords.Key;
                    int high = chords.Value;

                    while (low < high)
                    {
                        int c = (low + high) / 2;

                        if (sources.Chords[c].To < middle)
                        {
                            low = c + 1;
                        }
                        else
                        {
                            high = c;
                        }
                    }

                    if (low < chords.Value && middle >= sources.Chords[low].From && middle <= sources.Chords[low].To)
                    {
                        pieces[i].Curve = before.Curve;
                        pieces[i].Chord = low;
                        pieces[i].Forward = b >= a;
                    }
                }
            }
        }

        // Whether two sides in a row lie on one spline but the second starts its parameters again: the seam of a closed one.
        // Told by the chords' places in the spline and not by their parameters, since one straight side may take most of them.
        private static bool Restarts(Piece before, Piece after, Sources sources)
        {
            if (before.Curve < 0 || before.Curve != after.Curve || !sources.Curves[before.Curve].IsSpline)
            {
                return false;
            }

            KeyValuePair<int, int> chords = sources.SplineChords[before.Curve];
            int half = (chords.Value - chords.Key) / 2;
            return before.Forward ? before.Chord - after.Chord > half : after.Chord - before.Chord > half;
        }

        // The closed spline a whole loop runs round once, where every side lies on it, one way; null where it does not.
        private static AcisCurve WholeSpline(Piece[] pieces, Sources sources)
        {
            int curve = pieces[0].Curve;

            if (curve < 0 || !sources.Curves[curve].IsSpline)
            {
                return null;
            }

            int restarts = 0;
            double covered = 0.0;

            for (int i = 0; i < pieces.Length; i++)
            {
                if (pieces[i].Curve != curve || pieces[i].Forward != pieces[0].Forward)
                {
                    return null;
                }

                Chord chord = sources.Chords[pieces[i].Chord];
                covered += chord.To - chord.From;
                restarts += Restarts(pieces[(i + pieces.Length - 1) % pieces.Length], pieces[i], sources) ? 1 : 0;
            }

            AcisCurve whole = sources.Curves[curve];
            bool all = covered > (whole.T1 - whole.T0) * (1.0 - 1E-9);
            return restarts == 1 && all && whole.Start.DistanceTo(whole.End) <= 1E-6 ? whole : null;
        }

        /// <summary>
        /// The piece of an input spline a run of sides follows, between two points: from the parameter of the first to that of
        /// the second, found near the sides at the run's ends.
        /// </summary>
        private static AcisCurve Part(
            AcisCurve curve,
            Piece first,
            Piece last,
            AcisVec from,
            AcisVec to,
            bool shortRun,
            Sources sources,
            double point
        )
        {
            double a = Near(curve, from, sources.Chords[first.Chord]);
            double b = Near(curve, to, sources.Chords[last.Chord]);

            // At the seam of a closed spline the point is both its ends: the run starts at one and stops at the other.
            // Never longer on the curve than half the point tolerance: of a spline 10,000 km long a ten millionth is a
            // millimetre, and the side of a lens 0.006 long was dropped as nothing.
            double speed = curve.Spline.VelocityAt(0.5 * (a + b)).Length;
            double tiny = 1E-7 * (curve.T1 - curve.T0);
            tiny = speed > 0.0 ? Math.Min(tiny, 0.5 * point / speed) : tiny;
            bool closed = curve.Start.DistanceTo(curve.End) <= 1E-6;

            if (closed && shortRun)
            {
                // A short run goes the short way, whatever its sides say: a short run from the seam to the seam is nothing,
                // not the whole spline. At the seam the parameter is that of the end of the spline its chord is nearer.
                KeyValuePair<int, int> chords = sources.SplineChords[first.Curve];
                int middle = (chords.Key + chords.Value) / 2;

                if (a <= curve.T0 + tiny || a >= curve.T1 - tiny)
                {
                    a = first.Chord < middle ? curve.T0 : curve.T1;
                }

                if (b <= curve.T0 + tiny || b >= curve.T1 - tiny)
                {
                    b = last.Chord < middle ? curve.T0 : curve.T1;
                }
            }
            else if (closed && first.Forward)
            {
                a = a >= curve.T1 - tiny ? curve.T0 : a;
                b = b <= curve.T0 + tiny ? curve.T1 : b;
            }
            else if (closed)
            {
                a = a <= curve.T0 + tiny ? curve.T1 : a;
                b = b >= curve.T1 - tiny ? curve.T0 : b;
            }

            double low = Math.Min(a, b);
            double high = Math.Max(a, b);

            if (!(high - low > tiny))
            {
                return null;
            }

            AcisSpline part = curve.Spline.Piece(low, high);
            AcisCurve made = AcisCurve.FromSpline(part, part == curve.Spline ? curve.Closure : 0, curve.AgainstEdge);
            // From the first point to the second.
            return a < b ? made : made.Reversed();
        }

        // The parameter of a spline at a point near a chord of it: from the point's place along the chord, by Newton's steps.
        private static double Near(AcisCurve curve, AcisVec point, Chord chord)
        {
            double span = chord.To - chord.From;
            AcisVec a = curve.Spline.At(chord.From);
            AcisVec b = curve.Spline.At(chord.To);
            AcisVec along = b - a;
            double squared = along.Dot(along);
            double t = chord.From + span * (squared > 0.0 ? (point - a).Dot(along) / squared : 0.0);
            t = Math.Max(curve.T0, Math.Min(curve.T1, t));

            for (int i = 0; i < 30; i++)
            {
                AcisVec velocity = curve.Spline.VelocityAt(t);
                double speed = velocity.Dot(velocity);

                if (!(speed > 0.0))
                {
                    break;
                }

                double step = (point - curve.Spline.At(t)).Dot(velocity) / speed;
                t = Math.Max(curve.T0, Math.Min(curve.T1, t + step));

                if (Math.Abs(step) <= 1E-14 * (1.0 + Math.Abs(t)))
                {
                    break;
                }
            }

            double off = curve.Spline.At(t).DistanceTo(point);

            // A spline of degree one turns corners, where the steps stop short of a point on another of its sides.
            if (curve.Spline.Degree == 1 && off > 1E-2)
            {
                double nearest = curve.Spline.ParameterOf(point);

                if (curve.Spline.At(nearest).DistanceTo(point) <= 1E-3)
                {
                    return nearest;
                }
            }

            // Far from the chord, as at a side the booleans moved, the nearest point of the whole spline.
            return off <= 4.0 * along.Length + 1E-2 ? t : curve.Spline.ParameterOf(point);
        }

        /// <summary>
        /// The arc of an input ellipse a run of sides follows, between two points: from the parameter of the first to that of the
        /// second, turning as the sides do (the sweep nearest the sum of the sides' own turns).
        /// </summary>
        private static AcisCurve Arc(
            AcisCurve curve,
            List<GeoPoint2> ring,
            int[] run,
            AcisVec from,
            AcisVec to,
            Frame frame
        )
        {
            int n = ring.Count;
            double turned = 0.0;

            for (int i = 0; i < run[1]; i++)
            {
                double a = curve.ParameterOf(frame.To3(ring[(run[0] + i) % n]));
                double b = curve.ParameterOf(frame.To3(ring[(run[0] + i + 1) % n]));
                double d = b - a;

                while (d > Math.PI)
                {
                    d -= 2.0 * Math.PI;
                }

                while (d < -Math.PI)
                {
                    d += 2.0 * Math.PI;
                }

                turned += d;
            }

            double t0 = curve.ParameterOf(from);
            double sweep = curve.ParameterOf(to) - t0;
            sweep -= 2.0 * Math.PI * Math.Round((sweep - turned) / (2.0 * Math.PI));

            if (Math.Abs(sweep) < 1E-12)
            {
                return null;
            }

            bool circle = Math.Abs(curve.Ratio - 1.0) < 1E-12;

            if (circle)
            {
                return AcisCurve.Arc(curve.Center, curve.Normal, curve.At(t0), sweep);
            }

            AcisCurve forwardArc =
                sweep > 0.0
                    ? AcisCurve.Ellipse(curve.Center, curve.Normal, curve.Major, curve.Ratio, t0, t0 + sweep)
                    : AcisCurve.Ellipse(curve.Center, curve.Normal, curve.Major, curve.Ratio, t0 + sweep, t0);
            return sweep > 0.0 ? forwardArc : forwardArc.Reversed();
        }

        /// <summary>
        /// Where two runs meet: the end of an input curve within half the point tolerance of the point the booleans gave, else the
        /// meeting of the two curves nearest that point, else the point as it is.
        /// </summary>
        private static AcisVec Meet(
            AcisVec at,
            AcisVec back,
            AcisVec on,
            int a,
            int b,
            Sources sources,
            double tolerance,
            int chordA,
            int chordB
        )
        {
            AcisVec best = at;
            double bestDistance = tolerance * 0.5;
            bool snapped = false;

            foreach (AcisVec end in sources.Ends)
            {
                double d = end.DistanceTo(at);

                if (d < bestDistance)
                {
                    best = end;
                    bestDistance = d;
                    snapped = true;
                }
            }

            if (snapped || a < 0 || b < 0 || a == b)
            {
                return best;
            }

            AcisCurve first = sources.Curves[a];
            AcisCurve second = sources.Curves[b];

            // Two splines that run along one another cross nowhere: one hands over to the other where either of them ends, an
            // end on one of the two sides of the answer that meet here. A straight stretch is one long chord, and an end
            // farther along it than the answer goes is no place to hand over.
            if (first.IsSpline && second.IsSpline)
            {
                double near = Math.Max(Length(sources.Chords[chordA]), Length(sources.Chords[chordB]));

                foreach (AcisVec end in new[] { first.Start, first.End, second.Start, second.End })
                {
                    double d = end.DistanceTo(at);

                    // Halfway there both curves must run too: a corner of one may lie on a straight stretch of the other.
                    AcisVec half = (at + end) * 0.5;

                    if (
                        d < near
                        && (Off(end, back, at) <= tolerance || Off(end, at, on) <= tolerance)
                        && first.PointAt(first.ParameterOf(half)).DistanceTo(half) <= tolerance
                        && second.PointAt(second.ParameterOf(half)).DistanceTo(half) <= tolerance
                        && first.PointAt(first.ParameterOf(end)).DistanceTo(end) <= tolerance
                        && second.PointAt(second.ParameterOf(end)).DistanceTo(end) <= tolerance
                    )
                    {
                        best = end;
                        near = d;
                    }
                }

                if (best.DistanceTo(at) > 0.0)
                {
                    return best;
                }
            }

            double s = first.IsSpline ? Near(first, at, sources.Chords[chordA]) : first.ParameterOf(at);
            double t = second.IsSpline ? Near(second, at, sources.Chords[chordB]) : second.ParameterOf(at);

            for (int i = 0; i < 30; i++)
            {
                AcisVec gap = first.PointAt(s) - second.PointAt(t);

                if (gap.Length < 1E-13 * (1.0 + at.Length))
                {
                    break;
                }

                AcisVec u = first.VelocityAt(s);
                AcisVec v = second.VelocityAt(t) * -1.0;

                // Least squares on the plane of the two curves: solve [u v] [ds dt] = -gap through the normal equations.
                double uu = u.Dot(u);
                double uv = u.Dot(v);
                double vv = v.Dot(v);
                double det = uu * vv - uv * uv;

                if (Math.Abs(det) < 1E-18 * uu * vv)
                {
                    return at;
                }

                double gu = -gap.Dot(u);
                double gv = -gap.Dot(v);
                s += (gu * vv - gv * uv) / det;
                t += (uu * gv - uv * gu) / det;
            }

            AcisVec met = (first.PointAt(s) + second.PointAt(t)) * 0.5;

            // A spline met at a shallow angle is crossed further from where the chords cross than the tolerance says: as far
            // as a chord is long.
            double reach = tolerance * 4.0;

            if (first.IsSpline)
            {
                reach = Math.Max(reach, Length(sources.Chords[chordA]));
            }

            if (second.IsSpline)
            {
                reach = Math.Max(reach, Length(sources.Chords[chordB]));
            }

            return (first.PointAt(s) - second.PointAt(t)).Length <= tolerance * 0.01 && met.DistanceTo(at) <= reach
                ? met
                : at;

            static double Length(Chord chord) => chord.A.DistanceTo(chord.B);

            static double Off(AcisVec p, AcisVec from, AcisVec to)
            {
                AcisVec side = to - from;
                double squared = side.Dot(side);
                double t = squared > 0.0 ? Math.Max(0.0, Math.Min(1.0, (p - from).Dot(side) / squared)) : 0.0;
                return p.DistanceTo(from + side * t);
            }
        }

        #endregion
    }
}
