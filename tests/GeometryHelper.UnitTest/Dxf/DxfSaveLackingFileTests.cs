using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A drawing of R13 or later that lacks sections, tables or records AutoCAD 2021 opens a file with: saved, it has them.
    /// What AutoCAD demands was measured by taking one thing at a time out of a complete drawing of each version from R2000
    /// to R2018; with any of these out it discards the file or crashes.
    /// </summary>
    public class DxfSaveLackingFileTests
    {
        private static readonly string[] Tables =
        {
            "VPORT",
            "LTYPE",
            "LAYER",
            "STYLE",
            "VIEW",
            "UCS",
            "APPID",
            "DIMSTYLE",
            "BLOCK_RECORD",
        };

        private sealed class Pair
        {
            internal int Code;
            internal string Value;
        }

        private static List<List<Pair>> Records(string text)
        {
            string[] lines = text.Replace("\r", string.Empty).Split('\n');
            var records = new List<List<Pair>>();

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                var pair = new Pair { Code = int.Parse(lines[i].Trim()), Value = lines[i + 1] };

                if (pair.Code == 0 || records.Count == 0)
                {
                    records.Add(new List<Pair>());
                }

                records[records.Count - 1].Add(pair);
            }

            return records;
        }

        private static string Text(IEnumerable<List<Pair>> records) =>
            string.Concat(records.SelectMany(r => r).Select(p => p.Code + "\n" + p.Value + "\n"));

        private static string First(List<Pair> record, int code) => record.Find(p => p.Code == code)?.Value;

        private static List<List<Pair>> Section(List<List<Pair>> records, string name)
        {
            int from = records.FindIndex(r => r[0].Value == "SECTION" && First(r, 2) == name);

            if (from < 0)
            {
                return new List<List<Pair>>();
            }

            int to = records.FindIndex(from, r => r[0].Value == "ENDSEC");
            return records.GetRange(from + 1, to - from - 1);
        }

        private static List<string> Names(List<List<Pair>> records, string table) =>
            Section(records, "TABLES").Where(r => r[0].Value == table).Select(r => First(r, 2)).ToList();

        private static DxfDatabase Open(string text) =>
            DxfDatabase.Open(new MemoryStream(Encoding.UTF8.GetBytes(text)));

        private static string Saved(DxfDatabase db)
        {
            var stream = new MemoryStream();
            db.Save(stream);
            return Encoding.UTF8.GetString(stream.ToArray());
        }

        /// <summary>
        /// The text of a fixture that leaves out what AutoCAD 2021 refuses a file without, with it put in as a save puts it:
        /// for the tests of other things, whose drawings are ones AutoCAD opens.
        /// </summary>
        internal static string Whole(string text) => Saved(DxfDatabase.Parse(text));

        // A complete drawing with a layer, a block inserted once and a text, as the library makes it.
        private static string Complete(string version)
        {
            var db = new DxfDatabase(version);
            db.LayerTable.Add(new DxfLayerTableRecord { Name = "WALLS" });
            var block = new DxfBlockTableRecord { Name = "B1" };
            db.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(5, 5, 0)));
            db.ModelSpace.AppendEntity(
                new DxfCircle(new GeoPoint3(5, 5, 0), new GeoVector3(0, 0, 1), 2) { Layer = "WALLS" }
            );
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(20, 20, 0), block));
            db.ModelSpace.AppendEntity(
                new DxfDBText
                {
                    Position = new GeoPoint3(1, 1, 0),
                    Height = 2.5,
                    TextString = "abc",
                }
            );
            db.PaperSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 10, 0)));
            return Saved(db);
        }

        // What AutoCAD 2021 was measured to demand, looked at in the text of a saved file.
        private static void AssertWhole(string text)
        {
            List<List<Pair>> records = Records(text);

            foreach (string name in new[] { "HEADER", "TABLES", "BLOCKS", "ENTITIES", "OBJECTS" })
            {
                Assert.Contains(records, r => r[0].Value == "SECTION" && First(r, 2) == name);
            }

            foreach (string table in Tables)
            {
                Assert.Contains(Section(records, "TABLES"), r => r[0].Value == "TABLE" && First(r, 2) == table);
            }

            Assert.Contains("ByBlock", Names(records, "LTYPE"));
            Assert.Contains("ByLayer", Names(records, "LTYPE"));
            Assert.Equal("0", Names(records, "LAYER")[0]);
            Assert.Contains("ACAD", Names(records, "APPID"));
            Assert.Contains("*Model_Space", Names(records, "BLOCK_RECORD"));
            Assert.Contains("*Paper_Space", Names(records, "BLOCK_RECORD"));

            List<string> blocks = Section(records, "BLOCKS")
                .Where(r => r[0].Value == "BLOCK")
                .Select(r => First(r, 2))
                .ToList();
            Assert.Equal(Names(records, "BLOCK_RECORD").OrderBy(n => n), blocks.OrderBy(n => n));

            // Every record has a handle no other has, below $HANDSEED, and its subclass markers.
            var handles = new HashSet<ulong>();

            foreach (string section in new[] { "TABLES", "BLOCKS", "ENTITIES", "OBJECTS" })
            {
                foreach (List<Pair> record in Section(records, section).Where(r => r[0].Value != "ENDTAB"))
                {
                    string handle = First(record, record[0].Value == "DIMSTYLE" ? 105 : 5);
                    Assert.True(handle != null, "no handle: " + section + " " + record[0].Value);
                    Assert.True(handles.Add(Convert.ToUInt64(handle.Trim(), 16)), "handle twice: " + handle);

                    if (section != "OBJECTS")
                    {
                        Assert.True(record.Any(p => p.Code == 100), "no marker: " + record[0].Value);
                    }
                }
            }

            // The variables of the header have no group 0: they are of the section's own record.
            List<Pair> header = records.Single(r => r[0].Value == "SECTION" && First(r, 2) == "HEADER");
            int seed = header.FindIndex(p => p.Value == "$HANDSEED");
            Assert.True(Convert.ToUInt64(header[seed + 1].Value.Trim(), 16) > handles.Max());

            // The plot style of every layer names a placeholder, listed by the root dictionary.
            List<List<Pair>> objects = Section(records, "OBJECTS");
            Assert.Equal("DICTIONARY", objects[0][0].Value);
            Assert.Contains(objects[0], p => p.Value == "ACAD_PLOTSTYLENAME");
            List<string> plots = objects.Where(r => r[0].Value == "ACDBPLACEHOLDER").Select(r => First(r, 5)).ToList();

            foreach (List<Pair> layer in Section(records, "TABLES").Where(r => r[0].Value == "LAYER"))
            {
                Assert.Contains(First(layer, 390), plots);
            }
        }

        // A file of HEADER and ENTITIES alone, as some exporters write, with or without handles and markers.
        private static string HeaderAndEntities(string version, bool handles, bool markers)
        {
            string H(string handle) => handles ? "5|" + handle + "|" : string.Empty;
            string M(string marker) => markers ? "100|" + marker + "|" : string.Empty;
            return (
                "0|SECTION|2|HEADER|9|$ACADVER|1|"
                + version
                + "|0|ENDSEC|0|SECTION|2|ENTITIES"
                + "|0|LINE|"
                + H("B8")
                + M("AcDbEntity")
                + "8|0|"
                + M("AcDbLine")
                + "10|0|20|0|11|100|21|0"
                + "|0|CIRCLE|"
                + H("B9")
                + M("AcDbEntity")
                + "8|WALLS|"
                + M("AcDbCircle")
                + "10|50|20|50|40|10"
                + "|0|TEXT|"
                + H("BA")
                + M("AcDbEntity")
                + "8|0|"
                + M("AcDbText")
                + "10|1|20|1|40|2.5|1|abc"
                + (markers ? "|100|AcDbText" : string.Empty)
                + "|0|ENDSEC|0|EOF|"
            ).Replace('|', '\n');
        }

        [Theory]
        [InlineData("AC1015", true, true)]
        [InlineData("AC1015", false, false)]
        [InlineData("AC1018", true, false)]
        [InlineData("AC1021", false, true)]
        [InlineData("AC1024", true, true)]
        [InlineData("AC1027", false, false)]
        [InlineData("AC1032", true, true)]
        [InlineData("AC1032", false, false)]
        public void AFileOfHeaderAndEntities_IsSavedWithWhatAutoCadNeeds(string version, bool handles, bool markers)
        {
            DxfDatabase db = Open(HeaderAndEntities(version, handles, markers));
            string before = db.File.ToText();

            string saved = Saved(db);

            AssertWhole(saved);
            Assert.Equal(before, db.File.ToText());
            // The text and the undo's state are the drawing as it is: only a save completes it.
            Assert.Equal(before, db.ToText());
            var state = new MemoryStream();
            db.SaveState(state);
            Assert.Equal(before, DxfDatabase.Open(new MemoryStream(state.ToArray())).ToText());
            DxfDatabase again = Open(saved);
            Assert.Equal(version, again.Version);
            Assert.Equal(3, again.ModelSpace.Count());
            Assert.Equal(new[] { "0", "WALLS", "0" }, again.ModelSpace.Select(e => e.Layer));

            if (handles)
            {
                Assert.Equal(new[] { "B8", "B9", "BA" }, again.ModelSpace.Select(e => e.Handle));
            }
        }

        public static IEnumerable<object[]> Removals()
        {
            foreach (string version in new[] { "AC1015", "AC1032" })
            {
                foreach (string section in new[] { "HEADER", "TABLES", "BLOCKS", "OBJECTS" })
                {
                    yield return new object[] { version, "section", section };
                }

                foreach (string table in Tables)
                {
                    yield return new object[] { version, "table", table };
                }

                foreach (
                    string record in new[]
                    {
                        "LTYPE ByBlock",
                        "LTYPE ByLayer",
                        "LAYER 0",
                        "APPID ACAD",
                        "BLOCK_RECORD *Model_Space",
                        "BLOCK_RECORD *Paper_Space",
                        "BLOCK_RECORD B1",
                    }
                )
                {
                    yield return new object[] { version, "record", record };
                }

                foreach (string what in new[] { "handles", "table handles", "markers", "plot styles", "seed" })
                {
                    yield return new object[] { version, what, string.Empty };
                }
            }
        }

        private static string Without(string text, string kind, string name)
        {
            List<List<Pair>> records = Records(text);

            if (kind == "section")
            {
                int from = records.FindIndex(r => r[0].Value == "SECTION" && First(r, 2) == name);
                int to = records.FindIndex(from, r => r[0].Value == "ENDSEC");
                records.RemoveRange(from, to - from + 1);
            }
            else if (kind == "table")
            {
                int from = records.FindIndex(r => r[0].Value == "TABLE" && First(r, 2) == name);
                int to = records.FindIndex(from, r => r[0].Value == "ENDTAB");
                records.RemoveRange(from, to - from + 1);
            }
            else if (kind == "record")
            {
                string[] parts = name.Split(' ');
                records.RemoveAll(r => r[0].Value == parts[0] && First(r, 2) == parts[1]);
            }
            else if (kind == "handles")
            {
                foreach (List<Pair> record in Section(records, "ENTITIES").Concat(Section(records, "BLOCKS")))
                {
                    record.RemoveAll(p => p.Code == 5);
                }
            }
            else if (kind == "table handles")
            {
                foreach (List<Pair> record in Section(records, "TABLES"))
                {
                    record.RemoveAll(p => p.Code == 5 || p.Code == 105 || p.Code == 330);
                }
            }
            else if (kind == "plot dictionary")
            {
                List<Pair> root = Section(records, "OBJECTS")[0];
                root.RemoveRange(root.FindIndex(p => p.Value == "ACAD_PLOTSTYLENAME"), 2);
                records.RemoveAll(r => r[0].Value == "ACDBDICTIONARYWDFLT" || r[0].Value == "ACDBPLACEHOLDER");
            }
            else if (kind == "markers")
            {
                foreach (List<Pair> record in Section(records, "TABLES"))
                {
                    record.RemoveAll(p => p.Code == 100);
                }
            }
            else if (kind == "plot styles")
            {
                foreach (List<Pair> record in records)
                {
                    record.RemoveAll(p => p.Code == 390);
                }
            }
            else
            {
                foreach (List<Pair> record in records)
                {
                    int seed = record.FindIndex(p => p.Value == "$HANDSEED");

                    if (seed >= 0)
                    {
                        record.RemoveRange(seed, 2);
                    }
                }
            }

            return Text(records);
        }

        [Theory]
        [MemberData(nameof(Removals))]
        public void ACompleteFileWithOneThingOut_IsSavedWithIt(string version, string kind, string name)
        {
            DxfDatabase db = Open(Without(Complete(version), kind, name));

            string saved = Saved(db);

            AssertWhole(saved);
            Assert.Equal(AutoCadLacks.Nothing, Open(saved).File.LacksForAutoCad());
            Assert.Equal(3, Open(saved).ModelSpace.Count());
        }

        // AutoCAD 2021 opens these, with errors at most: a file not changed keeps its bytes, and one changed is completed.
        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1032")]
        public void AFileWithoutPlotStyles_IsLeftAloneUntilItIsChanged(string version)
        {
            string text = Without(Complete(version), "plot dictionary", string.Empty);
            DxfDatabase db = Open(text);
            Assert.Equal(text, Saved(db));

            db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 1, 0)));

            AssertWhole(Saved(db));
        }

        [Fact]
        public void AnMTextOfAStyleNotThere_IsLeftAlone()
        {
            var db = new DxfDatabase("AC1032");
            var notes = new DxfTextStyleTableRecord { Name = "NOTES", FileName = "romans.shx" };
            db.TextStyleTable.Add(notes);
            db.ModelSpace.AppendEntity(
                new DxfMText
                {
                    Location = new GeoPoint3(1, 1, 0),
                    TextHeight = 2.5,
                    Contents = "abc",
                    TextStyle = notes,
                }
            );
            string text = Without(Saved(db), "record", "STYLE NOTES");
            Assert.DoesNotContain("NOTES", Names(Records(text), "STYLE"));

            Assert.Equal(text, Saved(Open(text)));
        }

        private static string Seeded(string text, ulong seed)
        {
            string[] lines = text.Split('\n');
            int at = Array.FindIndex(lines, l => l.TrimEnd('\r') == "$HANDSEED");
            lines[at + 2] =
                seed.ToString("X") + (lines[at + 2].EndsWith("\r", StringComparison.Ordinal) ? "\r" : string.Empty);
            return string.Join("\n", lines);
        }

        private static ulong Highest(string text) =>
            Records(text)
                .Where(r => r[0].Value != "SECTION")
                .SelectMany(r => r.Where(p => p.Code == 5 || p.Code == 105))
                .Max(p => Convert.ToUInt64(p.Value.Trim(), 16));

        // "Bad handle: already in use": AutoCAD 2021 takes handles from $HANDSEED on as it opens a file.
        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1032")]
        public void ASeedOnAHandleInUse_IsTheOnlyThingWrittenAnew(string version)
        {
            string text = Complete(version);
            ulong highest = Highest(text);
            string low = Seeded(text, highest);

            string saved = Saved(Open(low));

            string[] before = low.Split('\n');
            string[] after = saved.Split('\n');
            Assert.Equal(before.Length, after.Length);
            int changed = Assert.Single(Enumerable.Range(0, before.Length), i => before[i] != after[i]);
            Assert.Equal("$HANDSEED", before[changed - 2].TrimEnd('\r'));
            Assert.True(Convert.ToUInt64(after[changed].Trim(), 16) > highest);
        }

        // The one line the saved file writes anew: the number of $HANDSEED.
        private static string OnlySeedWritten(string text, string saved)
        {
            string[] before = text.Split('\n');
            string[] after = saved.Split('\n');
            Assert.Equal(before.Length, after.Length);
            int changed = Assert.Single(Enumerable.Range(0, before.Length), i => before[i] != after[i]);
            Assert.Equal("$HANDSEED", before[changed - 2].TrimEnd('\r'));
            return after[changed].Trim();
        }

        private static string WithLineOfHandle(string handle)
        {
            string text = Complete("AC1032");
            int end = text.IndexOf("ENTITIES\n", StringComparison.Ordinal) + "ENTITIES\n".Length;
            string line =
                "  0\nLINE\n  5\n"
                + handle
                + "\n100\nAcDbEntity\n  8\n0\n100\nAcDbLine\n 10\n0\n 20\n0\n 11\n1\n 21\n1\n";
            return text.Insert(end, line);
        }

        [Fact]
        public void AHandleFarAboveTheSeed_RaisesTheSeedAlone()
        {
            string text = WithLineOfHandle("F0000");

            Assert.Equal("F0001", OnlySeedWritten(text, Saved(Open(text))));
        }

        // AutoCAD 2021 crashes on a file whose $HANDSEED is FFFFFFFFFFFFFFFF, and discards one of FFFFFFFFFFFFFFFE.
        [Theory]
        [InlineData(0xFFFFFFFFFFFFFFFFUL)]
        [InlineData(0xFFFFFFFFFFFFFFFEUL)]
        [InlineData(0UL)]
        public void ASeedNoDrawingCanHave_IsWrittenPastTheGreatestHandle(ulong seed)
        {
            string text = Complete("AC1032");
            ulong highest = Highest(text);
            string given = Seeded(text, seed);

            string saved = Saved(Open(given));

            Assert.Equal(highest + 1, Convert.ToUInt64(OnlySeedWritten(given, saved), 16));
            DxfDatabase again = Open(saved);
            again.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 1, 0)));
            AssertWhole(Saved(again));
        }

        // No seed lies past such a handle: the seed goes past the greatest of the others.
        [Fact]
        public void AHandleThatLeavesNoSeed_IsPassedOver()
        {
            string text = WithLineOfHandle("FFFFFFFFFFFFFFFF");
            ulong next = Records(text)
                .Where(r => r[0].Value != "SECTION")
                .SelectMany(r => r.Where(p => p.Code == 5 || p.Code == 105))
                .Select(p => Convert.ToUInt64(p.Value.Trim(), 16))
                .Where(h => h != ulong.MaxValue)
                .Max();
            string given = Seeded(text, next);

            Assert.Equal(next + 1, Convert.ToUInt64(OnlySeedWritten(given, Saved(Open(given))), 16));
        }

        [Theory]
        [InlineData("FFFFFFFFFFFFFFFF", "B8")]
        [InlineData("200", "FFFFFFFFFFFFFFFF")]
        public void ADrawingCompleted_HasASeedADrawingCanHave(string seed, string handle)
        {
            string text = HeaderAndEntities("AC1032", true, true)
                .Replace("AC1032\n", "AC1032\n9\n$HANDSEED\n5\n" + seed + "\n")
                .Replace("5\nB8\n", "5\n" + handle + "\n");

            List<List<Pair>> records = Records(Saved(Open(text)));

            Assert.Contains(Section(records, "TABLES"), r => r[0].Value == "TABLE");
            List<Pair> header = records.Single(r => r[0].Value == "SECTION" && First(r, 2) == "HEADER");
            ulong made = Convert.ToUInt64(header[header.FindIndex(p => p.Value == "$HANDSEED") + 1].Value.Trim(), 16);
            Assert.InRange(made, 0xBBUL, 0xFFFFFFFFUL);
        }

        [Fact]
        public void AnEmptyDrawingOfHeaderAndEntities_IsLeftAlone()
        {
            string text =
                "0|SECTION|2|HEADER|9|$ACADVER|1|AC1032|0|ENDSEC|0|SECTION|2|ENTITIES|0|ENDSEC|0|EOF|".Replace(
                    '|',
                    '\n'
                );

            Assert.Equal(text, Saved(Open(text)));
        }

        [Fact]
        public void AnR12FileWhoseExtendedDataNamesALayerNotThere_IsSavedWithTheLayer()
        {
            string text = R12("", "0|LINE|8|0|10|0|20|0|11|1|21|0|1001|ACAD|1002|{|1003|NOLAYER|1002|}|");

            string saved = Saved(Open(text));

            Assert.Equal(new[] { "NOLAYER" }, Names(Records(saved), "LAYER"));
            Assert.Equal(saved, Saved(Open(saved)));
        }

        // A drawing with page setups, a group and a layout's own paper, whose named object dictionary is lost: the record
        // alone, or with every dictionary it names.
        private static string Lost(string version, bool all)
        {
            var db = new DxfDatabase(version);
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 1, 0));
            db.ModelSpace.AppendEntity(line);
            var group = new DxfGroup("pair", true);
            db.GroupDictionary.SetAt("PAIR", group);
            group.Append(line);
            var setups = new DxfDBDictionary();
            db.NamedObjectsDictionary.SetAt("ACAD_PLOTSETTINGS", setups);
            setups.SetAt("A3 PLAN", new DxfPlotSettings());

            List<List<Pair>> records = Records(Saved(db));

            foreach (List<Pair> layout in records.Where(r => r[0].Value == "LAYOUT"))
            {
                layout.First(p => p.Code == 2).Value = "DWG To PDF.pc3";
            }

            List<List<Pair>> objects = Section(records, "OBJECTS");
            var named = new HashSet<string>(objects[0].Where(p => p.Code == 350).Select(p => p.Value));
            records.Remove(objects[0]);

            if (all)
            {
                records.RemoveAll(r =>
                    r[0].Value.EndsWith("DICTIONARY", StringComparison.Ordinal) && named.Contains(First(r, 5))
                );
            }

            return Text(records);
        }

        [Theory]
        [InlineData("AC1015", false)]
        [InlineData("AC1015", true)]
        [InlineData("AC1032", false)]
        [InlineData("AC1032", true)]
        public void ALostNamedObjectDictionary_IsMadeAgainWithTheLayoutsAndStylesTheDrawingHolds(
            string version,
            bool all
        )
        {
            string text = Lost(version, all);
            List<List<Pair>> before = Records(text);
            DxfDatabase db = Open(text);

            // AutoCAD 2021 opens both, its layouts made anew. With no dictionary at all the drawing is completed unchanged.
            if (!all)
            {
                Assert.Equal(text, Saved(db));
            }

            db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(2, 2, 0)));
            string saved = Saved(db);

            AssertWhole(saved);
            List<List<Pair>> after = Records(saved);
            Assert.Equal(Handles(before, "LAYOUT"), Handles(after, "LAYOUT"));
            Assert.All(after.Where(r => r[0].Value == "LAYOUT"), r => Assert.Equal("DWG To PDF.pc3", First(r, 2)));
            DxfDatabase again = Open(saved);
            Assert.Equal(new[] { "Layout1", "Model" }, again.LayoutDictionary.Select(e => e.Key).OrderBy(k => k));
            Assert.Equal(new[] { "A3 PLAN" }, again.PlotSettingsDictionary.Select(e => e.Key));
            Assert.Equal(new[] { all ? "*A1" : "PAIR" }, again.GroupDictionary.Select(e => e.Key));
            Assert.Equal(AutoCadLacks.Nothing, again.File.LacksForAutoCad());
        }

        private static List<string> Handles(List<List<Pair>> records, string type) =>
            records.Where(r => r[0].Value == type).Select(r => First(r, 5)).ToList();

        // What was erased names nothing: the completion registers the applications of what is kept, and no other.
        [Fact]
        public void TheCompletion_RegistersNoApplicationOfAnErasedEntity()
        {
            string text = HeaderAndEntities("AC1032", true, true)
                .Replace("\n100\nAcDbLine\n", "\n100\nAcDbLine\n1001\nGONEAPP\n1000\nx\n")
                .Replace("\n1\nabc\n100\nAcDbText\n", "\n1\nabc\n100\nAcDbText\n1001\nKEPTAPP\n1000\ny\n");
            DxfDatabase db = Open(text);
            db.ModelSpace.OfType<DxfLine>().Single().Erase();

            string saved = Saved(db);

            Assert.Contains("KEPTAPP", Names(Records(saved), "APPID"));
            Assert.DoesNotContain("GONEAPP", saved);
            AssertWhole(saved);
        }

        // Objects kept of a DWG, a multiline attribute, an application named and not registered, and tables that are not there:
        // the drawing as the undo of an app hands it back (its text, and what was not read carried over).
        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1027")]
        public void ADrawingOfADwgWhoseTablesAreBroken_IsSavedWhole(string version)
        {
            DxfDatabase drawing = Dwg.DwgKeptObjectsTests.Reopened(
                Dwg.DwgKeptObjectsTests.WithKeptObject(out _, out _),
                "AC1032",
                out _
            );
            var block = new DxfBlockTableRecord { Name = "B1" };
            drawing.BlockTable.Add(block);
            var insert = new DxfBlockReference(new GeoPoint3(20, 20, 0), block);
            drawing.ModelSpace.AppendEntity(insert);
            var attribute = new DxfAttributeReference
            {
                Position = new GeoPoint3(20, 20, 0),
                Height = 2.5,
                Tag = "NOTE",
                TextString = "one",
            };
            insert.AttributeCollection.AppendAttribute(attribute);
            attribute.MTextAttribute = new DxfMText
            {
                Location = new GeoPoint3(20, 20, 0),
                TextHeight = 2.5,
                Contents = "one\\Ptwo",
            };
            drawing.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 1, 0)));
            string text = Without(Without(drawing.ToText(), "table", "APPID"), "record", "LTYPE ByBlock");
            List<List<Pair>> records = Records(text);
            List<Pair> line = records.Single(r => r[0].Value == "LINE");
            line.Add(new Pair { Code = 1001, Value = "HD1APP" });
            line.Add(new Pair { Code = 1000, Value = "x" });
            text = Text(records);
            DxfDatabase db = DxfDatabase.Parse(text);
            db.CarryUnread(drawing);

            var stream = new MemoryStream();
            db.Save(stream, version);
            string saved = Encoding.UTF8.GetString(stream.ToArray());

            AssertWhole(saved);
            Assert.Contains("HD1APP", Names(Records(saved), "APPID"));
            Assert.DoesNotContain("GB_LDATA", saved);
            Assert.Equal(version == "AC1027", saved.Contains("NOTE_002"));
            DxfDatabase again = Open(saved);
            Assert.Equal(AutoCadLacks.Nothing, again.File.LacksForAutoCad());
            Assert.Equal(
                2,
                again.ModelSpace.OfType<DxfBlockReference>().Count() + again.ModelSpace.OfType<DxfLine>().Count()
            );
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void ACompleteFile_IsSavedByteForByte(string version)
        {
            string text = Complete(version);

            DxfDatabase db = Open(text);

            Assert.Equal(AutoCadLacks.Nothing, db.File.LacksForAutoCad());
            Assert.Equal(text, Saved(db));
            Assert.Equal(AutoCadLacks.Nothing, new DxfDatabase(version).File.LacksForAutoCad());
        }

        [Theory]
        [InlineData("6|DASHED", "LTYPE", "DASHED")]
        [InlineData("1001|MYAPP|1000|x", "APPID", "MYAPP")]
        [InlineData("1001|ACAD|1000|x|1002|{|1003|HIDDEN|1002|}", "LAYER", "HIDDEN")]
        public void ARecordNamedAndMissing_IsAdded(string groups, string table, string name)
        {
            string text = Complete("AC1032");
            string line = "0|LINE|5|F00|100|AcDbEntity|8|0|100|AcDbLine|10|0|20|0|11|1|21|1|".Replace('|', '\n');
            string added = groups.Replace('|', '\n') + "\n";
            line = groups.StartsWith("6", StringComparison.Ordinal)
                ? line.Replace("8\n0\n", "8\n0\n" + added)
                : line + added;
            int end = text.IndexOf("ENTITIES\n", StringComparison.Ordinal) + "ENTITIES\n".Length;
            int at = text.IndexOf("  0\nENDSEC", end, StringComparison.Ordinal);
            at = at < 0 ? text.IndexOf("0\nENDSEC", end, StringComparison.Ordinal) : at;

            string saved = Saved(Open(text.Insert(at, line)));

            Assert.Contains(name, Names(Records(saved), table));
            AssertWhole(saved);
        }

        // A complete drawing with one more line in model space, written as the groups given: what names it.
        private static string WithLine(string groups)
        {
            string text = Complete("AC1032");
            string line = "  0|LINE|5|F00|100|AcDbEntity|8|0|100|AcDbLine|10|0|20|0|11|1|21|1|".Replace('|', '\n');
            // ~ stands for the bar of a name, the bar itself for the end of a line.
            string added = groups.Replace('|', '\n').Replace('~', '|') + "\n";
            line =
                groups.StartsWith("8|", StringComparison.Ordinal) ? line.Replace("8\n0\n", added)
                : groups.StartsWith("6|", StringComparison.Ordinal) ? line.Replace("8\n0\n", "8\n0\n" + added)
                : line + added;
            int from = text.IndexOf("ENTITIES\n", StringComparison.Ordinal);
            return text.Insert(text.IndexOf("  0\nENDSEC", from, StringComparison.Ordinal), line);
        }

        // AutoCAD 2021 refuses a table with a record of such a name, and a record that names it: no record is made, and what
        // is saved names what every drawing has.
        [Theory]
        [InlineData("8|A/B", 8, "0")]
        [InlineData("8|A\\B", 8, "0")]
        [InlineData("8|A,B", 8, "0")]
        [InlineData("8|A=B", 8, "0")]
        [InlineData("8|A`B", 8, "0")]
        [InlineData("8|A<B>", 8, "0")]
        [InlineData("8|A:B;C?D", 8, "0")]
        [InlineData("8|A*B", 8, "0")]
        [InlineData("8|A^IB", 8, "0")]
        [InlineData("8| WALLS", 8, "WALLS")]
        [InlineData("8|WALLS ", 8, "WALLS")]
        [InlineData("8|*A/B", 8, "0")]
        [InlineData("8|A^B", 8, "0")]
        [InlineData("8|~W", 8, "0")]
        [InlineData("8|XR~", 8, "0")]
        [InlineData("8|A\u007fB", 8, "0")]
        [InlineData("6|*AB", 6, "ByLayer")]
        [InlineData("6|XR~DASHED", 6, "ByLayer")]
        [InlineData("1001|MY,APP|1000|x|1070|1", 1001, null)]
        [InlineData("1001|XR~APP|1000|x", 1001, null)]
        [InlineData("1001|ACAD|1000|x|1002|{|1003|A/B|1002|}", 1003, "0")]
        public void ANameAutoCadRefuses_IsGivenNoRecord_AndWhatNamesItIsPointedElsewhere(
            string groups,
            int code,
            string instead
        )
        {
            string text = WithLine(groups);
            DxfDatabase db = Open(text);
            string before = db.File.ToText();

            string saved = Saved(db);

            Assert.Equal(before, db.File.ToText());
            AssertWhole(saved);
            List<List<Pair>> records = Records(saved);
            Assert.Equal(new[] { "0", "WALLS" }, Names(records, "LAYER").Except(new[] { "HIDDEN" }));
            Assert.DoesNotContain(Section(records, "TABLES"), r =>
                r.Any(p => p.Code == 2 && p.Value.IndexOfAny("/\\|,=`<>:;?".ToCharArray()) >= 0)
            );
            Assert.DoesNotContain("*AB", Names(records, "LTYPE"));
            List<Pair> line = Section(records, "ENTITIES").Single(r => First(r, 5) == "F00");

            if (instead == null)
            {
                Assert.DoesNotContain(line, p => p.Code >= 1000);
            }
            else
            {
                Assert.Equal(instead, First(line, code));
            }
        }

        [Theory]
        [InlineData("TEXT", "A/S")]
        [InlineData("MTEXT", "XR|S")]
        public void ATextOfAStyleAutoCadRefuses_IsGivenStandard(string type, string style)
        {
            string text = HeaderAndEntities("AC1032", true, true).Replace("1\nabc\n", "1\nabc\n7\n" + style + "\n");
            text = type == "TEXT" ? text : text.Replace("0\nTEXT\n", "0\nMTEXT\n");

            string saved = Saved(Open(text));

            AssertWhole(saved);
            List<List<Pair>> records = Records(saved);
            Assert.DoesNotContain(style, Names(records, "STYLE"));
            Assert.Equal("Standard", First(Section(records, "ENTITIES").Single(r => r[0].Value == type), 7));
        }

        // A name with a | and a record flagged as of an external reference (16) is the file's own: a complete drawing with
        // one is saved as it stands. AutoCAD 2021 discards the DXF of one not flagged so (DxfRefusedRecordsTests).
        [Theory]
        [InlineData("LTYPE", "Continuous", "XR|DASHED", 6)]
        [InlineData("LAYER", "0", "XR|WALL", 8)]
        public void ANameWithARecord_IsLeftAsItIs(string table, string like, string name, int code)
        {
            List<List<Pair>> records = Records(
                Regex.Replace(Complete("AC1032"), "(\\$HANDSEED\n *5\n)[0-9A-F]+", "${1}10000")
            );
            List<Pair> row = records.Single(r => r[0].Value == table && First(r, 2) == like);
            List<Pair> copy = row.Select(p => new Pair { Code = p.Code, Value = p.Value }).ToList();
            copy.Find(p => p.Code == 2).Value = name;
            copy.Find(p => p.Code == 5).Value = "F01";
            copy.Find(p => p.Code == 70).Value = "16";
            records.Insert(records.IndexOf(row) + 1, copy);
            List<Pair> entity = records.First(r => r[0].Value == "CIRCLE");

            if (code == 8)
            {
                entity.Find(p => p.Code == 8).Value = name;
            }
            else
            {
                entity.Insert(entity.FindIndex(p => p.Code == 8), new Pair { Code = 6, Value = name });
            }

            string text = Text(records);

            Assert.Equal(text, Saved(Open(text)));
        }

        // A layer of a reference the drawing holds is one AutoCAD opens without its record: the name stays.
        [Fact]
        public void ALayerOfAReferenceThatIsThere_KeepsItsName()
        {
            var db = new DxfDatabase("AC1032");
            var reference = new DxfBlockTableRecord { Name = "XR" };
            db.BlockTable.Add(reference);
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), reference));
            string text = Saved(db);
            string line = "  0|LINE|5|F00|100|AcDbEntity|8|?|100|AcDbLine|10|0|20|0|11|1|21|1|"
                .Replace('|', '\n')
                .Replace("?", "XR|WALL");
            int from = text.IndexOf("ENTITIES\n", StringComparison.Ordinal);
            List<List<Pair>> lacking = Records(
                text.Insert(text.IndexOf("  0\nENDSEC", from, StringComparison.Ordinal), line)
            );
            lacking.Single(r => r[0].Value == "BLOCK" && First(r, 2) == "XR").Find(p => p.Code == 70).Value = "     4";
            // A table taken out, so that the save completes the drawing.
            lacking.RemoveAll(r => r.Any(p => p.Value == "APPID"));

            List<List<Pair>> records = Records(Saved(Open(Text(lacking))));

            Assert.Equal("XR|WALL", First(Section(records, "ENTITIES").Single(r => First(r, 5) == "F00"), 8));
            Assert.DoesNotContain("XR|WALL", Names(records, "LAYER"));
        }

        // A dimension style of a reference is another matter: AutoCAD 2021 discards a dimension that names one with no
        // record, the reference there or not ("Invalid dimension style name").
        [Fact]
        public void ADimensionStyleOfAReferenceWithNoRecord_IsPointedAtStandard()
        {
            var db = new DxfDatabase("AC1032");
            var reference = new DxfBlockTableRecord { Name = "XR" };
            db.BlockTable.Add(reference);
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), reference));
            db.ModelSpace.AppendEntity(
                new DxfAlignedDimension(
                    new GeoPoint3(0, 0, 0),
                    new GeoPoint3(10, 0, 0),
                    new GeoPoint3(5, 5, 0),
                    null,
                    null
                )
                {
                    DimBlock = reference,
                }
            );
            List<List<Pair>> lacking = Records(Saved(db));
            lacking.Single(r => r[0].Value == "BLOCK" && First(r, 2) == "XR").Find(p => p.Code == 70).Value = "     4";
            lacking.Single(r => r[0].Value == "DIMENSION").Find(p => p.Code == 3).Value = "XR|D";
            lacking.RemoveAll(r => r.Any(p => p.Value == "APPID"));

            List<List<Pair>> records = Records(Saved(Open(Text(lacking))));

            Assert.Equal("Standard", First(records.Single(r => r[0].Value == "DIMENSION"), 3));
        }

        // AutoCAD 2021 discards a file with a table whose head has no handle, or has it before its name.
        [Theory]
        [InlineData("AC1015", false, "LAYER")]
        [InlineData("AC1015", true, "APPID")]
        [InlineData("AC1032", false, "BLOCK_RECORD")]
        [InlineData("AC1032", true, "VIEW")]
        public void ATableWhoseHeadHasNoHandleAfterItsName_IsSavedWithOne(string version, bool before, string table)
        {
            List<List<Pair>> records = Records(Complete(version));
            List<Pair> head = records.Single(r => r[0].Value == "TABLE" && First(r, 2) == table);
            Pair handle = head.Single(p => p.Code == 5);
            head.Remove(handle);

            if (before)
            {
                head.Insert(1, handle);
            }

            string saved = Saved(Open(Text(records)));

            AssertWhole(saved);

            foreach (List<Pair> made in Records(saved).Where(r => r[0].Value == "TABLE"))
            {
                Assert.InRange(made.FindIndex(p => p.Code == 5), made.FindIndex(p => p.Code == 2) + 1, made.Count);
            }
        }

        // Without its HEADER a drawing is completed as what it holds speaks of: AutoCAD 2021 discards the R2000 drawing
        // completed as R2010, whose classes have no count of their instances.
        [Theory]
        [InlineData("AC1015", "", "AC1015")]
        [InlineData("AC1018", "", "AC1024")]
        [InlineData("AC1032", "", "AC1024")]
        [InlineData("AC1032", "ACDSDATA", "AC1027")]
        [InlineData("AC1032", "\\U+00E9", "AC1018")]
        public void ADrawingWithoutHeader_IsCompletedAsTheVersionWhatItHoldsSpeaksOf(
            string version,
            string held,
            string expected
        )
        {
            string text = Complete(version);
            int from = text.IndexOf("  0\nSECTION\n  2\nHEADER", StringComparison.Ordinal);
            int to = text.IndexOf("ENDSEC\n", from, StringComparison.Ordinal) + "ENDSEC\n".Length;
            text = text.Remove(from, to - from);

            if (held == "ACDSDATA")
            {
                text = text.Replace("  0\nEOF", "  0\nSECTION\n  2\nACDSDATA\n  0\nENDSEC\n  0\nEOF");
            }
            else if (held.Length > 0)
            {
                text = text.Replace("\nabc\n", "\n" + held + "\n");
            }

            string saved = Saved(Open(text));

            Assert.Equal(expected, Open(saved).Version);
        }

        // With OBJECTS lost, the links to what it held are taken out, and the data of an object that is not there.
        [Fact]
        public void TheLinksToLostObjects_AreTakenOut()
        {
            string text = Complete("AC1032");
            string line =
                "  0|LINE|5|F00|102|{ACAD_XDICTIONARY|360|E01|102|}|102|{ACAD_REACTORS|330|E02|102|}|100|AcDbEntity|8|0|347|E03|"
                + "100|AcDbLine|10|0|20|0|11|1|21|1|";
            int entities = text.IndexOf("ENTITIES\n", StringComparison.Ordinal);
            text = text.Insert(
                text.IndexOf("  0\nENDSEC", entities, StringComparison.Ordinal),
                line.Replace('|', '\n')
            );
            int objects = text.IndexOf("  0\nSECTION\n  2\nOBJECTS", StringComparison.Ordinal);
            int to = text.IndexOf("ENDSEC\n", objects, StringComparison.Ordinal) + "ENDSEC\n".Length;
            text = text.Remove(objects, to - objects);
            string data =
                "  0|SECTION|2|ACDSDATA|70|2|71|1|0|ACDSRECORD|90|0|2|AcDbDs::ID|280|10|320|E04|"
                + "0|ACDSRECORD|90|0|2|AcDbDs::ID|280|10|320|F00|0|ENDSEC|";
            text = text.Replace("  0\nEOF", data.Replace('|', '\n') + "  0\nEOF");

            string saved = Saved(Open(text));

            List<List<Pair>> records = Records(saved);
            List<Pair> made = Section(records, "ENTITIES").Single(r => First(r, 5) == "F00");
            // The extension dictionary goes; a reactor that names nothing AutoCAD reads with no error, and it stays.
            Assert.DoesNotContain(made, p => p.Value == "{ACAD_XDICTIONARY" || p.Value == "E01");
            Assert.Contains(made, p => p.Value == "E02");
            Assert.Equal(
                "F00",
                First(Assert.Single(Section(records, "ACDSDATA"), r => r[0].Value == "ACDSRECORD"), 320)
            );
            AssertWhole(saved);
        }

        // AutoCAD 2021 crashes on a root dictionary that names a dictionary of layouts that is not there.
        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1032")]
        public void ARootThatNamesNoLayoutDictionary_IsGivenOneWithTheLayouts(string version)
        {
            List<List<Pair>> records = Records(Complete(version));
            List<Pair> root = Section(records, "OBJECTS")[0];
            string listed = root[root.FindIndex(p => p.Value == "ACAD_LAYOUT") + 1].Value;
            records.RemoveAll(r => r[0].Value == "DICTIONARY" && First(r, 5) == listed);

            List<List<Pair>> saved = Records(Saved(Open(Text(records))));

            List<Pair> named = Section(saved, "OBJECTS")[0];
            string made = named[named.FindIndex(p => p.Value == "ACAD_LAYOUT") + 1].Value;
            List<Pair> list = Section(saved, "OBJECTS").Single(r => First(r, 5) == made);
            Assert.Equal(
                new[] { "Layout1", "Model" },
                list.Where(p => p.Code == 3).Select(p => p.Value).OrderBy(n => n)
            );
            Assert.Equal(2, Section(saved, "OBJECTS").Count(r => r[0].Value == "LAYOUT"));
            AssertWhole(Text(saved));
        }

        // A drawing of many blocks whose table of block records is lost, and the time its save takes.
        private static double Completing(int blocks)
        {
            var db = new DxfDatabase("AC1032");

            for (int i = 0; i < blocks; i++)
            {
                db.BlockTable.Add(new DxfBlockTableRecord { Name = "B" + i });
            }

            string text = Saved(db);
            int table = text.IndexOf("  2\nBLOCK_RECORD\n", StringComparison.Ordinal);
            int from = text.LastIndexOf("  0\nTABLE\n", table, StringComparison.Ordinal);
            int to = text.IndexOf("  0\nENDTAB\n", table, StringComparison.Ordinal) + "  0\nENDTAB\n".Length;
            text = text.Remove(from, to - from);
            double best = double.MaxValue;

            for (int run = 0; run < 3; run++)
            {
                DxfDatabase opened = Open(text);
                GC.Collect();
                var clock = System.Diagnostics.Stopwatch.StartNew();
                opened.Save(new MemoryStream());
                best = Math.Min(best, clock.Elapsed.TotalMilliseconds);
            }

            return best;
        }

        [Fact]
        public void TheCompletionOfFourTimesTheBlocks_TakesAboutFourTimesTheTime_NotSixteen()
        {
            // Each block record was looked for through the whole table: 16 000 blocks took over ten times what 4 000 did.
            Completing(300);

            double ofSmall = Completing(4_000);
            double ofLarge = Completing(16_000);

            Assert.True(
                ofLarge < ofSmall * 8.0,
                "4 000 blocks took " + ofSmall.ToString("F0") + " ms, 16 000 took " + ofLarge.ToString("F0") + " ms"
            );
        }

        [Fact]
        public void ARootDictionaryThatDoesNotStandFirst_IsMovedThere_NoSecondOneMade()
        {
            List<List<Pair>> records = Records(Complete("AC1032"));
            List<Pair> root = Section(records, "OBJECTS")[0];
            records.Remove(root);
            int end = records.FindIndex(
                records.FindIndex(r => r[0].Value == "SECTION" && First(r, 2) == "OBJECTS"),
                r => r[0].Value == "ENDSEC"
            );
            records.Insert(end, root);
            // A table taken out, so that the save completes the drawing.
            records.RemoveAll(r => r.Any(p => p.Value == "APPID"));

            List<List<Pair>> saved = Records(Saved(Open(Text(records))));

            Assert.Equal(First(root, 5), First(Section(saved, "OBJECTS")[0], 5));
            Assert.Single(Section(saved, "OBJECTS"), r => r.Any(p => p.Value == "ACAD_GROUP"));
            AssertWhole(Text(saved));
        }

        [Fact]
        public void ATextOfAStyleNotThere_IsGivenTheStyle()
        {
            string text = HeaderAndEntities("AC1032", true, true).Replace("1\nabc\n", "1\nabc\n7\nROMANS\n");

            string saved = Saved(Open(text));

            Assert.Contains("ROMANS", Names(Records(saved), "STYLE"));
            AssertWhole(saved);
        }

        [Theory]
        [InlineData("AC1012")]
        [InlineData("AC1014")]
        public void AFileOfR13OrR14_IsGivenNothingR2000Brought(string version)
        {
            string saved = Saved(Open(HeaderAndEntities(version, true, true)));

            List<List<Pair>> records = Records(saved);
            Assert.DoesNotContain(records, r => r[0].Value == "LAYOUT" || r.Any(p => p.Code == 390));
            Assert.DoesNotContain(records.SelectMany(r => r), p => p.Value == "AcDbDimStyleTable");

            foreach (string table in Tables)
            {
                Assert.Contains(Section(records, "TABLES"), r => r[0].Value == "TABLE" && First(r, 2) == table);
            }
        }

        [Fact]
        public void SavedInAVersion_TheCompletionIsSaid()
        {
            DxfDatabase db = Open(HeaderAndEntities("AC1015", false, false));
            var stream = new MemoryStream();

            IReadOnlyList<string> said = db.Save(stream, "AC1032");

            Assert.Contains(said, s => s.StartsWith("The file lacked what AutoCAD needs", StringComparison.Ordinal));
            AssertWhole(Encoding.UTF8.GetString(stream.ToArray()));
            Assert.Empty(Open(Complete("AC1015")).Save(new MemoryStream(), "AC1015"));
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1009")]
        public void SavedToR12_AndAsR12_TheCompletionIsSaid(string version)
        {
            string lacking =
                version == "AC1009"
                    ? R12("", "0|VIEWPORT|5|1A|67|1|8|0|10|5|20|6|30|0|40|8|41|4|68|1|69|1|")
                    : HeaderAndEntities(version, false, false);
            var stream = new MemoryStream();

            IReadOnlyList<string> said = Open(lacking).Save(stream, "AC1009");

            Assert.Contains(said, s => s.StartsWith("The file lacked what AutoCAD needs", StringComparison.Ordinal));
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1009")]
        public void CompletedBySave_IsSaidOnceASaveHasPutSomethingIn(string version)
        {
            DxfDatabase db = Open(
                version == "AC1009"
                    ? R12("", "0|VIEWPORT|5|1A|67|1|8|0|10|5|20|6|30|0|40|8|41|4|68|1|69|1|")
                    : HeaderAndEntities(version, false, false)
            );

            Assert.Null(db.CompletedBySave);
            db.Save(new MemoryStream());

            Assert.StartsWith("The file lacked what AutoCAD needs", db.CompletedBySave);
        }

        [Fact]
        public void CompletedBySave_OfADrawingThatLackedNothing_SaysNothing()
        {
            DxfDatabase db = Open(Complete("AC1015"));

            db.Save(new MemoryStream());

            Assert.Null(db.CompletedBySave);
        }

        private static string R12(string header, string entities) =>
            (
                "0|SECTION|2|HEADER|9|$ACADVER|1|AC1009|"
                + header
                + "0|ENDSEC|0|SECTION|2|ENTITIES|"
                + entities
                + "0|ENDSEC|0|EOF|"
            ).Replace('|', '\n');

        [Theory]
        [InlineData("9|$HANDSEED|5|20|", true)]
        [InlineData("", true)]
        [InlineData("9|$HANDLING|70|0|", false)]
        public void AnR12FileThatDoesNotSayHandling_HasHandlesWhereItsRecordsDo(string header, bool handled)
        {
            DxfDatabase db = Open(R12(header, "0|LINE|5|1A|8|0|10|0|20|0|11|1|21|0|"));

            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 1, 0));
            db.ModelSpace.AppendEntity(line);

            Assert.Equal(handled, !string.IsNullOrEmpty(line.Handle));
        }

        [Fact]
        public void AnR12FileWhoseExtendedDataNamesALayerAutoCadRefuses_NamesLayerNought()
        {
            string text = R12(string.Empty, "0|LINE|8|0|10|0|20|0|11|1|21|0|1001|ACAD|1000|x|1002|{|1003|A/B|1002|}|");

            string saved = Saved(Open(text));

            Assert.Equal("0", Records(saved).SelectMany(r => r).Single(p => p.Code == 1003).Value);
            Assert.DoesNotContain("A/B", Names(Records(saved), "LAYER"));
        }

        [Fact]
        public void AnR12DrawingWhoseExtendedDataNamesALayerNotThere_IsConvertedWithTheLayer()
        {
            DxfDatabase db = Open(R12("", "0|LINE|8|0|10|0|20|0|11|1|21|0|1001|ACAD|1002|{|1003|NOLAYER|1002|}|"));

            DxfDatabase made = db.ConvertR12("AC1032", out _);

            Assert.True(made.LayerTable.Has("NOLAYER"));
        }

        [Fact]
        public void AnR12ViewportWithoutViewData_IsGivenItOnSave()
        {
            string text = R12("", "0|VIEWPORT|5|1A|67|1|8|0|10|5|20|6|30|0|40|8|41|4|68|1|69|1|");
            DxfDatabase db = Open(text);

            string saved = Saved(db);

            Assert.Equal(text, db.ToText());
            List<Pair> viewport = Records(saved).Single(r => r[0].Value == "VIEWPORT");
            int at = viewport.FindIndex(p => p.Value == "MVIEW");
            Assert.True(at > 0);
            Assert.Equal("ACAD", viewport[at - 1].Value);

            // The height of the view is the viewport's, its centre the viewport's.
            List<string> reals = viewport.Skip(at).Where(p => p.Code == 1040).Select(p => p.Value).ToList();
            Assert.Equal(new[] { "4", "5", "6" }, new[] { reals[1], reals[2], reals[3] });
        }

        // AutoCAD 2021 opens a drawing whose $HANDSEED lies past every handle, however great: only one it has no room after
        // is written anew. It crashes from FFFFFFFFFFFFFFFF down to FFFFFFFFFFFFFFFB, and opens FFFFFFFFFFFFFF00.
        [Theory]
        [InlineData("B8", 0x8000000000000000UL)]
        [InlineData("B8", 0xFFFFFFFF00000070UL)]
        [InlineData("FFFFFFFF00000002", 0xFFFFFFFF00000070UL)]
        public void ASeedPastEveryHandle_IsLeft(string handle, ulong seed)
        {
            string text = Seeded(WithLineOfHandle(handle), seed);

            Assert.Equal(text, Saved(Open(text)));
        }

        [Fact]
        public void HandlesPastASeed_AreAllPassedByTheNewOne()
        {
            string text = Seeded(WithLineOfHandle("FFFFFFFF00000002"), 0x1000);

            Assert.Equal("FFFFFFFF00000003", OnlySeedWritten(text, Saved(Open(text))));
        }

        [Fact]
        public void ADrawingCompleted_KeepsASeedPastEveryHandle()
        {
            string text = HeaderAndEntities("AC1032", true, true)
                .Replace("AC1032\n", "AC1032\n9\n$HANDSEED\n5\nFFFFFFFF00000070\n");

            string saved = Saved(Open(text));

            AssertWhole(saved);
            Assert.Contains("$HANDSEED\n5\nFFFFFFFF00000070\n", saved);
        }

        // AutoCAD 2021 takes off the ordinary space alone: a no-break or an ideographic space at an end is part of a name.
        [Theory]
        [InlineData("WALL\u00a0")]
        [InlineData("\u3000WALL")]
        public void ANameWithAUnicodeSpaceAtAnEnd_IsKeptByACompletion(string name)
        {
            List<List<Pair>> records = Records(Complete("AC1032"));
            List<Pair> row = records.Single(r => r[0].Value == "LAYER" && First(r, 2) == "WALLS");
            row.Find(p => p.Code == 2).Value = name;
            records.First(r => r[0].Value == "CIRCLE").Find(p => p.Code == 8).Value = name;
            // A table taken out, so that the save completes the drawing.
            records.RemoveAll(r => r.Any(p => p.Value == "APPID"));

            List<List<Pair>> saved = Records(Saved(Open(Text(records))));

            Assert.Equal(name, First(Section(saved, "ENTITIES").Single(r => r[0].Value == "CIRCLE"), 8));
        }

        // "^ " is how a DXF writes a caret: any other character after ^ makes a control character, or a name refused.
        [Theory]
        [InlineData("A^ B", false)]
        [InlineData("A^IB", true)]
        [InlineData("A^B", true)]
        [InlineData("AB^", true)]
        [InlineData("A\u007fB", true)]
        [InlineData("AB\u00a0", false)]
        public void ACaretAndADelete_AreRefusedInAName(string name, bool refused) =>
            Assert.Equal(refused, DxfVersionConverter.RefusedName("LAYER", name));

        // AutoCAD 2021 opens a file whose MTEXT, leader or tolerance names what it refuses elsewhere, and one with a layer
        // of a reference that is not there: not edited, it is written as it stands.
        [Theory]
        [InlineData("MTEXT", 7, "XR~S")]
        [InlineData("MTEXT", 7, "A/S")]
        [InlineData("LEADER", 3, "XR~D")]
        [InlineData("TOLERANCE", 3, "XR~D")]
        [InlineData("LINE", 8, "XR~WALL")]
        [InlineData("LINE", 1003, "XR~WALL")]
        public void WhatAutoCadOpens_IsNotWrittenAnewUnedited(string type, int code, string name)
        {
            string value = name.Replace('~', '|');
            string line =
                "  0|" + type + "|5|F00|100|AcDbEntity|8|0|100|AcDbLine|10|0|20|0|11|1|21|1|".Replace('|', '\n');
            line = line.Replace('|', '\n');
            line =
                code == 8 ? line.Replace("8\n0\n", "8\n" + value + "\n")
                : code == 1003 ? line + "1001\nACAD\n1000\nx\n1002\n{\n1003\n" + value + "\n1002\n}\n"
                : line + code + "\n" + value + "\n";
            string text = Complete("AC1032");
            int from = text.IndexOf("ENTITIES\n", StringComparison.Ordinal);
            text = text.Insert(text.IndexOf("  0\nENDSEC", from, StringComparison.Ordinal), line);
            text = Seeded(text, 0x1000);

            DxfDatabase db = Open(text);

            Assert.Equal(text, Saved(db));
        }

        // AutoCAD 2021 reads "WALLS " as no name of a layer: what names it, and its record, are given the name without.
        [Fact]
        public void ARecordAndWhatNamesIt_BothWithASpace_AreBothTrimmed()
        {
            string text = WithLine("8|WALLS ").Replace("2\nWALLS\n", "2\nWALLS \n");
            Assert.Contains("2\nWALLS \n", text);

            List<List<Pair>> records = Records(Saved(Open(text)));

            Assert.Equal(new[] { "0", "WALLS" }, Names(records, "LAYER"));
            Assert.Equal("WALLS", First(Section(records, "ENTITIES").Single(r => First(r, 5) == "F00"), 8));
        }

        // AutoCAD 2021 faults on listing the entities of a drawing whose table names a style that is not there.
        [Fact]
        public void ATableWhoseStyleIsLost_IsGivenTheStandardStyle()
        {
            string text = Complete("AC1032");
            string line =
                "  0|ACAD_TABLE|5|F00|100|AcDbEntity|8|0|100|AcDbBlockReference|2|B1|10|0|20|0|100|AcDbTable|342|E09|".Replace(
                    '|',
                    '\n'
                );
            int from = text.IndexOf("ENTITIES\n", StringComparison.Ordinal);
            text = text.Insert(text.IndexOf("  0\nENDSEC", from, StringComparison.Ordinal), line);
            int objects = text.IndexOf("  0\nSECTION\n  2\nOBJECTS", StringComparison.Ordinal);
            int to = text.IndexOf("ENDSEC\n", objects, StringComparison.Ordinal) + "ENDSEC\n".Length;
            text = text.Remove(objects, to - objects);

            List<List<Pair>> records = Records(Saved(Open(text)));

            string style = First(Section(records, "ENTITIES").Single(r => r[0].Value == "ACAD_TABLE"), 342).Trim();
            List<List<Pair>> made = Section(records, "OBJECTS");
            Assert.Equal("TABLESTYLE", made.Single(r => First(r, 5) == style)[0].Value);
        }

        // A seed of FFFFFFFFFFFFFFFF says nothing of the handles there are: an edit finds its own.
        [Theory]
        [InlineData(0xFFFFFFFFFFFFFFFFUL)]
        [InlineData(0xFFFFFFFFFFFFFFFEUL)]
        public void AnEditOfADrawingWithNoRoomAfterItsSeed_FindsAHandle(ulong seed)
        {
            string text = Complete("AC1032");
            ulong highest = Highest(text);
            DxfDatabase db = Open(Seeded(text, seed));
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 1, 0));

            db.ModelSpace.AppendEntity(line);

            Assert.True(Convert.ToUInt64(line.Handle, 16) > highest);
            Assert.True(Convert.ToUInt64(line.Handle, 16) < 0x10000);
            AssertWhole(Saved(db));
        }

        // A name written with \U+ escapes is that of its record: no second one is made, which AutoCAD 2021 discards.
        [Fact]
        public void AnApplicationWrittenWithEscapes_IsGivenNoSecondRecord()
        {
            string line =
                "  0|LINE|5|F00|100|AcDbEntity|8|0|100|AcDbLine|10|0|20|0|11|1|21|1|1001|APPE|1000|x|".Replace(
                    '|',
                    '\n'
                );
            string text = Complete("AC1032");
            int from = text.IndexOf("ENTITIES\n", StringComparison.Ordinal);
            text = text.Insert(text.IndexOf("  0\nENDSEC", from, StringComparison.Ordinal), line);
            // A save gives the application its record; both are then written with the escape.
            text = Saved(Open(text)).Replace("\nAPPE\n", "\nAPP\\U+0045\n");
            Assert.Contains("APP\\U+0045", Names(Records(text), "APPID"));

            Assert.Equal(text, Saved(Open(text)));
        }

        // AutoCAD 2021 reads the handles of a drawing of R12 by its $HANDSEED: with none it gives new ones, and what names a
        // handle names another, or nothing.
        [Theory]
        [InlineData("")]
        [InlineData("9|$HANDLING|70|1|")]
        public void AnR12FileWithoutASeed_IsSavedWithOneOnceChanged(string header)
        {
            string text = R12(header, "0|LINE|5|1A|8|0|10|0|20|0|11|1|21|0|");
            Assert.Equal(text, Saved(Open(text)));
            DxfDatabase db = Open(text);
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 1, 0));
            db.ModelSpace.AppendEntity(line);

            List<List<Pair>> records = Records(Saved(db));

            List<Pair> head = records.Single(r => r[0].Value == "SECTION" && First(r, 2) == "HEADER");
            ulong seed = Convert.ToUInt64(head[head.FindIndex(p => p.Value == "$HANDSEED") + 1].Value.Trim(), 16);
            Assert.True(seed > Convert.ToUInt64(line.Handle, 16));
            Assert.True(seed > 0x1A);
            Assert.Equal("1", head[head.FindIndex(p => p.Value == "$HANDLING") + 1].Value.Trim());
        }

        // Given $HANDSEED, AutoCAD 2021 discards a drawing with an entity that has no handle, or 0, or that of another.
        [Theory]
        [InlineData("")]
        [InlineData("5|0|")]
        [InlineData("5|1A|")]
        [InlineData("5|01a|")]
        public void AnR12FileWithAnEntityWithoutAHandleOfItsOwn_IsGivenNoSeed(string handle)
        {
            DxfDatabase db = Open(
                R12("", "0|LINE|5|1A|8|0|10|0|20|0|11|1|21|0|0|LINE|" + handle + "8|0|10|0|20|0|11|1|21|0|")
            );
            db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 1, 0)));

            Assert.DoesNotContain("$HANDSEED", Saved(db));
        }

        // The 5 of a dimension style of R12 names its arrowhead.
        [Fact]
        public void AnR12FileWhoseDimensionStylesShareAnArrowhead_IsGivenASeed()
        {
            string style = "0|DIMSTYLE|2|";
            string tables =
                "0|SECTION|2|TABLES|0|TABLE|2|DIMSTYLE|70|2|"
                + style
                + "A|70|0|5|DOT|"
                + style
                + "B|70|0|5|DOT|0|ENDTAB|0|ENDSEC|";
            string text = R12("", "0|LINE|5|1A|8|0|10|0|20|0|11|1|21|0|");
            int at = text.IndexOf("0\nSECTION\n2\nENTITIES", StringComparison.Ordinal);
            DxfDatabase db = Open(text.Insert(at, tables.Replace('|', '\n')));
            db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 1, 0)));

            Assert.Contains("$HANDSEED", Saved(db));
        }

        [Fact]
        public void AnR12FileWithHandlingOff_IsGivenNoSeed()
        {
            DxfDatabase db = Open(R12("9|$HANDLING|70|0|", "0|LINE|5|1A|8|0|10|0|20|0|11|1|21|0|"));
            db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 1, 0)));

            Assert.DoesNotContain("$HANDSEED", Saved(db));
        }

        [Theory]
        [InlineData("\n")]
        [InlineData("\r\n")]
        public void WhatIsPutIn_EndsItsLinesAsTheFileDoes(string end)
        {
            string saved = Saved(Open(HeaderAndEntities("AC1032", true, true).Replace("\n", end)));

            int lines = saved.Count(c => c == '\n');
            Assert.Equal(end.Length == 2 ? lines : 0, saved.Count(c => c == '\r'));
        }
    }
}
