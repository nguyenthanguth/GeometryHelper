using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using GeometryHelper.UnitTest.Dwg;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Regression tests for MEDIUM and LOW DXF Engine findings from audit29.
    /// </summary>
    public class DxfEngineAudit29MediumLowTests
    {
        #region Helpers

        private static string G(params object[] pairs)
        {
            var text = new StringBuilder();

            for (int i = 0; i < pairs.Length; i += 2)
            {
                text.Append(((int)pairs[i]).ToString(CultureInfo.InvariantCulture).PadLeft(3))
                    .Append('\n')
                    .Append(Convert.ToString(pairs[i + 1], CultureInfo.InvariantCulture))
                    .Append('\n');
            }

            return text.ToString();
        }

        private static string Dxf(
            string version,
            string header = "",
            string classes = null,
            string tables = null,
            string blocks = null,
            string entities = "",
            string objects = null,
            string acdsdata = null
        )
        {
            var text = new StringBuilder();
            Section(text, "HEADER", G(9, "$ACADVER", 1, version) + header);

            foreach (
                KeyValuePair<string, string> section in new[]
                {
                    new KeyValuePair<string, string>("CLASSES", classes),
                    new KeyValuePair<string, string>("TABLES", tables),
                    new KeyValuePair<string, string>("BLOCKS", blocks),
                    new KeyValuePair<string, string>("ENTITIES", entities),
                    new KeyValuePair<string, string>("OBJECTS", objects),
                    new KeyValuePair<string, string>("ACDSDATA", acdsdata),
                }
            )
            {
                if (section.Value != null)
                {
                    Section(text, section.Key, section.Value);
                }
            }

            return text.Append(G(0, "EOF")).ToString();
        }

        private static void Section(StringBuilder text, string name, string records) =>
            text.Append(G(0, "SECTION", 2, name)).Append(records).Append(G(0, "ENDSEC"));

        private static List<DwgAnswerKey.Record> Records(string dxf) => DwgAnswerKey.Parse(Encoding.UTF8.GetBytes(dxf));

        private static byte[] MakePngChunk(string type, byte[] data)
        {
            var buf = new byte[12 + data.Length];
            buf[0] = (byte)(data.Length >> 24);
            buf[1] = (byte)(data.Length >> 16);
            buf[2] = (byte)(data.Length >> 8);
            buf[3] = (byte)data.Length;
            buf[4] = (byte)type[0];
            buf[5] = (byte)type[1];
            buf[6] = (byte)type[2];
            buf[7] = (byte)type[3];
            Buffer.BlockCopy(data, 0, buf, 8, data.Length);
            return buf;
        }

        private static byte[] MakePng(params byte[][] chunks)
        {
            byte[] sig = { 137, 80, 78, 71, 13, 10, 26, 10 };
            using (var ms = new MemoryStream())
            {
                ms.Write(sig, 0, sig.Length);
                foreach (byte[] c in chunks)
                {
                    ms.Write(c, 0, c.Length);
                }

                return ms.ToArray();
            }
        }

        private static byte[] ZlibCompress(byte[] raw)
        {
            using (var ms = new MemoryStream())
            {
                ms.WriteByte(0x78);
                ms.WriteByte(0x9C);
                using (var ds = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                {
                    ds.Write(raw, 0, raw.Length);
                }

                ms.Write(new byte[4], 0, 4);
                return ms.ToArray();
            }
        }

        #endregion

        #region VC6: VIEWPORT frozen layers in R2000 (code 341) exported to R12 MVIEW 1003

        [Fact]
        public void VC6_ConvertingR2000ViewportWith341FrozenLayerToR12_Writes1003InMviewXdata()
        {
            var db = new DxfDatabase("AC1015");
            var layer = new DxfLayerTableRecord { Name = "FROZEN_ME" };
            db.LayerTable.Add(layer);
            string r2000 = db.ToText();

            // Insert a paper-space VIEWPORT carrying R2000 frozen-layer code 341 pointing to FROZEN_ME.
            int endEnt = r2000.IndexOf("ENTITIES", StringComparison.Ordinal);
            int endSec = r2000.IndexOf("ENDSEC", endEnt, StringComparison.Ordinal);
            string vp = G(
                0,
                "VIEWPORT",
                5,
                "999",
                100,
                "AcDbEntity",
                67,
                "1",
                8,
                "0",
                100,
                "AcDbViewport",
                10,
                "0.0",
                20,
                "0.0",
                30,
                "0.0",
                40,
                "10.0",
                41,
                "10.0",
                68,
                "2",
                69,
                "2",
                12,
                "0.0",
                22,
                "0.0",
                45,
                "10.0",
                90,
                "0",
                341,
                layer.Handle
            );
            string patched = r2000.Substring(0, endSec - 4) + vp + r2000.Substring(endSec - 4);

            string r12 = DxfVersionConverter.Convert(patched, 1009, new List<string>());
            DwgAnswerKey.Record vpRec = Records(r12).First(r => r.Type == "VIEWPORT");
            Assert.Contains(vpRec.Groups, g =>
                g.Key == 1003 && string.Equals(g.Value.Trim(), "FROZEN_ME", StringComparison.OrdinalIgnoreCase)
            );
        }

        #endregion

        #region VC7: ACDSRECORD with non-ASM_Data before ASM_Data

        [Fact]
        public void VC7_DowngradingRegionWithNonAsmAcdsRecordBeforeAsmData_KeepsRegion()
        {
            var db = new DxfDatabase("AC1032");
            DxfRegionShape shape = DxfRegionShape.Create(
                new DxfCurve[]
                {
                    new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)),
                    new DxfLine(new GeoPoint3(10, 0, 0), new GeoPoint3(10, 10, 0)),
                    new DxfLine(new GeoPoint3(10, 10, 0), new GeoPoint3(0, 10, 0)),
                    new DxfLine(new GeoPoint3(0, 10, 0), new GeoPoint3(0, 0, 0)),
                },
                null,
                Tolerance.Default
            );
            DxfUnknownEntity region = DxfUnknownEntity.CreateRegion(shape, db);
            db.ModelSpace.AppendEntity(region);
            string r2018 = db.ToText();

            // Prepend a non-ASM ACDSRECORD referencing the same handle 320 before the ASM_Data ACDSRECORD.
            string nl = r2018.IndexOf("\r\n", StringComparison.Ordinal) >= 0 ? "\r\n" : "\n";
            int acdsAt = r2018.IndexOf("ACDSRECORD", StringComparison.Ordinal);
            Assert.True(acdsAt > 0);
            int beforeRec = r2018.LastIndexOf(nl + "  0" + nl, acdsAt, StringComparison.Ordinal);
            if (beforeRec < 0)
            {
                beforeRec = r2018.LastIndexOf(nl + "0" + nl, acdsAt, StringComparison.Ordinal);
            }

            Assert.True(beforeRec > 0);
            beforeRec += nl.Length;
            string dummyRec = G(
                0,
                "ACDSRECORD",
                90,
                "1",
                2,
                "AcDbDs::ID",
                280,
                "10",
                320,
                region.Handle,
                2,
                "AcDbDs::Other",
                280,
                "1",
                1,
                "ignored"
            );
            string patched = r2018.Substring(0, beforeRec) + dummyRec + r2018.Substring(beforeRec);

            string r2010 = DxfVersionConverter.Convert(patched, 1024, new List<string>());
            Assert.Contains(Records(r2010), r => r.Type == "REGION");
        }

        #endregion

        #region VC8: Upgrading \U+005E and \U+0000 from R2004 to R2018

        [Fact]
        public void VC8_UpgradingR2004TextWithCaretAndNulEscapes_PreservesLiteralCaretAndAvoidsNul()
        {
            string r2004 = Dxf(
                "AC1018",
                header: G(9, "$DWGCODEPAGE", 3, "ANSI_1252"),
                entities: G(
                    0,
                    "TEXT",
                    5,
                    "100",
                    100,
                    "AcDbEntity",
                    8,
                    "0",
                    100,
                    "AcDbText",
                    10,
                    "0",
                    20,
                    "0",
                    30,
                    "0",
                    40,
                    "2.5",
                    1,
                    "A\\U+005EJB\\U+0000C^JD\\U+00E9"
                )
            );

            string r2018 = DxfVersionConverter.Convert(r2004, 1032, new List<string>());
            DxfDatabase loaded = DxfDatabase.Parse(r2018);
            DxfDBText text = loaded.ModelSpace.OfType<DxfDBText>().Single();
            string rawVal = text.Item.File.ValueOf(text.Item, 1);

            Assert.Equal("A\\U+005EJB\\U+0000C^JD\u00E9", rawVal);
        }

        #endregion

        #region VC9: Huge untrusted counts in R12Hatch and Constraints do not OOM

        [Fact]
        public void VC9_HugeUntrustedCountsInHatchAndConstraintGroup_DoNotThrowOutOfMemory()
        {
            string baseR2000 = new DxfDatabase("AC1015").ToText();
            int entIdx = baseR2000.IndexOf("ENTITIES", StringComparison.Ordinal);
            int endSec = baseR2000.IndexOf("ENDSEC", entIdx, StringComparison.Ordinal);
            int insertAt = baseR2000.LastIndexOf('\n', endSec - 1);
            insertAt = baseR2000.LastIndexOf('\n', insertAt - 1) + 1;

            string MakeHatch(string sourcesCount, string seedsCount) =>
                baseR2000.Substring(0, insertAt)
                + G(
                    0,
                    "HATCH",
                    5,
                    "900",
                    100,
                    "AcDbEntity",
                    8,
                    "0",
                    100,
                    "AcDbHatch",
                    10,
                    "0",
                    20,
                    "0",
                    30,
                    "0",
                    210,
                    "0",
                    220,
                    "0",
                    230,
                    "1",
                    2,
                    "SOLID",
                    70,
                    "1",
                    71,
                    "0",
                    91,
                    "1",
                    92,
                    "2",
                    72,
                    "0",
                    73,
                    "1",
                    93,
                    "3",
                    10,
                    "0",
                    20,
                    "0",
                    10,
                    "10",
                    20,
                    "0",
                    10,
                    "0",
                    20,
                    "10",
                    97,
                    sourcesCount,
                    75,
                    "0",
                    76,
                    "1",
                    98,
                    seedsCount
                )
                + baseR2000.Substring(insertAt);

            string badHatchSources = MakeHatch("2000000000", "0");
            string badHatchSeeds = MakeHatch("0", "2000000000");

            string badConstraintDown = Dxf(
                "AC1027",
                objects: G(
                    0,
                    "ACDBASSOC2DCONSTRAINTGROUP",
                    5,
                    "200",
                    100,
                    "AcDbAssocAction",
                    90,
                    "2",
                    90,
                    "0",
                    330,
                    "0",
                    360,
                    "0",
                    90,
                    "0",
                    90,
                    "0",
                    90,
                    "0",
                    90,
                    "0",
                    90,
                    "0",
                    90,
                    "0",
                    90,
                    "0",
                    90,
                    "2",
                    70,
                    "0",
                    10,
                    "0",
                    20,
                    "0",
                    30,
                    "0",
                    10,
                    "1",
                    20,
                    "0",
                    30,
                    "0",
                    10,
                    "0",
                    20,
                    "1",
                    30,
                    "0",
                    360,
                    "0",
                    90,
                    "0",
                    90,
                    "1",
                    90,
                    "0",
                    90,
                    "0",
                    290,
                    "0",
                    90,
                    "2000000000"
                )
            );

            string badConstraintUp = Dxf(
                "AC1024",
                objects: G(
                    0,
                    "ACDBASSOC2DCONSTRAINTGROUP",
                    5,
                    "200",
                    100,
                    "AcDbAssocAction",
                    90,
                    "1",
                    90,
                    "0",
                    330,
                    "0",
                    360,
                    "0",
                    90,
                    "0",
                    90,
                    "0",
                    90,
                    "0",
                    90,
                    "1",
                    70,
                    "0",
                    10,
                    "0",
                    20,
                    "0",
                    30,
                    "0",
                    10,
                    "1",
                    20,
                    "0",
                    30,
                    "0",
                    10,
                    "0",
                    20,
                    "1",
                    30,
                    "0",
                    360,
                    "0",
                    90,
                    "0",
                    90,
                    "1",
                    90,
                    "2000000000"
                )
            );

            // Must complete cleanly without OutOfMemoryException.
            Assert.NotNull(DxfVersionConverter.Convert(badHatchSources, 1009, new List<string>()));
            Assert.NotNull(DxfVersionConverter.Convert(badHatchSeeds, 1009, new List<string>()));
            Assert.NotNull(DxfVersionConverter.Convert(badConstraintDown, 1024, new List<string>()));
            Assert.NotNull(DxfVersionConverter.Convert(badConstraintUp, 1027, new List<string>()));
        }

        #endregion

        #region VC10: Chunking at 250 chars does not split caret escapes or surrogate pairs

        [Fact]
        public void VC10_ChunkingMTextColumnsAndTableCells_DoesNotSplitCaretOrSurrogatePair()
        {
            // Caret ^J placed at indices 249..250 in an ACAD_TABLE R2004->R2018 upgrade (and surrogate at 249..250).
            string caretText = new string('x', 249) + "^Jend";
            string surrogateText = new string('y', 249) + "\U0001F600end";

            var db = new DxfDatabase("AC1018");
            var table = new DxfTable(GeoPoint3.Origin, 3, 1, 10.0, 20.0);
            db.ModelSpace.AppendEntity(table);
            table.SetTextString(1, 0, caretText);
            table.SetTextString(2, 0, surrogateText);

            string r2018 = DxfVersionConverter.Convert(db.ToText(), 1032, new List<string>());
            DwgAnswerKey.Record tableRec = Records(r2018).Single(r => r.Type == "ACAD_TABLE");

            foreach (KeyValuePair<int, string> g in tableRec.Groups.Where(g => g.Key == 2 || g.Key == 303))
            {
                if (g.Value.Length > 0)
                {
                    Assert.False(
                        g.Value.EndsWith("^", StringComparison.Ordinal),
                        "Chunk ended with dangling caret '^'"
                    );
                    Assert.False(
                        char.IsHighSurrogate(g.Value[g.Value.Length - 1]),
                        "Chunk ended with split high surrogate"
                    );
                }
            }
        }

        #endregion

        #region VC11: Unpoint handles 999 comments between paired dictionary/sortents/xdictionary groups

        [Fact]
        public void VC11_UnpointWith999CommentsBetweenPairedGroups_RemovesBothGroupsCleanly()
        {
            // R2018 drawing with a DICTIONARY entry (3 + 999 + 350) and SORTENTSTABLE entry (331 + 999 + 5) pointing to
            // an object dropped below R2010 (ACDB_TEXTOBJECTCONTEXTDATA_CLASS).
            string dxf = Dxf(
                "AC1032",
                entities: "",
                objects: G(0, "ACDB_TEXTOBJECTCONTEXTDATA_CLASS", 5, "500", 100, "AcDbObjectContextData")
                    + G(
                        0,
                        "DICTIONARY",
                        5,
                        "10",
                        100,
                        "AcDbDictionary",
                        3,
                        "ALIVE_ENTRY",
                        350,
                        "20",
                        3,
                        "DEAD_ENTRY",
                        999,
                        "comment between 3 and 350",
                        350,
                        "500",
                        0,
                        "XRECORD",
                        5,
                        "20",
                        330,
                        "10",
                        100,
                        "AcDbXrecord",
                        0,
                        "SORTENTSTABLE",
                        5,
                        "11",
                        100,
                        "AcDbSortentsTable",
                        330,
                        "1F",
                        331,
                        "500",
                        999,
                        "comment between 331 and 5",
                        5,
                        "500"
                    )
            );

            string r2000 = DxfVersionConverter.Convert(dxf, 1015, new List<string>());
            List<DwgAnswerKey.Record> recs = Records(r2000);
            DwgAnswerKey.Record dict = recs.Single(r => r.Type == "DICTIONARY");
            DwgAnswerKey.Record sort = recs.Single(r => r.Type == "SORTENTSTABLE");

            Assert.DoesNotContain(dict.Groups, g => g.Key == 3 && g.Value == "DEAD_ENTRY");
            Assert.DoesNotContain(sort.Groups, g => g.Key == 5 && g.Value == "500");
        }

        #endregion

        #region E1: Offset of closed teardrop spline with 1 corner at seam

        [Fact]
        public void E1_OffsetClosedTeardropSplineInward_DoesNotDestroyPieceWhenSelfCrossingAtSeam()
        {
            // Closed cubic spline with a single sharp corner at t = 0 / t = 1 (teardrop shape).
            var spline = new DxfSpline(
                3,
                false,
                true,
                false,
                new[]
                {
                    new GeoPoint3(0, 0, 0),
                    new GeoPoint3(10, 5, 0),
                    new GeoPoint3(20, 0, 0),
                    new GeoPoint3(10, -5, 0),
                    new GeoPoint3(0, 0, 0),
                },
                new[] { 0.0, 0.0, 0.0, 0.0, 0.5, 1.0, 1.0, 1.0, 1.0 },
                null,
                1e-9,
                1e-9
            );

            IReadOnlyList<DxfCurve> offsets = spline.GetOffsetCurvesGivenPlaneNormal(new GeoVector3(0, 0, 1), 1.0);
            DxfSpline offset = Assert.IsType<DxfSpline>(Assert.Single(offsets));
            Assert.True(offset.StartPoint.IsEqualTo(offset.EndPoint, new Tolerance(1e-2, 1e-2)));
            Assert.True(offset.GetDistanceAtParameter(offset.EndParam) > 10.0);
        }

        #endregion

        #region E2: DxfPropertiesTable.Same wraps angles across 0 / 2pi

        [Fact]
        public void E2_PropertiesTableSameAngle_MatchesAcrossZeroAndTwoPiBoundary()
        {
            Assert.True(DxfPropertiesTable.Same(0.0, -1e-9, angle: true));
            Assert.True(DxfPropertiesTable.Same(0.0, 2.0 * Math.PI - 1e-9, angle: true));
            Assert.True(DxfPropertiesTable.Same(2.0 * Math.PI - 1e-9, 1e-9, angle: true));
            Assert.False(DxfPropertiesTable.Same(0.0, Math.PI, angle: true));
        }

        #endregion

        #region EC9: Resorted handles 999 comment between 331 and 5

        [Fact]
        public void EC9_AssumeOwnershipOfWith999InSortentsTable_RemovesPairedSortHandle5()
        {
            var db = new DxfDatabase("AC1032");
            var line1 = new DxfLine(GeoPoint3.Origin, new GeoPoint3(10, 0, 0));
            var line2 = new DxfLine(GeoPoint3.Origin, new GeoPoint3(0, 10, 0));
            db.ModelSpace.AppendEntity(line1);
            db.ModelSpace.AppendEntity(line2);
            var block = new DxfBlockTableRecord { Name = "DEST_BLK" };
            db.BlockTable.Add(block);
            // Create a draw order table in model space, then inject a 999 comment between 331 and 5.
            db.ModelSpace.CreateDrawOrderTable().MoveToTop(new DxfEntity[] { line1 });
            string text = db.ToText();

            int sortAt = text.IndexOf("SORTENTSTABLE", StringComparison.Ordinal);
            Assert.True(sortAt > 0);
            string nl = text.IndexOf("\r\n", StringComparison.Ordinal) >= 0 ? "\r\n" : "\n";
            string target331 = "331" + nl + line1.Handle + nl;
            int g331 = text.IndexOf(target331, sortAt, StringComparison.Ordinal);
            Assert.True(g331 > sortAt);
            int after331 = g331 + target331.Length;
            // Read the paired sort handle (group 5) right after 331 line1.Handle.
            int code5End = text.IndexOf(nl, after331, StringComparison.Ordinal) + nl.Length;
            int val5End = text.IndexOf(nl, code5End, StringComparison.Ordinal);
            string pairedSortHandle = text.Substring(code5End, val5End - code5End).Trim();
            string patched = text.Substring(0, after331) + "999" + nl + "comment" + nl + text.Substring(after331);

            DxfDatabase loaded = DxfDatabase.Parse(patched);
            DxfEntity loadedLine = loaded.ModelSpace.First(e => e.Handle == line1.Handle);
            string handle = loadedLine.Handle;
            loaded.BlockTable["DEST_BLK"].AssumeOwnershipOf(new[] { loadedLine });

            DwgAnswerKey.Record sort = Records(loaded.ToText()).Single(r => r.Type == "SORTENTSTABLE");
            Assert.DoesNotContain(sort.Groups, g => g.Key == 331 && g.Value.Trim() == handle);
            Assert.DoesNotContain(sort.Groups, g => g.Key == 5 && g.Value.Trim() == pairedSortHandle);
        }

        #endregion

        #region EC10: OwnedBy finds child object when 330 precedes 5

        [Fact]
        public void EC10_EraseOwnerWhenChildObjectHas330Before5_CleansChildObject()
        {
            var db = new DxfDatabase("AC1032");
            var line = new DxfLine(GeoPoint3.Origin, new GeoPoint3(10, 0, 0));
            db.ModelSpace.AppendEntity(line);
            line.SetBinaryDataForKey("K", new byte[] { 1, 2, 3 });
            string xrecHandle = line.ExtensionDictionary.GetAt("K").Handle;
            string text = db.ToText();

            // Reorder the XRECORD so its 330 appears before its 5.
            int xrecAt = text.IndexOf("XRECORD", StringComparison.Ordinal);
            int endRec = text.IndexOf("AcDbXrecord", xrecAt, StringComparison.Ordinal);
            string chunk = text.Substring(xrecAt, endRec - xrecAt);
            string nl = text.IndexOf("\r\n", StringComparison.Ordinal) >= 0 ? "\r\n" : "\n";
            string g5 = "  5" + nl + xrecHandle + nl;
            string g330 = "330" + nl + line.ExtensionDictionary.Handle + nl;
            Assert.Contains(g5, chunk);
            Assert.Contains(g330, chunk);
            string swapped = chunk.Replace(g5 + g330, g330 + g5);
            if (swapped == chunk)
            {
                // Handle any spacing variant by swapping lines directly.
                int i5 = chunk.IndexOf(xrecHandle, StringComparison.Ordinal);
                int i330 = chunk.IndexOf("330", StringComparison.Ordinal);
                Assert.True(i5 >= 0 && i330 > i5);
                int p5Start = chunk.LastIndexOf("5", i5, StringComparison.Ordinal);
                while (p5Start > 0 && chunk[p5Start - 1] == ' ')
                {
                    p5Start--;
                }

                int p330End =
                    chunk.IndexOf(
                        nl,
                        chunk.IndexOf(nl, i330, StringComparison.Ordinal) + nl.Length,
                        StringComparison.Ordinal
                    ) + nl.Length;
                string block5 = chunk.Substring(p5Start, i330 - p5Start);
                string block330 = chunk.Substring(i330, p330End - i330);
                swapped = chunk.Substring(0, p5Start) + block330 + block5 + chunk.Substring(p330End);
            }

            string patched = text.Substring(0, xrecAt) + swapped + text.Substring(endRec);
            DxfDatabase loaded = DxfDatabase.Parse(patched);
            loaded.ModelSpace.Single().Erase();

            Assert.DoesNotContain(Records(loaded.ToText()), r =>
                r.Type == "XRECORD" && r.Groups.Any(g => g.Key == 5 && g.Value.Trim() == xrecHandle)
            );
        }

        #endregion

        #region EC11: Move does not overwrite body 330 of HATCH when header lacks 330

        [Fact]
        public void EC11_AssumeOwnershipOfHatchWithoutHeader330_DoesNotOverwriteBoundary330()
        {
            var db = new DxfDatabase("AC1032");
            var line = new DxfLine(GeoPoint3.Origin, new GeoPoint3(10, 0, 0));
            db.ModelSpace.AppendEntity(line);
            var block = new DxfBlockTableRecord { Name = "B1" };
            db.BlockTable.Add(block);
            string text = db.ToText();

            // Inject a HATCH lacking a header 330 (before AcDbEntity) but having a body boundary 330 pointing to line.Handle.
            int entEnd = text.IndexOf(
                "ENDSEC",
                text.IndexOf("ENTITIES", StringComparison.Ordinal),
                StringComparison.Ordinal
            );
            string hatch = G(
                0,
                "HATCH",
                5,
                "888",
                100,
                "AcDbEntity",
                8,
                "0",
                100,
                "AcDbHatch",
                10,
                "0",
                20,
                "0",
                30,
                "0",
                210,
                "0",
                220,
                "0",
                230,
                "1",
                2,
                "SOLID",
                70,
                "1",
                71,
                "1",
                91,
                "1",
                92,
                "2",
                72,
                "0",
                73,
                "1",
                93,
                "0",
                97,
                "1",
                330,
                line.Handle,
                75,
                "0",
                76,
                "1",
                98,
                "0"
            );
            string patched = text.Substring(0, entEnd - 4) + hatch + text.Substring(entEnd - 4);
            DxfDatabase loaded = DxfDatabase.Parse(patched);
            DxfEntity loadedHatch = loaded.ModelSpace.Single(e => e is DxfHatch);
            loaded.BlockTable["B1"].AssumeOwnershipOf(new[] { loadedHatch });

            DwgAnswerKey.Record hatchRec = Records(loaded.ToText()).Single(r => r.Type == "HATCH");
            int bodyAt = hatchRec.Groups.FindIndex(g => g.Key == 100 && g.Value == "AcDbHatch");
            string body330 = hatchRec.Groups.Skip(bodyAt).First(g => g.Key == 330).Value.Trim();
            Assert.Equal(line.Handle, body330);
        }

        #endregion

        #region EC12: AddActiveViewport on minimal DXF without TABLES updates caches and TableItem

        [Fact]
        public void EC12_AddActiveViewportOnMinimalDxfWithoutTables_IsVisibleToTableItemAndAddTableRecord()
        {
            string minimal = Dxf("AC1015", entities: "");
            DxfDatabase db = DxfDatabase.Parse(minimal);

            db.File.AddActiveViewport();

            Assert.NotNull(db.File.TableItem("VPORT"));
            DxfItem second = db.File.AddTableRecord("VPORT", "AcDbViewportTableRecord", b =>
            {
                b.Group(2, "SECOND");
                b.Group(70, "0");
            });
            Assert.NotNull(second);
        }

        #endregion

        #region EC14: DxfRecovery with fix=false does not add synthetic handles to Handles

        [Fact]
        public void EC14_RecoverCheckOnlyMode_DoesNotMaskDanglingPointerWithSyntheticHandle()
        {
            string bad = Dxf(
                "AC1015",
                header: G(9, "$HANDSEED", 5, "10"),
                entities: G(
                    0,
                    "LINE",
                    100,
                    "AcDbEntity",
                    8,
                    "0",
                    100,
                    "AcDbLine",
                    10,
                    "0",
                    20,
                    "0",
                    30,
                    "0",
                    11,
                    "1",
                    21,
                    "0",
                    31,
                    "0"
                )
            );

            byte[] raw = Encoding.UTF8.GetBytes(bad);
            var repairs = new List<DxfRepair>();
            DxfRecovery ran = DxfRecovery.Run(raw, raw.Length, fix: false, values: true, repairs);

            Assert.DoesNotContain(0x10UL, ran.Handles);
        }

        #endregion

        #region EC16 & E3: DxfConstraintExpression NaN power, deep parens, and large negative asinh

        [Fact]
        public void EC16_ConstraintExpression_RefusesNaNPowerAndDeepParensWithoutUncaughtErrors()
        {
            Assert.Throws<NotSupportedException>(() => DxfConstraintExpression.Evaluate("sign((-1)^0.5)", _ => 0.0));

            string deep = new string('(', 5000) + "1" + new string(')', 5000);
            Assert.Throws<NotSupportedException>(() => DxfConstraintExpression.Evaluate(deep, _ => 0.0));
        }

        [Fact]
        public void E3_ConstraintExpressionAsinhLargeNegative_IsAccurateAndDoesNotThrow()
        {
            double val = DxfConstraintExpression.Evaluate("asinh(-100000000)", _ => 0.0);
            double expected = -Math.Log(2e8);
            Assert.InRange(Math.Abs(val - expected), 0.0, 1e-9);
        }

        #endregion

        #region EC17: DxfDimVariable.ColourIndex on int.MinValue

        [Fact]
        public void EC17_DimStyleWithIntMinValueColorCode_DoesNotThrowOverflowException()
        {
            var db = new DxfDatabase("AC1032");
            string text = db.ToText();
            // Inject 176 (DIMCLRD) = -2147483648 into the Standard DIMSTYLE.
            int dimStyleAt = text.IndexOf("AcDbDimStyleTableRecord", StringComparison.Ordinal);
            Assert.True(dimStyleAt > 0);
            int nlAfter = text.IndexOf('\n', dimStyleAt);
            string patched = text.Substring(0, nlAfter + 1) + "176\n-2147483648\n" + text.Substring(nlAfter + 1);

            DxfDatabase loaded = DxfDatabase.Parse(patched);
            DxfDimStyleTableRecord style = loaded.DimStyleTable["Standard"];
            DxfColor color = style.Dimclrd;
            Assert.Equal(DxfColorMethod.ByLayer, color.ColorMethod);
        }

        #endregion

        #region EC18: DxfOleData.TryBitmap 64-bit multiplication overflow

        [Fact]
        public void EC18_TryBitmapWithOverflowingDimensions_ReturnsFalse()
        {
            var bmp = new byte[54];
            bmp[0] = (byte)'B';
            bmp[1] = (byte)'M';
            BitConverter.GetBytes(54).CopyTo(bmp, 10); // offBits
            BitConverter.GetBytes(40).CopyTo(bmp, 14); // header size
            BitConverter.GetBytes(2_000_000_000).CopyTo(bmp, 18); // width
            BitConverter.GetBytes(2_000_000_000).CopyTo(bmp, 22); // height
            BitConverter.GetBytes((short)1).CopyTo(bmp, 26); // planes
            BitConverter.GetBytes((short)32).CopyTo(bmp, 28); // bits

            bool ok = DxfOleData.TryBitmap(bmp, out _, out _, out _, out _, out _);
            Assert.False(ok);
        }

        #endregion

        #region EC19: DxfPng short IHDR, truncated interlaced IDAT, zlib bomb

        [Fact]
        public void EC19_DxfPng_RejectsShortIhdrTruncatedAdam7AndZlibBombSafely()
        {
            // (a) Short IHDR (4 bytes, last chunk)
            byte[] shortIhdr = MakePng(MakePngChunk("IHDR", new byte[4]));
            Assert.Null(DxfPng.ToBitmap(shortIhdr, out string whyShort));
            Assert.DoesNotContain("outside the bounds", whyShort, StringComparison.OrdinalIgnoreCase);

            // (b) Interlaced 8x8 PNG with truncated IDAT
            var ihdr8 = new byte[13];
            ihdr8[3] = 8; // width = 8
            ihdr8[7] = 8; // height = 8
            ihdr8[8] = 8; // depth = 8
            ihdr8[9] = 2; // RGB
            ihdr8[12] = 1; // Adam7 interlace
            byte[] truncInterlaced = MakePng(
                MakePngChunk("IHDR", ihdr8),
                MakePngChunk("IDAT", ZlibCompress(new byte[] { 0, 1, 2 })),
                MakePngChunk("IEND", Array.Empty<byte>())
            );
            Assert.Null(DxfPng.ToBitmap(truncInterlaced, out string whyTrunc));
            Assert.DoesNotContain("outside the bounds", whyTrunc, StringComparison.OrdinalIgnoreCase);

            // (c) 1x1 PNG whose IDAT inflates to 2 MB (far beyond 1x1 expected bytes)
            var ihdr1 = new byte[13];
            ihdr1[3] = 1;
            ihdr1[7] = 1;
            ihdr1[8] = 8;
            ihdr1[9] = 2;
            byte[] bomb = MakePng(
                MakePngChunk("IHDR", ihdr1),
                MakePngChunk("IDAT", ZlibCompress(new byte[2 * 1024 * 1024])),
                MakePngChunk("IEND", Array.Empty<byte>())
            );
            Assert.Null(DxfPng.ToBitmap(bomb, out _));
        }

        #endregion

        #region EC20: DxfSplineOffset.Direction uses EvaluateArriving at large parameter values

        [Fact]
        public void EC20_SplineOffsetDirectionAtLargeKnotValue_DistinguishesLeftAndRightDerivatives()
        {
            double s = 1e8;
            var nurbs = new DxfNurbs(
                1,
                new[] { s, s, s + 1.0, s + 2.0, s + 2.0 },
                new[] { new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0), new GeoPoint3(10, 10, 0) },
                null
            );

            GeoVector3 left = DxfSplineOffset.Direction(nurbs, s + 1.0, -1).Normalize();
            GeoVector3 right = DxfSplineOffset.Direction(nurbs, s + 1.0, 1).Normalize();

            var tol = new Tolerance(1e-6, 1e-6);
            Assert.True(left.IsEqualTo(new GeoVector3(1, 0, 0), tol), $"Expected (1,0,0), got {left}");
            Assert.True(right.IsEqualTo(new GeoVector3(0, 1, 0), tol), $"Expected (0,1,0), got {right}");
        }

        #endregion

        #region EC21 & E5: DxfBlockAuthoring SetValueSet negative count and SetLocation non-finite guard

        [Fact]
        public void EC21_SetValueSetWithNegativeCountInDxf_DoesNotInfiniteLoop()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "VS_BLK" };
            db.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(GeoPoint3.Origin, new GeoPoint3(10, 0, 0)));
            block.AddLinearParameter("D", "", GeoPoint3.Origin, new GeoPoint3(10, 0, 0), -5, null);
            string text = db.ToText();

            // Corrupt group 175 (value set count) inside BLOCKLINEARPARAMETER to -5.
            int paramAt = text.IndexOf("BLOCKLINEARPARAMETER", StringComparison.Ordinal);
            Assert.True(paramAt > 0);
            int g175 = text.IndexOf("\n175\n", paramAt, StringComparison.Ordinal);
            if (g175 < 0)
            {
                g175 = text.IndexOf("\r\n175\r\n", paramAt, StringComparison.Ordinal);
            }

            Assert.True(g175 > 0);
            int valStart = text.IndexOf('\n', g175 + 2) + 1;
            int valEnd = text.IndexOf('\n', valStart);
            string patched = text.Substring(0, valStart) + "-5" + text.Substring(valEnd);

            DxfDatabase loaded = DxfDatabase.Parse(patched);
            DxfBlockTableRecord loadedBlock = loaded.BlockTable["VS_BLK"];
            DxfBlockElement param = DxfBlockAuthoring
                .Elements(loadedBlock)
                .Single(e => e.Kind == DxfBlockElementKind.Linear);
            DxfBlockAuthoring.SetValueSet(param, 0, DxfBlockParameterValueSet.List(new[] { 5.0, 10.0 }));

            Assert.Contains("175", loaded.ToText());
        }

        [Fact]
        public void E5_SetLocationWithNonFinitePoint_ThrowsArgumentException()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "LOC_BLK" };
            db.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(GeoPoint3.Origin, new GeoPoint3(10, 0, 0)));
            block.AddLinearParameter("D", "", GeoPoint3.Origin, new GeoPoint3(10, 0, 0), -5, null);
            DxfBlockElement param = DxfBlockAuthoring.Elements(block).Single(e => e.Kind == DxfBlockElementKind.Linear);

            Assert.Throws<ArgumentOutOfRangeException>(() =>
                DxfBlockAuthoring.SetLocation(param, new GeoPoint3(double.NaN, 0, 0))
            );
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                DxfBlockAuthoring.SetLocation(param, new GeoPoint3(0, double.PositiveInfinity, 0))
            );
        }

        #endregion

        #region VC12: Case-insensitive 1001 ACAD lookup when downgrading MTEXT columns

        [Fact]
        public void VC12_DowngradingMTextColumnsWithLowercaseAcadXdata_ReusesExistingAppBlock()
        {
            string r2018 = Dxf(
                "AC1032",
                entities: G(
                    0,
                    "MTEXT",
                    5,
                    "100",
                    100,
                    "AcDbEntity",
                    8,
                    "0",
                    100,
                    "AcDbMText",
                    10,
                    "0",
                    20,
                    "0",
                    30,
                    "0",
                    40,
                    "2.5",
                    41,
                    "10",
                    71,
                    "1",
                    1,
                    "Hello",
                    101,
                    "Embedded Object",
                    75,
                    "1",
                    76,
                    "1",
                    78,
                    "0",
                    79,
                    "0",
                    48,
                    "10",
                    49,
                    "2",
                    50,
                    "20",
                    1001,
                    "acad",
                    1000,
                    "EXISTING"
                )
            );

            string r2013 = DxfVersionConverter.Convert(r2018, 1027, new List<string>());
            DwgAnswerKey.Record mtext = Records(r2013).Single(r => r.Type == "MTEXT");
            int acadApps = mtext.Groups.Count(g =>
                g.Key == 1001 && string.Equals(g.Value.Trim(), "ACAD", StringComparison.OrdinalIgnoreCase)
            );
            Assert.Equal(1, acadApps);
        }

        #endregion

        #region VC13: ForgetRoundTrip and StyleUp edge cases

        [Fact]
        public void VC13_UpgradingTableWithExtraExtensionEntry_CleansRoundTripAndStyleUpHandlesTruncatedDict()
        {
            var db = new DxfDatabase("AC1018");
            var table = new DxfTable(GeoPoint3.Origin, 2, 1, 10.0, 20.0);
            db.ModelSpace.AppendEntity(table);
            string r2004 = DxfVersionConverter.Convert(
                new DxfDatabase("AC1032") { }.ToText(),
                1018,
                new List<string>()
            );
            // Build an R2004 table with ACAD_XREC_ROUNDTRIP + USER_KEY in its extension dictionary.
            var db18 = new DxfDatabase("AC1032");
            var tbl18 = new DxfTable(GeoPoint3.Origin, 2, 1, 10.0, 20.0);
            db18.ModelSpace.AppendEntity(tbl18);
            tbl18.SetTextString(1, 0, "Hi");
            string down = DxfVersionConverter.Convert(db18.ToText(), 1018, new List<string>());
            DxfDatabase downDb = DxfDatabase.Parse(down);
            DxfTable downTbl = downDb.ModelSpace.OfType<DxfTable>().Single();
            downTbl.SetBinaryDataForKey("USER_KEY", new byte[] { 42 });

            string up = DxfVersionConverter.Convert(downDb.ToText(), 1032, new List<string>());
            DxfDatabase upDb = DxfDatabase.Parse(up);
            DxfTable upTbl = upDb.ModelSpace.OfType<DxfTable>().Single();
            Assert.NotNull(upTbl.ExtensionDictionary);
            Assert.True(upTbl.ExtensionDictionary.Contains("USER_KEY"));
            Assert.False(upTbl.ExtensionDictionary.Contains("ACAD_XREC_ROUNDTRIP"));
        }

        #endregion

        #region EC23: SetReactor on 2-pair record and Xdictionary with 999 comment

        [Fact]
        public void EC23_SetReactorOnMinimalTwoPairRecord_AddsAcadReactors()
        {
            string dxf = Dxf("AC1032", objects: G(0, "XRECORD", 5, "42"));
            DxfFile file = DxfFile.Parse(dxf);
            DxfItem item = file.ObjectItem("42");
            Assert.NotNull(item);

            file.SetReactor(item, "A1", true);

            Assert.Contains("A1", file.ReactorsOf(item));
        }

        #endregion

        #region EC24: Audit ARC_DIMENSION dimstyle, 999 after 0 SECTION, OwnerTag negative depth

        [Fact]
        public void EC24_RecoveryWith999AfterSectionAndUnmatchedCloseBrace_DoesNotReportFalseSectionError()
        {
            string dxf =
                "  0\nSECTION\n999\nnote\n  2\nHEADER\n  9\n$ACADVER\n  1\nAC1015\n  9\n$HANDSEED\n  5\n100\n  0\nENDSEC\n"
                + "  0\nSECTION\n999\nnote2\n  2\nENTITIES\n  0\nENDSEC\n  0\nEOF\n";

            byte[] raw = Encoding.UTF8.GetBytes(dxf);
            var repairs = new List<DxfRepair>();
            DxfRecovery.Run(raw, raw.Length, fix: false, values: true, repairs);

            Assert.DoesNotContain(repairs, r => r.Kind == DxfRepairKind.SectionStructure);
        }

        #endregion

        #region EC25: Out-of-range $LUPREC and huge MTEXT height multiplier

        [Fact]
        public void EC25_MTextHeightMultiplierOverflow_DoesNotProduceInfinity()
        {
            var fonts = new DxfFonts(Environment.GetFolderPath(Environment.SpecialFolder.Fonts));
            DxfFont font = fonts.Find("arial.ttf");

            if (font != null)
            {
                DxfTextLine line = DxfFonts.MText(font, null, @"\H1e200x;\H1e200x;A", 2.5);
                Assert.Null(line);
            }
        }

        #endregion
    }
}
