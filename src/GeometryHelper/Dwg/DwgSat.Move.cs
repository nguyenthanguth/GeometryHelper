using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dwg
{
    // A body moved where it stands in its data, SAT or SAB, by the transform record of each of its bodies: the transformation is
    // composed into the record, or a record is added after the last one where the body has none. Every other record is left byte
    // for byte, so no record the grammars do not place is needed, and no number of the geometry gathers error. The record holds
    // three rows (the images of the axes), a translation, a scale and three flags: a point p of the body stands at s (p R) + T.
    // AutoCAD 2021 writes a scale and a mirror into the geometry itself, but reads them of the record as it reads a turn, and
    // saves them back there: a box 60 by 40 by 30 given a scale of 2 in its record has the volume 576 000.
    internal static partial class DwgSat
    {
        /// <summary>
        /// The SAT in <paramref name="lines"/> with its bodies moved by a transformation that scales alike in every direction; null
        /// where the data is of before ACIS 4.00 (AutoCAD 2000), holds no body, or a transform record that shears or cannot be read.
        /// </summary>
        internal static List<string> Moved(IReadOnlyList<string> lines, GeoTransform3 transform)
        {
            if (lines.Count < 4)
            {
                return null;
            }

            var text = new StringBuilder();

            foreach (string line in lines)
            {
                text.Append(line).Append('\n');
            }

            string sat = text.ToString();
            int at = 0;

            if (!WholeOf(sat, ref at, out int version) || version < Acis4Version)
            {
                return null;
            }

            if (!WholeOf(sat, ref at, out int count) || !WholeOf(sat, ref at, out int roots))
            {
                return null;
            }

            if (!WholeOf(sat, ref at, out int flags))
            {
                return null;
            }

            // The records start after the three lines of the head.
            at = lines[0].Length + lines[1].Length + lines[2].Length + 3;
            var records = new List<List<RawToken>>();
            var starts = new List<int>();
            var ends = new List<int>();
            int last = sat.Length;

            while (true)
            {
                SkipSpace(sat, ref at);
                int start = at;
                List<RawToken> record = RecordOf(sat, ref at, out bool ended);

                if (record == null)
                {
                    // Words with no hash after them: the mark of the end, "End-of-ASM-data", where the data has one; any other
                    // is a record cut short, whose place a record added would take.
                    if (!IsEnd(sat.Substring(start)))
                    {
                        return null;
                    }

                    record = new List<RawToken>();
                }

                if (!ended || record.Count == 0 || IsEnd(record[0].Value))
                {
                    last = start;
                    break;
                }

                records.Add(record);
                starts.Add(start);
                ends.Add(at);
            }

            bool history = records.Count > 0 && records[0][0].Value == "asmheader";
            int own = history ? 3 : 1;
            int first = history ? 3 : 2;
            var replaced = new SortedDictionary<int, string>();
            var added = new List<string>();
            var done = new HashSet<int>();
            bool any = false;

            for (int i = 0; i < records.Count; i++)
            {
                List<RawToken> body = records[i];

                if (body[0].Value != "body")
                {
                    continue;
                }

                any = true;

                if (body.Count <= own + 3 || !IsPointer(body[own + 3]))
                {
                    return null;
                }

                int held = int.Parse(body[own + 3].Value.Substring(1), CultureInfo.InvariantCulture);
                var placement = new Placement();

                if (held >= 0)
                {
                    if (held >= records.Count || records[held][0].Value != "transform")
                    {
                        return null;
                    }

                    List<RawToken> record = records[held];

                    if (record.Count < first + 16 || record[first + 15].Value != "no_shear")
                    {
                        return null;
                    }

                    for (int n = 0; n < 13; n++)
                    {
                        if (!Real(record[first + n].Value, out double value))
                        {
                            return null;
                        }

                        placement.Values[n] = value;
                    }

                    if (!done.Add(held))
                    {
                        continue;
                    }
                }

                if (!placement.Move(transform))
                {
                    return null;
                }

                var written = new StringBuilder("transform $-1 ");

                if (history)
                {
                    written.Append("-1 ");
                }

                foreach (double value in placement.Values)
                {
                    written.Append(Number(value)).Append(' ');
                }

                written
                    .Append(placement.Rotates ? "rotate " : "no_rotate ")
                    .Append(placement.Reflects ? "reflect" : "no_reflect")
                    .Append(" no_shear #");

                if (held >= 0)
                {
                    replaced[held] = written.ToString();
                    continue;
                }

                body[own + 3] = new RawToken(
                    false,
                    "$" + (records.Count + added.Count).ToString(CultureInfo.InvariantCulture)
                );
                var rewritten = new StringBuilder();

                foreach (RawToken token in body)
                {
                    rewritten.Append(token.Value).Append(' ');
                }

                replaced[i] = rewritten.Append('#').ToString();
                added.Add(written.ToString());
            }

            if (!any)
            {
                return null;
            }

            var moved = new StringBuilder(sat.Length + 256);
            int copied = 0;

            foreach (KeyValuePair<int, string> one in replaced)
            {
                moved.Append(sat, copied, starts[one.Key] - copied).Append(one.Value);
                copied = ends[one.Key];
            }

            int close = records.Count > 0 ? ends[records.Count - 1] : last;
            moved.Append(sat, copied, close - copied);

            foreach (string record in added)
            {
                moved.Append('\n').Append(record);
            }

            moved.Append(sat, close, sat.Length - close);
            var made = new List<string>(moved.ToString().Split('\n'));
            made.RemoveAt(made.Count - 1);

            // A head that counts its records counts those added.
            if (added.Count > 0 && count > 0)
            {
                string counted = (count + added.Count).ToString(CultureInfo.InvariantCulture);
                made[0] =
                    string.Join(
                        " ",
                        version.ToString(CultureInfo.InvariantCulture),
                        counted,
                        roots.ToString(CultureInfo.InvariantCulture),
                        flags.ToString(CultureInfo.InvariantCulture)
                    )
                    + " "
                    + new string(' ', Math.Max(0, 11 - counted.Length));
            }

            return made;
        }

        private static bool IsEnd(string name) =>
            name.StartsWith("End-of-", StringComparison.Ordinal)
            || name.StartsWith("Begin-of-", StringComparison.Ordinal);

        /// <summary>
        /// The SAB in <paramref name="sab"/> with its bodies moved by a transformation that scales alike in every direction; null
        /// where it is not SAB, holds no body, or a transform record that shears or cannot be read.
        /// </summary>
        internal static byte[] Moved(byte[] sab, GeoTransform3 transform)
        {
            const int Start = 15 + 16;

            if (sab == null || sab.Length < Start)
            {
                return null;
            }

            var records = new List<SabRecord>();
            var record = new SabRecord { Start = Start };
            var name = new StringBuilder();
            int at = Start;

            while (at < sab.Length)
            {
                int from = at;
                byte tag = sab[at++];

                if (tag == 0x11)
                {
                    record.End = at;
                    records.Add(record);
                    record = new SabRecord { Start = at };
                    continue;
                }

                long size = Size(tag);

                if (size == -2)
                {
                    return null;
                }

                if (size == -1)
                {
                    int lengthBytes =
                        tag == 8 ? 2
                        : tag == 9 ? 4
                        : 1;

                    if (at + lengthBytes > sab.Length)
                    {
                        return null;
                    }

                    size =
                        lengthBytes == 1 ? sab[at]
                        : lengthBytes == 2 ? BitConverter.ToUInt16(sab, at)
                        : BitConverter.ToUInt32(sab, at);
                    at += lengthBytes;
                }

                if (size > sab.Length - at)
                {
                    return null;
                }

                if (tag == 0x0D || tag == 0x0E)
                {
                    name.Append(Encoding.ASCII.GetString(sab, at, (int)size));

                    if (tag == 0x0E)
                    {
                        name.Append('-');
                    }
                    else
                    {
                        record.Name = name.ToString();
                        name.Clear();
                        record.Values.Clear();

                        if (IsEnd(record.Name))
                        {
                            break;
                        }
                    }
                }
                else
                {
                    record.Values.Add(from);
                }

                at += (int)size;
            }

            // A record cut short, whose place a record added would take.
            if (name.Length > 0 || (record.Name.Length > 0 && !IsEnd(record.Name)))
            {
                return null;
            }

            // Where the records stop: at the mark of the end, or past the last one.
            int close = records.Count > 0 ? records[records.Count - 1].End : Start;
            bool history = records.Count > 0 && records[0].Name == "asmheader";
            int pointerAt = history ? 5 : 3;
            int first = history ? 2 : 1;
            var replaced = new SortedDictionary<int, byte[]>();
            var added = new List<byte[]>();
            var done = new HashSet<int>();
            bool any = false;

            for (int i = 0; i < records.Count; i++)
            {
                SabRecord body = records[i];

                if (body.Name != "body")
                {
                    continue;
                }

                any = true;

                if (body.Values.Count <= pointerAt || sab[body.Values[pointerAt]] != 0x0C)
                {
                    return null;
                }

                int held = BitConverter.ToInt32(sab, body.Values[pointerAt] + 1);
                var placement = new Placement();
                var written = new List<byte>(160);

                if (held >= 0)
                {
                    if (held >= records.Count || records[held].Name != "transform")
                    {
                        return null;
                    }

                    SabRecord stands = records[held];

                    if (stands.Values.Count < first + 8 || !Read(sab, stands, first, placement))
                    {
                        return null;
                    }

                    if (!done.Add(held))
                    {
                        continue;
                    }

                    // The name and what stands before the rows are kept as they are.
                    for (int b = stands.Start; b < stands.Values[first]; b++)
                    {
                        written.Add(sab[b]);
                    }
                }
                else
                {
                    written.Add(0x0D);
                    written.Add(9);
                    written.AddRange(Encoding.ASCII.GetBytes("transform"));
                    written.Add(0x0C);
                    Put(written, -1);

                    if (history)
                    {
                        written.Add(0x04);
                        Put(written, -1);
                    }
                }

                if (!placement.Move(transform))
                {
                    return null;
                }

                for (int n = 0; n < 12; n++)
                {
                    if (n % 3 == 0)
                    {
                        written.Add(0x14);
                    }

                    written.AddRange(BitConverter.GetBytes(placement.Values[n]));
                }

                written.Add(0x06);
                written.AddRange(BitConverter.GetBytes(placement.Values[12]));
                written.Add(placement.Rotates ? (byte)0x0A : (byte)0x0B);
                written.Add(placement.Reflects ? (byte)0x0A : (byte)0x0B);
                written.Add(0x0B);
                written.Add(0x11);

                if (held >= 0)
                {
                    replaced[records[held].Start] = written.ToArray();
                    continue;
                }

                var pointed = new byte[body.End - body.Start];
                Array.Copy(sab, body.Start, pointed, 0, pointed.Length);
                Array.Copy(
                    BitConverter.GetBytes(records.Count + added.Count),
                    0,
                    pointed,
                    body.Values[pointerAt] + 1 - body.Start,
                    4
                );
                replaced[body.Start] = pointed;
                added.Add(written.ToArray());
            }

            if (!any)
            {
                return null;
            }

            var moved = new List<byte>(sab.Length + 160);
            int copied = 0;

            void CopyTo(int to)
            {
                for (; copied < to; copied++)
                {
                    moved.Add(sab[copied]);
                }
            }

            foreach (KeyValuePair<int, byte[]> one in replaced)
            {
                CopyTo(one.Key);
                moved.AddRange(one.Value);
                copied = records.Find(r => r.Start == one.Key).End;
            }

            CopyTo(close);

            foreach (byte[] one in added)
            {
                moved.AddRange(one);
            }

            CopyTo(sab.Length);
            byte[] bytes = moved.ToArray();

            // A head that counts its records counts those added.
            int count = BitConverter.ToInt32(sab, 19);

            if (added.Count > 0 && count > 0)
            {
                Array.Copy(BitConverter.GetBytes(count + added.Count), 0, bytes, 19, 4);
            }

            return bytes;
        }

        // The rows, the translation and the scale of a transform record of SAB; false where it is not laid out as one or shears.
        private static bool Read(byte[] sab, SabRecord record, int first, Placement placement)
        {
            List<int> values = record.Values;

            if (values.Count < first + 8 || sab[values[first + 4]] != 0x06 || sab[values[first + 7]] != 0x0B)
            {
                return false;
            }

            for (int v = 0; v < 4; v++)
            {
                int vector = values[first + v];

                if (sab[vector] != 0x14)
                {
                    return false;
                }

                for (int n = 0; n < 3; n++)
                {
                    placement.Values[v * 3 + n] = BitConverter.ToDouble(sab, vector + 1 + n * 8);
                }
            }

            placement.Values[12] = BitConverter.ToDouble(sab, values[first + 4] + 1);
            return true;
        }

        private sealed class SabRecord
        {
            public int Start;
            public int End;
            public string Name = string.Empty;

            /// <summary>Where the tag of each value after the name stands.</summary>
            public readonly List<int> Values = new List<int>();
        }

        /// <summary>
        /// The numbers of a transform record, the identity to begin with: the images of the x, y and z axes (0 to 8), the
        /// translation (9 to 11) and the scale (12).
        /// </summary>
        private sealed class Placement
        {
            public readonly double[] Values = { 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1 };

            // With a scale, a turn by quarters or a mirror in a plane of the axes (their 45 degree planes among them) is said to
            // be no rotation: said to be one, AutoCAD 2021 gave a sweep along a closed ellipse or a fit spline no box at all, and
            // others a wrong one. A turn by any other angle with a scale it boxes wrongly either way (it writes both into the
            // geometry itself).
            public bool Rotates =>
                (
                    Values[0] != 1.0
                    || Values[1] != 0.0
                    || Values[2] != 0.0
                    || Values[3] != 0.0
                    || Values[4] != 1.0
                    || Values[5] != 0.0
                    || Values[6] != 0.0
                    || Values[7] != 0.0
                    || Values[8] != 1.0
                ) && !(Values[12] != 1.0 && SwapsAxes);

            // Whether each part of the rows is nought or one, either way round.
            private bool SwapsAxes
            {
                get
                {
                    for (int i = 0; i < 9; i++)
                    {
                        if (Values[i] != 0.0 && Math.Abs(Values[i]) != 1.0)
                        {
                            return false;
                        }
                    }

                    return true;
                }
            }

            public bool Reflects => Axis(0).TripleProduct(Axis(3), Axis(6)) < 0.0;

            private GeoVector3 Axis(int at) => new GeoVector3(Values[at], Values[at + 1], Values[at + 2]);

            /// <summary>
            /// Composes a transformation that scales alike after the record: its rows turned and mirrored, its translation moved,
            /// its scale multiplied. A move alone leaves the rows and the scale as they are, to the bit, so that 1 000 moves and
            /// their undoing give the numbers back. False where a number comes out that is none.
            /// </summary>
            public bool Move(GeoTransform3 transform)
            {
                GeoVector3 x = transform.Transform(new GeoVector3(1.0, 0.0, 0.0));
                GeoVector3 y = transform.Transform(new GeoVector3(0.0, 1.0, 0.0));
                GeoVector3 z = transform.Transform(new GeoVector3(0.0, 0.0, 1.0));
                double scale = x.Length;
                GeoPoint3 at = transform.Transform(new GeoPoint3(Values[9], Values[10], Values[11]));
                Values[9] = at.X;
                Values[10] = at.Y;
                Values[11] = at.Z;

                if (
                    x.X != 1.0
                    || x.Y != 0.0
                    || x.Z != 0.0
                    || y.X != 0.0
                    || y.Y != 1.0
                    || y.Z != 0.0
                    || z.X != 0.0
                    || z.Y != 0.0
                    || z.Z != 1.0
                )
                {
                    if (Math.Abs(scale - 1.0) < 1E-12)
                    {
                        scale = 1.0;
                    }

                    var rows = new GeoVector3[3];

                    for (int r = 0; r < 3; r++)
                    {
                        GeoVector3 row = Axis(r * 3);
                        rows[r] = x.Multiply(row.X).Add(y.Multiply(row.Y)).Add(z.Multiply(row.Z)).Multiply(1.0 / scale);
                    }

                    // Made square again, so that many turns gather no lean.
                    double hand = rows[0].TripleProduct(rows[1], rows[2]) < 0.0 ? -1.0 : 1.0;
                    GeoVector3 first = rows[0].Multiply(1.0 / rows[0].Length);
                    GeoVector3 second = rows[1].Add(first.Multiply(-rows[1].DotProduct(first)));
                    second = second.Multiply(1.0 / second.Length);
                    GeoVector3 third = first.CrossProduct(second).Multiply(hand);
                    GeoVector3[] square = { first, second, third };

                    for (int r = 0; r < 3; r++)
                    {
                        Values[r * 3] = Level(square[r].X);
                        Values[r * 3 + 1] = Level(square[r].Y);
                        Values[r * 3 + 2] = Level(square[r].Z);
                    }

                    Values[12] *= scale;

                    if (Math.Abs(Values[12] - 1.0) < 1E-12)
                    {
                        Values[12] = 1.0;
                    }
                }

                foreach (double value in Values)
                {
                    if (double.IsNaN(value) || double.IsInfinity(value))
                    {
                        return false;
                    }
                }

                return Values[12] > 0.0;
            }

            // A part of a unit axis that is nought or one but for the last bits of its sine, as after a turn of 90 degrees.
            private static double Level(double value) =>
                Math.Abs(value) < 1E-15 ? 0.0
                : Math.Abs(Math.Abs(value) - 1.0) < 1E-15 ? Math.Sign(value)
                : value;
        }
    }
}
