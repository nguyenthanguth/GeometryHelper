using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using GeometryHelper.Enums;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfLines;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// TEXT and MTEXT control codes <c>%%nnn</c> with 1, 2, 3, and 4+ digits, measured in AutoCAD 2021
    /// (<c>accoreconsole.exe</c> R.47.0.0, <c>textbox</c> at height 10 in <c>txt.shx</c>, <c>romans.shx</c>, and
    /// <c>arial.ttf</c>; MTEXT group 42 width in <c>romans.shx</c> and <c>arial.ttf</c>).
    /// </summary>
    public class DxfTextControlCodeTests
    {
        private const double Near = 1E-9;

        private static readonly Tolerance Tol = Tolerance.Default;

        /// <summary>Width 4/6, advance 6 (height 10 -> 6.666667 wide, advance 10.0), matching txt.shx capitals and digits.</summary>
        private static readonly byte[] WideGlyph = { 1, 0x64, 0x40, 2, 0x6C, 0x20, 0 };

        /// <summary>Width 3/6, advance 5 (height 10 -> 5.000000 wide, advance 8.333333), matching txt.shx '?'.</summary>
        private static readonly byte[] QuestionGlyph = { 1, 0x64, 0x30, 2, 0x6C, 0x20, 0 };

        /// <summary>Width 2/6, advance 4 (height 10 -> 3.333333 wide, advance 6.666667), matching txt.shx '{'.</summary>
        private static readonly byte[] BraceGlyph = { 1, 0x64, 0x20, 2, 0x6C, 0x20, 0 };

        /// <summary>Width 1/6, advance 3 (height 10 -> 1.666667 wide, advance 5.000000), distinct glyph for code 6 tests.</summary>
        private static readonly byte[] NarrowGlyph = { 1, 0x64, 0x10, 2, 0x6C, 0x20, 0 };

        private static byte[] Unifont(int above, int below, IDictionary<int, byte[]> letters)
        {
            var bytes = new List<byte>(Encoding.ASCII.GetBytes("AutoCAD-86 unifont 1.0\r\n\u001A"));
            byte[] header = Encoding
                .ASCII.GetBytes("GH TEST")
                .Concat(new byte[] { 0, (byte)above, (byte)below, 2, 0, 0, 0 })
                .ToArray();
            bytes.AddRange(BitConverter.GetBytes((uint)(letters.Count + 1)));
            bytes.AddRange(BitConverter.GetBytes((ushort)header.Length));
            bytes.AddRange(header);

            foreach (KeyValuePair<int, byte[]> letter in letters.OrderBy(l => l.Key))
            {
                byte[] record = new byte[] { 0 }
                    .Concat(letter.Value)
                    .ToArray();
                bytes.AddRange(BitConverter.GetBytes((ushort)letter.Key));
                bytes.AddRange(BitConverter.GetBytes((ushort)record.Length));
                bytes.AddRange(record);
            }

            return bytes.ToArray();
        }

        private static Dictionary<int, byte[]> TxtLikeLetters(bool includeCode6 = false)
        {
            var letters = new Dictionary<int, byte[]>
            {
                { ' ', new byte[] { 2, 0x60, 0 } },
                { '%', WideGlyph },
                { '?', QuestionGlyph },
                { '{', BraceGlyph },
                { '0', WideGlyph },
                { '4', WideGlyph },
                { '5', WideGlyph },
                { '6', WideGlyph },
                { 'A', WideGlyph },
                { 'B', WideGlyph },
                { 'x', WideGlyph },
                { 0x2205, WideGlyph },
                { 0x00B0, BraceGlyph },
                { 0x00B1, WideGlyph },
            };

            if (includeCode6)
            {
                letters.Add(6, NarrowGlyph);
            }

            return letters;
        }

        private static Dictionary<int, byte[]> RomansLikeLetters()
        {
            // AutoCAD 2021 romans.shx metrics (above=21, below=7, scale=10/21 at height 10):
            // 'A' ink 1..17 adv 18 (w=7.619048, AA w=16.190476), '?' ink 3..15 adv 18 (w=5.714286, A?A w=24.761905),
            // 'x' ink 3..14 y 0..14 adv 17 (w=5.238095), '%' ink 3..21 adv 24 (w=8.571429, %% w=20.000000).
            return new Dictionary<int, byte[]>
            {
                { ' ', new byte[] { 2, 8, 18, 0, 0 } },
                { 'A', new byte[] { 2, 8, 1, 0, 1, 8, 16, 21, 2, 8, 1, unchecked((byte)-21), 0 } },
                { '?', new byte[] { 2, 8, 3, 0, 1, 8, 12, 21, 2, 8, 3, unchecked((byte)-21), 0 } },
                { 'x', new byte[] { 2, 8, 3, 0, 1, 8, 11, 14, 2, 8, 3, unchecked((byte)-14), 0 } },
                { '%', new byte[] { 2, 8, 3, 0, 1, 8, 18, 21, 2, 8, 3, unchecked((byte)-21), 0 } },
            };
        }

        private static byte[] ChineseBigFont()
        {
            // Synthetic gbcbig.shx: height above 0 (read as 8), below 4, ranges A1..FE, 中 (GBK 0xD6D0) inked 1..7 of 8.
            byte[] cell = { 2, 8, 1, 0, 1, 8, 6, 8, 2, 8, 1, 0xF8, 0 };
            var records = new List<KeyValuePair<int, byte[]>>
            {
                new KeyValuePair<int, byte[]>(
                    0,
                    Encoding.ASCII.GetBytes("GH BIG").Concat(new byte[] { 0, 0, 4, 2, 0 }).ToArray()
                ),
                new KeyValuePair<int, byte[]>(
                    0xD6D0,
                    new byte[] { 0 }
                        .Concat(cell)
                        .ToArray()
                ),
            };
            var bytes = new List<byte>(Encoding.ASCII.GetBytes("AutoCAD-86 bigfont 1.0\r\n\u001A"));
            int count = records.Count + 1;
            bytes.AddRange(BitConverter.GetBytes((ushort)8));
            bytes.AddRange(BitConverter.GetBytes((ushort)count));
            bytes.AddRange(BitConverter.GetBytes((ushort)1));
            bytes.AddRange(BitConverter.GetBytes((ushort)0xA1));
            bytes.AddRange(BitConverter.GetBytes((ushort)0xFE));

            int place = bytes.Count + (count * 8);
            bytes.AddRange(new byte[8]);

            foreach (KeyValuePair<int, byte[]> record in records)
            {
                bytes.AddRange(BitConverter.GetBytes((ushort)record.Key));
                bytes.AddRange(BitConverter.GetBytes((ushort)record.Value.Length));
                bytes.AddRange(BitConverter.GetBytes((uint)place));
                place += record.Value.Length;
            }

            foreach (KeyValuePair<int, byte[]> record in records)
            {
                bytes.AddRange(record.Value);
            }

            return bytes.ToArray();
        }

        private static void WithFontFolder(Action<string> test, bool includeCode6 = false)
        {
            string folder = Path.Combine(Path.GetTempPath(), "gh-ctrl-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);

            try
            {
                List<TrueTypeFile.Letter> ttfLetters = TrueTypeFile.Letters();
                ttfLetters.Add(new TrueTypeFile.Letter('%', 800, 50, 0, 750, 700));
                System.IO.File.WriteAllBytes(
                    Path.Combine(folder, "txt.shx"),
                    Unifont(6, 2, TxtLikeLetters(includeCode6))
                );
                System.IO.File.WriteAllBytes(Path.Combine(folder, "romans.shx"), Unifont(21, 7, RomansLikeLetters()));
                System.IO.File.WriteAllBytes(Path.Combine(folder, "gbcbig.shx"), ChineseBigFont());
                System.IO.File.WriteAllBytes(Path.Combine(folder, "arial.ttf"), TrueTypeFile.Font(ttfLetters, "Arial"));
                test(folder);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        private static double MeasureWidth(
            string folder,
            string words,
            string fontFile = null,
            string bigFontFile = null
        )
        {
            var db = new DxfDatabase("AC1032") { FontSearchPath = folder };
            string style = "Standard";

            if (fontFile != null || bigFontFile != null)
            {
                style = "TEST_STYLE";
                db.TextStyleTable.Add(
                    new DxfTextStyleTableRecord
                    {
                        Name = style,
                        FileName = fontFile ?? "txt.shx",
                        BigFontFileName = bigFontFile ?? string.Empty,
                    }
                );
            }

            var text = new DxfDBText
            {
                TextString = words,
                Height = 10.0,
                TextStyleName = style,
            };
            db.ModelSpace.AppendEntity(text);
            GeoAabb3 extents = text.GeometricExtents;
            return extents.Max.X - extents.Min.X;
        }

        private static DxfText ReadParse(string type, string written)
        {
            string dxf = R2000(G(0, type, 8, "0", 10, "0", 20, "0", 40, "10", 1, written));
            return Assert.IsType<DxfText>(
                Assert.Single(DxfReader.Parse(dxf, new DxfReadOptions { Tolerance = Tol }).Shapes).Shape
            );
        }

        private static DxfText ReadStream(string type, string written)
        {
            string dxf = R2000(G(0, type, 8, "0", 10, "0", 20, "0", 40, "10", 1, written));
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(dxf)))
            {
                return Assert.IsType<DxfText>(
                    Assert.Single(DxfReader.Read(stream, new DxfReadOptions { Tolerance = Tol }).Shapes).Shape
                );
            }
        }

        [Theory]
        // AutoCAD 2021 textbox h=10: %%65 -> 'A' (txt w=6.666667, romans w=7.619048, arial w=9.358799; all equal ref:A)
        [InlineData("%%65", "A")]
        // AutoCAD 2021 textbox h=10: %%6 -> chr(6) (txt w=5.000000, romans w=5.714286, arial x1=4.038199 y1=8.731241; all equal ref:chr6)
        [InlineData("%%6", "\u0006")]
        // AutoCAD 2021 textbox h=10: A%%6A -> A+chr(6)+A (txt w=25.000000, romans w=24.761905, arial w=22.714870; all equal ref:A_chr6_A)
        [InlineData("A%%6A", "A\u0006A")]
        // AutoCAD 2021 textbox h=10: %%065A -> 'AA' (txt w=16.666667, romans w=16.190476, arial w=18.676671; all equal ref:AA)
        [InlineData("%%065A", "AA")]
        // AutoCAD 2021 textbox h=10: %%1234 -> '{4' (txt w=13.333333, romans w=13.333333, arial w=11.371078; all equal ref:{4)
        [InlineData("%%1234", "{4")]
        // AutoCAD 2021 textbox h=10: %%12345 -> '{45' (romans w=22.380952, arial w=19.256480; equal ref:{45)
        [InlineData("%%12345", "{45")]
        // AutoCAD 2021 textbox h=10: %%65x -> 'Ax' (txt w=16.666667, romans w=14.761905, arial w=16.221010; all equal ref:Ax)
        [InlineData("%%65x", "Ax")]
        // AutoCAD 2021 textbox h=10: %%6x -> chr(6)+'x' (txt w=15.000000, romans w=13.809524, arial x1=10.920873)
        [InlineData("%%6x", "\u0006x")]
        // AutoCAD 2021 textbox h=10: %%65%%66 -> 'AB' (txt w=16.666667, romans w=16.666667, arial w=17.912688; all equal ref:AB)
        [InlineData("%%65%%66", "AB")]
        // AutoCAD 2021 textbox h=10: %%0065 -> chr(6)+'5' (txt w=15.000000, A%%0065A w=35.000000; first 3 digits 006 taken, '5' left)
        [InlineData("%%0065", "\u00065")]
        // AutoCAD 2021 textbox h=10: %%0650 -> 'A0' (romans w=16.190476, arial w=16.439291; equal ref:A0)
        [InlineData("%%0650", "A0")]
        // AutoCAD 2021 textbox h=10: %%% -> '%' (txt w=6.666667, romans w=8.571429, arial w=10.750341; equal ref:%)
        [InlineData("%%%", "%")]
        // AutoCAD 2021 textbox h=10: %%%65 -> '%65' (txt w=26.666667, romans w=27.619048, arial w=26.589359; equal ref:%65)
        [InlineData("%%%65", "%65")]
        // AutoCAD 2021 textbox h=10: %%12 two -> chr(12)+' two' (romans w=40.952381, arial w=35.579809; equal ref:chr12_two)
        [InlineData("%%12 two", "\u000C two")]
        // Zero codes kept literal in DxfText (DxfText rejects NUL); trailing %% has no digits and stays as before.
        [InlineData("%%0", "%%0")]
        [InlineData("%%00", "%%00")]
        [InlineData("%%000", "%%000")]
        [InlineData("ends %%", "ends %%")]
        public void SingleLineTextControlCodes_Read1To3Digits_InBothReaderPaths(string written, string expected)
        {
            Assert.Equal(expected, ReadParse("TEXT", written).Value);
            Assert.Equal(expected, ReadStream("TEXT", written).Value);
        }

        [Theory]
        // AutoCAD 2021 MTEXT group 42 width h=10: romans %%65=39.047619, %%6=29.523810, %%065A=58.095238, %%1234=58.571429,
        // %%65x=47.142857, %%=20.000000, %%%=31.428571 (all kept literal in MTEXT).
        [InlineData("%%65")]
        [InlineData("%%6")]
        [InlineData("%%065A")]
        [InlineData("%%1234")]
        [InlineData("%%65x")]
        [InlineData("%%")]
        [InlineData("%%%")]
        public void MTextControlCodes_WithDigitsOrPercents_AreKeptLiteral(string written)
        {
            Assert.Equal(written, ReadParse("MTEXT", written).Value);
            Assert.Equal(written, ReadStream("MTEXT", written).Value);
        }

        [Theory]
        // AutoCAD 2021 txt.shx h=10: %%65 w=6.666667 (ref:A w=6.666667)
        [InlineData("%%65", "A", 6.666666666666667)]
        // AutoCAD 2021 txt.shx h=10: %%6 w=5.000000 (ref:chr6 w=5.000000, missing glyph drawn as '?')
        [InlineData("%%6", "?", 5.0)]
        // AutoCAD 2021 txt.shx h=10: A%%6A w=25.000000 (ref:A_chr6_A w=25.000000)
        [InlineData("A%%6A", "A?A", 25.0)]
        // AutoCAD 2021 txt.shx h=10: %%065A w=16.666667 (ref:AA w=16.666667)
        [InlineData("%%065A", "AA", 16.666666666666668)]
        // AutoCAD 2021 txt.shx h=10: %%1234 w=13.333333 (ref:{4 w=13.333333)
        [InlineData("%%1234", "{4", 13.333333333333334)]
        // AutoCAD 2021 txt.shx h=10: %%65x w=16.666667 (ref:Ax w=16.666667)
        [InlineData("%%65x", "Ax", 16.666666666666668)]
        // AutoCAD 2021 txt.shx h=10: %%6x w=15.000000 ('?' advance 8.333333 + 'x' width 6.666667)
        [InlineData("%%6x", "?x", 15.0)]
        // AutoCAD 2021 txt.shx h=10: %%0065 w=15.000000 ('?' advance 8.333333 + '5' width 6.666667)
        [InlineData("%%0065", "?5", 15.0)]
        // AutoCAD 2021 txt.shx h=10: %%% w=6.666667 (ref:% w=6.666667)
        [InlineData("%%%", "%", 6.666666666666667)]
        // AutoCAD 2021 txt.shx h=10: %%%65 w=26.666667 (ref:%65 w=26.666667)
        [InlineData("%%%65", "%65", 26.666666666666668)]
        public void SingleLineTextLayout_FollowsAutoCad1To3DigitRule(
            string written,
            string reference,
            double expectedWidth
        )
        {
            WithFontFolder(folder =>
            {
                double actual = MeasureWidth(folder, written);
                double referenceWidth = MeasureWidth(folder, reference);
                Assert.True(
                    Math.Abs(expectedWidth - actual) <= Near,
                    $"written '{written}': expected {expectedWidth:R}, got {actual:R}"
                );
                Assert.True(
                    Math.Abs(referenceWidth - actual) <= Near,
                    $"written '{written}' ({actual:R}) != reference '{reference}' ({referenceWidth:R})"
                );
            });
        }

        [Fact]
        public void SingleLineTextLayout_OneDigitCode_UsesGlyphOfThatCodeWhenFontDefinesIt()
        {
            // AutoCAD 2021 arial.ttf h=10: %%6 x1=4.038199 y1=8.731241 == ref:chr6 (distinct from ref:? w=6.452933 and ref:6 w=6.603001).
            WithFontFolder(
                folder =>
                {
                    double oneDigit = MeasureWidth(folder, "%%6");
                    double twoDigitZeroPadded = MeasureWidth(folder, "%%06");
                    double threeDigitZeroPadded = MeasureWidth(folder, "%%006");
                    double literalCode6 = MeasureWidth(folder, "\u0006");

                    Assert.True(
                        Math.Abs((10.0 / 6.0) - oneDigit) <= Near,
                        $"expected {10.0 / 6.0:R}, got {oneDigit:R}"
                    );
                    Assert.True(Math.Abs(literalCode6 - oneDigit) <= Near);
                    Assert.True(Math.Abs(literalCode6 - twoDigitZeroPadded) <= Near);
                    Assert.True(Math.Abs(literalCode6 - threeDigitZeroPadded) <= Near);
                },
                includeCode6: true
            );
        }

        [Theory]
        // Three-digit codes and no-digit %% sequences in txt.shx h=10:
        // AutoCAD 2021 measured (ghfu18/probe2.out, rv2-ghfu18/acad/probe.out): %%065=6.666667, %%065A=16.666667,
        // %%123=3.333333, AB=16.666667, %%%=6.666667, %%=0, A%%=6.666667, %%x=6.666667, %%%%=16.666667,
        // %%%%%=6.666667, %%%%%65=16.666667; derived from txt.shx A/% (matching romans/arial probe3.out):
        // %%%%%%=16.666667, A%=16.666667.
        [InlineData("%%065", 6.666666666666667)]
        [InlineData("%%065A", 16.666666666666668)]
        [InlineData("%%123", 3.3333333333333335)]
        [InlineData("AB", 16.666666666666668)]
        [InlineData("%%%", 6.666666666666667)]
        [InlineData("%%%%", 16.666666666666668)]
        [InlineData("%%%%%", 6.666666666666667)]
        [InlineData("%%%%%%", 16.666666666666668)]
        [InlineData("%%%%%65", 16.666666666666668)]
        [InlineData("A%", 16.666666666666668)]
        [InlineData("%%c", 6.666666666666667)]
        [InlineData("%%d", 3.3333333333333335)]
        [InlineData("%%p", 6.666666666666667)]
        [InlineData("%%", 0.0)]
        [InlineData("A%%", 6.666666666666667)]
        [InlineData("%%x", 6.666666666666667)]
        public void ThreeDigitAndNoDigitControlCodes_MatchAutoCadLayout(string written, double expectedWidth)
        {
            WithFontFolder(folder =>
            {
                double actual = MeasureWidth(folder, written);
                Assert.True(
                    Math.Abs(expectedWidth - actual) <= Near,
                    $"written '{written}': expected {expectedWidth:R}, got {actual:R}"
                );
            });
        }

        [Theory]
        // AutoCAD 2021 txt.shx h=10 (rv-ghfu18-acad/probe.out): %%0=0, %%0A=6.666667, A%%0A=A%%00A=A%%000A=16.666667.
        [InlineData("txt.shx", "%%0", 0.0)]
        [InlineData("txt.shx", "%%00", 0.0)]
        [InlineData("txt.shx", "%%000", 0.0)]
        [InlineData("txt.shx", "%%0A", 20.0 / 3.0)]
        [InlineData("txt.shx", "A%%0A", 50.0 / 3.0)]
        [InlineData("txt.shx", "A%%00A", 50.0 / 3.0)]
        [InlineData("txt.shx", "A%%000A", 50.0 / 3.0)]
        // AutoCAD 2021 romans.shx h=10 (rv-ghfu18-acad/probe.out): %%0=0, %%0A=7.619048,
        // A%%0A=A%%00A=A%%000A=16.190476, %%x=5.238095, A%%=7.619048, %%=0;
        // (ghfu18/probe3.out): %%%%%=8.571429, %%%%%%=20.000000.
        [InlineData("romans.shx", "%%0", 0.0)]
        [InlineData("romans.shx", "%%0A", 160.0 / 21.0)]
        [InlineData("romans.shx", "A%%0A", 340.0 / 21.0)]
        [InlineData("romans.shx", "A%%00A", 340.0 / 21.0)]
        [InlineData("romans.shx", "A%%000A", 340.0 / 21.0)]
        [InlineData("romans.shx", "%%x", 110.0 / 21.0)]
        [InlineData("romans.shx", "A%%", 160.0 / 21.0)]
        [InlineData("romans.shx", "%%", 0.0)]
        [InlineData("romans.shx", "%%%%%", 180.0 / 21.0)]
        [InlineData("romans.shx", "%%%%%%", 420.0 / 21.0)]
        public void ShxZeroAndNoDigitControlCodes_MatchAutoCadLayout_InTxtAndRomans(
            string fontFile,
            string written,
            double expectedWidth
        )
        {
            WithFontFolder(folder =>
            {
                double actual = MeasureWidth(folder, written, fontFile);
                Assert.True(
                    Math.Abs(expectedWidth - actual) <= Near,
                    $"{fontFile} '{written}': expected {expectedWidth:R}, got {actual:R}"
                );
            });
        }

        [Theory]
        // AutoCAD 2021 txt.shx + gbcbig.shx h=10 (rv2-ghfu18/acad/probe.out): unknown %%x drops %% AND the following
        // letter: %%x=0, A%% B=16.666667 (as "AB"), ?%%A=5.0 (as "?"), 中%%A equals 中 alone; guards: %%=0, A%%=6.666667,
        // %%%%%=6.666667, %%%%%65=16.666667, %%0A=6.666667, A%%0A=16.666667.
        [InlineData("%%x", 0.0)]
        [InlineData("A%% B", 50.0 / 3.0)]
        [InlineData("?%%A", 5.0)]
        [InlineData("\u4E2D%%A", 7.5)]
        [InlineData("%%", 0.0)]
        [InlineData("A%%", 20.0 / 3.0)]
        [InlineData("%%%%%", 20.0 / 3.0)]
        [InlineData("%%%%%65", 50.0 / 3.0)]
        [InlineData("%%0A", 20.0 / 3.0)]
        [InlineData("A%%0A", 50.0 / 3.0)]
        public void BigFontUnknownPercentPercent_DropsPrefixAndFollowingLetter_AsAutoCad(
            string written,
            double expectedWidth
        )
        {
            WithFontFolder(folder =>
            {
                double actual = MeasureWidth(folder, written, "txt.shx", "gbcbig.shx");
                Assert.True(
                    Math.Abs(expectedWidth - actual) <= Near,
                    $"txt+gbcbig '{written}': expected {expectedWidth:R}, got {actual:R}"
                );
            });
        }

        [Fact]
        public void TrueTypeZeroControlCode_DoesNotCollapseToEmpty_AndTrailingOrUnknownPercentPercentMatchAutoCad()
        {
            // AutoCAD 2021 arial.ttf h=10 (rv-ghfu18-acad/probe2.out): %%0A w=14.263302 vs ref:A w=9.358799,
            // so a TrueType font draws a glyph for code 0 rather than skipping it as SHX does; because arial.ttf
            // has no cmap entry for code 0 (Windows draws a fallback glyph), DxfFonts leaves %%0A unmeasured
            // rather than falsely collapsing it to "A". By contrast A%% (w=9.358799 == ref:A) and %%H (== ref:H)
            // strip the %% prefix and measure identically to AutoCAD 2021.
            WithFontFolder(folder =>
            {
                GeoPoint3 AlignCenter(string fontPath, string words)
                {
                    var db = new DxfDatabase("AC1032") { FontSearchPath = fontPath };
                    db.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "ARIAL", FileName = "arial.ttf" });
                    var text = new DxfDBText
                    {
                        TextString = words,
                        Height = 7.0,
                        TextStyleName = "ARIAL",
                        HorizontalMode = DxfTextHorizontalMode.TextCenter,
                        VerticalMode = DxfTextVerticalMode.TextBase,
                        AlignmentPoint = new GeoPoint3(100, 50, 0),
                    };
                    db.ModelSpace.AppendEntity(text);
                    return text.Position;
                }

                GeoPoint3 centeredA = AlignCenter(folder, "A");
                GeoPoint3 centeredH = AlignCenter(folder, "H");
                GeoPoint3 unmeasuredZeroA = AlignCenter(string.Empty, "%%0A");

                Assert.True(new GeoPoint3(97, 50, 0).IsEqualTo(centeredA, new Tolerance(Near, Near)));
                Assert.True(unmeasuredZeroA.IsEqualTo(AlignCenter(folder, "%%0A"), new Tolerance(Near, Near)));
                Assert.True(unmeasuredZeroA.IsEqualTo(AlignCenter(folder, "%%00A"), new Tolerance(Near, Near)));
                Assert.True(unmeasuredZeroA.IsEqualTo(AlignCenter(folder, "%%000A"), new Tolerance(Near, Near)));
                Assert.False(centeredA.IsEqualTo(AlignCenter(folder, "%%0A"), new Tolerance(Near, Near)));

                Assert.True(centeredA.IsEqualTo(AlignCenter(folder, "%%65"), new Tolerance(Near, Near)));
                Assert.True(centeredA.IsEqualTo(AlignCenter(folder, "A%%"), new Tolerance(Near, Near)));
                Assert.True(centeredH.IsEqualTo(AlignCenter(folder, "%%H"), new Tolerance(Near, Near)));
                Assert.True(Math.Abs(MeasureWidth(folder, "%%", "arial.ttf")) <= Near);
            });
        }
    }
}
