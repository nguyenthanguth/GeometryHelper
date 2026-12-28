using System;
using System.Collections.Generic;
using System.Globalization;
using GeometryHelper.Geometry;
using static GeometryHelper.Dxf.DxfLeaderGroups;

namespace GeometryHelper.Dxf
{
    public sealed partial class DxfHatch
    {
        /// <summary>
        /// Gets the lines a HATCH filled with a pattern breaks into, as AutoCAD's EXPLODE breaks one: the dashes of each line of
        /// its pattern (<see cref="GetPatternDefinitionAt"/>), as the HATCH holds them, cut by its loops, each a LINE with the
        /// HATCH's look, a dot of the pattern a LINE of no length, as ezdxf's <c>hatch_entity</c> draws them. The lines of a pattern
        /// line run from its base point and every offset from it; each is cut where it crosses the loops, its stretches inside
        /// them kept by the even-odd rule, and its dashes laid from the line's own base point. The loops it is cut by are those
        /// the <see cref="HatchStyle"/> fills: every loop in the normal style; in the outer style those flagged external or
        /// outermost (1 or 16 of their type), and ignoring islands those flagged external, as AutoCAD 2021 and ezdxf take them,
        /// so that a square in the outer style round a circle of radius 7 and one of radius 3 in it, both flagged outermost, is
        /// hatched inside the smaller circle too, as AutoCAD's <c>Explode</c> hatches it; where no loop is so flagged, those two
        /// styles draw nothing, as AutoCAD draws nothing there, whatever lies inside what (which <see cref="Area"/> goes by,
        /// as AutoCAD's <c>Area</c> does). Lines, arcs, ellipses and splines of a loop are cut where they are
        /// crossed, an arc and an ellipse exactly, a spline to the bit within each sixteenth of a span of its knots; a dot that
        /// falls on a loop where its line crosses it is kept, but a line of the pattern that runs along a straight edge of a loop
        /// gives nothing along it, as AutoCAD gives nothing there: a square 30 by 20 filled with DOTS from its corner, the dots
        /// 1.5875 apart, gives 228 dots, none on its bottom edge. A square 30 by 20
        /// filled with ANSI31, the one line at 45 degrees 3.175 apart, gives 11 LINEs; the same round a circle of radius 5 about
        /// its middle in the normal style gives 14, the three lines that cross the circle broken in two. The parts run pattern
        /// line by pattern line, then by the index of the line from the base point, the least first, then along the line, each
        /// from its start along the angle of its pattern line. Where a loop is flagged <see cref="DxfHatchLoopTypes.NotClosed"/>, or
        /// an end of one of its curves meets no other's, a line through the end of an edge is counted as AutoCAD 2021 counts it,
        /// not at all at the point of a V, and a line with an odd count of crossings leaves the middle one out, as
        /// AutoCAD 2021 does: over a rectangle from 0 to 400 with loose lines across it at 50, 90 and 150, it is drawn from 0 to
        /// 50 and from 150 to 400.
        /// </summary>
        /// <returns>The entities, in no file, to be added to a drawing by <see cref="DxfBlockTableRecord.AppendEntity(DxfEntity)"/>.</returns>
        /// <exception cref="NotSupportedException">Thrown for a solid fill and a gradient, which the library does not break; and for
        /// a pattern the HATCH holds no lines of, AutoCAD's own pattern file being AutoCAD's: one the drawing's
        /// <see cref="DxfDatabase.PatternSearchPath"/> found in none of its files when the pattern was given.</exception>
        /// <exception cref="InvalidOperationException">Thrown, before anything is made, when a loop has an edge that is no shape;
        /// when the pattern would give more than the 2 000 000 entities of <see cref="DxfReadOptions.MaxPlacedEntities"/>, or its
        /// lines would cross the loops more than 32 000 000 times, which holds what the crossings take to half a gigabyte, the
        /// parts they give aside; or when the loops lie more than 2^52 of the pattern's
        /// spacings, or of the lengths of its dashes, from its base point, where one line or length is not told from the next.</exception>
        public override IReadOnlyList<DxfEntity> Explode() => Laid(false);

        /// <summary>
        /// The LINEs of the pattern as AutoCAD 2021 writes them when it saves R12: those <see cref="Explode"/> gives, but the lines of the
        /// last pattern line first and those of the first last, and the parts of each line of a pattern from its last to its first
        /// (ANSI37, two pattern lines, writes the lines at 135 degrees before those at 45; a line broken in two by a hole writes
        /// its second piece first; a dot that falls on the far end of a stretch is left out, as the dots at x = 60 on the right edge of a
        /// rectangle 60 by 30 filled with DOTS are; probed in its console).
        /// </summary>
        /// <exception cref="NotSupportedException">Thrown as <see cref="Explode"/> says.</exception>
        /// <exception cref="InvalidOperationException">Thrown as <see cref="Explode"/> says.</exception>
        internal IReadOnlyList<DxfEntity> R12Lines() => Laid(true);

        private IReadOnlyList<DxfEntity> Laid(bool lastFirst)
        {
            if (IsGradient)
            {
                throw new NotSupportedException(
                    "A gradient fill is not broken into other entities by the library: what AutoCAD's EXPLODE makes of one is not worked out."
                );
            }

            Parts record = Record();

            if (Whole(record.Text(70), 1) == 1)
            {
                throw new NotSupportedException(
                    "A solid fill is not broken into other entities by the library: what AutoCAD's EXPLODE makes of one is not worked out."
                );
            }

            List<double[]> definitions = Lines(record);

            if (definitions.Count == 0)
            {
                throw new NotSupportedException(
                    "The pattern "
                        + PatternName
                        + " of the HATCH holds no lines: they are in AutoCAD's own pattern file, which the library does not have."
                );
            }

            Snapshot snapshot = Snap();
            List<Stretches> sets = Stretched(snapshot, definitions, out long count);
            var look = new Look(this);
            GeoVector3 normal = snapshot.Normal;
            double elevation = snapshot.Elevation;
            var parts = new List<DxfEntity>((int)count);

            if (lastFirst)
            {
                sets.Reverse();
            }

            foreach (Stretches stretches in sets)
            {
                stretches.Lay(
                    (a, b) =>
                    {
                        var line = new DxfLine(
                            OcsToWorld(normal, new GeoPoint3(a.X, a.Y, elevation)),
                            OcsToWorld(normal, new GeoPoint3(b.X, b.Y, elevation))
                        );
                        look.GiveTo(line);
                        parts.Add(line);
                    },
                    lastFirst
                );
            }

            return parts.AsReadOnly();
        }

        /// <summary>
        /// Works out the lines of the pattern, as AutoCAD's <c>EvaluateHatch</c> works them out: those <see cref="Explode"/>
        /// draws, as <see cref="GetHatchLinesData"/> gives them, kept for the queries of the lines while the HATCH is not changed.
        /// A solid fill and a gradient have none. The library counts the lines it lays, so the estimate AutoCAD can be asked to
        /// make of their number first, low or not, changes nothing here.
        /// </summary>
        /// <param name="underEstimateNumLines">Whether AutoCAD is to estimate the number of the lines low before it lays them; of
        /// no effect in the library, which counts them exactly.</param>
        /// <exception cref="NotSupportedException">Thrown for a pattern the HATCH holds no lines of, AutoCAD's own pattern file
        /// being AutoCAD's, as <see cref="Explode"/> says.</exception>
        /// <exception cref="InvalidOperationException">Thrown as <see cref="Explode"/> throws: when a loop has an edge that is no
        /// shape, the lines would be more than the 2 000 000 of <see cref="DxfReadOptions.MaxPlacedEntities"/> or cross the loops
        /// more than 32 000 000 times, or the loops lie more than 2^52 spacings or lengths of dashes from the pattern's base
        /// point.</exception>
        public void EvaluateHatch(bool underEstimateNumLines) => HatchLines();

        /// <summary>
        /// Gets how many lines the pattern draws, as AutoCAD's <c>NumberOfHatchLines</c>: each dash and dot of each pattern line
        /// cut by the loops, as <see cref="Explode"/> draws them; nought for a solid fill and a gradient. A square 30 by 20
        /// filled with a pattern made by the user of lines at 45 degrees 3.175 apart, as ANSI31's, draws 11; the same round a
        /// circle of radius 5 about its middle in the normal style draws 14. They are worked out when first asked for and kept
        /// while the HATCH is not changed, so that asking for them line by line takes no longer than asking for all of them;
        /// kept, they take 32 bytes a line, 32 MB for a million, for as long as the HATCH's object is held.
        /// </summary>
        /// <exception cref="NotSupportedException">Thrown for a pattern the HATCH holds no lines of, as <see cref="EvaluateHatch"/> says.</exception>
        /// <exception cref="InvalidOperationException">Thrown as <see cref="EvaluateHatch"/> says.</exception>
        public int NumberOfHatchLines => HatchLines().Length;

        /// <summary>
        /// Gets a line the pattern draws, as AutoCAD's <c>GetHatchLineDataAt</c>: in the plane of the HATCH, in the system of its
        /// normal as its loops are held, from where it starts to where it ends; a dot from a point to itself. It is the line of
        /// the index <see cref="Explode"/> gives, in its plane, to the bit: pattern line by pattern line, then by the index of
        /// the line from the base point, the least first, then along the line.
        /// </summary>
        /// <param name="index">The index of the line, from nought.</param>
        /// <returns>The line.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the pattern draws no line of the index.</exception>
        /// <exception cref="NotSupportedException">Thrown for a pattern the HATCH holds no lines of, as <see cref="EvaluateHatch"/> says.</exception>
        /// <exception cref="InvalidOperationException">Thrown as <see cref="EvaluateHatch"/> says.</exception>
        public GeoLine2 GetHatchLineDataAt(int index)
        {
            GeoLine2[] lines = HatchLines();

            if (index < 0 || index >= lines.Length)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(index),
                    index,
                    "The pattern draws " + lines.Length.ToString(CultureInfo.InvariantCulture) + " lines, from nought."
                );
            }

            return lines[index];
        }

        /// <summary>
        /// Gets every line the pattern draws, as AutoCAD's <c>GetHatchLinesData</c>: in the plane of the HATCH, in the system of
        /// its normal, in the order and to the bit of <see cref="GetHatchLineDataAt"/>; none for a solid fill and a gradient. A
        /// square 30 by 20 filled with a pattern made by the user of lines at 45 degrees 3.175 apart gives 11 lines, each from
        /// one side of the square to another.
        /// </summary>
        /// <returns>The lines, a list that cannot be changed.</returns>
        /// <exception cref="NotSupportedException">Thrown for a pattern the HATCH holds no lines of, as <see cref="EvaluateHatch"/> says.</exception>
        /// <exception cref="InvalidOperationException">Thrown as <see cref="EvaluateHatch"/> says.</exception>
        public IReadOnlyList<GeoLine2> GetHatchLinesData() => Array.AsReadOnly(HatchLines());

        /// <summary>
        /// The lines the pattern draws in the plane of the HATCH, as <see cref="Explode"/> lays them, worked out once for the
        /// record: none for a solid fill and a gradient.
        /// </summary>
        /// <exception cref="NotSupportedException">Thrown for a pattern the HATCH holds no lines of.</exception>
        /// <exception cref="InvalidOperationException">Thrown as <see cref="Stretched"/> throws.</exception>
        private GeoLine2[] HatchLines()
        {
            Snapshot snapshot = Snap();

            if (snapshot.HatchLines != null)
            {
                return snapshot.HatchLines;
            }

            List<Stretches> sets = Kept(snapshot, out long count);
            var lines = new GeoLine2[count];
            int at = 0;

            foreach (Stretches stretches in sets)
            {
                stretches.Lay((a, b) => lines[at++] = new GeoLine2(a, b));
            }

            snapshot.HatchLines = lines;
            return lines;
        }

        /// <summary>The stretches of the lines <see cref="HatchLines"/> lays: none for a solid fill and a gradient.</summary>
        /// <exception cref="NotSupportedException">Thrown for a pattern the HATCH holds no lines of.</exception>
        /// <exception cref="InvalidOperationException">Thrown as <see cref="Stretched"/> throws.</exception>
        private List<Stretches> Kept(Snapshot snapshot, out long count)
        {
            Parts record = Record();

            if (Gradient(record)?.Kind == 1 || Whole(record.Text(70), 1) == 1)
            {
                count = 0;
                return new List<Stretches>();
            }

            List<double[]> definitions = Lines(record);

            if (definitions.Count == 0)
            {
                throw new NotSupportedException(
                    "The pattern "
                        + PatternName
                        + " of the HATCH holds no lines: they are in AutoCAD's own pattern file, which the library does not have."
                );
            }

            return Stretched(snapshot, definitions, out count);
        }

        /// <summary>The lines of each pattern line cut by the loops, and how many parts they give together.</summary>
        /// <exception cref="InvalidOperationException">Thrown when a loop has an edge that is no shape; when the parts would be
        /// more than <see cref="DxfReadOptions.MaxPlacedEntities"/>, or the crossings too many to hold; or when the loops lie
        /// more than 2^52 spacings or lengths of dashes from the pattern's base point.</exception>
        private List<Stretches> Stretched(Snapshot snapshot, List<double[]> definitions, out long count)
        {
            List<List<PatternCurve>> loops = Cutting(snapshot, out bool open, out bool loose);
            int most = new DxfReadOptions().MaxPlacedEntities;
            var sets = new List<Stretches>();
            count = 0;
            Slits slits = open ? null : new Slits(loops);

            foreach (double[] definition in definitions)
            {
                var stretches = new Stretches(definition);
                stretches.Cut(loops, open, loose, slits, most - count);
                count += stretches.Dashes();

                if (count > most)
                {
                    throw new InvalidOperationException(
                        "The pattern of the HATCH "
                            + (Handle ?? string.Empty)
                            + " would give more than "
                            + most.ToString(CultureInfo.InvariantCulture)
                            + " entities, the bound of DxfReadOptions.MaxPlacedEntities."
                    );
                }

                sets.Add(stretches);
            }

            return sets;
        }

        /// <summary>
        /// The loops the pattern is cut by, as the <see cref="HatchStyle"/> fills them, each the curves it runs along in the plane
        /// of the HATCH, the end of each on the start of the next where they meet within <see cref="Tolerance.Default"/>, so
        /// that a pattern line through a corner crosses the loop there once or not at all.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when a loop has an edge that is no shape.</exception>
        private List<List<PatternCurve>> Cutting(Snapshot snapshot, out bool open, out bool loose)
        {
            open = false;
            loose = false;
            DxfHatchStyle style = HatchStyle;
            double tolerance = Tolerance.Default.EqualPoint;
            var loops = new List<List<PatternCurve>>();

            // Beside the normal style, the loops the style takes are those flagged external (1), or outermost (16) too.
            int wanted = style == DxfHatchStyle.Outer ? 17 : 1;

            for (int i = 0; i < snapshot.Loops.Count; i++)
            {
                LoopData loop = LoopData.Read(snapshot.Loops[i]);

                if (style != DxfHatchStyle.Normal && (loop.Flags & wanted) == 0)
                {
                    continue;
                }

                var curves = new List<PatternCurve>();

                try
                {
                    if (loop.IsPolyline)
                    {
                        Bulged(loop, curves);
                    }
                    else
                    {
                        foreach (Edge edge in loop.Edges)
                        {
                            curves.Add(edge.Curve());
                        }
                    }
                }
                catch (ArgumentException e)
                {
                    throw new InvalidOperationException(
                        "The loop "
                            + i.ToString(CultureInfo.InvariantCulture)
                            + " of the HATCH has an edge that is no shape: "
                            + e.Message,
                        e
                    );
                }

                for (int c = 0; c < curves.Count; c++)
                {
                    PatternCurve next = curves[(c + 1) % curves.Count];

                    if (curves[c].End.DistanceTo(next.Start) <= tolerance)
                    {
                        curves[c].End = next.Start;
                    }
                }

                loops.Add(curves);

                // A loop whose curves do not meet end to start is loose, flagged so or not.
                open |= loop.IsOpen;
                loose |= curves.Count > 0 && !Closes(curves, tolerance);
            }

            return loops;
        }

        // Whether each end of a curve meets an end no other has taken, so that the loop closes in whatever order its curves are
        // listed and whichever way each runs. AutoCAD 2021 cuts a square of four LINEs, one listed backwards, as a closed one.
        private static bool Closes(List<PatternCurve> curves, double tolerance)
        {
            var ends = new List<GeoPoint2>(curves.Count * 2);

            foreach (PatternCurve curve in curves)
            {
                ends.Add(curve.Start);
                ends.Add(curve.End);
            }

            ends.Sort((p, q) => p.X != q.X ? p.X.CompareTo(q.X) : p.Y.CompareTo(q.Y));
            var taken = new bool[ends.Count];

            for (int i = 0; i < ends.Count; i++)
            {
                for (int j = i + 1; !taken[i] && j < ends.Count && ends[j].X - ends[i].X <= tolerance; j++)
                {
                    if (!taken[j] && ends[i].DistanceTo(ends[j]) <= tolerance)
                    {
                        taken[i] = taken[j] = true;
                    }
                }

                if (!taken[i])
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// The segments of a loop of a polyline: a line or the arc of its bulge from each vertex to the next, and back to the
        /// first where it is closed: an open one's last vertex AutoCAD 2021 joins to nothing, flagged not closed or not.
        /// </summary>
        private static void Bulged(LoopData loop, List<PatternCurve> curves)
        {
            int n = loop.Vertices.Count;
            int segments = loop.Closed ? n : n - 1;

            for (int i = 0; i < segments && n > 1; i++)
            {
                double[] a = loop.Vertices[i];
                double[] b = loop.Vertices[(i + 1) % n];
                var start = new GeoPoint2(a[0], a[1]);
                var end = new GeoPoint2(b[0], b[1]);
                double angle = 4.0 * Math.Atan(a[2]);
                double dx = b[0] - a[0];
                double dy = b[1] - a[1];
                double chord = Math.Sqrt(dx * dx + dy * dy);
                double sine = Math.Sin(angle * 0.5);

                if (a[2] == 0.0 || chord == 0.0 || sine == 0.0)
                {
                    curves.Add(PatternCurve.Line(start, end));
                    continue;
                }

                double radius = chord / (2.0 * sine);
                double toCentre = radius * Math.Cos(angle * 0.5);
                double cx = (a[0] + b[0]) * 0.5 - dy / chord * toCentre;
                double cy = (a[1] + b[1]) * 0.5 + dx / chord * toCentre;
                double from = Math.Atan2(a[1] - cy, a[0] - cx);
                double r = Math.Abs(radius);
                curves.Add(PatternCurve.Conic(start, end, cx, cy, r, 0.0, 0.0, r, from, from + angle));
            }
        }

        /// <summary>
        /// A curve of a loop as a pattern cuts it, in the plane of the HATCH, from its start to its end as it runs: a line; a
        /// conic, an arc or an ellipse, its point at a parameter t the centre and cos t of one axis and sin t of the other; or a
        /// spline.
        /// </summary>
        private sealed class PatternCurve
        {
            private double _cx;
            private double _cy;
            private double _ux;
            private double _uy;
            private double _vx;
            private double _vy;
            private GeoSpline2 _spline;

            private PatternCurve(GeoPoint2 start, GeoPoint2 end)
            {
                Start = start;
                End = end;
            }

            /// <summary>Where it starts, as it runs.</summary>
            internal GeoPoint2 Start { get; }

            /// <summary>Where it ends, as it runs: the start of the next curve of its loop where they meet.</summary>
            internal GeoPoint2 End { get; set; }

            /// <summary>Whether it is a conic.</summary>
            internal bool IsConic { get; private set; }

            /// <summary>Whether it is a spline.</summary>
            internal bool IsSpline => _spline != null;

            /// <summary>The parameter it starts at: 0 for a line.</summary>
            internal double From { get; private set; }

            /// <summary>The parameter it ends at: 1 for a line.</summary>
            internal double To { get; private set; } = 1.0;

            internal static PatternCurve Line(GeoPoint2 start, GeoPoint2 end) => new PatternCurve(start, end);

            internal static PatternCurve Conic(
                GeoPoint2 start,
                GeoPoint2 end,
                double cx,
                double cy,
                double ux,
                double uy,
                double vx,
                double vy,
                double from,
                double to
            ) =>
                new PatternCurve(start, end)
                {
                    IsConic = true,
                    _cx = cx,
                    _cy = cy,
                    _ux = ux,
                    _uy = uy,
                    _vx = vx,
                    _vy = vy,
                    From = from,
                    To = to,
                };

            internal static PatternCurve Of(GeoPoint2 start, GeoPoint2 end, GeoSpline2 spline) =>
                new PatternCurve(start, end)
                {
                    _spline = spline,
                    From = spline.DomainStart,
                    To = spline.DomainEnd,
                };

            /// <summary>Its point at a parameter.</summary>
            internal GeoPoint2 At(double t)
            {
                if (IsConic)
                {
                    double c = Math.Cos(t);
                    double s = Math.Sin(t);
                    return new GeoPoint2(_cx + c * _ux + s * _vx, _cy + c * _uy + s * _vy);
                }

                if (IsSpline)
                {
                    return _spline.GetPointAtKnot(t);
                }

                return new GeoPoint2(Start.X + (End.X - Start.X) * t, Start.Y + (End.Y - Start.Y) * t);
            }

            /// <summary>
            /// Whether at a parameter a conic runs along a direction and on to the same side of it on both hands: a turn of an
            /// arc within it, or the seam of a whole circle or ellipse that lies there.
            /// </summary>
            internal bool Touches(double t, double dx, double dy)
            {
                if (!IsConic || (t == From || t == To) && !(Math.Abs(Math.Abs(To - From) - 2.0 * Math.PI) <= 1E-9))
                {
                    return false;
                }

                double x = Math.Cos(t) * _vx - Math.Sin(t) * _ux;
                double y = Math.Cos(t) * _vy - Math.Sin(t) * _uy;
                return Math.Abs(dx * y - dy * x) <= 1E-9 * Math.Sqrt(x * x + y * y);
            }

            /// <summary>
            /// The parameters it is cut at so that each piece between two runs one way across the lines of a direction: a line
            /// whole; a conic where it turns back across them, square to them; a spline at sixteen even steps of each span of its
            /// knots. From its start to its end as it runs.
            /// </summary>
            internal List<double> Breaks(double dx, double dy)
            {
                var breaks = new List<double> { From };

                if (IsConic)
                {
                    // Across the lines the curve runs as dx (y - cy) - dy (x - cx), a cos t + b sin t: it turns back where t is the
                    // angle of (a, b), and half a turn on.
                    double a = dx * _uy - dy * _ux;
                    double b = dx * _vy - dy * _vx;
                    double turn = Math.Atan2(b, a);
                    double low = Math.Min(From, To);
                    double high = Math.Max(From, To);
                    var inside = new List<double>();

                    // A conic runs a turn at most, its parameters within a few turns of nought: it turns back three times at most.
                    double t = turn + Math.Ceiling((low - turn) / Math.PI) * Math.PI;

                    for (int step = 0; step < 4; step++, t += Math.PI)
                    {
                        if (!(t < high))
                        {
                            break;
                        }

                        if (t > low)
                        {
                            inside.Add(t);
                        }
                    }

                    if (To < From)
                    {
                        inside.Reverse();
                    }

                    breaks.AddRange(inside);
                }
                else if (IsSpline)
                {
                    IReadOnlyList<double> knots = _spline.Knots;

                    for (int k = 0; k + 1 < knots.Count; k++)
                    {
                        double a = Math.Max(knots[k], From);
                        double b = Math.Min(knots[k + 1], To);

                        for (int step = 1; b > a && step <= 16; step++)
                        {
                            double t = step == 16 ? b : a + (b - a) * step / 16.0;

                            if (t > breaks[breaks.Count - 1] && t < To)
                            {
                                breaks.Add(t);
                            }
                        }
                    }
                }

                breaks.Add(To);
                return breaks;
            }
        }

        /// <summary>
        /// The slits of the loops: two straight edges of one loop that lie on one another, as where a loop runs into the area
        /// and back. A pattern line that crosses one is cut there, as AutoCAD 2021 cuts it: a square 30 by 20 with a slit up
        /// its middle from (15, 2) to the top gets two lines at the height 8, and one at the height 2, where the slit ends.
        /// Found when first asked for, where two crossings of a line meet.
        /// </summary>
        private sealed class Slits
        {
            private readonly List<List<PatternCurve>> _loops;
            private List<(PatternCurve One, PatternCurve Other)> _found;

            internal Slits(List<List<PatternCurve>> loops) => _loops = loops;

            /// <summary>Whether a point lies on two edges of a slit, and not at an end of both.</summary>
            internal bool Crossed(GeoPoint2 p)
            {
                double tolerance = Tolerance.Default.EqualPoint;

                foreach ((PatternCurve one, PatternCurve other) in _found ?? (_found = Find(tolerance)))
                {
                    bool on = Off(one, p) <= tolerance && Off(other, p) <= tolerance;

                    if (on && (Inside(one, p, tolerance) || Inside(other, p, tolerance)))
                    {
                        return true;
                    }
                }

                return false;
            }

            private static bool Inside(PatternCurve edge, GeoPoint2 p, double tolerance) =>
                p.DistanceTo(edge.Start) > tolerance && p.DistanceTo(edge.End) > tolerance;

            // How far a point stands from a straight edge.
            private static double Off(PatternCurve edge, GeoPoint2 p)
            {
                double dx = edge.End.X - edge.Start.X;
                double dy = edge.End.Y - edge.Start.Y;
                double t = ((p.X - edge.Start.X) * dx + (p.Y - edge.Start.Y) * dy) / (dx * dx + dy * dy);
                t = Math.Max(0.0, Math.Min(1.0, t));
                return p.DistanceTo(new GeoPoint2(edge.Start.X + t * dx, edge.Start.Y + t * dy));
            }

            private List<(PatternCurve, PatternCurve)> Find(double tolerance)
            {
                var found = new List<(PatternCurve, PatternCurve)>();

                foreach (List<PatternCurve> loop in _loops)
                {
                    List<PatternCurve> edges = loop.FindAll(c =>
                        !c.IsConic && !c.IsSpline && c.Start.DistanceTo(c.End) > tolerance
                    );

                    // Swept along the axis the edges overlap less on.
                    bool alongY = Overlapping(edges, true, tolerance) < Overlapping(edges, false, tolerance);
                    edges.Sort((a, b) => Least(a, alongY).CompareTo(Least(b, alongY)));

                    for (int i = 0; i < edges.Count; i++)
                    {
                        double end = Most(edges[i], alongY) + tolerance;

                        for (int j = i + 1; j < edges.Count && Least(edges[j], alongY) <= end; j++)
                        {
                            if (OnOneAnother(edges[i], edges[j], tolerance))
                            {
                                found.Add((edges[i], edges[j]));
                            }
                        }
                    }
                }

                return found;
            }

            private static double Least(PatternCurve c, bool y) =>
                y ? Math.Min(c.Start.Y, c.End.Y) : Math.Min(c.Start.X, c.End.X);

            private static double Most(PatternCurve c, bool y) =>
                y ? Math.Max(c.Start.Y, c.End.Y) : Math.Max(c.Start.X, c.End.X);

            // How many pairs of edges a sweep along an axis would compare.
            private static long Overlapping(List<PatternCurve> edges, bool y, double tolerance)
            {
                var starts = new double[edges.Count];

                for (int i = 0; i < edges.Count; i++)
                {
                    starts[i] = Least(edges[i], y);
                }

                Array.Sort(starts);
                long pairs = 0;

                foreach (PatternCurve edge in edges)
                {
                    int after = Array.BinarySearch(starts, Most(edge, y) + tolerance);
                    after = after < 0 ? ~after : after + 1;
                    pairs += Math.Max(0, after - Array.BinarySearch(starts, Least(edge, y)) - 1);
                }

                return pairs;
            }

            // Whether the shorter of two edges lies along the longer, and they share more than a point.
            private static bool OnOneAnother(PatternCurve a, PatternCurve b, double tolerance)
            {
                if (b.Start.DistanceTo(b.End) > a.Start.DistanceTo(a.End))
                {
                    (a, b) = (b, a);
                }

                double length = a.Start.DistanceTo(a.End);
                double dx = (a.End.X - a.Start.X) / length;
                double dy = (a.End.Y - a.Start.Y) / length;

                double Ahead(GeoPoint2 p) => (p.X - a.Start.X) * dx + (p.Y - a.Start.Y) * dy;

                double Aside(GeoPoint2 p) => Math.Abs((p.Y - a.Start.Y) * dx - (p.X - a.Start.X) * dy);

                if (Aside(b.Start) > tolerance || Aside(b.End) > tolerance)
                {
                    return false;
                }

                double from = Math.Min(Ahead(b.Start), Ahead(b.End));
                double to = Math.Max(Ahead(b.Start), Ahead(b.End));
                return Math.Min(to, length) - Math.Max(from, 0.0) > tolerance;
            }
        }

        /// <summary>
        /// The lines of one pattern line cut by the loops: the stretches of each that lie inside them, by the index of the line
        /// from the base point, and the dashes laid along them from the line's own base point.
        /// </summary>
        private sealed class Stretches
        {
            // 2^52: past it a whole number of lines or of lengths of the pattern and the next are no longer two numbers apart.
            private const double Farthest = 4503599627370496.0;

            // The most crossings of the lines with the loops worked out, half a gigabyte of them.
            private const double MostCrossings = 32000000.0;

            // A crossing is kept under its line and, in the low bits, its loop; loops past the last of them count as one.
            private const int LoopBits = 10;
            private const long LoopsApart = 1L << LoopBits;

            // How near an end of an edge lies to a pattern line that goes through it, and two ends to one another: AutoCAD 2021
            // took them as one 1E-7 apart and as two 1E-6 apart.
            private const double Met = 5E-7;

            // How near a straight edge lies to a pattern line that runs along it, both ends of it: AutoCAD 2021 drew nothing along
            // the top of a hole 9.9E-7 off its line, and the whole line 1.01E-6 off it.
            private const double EdgeOnLine = 1E-6;

            private readonly double _dx;
            private readonly double _dy;
            private readonly double _bx;
            private readonly double _by;
            private readonly double _ox;
            private readonly double _oy;
            private readonly double _apart;
            private readonly double[] _dashes;
            private readonly double _length;
            private readonly List<long> _lines = new List<long>();
            private readonly List<double> _from = new List<double>();
            private readonly List<double> _to = new List<double>();
            private long _parts;

            /// <summary>A pattern line as the HATCH holds it: its angle in degrees, its base point, its offset and its dashes.</summary>
            internal Stretches(double[] definition)
            {
                double angle = definition[0] * (Math.PI / 180.0);
                _dx = Math.Cos(angle);
                _dy = Math.Sin(angle);
                _bx = definition[1];
                _by = definition[2];
                _ox = definition[3];
                _oy = definition[4];
                _apart = _dx * _oy - _dy * _ox;
                _dashes = new double[definition.Length - 5];
                Array.Copy(definition, 5, _dashes, 0, _dashes.Length);

                foreach (double dash in _dashes)
                {
                    _length += Math.Abs(dash);
                }
            }

            /// <summary>
            /// Cuts the lines by the loops: each piece of a curve crosses the lines whose index lies in [the least of the indices at
            /// its two ends, the greatest), whichever way it runs, so that a line through the point two pieces share crosses one of
            /// them; the crossings of each line, by their distance along it from its base point, paired off from the first, two
            /// that meet (<see cref="Meet"/>) joined within one loop, not from one loop into another nor across a slit; the parts of each stretch
            /// counted, one that gives none not kept. Where a loop is flagged not closed or is loose
            /// and a line has an odd count of crossings, the middle one is left out, as AutoCAD 2021 draws it, and a line through the
            /// end of an edge crosses it as <see cref="CrossLoose"/> says: across all the loops where one is flagged, within
            /// each loop where one is loose alone, so that two squares side by side stay two.
            /// </summary>
            /// <exception cref="InvalidOperationException">Thrown, before they are worked out, when the crossings would be more than
            /// 32 000 000, which holds them to half a gigabyte, or a line's index is past 2^52, where the next index is no other
            /// number; or when the parts counted pass the bound given.</exception>
            internal void Cut(List<List<PatternCurve>> loops, bool open, bool loose, Slits slits, long most)
            {
                // Lines on one another, a pattern line whose offset runs along it, are no lines apart: nothing to cut.
                if (!(Math.Abs(_apart) > 1E-12))
                {
                    return;
                }

                var pieces = new List<Piece>();
                var loopOf = new List<int>();
                double crossings = 0.0;
                double tolerance = Tolerance.Default.EqualPoint;

                // The straight edges that run along a line, by the line's index: nothing of the line is drawn along one.
                var edgesOn = new Dictionary<long, List<double[]>>();

                for (int l = 0; l < loops.Count; l++)
                {
                    foreach (PatternCurve curve in loops[l])
                    {
                        List<double> breaks = curve.Breaks(_dx, _dy);

                        for (int i = 0; i + 1 < breaks.Count; i++)
                        {
                            GeoPoint2 a = i == 0 ? curve.Start : curve.At(breaks[i]);
                            GeoPoint2 b = i + 2 == breaks.Count ? curve.End : curve.At(breaks[i + 1]);
                            var piece = new Piece(curve, breaks[i], breaks[i + 1], a, b, Index(a), Index(b));

                            if (!(Math.Abs(piece.Ua) <= Farthest) || !(Math.Abs(piece.Ub) <= Farthest))
                            {
                                throw new InvalidOperationException(
                                    "The loops of the HATCH lie more than 2^52 of its pattern's spacings from the pattern's base point, where one line cannot be told from the next."
                                );
                            }

                            crossings +=
                                Math.Ceiling(Math.Max(piece.Ua, piece.Ub)) - Math.Ceiling(Math.Min(piece.Ua, piece.Ub));
                            pieces.Add(piece);
                            loopOf.Add((int)Math.Min(l, LoopsApart - 1));
                            double k = Math.Round(piece.Ua);

                            if (
                                !curve.IsConic
                                && !curve.IsSpline
                                && Math.Abs(piece.Ua - k) * Math.Abs(_apart) <= EdgeOnLine
                                && Math.Abs(piece.Ub - k) * Math.Abs(_apart) <= EdgeOnLine
                            )
                            {
                                double sa = _dx * (a.X - (_bx + k * _ox)) + _dy * (a.Y - (_by + k * _oy));
                                double sb = _dx * (b.X - (_bx + k * _ox)) + _dy * (b.Y - (_by + k * _oy));

                                if (!edgesOn.TryGetValue((long)k, out List<double[]> edges))
                                {
                                    edges = new List<double[]>();
                                    edgesOn.Add((long)k, edges);
                                }

                                edges.Add(new[] { Math.Min(sa, sb), Math.Max(sa, sb) });
                            }
                        }
                    }
                }

                // A bound of memory, not of the parts: each crossing takes 16 bytes, so 32 000 000 of them half a gigabyte.
                if (crossings > MostCrossings)
                {
                    throw new InvalidOperationException(
                        "The pattern of the HATCH would cross its loops more than "
                            + MostCrossings.ToString("0", CultureInfo.InvariantCulture)
                            + " times, which the library does not hold in memory."
                    );
                }

                var found = new List<KeyValuePair<long, double>>((int)crossings);
                Dictionary<long, List<double[]>> lying = open ? CrossLoose(pieces, found) : null;

                // Each crossing is kept under its line's index and, in the bits below it, its loop: 0 for all of an open hatch.
                if (open)
                {
                    for (int i = 0; i < found.Count; i++)
                    {
                        found[i] = new KeyValuePair<long, double>(found[i].Key << LoopBits, found[i].Value);
                    }
                }

                // A loose loop with none flagged: each loop is crossed through the ends of its edges as a flagged one is, but
                // by itself. The pieces stand loop after loop.
                for (int first = 0, end = 0; loose && !open && first < pieces.Count; first = end)
                {
                    while (end < pieces.Count && loopOf[end] == loopOf[first])
                    {
                        end++;
                    }

                    var own = new List<KeyValuePair<long, double>>();

                    foreach (
                        KeyValuePair<long, List<double[]>> on in CrossLoose(pieces.GetRange(first, end - first), own)
                    )
                    {
                        if (!edgesOn.TryGetValue(on.Key, out List<double[]> edges))
                        {
                            edges = new List<double[]>();
                            edgesOn.Add(on.Key, edges);
                        }

                        edges.AddRange(on.Value);
                    }

                    foreach (KeyValuePair<long, double> one in own)
                    {
                        found.Add(
                            new KeyValuePair<long, double>((one.Key << LoopBits) | (long)loopOf[first], one.Value)
                        );
                    }
                }

                for (int at = 0; at < pieces.Count && !open && !loose; at++)
                {
                    Piece piece = pieces[at];
                    long end = (long)Math.Ceiling(Math.Max(piece.Ua, piece.Ub));

                    for (long k = (long)Math.Ceiling(Math.Min(piece.Ua, piece.Ub)); k < end; k++)
                    {
                        found.Add(
                            new KeyValuePair<long, double>(
                                (k << LoopBits) | (long)loopOf[at],
                                AlongLine(Crossing(piece, k), k)
                            )
                        );
                    }
                }

                found.Sort(
                    (p, q) =>
                        p.Key >> LoopBits != q.Key >> LoopBits ? p.Key.CompareTo(q.Key)
                        : p.Value != q.Value ? p.Value.CompareTo(q.Value)
                        : p.Key.CompareTo(q.Key)
                );

                foreach (List<double[]> edges in edgesOn.Values)
                {
                    Join(edges, open ? EdgeOnLine : Meet(edges[0][0]));
                }

                for (int i = 0; i < found.Count; )
                {
                    int j = i;
                    long line = found[i].Key >> LoopBits;
                    long ended = -1;

                    while (j < found.Count && found[j].Key >> LoopBits == line)
                    {
                        j++;
                    }

                    // From the first crossing in, the second out. Where loose loops leave an odd count, AutoCAD leaves out the
                    // middle crossing: of five, the third. An odd count with every loop closed leaves the last one alone.
                    int first = _from.Count;
                    int skipped = (open || loose) && (j - i) % 2 != 0 ? i + (j - i) / 2 : -1;

                    for (int c = i; c < j; c++)
                    {
                        if (c == skipped)
                        {
                            continue;
                        }

                        int next = c + 1 == skipped ? c + 2 : c + 1;

                        if (next >= j)
                        {
                            break;
                        }

                        int last = _to.Count - 1;

                        // Stretches that meet within one loop are one; where the line passes from one loop into another, at an
                        // edge or a point they share, AutoCAD 2021 draws two, and draws none of no length.
                        long entered = found[c].Key & (LoopsApart - 1);

                        if (
                            last >= first
                            && found[c].Value - _to[last] <= (open ? tolerance : Meet(found[c].Value))
                            && entered == ended
                            && (slits == null || !slits.Crossed(At(line, found[c].Value)))
                        )
                        {
                            _to[last] = found[next].Value;
                            ended = found[next].Key & (LoopsApart - 1);
                        }
                        else if (found[next].Value - found[c].Value > (open ? tolerance : Meet(found[c].Value)))
                        {
                            _lines.Add(line);
                            _from.Add(found[c].Value);
                            _to.Add(found[next].Value);
                            ended = found[next].Key & (LoopsApart - 1);
                        }

                        c = next;
                    }

                    if (lying != null && lying.TryGetValue(line, out List<double[]> taken))
                    {
                        TakeOut(taken, first, Met);
                    }

                    // The whole of an edge along the line: the top of a hole, which the crossings, counted from the bottom of
                    // an edge to short of its top, run over, and the slit of a loop that runs back on itself.
                    if (edgesOn.TryGetValue(line, out List<double[]> along))
                    {
                        TakeOut(along, first, open ? tolerance : Meet(along[0][0]));
                    }

                    // The parts of the line's stretches counted, a stretch that gives none, shorter than the gaps it falls in,
                    // not kept: those kept give a part at least, so that past the bound no more are kept.
                    int keep = first;

                    for (int t = first; t < _from.Count; t++)
                    {
                        long count = Count(_from[t], _to[t], most - _parts);

                        if (count > 0)
                        {
                            _lines[keep] = _lines[t];
                            _from[keep] = _from[t];
                            _to[keep] = _to[t];
                            keep++;
                            _parts += count;
                        }

                        if (_parts > most)
                        {
                            throw new InvalidOperationException(
                                "The pattern of the HATCH would give more than "
                                    + new DxfReadOptions().MaxPlacedEntities.ToString(CultureInfo.InvariantCulture)
                                    + " entities, the bound of DxfReadOptions.MaxPlacedEntities."
                            );
                        }
                    }

                    _lines.RemoveRange(keep, _lines.Count - keep);
                    _from.RemoveRange(keep, _from.Count - keep);
                    _to.RemoveRange(keep, _to.Count - keep);
                    i = j;
                }
            }

            // The point of the line of an index so far along it from its base point.
            private GeoPoint2 At(long k, double along) =>
                new GeoPoint2(_bx + k * _ox + _dx * along, _by + k * _oy + _dy * along);

            /// <summary>How far along the line of an index a point of it lies, from the line's base point.</summary>
            private double AlongLine(GeoPoint2 p, long k) =>
                _dx * (p.X - (_bx + k * _ox)) + _dy * (p.Y - (_by + k * _oy));

            /// <summary>
            /// Finds where the pattern lines cross the loops of a HATCH with a loop flagged not closed, as AutoCAD 2021 counts them,
            /// measured in its console. Through the end of one edge alone a line crosses once. Through a point where edges meet or
            /// cross it does not cross where all run off to one side of the line (the point of a V), and else crosses as often as
            /// edges run off to the side with the more, an edge it goes through the inside of running off to both. An edge that
            /// lies along a line is crossed at both its ends; the edges that meet it are counted together, not at all where they are
            /// all on one side.
            /// </summary>
            /// <returns>What of each line lies along an edge, by the line's index, in order, those that touch joined: no part of
            /// the pattern is drawn there.</returns>
            private Dictionary<long, List<double[]>> CrossLoose(
                List<Piece> pieces,
                List<KeyValuePair<long, double>> found
            )
            {
                var lying = new Dictionary<long, List<double[]>>();

                // The edges that leave a line at a point: to the side of the next line, 1, to the other, -1, or to both, 0.
                var ends = new List<(long Line, double At, int Side)>();

                foreach (Piece piece in pieces)
                {
                    double ka = Math.Round(piece.Ua);
                    double kb = Math.Round(piece.Ub);
                    bool onA = Math.Abs(piece.Ua - ka) * Math.Abs(_apart) <= Met;
                    bool onB = Math.Abs(piece.Ub - kb) * Math.Abs(_apart) <= Met;

                    if (onA && onB && ka == kb)
                    {
                        double from = AlongLine(piece.A, (long)ka);
                        double to = AlongLine(piece.B, (long)ka);

                        if (!piece.Curve.IsConic && !piece.Curve.IsSpline && Math.Abs(to - from) > Met)
                        {
                            if (!lying.TryGetValue((long)ka, out List<double[]> edges))
                            {
                                edges = new List<double[]>();
                                lying.Add((long)ka, edges);
                            }

                            edges.Add(new[] { Math.Min(from, to), Math.Max(from, to) });
                            found.Add(new KeyValuePair<long, double>((long)ka, from));
                            found.Add(new KeyValuePair<long, double>((long)ka, to));
                        }

                        continue;
                    }

                    long last = (long)Math.Floor(Math.Max(piece.Ua, piece.Ub));

                    for (long k = (long)Math.Ceiling(Math.Min(piece.Ua, piece.Ub)); k <= last; k++)
                    {
                        if (!(onA && k == ka) && !(onB && k == kb))
                        {
                            ends.Add((k, AlongLine(Crossing(piece, k), k), 0));
                        }
                    }

                    // Where a conic only touches a line, turning back from it, its two pieces are no edges leaving the point:
                    // AutoCAD 2021 counts what else meets there alone, the side a circle rests on once.
                    if (onA && !piece.Curve.Touches(piece.Ta, _dx, _dy))
                    {
                        ends.Add(((long)ka, AlongLine(piece.A, (long)ka), piece.Ub > piece.Ua ? 1 : -1));
                    }

                    if (onB && !piece.Curve.Touches(piece.Tb, _dx, _dy))
                    {
                        ends.Add(((long)kb, AlongLine(piece.B, (long)kb), piece.Ua > piece.Ub ? 1 : -1));
                    }
                }

                foreach (List<double[]> edges in lying.Values)
                {
                    Join(edges, Met);
                }

                ends.Sort();
                int reached = 0;

                for (int i = 0; i < ends.Count; )
                {
                    (long line, double at, _) = ends[i];
                    double[] edge = null;

                    // The edges along a line are in order as its ends are: those behind an end are behind the next.
                    if (lying.TryGetValue(line, out List<double[]> edges))
                    {
                        reached = i > 0 && ends[i - 1].Line == line ? reached : 0;

                        while (reached < edges.Count && edges[reached][1] + Met < at)
                        {
                            reached++;
                        }

                        edge = reached < edges.Count && edges[reached][0] - Met <= at ? edges[reached] : null;
                    }

                    double reach = (edge == null ? at : edge[1]) + Met;
                    int up = 0;
                    int down = 0;

                    for (; i < ends.Count && ends[i].Line == line && ends[i].At <= reach; i++)
                    {
                        up += ends[i].Side >= 0 ? 1 : 0;
                        down += ends[i].Side <= 0 ? 1 : 0;
                    }

                    int times =
                        up > 0 && down > 0 ? Math.Max(up, down)
                        : edge == null && up + down == 1 ? 1
                        : 0;

                    for (int n = 0; n < times; n++)
                    {
                        found.Add(new KeyValuePair<long, double>(line, at));
                    }
                }

                return lying;
            }

            /// <summary>
            /// How near two places along a line are met, on a HATCH with every loop closed: 1E-10, or the last digit of a
            /// number so far along. AutoCAD 2021 drew the line across a gap of 3E-10 between two holes, and of 3E-8 at 1E8.
            /// </summary>
            private static double Meet(double at) => Math.Max(1E-10, Math.Abs(at) * 2E-16);

            /// <summary>The edges along one line in order, those within a gap of one another joined.</summary>
            private static void Join(List<double[]> edges, double gap)
            {
                edges.Sort((p, q) => p[0] != q[0] ? p[0].CompareTo(q[0]) : p[1].CompareTo(q[1]));
                int kept = 0;

                for (int e = 1; e < edges.Count; e++)
                {
                    if (edges[e][0] - edges[kept][1] <= gap)
                    {
                        edges[kept][1] = Math.Max(edges[kept][1], edges[e][1]);
                    }
                    else
                    {
                        edges[++kept] = edges[e];
                    }
                }

                edges.RemoveRange(kept + 1, edges.Count - kept - 1);
            }

            /// <summary>
            /// Takes what lies along an edge out of the stretches from an index on, those of one line; what is left of a
            /// stretch no longer than <paramref name="least"/> goes with it.
            /// </summary>
            private void TakeOut(List<double[]> taken, int first, double least)
            {
                long line = _lines.Count > first ? _lines[first] : 0;
                var left = new List<double[]>();
                int next = 0;

                for (int s = first; s < _from.Count; s++)
                {
                    double from = _from[s];

                    while (next < taken.Count && taken[next][1] <= from)
                    {
                        next++;
                    }

                    for (int e = next; e < taken.Count && taken[e][0] < _to[s]; e++)
                    {
                        left.Add(new[] { from, taken[e][0] });
                        from = taken[e][1];
                    }

                    left.Add(new[] { from, _to[s] });
                }

                _lines.RemoveRange(first, _lines.Count - first);
                _from.RemoveRange(first, _from.Count - first);
                _to.RemoveRange(first, _to.Count - first);

                foreach (double[] part in left)
                {
                    if (part[1] - part[0] > least)
                    {
                        _lines.Add(line);
                        _from.Add(part[0]);
                        _to.Add(part[1]);
                    }
                }
            }

            /// <summary>Gives back the room the lists of the stretches grew past their count, for one kept.</summary>
            internal void Trim()
            {
                _lines.TrimExcess();
                _from.TrimExcess();
                _to.TrimExcess();
            }

            /// <summary>
            /// Lays the dashes, as <see cref="Lay"/> does, of the stretches whose two ends <paramref name="near"/> takes. A
            /// dash lies between the ends of its stretch, in each coordinate, to the bit.
            /// </summary>
            internal void LayNear(Func<GeoPoint2, GeoPoint2, bool> near, Action<GeoPoint2, GeoPoint2> part)
            {
                for (int s = 0; s < _from.Count; s++)
                {
                    long k = _lines[s];
                    double ox = _bx + k * _ox;
                    double oy = _by + k * _oy;
                    var a = new GeoPoint2(ox + _dx * _from[s], oy + _dy * _from[s]);
                    var b = new GeoPoint2(ox + _dx * _to[s], oy + _dy * _to[s]);

                    if (near(a, b))
                    {
                        LayStretch(s, part);
                    }
                }
            }

            /// <summary>How many parts the stretches kept give, as <see cref="Lay"/> lays them.</summary>
            internal long Dashes() => _parts;

            /// <summary>
            /// How many parts a stretch gives, as <see cref="Lay"/> lays them: one for a line with no dashes, else each dash and
            /// dot laid along it; counted no further than past a bound.
            /// </summary>
            /// <exception cref="InvalidOperationException">Thrown when the stretch reaches past 2^52 lengths of the pattern from the
            /// line's base point, where one length cannot be told from the next.</exception>
            private long Count(double from, double to, long most)
            {
                if (!(_length > 1E-12))
                {
                    return 1;
                }

                // A whole length of the pattern inside a stretch gives each dash and each dot of it.
                long whole = 0;

                foreach (double dash in _dashes)
                {
                    whole += dash >= 0.0 ? 1 : 0;
                }

                double first = Periods(from, to, out double last);
                long count = Period(first, from, to, null);

                if (last > first)
                {
                    count += Period(last, from, to, null);
                    double between = (last - first - 1.0) * whole;
                    count += between > most ? most + 1L : (long)between;
                }

                return count;
            }

            /// <summary>
            /// Lays the dashes along each stretch in its order, each from its start to its end in the plane of the HATCH; a dot from
            /// a point to itself. <paramref name="reversed"/> lays those of each line of the pattern from the last to the first, as
            /// AutoCAD 2021 writes them as R12, the lines themselves still from the least index.
            /// </summary>
            internal void Lay(Action<GeoPoint2, GeoPoint2> part, bool reversed = false)
            {
                if (!reversed)
                {
                    for (int s = 0; s < _from.Count; s++)
                    {
                        LayStretch(s, part, false);
                    }

                    return;
                }

                var line = new List<KeyValuePair<GeoPoint2, GeoPoint2>>();

                for (int s = 0; s < _from.Count; s++)
                {
                    if (s > 0 && _lines[s] != _lines[s - 1])
                    {
                        EmitBackwards(line, part);
                    }

                    LayStretch(s, (a, b) => line.Add(new KeyValuePair<GeoPoint2, GeoPoint2>(a, b)), true);
                }

                EmitBackwards(line, part);
            }

            private static void EmitBackwards(
                List<KeyValuePair<GeoPoint2, GeoPoint2>> line,
                Action<GeoPoint2, GeoPoint2> part
            )
            {
                for (int i = line.Count - 1; i >= 0; i--)
                {
                    part(line[i].Key, line[i].Value);
                }

                line.Clear();
            }

            private void LayStretch(int s, Action<GeoPoint2, GeoPoint2> part, bool r12 = false)
            {
                long k = _lines[s];
                double ox = _bx + k * _ox;
                double oy = _by + k * _oy;
                double from = _from[s];
                double to = _to[s];

                GeoPoint2 Along(double t) => new GeoPoint2(ox + _dx * t, oy + _dy * t);

                if (!(_length > 1E-12))
                {
                    part(Along(from), Along(to));
                    return;
                }

                long first = (long)Periods(from, to, out double end);
                Action<double, double> along = (a, b) => part(Along(a), Along(b));

                for (long m = first; m <= (long)end; m++)
                {
                    Period(m, from, to, along, r12);
                }
            }

            /// <summary>The first and the last length of the pattern a stretch reaches, by their number from the line's base point.</summary>
            /// <exception cref="InvalidOperationException">Thrown when either is past 2^52.</exception>
            private double Periods(double from, double to, out double last)
            {
                double first = Math.Floor(from / _length);
                last = Math.Floor(to / _length);

                if (!(Math.Abs(first) <= Farthest) || !(Math.Abs(last) <= Farthest))
                {
                    throw new InvalidOperationException(
                        "A line of the HATCH's pattern runs more than 2^52 lengths of its dashes from its base point, where one length cannot be told from the next."
                    );
                }

                return first;
            }

            /// <summary>The dashes and dots of one length of the pattern, the m-th from the line's base point, within a stretch: how many, each given where asked from its start to its end along the line.</summary>
            private long Period(double m, double from, double to, Action<double, double> part, bool r12 = false)
            {
                long count = 0;
                double at = m * _length;

                foreach (double dash in _dashes)
                {
                    if (dash > 0.0)
                    {
                        double a = Math.Max(at, from);
                        double b = Math.Min(at + dash, to);

                        if (b > a)
                        {
                            count++;
                            part?.Invoke(a, b);
                        }
                    }
                    else if (dash == 0.0 && at >= from && (r12 ? at < to - Same(to) : at <= to))
                    {
                        count++;
                        part?.Invoke(at, at);
                    }

                    at += Math.Abs(dash);
                }

                return count;
            }

            /// <summary>How near two places along a line are the same one.</summary>
            private static double Same(double at) => 1E-9 * Math.Max(1.0, Math.Abs(at));

            /// <summary>The index of the line through a point, from the base point by the offset: a whole number on a line.</summary>
            private double Index(GeoPoint2 p) => (_dx * (p.Y - _by) - _dy * (p.X - _bx)) / _apart;

            /// <summary>Where a piece crosses the line of an index: along a line in proportion, along a curve by halving its parameters.</summary>
            private GeoPoint2 Crossing(Piece piece, double k)
            {
                if (piece.Ua == k)
                {
                    return piece.A;
                }

                if (piece.Ub == k)
                {
                    return piece.B;
                }

                if (!piece.Curve.IsConic && !piece.Curve.IsSpline)
                {
                    double f = (k - piece.Ua) / (piece.Ub - piece.Ua);
                    return new GeoPoint2(
                        piece.A.X + (piece.B.X - piece.A.X) * f,
                        piece.A.Y + (piece.B.Y - piece.A.Y) * f
                    );
                }

                double lo = piece.Ta;
                double hi = piece.Tb;
                bool below = piece.Ua < k;

                for (int i = 0; i < 100; i++)
                {
                    double mid = 0.5 * (lo + hi);

                    if (mid == lo || mid == hi)
                    {
                        break;
                    }

                    if ((Index(piece.Curve.At(mid)) < k) == below)
                    {
                        lo = mid;
                    }
                    else
                    {
                        hi = mid;
                    }
                }

                return piece.Curve.At(0.5 * (lo + hi));
            }

            /// <summary>A piece of a curve that runs one way across the lines: its parameters, its ends and the indices of the lines through them.</summary>
            private sealed class Piece
            {
                internal Piece(PatternCurve curve, double ta, double tb, GeoPoint2 a, GeoPoint2 b, double ua, double ub)
                {
                    Curve = curve;
                    Ta = ta;
                    Tb = tb;
                    A = a;
                    B = b;
                    Ua = ua;
                    Ub = ub;
                }

                internal PatternCurve Curve { get; }

                internal double Ta { get; }

                internal double Tb { get; }

                internal GeoPoint2 A { get; }

                internal GeoPoint2 B { get; }

                internal double Ua { get; }

                internal double Ub { get; }
            }
        }
    }
}
