using System;
using System.Collections.Generic;
using GeometryHelper;
using GeometryHelper.Enums;
using GeometryHelper.Geometry;

namespace GeometryHelper.Core
{
    /// <summary>
    /// Provides static methods for cutting 3D geometry into pieces.
    /// <para>
    /// A curve is cut at a position along it or wherever a plane crosses it, and the pieces come back in
    /// order along the subject, so the first piece always holds its start point and the last holds its
    /// end point. A region or a body is cut by a plane and the pieces come back sorted by side.
    /// </para>
    /// <para>
    /// Every overload reports <c>false</c> when there was nothing to cut — the cutter missed, or it only
    /// grazed an endpoint — and in that case still hands back the subject as a single piece rather than a
    /// null array, so a caller can use the result either way.
    /// </para>
    /// </summary>
    public static class Splition3
    {
        #region Line

        /// <summary>
        /// Splits a line segment at an arc length from its start, using the default tolerance.
        /// </summary>
        public static bool TrySplitAtDistance(GeoLine3 line, double distance, out GeoLine3[] pieces)
        {
            return TrySplitAtDistance(line, distance, out pieces, Tolerance.Global);
        }

        /// <summary>
        /// Splits a line segment at an arc length from its start, within a tolerance.
        /// </summary>
        /// <param name="line">The segment to cut.</param>
        /// <param name="distance">Where to cut, measured from the start point.</param>
        /// <param name="pieces">The pieces in order along the segment.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>false when the position falls outside the segment or onto one of its endpoints.</returns>
        /// <remarks>
        /// A cut at an endpoint is refused rather than producing a piece of zero length, so no piece ever
        /// comes back shorter than the tolerance.
        /// </remarks>
        public static bool TrySplitAtDistance(
            GeoLine3 line,
            double distance,
            out GeoLine3[] pieces,
            Tolerance tolerance
        )
        {
            pieces = new[] { line };

            if (!line.IsValid || !Guard.IsFinite(distance))
            {
                return false;
            }

            if (distance <= tolerance.EqualPoint || distance >= line.Length - tolerance.EqualPoint)
            {
                return false;
            }

            GeoPoint3 cut = Parametrization3.GetPointAtDistance(line, distance);

            pieces = new[] { new GeoLine3(line.StartPoint, cut), new GeoLine3(cut, line.EndPoint) };

            return true;
        }

        /// <summary>
        /// Splits a line segment at a point on it, using the default tolerance.
        /// </summary>
        public static bool TrySplitBy(GeoLine3 line, GeoPoint3 point, out GeoLine3[] pieces)
        {
            return TrySplitBy(line, point, out pieces, Tolerance.Global);
        }

        /// <summary>
        /// Splits a line segment at a point on it, within a tolerance.
        /// </summary>
        /// <returns>
        /// false when the point does not lie on the segment, or lies on one of its endpoints.
        /// </returns>
        /// <remarks>
        /// <para>
        /// A point off the subject is refused rather than being projected onto it and cut at, because a
        /// caller who passed the wrong point would otherwise get a plausible answer to a question they did
        /// not ask.
        /// </para>
        /// <para>
        /// The place is measured along the segment as it is however much shorter than the global tolerance, so are those
        /// a plane, a polygon or a face cut it at, and those of the cuts by an oriented or axis-aligned box and of the cuts of
        /// a polyline's legs by a plane, a box, a polygon or a face: at a billionth, the segment from (5, 5, 0.0004) to
        /// (5, 5, -0.0005) is cut at (5, 5, 0), where the place was measured at the global thousandth, at its start, and the
        /// segment came back whole.
        /// </para>
        /// </remarks>
        public static bool TrySplitBy(GeoLine3 line, GeoPoint3 point, out GeoLine3[] pieces, Tolerance tolerance)
        {
            pieces = new[] { line };

            if (!Containment3.IsPointOn(line, point, tolerance))
            {
                return false;
            }

            return TrySplitAtDistance(line, DistanceAlong(line, point), out pieces, tolerance);
        }

        /// <summary>
        /// Splits a line segment at several arc lengths at once, using the default tolerance.
        /// </summary>
        public static GeoLine3[] SplitAtDistances(GeoLine3 line, IEnumerable<double> distances)
        {
            return SplitAtDistances(line, distances, Tolerance.Global);
        }

        /// <summary>
        /// Splits a line segment at several arc lengths at once, within a tolerance.
        /// </summary>
        /// <remarks>
        /// Positions outside the segment or on its endpoints are skipped, and positions closer together
        /// than the tolerance are merged, so no piece comes back shorter than the tolerance whatever is
        /// passed in.
        /// </remarks>
        public static GeoLine3[] SplitAtDistances(GeoLine3 line, IEnumerable<double> distances, Tolerance tolerance)
        {
            if (distances == null)
            {
                throw new ArgumentNullException(nameof(distances));
            }

            List<double> cuts = CollectCuts(distances, line.Length, tolerance);

            if (cuts.Count == 0)
            {
                return new[] { line };
            }

            GeoLine3[] pieces = new GeoLine3[cuts.Count + 1];
            GeoPoint3 previous = line.StartPoint;

            for (int i = 0; i < cuts.Count; i++)
            {
                GeoPoint3 cut = Parametrization3.GetPointAtDistance(line, cuts[i]);
                pieces[i] = new GeoLine3(previous, cut);
                previous = cut;
            }

            pieces[cuts.Count] = new GeoLine3(previous, line.EndPoint);

            return pieces;
        }

        /// <summary>
        /// Sorts, clamps and de-duplicates a set of cut positions along a curve of a given length.
        /// </summary>
        private static List<double> CollectCuts(IEnumerable<double> distances, double totalLength, Tolerance tolerance)
        {
            List<double> sorted = new List<double>();

            foreach (double distance in distances)
            {
                if (distance > tolerance.EqualPoint && distance < totalLength - tolerance.EqualPoint)
                {
                    sorted.Add(distance);
                }
            }

            sorted.Sort();

            List<double> kept = new List<double>();

            foreach (double distance in sorted)
            {
                if (kept.Count == 0 || distance - kept[kept.Count - 1] > tolerance.EqualPoint)
                {
                    kept.Add(distance);
                }
            }

            return kept;
        }

        /// <summary>
        /// Splits a line segment where a plane crosses it, using the default tolerance.
        /// </summary>
        public static bool TrySplitBy(GeoLine3 line, GeoPlane3 cutter, out GeoLine3[] pieces)
        {
            return TrySplitBy(line, cutter, out pieces, Tolerance.Global);
        }

        /// <summary>
        /// Splits a line segment where a plane crosses it, within a tolerance.
        /// </summary>
        /// <remarks>
        /// The pieces come back in order along the segment, so which side each one is on follows from
        /// where the segment started. A segment lying in the plane is not cut, for the same reason
        /// <c>Intersection3</c> refuses it: every point of it would be a cut.
        /// </remarks>
        public static bool TrySplitBy(GeoLine3 line, GeoPlane3 cutter, out GeoLine3[] pieces, Tolerance tolerance)
        {
            pieces = new[] { line };

            if (!Intersection3.TryCross(line, cutter, out GeoPoint3 cut, tolerance))
            {
                return false;
            }

            return TrySplitBy(line, cut, out pieces, tolerance);
        }

        #endregion

        #region Polyline

        /// <summary>
        /// Splits a polyline at an arc length from its start, using the default tolerance.
        /// </summary>
        public static bool TrySplitAtDistance(GeoPolyline3 polyline, double distance, out GeoPolyline3[] pieces)
        {
            return TrySplitAtDistance(polyline, distance, out pieces, Tolerance.Global);
        }

        /// <summary>
        /// Splits a polyline at an arc length from its start, within a tolerance.
        /// </summary>
        public static bool TrySplitAtDistance(
            GeoPolyline3 polyline,
            double distance,
            out GeoPolyline3[] pieces,
            Tolerance tolerance
        )
        {
            if (polyline == null)
            {
                throw new ArgumentNullException(nameof(polyline));
            }

            pieces = new[] { polyline };

            if (!Guard.AreValid(polyline.Vertices) || !Guard.IsFinite(distance))
            {
                return false;
            }

            GeoPolyline3[] result = SplitAtDistances(polyline, new[] { distance }, tolerance);

            if (result.Length < 2)
            {
                return false;
            }

            pieces = result;
            return true;
        }

        /// <summary>
        /// Splits a polyline at a point on it, using the default tolerance.
        /// </summary>
        public static bool TrySplitBy(GeoPolyline3 polyline, GeoPoint3 point, out GeoPolyline3[] pieces)
        {
            return TrySplitBy(polyline, point, out pieces, Tolerance.Global);
        }

        /// <summary>
        /// Splits a polyline at a point on it, within a tolerance.
        /// </summary>
        public static bool TrySplitBy(
            GeoPolyline3 polyline,
            GeoPoint3 point,
            out GeoPolyline3[] pieces,
            Tolerance tolerance
        )
        {
            if (polyline == null)
            {
                throw new ArgumentNullException(nameof(polyline));
            }

            pieces = new[] { polyline };

            if (!Containment3.IsPointOn(polyline, point, tolerance))
            {
                return false;
            }

            return TrySplitAtDistance(
                polyline,
                Parametrization3.GetDistanceAtPoint(polyline, point, tolerance),
                out pieces,
                tolerance
            );
        }

        /// <summary>
        /// Splits a polyline at several arc lengths at once, using the default tolerance.
        /// </summary>
        public static GeoPolyline3[] SplitAtDistances(GeoPolyline3 polyline, IEnumerable<double> distances)
        {
            return SplitAtDistances(polyline, distances, Tolerance.Global);
        }

        /// <summary>
        /// Splits a polyline at several arc lengths at once, within a tolerance.
        /// </summary>
        /// <remarks>
        /// <para>
        /// A cut position that falls within tolerance of an existing vertex snaps onto it rather than
        /// adding a vertex beside it, so no edge comes back shorter than the tolerance either.
        /// </para>
        /// <para>
        /// Every piece starts where the one before it ended, on the polyline: at a hundredth, the polyline from (0, 0, 0) to
        /// (10, 0, 0) and on to (10, 10, 0) cut at 9.995 comes back as two pieces meeting at the corner, where the second
        /// started at (10, -0.005, 0), the cut carried back along the next leg off the polyline, and cut at 10.005 the second
        /// started 0.005 past the corner the first ended at. A cut on a leg no longer than the tolerance is made where the
        /// piece before it ends. The pieces keep what the tolerance asked keeps, however much shorter than the global
        /// tolerance: at a billionth, the polyline from (0, 0, 0) to (10, 0, 0) cut at 5 and 5.0005 gives a piece 0.0005
        /// long, where it threw.
        /// </para>
        /// <para>
        /// The last piece ends where the polyline does. A last leg no longer than the tolerance takes the corner before it, as
        /// a first one is taken by the start: at a hundredth, the polyline from (0, 0, 0) to (10, 0, 0) and on to
        /// (10, 0.006, 0) cut at 5 gives the pieces from (0, 0, 0) to (5, 0, 0) and from there to (10, 0.006, 0), where the
        /// second ended at the corner (10, 0, 0) and the end was lost. Cut at 9.995, the cut lands on the corner and would
        /// leave only that leg, 0.006 long, after it, so it is not made and the polyline comes back whole, where it came back
        /// as one piece ending at the corner.
        /// </para>
        /// </remarks>
        public static GeoPolyline3[] SplitAtDistances(
            GeoPolyline3 polyline,
            IEnumerable<double> distances,
            Tolerance tolerance
        )
        {
            if (polyline == null)
            {
                throw new ArgumentNullException(nameof(polyline));
            }

            if (distances == null)
            {
                throw new ArgumentNullException(nameof(distances));
            }

            List<double> cuts = CollectCuts(distances, polyline.Length, tolerance);

            if (cuts.Count == 0)
            {
                return new[] { polyline };
            }

            List<GeoPolyline3> pieces = new List<GeoPolyline3>();
            List<GeoPoint3> current = new List<GeoPoint3> { polyline.StartPoint };

            double travelled = 0.0;
            int nextCut = 0;

            for (int edge = 0; edge < polyline.EdgeCount; edge++)
            {
                GeoLine3 segment = polyline.GetEdgeAt(edge);
                double edgeEnd = travelled + segment.Length;

                while (nextCut < cuts.Count && cuts[nextCut] < edgeEnd - tolerance.EqualPoint)
                {
                    // A cut within the tolerance before the start of this leg, or on a short leg before it, is at the
                    // start rather than carried back along this leg off the polyline; and one within the tolerance of
                    // where the piece so far ends is there, so the next piece starts where this one ends.
                    double along = cuts[nextCut] - travelled;
                    GeoPoint3 cut =
                        along > 0.0 ? Parametrization3.GetPointAtDistance(segment, along) : segment.StartPoint;
                    GeoPoint3 last = current[current.Count - 1];

                    if (last.IsEqualTo(cut, tolerance))
                    {
                        cut = last;
                    }
                    else
                    {
                        current.Add(cut);
                    }

                    if (current.Count >= 2)
                    {
                        pieces.Add(new GeoPolyline3(current.ToArray(), true));
                    }

                    current = new List<GeoPoint3> { cut };
                    nextCut++;
                }

                travelled = edgeEnd;

                if (!current[current.Count - 1].IsEqualTo(segment.EndPoint, tolerance))
                {
                    current.Add(segment.EndPoint);
                }
                else if (edge == polyline.EdgeCount - 1)
                {
                    EndAt(segment.EndPoint, current, pieces, tolerance);
                }
            }

            if (current.Count >= 2)
            {
                pieces.Add(new GeoPolyline3(current.ToArray(), true));
            }

            // Where no cut was made, the polyline comes back as it is, not a copy that took the corner before a short last leg.
            return pieces.Count <= 1 ? new[] { polyline } : pieces.ToArray();
        }

        /// <summary>
        /// Ends the last piece of a polyline cut at distances where the polyline ends, its end within the tolerance of where
        /// the piece so far ends.
        /// </summary>
        /// <remarks>
        /// A last leg no longer than the tolerance takes the corner before it, as a first one is taken by the start, unless
        /// the point before that corner is itself within the tolerance of the end, where the polyline folds back: the leg is
        /// then kept as it is, since without the corner the piece would be shorter than the tolerance. Where only the last
        /// cut is left within the tolerance of the end, that cut is not made and the piece before it ends there.
        /// </remarks>
        private static void EndAt(
            GeoPoint3 end,
            List<GeoPoint3> current,
            List<GeoPolyline3> pieces,
            Tolerance tolerance
        )
        {
            if (current.Count >= 2)
            {
                if (current[current.Count - 2].IsEqualTo(end, tolerance))
                {
                    current.Add(end);
                }
                else
                {
                    current[current.Count - 1] = end;
                }

                return;
            }

            if (pieces.Count > 0)
            {
                GeoPolyline3 before = pieces[pieces.Count - 1];
                GeoPoint3[] vertices = new GeoPoint3[before.VertexCount];

                for (int i = 0; i < vertices.Length - 1; i++)
                {
                    vertices[i] = before[i];
                }

                vertices[vertices.Length - 1] = end;
                pieces[pieces.Count - 1] = new GeoPolyline3(vertices, true);
            }
        }

        /// <summary>
        /// Splits a polyline wherever a plane crosses it, using the default tolerance.
        /// </summary>
        public static bool TrySplitBy(GeoPolyline3 polyline, GeoPlane3 cutter, out GeoPolyline3[] pieces)
        {
            return TrySplitBy(polyline, cutter, out pieces, Tolerance.Global);
        }

        /// <summary>
        /// Splits a polyline wherever a plane crosses it, within a tolerance.
        /// </summary>
        /// <remarks>
        /// A chain can cross the same plane several times, so every crossing is cut at and the pieces come
        /// back in order along the chain, alternating sides.
        /// </remarks>
        public static bool TrySplitBy(
            GeoPolyline3 polyline,
            GeoPlane3 cutter,
            out GeoPolyline3[] pieces,
            Tolerance tolerance
        )
        {
            if (polyline == null)
            {
                throw new ArgumentNullException(nameof(polyline));
            }

            pieces = new[] { polyline };

            List<double> cuts = new List<double>();
            double travelled = 0.0;

            for (int edge = 0; edge < polyline.EdgeCount; edge++)
            {
                GeoLine3 segment = polyline.GetEdgeAt(edge);

                if (Intersection3.TryCross(segment, cutter, out GeoPoint3 hit, tolerance))
                {
                    cuts.Add(travelled + DistanceAlong(segment, hit));
                }

                travelled += segment.Length;
            }

            if (cuts.Count == 0)
            {
                return false;
            }

            GeoPolyline3[] result = SplitAtDistances(polyline, cuts, tolerance);

            if (result.Length < 2)
            {
                return false;
            }

            pieces = result;
            return true;
        }

        #endregion

        #region Polygon and face

        /// <summary>
        /// Splits a polygon by a plane, using the default tolerance.
        /// </summary>
        public static bool TrySplitBy(
            GeoPolygon3 polygon,
            GeoPlane3 cutter,
            out GeoPolygon3[] above,
            out GeoPolygon3[] below
        )
        {
            return TrySplitBy(polygon, cutter, out above, out below, Tolerance.Global);
        }

        /// <summary>
        /// Splits a polygon by a plane, within a tolerance.
        /// </summary>
        /// <param name="polygon">The polygon to cut.</param>
        /// <param name="cutter">The cutting plane.</param>
        /// <param name="above">The pieces on the side the cutter normal points towards.</param>
        /// <param name="below">The pieces on the other side.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>false when the plane does not cut the polygon into two.</returns>
        /// <remarks>
        /// Every piece keeps the orientation of the subject, so each one reports the same normal the
        /// original did. A concave polygon can fall into more than two pieces — a plane through the waist
        /// of a U leaves one piece on one side and two on the other — which is why each side comes back as
        /// an array rather than a single polygon.
        /// <para>
        /// When the method returns false the subject is handed back whole on whichever side it lies, and
        /// the other side comes back empty.
        /// </para>
        /// </remarks>
        public static bool TrySplitBy(
            GeoPolygon3 polygon,
            GeoPlane3 cutter,
            out GeoPolygon3[] above,
            out GeoPolygon3[] below,
            Tolerance tolerance
        )
        {
            if (polygon == null)
            {
                throw new ArgumentNullException(nameof(polygon));
            }

            bool split = TrySplitBy(
                new GeoFace3(polygon),
                cutter,
                out GeoFace3[] faceAbove,
                out GeoFace3[] faceBelow,
                tolerance
            );

            // Cutting a hole-free region with a half-space can only produce hole-free pieces, so taking
            // the boundary of each piece loses nothing here.
            above = ToBoundaries(faceAbove);
            below = ToBoundaries(faceBelow);

            return split;
        }

        /// <summary>
        /// Reads the outer boundary of each face in an array.
        /// </summary>
        private static GeoPolygon3[] ToBoundaries(GeoFace3[] faces)
        {
            GeoPolygon3[] boundaries = new GeoPolygon3[faces.Length];

            for (int i = 0; i < faces.Length; i++)
            {
                boundaries[i] = faces[i].Boundary;
            }

            return boundaries;
        }

        /// <summary>
        /// Splits a face by a plane, using the default tolerance.
        /// </summary>
        public static bool TrySplitBy(GeoFace3 face, GeoPlane3 cutter, out GeoFace3[] above, out GeoFace3[] below)
        {
            return TrySplitBy(face, cutter, out above, out below, Tolerance.Global);
        }

        /// <summary>
        /// Splits a face by a plane, within a tolerance.
        /// </summary>
        /// <param name="face">The face to cut, holes included.</param>
        /// <param name="cutter">The cutting plane.</param>
        /// <param name="above">The pieces on the side the cutter normal points towards.</param>
        /// <param name="below">The pieces on the other side.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>false when the plane does not cut the face into two.</returns>
        /// <remarks>
        /// The holes are cut along with the boundary rather than being sorted onto one side afterwards.
        /// That matters when the plane passes through a hole: the piece on each side then has a boundary
        /// made partly of the old outer edge and partly of the old hole rim, so the topology changes and
        /// no amount of sorting whole holes would produce it. A hole the plane misses stays a hole, and is
        /// attached to whichever piece encloses it.
        /// </remarks>
        public static bool TrySplitBy(
            GeoFace3 face,
            GeoPlane3 cutter,
            out GeoFace3[] above,
            out GeoFace3[] below,
            Tolerance tolerance
        )
        {
            if (face == null)
            {
                throw new ArgumentNullException(nameof(face));
            }

            GeoFace3[] none = new GeoFace3[0];
            GeoFace3[] whole = { face };

            switch (Cut(face, cutter, tolerance, tolerance, out List<GeoFace3> upper, out List<GeoFace3> lower))
            {
                case FaceCut.InPlane:
                    // A face lying entirely in the cutting plane belongs to neither side; hand it back on both
                    // so the caller still has it.
                    above = whole;
                    below = whole;
                    return false;

                case FaceCut.Above:
                    above = whole;
                    below = none;
                    return false;

                case FaceCut.Below:
                    above = none;
                    below = whole;
                    return false;
            }

            if (upper.Count == 0 || lower.Count == 0)
            {
                above = upper.Count > 0 ? upper.ToArray() : whole;
                below = lower.Count > 0 ? lower.ToArray() : none;
                return false;
            }

            above = upper.ToArray();
            below = lower.ToArray();
            return true;
        }

        /// <summary>
        /// How a face lies against a cutting plane.
        /// </summary>
        private enum FaceCut
        {
            /// <summary>Every corner is on the plane.</summary>
            InPlane,

            /// <summary>
            /// On the side the normal points to, touching the plane at most; or crossing it so nearly along it,
            /// for the face's size, that there is no line to cut along.
            /// </summary>
            Above,

            /// <summary>On the other side, touching the plane at most.</summary>
            Below,

            /// <summary>Crossed, with the pieces on each side handed back.</summary>
            Crossed,
        }

        /// <summary>
        /// Cuts a face by a plane, handing back the pieces on each side when the plane crosses it.
        /// </summary>
        /// <param name="face">The face to cut, holes included.</param>
        /// <param name="cutter">The cutting plane.</param>
        /// <param name="tolerance">The tolerance deciding which side each corner is on and where the edges cross.</param>
        /// <param name="pieces">The tolerance the pieces are built within; see <see cref="LoopAssembly.ForPieces"/>.</param>
        /// <param name="above">The pieces on the side the cutter normal points towards, when crossed; null otherwise.</param>
        /// <param name="below">The pieces on the other side, when crossed; null otherwise.</param>
        /// <returns>How the face lies against the plane.</returns>
        /// <remarks>
        /// A crossed face can hand back nothing on one side: a piece that thin is not a polygon at all. The
        /// caller decides what that means, which is why the pieces are handed back as they are rather than the
        /// whole face in their place.
        /// </remarks>
        private static FaceCut Cut(
            GeoFace3 face,
            GeoPlane3 cutter,
            Tolerance tolerance,
            Tolerance pieces,
            out List<GeoFace3> above,
            out List<GeoFace3> below
        )
        {
            above = null;
            below = null;

            bool anyAbove = false;
            bool anyBelow = false;

            foreach (GeoPoint3 vertex in EnumerateVertices(face))
            {
                PlaneSide side = Containment3.GetSide(cutter, vertex, tolerance);

                if (side == PlaneSide.Above)
                {
                    anyAbove = true;
                }
                else if (side == PlaneSide.Below)
                {
                    anyBelow = true;
                }
            }

            if (!anyAbove && !anyBelow)
            {
                return FaceCut.InPlane;
            }

            if (!anyBelow)
            {
                return FaceCut.Above;
            }

            if (!anyAbove)
            {
                return FaceCut.Below;
            }

            // The corners already show the plane passing through the face, so what decides whether there is a
            // line to cut along is how far the face reaches, not the angle between the two planes.
            GeoAabb3 box = face.GetAabb();
            double extent = box.Min.DistanceTo(box.Max);

            if (!Intersection3.TryGetMeetingLine(face.GetPlane(), cutter, extent, out GeoRay3 cutLine, tolerance))
            {
                return FaceCut.Above;
            }

            // A piece of a face is as flat as the face, measured from its own corner a little less so.
            Tolerance flat = LoopAssembly.ForFacePieces(pieces);
            above = LoopAssembly.AssembleFaces(CutRings(face, cutter, cutLine, 1, tolerance), face.Normal, flat);
            below = LoopAssembly.AssembleFaces(CutRings(face, cutter, cutLine, -1, tolerance), face.Normal, flat);
            return FaceCut.Crossed;
        }

        /// <summary>
        /// Walks every ring of a face: the outer boundary first, then each hole.
        /// </summary>
        private static IEnumerable<IReadOnlyList<GeoPoint3>> EnumerateRings(GeoFace3 face)
        {
            yield return face.Boundary.Vertices;

            foreach (GeoPolygon3 hole in face.Holes)
            {
                yield return hole.Vertices;
            }
        }

        /// <summary>
        /// Walks every vertex of every ring of a face.
        /// </summary>
        private static IEnumerable<GeoPoint3> EnumerateVertices(GeoFace3 face)
        {
            foreach (IReadOnlyList<GeoPoint3> ring in EnumerateRings(face))
            {
                foreach (GeoPoint3 vertex in ring)
                {
                    yield return vertex;
                }
            }
        }

        /// <summary>
        /// Collects the closed loops that bound the part of a face lying on one side of a plane.
        /// </summary>
        /// <remarks>
        /// Every ring of the face is rebuilt with a vertex inserted at each crossing, and the crossings of
        /// all rings together are sorted along the line where the two planes meet. Sorted that way they
        /// alternate entering and leaving the material, so consecutive pairs bound the stretches of that
        /// line which are inside the face. Following a run of boundary to its end, stepping across its
        /// paired crossing, and picking up the run that starts there walks a piece back to where it began —
        /// and because the pairing spans all rings at once, a run on the outer boundary joins straight onto
        /// a run on a hole rim when the plane passes through both.
        /// </remarks>
        private static List<List<GeoPoint3>> CutRings(
            GeoFace3 face,
            GeoPlane3 cutter,
            GeoRay3 cutLine,
            int wantedSide,
            Tolerance tolerance
        )
        {
            List<List<GeoPoint3>> loops = new List<List<GeoPoint3>>();

            List<List<GeoPoint3>> ringPoints = new List<List<GeoPoint3>>();
            List<List<int>> ringSides = new List<List<int>>();

            foreach (IReadOnlyList<GeoPoint3> source in LoopAssembly.EnumerateMaterialRings(face))
            {
                BuildCutRing(source, cutter, tolerance, out List<GeoPoint3> points, out List<int> sides);
                ResolveTouches(sides, wantedSide, points, face.Normal, cutter.Normal);
                ringPoints.Add(points);
                ringSides.Add(sides);
            }

            List<long> crossings = new List<long>();
            Dictionary<long, double> positions = new Dictionary<long, double>(PackedKeys.Instance);

            for (int ring = 0; ring < ringPoints.Count; ring++)
            {
                for (int index = 0; index < ringPoints[ring].Count; index++)
                {
                    if (ringSides[ring][index] != 0)
                    {
                        continue;
                    }

                    long key = MakeKey(ring, index);
                    crossings.Add(key);
                    positions[key] = Parametrization3.GetDistanceAtPoint(cutLine, ringPoints[ring][index]);
                }
            }

            // A ring the plane never reaches contributes nothing to the walk, but if it sits on the wanted
            // side it is still part of the answer: an untouched hole stays a hole.
            for (int ring = 0; ring < ringPoints.Count; ring++)
            {
                if (RingHasCrossing(ringSides[ring]))
                {
                    continue;
                }

                if (RingSide(ringSides[ring]) == wantedSide)
                {
                    loops.Add(new List<GeoPoint3>(ringPoints[ring]));
                }
            }

            if (crossings.Count < 2)
            {
                return loops;
            }

            crossings.Sort((x, y) => positions[x].CompareTo(positions[y]));

            Dictionary<long, long> partner = new Dictionary<long, long>(PackedKeys.Instance);
            for (int i = 0; i + 1 < crossings.Count; i += 2)
            {
                partner[crossings[i]] = crossings[i + 1];
                partner[crossings[i + 1]] = crossings[i];
            }

            Dictionary<long, List<GeoPoint3>> runs = new Dictionary<long, List<GeoPoint3>>(PackedKeys.Instance);
            Dictionary<long, long> runEnds = new Dictionary<long, long>(PackedKeys.Instance);

            foreach (long start in crossings)
            {
                ReadKey(start, out int ring, out int index);

                List<GeoPoint3> points = ringPoints[ring];
                List<int> sides = ringSides[ring];
                int count = points.Count;

                List<GeoPoint3> walk = new List<GeoPoint3> { points[index] };
                int cursor = (index + 1) % count;
                int runSide = 0;

                while (sides[cursor] != 0 && cursor != index)
                {
                    if (runSide == 0)
                    {
                        runSide = sides[cursor];
                    }

                    walk.Add(points[cursor]);
                    cursor = (cursor + 1) % count;
                }

                if (runSide != wantedSide || cursor == index)
                {
                    continue;
                }

                walk.Add(points[cursor]);
                runs[start] = walk;
                runEnds[start] = MakeKey(ring, cursor);
            }

            HashSet<long> consumed = new HashSet<long>(PackedKeys.Instance);

            // The crossings are already in order along the cut line, and walking the runs in that order
            // rather than in whatever order the dictionary hands them back keeps the pieces reproducible.
            // A dictionary makes no promise about the order it enumerates in, and the shape of the answer
            // should not rest on one.
            foreach (long seed in crossings)
            {
                if (consumed.Contains(seed))
                {
                    continue;
                }

                List<GeoPoint3> loop = new List<GeoPoint3>();
                long cursor = seed;
                bool closed = false;

                for (int guard = 0; guard <= runs.Count; guard++)
                {
                    if (!runs.ContainsKey(cursor) || consumed.Contains(cursor))
                    {
                        break;
                    }

                    consumed.Add(cursor);
                    loop.AddRange(runs[cursor]);

                    if (!partner.TryGetValue(runEnds[cursor], out long next))
                    {
                        break;
                    }

                    if (next == seed)
                    {
                        closed = true;
                        break;
                    }

                    cursor = next;
                }

                // Only a loop that came back to where it started bounds a piece. A walk that ran out of
                // chain describes nothing, and taking it anyway would hand back a piece whose outline is
                // open — which reads as plausible geometry and is not. Dropping it costs the caller a
                // false from the split, which hands the subject back whole.
                if (closed)
                {
                    loops.Add(loop);
                }
            }

            return loops;
        }

        /// <summary>
        /// Packs a ring number and a position within it into one dictionary key.
        /// </summary>
        private static long MakeKey(int ring, int index) => ((long)ring << 32) | (uint)index;

        /// <summary>
        /// Unpacks a key made by <see cref="MakeKey"/>.
        /// </summary>
        private static void ReadKey(long key, out int ring, out int index)
        {
            ring = (int)(key >> 32);
            index = (int)(key & 0xFFFFFFFFL);
        }

        /// <summary>
        /// Checks whether any vertex of a rebuilt ring lies on the cutting plane.
        /// </summary>
        private static bool RingHasCrossing(List<int> sides)
        {
            foreach (int side in sides)
            {
                if (side == 0)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Gets the side an uncut ring lies on.
        /// </summary>
        private static int RingSide(List<int> sides)
        {
            foreach (int side in sides)
            {
                if (side != 0)
                {
                    return side;
                }
            }

            return 0;
        }

        /// <summary>
        /// Walks one ring and rebuilds it with a vertex inserted at every crossing.
        /// </summary>
        /// <param name="ring">The ring to walk.</param>
        /// <param name="cutter">The cutting plane.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <param name="points">The rebuilt ring.</param>
        /// <param name="sides">Which side of the cutter each entry is on: 1, 0 or -1.</param>
        private static void BuildCutRing(
            IReadOnlyList<GeoPoint3> ring,
            GeoPlane3 cutter,
            Tolerance tolerance,
            out List<GeoPoint3> points,
            out List<int> sides
        )
        {
            points = new List<GeoPoint3>();
            sides = new List<int>();

            int count = ring.Count;

            for (int i = 0; i < count; i++)
            {
                GeoPoint3 current = ring[i];
                GeoPoint3 next = ring[(i + 1) % count];

                int currentSide = ToSign(Containment3.GetSide(cutter, current, tolerance));
                int nextSide = ToSign(Containment3.GetSide(cutter, next, tolerance));

                points.Add(current);
                sides.Add(currentSide);

                // Only a genuine crossing needs a new vertex. An edge that merely ends on the plane
                // already has one there.
                if (
                    currentSide != 0
                    && nextSide != 0
                    && currentSide != nextSide
                    && Intersection3.TryCross(new GeoLine3(current, next), cutter, out GeoPoint3 hit, tolerance)
                )
                {
                    points.Add(hit);
                    sides.Add(0);
                }
            }
        }

        /// <summary>
        /// Tells apart the vertices on the cutting plane that the ring really crosses at from those it
        /// only touches, and reclassifies the ones that are not crossings.
        /// </summary>
        /// <remarks>
        /// A vertex sitting on the plane does not by itself mean the boundary passes through to the other
        /// side. It may only have come down to the plane and gone back the way it came — the tip of a
        /// notch resting exactly on the cut, a corner grazing it. Reading such a vertex as a crossing
        /// costs more than an extra entry in the list: the crossings are paired off in order along the cut
        /// line on the understanding that they alternate entering and leaving the material, so one touch
        /// makes the count odd and leaves the last crossing without a partner, and two of them pair a
        /// touch with a real crossing. Either way the walk that follows runs off the end of a chain, and
        /// the pieces come back overlapping — a body cut that way gains volume out of nothing while both
        /// halves still report themselves closed.
        /// <para>
        /// What settles it is the side the ring is on before reaching the plane against the side it is on
        /// after leaving: the same side means a touch, opposite sides mean a crossing. A run of vertices
        /// on the plane — an edge lying along the cut rather than a single corner — is judged as one unit
        /// for the same reason, since the whole run is one visit to the plane.
        /// </para>
        /// <para>
        /// Where a run crosses, the stretch it lies along is boundary of the side whose material it borders, and
        /// that is what decides which end of it is the crossing: the end the other side leaves the plane from.
        /// Cutting an L along the plane of its own notch, the piece the notch edge borders runs along that edge
        /// to its far end, and the piece on the other side stops at the near end, which is where the two meet.
        /// Picking the end the other way round would leave the other half with a spur of zero width running out
        /// to a vertex that is not on it.
        /// </para>
        /// <para>
        /// It is the same end for both sides, so the two pieces of a face share their crossings, pair them the
        /// same way, and meet along the same edges. Picked by the side being built instead, the piece the run
        /// borders stepped over it straight from the other end, which is the same line only while the run lies
        /// exactly in the plane. A run within the tolerance of it is not: a notch edge within a thousandth of a
        /// millimetre of the plane, at the end of a cut seventy metres long, left a sliver nine ten-thousandths
        /// across between the pieces of a slab's faces, which belonged to neither half, and the two halves were ten
        /// thousand cubic millimetres short of the slab.
        /// </para>
        /// </remarks>
        /// <param name="sides">The side of each ring entry; anything that is not a crossing is rewritten in place.</param>
        /// <param name="wantedSide">The side the piece being built lies on.</param>
        /// <param name="points">The ring the sides are of, walked with the material on its left.</param>
        /// <param name="faceNormal">The normal of the face the ring bounds, which fixes what its left is.</param>
        /// <param name="cutterNormal">The normal of the cutting plane, pointing to the side 1 stands for.</param>
        private static void ResolveTouches(
            List<int> sides,
            int wantedSide,
            List<GeoPoint3> points,
            GeoVector3 faceNormal,
            GeoVector3 cutterNormal
        )
        {
            int count = sides.Count;
            int start = -1;

            for (int i = 0; i < count; i++)
            {
                if (sides[i] != 0)
                {
                    start = i;
                    break;
                }
            }

            // A ring lying wholly in the cutting plane has no side to be on, so there is no touch to tell
            // from a crossing and nothing here can improve on leaving it alone.
            if (start < 0)
            {
                return;
            }

            int offset = 0;

            while (offset < count)
            {
                if (sides[(start + offset) % count] != 0)
                {
                    offset++;
                    continue;
                }

                // The run of entries on the plane that begins here. It cannot swallow the whole ring,
                // because the walk started from an entry that is not on the plane.
                int length = 0;
                while (sides[(start + offset + length) % count] == 0)
                {
                    length++;
                }

                int before = sides[(start + offset - 1 + count) % count];
                int after = sides[(start + offset + length) % count];

                if (before == after && wantedSide == before && length > 1)
                {
                    // The ring came to the plane, ran along it, and went back the way it came. The stretch
                    // it ran is a piece of boundary lying on the cut, so for the side it belongs to both
                    // of its ends bound the piece and the vertices between them are ordinary corners.
                    // This is the rim of a hole meeting the cut, and an outer edge lying along it.
                    for (int k = 1; k < length - 1; k++)
                    {
                        sides[(start + offset + k) % count] = before;
                    }
                }
                else if (before == after)
                {
                    // Either a touch at a single vertex, which separates nothing, or a stretch belonging
                    // to the other side. Neither bounds the piece being built, so no crossing is recorded
                    // and every entry takes the side the ring was on throughout.
                    for (int k = 0; k < length; k++)
                    {
                        sides[(start + offset + k) % count] = before;
                    }
                }
                else if (
                    BordersSide(
                        points,
                        (start + offset) % count,
                        (start + offset + length - 1) % count,
                        faceNormal,
                        cutterNormal,
                        wantedSide == before ? after : before
                    ) == before
                )
                {
                    // A crossing, and the run is boundary of the side before it: the piece before the run runs
                    // along it to its far end, and the piece beyond begins there.
                    for (int k = 0; k < length - 1; k++)
                    {
                        sides[(start + offset + k) % count] = before;
                    }
                }
                else
                {
                    // A crossing, and the run is boundary of the side beyond it: the piece before the run ends
                    // where it begins, and the piece beyond runs along it from there.
                    for (int k = 1; k < length; k++)
                    {
                        sides[(start + offset + k) % count] = after;
                    }
                }

                offset += length;
            }
        }

        /// <summary>
        /// Gets the side of a cutting plane whose material a run of ring entries lying on the plane borders.
        /// </summary>
        /// <param name="points">The ring, walked with the material on its left.</param>
        /// <param name="first">Where the run begins.</param>
        /// <param name="last">Where it ends.</param>
        /// <param name="faceNormal">The normal of the face the ring bounds.</param>
        /// <param name="cutterNormal">The normal of the cutting plane.</param>
        /// <param name="fallback">The side to answer for a run with no length to judge by.</param>
        /// <returns>1 for the side the cutter normal points to, -1 for the other.</returns>
        private static int BordersSide(
            List<GeoPoint3> points,
            int first,
            int last,
            GeoVector3 faceNormal,
            GeoVector3 cutterNormal,
            int fallback
        )
        {
            GeoVector3 along = points[first].GetVectorTo(points[last]);

            // The material lies on the left of the walk: the face normal crossed with the way the run goes.
            double toward = faceNormal.CrossProduct(along).DotProduct(cutterNormal);

            if (Math.Abs(toward) <= 1E-12 * along.Length || along.Length == 0.0)
            {
                return fallback;
            }

            return toward > 0.0 ? 1 : -1;
        }

        /// <summary>
        /// Maps a plane side onto the sign used while walking a ring.
        /// </summary>
        private static int ToSign(PlaneSide side)
        {
            if (side == PlaneSide.Above)
            {
                return 1;
            }

            return side == PlaneSide.Below ? -1 : 0;
        }

        #endregion

        #region Solid

        /// <summary>
        /// Splits a solid by a plane, using the default tolerance.
        /// </summary>
        public static bool TrySplitBy(GeoSolid3 solid, GeoPlane3 cutter, out GeoSolid3 above, out GeoSolid3 below)
        {
            return TrySplitBy(solid, cutter, out above, out below, Tolerance.Global);
        }

        /// <summary>
        /// Splits a solid by a plane, within a tolerance.
        /// </summary>
        /// <param name="solid">The solid to cut; its boundary must be closed and wound outwards.</param>
        /// <param name="cutter">The cutting plane.</param>
        /// <param name="above">The piece on the side the cutter normal points towards.</param>
        /// <param name="below">The piece on the other side.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>
        /// false when the plane misses the solid or only grazes it, or a body that closes would not come apart into two halves
        /// that close.
        /// </returns>
        /// <remarks>
        /// The body may be concave and its faces may carry holes. Each face is cut on its own, and the new
        /// surface closing each half is built from the edges the cut left behind: every such edge is
        /// traversed once by the face beside it, so the same edge traversed the other way belongs to the
        /// cap. Chaining those reversed edges gives the section, which may be several loops and may have
        /// one loop inside another — cutting a hollow tube leaves a ring, not a disc — so the loops are
        /// nested into faces rather than assumed to be a single boundary.
        /// <para>
        /// An edge shared by two faces that both survive on the same side is traversed both ways among the
        /// collected edges and cancels out, which is what keeps interior edges from being mistaken for
        /// section boundary.
        /// </para>
        /// <para>
        /// A plane that parts a body without crossing any of it — between two blocks of one body, or along the
        /// edge where two parts of it meet, as a body cut through a corner of its notch touches itself — leaves
        /// every edge on the plane run both ways within each half. Each half is closed as it is, and the body is
        /// split with nothing to cap. A plane crossing the body where it is thinner than the point tolerance leaves
        /// the two sides of the section within the tolerance of each other, and their edges cancel too; but they are
        /// two edges, not one, and the halves would be open by the sliver between them, so the body is not split.
        /// </para>
        /// <para>
        /// A body that closes as <see cref="GeoSolid3.Validate(Tolerance)"/> reads it comes apart into two halves that close so
        /// too, or not at all. A plane a hair over the tolerance inside a face, and all but parallel to it, cuts off a slab
        /// whose every edge down its sides is about the tolerance long, and cut within the tolerance such a slab can come out
        /// open: the body is cut again within a finer tolerance, or failing that the slab is welded closed, the halves taken
        /// only where they add up to the body. A hull 20 across cut 0.0011 inside a face gives a slab of 0.022 cubic
        /// millimetres, closed.
        /// </para>
        /// </remarks>
        public static bool TrySplitBy(
            GeoSolid3 solid,
            GeoPlane3 cutter,
            out GeoSolid3 above,
            out GeoSolid3 below,
            Tolerance tolerance
        )
        {
            if (solid == null)
            {
                throw new ArgumentNullException(nameof(solid));
            }

            // The caps face out of each half, as the faces of a body wound outwards do: one wound inwards came back in
            // halves with its own faces facing in and the caps out, a plate 20 thick cut at 5 into 50 000 and 16 667.
            GeoSolid3 outwards = solid.TurnOutwards();

            if (
                TrySplitCell(outwards, cutter, out above, out below, tolerance)
                && ClosesOrRecuts(outwards, cutter, ref above, ref below, tolerance)
            )
            {
                return true;
            }

            above = solid;
            below = solid;
            return false;
        }

        /// <summary>
        /// Takes the halves a plane cut a closed body into where both close as <see cref="GeoSolid3.Validate(Tolerance)"/>
        /// reads them; otherwise cuts the body again within a tenth of the tolerance and then a hundredth, and where neither
        /// gives two closed halves that add up to the body, welds what is open closed; false where none of these does.
        /// </summary>
        /// <param name="solid">The body cut, wound outwards.</param>
        /// <param name="cutter">The cutting plane.</param>
        /// <param name="above">The half above the plane; replaced by what closed.</param>
        /// <param name="below">The half below it; replaced by what closed.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>false where no two closed halves could be had of a body that closes.</returns>
        /// <remarks>
        /// A plane a hair over the tolerance inside a face, and all but parallel to it, cuts off a slab little thicker than
        /// the tolerance, every edge down its sides about the tolerance long. Cut within the tolerance, some pieces of the
        /// faces meeting at a corner of the face were too thin to be faces and were left out, and the slab came out open: a
        /// hull of fourteen points 20 across, cut 0.0011 inside a face, gave one of 0.022 cubic millimetres open by an edge
        /// 0.0011 long, seven of the twelve faces the plane crossed giving it a side. Of 3 000 such hulls cut so, 79 gave a
        /// half open to <c>Validate</c>. Within a tenth of the tolerance every edge down the slab is ten times the tolerance
        /// long: that closed 78 of them, and a hundredth the last, the halves of 77 adding up to the body within a
        /// hundred-millionth of a cubic millimetre and of the other two within 0.00025. The cut again is tried first because
        /// it moves nothing: a weld closed only 38, and of those the halves of six held up to 0.032 less than the body and
        /// the rest up to 0.045 off it, within the bound but far from what a finer cut gives.
        /// <para>
        /// Two closed halves are taken where they hold the body between them within the tolerance times the area of the
        /// section, as far again as a weld moved them, and the rounding: the section is no larger than half the skin of either
        /// half, which stands over it. A body that does not close is cut as it is and its halves are not checked, halves
        /// that close as they are come back as they were, and with no tolerance the halves come back as cut. Where neither
        /// a finer cut nor a weld closes the halves, the cut is refused though the halves were given before: of 4 000 cuts
        /// near a face of boxes whose faces each carry their own copy of every corner, a hair apart, 12 are refused so,
        /// whose halves had been open to <c>Validate</c> and their slabs 5 to 45 % off what the plane cuts off.
        /// </para>
        /// </remarks>
        private static bool ClosesOrRecuts(
            GeoSolid3 solid,
            GeoPlane3 cutter,
            ref GeoSolid3 above,
            ref GeoSolid3 below,
            Tolerance tolerance
        )
        {
            Tolerance work = Boolean3.ForWork(tolerance);

            // With no tolerance a finer cut is the same cut and nothing welds: the halves come back as cut.
            if (
                !(work.EqualPoint > 0.0)
                || Shells3.Closes(above, work) && Shells3.Closes(below, work)
                || !Shells3.Closes(solid, work)
            )
            {
                return true;
            }

            GeoSolid3 up;
            GeoSolid3 down;

            foreach (double fraction in new[] { 0.1, 0.01 })
            {
                var finer = new Tolerance(
                    tolerance.EqualPoint * fraction,
                    tolerance.EqualVector,
                    tolerance.EqualAngleRad,
                    tolerance.EqualPlanar * fraction
                );

                if (TrySplitCell(solid, cutter, out up, out down, finer) && AddsUp(solid, up, down, 0.0, work))
                {
                    above = up;
                    below = down;
                    return true;
                }
            }

            up = Weld3.SealedAsValidated(above, work, out double movedUp);
            down = Weld3.SealedAsValidated(below, work, out double movedDown);

            if (AddsUp(solid, up, down, movedUp + movedDown, work))
            {
                above = up;
                below = down;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Whether two halves of a body both close as <see cref="GeoSolid3.Validate(Tolerance)"/> reads them, and hold the body
        /// between them within the tolerance times half the skin of the smaller, what a weld moved them by, and the rounding.
        /// </summary>
        private static bool AddsUp(GeoSolid3 solid, GeoSolid3 above, GeoSolid3 below, double moved, Tolerance work)
        {
            if (!Shells3.Closes(above, work) || !Shells3.Closes(below, work))
            {
                return false;
            }

            double whole = solid.GrossVolume;
            double section = 0.5 * Math.Min(above.GrossSurfaceArea, below.GrossSurfaceArea);
            return Math.Abs(above.GrossVolume + below.GrossVolume - whole)
                <= moved + work.EqualPoint * section + 1E-9 * whole;
        }

        /// <summary>
        /// Splits a body wound outwards, as the cells of a boolean are, by a plane.
        /// </summary>
        /// <param name="solid">The body, wound outwards; it is not turned.</param>
        /// <param name="cutter">The cutting plane.</param>
        /// <param name="above">The part on the side the plane's normal points to; the body itself when the method returns false.</param>
        /// <param name="below">The part on the other side; the body itself when the method returns false.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true when the plane parts the body; otherwise, false.</returns>
        internal static bool TrySplitCell(
            GeoSolid3 solid,
            GeoPlane3 cutter,
            out GeoSolid3 above,
            out GeoSolid3 below,
            Tolerance tolerance
        )
        {
            above = solid;
            below = solid;

            if (
                !TryCut(
                    solid,
                    cutter,
                    tolerance,
                    out List<GeoFace3> upperFaces,
                    out List<GeoFace3> lowerFaces,
                    out List<GeoFace3> upperCaps,
                    out List<GeoFace3> lowerCaps,
                    out _
                )
            )
            {
                return false;
            }

            upperFaces.AddRange(upperCaps);
            lowerFaces.AddRange(lowerCaps);

            SplitOpenings(
                solid,
                cutter,
                tolerance,
                out List<GeoSolid3> upperOpenings,
                out List<GeoSolid3> lowerOpenings
            );

            above = new GeoSolid3(upperFaces, upperOpenings);
            below = new GeoSolid3(lowerFaces, lowerOpenings);
            return true;
        }

        /// <summary>
        /// Gets where a plane cuts a body's faces: the faces closing the half below it, facing along the plane's normal,
        /// where the body has material on both sides of the plane.
        /// </summary>
        /// <param name="solid">The body, closed and wound outwards; its openings are not read.</param>
        /// <param name="cutter">The cutting plane.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>One face per region of the cut; none where the plane misses the body, only grazes it, or parts it.</returns>
        /// <remarks>
        /// Each half is capped where the plane meets it, and the halves meet the plane over the same area wherever the plane
        /// crosses the body. Where it lies along a face of the body, the half that face bounds is capped there and the other
        /// is not: the section is what both caps cover. A half with no cap at all, as a plane between two blocks of a body
        /// leaves, makes no section.
        /// </remarks>
        internal static GeoFace3[] Section(GeoSolid3 solid, GeoPlane3 cutter, Tolerance tolerance)
        {
            if (
                !TryCut(
                    solid,
                    cutter,
                    tolerance,
                    out _,
                    out _,
                    out List<GeoFace3> upperCaps,
                    out List<GeoFace3> lowerCaps,
                    out bool along
                )
                || upperCaps.Count == 0
                || lowerCaps.Count == 0
            )
            {
                return new GeoFace3[0];
            }

            // With no face of the body in the plane, every edge the cut leaves bounds both halves, and the two caps are one.
            return along ? Common(lowerCaps, upperCaps, cutter, tolerance) : lowerCaps.ToArray();
        }

        /// <summary>
        /// What the caps of the half below a plane and of the half above both cover, facing along the plane's normal.
        /// </summary>
        private static GeoFace3[] Common(
            List<GeoFace3> lowerCaps,
            List<GeoFace3> upperCaps,
            GeoPlane3 cutter,
            Tolerance tolerance
        )
        {
            var frame = new GeoCoordinateSystem3(cutter);
            var common = new List<GeoFace3>();

            foreach (GeoFace3 lower in lowerCaps)
            {
                GeoFace2 a = LaidOut(lower, frame);

                if (a == null)
                {
                    continue;
                }

                foreach (GeoFace3 upper in upperCaps)
                {
                    GeoFace2 b = LaidOut(upper, frame);

                    if (b == null)
                    {
                        continue;
                    }

                    foreach (GeoFace2 both in Boolean2.Intersect(a, b, tolerance))
                    {
                        GeoPolygon3 boundary = Lifted(both.Boundary, frame);

                        if (boundary == null)
                        {
                            continue;
                        }

                        var holes = new List<GeoPolygon3>(both.Holes.Count);

                        foreach (GeoPolygon2 hole in both.Holes)
                        {
                            GeoPolygon3 lifted = Lifted(hole, frame);

                            if (lifted != null)
                            {
                                holes.Add(lifted);
                            }
                        }

                        common.Add(new GeoFace3(boundary, holes, tolerance));
                    }
                }
            }

            return common.ToArray();
        }

        /// <summary>
        /// A face lying in the plane of a frame laid out in it, each ring counter-clockwise; null when the boundary encloses
        /// nothing there.
        /// </summary>
        private static GeoFace2 LaidOut(GeoFace3 face, GeoCoordinateSystem3 frame)
        {
            GeoPolygon2 boundary = CounterClockwise(
                MeshLift3.LayOutPolygon(MeshLift3.LayOut(frame, face.Boundary.Vertices))
            );

            if (boundary == null)
            {
                return null;
            }

            var holes = new List<GeoPolygon2>(face.Holes.Count);

            foreach (GeoPolygon3 hole in face.Holes)
            {
                GeoPolygon2 laid = CounterClockwise(MeshLift3.LayOutPolygon(MeshLift3.LayOut(frame, hole.Vertices)));

                if (laid != null)
                {
                    holes.Add(laid);
                }
            }

            return new GeoFace2(boundary, holes);
        }

        /// <summary>
        /// A polygon wound counter-clockwise, turned round as it is rather than through a constructor that would check it
        /// against the global tolerance; null for null.
        /// </summary>
        private static GeoPolygon2 CounterClockwise(GeoPolygon2 polygon)
        {
            if (polygon == null || !(polygon.SignedArea < 0.0))
            {
                return polygon;
            }

            var turned = new GeoPoint2[polygon.VertexCount];

            for (int i = 0; i < turned.Length; i++)
            {
                turned[i] = polygon[turned.Length - 1 - i];
            }

            return new GeoPolygon2(turned, turned.Length);
        }

        /// <summary>
        /// A ring of the plane of a frame put back into space, facing along the frame's Z axis; null when it encloses
        /// nothing.
        /// </summary>
        private static GeoPolygon3 Lifted(GeoPolygon2 ring, GeoCoordinateSystem3 frame)
        {
            GeoPolygon2 counter = CounterClockwise(ring);
            double area = counter.SignedArea;

            if (!(area > 0.0))
            {
                return null;
            }

            var corners = new GeoPoint3[counter.VertexCount];

            for (int i = 0; i < corners.Length; i++)
            {
                corners[i] = frame.ToGlobal(new GeoPoint3(counter[i].X, counter[i].Y, 0.0));
            }

            return GeoPolygon3.FromValidated(corners, frame.ZAxis, area);
        }

        /// <summary>
        /// Gets the tolerance a body is cut within when an opening is cut into it: the one given, with a corner read as on the
        /// plane where it stands off it by no more than the planar tolerance and what rounding the body's coordinates can add
        /// to that.
        /// </summary>
        /// <remarks>
        /// A corner standing off the plane by the tolerance to the last few bits is read on one side of it by its distance and
        /// within the point tolerance of the point where its edge crosses the plane by where that point was rounded to, and
        /// the piece of a face between them is then a polygon with those two corners made one: a body 100 by 60 by 40 cut by
        /// a plane 0.0010000000000000009 inside its floor, an opening's, read every corner of the floor beyond the plane, and
        /// cut its sides into strips that lost a corner, so that the slab beneath the plane came out open, and the body with
        /// its opening cut 7.66 cubic millimetres short. A trillionth of the size of the coordinates is far beyond the
        /// rounding and far within any tolerance. Only the cutting of openings reads a corner so, the differences that take
        /// them out one at a time where it gives no material to trust, all through (see Boolean3.TakeOutOneAtATime), a
        /// union worked out once more where it came out wound against itself both other ways (see Boolean3.Union), and a
        /// union, a common part or a difference asked within a few roundings of the coordinates (see
        /// Boolean3.NearTheRounding), or below them, raised to the rounding (see Boolean3.BelowTheRounding); a section or the
        /// cells of a body asked below the rounding are cut within a trillionth of the coordinates outright (see
        /// <see cref="BelowTheRounding"/>). The
        /// cells of a boolean cut so read a slab exactly the tolerance thick, in or beside a turned body, as on the plane at
        /// some corners and off it at others: of 2 700 unions, differences and intersections of such slabs and chips with a
        /// cube turned at random, six that were valid came out open or wound two ways.
        /// </remarks>
        internal static Tolerance OnPlaneWithinRounding(GeoSolid3 solid, Tolerance tolerance) =>
            new Tolerance(
                tolerance.EqualPoint,
                tolerance.EqualVector,
                tolerance.EqualAngleRad,
                tolerance.EqualPlanar + Rounding(solid)
            );

        /// <summary>
        /// As much as rounding can move a corner of a body off a plane it lies in: a trillionth of the size of its coordinates.
        /// </summary>
        internal static double Rounding(GeoSolid3 solid)
        {
            GeoAabb3 box = solid.GetAabb();
            double reach = Math.Max(
                Math.Max(
                    Math.Max(Math.Abs(box.Min.X), Math.Abs(box.Max.X)),
                    Math.Max(Math.Abs(box.Min.Y), Math.Abs(box.Max.Y))
                ),
                Math.Max(Math.Abs(box.Min.Z), Math.Abs(box.Max.Z))
            );

            return 1E-12 * (1.0 + reach);
        }

        /// <summary>
        /// Determines whether a section or the cells of a body are asked at a point tolerance below the rounding of its
        /// coordinates, a quadrillionth of the largest of them, nought among them, or below both <see cref="Rounding"/> and a
        /// millionth; and gives the tolerance they are cut within there: the one asked with its point and planar tolerances
        /// raised to <see cref="Rounding"/>, as far as rounding can move a corner off a plane it lies in.
        /// </summary>
        /// <param name="solid">The body.</param>
        /// <param name="tolerance">The tolerance asked.</param>
        /// <param name="within">The tolerance asked so raised; the tolerance asked where the method returns false.</param>
        /// <remarks>
        /// Cut within the tolerance asked, each face of a body cut its own copy of an edge where it crosses the plane, and the
        /// two copies came out a rounding apart: at nought the rims did not close, and of 8 000 planes through prisms with up
        /// to three openings, turned about in space, at the origin and a thousand to a thousand million out, 7 383 cut nothing
        /// and 73 cut the wrong area; of 2 000 such bodies cut into cells, 1 918 came out in the wrong cells, and every one of
        /// 2 000 boxes so turned, cut by a grid along the world's axes. None does now. Raised to the rounding alone, a
        /// quadrillionth, with a corner read on the plane within a trillionth, 5 of 4 000 planes still cut nothing and 2 of
        /// 1 000 bodies came out in the wrong cells: the corners of the material of a body with openings, cut at nought, stand
        /// further apart than the rounding. At and a little above the rounding the rims did not close either: of the 8 000
        /// planes 871 cut nothing or the wrong area at the rounding, 547 at twice it and 136 at 1E-12 where that is above it,
        /// and 125 at 1E-7, every one a million and more out; of the 2 000 bodies 668, 452, 110 and 110 came out in the wrong
        /// cells. Raised so up to a trillionth of the size of the coordinates, none does, but for 86 planes and 73 bodies a
        /// thousand million out at twice the rounding, 2E-6, which is not below a millionth (see <see cref="RaisedBelow"/>).
        /// </remarks>
        internal static bool BelowTheRounding(GeoSolid3 solid, Tolerance tolerance, out Tolerance within)
        {
            GeoAabb3 box = solid.GetAabb();
            within = tolerance;

            double rounding = Rounding(solid);

            if (
                !(tolerance.EqualPoint < Intersection3.Rounding(box, box.Min))
                && !(tolerance.EqualPoint < Math.Min(rounding, RaisedBelow))
            )
            {
                return false;
            }

            within = Intersection3.Holding(rounding, tolerance);
            return true;
        }

        /// <summary>
        /// The point tolerance at and above which a section and the cells of a body are cut, and the cells' neighbours read,
        /// within the tolerance asked, as they were, to the bit, wherever <see cref="Rounding"/> stands, but below the rounding of
        /// the coordinates: a millionth, so that the default tolerance and every one used in a model in millimetres are left as
        /// they were however far out a body stands.
        /// </summary>
        /// <remarks>
        /// Between the rounding and a millionth, of 8 000 planes through prisms with openings, 125 at 1E-7, 50 at 5E-7 and 102 at
        /// 9E-7 cut nothing, and of 2 000 such bodies 110, 42 and 94 came out in the wrong cells, every one a million and more
        /// out; cut within <see cref="Rounding"/>, none does, and none that was right changed but to the bit. At a millionth
        /// itself 139 planes and 115 bodies, a hundred million and more out, are still cut wrong.
        /// </remarks>
        internal const double RaisedBelow = 1E-6;

        /// <summary>
        /// Cuts every face of a body by a plane and caps each half from its own rim.
        /// </summary>
        /// <param name="solid">The body.</param>
        /// <param name="cutter">The cutting plane.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <param name="upperFaces">The faces and pieces of faces on the side the normal points to, caps left out.</param>
        /// <param name="lowerFaces">Those on the other side.</param>
        /// <param name="upperCaps">The faces closing the half above; none where it touches the plane over no area.</param>
        /// <param name="lowerCaps">The faces closing the half below.</param>
        /// <param name="along">Whether a face of the body lies in the plane.</param>
        /// <returns>false when the plane misses the body or only grazes it, or a half's rim does not close.</returns>
        private static bool TryCut(
            GeoSolid3 solid,
            GeoPlane3 cutter,
            Tolerance tolerance,
            out List<GeoFace3> upperFaces,
            out List<GeoFace3> lowerFaces,
            out List<GeoFace3> upperCaps,
            out List<GeoFace3> lowerCaps,
            out bool along
        )
        {
            upperFaces = new List<GeoFace3>();
            lowerFaces = new List<GeoFace3>();
            upperCaps = null;
            lowerCaps = null;
            along = false;
            Tolerance pieces = LoopAssembly.ForPieces(tolerance);

            foreach (GeoFace3 face in solid.Faces)
            {
                switch (
                    Cut(face, cutter, tolerance, pieces, out List<GeoFace3> faceAbove, out List<GeoFace3> faceBelow)
                )
                {
                    case FaceCut.InPlane:
                        // A face lying in the cutting plane belongs to neither side: the cap replaces it.
                        along = true;
                        break;

                    case FaceCut.Above:
                        upperFaces.Add(face);
                        break;

                    case FaceCut.Below:
                        lowerFaces.Add(face);
                        break;

                    default:
                        // Each side takes its own pieces and only those. The whole face on one side would reach
                        // past the plane, and dropped from both it would leave a hole in each; either way a rim
                        // that does not close. A piece too thin to be a polygon even here has its two corners on
                        // the plane within the point tolerance of each other, so the faces beside it meet along
                        // the same stretch without it and the half still closes.
                        upperFaces.AddRange(faceAbove);
                        lowerFaces.AddRange(faceBelow);
                        break;
                }
            }

            if (upperFaces.Count == 0 || lowerFaces.Count == 0)
            {
                return false;
            }

            // Each half is capped from its own rim rather than from the other half turned over. The two
            // rims usually describe the same shape, but not when the cutting plane holds a face of the body
            // already: there the two halves meet the plane over different areas, and one cap cannot serve
            // for both. Cutting an L-shaped prism along the plane of its own notch is exactly that case.
            if (
                !TryBuildCaps(
                    upperFaces,
                    cutter,
                    cutter.Normal.Negate(),
                    tolerance,
                    pieces,
                    out upperCaps,
                    out bool upperBridged
                )
            )
            {
                return false;
            }

            if (
                !TryBuildCaps(
                    lowerFaces,
                    cutter,
                    cutter.Normal,
                    tolerance,
                    pieces,
                    out lowerCaps,
                    out bool lowerBridged
                )
            )
            {
                return false;
            }

            // A rim closed across the gap between two copies of an edge, where they crossed the plane further apart than the
            // tolerance, leaves the strip between them open beside the cap; see LoopAssembly.TryCloseSlivers.
            if (upperBridged)
            {
                CloseSlivers(upperFaces, upperCaps, tolerance, pieces);
            }

            if (lowerBridged)
            {
                CloseSlivers(lowerFaces, lowerCaps, tolerance, pieces);
            }

            return upperFaces.Count + upperCaps.Count >= 4 && lowerFaces.Count + lowerCaps.Count >= 4;
        }

        /// <summary>
        /// Adds to a half the faces closing the slivers its bridged rim left open beside its caps, where they close it.
        /// </summary>
        /// <remarks>
        /// A half closed within the tolerance as it is, the copies of the edge no further apart beside the cap than the
        /// tolerance, is left as it is: the crack between them is the body's own, and the halves hold what it holds.
        /// </remarks>
        private static void CloseSlivers(
            List<GeoFace3> halfFaces,
            List<GeoFace3> caps,
            Tolerance tolerance,
            Tolerance pieces
        )
        {
            var all = new List<GeoFace3>(halfFaces);
            all.AddRange(caps);

            if (
                all.Count < 4
                || new GeoSolid3(all).ClosesByCorners(tolerance)
                || !LoopAssembly.TryCloseSlivers(all, tolerance, pieces, out List<GeoFace3> slivers)
                || slivers.Count == 0
            )
            {
                return;
            }

            all.AddRange(slivers);

            if (new GeoSolid3(all).ClosesByCorners(tolerance))
            {
                halfFaces.AddRange(slivers);
            }
        }

        /// <summary>
        /// Sorts the openings of a solid into the two halves the cut leaves.
        /// </summary>
        /// <remarks>
        /// An opening is a body in its own right, so one straddling the plane is cut by the same method
        /// and each half keeps its piece. One the plane misses belongs whole to the side it sits on, which
        /// its centroid settles: the plane does not pass through it, so every point of it is on one side
        /// and the centroid is as good as any. One the plane crosses and the cut cannot part stays whole with both halves:
        /// what stands outside a half is air there, as the part of an opening overshooting a face is.
        /// <para>
        /// Without this the openings would be dropped and each half would come back as solid material
        /// where the body had a duct or a recess — a loss with nothing to report it, since the halves are
        /// closed and measure correctly in every other respect.
        /// </para>
        /// </remarks>
        private static void SplitOpenings(
            GeoSolid3 solid,
            GeoPlane3 cutter,
            Tolerance tolerance,
            out List<GeoSolid3> upper,
            out List<GeoSolid3> lower
        )
        {
            upper = new List<GeoSolid3>();
            lower = new List<GeoSolid3>();

            foreach (GeoSolid3 opening in solid.Openings)
            {
                if (TrySplitCell(opening, cutter, out GeoSolid3 openingAbove, out GeoSolid3 openingBelow, tolerance))
                {
                    upper.Add(openingAbove);
                    lower.Add(openingBelow);
                    continue;
                }

                // An opening the plane crosses and the cut cannot part stays whole with both halves: what stands outside a half
                // is air there, as the part of an opening overshooting a face is, and a half that did not have it would be
                // solid where the body had a hollow.
                if (Straddles(opening, cutter, tolerance))
                {
                    upper.Add(opening);
                    lower.Add(opening);
                }
                else if (cutter.SignedDistanceTo(opening.GrossCentroid) >= 0.0)
                {
                    upper.Add(opening);
                }
                else
                {
                    lower.Add(opening);
                }
            }
        }

        /// <summary>
        /// Whether a body has a corner of a face further than the tolerance on each side of a plane.
        /// </summary>
        private static bool Straddles(GeoSolid3 solid, GeoPlane3 cutter, Tolerance tolerance)
        {
            bool above = false,
                below = false;

            foreach (GeoFace3 face in solid.Faces)
            {
                foreach (GeoPoint3 vertex in face.Boundary.Vertices)
                {
                    double distance = cutter.SignedDistanceTo(vertex);
                    above |= distance > tolerance.EqualPlanar;
                    below |= distance < -tolerance.EqualPlanar;
                }
            }

            return above && below;
        }

        /// <summary>
        /// Builds the faces closing off one half of a cut solid.
        /// </summary>
        /// <param name="halfFaces">The faces of that half, cap excluded.</param>
        /// <param name="cutter">The cutting plane.</param>
        /// <param name="outward">The direction the cap should face, which is out of the half it closes.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <param name="pieces">The tolerance the caps are built within; see <see cref="LoopAssembly.ForPieces"/>.</param>
        /// <param name="caps">The faces closing the half.</param>
        /// <param name="bridged">Whether the rim was closed across a gap between two copies of an edge; see <see cref="LoopAssembly.TryBridgeGaps"/>.</param>
        /// <returns>
        /// false when the edges left by the cut do not close into loops, or cancel only as the two sides of a sliver thinner
        /// than the point tolerance and larger than a square of it do; true with no caps when the half has no edge on the
        /// plane its own faces do not run both ways.
        /// </returns>
        private static bool TryBuildCaps(
            List<GeoFace3> halfFaces,
            GeoPlane3 cutter,
            GeoVector3 outward,
            Tolerance tolerance,
            Tolerance pieces,
            out List<GeoFace3> caps,
            out bool bridged
        )
        {
            caps = new List<GeoFace3>();
            bridged = false;

            List<GeoLine3> edges = new List<GeoLine3>();

            foreach (GeoFace3 face in halfFaces)
            {
                foreach (IReadOnlyList<GeoPoint3> ring in LoopAssembly.EnumerateMaterialRings(face))
                {
                    for (int i = 0; i < ring.Count; i++)
                    {
                        GeoPoint3 from = ring[i];
                        GeoPoint3 to = ring[(i + 1) % ring.Count];

                        if (
                            Containment3.GetSide(cutter, from, tolerance) != PlaneSide.On
                            || Containment3.GetSide(cutter, to, tolerance) != PlaneSide.On
                        )
                        {
                            continue;
                        }

                        // Reversed: in a closed surface the two faces meeting on an edge traverse it in
                        // opposite directions, so the cap runs against the face beside it.
                        edges.Add(new GeoLine3(to, from));
                    }
                }
            }

            int found = edges.Count;
            LoopAssembly.CancelOpposedEdges(edges, tolerance, out double open);

            if (edges.Count == 0)
            {
                // Every edge the half has on the plane run both ways by its own faces: the plane passes between parts of
                // the body, or along the edge where two parts meet, and the half is closed as it is, with nothing to cap.
                // Two faces sharing an edge run it both ways but for the rounding of the points the cut put on it; two
                // edges a hair apart are the two sides of a section thinner than the point tolerance, and leave the half
                // open by the sliver between them. One no larger than a square of the point tolerance, as a corner of the
                // body the plane passes through leaves, is the size of the tolerance and taken for none; a longer one, as a
                // wedge cut near its edge leaves, is a sliver no cap can close.
                return found == 0 || open <= tolerance.EqualPoint * tolerance.EqualPoint;
            }

            if (edges.Count < 3)
            {
                return false;
            }

            // The cap is traced in the cutting plane, and it must be traced the way the finished cap will
            // face, or a vertex where several rim edges meet would send the walk onto the wrong outline.
            // A gap a hair wide where two faces crossed the edge they share on copies of it is closed across; see
            // LoopAssembly.TryBridgeGaps.
            if (!LoopAssembly.TryChainLoops(edges, outward, tolerance, out List<List<GeoPoint3>> loops))
            {
                if (
                    !LoopAssembly.TryBridgeGaps(edges, tolerance, out List<GeoLine3> joined)
                    || !LoopAssembly.TryChainLoops(joined, outward, tolerance, out loops)
                )
                {
                    // An open chain means the surface did not close, so the section cannot be trusted.
                    return false;
                }

                bridged = true;
            }

            // A plane taking a corner off leaves a cap as small as the slivers beside it, and one refused would
            // leave the half open. The cap is read in the plane, where its corners are: about the normal of its own,
            // a corner a hair off the plane can turn it far enough to put the rest of the cap off its plane.
            caps = LoopAssembly.AssembleFacesIn(loops, new GeoPlane3(cutter.Origin, outward), pieces);

            return caps.Count > 0;
        }

        #endregion

        #region Curve by a closed volume

        /// <summary>
        /// Splits a polyline by a solid, using the default tolerance.
        /// </summary>
        public static bool TrySplitBy(
            GeoPolyline3 subject,
            GeoSolid3 cutter,
            out GeoPolyline3[] inside,
            out GeoPolyline3[] outside
        )
        {
            return TrySplitBy(subject, cutter, out inside, out outside, Tolerance.Global);
        }

        /// <summary>
        /// Splits a polyline by a solid, within a tolerance.
        /// </summary>
        /// <param name="subject">The chain to cut.</param>
        /// <param name="cutter">The body to cut it by; its boundary must be closed.</param>
        /// <param name="inside">The pieces lying within the body.</param>
        /// <param name="outside">The pieces lying beyond it.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>false when the chain never crosses the surface, so there was nothing to cut.</returns>
        /// <remarks>
        /// A closed body has no side the way a plane does, so the pieces come back sorted into within and
        /// beyond rather than above and below. The chain is cut at every crossing of the surface, which is
        /// what makes each piece lie wholly on one side and lets a single sample decide which.
        /// <para>
        /// A leg is crossed as it is however short, and the place is measured along it as it is: at a hundredth, the chain
        /// from (2, 5, 0.054) down to (5, 5, 0.004), through the top of the box 10 by 10 by 10 standing under the floor to
        /// (5, 5, -0.005) and on to (8, 5, -0.055) is cut within the tolerance of (5, 5, 0), where its leg 0.009 long crossed
        /// no face and the chain came back whole. A cut within the tolerance of a corner is made at the corner, as
        /// <see cref="SplitAtDistances(GeoPolyline3, IEnumerable{double}, Tolerance)"/> makes it.
        /// </para>
        /// <para>
        /// A piece lying on the surface counts as inside, following <c>Containment3.Contains</c>, which
        /// reads the boundary as part of the body. A chain running along a face is therefore reported as
        /// inside along its whole length.
        /// </para>
        /// <para>
        /// The body is assumed closed, as <c>Containment3.Locate</c> assumes it: an open shell has no
        /// inside and the answer means nothing. That is not checked here, because checking costs a pass
        /// over every edge of the body on every call; ask <see cref="GeoSolid3.IsClosed()"/> once instead.
        /// </para>
        /// </remarks>
        public static bool TrySplitBy(
            GeoPolyline3 subject,
            GeoSolid3 cutter,
            out GeoPolyline3[] inside,
            out GeoPolyline3[] outside,
            Tolerance tolerance
        )
        {
            if (subject == null)
            {
                throw new ArgumentNullException(nameof(subject));
            }

            if (cutter == null)
            {
                throw new ArgumentNullException(nameof(cutter));
            }

            List<double> cuts = CollectSurfaceCrossings(subject, cutter, tolerance);

            return SortPieces(
                SplitAtDistances(subject, cuts, tolerance),
                point => Containment3.Contains(cutter, point, tolerance),
                out inside,
                out outside
            );
        }

        /// <summary>
        /// Splits a line segment by a solid, using the default tolerance.
        /// </summary>
        public static bool TrySplitBy(GeoLine3 subject, GeoSolid3 cutter, out GeoLine3[] inside, out GeoLine3[] outside)
        {
            return TrySplitBy(subject, cutter, out inside, out outside, Tolerance.Global);
        }

        /// <summary>
        /// Splits a line segment by a solid, within a tolerance.
        /// </summary>
        public static bool TrySplitBy(
            GeoLine3 subject,
            GeoSolid3 cutter,
            out GeoLine3[] inside,
            out GeoLine3[] outside,
            Tolerance tolerance
        )
        {
            if (cutter == null)
            {
                throw new ArgumentNullException(nameof(cutter));
            }

            List<double> cuts = CollectSurfaceCrossings(subject, cutter, 0.0, tolerance);

            return SortPieces(
                SplitAtDistances(subject, cuts, tolerance),
                point => Containment3.Contains(cutter, point, tolerance),
                out inside,
                out outside
            );
        }

        /// <summary>
        /// Splits a polyline by several solids at once, using the default tolerance.
        /// </summary>
        public static bool TrySplitBy(
            GeoPolyline3 subject,
            GeoSolid3[] cutters,
            out GeoPolyline3[] inside,
            out GeoPolyline3[] outside
        )
        {
            return TrySplitBy(subject, cutters, out inside, out outside, Tolerance.Global);
        }

        /// <summary>
        /// Splits a polyline by several solids at once, within a tolerance.
        /// </summary>
        /// <param name="subject">The chain to cut.</param>
        /// <param name="cutters">The bodies to cut it by; null entries are skipped.</param>
        /// <param name="inside">The pieces lying within at least one of the bodies.</param>
        /// <param name="outside">The pieces lying beyond all of them.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>false when the chain crosses no surface, so there was nothing to cut.</returns>
        /// <remarks>
        /// The bodies act as their union: a stretch counts as inside when any one of them holds it. That
        /// is what separates this from cutting by each in turn, where the pieces of the first cut would
        /// have to be sorted again against the second and the runs joined back up by hand.
        /// <para>
        /// Because the union is what is being asked about, two bodies that overlap do not each claim their
        /// own piece of the answer, and two that meet face to face do not leave a cut between them: the
        /// stretch running through both comes back as one piece, since a cut that separates nothing is not
        /// a cut. An empty array is the degenerate case of the same rule — nothing holds anything, so the
        /// whole chain is outside.
        /// </para>
        /// <para>
        /// Every body is assumed closed, as <c>Containment3.Locate</c> assumes it. That is not checked
        /// here, because checking costs a pass over every edge of every body on every call; ask
        /// <see cref="GeoSolid3.IsClosed()"/> once instead.
        /// </para>
        /// </remarks>
        public static bool TrySplitBy(
            GeoPolyline3 subject,
            GeoSolid3[] cutters,
            out GeoPolyline3[] inside,
            out GeoPolyline3[] outside,
            Tolerance tolerance
        )
        {
            if (subject == null)
            {
                throw new ArgumentNullException(nameof(subject));
            }

            if (cutters == null)
            {
                throw new ArgumentNullException(nameof(cutters));
            }

            // The crossings of every body go into one list. Sorting them and dropping those too close
            // together is what SplitAtDistances already does, so nothing here has to care that they
            // arrive out of order or that two bodies meeting on a face cross the chain at the same place.
            List<double> cuts = new List<double>();

            foreach (GeoSolid3 cutter in cutters)
            {
                if (cutter != null)
                {
                    cuts.AddRange(CollectSurfaceCrossings(subject, cutter, tolerance));
                }
            }

            return SortPieces(
                SplitAtDistances(subject, cuts, tolerance),
                point => IsInsideAny(cutters, point, tolerance),
                out inside,
                out outside
            );
        }

        /// <summary>
        /// Splits a line segment by several solids at once, using the default tolerance.
        /// </summary>
        public static bool TrySplitBy(
            GeoLine3 subject,
            GeoSolid3[] cutters,
            out GeoLine3[] inside,
            out GeoLine3[] outside
        )
        {
            return TrySplitBy(subject, cutters, out inside, out outside, Tolerance.Global);
        }

        /// <summary>
        /// Splits a line segment by several solids at once, within a tolerance.
        /// </summary>
        /// <param name="subject">The segment to cut.</param>
        /// <param name="cutters">The bodies to cut it by; null entries are skipped.</param>
        /// <param name="inside">The pieces lying within at least one of the bodies.</param>
        /// <param name="outside">The pieces lying beyond all of them.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>false when the segment crosses no surface, so there was nothing to cut.</returns>
        /// <remarks>
        /// The bodies act as their union, exactly as in the polyline overload above.
        /// </remarks>
        public static bool TrySplitBy(
            GeoLine3 subject,
            GeoSolid3[] cutters,
            out GeoLine3[] inside,
            out GeoLine3[] outside,
            Tolerance tolerance
        )
        {
            if (cutters == null)
            {
                throw new ArgumentNullException(nameof(cutters));
            }

            List<double> cuts = new List<double>();

            foreach (GeoSolid3 cutter in cutters)
            {
                if (cutter != null)
                {
                    cuts.AddRange(CollectSurfaceCrossings(subject, cutter, 0.0, tolerance));
                }
            }

            return SortPieces(
                SplitAtDistances(subject, cuts, tolerance),
                point => IsInsideAny(cutters, point, tolerance),
                out inside,
                out outside
            );
        }

        /// <summary>
        /// Checks whether any of the bodies holds a point.
        /// </summary>
        /// <remarks>
        /// Several cutters together behave as their union, which is why the search stops at the first body
        /// that holds the point. Null entries are skipped rather than refused, so a caller can pass a
        /// sparse array without filtering it first.
        /// </remarks>
        private static bool IsInsideAny(GeoSolid3[] cutters, GeoPoint3 point, Tolerance tolerance)
        {
            foreach (GeoSolid3 cutter in cutters)
            {
                if (cutter != null && Containment3.Contains(cutter, point, tolerance))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Splits a polyline by an oriented box, using the default tolerance.
        /// </summary>
        public static bool TrySplitBy(
            GeoPolyline3 subject,
            GeoObb3 cutter,
            out GeoPolyline3[] inside,
            out GeoPolyline3[] outside
        )
        {
            return TrySplitBy(subject, cutter, out inside, out outside, Tolerance.Global);
        }

        /// <summary>
        /// Splits a polyline by an oriented box, within a tolerance.
        /// </summary>
        /// <remarks>
        /// A box is a closed body like any other, but a far cheaper one to cross-check: the crossings come
        /// from the slab test rather than from walking a surface, so this does not build or traverse a mesh.
        /// </remarks>
        public static bool TrySplitBy(
            GeoPolyline3 subject,
            GeoObb3 cutter,
            out GeoPolyline3[] inside,
            out GeoPolyline3[] outside,
            Tolerance tolerance
        )
        {
            if (subject == null)
            {
                throw new ArgumentNullException(nameof(subject));
            }

            if (cutter == null)
            {
                throw new ArgumentNullException(nameof(cutter));
            }

            List<double> cuts = new List<double>();
            double travelled = 0.0;

            for (int i = 0; i < subject.EdgeCount; i++)
            {
                GeoLine3 edge = subject.GetEdgeAt(i);

                foreach (GeoPoint3 hit in Intersection3.CrossingsOf(edge, cutter, tolerance))
                {
                    cuts.Add(travelled + DistanceAlong(edge, hit));
                }

                travelled += edge.Length;
            }

            return SortPieces(
                SplitAtDistances(subject, cuts, tolerance),
                point => Containment3.Contains(cutter, point, tolerance),
                out inside,
                out outside
            );
        }

        /// <summary>
        /// Splits a line segment by an oriented box, using the default tolerance.
        /// </summary>
        public static bool TrySplitBy(GeoLine3 subject, GeoObb3 cutter, out GeoLine3[] inside, out GeoLine3[] outside)
        {
            return TrySplitBy(subject, cutter, out inside, out outside, Tolerance.Global);
        }

        /// <summary>
        /// Splits a line segment by an oriented box, within a tolerance.
        /// </summary>
        public static bool TrySplitBy(
            GeoLine3 subject,
            GeoObb3 cutter,
            out GeoLine3[] inside,
            out GeoLine3[] outside,
            Tolerance tolerance
        )
        {
            if (cutter == null)
            {
                throw new ArgumentNullException(nameof(cutter));
            }

            List<double> cuts = new List<double>();

            foreach (GeoPoint3 hit in Intersection3.CrossingsOf(subject, cutter, tolerance))
            {
                cuts.Add(DistanceAlong(subject, hit));
            }

            return SortPieces(
                SplitAtDistances(subject, cuts, tolerance),
                point => Containment3.Contains(cutter, point, tolerance),
                out inside,
                out outside
            );
        }

        /// <summary>
        /// Splits a polyline by an axis-aligned box, using the default tolerance.
        /// </summary>
        public static bool TrySplitBy(
            GeoPolyline3 subject,
            GeoAabb3 cutter,
            out GeoPolyline3[] inside,
            out GeoPolyline3[] outside
        )
        {
            return TrySplitBy(subject, cutter, out inside, out outside, Tolerance.Global);
        }

        /// <summary>
        /// Splits a polyline by an axis-aligned box, within a tolerance.
        /// </summary>
        /// <remarks>
        /// An empty box holds nothing, so there is nothing to cut and the whole chain comes back as outside.
        /// </remarks>
        public static bool TrySplitBy(
            GeoPolyline3 subject,
            GeoAabb3 cutter,
            out GeoPolyline3[] inside,
            out GeoPolyline3[] outside,
            Tolerance tolerance
        )
        {
            if (subject == null)
            {
                throw new ArgumentNullException(nameof(subject));
            }

            if (cutter.IsEmpty)
            {
                inside = new GeoPolyline3[0];
                outside = new[] { subject };
                return false;
            }

            return TrySplitBy(subject, cutter.ToObb(), out inside, out outside, tolerance);
        }

        /// <summary>
        /// Splits a line segment by an axis-aligned box, using the default tolerance.
        /// </summary>
        public static bool TrySplitBy(GeoLine3 subject, GeoAabb3 cutter, out GeoLine3[] inside, out GeoLine3[] outside)
        {
            return TrySplitBy(subject, cutter, out inside, out outside, Tolerance.Global);
        }

        /// <summary>
        /// Splits a line segment by an axis-aligned box, within a tolerance.
        /// </summary>
        public static bool TrySplitBy(
            GeoLine3 subject,
            GeoAabb3 cutter,
            out GeoLine3[] inside,
            out GeoLine3[] outside,
            Tolerance tolerance
        )
        {
            if (cutter.IsEmpty)
            {
                inside = new GeoLine3[0];
                outside = new[] { subject };
                return false;
            }

            return TrySplitBy(subject, cutter.ToObb(), out inside, out outside, tolerance);
        }

        /// <summary>
        /// Splits a polyline by several oriented boxes at once, using the default tolerance.
        /// </summary>
        public static bool TrySplitBy(
            GeoPolyline3 subject,
            GeoObb3[] cutters,
            out GeoPolyline3[] inside,
            out GeoPolyline3[] outside
        )
        {
            return TrySplitBy(subject, cutters, out inside, out outside, Tolerance.Global);
        }

        /// <summary>
        /// Splits a polyline by several oriented boxes at once, within a tolerance.
        /// </summary>
        /// <param name="subject">The chain to cut.</param>
        /// <param name="cutters">The boxes to cut it by; null entries are skipped.</param>
        /// <param name="inside">The pieces lying within at least one of the boxes.</param>
        /// <param name="outside">The pieces lying beyond all of them.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>false when the chain crosses no box, so there was nothing to cut.</returns>
        /// <remarks>
        /// The boxes act as their union, exactly as several solids do, and for the same reason: cutting by
        /// each in turn would leave the caller to sort the pieces of the first cut against the second and
        /// to join the runs back up by hand.
        /// <para>
        /// A box is far cheaper to cross-check than a solid, because the crossings come from the slab test
        /// rather than from walking a surface, so no mesh is built or traversed here.
        /// </para>
        /// </remarks>
        public static bool TrySplitBy(
            GeoPolyline3 subject,
            GeoObb3[] cutters,
            out GeoPolyline3[] inside,
            out GeoPolyline3[] outside,
            Tolerance tolerance
        )
        {
            if (subject == null)
            {
                throw new ArgumentNullException(nameof(subject));
            }

            if (cutters == null)
            {
                throw new ArgumentNullException(nameof(cutters));
            }

            List<double> cuts = new List<double>();
            double travelled = 0.0;

            // The distance along the chain is what the cuts are expressed in, so the walk over the edges
            // stays outermost and every box is asked about the edge the walk is currently on.
            for (int i = 0; i < subject.EdgeCount; i++)
            {
                GeoLine3 edge = subject.GetEdgeAt(i);

                foreach (GeoObb3 cutter in cutters)
                {
                    if (cutter == null)
                    {
                        continue;
                    }

                    foreach (GeoPoint3 hit in Intersection3.CrossingsOf(edge, cutter, tolerance))
                    {
                        cuts.Add(travelled + DistanceAlong(edge, hit));
                    }
                }

                travelled += edge.Length;
            }

            return SortPieces(
                SplitAtDistances(subject, cuts, tolerance),
                point => IsInsideAny(cutters, point, tolerance),
                out inside,
                out outside
            );
        }

        /// <summary>
        /// Splits a line segment by several oriented boxes at once, using the default tolerance.
        /// </summary>
        public static bool TrySplitBy(
            GeoLine3 subject,
            GeoObb3[] cutters,
            out GeoLine3[] inside,
            out GeoLine3[] outside
        )
        {
            return TrySplitBy(subject, cutters, out inside, out outside, Tolerance.Global);
        }

        /// <summary>
        /// Splits a line segment by several oriented boxes at once, within a tolerance.
        /// </summary>
        /// <param name="subject">The segment to cut.</param>
        /// <param name="cutters">The boxes to cut it by; null entries are skipped.</param>
        /// <param name="inside">The pieces lying within at least one of the boxes.</param>
        /// <param name="outside">The pieces lying beyond all of them.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>false when the segment crosses no box, so there was nothing to cut.</returns>
        /// <remarks>
        /// The boxes act as their union, exactly as in the polyline overload above.
        /// </remarks>
        public static bool TrySplitBy(
            GeoLine3 subject,
            GeoObb3[] cutters,
            out GeoLine3[] inside,
            out GeoLine3[] outside,
            Tolerance tolerance
        )
        {
            if (cutters == null)
            {
                throw new ArgumentNullException(nameof(cutters));
            }

            List<double> cuts = new List<double>();

            foreach (GeoObb3 cutter in cutters)
            {
                if (cutter == null)
                {
                    continue;
                }

                foreach (GeoPoint3 hit in Intersection3.CrossingsOf(subject, cutter, tolerance))
                {
                    cuts.Add(DistanceAlong(subject, hit));
                }
            }

            return SortPieces(
                SplitAtDistances(subject, cuts, tolerance),
                point => IsInsideAny(cutters, point, tolerance),
                out inside,
                out outside
            );
        }

        /// <summary>
        /// Splits a polyline by several axis-aligned boxes at once, using the default tolerance.
        /// </summary>
        public static bool TrySplitBy(
            GeoPolyline3 subject,
            GeoAabb3[] cutters,
            out GeoPolyline3[] inside,
            out GeoPolyline3[] outside
        )
        {
            return TrySplitBy(subject, cutters, out inside, out outside, Tolerance.Global);
        }

        /// <summary>
        /// Splits a polyline by several axis-aligned boxes at once, within a tolerance.
        /// </summary>
        /// <param name="subject">The chain to cut.</param>
        /// <param name="cutters">The boxes to cut it by; empty boxes are skipped.</param>
        /// <param name="inside">The pieces lying within at least one of the boxes.</param>
        /// <param name="outside">The pieces lying beyond all of them.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>false when the chain crosses no box, so there was nothing to cut.</returns>
        /// <remarks>
        /// The boxes act as their union, exactly as several solids do. An axis-aligned box is a value
        /// rather than a reference, so there are no null entries to skip here; what takes their place is
        /// the empty box, which holds nothing and so can be left out before the work starts.
        /// </remarks>
        public static bool TrySplitBy(
            GeoPolyline3 subject,
            GeoAabb3[] cutters,
            out GeoPolyline3[] inside,
            out GeoPolyline3[] outside,
            Tolerance tolerance
        )
        {
            if (subject == null)
            {
                throw new ArgumentNullException(nameof(subject));
            }

            return TrySplitBy(subject, ToBoxes(cutters), out inside, out outside, tolerance);
        }

        /// <summary>
        /// Splits a line segment by several axis-aligned boxes at once, using the default tolerance.
        /// </summary>
        public static bool TrySplitBy(
            GeoLine3 subject,
            GeoAabb3[] cutters,
            out GeoLine3[] inside,
            out GeoLine3[] outside
        )
        {
            return TrySplitBy(subject, cutters, out inside, out outside, Tolerance.Global);
        }

        /// <summary>
        /// Splits a line segment by several axis-aligned boxes at once, within a tolerance.
        /// </summary>
        /// <param name="subject">The segment to cut.</param>
        /// <param name="cutters">The boxes to cut it by; empty boxes are skipped.</param>
        /// <param name="inside">The pieces lying within at least one of the boxes.</param>
        /// <param name="outside">The pieces lying beyond all of them.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>false when the segment crosses no box, so there was nothing to cut.</returns>
        /// <remarks>
        /// The boxes act as their union, exactly as in the polyline overload above.
        /// </remarks>
        public static bool TrySplitBy(
            GeoLine3 subject,
            GeoAabb3[] cutters,
            out GeoLine3[] inside,
            out GeoLine3[] outside,
            Tolerance tolerance
        )
        {
            return TrySplitBy(subject, ToBoxes(cutters), out inside, out outside, tolerance);
        }

        /// <summary>
        /// Turns a list of axis-aligned boxes into oriented ones, dropping those that hold nothing.
        /// </summary>
        /// <remarks>
        /// An empty box has no corners to orient, so it cannot be carried over; leaving it out is the same
        /// answer as carrying it, since it could never hold a point or be crossed.
        /// </remarks>
        private static GeoObb3[] ToBoxes(GeoAabb3[] cutters)
        {
            if (cutters == null)
            {
                throw new ArgumentNullException(nameof(cutters));
            }

            List<GeoObb3> boxes = new List<GeoObb3>(cutters.Length);

            foreach (GeoAabb3 cutter in cutters)
            {
                if (!cutter.IsEmpty)
                {
                    boxes.Add(cutter.ToObb());
                }
            }

            return boxes.ToArray();
        }

        /// <summary>
        /// Checks whether any of the boxes holds a point.
        /// </summary>
        /// <remarks>
        /// Several cutters together behave as their union, which is why the search stops at the first box
        /// that holds the point. Null entries are skipped rather than refused, so a caller can pass a
        /// sparse array without filtering it first.
        /// </remarks>
        private static bool IsInsideAny(GeoObb3[] cutters, GeoPoint3 point, Tolerance tolerance)
        {
            foreach (GeoObb3 cutter in cutters)
            {
                if (cutter != null && Containment3.Contains(cutter, point, tolerance))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Sorts the pieces of a cut chain into those the cutter holds and those it does not, joining any
        /// run of neighbours that ended up on the same side.
        /// </summary>
        /// <returns>false when everything landed on one side, meaning nothing was really cut.</returns>
        /// <remarks>
        /// Not every crossing of the surface separates inside from outside. A chain running down the shaft
        /// of an opening meets the caps at each end of that shaft without ever entering material, and a
        /// chain grazing a face touches it without going in. Cutting at those places and leaving the pieces
        /// apart would hand back a subject chopped at positions that mean nothing, so neighbours that agree
        /// are joined back up and what comes out is the longest run on each side.
        /// </remarks>
        private static bool SortPieces(
            GeoPolyline3[] pieces,
            Func<GeoPoint3, bool> isInside,
            out GeoPolyline3[] inside,
            out GeoPolyline3[] outside
        )
        {
            // The chain was cut at every crossing, so each piece lies wholly on one side and the point
            // halfway along it speaks for the whole of it.
            bool[] within = new bool[pieces.Length];
            for (int i = 0; i < pieces.Length; i++)
            {
                within[i] = isInside(pieces[i].GetPointAtParameter(0.5));
            }

            List<GeoPolyline3> insideRuns = new List<GeoPolyline3>();
            List<GeoPolyline3> outsideRuns = new List<GeoPolyline3>();
            int runs = 0;

            int index = 0;
            while (index < pieces.Length)
            {
                bool state = within[index];
                int first = index;

                while (index < pieces.Length && within[index] == state)
                {
                    index++;
                }

                GeoPolyline3 run;

                if (index - first == 1)
                {
                    run = pieces[first];
                }
                else
                {
                    List<GeoPolyline3> neighbours = new List<GeoPolyline3>();
                    for (int i = first; i < index; i++)
                    {
                        neighbours.Add(pieces[i]);
                    }

                    run = Merge3.Polylines(neighbours);
                }

                (state ? insideRuns : outsideRuns).Add(run);
                runs++;
            }

            inside = insideRuns.ToArray();
            outside = outsideRuns.ToArray();

            return runs > 1;
        }

        /// <summary>
        /// Sorts the pieces of a cut segment into those the cutter holds and those it does not, joining any
        /// run of neighbours that ended up on the same side.
        /// </summary>
        /// <returns>false when everything landed on one side, meaning nothing was really cut.</returns>
        private static bool SortPieces(
            GeoLine3[] pieces,
            Func<GeoPoint3, bool> isInside,
            out GeoLine3[] inside,
            out GeoLine3[] outside
        )
        {
            bool[] within = new bool[pieces.Length];
            for (int i = 0; i < pieces.Length; i++)
            {
                within[i] = isInside(pieces[i].MidPoint);
            }

            List<GeoLine3> insideRuns = new List<GeoLine3>();
            List<GeoLine3> outsideRuns = new List<GeoLine3>();
            int runs = 0;

            int index = 0;
            while (index < pieces.Length)
            {
                bool state = within[index];
                int first = index;

                while (index < pieces.Length && within[index] == state)
                {
                    index++;
                }

                // Every piece of a cut segment is collinear with the rest, so a run of them is just the
                // stretch from the start of the first to the end of the last.
                GeoLine3 run = new GeoLine3(pieces[first].StartPoint, pieces[index - 1].EndPoint);

                (state ? insideRuns : outsideRuns).Add(run);
                runs++;
            }

            inside = insideRuns.ToArray();
            outside = outsideRuns.ToArray();

            return runs > 1;
        }

        /// <summary>
        /// Collects where a chain crosses the surface of a body, as arc lengths from the start of the chain.
        /// </summary>
        /// <remarks>
        /// A leg no longer than the point tolerance crosses no plane at it, so it is crossed as the side it is, as a leg of a
        /// curved chain is (<see cref="Intersection3.OfSide(GeoLine3, GeoSolid3, Tolerance)"/>): where it truly passes through
        /// the surface.
        /// </remarks>
        private static List<double> CollectSurfaceCrossings(GeoPolyline3 subject, GeoSolid3 cutter, Tolerance tolerance)
        {
            List<double> cuts = new List<double>();
            double travelled = 0.0;

            for (int i = 0; i < subject.EdgeCount; i++)
            {
                GeoLine3 edge = subject.GetEdgeAt(i);

                if (edge.StartPoint.GetDistanceSquaredTo(edge.EndPoint) <= tolerance.EqualPoint * tolerance.EqualPoint)
                {
                    foreach (GeoPoint3 hit in Intersection3.OfSide(edge, cutter, tolerance))
                    {
                        cuts.Add(travelled + DistanceAlong(edge, hit));
                    }
                }
                else
                {
                    cuts.AddRange(CollectSurfaceCrossings(edge, cutter, travelled, tolerance));
                }

                travelled += edge.Length;
            }

            return cuts;
        }

        /// <summary>
        /// Gets how far along a segment the foot of a point lies, the segment measured as it is however short, where
        /// <see cref="Parametrization3.GetDistanceAtPoint(GeoLine3, GeoPoint3)"/> reads one no longer than the global tolerance
        /// as its start.
        /// </summary>
        private static double DistanceAlong(GeoLine3 line, GeoPoint3 point) =>
            Parametrization3.GetParameterAtPoint(line, point, default(Tolerance)) * line.Length;

        /// <summary>
        /// Collects where one segment crosses the surface of a body, as arc lengths offset by how far along
        /// a longer chain the segment starts.
        /// </summary>
        /// <remarks>
        /// The openings of the body are walked as well as its outer faces. An opening is a void, so its
        /// walls are as much a boundary between inside and outside as the outer surface is; missing them
        /// would leave a piece spanning both material and void, with nothing to say which it belongs to.
        /// <para>
        /// Faces whose bounding box cannot reach the segment are skipped before any real work is done,
        /// which is what keeps a chain against a large body from costing a full surface walk per edge.
        /// </para>
        /// </remarks>
        private static List<double> CollectSurfaceCrossings(
            GeoLine3 edge,
            GeoSolid3 cutter,
            double offset,
            Tolerance tolerance
        )
        {
            List<double> cuts = new List<double>();

            GeoAabb3 edgeBounds = new GeoAabb3(edge.StartPoint, edge.EndPoint);

            foreach (GeoFace3 face in cutter.Faces)
            {
                if (!face.GetAabb().CollidesWith(edgeBounds, tolerance))
                {
                    continue;
                }

                if (Intersection3.TryCross(edge, face, out GeoPoint3 hit, tolerance))
                {
                    cuts.Add(offset + DistanceAlong(edge, hit));
                }
            }

            foreach (GeoSolid3 opening in cutter.Openings)
            {
                cuts.AddRange(CollectSurfaceCrossings(edge, opening, offset, tolerance));
            }

            return cuts;
        }

        #endregion

        #region Curve by a plane, sorted by side

        /// <summary>
        /// Splits a polyline by a plane and sorts the pieces by side, using the default tolerance.
        /// </summary>
        public static bool TrySplitBy(
            GeoPolyline3 subject,
            GeoPlane3 cutter,
            out GeoPolyline3[] above,
            out GeoPolyline3[] below
        )
        {
            return TrySplitBy(subject, cutter, out above, out below, Tolerance.Global);
        }

        /// <summary>
        /// Splits a polyline by a plane and sorts the pieces by side, within a tolerance.
        /// </summary>
        /// <param name="subject">The chain to cut.</param>
        /// <param name="cutter">The cutting plane.</param>
        /// <param name="above">The pieces on the side the cutter normal points towards.</param>
        /// <param name="below">The pieces on the other side.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>false when the chain stays on one side, so there was nothing to cut.</returns>
        /// <remarks>
        /// This is the same cut as the overload that hands back the pieces in order along the chain; what
        /// differs is how the result is presented. Use that one to divide a chain up, and this one to keep
        /// or discard a side.
        /// <para>
        /// A stretch lying in the cutting plane goes with <paramref name="above"/>, so that side reads as
        /// "not strictly below". That follows the convention the rest of the library keeps, where
        /// <c>Contains</c> means "not strictly outside" and a piece on a surface counts as inside it.
        /// </para>
        /// <para>
        /// Neighbouring pieces that end up on the same side are joined back together, so what comes out is
        /// the longest run on each side rather than a chain chopped at positions that separate nothing.
        /// </para>
        /// </remarks>
        public static bool TrySplitBy(
            GeoPolyline3 subject,
            GeoPlane3 cutter,
            out GeoPolyline3[] above,
            out GeoPolyline3[] below,
            Tolerance tolerance
        )
        {
            if (subject == null)
            {
                throw new ArgumentNullException(nameof(subject));
            }

            TrySplitBy(subject, cutter, out GeoPolyline3[] pieces, tolerance);

            return SortPieces(
                pieces,
                point => Containment3.GetSide(cutter, point, tolerance) != PlaneSide.Below,
                out above,
                out below
            );
        }

        /// <summary>
        /// Splits a line segment by a plane and sorts the pieces by side, using the default tolerance.
        /// </summary>
        public static bool TrySplitBy(GeoLine3 subject, GeoPlane3 cutter, out GeoLine3[] above, out GeoLine3[] below)
        {
            return TrySplitBy(subject, cutter, out above, out below, Tolerance.Global);
        }

        /// <summary>
        /// Splits a line segment by a plane and sorts the pieces by side, within a tolerance.
        /// </summary>
        public static bool TrySplitBy(
            GeoLine3 subject,
            GeoPlane3 cutter,
            out GeoLine3[] above,
            out GeoLine3[] below,
            Tolerance tolerance
        )
        {
            TrySplitBy(subject, cutter, out GeoLine3[] pieces, tolerance);

            return SortPieces(
                pieces,
                point => Containment3.GetSide(cutter, point, tolerance) != PlaneSide.Below,
                out above,
                out below
            );
        }

        #endregion

        #region Curve by a bounded planar region

        /// <summary>
        /// Splits a polyline wherever it passes through a polygon, using the default tolerance.
        /// </summary>
        public static bool TrySplitBy(GeoPolyline3 subject, GeoPolygon3 cutter, out GeoPolyline3[] pieces)
        {
            return TrySplitBy(subject, cutter, out pieces, Tolerance.Global);
        }

        /// <summary>
        /// Splits a polyline wherever it passes through a polygon, within a tolerance.
        /// </summary>
        /// <param name="subject">The chain to cut.</param>
        /// <param name="cutter">The region to cut it with.</param>
        /// <param name="pieces">The pieces, in order along the chain.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>false when the chain never passes through the region.</returns>
        /// <remarks>
        /// A bounded region is not the plane that carries it. This cuts only where the chain actually goes
        /// through the region, so a chain that crosses the carrying plane out beyond the outline is left
        /// alone — which is what is wanted when the cutter stands for a physical plate rather than for an
        /// endless surface. Cut against <see cref="GeoPlane3"/> instead to get the other reading.
        /// <para>
        /// The pieces come back in order along the chain rather than sorted, because a bounded region has
        /// no side to sort them onto: a chain can pass through it and come back without ever having been
        /// anywhere the region divides.
        /// </para>
        /// </remarks>
        public static bool TrySplitBy(
            GeoPolyline3 subject,
            GeoPolygon3 cutter,
            out GeoPolyline3[] pieces,
            Tolerance tolerance
        )
        {
            if (subject == null)
            {
                throw new ArgumentNullException(nameof(subject));
            }

            if (cutter == null)
            {
                throw new ArgumentNullException(nameof(cutter));
            }

            return TryCutAtCrossings(
                subject,
                (GeoLine3 edge, out GeoPoint3 hit) => Intersection3.TryCross(edge, cutter, out hit, tolerance),
                out pieces,
                tolerance
            );
        }

        /// <summary>
        /// Splits a polyline wherever it passes through a face, using the default tolerance.
        /// </summary>
        public static bool TrySplitBy(GeoPolyline3 subject, GeoFace3 cutter, out GeoPolyline3[] pieces)
        {
            return TrySplitBy(subject, cutter, out pieces, Tolerance.Global);
        }

        /// <summary>
        /// Splits a polyline wherever it passes through a face, within a tolerance.
        /// </summary>
        /// <remarks>
        /// The holes in the face are respected: a chain threading through a hole passes through nothing and
        /// is not cut there.
        /// </remarks>
        public static bool TrySplitBy(
            GeoPolyline3 subject,
            GeoFace3 cutter,
            out GeoPolyline3[] pieces,
            Tolerance tolerance
        )
        {
            if (subject == null)
            {
                throw new ArgumentNullException(nameof(subject));
            }

            if (cutter == null)
            {
                throw new ArgumentNullException(nameof(cutter));
            }

            return TryCutAtCrossings(
                subject,
                (GeoLine3 edge, out GeoPoint3 hit) => Intersection3.TryCross(edge, cutter, out hit, tolerance),
                out pieces,
                tolerance
            );
        }

        /// <summary>
        /// Splits a line segment wherever it passes through a polygon, using the default tolerance.
        /// </summary>
        public static bool TrySplitBy(GeoLine3 subject, GeoPolygon3 cutter, out GeoLine3[] pieces)
        {
            return TrySplitBy(subject, cutter, out pieces, Tolerance.Global);
        }

        /// <summary>
        /// Splits a line segment wherever it passes through a polygon, within a tolerance.
        /// </summary>
        public static bool TrySplitBy(GeoLine3 subject, GeoPolygon3 cutter, out GeoLine3[] pieces, Tolerance tolerance)
        {
            pieces = new[] { subject };

            if (cutter == null)
            {
                throw new ArgumentNullException(nameof(cutter));
            }

            if (!Intersection3.TryCross(subject, cutter, out GeoPoint3 hit, tolerance))
            {
                return false;
            }

            return TrySplitBy(subject, hit, out pieces, tolerance);
        }

        /// <summary>
        /// Splits a line segment wherever it passes through a face, using the default tolerance.
        /// </summary>
        public static bool TrySplitBy(GeoLine3 subject, GeoFace3 cutter, out GeoLine3[] pieces)
        {
            return TrySplitBy(subject, cutter, out pieces, Tolerance.Global);
        }

        /// <summary>
        /// Splits a line segment wherever it passes through a face, within a tolerance.
        /// </summary>
        public static bool TrySplitBy(GeoLine3 subject, GeoFace3 cutter, out GeoLine3[] pieces, Tolerance tolerance)
        {
            pieces = new[] { subject };

            if (cutter == null)
            {
                throw new ArgumentNullException(nameof(cutter));
            }

            if (!Intersection3.TryCross(subject, cutter, out GeoPoint3 hit, tolerance))
            {
                return false;
            }

            return TrySplitBy(subject, hit, out pieces, tolerance);
        }

        /// <summary>
        /// Cuts a chain wherever a per-segment test reports a crossing.
        /// </summary>
        /// <remarks>
        /// A segment can meet a flat region at most once, since the region lies in a single plane and the
        /// segment crosses that plane at most once, so one test per segment is enough.
        /// </remarks>
        private static bool TryCutAtCrossings(
            GeoPolyline3 subject,
            CrossingTest test,
            out GeoPolyline3[] pieces,
            Tolerance tolerance
        )
        {
            List<double> cuts = new List<double>();
            double travelled = 0.0;

            for (int i = 0; i < subject.EdgeCount; i++)
            {
                GeoLine3 edge = subject.GetEdgeAt(i);

                if (test(edge, out GeoPoint3 hit))
                {
                    cuts.Add(travelled + DistanceAlong(edge, hit));
                }

                travelled += edge.Length;
            }

            pieces = SplitAtDistances(subject, cuts, tolerance);

            return pieces.Length > 1;
        }

        /// <summary>
        /// Asks whether one segment of a chain crosses the cutter, and where.
        /// </summary>
        private delegate bool CrossingTest(GeoLine3 edge, out GeoPoint3 hit);

        #endregion

        #region Region by a cut line

        /// <summary>
        /// Splits a polygon along a chain drawn across it, using the default tolerance.
        /// </summary>
        public static bool TrySplitBy(GeoPolygon3 subject, GeoPolyline3 cutLine, out GeoPolygon3[] pieces)
        {
            return TrySplitBy(subject, cutLine, out pieces, Tolerance.Global);
        }

        /// <summary>
        /// Splits a polygon along a chain drawn across it, within a tolerance.
        /// </summary>
        /// <param name="subject">The region to cut.</param>
        /// <param name="cutLine">The chain to cut along.</param>
        /// <param name="pieces">The two pieces the chain divides the region into.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>false when the chain does not divide the region in two.</returns>
        /// <remarks>
        /// This is cutting a plate along a line marked on it. The chain has to lie in the plane of the
        /// region, start and finish on its outline, and stay inside in between — anything else does not
        /// separate the region into two and is refused rather than answered.
        /// <para>
        /// Each piece is bounded by part of the original outline and by the chain, so the two pieces share
        /// the chain as their common edge and their outlines together cover the original. Both keep the
        /// orientation of the subject.
        /// </para>
        /// <para>
        /// An end of the chain that meets the outline within the tolerance of a corner is cut from the corner, as a
        /// polyline cut within the tolerance of a vertex is: both pieces keep the corner, and nothing of the region is
        /// lost. At a hundredth, the square 10 by 10 cut from (0.004, 0, 0) to (10, 5, 0) comes back as the triangle of
        /// 25 square units from the corner (0, 0, 0) and the rest, of 75, where the rest ran from (0, 10, 0) straight to
        /// (0.004, 0, 0) and the sliver of 0.02 square units between was in neither piece. Of two corners within the
        /// tolerance, the nearer is taken; two ends on one corner meet the outline at one place and are refused.
        /// </para>
        /// <para>
        /// A chain that wanders back out of the region and in again would cut it into more than two, which
        /// needs the crossings paired up the way a plane cut pairs them; that is not attempted here. A segment that
        /// crosses the outline and runs out of the region is refused though its middle stands inside: across a slot 2
        /// wide in a plate 17 across, the segment from one side to the other is 17 long with its middle on the plate,
        /// and 2 of it, from 9 to 11, off it.
        /// </para>
        /// </remarks>
        public static bool TrySplitBy(
            GeoPolygon3 subject,
            GeoPolyline3 cutLine,
            out GeoPolygon3[] pieces,
            Tolerance tolerance
        )
        {
            if (subject == null)
            {
                throw new ArgumentNullException(nameof(subject));
            }

            if (cutLine == null)
            {
                throw new ArgumentNullException(nameof(cutLine));
            }

            pieces = new[] { subject };

            GeoPlane3 carrier = subject.GetPlane();

            if (!carrier.ContainsAll(cutLine.Vertices, tolerance))
            {
                return false;
            }

            if (
                !Containment3.IsPointOn(subject, cutLine.StartPoint, tolerance)
                || !Containment3.IsPointOn(subject, cutLine.EndPoint, tolerance)
            )
            {
                return false;
            }

            if (cutLine.StartPoint.IsEqualTo(cutLine.EndPoint, tolerance))
            {
                return false;
            }

            // Everything between the two ends has to stay in the region, or the chain leaves and comes back
            // and divides it into more than two.
            for (int i = 1; i < cutLine.VertexCount - 1; i++)
            {
                if (Containment3.Locate(subject, cutLine[i], tolerance) == PointLocation.OutSide)
                {
                    return false;
                }
            }

            // The same for each segment: where the outline crosses it, the stretches between the crossings have to stay in
            // the region too, or the segment runs out across a notch and back in, which the middle of the whole segment
            // does not show.
            for (int i = 0; i < cutLine.EdgeCount; i++)
            {
                if (!StaysInside(subject, cutLine.GetEdgeAt(i), tolerance))
                {
                    return false;
                }
            }

            double startDistance = Parametrization3.GetDistanceAtPoint(subject, cutLine.StartPoint, tolerance);
            double endDistance = Parametrization3.GetDistanceAtPoint(subject, cutLine.EndPoint, tolerance);

            GeoPoint3 start = PlaceOnOutline(subject, ref startDistance, tolerance);
            GeoPoint3 end = PlaceOnOutline(subject, ref endDistance, tolerance);

            // Both ends on one corner meet the outline at one place, which divides nothing.
            if (start.IsEqualTo(end, tolerance))
            {
                return false;
            }

            List<GeoPoint3> first = BoundarySpan(subject, startDistance, endDistance, start, end, tolerance);
            List<GeoPoint3> second = BoundarySpan(subject, endDistance, startDistance, end, start, tolerance);

            // Each span already ends where the chain begins, so only the vertices between the ends of the
            // chain are added; repeating its endpoints would leave a zero-length edge at each corner.
            for (int i = cutLine.VertexCount - 2; i >= 1; i--)
            {
                first.Add(cutLine[i]);
            }

            for (int i = 1; i <= cutLine.VertexCount - 2; i++)
            {
                second.Add(cutLine[i]);
            }

            GeoPolygon3 firstPiece = LoopAssembly.TryBuildPolygon(first, subject.Normal, tolerance);
            GeoPolygon3 secondPiece = LoopAssembly.TryBuildPolygon(second, subject.Normal, tolerance);

            if (firstPiece == null || secondPiece == null)
            {
                return false;
            }

            pieces = new[] { firstPiece, secondPiece };
            return true;
        }

        /// <summary>
        /// Asks whether a segment stays in a polygon from end to end: the middle of each stretch of it between the places the
        /// outline crosses it is held by the polygon, on its surface or along its edge. A stretch between two crossings within
        /// the tolerance of each other is too short to leave the polygon and is not asked.
        /// </summary>
        /// <remarks>
        /// A segment 17 long across a polygon with a slot 2 wide in it has its middle in the polygon but the stretch
        /// across the slot, from 9 to 11, is out of it: the segment crosses the outline twice and is refused.
        /// </remarks>
        private static bool StaysInside(GeoPolygon3 polygon, GeoLine3 edge, Tolerance tolerance)
        {
            double length = edge.Length;
            var along = new List<double> { 0.0, length };

            // Only a crossing between the ends splits the segment: one at an end is the chain meeting the outline.
            for (int i = 0; i < polygon.EdgeCount; i++)
            {
                GeoPoint3? crossing = Intersection3.GetIntersection(edge, polygon.GetEdgeAt(i), tolerance);

                if (crossing.HasValue)
                {
                    double at = edge.StartPoint.DistanceTo(crossing.Value);

                    if (at > tolerance.EqualPoint && at < length - tolerance.EqualPoint)
                    {
                        along.Add(at);
                    }
                }
            }

            along.Sort();

            for (int i = 0; i + 1 < along.Count; i++)
            {
                if (along.Count > 2 && along[i + 1] - along[i] <= tolerance.EqualPoint)
                {
                    continue;
                }

                GeoPoint3 middle =
                    along.Count == 2
                        ? edge.MidPoint
                        : Parametrization3.GetPointAtDistance(edge, (along[i] + along[i + 1]) / 2.0);

                if (!Containment3.Contains(polygon, middle, tolerance))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Places an end of a cut line on a polygon's outline: on the corner within the tolerance of where it lands, or
        /// else where it lands.
        /// </summary>
        /// <param name="polygon">The polygon.</param>
        /// <param name="distance">How far round the outline the end lands; set to the corner's distance where it snaps.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>The corner, the nearest where two are within the tolerance and the first of the polygon's of two as
        /// near; or the place it lands.</returns>
        /// <remarks>
        /// A place beside a corner would leave the corner within the tolerance of the cut, which no piece can keep: the
        /// piece round it ran straight past, and the sliver between was in neither piece.
        /// </remarks>
        private static GeoPoint3 PlaceOnOutline(GeoPolygon3 polygon, ref double distance, Tolerance tolerance)
        {
            GeoPoint3 place = Parametrization3.GetPointAtDistance(polygon, distance);

            int nearest = -1;
            double nearestSquared = double.MaxValue;

            for (int i = 0; i < polygon.VertexCount; i++)
            {
                GeoPoint3 corner = polygon[i];

                if (corner.IsEqualTo(place, tolerance))
                {
                    double squared = Distance3.GetDistanceSquaredTo(corner, place);

                    if (squared < nearestSquared)
                    {
                        nearest = i;
                        nearestSquared = squared;
                    }
                }
            }

            if (nearest < 0)
            {
                return place;
            }

            // The corner's distance round, summed as the outline's run is, so the run starts or ends on it exactly.
            double travelled = 0.0;

            for (int i = 0; i < nearest; i++)
            {
                travelled += polygon.GetEdgeAt(i).Length;
            }

            distance = travelled;
            return polygon[nearest];
        }

        /// <summary>
        /// Collects the run of a polygon outline from one arc length round to another, going forwards, from one given
        /// point to another.
        /// </summary>
        /// <remarks>
        /// The outline is closed, so going forwards from the later position wraps past the first vertex and
        /// carries on. Measuring each vertex as how far round it is from the starting position turns that
        /// wrap into a plain comparison. A corner within the tolerance of either end is left out, as a polygon
        /// would drop the one or the other.
        /// </remarks>
        private static List<GeoPoint3> BoundarySpan(
            GeoPolygon3 polygon,
            double from,
            double to,
            GeoPoint3 fromPoint,
            GeoPoint3 toPoint,
            Tolerance tolerance
        )
        {
            double perimeter = polygon.Length;

            List<GeoPoint3> span = new List<GeoPoint3> { fromPoint };

            double reach = Ahead(to - from, perimeter);

            // The vertices in between have to be added in the order they are met going forward, which is
            // not their index order once the starting position sits partway round the outline.
            List<double> aheads = new List<double>();
            List<GeoPoint3> candidates = new List<GeoPoint3>();

            double travelled = 0.0;

            for (int i = 0; i < polygon.EdgeCount; i++)
            {
                travelled += polygon.GetEdgeAt(i).Length;

                // travelled is now the position of vertex i + 1 around the outline.
                double ahead = Ahead(travelled - from, perimeter);

                GeoPoint3 corner = polygon[(i + 1) % polygon.VertexCount];

                if (
                    ahead > tolerance.EqualPoint
                    && ahead < reach - tolerance.EqualPoint
                    && !corner.IsEqualTo(fromPoint, tolerance)
                    && !corner.IsEqualTo(toPoint, tolerance)
                )
                {
                    aheads.Add(ahead);
                    candidates.Add(corner);
                }
            }

            int[] order = new int[aheads.Count];
            for (int i = 0; i < order.Length; i++)
            {
                order[i] = i;
            }

            Array.Sort(order, (x, y) =>
            {
                int byAhead = aheads[x].CompareTo(aheads[y]);
                return byAhead != 0 ? byAhead : x.CompareTo(y);
            });

            foreach (int index in order)
            {
                span.Add(candidates[index]);
            }

            span.Add(toPoint);

            return span;
        }

        /// <summary>
        /// Gets how far forward one position is from another around a closed curve.
        /// </summary>
        private static double Ahead(double difference, double perimeter)
        {
            if (perimeter <= 0.0)
            {
                return 0.0;
            }

            double ahead = difference % perimeter;

            return ahead < 0.0 ? ahead + perimeter : ahead;
        }

        #endregion

        #region Region by a closed volume

        /// <summary>
        /// Splits a polygon by a solid, using the default tolerance.
        /// </summary>
        public static bool TrySplitBy(
            GeoPolygon3 subject,
            GeoSolid3 cutter,
            out GeoPolygon3[] inside,
            out GeoPolygon3[] outside
        )
        {
            return TrySplitBy(subject, cutter, out inside, out outside, Tolerance.Global);
        }

        /// <summary>
        /// Splits a polygon by a solid, within a tolerance.
        /// </summary>
        /// <param name="subject">The region to cut.</param>
        /// <param name="cutter">The body to cut it by; its boundary must be closed.</param>
        /// <param name="inside">The pieces lying within the body.</param>
        /// <param name="outside">The pieces lying beyond it.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>false when the body does not divide the region.</returns>
        /// <remarks>
        /// This answers which part of a plate is embedded in a body and which part stands clear of it.
        /// <para>
        /// The region is cut by the plane of each face of the body in turn. That works because the surface
        /// of the body never leaves those planes, so once the region has been cut by all of them no piece
        /// can straddle the boundary, and a single sample decides each piece. The pieces are then joined
        /// back up where they agree.
        /// </para>
        /// <para>
        /// Cutting by every plane divides the region more finely than the body itself does, and joining the
        /// pieces afterwards recovers most but not always all of that: two pieces that ended up split by
        /// different planes can meet at a T-junction, which nothing joins. What comes back therefore covers
        /// each side exactly, but may be in more pieces than strictly necessary.
        /// </para>
        /// <para>
        /// A body with many faces means many cuts, so this is meant for cutting a plate against a member,
        /// not against a whole model. Planes that miss the region cost almost nothing, since a cut that
        /// separates nothing is rejected before any work is done.
        /// </para>
        /// </remarks>
        public static bool TrySplitBy(
            GeoPolygon3 subject,
            GeoSolid3 cutter,
            out GeoPolygon3[] inside,
            out GeoPolygon3[] outside,
            Tolerance tolerance
        )
        {
            if (subject == null)
            {
                throw new ArgumentNullException(nameof(subject));
            }

            if (cutter == null)
            {
                throw new ArgumentNullException(nameof(cutter));
            }

            inside = new GeoPolygon3[0];
            outside = new[] { subject };

            List<GeoPolygon3> pieces = new List<GeoPolygon3> { subject };

            foreach (GeoPlane3 plane in CollectFacePlanes(cutter, tolerance))
            {
                List<GeoPolygon3> divided = new List<GeoPolygon3>();

                foreach (GeoPolygon3 piece in pieces)
                {
                    if (TrySplitBy(piece, plane, out GeoPolygon3[] above, out GeoPolygon3[] below, tolerance))
                    {
                        divided.AddRange(above);
                        divided.AddRange(below);
                    }
                    else
                    {
                        divided.Add(piece);
                    }
                }

                pieces = divided;
            }

            List<GeoPolygon3> within = new List<GeoPolygon3>();
            List<GeoPolygon3> beyond = new List<GeoPolygon3>();

            foreach (GeoPolygon3 piece in pieces)
            {
                if (!TryGetInteriorPoint(piece, tolerance, out GeoPoint3 sample))
                {
                    // A sliver with no interior to sample carries no area either; dropping it would lose
                    // nothing, but keeping it on the outside preserves the promise that the pieces cover
                    // the subject.
                    beyond.Add(piece);
                    continue;
                }

                (Containment3.Contains(cutter, sample, tolerance) ? within : beyond).Add(piece);
            }

            if (within.Count == 0 || beyond.Count == 0)
            {
                inside = within.Count > 0 ? Rejoin(within, subject.Normal, tolerance) : new GeoPolygon3[0];
                outside = beyond.Count > 0 ? Rejoin(beyond, subject.Normal, tolerance) : new GeoPolygon3[0];
                return false;
            }

            inside = Rejoin(within, subject.Normal, tolerance);
            outside = Rejoin(beyond, subject.Normal, tolerance);
            return true;
        }

        /// <summary>
        /// Collects one plane per distinct flat surface of a body, its openings included.
        /// </summary>
        /// <remarks>
        /// Several faces of a body often share a plane, and a face and one facing the other way describe
        /// the same flat place. Cutting by each of them separately would divide the region again for no
        /// gain, so a plane already collected — in either direction — is not collected twice: one that stands
        /// within the planar tolerance of it over the body's box; see <see cref="IsOnePlaneOver"/>.
        /// </remarks>
        internal static List<GeoPlane3> CollectFacePlanes(GeoSolid3 solid, Tolerance tolerance)
        {
            List<GeoPlane3> planes = new List<GeoPlane3>();

            CollectFacePlanes(solid, solid.GetAabb(), tolerance, planes, null);

            return planes;
        }

        /// <summary>
        /// Adds the face planes of a body and of its openings to a running list, those not one plane over a region with a
        /// plane in it already, and where a list of reaches is given, the box of each face to the reach of its plane; see
        /// <see cref="AddPlane"/>.
        /// </summary>
        internal static void CollectFacePlanes(
            GeoSolid3 solid,
            GeoAabb3 region,
            Tolerance tolerance,
            List<GeoPlane3> planes,
            List<GeoAabb3> reach
        )
        {
            foreach (GeoFace3 face in solid.Faces)
            {
                AddPlane(face, region, tolerance, planes, reach);
            }

            foreach (GeoSolid3 opening in solid.Openings)
            {
                CollectFacePlanes(opening, region, tolerance, planes, reach);
            }
        }

        /// <summary>
        /// Adds the plane of a face to a list unless one in it already is one plane with it over a region, and where a list
        /// of reaches is given, the face's box to the reach of the plane it is taken for: the box of every face lying on it.
        /// </summary>
        /// <param name="face">The face.</param>
        /// <param name="region">The region over which two planes are one; see <see cref="IsOnePlaneOver"/>.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <param name="planes">The planes collected so far.</param>
        /// <param name="reach">The reach of each plane in <paramref name="planes"/>, in its order; null where it is not wanted.</param>
        internal static void AddPlane(
            GeoFace3 face,
            GeoAabb3 region,
            Tolerance tolerance,
            List<GeoPlane3> planes,
            List<GeoAabb3> reach
        )
        {
            GeoPlane3 plane = face.GetPlane();

            for (int i = 0; i < planes.Count; i++)
            {
                if (IsOnePlaneOver(planes[i], plane, region, tolerance))
                {
                    if (reach != null)
                    {
                        reach[i] = reach[i].Union(face.GetAabb());
                    }

                    return;
                }
            }

            planes.Add(plane);
            reach?.Add(face.GetAabb());
        }

        /// <summary>
        /// Whether two planes are one flat place over a region, either way round: every corner of the region's box as far
        /// from the one as from the other, within the planar tolerance.
        /// </summary>
        /// <remarks>
        /// Two planes whose normals agree within the tolerance and that pass through one point are one plane only near
        /// that point: the face of a slab running from the corner of another along its side, turned 0.32 milliradians
        /// from it, stood 5.8 off it 18 m on, and taken for it was never cut along; the slab the two share a wedge of took
        /// none of it from the other. How far apart two planes stand is linear in the point, so over a box it is
        /// greatest at a corner, and the corners settle it.
        /// </remarks>
        internal static bool IsOnePlaneOver(GeoPlane3 one, GeoPlane3 other, GeoAabb3 region, Tolerance tolerance)
        {
            if (region.IsEmpty)
            {
                return one.IsEqualTo(other, tolerance) || one.IsEqualTo(other.Flip(), tolerance);
            }

            bool same = true;
            bool turned = true;

            foreach (GeoPoint3 corner in region.GetCorners())
            {
                double a = one.SignedDistanceTo(corner);
                double b = other.SignedDistanceTo(corner);
                same = same && Math.Abs(a - b) <= tolerance.EqualPlanar;
                turned = turned && Math.Abs(a + b) <= tolerance.EqualPlanar;

                if (!same && !turned)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Finds a point strictly inside a polygon.
        /// </summary>
        /// <remarks>
        /// The centroid of a concave polygon can fall outside it, so it cannot be trusted as a sample. The
        /// triangles the polygon fans into are tried instead, and each candidate is checked against the
        /// polygon before it is accepted — for a concave polygon some of those triangles reach outside as
        /// well, and only the ones that do not are of any use.
        /// </remarks>
        private static bool TryGetInteriorPoint(GeoPolygon3 polygon, Tolerance tolerance, out GeoPoint3 point)
        {
            point = polygon[0];

            foreach (GeoTriangle3 triangle in polygon.Triangulate())
            {
                if (triangle.IsDegenerateByArea(tolerance))
                {
                    continue;
                }

                GeoPoint3 candidate = triangle.Centroid;

                if (Containment3.Locate(polygon, candidate, tolerance) == PointLocation.Inside)
                {
                    point = candidate;
                    return true;
                }
            }

            GeoPoint3 centroid = polygon.Centroid;

            if (Containment3.Locate(polygon, centroid, tolerance) == PointLocation.Inside)
            {
                point = centroid;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Joins the pieces of one side back together wherever they touch.
        /// </summary>
        private static GeoPolygon3[] Rejoin(List<GeoPolygon3> pieces, GeoVector3 orientation, Tolerance tolerance)
        {
            if (pieces.Count < 2)
            {
                return pieces.ToArray();
            }

            List<GeoFace3> faces = new List<GeoFace3>();

            foreach (GeoPolygon3 piece in pieces)
            {
                faces.Add(new GeoFace3(piece));
            }

            GeoFace3[] merged = Merge3.CoplanarFaces(faces, tolerance);

            List<GeoPolygon3> boundaries = new List<GeoPolygon3>();

            foreach (GeoFace3 face in merged)
            {
                // A merged piece with a hole cannot be given back as a plain polygon, so that group is left
                // as the pieces it came from rather than losing the hole.
                if (face.Holes.Count > 0)
                {
                    return pieces.ToArray();
                }

                boundaries.Add(face.Boundary);
            }

            return boundaries.ToArray();
        }

        #endregion
    }
}
