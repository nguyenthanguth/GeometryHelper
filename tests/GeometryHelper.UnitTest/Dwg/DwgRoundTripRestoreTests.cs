using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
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

            // A DWG of R2004 on names a colour of a book through its DBCOLOR, which a drawing made in code has none of: the
            // true colour stays and the name goes, as in any drawing the library writes so.
            List<string> expected = Shown(made).Select(s => s.Replace(Book, string.Empty)).ToList();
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
    }
}
