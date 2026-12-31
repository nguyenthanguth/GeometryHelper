using System;
using System.IO;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// What reading a state of the undo list back costs: held by what it allocates, which a busy machine does not change, and
    /// by the answers, which are those of a reading that makes everything.
    /// </summary>
    public class DxfStateReadTests
    {
        private const int Lines = 30000;

        private static byte[] State(DxfDatabase database)
        {
            using (var stream = new MemoryStream())
            {
                database.SaveState(stream);
                return stream.ToArray();
            }
        }

        private static DxfDatabase Read(byte[] state) => DxfDatabase.OpenState(state, state.Length);

        // Lines in a block or in model space, an INSERT of the block, and a layer of its own.
        private static byte[] Drawing(bool inBlock, string text = null)
        {
            var database = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "PARTS" };
            database.BlockTable.Add(block);
            DxfBlockTableRecord home = inBlock ? block : database.ModelSpace;

            for (int i = 0; i < Lines; i++)
            {
                home.AppendEntity(new DxfLine(new GeoPoint3(i, 0, 0), new GeoPoint3(i, 10, 0)));
            }

            database.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), block));
            database.LayerTable.Add(new DxfLayerTableRecord { Name = text ?? "walls" });
            return State(database);
        }

        private static long Allocated(Action action)
        {
            action();
            long before = GC.GetAllocatedBytesForCurrentThread();
            action();
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        [Fact]
        public void TheEntitiesOfABlockAreNotMadeAsTheDrawingIsRead()
        {
            byte[] inBlock = Drawing(true);
            byte[] inModel = Drawing(false);

            long block = Allocated(() => Read(inBlock));
            long model = Allocated(() => Read(inModel));

            // An entity is an object of some 100 bytes and a place in a list: 30 000 of them are 3.6 MB.
            Assert.True(block < model + Lines * 40, block + " for " + model);
        }

        [Fact]
        public void TheEntitiesOfABlockAreThoseOfTheRecords()
        {
            DxfDatabase database = Read(Drawing(true));
            int count = 0;

            foreach (DxfEntity entity in database.BlockTable["PARTS"])
            {
                Assert.Equal("PARTS", entity.BlockName);
                count++;
            }

            Assert.Equal(Lines, count);
        }

        [Fact]
        public void ThreadsThatAskForABlockAtOnce_HaveTheSameEntities()
        {
            byte[] state = Drawing(true);

            for (int round = 0; round < 5; round++)
            {
                DxfDatabase database = Read(state);
                DxfBlockTableRecord block = database.BlockTable["PARTS"];
                var first = new string[8];
                var taken = new DxfEntity[8];
                var threads = new System.Threading.Thread[8];

                for (int i = 0; i < threads.Length; i++)
                {
                    int own = i;
                    threads[i] = new System.Threading.Thread(() =>
                    {
                        foreach (DxfEntity entity in block)
                        {
                            taken[own] = entity;
                            first[own] = entity.Handle;
                            break;
                        }
                    });
                    threads[i].Start();
                }

                foreach (System.Threading.Thread thread in threads)
                {
                    thread.Join();
                }

                for (int i = 1; i < threads.Length; i++)
                {
                    Assert.Equal(first[0], first[i]);
                    Assert.Equal(taken[0], taken[i]);
                }
            }
        }

        [Fact]
        public void ALayerIsFoundByItsHandle_WithoutTheEntitiesBeingIndexed()
        {
            byte[] state = Drawing(true);
            DxfDatabase database = Read(state);
            string handle = database.LayerTable["walls"].Handle;

            long before = GC.GetAllocatedBytesForCurrentThread();
            Assert.True(database.TryGetObject(handle, out DxfDBObject found));
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.Equal("walls", Assert.IsType<DxfLayerTableRecord>(found).Name);
            Assert.True(allocated < Lines * 40, allocated.ToString());
        }

        [Fact]
        public void ALayerFoundByItsHandleAfterAnErasure_DoesNotListTheTablesAgain()
        {
            var made = new DxfDatabase("AC1032");

            for (int i = 0; i < 3000; i++)
            {
                made.LayerTable.Add(new DxfLayerTableRecord { Name = "L" + i });
            }

            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0));
            made.ModelSpace.AppendEntity(line);

            DxfDatabase database = Read(State(made));
            string handle = database.LayerTable["L7"].Handle;
            DxfEntity first = null;

            foreach (DxfEntity entity in database.ModelSpace)
            {
                first = entity;
            }

            Assert.True(database.TryGetObject(handle, out _));
            first.Erase();

            long before = GC.GetAllocatedBytesForCurrentThread();
            Assert.True(database.TryGetObject(handle, out DxfDBObject found));
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.Equal("L7", Assert.IsType<DxfLayerTableRecord>(found).Name);

            // A list of 3 000 layers by their handles is more than 100 000 bytes.
            Assert.True(allocated < 20000, allocated.ToString());
        }

        [Fact]
        public void ALetterBeyondAscii_DoesNotMakeTheWholeDrawingAString()
        {
            byte[] plain = Drawing(false, "walls");
            byte[] lettered = Drawing(false, "wälls");

            long more = Allocated(() => Read(lettered)) - Allocated(() => Read(plain));

            Assert.True(more < plain.Length / 2, more + " more for " + plain.Length);
        }

        [Fact]
        public void TheLinetypeScaleAndTheAnnotativeMarkOfAPlainEntity_AreReadWithNoListOfItsGroups()
        {
            DxfDatabase database = Read(Drawing(false));
            var lines = new System.Collections.Generic.List<DxfEntity>();

            foreach (DxfEntity entity in database.ModelSpace)
            {
                if (entity is DxfLine)
                {
                    lines.Add(entity);
                }
            }

            double scales = 0;
            int marked = 0;
            long scaled = Allocated(() =>
            {
                foreach (DxfEntity line in lines)
                {
                    scales += line.LinetypeScale;
                }
            });
            long annotative = Allocated(() =>
            {
                foreach (DxfEntity line in lines)
                {
                    marked += line.GetXDataForApplication("AcadAnnotative") == null ? 0 : 1;
                }
            });

            Assert.Equal(2.0 * Lines, scales);
            Assert.Equal(0, marked);
            Assert.True(scaled < Lines * 100, scaled.ToString());
            Assert.True(annotative < Lines * 100, annotative.ToString());
        }
    }
}
