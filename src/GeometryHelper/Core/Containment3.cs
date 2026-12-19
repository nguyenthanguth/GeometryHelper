using System;
using System.Collections.Generic;
using GeometryHelper;
using GeometryHelper.Enums;
using GeometryHelper.Geometry;

namespace GeometryHelper.Core
{
    /// <summary>
    /// Provides static methods for deciding where a point sits relative to a 3D shape.
    /// <para>
    /// <c>IsPointOn</c> asks about the boundary of a shape, <c>Contains</c> asks whether the shape holds
    /// the point at all, and <c>Locate</c> returns which of the two — or neither — applies. Only shapes
    /// that enclose something offer <c>Contains</c>; a curve has no interior, so asking it to contain a
    /// point would only restate <c>IsPointOn</c>.
    /// </para>
    /// </summary>
    public static class Containment3
    {
        #region Point on curves

        /// <summary>
        /// Checks whether a point lies on a line segment, using the default tolerance.
        /// </summary>
        public static bool IsPointOn(GeoLine3 line, GeoPoint3 point) => IsPointOn(line, point, Tolerance.Global);

        /// <summary>
        /// Checks whether a point lies on a line segment, within a tolerance.
        /// </summary>
        /// <remarks>
        /// The segment is bounded, so a point on its infinite carrier but past an endpoint is not on it.
        /// A degenerate segment is a single point, and the test reduces to comparing against that point.
        /// </remarks>
        public static bool IsPointOn(GeoLine3 line, GeoPoint3 point, Tolerance tolerance)
        {
            return Distance3.DistanceTo(line, point, tolerance) <= tolerance.EqualPoint;
        }

        /// <summary>
        /// Checks whether a point lies on a ray, using the default tolerance.
        /// </summary>
        public static bool IsPointOn(GeoRay3 ray, GeoPoint3 point) => IsPointOn(ray, point, Tolerance.Global);

        /// <summary>
        /// Checks whether a point lies on a ray, within a tolerance.
        /// </summary>
        /// <remarks>
        /// A ray starts at its origin, so a point on its carrier line but behind the origin is not on it.
        /// </remarks>
        public static bool IsPointOn(GeoRay3 ray, GeoPoint3 point, Tolerance tolerance)
        {
            return Distance3.DistanceTo(ray, point) <= tolerance.EqualPoint;
        }

        #endregion

        #region Point and plane

        /// <summary>
        /// Checks whether a point lies on a plane, using the default tolerance.
        /// </summary>
        public static bool IsPointOn(GeoPlane3 plane, GeoPoint3 point) => IsPointOn(plane, point, Tolerance.Global);

        /// <summary>
        /// Checks whether a point lies on a plane, within a tolerance.
        /// </summary>
        /// <remarks>
        /// The threshold is <see cref="Tolerance.EqualPlanar"/> rather than
        /// <see cref="Tolerance.EqualPoint"/>: this is the flatness question, and a plane is unbounded, so
        /// the point being tested can sit arbitrarily far from the plane origin.
        /// </remarks>
        public static bool IsPointOn(GeoPlane3 plane, GeoPoint3 point, Tolerance tolerance)
        {
            return Math.Abs(plane.SignedDistanceTo(point)) <= tolerance.EqualPlanar;
        }

        /// <summary>
        /// Determines which side of a plane a point lies on, using the default tolerance.
        /// </summary>
        public static PlaneSide GetSide(GeoPlane3 plane, GeoPoint3 point) => GetSide(plane, point, Tolerance.Global);

        /// <summary>
        /// Determines which side of a plane a point lies on, within a tolerance.
        /// </summary>
        public static PlaneSide GetSide(GeoPlane3 plane, GeoPoint3 point, Tolerance tolerance)
        {
            double signed = plane.SignedDistanceTo(point);

            if (Math.Abs(signed) <= tolerance.EqualPlanar)
            {
                return PlaneSide.On;
            }

            return signed > 0.0 ? PlaneSide.Above : PlaneSide.Below;
        }

        #endregion

        #region Point and triangle

        /// <summary>
        /// Locates a point relative to a triangle, using the default tolerance.
        /// </summary>
        public static PointLocation Locate(GeoTriangle3 triangle, GeoPoint3 point) =>
            Locate(triangle, point, Tolerance.Global);

        /// <summary>
        /// Locates a point relative to a triangle, within a tolerance.
        /// </summary>
        /// <param name="triangle">The triangle.</param>
        /// <param name="point">The point to locate.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>
        /// <see cref="PointLocation.Inside"/> when the point lies on the triangle away from its edges,
        /// <see cref="PointLocation.OnSide"/> when it lies on an edge, and
        /// <see cref="PointLocation.OutSide"/> otherwise.
        /// </returns>
        /// <remarks>
        /// A triangle is a planar region, so a point counts as inside only when it lies on the carrier
        /// plane as well as within the edges: a point hovering above the middle of a triangle is outside
        /// it. A triangle with no area, by <see cref="GeoTriangle3.IsDegenerate(Tolerance)"/>, has no interior: it is the
        /// segment it has collapsed to, and a point within the point tolerance of one of its sides is on it, the rest outside.
        /// The centroid of the triangle 0.003 by 0.003 is on it at the default tolerance, 0.001 from two of its sides, where it
        /// was outside, and so is the middle of the sliver 100 long and 1E-8 high. The area is read at the tolerance given: at
        /// 1E-5 the triangle 100 long and 0.0005 high holds (50, 0.0002, 0) inside it, though it has no area at the default.
        /// </remarks>
        public static PointLocation Locate(GeoTriangle3 triangle, GeoPoint3 point, Tolerance tolerance)
        {
            // A triangle with no area is the segment it has collapsed to: a point within the point tolerance of a side is on it,
            // and no point is inside it.
            if (triangle.IsDegenerate(tolerance))
            {
                for (int i = 0; i < 3; i++)
                {
                    if (Distance3.DistanceTo(triangle.GetEdgeAt(i), point, tolerance) <= tolerance.EqualPoint)
                    {
                        return PointLocation.OnSide;
                    }
                }

                return PointLocation.OutSide;
            }

            if (Math.Abs(triangle.GetPlane().SignedDistanceTo(point)) > tolerance.EqualPlanar)
            {
                return PointLocation.OutSide;
            }

            // The edge test comes before the barycentric test so that a point sitting within tolerance of
            // an edge reports OnSide from either side of it. Deciding by sign first would split that band
            // in two and make the answer flip across a boundary the tolerance is meant to blur.
            for (int i = 0; i < 3; i++)
            {
                if (Distance3.DistanceTo(triangle.GetEdgeAt(i), point, tolerance) <= tolerance.EqualPoint)
                {
                    return PointLocation.OnSide;
                }
            }

            // Judged as having an area at the tolerance given, not again at the global one.
            if (!triangle.TryGetBarycentricAsItStands(point, out double u, out double v, out double w))
            {
                return PointLocation.OutSide;
            }

            return u >= 0.0 && v >= 0.0 && w >= 0.0 ? PointLocation.Inside : PointLocation.OutSide;
        }

        /// <summary>
        /// Checks whether a triangle holds a point, on its surface or along its edges, using the default
        /// tolerance.
        /// </summary>
        public static bool Contains(GeoTriangle3 triangle, GeoPoint3 point) =>
            Contains(triangle, point, Tolerance.Global);

        /// <summary>
        /// Checks whether a triangle holds a point, on its surface or along its edges, within a tolerance.
        /// </summary>
        public static bool Contains(GeoTriangle3 triangle, GeoPoint3 point, Tolerance tolerance)
        {
            return Locate(triangle, point, tolerance) != PointLocation.OutSide;
        }

        #endregion

        #region Point and polyline

        /// <summary>
        /// Checks whether a point lies on a polyline, using the default tolerance.
        /// </summary>
        public static bool IsPointOn(GeoPolyline3 polyline, GeoPoint3 point) =>
            IsPointOn(polyline, point, Tolerance.Global);

        /// <summary>
        /// Checks whether a point lies on a polyline, within a tolerance.
        /// </summary>
        /// <remarks>
        /// There is deliberately no <c>Contains</c> for a polyline. A curve has no interior, so the
        /// question would only restate this one, and a chain tracing a closed shape would invite the wrong
        /// answer. Convert it with <c>ToPolygon</c> when the enclosed area is what matters.
        /// </remarks>
        public static bool IsPointOn(GeoPolyline3 polyline, GeoPoint3 point, Tolerance tolerance)
        {
            return Distance3.DistanceTo(polyline, point, tolerance) <= tolerance.EqualPoint;
        }

        #endregion

        #region Point and polygon

        /// <summary>
        /// Locates a point relative to a polygon, using the default tolerance.
        /// </summary>
        public static PointLocation Locate(GeoPolygon3 polygon, GeoPoint3 point) =>
            Locate(polygon, point, Tolerance.Global);

        /// <summary>
        /// Locates a point relative to a polygon, within a tolerance.
        /// </summary>
        /// <param name="polygon">The polygon.</param>
        /// <param name="point">The point to locate.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>
        /// <see cref="PointLocation.Inside"/> when the point lies on the polygon away from its edges,
        /// <see cref="PointLocation.OnSide"/> when it lies on an edge, and
        /// <see cref="PointLocation.OutSide"/> otherwise.
        /// </returns>
        /// <remarks>
        /// A polygon is a planar region, so a point counts as inside only when it lies on the carrier
        /// plane as well as within the boundary: a point hovering above the middle of a polygon is outside
        /// it. Within the plane the test is the even-odd rule, counting how many edges a ray from the
        /// point crosses, which is why a self-crossing polygon reports its doubly-enclosed lobes as
        /// outside.
        /// </remarks>
        public static PointLocation Locate(GeoPolygon3 polygon, GeoPoint3 point, Tolerance tolerance)
        {
            if (polygon == null)
            {
                throw new ArgumentNullException(nameof(polygon));
            }

            GeoPlane3 plane = polygon.GetPlane();

            if (Math.Abs(plane.SignedDistanceTo(point)) > tolerance.EqualPlanar)
            {
                return PointLocation.OutSide;
            }

            // The edge test comes first so that a point within tolerance of an edge reports OnSide from
            // either side of it. Deciding by the crossing count first would split that band in two and make
            // the answer flip across a boundary the tolerance is meant to blur.
            for (int i = 0; i < polygon.EdgeCount; i++)
            {
                if (Distance3.DistanceTo(polygon.GetEdgeAt(i), point, tolerance) <= tolerance.EqualPoint)
                {
                    return PointLocation.OnSide;
                }
            }

            return IsInsideLoop(polygon.Vertices, plane, point) ? PointLocation.Inside : PointLocation.OutSide;
        }

        /// <summary>
        /// Counts edge crossings of a closed loop to decide whether a coplanar point is enclosed.
        /// </summary>
        /// <remarks>
        /// The loop is flattened onto the two in-plane axes and read with the even-odd rule. Working in
        /// the plane rather than in space is what makes this a 2D problem with a known answer; the caller
        /// is responsible for having checked that the point lies on the plane, and for the on-edge band,
        /// which this method does not handle and would otherwise decide arbitrarily.
        /// </remarks>
        private static bool IsInsideLoop(IReadOnlyList<GeoPoint3> loop, GeoPlane3 plane, GeoPoint3 point)
        {
            plane.GetAxes(out GeoVector3 uAxis, out GeoVector3 vAxis);

            GeoVector3 offset = plane.Origin.GetVectorTo(point);
            double pu = offset.DotProduct(uAxis);
            double pv = offset.DotProduct(vAxis);

            bool inside = false;
            int count = loop.Count;

            for (int i = 0, j = count - 1; i < count; j = i++)
            {
                GeoVector3 currentOffset = plane.Origin.GetVectorTo(loop[i]);
                GeoVector3 previousOffset = plane.Origin.GetVectorTo(loop[j]);

                double iu = currentOffset.DotProduct(uAxis);
                double iv = currentOffset.DotProduct(vAxis);
                double ju = previousOffset.DotProduct(uAxis);
                double jv = previousOffset.DotProduct(vAxis);

                if (iv > pv != jv > pv && pu < (ju - iu) * (pv - iv) / (jv - iv) + iu)
                {
                    inside = !inside;
                }
            }

            return inside;
        }

        /// <summary>
        /// Checks whether a polygon holds a point, on its surface or along its edges, using the default
        /// tolerance.
        /// </summary>
        public static bool Contains(GeoPolygon3 polygon, GeoPoint3 point) => Contains(polygon, point, Tolerance.Global);

        /// <summary>
        /// Checks whether a polygon holds a point, on its surface or along its edges, within a tolerance.
        /// </summary>
        public static bool Contains(GeoPolygon3 polygon, GeoPoint3 point, Tolerance tolerance)
        {
            return Locate(polygon, point, tolerance) != PointLocation.OutSide;
        }

        /// <summary>
        /// Checks whether a point lies on the boundary of a polygon, using the default tolerance.
        /// </summary>
        public static bool IsPointOn(GeoPolygon3 polygon, GeoPoint3 point) =>
            IsPointOn(polygon, point, Tolerance.Global);

        /// <summary>
        /// Checks whether a point lies on the boundary of a polygon, within a tolerance.
        /// </summary>
        public static bool IsPointOn(GeoPolygon3 polygon, GeoPoint3 point, Tolerance tolerance)
        {
            return Locate(polygon, point, tolerance) == PointLocation.OnSide;
        }

        #endregion

        #region Point and box

        /// <summary>
        /// Locates a point relative to an oriented box, using the default tolerance.
        /// </summary>
        public static PointLocation Locate(GeoObb3 box, GeoPoint3 point) => Locate(box, point, Tolerance.Global);

        /// <summary>
        /// Locates a point relative to an oriented box, within a tolerance.
        /// </summary>
        /// <remarks>
        /// The point is taken into the local frame of the box first, which turns the oriented problem into
        /// three independent comparisons against the extents. A point that is not a number is outside, as it is outside
        /// the box's body; it was inside.
        /// </remarks>
        public static PointLocation Locate(GeoObb3 box, GeoPoint3 point, Tolerance tolerance)
        {
            if (box == null)
            {
                throw new ArgumentNullException(nameof(box));
            }

            GeoPoint3 local = box.CoordinateSystem.ToLocal(point);
            double t = tolerance.EqualPoint;

            double overX = Math.Abs(local.X) - box.ExtentX;
            double overY = Math.Abs(local.Y) - box.ExtentY;
            double overZ = Math.Abs(local.Z) - box.ExtentZ;

            if (!(overX <= t) || !(overY <= t) || !(overZ <= t))
            {
                return PointLocation.OutSide;
            }

            bool onSurface = Math.Abs(overX) <= t || Math.Abs(overY) <= t || Math.Abs(overZ) <= t;

            return onSurface ? PointLocation.OnSide : PointLocation.Inside;
        }

        /// <summary>
        /// Checks whether an oriented box holds a point, using the default tolerance.
        /// </summary>
        public static bool Contains(GeoObb3 box, GeoPoint3 point) => Contains(box, point, Tolerance.Global);

        /// <summary>
        /// Checks whether an oriented box holds a point, within a tolerance.
        /// </summary>
        public static bool Contains(GeoObb3 box, GeoPoint3 point, Tolerance tolerance)
        {
            return Locate(box, point, tolerance) != PointLocation.OutSide;
        }

        #endregion

        #region Point and solid

        /// <summary>
        /// Locates a point relative to a solid, using the default tolerance.
        /// </summary>
        public static PointLocation Locate(GeoSolid3 solid, GeoPoint3 point) => Locate(solid, point, Tolerance.Global);

        /// <summary>
        /// Locates a point relative to a solid, within a tolerance.
        /// </summary>
        /// <param name="solid">The solid; its boundary is assumed closed.</param>
        /// <param name="point">The point to locate.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>
        /// <see cref="PointLocation.OnSide"/> when the point lies where the material ends — on a face of the
        /// solid outside every opening, or on the wall of an opening where that wall runs through the body —
        /// <see cref="PointLocation.Inside"/> when it lies in the material, and
        /// <see cref="PointLocation.OutSide"/> otherwise, openings included.
        /// </returns>
        /// <remarks>
        /// Interior points are found by counting how many faces a ray from the point crosses: an odd count
        /// means it started inside. The answer is only as good as the boundary — an open shell has no
        /// inside and the count means nothing — which is what <see cref="GeoSolid3.IsClosed()"/> is for.
        /// <para>
        /// An opening is asked first, because it takes away everything strictly inside it, the body's own
        /// skin included. A plate's top face is a whole square even where a bolt hole passes through it, so a
        /// point in the middle of the hole at the level of that face is on a face and in empty space at once,
        /// and empty space is the answer. The wall of an opening drawn overshooting a face, as a through-hole
        /// usually is, is boundary only where it runs through the body.
        /// </para>
        /// <para>
        /// However small the tolerance, a face holds a crossing to the rounding of the body's coordinates, 1E-15 of the
        /// largest, on its plane and past its rim, and below that rounding a crossing within twice it of a rim sends the ray
        /// off in another direction; whether a face lies ahead of the point or behind it is read by the tolerance given. At a
        /// tolerance of nought a point on the axis of a cylinder is inside it, though the first ray cast runs through the seam
        /// of two of its sides, and so are the 1 000 points tried inside a cylinder 40 across and 50 tall and a cone, their
        /// axes leaning in space, where the rounding refused the crossing of nearly every face and read most of them outside.
        /// The planes of fan triangles far out can be rounded by more, and a point on the axis of a cylinder of 1 080 sides
        /// 1E7 out may still be read outside.
        /// </para>
        /// <para>
        /// A body far out, reaching more than 2^20 and more than 1 024 times the size of its box from the origin, is asked
        /// near the origin, in the frame its booleans are worked out in, the point moved in with it coordinate by coordinate;
        /// so are its distance, its signed distance, its nearest point and its shortest line to a point, and where a ray, a
        /// segment or a line meets it, collides with it or stands from it, what has a place moved back out. Where it stood,
        /// its openings were cut and its faces read within a trillionth of the coordinates: of 636 points half a thousandth in
        /// and out from a plate 200 by 100 by 3 a thousand million out, with two openings up from its floor whose ceilings
        /// stood 0.0009 apart, 12 had another nearest point than at the origin. Below a trillionth of the coordinates a 256th
        /// of the reach out the body is asked where it stands, as before.
        /// </para>
        /// </remarks>
        public static PointLocation Locate(GeoSolid3 solid, GeoPoint3 point, Tolerance tolerance)
        {
            if (solid == null)
            {
                throw new ArgumentNullException(nameof(solid));
            }

            // A body far out is asked near the origin, the point moved in with it; see Boolean3.FarBody.
            if (Boolean3.FarBody.TryFor(solid, tolerance, out Boolean3.FarBody far))
            {
                return Boolean3.FarFrame.Inside(() => Locate(far.Moved, far.In(point), tolerance));
            }

            // A point beyond the bounding box is beyond every face and every opening, and the ray casting
            // below cannot say otherwise. Settling it here turns the common case — a point nowhere near the
            // body — from a pass over every face plus up to five rays into one pass over the corners.
            if (solid.GetAabb().DistanceTo(point) > tolerance.EqualPoint)
            {
                return PointLocation.OutSide;
            }

            // An opening takes away everything strictly inside it, the body's own skin included, so it is asked
            // before the faces are: a point in the middle of a bolt hole at the level of the plate's top face is
            // on that face and in the hole at once, and the hole wins.
            bool onAnOpeningWall = false;

            foreach (GeoSolid3 opening in solid.Openings)
            {
                PointLocation inOpening = Locate(opening, point, tolerance);

                if (inOpening == PointLocation.Inside)
                {
                    return PointLocation.OutSide;
                }

                onAnOpeningWall |= inOpening == PointLocation.OnSide;
            }

            // On the wall of an opening, the point is where the material ends only if material stands across that wall. The
            // mouth of an opening flush with a face, and the wall two abutting openings share, have none across them.
            if (onAnOpeningWall && TryMaterialAcrossAnOpeningWall(solid, point, tolerance, out bool across))
            {
                return across ? PointLocation.OnSide : PointLocation.OutSide;
            }

            if (OnAFace(solid, point, tolerance))
            {
                return PointLocation.OnSide;
            }

            bool inBody = IsInsideByRayCast(solid, point, tolerance);

            // The wall of an opening is where the material ends only where it runs through the body; a hole
            // drawn overshooting a face has walls standing out in empty space as well.
            if (onAnOpeningWall)
            {
                return inBody ? PointLocation.OnSide : PointLocation.OutSide;
            }

            return inBody ? PointLocation.Inside : PointLocation.OutSide;
        }

        /// <summary>
        /// Asks whether material stands across a wall of an opening from a point of that wall.
        /// </summary>
        /// <param name="solid">The body, whose opening the point is on the wall of.</param>
        /// <param name="point">The point, on the wall of an opening and inside none.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <param name="across">Whether there is material on either side of a face of an opening that holds the point.</param>
        /// <returns>false when no face of any opening holds the point, which leaves the question to the faces of the body.</returns>
        /// <remarks>
        /// Material is looked for three point tolerances off the face on each side, where it is a point of the body that
        /// stands in no opening. Of the two sides of a face of an opening one is the opening, so material there is on the
        /// other: a point in the mouth of a pocket flush with the top has the pocket under it and the air over it, and a
        /// point on the wall of two openings that abut has an opening on each side. The foot of the point on the face is
        /// moved three point tolerances into the face first, so that a point on the rim of a face is looked past from the
        /// face and not from its edge, where the seam of the opening beside it would lie across the way.
        /// </remarks>
        private static bool TryMaterialAcrossAnOpeningWall(
            GeoSolid3 solid,
            GeoPoint3 point,
            Tolerance tolerance,
            out bool across
        )
        {
            across = false;
            bool held = false;
            double step = tolerance.EqualPoint * 3.0;

            foreach (GeoSolid3 opening in solid.Openings)
            {
                foreach (GeoFace3 face in opening.Faces)
                {
                    if (face.GetAabb().DistanceTo(point) > tolerance.EqualPoint)
                    {
                        continue;
                    }

                    GeoPoint3 foot = Projection3.ProjectToFace(face, point, tolerance, tolerance);

                    if (Distance3.DistanceTo(foot, point) > tolerance.EqualPoint)
                    {
                        continue;
                    }

                    held = true;

                    // The foot is moved a step into the face, so that a point on its rim is looked past from the face and not
                    // from its edge, where the seam of the opening beside it would lie across the way.
                    GeoVector3 inwards = foot.GetVectorTo(face.Centroid);
                    GeoPoint3 from = inwards.Length > step ? foot.Add(inwards.Multiply(step / inwards.Length)) : foot;
                    GeoVector3 normal = face.Normal;

                    if (
                        IsMaterial(solid, from.Add(normal.Multiply(step)), tolerance)
                        || IsMaterial(solid, from.Add(normal.Multiply(-step)), tolerance)
                    )
                    {
                        across = true;
                        return true;
                    }
                }
            }

            return held;
        }

        /// <summary>
        /// Whether a point is in the material of a body: in its skin, and in none of its openings.
        /// </summary>
        private static bool IsMaterial(GeoSolid3 solid, GeoPoint3 point, Tolerance tolerance)
        {
            if (solid.GetAabb().DistanceTo(point) > tolerance.EqualPoint)
            {
                return false;
            }

            foreach (GeoSolid3 opening in solid.Openings)
            {
                if (Locate(opening, point, tolerance) == PointLocation.Inside)
                {
                    return false;
                }
            }

            return OnAFace(solid, point, tolerance) || IsInsideByRayCast(solid, point, tolerance);
        }

        /// <summary>
        /// Whether a point is on a face of a body, openings left out of it.
        /// </summary>
        private static bool OnAFace(GeoSolid3 solid, GeoPoint3 point, Tolerance tolerance)
        {
            foreach (GeoFace3 face in solid.Faces)
            {
                // The box of a face is a handful of comparisons; projecting a point onto the face itself is
                // not. Most faces of a body are nowhere near any given point, so the cheap test is what
                // decides for them.
                if (face.GetAabb().DistanceTo(point) > tolerance.EqualPoint)
                {
                    continue;
                }

                // The foot of the point on the face is held up to the tolerance past its rim: this is where a point is on
                // the surface, and it is read so, not as the exact gap Distance3.DistanceTo(GeoFace3, GeoPoint3) gives.
                if (
                    Distance3.DistanceTo(Projection3.ProjectToFace(face, point, tolerance, tolerance), point)
                    <= tolerance.EqualPoint
                )
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Decides whether a point sits inside a closed boundary by counting ray crossings.
        /// </summary>
        /// <remarks>
        /// A ray that grazes an edge, or passes exactly through a vertex, is counted once by one face and
        /// twice or not at all by its neighbour, and the parity comes out wrong. Rather than trying to
        /// resolve those cases the ray is simply thrown again in another direction, since the chance of
        /// several unrelated directions all landing on an edge is negligible. The directions are fixed
        /// rather than random so that the same question always gets the same answer.
        /// <para>
        /// Every direction comes back ambiguous where the body is thinner than twice the band and the point stands near
        /// one of its sides: every ray crosses a face within the band of a rim, the side itself if it reaches it. A point
        /// of a cell of a plate 0.035 thick, 0.013 in from its side, was called outside so. There the faces are summed by
        /// the turns they make about the point, which no edge makes ambiguous; see <see cref="Turns"/>. A boundary that
        /// turns no whole number of times, as one open somewhere can, is not read, and claims no point.
        /// </para>
        /// <para>
        /// The point stands further than the point tolerance from every face, as <see cref="Locate(GeoSolid3, GeoPoint3, Tolerance)"/>
        /// settled before it asked.
        /// </para>
        /// </remarks>
        private static bool IsInsideByRayCast(GeoSolid3 solid, GeoPoint3 point, Tolerance tolerance)
        {
            GeoVector3[] directions =
            {
                new GeoVector3(0.5773502691896258, 0.5773502691896258, 0.5773502691896258),
                new GeoVector3(-0.2672612419124244, 0.5345224838248488, 0.8017837257372732),
                new GeoVector3(0.8017837257372732, -0.2672612419124244, 0.5345224838248488),
                new GeoVector3(0.4082482904638631, 0.8164965809277261, -0.4082482904638631),
                new GeoVector3(-0.6666666666666666, 0.3333333333333333, 0.6666666666666666),
            };

            // A crossing landing this close to the rim of a face is what makes the parity unreliable: a face
            // holds a point up to the point tolerance beyond its rim, so a crossing that near an edge can be
            // counted by the face beyond it as well. Twice the tolerance catches that. A band much wider refuses
            // ordinary crossings of narrow faces instead: at a hundred times a tolerance of a hundredth, every
            // crossing of the millimetre-wide faces round a bolt landed in it, and every ray came back refused. Never less than
            // the rounding of numbers the size of the body's: at a tolerance of nought a face holds a crossing that rounding past
            // its rim, and one on the seam of two faces, held by both, sends the ray off again.
            double rounding = Intersection3.Rounding(solid.GetAabb(), point);
            double grazeBand = Math.Max(tolerance.EqualPoint, rounding) * 2.0;
            Tolerance holding = Intersection3.Holding(rounding, tolerance);

            foreach (GeoVector3 direction in directions)
            {
                GeoRay3 ray = new GeoRay3(point, direction);
                int crossings = 0;
                bool ambiguous = false;

                foreach (GeoFace3 face in solid.Faces)
                {
                    if (!Intersection3.TryCrossFace(ray, face, out GeoPoint3 hit, tolerance, holding, true))
                    {
                        continue;
                    }

                    if (NearARim(face, hit, grazeBand, tolerance))
                    {
                        ambiguous = true;
                        break;
                    }

                    crossings++;
                }

                if (!ambiguous)
                {
                    return crossings % 2 == 1;
                }
            }

            double turns = Turns(solid, point, tolerance);
            double whole = Math.Round(turns);

            return Math.Abs(turns - whole) < 0.25 && Math.Abs(whole % 2.0) == 1.0;
        }

        /// <summary>
        /// How many times the faces of a body turn about a point: the solid angle they subtend at it, over the whole
        /// sphere's. One for a point of the material of a closed body wound outwards, none for a point outside it or in a
        /// cavity of it.
        /// </summary>
        /// <remarks>
        /// Each face is summed by the triangles lying in it, holes left open, rather than by the fan of its boundary: the
        /// triangles of a fan reach outside a concave face, and one passing through the point, as across the notch of a
        /// face in whose plane the point stands, has no solid angle to give. The triangles in a face do not come within
        /// the point tolerance of the point.
        /// </remarks>
        private static double Turns(GeoSolid3 solid, GeoPoint3 point, Tolerance tolerance)
        {
            double total = 0.0;

            foreach (GeoFace3 face in solid.Faces)
            {
                foreach (GeoTriangle3 triangle in face.TriangulateSurface(tolerance))
                {
                    // Van Oosterom and Strackee: the solid angle of a triangle seen from a point, positive where the point
                    // stands behind it, as a point of the material stands behind the faces round it.
                    GeoVector3 a = point.GetVectorTo(triangle.A);
                    GeoVector3 b = point.GetVectorTo(triangle.B);
                    GeoVector3 c = point.GetVectorTo(triangle.C);
                    double la = a.Length,
                        lb = b.Length,
                        lc = c.Length;
                    double across = a.DotProduct(b.CrossProduct(c));
                    double along = la * lb * lc + a.DotProduct(b) * lc + a.DotProduct(c) * lb + b.DotProduct(c) * la;

                    total += 2.0 * Math.Atan2(across, along);
                }
            }

            return total / (4.0 * Math.PI);
        }

        /// <summary>
        /// Whether a crossing of a face lands within a distance of its rim or of the rim of one of its holes.
        /// </summary>
        /// <remarks>
        /// A hole's rim is as much an edge of the face as the outer one: a ray rising through a hole a hair short of its rim
        /// is held by the face within the tolerance, and counted as a crossing although it passes through no material
        /// there. Measured from the outer rim alone, such a crossing passed as a clean one, and a point of a plate whose
        /// first ray left through the wall of a hole and rose that close to its far side came out of the plate. A hole's rim
        /// is measured in the plane of the boundary, as the face holds a point against it: a hole standing off that plane
        /// put a crossing the face holds further from its rim in space than the band.
        /// </remarks>
        private static bool NearARim(GeoFace3 face, GeoPoint3 hit, double band, Tolerance tolerance)
        {
            if (Distance3.DistanceTo(Projection3.ProjectToRim(face.Boundary, hit, tolerance), hit) <= band)
            {
                return true;
            }

            GeoPlane3 plane = face.Boundary.GetPlane();

            foreach (GeoPolygon3 hole in face.Holes)
            {
                if (DistanceInPlane(hole, plane, hit) <= band)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Checks whether a solid holds a point, using the default tolerance.
        /// </summary>
        public static bool Contains(GeoSolid3 solid, GeoPoint3 point) => Contains(solid, point, Tolerance.Global);

        /// <summary>
        /// Checks whether a solid holds a point, within a tolerance.
        /// </summary>
        public static bool Contains(GeoSolid3 solid, GeoPoint3 point, Tolerance tolerance)
        {
            return Locate(solid, point, tolerance) != PointLocation.OutSide;
        }

        #endregion

        #region Point and circle

        /// <summary>
        /// Locates a point relative to a circular disc, using the default tolerance.
        /// </summary>
        public static PointLocation Locate(GeoCircle3 circle, GeoPoint3 point) =>
            Locate(circle, point, Tolerance.Global);

        /// <summary>
        /// Locates a point relative to a circular disc, within a tolerance.
        /// </summary>
        /// <remarks>
        /// A disc is a planar region like a polygon, so a point counts as inside only when it lies on the
        /// carrying plane as well as within the radius: a point hovering above the centre is outside it.
        /// </remarks>
        public static PointLocation Locate(GeoCircle3 circle, GeoPoint3 point, Tolerance tolerance)
        {
            if (Math.Abs(circle.GetPlane().SignedDistanceTo(point)) > tolerance.EqualPlanar)
            {
                return PointLocation.OutSide;
            }

            double distance = circle.Center.DistanceTo(point);

            if (Math.Abs(distance - circle.Radius) <= tolerance.EqualPoint)
            {
                return PointLocation.OnSide;
            }

            return distance < circle.Radius ? PointLocation.Inside : PointLocation.OutSide;
        }

        /// <summary>
        /// Checks whether a circular disc holds a point, using the default tolerance.
        /// </summary>
        public static bool Contains(GeoCircle3 circle, GeoPoint3 point) => Contains(circle, point, Tolerance.Global);

        /// <summary>
        /// Checks whether a circular disc holds a point, within a tolerance.
        /// </summary>
        public static bool Contains(GeoCircle3 circle, GeoPoint3 point, Tolerance tolerance)
        {
            return Locate(circle, point, tolerance) != PointLocation.OutSide;
        }

        /// <summary>
        /// Checks whether a point lies on the circumference of a circle, using the default tolerance.
        /// </summary>
        public static bool IsPointOn(GeoCircle3 circle, GeoPoint3 point) => IsPointOn(circle, point, Tolerance.Global);

        /// <summary>
        /// Checks whether a point lies on the circumference of a circle, within a tolerance.
        /// </summary>
        public static bool IsPointOn(GeoCircle3 circle, GeoPoint3 point, Tolerance tolerance)
        {
            return Locate(circle, point, tolerance) == PointLocation.OnSide;
        }

        #endregion

        #region Point and face

        /// <summary>
        /// Locates a point relative to a face, using the default tolerance.
        /// </summary>
        public static PointLocation Locate(GeoFace3 face, GeoPoint3 point) => Locate(face, point, Tolerance.Global);

        /// <summary>
        /// Locates a point relative to a face, within a tolerance.
        /// </summary>
        /// <remarks>
        /// A point inside a hole is outside the face, and a point on the rim of a hole is on the face
        /// boundary, since the rim is as much an edge of the material as the outer loop is.
        /// <para>
        /// The holes are read in the plane of the boundary, as the face is: a hole may stand off that plane by
        /// up to the planar tolerance, as one a modeller cut can, and read in its own plane it held nothing of
        /// a point on the face's a thousandth below, so that a point in the hole was inside the material.
        /// </para>
        /// </remarks>
        public static PointLocation Locate(GeoFace3 face, GeoPoint3 point, Tolerance tolerance)
        {
            if (face == null)
            {
                throw new ArgumentNullException(nameof(face));
            }

            PointLocation outer = Locate(face.Boundary, point, tolerance);

            if (outer != PointLocation.Inside)
            {
                return outer;
            }

            GeoPlane3 plane = face.Boundary.GetPlane();

            foreach (GeoPolygon3 hole in face.Holes)
            {
                PointLocation inHole = LocateInPlane(hole, plane, point, tolerance);

                if (inHole == PointLocation.OnSide)
                {
                    return PointLocation.OnSide;
                }

                if (inHole == PointLocation.Inside)
                {
                    return PointLocation.OutSide;
                }
            }

            return PointLocation.Inside;
        }

        /// <summary>
        /// Locates a point against a ring laid onto a plane: within the point tolerance of a side, along the plane, it is on
        /// it, and otherwise inside or outside as the ring winds about it there.
        /// </summary>
        internal static PointLocation LocateInPlane(
            GeoPolygon3 ring,
            GeoPlane3 plane,
            GeoPoint3 point,
            Tolerance tolerance
        )
        {
            if (DistanceInPlane(ring, plane, point) <= tolerance.EqualPoint)
            {
                return PointLocation.OnSide;
            }

            return IsInsideLoop(ring.Vertices, plane, point) ? PointLocation.Inside : PointLocation.OutSide;
        }

        /// <summary>
        /// The distance from a point to the sides of a ring, both laid onto a plane, measured along it.
        /// </summary>
        private static double DistanceInPlane(GeoPolygon3 ring, GeoPlane3 plane, GeoPoint3 point)
        {
            GeoVector3 normal = plane.Normal;
            GeoVector3 Laid(GeoPoint3 p)
            {
                GeoVector3 offset = plane.Origin.GetVectorTo(p);
                return offset.Subtract(normal.Multiply(offset.DotProduct(normal)));
            }

            GeoVector3 at = Laid(point);
            double nearestSquared = double.MaxValue;
            IReadOnlyList<GeoPoint3> corners = ring.Vertices;

            for (int i = 0; i < corners.Count; i++)
            {
                GeoVector3 a = Laid(corners[i]);
                GeoVector3 side = Laid(corners[(i + 1) % corners.Count]).Subtract(a);
                GeoVector3 toPoint = at.Subtract(a);
                double lengthSquared = side.LengthSquared;
                double t =
                    lengthSquared > 0.0 ? Math.Max(0.0, Math.Min(1.0, toPoint.DotProduct(side) / lengthSquared)) : 0.0;
                nearestSquared = Math.Min(nearestSquared, toPoint.Subtract(side.Multiply(t)).LengthSquared);
            }

            return Math.Sqrt(nearestSquared);
        }

        /// <summary>
        /// Checks whether a face holds a point, using the default tolerance.
        /// </summary>
        public static bool Contains(GeoFace3 face, GeoPoint3 point) => Contains(face, point, Tolerance.Global);

        /// <summary>
        /// Checks whether a face holds a point, within a tolerance.
        /// </summary>
        public static bool Contains(GeoFace3 face, GeoPoint3 point, Tolerance tolerance)
        {
            return Locate(face, point, tolerance) != PointLocation.OutSide;
        }

        #endregion
    }
}
