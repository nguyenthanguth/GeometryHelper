using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The definitions a bound external reference brings, as AutoCAD 2021's -XREF Bind brought them (accoreconsole, a host and
    /// a reference that both hold an image logo, underlays <c>plan - 1</c>, <c>sheet - Model</c> and <c>model - Model</c>, a
    /// multiline style XM, a multileader style XL, a table style XT and a material XMAT, each with another file or value).
    /// Bound, each entry came under <c>x$0$</c> and its own name (a multileader style under <c>Xref$0$</c>), but the material,
    /// merged by name; inserted, each was merged by name, the host's kept.
    /// </summary>
    public class DxfXrefBindDefinitionsTests
    {
        private static DxfDBDictionary Dictionary(DxfDatabase db, string name)
        {
            DxfDBDictionary root = db.NamedObjectsDictionary;

            if (!root.Contains(name))
            {
                root.Add(name, "DICTIONARY", b =>
                {
                    b.Group(100, "AcDbDictionary");
                    b.Group(281, "1");
                });
            }

            return (DxfDBDictionary)root.GetAt(name);
        }

        private static string[] Entries(DxfDatabase db, string dictionary) =>
            db.NamedObjectsDictionary.Contains(dictionary)
                ? Dictionary(db, dictionary)
                    .Cast<DxfDBDictionaryEntry>()
                    .Select(e => e.Key)
                    .OrderBy(k => k, StringComparer.Ordinal)
                    .ToArray()
                : new string[0];

        private static string[] Lines(string record) => record.TrimEnd('\n').Split('\n');

        private static string Value(string record, int code)
        {
            string[] lines = Lines(record);

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                if (lines[i].Trim() == code.ToString(System.Globalization.CultureInfo.InvariantCulture))
                {
                    return lines[i + 1].Trim();
                }
            }

            return null;
        }

        /// <summary>The name an entry of a dictionary holds what a group of a record of the drawing names; null for none.</summary>
        private static string Named(DxfDatabase db, string dictionary, string handle, int code)
        {
            string pointer = Value(Records(db.ToText()).First(r => HandleOf(r) == handle), code);
            return Dictionary(db, dictionary)
                .Cast<DxfDBDictionaryEntry>()
                .FirstOrDefault(e => e.Value != null && DxfDatabase.SameHandle(e.Value.Handle, pointer))
                .Key;
        }

        private static DxfUnknownEntity Underlay(DxfDatabase db, string kind, string path, string item, string entry)
        {
            DxfDBDictionary definitions = Dictionary(db, "ACAD_" + kind + "DEFINITIONS");
            DxfItem definition = definitions.Add(entry, kind + "DEFINITION", b =>
            {
                b.Group(100, "AcDbUnderlayDefinition");
                b.Group(1, path);
                b.Group(2, item);
            });
            var underlay = new DxfUnknownEntity(
                DxfFile.Detached(
                    kind + "UNDERLAY",
                    new List<DxfTypedValue>
                    {
                        new DxfTypedValue(100, "AcDbUnderlayReference"),
                        new DxfTypedValue(340, definition.Handle),
                        new DxfTypedValue(10, "0.0"),
                        new DxfTypedValue(20, "0.0"),
                        new DxfTypedValue(30, "0.0"),
                    }
                )
            );
            db.ModelSpace.AppendEntity(underlay);
            return underlay;
        }

        /// <summary>
        /// A drawing of a folder: an image and a PDF, DWF and DGN underlay of its files, a multiline of XM (elements the given
        /// offset either side), a multileader of XL, a table of XT, a line of the material XMAT and a layer of it, and a style
        /// of multilines, a table style and a material nothing draws by.
        /// </summary>
        private static DxfDatabase Drawing(string folder, double offset)
        {
            var db = new DxfDatabase("AC1032");
            DxfDBDictionary images = DxfRasterImageDef.CreateImageDictionary(db);
            var picture = new DxfRasterImageDef(folder + "/logo.png", new GeoVector2(4, 3));
            images.SetAt("logo", picture);
            db.ModelSpace.AppendEntity(new DxfRasterImage(picture));

            Underlay(db, "PDF", folder + "/plan.pdf", "1", "plan - 1");
            Underlay(db, "DWF", folder + "/sheet.dwf", "Model", "sheet - Model");
            Underlay(db, "DGN", folder + "/model.dgn", "Model", "model - Model");

            var settings = new DxfMlineStyleSettings { Description = folder };
            settings.Elements.Clear();
            settings.Elements.Add(new DxfMlineStyleElement(offset, DxfColor.ByLayer, "BYLAYER"));
            settings.Elements.Add(new DxfMlineStyleElement(-offset, DxfColor.ByLayer, "BYLAYER"));
            var builder = new DxfMlineBuilder(db.AddMlineStyle("XM", settings));
            builder.Points.Add(new GeoPoint3(0, 20, 0));
            builder.Points.Add(new GeoPoint3(30, 20, 0));
            db.ModelSpace.AppendEntity(builder.Build());
            db.AddMlineStyle("UNUSED", settings);

            Dictionary(db, "ACAD_MLEADERSTYLE").SetAt("Standard", new DxfMLeaderStyle());
            Dictionary(db, "ACAD_TABLESTYLE").SetAt("Standard", new DxfTableStyle());

            if (!Entries(db, "ACAD_MLINESTYLE").Contains("Standard", StringComparer.OrdinalIgnoreCase))
            {
                db.AddMlineStyle("Standard", new DxfMlineStyleSettings());
            }

            Dictionary(db, "ACAD_MLEADERSTYLE").SetAt("XL", new DxfMLeaderStyle());
            var leader = new DxfMLeader();
            db.ModelSpace.AppendEntity(leader);
            leader.MLeaderStyle = "XL";

            Dictionary(db, "ACAD_TABLESTYLE").SetAt("XT", new DxfTableStyle());
            Dictionary(db, "ACAD_TABLESTYLE").SetAt("XTU", new DxfTableStyle());
            var table = new DxfTable(new GeoPoint3(0, 80, 0), 2, 2, 5, 10);
            db.ModelSpace.AppendEntity(table);

            DxfDBDictionary materials = Dictionary(db, "ACAD_MATERIAL");

            foreach (string material in new[] { "XMAT", "XMATU" })
            {
                materials.Add(material, "MATERIAL", b =>
                {
                    b.Group(100, "AcDbMaterial");
                    b.Group(1, material);
                    b.Group(2, folder);
                });
            }

            db.LayerTable.Add(new DxfLayerTableRecord { Name = "STEEL" });
            db.ModelSpace.AppendEntity(
                new DxfLine(new GeoPoint3(0, 100, 0), new GeoPoint3(10, 100, 0)) { Layer = "STEEL" }
            );

            // The table drawn by XT, and the line and its layer of the material: set in the text, as the file holds them.
            string text = db.ToText();
            string styleWas = Value(Records(text).First(r => HandleOf(r) == table.Handle), 342);
            string style = Dictionary(db, "ACAD_TABLESTYLE").GetAt("XT").Handle;
            string materialOf = materials.GetAt("XMAT").Handle;

            foreach (string record in Records(text).ToArray())
            {
                if (record.StartsWith("  0\nACAD_TABLE\n", StringComparison.Ordinal))
                {
                    text = text.Replace(record, record.Replace("342\n" + styleWas + "\n", "342\n" + style + "\n"));
                }
                else if (record.StartsWith("  0\nLINE\n", StringComparison.Ordinal))
                {
                    text = text.Replace(
                        record,
                        record.Replace("  8\nSTEEL\n", "  8\nSTEEL\n347\n" + materialOf + "\n")
                    );
                }
                else if (record.StartsWith("  0\nLAYER\n", StringComparison.Ordinal) && record.Contains("\nSTEEL\n"))
                {
                    text = text.Replace(record, record + "347\n" + materialOf + "\n");
                }
            }

            return DxfDatabase.Parse(text);
        }

        private static DxfDatabase Host(out DxfBlockTableRecord x, bool drawn)
        {
            DxfDatabase db = drawn ? Drawing("a", 1) : new DxfDatabase("AC1032");

            if (drawn)
            {
                db.LayerTable["STEEL"].Name = "IRON";
            }

            x = db.AttachXref("x.dxf", "x");
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(200, 0, 0), x));
            return db;
        }

        private static T Single<T>(DxfBlockTableRecord block)
            where T : DxfEntity => Assert.Single(block.Cast<DxfEntity>().OfType<T>());

        private static DxfUnknownEntity Unknown(DxfBlockTableRecord block, string type) =>
            Assert.Single(block.Cast<DxfEntity>().OfType<DxfUnknownEntity>(), e => e.DxfName == type);

        private static string UnderlayFile(DxfDatabase db, DxfBlockTableRecord block, string kind)
        {
            DxfEntity underlay =
                kind == "PDF"
                    ? block.Cast<DxfEntity>().Single(e => e.DxfName == "PDFUNDERLAY")
                    : Unknown(block, kind + "UNDERLAY");
            string pointer = Value(Records(db.ToText()).First(r => HandleOf(r) == underlay.Handle), 340);
            return Value(Records(db.ToText()).First(r => HandleOf(r) == pointer), 1);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ABoundReference_BringsItsDefinitionsUnderItsName_EachReferenceKeepingItsOwnFile(bool drawn)
        {
            DxfDatabase db = Host(out DxfBlockTableRecord x, drawn);

            db.BindXref(x, Drawing("b", 2), false);

            Assert.Equal("b/logo.png", Single<DxfRasterImage>(x).ImageDef.SourceFileName);
            Assert.Equal(drawn ? new[] { "logo", "x$0$logo" } : new[] { "x$0$logo" }, Entries(db, "ACAD_IMAGE_DICT"));

            foreach (
                (string kind, string file, string entry) in new[]
                {
                    ("PDF", "plan.pdf", "plan - 1"),
                    ("DWF", "sheet.dwf", "sheet - Model"),
                    ("DGN", "model.dgn", "model - Model"),
                }
            )
            {
                Assert.Equal("b/" + file, UnderlayFile(db, x, kind));
                Assert.Equal(
                    drawn ? new[] { entry, "x$0$" + entry } : new[] { "x$0$" + entry },
                    Entries(db, "ACAD_" + kind + "DEFINITIONS")
                );
            }

            DxfUnknownEntity mline = Unknown(x, "MLINE");
            Assert.Equal("x$0$XM", Named(db, "ACAD_MLINESTYLE", mline.Handle, 340));
            Assert.Equal("X$0$XM", Value(Records(db.ToText()).First(r => HandleOf(r) == mline.Handle), 2));
            Assert.Equal("Xref$0$XL", Single<DxfMLeader>(x).MLeaderStyle);
            Assert.Equal("x$0$XT", Single<DxfTable>(x).TableStyleName);
            Assert.Contains("x$0$UNUSED", Entries(db, "ACAD_MLINESTYLE"));
            Assert.Contains("x$0$STANDARD", Entries(db, "ACAD_MLINESTYLE"));
            Assert.Contains("x$0$XTU", Entries(db, "ACAD_TABLESTYLE"));
            Assert.Contains("x$0$Standard", Entries(db, "ACAD_TABLESTYLE"));
            Assert.DoesNotContain("Xref$0$Standard", Entries(db, "ACAD_MLEADERSTYLE"));

            // The materials are merged by name, the drawing's own kept; the unused one comes too.
            DxfDBDictionary materials = Dictionary(db, "ACAD_MATERIAL");
            Assert.Contains("XMATU", Entries(db, "ACAD_MATERIAL"));
            Assert.Equal("XMAT", Named(db, "ACAD_MATERIAL", Single<DxfLine>(x).Handle, 347));
            Assert.Equal(
                drawn ? "a" : "b",
                Value(Records(db.ToText()).First(r => HandleOf(r) == materials.GetAt("XMAT").Handle), 2)
            );
            string layer = db.LayerTable["x$0$STEEL"].Handle;
            Assert.Equal("XMAT", Named(db, "ACAD_MATERIAL", layer, 347));

            string saved = db.ToText();
            DxfDatabase read = DxfDatabase.Parse(saved);
            Assert.Equal("b/logo.png", Single<DxfRasterImage>(read.BlockTable["x"]).ImageDef.SourceFileName);
            Assert.Equal("b/plan.pdf", UnderlayFile(read, read.BlockTable["x"], "PDF"));
        }

        [Fact]
        public void ABoundReference_RaisesTheNumberPastAnEntryTheDrawingHas()
        {
            DxfDatabase db = Host(out DxfBlockTableRecord x, false);
            db.AddMlineStyle("x$0$XM", new DxfMlineStyleSettings());
            Dictionary(db, "ACAD_MLEADERSTYLE").SetAt("Xref$0$XL", new DxfMLeaderStyle());

            db.BindXref(x, Drawing("b", 2), false);

            Assert.Equal("x$1$XM", Named(db, "ACAD_MLINESTYLE", Unknown(x, "MLINE").Handle, 340));
            Assert.Equal("Xref$1$XL", Single<DxfMLeader>(x).MLeaderStyle);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AnInsertedReference_MergesItsDefinitionsByName_TheDrawingsOwnKept(bool drawn)
        {
            DxfDatabase db = Host(out DxfBlockTableRecord x, drawn);
            string folder = drawn ? "a" : "b";

            db.BindXref(x, Drawing("b", 2), true);

            Assert.Equal(folder + "/logo.png", Single<DxfRasterImage>(x).ImageDef.SourceFileName);
            Assert.Equal(new[] { "logo" }, Entries(db, "ACAD_IMAGE_DICT"));
            Assert.Equal(folder + "/plan.pdf", UnderlayFile(db, x, "PDF"));
            Assert.Equal(folder + "/sheet.dwf", UnderlayFile(db, x, "DWF"));
            Assert.Equal(folder + "/model.dgn", UnderlayFile(db, x, "DGN"));
            Assert.Equal(new[] { "plan - 1" }, Entries(db, "ACAD_PDFDEFINITIONS"));
            // A multiline style unlike the drawing's own of that name comes under the first free one, as AutoCAD 2021 brings it.
            Assert.Equal(drawn ? "XM1" : "XM", Named(db, "ACAD_MLINESTYLE", Unknown(x, "MLINE").Handle, 340));
            Assert.Equal("XL", Single<DxfMLeader>(x).MLeaderStyle);
            Assert.Equal("XT", Single<DxfTable>(x).TableStyleName);
            Assert.Contains("UNUSED", Entries(db, "ACAD_MLINESTYLE"));
            Assert.Contains("XTU", Entries(db, "ACAD_TABLESTYLE"));
            Assert.Contains("XMATU", Entries(db, "ACAD_MATERIAL"));
            Assert.DoesNotContain("x$0$", db.ToText(), StringComparison.Ordinal);
        }

        [Fact]
        public void AnInsertedDrawing_BringsTheDefinitionsItsEntitiesDrawBy()
        {
            var db = new DxfDatabase("AC1032");

            DxfBlockTableRecord block = db.Insert("INS", Drawing("b", 2), true);

            Assert.Equal("b/plan.pdf", UnderlayFile(db, block, "PDF"));
            Assert.Equal("b/sheet.dwf", UnderlayFile(db, block, "DWF"));
            Assert.Equal("XM", Named(db, "ACAD_MLINESTYLE", Unknown(block, "MLINE").Handle, 340));
            Assert.Equal("XL", Single<DxfMLeader>(block).MLeaderStyle);
            Assert.Equal("XT", Single<DxfTable>(block).TableStyleName);
            Assert.Equal("XMAT", Named(db, "ACAD_MATERIAL", Single<DxfLine>(block).Handle, 347));
        }

        /// <summary>
        /// A drawing of styles that name records and blocks: a multiline style whose elements take the linetype DASHM, a
        /// table style of the text style NOTEST, and a multileader style of the text style NOTESL, the linetype DASHL, the
        /// arrow block ARROW and the content block TAG; a multiline, a table and a multileader of them.
        /// </summary>
        private static DxfDatabase Styled()
        {
            var db = new DxfDatabase("AC1032");

            foreach (string name in new[] { "NOTEST", "NOTESL" })
            {
                db.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = name, FileName = "simplex.shx" });
            }

            foreach (string name in new[] { "DASHM", "DASHL" })
            {
                db.LinetypeTable.Add(new DxfLinetypeTableRecord { Name = name });
            }

            foreach (string name in new[] { "ARROW", "TAG" })
            {
                var block = new DxfBlockTableRecord { Name = name };
                db.BlockTable.Add(block);
                block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 0, 0)));
            }

            var settings = new DxfMlineStyleSettings();
            settings.Elements.Clear();
            settings.Elements.Add(new DxfMlineStyleElement(1, DxfColor.ByLayer, "DASHM"));
            settings.Elements.Add(new DxfMlineStyleElement(-1, DxfColor.ByLayer, "DASHM"));
            var builder = new DxfMlineBuilder(db.AddMlineStyle("XM", settings));
            builder.Points.Add(new GeoPoint3(0, 20, 0));
            builder.Points.Add(new GeoPoint3(30, 20, 0));
            db.ModelSpace.AppendEntity(builder.Build());

            Dictionary(db, "ACAD_TABLESTYLE").SetAt("Standard", new DxfTableStyle());
            var tables = new DxfTableStyle();
            Dictionary(db, "ACAD_TABLESTYLE").SetAt("XT", tables);
            tables.SetTextStyle("NOTEST", DxfRowType.TitleRow | DxfRowType.HeaderRow | DxfRowType.DataRow);
            var table = new DxfTable(new GeoPoint3(0, 80, 0), 2, 2, 5, 10);
            db.ModelSpace.AppendEntity(table);

            Dictionary(db, "ACAD_MLEADERSTYLE").SetAt("Standard", new DxfMLeaderStyle());
            var leaders = new DxfMLeaderStyle();
            Dictionary(db, "ACAD_MLEADERSTYLE").SetAt("XL", leaders);
            leaders.TextStyle = db.TextStyleTable["NOTESL"];
            leaders.LeaderLineLinetype = db.LinetypeTable["DASHL"];
            leaders.ArrowSymbol = db.BlockTable["ARROW"];
            leaders.Block = db.BlockTable["TAG"];
            var leader = new DxfMLeader();
            db.ModelSpace.AppendEntity(leader);
            leader.MLeaderStyle = "XL";

            string text = db.ToText();
            string styleWas = Value(Records(text).First(r => HandleOf(r) == table.Handle), 342);
            string style = Dictionary(db, "ACAD_TABLESTYLE").GetAt("XT").Handle;

            foreach (string record in Records(text).ToArray())
            {
                if (record.StartsWith("  0\nACAD_TABLE\n", StringComparison.Ordinal))
                {
                    text = text.Replace(record, record.Replace("342\n" + styleWas + "\n", "342\n" + style + "\n"));
                }
            }

            return DxfDatabase.Parse(text);
        }

        private static void AssertStylesWhole(DxfDatabase db)
        {
            Assert.True(db.TextStyleTable.Has("NOTEST"), "NOTEST");
            Assert.True(db.TextStyleTable.Has("NOTESL"), "NOTESL");
            Assert.True(db.LinetypeTable.Has("DASHM"), "DASHM");
            Assert.True(db.LinetypeTable.Has("DASHL"), "DASHL");
            Assert.True(db.BlockTable.Has("ARROW"), "ARROW");
            Assert.True(db.BlockTable.Has("TAG"), "TAG");
            Assert.Single(db.BlockTable["ARROW"].Cast<DxfEntity>());
            var leaders = (DxfMLeaderStyle)Dictionary(db, "ACAD_MLEADERSTYLE").GetAt("XL");
            Assert.Equal("NOTESL", leaders.TextStyle?.Name);
            Assert.Equal("DASHL", leaders.LeaderLineLinetype?.Name);
            Assert.Equal("ARROW", leaders.ArrowSymbol?.Name);
            Assert.Equal("TAG", leaders.Block?.Name);
            var tables = (DxfTableStyle)Dictionary(db, "ACAD_TABLESTYLE").GetAt("XT");
            Assert.Equal("NOTEST", tables.TextStyleName(DxfRowType.DataRow));
            var mline = (DxfMlineStyle)Dictionary(db, "ACAD_MLINESTYLE").GetAt("XM");
            Assert.All(mline.Elements, e => Assert.Equal("DASHM", e.Linetype));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public void ACopiedStyle_BringsTheRecordsAndBlocksItNames(int how)
        {
            DxfDatabase source = Styled();
            var db = new DxfDatabase("AC1032");

            if (how == 0)
            {
                source.WblockCloneObjects(source.ModelSpace.Cast<DxfEntity>().ToList(), db.ModelSpace);
            }
            else if (how == 1)
            {
                db.Insert("INS", source, true);
            }
            else
            {
                // Each entity alone, as a paste of one copies it.
                foreach (DxfEntity entity in source.ModelSpace.Cast<DxfEntity>().ToList())
                {
                    source.WblockCloneObjects(new List<DxfEntity> { entity }, db.ModelSpace);
                }
            }

            AssertStylesWhole(db);
            string saved = db.ToText();
            AssertStylesWhole(DxfDatabase.Parse(saved));
            Keep("styled" + how, db);
        }

        private static void Keep(string name, DxfDatabase db)
        {
            string folder = Environment.GetEnvironmentVariable("GHBN1_KEEP");

            if (folder != null)
            {
                db.Save(System.IO.Path.Combine(folder, name + ".dxf"));
                GeometryHelper.Dwg.DwgWriter.Write(db, System.IO.Path.Combine(folder, name + ".dwg"));
            }
        }

        public static IEnumerable<object[]> BrokenDictionaries() =>
            from name in new[] { "ACAD_MLINESTYLE", "ACAD_TABLESTYLE", "ACAD_MLEADERSTYLE" }
            from missing in new[] { true, false }
            from insert in new[] { false, true }
            select new object[] { name, missing, insert };

        [Theory]
        [MemberData(nameof(BrokenDictionaries))]
        public void ACopyIntoADrawingWithABrokenStyleDictionary_IsMade(string name, bool missing, bool insert)
        {
            DxfDatabase source = Styled();
            var db = new DxfDatabase("AC1032");
            DxfDBDictionary root = db.NamedObjectsDictionary;

            if (root.Contains(name))
            {
                root.Remove(name);
            }

            // The entry names a handle of no object, or an object that is no dictionary.
            string handle = missing ? "FFFF0" : root.Add("MINE", "XRECORD", b => b.Group(100, "AcDbXrecord")).Handle;
            root.AddEntry(name, handle);

            IEnumerable<DxfEntity> copies;

            if (insert)
            {
                copies = db.Insert("INS", source, true).Cast<DxfEntity>();
            }
            else
            {
                source.WblockCloneObjects(source.ModelSpace.Cast<DxfEntity>().ToList(), db.ModelSpace);
                copies = db.ModelSpace.Cast<DxfEntity>();
            }

            Assert.Equal(3, copies.Count());
        }
    }
}
