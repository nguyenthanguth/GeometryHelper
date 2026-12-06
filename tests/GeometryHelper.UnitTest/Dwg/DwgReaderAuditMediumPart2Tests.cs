using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using GeometryHelper.UnitTest.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// Regression tests for medium-severity DWG transcoder, SAT, and drawing parsing findings (rows 49 through 53).
    /// </summary>
    public class DwgReaderAuditMediumPart2Tests
    {
        [Fact]
        public void Row49Part1_MissingTemplateOmitsNegativeMeasurement()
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
        public void Row49Part2_HeaderWritesNonZeroCepsnid()
        {
            byte[] valid = DwgWriter.ToDwg(new DxfDatabase("AC1032"), "AC1032");
            byte[] patched = RewriteAc1032Header(
                valid,
                new Dictionary<string, object>(StringComparer.Ordinal) { ["CEPSNTYPE"] = 3, ["CPSNID"] = 0x32UL }
            );

            DwgAnswerKey.Record cepsnid = DwgAnswerKey
                .Parse(DwgReader.ToDxf(patched))
                .SingleOrDefault(r => r.Section == "HEADER" && r.Type == "$CEPSNID");
            Assert.NotNull(cepsnid);
            Assert.Equal("32", cepsnid.Groups.Single(g => g.Key == 390).Value.Trim());
        }

        [Fact]
        public void Row49Part3_HeaderWritesNonZeroDragVs()
        {
            byte[] valid = DwgWriter.ToDwg(new DxfDatabase("AC1032"), "AC1032");
            byte[] patched = RewriteAc1032Header(
                valid,
                new Dictionary<string, object>(StringComparer.Ordinal) { ["DRAGVS"] = 0x124UL }
            );

            DwgAnswerKey.Record dragvs = DwgAnswerKey
                .Parse(DwgReader.ToDxf(patched))
                .SingleOrDefault(r => r.Section == "HEADER" && r.Type == "$DRAGVS");
            Assert.NotNull(dragvs);
            Assert.Equal("124", dragvs.Groups.Single(g => g.Key == 349).Value.Trim());
        }

        [Fact]
        public void Row50Part1_UndecodedEntityDoesNotEmitOrphanAcdsRecord()
        {
            // Type 0x2B (OLEFRAME) has IsEntity=true and Decoded=false on both base and this branch.
            // Replacing the 3DSOLID object with 0x2B must NOT add its handle to _written or emit an orphan ACDSRECORD.
            byte[] dwg = DwgAnswerKey.Dwg("acis_AC1032");
            DwgAnswerKey.Record solid = DwgAnswerKey
                .Parse(DwgReader.ToDxf(dwg))
                .First(r => r.Section == "ENTITIES" && r.Type == "3DSOLID");
            ulong solidHandle = Convert.ToUInt64(solid.Groups.First(g => g.Key == 5).Value.Trim(), 16);

            byte[] oleObj = BuildMinimalR2018Entity(0x2B, solidHandle, 2, 0x10);
            byte[] patched = ReplaceObjectsInAc1032(dwg, new Dictionary<ulong, byte[]> { [solidHandle] = oleObj });

            string hexHandle = solidHandle.ToString("X", CultureInfo.InvariantCulture);
            List<DwgAnswerKey.Record> acds = DwgAnswerKey
                .Parse(DwgReader.ToDxf(patched))
                .Where(r => r.Section == "ACDSDATA" && r.Type == "ACDSRECORD")
                .ToList();
            Assert.DoesNotContain(acds, r =>
                r.Groups.Any(g => g.Key == 320 && g.Value.Trim().Equals(hexHandle, StringComparison.OrdinalIgnoreCase))
            );
        }

        [Fact]
        public void Row50Part2_EmptyPolylineStillEmitsSeqEnd()
        {
            // Build an AC1032 DWG with a 2D POLYLINE (which has a SEQEND), then rewrite the POLYLINE object to have
            // 0 owned vertices while keeping its SeqEnd handle. Transcoding must still emit the SEQEND.
            string baseText = new DxfDatabase("AC1032").ToText().Replace("\r\n", "\n");
            DwgAnswerKey.Record modelRec = DwgAnswerKey
                .Parse(Encoding.UTF8.GetBytes(baseText))
                .First(r =>
                    r.Section == "TABLES"
                    && r.Type == "BLOCK_RECORD"
                    && r.Groups.Any(g =>
                        g.Key == 2 && g.Value.Trim().Equals("*Model_Space", StringComparison.OrdinalIgnoreCase)
                    )
                );
            string modelHandle = modelRec.Groups.First(g => g.Key == 5).Value.Trim();

            List<string> lines = baseText.Split('\n').ToList();
            int entSec = lines.FindIndex(l => l.Trim() == "ENTITIES");
            int entEnd = lines.FindIndex(entSec, l => l.Trim() == "ENDSEC") - 1;
            lines.InsertRange(
                entEnd,
                new[]
                {
                    "0",
                    "POLYLINE",
                    "5",
                    "500",
                    "330",
                    modelHandle,
                    "100",
                    "AcDbEntity",
                    "8",
                    "0",
                    "100",
                    "AcDb2dPolyline",
                    "66",
                    "1",
                    "10",
                    "0.0",
                    "20",
                    "0.0",
                    "30",
                    "0.0",
                    "0",
                    "VERTEX",
                    "5",
                    "501",
                    "330",
                    "500",
                    "100",
                    "AcDbEntity",
                    "8",
                    "0",
                    "100",
                    "AcDbVertex",
                    "100",
                    "AcDb2dVertex",
                    "10",
                    "0.0",
                    "20",
                    "0.0",
                    "30",
                    "0.0",
                    "0",
                    "SEQEND",
                    "5",
                    "502",
                    "330",
                    "500",
                    "100",
                    "AcDbEntity",
                    "8",
                    "0",
                }
            );
            string dxfWithPline = string.Join("\n", lines);

            byte[] dwg = DwgWriter.ToDwg(dxfWithPline, "AC1032");
            List<DwgAnswerKey.Record> origEntities = DwgAnswerKey
                .Parse(DwgReader.ToDxf(dwg))
                .Where(r => r.Section == "ENTITIES")
                .ToList();
            DwgAnswerKey.Record pline = origEntities.Single(r => r.Type == "POLYLINE");
            DwgAnswerKey.Record seqend = origEntities.Single(r => r.Type == "SEQEND");
            ulong plineHandle = Convert.ToUInt64(pline.Groups.First(g => g.Key == 5).Value.Trim(), 16);
            ulong seqEndHandle = Convert.ToUInt64(seqend.Groups.First(g => g.Key == 5).Value.Trim(), 16);

            // Rewrite the POLYLINE (0x0F) with 0 owned vertices and SeqEnd = seqEndHandle.
            var data = new DwgBitWriter();
            var handles = new DwgBitWriter();
            WriteR2018EntityHeader(data, handles, 0x0F, plineHandle, 2, 0x10);
            data.BitShort(0); // flags
            data.BitShort(0); // curve
            data.BitDouble(0.0); // start width
            data.BitDouble(0.0); // end width
            data.BitThickness(0.0);
            data.BitDouble(0.0); // elevation
            data.BitExtrusion(new[] { 0.0, 0.0, 1.0 });
            data.BitLong(0); // 0 owned vertices!
            handles.Handle(5, seqEndHandle); // SeqEnd handle
            byte[] emptyPline = BuildR2010Object(data, handles);

            byte[] patched = ReplaceObjectsInAc1032(dwg, new Dictionary<ulong, byte[]> { [plineHandle] = emptyPline });
            List<DwgAnswerKey.Record> entities = DwgAnswerKey
                .Parse(DwgReader.ToDxf(patched))
                .Where(r => r.Section == "ENTITIES")
                .ToList();

            Assert.Contains(entities, r => r.Type == "POLYLINE");
            Assert.Contains(entities, r =>
                r.Type == "SEQEND"
                && r.Groups.Any(g =>
                    g.Key == 5
                    && g.Value.Trim()
                        .Equals(
                            seqEndHandle.ToString("X", CultureInfo.InvariantCulture),
                            StringComparison.OrdinalIgnoreCase
                        )
                )
            );
        }

        [Fact]
        public void Row50Part3_BlockWithUndecodedBeginEntityIsSkippedWhole()
        {
            // Build an AC1032 DWG with a custom block containing a LINE, then replace the block's BLOCK entity (0x04)
            // with type 0x2B (OLEFRAME: IsEntity=true, Decoded=false). WriteBlocks must skip the whole block so neither
            // its owned LINE nor an orphan ENDBLK is emitted into BLOCKS.
            var db = new DxfDatabase("AC1032");
            var blockRec = new DxfBlockTableRecord { Name = "UndecodedBlock", Origin = new GeoPoint3(0, 0, 0) };
            db.BlockTable.Add(blockRec);
            blockRec.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));
            byte[] dwg = DwgWriter.ToDwg(db, "AC1032");

            List<DwgAnswerKey.Record> origBlocks = DwgAnswerKey
                .Parse(DwgReader.ToDxf(dwg))
                .Where(r => r.Section == "BLOCKS")
                .ToList();
            int beginIdx = origBlocks.FindIndex(r =>
                r.Type == "BLOCK" && r.Groups.Any(g => g.Key == 2 && g.Value.Trim() == "UndecodedBlock")
            );
            Assert.True(beginIdx >= 0);
            DwgAnswerKey.Record beginRec = origBlocks[beginIdx];
            DwgAnswerKey.Record endRec = origBlocks.Skip(beginIdx + 1).First(r => r.Type == "ENDBLK");
            ulong beginHandle = Convert.ToUInt64(beginRec.Groups.First(g => g.Key == 5).Value.Trim(), 16);
            ulong ownerHandle = Convert.ToUInt64(beginRec.Groups.First(g => g.Key == 330).Value.Trim(), 16);
            string endHandleHex = endRec.Groups.First(g => g.Key == 5).Value.Trim();

            byte[] undecodedBegin = BuildMinimalR2018Entity(0x2B, beginHandle, 0, 0x10, ownerHandle);
            byte[] patched = ReplaceObjectsInAc1032(
                dwg,
                new Dictionary<ulong, byte[]> { [beginHandle] = undecodedBegin }
            );

            List<DwgAnswerKey.Record> blocks = DwgAnswerKey
                .Parse(DwgReader.ToDxf(patched))
                .Where(r => r.Section == "BLOCKS")
                .ToList();
            Assert.DoesNotContain(blocks, r =>
                r.Type == "ENDBLK"
                && r.Groups.Any(g =>
                    g.Key == 5 && g.Value.Trim().Equals(endHandleHex, StringComparison.OrdinalIgnoreCase)
                )
            );
            Assert.Equal(blocks.Count(r => r.Type == "BLOCK"), blocks.Count(r => r.Type == "ENDBLK"));
        }

        [Fact]
        public void Row51Part3_ShowsThePaperUsesCoordinateTolerance()
        {
            // ShowsThePaper tolerance: swap group 69 between the paper viewport and a model viewport on the same
            // layout (so the writer lists the model viewport FIRST in LAYOUT.Viewports and the paper viewport SECOND),
            // and nudge the paper viewport's group 45 (viewHeight) by 1e-9. With Tolerance.EqualPoint,
            // PutThePaperFirst still recognizes the paper viewport and moves it back to 69 = 1; with exact == on base,
            // it fails to match and stays at 69 = 2.
            byte[] dwg = DwgAnswerKey.Dwg("vports_AC1032");
            byte[] origDxf = DwgReader.ToDxf(dwg);
            List<DwgAnswerKey.Record> origVps = DwgAnswerKey
                .Parse(origDxf)
                .Where(r => r.Section == "ENTITIES" && r.Type == "VIEWPORT")
                .ToList();
            DwgAnswerKey.Record origPaper = origVps.First(r => r.Groups.Any(g => g.Key == 69 && g.Value.Trim() == "1"));
            string paperOwner = origPaper.Groups.First(g => g.Key == 330).Value.Trim();
            DwgAnswerKey.Record origModel = origVps.First(r =>
                r.Groups.Any(g => g.Key == 330 && g.Value.Trim() == paperOwner)
                && r.Groups.Any(g => g.Key == 69 && g.Value.Trim() != "1")
            );
            string paperHandle = origPaper.Groups.First(g => g.Key == 5).Value.Trim();
            string modelHandle = origModel.Groups.First(g => g.Key == 5).Value.Trim();
            string modelId = origModel.Groups.First(g => g.Key == 69).Value.Trim();

            string dxfText = Encoding.UTF8.GetString(origDxf);
            List<string> lines = dxfText.Replace("\r\n", "\n").Split('\n').ToList();

            // Set model viewport's group 69 -> 1, and paper viewport's group 69 -> modelId + nudge group 45 by 1e-9.
            int modelStart = FindDxfRecordStart(lines, "VIEWPORT", modelHandle);
            int modelEnd = FindDxfRecordEnd(lines, "VIEWPORT", modelHandle);

            for (int i = modelStart + 2; i < modelEnd; i += 2)
            {
                if (lines[i].Trim() == "69")
                {
                    lines[i + 1] = "1";
                }
            }

            int paperStart = FindDxfRecordStart(lines, "VIEWPORT", paperHandle);
            int paperEnd = FindDxfRecordEnd(lines, "VIEWPORT", paperHandle);

            for (int i = paperStart + 2; i < paperEnd; i += 2)
            {
                if (lines[i].Trim() == "69")
                {
                    lines[i + 1] = modelId;
                }
                else if (lines[i].Trim() == "45")
                {
                    double oldH = double.Parse(lines[i + 1].Trim(), CultureInfo.InvariantCulture);
                    lines[i + 1] = (oldH + 1e-9).ToString("R", CultureInfo.InvariantCulture);
                }
            }

            byte[] nudgedDwg = DwgWriter.ToDwg(string.Join("\n", lines), "AC1032");
            DwgAnswerKey.Record afterPaper = DwgAnswerKey
                .Parse(DwgReader.ToDxf(nudgedDwg))
                .Single(r =>
                    r.Section == "ENTITIES"
                    && r.Type == "VIEWPORT"
                    && r.Groups.Any(g => g.Key == 5 && g.Value.Trim() == paperHandle)
                );
            Assert.Equal("1", afterPaper.Groups.First(g => g.Key == 69).Value.Trim());
        }

        [Fact]
        public void Row51Part5_WriteTablesPreservesReactorsOnTableControlObjects()
        {
            // WriteTables preserves {ACAD_REACTORS on table control objects (e.g. LAYER table control).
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
        public void Row51Part1_CorruptHandseedDoesNotCollideWithExistingHandles()
        {
            // Corrupt $HANDSEED (set to 0x10, an already-used handle) on tcustom_AC1032 whose TABLESTYLE has an
            // empty XDictionary so AddCellStyleMaps allocates a CELLSTYLEMAP handle via NextFreeHandle.
            // NextFreeHandle must skip occupied handles instead of colliding with 0x10.
            byte[] dwg = DwgAnswerKey.Dwg("tcustom_AC1032");
            byte[] srcDxfBytes = DwgReader.ToDxf(dwg);
            List<DwgAnswerKey.Record> srcRecords = DwgAnswerKey.Parse(srcDxfBytes);
            DwgAnswerKey.Record xdicRec = srcRecords.First(r =>
                r.Section == "OBJECTS"
                && r.Type == "DICTIONARY"
                && r.Groups.Any(g => g.Key == 3 && g.Value.Trim() == "ACAD_ROUNDTRIP_2008_TABLESTYLE_CELLSTYLEMAP")
            );
            ulong xdicHandle = Convert.ToUInt64(xdicRec.Groups.First(g => g.Key == 5).Value.Trim(), 16);
            ulong style1HandleVal = Convert.ToUInt64(xdicRec.Groups.First(g => g.Key == 330).Value.Trim(), 16);

            DwgContainer origContainer = DwgContainer.Read(dwg);
            byte[] partADwg = origContainer.ObjectMap.Any(p => p.Key == xdicHandle)
                ? ReplaceObjectsInAc1032(
                    dwg,
                    new Dictionary<ulong, byte[]>
                    {
                        [xdicHandle] = BuildEmptyR2018Dictionary(xdicHandle, style1HandleVal),
                    }
                )
                : dwg;
            byte[] corruptSeed = RewriteAc1032Header(
                partADwg,
                new Dictionary<string, object>(StringComparer.Ordinal) { ["HANDSEED"] = 0x10UL }
            );
            List<DwgAnswerKey.Record> partARecords = DwgAnswerKey.Parse(DwgReader.ToDxf(corruptSeed));
            List<string> partAHandles = partARecords
                .Where(r => r.Section != "HEADER" && r.Section != "CLASSES" && r.Section != "ACDSDATA")
                .Select(r => r.Groups.FirstOrDefault(g => g.Key == 5 || g.Key == 105).Value?.Trim())
                .Where(h => !string.IsNullOrEmpty(h))
                .ToList();
            Assert.Contains(partARecords, r => r.Section == "OBJECTS" && r.Type == "CELLSTYLEMAP");
            Assert.Equal(new HashSet<string>(partAHandles, StringComparer.OrdinalIgnoreCase).Count, partAHandles.Count);
        }

        [Fact]
        public void Row51Part1_TakePlaceOfMapRegistersHandleBeforeLaterNextFreeHandle()
        {
            // Nit 8: style 1 has an XDictionary naming missing CELLSTYLEMAP handle 0x7F01 (kept in DWG via XRECORD
            // 7F01 then stripped from ObjectMap) right at corrupt $HANDSEED = 0x7F01, while style 2 allocates via
            // NextFreeHandle; immediate _byHandle registration prevents style 2 from colliding with 0x7F01.
            byte[] dwg = DwgAnswerKey.Dwg("tcustom_AC1032");
            byte[] srcDxfBytes = DwgReader.ToDxf(dwg);
            List<DwgAnswerKey.Record> srcRecords = DwgAnswerKey.Parse(srcDxfBytes);
            DwgAnswerKey.Record xdicRec = srcRecords.First(r =>
                r.Section == "OBJECTS"
                && r.Type == "DICTIONARY"
                && r.Groups.Any(g => g.Key == 3 && g.Value.Trim() == "ACAD_ROUNDTRIP_2008_TABLESTYLE_CELLSTYLEMAP")
            );
            int mapKeyGroupIdx = xdicRec.Groups.FindIndex(g =>
                g.Key == 3 && g.Value.Trim() == "ACAD_ROUNDTRIP_2008_TABLESTYLE_CELLSTYLEMAP"
            );
            string origMapHandle = xdicRec.Groups[mapKeyGroupIdx + 1].Value.Trim();
            string style1Handle = xdicRec.Groups.First(g => g.Key == 330).Value.Trim();
            string xdic1Handle = xdicRec.Groups.First(g => g.Key == 5).Value.Trim();

            string srcDxf = Encoding.UTF8.GetString(srcDxfBytes);
            List<string> lines = srcDxf.Replace("\r\n", "\n").Split('\n').ToList();
            List<string> style1 = ExtractDxfRecord(lines, "TABLESTYLE", style1Handle);
            List<string> map1 = ExtractDxfRecord(lines, "CELLSTYLEMAP", origMapHandle);
            List<string> xdic1 = ExtractDxfRecord(lines, "DICTIONARY", xdic1Handle);

            // Keep origMapHandle in style1's XDictionary so DwgObjectWriter writes style1's custom cell styles, AND
            // add 7F01 (an XRECORD) so DwgObjectWriter retains style1's XDictionary with ACAD_ROUNDTRIP... -> 7F01.
            int mapKey = lines.FindIndex(l => l.Trim() == "ACAD_ROUNDTRIP_2008_TABLESTYLE_CELLSTYLEMAP");
            Assert.True(mapKey > 0);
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

            var style2 = new List<string>(style1);
            ReplaceGroupValue(style2, "5", "7E10");
            ReplaceGroupValue(style2, "360", "7E11");

            var xdic2 = new List<string>(xdic1);
            ReplaceGroupValue(xdic2, "5", "7E11");
            ReplaceGroupValue(xdic2, "330", "7E10");
            ReplaceGroupValue(xdic2, "360", "7E12");

            var map2 = new List<string>(map1);
            ReplaceGroupValue(map2, "5", "7E12");
            ReplaceGroupValue(map2, "330", "7E11");

            int tsDict = lines.FindIndex(l => l.Trim() == "ACAD_TABLESTYLE");
            Assert.True(tsDict > 0);
            string tsDictHandle = lines[tsDict + 2].Trim();
            int tsDictEnd = FindDxfRecordEnd(lines, "DICTIONARY", tsDictHandle);
            lines.InsertRange(tsDictEnd, new[] { "3", "SecondCustom", "350", "7E10" });
            int eof = lines.FindLastIndex(l => l.Trim() == "ENDSEC") - 1;
            lines.InsertRange(
                eof,
                new[] { "0", "XRECORD", "5", "7F01", "330", xdic1Handle, "100", "AcDbXrecord", "280", "1" }
                    .Concat(style2)
                    .Concat(xdic2)
                    .Concat(map2)
            );
            byte[] twoStylesDwg = DwgWriter.ToDwg(string.Join("\n", lines), "AC1032");

            // Strip 0x7F01 from AcDb:Handles so style1 hits TakePlaceOfMap(held == null) claiming 0x7F01, and set
            // HANDSEED = 0x7F01 so style2's NextFreeHandle starts right on 0x7F01!
            DwgContainer c2 = DwgContainer.Read(twoStylesDwg);
            Assert.Equal(1, c2.ObjectMap.RemoveAll(p => p.Key == 0x7F01UL));
            byte[] withPrunedMap = ReplaceSectionInAc1032(twoStylesDwg, "AcDb:Handles", BuildObjectMap(c2.ObjectMap));
            byte[] nit8Dwg = RewriteAc1032Header(
                withPrunedMap,
                new Dictionary<string, object>(StringComparer.Ordinal) { ["HANDSEED"] = 0x7F01UL }
            );

            List<DwgAnswerKey.Record> nit8Records = DwgAnswerKey.Parse(DwgReader.ToDxf(nit8Dwg));
            List<string> nit8Handles = nit8Records
                .Where(r => r.Section == "OBJECTS")
                .Select(r => r.Groups.FirstOrDefault(g => g.Key == 5).Value?.Trim())
                .Where(h => !string.IsNullOrEmpty(h))
                .ToList();
            Assert.Equal(2, nit8Records.Count(r => r.Section == "OBJECTS" && r.Type == "CELLSTYLEMAP"));
            Assert.Equal(new HashSet<string>(nit8Handles, StringComparer.OrdinalIgnoreCase).Count, nit8Handles.Count);
        }

        [Fact]
        public void Row51Part2_PaperSpaceAndAnonymousBlockNameCollisionsAvoidExistingNames()
        {
            // Build an AC1032 DWG that already has blocks named *Paper_Space0 (literal in DWG) and *D1, plus an inactive
            // *Paper_Space and an anonymous *D block (flags=1). NumberPaperSpaces must avoid colliding with *Paper_Space0 and *D1.
            var db = new DxfDatabase("AC1032");
            db.BlockTable.Add(new DxfBlockTableRecord { Name = "EXIST_PS_0000", Origin = new GeoPoint3(0, 0, 0) });
            db.BlockTable.Add(new DxfBlockTableRecord { Name = "EXIST_D1", Origin = new GeoPoint3(0, 0, 0) });
            db.BlockTable.Add(new DxfBlockTableRecord { Name = "TEMP_PS", Origin = new GeoPoint3(0, 0, 0) });
            db.BlockTable.Add(new DxfBlockTableRecord { Name = "TEMP_ANON", Origin = new GeoPoint3(0, 0, 0) });
            byte[] baseDwg = DwgWriter.ToDwg(db, "AC1032");
            string dxfText = Encoding.UTF8.GetString(DwgReader.ToDxf(baseDwg)).Replace("\r\n", "\n");

            List<string> lines = dxfText.Split('\n').ToList();

            for (int i = 0; i + 1 < lines.Count; i += 2)
            {
                string code = lines[i].Trim();

                if (code == "2" || code == "3")
                {
                    string val = lines[i + 1].Trim();

                    if (val == "EXIST_D1")
                    {
                        lines[i + 1] = "*D1";
                    }
                    else if (val == "TEMP_PS")
                    {
                        // StoredBlockName maps "*Paper_Space9" -> "*Paper_Space" in DWG without colliding in DwgDrawing's name table.
                        lines[i + 1] = "*Paper_Space9";
                    }
                    else if (val == "TEMP_ANON")
                    {
                        lines[i + 1] = "*D";
                    }
                }
            }

            // Set group 70 = 1 (anonymous flag) on the *D BLOCK entity in BLOCKS.
            for (int i = 0; i + 1 < lines.Count; i += 2)
            {
                if (lines[i].Trim() == "0" && lines[i + 1].Trim() == "BLOCK")
                {
                    int end = i + 2;

                    while (end + 1 < lines.Count && lines[end].Trim() != "0")
                    {
                        end += 2;
                    }

                    bool isAnonD = false;

                    for (int j = i + 2; j < end; j += 2)
                    {
                        if (lines[j].Trim() == "2" && lines[j + 1].Trim() == "*D")
                        {
                            isAnonD = true;
                        }
                    }

                    if (isAnonD)
                    {
                        for (int j = i + 2; j < end; j += 2)
                        {
                            if (lines[j].Trim() == "70")
                            {
                                lines[j + 1] = "1";
                            }
                        }
                    }
                }
            }

            byte[] dwg = DwgWriter.ToDwg(string.Join("\n", lines), "AC1032");

            // Patch literal UTF-16 "EXIST_PS_0000" -> "*Paper_Space0" inside the DWG's objects and fix each patched object's CRC.
            dwg = PatchAc1032ObjectUtf16(dwg, "EXIST_PS_0000", "*Paper_Space0");

            List<string> blockNames = DwgAnswerKey
                .Parse(DwgReader.ToDxf(dwg))
                .Where(r => r.Section == "TABLES" && r.Type == "BLOCK_RECORD")
                .Select(r => r.Groups.First(g => g.Key == 2).Value.Trim())
                .ToList();

            Assert.Equal(new HashSet<string>(blockNames, StringComparer.OrdinalIgnoreCase).Count, blockNames.Count);
            Assert.Contains("*Paper_Space0", blockNames);
            Assert.Contains("*Paper_Space1", blockNames);
            Assert.Contains("*D1", blockNames);
            Assert.Contains("*D2", blockNames);
        }

        [Fact]
        public void Row51Part4_WriteChainEmptyR2000BlockDoesNotResurrectUnlinkedEntities()
        {
            // In AC1015 (R2000), *Paper_Space is empty (First == 0 && Last == 0). Add an unlinked LINE (EntityMode == 1,
            // paper space) to the file's objects & object map without linking it to *Paper_Space.
            // WriteChain must return early when first == 0 && last == 0 rather than resurrecting unlinked entities.
            byte[] r15 = DwgWriter.ToDwg(new DxfDatabase("AC1015"), "AC1015");
            DwgContainer container = DwgContainer.Read(r15);
            ulong orphanHandle = 0x500;
            byte[] orphanLine = BuildR2000Line(orphanHandle, 1, 0x10);

            // Append orphanLine to the end of r15 and append (orphanHandle -> offset) to the R15 object map section (section 2).
            long orphanOffset = r15.Length;
            List<KeyValuePair<ulong, long>> newMap = new List<KeyValuePair<ulong, long>>(container.ObjectMap)
            {
                new KeyValuePair<ulong, long>(orphanHandle, orphanOffset),
            };
            newMap.Sort((a, b) => a.Key.CompareTo(b.Key));
            byte[] mapBytes = BuildObjectMap(newMap);

            var ms = new MemoryStream();
            ms.Write(r15, 0, r15.Length);
            ms.Write(orphanLine, 0, orphanLine.Length);
            long newMapOffset = ms.Length;
            ms.Write(mapBytes, 0, mapBytes.Length);
            byte[] patched = ms.ToArray();

            // Update section 2 (ObjectMap) locator in the R15 header (at 0x15 + 4 + i*9) and recompute header CRC.
            int count = BitConverter.ToInt32(patched, 0x15);

            for (int i = 0; i < count; i++)
            {
                int at = 0x19 + (i * 9);

                if (patched[at] == 2)
                {
                    BitConverter.GetBytes((int)newMapOffset).CopyTo(patched, at + 1);
                    BitConverter.GetBytes(mapBytes.Length).CopyTo(patched, at + 5);
                    break;
                }
            }

            int crcAt = 0x19 + (count * 9);
            int[] masks = { 0, 0, 0, 0xA598, 0x8101, 0x3CC4, 0x8461 };
            int crc = DwgCrc.Of(patched, 0, crcAt, 0) ^ (count < masks.Length ? masks[count] : 0);
            patched[crcAt] = (byte)crc;
            patched[crcAt + 1] = (byte)(crc >> 8);

            List<DwgAnswerKey.Record> entities = DwgAnswerKey
                .Parse(DwgReader.ToDxf(patched))
                .Where(r => r.Section == "ENTITIES")
                .ToList();
            Assert.DoesNotContain(entities, r =>
                r.Type == "LINE"
                && r.Groups.Any(g => g.Key == 5 && g.Value.Trim().Equals("500", StringComparison.OrdinalIgnoreCase))
            );
        }

        [Fact]
        public void Row51Part6_PreR2007ShapeFileNameDecodesWithDrawingCodePage()
        {
            string folder = Path.Combine(Path.GetTempPath(), "gh-row51-cyr-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);

            try
            {
                File.WriteAllBytes(
                    Path.Combine(folder, "\u0448\u0440\u0438\u0444\u0442.shx"),
                    DwgShapeTests.ShapeFile(new KeyValuePair<int, string>(130, "CYR1"))
                );

                // Pre-R2007 (AC1018, ANSI_1251) Cyrillic shape file name without .shx extension.
                byte[] shapesR18 = DwgAnswerKey.Dwg("shapes_AC1018");
                string r18Dxf = Encoding
                    .GetEncoding(1252)
                    .GetString(DwgReader.ToDxf(shapesR18))
                    .Replace("ANSI_1252", "ANSI_1251")
                    .Replace("ltypeshp.shx", "\u0448\u0440\u0438\u0444\u0442");
                byte[] r18Dwg = DwgWriter.ToDwg(r18Dxf, "AC1018");
                List<DwgAnswerKey.Record> r18Shapes = DwgAnswerKey
                    .Parse(DwgReader.ToDxf(r18Dwg, new[] { folder }))
                    .Where(r => r.Section == "ENTITIES" && r.Type == "SHAPE")
                    .ToList();
                Assert.Contains(r18Shapes, r => r.Groups.Any(g => g.Key == 2 && g.Value.Trim() == "CYR1"));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Fact]
        public void Row51Part6_RootedShapeFilePathRetriesWithShxExtension()
        {
            string folder = Path.Combine(Path.GetTempPath(), "gh-row51-rooted-" + Guid.NewGuid().ToString("N"));
            string emptyFolder = Path.Combine(Path.GetTempPath(), "gh-row51-empty-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            Directory.CreateDirectory(emptyFolder);

            try
            {
                File.WriteAllBytes(
                    Path.Combine(folder, "rootedshapes.shx"),
                    DwgShapeTests.ShapeFile(new KeyValuePair<int, string>(130, "ROOT1"))
                );

                // Rooted path without .shx extension must retry named + ".shx" even when support folder is empty.
                byte[] shapesR32 = DwgAnswerKey.Dwg("shapes_AC1032");
                string rootedNoExt = Path.Combine(folder, "rootedshapes");
                string r32RootedDxf = Encoding
                    .UTF8.GetString(DwgReader.ToDxf(shapesR32))
                    .Replace("ltypeshp.shx", rootedNoExt);
                byte[] r32RootedDwg = DwgWriter.ToDwg(r32RootedDxf, "AC1032");
                List<DwgAnswerKey.Record> rootedShapes = DwgAnswerKey
                    .Parse(DwgReader.ToDxf(r32RootedDwg, new[] { emptyFolder }))
                    .Where(r => r.Section == "ENTITIES" && r.Type == "SHAPE")
                    .ToList();
                Assert.Contains(rootedShapes, r => r.Groups.Any(g => g.Key == 2 && g.Value.Trim() == "ROOT1"));
            }
            finally
            {
                Directory.Delete(folder, true);
                Directory.Delete(emptyFolder, true);
            }
        }

        [Fact]
        public void Row51Part7_LeaveOutIncompleteGraphsRemovesDanglingDictionaryEntries()
        {
            // Build a dynamic block with an ACAD_EVALUATION_GRAPH owned by an extension DICTIONARY entry
            // (ACAD_ENHANCEDBLOCK -> graphHandle), then remove one of the graph's 360-referenced parameter objects
            // from AcDb:Handles so LeaveOutIncompleteGraphs drops the graph. The DICTIONARY must drop its dangling entry.
            DxfDatabase db = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            var block = new DxfBlockTableRecord { Name = "GH_DROP_GRAPH", Origin = new GeoPoint3(0, 0, 0) };
            db.BlockTable.Add(block);
            var edge = new DxfLine(new GeoPoint3(100, 0, 0), new GeoPoint3(100, 50, 0));
            block.AppendEntity(edge);
            DxfBlockLinearParameter width = block.AddLinearParameter(
                "Width",
                string.Empty,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                -20,
                DxfBlockParameterValueSet.Increments(50, 300, 10)
            );
            block.AddStretchAction(width, new GeoPoint2(90, -10), new GeoPoint2(110, 60), new DxfEntity[] { edge });
            byte[] dwg = DwgWriter.ToDwg(db, "AC1032");

            List<DwgAnswerKey.Record> origObjects = DwgAnswerKey
                .Parse(DwgReader.ToDxf(dwg))
                .Where(r => r.Section == "OBJECTS")
                .ToList();
            DwgAnswerKey.Record graph = origObjects.First(r => r.Type == "ACAD_EVALUATION_GRAPH");
            string graphHandleHex = graph.Groups.First(g => g.Key == 5).Value.Trim();
            ulong nodeHandle = Convert.ToUInt64(graph.Groups.First(g => g.Key == 360).Value.Trim(), 16);

            // Drop one node referenced by the graph's 360 group from AcDb:Handles.
            DwgContainer container = DwgContainer.Read(dwg);
            List<KeyValuePair<ulong, long>> prunedMap = container.ObjectMap.Where(p => p.Key != nodeHandle).ToList();
            byte[] brokenDwg = ReplaceSectionInAc1032(dwg, "AcDb:Handles", BuildObjectMap(prunedMap));

            List<DwgAnswerKey.Record> outObjects = DwgAnswerKey
                .Parse(DwgReader.ToDxf(brokenDwg))
                .Where(r => r.Section == "OBJECTS")
                .ToList();

            Assert.DoesNotContain(outObjects, r => r.Type == "ACAD_EVALUATION_GRAPH");
            Assert.DoesNotContain(outObjects.Where(r => r.Type == "DICTIONARY"), d =>
                d.Groups.Any(g =>
                    (g.Key == 350 || g.Key == 360)
                    && g.Value.Trim().Equals(graphHandleHex, StringComparison.OrdinalIgnoreCase)
                )
            );
        }

        [Fact]
        public void Row52Part1_DwgSatReturnsNullOnNaNInSab()
        {
            // SAB containing double.NaN must make ToSat return null instead of throwing FormatException.
            var validLines = new[]
            {
                "21200 0 1 0",
                "7 OpenCAD 7 ACIS 21 1 0",
                "1 9.9999999999999995e-007 1e-010",
                "plane-surface $-1 -1 $-1 0 0 0 1 0 0 0 1 0 forward_v I I I I #",
            };
            byte[] sab = DwgSat.ToSab(validLines, AcisFormat.For("AC1021"), string.Empty);
            Assert.NotNull(sab);

            byte[] nanSab = (byte[])sab.Clone();
            int posTag = Array.IndexOf(nanSab, (byte)0x13);
            Assert.True(posTag > 0);
            BitConverter.GetBytes(double.NaN).CopyTo(nanSab, posTag + 1);
            Assert.Null(DwgSat.ToSat(nanSab));
        }

        [Fact]
        public void Row52Part2_DwgSatNormalizesOverflowingUnitNormal()
        {
            // Normal vector (1E200, 0, 0) in SAB must normalize to (1, 0, 0) instead of failing / emitting (0, 0, 0).
            var validLines = new[]
            {
                "21200 0 1 0",
                "7 OpenCAD 7 ACIS 21 1 0",
                "1 9.9999999999999995e-007 1e-010",
                "plane-surface $-1 -1 $-1 0 0 0 1 0 0 0 1 0 forward_v I I I I #",
            };
            byte[] sab = DwgSat.ToSab(validLines, AcisFormat.For("AC1021"), string.Empty);
            Assert.NotNull(sab);

            byte[] hugeNormSab = (byte[])sab.Clone();
            int vecTag = Array.IndexOf(hugeNormSab, (byte)0x14);
            Assert.True(vecTag > 0);
            BitConverter.GetBytes(1E200).CopyTo(hugeNormSab, vecTag + 1);
            string hugeSat = DwgSat.ToSat(hugeNormSab);
            Assert.NotNull(hugeSat);
            Assert.Contains("0 0 0 1 0 0", hugeSat);
        }

        [Fact]
        public void Row52Part3_DwgSatEncodesLongStringsWithTag09()
        {
            // SAT with a string >= 65536 bytes must encode with SAB tag 0x09 (32-bit length) and round-trip cleanly.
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
        public void Row53Part1_DrawingParseSkipsUtf8Bom()
        {
            // UTF-8 BOM at start of DXF text must not throw FormatException in Parse or SourceOf.
            string bomDxf = "\uFEFF" + new DxfDatabase("AC1032").ToText();
            Assert.Equal(1032, DwgDrawing.SourceOf(bomDxf));
            DwgDrawing parsed = DwgDrawing.Parse(bomDxf);
            Assert.Equal("AC1032", parsed.HeaderText("ACADVER", string.Empty).Trim());
        }

        [Fact]
        public void Row53Part2_DrawingParseFlushesConsecutiveCustomPropertyTags()
        {
            // Two consecutive $CUSTOMPROPERTYTAG entries must flush the first with an empty value.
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
        }

        [Fact]
        public void Row53Part3_SatBodiesToSabPreservesTrailing102Groups()
        {
            // SatBodiesToSab must not delete trailing 102 {APP ... 102 } groups after AcDbModelerGeometry.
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

        private static readonly byte[] HeaderStartSentinel =
        {
            0xCF,
            0x7B,
            0x1F,
            0x23,
            0xFD,
            0xDE,
            0x38,
            0xA9,
            0x5F,
            0x7C,
            0x68,
            0xB8,
            0x4E,
            0x6D,
            0x33,
            0x5F,
        };

        private static byte[] RewriteAc1032Header(byte[] dwg, Dictionary<string, object> overrides)
        {
            DwgContainer container = DwgContainer.Read(dwg);
            DwgHeaderVariables hdr = DwgHeaderVariables.Read(container);
            var data = new DwgBitWriter();
            var strings = new DwgBitWriter();
            var handles = new DwgBitWriter();
            var ints = new Dictionary<string, int>(StringComparer.Ordinal);

            foreach (string item in DwgHeaderVariables.Layout.Split(';'))
            {
                string entry = item;
                string guard = entry.Substring(0, entry.IndexOf(' '));

                if (guard[0] == '-' || guard[guard.Length - 1] == '+')
                {
                    entry = entry.Substring(guard.Length + 1);
                    bool from = guard[guard.Length - 1] == '+';
                    int bound = int.Parse(
                        from ? guard.Substring(0, guard.Length - 1) : guard.Substring(1),
                        CultureInfo.InvariantCulture
                    );

                    if (from ? 1032 < bound : 1032 >= bound)
                    {
                        continue;
                    }
                }

                int split = entry.IndexOf(' ');
                string code = entry.Substring(0, split);
                string name = entry.Substring(split + 1);
                int condition = code.IndexOf('?');

                if (condition > 0)
                {
                    string[] parts = code.Substring(condition + 1).Split('=');
                    code = code.Substring(0, condition);

                    if (
                        !ints.TryGetValue(parts[0], out int given)
                        || given != int.Parse(parts[1], CultureInfo.InvariantCulture)
                    )
                    {
                        continue;
                    }
                }

                object val = overrides.TryGetValue(name, out object over) ? over : hdr.Get(name);

                switch (code)
                {
                    case "B":
                        data.Bit(val is int b && b != 0);
                        break;
                    case "BS":
                    {
                        int v = val is int s ? s : 0;
                        ints[name] = v;
                        data.BitShort(v);
                        break;
                    }
                    case "BL":
                        data.BitLong(val is int l ? l : 0);
                        break;
                    case "BLL":
                        data.BitLongLong(val is long ll ? ll : 0L);
                        break;
                    case "RC":
                        data.RawChar(val is int rc ? rc : 0);
                        break;
                    case "BD":
                        data.BitDouble(val is double d ? d : 0.0);
                        break;
                    case "TV":
                    {
                        string text = val is byte[] bytes
                            ? Encoding.UTF8.GetString(bytes)
                            : (val as string ?? string.Empty);
                        strings.TextUnicode(text);
                        break;
                    }
                    case "H":
                        handles.Handle(5, val is ulong h ? h : 0UL);
                        break;
                    case "HS":
                        data.Handle(0, val is ulong hs ? hs : 0UL);
                        break;
                    case "CMC":
                    {
                        int idx = val is int ci ? ci : 256;
                        int rgb =
                            idx == 256 ? unchecked((int)0xC0000000)
                            : idx == 0 ? unchecked((int)0xC1000000)
                            : (unchecked((int)0xC3000000) | (idx & 0xFF));
                        data.BitShort(idx);
                        data.BitLong(rgb);
                        data.RawChar(0);
                        break;
                    }
                    case "3BD":
                        data.Point3(val as double[] ?? new[] { 0.0, 0.0, 0.0 });
                        break;
                    case "2RD":
                        data.RawPoint2(val as double[] ?? new[] { 0.0, 0.0 });
                        break;
                    case "DT":
                    {
                        double julian = val is double j ? j : 0.0;
                        int day = (int)Math.Floor(julian);
                        int ms = (int)Math.Round((julian - day) * 86400000.0);
                        data.BitLong(day);
                        data.BitLong(ms);
                        break;
                    }
                }
            }

            data.BitShort(-1);
            data.BitShort(-1);
            data.BitShort(-1);
            data.BitShort(-1);
            data.BitLong(0);
            data.BitLong(0);
            data.Bit(false);

            var body = new DwgBitWriter();
            body.Append(data);
            long strSize = strings.Position;

            if (strSize > 0)
            {
                body.Append(strings);

                if (strSize >= 0x8000)
                {
                    body.RawShort((int)(strSize >> 15));
                    body.RawShort((int)(strSize & 0x7FFF) | 0x8000);
                }
                else
                {
                    body.RawShort((int)strSize);
                }
            }

            body.Bit(strSize > 0);
            var whole = new DwgBitWriter();
            whole.RawLong((int)(body.Position + 32));
            whole.Append(body);
            whole.Append(handles);
            whole.PadToByte(false);
            byte[] payload = whole.ToArray();

            var section = new MemoryStream();
            section.Write(HeaderStartSentinel, 0, 16);
            var sized = new MemoryStream();
            sized.Write(BitConverter.GetBytes(payload.Length), 0, 4);
            sized.Write(BitConverter.GetBytes(0), 0, 4); // R2010+ extra raw long
            sized.Write(payload, 0, payload.Length);
            byte[] summed = sized.ToArray();
            int crc = DwgCrc.Of(summed, 0, summed.Length, DwgCrc.Seed);
            section.Write(summed, 0, summed.Length);
            section.WriteByte((byte)crc);
            section.WriteByte((byte)(crc >> 8));

            for (int i = 0; i < 16; i++)
            {
                section.WriteByte((byte)(HeaderStartSentinel[i] ^ 0xFF));
            }

            return ReplaceSectionInAc1032(dwg, "AcDb:Header", section.ToArray());
        }

        private static byte[] PatchAc1032ObjectUtf16(byte[] dwg, string oldText, string newText)
        {
            Assert.Equal(oldText.Length, newText.Length);
            DwgContainer container = DwgContainer.Read(dwg);
            var objects = (byte[])container.Objects.Clone();
            byte[] find = Encoding.Unicode.GetBytes(oldText);
            byte[] repl = Encoding.Unicode.GetBytes(newText);

            foreach (KeyValuePair<ulong, long> entry in container.ObjectMap)
            {
                long off = entry.Value;
                var head = new DwgBitReader(objects, off * 8, objects.LongLength * 8);
                long size = head.ModularShort();
                head.ModularChar(false);
                long start = head.Position / 8;
                long end = start + size;
                bool touched = false;

                // Strings in R2007+ objects are stored in a bit-shifted string stream; match at every bit offset 0..7.
                for (int bitShift = 0; bitShift < 8; bitShift++)
                {
                    int totalBits = (int)((end - start) * 8);
                    int findBits = find.Length * 8;

                    for (long bytePos = start; bytePos <= end - find.Length - 1; bytePos++)
                    {
                        long baseBit = (bytePos * 8) + bitShift;

                        if (baseBit + findBits > end * 8)
                        {
                            break;
                        }

                        bool match = true;

                        for (int k = 0; k < find.Length; k++)
                        {
                            int b = ReadUnalignedByte(objects, baseBit + (k * 8));

                            if (b != find[k])
                            {
                                match = false;
                                break;
                            }
                        }

                        if (match)
                        {
                            for (int k = 0; k < repl.Length; k++)
                            {
                                WriteUnalignedByte(objects, baseBit + (k * 8), repl[k]);
                            }

                            touched = true;
                        }
                    }

                    _ = totalBits;
                }

                if (touched)
                {
                    int crc = DwgCrc.Of(objects, off, start - off + size, DwgCrc.Seed);
                    objects[start + size] = (byte)crc;
                    objects[start + size + 1] = (byte)(crc >> 8);
                }
            }

            return ReplaceSectionInAc1032(dwg, "AcDb:AcDbObjects", objects);
        }

        private static int ReadUnalignedByte(byte[] data, long bitPos)
        {
            long byteIdx = bitPos / 8;
            int bit = (int)(bitPos % 8);

            if (bit == 0)
            {
                return data[byteIdx];
            }

            return ((data[byteIdx] << bit) | (data[byteIdx + 1] >> (8 - bit))) & 0xFF;
        }

        private static void WriteUnalignedByte(byte[] data, long bitPos, byte value)
        {
            long byteIdx = bitPos / 8;
            int bit = (int)(bitPos % 8);

            if (bit == 0)
            {
                data[byteIdx] = value;
                return;
            }

            int hiMask = 0xFF << (8 - bit);
            int loMask = 0xFF >> bit;
            data[byteIdx] = (byte)((data[byteIdx] & hiMask) | (value >> bit));
            data[byteIdx + 1] = (byte)((data[byteIdx + 1] & loMask) | ((value << (8 - bit)) & 0xFF));
        }

        private static byte[] ReplaceSectionInAc1032(byte[] dwg, string sectionName, byte[] newSection)
        {
            List<KeyValuePair<string, byte[]>> secs = DwgContainer.SectionsOf(dwg, out Dictionary<string, int[]> lay);
            var cw = new DwgContainerWriter("AC1032", 174, 30);

            foreach (KeyValuePair<string, byte[]> sec in secs)
            {
                int[] meta = lay[sec.Key];
                cw.Add(sec.Key, sec.Key == sectionName ? newSection : sec.Value, meta[0], meta[1], meta[2] == 2);
            }

            return cw.ToArray();
        }

        private static byte[] ReplaceObjectsInAc1032(byte[] dwg, Dictionary<ulong, byte[]> replacements)
        {
            DwgContainer modified = DwgContainer.Read(dwg);
            var ms = new MemoryStream();
            ms.Write(modified.Objects, 0, modified.Objects.Length);

            foreach (KeyValuePair<ulong, byte[]> kv in replacements)
            {
                long offset = ms.Length;
                ms.Write(kv.Value, 0, kv.Value.Length);
                int idx = modified.ObjectMap.FindIndex(p => p.Key == kv.Key);

                if (idx >= 0)
                {
                    modified.ObjectMap[idx] = new KeyValuePair<ulong, long>(kv.Key, offset);
                }
                else
                {
                    modified.ObjectMap.Add(new KeyValuePair<ulong, long>(kv.Key, offset));
                }
            }

            modified.ObjectMap.Sort((a, b) => a.Key.CompareTo(b.Key));
            byte[] extended = ms.ToArray();
            byte[] newHandles = BuildObjectMap(modified.ObjectMap);
            List<KeyValuePair<string, byte[]>> secs = DwgContainer.SectionsOf(dwg, out Dictionary<string, int[]> lay);
            var cw = new DwgContainerWriter("AC1032", 174, 30);

            foreach (KeyValuePair<string, byte[]> sec in secs)
            {
                int[] meta = lay[sec.Key];
                byte[] payload =
                    sec.Key == "AcDb:AcDbObjects" ? extended
                    : sec.Key == "AcDb:Handles" ? newHandles
                    : sec.Value;
                cw.Add(sec.Key, payload, meta[0], meta[1], meta[2] == 2);
            }

            return cw.ToArray();
        }

        private static void WriteR2018EntityHeader(
            DwgBitWriter data,
            DwgBitWriter handles,
            int type,
            ulong handle,
            int entMode,
            ulong layerHandle,
            ulong ownerHandle = 0
        )
        {
            data.ObjectType(type);
            data.Handle(0, handle);
            data.BitShort(0); // EED
            data.Bit(false); // no proxy graphics
            data.Bits2(entMode);
            data.BitLong(0); // reactors
            data.Bit(true); // no xdic
            data.Bit(false); // R2013+ hasBinary
            data.BitShort(256); // color ByLayer
            data.BitDouble(1.0); // ltscale
            data.Bits2(0); // lt flags
            data.Bits2(0); // plotstyle flags
            data.RawChar(0); // material flags
            data.Bits2(0); // shadow flags
            data.Bit(false); // hasFullVisualStyle
            data.Bit(false); // hasFaceVisualStyle
            data.Bit(false); // hasEdgeVisualStyle
            data.BitShort(0); // invisibility
            data.RawChar(29); // lineweight ByLayer

            if (entMode == 0)
            {
                handles.Handle(5, ownerHandle);
            }

            handles.Handle(5, layerHandle);
        }

        private static byte[] BuildMinimalR2018Entity(
            int type,
            ulong handle,
            int entMode,
            ulong layerHandle,
            ulong ownerHandle = 0
        )
        {
            var data = new DwgBitWriter();
            var handles = new DwgBitWriter();
            WriteR2018EntityHeader(data, handles, type, handle, entMode, layerHandle, ownerHandle);
            return BuildR2010Object(data, handles);
        }

        private static List<string> ExtractDxfRecord(List<string> lines, string type, string handle)
        {
            for (int i = 0; i + 3 < lines.Count; i += 2)
            {
                if (
                    lines[i].Trim() == "0"
                    && lines[i + 1].Trim() == type
                    && lines[i + 2].Trim() == "5"
                    && lines[i + 3].Trim().Equals(handle, StringComparison.OrdinalIgnoreCase)
                )
                {
                    int end = i + 2;

                    while (end + 1 < lines.Count && lines[end].Trim() != "0")
                    {
                        end += 2;
                    }

                    return lines.GetRange(i, end - i);
                }
            }

            throw new InvalidOperationException($"Record {type} {handle} not found.");
        }

        private static int FindDxfRecordStart(List<string> lines, string type, string handle)
        {
            for (int i = 0; i + 3 < lines.Count; i += 2)
            {
                if (
                    lines[i].Trim() == "0"
                    && lines[i + 1].Trim() == type
                    && lines[i + 2].Trim() == "5"
                    && lines[i + 3].Trim().Equals(handle, StringComparison.OrdinalIgnoreCase)
                )
                {
                    return i;
                }
            }

            throw new InvalidOperationException($"Record {type} {handle} not found.");
        }

        private static int FindDxfRecordEnd(List<string> lines, string type, string handle)
        {
            for (int i = 0; i + 3 < lines.Count; i += 2)
            {
                if (
                    lines[i].Trim() == "0"
                    && lines[i + 1].Trim() == type
                    && lines[i + 2].Trim() == "5"
                    && lines[i + 3].Trim().Equals(handle, StringComparison.OrdinalIgnoreCase)
                )
                {
                    int end = i + 2;

                    while (end + 1 < lines.Count && lines[end].Trim() != "0")
                    {
                        end += 2;
                    }

                    return end;
                }
            }

            throw new InvalidOperationException($"Record {type} {handle} not found.");
        }

        private static void ReplaceGroupValue(List<string> record, string code, string newValue)
        {
            for (int i = 0; i + 1 < record.Count; i += 2)
            {
                if (record[i].Trim() == code)
                {
                    record[i + 1] = newValue;
                }
            }
        }

        private static byte[] BuildEmptyR2018Dictionary(ulong handle, ulong ownerHandle)
        {
            var data = new DwgBitWriter();
            var handles = new DwgBitWriter();
            data.ObjectType(0x2A); // DICTIONARY
            data.Handle(0, handle);
            data.BitShort(0); // EED
            data.BitLong(1); // 1 reactor
            data.Bit(true); // no xdic
            data.Bit(false); // R2013+ hasBinary
            handles.Handle(5, ownerHandle); // owner
            handles.Handle(5, ownerHandle); // reactor
            data.BitLong(0); // 0 entries
            data.BitShort(1); // cloning flag
            data.RawChar(1); // hard owner
            return BuildR2010Object(data, handles);
        }

        private static byte[] BuildR2000Line(ulong handle, int entMode, ulong layerHandle)
        {
            var payload = new DwgBitWriter();
            var handles = new DwgBitWriter();
            payload.Handle(0, handle);
            payload.BitShort(0); // EED
            payload.Bit(false); // proxy
            payload.Bits2(entMode); // 1 = paper space
            payload.BitLong(0); // reactors
            payload.Bit(true); // noLinks (R2000)
            payload.BitShort(256); // color
            payload.BitDouble(1.0); // ltscale
            payload.Bits2(0); // lt
            payload.Bits2(0); // plotstyle
            payload.BitShort(0); // invisibility
            payload.RawChar(29); // lineweight
            handles.Handle(5, 0); // xdictionary (always read in R2000)
            handles.Handle(5, layerHandle); // layer

            // LINE body (R2000+): zIsZero, start (x,y), end (ddx, ddy), thickness, extrusion
            payload.Bit(true); // zIsZero
            payload.RawDouble(0.0);
            payload.BitDoubleDefault(10.0, 0.0);
            payload.RawDouble(0.0);
            payload.BitDoubleDefault(0.0, 0.0);
            payload.BitThickness(0.0);
            payload.BitExtrusion(new[] { 0.0, 0.0, 1.0 });

            var body = new DwgBitWriter();
            body.BitShort(0x13); // LINE
            long objSize = body.Position + 32 + payload.Position;
            body.RawLong((int)objSize);
            body.Append(payload);
            body.Append(handles);
            byte[] rawBody = body.ToArray();
            var whole = new DwgBitWriter();
            whole.ModularShort(rawBody.Length);
            whole.Bytes(rawBody);
            byte[] withoutCrc = whole.ToArray();
            int crc = DwgCrc.Of(withoutCrc, 0, withoutCrc.Length, 0xC0C1);
            whole.RawChar(crc & 0xFF);
            whole.RawChar((crc >> 8) & 0xFF);
            return whole.ToArray();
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
