using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using GeometryHelper.UnitTest.Dwg;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Regression tests for DXF version conversion and R12 export issues identified in audit14.
    /// </summary>
    public class DxfVersionConverterAudit14Tests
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
            string objects = null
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

        private static string SaveR12(DxfDatabase database)
        {
            using (var stream = new MemoryStream())
            {
                database.Save(stream, "AC1009");
                return Encoding.GetEncoding(1252).GetString(stream.ToArray());
            }
        }

        #endregion

        #region Row 2: R2004 escape decoding on upgrade to R2007+

        [Fact]
        public void Row02_UpgradingR2004Escapes_DoesNotEmitRawNewlinesOrSurrogatePairs()
        {
            string source = Dxf(
                "AC1018",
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
                    "0.0",
                    20,
                    "0.0",
                    30,
                    "0.0",
                    40,
                    "2.5",
                    1,
                    @"A\U+000AB\U+000DC\M+1000AD\U+D83D\U+DE00E\U+00E9F"
                )
            );

            string converted = DxfVersionConverter.Convert(source, 1032, null);

            // Must still parse as valid DXF without shifted group pairs, encode CR/LF as ^M/^J (as AutoCAD 2021 does),
            // keep UTF-16 surrogates escaped (never raw 4-byte UTF-8), and decode ordinary BMP escapes.
            DxfDatabase parsed = DxfDatabase.Parse(converted);
            DxfDBText text = Assert.Single(parsed.ModelSpace.OfType<DxfDBText>());
            // Check raw DXF group 1 directly in UTF-8 text (DwgAnswerKey decodes Latin-1).
            string[] lines = converted.Replace("\r\n", "\n").Split('\n');
            int at = Array.FindIndex(lines, l => l.StartsWith("A^JB", StringComparison.Ordinal));
            Assert.True(at > 0, "Expected caret-encoded text group 1 in converted DXF.");
            Assert.Equal("1", lines[at - 1].Trim());
            Assert.Equal(@"A^JB^MC^JD\U+D83D\U+DE00EéF", lines[at]);
            Assert.NotNull(text);
        }

        #endregion

        #region Row 4: Unpoint on SORTENTSTABLE, HATCH and ACDBDICTIONARYWDFLT

        [Fact]
        public void Row04_UnpointDroppingEntity_CleansSortentsHatchAndDictionaryWithDefault()
        {
            // A 3DSOLID with a binary ACIS body (handle 500) cannot be downgraded to R2010 when its SAB is missing,
            // so DxfVersionConverter drops it and runs Unpoint on all referencing records.
            string source = Dxf(
                "AC1027",
                entities: G(
                    0,
                    "3DSOLID",
                    5,
                    "500",
                    330,
                    "1F",
                    100,
                    "AcDbEntity",
                    8,
                    "0",
                    100,
                    "AcDbModelerGeometry",
                    290,
                    "1",
                    2,
                    "{00000000-0000-0000-0000-000000000001}"
                )
                    + G(
                        0,
                        "LINE",
                        5,
                        "501",
                        330,
                        "1F",
                        100,
                        "AcDbEntity",
                        8,
                        "0",
                        100,
                        "AcDbLine",
                        10,
                        "0.0",
                        20,
                        "0.0",
                        30,
                        "0.0",
                        11,
                        "10.0",
                        21,
                        "0.0",
                        31,
                        "0.0"
                    )
                    + G(
                        0,
                        "HATCH",
                        5,
                        "502",
                        330,
                        "1F",
                        100,
                        "AcDbEntity",
                        8,
                        "0",
                        100,
                        "AcDbHatch",
                        10,
                        "0.0",
                        20,
                        "0.0",
                        30,
                        "0.0",
                        210,
                        "0.0",
                        220,
                        "0.0",
                        230,
                        "1.0",
                        2,
                        "SOLID",
                        70,
                        "1",
                        71,
                        "1",
                        91,
                        "1",
                        92,
                        "1",
                        93,
                        "1",
                        72,
                        "1",
                        10,
                        "0.0",
                        20,
                        "0.0",
                        11,
                        "10.0",
                        21,
                        "0.0",
                        97,
                        "2",
                        330,
                        "500",
                        330,
                        "501",
                        75,
                        "0",
                        76,
                        "1",
                        98,
                        "0"
                    ),
                objects: G(
                    0,
                    "SORTENTSTABLE",
                    5,
                    "600",
                    330,
                    "1F",
                    100,
                    "AcDbSortentsTable",
                    330,
                    "1F",
                    331,
                    "500",
                    5,
                    "500",
                    331,
                    "501",
                    5,
                    "501"
                )
                    + G(
                        0,
                        "ACDBDICTIONARYWDFLT",
                        5,
                        "601",
                        330,
                        "C",
                        100,
                        "AcDbDictionary",
                        281,
                        "1",
                        3,
                        "Dropped",
                        350,
                        "500",
                        3,
                        "Kept",
                        350,
                        "501",
                        100,
                        "AcDbDictionaryWithDefault",
                        340,
                        "500"
                    )
            );

            string converted = DxfVersionConverter.Convert(source, 1024, null);
            List<DwgAnswerKey.Record> all = Records(converted);

            // SORTENTSTABLE: dropping 331=500 must also drop its paired sort handle 5=500, leaving only 331=501 / 5=501.
            DwgAnswerKey.Record sortents = Assert.Single(all, r => r.Type == "SORTENTSTABLE");
            List<KeyValuePair<int, string>> sortBody = sortents.Groups.SkipWhile(g => g.Key != 100).Skip(2).ToList();
            Assert.Equal(2, sortBody.Count);
            Assert.Equal(331, sortBody[0].Key);
            Assert.Equal("501", sortBody[0].Value.Trim());
            Assert.Equal(5, sortBody[1].Key);
            Assert.Equal("501", sortBody[1].Value.Trim());

            // HATCH: dropping 330=500 must decrement group 97 from 2 to 1.
            DwgAnswerKey.Record hatch = Assert.Single(all, r => r.Type == "HATCH");
            Assert.Equal("1", hatch.Groups.Single(g => g.Key == 97).Value.Trim());

            // ACDBDICTIONARYWDFLT: dropping default 340=500 must re-point 340 to remaining entry 501 (never omit 340).
            DwgAnswerKey.Record dict = Assert.Single(all, r => r.Type == "ACDBDICTIONARYWDFLT");
            KeyValuePair<int, string> def = Assert.Single(dict.Groups, g => g.Key == 340);
            Assert.Equal("501", def.Value.Trim());
        }

        #endregion

        #region Row 6: R12 anonymous block name collision with dynamic block

        [Fact]
        public void Row06_R12DynamicBlockAndMText_DoNotCollideOnAnonymousBlockName()
        {
            DxfDatabase database = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);

            // Add a dynamic block (no *U blocks exist yet) and an MTEXT that R12 breaks into a *U block.
            var door = new DxfBlockTableRecord { Name = "Door" };
            database.BlockTable.Add(door);
            door.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));
            door.AddLinearParameter(
                "Width",
                "Width",
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(10, 0, 0),
                5.0,
                DxfBlockParameterValueSet.Increments(10, 300, 10)
            );

            database.ModelSpace.AppendEntity(
                new DxfMText
                {
                    Location = new GeoPoint3(0, 0, 0),
                    TextHeight = 2.5,
                    Contents = "Hello",
                    Attachment = DxfAttachmentPoint.TopLeft,
                }
            );

            string r12 = SaveR12(database);
            List<string> blockNames = Records(r12)
                .Where(r => r.Section == "BLOCKS" && r.Type == "BLOCK")
                .Select(r => r.Groups.First(g => g.Key == 2).Value)
                .ToList();

            Assert.Equal(blockNames.Count, blockNames.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        }

        #endregion

        #region Row 7: R12 Paper Space ELLIPSE/SPLINE retains 67=1

        [Fact]
        public void Row07_R12PaperSpaceEllipseAndSpline_KeepPaperSpaceFlag67()
        {
            DxfDatabase database = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            var ellipse = new DxfEllipse(
                new GeoPoint3(10, 10, 0),
                new GeoVector3(0, 0, 1),
                new GeoVector3(20, 0, 0),
                0.5,
                0.0,
                2.0 * Math.PI
            );
            database.PaperSpace.AppendEntity(ellipse);

            string r12 = SaveR12(database);
            DwgAnswerKey.Record poly = Assert.Single(Records(r12), r =>
                r.Section == "ENTITIES"
                && r.Type == "POLYLINE"
                && r.Groups.Any(g => g.Key == 5 && g.Value.Trim() == ellipse.Handle)
            );
            Assert.Contains(poly.Groups, g => g.Key == 67 && g.Value.Trim() == "1");
        }

        #endregion

        #region Row 8: R12 APPID length/clean, missing ACAD, duplicate 1001 ACAD

        [Fact]
        public void Row08_R12LongAppIdMissingAcadAndBoundaryWithAcadXData_AreValid()
        {
            const string longApp = "ACAD_DSTYLE_DIMARC_LENGTH_SYMBOL";
            DxfDatabase database = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);

            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0));
            database.ModelSpace.AppendEntity(line);
            line.XData = new[] { new DxfTypedValue(1001, longApp), new DxfTypedValue(1000, "tag") };

            // Circle already has 1001 ACAD XDATA and is the boundary of an associative pattern hatch.
            var circle = new DxfCircle(new GeoPoint3(50, 50, 0), new GeoVector3(0, 0, 1), 10.0);
            database.ModelSpace.AppendEntity(circle);
            circle.XData = new[] { new DxfTypedValue(1001, "ACAD"), new DxfTypedValue(1000, "MY_TAG") };

            var hatch = new DxfHatch { Associative = true };
            hatch.SetHatchPattern(DxfHatchPatternType.PreDefined, "ANSI31");
            hatch.SetPatternDefinitions(new[] { new DxfPatternDefinition(0.0, 0.0, 0.0, 0.0, 2.0, null) });
            hatch.AppendLoop(
                DxfHatchLoopTypes.External,
                new[] { new GeoPoint2(40, 40), new GeoPoint2(60, 40), new GeoPoint2(60, 60), new GeoPoint2(40, 60) },
                new double[4]
            );
            database.ModelSpace.AppendEntity(hatch);
            // Attach source boundary handle 330 to the circle on the hatch so it is associative in DXF.
            string dxfText = database.ToText();
            int hatchAt = dxfText.LastIndexOf("HATCH\n", StringComparison.Ordinal);
            if (hatchAt < 0)
            {
                hatchAt = dxfText.LastIndexOf("HATCH\r\n", StringComparison.Ordinal);
            }

            Assert.True(hatchAt >= 0);
            var rx97 = new System.Text.RegularExpressions.Regex(@"(?m)^\s*97\r?\n\s*0\r?\n");
            System.Text.RegularExpressions.Match m97 = rx97.Match(dxfText, hatchAt);
            Assert.True(m97.Success);
            dxfText =
                dxfText.Substring(0, m97.Index)
                + " 97\n        1\n330\n"
                + circle.Handle
                + "\n"
                + dxfText.Substring(m97.Index + m97.Length);
            // Ensure hatch is associative (71=1) in DXF text.
            var rx71 = new System.Text.RegularExpressions.Regex(@"(?m)^(\s*71\r?\n)\s*0(\r?\n)");
            System.Text.RegularExpressions.Match m71 = rx71.Match(dxfText, hatchAt);
            if (m71.Success)
            {
                dxfText =
                    dxfText.Substring(0, m71.Index)
                    + m71.Groups[1].Value
                    + "     1"
                    + m71.Groups[2].Value
                    + dxfText.Substring(m71.Index + m71.Length);
            }

            // Remove ACAD from APPID table to verify R12 ensures ACAD is registered when emitting 1001 ACAD.
            string withoutAcad = System.Text.RegularExpressions.Regex.Replace(
                dxfText,
                @"(?s)  0\r?\nAPPID\r?\n(?:(?!  0\r?\n).)*?  2\r?\nACAD\r?\n(?:(?!  0\r?\n).)*?(?=  0\r?\n)",
                string.Empty
            );
            DxfDatabase stripped = DxfDatabase.Parse(withoutAcad);

            string r12 = SaveR12(stripped);
            List<DwgAnswerKey.Record> all = Records(r12);

            // (a) APPID table entry and 1001 shortened to 26 chars (as AutoCAD 2021 writes).
            List<string> appIds = all.Where(r => r.Section == "TABLES" && r.Type == "APPID")
                .Select(r => r.Groups.First(g => g.Key == 2).Value)
                .ToList();
            Assert.Contains("ACAD_DSTYLE_DIMARC_LENGTH_", appIds);
            Assert.DoesNotContain(longApp, appIds);

            DwgAnswerKey.Record r12Line = Assert.Single(all, r =>
                r.Section == "ENTITIES"
                && r.Type == "LINE"
                && r.Groups.Any(g => g.Key == 5 && g.Value.Trim() == line.Handle)
            );
            Assert.Contains(r12Line.Groups, g => g.Key == 1001 && g.Value == "ACAD_DSTYLE_DIMARC_LENGTH_");

            // (b) ACAD is ensured in the APPID table when 1001 ACAD is emitted.
            Assert.Contains("ACAD", appIds);

            // (c) Boundary circle merges ASC_BOUNDS into existing 1001 ACAD instead of emitting duplicate 1001 ACAD.
            DwgAnswerKey.Record r12Circle = Assert.Single(all, r =>
                r.Section == "ENTITIES"
                && r.Type == "CIRCLE"
                && r.Groups.Any(g => g.Key == 5 && g.Value.Trim() == circle.Handle)
            );
            Assert.Single(r12Circle.Groups, g => g.Key == 1001 && g.Value == "ACAD");
            Assert.Contains(r12Circle.Groups, g => g.Key == 1000 && g.Value == "MY_TAG");
            Assert.Contains(r12Circle.Groups, g => g.Key == 1000 && g.Value == "ASC_BOUNDS");
        }

        #endregion

        #region Row 9: AcDbVisualStyle true-color codes 422 and 423 stripped in R2000

        [Fact]
        public void Row09_VisualStyleGoingToR2000_StripsTrueColorCodes422And423()
        {
            string r2007Style = Dxf(
                "AC1021",
                objects: G(
                    0,
                    "VISUALSTYLE",
                    5,
                    "200",
                    330,
                    "10",
                    100,
                    "AcDbVisualStyle",
                    2,
                    "Custom",
                    70,
                    "0",
                    71,
                    "1",
                    72,
                    "1",
                    73,
                    "0",
                    90,
                    "0",
                    40,
                    "-0.6",
                    41,
                    "-30.0",
                    62,
                    "5",
                    63,
                    "7",
                    421,
                    "16777215",
                    74,
                    "1",
                    91,
                    "0",
                    64,
                    "1",
                    422,
                    "16711680",
                    65,
                    "2",
                    423,
                    "65280",
                    75,
                    "0",
                    175,
                    "0",
                    42,
                    "1.0",
                    92,
                    "0",
                    66,
                    "3",
                    424,
                    "255",
                    43,
                    "1.0",
                    76,
                    "1",
                    77,
                    "1",
                    78,
                    "0",
                    67,
                    "4",
                    425,
                    "123456",
                    79,
                    "0",
                    170,
                    "0",
                    171,
                    "0",
                    290,
                    "0",
                    174,
                    "0",
                    93,
                    "0",
                    44,
                    "1.0",
                    173,
                    "0",
                    291,
                    "0",
                    45,
                    "0.0"
                )
            );

            string r2000 = DxfVersionConverter.Convert(r2007Style, 1015, null);
            DwgAnswerKey.Record vs = Assert.Single(Records(r2000), r => r.Type == "VISUALSTYLE");
            Assert.DoesNotContain(vs.Groups, g => g.Key >= 421 && g.Key <= 425);
        }

        #endregion

        #region Row 10: NewHandle / NewHandles with lagging or zero $HANDSEED

        [Fact]
        public void Row10_NewHandleWithLaggingOrZeroHandSeed_DoesNotCollideWithExistingHandles()
        {
            // View style in R2018 going down to R2013 allocates two new handles (DICTIONARY + XRECORD).
            // Set $HANDSEED to 10 while an existing record has handle 500.
            string source = Dxf(
                "AC1032",
                header: G(9, "$HANDSEED", 5, "10"),
                objects: G(
                    0,
                    "ACDBDETAILVIEWSTYLE",
                    5,
                    "500",
                    330,
                    "10",
                    100,
                    "AcDbModelDocViewStyle",
                    70,
                    "0",
                    300,
                    "Metric",
                    90,
                    "0",
                    100,
                    "AcDbDetailViewStyle"
                )
            );

            string converted = DxfVersionConverter.Convert(source, 1027, null);
            List<DwgAnswerKey.Record> objects = Records(converted).Where(r => r.Section == "OBJECTS").ToList();
            List<string> handles = objects.Select(r => r.Groups.First(g => g.Key == 5).Value.Trim()).ToList();

            Assert.Equal(3, handles.Count);
            Assert.Equal(handles.Count, handles.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.All(handles.Where(h => !string.Equals(h, "500", StringComparison.OrdinalIgnoreCase)), h =>
                Assert.True(ulong.Parse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture) > 0x500UL)
            );
        }

        #endregion

        #region Row 12: Long table cell text (>250 chars) with 303/302 and 2/1 chunks

        [Fact]
        public void Row12_TableWithLongTextInR2004GoingUpToR2018_StaysATableWithFullText()
        {
            // AutoCAD 2021's own R2004 DXF of a table with 251-, 500- and 600-character cells (chunked as 2 + 1 in TABLECONTENT).
            string r2004 = Encoding.UTF8.GetString(DwgAnswerKey.Key("tlong_AC1018"));
            string r2018 = DxfVersionConverter.Convert(r2004, 1032, null);

            List<DwgAnswerKey.Record> all = Records(r2018);
            Assert.Single(all, r => r.Section == "ENTITIES" && r.Type == "ACAD_TABLE");

            // Every long cell in TABLECONTENT must keep both its 2+1 chunks and its 303+302 chunks.
            DwgAnswerKey.Record content = Assert.Single(all, r => r.Type == "TABLECONTENT");
            Assert.Contains(content.Groups, g => g.Key == 2 && g.Value.Length == 250);
            Assert.Contains(content.Groups, g => g.Key == 303 && g.Value.Length == 250);
        }

        [Fact]
        public void Row12_GeneralCellWith303ChunksGoingDownToR2004_PreservesAllChunks()
        {
            string part1 = new string('A', 250);
            string part2 = new string('B', 60);

            // Build a focused R2018 table+TABLECONTENT with a type-512 general cell having 303+302.
            string minimal = Dxf(
                "AC1032",
                header: G(9, "$HANDSEED", 5, "1000"),
                entities: G(
                    0,
                    "ACAD_TABLE",
                    5,
                    "200",
                    102,
                    "{ACAD_XDICTIONARY",
                    360,
                    "201",
                    102,
                    "}",
                    330,
                    "1F",
                    100,
                    "AcDbEntity",
                    8,
                    "0",
                    100,
                    "AcDbBlockReference",
                    2,
                    "*T1",
                    10,
                    "0.0",
                    20,
                    "0.0",
                    30,
                    "0.0",
                    100,
                    "AcDbTable",
                    280,
                    "0",
                    342,
                    "10",
                    343,
                    "11",
                    11,
                    "1.0",
                    21,
                    "0.0",
                    31,
                    "0.0",
                    90,
                    "22",
                    91,
                    "1",
                    92,
                    "1",
                    93,
                    "0",
                    94,
                    "0",
                    95,
                    "0",
                    96,
                    "0",
                    141,
                    "9.0",
                    142,
                    "30.0",
                    171,
                    "1",
                    172,
                    "0",
                    173,
                    "0",
                    174,
                    "0",
                    175,
                    "0",
                    176,
                    "0",
                    91,
                    "0",
                    178,
                    "0",
                    145,
                    "0.0",
                    301,
                    "CELL_VALUE",
                    93,
                    "5",
                    90,
                    "512",
                    94,
                    "0",
                    300,
                    "",
                    303,
                    part1,
                    302,
                    part2,
                    304,
                    "ACVALUE_END"
                ),
                objects: G(
                    0,
                    "DICTIONARY",
                    5,
                    "201",
                    330,
                    "200",
                    100,
                    "AcDbDictionary",
                    280,
                    "1",
                    281,
                    "1",
                    3,
                    "ACAD_XREC_ROUNDTRIP",
                    360,
                    "202"
                )
                    + G(
                        0,
                        "XRECORD",
                        5,
                        "202",
                        330,
                        "201",
                        100,
                        "AcDbXrecord",
                        280,
                        "1",
                        102,
                        "ACAD_ROUNDTRIP_2008_TABLE_ENTITY",
                        360,
                        "203"
                    )
                    + G(
                        0,
                        "TABLECONTENT",
                        5,
                        "203",
                        330,
                        "202",
                        100,
                        "AcDbLinkedData",
                        100,
                        "AcDbLinkedTableData",
                        300,
                        "VALUE",
                        93,
                        "5",
                        90,
                        "512",
                        94,
                        "0",
                        300,
                        "",
                        303,
                        part1,
                        302,
                        part2,
                        304,
                        "ACVALUE_END",
                        309,
                        "CELLCONTENT_END"
                    )
            );

            string r2004 = DxfVersionConverter.Convert(minimal, 1018, null);
            List<DwgAnswerKey.Record> all = Records(r2004);
            DwgAnswerKey.Record table = Assert.Single(all, r => r.Type == "ACAD_TABLE");

            // In ACAD_TABLE (R2004 form), the cell text must have all 310 chars (chunked 3 + 1), not truncated to 60 chars.
            string tableCellText = string.Concat(
                table.Groups.SkipWhile(g => g.Key != 171).Where(g => g.Key == 3 || g.Key == 1).Select(g => g.Value)
            );
            Assert.Equal(part1 + part2, tableCellText);

            // In TABLECONTENT (R2004 form), the type 512 VALUE must preserve both chunks (2 + 1).
            DwgAnswerKey.Record content = Assert.Single(all, r => r.Type == "TABLECONTENT");
            string contentValueText = string.Concat(
                content
                    .Groups.SkipWhile(g => !(g.Key == 300 && g.Value == "VALUE"))
                    .Where(g => g.Key == 2 || g.Key == 1)
                    .Select(g => g.Value)
            );
            Assert.Equal(part1 + part2, contentValueText);
        }

        #endregion

        #region Row 48: VisualStyle and ViewStyle ForgetDictionary preserves user entries

        [Fact]
        public void Row48_UpgradingVisualStyleWithUserExtensionDictionary_PreservesUserEntries()
        {
            // R2007 visual style whose extension dictionary holds both ACAD_XREC_ROUNDTRIP and a user XRECORD (700).
            string source = Dxf(
                "AC1021",
                objects: G(
                    0,
                    "VISUALSTYLE",
                    5,
                    "200",
                    102,
                    "{ACAD_XDICTIONARY",
                    360,
                    "201",
                    102,
                    "}",
                    330,
                    "10",
                    100,
                    "AcDbVisualStyle",
                    2,
                    "Custom",
                    70,
                    "0",
                    71,
                    "1",
                    72,
                    "1",
                    73,
                    "0",
                    90,
                    "0",
                    40,
                    "-0.6",
                    41,
                    "-30.0",
                    62,
                    "5",
                    63,
                    "7",
                    74,
                    "1",
                    91,
                    "0",
                    64,
                    "1",
                    65,
                    "2",
                    75,
                    "0",
                    175,
                    "0",
                    42,
                    "1.0",
                    92,
                    "0",
                    66,
                    "3",
                    43,
                    "1.0",
                    76,
                    "1",
                    77,
                    "1",
                    78,
                    "0",
                    67,
                    "4",
                    79,
                    "0",
                    170,
                    "0",
                    171,
                    "0",
                    290,
                    "0",
                    174,
                    "0",
                    93,
                    "0",
                    44,
                    "1.0",
                    173,
                    "0",
                    291,
                    "0",
                    45,
                    "0.0"
                )
                    + G(
                        0,
                        "DICTIONARY",
                        5,
                        "201",
                        330,
                        "200",
                        100,
                        "AcDbDictionary",
                        280,
                        "1",
                        281,
                        "1",
                        3,
                        "MY_APP",
                        360,
                        "700",
                        3,
                        "ACAD_XREC_ROUNDTRIP",
                        360,
                        "202"
                    )
                    + G(0, "XRECORD", 5, "202", 330, "201", 100, "AcDbXrecord", 280, "1")
                    + G(0, "XRECORD", 5, "700", 330, "201", 100, "AcDbXrecord", 280, "1", 1, "KeepMe")
            );

            string converted = DxfVersionConverter.Convert(source, 1032, null);
            List<DwgAnswerKey.Record> all = Records(converted);

            // User XRECORD 700 and dictionary 201 must survive; ACAD_XREC_ROUNDTRIP (202) is removed.
            Assert.Contains(all, r => r.Type == "XRECORD" && r.Groups.Any(g => g.Key == 5 && g.Value.Trim() == "700"));
            Assert.DoesNotContain(all, r =>
                r.Type == "XRECORD" && r.Groups.Any(g => g.Key == 5 && g.Value.Trim() == "202")
            );
            DwgAnswerKey.Record dict = Assert.Single(all, r => r.Type == "DICTIONARY");
            Assert.Contains(dict.Groups, g => g.Key == 3 && g.Value == "MY_APP");
            Assert.DoesNotContain(dict.Groups, g => g.Key == 3 && g.Value == "ACAD_XREC_ROUNDTRIP");
            DwgAnswerKey.Record vs = Assert.Single(all, r => r.Type == "VISUALSTYLE");
            Assert.Contains(vs.Groups, g => g.Key == 102 && g.Value == "{ACAD_XDICTIONARY");
        }

        #endregion

        #region Row 49: R12 HATCH spline edge with 97=0, pre-R2010 spline edge, and negative counts

        [Fact]
        public void Row49_R12HatchWithSplineEdgeHavingZeroFitPoints_EmitsR14HatchData()
        {
            DxfDatabase database = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            string baseText = database.ToText();

            // Insert an R2018 HATCH with a spline edge having 97=0 (no tangents) followed by loop source count 97=0.
            string hatch = G(
                0,
                "HATCH",
                5,
                "F80",
                330,
                "1F",
                100,
                "AcDbEntity",
                8,
                "0",
                100,
                "AcDbHatch",
                10,
                "0.0",
                20,
                "0.0",
                30,
                "0.0",
                210,
                "0.0",
                220,
                "0.0",
                230,
                "1.0",
                2,
                "_U",
                70,
                "0",
                71,
                "0",
                91,
                "1",
                92,
                "1",
                93,
                "1",
                72,
                "4",
                94,
                "3",
                73,
                "0",
                74,
                "0",
                95,
                "8",
                96,
                "4",
                40,
                "0.0",
                40,
                "0.0",
                40,
                "0.0",
                40,
                "0.0",
                40,
                "1.0",
                40,
                "1.0",
                40,
                "1.0",
                40,
                "1.0",
                10,
                "0.0",
                20,
                "0.0",
                10,
                "20.0",
                20,
                "0.0",
                10,
                "20.0",
                20,
                "20.0",
                10,
                "0.0",
                20,
                "0.0",
                97,
                "0",
                97,
                "0",
                75,
                "1",
                76,
                "0",
                52,
                "0.0",
                41,
                "1.0",
                77,
                "0",
                78,
                "1",
                53,
                "0.0",
                43,
                "0.0",
                44,
                "0.0",
                45,
                "0.0",
                46,
                "2.0",
                79,
                "0",
                98,
                "1",
                10,
                "10.0",
                20,
                "5.0"
            );

            int entEnd = baseText.IndexOf("ENTITIES", StringComparison.Ordinal);
            int endSec = baseText.IndexOf("ENDSEC", entEnd, StringComparison.Ordinal);
            int zeroBeforeEndSec = baseText.LastIndexOf("0", endSec, StringComparison.Ordinal);
            string withHatch = baseText.Insert(zeroBeforeEndSec, hatch);
            withHatch = withHatch
                .Replace("$HANDSEED\n  5\n", "$HANDSEED\n  5\n1")
                .Replace("$HANDSEED\r\n  5\r\n", "$HANDSEED\r\n  5\r\n1");

            string r12 = SaveR12(DxfDatabase.Parse(withHatch));
            DwgAnswerKey.Record insert = Assert.Single(Records(r12), r =>
                r.Section == "ENTITIES"
                && r.Type == "INSERT"
                && r.Groups.Any(g => g.Key == 5 && g.Value.Trim() == "F80")
            );
            Assert.Contains(insert.Groups, g => g.Key == 1000 && g.Value == "R14_HATCH_DATA");
        }

        [Fact]
        public void Row49_R12HatchWithNegativeSourceOrSeedCount_DoesNotThrow()
        {
            DxfDatabase database = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            string baseText = database.ToText();

            string badHatch = G(
                0,
                "HATCH",
                5,
                "F81",
                330,
                "1F",
                100,
                "AcDbEntity",
                8,
                "0",
                100,
                "AcDbHatch",
                10,
                "0.0",
                20,
                "0.0",
                30,
                "0.0",
                210,
                "0.0",
                220,
                "0.0",
                230,
                "1.0",
                2,
                "_U",
                70,
                "0",
                71,
                "0",
                91,
                "1",
                92,
                "1",
                93,
                "4",
                72,
                "1",
                10,
                "0.0",
                20,
                "0.0",
                11,
                "10.0",
                21,
                "0.0",
                72,
                "1",
                10,
                "10.0",
                20,
                "0.0",
                11,
                "10.0",
                21,
                "10.0",
                72,
                "1",
                10,
                "10.0",
                20,
                "10.0",
                11,
                "0.0",
                21,
                "10.0",
                72,
                "1",
                10,
                "0.0",
                20,
                "10.0",
                11,
                "0.0",
                21,
                "0.0",
                97,
                "-1",
                75,
                "1",
                76,
                "0",
                52,
                "0.0",
                41,
                "1.0",
                77,
                "0",
                78,
                "1",
                53,
                "0.0",
                43,
                "0.0",
                44,
                "0.0",
                45,
                "0.0",
                46,
                "2.0",
                79,
                "0",
                98,
                "-1"
            );

            int entEnd = baseText.IndexOf("ENTITIES", StringComparison.Ordinal);
            int endSec = baseText.IndexOf("ENDSEC", entEnd, StringComparison.Ordinal);
            int zeroBeforeEndSec = baseText.LastIndexOf("0", endSec, StringComparison.Ordinal);
            string withHatch = baseText.Insert(zeroBeforeEndSec, badHatch);

            string r12 = SaveR12(DxfDatabase.Parse(withHatch));
            Assert.NotEmpty(r12);
        }

        #endregion

        #region Row 50: ACDBASSOCACTION version 2 <-> 1 conversion

        [Fact]
        public void Row50_AcDbAssocAction_ConvertsBetweenVersion2AndVersion1()
        {
            string r2018 = Dxf(
                "AC1032",
                objects: G(
                    0,
                    "ACDBASSOCACTION",
                    5,
                    "300",
                    330,
                    "200",
                    100,
                    "AcDbAssocAction",
                    90,
                    "2",
                    90,
                    "0",
                    330,
                    "200",
                    360,
                    "301",
                    90,
                    "1",
                    90,
                    "1",
                    90,
                    "1",
                    360,
                    "302",
                    90,
                    "0",
                    90,
                    "0",
                    90,
                    "0",
                    90,
                    "0"
                )
            );

            string r2010 = DxfVersionConverter.Convert(r2018, 1024, null);
            DwgAnswerKey.Record down = Assert.Single(Records(r2010), r => r.Type == "ACDBASSOCACTION");
            List<KeyValuePair<int, string>> downBody = down.Groups.SkipWhile(g => g.Key != 100).Skip(1).ToList();
            Assert.Equal("1", downBody[0].Value.Trim());
            Assert.Equal(8, downBody.Count);

            string back = DxfVersionConverter.Convert(r2010, 1032, null);
            DwgAnswerKey.Record up = Assert.Single(Records(back), r => r.Type == "ACDBASSOCACTION");
            List<KeyValuePair<int, string>> upBody = up.Groups.SkipWhile(g => g.Key != 100).Skip(1).ToList();
            Assert.Equal("2", upBody[0].Value.Trim());
            Assert.Equal(12, upBody.Count);
        }

        #endregion

        #region Row 52: TABLESTYLE StyleUp with 2 or 4 cell styles and proper XRECORD drop

        [Fact]
        public void Row52_TableStyleUpWithTwoCellStyles_MapsRowFormatsInForwardOrderAndDropsXRecord()
        {
            string source = Dxf(
                "AC1018",
                objects: G(
                    0,
                    "TABLESTYLE",
                    5,
                    "400",
                    102,
                    "{ACAD_XDICTIONARY",
                    360,
                    "401",
                    102,
                    "}",
                    330,
                    "10",
                    100,
                    "AcDbTableStyle",
                    3,
                    "TwoStyles",
                    70,
                    "0",
                    71,
                    "0",
                    40,
                    "0.06",
                    41,
                    "0.06",
                    280,
                    "0",
                    281,
                    "0",
                    7,
                    "Standard",
                    140,
                    "2.5",
                    170,
                    "5",
                    62,
                    "0",
                    63,
                    "7",
                    283,
                    "0",
                    7,
                    "Standard",
                    140,
                    "3.5",
                    170,
                    "5",
                    62,
                    "0",
                    63,
                    "7",
                    283,
                    "0"
                )
                    + G(
                        0,
                        "DICTIONARY",
                        5,
                        "401",
                        330,
                        "400",
                        100,
                        "AcDbDictionary",
                        280,
                        "1",
                        281,
                        "1",
                        3,
                        "ACAD_XREC_ROUNDTRIP",
                        360,
                        "402"
                    )
                    + G(
                        0,
                        "XRECORD",
                        5,
                        "402",
                        330,
                        "401",
                        100,
                        "AcDbXrecord",
                        280,
                        "1",
                        102,
                        "ACAD_ROUNDTRIP_PRE2007_TABLESTYLE",
                        90,
                        "1",
                        91,
                        "0",
                        1,
                        "%lu2",
                        92,
                        "2",
                        93,
                        "0",
                        2,
                        "%lu4",
                        94,
                        "4",
                        95,
                        "0",
                        3,
                        "%tc1"
                    )
                    + G(0, "XRECORD", 5, "403", 330, "10", 100, "AcDbXrecord", 280, "1", 330, "402")
            );

            string r2018 = DxfVersionConverter.Convert(source, 1032, null);
            List<DwgAnswerKey.Record> all = Records(r2018);

            // First 283 must receive row 0 format ("%lu2", 90=1), second 283 row 1 format ("%lu4", 90=2).
            DwgAnswerKey.Record style = Assert.Single(all, r => r.Type == "TABLESTYLE");
            List<string> formats = style.Groups.Where(g => g.Key == 1).Select(g => g.Value).ToList();
            Assert.Equal(new[] { "%lu2", "%lu4" }, formats);

            // Pointer 330=402 in record 403 must be cleaned because 402 was dropped through Drop().
            DwgAnswerKey.Record watcher = Assert.Single(all, r =>
                r.Type == "XRECORD" && r.Groups.Any(g => g.Key == 5 && g.Value.Trim() == "403")
            );
            Assert.DoesNotContain(watcher.Groups, g => g.Key == 330 && g.Value.Trim() == "402");
        }

        #endregion

        #region Row 53: Regions null handle, StoredSab ASM_Data scoping/hex validation, DateDown/WithWeekday bad hex

        [Fact]
        public void Row53_InvalidHexInDateDownAndAcdsRecord_DoesNotThrow()
        {
            string badHex = "ZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZ";
            Assert.Equal(badHex, DxfVersionConverter.DateDown(badHex, TimeZoneInfo.Utc));

            // R2018 REGION pointing to an ACDSRECORD whose ASM_Data has invalid hex must not throw FormatException.
            string r2018 = Dxf(
                    "AC1032",
                    entities: G(
                        0,
                        "REGION",
                        5,
                        "500",
                        330,
                        "1F",
                        100,
                        "AcDbEntity",
                        8,
                        "0",
                        100,
                        "AcDbModelerGeometry",
                        290,
                        "1",
                        2,
                        "{00000000-0000-0000-0000-000000000001}"
                    )
                )
                .Replace(
                    "  0\nEOF\n",
                    G(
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
                        "500",
                        2,
                        "OtherProp",
                        280,
                        "15",
                        94,
                        "2",
                        310,
                        "CAFE",
                        2,
                        "ASM_Data",
                        280,
                        "15",
                        94,
                        "2",
                        310,
                        "ZZZZ",
                        0,
                        "ENDSEC",
                        0,
                        "EOF"
                    )
                );

            string r2010 = DxfVersionConverter.Convert(r2018, 1024, null);
            Assert.NotEmpty(r2010);
        }

        #endregion

        #region Row 54: MTEXT ColumnsUp respects group 50 rotation angle when 11/21/31 is absent

        [Fact]
        public void Row54_MTextColumnsUpWithRotation50AndNoDirection11_PreservesRotation()
        {
            string r2010 = Dxf(
                "AC1024",
                entities: G(
                    0,
                    "MTEXT",
                    5,
                    "600",
                    330,
                    "1F",
                    100,
                    "AcDbEntity",
                    8,
                    "0",
                    100,
                    "AcDbMText",
                    10,
                    "0.0",
                    20,
                    "0.0",
                    30,
                    "0.0",
                    40,
                    "2.5",
                    41,
                    "10.0",
                    46,
                    "20.0",
                    71,
                    "1",
                    72,
                    "5",
                    1,
                    "Hello",
                    50,
                    "90.0",
                    73,
                    "1",
                    44,
                    "1.0",
                    1001,
                    "ACAD",
                    1000,
                    "ACAD_MTEXT_COLUMN_INFO_BEGIN",
                    1070,
                    "75",
                    1070,
                    "1",
                    1070,
                    "79",
                    1070,
                    "1",
                    1070,
                    "76",
                    1070,
                    "2",
                    1070,
                    "78",
                    1070,
                    "0",
                    1070,
                    "48",
                    1040,
                    "10.0",
                    1070,
                    "49",
                    1040,
                    "2.0",
                    1070,
                    "50",
                    1070,
                    "0",
                    1000,
                    "ACAD_MTEXT_COLUMN_INFO_END"
                )
            );

            string r2018 = DxfVersionConverter.Convert(r2010, 1032, null);
            DwgAnswerKey.Record mtext = Assert.Single(Records(r2018), r => r.Type == "MTEXT");
            List<KeyValuePair<int, string>> embedded = mtext.Groups.SkipWhile(g => g.Key != 101).Skip(1).ToList();

            double dx = double.Parse(embedded.First(g => g.Key == 10).Value, CultureInfo.InvariantCulture);
            double dy = double.Parse(embedded.First(g => g.Key == 20).Value, CultureInfo.InvariantCulture);
            double dz = double.Parse(embedded.First(g => g.Key == 30).Value, CultureInfo.InvariantCulture);
            Assert.True(
                new GeoVector3(dx, dy, dz).IsEqualTo(new GeoVector3(0.0, 1.0, 0.0), Tolerance.Default),
                $"Expected direction (0, 1, 0), got ({dx}, {dy}, {dz})."
            );
        }

        #endregion

        #region Row 55: {ACAD_XDICTIONARY insertion respects 999 comments and group order

        [Fact]
        public void Row55_AttachingExtensionDictionaryWithLeading999Comment_InsertsAfterHandle5()
        {
            string source = Dxf(
                "AC1032",
                header: G(9, "$HANDSEED", 5, "1000"),
                objects: G(
                    0,
                    "ACDBDETAILVIEWSTYLE",
                    999,
                    "comment before handle",
                    5,
                    "500",
                    330,
                    "10",
                    100,
                    "AcDbModelDocViewStyle",
                    70,
                    "0",
                    300,
                    "Metric",
                    90,
                    "0",
                    100,
                    "AcDbDetailViewStyle"
                )
            );

            string converted = DxfVersionConverter.Convert(source, 1027, null);
            DwgAnswerKey.Record style = Assert.Single(Records(converted), r => r.Type == "ACDBDETAILVIEWSTYLE");
            int handleIndex = style.Groups.FindIndex(g => g.Key == 5);
            int xdictIndex = style.Groups.FindIndex(g => g.Key == 102 && g.Value == "{ACAD_XDICTIONARY");
            int ownerIndex = style.Groups.FindIndex(g => g.Key == 330);

            Assert.True(handleIndex >= 0 && xdictIndex > handleIndex && xdictIndex < ownerIndex);
        }

        #endregion

        #region Row 93: SixFigures on NaN/Infinity and VisualStyle non-numeric 70/291

        [Fact]
        public void Row93_SixFiguresOnNonFiniteAndVisualStyleBadInt_DoNotThrowFormatException()
        {
            Assert.Equal("0.00000", DxfVersionConverter.SixFigures(double.NaN));
            Assert.Equal("0.00000", DxfVersionConverter.SixFigures(double.PositiveInfinity));
            Assert.Equal("0.00000", DxfVersionConverter.SixFigures(double.NegativeInfinity));

            string badStyle = Dxf(
                "AC1021",
                objects: G(
                    0,
                    "VISUALSTYLE",
                    5,
                    "200",
                    330,
                    "10",
                    100,
                    "AcDbVisualStyle",
                    2,
                    "BadInt",
                    70,
                    "notanint",
                    71,
                    "1",
                    72,
                    "1",
                    73,
                    "0",
                    90,
                    "0",
                    40,
                    "-0.6",
                    41,
                    "-30.0",
                    62,
                    "5",
                    63,
                    "7",
                    74,
                    "1",
                    91,
                    "0",
                    64,
                    "1",
                    65,
                    "2",
                    75,
                    "0",
                    175,
                    "0",
                    42,
                    "1.0",
                    92,
                    "0",
                    66,
                    "3",
                    43,
                    "1.0",
                    76,
                    "1",
                    77,
                    "1",
                    78,
                    "0",
                    67,
                    "4",
                    79,
                    "0",
                    170,
                    "0",
                    171,
                    "0",
                    290,
                    "0",
                    174,
                    "0",
                    93,
                    "0",
                    44,
                    "1.0",
                    173,
                    "0",
                    291,
                    "badflag",
                    45,
                    "0.0"
                )
            );

            string r2018 = DxfVersionConverter.Convert(badStyle, 1032, null);
            Assert.Single(Records(r2018), r => r.Type == "VISUALSTYLE");
        }

        #endregion

        #region Row 95: R12Explosion guards degenerate ELLIPSE/SPLINE in Reduce

        [Fact]
        public void Row95_R12SaveWithDegenerateEllipse_SkipsDegenerateEntityAndSavesValidLine()
        {
            DxfDatabase database = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0));
            database.ModelSpace.AppendEntity(line);

            // Inject a degenerate SPLINE (degree 3 with 1 control point and 0 knots) that throws inside Sampled().
            string text = database.ToText();
            string badSpline = G(
                0,
                "SPLINE",
                5,
                "F90",
                330,
                "1F",
                100,
                "AcDbEntity",
                8,
                "0",
                100,
                "AcDbSpline",
                70,
                "8",
                71,
                "3",
                72,
                "0",
                73,
                "1",
                74,
                "0",
                10,
                "0.0",
                20,
                "0.0",
                30,
                "0.0"
            );
            int entStart = text.IndexOf("ENTITIES", StringComparison.Ordinal);
            int endSec = text.IndexOf("ENDSEC", entStart, StringComparison.Ordinal);
            int zeroBeforeEndSec = text.LastIndexOf("0", endSec, StringComparison.Ordinal);
            string withBad = text.Insert(zeroBeforeEndSec, badSpline);

            string r12 = SaveR12(DxfDatabase.Parse(withBad));
            Assert.Contains(Records(r12), r =>
                r.Section == "ENTITIES"
                && r.Type == "LINE"
                && r.Groups.Any(g => g.Key == 5 && g.Value.Trim() == line.Handle)
            );
        }

        #endregion
    }
}
