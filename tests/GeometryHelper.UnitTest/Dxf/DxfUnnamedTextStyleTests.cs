using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A TEXT, MTEXT, ATTRIB or ATTDEF of a DXF with no group 7 is of the first record of the STYLE table, and a DIMSTYLE with
    /// no group 340 of Standard, as AutoCAD 2021 reads them (probed in accoreconsole with the table in either order).
    /// </summary>
    public class DxfUnnamedTextStyleTests
    {
        // A drawing of a TEXT, an MTEXT and an INSERT with an ATTRIB, none naming a style, its STYLE table in the order given.
        private static string Drawn(params string[] styles)
        {
            var db = new DxfDatabase("AC1027");

            foreach (string name in new[] { "MY", "Notes" })
            {
                db.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = name, FileName = "txt.shx" });
            }

            db.ModelSpace.AppendEntity(
                new DxfDBText
                {
                    TextString = "text",
                    Height = 2.5,
                    Position = new GeoPoint3(1, 2, 0),
                }
            );
            db.ModelSpace.AppendEntity(new DxfMText { Contents = "lines", TextHeight = 2.5 });
            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            var reference = new DxfBlockReference(new GeoPoint3(0, 0, 0), db.BlockTable["B"]);
            db.ModelSpace.AppendEntity(reference);
            reference.AttributeCollection.AppendAttribute(
                new DxfAttributeReference
                {
                    Tag = "T",
                    TextString = "value",
                    Height = 2.5,
                }
            );

            string text = db.ToText().Replace("\r\n", "\n");
            text = System.Text.RegularExpressions.Regex.Replace(text, @"\n  7\nStandard(?=\n)", string.Empty);

            // The STYLE records put in the order asked, the others dropped.
            int from = text.IndexOf("\n  0\nSTYLE\n", StringComparison.Ordinal);
            int to = text.IndexOf("\n  0\nENDTAB", from, StringComparison.Ordinal);
            string[] records = text.Substring(from, to - from)
                .Split(new[] { "\n  0\nSTYLE\n" }, StringSplitOptions.RemoveEmptyEntries);
            string ordered = string.Concat(
                styles.Select(s => "\n  0\nSTYLE\n" + records.Single(r => r.Contains("\n  2\n" + s + "\n")))
            );
            return text.Substring(0, from) + ordered + text.Substring(to);
        }

        private static string[] Styles(DxfDatabase db) =>
            db
                .ModelSpace.Cast<DxfEntity>()
                .SelectMany(e => e is DxfBlockReference r ? r.AttributeCollection.Cast<DxfEntity>() : new[] { e })
                .Select(e => e is DxfMText m ? m.TextStyleName : ((DxfDBText)e).TextStyleName)
                .ToArray();

        [Theory]
        [InlineData("Standard", "MY", "Standard")]
        [InlineData("MY", "Standard", "MY")]
        [InlineData("Notes", "MY", "Notes")]
        [InlineData("MY", "Notes", "MY")]
        public void ATextThatNamesNoStyle_IsOfTheFirstOfTheTable(string first, string second, string read)
        {
            DxfDatabase db = DxfDatabase.Parse(Drawn(first, second));

            string now = db.ToText().Replace("\r\n", "\n");
            Assert.True(
                Styles(db).All(s => s == read),
                now.Substring(now.IndexOf("ATTRIB", StringComparison.Ordinal), 300).Replace("\n", " ")
            );
            Assert.Equal(new[] { read, read, read }, Styles(db));
            Assert.All(db.ModelSpace.OfType<DxfDBText>(), t => Assert.Equal(read, t.TextStyle.Name));

            // Saved, as a DXF and as a DWG, it is of that style still.
            var stream = new MemoryStream();
            db.Save(stream);
            Assert.Equal(new[] { read, read, read }, Styles(DxfDatabase.Open(new MemoryStream(stream.ToArray()))));
            var dwg = new MemoryStream();
            DwgWriter.Write(db, dwg);
            dwg.Position = 0;
            Assert.Equal(new[] { read, read, read }, Styles(DwgReader.Open(dwg)));
        }

        [Fact]
        public void AFileOfStandardFirst_IsSavedAsItWas()
        {
            string text = Drawn("Standard", "MY");
            DxfDatabase db = DxfDatabase.Parse(text);

            Assert.Equal(text, db.ToText().Replace("\r\n", "\n"));
        }

        [Fact]
        public void ATextMadeInADrawingWhoseFirstStyleIsNotStandard_IsStillOfStandardOnceSaved()
        {
            var made = DxfDatabase.Parse(Drawn("MY", "Standard"));
            var text = new DxfDBText { TextString = "new", Height = 2.5 };
            var lines = new DxfMText { Contents = "new", TextHeight = 2.5 };
            made.ModelSpace.AppendEntity(text);
            made.ModelSpace.AppendEntity(lines);
            var stream = new MemoryStream();
            made.Save(stream);
            DxfDatabase read = DxfDatabase.Open(new MemoryStream(stream.ToArray()));

            Assert.Equal("Standard", text.TextStyleName);
            Assert.Equal("Standard", ((DxfDBText)read.GetObject(text.Handle)).TextStyleName);
            Assert.Equal("Standard", ((DxfMText)read.GetObject(lines.Handle)).TextStyleName);
        }

        // Texts of a drawing of Standard first, which name none, brought into one whose first style is another.
        [Theory]
        [InlineData("wblock")]
        [InlineData("insert")]
        [InlineData("clone")]
        public void ATextCopiedIntoSuchADrawing_KeepsItsStyle(string how)
        {
            DxfDatabase source = DxfDatabase.Parse(Drawn("Standard", "MY"));
            DxfDatabase target = DxfDatabase.Parse(Drawn("MY", "Standard"));
            int had = target.ModelSpace.Cast<DxfEntity>().Count();

            if (how == "wblock")
            {
                source.WblockCloneObjects(source.ModelSpace.Cast<DxfEntity>().ToList(), target.ModelSpace);
            }
            else if (how == "insert")
            {
                target.Insert("Copied", source, false);
                target.ModelSpace.AppendEntity(
                    new DxfBlockReference(new GeoPoint3(0, 0, 0), target.BlockTable["Copied"])
                );
            }
            else
            {
                foreach (DxfEntity entity in source.ModelSpace.Cast<DxfEntity>().ToList())
                {
                    target.ModelSpace.AppendEntity((DxfEntity)entity.Clone());
                }
            }

            var stream = new MemoryStream();
            target.Save(stream);
            DxfDatabase read = DxfDatabase.Open(new MemoryStream(stream.ToArray()));
            DxfEntity[] copied =
                how == "insert"
                    ? read.BlockTable["Copied"].Cast<DxfEntity>().ToArray()
                    : read.ModelSpace.Cast<DxfEntity>().Skip(had).ToArray();

            Assert.Equal("Standard", Assert.Single(copied.OfType<DxfDBText>()).TextStyleName);
            Assert.Equal("Standard", Assert.Single(copied.OfType<DxfMText>()).TextStyleName);
            Assert.Equal(
                "Standard",
                Assert.Single(copied.OfType<DxfBlockReference>()).AttributeCollection[0] is DxfAttributeReference a
                    ? a.TextStyleName
                    : null
            );
        }

        // What is not edited is saved as it was: the style is read where the file names none, and no 7 is written for it.
        [Theory]
        [InlineData("MY", "Standard")]
        [InlineData("Notes", "MY")]
        public void AFileOfAnotherFirstStyle_NotEdited_IsSavedByteForByte(string first, string second)
        {
            // Opened once and saved, so that what a save completes in any file is in it.
            var completed = new MemoryStream();
            DxfDatabase.Parse(Drawn(first, second)).Save(completed);
            string text = Encoding.UTF8.GetString(completed.ToArray());
            text = Regex.Replace(
                text,
                @"(?<=\n)  7\r?\n(Standard|MY|Notes)\r?\n(?=( 10|100|101| 73| 50| 72)\r?\n)",
                string.Empty
            );
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            DxfDatabase db = DxfDatabase.Open(new MemoryStream(bytes));
            Assert.Equal(new[] { first, first, first }, Styles(db));
            var stream = new MemoryStream();
            db.Save(stream);

            Assert.Equal(text, Encoding.UTF8.GetString(stream.ToArray()));
            Assert.Equal(bytes, stream.ToArray());
            Assert.Equal(text, db.ToText());

            // Read and saved once more, after the save that left the records as read.
            Assert.Equal(new[] { first, first, first }, Styles(db));
        }

        [Fact]
        public void OfSuchAFile_OnlyTheTextEditedIsWrittenWithItsStyle()
        {
            DxfDatabase db = DxfDatabase.Parse(Drawn("MY", "Standard"));
            DxfDBText edited = db.ModelSpace.OfType<DxfDBText>().Single();
            edited.TextString = "other";
            var stream = new MemoryStream();
            db.Save(stream);
            string saved = Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n");

            Assert.Single(Regex.Matches(saved, @"\n  7\nMY(?=\n)").Cast<Match>());
            Assert.Equal(new[] { "MY", "MY", "MY" }, Styles(DxfDatabase.Open(new MemoryStream(stream.ToArray()))));
        }

        [Fact]
        public void OfSuchAFile_AFirstStyleRenamed_IsNamedInEveryText()
        {
            DxfDatabase db = DxfDatabase.Parse(Drawn("MY", "Standard"));
            db.TextStyleTable["MY"].Name = "Other";
            var stream = new MemoryStream();
            db.Save(stream);

            Assert.Equal(
                new[] { "Other", "Other", "Other" },
                Styles(DxfDatabase.Open(new MemoryStream(stream.ToArray())))
            );
        }

        // Another version, a DWG, a step of an undo list and a copy into another drawing are of the style read.
        [Theory]
        [InlineData("AC1009")]
        [InlineData("AC1015")]
        [InlineData("AC1032")]
        [InlineData("dwg")]
        [InlineData("state")]
        [InlineData("insert")]
        public void OfSuchAFile_WhatIsWrittenElsewhereKeepsTheStyle(string how)
        {
            DxfDatabase db = DxfDatabase.Parse(Drawn("MY", "Standard"));
            var stream = new MemoryStream();
            DxfDatabase read;

            if (how == "dwg")
            {
                DwgWriter.Write(db, stream);
                stream.Position = 0;
                read = DwgReader.Open(stream);
            }
            else if (how == "state")
            {
                db.SaveState(stream);
                read = DxfDatabase.OpenState(new MemoryStream(stream.ToArray()));
            }
            else if (how == "insert")
            {
                read = DxfDatabase.Parse(Drawn("Standard", "MY"));
                read.Insert("Copied", db, false);
                Assert.Equal(
                    "MY",
                    read.BlockTable["Copied"].Cast<DxfEntity>().OfType<DxfDBText>().Single().TextStyleName
                );
                return;
            }
            else
            {
                db.Save(stream, how);
                read = DxfDatabase.Open(new MemoryStream(stream.ToArray()));
            }

            // R12 has no MTEXT: its words are written as something else there.
            Assert.Equal(how == "AC1009" ? new[] { "MY", "MY" } : new[] { "MY", "MY", "MY" }, Styles(read));
        }

        // In a file of R12 it is of Standard whatever the table's order, as AutoCAD 2021 reads the R12 DXF it wrote itself
        // with the STYLE records swapped.
        [Theory]
        [InlineData("AC1009")]
        [InlineData("AC1032")]
        [InlineData("dwg")]
        public void InAFileOfR12_ATextThatNamesNoStyle_IsOfStandard(string how)
        {
            string text =
                string.Join(
                    "\n",
                    "  0|SECTION|  2|HEADER|  9|$ACADVER|  1|AC1009|  0|ENDSEC|  0|SECTION|  2|TABLES|  0|TABLE|  2|STYLE| 70|2"
                        .Split('|')
                        .Concat(
                            new[] { "MY", "STANDARD" }.SelectMany(n =>
                                (
                                    "  0|STYLE|  2|" + n + "| 70|0| 40|0.0| 41|1.0| 50|0.0| 71|0| 42|2.5|  3|txt|  4|"
                                ).Split('|')
                            )
                        )
                        .Concat(
                            "  0|ENDTAB|  0|ENDSEC|  0|SECTION|  2|ENTITIES|  0|TEXT|  8|0| 10|0| 20|0| 30|0| 40|2.5|  1|abc|  0|ENDSEC|  0|EOF".Split(
                                '|'
                            )
                        )
                ) + "\n";
            DxfDatabase db = DxfDatabase.Parse(text);

            Assert.Equal(new[] { "Standard" }, Styles(db), StringComparer.OrdinalIgnoreCase);

            var stream = new MemoryStream();
            DxfDatabase read;

            if (how == "dwg")
            {
                DwgWriter.Write(db, stream, "AC1032");
                stream.Position = 0;
                read = DwgReader.Open(stream);
            }
            else if (how == "AC1032")
            {
                read = db.ConvertR12(how, out _);
            }
            else
            {
                db.Save(stream, how);
                read = DxfDatabase.Open(new MemoryStream(stream.ToArray()));
            }

            Assert.Equal(new[] { "Standard" }, Styles(read), StringComparer.OrdinalIgnoreCase);
        }

        [Fact]
        public void ADimensionStyleThatNamesNoTextStyle_IsOfStandard()
        {
            var db = new DxfDatabase("AC1027");
            db.DimStyleTable.Add(new DxfDimStyleTableRecord { Name = "D" });
            string text = db.ToText().Replace("\r\n", "\n");
            int at = text.IndexOf("\n  2\nD\n", StringComparison.Ordinal);
            int end = text.IndexOf("\n  0\n", at, StringComparison.Ordinal);
            string record = System.Text.RegularExpressions.Regex.Replace(
                text.Substring(at, end - at),
                @"\n340\n[0-9A-F]+",
                string.Empty
            );
            DxfDatabase read = DxfDatabase.Parse(text.Substring(0, at) + record + text.Substring(end));
            var style = (DxfDimStyleTableRecord)read.DimStyleTable["D"];

            Assert.Equal("Standard", style.Dimtxsty.Name);

            var dwg = new MemoryStream();
            DwgWriter.Write(read, dwg);
            dwg.Position = 0;
            Assert.Equal("Standard", ((DxfDimStyleTableRecord)DwgReader.Open(dwg).DimStyleTable["D"]).Dimtxsty.Name);
        }
    }
}
