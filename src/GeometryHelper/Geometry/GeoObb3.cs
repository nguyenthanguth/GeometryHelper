using System;
using System.Collections.Generic;
using GeometryHelper;
using GeometryHelper.Core;
using GeometryHelper.Enums;

namespace GeometryHelper.Geometry
{
    /// <summary>
    /// Represents an oriented bounding box (OBB): a cuboid that carries its own orientation rather than
    /// lining up with the world axes.
    /// <para>
    /// This is a shape, not a bound. A beam running at an angle is described tightly by an oriented box
    /// and only loosely by an axis-aligned one, which is what <see cref="GeoAabb3"/> is for. The
    /// price is that testing two oriented boxes against each other needs the separating axis theorem
    /// rather than six comparisons, so the usual pattern is to reject with bounding boxes first and reach
    /// for this only on what survives.
    /// </para>
    /// </summary>
    public sealed partial class GeoObb3 : IEquatable<GeoObb3>
    {
        /// <summary>
        /// Gets the local coordinate system of the box: its centre and its three orthonormal axes.
        /// </summary>
        public GeoCoordinateSystem3 CoordinateSystem { get; }

        /// <summary>
        /// Gets the half-size of the box along its local X axis.
        /// </summary>
        public double ExtentX { get; }

        /// <summary>
        /// Gets the half-size of the box along its local Y axis.
        /// </summary>
        public double ExtentY { get; }

        /// <summary>
        /// Gets the half-size of the box along its local Z axis.
        /// </summary>
        public double ExtentZ { get; }

        /// <summary>
        /// Gets the centre point of the box.
        /// </summary>
        public GeoPoint3 Center => CoordinateSystem.Origin;

        /// <summary>
        /// Gets the local X axis, a unit vector.
        /// </summary>
        public GeoVector3 AxisX => CoordinateSystem.XAxis;

        /// <summary>
        /// Gets the local Y axis, a unit vector.
        /// </summary>
        public GeoVector3 AxisY => CoordinateSystem.YAxis;

        /// <summary>
        /// Gets the local Z axis, a unit vector.
        /// </summary>
        public GeoVector3 AxisZ => CoordinateSystem.ZAxis;

        /// <summary>
        /// Gets the full size of the box along its local X axis.
        /// </summary>
        public double SizeX => ExtentX * 2.0;

        /// <summary>
        /// Gets the full size of the box along its local Y axis.
        /// </summary>
        public double SizeY => ExtentY * 2.0;

        /// <summary>
        /// Gets the full size of the box along its local Z axis.
        /// </summary>
        public double SizeZ => ExtentZ * 2.0;

        /// <summary>
        /// Gets the volume of the box.
        /// </summary>
        public double Volume => SizeX * SizeY * SizeZ;

        /// <summary>
        /// Gets the total area of the six faces.
        /// </summary>
        public double SurfaceArea => 2.0 * (SizeX * SizeY + SizeY * SizeZ + SizeZ * SizeX);

        /// <summary>
        /// Initializes a box aligned with the world axes.
        /// </summary>
        /// <param name="center">Centre point of the box.</param>
        /// <param name="sizeX">Full size along the X axis.</param>
        /// <param name="sizeY">Full size along the Y axis.</param>
        /// <param name="sizeZ">Full size along the Z axis.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when any size is negative.</exception>
        public GeoObb3(GeoPoint3 center, double sizeX, double sizeY, double sizeZ)
            : this(new GeoCoordinateSystem3(center, GeoVector3.XAxis, GeoVector3.YAxis), sizeX, sizeY, sizeZ) { }

        /// <summary>
        /// Initializes a box with its own orientation.
        /// </summary>
        /// <param name="center">Centre point of the box.</param>
        /// <param name="sizeX">Full size along the local X axis.</param>
        /// <param name="sizeY">Full size along the local Y axis.</param>
        /// <param name="sizeZ">Full size along the local Z axis.</param>
        /// <param name="axisX">The direction the local X axis should follow.</param>
        /// <param name="axisY">A direction on the positive Y side of the local XY plane.</param>
        /// <exception cref="ArgumentException">Thrown when the two directions are degenerate or parallel, or either is not finite.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when any size is negative.</exception>
        /// <remarks>
        /// The axes are made orthonormal on the way in, so a Y direction that is not quite square to X is
        /// corrected rather than producing a skewed box. See <see cref="GeoCoordinateSystem3"/> for what
        /// that costs and why it is done.
        /// </remarks>
        public GeoObb3(GeoPoint3 center, double sizeX, double sizeY, double sizeZ, GeoVector3 axisX, GeoVector3 axisY)
            : this(Frame(center, axisX, axisY), sizeX, sizeY, sizeZ) { }

        /// <summary>
        /// The frame of a box from its centre and two axes, an axis that is not finite refused by its own name.
        /// </summary>
        private static GeoCoordinateSystem3 Frame(GeoPoint3 center, GeoVector3 axisX, GeoVector3 axisY)
        {
            Guard.Argument(axisX.IsValid, nameof(axisX), "The axis has a coordinate that is not a finite number.");
            Guard.Argument(axisY.IsValid, nameof(axisY), "The axis has a coordinate that is not a finite number.");

            return new GeoCoordinateSystem3(center, axisX, axisY);
        }

        /// <summary>
        /// Initializes a box from a local coordinate system and its sizes.
        /// </summary>
        /// <param name="coordinateSystem">The centre and orientation of the box.</param>
        /// <param name="sizeX">Full size along the local X axis.</param>
        /// <param name="sizeY">Full size along the local Y axis.</param>
        /// <param name="sizeZ">Full size along the local Z axis.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when any size is negative, NaN or infinite.</exception>
        public GeoObb3(GeoCoordinateSystem3 coordinateSystem, double sizeX, double sizeY, double sizeZ)
        {
            Guard.NonNegative(sizeX, nameof(sizeX), "A box size has to be a number, and cannot be negative.");
            Guard.NonNegative(sizeY, nameof(sizeY), "A box size has to be a number, and cannot be negative.");
            Guard.NonNegative(sizeZ, nameof(sizeZ), "A box size has to be a number, and cannot be negative.");

            CoordinateSystem = coordinateSystem;
            ExtentX = sizeX * 0.5;
            ExtentY = sizeY * 0.5;
            ExtentZ = sizeZ * 0.5;
        }

        /// <summary>
        /// Creates a copy of this box.
        /// </summary>
        public GeoObb3 Clone() => new GeoObb3(CoordinateSystem, SizeX, SizeY, SizeZ);

        /// <summary>
        /// Gets the half-size along one of the local axes, counted from zero.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the index is not 0, 1 or 2.</exception>
        public double GetExtentAt(int index)
        {
            switch (index)
            {
                case 0:
                    return ExtentX;
                case 1:
                    return ExtentY;
                case 2:
                    return ExtentZ;
                default:
                    throw new ArgumentOutOfRangeException(nameof(index), "A box has three axes.");
            }
        }

        /// <summary>
        /// Gets one of the local axes, counted from zero.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the index is not 0, 1 or 2.</exception>
        public GeoVector3 GetAxisAt(int index)
        {
            switch (index)
            {
                case 0:
                    return AxisX;
                case 1:
                    return AxisY;
                case 2:
                    return AxisZ;
                default:
                    throw new ArgumentOutOfRangeException(nameof(index), "A box has three axes.");
            }
        }

        /// <summary>
        /// Gets the eight corners of the box.
        /// </summary>
        /// <remarks>
        /// The order follows the local axes: the first four run around the bottom face counter-clockwise
        /// seen from +Z, and the last four are the same four lifted to the top. That matches the order
        /// <see cref="GeoAabb3.GetCorners"/> uses, so the two can be compared position by position.
        /// </remarks>
        public GeoPoint3[] GetCorners()
        {
            GeoVector3 dx = AxisX.Multiply(ExtentX);
            GeoVector3 dy = AxisY.Multiply(ExtentY);
            GeoVector3 dz = AxisZ.Multiply(ExtentZ);

            return new[]
            {
                Center.Subtract(dx).Subtract(dy).Subtract(dz),
                Center.Add(dx).Subtract(dy).Subtract(dz),
                Center.Add(dx).Add(dy).Subtract(dz),
                Center.Subtract(dx).Add(dy).Subtract(dz),
                Center.Subtract(dx).Subtract(dy).Add(dz),
                Center.Add(dx).Subtract(dy).Add(dz),
                Center.Add(dx).Add(dy).Add(dz),
                Center.Subtract(dx).Add(dy).Add(dz),
            };
        }

        /// <summary>
        /// Gets the six faces of the box as polygons, each wound so its normal points outwards.
        /// </summary>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the box is flat on any axis: its size there no more than a millionth of a millionth of how far it
        /// reaches from the origin, the rounding of its own numbers.
        /// </exception>
        /// <remarks>
        /// The size is read from the box's own numbers, not against a tolerance: a box 0.002 by 50 by 30 has its six faces,
        /// two of them 0.002 by 30, where it was refused as flat at the default point tolerance; so has a box 0.0002 thick. Each
        /// face is its four corners, with the normal and the area they make.
        /// </remarks>
        public GeoPolygon3[] GetFaces()
        {
            double reach =
                Math.Max(Math.Abs(Center.X), Math.Max(Math.Abs(Center.Y), Math.Abs(Center.Z)))
                + ExtentX
                + ExtentY
                + ExtentZ;
            double nought = reach * FlatShare;

            if (!(ExtentX > nought) || !(ExtentY > nought) || !(ExtentZ > nought))
            {
                // A centre or a size that is not a finite number leaves no face to build for that reason, not for a size of nought.
                Guard.FiniteShape(
                    Center.IsValid && Guard.IsFinite(ExtentX) && Guard.IsFinite(ExtentY) && Guard.IsFinite(ExtentZ)
                );

                throw new InvalidOperationException("A box with a zero size on some axis has no faces to build.");
            }

            GeoPoint3[] c = GetCorners();

            return new[]
            {
                Face(c[0], c[3], c[2], c[1]), // bottom, normal along -Z
                Face(c[4], c[5], c[6], c[7]), // top, normal along +Z
                Face(c[0], c[1], c[5], c[4]), // front, normal along -Y
                Face(c[2], c[3], c[7], c[6]), // back, normal along +Y
                Face(c[1], c[2], c[6], c[5]), // right, normal along +X
                Face(c[3], c[0], c[4], c[7]), // left, normal along -X
            };
        }

        /// <summary>
        /// Whether the box has the six faces <see cref="GetFaces"/> builds: false where it is flat on some axis and
        /// <see cref="GetFaces"/> and <see cref="ToSolid"/> would throw.
        /// </summary>
        internal bool HasFaces
        {
            get
            {
                double nought = Nought();

                return ExtentX > nought && ExtentY > nought && ExtentZ > nought;
            }
        }

        /// <summary>
        /// The faces of the box that have an area, as <see cref="GetFaces"/> builds them and in its order: all six where the box
        /// has its faces; the two across its flat axis, the same rectangle wound both ways, where it is flat on one axis alone;
        /// none where it is flat on two or three, a segment or a point.
        /// </summary>
        internal GeoPolygon3[] GetFacesWithArea()
        {
            double nought = Nought();
            bool x = ExtentX > nought,
                y = ExtentY > nought,
                z = ExtentZ > nought;
            GeoPoint3[] c = GetCorners();
            var faces = new List<GeoPolygon3>(6);

            if (x && y)
            {
                faces.Add(Face(c[0], c[3], c[2], c[1]));
                faces.Add(Face(c[4], c[5], c[6], c[7]));
            }

            if (x && z)
            {
                faces.Add(Face(c[0], c[1], c[5], c[4]));
                faces.Add(Face(c[2], c[3], c[7], c[6]));
            }

            if (y && z)
            {
                faces.Add(Face(c[1], c[2], c[6], c[5]));
                faces.Add(Face(c[3], c[0], c[4], c[7]));
            }

            return faces.ToArray();
        }

        /// <summary>
        /// Reads a box flat on some axis, where <see cref="HasFaces"/> is false, or no thicker than the point tolerance on two
        /// axes or three, as the shape it has become: false for a box with its faces. Flat on one axis it is its rectangle,
        /// the first face of <see cref="GetFacesWithArea"/>; flat or that thin on two it is the segment along the third, and
        /// the rectangle is null; on all three it is its centre, a segment of no length. A box 100 by 0.000002 by 0.000002 is
        /// the segment 100 long down its middle, its four long faces slivers and its two ends below the tolerance either way;
        /// a plate 100 by 100 by 0.000002 keeps its faces, and so does a box 100 by 0.0015 by 0.0015.
        /// </summary>
        internal bool IsFlat(Tolerance tolerance, out GeoPolygon3 rectangle, out GeoLine3 segment)
        {
            rectangle = null;
            segment = default(GeoLine3);

            if (IsBody(tolerance))
            {
                return false;
            }

            double nought = Nought();
            bool x = ExtentX > nought && SizeX > tolerance.EqualPoint,
                y = ExtentY > nought && SizeY > tolerance.EqualPoint,
                z = ExtentZ > nought && SizeZ > tolerance.EqualPoint;

            if ((x ? 1 : 0) + (y ? 1 : 0) + (z ? 1 : 0) >= 2)
            {
                rectangle = GetFacesWithArea()[0];
                return true;
            }

            GeoVector3 along =
                x ? AxisX.Multiply(ExtentX)
                : y ? AxisY.Multiply(ExtentY)
                : z ? AxisZ.Multiply(ExtentZ)
                : GeoVector3.Zero;

            segment = new GeoLine3(Center.Subtract(along), Center.Add(along));
            return true;
        }

        /// <summary>
        /// Whether the box is read as its body, where <see cref="IsFlat"/> is false: it has its faces, and at least two of
        /// its sides are longer than the point tolerance.
        /// </summary>
        internal bool IsBody(Tolerance tolerance) =>
            HasFaces
            && (SizeX > tolerance.EqualPoint ? 1 : 0)
                + (SizeY > tolerance.EqualPoint ? 1 : 0)
                + (SizeZ > tolerance.EqualPoint ? 1 : 0)
                >= 2;

        /// <summary>The size on an axis a box has to exceed to have faces across it: <see cref="FlatShare"/> of its reach.</summary>
        private double Nought() =>
            (
                Math.Max(Math.Abs(Center.X), Math.Max(Math.Abs(Center.Y), Math.Abs(Center.Z)))
                + ExtentX
                + ExtentY
                + ExtentZ
            ) * FlatShare;

        /// <summary>
        /// The share of how far a box reaches from the origin that its size on an axis has to exceed for it to have faces.
        /// </summary>
        private const double FlatShare = 1E-12;

        /// <summary>
        /// Gets a face of the box from its four corners, with the normal and the area they make, measured as the polygon's own
        /// constructor measures them, so that a box it would accept has the very same faces; nothing is refused against a
        /// tolerance, since the corners of a box are apart and flat by construction.
        /// </summary>
        private static GeoPolygon3 Face(params GeoPoint3[] corners)
        {
            GeoVector3 areaVector = Newell.GetAreaVector(corners);
            double length = areaVector.Length;

            return GeoPolygon3.FromValidated(
                corners,
                new GeoVector3(areaVector.X / length, areaVector.Y / length, areaVector.Z / length),
                length
            );
        }

        /// <summary>
        /// Gets this box as a solid bounded by its six faces.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the box is flat on any axis, as <see cref="GetFaces"/> reads it.</exception>
        public GeoSolid3 ToSolid()
        {
            GeoPolygon3[] faces = GetFaces();
            GeoFace3[] solidFaces = new GeoFace3[faces.Length];

            for (int i = 0; i < faces.Length; i++)
            {
                solidFaces[i] = new GeoFace3(faces[i]);
            }

            return new GeoSolid3(solidFaces);
        }

        /// <summary>
        /// Cuts the box into cells as the options say, along its own axes, using the default tolerance.
        /// </summary>
        /// <param name="options">How each axis of the grid is divided, the joint, and the snap distance.</param>
        /// <returns>The grid of cells.</returns>
        public Meshing.GeoCellGrid3 ToCells(Meshing.CellOptions3 options) =>
            Meshing.Mesh3.ToCells(this, options, Meshing.MeshPlacement3.Own, Tolerance.Global);

        /// <summary>
        /// Cuts the box into cells as the options say, along its own axes, within a tolerance.
        /// </summary>
        /// <param name="options">How each axis of the grid is divided, the joint, and the snap distance.</param>
        /// <param name="tolerance">The tolerance it is cut within: which cells are whole, and the least a cut is snapped by.</param>
        /// <returns>The grid of cells.</returns>
        public Meshing.GeoCellGrid3 ToCells(Meshing.CellOptions3 options, Tolerance tolerance) =>
            Meshing.Mesh3.ToCells(this, options, Meshing.MeshPlacement3.Own, tolerance);

        /// <summary>
        /// Cuts the box into cells as the options say, its grid standing as the placement says, using the default
        /// tolerance.
        /// </summary>
        /// <param name="options">How each axis of the grid is divided, the joint, and the snap distance.</param>
        /// <param name="placement">Which way the grid's axes run, and where a cell starts.</param>
        /// <returns>The grid of cells.</returns>
        public Meshing.GeoCellGrid3 ToCells(Meshing.CellOptions3 options, Meshing.MeshPlacement3 placement) =>
            Meshing.Mesh3.ToCells(this, options, placement, Tolerance.Global);

        /// <summary>
        /// Cuts the box into cells as the options say, its grid standing as the placement says, within a tolerance: blocks,
        /// bays, lifts or bars, each a closed body of what the box holds of the cell.
        /// </summary>
        /// <param name="options">How each axis of the grid is divided, the joint, and the snap distance.</param>
        /// <param name="placement">Which way the grid's axes run, and where a cell starts.</param>
        /// <param name="tolerance">The tolerance it is cut within: which cells are whole, and the least a cut is snapped by.</param>
        /// <returns>The grid of cells.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the options or the placement are null.</exception>
        /// <exception cref="ArgumentException">
        /// Thrown when a cell is no larger than the point tolerance along an axis it divides, or the grid would lay more
        /// cells than a grid may have.
        /// </exception>
        public Meshing.GeoCellGrid3 ToCells(
            Meshing.CellOptions3 options,
            Meshing.MeshPlacement3 placement,
            Tolerance tolerance
        ) => Meshing.Mesh3.ToCells(this, options, placement, tolerance);

        /// <summary>
        /// Gets the axis-aligned bounding box enclosing this oriented box.
        /// </summary>
        public GeoAabb3 GetAabb() => GeoAabb3.FromPoints(GetCorners());

        /// <summary>
        /// Grows the box by a margin on every side, or shrinks it by a negative one.
        /// </summary>
        /// <param name="margin">How far to move every face outwards; negative moves them inwards.</param>
        /// <param name="result">The grown box, or this one where the margin shrank it past nothing.</param>
        /// <returns>true when a box came back; otherwise, false, as for a box about a centre that is not a finite point.</returns>
        /// <remarks>
        /// The box keeps its axes — every face moves along its own normal, so the corners stay square and the
        /// result is exact rather than a re-fit. There is no tolerance in it, and so no overload taking one.
        /// <para>
        /// It draws the line exactly where its square twin <see cref="GeoAabb3.Expand(double)"/> draws it: a
        /// margin that takes a side to nothing gives a box with that side flat, which
        /// <see cref="IsDegenerate()"/> will say, and only a margin that would take a side past nothing is
        /// refused. Ask for the box you want and check, rather than reading false as "it got thin".
        /// </para>
        /// </remarks>
        public bool TryExpand(double margin, out GeoObb3 result)
        {
            result = this;

            if (double.IsNaN(margin) || double.IsInfinity(margin))
            {
                throw new ArgumentOutOfRangeException(nameof(margin), "The margin has to be a finite number.");
            }

            double growth = margin * 2.0;
            double sizeX = SizeX + growth;
            double sizeY = SizeY + growth;
            double sizeZ = SizeZ + growth;

            // A box about a centre that is not a finite point grows into no box.
            if (sizeX < 0.0 || sizeY < 0.0 || sizeZ < 0.0 || !Center.IsValid)
            {
                return false;
            }

            result = new GeoObb3(CoordinateSystem, sizeX, sizeY, sizeZ);
            return true;
        }

        /// <summary>
        /// Moves the box by a vector.
        /// </summary>
        /// <param name="vector">How far to move it, and which way.</param>
        /// <returns>The box in its new place.</returns>
        public GeoObb3 Translate(GeoVector3 vector) => TransformBy(GeoTransform3.Translation(vector));

        /// <summary>
        /// Applies a transformation to the box.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when the transformation is null.</exception>
        /// <exception cref="ArgumentException">
        /// Thrown when the transformation collapses the box orientation, which a projection does.
        /// </exception>
        /// <remarks>
        /// A box stays a box only under a transformation that keeps right angles right. A shear turns it
        /// into a parallelepiped, which this type cannot represent, and what comes back then is the box
        /// spanned by the transformed axes rather than the true sheared shape. A box with no size along an
        /// axis, the box of a segment or of a plate, is turned by that axis as it is, so it can be moved and turned.
        /// </remarks>
        public GeoObb3 TransformBy(GeoTransform3 transform)
        {
            if (transform == null)
            {
                throw new ArgumentNullException(nameof(transform));
            }

            GeoVector3 newX = transform.Transform(AxisX.Multiply(ExtentX));
            GeoVector3 newY = transform.Transform(AxisY.Multiply(ExtentY));
            GeoVector3 newZ = transform.Transform(AxisZ.Multiply(ExtentZ));

            // A side of no size (the box of a segment, a plate) has no half-axis to turn, so the frame is turned by the unit axis.
            GeoVector3 frameX = ExtentX > 0.0 ? newX : transform.Transform(AxisX);
            GeoVector3 frameY = ExtentY > 0.0 ? newY : transform.Transform(AxisY);

            GeoCoordinateSystem3 system = new GeoCoordinateSystem3(transform.Transform(Center), frameX, frameY);

            return new GeoObb3(system, newX.Length * 2.0, newY.Length * 2.0, newZ.Length * 2.0);
        }

        #region Queries

        /// <summary>
        /// Checks whether the box has zero size on any axis, using the default tolerance.
        /// </summary>
        /// <remarks>See <see cref="IsDegenerate(Tolerance)"/>.</remarks>
        public bool IsDegenerate() => IsDegenerate(Tolerance.Global);

        /// <summary>
        /// Checks whether the box has zero size on any axis, within a tolerance: a side no longer than the point tolerance.
        /// </summary>
        /// <remarks>
        /// A side is read whole, as its faces have it: a plate 50 by 30 and 0.0015 thick is a box at the default tolerance, its
        /// six faces 0.0015 apart, and one 0.0005 thick is flat. Half a side was read, so the plate 0.0015 or 0.002 thick was
        /// called flat though it had its faces.
        /// </remarks>
        public bool IsDegenerate(Tolerance tolerance)
        {
            return SizeX <= tolerance.EqualPoint || SizeY <= tolerance.EqualPoint || SizeZ <= tolerance.EqualPoint;
        }

        /// <summary>
        /// Locates a point relative to this box, using the default tolerance.
        /// </summary>
        public PointLocation Locate(GeoPoint3 point) => Containment3.Locate(this, point);

        /// <summary>
        /// Locates a point relative to this box, within a tolerance.
        /// </summary>
        public PointLocation Locate(GeoPoint3 point, Tolerance tolerance) =>
            Containment3.Locate(this, point, tolerance);

        /// <summary>
        /// Checks whether this box holds a point, using the default tolerance.
        /// </summary>
        public bool Contains(GeoPoint3 point) => Containment3.Contains(this, point);

        /// <summary>
        /// Checks whether this box holds a point, within a tolerance.
        /// </summary>
        public bool Contains(GeoPoint3 point, Tolerance tolerance) => Containment3.Contains(this, point, tolerance);

        #endregion

        #region Equality

        /// <summary>
        /// Determines whether another box has exactly the same placement and sizes.
        /// </summary>
        public bool Equals(GeoObb3 other)
        {
            if (other is null)
            {
                return false;
            }

            if (ReferenceEquals(this, other))
            {
                return true;
            }

            return CoordinateSystem.Equals(other.CoordinateSystem)
                && ExtentX.Equals(other.ExtentX)
                && ExtentY.Equals(other.ExtentY)
                && ExtentZ.Equals(other.ExtentZ);
        }

        /// <summary>
        /// Determines whether the specified object is equal to the current box.
        /// </summary>
        public override bool Equals(object obj) => obj is GeoObb3 other && Equals(other);

        /// <summary>
        /// Returns the hash code for this instance.
        /// </summary>
        public override int GetHashCode()
        {
            unchecked
            {
                int hashCode = CoordinateSystem.GetHashCode();
                hashCode = (hashCode * 397) ^ ExtentX.GetHashCode();
                hashCode = (hashCode * 397) ^ ExtentY.GetHashCode();
                hashCode = (hashCode * 397) ^ ExtentZ.GetHashCode();
                return hashCode;
            }
        }

        /// <summary>
        /// Compares whether this box equals another using the default tolerance.
        /// </summary>
        public bool IsEqualTo(GeoObb3 other) => IsEqualTo(other, Tolerance.Global);

        /// <summary>
        /// Compares whether this box equals another within a tolerance.
        /// </summary>
        /// <remarks>
        /// The comparison is on the stored placement, so two boxes describing the same cuboid through
        /// differently named axes — the same shape rotated a quarter turn about Z with X and Y sizes
        /// swapped — are not equal here.
        /// </remarks>
        public bool IsEqualTo(GeoObb3 other, Tolerance tolerance)
        {
            if (other is null)
            {
                return false;
            }

            return CoordinateSystem.IsEqualTo(other.CoordinateSystem, tolerance)
                && Math.Abs(ExtentX - other.ExtentX) <= tolerance.EqualPoint
                && Math.Abs(ExtentY - other.ExtentY) <= tolerance.EqualPoint
                && Math.Abs(ExtentZ - other.ExtentZ) <= tolerance.EqualPoint;
        }

        #endregion

        /// <summary>
        /// Returns a string that represents the current box.
        /// </summary>
        public override string ToString() =>
            $"Box3(Center: {Center}, Size: ({SizeX:0.###}, {SizeY:0.###}, {SizeZ:0.###}))";

        #region Combining with a body

        /// <summary>
        /// Joins this box to another box.
        /// </summary>
        /// <remarks>A box is read as the body it bounds, which is exact: six flat faces, no fitting and no approximation. The answer is a <see cref="GeoSolid3"/> because a boolean of two boxes is hardly ever a box. A box flat on some axis, or no thicker than the point tolerance on two, bounds no body, and the answer is false: the box 100 by 0.000002 by 0.000002 joined to a cube 40 on a side it runs through was given the cube alone, its two ends lost.</remarks>
        public bool TryUnion(GeoObb3 other, out GeoSolid3 result) => TryUnion(other, out result, Tolerance.Global);

        /// <summary>
        /// Joins this box to another box, within a tolerance.
        /// </summary>
        /// <param name="other">The other box.</param>
        /// <param name="result">The body the two make, or nothing where they make none.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true when the two made a body; otherwise, false.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the other box is null.</exception>
        public bool TryUnion(GeoObb3 other, out GeoSolid3 result, Tolerance tolerance) =>
            Run(Boolean3.TryUnion, AsBody(other, nameof(other), tolerance), out result, tolerance);

        /// <summary>
        /// Joins this box to a body.
        /// </summary>
        /// <remarks>A box is read as the body it bounds, which is exact: six flat faces, no fitting and no approximation. The answer is a <see cref="GeoSolid3"/> because a boolean of two boxes is hardly ever a box. A box flat on some axis, or no thicker than the point tolerance on two, bounds no body, and the answer is false: the box 100 by 0.000002 by 0.000002 joined to a cube 40 on a side it runs through was given the cube alone, its two ends lost.</remarks>
        public bool TryUnion(GeoSolid3 other, out GeoSolid3 result) => TryUnion(other, out result, Tolerance.Global);

        /// <summary>
        /// Joins this box to a body, within a tolerance.
        /// </summary>
        /// <param name="other">The body.</param>
        /// <param name="result">The body the two make, or nothing where they make none.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true when the two made a body; otherwise, false.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the body is null.</exception>
        public bool TryUnion(GeoSolid3 other, out GeoSolid3 result, Tolerance tolerance) =>
            Run(Boolean3.TryUnion, other ?? throw new ArgumentNullException(nameof(other)), out result, tolerance);

        /// <summary>
        /// Keeps what this box and another box both enclose.
        /// </summary>
        /// <remarks>A box is read as the body it bounds, which is exact: six flat faces, no fitting and no approximation. The answer is a <see cref="GeoSolid3"/> because a boolean of two boxes is hardly ever a box. A box flat on some axis, or no thicker than the point tolerance on two, bounds no body, and the answer is false: the box 100 by 0.000002 by 0.000002 joined to a cube 40 on a side it runs through was given the cube alone, its two ends lost.</remarks>
        public bool TryIntersect(GeoObb3 other, out GeoSolid3 result) =>
            TryIntersect(other, out result, Tolerance.Global);

        /// <summary>
        /// Keeps what this box and another box both enclose, within a tolerance.
        /// </summary>
        /// <param name="other">The other box.</param>
        /// <param name="result">The body the two make, or nothing where they make none.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true when the two made a body; otherwise, false.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the other box is null.</exception>
        public bool TryIntersect(GeoObb3 other, out GeoSolid3 result, Tolerance tolerance) =>
            Run(Boolean3.TryIntersect, AsBody(other, nameof(other), tolerance), out result, tolerance);

        /// <summary>
        /// Keeps what this box and a body both enclose.
        /// </summary>
        /// <remarks>A box is read as the body it bounds, which is exact: six flat faces, no fitting and no approximation. The answer is a <see cref="GeoSolid3"/> because a boolean of two boxes is hardly ever a box. A box flat on some axis, or no thicker than the point tolerance on two, bounds no body, and the answer is false: the box 100 by 0.000002 by 0.000002 joined to a cube 40 on a side it runs through was given the cube alone, its two ends lost.</remarks>
        public bool TryIntersect(GeoSolid3 other, out GeoSolid3 result) =>
            TryIntersect(other, out result, Tolerance.Global);

        /// <summary>
        /// Keeps what this box and a body both enclose, within a tolerance.
        /// </summary>
        /// <param name="other">The body.</param>
        /// <param name="result">The body the two make, or nothing where they make none.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true when the two made a body; otherwise, false.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the body is null.</exception>
        public bool TryIntersect(GeoSolid3 other, out GeoSolid3 result, Tolerance tolerance) =>
            Run(Boolean3.TryIntersect, other ?? throw new ArgumentNullException(nameof(other)), out result, tolerance);

        /// <summary>
        /// Takes another box out of this box.
        /// </summary>
        /// <remarks>A box is read as the body it bounds, which is exact: six flat faces, no fitting and no approximation. The answer is a <see cref="GeoSolid3"/> because a boolean of two boxes is hardly ever a box. A box flat on some axis, or no thicker than the point tolerance on two, bounds no body, and the answer is false: the box 100 by 0.000002 by 0.000002 joined to a cube 40 on a side it runs through was given the cube alone, its two ends lost.</remarks>
        public bool TrySubtract(GeoObb3 tool, out GeoSolid3 result) => TrySubtract(tool, out result, Tolerance.Global);

        /// <summary>
        /// Takes another box out of this box, within a tolerance.
        /// </summary>
        /// <param name="tool">The other box.</param>
        /// <param name="result">The body the two make, or nothing where they make none.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true when the two made a body; otherwise, false.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the other box is null.</exception>
        public bool TrySubtract(GeoObb3 tool, out GeoSolid3 result, Tolerance tolerance) =>
            Run(Boolean3.TrySubtract, AsBody(tool, nameof(tool), tolerance), out result, tolerance);

        /// <summary>
        /// Takes a body out of this box.
        /// </summary>
        /// <remarks>A box is read as the body it bounds, which is exact: six flat faces, no fitting and no approximation. The answer is a <see cref="GeoSolid3"/> because a boolean of two boxes is hardly ever a box. A box flat on some axis, or no thicker than the point tolerance on two, bounds no body, and the answer is false: the box 100 by 0.000002 by 0.000002 joined to a cube 40 on a side it runs through was given the cube alone, its two ends lost.</remarks>
        public bool TrySubtract(GeoSolid3 tool, out GeoSolid3 result) =>
            TrySubtract(tool, out result, Tolerance.Global);

        /// <summary>
        /// Takes a body out of this box, within a tolerance.
        /// </summary>
        /// <param name="tool">The body.</param>
        /// <param name="result">The body the two make, or nothing where they make none.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true when the two made a body; otherwise, false.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the body is null.</exception>
        public bool TrySubtract(GeoSolid3 tool, out GeoSolid3 result, Tolerance tolerance) =>
            Run(Boolean3.TrySubtract, tool ?? throw new ArgumentNullException(nameof(tool)), out result, tolerance);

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

        /// <summary>A boolean of two bodies, as <see cref="Boolean3"/> runs one.</summary>
        private delegate bool BooleanOf(GeoSolid3 first, GeoSolid3 second, out GeoSolid3 result, Tolerance tolerance);

        /// <summary>
        /// Runs a boolean of this box's body and another body; false, with no result, where this box or the other one is flat
        /// on some axis, or no thicker than the point tolerance on two, and bounds no body.
        /// </summary>
        private bool Run(BooleanOf boolean, GeoSolid3 other, out GeoSolid3 result, Tolerance tolerance)
        {
            result = null;
            return IsBody(tolerance) && other != null && boolean(ToSolid(), other, out result, tolerance);
        }

        #endregion
    }
}
