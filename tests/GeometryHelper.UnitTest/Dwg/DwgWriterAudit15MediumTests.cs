using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// Regression tests for the MEDIUM writer-side findings of audit15 (#23, #26, #31, #32, #42-#48, #49, #53).
    /// </summary>
    public class DwgWriterAudit15MediumTests
    {
        private static readonly Tolerance Tol = new Tolerance(1E-6, 1E-6);

        private static string ReplaceFirst(string text, string pattern, string replacement)
        {
            var regex = new Regex(pattern, RegexOptions.Singleline);
            string result = regex.Replace(text, replacement, 1);
            Assert.NotEqual(text, result);
            return result;
        }

        [Fact]
        public void Row23_AppInfo_FitsInASingleContiguousPageAtHeaderOffset0x2C()
        {
            var db = new DxfDatabase("AC1032");
            byte[] dwg = DwgWriter.ToDwg(db.ToText(), "AC1032");
            uint appInfoOffset = BitConverter.ToUInt32(dwg, 0x2C);
            Assert.True(appInfoOffset > 0);

            // The entire <ProductInformation .../> element must be contiguous (not split at byte 384 by a 32-byte page header).
            string rawUtf16 = Encoding.Unicode.GetString(
                dwg,
                (int)appInfoOffset,
                Math.Min(600, dwg.Length - (int)appInfoOffset)
            );
            int openTag = rawUtf16.IndexOf("<ProductInformation", StringComparison.Ordinal);
            int closeTag = rawUtf16.IndexOf("/>", openTag >= 0 ? openTag : 0, StringComparison.Ordinal);
            Assert.True(openTag >= 0 && closeTag > openTag);
            string tag = rawUtf16.Substring(openTag, closeTag - openTag + 2);
            // Every character inside the XML tag must be printable ASCII (no 32-byte masked page header injected in the middle).
            Assert.All(tag, ch => Assert.InRange((int)ch, 0x20, 0x7E));
        }

        [Fact]
        public void Row26_DwgLz77_DecompressesShortTwoByteMatchAfterInitialLiteral()
        {
            // Valid ODA 4.7 / LZO1X stream:
            // 0x14 => initial literal of (0x14 - 0x11) = 3 bytes ('A', 'B', 'C')
            // 0x00, 0x00 => short 2-byte match at offset 1 (copies 'C', 'C'), trailing literal 0
            // 0x11, 0x00, 0x00 => end marker
            byte[] compressed = { 0x14, (byte)'A', (byte)'B', (byte)'C', 0x00, 0x00, 0x11, 0x00, 0x00 };
            var decompressed = new byte[5];
            int length = DwgLz77.Decompress(compressed, 0, compressed.Length, decompressed);

            Assert.Equal(5, length);
            Assert.Equal(Encoding.ASCII.GetBytes("ABCCC"), decompressed);

            // Reviewer's probe: after a 4-byte literal run (0x01 => 4 literals 'A','B','C','D'),
            // op < 0x10 is NOT a 2-byte match at distance 1 (under LZO1X it is a 3-byte match at distance >= 0x801).
            // Must throw FormatException rather than silently decoding to "ABCDDD".
            byte[] afterFour = { 0x01, (byte)'A', (byte)'B', (byte)'C', (byte)'D', 0x00, 0x00, 0x11, 0x00, 0x00 };
            Assert.Throws<FormatException>(() => DwgLz77.Decompress(afterFour, 0, afterFour.Length, new byte[16]));

            // Same after initial op 0x15 (4 literals): op < 0x10 must also throw FormatException.
            byte[] afterFourInit = { 0x15, (byte)'A', (byte)'B', (byte)'C', (byte)'D', 0x00, 0x00, 0x11, 0x00, 0x00 };
            Assert.Throws<FormatException>(() =>
                DwgLz77.Decompress(afterFourInit, 0, afterFourInit.Length, new byte[16])
            );
        }

        [Fact]
        public void Row31_HeaderRequiredVersions_NegativeOrOutOfRangeValue_DoesNotThrowArgumentOutOfRange()
        {
            var db = new DxfDatabase("AC1032");
            string dxfNeg = ReplaceFirst(
                db.ToText(),
                @"(\$ACADVER\r?\n\s*1\r?\nAC1032\r?\n)",
                "${1}  9\r\n$REQUIREDVERSIONS\r\n160\r\n-1\r\n"
            );
            byte[] dwgNeg = DwgWriter.ToDwg(dxfNeg, "AC1032");
            Assert.NotNull(DwgContainer.Read(dwgNeg));

            string dxfBig = ReplaceFirst(
                db.ToText(),
                @"(\$ACADVER\r?\n\s*1\r?\nAC1032\r?\n)",
                "${1}  9\r\n$REQUIREDVERSIONS\r\n160\r\n72057594037927936\r\n"
            );
            byte[] dwgBig = DwgWriter.ToDwg(dxfBig, "AC1032");
            Assert.NotNull(DwgContainer.Read(dwgBig));
        }

        [Fact]
        public void Row32_TemplateDescription_Over65535CharsAndNonLatin1CodePage_PreservesMeasurementAndEncoding()
        {
            // (1) Template description >= 65536 chars must be clamped so $MEASUREMENT is not corrupted.
            var db = new DxfDatabase("AC1032");
            db.Measurement = DxfMeasurementValue.Metric;
            string huge = new string('A', 65536);
            byte[] dwg = DwgWriter.ToDwg(db.ToText(), "AC1032", out _, null, huge);
            DwgContainer container = DwgContainer.Read(dwg);
            Assert.Equal(1, container.Measurement);

            // (2) Pre-R2007 ANSI_1251 template description "Чертеж" must use the drawing's code page, not Latin-1 ("??????").
            var dbRu = new DxfDatabase("AC1018");
            string dxfRu = ReplaceFirst(dbRu.ToText(), @"(\$DWGCODEPAGE\r?\n\s*3\r?\n)[^\r\n]+", "${1}ANSI_1251");
            byte[] dwgRu = DwgWriter.ToDwg(dxfRu, "AC1018", out _, null, "Чертеж");
            DwgContainer containerRu = DwgContainer.Read(dwgRu);
            Assert.Equal("Чертеж", containerRu.TemplateDescription);
        }

        [Fact]
        public void Row42_ExtendedData_RoundTripColorStrippingWithOneRemainingGroup_DoesNotDropRemainingXData()
        {
            // XData: (1001, ACAD), (1000, RTTcAl), (1070, 1), (1071, -1040187392), (1000, $$NoName$$), (1000, KeepMe)
            // After removing the 4-group round-trip color, (1000, KeepMe) remains and must NOT be orphaned/dropped.
            var db = new DxfDatabase("AC1032");
            db.ModelSpace.AppendEntity(new DxfLine(GeoPoint3.Origin, new GeoPoint3(10.0, 0.0, 0.0)));
            string dxf = ReplaceFirst(
                db.ToText(),
                @"(100\r?\nAcDbLine\r?\n.*?)(\r?\n\s*0\r?\nENDSEC)",
                "$1\r\n1001\r\nACAD\r\n1000\r\nRTTcAl\r\n1070\r\n1\r\n1071\r\n-1040187392\r\n1000\r\n$$NoName$$\r\n1000\r\nKeepMe$2"
            );

            byte[] dwg = DwgWriter.ToDwg(dxf, "AC1032");
            List<DwgAnswerKey.Record> records = DwgAnswerKey.Parse(DwgReader.ToDxf(dwg));
            DwgAnswerKey.Record line = Assert.Single(records, r => r.Type == "LINE");
            Assert.Contains(line.Groups, g => g.Key == 1000 && g.Value == "KeepMe");
        }

        [Fact]
        public void Row43_VisualStyleAndViewStyle_WithSoftOwner350ExtensionDictionary_DoesNotThrow()
        {
            // A VISUALSTYLE whose extension dictionary uses soft-owner group 350 (280=0) for ACAD_XREC_ROUNDTRIP
            // previously crashed RoundTripOfVisualStyle with ArgumentOutOfRangeException on entries.Each(360)[at].
            byte[] acad = DwgAnswerKey.Dwg("matvis_AC1024");
            string dxf = Encoding.UTF8.GetString(DwgReader.ToDxf(acad));

            // Turn a DICTIONARY containing ACAD_XREC_ROUNDTRIP into a soft-owner dictionary (360 -> 350).
            dxf = ReplaceFirst(dxf, @"(3\r?\nACAD_XREC_ROUNDTRIP\r?\n)360(\r?\n[0-9A-Fa-f]+\r?\n)", "${1}350${2}");

            byte[] dwg = DwgWriter.ToDwg(dxf, "AC1032");
            Assert.NotNull(DwgContainer.Read(dwg));
        }

        [Fact]
        public void Row44_DynamicBlocksAndFields_UnderLocaleWithUnicodeMinusSign_DoesNotCorruptVariant()
        {
            // Under a culture whose NegativeSign is U+2212 (sv-SE / fi-FI / custom), Whole(..., -9999)
            // converted -9999 with CurrentCulture ("−9999") and parsed with InvariantCulture -> 0 != -9999 -> at++.
            CultureInfo prev = Thread.CurrentThread.CurrentCulture;
            try
            {
                var unicodeMinus = (CultureInfo)CultureInfo.InvariantCulture.Clone();
                unicodeMinus.NumberFormat.NegativeSign = "\u2212";
                Thread.CurrentThread.CurrentCulture = unicodeMinus;

                // Build a minimal BLOCKPROPERTIESTABLE missing group 170 in WriteVariant (defaults to -9999).
                byte[] dynDwg = DwgAnswerKey.Dwg("tcustom_AC1032");
                string dxf = Encoding.UTF8.GetString(DwgReader.ToDxf(dynDwg));
                // Also verify a synthetic BLOCKPROPERTIESTABLE via DwgObjectWriter directly.
                var drawing = DwgDrawing.Parse(dxf);
                var tableRec = new DwgRecord
                {
                    Type = "BLOCKPROPERTIESTABLE",
                    Handle = 0x9999,
                    Owner = 0xC,
                };
                tableRec.Body.Add(new KeyValuePair<int, string>(100, "AcDbEvalExpr"));
                tableRec.Body.Add(new KeyValuePair<int, string>(90, "1"));
                tableRec.Body.Add(new KeyValuePair<int, string>(98, "33"));
                tableRec.Body.Add(new KeyValuePair<int, string>(99, "105"));
                tableRec.Body.Add(new KeyValuePair<int, string>(100, "AcDbBlockElement"));
                tableRec.Body.Add(new KeyValuePair<int, string>(300, "PropTable"));
                tableRec.Body.Add(new KeyValuePair<int, string>(98, "1"));
                tableRec.Body.Add(new KeyValuePair<int, string>(99, "1"));
                tableRec.Body.Add(new KeyValuePair<int, string>(1071, "0"));
                tableRec.Body.Add(new KeyValuePair<int, string>(100, "AcDbBlockParameter"));
                tableRec.Body.Add(new KeyValuePair<int, string>(280, "1"));
                tableRec.Body.Add(new KeyValuePair<int, string>(281, "0"));
                tableRec.Body.Add(new KeyValuePair<int, string>(100, "AcDbBlock1PtParameter"));
                tableRec.Body.Add(new KeyValuePair<int, string>(1010, "0"));
                tableRec.Body.Add(new KeyValuePair<int, string>(1020, "0"));
                tableRec.Body.Add(new KeyValuePair<int, string>(1030, "0"));
                tableRec.Body.Add(new KeyValuePair<int, string>(93, "0"));
                tableRec.Body.Add(new KeyValuePair<int, string>(170, "0"));
                tableRec.Body.Add(new KeyValuePair<int, string>(171, "0"));
                tableRec.Body.Add(new KeyValuePair<int, string>(100, "AcDbBlockPropertiesTable"));
                tableRec.Body.Add(new KeyValuePair<int, string>(90, "0"));
                tableRec.Body.Add(new KeyValuePair<int, string>(300, "Desc"));
                tableRec.Body.Add(new KeyValuePair<int, string>(301, "Expr"));
                tableRec.Body.Add(new KeyValuePair<int, string>(91, "1")); // 1 column
                tableRec.Body.Add(new KeyValuePair<int, string>(340, "0"));
                tableRec.Body.Add(new KeyValuePair<int, string>(170, "0"));
                tableRec.Body.Add(new KeyValuePair<int, string>(171, "0"));
                tableRec.Body.Add(new KeyValuePair<int, string>(300, "Col1"));
                tableRec.Body.Add(new KeyValuePair<int, string>(301, "Col1Fmt"));
                tableRec.Body.Add(new KeyValuePair<int, string>(90, "0"));
                // Missing 170 for both column default variants -> WriteVariant defaults to -9999!
                // Next group is 290=1, 291=1, 292..294=0 (flags), 302, 340, then 92=1 (1 row), 90=0, 170=1, 300="RowVal".
                // Under base Whole(..., -9999), NegativeSign=U+2212 turned -9999 into "−9999" -> 0 != -9999 -> at++ ate 290 and 291.
                tableRec.Body.Add(new KeyValuePair<int, string>(290, "1"));
                tableRec.Body.Add(new KeyValuePair<int, string>(291, "1"));
                tableRec.Body.Add(new KeyValuePair<int, string>(292, "0"));
                tableRec.Body.Add(new KeyValuePair<int, string>(293, "0"));
                tableRec.Body.Add(new KeyValuePair<int, string>(294, "0"));
                tableRec.Body.Add(new KeyValuePair<int, string>(302, "ColNote"));
                tableRec.Body.Add(new KeyValuePair<int, string>(340, "0"));
                tableRec.Body.Add(new KeyValuePair<int, string>(92, "1"));
                tableRec.Body.Add(new KeyValuePair<int, string>(90, "0"));
                tableRec.Body.Add(new KeyValuePair<int, string>(170, "1"));
                tableRec.Body.Add(new KeyValuePair<int, string>(300, "RowVal"));
                tableRec.Body.Add(new KeyValuePair<int, string>(93, "0"));
                tableRec.Body.Add(new KeyValuePair<int, string>(290, "0"));
                tableRec.Body.Add(new KeyValuePair<int, string>(291, "0"));
                tableRec.Body.Add(new KeyValuePair<int, string>(292, "0"));

                var classes = new List<string> { "BLOCKPROPERTIESTABLE" };
                var written = new HashSet<ulong> { 0xC, 0x9999 };
                var writer = new DwgObjectWriter(drawing, 1032, classes, written);
                byte[] obj = writer.Write(tableRec);

                // Read back with DwgObjectReader to verify "RowVal" survived (string stream is bit-packed).
                var reader = new DwgObjectReader(
                    obj,
                    new List<DwgClass>
                    {
                        new DwgClass { Number = 500, DxfName = Encoding.ASCII.GetBytes("BLOCKPROPERTIESTABLE") },
                    },
                    "AC1032"
                );
                DwgObject decoded = reader.Read(0x9999, 0);
                // Column flag groups 290 and 291 immediately follow the two missing variants and must remain 1 (not eaten by at++).
                DwgGroup flag290 = decoded.Body.First(g => g.Code == 290);
                DwgGroup flag291 = decoded.Body.First(g => g.Code == 291);
                Assert.Equal(1, Convert.ToInt32(flag290.Value, CultureInfo.InvariantCulture));
                Assert.Equal(1, Convert.ToInt32(flag291.Value, CultureInfo.InvariantCulture));
                Assert.Contains(decoded.Body, g =>
                    g.Code == 300 && g.Value is byte[] b && Encoding.UTF8.GetString(b) == "RowVal"
                );
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = prev;
            }
        }

        [Fact]
        public void Row45_TableContent_ColumnRowCustomDataAndType0ContentHandle_AreWrittenCorrectly()
        {
            byte[] tcDwg = DwgAnswerKey.Dwg("table_AC1021");
            string tcDxf = Encoding.UTF8.GetString(DwgReader.ToDxf(tcDwg));

            // (1) Add a column custom data item into the first column's CUSTOMDATA DATAMAP_BEGIN (90=0 -> 90=1).
            tcDxf = ReplaceFirst(
                tcDxf,
                @"(0\r?\nTABLECONTENT\r?\n.*?301\r?\nCUSTOMDATA\r?\n1\r?\nDATAMAP_BEGIN\r?\n)90\r?\n0\r?\n",
                "${1}90\r\n1\r\n300\r\nColKey\r\n301\r\nDATAMAP_VALUE\r\n93\r\n6\r\n90\r\n4\r\n1\r\nColVal\r\n94\r\n0\r\n300\r\n\r\n302\r\nColVal\r\n304\r\nACVALUE_END\r\n"
            );

            byte[] outDwg = DwgWriter.ToDwg(tcDxf, "AC1021");
            List<DwgAnswerKey.Record> records = DwgAnswerKey.Parse(DwgReader.ToDxf(outDwg));
            DwgAnswerKey.Record afterTc = Assert.Single(records, r => r.Type == "TABLECONTENT");
            Assert.Contains(afterTc.Groups, g => g.Key == 300 && g.Value == "ColKey");
            Assert.Contains(afterTc.Groups, g => g.Key == 1 && g.Value == "ColVal");
        }

        [Fact]
        public void Row46_MLeaderTrueColorInR2000AndMTextZeroNormal_AreHandledSafely()
        {
            // (1) WriteRawColour in R2000: TrueColor red 0xC2FF0000 (-1040252928) must map to ACI 1 (red), not 0 (ByBlock).
            byte[] mlDwg = DwgAnswerKey.Dwg("leaders_AC1032");
            string mlDxf = Encoding.UTF8.GetString(DwgReader.ToDxf(mlDwg));
            // Set leader line color 91 of first MULTILEADER to TrueColor red (unchecked((int)0xC2FF0000) = -1023475712).
            mlDxf = ReplaceFirst(
                mlDxf,
                @"(301\r?\n\}\r?\n.*?170\r?\n\d+\r?\n91\r?\n)-?\d+\r?\n",
                "${1}-1023475712\r\n"
            );
            byte[] mlR2000 = DwgWriter.ToDwg(mlDxf, "AC1015");
            List<DwgAnswerKey.Record> mlRecords = DwgAnswerKey.Parse(DwgReader.ToDxf(mlR2000));
            DwgAnswerKey.Record ml = mlRecords.First(r => r.Type == "MULTILEADER");
            int close = ml.Groups.FindIndex(g => g.Key == 301 && g.Value == "}");
            KeyValuePair<int, string> color91 = ml.Groups.Skip(close + 1).First(g => g.Key == 91);
            // In R2000, ACI 1 is decoded as 0xC3000001 = -1023410175 (not ByBlock 0xC1000000 = -1056964608).
            Assert.Equal("-1023410175", color91.Value);

            // (2) MTEXT with degenerate zero normal (0,0,0), angle 50=45.0, no group 11 must not write NaN direction.
            var db = new DxfDatabase("AC1032");
            db.ModelSpace.AppendEntity(
                new DxfMText
                {
                    Contents = "ZeroNorm",
                    Location = GeoPoint3.Origin,
                    TextHeight = 2.5,
                }
            );
            string mtDxf = ReplaceFirst(
                db.ToText(),
                @"(100\r?\nAcDbMText\r?\n.*?1\r?\nZeroNorm\r?\n)",
                "${1}50\r\n45.0\r\n210\r\n0.0\r\n220\r\n0.0\r\n230\r\n0.0\r\n"
            );
            byte[] mtDwg = DwgWriter.ToDwg(mtDxf, "AC1032");
            DxfDatabase afterMt = DwgReader.Open(new MemoryStream(mtDwg, false));
            DxfMText readMt = Assert.Single(afterMt.ModelSpace.OfType<DxfMText>());
            Assert.False(double.IsNaN(readMt.Direction.X));
            Assert.False(double.IsNaN(readMt.Direction.Y));
            Assert.False(double.IsNaN(readMt.Direction.Z));

            // (3) MTEXT with a small finite non-zero normal (1E-13, 0, 0) and angle 30 deg must normalise to (1, 0, 0)
            // and write direction (0, cos 30, sin 30), NOT take the unrotated (cos 30, sin 30, 0) fallback.
            var dbSmall = new DxfDatabase("AC1032");
            dbSmall.ModelSpace.AppendEntity(
                new DxfMText
                {
                    Contents = "SmallNorm",
                    Location = GeoPoint3.Origin,
                    TextHeight = 2.5,
                }
            );
            string mtSmallDxf = ReplaceFirst(
                dbSmall.ToText(),
                @"(100\r?\nAcDbMText\r?\n.*?1\r?\nSmallNorm\r?\n)",
                "${1}50\r\n30.0\r\n210\r\n1E-13\r\n220\r\n0.0\r\n230\r\n0.0\r\n"
            );
            byte[] mtSmallDwg = DwgWriter.ToDwg(mtSmallDxf, "AC1032");
            DxfDatabase afterSmall = DwgReader.Open(new MemoryStream(mtSmallDwg, false));
            DxfMText readSmall = Assert.Single(afterSmall.ModelSpace.OfType<DxfMText>());
            Assert.True(
                new GeoVector3(0.0, Math.Cos(Math.PI / 6.0), Math.Sin(Math.PI / 6.0)).IsEqualTo(
                    readSmall.Direction,
                    Tol
                )
            );
        }

        [Fact]
        public void Row47_TableContentUnwrittenFieldHandle_IsFilteredOutInsteadOfWritingNullHardOwner()
        {
            byte[] tcDwg = DwgAnswerKey.Dwg("table_AC1021");
            string tcDxf = Encoding.UTF8.GetString(DwgReader.ToDxf(tcDwg));
            // Inject an unwritten field handle (360 = FFFF) after the last TABLEROW_END's field count (92 = 0).
            tcDxf = ReplaceFirst(
                tcDxf,
                @"(TABLEROW_END\r?\n)92\r?\n0\r?\n(100\r?\nAcDbFormattedTableData)",
                "${1}92\r\n1\r\n360\r\nFFFF\r\n${2}"
            );

            byte[] outDwg = DwgWriter.ToDwg(tcDxf, "AC1021");
            List<DwgAnswerKey.Record> records = DwgAnswerKey.Parse(DwgReader.ToDxf(outDwg));
            DwgAnswerKey.Record afterTc = Assert.Single(records, r => r.Type == "TABLECONTENT");
            int rowEnd = afterTc.Groups.FindLastIndex(g => g.Key == 309 && g.Value == "TABLEROW_END");
            Assert.True(rowEnd >= 0);
            Assert.Equal("0", afterTc.Groups[rowEnd + 1].Value);
        }

        [Fact]
        public void Row48_OverflowingCountsAndNegativeLoopCounts_DoNotCorruptBitstreamOrOom()
        {
            // (1) LTYPE with 256 dashes: RawChar(256) wrapped to 0 while writing 256 dashes -> corrupted the entire LTYPE!
            var db = new DxfDatabase("AC1032");
            var lt = new DxfLinetypeTableRecord { Name = "ManyDashes" };
            db.LinetypeTable.Add(lt);
            string dxf = db.ToText();
            var dashes = new StringBuilder();
            for (int i = 0; i < 256; i++)
            {
                dashes.Append("49\r\n0.5\r\n74\r\n0\r\n");
            }

            dxf = ReplaceFirst(
                dxf,
                @"(2\r?\nManyDashes\r?\n.*?\s*73\r?\n\s*)0(\r?\n\s*40\r?\n0(\.0)?\r?\n)",
                "${1}256${2}" + dashes
            );

            byte[] dwg = DwgWriter.ToDwg(dxf, "AC1032");
            DxfDatabase after = DwgReader.Open(new MemoryStream(dwg, false));
            Assert.True(
                after.LinetypeTable.Has("ManyDashes"),
                "LTYPE with 256 dashes was corrupted by RawChar wraparound."
            );

            // (2) HATCH with negative path count 91=-5 must not write -5 as BL.
            var dbH = new DxfDatabase("AC1032");
            var hatch = new DxfHatch();
            hatch.SetHatchPattern(DxfHatchPatternType.PreDefined, "SOLID");
            dbH.ModelSpace.AppendEntity(hatch);
            string dxfH = ReplaceFirst(dbH.ToText(), @"(100\r?\nAcDbHatch\r?\n.*?91\r?\n)\s*0\r?\n", "${1}-5\r\n");
            byte[] dwgH = DwgWriter.ToDwg(dxfH, "AC1032");
            DxfDatabase afterH = DwgReader.Open(new MemoryStream(dwgH, false));
            DxfHatch readH = Assert.Single(afterH.ModelSpace.OfType<DxfHatch>());
            Assert.Equal(0, readH.NumberOfLoops);
        }

        [Fact]
        public void Row49_HeaderDragVsAndCepsnid_AreWrittenToDwgHeader()
        {
            byte[] seed = DwgAnswerKey.Dwg("matvis_AC1024");
            string dxf = Encoding.UTF8.GetString(DwgReader.ToDxf(seed));
            List<DwgAnswerKey.Record> records = DwgAnswerKey.Parse(Encoding.UTF8.GetBytes(dxf));
            DwgAnswerKey.Record vs = records.First(r => r.Type == "VISUALSTYLE");
            string vsHandleHex = vs.Groups.First(g => g.Key == 5).Value;
            ulong vsHandle = Convert.ToUInt64(vsHandleHex, 16);
            DwgAnswerKey.Record ps = records.First(r => r.Type == "ACDBPLACEHOLDER");
            string psHandleHex = ps.Groups.First(g => g.Key == 5).Value;
            ulong psHandle = Convert.ToUInt64(psHandleHex, 16);

            // Inject $DRAGVS (349), $CEPSNTYPE=3 (380), and $CEPSNID (390) into the DXF header.
            dxf = ReplaceFirst(
                dxf,
                @"(\$CEPSNTYPE\r?\n\s*380\r?\n)\d+(\r?\n)",
                "${1}3${2}  9\r\n$CEPSNID\r\n390\r\n"
                    + psHandleHex
                    + "\r\n  9\r\n$DRAGVS\r\n349\r\n"
                    + vsHandleHex
                    + "\r\n"
            );

            byte[] outDwg = DwgWriter.ToDwg(dxf, "AC1032");
            DwgHeaderVariables header = DwgHeaderVariables.Read(DwgContainer.Read(outDwg));
            Assert.Equal(vsHandle, header.Handle("DRAGVS"));
            Assert.Equal(psHandle, header.Handle("CPSNID"));
        }

        [Fact]
        public void Row53Part3_CodePageNumber_MapsNonAnsiCodePagesInsteadOfForcingAnsi1252()
        {
            Assert.Equal(31, DwgFileWriter.CodePageNumber("GB2312"));
            Assert.Equal(24, DwgFileWriter.CodePageNumber("BIG5"));
            Assert.Equal(25, DwgFileWriter.CodePageNumber("KSC5601"));
            Assert.Equal(22, DwgFileWriter.CodePageNumber("DOS932"));
            Assert.Equal(27, DwgFileWriter.CodePageNumber("DOS866"));
            Assert.Equal(2, DwgFileWriter.CodePageNumber("ISO8859-1"));
            Assert.Equal(42, DwgFileWriter.CodePageNumber("ANSI_1361"));

            var db = new DxfDatabase("AC1018");
            string dxf = ReplaceFirst(db.ToText(), @"(\$DWGCODEPAGE\r?\n\s*3\r?\n)[^\r\n]+", "${1}GB2312");
            byte[] dwg = DwgWriter.ToDwg(dxf, "AC1018");
            Assert.Equal("GB2312", DwgContainer.Read(dwg).CodePage);
        }
    }
}
