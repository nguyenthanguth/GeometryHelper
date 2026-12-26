using System;
using System.Collections.Generic;
using System.Globalization;
using GeometryHelper.Dwg;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    public sealed partial class DxfUnknownEntity
    {
        // The class of each of the four surfaces built from a profile, whose own groups a transformation changes.
        private string BuiltSurfaceClass()
        {
            switch (DxfName)
            {
                case "EXTRUDEDSURFACE":
                    return "AcDbExtrudedSurface";
                case "REVOLVEDSURFACE":
                    return "AcDbRevolvedSurface";
                case "SWEPTSURFACE":
                    return "AcDbSweptSurface";
                case "LOFTEDSURFACE":
                    return "AcDbLoftedSurface";
                default:
                    return null;
            }
        }

        private int ClassAt(IReadOnlyList<DxfTypedValue> own, string name)
        {
            int at = 0;

            while (at < own.Count && !(own[at].TypeCode == 100 && own[at].Value.Trim() == name))
            {
                at++;
            }

            return at;
        }

        /// <summary>
        /// The groups of a surface's own class as a transformation leaves them, as AutoCAD 2021 does: the matrices of the
        /// entity and of its sweep and path composed with it, the sweep vector or the axis carried, and the curves it was
        /// made from written anew (<see cref="DwgEmbeddedCurve"/>). Nothing is written here.
        /// </summary>
        private List<KeyValuePair<int, string>> MovedSurfaceData(GeoTransform3 transform, string name)
        {
            IReadOnlyList<DxfTypedValue> own = GetOwnGroups(0);
            var by = new DwgEmbeddedCurve.Similarity(transform);
            var written = new List<KeyValuePair<int, string>>();

            // The codes of the matrices of the class, 16 groups each. The path matrix (47) of an extrusion has no path.
            int[] matrices =
                DxfName == "EXTRUDEDSURFACE" ? new[] { 40, 46 }
                : DxfName == "SWEPTSURFACE" ? new[] { 40, 41, 46, 47 }
                : DxfName == "REVOLVEDSURFACE" ? new[] { 42 }
                : new[] { 40 };
            int start = ClassAt(own, name);

            if (start >= own.Count)
            {
                throw NotMovedSurface("its data lack the groups of " + name);
            }

            written.Add(new KeyValuePair<int, string>(own[start].TypeCode, own[start].Value));
            int i = start + 1;

            while (i < own.Count && own[i].TypeCode != 100)
            {
                int code = own[i].TypeCode;

                if (Array.IndexOf(matrices, code) >= 0 && Run(own, i, code) >= 16)
                {
                    AddMoved(written, code, Matrix(own, i), transform);
                    i += 16;
                }
                else if (
                    code == 10
                    && i + 2 < own.Count
                    && (DxfName == "EXTRUDEDSURFACE" || DxfName == "REVOLVEDSURFACE")
                )
                {
                    // The sweep vector of an extrusion, the point of the axis of a revolution.
                    AddPoint(written, 10, Moved(own, i, transform, DxfName == "REVOLVEDSURFACE"));
                    i += 3;
                }
                else if (code == 11 && i + 2 < own.Count && DxfName == "REVOLVEDSURFACE")
                {
                    // In a mirror the axis turns over as well, so that the same angle still sweeps the same side.
                    double[] axis = Moved(own, i, transform, false);
                    AddPoint(written, 11, by.Mirrors ? new[] { -axis[0], -axis[1], -axis[2] } : axis);
                    i += 3;
                }
                else if (code >= 90 && code <= 92 && i + 2 < own.Count && own[i + 1].TypeCode != 100)
                {
                    i = AddMovedCurve(written, own, i, by);
                }
                else
                {
                    written.Add(new KeyValuePair<int, string>(code, own[i].Value));
                    i++;
                }
            }

            return written;
        }

        private static int Run(IReadOnlyList<DxfTypedValue> own, int at, int code)
        {
            int end = at;

            while (end < own.Count && end - at < 16 && own[end].TypeCode == code)
            {
                end++;
            }

            return end - at;
        }

        private double Value(DxfTypedValue group) =>
            Numbers.TryRead(group.Value.Trim(), out double value)
                ? value
                : throw NotMovedSurface("its group " + group.TypeCode + " is not a number");

        private double[] Matrix(IReadOnlyList<DxfTypedValue> own, int at)
        {
            var matrix = new double[16];

            for (int i = 0; i < 16; i++)
            {
                matrix[i] = Value(own[at + i]);
            }

            return matrix;
        }

        // A matrix of 16 values row by row, its moves in the fourth column, with the transformation after it.
        internal static void AddMoved(
            List<KeyValuePair<int, string>> written,
            int code,
            double[] matrix,
            GeoTransform3 transform
        )
        {
            var made = new double[16];

            for (int column = 0; column < 4; column++)
            {
                var vector = new GeoVector3(matrix[column], matrix[4 + column], matrix[8 + column]);
                double x,
                    y,
                    z;

                if (column < 3)
                {
                    GeoVector3 turned = transform.Transform(vector);
                    x = turned.X;
                    y = turned.Y;
                    z = turned.Z;
                }
                else
                {
                    GeoPoint3 moved = transform.Transform(new GeoPoint3(vector.X, vector.Y, vector.Z));
                    x = moved.X;
                    y = moved.Y;
                    z = moved.Z;
                }

                made[column] = x;
                made[4 + column] = y;
                made[8 + column] = z;
            }

            for (int i = 12; i < 16; i++)
            {
                made[i] = matrix[i];
            }

            foreach (double value in made)
            {
                written.Add(new KeyValuePair<int, string>(code, Numbers.Exact(value + 0.0)));
            }
        }

        private double[] Moved(IReadOnlyList<DxfTypedValue> own, int at, GeoTransform3 transform, bool point)
        {
            double x = Value(own[at]);
            double y = Value(own[at + 1]);
            double z = Value(own[at + 2]);

            if (point)
            {
                GeoPoint3 moved = transform.Transform(new GeoPoint3(x, y, z));
                return new[] { moved.X, moved.Y, moved.Z };
            }

            GeoVector3 turned = transform.Transform(new GeoVector3(x, y, z));
            return new[] { turned.X, turned.Y, turned.Z };
        }

        private static void AddPoint(List<KeyValuePair<int, string>> written, int code, double[] point)
        {
            for (int i = 0; i < 3; i++)
            {
                written.Add(new KeyValuePair<int, string>(code + (10 * i), Numbers.Exact(point[i] + 0.0)));
            }
        }

        // An embedded curve: its type under 90, 91 or 92, the count of its bits under 90 and the bits under 310.
        private int AddMovedCurve(
            List<KeyValuePair<int, string>> written,
            IReadOnlyList<DxfTypedValue> own,
            int at,
            DwgEmbeddedCurve.Similarity by
        )
        {
            int code = own[at].TypeCode;

            if (
                own[at + 1].TypeCode != 90
                || own[at + 2].TypeCode != 310
                || !int.TryParse(own[at].Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int type)
                || !int.TryParse(
                    own[at + 1].Value.Trim(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int bits
                )
            )
            {
                // A polyline of a kind AutoCAD converts when it next saves is kept as SAT text within the class.
                throw NotMovedSurface("it keeps a curve it was made from as ACIS text");
            }

            int end = at + 2;

            while (end < own.Count && own[end].TypeCode == 310)
            {
                end++;
            }

            // Under 91 a loft has its guides, which move as its cross sections do.
            bool path = code == 91 && DxfName == "SWEPTSURFACE";
            var run = new List<KeyValuePair<int, string>>();

            for (int i = at + 2; i < end; i++)
            {
                run.Add(new KeyValuePair<int, string>(310, own[i].Value));
            }

            byte[] data = DwgEmbeddedCurve.Bytes(run, 0, run.Count)
                ?? throw NotMovedSurface("the data of a curve it was made from are not hexadecimal");
            byte[] moved = DwgEmbeddedCurve.Moved(path, type, data, bits, RegionVersionSupports2013(), by)
                ?? throw NotMovedSurface(
                    "it keeps a curve of a kind (" + type + ") whose data the library does not read"
                );

            written.Add(new KeyValuePair<int, string>(code, own[at].Value));
            DwgEmbeddedCurve.AddData(written, moved);
            return end;
        }

        // The groups of a surface's own class, the curves among them in the layout of a version; null for an entity that
        // is none of the four surfaces or whose curves are as they are. Throws where one cannot be given the layout.
        private List<KeyValuePair<int, string>> RetargetedSurfaceData(string version)
        {
            string name = BuiltSurfaceClass();
            bool from2013 = RegionVersionSupports2013();
            bool to2013 = DwgEmbeddedCurve.Has2013Layout(version);

            if (name == null || from2013 == to2013)
            {
                return null;
            }

            IReadOnlyList<DxfTypedValue> own = GetOwnGroups(0);
            var section = new List<KeyValuePair<int, string>>();

            for (int i = ClassAt(own, name); i < own.Count && (section.Count == 0 || own[i].TypeCode != 100); i++)
            {
                section.Add(new KeyValuePair<int, string>(own[i].TypeCode, own[i].Value));
            }

            return DwgEmbeddedCurve.Retarget(section, from2013, to2013)
                ? section
                : throw new ArgumentException(
                    "The "
                        + DxfName
                        + " keeps a spline it was made from, through fit points with knots that a drawing of "
                        + version
                        + " has no form for."
                );
        }

        private bool RegionVersionSupports2013() =>
            DwgEmbeddedCurve.Has2013Layout(RegionVersion ?? DwgWriter.DefaultVersion);

        private NotSupportedException NotMovedSurface(string why) =>
            new NotSupportedException(
                (DxfName == "EXTRUDEDSURFACE" ? "An " : "A ")
                    + DxfName
                    + " is not moved: "
                    + why
                    + ". Move it in AutoCAD."
            );

        /// <summary>Writes the groups of a surface's own class that <see cref="MovedSurfaceData"/> gave.</summary>
        private void WriteSurfaceData(List<KeyValuePair<int, string>> data, string name)
        {
            IReadOnlyList<DxfTypedValue> own = GetOwnGroups(0);
            int marker = 0;

            while (marker < own.Count && !(own[marker].TypeCode == 100 && own[marker].Value == "AcDbModelerGeometry"))
            {
                marker++;
            }

            int start = ClassAt(own, name);
            int end = start + 1;

            while (end < own.Count && own[end].TypeCode != 100)
            {
                end++;
            }

            var written = new List<KeyValuePair<int, string>>();
            var codes = new HashSet<int>();

            for (int i = marker + 1; i < own.Count; i++)
            {
                codes.Add(own[i].TypeCode);

                if (i == start)
                {
                    written.AddRange(data);
                }
                else if (i < start || i >= end)
                {
                    written.Add(new KeyValuePair<int, string>(own[i].TypeCode, own[i].Value));
                }
            }

            ReplaceGroups(0, codes, written.ToArray());
        }
    }
}
