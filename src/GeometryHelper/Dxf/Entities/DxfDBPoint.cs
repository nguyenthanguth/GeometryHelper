using System;
using System.Collections.Generic;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// A POINT of a DXF file, as AutoCAD's <c>DBPoint</c>: a point at <see cref="Position"/>, in world coordinates, with the
    /// <see cref="Normal"/> its <see cref="Thickness"/> stands up along.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The point at (3, 4, 5) is drawn as the header's <see cref="DxfDatabase.Pdmode"/> and <see cref="DxfDatabase.Pdsize"/>
    /// say; with a thickness of 2 it is a line 2 long standing up from there along its normal. The file holds the position
    /// in world coordinates (groups 10, 20, 30), as AutoCAD gives it, and the turn of the point's symbol about its normal in
    /// degrees (group 50), which <see cref="EcsRotation"/> gives in radians.
    /// </para>
    /// <para>
    /// Every other group of the record is kept as it was; <c>new DxfDBPoint(position) { Layer = "marks" }</c> makes one in
    /// code, to be added to a drawing by <see cref="DxfBlockTableRecord.AppendEntity(DxfEntity)"/>.
    /// </para>
    /// </remarks>
    public sealed class DxfDBPoint : DxfEntity
    {
        // The groups of AcDbPoint in the order AutoCAD writes them.
        private static readonly IReadOnlyList<int> Order = Array.AsReadOnly(
            new[] { 100, 10, 20, 30, 39, 210, 220, 230, 50 }
        );

        private static readonly GeoPoint3 Origin = new GeoPoint3(0.0, 0.0, 0.0);

        /// <summary>Initializes a point at the origin, as AutoCAD's <c>new DBPoint()</c>, on layer 0 in no file.</summary>
        public DxfDBPoint()
            : this(Origin) { }

        /// <summary>
        /// Initializes a point, as AutoCAD's <c>new DBPoint(position)</c>, on layer 0 with no look of its own, in no file until
        /// it is added to one.
        /// </summary>
        /// <param name="position">Where it is, in world coordinates.</param>
        /// <exception cref="ArgumentException">Thrown when a coordinate is not a finite number.</exception>
        public DxfDBPoint(GeoPoint3 position)
            : base("POINT", Groups(position)) { }

        private DxfDBPoint(DxfItem item)
            : base(item) { }

        /// <summary>Gets or sets where the point is (groups 10, 20, 30), in world coordinates, as AutoCAD's <c>Position</c>; the origin where the record gives none.</summary>
        /// <exception cref="ArgumentException">Thrown when a coordinate set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the point is erased.</exception>
        public GeoPoint3 Position
        {
            get => GetPoint(10, Origin);
            set => SetPoint(10, value, Origin);
        }

        /// <summary>
        /// Gets or sets the normal of the point (groups 210, 220, 230), the direction its <see cref="Thickness"/> stands up
        /// along, of unit length; (0, 0, 1) where the record gives none.
        /// </summary>
        /// <value>Set, a direction of some length, written made of unit length.</value>
        /// <exception cref="ArgumentException">Thrown when the direction set has no length or is not finite.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the point is erased.</exception>
        public GeoVector3 Normal
        {
            get => GetNormal();
            set => SetNormal(value);
        }

        /// <summary>Gets or sets how far the point stands up along its <see cref="Normal"/> (group 39); nought where the record gives none.</summary>
        /// <value>Set, a finite number; nought takes the group out.</value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the thickness set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the point is erased.</exception>
        public double Thickness
        {
            get => GetThickness();
            set => SetThickness(value);
        }

        /// <summary>
        /// Gets or sets the turn of the point's symbol about its normal, as AutoCAD's <c>EcsRotation</c>: in radians, from the
        /// degrees of group 50; nought where the record gives none. A point with 90 in its group 50 is pi / 2.
        /// </summary>
        /// <value>Set, a finite number of radians, written in degrees.</value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the angle set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the point is erased.</exception>
        public double EcsRotation
        {
            get => GetDouble(50, 0.0) * Math.PI / 180.0;
            set
            {
                Guard.Finite(value, nameof(value), "An angle has to be a finite number.");

                if (!Same(value, EcsRotation))
                {
                    SetDouble(50, value * 180.0 / Math.PI, 0.0);
                }
            }
        }

        /// <summary>
        /// Gets the box the point's symbol fills, as AutoCAD 2021's <c>GeometricExtents</c> and
        /// <see cref="DxfDatabase.UpdateExt"/> box a POINT for its drawing's <see cref="DxfDatabase.Pdmode"/> and
        /// <see cref="DxfDatabase.Pdsize"/>: empty (thrown) when <c>$PDMODE</c> is 1 (invisible, even with thickness), except on
        /// layer Defpoints where AutoCAD always keeps a point at its position; the symbol in the point's OCS plane turned
        /// clockwise by <see cref="EcsRotation"/> when <c>$PDSIZE</c> is above nought (arms of <c>$PDSIZE</c> for 2 and 3, a
        /// tick of half <c>$PDSIZE</c> for 4, a circle of radius half <c>$PDSIZE</c> for bit 32, and a square of half-side half
        /// <c>$PDSIZE</c> for bit 64); and <see cref="Position"/> itself when <c>$PDMODE</c> is 0, when the point is in no
        /// drawing, or when <c>$PDSIZE</c> is nought or negative. For <c>$PDSIZE &lt;= 0</c>, AutoCAD sizes points from the
        /// active viewport's <c>VIEWSIZE</c>; the library has no viewport and deliberately keeps their extents at
        /// <see cref="Position"/>. A non-zero <see cref="Thickness"/> extrudes the box along <see cref="Normal"/>.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the point is erased, has non-finite coordinates, or has no
        /// extents because its drawing's <c>$PDMODE</c> is 1.</exception>
        public override GeoAabb3 GeometricExtents
        {
            get
            {
                DxfDatabase database = (IsResident ? Item.File : Item.File.Origin)?.Database;
                int pdmode = database?.Pdmode ?? 0;
                double pdsize = database?.Pdsize ?? 0.0;

                if (!TryExtents(pdmode, pdsize, null, out GeoAabb3 extents))
                {
                    throw new InvalidOperationException(
                        "The POINT has no extents when PDMODE is 1 or its coordinates are not finite."
                    );
                }

                return extents;
            }
        }

        /// <summary>
        /// Immutable pre-read fields of a <see cref="DxfDBPoint"/> cached per block definition so repeated INSERTs do not
        /// re-parse the block's DXF groups.
        /// </summary>
        internal readonly struct PointSnapshot
        {
            internal readonly GeoPoint3 Position;
            internal readonly GeoVector3 Normal;
            internal readonly double Thickness;
            internal readonly double EcsRotation;
            internal readonly bool IsDefpoints;

            internal PointSnapshot(
                GeoPoint3 position,
                GeoVector3 normal,
                double thickness,
                double ecsRotation,
                bool isDefpoints
            )
            {
                Position = position;
                Normal = normal;
                Thickness = thickness;
                EcsRotation = ecsRotation;
                IsDefpoints = isDefpoints;
            }
        }

        /// <summary>Whether <paramref name="pdmode"/> is the invisible mode 1 (shape 1 with neither circle nor square).</summary>
        internal static bool IsModeOneInvisible(int pdmode) =>
            (pdmode & 31) == 1 && (pdmode & 32) == 0 && (pdmode & 64) == 0;

        /// <summary>
        /// Whether a drawing's <paramref name="pdmode"/> and <paramref name="pdsize"/> can give a POINT extents different from
        /// its raw position (invisible mode 1, or a visible symbol with a positive drawing-unit size).
        /// </summary>
        internal static bool NeedsSymbolExtents(int pdmode, double pdsize)
        {
            int shape = pdmode & 31;
            bool circle = (pdmode & 32) != 0;
            bool square = (pdmode & 64) != 0;
            return (shape == 1 && !circle && !square)
                || (pdsize > 0.0 && Guard.IsFinite(pdsize) && (shape != 0 || circle || square));
        }

        /// <summary>Reads the point's geometry and Defpoints flag once; false when its coordinates are not finite.</summary>
        internal bool TrySnapshot(out PointSnapshot snapshot)
        {
            GeoPoint3 position = Position;

            if (!position.IsValid)
            {
                snapshot = default;
                return false;
            }

            snapshot = new PointSnapshot(position, Normal, Thickness, EcsRotation, IsDefpoints());
            return true;
        }

        /// <summary>
        /// Computes the box of a cached <paramref name="point"/> for the drawing's <paramref name="pdmode"/> and
        /// <paramref name="pdsize"/> under <paramref name="transform"/> without throwing when the point has no extents.
        /// </summary>
        internal static bool TryExtents(
            in PointSnapshot point,
            int pdmode,
            double pdsize,
            GeoTransform3 transform,
            out GeoAabb3 extents
        )
        {
            if (point.IsDefpoints)
            {
                pdmode = 0;
            }
            else if (IsModeOneInvisible(pdmode))
            {
                extents = default;
                return false;
            }

            extents = ComputeBox(
                point.Position,
                point.Normal,
                point.Thickness,
                point.EcsRotation,
                pdmode,
                pdsize,
                transform
            );
            return true;
        }

        /// <summary>
        /// Computes the box of the point for the drawing's <paramref name="pdmode"/> and <paramref name="pdsize"/>, optionally
        /// transformed by <paramref name="transform"/> (for a point placed inside an INSERT), without throwing when the point
        /// has no extents (<c>$PDMODE</c> of 1 outside layer Defpoints, or non-finite coordinates).
        /// </summary>
        internal bool TryExtents(int pdmode, double pdsize, GeoTransform3 transform, out GeoAabb3 extents)
        {
            // AutoCAD always treats POINTs on layer Defpoints (model space, blocks and dimension *D blocks) as mode 0.
            if (IsDefpoints())
            {
                pdmode = 0;
            }
            else if (IsModeOneInvisible(pdmode))
            {
                extents = default;
                return false;
            }

            GeoPoint3 position = Position;

            if (!position.IsValid)
            {
                extents = default;
                return false;
            }

            int shape = pdmode & 31;
            bool circle = (pdmode & 32) != 0;
            bool square = (pdmode & 64) != 0;
            bool hasSymbol = pdsize > 0.0 && Guard.IsFinite(pdsize) && (shape != 0 || circle || square);
            double thickness = Thickness;
            bool hasThickness = thickness != 0.0 && Guard.IsFinite(thickness);

            if (!hasSymbol && !hasThickness)
            {
                GeoPoint3 mapped = transform == null ? position : transform.Transform(position);
                extents = new GeoAabb3(mapped, mapped);
                return true;
            }

            extents = ComputeBox(
                position,
                Normal,
                hasThickness ? thickness : 0.0,
                hasSymbol ? EcsRotation : 0.0,
                pdmode,
                pdsize,
                transform
            );
            return true;
        }

        private static GeoAabb3 ComputeBox(
            GeoPoint3 position,
            GeoVector3 normal,
            double thickness,
            double ecsRotation,
            int pdmode,
            double pdsize,
            GeoTransform3 transform
        )
        {
            GeoPoint3 Map(GeoPoint3 point) => transform == null ? point : transform.Transform(point);

            int shape = pdmode & 31;
            bool circle = (pdmode & 32) != 0;
            bool square = (pdmode & 64) != 0;
            GeoAabb3 box = GeoAabb3.Empty;

            if (pdsize > 0.0 && Guard.IsFinite(pdsize) && (shape != 0 || circle || square))
            {
                double half = 0.5 * pdsize;
                OcsAxes(normal, out GeoVector3 u, out GeoVector3 v);
                double cos = Math.Cos(ecsRotation);
                double sin = Math.Sin(ecsRotation);
                GeoVector3 rx = u.Multiply(cos).Subtract(v.Multiply(sin));
                GeoVector3 ry = u.Multiply(sin).Add(v.Multiply(cos));

                switch (shape)
                {
                    case 0:
                        box = box.Union(Map(position));
                        break;
                    case 1:
                        break;
                    case 2:
                        box = box.Union(Map(position.Add(rx.Multiply(pdsize))))
                            .Union(Map(position.Subtract(rx.Multiply(pdsize))))
                            .Union(Map(position.Add(ry.Multiply(pdsize))))
                            .Union(Map(position.Subtract(ry.Multiply(pdsize))));
                        break;
                    case 3:
                    {
                        double diag = pdsize * Math.Sqrt(0.5);
                        GeoVector3 d1 = rx.Add(ry).Multiply(diag);
                        GeoVector3 d2 = rx.Subtract(ry).Multiply(diag);
                        box = box.Union(Map(position.Add(d1)))
                            .Union(Map(position.Subtract(d1)))
                            .Union(Map(position.Add(d2)))
                            .Union(Map(position.Subtract(d2)));
                        break;
                    }
                    case 4:
                        box = box.Union(Map(position)).Union(Map(position.Add(ry.Multiply(half))));
                        break;
                    default:
                        box = box.Union(Map(position));
                        break;
                }

                if (circle)
                {
                    if (transform == null)
                    {
                        box = box.Union(new GeoCircle3(position, normal, half).GetAabb());
                    }
                    else
                    {
                        GeoPoint3 center = transform.Transform(position);
                        GeoVector3 a = transform.Transform(u.Multiply(half));
                        GeoVector3 b = transform.Transform(v.Multiply(half));
                        var reach = new GeoVector3(
                            Math.Sqrt(a.X * a.X + b.X * b.X),
                            Math.Sqrt(a.Y * a.Y + b.Y * b.Y),
                            Math.Sqrt(a.Z * a.Z + b.Z * b.Z)
                        );
                        box = box.Union(center.Subtract(reach)).Union(center.Add(reach));
                    }
                }

                if (square)
                {
                    GeoVector3 sx = rx.Multiply(half);
                    GeoVector3 sy = ry.Multiply(half);
                    box = box.Union(Map(position.Add(sx).Add(sy)))
                        .Union(Map(position.Add(sx).Subtract(sy)))
                        .Union(Map(position.Subtract(sx).Add(sy)))
                        .Union(Map(position.Subtract(sx).Subtract(sy)));
                }
            }
            else
            {
                box = box.Union(Map(position));
            }

            if (thickness != 0.0 && Guard.IsFinite(thickness))
            {
                GeoVector3 extrude = normal.Multiply(thickness);
                box = box.Union(box.Translate(transform == null ? extrude : transform.Transform(extrude)));
            }

            return box;
        }

        private bool IsDefpoints()
        {
            string layer = Item.Layer;
            return layer != null
                && string.Equals(DxfReader.NameOf(layer), "Defpoints", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Gets the point as the library's, as the AutoCAD bridge's <c>ToGeoPoint3</c> gives a <c>Point3d</c>: the shape
        /// <see cref="DxfEntity.GetGeometry"/> gives, to the bit. The point at (3, 4, 5) is the <see cref="GeoPoint3"/>
        /// (3, 4, 5).
        /// </summary>
        /// <returns>The point, in world coordinates.</returns>
        /// <exception cref="InvalidOperationException">Thrown when a number of its record is not finite, or the point is erased.</exception>
        public GeoPoint3 ToGeoPoint3() => ShapeAs<GeoPoint3>(nameof(ToGeoPoint3), false, Tolerance.Default);

        /// <summary>
        /// Gets the point in the plane, as <see cref="DxfReader"/> reads it with <see cref="DxfReadOptions.PlanAs2D"/>: the point
        /// at (3, 4, 0) is the <see cref="GeoPoint2"/> (3, 4). The point at (3, 4, 5) does not lie on the floor, and is refused
        /// rather than flattened, where the AutoCAD bridge's <c>ToGeoPoint2</c> drops z.
        /// </summary>
        /// <returns>The point in the plane.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the point does not lie on the floor, a number of its record is
        /// not finite, or it is erased.</exception>
        public GeoPoint2 ToGeoPoint2() => ToGeoPoint2(Tolerance.Default);

        /// <summary>
        /// Gets the point in the plane, as <see cref="ToGeoPoint2()"/> does, as <see cref="DxfReader"/> reads it within a
        /// tolerance, which a point does not need: it gives the same at any.
        /// </summary>
        /// <param name="tolerance">The tolerance, as <see cref="DxfReadOptions.Tolerance"/> reads it.</param>
        /// <returns>The point in the plane.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the point does not lie on the floor, a number of its record is
        /// not finite, or it is erased.</exception>
        public GeoPoint2 ToGeoPoint2(Tolerance tolerance) => ShapeAs<GeoPoint2>(nameof(ToGeoPoint2), true, tolerance);

        /// <summary>
        /// Moves, turns, scales or mirrors the point, as AutoCAD's <c>TransformBy</c> does: its position is moved, and its
        /// normal and thickness are carried as ezdxf carries them, as a <see cref="DxfLine"/>'s are, a mirror taking the image of the
        /// normal and the nought below nought its matrix leaves as nought; the turn of its symbol (<see cref="EcsRotation"/>) is
        /// the angle the image of its x axis makes in the system of the new normal, from nought to a whole turn, as AutoCAD 2021
        /// writes it (180 across x = 40, 30 for a turn of 30 degrees). The record is written once.
        /// </summary>
        /// <param name="transform">The transformation.</param>
        /// <exception cref="ArgumentNullException">Thrown when the transformation is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the transformation takes the normal to no length.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the point is erased.</exception>
        private protected override void TransformEntity(GeoTransform3 transform)
        {
            if (transform == null)
            {
                throw new ArgumentNullException(nameof(transform));
            }

            GeoPoint3 position = transform.Transform(Position);
            double thickness = Thickness;
            GeoVector3 raised = transform.Transform(Normal.Multiply(thickness != 0.0 ? Math.Abs(thickness) : 1.0));
            double length = raised.Length;

            if (!(length > 0.0) || double.IsInfinity(length))
            {
                throw new ArgumentException(
                    "The transformation takes the normal of the point to no direction.",
                    nameof(transform)
                );
            }

            // The turn of its symbol is the angle the image of its x axis makes in the system of the new plane, from nought to a
            // whole turn, as AutoCAD 2021 writes it: 180 where a mirror across x = 40 takes the x axis to -x, 112.6 across a line
            // at 56.3 degrees, 30 for a turn of 30 degrees; none where it is nought.
            GeoVector3 unit = raised.Divide(length);
            double was = GetDouble(50, 0.0);
            double turn = DxfOcsTransform.WholeTurn(new DxfOcsTransform(Normal, unit, transform).TransformDegrees(was));
            KeyValuePair<int, string>[] angle =
                turn < 1E-9 || turn > 360.0 - 1E-9
                    ? (
                        was == 0.0
                            ? new KeyValuePair<int, string>[0]
                            : new[] { new KeyValuePair<int, string>(50, null) }
                    )
                    : (
                        Same(turn, was)
                            ? new KeyValuePair<int, string>[0]
                            : new[] { new KeyValuePair<int, string>(50, Numbers.Exact(turn)) }
                    );
            SetGroups(Join(PointGroups(10, position, Origin), NormalGroups(unit), angle));

            if (thickness != 0.0)
            {
                Thickness = thickness < 0.0 ? -length : length;
            }
        }

        [DxfType("POINT")]
        internal static DxfEntity Create(DxfItem item) => new DxfDBPoint(item);

        /// <inheritdoc/>
        private protected override IReadOnlyList<int> GroupOrder => Order;

        /// <summary>The groups of a point made in code: its marker and its position.</summary>
        private static IEnumerable<DxfTypedValue> Groups(GeoPoint3 position)
        {
            if (!position.IsValid)
            {
                throw new ArgumentException(
                    "A point has to be of finite numbers: " + position + " is not.",
                    nameof(position)
                );
            }

            return new[]
            {
                new DxfTypedValue(100, "AcDbPoint"),
                new DxfTypedValue(10, Numbers.Exact(position.X + 0.0)),
                new DxfTypedValue(20, Numbers.Exact(position.Y + 0.0)),
                new DxfTypedValue(30, Numbers.Exact(position.Z + 0.0)),
            };
        }
    }
}
