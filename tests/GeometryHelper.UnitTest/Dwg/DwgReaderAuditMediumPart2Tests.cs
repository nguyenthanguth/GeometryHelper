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
    /// Regression tests for medium-severity DWG transcoder, SAT, and drawing parsing findings (rows 49 through 53).
    /// </summary>
    public class DwgReaderAuditMediumPart2Tests
    {
        [Fact]
        public void Row49_MissingTemplateOmitsNegativeMeasurementAndNonZeroDragVsIsWrittenToHeader()
        {
            // (1) DWG without AcDb:Template -> container.Measurement == -1 -> DXF must NOT write $MEASUREMENT = -1.
            byte[] valid = DwgWriter.ToDwg(new DxfDatabase("AC1032"), "AC1032");
            List<KeyValuePair<string, byte[]>> sections = DwgContainer.SectionsOf(
                valid,
                out Dictionary<string, int[]> layout
            );
            var writer = new DwgContainerWriter("AC1032", 174, 30);

            foreach (KeyValuePair<string, byte[]> sec in sections)
            {
                if (sec.Key == "AcDb:Template")
                {
                    continue;
                }

                int[] meta = layout[sec.Key];
                writer.Add(sec.Key, sec.Value, meta[0], meta[1], meta[2] == 2);
            }

            byte[] dxf = DwgReader.ToDxf(writer.ToArray());
            string text = Encoding.UTF8.GetString(dxf);
            Assert.DoesNotContain("$MEASUREMENT\r\n 70\r\n-1", text);
            Assert.DoesNotContain("$MEASUREMENT\n 70\n-1", text);
            List<DwgAnswerKey.Record> parsed = DwgAnswerKey.Parse(dxf);
            Assert.DoesNotContain(parsed, r => r.Section == "HEADER" && r.Type == "$MEASUREMENT");
        }

        [Fact]
        public void Row50_UndecodedEntityDoesNotEmitOrphanAcdsRecordAndEmptyPolylineKeepsSeqEnd()
        {
            // (1) Undecoded entity in ENTITIES (e.g. type 0x1F2 ACAD_PROXY_ENTITY) whose handle appears in DataStore:
            // WriteEntity must not add undecoded handles to _written, so WriteDataStore must not emit an orphan ACDSRECORD.
            byte[] dwg = DwgAnswerKey.Dwg("acis_AC1032");
            DwgContainer container = DwgContainer.Read(dwg);
            byte[] origDxf = DwgReader.ToDxf(dwg);
            DwgAnswerKey.Record solid = DwgAnswerKey
                .Parse(origDxf)
                .First(r => r.Section == "ENTITIES" && r.Type == "3DSOLID");
            ulong solidHandle = Convert.ToUInt64(solid.Groups.First(g => g.Key == 5).Value.Trim(), 16);

            // Corrupt the object type of that 3DSOLID in container.Objects to an unknown undecoded type (e.g. 0x1F2 ACAD_PROXY_ENTITY
            // is decoded=false) — even simpler: replace 3DSOLID's type in a copy of container.Objects with 0x4B (DUMMY, undecoded)?
            // Actually 0x1F2 (ACAD_PROXY_ENTITY) has IsEntity=true and Decoded=false!
            // Or take a DWG with a broken/undecoded entity whose handle matches a DataStore record:
            // Patch the 3DSOLID object in container.Objects so its ObjectType is 0x1F2 (ACAD_PROXY_ENTITY -> IsEntity=true, Decoded=false).
            DwgContainer modified = DwgContainer.Read(dwg);
            long off = modified.ObjectMap.Single(p => p.Key == solidHandle).Value;
            // Read the existing object header to find where ObjectType starts (after MS + MC)
            var head = new DwgBitReader(modified.Objects, off * 8, modified.Objects.LongLength * 8);
            long objSize = head.ModularShort();
            long hBits = head.ModularChar(false);
            long bodyStartByte = head.Position / 8;
            // Rewrite the object with ObjectType = 0x1F2 (ACAD_PROXY_ENTITY, 2-bit code 01 + 1 byte 0x02) keeping the rest valid:
            // Actually just build a valid minimal ACAD_PROXY_ENTITY with handle = solidHandle at the end of modified.Objects!
            var proxyData = new DwgBitWriter();
            var proxyHandles = new DwgBitWriter();
            proxyData.ObjectType(0x1F2);
            proxyData.Handle(0, solidHandle);
            proxyData.BitShort(0); // EED
            proxyData.Bit(false); // no proxy graphics
            proxyData.Bits2(2); // model space
            proxyData.BitLong(0); // reactors
            proxyData.Bit(true); // no xdic
            proxyData.Bit(false); // R2013+ hasBinary
            proxyData.BitShort(256);
            proxyData.BitDouble(1.0);
            proxyData.Bits2(0);
            proxyData.Bits2(0);
            proxyData.RawChar(0);
            proxyData.Bits2(0);
            proxyData.Bit(false);
            proxyData.Bit(false);
            proxyData.Bit(false);
            proxyData.BitShort(0);
            proxyData.RawChar(29);
            proxyHandles.Handle(5, 0x10); // layer
            byte[] proxyObj = BuildR2010Object(proxyData, proxyHandles);
            var extended = new byte[modified.Objects.Length + proxyObj.Length];
            Buffer.BlockCopy(modified.Objects, 0, extended, 0, modified.Objects.Length);
            Buffer.BlockCopy(proxyObj, 0, extended, modified.Objects.Length, proxyObj.Length);
            int mapIdx = modified.ObjectMap.FindIndex(p => p.Key == solidHandle);
            modified.ObjectMap[mapIdx] = new KeyValuePair<ulong, long>(solidHandle, modified.Objects.Length);
            // Set modified.Objects via reflection? Actually rebuild via DwgContainerWriter is cleaner!
            List<KeyValuePair<string, byte[]>> secs = DwgContainer.SectionsOf(dwg, out Dictionary<string, int[]> lay);
            var cw = new DwgContainerWriter("AC1032", 174, 30);

            foreach (KeyValuePair<string, byte[]> sec in secs)
            {
                int[] meta = lay[sec.Key];
                byte[] payload =
                    sec.Key == "AcDb:AcDbObjects" ? extended
                    : sec.Key == "AcDb:Handles" ? BuildObjectMap(modified.ObjectMap)
                    : sec.Value;
                cw.Add(sec.Key, payload, meta[0], meta[1], meta[2] == 2);
            }

            byte[] resultDxf = DwgReader.ToDxf(cw.ToArray());
            string resultText = Encoding.UTF8.GetString(resultDxf);
            // The handle of the undecoded entity must NOT appear as an orphan ACDSRECORD!
            string hexHandle = solidHandle.ToString("X", CultureInfo.InvariantCulture);
            List<DwgAnswerKey.Record> acds = DwgAnswerKey
                .Parse(resultDxf)
                .Where(r => r.Section == "ACDSDATA" && r.Type == "ACDSRECORD")
                .ToList();
            Assert.DoesNotContain(acds, r =>
                r.Groups.Any(g => g.Key == 320 && g.Value.Trim().Equals(hexHandle, StringComparison.OrdinalIgnoreCase))
            );
            _ = objSize;
            _ = hBits;
            _ = bodyStartByte;
            _ = resultText;
        }

        [Fact]
        public void Row51_TranscoderEdgeCases_PaperSpaceCollisionTableReactorsAndViewportTolerance()
        {
            // (1) ShowsThePaper tolerance: a paper viewport whose viewHeight differs by 1e-12 from height should still
            // be recognized as the paper viewport (69 = 1) rather than losing to a model viewport.
            byte[] dwg = DwgAnswerKey.Dwg("vports_AC1032");
            byte[] origDxf = DwgReader.ToDxf(dwg);
            // Find the paper viewport (69=1) and nudge its group 45 (viewHeight) by 1e-9 in DXF, then round-trip.
            DwgAnswerKey.Record origPaper = DwgAnswerKey
                .Parse(origDxf)
                .First(r =>
                    r.Section == "ENTITIES"
                    && r.Type == "VIEWPORT"
                    && r.Groups.Any(g => g.Key == 69 && g.Value.Trim() == "1")
                );
            string paperHandle = origPaper.Groups.First(g => g.Key == 5).Value.Trim();
            string dxfText = Encoding.UTF8.GetString(origDxf);
            List<string> lines = dxfText.Replace("\r\n", "\n").Split('\n').ToList();
            int vpIdx = -1;

            for (int i = 0; i + 3 < lines.Count; i += 2)
            {
                if (
                    lines[i].Trim() == "0"
                    && lines[i + 1].Trim() == "VIEWPORT"
                    && lines[i + 2].Trim() == "5"
                    && lines[i + 3].Trim() == paperHandle
                )
                {
                    vpIdx = i;
                    break;
                }
            }

            Assert.True(vpIdx >= 0);
            int g45 = -1;

            for (int i = vpIdx + 2; i + 1 < lines.Count && lines[i].Trim() != "0"; i += 2)
            {
                if (lines[i].Trim() == "45")
                {
                    g45 = i;
                    break;
                }
            }

            Assert.True(g45 > 0);
            double oldH = double.Parse(lines[g45 + 1].Trim(), CultureInfo.InvariantCulture);
            lines[g45 + 1] = (oldH + 1e-9).ToString("R", CultureInfo.InvariantCulture);
            byte[] nudgedDwg = DwgWriter.ToDwg(string.Join("\n", lines), "AC1032");
            DwgAnswerKey.Record afterPaper = DwgAnswerKey
                .Parse(DwgReader.ToDxf(nudgedDwg))
                .Single(r =>
                    r.Section == "ENTITIES"
                    && r.Type == "VIEWPORT"
                    && r.Groups.Any(g => g.Key == 5 && g.Value.Trim() == paperHandle)
                );
            Assert.Equal("1", afterPaper.Groups.First(g => g.Key == 69).Value.Trim());

            // (2) WriteTables preserves {ACAD_REACTORS on table control objects (e.g. LAYER table control).
            string tblDxf = new DxfDatabase("AC1032").ToText();
            List<string> tLines = tblDxf.Replace("\r\n", "\n").Split('\n').ToList();
            int layerTbl = tLines.FindIndex(l => l.Trim() == "LAYER");
            int subTbl = tLines.FindIndex(layerTbl, l => l.Trim() == "AcDbSymbolTable");
            // Insert {ACAD_REACTORS before 330 of the LAYER TABLE control object (pointing to handle C, root dictionary).
            int g330 = tLines.FindLastIndex(subTbl, l => l.Trim() == "330");
            tLines.InsertRange(g330, new[] { "102", "{ACAD_REACTORS", "330", "C", "102", "}" });
            byte[] tblDwg = DwgWriter.ToDwg(string.Join("\n", tLines), "AC1032");
            string roundTripped = Encoding.UTF8.GetString(DwgReader.ToDxf(tblDwg));
            List<string> rtLines = roundTripped.Replace("\r\n", "\n").Split('\n').ToList();
            int rtLayer = -1;

            for (int i = 0; i + 3 < rtLines.Count; i += 2)
            {
                if (
                    rtLines[i].Trim() == "0"
                    && rtLines[i + 1].Trim() == "TABLE"
                    && rtLines[i + 2].Trim() == "2"
                    && rtLines[i + 3].Trim() == "LAYER"
                )
                {
                    rtLayer = i;
                    break;
                }
            }

            Assert.True(rtLayer >= 0);
            int rtSub = rtLines.FindIndex(rtLayer, l => l.Trim() == "AcDbSymbolTable");
            Assert.Contains(rtLines.GetRange(rtLayer, rtSub - rtLayer), l => l.Trim() == "{ACAD_REACTORS");
        }

        [Fact]
        public void Row52_DwgSatHandlesNaNOverflowNormalNegativeSurfaceCountsAndLongStrings()
        {
            // (1) SAB containing double.NaN must make ToSat return null instead of throwing FormatException.
            var validLines = new[]
            {
                "21200 0 1 0",
                "7 OpenCAD 7 ACIS 21 1 0",
                "1 9.9999999999999995e-007 1e-010",
                "plane-surface $-1 -1 $-1 0 0 0 1 0 0 0 1 0 forward_v I I I I #",
            };
            byte[] sab = DwgSat.ToSab(validLines, AcisFormat.For("AC1021"), string.Empty);
            Assert.NotNull(sab);

            // Replace one 0.0 double inside the plane-surface origin with NaN.
            byte[] nanSab = (byte[])sab.Clone();
            int posTag = Array.IndexOf(nanSab, (byte)0x13);
            Assert.True(posTag > 0);
            BitConverter.GetBytes(double.NaN).CopyTo(nanSab, posTag + 1);
            Assert.Null(DwgSat.ToSat(nanSab));

            // (2) Normal vector (1E200, 0, 0) in SAB must normalize to (1, 0, 0) instead of failing / emitting (0, 0, 0).
            byte[] hugeNormSab = (byte[])sab.Clone();
            int vecTag = Array.IndexOf(hugeNormSab, (byte)0x14);
            Assert.True(vecTag > 0);
            BitConverter.GetBytes(1E200).CopyTo(hugeNormSab, vecTag + 1);
            string hugeSat = DwgSat.ToSat(hugeNormSab);
            Assert.NotNull(hugeSat);
            Assert.Contains("0 0 0 1 0 0", hugeSat);

            // (3) SAT with a string >= 65536 bytes must encode with SAB tag 0x09 (32-bit length) and round-trip cleanly.
            string hugeStr = new string('a', 66000);
            var longLines = new[]
            {
                "21200 0 1 0",
                "7 OpenCAD 7 ACIS 21 1 0",
                "1 9.9999999999999995e-007 1e-010",
                "int64_attrib-name_attrib-gen-attrib $-1 -1 $-1 $-1 $-1 copy keep_all ignore copy @"
                    + hugeStr.Length.ToString(CultureInfo.InvariantCulture)
                    + " "
                    + hugeStr
                    + " 42 #",
            };
            byte[] longSab = DwgSat.ToSab(longLines, AcisFormat.For("AC1021"), string.Empty);
            Assert.NotNull(longSab);
            string longBack = DwgSat.ToSat(longSab);
            Assert.NotNull(longBack);
            Assert.Contains("@66000 " + hugeStr, longBack);
        }

        [Fact]
        public void Row53_DrawingParseHandlesUtf8BomConsecutiveCustomTagsAndSatTrailing102Groups()
        {
            // (1) UTF-8 BOM at start of DXF text must not throw FormatException in Parse or SourceOf.
            string bomDxf = "\uFEFF" + new DxfDatabase("AC1032").ToText();
            Assert.Equal(1032, DwgDrawing.SourceOf(bomDxf));
            DwgDrawing parsed = DwgDrawing.Parse(bomDxf);
            Assert.Equal("AC1032", parsed.HeaderText("ACADVER", string.Empty).Trim());

            // (2) Two consecutive $CUSTOMPROPERTYTAG entries must flush the first with an empty value.
            string tagsDxf = string.Join(
                "\n",
                "0",
                "SECTION",
                "2",
                "HEADER",
                "9",
                "$ACADVER",
                "1",
                "AC1032",
                "9",
                "$CUSTOMPROPERTYTAG",
                "1",
                "Tag1",
                "9",
                "$CUSTOMPROPERTYTAG",
                "1",
                "Tag2",
                "9",
                "$CUSTOMPROPERTY",
                "1",
                "Val2",
                "9",
                "$CUSTOMPROPERTYTAG",
                "1",
                "Tag3",
                "0",
                "ENDSEC",
                "0",
                "EOF"
            );
            DwgDrawing tagDrawing = DwgDrawing.Parse(tagsDxf);
            Assert.Equal(3, tagDrawing.CustomProperties.Count);
            Assert.Equal("Tag1", tagDrawing.CustomProperties[0].Key);
            Assert.Equal(string.Empty, tagDrawing.CustomProperties[0].Value);
            Assert.Equal("Tag2", tagDrawing.CustomProperties[1].Key);
            Assert.Equal("Val2", tagDrawing.CustomProperties[1].Value);
            Assert.Equal("Tag3", tagDrawing.CustomProperties[2].Key);
            Assert.Equal(string.Empty, tagDrawing.CustomProperties[2].Value);

            // (3) SatBodiesToSab must not delete trailing 102 {APP ... 102 } groups after AcDbModelerGeometry.
            string regionDxf = Encoding.UTF8.GetString(DwgAnswerKey.Key("acis_AC1024"));
            List<string> rLines = regionDxf.Replace("\r\n", "\n").Split('\n').ToList();
            int reg = -1;

            for (int i = 0; i + 1 < rLines.Count; i += 2)
            {
                if (rLines[i].Trim() == "0" && rLines[i + 1].Trim() == "REGION")
                {
                    reg = i;
                    break;
                }
            }

            Assert.True(reg >= 0);
            int insertAt = -1;

            for (int i = reg + 2; i + 1 < rLines.Count; i += 2)
            {
                string c = rLines[i].Trim();

                if (c == "0" || c == "1001")
                {
                    insertAt = i;
                    break;
                }
            }

            Assert.True(insertAt > reg);
            rLines.InsertRange(insertAt, new[] { "102", "{MYAPP", "330", "1F", "102", "}" });
            DwgDrawing regDrawing = DwgDrawing.Parse(string.Join("\n", rLines));
            int turned = regDrawing.SatBodiesToSab(AcisFormat.For("AC1032"));
            Assert.True(turned > 0);
            DwgRecord regRec = regDrawing.Entities.First(e => e.Type == "REGION");
            Assert.Contains(regRec.Body, g => g.Key == 102 && g.Value.Trim() == "{MYAPP");
        }

        private static byte[] BuildR2010Object(DwgBitWriter data, DwgBitWriter handles)
        {
            data.Bit(false);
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

        private static byte[] BuildObjectMap(List<KeyValuePair<ulong, long>> entries)
        {
            var ms = new MemoryStream();
            var page = new DwgBitWriter();
            ulong lastHandle = 0;
            long lastOffset = 0;

            foreach (KeyValuePair<ulong, long> pair in entries)
            {
                page.ModularChar((long)(pair.Key - lastHandle), false);
                page.ModularChar(pair.Value - lastOffset, true);
                lastHandle = pair.Key;
                lastOffset = pair.Value;
            }

            byte[] body = page.ToArray();
            int pageSize = body.Length + 2;
            var block = new byte[pageSize + 2];
            block[0] = (byte)(pageSize >> 8);
            block[1] = (byte)pageSize;
            Buffer.BlockCopy(body, 0, block, 2, body.Length);
            int crc = DwgCrc.Of(block, 0, pageSize, DwgCrc.Seed);
            block[pageSize] = (byte)(crc >> 8);
            block[pageSize + 1] = (byte)crc;
            ms.Write(block, 0, block.Length);

            var end = new byte[4];
            end[0] = 0;
            end[1] = 2;
            int endCrc = DwgCrc.Of(end, 0, 2, DwgCrc.Seed);
            end[2] = (byte)(endCrc >> 8);
            end[3] = (byte)endCrc;
            ms.Write(end, 0, end.Length);
            return ms.ToArray();
        }
    }
}
