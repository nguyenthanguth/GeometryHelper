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
    /// Erasing many layers at once, as <see cref="DxfLayerTable.Erase(IEnumerable{DxfLayerTableRecord})"/> does: the same layers
    /// are left and refused as erasing them one by one, in a file written the same, but the drawing is walked once for the
    /// layers its lines are on and once for the objects that point at them, not twice for each layer (300 layers in a drawing
    /// of 200 000 lines took 44 s one by one, and take 0.19 s together).
    /// </summary>
    public class DxfLayerEraseManyTests
    {
        private static readonly string[] Drawings =
        {
            DxfFileEzdxfDrawings.R12,
            DxfFileEzdxfDrawings.R2000,
            DxfFileEzdxfDrawings.R2018,
        };

        private static List<DxfLayerTableRecord> Spares(DxfDatabase db, int count)
        {
            var spares = new List<DxfLayerTableRecord>();

            for (int i = 0; i < count; i++)
            {
                var spare = new DxfLayerTableRecord { Name = "GH_Spare" + i.ToString(CultureInfo.InvariantCulture) };
                db.LayerTable.Add(spare);
                spares.Add(spare);
            }

            return spares;
        }

        [Fact]
        public void LayersErasedTogether_LeaveTheFileAsErasedOneByOne_InTheOrderGivenOrNot()
        {
            foreach (string text in Drawings)
            {
                DxfDatabase one = DxfDatabase.Parse(text);
                DxfDatabase together = DxfDatabase.Parse(text);
                DxfDatabase reversed = DxfDatabase.Parse(text);
                List<DxfLayerTableRecord> first = Spares(one, 6);
                List<DxfLayerTableRecord> second = Spares(together, 6);
                List<DxfLayerTableRecord> third = Spares(reversed, 6);

                foreach (DxfLayerTableRecord spare in first.Where((_, i) => i != 2))
                {
                    spare.Erase();
                }

                together.LayerTable.Erase(second.Where((_, i) => i != 2));
                reversed.LayerTable.Erase(third.Where((_, i) => i != 2).Reverse());

                Assert.Equal(one.ToText(), together.ToText());
                Assert.Equal(one.ToText(), reversed.ToText());
                Assert.All(second.Where((_, i) => i != 2), spare => Assert.True(spare.IsErased));
                Assert.False(second[2].IsErased);
                Assert.True(together.LayerTable.Has("GH_Spare2"));
                Assert.False(together.LayerTable.Has("GH_Spare3"));
            }
        }

        [Fact]
        public void LayersErasedTogether_WithOneThatIsRefused_ErasesNoneAndSaysWhich()
        {
            foreach (string text in Drawings)
            {
                DxfDatabase db = DxfDatabase.Parse(text);
                List<DxfLayerTableRecord> spares = Spares(db, 3);
                var drawn = new DxfLayerTableRecord { Name = "GH_Drawn" };
                db.LayerTable.Add(drawn);
                db.ModelSpace.AppendEntity(
                    new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 1, 0)) { Layer = "GH_Drawn" }
                );
                string before = db.ToText();

                InvalidOperationException drawnRefused = Assert.Throws<InvalidOperationException>(() =>
                    db.LayerTable.Erase(new[] { spares[0], drawn, spares[1] })
                );
                Assert.Contains("GH_Drawn", drawnRefused.Message, StringComparison.Ordinal);
                Assert.Throws<InvalidOperationException>(() =>
                    db.LayerTable.Erase(new[] { spares[0], db.LayerTable["0"] })
                );
                Assert.Throws<InvalidOperationException>(() =>
                    db.LayerTable.Erase(new[] { spares[0], db.LayerTable["Defpoints"] })
                );
                Assert.Throws<InvalidOperationException>(() => db.LayerTable.Erase(new[] { spares[0], spares[0] }));
                Assert.Throws<InvalidOperationException>(() =>
                    db.LayerTable.Erase(
                        new[]
                        {
                            spares[0],
                            new DxfLayerTableRecord { Name = "x" },
                        }
                    )
                );
                Assert.Throws<ArgumentException>(() =>
                    db.LayerTable.Erase(new[] { spares[0], new DxfDatabase("AC1027").LayerTable["0"] })
                );
                Assert.Throws<ArgumentNullException>(() => db.LayerTable.Erase(null));
                Assert.Throws<ArgumentNullException>(() => db.LayerTable.Erase(new DxfLayerTableRecord[] { null }));

                Assert.Equal(before, db.ToText());
                Assert.All(spares, spare => Assert.False(spare.IsErased));

                db.LayerTable.Erase(new[] { spares[0], spares[1] });
                Assert.True(spares[0].IsErased);
                Assert.False(spares[2].IsErased);
            }
        }

        [Fact]
        public void ALayerAViewportFreezes_IsRefusedTogetherAsItIsAlone_ByHandleOrInAnR12DrawingByName()
        {
            foreach (
                KeyValuePair<string, string> drawing in new[]
                {
                    new KeyValuePair<string, string>(DxfObjectsEzdxfDrawings.R2000, "40"),
                    new KeyValuePair<string, string>(DxfObjectsEzdxfDrawings.R12, "35"),
                }
            )
            {
                DxfDatabase db = DxfDatabase.Parse(drawing.Key);
                List<DxfLayerTableRecord> spares = Spares(db, 2);
                DxfModel.ByHandle<DxfViewport>(db, drawing.Value).FreezeLayersInViewport(new[] { spares[1] });
                string before = db.ToText();

                Assert.Throws<InvalidOperationException>(() => spares[1].Erase());
                Assert.Throws<InvalidOperationException>(() => db.LayerTable.Erase(spares));
                Assert.Equal(before, db.ToText());

                db.LayerTable.Erase(new[] { spares[0] });
                Assert.True(spares[0].IsErased);
                Assert.True(db.LayerTable.Has("GH_Spare1"));
            }
        }

        [Fact]
        public void LayersUsed_AfterOthersWereErased_AreStillFoundUsed_AndOnesDrawnOnSinceAreNotErased()
        {
            DxfDatabase db = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            List<DxfLayerTableRecord> spares = Spares(db, 4);
            db.ModelSpace.AppendEntity(
                new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 1, 0)) { Layer = "GH_Spare0" }
            );
            Assert.True(spares[0].IsUsed);
            Assert.False(spares[1].IsUsed);

            spares[1].Erase();
            Assert.True(spares[0].IsUsed);
            Assert.False(spares[2].IsUsed);

            db.ModelSpace.AppendEntity(
                new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 1, 0)) { Layer = "GH_Spare2" }
            );
            Assert.True(spares[2].IsUsed);
            Assert.Throws<InvalidOperationException>(() => spares[2].Erase());
            spares[3].Erase();
            Assert.True(spares[2].IsUsed);
            Assert.True(db.LayerTable.Has("GH_Spare2"));
        }

        [Theory]
        [InlineData(300, 2.0)]
        [InlineData(30, 1.0)]
        public void ManyLayersErasedTogether_InADrawingOf200000Lines_TakeUnderTwoSeconds(int count, double seconds)
        {
            var built = new DxfDatabase("AC1027");
            var random = new Random(11);

            for (int i = 0; i < 200000; i++)
            {
                double x = random.NextDouble() * 100000;
                built.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(x, i, 0), new GeoPoint3(x + 50, i + 10, 0)));
            }

            Spares(built, count);
            DxfDatabase db = DxfDatabase.Parse(built.ToText());
            List<DxfLayerTableRecord> spares = Enumerable
                .Range(0, count)
                .Select(i => db.LayerTable["GH_Spare" + i.ToString(CultureInfo.InvariantCulture)])
                .ToList();

            var watch = Stopwatch.StartNew();
            db.LayerTable.Erase(spares);
            watch.Stop();

            Assert.All(spares, spare => Assert.True(spare.IsErased));
            Assert.False(db.LayerTable.Has("GH_Spare0"));
            Assert.True(
                watch.Elapsed.TotalSeconds < seconds,
                count.ToString(CultureInfo.InvariantCulture)
                    + " layers took "
                    + watch.Elapsed.TotalSeconds.ToString(CultureInfo.InvariantCulture)
                    + " s."
            );
        }
    }
}
