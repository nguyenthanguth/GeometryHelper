using System;
using System.Collections.Generic;
using System.Globalization;
using GeometryHelper;
using GeometryHelper.Core;
using GeometryHelper.Enums;

namespace GeometryHelper.Geometry
{
    /// <summary>
    /// Represents a 2D region with holes: an outer boundary polygon with polygons cut out of it.
    /// <para>
    /// A face is what a polygon becomes once it has to carry openings: a plate with bolt holes, a slab with a
    /// shaft through it, or the area an outward offset leaves round a courtyard it has closed off. The outer
    /// loop says where the material ends and each hole says where it is missing. It is the plane counterpart
    /// of <c>GeoFace3</c>.
    /// </para>
    /// <para>
    /// The holes are expected to lie inside the boundary and apart from each other, but this is not checked,
    /// for the same reason <see cref="GeoPolygon2"/> does not check that it is simple. Point location reads a
    /// point inside any hole as outside the face.
    /// </para>
    /// </summary>
    public sealed partial class GeoFace2 : IEquatable<GeoFace2>
    {
        private readonly GeoPolygon2[] _holes;

        /// <summary>
        /// Initializes a face with no holes.
        /// </summary>
        /// <param name="boundary">The outer boundary.</param>
        /// <exception cref="ArgumentNullException">Thrown when the boundary is null.</exception>
        public GeoFace2(GeoPolygon2 boundary)
            : this(boundary, null) { }

        /// <summary>
        /// Initializes a face with holes.
        /// </summary>
        /// <param name="boundary">The outer boundary.</param>
        /// <param name="holes">The holes; null is read as none.</param>
        /// <exception cref="ArgumentNullException">Thrown when the boundary is null.</exception>
        /// <exception cref="ArgumentException">Thrown when one of the holes is null.</exception>
        public GeoFace2(GeoPolygon2 boundary, IEnumerable<GeoPolygon2> holes)
        {
            Boundary = boundary ?? throw new ArgumentNullException(nameof(boundary));

            List<GeoPolygon2> kept = new List<GeoPolygon2>();

            if (holes != null)
            {
                foreach (GeoPolygon2 hole in holes)
                {
                    kept.Add(hole ?? throw new ArgumentException("A face cannot carry a null hole.", nameof(holes)));
                }
            }

            _holes = kept.ToArray();

            double area = boundary.Area;
            double length = boundary.Length;

            foreach (GeoPolygon2 hole in _holes)
            {
                area -= hole.Area;
                length += hole.Length;
            }

            // A hole reaching outside the boundary, or two holes overlapping, would drive this below zero.
            // Neither is a face this type promises to handle, and clamping keeps the value usable.
            Area = Math.Max(0.0, area);
            Length = length;
        }

        /// <summary>
        /// Gets the outer boundary of the face.
        /// </summary>
        public GeoPolygon2 Boundary { get; }

        /// <summary>
        /// Gets the read-only list of holes cut out of the face.
        /// </summary>
        public IReadOnlyList<GeoPolygon2> Holes => _holes;

        /// <summary>
        /// Gets the area of the face, with the area of every hole taken off.
        /// </summary>
        public double Area { get; }

        /// <summary>
        /// Gets the total length of the outline: the boundary and the rim of every hole.
        /// </summary>
        public double Length { get; }

        /// <summary>
        /// Creates a copy of this face, boundary and holes included.
        /// </summary>
        public GeoFace2 Clone()
        {
            GeoPolygon2[] copies = new GeoPolygon2[_holes.Length];

            for (int i = 0; i < _holes.Length; i++)
            {
                copies[i] = _holes[i].Clone();
            }

            return new GeoFace2(Boundary.Clone(), copies);
        }

        /// <summary>
        /// Translates the face by a displacement vector.
        /// </summary>
        /// <param name="vector">The displacement vector.</param>
        /// <returns>A new translated face.</returns>
        public GeoFace2 Translate(GeoVector2 vector)
        {
            GeoPolygon2[] moved = new GeoPolygon2[_holes.Length];

            for (int i = 0; i < _holes.Length; i++)
            {
                moved[i] = _holes[i].Translate(vector);
            }

            return new GeoFace2(Boundary.Translate(vector), moved);
        }

        /// <summary>
        /// Rotates the face around a center point by an angle in radians (counter-clockwise).
        /// </summary>
        /// <param name="angleRad">Rotation angle in radians.</param>
        /// <param name="center">Center of rotation.</param>
        /// <returns>A new rotated face.</returns>
        public GeoFace2 RotateBy(double angleRad, GeoPoint2 center)
        {
            GeoPolygon2[] turned = new GeoPolygon2[_holes.Length];

            for (int i = 0; i < _holes.Length; i++)
            {
                turned[i] = _holes[i].RotateBy(angleRad, center);
            }

            return new GeoFace2(Boundary.RotateBy(angleRad, center), turned);
        }

        #region Queries

        /// <summary>
        /// Locates a point relative to this face using default tolerance: inside the material, on the boundary
        /// or the rim of a hole, or outside, which includes inside a hole.
        /// </summary>
        public PointLocation Locate(GeoPoint2 point) => Containment2.Locate(this, point, Tolerance.Global);

        /// <summary>
        /// Locates a point relative to this face within tolerance.
        /// </summary>
        public PointLocation Locate(GeoPoint2 point, Tolerance tolerance) =>
            Containment2.Locate(this, point, tolerance);

        /// <summary>
        /// Checks whether this face holds a point, on its outline included, using default tolerance.
        /// </summary>
        public bool Contains(GeoPoint2 point) => Containment2.Contains(this, point, Tolerance.Global);

        /// <summary>
        /// Checks whether this face holds a point, on its outline included, within tolerance.
        /// </summary>
        public bool Contains(GeoPoint2 point, Tolerance tolerance) => Containment2.Contains(this, point, tolerance);

        #endregion

        #region Offsetting

        /// <summary>
        /// Grows the face by a distance, or shrinks it when the distance is negative, with sharp corners, using
        /// default tolerance. The holes shrink as the boundary grows. See <see cref="Offset2"/>.
        /// </summary>
        public GeoFace2[] Offset(double distance) =>
            Offset2.Offset(this, distance, OffsetOptions.Default, Tolerance.Global);

        /// <summary>
        /// Grows the face by a distance, or shrinks it when the distance is negative, with sharp corners, within
        /// tolerance.
        /// </summary>
        public GeoFace2[] Offset(double distance, Tolerance tolerance) =>
            Offset2.Offset(this, distance, OffsetOptions.Default, tolerance);

        /// <summary>
        /// Grows the face by a distance, or shrinks it when the distance is negative, with the given corners,
        /// using default tolerance.
        /// </summary>
        public GeoFace2[] Offset(double distance, OffsetJoin join) =>
            Offset2.Offset(this, distance, new OffsetOptions(join), Tolerance.Global);

        /// <summary>
        /// Grows the face by a distance, or shrinks it when the distance is negative, with the given corners,
        /// within tolerance.
        /// </summary>
        public GeoFace2[] Offset(double distance, OffsetJoin join, Tolerance tolerance) =>
            Offset2.Offset(this, distance, new OffsetOptions(join), tolerance);

        /// <summary>
        /// Grows the face by a distance, or shrinks it when the distance is negative, as the options say, using
        /// default tolerance.
        /// </summary>
        public GeoFace2[] Offset(double distance, OffsetOptions options) =>
            Offset2.Offset(this, distance, options, Tolerance.Global);

        /// <summary>
        /// Grows the face by a distance, or shrinks it when the distance is negative, as the options say, within
        /// tolerance.
        /// </summary>
        public GeoFace2[] Offset(double distance, OffsetOptions options, Tolerance tolerance) =>
            Offset2.Offset(this, distance, options, tolerance);

        #endregion

        #region Combining

        /// <summary>
        /// Gets the region covered by this face or another, using default tolerance. See <see cref="Boolean2"/>.
        /// </summary>
        public GeoFace2[] Union(GeoFace2 other) => Boolean2.Union(this, other, Tolerance.Global);

        /// <summary>
        /// Gets the region covered by this face or another, within tolerance.
        /// </summary>
        public GeoFace2[] Union(GeoFace2 other, Tolerance tolerance) => Boolean2.Union(this, other, tolerance);

        /// <summary>
        /// Gets the region covered by both this face and another, using default tolerance.
        /// </summary>
        public GeoFace2[] Intersect(GeoFace2 other) => Boolean2.Intersect(this, other, Tolerance.Global);

        /// <summary>
        /// Gets the region covered by both this face and another, within tolerance.
        /// </summary>
        public GeoFace2[] Intersect(GeoFace2 other, Tolerance tolerance) => Boolean2.Intersect(this, other, tolerance);

        /// <summary>
        /// Gets the region of this face with another taken out of it, using default tolerance.
        /// </summary>
        public GeoFace2[] Subtract(GeoFace2 tool) => Boolean2.Subtract(this, tool, Tolerance.Global);

        /// <summary>
        /// Gets the region of this face with another taken out of it, within tolerance.
        /// </summary>
        public GeoFace2[] Subtract(GeoFace2 tool, Tolerance tolerance) => Boolean2.Subtract(this, tool, tolerance);

        /// <summary>
        /// Gets the region of this face with every one of a set of faces taken out of it, using default tolerance.
        /// </summary>
        public GeoFace2[] Subtract(IEnumerable<GeoFace2> tools) => Boolean2.Subtract(this, tools, Tolerance.Global);

        /// <summary>
        /// Gets the region of this face with every one of a set of faces taken out of it, within tolerance.
        /// </summary>
        public GeoFace2[] Subtract(IEnumerable<GeoFace2> tools, Tolerance tolerance) =>
            Boolean2.Subtract(this, tools, tolerance);

        /// <summary>
        /// Gets the region covered by exactly one of this face and another, using default tolerance.
        /// </summary>
        public GeoFace2[] Xor(GeoFace2 other) => Boolean2.Xor(this, other, Tolerance.Global);

        /// <summary>
        /// Gets the region covered by exactly one of this face and another, within tolerance.
        /// </summary>
        public GeoFace2[] Xor(GeoFace2 other, Tolerance tolerance) => Boolean2.Xor(this, other, tolerance);

        #endregion

        #region Splitting

        /// <summary>
        /// Cuts the face by the straight line through a segment.
        /// </summary>
        /// <remarks>
        /// The segment is read as the whole straight line through it, which is what a plane is to space, so its
        /// length is ignored: a segment crossing half the face cuts all of it. Left and right are read from the
        /// segment's own direction, so reversing it swaps the two answers and nothing else.
        /// </remarks>
        public bool TrySplitBy(GeoLine2 cutter, out GeoFace2[] left, out GeoFace2[] right) =>
            Splition2.TrySplitBy(this, cutter, out left, out right);

        /// <summary>
        /// Cuts the face by the straight line through a segment, within a tolerance.
        /// </summary>
        public bool TrySplitBy(GeoLine2 cutter, out GeoFace2[] left, out GeoFace2[] right, Tolerance tolerance) =>
            Splition2.TrySplitBy(this, cutter, out left, out right, tolerance);

        #endregion

        #region Equality

        /// <summary>
        /// Determines whether another face has exactly the same boundary and holes, in the same order.
        /// </summary>
        public bool Equals(GeoFace2 other)
        {
            if (other is null)
            {
                return false;
            }

            if (ReferenceEquals(this, other))
            {
                return true;
            }

            if (!Boundary.Equals(other.Boundary) || _holes.Length != other._holes.Length)
            {
                return false;
            }

            for (int i = 0; i < _holes.Length; i++)
            {
                if (!_holes[i].Equals(other._holes[i]))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Determines whether the specified object is an equal face.
        /// </summary>
        public override bool Equals(object obj) => obj is GeoFace2 other && Equals(other);

        /// <summary>
        /// Returns the hash code for this instance.
        /// </summary>
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = Boundary.GetHashCode();

                foreach (GeoPolygon2 hole in _holes)
                {
                    hash = hash * 31 + hole.GetHashCode();
                }

                return hash;
            }
        }

        /// <summary>
        /// Compares two faces for equality.
        /// </summary>
        public static bool operator ==(GeoFace2 left, GeoFace2 right) => Equals(left, right);

        /// <summary>
        /// Compares two faces for inequality.
        /// </summary>
        public static bool operator !=(GeoFace2 left, GeoFace2 right) => !Equals(left, right);

        #endregion

        /// <summary>
        /// Returns the string representation of the face.
        /// </summary>
        public override string ToString() =>
            string.Format(CultureInfo.InvariantCulture, "GeoFace2[Area:{0:0.###}, Holes:{1}]", Area, _holes.Length);

        /// <summary>
        /// Breaks the face into triangles that each lie within its material, holes left open, using the default
        /// tolerance.
        /// </summary>
        /// <returns>The triangles covering the material, counter-clockwise; none when nothing is left of it.</returns>
        public GeoTriangle2[] TriangulateSurface() => TriangulateSurface(Tolerance.Global);

        /// <summary>
        /// Breaks the face into triangles that each lie within its material, holes left open, within a tolerance.
        /// </summary>
        /// <param name="tolerance">The tolerance deciding what counts as no area, and how near two rings may come.</param>
        /// <returns>
        /// The triangles covering the material, counter-clockwise whichever way the face runs; none when nothing is left
        /// of it.
        /// </returns>
        /// <remarks>
        /// A hole is never covered over: holes that touch or overlap are taken together, and one reaching past the
        /// boundary takes away only what it covers. A hole enclosing no area takes nothing away.
        /// <para>
        /// The triangles keep the shape's own corners while its rings stand apart, as
        /// <see cref="GeoFace3.TriangulateSurface(Tolerance)"/> keeps them, a concave boundary followed rather than spanned.
        /// Rings that come within the point tolerance of each other, or cross, are read as the booleans read them and cut
        /// into strips at their corners instead: those triangles still lie within the material, but meet its edges at
        /// points of their own as well.
        /// </para>
        /// </remarks>
        public GeoTriangle2[] TriangulateSurface(Tolerance tolerance) => Triangulation2.Triangulate(this, tolerance);

        /// <summary>
        /// Breaks the face into faces of a kind, using the default tolerance. A grid needs the size of its cells, which
        /// <see cref="ToMesh(Meshing.MeshOptions)"/> takes.
        /// </summary>
        /// <param name="kind">The kind of faces.</param>
        /// <returns>The mesh; one with no faces when there is no area.</returns>
        /// <exception cref="ArgumentException">Thrown for <see cref="Meshing.MeshKind.Grid"/>, which needs the size of its cells.</exception>
        public Meshing.GeoMesh2 ToMesh(Meshing.MeshKind kind) =>
            Meshing.Mesh2.ToMesh(this, Meshing.Mesh2.OptionsFor(kind), Tolerance.Global);

        /// <summary>
        /// Breaks the face into faces as the options say, using the default tolerance.
        /// </summary>
        /// <param name="options">How to break it up.</param>
        /// <returns>The mesh; one with no faces when there is no area.</returns>
        public Meshing.GeoMesh2 ToMesh(Meshing.MeshOptions options) =>
            Meshing.Mesh2.ToMesh(this, options, Tolerance.Global);

        /// <summary>
        /// Breaks the face into faces as the options say, within a tolerance: triangles, the cells of a grid, strips or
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
        /// Its holes are left open: a cell of a grid holding one whole is split across, through the middle of it.
        /// </remarks>
        public Meshing.GeoMesh2 ToMesh(Meshing.MeshOptions options, Tolerance tolerance) =>
            Meshing.Mesh2.ToMesh(this, options, tolerance);

        /// <summary>
        /// Puts this face of the plane back into space, holes and all, on the plane of a frame.
        /// </summary>
        /// <param name="frame">The frame it was laid out in.</param>
        /// <returns>The face in space.</returns>
        /// <remarks>
        /// Laid in side for side, as <see cref="PlanarMap.ToFace3(GeoCoordinateSystem3, GeoFace2)"/> lays it: a side of the
        /// boundary or of a hole shorter than the global tolerance stays.
        /// </remarks>
        public GeoFace3 ToFace3(GeoCoordinateSystem3 frame) => PlanarMap.ToFace3(frame, this);

        /// <summary>
        /// Gets the centroid of the face: the centroid of its boundary with its holes taken out, so a plate
        /// balances at this point whatever has been cut from it.
        /// </summary>
        /// <remarks>
        /// A face whose holes cancel its boundary has no centroid to give, and its boundary centroid is
        /// returned instead rather than a division by zero.
        /// <para>
        /// The holes are weighed however small the face: the square 0.001 by 0.001 with a hole 0.0004 by 0.0004 in its
        /// corner, of 8.4E-7 square units, balances at (0.000538, 0.000538), where an area of a millionth or less was
        /// taken for none and the boundary's centroid, (0.0005, 0.0005), given. Only a face whose area is lost in the
        /// rounding of the areas it is worked out from has none.
        /// </para>
        /// </remarks>
        public GeoPoint2 Centroid
        {
            get
            {
                double boundaryArea = Boundary.Area;
                GeoPoint2 boundaryCentroid = Boundary.Centroid;
                double area = boundaryArea;
                double x = boundaryCentroid.X * area;
                double y = boundaryCentroid.Y * area;
                double rounding = Boundary.GetAreaRounding();
                double whole = area;

                foreach (GeoPolygon2 hole in _holes)
                {
                    double holeArea = hole.Area;
                    GeoPoint2 holeCentroid = hole.Centroid;
                    area -= holeArea;
                    x -= holeCentroid.X * holeArea;
                    y -= holeCentroid.Y * holeArea;
                    rounding += hole.GetAreaRounding();
                    whole += holeArea;
                }

                // An area no larger than the rounding (or driven negative by overlapping holes) is none.
                if (!(area > rounding + GeoPolygon2.HalfUlp * (_holes.Length + 1) * whole))
                {
                    return boundaryCentroid;
                }

                // Only switch to coordinates shifted to the boundary centroid when far from the origin, under heavy
                // area cancellation, or when the direct weighted sum overflows, keeping ordinary faces bit-for-bit identical.
                if (_holes.Length > 0)
                {
                    double span = Math.Sqrt(boundaryArea);
                    double far = Math.Max(Math.Abs(boundaryCentroid.X), Math.Abs(boundaryCentroid.Y));

                    if (
                        !Guard.IsFinite(x)
                        || !Guard.IsFinite(y)
                        || far > 1E5 * span
                        || (whole > 16.0 * area && far > 16.0 * span)
                    )
                    {
                        double dx = 0.0;
                        double dy = 0.0;

                        foreach (GeoPolygon2 hole in _holes)
                        {
                            double holeArea = hole.Area;
                            GeoPoint2 holeCentroid = hole.Centroid;
                            dx -= (holeCentroid.X - boundaryCentroid.X) * holeArea;
                            dy -= (holeCentroid.Y - boundaryCentroid.Y) * holeArea;
                        }

                        if (Guard.IsFinite(dx) && Guard.IsFinite(dy))
                        {
                            return new GeoPoint2(boundaryCentroid.X + dx / area, boundaryCentroid.Y + dy / area);
                        }

                        dx = 0.0;
                        dy = 0.0;

                        foreach (GeoPolygon2 hole in _holes)
                        {
                            double share = hole.Area / area;
                            GeoPoint2 holeCentroid = hole.Centroid;
                            dx -= (holeCentroid.X - boundaryCentroid.X) * share;
                            dy -= (holeCentroid.Y - boundaryCentroid.Y) * share;
                        }

                        return new GeoPoint2(boundaryCentroid.X + dx, boundaryCentroid.Y + dy);
                    }
                }
                else if (!Guard.IsFinite(x) || !Guard.IsFinite(y))
                {
                    return boundaryCentroid;
                }

                return new GeoPoint2(x / area, y / area);
            }
        }

        /// <summary>
        /// Applies a transformation to this face. Its holes come with it.
        /// </summary>
        /// <param name="transform">The transformation to apply.</param>
        /// <returns>The transformed face.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the transformation is null.</exception>
        /// <remarks>
        /// The boundary and each hole are transformed side for side, however short a side, as
        /// <see cref="GeoTransform2.Transform(GeoPolygon2)"/> transforms a polygon.
        /// </remarks>
        public GeoFace2 TransformBy(GeoTransform2 transform)
        {
            if (transform == null)
            {
                throw new ArgumentNullException(nameof(transform));
            }

            return transform.Transform(this);
        }

        /// <summary>
        /// Determines whether another face covers the same region, within the default tolerance.
        /// </summary>
        /// <param name="other">The face to compare with.</param>
        /// <returns>true if the faces are the same within tolerance; otherwise, false.</returns>
        public bool IsEqualTo(GeoFace2 other) => IsEqualTo(other, Tolerance.Global);

        /// <summary>
        /// Determines whether another face covers the same region, within a tolerance.
        /// </summary>
        /// <param name="other">The face to compare with.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true if the faces are the same within tolerance; otherwise, false.</returns>
        /// <remarks>
        /// The order the holes are held in is not part of the shape, so each hole of this face is matched
        /// against an unclaimed hole of the other.
        /// </remarks>
        public bool IsEqualTo(GeoFace2 other, Tolerance tolerance)
        {
            if (other is null || _holes.Length != other._holes.Length)
            {
                return false;
            }

            if (!Boundary.IsEqualTo(other.Boundary, tolerance))
            {
                return false;
            }

            int count = _holes.Length;

            if (count == 0)
            {
                return true;
            }

            if (count == 1)
            {
                return _holes[0].IsEqualTo(other._holes[0], tolerance);
            }

            // Maximum bipartite matching (Kuhn's augmenting path): independent of hole order and symmetric.
            int[] owner = new int[count];
            for (int i = 0; i < count; i++)
            {
                owner[i] = -1;
            }

            // 0 = unchecked, 1 = not equal, 2 = equal.
            byte[,] compatible = new byte[count, count];

            for (int left = 0; left < count; left++)
            {
                bool[] visited = new bool[count];

                if (!TryMatchHole(left, _holes, other._holes, tolerance, owner, compatible, visited))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool TryMatchHole(
            int left,
            GeoPolygon2[] leftHoles,
            GeoPolygon2[] rightHoles,
            Tolerance tolerance,
            int[] owner,
            byte[,] compatible,
            bool[] visited
        )
        {
            for (int right = 0; right < rightHoles.Length; right++)
            {
                if (visited[right])
                {
                    continue;
                }

                byte state = compatible[left, right];

                if (state == 0)
                {
                    state = leftHoles[left].IsEqualTo(rightHoles[right], tolerance) ? (byte)2 : (byte)1;
                    compatible[left, right] = state;
                }

                if (state != 2)
                {
                    continue;
                }

                visited[right] = true;

                if (
                    owner[right] < 0
                    || TryMatchHole(owner[right], leftHoles, rightHoles, tolerance, owner, compatible, visited)
                )
                {
                    owner[right] = left;
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Builds a spatial index over the boundary of this face, the rim of every hole included, for asking it many questions.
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
        public Spatial.GeoBvh2 BuildIndex() => Spatial.GeoBvh2.FromFace(this);
    }
}
