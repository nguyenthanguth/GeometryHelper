using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Many entities copied together into a block of a drawing (<see cref="DxfDatabase.WblockCloneObjects"/>, which binding and
    /// inserting an external reference copy its model space with): each INSERT among them is walked down the blocks it places
    /// for a round once for the call and not once for each INSERT, and their records go into the list their block's are in
    /// together and not one by one. An xref of 164 layers bound into a drawing of 309 000 objects spent 4.8 s of 7 in the
    /// copy; 80 000 lines copied into a block that stands before one of 160 000 took 5.9 s, and take 0.7 s.
    /// </summary>
    public class DxfWblockCloneManyTests
    {
        private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

        private static DxfBlockTableRecord AddBlock(DxfDatabase db, string name, int lines)
        {
            var block = new DxfBlockTableRecord { Name = name };
            db.BlockTable.Add(block);

            for (int i = 0; i < lines; i++)
            {
                block.AppendEntity(new DxfLine(new GeoPoint3(0, i, 0), new GeoPoint3(10, i + 1, 0)));
            }

            return block;
        }

        /// <summary>A drawing of the blocks FIRST, MIDDLE and LAST, added in code, FIRST holding one line and MIDDLE a circle.</summary>
        private static DxfDatabase Host(int linesInLast)
        {
            var db = new DxfDatabase("AC1027");
            AddBlock(db, "FIRST", 1);
            DxfBlockTableRecord middle = AddBlock(db, "MIDDLE", 0);
            middle.AppendEntity(new DxfCircle(new GeoPoint3(5, 5, 0), new GeoVector3(0, 0, 1), 3));
            AddBlock(db, "LAST", linesInLast);
            return db;
        }

        /// <summary>A drawing of lines, circles and texts in model space, of the layer given, and no block.</summary>
        private static DxfDatabase Plain(int entities)
        {
            var db = new DxfDatabase("AC1027");
            db.LayerTable.Add(new DxfLayerTableRecord { Name = "WALL", ColorIndex = 3 });

            for (int i = 0; i < entities; i++)
            {
                double at = i * 2.5;

                switch (i % 3)
                {
                    case 0:
                        db.ModelSpace.AppendEntity(
                            new DxfLine(new GeoPoint3(at, 0, 0), new GeoPoint3(at + 1, i, 0)) { Layer = "WALL" }
                        );
                        break;
                    case 1:
                        db.ModelSpace.AppendEntity(
                            new DxfCircle(new GeoPoint3(at, 5, 0), new GeoVector3(0, 0, 1), 2 + i % 7)
                        );
                        break;
                    default:
                        db.ModelSpace.AppendEntity(
                            new DxfDBText
                            {
                                Position = new GeoPoint3(at, 9, 0),
                                TextString = "n" + Number(i),
                                Height = 2.5,
                            }
                        );
                        break;
                }
            }

            return db;
        }

        [Fact]
        public void ManyEntitiesCopiedIntoABlockOthersFollow_StandWhereAppendingThemOneByOneWouldPutThem()
        {
            DxfDatabase source = Plain(60);
            DxfDatabase together = Host(5);
            DxfDatabase oneByOne = Host(5);

            together.BlockTable["MIDDLE"].AppendEntity(new DxfLine(new GeoPoint3(1, 1, 0), new GeoPoint3(2, 2, 0)));
            oneByOne.BlockTable["MIDDLE"].AppendEntity(new DxfLine(new GeoPoint3(1, 1, 0), new GeoPoint3(2, 2, 0)));

            IReadOnlyList<DxfEntity> copies = source.WblockCloneObjects(
                source.ModelSpace.ToList(),
                together.BlockTable["MIDDLE"]
            );

            foreach (DxfEntity entity in source.ModelSpace)
            {
                oneByOne.BlockTable["MIDDLE"].AppendEntity(entity.Clone());
            }

            Assert.Equal(60, copies.Count);
            Assert.Equal(oneByOne.ToText(), together.ToText());

            // Read again, each block holds its own: FIRST its line, MIDDLE its circle, its line and the 60, LAST its five.
            DxfDatabase read = DxfDatabase.Parse(together.ToText());
            Assert.Single(read.BlockTable["FIRST"]);
            Assert.Equal(62, read.BlockTable["MIDDLE"].Count());
            Assert.IsType<DxfCircle>(read.BlockTable["MIDDLE"].First());
            Assert.Equal(5, read.BlockTable["LAST"].Count());
            Assert.Equal(
                source.ModelSpace.Select(entity => entity.GetType()),
                read.BlockTable["MIDDLE"].Skip(2).Select(entity => entity.GetType())
            );
        }

        [Fact]
        public void ManyEntitiesCopiedIntoTheLastBlock_AreInItInOrder_AndTheCopyAfterThemStandsAfterThem()
        {
            DxfDatabase source = Plain(30);
            DxfDatabase db = Host(5);
            DxfBlockTableRecord last = db.BlockTable["LAST"];

            source.WblockCloneObjects(source.ModelSpace.ToList(), last);
            last.AppendEntity(new DxfLine(new GeoPoint3(7, 7, 0), new GeoPoint3(8, 8, 0)));

            DxfDatabase read = DxfDatabase.Parse(db.ToText());
            Assert.Equal(36, read.BlockTable["LAST"].Count());
            Assert.Equal(
                source.ModelSpace.Select(entity => entity.GetType()),
                read.BlockTable["LAST"].Skip(5).Take(30).Select(entity => entity.GetType())
            );
            Assert.Equal(new GeoPoint3(7, 7, 0), ((DxfLine)read.BlockTable["LAST"].Last()).StartPoint);
        }

        [Fact]
        public void AnInsertOfABlockThatInsertsTheOwner_IsRefusedAfterOthersOfABlockThatDoesNot_AndNothingIsAdded()
        {
            // OWN holds a line; PLAIN holds a line and inserts none; REACHES holds an INSERT of OWN. The other drawing places
            // PLAIN twice and then REACHES: the walks for PLAIN pass, and the walk for REACHES finds OWN.
            DxfDatabase db = new DxfDatabase("AC1027");
            DxfBlockTableRecord own = AddBlock(db, "OWN", 1);
            AddBlock(db, "PLAIN", 1);
            DxfBlockTableRecord reaches = AddBlock(db, "REACHES", 1);
            reaches.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), own));
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), own));

            DxfDatabase source = new DxfDatabase("AC1027");
            AddBlock(source, "PLAIN", 1);
            AddBlock(source, "REACHES", 1);

            foreach (string name in new[] { "PLAIN", "PLAIN", "REACHES" })
            {
                source.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), source.BlockTable[name]));
            }

            string before = db.ToText();

            ArgumentException refused = Assert.Throws<ArgumentException>(() =>
                source.WblockCloneObjects(source.ModelSpace.ToList(), own)
            );

            Assert.Contains("insert itself", refused.Message, StringComparison.Ordinal);
            Assert.Equal(before, db.ToText());
            Assert.Single(own);

            // The same without the INSERT of REACHES is copied whole, and a copy made after the refusal walks afresh.
            DxfDatabase third = new DxfDatabase("AC1027");
            AddBlock(third, "PLAIN", 1);
            third.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), third.BlockTable["PLAIN"]));
            third.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(1, 0, 0), third.BlockTable["PLAIN"]));
            third.WblockCloneObjects(third.ModelSpace.ToList(), own);

            Assert.Equal(3, own.Count());
        }

        [Fact]
        public void AnInsertOfABlockThatReachesTheOwnerThroughAnotherBlock_IsRefusedAfterAnInsertOfThatOtherOne()
        {
            // MID inserts nothing; DEEP inserts MID and OWN. Placing MID, found to insert nothing of OWN, does not let DEEP
            // through.
            DxfDatabase db = new DxfDatabase("AC1027");
            DxfBlockTableRecord own = AddBlock(db, "OWN", 1);
            DxfBlockTableRecord mid = AddBlock(db, "MID", 1);
            DxfBlockTableRecord deep = AddBlock(db, "DEEP", 1);
            deep.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), mid));
            deep.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), own));
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), own));

            DxfDatabase source = new DxfDatabase("AC1027");
            AddBlock(source, "MID", 1);
            AddBlock(source, "DEEP", 1);

            foreach (string name in new[] { "MID", "DEEP" })
            {
                source.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), source.BlockTable[name]));
            }

            string before = db.ToText();

            Assert.Throws<ArgumentException>(() => source.WblockCloneObjects(source.ModelSpace.ToList(), own));
            Assert.Equal(before, db.ToText());
        }

        [Fact]
        [Trait("Category", "Timing")]
        public void ThreeThousandInsertsOfABlockOfThirtyThousandLinesCopiedTogether_WalkTheBlockOnce()
        {
            var db = new DxfDatabase("AC1027");
            DxfBlockTableRecord own = AddBlock(db, "OWN", 1);
            DxfBlockTableRecord big = AddBlock(db, "BIG", 30000);
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), own));

            var source = new DxfDatabase("AC1027");
            DxfBlockTableRecord sourceBig = AddBlock(source, "BIG", 1);

            for (int i = 0; i < 3000; i++)
            {
                source.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(i * 10, 0, 0), sourceBig));
            }

            var watch = Stopwatch.StartNew();
            source.WblockCloneObjects(source.ModelSpace.ToList(), own);
            watch.Stop();

            Assert.Equal(3001, own.Count());
            Assert.Equal(30000, big.Count());
            Assert.True(
                watch.Elapsed.TotalSeconds < 1,
                "The copy took " + watch.Elapsed.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture) + " s."
            );
        }

        [Fact]
        [Trait("Category", "Timing")]
        public void EightyThousandLinesCopiedIntoABlockBeforeOneOfOneHundredAndSixtyThousandLines_AreCopiedInUnderTwoSeconds()
        {
            var source = new DxfDatabase("AC1027");

            for (int i = 0; i < 80000; i++)
            {
                source.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(i, 0, 0), new GeoPoint3(i, 5, 0)));
            }

            DxfDatabase db = Host(160000);

            var watch = Stopwatch.StartNew();
            source.WblockCloneObjects(source.ModelSpace.ToList(), db.BlockTable["FIRST"]);
            watch.Stop();

            Assert.Equal(80001, db.BlockTable["FIRST"].Count());
            Assert.Equal(160000, db.BlockTable["LAST"].Count());
            Assert.True(
                watch.Elapsed.TotalSeconds < 2,
                "The copy took " + watch.Elapsed.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture) + " s."
            );
        }
    }
}
