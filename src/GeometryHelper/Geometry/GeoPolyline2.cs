using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper;
using GeometryHelper.Core;
using GeometryHelper.Enums;

namespace GeometryHelper.Geometry
{
    /// <summary>
    /// Represents a 2D polyline: an open chain of connected line segments.
    /// <para>
    /// A polyline is always a path, never a region. Geometry that closes back on itself is a
    /// <see cref="GeoPolygon2"/>, which is where area, containment and winding live; <see cref="ToPolygon"/>
    /// converts a chain whose shape is meant to enclose something.
    /// </para>
    /// </summary>
    public sealed partial class GeoPolyline2 : IEquatable<GeoPolyline2>
    {
        private readonly GeoPoint2[] _vertices;

        /// <summary>
        /// Gets the read-only list of vertices of the polyline.
        /// </summary>
        public IReadOnlyList<GeoPoint2> Vertices => _vertices;

        /// <summary>
        /// Gets the number of vertices.
        /// </summary>
        public int VertexCount => _vertices.Length;

        /// <summary>
        /// Gets the number of line segment edges in the polyline, which is always one less than the
        /// number of vertices: the chain stops at the last vertex instead of running back to the first.
        /// </summary>
        public int EdgeCount => _vertices.Length - 1;

        /// <summary>
        /// Gets the total cumulative length of all segments in the polyline.
        /// </summary>
        public double Length => PathLength(_vertices, closed: false);

        internal static double PathLength(GeoPoint2[] vertices, bool closed)
        {
            double total = 0.0;
            int edges = closed ? vertices.Length : vertices.Length - 1;

            for (int i = 0; i < edges; i++)
            {
                total += vertices[i].DistanceTo(vertices[(i + 1) % vertices.Length]);
            }

            return total;
        }

        internal static GeoPoint2[] TranslateVertices(GeoPoint2[] vertices, GeoVector2 vector)
        {
            var moved = new GeoPoint2[vertices.Length];

            for (int i = 0; i < vertices.Length; i++)
            {
                moved[i] = vertices[i].Add(vector);
            }

            return moved;
        }

        internal static GeoPoint2[] RotateVertices(GeoPoint2[] vertices, double angleRad, GeoPoint2 center)
        {
            var rotated = new GeoPoint2[vertices.Length];

            for (int i = 0; i < vertices.Length; i++)
            {
                rotated[i] = vertices[i].RotateBy(angleRad, center);
            }

            return rotated;
        }

        internal static bool EqualVertices(GeoPoint2[] first, GeoPoint2[] second)
        {
            if (first.Length != second.Length)
            {
                return false;
            }

            for (int i = 0; i < first.Length; i++)
            {
                if (!first[i].Equals(second[i]))
                {
                    return false;
                }
            }

            return true;
        }

        internal static int HashVertices(GeoPoint2[] vertices)
        {
            unchecked
            {
                int hash = 17;

                foreach (var v in vertices)
                {
                    hash = hash * 31 + v.GetHashCode();
                }

                return hash;
            }
        }

        /// <summary>
        /// Gets the point half way along the polyline, which can be used to probe the location of the whole polyline.
        /// </summary>
        public GeoPoint2 MidPoint => GetPointAtDistance(Length * 0.5);

        /// <summary>
        /// Gets the first vertex, where the chain starts.
        /// </summary>
        public GeoPoint2 StartPoint => _vertices[0];

        /// <summary>
        /// Gets the last vertex, where the chain ends.
        /// </summary>
        public GeoPoint2 EndPoint => _vertices[_vertices.Length - 1];

        /// <summary>
        /// Initializes a new GeoPolyline2 instance from a collection of vertices.
        /// Consecutive duplicate vertices are automatically filtered out.
        /// </summary>
        /// <param name="vertices">The sequence of vertices.</param>
        public GeoPolyline2(IEnumerable<GeoPoint2> vertices)
            : this(vertices, Tolerance.Global) { }

        /// <summary>
        /// Initializes a chain from a collection of vertices, a vertex going only where it lands within a tolerance of
        /// the one kept before it.
        /// </summary>
        /// <remarks>
        /// For the copies, whose vertices stand apart already, and for a chain flattened: at a tolerance of nought only
        /// a vertex on the very same point as the one before it goes, so a leg shorter than the global tolerance stays.
        /// </remarks>
        internal GeoPolyline2(IEnumerable<GeoPoint2> vertices, Tolerance tolerance)
        {
            if (vertices == null)
                throw new ArgumentNullException(nameof(vertices));

            _vertices = DistinctVertices(vertices, tolerance);

            if (_vertices.Length < 2)
            {
                throw new ArgumentException("A polyline must have at least 2 distinct vertices.");
            }
        }

        /// <summary>
        /// Makes a polyline from a collection of vertices, or says it cannot be made, where the constructors throw.
        /// </summary>
        /// <param name="vertices">The sequence of vertices, read once.</param>
        /// <param name="polyline">The polyline the constructor would make; <see langword="null"/> when this answers false.</param>
        /// <returns>
        /// <see langword="false"/> when <paramref name="vertices"/> is <see langword="null"/>, empty, or has fewer than
        /// two vertices once each one within the global point tolerance of the one kept before it is dropped;
        /// otherwise <see langword="true"/>.
        /// </returns>
        /// <remarks>
        /// The vertices are filtered exactly as the constructor filters them, so the polyline is the one
        /// <c>new GeoPolyline2(vertices)</c> gives. For the three points (0, 0), (0.0005, 0) and (10, 0) at the default
        /// point tolerance of 0.001, the second goes and the polyline has two vertices and a length of 10. A first
        /// vertex at (100, 200) followed by three within 0.001 of it leaves one, so this answers false where the constructor
        /// throws an <see cref="ArgumentException"/>. Each vertex is compared with the last one kept, not with the one before
        /// it, so (100, 200), (100.0008, 200) and (100.0016, 200) keep the third: it is 0.0016 from the one kept.
        /// </remarks>
        public static bool TryCreate(IEnumerable<GeoPoint2> vertices, out GeoPolyline2 polyline)
        {
            polyline = null;
            if (vertices == null)
                return false;

            GeoPoint2[] distinct = DistinctVertices(vertices, Tolerance.Global);
            if (distinct.Length < 2)
                return false;

            polyline = new GeoPolyline2(distinct, distinct.Length);
            return true;
        }

        /// <summary>
        /// The vertices with each one that lands within the tolerance of the one kept before it left out.
        /// </summary>
        private static GeoPoint2[] DistinctVertices(IEnumerable<GeoPoint2> vertices, Tolerance tolerance)
        {
            List<GeoPoint2> list = new List<GeoPoint2>();
            foreach (var pt in vertices)
            {
                if (list.Count == 0 || !list[list.Count - 1].IsEqualTo(pt, tolerance))
                {
                    list.Add(pt);
                }
            }

            return list.ToArray();
        }

        /// <summary>
        /// Initializes a new GeoPolyline2 from parameter vertices.
        /// </summary>
        /// <param name="vertices">The sequence of vertices.</param>
        public GeoPolyline2(params GeoPoint2[] vertices)
            : this((IEnumerable<GeoPoint2>)vertices) { }

        /// <summary>
        /// Initializes a polyline from vertices that have already been filtered and validated.
        /// </summary>
        /// <param name="validatedVertices">Source array, already free of consecutive duplicates.</param>
        /// <param name="count">Number of leading entries to copy.</param>
        /// <remarks>
        /// Clone and <see cref="Core.Splition2"/> use this instead of the public constructor. The
        /// public one re-filters vertices against Tolerance.Global, so a clone taken after that global was
        /// widened could silently come back with fewer vertices than the original, or fail validation
        /// outright. Splitting has the same need for a different reason: it receives an explicit tolerance
        /// from its caller and must not have its results re-filtered against an unrelated global one.
        /// <para>
        /// What this skips is the tolerance dependent work: filtering duplicates. The vertex count is
        /// still checked, because it costs nothing, reads no global state, and is what lets EdgeCount
        /// subtract one without guarding the result.
        /// </para>
        /// </remarks>
        internal GeoPolyline2(GeoPoint2[] validatedVertices, int count)
        {
            if (count < 2)
            {
                throw new ArgumentException("A polyline must have at least 2 distinct vertices.", nameof(count));
            }

            _vertices = new GeoPoint2[count];
            Array.Copy(validatedVertices, _vertices, count);
        }

        /// <summary>
        /// Gets the vertex at a given index.
        /// </summary>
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
        /// Gets the line segment edge at a given index.
        /// </summary>
        /// <param name="index">The 0-based edge index.</param>
        /// <returns>The line segment edge.</returns>
        public GeoLine2 GetEdgeAt(int index)
        {
            if (index < 0 || index >= EdgeCount)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }
            return new GeoLine2(_vertices[index], _vertices[(index + 1) % _vertices.Length]);
        }

        /// <summary>
        /// Enumerates all line segment edges of the polyline.
        /// </summary>
        public IEnumerable<GeoLine2> GetEdges()
        {
            for (int i = 0; i < EdgeCount; i++)
            {
                yield return GetEdgeAt(i);
            }
        }

        /// <summary>
        /// Gets the point at a normalized parameter along this polyline, where 0 is the first vertex and 1
        /// is the end. Values outside [0, 1] are clamped to the endpoints.
        /// </summary>
        public GeoPoint2 GetPointAtParameter(double parameter) => Parametrization2.GetPointAtParameter(this, parameter);

        /// <summary>
        /// Gets the normalized parameter of the point on this polyline closest to the supplied point.
        /// </summary>
        public double GetParameterAtPoint(GeoPoint2 point) => Parametrization2.GetParameterAtPoint(this, point);

        /// <summary>
        /// Gets the point at an arc length measured from the first vertex of this polyline.
        /// </summary>
        public GeoPoint2 GetPointAtDistance(double distance) => Parametrization2.GetPointAtDistance(this, distance);

        /// <summary>
        /// Gets the arc length from the first vertex of this polyline to the point on it closest to the
        /// supplied point.
        /// </summary>
        public double GetDistanceAtPoint(GeoPoint2 point) => Parametrization2.GetDistanceAtPoint(this, point);

        /// <summary>
        /// Gets the arc length from the first vertex of this polyline to a normalized parameter.
        /// </summary>
        public double GetDistanceAtParameter(double parameter) =>
            Parametrization2.GetDistanceAtParameter(this, parameter);

        /// <summary>
        /// Gets the normalized parameter at an arc length measured from the first vertex of this polyline.
        /// </summary>
        public double GetParameterAtDistance(double distance) =>
            Parametrization2.GetParameterAtDistance(this, distance);

        /// <summary>
        /// Reverses the direction of the polyline.
        /// </summary>
        /// <returns>A new reversed GeoPolyline2.</returns>
        /// <remarks>
        /// The chain is reversed vertex for vertex, however short a leg: at a millionth, the chain (0, 0), (10, 0),
        /// (10, 10) with its corner cut by 0.0003 reverses turning at both ends of the cut, where it was put back together
        /// within the global tolerance of a thousandth and came back turning once.
        /// </remarks>
        public GeoPolyline2 Reverse()
        {
            GeoPoint2[] rev = new GeoPoint2[_vertices.Length];
            Array.Copy(_vertices, rev, _vertices.Length);
            Array.Reverse(rev);
            return new GeoPolyline2(rev, rev.Length);
        }

        /// <summary>
        /// Creates a copy of this polyline holding its own vertex array.
        /// </summary>
        /// <returns>A new GeoPolyline2 independent of this one.</returns>
        public GeoPolyline2 Clone() => new GeoPolyline2(_vertices, _vertices.Length);

        /// <summary>
        /// Translates the polyline by a displacement vector.
        /// </summary>
        /// <param name="vector">The displacement vector.</param>
        /// <returns>A new translated GeoPolyline2.</returns>
        /// <remarks>
        /// The chain is moved leg for leg, however short a leg: at a millionth, the chain (0, 0), (10, 0), (10, 10)
        /// with its corner cut by 0.0003 moves turning at both ends of the cut, where it was put back together within
        /// the global tolerance of a thousandth and came back turning once.
        /// </remarks>
        public GeoPolyline2 Translate(GeoVector2 vector)
        {
            // The vertices stand apart already, however near; only one landing on the very same point as the one before
            // it would go.
            return new GeoPolyline2(TranslateVertices(_vertices, vector), default(Tolerance));
        }

        /// <summary>
        /// Rotates the polyline around a center point by an angle in radians (counter-clockwise).
        /// </summary>
        /// <param name="angleRad">Rotation angle in radians.</param>
        /// <param name="center">Center of rotation.</param>
        /// <returns>A new rotated GeoPolyline2.</returns>
        /// <remarks>The chain is turned leg for leg, as <see cref="Translate(GeoVector2)"/> moves it.</remarks>
        public GeoPolyline2 RotateBy(double angleRad, GeoPoint2 center)
        {
            return new GeoPolyline2(RotateVertices(_vertices, angleRad, center), default(Tolerance));
        }

        /// <summary>
        /// Converts this polyline into a solid 2D GeoPolygon2.
        /// The chain is closed by connecting the last vertex back to the first.
        /// </summary>
        /// <returns>A new GeoPolygon2 instance.</returns>
        /// <remarks>
        /// The polygon has the chain's vertices, however short a leg; a last vertex on the first, or off it by no more than
        /// the rounding of the chain's coordinates, 1E-12 of the largest coordinate of any vertex and of one at the least, is
        /// the chain written closed, and goes. At a millionth, the chain round the triangle (0, 0), (10, 0), (10, 10) with
        /// every corner cut by 0.0003 is the polygon of its six corners, where it was put back together within the global
        /// tolerance of a thousandth and came back three. The chain round the square 10 across from (100, 100) ending 1E-12
        /// off its start is that square, and ending 0.0001 off, a polygon of five corners.
        /// </remarks>
        public GeoPolygon2 ToPolygon()
        {
            int count = _vertices.Length;

            // A chain closed by arithmetic lands a rounding off its start, where there is no side.
            if (_vertices[count - 1].DistanceTo(_vertices[0]) <= 1E-12 * MaxCoordinate(_vertices))
            {
                count--;
            }

            return new GeoPolygon2(new ArraySegment<GeoPoint2>(_vertices, 0, count), default(Tolerance));
        }

        /// <summary>
        /// Gets the largest coordinate magnitude across all vertices, at least one, for scaling rounding thresholds.
        /// </summary>
        internal static double MaxCoordinate(GeoPoint2[] vertices)
        {
            double far = 1.0;

            for (int i = 0; i < vertices.Length; i++)
            {
                double reach = Math.Max(Math.Abs(vertices[i].X), Math.Abs(vertices[i].Y));
                if (reach > far)
                {
                    far = reach;
                }
            }

            return far;
        }

        /// <summary>
        /// Checks whether a point lies on this polyline using default tolerance.
        /// </summary>
        public bool IsPointOn(GeoPoint2 point) => Containment2.IsPointOn(this, point);

        /// <summary>
        /// Checks whether a point lies on this polyline within tolerance.
        /// </summary>
        public bool IsPointOn(GeoPoint2 point, Tolerance tolerance) => Containment2.IsPointOn(this, point, tolerance);

        /// <summary>
        /// Classifies the location of a point relative to this polyline (Inside, OutSide, or OnSide) using default tolerance.
        /// </summary>
        public PointLocation Locate(GeoPoint2 point) => Containment2.Locate(this, point, Tolerance.Global);

        /// <summary>
        /// Classifies the location of a point relative to this polyline (Inside, OutSide, or OnSide) within tolerance.
        /// </summary>
        public PointLocation Locate(GeoPoint2 point, Tolerance tolerance) =>
            Containment2.Locate(this, point, tolerance);

        /// <summary>
        /// Splits this polyline at a point lying on it, using the default tolerance.
        /// </summary>
        /// <param name="point">The point to split at, which must lie on this polyline.</param>
        /// <param name="first">The piece holding the start point.</param>
        /// <param name="second">The piece holding the end point.</param>
        /// <returns>true if the polyline was split; otherwise, false.</returns>
        public bool TrySplitBy(GeoPoint2 point, out GeoPolyline2 first, out GeoPolyline2 second) =>
            Splition2.TrySplitBy(this, point, out first, out second, Tolerance.Global);

        /// <summary>
        /// Splits this polyline at a point lying on it, within tolerance.
        /// </summary>
        /// <param name="point">The point to split at, which must lie on this polyline.</param>
        /// <param name="first">The piece holding the start point.</param>
        /// <param name="second">The piece holding the end point.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true if the polyline was split; otherwise, false.</returns>
        public bool TrySplitBy(GeoPoint2 point, out GeoPolyline2 first, out GeoPolyline2 second, Tolerance tolerance) =>
            Splition2.TrySplitBy(this, point, out first, out second, tolerance);

        /// <summary>
        /// Splits this polyline everywhere a cutting line segment crosses it, using the default tolerance.
        /// </summary>
        /// <param name="cutter">The cutting line segment.</param>
        /// <param name="pieces">The pieces in order along this polyline if split succeeds.</param>
        /// <returns>true if the polyline was split; otherwise, false.</returns>
        public bool TrySplitBy(GeoLine2 cutter, out GeoPolyline2[] pieces) =>
            Splition2.TrySplitBy(this, cutter, out pieces, Tolerance.Global);

        /// <summary>
        /// Splits this polyline everywhere a cutting line segment crosses it, within tolerance.
        /// </summary>
        /// <param name="cutter">The cutting line segment.</param>
        /// <param name="pieces">The pieces in order along this polyline if split succeeds.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true if the polyline was split; otherwise, false.</returns>
        public bool TrySplitBy(GeoLine2 cutter, out GeoPolyline2[] pieces, Tolerance tolerance) =>
            Splition2.TrySplitBy(this, cutter, out pieces, tolerance);

        /// <summary>
        /// Splits this polyline everywhere a list of points lies on it, using the default tolerance.
        /// </summary>
        /// <param name="points">The points to split at.</param>
        /// <param name="pieces">The resulting pieces in order along this polyline.</param>
        /// <returns>true if this polyline was split; otherwise, false.</returns>
        public bool TrySplitBy(GeoPoint2[] points, out GeoPolyline2[] pieces) =>
            Splition2.TrySplitBy(this, points, out pieces, Tolerance.Global);

        /// <summary>
        /// Splits this polyline everywhere a list of points lies on it, within tolerance.
        /// </summary>
        /// <param name="points">The points to split at.</param>
        /// <param name="pieces">The resulting pieces in order along this polyline.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true if this polyline was split; otherwise, false.</returns>
        public bool TrySplitBy(GeoPoint2[] points, out GeoPolyline2[] pieces, Tolerance tolerance) =>
            Splition2.TrySplitBy(this, points, out pieces, tolerance);

        /// <summary>
        /// Splits this polyline everywhere a list of cutting line segments crosses it, using the default tolerance.
        /// </summary>
        /// <param name="cutters">The cutting line segments.</param>
        /// <param name="pieces">The resulting pieces in order along this polyline.</param>
        /// <returns>true if this polyline was split; otherwise, false.</returns>
        public bool TrySplitBy(GeoLine2[] cutters, out GeoPolyline2[] pieces) =>
            Splition2.TrySplitBy(this, cutters, out pieces, Tolerance.Global);

        /// <summary>
        /// Splits this polyline everywhere a list of cutting line segments crosses it, within tolerance.
        /// </summary>
        /// <param name="cutters">The cutting line segments.</param>
        /// <param name="pieces">The resulting pieces in order along this polyline.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true if this polyline was split; otherwise, false.</returns>
        public bool TrySplitBy(GeoLine2[] cutters, out GeoPolyline2[] pieces, Tolerance tolerance) =>
            Splition2.TrySplitBy(this, cutters, out pieces, tolerance);

        /// <summary>
        /// Splits this polyline everywhere a list of cutting polylines crosses it, using the default tolerance.
        /// </summary>
        /// <param name="cutters">The cutting polylines.</param>
        /// <param name="pieces">The resulting pieces in order along this polyline.</param>
        /// <returns>true if this polyline was split; otherwise, false.</returns>
        public bool TrySplitBy(GeoPolyline2[] cutters, out GeoPolyline2[] pieces) =>
            Splition2.TrySplitBy(this, cutters, out pieces, Tolerance.Global);

        /// <summary>
        /// Splits this polyline everywhere a list of cutting polylines crosses it, within tolerance.
        /// </summary>
        /// <param name="cutters">The cutting polylines.</param>
        /// <param name="pieces">The resulting pieces in order along this polyline.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true if this polyline was split; otherwise, false.</returns>
        public bool TrySplitBy(GeoPolyline2[] cutters, out GeoPolyline2[] pieces, Tolerance tolerance) =>
            Splition2.TrySplitBy(this, cutters, out pieces, tolerance);

        /// <summary>
        /// Splits this polyline everywhere a list of polygon boundaries crosses it, separating the parts that fall
        /// inside the polygons from those that fall outside, using the default tolerance.
        /// </summary>
        /// <param name="cutters">The polygons to split against.</param>
        /// <param name="inside">The sub-polylines lying inside the polygons, in order along this polyline.</param>
        /// <param name="outside">The sub-polylines lying outside the polygons, in order along this polyline.</param>
        /// <returns>true if this polyline was split; otherwise, false.</returns>
        public bool TrySplitBy(GeoPolygon2[] cutters, out GeoPolyline2[] inside, out GeoPolyline2[] outside) =>
            Splition2.TrySplitBy(this, cutters, out inside, out outside, Tolerance.Global);

        /// <summary>
        /// Splits this polyline everywhere a list of polygon boundaries crosses it, separating the parts that fall
        /// inside the polygons from those that fall outside, within tolerance.
        /// </summary>
        /// <param name="cutters">The polygons to split against.</param>
        /// <param name="inside">The sub-polylines lying inside the polygons, in order along this polyline.</param>
        /// <param name="outside">The sub-polylines lying outside the polygons, in order along this polyline.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true if this polyline was split; otherwise, false.</returns>
        public bool TrySplitBy(
            GeoPolygon2[] cutters,
            out GeoPolyline2[] inside,
            out GeoPolyline2[] outside,
            Tolerance tolerance
        ) => Splition2.TrySplitBy(this, cutters, out inside, out outside, tolerance);

        /// <summary>
        /// Splits this polyline against a polygon, sorting the sub-polylines by which side of its boundary
        /// they fall on, using the default tolerance.
        /// </summary>
        /// <param name="cutter">The polygon to split against.</param>
        /// <param name="inside">The sub-polylines lying inside the polygon, in order along this polyline.</param>
        /// <param name="outside">The sub-polylines lying outside the polygon, in order along this polyline.</param>
        /// <returns>true if the polygon boundary crosses this polyline; otherwise, false.</returns>
        public bool TrySplitBy(GeoPolygon2 cutter, out GeoPolyline2[] inside, out GeoPolyline2[] outside) =>
            Splition2.TrySplitBy(this, cutter, out inside, out outside, Tolerance.Global);

        /// <summary>
        /// Splits this polyline against a polygon, sorting the sub-polylines by which side of its boundary
        /// they fall on, within tolerance.
        /// </summary>
        /// <param name="cutter">The polygon to split against.</param>
        /// <param name="inside">The sub-polylines lying inside the polygon, in order along this polyline.</param>
        /// <param name="outside">The sub-polylines lying outside the polygon, in order along this polyline.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true if the polygon boundary crosses this polyline; otherwise, false.</returns>
        public bool TrySplitBy(
            GeoPolygon2 cutter,
            out GeoPolyline2[] inside,
            out GeoPolyline2[] outside,
            Tolerance tolerance
        ) => Splition2.TrySplitBy(this, cutter, out inside, out outside, tolerance);

        /// <summary>
        /// Splits this polyline at an arc length measured from its first vertex, using the default
        /// tolerance.
        /// </summary>
        /// <param name="distance">Arc length from the first vertex.</param>
        /// <param name="first">The piece holding the start point.</param>
        /// <param name="second">The piece holding the end point.</param>
        /// <returns>true if the polyline was split; otherwise, false.</returns>
        public bool TrySplitAtDistance(double distance, out GeoPolyline2 first, out GeoPolyline2 second) =>
            Splition2.TrySplitAtDistance(this, distance, out first, out second, Tolerance.Global);

        /// <summary>
        /// Splits this polyline at an arc length measured from its first vertex, within tolerance.
        /// </summary>
        /// <param name="distance">Arc length from the first vertex.</param>
        /// <param name="first">The piece holding the start point.</param>
        /// <param name="second">The piece holding the end point.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true if the polyline was split; otherwise, false.</returns>
        public bool TrySplitAtDistance(
            double distance,
            out GeoPolyline2 first,
            out GeoPolyline2 second,
            Tolerance tolerance
        ) => Splition2.TrySplitAtDistance(this, distance, out first, out second, tolerance);

        /// <summary>
        /// Splits the chain at an arc length from its start, the pieces as a list, using the default tolerance.
        /// </summary>
        public bool TrySplitAtDistance(double distance, out GeoPolyline2[] pieces) =>
            TrySplitAtDistance(distance, out pieces, Tolerance.Global);

        /// <summary>
        /// Splits the chain at an arc length from its start, the pieces as a list, within a tolerance.
        /// </summary>
        /// <param name="distance">How far along the chain to cut.</param>
        /// <param name="pieces">The two pieces in order; the chain whole when the method returns false.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true when the chain was cut in two; false when the distance falls at or beyond an end.</returns>
        public bool TrySplitAtDistance(double distance, out GeoPolyline2[] pieces, Tolerance tolerance)
        {
            if (TrySplitAtDistance(distance, out GeoPolyline2 first, out GeoPolyline2 second, tolerance))
            {
                pieces = new[] { first, second };
                return true;
            }

            pieces = new[] { this };
            return false;
        }

        /// <summary>
        /// Splits this polyline at several arc lengths measured from its first vertex, using the default
        /// tolerance.
        /// </summary>
        /// <param name="distances">Arc lengths from the first vertex, in any order.</param>
        /// <returns>The pieces in order along this polyline.</returns>
        public GeoPolyline2[] SplitAtDistances(IEnumerable<double> distances) =>
            Splition2.SplitAtDistances(this, distances, Tolerance.Global);

        /// <summary>
        /// Splits this polyline at several arc lengths measured from its first vertex, within tolerance.
        /// </summary>
        /// <param name="distances">Arc lengths from the first vertex, in any order.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>The pieces in order along this polyline.</returns>
        public GeoPolyline2[] SplitAtDistances(IEnumerable<double> distances, Tolerance tolerance) =>
            Splition2.SplitAtDistances(this, distances, tolerance);

        /// <summary>
        /// Translates a polyline by a vector.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when the polyline is null.</exception>
        public static GeoPolyline2 operator +(GeoPolyline2 polyline, GeoVector2 vector) =>
            (polyline ?? throw new ArgumentNullException(nameof(polyline))).Translate(vector);

        /// <summary>
        /// Gets the curve parallel to this polyline at a distance to its left, with sharp corners, using
        /// default tolerance. A negative distance goes to the right. See
        /// <see cref="Offset2.Offset(GeoPolyline2, double, OffsetOptions, Tolerance)"/>.
        /// </summary>
        /// <param name="distance">How far to move it, to the left of its direction when positive.</param>
        /// <returns>The pieces of the parallel curve, in order along the polyline; usually one.</returns>
        public GeoPolyline2[] Offset(double distance) =>
            Offset2.Offset(this, distance, OffsetOptions.Default, Tolerance.Global);

        /// <summary>
        /// Gets the curve parallel to this polyline at a distance to its left, with sharp corners, within
        /// tolerance. A negative distance goes to the right.
        /// </summary>
        public GeoPolyline2[] Offset(double distance, Tolerance tolerance) =>
            Offset2.Offset(this, distance, OffsetOptions.Default, tolerance);

        /// <summary>
        /// Gets the curve parallel to this polyline at a distance to its left, with the given corners, using
        /// default tolerance. A negative distance goes to the right.
        /// </summary>
        public GeoPolyline2[] Offset(double distance, OffsetJoin join) =>
            Offset2.Offset(this, distance, new OffsetOptions(join), Tolerance.Global);

        /// <summary>
        /// Gets the curve parallel to this polyline at a distance to its left, with the given corners, within
        /// tolerance. A negative distance goes to the right.
        /// </summary>
        public GeoPolyline2[] Offset(double distance, OffsetJoin join, Tolerance tolerance) =>
            Offset2.Offset(this, distance, new OffsetOptions(join), tolerance);

        /// <summary>
        /// Gets the curve parallel to this polyline at a distance to its left, as the options say, using
        /// default tolerance. A negative distance goes to the right.
        /// </summary>
        public GeoPolyline2[] Offset(double distance, OffsetOptions options) =>
            Offset2.Offset(this, distance, options, Tolerance.Global);

        /// <summary>
        /// Gets the curve parallel to this polyline at a distance to its left, as the options say, within
        /// tolerance. A negative distance goes to the right.
        /// </summary>
        public GeoPolyline2[] Offset(double distance, OffsetOptions options, Tolerance tolerance) =>
            Offset2.Offset(this, distance, options, tolerance);

        /// <summary>
        /// Translates a polyline backwards by a vector.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when the polyline is null.</exception>
        public static GeoPolyline2 operator -(GeoPolyline2 polyline, GeoVector2 vector) =>
            (polyline ?? throw new ArgumentNullException(nameof(polyline))).Translate(-vector);

        /// <summary>
        /// Indicates whether the current polyline is equal to another polyline.
        /// </summary>
        public bool Equals(GeoPolyline2 other) => other != null && EqualVertices(_vertices, other._vertices);

        /// <summary>
        /// Indicates whether this instance and a specified object are equal.
        /// </summary>
        public override bool Equals(object obj) => obj is GeoPolyline2 other && Equals(other);

        /// <summary>
        /// Returns the hash code for this instance.
        /// </summary>
        public override int GetHashCode() => HashVertices(_vertices);

        /// <summary>
        /// Compares two GeoPolyline2 instances for equality.
        /// </summary>
        public static bool operator ==(GeoPolyline2 left, GeoPolyline2 right) => Equals(left, right);

        /// <summary>
        /// Compares two GeoPolyline2 instances for inequality.
        /// </summary>
        public static bool operator !=(GeoPolyline2 left, GeoPolyline2 right) => !Equals(left, right);

        /// <summary>
        /// Returns the string representation of the polyline.
        /// </summary>
        public override string ToString() =>
            string.Format(
                CultureInfo.InvariantCulture,
                "GeoPolyline2[{0} vertices, Length:{1:0.###}]",
                VertexCount,
                Length
            );

        /// <summary>
        /// Puts this chain of the plane back into space, on the plane of a frame.
        /// </summary>
        /// <param name="frame">The frame it was laid out in.</param>
        /// <returns>The chain in space.</returns>
        public GeoPolyline3 ToPolyline3(GeoCoordinateSystem3 frame) => PlanarMap.ToPolyline3(frame, this);

        /// <summary>
        /// Applies a transformation to this chain.
        /// </summary>
        /// <param name="transform">The transformation to apply.</param>
        /// <returns>The transformed chain.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the transformation is null.</exception>
        /// <remarks>
        /// The chain is transformed leg for leg, however short a leg: at a millionth, the chain (0, 0), (10, 0), (10, 10)
        /// with its corner cut by 0.0003 turns at both ends of the cut turned and moved, where it was put back together
        /// within the global tolerance of a thousandth and came back turning once.
        /// </remarks>
        public GeoPolyline2 TransformBy(GeoTransform2 transform)
        {
            if (transform == null)
            {
                throw new ArgumentNullException(nameof(transform));
            }

            return transform.Transform(this);
        }

        /// <summary>
        /// Determines whether another chain runs through the same points, within the default tolerance.
        /// </summary>
        /// <param name="other">The chain to compare with.</param>
        /// <returns>true if the chains are the same within tolerance; otherwise, false.</returns>
        public bool IsEqualTo(GeoPolyline2 other) => IsEqualTo(other, Tolerance.Global);

        /// <summary>
        /// Determines whether another chain runs through the same points, within a tolerance.
        /// </summary>
        /// <param name="other">The chain to compare with.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true if the chains are the same within tolerance; otherwise, false.</returns>
        /// <remarks>
        /// A chain has ends, so it is compared vertex by vertex from its start. A chain and the same chain
        /// reversed are not equal; compare one against <c>other.Reverse()</c> when either direction will do.
        /// </remarks>
        public bool IsEqualTo(GeoPolyline2 other, Tolerance tolerance)
        {
            if (other is null || _vertices.Length != other._vertices.Length)
            {
                return false;
            }

            for (int i = 0; i < _vertices.Length; i++)
            {
                if (!_vertices[i].IsEqualTo(other._vertices[i], tolerance))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Chamfers every corner that has room for it, cutting the same distance along both edges.
        /// </summary>
        /// <param name="distance">How far back along each edge the cut is measured.</param>
        /// <returns>The chamfered chain.</returns>
        public GeoPolyline2 Chamfer(double distance) => Corner2.Chamfer(this, distance);

        /// <summary>
        /// Chamfers every corner that has room for it, cutting the same distance along both edges, within a tolerance.
        /// </summary>
        public GeoPolyline2 Chamfer(double distance, Tolerance tolerance) => Corner2.Chamfer(this, distance, tolerance);

        /// <summary>
        /// Chamfers every corner that has room for it.
        /// </summary>
        /// <param name="distance1">How far back along the edge running into each corner.</param>
        /// <param name="distance2">How far back along the edge running out of it.</param>
        /// <returns>The chamfered chain.</returns>
        public GeoPolyline2 Chamfer(double distance1, double distance2) => Corner2.Chamfer(this, distance1, distance2);

        /// <summary>
        /// Chamfers every corner that has room for it, within a tolerance.
        /// </summary>
        public GeoPolyline2 Chamfer(double distance1, double distance2, Tolerance tolerance) =>
            Corner2.Chamfer(this, distance1, distance2, tolerance);

        /// <summary>
        /// Chamfers one corner, using the default tolerance.
        /// </summary>
        /// <returns>true if the corner had room for the cut; otherwise, false.</returns>
        public bool TryChamferAt(int index, double distance1, double distance2, out GeoPolyline2 result) =>
            Corner2.TryChamferAt(this, index, distance1, distance2, out result);

        /// <summary>
        /// Chamfers one corner, within a tolerance.
        /// </summary>
        /// <returns>true if the corner had room for the cut; otherwise, false.</returns>
        public bool TryChamferAt(
            int index,
            double distance1,
            double distance2,
            out GeoPolyline2 result,
            Tolerance tolerance
        ) => Corner2.TryChamferAt(this, index, distance1, distance2, out result, tolerance);

        /// <summary>
        /// Rounds every corner of the chain by the same radius.
        /// </summary>
        /// <remarks>
        /// A rounded corner is an arc, so the answer is a <see cref="GeoPolylineArc2"/>: a <see cref="GeoPolyline2"/> cannot hold it.
        /// </remarks>
        public GeoPolylineArc2 Fillet(double radius) => Corner2.Fillet(this, radius);

        /// <summary>
        /// Rounds every corner of the chain by the same radius, within a tolerance.
        /// </summary>
        public GeoPolylineArc2 Fillet(double radius, Tolerance tolerance) => Corner2.Fillet(this, radius, tolerance);

        /// <summary>
        /// Rounds the corners of the chain, one radius each.
        /// </summary>
        public GeoPolylineArc2 Fillet(System.Collections.Generic.IReadOnlyList<double> radii) =>
            Corner2.Fillet(this, radii);

        /// <summary>
        /// Rounds the corners of the chain, one radius each, within a tolerance.
        /// </summary>
        public GeoPolylineArc2 Fillet(System.Collections.Generic.IReadOnlyList<double> radii, Tolerance tolerance) =>
            Corner2.Fillet(this, radii, tolerance);

        /// <summary>
        /// Rounds one corner of the chain; the two ends of a chain are not corners.
        /// </summary>
        public bool TryFilletAt(int index, double radius, out GeoPolylineArc2 result) =>
            Corner2.TryFilletAt(this, index, radius, out result);

        /// <summary>
        /// Rounds one corner of the chain within a tolerance; the two ends of a chain are not corners.
        /// </summary>
        public bool TryFilletAt(int index, double radius, out GeoPolylineArc2 result, Tolerance tolerance) =>
            Corner2.TryFilletAt(this, index, radius, out result, tolerance);

        #region Extending and trimming

        /// <summary>
        /// Lengthens the chain along its end leg, straight on.
        /// </summary>
        /// <remarks>
        /// Every other leg is untouched, so the bends and their radii survive. A chain is carried outwards only;
        /// the splitting family shortens one, and <c>TryTrimTo</c> below is that cut with the end named rather
        /// than the piece.
        /// </remarks>
        public GeoPolyline2 Extend(double distance, LineEnd end) => Lengthen2.Extend(this, distance, end);

        /// <summary>
        /// Lengthens the chain along its end leg, within a tolerance.
        /// </summary>
        public GeoPolyline2 Extend(double distance, LineEnd end, Tolerance tolerance) =>
            Lengthen2.Extend(this, distance, end, tolerance);

        /// <summary>
        /// Lengthens the chain along its end leg until the whole chain is a given length.
        /// </summary>
        public GeoPolyline2 ExtendToLength(double length, LineEnd end) => Lengthen2.ExtendToLength(this, length, end);

        /// <summary>
        /// Lengthens the chain along its end leg until the whole chain is a given length, within a tolerance.
        /// </summary>
        public GeoPolyline2 ExtendToLength(double length, LineEnd end, Tolerance tolerance) =>
            Lengthen2.ExtendToLength(this, length, end, tolerance);

        /// <summary>
        /// Shortens the chain at one end back to a point on it.
        /// </summary>
        public bool TryTrimTo(GeoPoint2 point, LineEnd end, out GeoPolyline2 result) =>
            Lengthen2.TryTrimTo(this, point, end, out result);

        /// <summary>
        /// Shortens the chain at one end back to a point on it, within a tolerance.
        /// </summary>
        public bool TryTrimTo(GeoPoint2 point, LineEnd end, out GeoPolyline2 result, Tolerance tolerance) =>
            Lengthen2.TryTrimTo(this, point, end, out result, tolerance);

        #endregion

        /// <summary>
        /// Builds a spatial index over the edges of this chain, for asking it many questions.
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
        public Spatial.GeoBvh2 BuildIndex() => Spatial.GeoBvh2.FromPolyline(this);
    }
}
