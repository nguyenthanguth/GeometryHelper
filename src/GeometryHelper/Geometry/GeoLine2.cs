using System;
using System.Collections.Generic;
using GeometryHelper;
using GeometryHelper.Core;
using GeometryHelper.Enums;

namespace GeometryHelper.Geometry
{
    /// <summary>
    /// Represents a 2D line segment between start and end points.
    /// </summary>
    public readonly partial struct GeoLine2 : IEquatable<GeoLine2>
    {
        /// <summary>
        /// Gets the start point of the line segment.
        /// </summary>
        public GeoPoint2 StartPoint { get; }

        /// <summary>
        /// Gets the end point of the line segment.
        /// </summary>
        public GeoPoint2 EndPoint { get; }

        /// <summary>
        /// Initializes a new GeoLine2 instance from start and end points.
        /// </summary>
        /// <param name="startPoint">Start point.</param>
        /// <param name="endPoint">End point.</param>
        public GeoLine2(GeoPoint2 startPoint, GeoPoint2 endPoint)
        {
            StartPoint = startPoint;
            EndPoint = endPoint;
        }

        /// <summary>
        /// Initializes a new GeoLine2 instance from the coordinates of the endpoints.
        /// </summary>
        public GeoLine2(double startX, double startY, double endX, double endY)
            : this(new GeoPoint2(startX, startY), new GeoPoint2(endX, endY)) { }

        /// <summary>
        /// Creates a copy of this line segment.
        /// </summary>
        /// <remarks>
        /// Line segment is a readonly struct, so plain assignment already produces an independent copy and
        /// this method is not needed to avoid sharing. It exists so that every geometry type offers the
        /// same way to ask for a copy.
        /// </remarks>
        /// <returns>A new line segment with the same endpoints.</returns>
        public GeoLine2 Clone() => new GeoLine2(StartPoint, EndPoint);

        /// <summary>
        /// Gets the GeoVector2 pointing from start point to end point.
        /// </summary>
        public GeoVector2 Direction => StartPoint.GetVectorTo(EndPoint);

        /// <summary>
        /// Gets the length of the line segment.
        /// </summary>
        public double Length => StartPoint.DistanceTo(EndPoint);

        /// <summary>
        /// Gets the squared length of the line segment.
        /// </summary>
        public double LengthSquared => StartPoint.GetDistanceSquaredTo(EndPoint);

        /// <summary>
        /// Gets the midpoint of the line segment.
        /// </summary>
        public GeoPoint2 MidPoint => StartPoint.GetMiddlePoint(EndPoint);

        /// <summary>
        /// Gets the line segment running the other way.
        /// </summary>
        public GeoLine2 Reverse() => new GeoLine2(EndPoint, StartPoint);

        /// <summary>
        /// Gets the infinite line this segment lies on: the line through its start point along the way it runs.
        /// </summary>
        /// <remarks>
        /// The segment from (0, 0) to (100, 0) gives the line through the origin along X; the segment from (100, 0) back
        /// to (0, 0) gives the same line running the other way.
        /// </remarks>
        /// <exception cref="ArgumentException">Thrown when the segment is too short to have a direction.</exception>
        public GeoXLine2 ToXLine() => new GeoXLine2(StartPoint, EndPoint);

        /// <summary>
        /// Checks whether the segment is shorter than the default tolerance, so it has no usable direction.
        /// </summary>
        public bool IsDegenerate() => IsDegenerate(Tolerance.Global);

        /// <summary>
        /// Checks whether the segment is shorter than a tolerance, so it has no usable direction.
        /// </summary>
        public bool IsDegenerate(Tolerance tolerance) => !IsValid || Direction.IsZeroLength(tolerance);

        /// <summary>
        /// Translates the line segment by a displacement vector.
        /// </summary>
        /// <param name="vector">The displacement vector.</param>
        /// <returns>A new translated line segment.</returns>
        public GeoLine2 Translate(GeoVector2 vector) => new GeoLine2(StartPoint.Add(vector), EndPoint.Add(vector));

        /// <summary>
        /// Rotates the line segment around a center point by an angle in radians (counter-clockwise).
        /// </summary>
        /// <param name="angleRad">Rotation angle in radians.</param>
        /// <param name="center">Center of rotation.</param>
        /// <returns>A new rotated line segment.</returns>
        public GeoLine2 RotateBy(double angleRad, GeoPoint2 center) =>
            new GeoLine2(StartPoint.RotateBy(angleRad, center), EndPoint.RotateBy(angleRad, center));

        /// <summary>
        /// Gets the point on the line segment at parameter t (t=0 is the start point, t=1 is the end point).
        /// </summary>
        public GeoPoint2 GetPointAtParameter(double parameter) => Parametrization2.GetPointAtParameter(this, parameter);

        /// <summary>
        /// Gets the normalized parameter of the point on this line segment closest to the supplied point.
        /// The point need not lie on the segment, so the result may fall outside [0, 1].
        /// </summary>
        public double GetParameterAtPoint(GeoPoint2 point) => Parametrization2.GetParameterAtPoint(this, point);

        /// <summary>
        /// Gets the point at an arc length measured from the start point of this line segment.
        /// </summary>
        public GeoPoint2 GetPointAtDistance(double distance) => Parametrization2.GetPointAtDistance(this, distance);

        /// <summary>
        /// Gets the arc length from the start point of this line segment to the point on it closest to the
        /// supplied point.
        /// </summary>
        public double GetDistanceAtPoint(GeoPoint2 point) => Parametrization2.GetDistanceAtPoint(this, point);

        /// <summary>
        /// Gets the arc length from the start point of this line segment to a normalized parameter.
        /// </summary>
        public double GetDistanceAtParameter(double parameter) =>
            Parametrization2.GetDistanceAtParameter(this, parameter);

        /// <summary>
        /// Gets the normalized parameter at an arc length measured from the start point of this line segment.
        /// </summary>
        public double GetParameterAtDistance(double distance) =>
            Parametrization2.GetParameterAtDistance(this, distance);

        /// <summary>
        /// Checks whether a point lies on the line segment using default tolerance.
        /// </summary>
        public bool IsPointOn(GeoPoint2 GeoPoint2) => IsPointOn(GeoPoint2, Tolerance.Global);

        /// <summary>
        /// Checks whether a point lies on the line segment within tolerance.
        /// </summary>
        public bool IsPointOn(GeoPoint2 GeoPoint2, Tolerance tolerance) =>
            Containment2.IsPointOn(this, GeoPoint2, tolerance);

        /// <summary>
        /// Classifies the location of a point relative to this line segment (OnSide or OutSide) using default tolerance.
        /// </summary>
        public PointLocation Locate(GeoPoint2 point) => Containment2.Locate(this, point, Tolerance.Global);

        /// <summary>
        /// Classifies the location of a point relative to this line segment (OnSide or OutSide) within tolerance.
        /// </summary>
        public PointLocation Locate(GeoPoint2 point, Tolerance tolerance) =>
            Containment2.Locate(this, point, tolerance);

        /// <summary>
        /// Splits this segment at a point lying on it, using the default tolerance.
        /// </summary>
        /// <param name="point">The point to split at, which must lie on this segment.</param>
        /// <param name="first">The piece holding the start point.</param>
        /// <param name="second">The piece holding the end point.</param>
        /// <returns>true if the segment was split; otherwise, false.</returns>
        public bool TrySplitBy(GeoPoint2 point, out GeoLine2 first, out GeoLine2 second) =>
            Splition2.TrySplitBy(this, point, out first, out second, Tolerance.Global);

        /// <summary>
        /// Splits this segment at a point lying on it, within tolerance.
        /// </summary>
        /// <param name="point">The point to split at, which must lie on this segment.</param>
        /// <param name="first">The piece holding the start point.</param>
        /// <param name="second">The piece holding the end point.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true if the segment was split; otherwise, false.</returns>
        public bool TrySplitBy(GeoPoint2 point, out GeoLine2 first, out GeoLine2 second, Tolerance tolerance) =>
            Splition2.TrySplitBy(this, point, out first, out second, tolerance);

        /// <summary>
        /// Splits this segment where a cutting line segment crosses it, using the default tolerance.
        /// </summary>
        /// <param name="cutter">The cutting line segment.</param>
        /// <param name="first">The piece holding the start point.</param>
        /// <param name="second">The piece holding the end point.</param>
        /// <returns>true if the segment was split; otherwise, false.</returns>
        public bool TrySplitBy(GeoLine2 cutter, out GeoLine2 first, out GeoLine2 second) =>
            Splition2.TrySplitBy(this, cutter, out first, out second, Tolerance.Global);

        /// <summary>
        /// Splits this segment where a cutting line segment crosses it, within tolerance.
        /// </summary>
        /// <param name="cutter">The cutting line segment.</param>
        /// <param name="first">The piece holding the start point.</param>
        /// <param name="second">The piece holding the end point.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true if the segment was split; otherwise, false.</returns>
        public bool TrySplitBy(GeoLine2 cutter, out GeoLine2 first, out GeoLine2 second, Tolerance tolerance) =>
            Splition2.TrySplitBy(this, cutter, out first, out second, tolerance);

        /// <summary>
        /// Splits this segment against a polygon, sorting the parts by which side of its boundary they
        /// fall on, using the default tolerance.
        /// </summary>
        /// <param name="cutter">The polygon to split against.</param>
        /// <param name="inside">The parts lying inside the polygon, in order along this segment.</param>
        /// <param name="outside">The parts lying outside the polygon, in order along this segment.</param>
        /// <returns>true if the polygon boundary crosses this segment; otherwise, false.</returns>
        public bool TrySplitBy(GeoPolygon2 cutter, out GeoLine2[] inside, out GeoLine2[] outside) =>
            Splition2.TrySplitBy(this, cutter, out inside, out outside, Tolerance.Global);

        /// <summary>
        /// Splits this segment against a polygon, sorting the parts by which side of its boundary they
        /// fall on, within tolerance.
        /// </summary>
        /// <param name="cutter">The polygon to split against.</param>
        /// <param name="inside">The parts lying inside the polygon, in order along this segment.</param>
        /// <param name="outside">The parts lying outside the polygon, in order along this segment.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true if the polygon boundary crosses this segment; otherwise, false.</returns>
        public bool TrySplitBy(
            GeoPolygon2 cutter,
            out GeoLine2[] inside,
            out GeoLine2[] outside,
            Tolerance tolerance
        ) => Splition2.TrySplitBy(this, cutter, out inside, out outside, tolerance);

        /// <summary>
        /// Splits this segment everywhere a list of cutting line segments crosses it, using the default tolerance.
        /// </summary>
        /// <param name="cutters">The cutting line segments.</param>
        /// <param name="pieces">The resulting pieces in order along this segment.</param>
        /// <returns>true if this segment was split by at least one cutter; otherwise, false.</returns>
        public bool TrySplitBy(GeoLine2[] cutters, out GeoLine2[] pieces) =>
            Splition2.TrySplitBy(this, cutters, out pieces, Tolerance.Global);

        /// <summary>
        /// Splits this segment everywhere a list of cutting line segments crosses it, within tolerance.
        /// </summary>
        /// <param name="cutters">The cutting line segments.</param>
        /// <param name="pieces">The resulting pieces in order along this segment.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true if this segment was split by at least one cutter; otherwise, false.</returns>
        public bool TrySplitBy(GeoLine2[] cutters, out GeoLine2[] pieces, Tolerance tolerance) =>
            Splition2.TrySplitBy(this, cutters, out pieces, tolerance);

        /// <summary>
        /// Splits this segment everywhere a cutting polyline crosses it, using the default tolerance.
        /// </summary>
        /// <param name="cutter">The cutting polyline.</param>
        /// <param name="pieces">The resulting pieces in order along this segment.</param>
        /// <returns>true if this segment was split by the polyline; otherwise, false.</returns>
        public bool TrySplitBy(GeoPolyline2 cutter, out GeoLine2[] pieces) =>
            Splition2.TrySplitBy(this, cutter, out pieces, Tolerance.Global);

        /// <summary>
        /// Splits this segment everywhere a cutting polyline crosses it, within tolerance.
        /// </summary>
        /// <param name="cutter">The cutting polyline.</param>
        /// <param name="pieces">The resulting pieces in order along this segment.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true if this segment was split by the polyline; otherwise, false.</returns>
        public bool TrySplitBy(GeoPolyline2 cutter, out GeoLine2[] pieces, Tolerance tolerance) =>
            Splition2.TrySplitBy(this, cutter, out pieces, tolerance);

        /// <summary>
        /// Splits this segment everywhere a list of points lies on it, using the default tolerance.
        /// </summary>
        /// <param name="points">The points to split at.</param>
        /// <param name="pieces">The resulting pieces in order along this segment.</param>
        /// <returns>true if this segment was split; otherwise, false.</returns>
        public bool TrySplitBy(GeoPoint2[] points, out GeoLine2[] pieces) =>
            Splition2.TrySplitBy(this, points, out pieces, Tolerance.Global);

        /// <summary>
        /// Splits this segment everywhere a list of points lies on it, within tolerance.
        /// </summary>
        /// <param name="points">The points to split at.</param>
        /// <param name="pieces">The resulting pieces in order along this segment.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true if this segment was split; otherwise, false.</returns>
        public bool TrySplitBy(GeoPoint2[] points, out GeoLine2[] pieces, Tolerance tolerance) =>
            Splition2.TrySplitBy(this, points, out pieces, tolerance);

        /// <summary>
        /// Splits this segment everywhere a list of polygon boundaries crosses it, separating the parts that fall
        /// inside the polygons from those that fall outside, using the default tolerance.
        /// </summary>
        /// <param name="cutters">The polygons to split against.</param>
        /// <param name="inside">The parts lying inside the polygons, in order along this segment.</param>
        /// <param name="outside">The parts lying outside the polygons, in order along this segment.</param>
        /// <returns>true if at least one polygon boundary crosses this segment; otherwise, false.</returns>
        public bool TrySplitBy(GeoPolygon2[] cutters, out GeoLine2[] inside, out GeoLine2[] outside) =>
            Splition2.TrySplitBy(this, cutters, out inside, out outside, Tolerance.Global);

        /// <summary>
        /// Splits this segment everywhere a list of polygon boundaries crosses it, separating the parts that fall
        /// inside the polygons from those that fall outside, within tolerance.
        /// </summary>
        /// <param name="cutters">The polygons to split against.</param>
        /// <param name="inside">The parts lying inside the polygons, in order along this segment.</param>
        /// <param name="outside">The parts lying outside the polygons, in order along this segment.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true if at least one polygon boundary crosses this segment; otherwise, false.</returns>
        public bool TrySplitBy(
            GeoPolygon2[] cutters,
            out GeoLine2[] inside,
            out GeoLine2[] outside,
            Tolerance tolerance
        ) => Splition2.TrySplitBy(this, cutters, out inside, out outside, tolerance);

        /// <summary>
        /// Splits this segment everywhere a list of polylines crosses it, using the default tolerance.
        /// </summary>
        /// <param name="cutters">The cutting polylines.</param>
        /// <param name="pieces">The resulting pieces in order along this segment.</param>
        /// <returns>true if at least one polyline crosses this segment; otherwise, false.</returns>
        public bool TrySplitBy(GeoPolyline2[] cutters, out GeoLine2[] pieces) =>
            Splition2.TrySplitBy(this, cutters, out pieces, Tolerance.Global);

        /// <summary>
        /// Splits this segment everywhere a list of polylines crosses it, within tolerance.
        /// </summary>
        /// <param name="cutters">The cutting polylines.</param>
        /// <param name="pieces">The resulting pieces in order along this segment.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true if at least one polyline crosses this segment; otherwise, false.</returns>
        public bool TrySplitBy(GeoPolyline2[] cutters, out GeoLine2[] pieces, Tolerance tolerance) =>
            Splition2.TrySplitBy(this, cutters, out pieces, tolerance);

        /// <summary>
        /// Splits this segment at an arc length measured from its start point, using the default tolerance.
        /// </summary>
        /// <param name="distance">Arc length from the start point.</param>
        /// <param name="first">The piece holding the start point.</param>
        /// <param name="second">The piece holding the end point.</param>
        /// <returns>true if the segment was split; otherwise, false.</returns>
        public bool TrySplitAtDistance(double distance, out GeoLine2 first, out GeoLine2 second) =>
            Splition2.TrySplitAtDistance(this, distance, out first, out second, Tolerance.Global);

        /// <summary>
        /// Splits this segment at an arc length measured from its start point, within tolerance.
        /// </summary>
        /// <param name="distance">Arc length from the start point.</param>
        /// <param name="first">The piece holding the start point.</param>
        /// <param name="second">The piece holding the end point.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true if the segment was split; otherwise, false.</returns>
        public bool TrySplitAtDistance(double distance, out GeoLine2 first, out GeoLine2 second, Tolerance tolerance) =>
            Splition2.TrySplitAtDistance(this, distance, out first, out second, tolerance);

        /// <summary>
        /// Splits this segment at several arc lengths measured from its start point, using the default
        /// tolerance.
        /// </summary>
        /// <param name="distances">Arc lengths from the start point, in any order.</param>
        /// <returns>The pieces in order along this segment.</returns>
        public GeoLine2[] SplitAtDistances(IEnumerable<double> distances) =>
            Splition2.SplitAtDistances(this, distances, Tolerance.Global);

        /// <summary>
        /// Splits this segment at several arc lengths measured from its start point, within tolerance.
        /// </summary>
        /// <param name="distances">Arc lengths from the start point, in any order.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>The pieces in order along this segment.</returns>
        public GeoLine2[] SplitAtDistances(IEnumerable<double> distances, Tolerance tolerance) =>
            Splition2.SplitAtDistances(this, distances, tolerance);

        #region Lengthening and trimming

        /// <summary>
        /// Lengthens one end of this segment by a distance, using default tolerance. A negative distance
        /// shortens it. See <see cref="Lengthen2"/>.
        /// </summary>
        /// <param name="distance">How far the end moves outward; negative moves it back.</param>
        /// <param name="end">The end that moves.</param>
        /// <exception cref="InvalidOperationException">Thrown when the segment is too short to have a direction.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the distance is not finite or would leave nothing of the segment.</exception>
        public GeoLine2 Extend(double distance, LineEnd end) => Lengthen2.Extend(this, distance, end, Tolerance.Global);

        /// <summary>
        /// Lengthens one end of this segment by a distance, within tolerance. A negative distance shortens it.
        /// </summary>
        /// <param name="distance">How far the end moves outward; negative moves it back.</param>
        /// <param name="end">The end that moves.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <exception cref="InvalidOperationException">Thrown when the segment is too short to have a direction.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the distance is not finite or would leave nothing of the segment.</exception>
        public GeoLine2 Extend(double distance, LineEnd end, Tolerance tolerance) =>
            Lengthen2.Extend(this, distance, end, tolerance);

        /// <summary>
        /// Lengthens both ends of this segment, each by its own distance, using default tolerance. A negative
        /// distance shortens that end.
        /// </summary>
        /// <param name="startDistance">How far the start point moves outward.</param>
        /// <param name="endDistance">How far the end point moves outward.</param>
        /// <exception cref="InvalidOperationException">Thrown when the segment is too short to have a direction.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when a distance is not finite or would leave nothing of the segment.</exception>
        public GeoLine2 Extend(double startDistance, double endDistance) =>
            Lengthen2.Extend(this, startDistance, endDistance, Tolerance.Global);

        /// <summary>
        /// Lengthens both ends of this segment, each by its own distance, within tolerance. A negative distance
        /// shortens that end.
        /// </summary>
        /// <param name="startDistance">How far the start point moves outward.</param>
        /// <param name="endDistance">How far the end point moves outward.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <exception cref="InvalidOperationException">Thrown when the segment is too short to have a direction.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when a distance is not finite or would leave nothing of the segment.</exception>
        public GeoLine2 Extend(double startDistance, double endDistance, Tolerance tolerance) =>
            Lengthen2.Extend(this, startDistance, endDistance, tolerance);

        /// <summary>
        /// Moves one end of this segment so that it measures a given length, using default tolerance. The
        /// other end stays.
        /// </summary>
        /// <param name="length">The length the segment should have.</param>
        /// <param name="end">The end that moves.</param>
        /// <exception cref="InvalidOperationException">Thrown when the segment is too short to have a direction.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the length is not a finite number above the tolerance.</exception>
        public GeoLine2 ExtendToLength(double length, LineEnd end) =>
            Lengthen2.ExtendToLength(this, length, end, Tolerance.Global);

        /// <summary>
        /// Moves one end of this segment so that it measures a given length, within tolerance. The other end
        /// stays.
        /// </summary>
        /// <param name="length">The length the segment should have.</param>
        /// <param name="end">The end that moves.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <exception cref="InvalidOperationException">Thrown when the segment is too short to have a direction.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the length is not a finite number above the tolerance.</exception>
        public GeoLine2 ExtendToLength(double length, LineEnd end, Tolerance tolerance) =>
            Lengthen2.ExtendToLength(this, length, end, tolerance);

        /// <summary>
        /// Extends one end of this segment to the foot of the perpendicular from a point, using default tolerance.
        /// </summary>
        public bool TryExtendTo(GeoPoint2 point, LineEnd end, out GeoLine2 result) =>
            Lengthen2.TryExtendTo(this, point, end, out result, Tolerance.Global);

        /// <summary>
        /// Extends one end of this segment to the foot of the perpendicular from a point, within tolerance.
        /// </summary>
        public bool TryExtendTo(GeoPoint2 point, LineEnd end, out GeoLine2 result, Tolerance tolerance) =>
            Lengthen2.TryExtendTo(this, point, end, out result, tolerance);

        /// <summary>
        /// Extends one end of this segment until it meets a boundary segment, using default tolerance.
        /// </summary>
        public bool TryExtendTo(GeoLine2 boundary, LineEnd end, out GeoLine2 result) =>
            Lengthen2.TryExtendTo(this, boundary, end, out result, Tolerance.Global);

        /// <summary>
        /// Extends one end of this segment until it meets a boundary segment, within tolerance.
        /// </summary>
        public bool TryExtendTo(GeoLine2 boundary, LineEnd end, out GeoLine2 result, Tolerance tolerance) =>
            Lengthen2.TryExtendTo(this, boundary, end, out result, tolerance);

        /// <summary>
        /// Extends one end of this segment until it meets a polyline, using default tolerance.
        /// </summary>
        public bool TryExtendTo(GeoPolyline2 boundary, LineEnd end, out GeoLine2 result) =>
            Lengthen2.TryExtendTo(this, boundary, end, out result, Tolerance.Global);

        /// <summary>
        /// Extends one end of this segment until it meets a polyline, within tolerance.
        /// </summary>
        public bool TryExtendTo(GeoPolyline2 boundary, LineEnd end, out GeoLine2 result, Tolerance tolerance) =>
            Lengthen2.TryExtendTo(this, boundary, end, out result, tolerance);

        /// <summary>
        /// Extends one end of this segment until it meets the boundary of a polygon, using default tolerance.
        /// </summary>
        public bool TryExtendTo(GeoPolygon2 boundary, LineEnd end, out GeoLine2 result) =>
            Lengthen2.TryExtendTo(this, boundary, end, out result, Tolerance.Global);

        /// <summary>
        /// Extends one end of this segment until it meets the boundary of a polygon, within tolerance.
        /// </summary>
        public bool TryExtendTo(GeoPolygon2 boundary, LineEnd end, out GeoLine2 result, Tolerance tolerance) =>
            Lengthen2.TryExtendTo(this, boundary, end, out result, tolerance);

        /// <summary>
        /// Extends one end of this segment until it meets a circle, using default tolerance.
        /// </summary>
        public bool TryExtendTo(GeoCircle2 boundary, LineEnd end, out GeoLine2 result) =>
            Lengthen2.TryExtendTo(this, boundary, end, out result, Tolerance.Global);

        /// <summary>
        /// Extends one end of this segment until it meets a circle, within tolerance.
        /// </summary>
        public bool TryExtendTo(GeoCircle2 boundary, LineEnd end, out GeoLine2 result, Tolerance tolerance) =>
            Lengthen2.TryExtendTo(this, boundary, end, out result, tolerance);

        /// <summary>
        /// Extends one end of this segment until it meets the boundary of a rectangle, using default tolerance.
        /// </summary>
        public bool TryExtendTo(GeoRectangle2 boundary, LineEnd end, out GeoLine2 result) =>
            Lengthen2.TryExtendTo(this, boundary, end, out result, Tolerance.Global);

        /// <summary>
        /// Extends one end of this segment until it meets the boundary of a rectangle, within tolerance.
        /// </summary>
        public bool TryExtendTo(GeoRectangle2 boundary, LineEnd end, out GeoLine2 result, Tolerance tolerance) =>
            Lengthen2.TryExtendTo(this, boundary, end, out result, tolerance);

        /// <summary>
        /// Trims one end of this segment back to the foot of the perpendicular from a point, using default tolerance.
        /// </summary>
        public bool TryTrimTo(GeoPoint2 point, LineEnd end, out GeoLine2 result) =>
            Lengthen2.TryTrimTo(this, point, end, out result, Tolerance.Global);

        /// <summary>
        /// Trims one end of this segment back to the foot of the perpendicular from a point, within tolerance.
        /// </summary>
        public bool TryTrimTo(GeoPoint2 point, LineEnd end, out GeoLine2 result, Tolerance tolerance) =>
            Lengthen2.TryTrimTo(this, point, end, out result, tolerance);

        /// <summary>
        /// Trims one end of this segment back to where a boundary segment crosses it, using default tolerance.
        /// </summary>
        public bool TryTrimTo(GeoLine2 boundary, LineEnd end, out GeoLine2 result) =>
            Lengthen2.TryTrimTo(this, boundary, end, out result, Tolerance.Global);

        /// <summary>
        /// Trims one end of this segment back to where a boundary segment crosses it, within tolerance.
        /// </summary>
        public bool TryTrimTo(GeoLine2 boundary, LineEnd end, out GeoLine2 result, Tolerance tolerance) =>
            Lengthen2.TryTrimTo(this, boundary, end, out result, tolerance);

        /// <summary>
        /// Trims one end of this segment back to the nearest place a polyline crosses it, using default tolerance.
        /// </summary>
        public bool TryTrimTo(GeoPolyline2 boundary, LineEnd end, out GeoLine2 result) =>
            Lengthen2.TryTrimTo(this, boundary, end, out result, Tolerance.Global);

        /// <summary>
        /// Trims one end of this segment back to the nearest place a polyline crosses it, within tolerance.
        /// </summary>
        public bool TryTrimTo(GeoPolyline2 boundary, LineEnd end, out GeoLine2 result, Tolerance tolerance) =>
            Lengthen2.TryTrimTo(this, boundary, end, out result, tolerance);

        /// <summary>
        /// Trims one end of this segment back to the nearest place a polygon boundary crosses it, using default tolerance.
        /// </summary>
        public bool TryTrimTo(GeoPolygon2 boundary, LineEnd end, out GeoLine2 result) =>
            Lengthen2.TryTrimTo(this, boundary, end, out result, Tolerance.Global);

        /// <summary>
        /// Trims one end of this segment back to the nearest place a polygon boundary crosses it, within tolerance.
        /// </summary>
        public bool TryTrimTo(GeoPolygon2 boundary, LineEnd end, out GeoLine2 result, Tolerance tolerance) =>
            Lengthen2.TryTrimTo(this, boundary, end, out result, tolerance);

        /// <summary>
        /// Trims one end of this segment back to the nearest place a circle crosses it, using default tolerance.
        /// </summary>
        public bool TryTrimTo(GeoCircle2 boundary, LineEnd end, out GeoLine2 result) =>
            Lengthen2.TryTrimTo(this, boundary, end, out result, Tolerance.Global);

        /// <summary>
        /// Trims one end of this segment back to the nearest place a circle crosses it, within tolerance.
        /// </summary>
        public bool TryTrimTo(GeoCircle2 boundary, LineEnd end, out GeoLine2 result, Tolerance tolerance) =>
            Lengthen2.TryTrimTo(this, boundary, end, out result, tolerance);

        /// <summary>
        /// Trims one end of this segment back to the nearest place a rectangle boundary crosses it, using default tolerance.
        /// </summary>
        public bool TryTrimTo(GeoRectangle2 boundary, LineEnd end, out GeoLine2 result) =>
            Lengthen2.TryTrimTo(this, boundary, end, out result, Tolerance.Global);

        /// <summary>
        /// Trims one end of this segment back to the nearest place a rectangle boundary crosses it, within tolerance.
        /// </summary>
        public bool TryTrimTo(GeoRectangle2 boundary, LineEnd end, out GeoLine2 result, Tolerance tolerance) =>
            Lengthen2.TryTrimTo(this, boundary, end, out result, tolerance);

        /// <summary>
        /// Trims or extends this segment and another so that they meet in a corner, using default tolerance.
        /// Each keeps its end farther from the corner. See <see cref="Lengthen2.TryTrimExtendToCorner(GeoLine2, GeoLine2, out GeoLine2, out GeoLine2, Tolerance)"/>.
        /// </summary>
        public bool TryTrimExtendToCorner(GeoLine2 other, out GeoLine2 trimmedThis, out GeoLine2 trimmedOther) =>
            Lengthen2.TryTrimExtendToCorner(this, other, out trimmedThis, out trimmedOther, Tolerance.Global);

        /// <summary>
        /// Trims or extends this segment and another so that they meet in a corner, within tolerance.
        /// </summary>
        public bool TryTrimExtendToCorner(
            GeoLine2 other,
            out GeoLine2 trimmedThis,
            out GeoLine2 trimmedOther,
            Tolerance tolerance
        ) => Lengthen2.TryTrimExtendToCorner(this, other, out trimmedThis, out trimmedOther, tolerance);

        #endregion

        #region Offsetting

        /// <summary>
        /// Gets the segment parallel to this one at a distance to its left, using default tolerance. A negative
        /// distance moves it to the right. See <see cref="Offset2"/>.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the segment is too short to have a direction.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the distance is not a finite number.</exception>
        public GeoLine2 Offset(double distance) => Offset2.Offset(this, distance, Tolerance.Global);

        /// <summary>
        /// Gets the segment parallel to this one at a distance to its left, within tolerance. A negative
        /// distance moves it to the right.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the segment is too short to have a direction.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the distance is not a finite number.</exception>
        public GeoLine2 Offset(double distance, Tolerance tolerance) => Offset2.Offset(this, distance, tolerance);

        /// <summary>
        /// Gets the segment parallel to this one that passes through a point, using default tolerance.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the segment is too short to have a direction.</exception>
        public GeoLine2 OffsetThrough(GeoPoint2 point) => Offset2.OffsetThrough(this, point, Tolerance.Global);

        /// <summary>
        /// Gets the segment parallel to this one that passes through a point, within tolerance.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the segment is too short to have a direction.</exception>
        public GeoLine2 OffsetThrough(GeoPoint2 point, Tolerance tolerance) =>
            Offset2.OffsetThrough(this, point, tolerance);

        #endregion

        /// <summary>
        /// Checks whether this line segment is parallel to another line segment using default tolerance.
        /// </summary>
        public bool IsParallelTo(GeoLine2 other) => Parallel2.IsParallel(this, other, Tolerance.Global);

        /// <summary>
        /// Checks whether this line segment is parallel to another line segment within angular tolerance.
        /// </summary>
        public bool IsParallelTo(GeoLine2 other, Tolerance tolerance) => Parallel2.IsParallel(this, other, tolerance);

        /// <summary>
        /// Checks whether this line segment is parallel to a vector using default tolerance.
        /// </summary>
        public bool IsParallelTo(GeoVector2 vector) => Parallel2.IsParallel(this, vector, Tolerance.Global);

        /// <summary>
        /// Checks whether this line segment is parallel to a vector within angular tolerance.
        /// </summary>
        public bool IsParallelTo(GeoVector2 vector, Tolerance tolerance) =>
            Parallel2.IsParallel(this, vector, tolerance);

        /// <summary>
        /// Checks whether this line segment is parallel to any edge of a rotated rectangle using default tolerance.
        /// </summary>
        public bool IsParallelTo(GeoRectangle2 rect) => Parallel2.IsParallel(rect, this, Tolerance.Global);

        /// <summary>
        /// Checks whether this line segment is parallel to any edge of a rotated rectangle within angular tolerance.
        /// </summary>
        public bool IsParallelTo(GeoRectangle2 rect, Tolerance tolerance) =>
            Parallel2.IsParallel(rect, this, tolerance);

        /// <summary>
        /// Checks whether this line segment is perpendicular to another line segment using default tolerance.
        /// </summary>
        public bool IsPerpendicularTo(GeoLine2 other) => Parallel2.IsPerpendicular(this, other, Tolerance.Global);

        /// <summary>
        /// Checks whether this line segment is perpendicular to another line segment within angular tolerance.
        /// </summary>
        public bool IsPerpendicularTo(GeoLine2 other, Tolerance tolerance) =>
            Parallel2.IsPerpendicular(this, other, tolerance);

        /// <summary>
        /// Checks whether this line segment is perpendicular to a vector using default tolerance.
        /// </summary>
        public bool IsPerpendicularTo(GeoVector2 vector) => Parallel2.IsPerpendicular(this, vector, Tolerance.Global);

        /// <summary>
        /// Checks whether this line segment is perpendicular to a vector within angular tolerance.
        /// </summary>
        public bool IsPerpendicularTo(GeoVector2 vector, Tolerance tolerance) =>
            Parallel2.IsPerpendicular(this, vector, tolerance);

        /// <summary>
        /// Indicates whether the current line segment is equal to another line segment.
        /// </summary>
        /// <param name="other">A line segment to compare with this line segment.</param>
        /// <returns>true if the current line segment is equal to the other parameter; otherwise, false.</returns>
        public bool Equals(GeoLine2 other) => StartPoint.Equals(other.StartPoint) && EndPoint.Equals(other.EndPoint);

        /// <summary>
        /// Indicates whether this instance and a specified object are equal.
        /// </summary>
        /// <param name="obj">The object to compare with the current instance.</param>
        /// <returns>true if obj and this instance are the same type and represent the same value; otherwise, false.</returns>
        public override bool Equals(object obj) => obj is GeoLine2 other && Equals(other);

        /// <summary>
        /// Returns the hash code for this instance.
        /// </summary>
        /// <returns>A 32-bit signed integer that is the hash code for this instance.</returns>
        public override int GetHashCode()
        {
            unchecked
            {
                return (StartPoint.GetHashCode() * 397) ^ EndPoint.GetHashCode();
            }
        }

        /// <summary>
        /// Compares two GeoLine2 instances for equality.
        /// </summary>
        /// <param name="left">The first line segment.</param>
        /// <param name="right">The second line segment.</param>
        /// <returns>true if they are equal; otherwise, false.</returns>
        public static bool operator ==(GeoLine2 left, GeoLine2 right) => left.Equals(right);

        /// <summary>
        /// Compares two GeoLine2 instances for inequality.
        /// </summary>
        /// <param name="left">The first line segment.</param>
        /// <param name="right">The second line segment.</param>
        /// <returns>true if they are not equal; otherwise, false.</returns>
        public static bool operator !=(GeoLine2 left, GeoLine2 right) => !left.Equals(right);

        /// <summary>
        /// Gets whether this is a shape a constructor could have made: both ends are valid points.
        /// </summary>
        /// <remarks>
        /// A value made by a constructor always is. A <c>default</c> one — an element of a new array, or what
        /// the <c>out</c> of a <c>Try</c> method holds when the method said false — may not be, and answers
        /// questions without complaint all the same.
        /// </remarks>
        public bool IsValid => StartPoint.IsValid && EndPoint.IsValid;

        /// <summary>
        /// Returns the string representation of the line segment.
        /// </summary>
        /// <returns>A string representation of the start and end points of the line.</returns>
        public override string ToString() => $"GeoLine2[{StartPoint} -> {EndPoint}]";

        /// <summary>
        /// Puts this segment of the plane back into space, on the plane of a frame.
        /// </summary>
        /// <param name="frame">The frame it was laid out in.</param>
        /// <returns>The segment in space.</returns>
        public GeoLine3 ToLine3(GeoCoordinateSystem3 frame) => PlanarMap.ToLine3(frame, this);

        /// <summary>
        /// Applies a transformation to this segment.
        /// </summary>
        /// <param name="transform">The transformation to apply.</param>
        /// <returns>The transformed segment.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the transformation is null.</exception>
        public GeoLine2 TransformBy(GeoTransform2 transform)
        {
            if (transform == null)
            {
                throw new ArgumentNullException(nameof(transform));
            }

            return transform.Transform(this);
        }

        /// <summary>
        /// Determines whether another segment runs between the same points, within the default tolerance.
        /// </summary>
        public bool IsEqualTo(GeoLine2 other) => IsEqualTo(other, Tolerance.Global);

        /// <summary>
        /// Determines whether another segment runs between the same points, within a tolerance.
        /// </summary>
        /// <param name="other">The segment to compare with.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true if the segments are the same within tolerance; otherwise, false.</returns>
        /// <remarks>
        /// A segment and the same segment reversed are not equal: which way it runs is part of it, as it is
        /// for a chain and for an arc. Compare against <c>other.Reverse()</c> when either direction will do.
        /// </remarks>
        public bool IsEqualTo(GeoLine2 other, Tolerance tolerance)
        {
            return StartPoint.IsEqualTo(other.StartPoint, tolerance) && EndPoint.IsEqualTo(other.EndPoint, tolerance);
        }

        #region Triangles

        /// <summary>
        /// Extends this segment at one end to where it meets the edges of a triangle, using the default tolerance.
        /// </summary>
        public bool TryExtendTo(GeoTriangle2 boundary, LineEnd end, out GeoLine2 result) =>
            Triangle2.TryExtendTo(this, boundary, end, out result, Tolerance.Global);

        /// <summary>
        /// Extends this segment at one end to where it meets the edges of a triangle, within a tolerance.
        /// </summary>
        public bool TryExtendTo(GeoTriangle2 boundary, LineEnd end, out GeoLine2 result, Tolerance tolerance) =>
            Triangle2.TryExtendTo(this, boundary, end, out result, tolerance);

        /// <summary>
        /// Trims this segment at one end to where it meets the edges of a triangle, using the default tolerance.
        /// </summary>
        public bool TryTrimTo(GeoTriangle2 boundary, LineEnd end, out GeoLine2 result) =>
            Triangle2.TryTrimTo(this, boundary, end, out result, Tolerance.Global);

        /// <summary>
        /// Trims this segment at one end to where it meets the edges of a triangle, within a tolerance.
        /// </summary>
        public bool TryTrimTo(GeoTriangle2 boundary, LineEnd end, out GeoLine2 result, Tolerance tolerance) =>
            Triangle2.TryTrimTo(this, boundary, end, out result, tolerance);

        /// <summary>
        /// Checks whether this segment runs parallel to an edge of a triangle, using the default tolerance.
        /// </summary>
        public bool IsParallelTo(GeoTriangle2 triangle) => Triangle2.IsParallel(triangle, this);

        /// <summary>
        /// Checks whether this segment runs parallel to an edge of a triangle, within a tolerance.
        /// </summary>
        public bool IsParallelTo(GeoTriangle2 triangle, Tolerance tolerance) =>
            Triangle2.IsParallel(triangle, this, tolerance);

        #endregion
    }
}
