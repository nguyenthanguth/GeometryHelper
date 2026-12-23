using System;
using System.Collections.Generic;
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
        private static string Viewport(int isopair, int hidden) =>
            Section("HEADER", Pairs("9|$ACADVER|1|AC1009"))
            + Section("BLOCKS", string.Empty)
            + Section(
                "ENTITIES",
                Pairs(
                    "0|VIEWPORT|5|F0|67|1|8|0|10|100|20|50|30|0|40|200|41|100|68|1|69|2|1001|ACAD|1000|MVIEW|1002|{|1070|16"
                        + "|1010|0|1020|0|1030|0|1010|0|1020|0|1030|1|1040|0|1040|100|1040|59|1040|43|1040|50|1040|0|1040|0"
                        + "|1070|0|1070|100|1070|1|1070|1|1070|0|1070|0|1070|1|1070|"
                        + isopair
                        + "|1040|0|1040|0|1040|0|1040|0.5|1040|0.5|1040|0.5|1040|0.5|1070|"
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

        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1015")]
        [InlineData("AC1009")]
        public void AnApplicationNamedOnAnAttributeAloneIsRegisteredByACopy(string version)
        {
            var source = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "B" };
            source.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            source.ModelSpace.AppendEntity(insert);
            var attribute = new DxfAttributeReference { Tag = "T", TextString = "v" };
            insert.AttributeCollection.AppendAttribute(attribute);
            attribute.XData = new[] { new DxfTypedValue(1001, "OnTheAttribute"), new DxfTypedValue(1000, "x") };
            DxfDatabase target =
                version == "AC1009"
                    ? Read(
                        Section("HEADER", Pairs("9|$ACADVER|1|AC1009"))
                            + Section("TABLES", Pairs("0|TABLE|2|APPID|70|1|0|APPID|2|ACAD|70|0|0|ENDTAB"))
                            + Section("BLOCKS", string.Empty)
                            + Section("ENTITIES", string.Empty)
                            + Pairs("0|EOF")
                    )
                    : new DxfDatabase(version);

            source.WblockCloneObjects(new[] { insert }, target.ModelSpace);

            var saved = new MemoryStream();
            target.Save(saved);
            Assert.Contains(Records(saved.ToArray(), "ATTRIB").Single(), g => g[1] == "OnTheAttribute");
            Assert.Contains(Records(saved.ToArray(), "APPID"), r =>
                string.Equals(Value(r, "2"), "OnTheAttribute", StringComparison.OrdinalIgnoreCase)
            );
        }
    }
}
