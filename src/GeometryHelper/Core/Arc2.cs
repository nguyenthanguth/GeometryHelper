using System;
using System.Collections.Generic;
using GeometryHelper.Enums;
using GeometryHelper.Geometry;

namespace GeometryHelper.Core
{
    /// <summary>
    /// What can be asked of an arc: where a point falls on it, how far a shape is from it, and where it
    /// meets a segment, a circle or another arc.
    /// <para>
    /// An arc is part of a circle, so every answer here is the circle's answer kept only where the arc
    /// actually reaches. A crossing beyond the ends of the arc belongs to the circle, not to the arc, and
    /// is left out; a point off the ends is measured to whichever end is nearer.
    /// </para>
    /// </summary>
    public static partial class Arc2
    {
        #region Projection and distance

        /// <summary>
        /// Gets the point of an arc closest to a point, using the default tolerance.
        /// </summary>
        public static GeoPoint2 ProjectToArc(GeoArc2 arc, GeoPoint2 point) =>
            ProjectToArc(arc, point, Tolerance.Global);

        /// <summary>
        /// Gets the point of an arc closest to a point, within a tolerance.
        /// </summary>
        /// <remarks>
        /// A point within the tolerance of the centre of an arc is read as at the centre, which has no direction, and
        /// is carried to the arc's start; the distance to the point is the exact one, so the line can be longer than
        /// it, by at most twice the point's offset from the centre. At a tolerance of a thousandth, the point (0,
        /// -0.0009) and the arc of radius 50 about the origin from (-50, 0) to (50, 0) through (0, -50): the closest
        /// point is (-50, 0), 50.00000001 away, where the distance is 49.9991.
        /// </remarks>
        /// <param name="arc">The arc.</param>
        /// <param name="point">The point; it does not have to lie on the arc.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>The point of the arc closest to the given point, which is one of its ends when the point falls beyond them.</returns>
        public static GeoPoint2 ProjectToArc(GeoArc2 arc, GeoPoint2 point, Tolerance tolerance)
        {
            return arc.GetPointAtParameter(arc.GetParameterAtPoint(point, tolerance));
        }

        /// <summary>
        /// Gets the distance from an arc to a point, using the default tolerance.
        /// </summary>
        public static double DistanceTo(GeoArc2 arc, GeoPoint2 point) => DistanceTo(arc, point, Tolerance.Global);

        /// <summary>
        /// Gets the distance from an arc to a point, within a tolerance.
        /// </summary>
        /// <remarks>
        /// The distance is the exact one, and the tolerance changes nothing in it: a point at the centre of the arc is as far
        /// from it as any other, and a point near the centre is not carried to the arc's start. The arc of radius 50 from
        /// (-50, 0) to (50, 0) through (0, 50) is 49.9991 from (0, -0.0009), at a tolerance of a thousandth. The projection
        /// <see cref="ProjectToArc(GeoArc2, GeoPoint2, Tolerance)"/> keeps that snap.
        /// </remarks>
        public static double DistanceTo(GeoArc2 arc, GeoPoint2 point, Tolerance tolerance)
        {
            return point.DistanceTo(ProjectToArc(arc, point, Exactly));
        }

        /// <summary>
        /// Gets the distance between an arc and a segment, using the default tolerance.
        /// </summary>
        public static double DistanceTo(GeoArc2 arc, GeoLine2 line) => DistanceTo(arc, line, Tolerance.Global);

        /// <summary>
        /// Gets the distance between an arc and a segment, within a tolerance.
        /// </summary>
        /// <param name="arc">The arc.</param>
        /// <param name="line">The segment.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>Nought only where they truly meet, otherwise the gap, measured exactly.</returns>
        /// <remarks>
        /// The nearest pair is either at an end of one of them, or where the segment runs straight at the
        /// centre of the arc. Both are checked, so the answer is exact rather than sampled. A segment ending 0.0005 above
        /// the top of the arc of radius 50 about the origin is 0.0005 from it, whatever the tolerance; the tolerance only
        /// reads a segment no longer than itself as its start point, and an arc bowing less than its own rounding as its
        /// chord. The place facing the centre counts however near the centre the segment passes: at a hundredth, the half
        /// circle of radius 0.004 below the origin is 0.004 from the segment along y = -0.008, not the 0.008 of its ends.
        /// </remarks>
        public static double DistanceTo(GeoArc2 arc, GeoLine2 line, Tolerance tolerance) => Gap(arc, line, tolerance);

        /// <summary>
        /// Gets the distance between two arcs, using the default tolerance.
        /// </summary>
        public static double DistanceTo(GeoArc2 first, GeoArc2 second) => DistanceTo(first, second, Tolerance.Global);

        /// <summary>
        /// Gets the distance between two arcs, within a tolerance.
        /// </summary>
        /// <param name="first">The first arc.</param>
        /// <param name="second">The second arc.</param>
        /// <param name="tolerance">The tolerance, taken so that this reads like every other pair; it changes nothing here.</param>
        /// <returns>Nought only where they truly meet, otherwise the gap, measured exactly.</returns>
        /// <remarks>
        /// The nearest pair is either at an end of one of them, or on the line joining the two centres,
        /// where two full circles are nearest. Both are checked. The upper half of the circle of radius 50 about the
        /// origin, with its top at (0, 50), and the lower half of the circle of radius 50 about (0, 100.0005), with its
        /// bottom at (0, 50.0005), are 0.0005 apart whatever the tolerance; two arcs of one radius that cross 5E-6 of a
        /// radian inside both their ends are nought apart.
        /// </remarks>
        public static double DistanceTo(GeoArc2 first, GeoArc2 second, Tolerance tolerance) => Gap(first, second);

        #endregion

        #region Containment

        /// <summary>
        /// Gets the distance between an arc and a circle.
        /// </summary>
        public static double DistanceTo(GeoArc2 arc, GeoCircle2 circle) => DistanceTo(arc, circle, Tolerance.Global);

        /// <summary>
        /// Gets the distance between an arc and a circle, within a tolerance.
        /// </summary>
        /// <remarks>
        /// The circle is read as the disc it bounds, as every closed shape is by <c>DistanceTo</c>: an arc lying
        /// inside it, or crossing its rim, is nought away. Beyond it the nearest point of the disc lies on the
        /// rim straight towards the centre, so the distance is how near the arc comes to the centre, less the
        /// radius. It was measured to the rim as one arc to another, so an arc inside a disc of radius a
        /// hundred was seventy away while <c>CollidesWith</c> said the two touched.
        /// <see cref="GetShortestLineTo(GeoArc2, GeoCircle2, Tolerance)"/> still runs rim to rim.
        /// </remarks>
        public static double DistanceTo(GeoArc2 arc, GeoCircle2 circle, Tolerance tolerance)
        {
            // The centre is measured with no snapping: a centre within the point tolerance of the arc's own would be taken for
            // the arc's start, though every point of a concentric arc is as far from it as any other.
            return Math.Max(0.0, DistanceTo(arc, circle.Center, Exactly) - circle.Radius);
        }

        /// <summary>
        /// Gets a circle as the arc that sweeps a whole turn round it.
        /// </summary>
        internal static GeoArc2 AsArc(GeoCircle2 circle) => new GeoArc2(circle.Center, circle.Radius, 0.0, 0.0);

        /// <summary>
        /// Determines whether a point lies on an arc, using the default tolerance.
        /// </summary>
        public static bool IsPointOn(GeoArc2 arc, GeoPoint2 point) => IsPointOn(arc, point, Tolerance.Global);

        /// <summary>
        /// Determines whether a point lies on an arc, within a tolerance.
        /// </summary>
        /// <param name="arc">The arc.</param>
        /// <param name="point">The point.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true if the point lies on the arc, not merely on the circle carrying it; otherwise, false.</returns>
        public static bool IsPointOn(GeoArc2 arc, GeoPoint2 point, Tolerance tolerance)
        {
            return DistanceTo(arc, point, tolerance) <= tolerance.EqualPoint;
        }

        /// <summary>
        /// Says where a point sits relative to an arc, using the default tolerance.
        /// </summary>
        public static PointLocation Locate(GeoArc2 arc, GeoPoint2 point) => Locate(arc, point, Tolerance.Global);

        /// <summary>
        /// Says where a point sits relative to an arc, within a tolerance.
        /// </summary>
        /// <returns><see cref="PointLocation.OnSide"/> when the point lies on the arc; otherwise <see cref="PointLocation.OutSide"/>.</returns>
        /// <remarks>
        /// An arc is a curve, so it encloses nothing and never answers <see cref="PointLocation.Inside"/>,
        /// as every other curve in the library behaves.
        /// </remarks>
        public static PointLocation Locate(GeoArc2 arc, GeoPoint2 point, Tolerance tolerance)
        {
            return IsPointOn(arc, point, tolerance) ? PointLocation.OnSide : PointLocation.OutSide;
        }

        #endregion

        #region Intersection

        /// <summary>
        /// Finds where an arc meets a segment, using the default tolerance.
        /// </summary>
        public static bool TryIntersectWith(GeoArc2 arc, GeoLine2 line, out GeoPoint2[] intersections)
        {
            return TryIntersectWith(arc, line, out intersections, Tolerance.Global);
        }

        /// <summary>
        /// Finds where an arc meets a segment, within a tolerance.
        /// </summary>
        /// <param name="arc">The arc.</param>
        /// <param name="line">The segment.</param>
        /// <param name="intersections">The crossings, empty when there are none.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true if they meet at least once; otherwise, false.</returns>
        /// <remarks>
        /// The circle carrying the arc may be met where the arc itself does not reach, and those crossings
        /// are left out. A segment that meets the arc nowhere so still touches it where it comes within the point
        /// tolerance of it, exactly where <see cref="Collision2.CollidesWith(GeoLine2, GeoArc2, Tolerance)"/> says they
        /// collide: once, at the foot of the perpendicular from the centre when its line runs inside the rim within the
        /// tolerance of it, the foot is on the segment and the arc holds it, else at the point of the segment nearest the
        /// arc. At a tolerance of 0.001, a segment ending 0.0002 from the end of an arc, its line 0.0002 inside the rim,
        /// touches the arc at that end of the segment; and the arc of radius 50 about (0, 50.0002) starting 0.0045
        /// radians past its bottom, at (0.2249992, 0.0007062), touches the segment along the x axis below that start,
        /// though its circle passes the segment where the arc does not reach.
        /// <para>
        /// A segment or an arc with a coordinate or an angle that is not a finite number meets nothing, and the answer is
        /// false: the arc from (200, 0) to (NaN, 0) threw "A radius has to be a number".
        /// </para>
        /// </remarks>
        public static bool TryIntersectWith(
            GeoArc2 arc,
            GeoLine2 line,
            out GeoPoint2[] intersections,
            Tolerance tolerance
        )
        {
            if (
                !line.IsValid
                || !arc.Center.IsValid
                || !Guard.IsFinite(arc.Radius)
                || !Guard.IsFinite(arc.StartAngle)
                || !Guard.IsFinite(arc.SweptAngle)
            )
            {
                intersections = Array.Empty<GeoPoint2>();
                return false;
            }

            return TryIntersectWith(arc, line, out intersections, tolerance, true);
        }

        /// <summary>
        /// Finds where an arc meets a segment, within a tolerance, with or without the touches of a segment that comes
        /// within the tolerance of the arc away from where its line crosses the circle.
        /// </summary>
        /// <param name="arc">The arc.</param>
        /// <param name="line">The segment.</param>
        /// <param name="intersections">The crossings, empty when there are none.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <param name="touches">
        /// true for <see cref="TryIntersectWith(GeoArc2, GeoLine2, out GeoPoint2[], Tolerance)"/>; false for the crossings
        /// an offset cuts its pieces at, read as they were before: a segment that meets the arc nowhere touches it only
        /// where its line runs within the tolerance inside the rim.
        /// </param>
        internal static bool TryIntersectWith(
            GeoArc2 arc,
            GeoLine2 line,
            out GeoPoint2[] intersections,
            Tolerance tolerance,
            bool touches
        )
        {
            if (TryChord(arc, out GeoLine2 chord))
            {
                if (!arc.IsValid || !line.IsValid)
                {
                    intersections = Array.Empty<GeoPoint2>();
                    return false;
                }

                if (Intersection2.TryCross(chord, false, line, true, out GeoPoint2 crossing, tolerance))
                {
                    intersections = new[] { crossing };
                    return true;
                }

                if (touches && Distance2.DistanceToSide(chord, line, tolerance) <= tolerance.EqualPoint)
                {
                    GeoLine2 pair = Projection2.GetShortestLineTo(chord, line, tolerance);
                    if (pair.EndPoint.IsValid)
                    {
                        intersections = new[] { pair.EndPoint };
                        return true;
                    }
                }

                intersections = Array.Empty<GeoPoint2>();
                return false;
            }

            Intersection2.TryIntersectWith(arc.GetCircle(), line, out GeoPoint2[] onCircle, tolerance, touches);

            if (KeepWhatTheArcsReach(onCircle, arc, null, tolerance, out intersections))
            {
                return true;
            }

            return TryTouch(arc, line, tolerance, touches, out intersections);
        }

        /// <summary>
        /// Finds the one point where a segment that meets an arc nowhere touches it, coming within the point tolerance of
        /// it: at the foot of the perpendicular from the centre when the segment's line runs inside the rim within the
        /// tolerance of it, the foot is on the segment and the arc holds it, else at the point of the segment nearest the
        /// arc. None when the segment does not come within the tolerance of the arc, nor, without the touches, when its
        /// line does not run inside the rim within the tolerance of it.
        /// </summary>
        private static bool TryTouch(
            GeoArc2 arc,
            GeoLine2 line,
            Tolerance tolerance,
            bool touches,
            out GeoPoint2[] intersections
        )
        {
            intersections = Array.Empty<GeoPoint2>();

            GeoVector2 d = line.Direction;
            double dLength = d.Length;

            if (dLength <= tolerance.EqualPoint)
            {
                return false;
            }

            // The foot of the perpendicular, read as Intersection2 reads it.
            double centerParameter = line.StartPoint.GetVectorTo(arc.Center).DotProduct(d) / (dLength * dLength);
            double centerDistance = Distance2.DistanceTo(arc.Center, line.GetPointAtParameter(centerParameter));

            if (centerDistance < arc.Radius && centerDistance >= arc.Radius - tolerance.EqualPoint)
            {
                GeoLine2 nearest = NearestPair(arc, line, tolerance);

                if (nearest.Length <= tolerance.EqualPoint)
                {
                    double parameterTolerance = tolerance.EqualPoint / dLength;

                    if (centerParameter >= -parameterTolerance && centerParameter <= 1.0 + parameterTolerance)
                    {
                        GeoPoint2 foot = line.GetPointAtParameter(Math.Max(0.0, Math.Min(1.0, centerParameter)));

                        if (IsPointOn(arc, foot, tolerance))
                        {
                            intersections = new[] { foot };
                            return true;
                        }
                    }

                    intersections = new[] { nearest.EndPoint };
                    return true;
                }
            }

            // A segment whose line passes more than twice the tolerance outside the circle, or whose ends lie both that far
            // inside it, is clear of the whole circle, as the collision's own test reads it.
            double inside = arc.Radius - 2.0 * tolerance.EqualPoint;

            if (
                !touches
                || centerDistance > arc.Radius + 2.0 * tolerance.EqualPoint
                || (
                    inside > 0.0
                    && Distance2.GetDistanceSquaredTo(arc.Center, line.StartPoint) < inside * inside
                    && Distance2.GetDistanceSquaredTo(arc.Center, line.EndPoint) < inside * inside
                )
            )
            {
                return false;
            }

            // The two come within the tolerance only at an end of the segment near the rim where the arc sweeps, an end of
            // the arc near the segment, or the foot of the perpendicular where the line runs near the rim; with none of
            // them within twice the tolerance, nothing is measured. An arc read as its chord is measured to the chord.
            double reach = 2.0 * tolerance.EqualPoint;

            if (
                Math.Abs(centerDistance - arc.Radius) > reach
                && !(
                    Math.Abs(Distance2.DistanceTo(arc.Center, line.StartPoint) - arc.Radius) <= reach
                    && Sweeps(arc, line.StartPoint)
                )
                && !(
                    Math.Abs(Distance2.DistanceTo(arc.Center, line.EndPoint) - arc.Radius) <= reach
                    && Sweeps(arc, line.EndPoint)
                )
                && !TryChord(arc, out _)
                && Distance2.DistanceTo(line, arc.StartPoint, Exactly) > reach
                && Distance2.DistanceTo(line, arc.EndPoint, Exactly) > reach
            )
            {
                return false;
            }

            if (Gap(arc, line, tolerance) <= tolerance.EqualPoint)
            {
                intersections = new[] { NearestPair(arc, line, tolerance, Exactly).EndPoint };
                return true;
            }

            return false;
        }

        /// <summary>
        /// Finds where an arc meets a circle, using the default tolerance.
        /// </summary>
        public static bool TryIntersectWith(GeoArc2 arc, GeoCircle2 circle, out GeoPoint2[] intersections)
        {
            return TryIntersectWith(arc, circle, out intersections, Tolerance.Global);
        }

        /// <summary>
        /// Finds where an arc meets a circle, within a tolerance.
        /// </summary>
        public static bool TryIntersectWith(
            GeoArc2 arc,
            GeoCircle2 circle,
            out GeoPoint2[] intersections,
            Tolerance tolerance
        )
        {
            Intersection2.TryIntersectWith(arc.GetCircle(), circle, out GeoPoint2[] onCircle, tolerance);

            return KeepWhatTheArcsReach(onCircle, arc, null, tolerance, out intersections);
        }

        /// <summary>
        /// Finds where two arcs meet, using the default tolerance.
        /// </summary>
        public static bool TryIntersectWith(GeoArc2 first, GeoArc2 second, out GeoPoint2[] intersections)
        {
            return TryIntersectWith(first, second, out intersections, Tolerance.Global);
        }

        /// <summary>
        /// Finds where two arcs meet, within a tolerance.
        /// </summary>
        /// <param name="first">The first arc.</param>
        /// <param name="second">The second arc.</param>
        /// <param name="intersections">The crossings, empty when there are none.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true if they meet at least once; otherwise, false.</returns>
        /// <remarks>
        /// A crossing counts only where both arcs reach it, so two arcs of the same circle that do not
        /// overlap have none even though their circles are everywhere the same. The crossings do not depend on which arc
        /// is asked first, however flat one of them is: the edge 100 long of bulge 1E-7 from (0, 0) to (100, 0), an arc
        /// of radius 2.5E8, crosses the arc of radius 40 about (50, 30) from 3.4 radians sweeping 1.6 at (23.54249, 0)
        /// either way round.
        /// </remarks>
        public static bool TryIntersectWith(
            GeoArc2 first,
            GeoArc2 second,
            out GeoPoint2[] intersections,
            Tolerance tolerance
        )
        {
            Intersection2.TryIntersectWith(first.GetCircle(), second.GetCircle(), out GeoPoint2[] onCircles, tolerance);

            return KeepWhatTheArcsReach(onCircles, first, second, tolerance, out intersections);
        }

        /// <summary>
        /// Gets where an arc meets a segment, using the default tolerance.
        /// </summary>
        public static GeoPoint2[] GetIntersections(GeoArc2 arc, GeoLine2 line)
        {
            TryIntersectWith(arc, line, out GeoPoint2[] intersections);
            return intersections;
        }

        /// <summary>
        /// Gets where an arc meets a segment, within a tolerance.
        /// </summary>
        public static GeoPoint2[] GetIntersections(GeoArc2 arc, GeoLine2 line, Tolerance tolerance)
        {
            TryIntersectWith(arc, line, out GeoPoint2[] intersections, tolerance);
            return intersections;
        }

        /// <summary>
        /// Gets where an arc meets a circle, using the default tolerance.
        /// </summary>
        public static GeoPoint2[] GetIntersections(GeoArc2 arc, GeoCircle2 circle)
        {
            TryIntersectWith(arc, circle, out GeoPoint2[] intersections);
            return intersections;
        }

        /// <summary>
        /// Gets where an arc meets a circle, within a tolerance.
        /// </summary>
        public static GeoPoint2[] GetIntersections(GeoArc2 arc, GeoCircle2 circle, Tolerance tolerance)
        {
            TryIntersectWith(arc, circle, out GeoPoint2[] intersections, tolerance);
            return intersections;
        }

        /// <summary>
        /// Gets where two arcs meet, using the default tolerance.
        /// </summary>
        public static GeoPoint2[] GetIntersections(GeoArc2 first, GeoArc2 second)
        {
            TryIntersectWith(first, second, out GeoPoint2[] intersections);
            return intersections;
        }

        /// <summary>
        /// Gets where two arcs meet, within a tolerance.
        /// </summary>
        public static GeoPoint2[] GetIntersections(GeoArc2 first, GeoArc2 second, Tolerance tolerance)
        {
            TryIntersectWith(first, second, out GeoPoint2[] intersections, tolerance);
            return intersections;
        }

        #endregion

        #region Splitting

        /// <summary>
        /// Splits an arc at a normalized parameter, using the default tolerance.
        /// </summary>
        public static bool TrySplitAt(GeoArc2 arc, double parameter, out GeoArc2[] pieces) =>
            TrySplitAt(arc, parameter, out pieces, Tolerance.Global);

        /// <summary>
        /// Splits an arc at a normalized parameter, within a tolerance.
        /// </summary>
        /// <param name="arc">The arc to cut.</param>
        /// <param name="parameter">Where to cut it, from 0 at its start to 1 at its end.</param>
        /// <param name="pieces">The pieces in order along the arc, or the arc whole when the method returns false.</param>
        /// <param name="tolerance">The tolerance: a cut within it of either end leaves the arc whole.</param>
        /// <returns>true if the arc was cut in two; otherwise, false.</returns>
        /// <remarks>
        /// At a tolerance of nought a cut within a rounding of an end is a cut at the end: the arc of radius 100 sweeping 1
        /// radian from 0.063, cut at 0.9999999999999999, is left whole, where its pieces would be the arc and a whole turn.
        /// </remarks>
        public static bool TrySplitAt(GeoArc2 arc, double parameter, out GeoArc2[] pieces, Tolerance tolerance)
        {
            double atEnds = tolerance.EqualPoint / Math.Max(arc.Length, tolerance.EqualPoint);

            if (double.IsNaN(parameter) || parameter <= atEnds || parameter >= 1.0 - atEnds || !arc.Center.IsValid)
            {
                pieces = new[] { arc };
                return false;
            }

            double cutAngle = arc.StartAngle + arc.SweptAngle * parameter;
            double before = Math.Abs(cutAngle - arc.StartAngle);
            double after = Math.Abs(arc.StartAngle + arc.SweptAngle - cutAngle);

            // Each piece is built from two angles, and two equal angles are a whole turn, two more than a turn apart a hair
            // of one. Within the rounding of an end, which only a tolerance of nought lets through, the cut can land on the
            // end, or more than a turn from the other end of a whole turn: the arc of 1 radian from 0.063, cut one rounding
            // short of its end, came apart into the arc and a whole turn. A cut there is a cut at the end.
            if (!(before > 0.0 && before < 2.0 * Math.PI && after > 0.0 && after < 2.0 * Math.PI))
            {
                pieces = new[] { arc };
                return false;
            }

            pieces = new[]
            {
                new GeoArc2(arc.Center, arc.Radius, arc.StartAngle, cutAngle, arc.IsClockwise),
                new GeoArc2(arc.Center, arc.Radius, cutAngle, arc.StartAngle + arc.SweptAngle, arc.IsClockwise),
            };

            return true;
        }

        /// <summary>
        /// Splits an arc at the point of it nearest a point, using the default tolerance.
        /// </summary>
        public static bool TrySplitAt(GeoArc2 arc, GeoPoint2 point, out GeoArc2[] pieces) =>
            TrySplitAt(arc, point, out pieces, Tolerance.Global);

        /// <summary>
        /// Splits an arc at the point of it nearest a point, within a tolerance.
        /// </summary>
        /// <param name="arc">The arc to cut.</param>
        /// <param name="point">Where to cut it; a point off the arc cuts at the point of the arc nearest it.</param>
        /// <param name="pieces">The pieces in order along the arc, or the arc whole when the method returns false.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true if the arc was cut in two; otherwise, false.</returns>
        public static bool TrySplitAt(GeoArc2 arc, GeoPoint2 point, out GeoArc2[] pieces, Tolerance tolerance)
        {
            return TrySplitAt(arc, arc.GetParameterAtPoint(point, tolerance), out pieces, tolerance);
        }

        #endregion

        #region Shortest line

        /// <summary>
        /// Gets the shortest segment joining an arc to a point, using the default tolerance.
        /// </summary>
        public static GeoLine2 GetShortestLineTo(GeoArc2 arc, GeoPoint2 point) =>
            GetShortestLineTo(arc, point, Tolerance.Global);

        /// <summary>
        /// Gets the shortest segment joining an arc to a point, within a tolerance.
        /// </summary>
        /// <remarks>
        /// A point within the tolerance of the centre of an arc is read as at the centre, which has no direction, and
        /// is carried to the arc's start; the distance to the point is the exact one, so the line can be longer than
        /// it, by at most twice the point's offset from the centre. At a tolerance of a thousandth, the point (0,
        /// -0.0009) and the arc of radius 50 about the origin from (-50, 0) to (50, 0) through (0, -50): the closest
        /// point is (-50, 0), 50.00000001 away, where the distance is 49.9991.
        /// </remarks>
        /// <param name="arc">The arc.</param>
        /// <param name="point">The point.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>A segment leaving the arc and ending at <paramref name="point"/>.</returns>
        public static GeoLine2 GetShortestLineTo(GeoArc2 arc, GeoPoint2 point, Tolerance tolerance)
        {
            return new GeoLine2(ProjectToArc(arc, point, tolerance), point);
        }

        /// <summary>
        /// Gets the shortest segment joining an arc to a straight segment, using the default tolerance.
        /// </summary>
        public static GeoLine2 GetShortestLineTo(GeoArc2 arc, GeoLine2 line) =>
            GetShortestLineTo(arc, line, Tolerance.Global);

        /// <summary>
        /// Gets the shortest segment joining an arc to a straight segment, within a tolerance.
        /// </summary>
        /// <param name="arc">The arc.</param>
        /// <param name="line">The segment.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>A segment leaving the arc and landing on <paramref name="line"/>, of no length at all where the two cross.</returns>
        /// <remarks>
        /// The candidates are the ones <see cref="DistanceTo(GeoArc2, GeoLine2, Tolerance)"/> already
        /// weighs &#8212; an end of one against the other, and the place where the segment runs straight at
        /// the centre &#8212; so this hands back the pair that measurement was of, and its length is that
        /// same distance rather than anything sampled. The exception is a touch: where the two come within the point
        /// tolerance, this reads them as meeting and hands back a segment of no length, as the line to cut and extend
        /// by, where the distance is the gap.
        /// </remarks>
        public static GeoLine2 GetShortestLineTo(GeoArc2 arc, GeoLine2 line, Tolerance tolerance)
        {
            if (Stub2.ReadsAsStart(line, tolerance))
            {
                return ShortestLineToStub(arc, line, tolerance);
            }

            if (TryIntersectWith(arc, line, out GeoPoint2[] meetings, tolerance) && meetings.Length > 0)
            {
                return new GeoLine2(meetings[0], meetings[0]);
            }

            return NearestPair(arc, line, tolerance);
        }

        /// <summary>
        /// Gets the shortest segment joining an arc to a segment read as its start: the one to the segment as it is where
        /// it truly meets the arc, otherwise the one to its start.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static GeoLine2 ShortestLineToStub(GeoArc2 arc, GeoLine2 line, Tolerance tolerance) =>
            Stub2.Nearest(
                line,
                GetShortestLineTo(arc, line, Stub2.AsItIs(line, tolerance)),
                GetShortestLineTo(arc, line.StartPoint, tolerance)
            );

        /// <summary>
        /// A tolerance of nought, for measuring with no slack.
        /// </summary>
        private static Tolerance Exactly => default(Tolerance);

        /// <summary>
        /// Gets the exact distance between an arc and a segment: nought only where they truly meet.
        /// </summary>
        /// <remarks>
        /// <see cref="DistanceTo(GeoArc2, GeoLine2, Tolerance)"/> used to read nought wherever they came within the point
        /// tolerance, as its crossing test does; this one reads the gap however small, and a crossing however short
        /// the segment. A segment ending 0.0005 off an arc is 0.0005 from it.
        /// </remarks>
        internal static double Gap(GeoArc2 arc, GeoLine2 line) => Gap(arc, line, Exactly);

        /// <summary>
        /// Gets the exact distance between an arc and a segment, a segment no longer than the tolerance read as its start
        /// point where it does not cross the arc.
        /// </summary>
        internal static double Gap(GeoArc2 arc, GeoLine2 line, Tolerance tolerance)
        {
            if (TryChord(arc, out GeoLine2 chord))
            {
                // The chord is the arc's own side, however short; only the segment is read as its start point.
                return Distance2.DistanceToSide(chord, line, tolerance);
            }

            return Bowed(arc, line, tolerance);
        }

        /// <summary>
        /// Gets the exact distance between an arc that bows, one <see cref="TryChord"/> does not read as its chord, and a
        /// segment.
        /// </summary>
        internal static double Bowed(GeoArc2 arc, GeoLine2 line, Tolerance tolerance)
        {
            if (Meets(arc, line))
            {
                return 0.0;
            }

            if (Stub2.ReadsAsStart(line, tolerance))
            {
                return BowedToStub(arc, line);
            }

            return NearestPair(arc, line, tolerance, Exactly).Length;
        }

        /// <summary>
        /// Gets the exact distance between an arc that bows and a segment read as its start, which crosses it nowhere: a
        /// segment too short to have a direction is its start, unless it meets the arc within the rounding.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static double BowedToStub(GeoArc2 arc, GeoLine2 line) =>
            Stub2.Meets(NearestPair(arc, line, Exactly, Exactly).Length, line)
                ? 0.0
                : DistanceTo(arc, line.StartPoint, Exactly);

        /// <summary>
        /// Gets the exact distance between two arcs: nought only where they truly meet.
        /// </summary>
        /// <remarks>
        /// Where the circles cross, the crossings are solved for directly and each is kept where both arcs sweep
        /// through it, with no slack at the ends. Otherwise the nearest pair is an end of one against the other arc, or a
        /// point of each on the line joining the centres, all of which are weighed. An arc bowing less than its own rounding
        /// is read as its chord.
        /// </remarks>
        internal static double Gap(GeoArc2 first, GeoArc2 second)
        {
            if (TryChord(first, out GeoLine2 chord))
            {
                return Gap(second, chord);
            }

            if (TryChord(second, out chord))
            {
                return Gap(first, chord);
            }

            if (Meets(first, second))
            {
                return 0.0;
            }

            double best = Math.Min(
                Math.Min(DistanceTo(first, second.StartPoint, Exactly), DistanceTo(first, second.EndPoint, Exactly)),
                Math.Min(DistanceTo(second, first.StartPoint, Exactly), DistanceTo(second, first.EndPoint, Exactly))
            );

            GeoVector2 betweenCenters = first.Center.GetVectorTo(second.Center);
            double apart = betweenCenters.Length;

            if (apart > 0.0)
            {
                GeoVector2 unit = betweenCenters.Multiply(1.0 / apart);

                // Two whole circles are nearest and furthest at points on the line joining their centres: facing each other
                // when the circles lie apart, on the same side when one lies inside the other. All four pairings are
                // weighed, each point clamped onto its own arc: an arc that does not reach that far round is nearest at an
                // end instead, and every end is weighed above.
                foreach (int sideFirst in new[] { 1, -1 })
                {
                    foreach (int sideSecond in new[] { 1, -1 })
                    {
                        GeoPoint2 onFirst = first.Center.Add(unit.Multiply(sideFirst * first.Radius));
                        GeoPoint2 onSecond = second.Center.Add(unit.Multiply(sideSecond * second.Radius));

                        best = Math.Min(
                            best,
                            ProjectToArc(first, onFirst, Exactly).DistanceTo(ProjectToArc(second, onSecond, Exactly))
                        );
                    }
                }
            }

            return best;
        }

        /// <summary>
        /// Gets the chord of an arc that bows less off it than its own points are known to, which reads as the arc.
        /// </summary>
        private static bool TryChord(GeoArc2 arc, out GeoLine2 chord)
        {
            double sweep = Math.Abs(arc.SweptAngle);

            // The sag of the arc, 2 r sin(sweep / 4) squared, is at least 0.8 times r sweep squared over 8 up to a half turn,
            // so an arc that bows plainly more than its rounding is settled without the sine.
            if (
                sweep <= Math.PI
                && 0.1 * arc.Radius * sweep * sweep
                    <= (Math.Abs(arc.Center.X) + Math.Abs(arc.Center.Y) + arc.Radius) * FlatFraction
            )
            {
                // Half the sweep's sine squared, twice, is the sag from the chord without cancelling.
                double quarter = Math.Sin(arc.SweptAngle * 0.25);
                double sag = 2.0 * arc.Radius * quarter * quarter;

                if (IsFlat(sag, arc.Center, arc.Radius))
                {
                    chord = new GeoLine2(arc.StartPoint, arc.EndPoint);
                    return true;
                }
            }

            chord = default(GeoLine2);
            return false;
        }

        /// <summary>
        /// Determines whether an arc bows so little off its chord that the chord is read for it: its sag at most 2.5 parts
        /// in 1E16 of how far its centre and its radius reach from the origin.
        /// </summary>
        /// <remarks>
        /// An arc kept as its centre and radius places its points through the centre, within up to 2.4 parts in 1E16 of that
        /// reach of where they are, and the circle test squares numbers that large: an arc 1 000 long bowing a trillionth,
        /// of radius 2.5E14, met a segment 0.002 off it. Where it bows no more than that, the chord is no further from the
        /// arc than the centre route's own rounding, so it is read in its place, and is exact. A bulge of a ten-millionth
        /// over a chord of 100, which bows 5E-7 on a radius of 2.5E8, is not read so: the centre route is the better there.
        /// </remarks>
        internal static bool IsFlat(double sag, GeoPoint2 center, double radius) =>
            sag <= (Math.Abs(center.X) + Math.Abs(center.Y) + radius) * FlatFraction;

        /// <summary>
        /// How much of the reach of an arc's centre and radius the arc may bow by and be read as its chord.
        /// </summary>
        internal const double FlatFraction = 2.5E-16;

        /// <summary>
        /// Determines whether a segment truly meets an arc, with no tolerance: where the segment crosses or touches
        /// the circle at a point the arc sweeps through.
        /// </summary>
        /// <remarks>
        /// The two places the segment's line meets the circle are solved for directly, and each is kept where it lies on
        /// the segment and the arc sweeps through its angle. A touch lost to rounding leaves a gap of a few parts in
        /// 1E16 of the radius, which the nearest pair then measures.
        /// </remarks>
        internal static bool Meets(GeoArc2 arc, GeoLine2 line)
        {
            GeoVector2 along = line.Direction;
            GeoVector2 fromCentre = arc.Center.GetVectorTo(line.StartPoint);

            double a = along.DotProduct(along);
            double c = fromCentre.DotProduct(fromCentre) - arc.Radius * arc.Radius;

            if (!(a > 0.0))
            {
                return c == 0.0 && Sweeps(arc, line.StartPoint);
            }

            double b = 2.0 * fromCentre.DotProduct(along);
            double discriminant = b * b - 4.0 * a * c;

            if (discriminant < 0.0)
            {
                return false;
            }

            double root = Math.Sqrt(discriminant);

            double first = (-b - root) / (2.0 * a);
            double second = (-b + root) / (2.0 * a);

            return (first >= 0.0 && first <= 1.0 && Sweeps(arc, line.GetPointAtParameter(first)))
                || (second >= 0.0 && second <= 1.0 && Sweeps(arc, line.GetPointAtParameter(second)));
        }

        /// <summary>
        /// Determines whether two arcs truly meet, with no tolerance: where their circles cross or touch at a point both
        /// arcs sweep through, or lie on each other along a stretch.
        /// </summary>
        /// <remarks>
        /// The crossings are worked out from the smaller circle, as <see cref="Intersection2"/> works them, so they hold
        /// when the other is huge. Circles on each other have no crossings, and the arcs meet where either holds an end of
        /// the other. A touch lost to rounding leaves a gap of a few parts in 1E16 of the radius, which the nearest pair
        /// then measures.
        /// </remarks>
        internal static bool Meets(GeoArc2 first, GeoArc2 second)
        {
            double towardsX = second.Center.X - first.Center.X;
            double towardsY = second.Center.Y - first.Center.Y;
            double apart = Distance2.Hypot(towardsX, towardsY);

            if (
                !Guard.IsFinite(apart)
                || apart > first.Radius + second.Radius
                || apart < Math.Abs(first.Radius - second.Radius)
            )
            {
                return false;
            }

            if (apart == 0.0)
            {
                return Sweeps(first, second.StartPoint)
                    || Sweeps(first, second.EndPoint)
                    || Sweeps(second, first.StartPoint)
                    || Sweeps(second, first.EndPoint);
            }

            // Of two circles of one radius, the one whose centre comes first by X, then by Y, is worked from.
            bool fromSecond =
                second.Radius < first.Radius
                || (
                    !(first.Radius < second.Radius)
                    && (
                        second.Center.X < first.Center.X
                        || (!(first.Center.X < second.Center.X) && second.Center.Y < first.Center.Y)
                    )
                );

            GeoPoint2 near = fromSecond ? second.Center : first.Center;
            double nearRadius = fromSecond ? second.Radius : first.Radius;
            double farRadius = fromSecond ? first.Radius : second.Radius;
            double directionX = fromSecond ? -towardsX : towardsX;
            double directionY = fromSecond ? -towardsY : towardsY;

            // The difference of the squared radii as the product of their difference and their sum, as Intersection2 takes it.
            double apartSq = apart * apart;
            double along = ((nearRadius - farRadius) * (nearRadius + farRadius) + apartSq) / (2.0 * apart);
            double heightSquared = nearRadius * nearRadius - along * along;

            if (apartSq == 0.0 || !Guard.IsFinite(along) || !Guard.IsFinite(heightSquared))
            {
                return MeetsCirclesSlow(first, second, near, nearRadius, farRadius, directionX, directionY, apart);
            }

            if (heightSquared < 0.0)
            {
                return false;
            }

            double height = Math.Sqrt(heightSquared);
            double footX = near.X + along * directionX / apart;
            double footY = near.Y + along * directionY / apart;
            double acrossX = -directionY * (height / apart);
            double acrossY = directionX * (height / apart);

            if (
                !Guard.IsFinite(footX)
                || !Guard.IsFinite(footY)
                || !Guard.IsFinite(acrossX)
                || !Guard.IsFinite(acrossY)
            )
            {
                return MeetsCirclesSlow(first, second, near, nearRadius, farRadius, directionX, directionY, apart);
            }

            var one = new GeoPoint2(footX + acrossX, footY + acrossY);
            var other = new GeoPoint2(footX - acrossX, footY - acrossY);

            return (Sweeps(first, one) && Sweeps(second, one)) || (Sweeps(first, other) && Sweeps(second, other));
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool MeetsCirclesSlow(
            GeoArc2 first,
            GeoArc2 second,
            GeoPoint2 near,
            double nearRadius,
            double farRadius,
            double directionX,
            double directionY,
            double apart
        )
        {
            double scale = Math.Max(apart, Math.Max(nearRadius, farRadius));
            if (!(scale > 0.0) || !Guard.IsFinite(scale))
            {
                return false;
            }

            double invScale = 1.0 / scale;
            double nr = nearRadius * invScale;
            double fr = farRadius * invScale;
            double sd = apart * invScale;
            double sa = ((nr - fr) * (nr + fr)) / (2.0 * sd) + 0.5 * sd;
            double absSa = Math.Abs(sa);
            if (absSa > nr)
            {
                return false;
            }

            double along = sa * scale;
            double height = absSa < nr ? scale * Math.Sqrt((nr - absSa) * (nr + absSa)) : 0.0;
            double ux = directionX / apart;
            double uy = directionY / apart;
            double footX = near.X + along * ux;
            double footY = near.Y + along * uy;
            if (!Guard.IsFinite(footX) || !Guard.IsFinite(footY) || !Guard.IsFinite(height))
            {
                return false;
            }

            double acrossX = -uy * height;
            double acrossY = ux * height;
            var one = new GeoPoint2(footX + acrossX, footY + acrossY);
            var other = new GeoPoint2(footX - acrossX, footY - acrossY);

            return (Sweeps(first, one) && Sweeps(second, one)) || (Sweeps(first, other) && Sweeps(second, other));
        }

        /// <summary>
        /// Determines whether an arc sweeps through a given polar angle about its centre, with no tolerance.
        /// </summary>
        internal static bool SweepsAngle(GeoArc2 arc, double angle)
        {
            double sweep = arc.SweptAngle;
            if (Math.Abs(sweep) >= 2.0 * Math.PI)
            {
                return Guard.IsFinite(angle);
            }

            double into = (angle - arc.StartAngle) * (sweep < 0.0 ? -1.0 : 1.0);

            into -= 2.0 * Math.PI * Math.Floor(into / (2.0 * Math.PI));

            return into <= Math.Abs(sweep);
        }

        /// <summary>
        /// Determines whether an arc sweeps through the angle of a point about its centre, with no tolerance.
        /// </summary>
        private static bool Sweeps(GeoArc2 arc, GeoPoint2 point) =>
            SweepsAngle(arc, Math.Atan2(point.Y - arc.Center.Y, point.X - arc.Center.X));

        /// <summary>
        /// Gets the nearest pair of an arc and a segment that do not cross, from the arc to the segment: an end of
        /// one against the other, or the place where the segment runs straight at the centre.
        /// </summary>
        private static GeoLine2 NearestPair(GeoArc2 arc, GeoLine2 line, Tolerance tolerance) =>
            NearestPair(arc, line, tolerance, tolerance);

        /// <summary>
        /// Gets the nearest pair of an arc and a segment as above, a point read on the arc with its own tolerance: nought for the
        /// exact distance, which carries no point near the centre of the arc to its start.
        /// </summary>
        private static GeoLine2 NearestPair(GeoArc2 arc, GeoLine2 line, Tolerance tolerance, Tolerance onArc)
        {
            // Each end of an arc costs a cosine and a sine, so each is worked out once.
            GeoPoint2 start = arc.StartPoint;
            GeoPoint2 end = arc.EndPoint;
            var best = new GeoLine2(start, Projection2.ProjectToLine(line, start, tolerance));

            Consider(ref best, end, Projection2.ProjectToLine(line, end, tolerance));
            Consider(ref best, ProjectToArc(arc, line.StartPoint, onArc), line.StartPoint);
            Consider(ref best, ProjectToArc(arc, line.EndPoint, onArc), line.EndPoint);

            // Where the segment runs straight at the centre, the nearest point of the circle lies on that
            // line, clamped onto the arc so that the pair is one the arc really holds. Read exactly, a segment
            // passing within the tolerance of the centre has that pair too: an arc smaller than the tolerance can
            // be nearest it there.
            GeoPoint2 nearestOnLine = Projection2.ProjectToLine(line, arc.Center, tolerance);

            if (arc.Center.GetVectorTo(nearestOnLine).Length > onArc.EqualPoint)
            {
                Consider(ref best, ProjectToArc(arc, nearestOnLine, onArc), nearestOnLine);
            }

            return best;
        }

        /// <summary>
        /// Gets the shortest segment joining two arcs, using the default tolerance.
        /// </summary>
        public static GeoLine2 GetShortestLineTo(GeoArc2 first, GeoArc2 second) =>
            GetShortestLineTo(first, second, Tolerance.Global);

        /// <summary>
        /// Gets the shortest segment joining two arcs, within a tolerance.
        /// </summary>
        /// <param name="first">The arc the segment leaves.</param>
        /// <param name="second">The arc the segment lands on.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>A segment leaving <paramref name="first"/> and landing on <paramref name="second"/>, of no length at all where the two cross.</returns>
        /// <remarks>
        /// As with an arc and a segment, the pair is one of those
        /// <see cref="DistanceTo(GeoArc2, GeoArc2, Tolerance)"/> already weighs: an end of one against the
        /// other, or a point of each on the line joining the centres. Where they come within the point tolerance, this
        /// reads them as meeting and hands back a segment of no length, where the distance is the gap. Two arcs whose
        /// circles cross within the tolerance past the ends of both can be twice as far apart, and are joined by the gap: at
        /// a thousandth, the quarter circle of radius 50 from (50, 0) to (0, 50) and an arc of the same radius starting
        /// 0.0009 short of where its circle crosses the first's, 0.0009 on past that end at 60 degrees, are joined by the
        /// line between the two ends, 0.00156 long.
        /// </remarks>
        public static GeoLine2 GetShortestLineTo(GeoArc2 first, GeoArc2 second, Tolerance tolerance)
        {
            // A meeting up to the tolerance past an end of both is a touch only where the two come within the tolerance.
            if (
                TryIntersectWith(first, second, out GeoPoint2[] meetings, tolerance)
                && meetings.Length > 0
                && Gap(first, second) <= tolerance.EqualPoint
            )
            {
                return new GeoLine2(meetings[0], meetings[0]);
            }

            var best = new GeoLine2(ProjectToArc(first, second.StartPoint, Exactly), second.StartPoint);

            Consider(ref best, ProjectToArc(first, second.EndPoint, Exactly), second.EndPoint);
            Consider(ref best, first.StartPoint, ProjectToArc(second, first.StartPoint, Exactly));
            Consider(ref best, first.EndPoint, ProjectToArc(second, first.EndPoint, Exactly));

            GeoVector2 betweenCenters = first.Center.GetVectorTo(second.Center);
            double apart = Distance2.Hypot(betweenCenters.X, betweenCenters.Y);

            if (apart > 0.0 && Guard.IsFinite(apart))
            {
                GeoVector2 unit = betweenCenters.Multiply(1.0 / apart);

                // All four pairings of the points on the line joining the centres, as in DistanceTo: the
                // circle inside another is nearest it on the same side, not facing it.
                foreach (int sideFirst in new[] { 1, -1 })
                {
                    foreach (int sideSecond in new[] { 1, -1 })
                    {
                        GeoPoint2 onFirst = first.Center.Add(unit.Multiply(sideFirst * first.Radius));
                        GeoPoint2 onSecond = second.Center.Add(unit.Multiply(sideSecond * second.Radius));

                        Consider(
                            ref best,
                            ProjectToArc(first, onFirst, Exactly),
                            ProjectToArc(second, onSecond, Exactly)
                        );
                    }
                }
            }

            return best;
        }

        /// <summary>
        /// Gets the shortest segment joining an arc to a circle, using the default tolerance.
        /// </summary>
        public static GeoLine2 GetShortestLineTo(GeoArc2 arc, GeoCircle2 circle) =>
            GetShortestLineTo(arc, circle, Tolerance.Global);

        /// <summary>
        /// Gets the shortest segment joining an arc to a circle, within a tolerance.
        /// </summary>
        /// <remarks>
        /// A circle is an arc that sweeps a whole turn, so the two are joined the way two arcs are.
        /// </remarks>
        public static GeoLine2 GetShortestLineTo(GeoArc2 arc, GeoCircle2 circle, Tolerance tolerance)
        {
            if (circle.Radius <= 0.0)
            {
                if (DistanceTo(arc, circle.Center, Exactly) <= tolerance.EqualPoint)
                {
                    return new GeoLine2(circle.Center, circle.Center);
                }

                return new GeoLine2(ProjectToArc(arc, circle.Center, Exactly), circle.Center);
            }

            return GetShortestLineTo(arc, AsArc(circle), tolerance);
        }

        /// <summary>
        /// Keeps the shorter of the segment in hand and the pair offered.
        /// </summary>
        /// <remarks>
        /// The comparison is strict, so the first pair of equal length is the one kept and the answer does
        /// not turn on the order the candidates happen to be weighed in.
        /// </remarks>
        private static void Consider(ref GeoLine2 best, GeoPoint2 from, GeoPoint2 to)
        {
            if (from.DistanceTo(to) < best.Length)
            {
                best = new GeoLine2(from, to);
            }
        }

        #endregion

        #region Helpers


        private static bool KeepWhatTheArcsReach(
            GeoPoint2[] candidates,
            GeoArc2 first,
            GeoArc2? second,
            Tolerance tolerance,
            out GeoPoint2[] intersections
        )
        {
            if (candidates == null || candidates.Length == 0)
            {
                intersections = Array.Empty<GeoPoint2>();
                return false;
            }

            var kept = new List<GeoPoint2>(candidates.Length);

            foreach (GeoPoint2 candidate in candidates)
            {
                // Every candidate already lies on the circle carrying each arc, so asking whether the arc
                // holds the point is the whole of the question. It is asked as a distance: the angular
                // tolerance is a whole degree by default, and a degree of a large arc is a long way, so a
                // point that far past the end would be reported as a crossing of arcs that never touch.
                if (!IsPointOn(first, candidate, tolerance))
                {
                    continue;
                }

                if (second.HasValue && !IsPointOn(second.Value, candidate, tolerance))
                {
                    continue;
                }

                kept.Add(candidate);
            }

            intersections = kept.ToArray();
            return kept.Count > 0;
        }

        /// <summary>
        /// Gets the bulge of the arc from a start through a point to an end, read from its chord, as
        /// <see cref="Arc3.TryBulgeThrough(GeoVector3, GeoVector3, out double, out GeoVector3)"/> reads it in space.
        /// </summary>
        /// <param name="toEnd">From the start to the end.</param>
        /// <param name="toMiddle">From the start to a point of the arc between its ends.</param>
        /// <param name="bulge">The bulge: positive where the arc runs counter-clockwise, the point lying to the right of the chord.</param>
        /// <returns>false when the three points lie on one line to the last digit, so no arc runs through them.</returns>
        /// <remarks>
        /// Nothing is measured from the centre: the sag is worked out across the chord, so an arc bowing a trillionth of its
        /// chord comes out as exactly as a half circle. The point need not be the arc's middle: an arc skewed is answered with
        /// the arc through where its ends and its middle land.
        /// </remarks>
        internal static bool TryBulgeThrough(GeoVector2 toEnd, GeoVector2 toMiddle, out double bulge)
        {
            bulge = 0.0;

            double chord = toEnd.Length;

            if (!(chord > 0.0))
            {
                return false;
            }

            GeoVector2 along = toEnd.Multiply(1.0 / chord);
            GeoVector2 offMiddle = toMiddle.Subtract(toEnd.Multiply(0.5));
            double ahead = offMiddle.DotProduct(along);
            double aside = along.CrossProduct(offMiddle);
            double off = Math.Abs(aside);

            if (!(off > 0.0))
            {
                return false;
            }

            // The centre stands back from the chord's middle, away from the point, by `back`; past a half turn it stands on
            // the point's side and `back` is negative. The sag on the point's side is the radius less `back`, worked out
            // without the difference of two near-equal large numbers.
            double halfSquared = chord * chord * 0.25;
            double back = (halfSquared - ahead * ahead - off * off) / (2.0 * off);
            double radius = Math.Sqrt(halfSquared + back * back);
            double sag = back >= 0.0 ? halfSquared / (radius + back) : radius - back;

            double computed = (aside < 0.0 ? 2.0 : -2.0) * sag / chord;

            if (!Guard.IsFinite(computed))
            {
                return false;
            }

            bulge = computed;
            return true;
        }

        #endregion
    }
}
