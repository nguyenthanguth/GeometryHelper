using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using GeometryHelper.UnitTest.Dwg;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// What dxfver11 changed in the engine, held to give what it gave before: a table's cells set one by one are written into the
    /// bytes of the cell alone (the saved bytes of every scenario are the SHA-256 the library gave before, in .NET Framework and
    /// .NET 10), the names under which the named object dictionary holds an object are found for every handle at once, the name
    /// of the block a table is drawn by is read from the head of its record, and a body or region saved to R2013 is neither
    /// dated by the clock nor given a GUID at random.
    /// </summary>
    public class DxfSpeed11Tests
    {
        #region The bytes the library saved before

        // C2: the R2000 lines of rounds 0 and 1 of AC1032 and AC1024 changed: a long text in R2000 is now written as AutoCAD's table, not as its block.
        // Pins updated when the *Active VPORT group 72 (circle zoom) became 1000.
        // AC1015/AC1018 pins updated when R2000/R2004 table append padded group 177 as DxfVersionConverter/AutoCAD does (audit14 #42).
        private static readonly string[] CellEditsLines =
        {
            "AC1032 round 0 native 393C7716D79D341E82EF38B8",
            "AC1032 round 0 R2013 564B85D3467E81C349CCFDF8",
            "AC1032 round 0 R2000 7065AB94E74E3D216FA568A1",
            "AC1032 round 1 native 357A7C8B551D838A4C53DF7D",
            "AC1032 round 1 R2013 C0F85EFAF723D798D436A56B",
            "AC1032 round 1 R2000 95627EB2C26764935B527044",
            "AC1032 round 2 native 5B188D9DA23D3DE1BA1CF8EA",
            "AC1032 round 2 R2013 7955D4B66BC46F685E021FE7",
            "AC1032 round 2 R2000 B16448C5063444B76A154569",
            "AC1015 round 0 native A4BCC819CCFA58029F3C8A7E",
            "AC1015 round 0 R2013 89C1AB27AF6EBA0737882F5D",
            "AC1015 round 0 R2000 A4BCC819CCFA58029F3C8A7E",
            "AC1015 round 1 native 931046B488BB7ECE6481448D",
            "AC1015 round 1 R2013 D24120D85E99D84805F5EE54",
            "AC1015 round 1 R2000 931046B488BB7ECE6481448D",
            "AC1015 round 2 native 325AEDACA2EC65B1E7E156A1",
            "AC1015 round 2 R2013 8408102AD7B4C2121ED277D6",
            "AC1015 round 2 R2000 325AEDACA2EC65B1E7E156A1",
            "AC1018 round 0 native E18CA70093A84F12C5710240",
            "AC1018 round 0 R2013 545E7990508E358B8D02FB6A",
            "AC1018 round 0 R2000 A4BCC819CCFA58029F3C8A7E",
            "AC1018 round 1 native 079B979409F808D8E1B3751C",
            "AC1018 round 1 R2013 750947988DCE4946A2028E2B",
            "AC1018 round 1 R2000 931046B488BB7ECE6481448D",
            "AC1018 round 2 native 5510F1416AA8D22398C5A9BC",
            "AC1018 round 2 R2013 2E39D0BAF2E5882B376FBB20",
            "AC1018 round 2 R2000 325AEDACA2EC65B1E7E156A1",
            "AC1024 round 0 native 7523712A6448F6A193034034",
            "AC1024 round 0 R2013 564B85D3467E81C349CCFDF8",
            "AC1024 round 0 R2000 7065AB94E74E3D216FA568A1",
            "AC1024 round 1 native 5F59BB17AA1257E431E96B85",
            "AC1024 round 1 R2013 C0F85EFAF723D798D436A56B",
            "AC1024 round 1 R2000 95627EB2C26764935B527044",
            "AC1024 round 2 native 306C333E4DB11C74FB0126F0",
            "AC1024 round 2 R2013 7955D4B66BC46F685E021FE7",
            "AC1024 round 2 R2000 B16448C5063444B76A154569",
        };

        private static readonly string[] CellEditsAfterReadingLines =
        {
            "crlf False padded True round 0 E0BD94B83EF44D51778A5956",
            "crlf False padded True round 1 5E035A0BF0F5C5AF7B9161F8",
            "crlf False padded True R2013 4CCCEFCCA28D9920DB738607",
            "crlf False padded False round 0 0592338A720783F9A8DD6071",
            "crlf False padded False round 1 E4AA428C7C6B2FF557C9367D",
            "crlf False padded False R2013 44B3211854E3658190856725",
            "crlf True padded True round 0 598F6024C25A44BEB056117C",
            "crlf True padded True round 1 87D334FF71EAE639A8234BAA",
            "crlf True padded True R2013 F64E46D187837BD66F779D7E",
            "crlf True padded False round 0 046E62DB5709E3255D04E323",
            "crlf True padded False round 1 BC776D0B384BAC946E91B81B",
            "crlf True padded False R2013 75526514DDF8F2B0CA8FE592",
        };

        private static readonly string[] ManyTablesLines =
        {
            "tables 10 24AC7F7C0AA7E6C7BC59B84F",
            "tables 20 12639A65FD0C4BF9C20F2E17",
            "tables 30 77AB7C7676EC98E98217D386",
            "tables R2013 940CA68400A60875BDF8D01C",
        };

        private static readonly string[] ClonesLines =
        {
            "copies 25 34BCFDAD86E900D36A1CF4EA",
            "twice 4B93F3E5086918AF219015AC E32F654FC6258A646BC06EF0",
        };

        [Fact]
        public void CellsEditedRoundAfterRound_SaveToTheBytesTheyDidBefore_InEveryVersionTheyAreMadeIn()
        {
            Assert.Equal(CellEditsLines, DxfSpeed11Scenarios.CellEdits());
        }

        [Fact]
        public void ATableReadBackInEveryLineEndAndPadding_AndEditedCellByCell_SavesToTheBytesItDidBefore()
        {
            Assert.Equal(CellEditsAfterReadingLines, DxfSpeed11Scenarios.CellEditsAfterReading());
        }

        [Fact]
        public void TablesAddedOneAfterAnother_SaveToTheBytesTheyDidBefore()
        {
            Assert.Equal(ManyTablesLines, DxfSpeed11Scenarios.ManyTables());
        }

        [Fact]
        public void TablesCopiedToAnotherDrawing_SaveToTheBytesTheyDidBefore()
        {
            Assert.Equal(ClonesLines, DxfSpeed11Scenarios.Clones());
        }

        #endregion

        #region Cells set one by one

        private static DxfDatabase Metric()
        {
            var db = new DxfDatabase("AC1032");
            db.SetHeader("$MEASUREMENT", new DxfTypedValue(70, "1"));
            db.NamedObjectsDictionary.SetAt("ACAD_TABLESTYLE", new DxfDBDictionary());
            db.TableStyleDictionary.SetAt("Standard", new DxfTableStyle());
            return db;
        }

        [Fact]
        public void TheTextOfEveryCellOfATableOf1500Cells_SetOneByOne_TakesSecondsNotMinutes()
        {
            // Each cell cost a reading and a writing of every group of the record: 8 ms at 1 000 cells, 12 s for these 1 500.
            DxfTable table = null;
            SpeedGuard.AssertWithin(
                5,
                () =>
                {
                    DxfDatabase db = Metric();
                    table = new DxfTable(new GeoPoint3(0, 0, 0), 150, 10, 9.0, 30.0);
                    db.ModelSpace.AppendEntity(table);

                    return table;
                },
                made =>
                {
                    for (int r = 0; r < 150; r++)
                    {
                        for (int c = 0; c < 10; c++)
                        {
                            made.SetTextString(r, c, "cell " + (r * 10 + c));
                        }
                    }
                }
            );

            Assert.Equal("cell 1234", table.TextString(123, 4));
            Assert.Equal("cell 1499", table.TextString(149, 9));
            Assert.Equal("cell 0", table.TextString(0, 0));
        }

        [Fact]
        public void ACellSetThroughTheCellAlone_IsReadBackAsSetEverywhereElseUntouched()
        {
            DxfDatabase db = Metric();
            var table = new DxfTable(new GeoPoint3(0, 0, 0), 8, 4, 9.0, 30.0);
            db.ModelSpace.AppendEntity(table);

            // The first edits write the record whole, the later ones into the bytes of one cell.
            for (int k = 0; k < 6; k++)
            {
                table.SetTextString(2, 1, "first " + k);
            }

            table.SetAlignment(3, 2, DxfCellAlignment.BottomRight);
            table.SetTextHeight(3, 2, 4.5);
            table.SetValue(4, 0, 42);
            table.SetTextString(5, 3, "long " + new string('x', 700));

            Assert.Equal("first 5", table.TextString(2, 1));
            Assert.Equal(DxfCellAlignment.BottomRight, table.Alignment(3, 2));
            Assert.Equal(4.5, table.TextHeight(3, 2));
            Assert.Equal(42, table.Value(4, 0));
            Assert.Equal("long " + new string('x', 700), table.TextString(5, 3));
            Assert.Equal(string.Empty, table.TextString(7, 3));
            Assert.Equal(string.Empty, table.TextString(1, 1));
        }

        [Fact]
        public void ACellOutsideTheTable_IsRefusedAsBefore_AfterTheCellsWereSetThroughTheirBytes()
        {
            DxfDatabase db = Metric();
            var table = new DxfTable(new GeoPoint3(0, 0, 0), 4, 3, 9.0, 30.0);
            db.ModelSpace.AppendEntity(table);

            for (int k = 0; k < 4; k++)
            {
                table.SetTextString(1, 1, "set " + k);
            }

            Assert.Throws<ArgumentOutOfRangeException>(() => table.SetTextString(4, 0, "x"));
            Assert.Throws<ArgumentOutOfRangeException>(() => table.SetTextString(0, 3, "x"));
            Assert.Throws<ArgumentOutOfRangeException>(() => table.SetAlignment(-1, 0, DxfCellAlignment.TopLeft));
            Assert.Equal("set 3", table.TextString(1, 1));
        }

        [Fact]
        public void ACellSetAfterTheTableWasEditedByAnotherSetter_StillGivesTheBytesOfTheRecordWrittenWhole()
        {
            // Two tables edited in the same order but for the structure edit in the middle, which rewrites the record whole.
            DxfDatabase a = Metric();
            DxfDatabase b = Metric();
            var one = new DxfTable(new GeoPoint3(0, 0, 0), 6, 4, 9.0, 30.0);
            var two = new DxfTable(new GeoPoint3(0, 0, 0), 6, 4, 9.0, 30.0);
            a.ModelSpace.AppendEntity(one);
            b.ModelSpace.AppendEntity(two);

            foreach (DxfTable table in new[] { one, two })
            {
                for (int k = 0; k < 4; k++)
                {
                    table.SetTextString(2, 2, "a" + k);
                    table.SetTextString(3, 0, "b" + k);
                }
            }

            one.SetRowHeight(2, 12.0);
            two.SetRowHeight(2, 12.0);

            foreach (DxfTable table in new[] { one, two })
            {
                for (int k = 0; k < 4; k++)
                {
                    table.SetTextHeight(4, 1, 2.0 + k);
                    table.SetTextString(5, 3, "c" + k);
                }
            }

            Assert.Equal(
                DxfSpeed11Scenarios.Hash(DxfSpeed11Scenarios.Saved(a)),
                DxfSpeed11Scenarios.Hash(DxfSpeed11Scenarios.Saved(b))
            );
        }

        [Fact]
        public void TheBlockANamesBlockTableIsKept_ByTheNamesTheFileHoldsOfInserts_AfterCellsAreSetThroughTheirBytes()
        {
            DxfDatabase db = Metric();
            var table = new DxfTable(new GeoPoint3(0, 0, 0), 5, 3, 9.0, 30.0);
            db.ModelSpace.AppendEntity(table);
            string block = table.BlockTableRecord.Name;
            db.File.KeepInsertNames();

            for (int k = 0; k < 5; k++)
            {
                table.SetTextString(1, 1, "set " + k);
                table.SetTextHeight(2, 0, 3.0 + k);
            }

            Assert.False(db.File.InsertsNone(block));
            Assert.True(db.File.InsertsNone("*T999"));
        }

        #endregion

        #region What saving a drawing of many tables lists, and the styles it reads

        [Fact]
        public void EveryTableOfADrawingAndItsStyle_AreListedForRecomposing_InTheOrderOfTheirHandles()
        {
            DxfDatabase db = Metric();
            var handles = new List<string>();

            for (int t = 0; t < 40; t++)
            {
                var table = new DxfTable(new GeoPoint3(t * 100, 0, 0), 3, 2, 9.0, 30.0);
                db.ModelSpace.AppendEntity(table);
                handles.Add(table.Handle);
            }

            handles.Add(db.TableStyleDictionary.GetAt("Standard").Handle);
            var saved = DxfDatabase.Parse(Encoding.UTF8.GetString(DxfSpeed11Scenarios.Saved(db)));
            var recompose = (DxfXrecord)saved.NamedObjectsDictionary.GetAt("ACDB_RECOMPOSE_DATA");
            string[] listed = recompose.Data.Where(g => g.TypeCode == 330).Select(g => g.Value.Trim()).ToArray();

            Assert.Equal(
                handles.OrderBy(h => Convert.ToInt64(h, 16)).ToArray(),
                listed.OrderBy(h => Convert.ToInt64(h, 16)).ToArray()
            );
            Assert.Equal(listed.OrderBy(h => Convert.ToInt64(h, 16)).ToArray(), listed);
        }

        [Fact]
        public void ATableStyleRead_ThenChanged_IsReadAsChanged()
        {
            DxfDatabase db = Metric();
            var style = (DxfTableStyle)db.TableStyleDictionary.GetAt("Standard");

            double before = style.TextHeight(DxfRowType.DataRow);
            style.SetTextHeight(3.25, DxfRowType.DataRow);
            double middle = style.TextHeight(DxfRowType.DataRow);
            style.SetTextHeight(5.5, DxfRowType.DataRow);

            Assert.NotEqual(3.25, before);
            Assert.Equal(3.25, middle);
            Assert.Equal(5.5, style.TextHeight(DxfRowType.DataRow));
            Assert.Equal(5.5, style.TextHeight(DxfRowType.DataRow));
        }

        [Fact]
        public void TablesAddedOneAfterAnother_EachGetABlockOfItsOwn_AndACopyInTheDrawingSharesItsOriginals()
        {
            DxfDatabase db = Metric();
            var tables = new List<DxfTable>();

            for (int t = 0; t < 6; t++)
            {
                var table = new DxfTable(new GeoPoint3(t * 100, 0, 0), 2, 2, 9.0, 30.0);
                db.ModelSpace.AppendEntity(table);
                table.SetTextString(1, 1, "t" + t);
                tables.Add(table);
            }

            DxfTable copy = (DxfTable)db.WblockCloneObjects(new DxfEntity[] { tables[2] }, db.ModelSpace).Single();
            string[] names = tables.Select(t => t.BlockTableRecord.Name).ToArray();

            Assert.Equal(6, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.All(names, name => Assert.StartsWith("*T", name));

            // A picture another entity shares, as a copy in its own drawing does, is left as drawn (the table's documentation).
            Assert.Equal(names[2], copy.BlockTableRecord.Name);
        }

        #endregion

        #region The names a drawing holds its objects under

        public static IEnumerable<object[]> Drawings() =>
            new[]
            {
                "images_AC1032",
                "blocks_AC1032",
                "acis_AC1032",
                "curves_AC1032",
                "hatch_AC1032",
                "leaders_AC1032",
                "matvis_AC1032",
                "meshes_AC1032",
            }.Select(name => new object[] { name });

        private static string Text(string name) => Encoding.UTF8.GetString(DwgAnswerKey.Key(name));

        [Theory]
        [MemberData(nameof(Drawings))]
        public void TheNamesOfEveryObject_FoundForAllAtOnce_AreThoseFoundOneAtATime(string name)
        {
            DxfFile file = DxfFile.Parse(Text(name));
            Dictionary<ulong, KeyValuePair<DxfFile.Rec, bool>> objects = file.ReadObjects();
            Dictionary<ulong, KeyValuePair<string, string>> paths = file.NamedPaths(objects);
            int held = 0;

            foreach (ulong handle in objects.Keys.Concat(new ulong[] { 0, 0xFFFFFF, ulong.MaxValue }))
            {
                bool one = file.NamedPath(handle, out string dictionary, out string entry);

                Assert.Equal(one, paths.TryGetValue(handle, out KeyValuePair<string, string> all));

                if (one)
                {
                    held++;
                    Assert.Equal(dictionary, all.Key);
                    Assert.Equal(entry, all.Value);
                }
            }

            Assert.Equal(paths.Count > 0, held > 0);
        }

        [Fact]
        public void TheNamesOfTheObjectsOfADrawingWithManyDictionaries_AreThoseFoundOneAtATime()
        {
            DxfDatabase db = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);

            for (int d = 0; d < 20; d++)
            {
                var dictionary = new DxfDBDictionary();
                db.NamedObjectsDictionary.SetAt("OWN" + d, dictionary);

                for (int e = 0; e < 5; e++)
                {
                    dictionary.SetAt("e" + e, new DxfXrecord());
                }
            }

            DxfFile file = DxfFile.Parse(db.ToText());
            Dictionary<ulong, KeyValuePair<DxfFile.Rec, bool>> objects = file.ReadObjects();
            Dictionary<ulong, KeyValuePair<string, string>> paths = file.NamedPaths(objects);

            Assert.True(paths.Count >= 100, "paths " + paths.Count + " of " + objects.Count);

            foreach (ulong handle in objects.Keys)
            {
                bool one = file.NamedPath(handle, out string dictionary, out string entry);

                Assert.Equal(one, paths.TryGetValue(handle, out KeyValuePair<string, string> all));
                Assert.True(!one || (dictionary == all.Key && entry == all.Value));
            }
        }

        [Fact]
        public void TablesCopiedToAnotherDrawing_ReadTheDictionariesOfTheFirstOnce_NotOnceForEachPointer()
        {
            DxfDatabase source = Metric();

            for (int i = 0; i < 80; i++)
            {
                source.NamedObjectsDictionary.SetAt("OBJ" + i, new DxfXrecord());
            }

            var tables = new List<DxfEntity>();

            for (int t = 0; t < 40; t++)
            {
                var table = new DxfTable(new GeoPoint3(t * 100, 0, 0), 3, 2, 9.0, 30.0);
                source.ModelSpace.AppendEntity(table);
                tables.Add(table);
            }

            DxfDatabase target = Metric();
            int before = source.File.WholeReadings;
            source.WblockCloneObjects(tables, target.ModelSpace);

            // The root dictionary read for the paths of every object at once, where each of 40 tables' pointers read it.
            Assert.InRange(source.File.WholeReadings - before, 0, 2);
        }

        #endregion

        #region The name of the block a table is drawn by, from the head of its record

        [Theory]
        [MemberData(nameof(Drawings))]
        public void TheFirstTextOfACodeInTheFirstSubclass_ReadFromTheBytes_IsThatOfTheListOfGroups(string name)
        {
            DxfDatabase db = DxfDatabase.Parse(Text(name));
            int read = 0;

            foreach (DxfBlockTableRecord owner in db.BlockTable)
            {
                foreach (DxfEntity entity in owner)
                {
                    foreach (int code in new[] { 2, 10, 70, 8 })
                    {
                        bool known = db.File.TryBaseTextOf(entity.Item, code, out string text);
                        var groups = new DxfDimGroups(entity.Item);

                        if (!known)
                        {
                            continue;
                        }

                        read++;
                        Assert.Equal(groups.Text(code, groups.Base), text);
                    }
                }
            }

            Assert.True(read > 0);
        }

        [Fact]
        public void TheBlockATableIsDrawnBy_ReadFromItsHead_IsTheOneItIsGiven_AndTheSameAfterItsCellsAreSet()
        {
            DxfDatabase db = Metric();
            var table = new DxfTable(new GeoPoint3(0, 0, 0), 20, 6, 9.0, 30.0);
            db.ModelSpace.AppendEntity(table);

            for (int k = 0; k < 5; k++)
            {
                table.SetTextString(3, 2, "x" + k);
            }

            Assert.True(db.File.TryBaseTextOf(table.Item, 2, out string name));
            Assert.StartsWith("*T", name);
            Assert.Equal(table.BlockTableRecord.Name, name);
        }

        [Fact]
        public void TheGroupsOfACellBetweenTwoPlacesOfTheRecord_AreThoseOfTheListOfGroupsBetweenThem()
        {
            DxfDatabase db = Metric();
            var table = new DxfTable(new GeoPoint3(0, 0, 0), 4, 3, 9.0, 30.0);
            db.ModelSpace.AppendEntity(table);
            table.SetTextString(1, 1, "cell é text");
            table.SetAlignment(1, 1, DxfCellAlignment.TopRight);
            table.SetValue(2, 0, 7.25);
            var places = new List<int>();
            IReadOnlyList<DxfTypedValue> own = db.File.OwnGroupsOf(table.Item, 0, places);

            for (int from = 0; from + 8 < own.Count; from += 37)
            {
                int to = from + 8;
                List<KeyValuePair<int, string>> between = db.File.GroupsBetween(
                    table.Item,
                    0,
                    places[2 * from],
                    places[2 * (to - 1) + 1]
                );

                Assert.Equal(to - from, between.Count);

                for (int i = 0; i < between.Count; i++)
                {
                    Assert.Equal(own[from + i].TypeCode, between[i].Key);
                    Assert.Equal(own[from + i].Value, between[i].Value);
                }
            }
        }

        #endregion

        #region Saved without the clock and the dice

        private static byte[] SavedAgain(byte[] file, string version, int pause)
        {
            using (var first = new MemoryStream())
            using (var second = new MemoryStream())
            {
                DxfDatabase.Open(new MemoryStream(file)).Save(first, version);

                if (pause > 0)
                {
                    Thread.Sleep(pause);
                }

                DxfDatabase.Open(new MemoryStream(file)).Save(second, version);
                Assert.Equal(first.ToArray(), second.ToArray());
                return second.ToArray();
            }
        }

        [Theory]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void ABodyAndARegionOfR2018_SavedToR2013Twice_ASecondAndAHalfApart_AreTheSameBytes(string version)
        {
            byte[] saved = SavedAgain(DwgAnswerKey.Key("acis_AC1032"), version, 1500);

            Assert.True(saved.Length > 1000);
        }

        [Fact]
        public void ABodyAndARegionOfR2010_SavedToR2013Twice_ASecondAndAHalfApart_AreTheSameBytes()
        {
            byte[] older = DxfSpeed11Scenarios.Saved(
                DxfDatabase.Open(new MemoryStream(DwgAnswerKey.Key("acis_AC1032"))),
                "AC1024"
            );

            SavedAgain(older, "AC1027", 1500);
        }

        [Fact]
        public void ABodyAndARegionOfR2000_SavedToR2013Twice_ASecondAndAHalfApart_AreTheSameBytes()
        {
            byte[] older = DxfSpeed11Scenarios.Saved(
                DxfDatabase.Open(new MemoryStream(DwgAnswerKey.Key("solids_AC1032"))),
                "AC1015"
            );

            SavedAgain(older, "AC1027", 1500);
        }

        [Fact]
        public void TwoBodiesOfOneDrawing_SavedToR2013FromSat_GetTwoIdentities()
        {
            byte[] older = DxfSpeed11Scenarios.Saved(
                DxfDatabase.Open(new MemoryStream(DwgAnswerKey.Key("acis_AC1032"))),
                "AC1015"
            );
            string text = Encoding.UTF8.GetString(
                DxfSpeed11Scenarios.Saved(DxfDatabase.Open(new MemoryStream(older)), "AC1027")
            );
            var guids = new List<string>();
            string[] lines = text.Replace("\r\n", "\n").Split('\n');

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                if (lines[i].Trim() == "2" && lines[i + 1].StartsWith("{", StringComparison.Ordinal))
                {
                    guids.Add(lines[i + 1]);
                }
            }

            Assert.True(guids.Count >= 2);
            Assert.Equal(guids.Count, guids.Distinct().Count());
        }

        #endregion
    }
}
