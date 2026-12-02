using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfLines;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The placing of the INSERTs of a drawing kept from one edit of an entity to the next. Its blocks were read again for
    /// every edit that came before a saving, so that moving one INSERT of a drawing of 1 500 blocks of 60 lines took 0.27 s
    /// to save where moving a LINE took 0.004 s, and a drawing of 50 000 blocks took 5 s; now they are read again only when
    /// a record of the BLOCKS section was written, and the layers alone, which an edit of an entity can change, are read
    /// each time.
    /// </summary>
    public class DxfPlacerKeptTests
    {
        private static DxfDatabase Big(int blocks, int lines)
        {
            DxfDatabase db = DxfDatabase.Parse(new DxfWriter().ToString());

            for (int b = 0; b < blocks; b++)
            {
                var block = new DxfBlockTableRecord { Name = "B" + b };
                db.BlockTable.Add(block);

                for (int i = 0; i < lines; i++)
                {
                    block.AppendEntity(new DxfLine(new GeoPoint3(b, i, 0), new GeoPoint3(b + 10, i + 5, 0)));
                }
            }

            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), db.BlockTable["B0"]));
            db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(5, 5, 0)));

            // Read back from its text, as a drawing opened is: the blocks are records of the file, not objects made in code.
            return DxfDatabase.Parse(db.ToText());
        }

        private static byte[] Saved(DxfDatabase db)
        {
            using (var stream = new MemoryStream())
            {
                db.Save(stream);
                return stream.ToArray();
            }
        }

        private static long Milliseconds(Action work)
        {
            var watch = Stopwatch.StartNew();
            work();
            return watch.ElapsedMilliseconds;
        }

        [Theory]
        [InlineData("moved")]
        [InlineData("recoloured")]
        [InlineData("put on another layer")]
        [InlineData("handed over to a new one")]
        public void AnInsertEditedAndSaved_ReadsTheBlocksOnlyForTheFirstSaving(string edit)
        {
            // A rebuilt placing costs 0.2 s here, an INSERT edited and the drawing saved with it well under 0.02 s once the
            // blocks are kept; a line moved is the measure of what an edit and a saving cost on their own.
            DxfDatabase db = Big(1500, 60);
            Saved(db);
            DxfBlockReference insert = db.ModelSpace.OfType<DxfBlockReference>().Single();
            DxfLine line = db.ModelSpace.OfType<DxfLine>().Single();
            var edits = new List<long>();
            var plain = new List<long>();

            for (int i = 1; i <= 5; i++)
            {
                edits.Add(
                    Milliseconds(() =>
                    {
                        switch (edit)
                        {
                            case "moved":
                                insert.Position = new GeoPoint3(i, 0, 0);
                                break;
                            case "recoloured":
                                insert.ColorIndex = i;
                                break;
                            case "put on another layer":
                                insert.Layer = "L" + i;
                                break;
                            default:
                                var next = new DxfBlockReference(new GeoPoint3(i, 0, 0), db.BlockTable["B0"]);
                                insert.HandOverTo(next, false, false);
                                insert = next;
                                break;
                        }

                        Saved(db);
                    })
                );
                plain.Add(
                    Milliseconds(() =>
                    {
                        line.StartPoint = new GeoPoint3(i, 0, 0);
                        Saved(db);
                    })
                );
            }

            // The first edit reads the blocks, as it must; those after it do not.
            long later = edits.Skip(1).Min();
            long plainest = Math.Max(plain.Min(), 5);
            Assert.True(
                later < edits[0] / 4 + 5 * plainest,
                edit + ": " + string.Join(" ", edits) + " ms, a line moved " + string.Join(" ", plain) + " ms"
            );
        }

        [Fact]
        public void AnEntityOfTheDrawingGivenTheLayerInAnotherCase_IsSpelledThatWayWhereAnInsertPlacesTheBlock()
        {
            // The reader spells a layer as the first entity of the drawing that is on it does, the layer table having none.
            string blocks =
                G(0, "SECTION", 2, "BLOCKS", 0, "BLOCK", 8, "0", 2, "B", 70, 0, 10, 0, 20, 0, 30, 0, 3, "B")
                + G(0, "LINE", 5, "B1", 8, "STEEL", 10, 0, 20, 0, 11, 5, 21, 5)
                + G(0, "ENDBLK", 8, "0", 0, "ENDSEC");
            DxfFile file = DxfFile.Parse(
                File(
                    "AC1015",
                    4,
                    blocks,
                    G(0, "CIRCLE", 5, "A1", 8, "Steel", 10, 0, 20, 0, 40, 3)
                        + G(0, "INSERT", 5, "A2", 8, "Notes", 2, "B", 10, 100, 20, 0, 30, 0)
                )
            );
            var insert = (DxfInsert)file.ModelSpace.Last().Shape;

            Assert.Equal("Steel", Assert.Single(insert.GetPlacedEntities()).Layer);

            file.ModelSpace[0].Layer = "STEEL";

            // As the file read again from its own text spells it.
            var read = (DxfInsert)DxfFile.Parse(file.ToText()).ModelSpace.Last().Shape;
            var now = (DxfInsert)file.ModelSpace.Last().Shape;
            Assert.Equal("STEEL", Assert.Single(read.GetPlacedEntities()).Layer);
            Assert.Equal("STEEL", Assert.Single(now.GetPlacedEntities()).Layer);
        }

        [Fact]
        public void AnEntityAddedToABlock_IsPlacedByTheInsertsOfIt_AfterTheBlocksWereKept()
        {
            DxfDatabase db = Big(3, 2);
            DxfBlockReference insert = db.ModelSpace.OfType<DxfBlockReference>().Single();
            Saved(db);
            insert.Position = new GeoPoint3(50, 0, 0);
            Saved(db);

            // A change of the entities of the drawing kept the blocks; this one writes a record of the BLOCKS section.
            db.BlockTable["B0"].AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(0, 300, 0)));
            Saved(db);
            Assert.Equal(6.0, db.Extmax.Y, 3);

            // The INSERT written again places the block as it is now: its two lines reach y 6, the line added y 300.
            insert.Position = new GeoPoint3(60, 0, 0);
            Saved(db);

            Assert.Equal(300.0, db.Extmax.Y, 3);
            Assert.Equal(db.Extmax, DxfDatabase.Parse(db.ToText()).Extmax);
        }

        [Fact]
        public void AnInsertMovedOnceAndAgain_GrowsTheExtentsByWhereItIs_AsTheDrawingReadAgainHasThem()
        {
            DxfDatabase db = DxfDatabase.Parse(new DxfWriter().ToString());
            var block = new DxfBlockTableRecord { Name = "BAR" };
            db.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 4, 0)));
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), block));
            db = DxfDatabase.Parse(db.ToText());
            DxfBlockReference insert = db.ModelSpace.OfType<DxfBlockReference>().Single();

            // The extents only grow: what the INSERT put at 100 and 250 stays when it is moved to -30.
            double most = 10.0;
            double least = 0.0;

            foreach (double x in new[] { 100.0, 250.0, -30.0 })
            {
                insert.Position = new GeoPoint3(x, 0, 0);
                byte[] bytes = Saved(db);

                // A drawing read from these bytes and saved has the extents they hold, which is what the next reader sees.
                DxfDatabase read = DxfDatabase.Parse(System.Text.Encoding.UTF8.GetString(bytes));
                Assert.Equal(db.Extmin, read.Extmin);
                Assert.Equal(db.Extmax, read.Extmax);
                most = Math.Max(most, x + 10.0);
                least = Math.Min(least, x);
                Assert.Equal(most, db.Extmax.X, 3);
                Assert.Equal(least, db.Extmin.X, 3);
            }
        }
    }
}
