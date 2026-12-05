using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// Regression tests for the high-severity DWG reader, container, SAT, summary info and drawing parsing findings.
    /// </summary>
    public class DwgReaderAuditHighTests
    {
        [Fact]
        public void Row01_TableStyleWithMissingRoundTripCellStyleMap_DoesNotThrowCollectionModified()
        {
            // Take tcustom_AC1032 (which has a TABLESTYLE with custom cell styles), attach an extension dictionary
            // containing ACAD_ROUNDTRIP_2008_TABLESTYLE_CELLSTYLEMAP -> 7F01 (an XRECORD), write to AC1032, then remove
            // 7F01 from ObjectMap so TakePlaceOfMap hits _objects.Add(map) while AddCellStyleMaps iterates _objects.
            string dxf = Encoding.UTF8.GetString(DwgReader.ToDxf(DwgAnswerKey.Dwg("tcustom_AC1032")));
            List<string> lines = dxf.Replace("\r\n", "\n").Split('\n').ToList();
            int mapKey = lines.FindIndex(l => l.Trim() == "ACAD_ROUNDTRIP_2008_TABLESTYLE_CELLSTYLEMAP");
            Assert.True(mapKey > 0);
            int dicStart = lines.FindLastIndex(mapKey, l => l.Trim() == "DICTIONARY");
            string xdicHandle = lines[dicStart + 2].Trim();
            // Keep the original CELLSTYLEMAP entry so DwgObjectWriter writes the custom cell styles into TABLESTYLE,
            // and add a second entry pointing to XRECORD 7F01 which stays in the DWG DICTIONARY; removing 7F01 from
            // ObjectMap makes TakePlaceOfMap mutate _objects mid-foreach.
            lines.InsertRange(
                mapKey + 3,
                new[]
                {
                    "3",
                    "ACAD_ROUNDTRIP_2008_TABLESTYLE_CELLSTYLEMAP",
                    "360",
                    "7F01",
                    "3",
                    "OTHER_KEY",
                    "360",
                    "7F01",
                }
            );
            int endObjects = lines.FindLastIndex(l => l.Trim() == "ENDSEC");
            lines.InsertRange(
                endObjects - 1,
                new[] { "0", "XRECORD", "5", "7F01", "330", xdicHandle, "100", "AcDbXrecord", "280", "1" }
            );

            byte[] rewritten = DwgWriter.ToDwg(string.Join("\n", lines), "AC1032");
            DwgContainer container = DwgContainer.Read(rewritten);
            Assert.True(container.ObjectMap.RemoveAll(pair => pair.Key == 0x7F01UL) == 1);

            byte[] result = DwgTranscoder.ToDxf(container);

            Assert.Contains(DwgAnswerKey.Parse(result), r => r.Type == "CELLSTYLEMAP");
        }

        [Fact]
        public void Row02_R2000MetricDrawingWithTemplateDescription_ReadsDescriptionAndMeasurement()
        {
            var database = new DxfDatabase("AC1015") { Measurement = DxfMeasurementValue.Metric };

            byte[] bytes = DwgWriter.ToDwg(database.ToText(), "AC1015", out IDictionary<string, int> _, null, "ISO");
            DwgContainer container = DwgContainer.Read(bytes);

            Assert.Equal("ISO", container.TemplateDescription);
            Assert.Equal(1, container.Measurement);
        }

        [Fact]
        public void Row02_R2000MetricDrawingWithEmptyDescription_ReadsMeasurementAsMetric()
        {
            var database = new DxfDatabase("AC1015") { Measurement = DxfMeasurementValue.Metric };

            byte[] bytes = DwgWriter.ToDwg(database.ToText(), "AC1015");
            DwgContainer container = DwgContainer.Read(bytes);

            Assert.Equal(string.Empty, container.TemplateDescription);
            Assert.Equal(1, container.Measurement);
        }

        [Fact]
        public void Row03_R2007SmallSummaryInfoAndPreview_AreNotDroppedByInterleavedSlotCheck()
        {
            var database = new DxfDatabase("AC1021")
            {
                SummaryInfo = new DxfDatabaseSummaryInfoBuilder { Title = "Small" }.ToDatabaseSummaryInfo(),
            };

            byte[] dwg = DwgWriter.ToDwg(database, "AC1021");
            DwgContainer container = DwgContainer.Read(dwg);

            Assert.NotNull(container.SummaryInfo);
            DwgSummaryInfo.Fields fields = DwgSummaryInfo.Read(container.SummaryInfo, true);
            Assert.NotNull(fields);
            Assert.Equal("Small", Encoding.UTF8.GetString(fields.Texts[0]));

            // Also test an Encoding == 1 preview of 875 bytes (section ~1010 bytes, PageSize = 1024, place = 1056, blocks = 5, 5*255 = 1275 > 1056).
            var smallBitmap = new byte[875];
            BitConverter.GetBytes(40).CopyTo(smallBitmap, 0);
            string dxfWithThumb = AddThumbnailSection(database.ToText(), smallBitmap);
            byte[] dwgWithPreview = DwgWriter.ToDwg(dxfWithThumb, "AC1021");
            DwgContainer withPreview = DwgContainer.Read(dwgWithPreview);

            Assert.NotNull(withPreview.Preview);
            Assert.Equal(smallBitmap, DwgPreview.Image(withPreview.Preview));
        }

        [Fact]
        public void Row06_R2010ThreeDSolidWithFaceMaterialOverride_ReadsHistoryHandleAfterMaterials()
        {
            byte[] acisDwg = DwgAnswerKey.Dwg("acis_AC1024");
            string dxfText = Encoding.UTF8.GetString(DwgReader.ToDxf(acisDwg));
            DwgAnswerKey.Record solidRec = DwgAnswerKey
                .Parse(Encoding.UTF8.GetBytes(dxfText))
                .First(r => r.Type == "3DSOLID");
            var satLines = new List<string>();
            bool inGeo = false;
            var cur = new StringBuilder();

            foreach (KeyValuePair<int, string> g in solidRec.Groups)
            {
                if (g.Key == 100)
                {
                    inGeo = g.Value.Trim() == "AcDbModelerGeometry";
                }
                else if (inGeo && (g.Key == 1 || g.Key == 3))
                {
                    cur.Append(g.Value);

                    if (g.Key == 1)
                    {
                        satLines.Add(DxfUnknownEntity.Plain(cur.ToString()));
                        cur.Clear();
                    }
                }
            }

            byte[] sab = DwgSat.ToSab(satLines, AcisFormat.For("AC1024"), string.Empty);
            Assert.NotNull(sab);

            var data = new DwgBitWriter();
            var handles = new DwgBitWriter();
            data.ObjectType(38); // 3DSOLID
            data.Handle(0, 0x100);
            data.BitShort(0); // no EED
            data.Bit(false); // no proxy graphics
            data.Bits2(2); // model space
            data.BitLong(0); // reactors
            data.Bit(true); // no xdictionary
            data.BitShort(256); // ByLayer
            data.BitDouble(1.0); // ltscale
            data.Bits2(0); // ltype ByLayer
            data.Bits2(0); // material ByLayer
            data.RawChar(0); // shadow
            data.Bits2(0); // plotstyle ByLayer
            data.Bit(false); // full visual style
            data.Bit(false); // face visual style
            data.Bit(false); // edge visual style
            data.BitShort(0); // invisible
            data.RawChar(29); // lineweight ByLayer
            handles.Handle(5, 0x10); // layer

            data.Bit(false); // acis_empty = false
            data.Bit(false); // unknown
            data.BitShort(2); // version 2 (SAB)
            data.Bytes(sab);

            data.Bit(false); // wireframe_data_present = false

            // 1 face material override: two BLs + one handle (0x200)
            data.BitLong(1);
            data.BitLong(1);
            data.BitLong(2);
            handles.Handle(5, 0x200);

            // 3DSOLID history handle (0x300)
            handles.Handle(3, 0x300);

            byte[] objBytes = BuildR2010Object(data, handles);
            var reader = new DwgObjectReader(objBytes, new List<DwgClass>(), "AC1024");
            DwgObject read = reader.Read(0x100, 0);

            Assert.True(read.Decoded);
            DwgGroup history = read.Body.Last(g => g.Code == 350);
            Assert.Equal(0x300UL, history.Value);
        }

        [Fact]
        public void Row16_PreR2007DataTableAndField_PreserveCodePageBytesWithoutUtf8Corruption()
        {
            byte[] cafe = { 0x63, 0x61, 0x66, 0xE9 }; // "café" in ANSI_1252
            var classes = new List<DwgClass>
            {
                new DwgClass
                {
                    Number = 500,
                    DxfName = Encoding.ASCII.GetBytes("DATATABLE"),
                    IsEntity = false,
                },
                new DwgClass
                {
                    Number = 501,
                    DxfName = Encoding.ASCII.GetBytes("FIELD"),
                    IsEntity = false,
                },
            };

            // Build AC1018 DATATABLE with name = "café"
            var dtPayload = new DwgBitWriter();
            var dtHandles = new DwgBitWriter();
            dtPayload.Handle(0, 0x100);
            dtPayload.BitShort(0); // EED
            dtPayload.BitLong(0); // reactors
            dtPayload.Bit(true); // no xdic
            dtPayload.BitShort(2); // version
            dtPayload.BitLong(1); // 1 col
            dtPayload.BitLong(0); // 0 rows
            WriteTv(dtPayload, cafe); // table name
            dtPayload.BitLong(1); // col kind = 1
            WriteTv(dtPayload, cafe); // col name
            dtHandles.Handle(4, 0x10); // owner
            byte[] dtBytes = BuildR2004Object(500, dtPayload, dtHandles);

            DwgObject dt = new DwgObjectReader(dtBytes, classes, "AC1018").Read(0x100, 0);

            Assert.True(dt.Decoded);
            Assert.Equal(cafe, (byte[])dt.Body.First(g => g.Code == 1).Value);
            Assert.Equal(cafe, (byte[])dt.Body.First(g => g.Code == 2).Value);

            // Build AC1018 FIELD with code = "café" and string value (type 4) = "café"
            var fPayload = new DwgBitWriter();
            var fHandles = new DwgBitWriter();
            fPayload.Handle(0, 0x101);
            fPayload.BitShort(0); // EED
            fPayload.BitLong(0); // reactors
            fPayload.Bit(true); // no xdic
            WriteTv(fPayload, Encoding.ASCII.GetBytes("AcText"));
            WriteTv(fPayload, cafe); // field code
            fPayload.BitLong(0); // children
            fPayload.BitLong(0); // objects
            WriteTv(fPayload, new byte[0]); // format
            fPayload.BitLong(0);
            fPayload.BitLong(0);
            fPayload.BitLong(0);
            fPayload.BitLong(0);
            fPayload.BitLong(0);
            WriteTv(fPayload, new byte[0]); // error
            fPayload.BitLong(4); // type = string
            fPayload.BitLong(cafe.Length + 1);
            fPayload.Bytes(cafe);
            fPayload.RawChar(0);
            WriteTv(fPayload, cafe); // shown
            fPayload.BitLong(cafe.Length);
            fPayload.BitLong(0); // named values
            fHandles.Handle(4, 0x10); // owner
            byte[] fBytes = BuildR2004Object(501, fPayload, fHandles);

            DwgObject field = new DwgObjectReader(fBytes, classes, "AC1018").Read(0x101, 0);

            Assert.True(field.Decoded);
            Assert.Equal(cafe, (byte[])field.Body.First(g => g.Code == 2).Value);
            Assert.Equal(cafe, (byte[])field.Body.Last(g => g.Code == 1).Value);
        }

        [Fact]
        public void Row17_BuilderDoesNotDecodeEscapesInsideModelerGeometryAndParseConvertedUsesSourceVersion()
        {
            string r2004Dxf = string.Join(
                "\n",
                "0",
                "SECTION",
                "2",
                "HEADER",
                "9",
                "$ACADVER",
                "1",
                "AC1018",
                "0",
                "ENDSEC",
                "0",
                "SECTION",
                "2",
                "ENTITIES",
                "0",
                "3DSOLID",
                "5",
                "100",
                "330",
                "1F",
                "100",
                "AcDbEntity",
                "8",
                "0",
                "100",
                "AcDbModelerGeometry",
                "70",
                "1",
                "1",
                @"abc\u+0001def",
                "0",
                "ENDSEC",
                "0",
                "EOF"
            );

            DwgDrawing parsed = DwgDrawing.Parse(r2004Dxf);
            string satLine = parsed.Entities[0].Of("AcDbModelerGeometry").Text(1);
            Assert.Equal(@"abc\u+0001def", satLine);

            var db = new DxfDatabase("AC1032");
            db.ModelSpace.AppendEntity(new DxfDBText { TextString = @"\U+0041", Height = 2.5 });
            byte[] utf8 = Encoding.UTF8.GetBytes(db.ToText());
            DxfFile file = DxfFile.OpenText(utf8, utf8.Length);

            DwgDrawing converted = DwgDrawing.ParseConverted(file, 1018, new List<string>(), null);
            DwgRecord textRec = converted.Entities.Single(e => e.Type == "TEXT");
            Assert.Equal(@"\U+0041", textRec.Of("AcDbText").Text(1));
        }

        [Fact]
        public void Row18_DwgSatReverseHandles64BitIntegersAndOverflowLengths()
        {
            var lines = new[]
            {
                "21200 0 1 0",
                "7 OpenCAD 7 ACIS 21 1 0",
                "1 9.9999999999999995e-007 1e-010",
                "int64_attrib-name_attrib-gen-attrib $-1 -1 $-1 $-1 $-1 copy keep_all ignore copy @4 test 5000000000 #",
            };

            byte[] sab = DwgSat.ToSab(lines, AcisFormat.For("AC1021"), string.Empty);
            Assert.NotNull(sab);
            string back = DwgSat.ToSat(sab);
            Assert.NotNull(back);
            Assert.Contains("5000000000", back);

            var overflowToken = new[]
            {
                "21200 0 1 0",
                "7 OpenCAD 7 ACIS 21 1 0",
                "1 9.9999999999999995e-007 1e-010",
                "body $-1 -1 @2147483647 x #",
            };
            Assert.Null(DwgSat.ToSab(overflowToken, AcisFormat.For("AC1021"), string.Empty));

            var overflowHeader = new[]
            {
                "21200 0 1 0",
                "2147483647 OpenCAD 7 ACIS 21 1 0",
                "1 9.9999999999999995e-007 1e-010",
            };
            Assert.Null(DwgSat.ToSab(overflowHeader, AcisFormat.For("AC1021"), string.Empty));
        }

        [Fact]
        public void Row19_BitReaderTextAndTextUnicodeHandleLengthsAbove32767()
        {
            const int len = 40000;
            var payload = new byte[len];

            for (int i = 0; i < len; i++)
            {
                payload[i] = (byte)('A' + (i % 26));
            }

            var tvWriter = new DwgBitWriter();
            tvWriter.BitShort(unchecked((short)(len + 1)));
            tvWriter.Bytes(payload);
            tvWriter.RawChar(0);
            tvWriter.BitLong(12345);
            byte[] tvBytes = tvWriter.ToArray();

            var tvReader = new DwgBitReader(tvBytes, 0, tvBytes.LongLength * 8);
            byte[] tvRead = tvReader.Text();
            Assert.Equal(len, tvRead.Length);
            Assert.Equal(12345, tvReader.BitLong());

            var tuWriter = new DwgBitWriter();
            string longStr = new string('B', len);
            tuWriter.BitShort(unchecked((short)len));
            tuWriter.Bytes(Encoding.Unicode.GetBytes(longStr));
            tuWriter.BitLong(67890);
            byte[] tuBytes = tuWriter.ToArray();

            var tuReader = new DwgBitReader(tuBytes, 0, tuBytes.LongLength * 8);
            byte[] tuRead = tuReader.TextUnicode();
            Assert.Equal(len, tuRead.Length);
            Assert.Equal(67890, tuReader.BitLong());
        }

        [Fact]
        public void Row20_SummaryInfoTruncatesStringsExceeding16BitCountToKeepFollowingFieldsAligned()
        {
            foreach (bool unicode in new[] { true, false })
            {
                string version = unicode ? "AC1032" : "AC1018";

                // 40 000 and 65 534 characters fit inside the unsigned 16-bit count (with NUL) and must be preserved verbatim.
                foreach (int exactLength in new[] { 40000, 65534 })
                {
                    var exactDb = new DxfDatabase(version)
                    {
                        SummaryInfo = new DxfDatabaseSummaryInfoBuilder
                        {
                            Comments = new string('A', exactLength),
                            CustomPropertyTable = { new KeyValuePair<string, string>("Key", "Value") },
                        }.ToDatabaseSummaryInfo(),
                    };

                    DwgSummaryInfo.Fields exactFields = DwgSummaryInfo.Read(
                        DwgSummaryInfo.Write(DwgDrawing.Parse(exactDb.ToText()), unicode),
                        unicode
                    );

                    Assert.NotNull(exactFields);
                    Assert.Equal(exactLength, exactFields.Texts[4].Length);
                    Assert.Single(exactFields.Custom);
                    Assert.Equal("Key", Encoding.UTF8.GetString(exactFields.Custom[0].Key));
                    Assert.Equal("Value", Encoding.UTF8.GetString(exactFields.Custom[0].Value));
                }

                // 65 535 and 65 536 characters would wrap the 16-bit count (including NUL); clamp to 65 534 so custom properties stay aligned.
                foreach (int overLength in new[] { 65535, 65536 })
                {
                    var overDb = new DxfDatabase(version)
                    {
                        SummaryInfo = new DxfDatabaseSummaryInfoBuilder
                        {
                            Comments = new string('X', overLength),
                            CustomPropertyTable = { new KeyValuePair<string, string>("Key", "Value") },
                        }.ToDatabaseSummaryInfo(),
                    };

                    DwgSummaryInfo.Fields overFields = DwgSummaryInfo.Read(
                        DwgSummaryInfo.Write(DwgDrawing.Parse(overDb.ToText()), unicode),
                        unicode
                    );

                    Assert.NotNull(overFields);
                    Assert.Equal(65534, overFields.Texts[4].Length);
                    Assert.Single(overFields.Custom);
                    Assert.Equal("Key", Encoding.UTF8.GetString(overFields.Custom[0].Key));
                    Assert.Equal("Value", Encoding.UTF8.GetString(overFields.Custom[0].Value));
                }
            }
        }

        [Fact]
        public void Row21_R2004ContainerRejectsDuplicatePageEntriesAmplifyingDecompressionWork()
        {
            var db = new DxfDatabase("AC1032");
            byte[] valid = DwgWriter.ToDwg(db, "AC1032");
            byte[] crafted = BuildR2004WithRepeatedSectionPage(valid);

            Assert.Throws<FormatException>(() => DwgContainer.Read(crafted));
        }

        [Fact]
        public void Row22_DataStoreRejectsAmplificationAndNegativeSegmentOffsetAsFormatException()
        {
            var neg = new byte[0x200];
            Put32(neg, 0, 0x6472616A);
            Put32(neg, 8, 8);
            Put32(neg, 12, 2);
            Put32(neg, 24, 0x40);
            Put32(neg, 32, 3);
            Put32(neg, 40, 1);
            Put64(neg, 0x70 + 12, 0xA0);
            Put64(neg, 0x70 + 24, unchecked((ulong)-0x30L));
            Put32(neg, 0xD0, 1);
            Put32(neg, 0xD8, 2);
            Put32(neg, 0xDC, 0x30);

            Assert.Throws<FormatException>(() => DwgDataStore.Read(neg));

            int entries = 500;
            int payloadSize = 2000;
            int storeSize = 0x100 + (entries * 12) + 0x100 + payloadSize;
            var amp = new byte[storeSize];
            Put32(amp, 0, 0x6472616A);
            Put32(amp, 8, 8);
            Put32(amp, 12, 2);
            Put32(amp, 24, 0x40);
            Put32(amp, 32, 3);
            Put32(amp, 40, 1);
            int datIdxSeg = 0xA0;
            int dataSeg = datIdxSeg + 0x40 + (entries * 12);
            Put64(amp, 0x70 + 12, (ulong)datIdxSeg);
            Put64(amp, 0x70 + 24, (ulong)dataSeg);
            Put32(amp, datIdxSeg + 0x30, entries);

            for (int i = 0; i < entries; i++)
            {
                Put32(amp, datIdxSeg + 0x38 + (i * 12), 2);
                Put32(amp, datIdxSeg + 0x3C + (i * 12), 0);
            }

            Put32(amp, dataSeg + 0x24, 5);
            Put64(amp, dataSeg + 0x38, 0x100);
            Put32(amp, dataSeg + 0x40, 0);
            Put32(amp, dataSeg + 0x50, payloadSize);

            Assert.Throws<FormatException>(() => DwgDataStore.Read(amp));
        }

        private static void WriteTv(DwgBitWriter writer, byte[] bytes)
        {
            writer.BitShort((short)(bytes.Length + 1));
            writer.Bytes(bytes);
            writer.RawChar(0);
        }

        private static byte[] BuildR2004Object(int type, DwgBitWriter payload, DwgBitWriter handles)
        {
            var data = new DwgBitWriter();
            data.BitShort(type);
            long objSize = data.Position + 32 + payload.Position;
            data.RawLong((int)objSize);
            data.Append(payload);
            data.Append(handles);
            byte[] body = data.ToArray();
            var whole = new DwgBitWriter();
            whole.ModularShort(body.Length);
            whole.Bytes(body);
            byte[] withoutCrc = whole.ToArray();
            int crc = DwgCrc.Of(withoutCrc, 0, withoutCrc.Length, 0xC0C1);
            whole.RawChar(crc & 0xFF);
            whole.RawChar((crc >> 8) & 0xFF);
            return whole.ToArray();
        }

        private static byte[] BuildR2010Object(DwgBitWriter data, DwgBitWriter handles)
        {
            data.Bit(false); // no string stream
            long dataBits = data.Position;
            data.Append(handles);
            data.PadToByte(false);
            byte[] body = data.ToArray();
            long handleBits = (body.Length * 8L) - dataBits;
            var whole = new DwgBitWriter();
            whole.ModularShort(body.Length);
            whole.ModularChar(handleBits);
            whole.Bytes(body);
            byte[] withoutCrc = whole.ToArray();
            int crc = DwgCrc.Of(withoutCrc, 0, withoutCrc.Length, 0xC0C1);
            whole.RawChar(crc & 0xFF);
            whole.RawChar((crc >> 8) & 0xFF);
            return whole.ToArray();
        }

        private static void Put32(byte[] buffer, int at, int value)
        {
            buffer[at] = (byte)value;
            buffer[at + 1] = (byte)(value >> 8);
            buffer[at + 2] = (byte)(value >> 16);
            buffer[at + 3] = (byte)(value >> 24);
        }

        private static void Put64(byte[] buffer, int at, ulong value)
        {
            for (int i = 0; i < 8; i++)
            {
                buffer[at + i] = (byte)(value >> (8 * i));
            }
        }

        private static byte[] BuildR2004WithRepeatedSectionPage(byte[] valid)
        {
            var copy = (byte[])valid.Clone();
            var mask = new byte[0x6C];
            uint seed = 1;

            for (int i = 0; i < mask.Length; i++)
            {
                seed = (seed * 0x343FD) + 0x269EC3;
                mask[i] = (byte)(seed >> 16);
            }

            var head = new byte[0x6C];

            for (int i = 0; i < head.Length; i++)
            {
                head[i] = (byte)(copy[0x80 + i] ^ mask[i]);
            }

            long pageMapAt = BitConverter.ToInt64(head, 0x54) + 0x100;
            int sectionMapId = BitConverter.ToInt32(head, 0x5C);

            byte[] pageMap = ReadSysPage(copy, pageMapAt);
            long secMapAt = 0x100;

            for (int i = 0; i + 8 <= pageMap.Length; i += 8)
            {
                int id = BitConverter.ToInt32(pageMap, i);
                int sz = BitConverter.ToInt32(pageMap, i + 4);

                if (id == sectionMapId)
                {
                    break;
                }

                secMapAt += sz;
            }

            byte[] secMap = ReadSysPage(copy, secMapAt);
            int numDesc = BitConverter.ToInt32(secMap, 0);
            var rebuilt = new MemoryStream();
            rebuilt.Write(secMap, 0, 20);
            int pos = 20;
            bool duplicated = false;

            for (int i = 0; i < numDesc; i++)
            {
                int pageCount = BitConverter.ToInt32(secMap, pos + 8);
                int descHeader = 96;
                int nameEnd = Array.IndexOf(secMap, (byte)0, pos + 32, 64);
                string name = Encoding.ASCII.GetString(
                    secMap,
                    pos + 32,
                    (nameEnd < 0 ? pos + 96 : nameEnd) - (pos + 32)
                );

                if (!duplicated && name == "AcDb:Header" && pageCount >= 1)
                {
                    duplicated = true;
                    var mod = new byte[descHeader];
                    Buffer.BlockCopy(secMap, pos, mod, 0, descHeader);
                    Put32(mod, 8, pageCount + 1);
                    rebuilt.Write(mod, 0, descHeader);
                    rebuilt.Write(secMap, pos + descHeader, 16);
                    rebuilt.Write(secMap, pos + descHeader, pageCount * 16);
                }
                else
                {
                    rebuilt.Write(secMap, pos, descHeader + (pageCount * 16));
                }

                pos += descHeader + (pageCount * 16);
            }

            byte[] newSecMap = rebuilt.ToArray();
            byte[] compressed = DwgLz77.Compress(newSecMap, 0, newSecMap.Length);

            long newSecMapPos = copy.Length;
            var sys = new byte[20 + compressed.Length];
            Put32(sys, 0, 0x4163003B);
            Put32(sys, 4, newSecMap.Length);
            Put32(sys, 8, compressed.Length);
            Put32(sys, 12, 2);
            uint sum = DwgCrc.OfPage(compressed, 0, compressed.Length, DwgCrc.OfPage(sys, 0, 20, 0));
            Put32(sys, 16, unchecked((int)sum));
            Buffer.BlockCopy(compressed, 0, sys, 20, compressed.Length);

            byte[] pmBytes = (byte[])pageMap.Clone();
            long running = 0x100;

            for (int i = 0; i + 8 <= pmBytes.Length; i += 8)
            {
                int id = BitConverter.ToInt32(pmBytes, i);
                int sz = BitConverter.ToInt32(pmBytes, i + 4);

                if (id == sectionMapId)
                {
                    Put32(pmBytes, i, 9998);
                }

                running += sz;
            }

            var pmOut = new MemoryStream();
            pmOut.Write(pmBytes, 0, pmBytes.Length);

            if (newSecMapPos > running)
            {
                var gap = new byte[8];
                Put32(gap, 0, 9999);
                Put32(gap, 4, (int)(newSecMapPos - running));
                pmOut.Write(gap, 0, 8);
            }

            var entry = new byte[8];
            Put32(entry, 0, sectionMapId);
            Put32(entry, 4, sys.Length);
            pmOut.Write(entry, 0, 8);
            byte[] newPm = pmOut.ToArray();
            byte[] compPm = DwgLz77.Compress(newPm, 0, newPm.Length);
            var pmSys = new byte[20 + compPm.Length];
            Put32(pmSys, 0, 0x41630E3B);
            Put32(pmSys, 4, newPm.Length);
            Put32(pmSys, 8, compPm.Length);
            Put32(pmSys, 12, 2);
            uint pmSum = DwgCrc.OfPage(compPm, 0, compPm.Length, DwgCrc.OfPage(pmSys, 0, 20, 0));
            Put32(pmSys, 16, unchecked((int)pmSum));
            Buffer.BlockCopy(compPm, 0, pmSys, 20, compPm.Length);

            long newPmPos = newSecMapPos + sys.Length;
            var fileOut = new MemoryStream();
            fileOut.Write(copy, 0, copy.Length);
            fileOut.Write(sys, 0, sys.Length);
            fileOut.Write(pmSys, 0, pmSys.Length);
            byte[] result = fileOut.ToArray();

            Put64(head, 0x54, (ulong)(newPmPos - 0x100));
            Put32(head, 0x68, 0);
            uint headCrc = DwgCrc.Of32(head, 0, head.Length, 0);
            Put32(head, 0x68, unchecked((int)headCrc));

            for (int i = 0; i < head.Length; i++)
            {
                result[0x80 + i] = (byte)(head[i] ^ mask[i]);
            }

            return result;
        }

        private static string AddThumbnailSection(string text, byte[] image)
        {
            int eof = text.LastIndexOf("EOF", StringComparison.Ordinal);
            int at = text.LastIndexOf("  0", eof, StringComparison.Ordinal);
            string nl = text.Contains("\r\n") ? "\r\n" : "\n";
            var section = new StringBuilder();
            section.Append("  0").Append(nl).Append("SECTION").Append(nl);
            section.Append("  2").Append(nl).Append("THUMBNAILIMAGE").Append(nl);
            section.Append(" 90").Append(nl).Append(image.Length.ToString(CultureInfo.InvariantCulture)).Append(nl);

            for (int i = 0; i < image.Length; i += 127)
            {
                string hex = string.Concat(
                    image.Skip(i).Take(127).Select(b => b.ToString("X2", CultureInfo.InvariantCulture))
                );
                section.Append("310").Append(nl).Append(hex).Append(nl);
            }

            section.Append("  0").Append(nl).Append("ENDSEC").Append(nl);
            return text.Insert(at, section.ToString());
        }

        private static byte[] ReadSysPage(byte[] file, long at)
        {
            int plain = BitConverter.ToInt32(file, (int)at + 4);
            int comp = BitConverter.ToInt32(file, (int)at + 8);
            var dst = new byte[plain];
            DwgLz77.Decompress(file, at + 20, comp, dst);
            return dst;
        }
    }
}
