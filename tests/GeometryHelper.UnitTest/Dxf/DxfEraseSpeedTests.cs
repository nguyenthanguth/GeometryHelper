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
        private static byte[] Drawing(int count)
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
                    new DxfXrecord { Data = new[] { new DxfTypedValue(1, "B-12"), new DxfTypedValue(40, "12.5") } }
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

        // Twenty lines of 30 000 erased and saved one after another: by walking every record each took as long as the first,
        // twenty times it together; looked up, together they take about as long as one or two.
        [Fact]
        public void ErasingAndSavingOneLineAfterAnother_DoesNotWalkTheDrawingEachTime()
        {
            DxfDatabase db = Opened(Drawing(30000));
            DxfLine[] lines = Lines(db);
            var output = new MemoryStream();

            void Erase(int place)
            {
                lines[place].Erase();
                output.SetLength(0);
                db.Save(output);
            }

            Erase(0);
            var watch = Stopwatch.StartNew();
            db.Save(new MemoryStream());
            double save = watch.Elapsed.TotalMilliseconds;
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
    }
}
