using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using GeometryHelper.Export;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// Reads a DXF file into the library's shapes: what <see cref="DxfWriter"/> writes, back to the bit where the file holds
    /// the number, and what AutoCAD and the other CAD programs write of the same kinds, from R12 to R2018.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The entities of the drawing are read in the order of the file, each with its layer, its colour and its handle: a
    /// POINT, LINE, RAY and XLINE as the point, segment, ray and line without ends they are; a LWPOLYLINE and a POLYLINE of
    /// the plane as a chain or a polygon, with arcs where an edge has a bulge; a 3D POLYLINE as a chain or a polygon in
    /// space; a polyface or polygon mesh as a body of its faces; a CIRCLE, ARC and whole ELLIPSE as themselves; a part of an
    /// ELLIPSE and a SPLINE as a spline, exactly; a 3DFACE as a triangle or a face, a SOLID or TRACE as a polygon; a TEXT and
    /// an MTEXT as a <see cref="DxfText"/>; a LEADER as its curve, the chain of its vertices or, splined, the spline fitted
    /// through them, as <see cref="DxfLeader.Explode"/> fits one; and a MULTILEADER as the lines of its leaders, as
    /// <see cref="DxfMLeader"/> sets them out. Entities of space are read as shapes of space unless
    /// <see cref="DxfReadOptions.PlanAs2D"/> asks for those lying on the floor as shapes of the plane. An INSERT is read as
    /// the entities of its block, each placed where the INSERT puts it, with the look it takes from the INSERT and the names
    /// of the blocks it was placed through (<see cref="DxfReadOptions.ExpandBlocks"/>); the blocks themselves are in
    /// <see cref="DxfDocument.Blocks"/>, and the layers of the layer table in <see cref="DxfDocument.LayerTable"/>.
    /// DIMENSION, HATCH, ATTRIB and the other types are left out and counted in <see cref="DxfDocument.Skipped"/>, and so is
    /// an entity with no shape to it, a LINE of no length among them; the entities of paper space are not read, and a
    /// warning counts them.
    /// </para>
    /// <para>
    /// Every number is read as the file prints it, the double nearest it on either runtime, so a file the library wrote
    /// gives back every coordinate, radius, bulge, knot and weight it holds to the bit: a polyline of the plane read with
    /// <see cref="DxfReadOptions.PlanAs2D"/> is the polyline written. What the file holds in another form comes back to the
    /// last place or two: the angles of an ARC are degrees in the file, an ELLIPSE keeps the end of its major axis and the
    /// ratio of its radii, and a circle, arc or polyline in a tilted plane keeps its coordinates in the plane's own system.
    /// </para>
    /// <para>
    /// A file that is not a DXF, or is cut short, is refused with a <see cref="FormatException"/> that names the line; a
    /// binary DXF is refused the same way. One entity that cannot be read never stops the others.
    /// </para>
    /// <code>
    /// DxfDocument drawing = DxfReader.Read("plan.dxf", new DxfReadOptions { PlanAs2D = true });
    /// foreach (GeoPolygonArc2 outline in drawing.OfType&lt;GeoPolygonArc2&gt;()) { ... }
    /// </code>
    /// </remarks>
    public static partial class DxfReader
    {
        private static readonly byte[] BinaryMark = Encoding.ASCII.GetBytes("AutoCAD Binary DXF");

        /// <summary>
        /// Reads a DXF file from a path.
        /// </summary>
        /// <param name="path">The path of the file.</param>
        /// <param name="options">How to read it; null reads it with the defaults of <see cref="DxfReadOptions"/>.</param>
        /// <returns>The entities of the file and what it says of itself.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the path is null.</exception>
        /// <exception cref="FormatException">Thrown when the file is not a DXF, is binary, or is cut short, the message naming the line; or when its header names a code page that does not read each byte of ASCII as itself, such as UTF-16 or ISO-2022, the message naming the page.</exception>
        /// <exception cref="IOException">Thrown when the file cannot be read.</exception>
        /// <remarks>
        /// The text of a file from R2007 on is UTF-8; that of an older one is in the code page its header names
        /// (<c>$DWGCODEPAGE</c>, ANSI_1252 when it names none), where the runtime has it: Windows-1252 always, and the others
        /// on .NET Framework, or on .NET (Core) once the caller has registered <c>CodePagesEncodingProvider.Instance</c> with
        /// <see cref="Encoding.RegisterProvider(EncodingProvider)"/>; without it such a file is read as Latin-1 with a warning.
        /// Letters beyond ASCII written as escapes, <c>\U+00E9</c> for an e acute as <see cref="DxfWriter"/> writes them, are
        /// read as the letters.
        /// </remarks>
        public static DxfDocument Read(string path, DxfReadOptions options = null)
        {
            if (path == null)
            {
                throw new ArgumentNullException(nameof(path));
            }

            byte[] bytes = File.ReadAllBytes(path);
            return FromBytes(bytes, bytes.Length, options, "'" + Path.GetFileName(path) + "'");
        }

        /// <summary>
        /// Reads a DXF file from a stream, from where the stream stands to its end.
        /// </summary>
        /// <param name="stream">The stream; it is read to its end and left open.</param>
        /// <param name="options">How to read it; null reads it with the defaults of <see cref="DxfReadOptions"/>.</param>
        /// <returns>The entities of the file and what it says of itself.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the stream is null.</exception>
        /// <exception cref="FormatException">Thrown when the file is not a DXF, is binary, or is cut short, the message naming the line; or when its header names a code page that does not read each byte of ASCII as itself, such as UTF-16 or ISO-2022, the message naming the page.</exception>
        /// <remarks>The text is decoded as <see cref="Read(string, DxfReadOptions)"/> decodes a file's.</remarks>
        public static DxfDocument Read(Stream stream, DxfReadOptions options = null)
        {
            if (stream == null)
            {
                throw new ArgumentNullException(nameof(stream));
            }

            // Sized to what is left of a stream that can say, so that the copy is made once and read where it lies.
            int left = stream.CanSeek ? (int)Math.Min(int.MaxValue, Math.Max(0L, stream.Length - stream.Position)) : 0;

            using (var copy = new MemoryStream(left))
            {
                stream.CopyTo(copy);
                return FromBytes(copy.GetBuffer(), (int)copy.Length, options, "a stream");
            }
        }

        /// <summary>
        /// Reads a DXF file from its text.
        /// </summary>
        /// <param name="text">The text of the file, as <see cref="DxfWriter.ToString"/> gives it; lines may end in a line feed or in a carriage return and a line feed.</param>
        /// <param name="options">How to read it; null reads it with the defaults of <see cref="DxfReadOptions"/>.</param>
        /// <returns>The entities of the file and what it says of itself.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the text is null.</exception>
        /// <exception cref="FormatException">Thrown when the text is not a DXF, is binary, or is cut short; the message names the line.</exception>
        public static DxfDocument Parse(string text, DxfReadOptions options = null)
        {
            if (text == null)
            {
                throw new ArgumentNullException(nameof(text));
            }

            return new Reading(options ?? new DxfReadOptions()).Run(
                text.Length > 0 && text[0] == '﻿' ? text.Substring(1) : text,
                "a text",
                null
            );
        }

        #region Decoding

        /// <summary>A file's text from the first length bytes of an array, decoded.</summary>
        private static DxfDocument FromBytes(byte[] bytes, int length, DxfReadOptions options, string source)
        {
            if (StartsWith(bytes, length, BinaryMark))
            {
                throw Binary();
            }

            var warnings = new List<string>();
            TextDecoding decoding = TextDecoding.Of(bytes, length, warnings);
            string text = decoding.GetString(bytes, decoding.Start, length - decoding.Start);

            return new Reading(options ?? new DxfReadOptions()).Run(text, source, warnings);
        }

        private static readonly Encoding Latin1 = Encoding.GetEncoding("iso-8859-1");

        /// <summary>
        /// How the bytes of a file are read as text, chosen once for the whole file: Latin-1 for a file all ASCII, after the
        /// mark of UTF-8 where it has one. A line reads the same alone as within the whole, as AutoCAD reads a file line by
        /// line: a file in a code page of letters of more than one byte, such as 932, is split into its lines at the byte 0x0A
        /// before it is read, so that a byte that opens a letter at the end of a line does not take the line feed after it; in
        /// any other the line feed is the one byte 0x0A already.
        /// </summary>
        internal sealed class TextDecoding
        {
            private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

            private readonly Encoding _encoding;
            private readonly bool _windows1252;
            private readonly bool _byLine;

            private TextDecoding(int start, Encoding encoding, bool windows1252, string codePage, bool byLine = false)
            {
                Start = start;
                _encoding = encoding;
                _windows1252 = windows1252;
                CodePage = codePage;
                _byLine = byLine;
            }

            /// <summary>Where the text begins: after the three bytes of the mark of UTF-8 where the file has it, else at 0.</summary>
            internal int Start { get; }

            /// <summary>
            /// The code page the text was read in, where the file's bytes beyond ASCII asked for one: <c>UTF-8</c>,
            /// <c>ANSI_1252</c>, <c>ANSI_932</c> and so on, or <c>ISO-8859-1</c> where the runtime has not the page the
            /// header names; null for a file all ASCII, which reads the same in any of them.
            /// </summary>
            internal string CodePage { get; }

            /// <summary>
            /// The code page a file's text is in: the one it was read in, or for a file all ASCII, which reads the same in any,
            /// the one its letters beyond ASCII would be read in: UTF-8 where it has the mark or is of R2007 or later, else
            /// that its header names, as <c>ANSI_</c> and its number, ANSI_1252 where it names none.
            /// </summary>
            internal string CodePageFor(string version, string named)
            {
                if (CodePage != null)
                {
                    return CodePage;
                }

                return Start > 0 || string.CompareOrdinal(version ?? string.Empty, "AC1021") >= 0
                    ? "UTF-8"
                    : "ANSI_" + Number(CodePageNumber(named));
            }

            /// <summary>
            /// The decoding a file all ASCII has once letters beyond ASCII are written into it, for <see cref="DxfFile"/>: the
            /// one <see cref="Of"/> gives such a file, UTF-8 where it has the mark or is of R2007 or later, else the page its
            /// header names; null where the runtime has not that page, or it does not read each byte of ASCII as itself.
            /// </summary>
            internal TextDecoding WithLetters(string version, string named)
            {
                if (Start > 0 || string.CompareOrdinal(version ?? string.Empty, "AC1021") >= 0)
                {
                    return new TextDecoding(Start, StrictUtf8, false, "UTF-8");
                }

                int number = CodePageNumber(named);

                if (number == 1252)
                {
                    return new TextDecoding(Start, Latin1, true, "ANSI_1252");
                }

                Encoding page;

                try
                {
                    page = Encoding.GetEncoding(number);
                }
                catch (Exception e) when (e is ArgumentException || e is NotSupportedException)
                {
                    return null;
                }

                return WritesAscii(page)
                    ? new TextDecoding(Start, page, false, "ANSI_" + Number(number), !page.IsSingleByte)
                    : null;
            }

            /// <summary>
            /// The decoding whose <see cref="Encode"/> gives the bytes of a text in the code page <paramref name="named"/>
            /// (<c>ANSI_1252</c>, <c>ANSI_932</c>), for the texts of a DWG of AutoCAD 2004 or before; where the runtime has not
            /// that page every letter beyond ASCII comes out as its escape.
            /// </summary>
            internal static TextDecoding OfPage(string named)
            {
                var none = new TextDecoding(0, Latin1, false, null);
                return none.WithLetters("AC1018", named) ?? none;
            }

            /// <summary>
            /// The bytes of a file given as its text, for <see cref="DxfFile"/>, as AutoCAD would have saved them: UTF-8 where it
            /// is all ASCII, has the mark of UTF-8 at its start or is of R2007 or later; else in the code page its header names,
            /// ANSI_1252 where it names none, a letter the page lacks written as its escape (<c>\U+0110</c>), and every letter
            /// beyond ASCII as its escape where the runtime has not the page. The decoding that reads them back is given where
            /// the bytes are in a page, null where <see cref="Of"/> finds it from them.
            /// </summary>
            internal static byte[] OfText(string text, out TextDecoding decoding)
            {
                decoding = null;
                byte[] utf8 = new UTF8Encoding(false).GetBytes(text);

                // As many bytes as letters: all ASCII.
                if (utf8.Length == text.Length)
                {
                    return utf8;
                }

                bool bom = text[0] == '\uFEFF';
                string version = null;
                string codePage = null;

                if (!bom)
                {
                    Header(text, out version, out codePage);
                }

                if (bom || string.CompareOrdinal(version ?? string.Empty, "AC1021") >= 0)
                {
                    return EscapeSurrogatesUtf8(text, utf8);
                }

                var none = new TextDecoding(0, Latin1, false, null);
                TextDecoding page = none.WithLetters(version, codePage) ?? none;
                var bytes = new MemoryStream(text.Length + 16);
                var chunk = new byte[4096];
                int at = 0;
                bool beyond = false;

                // The runs of ASCII copied as they are, each run of other letters encoded as one: a file is mostly ASCII.
                while (at < text.Length)
                {
                    int end = at;

                    while (end < text.Length && text[end] < 0x80)
                    {
                        end++;
                    }

                    for (int from = at; from < end; from += chunk.Length)
                    {
                        int count = Math.Min(chunk.Length, end - from);
                        Encoding.ASCII.GetBytes(text, from, count, chunk, 0);
                        bytes.Write(chunk, 0, count);
                    }

                    at = end;

                    while (end < text.Length && text[end] >= 0x80)
                    {
                        end++;
                    }

                    if (end > at)
                    {
                        byte[] letters = page.Encode(text.Substring(at, end - at));
                        beyond |= Array.Exists(letters, b => b >= 0x80);
                        bytes.Write(letters, 0, letters.Length);
                        at = end;
                    }
                }

                byte[] written = bytes.ToArray();

                // Letters of a code page whose bytes the next reader would take for UTF-8 are written as their escapes instead, as
                // DxfFile writes a letter it adds.
                if (beyond && ReadsAsUtf8(written, 0, written.Length, CodePageNumber(codePage)))
                {
                    return DxfFile.Escaped(text);
                }

                decoding = page.CodePage != null && beyond ? page : null;
                return written;
            }

            /// <summary>
            /// Returns <paramref name="utf8"/> untouched when <paramref name="text"/> has no UTF-16 surrogates, or re-encodes
            /// it as UTF-8 with every surrogate escaped as <c>\U+XXXX</c> so AutoCAD 2021 opens the DXF without a read error.
            /// </summary>
            private static byte[] EscapeSurrogatesUtf8(string text, byte[] utf8)
            {
                int first = -1;

                for (int i = 0; i < text.Length; i++)
                {
                    if (char.IsSurrogate(text[i]))
                    {
                        first = i;
                        break;
                    }
                }

                if (first < 0)
                {
                    return utf8;
                }

                var escaped = new StringBuilder(text.Length + 16);
                escaped.Append(text, 0, first);

                for (int i = first; i < text.Length; i++)
                {
                    char c = text[i];

                    if (char.IsSurrogate(c))
                    {
                        escaped.Append("\\U+").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        escaped.Append(c);
                    }
                }

                return new UTF8Encoding(false).GetBytes(escaped.ToString());
            }

            /// <summary>
            /// The bytes a text is written as, for <see cref="DxfFile"/>, so that this decoding reads it back: in UTF-8 where the
            /// text is read as UTF-8, else in the code page it is read in, a letter the page cannot hold written as its escape
            /// (<c>\U+00E9</c>), as AutoCAD reads one in any page; and every letter beyond ASCII as its escape where the text is
            /// read in no page of the file's own: a file all ASCII, or one in a page the runtime has not, read as Latin-1. A letter
            /// beyond U+FFFF is written as the escapes of its two halves in UTF-8 too, as AutoCAD 2021 opens no DXF that holds its
            /// four bytes (a DXF read error on the line after it) and reads the escapes as the letter.
            /// </summary>
            internal byte[] Encode(string text)
            {
                bool ascii = true;

                foreach (char c in text)
                {
                    ascii &= c < 0x80;
                }

                if (ascii)
                {
                    return Encoding.ASCII.GetBytes(text);
                }

                bool own = CodePage != null && CodePage != "ISO-8859-1";
                Encoding strict = own && !_windows1252 ? Strict() : null;
                var bytes = new List<byte>(text.Length + 8);

                for (int i = 0; i < text.Length; i++)
                {
                    char c = text[i];
                    int units =
                        char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ? 2 : 1;

                    if (c < 0x80)
                    {
                        bytes.Add((byte)c);
                        continue;
                    }

                    byte[] letter = null;

                    if (own && _windows1252)
                    {
                        int at =
                            c >= ' ' && c <= 'ÿ' ? c
                            : Array.IndexOf(High1252, c) >= 0 ? 0x80 + Array.IndexOf(High1252, c)
                            : -1;
                        letter = at >= 0 ? new[] { (byte)at } : null;
                    }
                    else if (strict != null && !(units == 2 && CodePage == "UTF-8"))
                    {
                        try
                        {
                            letter = strict.GetBytes(text.Substring(i, units));
                        }
                        catch (EncoderFallbackException)
                        {
                            letter = null;
                        }
                    }

                    if (letter == null)
                    {
                        for (int u = 0; u < units; u++)
                        {
                            bytes.AddRange(
                                Encoding.ASCII.GetBytes(
                                    "\\U+" + ((int)text[i + u]).ToString("X4", CultureInfo.InvariantCulture)
                                )
                            );
                        }
                    }
                    else
                    {
                        bytes.AddRange(letter);
                    }

                    i += units - 1;
                }

                return bytes.ToArray();
            }

            /// <summary>The encoding of the page the text is read in, refusing a letter it cannot hold rather than putting another.</summary>
            private Encoding Strict() =>
                _encoding is UTF8Encoding
                    ? new UTF8Encoding(false, true)
                    : Encoding.GetEncoding(
                        _encoding.CodePage,
                        EncoderFallback.ExceptionFallback,
                        DecoderFallback.ReplacementFallback
                    );

            /// <summary>
            /// The decoding of a file, the same on either runtime: UTF-8 where it has the mark or is of R2007 or later; else the
            /// code page of its header where that names one other than Windows-1252 and the runtime has it, a Chinese, Japanese or
            /// Korean file whose two-byte letters read as UTF-8 by chance (the 全 and 图 of GBK, C8 AB and CD BC) still read in its
            /// page; else, of Windows-1252 or no page named, UTF-8 where its bytes are UTF-8 (see
            /// <see cref="ReadsAsUtf8(byte[], int, int, int)"/>), said in a warning, else Windows-1252 by a table of its own, since
            /// .NET 10 does not have it. A page the runtime has not gives UTF-8 where the bytes are UTF-8, else Latin-1, said in a warning.
            /// </summary>
            internal static TextDecoding Of(byte[] bytes, int length, List<string> warnings)
            {
                bool marked = length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
                int start = marked ? 3 : 0;
                bool ascii = true;

                for (int i = start; i < length && ascii; i++)
                {
                    ascii = bytes[i] < 0x80;
                }

                if (ascii)
                {
                    return new TextDecoding(start, Latin1, false, null);
                }

                // The header alone, up to its ENDSEC: the whole of a drawing of 800 MB made a string of 1.6 GB to be read of
                // two variables.
                string latin = Latin1.GetString(bytes, start, FirstSectionEnd(bytes, start, length) - start);
                Header(latin, out string version, out string codePage);

                if (marked || string.CompareOrdinal(version ?? string.Empty, "AC1021") >= 0)
                {
                    if (IsUtf8(bytes, start, length))
                    {
                        return new TextDecoding(start, StrictUtf8, false, "UTF-8");
                    }

                    warnings.Add(
                        "The file is of R2007 or later"
                            + (marked ? ", or marked as UTF-8," : string.Empty)
                            + " so its text is UTF-8, but some of its bytes are not: each was read as the replacement character U+FFFD."
                    );
                    return new TextDecoding(start, Encoding.UTF8, false, "UTF-8");
                }

                int number = CodePageNumber(codePage);

                if (number == 1252)
                {
                    if (ReadsAsUtf8(bytes, start, length, number))
                    {
                        warnings.Add(UtfWarning);
                        return new TextDecoding(start, StrictUtf8, false, "UTF-8");
                    }

                    return new TextDecoding(start, Latin1, true, "ANSI_1252");
                }

                Encoding page;

                try
                {
                    page = Encoding.GetEncoding(number);
                }
                catch (Exception e) when (e is ArgumentException || e is NotSupportedException)
                {
                    if (IsUtf8(bytes, start, length))
                    {
                        warnings.Add(UtfWarning);
                        return new TextDecoding(start, StrictUtf8, false, "UTF-8");
                    }

                    warnings.Add(
                        "The file is in the code page "
                            + (codePage ?? "ANSI_1252")
                            + " ("
                            + Number(number)
                            + "), which this runtime does not have, so its text was read as Latin-1 and a letter beyond ASCII in a name may be another; save the drawing as a DXF of R2007 or later, whose text is UTF-8, to read it right."
                    );
                    return new TextDecoding(start, Latin1, false, "ISO-8859-1");
                }

                // A DXF is written in ASCII, its group codes and the words of its structure, each byte its letter wherever it
                // stands: a page that reads one otherwise, alone, is not one a DXF can be in. UTF-16 (1200, 1201) and EBCDIC
                // (37) read the letters as others, and ISO-2022 (50220 to 50229), HZ (52936) and UTF-7 (65000) read an escape,
                // a shift or a sign as a change of state, which they leave out of the text.
                if (!WritesAscii(page))
                {
                    throw new FormatException(
                        "This is not a DXF that can be read: its header names the code page "
                            + codePage
                            + " ("
                            + Number(number)
                            + "), which does not read each byte of ASCII alone as itself, as the group codes of a DXF are read."
                    );
                }

                return new TextDecoding(start, page, false, "ANSI_" + Number(number), !page.IsSingleByte);
            }

            /// <summary>
            /// The text of a part of the bytes, split into its lines at the byte 0x0A in a code page that has letters of more
            /// than one byte, each line read alone without the carriage return that ends it.
            /// </summary>
            internal string GetString(byte[] bytes, int index, int count)
            {
                if (_byLine)
                {
                    return ByLine(bytes, index, count);
                }

                string text = _encoding.GetString(bytes, index, count);
                return _windows1252 ? Windows1252(text) : text;
            }

            private string ByLine(byte[] bytes, int index, int count)
            {
                int end = index + count;

                if (
                    Array.IndexOf(bytes, (byte)'\n', index, count) < 0
                    && Array.IndexOf(bytes, (byte)'\r', index, count) < 0
                )
                {
                    return _encoding.GetString(bytes, index, count);
                }

                var text = new StringBuilder(count);
                int at = index;

                while (at < end)
                {
                    int feed = Array.IndexOf(bytes, (byte)'\n', at, end - at);
                    int stop = feed < 0 ? end : feed;
                    bool cr = stop > at && bytes[stop - 1] == '\r';
                    text.Append(_encoding.GetString(bytes, at, (cr ? stop - 1 : stop) - at));

                    if (cr)
                    {
                        text.Append('\r');
                    }

                    if (feed < 0)
                    {
                        break;
                    }

                    text.Append('\n');
                    at = feed + 1;
                }

                return text.ToString();
            }

            /// <summary>Whether a code page reads each byte of ASCII, 0x00 to 0x7F, alone, as that letter.</summary>
            private static bool WritesAscii(Encoding page)
            {
                var one = new byte[1];

                for (int b = 0; b < 0x80; b++)
                {
                    one[0] = (byte)b;
                    string read = page.GetString(one);

                    if (read.Length != 1 || read[0] != (char)b)
                    {
                        return false;
                    }
                }

                return true;
            }

            private const string UtfWarning =
                "The file is of a version before R2007, whose text is in a code page, but its text is UTF-8 and was read as such.";

            /// <summary>
            /// Whether a file before R2007 that names the code page <paramref name="number"/> (1252 where it names none) is read as
            /// UTF-8: its bytes beyond ASCII are UTF-8 and the page is Windows-1252, since any other page is the file's word and
            /// two letters of GBK, Shift-JIS or Big5 are UTF-8 by chance. Of Windows-1252 the bytes have to be UTF-8 beyond a
            /// chance too: a letter of three or four bytes, or a letter of two bytes of any lead but D7 and D8 (the ü of Grün,
            /// C3 BC; the ư of Thư, C6 B0; the Φ of Φ12, CE A6), or two letters of two bytes one after the other. A lone letter
            /// of two bytes of the lead D7 or D8, the Arabic ر as D8 B1, is as likely the Ø± or the × of Windows-1252 and is read
            /// as that.
            /// </summary>
            internal static bool ReadsAsUtf8(byte[] bytes, int start, int length, int number)
            {
                if (number != 1252 || !IsUtf8(bytes, start, length))
                {
                    return false;
                }

                bool pair = false;

                for (int i = start; i < length; i++)
                {
                    byte b = bytes[i];

                    if (b < 0x80)
                    {
                        pair = false;
                        continue;
                    }

                    if (b >= 0xE0 || (b != 0xD7 && b != 0xD8) || pair)
                    {
                        return true;
                    }

                    pair = true;
                    i++;
                }

                return false;
            }

            /// <summary>
            /// Where the line after the first ENDSEC begins, the line before it its code 0: a value is followed by a code, a
            /// number, so that no value of 0 before a value ENDSEC is taken for one. The length where there is none.
            /// </summary>
            private static int FirstSectionEnd(byte[] bytes, int start, int length)
            {
                bool zero = false;

                for (int at = start; at < length; )
                {
                    int feed = Array.IndexOf(bytes, (byte)'\n', at, length - at);
                    int next = feed < 0 ? length : feed + 1;
                    int from = at;
                    int to = feed < 0 ? length : feed;

                    while (from < to && (bytes[from] == ' ' || bytes[from] == '\t'))
                    {
                        from++;
                    }

                    while (to > from && (bytes[to - 1] == ' ' || bytes[to - 1] == '\t' || bytes[to - 1] == '\r'))
                    {
                        to--;
                    }

                    if (
                        zero
                        && to - from == 6
                        && bytes[from] == 'E'
                        && bytes[from + 1] == 'N'
                        && bytes[from + 2] == 'D'
                        && bytes[from + 3] == 'S'
                        && bytes[from + 4] == 'E'
                        && bytes[from + 5] == 'C'
                    )
                    {
                        return next;
                    }

                    zero = to - from == 1 && bytes[from] == '0';
                    at = next;
                }

                return length;
            }

            private static bool IsUtf8(byte[] bytes, int start, int length)
            {
                try
                {
                    StrictUtf8.GetCharCount(bytes, start, length - start);
                    return true;
                }
                catch (DecoderFallbackException)
                {
                    return false;
                }
            }
        }

        // The letters Windows-1252 has at 0x80 to 0x9F, where Latin-1 has control characters; the five it leaves out are
        // those characters, as .NET Framework reads them.
        private static readonly char[] High1252 =
        {
            '\u20AC',
            '\u0081',
            '\u201A',
            '\u0192',
            '\u201E',
            '\u2026',
            '\u2020',
            '\u2021',
            '\u02C6',
            '\u2030',
            '\u0160',
            '\u2039',
            '\u0152',
            '\u008D',
            '\u017D',
            '\u008F',
            '\u0090',
            '\u2018',
            '\u2019',
            '\u201C',
            '\u201D',
            '\u2022',
            '\u2013',
            '\u2014',
            '\u02DC',
            '\u2122',
            '\u0161',
            '\u203A',
            '\u0153',
            '\u009D',
            '\u017E',
            '\u0178',
        };

        /// <summary>The text of Windows-1252 bytes, from their Latin-1 reading, in which every other byte is already its letter.</summary>
        internal static string Windows1252(string latin)
        {
            var text = new StringBuilder(latin.Length);

            foreach (char c in latin)
            {
                text.Append(c >= '\u0080' && c <= '\u009F' ? High1252[c - 0x80] : c);
            }

            return text.ToString();
        }

        /// <summary>The number of a code page as <c>$DWGCODEPAGE</c> names it: ANSI_1252 is 1252; 1252 where it names none.</summary>
        private static int CodePageNumber(string codePage)
        {
            if (codePage == null)
            {
                return 1252;
            }

            int end = codePage.Length;
            int at = end;

            while (at > 0 && char.IsDigit(codePage[at - 1]))
            {
                at--;
            }

            return
                at < end
                && int.TryParse(codePage.Substring(at), NumberStyles.None, CultureInfo.InvariantCulture, out int number)
                && number > 0
                ? number
                : 1252;
        }

        /// <summary>
        /// The version and the code page a header names, read from the text as Latin-1 gives it, which keeps every byte of
        /// ASCII where it is; null for one it does not name, and both null where the text is not a DXF.
        /// </summary>
        private static void Header(string text, out string version, out string codePage)
        {
            version = null;
            codePage = null;

            try
            {
                var pairs = new Pairs(text);
                string variable = null;
                bool inHeader = false;

                while (pairs.Next(out int code, out string value, out _))
                {
                    if (code == 0)
                    {
                        if (inHeader)
                        {
                            return;
                        }

                        if (
                            value.Trim() == "SECTION"
                            && pairs.Next(out int nameCode, out string name, out _)
                            && nameCode == 2
                        )
                        {
                            inHeader = name.Trim() == "HEADER";

                            if (!inHeader)
                            {
                                return;
                            }
                        }

                        continue;
                    }

                    if (!inHeader)
                    {
                        continue;
                    }

                    if (code == 9)
                    {
                        variable = value.Trim();
                    }
                    else if (code == 1 && variable == "$ACADVER")
                    {
                        version = value.Trim();
                    }
                    else if (code == 3 && variable == "$DWGCODEPAGE")
                    {
                        codePage = value.Trim();
                    }
                }
            }
            catch (FormatException)
            {
                // Not a DXF: the reading proper says so, with the line.
            }
        }

        /// <summary>Whether the first length bytes of an array begin with a mark.</summary>
        private static bool StartsWith(byte[] bytes, int length, byte[] mark)
        {
            if (length < mark.Length)
            {
                return false;
            }

            for (int i = 0; i < mark.Length; i++)
            {
                if (bytes[i] != mark[i])
                {
                    return false;
                }
            }

            return true;
        }

        private static FormatException Binary() =>
            new FormatException(
                "This is a binary DXF, which is not read: save the drawing as an ASCII DXF and read that."
            );

        #endregion

        #region The file

        /// <summary>
        /// The pairs of lines a DXF is made of, a group code and its value, read one after another with the number of the
        /// line the code is on. A code may be padded with spaces, as the writers pad it to three places; a line may end in
        /// a carriage return and a line feed.
        /// </summary>
        private sealed class Pairs
        {
            private readonly string _text;
            private int _at;
            private int _line;

            internal Pairs(string text)
            {
                _text = text;
            }

            /// <summary>The number of the last line read.</summary>
            internal int Line => _line;

            /// <summary>
            /// Reads the next pair, passing over comments (group 999); false at the end of the text.
            /// </summary>
            /// <exception cref="FormatException">Thrown when a code is not a whole number, or the text ends after a code with no value.</exception>
            internal bool Next(out int code, out string value, out int line)
            {
                while (true)
                {
                    code = 0;
                    value = null;
                    line = _line + 1;

                    if (!NextLine(out int start, out int end))
                    {
                        return false;
                    }

                    if (!TryCode(_text, start, end, out code))
                    {
                        string said =
                            _text.Substring(start, Math.Min(end - start, 24))
                            + (end - start > 24 ? "..." : string.Empty);
                        throw new FormatException(
                            "This is not a DXF that can be read: line "
                                + Number(line)
                                + " should be a group code, a whole number, and is '"
                                + said
                                + "'."
                        );
                    }

                    if (!NextLine(out start, out end))
                    {
                        throw new FormatException(
                            "The DXF is cut short: the group code "
                                + Number(code)
                                + " on line "
                                + Number(line)
                                + ", the last, has no value after it."
                        );
                    }

                    value = _text.Substring(start, end - start);

                    if (code != 999)
                    {
                        return true;
                    }
                }
            }

            private bool NextLine(out int start, out int end)
            {
                start = _at;
                end = _at;

                if (_at >= _text.Length)
                {
                    return false;
                }

                int feed = _text.IndexOf('\n', _at);
                end = feed < 0 ? _text.Length : feed;
                _at = feed < 0 ? _text.Length : feed + 1;
                _line++;

                if (end > start && _text[end - 1] == '\r')
                {
                    end--;
                }

                return true;
            }

            private static bool TryCode(string text, int start, int end, out int code)
            {
                code = 0;

                while (start < end && (text[start] == ' ' || text[start] == '\t'))
                {
                    start++;
                }

                while (end > start && (text[end - 1] == ' ' || text[end - 1] == '\t'))
                {
                    end--;
                }

                bool negative = start < end && text[start] == '-';

                if (negative)
                {
                    start++;
                }

                if (start == end || end - start > 9)
                {
                    return false;
                }

                for (int i = start; i < end; i++)
                {
                    char c = text[i];

                    if (c < '0' || c > '9')
                    {
                        return false;
                    }

                    code = code * 10 + (c - '0');
                }

                code = negative ? -code : code;
                return true;
            }
        }

        /// <summary>
        /// One record of the file: an entity, a table entry, a block's own header; the groups after its 0, with the reals
        /// among them read once.
        /// </summary>
        internal sealed class Record
        {
            private int[] _codes = new int[16];
            private string[] _values = new string[16];
            private double[] _numbers;
            private string _unreadable;
            private IReadOnlyList<DxfTypedValue> _groups;

            internal Record(string type, int line)
            {
                Type = type;
                Line = line;
            }

            internal string Type { get; }

            internal int Line { get; }

            internal int Count { get; private set; }

            internal void Add(int code, string value)
            {
                if (Count == _codes.Length)
                {
                    Array.Resize(ref _codes, Count * 2);
                    Array.Resize(ref _values, Count * 2);
                }

                _codes[Count] = code;
                _values[Count] = value;
                Count++;
            }

            /// <summary>The records that belong to this one and follow it: the VERTEX records and the SEQEND of a POLYLINE.</summary>
            internal List<Record> Following { get; set; }

            /// <summary>
            /// The groups of the record as the file has them, those of the records following it after each one's group 0;
            /// made once, and shared by every entity made of the record.
            /// </summary>
            internal IReadOnlyList<DxfTypedValue> Groups()
            {
                if (_groups == null)
                {
                    var groups = new List<DxfTypedValue>(Count);

                    for (int i = 0; i < Count; i++)
                    {
                        groups.Add(DxfTypedValue.Read(_codes[i], _values[i]));
                    }

                    if (Following != null)
                    {
                        foreach (Record next in Following)
                        {
                            groups.Add(DxfTypedValue.Read(0, next.Type));

                            for (int i = 0; i < next.Count; i++)
                            {
                                groups.Add(DxfTypedValue.Read(next._codes[i], next._values[i]));
                            }
                        }
                    }

                    _groups = groups.AsReadOnly();
                }

                return _groups;
            }

            internal int CodeAt(int index) => _codes[index];

            /// <summary>The value at an index, as the file prints it.</summary>
            internal string ValueAt(int index) => _values[index];

            /// <summary>The real at an index, read by <see cref="Unreadable"/>.</summary>
            internal double NumberAt(int index) => _numbers[index];

            internal int IndexOf(int code)
            {
                for (int i = 0; i < Count; i++)
                {
                    if (_codes[i] == code)
                    {
                        return i;
                    }
                }

                return -1;
            }

            internal bool Has(int code) => IndexOf(code) >= 0;

            /// <summary>
            /// The groups before the first of a code, as a record of their own with their reals read: an MTEXT's own, before
            /// the object embedded in it (101), whose groups 10, 11, 40 and the others are the columns', not the text's. The
            /// record itself where it has no such group.
            /// </summary>
            internal Record Before(int code)
            {
                int at = IndexOf(code);

                if (at < 0)
                {
                    return this;
                }

                var own = new Record(Type, Line);

                for (int i = 0; i < at; i++)
                {
                    own.Add(_codes[i], _values[i]);
                }

                own.Unreadable();
                return own;
            }

            internal string Text(int code)
            {
                int at = IndexOf(code);
                return at < 0 ? null : _values[at];
            }

            /// <summary>The real of the first group of a code; false where there is none.</summary>
            internal bool TryReal(int code, out double value)
            {
                int at = IndexOf(code);
                value = at < 0 ? 0.0 : _numbers[at];
                return at >= 0;
            }

            internal double Real(int code, double fallback) => TryReal(code, out double value) ? value : fallback;

            internal bool TryInt(int code, out int value)
            {
                value = 0;
                string text = Text(code);
                return text != null
                    && int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
            }

            internal int Int(int code, int fallback)
            {
                string text = Text(code);
                return
                    text != null
                    && int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
                    ? value
                    : fallback;
            }

            /// <summary>
            /// Reads every real of the record, and says which group, if any, holds a number that is not one: NaN, an
            /// infinity, a word. The groups of 10 to 59, 110 to 149 and 210 to 239 are reals, and those of 60 to 99, 170 to
            /// 179, 270 to 289, 370 to 379 and 420 to 429 whole numbers. Read once: a record of a block is read again for
            /// every INSERT that places it.
            /// </summary>
            internal string Unreadable()
            {
                if (_numbers == null)
                {
                    _unreadable = ReadNumbers();
                }

                return _unreadable;
            }

            private string ReadNumbers()
            {
                _numbers = new double[Count];

                for (int i = 0; i < Count; i++)
                {
                    int c = _codes[i];
                    bool real = (c >= 10 && c <= 59) || (c >= 110 && c <= 149) || (c >= 210 && c <= 239);
                    bool whole =
                        (c >= 60 && c <= 99)
                        || (c >= 170 && c <= 179)
                        || (c >= 270 && c <= 289)
                        || (c >= 370 && c <= 379)
                        || (c >= 420 && c <= 429);

                    if (real)
                    {
                        if (!Numbers.TryRead(_values[i], out _numbers[i]))
                        {
                            // The thickness is of the look: one that cannot be read is left out, not the entity.
                            if (c == 39)
                            {
                                _numbers[i] = double.NaN;
                                continue;
                            }

                            return Said(_values[i]) + " in group " + Number(c);
                        }
                    }
                    else if (
                        whole
                        && c != 62
                        && c != 370
                        && c != 420
                        && !int.TryParse(_values[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out _)
                    )
                    {
                        return Said(_values[i]) + " in group " + Number(c);
                    }
                }

                return null;
            }

            private static string Said(string value)
            {
                string trimmed = value.Trim();
                return "'" + (trimmed.Length <= 24 ? trimmed : trimmed.Substring(0, 24) + "...") + "'";
            }
        }

        private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

        private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);

        #endregion

        /// <summary>
        /// One reading of a file: the sections walked, the layers and the header taken, the entities made shapes.
        /// </summary>
        private sealed partial class Reading
        {
            private readonly bool _planAs2D;
            private readonly bool _toMillimetres;
            private readonly Tolerance _tolerance;
            private readonly bool _keepGroups;
            private readonly bool _expandBlocks;
            private readonly Dictionary<string, string> _interned = new Dictionary<string, string>(
                StringComparer.Ordinal
            );
            private readonly List<DxfShape> _entities = new List<DxfShape>();
            private readonly List<string> _layers = new List<string>();
            private readonly Dictionary<string, string> _layerNames = new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase
            );
            private readonly SortedDictionary<string, int> _skipped = new SortedDictionary<string, int>(
                StringComparer.Ordinal
            );
            private readonly SortedDictionary<string, SortedDictionary<string, int>> _reasons = new SortedDictionary<
                string,
                SortedDictionary<string, int>
            >(StringComparer.Ordinal);
            private readonly List<string> _warnings = new List<string>();
            private string _version;
            private int _unitCode = -1;
            private bool _hasUnitCode;
            private double _scale = 1.0;
            private int _paperEntities;

            internal Reading(DxfReadOptions options)
            {
                _planAs2D = options.PlanAs2D;
                _toMillimetres = options.ToMillimeters;
                _tolerance = options.Tolerance;
                _keepGroups = options.KeepGroups;
                _expandBlocks = options.ExpandBlocks;
                _budget = new Budget(options.MaxPlacedEntities);
                _unsized = options.UnsizedBlocks;
                _sizing = new Sizing(options.MostSizedBlocks);
                _into = _entities;
            }

            internal DxfDocument Run(string text, string source, List<string> decoding)
            {
                if (text.StartsWith("AutoCAD Binary DXF", StringComparison.Ordinal))
                {
                    throw Binary();
                }

                if (decoding != null)
                {
                    _warnings.AddRange(decoding);
                }

                Walk(text);
                return Finish(source);
            }

            /// <summary>
            /// Walks the sections of the file. A record begins at a group 0 and belongs to the section it is in; the header's
            /// variables are read as they come, the layer table and the entities as each record ends.
            /// </summary>
            private void Walk(string text)
            {
                var pairs = new Pairs(text);
                string section = null;
                int sectionLine = 0;
                Record current = null;
                bool entities = false;
                bool ended = false;
                string variable = null;

                while (pairs.Next(out int code, out string value, out int line))
                {
                    if (code != 0)
                    {
                        if (section == "HEADER")
                        {
                            HeaderGroup(ref variable, code, value);
                        }
                        else
                        {
                            current?.Add(
                                code,
                                _keepGroups && (code == 100 || code == 330 || code == 8 || code == 6)
                                    ? Interned(value)
                                    : value
                            );
                        }

                        continue;
                    }

                    Done(current, section);
                    current = null;
                    string word = value.Trim();

                    if (word == "EOF")
                    {
                        if (section != null)
                        {
                            throw new FormatException(
                                "The DXF is cut short: the section "
                                    + section
                                    + " opened on line "
                                    + Number(sectionLine)
                                    + " has no ENDSEC before the EOF on line "
                                    + Number(line)
                                    + "."
                            );
                        }

                        ended = true;
                        break;
                    }

                    if (word == "SECTION")
                    {
                        if (section != null)
                        {
                            throw new FormatException(
                                "This is not a DXF that can be read: a SECTION opens on line "
                                    + Number(line)
                                    + " inside the section "
                                    + section
                                    + " opened on line "
                                    + Number(sectionLine)
                                    + ", which has no ENDSEC."
                            );
                        }

                        if (!pairs.Next(out int nameCode, out string name, out int nameLine) || nameCode != 2)
                        {
                            throw new FormatException(
                                "This is not a DXF that can be read: the SECTION on line "
                                    + Number(line)
                                    + " is not named by a group 2 on line "
                                    + Number(nameLine)
                                    + "."
                            );
                        }

                        section = name.Trim();
                        sectionLine = line;
                        entities |= section == "ENTITIES";
                        continue;
                    }

                    if (word == "ENDSEC")
                    {
                        if (section == null)
                        {
                            throw new FormatException(
                                "This is not a DXF that can be read: the ENDSEC on line "
                                    + Number(line)
                                    + " closes no section."
                            );
                        }

                        if (section == "ENTITIES")
                        {
                            EndOfEntities();
                        }
                        else if (section == "BLOCKS")
                        {
                            EndOfBlock();
                        }

                        section = null;
                        continue;
                    }

                    if (section == null)
                    {
                        throw new FormatException(
                            "This is not a DXF that can be read: the "
                                + word
                                + " on line "
                                + Number(line)
                                + " stands in no section."
                        );
                    }

                    current = new Record(word, line);
                }

                if (!ended)
                {
                    throw new FormatException(
                        "The DXF is cut short: it ends on line "
                            + Number(pairs.Line)
                            + " without the EOF that closes a DXF"
                            + (
                                section != null
                                    ? ", inside the section " + section + " opened on line " + Number(sectionLine)
                                    : string.Empty
                            )
                            + "."
                    );
                }

                if (!entities)
                {
                    throw new FormatException("This is not a DXF that can be read: it has no ENTITIES section.");
                }
            }

            private void HeaderGroup(ref string variable, int code, string value)
            {
                if (code == 9)
                {
                    variable = value.Trim();
                    return;
                }

                if (variable == "$ACADVER" && code == 1)
                {
                    _version = value.Trim();
                }
                else if (
                    variable == "$INSUNITS"
                    && code == 70
                    && int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int units)
                )
                {
                    _unitCode = units;
                    _hasUnitCode = true;
                }
            }

            /// <summary>
            /// Takes a record that has ended: a layer of the layer table, an entity of a block (counted), an entity of the
            /// drawing (read).
            /// </summary>
            private void Done(Record record, string section)
            {
                if (record == null)
                {
                    return;
                }

                if (section == "TABLES")
                {
                    if (record.Type == "LAYER")
                    {
                        TableLayer(record);
                    }
                }
                else if (section == "BLOCKS")
                {
                    BlockRecord(record);
                }
                else if (section == "ENTITIES")
                {
                    if (_scale == 1.0 && _toMillimetres && _unitCode >= 0)
                    {
                        _scale = Factor(_unitCode);
                    }

                    Entity(record);
                }
            }

            /// <summary>
            /// The name a layer is known by: the first spelling of a name met, those differing only in case being one.
            /// </summary>
            private string LayerName(string name)
            {
                if (_layerNames.TryGetValue(name, out string known))
                {
                    return known;
                }

                _layerNames.Add(name, name);
                _layers.Add(name);
                return name;
            }

            private DxfDocument Finish(string source)
            {
                if (_scale == 1.0 && _toMillimetres && _unitCode >= 0)
                {
                    _scale = Factor(_unitCode);
                }

                int placed = ExpandPending();
                DxfBlock[] blocks = ReadBlocks();
                DxfUnits units = Units(out bool listed);

                if (
                    _version != null
                    && (string.CompareOrdinal(_version, "AC1009") < 0 || string.CompareOrdinal(_version, "AC1032") > 0)
                )
                {
                    _warnings.Insert(
                        0,
                        "The file is of version "
                            + _version
                            + ", outside R12 (AC1009) to R2018 (AC1032); it was read as those are."
                    );
                }

                if (_toMillimetres && (units == DxfUnits.Undefined))
                {
                    _warnings.Add(
                        listed
                            ? (
                                !_hasUnitCode
                                    ? "The file names no unit, so its numbers were kept as they are and not scaled to millimetres."
                                    : "The file says it has no unit, so its numbers were kept as they are and not scaled to millimetres."
                            )
                            : "The file gives the unit "
                                + Number(_unitCode)
                                + ", which the DXF reference does not list, so its numbers were kept as they are and not scaled to millimetres."
                    );
                }

                Warn(
                    _paperEntities,
                    " entity of paper space was not read: the reader reads model space.",
                    " entities of paper space were not read: the reader reads model space."
                );
                BlockWarnings();
                EntityWarnings();

                int skipped = 0;
                var detail = new StringBuilder();

                foreach (KeyValuePair<string, int> pair in _skipped)
                {
                    skipped += pair.Value;
                    detail
                        .Append(detail.Length == 0 ? " (" : ", ")
                        .Append(pair.Key)
                        .Append(' ')
                        .Append(Number(pair.Value));
                }

                foreach (KeyValuePair<string, SortedDictionary<string, int>> type in _reasons)
                {
                    var why = new StringBuilder();

                    foreach (KeyValuePair<string, int> reason in type.Value)
                    {
                        why.Append(why.Length == 0 ? string.Empty : ", ")
                            .Append(Number(reason.Value))
                            .Append(' ')
                            .Append(reason.Key);
                    }

                    GeometryHelperLog.Debug(
                        "DxfReader: " + Number(_skipped[type.Key]) + " " + type.Key + " not read: " + why + "."
                    );
                }

                GeometryHelperLog.Info(
                    "DxfReader: "
                        + Number(_into.Count)
                        + " entities read from "
                        + source
                        + (placed > 0 ? ", " + Number(placed) + " of them placed by INSERTs" : string.Empty)
                        + ", "
                        + Number(skipped)
                        + " skipped"
                        + (detail.Length > 0 ? detail.Append(')').ToString() : string.Empty)
                        + ", "
                        + Number(_warnings.Count)
                        + " warnings."
                );

                return new DxfDocument(
                    _into.ToArray(),
                    _layers.ToArray(),
                    _layerTable.ToArray(),
                    blocks,
                    units,
                    _version,
                    new ReadOnlyDictionary<string, int>(
                        new SortedDictionary<string, int>(_skipped, StringComparer.Ordinal)
                    ),
                    _warnings.ToArray()
                )
                {
                    SizedBlocks = _sizing.Worked,
                };
            }

            /// <summary>
            /// A value kept once for every group that has it, for the groups whose values repeat from entity to entity and
            /// every entity has: the subclass markers (100), the owner (330), the layer (8) and the linetype (6). At most
            /// 65 536 values are kept so.
            /// </summary>
            private string Interned(string value)
            {
                if (_interned.TryGetValue(value, out string kept))
                {
                    return kept;
                }

                if (_interned.Count < 65536)
                {
                    _interned.Add(value, value);
                }

                return value;
            }

            private void Warn(int count, string one, string many)
            {
                if (count > 0)
                {
                    _warnings.Add(Number(count) + (count == 1 ? one : many));
                }
            }

            private DxfUnits Units(out bool listed)
            {
                listed = !_hasUnitCode || (_unitCode >= 0 && _unitCode <= (int)DxfUnits.USSurveyMile);
                return _unitCode > 0 && _unitCode <= (int)DxfUnits.USSurveyMile
                    ? (DxfUnits)_unitCode
                    : DxfUnits.Undefined;
            }

            /// <summary>The millimetres in a unit of <c>$INSUNITS</c>; 1 for none, or one not listed.</summary>
            private static double Factor(int code)
            {
                const double SurveyFoot = 1200.0 / 3937.0 * 1000.0;

                switch (code)
                {
                    case 1:
                        return 25.4;
                    case 2:
                        return 304.8;
                    case 3:
                        return 1609344.0;
                    case 5:
                        return 10.0;
                    case 6:
                        return 1000.0;
                    case 7:
                        return 1E6;
                    case 8:
                        return 2.54E-5;
                    case 9:
                        return 0.0254;
                    case 10:
                        return 914.4;
                    case 11:
                        return 1E-7;
                    case 12:
                        return 1E-6;
                    case 13:
                        return 1E-3;
                    case 14:
                        return 100.0;
                    case 15:
                        return 1E4;
                    case 16:
                        return 1E5;
                    case 17:
                        return 1E12;
                    case 18:
                        return 1.495978707E14;
                    case 19:
                        return 9.4607304725808E18;
                    case 20:
                        return 3.0856775814913673E19;
                    case 21:
                        return SurveyFoot;
                    case 22:
                        return SurveyFoot / 12.0;
                    case 23:
                        return SurveyFoot * 3.0;
                    case 24:
                        return SurveyFoot * 5280.0;
                    default:
                        return 1.0;
                }
            }

            /// <summary>Counts an entity that is not read, under its type and the reason, for <see cref="DxfDocument.Skipped"/> and the log.</summary>
            private void Skip(string type, string reason)
            {
                _skipped.TryGetValue(type, out int count);
                _skipped[type] = count + 1;

                if (!_reasons.TryGetValue(type, out SortedDictionary<string, int> reasons))
                {
                    reasons = new SortedDictionary<string, int>(StringComparer.Ordinal);
                    _reasons.Add(type, reasons);
                }

                reasons.TryGetValue(reason, out int times);
                reasons[reason] = times + 1;
            }
        }

        /// <summary>
        /// A name or a text with its escapes read as the letters they stand for, as AutoCAD 2021 reads a DXF of any version:
        /// <c>\U+00E9</c> or <c>\u+00e9</c> is an e acute wherever it stands, a backslash before it kept, so that
        /// <c>\\U+0110</c> is a backslash and D with stroke; the escape of half a letter is that half. <c>\U+0000</c> and an
        /// escape of fewer than four digits are kept as written. A multibyte code, <c>\M+</c> or <c>\m+</c>, the number of a
        /// code page and two bytes in four digits, is read as <see cref="TryMultibyte"/> reads it: <c>\M+182A0</c> is the
        /// Japanese letter a (U+3042).
        /// </summary>
        internal static string Decode(string name) => Decode(name, false);

        /// <summary>
        /// A text with its escapes read as <see cref="Decode(string)"/> reads them, or, plain, as AutoCAD 2021's
        /// <c>MText.Text</c> reads them before the formatting: <c>\U+0000</c> then the character nought, which the plain words
        /// leave out, and a multibyte code whose first byte is a letter alone that letter.
        /// </summary>
        internal static string Decode(string name, bool plain)
        {
            int at = EscapeAt(name, 0);

            if (at < 0)
            {
                return name;
            }

            var read = new StringBuilder(name.Length);
            int from = 0;

            while (at >= 0)
            {
                bool escape = name[at + 1] == 'U' || name[at + 1] == 'u';

                if (
                    escape
                    && at + 7 <= name.Length
                    && int.TryParse(
                        name.Substring(at + 3, 4),
                        NumberStyles.AllowHexSpecifier,
                        CultureInfo.InvariantCulture,
                        out int letter
                    )
                    && (letter != 0 || plain)
                )
                {
                    read.Append(name, from, at - from).Append((char)letter);
                    from = at + 7;
                }
                else if (!escape && TryMultibyte(name, at, plain, out char multibyte))
                {
                    read.Append(name, from, at - from).Append(multibyte);
                    from = at + 8;
                }
                else
                {
                    read.Append(name, from, at + 3 - from);
                    from = at + 3;
                }

                at = EscapeAt(name, from);
            }

            return read.Append(name, from, name.Length - from).ToString();
        }

        /// <summary>
        /// A text with the two escapes of a letter beyond U+FFFF, as <c>\U+D83D\U+DE00</c> of a smiling face, read as the
        /// letter, and every other escape as it is: how AutoCAD 2021 reads such a letter in a DXF of any version.
        /// </summary>
        internal static string JoinSurrogates(string text)
        {
            int at = text.IndexOf("\\U+D", StringComparison.OrdinalIgnoreCase);

            if (at < 0)
            {
                return text;
            }

            var read = new StringBuilder(text.Length);
            int from = 0;

            for (; at >= 0; at = text.IndexOf("\\U+D", at + 1, StringComparison.OrdinalIgnoreCase))
            {
                if (at >= from && TryHalf(text, at, out char high) && char.IsHighSurrogate(high))
                {
                    if (TryHalf(text, at + 7, out char low) && char.IsLowSurrogate(low))
                    {
                        read.Append(text, from, at - from).Append(high).Append(low);
                        from = at + 14;
                    }
                }
            }

            return read.Append(text, from, text.Length - from).ToString();
        }

        // The half of a letter an escape at a place gives, as \U+D83D.
        private static bool TryHalf(string text, int at, out char half)
        {
            half = default;

            if (
                at + 7 > text.Length
                || text[at] != '\\'
                || (text[at + 1] != 'U' && text[at + 1] != 'u')
                || text[at + 2] != '+'
                || !int.TryParse(
                    text.Substring(at + 3, 4),
                    NumberStyles.AllowHexSpecifier,
                    CultureInfo.InvariantCulture,
                    out int value
                )
            )
            {
                return false;
            }

            half = (char)value;
            return true;
        }

        /// <summary>Where the next <c>\U+</c>, <c>\u+</c>, <c>\M+</c> or <c>\m+</c> of a text begins, from a place on; -1 where none does.</summary>
        private static int EscapeAt(string text, int from)
        {
            for (int at = text.IndexOf('\\', from); at >= 0 && at + 2 < text.Length; at = text.IndexOf('\\', at + 1))
            {
                char kind = text[at + 1];

                if ((kind == 'U' || kind == 'u' || kind == 'M' || kind == 'm') && text[at + 2] == '+')
                {
                    return at;
                }
            }

            return -1;
        }

        // The code pages of a multibyte code by its number, 1 to 5: Shift-JIS, Big5, Wansung, Johab and GB 2312; each made
        // once the runtime has it.
        private static readonly int[] MultibytePages = { 932, 950, 949, 1361, 936 };
        private static readonly Encoding[] MultibyteEncodings = new Encoding[5];

        /// <summary>
        /// The letter of a multibyte code where one begins, <c>\M+</c>, the number of its code page (1 Shift-JIS, 2 Big5,
        /// 3 Wansung, 4 Johab, 5 GB 2312) and two bytes in four hexadecimal digits of either case, as AutoCAD 2021 reads it in
        /// every text and name of a DXF of any version: the letter of the two bytes where the first opens a letter of two,
        /// <c>\M+182A0</c> the Japanese letter a, of the second alone where the first is 00, <c>\M+10041</c> an A, and of the
        /// first alone where it is a letter alone and the second 00, <c>\M+1A400</c> U+FF64. None where the first is a letter
        /// alone and the second another, as A4 and A1 are in Shift-JIS, which AutoCAD keeps as written but for the plain words
        /// of an MTEXT, which take the first, U+FF64 of <c>\M+1A4A1</c>; nor where a byte, or the two, are no letter of the
        /// page, a letter of private use alone counted as none (A0, FD, FE and FF of Shift-JIS), as <c>\M+100FF</c> and
        /// <c>\M+18200</c>: AutoCAD makes of each such code a letter of its own, U+E800 and on, in the order it meets them in
        /// all it has read since it started, and so different from one session to the next; nor where the runtime has not the page, as .NET (Core) has
        /// not until the caller registers <c>CodePagesEncodingProvider.Instance</c>.
        /// </summary>
        private static bool TryMultibyte(string text, int at, bool plain, out char letter)
        {
            letter = '\0';

            if (
                at + 8 > text.Length
                || text[at + 3] < '1'
                || text[at + 3] > '5'
                || !int.TryParse(
                    text.Substring(at + 4, 4),
                    NumberStyles.AllowHexSpecifier,
                    CultureInfo.InvariantCulture,
                    out int code
                )
            )
            {
                return false;
            }

            Encoding page = MultibytePage(text[at + 3] - '1');

            if (page == null)
            {
                return false;
            }

            int first = code >> 8;
            int second = code & 0xFF;

            if (first == 0)
            {
                return second != 0 && TryAlone(page, second, out letter);
            }

            if (TryAlone(page, first, out letter))
            {
                // A letter alone and nought is that letter; a letter alone and another its first in the plain words; a letter
                // alone and a byte that is none, nor a letter at all.
                return second == 0 || (plain && TryAlone(page, second, out _));
            }

            return TryLetter(page, new[] { (byte)first, (byte)second }, out letter);
        }

        /// <summary>
        /// Whether a byte is a letter alone of a code page, and that letter: not a byte that opens a letter of two, nor one the
        /// page maps to a letter of private use, as Shift-JIS maps A0, FD, FE and FF, which AutoCAD takes for no letter.
        /// </summary>
        private static bool TryAlone(Encoding page, int value, out char letter) =>
            TryLetter(page, new[] { (byte)value }, out letter) && (letter < '' || letter > '');

        /// <summary>The code page of a multibyte code, from nought; null where the runtime has not got it.</summary>
        private static Encoding MultibytePage(int index)
        {
            Encoding page = System.Threading.Volatile.Read(ref MultibyteEncodings[index]);

            if (page != null)
            {
                return page;
            }

            try
            {
                page = Encoding.GetEncoding(
                    MultibytePages[index],
                    EncoderFallback.ExceptionFallback,
                    DecoderFallback.ExceptionFallback
                );
            }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException)
            {
                return null;
            }

            System.Threading.Volatile.Write(ref MultibyteEncodings[index], page);
            return page;
        }

        /// <summary>Whether bytes are one letter of a code page, and that letter.</summary>
        private static bool TryLetter(Encoding page, byte[] bytes, out char letter)
        {
            letter = '\0';

            try
            {
                string read = page.GetString(bytes);

                if (read.Length != 1)
                {
                    return false;
                }

                letter = read[0];
                return true;
            }
            catch (DecoderFallbackException)
            {
                return false;
            }
        }
    }
}
