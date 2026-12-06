using System;
using System.Collections.Generic;
using System.Globalization;

namespace GeometryHelper.Geometry
{
    /// <summary>
    /// Represents a 2D transformation as a 3x3 homogeneous matrix, covering translation, rotation, scaling
    /// and mirroring.
    /// <para>
    /// The matrix is stored row-major and applied on the left, so <c>a.Multiply(b)</c> means "apply b, then
    /// a", the usual convention for column vectors. Instances are immutable: every operation returns a new
    /// transformation rather than changing this one. It is the counterpart in the plane of
    /// <see cref="GeoTransform3"/>, and the two are built and read the same way.
    /// </para>
    /// </summary>
    public sealed class GeoTransform2 : IEquatable<GeoTransform2>
    {
        private readonly double[,] _m;

        /// <summary>
        /// Initializes an identity transformation.
        /// </summary>
        public GeoTransform2()
        {
            _m = new double[3, 3];
            _m[0, 0] = 1.0;
            _m[1, 1] = 1.0;
            _m[2, 2] = 1.0;
        }

        /// <summary>
        /// Initializes a transformation from a 3x3 matrix.
        /// </summary>
        /// <param name="matrix">The matrix, row-major, copied on construction.</param>
        /// <exception cref="ArgumentNullException">Thrown when the matrix is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the array is not 3x3 or its last row is not [0, 0, 1].</exception>
        public GeoTransform2(double[,] matrix)
        {
            if (matrix == null)
            {
                throw new ArgumentNullException(nameof(matrix));
            }

            if (matrix.GetLength(0) != 3 || matrix.GetLength(1) != 3)
            {
                throw new ArgumentException("A 2D transformation needs a 3x3 matrix.", nameof(matrix));
            }

            if (!(matrix[2, 0] == 0.0 && matrix[2, 1] == 0.0 && matrix[2, 2] == 1.0))
            {
                throw new ArgumentException(
                    "The last row of a 2D affine transformation matrix must be [0, 0, 1].",
                    nameof(matrix)
                );
            }

            _m = new double[3, 3];
            Array.Copy(matrix, _m, matrix.Length);
        }

        /// <summary>
        /// Gets the identity transformation, which leaves everything where it is.
        /// </summary>
        public static GeoTransform2 Identity => new GeoTransform2();

        /// <summary>
        /// Gets the matrix entry at a row and column, counted from zero.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when either index is outside 0 to 2.</exception>
        public double this[int row, int column]
        {
            get
            {
                if (row < 0 || row > 2)
                {
                    throw new ArgumentOutOfRangeException(nameof(row));
                }

                if (column < 0 || column > 2)
                {
                    throw new ArgumentOutOfRangeException(nameof(column));
                }

                return _m[row, column];
            }
        }

        /// <summary>
        /// Creates a copy of this transformation.
        /// </summary>
        public GeoTransform2 Clone() => new GeoTransform2(_m);

        /// <summary>
        /// Whether every entry of the matrix is a finite number: what a shape that refuses a vertex of NaN asks of the
        /// transformation that moves it.
        /// </summary>
        internal bool IsFinite
        {
            get
            {
                foreach (double entry in _m)
                {
                    if (!Guard.IsFinite(entry))
                    {
                        return false;
                    }
                }

                return true;
            }
        }

        #region Factories

        /// <summary>
        /// Creates a translation.
        /// </summary>
        /// <param name="vector">How far to move, and in which direction.</param>
        public static GeoTransform2 Translation(GeoVector2 vector)
        {
            GeoTransform2 t = new GeoTransform2();
            t._m[0, 2] = vector.X;
            t._m[1, 2] = vector.Y;
            return t;
        }

        /// <summary>
        /// Creates a rotation about the origin.
        /// </summary>
        /// <param name="angleRad">The angle in radians, counter-clockwise.</param>
        public static GeoTransform2 Rotation(double angleRad)
        {
            GeoTransform2 t = new GeoTransform2();
            double cos = Math.Cos(angleRad);
            double sin = Math.Sin(angleRad);
            t._m[0, 0] = cos;
            t._m[0, 1] = -sin;
            t._m[1, 0] = sin;
            t._m[1, 1] = cos;
            return t;
        }

        /// <summary>
        /// Creates a rotation about a point.
        /// </summary>
        /// <param name="center">The point that stays where it is.</param>
        /// <param name="angleRad">The angle in radians, counter-clockwise.</param>
        public static GeoTransform2 Rotation(GeoPoint2 center, double angleRad)
        {
            GeoVector2 toCenter = new GeoVector2(center.X, center.Y);

            return Translation(toCenter).Multiply(Rotation(angleRad)).Multiply(Translation(toCenter.Multiply(-1.0)));
        }

        /// <summary>
        /// Creates a uniform scaling about the origin.
        /// </summary>
        /// <param name="factor">How much to stretch by; a negative factor also turns the shape round.</param>
        public static GeoTransform2 Scaling(double factor) => Scaling(factor, factor);

        /// <summary>
        /// Creates a scaling about the origin with a factor per axis.
        /// </summary>
        /// <param name="factorX">How much to stretch along X.</param>
        /// <param name="factorY">How much to stretch along Y.</param>
        public static GeoTransform2 Scaling(double factorX, double factorY)
        {
            GeoTransform2 t = new GeoTransform2();
            t._m[0, 0] = factorX;
            t._m[1, 1] = factorY;
            return t;
        }

        /// <summary>
        /// Creates a uniform scaling about a point.
        /// </summary>
        /// <param name="center">The point that stays where it is.</param>
        /// <param name="factor">How much to stretch by.</param>
        public static GeoTransform2 Scaling(GeoPoint2 center, double factor)
        {
            GeoVector2 toCenter = new GeoVector2(center.X, center.Y);

            return Translation(toCenter).Multiply(Scaling(factor)).Multiply(Translation(toCenter.Multiply(-1.0)));
        }

        /// <summary>
        /// Creates a reflection across the line carrying a segment.
        /// </summary>
        /// <param name="line">The segment, read as the infinite line carrying it.</param>
        /// <returns>The transformation that mirrors everything across that line.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the segment has no length, its two ends one point.</exception>
        /// <remarks>
        /// A reflection turns a shape round: a polygon that ran counter-clockwise comes back clockwise, and
        /// its signed area changes sign while its area does not.
        /// <para>
        /// A segment of any length carries its line: the segment from (0, 0) to (0.000007, 0.000007) mirrors (1, 0) to
        /// (0, 1), where it was read within the global vector tolerance of 1E-5 as having no direction and refused.
        /// </para>
        /// <para>
        /// A line at 45 degrees swaps the two coordinates, and its matrix has whole numbers for entries: (0, 10) across
        /// the line y = x comes to (10, 0), where built from the unit direction (0.7071067811865476, 0.7071067811865476)
        /// it came to 9.999999999999998. The matrix is built from the direction divided by its greatest component,
        /// over its squared length.
        /// </para>
        /// </remarks>
        /// <exception cref="ArgumentException">Thrown when the segment has an end that is not a finite point.</exception>
        public static GeoTransform2 Mirror(GeoLine2 line)
        {
            GeoVector2 along = line.StartPoint.GetVectorTo(line.EndPoint);

            if (!along.TryGetNormal(out GeoVector2 unit, default(Tolerance)))
            {
                Guard.Argument(line.IsValid, nameof(line), "The line has a coordinate that is not a finite number.");

                throw new InvalidOperationException("A segment with no length carries no line to mirror across.");
            }

            // Reflection across the line through the origin along (ux, uy), then carried to the line itself.
            double greatest = Math.Max(Math.Abs(unit.X), Math.Abs(unit.Y));
            double ux = unit.X / greatest;
            double uy = unit.Y / greatest;
            double squared = ux * ux + uy * uy;
            GeoTransform2 t = new GeoTransform2();
            double xx = ux * ux;
            double yy = uy * uy;
            double xy = 2.0 * ux * uy;
            t._m[0, 0] = (xx - yy) / squared;
            t._m[0, 1] = xy / squared;
            t._m[1, 0] = xy / squared;
            t._m[1, 1] = (yy - xx) / squared;

            GeoVector2 toStart = new GeoVector2(line.StartPoint.X, line.StartPoint.Y);

            return Translation(toStart).Multiply(t).Multiply(Translation(toStart.Multiply(-1.0)));
        }

        /// <summary>
        /// Creates the transformation that takes the world frame to a local frame: the origin to
        /// <paramref name="origin"/> and the X axis along <paramref name="xAxis"/>.
        /// </summary>
        /// <param name="origin">Where the origin lands.</param>
        /// <param name="xAxis">Which way the X axis points; its length does not matter.</param>
        /// <exception cref="ArgumentException">Thrown when the axis has a coordinate that is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the axis has no length.</exception>
        /// <remarks>
        /// This is what to use to place a drawing: build its geometry about the origin, then move the whole
        /// of it into place with one transformation. Its inverse reads a placed drawing back into local
        /// coordinates.
        /// </remarks>
        public static GeoTransform2 FromFrame(GeoPoint2 origin, GeoVector2 xAxis)
        {
            if (!xAxis.TryGetNormal(out GeoVector2 unit, default(Tolerance)))
            {
                Guard.Argument(xAxis.IsValid, nameof(xAxis), "The axis has a coordinate that is not a finite number.");

                throw new InvalidOperationException("A frame needs an X axis with a length.");
            }

            GeoTransform2 t = new GeoTransform2();
            t._m[0, 0] = unit.X;
            t._m[0, 1] = -unit.Y;
            t._m[0, 2] = origin.X;
            t._m[1, 0] = unit.Y;
            t._m[1, 1] = unit.X;
            t._m[1, 2] = origin.Y;
            return t;
        }

        /// <summary>
        /// Gets the transformation that places geometry built about the origin into a local coordinate
        /// system.
        /// </summary>
        /// <param name="system">The system to place it in.</param>
        /// <returns>The transformation; <see cref="ToCoordinateSystem"/> reads placed geometry back into that system.</returns>
        /// <remarks>
        /// The counterpart of <see cref="GeoTransform3.FromCoordinateSystem"/> in the plane. Reading back needs
        /// no inverse: <see cref="ToCoordinateSystem"/> gives it for whole shapes, and
        /// <see cref="GeoCoordinateSystem2.ToLocal(GeoPoint2)"/> for a single point.
        /// </remarks>
        public static GeoTransform2 FromCoordinateSystem(GeoCoordinateSystem2 system) =>
            FromFrame(system.Origin, system.XAxis);

        /// <summary>
        /// Gets the transformation that reads geometry of the drawing in a local coordinate system, the
        /// reverse of <see cref="FromCoordinateSystem"/>.
        /// </summary>
        /// <param name="system">The system to read it in.</param>
        /// <returns>The transformation; <see cref="FromCoordinateSystem"/> puts what it reads back.</returns>
        /// <remarks>
        /// The counterpart of <see cref="GeoTransform3.ToCoordinateSystem"/> in the plane: for a whole shape,
        /// through <c>TransformBy</c>, what <see cref="GeoCoordinateSystem2.ToLocal(GeoPoint2)"/> is for a point.
        /// A frame is rigid, so its axes become the rows as they stand and nothing is inverted.
        /// </remarks>
        public static GeoTransform2 ToCoordinateSystem(GeoCoordinateSystem2 system)
        {
            GeoTransform2 t = new GeoTransform2();
            GeoVector2 origin = new GeoVector2(system.Origin.X, system.Origin.Y);

            t._m[0, 0] = system.XAxis.X;
            t._m[0, 1] = system.XAxis.Y;
            t._m[0, 2] = -system.XAxis.DotProduct(origin);
            t._m[1, 0] = system.YAxis.X;
            t._m[1, 1] = system.YAxis.Y;
            t._m[1, 2] = -system.YAxis.DotProduct(origin);
            return t;
        }

        #endregion

        #region Combining and inverting

        /// <summary>
        /// Multiplies this transformation by another: the result applies <paramref name="other"/> first,
        /// then this one.
        /// </summary>
        /// <param name="other">The transformation applied first.</param>
        /// <exception cref="ArgumentNullException">Thrown when the other transformation is null.</exception>
        public GeoTransform2 Multiply(GeoTransform2 other)
        {
            if (other == null)
            {
                throw new ArgumentNullException(nameof(other));
            }

            double[,] result = new double[3, 3];

            for (int row = 0; row < 2; row++)
            {
                for (int column = 0; column < 3; column++)
                {
                    double sum = 0.0;
                    for (int k = 0; k < 3; k++)
                    {
                        sum += _m[row, k] * other._m[k, column];
                    }
                    result[row, column] = sum;
                }
            }

            result[2, 2] = 1.0;

            return new GeoTransform2(result);
        }

        /// <summary>
        /// Multiplies two transformations: the result applies <paramref name="right"/> first, then
        /// <paramref name="left"/>.
        /// </summary>
        public static GeoTransform2 operator *(GeoTransform2 left, GeoTransform2 right)
        {
            if (left == null)
                throw new ArgumentNullException(nameof(left));

            return left.Multiply(right);
        }

        /// <summary>
        /// Gets the determinant of the linear part: the factor the transformation multiplies areas by,
        /// negative when it also turns shapes round.
        /// </summary>
        public double GetDeterminant() => _m[0, 0] * _m[1, 1] - _m[0, 1] * _m[1, 0];

        /// <summary>
        /// Gets the product of the lengths the basis vectors land at, which is how large an area the
        /// transformation would cover if its axes were square to each other.
        /// </summary>
        /// <remarks>
        /// The columns are where the basis vectors land. Dividing the determinant by this gives the sine of
        /// the angle between them, which is what "nearly degenerate" means, and it is the same reading
        /// <see cref="GeoTransform3"/> takes.
        /// </remarks>
        private double GetAxisScale()
        {
            return GeoVector2.Hypot(_m[0, 0], _m[1, 0]) * GeoVector2.Hypot(_m[0, 1], _m[1, 1]);
        }

        /// <summary>
        /// Gets the transformation that undoes this one, using the default tolerance.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the transformation cannot be undone.</exception>
        public GeoTransform2 Inverse() => Inverse(Tolerance.Global);

        /// <summary>
        /// Gets the transformation that undoes this one, within a tolerance.
        /// </summary>
        /// <param name="tolerance">The tolerance the determinant is judged against, relative to the size of the transformation.</param>
        /// <exception cref="InvalidOperationException">Thrown when the transformation cannot be undone.</exception>
        public GeoTransform2 Inverse(Tolerance tolerance)
        {
            if (!TryGetInverse(out GeoTransform2 inverse, tolerance))
            {
                throw new InvalidOperationException("This transformation flattens the plane, so nothing undoes it.");
            }

            return inverse;
        }

        /// <summary>
        /// Tries to get the transformation that undoes this one, using the default tolerance.
        /// </summary>
        /// <param name="inverse">The inverse, or the identity when the method returns false.</param>
        /// <returns>true if the transformation can be undone; otherwise, false.</returns>
        public bool TryGetInverse(out GeoTransform2 inverse) => TryGetInverse(out inverse, Tolerance.Global);

        /// <summary>
        /// Tries to get the transformation that undoes this one, within a tolerance.
        /// </summary>
        /// <param name="inverse">The inverse, or the identity when the method returns false.</param>
        /// <param name="tolerance">The tolerance the determinant is judged against, relative to the size of the transformation.</param>
        /// <returns>true if the transformation can be undone; otherwise, false.</returns>
        /// <remarks>
        /// The determinant is judged against the size of the transformation rather than against zero: two
        /// axes of unit length turned almost onto each other give a determinant near zero, and inverting
        /// that yields numbers so large they mean nothing. Scaling both axes by a thousandth gives a
        /// determinant just as small while being perfectly invertible, which is why the test is relative.
        /// </remarks>
        public bool TryGetInverse(out GeoTransform2 inverse, Tolerance tolerance)
        {
            if (!IsFinite)
            {
                inverse = Identity;
                return false;
            }

            double determinant = GetDeterminant();
            double axisScale = GetAxisScale();
            double[,] result = new double[3, 3];

            if (
                Guard.IsFinite(determinant)
                && Guard.IsFinite(axisScale)
                && Math.Abs(determinant) >= 1E-300
                && Math.Abs(determinant) > tolerance.EqualVector * axisScale
            )
            {
                double inverseDeterminant = 1.0 / determinant;
                result[0, 0] = _m[1, 1] * inverseDeterminant;
                result[0, 1] = -_m[0, 1] * inverseDeterminant;
                result[1, 0] = -_m[1, 0] * inverseDeterminant;
                result[1, 1] = _m[0, 0] * inverseDeterminant;
            }
            else if (!Guard.IsFinite(determinant) || !Guard.IsFinite(axisScale) || Math.Abs(determinant) < 1E-300)
            {
                // Very large or tiny linear entries overflow or underflow (or leave subnormal) determinant and
                // axisScale; scale the 2x2 block by its largest entry before checking invertibility and inverting.
                double scale = GeoTriangle2.MaxMagnitude(_m[0, 0], _m[0, 1], _m[1, 0], _m[1, 1]);

                if (!(scale > 0.0) || !Guard.IsFinite(scale))
                {
                    inverse = Identity;
                    return false;
                }

                double a = _m[0, 0] / scale;
                double b = _m[0, 1] / scale;
                double c = _m[1, 0] / scale;
                double d = _m[1, 1] / scale;
                double scaledDet = a * d - b * c;
                double scaledAxis = Math.Sqrt(a * a + c * c) * Math.Sqrt(b * b + d * d);

                if (!(Math.Abs(scaledDet) > tolerance.EqualVector * scaledAxis))
                {
                    inverse = Identity;
                    return false;
                }

                result[0, 0] = (d / scaledDet) / scale;
                result[0, 1] = (-b / scaledDet) / scale;
                result[1, 0] = (-c / scaledDet) / scale;
                result[1, 1] = (a / scaledDet) / scale;
            }
            else
            {
                inverse = Identity;
                return false;
            }

            // The translation moves by the inverse of the linear part applied to it, negated.
            result[0, 2] = -(result[0, 0] * _m[0, 2] + result[0, 1] * _m[1, 2]);
            result[1, 2] = -(result[1, 0] * _m[0, 2] + result[1, 1] * _m[1, 2]);
            result[2, 2] = 1.0;

            GeoTransform2 candidate = new GeoTransform2(result);

            if (!candidate.IsFinite)
            {
                inverse = Identity;
                return false;
            }

            inverse = candidate;
            return true;
        }

        #endregion

        #region Transforming shapes

        /// <summary>
        /// Transforms a point.
        /// </summary>
        public GeoPoint2 Transform(GeoPoint2 point)
        {
            return new GeoPoint2(
                _m[0, 0] * point.X + _m[0, 1] * point.Y + _m[0, 2],
                _m[1, 0] * point.X + _m[1, 1] * point.Y + _m[1, 2]
            );
        }

        /// <summary>
        /// Transforms a vector, which the translation does not touch.
        /// </summary>
        public GeoVector2 Transform(GeoVector2 vector)
        {
            return new GeoVector2(_m[0, 0] * vector.X + _m[0, 1] * vector.Y, _m[1, 0] * vector.X + _m[1, 1] * vector.Y);
        }

        /// <summary>
        /// Transforms a segment.
        /// </summary>
        public GeoLine2 Transform(GeoLine2 line) => new GeoLine2(Transform(line.StartPoint), Transform(line.EndPoint));

        /// <summary>
        /// Transforms a ray: the origin as a point and the direction as a vector, normalized again.
        /// </summary>
        /// <remarks>
        /// An uneven scaling turns the ray as well as moving it: the ray from the origin at 45 degrees, scaled by 2 along X
        /// only, runs towards (2, 1).
        /// </remarks>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the transformation flattens the ray direction to nothing.
        /// </exception>
        public GeoRay2 Transform(GeoRay2 ray)
        {
            GeoVector2 direction = Transform(ray.Direction);

            if (!direction.TryGetNormal(out GeoVector2 unit, default(Tolerance)))
            {
                throw new InvalidOperationException("This transformation collapses the ray direction.");
            }

            return new GeoRay2(Transform(ray.Origin), unit, true);
        }

        /// <summary>
        /// Transforms an infinite line: the origin as a point and the direction as a vector, normalized again.
        /// </summary>
        /// <remarks>
        /// An uneven scaling turns the line as well as moving it: the line through the origin at 45 degrees, scaled by 2 along
        /// X only, runs along (2, 1).
        /// </remarks>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the transformation flattens the line direction to nothing.
        /// </exception>
        public GeoXLine2 Transform(GeoXLine2 xline)
        {
            GeoVector2 direction = Transform(xline.Direction);

            if (!direction.TryGetNormal(out GeoVector2 unit, default(Tolerance)))
            {
                throw new InvalidOperationException("This transformation collapses the line direction.");
            }

            return new GeoXLine2(Transform(xline.Origin), unit, true);
        }

        /// <summary>
        /// Transforms a chain.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when the chain is null.</exception>
        /// <remarks>
        /// The chain is transformed leg for leg, however short a leg, as <see cref="Transform(GeoPolygon2)"/> transforms a
        /// polygon side for side.
        /// </remarks>
        public GeoPolyline2 Transform(GeoPolyline2 polyline)
        {
            if (polyline == null)
            {
                throw new ArgumentNullException(nameof(polyline));
            }

            return new GeoPolyline2(TransformAll(polyline.Vertices), default(Tolerance));
        }

        /// <summary>
        /// Transforms a polygon.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when the polygon is null.</exception>
        /// <remarks>
        /// A transformation that turns shapes round, a mirror or a negative scaling, reverses the winding:
        /// a polygon that ran counter-clockwise comes back clockwise.
        /// <para>
        /// The polygon is transformed side for side, however short a side, and however small the transformation leaves
        /// it: at a millionth, the triangle (0, 0), (10, 0), (10, 10) with every corner cut by 0.0003 keeps its six
        /// corners turned, moved or mirrored, where it was put back together within the global tolerance of a thousandth
        /// and came back three, and the square 10 by 10 scaled by 1E-5 is the square 0.0001 across, where it was refused
        /// as having fewer than three corners. Only a corner the transformation lands on the very same point as the one
        /// before it goes.
        /// </para>
        /// </remarks>
        public GeoPolygon2 Transform(GeoPolygon2 polygon)
        {
            if (polygon == null)
            {
                throw new ArgumentNullException(nameof(polygon));
            }

            // The corners stand apart already, however near; a transformation keeps them apart unless it lands two on the
            // very same point.
            return new GeoPolygon2(TransformAll(polygon.Vertices), default(Tolerance));
        }

        /// <summary>
        /// Transforms a face and its holes.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when the face is null.</exception>
        /// <remarks>
        /// The boundary and each hole are transformed side for side, as <see cref="Transform(GeoPolygon2)"/> transforms
        /// a polygon.
        /// </remarks>
        public GeoFace2 Transform(GeoFace2 face)
        {
            if (face == null)
            {
                throw new ArgumentNullException(nameof(face));
            }

            var holes = new List<GeoPolygon2>(face.Holes.Count);

            foreach (GeoPolygon2 hole in face.Holes)
            {
                holes.Add(Transform(hole));
            }

            return new GeoFace2(Transform(face.Boundary), holes);
        }

        /// <summary>
        /// Transforms a circle.
        /// </summary>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the transformation would turn the circle into an ellipse.
        /// </exception>
        /// <remarks>
        /// A circle survives a transformation only when every direction is stretched by the same amount: when the two
        /// axes come out so nearly equally long and square to each other that the circle moved lands within the global point
        /// tolerance of where the transformation puts each of its points, as a ball in space is read
        /// (<see cref="GeoTransform3.Transform(GeoSphere3)"/>). A turn whose numbers are rounded to six places or to a float
        /// on their own keeps the two axes alike to the last digit and moves a circle of any size; a stretch of 3E-6 along X
        /// moves the circle of radius 100 at the scale it is drawn, 0.0003 off at the most, and is refused scaled by 1 000,
        /// where it would be 0.3 off. Under a scaling that differs between the axes,
        /// or a shear, it becomes an ellipse, so the attempt is refused rather than answered with a circle of some averaged
        /// radius; transform <see cref="GeoEllipse2.FromCircle(GeoCircle2)"/> to get the ellipse. The skew that sends X to
        /// (1, 0) and Y to (0.6, 0.8) keeps both lengths, and is refused: the circle of radius 100 would be an ellipse of
        /// radii 126.5 and 63.2.
        /// </remarks>
        public GeoCircle2 Transform(GeoCircle2 circle)
        {
            GeoVector2 movedX = Transform(GeoVector2.XAxis);
            GeoVector2 movedY = Transform(GeoVector2.YAxis);

            if (!KeepsCircles(movedX, movedY, circle.Radius))
            {
                throw new InvalidOperationException("This transformation stretches the circle into an ellipse.");
            }

            return new GeoCircle2(Transform(circle.Center), circle.Radius * movedX.Length);
        }

        /// <summary>
        /// Determines whether the X and Y axes come out of the transformation so nearly equally long and square to each other
        /// that a circle of a radius moved by them lands within the global point tolerance of where the transformation puts
        /// it, by <see cref="RoundGap(double, double, double, double)"/>: the rule by which a circle stays a circle.
        /// </summary>
        /// <remarks>
        /// A transformation that keeps shapes round to the rounding of a matrix built from axes,
        /// <see cref="KeepsRound(GeoVector2, GeoVector2)"/>, is read by the same rule: its axes may still differ by a share of
        /// some 1E-9, which takes a circle moved to a radius of 1E8 up to 0.04 off.
        /// </remarks>
        internal static bool KeepsCircles(GeoVector2 movedX, GeoVector2 movedY, double radius)
        {
            double alongX = movedX.Length;
            double alongY = movedY.Length;

            if (!Guard.IsFinite(alongX) || !Guard.IsFinite(alongY) || !(alongX > 0.0) || !(alongY > 0.0))
            {
                return false;
            }

            double unitCross = (movedX.X / alongX) * (movedY.Y / alongY) - (movedX.Y / alongX) * (movedY.X / alongY);

            return Math.Abs(unitCross) > 0.0
                && RoundGap(movedX, movedY, alongX, alongY, radius) <= Tolerance.Global.EqualPoint;
        }

        /// <summary>
        /// Determines whether the X and Y axes come out of the transformation of one length to the rounding of its numbers,
        /// as a turn, a skew or an even scaling leaves them, so that an arc under it is not stretched into part of an ellipse.
        /// </summary>
        internal static bool EquallyLong(GeoVector2 movedX, GeoVector2 movedY)
        {
            double x2 = movedX.LengthSquared;
            double y2 = movedY.LengthSquared;

            if (Guard.IsFinite(x2) && Guard.IsFinite(y2) && (x2 > 0.0 || y2 > 0.0))
            {
                return !(Math.Abs(x2 - y2) > RoundSlack * (x2 + y2) * 0.5);
            }

            double alongX = movedX.Length;
            double alongY = movedY.Length;

            if (alongX == 0.0 && alongY == 0.0)
            {
                return true;
            }

            if (!Guard.IsFinite(alongX) || !Guard.IsFinite(alongY))
            {
                return false;
            }

            double scale = Math.Max(alongX, alongY);
            double rx = alongX / scale;
            double ry = alongY / scale;
            double rx2 = rx * rx;
            double ry2 = ry * ry;

            return !(Math.Abs(rx2 - ry2) > RoundSlack * (rx2 + ry2) * 0.5);
        }

        /// <summary>
        /// Gets how far, at the most, a circle of a radius moved by two axes whose images are so long and lean on each other
        /// so much strays from where the transformation puts its points: the radius times the difference of the two lengths
        /// and the lean, the dot product over the longer of them.
        /// </summary>
        /// <summary>
        /// Gets the same worst-case circle deviation as <see cref="RoundGap(double, double, double, double)"/> from the
        /// transformed basis vectors directly, scaling the lean when their dot product overflows.
        /// </summary>
        internal static double RoundGap(double alongX, double alongY, double dot, double radius)
        {
            double longer = Math.Max(alongX, alongY);

            if (longer == 0.0)
            {
                return 0.0;
            }

            return radius * (Math.Abs(alongX - alongY) + Math.Abs(dot) / longer);
        }

        /// <summary>
        /// Gets the same worst-case circle deviation as <see cref="RoundGap(double, double, double, double)"/> from the
        /// transformed basis vectors directly, scaling the lean when their dot product overflows.
        /// </summary>
        internal static double RoundGap(
            GeoVector2 movedX,
            GeoVector2 movedY,
            double alongX,
            double alongY,
            double radius
        )
        {
            double longer = Math.Max(alongX, alongY);

            if (longer == 0.0)
            {
                return 0.0;
            }

            double dot = movedX.DotProduct(movedY);
            double lean = Guard.IsFinite(dot)
                ? Math.Abs(dot) / longer
                : Math.Abs((movedX.X / longer) * movedY.X + (movedX.Y / longer) * movedY.Y);

            return radius * (Math.Abs(alongX - alongY) + lean);
        }

        /// <summary>
        /// Determines whether the X and Y axes come out of the transformation square to each other and of one length to the
        /// rounding of a matrix built from axes, as a turn, a shift, a mirror or an even scaling leaves them: whether an arc can
        /// be moved whole, by its centre and its radius.
        /// </summary>
        /// <remarks>
        /// Judged as a share of the squared stretch, so alike at any size, and not against a tolerance: this asks what kind of
        /// transformation it is. A matrix rounded to six places or to a float is not one, and an arc under it goes through where
        /// its ends and its middle land.
        /// </remarks>
        internal static bool KeepsRound(GeoVector2 movedX, GeoVector2 movedY)
        {
            double x2 = movedX.LengthSquared;
            double y2 = movedY.LengthSquared;
            double square = (x2 + y2) * 0.5;

            if (square > 0.0 && Guard.IsFinite(square))
            {
                double slack = RoundSlack * square;
                return Math.Abs(x2 - y2) <= slack && Math.Abs(movedX.DotProduct(movedY)) <= slack;
            }

            double alongX = movedX.Length;
            double alongY = movedY.Length;
            double scale = Math.Max(alongX, alongY);

            if (!(scale > 0.0) || !Guard.IsFinite(scale))
            {
                return false;
            }

            GeoVector2 sx = new GeoVector2(movedX.X / scale, movedX.Y / scale);
            GeoVector2 sy = new GeoVector2(movedY.X / scale, movedY.Y / scale);
            double sSquare = (sx.LengthSquared + sy.LengthSquared) * 0.5;
            double sSlack = RoundSlack * sSquare;

            return Math.Abs(sx.LengthSquared - sy.LengthSquared) <= sSlack && Math.Abs(sx.DotProduct(sy)) <= sSlack;
        }

        /// <summary>
        /// The share of the squared stretch by which the axes of a transformation that keeps shapes round may differ in length
        /// or lean on each other: the rounding of a matrix built from axes, as <see cref="GeoTransform3.KeepsLengths"/> reads it.
        /// </summary>
        internal const double RoundSlack = 1E-9;

        /// <summary>
        /// Transforms a rectangle.
        /// </summary>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the transformation would turn the rectangle into a parallelogram.
        /// </exception>
        /// <remarks>
        /// A rectangle stays a rectangle under a move, a turn, a mirror and a uniform scaling. A scaling
        /// that differs between the axes, or a shear, leaves a parallelogram instead, which this library
        /// has no type for: transform <c>rectangle.ToPolygon()</c> when that is what you want. The axes are read as a
        /// circle as large as the rectangle's half diagonal reads them: they have to come out so nearly equally long and
        /// square to each other that its corners land within the global point tolerance of where the transformation puts
        /// them. The rectangle 100 by 50 is moved under a shear of 5E-6 at the scale it is drawn, its corners 0.00018 off,
        /// and refused scaled by 1 000, where they would be 0.18 off; a turn whose numbers are rounded to six places
        /// or to a float on their own moves it at any scale. A transformation that keeps shapes round to the rounding of a
        /// matrix built from axes is read alike: a scaling by 1 000 with X a share of 4E-10 longer moves the rectangle 200 by 100
        /// at the scale it is drawn, and refuses the one 2E8 by 1E8, whose corners it took 44 off.
        /// </remarks>
        public GeoRectangle2 Transform(GeoRectangle2 rectangle)
        {
            if (!IsFinite)
            {
                throw new InvalidOperationException(Guard.NotFiniteTransform);
            }

            GeoVector2 alongX = Transform(GeoVector2.XAxis);
            GeoVector2 alongY = Transform(GeoVector2.YAxis);
            double lengthX = alongX.Length;
            double lengthY = alongY.Length;
            double halfDiagonal = 0.5 * GeoVector2.Hypot(rectangle.Width, rectangle.Height);

            if (!(RoundGap(alongX, alongY, lengthX, lengthY, halfDiagonal) <= Tolerance.Global.EqualPoint))
            {
                throw new InvalidOperationException("This transformation turns the rectangle into a parallelogram.");
            }

            // The angle the rectangle now sits at is the angle its own X axis comes back at, and a mirror
            // reverses which way that turns.
            GeoVector2 edge = Transform(new GeoVector2(Math.Cos(rectangle.AngleRad), Math.Sin(rectangle.AngleRad)));

            return new GeoRectangle2(
                Transform(rectangle.Center),
                rectangle.Width * lengthX,
                rectangle.Height * lengthY,
                Math.Atan2(edge.Y, edge.X)
            );
        }

        /// <summary>
        /// Transforms a triangle, corner by corner.
        /// </summary>
        /// <param name="triangle">The triangle to transform.</param>
        /// <returns>
        /// The triangle the transformation makes of it. Any affine map takes a triangle to a triangle, so nothing is
        /// refused; a mirror or a negative scaling reverses the winding.
        /// </returns>
        public GeoTriangle2 Transform(GeoTriangle2 triangle) =>
            new GeoTriangle2(Transform(triangle.A), Transform(triangle.B), Transform(triangle.C));

        /// <summary>
        /// Transforms a sequence of points.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when the sequence is null.</exception>
        public IEnumerable<GeoPoint2> Transform(IEnumerable<GeoPoint2> points)
        {
            if (points == null)
            {
                throw new ArgumentNullException(nameof(points));
            }

            foreach (GeoPoint2 point in points)
            {
                yield return Transform(point);
            }
        }

        private List<GeoPoint2> TransformAll(IReadOnlyList<GeoPoint2> points)
        {
            var moved = new List<GeoPoint2>(points.Count);

            for (int i = 0; i < points.Count; i++)
            {
                moved.Add(Transform(points[i]));
            }

            return moved;
        }

        #endregion

        #region Equality

        /// <summary>
        /// Determines whether another transformation holds exactly the same matrix.
        /// </summary>
        public bool Equals(GeoTransform2 other)
        {
            if (other == null)
            {
                return false;
            }

            for (int row = 0; row < 3; row++)
            {
                for (int column = 0; column < 3; column++)
                {
                    if (!_m[row, column].Equals(other._m[row, column]))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        /// <summary>
        /// Determines whether the specified object is an equal transformation.
        /// </summary>
        public override bool Equals(object obj) => obj is GeoTransform2 other && Equals(other);

        /// <summary>
        /// Returns the hash code for this transformation.
        /// </summary>
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = 17;
                for (int row = 0; row < 3; row++)
                {
                    for (int column = 0; column < 3; column++)
                    {
                        hash = hash * 397 ^ _m[row, column].GetHashCode();
                    }
                }
                return hash;
            }
        }

        /// <summary>
        /// Determines whether another transformation is the same within the default tolerance.
        /// </summary>
        public bool IsEqualTo(GeoTransform2 other) => IsEqualTo(other, Tolerance.Global);

        /// <summary>
        /// Determines whether another transformation is the same within a tolerance.
        /// </summary>
        public bool IsEqualTo(GeoTransform2 other, Tolerance tolerance)
        {
            if (other == null)
            {
                return false;
            }

            for (int row = 0; row < 3; row++)
            {
                for (int column = 0; column < 3; column++)
                {
                    if (!(Math.Abs(_m[row, column] - other._m[row, column]) <= tolerance.EqualVector))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        /// <summary>
        /// Describes the transformation.
        /// </summary>
        public override string ToString()
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "GeoTransform2[[{0:0.###}, {1:0.###}, {2:0.###}], [{3:0.###}, {4:0.###}, {5:0.###}]]",
                _m[0, 0],
                _m[0, 1],
                _m[0, 2],
                _m[1, 0],
                _m[1, 1],
                _m[1, 2]
            );
        }

        #endregion
    }
}
