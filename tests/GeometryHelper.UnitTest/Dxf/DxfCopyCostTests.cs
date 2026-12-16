using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfLines;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// What copying a thousand dimensions or OLE frames cost inside the library: the name AutoCAD gives each picture of a
    /// dimension (<c>*D1</c>, <c>*D2</c>, ...) found from the last one given, not from <c>*D1</c> each time; the placing of the
    /// INSERTs kept across a block no INSERT names and across an object of the OBJECTS section; and an OLE frame's record of
    /// 900 000 bytes written once for a change of its corners and not at all for a space it is in already.
    /// </summary>
    public class DxfCopyCostTests
    {
        /// <summary>The name the table gave before the number was remembered: the first from 1 up no block has and no INSERT names.</summary>
        private static string Oracle(DxfDatabase db, string prefix)
        {
            HashSet<string> now = null;

            for (int n = 1; ; n++)
            {
                string name = prefix + n;

                if (!db.BlockTable.Has(name) && !db.File.InsertNames(name, ref now))
                {
                    return name;
                }
            }
        }

        private static DxfBlockTableRecord AddedPicture(DxfDatabase db, string prefix)
        {
            string expected = Oracle(db, prefix);
            var block = new DxfBlockTableRecord { Name = prefix };
            db.BlockTable.Add(block);
            Assert.Equal(expected, block.Name);
            return block;
        }

        private static DxfDatabase Drawing()
        {
            var db = new DxfDatabase("AC1032");
            var bolt = new DxfBlockTableRecord { Name = "BOLT" };
            db.BlockTable.Add(bolt);
            bolt.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 5, 0)));
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(100, 0, 0), bolt));
            return Opened(Saved(db));
        }

        [Fact]
        public void AnonymousNames_AddedErasedAndAddedAgain_AreTheOnesTheScanFromOneGave()
        {
            DxfDatabase db = Drawing();
            var added = new List<DxfBlockTableRecord>();

            for (int i = 0; i < 30; i++)
            {
                added.Add(AddedPicture(db, "*D"));
            }

            Assert.Equal("*D30", added[29].Name);

            // A number erased is the first again, the smallest of those erased before the next ones.
            added[2].Erase();
            added[10].Erase();
            added[0].Erase();
            Assert.Equal("*D1", AddedPicture(db, "*D").Name);
            Assert.Equal("*D3", AddedPicture(db, "*D").Name);
            Assert.Equal("*D11", AddedPicture(db, "*D").Name);
            Assert.Equal("*D31", AddedPicture(db, "*D").Name);

            // A letter of another kind is a count of its own.
            Assert.Equal("*U1", AddedPicture(db, "*U").Name);
            Assert.Equal("*U2", AddedPicture(db, "*U").Name);
            Assert.Equal("*D32", AddedPicture(db, "*D").Name);
        }

        private static object Kept(DxfDatabase db) =>
            typeof(DxfFile).GetField("_placerKept", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(db.File);

        private static int Version(DxfDatabase db) =>
            (int)
                typeof(DxfFile)
                    .GetField("_blockVersion", BindingFlags.NonPublic | BindingFlags.Instance)
                    .GetValue(db.File);

        /// <summary>The placed shapes of every INSERT of model space, by their bits, as the picture of the drawing.</summary>
        private static string Picture(DxfDatabase db) =>
            string.Join(
                "|",
                db.File.ModelSpace.Where(i => i.Type == "INSERT")
                    .Select(i =>
                        string.Join(
                            ";",
                            ((DxfInsert)i.Shape)
                                .GetPlacedEntities()
                                .Select(s => s.Type + "," + s.Layer + "," + s.Color + "," + s.Shape)
                        )
                    )
            )
            + Bits(db.Extmax.X)
            + Bits(db.Extmax.Y)
            + Bits(db.Extmin.X)
            + Bits(db.Extmin.Y);

        private static string Fresh(DxfDatabase db) => Picture(Opened(Saved(db)));

        /// <summary>A drawing with its placing made: its INSERT of BOLT placed and the drawing saved.</summary>
        private static DxfDatabase Placed()
        {
            DxfDatabase db = Drawing();
            db.ModelSpace.OfType<DxfBlockReference>().Single().Position = new GeoPoint3(30, 3, 0);
            Saved(db);
            Assert.NotNull(Kept(db));
            return db;
        }

        [Fact]
        public void APictureOfADimensionAddedAndDrawn_LeavesThePlacingAndItsBlocksKept()
        {
            DxfDatabase db = Placed();
            object kept = Kept(db);
            int version = Version(db);

            // What a dimension copied adds: a block of AutoCAD's own name, drawn into, that no INSERT names.
            for (int i = 0; i < 3; i++)
            {
                DxfBlockTableRecord picture = AddedPicture(db, "*D");
                picture.AppendEntity(new DxfLine(new GeoPoint3(0, 20, 0), new GeoPoint3(100 + i, 20, 0)));
                var text = new DxfMText
                {
                    Location = new GeoPoint3(50, 22, 0),
                    TextHeight = 2.5,
                    Contents = "100",
                };
                picture.AppendEntity(text);
                text.Contents = "100." + i;
            }

            Assert.Same(kept, Kept(db));
            Assert.Equal(version, Version(db));

            // The INSERT moved places BOLT as a fresh reading of the drawing places it.
            db.ModelSpace.OfType<DxfBlockReference>().Single().Position = new GeoPoint3(40, 7, 0);
            Assert.Equal(Fresh(db), Picture(db));
        }

        [Fact]
        public void AnObjectAddedOrTakenOut_LeavesThePlacingKept()
        {
            DxfDatabase db = Placed();
            object kept = Kept(db);
            int version = Version(db);
            DxfBlockReference insert = db.ModelSpace.OfType<DxfBlockReference>().Single();

            insert.CreateExtensionDictionary();
            Assert.Same(kept, Kept(db));
            insert.ReleaseExtensionDictionary();
            Assert.Same(kept, Kept(db));
            Assert.Equal(version, Version(db));

            insert.Position = new GeoPoint3(40, 7, 0);
            Assert.Equal(Fresh(db), Picture(db));
        }

        [Fact]
        public void ABlockAnInsertNames_WrittenTo_HasThePlacingRead_AndOneNoInsertNamesIsPlacedAsItIsWhenOneDoes()
        {
            DxfDatabase db = Placed();
            object kept = Kept(db);

            // A block no INSERT names, written to: kept, the placing holding nothing of it. The names the INSERTs give are kept
            // from the first *D asked for, as a dimension copied asks.
            AddedPicture(db, "*D");
            var spare = new DxfBlockTableRecord { Name = "SPARE" };
            db.BlockTable.Add(spare);
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 1, 0));
            spare.AppendEntity(line);
            line.EndPoint = new GeoPoint3(500, 300, 0);
            Assert.Same(kept, Kept(db));

            // The first INSERT of it: placed as the block is now, not as it was when the placing was read.
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(10, 10, 0), spare));
            Assert.Equal(Fresh(db), Picture(db));
            Assert.Equal(510.0, db.Extmax.X, 3);

            // Written to once an INSERT names it: the placing is read again, and places the line as it is.
            object now = Kept(db);
            line.EndPoint = new GeoPoint3(900, 300, 0);
            Assert.NotSame(now, Kept(db));
            db.ModelSpace.OfType<DxfBlockReference>().Last().Position = new GeoPoint3(20, 10, 0);
            Assert.Equal(Fresh(db), Picture(db));
            Assert.Equal(920.0, db.Extmax.X, 3);
        }

        [Fact]
        public void ACopyInNoFilePointedAtABlockWrittenSinceThePlacingWasRead_PlacesItAsItIsNow()
        {
            DxfDatabase db = Placed();
            AddedPicture(db, "*D");
            DxfBlockReference insert = db.ModelSpace.OfType<DxfBlockReference>().Single();
            var spare = new DxfBlockTableRecord { Name = "SPARE" };
            db.BlockTable.Add(spare);
            spare.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(500, 300, 0)));

            // A copy that is not in the drawing yet, its INSERT moved to (30, 3, 0) as the INSERT it was copied from is.
            var copy = (DxfBlockReference)insert.Clone();
            copy.BlockTableRecord = spare;

            Assert.NotEmpty(copy.GetGeometry());
            GeoAabb3 box = copy.GeometricExtents;
            Assert.Equal(30.0, box.Min.X, 9);
            Assert.Equal(3.0, box.Min.Y, 9);
            Assert.Equal(530.0, box.Max.X, 9);
            Assert.Equal(303.0, box.Max.Y, 9);
        }

        [Fact]
        public void ACopyInNoFilePointedAtABlockWrittenToAfterThePlacingWasRead_PlacesItsContentsAsTheyAreNow()
        {
            DxfDatabase db = Placed();
            AddedPicture(db, "*D");
            var spare = new DxfBlockTableRecord { Name = "SPARE" };
            db.BlockTable.Add(spare);
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(5, 5, 0));
            spare.AppendEntity(line);

            // The placing is read with SPARE as it is, by a copy that is placed, and SPARE is written to when no INSERT names it.
            DxfBlockReference insert = db.ModelSpace.OfType<DxfBlockReference>().Single();
            var first = (DxfBlockReference)insert.Clone();
            first.BlockTableRecord = spare;
            Assert.Equal(35.0, first.GeometricExtents.Max.X, 9);
            line.EndPoint = new GeoPoint3(500, 300, 0);

            var copy = (DxfBlockReference)insert.Clone();
            copy.BlockTableRecord = spare;
            Assert.Equal(530.0, copy.GeometricExtents.Max.X, 9);
            Assert.Equal(303.0, copy.GeometricExtents.Max.Y, 9);
        }

        [Fact]
        public void ABlockAnInsertNamesInAnotherCase_WrittenTo_HasThePlacingRead()
        {
            DxfDatabase db = Placed();
            Assert.NotNull(Kept(db));
            DxfBlockTableRecord bolt = db.BlockTable["BOLT"];
            int version = Version(db);

            bolt.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(0, 300, 0)));
            Assert.NotEqual(version, Version(db));

            db.ModelSpace.OfType<DxfBlockReference>().Single().Position = new GeoPoint3(40, 7, 0);
            Assert.Equal(Fresh(db), Picture(db));
            Assert.Equal(307.0, db.Extmax.Y, 3);
        }

        [Fact]
        public void ALayerChanged_IsPlacedAsAFreshReadingPlacesIt()
        {
            DxfDatabase db = Placed();
            var steel = new DxfLayerTableRecord { Name = "STEEL" };
            db.LayerTable.Add(steel);
            DxfLine line = db.BlockTable["BOLT"].OfType<DxfLine>().Single();
            line.Layer = "STEEL";
            steel.Color = DxfColor.FromColorIndex(DxfColorMethod.ByAci, 1);

            db.ModelSpace.OfType<DxfBlockReference>().Single().Position = new GeoPoint3(40, 7, 0);
            Assert.Equal(Fresh(db), Picture(db));
        }

        [Fact]
        public void AThousandPicturesAddedToADrawingOfFiveThousand_AreNamedWithoutReadingEveryNameAgain()
        {
            DxfDatabase db = Drawing();

            for (int i = 0; i < 5000; i++)
            {
                db.BlockTable.Add(new DxfBlockTableRecord { Name = "*D" });
            }

            var watch = System.Diagnostics.Stopwatch.StartNew();

            for (int i = 0; i < 1000; i++)
            {
                db.BlockTable.Add(new DxfBlockTableRecord { Name = "*D" });
            }

            // Every name from *D1 up was tried for each of them: 5 500 000 tries, 0.64 s here and more with the names an INSERT or a
            // dimension gives to read; remembered, 1 000 of them take 16 ms.
            Assert.Equal("*D6000", db.BlockTable.Last().Name);
            Assert.True(watch.ElapsedMilliseconds < 150, watch.ElapsedMilliseconds + " ms for 1 000 pictures added");
        }

        [Fact]
        public void AnonymousNames_AfterABlockIsRenamed_AreTheOnesTheScanFromOneGave()
        {
            DxfDatabase db = Drawing();
            AddedPicture(db, "*D");
            DxfBlockTableRecord second = AddedPicture(db, "*D");
            AddedPicture(db, "*D");

            // A block that is not one of AutoCAD's renamed: no number is given back by that.
            db.BlockTable["BOLT"].Name = "NUT";
            Assert.Equal("*D4", AddedPicture(db, "*D").Name);
            Assert.Equal("NUT", db.BlockTable["NUT"].Name);

            // The picture erased, a number given back is the first again, and the one after it the next of those.
            second.Erase();
            Assert.Equal("*D2", AddedPicture(db, "*D").Name);
            Assert.Equal("*D5", AddedPicture(db, "*D").Name);
        }

        [Fact]
        public void AnonymousNames_OfADrawingOpenedAgain_AreTheOnesTheScanFromOneGave()
        {
            DxfDatabase db = Drawing();
            var added = new List<DxfBlockTableRecord>();

            for (int i = 0; i < 12; i++)
            {
                added.Add(AddedPicture(db, "*D"));
            }

            added[4].Erase();
            added[5].Erase();

            // What an undo does: a drawing opened from the bytes saved before, which knows no number the first one gave.
            DxfDatabase undone = Opened(Saved(db));
            Assert.Equal("*D5", AddedPicture(undone, "*D").Name);
            Assert.Equal("*D6", AddedPicture(undone, "*D").Name);
            Assert.Equal("*D13", AddedPicture(undone, "*D").Name);
        }

        [Fact]
        public void AnonymousNames_OfANumberAnInsertNames_AreTheOnesTheScanFromOneGave()
        {
            // An INSERT of a *D2 the drawing has not: a new *D2 must not be given, which would be the block that INSERT places.
            string blocks =
                G(0, "SECTION", 2, "BLOCKS", 0, "BLOCK", 8, "0", 2, "B", 70, 0, 10, 0, 20, 0, 30, 0, 3, "B")
                + G(0, "LINE", 5, "B1", 8, "0", 10, 0, 20, 0, 11, 5, 21, 5)
                + G(0, "ENDBLK", 8, "0", 0, "ENDSEC");
            DxfDatabase db = DxfDatabase.Parse(
                DxfLines.File(
                    "AC1015",
                    4,
                    blocks,
                    G(0, "INSERT", 5, "A2", 8, "0", 2, "*D2", 10, 100, 20, 0, 30, 0)
                        + G(0, "INSERT", 5, "A3", 8, "0", 2, "*d4", 10, 100, 20, 0, 30, 0)
                )
            );

            Assert.Equal("*D1", AddedPicture(db, "*D").Name);
            Assert.Equal("*D3", AddedPicture(db, "*D").Name);
            Assert.Equal("*D5", AddedPicture(db, "*D").Name);

            // The INSERT erased: the names the INSERTs gave stay taken, as the scan from one has them.
            db.ModelSpace.OfType<DxfBlockReference>().First().Erase();
            Assert.Equal(Oracle(db, "*D"), AddedPicture(db, "*D").Name);
        }

        private static readonly int[] OleOrder = { 100, 70, 3, 10, 20, 30, 11, 21, 31, 71, 72, 73, 90, 310, 1 };

        private static DxfItem OleItem(DxfDatabase db, string handle) =>
            db.File.ModelSpace.First(i => i.Type == "OLE2FRAME" && i.Handle == handle);

        [Theory]
        [InlineData("10=15;20=27;30=0;11=45;21=47;31=0")]
        [InlineData("10=15;20=27")]
        [InlineData("10=10;20=20;30=0")]
        [InlineData("72=0")]
        [InlineData("72=1")]
        [InlineData("10=-0.5;31=3.25;72=0")]
        [InlineData("8=Notes")]
        [InlineData("10=1;10=2")]
        [InlineData("10=1;999=5")]
        [InlineData("71=Ünï;10=1")]
        public void GroupsSetOnceFromOneReading_AreTheBytesOfSettingThemOneAtATime(string values)
        {
            List<KeyValuePair<int, string>> groups = values
                .Split(';')
                .Select(v => new KeyValuePair<int, string>(int.Parse(v.Split('=')[0]), v.Split('=')[1]))
                .ToList();
            DxfDatabase one = DxfDatabase.Parse(DxfOle2FrameDrawings.R2018);
            DxfDatabase each = DxfDatabase.Parse(DxfOle2FrameDrawings.R2018);

            // Twice: the second time every value is as written already, which writes nothing.
            for (int round = 0; round < 2; round++)
            {
                int before = one.File.EditCount;
                one.File.SetValuesOnce(OleItem(one, "D10"), groups, OleOrder, true);
                int writes = one.File.EditCount - before;
                each.File.SetValues(OleItem(each, "D10"), groups, OleOrder, true);

                Assert.Equal(each.ToText(), one.ToText());
                Assert.Equal(each.Extmax, one.Extmax);
                Assert.Equal(each.Extmin, one.Extmin);

                if (round == 1 && groups.Select(g => g.Key).Distinct().Count() == groups.Count)
                {
                    Assert.Equal(0, writes);
                }
            }
        }

        /// <summary>The drawing of the remarks with D10's binary 1 300 000 bytes longer, as the frame of a 900 KB picture is.</summary>
        private static DxfDatabase BigFrame()
        {
            string text = DxfOle2FrameDrawings.R2018;
            int at = text.IndexOf("\n  5\nD10\n", StringComparison.Ordinal);
            int cut = at;

            for (int i = 0; i < 4; i++)
            {
                cut = text.IndexOf("\n310\n", cut + 1, StringComparison.Ordinal);
                cut = text.IndexOf('\n', cut + 5);
            }

            var tail = new System.Text.StringBuilder();
            string line = new string('A', 128);

            for (int i = 0; i < 10000; i++)
            {
                tail.Append("\n310\n").Append(line);
            }

            return DxfDatabase.Parse(text.Substring(0, cut) + tail + text.Substring(cut));
        }

        private static long Allocated(Action work)
        {
            GC.Collect();
            long before = GC.GetAllocatedBytesForCurrentThread();
            work();
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        [Fact]
        public void AFrameMovedWhoseBinaryIs1300000Bytes_ReadsAndWritesItsRecordOnce_NotOncePerGroup()
        {
            DxfOle2Frame warm = ByHandle<DxfOle2Frame>(BigFrame(), "D10");
            warm.TransformBy(GeoTransform3.Translation(new GeoVector3(1, 1, 0)));
            DxfDatabase db = BigFrame();
            DxfOle2Frame frame = ByHandle<DxfOle2Frame>(db, "D10");

            long moved = Allocated(() => frame.TransformBy(GeoTransform3.Translation(new GeoVector3(5, 7, 0))));

            // Two new records of 1.4 MB, the head's lines and the corners, each from the head of the old one; the writing of the corners
            // took the record whole five times, and reading it whole as often again, before: 31 MB allocated.
            Assert.True(moved < 4_000_000, moved + " bytes allocated to move the frame");
            Assert.Equal(15.0, ByHandle<DxfOle2Frame>(Opened(Saved(db)), "D10").Position3d.UpperLeft.X, 9);
        }

        [Fact]
        public void AFrameAppendedToTheSpaceItIsMarkedFor_WritesNothingAndReadsOnlyItsHead()
        {
            DxfDatabase db = BigFrame();
            DxfOle2Frame frame = ByHandle<DxfOle2Frame>(db, "D10");
            frame.Appended(true);
            int writes = db.File.EditCount;

            long again = Allocated(() => frame.Appended(true));

            // Marked for model space already: neither the head nor group 72 changes, and the 14 000 lines are not read.
            Assert.Equal(writes, db.File.EditCount);
            Assert.True(again < 200_000, again + " bytes allocated to see the frame marked");
        }
    }
}
