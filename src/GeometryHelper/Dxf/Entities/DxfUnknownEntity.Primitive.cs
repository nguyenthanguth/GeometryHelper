using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Export;
using GeometryHelper.Geometry;
using GeometryHelper.Internal;

namespace GeometryHelper.Dxf
{
    /// <content>
    /// The primitive of a 3DSOLID, read from its history and made again. The history of a solid that is still a primitive is
    /// one node of its kind: a matrix that places the body (its origin the centre of the body's bounding box, of a sphere and a
    /// torus their centre) and the sizes. AutoCAD 2021 makes the body again from them when a size is set, and keeps the base
    /// where it was.
    /// </content>
    public sealed partial class DxfUnknownEntity
    {
        /// <summary>
        /// Gets the primitive a 3DSOLID was made as and still is, from its history: a box, wedge, cylinder, cone, sphere,
        /// torus or pyramid and its sizes, as AutoCAD 2021's properties <c>SolidType</c>, <c>Length</c>, <c>Height</c>,
        /// <c>SolidPosition</c> and the rest give them. Null for an entity that is no 3DSOLID, for a solid with no history (one
        /// drawn with <c>SOLIDHIST</c> 0, or cleared by <c>BREP</c>) and for one that is no longer a primitive: a union, a
        /// filleted box, an extrusion.
        /// </summary>
        /// <returns>The primitive, a new object on each call, or null.</returns>
        public DxfSolidPrimitive GetSolidPrimitive() =>
            PrimitiveHistory() is DxfSolidHistory history ? ReadPrimitive(history, out _) : null;

        /// <summary>
        /// Gives a primitive solid the sizes, position and history switches of <paramref name="primitive"/>: the body is made
        /// again as AutoCAD 2021 makes it (a box 10 by 20 by 30 set 40 high stands on the same base, 40 high), turned as it
        /// stood, and the history says the same. Handle, layer and look are kept. Only the switches changed, the body is left
        /// as it is.
        /// </summary>
        /// <param name="primitive">The primitive, from <see cref="GetSolidPrimitive"/> of a solid of the same kind.</param>
        /// <exception cref="ArgumentNullException">Thrown when the primitive is null.</exception>
        /// <exception cref="ArgumentException">Thrown for a primitive of another kind than the solid's, or a position that is not finite.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the entity is not a primitive solid (<see cref="GetSolidPrimitive"/> gives null).</exception>
        /// <exception cref="NotSupportedException">Thrown when the drawing is of a version whose solids are not written, or the body cannot be placed.</exception>
        public void SetSolidPrimitive(DxfSolidPrimitive primitive)
        {
            if (primitive == null)
            {
                throw new ArgumentNullException(nameof(primitive));
            }

            DxfSolidHistory history = PrimitiveHistory()
                ?? throw new InvalidOperationException("The " + DxfName + " is not a primitive solid with a history.");
            DxfSolidPrimitive old = ReadPrimitive(history, out double[] matrix)
                ?? throw new InvalidOperationException("The history of the solid is not readable.");

            if (old.SolidType != primitive.SolidType)
            {
                throw new ArgumentException(
                    "A " + old.SolidType + " is not made a " + primitive.SolidType + ".",
                    nameof(primitive)
                );
            }

            GeoPoint3 at = primitive.SolidPosition;

            if (!Guard.IsFinite(at.X) || !Guard.IsFinite(at.Y) || !Guard.IsFinite(at.Z))
            {
                throw new ArgumentException("The position of a solid is finite.", nameof(primitive));
            }

            // A height set below nought turns the solid over from what it was.
            bool turned = primitive.Flip;
            bool same =
                !turned
                && old.A == primitive.A
                && old.B == primitive.B
                && old.C == primitive.C
                && old.D == primitive.D
                && old.Sides == primitive.Sides
                && old.SolidPosition.Equals(at);

            if (!same && !primitive.IsSound)
            {
                throw new InvalidOperationException("The history of the solid holds a size that is not above nought.");
            }

            if (!same)
            {
                if (turned)
                {
                    matrix[2] = -matrix[2];
                    matrix[6] = -matrix[6];
                    matrix[10] = -matrix[10];
                }

                double half = primitive.BodyHeight / 2.0;
                matrix[3] = at.X + matrix[2] * half;
                matrix[7] = at.Y + matrix[6] * half;
                matrix[11] = at.Z + matrix[10] * half;
                WriteSolidBody(primitive, matrix, Step(history));
            }

            WritePrimitive(history, primitive, same ? null : matrix);
            // The solid is turned over now: given again, the primitive does not turn it back.
            primitive.Flip = false;
        }

        // The history of a 3DSOLID where it is one step, a primitive.
        private DxfSolidHistory PrimitiveHistory()
        {
            if (DxfName != "3DSOLID")
            {
                return null;
            }

            string named = GetOwnGroups(0).FirstOrDefault(g => g.TypeCode == 350).Value?.Trim();

            if (named == null || named == "0")
            {
                return null;
            }

            DxfSolidHistory history = IsResident ? Item.File.HistoryOf(named) : Item.CopiedHistory;
            return history != null && history.Records.Count == 3 ? history : null;
        }

        private static DxfSolidPrimitive ReadPrimitive(DxfSolidHistory history, out double[] matrix)
        {
            matrix = null;
            DxfSolidHistory.Node node = history.Records[2];
            DxfSolidType type;
            int count;

            switch (node.Type)
            {
                case "ACSH_BOX_CLASS":
                    (type, count) = (DxfSolidType.Box, 3);
                    break;
                case "ACSH_WEDGE_CLASS":
                    (type, count) = (DxfSolidType.Wedge, 3);
                    break;
                case "ACSH_CYLINDER_CLASS":
                    (type, count) = (DxfSolidType.Cylinder, 4);
                    break;
                case "ACSH_CONE_CLASS":
                    (type, count) = (DxfSolidType.Cone, 4);
                    break;
                case "ACSH_SPHERE_CLASS":
                    (type, count) = (DxfSolidType.Sphere, 1);
                    break;
                case "ACSH_TORUS_CLASS":
                    (type, count) = (DxfSolidType.Torus, 2);
                    break;
                case "ACSH_PYRAMID_CLASS":
                    (type, count) = (DxfSolidType.Pyramid, 3);
                    break;
                default:
                    return null;
            }

            List<KeyValuePair<int, string>> groups = node.Groups;
            int place = groups.FindIndex(g => g.Key == 40);
            int after = groups.FindIndex(g => g.Key == 347);

            if (place < 0 || place + 16 > groups.Count || after < 0)
            {
                return null;
            }

            matrix = new double[12];

            for (int i = 0; i < 12; i++)
            {
                if (!Numbers.TryRead(groups[place + i].Value.Trim(), out matrix[i]))
                {
                    return null;
                }

                // DXF writes the codes from 50 in degrees.
                matrix[i] = i < 10 ? matrix[i] : matrix[i] * Math.PI / 180.0;
            }

            var numbers = new double[4];

            for (int i = 0; i < count; i++)
            {
                int code = 40 + i;
                int found = groups.FindIndex(after + 1, g => g.Key == code);

                if (found < 0 || !Numbers.TryRead(groups[found].Value.Trim(), out numbers[i]))
                {
                    return null;
                }
            }

            var primitive = new DxfSolidPrimitive(type)
            {
                A = numbers[0],
                B = numbers[1],
                C = numbers[2],
                D = numbers[3],
            };

            if (type == DxfSolidType.Pyramid)
            {
                int found = groups.FindIndex(after + 1, g => g.Key == 92);

                if (found < 0 || !int.TryParse(groups[found].Value.Trim(), out int sides) || sides < 3)
                {
                    return null;
                }

                primitive.Sides = sides;
            }

            double half = primitive.BodyHeight / 2.0;
            primitive.SolidPosition = new GeoPoint3(
                matrix[3] - matrix[2] * half,
                matrix[7] - matrix[6] * half,
                matrix[11] - matrix[10] * half
            );
            primitive.ShowHistory = history.Records[0].Groups.Any(g => g.Key == 280 && g.Value.Trim() == "1");
            primitive.RecordHistory = history.Records[0].Groups.Any(g => g.Key == 281 && g.Value.Trim() == "1");
            return primitive;
        }

        private void WritePrimitive(DxfSolidHistory history, DxfSolidPrimitive primitive, double[] matrix)
        {
            List<KeyValuePair<int, string>> top = history.Records[0].Groups;

            void Put(List<KeyValuePair<int, string>> groups, int from, int code, string value)
            {
                int at = groups.FindIndex(Math.Max(from, 0), g => g.Key == code);

                if (at >= 0)
                {
                    groups[at] = new KeyValuePair<int, string>(code, value);
                }
            }

            Put(top, 0, 280, primitive.ShowHistory ? "1" : "0");
            Put(top, 0, 281, primitive.RecordHistory ? "1" : "0");
            List<KeyValuePair<int, string>> node = history.Records[2].Groups;

            if (matrix != null)
            {
                int place = node.FindIndex(g => g.Key == 40);

                for (int i = 0; i < 12; i++)
                {
                    double value = i < 10 ? matrix[i] : matrix[i] * 180.0 / Math.PI;
                    node[place + i] = new KeyValuePair<int, string>(40 + i, Numbers.Exact(value + 0.0));
                }

                int after = node.FindIndex(g => g.Key == 347) + 1;
                double[] numbers = { primitive.A, primitive.B, primitive.C, primitive.D };
                int count =
                    primitive.SolidType == DxfSolidType.Sphere ? 1
                    : primitive.SolidType == DxfSolidType.Torus ? 2
                    : primitive.SolidType == DxfSolidType.Cylinder || primitive.SolidType == DxfSolidType.Cone ? 4
                    : 3;

                for (int i = 0; i < count; i++)
                {
                    Put(node, after, 40 + i, Numbers.Exact(numbers[i]));
                }

                if (primitive.SolidType == DxfSolidType.Pyramid)
                {
                    Put(node, after, 92, primitive.Sides.ToString(CultureInfo.InvariantCulture));
                }
            }

            if (IsResident)
            {
                Item.File.RewriteHistory(history, true);
            }
        }

        // The number of the step in the history (92 of its node), which the body's faces, edges and vertices name.
        private static int Step(DxfSolidHistory history)
        {
            List<KeyValuePair<int, string>> groups = history.Records[2].Groups;
            int node = groups.FindIndex(g => g.Key == 100 && g.Value.Trim() == "AcDbShHistoryNode");
            int at = node < 0 ? -1 : groups.FindIndex(node, g => g.Key == 92);
            return at >= 0 && int.TryParse(groups[at].Value.Trim(), out int step) ? step : 1;
        }

        // The body made about the origin, then moved to where the history's matrix puts it, as the data of the drawing's version.
        private void WriteSolidBody(DxfSolidPrimitive primitive, double[] matrix, int step)
        {
            AcisFormat format = FormatToWrite();
            List<AcisRecord> records;

            switch (primitive.SolidType)
            {
                case DxfSolidType.Box:
                case DxfSolidType.Wedge:
                    records = AcisSolids.Box(
                        Math.Abs(primitive.A),
                        Math.Abs(primitive.B),
                        primitive.C,
                        primitive.SolidType == DxfSolidType.Wedge,
                        primitive.SolidType == DxfSolidType.Wedge && primitive.A < 0.0 != primitive.B < 0.0,
                        format,
                        step
                    );
                    break;
                case DxfSolidType.Cylinder:
                case DxfSolidType.Cone:
                    records = AcisSolids.Cone(primitive.B, primitive.C, primitive.D, primitive.A, format, step);
                    break;
                case DxfSolidType.Sphere:
                    records = AcisSolids.Sphere(primitive.A, format, step);
                    break;
                case DxfSolidType.Torus:
                    records = AcisSolids.Torus(primitive.A, primitive.B, format, step);
                    break;
                default:
                    records = AcisSolids.Pyramid(primitive.Sides, primitive.B, primitive.C, primitive.A, format, step);
                    break;
            }

            // A wedge of a length or a width below nought is the one above nought mirrored; the history keeps its matrix.
            double x = primitive.SolidType == DxfSolidType.Wedge && primitive.A < 0.0 ? -1.0 : 1.0;
            double y = primitive.SolidType == DxfSolidType.Wedge && primitive.B < 0.0 ? -1.0 : 1.0;
            var transform = new GeoTransform3(
                new double[,]
                {
                    { x * matrix[0], y * matrix[1], matrix[2], matrix[3] },
                    { x * matrix[4], y * matrix[5], matrix[6], matrix[7] },
                    { x * matrix[8], y * matrix[9], matrix[10], matrix[11] },
                    { 0.0, 0.0, 0.0, 1.0 },
                }
            );

            if (format.Binary)
            {
                byte[] made = AcisWriter.Sab(records, format, CDate(DateTime.Now));
                byte[] sab = DwgSat.Moved(made, transform) ?? throw NotMoved();

                if (!IsResident)
                {
                    _pendingSab = sab;
                }
                else if (!Item.File.SetAcisData(Handle, sab))
                {
                    Item.File.AddAcisData(Handle, sab);
                }

                // The entity keeps its GUID; touched so that the change is seen.
                ReplaceModelerGroups(new List<KeyValuePair<int, string>>(), null);
            }
            else
            {
                List<string> lines = DwgSat.Moved(AcisWriter.Sat(records, format), transform) ?? throw NotMoved();
                var written = new List<KeyValuePair<int, string>> { new KeyValuePair<int, string>(70, "1") };
                written.AddRange(SatGroups(lines));
                ReplaceModelerGroups(written, null);
            }

            _madeShape = null;
        }
    }
}
