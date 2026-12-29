using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using GeometryHelper.Export;
using GeometryHelper.Geometry;
using GeometryHelper.Internal.Nurbs;
using static GeometryHelper.Dxf.DxfLeaderGroups;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// A LEADER of a DXF file, as AutoCAD's <c>Leader</c>: a line through its vertices in the world, with an arrow at its first,
    /// drawn straight or as a spline, that points to an MTEXT, a TOLERANCE or an INSERT (<see cref="Annotation"/>), drawn by its
    /// dimension style with the overrides of its extended data.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The leader through (0, 0, 0), (10, 10, 0) and (20, 10, 0) has three vertices, <see cref="FirstVertex"/> where its arrow
    /// is and <see cref="LastVertex"/> where its words are; as a curve its parameter is AutoCAD's, the index of a vertex plus
    /// how far along the segment it leaves, so that 1.5 is (15, 10, 0), and its length is 24.14. Splined (<see cref="IsSplined"/>),
    /// it is walked along the spline fitted through its vertices, as <see cref="Explode"/> fits one, its parameter the lengths of
    /// its chords, the spline fitted
    /// once and kept until the drawing is next changed. <see cref="DxfEntity.GetGeometry"/> gives that curve, the polyline of its
    /// vertices or the spline, so that <see cref="DxfEntity.IntersectWith"/> meets the leader on it, as AutoCAD's does: the
    /// leader from (0, 0, 0) to (10, 5, 0) meets the line x = 5 at (5, 2.5, 0).
    /// </para>
    /// <para>
    /// The size of its arrow, the gap to its words and the other variables of its dimension style AutoCAD lets one leader have
    /// of its own are read from its overrides where it has them, the extended data of ACAD between <c>DSTYLE</c> and its
    /// braces, as AutoCAD and ezdxf write them, and from its dimension style where it has not: <see cref="Dimasz"/> 2.5 of the
    /// style Standard until it is set to 3.5, which writes the override <c>1070 41, 1040 3.5</c>. A variable a style gives no
    /// value of is AutoCAD's own default, the one of its imperial drawing (DIMASZ 0.18). A copy in no file
    /// (<see cref="DxfEntity.Clone"/>) reads the dimension style, the arrow block and the linetype of the drawing it was copied
    /// from, as its original does.
    /// </para>
    /// <para>
    /// Each property is written into the LEADER's own groups, every other group keeping its text; a property given the value
    /// it has changes nothing. AutoCAD draws a leader anew from its vertices and its annotation (<c>EvaluateLeader</c>): what it
    /// draws is not in the file, and the library writes the data it is drawn from. A file older than R13 has no LEADER, and
    /// <see cref="DxfBlockTableRecord.AppendEntity(DxfEntity)"/> refuses one there.
    /// </para>
    /// </remarks>
    public sealed partial class DxfLeader : DxfCurve
    {
        // The groups of AcDbLeader in the order AutoCAD writes them, a vertex being 10, 20 and 30.
        private static readonly IReadOnlyList<int> Order = Array.AsReadOnly(
            new[]
            {
                100,
                3,
                71,
                72,
                73,
                74,
                75,
                40,
                41,
                76,
                10,
                20,
                30,
                77,
                340,
                210,
                220,
                230,
                211,
                221,
                231,
                212,
                222,
                232,
                213,
                223,
                233,
            }
        );

        private static readonly IReadOnlyCollection<int> VertexCodes = Array.AsReadOnly(new[] { 10, 20, 30 });

        private static readonly GeoVector3 Nought = new GeoVector3(0.0, 0.0, 0.0);

        /// <summary>
        /// Initializes a LEADER of no vertices with an arrow and no annotation, in the dimension style Standard, as AutoCAD's
        /// <c>new Leader()</c>, on layer 0 in no file; give it its vertices with <see cref="AppendVertex"/>, two at least.
        /// </summary>
        public DxfLeader()
            : base(
                "LEADER",
                new[]
                {
                    new DxfTypedValue(100, "AcDbLeader"),
                    new DxfTypedValue(3, "Standard"),
                    new DxfTypedValue(71, "1"),
                    new DxfTypedValue(72, "0"),
                    new DxfTypedValue(73, "3"),
                    new DxfTypedValue(74, "1"),
                    new DxfTypedValue(75, "0"),
                    new DxfTypedValue(76, "0"),
                }
            ) { }

        private DxfLeader(DxfItem item)
            : base(item) { }

        [DxfType("LEADER")]
        internal static DxfEntity Create(DxfItem item) => new DxfLeader(item);

        /// <inheritdoc/>
        private protected override IReadOnlyList<int> GroupOrder => Order;

        /// <summary>
        /// Gets the plane of the leader, as AutoCAD's <c>GetPlane</c>: that of its <see cref="Normal"/> through its first vertex,
        /// where every vertex lies in it to <see cref="Tolerance.Default"/>.
        /// </summary>
        /// <returns>The plane.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the leader has no vertex, or a vertex lies off that plane, as
        /// AutoCAD answers eNotPlanar.</exception>
        public override GeoPlane3 GetPlane()
        {
            if (!PlaneOf(out GeoPlane3 plane, out int off))
            {
                throw new InvalidOperationException("The leader has no vertex: it has no plane.");
            }

            if (off >= 0)
            {
                throw new InvalidOperationException(
                    "The vertex "
                        + off.ToString(CultureInfo.InvariantCulture)
                        + " of the leader lies off the plane of its normal through its first, as AutoCAD answers eNotPlanar."
                );
            }

            return plane;
        }

        /// <summary>
        /// Gets whether the leader lies in one plane, as AutoCAD's <c>IsPlanar</c>: whether <see cref="GetPlane"/> finds one, every
        /// vertex in the plane of its <see cref="Normal"/> through its first to <see cref="Tolerance.Default"/>. The leader
        /// through (0, 0, 0), (10, 10, 0) and (20, 10, 0) lies in one; its last vertex lifted to (20, 10, 0.5), it does not.
        /// </summary>
        public override bool IsPlanar => PlaneOf(out _, out int off) && off < 0;

        /// <summary>
        /// Puts the leader in a plane, as AutoCAD's <c>SetPlane</c>: its normal (210) the plane's, each vertex moved straight
        /// onto the plane, and the direction of its hook line (211) laid in the plane, the x axis of the plane's own system
        /// where it stood along the normal. The leader through (0, 0, 5), (10, 10, 5) and (20, 10, 8) put in the floor runs
        /// through (0, 0, 0), (10, 10, 0) and (20, 10, 0), its normal (0, 0, 1). A vertex and a direction in the plane already
        /// keep their numbers, a hook (2, 0, 0) as a scale of 2 leaves it among them, and a normal the plane's to 1E-12 keeps
        /// its own, so that the leader put in its own plane changes nothing. The annotation is an entity of its own,
        /// and stays where it is; the offsets of the last vertex from it (212 and 213) are kept. The points and direction of
        /// every annotation context are laid in the plane too.
        /// </summary>
        /// <param name="value">The plane.</param>
        /// <exception cref="ArgumentException">Thrown when the plane is not valid: a point not finite, or a normal of no length.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the leader is erased.</exception>
        public void SetPlane(GeoPlane3 value)
        {
            if (!value.IsValid)
            {
                throw new ArgumentException(
                    "A plane has a finite origin and a normal of unit length: " + value + " has not.",
                    nameof(value)
                );
            }

            // The normal as the record has it where it is the plane's to the rounding, so that its own plane writes nothing.
            GeoVector3 normal = Kept(GetNormal(), value.Normal);
            List<GeoPoint3> vertices = Vertices();

            for (int i = 0; i < vertices.Count; i++)
            {
                vertices[i] = OntoPlane(vertices[i], value.Origin, normal);
            }

            var head = new List<KeyValuePair<int, string>>();
            head.AddRange(NormalGroups(normal));
            var hook = new GeoPoint3(1.0, 0.0, 0.0);
            GeoVector3 laid = InPlane(GetPoint(211, hook).ToVector(), normal, new DxfOcsTransform.Axes(normal).X);
            head.AddRange(PointGroups(211, new GeoPoint3(laid.X, laid.Y, laid.Z), hook));
            WriteVertices(vertices, -1, head.ToArray());
            LayLeaderContexts(
                point => OntoPlane(point, value.Origin, normal),
                along => InPlane(along, normal, new DxfOcsTransform.Axes(normal).X)
            );
        }

        /// <summary>
        /// A point moved straight onto a plane: as it is, to the bit, where it lies in it to the rounding of the distance, 1E-12
        /// of its distance from the plane's origin, so that a point moved onto the plane stays where it is moved again.
        /// </summary>
        internal static GeoPoint3 OntoPlane(GeoPoint3 point, GeoPoint3 origin, GeoVector3 normal)
        {
            GeoVector3 from = origin.GetVectorTo(point);
            double off = normal.DotProduct(from);
            return Math.Abs(off) <= 1E-12 * (1.0 + from.Length)
                ? point
                : new GeoPoint3(point.X - off * normal.X, point.Y - off * normal.Y, point.Z - off * normal.Z);
        }

        /// <summary>
        /// A direction laid in a plane of a normal: as it is, to the bit and of the length it has, where it lies in the plane to
        /// the rounding, 1E-12 of its length; else laid in the plane and made of unit length; the fallback where it stands
        /// along the normal, to the vector tolerance of <see cref="Tolerance.Default"/>, or has no length.
        /// </summary>
        internal static GeoVector3 InPlane(GeoVector3 direction, GeoVector3 normal, GeoVector3 fallback)
        {
            double along = direction.DotProduct(normal);
            double size = direction.Length;

            if (size > 0.0 && Math.Abs(along) <= 1E-12 * size)
            {
                return direction;
            }

            var laid = new GeoVector3(
                direction.X - along * normal.X,
                direction.Y - along * normal.Y,
                direction.Z - along * normal.Z
            );
            double length = laid.Length;

            if (!(length > Tolerance.Default.EqualVector * size))
            {
                return fallback;
            }

            return Math.Abs(length - 1.0) <= 1E-12 ? laid : laid.Multiply(1.0 / length);
        }

        /// <summary>A direction as it was, to the bit, where it is the new one to 1E-12; else the new one.</summary>
        internal static GeoVector3 Kept(GeoVector3 old, GeoVector3 now) =>
            old.Subtract(now).Length <= 1E-12 ? old : now;

        /// <summary>
        /// The plane of the normal through the first vertex, and the first vertex off it by more than the point tolerance, -1
        /// for none; false where the leader has no vertex.
        /// </summary>
        private bool PlaneOf(out GeoPlane3 plane, out int off)
        {
            // The vertices read once: each read of one reads the record, every vertex of it.
            List<GeoPoint3> vertices = Vertices();
            plane = default(GeoPlane3);
            off = -1;

            if (vertices.Count == 0)
            {
                return false;
            }

            plane = new GeoPlane3(vertices[0], Normal);

            for (int i = 1; i < vertices.Count; i++)
            {
                if (Math.Abs(plane.SignedDistanceTo(vertices[i])) > Tolerance.Default.EqualPoint)
                {
                    off = i;
                    break;
                }
            }

            return true;
        }

        /// <summary>
        /// Gets the box the leader fills, as AutoCAD's <c>GeometricExtents</c>, its arrowhead not counted: the box of its
        /// vertices, a leader from (0, 0, 0) to (10, 5, 0) giving the box from the one to the other; a splined one
        /// (<see cref="IsSplined"/>) too, as AutoCAD 2021 gives it, though its spline bows past them: through (0, 0, 0),
        /// (10, 10, 0) and (20, 10, 0) the spline rises to y = 10.43 between the second vertex and the last, and the box runs
        /// from (0, 0, 0) to (20, 10, 0).
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the leader has no vertex, or is splined and its vertices are
        /// all one point.</exception>
        public override GeoAabb3 GeometricExtents
        {
            get
            {
                // A splined leader whose vertices are all one point is no curve.
                Splined();

                // The vertices read once: each read of one reads the record, every vertex of it.
                List<GeoPoint3> vertices = Vertices();

                if (vertices.Count == 0)
                {
                    throw new InvalidOperationException("The leader has no vertex: it has no extents.");
                }

                GeoPoint3 first = vertices[0];
                double[] box = { first.X, first.Y, first.Z, first.X, first.Y, first.Z };

                for (int i = 1; i < vertices.Count; i++)
                {
                    GeoPoint3 p = vertices[i];
                    box[0] = Math.Min(box[0], p.X);
                    box[1] = Math.Min(box[1], p.Y);
                    box[2] = Math.Min(box[2], p.Z);
                    box[3] = Math.Max(box[3], p.X);
                    box[4] = Math.Max(box[4], p.Y);
                    box[5] = Math.Max(box[5], p.Z);
                }

                return new GeoAabb3(new GeoPoint3(box[0], box[1], box[2]), new GeoPoint3(box[3], box[4], box[5]));
            }
        }

        /// <summary>Refuses a leader of fewer than two vertices, which AutoCAD does not take into a drawing.</summary>
        /// <exception cref="ArgumentException">Thrown when the leader has fewer than two vertices.</exception>
        internal override void Appending(DxfBlockTableRecord owner)
        {
            if (NumVertices < 2)
            {
                throw new ArgumentException(
                    "A leader has two vertices at least, as AutoCAD takes one, and this one has "
                        + NumVertices.ToString(CultureInfo.InvariantCulture)
                        + ": give it them by AppendVertex first.",
                    "entity"
                );
            }
        }

        // The arrowheads under which AutoCAD 2021 runs a leader's line to the point it names; under any other block, one of the
        // drawing's own too, the line starts at the arrow's back.
        private static bool ReachesPoint(string arrow)
        {
            switch (arrow.ToUpperInvariant())
            {
                case "_ARCHTICK":
                case "_OBLIQUE":
                case "_DOTSMALL":
                case "_SMALL":
                case "_INTEGRAL":
                case "_NONE":
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Gets the arrowhead and the line, or the spline, the leader breaks into, as AutoCAD 2021's <c>Explode</c> gives them:
        /// first, where it has an arrow (<see cref="HasArrowHead"/>), its arrowhead at the first vertex pointing away from the
        /// second, <see cref="Dimasz"/> times <see cref="Dimscale"/> long (a scale of nought taken as 1): an INSERT of the block
        /// of <see cref="Dimldrblk"/> turned and scaled so, or, where it names none, AutoCAD's closed filled arrow as a SOLID a
        /// third as wide as long, its corners the one on the right of the leader, the tip, and the one on its left; then one
        /// LWPOLYLINE through its vertices on its plane (a LINE between each two, a leader whose vertices stand off the plane of
        /// its normal, which a polyline cannot hold), or for a splined one (<see cref="IsSplined"/>) one SPLINE of degree 3
        /// through them, starting along its first segment and ending along its last, its knots the lengths of the chords. Where
        /// it has an arrow, the line starts at the arrow's back, the arrow's length along its first segment. Each has the
        /// leader's own look, its colour, true colour, linetype and lineweight, whatever its dimension style or its overrides
        /// draw a leader with, as AutoCAD 2021 gives them. The leader from (0, 0, 0) through (10, 10, 0) to (20, 10, 0) with an
        /// arrow 2.5 long gives a SOLID of the corners (2.06, 1.47, 0), (0, 0, 0) and (1.47, 2.06, 0), and a polyline from
        /// (1.77, 1.77, 0) through (10, 10, 0) to (20, 10, 0). The hook AutoCAD runs on under the words of a leader that has one
        /// and holds its words above or below its line (<see cref="Dimtad"/> not nought), to where they end, is AutoCAD's to
        /// work out from its fonts, and is among them where the drawing's <see cref="DxfDatabase.FontSearchPath"/> measures the
        /// MTEXT it points to (check F1b): the last vertex moved along the hook to the far end of the words, "ABC" of txt.shx
        /// 2.5 high held at (22, 10, 0), its hook ending at (21.375, 8.125, 0), giving a polyline ending at (28.667, 8.125, 0).
        /// </summary>
        /// <returns>The entities, in no file, to be added to a drawing by <see cref="DxfBlockTableRecord.AppendEntity(DxfEntity)"/>.</returns>
        public override IReadOnlyList<DxfEntity> Explode()
        {
            List<GeoPoint3> vertices = Vertices(out _);
            double tolerance = Tolerance.Default.EqualPoint;
            var parts = new List<DxfEntity>();

            // The extended data read once: each read of it reads the record, every vertex of it.
            List<DxfTypedValue> data = Acad(out int open, out int close);

            string Value(int code)
            {
                List<DxfTypedValue> pair = Override(data, open, close, code);
                return pair != null ? pair[1].Value : StyleValue(code);
            }

            var look = new Look(this);
            GeoVector3 normal = Normal;
            bool headed = HasArrowHead && vertices.Count >= 2 && vertices[0].DistanceTo(vertices[1]) > tolerance;

            if (headed)
            {
                // Dimscale, Dimasz and Dimldrblk, as they read them.
                double scale = Num(Value(40), 1.0);
                double size = Num(Value(41), 0.18) * (scale > 0.0 ? scale : 1.0);

                // AutoCAD 2021 draws no arrow on a first segment shorter than two arrows: with an arrow of 2.5, one of 5
                // has it, one of 4.9999 none. What a sum rounds off is allowed for, not the tolerance of a point.
                if (size > 0.0 && vertices[0].DistanceTo(vertices[1]) >= size + size - 1E-6)
                {
                    GeoVector3 away = DxfOcsTransform.Normalized(vertices[1].GetVectorTo(vertices[0]));
                    string arrowHandle = Value(341);
                    DxfBlockTableRecord arrow = arrowHandle == null ? null : BlockByHandle(arrowHandle.Trim());
                    DxfEntity head;

                    if (arrow == null)
                    {
                        GeoPoint3 back = vertices[0].Add(away.Multiply(-size));
                        GeoVector3 side = SideUnit(normal, away).Multiply(size / 6.0);
                        var solid = new DxfSolid(back.Add(side), vertices[0], back.Add(side.Negate()));
                        solid.SetNormalKeepingPlace(normal);
                        head = solid;
                    }
                    else
                    {
                        OcsAxes(normal, out GeoVector3 x, out GeoVector3 y);
                        var reference = new DxfBlockReference(vertices[0], arrow);
                        reference.SetNormalKeepingPlace(normal);
                        reference.ScaleFactors = new GeoVector3(size, size, size);
                        reference.Rotation = Math.Atan2(away.DotProduct(y), away.DotProduct(x));
                        head = reference;
                    }

                    look.GiveTo(head);
                    parts.Add(head);

                    // The line starts at the arrow's back, but under an arrowhead that is a mark across it, or none.
                    if (arrow == null || !ReachesPoint(arrow.Name))
                    {
                        vertices[0] = vertices[0].Add(away.Multiply(-size));
                    }
                }
            }

            // Words above or below the line (Dimtad not nought) the hook runs on under, its end moved to their far end, where the
            // drawing's fonts measure them, as AutoCAD 2021 explodes the leader (check F1b).
            if (
                !IsSplined
                && HasHookLine
                && vertices.Count >= 2
                && Num(Value(77), 0.0) != 0.0
                && WordsEnd(vertices, out GeoPoint3 end)
            )
            {
                vertices[vertices.Count - 1] = end;
            }

            if (IsSplined)
            {
                DxfSpline spline = ParameterSpline(vertices, tolerance, null, null, true);

                if (spline != null)
                {
                    look.GiveTo(spline);
                    parts.Add(spline);
                }

                return parts.AsReadOnly();
            }

            // One polyline on the leader's plane, a vertex on the one before it left out; off its plane, a LINE between each two.
            double thickness = GetThickness();
            DxfPolyline line = PlanePolyline(vertices, normal, tolerance);

            if (line != null)
            {
                if (!Same(thickness, 0.0))
                {
                    line.Thickness = thickness;
                }

                look.GiveTo(line);
                parts.Add(line);
                return parts.AsReadOnly();
            }

            if (OnPlane(vertices, normal, tolerance))
            {
                return parts.AsReadOnly();
            }

            for (int i = 0; i + 1 < vertices.Count; i++)
            {
                if (vertices[i].DistanceTo(vertices[i + 1]) > tolerance)
                {
                    parts.Add(PartOf(new GeoLine3(vertices[i], vertices[i + 1]), look, thickness));
                }
            }

            return parts.AsReadOnly();
        }

        /// <summary>
        /// Where the hook of a leader runs on to under its words, as AutoCAD 2021 explodes a leader of words above or below its
        /// line (check F1b): along the hook, as far as the far end of the MTEXT it points to, from where the MTEXT is held, as
        /// wide as the drawing's <see cref="DxfDatabase.FontSearchPath"/> measures it (<see cref="DxfMText.ActualWidth"/>):
        /// "ABC" of txt.shx 2.5 high held at (22, 10, 0), its hook ending at (21.375, 8.125, 0), to (28.667, 8.125, 0). False
        /// where the leader points to no MTEXT of its drawing, the fonts do not measure it, or the hook has no length.
        /// </summary>
        private bool WordsEnd(List<GeoPoint3> vertices, out GeoPoint3 end)
        {
            end = vertices[vertices.Count - 1];

            if (
                !IsResident
                || Item.File.Database?.Fonts == null
                || !(Annotation is DxfMText words)
                || !(words.MeasuredWidth is double width)
            )
            {
                return false;
            }

            GeoVector3 hook = vertices[vertices.Count - 2].GetVectorTo(end);

            if (!(hook.Length > 0.0))
            {
                return false;
            }

            hook = hook.Multiply(1.0 / hook.Length);
            end = end.Add(hook.Multiply(end.GetVectorTo(words.Location).DotProduct(hook) + width));
            return true;
        }

        /// <summary>
        /// The LWPOLYLINE a straight leader, or a straight line of a multileader, is exploded into: through its points on the
        /// plane of the normal given, a point on the one before it left out; null where fewer than two are left, or a point
        /// stands off the plane through the first, which a polyline cannot hold.
        /// </summary>
        internal static DxfPolyline PlanePolyline(List<GeoPoint3> points, GeoVector3 normal, double tolerance)
        {
            if (!OnPlane(points, normal, tolerance))
            {
                return null;
            }

            OcsAxes(normal, out GeoVector3 u, out GeoVector3 v);
            var polyline = new DxfPolyline { Normal = normal, Elevation = points[0].ToVector().DotProduct(normal) };
            GeoPoint3 last = points[0];
            int count = 0;

            for (int i = 0; i < points.Count; i++)
            {
                if (i > 0 && !(points[i].DistanceTo(last) > tolerance))
                {
                    continue;
                }

                GeoVector3 at = points[i].ToVector();
                polyline.AddVertexAt(count++, new GeoPoint2(at.DotProduct(u), at.DotProduct(v)), 0.0, 0.0, 0.0);
                last = points[i];
            }

            return count >= 2 ? polyline : null;
        }

        /// <summary>Whether every point stands on the plane of the normal given through the first, within the tolerance.</summary>
        private static bool OnPlane(List<GeoPoint3> points, GeoVector3 normal, double tolerance)
        {
            double height = points[0].ToVector().DotProduct(normal);
            return points.TrueForAll(p => Math.Abs(p.ToVector().DotProduct(normal) - height) <= tolerance);
        }

        /// <summary>
        /// The spline of a splined leader, as AutoCAD 2021 walks one and its <c>Explode</c> gives it: fitted as ezdxf's
        /// <c>virtual_entities</c> fits it (<c>fit_points_to_cad_cv</c>), of degree 3 through its vertices, a vertex on the one
        /// before it left out, by the chord, its inner knots the parameters of the inner vertices, leaving the first along the
        /// first segment and reaching the last along the last at the speed of the length of the chain, or along the directions
        /// given; its knots run over the lengths of the chords between its vertices, from 0 to their sum, not from 0 to 1.
        /// Through (0, 0, 0), (10, 10, 0) and (20, 10, 0) it runs from 0 to 24.14, its point at 12.07 the one fitted from 0 to 1
        /// has at 0.5. Null where its vertices are all one point. A multileader's splined leader line, leaving and reaching
        /// along the directions given, is given so by its <c>Explode</c>, as AutoCAD 2021 gives it. Exploded, the spline keeps
        /// its fit data too, the vertices it runs through and its directions at the ends, as AutoCAD 2021's has three fit points.
        /// </summary>
        internal static DxfSpline ParameterSpline(
            List<GeoPoint3> vertices,
            double tolerance,
            GeoVector3? leaving = null,
            GeoVector3? reaching = null,
            bool exploded = false
        )
        {
            NurbsCurve curve = FittedCurve(vertices, tolerance, leaving, reaching);

            if (curve == null)
            {
                return null;
            }

            var through = new List<GeoPoint3>(vertices.Count);

            foreach (GeoPoint3 vertex in vertices)
            {
                if (through.Count == 0 || through[through.Count - 1].DistanceTo(vertex) > tolerance)
                {
                    through.Add(vertex);
                }
            }

            double chords = 0.0;
            GeoPoint3 last = vertices[0];

            foreach (GeoPoint3 vertex in vertices)
            {
                if (last.DistanceTo(vertex) > tolerance)
                {
                    chords += last.DistanceTo(vertex);
                    last = vertex;
                }
            }

            var control = new List<GeoPoint3>(curve.Count);

            for (int i = 0; i < curve.Count; i++)
            {
                control.Add(new GeoPoint3(curve.Points[3 * i], curve.Points[3 * i + 1], curve.Points[3 * i + 2]));
            }

            var knots = new List<double>(curve.Knots.Length);

            foreach (double knot in curve.Knots)
            {
                knots.Add(knot * chords);
            }

            var spline = new DxfSpline(3, false, false, false, control, knots, null, 1E-10, 1E-10);

            if (exploded)
            {
                GeoVector3 start = DxfOcsTransform.Normalized(leaving ?? through[0].GetVectorTo(through[1]));
                GeoVector3 end = DxfOcsTransform.Normalized(
                    reaching ?? through[through.Count - 2].GetVectorTo(through[through.Count - 1])
                );
                spline.KeepFit(through, start, end);
            }

            return spline;
        }

        /// <summary>
        /// The curve fitted through the vertices of a splined leader, as <see cref="ParameterSpline"/> fits it, its knots from 0
        /// to 1, its control points and knots, for <see cref="DxfReader"/>, which reads a LEADER as it; null where the vertices
        /// are all one point.
        /// </summary>
        internal static NurbsCurve FittedCurve(
            List<GeoPoint3> vertices,
            double tolerance,
            GeoVector3? leaving = null,
            GeoVector3? reaching = null
        )
        {
            var through = new List<GeoPoint3>(vertices.Count);

            foreach (GeoPoint3 vertex in vertices)
            {
                if (through.Count == 0 || through[through.Count - 1].DistanceTo(vertex) > tolerance)
                {
                    through.Add(vertex);
                }
            }

            if (through.Count < 2)
            {
                return null;
            }

            var fit = new double[through.Count * 3];

            for (int i = 0; i < through.Count; i++)
            {
                fit[3 * i] = through[i].X;
                fit[3 * i + 1] = through[i].Y;
                fit[3 * i + 2] = through[i].Z;
            }

            GeoVector3 start = DxfOcsTransform.Normalized(leaving ?? through[0].GetVectorTo(through[1]));
            GeoVector3 end = DxfOcsTransform.Normalized(
                reaching ?? through[through.Count - 2].GetVectorTo(through[through.Count - 1])
            );
            return NurbsCurve.Interpolate(
                3,
                fit,
                3,
                new[] { start.X, start.Y, start.Z },
                new[] { end.X, end.Y, end.Z },
                true
            );
        }

        #region The vertices

        /// <summary>Gets how many vertices the leader has, as AutoCAD's <c>NumVertices</c>: its groups 10.</summary>
        public int NumVertices => Vertices().Count;

        /// <summary>Gets a vertex in the world (groups 10, 20 and 30), as AutoCAD's <c>VertexAt</c>.</summary>
        /// <param name="value">The index of the vertex, from nought.</param>
        /// <returns>The vertex.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the leader has no vertex of the index.</exception>
        public GeoPoint3 VertexAt(int value)
        {
            List<GeoPoint3> vertices = Vertices();
            Index(vertices, value, nameof(value));
            return vertices[value];
        }

        /// <summary>Gets the first vertex, where the arrow is, as AutoCAD's <c>FirstVertex</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the leader has no vertex.</exception>
        public GeoPoint3 FirstVertex => Ends(true);

        /// <summary>Gets the last vertex, by the annotation, as AutoCAD's <c>LastVertex</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the leader has no vertex.</exception>
        public GeoPoint3 LastVertex => Ends(false);

        /// <summary>
        /// Adds a vertex after the last, as AutoCAD's <c>AppendVertex</c>: written as <see cref="DxfWriter"/> writes a number,
        /// with the count of the vertices (76). Of an annotative leader the context of the scale <c>CANNOSCALE</c> names
        /// (1:1 in paper space), else the default one, is given the vertex too, and the others are left, as AutoCAD 2021's
        /// vertex methods changed the scale shown alone. A leader that lists no vertex for its hook line, one read from a DWG,
        /// loses its hook (75) where the vertex added makes the last segment lie along its horizontal direction, as AutoCAD
        /// 2021 answered <c>HasHookLine</c> false then; so do <see cref="SetVertexAt"/> and <see cref="RemoveLastVertex"/>.
        /// </summary>
        /// <param name="pointToAdd">The vertex, in the world.</param>
        /// <returns>True, as AutoCAD answers for a vertex added.</returns>
        /// <exception cref="ArgumentException">Thrown when a coordinate is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the leader is erased.</exception>
        public bool AppendVertex(GeoPoint3 pointToAdd)
        {
            Valid(pointToAdd, nameof(pointToAdd));
            List<GeoPoint3> vertices = Vertices();
            vertices.Add(pointToAdd);
            WriteVertices(vertices, -1);
            DropHookWithoutVertex(vertices);
            ChangeLeaderContext(points => points.Add(pointToAdd));
            return true;
        }

        /// <summary>
        /// Moves a vertex, as AutoCAD's <c>SetVertexAt</c>: its three groups written anew where a coordinate differs, the others
        /// kept. Of an annotative leader the context of the scale shown moves the same vertex of its own, as
        /// <see cref="AppendVertex"/> says; a context has none for the start of a hook line the record lists.
        /// </summary>
        /// <param name="index">The index of the vertex, from nought.</param>
        /// <param name="pointValue">Where it is to be, in the world.</param>
        /// <returns>True, as AutoCAD answers for a vertex moved.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the leader has no vertex of the index.</exception>
        /// <exception cref="ArgumentException">Thrown when a coordinate is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the leader is erased.</exception>
        public bool SetVertexAt(int index, GeoPoint3 pointValue)
        {
            Valid(pointValue, nameof(pointValue));
            List<GeoPoint3> vertices = Vertices();
            Index(vertices, index, nameof(index));

            if (!SamePoint(vertices[index], pointValue))
            {
                // A context has no vertex for the end of the hook line: the record's last is its last.
                bool hooked = HasHookVertex(vertices);
                int count = vertices.Count;
                vertices[index] = pointValue;
                WriteVertices(vertices, index);

                if (!hooked)
                {
                    DropHookWithoutVertex(vertices);
                }

                ChangeLeaderContext(points =>
                {
                    bool without = hooked && points.Count == count - 1;
                    int at =
                        !without || index < count - 2 ? index
                        : index == count - 1 ? count - 2
                        : -1;

                    if (at >= 0 && at < points.Count)
                    {
                        points[at] = pointValue;
                    }
                });
            }

            return true;
        }

        /// <summary>
        /// Takes the last vertex out, as AutoCAD's <c>RemoveLastVertex</c>. A leader keeps two vertices, as AutoCAD keeps one: the
        /// vertex is not taken out where fewer would be left. An annotative leader's context of the scale shown loses its last
        /// too, as <see cref="AppendVertex"/> says.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the leader has two vertices or fewer, or is erased.</exception>
        public void RemoveLastVertex()
        {
            List<GeoPoint3> vertices = Vertices();

            if (vertices.Count <= 2)
            {
                throw new InvalidOperationException(
                    "A leader keeps two vertices at least, and this one has "
                        + vertices.Count.ToString(CultureInfo.InvariantCulture)
                        + ": erase the leader instead."
                );
            }

            vertices.RemoveAt(vertices.Count - 1);
            WriteVertices(vertices, -1);
            DropHookWithoutVertex(vertices);
            GeoPoint3 end = vertices[vertices.Count - 1];
            ChangeLeaderContext(points =>
            {
                if (points.Count > 2)
                {
                    points.RemoveAt(points.Count - 1);
                }
                else if (points.Count == 2)
                {
                    points[1] = end;
                }
            });
        }

        #endregion

        #region The leader

        /// <summary>Gets or sets whether an arrow is drawn at the first vertex (group 71), as AutoCAD's <c>HasArrowHead</c>; true where the record gives none.</summary>
        /// <exception cref="InvalidOperationException">Thrown when set on a leader that is erased.</exception>
        public bool HasArrowHead
        {
            get => GetInt(71, 1) != 0;
            set => Flag(71, value, 1);
        }

        /// <summary>
        /// Gets whether a short line runs on from the last vertex to the annotation (group 75), as AutoCAD's <c>HasHookLine</c>;
        /// false where the record gives none: AutoCAD 2021 writes no 75 in its DXF of a leader without a hook line, through
        /// (0, 0), (8, 20) and (20, 20) say, and reads a record without one so.
        /// </summary>
        public bool HasHookLine => GetInt(75, 0) != 0;

        /// <summary>Gets or sets whether the leader is drawn as a spline through its vertices (group 72 of 1), as AutoCAD's <c>IsSplined</c>, rather than straight.</summary>
        /// <exception cref="InvalidOperationException">Thrown when set on a leader that is erased.</exception>
        public bool IsSplined
        {
            get => GetInt(72, 0) != 0;
            set => Flag(72, value, 0);
        }

        /// <summary>Gets the normal of the plane of the leader (groups 210, 220, 230), as AutoCAD's <c>Normal</c>: of unit length, (0, 0, 1) where the record gives none.</summary>
        public GeoVector3 Normal => GetNormal();

        /// <summary>Gets what the leader points to (group 73), as AutoCAD's <c>AnnoType</c>; <see cref="DxfAnnotationType.NoAnnotation"/> where the record gives none.</summary>
        public DxfAnnotationType AnnoType => (DxfAnnotationType)GetInt(73, 3);

        /// <summary>Gets the height of the words the leader points to (group 40) as the file writes it, as AutoCAD's <c>AnnoHeight</c>; nought where it gives none.</summary>
        public double AnnoHeight => GetDouble(40, 0.0);

        /// <summary>Gets the width of the words the leader points to (group 41) as the file writes it, as AutoCAD's <c>AnnoWidth</c>; nought where it gives none.</summary>
        public double AnnoWidth => GetDouble(41, 0.0);

        /// <summary>
        /// Gets or sets what the leader points to, as AutoCAD's <c>Annotation</c> gives its id: the MTEXT, TOLERANCE or INSERT of
        /// its handle (group 340) in the drawing; null where it points to none, or to a handle the drawing has no entity of.
        /// </summary>
        /// <value>
        /// Set, an entity of the same drawing, an MTEXT (a <see cref="DxfMText"/>), a TOLERANCE or an INSERT (a
        /// <see cref="DxfBlockReference"/>): its handle written in group 340 and what it is in group 73; null takes the handle out
        /// and makes group 73 that of no annotation. The leader is put among the reactors of the annotation (102
        /// <c>{ACAD_REACTORS</c>), and taken out of those of the one it pointed to before, as AutoCAD keeps it. A copy added to
        /// another drawing points to none, its <see cref="AnnoType"/> <see cref="DxfAnnotationType.NoAnnotation"/>, unless it is
        /// copied with its annotation by <see cref="DxfDatabase.WblockCloneObjects(System.Collections.Generic.IEnumerable{DxfEntity}, DxfBlockTableRecord)"/>, which points it to the annotation's copy.
        /// </value>
        /// <remarks>Set to null, the hook line goes (<see cref="HasHookLine"/> false, its start out of the vertices) and the size of
        /// the note (<see cref="AnnoHeight"/>, <see cref="AnnoWidth"/>) reads nought, as AutoCAD 2021 leaves them; erasing the
        /// note takes the size alone.</remarks>
        /// <exception cref="ArgumentException">Thrown when the entity set is not an MTEXT, a TOLERANCE or an INSERT, or is not of
        /// the leader's drawing.</exception>
        /// <exception cref="InvalidOperationException">Thrown when set on a leader that is erased.</exception>
        public DxfEntity Annotation
        {
            get
            {
                string handle = GetString(340)?.Trim();
                return handle == null || handle == "0" ? null : EntityByHandle(handle);
            }
            set
            {
                DxfEntity was = Annotation;

                // None is set on a leader whose note was erased too: it reads none, and keeps the handle until told.
                if (ReferenceEquals(value, was) && (value != null || GetString(340) == null))
                {
                    return;
                }

                if (value == null)
                {
                    DropHookAndNoteSize();
                    SetGroups(new KeyValuePair<int, string>(340, null), new KeyValuePair<int, string>(73, "3"));
                    React(was, false);
                    return;
                }

                int type =
                    value is DxfMText ? 0
                    : value.Item.Type == "TOLERANCE" ? 1
                    : value is DxfBlockReference ? 2
                    : -1;

                if (type < 0)
                {
                    throw new ArgumentException(
                        "A leader points to an MTEXT, a TOLERANCE or an INSERT, and was given a "
                            + value.Item.Type
                            + ".",
                        nameof(value)
                    );
                }

                if (!value.IsResident || value.IsErased || value.Item.File != Item.File)
                {
                    throw new ArgumentException(
                        "A leader points to an entity of its own drawing: the " + value.Item.Type + " is not of it.",
                        nameof(value)
                    );
                }

                SetGroups(
                    new KeyValuePair<int, string>(340, value.Handle),
                    new KeyValuePair<int, string>(73, type.ToString(CultureInfo.InvariantCulture))
                );
                React(was, false);
                React(value, true);
            }
        }

        // The note gone, its hook goes with it, the hook's start out of the vertices, and the note's size (40, 41), as AutoCAD
        // 2021 leaves a leader told to point at none.
        private void DropHookAndNoteSize()
        {
            List<GeoPoint3> vertices = Vertices();

            if (HasHookVertex(vertices))
            {
                vertices.RemoveAt(vertices.Count - 2);
                WriteVertices(vertices, -1);
            }

            if (GetInt(75, 0) != 0)
            {
                SetInt(75, 0, -1);
            }

            ForgetNoteSize();
        }

        /// <summary>The size of the note taken out (40, 41), as AutoCAD 2021 leaves a leader whose note is erased.</summary>
        internal void ForgetNoteSize() =>
            SetGroups(new KeyValuePair<int, string>(40, null), new KeyValuePair<int, string>(41, null));

        /// <summary>
        /// The handle of the annotation as the record gives it (group 340), whether the drawing has an entity of it or not; null
        /// for none. Read from the record alone, where <see cref="Annotation"/> walks the drawing's blocks for the entity.
        /// </summary>
        internal string AnnotationHandle => GetString(340)?.Trim();

        /// <summary>
        /// Takes the annotation out of the record (340, and 73 = 3) and leaves the reactors of the entity it named as they are:
        /// for a leader that entity does not list, as a copy, or one whose annotation is erased.
        /// </summary>
        internal void PointToNone() =>
            SetGroups(new KeyValuePair<int, string>(340, null), new KeyValuePair<int, string>(73, "3"));

        /// <summary>Puts the leader among the reactors of an annotation (102 <c>{ACAD_REACTORS</c>), or takes it out, as AutoCAD keeps it there; nothing for none.</summary>
        private void React(DxfEntity annotation, bool present)
        {
            if (
                annotation != null
                && IsResident
                && annotation.IsResident
                && !annotation.IsErased
                && annotation.Item.File == Item.File
            )
            {
                Item.File.SetReactor(annotation.Item, Handle, present);
            }
        }

        /// <summary>
        /// Gets or sets how far the last vertex stands off the point the annotation is placed at (groups 213, 223, 233), as
        /// AutoCAD's <c>AnnotationOffset</c>, in the world; nought where the record gives none.
        /// </summary>
        /// <exception cref="ArgumentException">Thrown when a coordinate set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when set on a leader that is erased.</exception>
        public GeoVector3 AnnotationOffset
        {
            get => GetPoint(213, new GeoPoint3(0.0, 0.0, 0.0)).ToVector();
            set => SetPoint(213, new GeoPoint3(value.X, value.Y, value.Z), new GeoPoint3(0.0, 0.0, 0.0));
        }

        /// <summary>
        /// Gets or sets the name of the dimension style the leader is drawn by (group 3), as AutoCAD's <c>DimensionStyleName</c>;
        /// <c>Standard</c> where the record gives none.
        /// </summary>
        /// <value>Set, the name of a style of the drawing's DIMSTYLE table, letters of either case the same, as the table names it.</value>
        /// <exception cref="ArgumentNullException">Thrown when the name set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the drawing has no dimension style of the name.</exception>
        /// <exception cref="InvalidOperationException">Thrown when set on a leader that is erased.</exception>
        public string DimensionStyleName
        {
            get
            {
                string name = DxfReader.NameOf(GetString(3) ?? string.Empty);
                return name.Length == 0 ? "Standard" : name;
            }
            set
            {
                if (value == null)
                {
                    throw new ArgumentNullException(nameof(value));
                }

                if (string.Equals(value, DimensionStyleName, StringComparison.Ordinal))
                {
                    return;
                }

                string name = value.Trim();
                DxfItem style = Style(name);

                if (style == null && IsResident)
                {
                    DxfDatabase database = NamingDrawing()?.Database;
                    style = database != null && database.Resolved(database.DimStyleTable, name) ? Style(name) : null;
                }

                if (style == null && IsResident)
                {
                    throw new ArgumentException(
                        "The drawing has no dimension style named " + name + ".",
                        nameof(value)
                    );
                }

                SetString(3, style == null ? name : DxfReader.NameOf(style.File.ValueOf(style, 2) ?? name));
            }
        }

        /// <summary>
        /// Gets or sets the dimension style the leader is drawn by, as AutoCAD's <c>DimensionStyle</c> gives its id: by its name,
        /// as <see cref="DimensionStyleName"/> reads and writes it.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when the name set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the drawing has no dimension style of the name.</exception>
        /// <exception cref="InvalidOperationException">Thrown when set on a leader that is erased.</exception>
        public string DimensionStyle
        {
            get => DimensionStyleName;
            set => DimensionStyleName = value;
        }

        #endregion

        #region The overrides of the dimension style

        /// <summary>Gets or sets the size of the arrow (DIMASZ, 41), as AutoCAD's <c>Dimasz</c>: the leader's override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the size set is not a finite number of nought or more.</exception>
        /// <exception cref="InvalidOperationException">Thrown when set on a leader that is erased.</exception>
        public double Dimasz
        {
            get => OverrideReal(41, 0.18);
            set => SetReal("Dimasz", 41, value);
        }

        /// <summary>Gets or sets the gap between the leader's hook and its words (DIMGAP, 147), as AutoCAD's <c>Dimgap</c>: the override, else the style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the gap set is not finite.</exception>
        /// <exception cref="InvalidOperationException">Thrown when set on a leader that is erased.</exception>
        public double Dimgap
        {
            get => OverrideReal(147, 0.09);
            set => SetReal("Dimgap", 147, value);
        }

        /// <summary>Gets or sets the scale of the sizes of the style (DIMSCALE, 40), as AutoCAD's <c>Dimscale</c>: the override, else the style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the scale set is not a finite number of nought or more.</exception>
        /// <exception cref="InvalidOperationException">Thrown when set on a leader that is erased.</exception>
        public double Dimscale
        {
            get => OverrideReal(40, 1.0);
            set => SetReal("Dimscale", 40, value);
        }

        /// <summary>Gets or sets the height of the words (DIMTXT, 140), as AutoCAD's <c>Dimtxt</c>: the override, else the style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the height set is not a finite number above nought.</exception>
        /// <exception cref="InvalidOperationException">Thrown when set on a leader that is erased.</exception>
        public double Dimtxt
        {
            get => OverrideReal(140, 0.18);
            set => SetReal("Dimtxt", 140, value);
        }

        /// <summary>Gets or sets where the words stand against the hook (DIMTAD, 77), as AutoCAD's <c>Dimtad</c>: 0 centred, 1 above; the override, else the style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not from 0 to 4.</exception>
        /// <exception cref="InvalidOperationException">Thrown when set on a leader that is erased.</exception>
        public int Dimtad
        {
            get => OverrideInteger(77, 0);
            set
            {
                DxfDatabase.CheckEntityDimRange(DxfDimVariable.Named("Dimtad"), value, nameof(value));
                SetOverrideInteger(77, value);
            }
        }

        /// <summary>Gets or sets whether the arrows are blocks of their own (DIMSAH, 173), as AutoCAD's <c>Dimsah</c>: the override, else the style's.</summary>
        /// <exception cref="InvalidOperationException">Thrown when set on a leader that is erased.</exception>
        public bool Dimsah
        {
            get => OverrideInteger(173, 0) != 0;
            set => SetOverrideInteger(173, value ? 1 : 0);
        }

        /// <summary>Gets or sets the lineweight of the leader (DIMLWD, 371), as AutoCAD's <c>Dimlwd</c>: the override, else the style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the lineweight set is not a defined <see cref="DxfLineWeight"/> value.</exception>
        /// <exception cref="InvalidOperationException">Thrown when set on a leader that is erased.</exception>
        public DxfLineWeight Dimlwd
        {
            get => (DxfLineWeight)OverrideInteger(371, -2);
            set
            {
                if (!Enum.IsDefined(typeof(DxfLineWeight), value))
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        "DIMLWD has to be one of AutoCAD's lineweights."
                    );
                }

                SetOverrideInteger(371, (int)value);
            }
        }

        /// <summary>
        /// Gets or sets the colour of the leader (DIMCLRD, 176), as AutoCAD's <c>Dimclrd</c>: a colour of the index, BYBLOCK or
        /// BYLAYER; the override, else the style's.
        /// </summary>
        /// <value>Set, BYLAYER, BYBLOCK or a colour of the index, written as its index; a true colour, which the variable does not hold, is refused.</value>
        /// <exception cref="ArgumentNullException">Thrown when the colour set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the colour set is not BYLAYER, BYBLOCK or one of the index.</exception>
        /// <exception cref="InvalidOperationException">Thrown when set on a leader that is erased.</exception>
        public DxfColor Dimclrd
        {
            get => DxfColor.OfIndex(OverrideInteger(176, 0));
            set
            {
                if (value == null)
                {
                    throw new ArgumentNullException(nameof(value));
                }

                if (!value.IsByAci && !value.IsByBlock && !value.IsByLayer)
                {
                    throw new ArgumentException(
                        "DIMCLRD holds a colour of AutoCAD's index, BYBLOCK or BYLAYER: " + value + " is none of them.",
                        nameof(value)
                    );
                }

                SetOverrideInteger(176, value.ColorIndex);
            }
        }

        /// <summary>
        /// Gets or sets the block drawn as the arrow (DIMLDRBLK, 341), as AutoCAD's <c>Dimldrblk</c> gives its id: the block of the
        /// override's handle (1005), else of the style's; null for AutoCAD's closed filled arrow, which needs no block.
        /// </summary>
        /// <value>Set, a block of the leader's drawing, its handle written as the override; null takes the override out, the arrow
        /// then the style's, which has to be the closed filled one.</value>
        /// <exception cref="ArgumentException">Thrown when the block set is not of the leader's drawing.</exception>
        /// <exception cref="InvalidOperationException">Thrown when null is set on a leader whose style has a block of its own, or
        /// the leader is erased or in no drawing.</exception>
        public DxfBlockTableRecord Dimldrblk
        {
            get
            {
                List<DxfTypedValue> pair = Override(341);
                string handle = pair != null ? pair[1].Value : StyleValue(341);
                return handle == null ? null : BlockByHandle(handle.Trim());
            }
            set
            {
                if (ReferenceEquals(value, Dimldrblk))
                {
                    return;
                }

                if (value == null)
                {
                    string own = StyleValue(341);

                    if (own != null && BlockByHandle(own.Trim()) != null)
                    {
                        throw new InvalidOperationException(
                            "The leader's dimension style draws its arrow by a block: the closed filled arrow is set on the style."
                        );
                    }

                    WriteOverride(341, null);
                    return;
                }

                if (
                    !IsResident
                    || value.Handle == null
                    || Database()?.BlockTable == null
                    || BlockByHandle(value.Handle) != value
                )
                {
                    throw new ArgumentException("The arrow of a leader is a block of its own drawing.", nameof(value));
                }

                WriteOverride(341, new DxfTypedValue(1005, value.Handle));
            }
        }

        /// <summary>
        /// Writes an override of a variable of the dimension style whether or not it is the style's own, last of those the
        /// leader has (one it had taken out first), as AutoCAD 2021's QLEADER writes DIMGAP and DIMTAD on every leader it makes:
        /// <c>1070 147, 1040 0.09</c> with DIMGAP 0.09 in the style too.
        /// </summary>
        /// <param name="code">The group code of the variable in a DIMSTYLE: 147 for DIMGAP, 77 for DIMTAD.</param>
        /// <param name="value">The value; written as a whole number (1070) where <paramref name="whole"/> is true, else as a real (1040).</param>
        /// <param name="whole">Whether the variable is a whole number.</param>
        internal void WriteOverride(int code, double value, bool whole)
        {
            WriteOverride(code, null);
            WriteOverride(
                code,
                whole
                    ? new DxfTypedValue(1070, ((int)value).ToString(CultureInfo.InvariantCulture))
                    : new DxfTypedValue(1040, Real(value))
            );
        }

        /// <summary>
        /// Writes what AutoCAD 2021's LEADER and QLEADER write of a leader they make that no public member sets: whether a hook
        /// runs on to the words (75), its group 74 (1 where the words stand to the left of the last vertex, and on a leader of no
        /// annotation, as AutoCAD 2021 writes it), the height and width of the words (40 and 41, as their MTEXT measures them;
        /// nought for none) and the horizontal direction (211): the X axis of the UCS for a leader to words, a frame or a block
        /// made in a UCS other than the world's, else the world's X.
        /// </summary>
        /// <param name="hook">Whether a hook runs on to the words.</param>
        /// <param name="flag74">AutoCAD's group 74.</param>
        /// <param name="height">The height of the words.</param>
        /// <param name="width">The width of the words.</param>
        /// <param name="horizontal">The horizontal direction, of unit length.</param>
        internal void SetMade(bool hook, bool flag74, double height, double width, GeoVector3 horizontal)
        {
            SetInt(74, flag74 ? 1 : 0, -1);
            SetInt(75, hook ? 1 : 0, -1);
            SetDouble(40, height, double.NaN);
            SetDouble(41, width, double.NaN);
            SetPoint(211, new GeoPoint3(horizontal.X, horizontal.Y, horizontal.Z), new GeoPoint3(0.0, 0.0, 0.0));
        }

        #endregion

        #region The curve

        /// <summary>
        /// Gets the curve of a straight leader as the library's chain, as <see cref="DxfEntity.GetGeometry"/> gives it, to the
        /// bit: the <see cref="GeoPolyline3"/> through its vertices in the world, a vertex within the point tolerance of the one
        /// kept before it left out. The leader through (0, 0, 0), (10, 10, 0) and (20, 10, 0) is that chain of two segments. A
        /// splined leader is refused: <see cref="ToGeoSpline3"/> gives it.
        /// </summary>
        /// <returns>The chain, in world coordinates.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the leader is splined, has fewer than two vertices apart, a
        /// number of its record is not finite, or it is erased.</exception>
        public GeoPolyline3 ToGeoPolyline3() =>
            ShapeAs<GeoPolyline3>(nameof(ToGeoPolyline3), false, Tolerance.Default, kind: OtherKind);

        /// <summary>
        /// Gets the curve of a straight leader as a chain of the plane, as <see cref="DxfReader"/> reads it with
        /// <see cref="DxfReadOptions.PlanAs2D"/> within the default tolerance: the leader above is the <see cref="GeoPolyline2"/>
        /// (0, 0), (10, 10), (20, 10). One with a vertex at a height does not lie on the floor, and is refused; so is a splined
        /// one, which <see cref="ToGeoSpline2()"/> gives.
        /// </summary>
        /// <returns>The chain in the plane.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the leader does not lie on the floor, is splined, has fewer than
        /// two vertices apart, a number of its record is not finite, or it is erased.</exception>
        public GeoPolyline2 ToGeoPolyline2() => ToGeoPolyline2(Tolerance.Default);

        /// <summary>
        /// Gets the curve of a straight leader as a chain of the plane, as <see cref="ToGeoPolyline2()"/> does, within a
        /// tolerance, which says which vertices are one.
        /// </summary>
        /// <param name="tolerance">The tolerance, as <see cref="DxfReadOptions.Tolerance"/> reads it.</param>
        /// <returns>The chain in the plane.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the leader does not lie on the floor, is splined, has fewer than
        /// two vertices apart within the point tolerance, a number of its record is not finite, or it is erased.</exception>
        public GeoPolyline2 ToGeoPolyline2(Tolerance tolerance) =>
            ShapeAs<GeoPolyline2>(nameof(ToGeoPolyline2), true, tolerance, kind: OtherKind);

        /// <summary>
        /// Gets the curve of a splined leader as the library's spline, as <see cref="DxfEntity.GetGeometry"/> gives it, to the
        /// bit: the cubic <see cref="Explode"/> fits through its vertices, leaving along its first segment and reaching along its
        /// last, its parameter from 0 to 1; through (0, 0, 0), (10, 10, 0) and (20, 10, 0) it rises to y = 10.43. A straight
        /// leader is refused: <see cref="ToGeoPolyline3"/> gives it.
        /// </summary>
        /// <returns>The spline, in world coordinates.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the leader is straight, has fewer than two vertices apart, a
        /// number of its record is not finite, or it is erased.</exception>
        public GeoSpline3 ToGeoSpline3() =>
            ShapeAs<GeoSpline3>(nameof(ToGeoSpline3), false, Tolerance.Default, kind: OtherKind);

        /// <summary>
        /// Gets the curve of a splined leader as a spline of the plane, as <see cref="DxfReader"/> reads it with
        /// <see cref="DxfReadOptions.PlanAs2D"/> within the default tolerance. One with a control point at a height does not lie
        /// on the floor, and is refused; so is a straight one, which <see cref="ToGeoPolyline2()"/> gives.
        /// </summary>
        /// <returns>The spline in the plane.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the leader does not lie on the floor, is straight, has fewer
        /// than two vertices apart, a number of its record is not finite, or it is erased.</exception>
        public GeoSpline2 ToGeoSpline2() => ToGeoSpline2(Tolerance.Default);

        /// <summary>
        /// Gets the curve of a splined leader as a spline of the plane, as <see cref="ToGeoSpline2()"/> does, within a tolerance,
        /// which says which vertices are one.
        /// </summary>
        /// <param name="tolerance">The tolerance, as <see cref="DxfReadOptions.Tolerance"/> reads it.</param>
        /// <returns>The spline in the plane.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the leader does not lie on the floor, is straight, has fewer
        /// than two vertices apart within the point tolerance, a number of its record is not finite, or it is erased.</exception>
        public GeoSpline2 ToGeoSpline2(Tolerance tolerance) =>
            ShapeAs<GeoSpline2>(nameof(ToGeoSpline2), true, tolerance, kind: OtherKind);

        /// <summary>Why the curve read is not of the kind asked: a splined leader is a spline, a straight one a chain.</summary>
        private string OtherKind(object shape) =>
            shape is GeoSpline3 || shape is GeoSpline2
                ? TypeAndHandle
                    + " is splined: "
                    + (shape is GeoSpline2 ? "ToGeoSpline2" : "ToGeoSpline3")
                    + " gives its curve."
                : TypeAndHandle
                    + " is straight: "
                    + (shape is GeoPolyline2 ? "ToGeoPolyline2" : "ToGeoPolyline3")
                    + " gives its curve.";

        /// <summary>
        /// Gets the parameter at the last vertex, as AutoCAD's: the count of the segments of a straight leader; of a splined one
        /// the sum of the lengths of the chords between its vertices, as AutoCAD 2021 runs it, the spline fitted through its
        /// vertices walked over that length: 24.14 through (0, 0, 0), (10, 10, 0) and (20, 10, 0).
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the leader has no vertex, or is splined and its vertices are
        /// all one point.</exception>
        public override double EndParam => Splined()?.EndParam ?? Chain().EndParam;

        /// <summary>Gets the first vertex, as AutoCAD's <c>StartPoint</c> of a leader.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the leader has no vertex.</exception>
        public override GeoPoint3 StartPoint => FirstVertex;

        /// <summary>Gets the last vertex, as AutoCAD's <c>EndPoint</c> of a leader.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the leader has no vertex.</exception>
        public override GeoPoint3 EndPoint => LastVertex;

        /// <summary>Gets false: a leader does not close, as AutoCAD's does not.</summary>
        public override bool Closed => false;

        /// <summary>
        /// Gets the point at a parameter, as AutoCAD's <c>GetPointAtParameter</c>: of a straight leader the index of a vertex plus
        /// how far along the segment it leaves; of a splined one the parameter of the spline fitted through its vertices, run
        /// from 0 to <see cref="EndParam"/>, as each of these members of a splined leader walks that spline.
        /// </summary>
        /// <param name="value">The parameter, from nought to <see cref="EndParam"/>.</param>
        /// <returns>The point, in the world.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the parameter is past either end.</exception>
        public override GeoPoint3 GetPointAtParameter(double value)
        {
            DxfSpline spline = Splined();

            if (spline != null)
            {
                return spline.GetPointAtParameter(value);
            }

            DxfBulgeChain chain = Chain();
            Within(value, chain.EndParam, nameof(value));
            return chain.PointAt(value);
        }

        /// <summary>Gets the parameter at a point of the leader, as AutoCAD's <c>GetParameterAtPoint</c>.</summary>
        /// <param name="point">The point, within the point tolerance of the leader.</param>
        /// <returns>The parameter: the first segment's where two meet at the point.</returns>
        /// <exception cref="ArgumentException">Thrown when the point is not on the leader.</exception>
        public override double GetParameterAtPoint(GeoPoint3 point) =>
            Splined()?.GetParameterAtPoint(point) ?? ParameterOn(Chain(), point);

        /// <summary>Gets the distance along the leader from its first vertex to a parameter, as AutoCAD's <c>GetDistanceAtParameter</c>.</summary>
        /// <param name="value">The parameter, from nought to <see cref="EndParam"/>.</param>
        /// <returns>The distance.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the parameter is past either end.</exception>
        public override double GetDistanceAtParameter(double value)
        {
            DxfSpline spline = Splined();

            if (spline != null)
            {
                return spline.GetDistanceAtParameter(value);
            }

            DxfBulgeChain chain = Chain();
            Within(value, chain.EndParam, nameof(value));
            return chain.DistanceAt(value);
        }

        /// <summary>Gets the parameter at a distance along the leader from its first vertex, as AutoCAD's <c>GetParameterAtDistance</c>.</summary>
        /// <param name="dist">The distance, from nought to the leader's length.</param>
        /// <returns>The parameter.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the distance is past either end.</exception>
        public override double GetParameterAtDistance(double dist)
        {
            DxfSpline spline = Splined();

            if (spline != null)
            {
                return spline.GetParameterAtDistance(dist);
            }

            DxfBulgeChain chain = Chain();
            Within(dist, chain.Length, nameof(dist));
            return chain.ParameterAt(dist);
        }

        /// <summary>Gets the distance along the leader from its first vertex to a point of it, as AutoCAD's <c>GetDistAtPoint</c>.</summary>
        /// <param name="point">The point, within the point tolerance of the leader.</param>
        /// <returns>The distance.</returns>
        /// <exception cref="ArgumentException">Thrown when the point is not on the leader.</exception>
        public override double GetDistAtPoint(GeoPoint3 point)
        {
            DxfSpline spline = Splined();

            if (spline != null)
            {
                return spline.GetDistAtPoint(point);
            }

            DxfBulgeChain chain = Chain();
            return chain.DistanceAt(ParameterOn(chain, point));
        }

        /// <summary>Gets the point at a distance along the leader from its first vertex, as AutoCAD's <c>GetPointAtDist</c>.</summary>
        /// <param name="value">The distance, from nought to the leader's length.</param>
        /// <returns>The point, in the world.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the distance is past either end.</exception>
        public override GeoPoint3 GetPointAtDist(double value)
        {
            DxfSpline spline = Splined();

            if (spline != null)
            {
                return spline.GetPointAtDist(value);
            }

            DxfBulgeChain chain = Chain();
            Within(value, chain.Length, nameof(value));
            return chain.PointAt(chain.ParameterAt(value));
        }

        /// <summary>Gets the point of the leader nearest a point, as AutoCAD's <c>GetClosestPointTo</c>: the first segment's where two are as near.</summary>
        /// <param name="givenPoint">The point.</param>
        /// <param name="extend">Not read: the leader is taken as it is.</param>
        /// <returns>The nearest point, in the world.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the leader has no vertex.</exception>
        public override GeoPoint3 GetClosestPointTo(GeoPoint3 givenPoint, bool extend)
        {
            DxfSpline spline = Splined();

            if (spline != null)
            {
                return spline.GetClosestPointTo(givenPoint, false);
            }

            Chain().ClosestParameter(givenPoint, out GeoPoint3 closest);
            return closest;
        }

        /// <summary>
        /// Gets the derivative of the point by the parameter, as AutoCAD's <c>GetFirstDerivative</c>: on a segment of a straight
        /// leader the vector from its start to its end; of a splined one the spline's.
        /// </summary>
        /// <param name="value">The parameter, from nought to <see cref="EndParam"/>.</param>
        /// <returns>The derivative, in the world.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the parameter is past either end.</exception>
        public override GeoVector3 GetFirstDerivative(double value)
        {
            DxfSpline spline = Splined();

            if (spline != null)
            {
                return spline.GetFirstDerivative(value);
            }

            DxfBulgeChain chain = Chain();
            Within(value, chain.EndParam, nameof(value));
            return chain.FirstDerivative(value);
        }

        /// <summary>
        /// Gets the second derivative of the point by the parameter, as AutoCAD's <c>GetSecondDerivative</c>: nought on the
        /// segments of a straight leader; of a splined one the spline's.
        /// </summary>
        /// <param name="value">The parameter, from nought to <see cref="EndParam"/>.</param>
        /// <returns>The second derivative, in the world.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the parameter is past either end.</exception>
        public override GeoVector3 GetSecondDerivative(double value)
        {
            DxfSpline spline = Splined();

            if (spline != null)
            {
                return spline.GetSecondDerivative(value);
            }

            DxfBulgeChain chain = Chain();
            Within(value, chain.EndParam, nameof(value));
            return chain.SecondDerivative(value);
        }

        /// <summary>
        /// Gets the spline that is exactly the leader, as AutoCAD's <c>Spline</c>: of a straight leader, of degree 1 through its
        /// vertices, a knot at each step of its parameter; of a splined one, the spline fitted through its vertices, which
        /// <see cref="Explode"/> gives where the leader has no arrow, of degree 3, its knots from 0 to <see cref="EndParam"/>,
        /// the sum of the lengths of its chords. A new
        /// <see cref="DxfSpline"/> in no file, on layer 0 with no look of its own.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the leader has fewer than two vertices, or is splined and its
        /// vertices are all one point.</exception>
        public override DxfSpline Spline
        {
            get
            {
                List<GeoPoint3> vertices = Vertices();

                // A new one, as it was: the spline kept for the curve's members is not handed out.
                if (Splined() != null)
                {
                    return ParameterSpline(vertices, Tolerance.Default.EqualPoint);
                }

                if (vertices.Count < 2)
                {
                    throw new InvalidOperationException("A leader of fewer than two vertices has no spline.");
                }

                var knots = new List<double> { 0.0 };

                for (int i = 0; i < vertices.Count; i++)
                {
                    knots.Add(i);
                }

                knots.Add(vertices.Count - 1);
                return new DxfSpline(1, false, false, false, vertices, knots, null, 1E-10, 1E-10);
            }
        }

        /// <summary>
        /// Moves, turns, scales or mirrors the leader, as AutoCAD's <c>TransformBy</c>, as ezdxf carries one: each vertex moved,
        /// the normal carried as the plane's axes are, under a mirror the image of the old one as AutoCAD 2021 takes it (a leader across
        /// x = 40 keeps (0, 0, 1), across z = 0 takes (0, 0, -1)), the direction of the hook turned; and, past ezdxf, the offsets of the last
        /// vertex from the annotation (212 and 213) turned and scaled as AutoCAD turns them. The annotation is an entity of its
        /// own, moved by its own <see cref="DxfEntity.TransformBy"/>.
        /// </summary>
        /// <param name="transform">The transformation.</param>
        /// <exception cref="ArgumentException">Thrown when it takes the plane of the leader to no plane.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the leader is erased.</exception>
        private protected override void TransformEntity(GeoTransform3 transform)
        {
            if (DxfOcsTransform.IsIdentity(transform))
            {
                return;
            }

            List<GeoPoint3> vertices = Vertices();

            for (int i = 0; i < vertices.Count; i++)
            {
                vertices[i] = transform.Transform(vertices[i]);
            }

            var head = new List<KeyValuePair<int, string>>();
            head.AddRange(NormalGroups(DxfOcsTransform.OfImage(GetNormal(), transform).NewExtrusion));

            foreach (int code in new[] { 211, 212, 213 })
            {
                // The direction of the hook is (1, 0, 0) where the record gives none, and is turned as ezdxf turns it; the offsets only where it has them.
                if (
                    code == 211
                    || GetString(code) != null
                    || GetString(code + 10) != null
                    || GetString(code + 20) != null
                )
                {
                    var fallback = new GeoPoint3(code == 211 ? 1.0 : 0.0, 0.0, 0.0);
                    GeoPoint3 v = GetPoint(code, fallback);
                    GeoVector3 turned = transform.Transform(new GeoVector3(v.X, v.Y, v.Z));
                    head.AddRange(PointGroups(code, new GeoPoint3(turned.X, turned.Y, turned.Z), fallback));
                }
            }

            WriteVertices(vertices, -1, head.ToArray());

            if (Item.CopiedContexts != null || Item.File.OpensWithExtensionDictionary(Item))
            {
                TransformLeaderContexts(transform);
            }
        }

        #endregion

        #region The record

        /// <summary>
        /// What gives the record of a LEADER, once it is out of annotation, what AutoCAD 2021 keeps of the context given: at a
        /// scale other than the default's its vertices, direction (211), offsets (212, 213) and side of the hook line (74), and
        /// its DIMSCALE made the drawing units of one unit of the paper at the scale, its sizes kept. A context lists no
        /// vertex for the start of a hook line: that vertex goes as the last one does. The context is read now.
        /// </summary>
        internal Action KeptOfContext(DxfItem context, bool isDefault, double ratio)
        {
            var points = new List<double[]>();
            var others = new List<KeyValuePair<int, double>>();
            string marker = null;

            foreach (DxfTypedValue group in context.File.ObjectGroupsOf(context))
            {
                int code = group.TypeCode;

                if (code == 100)
                {
                    marker = group.Value.Trim();
                }

                // The groups of the leader come after the scale's subclass and its 340.
                if (isDefault || marker != ScaleContextMarker || !Numbers.TryRead(group.Value, out double value))
                {
                    continue;
                }

                if (code == 10)
                {
                    points.Add(new[] { value, 0.0, 0.0 });
                }
                else if ((code == 20 || code == 30) && points.Count > 0)
                {
                    points[points.Count - 1][code / 10 - 1] = value;
                }
                else if (code >= 11 && code <= 33 && code % 10 >= 1 && code % 10 <= 3)
                {
                    others.Add(new KeyValuePair<int, double>(200 + code, value));
                }
                else if (code == 290)
                {
                    others.Add(new KeyValuePair<int, double>(74, value));
                }
            }

            return () =>
            {
                List<GeoPoint3> vertices = Vertices();
                bool hooked = HasHookVertex(vertices) && points.Count == vertices.Count - 1;

                if (points.Count >= 2 && (hooked || points.Count == vertices.Count))
                {
                    GeoVector3 moved = vertices[vertices.Count - 1].GetVectorTo(Point(points[points.Count - 1]));

                    for (int i = 0; i < points.Count; i++)
                    {
                        int at = hooked && i == points.Count - 1 ? i + 1 : i;
                        vertices[at] = Point(points[i]);
                    }

                    if (hooked)
                    {
                        GeoPoint3 start = vertices[vertices.Count - 2];
                        vertices[vertices.Count - 2] = new GeoPoint3(
                            start.X + moved.X,
                            start.Y + moved.Y,
                            start.Z + moved.Z
                        );
                    }

                    WriteVertices(vertices, -1);
                }

                foreach (KeyValuePair<int, double> other in others)
                {
                    SetRecord(other.Key, other.Value);
                }

                Dimscale = 1.0 / ratio;
            };

            GeoPoint3 Point(double[] at) => new GeoPoint3(at[0], at[1], at[2]);
        }

        /// <summary>The vertices, in the world.</summary>
        private List<GeoPoint3> Vertices() => Vertices(out _);

        /// <summary>
        /// Whether the last segment of a leader of three vertices or more is its hook line: within 15 degrees of the horizontal
        /// direction, off which AutoCAD 2021 adds a hook only where the segment before stands further.
        /// </summary>
        internal static bool EndsInHook(IReadOnlyList<GeoPoint3> vertices, GeoVector3 horizontal)
        {
            if (vertices.Count < 3)
            {
                return false;
            }

            GeoVector3 last = vertices[vertices.Count - 2].GetVectorTo(vertices[vertices.Count - 1]);
            double lengths = last.Length * horizontal.Length;
            return lengths > 0.0 && Math.Abs(last.DotProduct(horizontal)) >= 0.9659258262890683 * lengths;
        }

        // A leader that lists no vertex for a hook line (one read from a DWG), its last segment made to lie as one, has no
        // hook, as AutoCAD 2021 answered HasHookLine false then: kept, the vertex before would be taken for the hook's and left
        // out of a context and a DWG.
        private void DropHookWithoutVertex(IReadOnlyList<GeoPoint3> vertices)
        {
            if (HasHookVertex(vertices))
            {
                SetInt(75, 0, -1);
            }
        }

        // Whether the record lists the end of its hook line among the vertices, as a DXF does.
        private bool HasHookVertex(IReadOnlyList<GeoPoint3> vertices) =>
            GetInt(75, 0) == 1 && EndsInHook(vertices, GetPoint(211, new GeoPoint3(1.0, 0.0, 0.0)).ToVector());

        /// <summary>The vertices, in the world, and in the same pass the colour for DIMCLRD BYBLOCK (77), -1 where there is none.</summary>
        private List<GeoPoint3> Vertices(out int blockColour)
        {
            var vertices = new List<GeoPoint3>();
            double[] point = null;
            blockColour = -1;
            bool coloured = false;

            foreach (DxfTypedValue group in GetOwnGroups(0))
            {
                switch (group.TypeCode)
                {
                    case 77:
                        // The first, as GetInt reads it.
                        blockColour = coloured ? blockColour : Whole(group.Value, -1);
                        coloured = true;
                        continue;
                    case 10:
                        point = new[] { Num(group.Value, 0.0), 0.0, 0.0 };
                        vertices.Add(default(GeoPoint3));
                        break;
                    case 20:
                    case 30:
                        if (point == null)
                        {
                            continue;
                        }

                        point[group.TypeCode / 10 - 1] = Num(group.Value, 0.0);
                        break;
                    default:
                        continue;
                }

                vertices[vertices.Count - 1] = new GeoPoint3(point[0], point[1], point[2]);
            }

            return vertices;
        }

        /// <summary>
        /// Writes the vertices and their count in one writing, with other groups of the head: the vertex of an index alone where
        /// only it changes, the run of every vertex otherwise.
        /// </summary>
        private void WriteVertices(List<GeoPoint3> vertices, int changed, params KeyValuePair<int, string>[] head)
        {
            var run = new List<KeyValuePair<int, string>>();
            List<KeyValuePair<int, string>> read = VertexGroups();
            int index = -1;
            List<KeyValuePair<int, string>> current = null;
            var old = new List<List<KeyValuePair<int, string>>>();

            foreach (KeyValuePair<int, string> group in read)
            {
                if (group.Key == 10)
                {
                    current = new List<KeyValuePair<int, string>>();
                    old.Add(current);
                    index++;
                }

                current?.Add(group);
            }

            for (int i = 0; i < vertices.Count; i++)
            {
                GeoPoint3 now = vertices[i];

                // A vertex as it was, to the bit, keeps the text of its groups.
                if (i < old.Count && (changed < 0 || i != changed) && SamePoint(Point(old[i]), now))
                {
                    run.AddRange(old[i]);
                    continue;
                }

                run.Add(G(10, now.X));
                run.Add(G(20, now.Y));
                run.Add(G(30, now.Z));
            }

            KeyValuePair<int, string>[] count =
                vertices.Count == GetInt(76, -1) ? new KeyValuePair<int, string>[0] : new[] { G(76, vertices.Count) };
            KeyValuePair<int, string>[] groups = Join(head, count);

            if (groups.Length > 0)
            {
                SetGroups(groups);
            }

            ReplaceGroups(0, VertexCodes, run.ToArray());
        }

        /// <summary>The groups 10, 20 and 30 of the own part, in their order.</summary>
        private List<KeyValuePair<int, string>> VertexGroups()
        {
            var groups = new List<KeyValuePair<int, string>>();

            foreach (DxfTypedValue group in GetOwnGroups(0))
            {
                if (group.TypeCode == 10 || group.TypeCode == 20 || group.TypeCode == 30)
                {
                    groups.Add(new KeyValuePair<int, string>(group.TypeCode, group.Value));
                }
            }

            return groups;
        }

        private static GeoPoint3 Point(List<KeyValuePair<int, string>> vertex) =>
            new GeoPoint3(Num(Text(vertex, 10), 0.0), Num(Text(vertex, 20), 0.0), Num(Text(vertex, 30), 0.0));

        private static bool SamePoint(GeoPoint3 a, GeoPoint3 b) => Same(a.X, b.X) && Same(a.Y, b.Y) && Same(a.Z, b.Z);

        private GeoPoint3 Ends(bool first)
        {
            List<GeoPoint3> vertices = Vertices();

            if (vertices.Count == 0)
            {
                throw new InvalidOperationException("The leader has no vertex.");
            }

            return first ? vertices[0] : vertices[vertices.Count - 1];
        }

        private static void Index(List<GeoPoint3> vertices, int index, string parameter)
        {
            if (index < 0 || index >= vertices.Count)
            {
                throw new ArgumentOutOfRangeException(
                    parameter,
                    index,
                    "The leader has "
                        + vertices.Count.ToString(CultureInfo.InvariantCulture)
                        + " vertices, from nought."
                );
            }
        }

        private static void Valid(GeoPoint3 point, string parameter)
        {
            if (!point.IsValid)
            {
                throw new ArgumentException("A vertex has to be of finite numbers: " + point + " is not.", parameter);
            }
        }

        private void Flag(int code, bool value, int fallback)
        {
            if (value != (GetInt(code, fallback) != 0))
            {
                SetString(code, value ? "1" : "0");
            }
        }

        /// <summary>
        /// The spline a splined leader is, fitted through its vertices (<see cref="ParameterSpline"/>), which its curve's members
        /// walk; null for a straight leader. Kept between questions (<see cref="Read"/>), so not to be changed or handed out.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the leader is splined and has no vertex, or its vertices are
        /// all one point.</exception>
        private DxfSpline Splined()
        {
            Reading read = Read();

            if (!read.IsSplined)
            {
                return null;
            }

            if (read.Spline == null)
            {
                throw new InvalidOperationException(
                    read.Count == 0
                        ? "The leader has no vertex: it is no curve to walk."
                        : "The vertices of the splined leader are all one point: no spline runs through them."
                );
            }

            return read.Spline;
        }

        // The leader as it was last read for its curve, kept until the records of its file next change, as the index of
        // DxfDatabase.GetObject is kept: a splined leader of 4 000 vertices was fitted anew at each point asked for.
        private Reading _read;

        /// <summary>The leader's curve as its record has it now: the one read last where its file has not changed since.</summary>
        private Reading Read()
        {
            DxfItem item = Item;
            int edits = item.File.EditCount;
            Reading read = Volatile.Read(ref _read);

            if (read != null && ReferenceEquals(read.Item, item) && read.Edits == edits)
            {
                return read;
            }

            List<GeoPoint3> vertices = Vertices();
            bool splined = IsSplined;
            DxfSpline spline = splined ? ParameterSpline(vertices, Tolerance.Default.EqualPoint) : null;

            // The spline is in the file of the entities in no file, which every entity made anywhere changes: kept for good.
            spline?.KeepUnchanged();

            read = new Reading(item, edits, splined, vertices.Count, spline);
            Volatile.Write(ref _read, read);
            return read;
        }

        /// <summary>What <see cref="Read"/> keeps of the leader: whether it is splined, how many vertices it has, and its spline.</summary>
        private sealed class Reading
        {
            internal Reading(DxfItem item, int edits, bool splined, int count, DxfSpline spline)
            {
                Item = item;
                Edits = edits;
                IsSplined = splined;
                Count = count;
                Spline = spline;
            }

            internal DxfItem Item { get; }

            internal int Edits { get; }

            internal bool IsSplined { get; }

            internal int Count { get; }

            internal DxfSpline Spline { get; }
        }

        /// <summary>The chain of the vertices of a straight leader.</summary>
        private DxfBulgeChain Chain()
        {
            if (NumVertices == 0)
            {
                throw new InvalidOperationException("The leader has no vertex: it is no curve to walk.");
            }

            return new DxfBulgeChain(
                new GeoVector3(0.0, 0.0, 1.0),
                new GeoVector3(1.0, 0.0, 0.0),
                new GeoVector3(0.0, 1.0, 0.0),
                Vertices(),
                null,
                false
            );
        }

        private static double ParameterOn(DxfBulgeChain chain, GeoPoint3 point)
        {
            double parameter = chain.ClosestParameter(point, out GeoPoint3 closest);

            if (!closest.IsEqualTo(point, Tolerance.Default))
            {
                throw new ArgumentException("The point " + point + " is not on the leader.", nameof(point));
            }

            return parameter;
        }

        private DxfDatabase Database() => IsResident ? Item.File.Database : null;

        /// <summary>
        /// The drawing the leader's dimension style, arrow block and linetype are read in: its own; for a copy in no file, the
        /// drawing it was copied from, as a dimension's copy reads its block there; null for one erased, or made in no drawing.
        /// </summary>
        private DxfFile NamingDrawing() => IsResident || Item.File.IsDetached ? Item.File.NamingDrawing : null;

        /// <summary>The entity of a handle anywhere in the drawing; null where it has none.</summary>
        private DxfEntity EntityByHandle(string handle)
        {
            DxfDatabase database = Database();

            if (database == null)
            {
                return null;
            }

            foreach (DxfBlockTableRecord block in database.BlockTable)
            {
                DxfEntity entity = block.EntityByHandle(handle);

                if (entity != null)
                {
                    return entity;
                }
            }

            return null;
        }

        /// <summary>The block of the handle of its BLOCK_RECORD; null where the drawing has none, or the handle is nought.</summary>
        private DxfBlockTableRecord BlockByHandle(string handle)
        {
            DxfDatabase database = NamingDrawing()?.Database;

            if (database == null || handle.Length == 0 || handle == "0")
            {
                return null;
            }

            foreach (DxfBlockTableRecord block in database.BlockTable)
            {
                if (DxfDatabase.SameHandle(block.Handle, handle))
                {
                    return block;
                }
            }

            return null;
        }

        /// <summary>
        /// The DIMSTYLE of a name, letters of either case the same, of the drawing the leader reads it in; null where there is
        /// none, or it has none of the name.
        /// </summary>
        private DxfItem Style(string name)
        {
            DxfFile file = NamingDrawing();

            if (file == null)
            {
                return null;
            }

            foreach (DxfItem item in file.TableItems("DIMSTYLE"))
            {
                if (
                    !item.IsRemoved
                    && string.Equals(
                        DxfReader.NameOf(item.File.ValueOf(item, 2) ?? string.Empty),
                        name,
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    return item;
                }
            }

            return null;
        }

        /// <summary>The text of a group of the leader's dimension style; null where it has none, or the style is not in the drawing.</summary>
        private string StyleValue(int code)
        {
            DxfItem style = Style(DimensionStyleName);
            return style?.File.ValueOf(style, code);
        }

        /// <summary>The override of a variable: its 1070 of the code and the group of its value; null where the leader has none.</summary>
        private List<DxfTypedValue> Override(int code)
        {
            List<DxfTypedValue> data = Acad(out int open, out int close);
            return Override(data, open, close, code);
        }

        /// <summary>The override of a variable in the extended data of ACAD read, as <see cref="Override(int)"/> gives it.</summary>
        private static List<DxfTypedValue> Override(List<DxfTypedValue> data, int open, int close, int code)
        {
            for (int i = open + 1; open >= 0 && i + 1 < close; i += 2)
            {
                if (data[i].TypeCode == 1070 && Whole(data[i].Value, int.MinValue) == code)
                {
                    return new List<DxfTypedValue> { data[i], data[i + 1] };
                }
            }

            return null;
        }

        /// <summary>The extended data of ACAD after its 1001, and where the braces of DSTYLE stand in it; -1 for each where there are none.</summary>
        private List<DxfTypedValue> Acad(out int open, out int close)
        {
            IReadOnlyList<DxfTypedValue> acad = GetXDataForApplication("ACAD");
            var data = new List<DxfTypedValue>();

            for (int i = 1; acad != null && i < acad.Count; i++)
            {
                data.Add(acad[i]);
            }

            open = -1;
            close = -1;

            for (int i = 0; i + 1 < data.Count; i++)
            {
                if (
                    data[i].TypeCode == 1000
                    && string.Equals(data[i].Value.Trim(), "DSTYLE", StringComparison.OrdinalIgnoreCase)
                    && data[i + 1].TypeCode == 1002
                    && data[i + 1].Value.Trim() == "{"
                )
                {
                    open = i + 1;
                    close = data.FindIndex(open + 1, g => g.TypeCode == 1002 && g.Value.Trim() == "}");
                    close = close < 0 ? data.Count : close;
                    break;
                }
            }

            return data;
        }

        /// <summary>
        /// Writes the override of a variable: its value in place where the leader has one, else after the others before the
        /// closing brace, DSTYLE and its braces made where there are none, as AutoCAD writes them; null takes it out, and DSTYLE
        /// with it where nothing is left. The rest of the extended data of ACAD is kept.
        /// </summary>
        private void WriteOverride(int code, DxfTypedValue? value)
        {
            List<DxfTypedValue> data = Acad(out int open, out int close);
            int at = -1;

            for (int i = open + 1; open >= 0 && i + 1 < close; i += 2)
            {
                if (data[i].TypeCode == 1070 && Whole(data[i].Value, int.MinValue) == code)
                {
                    at = i;
                    break;
                }
            }

            if (value == null)
            {
                if (at < 0)
                {
                    return;
                }

                data.RemoveRange(at, 2);
                close -= 2;

                if (close == open + 1)
                {
                    data.RemoveRange(open - 1, Math.Min(3, data.Count - (open - 1)));
                }
            }
            else if (at >= 0)
            {
                data[at + 1] = value.Value;
            }
            else if (open >= 0)
            {
                bool unclosed = close >= data.Count;
                data.Insert(close, value.Value);
                data.Insert(close, new DxfTypedValue(1070, code.ToString(CultureInfo.InvariantCulture)));

                if (unclosed)
                {
                    data.Add(new DxfTypedValue(1002, "}"));
                }
            }
            else
            {
                data.Add(new DxfTypedValue(1000, "DSTYLE"));
                data.Add(new DxfTypedValue(1002, "{"));
                data.Add(new DxfTypedValue(1070, code.ToString(CultureInfo.InvariantCulture)));
                data.Add(value.Value);
                data.Add(new DxfTypedValue(1002, "}"));
            }

            var groups = new List<DxfTypedValue> { new DxfTypedValue(1001, "ACAD") };
            groups.AddRange(data);
            WriteXData(groups, false);
        }

        private double OverrideReal(int code, double fallback)
        {
            List<DxfTypedValue> pair = Override(code);
            return Num(pair != null ? pair[1].Value : StyleValue(code), fallback);
        }

        private int OverrideInteger(int code, int fallback)
        {
            List<DxfTypedValue> pair = Override(code);
            return Whole(pair != null ? pair[1].Value : StyleValue(code), fallback);
        }

        private void SetReal(string name, int code, double value)
        {
            DxfDatabase.CheckEntityDimRange(DxfDimVariable.Named(name), value, nameof(value));

            if (
                Same(value, OverrideReal(code, double.NaN))
                || (Override(code) == null && StyleValue(code) == null && Same(value, DefaultOf(code)))
            )
            {
                return;
            }

            WriteOverride(code, new DxfTypedValue(1040, Real(value)));
        }

        private void SetOverrideInteger(int code, int value)
        {
            bool hasValue = Override(code) != null || StyleValue(code) != null;

            if ((hasValue && value == OverrideInteger(code, 0)) || (!hasValue && value == (int)DefaultOf(code)))
            {
                return;
            }

            WriteOverride(code, new DxfTypedValue(1070, value.ToString(CultureInfo.InvariantCulture)));
        }

        /// <summary>AutoCAD's own value of a variable a style gives none of: that of its imperial drawing.</summary>
        private static double DefaultOf(int code)
        {
            switch (code)
            {
                case 41:
                    return 0.18;
                case 147:
                    return 0.09;
                case 40:
                    return 1.0;
                case 140:
                    return 0.18;
                case 371:
                    return -2;
                default:
                    return 0;
            }
        }

        #endregion
    }
}
