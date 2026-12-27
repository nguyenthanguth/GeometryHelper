using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A state given a token (<see cref="DxfDatabase.SaveState(Stream, CancellationToken)"/>) is given up while the drawing is
    /// still being completed too, not only between the runs of bytes written.
    /// </summary>
    public class DxfStoppedStateTests
    {
        private static DxfDatabase Tables()
        {
            var db = new DxfDatabase("AC1032");

            for (int i = 0; i < 150; i++)
            {
                var table = new DxfTable(new GeoPoint3(i * 1000, 0, 0), 12, 8, 10.0, 40.0);
                db.ModelSpace.AppendEntity(table);
            }

            return db;
        }

        [Fact]
        public void ATokenCancelledWhileTablesAreMade_StopsBeforeTheyAreAllMade()
        {
            // Once first, for the code to be compiled and the fonts read.
            Tables().SaveState(new MemoryStream());
            var watch = new Stopwatch();
            // Timed without the making of the drawing: the completion and the writing alone.
            DxfDatabase timed = Tables();
            watch.Restart();
            timed.SaveState(new MemoryStream());
            TimeSpan whole = watch.Elapsed;
            Assert.True(whole.TotalMilliseconds > 100, "The whole state took " + whole.TotalMilliseconds);

            DxfDatabase db = Tables();
            var written = new MemoryStream();

            using (var stop = new CancellationTokenSource(TimeSpan.FromTicks(whole.Ticks / 10)))
            {
                watch.Restart();
                Assert.ThrowsAny<OperationCanceledException>(() => db.SaveState(written, stop.Token));
                watch.Stop();
            }

            Assert.Equal(0, written.Length);
            Assert.True(
                watch.Elapsed.Ticks < whole.Ticks * 6 / 10,
                "Stopped after " + watch.Elapsed.TotalMilliseconds + " ms of " + whole.TotalMilliseconds
            );

            // The drawing is whole: the state after is written.
            var again = new MemoryStream();
            db.SaveState(again);
            Assert.True(again.Length > 0);
        }
    }
}
