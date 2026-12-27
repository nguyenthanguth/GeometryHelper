using System;
using System.Collections.Generic;
using System.Globalization;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dwg
{
    /// <summary>
    /// The curve or point an extruded, revolved, lofted or swept surface keeps as what it was made from (its profile, cross
    /// sections, guides and path), in the bits DXF gives under 90 and 310, and moved by a transformation that scales alike,
    /// as AutoCAD 2021 moves it. The layouts were measured from AutoCAD's files: the bits are those of the entity's own data
    /// in a DWG, but that a line is two points and its normal, a circle and an arc have no thickness, and a helix has no
    /// spline; they are padded to a whole byte with the bits of CC.
    /// </summary>
    internal static class DwgEmbeddedCurve
    {
        private const int Arc = 17;
        private const int Circle = 18;
        private const int Line = 19;
        private const int Point = 27;
        private const int Ellipse = 35;
        private const int Spline = 36;
        private const int Polyline = 77;

        // A HELIX is of a class of the drawing's own, numbered from 500.
        private const int FirstClass = 500;

        /// <summary>
        /// Moves the data of an embedded entity of <paramref name="type"/>; the arcs of the path of a swept surface
        /// (<paramref name="path"/>) keep the way they run. Null where the type is not known, or the data written back
        /// unmoved are not the data given: nothing is then known of them.
        /// </summary>
        public static byte[] Moved(bool path, int type, byte[] data, int bits, bool r2013, Similarity by)
        {
            if (!Reads(type, data, bits, r2013))
            {
                return null;
            }

            try
            {
                return Rewritten(type, data, bits, r2013, r2013, by, path);
            }
            catch (FormatException)
            {
                return null;
            }
        }

        // Whether the data written back unmoved are the data given.
        private static bool Reads(int type, byte[] data, int bits, bool r2013)
        {
            if (bits < 0 || bits % 8 != 0 || bits / 8 > data.Length)
            {
                return false;
            }

            try
            {
                byte[] same = Rewritten(type, data, bits, r2013, r2013, null, false);

                if (same == null || same.Length != bits / 8)
                {
                    return false;
                }

                for (int i = 0; i < same.Length; i++)
                {
                    if (same[i] != data[i])
                    {
                        return false;
                    }
                }

                return true;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        /// <summary>Whether a version of drawing, as AC1027, writes the data of R2013 on.</summary>
        public static bool Has2013Layout(string version) => string.CompareOrdinal(version, "AC1027") >= 0;

        /// <summary>
        /// Gives the curves among the groups of a surface's class the layout of the data of R2013 on, or that of R2010 and
        /// before: they differ for a spline alone, which has flags and the choice of knots from R2013, as AutoCAD 2021
        /// writes it saved in either. R2010 has no choice of knots: an open spline through fit points by square roots or even
        /// knots goes to it as the control points and knots of that cubic, as AutoCAD 2021 saves it. False where one cannot
        /// be given the layout, such a spline that is closed or of another degree.
        /// </summary>
        public static bool Retarget(List<KeyValuePair<int, string>> groups, bool from2013, bool to2013)
        {
            if (from2013 == to2013)
            {
                return true;
            }

            for (int i = 0; i + 2 < groups.Count; i++)
            {
                int code = groups[i].Key;

                if (code < 90 || code > 92 || groups[i + 1].Key != 90 || groups[i + 2].Key != 310)
                {
                    continue;
                }

                int end = i + 2;

                while (end < groups.Count && groups[end].Key == 310)
                {
                    end++;
                }

                if (
                    !int.TryParse(
                        groups[i].Value.Trim(),
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out int type
                    )
                    || type != Spline
                )
                {
                    i = end - 1;
                    continue;
                }

                byte[] data = Bytes(groups, i + 2, end);

                if (
                    data == null
                    || !int.TryParse(
                        groups[i + 1].Value.Trim(),
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out int bits
                    )
                    || !Reads(type, data, bits, from2013)
                )
                {
                    return false;
                }

                byte[] made;

                try
                {
                    made = Rewritten(type, data, bits, from2013, to2013, null, false);
                }
                catch (FormatException)
                {
                    return false;
                }

                var written = new List<KeyValuePair<int, string>>();
                AddData(written, made);
                groups.RemoveRange(i + 1, end - i - 1);
                groups.InsertRange(i + 1, written);
                i += written.Count;
            }

            return true;
        }

        /// <summary>The bytes of a run of groups 310, or null where they are not hexadecimal.</summary>
        public static byte[] Bytes(IReadOnlyList<KeyValuePair<int, string>> groups, int from, int end)
        {
            var data = new List<byte>();

            for (int at = from; at < end; at++)
            {
                string hex = groups[at].Value.Trim();

                for (int i = 0; i + 1 < hex.Length; i += 2)
                {
                    if (
                        !byte.TryParse(
                            hex.Substring(i, 2),
                            NumberStyles.HexNumber,
                            CultureInfo.InvariantCulture,
                            out byte one
                        )
                    )
                    {
                        return null;
                    }

                    data.Add(one);
                }
            }

            return data.ToArray();
        }

        /// <summary>
        /// The count of the bits (90) and the data (310) of a curve: AutoCAD writes one byte of CC after the bytes of the
        /// bits, 127 bytes a group.
        /// </summary>
        public static void AddData(List<KeyValuePair<int, string>> groups, byte[] data)
        {
            groups.Add(new KeyValuePair<int, string>(90, (data.Length * 8).ToString(CultureInfo.InvariantCulture)));
            var all = new byte[data.Length + 1];
            data.CopyTo(all, 0);
            all[data.Length] = 0xCC;

            for (int from = 0; from < all.Length; from += 127)
            {
                string hex = BitConverter.ToString(all, from, Math.Min(127, all.Length - from)).Replace("-", "");
                groups.Add(new KeyValuePair<int, string>(310, hex));
            }
        }

        /// <summary>The data read and written again, moved where <paramref name="by"/> is given.</summary>
        private static byte[] Rewritten(
            int type,
            byte[] data,
            int bits,
            bool r2013,
            bool as2013,
            Similarity by,
            bool path
        )
        {
            var from = new DwgBitReader(data, 0, bits);
            var to = new DwgBitWriter();

            switch (type)
            {
                case Line:
                    WritePoint(to, Move(by, from.Point3()));
                    WritePoint(to, Move(by, from.Point3()));
                    WritePoint(to, Turn(by, from.Point3()));
                    break;
                case Circle:
                    WritePoint(to, Move(by, from.Point3()));
                    to.BitDouble(Stretch(by, from.BitDouble()));
                    WritePoint(to, Turn(by, from.Point3()));
                    break;
                case Arc:
                    MoveArc(from, to, by, path);
                    break;
                case Point:
                    MovePoint(from, to, by);
                    break;
                case Ellipse:
                    MoveEllipse(from, to, by, path);
                    break;
                case Spline:
                    MoveSpline(from, to, by, r2013, as2013);
                    break;
                case Polyline:
                    MovePolyline(from, to, by);
                    break;
                default:
                    if (type < FirstClass)
                    {
                        return null;
                    }

                    MoveHelix(from, to, by);
                    break;
            }

            // What is left is the padding.
            if (bits - from.Position >= 8)
            {
                return null;
            }

            for (long at = to.Position; (at & 7) != 0; at++)
            {
                to.Bit((0xCC & (0x80 >> (int)(at & 7))) != 0);
            }

            return to.ToArray();
        }

        private static void MoveArc(DwgBitReader from, DwgBitWriter to, Similarity by, bool path)
        {
            double[] centre = from.Point3();
            double radius = from.BitDouble();
            double[] normal = from.Point3();
            double start = from.BitDouble();
            double end = from.BitDouble();

            if (by != null)
            {
                GeoVector3 old = DxfEntity.UnitNormal(normal);
                bool mirrors = by.Mirrors;

                // A curve keeps its normal carried, and its ends change places in a mirror; a path keeps its ends, and its
                // normal turns over.
                GeoVector3 turned = Over(by.Direction(old), path && mirrors);
                // Unlike an ARC entity's, the centre kept here is in world coordinates; the angles are about the normal.
                var middle = new GeoPoint3(centre[0], centre[1], centre[2]);
                GeoPoint3 moved = by.Point(middle);

                double first = AngleMoved(by, old, turned, middle, radius, start);
                double last = AngleMoved(by, old, turned, middle, radius, end);
                bool swap = mirrors && !path;
                start = swap ? last : first;
                end = swap ? first : last;
                centre = new[] { moved.X, moved.Y, moved.Z };
                radius *= by.Scale;
                normal = new[] { turned.X, turned.Y, turned.Z };
            }

            WritePoint(to, centre);
            to.BitDouble(radius);
            WritePoint(to, normal);
            to.BitDouble(start);
            to.BitDouble(end);
        }

        // The angle about the new normal of where the transformation takes the point of the arc at an angle, from 0 to 2 pi.
        private static double AngleMoved(
            Similarity by,
            GeoVector3 old,
            GeoVector3 turned,
            GeoPoint3 middle,
            double radius,
            double angle
        )
        {
            GeoPoint3 centre = DxfEntity.WorldToOcs(old, middle);
            GeoPoint3 on = DxfEntity.OcsToWorld(
                old,
                new GeoPoint3(centre.X + (radius * Math.Cos(angle)), centre.Y + (radius * Math.Sin(angle)), centre.Z)
            );
            GeoPoint3 newCentre = DxfEntity.WorldToOcs(turned, by.Point(middle));
            GeoPoint3 newOn = DxfEntity.WorldToOcs(turned, by.Point(on));
            return Positive(Math.Atan2(newOn.Y - newCentre.Y, newOn.X - newCentre.X));
        }

        // A normal turned over, its zeros left without a sign.
        private static GeoVector3 Over(GeoVector3 normal, bool over) =>
            over ? new GeoVector3(0.0 - normal.X, 0.0 - normal.Y, 0.0 - normal.Z) : normal;

        private static double Positive(double angle) => angle < 0.0 ? angle + (2.0 * Math.PI) : angle;

        // AutoCAD moves where an embedded point is and leaves its normal and the angle of its marker as they were.
        private static void MovePoint(DwgBitReader from, DwgBitWriter to, Similarity by)
        {
            WritePoint(to, Move(by, from.Point3()));
            to.BitDouble(Stretch(by, from.BitDouble()));
            WritePoint(to, from.Point3());
            to.BitDouble(from.BitDouble());
        }

        // The centre, the normal and then the major axis, unlike an ELLIPSE entity's data.
        private static void MoveEllipse(DwgBitReader from, DwgBitWriter to, Similarity by, bool path)
        {
            double[] centre = from.Point3();
            double[] normal = from.Point3();
            double[] major = from.Point3();
            double ratio = from.BitDouble();
            double start = from.BitDouble();
            double end = from.BitDouble();

            if (by != null)
            {
                // The parameters stand: the normal turns over in a mirror, and the ellipse runs from the same end. Of a
                // whole ellipse that is a path AutoCAD only carries the normal, and it runs the other way round.
                bool whole = Math.Abs(end - start - (2.0 * Math.PI)) < 1E-9;
                GeoVector3 turned = Over(by.Direction(DxfEntity.UnitNormal(normal)), by.Mirrors && !(path && whole));
                normal = new[] { turned.X, turned.Y, turned.Z };
            }

            WritePoint(to, Move(by, centre));
            WritePoint(to, normal);
            WritePoint(to, Carry(by, major));
            to.BitDouble(ratio);
            to.BitDouble(start);
            to.BitDouble(end);
        }

        private static void MoveSpline(DwgBitReader from, DwgBitWriter to, Similarity by, bool r2013, bool as2013)
        {
            int scenario = from.BitLong();
            int flags = 0;
            int knots = 0;
            int written = scenario;
            bool refit = false;

            if (r2013)
            {
                flags = from.BitLong();
                knots = from.BitLong();
                scenario = (flags & 1) != 0 && knots != 15 ? 2 : 1;

                if (!as2013)
                {
                    // Before R2013 the fit points are by chord lengths: the flags of the method and of the use of knots
                    // alone can be left out. With square roots or even knots the spline goes as its control points.
                    refit = scenario == 2 && (knots == 1 || knots == 2) && (flags & ~9) == 0;
                    written = refit ? 1 : scenario;

                    if (scenario == 2 && !refit && (knots != 0 || (flags & ~9) != 0))
                    {
                        throw new FormatException("The knots of a spline have no form before R2013.");
                    }
                }
            }
            else if (as2013)
            {
                // AutoCAD writes the scenario as 1 from R2013, the flags telling which data follow.
                written = 1;
                flags = scenario == 2 ? 9 : 0;
                knots = scenario == 2 ? 0 : 15;
            }

            to.BitLong(written);

            if (as2013)
            {
                to.BitLong(flags);
                to.BitLong(knots);
            }

            int degree = from.BitLong();
            to.BitLong(degree);

            if (refit)
            {
                WriteAsControlPoints(from, to, by, degree, knots);
                return;
            }

            if (scenario == 2)
            {
                to.BitDouble(from.BitDouble());
                WritePoint(to, CarryTangent(by, from.Point3(), knots));
                WritePoint(to, CarryTangent(by, from.Point3(), knots));
                int fits = Count(from, from.BitLong());
                to.BitLong(fits);

                for (int i = 0; i < fits; i++)
                {
                    WritePoint(to, Move(by, from.Point3()));
                }

                return;
            }

            bool rational = from.Bit();
            to.Bit(rational);
            to.Bit(from.Bit());
            to.Bit(from.Bit());
            to.BitDouble(from.BitDouble());
            to.BitDouble(from.BitDouble());
            int knotCount = Count(from, from.BitLong());
            int count = Count(from, from.BitLong());
            bool weighted = from.Bit();
            to.BitLong(knotCount);
            to.BitLong(count);
            to.Bit(weighted);

            for (int i = 0; i < knotCount; i++)
            {
                to.BitDouble(from.BitDouble());
            }

            for (int i = 0; i < count; i++)
            {
                WritePoint(to, Move(by, from.Point3()));

                if (weighted)
                {
                    to.BitDouble(from.BitDouble());
                }
            }
        }

        // The data of a spline through fit points, after its degree, written as those of its control points: the cubic the
        // fit points, tangents and parameterisation give, open, with the knot and point tolerances AutoCAD 2021 writes.
        private static void WriteAsControlPoints(
            DwgBitReader from,
            DwgBitWriter to,
            Similarity by,
            int degree,
            int knots
        )
        {
            from.BitDouble();
            double[] start = CarryTangent(by, from.Point3(), knots);
            double[] end = CarryTangent(by, from.Point3(), knots);
            int fits = Count(from, from.BitLong());
            var points = new List<GeoPoint3>(fits);

            for (int i = 0; i < fits; i++)
            {
                double[] at = Move(by, from.Point3());
                points.Add(new GeoPoint3(at[0], at[1], at[2]));
            }

            DxfKnotParameterizationEnum parameters =
                knots == 1 ? DxfKnotParameterizationEnum.SqrtChord : DxfKnotParameterizationEnum.Uniform;

            if (
                degree != 3
                || !DxfNurbsEdit.InterpolateCubic(
                    points,
                    new GeoVector3(start[0], start[1], start[2]),
                    new GeoVector3(end[0], end[1], end[2]),
                    parameters,
                    out _,
                    out List<double> knotValues,
                    out List<GeoPoint3> controls
                )
            )
            {
                throw new FormatException("The knots of a spline have no form before R2013.");
            }

            to.Bit(false);
            to.Bit(false);
            to.Bit(false);
            to.BitDouble(1E-9);
            to.BitDouble(1E-10);
            to.BitLong(knotValues.Count);
            to.BitLong(controls.Count);
            to.Bit(false);

            foreach (double knot in knotValues)
            {
                to.BitDouble(knot);
            }

            foreach (GeoPoint3 control in controls)
            {
                WritePoint(to, new[] { control.X, control.Y, control.Z });
            }
        }

        private static void MovePolyline(DwgBitReader from, DwgBitWriter to, Similarity by)
        {
            int flags = from.BitShort();
            double width = (flags & 4) != 0 ? from.BitDouble() : 0.0;
            double elevation = (flags & 8) != 0 ? from.BitDouble() : 0.0;
            double thickness = (flags & 2) != 0 ? from.BitDouble() : 0.0;
            double[] normal = (flags & 1) != 0 ? from.Point3() : new[] { 0.0, 0.0, 1.0 };
            int count = Count(from, from.BitLong());
            int bulgeCount = (flags & 0x10) != 0 ? Count(from, from.BitLong()) : 0;
            int idCount = (flags & 0x400) != 0 ? Count(from, from.BitLong()) : 0;
            int widthCount = (flags & 0x20) != 0 ? Count(from, from.BitLong()) : 0;
            var points = new double[count][];

            for (int i = 0; i < count; i++)
            {
                points[i] = from.RawPoint2();
            }

            var bulges = new double[bulgeCount];

            for (int i = 0; i < bulgeCount; i++)
            {
                bulges[i] = from.BitDouble();
            }

            if (by != null)
            {
                GeoVector3 old = DxfEntity.UnitNormal(normal);
                GeoVector3 turned = by.Direction(old);
                double moved = 0.0;

                for (int i = 0; i < count; i++)
                {
                    GeoPoint3 world = DxfEntity.OcsToWorld(old, new GeoPoint3(points[i][0], points[i][1], elevation));
                    GeoPoint3 own = DxfEntity.WorldToOcs(turned, by.Point(world));
                    points[i] = new[] { own.X, own.Y };
                    // A turn leaves some 1E-14 of an elevation that is none, which AutoCAD does not write.
                    moved =
                        i == 0 && Math.Abs(own.Z) > 1E-12 * (1.0 + world.DistanceTo(default(GeoPoint3)))
                            ? own.Z
                            : moved;
                }

                for (int i = 0; i < bulgeCount && by.Mirrors; i++)
                {
                    bulges[i] = bulges[i] == 0.0 ? 0.0 : -bulges[i];
                }

                elevation = moved;
                width *= by.Scale;
                thickness *= by.Scale;
                normal = new[] { turned.X, turned.Y, turned.Z };

                // The flags name the values written, which a move may bring to their defaults or take from them.
                flags = (flags & ~0x0B) | (elevation != 0.0 ? 8 : 0) | (thickness != 0.0 ? 2 : 0);
                flags |= turned.X != 0.0 || turned.Y != 0.0 || turned.Z != 1.0 ? 1 : 0;
            }

            to.BitShort(flags);

            if ((flags & 4) != 0)
            {
                to.BitDouble(width);
            }

            if ((flags & 8) != 0)
            {
                to.BitDouble(elevation);
            }

            if ((flags & 2) != 0)
            {
                to.BitDouble(thickness);
            }

            if ((flags & 1) != 0)
            {
                WritePoint(to, normal);
            }

            to.BitLong(count);

            if ((flags & 0x10) != 0)
            {
                to.BitLong(bulgeCount);
            }

            if ((flags & 0x400) != 0)
            {
                to.BitLong(idCount);
            }

            if ((flags & 0x20) != 0)
            {
                to.BitLong(widthCount);
            }

            foreach (double[] point in points)
            {
                to.RawPoint2(point);
            }

            foreach (double bulge in bulges)
            {
                to.BitDouble(bulge);
            }

            for (int i = 0; i < idCount; i++)
            {
                to.BitLong(from.BitLong());
            }

            for (int i = 0; i < 2 * widthCount; i++)
            {
                to.BitDouble(Stretch(by, from.BitDouble()));
            }
        }

        private static void MoveHelix(DwgBitReader from, DwgBitWriter to, Similarity by)
        {
            to.BitLong(from.BitLong());
            to.BitLong(from.BitLong());
            WritePoint(to, Move(by, from.Point3()));
            WritePoint(to, Move(by, from.Point3()));
            WritePoint(to, Carry(by, from.Point3()));
            to.BitDouble(Stretch(by, from.BitDouble()));
            to.BitDouble(from.BitDouble());
            to.BitDouble(Stretch(by, from.BitDouble()));
            to.Bit(from.Bit() ^ (by != null && by.Mirrors));
            to.RawChar(from.RawChar());
        }

        // A count of values that are each two bits at least, so that damaged data ask for no more room than they have.
        private static int Count(DwgBitReader from, int count) =>
            count >= 0 && count <= from.Remaining / 2
                ? count
                : throw new FormatException("A count runs past the data.");

        private static double[] Move(Similarity by, double[] point)
        {
            if (by == null)
            {
                return point;
            }

            GeoPoint3 moved = by.Point(new GeoPoint3(point[0], point[1], point[2]));
            return new[] { moved.X, moved.Y, moved.Z };
        }

        // A vector carried, its length with it.
        private static double[] Carry(Similarity by, double[] vector)
        {
            if (by == null)
            {
                return vector;
            }

            GeoVector3 moved = by.Vector(new GeoVector3(vector[0], vector[1], vector[2]));
            return new[] { moved.X, moved.Y, moved.Z };
        }

        // The tangent at an end of a spline through fit points, its speed by the knots: scaled by 2.5, AutoCAD keeps the length
        // of one by chord lengths (0), makes one by their square roots (1) 1.58 times as long and one by even knots (2) 2.5 times.
        private static double[] CarryTangent(Similarity by, double[] tangent, int knots)
        {
            if (by == null)
            {
                return tangent;
            }

            double length =
                knots == 0 ? by.Scale
                : knots == 1 ? Math.Sqrt(by.Scale)
                : knots == 2 ? 1.0
                : throw new FormatException("The knots of a spline are of a kind not known.");
            double[] moved = Carry(by, tangent);
            return new[] { moved[0] / length, moved[1] / length, moved[2] / length };
        }

        // A unit vector turned.
        private static double[] Turn(Similarity by, double[] normal)
        {
            if (by == null)
            {
                return normal;
            }

            GeoVector3 turned = by.Direction(DxfEntity.UnitNormal(normal));
            return new[] { turned.X, turned.Y, turned.Z };
        }

        private static double Stretch(Similarity by, double length) => by == null ? length : length * by.Scale;

        private static void WritePoint(DwgBitWriter to, double[] point) => to.Point3(point);

        /// <summary>A transformation that scales alike in every direction.</summary>
        internal sealed class Similarity
        {
            private readonly GeoTransform3 _transform;

            public Similarity(GeoTransform3 transform)
            {
                _transform = transform;
                GeoVector3 x = transform.Transform(new GeoVector3(1.0, 0.0, 0.0));
                GeoVector3 y = transform.Transform(new GeoVector3(0.0, 1.0, 0.0));
                GeoVector3 z = transform.Transform(new GeoVector3(0.0, 0.0, 1.0));
                Scale = x.Length;
                Mirrors = x.TripleProduct(y, z) < 0.0;
            }

            public double Scale { get; }

            public bool Mirrors { get; }

            public GeoPoint3 Point(GeoPoint3 point) => _transform.Transform(point);

            public GeoVector3 Vector(GeoVector3 vector) => _transform.Transform(vector);

            // A minus zero a mirror leaves is made a zero, which takes two bits as AutoCAD writes it.
            public GeoVector3 Direction(GeoVector3 unit)
            {
                GeoVector3 turned = DxfOcsTransform.Normalized(_transform.Transform(unit));
                return new GeoVector3(turned.X + 0.0, turned.Y + 0.0, turned.Z + 0.0);
            }
        }
    }
}
