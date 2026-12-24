using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Enums;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// Every test drawing read from its DWG and compared, record by record, with the DXF AutoCAD wrote of the same
    /// drawing; <see cref="DwgAnswerKey"/> says how the drawings were made and which differences are allowed.
    /// </summary>
    public class DwgAnswerKeyTests : IDisposable
    {
        /// <summary>
        /// The types the reader does not read yet, which a comparison may find missing: the class of CELLSTYLEMAP, which
        /// AutoCAD's DXF lists and the reader's does not.
        /// </summary>
        private static readonly string[] NotReadYet = { "CELLSTYLEMAP" };

        private readonly List<(GeometryHelperLogLevel Level, string Message)> _written =
            new List<(GeometryHelperLogLevel Level, string Message)>();

        public DwgAnswerKeyTests()
        {
            GeometryHelperLog.Enable = true;
            GeometryHelperLog.Writer = (level, message, exception) => _written.Add((level, message));
        }

        public void Dispose()
        {
            GeometryHelperLog.Writer = null;
            GeometryHelperLog.Enable = true;
        }

        [Theory]
        [InlineData("empty", 150)]
        [InlineData("curves", 150)]
        [InlineData("polys", 150)]
        [InlineData("text", 150)]
        [InlineData("blocks", 150)]
        [InlineData("props", 150)]
        [InlineData("later", 150)]
        public void ADrawing_ReadFromItsDwg_IsTheDxfAutoCadWroteOfIt(string name, int atLeast)
        {
            DwgAnswerKey.Result result = DwgAnswerKey.Compare(
                DwgAnswerKey.Key(name),
                DwgReader.ToDxf(DwgAnswerKey.Dwg(name))
            );

            Assert.Empty(result.Differences);
            Assert.Empty(result.Missing.Keys.Except(NotReadYet));
            Assert.True(result.Paired >= atLeast, "Only " + result.Paired + " records were paired.");
            Assert.DoesNotContain(_written, line => line.Level == GeometryHelperLogLevel.Warn);
        }

        [Theory]
        [InlineData("curves", "AC1018")]
        [InlineData("blocks", "AC1018")]
        [InlineData("props", "AC1018")]
        [InlineData("curves", "AC1021")]
        [InlineData("props", "AC1021")]
        [InlineData("curves", "AC1024")]
        [InlineData("blocks", "AC1024")]
        [InlineData("props", "AC1024")]
        [InlineData("curves", "AC1027")]
        [InlineData("blocks", "AC1027")]
        [InlineData("props", "AC1027")]
        [InlineData("curves", "AC1032")]
        [InlineData("blocks", "AC1032")]
        [InlineData("props", "AC1032")]
        public void ADrawingOfALaterVersion_ReadFromItsDwg_IsTheDxfAutoCadWroteOfIt(string name, string version)
        {
            string drawing = name + "_" + version;
            DwgAnswerKey.Result result = DwgAnswerKey.Compare(
                DwgAnswerKey.Key(drawing),
                DwgReader.ToDxf(DwgAnswerKey.Dwg(drawing))
            );

            Assert.Empty(result.Differences);
            Assert.Empty(result.Missing.Keys.Except(NotReadYet).Except(NotReadYet.Select(type => "CLASS " + type)));
            Assert.True(result.Paired >= 300, "Only " + result.Paired + " records were paired.");
            Assert.DoesNotContain(_written, line => line.Level == GeometryHelperLogLevel.Warn);
        }

        [Theory]
        [InlineData("vports_AC1015")]
        [InlineData("vports_AC1032")]
        [InlineData("hatch_AC1015")]
        [InlineData("hatch_AC1032")]
        [InlineData("leaders_AC1015")]
        [InlineData("leaders_AC1032")]
        [InlineData("images_AC1015")]
        [InlineData("images_AC1032")]
        [InlineData("mline_AC1015")]
        [InlineData("mline_AC1032")]
        [InlineData("solids_AC1015")]
        [InlineData("solids_AC1032")]
        [InlineData("meshes_AC1015")]
        [InlineData("meshes_AC1032")]
        [InlineData("table_AC1015")]
        [InlineData("table_AC1018")]
        [InlineData("table_AC1021")]
        public void ADrawingOfTheTypesOfW4_ReadFromItsDwg_IsTheDxfAutoCadWroteOfIt(string drawing)
        {
            // Made by probe GhDwg4 in all six versions; the repository holds the oldest and the newest of each. The drawing
            // of solids holds a SHAPE, named from the file of shapes the tests make.
            DwgAnswerKey.Result result = DwgAnswerKey.Compare(
                DwgAnswerKey.Key(drawing),
                DwgShapeTests.ToDxfWithShapes(DwgAnswerKey.Dwg(drawing))
            );

            Assert.Empty(result.Differences);
            Assert.Empty(result.Missing.Keys.Except(NotReadYet).Except(NotReadYet.Select(type => "CLASS " + type)));
            Assert.True(result.Paired >= 300, "Only " + result.Paired + " records were paired.");
            Assert.DoesNotContain(_written, line => line.Level == GeometryHelperLogLevel.Warn);
        }

        [Theory]
        [InlineData("vports_AC1015")]
        [InlineData("vports_AC1032")]
        public void TheViewportsOfTheCurrentLayout_AreRead_NumberedFromThePaper_WithFrozenLayersAndAClipBoundary(
            string drawing
        )
        {
            DxfDatabase database = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg(drawing), false));
            List<DxfViewport> viewports = database.PaperSpace.OfType<DxfViewport>().ToList();

            // Layout1 holds the viewport of the paper, 12 by 9, and three more drawn in it.
            Assert.Equal(4, viewports.Count);
            DxfViewport paper = Assert.Single(viewports, v => v.Number == 1);
            Assert.Equal(12.0, paper.Width, 9);
            Assert.Equal(9.0, paper.Height, 9);
            Assert.Contains(viewports, v => v.GetFrozenLayers().Count == 1 && v.Locked);
            Assert.Contains(viewports, v => v.NonRectClipOn);
            DxfViewport clipped = viewports.First(v => v.NonRectClipOn);
            Assert.NotNull(clipped.NonRectClipEntity);
            Assert.Contains(clipped.Handle, clipped.NonRectClipEntity.GetPersistentReactorIds());
            Assert.Equal(
                clipped.Width,
                clipped.NonRectClipEntity.GeometricExtents.Max.X - clipped.NonRectClipEntity.GeometricExtents.Min.X,
                6
            );
            Assert.Contains(viewports, v => Math.Abs(v.LensLength - 35.0) < 1E-9);
        }

        [Theory]
        [InlineData("hatch_AC1015")]
        [InlineData("hatch_AC1032")]
        public void TheHatches_AreRead_WithEveryKindOfBoundaryPath(string drawing)
        {
            DxfDatabase database = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg(drawing), false));
            List<DxfHatch> hatches = database.ModelSpace.OfType<DxfHatch>().ToList();

            // ANSI31 over a polyline with a bulge, a double user pattern, a solid fill bounded by a line, an arc, a spline and
            // an elliptic arc, a gradient, ANSI37 with an island, NET following a circle, and a tilted solid fill.
            Assert.Equal(7, hatches.Count);
            Assert.Equal(
                new[] { "ANSI31", "_USER", "SOLID", "SOLID", "ANSI37", "NET", "SOLID" },
                hatches.Select(h => h.PatternName)
            );
            Assert.Equal(2, hatches[4].NumberOfLoops);
            Assert.True(hatches[5].Associative);
            Assert.Equal(5.0, hatches[6].Elevation, 9);

            // R2000 has no gradient: AutoCAD saves it as a solid fill and data, and gives it back on opening the drawing.
            Assert.Equal(new[] { 3 }, Enumerable.Range(0, 7).Where(i => hatches[i].IsGradient));
            Assert.Equal("CYLINDER", hatches[3].GradientName);
            Assert.Equal(new[] { 13114910, 1321180 }, hatches[3].GetGradientColors().Select(c => c.Color.ColorValue));
        }

        [Theory]
        [InlineData("leaders_AC1015")]
        [InlineData("leaders_AC1032")]
        public void TheLeaders_Multileaders_AndFeatureControlFrames_AreRead(string drawing)
        {
            DxfDatabase database = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg(drawing), false));

            // A leader of three points annotated by an MTEXT and a spline leader of four; two frames.
            List<DxfLeader> leaders = database.ModelSpace.OfType<DxfLeader>().ToList();
            Assert.Equal(new[] { 3, 4 }, leaders.Select(l => l.NumVertices));
            Assert.Equal(2, database.ModelSpace.OfType<DxfTolerance>().Count());

            // Two multileaders of text and one of the block GhTag under the style GhBlock.
            List<DxfMLeader> multileaders = database.ModelSpace.OfType<DxfMLeader>().ToList();
            Assert.Equal(
                new[] { DxfContentType.MTextContent, DxfContentType.MTextContent, DxfContentType.BlockContent },
                multileaders.Select(m => m.ContentType)
            );
            Assert.Equal("Multi\\Pleader", multileaders[0].MText.Contents);
        }

        [Theory]
        [InlineData("images_AC1015")]
        [InlineData("images_AC1032")]
        public void TheImages_AndWipeouts_AreRead_WithTheirDefinitionAndClipBoundary(string drawing)
        {
            DxfDatabase database = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg(drawing), false));

            // Two images of one PNG of 16 by 8 pixels, the second clipped by a triangle; two wipeouts.
            List<DxfRasterImage> images = database
                .ModelSpace.OfType<DxfRasterImage>()
                .Where(i => !(i is DxfWipeout))
                .ToList();
            Assert.Equal(2, images.Count);
            Assert.All(images, image => Assert.EndsWith("gh.png", image.Path, StringComparison.Ordinal));
            Assert.True(images[1].IsClipped);
            Assert.Equal(4, images[1].GetClipBoundary().Count);
            Assert.Equal(2, database.ModelSpace.OfType<DxfWipeout>().Count());
        }

        [Theory]
        [InlineData("mline_AC1015")]
        [InlineData("mline_AC1032")]
        public void TheMultilines_AreRead_AndAStyleOfTheirsNamesItsLinetypes(string drawing)
        {
            List<DwgAnswerKey.Record> records = DwgAnswerKey.Parse(DwgReader.ToDxf(DwgAnswerKey.Dwg(drawing)));
            DxfDatabase database = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg(drawing), false));

            // Two of STANDARD, one of GH3, whose three lines are Continuous, ByLayer and ByBlock: before R2018 the file
            // gives the first by its place in the linetype table.
            Assert.Equal(3, database.ModelSpace.OfType<DxfUnknownEntity>().Count(e => e.DxfName == "MLINE"));
            DwgAnswerKey.Record style = Assert.Single(records, r =>
                r.Type == "MLINESTYLE" && r.Groups.Any(g => g.Key == 2 && g.Value == "GH3")
            );
            Assert.Equal(
                new[] { "Continuous", "BYLAYER", "BYBLOCK" },
                style.Groups.Where(g => g.Key == 6).Select(g => g.Value)
            );
        }

        [Theory]
        [InlineData("table_AC1015")]
        [InlineData("table_AC1018")]
        [InlineData("table_AC1021")]
        public void TheTablesOfR2000ToR2007_AreRead_WithTheirCellsAndStyles(string drawing)
        {
            DxfDatabase database = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg(drawing), false));
            List<DxfTable> tables = database.ModelSpace.OfType<DxfTable>().ToList();

            // A table of 3 by 3 under Standard, and one of 2 by 4 under GhTables with two cells merged.
            Assert.Equal(2, tables.Count);
            Assert.Equal(3, tables[0].NumRows);
            Assert.Equal("Title", tables[0].GetTextString(0, 0, 0));
            Assert.Equal("12.5", tables[0].GetTextString(2, 2, 0));
            Assert.Equal(2, tables[1].NumRows);
            Assert.Equal("x", tables[1].GetTextString(1, 3, 0));
        }

        [Theory]
        [InlineData("matvis_AC1018")]
        [InlineData("matvis_AC1021")]
        [InlineData("matvis_AC1024")]
        [InlineData("matvis_AC1027")]
        [InlineData("matvis_AC1032")]
        public void TheMaterialsAndVisualStyles_AreRead_AsAutoCadWritesTheirDxf(string drawing)
        {
            // Made by probe GhW4b: a material of colours of its own, glossy and half seen through, one of a file in every
            // map with the settings of R2010, the visual style GH style, a line and a layer taking the two.
            DwgAnswerKey.Result result = DwgAnswerKey.Compare(
                DwgAnswerKey.Key(drawing),
                DwgReader.ToDxf(DwgAnswerKey.Dwg(drawing))
            );

            Assert.Empty(result.Differences);
            Assert.Empty(result.Missing.Keys.Except(NotReadYet).Except(NotReadYet.Select(type => "CLASS " + type)));
            Assert.True(result.Paired >= 330, "Only " + result.Paired + " records were paired.");
            Assert.DoesNotContain(_written, line => line.Level == GeometryHelperLogLevel.Warn);
        }

        [Fact]
        public void AMaterialOfColoursOfItsOwn_IsRead_WithTheGroupsThatDifferFromANewMaterials()
        {
            List<DwgAnswerKey.Record> records = DwgAnswerKey.Parse(DwgReader.ToDxf(DwgAnswerKey.Dwg("matvis_AC1032")));

            // GhRed: ambient 0.5 of RGB 40, 10, 10, diffuse 0.8 of 200, 30, 30, gloss 0.3, opacity 0.7, refraction 1.5,
            // and the settings of R2007: translucence 0.2, self-illumination 0.1, reflectivity 0.3, the metal shader.
            DwgAnswerKey.Record red = Assert.Single(records, r =>
                r.Type == "MATERIAL" && r.Groups.Any(g => g.Key == 1 && g.Value == "GhRed")
            );
            string Value(int code) => red.Groups.Single(g => g.Key == code).Value;
            Assert.Equal(unchecked((int)0xC2280A0A).ToString(CultureInfo.InvariantCulture), Value(90));
            Assert.Equal("0.8", Value(41));
            Assert.Equal("0.3", Value(44));
            Assert.Equal("0.7", Value(140));
            Assert.Equal("1.5", Value(145));
            Assert.Equal("0.1", Value(149));
            Assert.Equal("1", Value(93));
            Assert.Equal("11", Value(94));
            Assert.DoesNotContain(red.Groups, g => g.Key == 43);
        }

        [Fact]
        public void ACircleOfAColourOfABook_IsRead_WithTheColourItsBookGives()
        {
            // Before, the entity was left out as broken: a colour of a book sets 0x8000 too, but keeps no true colour there.
            DxfDatabase database = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg("meshes_AC1032"), false));

            DxfCircle circle = Assert.Single(database.ModelSpace.OfType<DxfCircle>(), c =>
                Math.Abs(c.Radius - 5.0) < 1E-9 && Math.Abs(c.Center.X - 200.0) < 1E-9
            );
            Assert.Contains("PANTONE Yellow 012 C", circle.Color.ColorName);
            Assert.DoesNotContain(_written, line => line.Level == GeometryHelperLogLevel.Warn);
        }

        [Fact]
        public void AnAttributeOfSeveralLinesOfR2018_IsRead_WithItsMText()
        {
            DxfDatabase database = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg("meshes_AC1032"), false));

            DxfAttributeReference note = database
                .ModelSpace.OfType<DxfBlockReference>()
                .SelectMany(b => b.AttributeCollection)
                .Single(a => a.Tag == "NOTE");
            Assert.True(note.IsMTextAttribute);
            Assert.Equal("line one\\Pline two", note.MTextAttribute.Contents);
        }

        [Fact]
        public void TheSolidAndTheRegionOfR2000_AreRead_WithTheirSatData()
        {
            // A circle made a region and a box of 10 by 20 by 30: their SAT data, a line a group, as the file holds it.
            List<DwgAnswerKey.Record> records = DwgAnswerKey.Parse(DwgReader.ToDxf(DwgAnswerKey.Dwg("solids_AC1015")));

            DwgAnswerKey.Record region = Assert.Single(records, r => r.Type == "REGION");
            DwgAnswerKey.Record box = Assert.Single(records, r => r.Type == "3DSOLID");
            Assert.Equal(14, region.Groups.Count(g => g.Key == 1));
            Assert.Equal(95, box.Groups.Count(g => g.Key == 1));
        }

        [Fact]
        public void TheSolidAndTheRegionOfR2018_AreRead_WithTheGuidOfTheirDataInTheStore()
        {
            List<DwgAnswerKey.Record> records = DwgAnswerKey.Parse(DwgReader.ToDxf(DwgAnswerKey.Dwg("solids_AC1032")));

            DwgAnswerKey.Record box = Assert.Single(records, r => r.Type == "3DSOLID");
            Assert.Matches(
                "^\\{[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\\}$",
                box.Groups.Single(g => g.Key == 2).Value
            );
            Assert.Contains(box.Groups, g => g.Key == 100 && g.Value == "AcDb3dSolid");
        }

        [Theory]
        [InlineData("acis_AC1027")]
        [InlineData("acis_AC1032")]
        public void TheAcisDataOfR2013On_IsRead_IntoTheSectionAcdsdata(string drawing)
        {
            // Made by probe GhW4b: a box 30 by 20 by 10, a sphere of radius 8, a cylinder of radius 5 and a region of a
            // circle, their SAB data in the data store of the file, each a record of the section ACDSDATA by its handle.
            byte[] dxf = DwgReader.ToDxf(DwgAnswerKey.Dwg(drawing));
            DwgAnswerKey.Result result = DwgAnswerKey.Compare(DwgAnswerKey.Key(drawing), dxf);

            Assert.Empty(result.Differences);
            Assert.Empty(result.Missing.Keys.Except(NotReadYet).Except(NotReadYet.Select(type => "CLASS " + type)));
            Assert.Equal(4, DwgAnswerKey.Parse(dxf).Count(r => r.Type == "ACDSRECORD"));
            Assert.Equal(5, DwgAnswerKey.Parse(dxf).Count(r => r.Type == "ACDSSCHEMA"));
            Assert.DoesNotContain(_written, line => line.Level == GeometryHelperLogLevel.Warn);
        }

        [Fact]
        public void TheAcisDataOfAPlateOf400Holes_IsRead_FromThePagesOfItsStore()
        {
            // A plate 400 by 400 by 10 with 20 by 20 holes: 515 873 bytes of SAB, past 0x40000, kept in a page of its own.
            List<DwgAnswerKey.Record> records = DwgAnswerKey.Parse(DwgReader.ToDxf(DwgAnswerKey.Dwg("acisbig_AC1032")));

            DwgAnswerKey.Record data = Assert.Single(records, r => r.Type == "ACDSRECORD");
            Assert.Equal("515873", data.Groups.Single(g => g.Key == 94).Value.Trim());
            Assert.StartsWith(
                "414349532042696E61727946696C65",
                data.Groups.First(g => g.Key == 310).Value,
                StringComparison.Ordinal
            );
            Assert.Equal(515873 * 2, data.Groups.Where(g => g.Key == 310).Sum(g => g.Value.Length));
            Assert.DoesNotContain(_written, line => line.Level == GeometryHelperLogLevel.Warn);
        }

        [Fact]
        public void EveryDrawingOfEveryVersion_InTheFolderOfTheAnswerKeys_IsTheDxfAutoCadWroteOfIt()
        {
            // The full set, eight drawings in five versions with their keys, is too large for the repository; it runs where
            // DWG_ANSWER_KEYS names a folder that holds it (name_AC10xx.dwg and .dxf), and passes empty elsewhere.
            string folder = Environment.GetEnvironmentVariable("DWG_ANSWER_KEYS");

            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            {
                return;
            }

            var faults = new List<string>();

            foreach (
                string dwg in Directory.GetFiles(folder, "*_AC10??.dwg").OrderBy(path => path, StringComparer.Ordinal)
            )
            {
                string dxf = Path.ChangeExtension(dwg, ".dxf");
                byte[] file = File.ReadAllBytes(dwg);

                if (!File.Exists(dxf))
                {
                    continue;
                }

                string[] ignored = Path.GetFileName(dwg).StartsWith("tables_", StringComparison.Ordinal)
                    ? new[] { "$TEXTSIZE" }
                    : new string[0];
                DwgAnswerKey.Result result = DwgAnswerKey.Compare(
                    File.ReadAllBytes(dxf),
                    DwgReader.ToDxf(file),
                    ignored
                );
                IEnumerable<string> missing = result
                    .Missing.Keys.Except(NotReadYet)
                    .Except(NotReadYet.Select(type => "CLASS " + type));
                faults.AddRange(
                    result.Differences.Concat(missing).Select(fault => Path.GetFileName(dwg) + ": " + fault)
                );
            }

            Assert.Empty(faults);
        }

        [Fact]
        public void ADwgOfR2004_LabelledAsR2007_IsRefusedAsBroken()
        {
            // AC1021 is read through its own container, which an R2004 file does not have.
            byte[] file = DwgAnswerKey.Dwg("curves_AC1018");
            Encoding.ASCII.GetBytes("AC1021").CopyTo(file, 0);

            Assert.Throws<FormatException>(() => DwgReader.ToDxf(file));
        }

        [Theory]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void ALayerNamedInVietnamese_ComesOutWithItsLetters(string version)
        {
            // Before R2007 the name is in the code page of the drawing, from R2007 UTF-16 in the string stream of the layer.
            DxfDatabase database = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg("props_" + version), false));

            Assert.Contains(database.LayerTable, layer => layer.Name == "Lớp ẩn");
        }

        [Fact]
        public void TheDrawingOfTheTables_IsTheDxfAutoCadWroteOfIt_ButForTheTextSizeAutoCadChanged()
        {
            // The DWG holds the text size 3.5 the drawing was given; AutoCAD wrote 0.2 after reading it back.
            DwgAnswerKey.Result result = DwgAnswerKey.Compare(
                DwgAnswerKey.Key("tables"),
                DwgReader.ToDxf(DwgAnswerKey.Dwg("tables")),
                "$TEXTSIZE"
            );

            Assert.Empty(result.Differences);
            Assert.Empty(result.Missing.Keys.Except(NotReadYet));
            Assert.True(result.Paired >= 150, "Only " + result.Paired + " records were paired.");
        }

        [Fact]
        public void TheComparison_FindsAChangedNumber_AChangedText_AndAMissingRecord()
        {
            byte[] key = DwgAnswerKey.Key("curves");
            string text = System.Text.Encoding.GetEncoding(28591).GetString(key);
            int line = text.IndexOf("\r\nLINE\r\n", StringComparison.Ordinal);
            int circle = text.IndexOf("\r\nCIRCLE\r\n", StringComparison.Ordinal);
            Assert.True(line > 0 && circle > 0);

            // The end of the line moved from 100 to 100.000001: more than the comparison lets pass.
            int eleven = text.IndexOf("\r\n 11\r\n100.0\r\n", line, StringComparison.Ordinal);
            Assert.True(eleven > 0);
            string moved =
                text.Substring(0, eleven)
                + "\r\n 11\r\n100.000001\r\n"
                + text.Substring(eleven + "\r\n 11\r\n100.0\r\n".Length);

            DwgAnswerKey.Result result = DwgAnswerKey.Compare(
                key,
                System.Text.Encoding.GetEncoding(28591).GetBytes(moved)
            );

            Assert.Single(result.Differences);
            Assert.Contains("LINE", result.Differences[0]);

            // The circle taken out of the entities: from its 0 group to the next.
            int next = text.IndexOf("\r\n  0\r\n", circle + 4, StringComparison.Ordinal);
            int start = text.LastIndexOf("\r\n  0", circle, StringComparison.Ordinal);
            string without = text.Substring(0, start) + text.Substring(next);

            result = DwgAnswerKey.Compare(key, System.Text.Encoding.GetEncoding(28591).GetBytes(without));

            Assert.Equal(1, result.Missing["CIRCLE"]);
        }

        [Fact]
        public void TheTypesNotReadYet_AreCountedInOneDebugLine_AndTheCallInOneInfoLine()
        {
            // The viewport entity headers of R2000 are not read (5 in this drawing); the CELLSTYLEMAPs of its table style are.
            DwgReader.ToDxf(DwgAnswerKey.Dwg("vports_AC1015"));

            string skipped = Assert
                .Single(_written, line =>
                    line.Level == GeometryHelperLogLevel.Debug
                    && line.Message.StartsWith("DwgReader:", StringComparison.Ordinal)
                )
                .Message;
            Assert.DoesNotContain(" HATCH ", skipped);
            Assert.DoesNotContain(" LEADER ", skipped);
            Assert.Contains("VP_ENT_HDR 5", skipped);
            Assert.DoesNotContain("CELLSTYLEMAP", skipped);
            Assert.DoesNotContain("TABLECONTENT", skipped);
            Assert.DoesNotContain("DATATABLE", skipped);
            Assert.DoesNotContain("VIEWSTYLE", skipped);
            Assert.DoesNotContain("MATERIAL", skipped);

            string summary = Assert
                .Single(_written, line =>
                    line.Level == GeometryHelperLogLevel.Info
                    && line.Message.StartsWith("DwgReader:", StringComparison.Ordinal)
                )
                .Message;
            Assert.Contains("AutoCAD 2000", summary);
            Assert.Contains("0 broken", summary);
        }
    }
}
