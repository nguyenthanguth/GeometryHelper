using System;
using System.Collections.Generic;
using System.Globalization;
using GeometryHelper;
using GeometryHelper.Core;
using GeometryHelper.Enums;

namespace GeometryHelper.Geometry
{
    /// <summary>
    /// Represents a 3D solid body as the set of faces bounding it, with optional openings carved out.
    /// <para>
    /// The faces are expected to be wound so their normals point out of the body, and to close it without
    /// gaps. Neither is enforced, because checking costs a full pass over every edge and most solids come
    /// from a modeller that already guarantees it; <see cref="IsClosed()"/> is there for the ones that do
    /// not. What the guarantees buy is <see cref="GetVolume()"/> and <see cref="Contains(GeoPoint3)"/>: both
    /// read the body as a filled region and neither means anything for a shell with a hole in it.
    /// </para>
    /// <para>
    /// An opening is a whole solid subtracted from this one — a duct through a slab, a recess in a
    /// footing. It is not the same thing as a hole in a <see cref="GeoFace3"/>, which is flat and belongs
    /// to a single face.
    /// </para>
    /// </summary>
    public sealed partial class GeoSolid3 : IEquatable<GeoSolid3>
    {
        private readonly GeoFace3[] _faces;
        private readonly GeoSolid3[] _openings;
        private readonly GeoAabb3 _box;

        // The material last cut for the openings, kept so that measuring the body every way costs one cut; see
        // GetMaterial. Written whole or not at all, so a reader sees one cut or none.
        private volatile MaterialCut _material;

        // The openings last cut into the body at once, each opening's planes cutting the cells its box reaches, kept so that
        // a boolean asking whether that cut comes out open does not cut it again; see Boolean3.FirstCut. Written whole or not
        // at all, as the material is.
        private volatile Boolean3.AtOnceCut _atOnce;

        // The regions the gap to a face is measured with, one slot to a face, each made when first asked; see RegionOf.
        private Core.Gap3.Region[] _regions;

        // Whether TurnOutwards found this body, its openings and all, wound outwards already, or made it so: every
        // boolean asks, and a prepared body is asked once for each pair it is in. The body cannot change, so neither
        // can the answer.
        private volatile bool _woundOutwards;

        // Whether Shells3.Closes last read this body closed, and within which tolerance: a boolean asks of its result, and
        // asked below the rounding of what it is handed again (see Boolean3.HoldsUpOpen), so a body made by one boolean and
        // handed to the next is read once. Written whole or not at all, and the body cannot change, so neither can the answer.
        private volatile ClosesWithin _closes;

        // The body moved into the frame it is asked where a point, a ray, a segment or a line stands against it, where it
        // stands far out; see Boolean3.FarBody. Its frame is set by its box alone, so it is made once, whole or not at all.
        private volatile Boolean3.FarBody _far;

        /// <summary>
        /// Gets the read-only list of faces bounding the solid.
        /// </summary>
        public IReadOnlyList<GeoFace3> Faces => _faces;

        /// <summary>
        /// Gets the read-only list of solids carved out of this one.
        /// </summary>
        public IReadOnlyList<GeoSolid3> Openings => _openings;

        /// <summary>
        /// Initializes a solid from its bounding faces.
        /// </summary>
        /// <param name="faces">The faces bounding the solid; at least four are needed to close a volume.</param>
        /// <exception cref="ArgumentNullException">Thrown when the sequence is null.</exception>
        /// <exception cref="ArgumentException">Thrown when fewer than four faces are given, or one is null.</exception>
        public GeoSolid3(IEnumerable<GeoFace3> faces)
            : this(faces, null) { }

        /// <summary>
        /// Initializes a solid from its bounding faces and the solids carved out of it.
        /// </summary>
        /// <param name="faces">The faces bounding the solid.</param>
        /// <param name="openings">The solids to subtract; null is read as none.</param>
        public GeoSolid3(IEnumerable<GeoFace3> faces, IEnumerable<GeoSolid3> openings)
        {
            if (faces == null)
            {
                throw new ArgumentNullException(nameof(faces));
            }

            List<GeoFace3> keptFaces = new List<GeoFace3>();

            foreach (GeoFace3 face in faces)
            {
                if (face == null)
                {
                    throw new ArgumentException("A solid cannot carry a null face.", nameof(faces));
                }

                keptFaces.Add(face);
            }

            // Four is the smallest number of flat faces that can enclose a volume, as a tetrahedron does.
            if (keptFaces.Count < 4)
            {
                throw new ArgumentException("A solid must have at least 4 faces to enclose a volume.", nameof(faces));
            }

            List<GeoSolid3> keptOpenings = new List<GeoSolid3>();

            if (openings != null)
            {
                foreach (GeoSolid3 opening in openings)
                {
                    if (opening == null)
                    {
                        throw new ArgumentException("A solid cannot carry a null opening.", nameof(openings));
                    }

                    keptOpenings.Add(opening);
                }
            }

            _faces = keptFaces.ToArray();
            _openings = keptOpenings.ToArray();

            GeoAabb3 box = GeoAabb3.Empty;

            foreach (GeoFace3 face in _faces)
            {
                box = box.Union(face.GetAabb());
            }

            _box = box;
        }

        /// <summary>
        /// Initializes a solid directly from face arguments.
        /// </summary>
        public GeoSolid3(params GeoFace3[] faces)
            : this((IEnumerable<GeoFace3>)faces, null) { }

        /// <summary>
        /// Creates a copy of this solid, faces and openings included.
        /// </summary>
        public GeoSolid3 Clone()
        {
            GeoFace3[] faces = new GeoFace3[_faces.Length];
            for (int i = 0; i < _faces.Length; i++)
            {
                faces[i] = _faces[i].Clone();
            }

            GeoSolid3[] openings = new GeoSolid3[_openings.Length];
            for (int i = 0; i < _openings.Length; i++)
            {
                openings[i] = _openings[i].Clone();
            }

            return new GeoSolid3(faces, openings);
        }

        /// <summary>
        /// Gets this solid with the given openings carved out of it.
        /// </summary>
        /// <param name="openings">The solids to subtract, added to any this solid already carries.</param>
        public GeoSolid3 WithOpenings(IEnumerable<GeoSolid3> openings)
        {
            if (openings == null)
            {
                throw new ArgumentNullException(nameof(openings));
            }

            List<GeoSolid3> combined = new List<GeoSolid3>(_openings);
            combined.AddRange(openings);

            return new GeoSolid3(_faces, combined);
        }

        /// <summary>
        /// Gets this solid wound outwards, its openings too: every face turned over where the whole surface faces into
        /// the body.
        /// </summary>
        /// <returns>This solid itself where nothing had to be turned, so that the same body back says it was the right way out.</returns>
        /// <remarks>
        /// Which way a closed surface is wound is the sign of the volume it encloses: positive where its faces face out
        /// of it. A modeller can hand a body over the other way round, and a mirror turns every face over. The measures
        /// read a body either way the same, but the booleans, the cuts and where two bodies lie against each other read
        /// the winding, and turn their bodies so first. The faces of a surface that does not close are turned by the same
        /// sign, which there says little. The answer is kept with the body, so asking again costs nothing.
        /// </remarks>
        public GeoSolid3 TurnOutwards()
        {
            if (_woundOutwards)
            {
                return this;
            }

            bool turn = GetSignedVolume() < 0.0;
            var openings = new List<GeoSolid3>(_openings.Length);
            bool changed = turn;

            foreach (GeoSolid3 opening in _openings)
            {
                GeoSolid3 outwards = opening.TurnOutwards();
                openings.Add(outwards);
                changed |= !ReferenceEquals(outwards, opening);
            }

            if (!changed)
            {
                _woundOutwards = true;
                return this;
            }

            var faces = new List<GeoFace3>(_faces.Length);

            foreach (GeoFace3 face in _faces)
            {
                faces.Add(turn ? face.Flip() : face);
            }

            return new GeoSolid3(faces, openings) { _woundOutwards = true };
        }

        /// <summary>
        /// Gets what <see cref="Shells3.Closes"/> last read of this body, where it was asked within the tolerance given; null
        /// where it was last asked within another, or never.
        /// </summary>
        internal bool? ClosesAsLastRead(Tolerance tolerance)
        {
            ClosesWithin closes = _closes;
            return closes != null && closes.Tolerance == tolerance ? closes.Closes : (bool?)null;
        }

        /// <summary>
        /// Keeps what <see cref="Shells3.Closes"/> read of this body within a tolerance.
        /// </summary>
        internal void KeepCloses(Tolerance tolerance, bool closes) => _closes = new ClosesWithin(tolerance, closes);

        /// <summary>
        /// What <see cref="Shells3.Closes"/> read of a body, and within which tolerance.
        /// </summary>
        private sealed class ClosesWithin
        {
            public ClosesWithin(Tolerance tolerance, bool closes)
            {
                Tolerance = tolerance;
                Closes = closes;
            }

            public Tolerance Tolerance { get; }

            public bool Closes { get; }
        }

        #region Measurements

        /// <summary>
        /// Gets the total area of the bounding faces, the openings not cut out.
        /// </summary>
        /// <remarks>
        /// Each face's area as its outline gives it: the area of the material where the body has no openings, and the
        /// quick way to it that <see cref="GetSurfaceArea(Tolerance)"/> takes then. Where it has openings, the faces run
        /// straight across them and this is no area of anything; only the material is.
        /// </remarks>
        internal double GrossSurfaceArea
        {
            get
            {
                double total = 0.0;

                foreach (GeoFace3 face in _faces)
                {
                    total += face.Area;
                }

                return total;
            }
        }

        /// <summary>
        /// Gets the volume the bounding faces enclose, the openings not cut out.
        /// </summary>
        /// <remarks>
        /// This is the divergence theorem: the volume of a closed body equals a sum over its surface, and
        /// for a flat-faced body that sum is one signed tetrahedron per triangle, taken back to the world
        /// origin. Where the origin sits makes no difference to the total as long as the surface closes —
        /// the parts outside the body cancel — which is why no reference point has to be chosen. The
        /// result is reported unsigned so that faces wound inwards give the same answer as faces wound
        /// outwards; a shell that does not close gives a number with no meaning either way.
        /// <para>
        /// Each face is taken as the fan of its boundary from its first corner, which is exact for a flat face and the
        /// quickest, and the way Tekla Structures reports a part's volume. It is the volume of the material where the
        /// body has no openings, and the quick way to it that <see cref="GetVolume(Tolerance)"/> takes then; where it has
        /// openings, it is no volume of anything, the openings not taken out.
        /// </para>
        /// </remarks>
        internal double GrossVolume => Math.Abs(GetSignedVolume());

        /// <summary>
        /// Gets the signed volume enclosed by the bounding faces, the openings not cut out. It is positive when the face
        /// normals point outwards and negative when they point inwards: which way the body is wound, which
        /// <see cref="TurnOutwards"/> sets right, and not a volume of anything with openings.
        /// </summary>
        internal double GetSignedVolume()
        {
            GeoPoint3 apex = GetReferencePoint();
            double total = 0.0;

            foreach (GeoFace3 face in _faces)
            {
                total += SumTetrahedra(face.Triangulate(), apex);

                // A hole in a face is material that is not there, so its contribution is removed. The
                // holes are wound the same way as the boundary, so subtracting is what reverses them.
                foreach (GeoPolygon3 hole in face.Holes)
                {
                    total -= SumTetrahedra(hole.Triangulate(), apex);
                }
            }

            return total;
        }

        /// <summary>
        /// Gets a point on the body for the tetrahedra to be measured from.
        /// </summary>
        /// <remarks>
        /// The sum works out the same wherever the apex is put, because the parts of each tetrahedron
        /// reaching outside the body cancel. That is true of the arithmetic, not of the floating point:
        /// a body a kilometre from the origin measured against the origin builds tetrahedra of about
        /// 1e18 that have to cancel down to a volume of about 100, and around three per cent of the
        /// answer is lost in the cancelling. Measuring from a corner of the body instead keeps every
        /// tetrahedron the size of the body itself, and there is nothing left to cancel away.
        /// </remarks>
        private GeoPoint3 GetReferencePoint() => _faces[0].Boundary[0];

        /// <summary>
        /// Sums the signed volumes of the tetrahedra spanning a given apex and each triangle.
        /// </summary>
        private static double SumTetrahedra(GeoTriangle3[] triangles, GeoPoint3 apex)
        {
            double total = 0.0;

            foreach (GeoTriangle3 triangle in triangles)
            {
                GeoVector3 a = apex.GetVectorTo(triangle.A);
                GeoVector3 b = apex.GetVectorTo(triangle.B);
                GeoVector3 c = apex.GetVectorTo(triangle.C);

                total += a.TripleProduct(b, c) / 6.0;
            }

            return total;
        }

        /// <summary>
        /// Gets the centroid of the bounding faces, ignoring the openings: the material's where there are none, as
        /// <see cref="GetCentroid(Tolerance)"/> gives it.
        /// </summary>
        /// <remarks>
        /// Each surface triangle is taken with the world origin as the apex of a tetrahedron, exactly as
        /// <see cref="GetSignedVolume"/> does, and the centroids of those tetrahedra are averaged by
        /// signed volume. The parts reaching outside the body carry negative volume and cancel, so the
        /// answer does not depend on where the origin is. A body with no volume has no centroid to
        /// average, and the centroid of its vertices comes back instead.
        /// </remarks>
        internal GeoPoint3 GrossCentroid => GetGrossCentroid(Tolerance.Global);

        /// <summary>
        /// Gets the centroid of the bounding faces, ignoring the openings, judging a body with no volume within a
        /// tolerance.
        /// </summary>
        internal GeoPoint3 GetGrossCentroid(Tolerance tolerance)
        {
            // Measured from a corner of the body rather than from the world origin, for the reason
            // GetReferencePoint gives: far from the origin the sum otherwise cancels away its own
            // accuracy. The offset is added back at the end.
            GeoPoint3 apex = GetReferencePoint();

            double totalVolume = 0.0;
            double x = 0.0;
            double y = 0.0;
            double z = 0.0;

            foreach (GeoFace3 face in _faces)
            {
                Add(face.Triangulate(), 1.0);

                // A hole in a face is material that is not there, and is wound as the boundary is, so
                // it is taken away as the volume takes it away.
                foreach (GeoPolygon3 hole in face.Holes)
                {
                    Add(hole.Triangulate(), -1.0);
                }
            }

            void Add(GeoTriangle3[] triangles, double sign)
            {
                foreach (GeoTriangle3 triangle in triangles)
                {
                    GeoVector3 a = apex.GetVectorTo(triangle.A);
                    GeoVector3 b = apex.GetVectorTo(triangle.B);
                    GeoVector3 c = apex.GetVectorTo(triangle.C);

                    double volume = sign * a.TripleProduct(b, c) / 6.0;

                    // The fourth vertex of each tetrahedron is the apex, which sits at the origin of
                    // these vectors, so it adds nothing and the centroid is a quarter of the way
                    // along the other three.
                    totalVolume += volume;
                    x += volume * (a.X + b.X + c.X) * 0.25;
                    y += volume * (a.Y + b.Y + c.Y) * 0.25;
                    z += volume * (a.Z + b.Z + c.Z) * 0.25;
                }
            }

            // The total is a volume, so it is judged against a length tolerance cubed. Against
            // double.Epsilon only an exactly zero total would fall back, and a shell that nearly
            // closes on itself can leave one small enough to overflow the division yet far above
            // that.
            double point = tolerance.EqualPoint;
            double volumeEpsilon = point * point * point;

            if (Math.Abs(totalVolume) <= volumeEpsilon)
            {
                return GetVertexAverage();
            }

            return apex.Add(new GeoVector3(x / totalVolume, y / totalVolume, z / totalVolume));
        }

        /// <summary>
        /// Gets the plain average of every boundary vertex, the fallback for a body with no volume.
        /// </summary>
        private GeoPoint3 GetVertexAverage()
        {
            double x = 0.0;
            double y = 0.0;
            double z = 0.0;
            int count = 0;

            foreach (GeoFace3 face in _faces)
            {
                foreach (GeoPoint3 vertex in face.Boundary.Vertices)
                {
                    x += vertex.X;
                    y += vertex.Y;
                    z += vertex.Z;
                    count++;
                }
            }

            return count == 0 ? GeoPoint3.Origin : new GeoPoint3(x / count, y / count, z / count);
        }

        /// <summary>
        /// Gets the axis-aligned bounding box enclosing this solid.
        /// </summary>
        /// <remarks>
        /// The box of the faces, measured once when the body is made: the body cannot change, and cutting it or
        /// placing a point against it asks for the box of every piece and every opening, again and again. The
        /// openings are not in it, since they only take material away.
        /// </remarks>
        public GeoAabb3 GetAabb() => _box;

        /// <summary>
        /// Breaks every face into triangles, giving the surface of the solid as a triangle mesh, using
        /// the default tolerance.
        /// </summary>
        public GeoTriangle3[] Triangulate() => Triangulate(Tolerance.Global);

        /// <summary>
        /// Runs the faces that share a plane and an edge together into single faces.
        /// </summary>
        public GeoSolid3 MergeCoplanarFaces() => Core.Merge3.CoplanarFaces(this);

        /// <summary>
        /// Runs the faces that share a plane and an edge together into single faces, within a tolerance.
        /// </summary>
        /// <param name="tolerance">The tolerance deciding what counts as one plane and one edge.</param>
        /// <returns>The body with each coplanar, adjoining group of faces replaced by one face.</returns>
        /// <remarks>
        /// This is the other direction from <see cref="Triangulate()"/>: it turns a triangulated skin back
        /// into the flat panels it stands for, which is worth doing to a body read out of a mesh format
        /// before anything is measured against its faces one at a time. The openings are simplified with the
        /// outer surface, and a body whose faces cannot be reduced below four comes back as it was, since
        /// fewer than four flat faces cannot enclose a volume.
        /// </remarks>
        public GeoSolid3 MergeCoplanarFaces(Tolerance tolerance) => Core.Merge3.CoplanarFaces(this, tolerance);

        /// <summary>
        /// Breaks every face into triangles, giving the surface of the solid as a triangle mesh, within a
        /// tolerance.
        /// </summary>
        /// <param name="tolerance">The tolerance deciding what counts as a degenerate triangle.</param>
        /// <remarks>
        /// Every triangle lies within the material of the face it came from: a concave face is followed rather
        /// than spanned, and a hole cut in a face is left open.
        /// <para>
        /// <b>The openings are not meshed, and so this is not the boundary of the material when there are
        /// any.</b> They are whole bodies subtracted from this one rather than holes in its faces, so a plate
        /// with a bolt hole meshes its top face as a whole square. Anything that reads the mesh as where the
        /// material ends — clash detection, ray casting, distance — wants
        /// <see cref="TriangulateSurface(Tolerance)"/>, which cuts the openings in first. For a body without
        /// openings the two are the same mesh.
        /// </para>
        /// <para>
        /// A face thinner than the tolerance is a seam at it and has no triangles: a slab 100 by 100 and 0.0008 thick,
        /// built within 1E-5, is 12 triangles at 1E-5 but 4 at 0.001, its four sides gone, and a Debug line in
        /// <see cref="GeometryHelperLog"/> says how many faces were left out whole and how much area they had; a face meshed
        /// in part is not counted. The mesh is then open edge by edge but closed within the tolerance: the top and the
        /// bottom meet along every edge where the sides were, and those 4 triangles leave 8 edges with no triangle on the
        /// other side. A mesh closed edge by edge is had at the tolerance the body was built within: the slab's 12 triangles
        /// at 1E-5.
        /// </para>
        /// <para>
        /// A triangle is left out only when it has no width, its corners on a line within a millionth of the point
        /// tolerance. Each half of a small face 0.002 by 0.002 has its <see cref="GeoTriangle3.Normal"/> and its
        /// <see cref="GeoTriangle3.GetPlane()"/>, and reads as a face, where they threw; one thinner than the point tolerance,
        /// 100 by 0.0008, has <see cref="GeoTriangle3.IsDegenerate(Tolerance)"/> true, its height over its longest side being
        /// within it, and keeps its normal all the same.
        /// </para>
        /// </remarks>
        public GeoTriangle3[] Triangulate(Tolerance tolerance)
        {
            GeoTriangle3[] triangles = TriangulateQuietly(tolerance, out int left, out double leftArea);

            if (left > 0)
            {
                GeometryHelperLog.Debug(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "GeoSolid3.Triangulate: {0} of {1} faces, {2:G6} square units, thinner than the tolerance of {3:G6}, were left out of the mesh whole.",
                        left,
                        _faces.Length,
                        leftArea,
                        tolerance.EqualPoint
                    )
                );
            }

            return triangles;
        }

        /// <summary>
        /// Breaks every face into triangles as <see cref="Triangulate(Tolerance)"/> does, and counts the faces it left out whole
        /// instead of saying so, for the library's own questions, which ask of a body that may be valid at a tolerance wider than
        /// one of its faces and have nothing to tell the caller.
        /// </summary>
        internal GeoTriangle3[] TriangulateQuietly(Tolerance tolerance) => TriangulateQuietly(tolerance, out _, out _);

        private GeoTriangle3[] TriangulateQuietly(Tolerance tolerance, out int left, out double leftArea)
        {
            List<GeoTriangle3> triangles = new List<GeoTriangle3>();
            left = 0;
            leftArea = 0.0;

            foreach (GeoFace3 face in _faces)
            {
                GeoTriangle3[] pieces = face.TriangulateSurface(tolerance);
                triangles.AddRange(pieces);

                // A face with an area and no triangle is one thinner than the tolerance, read as a seam of it.
                if (pieces.Length == 0 && face.Area > tolerance.EqualPoint * 1E-6 * face.Boundary.Length)
                {
                    left++;
                    leftArea += face.Area;
                }
            }

            return triangles.ToArray();
        }

        /// <summary>
        /// Meshes the surface of the material, with every opening cut in first.
        /// </summary>
        public GeoTriangle3[] TriangulateSurface() => TriangulateSurface(Tolerance.Global);

        /// <summary>
        /// Meshes the surface of the material, with every opening cut in first, within a tolerance.
        /// </summary>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>
        /// The triangles of the material's boundary: the outer faces with the parts over each opening taken
        /// away, and the walls of each opening where they run through the body. Empty when the openings take
        /// all of the material.
        /// </returns>
        /// <remarks>
        /// This is the mesh to read as where the material ends, as <see cref="GeoFace3.TriangulateSurface()"/>
        /// is for a face. For a body without openings it is <see cref="Triangulate(Tolerance)"/>; with them,
        /// it costs cutting the openings in, so a body asked many questions is better cut once with
        /// <see cref="TryCutOpenings(out GeoSolid3, Tolerance)"/> and the result kept.
        /// <para>
        /// The mesh can hold triangles with no normal at the global tolerance, from small faces of the body: take a
        /// triangle's normal from <see cref="GeoTriangle3.GetAreaVector()"/>, not <see cref="GeoTriangle3.Normal"/>; see
        /// <see cref="Triangulate(Tolerance)"/> for which. A face thinner than
        /// the tolerance is left out whole, and a Debug line in <see cref="GeometryHelperLog"/> says so; see
        /// <see cref="Triangulate(Tolerance)"/>. The mesh is then open edge by edge but closed within the tolerance: a slab
        /// thinner than the tolerance has its top and bottom meet along every edge where its sides were.
        /// </para>
        /// <para>
        /// Asked at a point tolerance below the rounding of the coordinates, a quadrillionth of the largest of them, nought
        /// among them, the openings are cut within that rounding, as <see cref="TryCutOpenings(out GeoSolid3, Tolerance)"/>
        /// cuts them: at nought, a plate 200 by 100 by 3 turned about in space, with a hole 20 by 20 through it, was meshed
        /// into triangles holding 29 999.99, its bottom lost, where it holds 58 800.
        /// </para>
        /// </remarks>
        public GeoTriangle3[] TriangulateSurface(Tolerance tolerance) =>
            Boolean3.MaterialToRead(this, Openings, tolerance)?.Triangulate(tolerance) ?? new GeoTriangle3[0];

        /// <summary>
        /// Cuts the body into cells as the options say, along the world's axes, using the default tolerance.
        /// </summary>
        /// <param name="options">How each axis of the grid is divided, the joint, and the snap distance.</param>
        /// <returns>The grid of cells.</returns>
        public Meshing.GeoCellGrid3 ToCells(Meshing.CellOptions3 options) =>
            Meshing.Mesh3.ToCells(this, options, Meshing.MeshPlacement3.World, Tolerance.Global);

        /// <summary>
        /// Cuts the body into cells as the options say, along the world's axes, within a tolerance.
        /// </summary>
        /// <param name="options">How each axis of the grid is divided, the joint, and the snap distance.</param>
        /// <param name="tolerance">The tolerance it is cut within: which cells are whole, and the least a cut is snapped by.</param>
        /// <returns>The grid of cells.</returns>
        public Meshing.GeoCellGrid3 ToCells(Meshing.CellOptions3 options, Tolerance tolerance) =>
            Meshing.Mesh3.ToCells(this, options, Meshing.MeshPlacement3.World, tolerance);

        /// <summary>
        /// Cuts the body into cells as the options say, its grid standing as the placement says, using the default
        /// tolerance.
        /// </summary>
        /// <param name="options">How each axis of the grid is divided, the joint, and the snap distance.</param>
        /// <param name="placement">Which way the grid's axes run, and where a cell starts.</param>
        /// <returns>The grid of cells.</returns>
        public Meshing.GeoCellGrid3 ToCells(Meshing.CellOptions3 options, Meshing.MeshPlacement3 placement) =>
            Meshing.Mesh3.ToCells(this, options, placement, Tolerance.Global);

        /// <summary>
        /// Cuts the body into cells as the options say, its grid standing as the placement says, within a tolerance: blocks,
        /// bays, lifts or bars, each a closed body of what the body holds of the cell.
        /// </summary>
        /// <param name="options">How each axis of the grid is divided, the joint, and the snap distance.</param>
        /// <param name="placement">Which way the grid's axes run, and where a cell starts.</param>
        /// <param name="tolerance">The tolerance it is cut within: which cells are whole, and the least a cut is snapped by.</param>
        /// <returns>The grid of cells.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the options or the placement are null.</exception>
        /// <exception cref="ArgumentException">
        /// Thrown when the body is not closed, a cell is no larger than the point tolerance along an axis it divides, or the grid would lay more
        /// cells than a grid may have.
        /// </exception>
        public Meshing.GeoCellGrid3 ToCells(
            Meshing.CellOptions3 options,
            Meshing.MeshPlacement3 placement,
            Tolerance tolerance
        ) => Meshing.Mesh3.ToCells(this, options, placement, tolerance);

        /// <summary>
        /// Cuts every opening into this body, giving one without openings whose faces are the surface of its
        /// material.
        /// </summary>
        public bool TryCutOpenings(out GeoSolid3 material) => Boolean3.TryCutOpenings(this, out material);

        /// <summary>
        /// Cuts every opening into this body, giving one without openings whose faces are the surface of its
        /// material, within a tolerance.
        /// </summary>
        /// <param name="material">
        /// The body with its openings cut in, or this body when it has none; null when the method returns false.
        /// </param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>
        /// true when some material is left; false when the openings take all of it, or when the cut cannot be worked out,
        /// or will not close, which is logged.
        /// </returns>
        /// <remarks>
        /// <para>
        /// Every question this library asks of a body takes its openings into account already. Cutting them in
        /// is for a body that will be asked <b>many</b> questions: the queries that need it do the cutting each
        /// time, of the openings near the question, and a caller checking one plate against a hundred bolts is
        /// better off cutting the plate once and asking the result — the same bargain as <see cref="BuildIndex()"/>.
        /// The body keeps only the cut its measures take, <see cref="GetVolume(Tolerance)"/> and the rest.
        /// </para>
        /// <para>
        /// The answer is the body's material, closed as <see cref="Validate(Tolerance)"/> reads it where the body and its
        /// openings are: an opening drawn past a face, as a through hole usually is, takes off only what lies in the body.
        /// The openings are cut in at once; where that leaves the material open it is welded within the tolerance, or
        /// failing that the openings are taken out one at a time by a difference. They are taken out so too where a plane of
        /// an opening runs through the body and will not cut it, leaving a piece part in the opening and part out of it,
        /// which cut in at once would be kept or dropped whole. Cut in together, each opening keeps or loses a skin the
        /// tolerance thin as it would cut in alone: twelve boxes hidden 0.01 inside the faces of a plate 300 by 200 by 12, one
        /// 1.7E-7 deeper than the tolerance and another 5.7E-6 nearer the faces, cut within a hundredth, came back valid and
        /// holding 9.68 cubic millimetres more than the most its skins can leave, the plane of the deeper box's floor having cut
        /// a skin off the whole plate that the nearer kept over and under it; it loses its skins now, as it does measured by
        /// <see cref="GetVolume(Tolerance)"/>. What the differences leave is refused where it is not valid,
        /// and each reads a corner as on a plane within the planar tolerance and the rounding of the coordinates, a
        /// trillionth of their size, as cutting in at once does: a plate 300 by 200 by 12 with twelve blind holes ending the
        /// tolerance under its top, to a few bits, turned and far from the origin, came back wound two ways at its top within
        /// a thousandth, and the method returned true; it comes back valid, holding 666 657.36, eleven holes through and one
        /// under a skin 0.0010002 thick. At a tolerance at or above the rounding of the coordinates, a
        /// welded cut can hold a little more or less than <see cref="GetVolume(Tolerance)"/> measures, no more than the
        /// tolerance times the area of the openings: a plate 300 by 200 by 12 with twelve blind holes ending 0.011 under
        /// its top, turned and far from the origin, cut within a hundredth, holds 0.028 cubic millimetres more.
        /// </para>
        /// <para>
        /// Where walls of two openings, or of an opening and the body, stand apart within the tolerance of one plane and
        /// further apart than a trillionth of the size of the coordinates, the openings are cut within a finer tolerance,
        /// between the gap of those walls and the most that walls meeting within the tolerance, or a face off flat, stand off
        /// one plane, where the body and its openings close within it, and what that gives is taken where it closes within the
        /// tolerance asked: the plane of an opening cuts the whole of what it reaches, and a plane of another within the
        /// tolerance of it was read as that plane, however far away: an L 100 by 80 by 50, a million out, with two blind
        /// openings 27 apart whose walls stood 0.0009 apart across it, cut within a thousandth, held 153 674.08 where it
        /// holds 153 673.56, the second opening's wall cut in the plane of the first's, and with the openings the other way
        /// round 153 673.30. Walls that meet are made one plane, as before.
        /// </para>
        /// <para>
        /// Where the point tolerance is below the rounding of the coordinates, a quadrillionth of the largest of them, nought
        /// among them, the openings are cut within that rounding, as the queries read them; a planar tolerance below it with a
        /// point tolerance that is not cuts as it did. Where cutting them in together leaves the material open they are cut in
        /// one at a time, each kept only where it closes, not taken out by a difference, which within the rounding came back
        /// closed and wrong, and corners the cut leaves a rounding apart are made one where that closes the material within
        /// the tolerance given. Cut at nought, a plate 200 by 100 by 3 turned about in space, with a hole 20 by 20 through
        /// it, came back as a shell of 7 faces, its bottom lost, and was said to be cut; it comes back closed, holding
        /// 58 800. Openings that touch or overlap each other or lie flush with a face are refused more often at nought than
        /// they were cut wrong: of 120 plates with a hole flush with each face, 34 are refused. What comes back can be valid
        /// at the default tolerance and not at the rounding, for slivers a rounding thin, and
        /// <see cref="TryGetVolume(out double, Tolerance)"/> at nought can still refuse it where corners stand further
        /// apart than the rounding. The measures of a body with openings, <see cref="GetVolume(Tolerance)"/>,
        /// <see cref="TryGetVolume(out double, Tolerance)"/>, <see cref="GetSurfaceArea(Tolerance)"/> and
        /// <see cref="GetCentroid(Tolerance)"/>, read the material this method gives: at nought that plate measures
        /// 58 800, where it measured 60 000, its hole not taken out, and <c>TryGetVolume</c> said that could be trusted.
        /// </para>
        /// <para>
        /// A body far out, as <see cref="GetVolume(Tolerance)"/> says, is moved near the origin with its openings, by whole
        /// coordinates, cut there, and its material moved back: each corner of the body or of an opening it keeps comes back as
        /// it was given, to the bit, and only the corners the cut makes are rounded, once. Where it stood, walls of openings a
        /// fraction of the tolerance apart were cut in one plane: the L 100 by 80 by 50 that <c>GetVolume</c> measures a
        /// thousand million out came back holding 153 732.16 within a thousandth, 0.52 too much, the far wall of one opening
        /// cut in the plane of the other's; it holds 153 731.64 now, to 3E-5.
        /// </para>
        /// </remarks>
        public bool TryCutOpenings(out GeoSolid3 material, Tolerance tolerance) =>
            Boolean3.TryCutOpenings(this, out material, tolerance);

        #endregion

        #region Queries

        /// <summary>
        /// Checks whether the boundary closes without gaps, using the default tolerance.
        /// </summary>
        public bool IsClosed() => IsClosed(Tolerance.Global);

        /// <summary>
        /// Checks whether the boundary closes without gaps, within a tolerance.
        /// </summary>
        /// <remarks>
        /// <para>
        /// A closed surface has every stretch of every edge shared by an even number of faces. One face on a
        /// stretch is an open rim and three are a fin standing off the surface; two close it, and so do four
        /// where two blocks meet along an edge — watertight, and measuring and holding points as they should.
        /// Hole rims count as edges like any other, since in a closed body they are shared with the surface
        /// lining the cavity behind them.
        /// </para>
        /// <para>
        /// The edges are matched as <see cref="Validate(Tolerance)"/> matches them, so the two agree on every body but a
        /// speck: by overlap along a line within the tolerance, stretch by stretch, so that a long edge beside two short ones,
        /// which merging coplanar faces and the booleans both leave behind, is matched stretch by stretch; two copies of an
        /// edge whose ends lie within the tolerance of each other are matched however little of them lies along the other, the
        /// one no longer than the tolerance kept with the other where its own loop has an edge longer than the tolerance, and
        /// left out, as every edge that short is otherwise, where it is a speck's; and a body whose edges pair to a
        /// sixty-fourth of the tolerance is settled on a grid, in time linear in its corners. A
        /// body with no edge longer than the tolerance, a speck, is not closed here, where <c>Validate</c>, finding no
        /// stretch open, calls it closed and not valid, enclosing nothing.
        /// </para>
        /// <para>
        /// A gap no wider than the point tolerance mostly reads closed and a wider one open: a cube of 100 whose top stands
        /// 0.0005 over the tops of its sides is closed within a thousandth, placed anywhere, and one whose top stands 0.0015
        /// over them is open. A gap of a thousandth is so to a few bits either way, 100.001 less 100 being
        /// 0.001 000 000 000 004 8, and reads as the rounding has it. Edges matched along one line are matched one after
        /// another, so a gap wider than the tolerance is closed where other edges lie in it within the tolerance of either
        /// side: that cube with a box of 1 standing against each of its sides half way up the gap reads closed, and valid,
        /// though its top stands 0.0015 clear of its sides. So too a short copy of a side of a hole, kept with it, cuts the
        /// open side into stretches no longer than the tolerance: a speck in each side of a hole 0.0019 across keeps none of
        /// its edges and leaves the hole open, but a sliver face with an edge longer than the tolerance lying across such a side
        /// can still hide it. Below the rounding of the coordinates, a quadrillionth of the
        /// largest of the whole body's, not of each part, the edges are matched within that rounding, so that at a tolerance
        /// of nought a cube turned in space, and the union of two such boxes made within a thousandth, are closed.
        /// </para>
        /// <para>
        /// The booleans, the weld, the cutting and <see cref="TryGetVolume(out double, Tolerance)"/> read the bodies they work
        /// on otherwise, the ends of the edges matched first and within the tolerance given, as this did: two corners 0.0015
        /// apart were one where a corner lay between them, and with a speck of a face at each corner of that top half way up
        /// the cube read closed, and open with the specks given last. What a boolean makes is taken as closed where the
        /// tolerance given, unraised, reads it closed along lines, so that the two differ on a body closed only to the
        /// rounding or by twin edges no longer than about the tolerance. <see cref="Meshing.Mesh3"/> cuts into cells only a body
        /// closed both ways.
        /// </para>
        /// </remarks>
        public bool IsClosed(Tolerance tolerance) =>
            Shells3.HasEdges(_faces, tolerance) && Shells3.ClosesAsRead(this, tolerance);

        /// <summary>
        /// Checks whether the boundary closes, the ends of the edges matched first, each to the first corner seen within the
        /// tolerance of it, as <see cref="IsClosed(Tolerance)"/> read it before: the reading the booleans, the cutting and
        /// the contact take of the bodies they work on to choose their way, the weld to decide what it hands back, and
        /// <see cref="TryGetVolume(out double, Tolerance)"/> and the material cut for the measures to decide what they trust.
        /// </summary>
        /// <remarks>
        /// Matched so, two corners a tolerance and a half apart are one where a corner lies between them, and the body is
        /// called closed where <see cref="Validate(Tolerance)"/> reads it open; and a body closed only to the rounding of
        /// its coordinates, at a tolerance below it, is open here where <c>IsClosed</c> calls it closed. What a boolean
        /// makes is taken as closed only where <see cref="Shells3.Closes"/> reads it so. Where an edge is not used exactly
        /// twice, the edges are matched by overlap along a line, stretch by stretch.
        /// </remarks>
        internal bool ClosesByCorners(Tolerance tolerance)
        {
            VertexWelder welder = new VertexWelder(tolerance);
            Dictionary<long, int> edgeCounts = new Dictionary<long, int>(PackedKeys.Instance);

            foreach (GeoFace3 face in _faces)
            {
                CountRingEdges(face.Boundary, welder, edgeCounts);

                // The rim of a hole is boundary too, and in a closed body it is shared with whatever
                // surface lines the cavity: the wall of a shaft through a plate meets the plate along the
                // rims at each end. Leaving the rims out would report every hollow body as open.
                foreach (GeoPolygon3 hole in face.Holes)
                {
                    CountRingEdges(hole, welder, edgeCounts);
                }
            }

            if (edgeCounts.Count == 0)
            {
                return false;
            }

            foreach (int count in edgeCounts.Values)
            {
                if (count != 2)
                {
                    return Shells3.ClosesUp(_faces, tolerance);
                }
            }

            return true;
        }

        /// <summary>
        /// Checks the faces of the solid, using the default tolerance.
        /// </summary>
        public SolidValidation3 Validate() => Validate(Tolerance.Global);

        /// <summary>
        /// Checks the faces of the solid within a tolerance: where they do not close, where faces meeting on an edge run
        /// it the same way, which way they are wound, and the short edges, thin faces, faces out of flat and edges four
        /// faces meet on that are worth knowing about.
        /// </summary>
        /// <param name="tolerance">The tolerance edges are matched within, as <see cref="IsClosed(Tolerance)"/> matches them.</param>
        /// <returns>Whether the faces bound a body, and each thing found, with where it is.</returns>
        /// <remarks>
        /// <see cref="IsClosed(Tolerance)"/> answers yes or no; this says where. A body a boolean cut within five hundredths
        /// and found open within a hundredth shows the stretches it is open along and the faces on them, so the corners that
        /// are one point to one face and two to another can be read off. The openings are bodies of their own, and are
        /// checked by asking them.
        /// <code>
        /// part.TrySubtract(cutter, out GeoSolid3 rest, new Tolerance(0.05, 0.01, Tolerance.DefaultEqualAngleRad, 0.05));
        /// SolidValidation3 check = rest.Validate(); // within the default tolerance, a thousandth
        ///
        /// if (!check.IsValid)
        /// {
        ///     foreach (SolidIssue3 issue in check.Issues)
        ///     {
        ///         Console.WriteLine(issue); // SolidIssue3[OpenEdge 0.0134 long at (1250, 300, 2700), face 12; 1 one way, 0 the other]
        ///     }
        /// }
        /// </code>
        /// </remarks>
        public SolidValidation3 Validate(Tolerance tolerance) => SolidValidation3.Of(this, tolerance, true);

        /// <summary>
        /// Checks the faces of the solid as <see cref="Validate(Tolerance)"/> does, the edges matched within the tolerance
        /// given and by overlap only, as the booleans, the closing and the takeoff read what they work on; see
        /// <see cref="Shells3.Closes"/>.
        /// </summary>
        internal SolidValidation3 ValidateForWork(Tolerance tolerance) => SolidValidation3.Of(this, tolerance, false);

        /// <summary>
        /// Checks whether the boundary closes both as <see cref="IsClosed(Tolerance)"/> reads it and by its corners, as the
        /// bodies a boolean works on are read (<see cref="ClosesByCorners"/>): what the cells of a mesh are cut from.
        /// </summary>
        /// <remarks>
        /// Closed only to the rounding of its coordinates, at a tolerance of nought, the union of two turned boxes was cut
        /// into no cell at all, 1 835 000 cubic millimetres lost; it is refused, as it was.
        /// </remarks>
        internal bool ClosesBothWays(Tolerance tolerance) => IsClosed(tolerance) && ClosesByCorners(tolerance);

        /// <summary>
        /// Tallies how many times each edge of one ring is used, matching vertices within a tolerance.
        /// </summary>
        private static void CountRingEdges(GeoPolygon3 ring, VertexWelder welder, Dictionary<long, int> edgeCounts)
        {
            for (int i = 0; i < ring.EdgeCount; i++)
            {
                GeoLine3 edge = ring.GetEdgeAt(i);

                int from = welder.GetIndex(edge.StartPoint);
                int to = welder.GetIndex(edge.EndPoint);

                if (from == to)
                {
                    continue;
                }

                // The key ignores direction, because the two faces meeting on an edge traverse it in
                // opposite directions when they are wound consistently.
                long key = from < to ? ((long)from << 32) | (uint)to : ((long)to << 32) | (uint)from;

                edgeCounts.TryGetValue(key, out int count);
                edgeCounts[key] = count + 1;
            }
        }

        /// <summary>
        /// Locates a point relative to this solid, using the default tolerance.
        /// </summary>
        /// <remarks>A point on the wall of an opening is <see cref="PointLocation.OnSide"/> only where material stands across the wall; see <see cref="Containment3.Locate(GeoSolid3, GeoPoint3, Tolerance)"/>.</remarks>
        public PointLocation Locate(GeoPoint3 point) => Containment3.Locate(this, point);

        /// <summary>
        /// Locates a point relative to this solid, within a tolerance.
        /// </summary>
        /// <remarks>A point on the wall of an opening is <see cref="PointLocation.OnSide"/> only where material stands across the wall; see <see cref="Containment3.Locate(GeoSolid3, GeoPoint3, Tolerance)"/>.</remarks>
        public PointLocation Locate(GeoPoint3 point, Tolerance tolerance) =>
            Containment3.Locate(this, point, tolerance);

        /// <summary>
        /// Checks whether this solid holds a point, using the default tolerance.
        /// </summary>
        public bool Contains(GeoPoint3 point) => Containment3.Contains(this, point);

        /// <summary>
        /// Checks whether this solid holds a point, within a tolerance.
        /// </summary>
        public bool Contains(GeoPoint3 point, Tolerance tolerance) => Containment3.Contains(this, point, tolerance);

        /// <summary>
        /// Moves the solid by a vector.
        /// </summary>
        /// <param name="vector">How far to move it, and which way.</param>
        /// <returns>The solid in its new place.</returns>
        /// <exception cref="ArgumentException">
        /// Thrown when the vector is not finite: the solid would have vertices of NaN or infinity, which its faces refuse.
        /// </exception>
        public GeoSolid3 Translate(GeoVector3 vector)
        {
            Guard.Argument(vector.IsValid, nameof(vector), Guard.NotFiniteVector);

            return TransformBy(GeoTransform3.Translation(vector));
        }

        /// <summary>
        /// Applies a transformation to every face and opening.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when the transformation is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the transformation has an entry that is not a finite number.</exception>
        /// <remarks>
        /// Each face is transformed as <see cref="GeoFace3.TransformBy(GeoTransform3)"/> transforms it. The block 100 by
        /// 70 by 40 whose top is 0.0009 off flat, scaled by 10 or by 1 000 and turned, stays closed with its volume times
        /// the cube of the scale, and stretched ten times upwards with its volume ten times, where it was refused as not
        /// flat.
        /// </remarks>
        public GeoSolid3 TransformBy(GeoTransform3 transform)
        {
            if (transform == null)
            {
                throw new ArgumentNullException(nameof(transform));
            }

            Guard.Argument(transform.IsFinite, nameof(transform), Guard.NotFiniteTransform);

            return TransformBy(transform, transform.ReadCarrying());
        }

        /// <summary>
        /// Applies a transformation whose carrying is read already, once for the body, its faces and its openings.
        /// </summary>
        private GeoSolid3 TransformBy(GeoTransform3 transform, in GeoTransform3.Carrying carrying)
        {
            GeoFace3[] faces = new GeoFace3[_faces.Length];
            for (int i = 0; i < _faces.Length; i++)
            {
                faces[i] = _faces[i].TransformBy(transform, carrying);
            }

            GeoSolid3[] openings = new GeoSolid3[_openings.Length];
            for (int i = 0; i < _openings.Length; i++)
            {
                openings[i] = _openings[i].TransformBy(transform, carrying);
            }

            return new GeoSolid3(faces, openings);
        }

        /// <summary>
        /// Splits this solid by a plane, using the default tolerance.
        /// </summary>
        /// <remarks>
        /// The body may be concave and its faces may carry holes. Openings are carried into whichever
        /// half they fall in, and one straddling the plane is cut along with the body. A body that closes as
        /// <see cref="Validate(Tolerance)"/> reads it comes apart into two halves that close so too, or the method returns
        /// false: a hull 20 across cut 0.0011 inside a face, at the default tolerance, gives a slab of 0.022 cubic
        /// millimetres, closed.
        /// </remarks>
        public bool TrySplitBy(GeoPlane3 cutter, out GeoSolid3 above, out GeoSolid3 below) =>
            Splition3.TrySplitBy(this, cutter, out above, out below);

        /// <summary>
        /// Splits this solid by a plane, within a tolerance.
        /// </summary>
        /// <remarks>
        /// The body may be concave and its faces may carry holes. Openings are carried into whichever
        /// half they fall in, and one straddling the plane is cut along with the body. A body that closes as
        /// <see cref="Validate(Tolerance)"/> reads it comes apart into two halves that close so too, or the method returns
        /// false: a hull 20 across cut 0.0011 inside a face, at the default tolerance, gives a slab of 0.022 cubic
        /// millimetres, closed.
        /// </remarks>
        public bool TrySplitBy(GeoPlane3 cutter, out GeoSolid3 above, out GeoSolid3 below, Tolerance tolerance) =>
            Splition3.TrySplitBy(this, cutter, out above, out below, tolerance);

        /// <summary>
        /// Joins this solid with another, using the default tolerance.
        /// </summary>
        public bool TryUnion(GeoSolid3 other, out GeoSolid3 result) => Boolean3.TryUnion(this, other, out result);

        /// <summary>
        /// Joins this solid with another, within a tolerance.
        /// </summary>
        public bool TryUnion(GeoSolid3 other, out GeoSolid3 result, Tolerance tolerance) =>
            Boolean3.TryUnion(this, other, out result, tolerance);

        /// <summary>
        /// Joins this solid with another, saying how it came out, using the default tolerance.
        /// </summary>
        public bool TryUnion(GeoSolid3 other, out GeoSolid3 result, out BooleanOutcome outcome) =>
            Boolean3.TryUnion(this, other, out result, out outcome);

        /// <summary>
        /// Joins this solid with another, within a tolerance, saying how it came out; see
        /// <see cref="Boolean3.TryUnion(GeoSolid3, GeoSolid3, out GeoSolid3, Tolerance, out BooleanOutcome)"/>.
        /// </summary>
        public bool TryUnion(GeoSolid3 other, out GeoSolid3 result, Tolerance tolerance, out BooleanOutcome outcome) =>
            Boolean3.TryUnion(this, other, out result, tolerance, out outcome);

        /// <summary>
        /// Joins this solid with another as the options say, saying how it came out; see
        /// <see cref="Boolean3.TryUnion(GeoSolid3, GeoSolid3, out GeoSolid3, SolidBooleanOptions, out BooleanOutcome)"/>.
        /// </summary>
        public bool TryUnion(
            GeoSolid3 other,
            out GeoSolid3 result,
            SolidBooleanOptions options,
            out BooleanOutcome outcome
        ) => Boolean3.TryUnion(this, other, out result, options, out outcome);

        /// <summary>
        /// Gets the part this solid shares with another, using the default tolerance.
        /// </summary>
        public bool TryIntersect(GeoSolid3 other, out GeoSolid3 result) =>
            Boolean3.TryIntersect(this, other, out result);

        /// <summary>
        /// Gets the part this solid shares with another, within a tolerance.
        /// </summary>
        public bool TryIntersect(GeoSolid3 other, out GeoSolid3 result, Tolerance tolerance) =>
            Boolean3.TryIntersect(this, other, out result, tolerance);

        /// <summary>
        /// Gets the part this solid shares with another, saying how it came out, using the default tolerance.
        /// </summary>
        public bool TryIntersect(GeoSolid3 other, out GeoSolid3 result, out BooleanOutcome outcome) =>
            Boolean3.TryIntersect(this, other, out result, out outcome);

        /// <summary>
        /// Gets the part this solid shares with another, within a tolerance, saying how it came out; see
        /// <see cref="Boolean3.TryIntersect(GeoSolid3, GeoSolid3, out GeoSolid3, Tolerance, out BooleanOutcome)"/>.
        /// </summary>
        public bool TryIntersect(
            GeoSolid3 other,
            out GeoSolid3 result,
            Tolerance tolerance,
            out BooleanOutcome outcome
        ) => Boolean3.TryIntersect(this, other, out result, tolerance, out outcome);

        /// <summary>
        /// Gets the part this solid shares with another as the options say, saying how it came out; see
        /// <see cref="Boolean3.TryIntersect(GeoSolid3, GeoSolid3, out GeoSolid3, SolidBooleanOptions, out BooleanOutcome)"/>.
        /// </summary>
        public bool TryIntersect(
            GeoSolid3 other,
            out GeoSolid3 result,
            SolidBooleanOptions options,
            out BooleanOutcome outcome
        ) => Boolean3.TryIntersect(this, other, out result, options, out outcome);

        /// <summary>
        /// Gets every separate region this body shares with another, one body each.
        /// </summary>
        /// <remarks>
        /// <see cref="TryIntersect(GeoSolid3, out GeoSolid3)"/> gives the shared region as one body; this gives one
        /// per clash, which is what a report wants — a beam through two separate plates clashes twice. Empty when
        /// the two share no volume, and two bodies that only touch share none.
        /// </remarks>
        public GeoSolid3[] Intersect(GeoSolid3 other) => Boolean3.Intersect(this, other);

        /// <summary>
        /// Gets every separate region this body shares with another, one body each, within a tolerance.
        /// </summary>
        public GeoSolid3[] Intersect(GeoSolid3 other, Tolerance tolerance) =>
            Boolean3.Intersect(this, other, tolerance);

        /// <summary>
        /// Splits this body into the pieces of material that do not touch.
        /// </summary>
        /// <remarks>
        /// Two blocks sharing only an edge or a corner share no volume, so they are two pieces. A cavity stays with
        /// the piece around it, and each opening goes with every piece it reaches.
        /// </remarks>
        public GeoSolid3[] SplitShells() => Boolean3.SplitShells(this);

        /// <summary>
        /// Splits this body into the pieces of material that do not touch, within a tolerance.
        /// </summary>
        public GeoSolid3[] SplitShells(Tolerance tolerance) => Boolean3.SplitShells(this, tolerance);

        /// <summary>
        /// Gets the patches where this body and another lie against each other, face to face.
        /// </summary>
        /// <remarks>
        /// Two bodies that only touch share no volume, so <see cref="Intersect(GeoSolid3)"/> is empty and
        /// <see cref="CollidesWith(GeoSolid3)"/> is true, and neither says where. This says where: the area where a
        /// face of each lies in one plane, facing the other. Only contact with area is a patch — two bodies meeting
        /// along an edge or at a point have none, and <c>CollidesWith</c> is what reports them.
        /// </remarks>
        public bool TryGetContact(GeoSolid3 other, out GeoFace3[] contact) =>
            Boolean3.TryGetContact(this, other, out contact);

        /// <summary>
        /// Gets the patches where this body and another lie against each other, face to face, within a tolerance.
        /// </summary>
        public bool TryGetContact(GeoSolid3 other, out GeoFace3[] contact, Tolerance tolerance) =>
            Boolean3.TryGetContact(this, other, out contact, tolerance);

        /// <summary>
        /// Takes another solid out of this one, using the default tolerance.
        /// </summary>
        public bool TrySubtract(GeoSolid3 tool, out GeoSolid3 result) => Boolean3.TrySubtract(this, tool, out result);

        /// <summary>
        /// Takes another solid out of this one, within a tolerance.
        /// </summary>
        public bool TrySubtract(GeoSolid3 tool, out GeoSolid3 result, Tolerance tolerance) =>
            Boolean3.TrySubtract(this, tool, out result, tolerance);

        /// <summary>
        /// Takes another solid out of this one, saying how it came out, using the default tolerance.
        /// </summary>
        public bool TrySubtract(GeoSolid3 tool, out GeoSolid3 result, out BooleanOutcome outcome) =>
            Boolean3.TrySubtract(this, tool, out result, out outcome);

        /// <summary>
        /// Takes another solid out of this one, within a tolerance, saying how it came out; see
        /// <see cref="Boolean3.TrySubtract(GeoSolid3, GeoSolid3, out GeoSolid3, Tolerance, out BooleanOutcome)"/>.
        /// </summary>
        public bool TrySubtract(
            GeoSolid3 tool,
            out GeoSolid3 result,
            Tolerance tolerance,
            out BooleanOutcome outcome
        ) => Boolean3.TrySubtract(this, tool, out result, tolerance, out outcome);

        /// <summary>
        /// Takes another solid out of this one as the options say, saying how it came out; see
        /// <see cref="Boolean3.TrySubtract(GeoSolid3, GeoSolid3, out GeoSolid3, SolidBooleanOptions, out BooleanOutcome)"/>.
        /// </summary>
        public bool TrySubtract(
            GeoSolid3 tool,
            out GeoSolid3 result,
            SolidBooleanOptions options,
            out BooleanOutcome outcome
        ) => Boolean3.TrySubtract(this, tool, out result, options, out outcome);

        /// <summary>
        /// Takes bodies out of this solid one after another as the options say, each result checked, and says what it
        /// did; see <see cref="Boolean3.TrySubtractAll(GeoSolid3, IEnumerable{GeoSolid3}, out GeoSolid3, SolidBooleanOptions, out SubtractReport)"/>.
        /// </summary>
        public bool TrySubtractAll(
            IEnumerable<GeoSolid3> tools,
            out GeoSolid3 result,
            SolidBooleanOptions options,
            out SubtractReport report
        ) => Boolean3.TrySubtractAll(this, tools, out result, options, out report);

        /// <summary>
        /// Takes bodies out of this solid one after another as the options say, each result checked, and closes a cut that
        /// would be skipped where that can be done and the body closed holds what the cut can leave; see
        /// <see cref="Boolean3.TrySubtractAll(GeoSolid3, IEnumerable{GeoSolid3}, out GeoSolid3, SolidBooleanOptions, SolidClosingOptions, out SubtractReport)"/>.
        /// </summary>
        public bool TrySubtractAll(
            IEnumerable<GeoSolid3> tools,
            out GeoSolid3 result,
            SolidBooleanOptions options,
            SolidClosingOptions closing,
            out SubtractReport report
        ) => Boolean3.TrySubtractAll(this, tools, out result, options, closing, out report);

        #endregion

        #region Equality

        /// <summary>
        /// Determines whether another solid has exactly the same faces and openings, in the same order.
        /// </summary>
        public bool Equals(GeoSolid3 other)
        {
            if (other is null)
            {
                return false;
            }

            if (ReferenceEquals(this, other))
            {
                return true;
            }

            if (_faces.Length != other._faces.Length || _openings.Length != other._openings.Length)
            {
                return false;
            }

            for (int i = 0; i < _faces.Length; i++)
            {
                if (!_faces[i].Equals(other._faces[i]))
                {
                    return false;
                }
            }

            for (int i = 0; i < _openings.Length; i++)
            {
                if (!_openings[i].Equals(other._openings[i]))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Determines whether the specified object is equal to the current solid.
        /// </summary>
        public override bool Equals(object obj) => obj is GeoSolid3 other && Equals(other);

        /// <summary>
        /// Returns the hash code for this instance.
        /// </summary>
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = 17;

                foreach (GeoFace3 face in _faces)
                {
                    hash = hash * 31 + face.GetHashCode();
                }

                foreach (GeoSolid3 opening in _openings)
                {
                    hash = hash * 31 + opening.GetHashCode();
                }

                return hash;
            }
        }

        /// <summary>
        /// Compares whether this solid equals another using the default tolerance.
        /// </summary>
        public bool IsEqualTo(GeoSolid3 other) => IsEqualTo(other, Tolerance.Global);

        /// <summary>
        /// Compares whether this solid equals another within a tolerance, ignoring the order the faces are
        /// listed in.
        /// </summary>
        /// <remarks>
        /// The order of faces on a solid carries no meaning — the same box built starting from a different
        /// face is the same box — so the faces are matched up rather than compared position by position.
        /// The matching is greedy and quadratic, which is fine for the face counts a flat-faced solid has.
        /// </remarks>
        public bool IsEqualTo(GeoSolid3 other, Tolerance tolerance)
        {
            if (other is null || _faces.Length != other._faces.Length || _openings.Length != other._openings.Length)
            {
                return false;
            }

            bool[] matchedFaces = new bool[_faces.Length];

            foreach (GeoFace3 face in _faces)
            {
                bool found = false;

                for (int i = 0; i < other._faces.Length; i++)
                {
                    if (!matchedFaces[i] && face.IsEqualTo(other._faces[i], tolerance))
                    {
                        matchedFaces[i] = true;
                        found = true;
                        break;
                    }
                }

                if (!found)
                {
                    return false;
                }
            }

            bool[] matchedOpenings = new bool[_openings.Length];

            foreach (GeoSolid3 opening in _openings)
            {
                bool found = false;

                for (int i = 0; i < other._openings.Length; i++)
                {
                    if (!matchedOpenings[i] && opening.IsEqualTo(other._openings[i], tolerance))
                    {
                        matchedOpenings[i] = true;
                        found = true;
                        break;
                    }
                }

                if (!found)
                {
                    return false;
                }
            }

            return true;
        }

        #endregion

        /// <summary>
        /// Returns a string that represents the current solid.
        /// </summary>
        /// <remarks>
        /// The volume is the faces' alone, which is the material's where there are no openings. Where there are, it is
        /// called the gross volume: cutting them out is a boolean, and no work for a string a debugger shows.
        /// </remarks>
        public override string ToString()
        {
            return _openings.Length == 0
                ? $"Solid3(Faces: {_faces.Length}, Volume: {GrossVolume:0.###})"
                : $"Solid3(Faces: {_faces.Length}, Openings: {_openings.Length}, GrossVolume: {GrossVolume:0.###})";
        }

        #region Combining with a body

        /// <summary>
        /// Joins this body to a box.
        /// </summary>
        /// <remarks>A box is read as the body it bounds, which is exact: six flat faces, no fitting and no approximation. The answer is a <see cref="GeoSolid3"/> because a boolean of two boxes is hardly ever a box. A box flat on some axis, or no thicker than the point tolerance on two, bounds no body, and the answer is false: the box 100 by 0.000002 by 0.000002 joined to a cube 40 on a side it runs through was given the cube alone, its two ends lost.</remarks>
        public bool TryUnion(GeoObb3 other, out GeoSolid3 result) => TryUnion(other, out result, Tolerance.Global);

        /// <summary>
        /// Joins this body to a box, within a tolerance.
        /// </summary>
        /// <param name="other">The box.</param>
        /// <param name="result">The body the two make, or nothing where they make none.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true when the two made a body; otherwise, false.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the box is null.</exception>
        public bool TryUnion(GeoObb3 other, out GeoSolid3 result, Tolerance tolerance) =>
            AsBody(other, nameof(other), tolerance) is GeoSolid3 box
                ? Boolean3.TryUnion(this, box, out result, tolerance)
                : NoBody(out result);

        /// <summary>
        /// Keeps what this body and a box both enclose.
        /// </summary>
        /// <remarks>A box is read as the body it bounds, which is exact: six flat faces, no fitting and no approximation. The answer is a <see cref="GeoSolid3"/> because a boolean of two boxes is hardly ever a box. A box flat on some axis, or no thicker than the point tolerance on two, bounds no body, and the answer is false: the box 100 by 0.000002 by 0.000002 joined to a cube 40 on a side it runs through was given the cube alone, its two ends lost.</remarks>
        public bool TryIntersect(GeoObb3 other, out GeoSolid3 result) =>
            TryIntersect(other, out result, Tolerance.Global);

        /// <summary>
        /// Keeps what this body and a box both enclose, within a tolerance.
        /// </summary>
        /// <param name="other">The box.</param>
        /// <param name="result">The body the two make, or nothing where they make none.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true when the two made a body; otherwise, false.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the box is null.</exception>
        public bool TryIntersect(GeoObb3 other, out GeoSolid3 result, Tolerance tolerance) =>
            AsBody(other, nameof(other), tolerance) is GeoSolid3 box
                ? Boolean3.TryIntersect(this, box, out result, tolerance)
                : NoBody(out result);

        /// <summary>
        /// Takes a box out of this body.
        /// </summary>
        /// <remarks>A box is read as the body it bounds, which is exact: six flat faces, no fitting and no approximation. The answer is a <see cref="GeoSolid3"/> because a boolean of two boxes is hardly ever a box. A box flat on some axis, or no thicker than the point tolerance on two, bounds no body, and the answer is false: the box 100 by 0.000002 by 0.000002 joined to a cube 40 on a side it runs through was given the cube alone, its two ends lost.</remarks>
        public bool TrySubtract(GeoObb3 tool, out GeoSolid3 result) => TrySubtract(tool, out result, Tolerance.Global);

        /// <summary>
        /// Takes a box out of this body, within a tolerance.
        /// </summary>
        /// <param name="tool">The box.</param>
        /// <param name="result">The body the two make, or nothing where they make none.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true when the two made a body; otherwise, false.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the box is null.</exception>
        public bool TrySubtract(GeoObb3 tool, out GeoSolid3 result, Tolerance tolerance) =>
            AsBody(tool, nameof(tool), tolerance) is GeoSolid3 box
                ? Boolean3.TrySubtract(this, box, out result, tolerance)
                : NoBody(out result);

        /// <summary>
        /// Reads a box as the body it bounds, complaining in the caller's own words when it is null; null for a box flat on
        /// some axis, or no thicker than the point tolerance on two, which bounds none.
        /// </summary>
        private static GeoSolid3 AsBody(GeoObb3 box, string name, Tolerance tolerance)
        {
            if (box == null)
            {
                throw new ArgumentNullException(name);
            }

            return box.IsBody(tolerance) ? box.ToSolid() : null;
        }

        /// <summary>No result, and false: the answer of a boolean with a box that bounds no body.</summary>
        private static bool NoBody(out GeoSolid3 result)
        {
            result = null;
            return false;
        }

        #endregion
        /// <summary>
        /// Builds a spatial index over the surface of this body, for asking it many questions.
        /// </summary>
        /// <remarks>
        /// <para>
        /// An index is worth building when the <b>same</b> shape is asked <b>many</b> questions. Building it
        /// costs a sort of the triangles, so it pays for itself over repeated queries and never on the first
        /// one; below a few dozen triangles the plain walk wins outright. Every shape here is immutable, so a
        /// tree stays valid for as long as the shape exists — build it once, keep it, throw it away with the
        /// shape.
        /// </para>
        /// <para>
        /// It is <c>Build</c> and not <c>Get</c> because it does work. Calling it inside a loop is slower than
        /// not having it at all, which is exactly the mistake the name is there to prevent.
        /// </para>
        /// <para>
        /// <b>The index is over triangles and the body is not.</b> <c>GetIntersections</c> on the tree reports
        /// one hit per triangle, so a ray landing on the diagonal two triangles share is named twice, while the
        /// body names each place once. Ask the body where you want places; ask the tree where you want speed
        /// and can keep clear of the edges — which is what <c>Containment3</c> does by throwing its ray again
        /// in another direction when a hit lands near one.
        /// </para>
        /// </remarks>
        /// <returns>The hierarchy; it is a snapshot and holds no reference back to this shape.</returns>
        public Spatial.GeoBvh3 BuildIndex() => BuildIndex(Tolerance.Global);

        /// <summary>
        /// Builds a spatial index over the surface of this body, within a tolerance.
        /// </summary>
        /// <param name="tolerance">The tolerance the triangulation works to.</param>
        /// <returns>The hierarchy; it is a snapshot and holds no reference back to this shape.</returns>
        public Spatial.GeoBvh3 BuildIndex(Tolerance tolerance) => Spatial.GeoBvh3.FromSolid(this, tolerance);

        /// <summary>
        /// Prepares this body to be asked many questions, using the default tolerance.
        /// </summary>
        /// <remarks>
        /// The openings are cut in once, the surface meshed and indexed once, and the box kept, so that a body
        /// asked about a hundred others pays for each of those once instead of a hundred times. The prepared body
        /// answers as this one does. It is <c>Prepare</c> and not <c>Get</c> because it does the work, as
        /// <see cref="BuildIndex()"/> does: calling it in a loop is slower than not calling it.
        /// </remarks>
        /// <returns>The prepared body; a snapshot, safe to share between threads.</returns>
        public Spatial.GeoPreparedSolid3 Prepare() => Prepare(Tolerance.Global);

        /// <summary>
        /// Prepares this body to be asked many questions, within a tolerance.
        /// </summary>
        /// <param name="tolerance">The tolerance the openings are cut in and the surface meshed to.</param>
        /// <returns>The prepared body; a snapshot, safe to share between threads.</returns>
        public Spatial.GeoPreparedSolid3 Prepare(Tolerance tolerance) => new Spatial.GeoPreparedSolid3(this, tolerance);
    }
}
