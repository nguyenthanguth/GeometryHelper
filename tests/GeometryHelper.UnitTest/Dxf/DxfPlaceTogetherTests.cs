using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Entities put into blocks added in code together: the records go into the list those blocks share in one pass, and the
    /// drawing reads and saves as with each put in by itself.
    /// </summary>
    public class DxfPlaceTogetherTests
    {
        private static byte[] Saved(DxfDatabase db)
        {
            var stream = new MemoryStream();
            db.Save(stream);
            return stream.ToArray();
        }

        private static DxfLine Line(int i, int k) => new DxfLine(new GeoPoint3(k, i, 0), new GeoPoint3(k + 1, i, 0));

        private static List<DxfBlockTableRecord> Blocks(DxfDatabase db, int count)
        {
            var blocks = new List<DxfBlockTableRecord>();

            for (int i = 0; i < count; i++)
            {
                var block = new DxfBlockTableRecord { Name = "P" + i };
                db.BlockTable.Add(block);

                for (int k = 0; k < 3; k++)
                {
                    block.AppendEntity(Line(i, k));
                }

                db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(i, 0, 0), block));
                blocks.Add(block);
            }

            return blocks;
        }

        // Every block's entities erased and given again, twice round, with a block read, one erased from and a save between.
        private static byte[] Redrawn(bool together, List<byte[]> between)
        {
            var db = new DxfDatabase("AC1032");
            List<DxfBlockTableRecord> blocks = Blocks(db, 20);

            using (together ? db.PlaceTogether() : null)
            {
                for (int round = 1; round < 3; round++)
                {
                    for (int i = 0; i < blocks.Count; i++)
                    {
                        foreach (DxfEntity entity in blocks[i].ToList())
                        {
                            entity.Erase();
                        }

                        for (int k = 0; k < 4; k++)
                        {
                            blocks[i].AppendEntity(Line(round, 10 * i + k));
                        }

                        if (i == 7)
                        {
                            // One appended just now is erased, and the drawing saved in the middle.
                            blocks[i].ToList().Last().Erase();
                            blocks[3].AppendEntity(Line(round, 99));
                            between.Add(Saved(db));
                        }
                    }

                    db.ModelSpace.OfType<DxfBlockReference>().First(r => r.Name == blocks[round].Name).Erase();
                    blocks[round].Erase();
                    blocks.RemoveAt(round);
                    db.ModelSpace.AppendEntity(Line(round, 500));
                }
            }

            blocks[0].AppendEntity(Line(9, 9));
            return Saved(db);
        }

        [Fact]
        public void EntitiesPutInTogether_AreSavedByteForByteAsOneByOne()
        {
            var alone = new List<byte[]>();
            var held = new List<byte[]>();

            byte[] one = Redrawn(false, alone);
            byte[] all = Redrawn(true, held);

            // The header's times differ between two drawings made one after the other.
            Assert.Equal(Records(one), Records(all));
            Assert.Equal(alone.Count, held.Count);

            for (int i = 0; i < alone.Count; i++)
            {
                Assert.Equal(Records(alone[i]), Records(held[i]));
            }
        }

        private static string Records(byte[] file)
        {
            string text = System.Text.Encoding.UTF8.GetString(file);
            return text.Substring(text.IndexOf("CLASSES", StringComparison.Ordinal));
        }

        [Fact]
        public void ManyEntitiesPutIntoTheFirstOfManyBlocks_AreNotEachMovedPastTheRest()
        {
            var db = new DxfDatabase("AC1032");
            List<DxfBlockTableRecord> blocks = Blocks(db, 2000);
            var watch = Stopwatch.StartNew();

            using (db.PlaceTogether())
            {
                for (int i = 0; i < 60000; i++)
                {
                    blocks[i % 10].AppendEntity(Line(i, 0));
                }
            }

            // Under 2 s as measured; one by one each moves 10 000 pieces or more.
            Assert.True(watch.Elapsed.TotalSeconds < 8.0, watch.Elapsed.ToString());
            Assert.Equal(6003, blocks[0].Count);
        }
    }
}
