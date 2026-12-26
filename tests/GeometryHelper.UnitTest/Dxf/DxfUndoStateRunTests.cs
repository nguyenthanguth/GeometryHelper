using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// What <c>SaveState</c> hands an undo list of a drawing made in memory: the bytes of a save, in runs long enough to be kept
    /// where they lie, the same arrays at the next save. An undo list copies a run of less than 64 KB.
    /// </summary>
    public class DxfUndoStateRunTests
    {
        private const int Long = 64 * 1024;

        // A stream that notes each run it is handed, as an undo list sees it, and keeps the bytes.
        private sealed class Runs : MemoryStream
        {
            internal List<(byte[] Array, int Start, int Count)> Handed { get; } =
                new List<(byte[] Array, int Start, int Count)>();

            public override void Write(byte[] buffer, int offset, int count)
            {
                Handed.Add((buffer, offset, count));
                base.Write(buffer, offset, count);
            }

            internal long Copied => Handed.Where(run => run.Count < Long).Sum(run => (long)run.Count);
        }

        private static Runs State(DxfDatabase db)
        {
            var runs = new Runs();
            db.SaveState(runs);
            return runs;
        }

        private static byte[] Saved(DxfDatabase db)
        {
            using (var saved = new MemoryStream())
            {
                db.Save(saved);
                return saved.ToArray();
            }
        }

        private static DxfLine Line(int i) =>
            new DxfLine(new GeoPoint3(i % 100 * 10, i / 100 * 10, 0), new GeoPoint3(i % 100 * 10 + 5, i / 100 * 10, 0));

        // 3 000 lines make some 300 KB.
        private static (DxfDatabase Db, List<DxfLine> Lines) Drawn(int count = 3000)
        {
            var db = new DxfDatabase("AC1032");
            var lines = new List<DxfLine>();

            for (int i = 0; i < count; i++)
            {
                lines.Add(Line(i));
                db.ModelSpace.AppendEntity(lines[i]);
            }

            return (db, lines);
        }

        [Fact]
        public void ADrawingMadeInMemory_IsHandedOverInLongRunsKeptFromOneSaveToTheNext()
        {
            (DxfDatabase db, _) = Drawn();
            Runs first = State(db);
            Runs second = State(db);

            Assert.Equal(Saved(db), first.ToArray());
            Assert.Equal(Saved(db), second.ToArray());
            Assert.True(second.Copied < Long, second.Copied + " bytes copied");
            Assert.Equal(
                first.Handed.Where(run => run.Count >= Long).ToList(),
                second.Handed.Where(run => run.Count >= Long).ToList()
            );
        }

        [Fact]
        public void ALineMoved_LeavesTheRestInTheRunsItWasIn()
        {
            (DxfDatabase db, List<DxfLine> lines) = Drawn();
            Runs before = State(db);
            lines[1500].EndPoint = new GeoPoint3(1, 2, 0);
            Runs after = State(db);

            Assert.Equal(Saved(db), after.ToArray());
            Assert.True(after.Copied < 3 * Long, after.Copied + " bytes copied");

            long kept = after
                .Handed.Where(run => run.Count >= Long && before.Handed.Any(was => was.Array == run.Array))
                .Sum(run => (long)run.Count);
            Assert.True(kept > before.Length / 3, kept + " of " + before.Length + " bytes in the arrays of before");
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void EditsErasuresAndLinesAddedAtRandom_AreSavedAsASaveWritesThem(int seed)
        {
            (DxfDatabase db, List<DxfLine> lines) = Drawn();
            var random = new Random(seed);
            var states = new List<(Runs State, byte[] Saved)>();

            for (int step = 0; step < 600; step++)
            {
                int what = random.Next(10);

                if (what < 6)
                {
                    lines[random.Next(lines.Count)].EndPoint = new GeoPoint3(random.Next(1000), step, 0);
                }
                else if (what < 8)
                {
                    int at = random.Next(lines.Count);
                    lines[at].Erase();
                    lines.RemoveAt(at);
                }
                else
                {
                    for (int k = random.Next(1, 30); k > 0; k--)
                    {
                        DxfLine added = Line(lines.Count);
                        db.ModelSpace.AppendEntity(added);
                        lines.Add(added);
                    }
                }

                if (step % 25 == 0)
                {
                    states.Add((State(db), Saved(db)));
                }
            }

            foreach ((Runs state, byte[] saved) in states)
            {
                Assert.True(saved.SequenceEqual(state.ToArray()));

                // What an undo list keeps by reference still holds what it held: no array handed out is written into again.
                Assert.True(
                    saved.SequenceEqual(
                        state.Handed.SelectMany(run => new ArraySegment<byte>(run.Array, run.Start, run.Count))
                    )
                );
            }

            Assert.True(State(db).Copied < 6 * Long, "too much copied");
        }
    }
}
