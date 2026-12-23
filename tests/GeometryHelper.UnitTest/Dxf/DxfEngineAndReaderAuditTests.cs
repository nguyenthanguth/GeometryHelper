using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfLines;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Regression tests for the Engine and Reader audit findings (package ghdxb).
    /// </summary>
    public class DxfEngineAndReaderAuditTests
    {
        private static readonly Tolerance Tol = Tolerance.Default;

        // --- HIGH #1: LookOf and WithGroup must stop at BodyAt for AcDbEntity common codes ---

        [Fact]
        public void ATableWithByLayerColour_ReadsByLayerNotCellColour_AndSettingColourWritesInAcDbEntity()
        {
            var db = new DxfDatabase("AC1032");
            var table = new DxfTable(GeoPoint3.Origin, 2, 2, 10.0, 20.0);
            table.SetTextString(0, 0, "Hi");
            db.ModelSpace.AppendEntity(table);

            // Real ACAD_TABLE records (e.g. R2004/AutoCAD cell overrides) carry 62 inside AcDbTable while AcDbEntity has no 62 (ByLayer).
            string withCellColour = db.ToText().Replace("100\nAcDbTable\n", "100\nAcDbTable\n 62\n0\n");
            Assert.Contains("100\nAcDbTable\n 62\n0\n", withCellColour);

            var reopened = DxfDatabase.Parse(withCellColour);
            var readTable = reopened.ModelSpace.OfType<DxfTable>().Single();

            Assert.Equal(256, readTable.ColorIndex);

            readTable.ColorIndex = 1;
            Assert.Equal(1, readTable.ColorIndex);

            string record = DxfModel.Records(reopened.ToText()).Single(r => DxfModel.HandleOf(r) == readTable.Handle);
            string[] lines = record.Replace("\r\n", "\n").Split('\n');
            int blockRefMarker = -1;
            int entityColorLine = -1;
            int bodyColorLine = -1;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                string code = lines[i].Trim();
                string value = lines[i + 1].Trim();

                if (code == "100" && value == "AcDbBlockReference" && blockRefMarker < 0)
                {
                    blockRefMarker = i;
                }
                else if (code == "62")
                {
                    if (blockRefMarker < 0 && entityColorLine < 0)
                    {
                        entityColorLine = i;
                    }
                    else if (blockRefMarker >= 0 && bodyColorLine < 0)
                    {
                        bodyColorLine = i;
                    }
                }
            }

            Assert.True(blockRefMarker >= 0);
            Assert.True(entityColorLine >= 0 && entityColorLine < blockRefMarker);
            Assert.Equal("1", lines[entityColorLine + 1].Trim());
            Assert.True(bodyColorLine > blockRefMarker);
            Assert.Equal("0", lines[bodyColorLine + 1].Trim());

            // Group 39 (thickness) lives in the entity's own subclass (AcDbLine) and must still be read and updated.
            var line = new DxfLine(GeoPoint3.Origin, new GeoPoint3(10, 0, 0)) { Thickness = 5.0 };
            reopened.ModelSpace.AppendEntity(line);
            var again = DxfDatabase.Parse(reopened.ToText());
            var readLine = again.ModelSpace.OfType<DxfLine>().Single();
            Assert.Equal(5.0, readLine.Thickness, 12);
            readLine.Thickness = 7.5;
            Assert.Equal(7.5, DxfDatabase.Parse(again.ToText()).ModelSpace.OfType<DxfLine>().Single().Thickness, 12);

            // A non-table entity (LINE) with a late group 62 after 100 AcDbLine keeps AutoCAD 2021's behaviour (reads 9).
            var lineDb = new DxfDatabase("AC1032");
            lineDb.ModelSpace.AppendEntity(new DxfLine(GeoPoint3.Origin, new GeoPoint3(10, 0, 0)));
            string withLateLineColour = lineDb.ToText().Replace("100\nAcDbLine\n", "100\nAcDbLine\n 62\n9\n");
            var lateLine = DxfDatabase.Parse(withLateLineColour).ModelSpace.OfType<DxfLine>().Single();
            Assert.Equal(9, lateLine.ColorIndex);
        }

        // --- HIGH #3: TextDecoding.OfText must escape surrogate pairs in UTF-8 DXF ---

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ParsingR2018TextWithEmoji_EscapesSurrogatePairOnSave(bool withBom)
        {
            var db = new DxfDatabase("AC1032");
            var mtext = new DxfMText { Contents = "MTEXT_BODY_TOKEN", TextHeight = 2.5 };
            db.ModelSpace.AppendEntity(mtext);
            string emoji = char.ConvertFromUtf32(0x1F600);
            string dxfText =
                (withBom ? "\uFEFF" : string.Empty) + db.ToText().Replace("MTEXT_BODY_TOKEN", "Hi" + emoji);

            DxfFile file = DxfFile.Parse(dxfText);
            using (var stream = new MemoryStream())
            {
                file.Save(stream);
                byte[] saved = stream.ToArray();
                string ascii = Encoding.UTF8.GetString(saved);

                // Must not contain raw 4-byte UTF-8 F0 9F 98 80, which AutoCAD 2021 rejects.
                Assert.DoesNotContain(emoji, ascii);
                Assert.Contains("Hi\\U+D83D\\U+DE00", ascii);

                var reopened = DxfDatabase.Parse(ascii);
                var readMtext = reopened.ModelSpace.OfType<DxfMText>().Single();
                Assert.Equal("Hi" + emoji, readMtext.Contents);
            }
        }

        // --- HIGH #5: Unlisted must skip 999 comments between DICTIONARY (3, 350/360) and SORTENTSTABLE (331, 5) ---

        [Fact]
        public void RemovingEntryWith999CommentInDictionaryAndSortentsTable_DropsPairedKeyAndSortHandle()
        {
            string dxf =
                G(0, "SECTION", 2, "HEADER", 9, "$ACADVER", 1, "AC1032", 9, "$HANDSEED", 5, "500", 0, "ENDSEC")
                + G(
                    0,
                    "SECTION",
                    2,
                    "ENTITIES",
                    0,
                    "LINE",
                    5,
                    "100",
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
                    "10",
                    21,
                    "0",
                    31,
                    "0",
                    0,
                    "ENDSEC"
                )
                + G(
                    0,
                    "SECTION",
                    2,
                    "OBJECTS",
                    0,
                    "DICTIONARY",
                    5,
                    "200",
                    100,
                    "AcDbDictionary",
                    3,
                    "MY_REC",
                    999,
                    "comment between key and handle",
                    350,
                    "201",
                    0,
                    "XRECORD",
                    5,
                    "201",
                    330,
                    "200",
                    100,
                    "AcDbXrecord",
                    0,
                    "SORTENTSTABLE",
                    5,
                    "202",
                    100,
                    "AcDbSortentsTable",
                    330,
                    "1F",
                    331,
                    "100",
                    999,
                    "comment between entity and sort handle",
                    5,
                    "100",
                    0,
                    "ENDSEC",
                    0,
                    "EOF"
                );

            DxfFile file = DxfFile.Parse(dxf);
            file.ModelSpace.Remove(file.ModelSpace[0]);
            file.RemoveRecord(file.ObjectItem("201"));

            string saved = file.ToText();
            string dict = DxfModel.Records(saved).Single(r => DxfModel.HandleOf(r) == "200");
            string sort = DxfModel.Records(saved).Single(r => DxfModel.HandleOf(r) == "202");

            Assert.DoesNotContain("MY_REC", dict);
            Assert.DoesNotContain("\n350\n", dict);
            Assert.DoesNotContain("\n331\n", sort);

            // SORTENTSTABLE must keep its own handle 5 = 202, and must NOT retain orphaned sort handle 5 = 100.
            string[] sortLines = sort.Replace("\r\n", "\n").Split('\n');
            int code5Count = 0;
            for (int i = 0; i + 1 < sortLines.Length; i += 2)
            {
                if (sortLines[i].Trim() == "5")
                {
                    code5Count++;
                }
            }

            Assert.Equal(1, code5Count);
        }

        // --- HIGH #11: _nextHandle must not wrap around to 0 when $HANDSEED or handle is FFFFFFFFFFFFFFFF ---

        [Fact]
        public void AddingEntityWhenHandseedOrPointerIsMaxHandle_ThrowsInsteadOfWrappingToZero()
        {
            // A $HANDSEED with no room after it says nothing of the handles there are, and an edit finds its own
            // (DxfSaveLackingFileTests): only a drawing with no handle left in truth has none to give.
            var seedDb = new DxfDatabase("AC1032");
            seedDb.ModelSpace.AppendEntity(new DxfLine(GeoPoint3.Origin, new GeoPoint3(10, 0, 0)));
            var full = DxfDatabase.Parse(
                Regex.Replace(
                    seedDb.ToText(),
                    "(\n  5\r?\n)" + seedDb.ModelSpace.First().Handle + "(?=\r?\n)",
                    "${1}FFFFFFFFFFFFFFFF"
                )
            );
            Assert.Equal("FFFFFFFFFFFFFFFF", full.ModelSpace.First().Handle);

            Assert.Throws<InvalidOperationException>(() =>
                full.ModelSpace.AppendEntity(new DxfLine(GeoPoint3.Origin, new GeoPoint3(10, 0, 0)))
            );

            string maxPointerDxf =
                G(0, "SECTION", 2, "HEADER", 9, "$ACADVER", 1, "AC1032", 9, "$HANDSEED", 5, "200", 0, "ENDSEC")
                + G(
                    0,
                    "SECTION",
                    2,
                    "ENTITIES",
                    0,
                    "LINE",
                    5,
                    "100",
                    330,
                    "FFFFFFFFFFFFFFFF",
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
                    "10",
                    21,
                    "0",
                    31,
                    "0",
                    0,
                    "ENDSEC",
                    0,
                    "EOF"
                );
            DxfFile pointerFile = DxfFile.Parse(maxPointerDxf);
            Assert.Throws<InvalidOperationException>(() =>
                pointerFile.ModelSpace.Add(new GeoLine3(GeoPoint3.Origin, new GeoPoint3(5, 0, 0)))
            );
        }

        // --- HIGH #18: DxfWriter.Add(GeoEllipse2/GeoEllipse3) must reject default (zero radii) ---

        [Fact]
        public void WritingDefaultEllipse2OrEllipse3_ThrowsInsteadOfEmittingNaN()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new DxfWriter().Add(default(GeoEllipse2)));
            Assert.Throws<ArgumentOutOfRangeException>(() => new DxfWriter().Add(default(GeoEllipse3)));
        }

        // --- HIGH #28: DxfFile.AcisData must not overflow 2 * size when group 94 is int.MaxValue ---

        [Fact]
        public void AcisRecordWithHugeSizeGroup94_ReturnsNullWithoutOverflowOrOutOfMemory()
        {
            string dxf =
                G(0, "SECTION", 2, "HEADER", 9, "$ACADVER", 1, "AC1032", 9, "$HANDSEED", 5, "200", 0, "ENDSEC")
                + G(0, "SECTION", 2, "ENTITIES", 0, "ENDSEC")
                + G(
                    0,
                    "SECTION",
                    2,
                    "ACDSDATA",
                    0,
                    "ACDSRECORD",
                    90,
                    "0",
                    2,
                    "AcDbDs::ID",
                    280,
                    "10",
                    320,
                    "100",
                    2,
                    "ASM_Data",
                    280,
                    "15",
                    94,
                    "2147483647",
                    310,
                    "",
                    0,
                    "ENDSEC",
                    0,
                    "EOF"
                );

            DxfFile file = DxfFile.Parse(dxf);
            Assert.Null(file.AcisData("100"));
        }

        // --- MEDIUM #43: SetHeader on empty variable before another variable ---

        [Fact]
        public void SetHeaderOnEmptyHeaderVariable_InsertsGroupsImmediatelyAfterThatVariable()
        {
            string dxf =
                G(
                    0,
                    "SECTION",
                    2,
                    "HEADER",
                    9,
                    "$ACADVER",
                    1,
                    "AC1032",
                    9,
                    "$FOO",
                    9,
                    "$BAR",
                    70,
                    "2",
                    9,
                    "$HANDSEED",
                    5,
                    "200",
                    0,
                    "ENDSEC"
                ) + G(0, "SECTION", 2, "ENTITIES", 0, "ENDSEC", 0, "EOF");

            DxfFile file = DxfFile.Parse(dxf);
            file.SetHeader("$FOO", new[] { new DxfTypedValue(70, "1") });

            Assert.True(file.Header.TryGetValue("$FOO", out IReadOnlyList<DxfTypedValue> foo));
            Assert.Single(foo);
            Assert.Equal("1", foo[0].Value.Trim());

            Assert.True(file.Header.TryGetValue("$HANDSEED", out IReadOnlyList<DxfTypedValue> seed));
            Assert.Single(seed);
            Assert.Equal("200", seed[0].Value.Trim());
        }

        // --- MEDIUM #44: SetExtensionDictionary updating existing handle ---

        [Fact]
        public void SetExtensionDictionary_UpdatesExistingHandleToNewDictionary()
        {
            string dxf =
                G(0, "SECTION", 2, "HEADER", 9, "$ACADVER", 1, "AC1032", 9, "$HANDSEED", 5, "300", 0, "ENDSEC")
                + G(
                    0,
                    "SECTION",
                    2,
                    "ENTITIES",
                    0,
                    "LINE",
                    5,
                    "100",
                    102,
                    "{ACAD_XDICTIONARY",
                    360,
                    "A1",
                    102,
                    "}",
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
                    "10",
                    21,
                    "0",
                    31,
                    "0",
                    0,
                    "ENDSEC",
                    0,
                    "EOF"
                );

            DxfFile file = DxfFile.Parse(dxf);
            DxfItem line = file.ModelSpace[0];
            Assert.Equal("A1", file.ExtensionDictionaryOf(line));

            file.SetExtensionDictionary(line, "B2");
            Assert.Equal("B2", file.ExtensionDictionaryOf(line));
            Assert.DoesNotContain("\nA1\n", file.ToText());
            Assert.Contains("\nB2\n", file.ToText());
        }

        // --- MEDIUM #45: PointedAmong must recognize DIMSTYLE handle (105) and records with 999 before 5 ---

        [Fact]
        public void PointedAmong_HonoursDimStyle105HandleAndRecordsWithCommentBeforeHandle()
        {
            string dxf =
                G(0, "SECTION", 2, "HEADER", 9, "$ACADVER", 1, "AC1032", 9, "$HANDSEED", 5, "300", 0, "ENDSEC")
                + G(
                    0,
                    "SECTION",
                    2,
                    "TABLES",
                    0,
                    "TABLE",
                    2,
                    "DIMSTYLE",
                    5,
                    "A",
                    70,
                    "1",
                    0,
                    "DIMSTYLE",
                    105,
                    "27",
                    100,
                    "AcDbSymbolTableRecord",
                    100,
                    "AcDbDimStyleTableRecord",
                    2,
                    "Standard",
                    340,
                    "100",
                    0,
                    "ENDTAB",
                    0,
                    "ENDSEC"
                )
                + G(0, "SECTION", 2, "ENTITIES", 0, "ENDSEC")
                + G(
                    0,
                    "SECTION",
                    2,
                    "OBJECTS",
                    0,
                    "XRECORD",
                    999,
                    "comment before handle",
                    5,
                    "200",
                    100,
                    "AcDbXrecord",
                    340,
                    "101",
                    0,
                    "ENDSEC",
                    0,
                    "EOF"
                );

            DxfFile file = DxfFile.Parse(dxf);

            // When DIMSTYLE "27" is in recordsAside, its 340 -> "100" must be skipped.
            Dictionary<string, string> skipped = file.PointedAmong(
                new[] { "100", "101" },
                new[] { "27" },
                new string[0],
                out _
            );
            Assert.False(skipped.ContainsKey("100"));
            Assert.True(skipped.TryGetValue("101", out string holder));
            Assert.Equal("200", holder);

            // When DIMSTYLE "27" is NOT aside, its holder handle must be "27" (not empty).
            Dictionary<string, string> kept = file.PointedAmong(new[] { "100" }, new string[0], new string[0], out _);
            Assert.Equal("27", kept["100"]);
        }

        // --- MEDIUM #46: DxfRecovery.ReadEncoding must decode ANSI_1252 bytes 0x80..0x9F via Windows-1252 ---

        [Fact]
        public void RecoveringR2018DxfWithWindows1252Bytes80To9F_DecodesEuroAndEnDash()
        {
            var db = new DxfDatabase("AC1032");
            db.ModelSpace.AppendEntity(
                new DxfDBText
                {
                    Position = GeoPoint3.Origin,
                    TextString = "TOKEN",
                    Height = 2.5,
                }
            );
            byte[] template = Encoding.ASCII.GetBytes(db.ToText());
            byte[] marker = Encoding.ASCII.GetBytes("TOKEN");
            // Windows-1252 bytes: 0x80 (€), 0x96 (–), 0x93 (“), 0x94 (”), 0x99 (™)
            byte[] cp1252 = new byte[] { 0x80, 0x96, 0x93, 0x94, 0x99 };
            int pos = -1;

            for (int i = 0; i <= template.Length - marker.Length; i++)
            {
                bool match = true;
                for (int k = 0; k < marker.Length; k++)
                {
                    if (template[i + k] != marker[k])
                    {
                        match = false;
                        break;
                    }
                }

                if (match)
                {
                    pos = i;
                    break;
                }
            }

            Assert.True(pos >= 0);
            Array.Copy(cp1252, 0, template, pos, cp1252.Length);

            var repairs = new List<DxfRepair>();
            DxfRecovery rec = DxfRecovery.Run(template, template.Length, true, true, repairs);
            string recoveredText = Encoding.UTF8.GetString(rec.Bytes, 0, rec.Length);

            Assert.Contains("\u20AC\u2013\u201C\u201D\u2122", recoveredText);
        }

        // --- MEDIUM #47: DxfRecovery CloseBlocks / Made ---

        [Fact]
        public void RecoveringMissingEndBlkWithReactorsAndPaperSpaceSeqEnd_UsesRealOwnerCopiesPaperFlagAndRespectsFixFalse()
        {
            string dxf =
                G(0, "SECTION", 2, "HEADER", 9, "$ACADVER", 1, "AC1032", 9, "$HANDSEED", 5, "300", 0, "ENDSEC")
                + G(
                    0,
                    "SECTION",
                    2,
                    "BLOCKS",
                    0,
                    "BLOCK",
                    5,
                    "100",
                    102,
                    "{ACAD_REACTORS",
                    330,
                    "999",
                    102,
                    "}",
                    330,
                    "10",
                    100,
                    "AcDbEntity",
                    8,
                    "0",
                    100,
                    "AcDbBlockBegin",
                    2,
                    "B1",
                    70,
                    "0",
                    10,
                    "0",
                    20,
                    "0",
                    30,
                    "0",
                    0,
                    "ENDSEC"
                )
                + G(
                    0,
                    "SECTION",
                    2,
                    "ENTITIES",
                    0,
                    "POLYLINE",
                    5,
                    "101",
                    330,
                    "1F",
                    100,
                    "AcDbEntity",
                    67,
                    "1",
                    8,
                    "0",
                    100,
                    "AcDb2dPolyline",
                    66,
                    "1",
                    0,
                    "VERTEX",
                    5,
                    "102",
                    330,
                    "101",
                    100,
                    "AcDbEntity",
                    67,
                    "1",
                    8,
                    "0",
                    100,
                    "AcDbVertex",
                    100,
                    "AcDb2dVertex",
                    10,
                    "0",
                    20,
                    "0",
                    30,
                    "0",
                    0,
                    "ENDSEC",
                    0,
                    "EOF"
                );
            byte[] bytes = Encoding.UTF8.GetBytes(dxf);

            // (c) Check-only mode (fix == false) must not add synthetic handles to recovery.Handles.
            var checkRepairs = new List<DxfRepair>();
            DxfRecovery checkOnly = DxfRecovery.Run(bytes, bytes.Length, false, false, checkRepairs);
            Assert.Equal(new ulong[] { 0x100, 0x101, 0x102 }, checkOnly.Handles.OrderBy(h => h).ToArray());

            // (a) & (b) Repair mode (fix == true): ENDBLK owner must be "10" (not reactor "999"), SEQEND must carry 67 = 1.
            var fixRepairs = new List<DxfRepair>();
            DxfRecovery fixedRec = DxfRecovery.Run(bytes, bytes.Length, true, false, fixRepairs);
            string repaired = Encoding.UTF8.GetString(fixedRec.Bytes, 0, fixedRec.Length);
            List<string> recs = DxfModel.Records(repaired);

            string endblk = recs.Single(r => r.Split('\n')[1].Trim() == "ENDBLK");
            Assert.Contains("330\n10\n", endblk);
            Assert.DoesNotContain("330\n999\n", endblk);

            string seqend = recs.Single(r => r.Split('\n')[1].Trim() == "SEQEND");
            Assert.Contains(" 67\n1\n", seqend);
        }

        // --- MEDIUM #56: DxfNurbs weights validation, negative weights (AutoCAD parity), EvaluateArriving(Start), and quadrature guards ---

        [Fact]
        public void DxfNurbs_RejectsZeroAndNonFiniteWeights_AcceptsNegativeWeights_AndEvaluateArrivingAtStartIsFinite()
        {
            var points = new[]
            {
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(10, 0, 0),
                new GeoPoint3(20, 10, 0),
                new GeoPoint3(30, 10, 0),
            };
            var clampedKnots = new[] { 0.0, 0.0, 0.0, 0.5, 1.0, 1.0, 1.0 };

            // Zero or non-finite weight must be rejected by constructor (AutoCAD 2021 discards zero weight).
            Assert.Throws<InvalidOperationException>(() =>
                new DxfNurbs(2, clampedKnots, points, new[] { 1.0, 0.0, 1.0, 1.0 })
            );
            Assert.Throws<InvalidOperationException>(() =>
                new DxfNurbs(2, clampedKnots, points, new[] { 1.0, double.NaN, 1.0, 1.0 })
            );
            Assert.Throws<InvalidOperationException>(() =>
                new DxfNurbs(2, clampedKnots, points, new[] { 1.0, double.PositiveInfinity, 1.0, 1.0 })
            );

            // Negative weights are accepted by AutoCAD 2021: verify all-negative (-1,-1,-1,-1) and mixed (1,-1,1,1).
            var cubicPoints = new[]
            {
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(10, 10, 0),
                new GeoPoint3(20, 10, 0),
                new GeoPoint3(30, 0, 0),
            };
            var cubicKnots = new[] { 0.0, 0.0, 0.0, 0.0, 1.0, 1.0, 1.0, 1.0 };

            var allNeg = new DxfNurbs(3, cubicKnots, cubicPoints, new[] { -1.0, -1.0, -1.0, -1.0 });
            allNeg.Evaluate(0.5, out GeoPoint3 mid, out _, out _);
            Assert.True(mid.IsEqualTo(new GeoPoint3(15.0, 7.5, 0.0), Tol));
            Assert.InRange(allNeg.Length, 34.43, 34.44);

            var mixedNeg = new DxfNurbs(3, cubicKnots, cubicPoints, new[] { 1.0, -1.0, 1.0, 1.0 });
            Assert.InRange(mixedNeg.Length, 77.61, 77.62);

            // Extra multiplicity at start: [0, 0, 0, 0, 1, 1, 1] -> u[2] == u[3] == 0, u[4] == 1.
            var extraStartKnots = new[] { 0.0, 0.0, 0.0, 0.0, 1.0, 1.0, 1.0 };
            var nurbs = new DxfNurbs(2, extraStartKnots, points, null);
            nurbs.EvaluateArriving(nurbs.Start, out GeoPoint3 p, out GeoVector3 d1, out GeoVector3 d2);

            Assert.True(Guard.IsFinite(p.X) && Guard.IsFinite(p.Y) && Guard.IsFinite(p.Z));
            Assert.True(Guard.IsFinite(d1.X) && Guard.IsFinite(d1.Y) && Guard.IsFinite(d1.Z));
            Assert.True(Guard.IsFinite(d2.X) && Guard.IsFinite(d2.Y) && Guard.IsFinite(d2.Z));
            Assert.True(p.IsEqualTo(points[1], Tol));
        }

        [Fact]
        public void DxfNurbs_ArcLengthQuadratureTerminatesQuicklyOnNonFiniteSpeedAndTinySpan()
        {
            // Huge finite coordinates whose squared derivative overflows to Infinity (whole - halves == NaN).
            // Without the !Guard.IsFinite guard, IntegrateSpan and Integrate recurse to depth 31 (2^31 calls) and hang.
            var hugePoints = new[]
            {
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(1E200, 0, 0),
                new GeoPoint3(1E200, 1E200, 0),
                new GeoPoint3(0, 1E200, 0),
            };
            var cubicKnots = new[] { 0.0, 0.0, 0.0, 0.0, 1.0, 1.0, 1.0, 1.0 };
            var huge = new DxfNurbs(3, cubicKnots, hugePoints, null);

            double exact = huge.Length;
            double loose = huge.LengthBetween(0.0, 1.0);
            Assert.True(double.IsInfinity(exact) || double.IsNaN(exact));
            Assert.True(double.IsInfinity(loose) || double.IsNaN(loose));

            // 1-ulp knot span where middle == a || middle == b must also terminate immediately with finite length.
            double nextAfterOne = BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(1.0) + 1);
            var tinyKnots = new[] { 1.0, 1.0, 1.0, nextAfterOne, nextAfterOne, nextAfterOne };
            var tinyPoints = new[] { new GeoPoint3(0, 0, 0), new GeoPoint3(10, 5, 0), new GeoPoint3(20, 0, 0) };
            var tiny = new DxfNurbs(2, tinyKnots, tinyPoints, null);
            Assert.True(Guard.IsFinite(tiny.Length) && tiny.Length > 0.0);
            Assert.True(
                Guard.IsFinite(tiny.LengthBetween(1.0, nextAfterOne)) && tiny.LengthBetween(1.0, nextAfterOne) > 0.0
            );
        }

        // --- MEDIUM #58: DxfWriter MTEXT splitting must not split ^^ (0x1E) or UTF-16 surrogate pairs ---

        [Fact]
        public void WritingLongMText_DoesNotSplitRecordSeparatorCaretsOrSurrogatePairs()
        {
            // (a) 248 ASCII chars + 0x1E (encoded as "^^" at indices 248..249) + "A" -> must NOT split between the two carets.
            string withCtrl = new string('a', 248) + "\u001E" + "TAIL";
            var textA = new DxfText(GeoPoint3.Origin, new GeoVector3(0, 0, 1), 2.5, 0.0, withCtrl, isMultiline: true);
            string writtenA = new DxfWriter().Add(textA).ToString();
            string mtextRecA = DxfModel.Records(writtenA).Single(r => r.Split('\n')[1].Trim() == "MTEXT");
            string[] linesA = mtextRecA.Replace("\r\n", "\n").Split('\n');
            string group3A = null;
            string group1A = null;

            for (int i = 0; i + 1 < linesA.Length; i += 2)
            {
                if (linesA[i].Trim() == "3")
                {
                    group3A = linesA[i + 1];
                }
                else if (linesA[i].Trim() == "1")
                {
                    group1A = linesA[i + 1];
                }
            }

            Assert.NotNull(group3A);
            Assert.NotNull(group1A);
            Assert.EndsWith("^^", group3A);
            Assert.Equal("TAIL", group1A);

            // (b) Surrogate pair at index 249 when writing via DxfFile (_sunk != null, letters == true).
            string emoji = char.ConvertFromUtf32(0x1F600);
            string withEmoji = new string('a', 249) + emoji + "end";
            var db = new DxfDatabase("AC1032");
            db.File.ModelSpace.Add(
                new DxfText(GeoPoint3.Origin, new GeoVector3(0, 0, 1), 2.5, 0.0, withEmoji, isMultiline: true)
            );
            string mtextRecB = DxfModel.Records(db.ToText()).Single(r => r.Split('\n')[1].Trim() == "MTEXT");
            string[] linesB = mtextRecB.Replace("\r\n", "\n").Split('\n');
            string group3B = null;
            string group1B = null;

            for (int i = 0; i + 1 < linesB.Length; i += 2)
            {
                if (linesB[i].Trim() == "3")
                {
                    group3B = linesB[i + 1];
                }
                else if (linesB[i].Trim() == "1")
                {
                    group1B = linesB[i + 1];
                }
            }

            Assert.NotNull(group3B);
            Assert.NotNull(group1B);
            Assert.Equal(249, group3B.Length);
            Assert.StartsWith("\\U+D83D\\U+DE00end", group1B);
        }

        // --- MEDIUM #78: DxfFile.AcisData and SetAcisData must scope to ASM_Data property ---

        [Fact]
        public void AcisDataAndSetAcisData_IgnoreNonAsmPropertiesAndNonAsmRecords()
        {
            string dxf =
                G(0, "SECTION", 2, "HEADER", 9, "$ACADVER", 1, "AC1032", 9, "$HANDSEED", 5, "200", 0, "ENDSEC")
                + G(0, "SECTION", 2, "ENTITIES", 0, "ENDSEC")
                + G(
                    0,
                    "SECTION",
                    2,
                    "ACDSDATA",
                    // A non-ASM ACDSRECORD for handle 100 comes first.
                    0,
                    "ACDSRECORD",
                    90,
                    "0",
                    2,
                    "AcDbDs::ID",
                    280,
                    "10",
                    320,
                    "100",
                    2,
                    "AcDbDs::Thumbnail",
                    280,
                    "15",
                    94,
                    "2",
                    310,
                    "CAFE",
                    // The real ASM_Data ACDSRECORD for handle 100 also carries another binary property after ASM_Data.
                    0,
                    "ACDSRECORD",
                    90,
                    "0",
                    2,
                    "AcDbDs::ID",
                    280,
                    "10",
                    320,
                    "100",
                    2,
                    "ASM_Data",
                    280,
                    "15",
                    94,
                    "4",
                    310,
                    "01020304",
                    2,
                    "OtherBinary",
                    280,
                    "15",
                    94,
                    "2",
                    310,
                    "AABB",
                    0,
                    "ENDSEC",
                    0,
                    "EOF"
                );

            DxfFile file = DxfFile.Parse(dxf);
            Assert.Equal(new byte[] { 0x01, 0x02, 0x03, 0x04 }, file.AcisData("100"));

            // Updating SAB must replace the ASM_Data record, leaving the Thumbnail record intact.
            Assert.True(file.SetAcisData("100", new byte[] { 0x10, 0x20, 0x30 }));
            Assert.Equal(new byte[] { 0x10, 0x20, 0x30 }, file.AcisData("100"));
            Assert.Contains("AcDbDs::Thumbnail", file.ToText());
            Assert.Contains("CAFE", file.ToText());
        }

        // --- LOW #94: Erasing BLOCKPROPERTIESTABLE drops AcadBPTGraphNodeId XDATA, and Cache removes deleted node XRECORDs ---

        [Fact]
        public void ErasingBlockPropertiesTableAndParameter_CleansGraphXDataAndStaleCacheEntries()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "DynBox", Origin = GeoPoint3.Origin };
            db.BlockTable.Add(block);
            DxfLine line = new DxfLine(GeoPoint3.Origin, new GeoPoint3(100, 0, 0));
            block.AppendEntity(line);
            DxfBlockLinearParameter width = block.AddLinearParameter(
                "Width",
                string.Empty,
                GeoPoint3.Origin,
                new GeoPoint3(100, 0, 0),
                -10,
                null
            );
            DxfBlockLinearParameter height = block.AddLinearParameter(
                "Height",
                string.Empty,
                GeoPoint3.Origin,
                new GeoPoint3(0, 50, 0),
                10,
                null
            );
            block.AddBlockPropertiesTable(
                new GeoPoint3(0, -20, 0),
                new[] { DxfBlockPropertiesTableColumn.Distance(width) },
                new[] { new DxfBlockPropertiesTableRow(100.0) }
            );

            // Insert and evaluate once so ACAD_ENHANCEDBLOCKDATA caches both Width and Height.
            var insert = new DxfBlockReference(GeoPoint3.Origin, block);
            db.ModelSpace.AppendEntity(insert);
            insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "Width").Value = 120.0;

            DxfDBObject graphBefore = DxfDynamicProperties.Entry(block.ExtensionDictionary, "ACAD_ENHANCEDBLOCK");
            Assert.Contains(graphBefore.XData, v => v.TypeCode == 1001 && v.Value == "AcadBPTGraphNodeId");
            int tableNodeId = int.Parse(
                graphBefore.XData.First(v => v.TypeCode == 1071).Value.Trim(),
                System.Globalization.CultureInfo.InvariantCulture
            );

            // (a) Erase the BLOCKPROPERTIESTABLE -> AcadBPTGraphNodeId XDATA must be removed from ACAD_EVALUATION_GRAPH.
            DxfDynamicBlockWriter.Erase(block, tableNodeId);
            DxfDBObject graphAfter = DxfDynamicProperties.Entry(block.ExtensionDictionary, "ACAD_ENHANCEDBLOCK");
            Assert.DoesNotContain(graphAfter.XData, v => v.TypeCode == 1001 && v.Value == "AcadBPTGraphNodeId");

            // (b) Erase Height parameter, then re-evaluate Width -> stale Height node XRECORD must be removed from ACAD_ENHANCEDBLOCKDATA.
            DxfDBDictionary cacheDict =
                DxfDynamicProperties.Entry(
                    (DxfDBDictionary)
                        DxfDynamicProperties.Entry(
                            (DxfDBDictionary)
                                DxfDynamicProperties.Entry(insert.ExtensionDictionary, "AcDbBlockRepresentation"),
                            "AppDataCache"
                        ),
                    "ACAD_ENHANCEDBLOCKDATA"
                ) as DxfDBDictionary;
            Assert.NotNull(cacheDict);
            string heightId = height.Node.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Assert.True(cacheDict.Contains(heightId));

            DxfDynamicBlockWriter.Erase(block, height.Node);
            insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "Width").Value = 140.0;

            Assert.False(cacheDict.Contains(heightId));
        }

        // --- LOW #96: DxfSupportFiles ReadMlineStyles trailing blank lines & ReadText UTF-8 BOM fallback ---

        [Fact]
        public void SupportFiles_HandlesTrailingBlankLinesInMlnAndSkipsUtf8BomInLatin1Fallback()
        {
            string mln = "MLSTYLE\r\n  2\r\nSTANDARD\r\n 70\r\n0\r\n  3\r\n\r\n 71\r\n0\r\n\r\n\r\n";
            List<List<DxfTypedValue>> styles = DxfSupportFiles.ReadMlineStyles(mln);
            Assert.Single(styles);

            string tempPath = Path.Combine(
                Path.GetTempPath(),
                "ghdxb_bom_latin1_" + Guid.NewGuid().ToString("N") + ".lin"
            );
            try
            {
                // UTF-8 BOM followed by ASCII and Latin-1 0xE9 ('é'), which fails strict UTF-8 decoding.
                byte[] bytes = new byte[] { 0xEF, 0xBB, 0xBF, (byte)'*', (byte)'A', (byte)',', 0xE9 };
                System.IO.File.WriteAllBytes(tempPath, bytes);
                string text = DxfSupportFiles.ReadText(tempPath);
                Assert.Equal("*A,é", text);
            }
            finally
            {
                if (System.IO.File.Exists(tempPath))
                {
                    System.IO.File.Delete(tempPath);
                }
            }
        }

        // --- LOW #97: DxfOleData clamps HIMETRIC to ushort.MaxValue; DxfCompoundFileWriter clamps entry name length ---

        [Fact]
        public void OleStaticPictureClampsHimetricAndCompoundFileClampsEntryNameLength()
        {
            byte[] bmp = new byte[54];
            bmp[0] = (byte)'B';
            bmp[1] = (byte)'M';
            var corners = new[]
            {
                new GeoPoint3(0, 10, 0),
                new GeoPoint3(10, 10, 0),
                new GeoPoint3(10, 0, 0),
                new GeoPoint3(0, 0, 0),
            };
            byte[] binary = DxfOleData.StaticPicture(bmp, corners, 80000, 70000);
            Assert.Equal(ushort.MaxValue, BitConverter.ToUInt16(binary, 98));
            Assert.Equal(ushort.MaxValue, BitConverter.ToUInt16(binary, 100));

            // Directory entry name > 31 UTF-16 chars (> 62 bytes): written name byte length at offset + 64 must be capped at 64.
            string longName = new string('X', 40);
            byte[] cfb = DxfCompoundFileWriter.Write(
                Guid.Empty,
                new[] { new KeyValuePair<string, byte[]>(longName, new byte[] { 1, 2, 3 }) }
            );
            // Directory starts at sector 1 (offset 512 + 512 = 1024); entry 0 is Root Entry, entry 1 is at +128.
            // Find the directory entry starting with UTF-16 "XXXX" and check its cbName field (+64) <= 64.
            int dirOffset = -1;
            byte[] prefix = Encoding.Unicode.GetBytes("XXXX");
            for (int off = 512; off + 128 <= cfb.Length; off += 128)
            {
                if (
                    cfb[off] == prefix[0]
                    && cfb[off + 1] == prefix[1]
                    && cfb[off + 2] == prefix[2]
                    && cfb[off + 3] == prefix[3]
                )
                {
                    dirOffset = off;
                    break;
                }
            }

            Assert.True(dirOffset >= 512);
            ushort nameBytes = BitConverter.ToUInt16(cfb, dirOffset + 64);
            Assert.Equal((ushort)64, nameBytes);
        }

        // --- LOW #106: DxfFile.Audit stops at subclass marker for 8/6, and DxfReader.Units marks negative $INSUNITS unlisted ---

        [Fact]
        public void AuditIgnoresCellLinetypeInsideAcDbTableAndReaderMarksNegativeInsunitsUnlisted()
        {
            var db = new DxfDatabase("AC1032");
            var table = new DxfTable(GeoPoint3.Origin, 2, 2, 10.0, 20.0);
            db.ModelSpace.AppendEntity(table);

            string withBodyLinetype = db.ToText().Replace("100\nAcDbTable\n", "100\nAcDbTable\n  6\nCELL_BORDER_LT\n");
            DxfFile file = DxfFile.Parse(withBodyLinetype);
            DxfItem tableItem = file.ModelSpace.Single(i => i.Type == "ACAD_TABLE");
            DxfFile.Audited audited = file.Audit(tableItem);
            Assert.Null(audited.Linetype);

            string negUnitsDxf = G(
                0,
                "SECTION",
                2,
                "HEADER",
                9,
                "$ACADVER",
                1,
                "AC1032",
                9,
                "$INSUNITS",
                70,
                "-5",
                0,
                "ENDSEC",
                0,
                "SECTION",
                2,
                "ENTITIES",
                0,
                "ENDSEC",
                0,
                "EOF"
            );
            DxfDocument result = DxfReader.Read(
                new MemoryStream(Encoding.UTF8.GetBytes(negUnitsDxf)),
                new DxfReadOptions { ToMillimeters = true }
            );
            Assert.Contains(result.Warnings, w => w.Contains("-5"));
        }
    }
}
