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
    /// The cleaning after an erasure from the second on, which looks what names the erased up in an index of the records as
    /// read in place of walking every record: it writes what the walk of a first cleaning writes, and costs far less.
    /// </summary>
    public class DxfEraseSpeedTests
    {
        private static byte[] Saved(DxfDatabase db)
        {
            var stream = new MemoryStream();
            db.Save(stream);
            return stream.ToArray();
        }

        private static DxfDatabase Opened(byte[] bytes) => DxfDatabase.Open(new MemoryStream(bytes));

        // Lines, each with an extension dictionary holding an XRECORD, and every tenth pair of them in an unnamed group.
        // With a far pointer, the first line names a handle far above the others, as the handles of a drawing worked on in
        // AutoCAD for years lie far above the number of its records.
        private static byte[] Drawing(int count, bool far = false)
        {
            var db = new DxfDatabase("AC1032");
            var lines = new List<DxfLine>();

            for (int i = 0; i < count; i++)
            {
                var line = new DxfLine(new GeoPoint3(0, i, 0), new GeoPoint3(10, i, 0));
                db.ModelSpace.AppendEntity(line);
                line.CreateExtensionDictionary();
                line.ExtensionDictionary.SetAt(
                    "X",
                    new DxfXrecord
                    {
                        Data =
                            far && i == 0
                                ? new[] { new DxfTypedValue(340, "7FFFFFF0") }
                                : new[] { new DxfTypedValue(1, "B-12"), new DxfTypedValue(40, "12.5") },
                    }
                );
                lines.Add(line);
            }

            for (int i = 0; i + 1 < count; i += 10)
            {
                var group = new DxfGroup();
                db.GroupDictionary.SetAt("*", group);
                group.Append(new DxfEntity[] { lines[i], lines[i + 1] });
            }

            return Saved(db);
        }

        private static DxfLine[] Lines(DxfDatabase db) => db.ModelSpace.ToList().OfType<DxfLine>().ToArray();

        // Erases the lines at the places given of the drawing as it stands, and gives what is saved after.
        private static byte[] Erase(DxfDatabase db, params int[] places)
        {
            DxfLine[] lines = Lines(db);

            foreach (int place in places)
            {
                lines[place].Erase();
            }

            return Saved(db);
        }

        // The same bytes as a drawing opened from the state before, whose first cleaning walks every record: after the
        // records as read, after records written since, and after OOPS.
        [Fact]
        public void ALaterCleaning_WritesWhatTheWalkOfAFirstOneWrites()
        {
            DxfDatabase kept = Opened(Drawing(200));
            byte[] state = Erase(kept, 0);

            foreach (int[] places in new[] { new[] { 0 }, new[] { 8, 9 }, new[] { 50 }, new[] { 108, 109 } })
            {
                byte[] walked = Erase(Opened(state), places);
                state = Erase(kept, places);
                Assert.Equal(walked, state);
            }

            // A group made since the file was read, one of its members erased.
            var group = new DxfGroup();
            kept.GroupDictionary.SetAt("LATE", group);
            group.Append(new DxfEntity[] { Lines(kept)[3], Lines(kept)[4] });
            state = Saved(kept);
            byte[] after = Erase(Opened(state), 3);
            Assert.Equal(after, Erase(kept, 3));

            DxfLine taken = Lines(kept)[4];
            taken.Erase();
            state = Saved(kept);
            taken.Item.File.Unerase(new[] { taken.Item });
            state = Saved(kept);
            after = Erase(Opened(state), 4);
            Assert.Equal(after, Erase(kept, 4));
        }

        // A damaged file may give an entity the greatest handle there is; a later cleaning looks it up like any other.
        [Fact]
        public void ALaterCleaning_TakesTheGreatestHandleThereIs()
        {
            var made = new DxfDatabase("AC1032");

            for (int i = 0; i < 40; i++)
            {
                made.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, i, 0), new GeoPoint3(10, i, 0)));
            }

            string handle = made.ModelSpace.ToList()[5].Handle;
            string text = System.Text.Encoding.UTF8.GetString(Saved(made)).Replace("\r\n", "\n");
            string damaged = text.Replace("\n  5\n" + handle + "\n", "\n  5\nFFFFFFFFFFFFFFFF\n");
            Assert.NotEqual(text, damaged);
            DxfDatabase db = Opened(System.Text.Encoding.UTF8.GetBytes(damaged));
            Erase(db, 0);

            byte[] state = Erase(db, 4);

            Assert.Equal(38, Lines(Opened(state)).Length);
        }

        // Twenty lines of 30 000 erased and saved one after another: by walking every record each took as long as the first,
        // twenty times it together; looked up, together they take about as long as one or two.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ErasingAndSavingOneLineAfterAnother_DoesNotWalkTheDrawingEachTime(bool far)
        {
            DxfDatabase db = Opened(Drawing(30000, far));
            DxfLine[] lines = Lines(db);
            var output = new MemoryStream();

            void Erase(int place)
            {
                lines[place].Erase();
                output.SetLength(0);
                db.Save(output);
            }

            Erase(0);
            var watch = new Stopwatch();

            // The best of three: the first save run by a process takes twenty times the others, and would let any limit pass.
            double save = double.MaxValue;

            for (int i = 0; i < 3; i++)
            {
                watch.Restart();
                db.Save(new MemoryStream());
                save = System.Math.Min(save, watch.Elapsed.TotalMilliseconds);
            }

            watch.Restart();
            Erase(1);
            double second = watch.Elapsed.TotalMilliseconds;
            watch.Restart();

            for (int i = 2; i < 22; i++)
            {
                Erase(i);
            }

            double twenty = watch.Elapsed.TotalMilliseconds;
            Assert.True(
                twenty < 20 * save + 4 * second + 100,
                $"Twenty erasures took {twenty:F0} ms; the second {second:F0} ms, a save alone {save:F0} ms."
            );
        }

        // A tenth of the lines appended to a drawing made in code, erased: of 100 000 the last 10 000 took 2.7 s, each sought
        // in the list of those appended from its start, where 1 000 of 10 000 took 17 ms.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ErasingWhatWasAppended_DoesNotSeekEachAmongAllOfThem(bool last)
        {
            double Time(int count)
            {
                var db = new DxfDatabase("AC1032");
                var lines = new List<DxfLine>();

                for (int i = 0; i < count; i++)
                {
                    var line = new DxfLine(new GeoPoint3(0, i, 0), new GeoPoint3(10, i, 0));
                    db.ModelSpace.AppendEntity(line);
                    lines.Add(line);
                }

                var watch = Stopwatch.StartNew();

                for (int i = 0; i < count / 10; i++)
                {
                    lines[last ? count - 1 - i : i].Erase();
                }

                return watch.Elapsed.TotalMilliseconds;
            }

            Time(1000);
            double small = System.Math.Min(Time(10000), Time(10000));
            double large = Time(100000);
            Assert.True(large < 30 * small + 250, $"10 000 erasures took {large:F0} ms, 1 000 took {small:F0} ms.");
        }

        // The blocks of the dimensions set before go when an INSERT is set again; finding that nothing else names them walked
        // the whole drawing for each: 1 000 INSERTs set again took 30 s, set first 0.4 s.
        [Fact]
        public void SettingDynamicBlocksWithDimensionsAgain_DoesNotWalkTheDrawingForEach()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "W" };
            db.BlockTable.Add(block);
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(900, 0, 0));
            block.AppendEntity(line);
            var picture = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(picture);
            picture.AppendEntity(new DxfLine(new GeoPoint3(0, 20, 0), new GeoPoint3(900, 20, 0)));
            block.AppendEntity(
                new DxfRotatedDimension(
                    0.0,
                    new GeoPoint3(0, 0, 0),
                    new GeoPoint3(900, 0, 0),
                    new GeoPoint3(900, 20, 0),
                    string.Empty,
                    null
                )
                {
                    DimBlock = picture,
                }
            );
            DxfBlockLinearParameter width = block.AddLinearParameter(
                "Width",
                "",
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(900, 0, 0),
                -90,
                null
            );
            block.AddStretchAction(width, new GeoPoint2(850, -10), new GeoPoint2(950, 60), new DxfEntity[] { line });

            for (int i = 0; i < 600; i++)
            {
                db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(i * 2000, 0, 0), block));
            }

            List<DxfBlockReference> inserts = db.ModelSpace.OfType<DxfBlockReference>().ToList();

            double Set(double to)
            {
                var watch = Stopwatch.StartNew();

                foreach (DxfBlockReference insert in inserts)
                {
                    insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "Width").Value = to;
                }

                return watch.Elapsed.TotalMilliseconds;
            }

            double first = Set(1000);
            double again = Set(1100);

            Assert.True(again < 4 * first + 500, $"600 INSERTs set in {first:F0} ms, set again in {again:F0} ms.");
            Assert.Equal(
                601,
                db.BlockTable.Count(b => b.Name.StartsWith("*D", System.StringComparison.OrdinalIgnoreCase))
            );
        }

        // What is saved after erasing in every order, more added between, is what is saved by a drawing that never held the
        // erased; lines put back stand where they stood.
        [Fact]
        public void ErasingWhatWasAppended_LeavesTheOthersAsTheyStood()
        {
            var db = new DxfDatabase("AC1032");
            var lines = new List<DxfLine>();

            void Append(int count)
            {
                for (int i = 0; i < count; i++)
                {
                    var line = new DxfLine(new GeoPoint3(0, lines.Count, 0), new GeoPoint3(10, lines.Count, 0));
                    db.ModelSpace.AppendEntity(line);
                    lines.Add(line);
                }
            }

            double[] Places() => Lines(Opened(Saved(db))).Select(line => line.StartPoint.Y).ToArray();

            var left = new List<double>();
            Append(100);

            for (int i = 0; i < 100; i += 2)
            {
                lines[i].Erase();
            }

            Append(10);

            for (int i = 99; i >= 61; i -= 2)
            {
                lines[i].Erase();
            }

            left.AddRange(Enumerable.Range(0, 30).Select(i => 2.0 * i + 1));
            left.AddRange(Enumerable.Range(100, 10).Select(i => (double)i));
            Assert.Equal(left, Places());

            lines[61].Item.File.Unerase(new[] { lines[61].Item });
            lines[105].Erase();
            lines[105].Item.File.Unerase(new[] { lines[105].Item });
            left.Insert(30, 61);
            Assert.Equal(left, Places().OrderBy(y => y));
        }
    }
}
