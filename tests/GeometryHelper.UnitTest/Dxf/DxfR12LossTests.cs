using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// What a drawing kept or lost on the way into R12 (AC1009) and out of it: the styles of its dimensions, the view of a
    /// viewport, the handles of what is added to a drawing of R12 and the applications a copy names.
    /// </summary>
    public class DxfR12LossTests
    {
        private static string Pairs(string text) => string.Concat(text.Split('|').Select(item => item + "\n"));

        private static string Section(string name, string body) =>
            Pairs("0|SECTION|2|" + name) + body + Pairs("0|ENDSEC");

        private static DxfDatabase Read(byte[] file) => DxfDatabase.Open(new MemoryStream(file));

        private static DxfDatabase Read(string text) => Read(new UTF8Encoding(false).GetBytes(text));

        private static byte[] Saved(DxfDatabase database, string version)
        {
            using (var stream = new MemoryStream())
            {
                database.Save(stream, version);
                return stream.ToArray();
            }
        }

        // The records of a kind of a text, each as its groups after the 0.
        private static List<List<string[]>> Records(byte[] file, string type)
        {
            string[] lines = Encoding.UTF8.GetString(file).Replace("\r\n", "\n").Split('\n');
            var records = new List<List<string[]>>();
            List<string[]> current = null;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                if (lines[i].Trim() == "0")
                {
                    current = lines[i + 1] == type ? new List<string[]>() : null;

                    if (current != null)
                    {
                        records.Add(current);
                    }
                }
                else
                {
                    current?.Add(new[] { lines[i].Trim(), lines[i + 1] });
                }
            }

            return records;
        }

        private static string Value(List<string[]> record, string code) => record.FirstOrDefault(g => g[0] == code)?[1];

        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1015")]
        public void ADimensionSavedAsR12NamesItsStyleAsTheTableDoes(string version)
        {
            var db = new DxfDatabase(version);
            var picture = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(picture);
            picture.AppendEntity(new DxfLine(new GeoPoint3(0, 20, 0), new GeoPoint3(100, 20, 0)));

            foreach (string name in new[] { "1$20", "My style" })
            {
                var style = new DxfDimStyleTableRecord { Name = name };
                db.DimStyleTable.Add(style);
                var dimension = new DxfRotatedDimension(
                    0,
                    new GeoPoint3(0, 0, 0),
                    new GeoPoint3(100, 0, 0),
                    new GeoPoint3(100, 20, 0),
                    string.Empty,
                    style
                )
                {
                    DimBlock = picture,
                };
                db.ModelSpace.AppendEntity(dimension);
            }

            byte[] saved = Saved(db, "AC1009");

            Assert.Equal(new[] { "1$20", "MY_STYLE" }, Records(saved, "DIMENSION").Select(r => Value(r, "3")));

            DxfDatabase again = Read(saved).ConvertR12("AC1032", out _);

            Assert.Equal(
                new[] { "1$20", "MY_STYLE" },
                again.ModelSpace.OfType<DxfDimension>().Select(d => d.DimensionStyleName)
            );
        }

        // A viewport of R12 with its view in ACAD MVIEW (snap style 1, the isopair and hidden plot given) and, after it, more
        // data of ACAD that is not the view.
        private static string Viewport(int isopair, int hidden, string twist = "0", string snap = "0", int on = 1) =>
            Section("HEADER", Pairs("9|$ACADVER|1|AC1009"))
            + Section("BLOCKS", string.Empty)
            + Section(
                "ENTITIES",
                Pairs(
                    "0|VIEWPORT|5|F0|67|1|8|0|10|100|20|50|30|0|40|200|41|100|68|"
                        + on
                        + "|69|2|1001|ACAD|1000|MVIEW|1002|{|1070|16"
                        + "|1010|0|1020|0|1030|0|1010|0|1020|0|1030|1|1040|"
                        + twist
                        + "|1040|100|1040|59|1040|43|1040|50|1040|0|1040|0"
                        + "|1070|0|1070|100|1070|1|1070|1|1070|0|1070|0|1070|1|1070|"
                        + isopair
                        + "|1040|"
                        + snap
                        + "|1040|0|1040|0|1040|0.5|1040|0.5|1040|0.5|1040|0.5|1070|"
                        + hidden
                        + "|1002|{|1002|}|1002|}|1000|kept"
                )
            )
            + Pairs("0|EOF");

        // The groups 90 are those AutoCAD 2021 gives the same viewports of R12.
        [Theory]
        [InlineData(0, 0, "33824", "0", "0")]
        [InlineData(1, 0, "37920", "1", "0")]
        [InlineData(2, 1, "44064", "2", "1")]
        public void AViewportBroughtUpFromR12KeepsItsViewInItsGroupsAlone(
            int isopair,
            int hidden,
            string status,
            string isopairAgain,
            string hiddenAgain
        )
        {
            byte[] up = Saved(Read(Viewport(isopair, hidden)).ConvertR12("AC1032", out _), "AC1032");

            List<string[]> viewport = Records(up, "VIEWPORT").Single(r => Value(r, "69") == "2");
            Assert.Equal(status, Value(viewport, "90")?.Trim());
            Assert.DoesNotContain(viewport, g => g[1] == "MVIEW");
            Assert.Contains(viewport, g => g[0] == "1000" && g[1] == "kept");

            byte[] down = Saved(Read(up), "AC1009");

            List<string[]> saved = Records(down, "VIEWPORT").Single(r => Value(r, "69")?.Trim() == "2");
            Assert.Single(saved, g => g[1] == "MVIEW");
            string[] wholes = saved.Where(g => g[0] == "1070").Select(g => g[1].Trim()).ToArray();
            Assert.Equal(new[] { "1", isopairAgain, hiddenAgain }, wholes.Skip(7).Take(3));
        }

        // AutoCAD 2021 reads the handles of a drawing of R12 that has a $HANDSEED and no $HANDLING: it discards the file where a
        // record then has none.
        [Theory]
        [InlineData("")]
        [InlineData("0|LINE|5|A0|8|0|10|0|20|0|11|1|21|0")]
        public void WhatIsAddedToADrawingOfR12WithASeedAndNoHandlingHasAHandle(string entities)
        {
            DxfDatabase db = Read(
                Section("HEADER", Pairs("9|$ACADVER|1|AC1009|9|$HANDSEED|5|FFF"))
                    + Section("BLOCKS", string.Empty)
                    + Section("ENTITIES", entities.Length == 0 ? string.Empty : Pairs(entities))
                    + Pairs("0|EOF")
            );

            db.ModelSpace.AppendEntity(new DxfCircle(new GeoPoint3(0, 0, 0), GeoVector3.ZAxis, 5));
            var saved = new MemoryStream();
            db.Save(saved);

            Assert.False(string.IsNullOrEmpty(Value(Records(saved.ToArray(), "CIRCLE").Single(), "5")));
        }

        // AutoCAD 2021 discards a drawing whose extended data names a layer (1003) the table of layers has not.
        [Theory]
        [InlineData("AC1032", false)]
        [InlineData("AC1032", true)]
        [InlineData("AC1009", false)]
        [InlineData("AC1009", true)]
        public void ALayerNamedByExtendedDataAloneIsInTheTableOfLayers(string version, bool before)
        {
            var db = new DxfDatabase("AC1032");
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0));
            var data = new[] { new DxfTypedValue(1001, "ZZ"), new DxfTypedValue(1003, "Nowhere") };

            if (before)
            {
                line.XData = data;
                db.ModelSpace.AppendEntity(line);
            }
            else
            {
                db.ModelSpace.AppendEntity(line);
                line.XData = data;
            }

            var target = new DxfDatabase("AC1032");
            db.WblockCloneObjects(db.ModelSpace.ToArray(), target.ModelSpace);

            foreach (DxfDatabase saved in new[] { db, target })
            {
                Assert.Contains(Records(Saved(saved, version), "LAYER"), r =>
                    string.Equals(Value(r, "2"), "Nowhere", StringComparison.OrdinalIgnoreCase)
                );
            }
        }

        // The vertical alignment of a TEXT of R12 (73) stands among its other groups, with no subclass of its own.
        [Fact]
        public void ATextOfR12SavedAsDwgKeepsItsAlignment()
        {
            DxfDatabase db = Read(
                Section("HEADER", Pairs("9|$ACADVER|1|AC1009"))
                    + Section("BLOCKS", string.Empty)
                    + Section("ENTITIES", Pairs("0|TEXT|5|A0|8|0|10|5|20|5|40|2.5|1|abc|72|1|11|5|21|5|73|2"))
                    + Pairs("0|EOF")
            );
            var saved = new MemoryStream();

            DwgWriter.Write(db, saved);

            DxfDBText text = DwgReader.Open(new MemoryStream(saved.ToArray())).ModelSpace.OfType<DxfDBText>().Single();
            Assert.Equal(DxfTextHorizontalMode.TextCenter, text.HorizontalMode);
            Assert.Equal(DxfTextVerticalMode.TextVerticalMid, text.VerticalMode);
        }

        // A layout made in code with viewports and none of its sheet is given that one, number 1, in the file.
        private static DxfViewport OnlyViewport(DxfDatabase database)
        {
            DxfViewport[] all = database.PaperSpace.OfType<DxfViewport>().ToArray();
            return all.Length == 1 ? all[0] : all.Single(v => v.Number != 1);
        }

        private static DxfViewport ViewportRead(byte[] dwg) => OnlyViewport(DwgReader.Open(new MemoryStream(dwg)));

        // ACAD MVIEW holds the twist and the snap angle in radians, the groups 51 and 50 in degrees: AutoCAD 2021 gives 0.3 and
        // 0.2 of R12 as 17.18873 and 11.45916 and writes them back as they were.
        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1015")]
        public void TheTwistAndTheSnapAngleOfAViewportAreTheSameBothWays(string version)
        {
            byte[] up = Saved(Read(Viewport(0, 0, "0.3", "0.2")).ConvertR12(version, out _), version);

            List<string[]> groups = Records(up, "VIEWPORT").Single(r => Value(r, "69")?.Trim() == "2");
            Assert.Equal(0.3 * 180 / Math.PI, double.Parse(Value(groups, "51"), CultureInfo.InvariantCulture), 9);
            Assert.Equal(0.2 * 180 / Math.PI, double.Parse(Value(groups, "50"), CultureInfo.InvariantCulture), 9);

            byte[] down = Saved(Read(up), "AC1009");

            DxfViewport old = OnlyViewport(Read(down));
            Assert.Equal(0.3, old.TwistAngle, 9);
            Assert.Equal(0.2, old.SnapAngle, 9);

            DxfViewport again = OnlyViewport(Read(down).ConvertR12("AC1032", out _));
            Assert.Equal(0.3, again.TwistAngle, 9);
            Assert.Equal(0.2, again.SnapAngle, 9);
        }

        // AutoCAD 2021 leaves the hidden lines out of a plot by group 170 = 2: the flag 0x800 of group 90 alone does not do it.
        [Fact]
        public void AHiddenPlotOfR12ComesUpAsShadePlotHiddenAsWell()
        {
            DxfViewport hidden = OnlyViewport(Read(Viewport(0, 1)).ConvertR12("AC1032", out _));
            Assert.True(hidden.HiddenLinesRemoved);
            Assert.Equal(DxfShadePlotType.Hidden, hidden.ShadePlot);

            DxfViewport shown = OnlyViewport(Read(Viewport(0, 0)).ConvertR12("AC1032", out _));
            Assert.False(shown.HiddenLinesRemoved);
            Assert.Equal(DxfShadePlotType.AsDisplayed, shown.ShadePlot);

            // R2000 has no group 170.
            byte[] older = Saved(Read(Viewport(0, 1)).ConvertR12("AC1015", out _), "AC1015");
            Assert.Null(Value(Records(older, "VIEWPORT").Single(r => Value(r, "69")?.Trim() == "2"), "170"));
        }

        // A drawing of a version with the only viewport's flag 0x800 of group 90 and its group 170 (none for null) as given,
        // on or off (68 = 0 and flag 0x20000), the sheet current ($TILEMODE 0) or the model.
        private static string WithViewport(string version, bool flag, int? shade, bool on, bool sheet)
        {
            byte[] up = Saved(Read(Viewport(0, 0, on: on ? 1 : 0)).ConvertR12(version, out _), version);
            List<string> lines = Encoding.UTF8.GetString(up).Replace("\r\n", "\n").Split('\n').ToList();
            int mode = lines.IndexOf("$TILEMODE");

            if (mode < 0)
            {
                mode = lines.IndexOf("HEADER") + 2;
                lines.InsertRange(mode - 1, new[] { "9", "$TILEMODE", "70", "1" });
            }

            lines[mode + 2] = sheet ? "0" : "1";
            int at = lines.IndexOf("VIEWPORT") + 1;

            while (lines[at].Trim() != "90")
            {
                at += 2;
            }

            int status = int.Parse(lines[at + 1], CultureInfo.InvariantCulture) & ~0x800;
            lines[at + 1] = (status | (flag ? 0x800 : 0)).ToString(CultureInfo.InvariantCulture);

            if (shade != null)
            {
                lines.InsertRange(at + 2, new[] { "170", shade.Value.ToString(CultureInfo.InvariantCulture) });
            }

            return string.Join("\n", lines);
        }

        // What AutoCAD 2021 writes into the MVIEW of R12 for each. A file of R2000 has no group 170: 0x800 says it. From
        // R2004 on, a viewport that is shown (it is on, and the sheet is current: $TILEMODE 0) has its hidden lines left out
        // where 170 is 2, any other where 0x800 is set.
        [Theory]
        [InlineData("AC1015", true, null, true, true, true)]
        [InlineData("AC1015", false, null, true, true, false)]
        [InlineData("AC1015", true, null, false, true, true)]
        [InlineData("AC1015", false, null, false, true, false)]
        [InlineData("AC1015", true, null, true, false, true)]
        [InlineData("AC1015", false, null, true, false, false)]
        [InlineData("AC1015", true, null, false, false, true)]
        [InlineData("AC1015", false, null, false, false, false)]
        [InlineData("AC1018", true, null, true, true, false)]
        [InlineData("AC1018", false, null, true, true, false)]
        [InlineData("AC1018", true, 0, true, true, false)]
        [InlineData("AC1018", false, 0, true, true, false)]
        [InlineData("AC1018", true, 1, true, true, false)]
        [InlineData("AC1018", false, 1, true, true, false)]
        [InlineData("AC1018", true, 2, true, true, true)]
        [InlineData("AC1018", false, 2, true, true, true)]
        [InlineData("AC1018", true, 3, true, true, false)]
        [InlineData("AC1018", false, 3, true, true, false)]
        [InlineData("AC1018", true, null, false, true, true)]
        [InlineData("AC1018", false, null, false, true, false)]
        [InlineData("AC1018", true, 0, false, true, true)]
        [InlineData("AC1018", false, 0, false, true, false)]
        [InlineData("AC1018", true, 1, false, true, true)]
        [InlineData("AC1018", false, 1, false, true, false)]
        [InlineData("AC1018", true, 2, false, true, true)]
        [InlineData("AC1018", false, 2, false, true, false)]
        [InlineData("AC1018", true, 3, false, true, true)]
        [InlineData("AC1018", false, 3, false, true, false)]
        [InlineData("AC1018", true, null, true, false, true)]
        [InlineData("AC1018", false, null, true, false, false)]
        [InlineData("AC1018", true, 0, true, false, true)]
        [InlineData("AC1018", false, 0, true, false, false)]
        [InlineData("AC1018", true, 1, true, false, true)]
        [InlineData("AC1018", false, 1, true, false, false)]
        [InlineData("AC1018", true, 2, true, false, true)]
        [InlineData("AC1018", false, 2, true, false, false)]
        [InlineData("AC1018", true, 3, true, false, true)]
        [InlineData("AC1018", false, 3, true, false, false)]
        [InlineData("AC1018", true, null, false, false, true)]
        [InlineData("AC1018", false, null, false, false, false)]
        [InlineData("AC1018", true, 0, false, false, true)]
        [InlineData("AC1018", false, 0, false, false, false)]
        [InlineData("AC1018", true, 1, false, false, true)]
        [InlineData("AC1018", false, 1, false, false, false)]
        [InlineData("AC1018", true, 2, false, false, true)]
        [InlineData("AC1018", false, 2, false, false, false)]
        [InlineData("AC1018", true, 3, false, false, true)]
        [InlineData("AC1018", false, 3, false, false, false)]
        [InlineData("AC1032", true, null, true, true, false)]
        [InlineData("AC1032", false, null, true, true, false)]
        [InlineData("AC1032", true, 1, true, true, false)]
        [InlineData("AC1032", false, 1, true, true, false)]
        [InlineData("AC1032", true, 2, true, true, true)]
        [InlineData("AC1032", false, 2, true, true, true)]
        [InlineData("AC1032", true, null, false, true, true)]
        [InlineData("AC1032", false, null, false, true, false)]
        [InlineData("AC1032", true, 1, false, true, true)]
        [InlineData("AC1032", false, 1, false, true, false)]
        [InlineData("AC1032", true, 2, false, true, true)]
        [InlineData("AC1032", false, 2, false, true, false)]
        [InlineData("AC1032", true, null, true, false, true)]
        [InlineData("AC1032", false, null, true, false, false)]
        [InlineData("AC1032", true, 1, true, false, true)]
        [InlineData("AC1032", false, 1, true, false, false)]
        [InlineData("AC1032", true, 2, true, false, true)]
        [InlineData("AC1032", false, 2, true, false, false)]
        [InlineData("AC1032", true, null, false, false, true)]
        [InlineData("AC1032", false, null, false, false, false)]
        [InlineData("AC1032", true, 1, false, false, true)]
        [InlineData("AC1032", false, 1, false, false, false)]
        [InlineData("AC1032", true, 2, false, false, true)]
        [InlineData("AC1032", false, 2, false, false, false)]
        public void TheHiddenPlotOfAViewportGoesIntoR12AsAutoCadWritesIt(
            string version,
            bool flag,
            int? shade,
            bool on,
            bool sheet,
            bool hidden
        )
        {
            byte[] down = Saved(Read(WithViewport(version, flag, shade, on, sheet)), "AC1009");

            Assert.Equal(hidden, OnlyViewport(Read(down)).HiddenLinesRemoved);
        }

        [Theory]
        [InlineData("AC1032", true)]
        [InlineData("AC1018", true)]
        [InlineData("AC1015", true)]
        [InlineData("AC1032", false)]
        public void AViewportMadeHiddenByTheLibraryIsHiddenInR12(string version, bool on)
        {
            var db = new DxfDatabase(version);
            var viewport = new DxfViewport();
            db.PaperSpace.AppendEntity(viewport);
            viewport.On = on;
            viewport.HiddenLinesRemoved = true;

            Assert.True(viewport.HiddenLinesRemoved);
            Assert.Equal(
                version == "AC1015" ? DxfShadePlotType.AsDisplayed : DxfShadePlotType.Hidden,
                viewport.ShadePlot
            );
            Assert.True(OnlyViewport(Read(Saved(db, "AC1009"))).HiddenLinesRemoved);

            viewport.HiddenLinesRemoved = false;

            Assert.Equal(DxfShadePlotType.AsDisplayed, viewport.ShadePlot);
            Assert.False(OnlyViewport(Read(Saved(db, "AC1009"))).HiddenLinesRemoved);
        }

        [Fact]
        public void TheShadePlotAndTheFlagOfHiddenLinesGoTogether()
        {
            var db = new DxfDatabase("AC1032");
            var viewport = new DxfViewport();
            db.PaperSpace.AppendEntity(viewport);
            viewport.On = true;

            viewport.ShadePlot = DxfShadePlotType.Hidden;

            Assert.True(viewport.HiddenLinesRemoved);
            Assert.True(OnlyViewport(Read(Saved(db, "AC1009"))).HiddenLinesRemoved);

            viewport.ShadePlot = DxfShadePlotType.Wireframe;

            Assert.False(viewport.HiddenLinesRemoved);
            Assert.False(OnlyViewport(Read(Saved(db, "AC1009"))).HiddenLinesRemoved);
        }

        // A DWG keeps whether a viewport is on in the flag 0x20000 of its status, not in group 68.
        [Theory]
        [InlineData(0, false)]
        [InlineData(1, true)]
        public void AViewportOfR12ThatIsOffStaysOffInADwg(int status, bool on)
        {
            DxfDatabase up = Read(Viewport(0, 0, on: status)).ConvertR12("AC1032", out _);
            Assert.Equal(on, OnlyViewport(up).On);
            var saved = new MemoryStream();

            DwgWriter.Write(up, saved);

            Assert.Equal(on, ViewportRead(saved.ToArray()).On);
        }

        [Fact]
        public void AViewportOfAnotherProgramThatIsOffStaysOffInADwg()
        {
            DxfDatabase up = Read(
                    Section("HEADER", Pairs("9|$ACADVER|1|AC1009"))
                        + Section("BLOCKS", string.Empty)
                        + Section(
                            "ENTITIES",
                            Pairs("0|VIEWPORT|5|F0|67|1|8|0|10|100|20|50|30|0|40|200|41|100|68|0|69|2")
                        )
                        + Pairs("0|EOF")
                )
                .ConvertR12("AC1032", out _);
            var saved = new MemoryStream();

            DwgWriter.Write(up, saved);

            Assert.False(ViewportRead(saved.ToArray()).On);
        }

        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1015")]
        public void AViewportOfADrawingOfR12KeepsItsViewInADwg(string version)
        {
            DxfDatabase db = Read(Viewport(0, 0, "0.3", "0.2"));
            string before = db.ToText();
            var saved = new MemoryStream();

            DwgWriter.Write(db, saved, version);

            DxfViewport viewport = ViewportRead(saved.ToArray());
            Assert.Equal(100.0, viewport.ViewHeight, 9);
            Assert.Equal(59.0, viewport.ViewCenter.X, 9);
            Assert.Equal(0.3, viewport.TwistAngle, 9);
            Assert.Equal(0.2, viewport.SnapAngle, 9);
            Assert.Equal(before, db.ToText());
        }

        // AutoCAD 2021 discards a file of R12 whose dimension has an empty name of a style.
        [Fact]
        public void ADimensionThatNamesNoStyleHasNoGroup3InR12()
        {
            var db = new DxfDatabase("AC1032");
            var picture = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(picture);
            picture.AppendEntity(new DxfLine(new GeoPoint3(0, 20, 0), new GeoPoint3(100, 20, 0)));
            db.ModelSpace.AppendEntity(
                new DxfRotatedDimension(
                    0,
                    new GeoPoint3(0, 0, 0),
                    new GeoPoint3(100, 0, 0),
                    new GeoPoint3(100, 20, 0),
                    string.Empty,
                    db.DimStyleTable["Standard"]
                )
                {
                    DimBlock = picture,
                }
            );
            string[] lines = Encoding.UTF8.GetString(Saved(db, "AC1032")).Replace("\r\n", "\n").Split('\n');
            int at = Array.IndexOf(lines, "DIMENSION");

            while (lines[at + 1].Trim() != "3")
            {
                at += 2;
            }

            lines[at + 2] = string.Empty;

            byte[] saved = Saved(Read(string.Join("\n", lines)), "AC1009");

            Assert.DoesNotContain(Records(saved, "DIMENSION").Single(), g => g[0] == "3");
        }

        // AutoCAD 2021's WBLOCK brings a layer named by extended data alone with its colour.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ACopyBringsTheLayerNamedByExtendedDataAloneAsItIs(bool inBlock)
        {
            var source = new DxfDatabase("AC1032");
            source.LayerTable.Add(new DxfLayerTableRecord { Name = "Nowhere", ColorIndex = 1 });
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0));
            DxfEntity copied = line;

            if (inBlock)
            {
                var block = new DxfBlockTableRecord { Name = "B" };
                source.BlockTable.Add(block);
                block.AppendEntity(line);
                copied = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
                source.ModelSpace.AppendEntity(copied);
            }
            else
            {
                source.ModelSpace.AppendEntity(line);
            }

            line.XData = new[] { new DxfTypedValue(1001, "ZZ"), new DxfTypedValue(1003, "Nowhere") };
            var target = new DxfDatabase("AC1032");

            source.WblockCloneObjects(new[] { copied }, target.ModelSpace);

            Assert.Equal(1, target.LayerTable["Nowhere"].ColorIndex);
        }

        // A drawing of R2018 with ordinary blocks beside the two spaces, their names replacing ZZ1, ZZ2 ... in the text, each
        // with a line at y = 1, 2 ... and inserted in model space. The library takes no such name by its API: AutoCAD 2021's
        // own R2018 of a drawing of R12 holds $MODEL_SPACE and $PAPER_SPACE so, empty.
        private static string WithBlocks(params string[] names)
        {
            var db = new DxfDatabase("AC1032");
            db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 100, 0), new GeoPoint3(10, 100, 0)));

            for (int i = 0; i < names.Length; i++)
            {
                var block = new DxfBlockTableRecord { Name = "ZZ" + (i + 1) };
                db.BlockTable.Add(block);
                block.AppendEntity(new DxfLine(new GeoPoint3(0, i + 1, 0), new GeoPoint3(10, i + 1, 0)));
                db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(20 * i, 0, 0), block));
            }

            string text = db.ToText();

            for (int i = 0; i < names.Length; i++)
            {
                text = text.Replace("ZZ" + (i + 1), names[i]);
            }

            return text;
        }

        // Each BLOCK of a text with the y of each line it holds.
        private static List<string> Blocks(byte[] file)
        {
            string[] lines = Encoding.UTF8.GetString(file).Replace("\r\n", "\n").Split('\n');
            var blocks = new List<string>();
            string type = null;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                string code = lines[i].Trim();

                if (code == "0")
                {
                    type = lines[i + 1];

                    if (type == "BLOCK")
                    {
                        blocks.Add(string.Empty);
                    }
                    else if (type == "ENDSEC" && blocks.Count > 0)
                    {
                        break;
                    }
                }
                else if (type == "BLOCK" && code == "2")
                {
                    blocks[blocks.Count - 1] = lines[i + 1];
                }
                else if (type == "LINE" && code == "20" && blocks.Count > 0)
                {
                    blocks[blocks.Count - 1] += " " + double.Parse(lines[i + 1], CultureInfo.InvariantCulture);
                }
            }

            return blocks;
        }

        private static IEnumerable<string> Inserts(byte[] file) => Records(file, "INSERT").Select(r => Value(r, "2"));

        // AutoCAD 2021 discards a file of R12 with two blocks of one name. It leaves out the ordinary block whose name comes to
        // that of a space, with what it holds, and its INSERT names the space's.
        [Theory]
        [InlineData("$MODEL_SPACE", "$PAPER_SPACE")]
        [InlineData("$Model_Space", "$paper_space")]
        [InlineData("$Model Space", "$PAPER{SPACE")]
        public void ABlockOfTheNameOfASpaceIsLeftOutOfR12(string model, string paper)
        {
            var said = new List<string>();

            byte[] saved = Encoding.UTF8.GetBytes(DxfVersionConverter.Convert(WithBlocks(model, paper), 1009, said));

            Assert.Equal(new[] { "$MODEL_SPACE", "$PAPER_SPACE" }, Blocks(saved));
            Assert.Equal(new[] { "$MODEL_SPACE", "$PAPER_SPACE" }, Inserts(saved));
            Assert.Single(said, s => s.Contains(model) && s.Contains("1 entity"));
            Assert.Single(said, s => s.Contains(paper) && s.Contains("1 entity"));
        }

        // Where a block is of the name already, one that only comes to it is numbered and kept, as AutoCAD 2021 keeps it.
        [Fact]
        public void ABlockThatComesToTheNameOfASpaceAfterAnotherIsNumbered()
        {
            byte[] saved = Saved(Read(WithBlocks("$Model Space", "$MODEL_SPACE")), "AC1009");

            Assert.Equal(new[] { "$MODEL_SPACE", "$PAPER_SPACE", "$MODEL_SPACE0 1" }, Blocks(saved));
            Assert.Equal(new[] { "$MODEL_SPACE0", "$MODEL_SPACE" }, Inserts(saved));
        }

        // AutoCAD 2021 keeps an ordinary block of the name, empty, for an INSERT of R12 that names a space, and its AUDIT finds
        // "BTR Id invalid" where the block is not there.
        [Fact]
        public void AnInsertOfASpaceInR12NamesABlockThatIsThere()
        {
            byte[] old = Saved(Read(WithBlocks("$MODEL_SPACE", "$PAPER_SPACE")), "AC1009");

            byte[] up = Saved(Read(old).ConvertR12("AC1032", out _), "AC1032");

            List<string> blocks = Blocks(up);
            Assert.Contains("$MODEL_SPACE", blocks);
            Assert.Contains("$PAPER_SPACE", blocks);
            Assert.Contains(Records(up, "BLOCK_RECORD"), r => Value(r, "2") == "$MODEL_SPACE");
            Assert.Equal(new[] { "$MODEL_SPACE", "$PAPER_SPACE" }, Inserts(up));

            // With no INSERT of them the spaces' blocks are the spaces alone, as before.
            byte[] empty = Saved(
                Read(Saved(new DxfDatabase("AC1032"), "AC1009")).ConvertR12("AC1032", out _),
                "AC1032"
            );
            Assert.DoesNotContain("$MODEL_SPACE", Blocks(empty));
        }
    }
}
