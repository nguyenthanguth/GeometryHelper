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
    /// Represents a 2D closed polygon.
    /// <para>
    /// A polygon is expected to be simple — no edge crossing another — but this is not checked, because
    /// checking costs more than every other thing the constructor does put together. A polygon whose
    /// edges do cross is still usable rather than undefined: containment reads it under the even-odd
    /// rule, so a region enclosed an even number of times counts as outside, and every operation built
    /// on containment follows suit. What does not survive is area. <see cref="SignedArea"/> sums
    /// lobes with their own signs, so a figure-eight reports zero however large its lobes are, and
    /// <see cref="Area"/> reports zero with it.
    /// </para>
    /// </summary>
    public sealed partial class GeoPolygon2 : IEquatable<GeoPolygon2>
    {
        private readonly GeoPoint2[] _vertices;

        /// <summary>
        /// Gets the read-only list of vertices of the polygon.
        /// </summary>
        public IReadOnlyList<GeoPoint2> Vertices => _vertices;

        /// <summary>
        /// Gets the number of vertices of the polygon.
        /// </summary>
        public int VertexCount => _vertices.Length;

        /// <summary>
        /// Gets the number of edges of the polygon.
        /// </summary>
        public int EdgeCount => _vertices.Length;

        /// <summary>
        /// Gets the total perimeter length of the polygon.
        /// </summary>
        public double Length => GeoPolyline2.PathLength(_vertices, closed: true);

        /// <summary>
        /// Initializes a new polygon from a list of vertices. Duplicate vertex at the end to close the loop will be automatically removed.
        /// </summary>
        /// <param name="vertices">List of vertices.</param>
        public GeoPolygon2(IEnumerable<GeoPoint2> vertices)
            : this(vertices, Tolerance.Global) { }

        /// <summary>
        /// Initializes a polygon from a list of vertices, a vertex going only where it lands within a tolerance of the
        /// one kept before it, or of the first at the end.
        /// </summary>
        /// <remarks>
        /// For the copies, whose vertices stand apart already, and for a loop flattened: at a tolerance of nought only
        /// a vertex on the very same point as the one before it goes, so a side shorter than the global tolerance
        /// stays.
        /// </remarks>
        internal GeoPolygon2(IEnumerable<GeoPoint2> vertices, Tolerance tolerance)
        {
            if (vertices == null)
                throw new ArgumentNullException(nameof(vertices));

            // Drop consecutive duplicates within tolerance so no zero-length edge survives. GeoPolyline2
            // filters the same way; comparing exactly would let (0,0),(0,0),(1,1) through as a valid
            // polygon despite the promise of distinct vertices below.
            List<GeoPoint2> list = new List<GeoPoint2>();
            foreach (var vertex in vertices)
            {
                if (list.Count == 0 || !list[list.Count - 1].IsEqualTo(vertex, tolerance))
                {
                    list.Add(vertex);
                }
            }

            // Remove duplicate last vertex if it closes the loop back onto the first vertex
            while (list.Count > 1 && list[list.Count - 1].IsEqualTo(list[0], tolerance))
            {
                list.RemoveAt(list.Count - 1);
            }

            if (list.Count < 3)
            {
                throw new ArgumentException("A polygon must have at least 3 distinct vertices.");
            }

            _vertices = list.ToArray();
        }

        /// <summary>
        /// Initializes a new polygon directly from parameter vertices.
        /// </summary>
        public GeoPolygon2(params GeoPoint2[] vertices)
            : this((IEnumerable<GeoPoint2>)vertices) { }

        /// <summary>
        /// Initializes a polygon from vertices that have already been filtered and validated.
        /// </summary>
        /// <param name="validatedVertices">Source array, already free of consecutive duplicates.</param>
        /// <param name="count">Number of leading entries to copy.</param>
        /// <remarks>
        /// Clone uses this instead of the public constructor. The public one re-filters vertices against
        /// Tolerance.Global, so a clone taken after that global was widened could silently come back with
        /// fewer vertices than the original, or fail validation outright. <see cref="Core.Offset2"/> uses it
        /// for the same reason: it has already cleaned its loops against the tolerance its caller passed.
        /// </remarks>
        internal GeoPolygon2(GeoPoint2[] validatedVertices, int count)
        {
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
        /// Gets the line segment edge of the polygon at a given index.
        /// </summary>
        public GeoLine2 GetEdgeAt(int index)
        {
            if (index < 0 || index >= EdgeCount)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }
            return new GeoLine2(_vertices[index], _vertices[(index + 1) % _vertices.Length]);
        }

        /// <summary>
        /// Enumerates all edges of the polygon.
        /// </summary>
        public IEnumerable<GeoLine2> GetEdges()
        {
            for (int i = 0; i < EdgeCount; i++)
            {
                yield return GetEdgeAt(i);
            }
        }

        /// <summary>
        /// Gets the signed area of the polygon, by the shoelace formula: positive when the vertices run
        /// counter-clockwise, negative when they run clockwise.
        /// </summary>
        /// <remarks>
        /// The sum is taken from the first vertex rather than from the origin, so that coordinates far out cost no
        /// precision: from the origin, the products of coordinates seven kilometres out are near 5E13, whose last digit
        /// is worth a hundredth, and a polygon a tenth of a millimetre across came out with no area at all.
        /// </remarks>
        public double SignedArea => SignedAreaOf(_vertices, _vertices.Length);

        /// <summary>
        /// Gets the signed area of the first <paramref name="count"/> vertices of an array, measured from the first
        /// vertex so that coordinates far from the origin lose no precision.
        /// </summary>
        internal static double SignedAreaOf(GeoPoint2[] vertices, int count)
        {
            double twice = 0.0;
            GeoPoint2 reference = vertices[0];

            for (int i = 1; i + 1 < count; i++)
            {
                GeoPoint2 p1 = vertices[i];
                GeoPoint2 p2 = vertices[i + 1];
                twice += (p1.X - reference.X) * (p2.Y - reference.Y) - (p2.X - reference.X) * (p1.Y - reference.Y);
            }

            return twice * 0.5;
        }

        /// <summary>
        /// Gets the area the polygon encloses, whichever way its vertices run.
        /// </summary>
        /// <remarks>
        /// For a polygon crossing itself this is the shoelace sum, in which lobes wound the other way count
        /// against the rest; <see cref="IsSimple()"/> says whether that is the case, and <see cref="MakeValid()"/>
        /// gives the region the booleans and <c>Locate</c> read instead.
        /// </remarks>
        public double Area => Math.Abs(SignedArea);

        /// <summary>
        /// Gets the region this polygon covers as faces that do not cross themselves, using the default tolerance.
        /// </summary>
        public GeoFace2[] MakeValid() => Boolean2.MakeValid(this, Tolerance.Global);

        /// <summary>
        /// Gets the region this polygon covers as faces that do not cross themselves, within a tolerance: the
        /// region the booleans and <c>Locate</c> read, one face per piece.
        /// </summary>
        public GeoFace2[] MakeValid(Tolerance tolerance) => Boolean2.MakeValid(this, tolerance);

        /// <summary>
        /// Breaks the polygon into triangles that each lie within it, using the default tolerance.
        /// </summary>
        /// <returns>The triangles covering the polygon, counter-clockwise; none when it encloses no area.</returns>
        public GeoTriangle2[] TriangulateSurface() => TriangulateSurface(Tolerance.Global);

        /// <summary>
        /// Breaks the polygon into triangles that each lie within it, within a tolerance.
        /// </summary>
        /// <param name="tolerance">The tolerance deciding what counts as no area, and how near two edges may come.</param>
        /// <returns>
        /// The triangles covering the polygon, counter-clockwise whichever way the polygon runs; none when it encloses no
        /// area within the tolerance.
        /// </returns>
        /// <remarks>
        /// A polygon that crosses itself is covered where <see cref="MakeValid()"/> says it covers, under the even-odd
        /// rule.
        /// <para>
        /// The triangles keep the shape's own corners while its rings stand apart, as
        /// <see cref="GeoFace3.TriangulateSurface(Tolerance)"/> keeps them, a concave boundary followed rather than spanned.
        /// Rings that come within the point tolerance of each other, or cross, are read as the booleans read them and cut
        /// into strips at their corners instead: those triangles still lie within the material, but meet its edges at
        /// points of their own as well.
        /// </para>
        /// </remarks>
        public GeoTriangle2[] TriangulateSurface(Tolerance tolerance) =>
            Triangulation2.Triangulate(new GeoFace2(this), tolerance);

        /// <summary>
        /// Breaks the polygon into faces of a kind, using the default tolerance. A grid needs the size of its cells, which
        /// <see cref="ToMesh(Meshing.MeshOptions)"/> takes.
        /// </summary>
        /// <param name="kind">The kind of faces.</param>
        /// <returns>The mesh; one with no faces when there is no area.</returns>
        /// <exception cref="ArgumentException">Thrown for <see cref="Meshing.MeshKind.Grid"/>, which needs the size of its cells.</exception>
        public Meshing.GeoMesh2 ToMesh(Meshing.MeshKind kind) =>
            Meshing.Mesh2.ToMesh(this, Meshing.Mesh2.OptionsFor(kind), Tolerance.Global);

        /// <summary>
        /// Breaks the polygon into faces as the options say, using the default tolerance.
        /// </summary>
        /// <param name="options">How to break it up.</param>
        /// <returns>The mesh; one with no faces when there is no area.</returns>
        public Meshing.GeoMesh2 ToMesh(Meshing.MeshOptions options) =>
            Meshing.Mesh2.ToMesh(this, options, Tolerance.Global);

        /// <summary>
        /// Breaks the polygon into faces as the options say, within a tolerance: triangles, the cells of a grid, strips or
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
        /// A polygon crossing itself is read as <see cref="MakeValid()"/> reads it.
        /// </remarks>
        public Meshing.GeoMesh2 ToMesh(Meshing.MeshOptions options, Tolerance tolerance) =>
            Meshing.Mesh2.ToMesh(this, options, tolerance);

        /// <summary>
        /// Gets a value indicating whether the vertices of the polygon run clockwise.
        /// </summary>
        public bool IsClockwise => SignedArea < 0.0;

        /// <summary>
        /// Gets the geometric centroid of the polygon.
        /// </summary>
        /// <remarks>
        /// The centroid weighs the area however small: the L 0.001 by 0.001 with legs 0.00025 wide, of 4.4E-7 square units,
        /// balances at (0.000339, 0.000339), where an area of a millionth or less was taken for none and the corners were
        /// averaged to (0.000417, 0.000417). Only a polygon whose area is lost in the rounding of its coordinates, its
        /// corners on one line, has none, and its corners are averaged.
        /// </remarks>
        public GeoPoint2 Centroid
        {
            get
            {
                // Measured from the first vertex, as the area is, so that coordinates far out cost no precision.
                GeoPoint2 reference = _vertices[0];
                int n = _vertices.Length;

                // Only scale extreme spans where cubic terms (x1 + x2) * (x1 * y2) would overflow or underflow;
                // ordinary polygons stay on the exact unscaled arithmetic path.
                double maxSpan = 0.0;
                for (int i = 1; i < n; i++)
                {
                    double reach = Math.Max(
                        Math.Abs(_vertices[i].X - reference.X),
                        Math.Abs(_vertices[i].Y - reference.Y)
                    );
                    if (reach > maxSpan)
                    {
                        maxSpan = reach;
                    }
                }

                bool scaled = (maxSpan > 1E90 || (maxSpan > 0.0 && maxSpan < 1E-90)) && Guard.IsFinite(maxSpan);
                double scale = scaled ? maxSpan : 1.0;

                double twiceArea = 0.0;
                double cx = 0.0;
                double cy = 0.0;
                double products = 0.0;
                double run = 0.0;

                for (int i = 0; i < n; i++)
                {
                    double x1 = _vertices[i].X - reference.X;
                    double y1 = _vertices[i].Y - reference.Y;
                    double x2 = _vertices[(i + 1) % n].X - reference.X;
                    double y2 = _vertices[(i + 1) % n].Y - reference.Y;

                    if (scaled)
                    {
                        x1 /= scale;
                        y1 /= scale;
                        x2 /= scale;
                        y2 /= scale;
                    }

                    double across = x1 * y2;
                    double back = x2 * y1;
                    double factor = across - back;
                    twiceArea += factor;
                    cx += (x1 + x2) * factor;
                    cy += (y1 + y2) * factor;
                    products += Math.Abs(across) + Math.Abs(back);
                    run += Math.Abs(x2 - x1) + Math.Abs(y2 - y1);
                }

                // An area no larger than the rounding is none: that of the products the area sums, and that of the
                // coordinates, which can stand corners meant to lie on one line a digit off it, every corner within the run
                // round the polygon of the first. Such corners weigh nothing.
                double refMax = Math.Max(Math.Abs(reference.X), Math.Abs(reference.Y));
                double far = (scaled ? refMax / scale : refMax) + run;

                if (!(Math.Abs(twiceArea) > TwiceAreaRounding(n, products, far, run)))
                {
                    if (scaled)
                    {
                        double sumDx = 0.0;
                        double sumDy = 0.0;
                        for (int i = 1; i < n; i++)
                        {
                            sumDx += (_vertices[i].X - reference.X) / scale;
                            sumDy += (_vertices[i].Y - reference.Y) / scale;
                        }

                        return new GeoPoint2(reference.X + (sumDx / n) * scale, reference.Y + (sumDy / n) * scale);
                    }

                    double sumX = 0.0;
                    double sumY = 0.0;
                    foreach (var v in _vertices)
                    {
                        sumX += v.X;
                        sumY += v.Y;
                    }
                    return new GeoPoint2(sumX / n, sumY / n);
                }

                if (scaled)
                {
                    double factor = 1.0 / (3.0 * twiceArea);
                    return new GeoPoint2(reference.X + cx * factor * scale, reference.Y + cy * factor * scale);
                }

                double areaFactor = 1.0 / (3.0 * twiceArea);
                return new GeoPoint2(reference.X + cx * areaFactor, reference.Y + cy * areaFactor);
            }
        }

        /// <summary>
        /// The rounding of a double, half the gap between 1 and the next double up.
        /// </summary>
        internal const double HalfUlp = 1.1102230246251565E-16;

        private static double TwiceAreaRounding(int n, double products, double far, double run) =>
            HalfUlp * ((n + 4) * products + 4.0 * far * run);

        /// <summary>
        /// Gets how far the area can stand off by the rounding of the sums it comes from, as <see cref="Centroid"/>
        /// reads it: an area no larger than this is none.
        /// </summary>
        internal double GetAreaRounding()
        {
            GeoPoint2 reference = _vertices[0];
            double products = 0.0;
            double run = 0.0;
            int n = _vertices.Length;

            for (int i = 0; i < n; i++)
            {
                double x1 = _vertices[i].X - reference.X;
                double y1 = _vertices[i].Y - reference.Y;
                double x2 = _vertices[(i + 1) % n].X - reference.X;
                double y2 = _vertices[(i + 1) % n].Y - reference.Y;
                products += Math.Abs(x1 * y2) + Math.Abs(x2 * y1);
                run += Math.Abs(x2 - x1) + Math.Abs(y2 - y1);
            }

            double far = Math.Max(Math.Abs(reference.X), Math.Abs(reference.Y)) + run;

            return 0.5 * TwiceAreaRounding(n, products, far, run);
        }

        /// <summary>
        /// Creates a copy of this polygon holding its own vertex array.
        /// </summary>
        /// <returns>A new GeoPolygon2 independent of this one.</returns>
        public GeoPolygon2 Clone() => new GeoPolygon2(_vertices, _vertices.Length);

        /// <summary>
        /// Converts this polygon's boundary into a closed 2D GeoPolyline2.
        /// The boundary is closed by repeating the first vertex at the end of the chain.
        /// </summary>
        /// <returns>A new GeoPolyline2 instance representing the polygon boundary.</returns>
        /// <remarks>
        /// The chain runs side for side, however short a side: at a millionth, the triangle (0, 0), (10, 0), (10, 10) with
        /// every corner cut by 0.0003 is a chain of seven vertices, where it was put back together within the global
        /// tolerance of a thousandth and came back four.
        /// </remarks>
        public GeoPolyline2 ToPolyline()
        {
            var polylineVertices = new GeoPoint2[_vertices.Length + 1];
            Array.Copy(_vertices, polylineVertices, _vertices.Length);
            polylineVertices[_vertices.Length] = _vertices[0];

            // The polygon's own sides, every one apart already.
            return new GeoPolyline2(polylineVertices, polylineVertices.Length);
        }

        /// <summary>
        /// Gets the point at a normalized parameter along this polygon perimeter, where 0 is the first vertex and 1 is the end.
        /// Values outside [0, 1] wrap around, so 1.25 is the same position as 0.25.
        /// </summary>
        public GeoPoint2 GetPointAtParameter(double parameter) => Parametrization2.GetPointAtParameter(this, parameter);

        /// <summary>
        /// Gets the normalized parameter of the point on this polygon perimeter closest to the supplied point.
        /// </summary>
        public double GetParameterAtPoint(GeoPoint2 point) => Parametrization2.GetParameterAtPoint(this, point);

        /// <summary>
        /// Gets the point at an arc length measured from the first vertex of this polygon perimeter.
        /// </summary>
        public GeoPoint2 GetPointAtDistance(double distance) => Parametrization2.GetPointAtDistance(this, distance);

        /// <summary>
        /// Gets the arc length from the first vertex of this polygon perimeter to the point on it closest to the supplied point.
        /// </summary>
        public double GetDistanceAtPoint(GeoPoint2 point) => Parametrization2.GetDistanceAtPoint(this, point);

        /// <summary>
        /// Gets the arc length from the first vertex of this polygon perimeter to a normalized parameter.
        /// </summary>
        public double GetDistanceAtParameter(double parameter) =>
            Parametrization2.GetDistanceAtParameter(this, parameter);

        /// <summary>
        /// Gets the normalized parameter at an arc length measured from the first vertex of this polygon perimeter.
        /// </summary>
        public double GetParameterAtDistance(double distance) =>
            Parametrization2.GetParameterAtDistance(this, distance);

        /// <summary>
        /// Translates the polygon by a displacement vector.
        /// </summary>
        /// <param name="vector">The displacement vector.</param>
        /// <returns>A new translated GeoPolygon2.</returns>
        /// <remarks>
        /// The polygon is moved side for side, however short a side: at a millionth, the triangle (0, 0), (10, 0),
        /// (10, 10) with every corner cut by 0.0003 moves with its six corners, where it was put back together within
        /// the global tolerance of a thousandth and came back three.
        /// </remarks>
        public GeoPolygon2 Translate(GeoVector2 vector)
        {
            // The vertices stand apart already, however near; only one landing on the very same point as the one before
            // it would go.
            return new GeoPolygon2(GeoPolyline2.TranslateVertices(_vertices, vector), default(Tolerance));
        }

        /// <summary>
        /// Rotates the polygon around a center point by an angle in radians (counter-clockwise).
        /// </summary>
        /// <param name="angleRad">Rotation angle in radians.</param>
        /// <param name="center">Center of rotation.</param>
        /// <returns>A new rotated GeoPolygon2.</returns>
        /// <remarks>The polygon is turned side for side, as <see cref="Translate(GeoVector2)"/> moves it.</remarks>
        public GeoPolygon2 RotateBy(double angleRad, GeoPoint2 center)
        {
            return new GeoPolygon2(GeoPolyline2.RotateVertices(_vertices, angleRad, center), default(Tolerance));
        }

        /// <summary>
        /// Checks whether the polygon contains a point using default tolerance (accepts points on the boundary).
        /// </summary>
        public bool Contains(GeoPoint2 GeoPoint2) => Contains(GeoPoint2, Tolerance.Global);

        /// <summary>
        /// Checks whether the polygon contains a point (accepts points on the boundary).
        /// Uses the Ray Casting algorithm (shoots a horizontal ray and counts intersections).
        /// </summary>
        public bool Contains(GeoPoint2 GeoPoint2, Tolerance tolerance) =>
            Containment2.Contains(this, GeoPoint2, tolerance);

        /// <summary>
        /// Classifies the location of a point relative to this polygon (Inside, OutSide, or OnSide) using default tolerance.
        /// </summary>
        public PointLocation Locate(GeoPoint2 point) => Containment2.Locate(this, point, Tolerance.Global);

        /// <summary>
        /// Classifies the location of a point relative to this polygon (Inside, OutSide, or OnSide) within tolerance.
        /// </summary>
        public PointLocation Locate(GeoPoint2 point, Tolerance tolerance) =>
            Containment2.Locate(this, point, tolerance);

        /// <summary>
        /// Checks whether the polygon entirely contains a polyline using default tolerance.
        /// </summary>
        public bool Contains(GeoPolyline2 polyline) => Containment2.Contains(this, polyline, Tolerance.Global);

        /// <summary>
        /// Checks whether the polygon entirely contains a polyline within tolerance.
        /// </summary>
        public bool Contains(GeoPolyline2 polyline, Tolerance tolerance) =>
            Containment2.Contains(this, polyline, tolerance);

        /// <summary>
        /// Checks whether this polygon is simple, using default tolerance: no edge crosses or touches another
        /// except where neighbours share their vertex.
        /// </summary>
        public bool IsSimple() => Intersection2.IsSimple(this, Tolerance.Global);

        /// <summary>
        /// Checks whether this polygon is simple, within tolerance.
        /// </summary>
        public bool IsSimple(Tolerance tolerance) => Intersection2.IsSimple(this, tolerance);

        /// <summary>
        /// Grows this polygon by a distance, or shrinks it when the distance is negative, with sharp corners,
        /// using default tolerance. See <see cref="Offset2.Offset(GeoPolygon2, double, OffsetOptions, Tolerance)"/>.
        /// </summary>
        /// <param name="distance">How far the boundary moves: outward when positive, inward when negative.</param>
        /// <returns>The boundary loops of the offset region: none, one, or several; holes wound the other way.</returns>
        public GeoPolygon2[] Offset(double distance) =>
            Offset2.Offset(this, distance, OffsetOptions.Default, Tolerance.Global);

        /// <summary>
        /// Grows this polygon by a distance, or shrinks it when the distance is negative, with sharp corners,
        /// within tolerance.
        /// </summary>
        public GeoPolygon2[] Offset(double distance, Tolerance tolerance) =>
            Offset2.Offset(this, distance, OffsetOptions.Default, tolerance);

        /// <summary>
        /// Grows this polygon by a distance, or shrinks it when the distance is negative, with the given
        /// corners, using default tolerance.
        /// </summary>
        public GeoPolygon2[] Offset(double distance, OffsetJoin join) =>
            Offset2.Offset(this, distance, new OffsetOptions(join), Tolerance.Global);

        /// <summary>
        /// Grows this polygon by a distance, or shrinks it when the distance is negative, with the given
        /// corners, within tolerance.
        /// </summary>
        public GeoPolygon2[] Offset(double distance, OffsetJoin join, Tolerance tolerance) =>
            Offset2.Offset(this, distance, new OffsetOptions(join), tolerance);

        /// <summary>
        /// Grows this polygon by a distance, or shrinks it when the distance is negative, as the options say,
        /// using default tolerance.
        /// </summary>
        public GeoPolygon2[] Offset(double distance, OffsetOptions options) =>
            Offset2.Offset(this, distance, options, Tolerance.Global);

        /// <summary>
        /// Grows this polygon by a distance, or shrinks it when the distance is negative, as the options say,
        /// within tolerance.
        /// </summary>
        public GeoPolygon2[] Offset(double distance, OffsetOptions options, Tolerance tolerance) =>
            Offset2.Offset(this, distance, options, tolerance);

        /// <summary>
        /// Gets the region covered by this polygon or another, using default tolerance. See <see cref="Boolean2"/>.
        /// </summary>
        public GeoFace2[] Union(GeoPolygon2 other) => Boolean2.Union(this, other, Tolerance.Global);

        /// <summary>
        /// Gets the region covered by this polygon or another, within tolerance.
        /// </summary>
        public GeoFace2[] Union(GeoPolygon2 other, Tolerance tolerance) => Boolean2.Union(this, other, tolerance);

        /// <summary>
        /// Gets the region covered by both this polygon and another, using default tolerance.
        /// </summary>
        public GeoFace2[] Intersect(GeoPolygon2 other) => Boolean2.Intersect(this, other, Tolerance.Global);

        /// <summary>
        /// Gets the region covered by both this polygon and another, within tolerance.
        /// </summary>
        public GeoFace2[] Intersect(GeoPolygon2 other, Tolerance tolerance) =>
            Boolean2.Intersect(this, other, tolerance);

        /// <summary>
        /// Gets the region of this polygon with another taken out of it, using default tolerance.
        /// </summary>
        public GeoFace2[] Subtract(GeoPolygon2 tool) => Boolean2.Subtract(this, tool, Tolerance.Global);

        /// <summary>
        /// Gets the region of this polygon with another taken out of it, within tolerance.
        /// </summary>
        public GeoFace2[] Subtract(GeoPolygon2 tool, Tolerance tolerance) => Boolean2.Subtract(this, tool, tolerance);

        /// <summary>
        /// Gets the region of this polygon with every one of a set of polygons taken out of it, using default
        /// tolerance.
        /// </summary>
        public GeoFace2[] Subtract(IEnumerable<GeoPolygon2> tools) => Boolean2.Subtract(this, tools, Tolerance.Global);

        /// <summary>
        /// Gets the region of this polygon with every one of a set of polygons taken out of it, within tolerance.
        /// </summary>
        public GeoFace2[] Subtract(IEnumerable<GeoPolygon2> tools, Tolerance tolerance) =>
            Boolean2.Subtract(this, tools, tolerance);

        /// <summary>
        /// Gets the region covered by exactly one of this polygon and another, using default tolerance.
        /// </summary>
        public GeoFace2[] Xor(GeoPolygon2 other) => Boolean2.Xor(this, other, Tolerance.Global);

        /// <summary>
        /// Gets the region covered by exactly one of this polygon and another, within tolerance.
        /// </summary>
        public GeoFace2[] Xor(GeoPolygon2 other, Tolerance tolerance) => Boolean2.Xor(this, other, tolerance);

        /// <summary>
        /// Translates a polygon by a vector.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when the polygon is null.</exception>
        public static GeoPolygon2 operator +(GeoPolygon2 poly, GeoVector2 vector) =>
            (poly ?? throw new ArgumentNullException(nameof(poly))).Translate(vector);

        /// <summary>
        /// Translates a polygon backwards by a vector.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when the polygon is null.</exception>
        public static GeoPolygon2 operator -(GeoPolygon2 poly, GeoVector2 vector) =>
            (poly ?? throw new ArgumentNullException(nameof(poly))).Translate(-vector);

        /// <summary>
        /// Indicates whether the current polygon is equal to another polygon by comparing vertex arrays in order.
        /// </summary>
        /// <param name="other">A polygon to compare with this polygon.</param>
        /// <returns>true if the current polygon is equal to the other parameter; otherwise, false.</returns>
        public bool Equals(GeoPolygon2 other) =>
            other != null && GeoPolyline2.EqualVertices(_vertices, other._vertices);

        /// <summary>
        /// Indicates whether this instance and a specified object are equal.
        /// </summary>
        /// <param name="obj">The object to compare with the current instance.</param>
        /// <returns>true if obj and this instance are the same type and represent the same value; otherwise, false.</returns>
        public override bool Equals(object obj) => obj is GeoPolygon2 other && Equals(other);

        /// <summary>
        /// Returns the hash code for this instance.
        /// </summary>
        /// <returns>A 32-bit signed integer that is the hash code for this instance.</returns>
        public override int GetHashCode() => GeoPolyline2.HashVertices(_vertices);

        /// <summary>
        /// Compares two GeoPolygon2 instances for equality.
        /// </summary>
        /// <param name="left">The first polygon.</param>
        /// <param name="right">The second polygon.</param>
        /// <returns>true if they are equal; otherwise, false.</returns>
        public static bool operator ==(GeoPolygon2 left, GeoPolygon2 right) => Equals(left, right);

        /// <summary>
        /// Compares two GeoPolygon2 instances for inequality.
        /// </summary>
        /// <param name="left">The first polygon.</param>
        /// <param name="right">The second polygon.</param>
        /// <returns>true if they are not equal; otherwise, false.</returns>
        public static bool operator !=(GeoPolygon2 left, GeoPolygon2 right) => !Equals(left, right);

        /// <summary>
        /// Returns the string representation of the polygon.
        /// </summary>
        /// <returns>A string representation of vertex count and area.</returns>
        public override string ToString() =>
            string.Format(CultureInfo.InvariantCulture, "GeoPolygon2[{0} vertices, Area:{1:0.###}]", VertexCount, Area);

        /// <summary>
        /// Puts this polygon of the plane back into space, on the plane of a frame.
        /// </summary>
        /// <param name="frame">The frame it was laid out in.</param>
        /// <returns>The polygon in space.</returns>
        /// <remarks>
        /// Laid in side for side, as <see cref="PlanarMap.ToPolygon3(GeoCoordinateSystem3, GeoPolygon2)"/> lays it: a side
        /// shorter than the global tolerance stays.
        /// </remarks>
        public GeoPolygon3 ToPolygon3(GeoCoordinateSystem3 frame) => PlanarMap.ToPolygon3(frame, this);

        /// <summary>
        /// Applies a transformation to this polygon. A transformation that turns shapes round, a mirror or a negative scaling, reverses the
        /// winding: a polygon that ran counter-clockwise comes back clockwise.
        /// </summary>
        /// <param name="transform">The transformation to apply.</param>
        /// <returns>The transformed polygon.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the transformation is null.</exception>
        /// <remarks>
        /// The polygon is transformed side for side, however short a side, as
        /// <see cref="GeoTransform2.Transform(GeoPolygon2)"/> transforms it.
        /// </remarks>
        public GeoPolygon2 TransformBy(GeoTransform2 transform)
        {
            if (transform == null)
            {
                throw new ArgumentNullException(nameof(transform));
            }

            return transform.Transform(this);
        }

        /// <summary>
        /// Determines whether another polygon encloses the same region, within the default tolerance.
        /// </summary>
        /// <param name="other">The polygon to compare with.</param>
        /// <returns>true if the polygons are the same within tolerance; otherwise, false.</returns>
        public bool IsEqualTo(GeoPolygon2 other) => IsEqualTo(other, Tolerance.Global);

        /// <summary>
        /// Determines whether another polygon encloses the same region, within a tolerance.
        /// </summary>
        /// <param name="other">The polygon to compare with.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true if the polygons are the same within tolerance; otherwise, false.</returns>
        /// <remarks>
        /// Where a loop starts is not part of the shape it encloses, so the comparison tries every rotation
        /// of the other polygon before giving up. The direction it runs in is part of the shape, and two
        /// polygons tracing one region in opposite directions are not equal.
        /// </remarks>
        public bool IsEqualTo(GeoPolygon2 other, Tolerance tolerance)
        {
            if (other is null || _vertices.Length != other._vertices.Length)
            {
                return false;
            }

            int count = _vertices.Length;

            for (int shift = 0; shift < count; shift++)
            {
                bool matched = true;

                for (int i = 0; i < count; i++)
                {
                    if (!_vertices[i].IsEqualTo(other._vertices[(shift + i) % count], tolerance))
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
        /// Chamfers every corner that has room for it, cutting the same distance along both edges.
        /// </summary>
        /// <param name="distance">How far back along each edge the cut is measured.</param>
        /// <returns>The chamfered polygon.</returns>
        public GeoPolygon2 Chamfer(double distance) => Corner2.Chamfer(this, distance);

        /// <summary>
        /// Chamfers every corner that has room for it, cutting the same distance along both edges, within a tolerance.
        /// </summary>
        public GeoPolygon2 Chamfer(double distance, Tolerance tolerance) => Corner2.Chamfer(this, distance, tolerance);

        /// <summary>
        /// Chamfers every corner that has room for it.
        /// </summary>
        /// <param name="distance1">How far back along the edge running into each corner.</param>
        /// <param name="distance2">How far back along the edge running out of it.</param>
        /// <returns>The chamfered polygon.</returns>
        public GeoPolygon2 Chamfer(double distance1, double distance2) => Corner2.Chamfer(this, distance1, distance2);

        /// <summary>
        /// Chamfers every corner that has room for it, within a tolerance.
        /// </summary>
        public GeoPolygon2 Chamfer(double distance1, double distance2, Tolerance tolerance) =>
            Corner2.Chamfer(this, distance1, distance2, tolerance);

        /// <summary>
        /// Chamfers one corner, using the default tolerance.
        /// </summary>
        /// <returns>true if the corner had room for the cut; otherwise, false.</returns>
        public bool TryChamferAt(int index, double distance1, double distance2, out GeoPolygon2 result) =>
            Corner2.TryChamferAt(this, index, distance1, distance2, out result);

        /// <summary>
        /// Chamfers one corner, within a tolerance.
        /// </summary>
        /// <returns>true if the corner had room for the cut; otherwise, false.</returns>
        public bool TryChamferAt(
            int index,
            double distance1,
            double distance2,
            out GeoPolygon2 result,
            Tolerance tolerance
        ) => Corner2.TryChamferAt(this, index, distance1, distance2, out result, tolerance);

        /// <summary>
        /// Rounds every corner of the loop by the same radius.
        /// </summary>
        /// <remarks>
        /// A rounded corner is an arc, so the answer is a <see cref="GeoPolygonArc2"/>: a <see cref="GeoPolygon2"/> cannot hold it.
        /// </remarks>
        public GeoPolygonArc2 Fillet(double radius) => Corner2.Fillet(this, radius);

        /// <summary>
        /// Rounds every corner of the loop by the same radius, within a tolerance.
        /// </summary>
        public GeoPolygonArc2 Fillet(double radius, Tolerance tolerance) => Corner2.Fillet(this, radius, tolerance);

        /// <summary>
        /// Rounds the corners of the loop, one radius each.
        /// </summary>
        public GeoPolygonArc2 Fillet(System.Collections.Generic.IReadOnlyList<double> radii) =>
            Corner2.Fillet(this, radii);

        /// <summary>
        /// Rounds the corners of the loop, one radius each, within a tolerance.
        /// </summary>
        public GeoPolygonArc2 Fillet(System.Collections.Generic.IReadOnlyList<double> radii, Tolerance tolerance) =>
            Corner2.Fillet(this, radii, tolerance);

        /// <summary>
        /// Rounds one corner of the loop; every vertex of a loop is a corner.
        /// </summary>
        public bool TryFilletAt(int index, double radius, out GeoPolygonArc2 result) =>
            Corner2.TryFilletAt(this, index, radius, out result);

        /// <summary>
        /// Rounds one corner of the loop within a tolerance; every vertex of a loop is a corner.
        /// </summary>
        public bool TryFilletAt(int index, double radius, out GeoPolygonArc2 result, Tolerance tolerance) =>
            Corner2.TryFilletAt(this, index, radius, out result, tolerance);

        /// <summary>
        /// Cuts the loop by the straight line through a segment.
        /// </summary>
        /// <remarks>
        /// The segment is read as the whole straight line through it, which is what a plane is to space, so its
        /// length is ignored: a segment crossing half the loop cuts all of it. Left and right are read from the
        /// segment's own direction, so reversing it swaps the two answers and nothing else.
        /// </remarks>
        public bool TrySplitBy(GeoLine2 cutter, out GeoPolygon2[] left, out GeoPolygon2[] right) =>
            Splition2.TrySplitBy(this, cutter, out left, out right);

        /// <summary>
        /// Cuts the loop by the straight line through a segment, within a tolerance.
        /// </summary>
        public bool TrySplitBy(GeoLine2 cutter, out GeoPolygon2[] left, out GeoPolygon2[] right, Tolerance tolerance) =>
            Splition2.TrySplitBy(this, cutter, out left, out right, tolerance);

        /// <summary>
        /// Cuts the loop in two along a chain drawn across it.
        /// </summary>
        /// <remarks>
        /// Both ends of the chain have to sit on the boundary and everything between them has to stay inside,
        /// or nothing is cut. Unlike the line, this cutter is bounded: the pieces keep the chain's own vertices.
        /// </remarks>
        public bool TrySplitBy(GeoPolyline2 cutLine, out GeoPolygon2[] pieces) =>
            Splition2.TrySplitBy(this, cutLine, out pieces);

        /// <summary>
        /// Cuts the loop in two along a chain drawn across it, within a tolerance.
        /// </summary>
        public bool TrySplitBy(GeoPolyline2 cutLine, out GeoPolygon2[] pieces, Tolerance tolerance) =>
            Splition2.TrySplitBy(this, cutLine, out pieces, tolerance);

        /// <summary>
        /// Gets the polygon running the other way round.
        /// </summary>
        /// <returns>The same shape, walked in the other direction.</returns>
        /// <remarks>
        /// Which way a loop runs is what tells its inside from its outside to anything that reads winding,
        /// and it is what decides which way round a pair of chamfer distances goes.
        /// <para>
        /// The polygon is reversed corner for corner, however short a side: at a millionth, the triangle (0, 0), (10, 0),
        /// (10, 10) with every corner cut by 0.0003 reverses to its six corners, where it was put back together within the
        /// global tolerance of a thousandth and came back three.
        /// </para>
        /// </remarks>
        public GeoPolygon2 Reverse()
        {
            var turned = new GeoPoint2[VertexCount];

            for (int i = 0; i < VertexCount; i++)
            {
                turned[i] = this[VertexCount - 1 - i];
            }

            // The same corners, walked the other way: there is nothing to merge.
            return new GeoPolygon2(turned, turned.Length);
        }

        /// <summary>
        /// Builds a spatial index over the edges of this polygon, for asking it many questions.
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
        public Spatial.GeoBvh2 BuildIndex() => Spatial.GeoBvh2.FromPolygon(this);
    }
}
