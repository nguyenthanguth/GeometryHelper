using System;
using System.Collections.Generic;
using System.Globalization;
using GeometryHelper.Core;
using GeometryHelper.Enums;

namespace GeometryHelper.Geometry
{
    /// <summary>
    /// A closed loop whose edges may be arcs: vertices with a bulge against each of them, the last one
    /// joining back to the first.
    /// <para>
    /// It is the arc-carrying counterpart of <see cref="GeoPolygon2"/>, and the same division holds as
    /// between <see cref="GeoPolylineArc2"/> and <see cref="GeoPolyline2"/>: this type says the shape may
    /// curve, and <see cref="Flatten()"/> is the one place where curves become chords.
    /// </para>
    /// </summary>
    public sealed partial class GeoPolygonArc2 : IEquatable<GeoPolygonArc2>
    {
        private readonly GeoPoint2[] _vertices;
        private readonly double[] _bulges;

        /// <summary>
        /// Gets the vertices of the loop, in order.
        /// </summary>
        public IReadOnlyList<GeoPoint2> Vertices => _vertices;

        /// <summary>
        /// Gets the bulge of each edge: the one at an index belongs to the edge leaving that vertex, and the
        /// last belongs to the edge closing the loop.
        /// </summary>
        public IReadOnlyList<double> Bulges => _bulges;

        /// <summary>
        /// Initializes a loop of straight edges.
        /// </summary>
        /// <param name="vertices">The vertices, in order; at least three distinct ones.</param>
        /// <exception cref="ArgumentNullException">Thrown when the vertices are null.</exception>
        /// <exception cref="ArgumentException">Thrown when fewer than three distinct vertices are given.</exception>
        public GeoPolygonArc2(IEnumerable<GeoPoint2> vertices)
            : this(vertices, null) { }

        /// <summary>
        /// Initializes a loop whose edges may be arcs.
        /// </summary>
        /// <param name="vertices">The vertices, in order; at least three distinct ones.</param>
        /// <param name="bulges">The bulge of the edge leaving each vertex; null or short means the rest are straight.</param>
        /// <remarks>
        /// A vertex within the global point tolerance of the one kept before it is dropped, and so is the edge
        /// between the two, which has no length; the edge running on from the dropped vertex keeps its own bulge. The
        /// square (0, 0), (10, 0), (10.0004, 0), (20, 0), (20, 20), (0, 20) with bulges 0, 0, 1, 0, 0, 0 has five
        /// corners, and a half circle from (10, 0) to (20, 0) below its bottom. A last vertex repeating the first says
        /// nothing the loop does not already say and is dropped too, but its bulge is kept for the closing edge: the
        /// edge coming into it keeps its own bulge when it curves, and takes the repeated vertex's when it is straight.
        /// The loop (0, 0), (100, 0), (100, 100), (0, 0) with bulges 0, 0, 0, 0.25 is three corners whose closing edge,
        /// from (100, 100) back to the origin, bulges 0.25.
        /// </remarks>
        /// <exception cref="ArgumentNullException">Thrown when the vertices are null.</exception>
        /// <exception cref="ArgumentException">Thrown when fewer than three distinct vertices are given.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when a bulge is not a finite number.</exception>
        public GeoPolygonArc2(IEnumerable<GeoPoint2> vertices, IEnumerable<double> bulges)
            : this(vertices, bulges, true, Tolerance.Global) { }

        /// <summary>
        /// Initializes a loop whose edges may be arcs, saying what a last vertex repeating the first does to the
        /// closing edge, and how near two vertices are to be the same.
        /// </summary>
        /// <param name="vertices">The vertices, in order; at least three distinct ones.</param>
        /// <param name="bulges">The bulge of the edge leaving each vertex; null or short means the rest are straight.</param>
        /// <param name="repeatBendsClosingEdge">true to give a straight closing edge the bulge on the repeated vertex, as the public constructor does; false to let it keep its own.</param>
        /// <param name="tolerance">The tolerance whose point threshold says when a vertex is in the same place as the one before it.</param>
        private GeoPolygonArc2(
            IEnumerable<GeoPoint2> vertices,
            IEnumerable<double> bulges,
            bool repeatBendsClosingEdge,
            Tolerance tolerance
        )
        {
            if (vertices == null)
                throw new ArgumentNullException(nameof(vertices));

            var kept = new List<GeoPoint2>();
            var keptBulges = new List<double>();
            var given = bulges == null ? new List<double>() : new List<double>(bulges);

            int index = 0;

            foreach (GeoPoint2 vertex in vertices)
            {
                double bulge = index < given.Count ? given[index] : 0.0;
                index++;

                // The edge between two vertices in the same place has no length and goes with the later vertex;
                // the vertex kept takes the bulge of the edge running on from the one dropped.
                if (kept.Count > 0 && kept[kept.Count - 1].IsEqualTo(vertex, tolerance))
                {
                    keptBulges[keptBulges.Count - 1] = bulge;
                    continue;
                }

                kept.Add(vertex);
                keptBulges.Add(bulge);
            }

            // A loop closes itself, so a repeated first vertex at the end says nothing the loop does not
            // already say. Its bulge, though, belongs to the closing edge.
            while (kept.Count > 1 && kept[kept.Count - 1].IsEqualTo(kept[0], tolerance))
            {
                if (repeatBendsClosingEdge)
                {
                    keptBulges[kept.Count - 2] =
                        keptBulges[kept.Count - 2] != 0.0 ? keptBulges[kept.Count - 2] : keptBulges[kept.Count - 1];
                }

                kept.RemoveAt(kept.Count - 1);
                keptBulges.RemoveAt(keptBulges.Count - 1);
            }

            if (kept.Count < 3)
            {
                throw new ArgumentException("A loop needs at least 3 distinct vertices.", nameof(vertices));
            }

            for (int i = 0; i < keptBulges.Count; i++)
            {
                Guard.Finite(keptBulges[i], nameof(bulges), "A bulge must be a number.");
            }

            _vertices = kept.ToArray();
            _bulges = keptBulges.ToArray();
        }

        /// <summary>
        /// Builds a loop from the start and bulge of each of its edges, in order, the last one closing it, an edge going
        /// only where it starts within a given tolerance of the start kept before it.
        /// </summary>
        /// <param name="starts">Where each edge starts.</param>
        /// <param name="bulges">The bulge of each edge.</param>
        /// <param name="tolerance">The tolerance whose point threshold says when an edge is too short to keep.</param>
        /// <returns>The loop.</returns>
        /// <remarks>
        /// Every bulge here is its own edge's, so an edge too short to keep goes with its bulge, the last one as
        /// well: a last edge starting within the tolerance of the first vanishes, and the edge coming into it closes the
        /// loop with its own bulge. The public constructor reads a repeated first vertex as a drawing does instead: a
        /// fillet of radius 0.0005 at the first corner of a rectangle 100 by 50 would turn the straight side before it
        /// into an arc of radius 35.
        /// <para>
        /// For edges already kept within a tolerance of their own, as a loop in space laying itself out in its plane: at a
        /// tolerance of nought, only an edge whose ends land on the very same point goes, so the side 0.0006 long of the loop
        /// (0, 0), (10, 0), (10, 0.0006), (0, 10) stays, where the global tolerance of a thousandth would drop it.
        /// </para>
        /// </remarks>
        /// <exception cref="ArgumentException">Thrown when fewer than three distinct starts are given.</exception>
        internal static GeoPolygonArc2 FromEdges(
            IEnumerable<GeoPoint2> starts,
            IEnumerable<double> bulges,
            Tolerance tolerance
        ) => new GeoPolygonArc2(starts, bulges, false, tolerance);

        /// <summary>
        /// Gives a loop of vertices already apart, three or more, and the bulge of each edge, checking nothing.
        /// </summary>
        /// <remarks>
        /// For a reader that has cleaned the vertices within a tolerance of its own: the public constructor would clean
        /// them again within the global one. The arrays are kept, not copied.
        /// </remarks>
        internal static GeoPolygonArc2 FromValidated(GeoPoint2[] vertices, double[] bulges) =>
            new GeoPolygonArc2(vertices, bulges, trusted: true);

        /// <summary>
        /// Builds a loop from the start and bulge of each of its edges as <see cref="FromEdges"/> does, for starts held in
        /// arrays: the arrays are kept where no start stands within the tolerance of the one before it, the last of the first,
        /// which is where the constructor would keep every start and copy them all.
        /// </summary>
        internal static GeoPolygonArc2 FromEdgesOf(GeoPoint2[] starts, double[] bulges, Tolerance tolerance)
        {
            bool apart = starts.Length >= 3 && bulges.Length == starts.Length;

            for (int i = 1; i < starts.Length && apart; i++)
            {
                apart = !starts[i - 1].IsEqualTo(starts[i], tolerance);
            }

            if (apart && !starts[starts.Length - 1].IsEqualTo(starts[0], tolerance))
            {
                return new GeoPolygonArc2(starts, bulges, trusted: true);
            }

            return FromEdges(starts, bulges, tolerance);
        }

        private GeoPolygonArc2(GeoPoint2[] vertices, double[] bulges, bool trusted)
        {
            _vertices = vertices;
            _bulges = bulges;
        }

        /// <summary>
        /// Builds a loop from the start and bulge of each of its edges, every edge of any length kept, unless fewer than
        /// three of the starts stand apart within a tolerance.
        /// </summary>
        /// <param name="starts">Where each edge starts.</param>
        /// <param name="bulges">The bulge of each edge.</param>
        /// <param name="tolerance">The tolerance whose point threshold says when two starts are one corner.</param>
        /// <param name="loop">The loop, when the method returns true.</param>
        /// <returns>true when the starts hold three corners apart within the tolerance; otherwise, false.</returns>
        /// <remarks>
        /// For edges already cleaned within the tolerance, as a fillet or an offset leaves them: a fillet keeps an arc
        /// however small, and the loop keeps it too, as a chain does. Only an edge whose ends land on the very same point
        /// goes. The rectangle 100 by 50 filleted at radius 0.0005 at a millionth keeps its four arcs, where building within
        /// the global tolerance of a thousandth dropped them and left four corners 0.0625 square units short.
        /// </remarks>
        internal static bool TryFromEdges(
            IReadOnlyList<GeoPoint2> starts,
            IReadOnlyList<double> bulges,
            Tolerance tolerance,
            out GeoPolygonArc2 loop
        )
        {
            loop = null;

            if (!HoldsThreeCorners(starts, tolerance))
            {
                return false;
            }

            loop = FromEdges(starts, bulges, default(Tolerance));
            return true;
        }

        /// <summary>
        /// Determines whether at least three starts are left once those the constructor would drop within a tolerance are
        /// gone.
        /// </summary>
        private static bool HoldsThreeCorners(IReadOnlyList<GeoPoint2> starts, Tolerance tolerance)
        {
            // Three kept, the third apart from the first, stay three: the starts at the end that go are those in the same
            // place as the first, and the third is not. Most loops say so within their first few starts.
            int second = -1;

            for (int i = 1; i < starts.Count; i++)
            {
                if (second < 0)
                {
                    if (!starts[i].IsEqualTo(starts[0], tolerance))
                    {
                        second = i;
                    }
                }
                else if (!starts[i].IsEqualTo(starts[second], tolerance))
                {
                    if (!starts[i].IsEqualTo(starts[0], tolerance))
                    {
                        return true;
                    }

                    break;
                }
            }

            // Counted the way the constructor keeps them: a start in the same place as the one kept before it
            // goes, and so do starts at the end in the same place as the first.
            var kept = new List<GeoPoint2>(starts.Count);

            foreach (GeoPoint2 start in starts)
            {
                if (kept.Count == 0 || !kept[kept.Count - 1].IsEqualTo(start, tolerance))
                {
                    kept.Add(start);
                }
            }

            while (kept.Count > 1 && kept[kept.Count - 1].IsEqualTo(kept[0], tolerance))
            {
                kept.RemoveAt(kept.Count - 1);
            }

            return kept.Count >= 3;
        }

        /// <summary>
        /// Initializes a loop from a straight polygon, with no bulges.
        /// </summary>
        /// <param name="polygon">The straight polygon to widen.</param>
        /// <exception cref="ArgumentNullException">Thrown when the polygon is null.</exception>
        public GeoPolygonArc2(GeoPolygon2 polygon)
            : this(
                (polygon ?? throw new ArgumentNullException(nameof(polygon))).Vertices,
                null,
                false,
                default(Tolerance)
            ) { }

        /// <summary>
        /// Gets the vertex at an index.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the index is outside the loop.</exception>
        public GeoPoint2 this[int index]
        {
            get
            {
                if (index < 0 || index >= _vertices.Length)
                {
                    throw new ArgumentOutOfRangeException(nameof(index));
                }

                return _vertices[index];
            }
        }

        /// <summary>
        /// Gets the number of vertices of the loop.
        /// </summary>
        public int VertexCount => _vertices.Length;

        /// <summary>
        /// Gets the number of edges of the loop, the same as its vertices because it closes.
        /// </summary>
        public int EdgeCount => _vertices.Length;

        /// <summary>
        /// Gets a value indicating whether any edge of the loop is an arc, as <see cref="GeoEdge2.IsArc"/> reads it: an edge
        /// that bows less than the centre of its arc can be placed to is its chord, and no arc.
        /// </summary>
        public bool HasArcs
        {
            get
            {
                for (int i = 0; i < EdgeCount; i++)
                {
                    if (_bulges[i] != 0.0 && GetEdgeAt(i).IsArc)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        /// <summary>
        /// Gets the length round the loop, measured along its arcs rather than across them.
        /// </summary>
        public double Length
        {
            get
            {
                double total = 0.0;

                for (int i = 0; i < EdgeCount; i++)
                {
                    total += GetEdgeAt(i).Length;
                }

                return total;
            }
        }

        /// <summary>
        /// Gets the signed area the loop encloses, positive when its vertices run counter-clockwise.
        /// </summary>
        /// <remarks>
        /// The answer is exact rather than an approximation of the arcs: it is the area of the straight
        /// loop through the vertices, with the piece each arc adds beyond its chord counted in, positive
        /// where the arc bulges to the left of that chord and negative where it bulges to the right.
        /// </remarks>
        public double SignedArea => SignedAreaOf(_vertices, _vertices.Length, _bulges);

        /// <summary>
        /// The signed area of the first <paramref name="count"/> vertices of an array and the bulge of the edge leaving each, as
        /// <see cref="SignedArea"/> measures a loop, for a loop in space laid out in a scratch array, which has no loop of its own made to ask.
        /// </summary>
        internal static double SignedAreaOf(GeoPoint2[] vertices, int count, double[] bulges)
        {
            // The straight loop measured from the first vertex, as GeoPolygon2 measures it, so that coordinates far out
            // cost no precision.
            double area = GeoPolygon2.SignedAreaOf(vertices, count);

            for (int i = 0; i < count; i++)
            {
                GeoEdge2 edge = new GeoEdge2(vertices[i], vertices[(i + 1) % count], bulges[i]);

                if (!edge.IsArc)
                {
                    continue;
                }

                // Keep the direct formula bit-for-bit on ordinary arcs; only switch to the cancellation-free series
                // when |bulge| < 2.5E-4 (|swept| < 1E-3), where swept - sin(swept) loses more than 22 bits.
                if (Math.Abs(bulges[i]) < 2.5E-4)
                {
                    if (TryCircularSegment(edge, out double segmentArea, out _, out _, out _, out _))
                    {
                        area += segmentArea;
                    }

                    continue;
                }

                GeoArc2 arc = edge.ToArc();
                double swept = arc.SweptAngle;

                area += arc.Radius * arc.Radius * 0.5 * (swept - Math.Sin(swept));
            }

            return area;
        }

        /// <summary>
        /// Computes the signed area and geometric parameters of the circular segment an arc edge cuts off its chord,
        /// avoiding small-angle cancellation on shallow arcs.
        /// </summary>
        private static bool TryCircularSegment(
            GeoEdge2 edge,
            out double area,
            out double radius,
            out double halfSwept,
            out double sweptMinusSin,
            out double chordLength
        )
        {
            area = 0.0;
            radius = 0.0;
            halfSwept = 0.0;
            sweptMinusSin = 0.0;
            chordLength = 0.0;

            if (!edge.IsArc)
            {
                return false;
            }

            double bulge = edge.Bulge;
            chordLength = edge.StartPoint.DistanceTo(edge.EndPoint);

            if (!(chordLength > 0.0))
            {
                return false;
            }

            double swept = 4.0 * Math.Atan(bulge);
            halfSwept = swept * 0.5;
            double magnitude = Math.Abs(bulge);
            radius =
                magnitude <= 0.5
                    ? Math.Abs(chordLength / (2.0 * Math.Sin(halfSwept)))
                    : chordLength * (1.0 / magnitude + magnitude) * 0.25;
            sweptMinusSin = SweptMinusSin(swept);
            area = radius * radius * 0.5 * sweptMinusSin;
            return true;
        }

        /// <summary>
        /// Computes <c>swept - sin(swept)</c> without catastrophic cancellation when the sweep angle is small.
        /// </summary>
        private static double SweptMinusSin(double swept)
        {
            if (Math.Abs(swept) > 0.25)
            {
                return swept - Math.Sin(swept);
            }

            double s2 = swept * swept;
            return swept
                * s2
                * (
                    1.0 / 6.0
                    + s2
                        * (
                            -1.0 / 120.0
                            + s2 * (1.0 / 5040.0 + s2 * (-1.0 / 362880.0 + s2 * (1.0 / 39916800.0 - s2 / 6227020800.0)))
                        )
                );
        }

        /// <summary>
        /// Computes the signed distance from the chord midpoint to the circular segment's centroid in the direction the
        /// arc bulges, avoiding cancellation against the arc centre on shallow arcs.
        /// </summary>
        private static double CentroidOffsetFromChord(double radius, double halfSwept, double sweptMinusSin)
        {
            // reach - R * cos(u) = R * (4 sin^3(u) - 3 cos(u) * (2u - sin(2u))) / (3 * (2u - sin(2u))).
            // Using 4 sin^3(u) - 3 cos(u) * (2u - sin(2u)) = 9/2 sin(u) + 1/2 sin(3u) - 6 u cos(u),
            // the Taylor coefficients for (-1)^k * u^(2k+1) / (2k+1)! are (9 + 3^(2k+1) - 12(2k+1)) / 2,
            // which vanish for k = 0, 1 and start at 96/120 * u^5 = 4/5 * u^5.
            double numerator;

            if (Math.Abs(halfSwept) <= 0.25)
            {
                double u2 = halfSwept * halfSwept;
                numerator =
                    halfSwept
                    * u2
                    * u2
                    * (
                        96.0 / 120.0
                        + u2
                            * (
                                -1056.0 / 5040.0
                                + u2
                                    * (
                                        9792.0 / 362880.0
                                        + u2
                                            * (
                                                -88512.0 / 39916800.0
                                                + u2
                                                    * (
                                                        797088.0 / 6227020800.0
                                                        + u2
                                                            * (
                                                                -7174368.0 / 1307674368000.0
                                                                + u2 * (64569984.0 / 355687428096000.0)
                                                            )
                                                    )
                                            )
                                    )
                            )
                    );
            }
            else
            {
                double sinHalf = Math.Sin(halfSwept);
                numerator = 4.0 * sinHalf * sinHalf * sinHalf - 3.0 * Math.Cos(halfSwept) * sweptMinusSin;
            }

            return radius * (numerator / (3.0 * sweptMinusSin));
        }

        /// <summary>
        /// Gets the area the loop encloses, whichever way round it runs.
        /// </summary>
        public double Area => Math.Abs(SignedArea);

        /// <summary>
        /// Gets a value indicating whether the vertices of the loop run clockwise.
        /// </summary>
        public bool IsClockwise => SignedArea < 0.0;

        /// <summary>
        /// Gets the bulge of the edge leaving a vertex.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the index is outside the loop.</exception>
        public double GetBulgeAt(int index)
        {
            if (index < 0 || index >= _vertices.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            return _bulges[index];
        }

        /// <summary>
        /// Gets the edge at an index; the last one closes the loop.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the index is outside the loop.</exception>
        public GeoEdge2 GetEdgeAt(int index)
        {
            if (index < 0 || index >= EdgeCount)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            return new GeoEdge2(_vertices[index], _vertices[(index + 1) % _vertices.Length], _bulges[index]);
        }

        /// <summary>
        /// Enumerates the edges of the loop, in order, ending with the one that closes it.
        /// </summary>
        public IEnumerable<GeoEdge2> GetEdges()
        {
            for (int i = 0; i < EdgeCount; i++)
            {
                yield return GetEdgeAt(i);
            }
        }

        /// <summary>
        /// Approximates the loop as a straight polygon, cutting each arc finely enough that it strays no
        /// further than the automatic share of its radius.
        /// </summary>
        /// <returns>The straight polygon, which every operation over regions can read.</returns>
        public GeoPolygon2 Flatten() => Flatten(0.0);

        /// <summary>
        /// Approximates the loop as a straight polygon, cutting each arc so that it strays no further than a
        /// chord tolerance.
        /// </summary>
        /// <param name="chordTolerance">The largest gap allowed between a piece and the arc it replaces, in drawing units. Zero picks the automatic share of each radius.</param>
        /// <returns>The straight polygon.</returns>
        /// <remarks>
        /// The chords of an arc lie inside it, so a loop bulging outward encloses a little less once it is
        /// flattened, and one bulging inward a little more. The promise holds however fine the tolerance and however
        /// shallow the arc: the bottom of a rectangle 100 by 50 bowed 0.015 (a bulge of 0.0003, radius 83 333) cut within
        /// 1E-4 is 13 pieces and a polygon of area within 0.01 of 5 001.00000002, where one chord would leave 5 000. An arc that the tolerance
        /// would cut into more than 1 048 576 pieces is refused. The result is a polygon, which merges corners closer together than the point tolerance (1E-3 by default),
        /// so a tolerance whose chords would be shorter than that is not kept: an arc of radius 1 sweeping 1 radian within 1E-7
        /// asks for 1 119 pieces and keeps 559, straying 3.99E-7 from the arc, where the old cut stopped at 4 096 a turn, 652 pieces,
        /// strayed 2.94E-7. Merged chords of up to twice the point tolerance can stray up to (2E-3)² / 8 r from an arc of radius r,
        /// 5E-7 on a radius of 1, further than a coarser cut that kept its corners. The writers (<c>ObjWriter</c>, <c>Wkt</c>,
        /// <c>DxfWriter</c>) keep every chord.
        /// <para>
        /// A loop so small that the merge would leave it fewer than three corners keeps every corner of its chords
        /// instead: the square 0.0005 by 0.0005 flattens to its four corners, and with its sides bowed by a bulge of
        /// 0.2 to the corners of their chords, where both were refused as having fewer than three corners.
        /// </para>
        /// </remarks>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the tolerance is negative or not a number, or needs more than 1 048 576 pieces for one arc.</exception>
        public GeoPolygon2 Flatten(double chordTolerance)
        {
            Internal.Tessellation.RequireChordTolerance(chordTolerance);

            var points = new List<GeoPoint2>(VertexCount * 2);

            for (int i = 0; i < EdgeCount; i++)
            {
                GetEdgeAt(i).AppendFlattened(points, chordTolerance);
            }

            // The walk comes back to where it started, and a polygon closes itself.
            if (points.Count > 1 && points[points.Count - 1].IsEqualTo(points[0]))
            {
                points.RemoveAt(points.Count - 1);
            }

            // The polygon merges corners within the global point tolerance. A loop smaller than that across has nothing
            // left to merge into, and keeps its corners however near, only one on the very same point as the one before
            // it going.
            return HoldsThreeCorners(points, Tolerance.Global)
                ? new GeoPolygon2(points)
                : new GeoPolygon2(points, default(Tolerance));
        }

        /// <summary>
        /// Breaks the loop into triangles that each lie within it, each arc cut finely enough that it strays no further
        /// than the automatic share of its radius, using the default tolerance.
        /// </summary>
        /// <returns>The triangles covering the flattened loop, counter-clockwise; none when it encloses no area.</returns>
        public GeoTriangle2[] TriangulateSurface() => TriangulateSurface(0.0, Tolerance.Global);

        /// <summary>
        /// Breaks the loop into triangles that each lie within it, each arc cut finely enough that it strays no further
        /// than the automatic share of its radius, within a tolerance.
        /// </summary>
        /// <param name="tolerance">The tolerance deciding what counts as no area, and how near two edges may come.</param>
        /// <returns>The triangles covering the flattened loop, counter-clockwise; none when it encloses no area.</returns>
        public GeoTriangle2[] TriangulateSurface(Tolerance tolerance) => TriangulateSurface(0.0, tolerance);

        /// <summary>
        /// Breaks the loop into triangles that each lie within it, each arc cut so that it strays no further than a chord
        /// tolerance, using the default tolerance.
        /// </summary>
        /// <param name="chordTolerance">The largest gap allowed between a piece and the arc it replaces, in drawing units. Zero picks the automatic share of each radius.</param>
        /// <returns>The triangles covering the flattened loop, counter-clockwise; none when it encloses no area.</returns>
        public GeoTriangle2[] TriangulateSurface(double chordTolerance) =>
            TriangulateSurface(chordTolerance, Tolerance.Global);

        /// <summary>
        /// Breaks the loop into triangles that each lie within it, each arc cut so that it strays no further than a chord
        /// tolerance, within a tolerance.
        /// </summary>
        /// <param name="chordTolerance">The largest gap allowed between a piece and the arc it replaces, in drawing units. Zero picks the automatic share of each radius.</param>
        /// <param name="tolerance">The tolerance deciding what counts as no area, and how near two edges may come.</param>
        /// <returns>The triangles covering the flattened loop, counter-clockwise; none when it encloses no area.</returns>
        /// <remarks>
        /// The loop is flattened as <see cref="Flatten(double)"/> flattens it, and the corners the arcs are cut at lie on
        /// the arcs, so a loop bulging outward is covered a little short of its arcs and one bulging inward a little past
        /// them, by no more than the chord tolerance.
        /// </remarks>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the chord tolerance is negative or not a number.</exception>
        public GeoTriangle2[] TriangulateSurface(double chordTolerance, Tolerance tolerance) =>
            Triangulation2.Triangulate(new GeoFace2(Flatten(chordTolerance)), tolerance);

        /// <summary>
        /// Breaks the loop into faces of a kind, using the default tolerance. A grid needs the size of its cells, which
        /// <see cref="ToMesh(Meshing.MeshOptions)"/> takes.
        /// </summary>
        /// <param name="kind">The kind of faces.</param>
        /// <returns>The mesh; one with no faces when there is no area.</returns>
        /// <exception cref="ArgumentException">Thrown for <see cref="Meshing.MeshKind.Grid"/>, which needs the size of its cells.</exception>
        public Meshing.GeoMesh2 ToMesh(Meshing.MeshKind kind) =>
            Meshing.Mesh2.ToMesh(this, Meshing.Mesh2.OptionsFor(kind), Tolerance.Global);

        /// <summary>
        /// Breaks the loop into faces as the options say, using the default tolerance.
        /// </summary>
        /// <param name="options">How to break it up.</param>
        /// <returns>The mesh; one with no faces when there is no area.</returns>
        public Meshing.GeoMesh2 ToMesh(Meshing.MeshOptions options) =>
            Meshing.Mesh2.ToMesh(this, options, Tolerance.Global);

        /// <summary>
        /// Breaks the loop into faces as the options say, within a tolerance: triangles, the cells of a grid, strips or
        /// convex pieces, each a simple polygon with no hole, counter-clockwise, meeting its neighbours edge to edge.
        /// </summary>
        /// <param name="options">How to break it up.</param>
        /// <param name="tolerance">The tolerance the shape is read within: which of its rings touch, what has no area, and for a grid which cells are whole.</param>
        /// <returns>The mesh; one with no faces when there is no area.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the options are null.</exception>
        /// <exception cref="ArgumentException">
        /// Thrown when a grid's cell is no larger than the point tolerance, or the grid would lay more cells over the shape
        /// than a mesh may have.
        /// </exception>
        /// <remarks>
        /// Each arc is flattened first, by the options' chord tolerance, as <see cref="Flatten(double)"/> flattens it.
        /// </remarks>
        public Meshing.GeoMesh2 ToMesh(Meshing.MeshOptions options, Tolerance tolerance) =>
            Meshing.Mesh2.ToMesh(this, options, tolerance);

        /// <summary>
        /// Gets the loop running the other way round.
        /// </summary>
        /// <remarks>
        /// The loop is reversed edge for edge, every arc and side however small: at a millionth, the rectangle 100 by 50
        /// filleted at 0.0005 reverses to eight edges, four of them arcs 0.0007 across, where it was put back together within
        /// the global tolerance of a thousandth and came back its four corners.
        /// </remarks>
        public GeoPolygonArc2 Reverse()
        {
            var vertices = new List<GeoPoint2>(VertexCount);
            var bulges = new List<double>(VertexCount);

            for (int i = VertexCount - 1; i >= 0; i--)
            {
                vertices.Add(_vertices[i]);

                // Walking the other way, the edge leaving this vertex is the one that arrived at it.
                bulges.Add(-_bulges[(i - 1 + VertexCount) % VertexCount]);
            }

            // The vertices stand apart already, however near; only one landing on the very same point as the one before
            // it would go.
            return FromEdges(vertices, bulges, default(Tolerance));
        }

        /// <summary>
        /// Gets the loop moved by a vector.
        /// </summary>
        /// <param name="vector">How far to move it.</param>
        /// <returns>The moved loop, its arcs unchanged.</returns>
        /// <remarks>
        /// The loop is moved edge for edge, every arc and side however small: at a millionth, the rectangle 100 by 50
        /// filleted at 0.0005 moves with its eight edges, four of them arcs 0.0007 across, where it was put back together
        /// within the global tolerance of a thousandth and came back its four corners.
        /// </remarks>
        public GeoPolygonArc2 Translate(GeoVector2 vector)
        {
            // The vertices stand apart already, however near; only one landing on the very same point as the one before
            // it would go.
            return FromEdges(GeoPolyline2.TranslateVertices(_vertices, vector), _bulges, default(Tolerance));
        }

        /// <summary>
        /// Gets the loop turned about a point.
        /// </summary>
        /// <param name="angleRad">How far to turn it, in radians, counter-clockwise.</param>
        /// <param name="center">The point to turn it about.</param>
        /// <returns>The turned loop, its arcs unchanged.</returns>
        /// <remarks>The loop is turned edge for edge, as <see cref="Translate(GeoVector2)"/> moves it.</remarks>
        public GeoPolygonArc2 RotateBy(double angleRad, GeoPoint2 center)
        {
            return FromEdges(GeoPolyline2.RotateVertices(_vertices, angleRad, center), _bulges, default(Tolerance));
        }

        /// <summary>
        /// Gets the loop under a transformation.
        /// </summary>
        /// <param name="transform">The transformation to apply.</param>
        /// <returns>The transformed loop.</returns>
        /// <remarks>
        /// Mirroring turns every arc the other way, so the bulges change sign, and the mirrored vertices
        /// trace the opposite winding, so a loop that ran counter-clockwise comes back clockwise. A
        /// transformation that skews the axes or scales them differently makes an arc part of an ellipse, and is
        /// refused where an edge would land further than the global point tolerance off it, as
        /// <see cref="GeoEdge2.TransformBy(GeoTransform2)"/> reads it.
        /// <para>
        /// Each edge is carried on its own and the loop kept edge for edge, every arc and side however small, as
        /// <see cref="Translate(GeoVector2)"/> keeps it; a loop scaled down keeps the sides that come out shorter than the
        /// global tolerance too.
        /// </para>
        /// </remarks>
        /// <exception cref="ArgumentNullException">Thrown when the transformation is null.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the transformation would skew or stretch an arc into part of an ellipse it would land visibly off.</exception>
        /// <exception cref="ArgumentException">Thrown when the transformation has an entry that is not a finite number.</exception>
        public GeoPolygonArc2 TransformBy(GeoTransform2 transform)
        {
            if (transform == null)
            {
                throw new ArgumentNullException(nameof(transform));
            }

            Guard.Argument(transform.IsFinite, nameof(transform), Guard.NotFiniteTransform);

            var edges = new List<GeoEdge2>(EdgeCount);

            for (int i = 0; i < EdgeCount; i++)
            {
                edges.Add(GetEdgeAt(i).TransformBy(transform));
            }

            var vertices = new List<GeoPoint2>(edges.Count);
            var bulges = new List<double>(edges.Count);

            foreach (GeoEdge2 edge in edges)
            {
                vertices.Add(edge.StartPoint);
                bulges.Add(edge.Bulge);
            }

            return FromEdges(vertices, bulges, default(Tolerance));
        }

        /// <summary>
        /// Creates a copy of this loop holding its own arrays.
        /// </summary>
        /// <remarks>
        /// The copy holds every edge of the loop, however small, as <see cref="Translate(GeoVector2)"/> keeps it.
        /// </remarks>
        public GeoPolygonArc2 Clone() => FromEdges(_vertices, _bulges, default(Tolerance));

        /// <summary>
        /// Chamfers every corner that has room for it, cutting the same distance along both edges.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the distance is not a positive number.</exception>
        public GeoPolygonArc2 Chamfer(double distance)
        {
            Corner2.RequirePositive(distance, nameof(distance));

            return Corner2.Chamfer(this, distance, distance, Tolerance.Global);
        }

        /// <summary>
        /// Chamfers every corner that has room for it, within a tolerance.
        /// </summary>
        public GeoPolygonArc2 Chamfer(double distance1, double distance2, Tolerance tolerance) =>
            Corner2.Chamfer(this, distance1, distance2, tolerance);

        /// <summary>
        /// Rounds every corner that has room for it with an arc of a given radius.
        /// </summary>
        public GeoPolygonArc2 Fillet(double radius) => Corner2.Fillet(this, radius, Tolerance.Global);

        /// <summary>
        /// Rounds every corner that has room for it with an arc of a given radius, within a tolerance.
        /// </summary>
        public GeoPolygonArc2 Fillet(double radius, Tolerance tolerance) => Corner2.Fillet(this, radius, tolerance);

        /// <summary>
        /// Determines whether another loop holds exactly the same vertices and bulges.
        /// </summary>
        public bool Equals(GeoPolygonArc2 other) =>
            other != null && GeoPolylineArc2.EqualArcs(_vertices, _bulges, other._vertices, other._bulges);

        /// <summary>
        /// Determines whether the specified object is an equal loop.
        /// </summary>
        public override bool Equals(object obj) => obj is GeoPolygonArc2 other && Equals(other);

        /// <summary>
        /// Returns the hash code for this loop.
        /// </summary>
        public override int GetHashCode() => GeoPolylineArc2.HashArcs(_vertices, _bulges);

        /// <summary>
        /// Determines whether another loop draws the same shape, within the default tolerance.
        /// </summary>
        public bool IsEqualTo(GeoPolygonArc2 other) => IsEqualTo(other, Tolerance.Global);

        /// <summary>
        /// Determines whether another loop draws the same shape, within a tolerance.
        /// </summary>
        /// <remarks>
        /// Where a loop starts is not part of the shape it encloses, so the comparison tries every rotation
        /// of the other loop. The direction it runs in is part of the shape.
        /// </remarks>
        public bool IsEqualTo(GeoPolygonArc2 other, Tolerance tolerance)
        {
            if (other is null || EdgeCount != other.EdgeCount)
            {
                return false;
            }

            int count = EdgeCount;

            for (int shift = 0; shift < count; shift++)
            {
                bool matched = true;

                for (int i = 0; i < count; i++)
                {
                    if (!GetEdgeAt(i).IsEqualTo(other.GetEdgeAt((shift + i) % count), tolerance))
                    {
                        matched = false;
                        break;
                    }
                }

                if (matched)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Describes the loop.
        /// </summary>
        public override string ToString()
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "GeoPolygonArc2[{0} vertices, {1} edges, Length:{2:0.###}]",
                VertexCount,
                EdgeCount,
                Length
            );
        }

        #region Asking and measuring

        /// <summary>
        /// Gets the point at a normalized parameter round the loop, where 0 is its start and 1 its end.
        /// </summary>
        public GeoPoint2 GetPointAtParameter(double parameter) => Parametrization2.GetPointAtParameter(this, parameter);

        /// <summary>
        /// Gets the point a distance round the loop.
        /// </summary>
        public GeoPoint2 GetPointAtDistance(double distance) => Parametrization2.GetPointAtDistance(this, distance);

        /// <summary>
        /// Gets the distance round the loop at a normalized parameter.
        /// </summary>
        public double GetDistanceAtParameter(double parameter) =>
            Parametrization2.GetDistanceAtParameter(this, parameter);

        /// <summary>
        /// Gets the normalized parameter at a distance round the loop.
        /// </summary>
        public double GetParameterAtDistance(double distance) =>
            Parametrization2.GetParameterAtDistance(this, distance);

        /// <summary>
        /// Gets the normalized parameter of the point of the loop nearest a point.
        /// </summary>
        public double GetParameterAtPoint(GeoPoint2 point) => Parametrization2.GetParameterAtPoint(this, point);

        /// <summary>
        /// Gets the normalized parameter of the point of the loop nearest a point, within a tolerance.
        /// </summary>
        public double GetParameterAtPoint(GeoPoint2 point, Tolerance tolerance) =>
            Parametrization2.GetParameterAtPoint(this, point, tolerance);

        /// <summary>
        /// Gets how far round the loop the point nearest a point lies.
        /// </summary>
        public double GetDistanceAtPoint(GeoPoint2 point) => Parametrization2.GetDistanceAtPoint(this, point);

        /// <summary>
        /// Gets how far round the loop the point nearest a point lies, within a tolerance.
        /// </summary>
        /// <remarks>
        /// A straight side is the side it is however short: at a hundredth, the loop (0, 0), (10, 0), (10, 0.006), (0, 10) puts
        /// (10.03, 0.003) 10.003 round, beside the middle of its side 0.006 long, where it put it 10 round, at that side's start.
        /// </remarks>
        public double GetDistanceAtPoint(GeoPoint2 point, Tolerance tolerance) =>
            Parametrization2.GetDistanceAtPoint(this, point, tolerance);

        /// <summary>
        /// Determines whether a point lies on the loop.
        /// </summary>
        public bool IsPointOn(GeoPoint2 point) => Containment2.IsPointOn(this, point);

        /// <summary>
        /// Determines whether a point lies on the loop, within a tolerance.
        /// </summary>
        public bool IsPointOn(GeoPoint2 point, Tolerance tolerance) => Containment2.IsPointOn(this, point, tolerance);

        /// <summary>
        /// Says where a point lies against the loop.
        /// </summary>
        public PointLocation Locate(GeoPoint2 point) => Containment2.Locate(this, point);

        /// <summary>
        /// Says where a point lies against the loop, within a tolerance.
        /// </summary>
        public PointLocation Locate(GeoPoint2 point, Tolerance tolerance) =>
            Containment2.Locate(this, point, tolerance);

        /// <summary>
        /// Determines whether the loop encloses a point, counting its boundary as inside.
        /// </summary>
        public bool Contains(GeoPoint2 point) => Containment2.Contains(this, point);

        /// <summary>
        /// Determines whether the loop encloses a point, within a tolerance.
        /// </summary>
        public bool Contains(GeoPoint2 point, Tolerance tolerance) => Containment2.Contains(this, point, tolerance);

        #endregion

        #region Cutting, measuring and converting

        /// <summary>
        /// Gets the geometric centroid of the loop.
        /// </summary>
        /// <remarks>
        /// Exact rather than an approximation of the arcs: the centroid of the straight loop through the
        /// vertices, weighted against the centroid of each piece an arc cuts off its own chord.
        /// <para>
        /// The straight loop runs through every vertex, however near the next: at a millionth, the rectangle 100 by 50 with
        /// its corner (100, 50) rounded by 0.0005 has its centroid at (50, 25) to a billionth, where the vertices were merged
        /// within the global tolerance of a thousandth, the end of the arc went, and the centroid was 0.00008 off. An arc of
        /// any radius weighs in too, where one of radius 0.00001 or less was left out of the sum.
        /// </para>
        /// </remarks>
        public GeoPoint2 Centroid
        {
            get
            {
                // The vertices stand apart already, so the straight loop takes them as they are.
                var straight = new GeoPolygon2(_vertices, _vertices.Length);
                GeoPoint2 reference = _vertices[0];
                GeoPoint2 straightCentroid = straight.Centroid;

                double refFar = Math.Max(Math.Abs(reference.X), Math.Abs(reference.Y));
                double span = 0.0;
                bool hasShallowArc = false;

                for (int i = 0; i < _vertices.Length; i++)
                {
                    if (i > 0)
                    {
                        double reach = Math.Max(
                            Math.Abs(_vertices[i].X - reference.X),
                            Math.Abs(_vertices[i].Y - reference.Y)
                        );
                        if (reach > span)
                        {
                            span = reach;
                        }
                    }

                    double b = Math.Abs(_bulges[i]);
                    if (b > 0.0 && b < 1E-3 && GetEdgeAt(i).IsArc)
                    {
                        hasShallowArc = true;
                    }
                }

                // Switch to the shifted chord-midpoint path only for shallow arcs (where swept - sin(swept) and
                // centre + reach cancel) or loops far from the origin; ordinary loops keep base arithmetic bit-for-bit.
                if (hasShallowArc || refFar > 1E5 * span)
                {
                    return ShiftedCentroid(straight, straightCentroid);
                }

                double weight = straight.SignedArea;
                double x = straightCentroid.X * weight;
                double y = straightCentroid.Y * weight;
                double rounding = straight.GetAreaRounding();
                double whole = Math.Abs(weight);
                int pieces = 1;

                for (int i = 0; i < EdgeCount; i++)
                {
                    if (!GetEdgeAt(i).IsArc)
                    {
                        continue;
                    }

                    GeoArc2 arc = GetEdgeAt(i).ToArc();
                    double swept = arc.SweptAngle;
                    double area = arc.Radius * arc.Radius * 0.5 * (swept - Math.Sin(swept));

                    if (Math.Abs(area) <= double.Epsilon)
                    {
                        continue;
                    }

                    // The centroid of a circular segment lies on the line from the centre through the
                    // middle of the arc, this far along it.
                    double reach =
                        4.0 * arc.Radius * Math.Pow(Math.Sin(swept * 0.5), 3.0) / (3.0 * (swept - Math.Sin(swept)));

                    // An arc of any radius points somewhere; read within the global vector tolerance, one of radius
                    // 1E-5 or less was left out of the sum.
                    GeoVector2 along = arc.Center.GetVectorTo(arc.MidPoint);

                    if (!along.TryGetNormal(out GeoVector2 unit, default(Tolerance)))
                    {
                        continue;
                    }

                    x += (arc.Center.X + unit.X * reach) * area;
                    y += (arc.Center.Y + unit.Y * reach) * area;
                    weight += area;
                    whole += Math.Abs(area);
                    pieces++;
                }

                // An area no larger than the rounding of the straight loop and the circular segments is none.
                if (!(Math.Abs(weight) > rounding + GeoPolygon2.HalfUlp * (pieces + 4) * whole))
                {
                    return straightCentroid;
                }

                if (
                    !Guard.IsFinite(x)
                    || !Guard.IsFinite(y)
                    || (whole > 16.0 * Math.Abs(weight) && refFar > 16.0 * span)
                )
                {
                    return ShiftedCentroid(straight, straightCentroid);
                }

                return new GeoPoint2(x / weight, y / weight);
            }
        }

        private GeoPoint2 ShiftedCentroid(GeoPolygon2 straight, GeoPoint2 straightCentroid)
        {
            GeoPoint2 reference = _vertices[0];
            double weight = straight.SignedArea;
            double x = (straightCentroid.X - reference.X) * weight;
            double y = (straightCentroid.Y - reference.Y) * weight;
            double rounding = straight.GetAreaRounding();
            double whole = Math.Abs(weight);
            int pieces = 1;

            for (int i = 0; i < EdgeCount; i++)
            {
                GeoEdge2 edge = GetEdgeAt(i);

                if (
                    !TryCircularSegment(
                        edge,
                        out double area,
                        out double radius,
                        out double halfSwept,
                        out double sweptMinusSin,
                        out double chordLength
                    )
                )
                {
                    continue;
                }

                if (!(Math.Abs(area) > 0.0) || !(Math.Abs(sweptMinusSin) > 0.0))
                {
                    continue;
                }

                // Measure the segment centroid directly from its chord midpoint, shifted to the loop's first vertex,
                // so shallow arcs with huge radii and loops far from the origin lose no precision.
                double dx = edge.EndPoint.X - edge.StartPoint.X;
                double dy = edge.EndPoint.Y - edge.StartPoint.Y;
                double sign = edge.Bulge < 0.0 ? -1.0 : 1.0;
                double offset = CentroidOffsetFromChord(radius, halfSwept, sweptMinusSin);
                double scale = sign * offset / chordLength;

                double midX = 0.5 * ((edge.StartPoint.X - reference.X) + (edge.EndPoint.X - reference.X));
                double midY = 0.5 * ((edge.StartPoint.Y - reference.Y) + (edge.EndPoint.Y - reference.Y));

                x += (midX + dy * scale) * area;
                y += (midY - dx * scale) * area;
                weight += area;
                whole += Math.Abs(area);
                pieces++;
            }

            if (!(Math.Abs(weight) > rounding + GeoPolygon2.HalfUlp * (pieces + 4) * whole))
            {
                return straightCentroid;
            }

            if (Guard.IsFinite(x) && Guard.IsFinite(y))
            {
                return new GeoPoint2(reference.X + x / weight, reference.Y + y / weight);
            }

            double scaledDx = 0.0;
            double scaledDy = 0.0;

            for (int i = 0; i < EdgeCount; i++)
            {
                GeoEdge2 edge = GetEdgeAt(i);

                if (
                    !TryCircularSegment(
                        edge,
                        out double area,
                        out double radius,
                        out double halfSwept,
                        out double sweptMinusSin,
                        out double chordLength
                    )
                )
                {
                    continue;
                }

                if (!(Math.Abs(area) > 0.0) || !(Math.Abs(sweptMinusSin) > 0.0))
                {
                    continue;
                }

                double dx = edge.EndPoint.X - edge.StartPoint.X;
                double dy = edge.EndPoint.Y - edge.StartPoint.Y;
                double sign = edge.Bulge < 0.0 ? -1.0 : 1.0;
                double offset = CentroidOffsetFromChord(radius, halfSwept, sweptMinusSin);
                double scale = sign * offset / chordLength;
                double midX = 0.5 * ((edge.StartPoint.X - straightCentroid.X) + (edge.EndPoint.X - straightCentroid.X));
                double midY = 0.5 * ((edge.StartPoint.Y - straightCentroid.Y) + (edge.EndPoint.Y - straightCentroid.Y));
                double share = area / weight;

                scaledDx += (midX + dy * scale) * share;
                scaledDy += (midY - dx * scale) * share;
            }

            return new GeoPoint2(straightCentroid.X + scaledDx, straightCentroid.Y + scaledDy);
        }

        /// <summary>
        /// Determines whether the loop crosses itself nowhere.
        /// </summary>
        public bool IsSimple() => IsSimple(Tolerance.Global);

        /// <summary>
        /// Determines whether the loop crosses itself nowhere, within a tolerance.
        /// </summary>
        /// <returns>true when no edge meets another except where two neighbours share their vertex.</returns>
        /// <remarks>
        /// The check is exact on the arcs, so a loop whose chords would cross but whose arcs do not is
        /// reported simple, and one whose arcs bulge into each other is not. A loop is not checked when it
        /// is built, because the check costs more than the building does.
        /// </remarks>
        public bool IsSimple(Tolerance tolerance)
        {
            int count = EdgeCount;
            double slack = tolerance.EqualPoint;

            var edges = new GeoEdge2[count];
            var isArc = new bool[count];
            var minX = new double[count];
            var minY = new double[count];
            var maxX = new double[count];
            var maxY = new double[count];

            for (int i = 0; i < count; i++)
            {
                GeoEdge2 edge = GetEdgeAt(i);
                bool arc = edge.IsArc;
                edges[i] = edge;
                isArc[i] = arc;

                GeoPoint2 start = edge.StartPoint;
                GeoPoint2 end = edge.EndPoint;
                double loX = Math.Min(start.X, end.X);
                double loY = Math.Min(start.Y, end.Y);
                double hiX = Math.Max(start.X, end.X);
                double hiY = Math.Max(start.Y, end.Y);

                if (arc)
                {
                    double bulge = Math.Abs(edge.Bulge);
                    double reach = 0.5 * start.DistanceTo(end) * bulge;

                    if (bulge <= 1.0)
                    {
                        loX -= reach;
                        loY -= reach;
                        hiX += reach;
                        hiY += reach;
                    }
                    else
                    {
                        double midX = 0.5 * (start.X + end.X);
                        double midY = 0.5 * (start.Y + end.Y);
                        loX = midX - reach;
                        loY = midY - reach;
                        hiX = midX + reach;
                        hiY = midY + reach;
                    }
                }

                minX[i] = loX;
                minY[i] = loY;
                maxX[i] = hiX;
                maxY[i] = hiY;
            }

            for (int i = 0; i < count; i++)
            {
                GeoEdge2 one = edges[i];

                for (int j = i + 1; j < count; j++)
                {
                    bool iThenJ = j == i + 1;
                    bool jThenI = i == 0 && j == count - 1;

                    if (iThenJ || jThenI)
                    {
                        int incIndex = iThenJ ? i : j;
                        int outIndex = iThenJ ? j : i;
                        GeoEdge2 incoming = edges[incIndex];
                        GeoEdge2 outgoing = edges[outIndex];
                        GeoPoint2 shared = incoming.EndPoint;

                        // Neighbours share one vertex and must meet nowhere else: the far end of either lying on the
                        // other catches collinear folding back and overlapping concentric arcs alike.
                        GeoPoint2 outEnd = outgoing.EndPoint;
                        if (
                            !(
                                outEnd.X < minX[incIndex] - slack
                                || outEnd.X > maxX[incIndex] + slack
                                || outEnd.Y < minY[incIndex] - slack
                                || outEnd.Y > maxY[incIndex] + slack
                            )
                            && incoming.DistanceTo(outEnd, default(Tolerance)) <= slack
                        )
                        {
                            return false;
                        }

                        GeoPoint2 incStart = incoming.StartPoint;
                        if (
                            !(
                                incStart.X < minX[outIndex] - slack
                                || incStart.X > maxX[outIndex] + slack
                                || incStart.Y < minY[outIndex] - slack
                                || incStart.Y > maxY[outIndex] + slack
                            )
                            && outgoing.DistanceTo(incStart, default(Tolerance)) <= slack
                        )
                        {
                            return false;
                        }

                        if (isArc[incIndex] || isArc[outIndex])
                        {
                            foreach (GeoPoint2 meeting in ArcChain2.Meetings(incoming, outgoing, tolerance))
                            {
                                if (!meeting.IsEqualTo(shared, tolerance))
                                {
                                    return false;
                                }
                            }
                        }

                        continue;
                    }

                    if (
                        maxX[i] + slack < minX[j]
                        || maxX[j] + slack < minX[i]
                        || maxY[i] + slack < minY[j]
                        || maxY[j] + slack < minY[i]
                    )
                    {
                        continue;
                    }

                    if (ArcChain2.Gap(one, edges[j], default(Tolerance)) <= slack)
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        /// <summary>
        /// Cuts the loop wherever it meets a straight segment.
        /// </summary>
        public bool TrySplitBy(GeoLine2 cutter, out GeoPolylineArc2[] pieces) =>
            Splition2.TrySplitBy(this, cutter, out pieces);

        /// <summary>
        /// Cuts the loop wherever it meets a straight segment, within a tolerance.
        /// </summary>
        public bool TrySplitBy(GeoLine2 cutter, out GeoPolylineArc2[] pieces, Tolerance tolerance) =>
            Splition2.TrySplitBy(this, cutter, out pieces, tolerance);

        /// <summary>
        /// Cuts the loop wherever it meets a straight loop.
        /// </summary>
        public bool TrySplitBy(GeoPolygon2 cutter, out GeoPolylineArc2[] pieces) =>
            Splition2.TrySplitBy(this, cutter, out pieces);

        /// <summary>
        /// Cuts the loop at distances round it.
        /// </summary>
        public GeoPolylineArc2[] SplitAtDistances(IEnumerable<double> distances) =>
            Splition2.SplitAtDistances(this, distances);

        /// <summary>
        /// Cuts the loop at distances round it, within a tolerance.
        /// </summary>
        public GeoPolylineArc2[] SplitAtDistances(IEnumerable<double> distances, Tolerance tolerance) =>
            Splition2.SplitAtDistances(this, distances, tolerance);

        /// <summary>
        /// Gets the loop opened up into a chain, with its first vertex repeated at the end.
        /// </summary>
        /// <returns>The chain, with every arc kept.</returns>
        public GeoPolylineArc2 ToPolylineArc2()
        {
            var vertices = new List<GeoPoint2>(_vertices.Length + 1);
            var bulges = new List<double>(_vertices.Length + 1);

            for (int i = 0; i < _vertices.Length; i++)
            {
                vertices.Add(_vertices[i]);
                bulges.Add(_bulges[i]);
            }

            vertices.Add(_vertices[0]);
            bulges.Add(0.0);

            return new GeoPolylineArc2(vertices, bulges, default(Tolerance));
        }

        /// <summary>
        /// Determines whether two loops hold exactly the same vertices and bulges.
        /// </summary>
        public static bool operator ==(GeoPolygonArc2 left, GeoPolygonArc2 right) =>
            left is null ? right is null : left.Equals(right);

        /// <summary>
        /// Determines whether two loops hold different vertices or bulges.
        /// </summary>
        public static bool operator !=(GeoPolygonArc2 left, GeoPolygonArc2 right) => !(left == right);

        #endregion

        #region Corners and shorthands

        /// <summary>
        /// Chamfers one corner of the loop, using the default tolerance.
        /// </summary>
        public bool TryChamferAt(int index, double distance1, double distance2, out GeoPolygonArc2 result) =>
            Corner2.TryChamferAt(this, index, distance1, distance2, out result);

        /// <summary>
        /// Chamfers one corner of the loop, within a tolerance.
        /// </summary>
        public bool TryChamferAt(
            int index,
            double distance1,
            double distance2,
            out GeoPolygonArc2 result,
            Tolerance tolerance
        ) => Corner2.TryChamferAt(this, index, distance1, distance2, out result, tolerance);

        /// <summary>
        /// Translates a loop by a vector.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when the loop is null.</exception>
        public static GeoPolygonArc2 operator +(GeoPolygonArc2 loop, GeoVector2 vector) =>
            (loop ?? throw new ArgumentNullException(nameof(loop))).Translate(vector);

        /// <summary>
        /// Translates a loop against a vector.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when the loop is null.</exception>
        public static GeoPolygonArc2 operator -(GeoPolygonArc2 loop, GeoVector2 vector) =>
            (loop ?? throw new ArgumentNullException(nameof(loop))).Translate(-vector);

        #endregion

        /// <summary>
        /// Offsets the loop, keeping its arcs as arcs.
        /// </summary>
        /// <param name="distance">How far to move it: outward when positive, inward when negative.</param>
        /// <returns>The offset loops.</returns>
        public GeoPolygonArc2[] Offset(double distance) => Offset2.Offset(this, distance);

        /// <summary>
        /// Offsets the loop, within a tolerance.
        /// </summary>
        public GeoPolygonArc2[] Offset(double distance, Tolerance tolerance) =>
            Offset2.Offset(this, distance, tolerance);

        /// <summary>
        /// Offsets the loop, filling opened corners a given way.
        /// </summary>
        public GeoPolygonArc2[] Offset(double distance, OffsetJoin join) => Offset2.Offset(this, distance, join);

        /// <summary>
        /// Offsets the loop, filling opened corners a given way, within a tolerance.
        /// </summary>
        public GeoPolygonArc2[] Offset(double distance, OffsetJoin join, Tolerance tolerance) =>
            Offset2.Offset(this, distance, join, tolerance);

        /// <summary>
        /// Offsets the loop, with options.
        /// </summary>
        public GeoPolygonArc2[] Offset(double distance, OffsetOptions options) =>
            Offset2.Offset(this, distance, options);

        /// <summary>
        /// Offsets the loop, with options, within a tolerance.
        /// </summary>
        public GeoPolygonArc2[] Offset(double distance, OffsetOptions options, Tolerance tolerance) =>
            Offset2.Offset(this, distance, options, tolerance);

        /// <summary>
        /// Gets this loop and another together, with the arcs cut into straight pieces first.
        /// </summary>
        public GeoFace2[] Union(GeoPolygonArc2 other) => Boolean2.Union(this, other);

        /// <summary>
        /// Gets this loop and a straight one together.
        /// </summary>
        public GeoFace2[] Union(GeoPolygon2 other) => Boolean2.Union(this, other);

        /// <summary>
        /// Gets what this loop and another both cover, with the arcs cut into straight pieces first.
        /// </summary>
        public GeoFace2[] Intersect(GeoPolygonArc2 other) => Boolean2.Intersect(this, other);

        /// <summary>
        /// Gets what this loop and a straight one both cover.
        /// </summary>
        public GeoFace2[] Intersect(GeoPolygon2 other) => Boolean2.Intersect(this, other);

        /// <summary>
        /// Gets this loop with another taken out of it, with the arcs cut into straight pieces first.
        /// </summary>
        public GeoFace2[] Subtract(GeoPolygonArc2 tool) => Boolean2.Subtract(this, tool);

        /// <summary>
        /// Gets this loop with a straight one taken out of it.
        /// </summary>
        public GeoFace2[] Subtract(GeoPolygon2 tool) => Boolean2.Subtract(this, tool);

        /// <summary>
        /// Gets what this loop covers and another does not, and the other way round.
        /// </summary>
        public GeoFace2[] Xor(GeoPolygonArc2 other) => Boolean2.Xor(this, other);

        /// <summary>
        /// Gets what this loop covers and a straight one does not, and the other way round.
        /// </summary>
        public GeoFace2[] Xor(GeoPolygon2 other) => Boolean2.Xor(this, other);

        /// <summary>
        /// Lays the loop out in a plane in space, cutting its arcs into straight pieces.
        /// </summary>
        /// <param name="frame">The frame of the plane to lay it in.</param>
        /// <returns>The loop in space, straight throughout.</returns>
        /// <remarks>
        /// There is no arc-carrying shape in space for it to become, so the arcs are cut as
        /// <see cref="Flatten()"/> cuts them, and the straight type says so.
        /// </remarks>
        public GeoPolygon3 ToPolygon3(GeoCoordinateSystem3 frame) => Flatten().ToPolygon3(frame);

        /// <summary>
        /// Lays the loop out in a plane in space, cutting its arcs no further than a chord tolerance from
        /// the curve.
        /// </summary>
        /// <param name="frame">The frame of the plane to lay it in.</param>
        /// <param name="chordTolerance">The largest gap allowed between a piece and the arc it replaces, in drawing units. Zero picks the automatic share of each radius.</param>
        /// <returns>The loop in space, straight throughout.</returns>
        public GeoPolygon3 ToPolygon3(GeoCoordinateSystem3 frame, double chordTolerance) =>
            Flatten(chordTolerance).ToPolygon3(frame);

        /// <summary>
        /// Rounds the corners of the loop, each by its own radius.
        /// </summary>
        /// <param name="radii">One radius per vertex, read the way <see cref="GetBulgeAt"/> is read; zero leaves that corner alone.</param>
        /// <returns>The filleted loop.</returns>
        /// <remarks>
        /// Where two neighbouring corners together ask for more than the edge between them is long, the
        /// one taking more of it gives way, so a corner asking for a large radius yields to a small one
        /// rather than the other way round. A list shorter than the loop leaves the rest alone.
        /// </remarks>
        public GeoPolygonArc2 Fillet(IReadOnlyList<double> radii) => Corner2.Fillet(this, radii);

        /// <summary>
        /// Rounds the corners of the loop, each by its own radius, within a tolerance.
        /// </summary>
        public GeoPolygonArc2 Fillet(IReadOnlyList<double> radii, Tolerance tolerance) =>
            Corner2.Fillet(this, radii, tolerance);

        /// <summary>
        /// Rounds one corner of the loop, using the default tolerance.
        /// </summary>
        /// <param name="index">Which vertex to round.</param>
        /// <param name="radius">The radius of the arc to put there.</param>
        /// <param name="result">The filleted loop, or the loop unchanged when the method returns false.</param>
        /// <returns>true if the corner had room for the arc; otherwise, false.</returns>
        public bool TryFilletAt(int index, double radius, out GeoPolygonArc2 result) =>
            Corner2.TryFilletAt(this, index, radius, out result);

        /// <summary>
        /// Rounds one corner of the loop, within a tolerance.
        /// </summary>
        public bool TryFilletAt(int index, double radius, out GeoPolygonArc2 result, Tolerance tolerance) =>
            Corner2.TryFilletAt(this, index, radius, out result, tolerance);

        /// <summary>
        /// Builds a spatial index over the edges of this loop, arcs and all, for asking it many questions.
        /// </summary>
        /// <remarks>
        /// <para>
        /// An index is worth building when the <b>same</b> shape is asked <b>many</b> questions. Building it
        /// costs a sort of the edges, so it pays for itself over repeated queries and never on the first
        /// one; below a few dozen edges the plain walk wins outright. Every shape here is immutable, so a
        /// tree stays valid for as long as the shape exists — build it once, keep it, throw it away with the
        /// shape.
        /// </para>
        /// <para>
        /// It is <c>Build</c> and not <c>Get</c> because it does work. Calling it inside a loop is slower than
        /// not having it at all, which is exactly the mistake the name is there to prevent.
        /// </para>
        /// </remarks>
        /// <returns>The hierarchy; it is a snapshot and holds no reference back to this shape.</returns>
        public Spatial.GeoBvh2 BuildIndex() => Spatial.GeoBvh2.FromPolygonArc(this);
    }
}
