using System;
using System.Collections.Generic;
using System.Globalization;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// A SOLID of a DXF file, as AutoCAD's <c>Solid</c>: a filled area of three or four corners in the plane of its
    /// <see cref="Normal"/>, standing up by its <see cref="Thickness"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The corners are groups 10 to 13 in the system of the normal, in DXF's order: the area runs 0, 1, 3, 2 round, so the
    /// square of side 2 is (0, 0), (2, 0), (0, 2), (2, 2). <see cref="GetPointAt(short)"/> gives a corner in the world, taken
    /// there as <see cref="DxfReader"/> takes it, a corner with no height of its own at that of the first; a triangle repeats its
    /// third corner as its fourth.
    /// </para>
    /// <para>
    /// A TRACE, which AutoCAD reads as a <c>Trace</c> of its own, is not a <see cref="DxfSolid"/>.
    /// <c>new DxfSolid(a, b, c, d)</c> makes one in code, to be added to a drawing of any version.
    /// </para>
    /// </remarks>
    public sealed class DxfSolid : DxfEntity
    {
        // The groups of AcDbTrace in the order AutoCAD writes them.
        private static readonly IReadOnlyList<int> Order = Array.AsReadOnly(
            new[] { 100, 10, 20, 30, 11, 21, 31, 12, 22, 32, 13, 23, 33, 39, 210, 220, 230 }
        );

        private static readonly GeoPoint3 Origin = new GeoPoint3(0.0, 0.0, 0.0);

        /// <summary>Initializes a solid whose four corners are at the origin, as AutoCAD's <c>new Solid()</c>, on layer 0 in no file; give it its corners with <see cref="SetPointAt(short, GeoPoint3)"/>.</summary>
        public DxfSolid()
            : this(Origin, Origin, Origin, Origin) { }

        /// <summary>Initializes a triangle, as AutoCAD's <c>new Solid(pointer1, pointer2, pointer3)</c>: the third corner written again as the fourth.</summary>
        /// <param name="pointer1">The first corner, in the plane of the normal (0, 0, 1).</param>
        /// <param name="pointer2">The second corner.</param>
        /// <param name="pointer3">The third corner.</param>
        /// <exception cref="ArgumentException">Thrown when a coordinate is not a finite number.</exception>
        public DxfSolid(GeoPoint3 pointer1, GeoPoint3 pointer2, GeoPoint3 pointer3)
            : this(pointer1, pointer2, pointer3, pointer3) { }

        /// <summary>
        /// Initializes a solid of four corners, as AutoCAD's <c>new Solid(pointer1, pointer2, pointer3, pointer4)</c>, in DXF's
        /// order (the area runs 1, 2, 4, 3 round), on layer 0 in no file until it is added to one.
        /// </summary>
        /// <param name="pointer1">The first corner, in the plane of the normal (0, 0, 1).</param>
        /// <param name="pointer2">The second corner.</param>
        /// <param name="pointer3">The third corner.</param>
        /// <param name="pointer4">The fourth corner.</param>
        /// <exception cref="ArgumentException">Thrown when a coordinate is not a finite number.</exception>
        public DxfSolid(GeoPoint3 pointer1, GeoPoint3 pointer2, GeoPoint3 pointer3, GeoPoint3 pointer4)
            : base("SOLID", Groups(new[] { pointer1, pointer2, pointer3, pointer4 })) { }

        private DxfSolid(DxfItem item)
            : base(item) { }

        /// <summary>
        /// Gets a corner in the world, as AutoCAD's <c>GetPointAt</c>: groups 10 + index, 20 + index and 30 + index in the system
        /// of the normal, the height of the first where the corner gives none, the third where the record gives no fourth.
        /// </summary>
        /// <param name="index">The corner, from 0 to 3.</param>
        /// <returns>The corner.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the index is not from 0 to 3.</exception>
        public GeoPoint3 GetPointAt(short index)
        {
            Corner(index);
            return OcsToWorld(Normal, Local(index));
        }

        /// <summary>
        /// Moves a corner, given in the world, as AutoCAD's <c>SetPointAt</c>: written in the system of the normal, its height
        /// with it.
        /// </summary>
        /// <param name="index">The corner, from 0 to 3.</param>
        /// <param name="point">Where it is to be, in the world.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the index is not from 0 to 3.</exception>
        /// <exception cref="ArgumentException">Thrown when a coordinate is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the solid is erased.</exception>
        public void SetPointAt(short index, GeoPoint3 point)
        {
            Corner(index);

            if (!point.IsValid)
            {
                throw new ArgumentException(
                    "A corner has to be of finite numbers: " + point + " is not.",
                    nameof(point)
                );
            }

            if (GetPointAt(index).Equals(point))
            {
                return;
            }

            GeoPoint3 ocs = WorldToOcs(Normal, point);

            if (index == 3 && GetString(13) == null && GetString(23) == null && GetString(33) == null)
            {
                SetGroups(
                    new[]
                    {
                        new KeyValuePair<int, string>(13, Numbers.Exact(ocs.X + 0.0)),
                        new KeyValuePair<int, string>(23, Numbers.Exact(ocs.Y + 0.0)),
                        new KeyValuePair<int, string>(33, Numbers.Exact(ocs.Z + 0.0)),
                    }
                );
                return;
            }

            SetGroups(CornerGroups(index, ocs, Local(index)));
        }

        /// <summary>
        /// Gets or sets the normal of the plane of the solid (groups 210, 220, 230), of unit length; (0, 0, 1) where the record
        /// gives none.
        /// </summary>
        /// <value>
        /// Set, a direction of some length, written made of unit length, alone: the corners keep their coordinates in the
        /// system of the plane, which is the new one's, as AutoCAD 2021 keeps them, so the solid turns with the plane. The
        /// solid of corners (200, 0), (210, 0), (200, 10) and (210, 10) given the normal (0, 0.6, 0.8) has them at (-200, 0, 0),
        /// (-210, 0, 0), (-200, -8, 6) and (-210, -8, 6) (check D35d).
        /// </value>
        /// <exception cref="ArgumentException">Thrown when the direction set has no length or is not finite.</exception>
        /// <exception cref="InvalidOperationException">Thrown when set on a solid that is erased.</exception>
        public GeoVector3 Normal
        {
            get => GetNormal();
            set => SetNormal(value);
        }

        /// <summary>
        /// Gives the solid a normal, its corners kept where they stand in the world, each written anew in the system of the new
        /// normal, its height with it, to the rounding of that change: for the solids the library makes and places itself, as
        /// the arrowheads of a leader.
        /// </summary>
        internal void SetNormalKeepingPlace(GeoVector3 value)
        {
            KeyValuePair<int, string>[] normal = NormalGroups(value);

            if (normal.Length == 0)
            {
                return;
            }

            double length = value.Length;
            GeoVector3 unit = Math.Abs(length - 1.0) <= 1E-12 ? value : value.Divide(length);
            GeoVector3 old = GetNormal();
            var parts = new List<KeyValuePair<int, string>[]> { normal };

            for (int i = 0; i < 4; i++)
            {
                if (GetString(10 + i) != null || GetString(20 + i) != null || GetString(30 + i) != null)
                {
                    parts.Add(PointGroups(10 + i, WorldToOcs(unit, OcsToWorld(old, Local(i))), Origin));
                }
            }

            SetGroups(Join(parts.ToArray()));
        }

        /// <summary>Gets or sets how far the solid stands up along its <see cref="Normal"/> (group 39); nought where the record gives none.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the thickness set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when set on a solid that is erased.</exception>
        public double Thickness
        {
            get => GetThickness();
            set => SetThickness(value);
        }

        /// <summary>
        /// Gets the area of the solid as the library's polygon, as <see cref="DxfEntity.GetGeometry"/> gives it, to the bit: its
        /// corners in the world in DXF's order 1, 2, 4, 3, a fourth the same as the third to the bit a triangle. The square of
        /// side 2 written (0, 0), (2, 0), (0, 2), (2, 2) is the <see cref="GeoPolygon3"/> (0, 0, 0), (2, 0, 0), (2, 2, 0),
        /// (0, 2, 0).
        /// </summary>
        /// <returns>The polygon, in world coordinates.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the solid encloses no area within the default tolerance, a
        /// number of its record is not finite, or it is erased.</exception>
        public GeoPolygon3 ToGeoPolygon3() => ShapeAs<GeoPolygon3>(nameof(ToGeoPolygon3), false, Tolerance.Default);

        /// <summary>
        /// Gets the area of the solid as a polygon of the plane, as <see cref="DxfReader"/> reads it with
        /// <see cref="DxfReadOptions.PlanAs2D"/> within the default tolerance: the square above is the <see cref="GeoPolygon2"/>
        /// (0, 0), (2, 0), (2, 2), (0, 2). One at a height, or on a normal other than (0, 0, 1) and (0, 0, -1), does not lie on
        /// the floor, and is refused.
        /// </summary>
        /// <returns>The polygon in the plane.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the solid does not lie on the floor, encloses no area within the
        /// default tolerance, a number of its record is not finite, or it is erased.</exception>
        public GeoPolygon2 ToGeoPolygon2() => ToGeoPolygon2(Tolerance.Default);

        /// <summary>
        /// Gets the area of the solid as a polygon of the plane, as <see cref="ToGeoPolygon2()"/> does, within a tolerance, which
        /// says whether it encloses an area.
        /// </summary>
        /// <param name="tolerance">The tolerance, as <see cref="DxfReadOptions.Tolerance"/> reads it.</param>
        /// <returns>The polygon in the plane.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the solid does not lie on the floor, encloses no area within the
        /// tolerance, a number of its record is not finite, or it is erased.</exception>
        public GeoPolygon2 ToGeoPolygon2(Tolerance tolerance) =>
            ShapeAs<GeoPolygon2>(nameof(ToGeoPolygon2), true, tolerance);

        /// <summary>
        /// Moves, turns, scales or mirrors the solid, as AutoCAD's <c>TransformBy</c>, as ezdxf carries one: each corner the record
        /// gives taken from the old plane to the world, moved, and into the plane of the new normal, square to where the old
        /// plane's axes go, or under a mirror the image of the old normal, as AutoCAD takes it; the thickness scaled with it. The
        /// record is written once.
        /// </summary>
        /// <param name="transform">The transformation.</param>
        /// <exception cref="ArgumentNullException">Thrown when the transformation is null.</exception>
        /// <exception cref="ArgumentException">Thrown when it takes the plane of the solid to no plane.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the solid is erased.</exception>
        private protected override void TransformEntity(GeoTransform3 transform)
        {
            if (transform == null)
            {
                throw new ArgumentNullException(nameof(transform));
            }

            if (DxfOcsTransform.IsIdentity(transform))
            {
                return;
            }

            var ocs = DxfOcsTransform.OfImage(Normal, transform);
            var parts = new List<KeyValuePair<int, string>[]>();
            bool hasFourth = GetString(13) != null || GetString(23) != null || GetString(33) != null;
            int count = hasFourth ? 4 : 3;
            var moved = new GeoPoint3[count];

            for (int i = 0; i < count; i++)
            {
                moved[i] = ocs.Vertex(Local(i));
            }

            double newFirstZ = moved[0].Z;

            for (int i = 0; i < count; i++)
            {
                GeoPoint3 current =
                    i == 0
                        ? GetPoint(10, Origin)
                        : new GeoPoint3(
                            GetDouble(10 + i, 0.0),
                            GetDouble(20 + i, 0.0),
                            GetString(30 + i) != null ? GetDouble(30 + i, 0.0) : newFirstZ
                        );
                parts.Add(CornerGroups(i, moved[i], current));
            }

            if (GetString(39) != null)
            {
                double thickness = ocs.Thickness(GetThickness());
                parts.Add(
                    Same(thickness, GetThickness())
                        ? new KeyValuePair<int, string>[0]
                        : new[] { new KeyValuePair<int, string>(39, Numbers.Exact(thickness + 0.0)) }
                );
            }

            parts.Add(NormalGroups(ocs.NewExtrusion));
            SetGroups(Join(parts.ToArray()));
        }

        [DxfType("SOLID")]
        internal static DxfEntity Create(DxfItem item) => new DxfSolid(item);

        /// <inheritdoc/>
        private protected override IReadOnlyList<int> GroupOrder => Order;

        /// <summary>A corner in the system of the normal, as the reader reads it.</summary>
        private GeoPoint3 Local(int index)
        {
            GeoPoint3 first = GetPoint(10, Origin);
            int at = index == 3 && GetString(13) == null && GetString(23) == null && GetString(33) == null ? 2 : index;
            GeoPoint3 p = GetPoint(10 + at, Origin);
            return GetString(30 + at) != null || at == 0 ? p : new GeoPoint3(p.X, p.Y, first.Z);
        }

        /// <summary>The changed coordinate groups for a corner compared against its effective current value.</summary>
        private static KeyValuePair<int, string>[] CornerGroups(int index, GeoPoint3 value, GeoPoint3 current)
        {
            var groups = new List<KeyValuePair<int, string>>(3);

            if (!Same(value.X, current.X))
            {
                groups.Add(new KeyValuePair<int, string>(10 + index, Numbers.Exact(value.X + 0.0)));
            }

            if (!Same(value.Y, current.Y))
            {
                groups.Add(new KeyValuePair<int, string>(20 + index, Numbers.Exact(value.Y + 0.0)));
            }

            if (!Same(value.Z, current.Z))
            {
                groups.Add(new KeyValuePair<int, string>(30 + index, Numbers.Exact(value.Z + 0.0)));
            }

            return groups.ToArray();
        }

        private static void Corner(short index)
        {
            if (index < 0 || index > 3)
            {
                throw new ArgumentOutOfRangeException(nameof(index), index, "A solid has the corners 0 to 3.");
            }
        }

        private static IEnumerable<DxfTypedValue> Groups(GeoPoint3[] corners)
        {
            var groups = new List<DxfTypedValue> { new DxfTypedValue(100, "AcDbTrace") };

            for (int i = 0; i < corners.Length; i++)
            {
                if (!corners[i].IsValid)
                {
                    throw new ArgumentException(
                        "A corner has to be of finite numbers: " + corners[i] + " is not.",
                        "pointer" + (i + 1).ToString(CultureInfo.InvariantCulture)
                    );
                }

                groups.Add(new DxfTypedValue(10 + i, Numbers.Exact(corners[i].X + 0.0)));
                groups.Add(new DxfTypedValue(20 + i, Numbers.Exact(corners[i].Y + 0.0)));
                groups.Add(new DxfTypedValue(30 + i, Numbers.Exact(corners[i].Z + 0.0)));
            }

            return groups;
        }
    }
}
