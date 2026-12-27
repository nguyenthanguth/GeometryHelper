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
    /// The draw order a drawing keeps of a table written, so that the next move costs what it moves: the order, the bytes saved
    /// and the lineage of the table are those of a drawing that reads and writes its table whole at every move.
    /// </summary>
    public class DxfDrawOrderKeptTests
    {
        private static DxfLine Line(int i) =>
            new DxfLine(new GeoPoint3(i % 300 * 10, i / 300 * 10, 0), new GeoPoint3(i % 300 * 10 + 5, i / 300 * 10, 0));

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
