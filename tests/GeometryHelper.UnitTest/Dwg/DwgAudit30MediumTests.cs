using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// Regression tests for the MEDIUM-severity Dwg/ findings of audit30 (rows 19-26).
    /// </summary>
    public class DwgAudit30MediumTests
    {
        private static string InsertBeforeSectionEnd(string dxf, string sectionName, string block)
        {
            var lines = new List<string>(dxf.Replace("\r\n", "\n").Split('\n'));
            int sec = -1;

            for (int i = 0; i + 1 < lines.Count; i += 2)
            {
                if (lines[i].Trim() == "2" && lines[i + 1].Trim() == sectionName)
                {
                    sec = i;
                    break;
                }
            }

            Assert.True(sec >= 0);

            for (int i = sec + 2; i + 1 < lines.Count; i += 2)
            {
                if (lines[i].Trim() == "0" && lines[i + 1].Trim() == "ENDSEC")
                {
                    lines.InsertRange(i, block.Replace("\r\n", "\n").Split('\n'));
                    break;
                }
            }

            return string.Join("\n", lines);
        }

        [Fact]
        public void Row19_LinetypeWithMoreThan255Dashes_WritesExactly256Handles()
        {
            var db = new DxfDatabase("AC1032");
            string dxf = db.ToText();
            DwgDrawing drawing = DwgDrawing.Parse(dxf);

            var ltype = new DwgRecord
            {
                Type = "LTYPE",
                Handle = 0x7E19,
                Owner = drawing.Table("LTYPE").Handle,
            };
            ltype.Body.Add(new KeyValuePair<int, string>(100, "AcDbSymbolTableRecord"));
            ltype.Body.Add(new KeyValuePair<int, string>(100, "AcDbLinetypeTableRecord"));
            ltype.Body.Add(new KeyValuePair<int, string>(2, "MANY_DASHES"));
            ltype.Body.Add(new KeyValuePair<int, string>(70, "0"));
            ltype.Body.Add(new KeyValuePair<int, string>(3, ""));
            ltype.Body.Add(new KeyValuePair<int, string>(72, "65"));
            ltype.Body.Add(new KeyValuePair<int, string>(73, "260"));
            ltype.Body.Add(new KeyValuePair<int, string>(40, "260.0"));

            for (int i = 0; i < 260; i++)
            {
                ltype.Body.Add(new KeyValuePair<int, string>(49, "1.0"));
                ltype.Body.Add(new KeyValuePair<int, string>(74, "0"));
            }

            var written = new HashSet<ulong>(drawing.All.Select(r => r.Handle)) { 0x7E19 };
            var writer = new DwgObjectWriter(drawing, 1032, new List<string>(), written);
            byte[] obj = writer.Write(ltype);

            // Inspect the handle stream in the written R2018 object by decoding every handle in it:
            // owner (1) + xref (1) + 255 dash style handles = 257 handles.
            // With the bug (260 dash handles), 262 handles are written (5 extra handles).
            var head = new DwgBitReader(obj, 0, obj.LongLength * 8);
            long size = head.ModularShort();
            long handleBits = head.ModularChar(false);
            long start = head.Position / 8;
            long endBits = (start + size) * 8;
            var handles = new DwgBitReader(obj, endBits - handleBits, endBits);
            int handleCount = 0;

            while (handles.Remaining >= 8)
            {
                handles.Handle(0x7E19UL);
                handleCount++;
            }

            Assert.Equal(257, handleCount);
        }

        [Fact]
        public void Row20_ReadSplineWithInflatedControlCountInLargePaddedObject_ThrowsFormatExceptionNotOom()
        {
            // Craft an AC1015 SPLINE object whose data stream is padded with 2.5 MB (20,000,000 bits) and claims
            // controls = 16,000,000. With default minBitsPerItem = 1, Count(16_000_000) succeeds and tries to pre-allocate
            // new List<GeoPoint3>(16_000_000) (~384 MB) before reading point 0 (and 80M on 10 MB -> OOM).
            // With minBitsPerItem = 6 (each 3BD point takes >= 6 bits) and InitialCapacity, Count immediately throws
            // FormatException("The object names more values than it has room for.").
            var tail = new DwgBitWriter();
            tail.Handle(0, 0x7E20);
            tail.BitShort(0);
            tail.Bit(false);
            tail.Bit(true);
            tail.Bit(false); // entity mode = model space (2)
            tail.BitLong(0);
            tail.Bit(true); // nolinks = true
            tail.BitShort(256);
            tail.BitDouble(1.0);
            tail.Bit(false);
            tail.Bit(false);
            tail.Bit(false);
            tail.Bit(false);
            tail.BitShort(0);
            tail.RawChar(29);
            tail.BitLong(1); // scenario = 1 (control points)
            tail.BitLong(1); // degree = 1
            tail.Bit(false); // rational
            tail.Bit(false); // closed
            tail.Bit(false); // periodic
            tail.BitDouble(1E-9);
            tail.BitDouble(1E-10);
            tail.BitLong(0); // knots = 0
            tail.BitLong(16_000_000); // controls = 16,000,000 (needs 96M bits > 20M available)
            tail.Bit(false); // weighted
            tail.Bytes(new byte[2_500_000]);

            var full = new DwgBitWriter();
            full.BitShort(0x24); // SPLINE
            long dataBitsBeforeHandles = full.Position + 32 + tail.Position;
            full.RawLong((int)dataBitsBeforeHandles);
            full.Append(tail);
            // AC1015 ReadEntityCommon reads XDictionary handle (noDictionary == false) then layer handle.
            full.Handle(5, 0);
            full.Handle(5, 0);
            full.PadToByte();
            byte[] payload = full.ToArray();

            var framed = new MemoryStream();
            var ms = new DwgBitWriter();
            ms.ModularShort(payload.Length);
            byte[] msBytes = ms.ToArray();
            framed.Write(msBytes, 0, msBytes.Length);
            framed.Write(payload, 0, payload.Length);
            byte[] withoutCrc = framed.ToArray();
            int crc = DwgCrc.Of(withoutCrc, 0, withoutCrc.Length, DwgCrc.Seed);
            framed.WriteByte((byte)(crc & 0xFF));
            framed.WriteByte((byte)((crc >> 8) & 0xFF));
            byte[] objectBytes = framed.ToArray();

            var reader = new DwgObjectReader(objectBytes, new List<DwgClass>(), "AC1015");
            var ex = Assert.Throws<FormatException>(() => reader.Read(0x7E20UL, 0));
            Assert.Contains("more values than it has room for", ex.Message);
        }

        [Fact]
        public void Row21_AcadTableMergedSpanBeyondGrid_IsClampedAndReadsBackWithoutFormatException()
        {
            string dxf = Encoding.UTF8.GetString(DwgAnswerKey.Key("tclean_AC1032"));
            // Strip TABLECONTENT so TableContentOf builds merged ranges from AcDbTable cells' 175/176 groups.
            var lines = new List<string>(dxf.Replace("\r\n", "\n").Split('\n'));
            for (int i = 0; i + 1 < lines.Count; i += 2)
            {
                if (lines[i].Trim() == "0" && lines[i + 1].Trim() == "TABLECONTENT")
                {
                    int end = i + 2;
                    while (end + 1 < lines.Count && lines[end].Trim() != "0")
                    {
                        end += 2;
                    }

                    lines.RemoveRange(i, end - i);
                    break;
                }
            }

            // Find the last cell's group 175 inside AcDbTable and set it to 99 (far beyond column count).
            int tableStart = -1;
            for (int i = 0; i + 1 < lines.Count; i += 2)
            {
                if (lines[i].Trim() == "100" && lines[i + 1].Trim() == "AcDbTable")
                {
                    tableStart = i;
                    break;
                }
            }

            Assert.True(tableStart >= 0);
            int last175 = -1;
            for (int i = tableStart + 2; i + 1 < lines.Count; i += 2)
            {
                if (lines[i].Trim() == "0")
                {
                    break;
                }

                if (lines[i].Trim() == "175")
                {
                    last175 = i;
                }
            }

            Assert.True(last175 >= 0);
            // Also make sure its covered flag (173) right before 175 is 0 so TableCellOf emits a merged range.
            for (int i = last175 - 2; i >= tableStart; i -= 2)
            {
                if (lines[i].Trim() == "173")
                {
                    lines[i + 1] = "0";
                    break;
                }
            }

            lines[last175 + 1] = "99";

            byte[] dwg = DwgWriter.ToDwg(string.Join("\n", lines), "AC1032");
            // Must decode ACAD_TABLE without FormatException("The table has a merged range outside its cells.")!
            DwgContainer container = DwgContainer.Read(dwg);
            List<DwgClass> classes = DwgClass.ReadAll(container.Classes, container.Version);
            var reader = new DwgObjectReader(container.Objects, classes, container.Version);
            bool foundTable = false;

            foreach (KeyValuePair<ulong, long> entry in container.ObjectMap)
            {
                DwgObject obj = reader.Read(entry.Key, entry.Value);
                if (obj.Name == "ACAD_TABLE")
                {
                    foundTable = true;
                    Assert.True(obj.Decoded);
                }
            }

            Assert.True(foundTable);
        }

        [Fact]
        public void Row22_ReadVport_PreservesVisualStyleAndUcsHandles()
        {
            // AutoCAD 2021's own xclip_AC1032.dwg has *Active VPORT with visual style handle 348 = 121.
            byte[] dxfBytes = DwgReader.ToDxf(DwgAnswerKey.Dwg("xclip_AC1032"));
            DwgDrawing drawing = DwgDrawing.Parse(Encoding.UTF8.GetString(dxfBytes));
            DwgRecord vport = drawing.Table("VPORT").Records.Single();
            Assert.Equal(0x121UL, vport.Of("AcDbViewportTableRecord").Handle(348));

            // Also verify namedUcs (345) and baseUcs (346) round-trip through WriteVport -> ReadVport.
            string text = Encoding.UTF8.GetString(dxfBytes);
            // Add a UCS record and point VPORT 345 and 346 to it.
            var db = new DxfDatabase("AC1032");
            string dbDxf = db.ToText();
            // Inject 345, 346, 348 into *Active VPORT pointing to valid written handles (e.g. root dict or existing handles).
            DwgDrawing baseDrawing = DwgDrawing.Parse(dbDxf);
            ulong anyHandle1 = baseDrawing.Table("LAYER").Records[0].Handle;
            ulong anyHandle2 = baseDrawing.Table("STYLE").Records[0].Handle;
            ulong anyHandle3 = baseDrawing.Table("LTYPE").Records[0].Handle;
            string hex1 = anyHandle1.ToString("X", CultureInfo.InvariantCulture);
            string hex2 = anyHandle2.ToString("X", CultureInfo.InvariantCulture);
            string hex3 = anyHandle3.ToString("X", CultureInfo.InvariantCulture);

            string patched = Regex.Replace(
                dbDxf,
                @"(100\r?\nAcDbViewportTableRecord\r?\n(?:.*?\r?\n)*?\s*78\r?\n\s*0\r?\n)",
                $"${{1}}345\n{hex1}\n346\n{hex2}\n348\n{hex3}\n",
                RegexOptions.Singleline
            );
            Assert.NotEqual(dbDxf, patched);
            byte[] dwg = DwgWriter.ToDwg(patched, "AC1032");
            DwgDrawing roundTripped = DwgDrawing.Parse(Encoding.UTF8.GetString(DwgReader.ToDxf(dwg)));
            DwgGroups vpGroups = roundTripped.Table("VPORT").Records.Single().Of("AcDbViewportTableRecord");
            Assert.Equal(anyHandle1, vpGroups.Handle(345));
            Assert.Equal(anyHandle2, vpGroups.Handle(346));
            Assert.Equal(anyHandle3, vpGroups.Handle(348));
        }

        [Fact]
        public void Row23_SummaryInfoJulianMillisecondsRoundingToFullDay_CarriesToNextDay()
        {
            var db = new DxfDatabase("AC1032");
            string dxf = db.ToText();
            // Ensure $TDUCREATE = 2460000.9999999995 and $TDINDWG = 1.9999999995 are in HEADER.
            dxf = Regex.Replace(
                dxf,
                @"(\$ACADVER\r?\n\s*1\r?\nAC1032\r?\n)",
                "${1}9\n$TDUCREATE\n40\n2460000.9999999995\n9\n$TDINDWG\n40\n1.9999999995\n"
            );
            // Also overwrite any existing $TDUCREATE / $TDINDWG later in HEADER.
            dxf = Regex.Replace(dxf, @"(\$TDUCREATE\r?\n\s*40\r?\n)[^\r\n]+", "${1}2460000.9999999995");
            dxf = Regex.Replace(dxf, @"(\$TDINDWG\r?\n\s*40\r?\n)[^\r\n]+", "${1}1.9999999995");

            DwgDrawing drawing = DwgDrawing.Parse(dxf);
            byte[] summary = DwgSummaryInfo.Write(drawing, true);
            // Skip the 8 empty UTF-16 text fields (each is 2-byte count + count*2 bytes).
            int at = 0;
            for (int i = 0; i < 8; i++)
            {
                int len = summary[at] | (summary[at + 1] << 8);
                at += 2 + (len * 2);
            }

            int tdindwgDays = BitConverter.ToInt32(summary, at);
            int tdindwgMs = BitConverter.ToInt32(summary, at + 4);
            int createdDay = BitConverter.ToInt32(summary, at + 8);
            int createdMs = BitConverter.ToInt32(summary, at + 12);

            Assert.Equal(2, tdindwgDays);
            Assert.Equal(0, tdindwgMs);
            Assert.Equal(2460001, createdDay);
            Assert.Equal(0, createdMs);
        }

        [Fact]
        public void Row24_CorruptPreviewWithInflatedSize_DoesNotStarveTemplateBudget()
        {
            var db = new DxfDatabase("AC1032") { Measurement = DxfMeasurementValue.Metric };
            byte[] valid = DwgWriter.ToDwg(db.ToText(), "AC1032", out IDictionary<string, int> _, null, "ISO");
            List<KeyValuePair<string, byte[]>> sections = DwgContainer.SectionsOf(
                valid,
                out Dictionary<string, int[]> layout
            );

            var beforePreview = new HashSet<string>
            {
                "AcDb:Header",
                "AcDb:Classes",
                "AcDb:Handles",
                "AcDb:AcDbObjects",
                "AcDb:AcDsPrototype_1b",
            };
            long headerCost = 0;
            foreach (KeyValuePair<string, byte[]> sec in sections)
            {
                if (beforePreview.Contains(sec.Key))
                {
                    int ps = layout[sec.Key][1];
                    int pagesCount = Math.Max(1, (sec.Value.Length + ps - 1) / ps);
                    headerCost += Math.Max(sec.Value.Length, (long)pagesCount * ps);
                }
            }

            // Converge previewSize to leave ~12 KB (< 0x7400 = 29,696 for AcDb:Template) after Join(AcDb:Preview).
            int targetPreview = 8_500_000;
            byte[] dwg = null;
            for (int iter = 0; iter < 6; iter++)
            {
                dwg = BuildWithPreview(sections, layout, new byte[targetPreview], targetPreview);
                long exactBudget = (dwg.Length * 64L) + (8L << 20);
                // PageMap + SectionMap are ~2 KB total; leave ~12 KB remaining after Preview.
                targetPreview = (int)(exactBudget - headerCost - 14_000);
            }

            dwg = BuildWithPreview(sections, layout, new byte[targetPreview], targetPreview);
            // Corrupt AcDb:Preview's first compressed data byte at 0x120 so Join fails CRC.
            dwg[0x120] ^= 0xFF;

            DwgContainer read = DwgContainer.Read(dwg);
            Assert.Null(read.Preview);
            Assert.Equal("ISO", read.TemplateDescription);
        }

        private static byte[] BuildWithPreview(
            List<KeyValuePair<string, byte[]>> sections,
            Dictionary<string, int[]> layout,
            byte[] previewData,
            int previewPageSize
        )
        {
            var writer = new DwgContainerWriter("AC1032", 174, 30);
            int[] previewMeta = layout["AcDb:Preview"];
            writer.Add("AcDb:Preview", previewData, previewMeta[0], previewPageSize, true);

            foreach (KeyValuePair<string, byte[]> sec in sections)
            {
                if (sec.Key == "AcDb:Preview")
                {
                    continue;
                }

                int[] meta = layout[sec.Key];
                writer.Add(sec.Key, sec.Value, meta[0], meta[1], meta[2] == 2);
            }

            return writer.ToArray();
        }

        private static byte[] ReplaceObjectInDwg(byte[] dwg, ulong handle, byte[] replacementObj)
        {
            List<KeyValuePair<string, byte[]>> sections = DwgContainer.SectionsOf(
                dwg,
                out Dictionary<string, int[]> layout
            );
            DwgContainer orig = DwgContainer.Read(dwg);
            long appendedAt = orig.Objects.Length;
            var extendedObjects = new byte[orig.Objects.Length + replacementObj.Length];
            Buffer.BlockCopy(orig.Objects, 0, extendedObjects, 0, orig.Objects.Length);
            Buffer.BlockCopy(replacementObj, 0, extendedObjects, (int)appendedAt, replacementObj.Length);

            var updatedMap = new List<KeyValuePair<ulong, long>>(orig.ObjectMap);
            int idx = updatedMap.FindIndex(kv => kv.Key == handle);
            Assert.True(idx >= 0);
            updatedMap[idx] = new KeyValuePair<ulong, long>(handle, appendedAt);
            byte[] handlesSection = DwgReaderAuditMediumPart1Tests.BuildObjectMap(updatedMap);

            var writer = new DwgContainerWriter("AC1032", 174, 30);
            foreach (KeyValuePair<string, byte[]> sec in sections)
            {
                int[] meta = layout[sec.Key];
                byte[] payload =
                    sec.Key == "AcDb:AcDbObjects" ? extendedObjects
                    : sec.Key == "AcDb:Handles" ? handlesSection
                    : sec.Value;
                writer.Add(sec.Key, payload, meta[0], meta[1], meta[2] == 2);
            }

            return writer.ToArray();
        }

        [Fact]
        public void Row25_CellStyleMapZeroHandleAndHandleCollision_ProduceValidUniqueHandles()
        {
            // Case 1: TABLESTYLE with CellStyleMap != null whose XDictionary has
            // (3, "ACAD_ROUNDTRIP_2008_TABLESTYLE_CELLSTYLEMAP"), (360, 0).
            byte[] srcDwg = DwgAnswerKey.Dwg("tcustom_AC1032");
            DwgDrawing drawing = DwgDrawing.Parse(Encoding.UTF8.GetString(DwgReader.ToDxf(srcDwg)));
            DwgRecord origStyle = drawing.All.First(r => r.Type == "TABLESTYLE" && r.XDictionary != 0);
            ulong xdicHandle = origStyle.XDictionary;

            var zeroDict = new DwgRecord
            {
                Type = "DICTIONARY",
                Handle = xdicHandle,
                Owner = origStyle.Handle,
            };
            zeroDict.Body.Add(new KeyValuePair<int, string>(100, "AcDbDictionary"));
            zeroDict.Body.Add(new KeyValuePair<int, string>(280, "1"));
            zeroDict.Body.Add(new KeyValuePair<int, string>(281, "1"));
            zeroDict.Body.Add(new KeyValuePair<int, string>(3, "ACAD_ROUNDTRIP_2008_TABLESTYLE_CELLSTYLEMAP"));
            zeroDict.Body.Add(new KeyValuePair<int, string>(360, "0"));

            List<string> classNames = drawing.Classes.Select(c => c.Of(null).Text(1).Trim()).ToList();
            var writer = new DwgObjectWriter(
                drawing,
                1032,
                classNames,
                new HashSet<ulong>(drawing.All.Select(r => r.Handle)) { 0UL }
            );
            byte[] dwgZero = ReplaceObjectInDwg(srcDwg, xdicHandle, writer.Write(zeroDict));

            byte[] outDxf = DwgReader.ToDxf(dwgZero);
            DwgDrawing outDrawing = DwgDrawing.Parse(Encoding.UTF8.GetString(outDxf));
            List<DwgRecord> maps = outDrawing.All.Where(r => r.Type == "CELLSTYLEMAP").ToList();
            Assert.NotEmpty(maps);
            Assert.All(maps, m => Assert.NotEqual(0UL, m.Handle));

            // Case 2: Two TABLESTYLEs where style1 has no XDictionary (allocates HANDSEED for dict, HANDSEED+1 for map)
            // and style2's XDictionary points to that exact missing handle (HANDSEED+1) -> must not emit duplicate handles!
            string dxf2 = Encoding.UTF8.GetString(DwgReader.ToDxf(srcDwg));
            var lines2 = new List<string>(dxf2.Replace("\r\n", "\n").Split('\n'));
            int origStyleAt = -1;
            for (int i = 0; i + 3 < lines2.Count; i += 2)
            {
                if (
                    lines2[i].Trim() == "0"
                    && lines2[i + 1].Trim() == "TABLESTYLE"
                    && string.Equals(
                        lines2[i + 3].Trim(),
                        origStyle.Handle.ToString("X", CultureInfo.InvariantCulture),
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    origStyleAt = i;
                    break;
                }
            }

            Assert.True(origStyleAt >= 0);
            int origStyleEnd = origStyleAt + 2;
            while (origStyleEnd + 1 < lines2.Count && lines2[origStyleEnd].Trim() != "0")
            {
                origStyleEnd += 2;
            }

            var style2Lines = lines2.GetRange(origStyleAt, origStyleEnd - origStyleAt);
            style2Lines[3] = "7050";
            for (int i = 0; i + 1 < style2Lines.Count; i += 2)
            {
                if (style2Lines[i].Trim() == "360")
                {
                    style2Lines[i + 1] = "7051";
                    break;
                }
            }

            // Keep origStyle's XDictionary in DXF so WriteTableStyle writes origStyle's custom cell styles (id >= 101);
            // DwgFileWriter strips origStyle's round-trip-only XDictionary in AC1032, so origStyle has XDictionary == 0
            // and CellStyleMap != null when read back (allocating collSeed for dict and collSeed + 1 for map).
            // Give style2 (7050) its own copy of origStyle's CELLSTYLEMAP (7052) under dict2 (7051) plus a dummy XRECORD
            // (7053) so dict2 is kept in the AC1032 DWG; then rewrite dict2 to point to missing handle collSeed + 1.
            int origMapAt = -1;
            DwgRecord origMap = drawing.All.First(r => r.Type == "CELLSTYLEMAP");
            string origMapHex = origMap.Handle.ToString("X", CultureInfo.InvariantCulture);
            for (int i = 0; i + 3 < lines2.Count; i += 2)
            {
                if (
                    lines2[i].Trim() == "0"
                    && lines2[i + 1].Trim() == "CELLSTYLEMAP"
                    && string.Equals(lines2[i + 3].Trim(), origMapHex, StringComparison.OrdinalIgnoreCase)
                )
                {
                    origMapAt = i;
                    break;
                }
            }

            Assert.True(origMapAt >= 0);
            int origMapEnd = origMapAt + 2;
            while (origMapEnd + 1 < lines2.Count && lines2[origMapEnd].Trim() != "0")
            {
                origMapEnd += 2;
            }

            var map2Lines = lines2.GetRange(origMapAt, origMapEnd - origMapAt);
            map2Lines[3] = "7052";
            for (int i = 0; i + 1 < map2Lines.Count; i += 2)
            {
                if (map2Lines[i].Trim() == "330")
                {
                    map2Lines[i + 1] = "7051";
                    break;
                }
            }

            // Add style2 (7050) to ACAD_TABLESTYLE dictionary so DwgTranscoder emits both TABLESTYLEs and their maps.
            for (int i = 0; i + 1 < lines2.Count; i += 2)
            {
                if (
                    (lines2[i].Trim() == "350" || lines2[i].Trim() == "360")
                    && string.Equals(
                        lines2[i + 1].Trim(),
                        origStyle.Handle.ToString("X", CultureInfo.InvariantCulture),
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    lines2.InsertRange(i + 2, new[] { "3", "STYLE2", lines2[i].Trim(), "7050" });
                    break;
                }
            }

            string dxf2Styles = InsertBeforeSectionEnd(
                string.Join("\n", lines2),
                "OBJECTS",
                string.Join("\n", style2Lines)
                    + "\n"
                    + string.Join("\n", map2Lines)
                    + "\n0\nDICTIONARY\n5\n7051\n330\n7050\n100\nAcDbDictionary\n280\n1\n281\n1\n3\nACAD_ROUNDTRIP_2008_TABLESTYLE_CELLSTYLEMAP\n360\n7052\n3\nKEEP_DICT\n360\n7053"
                    + "\n0\nXRECORD\n5\n7053\n330\n7051\n100\nAcDbXrecord\n280\n1"
            );
            byte[] dwg2Styles = DwgWriter.ToDwg(dxf2Styles, "AC1032");
            DwgContainer cColl = DwgContainer.Read(dwg2Styles);
            ulong collSeed = DwgHeaderVariables.Read(cColl).Handle("HANDSEED");
            ulong collTarget = collSeed + 1;

            DwgDrawing dColl = DwgDrawing.Parse(dxf2Styles);
            var dict2Rec = new DwgRecord
            {
                Type = "DICTIONARY",
                Handle = 0x7051UL,
                Owner = 0x7050UL,
            };
            dict2Rec.Body.Add(new KeyValuePair<int, string>(100, "AcDbDictionary"));
            dict2Rec.Body.Add(new KeyValuePair<int, string>(280, "1"));
            dict2Rec.Body.Add(new KeyValuePair<int, string>(281, "1"));
            dict2Rec.Body.Add(new KeyValuePair<int, string>(3, "ACAD_ROUNDTRIP_2008_TABLESTYLE_CELLSTYLEMAP"));
            dict2Rec.Body.Add(
                new KeyValuePair<int, string>(360, collTarget.ToString("X", CultureInfo.InvariantCulture))
            );
            var wColl = new DwgObjectWriter(
                dColl,
                1032,
                dColl.Classes.Select(c => c.Of(null).Text(1).Trim()).ToList(),
                new HashSet<ulong>(dColl.All.Select(r => r.Handle)) { 0x7051UL, collTarget }
            );
            byte[] dwgColl = ReplaceObjectInDwg(dwg2Styles, 0x7051UL, wColl.Write(dict2Rec));

            byte[] outColl = DwgReader.ToDxf(dwgColl);
            DwgDrawing outCollDrawing = DwgDrawing.Parse(Encoding.UTF8.GetString(outColl));
            List<ulong> mapHandles = outCollDrawing
                .All.Where(r => r.Type == "CELLSTYLEMAP")
                .Select(r => r.Handle)
                .ToList();
            Assert.True(mapHandles.Count >= 2);
            Assert.Equal(mapHandles.Count, mapHandles.Distinct().Count());
            Assert.DoesNotContain(0UL, mapHandles);
        }

        [Fact]
        public void Row26_ShapeFile_BlocksUncAndDevicePathsAndChecksExtensionOnBaseName()
        {
            Assert.True(DwgTranscoder.IsUncOrDevicePath(@"\\attacker\share\font.shx"));
            Assert.True(DwgTranscoder.IsUncOrDevicePath("//attacker/share/font.shx"));
            Assert.True(DwgTranscoder.IsUncOrDevicePath(@"\\?\C:\dir\font.shx"));
            Assert.False(DwgTranscoder.IsUncOrDevicePath(@"C:\dir.with.dot\font"));

            string outsideDir = Path.Combine(Path.GetTempPath(), "gh-outside.dot-" + Guid.NewGuid().ToString("N"));
            string supportDir = Path.Combine(Path.GetTempPath(), "gh-support-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(outsideDir);
            Directory.CreateDirectory(supportDir);

            try
            {
                string outsideShx = Path.Combine(outsideDir, "secret.shx");
                File.WriteAllBytes(outsideShx, DwgShapeTests.ShapeFile(new KeyValuePair<int, string>(130, "LEAKED")));

                // Take shapes_AC1032 read without support folders (so SHAPE entities keep group 70 = 130 by number)
                // and point STYLE group 3 to a Windows device/UNC-prefixed path (\\?\<outsideShx>) that File.Exists
                // would otherwise resolve immediately without network I/O.
                string dxf = Encoding.UTF8.GetString(DwgReader.ToDxf(DwgAnswerKey.Dwg("shapes_AC1032")));
                string uncPrefixed = @"\\?\" + outsideShx;
                string patchedUnc = dxf.Replace("ltypeshp.shx", uncPrefixed);
                Assert.NotEqual(dxf, patchedUnc);
                byte[] dwgUnc = DwgWriter.ToDwg(patchedUnc, "AC1032");

                // Must NOT read the \\?\ / UNC path outside supportDir!
                byte[] outUnc = DwgReader.ToDxf(dwgUnc, new[] { supportDir });
                Assert.DoesNotContain("LEAKED", Encoding.UTF8.GetString(outUnc));

                // A local rooted path with a dot in a parent folder and no extension on the file name must still retry +.shx.
                string noExtWithDotDir = Path.Combine(outsideDir, "secret");
                byte[] dwgDotDir = DwgWriter.ToDwg(dxf.Replace("ltypeshp.shx", noExtWithDotDir), "AC1032");
                byte[] outDotDir = DwgReader.ToDxf(dwgDotDir, new[] { supportDir });
                Assert.Contains("LEAKED", Encoding.UTF8.GetString(outDotDir));
            }
            finally
            {
                Directory.Delete(outsideDir, true);
                Directory.Delete(supportDir, true);
            }
        }
    }
}
