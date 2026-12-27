using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dwg
{
    // The SAT of R2000, ACIS 4.00, turned into the ASM records of R2004 and back. Of the same body, AutoCAD 2021 writes
    // R2000's text with no asmheader (so every pointer stands one lower), with no history on a record (a whole
    // number of -1 and a pointer after the first value of the ASM record, the whole number alone on an attribute and on a
    // transform), with no parameters and no convexity on an edge, with a text as its length and the word (13 text,
    // not @13 text), with no fourth enum on the name attribute of a loft, and with no full before the spline
    // of an exact curve or surface; every other value is the same. Going up, the parameters of an edge are worked out from
    // its vertices and its curve (a line's from its root along its direction, an ellipse's as the angle of the vertex from
    // the major axis, a spline's from its first and last knot where its ends are the vertices), the way AutoCAD 2021 does
    // as it reads such a file; the convexity is unknown, the only word R2000 can give it.
    internal static partial class DwgSat
    {
        /// <summary>The version of the modeler an ACIS 4.00 SAT gives in its head.</summary>
        private const int Acis4Version = 400;

        /// <summary>
        /// The surface <c>sumsur</c> of ACIS 4.00, the sum of two curves: after the curves and a point, the four bounds of its
        /// parameters and its six lists of discontinuities, and no spline of it.
        /// </summary>
        private const string Acis4Sum = "/ CURVE / CURVE / P / I I I I / A / A / A / A / A / A";

        /// <summary>The records that carry a history number but no history pointer: the attributes and the transform.</summary>
        private static bool HasNoHistoryPointer(string name) =>
            name == "transform" || name.EndsWith("-attrib", StringComparison.Ordinal);

        /// <summary>The subtypes of a spline whose ASM form starts with the word <c>full</c> that ACIS 4.00 leaves out.</summary>
        private static bool HasFullWord(string subtype) =>
            subtype == "exactcur" || subtype == "parcur" || subtype == "surfintcur" || subtype == "exactsur";

        /// <summary>The subtypes of a spline that ACIS 4.00 has, by the names R2004 gives them (R2007 renamed four of them).</summary>
        private static bool IsOfAcis4(string subtype) =>
            HasFullWord(subtype)
            || subtype == "exppc"
            || subtype == "ref"
            || subtype == "sumsur"
            || subtype == "rotsur";

        /// <summary>The grammar of a record in ACIS 4.00: that of ASM without the history number and pointer.</summary>
        private static string Acis4Grammar(string name, string grammar)
        {
            if (name == "int64_attrib-name_attrib-gen-attrib")
            {
                return "* e(2=copy) e(4=keep_all) e(1=ignore) *";
            }

            return grammar.StartsWith("r i r ", StringComparison.Ordinal) ? "r " + grammar.Substring(6) : grammar;
        }

        /// <summary>
        /// A record of ACIS 4.00 as the values of the ASM record of R2004 it becomes: pointers one higher, the history
        /// after the first value, the parameters (nought, to be worked out when all records are read) and the convexity
        /// on an edge, the fourth enum on the name attribute, the word <c>full</c> in the subtypes that have it; null where
        /// the record is none of these.
        /// </summary>
        private static List<RawToken> LiftRecord(List<RawToken> raw)
        {
            if (raw.Count < 2 || raw[0].IsText || !IsPointer(raw[1]))
            {
                return null;
            }

            string name = raw[0].Value;
            var lifted = new List<RawToken>(raw.Count + 8) { raw[0], Shifted(raw[1]), new RawToken(false, "-1") };

            if (!HasNoHistoryPointer(name))
            {
                lifted.Add(new RawToken(false, "$-1"));
            }

            if (name == "edge")
            {
                // attrib start end coedge curve sense: attrib, history, start, its parameter, end, its parameter, the rest, convexity.
                if (
                    raw.Count != 7
                    || !IsPointer(raw[2])
                    || !IsPointer(raw[3])
                    || !IsPointer(raw[4])
                    || !IsPointer(raw[5])
                )
                {
                    return null;
                }

                lifted.Add(Shifted(raw[2]));
                lifted.Add(new RawToken(false, "0"));
                lifted.Add(Shifted(raw[3]));
                lifted.Add(new RawToken(false, "0"));
                lifted.Add(Shifted(raw[4]));
                lifted.Add(Shifted(raw[5]));
                lifted.Add(raw[6]);
                lifted.Add(new RawToken(true, "unknown"));
                return lifted;
            }

            for (int i = 2; i < raw.Count; i++)
            {
                RawToken token = raw[i];

                if (token.IsText)
                {
                    return null;
                }

                if (name == "int64_attrib-name_attrib-gen-attrib" && token.Value == "ignore")
                {
                    // ... ignore 13 loft_end_face 0: the text stands as its length and the words, and ASM has an enum before it.
                    lifted.Add(token);

                    if (
                        i + 2 >= raw.Count
                        || !int.TryParse(
                            raw[i + 1].Value,
                            NumberStyles.None,
                            CultureInfo.InvariantCulture,
                            out int length
                        )
                    )
                    {
                        return null;
                    }

                    if (length == 0)
                    {
                        lifted.Add(new RawToken(false, "copy"));
                        lifted.Add(new RawToken(true, string.Empty));
                        i++;
                        continue;
                    }

                    string text = raw[i + 2].Value;
                    int next = i + 3;

                    while (text.Length < length && next < raw.Count - 1)
                    {
                        text += " " + raw[next++].Value;
                    }

                    if (text.Length != length)
                    {
                        return null;
                    }

                    lifted.Add(new RawToken(false, "copy"));
                    lifted.Add(new RawToken(true, text));
                    i = next - 1;
                    continue;
                }

                lifted.Add(IsPointer(token) ? Shifted(token) : token);

                if (token.Value == "{" && i + 1 < raw.Count && HasFullWord(raw[i + 1].Value))
                {
                    lifted.Add(raw[++i]);
                    lifted.Add(new RawToken(false, "full"));
                }
            }

            return lifted;
        }

        private static bool IsPointer(RawToken token) =>
            !token.IsText
            && token.Value.Length > 1
            && token.Value[0] == '$'
            && int.TryParse(
                token.Value.Substring(1),
                NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture,
                out int _
            );

        /// <summary>A pointer one record on, for the asmheader that ACIS 4.00 has not (a pointer to nothing stays).</summary>
        private static RawToken Shifted(RawToken pointer)
        {
            int target = int.Parse(
                pointer.Value.Substring(1),
                NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture
            );
            return target < 0
                ? pointer
                : new RawToken(false, "$" + ((long)target + 1).ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// Completes the records of an ACIS 4.00 SAT read as ASM's: the asmheader in front (its version that of the modeler
        /// in the head), the head's version and roots those of R2004, the parameters of every edge. False where an edge's
        /// parameters cannot be worked out, unless a face is only being cut out. Records only asked whether they name what
        /// they should are given no parameters, which name nothing.
        /// </summary>
        private static bool Finish(SatBody read, bool cut, bool asked)
        {
            string modeler = read.Strings[1];
            string[] words = modeler.Split(' ');
            string version = words.Length > 1 && words[0] == "ASM" ? words[1] : "226.0.0.65535";
            read.Records.Insert(
                0,
                new List<Token>
                {
                    new Token { Kind = 'N', Text = "asmheader" },
                    new Token { Kind = 'r', Whole = -1 },
                    new Token { Kind = 'i', Whole = -1 },
                    new Token { Kind = 's', Text = version },
                }
            );
            read.Roots = 2;

            for (int i = 0; !asked && i < read.Records.Count; i++)
            {
                if (NameOf(read.Records[i]) == "edge" && !EdgeParameters(read.Records, read.Records[i]) && !cut)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// The parameters of an edge on its curve, where the vertices stand: a line gives the distance of each along its
        /// direction from its root, an ellipse the angle of the first from its major axis and the second after it (a full turn
        /// on from the first where both are one point), a spline the first and last knot where it begins at the first vertex
        /// and ends at the second, an edge with no curve 1 and 0. False where the edge runs the other way, or the curve is
        /// another or does not pass the vertices.
        /// </summary>
        private static bool EdgeParameters(List<List<Token>> records, List<Token> edge)
        {
            int v = FirstValue(edge);

            // r i r r d r d r r b s: the vertices, the parameters, the coedge, the curve and the sense.
            if (edge.Count != v + 11 || edge[v + 8].Kind != 'r' || edge[v + 9].Kind != 'b' || edge[v + 9].Whole != 0)
            {
                return false;
            }

            if (
                !PointOf(records, edge[v + 3].Whole, out double[] start)
                || !PointOf(records, edge[v + 5].Whole, out double[] end)
            )
            {
                return false;
            }

            double from;
            double to;

            if (edge[v + 8].Whole < 0)
            {
                from = 1.0;
                to = 0.0;
            }
            else if (
                edge[v + 8].Whole >= records.Count
                || !Range(Referenced(records, records[(int)edge[v + 8].Whole]), start, end, out from, out to)
            )
            {
                return false;
            }

            edge[v + 4] = new Token { Kind = 'd', Real = from == 0.0 ? 0.0 : from };
            edge[v + 6] = new Token { Kind = 'd', Real = to == 0.0 ? 0.0 : to };
            return true;
        }

        /// <summary>The position of the point of a vertex.</summary>
        private static bool PointOf(List<List<Token>> records, long vertex, out double[] point)
        {
            point = null;

            if (vertex < 0 || vertex >= records.Count)
            {
                return false;
            }

            List<Token> record = records[(int)vertex];
            int v = FirstValue(record);

            if (NameOf(record) != "vertex" || record.Count != v + 5 || record[v + 4].Kind != 'r')
            {
                return false;
            }

            long at = record[v + 4].Whole;

            if (at < 0 || at >= records.Count)
            {
                return false;
            }

            List<Token> found = records[(int)at];
            int w = FirstValue(found);

            if (NameOf(found) != "point" || found.Count != w + 4 || found[w + 3].Kind != 'P')
            {
                return false;
            }

            point = found[w + 3].Triple;
            return true;
        }

        private static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];

        private static double[] Minus(double[] a, double[] b) => new[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] };

        private static bool Near(double[] a, double[] b, double within = 1E-6)
        {
            double[] d = Minus(a, b);
            return Math.Sqrt(Dot(d, d)) < within;
        }

        /// <summary>The parameters at <paramref name="start"/> and <paramref name="end"/> on a curve record; false where it is a curve not known.</summary>
        private static bool Range(List<Token> curve, double[] start, double[] end, out double from, out double to)
        {
            from = 0.0;
            to = 0.0;
            int v = FirstValue(curve);
            string name = NameOf(curve);

            if (
                name == "straight-curve"
                && curve.Count >= v + 5
                && curve[v + 3].Kind == 'P'
                && curve[v + 4].Kind == 'V'
            )
            {
                double[] root = curve[v + 3].Triple;
                double[] direction = curve[v + 4].Triple;
                // A line is root + t * direction, and a loft's direction is as long as the line it was made of, 64 for one: t is
                // in lengths of it. A direction of length 1 is not divided by, so that its parameters stay what they were.
                double length2 = Dot(direction, direction);

                if (!(length2 > 0.0) || double.IsInfinity(length2))
                {
                    return false;
                }

                if (Math.Abs(length2 - 1.0) <= 1E-12)
                {
                    length2 = 1.0;
                }

                from = Dot(Minus(start, root), direction) / length2;
                to = Dot(Minus(end, root), direction) / length2;
                Snap(curve, v + 5, 0.0, ref from, ref to);
                return from < to;
            }

            if (
                name == "ellipse-curve"
                && curve.Count >= v + 7
                && curve[v + 3].Kind == 'P'
                && curve[v + 4].Kind == 'V'
                && curve[v + 5].Kind == 'V'
                && curve[v + 6].Kind == 'd'
            )
            {
                double[] centre = curve[v + 3].Triple;
                double[] normal = curve[v + 4].Triple;
                double[] major = curve[v + 5].Triple;
                double ratio = curve[v + 6].Real;
                double[] minor =
                {
                    (normal[1] * major[2] - normal[2] * major[1]) * ratio,
                    (normal[2] * major[0] - normal[0] * major[2]) * ratio,
                    (normal[0] * major[1] - normal[1] * major[0]) * ratio,
                };

                double majorScale = ScaleOf(major);
                double minorScale = ScaleOf(minor);

                if (
                    !(majorScale > 0.0)
                    || double.IsInfinity(majorScale)
                    || !(minorScale > 0.0)
                    || double.IsInfinity(minorScale)
                )
                {
                    return false;
                }

                from = AngleOf(centre, major, majorScale, minor, minorScale, start);
                to = Near(start, end)
                    ? from + 2.0 * Math.PI
                    : AngleOf(centre, major, majorScale, minor, minorScale, end);

                if (double.IsNaN(from) || double.IsInfinity(from) || double.IsNaN(to) || double.IsInfinity(to))
                {
                    return false;
                }

                while (to <= from)
                {
                    to += 2.0 * Math.PI;
                }

                Snap(curve, v + 7, 2.0 * Math.PI, ref from, ref to);
                return true;
            }

            return name == "intcurve-curve" && SplineRange(curve, start, end, out from, out to);
        }

        private static double ScaleOf(double[] v) => Math.Max(Math.Abs(v[0]), Math.Max(Math.Abs(v[1]), Math.Abs(v[2])));

        private static double[] Scaled(double[] v, double scale) => new[] { v[0] / scale, v[1] / scale, v[2] / scale };

        /// <summary>The angle of a point on an ellipse from its major axis, in [-pi, pi): a point on the axis behind the centre is -pi.</summary>
        private static double AngleOf(
            double[] centre,
            double[] major,
            double majorScale,
            double[] minor,
            double minorScale,
            double[] point
        )
        {
            double[] q = Minus(point, centre);
            double major2 = Dot(major, major);
            double minor2 = Dot(minor, minor);
            double x;
            double y;

            if (major2 > 0.0 && !double.IsInfinity(major2) && minor2 > 0.0 && !double.IsInfinity(minor2))
            {
                x = Dot(q, major) / major2;
                y = Dot(q, minor) / minor2;
            }
            else
            {
                x = double.NaN;
                y = double.NaN;
            }

            if (double.IsNaN(x) || double.IsInfinity(x) || double.IsNaN(y) || double.IsInfinity(y))
            {
                double qScale = ScaleOf(q);

                if (double.IsNaN(qScale) || double.IsInfinity(qScale))
                {
                    return double.NaN;
                }

                if (qScale == 0.0)
                {
                    return 0.0;
                }

                double[] qUnit = Scaled(q, qScale);
                double[] majorUnit = Scaled(major, majorScale);
                double[] minorUnit = Scaled(minor, minorScale);
                x = Dot(qUnit, majorUnit) / Dot(majorUnit, majorUnit);
                y = (Dot(qUnit, minorUnit) / Dot(minorUnit, minorUnit)) * (majorScale / minorScale);
            }

            double angle = Math.Atan2(y, x);
            return angle >= Math.PI - 1E-9 ? angle - 2.0 * Math.PI : angle;
        }

        /// <summary>
        /// Sets a parameter that lies at a bound of the curve to the bound itself (the bounds are the pair of an <c>I</c> or an
        /// <c>F</c> and its value that end the curve's values, from <paramref name="at"/>): the angle of a vertex is a few
        /// 1E-15 off where the curve starts, and AutoCAD gives the edge the curve's own bound. On a closed curve of a
        /// <paramref name="turn"/> both are first moved by whole turns to where its lower bound begins one: the circle of a spline
        /// turned by 359 degrees goes from -6.283 to -0.017, and with an edge from 0 to 6.266 on it the solid was cut to a
        /// twentieth of its volume.
        /// </summary>
        private static void Snap(List<Token> curve, int at, double turn, ref double from, ref double to)
        {
            double? lower = null;
            double? upper = null;

            for (int bound = 0; bound < 2 && at < curve.Count && curve[at].Kind == 'b'; bound++)
            {
                double? value = null;

                if (curve[at].Whole == 1 && at + 1 < curve.Count && curve[at + 1].Kind == 'd')
                {
                    value = curve[++at].Real;
                }

                at++;

                if (bound == 0)
                {
                    lower = value;
                }
                else
                {
                    upper = value;
                }
            }

            if (lower.HasValue && turn > 0.0)
            {
                double turns = Math.Ceiling((lower.Value - 1E-9 - from) / turn) * turn;
                from += turns;
                to += turns;
            }

            if (lower.HasValue && Math.Abs(from - lower.Value) < 1E-9)
            {
                from = lower.Value;
            }

            if (upper.HasValue && Math.Abs(to - upper.Value) < 1E-9)
            {
                to = upper.Value;
            }
        }

        /// <summary>
        /// The number of the version of ASM that a curve of intersection of the modeler's own holds after its name: AutoCAD
        /// writes 20900 where it reads the curve from ACIS 4.00 (and 22600 where it made the curve itself).
        /// </summary>
        private static void Dated(List<List<Token>> records)
        {
            foreach (List<Token> record in records)
            {
                for (int i = 0; i + 2 < record.Count; i++)
                {
                    if (
                        record[i].Kind == '{'
                        && record[i + 1].Kind == 'N'
                        && (
                            record[i + 1].Text == "exact_int_cur"
                            || record[i + 1].Text == "int_int_cur"
                            || record[i + 1].Text == "par_int_cur"
                            || record[i + 1].Text == "rot_spl_sur"
                        )
                        && record[i + 2].Kind == 'i'
                        && record[i + 2].Whole == 22600
                    )
                    {
                        record[i + 2] = new Token { Kind = 'i', Whole = 20900 };
                    }
                }
            }
        }

        // A curve named by reference, as an edge of an extrusion names the curve its surface holds (ref 1): the subtype of
        // that number in its place, the subtypes counted in the order of the records, a reference not among them.
        private static List<Token> Referenced(List<List<Token>> records, List<Token> curve)
        {
            int open = curve.FindIndex(t => t.Kind == '{');

            if (open < 0 || open + 2 >= curve.Count || curve[open + 1].Text != "ref" || curve[open + 2].Kind != 'i')
            {
                return curve;
            }

            long wanted = curve[open + 2].Whole;

            foreach (List<Token> record in records)
            {
                for (int i = 0; i + 1 < record.Count; i++)
                {
                    if (record[i].Kind == '{' && record[i + 1].Text != "ref" && wanted-- == 0)
                    {
                        var referenced = curve.GetRange(0, open);
                        referenced.AddRange(record.GetRange(i, record.Count - i));
                        return referenced;
                    }
                }
            }

            return curve;
        }

        /// <summary>
        /// The first and last knot of the exact spline of a curve of intersection whose ends are the vertices; false for any
        /// other form of spline, one whose ends are not the vertices, or a closed one whose knots do not stop at its ends (an
        /// end of a multiplicity below the degree).
        /// </summary>
        private static bool SplineRange(List<Token> curve, double[] start, double[] end, out double from, out double to)
        {
            from = 0.0;
            to = 0.0;
            int open = curve.FindIndex(t => t.Kind == '{');

            if (
                open < 0
                || open + 6 >= curve.Count
                || (
                    curve[open + 1].Text != "exactcur"
                    && curve[open + 1].Text != "parcur"
                    && curve[open + 1].Text != "surfintcur"
                )
                || curve[open + 2].Kind != 'e'
            )
            {
                return false;
            }

            int at = open + 3;
            bool rational = curve[at].Text == "nurbs";

            if (curve[at].Kind != 'N' || (!rational && curve[at].Text != "nubs"))
            {
                return false;
            }

            // degree, closure (0 open), count of knots, the knots with their multiplicities, the points.
            if (curve[at + 1].Kind != 'i' || curve[at + 2].Kind != 'e' || curve[at + 3].Kind != 'i')
            {
                return false;
            }

            long degree = curve[at + 1].Whole;
            long knots = curve[at + 3].Whole;
            int first = at + 4;
            long sum = 0;

            if (knots < 2 || first + 2 * knots > curve.Count)
            {
                return false;
            }

            for (long i = 0; i < knots; i++)
            {
                long mult = curve[first + (int)(2 * i) + 1].Whole;

                if (mult < 0 || mult > curve.Count - sum)
                {
                    return false;
                }

                sum += mult;
            }

            // A closed or periodic spline passes its first and last points where its end knots are of the degree.
            if (
                curve[at + 2].Whole != 0
                && (curve[first + 1].Whole != degree || curve[first + (int)(2 * knots) - 1].Whole != degree)
            )
            {
                return false;
            }

            int size = rational ? 4 : 3;
            long points = sum - degree + 1;
            int firstPoint = first + (int)(2 * knots);

            if (points < 2 || points > (curve.Count - firstPoint) / size)
            {
                return false;
            }

            double[] begin = { curve[firstPoint].Real, curve[firstPoint + 1].Real, curve[firstPoint + 2].Real };
            int last = firstPoint + (int)((points - 1) * size);
            double[] finish = { curve[last].Real, curve[last + 1].Real, curve[last + 2].Real };

            from = curve[first].Real;
            to = curve[first + (int)(2 * (knots - 1))].Real;

            // A curve taken reversed runs from its spline's last point, its parameters those of the spline negated: AutoCAD
            // 2021 gives the edge of the upper face of an extruded open spline -67.98 and -0.
            if (open > 0 && curve[open - 1].Kind == 'b' && curve[open - 1].Whole != 0)
            {
                (begin, finish) = (finish, begin);
                (from, to) = (-to, -from);
            }

            // The spline of a curve on a surface is fitted: AutoCAD 2021's own ends up to 3E-4 from the vertices of a swept solid.
            double within = curve[open + 1].Text == "exactcur" ? 1E-6 : Tolerance.Default.EqualPoint;

            // A closed curve whose one vertex is not at its seam, as the helix round a swept solid's end: AutoCAD 2021 gives
            // the edge the vertex's parameter and a period on.
            if (Near(start, end, within) && Near(begin, finish, within) && !Near(begin, start, within))
            {
                bool backwards = curve[open - 1].Kind == 'b' && curve[open - 1].Whole != 0;

                if (!Parameter(curve, at, degree, knots, start, out double found, within))
                {
                    return false;
                }

                double period = to - from;
                from = backwards ? -found : found;
                to = from + period;
                return period > 0.0;
            }

            return Near(begin, start, within) && Near(finish, end, within) && from < to;
        }

        // The parameter of a point on the spline that begins at a token; false where it is not on it.
        private static bool Parameter(
            List<Token> curve,
            int at,
            long degree,
            long knots,
            double[] point,
            out double parameter,
            double within
        )
        {
            bool rational = curve[at].Text == "nurbs";
            int size = rational ? 4 : 3;
            var all = new List<double>();
            int next = at + 4;

            for (int i = 0; i < knots; i++, next += 2)
            {
                // ACIS writes each end of the knots one time short of a spline's.
                long times = curve[next + 1].Whole + (i == 0 || i == knots - 1 ? 1 : 0);

                for (long n = 0; n < times; n++)
                {
                    all.Add(curve[next].Real);
                }
            }

            var points = new List<GeoPoint3>();
            var weights = rational ? new List<double>() : null;

            for (long i = 0; i < all.Count - degree - 1; i++, next += size)
            {
                points.Add(new GeoPoint3(curve[next].Real, curve[next + 1].Real, curve[next + 2].Real));
                weights?.Add(curve[next + 3].Real);
            }

            var spline = new DxfNurbs((int)degree, all, points, weights);
            parameter = spline.Closest(new GeoPoint3(point[0], point[1], point[2]), out GeoPoint3 nearest);
            return Near(new[] { nearest.X, nearest.Y, nearest.Z }, point, within);
        }

        // A tolerant coedge, edge or vertex as the plain one AutoCAD 2021's SAVEAS to R2000 writes: what it has after the
        // values of the plain one (parameters, tolerance) taken off. A coedge ends with its pcurve, an edge with the word of
        // its convexity (11 values from the attribute on), a vertex with its point.
        private static bool Untolerant(List<Token> record, string name)
        {
            int v = FirstValue(record);
            int values =
                name == "tcoedge-coedge" ? 10
                : name == "tedge-edge" ? 11
                : 5;

            if (record.Count < v + values)
            {
                return false;
            }

            record.RemoveRange(v + values, record.Count - v - values);
            record.RemoveAt(0);
            return true;
        }

        /// <summary>
        /// Turns the records of the form of R2004 into those of ACIS 4.00: the asmheader out, every pointer one lower, the
        /// history out of each record, the parameters and the convexity out of an edge, the fourth enum out of the name
        /// attribute, the word <c>full</c> out of the exact splines. False for a record ACIS 4.00 does not have (the tolerant
        /// ones, a history that is not -1) or a form that is not known.
        /// </summary>
        private static bool Lower(List<List<Token>> records)
        {
            if (records.Count == 0 || NameOf(records[0]) != "asmheader")
            {
                return false;
            }

            records.RemoveAt(0);

            foreach (List<Token> record in records)
            {
                string name = NameOf(record);
                int v = FirstValue(record);

                // The record that ends SAB (it is not written as SAT) keeps what it holds.
                if (name.StartsWith("End-of-", StringComparison.Ordinal))
                {
                    continue;
                }

                if (name == "tcoedge-coedge" || name == "tedge-edge" || name == "tvertex-vertex")
                {
                    if (!Untolerant(record, name))
                    {
                        return false;
                    }

                    name = NameOf(record);
                    v = FirstValue(record);
                }

                if (
                    record.Count <= v + 1
                    || record[v + 1].Kind != 'i'
                    || record[v + 1].Whole != -1
                    || (
                        !HasNoHistoryPointer(name)
                        && (record.Count <= v + 2 || record[v + 2].Kind != 'r' || record[v + 2].Whole != -1)
                    )
                )
                {
                    return false;
                }

                for (int i = 0; i < record.Count; i++)
                {
                    if (record[i].Kind == 'r' && record[i].Whole > 0)
                    {
                        record[i] = new Token { Kind = 'r', Whole = record[i].Whole - 1 };
                    }
                }

                if (!HasNoHistoryPointer(name))
                {
                    record.RemoveAt(v + 2);
                }

                record.RemoveAt(v + 1);

                if (name == "edge")
                {
                    // r r d r d r r b s: each parameter follows its vertex, the convexity ends the record.
                    if (
                        record.Count != v + 9
                        || record[v + 2].Kind != 'd'
                        || record[v + 4].Kind != 'd'
                        || record[v + 8].Kind != 's'
                    )
                    {
                        return false;
                    }

                    record.RemoveAt(v + 8);
                    record.RemoveAt(v + 4);
                    record.RemoveAt(v + 2);
                }
                else if (name == "int64_attrib-name_attrib-gen-attrib")
                {
                    int enums = record.FindIndex(t => t.Kind == 'e');

                    if (
                        enums < 0
                        || enums + 4 >= record.Count
                        || record[enums + 3].Kind != 'e'
                        || record[enums + 4].Kind != 's'
                    )
                    {
                        return false;
                    }

                    record.RemoveAt(enums + 3);
                }

                if (!CylinderToSum(record) || !SurfaceToBounds(record))
                {
                    return false;
                }

                for (int i = 0; i + 2 < record.Count; i++)
                {
                    // The subtypes of R2004 that ASM added to what ACIS 4.00 has (a swept or lofted spline surface) have no form there.
                    if (record[i].Kind == '{' && record[i + 1].Kind == 'N' && !IsOfAcis4(record[i + 1].Text))
                    {
                        return false;
                    }

                    if (record[i].Kind == '{' && record[i + 1].Kind == 'N' && HasFullWord(record[i + 1].Text))
                    {
                        if (record[i + 2].Kind != 'e' || record[i + 2].Whole != 0)
                        {
                            return false;
                        }

                        record.RemoveAt(i + 2);
                    }
                }
            }

            return true;
        }

        // A spline swept along a straight line, which ACIS 4.00 holds as the sum of the two (sumsur) and ASM as a cylinder
        // (cylsur): the curve, the direction, a point, and either no surface or its exact spline with its bounds in the knots.
        // AutoCAD 2021 writes an extrusion of a closed spline of 25 as sumsur straight 0 0 0  0 0 1, point 0 0 0, in R2000, and
        // as cyl_spl_sur 0 0 1 with the mean of the curve's control points in R2007 and later. ASM's form with no surface is
        // written here, which AutoCAD opens as the same solid.

        /// <summary>
        /// Turns each sumsur of a curve and a straight line in a record read of ACIS 4.00 into the cylsur it is, with no
        /// surface; false for one whose straight line does not start at its point, or whose curve is named by reference.
        /// </summary>
        private static bool SumToCylinder(List<Token> record)
        {
            for (int i = 0; i + 1 < record.Count; i++)
            {
                if (record[i].Kind != '{' || record[i + 1].Kind != 'N' || record[i + 1].Text != "sumsur")
                {
                    continue;
                }

                // intcurve forward { ... } I I, then straight P V I I, P, I I I I, A A A A A A.
                int at = i + 2;

                if (record[at].Kind != 'N' || record[at].Text != "intcurve" || record[at + 2].Kind != '{')
                {
                    return false;
                }

                int curve = at + 2;
                int straight = Bounds(record, Close(record, curve) + 1, 2);
                int point = Bounds(record, straight + 3, 2);

                if (
                    record[straight].Kind != 'N'
                    || record[straight].Text != "straight"
                    || !Near(record[straight + 1].Triple, record[point].Triple)
                    || !MeanOfPoints(record, curve, out double[] mean, out int closure)
                )
                {
                    return false;
                }

                var cylinder = new List<Token>
                {
                    record[straight + 2],
                    new Token { Kind = 'P', Triple = mean },
                    new Token { Kind = 'e', Whole = 2 },
                };
                cylinder.AddRange(record.GetRange(point + 1, Bounds(record, point + 1, 4) - point - 1));
                cylinder.Add(new Token { Kind = 'e', Whole = closure });
                cylinder.AddRange(Enumerable.Repeat(new Token { Kind = 'e', Whole = 0 }, 3));
                int lists = Bounds(record, point + 1, 4);
                cylinder.AddRange(record.GetRange(lists, Close(record, i) - lists));

                record.RemoveRange(straight, Close(record, i) - straight);
                record.InsertRange(straight, cylinder);
                record[i + 1] = new Token { Kind = 'N', Text = "cylsur" };
            }

            return true;
        }

        /// <summary>
        /// Turns each cylsur of a record into the sumsur of ACIS 4.00, as AutoCAD 2021 writes it: its curve, the straight line
        /// of its direction from the origin, the origin, the bounds (those of the knots of the surface where it has one) and the
        /// lists; false where its tail is not one of the two forms.
        /// </summary>
        private static bool CylinderToSum(List<Token> record)
        {
            for (int i = 0; i + 1 < record.Count; i++)
            {
                if (record[i].Kind != '{' || record[i + 1].Kind != 'N' || record[i + 1].Text != "cylsur")
                {
                    continue;
                }

                int close = Close(record, i);
                int at = i + 2;

                // The number of its version, which R2004 has not.
                if (close < 0 || record[at].Kind != 'N' || record[at].Text != "intcurve" || record[at + 2].Kind != '{')
                {
                    return false;
                }

                int direction = Bounds(record, Close(record, at + 2) + 1, 2);
                int tail = direction + 2;

                if (record[direction].Kind != 'V' || record[tail].Kind != 'e')
                {
                    return false;
                }

                List<Token> bounds;
                int lists;

                if (record[tail].Whole == 2)
                {
                    lists = Bounds(record, tail + 1, 4);
                    bounds = record.GetRange(tail + 1, lists - tail - 1);
                    lists += 4;
                }
                else if (!KnotBounds(record, tail + 1, out bounds, out lists))
                {
                    return false;
                }

                var sum = new List<Token>
                {
                    new Token { Kind = 'N', Text = "straight" },
                    new Token { Kind = 'P', Triple = new double[3] },
                    record[direction],
                    new Token { Kind = 'b' },
                    new Token { Kind = 'b' },
                    new Token { Kind = 'P', Triple = new double[3] },
                };
                sum.AddRange(bounds);
                int end = lists;

                for (int list = 0; list < 6; list++)
                {
                    if (end >= close || record[end].Kind != 'i')
                    {
                        return false;
                    }

                    end += 1 + (int)record[end].Whole;
                }

                sum.AddRange(record.GetRange(lists, end - lists));
                record.RemoveRange(direction, close - direction);
                record.InsertRange(direction, sum);
                record[i + 1] = new Token { Kind = 'N', Text = "sumsur" };
            }

            return true;
        }

        // Past a number of bounds: each a flag, and after one that is set its real.
        private static int Bounds(List<Token> record, int at, int count)
        {
            for (int i = 0; i < count; i++)
            {
                at += record[at].Whole == 0 ? 1 : 2;
            }

            return at;
        }

        // The mean of the control points of the first spline within a subtype, and how that spline closes (0 open, 1 closed,
        // 2 periodic): nubs or nurbs, its degree, its closure, the count of its knots, each with its multiplicity, its points.
        private static bool MeanOfPoints(List<Token> record, int open, out double[] mean, out int closure)
        {
            mean = new double[3];
            closure = 0;
            int at = record.FindIndex(open, t => t.Kind == 'N' && (t.Text == "nubs" || t.Text == "nurbs"));

            if (at < 0 || at > Close(record, open))
            {
                return false;
            }

            int size = record[at].Text == "nurbs" ? 4 : 3;
            long degree = record[at + 1].Whole;
            closure = (int)record[at + 2].Whole;
            long knots = record[at + 3].Whole;
            long sum = 0;
            at += 4;

            for (int i = 0; i < knots; i++, at += 2)
            {
                sum += record[at + 1].Whole;
            }

            long points = sum - degree + 1;

            if (points <= 0 || at + points * size > record.Count)
            {
                return false;
            }

            for (int i = 0; i < points; i++)
            {
                for (int axis = 0; axis < 3; axis++)
                {
                    mean[axis] += record[at + i * size + axis].Real / points;
                }
            }

            return true;
        }

        // The bounds of an exact spline surface that begins at a token: the first and last knot of each direction; and where
        // what follows its points and its fit tolerance begins.
        private static bool KnotBounds(List<Token> record, int at, out List<Token> bounds, out int lists)
        {
            bounds = null;
            lists = 0;

            if (record[at].Kind != 'N' || (record[at].Text != "nubs" && record[at].Text != "nurbs"))
            {
                return false;
            }

            bool rational = record[at].Text == "nurbs";
            long u = record[at + 1].Whole;
            long v = record[at + 2].Whole;
            at += 3;

            if (rational && record[at].Kind == 'N')
            {
                at++;
            }

            long uKnots = record[at + 4].Whole;
            long vKnots = record[at + 5].Whole;
            at += 6;

            if (uKnots <= 0 || vKnots <= 0 || at + 2 * (uKnots + vKnots) > record.Count)
            {
                return false;
            }

            long uSum = 0;
            long vSum = 0;
            bounds = new List<Token>();

            for (int i = 0; i < uKnots + vKnots; i++, at += 2)
            {
                if (i == 0 || i == uKnots - 1 || i == uKnots || i == uKnots + vKnots - 1)
                {
                    bounds.Add(new Token { Kind = 'b', Whole = 1 });
                    bounds.Add(record[at]);
                }

                if (i < uKnots)
                {
                    uSum += record[at + 1].Whole;
                }
                else
                {
                    vSum += record[at + 1].Whole;
                }
            }

            long points = (uSum - u + 1) * (vSum - v + 1);
            at += (int)points * (rational ? 4 : 3);

            // The fit tolerance stands between the points and the lists.
            lists = at + 1;
            return lists < record.Count;
        }
    }
}
