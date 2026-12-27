using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// <see cref="DwgReader.Recover(Stream, IProgress{double}, CancellationToken, out DxfRepairReport)"/> tells how far it is,
    /// gives the drawing and report of the recovery without it, and gives no drawing once stopped: of a sound file, which the
    /// strict reader reads, and of a damaged one, which is salvaged.
    /// </summary>
    public class DwgReaderRecoverStopTests
    {
        // 6000 lines, the file damaged by 200 bytes turned over in its middle.
        private static byte[] Drawing(bool damaged)
        {
            var database = new DxfDatabase("AC1032");

            for (int i = 0; i < 6000; i++)
            {
                database.ModelSpace.AppendEntity(
                    new DxfLine(new GeoPoint3(i, 0, 0), new GeoPoint3(i, 10 + (i % 7), 0))
                );
            }

            byte[] file = DwgWriter.ToDwg(database, "AC1032");

            for (int i = file.Length / 2; damaged && i < file.Length / 2 + 200; i++)
            {
                file[i] ^= 0x5A;
            }

            return file;
        }

        private sealed class Told : IProgress<double>
        {
            private readonly Action<int> _then;

            public Told(Action<int> then = null) => _then = then;

            public List<double> Shares { get; } = new List<double>();

            public void Report(double value)
            {
                Shares.Add(value);
                _then?.Invoke(Shares.Count);
            }
        }

        private static string[] Said(DxfRepairReport report) =>
            report.Repairs.Select(r => $"{r.Kind}|{r.Message}|{r.Handle}|{r.IsFixed}|{r.Action}").ToArray();

        private static byte[] Saved(DxfDatabase database)
        {
            var saved = new MemoryStream();
            database.Save(saved);
            return saved.ToArray();
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ARecoveryGivesTheSameDrawingAndReportToldOfItsProgress(bool damaged)
        {
            byte[] file = Drawing(damaged);
            var told = new Told();

            DxfDatabase plain = DwgReader.Recover(new MemoryStream(file, false), out DxfRepairReport expected);
            DxfDatabase watched = DwgReader.Recover(
                new MemoryStream(file, false),
                told,
                new CancellationTokenSource().Token,
                out DxfRepairReport report
            );

            Assert.Equal(damaged, report.Count > 0);
            Assert.Equal(Said(expected), Said(report));
            Assert.Equal(Saved(plain), Saved(watched));
            Assert.True(told.Shares.Count > 10);
            Assert.Equal(1.0, told.Shares[told.Shares.Count - 1]);
            Assert.True(told.Shares.Zip(told.Shares.Skip(1), (a, b) => b > a).All(more => more));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ARecoveryStoppedAtAShareGivesNoDrawing(bool damaged)
        {
            byte[] file = Drawing(damaged);
            var whole = new Told();
            DwgReader.Recover(new MemoryStream(file, false), whole, CancellationToken.None, out _);

            // Twelve shares from the first to the last but one.
            for (int k = 0; k < 12; k++)
            {
                var source = new CancellationTokenSource();
                int at = 1 + k * (whole.Shares.Count - 2) / 11;
                DxfDatabase database = null;

                Assert.Throws<OperationCanceledException>(() =>
                    database = DwgReader.Recover(
                        new MemoryStream(file, false),
                        new Told(n =>
                        {
                            if (n == at)
                            {
                                source.Cancel();
                            }
                        }),
                        source.Token,
                        out _
                    )
                );

                Assert.Null(database);
            }
        }

        [Fact]
        public void ARecoveryOfAPathAskedToStopGivesNoDrawing() =>
            Assert.Throws<OperationCanceledException>(() =>
                DwgReader.Recover("no such file.dwg", null, new CancellationToken(true), out _)
            );

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ACallbackThatThrowsGivesNoDrawingButItsOwnException(bool damaged)
        {
            byte[] file = Drawing(damaged);
            var whole = new Told();
            DwgReader.Recover(new MemoryStream(file, false), whole, CancellationToken.None, out _);

            // Twelve shares from the first to the last.
            for (int k = 0; k < 12; k++)
            {
                var thrown = new InvalidDataException("the callback");
                int at = 1 + k * (whole.Shares.Count - 1) / 11;
                var told = new Told(n =>
                {
                    if (n == at)
                    {
                        throw thrown;
                    }
                });

                Exception caught = Record.Exception(() =>
                    DwgReader.Recover(new MemoryStream(file, false), told, CancellationToken.None, out _)
                );

                Assert.Same(thrown, caught);
                Assert.Equal(at, told.Shares.Count);
            }
        }

        // A sound file has nothing to walk for: what is told of it here is of the objects its map names.
        [Fact]
        public void TheSalvageTellsHowFarItIsAsItTakesTheObjectsOfTheMap()
        {
            var told = new Told();
            var log = new DwgSalvage(CancellationToken.None) { Steps = ProgressSteps.Of(told, CancellationToken.None) };

            DwgContainer.Salvage(Drawing(false), log);

            Assert.True(log.Steps.Told > 0.2, $"told to {log.Steps.Told}");
            Assert.True(told.Shares.Count > 1);
        }

        // The walk over the objects looks at the token every 4 096 bytes it has passed, the two loops over the map every
        // 4 096 entries: counted, not timed.
        [Fact]
        public void TheSalvageOfADamagedFileLooksAtTheTokenAsItGoes()
        {
            var log = new DwgSalvage(CancellationToken.None);

            DwgContainer container = DwgContainer.Salvage(Drawing(true), log);

            Assert.True(container.ObjectMap.Count > 4096);
            Assert.True(container.Objects.Length > 100_000);
            Assert.True(log.WalkLooks >= container.Objects.Length / 8192, $"{log.WalkLooks} looks in the walk");
            Assert.True(log.MapLooks >= 4, $"{log.MapLooks} looks over the map");
        }
    }
}
