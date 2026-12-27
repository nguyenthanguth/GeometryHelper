using System;
using System.Collections.Generic;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>A use of an edge by a loop.</summary>
    internal readonly struct AcisCoedge
    {
        internal AcisCoedge(AcisFrameEdge edge, bool reversed)
        {
            Edge = edge;
            Reversed = reversed;
        }

        internal AcisFrameEdge Edge { get; }

        /// <summary>Whether the loop runs against the edge.</summary>
        internal bool Reversed { get; }
    }

    /// <summary>An edge of a body, kept once however many faces use it.</summary>
    internal sealed class AcisFrameEdge
    {
        /// <summary>The curve, run as the edge runs; null for an edge of no curve (a vertex alone) and for one not read.</summary>
        internal AcisPiece Piece { get; set; }

        /// <summary>The place of the edge's record in the data.</summary>
        internal int Record { get; set; }
    }

    /// <summary>A face of a body: its surface and its loops.</summary>
    internal sealed class AcisFrameFace
    {
        /// <summary>The surface; null where the data gives none the reader knows.</summary>
        internal AcisSurface Surface { get; set; }

        internal bool Reversed { get; set; }

        internal List<List<AcisCoedge>> Loops { get; } = new List<List<AcisCoedge>>();
    }

    /// <summary>
    /// The faces and edges of ACIS data, in the body's own coordinates, with the transformation the body places them by; and
    /// what of it was not read, by the name of its record.
    /// </summary>
    internal sealed class AcisFrame
    {
        internal List<AcisFrameFace> Faces { get; } = new List<AcisFrameFace>();

        /// <summary>The edges in the order the faces first use them.</summary>
        internal List<AcisFrameEdge> Edges { get; } = new List<AcisFrameEdge>();

        /// <summary>The body's transformation; null for the identity.</summary>
        internal GeoTransform3 Transform { get; set; }

        // What the data of one body may ask for, as a reference costs a few bytes and names a spline of any size: the control
        // points of its splines, those looked through for where an edge ends, and the steps its loops are walked by.
        private const int MostPoints = 5000000;
        private const int MostSearched = 1000000;
        private const int MostSteps = 3000000;

        private int _points;
        private int _searched;
        private int _steps;

        /// <summary>Counts the control points of a spline read.</summary>
        /// <exception cref="FormatException">Thrown when the body has more than any real one.</exception>
        internal void Read(long points) => Spend(ref _points, points, MostPoints);

        /// <summary>Counts the control points of a spline looked through for a point on it.</summary>
        /// <exception cref="FormatException">Thrown when the body asks for more than any real one.</exception>
        internal void Search(long points) => Spend(ref _searched, points, MostSearched);

        /// <summary>Counts the steps the loops of a face are walked by.</summary>
        /// <exception cref="FormatException">Thrown when the body has more than any real one.</exception>
        internal void Walk(long steps) => Spend(ref _steps, steps, MostSteps);

        private static void Spend(ref int spent, long more, int most)
        {
            if (spent + more > most)
            {
                // Nothing more is read once it is, not even to find out how much it is.
                spent = most;
                throw new FormatException("The data names more than a body is read for.");
            }

            spent += (int)more;
        }

        internal SortedDictionary<string, int> Skipped { get; } =
            new SortedDictionary<string, int>(StringComparer.Ordinal);

        internal void Skip(string kind)
        {
            Skipped.TryGetValue(kind, out int count);
            Skipped[kind] = count + 1;
        }
    }

    /// <content>
    /// The faces and edges of a body of any surfaces, read as far as they can be: what is not read is counted by name.
    /// </content>
    internal static partial class AcisReader
    {
        // The most records, knots and control points a body is read for; past them the data is taken as broken.
        private const int MaxDegree = 25;
        private const int MaxControlPoints = 100000;

        /// <summary>The faces and edges of the body in SAT text; null where the data holds no body or is not read.</summary>
        internal static AcisFrame FrameFromSat(IReadOnlyList<string> lines)
        {
            try
            {
                List<Record> records = SatRecords(lines);
                return records == null ? null : Frame(records);
            }
            catch (Exception e) when (IsBroken(e))
            {
                return null;
            }
        }

        /// <summary>The faces and edges of the body in SAB bytes, as <see cref="FrameFromSat"/> gives them.</summary>
        internal static AcisFrame FrameFromSab(byte[] sab)
        {
            try
            {
                return Frame(SabRecords(sab, true, true));
            }
            catch (Exception e) when (IsBroken(e))
            {
                return null;
            }
        }

        internal static bool IsBroken(Exception e) =>
            e is FormatException
            || e is ArgumentException
            || e is IndexOutOfRangeException
            || e is NotSupportedException
            || e is InvalidOperationException
            || e is OverflowException;

        // The subtypes of the data in the order they open, which a { ref n } names.
        private static List<KeyValuePair<Record, int>> Subtypes(List<Record> records)
        {
            var subtypes = new List<KeyValuePair<Record, int>>();

            foreach (Record record in records)
            {
                for (int i = 0; i < record.Tokens.Count; i++)
                {
                    if (IsWord(record.Tokens, i, "{") && !IsWord(record.Tokens, i + 1, "ref"))
                    {
                        subtypes.Add(new KeyValuePair<Record, int>(record, i));
                    }
                }
            }

            return subtypes;
        }

        private static bool IsWord(List<Token> tokens, int index, string word) =>
            index >= 0 && index < tokens.Count && tokens[index].Kind == 's' && tokens[index].Text == word;

        // The subtype that opens at or after a token of a record, a reference followed: its tokens and where it opens.
        private static bool Subtype(
            Record record,
            int from,
            List<KeyValuePair<Record, int>> subtypes,
            out List<Token> tokens,
            out int open
        )
        {
            tokens = record.Tokens;

            for (open = from; open < tokens.Count && !IsWord(tokens, open, "{"); open++) { }

            if (!IsWord(tokens, open + 1, "ref"))
            {
                return open < tokens.Count;
            }

            int index = (int)Number(tokens, open + 2);

            if (index < 0 || index >= subtypes.Count)
            {
                return false;
            }

            tokens = subtypes[index].Key.Tokens;
            open = subtypes[index].Value;
            return true;
        }

        // The first or the last nubs or nurbs block that stands in the subtype itself, not in one inside it; -1 where none does.
        private static int Block(List<Token> tokens, int open, bool last)
        {
            int depth = 0;
            int found = -1;

            for (int i = open; i < tokens.Count; i++)
            {
                if (IsWord(tokens, i, "{"))
                {
                    depth++;
                }
                else if (IsWord(tokens, i, "}"))
                {
                    if (--depth == 0)
                    {
                        break;
                    }
                }
                else if (depth == 1 && (IsWord(tokens, i, "nubs") || IsWord(tokens, i, "nurbs")))
                {
                    found = i;

                    if (!last)
                    {
                        break;
                    }
                }
            }

            return found;
        }

        private static double Number(List<Token> tokens, int index)
        {
            if (index >= tokens.Count || tokens[index].Kind != 'd' || !Guard.IsFinite(tokens[index].Number))
            {
                throw new FormatException("A number is missing.");
            }

            return tokens[index].Number;
        }

        private static int Count(List<Token> tokens, int index, int most)
        {
            double value = Number(tokens, index);

            if (!(value >= 1.0) || value > most || value != Math.Floor(value))
            {
                throw new FormatException("A count of a spline out of range.");
            }

            return (int)value;
        }

        // The knots of a direction, each with how often it stands; ACIS gives the two ends once less than they stand.
        private static List<double> Knots(List<Token> tokens, ref int at, int count, int degree)
        {
            var knots = new List<double>();

            for (int i = 0; i < count; i++)
            {
                double knot = Number(tokens, at++);
                int times = Count(tokens, at++, degree + 1);

                if (i == 0 || i == count - 1)
                {
                    times++;
                }

                for (int k = 0; k < times && k <= degree; k++)
                {
                    knots.Add(knot);
                }

                if (knots.Count > MaxControlPoints)
                {
                    throw new FormatException("A spline of too many knots.");
                }
            }

            return knots;
        }

        private static List<double[]> Controls(List<Token> tokens, ref int at, int count, bool rational)
        {
            var pw = new List<double[]>(count);

            for (int i = 0; i < count; i++)
            {
                double x = Number(tokens, at++);
                double y = Number(tokens, at++);
                double z = Number(tokens, at++);
                double w = rational ? Number(tokens, at++) : 1.0;

                if (!(w > 0.0))
                {
                    throw new FormatException("A weight of a spline is not positive.");
                }

                pw.Add(new[] { x * w, y * w, z * w, w });
            }

            return pw;
        }

        // nubs degree closure knots (knot times)* points
        private static AcisSpline SplineCurve(List<Token> tokens, int at)
        {
            bool rational = IsWord(tokens, at, "nurbs");
            int degree = Count(tokens, at + 1, MaxDegree);
            int count = Count(tokens, at + 3, MaxControlPoints);
            at += 4;
            List<double> knots = Knots(tokens, ref at, count, degree);
            int points = knots.Count - degree - 1;

            if (points <= degree || points > MaxControlPoints)
            {
                return null;
            }

            return AcisSpline.FromHomogeneous(degree, knots, Controls(tokens, ref at, points, rational), rational);
        }

        // version (from R2010), the range of the angle, the center at nought, the two radii at right angles, the rise of a turn,
        // the taper, the axis. ACIS gives a helix by its numbers alone: a spline of the third degree through its points and tangents
        // each 5 degrees, off by less than 2E-7 of its radius.
        private static AcisSpline Helix(List<Token> tokens, int at)
        {
            if (at < tokens.Count && tokens[at].Kind == 'd' && tokens[at].Number > 1.0)
            {
                at++;
            }

            var n = new double[13];
            double from = Number(tokens, at + 1);
            double to = Number(tokens, at + 3);

            for (int i = 0; i < 13; i++)
            {
                n[i] = Number(tokens, at + 4 + i);
            }

            double spans = Math.Ceiling((to - from) / (Math.PI / 36.0));

            // A helix that narrows is left out with the curves not read.
            if (!(spans >= 1.0) || spans * 3.0 > MaxControlPoints || n[12] != 0.0)
            {
                return null;
            }

            var center = new AcisVec(n[0], n[1], n[2]);
            var x = new AcisVec(n[3], n[4], n[5]);
            var y = new AcisVec(n[6], n[7], n[8]);
            AcisVec rise = new AcisVec(n[9], n[10], n[11]) * (0.5 / Math.PI);
            double step = (to - from) / spans;
            var knots = new List<double> { from, from, from, from };
            var points = new List<GeoPoint3>();

            void Put(AcisVec p) => points.Add(new GeoPoint3(p.X, p.Y, p.Z));

            for (int i = 0; i <= (int)spans; i++)
            {
                double t = i < (int)spans ? from + i * step : to;
                AcisVec point = center + x * Math.Cos(t) + y * Math.Sin(t) + rise * t;
                AcisVec arm = (y * Math.Cos(t) - x * Math.Sin(t) + rise) * (step / 3.0);

                if (i > 0)
                {
                    Put(point - arm);
                    knots.AddRange(new[] { t, t, t });
                }

                Put(point);

                if (i < (int)spans)
                {
                    Put(point + arm);
                }
            }

            knots.Add(to);
            return new AcisSpline(3, knots, points, null);
        }

        // nubs degreeU degreeV [rational direction] closureU closureV singularU singularV knotsU knotsV ... points
        private static AcisSplineSurface SplineSurface(List<Token> tokens, int at)
        {
            bool rational = IsWord(tokens, at, "nurbs");
            int pu = Count(tokens, at + 1, MaxDegree);
            int pv = Count(tokens, at + 2, MaxDegree);
            at += rational ? 8 : 7;
            int cu = Count(tokens, at++, MaxControlPoints);
            int cv = Count(tokens, at++, MaxControlPoints);
            List<double> u = Knots(tokens, ref at, cu, pu);
            List<double> v = Knots(tokens, ref at, cv, pv);
            long nu = u.Count - pu - 1;
            long nv = v.Count - pv - 1;

            if (nu <= pu || nv <= pv || nu * nv > MaxControlPoints)
            {
                return null;
            }

            return new AcisSplineSurface(pu, pv, u, v, Controls(tokens, ref at, (int)(nu * nv), rational), rational);
        }

        // A curve swept along a straight line with no approximation of the surface written: the sumsur of ACIS 4.00 (R2000),
        // the curve, the straight line and a point, and the cyl_spl_sur of a later version turned from it, the curve, the
        // direction and a point; then the bounds along the curve and along the line. The surface is that of the curve's
        // control points and the same moved along the direction.
        private static AcisSplineSurface Swept(List<Token> tokens, int open, List<KeyValuePair<Record, int>> subtypes)
        {
            bool sum = IsWord(tokens, open + 1, "sumsur");

            if (!sum && !IsWord(tokens, open + 1, "cyl_spl_sur"))
            {
                return null;
            }

            int at = open + 2;

            for (; at < tokens.Count && !IsWord(tokens, at, "intcurve"); at++) { }

            bool reversed = at + 1 < tokens.Count && tokens[at + 1].Kind == 'b' && tokens[at + 1].Number != 0.0;

            for (; at < tokens.Count && !IsWord(tokens, at, "{"); at++) { }

            List<Token> curveTokens = tokens;
            int curveOpen = at;

            if (IsWord(tokens, at + 1, "ref"))
            {
                int index = (int)Number(tokens, at + 2);

                if (index < 0 || index >= subtypes.Count)
                {
                    return null;
                }

                curveTokens = subtypes[index].Key.Tokens;
                curveOpen = subtypes[index].Value;
            }

            int block = Block(curveTokens, curveOpen, false);
            AcisSpline curve = block < 0 ? null : SplineCurve(curveTokens, block);

            if (curve == null)
            {
                return null;
            }

            // Past the curve's subtype, its bounds and then the line or the direction.
            for (int depth = 0; at < tokens.Count; at++)
            {
                depth +=
                    IsWord(tokens, at, "{") ? 1
                    : IsWord(tokens, at, "}") ? -1
                    : 0;

                if (depth == 0)
                {
                    at++;
                    break;
                }
            }

            bool Bound(out double value)
            {
                bool set = at < tokens.Count && tokens[at].Kind == 'b' && tokens[at].Number != 0.0;
                at++;
                value = set ? Number(tokens, at++) : 0.0;
                return set;
            }

            AcisVec Triple()
            {
                var v = new AcisVec(Number(tokens, at), Number(tokens, at + 1), Number(tokens, at + 2));
                at += 3;
                return v;
            }

            Bound(out _);
            Bound(out _);
            AcisVec along;
            var shift = new AcisVec(0.0, 0.0, 0.0);

            if (sum)
            {
                if (!IsWord(tokens, at++, "straight"))
                {
                    return null;
                }

                AcisVec from = Triple();
                along = Triple();
                Bound(out _);
                Bound(out _);
                shift = from - Triple();
            }
            else
            {
                along = Triple();
                Triple();
                at++;
            }

            if (!Bound(out _) | !Bound(out _) | !Bound(out double low) | !Bound(out double high) || !(high > low))
            {
                return null;
            }

            int n = curve.Points.Count;
            var u = new List<double>(curve.Knots);
            var controls = new List<double[]>(2 * n);

            if (reversed)
            {
                u.Reverse();

                for (int i = 0; i < u.Count; i++)
                {
                    u[i] = -u[i];
                }
            }

            foreach (double height in new[] { low, high })
            {
                for (int i = 0; i < n; i++)
                {
                    int k = reversed ? n - 1 - i : i;
                    var point = new AcisVec(curve.Points[k].X, curve.Points[k].Y, curve.Points[k].Z);
                    AcisVec moved = point + shift + along * height;
                    double weight = curve.Weights == null ? 1.0 : curve.Weights[k];
                    controls.Add(new[] { moved.X * weight, moved.Y * weight, moved.Z * weight, weight });
                }
            }

            return new AcisSplineSurface(
                curve.Degree,
                1,
                u,
                new List<double> { low, low, high, high },
                controls,
                curve.Weights != null
            );
        }

        private static AcisSurface Surface(
            Record surface,
            int o,
            List<KeyValuePair<Record, int>> subtypes,
            AcisFrame frame
        )
        {
            List<Token> t = surface.Tokens;
            AcisVec Triple(int at) => new AcisVec(Number(t, at), Number(t, at + 1), Number(t, at + 2));
            bool Set(int at) => at < t.Count && t[at].Kind == 'b' && t[at].Number != 0.0;

            switch (surface.Name)
            {
                case "plane-surface":
                {
                    AcisVec normal = Triple(o + 3);
                    AcisVec x = Triple(o + 6);
                    return normal.Length > 0.0 && x.Length > 0.0 ? new AcisPlaneSurface(Triple(o), normal, x) : null;
                }
                case "cone-surface":
                {
                    AcisVec axis = Triple(o + 3);
                    AcisVec major = Triple(o + 6);
                    double ratio = Number(t, o + 9);

                    // The two bounds of the base ellipse, each I or F and a value.
                    int at = o + 10;
                    at += Set(at) ? 2 : 1;
                    at += Set(at) ? 2 : 1;
                    double sine = Number(t, at);
                    double cosine = Number(t, at + 1);

                    if (!(axis.Length > 0.0) || !(major.Length > 0.0) || !(ratio > 0.0) || Math.Abs(cosine) < 1E-9)
                    {
                        return null;
                    }

                    return new AcisConeSurface(Triple(o), axis, major, ratio, sine, cosine)
                    {
                        // The word after the radius turns the surface's u round, not its normal.
                        Inward = cosine < 0.0,
                    };
                }
                case "sphere-surface":
                {
                    double radius = Number(t, o + 3);
                    AcisVec x = Triple(o + 4);
                    AcisVec pole = Triple(o + 7);

                    if (!(Math.Abs(radius) > 0.0) || !(x.Length > 0.0) || !(pole.Length > 0.0))
                    {
                        return null;
                    }

                    return new AcisSphereSurface(Triple(o), Math.Abs(radius), x, pole) { Inward = radius < 0.0 };
                }
                case "torus-surface":
                {
                    AcisVec axis = Triple(o + 3);
                    double major = Number(t, o + 6);
                    double minor = Number(t, o + 7);
                    AcisVec x = Triple(o + 8);

                    if (!(axis.Length > 0.0) || !(Math.Abs(minor) > 0.0) || !(x.Length > 0.0))
                    {
                        return null;
                    }

                    return new AcisTorusSurface(Triple(o), axis, major, Math.Abs(minor), x) { Inward = minor < 0.0 };
                }
                case "spline-surface":
                {
                    if (!Subtype(surface, o, subtypes, out List<Token> tokens, out int open))
                    {
                        return null;
                    }

                    // The surface's own block, or the approximation of the shape it is made by, is the last of the subtype.
                    frame.Read(1);
                    int block = Block(tokens, open, true);
                    AcisSplineSurface read = block < 0 ? Swept(tokens, open, subtypes) : SplineSurface(tokens, block);

                    if (read != null)
                    {
                        frame.Read(read.Count);
                        read.Inward = Set(o);
                        read.Revolved = IsWord(tokens, open + 1, "rot_spl_sur");
                    }

                    return read;
                }
                default:
                    return null;
            }
        }

        private static AcisFrame Frame(List<Record> records)
        {
            bool history = records.Count > 0 && records[0].Name == "asmheader";
            int o = Own(history);

            Record At(Token pointer) =>
                pointer.Kind == 'p' && pointer.Number >= 0 && pointer.Number < records.Count
                    ? records[(int)pointer.Number]
                    : null;
            Token Field(Record record, int index) =>
                index < record.Tokens.Count ? record.Tokens[index] : default(Token);

            Record body = records.Find(r => r.Name == "body");

            if (body == null)
            {
                return null;
            }

            var frame = new AcisFrame();
            List<KeyValuePair<Record, int>> subtypes = Subtypes(records);
            var surfaces = new Dictionary<Record, AcisSurface>();
            var edges = new Dictionary<Record, AcisFrameEdge>();
            var seen = new HashSet<Record>();

            for (Record lump = At(Field(body, o)); lump != null && seen.Add(lump); lump = At(Field(lump, o)))
            {
                for (
                    Record shell = At(Field(lump, o + 1));
                    shell != null && seen.Add(shell);
                    shell = At(Field(shell, o))
                )
                {
                    if (At(Field(shell, o + 3)) != null)
                    {
                        frame.Skip("wire");
                    }

                    for (
                        Record face = At(Field(shell, o + 2));
                        face != null && seen.Add(face);
                        face = At(Field(face, o))
                    )
                    {
                        var read = new AcisFrameFace { Reversed = Field(face, o + 5).Number != 0.0 };
                        Record surface = At(Field(face, o + 4));

                        if (surface != null && !surfaces.TryGetValue(surface, out AcisSurface known))
                        {
                            try
                            {
                                known = Surface(surface, o, subtypes, frame);
                            }
                            catch (Exception e) when (IsBroken(e))
                            {
                                known = null;
                            }

                            surfaces.Add(surface, known);
                        }

                        read.Surface = surface == null ? null : surfaces[surface];

                        if (read.Surface == null)
                        {
                            frame.Skip(surface?.Name ?? "face of no surface");
                        }

                        for (
                            Record loop = At(Field(face, o + 1));
                            loop != null && seen.Add(loop);
                            loop = At(Field(loop, o))
                        )
                        {
                            var coedges = new List<AcisCoedge>();
                            Record first = At(Field(loop, o + 1));

                            for (Record coedge = first; coedge != null && seen.Add(coedge); )
                            {
                                Record edge = At(Field(coedge, o + 3));

                                if (edge != null)
                                {
                                    if (!edges.TryGetValue(edge, out AcisFrameEdge kept))
                                    {
                                        kept = new AcisFrameEdge
                                        {
                                            Piece = EdgePiece(coedge, edge, o, history, subtypes, frame, At, Field),
                                            Record = (int)Field(coedge, o + 3).Number,
                                        };
                                        edges.Add(edge, kept);
                                        frame.Edges.Add(kept);
                                    }

                                    coedges.Add(new AcisCoedge(kept, Field(coedge, o + 4).Number != 0.0));
                                }

                                coedge = At(Field(coedge, o));

                                if (coedge == first)
                                {
                                    break;
                                }
                            }

                            read.Loops.Add(coedges);
                        }

                        frame.Faces.Add(read);
                    }
                }
            }

            Record transform = At(Field(body, o + 2));

            if (transform != null && transform.Name == "transform")
            {
                if (!TryTransform(transform, history ? 2 : 1, out GeoTransform3 moved))
                {
                    return null;
                }

                frame.Transform = moved;
            }

            return frame;
        }

        // The curve of an edge as the edge runs; null for an edge of no curve, and, counted, for one not read.
        private static AcisPiece EdgePiece(
            Record coedge,
            Record edge,
            int o,
            bool history,
            List<KeyValuePair<Record, int>> subtypes,
            AcisFrame frame,
            Func<Token, Record> at,
            Func<Record, int, Token> field
        )
        {
            Record curve = at(field(edge, history ? o + 5 : o + 3));

            if (curve == null)
            {
                return null;
            }

            try
            {
                if (curve.Name == "straight-curve" || curve.Name == "ellipse-curve")
                {
                    return new AcisPiece(Edge(coedge, o, history, at, field, false));
                }

                if (curve.Name == "intcurve-curve")
                {
                    AcisSpline spline = SplineEdge(curve, edge, o, history, subtypes, frame, at, field, out _);

                    if (spline != null)
                    {
                        return new AcisPiece(spline);
                    }
                }
            }
            catch (Exception e) when (IsBroken(e))
            {
                // Counted below with the curves not read.
            }

            frame.Skip(curve.Name);
            return null;
        }

        // The spline of an intcurve edge between its two vertices, run as the edge runs; null where the data does not give it.
        // Its closure, 0 open, 1 closed and 2 periodic, is that of the whole curve the edge takes all of, else 0.
        private static AcisSpline SplineEdge(
            Record curve,
            Record edge,
            int o,
            bool history,
            List<KeyValuePair<Record, int>> subtypes,
            AcisFrame frame,
            Func<Token, Record> at,
            Func<Record, int, Token> field,
            out int closure
        )
        {
            closure = 0;
            Record start = at(field(edge, o));
            Record end = at(field(edge, history ? o + 2 : o + 1));
            bool reversed = field(edge, history ? o + 6 : o + 4).Number != 0.0;
            bool turned = field(curve, o).Number != 0.0;

            if (start == null || end == null || !Subtype(curve, o, subtypes, out List<Token> tokens, out int open))
            {
                return null;
            }

            frame.Read(1);
            int block = Block(tokens, open, false);
            bool helix = IsWord(tokens, open + 1, "helix_int_cur") || IsWord(tokens, open + 1, "helixintcur");
            AcisSpline whole =
                helix ? Helix(tokens, open + 2)
                : block < 0 ? null
                : SplineCurve(tokens, block);

            if (whole == null)
            {
                return null;
            }

            frame.Read(whole.Points.Count);
            AcisVec a = PointOf(start, o, at, field);
            AcisVec b = PointOf(end, o, at, field);

            // The curve runs from the edge's start to its end, or back where one of the two is turned over.
            bool back = reversed != turned;
            AcisSpline piece = back ? Between(whole, b, a, frame) : Between(whole, a, b, frame);

            if (piece == whole && !helix && block + 2 < tokens.Count)
            {
                // A word in SAT, a number in SAB.
                Token word = tokens[block + 2];
                closure =
                    word.Kind == 'd' ? (int)Math.Max(0.0, Math.Min(2.0, word.Number))
                    : word.Text == "periodic" ? 2
                    : word.Text == "closed" ? 1
                    : 0;
            }

            return back ? piece.Reversed() : piece;
        }

        // The piece of a spline from one point to another as its parameter grows, over its seam where it is closed.
        private static AcisSpline Between(AcisSpline whole, AcisVec from, AcisVec to, AcisFrame frame)
        {
            double near = 1E-6 * (1.0 + from.Length * 1E-3);
            bool closed = whole.At(whole.Start).DistanceTo(whole.At(whole.End)) <= near;

            if (closed && from.DistanceTo(to) <= near)
            {
                return whole;
            }

            double a = Parameter(from);
            double b = Parameter(to);
            double tiny = 1E-7 * (whole.End - whole.Start);

            if (closed && a >= whole.End - tiny)
            {
                a = whole.Start;
            }

            if (closed && b <= whole.Start + tiny)
            {
                b = whole.End;
            }

            if (b > a)
            {
                return whole.Piece(a, b);
            }

            if (closed)
            {
                return whole.Piece(a, whole.End).Then(whole.Piece(whole.Start, b));
            }

            return whole.Piece(b, a);

            // Most edges end where their curve does, which saves looking all along it.
            double Parameter(AcisVec point)
            {
                if (point.DistanceTo(whole.At(whole.Start)) <= near)
                {
                    return whole.Start;
                }

                if (point.DistanceTo(whole.At(whole.End)) <= near)
                {
                    return whole.End;
                }

                frame.Search(whole.Points.Count);
                return whole.ParameterOf(point);
            }
        }
    }
}
