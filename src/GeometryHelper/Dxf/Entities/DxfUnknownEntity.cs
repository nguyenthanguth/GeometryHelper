using System;
using System.Collections.Generic;
using System.Globalization;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// An entity of a type the library has no class for, such as a REGION, a SHAPE or an ACAD_PROXY_ENTITY: kept as the
    /// file has it, its groups read as they are, its look editable and the entity erasable.
    /// </summary>
    /// <remarks>
    /// Its <see cref="DxfEntity.Layer"/>, colour, linetype, lineweight and visibility are set as any entity's are, every other
    /// group of its record kept as it was; its geometry is not changed, so <see cref="DxfEntity.TransformBy(GeoTransform3)"/> is refused,
    /// but for an MLINE, which a transformation that scales alike moves (<see cref="DxfMlineBuilder"/> builds one), and for a
    /// REGION, a 3DSOLID, a BODY, a SURFACE, a PLANESURFACE and a NURBSURFACE, whose ACIS data such a transformation moves (a
    /// move, a turn, a scale or a mirror).
    /// It is copied as it is by <see cref="DxfEntity.Clone"/>, and by <see cref="DxfEntity.GetTransformedCopy"/> with the
    /// identity. <see cref="DxfEntity.GetGeometry"/> gives what <see cref="DxfReader"/> reads of it, nothing for a type it
    /// does not read. An MLINE is exploded into its lines and caps, and a MESH into the 3DFACEs of its faces (<see cref="Explode"/>).
    /// </remarks>
    public sealed partial class DxfUnknownEntity : DxfEntity
    {
        internal DxfUnknownEntity(DxfItem item)
            : base(item) { }

        /// <summary>
        /// Gets every group of the entity's record, in the order of the file, after the group 0 that names its type, each value
        /// the text the file prints; a new list on each call. Of a POLYLINE they run on through its vertices and of an INSERT
        /// through its attributes, each opened by its own group 0. A comment (999) is not among them, though the file keeps it.
        /// </summary>
        public IReadOnlyList<DxfTypedValue> Groups => Item.Groups;

        /// <summary>
        /// Gets the entities an MLINE breaks into, as AutoCAD's <c>Explode</c>, as ezdxf's <c>virtual_entities</c> gives them, from
        /// the geometry its record holds and the MLINESTYLE it names: for an open one its start caps, then a LINE for each element
        /// along each segment, the miter lines at each joint where its style draws them, then its end caps. A cap across the
        /// elements is two LINEs, from the outer elements to the point halfway between them; an outer cap a half circle from
        /// the outer element on the left round to the one on the right, two quarter ARCs where their colours differ; inner arcs
        /// join each pair of inner elements, the second and the last but one, the third and the last but two, as AutoCAD's
        /// MLSTYLE draws them. A LINE has the element's colour and linetype, an ARC its colour, each the MLINE's look besides,
        /// its true colour left off. An element broken along a segment (MLEDIT) gives a LINE for each piece left, and caps
        /// the MLINE leaves off (flags 4 and 8 of its group 71) are not drawn; a line of no length is left out, and the fill
        /// of a filled style too. The MLINE of the style Standard, two elements 0.5 either side, through four vertices gives
        /// six LINEs. A MESH not smoothed (level 0) breaks into a 3DFACE for each face, in the order of its list of faces, each
        /// with the MESH's look and every edge drawn, as AutoCAD's EXPLODE breaks one and ezdxf's <c>MeshBuilder</c> renders it:
        /// a face of four corners a 3DFACE of them, of three one ending on its third; a cube 10 by 10 by 10 of eight vertices
        /// and six faces gives six 3DFACEs. A face of more than four corners breaks into a strip of triangles, as AutoCAD
        /// 2021's <c>Explode</c> breaks one: from two corners on, the rest taken by turns from the far end and the near one, each
        /// triangle after the first the other way round; from the face's first two corners, or from its last two back the other
        /// way where it faces into a closed MESH whose other faces face out, as AutoCAD turns every face of a closed mesh to face
        /// out. The face of the corners 0 to 4 alone, or one of an open MESH, gives the triangles (0, 1, 4), (2, 4, 1) and
        /// (4, 2, 3), and as the base of a pyramid facing up into it (4, 3, 0), (2, 0, 3) and (0, 2, 1); of 0 to 5, (0, 1, 5),
        /// (2, 5, 1), (5, 2, 4) and (3, 4, 2) alone and (5, 4, 0), (3, 0, 4), (0, 3, 1) and (2, 1, 3) as such a base. A face of
        /// four corners or three that faces into a closed MESH is turned as well, its corners read from its last back, as AutoCAD
        /// 2021 explodes one: the square base (0, 1, 2, 3) of a pyramid facing up into it gives the 3DFACE of (3, 2, 1, 0), a side
        /// (0, 3, 4) facing in (4, 3, 0); every other is given as the file holds it. A face given a colour of its own (an
        /// override of the MESH, its subentity 1 the first face) keeps it on its 3DFACEs, as AutoCAD keeps it. A MESH smoothed,
        /// and one that gives a face a material or a transparency of its own, or an edge or a vertex anything of its own, is
        /// refused. A REGION breaks into the curves of its loops, a hole before the loop it is cut from, as AutoCAD's Explode
        /// gives them: a box 40 by 30 with a circular hole gives a circle and four lines, a stadium two lines and two arcs, each
        /// with the REGION's look; a REGION of several faces (the union of two regions far apart) breaks into a REGION for each face, as
        /// AutoCAD's does, and its arcs run counter-clockwise about the face's normal. A 3DSOLID breaks into a REGION for each flat face and a SURFACE
        /// for each curved one, in the order of its data, as AutoCAD's does: a box 10 by 20 by 30 into regions of 200, 200, 300,
        /// 600, 300 and 600, a cylinder of radius 5 and height 30 into a surface of 942.48 and two regions of 78.54, each
        /// holding the face's own records (spline edges too), with the solid's look. Any other type refuses: a BODY and a surface,
        /// which AutoCAD breaks with its solid modeler, a solid with a face that is not read, and every type AutoCAD does not
        /// break.
        /// </summary>
        /// <returns>The entities, in no file, to be added to a drawing by <see cref="DxfBlockTableRecord.AppendEntity(DxfEntity)"/>.</returns>
        /// <exception cref="InvalidOperationException">Thrown for an MLINE whose drawing has no MLINESTYLE of its handle or name,
        /// or whose vertices hold another count of elements than its style; and for a MESH missing the count of its vertices,
        /// faces, edges or creases, or holding fewer than it counts, as ezdxf refuses one, or with a face of fewer than three
        /// corners, past the end of its list of faces or naming a vertex it has not.</exception>
        /// <exception cref="NotSupportedException">Thrown for a MESH smoothed, or with overrides other than the colours of its
        /// faces, for a REGION whose ACIS data is not readable flat faces (<see cref="GetRegionShape"/> gives null), for a 3DSOLID
        /// with a face or data that is not read, and for any other type.</exception>
        public override IReadOnlyList<DxfEntity> Explode()
        {
            switch (DxfName)
            {
                case "MLINE":
                    return MlineParts().AsReadOnly();
                case "REGION":
                    return RegionParts();
                case "3DSOLID":
                    return SolidParts();
                case "BODY":
                case "SURFACE":
                case "PLANESURFACE":
                case "EXTRUDEDSURFACE":
                case "LOFTEDSURFACE":
                case "REVOLVEDSURFACE":
                case "SWEPTSURFACE":
                case "NURBSURFACE":
                    throw new NotSupportedException(
                        "A "
                            + DxfName
                            + " is broken by AutoCAD's solid modeler (ACIS), which the library has not: explode it in AutoCAD."
                    );
                case "MESH":
                    return MeshParts().AsReadOnly();
                default:
                    return base.Explode();
            }
        }

        /// <summary>
        /// The edges of a MESH as its record lists them (94 and two indices each), each as the two points of its vertices, in
        /// the order and the direction the record gives: AutoCAD writes a MESH saved as R12 as these edges. Null where the
        /// record lists none or is not readable.
        /// </summary>
        internal List<GeoPoint3[]> MeshEdges()
        {
            if (DxfName != "MESH")
            {
                return null;
            }

            IReadOnlyList<DxfTypedValue> groups = GetOwnGroups(0);
            int n = groups.Count;
            int i = 0;

            while (i < n && groups[i].TypeCode != 92)
            {
                i++;
            }

            if (i >= n)
            {
                return null;
            }

            int vertices = DxfLeaderGroups.Whole(groups[i].Value, -1);
            var points = new List<GeoPoint3>(Math.Max(vertices, 0));

            for (i++; i < n && groups[i].TypeCode != 93 && vertices > 0; i++)
            {
                if (groups[i].TypeCode != 10)
                {
                    continue;
                }

                double[] point = { DxfLeaderGroups.Num(groups[i].Value, 0.0), 0.0, 0.0 };

                while (i + 1 < n && (groups[i + 1].TypeCode == 20 || groups[i + 1].TypeCode == 30))
                {
                    i++;
                    point[groups[i].TypeCode / 10 - 1] = DxfLeaderGroups.Num(groups[i].Value, 0.0);
                }

                points.Add(new GeoPoint3(point[0], point[1], point[2]));
            }

            if (points.Count != vertices || i >= n)
            {
                return null;
            }

            int size = DxfLeaderGroups.Whole(groups[i].Value, -1);
            long next = (long)i + 1L + Math.Max(size, 0);

            if (size < 0 || next >= n || groups[(int)next].TypeCode != 94)
            {
                return null;
            }

            i = (int)next;
            int count = DxfLeaderGroups.Whole(groups[i].Value, -1);
            i++;

            if (count <= 0 || (long)i + 2L * count > n)
            {
                return null;
            }

            var edges = new List<GeoPoint3[]>(count);

            for (int k = 0; k < count; k++, i += 2)
            {
                int a = DxfLeaderGroups.Whole(groups[i].Value, -1);
                int b = DxfLeaderGroups.Whole(groups[i + 1].Value, -1);

                if (a < 0 || b < 0 || a >= points.Count || b >= points.Count)
                {
                    return null;
                }

                edges.Add(new[] { points[a], points[b] });
            }

            return edges;
        }

        /// <summary>
        /// The faces of a MESH, as <see cref="Explode"/> sets them out, read in one pass over its record (AcDbSubDMesh) by its
        /// counts, as AutoCAD writes them: its level of smoothing (91), its vertices (92 and a point 10 for each), its faces (93,
        /// the count of the groups 90 after it, each face the count of its corners and their indices), its edges (94 and two
        /// indices each) and creases (95 and a value each), then the count of its overrides (90), each a subentity (91), the
        /// count of its properties (92), and each property its kind (90) and value: a colour (0) its 63, and its 420 where it
        /// is true.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown where a count the record should hold is missing, below nought or
        /// more than the groups after it, as ezdxf refuses such a MESH.</exception>
        private List<DxfEntity> MeshParts()
        {
            IReadOnlyList<DxfTypedValue> groups = GetOwnGroups(0);
            int n = groups.Count;
            int i = 0;
            int level = 0;
            string handle = Handle ?? string.Empty;

            while (
                i < n
                && !(
                    groups[i].TypeCode == 100
                    && string.Equals(groups[i].Value?.Trim(), "AcDbSubDMesh", StringComparison.Ordinal)
                )
            )
            {
                i++;
            }

            for (i++; i < n && groups[i].TypeCode != 92; i++)
            {
                level = groups[i].TypeCode == 91 ? DxfLeaderGroups.Whole(groups[i].Value, 0) : level;
            }

            if (level != 0)
            {
                throw new NotSupportedException(
                    "The MESH "
                        + handle
                        + " is smoothed to level "
                        + level.ToString(CultureInfo.InvariantCulture)
                        + ", and breaks into the faces its smoothing makes, which the library does not work out: explode it in AutoCAD, or take its smoothing off first."
                );
            }

            // A count of the record, and the groups it counts after it, checked to be there.
            int Count(int code, string what, int each)
            {
                int count = i < n && groups[i].TypeCode == code ? DxfLeaderGroups.Whole(groups[i].Value, -1) : -1;

                if (count < 0 || (long)count * each > n - i - 1)
                {
                    throw new InvalidOperationException(
                        "The MESH "
                            + handle
                            + (
                                count < 0
                                    ? " holds no count of its "
                                        + what
                                        + " ("
                                        + code.ToString(CultureInfo.InvariantCulture)
                                        + ") where its record should"
                                    : " counts more " + what + " than its record holds"
                            )
                            + ", as ezdxf refuses one."
                    );
                }

                i++;
                return count;
            }

            void Expect(int code, string what)
            {
                if (i >= n || groups[i].TypeCode != code)
                {
                    throw new InvalidOperationException(
                        "The MESH " + handle + " holds fewer " + what + " than it counts, as ezdxf refuses one."
                    );
                }
            }

            int vertices = Count(92, "vertices", 1);
            var points = new List<GeoPoint3>(vertices);

            for (int k = 0; k < vertices; k++)
            {
                Expect(10, "vertices");
                double[] point = { DxfLeaderGroups.Num(groups[i].Value, 0.0), 0.0, 0.0 };

                for (i++; i < n && (groups[i].TypeCode == 20 || groups[i].TypeCode == 30); i++)
                {
                    point[groups[i].TypeCode / 10 - 1] = DxfLeaderGroups.Num(groups[i].Value, 0.0);
                }

                points.Add(new GeoPoint3(point[0], point[1], point[2]));
            }

            int size = Count(93, "groups of its list of faces", 1);
            var list = new List<int>(size);

            for (int k = 0; k < size; k++, i++)
            {
                Expect(90, "groups of its list of faces");
                list.Add(DxfLeaderGroups.Whole(groups[i].Value, 0));
            }

            // The edges, two indices each, and their creases, which a face of level 0 does not need.
            for (int k = 2 * Count(94, "edges", 2); k > 0; k--, i++)
            {
                Expect(90, "edges");
            }

            for (int k = Count(95, "creases", 1); k > 0; k--, i++)
            {
                Expect(140, "creases");
            }

            int overrides = i < n && groups[i].TypeCode == 90 ? DxfLeaderGroups.Whole(groups[i].Value, 0) : 0;
            i++;

            if (overrides < 0 || overrides > (n - i) / 2)
            {
                throw new InvalidOperationException(
                    "The MESH " + handle + " lists more subentity property overrides than its record holds."
                );
            }

            // The colours of the faces of their own, by the subentity: 1 the first face, as AutoCAD 2021 writes one.
            var colours = new Dictionary<int, int[]>();

            for (int o = 0; o < overrides; o++)
            {
                int subentity = i < n && groups[i].TypeCode == 91 ? DxfLeaderGroups.Whole(groups[i].Value, 0) : 0;
                int properties =
                    i + 1 < n && groups[i + 1].TypeCode == 92 ? DxfLeaderGroups.Whole(groups[i + 1].Value, 0) : 0;
                i += 2;

                if (properties < 0 || properties > (n - i) / 2)
                {
                    throw new InvalidOperationException(
                        "The MESH " + handle + " lists more subentity properties than its record holds."
                    );
                }
                int index = -1;
                int truth = -1;

                for (int q = 0; q < properties; q++)
                {
                    bool colour =
                        i + 1 < n
                        && groups[i].TypeCode == 90
                        && DxfLeaderGroups.Whole(groups[i].Value, -1) == 0
                        && groups[i + 1].TypeCode == 63;

                    if (!colour || subentity < 1)
                    {
                        throw new NotSupportedException(
                            "The MESH "
                                + handle
                                + " gives "
                                + overrides.ToString(CultureInfo.InvariantCulture)
                                + " of its faces, edges or vertices a material, a transparency or a look of their own other than a face's colour, which AutoCAD keeps on the faces it breaks into and the library does not read: explode it in AutoCAD."
                        );
                    }

                    index = DxfLeaderGroups.Whole(groups[i + 1].Value, 256);
                    i += 2;

                    if (i < n && groups[i].TypeCode == 420)
                    {
                        truth = DxfLeaderGroups.Whole(groups[i].Value, -1);
                        i++;
                    }
                }

                colours[subentity - 1] = new[] { index, truth };
            }

            var faces = new List<int[]>();

            for (int at = 0; at < list.Count; at += list[at] + 1)
            {
                int count = list[at];
                string face =
                    "The face "
                    + faces.Count.ToString(CultureInfo.InvariantCulture)
                    + " of the MESH "
                    + handle
                    + " has "
                    + count.ToString(CultureInfo.InvariantCulture)
                    + " corners";

                if (count < 3 || count > list.Count - at - 1)
                {
                    throw new InvalidOperationException(
                        face
                            + (
                                count < 3
                                    ? ", where a face has three at least."
                                    : ", and its list of faces ends before them."
                            )
                    );
                }

                var corners = new int[count];

                for (int k = 0; k < count; k++)
                {
                    corners[k] = list[at + 1 + k];

                    if (corners[k] < 0 || corners[k] >= points.Count)
                    {
                        throw new InvalidOperationException(
                            face
                                + ", one of them the vertex "
                                + corners[k].ToString(CultureInfo.InvariantCulture)
                                + ", and the MESH has "
                                + points.Count.ToString(CultureInfo.InvariantCulture)
                                + " from nought."
                        );
                    }
                }

                faces.Add(corners);
            }

            int beyond = -1;

            foreach (int face in colours.Keys)
            {
                beyond = Math.Max(beyond, face);
            }

            if (beyond >= faces.Count)
            {
                throw new NotSupportedException(
                    "The MESH "
                        + handle
                        + " gives "
                        + overrides.ToString(CultureInfo.InvariantCulture)
                        + " of its faces, edges or vertices a colour of their own, the subentity "
                        + (beyond + 1).ToString(CultureInfo.InvariantCulture)
                        + " among them where it has "
                        + faces.Count.ToString(CultureInfo.InvariantCulture)
                        + " faces: an edge's or a vertex's colour is not read by the library: explode it in AutoCAD."
                );
            }

            var look = new Look(this);
            var parts = new List<DxfEntity>(faces.Count);
            bool[] facingIn = FacingIn(points, faces);

            for (int f = 0; f < faces.Count; f++)
            {
                int[] corners = faces[f];
                var made = new List<DxfFace>();

                // A face that faces into a closed mesh is read from its last corner back, as AutoCAD 2021 turns every such face, a
                // triangle and a quad as well: the side (0, 3, 4) of a pyramid facing in gives (4, 3, 0), its base (0, 1, 2, 3)
                // (3, 2, 1, 0).
                int count = corners.Length;
                int[] round = new int[count];

                for (int k = 0; k < count; k++)
                {
                    round[k] = facingIn[f] ? corners[count - 1 - k] : corners[k];
                }

                if (count <= 4)
                {
                    made.Add(
                        new DxfFace(
                            points[round[0]],
                            points[round[1]],
                            points[round[2]],
                            points[round[count - 1]],
                            true,
                            true,
                            true,
                            true
                        )
                    );
                }
                else
                {
                    // A strip of triangles, as AutoCAD 2021's Explode gives one: from two corners on, the rest taken by turns from
                    // the far end and the near one, each triangle after the first the other way round; from the face's first two
                    // corners, from its last two back the other way where it faces into a closed mesh. A hexagon alone gives (0, 1, 5),
                    // (2, 5, 1), (5, 2, 4), (3, 4, 2); the base of a pyramid facing into it (5, 4, 0), (3, 0, 4), (0, 3, 1), (2, 1, 3).
                    var strip = new List<int>(count);
                    strip.Add(round[0]);
                    strip.Add(round[1]);

                    for (int near = 2, far = count - 1, turn = 0; near <= far; turn++)
                    {
                        strip.Add(turn % 2 == 0 ? round[far--] : round[near++]);
                    }

                    for (int t = 0; t + 2 < strip.Count; t++)
                    {
                        int a = t % 2 == 0 ? strip[t] : strip[t + 2];
                        int b = strip[t + 1];
                        int c = t % 2 == 0 ? strip[t + 2] : strip[t];
                        made.Add(new DxfFace(points[a], points[b], points[c], points[c], true, true, true, true));
                    }
                }

                foreach (DxfFace part in made)
                {
                    look.GiveTo(part);

                    if (colours.TryGetValue(f, out int[] colour))
                    {
                        part.ColorIndex = colour[0];
                        part.TrueColor = colour[1] >= 0 ? colour[1] : (int?)null;
                    }

                    parts.Add(part);
                }
            }

            return parts;
        }

        /// <summary>
        /// Which faces of a MESH face into it, to be read the other way round, as AutoCAD 2021 turns every face of a closed mesh
        /// to face out: of each piece of faces joined edge to edge that is closed (each of its edges shared by two of its faces)
        /// and whose faces can all be turned to agree, those that, once they agree, face into the room it closes. A piece that
        /// closes no room beyond a point's tolerance by its area, an open one, and one whose faces cannot agree, is read as the
        /// file holds it. The pyramid on six corners whose base faces up into it and whose sides face out has its base read the
        /// other way round.
        /// </summary>
        private static bool[] FacingIn(List<GeoPoint3> points, List<int[]> faces)
        {
            var facingIn = new bool[faces.Count];
            var edges = new Dictionary<long, List<int>>(PackedKeys.Instance);

            for (int f = 0; f < faces.Count; f++)
            {
                int[] corners = faces[f];

                for (int k = 0; k < corners.Length; k++)
                {
                    int a = corners[k];
                    int b = corners[(k + 1) % corners.Length];

                    if (a != b)
                    {
                        long key = ((long)Math.Min(a, b) << 32) | (uint)Math.Max(a, b);

                        if (!edges.TryGetValue(key, out List<int> sharing))
                        {
                            edges[key] = sharing = new List<int>(2);
                        }

                        sharing.Add(f);
                    }
                }
            }

            // How each face is read against the first of its piece: 1 as it is held, -1 the other way round, 0 not reached yet.
            var side = new int[faces.Count];

            for (int seed = 0; seed < faces.Count; seed++)
            {
                if (side[seed] != 0)
                {
                    continue;
                }

                var piece = new List<int> { seed };
                side[seed] = 1;
                bool closed = true;
                bool agrees = true;

                for (int at = 0; at < piece.Count; at++)
                {
                    int f = piece[at];
                    int[] corners = faces[f];

                    for (int k = 0; k < corners.Length; k++)
                    {
                        int a = corners[k];
                        int b = corners[(k + 1) % corners.Length];

                        if (a == b)
                        {
                            continue;
                        }

                        List<int> sharing = edges[((long)Math.Min(a, b) << 32) | (uint)Math.Max(a, b)];
                        int other = sharing.Count == 2 ? (sharing[0] == f ? sharing[1] : sharing[0]) : f;

                        if (other == f)
                        {
                            closed = false;
                            continue;
                        }

                        // Two faces agree where they run the edge they share opposite ways.
                        int wanted = Runs(faces[other], a, b) ? -side[f] : side[f];

                        if (side[other] == 0)
                        {
                            side[other] = wanted;
                            piece.Add(other);
                        }
                        else if (side[other] != wanted)
                        {
                            agrees = false;
                        }
                    }
                }

                if (!closed || !agrees)
                {
                    continue;
                }

                // Six times the room the faces close, each read as it agrees with the first, measured from a corner of the
                // piece; and their area.
                GeoPoint3 from = points[faces[seed][0]];
                double volume = 0.0;
                double area = 0.0;

                foreach (int f in piece)
                {
                    int[] corners = faces[f];
                    GeoVector3 first = points[corners[0]] - from;

                    for (int k = 1; k + 1 < corners.Length; k++)
                    {
                        GeoVector3 p = points[corners[k]] - from;
                        GeoVector3 q = points[corners[k + 1]] - from;
                        volume += side[f] * first.DotProduct(p.CrossProduct(q));
                        area += (p - first).CrossProduct(q - first).Length / 2.0;
                    }
                }

                if (Math.Abs(volume) / 6.0 <= Tolerance.Default.EqualPoint * area)
                {
                    continue;
                }

                foreach (int f in piece)
                {
                    facingIn[f] = volume > 0.0 ? side[f] < 0 : side[f] > 0;
                }
            }

            return facingIn;
        }

        /// <summary>Whether a face runs from one corner to another next after it, its last corner going on to its first.</summary>
        private static bool Runs(int[] corners, int from, int to)
        {
            for (int k = 0; k < corners.Length; k++)
            {
                if (corners[k] == from && corners[(k + 1) % corners.Length] == to)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Moves, turns, scales or mirrors an MLINE or an entity of ACIS data by a transformation that scales alike. An MLINE has
        /// its points moved, its normal moved (turned the other way by a mirror, so that its elements stay on the same side of its
        /// line), its scale and the stretches of its cuts multiplied by the scale of the transformation. A REGION of flat faces
        /// of lines and arcs has every edge and plane moved and its ACIS data written anew for its drawing's version
        /// (<see cref="GetRegionShape"/>), its normal taken where the transformation takes it and its loops run back by a mirror,
        /// as AutoCAD's <c>TransformBy</c> leaves a region. A 3DSOLID, a BODY, a SURFACE, a PLANESURFACE, a NURBSURFACE and any other REGION
        /// keep their geometry as it is, and the transformation is composed into the transform record of their data, SAT or
        /// SAB, one added where a body has none: a 3DSOLID box of 72 000 scaled by 2 has the volume 576 000. A 3DSOLID moved so
        /// loses its history (350 of nought), which would build it where it was. An EXTRUDEDSURFACE, a REVOLVEDSURFACE, a
        /// LOFTEDSURFACE and a SWEPTSURFACE have the matrices, the sweep vector or axis, and the profile, path and cross
        /// sections their entity keeps moved with the body. The identity changes nothing.
        /// </summary>
        /// <param name="transform">The transformation.</param>
        /// <exception cref="NotSupportedException">Thrown for every other type; for a surface built from a profile that keeps
        /// a curve the library does not read; for a transformation that does not scale alike, which AutoCAD refuses as
        /// eCannotScaleNonUniformly; and for a body with no ACIS data that can be moved. Nothing is written then.</exception>
        /// <exception cref="InvalidOperationException">Thrown for an MLINE whose drawing has no style of its handle or name.</exception>
        private protected override void TransformEntity(GeoTransform3 transform)
        {
            if (IsAcisBody(DxfName))
            {
                TransformBody(transform);
                return;
            }

            if (DxfName != "MLINE")
            {
                throw new NotSupportedException(
                    "A "
                        + DxfName
                        + " is kept as the file has it, and is not moved: the library has no class for it yet."
                );
            }

            GeoVector3 x = transform.Transform(new GeoVector3(1.0, 0.0, 0.0));
            GeoVector3 y = transform.Transform(new GeoVector3(0.0, 1.0, 0.0));
            GeoVector3 z = transform.Transform(new GeoVector3(0.0, 0.0, 1.0));

            if (
                !DxfOcsTransform.IsUniform(x, y)
                || !DxfOcsTransform.IsUniform(y, z)
                || !DxfOcsTransform.IsUniform(x, z)
            )
            {
                throw new NotSupportedException(
                    "An MLINE is moved by a transformation that scales alike in every direction, as AutoCAD moves one: this one scales more one way than another or shears."
                );
            }

            // Refused without a style to draw it by, as the builder refuses it.
            var builder = new DxfMlineBuilder(this);
            builder.TransformRecord(this, transform, x.Length, x.TripleProduct(y, z) < 0.0);
        }

        /// <summary>The groups of an MLINE's own part, from its marker AcDbMline, for <see cref="DxfMlineBuilder"/>.</summary>
        internal IReadOnlyList<DxfTypedValue> MlineGroups() => GetOwnGroups(0);

        /// <summary>The normal of an MLINE (210, 220, 230), (0, 0, 1) where its record gives none, for <see cref="DxfMlineBuilder"/>.</summary>
        internal GeoVector3 MlineNormal() => GetNormal();

        /// <summary>The MLINESTYLE an MLINE is drawn by, as <see cref="Explode"/> finds it, for <see cref="DxfMlineBuilder"/>.</summary>
        internal DxfMlineStyle FindMlineStyle(DxfMline mline) => MlineStyleObject(mline);

        /// <summary>Names the style of an MLINE anew (2), its handle (340) kept, as a style renamed leaves its multilines.</summary>
        internal void SetMlineStyleName(string name) =>
            ReplaceGroups(0, new[] { 2 }, new KeyValuePair<int, string>(2, name));

        /// <summary>Writes the groups of an MLINE's own part anew (its head and each vertex), as <see cref="DxfMlineBuilder.Rebuild"/> says.</summary>
        internal void ReplaceMline(IList<KeyValuePair<int, string>> groups) =>
            ReplaceGroups(0, MlineCodes, new List<KeyValuePair<int, string>>(groups).ToArray());

        /// <summary>Whether a group code is one of an MLINE's own part, those <see cref="ReplaceMline"/> writes anew.</summary>
        internal static bool IsMlineCode(int code) => Array.IndexOf(MlineCodes, code) >= 0;

        // The codes of the groups an MLINE's own part is made of: its head, then at each vertex its point, direction, miter and the parameters of its elements.
        private static readonly int[] MlineCodes =
        {
            2,
            340,
            40,
            70,
            71,
            72,
            73,
            10,
            20,
            30,
            210,
            220,
            230,
            11,
            21,
            31,
            12,
            22,
            32,
            13,
            23,
            33,
            74,
            41,
            75,
            42,
        };

        /// <summary>
        /// The entities an MLINE breaks into, as <see cref="Explode"/> gives them, drawn by the style given instead of the one
        /// its drawing names: for the preview of an MLINE not yet in a drawing, whose style handle another drawing may mean
        /// otherwise.
        /// </summary>
        internal IReadOnlyList<DxfEntity> ExplodeMline(DxfMline.Style style) => MlineParts(style).AsReadOnly();

        /// <summary>
        /// The entities an MLINE breaks into when it is saved as R12, as <see cref="Explode"/> gives them but for the lines along
        /// its segments, which AutoCAD writes element by element (all the segments of the first, then of the second) and not
        /// segment by segment.
        /// </summary>
        internal IReadOnlyList<DxfEntity> ExplodeMlineByElement() => MlineParts(null, true).AsReadOnly();

        /// <summary>
        /// The parts of an MLINE, as <see cref="Explode"/> sets them out, its record and its style read once; the lines along
        /// its segments by element where <paramref name="byElement"/> is set.
        /// </summary>
        private List<DxfEntity> MlineParts(DxfMline.Style given = null, bool byElement = false)
        {
            DxfMline mline = DxfMline.Read(GetOwnGroups(0));
            var parts = new List<DxfEntity>();

            if (mline.Vertices.Count < 2)
            {
                return parts;
            }

            DxfMline.Style style = given ?? MlineStyle(mline);
            int count = style.Elements.Count;

            foreach (DxfMline.Vertex vertex in mline.Vertices)
            {
                if (count == 0 || vertex.Parameters.Count != count)
                {
                    throw new InvalidOperationException(
                        "The MLINE "
                            + (Handle ?? string.Empty)
                            + " holds "
                            + vertex.Parameters.Count.ToString(CultureInfo.InvariantCulture)
                            + " elements at a vertex, and its style "
                            + mline.StyleName
                            + " "
                            + count.ToString(CultureInfo.InvariantCulture)
                            + "."
                    );
                }
            }

            var look = new Look(this);
            GeoVector3 normal = GetNormal();
            double tolerance = Tolerance.Default.EqualPoint;
            bool closed = (mline.Flags & 2) != 0;
            List<int> ordered = style.Ordered();
            int bottom = ordered[0];
            int top = ordered[ordered.Count - 1];

            // Where each element stands at each vertex, the first vertex again at the end of a closed MLINE.
            var miters = new List<GeoPoint3[]>();

            foreach (DxfMline.Vertex vertex in mline.Vertices)
            {
                var at = new GeoPoint3[count];

                for (int k = 0; k < count; k++)
                {
                    at[k] = vertex.PointOf(k);
                }

                miters.Add(at);
            }

            if (closed)
            {
                miters.Add(miters[0]);
            }

            void Line(GeoPoint3 start, GeoPoint3 end, int element)
            {
                if (start.DistanceTo(end) > tolerance)
                {
                    var line = new DxfLine(start, end);
                    look.GiveTo(line);
                    Colour(line, style.Elements[element].Colour);
                    line.Linetype = style.Elements[element].Linetype;
                    parts.Add(line);
                }
            }

            void Across(GeoPoint3[] at)
            {
                GeoPoint3 upper = at[top];
                GeoPoint3 lower = at[bottom];
                var half = new GeoPoint3(
                    lower.X + (upper.X - lower.X) * 0.5,
                    lower.Y + (upper.Y - lower.Y) * 0.5,
                    lower.Z + (upper.Z - lower.Z) * 0.5
                );
                Line(upper, half, top);
                Line(lower, half, bottom);
            }

            GeoVector3 Outward(int index, bool start)
            {
                DxfMline.Vertex vertex = mline.Vertices[index];
                var along = new GeoVector3(vertex.Along[0], vertex.Along[1], vertex.Along[2]);

                if (along.Length <= Tolerance.Default.EqualVector)
                {
                    DxfMline.Vertex a = start ? mline.Vertices[0] : mline.Vertices[index - 1];
                    DxfMline.Vertex b = start ? mline.Vertices[1] : mline.Vertices[index];
                    along = new GeoVector3(b.At[0] - a.At[0], b.At[1] - a.At[1], b.At[2] - a.At[2]);
                }

                return start ? along.Multiply(-1.0) : along;
            }

            void Round(GeoPoint3[] at, int from, int to, GeoVector3 outward, bool atEnd)
            {
                GeoPoint3 start = at[from];
                GeoPoint3 end = at[to];
                var center = new GeoPoint3(
                    start.X + (end.X - start.X) * 0.5,
                    start.Y + (end.Y - start.Y) * 0.5,
                    start.Z + (end.Z - start.Z) * 0.5
                );
                double radius = start.DistanceTo(end) / 2.0;

                if (!(radius > tolerance))
                {
                    return;
                }

                // A negative scale or a mirrored MLINE reverses the elements across the miter, so swap when the CCW
                // semicircle would bulge inward rather than along the outward end direction.
                bool reversed = normal.CrossProduct(end.GetVectorTo(start)).DotProduct(outward) < 0.0;

                if (reversed)
                {
                    int swap = from;
                    from = to;
                    to = swap;
                    GeoPoint3 temp = start;
                    start = end;
                    end = temp;
                }

                GeoPoint3 middle = WorldToOcs(normal, center);
                GeoPoint3 first = WorldToOcs(normal, start);
                double angle = Math.Atan2(first.Y - middle.Y, first.X - middle.X);
                double mid = Math.PI / 2.0;

                if (outward.Length > Tolerance.Default.EqualVector)
                {
                    GeoPoint3 tip = WorldToOcs(normal, center.Add(outward));
                    double delta = Math.Atan2(tip.Y - middle.Y, tip.X - middle.X) - angle;

                    while (delta < 0.0)
                    {
                        delta += 2.0 * Math.PI;
                    }

                    while (delta >= 2.0 * Math.PI)
                    {
                        delta -= 2.0 * Math.PI;
                    }

                    if (
                        Math.Abs(delta - Math.PI / 2.0) > Tolerance.Default.EqualVector
                        && delta > Tolerance.Default.EqualVector
                        && delta < Math.PI - Tolerance.Default.EqualVector
                    )
                    {
                        mid = delta;
                    }
                }

                int one = style.Elements[from].Colour;
                int two = style.Elements[to].Colour;

                // AutoCAD 2021 draws both halves of an arc at the end in the colour of the first, unless the elements stand
                // the other way round, as by a negative scale: then each half has its element's colour, as at the start.
                int second = atEnd && !reversed ? one : two;

                foreach (
                    double[] span in one == two
                        ? new[] { new[] { 0.0, Math.PI } }
                        : new[] { new[] { 0.0, mid }, new[] { mid, Math.PI } }
                )
                {
                    var arc = new DxfArc(center, normal, radius, angle + span[0], angle + span[1]);
                    look.GiveTo(arc);
                    Colour(arc, span[0] == 0.0 ? one : second);
                    parts.Add(arc);
                }
            }

            void Inner(GeoPoint3[] at, bool start, GeoVector3 outward)
            {
                for (int i = 1, j = ordered.Count - 2; i < j; i++, j--)
                {
                    Round(at, start ? ordered[j] : ordered[i], start ? ordered[i] : ordered[j], outward, !start);
                }
            }

            if (!closed && (mline.Flags & 4) == 0)
            {
                GeoVector3 startOutward = Outward(0, true);

                if ((style.Flags & 16) != 0)
                {
                    Across(miters[0]);
                }

                if ((style.Flags & 64) != 0)
                {
                    Round(miters[0], top, bottom, startOutward, false);
                }

                if ((style.Flags & 32) != 0)
                {
                    Inner(miters[0], true, startOutward);
                }
            }

            if (byElement)
            {
                for (int k = 0; k < count; k++)
                {
                    for (int i = 0; i + 1 < miters.Count; i++)
                    {
                        Pieces(miters[i][k], miters[i + 1][k], mline.Vertices[i], k, Line);
                    }
                }
            }
            else
            {
                for (int i = 0; i + 1 < miters.Count; i++)
                {
                    DxfMline.Vertex vertex = mline.Vertices[i];

                    for (int k = 0; k < count; k++)
                    {
                        Pieces(miters[i][k], miters[i + 1][k], vertex, k, Line);
                    }
                }
            }

            if (!closed)
            {
                // What MLEDIT's corner joint and tee leave past the last vertex: each element's pieces there, from a start to the stop
                // after it, measured along the last segment from where the element stands at that vertex.
                DxfMline.Vertex last = mline.Vertices[mline.Vertices.Count - 1];
                GeoVector3 along = new GeoVector3(last.Along[0], last.Along[1], last.Along[2]);
                double reach = along.Length;

                if (reach > 0.0)
                {
                    along = along.Multiply(1.0 / reach);

                    for (int k = 0; k < count; k++)
                    {
                        GeoPoint3 end = miters[miters.Count - 1][k];
                        List<double> tail = last.Parameters[k];

                        for (int i = 1; i + 1 < tail.Count; i += 2)
                        {
                            Line(end.Add(along.Multiply(tail[i])), end.Add(along.Multiply(tail[i + 1])), k);
                        }
                    }
                }
            }

            if ((style.Flags & 2) != 0)
            {
                for (int i = closed ? 0 : 1; i < miters.Count - 1; i++)
                {
                    Across(miters[i]);
                }
            }

            if (!closed && (mline.Flags & 8) == 0)
            {
                GeoPoint3[] last = miters[miters.Count - 1];
                GeoVector3 endOutward = Outward(mline.Vertices.Count - 1, false);

                if ((style.Flags & 256) != 0)
                {
                    Across(last);
                }

                if ((style.Flags & 1024) != 0)
                {
                    Round(last, bottom, top, endOutward, true);
                }

                if ((style.Flags & 512) != 0)
                {
                    Inner(last, false, endOutward);
                }
            }

            return parts;
        }

        /// <summary>
        /// The pieces of an element along a segment, from where it stands at the vertex the segment starts to where it stands at
        /// the next: the whole of it where its parameters say no more than its offset and a start of nought, else each piece from
        /// a start to the stop after it, the last to the next vertex, measured from where it stands along the direction the vertex
        /// keeps, as AutoCAD 2021 measures them.
        /// </summary>
        private static void Pieces(
            GeoPoint3 start,
            GeoPoint3 end,
            DxfMline.Vertex vertex,
            int element,
            Action<GeoPoint3, GeoPoint3, int> line
        )
        {
            List<double> parameters = vertex.Parameters[element];

            if (parameters.Count <= 1)
            {
                return;
            }

            if (parameters.Count == 2 && parameters[1] == 0.0)
            {
                line(start, end, element);
                return;
            }

            double length = start.DistanceTo(end);

            if (!(length > 0.0))
            {
                return;
            }

            GeoVector3 along = start.GetVectorTo(end).Multiply(1.0 / length);

            // The stops are measured along the direction the vertex keeps, which a restyled MLINE may leave off the line between the two
            // miters: the closing segment of a closed one, its first vertex moved, and an element turned inside out, the next miter
            // behind this one. AutoCAD 2021 goes along the direction there, and the last piece still ends at the next miter.
            var direction = new GeoVector3(vertex.Along[0], vertex.Along[1], vertex.Along[2]);
            double unit = direction.Length;
            bool insideOut = false;

            if (unit > Tolerance.Default.EqualVector)
            {
                direction = direction.Multiply(1.0 / unit);
                double reach = start.GetVectorTo(end).DotProduct(direction);
                insideOut = reach <= 0.0;

                if (insideOut || start.Add(direction.Multiply(reach)).DistanceTo(end) > Tolerance.Default.EqualPoint)
                {
                    along = direction;
                    length = reach;
                }
            }

            // The stops are taken as they stand: a first one below nought draws from before the vertex, as a restyling and MLEDIT
            // leave it, and a stop past the next vertex draws that far.
            for (int i = 1; i < parameters.Count; i += 2)
            {
                double from = parameters[i];
                bool last = i + 1 >= parameters.Count;
                double to = last ? length : Math.Max(from, parameters[i + 1]);

                if (last && !insideOut && from >= length)
                {
                    continue;
                }

                line(
                    from == 0.0 ? start : start.Add(along.Multiply(from)),
                    last ? end : start.Add(along.Multiply(to)),
                    element
                );
            }
        }

        /// <summary>Gives a part of an MLINE the colour of its element, its true colour left off; one outside 0 to 256 leaves the MLINE's.</summary>
        private static void Colour(DxfEntity part, int colour)
        {
            part.TrueColor = null;

            if (colour >= 0 && colour <= 256)
            {
                part.ColorIndex = colour;
            }
        }

        /// <summary>
        /// The MLINESTYLE an MLINE is drawn by: the object of its handle (340) in its drawing, or the one of its drawing for one in
        /// no file; else the entry of its name in the drawing's ACAD_MLINESTYLE dictionary.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when there is none.</exception>
        private DxfMline.Style MlineStyle(DxfMline mline)
        {
            DxfDBObject found = FindMlineStyleObject(mline);
            return DxfMline.Style.Read(found.Item.File.ObjectGroupsOf(found.Item));
        }

        private DxfMlineStyle MlineStyleObject(DxfMline mline) => (DxfMlineStyle)FindMlineStyleObject(mline);

        private DxfDBObject FindMlineStyleObject(DxfMline mline)
        {
            DxfDatabase database = (IsResident ? Item.File : Item.File.Origin)?.Database;
            DxfDBObject found = null;

            if (
                database != null
                && mline.StyleHandle != null
                && database.TryGetObject(mline.StyleHandle, out DxfDBObject byHandle)
                && byHandle.Item?.Type == "MLINESTYLE"
            )
            {
                found = byHandle;
            }

            DxfDBDictionary styles = found == null ? database?.MLStyleDictionary : null;

            if (
                styles != null
                && styles.Contains(mline.StyleName)
                && styles.GetAt(mline.StyleName) is DxfDBObject byName
                && byName.Item?.Type == "MLINESTYLE"
            )
            {
                found = byName;
            }

            if (found == null)
            {
                throw new InvalidOperationException(
                    "The MLINE "
                        + (Handle ?? string.Empty)
                        + " is drawn by the style "
                        + mline.StyleName
                        + ", which its drawing has not: it has no elements to break into."
                );
            }

            return found;
        }
    }
}
