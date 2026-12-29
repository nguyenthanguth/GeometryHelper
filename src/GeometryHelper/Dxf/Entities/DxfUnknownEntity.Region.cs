using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <content>
    /// A REGION: made from its shape, as AutoCAD 2021 writes it, read back from the ACIS data it holds, and moved by writing the
    /// data of the body it becomes. And every entity of ACIS data: copied, turned into another version, and moved.
    /// </content>
    public sealed partial class DxfUnknownEntity
    {
        private DxfRegionShape _madeShape;
        private byte[] _pendingSab;
        private string _madeFor;
        private bool _copied;

        // The body the data of a region of a drawing holds, as it was written last, and what stood for that data then
        // (DxfFile.AcisStamp): read anew once the data is another.
        private AcisBody _body;
        private object _bodyStamp;
        private bool _bodyBinary;

        /// <summary>
        /// Makes a REGION of a shape, for a drawing: its ACIS data written as AutoCAD 2021 writes it for the drawing's version,
        /// SAT text in the groups of the entity for R2000 to R2010 (version 400 of ACIS for R2000, ASM 208, 212 and 215 for R2004,
        /// R2007 and R2010) and, for R2013 and R2018, SAB in the data store of the file (the section ACDSDATA, which
        /// <see cref="DxfBlockTableRecord.AppendEntity(DxfEntity)"/> writes the record of), the entity naming its data by a GUID.
        /// </summary>
        /// <param name="shape">The shape: a box 40 by 30 with a hole of radius 5 makes a region of area 1 121.46.</param>
        /// <param name="database">The drawing the region is made for; it is added to a block of that drawing.</param>
        /// <returns>The region, on layer 0 in no drawing, to be added by <see cref="DxfBlockTableRecord.AppendEntity(DxfEntity)"/>.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the shape or the drawing is null.</exception>
        /// <exception cref="NotSupportedException">Thrown when the drawing is of a version before R2000, whose regions are not written.</exception>
        /// <remarks>
        /// The groups are those of AutoCAD's own: for R2000 to R2010 the marker AcDbModelerGeometry, group 70 of 1 and a group 1
        /// for each line of the SAT, each character but a space written as 0x9F less it and a caret followed by a space; for
        /// R2013 and R2018 group 290 of 1 and group 2 with the GUID. A shape of several faces (the union of two regions far apart)
        /// is one region of several lumps, as AutoCAD keeps it. Appended to a drawing of another version than it was made
        /// for, <see cref="DxfBlockTableRecord.AppendEntity(DxfEntity)"/> refuses it.
        /// </remarks>
        public static DxfUnknownEntity CreateRegion(DxfRegionShape shape, DxfDatabase database)
        {
            if (shape == null)
            {
                throw new ArgumentNullException(nameof(shape));
            }

            if (database == null)
            {
                throw new ArgumentNullException(nameof(database));
            }

            return CreateRegionForVersion(shape, database.Version);
        }

        private static DxfUnknownEntity CreateRegionForVersion(DxfRegionShape shape, string version)
        {
            AcisFormat format = AcisFormat.For(version);

            if (format == null)
            {
                throw new NotSupportedException(
                    "A drawing of "
                        + (version ?? "no version")
                        + " has no regions to write: R2000 (AC1015) brought them."
                );
            }

            var groups = new List<DxfTypedValue> { new DxfTypedValue(100, "AcDbModelerGeometry") };
            byte[] sab = RegionData(shape.Body, format, groups);
            var region = new DxfUnknownEntity(DxfFile.Detached("REGION", groups));
            region._madeShape = shape;
            region._pendingSab = sab;
            region._madeFor = version;
            return region;
        }

        /// <summary>
        /// The groups of a REGION's ACIS data for a format, after its subclass marker: for the SAT of R2000 to R2010 group 70 and
        /// a group 1 for each line, for the SAB of R2013 and R2018 group 290 and the GUID (2) of its record. The SAB itself is
        /// given back, null for text. The SAB is dated <paramref name="date"/>, now where none is given.
        /// </summary>
        internal static byte[] RegionData(
            AcisBody body,
            AcisFormat format,
            List<DxfTypedValue> groups,
            string date = null
        )
        {
            // An empty region is data of no body: in the text form no line at all, in the binary form the header alone.
            if (body == null)
            {
                if (format.Binary)
                {
                    groups.Add(new DxfTypedValue(290, "1"));
                    groups.Add(new DxfTypedValue(2, Guid.NewGuid().ToString("B")));
                    return AcisWriter.Sab(AcisBody.NoRecords(format), format, date ?? CDate(DateTime.Now));
                }

                groups.Add(new DxfTypedValue(70, "1"));
                return null;
            }

            // The data of a spline is a text between braces, which the binary form and each version lay out their own way: it is
            // written as the text of R2010 and turned into the one asked for, as a body of AutoCAD's is turned.
            bool splines = body.Faces.Any(f => f.Loops.Any(l => l.Curves.Any(c => c.IsSpline)));
            AcisFormat written = splines ? AcisFormat.For("AC1024") : format;
            List<AcisRecord> records = body.Records(written);

            if (format.Binary)
            {
                string dated = date ?? CDate(DateTime.Now);
                groups.Add(new DxfTypedValue(290, "1"));
                groups.Add(new DxfTypedValue(2, Guid.NewGuid().ToString("B")));
                return splines
                    ? DwgSat.ToSab(AcisWriter.Sat(records, written), format, dated) ?? throw Unwritable()
                    : AcisWriter.Sab(records, format, dated);
            }

            groups.Add(new DxfTypedValue(70, "1"));
            IEnumerable<string> lines = AcisWriter.Sat(records, written);

            if (splines)
            {
                string turned = DwgSat.ToSat((IReadOnlyList<string>)lines, format) ?? throw Unwritable();
                string[] split = turned.Split('\n');
                lines = split.Take(split.Length - 1);
            }

            foreach (KeyValuePair<int, string> line in SatGroups(lines))
            {
                groups.Add(new DxfTypedValue(line.Key, line.Value));
            }

            return null;
        }

        private static NotSupportedException Unwritable() =>
            new NotSupportedException("The ACIS data of the region's splines could not be written.");

        /// <summary>
        /// The lines of a SAT of the groups 1 and 3 from <paramref name="at"/> on, deciphered, <paramref name="at"/> left
        /// past them: <see cref="SatGroups"/> the other way.
        /// </summary>
        internal static List<string> SatLinesAt(IReadOnlyList<KeyValuePair<int, string>> groups, ref int at)
        {
            var lines = new List<string>();
            var line = new StringBuilder();

            for (; at < groups.Count && (groups[at].Key == 1 || groups[at].Key == 3); at++)
            {
                line.Append(groups[at].Value);

                if (groups[at].Key == 1)
                {
                    lines.Add(Plain(line.ToString()));
                    line.Clear();
                }
            }

            return lines;
        }

        /// <summary>The groups of the lines of a SAT: each ciphered, a line past 255 characters in pieces of 255, each but the last under group 3, never ending on a caret.</summary>
        internal static List<KeyValuePair<int, string>> SatGroups(IEnumerable<string> lines)
        {
            var groups = new List<KeyValuePair<int, string>>();

            foreach (string line in lines)
            {
                string cipher = Cipher(line);
                int at = 0;

                while (cipher.Length - at > 255)
                {
                    int piece = cipher[at + 254] == '^' ? 254 : 255;
                    groups.Add(new KeyValuePair<int, string>(3, cipher.Substring(at, piece)));
                    at += piece;
                }

                groups.Add(new KeyValuePair<int, string>(1, cipher.Substring(at)));
            }

            return groups;
        }

        /// <summary>
        /// Gets the shape of a REGION: its loops and its area and perimeter, read from the ACIS data it holds, the SAT text of its
        /// groups or the SAB of the data store of its file (the section ACDSDATA); null for an entity of another type, for a REGION
        /// whose data is not there or not readable, and for one whose body is not flat faces of lines, arcs of ellipses and splines.
        /// </summary>
        /// <returns>The shape, or null.</returns>
        /// <remarks>
        /// A region AutoCAD 2021 wrote in a box 40 by 30 gives one loop of four lines, area 1 200 and perimeter 140; the same with a
        /// circular hole of radius 5 two loops, the circle (a hole) first, area 1 121.46 and perimeter 171.42. A region read
        /// from a file is read again on each call.
        /// </remarks>
        public DxfRegionShape GetRegionShape()
        {
            if (DxfName != "REGION")
            {
                return null;
            }

            if (_madeShape != null && !IsResident)
            {
                return _madeShape;
            }

            if (!IsResident)
            {
                AcisBody apart = ReadBody();
                return apart == null ? null : new DxfRegionShape(apart);
            }

            if (_bodyStamp != null && ReferenceEquals(BodyStamp(_bodyBinary), _bodyStamp))
            {
                return new DxfRegionShape(_body);
            }

            // A reading is not kept, only a writing (KeepWritten): 5 000 regions of 20 sides read once would hold 20 MB of bodies
            // for nothing, beside the data they were read from.
            AcisBody body = ReadBody();
            return body == null ? null : new DxfRegionShape(body);
        }

        private object BodyStamp(bool binary) => Item.File.AcisStamp(Item, binary ? Handle : null);

        private void Keep(AcisBody body, bool binary)
        {
            _body = body;
            _bodyBinary = binary;
            _bodyStamp = BodyStamp(binary);
        }

        /// <summary>
        /// Gives a REGION another shape in place, its handle, owner, layer and look kept, as AutoCAD's <c>BooleanOperation</c>
        /// leaves the first region of a union: the ACIS data is written anew for the drawing's version, in the SAT groups or in
        /// the record of the data store the region already has.
        /// </summary>
        /// <param name="shape">The shape: a box 40 by 30 united with a circle of radius 10 on its right edge, area 1 357.08.
        /// Null leaves the region empty, as AutoCAD 2021 leaves the region a union has taken in: a REGION still, with no body,
        /// whose <see cref="GetRegionShape"/> is null. A save of a drawing before R2013, which keeps no record of the data store
        /// for it, leaves such a region out, as it does every body of no data.</param>
        /// <exception cref="InvalidOperationException">Thrown when the entity is not a REGION.</exception>
        /// <exception cref="NotSupportedException">Thrown when the region's drawing is of a version before R2000, whose regions are not written.</exception>
        public void SetRegionShape(DxfRegionShape shape)
        {
            if (DxfName != "REGION")
            {
                throw new InvalidOperationException("Only a REGION has a shape: this is a " + DxfName + ".");
            }

            WriteRegion(shape?.Body, FormatToWrite(), false);
        }

        private AcisFormat FormatToWrite()
        {
            AcisFormat format = AcisFormat.For(RegionVersion);

            if (format == null)
            {
                throw new NotSupportedException(
                    "A drawing of "
                        + (RegionVersion ?? "no version")
                        + " has no regions to write: R2000 (AC1015) brought them."
                );
            }

            return format;
        }

        /// <summary>
        /// The parts of a REGION: the curves of the loops of a face, each a new entity with the region's look, a hole's before its
        /// outer loop's; of a region of several faces, a REGION for each face, as AutoCAD's Explode gives them (a union of two
        /// regions far apart breaks into the two regions).
        /// </summary>
        private IReadOnlyList<DxfEntity> RegionParts()
        {
            DxfRegionShape shape = GetRegionShape();

            if (shape == null)
            {
                throw new NotSupportedException(NotReadable());
            }

            var parts = new List<DxfEntity>();
            DxfDatabase database = (IsResident ? Item.File : Item.File.Origin)?.Database;
            string version = database?.Version ?? RegionVersion;

            if (shape.Body.Faces.Count > 1 && AcisFormat.For(version) != null)
            {
                foreach (AcisFace face in shape.Body.Faces)
                {
                    DxfUnknownEntity one = CreateRegionForVersion(
                        new DxfRegionShape(new AcisBody(new[] { face })),
                        version
                    );
                    GiveLook(one);
                    parts.Add(one);
                }

                return parts.AsReadOnly();
            }

            foreach (DxfRegionLoop loop in shape.Loops)
            {
                foreach (DxfCurve curve in loop.NewCurves())
                {
                    GiveLook(curve);
                    parts.Add(curve);
                }
            }

            return parts.AsReadOnly();
        }

        private string NotReadable() =>
            "The ACIS data of the REGION "
            + (Handle ?? string.Empty)
            + " is not flat faces of lines and arcs of ellipses, which are all the library reads: explode it in AutoCAD, whose solid modeler breaks it.";

        /// <summary>Whether a DXF name is that of an entity that holds an ACIS body: a REGION, a 3DSOLID, a BODY or a surface.</summary>
        internal static bool IsAcisBody(string dxfName)
        {
            switch (dxfName)
            {
                case "REGION":
                case "3DSOLID":
                case "BODY":
                case "SURFACE":
                case "PLANESURFACE":
                case "EXTRUDEDSURFACE":
                case "LOFTEDSURFACE":
                case "REVOLVEDSURFACE":
                case "SWEPTSURFACE":
                case "NURBSURFACE":
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>The body of the ACIS data of the entity, null where it holds none that is readable.</summary>
        private AcisBody ReadBody() => ReadAcis(AcisReader.FromSab, AcisReader.FromSat);

        /// <summary>
        /// The lines, arcs and points AutoCAD writes for a REGION, a 3DSOLID, a BODY or a surface saved as R12, read from the ACIS data of the entity:
        /// every use of an edge by a face, face by face and loop by loop, each a new entity with the entity's look. A straight
        /// edge is a LINE from its start to its end, carrying the normal of its face where the face is flat; a circle or an arc a
        /// CIRCLE or an ARC about the normal of a flat face, else about its own; an ellipse an ELLIPSE (which the saving breaks
        /// into a 3D polyline); an edge of no curve, as the apex of a cone, a POINT. An edge that is a spline is left out.
        /// </summary>
        /// <param name="skipped">How many uses of an edge were left out as splines or other curves.</param>
        /// <returns>The entities, in no file; null for an entity that holds no ACIS body (<see cref="IsAcisBody"/>) or whose data is not read.</returns>
        internal IReadOnlyList<DxfEntity> WireParts(out int skipped)
        {
            skipped = 0;

            if (!IsAcisBody(DxfName))
            {
                return null;
            }

            AcisWires wires = ReadAcis(AcisReader.WiresFromSab, AcisReader.WiresFromSat);

            if (wires == null)
            {
                return null;
            }

            skipped = wires.Skipped;
            var parts = new List<DxfEntity>(wires.Items.Count);

            foreach (AcisWire wire in wires.Items)
            {
                DxfEntity part;

                if (wire.Curve == null)
                {
                    part = new DxfDBPoint(new GeoPoint3(wire.Point.X, wire.Point.Y, wire.Point.Z));
                }
                else
                {
                    DxfCurve curve = DxfRegionShape.ToEntity(
                        wire.Curve,
                        wire.IsPlanar || wire.Curve.IsLine ? wire.FaceNormal : wire.Curve.Normal
                    );

                    if (wire.IsPlanar && curve is DxfLine line)
                    {
                        line.Normal = new GeoVector3(wire.FaceNormal.X, wire.FaceNormal.Y, wire.FaceNormal.Z);
                    }

                    part = curve;
                }

                GiveLook(part);
                parts.Add(part);
            }

            return parts.AsReadOnly();
        }

        private T ReadAcis<T>(Func<byte[], T> fromSab, Func<IReadOnlyList<string>, T> fromSat)
            where T : class
        {
            List<string> lines = SatLines(out bool binary);

            if (binary)
            {
                byte[] sab = SabOfRegion();
                return sab == null ? null : fromSab(sab);
            }

            return lines.Count == 0 ? null : fromSat(lines);
        }

        /// <summary>Whether the body holds ACIS data: lines of SAT, or a SAB its data store or the copy has.</summary>
        internal bool HasAcisData
        {
            get
            {
                List<string> lines = SatLines(out bool binary);
                return binary ? SabOfRegion() != null : lines.Count > 0;
            }
        }

        /// <summary>The SAB of the data store under the handle of a body in a drawing; null for any other entity, and a body in text.</summary>
        internal byte[] StoredSab() => IsAcisBody(DxfName) ? SabOfRegion() : null;

        /// <summary>Gives a body taken out of its place the SAB it had there, to be written where it is added next.</summary>
        internal void Carry(byte[] sab, string version)
        {
            _pendingSab = sab;
            _madeFor = version;
            _copied = true;
        }

        // The SAT lines of the modeler's data, deciphered, or none and binary where the record names data of the store (2).
        private List<string> SatLines(out bool binary)
        {
            var lines = new List<string>();
            var line = new StringBuilder();
            binary = false;
            bool hasMarker = false;
            bool inModeler = false;

            foreach (DxfTypedValue group in GetOwnGroups(0))
            {
                if (group.TypeCode == 100)
                {
                    hasMarker = true;
                    inModeler = string.Equals(group.Value.Trim(), "AcDbModelerGeometry", StringComparison.Ordinal);
                    continue;
                }

                if (hasMarker && !inModeler)
                {
                    continue;
                }

                if (group.TypeCode == 2)
                {
                    binary = true;
                }
                else if (group.TypeCode == 3 || group.TypeCode == 1)
                {
                    line.Append(group.Value);

                    if (group.TypeCode == 1)
                    {
                        lines.Add(Plain(line.ToString()));
                        line.Clear();
                    }
                }
            }

            return lines;
        }

        /// <summary>The SAB of a region of R2013 or R2018: from the data store of its file, or kept with it while it is in none.</summary>
        private byte[] SabOfRegion() => !IsResident && _pendingSab != null ? _pendingSab : Item.File.AcisData(Handle);

        /// <summary>The version of the drawing the ACIS data of the region is written for: its file's, or the one it was made or copied for.</summary>
        private string RegionVersion => IsResident ? Item.File.Version : _madeFor;

        /// <summary>
        /// Moves an entity of ACIS data. A REGION of flat faces the library reads is written anew: every edge and plane moved,
        /// the loops kept in their order, the data written as the drawing's version writes it, in place of the old (the SAT groups,
        /// or the record of the data store). Every other body, a REGION with a spline among them, keeps its records and is moved by
        /// its transform record (<see cref="DwgSat"/>), in the form and the version its data has; a 3DSOLID with its history
        /// pointer made nought. Of the four surfaces built from a profile, the matrices, vectors and curves their entity keeps
        /// are moved with the body.
        /// </summary>
        private void TransformBody(GeoTransform3 transform)
        {
            if (DxfOcsTransform.IsIdentity(transform))
            {
                return;
            }

            switch (DxfName)
            {
                case "REGION":
                    AcisBody body = ReadBody();

                    if (body != null)
                    {
                        WriteRegion(body.Transformed(transform), FormatToWrite(), false);
                        return;
                    }

                    // A region left empty (SetRegionShape(null)) has nothing to move, and AutoCAD 2021 moves it with no error.
                    if (IsEmptyRegion())
                    {
                        return;
                    }

                    break;
            }

            if (!DxfOcsTransform.IsUniform3D(transform))
            {
                throw new NotSupportedException(
                    "A "
                        + DxfName
                        + " is moved by a transformation that scales alike in every direction, as AutoCAD moves one (eCannotScaleNonUniformly): this one scales more one way than another or shears."
                );
            }

            // A surface built from a profile keeps the curves and matrices it was made by, moved with its body; they are
            // made before anything is written, so that one that cannot be moved leaves the surface as it was.
            string built = BuiltSurfaceClass();
            List<KeyValuePair<int, string>> data = built == null ? null : MovedSurfaceData(transform, built);
            List<string> lines = SatLines(out bool binary);

            if (binary)
            {
                byte[] sab = DwgSat.Moved(SabOfRegion(), transform) ?? throw NotMoved();

                if (!IsResident)
                {
                    _pendingSab = sab;
                }
                else if (!Item.File.SetAcisData(Handle, sab))
                {
                    throw NotMoved();
                }
            }
            else
            {
                var groups = new List<KeyValuePair<int, string>> { new KeyValuePair<int, string>(70, "1") };
                groups.AddRange(SatGroups(DwgSat.Moved(lines, transform) ?? throw NotMoved()));
                ReplaceModelerGroups(groups, null);
            }

            _madeShape = null;

            if (DxfName == "3DSOLID")
            {
                MoveHistory(transform);
            }

            if (data != null)
            {
                WriteSurfaceData(data, built);
            }

            double scale = new DwgEmbeddedCurve.Similarity(transform).Scale;

            // A turn scales by 1 but for its rounding.
            if (IsResident && Math.Abs(scale - 1.0) > 1E-12 && DxfName.EndsWith("SURFACE", StringComparison.Ordinal))
            {
                Item.File.ScaleSurfaceAction(Item, scale);
            }
        }

        // The history moves with its solid as AutoCAD 2021 moves it where every step can be moved (DxfSolidHistory.TryMove).
        // One that cannot is left out, taken from the drawing with its graph and nodes, and the solid names none, as one with
        // no history does.
        private void MoveHistory(GeoTransform3 transform)
        {
            string named = GetOwnGroups(0).FirstOrDefault(g => g.TypeCode == 350).Value?.Trim();

            if (named == null || named == "0")
            {
                return;
            }

            DxfSolidHistory history = IsResident ? Item.File.HistoryOf(named) : Item.CopiedHistory;

            if (history != null && history.TryMove(transform))
            {
                if (IsResident)
                {
                    Item.File.RewriteHistory(history);
                }

                return;
            }

            if (IsResident)
            {
                Item.File.RemoveHistory(named);
            }
            else
            {
                Item.CopiedHistory = null;
            }

            ReplaceGroups(0, new[] { 350 }, new KeyValuePair<int, string>(350, "0"));
        }

        // Whether a REGION holds data of no body: in the text form no line, in the binary form the header alone.
        private bool IsEmptyRegion()
        {
            List<string> lines = SatLines(out bool binary);

            if (!binary)
            {
                return lines.Count == 0;
            }

            byte[] sab = SabOfRegion();
            return sab != null && AcisReader.HasNoBody(sab);
        }

        private NotSupportedException NotMoved() =>
            new NotSupportedException(
                "The "
                    + DxfName
                    + " "
                    + (Handle ?? string.Empty)
                    + " has no ACIS data the library can move: none at all, or a body that is sheared or written before AutoCAD 2000."
            );

        // Leaves the data of a body of lines and arcs to be made when it is next read or saved, where the region's data is the
        // one it wrote last, so that its form is known: 500 boxes united one by one wrote 125,000 faces, and write 501.
        // A spline's data may not be writable, which is said at once. False where it has to be written now.
        private bool Deferred(AcisBody body, AcisFormat format)
        {
            if (
                !IsResident
                || _bodyStamp == null
                || _bodyBinary != format.Binary
                || !ReferenceEquals(BodyStamp(_bodyBinary), _bodyStamp)
                || HasSpline(body)
            )
            {
                return false;
            }

            DxfFile file = Item.File;
            // The stamp moves to the record made only where the body written is kept: a stamp given where none is kept would pass
            // the body read before the write for that of the record.
            Action<DxfFile.Rec> settled = made => _bodyStamp = _bodyStamp == null ? null : made.Bytes;

            if (format.Binary)
            {
                string date = CDate(DateTime.Now);
                Func<byte[]> sab = () => RegionData(body, format, new List<DxfTypedValue>(), date);

                if (!file.DeferAcisData(Item, Handle, sab, settled))
                {
                    return false;
                }
            }
            else
            {
                Func<List<KeyValuePair<int, string>>> lines = () =>
                {
                    var groups = new List<DxfTypedValue>();
                    RegionData(body, format, groups);
                    return groups
                        .Where(g => g.TypeCode == 1 || g.TypeCode == 3)
                        .Select(g => new KeyValuePair<int, string>(g.TypeCode, g.Value))
                        .ToList();
                };

                if (!file.DeferAcisLines(Item, lines, settled))
                {
                    return false;
                }
            }

            _madeShape = null;
            _bodyStamp = null;
            KeepWritten(body, format);
            return true;
        }

        private static bool HasSpline(AcisBody body) =>
            body == null || body.Faces.Any(f => f.Loops.Any(l => l.Curves.Any(c => c.IsSpline)));

        /// <summary>
        /// Writes the ACIS data of a body in the place of the entity's own, in a format of the drawing it is, or is made for. Where
        /// <paramref name="again"/> is false the data is of the version the entity has already (its GUID stays); where it is true
        /// the format is another, and the marker (70, or 290 and the GUID) is written anew with the data.
        /// </summary>
        private void WriteRegion(AcisBody body, AcisFormat format, bool again)
        {
            if (!again && Deferred(body, format))
            {
                return;
            }

            _bodyStamp = null;
            var written = new List<DxfTypedValue>();
            byte[] sab = RegionData(body, format, written);
            _madeShape = null;

            if (sab == null && !IsResident)
            {
                _pendingSab = null;
            }

            if (sab != null)
            {
                if (IsResident)
                {
                    if (!Item.File.SetAcisData(Handle, sab))
                    {
                        Item.File.AddAcisData(Handle, sab);
                    }
                }
                else
                {
                    _pendingSab = sab;
                }
            }

            bool hasBinary = false;

            if (sab != null && !again)
            {
                foreach (DxfTypedValue group in GetOwnGroups(0))
                {
                    if (group.TypeCode == 2)
                    {
                        hasBinary = true;
                        break;
                    }
                }

                if (hasBinary)
                {
                    KeepWritten(body, format);
                    return;
                }
            }

            bool rewriteAll = again || (sab != null && !hasBinary);
            var groups = new List<KeyValuePair<int, string>>();

            foreach (DxfTypedValue group in written)
            {
                // Where the data is of the form the entity has, only its lines are written anew: the marker and the GUID stay.
                if (rewriteAll || group.TypeCode == 1 || group.TypeCode == 3)
                {
                    groups.Add(new KeyValuePair<int, string>(group.TypeCode, group.Value));
                }
            }

            ReplaceGroups(0, rewriteAll ? new[] { 1, 2, 3, 70, 290 } : new[] { 1, 3 }, groups.ToArray());
            KeepWritten(body, format);
        }

        // The body just written, kept in place of a reading of it, where the data reads as the body: not one of splines, whose
        // data is written from another form, nor one of a curve that ends beside where the next starts, as a union can leave
        // two a few ten thousandths apart: the data holds one vertex there.
        private void KeepWritten(AcisBody body, AcisFormat format)
        {
            if (IsResident && body != null && ReadsAsItIs(body))
            {
                Keep(body, format.Binary);
            }
        }

        private static bool ReadsAsItIs(AcisBody body)
        {
            foreach (AcisFace face in body.Faces)
            {
                foreach (AcisLoop loop in face.Loops)
                {
                    IReadOnlyList<AcisCurve> curves = loop.Curves;

                    for (int i = 0; i < curves.Count; i++)
                    {
                        if (curves[i].IsSpline || curves[i].End.DistanceTo(curves[(i + 1) % curves.Count].Start) > 1E-9)
                        {
                            return false;
                        }
                    }
                }
            }

            return true;
        }

        /// <summary>A copy of a REGION keeps the data of the original, in a drawing of the version it came from: a record of its own for R2013 and R2018 (the copy's data is carried with it until it is added), a GUID of its own.</summary>
        private protected override void Copied(DxfEntity original)
        {
            if (!IsAcisBody(DxfName))
            {
                return;
            }

            var source = (DxfUnknownEntity)original;
            _copied = true;
            _madeFor = source.RegionVersion;
            byte[] sab = source.SabOfRegion();

            if (sab != null)
            {
                _pendingSab = (byte[])sab.Clone();
                ReplaceGroups(0, new[] { 2 }, new KeyValuePair<int, string>(2, Guid.NewGuid().ToString("B")));
            }
        }

        /// <summary>The SAT of a line as DXF holds it: each character but a space 0x9F less it, a caret followed by a space.</summary>
        internal static string Cipher(string line)
        {
            var text = new StringBuilder(line.Length + 8);

            foreach (char c in line)
            {
                char put = c > ' ' && c < 127 ? (char)(159 - c) : c;
                text.Append(put);

                if (put == '^')
                {
                    text.Append(' ');
                }
            }

            return text.ToString();
        }

        /// <summary>The SAT of a line from the value DXF holds: the caret and its space made one, the cipher undone.</summary>
        internal static string Plain(string value)
        {
            var text = new StringBuilder(value.Length);

            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                text.Append(c > ' ' && c < 127 ? (char)(159 - c) : c);

                if (c == '^' && i + 1 < value.Length && value[i + 1] == ' ')
                {
                    i++;
                }
            }

            return text.ToString();
        }

        /// <summary>A date as C's <c>ctime</c> writes it: <c>Fri Nov 13 08:05:36 2026</c>, the day's number padded by a space.</summary>
        internal static string CDate(DateTime when) =>
            when.ToString("ddd MMM ", CultureInfo.InvariantCulture)
            + when.Day.ToString(CultureInfo.InvariantCulture).PadLeft(2)
            + when.ToString(" HH:mm:ss yyyy", CultureInfo.InvariantCulture);

        /// <summary>
        /// Refuses a region made for another version of drawing than the block's; a body copied from a drawing of another
        /// version is given the data of the block's version instead (<see cref="Retarget"/>).
        /// </summary>
        internal override void Appending(DxfBlockTableRecord owner) => Retarget(owner.File.Version);

        /// <summary>
        /// Gives a body in no file the ACIS data of a version of drawing: a REGION written from the flat faces the copy holds,
        /// any other body (and a REGION of other faces) turned record for record, as a save in that version turns it: a
        /// cylinder of R2010 copied into a drawing of R2018 is given its binary data, the same 50 high and 30 in radius.
        /// </summary>
        /// <exception cref="ArgumentException">Thrown where the data cannot be that version's: the entity was made in code for
        /// another, its records cannot be turned, or the version has no ACIS data the library writes (R14 and before).</exception>
        internal void Retarget(string version)
        {
            if (_madeFor == null || string.Equals(_madeFor, version, StringComparison.Ordinal))
            {
                return;
            }

            // Made before anything is written, so that a surface whose curves cannot be turned is left as it was.
            List<KeyValuePair<int, string>> curves = _copied ? RetargetedSurfaceData(version) : null;
            AcisFormat format = _copied ? AcisFormat.For(version) : null;
            bool region = DxfName == "REGION";

            // Written from its flat faces, a REGION is all there; a solid or a surface so written would have lost its volume.
            if (format == null || !(region ? Rewritten(format) || Turned(format) : Turned(format)))
            {
                if (_copied && !HasAcisData)
                {
                    throw new ArgumentException(
                        "The "
                            + DxfName
                            + " was copied for a drawing of "
                            + _madeFor
                            + ", and has no ACIS data to give a drawing of "
                            + (version ?? "no version")
                            + "."
                    );
                }

                throw new ArgumentException(
                    "The "
                        + (region ? "region" : DxfName)
                        + " "
                        + (region ? "was made" : "was copied")
                        + " for a drawing of "
                        + _madeFor
                        + ", whose ACIS data is not that of "
                        + (version ?? "this drawing")
                        + (region ? ": make it for the drawing it is added to." : ", and cannot be turned into it.")
                );
            }

            if (curves != null)
            {
                WriteSurfaceData(curves, BuiltSurfaceClass());
            }

            _madeFor = version;
        }

        // The data written anew from the body, where it is flat faces the library reads.
        private bool Rewritten(AcisFormat format)
        {
            AcisBody body = ReadBody();

            if (body == null)
            {
                return false;
            }

            WriteRegion(body, format, true);
            return true;
        }

        // The groups of AcDbModelerGeometry written anew (those given; none keeps what is there), a surface's own groups after
        // it left as they are, though they use the same codes. A solid (history not null) is given its history, 0 for none, as
        // a save from R2007 writes it, or has the subclass taken out: AutoCAD 2021 reads no R2004 solid with it.
        private void ReplaceModelerGroups(List<KeyValuePair<int, string>> groups, bool? history)
        {
            IReadOnlyList<DxfTypedValue> own = GetOwnGroups(0);
            int marker = 0;

            while (marker < own.Count && !(own[marker].TypeCode == 100 && own[marker].Value == "AcDbModelerGeometry"))
            {
                marker++;
            }

            int end = marker + 1;

            while (end < own.Count && own[end].TypeCode != 100)
            {
                end++;
            }

            bool held = own.Any(g => g.TypeCode == 100 && g.Value == "AcDb3dSolid");
            bool add = history == true && !held;
            bool take = history == false && held;

            if (marker >= own.Count || (groups.Count == 0 && !add && !take))
            {
                return;
            }

            var written = new List<KeyValuePair<int, string>>(groups);
            var codes = new HashSet<int>();
            bool solid = false;

            for (int i = marker + 1; i < own.Count; i++)
            {
                codes.Add(own[i].TypeCode);

                if (i >= end)
                {
                    solid = own[i].TypeCode == 100 ? own[i].Value == "AcDb3dSolid" : solid;
                }

                if ((i >= end || groups.Count == 0) && !(take && solid))
                {
                    written.Add(new KeyValuePair<int, string>(own[i].TypeCode, own[i].Value));
                }
            }

            if (add)
            {
                int at = groups.Count > 0 ? groups.Count : end - marker - 1;
                written.Insert(at, new KeyValuePair<int, string>(100, "AcDb3dSolid"));
                written.Insert(at + 1, new KeyValuePair<int, string>(350, "0"));
                codes.Add(100);
                codes.Add(350);
            }

            ReplaceGroups(0, codes, written.ToArray());
        }

        // The data turned record for record, the entity's marker and lines, or GUID, written for the form; false where the
        // records cannot be turned. Text of another version that stays as it is, a newer drawing reads.
        private bool Turned(AcisFormat format)
        {
            byte[] sab = null;
            List<string> lines = SatLines(out bool binary);

            if (binary)
            {
                sab = SabOfRegion();

                if (sab == null)
                {
                    return false;
                }
            }
            else if (lines.Count == 0)
            {
                return false;
            }

            var groups = new List<KeyValuePair<int, string>>();

            if (format.Binary)
            {
                if (!binary)
                {
                    DxfVersionConverter.TurnBody(null, lines, format, out sab, out _);

                    if (sab == null)
                    {
                        return false;
                    }

                    groups.Add(new KeyValuePair<int, string>(290, "1"));
                    groups.Add(new KeyValuePair<int, string>(2, Guid.NewGuid().ToString("B")));
                }

                // The SAB of R2013 and R2018 stays as it is, as a save between them keeps it.
                _pendingSab = sab;
            }
            else
            {
                DxfVersionConverter.TurnBody(sab, lines, format, out _, out List<string> made);

                if (made == null && binary)
                {
                    return false;
                }

                if (made != null)
                {
                    groups.Add(new KeyValuePair<int, string>(70, "1"));
                    groups.AddRange(SatGroups(made));
                }

                _pendingSab = null;
            }

            ReplaceModelerGroups(groups, DxfName == "3DSOLID" ? format.Version >= 21200 : (bool?)null);
            _madeShape = null;
            return true;
        }

        /// <summary>A region of R2013 or R2018 is given its record in the data store of the file, under its handle.</summary>
        internal override void Appended(bool madeInCode)
        {
            if (_pendingSab != null)
            {
                Item.File.AddAcisData(Handle, _pendingSab);
                _pendingSab = null;
            }
        }
    }
}
