using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The draw order a drawing keeps of a table written, so that the next move costs what it moves: the order, the bytes saved
    /// and the lineage of the table are those of a drawing that reads and writes its table whole at every move.
    /// </summary>
    public class DxfDrawOrderKeptTests
    {
        private static DxfLine Line(int i) =>
            new DxfLine(new GeoPoint3(i % 300 * 10, i / 300 * 10, 0), new GeoPoint3(i % 300 * 10 + 5, i / 300 * 10, 0));

        private static DxfEntity Appended(DxfDatabase db, DxfEntity entity)
        {
            db.ModelSpace.AppendEntity(entity);
            return entity;
        }

        private static byte[] State(DxfDatabase db)
        {
            var stream = new MemoryStream();
            db.SaveState(stream);
            return stream.ToArray();
        }

        [Fact]
        public void OneEntityPutOverAnother_AmongAHundredThousand_TakesMilliseconds()
        {
            var db = new DxfDatabase("AC1032");
            var lines = new List<DxfLine>();

            for (int i = 0; i < 100000; i++)
            {
                lines.Add(Line(i));
                db.ModelSpace.AppendEntity(lines[i]);
            }

            DxfDrawOrderTable table = db.ModelSpace.CreateDrawOrderTable();
            table.MoveToBottom(new[] { lines[7] });
            var times = new List<double>();

            for (int k = 0; k < 7; k++)
            {
                DxfLine piece = Line(100000 + k);
                db.ModelSpace.AppendEntity(piece);
                var watch = Stopwatch.StartNew();
                table.MoveAbove(new[] { piece }, lines[50000]);
                times.Add(watch.Elapsed.TotalMilliseconds);
                State(db);
            }

            times.Sort();

            // Read and written whole, each move took 120 ms on .NET 10 and 220 ms on .NET Framework; kept, 2 ms.
            Assert.True(times[3] < 20, "A move took " + times[3] + " ms.");
            IReadOnlyList<DxfEntity> order = table.GetFullDrawOrder();
            Assert.Equal(lines[50000].Handle, order[50000].Handle);
        }

        // A drawing opened is read to be drawn: the first move after it costs what the next ones do.
        [Fact]
        public void TheFirstMoveOfAnOpenedDrawingAmongAHundredThousand_TakesMilliseconds()
        {
            var made = new DxfDatabase("AC1032");
            var lines = new List<DxfLine>();

            for (int i = 0; i < 100000; i++)
            {
                lines.Add(Line(i));
                made.ModelSpace.AppendEntity(lines[i]);
            }

            made.ModelSpace.CreateDrawOrderTable().MoveToBottom(new[] { lines[99999] });
            var db = DxfDatabase.Parse(made.ToText());
            DxfDrawOrderTable table = db.ModelSpace.DrawOrderTable;
            IReadOnlyList<DxfEntity> order = table.GetFullDrawOrder();
            var watch = Stopwatch.StartNew();

            table.MoveAbove(new[] { order[0] }, order[50000]);

            // Read and written whole it took 130 ms on .NET 10 and 200 ms on .NET Framework; kept from the read, 8 ms.
            Assert.True(
                watch.Elapsed.TotalMilliseconds < 60,
                "The move took " + watch.Elapsed.TotalMilliseconds + " ms."
            );
            Assert.Equal(order[0].Handle, table.GetFullDrawOrder()[50000].Handle);
            Assert.Equal(
                DxfDatabase.Parse(db.ToText()).ModelSpace.DrawOrderTable.GetFullDrawOrder().Select(e => e.Handle),
                table.GetFullDrawOrder().Select(e => e.Handle)
            );
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        public void RandomMovesErasuresAndSaves_WriteWhatATableReadWholeAtEveryMoveWrites(int family)
        {
            for (int seed = family * 40; seed < (family + 1) * 40; seed++)
            {
                List<string> kept = Run(seed, false);
                List<string> whole = Run(seed, true);

                for (int i = 0; i < whole.Count; i++)
                {
                    Assert.True(
                        kept[i] == whole[i],
                        "Seed " + seed + ", step " + i + ": " + kept[i] + " for " + whole[i]
                    );
                }
            }
        }

        // What a drawing says at each step of a sequence: what was done, the order, whether the table's lineage went on, and now
        // and then the bytes of a state. Whole, the orders kept are forgotten before each step.
        private static List<string> Run(int seed, bool whole)
        {
            var random = new Random(seed);
            var db = new DxfDatabase(seed % 2 == 0 ? "AC1032" : "AC1015");
            var said = new List<string>();
            var erased = new List<DxfEntity>();
            object lineage = null;
            int made = 0;

            for (int i = 1 + random.Next(30); i > 0; i--)
            {
                db.ModelSpace.AppendEntity(Line(made++));
            }

            db.ModelSpace.CreateDrawOrderTable();

            for (int step = 0; step < 60; step++)
            {
                if (whole)
                {
                    db.File.ForgetDrawOrders();
                }

                DxfDrawOrderTable table = db.ModelSpace.DrawOrderTable;
                List<DxfEntity> all = db.ModelSpace.ToList();
                int op = random.Next(16);
                string what = op.ToString();
                DxfEntity Any() => all.Count == 0 ? null : all[random.Next(all.Count)];
                DxfEntity[] Some(DxfEntity but) =>
                    Enumerable
                        .Range(0, random.Next(8) == 0 ? random.Next(all.Count + 1) : 1 + random.Next(3))
                        .Select(_ => Any())
                        .Where(e => e != null && e != but)
                        .ToArray();

                if (op < 2)
                {
                    db.ModelSpace.AppendEntity(Line(made++));
                }
                else if (op == 2 && all.Count > 0)
                {
                    DxfEntity gone = Any();
                    gone.Erase();
                    erased.Add(gone);
                }
                else if (op == 3)
                {
                    table.MoveToTop(Some(null));
                }
                else if (op == 4)
                {
                    table.MoveToBottom(Some(null));
                }
                else if (op <= 7 && all.Count > 0)
                {
                    DxfEntity target = Any();
                    table.MoveAbove(Some(target), target);
                }
                else if (op <= 9 && all.Count > 0)
                {
                    DxfEntity target = Any();
                    table.MoveBelow(Some(target), target);
                }
                else if (op == 10)
                {
                    what += " " + Convert.ToBase64String(State(db));
                }
                else if (op == 11)
                {
                    what += " " + db.ToText();
                }
                else if (op == 12 && erased.Count > 0 && erased[erased.Count - 1].IsErased)
                {
                    db.UneraseObjects(new[] { erased[erased.Count - 1] });
                    erased.RemoveAt(erased.Count - 1);
                }
                else if (op == 13 && all.Count > 0 && Any() is DxfLine line)
                {
                    line.HandOverTo(Line(made++), true, true);
                }
                else if (op == 14 && all.Count > 1)
                {
                    // Erased and moved at once, with no save between: the table still lists what was erased.
                    DxfEntity gone = Any();
                    gone.Erase();
                    erased.Add(gone);
                    List<DxfEntity> left = db.ModelSpace.ToList();
                    table.MoveToTop(new[] { left[left.Count - 1] });
                }

                table = db.ModelSpace.DrawOrderTable;
                object now = table.Item.File.OrderLineageOf(table.Item);
                said.Add(
                    what
                        + (ReferenceEquals(now, lineage) ? " same " : " new ")
                        + string.Join(",", table.GetFullDrawOrder().Select(e => e.Handle))
                );
                lineage = now;
            }

            said.Add(db.ToText());
            return said;
        }

        // The app draws, plots and saves copies from other threads while the drawing is left as it is: the first read after a
        // change brings the kept order up to the block, which two readers must not do at once.
        [Fact]
        public void TheOrderReadByEightThreadsAtOnce_IsTheOrderEachOfThemWouldReadAlone()
        {
            var db = new DxfDatabase("AC1032");
            var expected = new List<DxfEntity>();

            for (int i = 0; i < 20000; i++)
            {
                expected.Add(Appended(db, Line(i)));
            }

            DxfDrawOrderTable table = db.ModelSpace.CreateDrawOrderTable();
            table.MoveToBottom(new[] { expected[19999] });
            expected.Insert(0, expected[19999]);
            expected.RemoveAt(expected.Count - 1);
            var random = new Random(1);

            for (int round = 0; round < 60; round++)
            {
                // Some taken out of the order, some added above it, with no read in between.
                for (int i = 0; i < 20; i++)
                {
                    int at = random.Next(expected.Count);
                    expected[at].Erase();
                    expected.RemoveAt(at);
                }

                for (int i = 0; i < 40; i++)
                {
                    expected.Add(Appended(db, Line(30000 + round * 40 + i)));
                }

                string[] handles = expected.Select(e => e.Handle).ToArray();
                var read = new string[8][];
                var failed = new Exception[8];
                var start = new Barrier(8);
                Thread[] threads = Enumerable
                    .Range(0, 8)
                    .Select(t => new Thread(() =>
                    {
                        start.SignalAndWait();

                        try
                        {
                            read[t] = db.ModelSpace.DrawOrderTable.GetFullDrawOrder().Select(e => e.Handle).ToArray();
                        }
                        catch (Exception e)
                        {
                            failed[t] = e;
                        }
                    }))
                    .ToArray();

                foreach (Thread thread in threads)
                {
                    thread.Start();
                }

                foreach (Thread thread in threads)
                {
                    thread.Join();
                }

                for (int t = 0; t < 8; t++)
                {
                    Assert.Null(failed[t]);
                    Assert.Equal(handles, read[t]);
                }

                // A move now and then, so that the next round starts from a record still to be made.
                table.MoveToTop(new[] { expected[0] });
                expected.Add(expected[0]);
                expected.RemoveAt(0);
            }
        }

        [Theory]
        [InlineData("0")]
        [InlineData("1")]
        public void AnAuditThatGivesAnEntityAnotherHandle_IsFollowedByTheNextMove(string bad)
        {
            var db = new DxfDatabase("AC1032");
            DxfLine[] lines = Enumerable.Range(0, 5).Select(Line).ToArray();

            foreach (DxfLine line in lines)
            {
                db.ModelSpace.AppendEntity(line);
            }

            db.ModelSpace.CreateDrawOrderTable();
            // The third line under the handle 0, or under one a record before it has.
            var open = DxfDatabase.Parse(
                Regex.Replace(db.ToText(), @"(LINE\r?\n  5\r?\n)" + lines[2].Handle + @"(\r?\n)", "${1}" + bad + "$2")
            );
            open.ModelSpace.DrawOrderTable.MoveToBottom(new[] { open.ModelSpace.ToList()[4] });
            Assert.NotEmpty(open.Audit(true).Repairs);
            DxfDrawOrderTable table = open.ModelSpace.DrawOrderTable;

            table.MoveToBottom(new[] { open.ModelSpace.ToList()[2] });

            Assert.Equal(
                DxfDatabase.Parse(open.ToText()).ModelSpace.DrawOrderTable.GetFullDrawOrder().Select(e => e.Handle),
                table.GetFullDrawOrder().Select(e => e.Handle)
            );
        }

        [Fact]
        public void AnEntityErasedAfterAMoveAndBroughtBack_TakesItsPlaceInTheOrderAgain()
        {
            var db = new DxfDatabase("AC1032");
            DxfLine[] lines = Enumerable.Range(0, 5).Select(Line).ToArray();

            foreach (DxfLine line in lines)
            {
                db.ModelSpace.AppendEntity(line);
            }

            DxfDrawOrderTable table = db.ModelSpace.CreateDrawOrderTable();
            table.MoveToBottom(new[] { lines[4] });
            table.MoveAbove(new[] { lines[3] }, lines[0]);
            lines[3].Erase();
            table.MoveToTop(new[] { lines[1] });
            State(db);
            db.UneraseObjects(new DxfEntity[] { lines[3] });

            Assert.Equal(
                DxfDatabase.Parse(db.ToText()).ModelSpace.DrawOrderTable.GetFullDrawOrder().Select(e => e.Handle),
                table.GetFullDrawOrder().Select(e => e.Handle)
            );
        }
    }
}
