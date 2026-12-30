using System;
using System.Collections.Generic;
using System.Globalization;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// The clip boundary of a block reference or an external reference, as AutoCAD's XCLIP keeps it: a SPATIAL_FILTER in the
    /// dictionary ACAD_FILTER of the reference's extension dictionary, under the name SPATIAL. Reached by
    /// <see cref="DxfBlockReference.SpatialFilter"/>; made by <see cref="DxfBlockReference.ClipTo"/>, or in code as AutoCAD's
    /// <c>new SpatialFilter()</c>, given its boundary by <see cref="Define"/> and added to the dictionary ACAD_FILTER by
    /// <see cref="DxfDBDictionary.SetAt"/> under the name SPATIAL.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The boundary is a list of points in the clip coordinate system, the user coordinate system that was current when it was
    /// made: two points are a rectangle's opposite corners, three or more a polygon. <see cref="WorldToClip"/> carries a point
    /// of the world into that system, and <see cref="InverseBlockTransform"/> a point of the world into the block's own
    /// coordinates, as its entities have them (the block's origin included), as the reference stood when it was clipped. Both
    /// are kept with the boundary, and the reference moved, turned or scaled afterwards leaves them as they are, so that the clip
    /// goes with the content: a block 100 by 100 inserted at (1000, 500) and clipped to the rectangle (1020, 520) to (1100, 600)
    /// still shows its corner 20 by 20 in from its lower left, in whatever place it is moved to.
    /// </para>
    /// <para>
    /// A clip turned inside out (<see cref="IsInverted"/>, XCLIP Invert) is persisted as AutoCAD 2021 persists it across every
    /// DXF and DWG version from R2000 to R2018: groups 10 and 20 store the slit (keyhole) polygon wrapping the block's extents
    /// (5% margin, slit width 4E-5) so readers without round-trip support still clip the outside, while the filter's extension
    /// dictionary entry <c>ACAD_XREC_ROUNDTRIP</c> stores <c>102 = ACAD_INVERTEDCLIP_ROUNDTRIP</c> (the plain boundary exposed
    /// by <see cref="InvertedBoundary"/>) and <c>102 = ACAD_INVERTEDCLIP_ROUNDTRIP_COMPARE</c> (matching the stored groups 10
    /// and 20 within AutoCAD's 1E-10 point tolerance). Group 290 is never written to DXF or DWG files because AutoCAD 2021
    /// discards DXF files containing 290 inside SPATIAL_FILTER (ErrorStatus=53), though a foreign 290 is read defensively.
    /// </para>
    /// </remarks>
    public sealed class DxfSpatialFilter : DxfDBObject
    {
        private const string Marker = "AcDbSpatialFilter";
        private const string RoundtripEntry = "ACAD_XREC_ROUNDTRIP";
        private const string InvertedRoundtripMarker = "ACAD_INVERTEDCLIP_ROUNDTRIP";
        private const string InvertedCompareMarker = "ACAD_INVERTEDCLIP_ROUNDTRIP_COMPARE";

        // AutoCAD 2021's ACAD_INVERTEDCLIP_ROUNDTRIP_COMPARE match threshold, measured in accoreconsole:
        // perturbing a coordinate by 1E-9 yields (290 . 0), while 1E-10 yields (290 . 1) (AcGeContext::gTol.equalPoint).
        private static readonly Tolerance CompareTolerance = new Tolerance(1E-10, 1E-10);

        // Slit width, outer box margin and fallback room matching AutoCAD 2021's saved inverted SPATIAL_FILTER
        // (verified against DXF 2000/2007/2018 on axis-aligned and rotated/scaled blocks).
        private const double SlitWidth = 4E-5;
        private const double OuterMargin = 0.05;
        private const double OuterRoom = 0.04;

        internal DxfSpatialFilter(DxfItem item)
            : base(item) { }

        /// <summary>
        /// Initializes a filter made in code, as AutoCAD's <c>new SpatialFilter()</c>: on, with no boundary, its matrices those
        /// that change nothing, to be given its boundary by <see cref="Define"/>.
        /// </summary>
        public DxfSpatialFilter()
        {
            _made = new State();
        }

        // What a filter made in code holds until it is added to a drawing.
        private readonly State _made;

        // The groups a filter made in code is written with.
        internal List<KeyValuePair<int, string>> MadeGroups() => _made.Groups();

        /// <summary>
        /// Gives the filter its boundary, as AutoCAD 2021's <c>Definition</c> setter: the points in the plane at a height along
        /// a normal, and the clipping planes. <see cref="Points"/>, <see cref="Normal"/>, <see cref="FrontClip"/> and
        /// <see cref="BackClip"/> are those given, <see cref="Origin"/> nought, and <see cref="WorldToClip"/> the system of the
        /// normal (by the arbitrary axis algorithm) moved by the height: at a normal of (0, 0, 1) and a height of 5, the world
        /// less 5 in z. <see cref="InverseBlockTransform"/> stays as it is, that which changes nothing for a filter made in
        /// code, and an inverted filter stays inverted, as AutoCAD keeps them.
        /// </summary>
        /// <param name="points">The corners of the boundary: two of a rectangle, three or more of a polygon.</param>
        /// <param name="normal">The direction the boundary is looked along.</param>
        /// <param name="elevation">The height of the boundary's plane along the normal.</param>
        /// <param name="frontClip">The distance of the front clipping plane from the boundary's; null for none.</param>
        /// <param name="backClip">The distance of the back clipping plane; null for none.</param>
        /// <exception cref="ArgumentNullException">Thrown when the points are null.</exception>
        /// <exception cref="ArgumentException">Thrown when there are fewer than two points, a number is not finite or the normal
        /// has no length.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the filter is erased.</exception>
        public void Define(
            IReadOnlyList<GeoPoint2> points,
            GeoVector3 normal,
            double elevation,
            double? frontClip = null,
            double? backClip = null
        )
        {
            if (points == null)
            {
                throw new ArgumentNullException(nameof(points));
            }

            Guard.Argument(
                points.Count >= 2 && Guard.AreValid(points),
                nameof(points),
                "A clip boundary has two points, the corners of a rectangle, or three or more, of finite coordinates."
            );
            Guard.Argument(
                normal.Length > 0.0 && Guard.IsFinite(normal.Length),
                nameof(normal),
                "A normal has a length."
            );
            Guard.Finite(elevation, nameof(elevation), "The height of a boundary has to be a finite number.");
            Guard.Finite(frontClip ?? 0.0, nameof(frontClip), "A clipping plane distance has to be a finite number.");
            Guard.Finite(backClip ?? 0.0, nameof(backClip), "A clipping plane distance has to be a finite number.");

            GeoVector3 n = normal.Normalize();
            GeoPoint3 u = DxfEntity.OcsToWorld(n, new GeoPoint3(1.0, 0.0, 0.0));
            GeoPoint3 v = DxfEntity.OcsToWorld(n, new GeoPoint3(0.0, 1.0, 0.0));
            State state = Read();
            var plain = new List<GeoPoint2>(points);
            state.Normal = n;
            state.Origin = new GeoPoint3(0.0, 0.0, 0.0);
            state.Front = frontClip;
            state.Back = backClip;
            state.Clip = new[] { u.X, u.Y, u.Z, 0.0, v.X, v.Y, v.Z, 0.0, n.X, n.Y, n.Z, 0.0 - elevation };
            state.Points = plain;

            if (state.Inverted)
            {
                state.InvertedBoundary = plain;
                state.Points = BuildSlitPolygon(plain, state);
            }

            Write(state);
        }

        /// <summary>
        /// Gets the points of the boundary stored in the record (groups 10 and 20 of 70 of them) in the clip coordinate system:
        /// two for a rectangle, its opposite corners, three or more for a polygon, or the slit (keyhole) polygon wrapping the
        /// block's extents for an inverted clip. For the un-inverted plain boundary of an inverted clip, see
        /// <see cref="InvertedBoundary"/>.
        /// </summary>
        public IReadOnlyList<GeoPoint2> Points => Read().Points.AsReadOnly();

        /// <summary>
        /// Gets the un-inverted (plain) boundary points in the clip coordinate system when <see cref="IsInverted"/> is true:
        /// read from <c>ACAD_INVERTEDCLIP_ROUNDTRIP</c> in the filter's extension dictionary entry <c>ACAD_XREC_ROUNDTRIP</c>
        /// when <c>ACAD_INVERTEDCLIP_ROUNDTRIP_COMPARE</c> matches <see cref="Points"/> within AutoCAD 2021's 1E-10 tolerance
        /// (or <see cref="Points"/> itself for a foreign record carrying group 290 without a round-trip entry). Empty when
        /// <see cref="IsInverted"/> is false.
        /// </summary>
        public IReadOnlyList<GeoPoint2> InvertedBoundary
        {
            get
            {
                State state = Read();
                return state.Inverted && state.InvertedBoundary != null
                    ? state.InvertedBoundary.AsReadOnly()
                    : Array.AsReadOnly(Array.Empty<GeoPoint2>());
            }
        }

        /// <summary>Gets the direction the clip coordinate system looks along (group 210): its Z axis in the world.</summary>
        public GeoVector3 Normal => Read().Normal;

        /// <summary>Gets the origin of the clip coordinate system in the world (group 11).</summary>
        public GeoPoint3 Origin => Read().Origin;

        /// <summary>
        /// Gets or sets whether the clip is on (group 71), as XCLIP's ON and OFF: off, the block or reference is shown whole and the
        /// boundary kept.
        /// </summary>
        /// <value>Set, written into the record; a value it has changes nothing.</value>
        /// <exception cref="InvalidOperationException">Thrown when the filter is erased.</exception>
        public bool IsEnabled
        {
            get => Read().Enabled;
            set
            {
                State state = Read();

                if (state.Enabled != value)
                {
                    state.Enabled = value;
                    Write(state);
                }
            }
        }

        /// <summary>
        /// Gets or sets whether the clip boundary hides the inside and shows the outside, as AutoCAD's XCLIP Invert sets it
        /// (reported as group 290 by AutoLISP <c>entget</c> and persisted in DXF and DWG files via the slit polygon in groups
        /// 10 and 20 together with the extension dictionary entry <c>ACAD_XREC_ROUNDTRIP</c> holding
        /// <c>ACAD_INVERTEDCLIP_ROUNDTRIP</c> and <c>ACAD_INVERTEDCLIP_ROUNDTRIP_COMPARE</c>). A slit-only polygon written
        /// without <c>ACAD_XREC_ROUNDTRIP</c> (such as by an older writer) reads as false.
        /// </summary>
        /// <value>
        /// Set true, writes the AutoCAD-compatible slit polygon (5% margin around the block's extents in clip coordinates, slit
        /// width 4E-5) into groups 10 and 20 and writes <c>ACAD_XREC_ROUNDTRIP</c> in the filter's extension dictionary across
        /// all R2000+ DXF and DWG versions without emitting group 290 into the record; set false, removes
        /// <c>ACAD_XREC_ROUNDTRIP</c> (releasing the extension dictionary when empty) and restores the plain boundary points
        /// from <see cref="InvertedBoundary"/> in groups 10 and 20. Setting the value the filter already has changes nothing.
        /// </value>
        /// <exception cref="InvalidOperationException">Thrown when the filter is in no file or is erased.</exception>
        public bool IsInverted
        {
            get => Read().Inverted;
            set
            {
                InFile("be changed");
                State state = Read();

                if (value)
                {
                    if (state.Inverted && state.HasRoundtrip && !state.HasGroup290)
                    {
                        return;
                    }

                    List<GeoPoint2> plain = state.InvertedBoundary ?? state.Points;
                    state.InvertedBoundary = plain;
                    state.Points = plain.Count >= 2 ? BuildSlitPolygon(plain, state) : plain;
                    state.Inverted = true;
                    Write(state);
                }
                else
                {
                    if (!state.Inverted && !state.HasGroup290)
                    {
                        return;
                    }

                    List<GeoPoint2> plain = state.InvertedBoundary ?? state.Points;
                    state.Points = plain;
                    state.Inverted = false;
                    state.InvertedBoundary = null;
                    RemoveRoundtrip();
                    Write(state);
                }
            }
        }

        /// <summary>
        /// Gets or sets the distance of the front clipping plane from the boundary plane (groups 72 and 40), as XCLIP's Clipdepth
        /// front sets it; null where there is none.
        /// </summary>
        /// <value>Set, written into the record; null takes the plane away.</value>
        /// <exception cref="InvalidOperationException">Thrown when the filter is erased.</exception>
        public double? FrontClip
        {
            get => Read().Front;
            set
            {
                if (value.HasValue)
                {
                    Guard.Finite(value.Value, nameof(value), "A clipping plane distance has to be a finite number.");
                }

                State state = Read();
                state.Front = value;
                Write(state);
            }
        }

        /// <summary>
        /// Gets or sets the distance of the back clipping plane from the boundary plane (groups 73 and 41), as XCLIP's Clipdepth back
        /// sets it; null where there is none.
        /// </summary>
        /// <value>Set, written into the record; null takes the plane away.</value>
        /// <exception cref="InvalidOperationException">Thrown when the filter is erased.</exception>
        public double? BackClip
        {
            get => Read().Back;
            set
            {
                if (value.HasValue)
                {
                    Guard.Finite(value.Value, nameof(value), "A clipping plane distance has to be a finite number.");
                }

                State state = Read();
                state.Back = value;
                Write(state);
            }
        }

        /// <summary>
        /// Gets the 3 by 4 matrix, row by row, that carries a point of the world into the block's own coordinates, as its entities
        /// have them (the block's origin included), as the reference stood when it was clipped (the first twelve groups 40).
        /// </summary>
        /// <value>Set, twelve finite numbers, written into the record.</value>
        /// <exception cref="ArgumentException">Thrown when the numbers set are not twelve finite ones.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the filter is erased.</exception>
        public IReadOnlyList<double> InverseBlockTransform
        {
            get => Array.AsReadOnly(Read().Inverse);
            set
            {
                State state = Read();
                state.Inverse = Matrix(value);
                Write(state);
            }
        }

        /// <summary>
        /// Gets the 3 by 4 matrix, row by row, that carries a point of the world into the clip coordinate system (the second
        /// twelve groups 40).
        /// </summary>
        /// <value>Set, twelve finite numbers, written into the record.</value>
        /// <exception cref="ArgumentException">Thrown when the numbers set are not twelve finite ones.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the filter is erased.</exception>
        public IReadOnlyList<double> WorldToClip
        {
            get => Array.AsReadOnly(Read().Clip);
            set
            {
                State state = Read();
                state.Clip = Matrix(value);
                Write(state);
            }
        }

        private static double[] Matrix(IReadOnlyList<double> value)
        {
            if (value == null)
            {
                throw new ArgumentNullException(nameof(value));
            }

            var matrix = new double[value.Count];

            for (int i = 0; i < matrix.Length; i++)
            {
                matrix[i] = value[i];
            }

            Guard.Argument(
                matrix.Length == 12 && Array.TrueForAll(matrix, Guard.IsFinite),
                nameof(value),
                "A matrix of a filter is twelve finite numbers, its three rows one after another."
            );
            return matrix;
        }

        /// <summary>
        /// Gets the boundary as a ring of points in the block's own coordinates, as its entities have them: its points taken out of the clip
        /// coordinate system into the world and from there into the block, a rectangle's two corners made the four of a ring. Fewer
        /// than three points give none.
        /// </summary>
        /// <returns>The ring, the last point not repeating the first; empty where the filter has fewer than two points.</returns>
        public IReadOnlyList<GeoPoint2> GetRing()
        {
            State state = Read();
            List<GeoPoint2> points = state.Points;

            if (points.Count == 2)
            {
                GeoPoint2 a = points[0];
                GeoPoint2 b = points[1];
                points = new List<GeoPoint2>
                {
                    new GeoPoint2(a.X, a.Y),
                    new GeoPoint2(b.X, a.Y),
                    new GeoPoint2(b.X, b.Y),
                    new GeoPoint2(a.X, b.Y),
                };
            }

            var ring = new List<GeoPoint2>(points.Count);

            if (points.Count < 3 || !TryInvert(state.Clip, out double[] fromClip))
            {
                return ring.AsReadOnly();
            }

            foreach (GeoPoint2 point in points)
            {
                double[] world = Apply(fromClip, point.X, point.Y, 0.0);
                double[] block = Apply(state.Inverse, world[0], world[1], world[2]);
                ring.Add(new GeoPoint2(block[0], block[1]));
            }

            return ring.AsReadOnly();
        }

        /// <summary>
        /// A point of the boundary in the block's own coordinates, its height kept: the chain of
        /// <see cref="GetRing"/> for one point, which the presenter's grips on the boundary draw and drag by. The boundary of a
        /// clip made in a system tilted out of the block's plane stands at a height of its own in the block.
        /// </summary>
        internal GeoPoint3 ToBlock(GeoPoint2 point)
        {
            State state = Read();

            if (!TryInvert(state.Clip, out double[] fromClip))
            {
                return new GeoPoint3(point.X, point.Y, 0.0);
            }

            double[] world = Apply(fromClip, point.X, point.Y, 0.0);
            double[] block = Apply(state.Inverse, world[0], world[1], world[2]);
            return new GeoPoint3(block[0], block[1], block[2]);
        }

        /// <summary>
        /// The point of the clip coordinate system whose plane holds the foot of a given point of the block's coordinates, the way
        /// back from <see cref="ToBlock"/>: the point is carried into the clip coordinate system and its height above the
        /// boundary's plane left out, as AutoCAD 2021 puts a grip dragged on to the plane (probes of MoveGripPointsAt).
        /// </summary>
        /// <returns>false where the matrices of the filter flatten space.</returns>
        internal bool TryFromBlock(GeoPoint3 block, out GeoPoint2 clip)
        {
            State state = Read();
            clip = default;

            if (!TryInvert(state.Inverse, out double[] toWorld))
            {
                return false;
            }

            double[] world = Apply(toWorld, block.X, block.Y, block.Z);
            double[] inside = Apply(state.Clip, world[0], world[1], world[2]);
            clip = new GeoPoint2(inside[0], inside[1]);
            return true;
        }

        /// <summary>
        /// The boundary cut by the plane of the block: where the lines through its points along the clip system's Z axis meet
        /// the plane of the block at a given height (in the block's own coordinates), as AutoCAD 2021 draws a block that its
        /// tilted clip cuts (a grid of a block at height 0 under a boundary at height 25 to 50 over 30 degrees shows from where
        /// the prism meets its plane). It differs from <see cref="GetRing"/>, which lets each point fall straight on to the
        /// plane, only where the two planes are not parallel.
        /// </summary>
        /// <param name="blockPlaneZ">The height of the plane of the block, in the block's own coordinates.</param>
        /// <returns>The ring in the block's coordinates as its entities have them, the last point not repeating the first; null where the
        /// planes are parallel, or the clip's axis runs along the plane of the block, and <see cref="GetRing"/> is the ring.</returns>
        internal IReadOnlyList<GeoPoint2> GetSectionRing(double blockPlaneZ)
        {
            State state = Read();
            List<GeoPoint2> points = state.Points;

            if (
                points.Count < 2
                || !TryInvert(state.Clip, out double[] fromClip)
                || !TryInvert(state.Inverse, out double[] toWorld)
            )
            {
                return null;
            }

            // The clip system's Z axis in the world and in the block's coordinates, a vector long as the scale makes it.
            double[] axis = Apply(Linear(fromClip), 0.0, 0.0, 1.0);
            double[] along = Apply(Linear(state.Inverse), axis[0], axis[1], axis[2]);
            double length = Math.Sqrt(along[0] * along[0] + along[1] * along[1] + along[2] * along[2]);

            if (
                !(length > 0.0)
                || Math.Abs(along[2]) <= 1E-9 * length
                || (Math.Abs(along[0]) <= 1E-9 * length && Math.Abs(along[1]) <= 1E-9 * length)
            )
            {
                return null;
            }

            if (points.Count == 2)
            {
                GeoPoint2 a = points[0];
                GeoPoint2 b = points[1];
                points = new List<GeoPoint2>
                {
                    new GeoPoint2(a.X, a.Y),
                    new GeoPoint2(b.X, a.Y),
                    new GeoPoint2(b.X, b.Y),
                    new GeoPoint2(a.X, b.Y),
                };
            }

            var ring = new List<GeoPoint2>(points.Count);

            foreach (GeoPoint2 point in points)
            {
                double[] world = Apply(fromClip, point.X, point.Y, 0.0);
                double[] block = Apply(state.Inverse, world[0], world[1], world[2]);
                double shift = (blockPlaneZ - block[2]) / along[2];
                ring.Add(new GeoPoint2(block[0] + shift * along[0], block[1] + shift * along[1]));
            }

            return ring.AsReadOnly();
        }

        /// <summary>The 3 by 3 part of a 3 by 4 matrix with no shift, as a 3 by 4 matrix.</summary>
        private static double[] Linear(double[] m) =>
            new[] { m[0], m[1], m[2], 0.0, m[4], m[5], m[6], 0.0, m[8], m[9], m[10], 0.0 };

        /// <summary>
        /// The clipping planes of the boundary as a function of the block's coordinates: how far a point of the block stands
        /// above the boundary's plane, as AutoCAD 2021 measures its Clipdepth, in the units of the clip system, along its Z axis.
        /// The clip is kept against the block, so that the height does not change when the reference is moved.
        /// </summary>
        internal sealed class Slab
        {
            internal Slab(double x, double y, double z, double offset, double? front, double? back)
            {
                X = x;
                Y = y;
                Z = z;
                Offset = offset;
                Front = front;
                Back = back;
            }

            /// <summary>The height's change along the block's x axis.</summary>
            public double X { get; }

            /// <summary>The height's change along the block's y axis.</summary>
            public double Y { get; }

            /// <summary>The height's change along the block's z axis.</summary>
            public double Z { get; }

            /// <summary>The height of the point where every coordinate of a block's entity is nought.</summary>
            public double Offset { get; }

            /// <summary>The distance of the front plane above the boundary's plane; null where there is none.</summary>
            public double? Front { get; }

            /// <summary>The distance of the back plane above the boundary's plane; null where there is none.</summary>
            public double? Back { get; }

            /// <summary>Gets the height above the boundary's plane of a point of the block, its coordinates as its entities have them.</summary>
            public double HeightAt(double x, double y, double z) => X * x + Y * y + Z * z + Offset;

            /// <summary>
            /// Gets the same planes for the entities of a block placed inside this one, as the height of a point of that block:
            /// the point is carried to the coordinates of this block by a placing, moved on by a shift, and measured here. An
            /// INSERT in a clipped block is cut by the clip's planes through this.
            /// </summary>
            /// <param name="placing">The placing of the inner block in this one, its <c>BlockTransform</c>.</param>
            /// <param name="shift">How far the placed block moves on in this block's coordinates: a cell of an array, or an
            /// external reference's base point brought to the insertion point.</param>
            /// <returns>The planes in the inner block's coordinates.</returns>
            public Slab Through(GeoTransform3 placing, GeoVector3 shift) =>
                new Slab(
                    X * placing[0, 0] + Y * placing[1, 0] + Z * placing[2, 0],
                    X * placing[0, 1] + Y * placing[1, 1] + Z * placing[2, 1],
                    X * placing[0, 2] + Y * placing[1, 2] + Z * placing[2, 2],
                    X * (placing[0, 3] + shift.X)
                        + Y * (placing[1, 3] + shift.Y)
                        + Z * (placing[2, 3] + shift.Z)
                        + Offset,
                    Front,
                    Back
                );
        }

        /// <summary>
        /// The clipping planes of the filter as a <see cref="Slab"/>, null where it has no front plane and no back plane or its
        /// matrices flatten space.
        /// </summary>
        internal Slab GetSlab()
        {
            State state = Read();

            if ((!state.Front.HasValue && !state.Back.HasValue) || !TryInvert(state.Inverse, out double[] toWorld))
            {
                return null;
            }

            // The height is the clip matrix's third row of the point the inverse of the block's placing gives.
            double[] c = state.Clip;
            double x = c[8] * toWorld[0] + c[9] * toWorld[4] + c[10] * toWorld[8];
            double y = c[8] * toWorld[1] + c[9] * toWorld[5] + c[10] * toWorld[9];
            double z = c[8] * toWorld[2] + c[9] * toWorld[6] + c[10] * toWorld[10];
            double offset = c[8] * toWorld[3] + c[9] * toWorld[7] + c[10] * toWorld[11] + c[11];
            return new Slab(x, y, z, offset, state.Front, state.Back);
        }

        /// <summary>
        /// Writes the points of the boundary verbatim into groups 10 and 20, the rest of the filter as it is: how a vertex of
        /// the boundary is dragged or flipped by a grip. On an inverted filter, a slit (keyhole) polygon keeps
        /// <see cref="IsInverted"/> true and updates <c>ACAD_XREC_ROUNDTRIP</c> with its inner boundary and new compare points;
        /// a non-slit polygon (such as flipping back to a plain 2-point rectangle) removes <c>ACAD_XREC_ROUNDTRIP</c> so the
        /// filter becomes non-inverted.
        /// </summary>
        internal void SetPoints(IReadOnlyList<GeoPoint2> points)
        {
            State state = Read();
            var next = new List<GeoPoint2>(points);
            state.Points = next;

            if (state.Inverted)
            {
                if (TryExtractSlitInner(next, out List<GeoPoint2> inner))
                {
                    state.InvertedBoundary = inner;
                }
                else
                {
                    state.Inverted = false;
                    state.InvertedBoundary = null;
                    RemoveRoundtrip();
                }
            }

            Write(state);
        }

        /// <summary>
        /// Erases the filter, as AutoCAD's <c>Erase</c>: it is taken out of the file, with the entry of the dictionary that names
        /// it.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the filter is in no file, or is erased.</exception>
        public override void Erase() => DxfDBDictionary.EraseFromOwner(this, InFile("be erased"));

        /// <summary>Gives the filter as a line for debugging: its type, its handle and how many points its boundary has.</summary>
        /// <returns>The line, such as <c>SPATIAL_FILTER 2F, 4 points</c>.</returns>
        public override string ToString() =>
            "SPATIAL_FILTER "
            + (Handle ?? string.Empty)
            + ", "
            + Read().Points.Count.ToString(CultureInfo.InvariantCulture)
            + " points";

        /// <summary>What a filter holds: the groups after its subclass marker read, or to be written.</summary>
        internal sealed class State
        {
            public List<GeoPoint2> Points = new List<GeoPoint2>();
            public List<GeoPoint2> InvertedBoundary;
            public GeoVector3 Normal = new GeoVector3(0.0, 0.0, 1.0);
            public GeoPoint3 Origin = new GeoPoint3(0.0, 0.0, 0.0);
            public bool Enabled = true;
            public bool Inverted;
            public bool HasRoundtrip;
            public bool HasGroup290;
            public double? Front;
            public double? Back;
            public double[] Inverse = Identity();
            public double[] Clip = Identity();

            /// <summary>The groups, in the order AutoCAD writes them.</summary>
            public List<KeyValuePair<int, string>> Groups()
            {
                var groups = new List<KeyValuePair<int, string>>
                {
                    Pair(70, Points.Count.ToString(CultureInfo.InvariantCulture)),
                };

                foreach (GeoPoint2 point in Points)
                {
                    groups.Add(Pair(10, Real(point.X)));
                    groups.Add(Pair(20, Real(point.Y)));
                }

                groups.Add(Pair(210, Real(Normal.X)));
                groups.Add(Pair(220, Real(Normal.Y)));
                groups.Add(Pair(230, Real(Normal.Z)));
                groups.Add(Pair(11, Real(Origin.X)));
                groups.Add(Pair(21, Real(Origin.Y)));
                groups.Add(Pair(31, Real(Origin.Z)));
                groups.Add(Pair(71, Enabled ? "1" : "0"));
                groups.Add(Pair(72, Front.HasValue ? "1" : "0"));

                if (Front.HasValue)
                {
                    groups.Add(Pair(40, Real(Front.Value)));
                }

                groups.Add(Pair(73, Back.HasValue ? "1" : "0"));

                if (Back.HasValue)
                {
                    groups.Add(Pair(41, Real(Back.Value)));
                }

                foreach (double v in Inverse)
                {
                    groups.Add(Pair(40, Real(v)));
                }

                foreach (double v in Clip)
                {
                    groups.Add(Pair(40, Real(v)));
                }

                return groups;
            }
        }

        /// <summary>The identity as a 3 by 4 matrix, row by row.</summary>
        internal static double[] Identity() => new[] { 1.0, 0.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 0.0, 1.0, 0.0 };

        /// <summary>A point carried by a 3 by 4 matrix, row by row.</summary>
        internal static double[] Apply(double[] m, double x, double y, double z) =>
            new[]
            {
                m[0] * x + m[1] * y + m[2] * z + m[3],
                m[4] * x + m[5] * y + m[6] * z + m[7],
                m[8] * x + m[9] * y + m[10] * z + m[11],
            };

        /// <summary>The inverse of a 3 by 4 matrix that stands for a transformation of space; false where it flattens.</summary>
        internal static bool TryInvert(double[] m, out double[] inverse)
        {
            double a = m[0],
                b = m[1],
                c = m[2],
                d = m[4],
                e = m[5],
                f = m[6],
                g = m[8],
                h = m[9],
                i = m[10];
            double det = a * (e * i - f * h) - b * (d * i - f * g) + c * (d * h - e * g);
            inverse = null;

            if (Math.Abs(det) < 1E-300 || double.IsNaN(det) || double.IsInfinity(det))
            {
                return false;
            }

            double[] r =
            {
                (e * i - f * h) / det,
                (c * h - b * i) / det,
                (b * f - c * e) / det,
                0.0,
                (f * g - d * i) / det,
                (a * i - c * g) / det,
                (c * d - a * f) / det,
                0.0,
                (d * h - e * g) / det,
                (b * g - a * h) / det,
                (a * e - b * d) / det,
                0.0,
            };

            for (int row = 0; row < 3; row++)
            {
                r[row * 4 + 3] = -(r[row * 4] * m[3] + r[row * 4 + 1] * m[7] + r[row * 4 + 2] * m[11]);
            }

            for (int k = 0; k < r.Length; k++)
            {
                if (!Guard.IsFinite(r[k]))
                {
                    return false;
                }
            }

            inverse = r;
            return true;
        }

        /// <summary>The 3 by 4 matrix of a transformation, row by row.</summary>
        internal static double[] Rows(GeoTransform3 transform)
        {
            var m = new double[12];

            for (int row = 0; row < 3; row++)
            {
                for (int column = 0; column < 4; column++)
                {
                    m[row * 4 + column] = transform[row, column];
                }
            }

            return m;
        }

        internal static string Real(double value) => Numbers.Exact(value + 0.0);

        private static KeyValuePair<int, string> Pair(int code, string value) =>
            new KeyValuePair<int, string>(code, value);

        /// <summary>Where the groups after the subclass marker AcDbSpatialFilter begin, as <see cref="DxfFile.TailOf"/> counts them.</summary>
        private int Start()
        {
            IReadOnlyList<DxfTypedValue> groups = Item.File.GroupsOf(Item);
            bool braced = false;

            for (int i = 0; i < groups.Count; i++)
            {
                DxfTypedValue group = groups[i];

                if (group.TypeCode == 102)
                {
                    braced = group.Value.Trim().StartsWith("{", StringComparison.Ordinal);
                }
                else if (!braced && group.TypeCode == 100 && group.Value.Trim() == Marker)
                {
                    return i + 1;
                }
                else if (group.TypeCode == 1001)
                {
                    return i;
                }
            }

            return groups.Count;
        }

        /// <summary>The record read: the points, the normal and origin, the flags, the planes and the two matrices.</summary>
        private State Read()
        {
            if (Item == null)
            {
                return _made;
            }

            var state = new State();

            List<DxfTypedValue> groups = Item.File.TailOf(Item, Start());
            var matrices = new List<double>();
            bool front = false;
            bool back = false;
            bool wantFront = false;
            bool wantBack = false;
            double x = 0.0;
            var points = new List<GeoPoint2>();
            double[] normal = { 0.0, 0.0, 1.0 };
            double[] origin = { 0.0, 0.0, 0.0 };

            foreach (DxfTypedValue group in groups)
            {
                double v = Number(group.Value);

                switch (group.TypeCode)
                {
                    case 10:
                        x = v;
                        break;
                    case 20:
                        points.Add(new GeoPoint2(x, v));
                        break;
                    case 210:
                        normal[0] = v;
                        break;
                    case 220:
                        normal[1] = v;
                        break;
                    case 230:
                        normal[2] = v;
                        break;
                    case 11:
                        origin[0] = v;
                        break;
                    case 21:
                        origin[1] = v;
                        break;
                    case 31:
                        origin[2] = v;
                        break;
                    case 71:
                        state.Enabled = v != 0.0;
                        break;
                    case 72:
                        front = v != 0.0;
                        wantFront = front;
                        break;
                    case 73:
                        back = v != 0.0;
                        wantBack = back;
                        break;
                    case 41:
                        if (wantBack)
                        {
                            state.Back = v;
                            wantBack = false;
                        }

                        break;
                    case 40:
                        if (wantFront)
                        {
                            state.Front = v;
                            wantFront = false;
                        }
                        else if (back && wantBack)
                        {
                            // A writer that gives the back distance as a 40, as the front one is.
                            state.Back = v;
                            wantBack = false;
                        }
                        else
                        {
                            matrices.Add(v);
                        }

                        break;
                    case 290:
                        state.HasGroup290 = true;
                        state.Inverted = v != 0.0;
                        break;
                }
            }

            state.Points = points;
            state.Normal = new GeoVector3(normal[0], normal[1], normal[2]);
            state.Origin = new GeoPoint3(origin[0], origin[1], origin[2]);

            if (matrices.Count >= 24)
            {
                state.Inverse = matrices.GetRange(0, 12).ToArray();
                state.Clip = matrices.GetRange(12, 12).ToArray();
            }

            if (TryReadRoundtrip(points, out List<GeoPoint2> clean))
            {
                state.InvertedBoundary = clean;
                state.Inverted = true;
                state.HasRoundtrip = true;
            }
            else if (state.HasGroup290 && state.Inverted)
            {
                state.InvertedBoundary = points;
            }

            return state;
        }

        /// <summary>
        /// Reads AutoCAD's <c>ACAD_XREC_ROUNDTRIP</c> extension dictionary entry: true when <c>ACAD_INVERTEDCLIP_ROUNDTRIP</c>
        /// holds at least two points and <c>ACAD_INVERTEDCLIP_ROUNDTRIP_COMPARE</c> matches the record's stored boundary points.
        /// </summary>
        private bool TryReadRoundtrip(List<GeoPoint2> storedPoints, out List<GeoPoint2> clean)
        {
            clean = null;
            DxfDBDictionary extension = ExtensionDictionary;

            if (extension == null || !extension.Contains(RoundtripEntry))
            {
                return false;
            }

            if (!(extension.GetAt(RoundtripEntry) is DxfXrecord xrecord))
            {
                return false;
            }

            var roundtrip = new List<GeoPoint2>();
            var compare = new List<GeoPoint2>();
            List<GeoPoint2> target = null;
            double x = 0.0;
            bool hasX = false;

            foreach (DxfTypedValue group in xrecord.Data)
            {
                if (group.TypeCode == 102)
                {
                    string marker = (group.Value ?? string.Empty).Trim();

                    if (string.Equals(marker, InvertedRoundtripMarker, StringComparison.Ordinal))
                    {
                        target = roundtrip;
                    }
                    else if (string.Equals(marker, InvertedCompareMarker, StringComparison.Ordinal))
                    {
                        target = compare;
                    }
                    else
                    {
                        target = null;
                    }

                    hasX = false;
                }
                else if (target != null && group.TypeCode == 10)
                {
                    x = Number(group.Value);
                    hasX = true;
                }
                else if (target != null && group.TypeCode == 20 && hasX)
                {
                    target.Add(new GeoPoint2(x, Number(group.Value)));
                    hasX = false;
                }
            }

            if (roundtrip.Count < 2 || !SamePoints(compare, storedPoints))
            {
                return false;
            }

            clean = roundtrip;
            return true;
        }

        private static bool SamePoints(List<GeoPoint2> a, List<GeoPoint2> b)
        {
            if (a.Count != b.Count)
            {
                return false;
            }

            for (int i = 0; i < a.Count; i++)
            {
                if (!a[i].IsEqualTo(b[i], CompareTolerance))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Builds AutoCAD 2021's slit (keyhole) polygon around the owning block's extents in clip coordinates (5% margin,
        /// slit width 4E-5, expanding a 2-point rectangle to its 4 corners), falling back to the boundary's own extents
        /// when the owning block has no measurable geometry.
        /// </summary>
        private List<GeoPoint2> BuildSlitPolygon(List<GeoPoint2> boundary, State state)
        {
            List<GeoPoint2> polygon;

            if (boundary.Count == 2)
            {
                GeoPoint2 a = boundary[0];
                GeoPoint2 b = boundary[1];
                polygon = new List<GeoPoint2>
                {
                    new GeoPoint2(a.X, a.Y),
                    new GeoPoint2(b.X, a.Y),
                    new GeoPoint2(b.X, b.Y),
                    new GeoPoint2(a.X, b.Y),
                };
            }
            else
            {
                polygon = new List<GeoPoint2>(boundary);
            }

            double minX;
            double maxX;
            double minY;
            double maxY;

            if (TryBlockClipExtents(state, out GeoPoint2 extMin, out GeoPoint2 extMax))
            {
                minX = Math.Min(extMin.X, extMax.X);
                maxX = Math.Max(extMin.X, extMax.X);
                minY = Math.Min(extMin.Y, extMax.Y);
                maxY = Math.Max(extMin.Y, extMax.Y);
            }
            else
            {
                minX = polygon[0].X;
                maxX = polygon[0].X;
                minY = polygon[0].Y;
                maxY = polygon[0].Y;

                for (int i = 1; i < polygon.Count; i++)
                {
                    minX = Math.Min(minX, polygon[i].X);
                    maxX = Math.Max(maxX, polygon[i].X);
                    minY = Math.Min(minY, polygon[i].Y);
                    maxY = Math.Max(maxY, polygon[i].Y);
                }
            }

            double marginX = (maxX - minX) * OuterMargin;
            double marginY = (maxY - minY) * OuterMargin;
            minX -= marginX;
            maxX += marginX;
            minY -= marginY;
            maxY += marginY;

            double area = 0.0;

            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                area += polygon[j].X * polygon[i].Y - polygon[i].X * polygon[j].Y;
                minX = Math.Min(minX, polygon[i].X - OuterRoom);
                maxX = Math.Max(maxX, polygon[i].X + OuterRoom);
                minY = Math.Min(minY, polygon[i].Y - OuterRoom);
                maxY = Math.Max(maxY, polygon[i].Y + OuterRoom);
            }

            // Vertex nearest an edge of the outer box, the last of those as near; edge: 0 south, 1 east, 2 north, 3 west.
            int vertex = 0;
            int edge = 0;
            double nearest = double.MaxValue;

            for (int i = 0; i < polygon.Count; i++)
            {
                double[] away = { polygon[i].Y - minY, maxX - polygon[i].X, maxY - polygon[i].Y, polygon[i].X - minX };

                for (int e = 0; e < 4; e++)
                {
                    if (away[e] <= nearest)
                    {
                        nearest = away[e];
                        vertex = i;
                        edge = e;
                    }
                }
            }

            GeoPoint2 v = polygon[vertex];
            GeoPoint2 target =
                edge == 0 ? new GeoPoint2(v.X, minY)
                : edge == 1 ? new GeoPoint2(maxX, v.Y)
                : edge == 2 ? new GeoPoint2(v.X, maxY)
                : new GeoPoint2(minX, v.Y);

            bool outsideClockwise = area > 0.0;
            double dx =
                edge == 1 ? 1.0
                : edge == 3 ? -1.0
                : 0.0;
            double dy =
                edge == 2 ? 1.0
                : edge == 0 ? -1.0
                : 0.0;
            double side = outsideClockwise ? SlitWidth : -SlitWidth;
            double ox = dy * side;
            double oy = -dx * side;

            GeoPoint2[] corners =
            {
                new GeoPoint2(minX, minY),
                new GeoPoint2(maxX, minY),
                new GeoPoint2(maxX, maxY),
                new GeoPoint2(minX, maxY),
            };
            var ring = new List<GeoPoint2>(polygon.Count + 7);

            for (int i = 0; i < vertex; i++)
            {
                ring.Add(polygon[i]);
            }

            ring.Add(new GeoPoint2(v.X + ox, v.Y + oy));
            ring.Add(new GeoPoint2(target.X + ox, target.Y + oy));

            for (int k = 0; k < 4; k++)
            {
                int at = outsideClockwise ? (edge - k + 4) % 4 : (edge + 1 + k) % 4;
                ring.Add(corners[at]);
            }

            ring.Add(target);

            for (int i = vertex; i < polygon.Count; i++)
            {
                ring.Add(polygon[i]);
            }

            return ring;
        }

        /// <summary>
        /// Detects AutoCAD's 7-vertex slit + axis-aligned outer box inside a keyhole polygon and extracts the inner boundary
        /// polygon; false when the ring is not a keyhole polygon (such as a plain 2-point rectangle or un-inverted polygon).
        /// </summary>
        private static bool TryExtractSlitInner(IReadOnlyList<GeoPoint2> ring, out List<GeoPoint2> inner)
        {
            inner = null;
            int n = ring.Count;

            if (n < 10)
            {
                return false;
            }

            for (int k = 0; k < n; k++)
            {
                if (!IsSlitAt(ring, k))
                {
                    continue;
                }

                var kept = new List<GeoPoint2>(n - 7);

                if (k + 7 <= n)
                {
                    for (int i = 0; i < k; i++)
                    {
                        kept.Add(ring[i]);
                    }

                    for (int i = k + 7; i < n; i++)
                    {
                        kept.Add(ring[i]);
                    }
                }
                else
                {
                    for (int i = 7; i < n; i++)
                    {
                        kept.Add(ring[(k + i) % n]);
                    }
                }

                inner = kept;
                return true;
            }

            return false;
        }

        private static bool IsSlitAt(IReadOnlyList<GeoPoint2> ring, int k)
        {
            const double Eps = 1E-6;
            int n = ring.Count;
            GeoPoint2 a = ring[k];
            GeoPoint2 b = ring[(k + 1) % n];
            GeoPoint2 t = ring[(k + 6) % n];
            GeoPoint2 v = ring[(k + 7) % n];

            // Four corners of an axis-aligned outer box with non-zero width and height.
            var corners = new GeoPoint2[4];
            double minX = double.MaxValue;
            double minY = double.MaxValue;
            double maxX = double.MinValue;
            double maxY = double.MinValue;

            for (int i = 0; i < 4; i++)
            {
                corners[i] = ring[(k + 2 + i) % n];
                minX = Math.Min(minX, corners[i].X);
                maxX = Math.Max(maxX, corners[i].X);
                minY = Math.Min(minY, corners[i].Y);
                maxY = Math.Max(maxY, corners[i].Y);
            }

            if (maxX - minX <= Eps || maxY - minY <= Eps)
            {
                return false;
            }

            for (int i = 0; i < 4; i++)
            {
                GeoPoint2 from = corners[i];
                GeoPoint2 to = corners[(i + 1) % 4];
                bool atX = Math.Abs(from.X - minX) <= Eps || Math.Abs(from.X - maxX) <= Eps;
                bool atY = Math.Abs(from.Y - minY) <= Eps || Math.Abs(from.Y - maxY) <= Eps;
                bool alongX = Math.Abs(from.Y - to.Y) <= Eps && Math.Abs(from.X - to.X) > Eps;
                bool alongY = Math.Abs(from.X - to.X) <= Eps && Math.Abs(from.Y - to.Y) > Eps;

                if (!atX || !atY || alongX == alongY)
                {
                    return false;
                }
            }

            bool onVertical = Math.Abs(t.X - minX) <= Eps || Math.Abs(t.X - maxX) <= Eps;
            bool onHorizontal = Math.Abs(t.Y - minY) <= Eps || Math.Abs(t.Y - maxY) <= Eps;
            bool insideX = t.X >= minX - Eps && t.X <= maxX + Eps;
            bool insideY = t.Y >= minY - Eps && t.Y <= maxY + Eps;

            if (!insideX || !insideY || (!onVertical && !onHorizontal))
            {
                return false;
            }

            // Two parallel slit passes separated by SlitWidth (4E-5) perpendicular to the box edge.
            if (
                onHorizontal
                && Math.Abs(b.Y - t.Y) <= Eps
                && Math.Abs(Math.Abs(b.X - t.X) - SlitWidth) <= Eps
                && Math.Abs(t.X - v.X) <= Eps
                && Math.Abs(a.X - b.X) <= Eps
            )
            {
                return true;
            }

            if (
                onVertical
                && Math.Abs(b.X - t.X) <= Eps
                && Math.Abs(Math.Abs(b.Y - t.Y) - SlitWidth) <= Eps
                && Math.Abs(t.Y - v.Y) <= Eps
                && Math.Abs(a.Y - b.Y) <= Eps
            )
            {
                return true;
            }

            return false;
        }

        /// <summary>
        /// Walks the owner chain SPATIAL_FILTER -> ACAD_FILTER -> extension dictionary -> INSERT to measure the block's
        /// extents in the filter's clip coordinate system.
        /// </summary>
        private bool TryBlockClipExtents(State state, out GeoPoint2 min, out GeoPoint2 max)
        {
            min = default;
            max = default;
            DxfDatabase database = Item?.File?.Database;

            if (database == null)
            {
                return false;
            }

            string owner = OwnerHandle;

            if (
                string.IsNullOrEmpty(owner)
                || !database.TryGetObject(owner, out DxfDBObject filters)
                || string.IsNullOrEmpty(filters.OwnerHandle)
                || !database.TryGetObject(filters.OwnerHandle, out DxfDBObject extension)
                || string.IsNullOrEmpty(extension.OwnerHandle)
                || !database.TryGetObject(extension.OwnerHandle, out DxfDBObject entity)
                || !(entity is DxfBlockReference insert)
            )
            {
                return false;
            }

            if (!TryInvert(state.Inverse, out double[] clipTimeToWorld))
            {
                return false;
            }

            double[] placedNow = Rows(insert.BlockTransform);

            if (!TryInvert(placedNow, out double[] worldToBlockNow))
            {
                return false;
            }

            GeoTransform3 transform =
                MatrixTransform(state.Clip) * MatrixTransform(clipTimeToWorld) * MatrixTransform(worldToBlockNow);
            return insert.TryClipBounds(transform, out min, out max);
        }

        private static GeoTransform3 MatrixTransform(double[] m) =>
            new GeoTransform3(
                new[,]
                {
                    { m[0], m[1], m[2], m[3] },
                    { m[4], m[5], m[6], m[7] },
                    { m[8], m[9], m[10], m[11] },
                    { 0.0, 0.0, 0.0, 1.0 },
                }
            );

        private void WriteRoundtrip(List<GeoPoint2> boundary, List<GeoPoint2> compared)
        {
            CreateExtensionDictionary();
            var data = new List<DxfTypedValue>(2 + (boundary.Count + compared.Count) * 3)
            {
                new DxfTypedValue(102, InvertedRoundtripMarker),
            };

            foreach (GeoPoint2 point in boundary)
            {
                data.Add(new DxfTypedValue(10, Real(point.X)));
                data.Add(new DxfTypedValue(20, Real(point.Y)));
                data.Add(new DxfTypedValue(30, "0.0"));
            }

            data.Add(new DxfTypedValue(102, InvertedCompareMarker));

            foreach (GeoPoint2 point in compared)
            {
                data.Add(new DxfTypedValue(10, Real(point.X)));
                data.Add(new DxfTypedValue(20, Real(point.Y)));
                data.Add(new DxfTypedValue(30, "0.0"));
            }

            DxfDBDictionary extension = ExtensionDictionary;

            if (extension.Contains(RoundtripEntry) && extension.GetAt(RoundtripEntry) is DxfXrecord existing)
            {
                existing.SetKept(data);
                return;
            }

            extension.Add(RoundtripEntry, "XRECORD", b =>
            {
                b.Group(100, "AcDbXrecord");
                b.Group(280, "1");

                foreach (DxfTypedValue group in data)
                {
                    b.Group(group.TypeCode, group.Value);
                }
            });
        }

        private void RemoveRoundtrip()
        {
            DxfDBDictionary extension = ExtensionDictionary;

            if (extension == null)
            {
                return;
            }

            if (extension.Contains(RoundtripEntry))
            {
                extension.Remove(RoundtripEntry);
            }

            if (extension.Count == 0)
            {
                ReleaseExtensionDictionary();
            }
        }

        private static double Number(string text) =>
            Numbers.TryRead(text == null ? string.Empty : text.Trim(), out double value) ? value : 0.0;

        /// <summary>Writes a state into the record, after its subclass marker.</summary>
        private void Write(State state)
        {
            // Made in code and in no drawing, the state is the filter's own.
            if (Item == null)
            {
                return;
            }

            DxfFile file = InFile("be changed");

            if (state.Inverted && !state.HasRoundtrip && state.HasGroup290)
            {
                // Foreign DXF carrying 290=1 without ACAD_XREC_ROUNDTRIP: migrate to AutoCAD's slit + round-trip form.
                List<GeoPoint2> plain = state.InvertedBoundary ?? state.Points;
                state.InvertedBoundary = plain;
                state.Points = plain.Count >= 2 ? BuildSlitPolygon(plain, state) : plain;
            }

            file.ReplaceTail(Item, Start(), state.Groups());

            if (state.Inverted)
            {
                List<GeoPoint2> plain = state.InvertedBoundary ?? state.Points;

                if (!TryReadRoundtrip(state.Points, out List<GeoPoint2> current) || !SamePoints(current, plain))
                {
                    WriteRoundtrip(plain, state.Points);
                }
            }
        }
    }
}
