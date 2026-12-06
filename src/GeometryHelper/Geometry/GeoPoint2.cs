using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using GeometryHelper;
using GeometryHelper.Core;
using GeometryHelper.Enums;

namespace GeometryHelper.Geometry
{
    /// <summary>
    /// Represents a 2D point with double precision coordinates.
    /// </summary>
    public readonly partial struct GeoPoint2 : IEquatable<GeoPoint2>
    {
        /// <summary>
        /// Gets the X coordinate of the point.
        /// </summary>
        public double X { get; }

        /// <summary>
        /// Gets the Y coordinate of the point.
        /// </summary>
        public double Y { get; }

        /// <summary>
        /// Gets the point at the origin (0, 0).
        /// </summary>
        public static GeoPoint2 Origin => new GeoPoint2(0.0, 0.0);

        /// <summary>
        /// Initializes a new point at the origin (0, 0).
        /// </summary>
        public GeoPoint2()
        {
            X = 0.0;
            Y = 0.0;
        }

        /// <summary>
        /// Initializes a new point.
        /// </summary>
        /// <param name="x">X coordinate.</param>
        /// <param name="y">Y coordinate.</param>
        public GeoPoint2(double x, double y)
        {
            X = x;
            Y = y;
        }

        /// <summary>
        /// Initializes a new point from another point.
        /// </summary>
        /// <param name="geoPoint">Source point.</param>
        public GeoPoint2(GeoPoint2 geoPoint)
        {
            X = geoPoint.X;
            Y = geoPoint.Y;
        }

        /// <summary>
        /// Creates a copy of this point.
        /// </summary>
        /// <remarks>
        /// Point is a readonly struct, so plain assignment already produces an independent copy and
        /// this method is not needed to avoid sharing. It exists so that every geometry type offers the
        /// same way to ask for a copy.
        /// </remarks>
        /// <returns>A new point with the same coordinates.</returns>
        public GeoPoint2 Clone() => new GeoPoint2(X, Y);

        /// <summary>
        /// Adds a GeoVector2 to the point for translation.
        /// </summary>
        public GeoPoint2 Add(GeoVector2 geoVector) => new GeoPoint2(X + geoVector.X, Y + geoVector.Y);

        /// <summary>
        /// Subtracts a GeoVector2 from the point.
        /// </summary>
        public GeoPoint2 Subtract(GeoVector2 geoVector) => new GeoPoint2(X - geoVector.X, Y - geoVector.Y);

        /// <summary>
        /// Gets the GeoVector2 pointing from this point to another point.
        /// </summary>
        public GeoVector2 GetVectorTo(GeoPoint2 other) => new GeoVector2(other.X - X, other.Y - Y);

        /// <summary>
        /// Calculates the squared Euclidean distance to another point.
        /// </summary>
        public double GetDistanceSquaredTo(GeoPoint2 other) => Distance2.GetDistanceSquaredTo(this, other);

        /// <summary>
        /// Checks whether this point lies on the line segment using default tolerance.
        /// </summary>
        public bool IsPointOn(GeoLine2 line) => Containment2.IsPointOn(line, this, Tolerance.Global);

        /// <summary>
        /// Checks whether this point lies on the line segment within tolerance.
        /// </summary>
        public bool IsPointOn(GeoLine2 line, Tolerance tolerance) => Containment2.IsPointOn(line, this, tolerance);

        /// <summary>
        /// Checks whether this point lies on the polyline using default tolerance.
        /// </summary>
        public bool IsPointOn(GeoPolyline2 polyline) => Containment2.IsPointOn(polyline, this, Tolerance.Global);

        /// <summary>
        /// Checks whether this point lies on the polyline within tolerance.
        /// </summary>
        public bool IsPointOn(GeoPolyline2 polyline, Tolerance tolerance) =>
            Containment2.IsPointOn(polyline, this, tolerance);

        /// <summary>
        /// Checks whether this point lies on the circle circumference using default tolerance.
        /// </summary>
        public bool IsPointOn(GeoCircle2 circle) => Containment2.IsPointOn(circle, this, Tolerance.Global);

        /// <summary>
        /// Checks whether this point lies on the circle circumference within tolerance.
        /// </summary>
        public bool IsPointOn(GeoCircle2 circle, Tolerance tolerance) =>
            Containment2.IsPointOn(circle, this, tolerance);

        /// <summary>
        /// Classifies the location of this point relative to a circle (Inside, OutSide, or OnSide) using default tolerance.
        /// </summary>
        public PointLocation LocateIn(GeoCircle2 circle) => Containment2.Locate(circle, this, Tolerance.Global);

        /// <summary>
        /// Classifies the location of this point relative to a circle (Inside, OutSide, or OnSide) within tolerance.
        /// </summary>
        public PointLocation LocateIn(GeoCircle2 circle, Tolerance tolerance) =>
            Containment2.Locate(circle, this, tolerance);

        /// <summary>
        /// Classifies the location of this point relative to a rectangle (Inside, OutSide, or OnSide) using default tolerance.
        /// </summary>
        public PointLocation LocateIn(GeoRectangle2 rect) => Containment2.Locate(rect, this, Tolerance.Global);

        /// <summary>
        /// Classifies the location of this point relative to a rectangle (Inside, OutSide, or OnSide) within tolerance.
        /// </summary>
        public PointLocation LocateIn(GeoRectangle2 rect, Tolerance tolerance) =>
            Containment2.Locate(rect, this, tolerance);

        /// <summary>
        /// Classifies the location of this point relative to a polygon (Inside, OutSide, or OnSide) using default tolerance.
        /// </summary>
        public PointLocation LocateIn(GeoPolygon2 poly) => Containment2.Locate(poly, this, Tolerance.Global);

        /// <summary>
        /// Classifies the location of this point relative to a polygon (Inside, OutSide, or OnSide) within tolerance.
        /// </summary>
        public PointLocation LocateIn(GeoPolygon2 poly, Tolerance tolerance) =>
            Containment2.Locate(poly, this, tolerance);

        /// <summary>
        /// Classifies the location of this point relative to a polyline (Inside, OutSide, or OnSide) using default tolerance.
        /// </summary>
        public PointLocation LocateIn(GeoPolyline2 polyline) => Containment2.Locate(polyline, this, Tolerance.Global);

        /// <summary>
        /// Classifies the location of this point relative to a polyline (Inside, OutSide, or OnSide) within tolerance.
        /// </summary>
        public PointLocation LocateIn(GeoPolyline2 polyline, Tolerance tolerance) =>
            Containment2.Locate(polyline, this, tolerance);

        /// <summary>
        /// Classifies the location of this point relative to a line segment (OnSide or OutSide) using default tolerance.
        /// </summary>
        public PointLocation LocateIn(GeoLine2 line) => Containment2.Locate(line, this, Tolerance.Global);

        /// <summary>
        /// Classifies the location of this point relative to a line segment (OnSide or OutSide) within tolerance.
        /// </summary>
        public PointLocation LocateIn(GeoLine2 line, Tolerance tolerance) => Containment2.Locate(line, this, tolerance);

        /// <summary>
        /// Gets the midpoint between this point and another point.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public GeoPoint2 GetMiddlePoint(GeoPoint2 other)
        {
            double mx = (X + other.X) * 0.5;
            double my = (Y + other.Y) * 0.5;

            return Math.Abs(mx + my) <= double.MaxValue ? new GeoPoint2(mx, my) : GetMiddlePointSlow(other, mx, my);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private GeoPoint2 GetMiddlePointSlow(GeoPoint2 other, double mx, double my)
        {
            if (!Guard.IsFinite(mx) && Guard.IsFinite(X) && Guard.IsFinite(other.X))
            {
                mx = X * 0.5 + other.X * 0.5;
            }

            if (!Guard.IsFinite(my) && Guard.IsFinite(Y) && Guard.IsFinite(other.Y))
            {
                my = Y * 0.5 + other.Y * 0.5;
            }

            return new GeoPoint2(mx, my);
        }

        /// <summary>
        /// Rotates the point around a center with a specified rotation angle in radians (counter-clockwise).
        /// </summary>
        public GeoPoint2 RotateBy(double angleRad, GeoPoint2 center)
        {
            double cos = Math.Cos(angleRad);
            double sin = Math.Sin(angleRad);
            double dx = X - center.X;
            double dy = Y - center.Y;

            return new GeoPoint2(center.X + dx * cos - dy * sin, center.Y + dx * sin + dy * cos);
        }

        /// <summary>
        /// Scales the distance from the center to this point by a factor.
        /// </summary>
        public GeoPoint2 ScaleBy(double factor, GeoPoint2 center)
        {
            return new GeoPoint2(center.X + (X - center.X) * factor, center.Y + (Y - center.Y) * factor);
        }

        /// <summary>
        /// Compares whether this point is coincident with another point within the allowed tolerance.
        /// </summary>
        public bool IsEqualTo(GeoPoint2 other, Tolerance tolerance) =>
            GetDistanceSquaredTo(other) <= tolerance.EqualPoint * tolerance.EqualPoint;

        /// <summary>
        /// Compares whether this point is coincident with another point using default tolerance.
        /// </summary>
        public bool IsEqualTo(GeoPoint2 other) => IsEqualTo(other, Tolerance.Global);

        /// <summary>
        /// Translates a point by a vector.
        /// </summary>
        /// <param name="p">The point to translate.</param>
        /// <param name="v">The vector to apply.</param>
        /// <returns>A new GeoPoint2 representing the translated position.</returns>
        public static GeoPoint2 operator +(GeoPoint2 p, GeoVector2 v) => p.Add(v);

        /// <summary>
        /// Translates a point back by a vector.
        /// </summary>
        /// <param name="p">The point to translate.</param>
        /// <param name="v">The vector to subtract.</param>
        /// <returns>A new GeoPoint2 representing the translated position.</returns>
        public static GeoPoint2 operator -(GeoPoint2 p, GeoVector2 v) => p.Subtract(v);

        /// <summary>
        /// Calculates the vector from one point to another.
        /// </summary>
        /// <param name="p2">The destination point.</param>
        /// <param name="p1">The start point.</param>
        /// <returns>A GeoVector2 representing the direction and distance from p1 to p2.</returns>
        public static GeoVector2 operator -(GeoPoint2 p2, GeoPoint2 p1) => p1.GetVectorTo(p2);

        /// <summary>
        /// Indicates whether the current point is equal to another point.
        /// </summary>
        /// <param name="other">A point to compare with this point.</param>
        /// <returns>true if the current point is equal to the other parameter; otherwise, false.</returns>
        public bool Equals(GeoPoint2 other) => X.Equals(other.X) && Y.Equals(other.Y);

        /// <summary>
        /// Indicates whether this instance and a specified object are equal.
        /// </summary>
        /// <param name="obj">The object to compare with the current instance.</param>
        /// <returns>true if obj and this instance are the same type and represent the same value; otherwise, false.</returns>
        public override bool Equals(object obj) => obj is GeoPoint2 other && Equals(other);

        /// <summary>
        /// Returns the hash code for this instance.
        /// </summary>
        /// <returns>A 32-bit signed integer that is the hash code for this instance.</returns>
        public override int GetHashCode()
        {
            unchecked
            {
                return (X.GetHashCode() * 397) ^ Y.GetHashCode();
            }
        }

        /// <summary>
        /// Compares two GeoPoint2 instances for equality.
        /// </summary>
        /// <param name="left">The first point.</param>
        /// <param name="right">The second point.</param>
        /// <returns>true if they are equal; otherwise, false.</returns>
        public static bool operator ==(GeoPoint2 left, GeoPoint2 right) => left.Equals(right);

        /// <summary>
        /// Compares two GeoPoint2 instances for inequality.
        /// </summary>
        /// <param name="left">The first point.</param>
        /// <param name="right">The second point.</param>
        /// <returns>true if they are not equal; otherwise, false.</returns>
        public static bool operator !=(GeoPoint2 left, GeoPoint2 right) => !left.Equals(right);

        /// <summary>
        /// Gets whether this is a shape a constructor could have made: every coordinate is a finite number.
        /// </summary>
        /// <remarks>
        /// A value made by a constructor always is. A <c>default</c> one — an element of a new array, or what
        /// the <c>out</c> of a <c>Try</c> method holds when the method said false — may not be, and answers
        /// questions without complaint all the same.
        /// </remarks>
        public bool IsValid => Guard.IsFinite(X) && Guard.IsFinite(Y);

        /// <summary>
        /// Returns the string representation of the point.
        /// </summary>
        /// <returns>A string representation formatted as (X, Y).</returns>
        public override string ToString() =>
            string.Format(CultureInfo.InvariantCulture, "({0:0.###}, {1:0.###})", X, Y);

        /// <summary>
        /// Puts this point of the plane back into space, on the plane of a frame.
        /// </summary>
        /// <param name="frame">The frame it was laid out in.</param>
        /// <returns>The point in space.</returns>
        public GeoPoint3 ToPoint3(GeoCoordinateSystem3 frame) => PlanarMap.ToPoint3(frame, this);

        /// <summary>
        /// Determines which side of a segment this point lies on, using the default tolerance.
        /// </summary>
        /// <param name="line">The segment, read as the infinite line carrying it.</param>
        /// <returns>The side this point lies on, seen looking from the start of the segment to its end.</returns>
        public LineSide GetSideOf(GeoLine2 line) => Containment2.GetSide(line, this);

        /// <summary>
        /// Determines which side of a segment this point lies on, within a tolerance.
        /// </summary>
        /// <param name="line">The segment, read as the infinite line carrying it.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>The side this point lies on, seen looking from the start of the segment to its end.</returns>
        public LineSide GetSideOf(GeoLine2 line, Tolerance tolerance) => Containment2.GetSide(line, this, tolerance);

        /// <summary>
        /// Applies a transformation to this point.
        /// </summary>
        /// <param name="transform">The transformation to apply.</param>
        /// <returns>The transformed point.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the transformation is null.</exception>
        public GeoPoint2 TransformBy(GeoTransform2 transform)
        {
            if (transform == null)
            {
                throw new ArgumentNullException(nameof(transform));
            }

            return transform.Transform(this);
        }

        #region Triangles

        /// <summary>
        /// Classifies where this point is with respect to a triangle, using the default tolerance.
        /// </summary>
        public PointLocation LocateIn(GeoTriangle2 triangle) => Containment2.Locate(triangle, this, Tolerance.Global);

        /// <summary>
        /// Classifies where this point is with respect to a triangle, within a tolerance.
        /// </summary>
        public PointLocation LocateIn(GeoTriangle2 triangle, Tolerance tolerance) =>
            Containment2.Locate(triangle, this, tolerance);

        #endregion
    }
}
