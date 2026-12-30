using System;
using System.Collections.Generic;
using System.IO;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// A TrueType font, of a .ttf or .otf file of glyf outlines or a face of a .ttc, read as AutoCAD 2021 measures it
    /// (checks F1a and F2): its height the top of its letter A, its depth below the baseline its <c>usWinDescent</c>, each
    /// letter's advance that of its <c>hmtx</c> and its ink the box its <c>glyf</c> header gives, its left at the left side
    /// bearing of <c>hmtx</c> as Windows puts it, as AutoCAD boxes it (<see cref="Letter"/>), no pair of letters kerned.
    /// Arial's A reaches 1466 units up and is inked from -3 to 1369, so that "A" 4 high is inked from -0.008 to 3.735, though
    /// Arial's capitals are written as 1467 high and its em is 2048. The degree sign of timesi.ttf, its header from 98 to 713
    /// and its bearing 212, is inked from 212 to 827.
    /// </summary>
    /// <remarks>
    /// The tables read are the offset table (of TrueType outlines, 0x00010000 or <c>true</c>, or a collection,
    /// <c>ttcf</c>, of which the face asked for is taken, the first where none is), <c>head</c> (the form of <c>loca</c>),
    /// <c>hhea</c> (how many advances <c>hmtx</c> holds), <c>maxp</c> (how many letters), <c>hmtx</c>, <c>cmap</c> (of
    /// Windows: the subtable of format 12 of every Unicode number, else that of format 4 of the first 65 536, else the
    /// symbols' of format 4, a letter's byte read at U+F000 on, or at the number itself where the subtable maps no A at
    /// U+F041, as in the TCVN fonts), <c>loca</c> and <c>glyf</c> (the header of each letter alone: a letter made of others
    /// is boxed by its own), <c>OS/2</c> (its <c>usWinDescent</c>), and <c>name</c> and <c>head</c> for the face's typeface
    /// and whether it is bold or italic. Every read is bounded by the file and its tables: a file of another form, of CFF
    /// outlines (<c>OTTO</c>), cut short or of no A of ink is no font, and nothing throws.
    /// </remarks>
    internal sealed partial class DxfTrueTypeFont : DxfFont
    {
        private const uint OfTrueType = 0x00010000;
        private const uint OfTrue = 0x74727565;
        private const uint OfCollection = 0x74746366;
        private const uint OfCff = 0x4F54544F;

        // The most letters of family names kept of a face: the strings of a name table lie within 64 KB of one another, and
        // one that names the same bytes in thousands of records would otherwise take gigabytes.
        private const int MostNameLetters = 65536;

        // The most faces looked through in a collection, far past the 16 or so of the largest of Windows' own.
        private const int MostFaces = 256;

        private readonly byte[] _bytes;
        private readonly int _metrics;
        private readonly int _metricsEnd;
        private readonly int _advances;
        private readonly int _letters;
        private readonly int _loca;
        private readonly bool _longLoca;
        private readonly int _glyf;
        private readonly int _glyfEnd;
        private readonly int _map;
        private readonly int _mapEnd;
        private readonly bool _wide;
        private bool _symbol;
        private readonly string[] _families;
        private readonly int _style;

        // Whether the face is as heavy as Windows calls bold, usWeightClass 600 or more: Arial Black, whose macStyle says not.
        private readonly bool _heavy;
        private readonly int _em;
        private readonly int _cell;
        private readonly Dictionary<int, Glyph> _glyphs = new Dictionary<int, Glyph>();
        private double _above;

        private DxfTrueTypeFont(byte[] bytes, Tables tables)
        {
            _bytes = bytes;
            _metrics = tables.Metrics;
            _metricsEnd = tables.MetricsEnd;
            _advances = tables.Advances;
            _letters = tables.Letters;
            _loca = tables.Loca;
            _longLoca = tables.LongLoca;
            _glyf = tables.Glyf;
            _glyfEnd = tables.GlyfEnd;
            _map = tables.Map;
            _mapEnd = tables.MapEnd;
            _wide = tables.Wide;
            _symbol = tables.Symbol;
            _families = tables.Families;
            _style = tables.Style;
            int at = Face(bytes, 0);
            _heavy =
                at >= 0
                && Table(bytes, at, U16(bytes, at + 4), "OS/2", 6, out int os2, out _)
                && U16(bytes, os2 + 4) >= 600;
            _em = tables.Em;
            _cell = tables.Cell;
            AverageWidth = tables.Average;
            Below = tables.Descent;
            IsCollection = tables.Collection;
        }

        /// <summary>The top of the font's letter A, in its units, which a text's height stands for: 1466 for Arial, 1387 for Times New Roman.</summary>
        internal override double Above => _above;

        /// <summary>The font's <c>usWinDescent</c>, which a text held at its bottom stands on: 434 for Arial; NaN where the font has no <c>OS/2</c>.</summary>
        internal override double Below { get; }

        /// <summary>The font's <c>xAvgCharWidth</c> (<c>OS/2</c>), by which an MTEXT's tracking spreads its letters: 904 for Arial; NaN where the font has no <c>OS/2</c>.</summary>
        internal double AverageWidth { get; }

        /// <summary>The bytes of the file the font was read from, which the other faces of a collection are read from too.</summary>
        internal byte[] Bytes => _bytes;

        /// <summary>Whether the font is a face of a collection, a .ttc.</summary>
        internal bool IsCollection { get; }

        /// <summary>Whether the font is one of symbols, its letters at U+F000 on in the subtable of symbols of its <c>cmap</c>, as Symbol's and Wingdings'.</summary>
        internal bool IsSymbols => _symbol;

        /// <summary>The names of the face's family, as Windows names it (<c>name</c> 1 of the platform 3), each language's: "Arial" for arial.ttf and arialbd.ttf.</summary>
        internal string TypeFace => _families.Length == 0 ? string.Empty : _families[0];

        /// <summary>
        /// Whether the face is the one a typeface, bold or not and italic or not, names, as AutoCAD 2021 draws a style of that
        /// typeface by it and not by its file (check F2): a name of its family, of any language, and its bold and italic
        /// (<c>head</c>'s <c>macStyle</c>) as given. arialbd.ttf is "Arial" bold; arial.ttf is not.
        /// </summary>
        internal bool IsFace(string typeFace, bool bold, bool italic)
        {
            if ((bold != ((_style & 1) != 0) && !(bold && _heavy)) || italic != ((_style & 2) != 0))
            {
                return false;
            }

            foreach (string family in _families)
            {
                if (string.Equals(family, typeFace, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// The font a text style of the file is given by AutoCAD 2021, as Windows describes the face (GDI's <c>LOGFONT</c>):
        /// its family in English (arialbd.ttf: Arial), bold for a weight of 600 or more or where its macStyle says so, italic, the character set 2 of a font
        /// of symbols, else 0 where its code pages have Latin 1 and 1 where not, and the pitch and family of its PANOSE:
        /// arial.ttf 34, times.ttf 18, cour.ttf 49, wingding.ttf 2, as measured on 437 fonts of Windows. An empty typeface
        /// where the face has no family or no <c>OS/2</c>.
        /// </summary>
        internal DxfFontDescriptor Describe()
        {
            int at = Face(_bytes, 0);
            int count = at < 0 ? 0 : U16(_bytes, at + 4);

            if (at < 0 || !Table(_bytes, at, count, "OS/2", 64, out int os2, out int os2Length) || TypeFace.Length == 0)
            {
                return default;
            }

            string family = TypeFace;

            if (Table(_bytes, at, count, "name", 6, out int name, out int nameLength))
            {
                family = English(_bytes, name, nameLength) ?? family;
            }

            bool symbols = false;
            bool letters = false;

            if (Table(_bytes, at, count, "cmap", 4, out int cmap, out int cmapLength))
            {
                for (int i = 0; i < U16(_bytes, cmap + 2) && 4 + (8 * (i + 1)) <= cmapLength; i++)
                {
                    if (U16(_bytes, cmap + 4 + (8 * i)) == 3)
                    {
                        symbols |= U16(_bytes, cmap + 6 + (8 * i)) == 0;
                        letters |= U16(_bytes, cmap + 6 + (8 * i)) != 0;
                    }
                }
            }

            bool latin = U16(_bytes, os2) == 0 || os2Length < 82 || (U32(_bytes, os2 + 78) & 1) != 0;
            bool fixedPitch = Table(_bytes, at, count, "post", 16, out int post, out _) && U32(_bytes, post + 12) != 0;
            int kind = _bytes[os2 + 32];
            int serif = _bytes[os2 + 33];
            int shape =
                kind == 3 ? 0x40
                : kind == 4 ? 0x50
                : kind == 2 && _bytes[os2 + 35] == 9 ? 0x30
                : kind != 0 && serif >= 2 && serif <= 10 ? 0x10
                : kind != 0 && serif >= 11 && serif <= 15 ? 0x20
                : fixedPitch ? 0x30
                : 0;
            return new DxfFontDescriptor(
                family,
                U16(_bytes, os2 + 4) >= 600 || (_style & 1) != 0,
                (_style & 2) != 0,
                symbols && !letters ? 2
                    : latin ? 0
                    : 1,
                shape | (fixedPitch ? 1 : 2)
            );
        }

        // The family (name 1) of the platform 3 in the English of the United States; null where the table has none.
        private static string English(byte[] bytes, int name, int length)
        {
            int count = U16(bytes, name + 2);
            long strings = name + (long)U16(bytes, name + 4);

            for (int i = 0; i < count && 6 + (12L * (i + 1)) <= length; i++)
            {
                int record = name + 6 + (12 * i);
                int size = U16(bytes, record + 8);
                long start = strings + U16(bytes, record + 10);

                if (
                    U16(bytes, record) == 3
                    && U16(bytes, record + 4) == 0x409
                    && U16(bytes, record + 6) == 1
                    && size % 2 == 0
                    && start + size <= name + (long)length
                )
                {
                    var letters = new char[size / 2];

                    for (int k = 0; k < letters.Length; k++)
                    {
                        letters[k] = (char)U16(bytes, (int)start + (2 * k));
                    }

                    return new string(letters);
                }
            }

            return null;
        }

        /// <summary>
        /// The names of the family and the bold and italic (<c>head</c>'s <c>macStyle</c>) of each face of a font's file, one of
        /// a .ttf and each of a .ttc in the collection's order, read from those two tables alone, so that a folder of fonts is
        /// looked through without reading each whole. msgothic.ttc gives MS Gothic, MS UI Gothic and MS PGothic. A face that
        /// has not both tables has a null family; an empty list where the file cannot be read.
        /// </summary>
        internal static List<(string[] Families, int Style)> ReadNames(string path)
        {
            var faces = new List<(string[], int)>();

            try
            {
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    byte[] ReadAt(long at, int length)
                    {
                        if (at < 0 || length < 0 || at + length > file.Length)
                        {
                            return null;
                        }

                        var bytes = new byte[length];
                        file.Position = at;

                        for (int done = 0; done < length; )
                        {
                            int read = file.Read(bytes, done, length - done);

                            if (read <= 0)
                            {
                                return null;
                            }

                            done += read;
                        }

                        return bytes;
                    }

                    (string[], int) NamesAt(long face)
                    {
                        byte[] offsets = ReadAt(face, 12);
                        byte[] records = offsets == null ? null : ReadAt(face + 12, U16(offsets, 4) * 16);

                        if (records == null)
                        {
                            return (null, 0);
                        }

                        byte[] head = null;
                        byte[] name = null;

                        for (int i = 0; i < records.Length; i += 16)
                        {
                            long tag = U32(records, i);

                            if (tag == 0x68656164)
                            {
                                head = ReadAt(U32(records, i + 8), 46);
                            }
                            else if (tag == 0x6E616D65)
                            {
                                long length = U32(records, i + 12);
                                name =
                                    length >= 6 && length < 1 << 20 ? ReadAt(U32(records, i + 8), (int)length) : null;
                            }
                        }

                        return head == null || name == null
                            ? (null, 0)
                            : (Families(name, 0, name.Length), U16(head, 44));
                    }

                    byte[] start = ReadAt(0, 12);

                    if (start == null)
                    {
                        return faces;
                    }

                    if (U32(start, 0) != OfCollection)
                    {
                        faces.Add(NamesAt(0));
                        return faces;
                    }

                    long count = U32(start, 8);
                    byte[] at = count <= MostFaces ? ReadAt(12, (int)count * 4) : null;

                    for (int i = 0; at != null && i < count; i++)
                    {
                        faces.Add(NamesAt(U32(at, 4 * i)));
                    }
                }
            }
            catch (Exception e)
                when (e is IOException || e is UnauthorizedAccessException || e is System.Security.SecurityException)
            {
                faces.Clear();
            }

            return faces;
        }

        /// <summary>Whether a face of the bytes of a file, counted from 0, is an OpenType font of CFF outlines, whose ink is not read.</summary>
        internal static bool IsCff(byte[] bytes, int face = 0)
        {
            int at = Face(bytes, face);
            return at >= 0 && U32(bytes, at) == OfCff;
        }

        /// <summary>
        /// Reads a font from the bytes of its file; null where they are no TrueType font of glyf outlines, or a collection whose
        /// first face is none, one cut short, or one of no letter A that reaches above its baseline.
        /// </summary>
        internal static DxfTrueTypeFont Read(byte[] bytes) => Read(bytes, 0);

        /// <summary>
        /// Reads a face of a font from the bytes of its file, counted from 0 in the order of a collection, a .ttc; a file of
        /// one font has the face 0 alone. msgothic.ttc holds MS Gothic at 0 and MS PGothic at 2. Null where the file has no
        /// such face, or it is no font as <see cref="Read(byte[])"/> says.
        /// </summary>
        internal static DxfTrueTypeFont Read(byte[] bytes, int face)
        {
            int at = Face(bytes, face);

            if (at < 0 || (U32(bytes, at) != OfTrueType && U32(bytes, at) != OfTrue) || !Within(bytes, at, 12))
            {
                return null;
            }

            int count = U16(bytes, at + 4);

            if (
                !Within(bytes, at + 12, count * 16)
                || !Table(bytes, at, count, "head", 54, out int head, out _)
                || !Table(bytes, at, count, "hhea", 36, out int hhea, out _)
                || !Table(bytes, at, count, "maxp", 6, out int maxp, out _)
                || !Table(bytes, at, count, "hmtx", 4, out int hmtx, out int hmtxLength)
                || !Table(bytes, at, count, "cmap", 4, out int cmap, out int cmapLength)
                || !Table(bytes, at, count, "loca", 2, out int loca, out int locaLength)
                || !Table(bytes, at, count, "glyf", 0, out int glyf, out int glyfLength)
            )
            {
                return null;
            }

            int form = U16(bytes, head + 50);
            int advances = U16(bytes, hhea + 34);
            int letters = U16(bytes, maxp + 4);

            if (
                (form != 0 && form != 1)
                || advances == 0
                || advances * 4L > hmtxLength
                || letters == 0
                || (letters + 1L) * (form == 1 ? 4 : 2) > locaLength
            )
            {
                return null;
            }

            double os2Descent = Table(bytes, at, count, "OS/2", 78, out int os2, out _)
                ? U16(bytes, os2 + 76)
                : double.NaN;
            var tables = new Tables
            {
                Metrics = hmtx,
                MetricsEnd = hmtx + hmtxLength,
                Advances = advances,
                Letters = letters,
                Loca = loca,
                LongLoca = form == 1,
                Glyf = glyf,
                GlyfEnd = glyf + glyfLength,
                MapEnd = cmap + cmapLength,
                Descent = os2Descent,
                Families = Table(bytes, at, count, "name", 6, out int name, out int nameLength)
                    ? Families(bytes, name, nameLength)
                    : new string[0],
                Style = U16(bytes, head + 44),
                Em = U16(bytes, head + 18),
                // The height of a line as Windows takes it, usWinAscent and usWinDescent.
                Cell = double.IsNaN(os2Descent) ? 0 : U16(bytes, os2 + 74) + U16(bytes, os2 + 76),
                Average = Table(bytes, at, count, "OS/2", 4, out int metrics, out _)
                    ? S16(bytes, metrics + 2)
                    : double.NaN,
                Collection = U32(bytes, 0) == OfCollection,
            };

            if (!Map(bytes, cmap, cmapLength, tables))
            {
                return null;
            }

            var font = new DxfTrueTypeFont(bytes, tables);
            int a = font.IndexOf('A');

            // The TCVN fonts (.VnTimeH) have the subtable of symbols with their codes as they are, 'A' at 0x41 and not at
            // U+F041, and AutoCAD 2021 draws each code by it: such a font is one of letters, read at the numbers themselves.
            if (a <= 0 && font._symbol)
            {
                font._symbol = false;
                a = font.IndexOf('A');
            }

            if (a <= 0 || !font.Header(a, out _, out _, out _, out int top) || top <= 0)
            {
                return null;
            }

            font._above = top;
            return font;
        }

        /// <summary>The letter of a Unicode number, its byte at U+F000 on in a font of symbols, read once; null where the font maps it to none.</summary>
        internal override Glyph GlyphOf(int number)
        {
            if (number <= 0)
            {
                return null;
            }

            lock (_glyphs)
            {
                if (!_glyphs.TryGetValue(number, out Glyph glyph))
                {
                    int index = IndexOf(number);
                    glyph = index > 0 ? Letter(index) : null;
                    _glyphs.Add(number, glyph);
                }

                return glyph;
            }
        }

        /// <summary>
        /// The index of the letter of a Unicode number, its byte at U+F000 on in a font of symbols, and U+00B7 by U+2219 where
        /// the font maps no U+00B7; nought where the font maps it to none, or to a letter past its last.
        /// </summary>
        private int IndexOf(int number)
        {
            int index = Index(_symbol && number < 0x100 ? 0xF000 + number : number);

            // Many fonts map the letter of the byte 0xB7 at U+2219 alone (the ã of the TCVN fonts), and AutoCAD 2021 draws U+00B7
            // by it.
            if (index == 0 && number == 0xB7 && !_symbol)
            {
                index = Index(0x2219);
            }

            return index < _letters ? index : 0;
        }

        /// <summary>
        /// The letter of an index as AutoCAD 2021 boxes it (check F2): its advance, and its ink as two corners of the box its
        /// glyf header gives, moved across as Windows places it (<see cref="Shift"/>), at least a unit wide and high as Windows boxes a letter (a space, of no outline, a unit square
        /// below the baseline at the pen), that box as high as it is from the lower of its bottom and the baseline, but up to
        /// the baseline at least: Arial's degree sign, inked from 936 to 1491 up, from 0 to 555, and its low line, inked from
        /// -407 to -277, from -407 to 0.
        /// </summary>
        private Glyph Letter(int index)
        {
            int advance = U16(_bytes, _metrics + (4 * (index < _advances ? index : _advances - 1)));

            if (!Header(index, out int xMin, out int yMin, out int xMax, out int yMax))
            {
                xMin = yMin = xMax = yMax = 0;
            }

            int wide = Math.Max(1, xMax - xMin);
            int left = xMin + Shift(index, 0);
            int high = Math.Max(1, yMax - yMin);
            double bottom = Math.Min(0, yMax - high);
            return new Glyph(
                advance,
                new double[] { left, left + wide },
                new double[] { bottom, Math.Max(0.0, bottom + high) }
            );
        }

        /// <summary>
        /// How far across Windows moves the outline of the letter of an index from where the font's <c>glyf</c> table has it:
        /// its left side bearing in <c>hmtx</c> (its own or, past the letters that have an advance, in the bearings that follow)
        /// less the left of its header, so that a letter of its own outline is inked from its bearing whatever its header says.
        /// The two differ in 35 of the 476 faces of a Windows 11 with Office, by 986 units of 2048 in symbol.ttf. A letter made
        /// of others takes the move of the part whose metrics it uses (flag 0x200), as Times New Roman's U+03CA takes its
        /// iota's, and so is inked from its header's -10, not its own bearing of nought. Nought where the table stops short.
        /// </summary>
        private int Shift(int index, int depth)
        {
            if (!Header(index, out int xMin, out _, out _, out _))
            {
                return 0;
            }

            if (depth < DeepestComposite && Record(index, out int at, out int end) && S16(_bytes, at) < 0)
            {
                // The parts of the letter: flags, a letter's index, a move of two bytes or two shorts, and a scale if any.
                for (int p = at + 10; p + 4 <= end; )
                {
                    int flags = U16(_bytes, p);
                    int part = U16(_bytes, p + 2);

                    if ((flags & 0x200) != 0 && part < _letters)
                    {
                        return Shift(part, depth + 1);
                    }

                    if ((flags & 0x20) == 0)
                    {
                        break;
                    }

                    p +=
                        4
                        + ((flags & 1) != 0 ? 4 : 2)
                        + (
                            (flags & 8) != 0 ? 2
                            : (flags & 0x40) != 0 ? 4
                            : (flags & 0x80) != 0 ? 8
                            : 0
                        );
                }
            }

            int bearing =
                index < _advances ? _metrics + (4 * index) + 2 : _metrics + (4 * _advances) + (2 * (index - _advances));
            return bearing + 2 <= _metricsEnd ? S16(_bytes, bearing) - xMin : 0;
        }

        /// <summary>The box of the glyf header of the letter of an index; false where it has no outline, its header runs past the table, or its box is turned inside out.</summary>
        private bool Header(int index, out int xMin, out int yMin, out int xMax, out int yMax)
        {
            long from = _longLoca ? U32(_bytes, _loca + (4 * index)) : 2L * U16(_bytes, _loca + (2 * index));
            long to = _longLoca ? U32(_bytes, _loca + (4 * index) + 4) : 2L * U16(_bytes, _loca + (2 * index) + 2);
            xMin = yMin = xMax = yMax = 0;

            if (!(to > from && _glyf + from + 10 <= _glyfEnd))
            {
                return false;
            }

            int at = _glyf + (int)from;
            xMin = S16(_bytes, at + 2);
            yMin = S16(_bytes, at + 4);
            xMax = S16(_bytes, at + 6);
            yMax = S16(_bytes, at + 8);
            return xMin <= xMax && yMin <= yMax;
        }

        /// <summary>The index of the letter of a number in the subtable of <c>cmap</c> chosen; nought, the font's first, where it maps none.</summary>
        private int Index(int number) => _wide ? InGroups(number) : InSegments(number);

        /// <summary>The index of the letter of a number in a subtable of format 12, its groups of numbers searched by halves.</summary>
        private int InGroups(int number)
        {
            long low = 0;
            long high = U32(_bytes, _map + 12) - 1;

            while (low <= high)
            {
                long middle = (low + high) / 2;
                int at = _map + 16 + (int)(middle * 12);
                long start = U32(_bytes, at);
                long end = U32(_bytes, at + 4);

                if (number < start)
                {
                    high = middle - 1;
                }
                else if (number > end)
                {
                    low = middle + 1;
                }
                else
                {
                    long index = U32(_bytes, at + 8) + (number - start);
                    return index < int.MaxValue ? (int)index : 0;
                }
            }

            return 0;
        }

        /// <summary>The index of the letter of a number in a subtable of format 4, its segments searched by halves for the first ending at it or past it.</summary>
        private int InSegments(int number)
        {
            if (number > 0xFFFF)
            {
                return 0;
            }

            int twice = U16(_bytes, _map + 6);
            int segments = twice / 2;
            int ends = _map + 14;
            int first = 0,
                last = segments - 1,
                found = -1;

            while (first <= last)
            {
                int middle = (first + last) / 2;

                if (U16(_bytes, ends + (2 * middle)) >= number)
                {
                    found = middle;
                    last = middle - 1;
                }
                else
                {
                    first = middle + 1;
                }
            }

            if (found < 0)
            {
                return 0;
            }

            int starts = ends + twice + 2;
            int start = U16(_bytes, starts + (2 * found));

            if (start > number)
            {
                return 0;
            }

            int delta = U16(_bytes, starts + twice + (2 * found));
            int rangeAt = starts + (2 * twice) + (2 * found);
            int range = U16(_bytes, rangeAt);

            if (range == 0)
            {
                return (number + delta) & 0xFFFF;
            }

            long glyph = rangeAt + (long)range + (2L * (number - start));

            if (glyph + 2 > _mapEnd)
            {
                return 0;
            }

            int index0 = U16(_bytes, (int)glyph);
            return index0 == 0 ? 0 : (index0 + delta) & 0xFFFF;
        }

        /// <summary>The names of a face's family in its <c>name</c> table, those of the platform 3 (Windows), its strings of UTF-16 big-endian, each language's in the table's order.</summary>
        private static string[] Families(byte[] bytes, int name, int length)
        {
            var found = new List<string>();
            int count = U16(bytes, name + 2);
            long strings = name + (long)U16(bytes, name + 4);
            int left = MostNameLetters;

            for (int i = 0; i < count && 6 + (12L * (i + 1)) <= length; i++)
            {
                int record = name + 6 + (12 * i);
                int size = U16(bytes, record + 8);
                long at = strings + U16(bytes, record + 10);

                if (
                    U16(bytes, record) != 3
                    || U16(bytes, record + 6) != 1
                    || size % 2 != 0
                    || at + size > name + (long)length
                    || size / 2 > left
                )
                {
                    continue;
                }

                left -= size / 2;
                var letters = new char[size / 2];

                for (int k = 0; k < letters.Length; k++)
                {
                    letters[k] = (char)U16(bytes, (int)at + (2 * k));
                }

                found.Add(new string(letters));
            }

            return found.ToArray();
        }

        /// <summary>
        /// Chooses the subtable of <c>cmap</c> a Windows font is read by, as Windows reads it: of the platform 3, encoding 10 and
        /// format 12, else encoding 1 and format 4, else the symbols', encoding 0 and format 4; false where it has none whole.
        /// </summary>
        private static bool Map(byte[] bytes, int cmap, int length, Tables tables)
        {
            int count = U16(bytes, cmap + 2);
            int best = 0;

            for (int i = 0; i < count && 4 + (8L * (i + 1)) <= length; i++)
            {
                int record = cmap + 4 + (8 * i);
                int platform = U16(bytes, record);
                int encoding = U16(bytes, record + 2);
                long offset = U32(bytes, record + 4);

                if (platform != 3 || offset + 16 > length)
                {
                    continue;
                }

                int at = cmap + (int)offset;
                int format = U16(bytes, at);
                int rank =
                    encoding == 10 && format == 12 ? 3
                    : encoding == 1 && format == 4 ? 2
                    : encoding == 0 && format == 4 ? 1
                    : 0;

                if (rank <= best || !Whole(bytes, at, format, cmap + length))
                {
                    continue;
                }

                best = rank;
                tables.Map = at;
                tables.Wide = format == 12;
                tables.Symbol = rank == 1;
            }

            return best > 0;
        }

        /// <summary>Whether a subtable of <c>cmap</c> holds all its segments, or groups, within the table.</summary>
        private static bool Whole(byte[] bytes, int at, int format, int end)
        {
            if (format == 12)
            {
                return at + 16 + (12L * U32(bytes, at + 12)) <= end;
            }

            return at + 16 + (4L * U16(bytes, at + 6)) <= end;
        }

        /// <summary>Where the offset table of a face starts: at 0, or the face's of a collection; -1 where the file has no such face or is too short to say.</summary>
        private static int Face(byte[] bytes, int face)
        {
            if (bytes == null || bytes.Length < 12)
            {
                return -1;
            }

            if (U32(bytes, 0) != OfCollection)
            {
                return face == 0 ? 0 : -1;
            }

            long start =
                face >= 0 && face < U32(bytes, 8) && 16 + (4L * face) <= bytes.Length
                    ? U32(bytes, 12 + (4 * face))
                    : -1;
            return start >= 0 && start + 12 <= bytes.Length ? (int)start : -1;
        }

        /// <summary>The place and length of a table of the face, false where it has none, or it runs past the file or is shorter than it has to be.</summary>
        private static bool Table(byte[] bytes, int face, int count, string tag, int least, out int at, out int length)
        {
            uint wanted = (uint)((tag[0] << 24) | (tag[1] << 16) | (tag[2] << 8) | tag[3]);

            for (int i = 0; i < count; i++)
            {
                int record = face + 12 + (16 * i);

                if (U32(bytes, record) == wanted)
                {
                    long offset = U32(bytes, record + 8);
                    long size = U32(bytes, record + 12);

                    if (size >= least && offset + size <= bytes.Length)
                    {
                        at = (int)offset;
                        length = (int)size;
                        return true;
                    }

                    break;
                }
            }

            at = 0;
            length = 0;
            return false;
        }

        private static bool Within(byte[] bytes, long at, long length) => at >= 0 && at + length <= bytes.Length;

        // Big-endian reads, nought past the end of the file, so that no read of a font cut short throws.
        private static int U16(byte[] bytes, int at) =>
            at >= 0 && at + 2 <= bytes.Length ? (bytes[at] << 8) | bytes[at + 1] : 0;

        private static int S16(byte[] bytes, int at) => (short)U16(bytes, at);

        private static long U32(byte[] bytes, int at) =>
            at >= 0 && at + 4 <= bytes.Length
                ? ((long)bytes[at] << 24) | ((long)bytes[at + 1] << 16) | ((long)bytes[at + 2] << 8) | bytes[at + 3]
                : 0;

        /// <summary>What the tables of a face give the font, gathered as they are read.</summary>
        private sealed class Tables
        {
            internal int Metrics { get; set; }

            internal int MetricsEnd { get; set; }

            internal int Advances { get; set; }

            internal int Letters { get; set; }

            internal int Loca { get; set; }

            internal bool LongLoca { get; set; }

            internal int Glyf { get; set; }

            internal int GlyfEnd { get; set; }

            internal int Map { get; set; }

            internal int MapEnd { get; set; }

            internal bool Wide { get; set; }

            internal bool Symbol { get; set; }

            internal double Descent { get; set; }

            internal string[] Families { get; set; }

            internal int Style { get; set; }

            internal int Em { get; set; }

            internal int Cell { get; set; }

            internal double Average { get; set; }

            internal bool Collection { get; set; }
        }
    }
}
