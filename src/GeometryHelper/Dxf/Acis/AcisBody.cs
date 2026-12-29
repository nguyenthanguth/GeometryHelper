using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Core;
using GeometryHelper.Dwg;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>One loop of a planar face: its edges in order, counter-clockwise about the face's normal for an outer loop and clockwise for a hole.</summary>
    internal sealed class AcisLoop
    {
        internal AcisLoop(IReadOnlyList<AcisCurve> curves, bool isHole)
        {
            Curves = curves;
            IsHole = isHole;
        }

        internal IReadOnlyList<AcisCurve> Curves { get; }

        internal bool IsHole { get; }

        /// <summary>The perimeter of the loop.</summary>
        internal double Perimeter => Curves.Sum(c => c.Length);

        /// <summary>The area the loop encloses, positive, found along <paramref name="normal"/>.</summary>
        internal double Area(AcisVec normal) => Math.Abs(AreaVector(Curves).Dot(normal));

        /// <summary>
        /// How far from (0, 0, 0) a loop has to start to be measured from its start: nearer, it is measured from (0, 0, 0),
        /// whose products keep their digits there.
        /// </summary>
        internal const double FarFromOrigin = 1E4;

        /// <summary>
        /// The area vector of the edges of a loop, counter-clockwise positive along the direction it points: what each sweeps,
        /// with the chord from where it ends to where the next starts, where they do not meet. The ends of the curves a region
        /// is made of are within the tolerance only, and a sum left open there is wrong by the gap times the distance from the
        /// point it is taken about: 1 710 for a gap of 0.0009 at 1e7.
        /// </summary>
        internal static AcisVec AreaVector(IReadOnlyList<AcisCurve> curves)
        {
            AcisVec start = curves[0].Start;
            bool far = Math.Max(Math.Abs(start.X), Math.Max(Math.Abs(start.Y), Math.Abs(start.Z))) > FarFromOrigin;
            AcisVec from = far ? start : default(AcisVec);
            AcisVec sum = default(AcisVec);

            for (int i = 0; i < curves.Count; i++)
            {
                sum += curves[i].AreaVector(from);
                AcisVec next = curves[(i + 1) % curves.Count].Start;

                AcisVec gap = next - curves[i].End;

                // Every gap, of rounding too: about (0, 0) one of 0.000000000001 at 10 000 tips the normal of a sliver of
                // 0.0001 square units past what its arcs may lie off the plane. Ends that meet exactly add nothing.
                if (gap.Dot(gap) > 0.0)
                {
                    sum += (curves[i].End - from).Cross(next - from) * 0.5;
                }
            }

            return sum;
        }
    }

    /// <summary>A planar face: the plane's normal and a point of it, and the loops, outer and holes.</summary>
    internal sealed class AcisFace
    {
        internal AcisFace(AcisVec origin, AcisVec normal, IReadOnlyList<AcisLoop> loops)
        {
            Origin = origin;
            Normal = normal;
            Loops = loops;
        }

        internal AcisVec Origin { get; }

        /// <summary>The unit normal of the plane, the outer loop running counter-clockwise about it.</summary>
        internal AcisVec Normal { get; }

        internal IReadOnlyList<AcisLoop> Loops { get; }

        internal double Area => Loops.Sum(l => l.IsHole ? -l.Area(Normal) : l.Area(Normal));

        internal double Perimeter => Loops.Sum(l => l.Perimeter);

        private bool _boxed;
        private AcisVec _low;
        private AcisVec _high;

        /// <summary>The corner of the face's outline in a plane of the normal <see cref="CornerNormal"/>, kept for the order of a union.</summary>
        internal GeoPoint2 Corner { get; set; }

        /// <summary>The normal <see cref="Corner"/> was worked out for; none of length before it is.</summary>
        internal AcisVec CornerNormal { get; set; }

        /// <summary>The box of the face, no smaller than it: of an arc its whole ellipse, of a spline its control points.</summary>
        internal (AcisVec Low, AcisVec High) Box
        {
            get
            {
                if (!_boxed)
                {
                    double x0 = double.MaxValue,
                        y0 = double.MaxValue,
                        z0 = double.MaxValue;
                    double x1 = double.MinValue,
                        y1 = double.MinValue,
                        z1 = double.MinValue;

                    void Take(AcisVec p, double reach)
                    {
                        x0 = Math.Min(x0, p.X - reach);
                        y0 = Math.Min(y0, p.Y - reach);
                        z0 = Math.Min(z0, p.Z - reach);
                        x1 = Math.Max(x1, p.X + reach);
                        y1 = Math.Max(y1, p.Y + reach);
                        z1 = Math.Max(z1, p.Z + reach);
                    }

                    foreach (AcisLoop loop in Loops)
                    {
                        foreach (AcisCurve curve in loop.Curves)
                        {
                            Take(curve.Start, 0.0);
                            Take(curve.End, 0.0);

                            if (curve.IsSpline)
                            {
                                foreach (GeoPoint3 point in curve.Spline.Points)
                                {
                                    Take(new AcisVec(point.X, point.Y, point.Z), 0.0);
                                }
                            }
                            else if (curve.IsConic)
                            {
                                Take(curve.Center, curve.Major.Length * Math.Max(1.0, curve.Ratio));
                            }
                        }
                    }

                    _low = new AcisVec(x0, y0, z0);
                    _high = new AcisVec(x1, y1, z1);
                    _boxed = true;
                }

                return (_low, _high);
            }
        }
    }

    /// <summary>
    /// The planar body of a REGION: its faces, each in a plane with its loops; made from the curves of closed loops, and turned
    /// into the records of ACIS data.
    /// </summary>
    internal sealed partial class AcisBody
    {
        internal AcisBody(IReadOnlyList<AcisFace> faces)
        {
            Faces = faces;
        }

        internal IReadOnlyList<AcisFace> Faces { get; }

        internal double Area => Faces.Sum(f => f.Area);

        internal double Perimeter => Faces.Sum(f => f.Perimeter);

        /// <summary>
        /// The body moved by a transformation that scales alike in every direction (a move, a turn, a scale, a mirror), as
        /// AutoCAD moves a region: every edge moved, each face's normal moved with them. The normal goes
        /// where the transformation takes it, and a mirror runs the loops back, so that the outer loop still runs
        /// counter-clockwise about it: a region lying flat on the XY plane keeps the normal (0, 0, 1) mirrored across a
        /// vertical plane, and has (0, 0, -1) mirrored across a level one, as AutoCAD's does.
        /// </summary>
        /// <exception cref="NotSupportedException">Thrown when the transformation scales more one way than another, or shears.</exception>
        internal AcisBody Transformed(GeoTransform3 transform)
        {
            bool mirrors = Mirrors(transform);
            var faces = new List<AcisFace>(Faces.Count);

            foreach (AcisFace face in Faces)
            {
                var loops = new List<AcisLoop>(face.Loops.Count);

                foreach (AcisLoop loop in face.Loops)
                {
                    List<AcisCurve> curves = loop.Curves.Select(c => c.Transformed(transform, mirrors)).ToList();

                    // A mirror turns the way round over: the loop is run back, so that it still goes about the normal.
                    if (mirrors)
                    {
                        curves.Reverse();
                        curves = curves.ConvertAll(c => c.Reversed());
                    }

                    loops.Add(new AcisLoop(curves, loop.IsHole));
                }

                AcisVec normal = AcisCurve.Turned(transform, face.Normal).Unit;
                faces.Add(new AcisFace(AcisCurve.Moved(transform, face.Origin), normal, loops));
            }

            return new AcisBody(faces);
        }

        /// <summary>Whether a transformation that scales alike in every direction turns the space over (a mirror).</summary>
        /// <exception cref="NotSupportedException">Thrown when the transformation scales more one way than another, or shears.</exception>
        internal static bool Mirrors(GeoTransform3 transform)
        {
            GeoVector3 x = transform.Transform(new GeoVector3(1.0, 0.0, 0.0));
            GeoVector3 y = transform.Transform(new GeoVector3(0.0, 1.0, 0.0));
            GeoVector3 z = transform.Transform(new GeoVector3(0.0, 0.0, 1.0));
            double xx = x.DotProduct(x);

            if (
                !(xx > 0.0)
                || double.IsInfinity(xx)
                || !DxfOcsTransform.IsUniform(x, y)
                || !DxfOcsTransform.IsUniform(y, z)
                || !DxfOcsTransform.IsUniform(x, z)
            )
            {
                throw new NotSupportedException(
                    "A region is moved by a transformation that scales alike in every direction, as AutoCAD moves one: this one scales more one way than another or shears."
                );
            }

            return x.TripleProduct(y, z) < 0.0;
        }

        /// <summary>
        /// Makes the body of one face from the curves of an outer loop and of the holes in it, each a set of edges that join end
        /// to end in any order and direction. An outer loop is turned to run counter-clockwise about the normal of its plane,
        /// which is +Z where the loop lies flat on the XY plane, else the way the loop runs; a hole is turned clockwise.
        /// </summary>
        /// <param name="outer">The edges of the outer loop.</param>
        /// <param name="holes">The edges of each hole.</param>
        /// <param name="tolerance">The distance within which two ends meet and a point lies in the plane.</param>
        /// <param name="checkSimple">Whether to reject self-intersecting loops; false only for faces already validated by <see cref="AcisBoolean"/>.</param>
        /// <param name="plane">
        /// The plane the edges are known to lie in, its origin and normal, as the operands of a boolean give it: taken where the
        /// outer loop's own normal does not hold its edges, as of a sliver far from the origin, whose area is too little beside
        /// its coordinates to say which way it faces.
        /// </param>
        /// <param name="inOrder">
        /// Whether the edges of a loop are given in the order it runs, each starting within the tolerance of where the one before
        /// ends, and are to be taken so: put in order by their ends, two corners within the tolerance are one.
        /// </param>
        /// <exception cref="ArgumentException">Thrown when a loop does not close, has no area, intersects itself, or does not lie in one plane.</exception>
        internal static AcisBody Create(
            IReadOnlyList<AcisCurve> outer,
            IReadOnlyList<IReadOnlyList<AcisCurve>> holes,
            double tolerance,
            bool checkSimple = true,
            KeyValuePair<AcisVec, AcisVec>? plane = null,
            bool inOrder = false
        )
        {
            // A boolean gives its edges in the order the loop runs. With splines they are taken as they are, since a loop that
            // touches itself at a point, as one does where what was taken away touched from inside, cannot be put in order by
            // its ends.
            List<AcisCurve> outerChain =
                !checkSimple && (inOrder || Follow(outer, tolerance))
                    ? outer.ToList()
                    : Chain(outer, tolerance, "The outer loop");
            AcisVec turn = AcisLoop.AreaVector(outerChain);

            if (turn.Length < tolerance * tolerance)
            {
                if (checkSimple && TryPlaneNormal(outerChain, tolerance, out AcisVec zeroNormal))
                {
                    foreach (AcisCurve curve in outerChain)
                    {
                        InPlane(curve, outerChain[0].Start, zeroNormal, tolerance);
                    }

                    CheckSimple(outerChain, zeroNormal, tolerance, "The outer loop", nameof(outer));
                }

                throw new ArgumentException("The outer loop encloses no area.", nameof(outer));
            }

            AcisVec normal = turn.Unit;
            double flat = 1E-9;

            if (Math.Abs(normal.X) < flat && Math.Abs(normal.Y) < flat)
            {
                normal = new AcisVec(0.0, 0.0, 1.0);

                if (turn.Z < 0.0)
                {
                    outerChain = Turned(outerChain);
                }
            }

            AcisVec from = outerChain[0].Start;

            if (
                plane.HasValue
                && !outerChain.Concat(holes.SelectMany(h => h)).All(c => Flat(c, from, normal, tolerance))
            )
            {
                from = plane.Value.Key;
                normal = plane.Value.Value.Dot(normal) < 0.0 ? -plane.Value.Value : plane.Value.Value;
            }

            var loops = new List<AcisLoop>();

            for (int i = 0; i < holes.Count; i++)
            {
                string name = "Hole " + (i + 1).ToString(CultureInfo.InvariantCulture);
                List<AcisCurve> chain =
                    !checkSimple && (inOrder || Follow(holes[i], tolerance))
                        ? holes[i].ToList()
                        : Chain(holes[i], tolerance, name);
                AcisVec holeTurn = AcisLoop.AreaVector(chain);

                if (holeTurn.Length < tolerance * tolerance)
                {
                    if (checkSimple)
                    {
                        foreach (AcisCurve curve in chain)
                        {
                            InPlane(curve, outerChain[0].Start, normal, tolerance);
                        }

                        CheckSimple(chain, normal, tolerance, name, nameof(holes));
                    }

                    throw new ArgumentException(name + " encloses no area.", nameof(holes));
                }

                if (holeTurn.Dot(normal) > 0.0)
                {
                    chain = Turned(chain, true);
                }

                loops.Add(new AcisLoop(chain, true));
            }

            loops.Add(new AcisLoop(outerChain, false));

            foreach (AcisLoop loop in loops)
            {
                foreach (AcisCurve curve in loop.Curves)
                {
                    InPlane(curve, from, normal, tolerance);
                }
            }

            if (checkSimple)
            {
                CheckSimple(outerChain, normal, tolerance, "The outer loop", nameof(outer));

                for (int i = 0; i < holes.Count; i++)
                {
                    CheckSimple(
                        loops[i].Curves,
                        normal,
                        tolerance,
                        "Hole " + (i + 1).ToString(CultureInfo.InvariantCulture),
                        nameof(holes)
                    );
                }

                CheckHoles(loops, normal, tolerance);
            }

            return new AcisBody(new[] { new AcisFace(Centre(outerChain, normal), normal, loops) });
        }

        /// <summary>
        /// Finds the unit normal of a closed loop whose signed area vector vanished (such as a symmetric bowtie), so
        /// coplanarity and self-intersection can still be distinguished from a collinear collapsed loop.
        /// </summary>
        private static bool TryPlaneNormal(IReadOnlyList<AcisCurve> chain, double tolerance, out AcisVec normal)
        {
            foreach (AcisCurve curve in chain)
            {
                if (curve.IsConic)
                {
                    normal = curve.Normal.Unit;
                    return true;
                }
            }

            AcisVec origin = chain[0].Start;
            AcisVec along = default(AcisVec);
            double alongLen = 0.0;

            foreach (AcisCurve curve in chain)
            {
                AcisVec span = curve.End - curve.Start;
                double len = span.Length;

                if (len > alongLen)
                {
                    alongLen = len;
                    along = span;
                    origin = curve.Start;
                }
            }

            if (!(alongLen > tolerance))
            {
                normal = default(AcisVec);
                return false;
            }

            AcisVec best = default(AcisVec);
            double bestLen = tolerance * alongLen;

            foreach (AcisCurve curve in chain)
            {
                foreach (AcisVec point in curve.IsSpline ? PointsOf(curve) : new[] { curve.Start })
                {
                    AcisVec cross = along.Cross(point - origin);
                    double len = cross.Length;

                    if (len > bestLen)
                    {
                        bestLen = len;
                        best = cross;
                    }
                }
            }

            if (!(bestLen > tolerance * alongLen))
            {
                normal = default(AcisVec);
                return false;
            }

            normal = best.Unit;
            return true;
        }

        /// <summary>
        /// Refuses a planar closed loop whose edges cross, touch at a non-shared point, pinch at a non-adjacent vertex, or
        /// overlap, reusing <see cref="Intersection2.IsSimple(GeoPolygon2, Tolerance)"/>,
        /// <see cref="GeoPolygonArc2.IsSimple(Tolerance)"/>, <see cref="ArcChain2"/> and <see cref="Ellipse2"/>.
        /// </summary>
        private static void CheckSimple(
            IReadOnlyList<AcisCurve> chain,
            AcisVec normal,
            double tolerance,
            string what,
            string paramName
        )
        {
            int count = chain.Count;

            foreach (AcisCurve curve in chain)
            {
                // A spline may cross itself, so a loop of one edge is looked at too.
                if (curve.IsSpline)
                {
                    CheckSimpleChords(chain, normal, tolerance, what, paramName);
                    return;
                }
            }

            if (count <= 1)
            {
                return;
            }

            double minLength = double.PositiveInfinity;
            bool allLines = true;
            bool hasEllipse = false;

            for (int i = 0; i < count; i++)
            {
                AcisCurve c = chain[i];
                double len = c.Length;

                if (len < minLength)
                {
                    minLength = len;
                }

                if (!c.IsLine)
                {
                    allLines = false;

                    if (Math.Abs(c.Ratio - 1.0) >= 1E-12 || c.T1 - c.T0 >= 2.0 * Math.PI - 1E-4)
                    {
                        hasEllipse = true;
                    }
                }
            }

            double slack = Math.Max(1E-12, Math.Min(tolerance, minLength * 0.25));
            var checkTol = new Tolerance(slack, Tolerance.Default.EqualVector);
            AcisVec origin = chain[0].Start;
            AcisVec xAxis = ArbitraryX(normal);
            AcisVec yAxis = normal.Cross(xAxis);

            GeoPoint2 To2(AcisVec p)
            {
                AcisVec d = p - origin;
                return new GeoPoint2(d.Dot(xAxis), d.Dot(yAxis));
            }

            AcisVec To3(GeoPoint2 p) => origin + xAxis * p.X + yAxis * p.Y;

            if (allLines)
            {
                if (count == 2)
                {
                    throw new ArgumentException(what + " intersects itself.", paramName);
                }

                var vertices = new GeoPoint2[count];

                for (int i = 0; i < count; i++)
                {
                    vertices[i] = To2(chain[i].Start);
                }

                var polygon = new GeoPolygon2(vertices, default(Tolerance));

                if (!Intersection2.IsSimple(polygon, checkTol))
                {
                    throw new ArgumentException(what + " intersects itself.", paramName);
                }

                return;
            }

            if (!hasEllipse)
            {
                var starts = new GeoPoint2[count];
                var bulges = new double[count];

                for (int i = 0; i < count; i++)
                {
                    AcisCurve c = chain[i];
                    starts[i] = To2(c.Start);
                    bulges[i] = c.IsLine
                        ? 0.0
                        : (c.Normal.Dot(normal) >= 0.0 ? 1.0 : -1.0) * Math.Tan(0.25 * (c.T1 - c.T0));
                }

                if (count == 2)
                {
                    var e0 = new GeoEdge2(starts[0], starts[1], bulges[0]);
                    var e1 = new GeoEdge2(starts[1], starts[0], bulges[1]);

                    if (
                        e0.DistanceTo(e1.GetPointAtParameter(0.5), default(Tolerance)) <= slack
                        || e1.DistanceTo(e0.GetPointAtParameter(0.5), default(Tolerance)) <= slack
                    )
                    {
                        throw new ArgumentException(what + " intersects itself.", paramName);
                    }

                    foreach (GeoPoint2 hit in ArcChain2.Meetings(e0, e1, checkTol))
                    {
                        if (!hit.IsEqualTo(starts[0], checkTol) && !hit.IsEqualTo(starts[1], checkTol))
                        {
                            throw new ArgumentException(what + " intersects itself.", paramName);
                        }
                    }

                    return;
                }

                GeoPolygonArc2 polyArc = GeoPolygonArc2.FromEdges(starts, bulges, default(Tolerance));

                if (!polyArc.IsSimple(checkTol))
                {
                    throw new ArgumentException(what + " intersects itself.", paramName);
                }

                return;
            }

            var edgeStarts = new GeoPoint2[count];
            var edgeEnds = new GeoPoint2[count];
            var edges = new GeoEdge2?[count];
            var ellipses = new GeoEllipse2?[count];

            for (int i = 0; i < count; i++)
            {
                AcisCurve c = chain[i];
                edgeStarts[i] = To2(c.Start);
                edgeEnds[i] = To2(c.End);

                if (c.IsLine)
                {
                    edges[i] = new GeoEdge2(edgeStarts[i], edgeEnds[i], 0.0);
                }
                else if (Math.Abs(c.Ratio - 1.0) < 1E-12 && c.T1 - c.T0 < 2.0 * Math.PI - 1E-4)
                {
                    double bulge = (c.Normal.Dot(normal) >= 0.0 ? 1.0 : -1.0) * Math.Tan(0.25 * (c.T1 - c.T0));
                    edges[i] = new GeoEdge2(edgeStarts[i], edgeEnds[i], bulge);
                }
                else
                {
                    AcisVec major3 = c.Major;
                    double majorR = major3.Length;
                    double minorR = majorR * c.Ratio;

                    if (c.Ratio > 1.0)
                    {
                        major3 = c.Minor;
                        double swap = majorR;
                        majorR = minorR;
                        minorR = swap;
                    }

                    var major2 = new GeoVector2(major3.Dot(xAxis), major3.Dot(yAxis));
                    ellipses[i] = new GeoEllipse2(To2(c.Center), major2, majorR, minorR);
                }
            }

            bool OnCurve(int idx, GeoPoint2 p2)
            {
                if (edges[idx].HasValue)
                {
                    return edges[idx].Value.DistanceTo(p2, default(Tolerance)) <= slack;
                }

                AcisCurve c = chain[idx];
                AcisVec p3 = To3(p2);
                double twoPi = 2.0 * Math.PI;
                double t = c.ParameterOf(p3);
                t += Math.Floor((c.T0 - t) / twoPi) * twoPi;
                double maxR = Math.Max(c.Major.Length, c.Major.Length * c.Ratio);
                double angTol = maxR > 0.0 ? slack / maxR : 1E-9;

                if (t < c.T0 - angTol)
                {
                    t += twoPi;
                }

                if (t < c.T0 - angTol || t > c.T1 + angTol)
                {
                    return false;
                }

                double clamped = Math.Max(c.T0, Math.Min(c.T1, t));
                return c.PointAt(clamped).DistanceTo(p3) <= slack;
            }

            GeoPoint2 Midpoint(int idx) =>
                edges[idx].HasValue
                    ? edges[idx].Value.GetPointAtParameter(0.5)
                    : To2(chain[idx].PointAt(0.5 * (chain[idx].T0 + chain[idx].T1)));

            for (int i = 0; i < count; i++)
            {
                for (int j = i + 1; j < count; j++)
                {
                    bool iThenJ = j == i + 1;
                    bool jThenI = i == 0 && j == count - 1;
                    bool adjacent = iThenJ || jThenI;

                    if (edges[i].HasValue && edges[j].HasValue)
                    {
                        if (adjacent)
                        {
                            if (count == 2)
                            {
                                if (OnCurve(i, Midpoint(j)) || OnCurve(j, Midpoint(i)))
                                {
                                    throw new ArgumentException(what + " intersects itself.", paramName);
                                }

                                foreach (GeoPoint2 hit in ArcChain2.Meetings(edges[i].Value, edges[j].Value, checkTol))
                                {
                                    if (
                                        !hit.IsEqualTo(edgeStarts[0], checkTol)
                                        && !hit.IsEqualTo(edgeStarts[1], checkTol)
                                    )
                                    {
                                        throw new ArgumentException(what + " intersects itself.", paramName);
                                    }
                                }
                            }
                            else
                            {
                                int inc = iThenJ ? i : j;
                                int outg = iThenJ ? j : i;
                                GeoPoint2 shared = edgeEnds[inc];

                                if (OnCurve(inc, edgeEnds[outg]) || OnCurve(outg, edgeStarts[inc]))
                                {
                                    throw new ArgumentException(what + " intersects itself.", paramName);
                                }

                                foreach (
                                    GeoPoint2 hit in ArcChain2.Meetings(edges[inc].Value, edges[outg].Value, checkTol)
                                )
                                {
                                    if (!hit.IsEqualTo(shared, checkTol))
                                    {
                                        throw new ArgumentException(what + " intersects itself.", paramName);
                                    }
                                }
                            }
                        }
                        else if (ArcChain2.Gap(edges[i].Value, edges[j].Value, default(Tolerance)) <= slack)
                        {
                            throw new ArgumentException(what + " intersects itself.", paramName);
                        }

                        continue;
                    }

                    if (
                        ellipses[i].HasValue
                        && ellipses[j].HasValue
                        && (OnCurve(j, Midpoint(i)) || OnCurve(i, Midpoint(j)))
                    )
                    {
                        throw new ArgumentException(what + " intersects itself.", paramName);
                    }

                    GeoPoint2[] hits =
                        ellipses[i].HasValue && ellipses[j].HasValue
                            ? Ellipse2.GetIntersections(ellipses[i].Value, ellipses[j].Value, checkTol)
                        : ellipses[i].HasValue ? Ellipse2.GetIntersections(ellipses[i].Value, edges[j].Value, checkTol)
                        : Ellipse2.GetIntersections(ellipses[j].Value, edges[i].Value, checkTol);

                    if (adjacent)
                    {
                        if (count == 2)
                        {
                            foreach (GeoPoint2 hit in hits)
                            {
                                if (
                                    OnCurve(i, hit)
                                    && OnCurve(j, hit)
                                    && !hit.IsEqualTo(edgeStarts[0], checkTol)
                                    && !hit.IsEqualTo(edgeStarts[1], checkTol)
                                )
                                {
                                    throw new ArgumentException(what + " intersects itself.", paramName);
                                }
                            }
                        }
                        else
                        {
                            int inc = iThenJ ? i : j;
                            int outg = iThenJ ? j : i;
                            GeoPoint2 shared = edgeEnds[inc];

                            if (OnCurve(inc, edgeEnds[outg]) || OnCurve(outg, edgeStarts[inc]))
                            {
                                throw new ArgumentException(what + " intersects itself.", paramName);
                            }

                            foreach (GeoPoint2 hit in hits)
                            {
                                if (OnCurve(i, hit) && OnCurve(j, hit) && !hit.IsEqualTo(shared, checkTol))
                                {
                                    throw new ArgumentException(what + " intersects itself.", paramName);
                                }
                            }
                        }
                    }
                    else
                    {
                        foreach (GeoPoint2 hit in hits)
                        {
                            if (OnCurve(i, hit) && OnCurve(j, hit))
                            {
                                throw new ArgumentException(what + " intersects itself.", paramName);
                            }
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Refuses a loop with a spline that crosses itself, or comes back to within the tolerance of where it has been, as
        /// AutoCAD's REGION refuses a self-intersection and a vertex of degree greater than two. The loop is walked as chords
        /// that stray from it by half the tolerance at most; two chords that cross are a fault, and two that only come near
        /// are one where the loop turns by more than a quarter turn between them, so that a spline that leaves a line or
        /// another spline smoothly is not one.
        /// </summary>
        private static void CheckSimpleChords(
            IReadOnlyList<AcisCurve> chain,
            AcisVec normal,
            double tolerance,
            string what,
            string paramName
        )
        {
            // Each spline by itself on the curve, as DxfSpline.GetSelfIntersections asks, which a loop far smaller than the
            // chords' slack does not pass.
            foreach (AcisCurve curve in chain)
            {
                if (!curve.IsSpline)
                {
                    continue;
                }

                bool meets;

                try
                {
                    meets = DxfSplineSelf.Find(curve.Spline.Nurbs, curve.Spline.Knots, tolerance, any: true).Count > 0;
                }
                catch (InvalidOperationException unfinished)
                {
                    throw new ArgumentException(
                        what
                            + " could not be checked for intersecting itself: a spline of it runs beside itself too often. "
                            + "Break the spline into shorter ones.",
                        paramName,
                        unfinished
                    );
                }

                if (meets)
                {
                    throw new ArgumentException(what + " intersects itself.", paramName);
                }
            }

            AcisVec origin = chain[0].Start;
            AcisVec xAxis = ArbitraryX(normal);
            AcisVec yAxis = normal.Cross(xAxis);
            double minLength = chain.Min(c => c.Length);
            double slack = Math.Max(1E-12, Math.Min(tolerance, minLength * 0.25));
            var points = new List<GeoPoint2>();

            GeoPoint2 To2(AcisVec p)
            {
                AcisVec d = p - origin;
                return new GeoPoint2(d.Dot(xAxis), d.Dot(yAxis));
            }

            // Very large curves are cut fine only where they come near one another.
            List<double>[] coarse = AcisFlat.Adaptive(
                chain,
                c => AcisFlat.Grid(chain[c], 0.5 * slack),
                To2,
                0.5 * slack
            );

            for (int k = 0; k < chain.Count; k++)
            {
                AcisCurve curve = chain[k];
                List<AcisVec> cut =
                    coarse == null || curve.IsLine
                        ? AcisFlat.Points(curve, 0.5 * slack)
                        : coarse[k].ConvertAll(curve.PointAt);

                for (int i = 0; i + 1 < cut.Count; i++)
                {
                    GeoPoint2 at = To2(cut[i]);

                    // A chord far shorter than the tolerance, at two knots close by, says nothing of the shape.
                    if (i == 0 || points.Count == 0 || points[points.Count - 1].DistanceTo(at) > 0.1 * slack)
                    {
                        points.Add(at);
                    }
                }
            }

            int n = points.Count;

            if (n < 3)
            {
                throw new ArgumentException(what + " intersects itself.", paramName);
            }

            // How far the loop has turned at each point, left or right alike, from the first.
            var turned = new double[n + 1];

            for (int i = 1; i <= n; i++)
            {
                GeoVector2 before = points[i - 1].GetVectorTo(points[i % n]);
                GeoVector2 after = points[i % n].GetVectorTo(points[(i + 1) % n]);
                double cross = before.X * after.Y - before.Y * after.X;
                turned[i] = turned[i - 1] + Math.Abs(Math.Atan2(cross, before.X * after.X + before.Y * after.Y));
            }

            // Sorted along the axis the loop is longer in, so that few pairs overlap.
            bool alongX = points.Max(p => p.X) - points.Min(p => p.X) >= points.Max(p => p.Y) - points.Min(p => p.Y);
            double Low(int i) =>
                alongX ? Math.Min(points[i].X, points[(i + 1) % n].X) : Math.Min(points[i].Y, points[(i + 1) % n].Y);
            double High(int i) =>
                alongX ? Math.Max(points[i].X, points[(i + 1) % n].X) : Math.Max(points[i].Y, points[(i + 1) % n].Y);
            int[] order = Enumerable.Range(0, n).OrderBy(Low).ThenBy(i => i).ToArray();

            for (int a = 0; a < n; a++)
            {
                int i = order[a];
                double reach = High(i) + slack;

                for (int b = a + 1; b < n && Low(order[b]) <= reach; b++)
                {
                    int first = Math.Min(i, order[b]);
                    int second = Math.Max(i, order[b]);

                    if (second - first == 1 || second - first == n - 1)
                    {
                        continue;
                    }

                    var one = new GeoEdge2(points[first], points[(first + 1) % n], 0.0);
                    var other = new GeoEdge2(points[second], points[(second + 1) % n], 0.0);

                    if (ArcChain2.Gap(one, other, default(Tolerance)) > slack)
                    {
                        continue;
                    }

                    // The turning between the two, the shorter way round the loop.
                    double between = turned[second] - turned[first];
                    between = Math.Min(between, turned[n] - between);

                    if (between > 0.5 * Math.PI)
                    {
                        throw new ArgumentException(
                            what + " intersects itself, or turns back on itself at a cusp.",
                            paramName
                        );
                    }
                }
            }
        }

        // The points a curve is known by where its plane is looked for: its ends, and a spline's control points.
        private static IEnumerable<AcisVec> PointsOf(AcisCurve curve)
        {
            yield return curve.Start;
            yield return curve.End;

            if (curve.IsSpline)
            {
                foreach (GeoPoint3 point in curve.Spline.Points)
                {
                    yield return new AcisVec(point.X, point.Y, point.Z);
                }
            }
        }

        private static bool Flat(AcisCurve curve, AcisVec origin, AcisVec normal, double tolerance)
        {
            bool flat =
                Math.Abs((curve.Start - origin).Dot(normal)) <= tolerance
                && Math.Abs((curve.End - origin).Dot(normal)) <= tolerance;

            if (curve.IsConic)
            {
                flat =
                    flat
                    && Math.Abs((curve.Center - origin).Dot(normal)) <= tolerance
                    && curve.Normal.Cross(normal).Length <= 1E-6;
            }
            else if (curve.IsSpline)
            {
                flat = flat && PointsOf(curve).All(p => Math.Abs((p - origin).Dot(normal)) <= tolerance);
            }

            return flat;
        }

        private static void InPlane(AcisCurve curve, AcisVec origin, AcisVec normal, double tolerance)
        {
            if (!Flat(curve, origin, normal, tolerance))
            {
                throw new ArgumentException("The loops do not lie in one plane.");
            }
        }

        /// <summary>
        /// A loop run the other way: its edges in the opposite order, each turned over. A hole is run so from the edge it began
        /// with, as AutoCAD turns the loop of a region it cuts out: the first edge turned over stays first.
        /// </summary>
        private static List<AcisCurve> Turned(List<AcisCurve> chain, bool keepFirst = false)
        {
            var turned = new List<AcisCurve>(chain.Count);

            if (keepFirst)
            {
                turned.Add(chain[0].Reversed());
            }

            for (int i = chain.Count - 1; i >= (keepFirst ? 1 : 0); i--)
            {
                turned.Add(chain[i].Reversed());
            }

            return turned;
        }

        /// <summary>A point of the plane near the middle of a loop: the bounding box midpoint of its ends (or centre for a whole ellipse), projected onto the plane.</summary>
        private static AcisVec Centre(IReadOnlyList<AcisCurve> chain, AcisVec normal)
        {
            var points = new List<AcisVec>();

            foreach (AcisCurve curve in chain)
            {
                if (curve.IsSpline)
                {
                    points.AddRange(PointsOf(curve));
                }
                else
                {
                    points.Add(curve.IsFull ? curve.Center : curve.Start);
                }
            }

            var mid = new AcisVec(
                (points.Min(p => p.X) + points.Max(p => p.X)) * 0.5,
                (points.Min(p => p.Y) + points.Max(p => p.Y)) * 0.5,
                (points.Min(p => p.Z) + points.Max(p => p.Z)) * 0.5
            );
            return mid - normal * (mid - points[0]).Dot(normal);
        }

        /// <summary>
        /// Orders edges into one closed loop: from the first, each next edge is the one that starts (or, turned over, ends) where
        /// the last stopped, until the loop returns to its first point. A whole ellipse is a loop of itself.
        /// </summary>
        // Whether a loop with a spline has each edge start where the one before it ends, round the loop.
        private static bool Follow(IReadOnlyList<AcisCurve> curves, double tolerance)
        {
            if (!curves.Any(c => c.IsSpline))
            {
                return false;
            }

            for (int i = 0; i < curves.Count; i++)
            {
                if (curves[i].End.DistanceTo(curves[(i + 1) % curves.Count].Start) > tolerance)
                {
                    return false;
                }
            }

            return curves.Count > 0;
        }

        private static List<AcisCurve> Chain(IReadOnlyList<AcisCurve> curves, double tolerance, string what)
        {
            if (curves == null || curves.Count == 0)
            {
                throw new ArgumentException(what + " has no edges.");
            }

            var left = new List<AcisCurve>(curves);
            var chain = new List<AcisCurve> { left[0] };
            left.RemoveAt(0);

            if (chain[0].IsFull)
            {
                if (left.Count > 0)
                {
                    throw new ArgumentException(what + " has a whole ellipse and other edges: it closes with itself.");
                }

                return chain;
            }

            int nearFullIndex = -1;

            while (true)
            {
                AcisVec at = chain[chain.Count - 1].End;
                bool singleLine = chain.Count == 1 && chain[0].IsLine && left.Count > 0;
                bool nearFullStart = chain.Count == 1 && !chain[0].IsLine && left.Count > 0;
                bool nearFullEnd = left.Exists(c => !c.IsLine && c.Start.DistanceTo(c.End) <= tolerance);
                bool nearFullArc = nearFullStart || nearFullEnd;

                if (!singleLine && !nearFullArc && at.DistanceTo(chain[0].Start) <= tolerance)
                {
                    break;
                }

                if (nearFullStart && at.DistanceTo(chain[0].Start) <= tolerance && nearFullIndex < 0)
                {
                    nearFullIndex = 0;
                }

                int next = left.FindIndex(c => !c.IsFull && c.Start.DistanceTo(at) <= tolerance);
                bool turned = false;

                if (next < 0)
                {
                    next = left.FindIndex(c => !c.IsFull && c.End.DistanceTo(at) <= tolerance);
                    turned = true;
                }
                else if (!left[next].IsLine && left[next].Start.DistanceTo(left[next].End) <= tolerance)
                {
                    double ds = left[next].Start.DistanceTo(at);
                    double de = left[next].End.DistanceTo(at);

                    if (de <= tolerance && de < ds)
                    {
                        turned = true;
                    }
                }

                if (next < 0)
                {
                    if (at.DistanceTo(chain[0].Start) <= tolerance)
                    {
                        break;
                    }

                    throw new ArgumentException(
                        what
                            + " does not close: no edge leaves "
                            + at.X.ToString(CultureInfo.InvariantCulture)
                            + ", "
                            + at.Y.ToString(CultureInfo.InvariantCulture)
                            + "."
                    );
                }

                AcisCurve added = turned ? left[next].Reversed() : left[next];
                chain.Add(added);

                if (!added.IsLine && added.Start.DistanceTo(added.End) <= tolerance && nearFullIndex < 0)
                {
                    nearFullIndex = chain.Count - 1;
                }

                left.RemoveAt(next);
            }

            if (left.Count > 0)
            {
                throw new ArgumentException(what + " has edges left over after it closes.");
            }

            if (nearFullIndex >= 0 && nearFullIndex < chain.Count && chain.Count > 1)
            {
                // A single near-full arc whose ends lie within tolerance may only be chained with other edges when
                // those edges actually bridge its two distinct endpoints, not when they form a second closed lobe
                // touching at one vertex (a figure-8, which AutoCAD's REGION extracts as two separate loops).
                AcisCurve arc = chain[nearFullIndex];
                AcisCurve after = chain[(nearFullIndex + 1) % chain.Count];
                AcisCurve before = chain[(nearFullIndex + chain.Count - 1) % chain.Count];
                double gap = arc.Start.DistanceTo(arc.End);
                double join = arc.End.DistanceTo(after.Start) + before.End.DistanceTo(arc.Start);

                // The 0.5 cut-off is deliberate: a second closed lobe touching at one point satisfies join >= gap by
                // the triangle inequality, whereas a chain bridging the arc's two distinct ends has join << gap.
                if (!(join < 0.5 * gap))
                {
                    throw new ArgumentException(what + " has edges left over after it closes.");
                }
            }

            return chain;
        }

        /// <summary>
        /// The records of the body as AutoCAD writes a region: a header (from R2004), the body, and for each face a lump and a
        /// shell of its own (AutoCAD keeps two separate faces, as the two pieces of a union of regions far apart, each in a lump)
        /// holding the face on its plane, and for each loop its coedges, their edges and curves, and the vertices and points,
        /// numbered as ASM numbers them.
        /// </summary>
        /// <summary>The records of the data of no body, as AutoCAD 2021 keeps an empty region: its header's alone.</summary>
        internal static List<AcisRecord> NoRecords(AcisFormat format)
        {
            var roots = new List<AcisRecord>();

            if (format.History)
            {
                roots.Add(Header());
            }

            return AcisWriter.Number(roots);
        }

        private static AcisRecord Header() => new AcisRecord("asmheader").Pointer(null).Whole(-1).Text("226.0.0.65535");

        internal List<AcisRecord> Records(AcisFormat format)
        {
            var roots = new List<AcisRecord>();

            if (format.History)
            {
                roots.Add(Header());
            }

            AcisRecord body = Start("body", format);
            var lumps = Faces.Select(f => Start("lump", format)).ToList();
            var shells = Faces.Select(f => Start("shell", format)).ToList();
            roots.Add(body);
            body.Pointer(lumps[0]).Pointer(null).Pointer(null);

            var chained = new List<EdgeEnds>();

            for (int f = 0; f < Faces.Count; f++)
            {
                AcisFace face = Faces[f];
                AcisRecord lump = lumps[f];
                AcisRecord shell = shells[f];
                AcisRecord faceRecord = Start("face", format);
                AcisRecord surface = Start("plane-surface", format);
                lump.Pointer(f + 1 < lumps.Count ? lumps[f + 1] : null).Pointer(shell).Pointer(body);
                shell.Pointer(null).Pointer(null).Pointer(faceRecord).Pointer(null).Pointer(lump);

                var loopRecords = face.Loops.Select(l => Start("loop", format)).ToList();
                faceRecord
                    .Pointer(null)
                    .Pointer(loopRecords[0])
                    .Pointer(shell)
                    .Pointer(null)
                    .Pointer(surface)
                    .Flag(false, "forward", "reversed")
                    .Flag(true, "single", "double")
                    .Flag(false, "out", "in");
                AcisVec x = ArbitraryX(face.Normal);
                surface
                    .Position(face.Origin)
                    .Direction(face.Normal)
                    .Direction(x)
                    .Flag(false, "forward_v", "reverse_v")
                    .Bound(null)
                    .Bound(null)
                    .Bound(null)
                    .Bound(null);

                for (int l = 0; l < face.Loops.Count; l++)
                {
                    IReadOnlyList<AcisCurve> curves = face.Loops[l].Curves;
                    int n = curves.Count;
                    var coedges = new List<AcisRecord>();
                    var edgeRecords = new List<AcisRecord>();
                    var vertexRecords = new List<AcisRecord>();
                    var loopEnds = new List<EdgeEnds>();

                    for (int i = 0; i < n; i++)
                    {
                        coedges.Add(Start("coedge", format));
                        edgeRecords.Add(Start("edge", format));
                        vertexRecords.Add(Start("vertex", format));
                    }

                    loopRecords[l]
                        .Pointer(l + 1 < loopRecords.Count ? loopRecords[l + 1] : null)
                        .Pointer(coedges[0])
                        .Pointer(faceRecord);

                    for (int i = 0; i < n; i++)
                    {
                        AcisCurve curve = curves[i];
                        AcisRecord coedge = coedges[i];
                        AcisRecord edge = edgeRecords[i];
                        // A spline the loop runs against keeps the direction of its edge: the coedge is reversed, the edge and
                        // its curve run from the next vertex to this one.
                        bool against = curve.IsSpline && curve.AgainstEdge;
                        AcisCurve along = against ? curve.Reversed() : curve;
                        AcisRecord first = vertexRecords[against ? (i + 1) % n : i];
                        AcisRecord last = vertexRecords[against ? i : (i + 1) % n];
                        coedge
                            .Pointer(coedges[(i + 1) % n])
                            .Pointer(coedges[(i + n - 1) % n])
                            .Pointer(null)
                            .Pointer(edge)
                            .Flag(against, "forward", "reversed")
                            .Pointer(loopRecords[l]);

                        if (format.CoedgeNumber)
                        {
                            coedge.Whole(0);
                        }

                        coedge.Pointer(null);
                        edge.Pointer(first);

                        // AutoCAD runs the line of a hole's edge from minus its length up to nought, its origin at the edge's end.
                        bool backwards = curve.IsLine && face.Loops[l].IsHole;
                        double length = curve.IsLine ? curve.Start.DistanceTo(curve.End) : 0.0;

                        if (format.History)
                        {
                            edge.Real(
                                curve.IsLine
                                    ? backwards
                                        ? -length
                                        : 0.0
                                    : along.T0
                            );
                        }

                        edge.Pointer(last);

                        if (format.History)
                        {
                            edge.Real(
                                curve.IsLine
                                    ? backwards
                                        ? 0.0
                                        : length
                                    : along.T1
                            );
                        }

                        AcisRecord geometry = Start(
                            curve.IsLine ? "straight-curve"
                                : curve.IsSpline ? "intcurve-curve"
                                : "ellipse-curve",
                            format
                        );
                        edge.Pointer(coedge).Pointer(geometry).Flag(false, "forward", "reversed");

                        if (format.History)
                        {
                            edge.Text("unknown");
                        }

                        if (curve.IsSpline)
                        {
                            geometry.Flag(false, "forward", "reversed").Raw(SplineText(along)).Bound(null).Bound(null);
                        }
                        else if (curve.IsLine)
                        {
                            geometry
                                .Position(backwards ? curve.End : curve.Start)
                                .Direction((curve.End - curve.Start).Unit)
                                .Bound(backwards ? -length : 0.0)
                                .Bound(backwards ? 0.0 : length);
                        }
                        else
                        {
                            geometry
                                .Position(curve.Center)
                                .Direction(curve.Normal)
                                .Direction(curve.Major)
                                .Real(curve.Ratio);

                            if (curve.IsFull)
                            {
                                geometry.Bound(null).Bound(null);
                            }
                            else
                            {
                                geometry.Bound(curve.T0).Bound(curve.T1);
                            }
                        }
                    }

                    // The vertex that opens an edge points at that edge for now; the number it carries is set once they are numbered.
                    for (int i = 0; i < n; i++)
                    {
                        AcisRecord vertex = vertexRecords[i];
                        vertex.Pointer(edgeRecords[i]);

                        if (format.VertexNumber)
                        {
                            vertex.Whole(0);
                        }

                        AcisRecord point = Start("point", format);
                        vertex.Pointer(point);
                        point.Position(curves[i].Start);
                        bool against = curves[i].IsSpline && curves[i].AgainstEdge;
                        loopEnds.Add(
                            new EdgeEnds(
                                edgeRecords[i],
                                vertexRecords[against ? (i + 1) % n : i],
                                vertexRecords[against ? i : (i + 1) % n],
                                face.Loops[l].IsHole
                            )
                        );
                    }

                    // A hole claims its vertices in the order of the loop it was turned from: the first edge, then the others from
                    // the last back, each from its end.
                    if (face.Loops[l].IsHole)
                    {
                        chained.Add(loopEnds[0]);

                        for (int i = n - 1; i >= 1; i--)
                        {
                            chained.Add(loopEnds[i]);
                        }
                    }
                    else
                    {
                        chained.AddRange(loopEnds);
                    }
                }
            }

            // A vertex belongs to the first edge, along the loops, that starts or ends at it, as AutoCAD sets them: the edge it
            // points at, and from R2007 a number, 0 for the start of that edge and 1 for the end. A whole circle or ellipse
            // starts and ends at its one vertex: 2 for the outer loop, as AutoCAD writes it, and 0 for a hole.
            var owned = new HashSet<AcisRecord>();
            int slot = format.History ? 3 : 1;

            foreach (EdgeEnds ends in chained)
            {
                foreach (
                    AcisRecord vertex in (
                        ends.Hole ? new[] { ends.Last, ends.First } : new[] { ends.First, ends.Last }
                    ).Distinct()
                )
                {
                    if (!owned.Add(vertex))
                    {
                        continue;
                    }

                    vertex.Fields[slot] = new AcisField('p', ends.Edge, 0, 0.0, default(AcisVec), null, null, null);

                    if (format.VertexNumber)
                    {
                        int number =
                            ends.First == ends.Last ? (ends.Hole ? 0 : 2)
                            : vertex == ends.First ? 0
                            : 1;
                        vertex.Fields[slot + 1] = new AcisField(
                            'i',
                            null,
                            number,
                            0.0,
                            default(AcisVec),
                            null,
                            null,
                            null
                        );
                    }
                }
            }

            return AcisWriter.Number(roots);
        }

        /// <summary>
        /// The data of an intcurve of a spline as AutoCAD 2021 writes it for an exact curve, one line of words: the curve, no
        /// surfaces and no parameter curves, then where its first, second and third derivatives jump, the knots of the degree's
        /// multiplicity down to two less.
        /// </summary>
        private static string SplineText(AcisCurve curve)
        {
            AcisSpline spline = curve.Spline;
            int degree = spline.Degree;
            var distinct = new List<double>();
            var times = new List<int>();

            foreach (double knot in spline.Knots)
            {
                if (distinct.Count > 0 && distinct[distinct.Count - 1] == knot)
                {
                    times[times.Count - 1]++;
                }
                else
                {
                    distinct.Add(knot);
                    times.Add(1);
                }
            }

            var words = new List<string> { "{", "exact_int_cur", "22600", "full" };
            words.Add(spline.Weights == null ? "nubs" : "nurbs");
            words.Add(Words(degree));
            words.Add(
                curve.Closure == 2 ? "periodic"
                : curve.Closure == 1 ? "closed"
                : "open"
            );
            words.Add(Words(distinct.Count));

            for (int i = 0; i < distinct.Count; i++)
            {
                words.Add(DwgSat.Number(distinct[i]));

                // ACIS keeps the knot of an end once less than the spline has it.
                words.Add(Words(i == 0 || i == distinct.Count - 1 ? times[i] - 1 : times[i]));
            }

            for (int i = 0; i < spline.Points.Count; i++)
            {
                words.Add(DwgSat.Number(spline.Points[i].X));
                words.Add(DwgSat.Number(spline.Points[i].Y));
                words.Add(DwgSat.Number(spline.Points[i].Z));

                if (spline.Weights != null)
                {
                    words.Add(DwgSat.Number(spline.Weights[i]));
                }
            }

            words.Add("0 null_surface null_surface nullbs nullbs I I");

            for (int order = 1; order <= 3; order++)
            {
                var jumps = new List<string>();

                for (int i = 1; i + 1 < distinct.Count; i++)
                {
                    if (degree + 1 - times[i] == order)
                    {
                        jumps.Add(DwgSat.Number(distinct[i]));
                    }
                }

                words.Add(Words(jumps.Count));
                words.AddRange(jumps);
            }

            words.Add("0 F 1 F 0 UNEXTENDED UNEXTENDED }");
            return string.Join(" ", words);

            string Words(int value) => value.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>The two vertices of an edge, in the order the loops run, and whether its loop is a hole.</summary>
        private sealed class EdgeEnds
        {
            internal EdgeEnds(AcisRecord edge, AcisRecord first, AcisRecord last, bool hole)
            {
                Edge = edge;
                First = first;
                Last = last;
                Hole = hole;
            }

            internal AcisRecord Edge { get; }

            internal AcisRecord First { get; }

            internal AcisRecord Last { get; }

            internal bool Hole { get; }
        }

        /// <summary>A record with the fields every record opens with: its attribute pointer, and from R2004 its history number and pointer.</summary>
        internal static AcisRecord Start(string name, AcisFormat format)
        {
            var record = new AcisRecord(name);
            record.Pointer(null);

            if (format.History)
            {
                record.Whole(-1).Pointer(null);
            }

            return record;
        }

        /// <summary>The x axis of the plane of a normal as AutoCAD's arbitrary axis algorithm gives it: Y x N, or Z x N where the normal is not within 1/64 of the Z axis.</summary>
        internal static AcisVec ArbitraryX(AcisVec normal)
        {
            AcisVec axis =
                Math.Abs(normal.X) < 1.0 / 64.0 && Math.Abs(normal.Y) < 1.0 / 64.0
                    ? new AcisVec(0.0, 1.0, 0.0).Cross(normal)
                    : new AcisVec(0.0, 0.0, 1.0).Cross(normal);
            return axis.Unit;
        }
    }
}
