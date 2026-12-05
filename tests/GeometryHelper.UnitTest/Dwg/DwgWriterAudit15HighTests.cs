using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// Regression tests for the HIGH writer-side findings of audit15 (#4, #5, #7-#15).
    /// </summary>
    public class DwgWriterAudit15HighTests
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
        public void Row04_TableBefore2010_BorderVisibilityAndLineweightOverrides_UseDistinctFlags()
        {
            var db = new DxfDatabase("AC1032");
            var table = new DxfTable(GeoPoint3.Origin, 2, 2, 10.0, 30.0);
            table.SetTextString(0, 0, "A");
            table.SetTextString(1, 0, "VisOnly");
            table.SetTextString(1, 1, "LwOnly");
            table.SetGridVisibility(1, 0, DxfGridLineType.HorizontalTop, false);
            table.SetGridLineWeight(1, 1, DxfGridLineType.HorizontalTop, DxfLineWeight.LineWeight035);
            db.ModelSpace.AppendEntity(table);

            byte[] dwg = DwgWriter.ToDwg(db.ToText(), "AC1021");
            List<DwgAnswerKey.Record> records = DwgAnswerKey.Parse(DwgReader.ToDxf(dwg));
            DwgAnswerKey.Record acTable = Assert.Single(records, r => r.Type == "ACAD_TABLE");

            int acDbTable = acTable.Groups.FindIndex(g => g.Key == 100 && g.Value == "AcDbTable");
            Assert.True(acDbTable >= 0);
            var cells = new List<List<KeyValuePair<int, string>>>();
            for (int i = acDbTable; i < acTable.Groups.Count; i++)
            {
                if (acTable.Groups[i].Key == 171)
                {
                    cells.Add(new List<KeyValuePair<int, string>>());
                }

                if (cells.Count > 0)
                {
                    cells[cells.Count - 1].Add(acTable.Groups[i]);
                }
            }

            Assert.Equal(4, cells.Count);
            List<KeyValuePair<int, string>> visCell = cells[2];
            List<KeyValuePair<int, string>> lwCell = cells[3];

            Assert.Contains(visCell, g => g.Key == 289);
            Assert.DoesNotContain(visCell, g => g.Key == 279);
            Assert.Contains(lwCell, g => g.Key == 279 && g.Value == "35");
            Assert.DoesNotContain(lwCell, g => g.Key == 289);
        }

        [Fact]
        public void Row05_XRecord_WithPoint3DGroups110And210And1010_RoundTripsAs3RD()
        {
            var db = new DxfDatabase("AC1032");
            var xrec = new DxfXrecord();
            db.NamedObjectsDictionary.SetAt("GH_XREC_ROW5", xrec);

            string dxf = db.ToText();
            // Inject 10/20/30, 110/120/130, 210/220/230, and 1010/1020/1030 into our XRECORD (handle xrec.Handle).
            dxf = ReplaceFirst(
                dxf,
                @"(0\r?\nXRECORD\r?\n\s*5\r?\n"
                    + Regex.Escape(xrec.Handle)
                    + @"\r?\n.*?100\r?\nAcDbXrecord\r?\n\s*280\r?\n\s*\d+\r?\n)",
                "${1}10\r\n7.0\r\n20\r\n8.0\r\n30\r\n9.0\r\n"
                    + "110\r\n4.0\r\n120\r\n5.0\r\n130\r\n6.0\r\n"
                    + "210\r\n0.0\r\n220\r\n0.0\r\n230\r\n1.0\r\n"
                    + "1010\r\n1.0\r\n1020\r\n2.0\r\n1030\r\n3.0\r\n"
            );

            byte[] dwg = DwgWriter.ToDwg(dxf, "AC1032");
            ulong handle = ulong.Parse(xrec.Handle, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            DwgContainer container = DwgContainer.Read(dwg);
            long offset = container.ObjectMap.Single(e => e.Key == handle).Value;
            var head = new DwgBitReader(container.Objects, offset * 8, container.Objects.LongLength * 8);
            long size = head.ModularShort();
            long handleBits = head.ModularChar(false);
            long dataBits = size * 8 - handleBits;

            List<DwgAnswerKey.Record> after = DwgAnswerKey.Parse(DwgReader.ToDxf(dwg));
            DwgAnswerKey.Record afterXr = Assert.Single(after, r =>
                r.Type == "XRECORD"
                && r.Groups.Any(g =>
                    g.Key == 5 && string.Equals(g.Value, xrec.Handle, StringComparison.OrdinalIgnoreCase)
                )
            );
            Assert.Contains(afterXr.Groups, g => g.Key == 110 && g.Value == "4.0");
            Assert.Contains(afterXr.Groups, g => g.Key == 120 && g.Value == "5.0");
            Assert.Contains(afterXr.Groups, g => g.Key == 130 && g.Value == "6.0");
            Assert.Contains(afterXr.Groups, g => g.Key == 210 && g.Value == "0.0");
            Assert.Contains(afterXr.Groups, g => g.Key == 230 && g.Value == "1.0");
            Assert.Contains(afterXr.Groups, g => g.Key == 1010 && g.Value == "1.0");
            Assert.Contains(afterXr.Groups, g => g.Key == 1020 && g.Value == "2.0");
            Assert.Contains(afterXr.Groups, g => g.Key == 1030 && g.Value == "3.0");

            // 4 points * (2 + 24) = 104 bytes of resbuf payload; if 110/210/1010 were written as 3 single doubles each, payload alone is 116 bytes (> 116*8 bits).
            Assert.True(
                dataBits < 116 * 8,
                "XRECORD data bits too large (" + dataBits + "); 110/210/1010 not encoded as 3RD."
            );
        }

        [Fact]
        public void Row07_MultiLeaderStyle_WrittenToPreR2010_PreservesPropertiesPastVersionGroup179()
        {
            // A DxfDatabase already at AC1021 emits group 179=2 on MLEADERSTYLE and bypasses DxfVersionConverter.
            var db = new DxfDatabase("AC1021");
            db.NamedObjectsDictionary.SetAt("ACAD_MLEADERSTYLE", new DxfDBDictionary());
            var style = new DxfMLeaderStyle { TextHeight = 5.5, ArrowSize = 3.25 };
            db.MLeaderStyleDictionary.SetAt("Standard", style);

            using (var ms = new MemoryStream())
            {
                DwgWriter.Write(db, ms, "AC1021");
                ms.Position = 0;
                DxfDatabase after = DwgReader.Open(ms);
                DxfMLeaderStyle readStyle = after.MLeaderStyleDictionary.GetAt("Standard") as DxfMLeaderStyle;

                Assert.NotNull(readStyle);
                Assert.Equal(5.5, readStyle.TextHeight, 6);
                Assert.Equal(3.25, readStyle.ArrowSize, 6);
            }
        }

        [Fact]
        public void Row08_Hatch_WithSplineEdgeFitPoints_WrittenToPreR2010_PreservesNextEdgeAndSourceHandles()
        {
            var db = new DxfDatabase("AC1032");
            var boundaryLine = new DxfLine(GeoPoint3.Origin, new GeoPoint3(10.0, 0.0, 0.0));
            db.ModelSpace.AppendEntity(boundaryLine);
            var hatch = new DxfHatch();
            hatch.SetHatchPattern(DxfHatchPatternType.PreDefined, "SOLID");
            db.ModelSpace.AppendEntity(hatch);

            string dxf = db.ToText();
            string splineAndLine =
                "91\r\n1\r\n"
                + "92\r\n0\r\n"
                + "93\r\n2\r\n"
                + "72\r\n4\r\n"
                + "94\r\n3\r\n"
                + "73\r\n0\r\n"
                + "74\r\n0\r\n"
                + "95\r\n4\r\n"
                + "96\r\n2\r\n"
                + "40\r\n0.0\r\n40\r\n0.0\r\n40\r\n1.0\r\n40\r\n1.0\r\n"
                + "10\r\n0.0\r\n20\r\n0.0\r\n10\r\n10.0\r\n20\r\n5.0\r\n"
                + "97\r\n2\r\n11\r\n0.0\r\n21\r\n0.0\r\n11\r\n10.0\r\n21\r\n5.0\r\n"
                + "12\r\n1.0\r\n22\r\n0.0\r\n13\r\n1.0\r\n23\r\n0.0\r\n"
                + "72\r\n1\r\n10\r\n10.0\r\n20\r\n5.0\r\n11\r\n0.0\r\n21\r\n0.0\r\n"
                + "97\r\n1\r\n330\r\n"
                + boundaryLine.Handle
                + "\r\n";
            dxf = ReplaceFirst(dxf, @"(100\r?\nAcDbHatch\r?\n.*?)91\r?\n\s*0\r?\n", "${1}" + splineAndLine);

            byte[] dwg = DwgWriter.ToDwg(dxf, "AC1021");
            List<DwgAnswerKey.Record> records = DwgAnswerKey.Parse(DwgReader.ToDxf(dwg));
            DwgAnswerKey.Record readHatch = Assert.Single(records, r => r.Type == "HATCH");

            Assert.Contains(readHatch.Groups, g => g.Key == 72 && g.Value == "1");
            Assert.Contains(readHatch.Groups, g =>
                g.Key == 330 && string.Equals(g.Value, boundaryLine.Handle, StringComparison.OrdinalIgnoreCase)
            );
        }

        [Fact]
        public void Row09_Hatch_WithOptionalColorGroup63Between70And71_PreservesBoundaryPaths()
        {
            var db = new DxfDatabase("AC1032");
            var hatch = new DxfHatch();
            hatch.SetHatchPattern(DxfHatchPatternType.PreDefined, "SOLID");
            var pts = new[] { new GeoPoint2(0, 0), new GeoPoint2(10, 0), new GeoPoint2(10, 10), new GeoPoint2(0, 10) };
            hatch.AppendLoop(
                DxfHatchLoopTypes.External | DxfHatchLoopTypes.Polyline,
                pts,
                new[] { 0.0, 0.0, 0.0, 0.0 }
            );
            db.ModelSpace.AppendEntity(hatch);

            string dxf = db.ToText();
            dxf = ReplaceFirst(dxf, @"(100\r?\nAcDbHatch\r?\n.*?70\r?\n\s*1\r?\n)(\s*71\r?\n)", "${1}63\r\n5\r\n${2}");

            byte[] dwg = DwgWriter.ToDwg(dxf, "AC1032");
            DxfDatabase after = DwgReader.Open(new MemoryStream(dwg, false));
            DxfHatch readHatch = Assert.Single(after.ModelSpace.OfType<DxfHatch>());
            Assert.Equal(1, readHatch.NumberOfLoops);
        }

        [Fact]
        public void Row10_Entity_WithEmptyXDataAppBlock_DoesNotCorruptObjectStream()
        {
            var db = new DxfDatabase("AC1032");
            db.ModelSpace.AppendEntity(new DxfLine(GeoPoint3.Origin, new GeoPoint3(10.0, 20.0, 0.0)));
            string dxf = db.ToText();
            dxf = ReplaceFirst(dxf, @"(100\r?\nAcDbLine\r?\n.*?)(\r?\n\s*0\r?\nENDSEC)", "$1\r\n1001\r\nACAD$2");

            byte[] dwg = DwgWriter.ToDwg(dxf, "AC1032");
            DxfDatabase after = DwgReader.Open(new MemoryStream(dwg, false));
            DxfLine line = Assert.Single(after.ModelSpace.OfType<DxfLine>());
            Assert.True(new GeoPoint3(10.0, 20.0, 0.0).IsEqualTo(line.EndPoint, Tol));
        }

        [Fact]
        public void Row11_TableBefore2010_CellWithUnwrittenFieldHandle_KeepsSubsequentCellsAligned()
        {
            byte[] acadR2004 = DwgAnswerKey.Dwg("table_AC1018");
            string dxf = Encoding.UTF8.GetString(DwgReader.ToDxf(acadR2004));
            dxf = ReplaceFirst(
                dxf,
                @"(100\r?\nAcDbTable\r?\n.*?171\r?\n1\r?\n.*?145\r?\n0\.0\r?\n)1\r?\nTitle\r?\n",
                "${1}344\r\nFFFF\r\n"
            );

            byte[] dwg = DwgWriter.ToDwg(dxf, "AC1018");
            List<DwgAnswerKey.Record> records = DwgAnswerKey.Parse(DwgReader.ToDxf(dwg));
            List<DwgAnswerKey.Record> tables = records.Where(r => r.Type == "ACAD_TABLE").ToList();
            Assert.Equal(2, tables.Count);
            Assert.Contains(tables[0].Groups, g => g.Key == 1 && g.Value == "12.5");
        }

        [Fact]
        public void Row12_MultiLeader_WithPreR2010Arrowhead94And345_UpgradedToR2018_PreservesScaleAndFlags()
        {
            byte[] acadR2000 = DwgAnswerKey.Dwg("leaders_AC1015");
            string dxf = Encoding.UTF8.GetString(DwgReader.ToDxf(acadR2000));
            dxf = ReplaceFirst(
                dxf,
                @"(301\r?\n\}\r?\n.*?176\r?\n0\r?\n293\r?\n0\r?\n)(294\r?\n0\r?\n178\r?\n0\r?\n179\r?\n1\r?\n45\r?\n)1\.0\r?\n",
                "${1}94\r\n0\r\n345\r\n78\r\n294\r\n1\r\n178\r\n2\r\n179\r\n3\r\n45\r\n2.5\r\n"
            );

            byte[] dwg = DwgWriter.ToDwg(dxf, "AC1032");
            List<DwgAnswerKey.Record> records = DwgAnswerKey.Parse(DwgReader.ToDxf(dwg));
            DwgAnswerKey.Record ml = records.First(r => r.Type == "MULTILEADER");
            int close = ml.Groups.FindIndex(g => g.Key == 301 && g.Value == "}");
            List<KeyValuePair<int, string>> tail = ml.Groups.Skip(close + 1).ToList();

            Assert.Contains(tail, g => g.Key == 294 && g.Value == "1");
            Assert.Contains(tail, g => g.Key == 178 && g.Value == "2");
            Assert.Contains(tail, g => g.Key == 179 && g.Value == "3");
            Assert.Contains(tail, g => g.Key == 45 && g.Value == "2.5");
        }

        [Fact]
        public void Row13_Vertex2D_WithNegativeWidths_ClampsToZeroAndPreservesBulges()
        {
            var db = new DxfDatabase("AC1032");
            var poly = new DxfPolyline2d();
            var v1 = new DxfVertex2d
            {
                Position = GeoPoint3.Origin,
                StartWidth = 2.0,
                EndWidth = 2.0,
                Bulge = 0.5,
            };
            var v2 = new DxfVertex2d
            {
                Position = new GeoPoint3(10.0, 0.0, 0.0),
                StartWidth = 3.0,
                EndWidth = 1.0,
                Bulge = 0.25,
            };
            poly.AppendVertex(v1);
            poly.AppendVertex(v2);
            db.ModelSpace.AppendEntity(poly);

            string dxf = db.ToText();
            dxf = ReplaceFirst(dxf, @"(\r?\n\s*40\r?\n)2(\.0)?(\r?\n\s*41\r?\n)2(\.0)?", "${1}-2.0${3}-2.0");
            dxf = ReplaceFirst(dxf, @"(\r?\n\s*40\r?\n)3(\.0)?(\r?\n\s*41\r?\n)1(\.0)?", "${1}-2.0${3}1.0");

            byte[] dwg = DwgWriter.ToDwg(dxf, "AC1032");
            DxfDatabase after = DwgReader.Open(new MemoryStream(dwg, false));
            DxfPolyline2d readPoly = Assert.Single(after.ModelSpace.OfType<DxfPolyline2d>());
            List<DxfVertex2d> verts = readPoly.ToList();
            Assert.Equal(2, verts.Count);
            Assert.Equal(0.5, verts[0].Bulge, 6);
            Assert.Equal(0.25, verts[1].Bulge, 6);
            Assert.Equal(0.0, verts[0].StartWidth, 6);
            Assert.Equal(0.0, verts[0].EndWidth, 6);
            Assert.Equal(0.0, verts[1].StartWidth, 6);
            Assert.Equal(1.0, verts[1].EndWidth, 6);
        }

        [Fact]
        public void Row14_TableCellValues_DatePointAndObjectId_RoundTripInTableAndTableContent()
        {
            var db = new DxfDatabase("AC1032");
            var table = new DxfTable(GeoPoint3.Origin, 2, 2, 10.0, 30.0);
            table.SetTextString(1, 0, "D");
            table.SetTextString(1, 1, "P");
            db.ModelSpace.AppendEntity(table);

            string dxf = db.ToText();
            dxf = ReplaceFirst(
                dxf,
                @"(301\r?\nCELL_VALUE\r?\n\s*93\r?\n\s*\d+\r?\n)\s*90\r?\n\s*4\r?\n\s*1\r?\nD\r?\n\s*94\r?\n\s*0\r?\n300\r?\n\r?\n302\r?\nD\r?\n",
                "${1}90\r\n8\r\n92\r\n8\r\n310\r\n0102030405060708\r\n94\r\n0\r\n300\r\n%lu2\r\n302\r\n2026-01-01\r\n"
            );
            dxf = ReplaceFirst(
                dxf,
                @"(301\r?\nCELL_VALUE\r?\n\s*93\r?\n\s*\d+\r?\n)\s*90\r?\n\s*4\r?\n\s*1\r?\nP\r?\n\s*94\r?\n\s*0\r?\n300\r?\n\r?\n302\r?\nP\r?\n",
                "${1}90\r\n32\r\n11\r\n1.0\r\n21\r\n2.0\r\n31\r\n3.0\r\n94\r\n0\r\n300\r\n%lu2\r\n302\r\n1,2,3\r\n"
            );

            byte[] dwg = DwgWriter.ToDwg(dxf, "AC1032");
            List<DwgAnswerKey.Record> records = DwgAnswerKey.Parse(DwgReader.ToDxf(dwg));
            DwgAnswerKey.Record afterTable = Assert.Single(records, r => r.Type == "ACAD_TABLE");
            Assert.Contains(afterTable.Groups, g => g.Key == 310 && g.Value == "0102030405060708");
            Assert.Contains(afterTable.Groups, g => g.Key == 302 && g.Value == "2026-01-01");
            Assert.Contains(afterTable.Groups, g => g.Key == 302 && g.Value == "1,2,3");

            byte[] tcDwg = DwgAnswerKey.Dwg("table_AC1021");
            string tcDxf = Encoding.UTF8.GetString(DwgReader.ToDxf(tcDwg));
            tcDxf = ReplaceFirst(
                tcDxf,
                @"(0\r?\nTABLECONTENT\r?\n.*?300\r?\nVALUE\r?\n93\r?\n6\r?\n)90\r?\n4\r?\n1\r?\n[^\r\n]+\r?\n",
                "${1}90\r\n64\r\n330\r\n10\r\n"
            );
            byte[] tcOut = DwgWriter.ToDwg(tcDxf, "AC1021");
            List<DwgAnswerKey.Record> tcRecords = DwgAnswerKey.Parse(DwgReader.ToDxf(tcOut));
            DwgAnswerKey.Record afterTc = Assert.Single(tcRecords, r => r.Type == "TABLECONTENT");
            Assert.Contains(afterTc.Groups, g => g.Key == 90 && g.Value == "64");
        }

        [Fact]
        public void Row15_DwgDxfWriter_ShiftJisTrailByte0x5EAndHalfWidthKatakana_AreNotCorrupted()
        {
            // (1) End-to-end R2004 ANSI_932 DWG with Shift-JIS "データ" (83 66 81 5B 83 5E): 0x5E is trail byte of タ.
            var db = new DxfDatabase("AC1018");
            db.ModelSpace.AppendEntity(
                new DxfDBText
                {
                    Position = GeoPoint3.Origin,
                    Height = 2.5,
                    TextString = "データ",
                }
            );
            string dxf = ReplaceFirst(db.ToText(), @"(\$DWGCODEPAGE\r?\n\s*3\r?\n)[^\r\n]+", "${1}ANSI_932");
            byte[] dwg = DwgWriter.ToDwg(dxf, "AC1018");
            DxfDatabase after = DwgReader.Open(new MemoryStream(dwg, false));
            DxfDBText text = Assert.Single(after.ModelSpace.OfType<DxfDBText>());
            Assert.Equal("データ", text.TextString);

            // (2) WriteChunks: 1-byte half-width katakana 'ｱ' (0xB1) + 125 double-byte 'あ' (82 A0) = 251 bytes.
            var longText = new byte[1 + 125 * 2];
            longText[0] = 0xB1;
            for (int i = 0; i < 125; i++)
            {
                longText[1 + i * 2] = 0x82;
                longText[2 + i * 2] = 0xA0;
            }

            var chunkWriter = new DwgDxfWriter(1024, doubleByte: true, shiftJis: true);
            chunkWriter.WriteChunks(3, 1, longText, 250, doubleByte: true, utf8: false, shiftJis: true);
            byte[] chunkOut = chunkWriter.ToArray();

            int split = -1;
            for (int i = 0; i < chunkOut.Length - 6; i++)
            {
                if (
                    chunkOut[i] == 0x0D
                    && chunkOut[i + 1] == 0x0A
                    && chunkOut[i + 2] == (byte)'1'
                    && chunkOut[i + 3] == 0x0D
                )
                {
                    split = i;
                    break;
                }
            }

            Assert.True(split > 0);
            Assert.Equal(0xA0, chunkOut[split - 1]);
            Assert.Equal(0x82, chunkOut[split + 5]);
            Assert.Equal(0xA0, chunkOut[split + 6]);
        }

        [Fact]
        public void Row17Part2_ToDwgFromString_DowngradeDoesNotDecodeLiteralUnicodeEscape()
        {
            // An AC1032 DXF text string holding a literal "\U+0041" saved to AC1018 via DwgWriter.ToDwg(string, version)
            // must preserve "\U+0041" rather than decoding it to "A" after InVersion rewrites $ACADVER to AC1018.
            var db = new DxfDatabase("AC1032");
            db.ModelSpace.AppendEntity(
                new DxfDBText
                {
                    Position = GeoPoint3.Origin,
                    Height = 2.5,
                    TextString = @"\U+0041",
                }
            );
            byte[] dwg = DwgWriter.ToDwg(db.ToText(), "AC1018");
            // Check the DWG binary via DwgReader.ToDxf (DxfReader.Open on AC1018 DXF legitimately decodes \U+ escapes).
            List<DwgAnswerKey.Record> records = DwgAnswerKey.Parse(DwgReader.ToDxf(dwg));
            DwgAnswerKey.Record text = Assert.Single(records, r => r.Type == "TEXT");
            Assert.Contains(text.Groups, g => g.Key == 1 && g.Value == @"\U+0041");
        }

        [Fact]
        public void Row19_DwgBitWriter_OverlongTextClampsPayloadToMatch16BitCount()
        {
            // (1) TV Text: 65535 bytes + NUL would wrap BitShort(65536) to 0 while still writing 65536 payload bytes.
            var tv = new DwgBitWriter();
            tv.Text(new byte[65535]);
            tv.BitLong(12345);
            var tvReader = new DwgBitReader(tv.ToArray());
            int tvCount = (ushort)tvReader.BitShort();
            Assert.Equal(65535, tvCount);
            byte[] tvPayload = tvReader.Bytes(tvCount);
            Assert.Equal(0, tvPayload[tvCount - 1]);
            Assert.Equal(12345, tvReader.BitLong());

            // (2) TU TextUnicode: 65536 chars would wrap BitShort(65536) to 0 while still writing 131072 bytes.
            var tu = new DwgBitWriter();
            tu.TextUnicode(new string('A', 65536));
            tu.BitLong(23456);
            var tuReader = new DwgBitReader(tu.ToArray());
            int tuCount = (ushort)tuReader.BitShort();
            Assert.Equal(65535, tuCount);
            tuReader.Bytes(tuCount * 2);
            Assert.Equal(23456, tuReader.BitLong());

            // (3) TextUnicodeRaw: 65536 chars would wrap RawShort(65536) to 0 while still writing 131072 bytes.
            var raw = new DwgBitWriter();
            raw.TextUnicodeRaw(new string('B', 65536));
            raw.BitLong(34567);
            var rawReader = new DwgBitReader(raw.ToArray());
            int rawCount = (ushort)rawReader.RawShort();
            Assert.Equal(65535, rawCount);
            rawReader.Bytes(rawCount * 2);
            Assert.Equal(34567, rawReader.BitLong());
        }
    }
}
