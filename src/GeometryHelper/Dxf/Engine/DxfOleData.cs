using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// The binary of an OLE2FRAME read, for <see cref="DxfOle2Frame"/>: AutoCAD's head of 128 bytes, then the compound file MFC's
    /// <c>COleClientItem::Serialize</c> writes, and what the streams of that file say of the object, as MS-OLEDS lays them out.
    /// </summary>
    /// <remarks>
    /// The head: the signature (two bytes, 0x80 0x55 in model space), the four corners upper left, upper right, lower right,
    /// lower left as twelve doubles (at 2), the natural width and height in hundredths of a millimetre (two u16 at 98), a u32
    /// (at 102), then MFC's 256, the item number, the aspect, the moniker flag (a u16), the drawing aspect and the length of
    /// the compound file (a u32 at 124); the compound file from 128.
    /// </remarks>
    internal static class DxfOleData
    {
        /// <summary>The bytes of the head: AutoCAD's 98, its natural size and u32, and MFC's 24.</summary>
        internal const int HeadSize = 128;

        /// <summary>The bytes of the head up to the end of its corners: the signature's 2 and the twelve doubles.</summary>
        internal const int CornersEnd = 98;

        private static readonly Guid StdOleLink = new Guid("00000300-0000-0000-C000-000000000046");
        private static readonly Guid FileMoniker = new Guid("00000303-0000-0000-C000-000000000046");
        private static readonly Guid ItemMoniker = new Guid("00000304-0000-0000-C000-000000000046");
        private static readonly Guid CompositeMoniker = new Guid("00000309-0000-0000-C000-000000000046");
        private static readonly Guid StaticMetafile = new Guid("00000315-0000-0000-C000-000000000046");
        private static readonly Guid StaticDib = new Guid("00000316-0000-0000-C000-000000000046");
        private static readonly Guid StaticEnhancedMetafile = new Guid("00000319-0000-0000-C000-000000000046");

        // A path of letters beyond ASCII is read a byte a letter: the code page of the machine that wrote it is not known.
        private static readonly Encoding Latin1 = Encoding.GetEncoding("iso-8859-1");

        /// <summary>The value of a hexadecimal digit, 0 to 15 for 0-9, A-F and a-f by the character, -1 for any other of the first 256.</summary>
        private static readonly sbyte[] HexValue = MakeHexValue();

        private static sbyte[] MakeHexValue()
        {
            var table = new sbyte[256];

            for (int c = 0; c < 256; c++)
            {
                table[c] = (sbyte)(
                    c >= '0' && c <= '9' ? c - '0'
                    : c >= 'A' && c <= 'F' ? c - 'A' + 10
                    : c >= 'a' && c <= 'f' ? c - 'a' + 10
                    : -1
                );
            }

            return table;
        }

        /// <summary>How many times the calling thread decoded the binary groups of a record with <see cref="Binary"/>; internal for tests.</summary>
        [ThreadStatic]
        internal static int BinaryReads;

        /// <summary>
        /// The bytes of the binary groups (310) of a record, in their order, as <see cref="DxfBinary.Bytes"/> reads each line; no
        /// more than <paramref name="limit"/> where it is not -1, as many lines read as give them.
        /// </summary>
        internal static byte[] Binary(IReadOnlyList<DxfTypedValue> groups, int limit)
        {
            BinaryReads++;
            long letters = 0;

            foreach (DxfTypedValue group in groups)
            {
                letters += group.TypeCode == 310 ? group.Value?.Length ?? 0 : 0;
            }

            var bytes = new byte[limit >= 0 ? Math.Min(limit, letters / 2) : letters / 2];
            int at = 0;

            foreach (DxfTypedValue group in groups)
            {
                if (at >= bytes.Length)
                {
                    break;
                }

                if (group.TypeCode != 310)
                {
                    continue;
                }

                string line = group.Value ?? string.Empty;
                int n = line.Length;
                int i = 0;

                // The line as pairs of digits, the common case: two table reads and one byte a pair, with no state kept between them.
                while (i + 1 < n && at < bytes.Length)
                {
                    char first = line[i];
                    char second = line[i + 1];
                    int high = first < 256 ? HexValue[first] : -1;
                    int low = second < 256 ? HexValue[second] : -1;

                    if ((high | low) < 0)
                    {
                        break;
                    }

                    bytes[at++] = (byte)((high << 4) | low);
                    i += 2;
                }

                // From a stray character on, one character at a time, a digit waiting for its pair; an odd last digit is dropped.
                int waiting = -1;

                for (; i < n && at < bytes.Length; i++)
                {
                    char c = line[i];
                    int digit = c < 256 ? HexValue[c] : -1;

                    if (digit < 0)
                    {
                        continue;
                    }

                    if (waiting < 0)
                    {
                        waiting = digit;
                    }
                    else
                    {
                        bytes[at++] = (byte)((waiting << 4) | digit);
                        waiting = -1;
                    }
                }
            }

            if (at < bytes.Length)
            {
                Array.Resize(ref bytes, at);
            }

            return bytes;
        }

        /// <summary>The name Windows gives the class of a static bitmap, AutoCAD's user type of a bitmap pasted.</summary>
        internal const string DibUserType = "Picture (Device Independent Bitmap)";

        /// <summary>
        /// Whether bytes are a .bmp a static picture can hold: a BITMAPFILEHEADER (BM) then a BITMAPINFOHEADER of 40 bytes or
        /// one of its later forms (52, 56, 108, 124), one plane of 1, 4, 8, 16, 24 or 32 bits a pixel, not compressed (BI_RGB,
        /// or BI_BITFIELDS for 16 and 32 bits), its pixels within the bytes; its size in pixels and its pixels a metre, 3 780
        /// (96 dots an inch) where it gives none. False, with the reason, for any other.
        /// </summary>
        internal static bool TryBitmap(
            byte[] bmp,
            out int across,
            out int up,
            out int perMetreX,
            out int perMetreY,
            out string why
        )
        {
            across = up = perMetreX = perMetreY = 0;
            why = null;

            if (bmp.Length < 54 || bmp[0] != (byte)'B' || bmp[1] != (byte)'M')
            {
                why = "a .bmp begins with BM and holds at least the 54 bytes of its headers";
                return false;
            }

            uint header = DxfCompoundFile.U32(bmp, 14);
            uint offBits = DxfCompoundFile.U32(bmp, 10);

            if (header != 40 && header != 52 && header != 56 && header != 108 && header != 124)
            {
                why = "its header of " + header + " bytes is not a BITMAPINFOHEADER of 40 bytes or a later form";
                return false;
            }

            int width = BitConverter.ToInt32(bmp, 18);
            int height = BitConverter.ToInt32(bmp, 22);
            int planes = BitConverter.ToUInt16(bmp, 26);
            int bits = BitConverter.ToUInt16(bmp, 28);
            uint compression = DxfCompoundFile.U32(bmp, 30);

            if (!(width > 0) || height == 0 || height == int.MinValue || planes != 1)
            {
                why =
                    "it is "
                    + width
                    + " by "
                    + height
                    + " pixels in "
                    + planes
                    + " planes, not one plane of some pixels";
                return false;
            }

            if (bits != 1 && bits != 4 && bits != 8 && bits != 16 && bits != 24 && bits != 32)
            {
                why = "its " + bits + " bits a pixel are not 1, 4, 8, 16, 24 or 32";
                return false;
            }

            if (compression != 0 && !(compression == 3 && (bits == 16 || bits == 32)))
            {
                why =
                    "it is compressed ("
                    + compression
                    + "), and a static picture holds a bitmap of its pixels as they are";
                return false;
            }

            long row = ((long)width * bits + 31) / 32 * 4;
            long absHeight = Math.Abs((long)height);
            long available = (long)bmp.Length - offBits;

            if (offBits < 14 + header || available < 0 || absHeight > available / row)
            {
                why =
                    "its pixels, "
                    + width
                    + " by "
                    + absHeight
                    + " from "
                    + offBits
                    + ", are not within its "
                    + bmp.Length
                    + " bytes";
                return false;
            }

            across = width;
            up = Math.Abs(height);
            int x = BitConverter.ToInt32(bmp, 38);
            int y = BitConverter.ToInt32(bmp, 42);
            perMetreX = x > 0 ? x : 3780;
            perMetreY = y > 0 ? y : 3780;
            return true;
        }

        /// <summary>
        /// The binary of a static picture of a bitmap, as AutoCAD 2021 writes one pasted in model space: its head (the signature
        /// 0x80 0x55, the corners upper left, upper right, lower right and lower left, the natural size in hundredths of a
        /// millimetre, each kept to 16 bits as AutoCAD keeps them, 1, then MFC's 256, item 1, aspect 0, no moniker, drawing
        /// aspect 1 and the length), then the compound file Windows' OLE saves a static bitmap in.
        /// </summary>
        internal static byte[] StaticPicture(byte[] bmp, GeoPoint3[] corners, int himetricWidth, int himetricHeight)
        {
            byte[] compound = DxfCompoundFileWriter.Write(
                StaticDib,
                new[]
                {
                    new KeyValuePair<string, byte[]>(
                        "\u0001Ole",
                        new byte[] { 0x01, 0x00, 0x00, 0x02, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }
                    ),
                    new KeyValuePair<string, byte[]>("\u0001CompObj", DibCompObj()),
                    new KeyValuePair<string, byte[]>("CONTENTS", bmp),
                }
            );

            var binary = new byte[HeadSize + compound.Length];
            binary[0] = 0x80;
            binary[1] = 0x55;

            for (int k = 0; k < 4; k++)
            {
                Array.Copy(BitConverter.GetBytes(corners[k].X), 0, binary, 2 + 24 * k, 8);
                Array.Copy(BitConverter.GetBytes(corners[k].Y), 0, binary, 10 + 24 * k, 8);
                Array.Copy(BitConverter.GetBytes(corners[k].Z), 0, binary, 18 + 24 * k, 8);
            }

            ushort clampedWidth = (ushort)Math.Max(0, Math.Min(ushort.MaxValue, himetricWidth));
            ushort clampedHeight = (ushort)Math.Max(0, Math.Min(ushort.MaxValue, himetricHeight));
            Array.Copy(BitConverter.GetBytes(clampedWidth), 0, binary, 98, 2);
            Array.Copy(BitConverter.GetBytes(clampedHeight), 0, binary, 100, 2);
            Array.Copy(BitConverter.GetBytes(1), 0, binary, 102, 4);
            Array.Copy(BitConverter.GetBytes(256), 0, binary, 106, 4);
            Array.Copy(BitConverter.GetBytes(1), 0, binary, 110, 4);
            Array.Copy(BitConverter.GetBytes(1), 0, binary, 120, 4);
            Array.Copy(BitConverter.GetBytes(compound.Length), 0, binary, 124, 4);
            compound.CopyTo(binary, HeadSize);
            return binary;
        }

        /// <summary>The <c>\1CompObj</c> stream of a static bitmap as Windows writes it (MS-OLEDS 2.3.8): the class, its user type, clipboard format 8 (CF_DIB) and its ProgID.</summary>
        private static byte[] DibCompObj()
        {
            var b = new List<byte>();
            b.AddRange(new byte[] { 0x01, 0x00, 0xFE, 0xFF, 0x03, 0x0A, 0x00, 0x00, 0xFF, 0xFF, 0xFF, 0xFF });
            b.AddRange(StaticDib.ToByteArray());
            byte[] user = Encoding.ASCII.GetBytes(DibUserType + "\0");
            b.AddRange(BitConverter.GetBytes(user.Length));
            b.AddRange(user);
            b.AddRange(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0x08, 0x00, 0x00, 0x00 });
            byte[] progId = Encoding.ASCII.GetBytes("StaticDib\0");
            b.AddRange(BitConverter.GetBytes(progId.Length));
            b.AddRange(progId);
            b.AddRange(new byte[] { 0xF4, 0x39, 0xB2, 0x71, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 });
            return b.ToArray();
        }

        /// <summary>
        /// The lines of binary given, written anew with the bytes they hold from the first replaced by <paramref name="bytes"/>,
        /// each line keeping its count of bytes and the case of its letters, so that a line those bytes are not in comes back as
        /// it was; null where a line holds anything but pairs of hexadecimal digits, which could not be written back as it was,
        /// or the lines hold fewer bytes than given.
        /// </summary>
        internal static string[] Patched(IReadOnlyList<string> lines, byte[] bytes)
        {
            var written = new string[lines.Count];
            int at = 0;

            for (int i = 0; i < lines.Count; i++)
            {
                string line = lines[i] ?? string.Empty;

                if (line.Length % 2 != 0 || Digits(line) != line.Length)
                {
                    return null;
                }

                bool lower = false;

                foreach (char c in line)
                {
                    lower |= c >= 'a' && c <= 'f';
                }

                string digits = lower ? "0123456789abcdef" : "0123456789ABCDEF";
                var text = new StringBuilder(line.Length);

                for (int k = 0; k < line.Length; k += 2)
                {
                    if (at < bytes.Length)
                    {
                        text.Append(digits[bytes[at] >> 4]).Append(digits[bytes[at] & 15]);
                        at++;
                    }
                    else
                    {
                        text.Append(line, k, 2);
                    }
                }

                written[i] = text.ToString();
            }

            return at < bytes.Length ? null : written;
        }

        /// <summary>The hexadecimal digits of a line of binary, each half a byte, as <see cref="Binary"/> reads them.</summary>
        internal static int Digits(string line)
        {
            int digits = 0;

            foreach (char c in line ?? string.Empty)
            {
                digits += (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F') || (c >= 'a' && c <= 'f') ? 1 : 0;
            }

            return digits;
        }

        /// <summary>
        /// The four corners of the head, upper left, upper right, lower right and lower left; false where the binary is too short
        /// to hold them or a coordinate is not a finite number.
        /// </summary>
        internal static bool TryCorners(byte[] binary, out GeoPoint3[] corners)
        {
            corners = null;

            if (binary.Length < CornersEnd)
            {
                return false;
            }

            var read = new GeoPoint3[4];

            for (int k = 0; k < 4; k++)
            {
                double x = BitConverter.ToDouble(binary, 2 + 24 * k);
                double y = BitConverter.ToDouble(binary, 10 + 24 * k);
                double z = BitConverter.ToDouble(binary, 18 + 24 * k);

                if (!Guard.IsFinite(x) || !Guard.IsFinite(y) || !Guard.IsFinite(z))
                {
                    return false;
                }

                read[k] = new GeoPoint3(x, y, z);
            }

            corners = read;
            return true;
        }

        /// <summary>
        /// The compound file after the head, as many bytes as the head counts (its u32 at 124), or those there are where it counts
        /// more; null where the binary holds no head.
        /// </summary>
        internal static byte[] CompoundBytes(byte[] binary)
        {
            if (binary.Length < HeadSize)
            {
                return null;
            }

            long counted = DxfCompoundFile.U32(binary, 124);
            var bytes = new byte[Math.Min(counted, binary.Length - HeadSize)];
            Array.Copy(binary, HeadSize, bytes, 0, bytes.Length);
            return bytes;
        }

        /// <summary>The compound file of the binary, read; null, with the reason, where there is none or it is damaged.</summary>
        internal static DxfCompoundFile Compound(byte[] binary, out string why)
        {
            if (binary.Length < HeadSize)
            {
                why = "the binary holds " + binary.Length + " bytes, fewer than its head of 128";
                return null;
            }

            long counted = DxfCompoundFile.U32(binary, 124);
            return DxfCompoundFile.Read(binary, HeadSize, (int)Math.Min(counted, binary.Length - HeadSize), out why);
        }

        /// <summary>
        /// The kind of the object, as MFC's <c>COleClientItem::GetType</c> finds it: a link where its storage is of the class of a
        /// link (<c>CLSID_StdOleLink</c>) or its <c>\1Ole</c> stream says it is linked; static where it is of a class of a static
        /// picture (DIB, metafile, enhanced metafile); embedded otherwise.
        /// </summary>
        internal static DxfOle2FrameItemType TypeOf(DxfCompoundFile file)
        {
            byte[] ole = file.Stream("\u0001Ole", out _);

            if (
                file.RootClassId == StdOleLink
                || (ole != null && ole.Length >= 8 && (DxfCompoundFile.U32(ole, 4) & 1) != 0)
            )
            {
                return DxfOle2FrameItemType.Link;
            }

            return PictureOf(file.RootClassId) != DxfOlePictureFormat.None
                ? DxfOle2FrameItemType.Static
                : DxfOle2FrameItemType.Embedded;
        }

        /// <summary>
        /// The user type of the object: of a static picture, the name of its class, as AutoCAD 2021 asks Windows' registry for
        /// it; of another, as its <c>\1CompObj</c> stream (MS-OLEDS 2.3.8) gives it, its Unicode user type where it has one, else
        /// its ANSI one where it is of letters of ASCII; null where the stream gives neither, or gives an empty one.
        /// </summary>
        internal static string UserTypeOf(DxfCompoundFile file)
        {
            // A static picture is named by its class, as Windows' registry names the three.
            switch (PictureOf(file.RootClassId))
            {
                case DxfOlePictureFormat.Dib:
                    return "Picture (Device Independent Bitmap)";
                case DxfOlePictureFormat.Metafile:
                    return "Picture (Metafile)";
                case DxfOlePictureFormat.EnhancedMetafile:
                    return "Picture (Enhanced Metafile)";
            }

            byte[] stream = file.Stream("\u0001CompObj", out _);

            if (stream == null || stream.Length < 32)
            {
                return null;
            }

            int at = 28;
            byte[] ansi = AnsiString(stream, ref at);
            string named = Ascii(ansi);
            named = string.IsNullOrEmpty(named) ? null : named;

            // The clipboard format, then the ProgID, whose length of 0 or over 0x28 says the Unicode strings after it are to be
            // ignored, as MS-OLEDS 2.3.8 says; then the marker of the Unicode strings.
            uint progId =
                ansi != null && SkipClipboardFormat(stream, ref at, 1) && at + 4 <= stream.Length
                    ? DxfCompoundFile.U32(stream, at)
                    : 0;

            if (progId == 0 || progId > 0x28 || AnsiString(stream, ref at) == null)
            {
                return named;
            }

            if (at + 4 <= stream.Length && DxfCompoundFile.U32(stream, at) == 0x71B239F4)
            {
                at += 4;
                string unicode = UnicodeString(stream, ref at);

                if (!string.IsNullOrEmpty(unicode))
                {
                    return unicode;
                }
            }

            return named;
        }

        /// <summary>
        /// The source of a linked object, from its <c>\1Ole</c> stream (MS-OLEDS 2.3.3): the display name of its absolute moniker,
        /// or of its relative one where it has no absolute one that is read (a file moniker's path, an item moniker's delimiter
        /// and item, a composite's in turn), and the path of its first file moniker. False where the object is not linked, or
        /// its monikers are not of the kinds read.
        /// </summary>
        internal static bool TryLink(DxfCompoundFile file, out string name, out string path)
        {
            name = null;
            path = null;
            byte[] ole = file.Stream("\u0001Ole", out _);

            if (ole == null || ole.Length < 20)
            {
                return false;
            }

            int at = 16;
            uint reserved = DxfCompoundFile.U32(ole, at);
            at += 4;

            // Each moniker's size counts the moniker and the 4 bytes of the size itself, MS-OLEDS 2.3.3 says; 0 where there is none.
            if (reserved != 0)
            {
                if (reserved < 4 || reserved - 4 > ole.Length - at)
                {
                    return false;
                }

                at += (int)reserved - 4;
            }

            string relativeName = null;
            string relativePath = null;

            for (int k = 0; k < 2 && at + 4 <= ole.Length; k++)
            {
                uint size = DxfCompoundFile.U32(ole, at);
                at += 4;

                if (size == 0)
                {
                    continue;
                }

                if (size < 4 || size - 4 > ole.Length - at)
                {
                    break;
                }

                int start = at;
                int end = start + (int)size - 4;
                string shown = null;
                string file0 = null;
                bool read = Moniker(ole, ref at, end, ref shown, ref file0, 0);

                if (k == 0)
                {
                    relativeName = read ? shown : null;
                    relativePath = read ? file0 : null;
                }
                else if (read)
                {
                    name = shown;
                    path = file0 ?? string.Empty;
                    return true;
                }

                // The next field begins where the size says this moniker ends, read or not.
                at = end;
            }

            name = relativeName;
            path = relativeName == null ? null : relativePath ?? string.Empty;
            return relativeName != null;
        }

        /// <summary>
        /// The picture of a static object as the bytes of its file: the <c>CONTENTS</c> stream of a DIB, a .bmp with its file
        /// header; of a metafile, a placeable .wmf; of an enhanced metafile, the .emf after the size and copy of its header that
        /// precede it. Null, with the reason, where the object is not static or its stream is not of its form.
        /// </summary>
        internal static byte[] Picture(DxfCompoundFile file, out DxfOlePictureFormat format, out string why)
        {
            why = null;
            format = PictureOf(file.RootClassId);

            if (format == DxfOlePictureFormat.None)
            {
                return null;
            }

            byte[] contents = file.Stream("CONTENTS", out why);
            DxfOlePictureFormat kind = format;
            format = DxfOlePictureFormat.None;

            if (contents == null)
            {
                why = why ?? "it has no stream CONTENTS";
                return null;
            }

            switch (kind)
            {
                case DxfOlePictureFormat.Dib:
                    if (contents.Length < 54 || contents[0] != 0x42 || contents[1] != 0x4D)
                    {
                        why = "its CONTENTS is not a .bmp";
                        return null;
                    }

                    format = kind;
                    return contents;

                case DxfOlePictureFormat.Metafile:
                    if (contents.Length < 40 || DxfCompoundFile.U32(contents, 0) != 0x9AC6CDD7)
                    {
                        why = "its CONTENTS is not a placeable metafile";
                        return null;
                    }

                    format = kind;
                    return contents;

                default:
                    long header = contents.Length >= 4 ? DxfCompoundFile.U32(contents, 0) : -1;
                    long from = 4 + header;
                    long size =
                        header >= 0 && from + 52 <= contents.Length
                            ? DxfCompoundFile.U32(contents, (int)from + 48)
                            : -1;

                    if (
                        size < 108
                        || from + size > contents.Length
                        || DxfCompoundFile.U32(contents, (int)from) != 1
                        || DxfCompoundFile.U32(contents, (int)from + 40) != 0x464D4520
                    )
                    {
                        why = "its CONTENTS does not hold an enhanced metafile after the copy of its header";
                        return null;
                    }

                    var emf = new byte[size];
                    Array.Copy(contents, from, emf, 0, size);
                    format = kind;
                    return emf;
            }
        }

        /// <summary>
        /// The picture an object keeps beside it for showing it without its application, from its presentation streams
        /// <c>\2OlePres000</c>, then <c>\2OlePres001</c> and on where one holds no picture (MS-OLEDS's presentation stream: the
        /// clipboard format, the target device, the aspect, the size in hundredths of a millimetre, then the data), as the bytes of a file
        /// of the kind the data itself is by its first bytes, whatever clipboard format the stream names: a metafile of the
        /// standard form as a placeable .wmf of the size the stream gives, a placeable one as it is, an enhanced metafile as an
        /// .emf, a bitmap as a .bmp (a DIB without its file header given one). Null, with the reason where a stream was damaged
        /// or of none of those, and no reason where there is no presentation.
        /// </summary>
        internal static byte[] Presentation(DxfCompoundFile file, out DxfOlePictureFormat format, out string why)
        {
            format = DxfOlePictureFormat.None;
            why = null;

            for (int n = 0; n < 100; n++)
            {
                string name = "\u0002OlePres" + n.ToString("000", CultureInfo.InvariantCulture);
                byte[] stream = file.Stream(name, out string damaged);

                if (stream == null)
                {
                    if (damaged == null)
                    {
                        break;
                    }

                    why = why ?? damaged;
                    continue;
                }

                byte[] picture = PresentationPicture(stream, out format, out string refused);

                if (picture != null)
                {
                    why = null;
                    return picture;
                }

                why = why ?? (refused == null ? null : "its stream " + DxfCompoundFile.Shown(name) + " " + refused);
            }

            return null;
        }

        /// <summary>The picture of one presentation stream, as <see cref="Presentation"/> gives it; null, with the reason, where it has none.</summary>
        private static byte[] PresentationPicture(byte[] stream, out DxfOlePictureFormat format, out string why)
        {
            format = DxfOlePictureFormat.None;
            why = null;

            if (stream.Length < 4)
            {
                why = "is too short to hold a presentation";
                return null;
            }

            uint marker = DxfCompoundFile.U32(stream, 0);
            uint clipboard =
                (marker == 0xFFFFFFFF || marker == 0xFFFFFFFE) && stream.Length >= 8
                    ? DxfCompoundFile.U32(stream, 4)
                    : 0;
            int at = 0;

            // The clipboard format, then the target device: its size, which counts the 4 bytes of itself, 4 where there is none.
            if (!SkipClipboardFormat(stream, ref at, 1) || at + 4 > stream.Length)
            {
                why = "ends within its clipboard format";
                return null;
            }

            uint device = DxfCompoundFile.U32(stream, at);

            if (device > stream.Length - at)
            {
                why = "ends within its target device";
                return null;
            }

            at += device > 4 ? (int)device : 4;

            // The aspect, the index, the advise flags and a reserved word, the size in hundredths of a millimetre, the size of the data.
            if (at + 28 > stream.Length)
            {
                why = "ends within its header";
                return null;
            }

            uint wide = DxfCompoundFile.U32(stream, at + 16);
            uint high = DxfCompoundFile.U32(stream, at + 20);
            uint size = DxfCompoundFile.U32(stream, at + 24);
            at += 28;

            // A size is a positive number of hundredths of a millimetre; one above 2 147 483 647 is negative as a signed one: damage.
            if (wide > int.MaxValue || high > int.MaxValue)
            {
                why = "gives the size " + wide + " by " + high + ", which is negative";
                return null;
            }

            int width = (int)wide;
            int height = (int)high;

            if (size > stream.Length - at)
            {
                why = "counts " + size + " bytes of data, and holds " + (stream.Length - at);
                return null;
            }

            if (size == 0)
            {
                return null;
            }

            var data = new byte[size];
            Array.Copy(stream, at, data, 0, data.Length);
            return PictureOfData(data, clipboard, width, height, out format, out why);
        }

        /// <summary>The kind of picture some bytes are by their first bytes, as a file; null, with the reason, where they are of none, or a metafile has no size to place it.</summary>
        private static byte[] PictureOfData(
            byte[] data,
            uint clipboard,
            int width,
            int height,
            out DxfOlePictureFormat format,
            out string why
        )
        {
            format = DxfOlePictureFormat.None;
            why = null;

            if (data.Length >= 40 && DxfCompoundFile.U32(data, 0) == 0x9AC6CDD7)
            {
                format = DxfOlePictureFormat.Metafile;
                return data;
            }

            // A Windows metafile of the standard form: its type (1 in memory, 2 on disk), its header of 9 words, its version.
            if (
                data.Length >= 18
                && (data[0] == 1 || data[0] == 2)
                && data[1] == 0
                && DxfCompoundFile.U16(data, 2) == 9
                && (DxfCompoundFile.U16(data, 4) == 0x0100 || DxfCompoundFile.U16(data, 4) == 0x0300)
            )
            {
                byte[] placeable = Placeable(data, width, height);

                if (placeable == null)
                {
                    why = "holds a metafile of no size to place it by, " + width + " by " + height;
                    return null;
                }

                format = DxfOlePictureFormat.Metafile;
                return placeable;
            }

            if (data.Length >= 108 && DxfCompoundFile.U32(data, 0) == 1 && DxfCompoundFile.U32(data, 40) == 0x464D4520)
            {
                uint size = DxfCompoundFile.U32(data, 48);

                if (size < 108 || size > data.Length)
                {
                    why = "holds an enhanced metafile of " + size + " bytes in " + data.Length;
                    return null;
                }

                var emf = new byte[size];
                Array.Copy(data, emf, emf.Length);
                format = DxfOlePictureFormat.EnhancedMetafile;
                return emf;
            }

            byte[] bmp = data;
            uint header = data.Length >= 4 ? DxfCompoundFile.U32(data, 0) : 0;

            // A DIB, a bitmap without its file header (clipboard format 8): given the header of the file, its pixels after the
            // header, the masks and the colours.
            if ((header == 40 || header == 52 || header == 56 || header == 108 || header == 124) && data.Length >= 40)
            {
                int bits = DxfCompoundFile.U16(data, 14);
                uint compression = DxfCompoundFile.U32(data, 16);
                uint used = DxfCompoundFile.U32(data, 32);
                long colours =
                    used != 0 ? used
                    : bits <= 8 ? 1L << bits
                    : 0;
                long masks = header == 40 && compression == 3 ? 12 : 0;
                bmp = new byte[14 + data.Length];
                bmp[0] = (byte)'B';
                bmp[1] = (byte)'M';
                Array.Copy(BitConverter.GetBytes(bmp.Length), 0, bmp, 2, 4);
                Array.Copy(
                    BitConverter.GetBytes((int)Math.Min(int.MaxValue, 14 + header + masks + colours * 4)),
                    0,
                    bmp,
                    10,
                    4
                );
                Array.Copy(data, 0, bmp, 14, data.Length);
            }

            if (
                bmp.Length >= 2
                && bmp[0] == (byte)'B'
                && bmp[1] == (byte)'M'
                && TryBitmap(bmp, out _, out _, out _, out _, out _)
            )
            {
                format = DxfOlePictureFormat.Dib;
                return bmp;
            }

            why = "holds a picture of none of the kinds read (clipboard format " + clipboard + ")";
            return null;
        }

        /// <summary>
        /// A metafile of the standard form given the header of a placeable one, as Windows' own <c>SetWinMetaFileBits</c> takes it:
        /// its box from (0, 0) to the size in hundredths of a millimetre, 2 540 units an inch, the box and the units divided by one
        /// whole number where a side is over 32 767, which the header's 16 bits hold; null where a side is nought or the size is so
        /// large that the units would come to nought.
        /// </summary>
        private static byte[] Placeable(byte[] wmf, int width, int height)
        {
            if (width <= 0 || height <= 0)
            {
                return null;
            }

            int divide = (Math.Max(width, height) + short.MaxValue - 1) / short.MaxValue;
            int inch = 2540 / divide;

            if (inch < 1)
            {
                return null;
            }

            var bytes = new byte[22 + wmf.Length];
            Array.Copy(BitConverter.GetBytes(0x9AC6CDD7u), 0, bytes, 0, 4);
            Array.Copy(BitConverter.GetBytes((short)Math.Max(1, width / divide)), 0, bytes, 10, 2);
            Array.Copy(BitConverter.GetBytes((short)Math.Max(1, height / divide)), 0, bytes, 12, 2);
            Array.Copy(BitConverter.GetBytes((ushort)inch), 0, bytes, 14, 2);
            ushort sum = 0;

            for (int i = 0; i < 20; i += 2)
            {
                sum ^= (ushort)DxfCompoundFile.U16(bytes, i);
            }

            Array.Copy(BitConverter.GetBytes(sum), 0, bytes, 20, 2);
            Array.Copy(wmf, 0, bytes, 22, wmf.Length);
            return bytes;
        }

        // The streams that make a document of Office before 2007 of the compound file itself, and the extension of each.
        private static readonly KeyValuePair<string, string>[] OlderOffice =
        {
            new KeyValuePair<string, string>("Workbook", ".xls"),
            new KeyValuePair<string, string>("Book", ".xls"),
            new KeyValuePair<string, string>("WordDocument", ".doc"),
            new KeyValuePair<string, string>("PowerPoint Document", ".ppt"),
        };

        // The classes of Office 2007's objects whose ProgID a file may leave out, as Windows' registry names them.
        private static readonly Guid ExcelSheet12 = new Guid("00020830-0000-0000-C000-000000000046");
        private static readonly Guid WordDocument12 = new Guid("F4754C9B-64F5-4B40-8AF4-679732AC0607");
        private static readonly Guid PowerPointShow12 = new Guid("CF4F55F4-8F87-4D47-80BB-5808164BB3F8");

        /// <summary>
        /// The document an embedded object carries, as a file: the stream <c>Package</c> where it is a zip of Office 2007 or later
        /// (its extension by the ProgID of <c>\1CompObj</c>, then the class of the object, then the content types of the zip),
        /// the compound file itself where it holds the stream of a workbook, a document or a presentation of Office before 2007.
        /// Null, with the reason, for a static or linked object, and one carrying none of these.
        /// </summary>
        internal static byte[] Document(DxfCompoundFile file, byte[] binary, out string extension, out string why)
        {
            extension = string.Empty;
            why = null;

            switch (TypeOf(file))
            {
                case DxfOle2FrameItemType.Link:
                    why = "it is linked: its document is the file its link names";
                    return null;
                case DxfOle2FrameItemType.Static:
                    why = "it is a static picture, which carries no document";
                    return null;
            }

            byte[] package = file.Stream("Package", out why);

            if (package != null)
            {
                string zipped =
                    package.Length >= 4 && package[0] == (byte)'P' && package[1] == (byte)'K'
                        ? ExtensionOfPackage(file, package)
                        : null;

                if (zipped != null)
                {
                    extension = zipped;
                    why = null;
                    return package;
                }

                why = "its stream Package is not a zip of Excel, Word or PowerPoint";
            }

            foreach (KeyValuePair<string, string> older in OlderOffice)
            {
                if (file.HasStream(older.Key))
                {
                    extension = older.Value;
                    why = null;
                    return CompoundBytes(binary);
                }
            }

            why = why ?? "it holds no stream Package, Workbook, WordDocument or PowerPoint Document";
            return null;
        }

        /// <summary>
        /// The binary of an embedded object with its document replaced: the head as it was but for the length of the compound file
        /// (its u32 at 124), the compound file written anew from the whole tree of the old one, and whatever followed the old
        /// compound file. For a document of Office 2007 or later (a zip), the stream <c>Package</c> is the only stream changed;
        /// for one of an older Office, the compound file of the document, to which the streams of the old object whose names begin
        /// with a character from 1 to 5 (<c>\1Ole</c>, <c>\1CompObj</c>, <c>\2OlePres000</c>, <c>\3ObjInfo</c>) that it lacks are
        /// added, so that the object keeps its picture. Null, with the reason, where the document is not of the kind the object
        /// carries or the old compound file cannot be read whole.
        /// </summary>
        internal static byte[] WithDocument(
            byte[] binary,
            DxfCompoundFile file,
            string extension,
            byte[] document,
            out string why
        )
        {
            DxfCompoundNode tree = file.ReadTree(out why);

            if (tree == null)
            {
                throw new InvalidOperationException(
                    "The compound file of the object cannot be read whole: " + why + "."
                );
            }

            bool older = false;

            foreach (KeyValuePair<string, string> kind in OlderOffice)
            {
                older |= kind.Value == extension;
            }

            if (!older)
            {
                if (document.Length < 4 || document[0] != (byte)'P' || document[1] != (byte)'K')
                {
                    why = "the document is not a zip, as the document of a " + extension + " object is";
                    return null;
                }

                string kind = ExtensionOfZip(document);

                if (kind != null && kind[1] != extension[1])
                {
                    why = "the document is a zip of " + kind + ", not of the " + extension + " object it is put into";
                    return null;
                }

                foreach (DxfCompoundNode child in tree.Children)
                {
                    if (!child.IsStorage && string.Equals(child.Name, "Package", StringComparison.OrdinalIgnoreCase))
                    {
                        child.Data = document;
                    }
                }
            }
            else
            {
                DxfCompoundFile replacement = DxfCompoundFile.Read(document, 0, document.Length, out why);
                DxfCompoundNode fresh = replacement?.ReadTree(out why);

                if (fresh == null)
                {
                    why =
                        "the document is not a compound file as the document of a " + extension + " object is: " + why;
                    return null;
                }

                bool holds = false;

                foreach (KeyValuePair<string, string> kind in OlderOffice)
                {
                    holds |= kind.Value == extension && replacement.HasStream(kind.Key);
                }

                if (!holds)
                {
                    why = "the document holds none of the streams of a " + extension + " file";
                    return null;
                }

                foreach (DxfCompoundNode old in tree.Children)
                {
                    bool has = false;

                    foreach (DxfCompoundNode child in fresh.Children)
                    {
                        has |= string.Equals(child.Name, old.Name, StringComparison.OrdinalIgnoreCase);
                    }

                    if (!has && old.Name.Length > 0 && old.Name[0] >= '\u0001' && old.Name[0] <= '\u0005')
                    {
                        fresh.Children.Add(old);
                    }
                }

                if (fresh.ClassId == Guid.Empty)
                {
                    fresh.ClassId = tree.ClassId;
                }

                tree = fresh;
            }

            byte[] compound = DxfCompoundFileWriter.Write(tree);
            int counted = (int)Math.Min(DxfCompoundFile.U32(binary, 124), (uint)(binary.Length - HeadSize));
            int tail = binary.Length - HeadSize - counted;
            var result = new byte[HeadSize + compound.Length + tail];
            Array.Copy(binary, 0, result, 0, HeadSize);
            Array.Copy(BitConverter.GetBytes((uint)compound.Length), 0, result, 124, 4);
            Array.Copy(compound, 0, result, HeadSize, compound.Length);
            Array.Copy(binary, HeadSize + counted, result, HeadSize + compound.Length, tail);
            return result;
        }

        /// <summary>The extension of a zip of Office as the object names it: by ProgID, by its class, then by the content types of the zip; null for none.</summary>
        private static string ExtensionOfPackage(DxfCompoundFile file, byte[] package)
        {
            switch (ProgIdOf(file))
            {
                case "Excel.Sheet.12":
                    return ".xlsx";
                case "Excel.SheetMacroEnabled.12":
                    return ".xlsm";
                case "Excel.SheetBinaryMacroEnabled.12":
                    return ".xlsb";
                case "Word.Document.12":
                    return ".docx";
                case "Word.DocumentMacroEnabled.12":
                    return ".docm";
                case "PowerPoint.Show.12":
                    return ".pptx";
                case "PowerPoint.ShowMacroEnabled.12":
                    return ".pptm";
            }

            if (file.RootClassId == ExcelSheet12)
            {
                return ".xlsx";
            }

            if (file.RootClassId == WordDocument12)
            {
                return ".docx";
            }

            if (file.RootClassId == PowerPointShow12)
            {
                return ".pptx";
            }

            return ExtensionOfZip(package);
        }

        /// <summary>The extension of a zip of Office as the content types inside it say (the macro-enabled and binary forms first); null where it does not read as a zip or names none.</summary>
        private static string ExtensionOfZip(byte[] package)
        {
            try
            {
                using (var stream = new MemoryStream(package, false))
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
                {
                    ZipArchiveEntry entry = zip.GetEntry("[Content_Types].xml");

                    if (entry == null)
                    {
                        return null;
                    }

                    // The part is read through a buffer of 1 MB and no further, whatever length the zip declares for it.
                    var buffer = new byte[1 << 20];
                    int read = 0;

                    using (Stream part = entry.Open())
                    {
                        int got;

                        while (read < buffer.Length && (got = part.Read(buffer, read, buffer.Length - read)) > 0)
                        {
                            read += got;
                        }

                        if (read == buffer.Length && part.ReadByte() >= 0)
                        {
                            return null;
                        }
                    }

                    string types = Encoding.UTF8.GetString(buffer, 0, read);

                    // The macro-enabled and binary forms first: each names the plain one's words too, in other letters.
                    foreach (KeyValuePair<string, string> kind in ContentTypes)
                    {
                        if (types.IndexOf(kind.Key, StringComparison.Ordinal) >= 0)
                        {
                            return kind.Value;
                        }
                    }
                }
            }
            catch (InvalidDataException)
            {
                return null;
            }
            catch (IOException)
            {
                return null;
            }

            return null;
        }

        // The main parts of Office 2007's files, by the content type each is of, and the extension each gives.
        private static readonly KeyValuePair<string, string>[] ContentTypes =
        {
            new KeyValuePair<string, string>("spreadsheetml.sheet.macroEnabled.main", ".xlsm"),
            new KeyValuePair<string, string>("ms-excel.sheet.binary.macroEnabled.main", ".xlsb"),
            new KeyValuePair<string, string>("spreadsheetml.sheet.main", ".xlsx"),
            new KeyValuePair<string, string>("wordprocessingml.document.macroEnabled.main", ".docm"),
            new KeyValuePair<string, string>("wordprocessingml.document.main", ".docx"),
            new KeyValuePair<string, string>("presentationml.presentation.macroEnabled.main", ".pptm"),
            new KeyValuePair<string, string>("presentationml.presentation.main", ".pptx"),
        };

        /// <summary>The ProgID of the object, from its <c>\1CompObj</c> stream (MS-OLEDS 2.3.8); null where it has none.</summary>
        private static string ProgIdOf(DxfCompoundFile file)
        {
            byte[] stream = file.Stream("\u0001CompObj", out _);

            if (stream == null || stream.Length < 32)
            {
                return null;
            }

            int at = 28;
            string progId =
                AnsiString(stream, ref at) != null && SkipClipboardFormat(stream, ref at, 1)
                    ? Ascii(AnsiString(stream, ref at))
                    : null;
            return string.IsNullOrEmpty(progId) ? null : progId;
        }

        /// <summary>The kind of picture of a static object by the class of its storage; none for another class.</summary>
        private static DxfOlePictureFormat PictureOf(Guid classId) =>
            classId == StaticDib ? DxfOlePictureFormat.Dib
            : classId == StaticMetafile ? DxfOlePictureFormat.Metafile
            : classId == StaticEnhancedMetafile ? DxfOlePictureFormat.EnhancedMetafile
            : DxfOlePictureFormat.None;

        /// <summary>
        /// Reads a moniker (MS-OLEDS's MONIKERSTREAM: its class, then its data) up to an end: a file moniker's path, an item
        /// moniker's delimiter and item, a composite's monikers in turn, joined into its display name; the path of the first file
        /// moniker. False for another class, or data running past the end.
        /// </summary>
        private static bool Moniker(byte[] data, ref int at, int end, ref string shown, ref string filePath, int depth)
        {
            if (at + 16 > end || depth > 8)
            {
                return false;
            }

            var bytes = new byte[16];
            Array.Copy(data, at, bytes, 0, 16);
            var classId = new Guid(bytes);
            at += 16;

            if (classId == FileMoniker)
            {
                // cAnti, the ANSI path, endServer, version 0xDEAD, 20 reserved, then the Unicode path where its size is not 0.
                if (at + 6 > end)
                {
                    return false;
                }

                int anti = DxfCompoundFile.U16(data, at);
                uint length = DxfCompoundFile.U32(data, at + 2);
                at += 6;

                if (length > end - at)
                {
                    return false;
                }

                byte[] ansi = Until(data, at, (int)length);
                string text = Ascii(ansi) ?? Latin1.GetString(ansi);
                at += (int)length;

                if (at + 28 > end)
                {
                    return false;
                }

                at += 24;
                uint unicodeSize = DxfCompoundFile.U32(data, at);
                at += 4;

                if (unicodeSize != 0)
                {
                    if (unicodeSize < 6 || unicodeSize > end - at)
                    {
                        return false;
                    }

                    uint pathBytes = DxfCompoundFile.U32(data, at);

                    if (pathBytes <= unicodeSize - 6)
                    {
                        text = Encoding.Unicode.GetString(data, at + 6, (int)pathBytes & ~1);
                    }

                    at += (int)unicodeSize;
                }

                var up = new StringBuilder();

                for (int i = 0; i < anti; i++)
                {
                    up.Append("..\\");
                }

                string path = up + text;
                shown = (shown ?? string.Empty) + path;
                filePath = filePath ?? path;
                return true;
            }

            if (classId == ItemMoniker)
            {
                string delimiter = ItemPart(data, ref at, end);
                string item = delimiter == null ? null : ItemPart(data, ref at, end);

                if (item == null)
                {
                    return false;
                }

                shown = (shown ?? string.Empty) + delimiter + item;
                return true;
            }

            if (classId == CompositeMoniker)
            {
                if (at + 4 > end)
                {
                    return false;
                }

                uint count = DxfCompoundFile.U32(data, at);
                at += 4;

                for (uint i = 0; i < count; i++)
                {
                    if (!Moniker(data, ref at, end, ref shown, ref filePath, depth + 1))
                    {
                        return false;
                    }
                }

                return shown != null;
            }

            return false;
        }

        /// <summary>
        /// A delimiter or an item of an item moniker: its size, its ANSI letters closed by a nought, then, within the size, the
        /// same in Unicode, which is taken where it is there; null where it runs past the end.
        /// </summary>
        private static string ItemPart(byte[] data, ref int at, int end)
        {
            if (at + 4 > end)
            {
                return null;
            }

            uint size = DxfCompoundFile.U32(data, at);
            at += 4;

            if (size > end - at)
            {
                return null;
            }

            byte[] ansi = Until(data, at, (int)size);
            int unicode = (int)size - ansi.Length - 1;
            string text =
                unicode >= 2
                    ? Encoding.Unicode.GetString(data, at + ansi.Length + 1, unicode & ~1)
                    : Ascii(ansi) ?? Latin1.GetString(ansi);
            at += (int)size;
            return text;
        }

        /// <summary>A LengthPrefixedAnsiString: its length with the closing nought, then its letters; its bytes without the nought, null where it runs past the end.</summary>
        private static byte[] AnsiString(byte[] data, ref int at)
        {
            if (at + 4 > data.Length)
            {
                return null;
            }

            uint length = DxfCompoundFile.U32(data, at);
            at += 4;

            if (length > data.Length - at)
            {
                return null;
            }

            byte[] text = Until(data, at, (int)length);
            at += (int)length;
            return text;
        }

        /// <summary>A LengthPrefixedUnicodeString: its length in letters with the closing nought, then its letters; null where it runs past the end.</summary>
        private static string UnicodeString(byte[] data, ref int at)
        {
            if (at + 4 > data.Length)
            {
                return null;
            }

            uint length = DxfCompoundFile.U32(data, at);
            at += 4;

            if (length > (data.Length - at) / 2)
            {
                return null;
            }

            string text = Encoding.Unicode.GetString(data, at, (int)length * 2);
            at += (int)length * 2;
            return text.TrimEnd('\0');
        }

        /// <summary>Passes a ClipboardFormatOrAnsiString (or, of letters of <paramref name="size"/> bytes, its Unicode twin): none, a standard format, or a name.</summary>
        private static bool SkipClipboardFormat(byte[] data, ref int at, int size)
        {
            if (at + 4 > data.Length)
            {
                return false;
            }

            uint marker = DxfCompoundFile.U32(data, at);
            at += 4;

            if (marker == 0xFFFFFFFF || marker == 0xFFFFFFFE)
            {
                at += 4;
                return at <= data.Length;
            }

            if ((long)marker * size > data.Length - at)
            {
                return false;
            }

            at += (int)marker * size;
            return true;
        }

        /// <summary>The bytes of a run up to its first nought or its end.</summary>
        private static byte[] Until(byte[] data, int at, int count)
        {
            int n = 0;

            while (n < count && data[at + n] != 0)
            {
                n++;
            }

            var bytes = new byte[n];
            Array.Copy(data, at, bytes, 0, n);
            return bytes;
        }

        /// <summary>The letters of bytes all of ASCII; null where one is not, or there are none to read.</summary>
        private static string Ascii(byte[] bytes)
        {
            if (bytes == null)
            {
                return null;
            }

            foreach (byte b in bytes)
            {
                if (b >= 0x80)
                {
                    return null;
                }
            }

            return Encoding.ASCII.GetString(bytes);
        }
    }
}
