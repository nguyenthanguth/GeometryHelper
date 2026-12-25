using System;
using System.Collections.Generic;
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
    /// A DWG of AutoCAD 2000 has no true colour, no gradient and no mask of an MTEXT. AutoCAD 2021 keeps them in it as
    /// round-trip data and gives them back to the objects on opening it, but not one whose colour index a program changed
    /// since (measured with drawings it saved as R2000). The drawings here are made in code and written as R2000.
    /// </summary>
    public class DwgRoundTripRestoreTests
    {
        private const string Book = "PANTONE+ Solid Coated$PANTONE 185 C";

        private static readonly int Red = 0xE4002B;

        private static DxfDatabase Drawing()
        {
            var db = new DxfDatabase("AC1032");
            db.LayerTable.Add(new DxfLayerTableRecord { Name = "TINTED", Color = DxfColor.FromRgb(255, 128, 64) });
            db.ModelSpace.AppendEntity(Line(0));
            db.ModelSpace.First<DxfEntity>().Color = DxfColor.FromRgb(200, 30, 90);
            var booked = Line(10);
            db.ModelSpace.AppendEntity(booked);
            booked.Color = DxfColor.OfRgb(Red, Book);
            // The colour of an entity takes no book's name from the property, as a file's does: the group is set as read.
            booked.Item.File.SetCommon(booked.Item, 430, Book);
            var text = new DxfMText
            {
                Location = new GeoPoint3(0, 50, 0),
                TextHeight = 3,
                Contents = "masked",
            };
            db.ModelSpace.AppendEntity(text);
            text.BackgroundFill = true;
            text.BackgroundFillColor = DxfColor.FromRgb(30, 60, 90);
            text.BackgroundScaleFactor = 1.6;
            Gradient(db, 0, "LINEAR", DxfColor.FromRgb(10, 20, 200), DxfColor.FromRgb(255, 255, 153));
            Gradient(db, 30, "CYLINDER", DxfColor.FromColorIndex(DxfColorMethod.ByAci, 1), DxfColor.OfRgb(Red, Book));
            return db;
        }

        private static DxfLine Line(double y) => new DxfLine(new GeoPoint3(0, y, 0), new GeoPoint3(100, y, 0));

        private static void Gradient(DxfDatabase db, double x, string name, DxfColor first, DxfColor second)
        {
            var hatch = new DxfHatch();
            hatch.AppendLoop(
                DxfHatchLoopTypes.Polyline,
                new[]
                {
                    new GeoPoint2(x, 100),
                    new GeoPoint2(x + 20, 100),
                    new GeoPoint2(x + 20, 120),
                    new GeoPoint2(x, 120),
                },
                new double[4]
            );
            db.ModelSpace.AppendEntity(hatch);
            hatch.SetGradient(DxfGradientPatternType.PreDefinedGradient, name);
            hatch.SetGradientColors(new[] { new DxfGradientColor(first, 0f), new DxfGradientColor(second, 1f) });
            hatch.GradientAngle = 0.5;
        }

        private static DxfDatabase OfDwg(byte[] dwg) => DwgReader.Open(new MemoryStream(dwg));

        private static byte[] R2000(DxfDatabase db) => DwgWriter.ToDwg(db, "AC1015");

        private static string Look(DxfColor color) =>
            color.IsByColor ? color.ColorValue.ToString("X6") + " " + color.ColorName : "index " + color.ColorIndex;

        // What the drawing shows of everything R2000 has no place for.
        private static List<string> Shown(DxfDatabase db, bool layers = true)
        {
            var shown = new List<string>();

            if (layers)
            {
                shown.Add("layer " + Look(db.LayerTable["TINTED"].Color));
            }

            foreach (DxfEntity entity in db.ModelSpace)
            {
                switch (entity)
                {
                    case DxfLine line:
                        shown.Add("line " + Look(line.Color));
                        break;
                    case DxfMText text:
                        shown.Add(
                            text.BackgroundFill
                                ? "mask " + Look(text.BackgroundFillColor) + " " + text.BackgroundScaleFactor
                                : "no mask"
                        );
                        break;
                    case DxfHatch hatch:
                        shown.Add(
                            hatch.IsGradient
                                ? hatch.GradientName
                                    + " "
                                    + hatch.GradientAngle
                                    + " "
                                    + string.Join(" / ", hatch.GetGradientColors().Select(c => Look(c.Color)))
                                : "solid"
                        );
                        break;
                }
            }

            return shown;
        }

        [Fact]
        public void ADwgOfR2000_GivesBackColoursGradientsAndMasks()
        {
            DxfDatabase made = Drawing();
            List<string> expected = Shown(made);
            Assert.Equal("layer FF8040 ", expected[0]);
            Assert.Contains("E4002B " + Book, expected[2]);

            DxfDatabase read = OfDwg(R2000(made));

            Assert.Equal("AC1015", read.Version);
            Assert.Equal(expected, Shown(read));
            Assert.DoesNotContain("RTTcAl", read.ToText());
        }

        [Fact]
        public void AMultilineAttributeInTheDrawing_TakesNoColourOutOfItsDxfOfR2000()
        {
            string Dxf(DxfDatabase db)
            {
                var stream = new MemoryStream();
                OfDwg(R2000(db)).Save(stream);
                return Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n");
            }

            DxfDatabase made = Drawing();
            List<string> expected = Shown(DxfDatabase.Parse(Dxf(made)));
            Assert.Contains("line C81E5A ", expected);
            made.ModelSpace.AppendEntity(
                new DxfAttributeDefinition(new GeoPoint3(0, -50, 0), "one", "NOTE", "Note", null)
                {
                    IsMTextAttributeDefinition = true,
                }
            );

            string text = Dxf(made);

            // An MTEXT within an attribute is written in the older form of R2000: the rest of the drawing stays as it is.
            Assert.Contains("ACAD_MLATT", text);
            Assert.Contains("Gradient1", text);
            Assert.Equal(expected, Shown(DxfDatabase.Parse(text)));
        }

        [Fact]
        public void ADwgOfR2000_SavedAgainAsR2000_KeepsThemAll()
        {
            DxfDatabase made = Drawing();

            DxfDatabase read = OfDwg(R2000(OfDwg(R2000(made))));

            Assert.Equal(Shown(made), Shown(read));
        }

        [Fact]
        public void ADwgOfR2000_SavedAsR2018AndBackAsR2000_KeepsThemAll()
        {
            DxfDatabase made = Drawing();
            DxfDatabase newer = OfDwg(DwgWriter.ToDwg(OfDwg(R2000(made)), "AC1032"));

            // A DWG of R2004 on names a colour of a book through its DBCOLOR, which is made for one a drawing made in code
            // has none of: AutoCAD 2021 read the name back from both drawings.
            List<string> expected = Shown(made);
            Assert.Equal(expected, Shown(newer));
            Assert.Equal(expected, Shown(OfDwg(R2000(newer))));
        }

        [Fact]
        public void TheReadingIntoShapes_HasTheTrueColours()
        {
            DxfDocument document = DwgReader.Read(new MemoryStream(R2000(Drawing())));

            Assert.Contains(document.Shapes, s => s.TrueColor == (200 << 16 | 30 << 8 | 90));
        }

        [Fact]
        public void ADxfOfSuchADrawing_HoldsAGradientAsData_AndItsTrueColoursAsTheyAre()
        {
            DxfDatabase read = OfDwg(R2000(Drawing()));
            var stream = new MemoryStream();

            read.Save(stream);

            string text = Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n");
            // AutoCAD 2021 throws a DXF of AC1015 away whose HATCH has the groups of a gradient.
            Assert.DoesNotContain("\n450\n", text);
            Assert.Contains("Gradient1", text);
            Assert.Contains("\n420\n", text);
            // The drawing in the memory keeps its gradients, and a save by the version's name writes the same.
            Assert.Equal(Shown(Drawing()), Shown(read));
            var named = new MemoryStream();
            read.Save(named, "AC1015");
            Assert.Equal(stream.ToArray(), named.ToArray());
        }

        [Fact]
        public void TheBookOfAColourOfAGradient_IsKeptInTheDataAndGivenBack()
        {
            var stream = new MemoryStream();
            Drawing().Save(stream);
            string text = Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n");
            // The name AutoCAD writes after a stop of a colour book, which no setter here gives.
            string stop = "\n421\n" + Red + "\n";
            Assert.Contains(stop, text);
            DxfDatabase booked = DxfDatabase.Parse(text.Replace(stop, stop + "431\n" + Book + "\n"));

            DxfDatabase read = OfDwg(R2000(booked));

            var written = new MemoryStream();
            read.Save(written);
            Assert.Contains("Gradient4", Encoding.UTF8.GetString(written.ToArray()));
            string again = Encoding.UTF8.GetString(DwgReader.ToDxf(DwgWriter.ToDwg(read, "AC1032")));
            Assert.Contains("431", again);
            Assert.Contains(Book, again);
        }

        [Fact]
        public void AnIndexAnOlderProgramChanged_IsTheColour_AndAGradientStays()
        {
            // The data as the file holds them, and the indexes of the layer, a line and a HATCH changed.
            string[] lines = Encoding
                .UTF8.GetString(DwgReader.ToDxf(R2000(Drawing())))
                .Replace("\r\n", "\n")
                .Split('\n');
            string record = null;
            var changed = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                string code = lines[i].Trim();

                if (code == "0")
                {
                    record = lines[i + 1].Trim();
                }
                else if (code == "2" && record == "LAYER")
                {
                    record = lines[i + 1] == "TINTED" ? "TINTED" : record;
                }
                else if (code == "62" && (record == "TINTED" || record == "LINE" || record == "HATCH"))
                {
                    if (changed.Add(record))
                    {
                        lines[i + 1] = "3";
                    }
                }
            }

            Assert.Equal(3, changed.Count);
            byte[] dwg = R2000(DxfDatabase.Parse(string.Join("\n", lines)));

            List<string> shown = Shown(OfDwg(dwg));

            Assert.Equal("layer index 3", shown[0]);
            Assert.Equal("line index 3", shown[1]);
            Assert.Equal(Shown(Drawing()).Skip(2), shown.Skip(2));
        }

        [Fact]
        public void AColourSetHere_IsNeverTakenBackFromTheData()
        {
            DxfDatabase read = OfDwg(R2000(Drawing()));
            DxfLine line = read.ModelSpace.OfType<DxfLine>().First();
            DxfLayerTableRecord layer = read.LayerTable["TINTED"];
            // The very index the true colour was brought to.
            short index = line.Color.ColorIndex;
            short layerIndex = layer.Color.ColorIndex;

            line.Color = DxfColor.FromColorIndex(DxfColorMethod.ByAci, index);
            layer.Color = DxfColor.FromColorIndex(DxfColorMethod.ByAci, layerIndex);

            foreach (string version in new[] { "AC1015", "AC1032" })
            {
                List<string> shown = Shown(OfDwg(DwgWriter.ToDwg(read, version)));
                Assert.Equal("layer index " + layerIndex, shown[0]);
                Assert.Equal("line index " + index, shown[1]);
            }
        }

        [Fact]
        public void CopiedThroughAFragmentOfR2000_AsACopyToTheClipboard_TheColoursGoAlong()
        {
            DxfDatabase made = Drawing();
            DxfDatabase read = OfDwg(R2000(made));
            var fragment = new DxfDatabase("AC1015");
            read.WblockCloneObjects(read.ModelSpace.ToList(), fragment.ModelSpace);
            DxfDatabase pasted = DxfDatabase.Parse(fragment.ToText());
            var target = new DxfDatabase("AC1015");

            pasted.WblockCloneObjects(pasted.ModelSpace.ToList(), target.ModelSpace);

            var dxf = new MemoryStream();
            target.Save(dxf);
            Assert.DoesNotContain("\n450\n", Encoding.UTF8.GetString(dxf.ToArray()).Replace("\r\n", "\n"));
            Assert.Equal(Shown(made).Skip(1), Shown(OfDwg(R2000(target)), false));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AGradientOfTrueColoursSavedAsR2000_LeavesTheHatchInTheNearestIndexOfItsFirstColour(
            bool secondOfTheIndex
        )
        {
            var db = new DxfDatabase("AC1032");
            DxfColor second = secondOfTheIndex
                ? DxfColor.FromColorIndex(DxfColorMethod.ByAci, 1)
                : DxfColor.FromRgb(255, 255, 153);
            var first = DxfColor.FromRgb(10, 20, 200);
            Gradient(db, 0, "LINEAR", first, second);
            var stream = new MemoryStream();

            db.Save(stream, "AC1015");

            stream.Position = 0;
            DxfDatabase read = DxfDatabase.Open(stream);
            Assert.Equal(first.ColorIndex, read.ModelSpace.OfType<DxfHatch>().Single().ColorIndex);
            Assert.Equal(first.ColorIndex, OfDwg(R2000(db)).ModelSpace.OfType<DxfHatch>().Single().ColorIndex);
        }

        // An older release wrote such a solid into a DXF of R2010 from an R2018 one: the head of the modeler's data and no
        // body. AutoCAD 2021 throws such a DXF away.
        [Fact]
        public void ASolidOfR2010WithAHeadAlone_IsLeftOutOfItsOwnVersionToo()
        {
            var made = new StringBuilder("  0\n3DSOLID\n  5\n900\n100\nAcDbEntity\n  8\n0\n100\nAcDbModelerGeometry\n");

            made.Append(" 70\n1\n");
            string[] lines =
            {
                "21500 1 1 24 ",
                "16 Autodesk AutoCAD 19 ASM 226.0.0.5600 NT 0  ",
                "25.399999999999999 9.9999999999999995e-07 1e-10 ",
                "asmheader $-1 -1 @12 226.0.0.5600 #",
            };

            foreach (KeyValuePair<int, string> group in DxfUnknownEntity.SatGroups(lines))
            {
                made.Append(group.Key).Append('\n').Append(group.Value).Append('\n');
            }

            made.Append("100\nAcDb3dSolid\n350\n0\n");
            var db = new DxfDatabase("AC1024");
            db.ModelSpace.AppendEntity(Line(0));
            string text = db.ToText().Replace("\r\n", "\n");
            int at = text.IndexOf("  0\nLINE\n", StringComparison.Ordinal);
            DxfDatabase read = DxfDatabase.Parse(text.Insert(at, made.ToString()));
            var stream = new MemoryStream();

            read.Save(stream);

            Assert.DoesNotContain("AcDbModelerGeometry", Encoding.UTF8.GetString(stream.ToArray()));
        }

        [Fact]
        public void AnEntityCopiedOrErased_TakesItsColourAlongOrAway()
        {
            DxfDatabase read = OfDwg(R2000(Drawing()));
            DxfLine first = read.ModelSpace.OfType<DxfLine>().First();
            var copy = (DxfLine)first.Clone();
            read.ModelSpace.AppendEntity(copy);
            var other = new DxfDatabase("AC1032");
            var sent = (DxfLine)first.Clone();
            other.ModelSpace.AppendEntity(sent);
            first.Erase();

            DxfDatabase again = OfDwg(R2000(read));

            Assert.Equal("C81E5A ", Look(again.ModelSpace.OfType<DxfLine>().Last().Color));
            Assert.Equal(2, again.ModelSpace.OfType<DxfLine>().Count());
            Assert.Equal("C81E5A ", Look(OfDwg(R2000(other)).ModelSpace.OfType<DxfLine>().Single().Color));
        }

        // The drawing as a program that knows nothing of the data has it: the data as extended data and records, the index shown.
        private static DxfDatabase WithItsData() =>
            DxfDatabase.Parse(Encoding.UTF8.GetString(DwgReader.ToDxf(R2000(Drawing()))));

        private static string TextOf(DxfDatabase db, string version)
        {
            var stream = new MemoryStream();
            db.Save(stream, version);
            return Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n");
        }

        [Fact]
        public void AMaskedTextCopied_KeepsItsMask_AndAnotherIsGivenOne()
        {
            DxfDatabase read = OfDwg(R2000(Drawing()));
            DxfMText masked = read.ModelSpace.OfType<DxfMText>().Single();
            var copy = (DxfMText)masked.Clone();

            read.ModelSpace.AppendEntity(copy);

            Assert.True(copy.BackgroundFill);
            Assert.Equal(masked.BackgroundFillColor, copy.BackgroundFillColor);
            copy.BackgroundFillColor = DxfColor.FromRgb(1, 2, 250);
            copy.BackgroundScaleFactor = 2.0;
            masked.BackgroundFill = false;

            List<string> texts = Shown(OfDwg(R2000(read))).Where(s => s.Contains("mask")).ToList();
            Assert.Equal(new[] { "no mask", "mask 0102FA  2" }, texts);
        }

        [Fact]
        public void AHatchOfANewerDrawingWithGradientGroupsOfNone_LeavesNoneInADxfOfR2000()
        {
            // AutoCAD writes the groups of a gradient (450 of 0) into every solid HATCH of R2004 on. Left in a DXF of R2000,
            // AutoCAD 2021 throws the drawing away.
            DxfDatabase newer = DxfDatabase.Parse(TextOf(Drawing(), "AC1032").Replace("\n450\n1\n", "\n450\n0\n"));
            Assert.All(newer.ModelSpace.OfType<DxfHatch>(), h => Assert.False(h.IsGradient));
            Assert.Contains("\n450\n0\n", TextOf(newer, "AC1032"));
            DxfDatabase read = OfDwg(R2000(Drawing()));
            DxfBlockTableRecord block = read.Insert("BROUGHT", newer, true);
            read.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(500, 0, 0), block));
            var stream = new MemoryStream();

            read.Save(stream);

            Assert.DoesNotContain("\n450\n", Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n"));
            Assert.DoesNotContain("\n450\n", TextOf(read, "AC1015"));
            Assert.Equal(2, block.OfType<DxfHatch>().Count());
        }

        [Fact]
        public void ALayerWithAnExtensionDictionaryOfItsOwn_KeepsItsTrueColourAndTheDictionary()
        {
            DxfDatabase made = Drawing();
            DxfLayerTableRecord layer = made.LayerTable["TINTED"];
            layer.CreateExtensionDictionary();
            layer.ExtensionDictionary.SetAt("MINE", new DxfXrecord { Data = new[] { new DxfTypedValue(1, "kept") } });

            DxfDatabase read = OfDwg(R2000(OfDwg(R2000(made))));

            DxfLayerTableRecord again = read.LayerTable["TINTED"];
            Assert.Equal("FF8040 ", Look(again.Color));
            Assert.Equal("MINE", Assert.Single(again.ExtensionDictionary).Key);
            Assert.Equal("kept", Assert.Single(((DxfXrecord)again.ExtensionDictionary.GetAt("MINE")).Data).Value);
        }

        [Fact]
        public void WhatElseTheRecordOfAHatchHolds_Stays()
        {
            DxfDatabase kept = WithItsData();
            DxfHatch hatch = kept.ModelSpace.OfType<DxfHatch>().First();
            var record = (DxfXrecord)hatch.ExtensionDictionary.GetAt("ACAD_XREC_ROUNDTRIP");
            record.SetKept(record.Data.Concat(new[] { new DxfTypedValue(102, "OTHER"), new DxfTypedValue(70, "9") }));

            DxfDatabase read = OfDwg(R2000(kept));

            hatch = read.ModelSpace.OfType<DxfHatch>().First();
            Assert.True(hatch.IsGradient);
            record = (DxfXrecord)hatch.ExtensionDictionary.GetAt("ACAD_XREC_ROUNDTRIP");
            Assert.Equal(new[] { "OTHER", "9" }, record.Data.Select(g => g.Value.Trim()));

            // Saved again, the record holds both, and a save as R2018 the rest alone.
            read = OfDwg(R2000(read));
            hatch = read.ModelSpace.OfType<DxfHatch>().First();
            Assert.True(hatch.IsGradient);
            record = (DxfXrecord)hatch.ExtensionDictionary.GetAt("ACAD_XREC_ROUNDTRIP");
            Assert.Equal(new[] { "OTHER", "9" }, record.Data.Select(g => g.Value.Trim()));
        }

        [Theory]
        [InlineData("AC1018")]
        [InlineData("AC1032")]
        public void AColourSetOnADrawingThatHoldsTheDataAsRead_IsTheColourOfANewerDwg(string version)
        {
            // A DXF of an R2000 DWG that keeps the data beside the index: written by a release before this one.
            DxfDatabase kept = WithItsData();
            kept.LayerTable["TINTED"].ColorIndex = 3;
            kept.ModelSpace.OfType<DxfLine>().First().ColorIndex = 3;

            List<string> shown = Shown(OfDwg(DwgWriter.ToDwg(kept, version)));

            Assert.Equal("layer index 3", shown[0]);
            Assert.Equal("line index 3", shown[1]);
        }

        [Fact]
        public void APatternGivenToAHatch_IsNotFilledWithItsGradientAgain()
        {
            // By this library, in a drawing that keeps the data as read: the data go.
            DxfDatabase kept = WithItsData();
            DxfHatch hatch = kept.ModelSpace.OfType<DxfHatch>().First();
            hatch.SetHatchPattern(DxfHatchPatternType.UserDefined, "_USER");
            Assert.DoesNotContain("Gradient1", string.Join(" ", RecordsOf(hatch)));
            hatch = OfDwg(R2000(kept)).ModelSpace.OfType<DxfHatch>().First();
            Assert.Equal("_USER", hatch.PatternName);
            Assert.False(hatch.IsGradient);

            // By an older program, which leaves them: AutoCAD 2021 leaves the HATCH with neither the gradient nor its lines.
            string text = kept.ToText().Replace("\r\n", "\n");
            int second = text.LastIndexOf("\n  0\nHATCH\n", StringComparison.Ordinal);
            second = second < 0 ? text.LastIndexOf("\n0\nHATCH\n", StringComparison.Ordinal) : second;
            int name = text.IndexOf("SOLID\n", second, StringComparison.Ordinal);
            text = text.Substring(0, name) + "_USER\n" + text.Substring(name + 6);
            int solid = text.IndexOf("70\n", name, StringComparison.Ordinal) + 3;
            text = text.Substring(0, solid) + "0" + text.Substring(text.IndexOf('\n', solid));

            hatch = OfDwg(R2000(DxfDatabase.Parse(text))).ModelSpace.OfType<DxfHatch>().Last();

            Assert.Equal("_USER", hatch.PatternName);
            Assert.False(hatch.IsSolidFill);
            Assert.False(hatch.IsGradient);
        }

        private static IEnumerable<string> RecordsOf(DxfHatch hatch) =>
            hatch.ExtensionDictionary == null
                ? new string[0]
                : hatch
                    .ExtensionDictionary.Select(e => e.Value)
                    .OfType<DxfXrecord>()
                    .SelectMany(r => r.Data.Select(g => g.Value));

        [Fact]
        public void ColourDataThereTwice_GoTogether()
        {
            DxfDatabase kept = WithItsData();
            DxfLine line = kept.ModelSpace.OfType<DxfLine>().First();
            List<DxfTypedValue> data = line.GetXDataForApplication("ACAD").ToList();
            line.WriteXData(data.Concat(data.Skip(1)).ToList(), false);

            DxfDatabase read = OfDwg(R2000(kept));

            line = read.ModelSpace.OfType<DxfLine>().First();
            Assert.Equal("C81E5A ", Look(line.Color));
            Assert.Null(line.GetXDataForApplication("ACAD"));
        }

        [Fact]
        public void ADrawingOfR2018SavedAsADxfOfR2000_KeepsAGradientAsData()
        {
            string text = TextOf(Drawing(), "AC1015");

            Assert.Contains("Gradient1", text);
            Assert.DoesNotContain("\n450\n", text);
            // As AutoCAD 2021's own, which gives the gradient back once the drawing is a DWG.
            Assert.Equal(
                Shown(Drawing()).Where(s => s.Contains("LINEAR") || s.Contains("CYLINDER")),
                Shown(OfDwg(R2000(DxfDatabase.Parse(text)))).Where(s => s.Contains("LINEAR") || s.Contains("CYLINDER"))
            );
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1032")]
        public void AnIndexSet_TakesTheTrueColourOut(string version)
        {
            DxfDatabase read = OfDwg(DwgWriter.ToDwg(Drawing(), version));
            List<DxfLine> lines = read.ModelSpace.OfType<DxfLine>().ToList();

            // As AutoCAD's ColorIndex: the colour is the index from then on, the one it was nearest to among them.
            lines[0].ColorIndex = lines[0].ColorIndex;
            lines[1].ColorIndex = 3;
            read.LayerTable["TINTED"].ColorIndex = 5;

            Assert.Equal("index " + lines[0].ColorIndex, Look(lines[0].Color));
            Assert.Equal("index 3", Look(lines[1].Color));
            Assert.Equal("index 5", Look(read.LayerTable["TINTED"].Color));
            Assert.Throws<ArgumentOutOfRangeException>(() => lines[0].ColorIndex = 300);
            lines[0].Color = DxfColor.FromRgb(9, 90, 190);
            Assert.Throws<ArgumentOutOfRangeException>(() => lines[0].ColorIndex = 300);
            Assert.Equal("095ABE ", Look(lines[0].Color));
            read.LayerTable["TINTED"].Color = DxfColor.FromRgb(9, 90, 190);
            Assert.Equal("095ABE ", Look(read.LayerTable["TINTED"].Color));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ALayerCopiedFromANewerDrawing_KeepsItsTrueColourInADwgOfR2000(bool inserted)
        {
            var newer = new DxfDatabase("AC1032");
            newer.LayerTable.Add(new DxfLayerTableRecord { Name = "WALL", Color = DxfColor.FromRgb(10, 120, 130) });
            newer.LayerTable.Add(new DxfLayerTableRecord { Name = "BOOKED", Color = DxfColor.OfRgb(Red, Book) });
            newer.ModelSpace.AppendEntity(Line(0));
            newer.ModelSpace.AppendEntity(Line(10));
            newer.ModelSpace.First<DxfEntity>().Layer = "WALL";
            newer.ModelSpace.Last<DxfEntity>().Layer = "BOOKED";
            DxfDatabase read = OfDwg(R2000(new DxfDatabase("AC1032")));

            if (inserted)
            {
                read.Insert("BROUGHT", newer, true);
            }
            else
            {
                newer.WblockCloneObjects(newer.ModelSpace.ToList(), read.ModelSpace);
            }

            DxfDatabase again = OfDwg(R2000(read));

            foreach (DxfDatabase db in new[] { read, again })
            {
                Assert.Equal("0A7882 ", Look(db.LayerTable["WALL"].Color));
                Assert.Equal("E4002B " + Book, Look(db.LayerTable["BOOKED"].Color));
            }
        }

        [Fact]
        public void ALayerCopiedIntoADxfOfR2000_HasTheNearestIndexAlone()
        {
            var newer = new DxfDatabase("AC1032");
            newer.LayerTable.Add(new DxfLayerTableRecord { Name = "WALL", Color = DxfColor.FromRgb(10, 120, 130) });
            newer.ModelSpace.AppendEntity(Line(0));
            newer.ModelSpace.First<DxfEntity>().Layer = "WALL";
            var target = new DxfDatabase("AC1015");

            newer.WblockCloneObjects(newer.ModelSpace.ToList(), target.ModelSpace);

            Assert.Equal("index 136", Look(target.LayerTable["WALL"].Color));
        }

        [Theory]
        [InlineData("AC1015", false)]
        [InlineData("AC1015", true)]
        [InlineData("AC1018", false)]
        [InlineData("AC1018", true)]
        [InlineData("AC1024", false)]
        [InlineData("AC1032", true)]
        public void AViewportOfADwgOfR2000_TakesATrueColourForALayer(string version, bool dxf)
        {
            DxfDatabase read = OfDwg(R2000(DxfDatabase.Parse(DxfObjectsEzdxfDrawings.R2018)));
            DxfViewport first = DxfModel.ByHandle<DxfViewport>(read, "40");

            read.LayerTable["hidden"].GetViewportOverrides(first).Color = DxfColor.FromRgb(11, 12, 13);

            Assert.Equal("0B0C0D ", Look(read.LayerTable["hidden"].GetViewportOverrides(first).Color));
            var stream = new MemoryStream();

            if (dxf)
            {
                read.Save(stream, version);
                stream.Position = 0;
            }

            DxfDatabase again = dxf ? DxfDatabase.Open(stream) : OfDwg(DwgWriter.ToDwg(read, version));
            Assert.Equal(
                "0B0C0D ",
                Look(again.LayerTable["hidden"].GetViewportOverrides(DxfModel.ByHandle<DxfViewport>(again, "40")).Color)
            );
        }

        [Fact]
        public void AViewportOfADrawingOfR2000ThatWasNoDwg_TakesATrueColour_AsAutoCadKeepsIt()
        {
            // AutoCAD 2021 keeps the override in the XRECORD of its DXF of 2000, and reads ours back.
            var db = DxfDatabase.Parse(TextOf(DxfDatabase.Parse(DxfObjectsEzdxfDrawings.R2018), "AC1015"));
            DxfLayerViewportProperties look = db.LayerTable["hidden"]
                .GetViewportOverrides(DxfModel.ByHandle<DxfViewport>(db, "40"));

            look.Color = DxfColor.FromRgb(11, 12, 13);

            DxfDatabase again = DxfDatabase.Parse(db.ToText());
            Assert.Equal(
                "0B0C0D ",
                Look(again.LayerTable["hidden"].GetViewportOverrides(DxfModel.ByHandle<DxfViewport>(again, "40")).Color)
            );
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AMaskReceivedByADrawingOfR2000_ReadsInTheMemoryAsInTheDwgSavedFromIt(bool dxf)
        {
            // A new drawing of R2000, or a DXF of R2000 opened again, holds a mask in the extended data, where AutoCAD 2021
            // reads it.
            var db = new DxfDatabase("AC1015");

            if (dxf)
            {
                db = DxfDatabase.Parse(db.ToText());
            }

            DxfDatabase made = Drawing();
            made.WblockCloneObjects(made.ModelSpace.OfType<DxfMText>().ToList<DxfEntity>(), db.ModelSpace);
            var fresh = new DxfMText
            {
                Location = new GeoPoint3(0, 80, 0),
                TextHeight = 3,
                Contents = "new",
            };
            fresh.UseBackgroundColor = true;
            fresh.BackgroundFillColor = DxfColor.FromColorIndex(DxfColorMethod.ByAci, 3);
            db.ModelSpace.AppendEntity(fresh);
            string[] expected = { "mask 1E3C5A  1.6", "mask index 3 1.5" };

            Assert.Equal(expected, Shown(db, false));
            Assert.Equal(expected, Shown(DxfDatabase.Parse(db.ToText()), false));
            Assert.Equal(expected, Shown(OfDwg(R2000(db)), false));
            DxfMText second = db.ModelSpace.OfType<DxfMText>().Last();
            Assert.True(second.UseBackgroundColor);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AMaskOfADrawingOfR2000_IsChangedInItsDataAsAutoCADDoes(bool fresh)
        {
            // AutoCAD 2021 changes every part of a mask of a DXF of R2000 and writes it back into the extended data.
            DxfDatabase db = DxfDatabase.Parse(TextOf(Drawing(), "AC1015"));

            if (fresh)
            {
                db = new DxfDatabase("AC1015");
                DxfDatabase made = Drawing();
                made.WblockCloneObjects(made.ModelSpace.OfType<DxfMText>().ToList<DxfEntity>(), db.ModelSpace);
            }

            DxfMText text = db.ModelSpace.OfType<DxfMText>().Single();
            string before = db.ToText();

            text.BackgroundFill = true;
            text.UseBackgroundColor = false;
            text.BackgroundFillColor = text.BackgroundFillColor;
            text.BackgroundScaleFactor = text.BackgroundScaleFactor;
            Assert.Equal(before, db.ToText());

            text.BackgroundScaleFactor = 2.5;
            Holds(db, "mask 1E3C5A  2.5", false);
            text.BackgroundFillColor = DxfColor.FromColorIndex(DxfColorMethod.ByAci, 3);
            Holds(db, "mask index 3 2.5", false);
            text.UseBackgroundColor = true;
            Holds(db, "mask index 3 2.5", true);
            text.UseBackgroundColor = false;
            Holds(db, "mask index 3 2.5", false);
            text.BackgroundFillColor = null;
            Holds(db, "mask index 256 2.5", false);
            text.BackgroundFill = false;
            Holds(db, "no mask", false);
            Assert.DoesNotContain("ACAD_MTEXT_BBRT", db.ToText());

            // A text with no mask is given one, as AutoCAD 2021 gives one.
            text.BackgroundFill = true;
            text.BackgroundScaleFactor = 2;
            Holds(db, "mask index 256 2", false);
        }

        // In the memory, in the DXF and in the DWG of R2000 saved from it, the mask is the one said; in the drawing itself it is
        // in the extended data alone.
        private static void Holds(DxfDatabase db, string mask, bool window)
        {
            foreach (DxfDatabase read in new[] { db, DxfDatabase.Parse(db.ToText()), OfDwg(R2000(db)) })
            {
                Assert.Equal(new[] { mask }, Shown(read, false).Where(s => s.Contains("mask")));
                Assert.Equal(window, read.ModelSpace.OfType<DxfMText>().Single().UseBackgroundColor);
            }

            string[] lines = db.ToText().Split('\n').Select(l => l.Trim()).ToArray();
            string[] codes = Enumerable
                .Range(0, lines.Length / 2)
                .SkipWhile(i => lines[2 * i] != "0" || lines[2 * i + 1] != "MTEXT")
                .Skip(1)
                .Select(i => lines[2 * i])
                .TakeWhile(code => code != "0")
                .ToArray();
            Assert.Contains("1", codes);
            Assert.DoesNotContain("90", codes);
            Assert.DoesNotContain("63", codes);
            Assert.DoesNotContain("45", codes);
        }

        [Fact]
        public void AMaskInTheGroupsOfADxfOfR2000_IsChangedAndSetOffToo()
        {
            // The text of an opened DWG of R2000 has the mask in groups 90, 63 and 45, which AutoCAD 2021 reads in a DXF of R2000.
            DxfDatabase db = DxfDatabase.Parse(OfDwg(R2000(Drawing())).ToText());
            DxfMText text = db.ModelSpace.OfType<DxfMText>().Single();
            Assert.True(text.BackgroundFill);
            Assert.DoesNotContain("ACAD_MTEXT_BBRT", db.ToText());

            text.BackgroundScaleFactor = 2.5;
            Holds(db, "mask 1E3C5A  2.5", false);
            text.BackgroundFill = false;
            Holds(db, "no mask", false);
        }

        [Fact]
        public void AGradientCopiedIntoADrawingOfR2000_LeavesTheHatchInTheIndexOfItsFirstColour()
        {
            DxfDatabase made = Drawing();
            var db = new DxfDatabase("AC1015");

            made.WblockCloneObjects(made.ModelSpace.OfType<DxfHatch>().ToList<DxfEntity>(), db.ModelSpace);

            // As a save of the drawing as R2000 gives them: the nearest index of 10, 20, 200 and the red, 1.
            Assert.Equal(
                new[] { DxfColor.FromRgb(10, 20, 200).ColorIndex, 1 },
                db.ModelSpace.OfType<DxfHatch>().Select(h => h.ColorIndex).ToArray()
            );
        }

        [Fact]
        public void ATrueColourWithNoIndex_IsSavedAsR2000WithTheNearest()
        {
            var db = new DxfDatabase("AC1032");
            db.ModelSpace.AppendEntity(Line(0));
            db.ModelSpace.OfType<DxfLine>().Single().TrueColor = 0xFF8000;

            DxfLine line = DxfDatabase
                .Parse(Encoding.UTF8.GetString(DwgReader.ToDxf(R2000(db))))
                .ModelSpace.OfType<DxfLine>()
                .Single();

            // What a program that knows nothing of the data shows.
            Assert.Equal(30, line.ColorIndex);
            Assert.Equal("FF8000 ", Look(OfDwg(R2000(db)).ModelSpace.OfType<DxfLine>().Single().Color));
        }
    }
}
