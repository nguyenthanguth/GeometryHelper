using System;
using System.Collections.Generic;
using GeometryHelper;
using GeometryHelper.Core;
using GeometryHelper.Enums;
using GeometryHelper.Geometry;

namespace GeometryHelper.Spatial
{
    /// <summary>
    /// A body made ready to be asked many questions: its openings cut in once, its surface meshed and indexed
    /// once, its box kept.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every question a <see cref="GeoSolid3"/> answers takes its openings into account, and the questions that
    /// need the material cut it each time they are asked — a distance cuts every opening, since the nearest
    /// material can sit on the rim of one the probe never comes near. A body is a value and keeps no cache of
    /// its own, so a plate asked about a hundred bolts is cut a hundred times. Preparing it pays for that once,
    /// together with the mesh and the index a large body is searched through.
    /// </para>
    /// <para>
    /// The answers are the body's own: whatever the prepared body says, the body says too, only slower. It is a
    /// snapshot — immutable, safe to share between threads, and holding the body it was made from.
    /// </para>
    /// <para>
    /// A body far out, as <see cref="Containment3.Locate(GeoSolid3, GeoPoint3, Tolerance)"/> says, is prepared again in
    /// its frame the first time it is asked where a point, a ray or a line stands against it, its openings cut, its surface
    /// meshed and indexed there, and asked there from then on, the probe moved in and what has a place moved back out.
    /// <see cref="Material"/>, <see cref="Surface"/>, <see cref="Index"/> and what it weighs another body by stay where the
    /// body stands. Where it stood, of 2 080 rays half a hundredth in and out from an L 100 by 80 by 50 with a pocket and a
    /// hole, prepared a hundred million out at a hundredth, 48 were given other crossings than at the origin, and of 2 016
    /// a thousand million out, 52; 1 and none are, a ray along the world's Y axis.
    /// </para>
    /// </remarks>
    public sealed class GeoPreparedSolid3
    {
        /// <summary>
        /// The directions a ray is cast in to tell inside from outside, the same five <c>Containment3</c> uses,
        /// fixed so that the same question always gets the same answer.
        /// </summary>
        private static readonly GeoVector3[] RayDirections =
        {
            new GeoVector3(0.5773502691896258, 0.5773502691896258, 0.5773502691896258),
            new GeoVector3(-0.2672612419124244, 0.5345224838248488, 0.8017837257372732),
            new GeoVector3(0.8017837257372732, -0.2672612419124244, 0.5345224838248488),
            new GeoVector3(0.4082482904638631, 0.8164965809277261, -0.4082482904638631),
            new GeoVector3(-0.6666666666666666, 0.3333333333333333, 0.6666666666666666),
        };

        private readonly GeoTriangle3[] _surface;
        private readonly GeoPoint3[] _corners;
        private readonly bool _convex;
        private readonly Tolerance _tolerance;

        // The body prepared again in the frame it is asked where a point, a ray or a line stands against it, where it stands
        // far out; made the first time it is asked so, whole or not at all. See TryFramed.
        private volatile GeoPreparedSolid3 _framed;

        // A corner of each lump of the surface, found the first time a lump is asked whether it stands inside another body.
        private volatile GeoPoint3[] _lumps;

        /// <summary>
        /// Prepares a body, using the default tolerance.
        /// </summary>
        /// <param name="solid">The body.</param>
        /// <exception cref="ArgumentNullException">Thrown when the body is null.</exception>
        public GeoPreparedSolid3(GeoSolid3 solid)
            : this(solid, Tolerance.Global) { }

        /// <summary>
        /// Prepares a body, within a tolerance.
        /// </summary>
        /// <param name="solid">The body.</param>
        /// <param name="tolerance">The tolerance the openings are cut in and the surface is meshed to.</param>
        /// <exception cref="ArgumentNullException">Thrown when the body is null.</exception>
        public GeoPreparedSolid3(GeoSolid3 solid, Tolerance tolerance)
        {
            Solid = solid ?? throw new ArgumentNullException(nameof(solid));
            _tolerance = tolerance;

            // Openings that take all the material leave the gross body, as every query of the body does. Wound outwards
            // once here, as the convexity, the parting faces and every boolean of a pair read it.
            Material = Material3.Whole(solid, tolerance).TurnOutwards();
            Box = Material.GetAabb();
            _surface = Material.TriangulateQuietly(tolerance);
            Index = new GeoBvh3(_surface);
            _corners = Corners(Material);
            _convex = Boolean3.IsConvex(Material, tolerance);
        }

        /// <summary>
        /// Gets the body as it was given, openings and all.
        /// </summary>
        public GeoSolid3 Solid { get; }

        /// <summary>
        /// Gets the body with its openings cut in: where its material actually ends, wound outwards.
        /// </summary>
        public GeoSolid3 Material { get; }

        /// <summary>
        /// Gets the axis-aligned box round the material.
        /// </summary>
        public GeoAabb3 Box { get; }

        /// <summary>
        /// Gets the mesh of where the material ends, every triangle lying on it.
        /// </summary>
        public IReadOnlyList<GeoTriangle3> Surface => _surface;

        /// <summary>
        /// Gets the index over <see cref="Surface"/>.
        /// </summary>
        public GeoBvh3 Index { get; }

        /// <inheritdoc/>
        public override string ToString() =>
            $"GeoPreparedSolid3[{_surface.Length} triangles, {Solid.Openings.Count} openings cut]";

        #region A point

        /// <summary>
        /// Locates a point, using the default tolerance.
        /// </summary>
        public PointLocation Locate(GeoPoint3 point) => Locate(point, Tolerance.Global);

        /// <summary>
        /// Locates a point: inside the material, on where it ends, or outside it, within a tolerance.
        /// </summary>
        /// <remarks>
        /// A ray is cast through the index and its crossings counted, as <c>Containment3</c> counts them face by
        /// face. A crossing landing near the rim of its triangle may be a seam of the mesh — an edge or a corner the
        /// index names once per triangle — or the face beyond an edge the ray leaves past at a shallow angle, and the
        /// ray is cast again in another direction; should every direction land so, the body's own test decides.
        /// <para>
        /// However small the tolerance, a triangle holds a crossing to the rounding of the body's coordinates, 1E-15 of the
        /// largest, on its plane and past its rim, and the rim is read as wide as twice that at least. At a tolerance of
        /// nought the prepared cylinder 40 across and 50 tall, its axis leaning in space, reads every one of 1 000 points
        /// inside it as inside and one 1.6 outside its side as outside, where the rounding refused the crossing of nearly every
        /// face and it read 111 of those points inside and the one outside inside.
        /// </para>
        /// </remarks>
        public PointLocation Locate(GeoPoint3 point, Tolerance tolerance)
        {
            // A body far out is asked in its frame, the point moved in; see TryFramed.
            if (TryFramed(tolerance, out Boolean3.FarBody far, out GeoPreparedSolid3 framed))
            {
                return Boolean3.FarFrame.Inside(() => framed.Locate(far.In(point), tolerance));
            }

            return LocateHere(point, tolerance);
        }

        /// <summary>
        /// Locates a point where the body stands, as <see cref="Locate(GeoPoint3, Tolerance)"/> does near the origin: what this
        /// body asks of itself where it meets another.
        /// </summary>
        private PointLocation LocateHere(GeoPoint3 point, Tolerance tolerance)
        {
            if (Box.DistanceTo(point) > tolerance.EqualPoint)
            {
                return PointLocation.OutSide;
            }

            if (Index.DistanceTo(point, tolerance) <= tolerance.EqualPoint)
            {
                return PointLocation.OnSide;
            }

            // A crossing near the rim of its triangle may be counted twice, or once too often; see TryCountCrossings.
            // Twice the point tolerance catches every such crossing, since a triangle holds a point no further than
            // the tolerance beyond its rim, and still leaves most of any triangle clear. Never less than the rounding of numbers
            // the size of the body's: at a tolerance of nought a triangle holds a crossing that rounding beyond its rim, and a
            // ray through a seam, held by both triangles, is cast again; the ray from a point on the axis of a cylinder through
            // the seam of two of its sides was counted crossing none, and the point read outside.
            double rim = Math.Max(tolerance.EqualPoint, Intersection3.Rounding(Box, point)) * 2.0;

            foreach (GeoVector3 direction in RayDirections)
            {
                if (Index.TryCountCrossings(new GeoRay3(point, direction), tolerance, rim, out int crossings))
                {
                    return crossings % 2 == 1 ? PointLocation.Inside : PointLocation.OutSide;
                }
            }

            return Containment3.Locate(Material, point, tolerance);
        }

        /// <summary>
        /// Checks whether the material holds a point, on where it ends included, using the default tolerance.
        /// </summary>
        public bool Contains(GeoPoint3 point) => Contains(point, Tolerance.Global);

        /// <summary>
        /// Checks whether the material holds a point, on where it ends included, within a tolerance.
        /// </summary>
        public bool Contains(GeoPoint3 point, Tolerance tolerance) => Locate(point, tolerance) != PointLocation.OutSide;

        /// <summary>
        /// Gets how far a point is from the material, using the default tolerance.
        /// </summary>
        public double DistanceTo(GeoPoint3 point) => DistanceTo(point, Tolerance.Global);

        /// <summary>
        /// Gets how far a point is from the material, within a tolerance; nought for a point it holds.
        /// </summary>
        public double DistanceTo(GeoPoint3 point, Tolerance tolerance)
        {
            // A body far out is asked in its frame, the point moved in; see TryFramed.
            if (TryFramed(tolerance, out Boolean3.FarBody far, out GeoPreparedSolid3 framed))
            {
                return Boolean3.FarFrame.Inside(() => framed.DistanceTo(far.In(point), tolerance));
            }

            return LocateHere(point, tolerance) == PointLocation.OutSide ? Index.DistanceTo(point, tolerance) : 0.0;
        }

        /// <summary>
        /// Gets how far a point is from where the material ends, negative inside it, using the default tolerance.
        /// </summary>
        public double SignedDistanceTo(GeoPoint3 point) => SignedDistanceTo(point, Tolerance.Global);

        /// <summary>
        /// Gets how far a point is from where the material ends, negative inside it, within a tolerance.
        /// </summary>
        public double SignedDistanceTo(GeoPoint3 point, Tolerance tolerance)
        {
            // A body far out is asked in its frame, the point moved in; see TryFramed.
            if (TryFramed(tolerance, out Boolean3.FarBody far, out GeoPreparedSolid3 framed))
            {
                return Boolean3.FarFrame.Inside(() => framed.SignedDistanceTo(far.In(point), tolerance));
            }

            PointLocation where = LocateHere(point, tolerance);

            if (where == PointLocation.OnSide)
            {
                return 0.0;
            }

            double reach = Index.DistanceTo(point, tolerance);

            return where == PointLocation.Inside ? -reach : reach;
        }

        /// <summary>
        /// Gets the point where the material ends nearest a point, using the default tolerance.
        /// </summary>
        public GeoPoint3 GetClosestPointOnBoundary(GeoPoint3 point) =>
            GetClosestPointOnBoundary(point, Tolerance.Global);

        /// <summary>
        /// Gets the point where the material ends nearest a point, within a tolerance.
        /// </summary>
        public GeoPoint3 GetClosestPointOnBoundary(GeoPoint3 point, Tolerance tolerance)
        {
            // A body far out is asked in its frame, the point moved in and the one it gives moved out; see TryFramed.
            if (TryFramed(tolerance, out Boolean3.FarBody far, out GeoPreparedSolid3 framed))
            {
                return far.Out(
                    Boolean3.FarFrame.Inside(() => framed.GetClosestPointOnBoundary(far.In(point), tolerance))
                );
            }

            return Index.GetClosestPoint(point, tolerance);
        }

        #endregion

        #region A ray

        /// <summary>
        /// Gets where a ray passes where the material ends, using the default tolerance.
        /// </summary>
        public GeoPoint3[] GetIntersections(GeoRay3 ray) => GetIntersections(ray, Tolerance.Global);

        /// <summary>
        /// Gets where a ray passes where the material ends, in the order the ray meets them, within a tolerance.
        /// </summary>
        /// <remarks>
        /// A crossing landing on a seam of the mesh arrives once per triangle and is reported once, as the body
        /// reports it. A ray starting within the planar tolerance of where the material ends is read as
        /// <see cref="Intersection3.GetIntersections(GeoRay3, GeoSolid3, Tolerance)"/> reads it: dipping in, it crosses
        /// where it reaches the surface, so the ray from (5, 5, 0.0004) along (1, 0, -0.01) enters the box whose top
        /// lies in z = 0 at (5.04, 5, 0); rising, it touches at its origin. One starting where the material ends, within the
        /// point tolerance of the surface, and crossing no triangle touches it at its origin, as
        /// <see cref="CollidesWith(GeoRay3, Tolerance)"/> reads it: with a planar tolerance of 1E-4, the ray from 0.0007 over
        /// the top of the box 100 by 100 by 50 and 0.0007 beyond its side, rising away from both, touches it at its origin, where
        /// it collided and was given nothing.
        /// </remarks>
        public GeoPoint3[] GetIntersections(GeoRay3 ray, Tolerance tolerance)
        {
            // A body far out is asked in its frame, the ray moved in and where they meet moved out; see TryFramed.
            if (TryFramed(tolerance, out Boolean3.FarBody far, out GeoPreparedSolid3 framed))
            {
                return far.Out(Boolean3.FarFrame.Inside(() => framed.GetIntersections(far.In(ray), tolerance)));
            }

            var hits = new List<GeoPoint3>();

            // Below the rounding a seam is one crossing to eight times it, which at a tolerance of nought is what its two triangles
            // differ by along the ray, and a ray from far off is read from near the body, as the index reads it.
            GeoRay3 near = Intersection3.CastNear(ray, Box);
            double rounding = Intersection3.Rounding(Box, near.Origin);
            double once = Intersection3.SeamWidth(rounding, tolerance);
            GeoRay3 cast = Intersection3.Holding(rounding, tolerance).Equals(tolerance) ? ray : near;

            foreach (double reach in Reaches(cast, tolerance))
            {
                if (hits.Count > 0 && reach - cast.GetDistanceAtPoint(hits[hits.Count - 1]) <= once)
                {
                    continue;
                }

                hits.Add(cast.GetPointAtDistance(reach));
            }

            // Starting where the material ends, as Locate reads it, within the point tolerance of the surface, and crossing no
            // triangle, the ray touches the material at its origin, as CollidesWith reads it.
            if (
                hits.Count == 0
                && !(Box.DistanceTo(ray.Origin) > tolerance.EqualPoint)
                && Index.DistanceTo(ray.Origin, tolerance) <= tolerance.EqualPoint
            )
            {
                hits.Add(ray.Origin);
            }

            return hits.ToArray();
        }

        /// <summary>
        /// Checks whether a ray starts in the material or passes through where it ends, using the default tolerance.
        /// </summary>
        public bool CollidesWith(GeoRay3 ray) => CollidesWith(ray, Tolerance.Global);

        /// <summary>
        /// Checks whether a ray starts in the material or passes through where it ends, within a tolerance, the
        /// crossings read as <see cref="GetIntersections(GeoRay3, Tolerance)"/> reads them.
        /// </summary>
        public bool CollidesWith(GeoRay3 ray, Tolerance tolerance)
        {
            // A body far out is asked in its frame, the ray moved in; see TryFramed.
            if (TryFramed(tolerance, out Boolean3.FarBody far, out GeoPreparedSolid3 framed))
            {
                return Boolean3.FarFrame.Inside(() => framed.CollidesWith(far.In(ray), tolerance));
            }

            return LocateHere(ray.Origin, tolerance) != PointLocation.OutSide
                || Index.GetIntersections(ray, tolerance).Length > 0;
        }

        /// <summary>
        /// The distances along a ray of every crossing the index reports, sorted, one per triangle.
        /// </summary>
        private List<double> Reaches(GeoRay3 ray, Tolerance tolerance)
        {
            var reaches = new List<double>();

            foreach (GeoPoint3 hit in Index.GetIntersections(ray, tolerance))
            {
                reaches.Add(ray.GetDistanceAtPoint(hit));
            }

            reaches.Sort();

            return reaches;
        }

        /// <summary>
        /// Gets where a line without ends passes where the material ends, using the default tolerance.
        /// </summary>
        public GeoPoint3[] GetIntersections(GeoXLine3 xline) => GetIntersections(xline, Tolerance.Global);

        /// <summary>
        /// Gets where a line without ends passes where the material ends, in the order the line meets them going along its
        /// direction, within a tolerance.
        /// </summary>
        /// <remarks>
        /// The line runs both ways from its origin, so the answer is the same wherever along it the origin stands, but for a
        /// crossing within rounding of the tolerance. A crossing landing on a seam of the mesh arrives once per triangle and
        /// is reported once, as the body reports it. The line through (3, 6, 4) along Z passes the box 10 by 10 by 10 at
        /// (3, 6, 0) and (3, 6, 10), in that order. However small the tolerance, a triangle holds a crossing to the rounding of
        /// the coordinates, as it holds a ray's, and below that rounding, and only there, the two crossings of a seam within eight
        /// times it of each other are one, measured from near the body along the line: at a tolerance of nought the line through
        /// a cylinder of radius 20 turned about in space is given its two crossings, where 950 of 1 000 were given one or none.
        /// </remarks>
        public GeoPoint3[] GetIntersections(GeoXLine3 xline, Tolerance tolerance)
        {
            // A body far out is asked in its frame, the line moved in and where they meet moved out; see TryFramed.
            if (TryFramed(tolerance, out Boolean3.FarBody far, out GeoPreparedSolid3 framed))
            {
                return far.Out(Boolean3.FarFrame.Inside(() => framed.GetIntersections(far.In(xline), tolerance)));
            }

            var hits = new List<GeoPoint3>();
            var reaches = new List<double>();

            // Below the rounding a seam is one crossing to eight times it, as a ray's is, and a line whose origin stands further
            // off than the body is large is measured from a diagonal short of the body, before it or past it, as a ray is read.
            GeoPoint3 near = Intersection3
                .CastNear(new GeoRay3(xline.Origin, xline.Direction.Negate(), true), Box)
                .Origin;
            near = Intersection3.CastNear(new GeoRay3(near, xline.Direction, true), Box).Origin;
            double rounding = Intersection3.Rounding(Box, near);
            double once = Intersection3.SeamWidth(rounding, tolerance);
            GeoXLine3 cast = Intersection3.Holding(rounding, tolerance).Equals(tolerance)
                ? xline
                : new GeoXLine3(near, xline.Direction, true);

            foreach (GeoPoint3 hit in Index.GetIntersections(xline, tolerance))
            {
                reaches.Add(cast.GetDistanceAtPoint(hit));
            }

            reaches.Sort();

            foreach (double reach in reaches)
            {
                if (hits.Count > 0 && reach - cast.GetDistanceAtPoint(hits[hits.Count - 1]) <= once)
                {
                    continue;
                }

                hits.Add(cast.GetPointAtDistance(reach));
            }

            return hits.ToArray();
        }

        /// <summary>
        /// Checks whether a line without ends starts in the material or passes through where it ends, using the default tolerance.
        /// </summary>
        public bool CollidesWith(GeoXLine3 xline) => CollidesWith(xline, Tolerance.Global);

        /// <summary>
        /// Checks whether a line without ends starts in the material or passes through where it ends, within a tolerance, the
        /// crossings read as <see cref="GetIntersections(GeoXLine3, Tolerance)"/> reads them.
        /// </summary>
        public bool CollidesWith(GeoXLine3 xline, Tolerance tolerance)
        {
            // A body far out is asked in its frame, the line moved in; see TryFramed.
            if (TryFramed(tolerance, out Boolean3.FarBody far, out GeoPreparedSolid3 framed))
            {
                return Boolean3.FarFrame.Inside(() => framed.CollidesWith(far.In(xline), tolerance));
            }

            return LocateHere(xline.Origin, tolerance) != PointLocation.OutSide
                || Index.GetIntersections(xline, tolerance).Length > 0;
        }

        /// <summary>
        /// Gets the body prepared again in the frame it is asked where a point, a ray or a line stands against it, where it
        /// stands far out, as <see cref="GeoSolid3"/> is asked: its openings cut, its surface meshed and indexed there, made
        /// the first time it is asked so and kept.
        /// </summary>
        /// <param name="tolerance">The tolerance the question is asked within.</param>
        /// <param name="far">The body moved into its frame, to move a probe in and an answer out by; null when the method
        /// returns false.</param>
        /// <param name="framed">The body prepared in the frame; null when the method returns false.</param>
        /// <returns>
        /// true where the body stands far out and the frame admits both the tolerance it was prepared within and the one asked;
        /// otherwise false, and the question is answered where the body stands, as it was.
        /// </returns>
        private bool TryFramed(Tolerance tolerance, out Boolean3.FarBody far, out GeoPreparedSolid3 framed)
        {
            framed = null;

            if (!Boolean3.FarBody.TryFor(Solid, _tolerance, out far) || !far.Admits(tolerance))
            {
                far = null;
                return false;
            }

            framed = _framed;

            if (framed == null)
            {
                GeoSolid3 moved = far.Moved;
                framed = Boolean3.FarFrame.Inside(() => new GeoPreparedSolid3(moved, _tolerance));
                _framed = framed;
            }

            return true;
        }

        #endregion

        #region Another body

        /// <summary>
        /// Checks whether this body and another touch or overlap, using the default tolerance.
        /// </summary>
        public bool CollidesWith(GeoPreparedSolid3 other) => CollidesWith(other, Tolerance.Global);

        /// <summary>
        /// Checks whether this body and another touch or overlap, within a tolerance.
        /// </summary>
        /// <remarks>
        /// Two surfaces that meet settle it through the two indexes; two that do not can still be one body inside
        /// the other, which a corner of the inner one settles; of a body in several pieces, a corner of each.
        /// </remarks>
        /// <exception cref="ArgumentNullException">Thrown when the other body is null.</exception>
        public bool CollidesWith(GeoPreparedSolid3 other, Tolerance tolerance)
        {
            if (other == null)
            {
                throw new ArgumentNullException(nameof(other));
            }

            if (!Box.CollidesWith(other.Box, tolerance))
            {
                return false;
            }

            if (Index.CollidesWith(other.Index, tolerance))
            {
                return true;
            }

            return (_surface.Length > 0 && other.LocateHere(_surface[0].A, tolerance) == PointLocation.Inside)
                || (other._surface.Length > 0 && LocateHere(other._surface[0].A, tolerance) == PointLocation.Inside)
                || HoldsAnotherLump(other, tolerance)
                || other.HoldsAnotherLump(this, tolerance);
        }

        /// <summary>
        /// Whether a lump of this body other than its first stands inside another body, as the first corner of the first
        /// lump is asked by <see cref="CollidesWith(GeoPreparedSolid3, Tolerance)"/>.
        /// </summary>
        /// <remarks>
        /// A body cut in two by a through opening is two lumps, and the one its first triangle is in can be clear of a body
        /// that holds the other. The lumps are found the first time they are asked for, and kept.
        /// </remarks>
        private bool HoldsAnotherLump(GeoPreparedSolid3 other, Tolerance tolerance)
        {
            GeoPoint3[] lumps = _lumps;

            if (lumps == null)
            {
                lumps = MeshLumps.Points(_surface);
                _lumps = lumps;
            }

            for (int i = 1; i < lumps.Length; i++)
            {
                if (other.LocateHere(lumps[i], tolerance) == PointLocation.Inside)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Checks whether this body and a body not prepared touch or overlap, using the default tolerance.
        /// </summary>
        public bool CollidesWith(GeoSolid3 other) => CollidesWith(other, Tolerance.Global);

        /// <summary>
        /// Checks whether this body and a body not prepared touch or overlap, within a tolerance.
        /// </summary>
        public bool CollidesWith(GeoSolid3 other, Tolerance tolerance) =>
            Collision3.CollidesWith(Material, other, tolerance);

        /// <summary>
        /// Gets how far this body is from another, using the default tolerance.
        /// </summary>
        public double DistanceTo(GeoPreparedSolid3 other) => DistanceTo(other, Tolerance.Global);

        /// <summary>
        /// Gets how far this body is from another, within a tolerance; nought where they touch or overlap.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when the other body is null.</exception>
        public double DistanceTo(GeoPreparedSolid3 other, Tolerance tolerance)
        {
            if (other == null)
            {
                throw new ArgumentNullException(nameof(other));
            }

            return CollidesWith(other, tolerance) ? 0.0 : Index.DistanceTo(other.Index, tolerance);
        }

        /// <summary>
        /// Gets how far this body is from a body not prepared, using the default tolerance.
        /// </summary>
        public double DistanceTo(GeoSolid3 other) => DistanceTo(other, Tolerance.Global);

        /// <summary>
        /// Gets how far this body is from a body not prepared, within a tolerance.
        /// </summary>
        public double DistanceTo(GeoSolid3 other, Tolerance tolerance) =>
            Distance3.DistanceTo(Material, other, tolerance);

        /// <summary>
        /// Gets the shortest segment from this body to another, using the default tolerance.
        /// </summary>
        public GeoLine3 GetShortestLineTo(GeoPreparedSolid3 other) => GetShortestLineTo(other, Tolerance.Global);

        /// <summary>
        /// Gets the shortest segment from this body to another, within a tolerance; of no length where they touch.
        /// </summary>
        /// <remarks>
        /// The two surfaces are meshed and indexed already, so the answer is found by walking the two indexes,
        /// nearest boxes first: the segment
        /// <see cref="Projection3.GetShortestLineTo(GeoSolid3, GeoSolid3, Tolerance)"/> finds on the two materials,
        /// without meshing them again and weighing every pair of faces. Where several pairs are nearest alike, as
        /// between two parallel faces, either may be the one given.
        /// </remarks>
        /// <exception cref="ArgumentNullException">Thrown when the other body is null.</exception>
        public GeoLine3 GetShortestLineTo(GeoPreparedSolid3 other, Tolerance tolerance)
        {
            if (other == null)
            {
                throw new ArgumentNullException(nameof(other));
            }

            if (Index.TryGetShortestLineTo(other.Index, double.PositiveInfinity, tolerance, out GeoLine3 line))
            {
                return line;
            }

            // A surface with nothing on it: answered as it always was.
            return Projection3.GetShortestLineTo(Material, other.Material, tolerance);
        }

        /// <summary>
        /// Gets the shortest segment from this body's surface to another's when it is shorter than a reach.
        /// </summary>
        /// <param name="other">The other body.</param>
        /// <param name="reach">How short the segment has to be.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <param name="line">The segment, as <see cref="GetShortestLineTo(GeoPreparedSolid3, Tolerance)"/> gives it.</param>
        /// <returns>false when the two surfaces come no nearer than the reach.</returns>
        /// <remarks>
        /// One walk of the two indexes answers both whether the bodies come within the reach and where, and two
        /// bodies farther apart than the reach cost no more than the test of their outer boxes. It measures surface
        /// to surface: the caller settles first whether the bodies touch or one holds the other.
        /// </remarks>
        internal bool TryGetShortestLineWithin(
            GeoPreparedSolid3 other,
            double reach,
            Tolerance tolerance,
            out GeoLine3 line
        ) => Index.TryGetShortestLineTo(other.Index, reach, tolerance, out line);

        /// <summary>
        /// Gets one body per region this body shares with another, using the default tolerance.
        /// </summary>
        public GeoSolid3[] Intersect(GeoPreparedSolid3 other) => Intersect(other, Tolerance.Global);

        /// <summary>
        /// Gets one body per region this body shares with another, within a tolerance; empty when they share no
        /// volume.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when the other body is null.</exception>
        public GeoSolid3[] Intersect(GeoPreparedSolid3 other, Tolerance tolerance)
        {
            if (other == null)
            {
                throw new ArgumentNullException(nameof(other));
            }

            if (!Box.CollidesWith(other.Box, tolerance))
            {
                return new GeoSolid3[0];
            }

            // Two convex bodies share one convex region at most, which clipping one by the other's faces finds
            // outright; where it is not plainly a region the general boolean decides, as it always did.
            if (TryIntersectConvex(other, tolerance, out GeoSolid3[] shared))
            {
                return shared;
            }

            return Boolean3.Intersect(Material, other.Material, tolerance);
        }

        /// <summary>
        /// Gets the region this body and another share by clipping, when both are convex and the region is plainly one.
        /// </summary>
        /// <returns>false when either body is not convex, or the clipping leaves it to the general boolean.</returns>
        internal bool TryIntersectConvex(GeoPreparedSolid3 other, Tolerance tolerance, out GeoSolid3[] shared)
        {
            shared = null;

            return _convex
                && other._convex
                && Boolean3.TryIntersectConvex(Material, other.Material, tolerance, out shared);
        }

        /// <summary>
        /// Checks whether a face of either body parts the two where their boxes overlap: the part of this one there
        /// wholly behind the face's plane and the part of the other wholly in front of it, or the other way round,
        /// so that they can touch across the plane but share no volume.
        /// </summary>
        /// <remarks>
        /// <para>
        /// What two bodies share lies where their boxes overlap, so boxes meeting only in a face, an edge or a corner
        /// settle it at once — every contact square to the axes does — and otherwise only the part of each body
        /// inside that overlap need be parted. That part lies within the hull of its own corners, and so does everything on one side of a plane
        /// that all those corners are on, so the corners settle it. They are the corners of each face clipped to the
        /// box — its own corners inside the box, where its edges leave the box and where the box's edges pass
        /// through it — and the corners of the box inside the body. A beam bearing on a column's web between the
        /// flanges is parted this way though the flanges reach past the web's plane, since they lie outside the box
        /// the two share; so is a beam on a flange, a plate on a cap, two blocks side by side. A bolt in a hole it
        /// fills is not, and a pair nothing parts is left for the boolean to decide.
        /// </para>
        /// <para>
        /// The corners are allowed a thousandth of the point tolerance past the plane, which is rounding and no more:
        /// two bodies it lets through overlap by less than that, far below anything the boolean would cut as a
        /// region, so where this says the bodies share no volume the boolean finds none.
        /// </para>
        /// </remarks>
        internal bool IsPartedFrom(GeoPreparedSolid3 other, Tolerance tolerance)
        {
            if (Box.IsEmpty || other.Box.IsEmpty)
            {
                return false;
            }

            double slack = 1E-3 * tolerance.EqualPoint;
            double lowX = Math.Max(Box.Min.X, other.Box.Min.X),
                highX = Math.Min(Box.Max.X, other.Box.Max.X);
            double lowY = Math.Max(Box.Min.Y, other.Box.Min.Y),
                highY = Math.Min(Box.Max.Y, other.Box.Max.Y);
            double lowZ = Math.Max(Box.Min.Z, other.Box.Min.Z),
                highZ = Math.Min(Box.Max.Z, other.Box.Max.Z);

            if (highX - lowX <= slack || highY - lowY <= slack || highZ - lowZ <= slack)
            {
                // The boxes meet in a face, an edge or a corner, or not at all: there is no room to share anything.
                return true;
            }

            var overlap = new GeoAabb3(new GeoPoint3(lowX, lowY, lowZ), new GeoPoint3(highX, highY, highZ));

            // How near a corner of the overlap must be to a body to count as its: the rounding allowance, so that a
            // corner merely within the ordinary tolerance of a face is not taken for part of the body.
            var near = new Tolerance(slack, slack, tolerance.EqualAngleRad, slack);
            GeoPlane3[] sides = Sides(overlap);
            GeoPoint3[] boxCorners = overlap.GetCorners();
            GeoPoint3[] mine = PartWithin(sides, overlap, boxCorners, near);
            GeoPoint3[] theirs = other.PartWithin(sides, overlap, boxCorners, near);

            if (
                HasPartingFace(this, mine, theirs, overlap, tolerance, slack)
                || HasPartingFace(other, theirs, mine, overlap, tolerance, slack)
            )
            {
                return true;
            }

            // Where one body is convex, what the two share lies inside it as well as inside the overlap, and the other
            // body's part of that smaller region may be parted where its part of the whole overlap is not: a beam
            // turned askew reaching a column's web has a box overlapping the flanges too. That part is the other
            // body's faces clipped by the convex body's planes as well, and the corners of the convex body's own part
            // that the other body holds.
            if (
                other._convex
                && HasPartingFace(
                    this,
                    PartWithin(Concat(sides, other.FacePlanes()), overlap, theirs, near),
                    theirs,
                    overlap,
                    tolerance,
                    slack
                )
            )
            {
                return true;
            }

            return _convex
                && HasPartingFace(
                    other,
                    other.PartWithin(Concat(sides, FacePlanes()), overlap, mine, near),
                    mine,
                    overlap,
                    tolerance,
                    slack
                );
        }

        /// <summary>
        /// The planes of this body's faces, facing out.
        /// </summary>
        private GeoPlane3[] FacePlanes()
        {
            var planes = new GeoPlane3[Material.Faces.Count];

            for (int i = 0; i < planes.Length; i++)
            {
                planes[i] = Material.Faces[i].GetPlane();
            }

            return planes;
        }

        private static GeoPlane3[] Concat(GeoPlane3[] first, GeoPlane3[] second)
        {
            var both = new GeoPlane3[first.Length + second.Length];
            first.CopyTo(both, 0);
            second.CopyTo(both, first.Length);
            return both;
        }

        /// <summary>
        /// The planes of the six sides of a box, facing out.
        /// </summary>
        private static GeoPlane3[] Sides(GeoAabb3 box)
        {
            return new[]
            {
                new GeoPlane3(box.Max, GeoVector3.XAxis),
                new GeoPlane3(box.Min, GeoVector3.XAxis.Multiply(-1)),
                new GeoPlane3(box.Max, GeoVector3.YAxis),
                new GeoPlane3(box.Min, GeoVector3.YAxis.Multiply(-1)),
                new GeoPlane3(box.Max, GeoVector3.ZAxis),
                new GeoPlane3(box.Min, GeoVector3.ZAxis.Multiply(-1)),
            };
        }

        /// <summary>
        /// Checks whether a face of one body near the overlap has that body's part of it behind its plane and the
        /// other body's part in front.
        /// </summary>
        private static bool HasPartingFace(
            GeoPreparedSolid3 near,
            GeoPoint3[] nearCorners,
            GeoPoint3[] farCorners,
            GeoAabb3 overlap,
            Tolerance tolerance,
            double slack
        )
        {
            foreach (GeoFace3 face in near.Material.Faces)
            {
                if (!face.GetAabb().CollidesWith(overlap, tolerance))
                {
                    continue;
                }

                GeoPlane3 plane = face.GetPlane();

                if (AllOnOneSide(plane, farCorners, -slack, true) && AllOnOneSide(plane, nearCorners, slack, false))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// The corners of the part of this body's material inside a convex region: every face clipped by the
        /// region's planes, and those of the region's own corners that the body holds.
        /// </summary>
        /// <param name="sides">The planes bounding the region, facing out.</param>
        /// <param name="box">A box holding the region, to pass over faces nowhere near it.</param>
        /// <param name="regionCorners">The corners of the region, or points among which they all are.</param>
        /// <param name="tolerance">How near a point must be to a plane or to the body to count as on it.</param>
        /// <remarks>
        /// Clipping keeps whatever lies on or just past a plane, so there can be more corners than the part has,
        /// never fewer, and more corners only make the part harder to part.
        /// </remarks>
        private GeoPoint3[] PartWithin(GeoPlane3[] sides, GeoAabb3 box, GeoPoint3[] regionCorners, Tolerance tolerance)
        {
            var corners = new List<GeoPoint3>();
            double on = tolerance.EqualPlanar;

            foreach (GeoFace3 face in Material.Faces)
            {
                if (!face.GetAabb().CollidesWith(box, tolerance))
                {
                    continue;
                }

                AddClipped(face.Boundary.Vertices, sides, on, corners);

                foreach (GeoPolygon3 hole in face.Holes)
                {
                    AddClipped(hole.Vertices, sides, on, corners);
                }
            }

            foreach (GeoPoint3 corner in regionCorners)
            {
                if (LocateHere(corner, tolerance) != PointLocation.OutSide)
                {
                    corners.Add(corner);
                }
            }

            return corners.ToArray();
        }

        /// <summary>
        /// Checks whether every point is at least (in front) or at most (behind) a signed distance from a plane.
        /// </summary>
        private static bool AllOnOneSide(GeoPlane3 plane, GeoPoint3[] points, double bound, bool inFront)
        {
            foreach (GeoPoint3 point in points)
            {
                double distance = plane.SignedDistanceTo(point);

                if (inFront ? distance < bound : distance > bound)
                {
                    return false;
                }
            }

            return true;
        }

        private static void AddClipped(
            IReadOnlyList<GeoPoint3> ring,
            GeoPlane3[] sides,
            double on,
            List<GeoPoint3> corners
        )
        {
            IReadOnlyList<GeoPoint3> clipped = ring;

            foreach (GeoPlane3 side in sides)
            {
                clipped = Boolean3.Clip(clipped, side, on, null);

                if (clipped.Count == 0)
                {
                    return;
                }
            }

            corners.AddRange(clipped);
        }

        /// <summary>
        /// Every corner of every face of a body, the rims of holes in faces included.
        /// </summary>
        private static GeoPoint3[] Corners(GeoSolid3 solid)
        {
            var corners = new List<GeoPoint3>();

            foreach (GeoFace3 face in solid.Faces)
            {
                corners.AddRange(face.Boundary.Vertices);

                foreach (GeoPolygon3 hole in face.Holes)
                {
                    corners.AddRange(hole.Vertices);
                }
            }

            return corners.ToArray();
        }

        /// <summary>
        /// Gets where this body and another lie against each other, face to face, using the default tolerance.
        /// </summary>
        public bool TryGetContact(GeoPreparedSolid3 other, out GeoFace3[] contact) =>
            TryGetContact(other, out contact, Tolerance.Global);

        /// <summary>
        /// Gets where this body and another lie against each other, face to face, within a tolerance.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when the other body is null.</exception>
        public bool TryGetContact(GeoPreparedSolid3 other, out GeoFace3[] contact, Tolerance tolerance)
        {
            if (other == null)
            {
                throw new ArgumentNullException(nameof(other));
            }

            return Boolean3.TryGetContact(Material, other.Material, out contact, tolerance);
        }

        #endregion
    }
}
