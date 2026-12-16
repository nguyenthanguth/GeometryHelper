using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// What an extension dictionary brings with the entity copied (<see cref="DxfDatabase.WblockCloneObjects"/>), as AutoCAD's
    /// deep clone brings the objects an entity owns: the pointers among them mapped to the copies, a table left to build its
    /// content as it does for any table without one, the clips of the INSERTs in the blocks a copy brings, an object two
    /// entities point at copied once.
    /// </summary>
    public class DxfCloneExtensionDictionaryTests
    {
        private static readonly GeoPoint2[] Square =
        {
            new GeoPoint2(0, 0),
            new GeoPoint2(50, 0),
            new GeoPoint2(50, 50),
            new GeoPoint2(0, 50),
        };

        private sealed class Rec
        {
            public string Type;
            public List<KeyValuePair<int, string>> Groups = new List<KeyValuePair<int, string>>();

            public string Handle => Of(5).FirstOrDefault();

            public IEnumerable<string> Of(int code) => Groups.Where(g => g.Key == code).Select(g => g.Value);
        }

        private static List<Rec> Records(string text)
        {
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            var records = new List<Rec>();

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                int code = int.Parse(lines[i].Trim());
                string value = lines[i + 1].Trim();

                if (code == 0)
                {
                    records.Add(new Rec { Type = value });
                }
                else if (records.Count > 0)
                {
                    records[records.Count - 1].Groups.Add(new KeyValuePair<int, string>(code, value));
                }
            }

            return records;
        }

        /// <summary>The text a drawing is saved as: a table gets its content made then, as AutoCAD reads a file.</summary>
        private static string Saved(DxfDatabase db)
        {
            string path = Path.Combine(Path.GetTempPath(), "gh-cloneext-" + Guid.NewGuid().ToString("N") + ".dxf");

            try
            {
                db.Save(path);
                return File.ReadAllText(path);
            }
            finally
            {
                File.Delete(path);
            }
        }

        #region Tables

        /// <summary>A drawing read back from a file that holds one table, with the extension dictionary AutoCAD gives it.</summary>
        private static DxfDatabase ReadTable(out DxfTable table)
        {
            var made = new DxfDatabase("AC1032");
            var t = new DxfTable(GeoPoint3.Origin, 3, 2, 8, 30);
            made.ModelSpace.AppendEntity(t);
            t.SetValue(1, 0, "a");
            DxfDatabase read = DxfDatabase.Parse(Saved(made));
            table = read.ModelSpace.OfType<DxfTable>().Single();
            Assert.NotNull(table.ExtensionDictionary);
            return read;
        }

        /// <summary>Every table of the text has a round trip of its own that holds a TABLEGEOMETRY owned by it, and is listed in ACDB_RECOMPOSE_DATA.</summary>
        private static void AssertEveryTableOwnsItsContent(string text, int tables)
        {
            List<Rec> records = Records(text);
            Rec[] found = records.Where(r => r.Type == "ACAD_TABLE").ToArray();
            Assert.Equal(tables, found.Length);
            Assert.Equal(tables, records.Count(r => r.Type == "TABLEGEOMETRY"));
            Assert.Equal(tables, records.Count(r => r.Type == "TABLECONTENT"));

            foreach (Rec table in found)
            {
                Rec dictionary = records.Single(r => r.Type == "DICTIONARY" && r.Handle == table.Of(360).Single());
                Rec round = records.Single(r => r.Type == "XRECORD" && dictionary.Of(360).Contains(r.Handle));
                Rec geometry = records.Single(r => r.Type == "TABLEGEOMETRY" && r.Handle == round.Of(361).Single());
                Assert.Equal(round.Handle, geometry.Of(330).First());
            }

            Assert.Equal(tables, found.Select(t => t.Of(360).Single()).Distinct().Count());
            Assert.Contains(records, r => r.Type == "XRECORD" && found.All(t => r.Of(330).Contains(t.Handle)));
        }

        [Fact]
        public void ATableCopiedWithinTheDrawing_BuildsItsOwnContentWhenSaved_AsAnyTableWithoutOneDoes()
        {
            DxfDatabase read = ReadTable(out DxfTable source);

            var copy = (DxfTable)read.WblockCloneObjects(new DxfEntity[] { source }, read.ModelSpace).Single();

            Assert.Null(copy.ExtensionDictionary);
            AssertEveryTableOwnsItsContent(Saved(read), 2);
        }

        [Fact]
        public void ATableCopiedIntoABlockOfTheDrawing_BuildsItsOwnContentWhenSaved()
        {
            DxfDatabase read = ReadTable(out DxfTable source);
            var block = new DxfBlockTableRecord { Name = "NT" };
            read.BlockTable.Add(block);

            read.WblockCloneObjects(new DxfEntity[] { source }, block);

            Assert.Null(block.OfType<DxfTable>().Single().ExtensionDictionary);
            AssertEveryTableOwnsItsContent(Saved(read), 2);
        }

        [Fact]
        public void ATableCopiedIntoAnotherDrawing_BuildsItsOwnContentWhenSaved()
        {
            DxfDatabase read = ReadTable(out DxfTable source);
            var other = new DxfDatabase("AC1032");

            var copy = (DxfTable)read.WblockCloneObjects(new DxfEntity[] { source }, other.ModelSpace).Single();

            Assert.Null(copy.ExtensionDictionary);
            AssertEveryTableOwnsItsContent(Saved(other), 1);
        }

        #endregion

        #region Pointers

        private static DxfXrecord Record(params DxfTypedValue[] data)
        {
            var record = new DxfXrecord();
            record.Append(data);
            return record;
        }

        [Fact]
        public void TheObjectsAnExtensionDictionaryOwnsCopiedWithinTheDrawing_PointAtTheCopiesOfWhatWasCopiedWithThem()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "TB" };
            db.BlockTable.Add(block);
            var inside = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 0, 0));
            var outside = new DxfLine(new GeoPoint3(0, 5, 0), new GeoPoint3(1, 5, 0));
            var insert = new DxfBlockReference(GeoPoint3.Origin, block);
            db.ModelSpace.AppendEntity(inside);
            db.ModelSpace.AppendEntity(outside);
            db.ModelSpace.AppendEntity(insert);
            insert.ClipTo(Square, GeoTransform3.Identity);
            var owned = Record(new DxfTypedValue(1, "owned"));
            insert.ExtensionDictionary.SetAt("GH_OWNED", owned);
            var link = Record(
                new DxfTypedValue(340, inside.Handle),
                new DxfTypedValue(340, outside.Handle),
                new DxfTypedValue(360, owned.Handle)
            );
            insert.ExtensionDictionary.SetAt("GH_LINK", link);

            IReadOnlyList<DxfEntity> copies = db.WblockCloneObjects(new DxfEntity[] { inside, insert }, db.ModelSpace);

            var copiedInside = (DxfLine)copies[0];
            var copiedInsert = (DxfBlockReference)copies[1];
            var copiedLink = Assert.IsType<DxfXrecord>(copiedInsert.ExtensionDictionary.GetAt("GH_LINK"));
            var copiedOwned = Assert.IsType<DxfXrecord>(copiedInsert.ExtensionDictionary.GetAt("GH_OWNED"));
            Assert.Equal(
                new[] { copiedInside.Handle, outside.Handle, copiedOwned.Handle },
                copiedLink.Data.Select(d => d.Value).ToArray()
            );
            Assert.NotEqual(owned.Handle, copiedOwned.Handle);

            // Owners and reactors name the copies: the owner of each object is the dictionary it is in.
            List<Rec> records = Records(db.ToText());
            Rec dictionary = records.Single(r =>
                r.Type == "DICTIONARY" && r.Handle == copiedInsert.ExtensionDictionary.Handle
            );
            Assert.Equal(copiedInsert.Handle, dictionary.Of(330).Single());
            Rec filter = records.Single(r =>
                r.Type == "SPATIAL_FILTER" && r.Handle == copiedInsert.SpatialFilter.Handle
            );
            Rec filters = records.Single(r =>
                r.Type == "DICTIONARY" && r.Handle == copiedInsert.ExtensionDictionary.GetAt("ACAD_FILTER").Handle
            );
            Assert.All(filter.Of(330), owner => Assert.Equal(filters.Handle, owner));
            Assert.All(filters.Of(330), owner => Assert.Equal(copiedInsert.ExtensionDictionary.Handle, owner));
            Assert.All(new[] { copiedOwned.Handle, copiedLink.Handle }, h =>
                Assert.Equal(dictionary.Handle, records.Single(r => r.Handle == h).Of(330).First())
            );
        }

        [Fact]
        public void AnObjectTheCopiedRecordOwns_IsCopiedWithItAndOwnedByItsCopy()
        {
            var db = new DxfDatabase("AC1032");
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 0, 0));
            db.ModelSpace.AppendEntity(line);
            line.CreateExtensionDictionary();
            var parent = Record(new DxfTypedValue(1, "parent"));
            line.ExtensionDictionary.SetAt("GH_PARENT", parent);
            DxfItem child = db.File.AddObject("XRECORD", parent.Handle, b =>
            {
                b.Group(100, "AcDbXrecord");
                b.Group(280, "1");
                b.Group(1, "child");
            });
            parent.Append(new[] { new DxfTypedValue(361, child.Handle) });

            DxfEntity copy = db.WblockCloneObjects(new DxfEntity[] { line }, db.ModelSpace).Single();

            var copiedParent = (DxfXrecord)copy.ExtensionDictionary.GetAt("GH_PARENT");
            string copiedChild = copiedParent.Data.Single(d => d.TypeCode == 361).Value;
            Assert.NotEqual(child.Handle, copiedChild);
            List<Rec> records = Records(db.ToText());
            Assert.Equal(copiedParent.Handle, records.Single(r => r.Handle == copiedChild).Of(330).First());
            Assert.Equal(2, records.Count(r => r.Type == "XRECORD" && r.Of(1).Contains("child")));
        }

        /// <summary>A line with a record that points at objects other than its own: a line outside the copy, an object of the named object dictionary and a GROUP.</summary>
        private static DxfLine PointingAtObjectsOfOthers(DxfDatabase db, out string[] pointed)
        {
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 0, 0));
            var other = new DxfLine(new GeoPoint3(0, 1, 0), new GeoPoint3(1, 1, 0));
            db.ModelSpace.AppendEntity(line);
            db.ModelSpace.AppendEntity(other);
            var group = new DxfGroup("grp", true);
            db.GroupDictionary.SetAt("G1", group);
            group.Append(other);
            var named = Record(new DxfTypedValue(1, "named"));
            db.NamedObjectsDictionary.SetAt("GH_NAMED", named);
            line.CreateExtensionDictionary();
            line.ExtensionDictionary.SetAt(
                "GH_LINK",
                Record(
                    new DxfTypedValue(360, other.Handle),
                    new DxfTypedValue(350, named.Handle),
                    new DxfTypedValue(350, group.Handle),
                    new DxfTypedValue(340, other.Handle)
                )
            );
            pointed = new[] { other.Handle, named.Handle, group.Handle, other.Handle };
            return line;
        }

        [Fact]
        public void APointerAtObjectsOthersOwn_IsKeptAsItWasInTheCopyWithinTheDrawing_AndCopiesNoGroupOrRecord()
        {
            var db = new DxfDatabase("AC1032");
            DxfLine line = PointingAtObjectsOfOthers(db, out string[] pointed);

            DxfEntity copy = db.WblockCloneObjects(new DxfEntity[] { line }, db.ModelSpace).Single();

            var link = (DxfXrecord)copy.ExtensionDictionary.GetAt("GH_LINK");
            Assert.Equal(pointed, link.Data.Select(d => d.Value).ToArray());
            List<Rec> records = Records(db.ToText());
            Assert.Equal(1, records.Count(r => r.Type == "GROUP"));
            Assert.Equal(1, records.Count(r => r.Type == "XRECORD" && r.Of(1).Contains("named")));
            Assert.Single(records.Single(r => r.Type == "GROUP").Of(340));
        }

        [Fact]
        public void APointerAtObjectsOthersOwn_IsNullInTheCopyIntoAnotherDrawing_AndCopiesNoGroupOrRecord()
        {
            var db = new DxfDatabase("AC1032");
            DxfLine line = PointingAtObjectsOfOthers(db, out _);
            var other = new DxfDatabase("AC1032");

            DxfEntity copy = db.WblockCloneObjects(new DxfEntity[] { line }, other.ModelSpace).Single();

            var link = (DxfXrecord)copy.ExtensionDictionary.GetAt("GH_LINK");
            Assert.All(link.Data, d => Assert.Equal("0", d.Value));
            List<Rec> records = Records(other.ToText());
            Assert.DoesNotContain(records, r => r.Type == "GROUP");
            Assert.DoesNotContain(records, r => r.Type == "XRECORD" && r.Of(1).Contains("named"));
        }

        [Fact]
        public void APointerAtNothingThatIsThere_IsKeptAsItWasInTheCopyWithinTheDrawing()
        {
            var db = new DxfDatabase("AC1032");
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 0, 0));
            db.ModelSpace.AppendEntity(line);
            line.CreateExtensionDictionary();
            line.ExtensionDictionary.SetAt(
                "GH_LINK",
                Record(new DxfTypedValue(360, "FFFF0"), new DxfTypedValue(340, "FFFF1"))
            );

            DxfEntity copy = db.WblockCloneObjects(new DxfEntity[] { line }, db.ModelSpace).Single();

            var link = (DxfXrecord)copy.ExtensionDictionary.GetAt("GH_LINK");
            Assert.Equal(new[] { "FFFF0", "FFFF1" }, link.Data.Select(d => d.Value).ToArray());
        }

        #endregion

        #region Blocks brought and dynamic blocks

        [Fact]
        public void AClippedInsertInABlockACopyBrings_StaysClipped()
        {
            var source = new DxfDatabase("AC1032");
            var line = new DxfBlockTableRecord { Name = "LN" };
            var outer = new DxfBlockTableRecord { Name = "TB" };
            source.BlockTable.Add(line);
            source.BlockTable.Add(outer);
            line.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 100, 0)));
            var inner = new DxfBlockReference(new GeoPoint3(10, 20, 0), line);
            outer.AppendEntity(inner);
            inner.ClipTo(Square, GeoTransform3.Identity);
            var insert = new DxfBlockReference(GeoPoint3.Origin, outer);
            source.ModelSpace.AppendEntity(insert);
            var other = new DxfDatabase("AC1032");

            source.WblockCloneObjects(new DxfEntity[] { insert }, other.ModelSpace);

            DxfBlockReference brought = other.BlockTable["TB"].OfType<DxfBlockReference>().Single();
            Assert.NotNull(brought.SpatialFilter);
            Assert.Equal(inner.ClipOutline.Count, brought.ClipOutline.Count);
        }

        [Fact]
        public void ADynamicInsertWithAClip_KeepsTheClipAndStaysDynamic()
        {
            var source = new DxfDatabase("AC1032");
            DxfBlockTableRecord panel = DxfCopyD23eTests.Panel(source, "GH_PANEL");
            var insert = new DxfBlockReference(new GeoPoint3(400, 0, 0), panel);
            source.ModelSpace.AppendEntity(insert);
            insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "Width").Value = 150.0;
            insert.ClipTo(Square, GeoTransform3.Identity);
            var other = new DxfDatabase("AC1032");

            var copy = (DxfBlockReference)
                source.WblockCloneObjects(new DxfEntity[] { insert }, other.ModelSpace).Single();

            Assert.NotNull(copy.SpatialFilter);
            Assert.True(copy.IsDynamicBlock);
            Assert.Equal(
                150.0,
                Convert.ToDouble(
                    copy.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "Width").Value,
                    System.Globalization.CultureInfo.InvariantCulture
                ),
                6
            );
        }

        #endregion
    }
}
