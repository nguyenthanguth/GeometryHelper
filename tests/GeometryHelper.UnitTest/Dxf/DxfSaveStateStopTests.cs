using System;
using System.IO;
using System.Threading;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>A state of the undo list given up by a token while it is written.</summary>
    public class DxfSaveStateStopTests
    {
        // Cancels the token at the first bytes it is handed.
        private sealed class Cancelling : MemoryStream
        {
            public CancellationTokenSource Source;

            public override void Write(byte[] buffer, int offset, int count)
            {
                base.Write(buffer, offset, count);
                Source.Cancel();
            }
        }

        // Some 2 MB of lines, so that the drawing is handed to the stream in more than one run.
        private static DxfDatabase Drawing()
        {
            var database = new DxfDatabase("AC1032");

            for (int i = 0; i < 15000; i++)
            {
                database.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(i, 0, 0), new GeoPoint3(i, 10, 0)));
            }

            return DxfDatabase.Parse(database.ToText());
        }

        [Fact]
        public void TheBytesAreThoseOfASaveWithoutAToken()
        {
            DxfDatabase database = Drawing();

            using (var one = new MemoryStream())
            using (var other = new MemoryStream())
            using (var source = new CancellationTokenSource())
            {
                database.SaveState(one);
                database.SaveState(other, source.Token);

                Assert.True(one.Length > 1 << 20);
                Assert.Equal(one.ToArray(), other.ToArray());
            }
        }

        [Fact]
        public void ATokenCancelled_GivesTheSaveUp_BeforeItStartsOrBetweenItsRuns()
        {
            DxfDatabase database = Drawing();

            using (var source = new CancellationTokenSource())
            using (var stream = new Cancelling { Source = source })
            {
                Assert.Throws<OperationCanceledException>(() => database.SaveState(stream, source.Token));
                Assert.Equal(1 << 20, stream.Length);
                stream.SetLength(0);

                Assert.Throws<OperationCanceledException>(() => database.SaveState(stream, source.Token));
                Assert.Equal(0, stream.Length);
            }
        }
    }
}
