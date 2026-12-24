using System;
using System.Collections.Generic;
using System.Text;
using GeometryHelper.Dxf;

namespace GeometryHelper.Dwg
{
    internal sealed partial class DwgTranscoder
    {
        // What AutoCAD 2021 keeps in a DWG of R2000 for what that version has no place for, and gives back to the objects on
        // opening it (measured with drawings AutoCAD saved as R2000): the true colour and colour book of an entity, a layer
        // and a DBCOLOR, the gradient of a HATCH and the background of an MTEXT. A DXF is read as it stands, as AutoCAD reads
        // one: it keeps the data and shows the index.

        private const int NoIndex = 256;

        /// <summary>
        /// Gives the objects of a drawing of R2000 what its round-trip data keep for them, and takes the data out. A colour
        /// whose index a program changed since the saving is not given back, as AutoCAD does not: the index is the colour.
        /// </summary>
        private void TakeRoundTripData()
        {
            if (_version < 1015 || _version >= 1018)
            {
                return;
            }

            foreach (DwgObject one in _objects)
            {
                if (one.IsEntity)
                {
                    if (one.XDataIfAny != null)
                    {
                        TakeEntityColour(one);
                        TakeBackground(one);
                    }

                    if (one.XDictionary != 0 && one.Name == "HATCH")
                    {
                        TakeGradient(one);
                    }
                }
                else if (one.Name == "DBCOLOR" && one.XDataIfAny != null)
                {
                    TakeBookColour(one);
                }
                else if (one.XDictionary != 0 && one.Name == "LAYER")
                {
                    TakeLayerColour(one);
                }
            }
        }

        private static string Text(object value) =>
            value is byte[] bytes ? Encoding.UTF8.GetString(bytes) : value as string ?? string.Empty;

        /// <summary>The text of a name of a colour of a book as the file has it, for a group of DXF.</summary>
        private static bool Named(object value) => Text(value).Length > 0 && Text(value) != "$$NoName$$";

        // Where the groups of the application ACAD start that begin with the tag, followed by codes as given; -1 for none.
        private int DataOfAcad(List<DwgGroup> data, string tag, params int[] codes)
        {
            bool acad = false;

            for (int i = 0; i + codes.Length < data.Count; i++)
            {
                if (data[i].Code == 1001)
                {
                    acad = data[i].Value is DwgName name && NameOf(name.Handle) is byte[] found && IsAcad(found);
                }
                else if (acad && data[i].Code == 1000 && Text(data[i].Value) == tag)
                {
                    int j = 0;

                    while (j < codes.Length && data[i + 1 + j].Code == codes[j])
                    {
                        j++;
                    }

                    if (j == codes.Length)
                    {
                        return i;
                    }
                }
            }

            return -1;
        }

        // Takes a run of groups of extended data out, the application with it where it was all it held.
        private static void RemoveData(List<DwgGroup> data, int start, int count)
        {
            data.RemoveRange(start, count);

            if (start > 0 && data[start - 1].Code == 1001 && (start == data.Count || data[start].Code == 1001))
            {
                data.RemoveAt(start - 1);
            }
        }

        private static long Number(DwgGroup group) => group.IsWhole ? group.WholeValue : Convert.ToInt64(group.Value);

        /// <summary>
        /// <c>RTTcAl</c>: the flags and index of the colour as a short, the colour as a long (0xC2 and the red, green and
        /// blue) and the name of its colour of a book or <c>$$NoName$$</c>.
        /// </summary>
        private void TakeEntityColour(DwgObject entity)
        {
            List<DwgGroup> data = entity.XData;
            // There twice, AutoCAD takes the first.
            int at = DataOfAcad(data, "RTTcAl", 1070, 1071, 1000);

            if (at < 0)
            {
                return;
            }

            long colour = Number(data[at + 2]);
            List<DwgGroup> common = entity.Common;
            int index = common.FindIndex(g => g.Code == 62);
            int now = index < 0 ? NoIndex : (int)Number(common[index]);

            if ((colour >> 24 & 0xFF) == 0xC2 && ((int)Number(data[at + 1]) & 0x1FF) == now)
            {
                int after = index >= 0 ? index + 1 : common.FindIndex(g => g.Code == 6) + 1;
                common.Insert(after, DwgGroup.Whole(420, (int)(colour & 0xFFFFFF)));

                if (Named(data[at + 3].Value))
                {
                    common.Insert(after + 1, new DwgGroup(430, data[at + 3].Value));
                }
            }

            for (; at >= 0; at = DataOfAcad(data, "RTTcAl", 1070, 1071, 1000))
            {
                RemoveData(data, at, 4);
            }
        }

        /// <summary><c>DBColXD</c> of a DBCOLOR: the index, the colour and the name of its colour of a book.</summary>
        private void TakeBookColour(DwgObject book)
        {
            List<DwgGroup> data = book.XData;
            int at = DataOfAcad(data, "DBColXD", 1070, 1071, 1000);

            if (at < 0)
            {
                return;
            }

            long colour = Number(data[at + 2]);

            if ((colour >> 24 & 0xFF) != 0xC2)
            {
                return;
            }

            List<DwgGroup> body = book.Body;
            int index = body.FindIndex(g => g.Code == 62);

            // AutoCAD writes a DBCOLOR of R2000 with no colour of its own.
            if (index < 0)
            {
                index = body.FindIndex(g => g.Code == 100) + 1;
                body.Insert(index, DwgGroup.Whole(62, 0));
            }

            body[index] = DwgGroup.Whole(62, (int)Number(data[at + 1]) & 0x1FF);
            body.Insert(index + 1, DwgGroup.Whole(420, (int)(colour & 0xFFFFFF)));

            if (Named(data[at + 3].Value))
            {
                body.Insert(index + 2, new DwgGroup(430, data[at + 3].Value));
            }

            RemoveData(data, at, 4);
        }

        /// <summary>
        /// The XRECORD under <c>ACAD_XREC_ROUNDTRIP</c> in the extension dictionary of an object, the dictionary and where its
        /// entry stands; null where there is none.
        /// </summary>
        private DwgObject RoundTripRecordOf(DwgObject owner, out DwgObject dictionary, out int entry)
        {
            dictionary = Find(owner.XDictionary);
            entry = -1;

            if (dictionary == null || !dictionary.Decoded || dictionary.Name != "DICTIONARY")
            {
                return null;
            }

            List<DwgGroup> body = dictionary.Body;

            for (int i = 0; i + 1 < body.Count; i++)
            {
                if (
                    body[i].Code == 3
                    && Text(body[i].Value) == "ACAD_XREC_ROUNDTRIP"
                    && body[i + 1].Value is ulong handle
                )
                {
                    DwgObject record = Find(handle);

                    if (record == null || !record.Decoded || record.Name != "XRECORD")
                    {
                        return null;
                    }

                    entry = i;
                    return record;
                }
            }

            return null;
        }

        // Takes the runs of the XRECORD whose 102 begins so out of it, and leaves the record out of the DXF, and its dictionary,
        // where they held nothing else.
        private void Consume(DwgObject owner, DwgObject dictionary, int entry, DwgObject record, string tags)
        {
            bool taken = false;
            record.Body.RemoveAll(g =>
                taken = g.Code == 102 ? Text(g.Value).StartsWith(tags, StringComparison.Ordinal) : taken
            );

            if (record.Body.Exists(g => g.Code == 102))
            {
                return;
            }

            dictionary.Body.RemoveRange(entry, 2);
            _written.Add(record.Handle);

            if (!dictionary.Body.Exists(g => g.Code == 3))
            {
                _written.Add(dictionary.Handle);
                owner.XDictionary = 0;
            }
        }

        /// <summary>
        /// The colour of a layer: <c>COLORACI</c> and its index, <c>COLORTRUE</c> and the colour and, for a colour of a book,
        /// <c>COLORNAME</c> and its name.
        /// </summary>
        private void TakeLayerColour(DwgObject layer)
        {
            DwgObject record = RoundTripRecordOf(layer, out DwgObject dictionary, out int entry);

            if (record == null)
            {
                return;
            }

            List<DwgGroup> kept = record.Body;
            int aci = -1;
            long colour = 0;
            object name = null;

            for (int i = 0; i + 1 < kept.Count; i++)
            {
                if (kept[i].Code != 102)
                {
                    continue;
                }

                switch (Text(kept[i].Value))
                {
                    case "COLORACI":
                        aci = (int)Number(kept[i + 1]);
                        break;
                    case "COLORTRUE":
                        colour = Number(kept[i + 1]);
                        break;
                    case "COLORNAME":
                        name = kept[i + 1].Value;
                        break;
                }
            }

            if (aci < 0 || (colour >> 24 & 0xFF) != 0xC2)
            {
                return;
            }

            List<DwgGroup> body = layer.Body;
            int index = body.FindIndex(g => g.Code == 62);

            // The index of a layer that is off is below nought.
            if (index >= 0 && Math.Abs((int)Number(body[index])) == aci)
            {
                body.Insert(index + 1, DwgGroup.Whole(420, (int)(colour & 0xFFFFFF)));

                if (name != null)
                {
                    body.Insert(index + 2, new DwgGroup(430, name));
                }
            }

            Consume(layer, dictionary, entry, record, "COLOR");
        }

        /// <summary>
        /// The gradient of a HATCH, the bytes under <c>Gradient1</c>: their length, the version, 450, 451, 460, 461, 452, 462,
        /// 453, then for each colour 463 and the colour (its size, 1, 0xC2 and the red, green and blue, flags, the name and the
        /// book), and the name of the gradient, which a gradient of a colour of a book has under <c>Gradient4</c> instead. Given
        /// back whatever the index of the HATCH is, as AutoCAD 2021 does.
        /// </summary>
        private void TakeGradient(DwgObject hatch)
        {
            DwgObject record = RoundTripRecordOf(hatch, out DwgObject dictionary, out int entry);

            if (record == null)
            {
                return;
            }

            var parts = new Dictionary<string, List<byte>>(StringComparer.Ordinal);
            List<byte> part = null;

            foreach (DwgGroup group in record.Body)
            {
                if (group.Code == 102)
                {
                    string key = Text(group.Value);

                    if (key.StartsWith("Gradient", StringComparison.Ordinal))
                    {
                        parts[key] = part = new List<byte>();
                    }
                    else
                    {
                        part = null;
                    }
                }
                else if (part != null && (group.Code == 1004 || group.Code == 310))
                {
                    part.AddRange(Bytes(Text(group.Value)));
                }
            }

            if (!parts.TryGetValue("Gradient1", out List<byte> first))
            {
                return;
            }

            parts.TryGetValue("Gradient4", out List<byte> named);
            List<DwgGroup> gradient = Gradient(first.ToArray(), named?.ToArray(), hatch);

            if (gradient == null)
            {
                return;
            }

            // A HATCH an older program filled with a pattern since keeps it: AutoCAD 2021 leaves such a one with the pattern's
            // name and lines gone and no gradient either.
            if (hatch.Body.Exists(g => g.Code == 70 && Number(g) == 1))
            {
                hatch.Body.AddRange(gradient);
            }

            Consume(hatch, dictionary, entry, record, "Gradient");
        }

        private static byte[] Bytes(string hex)
        {
            var bytes = new byte[hex.Length / 2];

            for (int i = 0; i < bytes.Length; i++)
            {
                bytes[i] = (byte)(Digit(hex[2 * i]) << 4 | Digit(hex[2 * i + 1]));
            }

            return bytes;
        }

        private static int Digit(char c) => c <= '9' ? c - '0' : (c | 0x20) - 'a' + 10;

        // The groups of DXF of a gradient kept as bytes; null where the bytes are not one.
        private List<DwgGroup> Gradient(byte[] first, byte[] named, DwgObject hatch)
        {
            int at = 8;
            bool fits = true;

            int Int()
            {
                fits &= at + 4 <= first.Length;
                int value = fits ? BitConverter.ToInt32(first, at) : 0;
                at += 4;
                return value;
            }

            double Real()
            {
                fits &= at + 8 <= first.Length;
                double value = fits ? BitConverter.ToDouble(first, at) : 0.0;
                at += 8;
                return value;
            }

            int kind = Int();
            var groups = new List<DwgGroup>
            {
                DwgGroup.Whole(450, kind),
                DwgGroup.Whole(451, Int()),
                DwgGroup.Real(460, Real()),
                DwgGroup.Real(461, Real()),
                DwgGroup.Whole(452, Int()),
                DwgGroup.Real(462, Real()),
            };
            int count = Int();

            if (!fits || count < 0 || count > 2)
            {
                return null;
            }

            groups.Add(DwgGroup.Whole(453, count));

            for (int i = 0; i < count; i++)
            {
                double position = Real();
                int start = at;
                int size = Int();
                Int();
                int rgb = Int() & 0xFFFFFF;
                Int();
                byte[] name = Sized(first, ref at, ref fits);
                byte[] book = Sized(first, ref at, ref fits);

                if (!fits || size < 24 || size > first.Length - start)
                {
                    return null;
                }

                at = start + size;
                groups.Add(DwgGroup.Real(463, position));
                // AutoCAD 2021 writes 7 beside a white stop, whatever index the file's data names.
                int index = rgb == 0xFFFFFF ? 7 : AciOfStop(hatch, i) ?? DxfColor.OfRgb(rgb, null).ColorIndex;
                groups.Add(DwgGroup.Whole(63, index));
                groups.Add(DwgGroup.Whole(421, rgb));

                if (name.Length > 0 && book.Length > 0)
                {
                    groups.Add(new DwgGroup(431, DwgObjectReader.Join(book, name)));
                }
            }

            byte[] gradientName;

            if (named == null)
            {
                gradientName = Sized(first, ref at, ref fits);
            }
            else
            {
                int there = 8;
                gradientName = Sized(named, ref there, ref fits);
            }

            if (!fits)
            {
                return null;
            }

            groups.Add(new DwgGroup(470, gradientName));
            return groups;
        }

        // A text of the gradient's bytes: its length with the nought that ends it, then the text; nought for none.
        private static byte[] Sized(byte[] bytes, ref int at, ref bool fits)
        {
            fits &= at + 4 <= bytes.Length;
            int length = fits ? BitConverter.ToInt32(bytes, at) : 0;
            at += 4;
            fits &= length >= 0 && length <= bytes.Length - at;

            if (!fits || length == 0)
            {
                return Array.Empty<byte>();
            }

            var text = new byte[length - 1];
            Array.Copy(bytes, at, text, 0, length - 1);
            at += length;
            return text;
        }

        // The index of a colour of the gradient that was one: kept as extended data GradientColor1ACI and 2ACI.
        private int? AciOfStop(DwgObject hatch, int stop)
        {
            List<DwgGroup> data = hatch.XDataIfAny;

            for (int i = 0; data != null && i + 1 < data.Count; i++)
            {
                if (
                    data[i].Code == 1001
                    && data[i].Value is DwgName application
                    && data[i + 1].Code == 1070
                    && Text(NameOf(application.Handle))
                        .Equals(
                            stop == 0 ? "GradientColor1ACI" : "GradientColor2ACI",
                            StringComparison.OrdinalIgnoreCase
                        )
                )
                {
                    return (int)Number(data[i + 1]);
                }
            }

            return null;
        }

        /// <summary>
        /// The background of an MTEXT, <c>ACAD_MTEXT_BBRT</c> to <c>ACAD_MTEXT_BERT</c>: the flags (91), the scale (46), the
        /// colour (64, one number: 0xC2 and the red, green and blue, or 0xC3 and an index), the names (65, 66) and the
        /// transparency (442).
        /// </summary>
        private void TakeBackground(DwgObject mtext)
        {
            if (mtext.Name != "MTEXT")
            {
                return;
            }

            List<DwgGroup> data = mtext.XData;
            int begin = DataOfAcad(data, "ACAD_MTEXT_BBRT", 1070);
            int end = begin < 0 ? -1 : data.FindIndex(begin, g => g.Code == 1000 && Text(g.Value) == "ACAD_MTEXT_BERT");

            if (end < 0)
            {
                return;
            }

            DwgGroup? Of(int name)
            {
                for (int i = begin + 1; i + 1 < end; i++)
                {
                    if (data[i].Code == 1070 && Number(data[i]) == name)
                    {
                        return data[i + 1];
                    }
                }

                return null;
            }

            DwgGroup? flags = Of(91);
            DwgGroup? colour = Of(64);

            if (flags == null || colour == null)
            {
                return;
            }

            uint bits = unchecked((uint)Number(colour.Value));
            var made = new List<DwgGroup> { DwgGroup.Whole(90, (int)Number(flags.Value)) };

            if (bits >> 24 == 0xC2)
            {
                int rgb = (int)(bits & 0xFFFFFF);
                made.Add(DwgGroup.Whole(63, DxfColor.OfRgb(rgb, null).ColorIndex));
                made.Add(DwgGroup.Whole(421, rgb));
            }
            else
            {
                made.Add(
                    DwgGroup.Whole(
                        63,
                        bits >> 24 == 0xC0 ? 256
                            : bits >> 24 == 0xC1 ? 0
                            : (int)(bits & 0xFFFF)
                    )
                );
            }

            byte[] name = Of(65)?.Value as byte[];
            byte[] book = Of(66)?.Value as byte[];

            if (name?.Length > 0 && book?.Length > 0)
            {
                made.Add(new DwgGroup(431, DwgObjectReader.Join(book, name)));
            }

            DwgGroup? scale = Of(46);
            made.Add(DwgGroup.Real(45, scale == null ? 1.5 : Convert.ToDouble(scale.Value.Value)));
            DwgGroup? transparency = Of(442);
            made.Add(DwgGroup.Whole(441, transparency == null ? 0 : (int)Number(transparency.Value)));
            // Before the object embedded for the columns (101).
            int embedded = mtext.Body.FindIndex(g => g.Code == 101);
            mtext.Body.InsertRange(embedded < 0 ? mtext.Body.Count : embedded, made);
            RemoveData(data, begin, end - begin + 1);
        }
    }
}
