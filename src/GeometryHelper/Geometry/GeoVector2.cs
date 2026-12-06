using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using GeometryHelper;
using GeometryHelper.Core;

namespace GeometryHelper.Geometry
{
    /// <summary>
    /// Represents a 2D vector with double precision coordinates.
    /// </summary>
    public readonly struct GeoVector2 : IEquatable<GeoVector2>
    {
        /// <summary>
        /// Gets the X coordinate of the vector.
        /// </summary>
        public double X { get; }

        /// <summary>
        /// Gets the Y coordinate of the vector.
        /// </summary>
        public double Y { get; }

        /// <summary>
        /// Gets the zero vector (0, 0).
        /// </summary>
        public static GeoVector2 Zero => new GeoVector2(0.0, 0.0);

        /// <summary>
        /// Gets the unit vector along the X-axis (1, 0).
        /// </summary>
        public static GeoVector2 XAxis => new GeoVector2(1.0, 0.0);

        /// <summary>
        /// Gets the unit vector along the Y-axis (0, 1).
        /// </summary>
        public static GeoVector2 YAxis => new GeoVector2(0.0, 1.0);

        /// <summary>
        /// Initializes a new vector.
        /// </summary>
        /// <param name="x">X component.</param>
        /// <param name="y">Y component.</param>
        public GeoVector2(double x, double y)
        {
            X = x;
            Y = y;
        }

        /// <summary>
        /// Creates a copy of this vector.
        /// </summary>
        /// <remarks>
        /// Vector is a readonly struct, so plain assignment already produces an independent copy and
        /// this method is not needed to avoid sharing. It exists so that every geometry type offers the
        /// same way to ask for a copy.
        /// </remarks>
        /// <returns>A new vector with the same components.</returns>
        public GeoVector2 Clone() => new GeoVector2(X, Y);

        /// <summary>
        /// Gets the length of the vector.
        /// </summary>
        public double Length
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                double sum = X * X + Y * Y;
                return sum >= 1E-292 && sum <= double.MaxValue ? Math.Sqrt(sum) : HypotSlow(X, Y);
            }
        }

        /// <summary>
        /// Gets the Euclidean norm of two components without intermediate overflow or underflow, keeping the direct
        /// formula bit-for-bit on ordinary magnitudes.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static double Hypot(double x, double y)
        {
            double sum = x * x + y * y;
            return sum >= 1E-292 && sum <= double.MaxValue ? Math.Sqrt(sum) : HypotSlow(x, y);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double HypotSlow(double x, double y)
        {
            if (double.IsNaN(x) || double.IsNaN(y))
            {
                return double.NaN;
            }

            double ax = Math.Abs(x);
            double ay = Math.Abs(y);

            if (double.IsInfinity(ax) || double.IsInfinity(ay))
            {
                return double.PositiveInfinity;
            }

            double max = ax > ay ? ax : ay;

            if (max == 0.0)
            {
                return 0.0;
            }

            double ratio = (ax > ay ? ay : ax) / max;
            return max * Math.Sqrt(1.0 + ratio * ratio);
        }

        /// <summary>
        /// Gets the squared length of the vector.
        /// </summary>
        public double LengthSquared => X * X + Y * Y;

        /// <summary>
        /// Gets the normalized unit vector. Throws InvalidOperationException if the vector length is zero, or if a coordinate is not a finite number.
        /// </summary>
        public GeoVector2 Normalize()
        {
            if (!TryGetNormal(out GeoVector2 normal))
            {
                // A coordinate that is not a finite number leaves no direction for that reason, not for a length of nought.
                Guard.FiniteShape(IsValid);

                throw new InvalidOperationException("Cannot normalize a zero-length vector.");
            }
            return normal;
        }

        /// <summary>
        /// Tries to normalize the vector without throwing an exception using default tolerance.
        /// </summary>
        public bool TryGetNormal(out GeoVector2 normal)
        {
            return TryGetNormal(out normal, Tolerance.Global);
        }

        /// <summary>
        /// Tries to normalize the vector with a specific tolerance.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryGetNormal(out GeoVector2 normal, Tolerance tolerance)
        {
            double sum = X * X + Y * Y;

            if (sum >= 1E-292 && sum <= double.MaxValue)
            {
                double len = Math.Sqrt(sum);

                if (len > tolerance.EqualVector)
                {
                    normal = new GeoVector2(X / len, Y / len);
                    return true;
                }

                normal = Zero;
                return false;
            }

            return TryGetNormalSlow(out normal, tolerance);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool TryGetNormalSlow(out GeoVector2 normal, Tolerance tolerance)
        {
            if (!IsValid)
            {
                normal = Zero;
                return false;
            }

            double max = Math.Max(Math.Abs(X), Math.Abs(Y));

            if (max > 0.0 && Guard.IsFinite(max))
            {
                double sx = X / max;
                double sy = Y / max;
                double sLen = Math.Sqrt(sx * sx + sy * sy);

                if (sLen > 0.0 && max * sLen > tolerance.EqualVector)
                {
                    normal = new GeoVector2(sx / sLen, sy / sLen);
                    return true;
                }
            }

            normal = Zero;
            return false;
        }

        /// <summary>
        /// Adds this vector to another vector.
        /// </summary>
        public GeoVector2 Add(GeoVector2 other) => new GeoVector2(X + other.X, Y + other.Y);

        /// <summary>
        /// Subtracts another vector from this vector.
        /// </summary>
        public GeoVector2 Subtract(GeoVector2 other) => new GeoVector2(X - other.X, Y - other.Y);

        /// <summary>
        /// Multiplies vector components by a scalar.
        /// </summary>
        public GeoVector2 Multiply(double scalar) => new GeoVector2(X * scalar, Y * scalar);

        /// <summary>
        /// Calculates the dot product with another vector.
        /// </summary>
        public double DotProduct(GeoVector2 other) => X * other.X + Y * other.Y;

        /// <summary>
        /// Calculates the 2D cross product with another vector (returns the Z component).
        /// </summary>
        public double CrossProduct(GeoVector2 other) => X * other.Y - Y * other.X;

        /// <summary>
        /// Gets the perpendicular vector by rotating 90 degrees counter-clockwise.
        /// </summary>
        public GeoVector2 GetPerpendicularVector() => new GeoVector2(-Y, X);

        /// <summary>
        /// Rotates the vector by an angle in radians (counter-clockwise).
        /// </summary>
        public GeoVector2 RotateBy(double angleRad)
        {
            double cos = Math.Cos(angleRad);
            double sin = Math.Sin(angleRad);
            return new GeoVector2(X * cos - Y * sin, X * sin + Y * cos);
        }

        /// <summary>
        /// Gets the unsigned angle to another vector in radians, in the range [0, PI].
        /// </summary>
        public double GetAngleTo(GeoVector2 other)
        {
            if (IsZeroLength() || other.IsZeroLength())
            {
                throw new InvalidOperationException("Cannot calculate the angle to or from a zero-length vector.");
            }

            // Use Atan2(|cross|, dot) instead of Acos(dot). Acos loses accuracy severely when two
            // vectors are nearly collinear or nearly opposite: its derivative approaches infinity near
            // ±1, so rounding errors around 1e-16 of the dot product are amplified to angle errors around 1e-8.
            // Atan2 is stable across the entire range and does not require normalization: both arguments are proportional to |a|*|b|.
            double cross = X * other.Y - Y * other.X;
            double dot = X * other.X + Y * other.Y;

            if (Math.Abs(cross + dot) <= double.MaxValue && (cross != 0.0 || dot != 0.0))
            {
                return Math.Atan2(Math.Abs(cross), dot);
            }

            return GetAngleToSlow(other, cross, dot, signed: false);
        }

        /// <summary>
        /// Gets the signed angle to another vector in radians, in the range (-PI, PI].
        /// </summary>
        public double GetSignedAngleTo(GeoVector2 other)
        {
            if (IsZeroLength() || other.IsZeroLength())
            {
                throw new InvalidOperationException("Cannot calculate the angle to or from a zero-length vector.");
            }

            double cross = X * other.Y - Y * other.X;
            double dot = X * other.X + Y * other.Y;

            if (Math.Abs(cross + dot) <= double.MaxValue && (cross != 0.0 || dot != 0.0))
            {
                return Math.Atan2(cross, dot);
            }

            return GetAngleToSlow(other, cross, dot, signed: true);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private double GetAngleToSlow(GeoVector2 other, double cross, double dot, bool signed)
        {
            if (IsValid && other.IsValid)
            {
                double s1 = Math.Max(Math.Abs(X), Math.Abs(Y));
                double s2 = Math.Max(Math.Abs(other.X), Math.Abs(other.Y));

                if (s1 > 0.0 && s2 > 0.0)
                {
                    double ax = X / s1;
                    double ay = Y / s1;
                    double bx = other.X / s2;
                    double by = other.Y / s2;
                    cross = ax * by - ay * bx;
                    dot = ax * bx + ay * by;
                }
            }

            return Math.Atan2(signed ? cross : Math.Abs(cross), dot);
        }

        /// <summary>
        /// Checks whether the vector has zero length using default tolerance.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsZeroLength() => IsZeroLength(Tolerance.Global);

        /// <summary>
        /// Checks whether the vector has zero length within tolerance.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsZeroLength(Tolerance tolerance)
        {
            double tol = tolerance.EqualVector;
            double sq = X * X + Y * Y;
            return sq > 0.0 ? sq <= tol * tol : IsZeroLengthSlow(sq, tol);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool IsZeroLengthSlow(double sq, double tol)
        {
            if (double.IsNaN(sq))
            {
                return false;
            }

            return (X == 0.0 && Y == 0.0) || HypotSlow(X, Y) <= tol;
        }

        /// <summary>
        /// Compares whether this vector equals another vector using default tolerance.
        /// </summary>
        public bool IsEqualTo(GeoVector2 other) => IsEqualTo(other, Tolerance.Global);

        /// <summary>
        /// Compares whether this vector equals another vector within tolerance.
        /// </summary>
        public bool IsEqualTo(GeoVector2 other, Tolerance tolerance)
        {
            double dx = X - other.X;
            double dy = Y - other.Y;
            return dx * dx + dy * dy <= tolerance.EqualVector * tolerance.EqualVector;
        }

        /// <summary>
        /// Checks whether this vector is parallel to another vector using default tolerance.
        /// </summary>
        public bool IsParallelTo(GeoVector2 other) => Parallel2.IsParallel(this, other, Tolerance.Global);

        /// <summary>
        /// Checks whether this vector is parallel to another vector within angular tolerance.
        /// </summary>
        public bool IsParallelTo(GeoVector2 other, Tolerance tolerance) => Parallel2.IsParallel(this, other, tolerance);

        /// <summary>
        /// Checks whether this vector is perpendicular to another vector using default tolerance.
        /// </summary>
        public bool IsPerpendicularTo(GeoVector2 other) => Parallel2.IsPerpendicular(this, other, Tolerance.Global);

        /// <summary>
        /// Checks whether this vector is perpendicular to another vector within angular tolerance.
        /// </summary>
        public bool IsPerpendicularTo(GeoVector2 other, Tolerance tolerance) =>
            Parallel2.IsPerpendicular(this, other, tolerance);

        /// <summary>
        /// Checks whether this vector is parallel to a line segment using default tolerance.
        /// </summary>
        public bool IsParallelTo(GeoLine2 line) => Parallel2.IsParallel(line, this, Tolerance.Global);

        /// <summary>
        /// Checks whether this vector is parallel to a line segment within angular tolerance.
        /// </summary>
        public bool IsParallelTo(GeoLine2 line, Tolerance tolerance) => Parallel2.IsParallel(line, this, tolerance);

        /// <summary>
        /// Checks whether this vector is perpendicular to a line segment using default tolerance.
        /// </summary>
        public bool IsPerpendicularTo(GeoLine2 line) => Parallel2.IsPerpendicular(line, this, Tolerance.Global);

        /// <summary>
        /// Checks whether this vector is perpendicular to a line segment within angular tolerance.
        /// </summary>
        public bool IsPerpendicularTo(GeoLine2 line, Tolerance tolerance) =>
            Parallel2.IsPerpendicular(line, this, tolerance);

        /// <summary>
        /// Projects this vector onto another axis vector.
        /// </summary>
        public GeoVector2 ProjectOnto(GeoVector2 axis) => Projection2.Project(this, axis);

        /// <summary>
        /// Adds two vectors.
        /// </summary>
        /// <param name="v1">The first vector.</param>
        /// <param name="v2">The second vector.</param>
        /// <returns>A new GeoVector2 representing the sum of the two vectors.</returns>
        public static GeoVector2 operator +(GeoVector2 v1, GeoVector2 v2) => v1.Add(v2);

        /// <summary>
        /// Subtracts one vector from another.
        /// </summary>
        /// <param name="v1">The vector to subtract from.</param>
        /// <param name="v2">The vector to subtract.</param>
        /// <returns>A new GeoVector2 representing the difference of the two vectors.</returns>
        public static GeoVector2 operator -(GeoVector2 v1, GeoVector2 v2) => v1.Subtract(v2);

        /// <summary>
        /// Negates a vector.
        /// </summary>
        /// <param name="v">The vector to negate.</param>
        /// <returns>A new GeoVector2 with negated coordinates.</returns>
        public static GeoVector2 operator -(GeoVector2 v) => new GeoVector2(-v.X, -v.Y);

        /// <summary>
        /// Multiplies a vector by a scalar.
        /// </summary>
        /// <param name="v">The vector.</param>
        /// <param name="s">The scalar value.</param>
        /// <returns>A new GeoVector2 scaled by s.</returns>
        public static GeoVector2 operator *(GeoVector2 v, double s) => v.Multiply(s);

        /// <summary>
        /// Multiplies a vector by a scalar.
        /// </summary>
        /// <param name="s">The scalar value.</param>
        /// <param name="v">The vector.</param>
        /// <returns>A new GeoVector2 scaled by s.</returns>
        public static GeoVector2 operator *(double s, GeoVector2 v) => v.Multiply(s);

        /// <summary>
        /// Divides a vector by a scalar.
        /// </summary>
        /// <param name="v">The vector.</param>
        /// <param name="s">The scalar value.</param>
        /// <returns>A new GeoVector2 divided by s.</returns>
        public static GeoVector2 operator /(GeoVector2 v, double s) => new GeoVector2(v.X / s, v.Y / s);

        /// <summary>
        /// Indicates whether the current vector is equal to another vector.
        /// </summary>
        /// <param name="other">A vector to compare with this vector.</param>
        /// <returns>true if the current vector is equal to the other parameter; otherwise, false.</returns>
        public bool Equals(GeoVector2 other) => X.Equals(other.X) && Y.Equals(other.Y);

        /// <summary>
        /// Indicates whether this instance and a specified object are equal.
        /// </summary>
        /// <param name="obj">The object to compare with the current instance.</param>
        /// <returns>true if obj and this instance are the same type and represent the same value; otherwise, false.</returns>
        public override bool Equals(object obj) => obj is GeoVector2 other && Equals(other);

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
        /// Compares two GeoVector2 instances for equality.
        /// </summary>
        /// <param name="left">The first vector.</param>
        /// <param name="right">The second vector.</param>
        /// <returns>true if they are equal; otherwise, false.</returns>
        public static bool operator ==(GeoVector2 left, GeoVector2 right) => left.Equals(right);

        /// <summary>
        /// Compares two GeoVector2 instances for inequality.
        /// </summary>
        /// <param name="left">The first vector.</param>
        /// <param name="right">The second vector.</param>
        /// <returns>true if they are not equal; otherwise, false.</returns>
        public static bool operator !=(GeoVector2 left, GeoVector2 right) => !left.Equals(right);

        /// <summary>
        /// Gets whether this is a shape a constructor could have made: every component is a finite number.
        /// </summary>
        /// <remarks>
        /// A value made by a constructor always is. A <c>default</c> one — an element of a new array, or what
        /// the <c>out</c> of a <c>Try</c> method holds when the method said false — may not be, and answers
        /// questions without complaint all the same.
        /// </remarks>
        public bool IsValid => Guard.IsFinite(X) && Guard.IsFinite(Y);

        /// <summary>
        /// Returns the string representation of the vector.
        /// </summary>
        /// <returns>A string representation formatted as (X, Y).</returns>
        public override string ToString() =>
            string.Format(CultureInfo.InvariantCulture, "({0:0.###}, {1:0.###})", X, Y);

        /// <summary>
        /// Puts this vector of the plane back into space, parallel to the plane of a frame.
        /// </summary>
        /// <param name="frame">The frame it was laid out in.</param>
        /// <returns>The vector in space.</returns>
        public GeoVector3 ToVector3(GeoCoordinateSystem3 frame) => PlanarMap.ToVector3(frame, this);

        /// <summary>
        /// Determines whether this vector points the same way as another, using the default tolerance.
        /// </summary>
        /// <param name="other">The vector to compare with.</param>
        /// <returns>true if the vectors are parallel and point the same way; otherwise, false.</returns>
        public bool IsCodirectionalTo(GeoVector2 other) => Parallel2.IsCodirectional(this, other);

        /// <summary>
        /// Determines whether this vector points the same way as another, within a tolerance.
        /// </summary>
        /// <param name="other">The vector to compare with.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true if the vectors are parallel and point the same way; otherwise, false.</returns>
        public bool IsCodirectionalTo(GeoVector2 other, Tolerance tolerance) =>
            Parallel2.IsCodirectional(this, other, tolerance);

        /// <summary>
        /// Applies a transformation to this vector. The translation does not touch a vector.
        /// </summary>
        /// <param name="transform">The transformation to apply.</param>
        /// <returns>The transformed vector.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the transformation is null.</exception>
        public GeoVector2 TransformBy(GeoTransform2 transform)
        {
            if (transform == null)
            {
                throw new ArgumentNullException(nameof(transform));
            }

            return transform.Transform(this);
        }
    }
}
