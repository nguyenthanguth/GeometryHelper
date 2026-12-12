using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using GeometryHelper.IfcConvert.Core;
using Xunit;

namespace GeometryHelper.IfcConvert.UnitTest
{
    /// <summary>
    /// Reading an IFC file reports how far it has got and gives up when asked to, leaving the cache as it was.
    /// </summary>
    [Collection("IfcEngine")]
    public class ProgressAndCancelTests
    {
        /// <summary>
        /// Keeps every report at once, where <see cref="Progress{T}"/> would post it to another thread.
        /// </summary>
        private sealed class Reports : IProgress<IfcConvertProgress>
        {
            private readonly Action<IfcConvertProgress> _onReport;

            public Reports(Action<IfcConvertProgress> onReport = null)
            {
                _onReport = onReport;
            }

            public List<IfcConvertProgress> All { get; } = new List<IfcConvertProgress>();

            public void Report(IfcConvertProgress value)
            {
                lock (All)
                {
                    All.Add(value);
                }

                _onReport?.Invoke(value);
            }
        }

        private static string Id(int n) => "0000000000000000" + n.ToString("D6");

        private static string Beams(int count)
        {
            var data = new StringBuilder(IfcTestFile.CommonHeader()).AppendLine("#24=IFCLOCALPLACEMENT($,#8);");
            for (int i = 0; i < count; i++)
            {
                data.AppendLine($"#{100 + i}=IFCBEAM('{Id(i)}',$,'Beam {i}',$,$,#24,$,$,$);");
            }

            return data.ToString();
        }

        private static bool IsCached(string path) =>
            IfcStoreCache
                .GetGlobalCacheInfo()
                .Any(entry => string.Equals(entry.Key, path, StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// Runs <paramref name="test"/> on the path of a file of <paramref name="count"/> beams that stays in place meanwhile,
        /// and takes the file out of the global cache after.
        /// </summary>
        private static void WithFile(int count, Action<string, IfcStoreCache> test)
        {
            IfcTestFile.Run(Beams(count), model =>
            {
                string path = Path.GetFullPath(model.FilePath);
                try
                {
                    test(path, model);
                }
                finally
                {
                    IfcStoreCache.ClearGlobalCache(path);
                }
            });
        }

        [Fact]
        public void OpeningAFile_ReportsItsPercentGrowingToTheEnd_AndNothingForACachedFile()
        {
            WithFile(10, (path, _) =>
            {
                var reports = new Reports();

                IfcStoreCache cache = IfcStoreCache.GetOrCreate(path, reports, CancellationToken.None);

                Assert.Equal(10, cache.ProductCount);
                Assert.All(reports.All, r => Assert.Equal(IfcConvertPhase.Opening, r.Phase));
                Assert.All(reports.All, r => Assert.Equal(path, r.FilePath));
                Assert.All(reports.All, r => Assert.Equal(100, r.Total));
                Assert.Equal(
                    reports.All.Select(r => r.Completed).OrderBy(c => c),
                    reports.All.Select(r => r.Completed)
                );
                IfcConvertProgress last = reports.All.Last();
                Assert.Equal(100, last.Completed);
                Assert.Equal(1.0, last.Fraction);

                // Cached now: handed back at once, nothing read.
                int before = reports.All.Count;
                Assert.Same(cache, IfcStoreCache.GetOrCreate(path, reports, CancellationToken.None));
                Assert.Equal(before, reports.All.Count);
            });
        }

        [Fact]
        public void ACancelledToken_StopsBeforeTheFileIsOpened_AndCachesNothing()
        {
            WithFile(10, (path, _) =>
            {
                using (var cancelled = new CancellationTokenSource())
                {
                    cancelled.Cancel();

                    Assert.Throws<OperationCanceledException>(() =>
                        IfcStoreCache.GetOrCreate(path, null, cancelled.Token)
                    );
                }

                Assert.False(IsCached(path));
            });
        }

        [Fact]
        public void ACancelWhileTheFileIsBeingRead_LeavesNoHalfReadFileInTheCache_AndTheFileCanBeReadAfter()
        {
            WithFile(10, (path, _) =>
            {
                using (var cancel = new CancellationTokenSource())
                {
                    // The read is over when it reports 100; cancelling there is the last chance to give up.
                    var reports = new Reports(r =>
                    {
                        if (r.Completed == 100)
                        {
                            cancel.Cancel();
                        }
                    });

                    Assert.Throws<OperationCanceledException>(() =>
                        IfcStoreCache.GetOrCreate(path, reports, cancel.Token)
                    );
                }

                Assert.False(IsCached(path));

                IfcStoreCache again = IfcStoreCache.GetOrCreate(path);
                Assert.Equal(10, again.ProductCount);
                Assert.True(IsCached(path));
            });
        }

        [Fact]
        public void ACancelWhileXbimIsStillReading_ThrowsOutOfTheRead_AndNothingAfterItIsReported()
        {
            WithFile(5000, (path, _) =>
            {
                using (var cancel = new CancellationTokenSource())
                {
                    // Cancelled at the first report short of the end: xBIM is in the middle of reading, and the
                    // exception comes out of its own read, not out of the checks the constructor makes after it.
                    var reports = new Reports(r =>
                    {
                        if (r.Completed < 100)
                        {
                            cancel.Cancel();
                        }
                    });

                    Assert.Throws<OperationCanceledException>(() =>
                        IfcStoreCache.GetOrCreate(path, reports, cancel.Token)
                    );

                    Assert.NotEmpty(reports.All);
                    Assert.True(reports.All.Last().Completed < 100, "the read was given up before its end");
                    Assert.DoesNotContain(reports.All, r => r.Completed == 100);
                }

                Assert.False(IsCached(path));

                Assert.Equal(5000, IfcStoreCache.GetOrCreate(path).ProductCount);
            });
        }

        [Fact]
        public void Converting_ReportsProductsDoneOutOfTotal_AboutOncePerHundredth_AndEndsAtTheTotal()
        {
            WithFile(500, (path, model) =>
            {
                var reports = new Reports();

                var all = model.GetAllGeometries(new IfcConvertOptions(), reports, CancellationToken.None);

                Assert.Equal(500, all.Count);
                Assert.All(reports.All, r => Assert.Equal(IfcConvertPhase.Converting, r.Phase));
                Assert.All(reports.All, r => Assert.Equal(500, r.Total));
                var counts = reports.All.Select(r => r.Completed).ToList();
                Assert.Equal(counts.OrderBy(c => c), counts);
                Assert.Equal(counts.Distinct(), counts);
                Assert.InRange(counts.Count, 90, 110);
                Assert.Equal(500, counts.Last());
            });
        }

        [Fact]
        public void ConvertingNothing_ReportsOnceWithZeroOfZero()
        {
            WithFile(0, (path, model) =>
            {
                var reports = new Reports();

                Assert.Empty(model.GetAllGeometries(new IfcConvertOptions(), reports, CancellationToken.None));

                IfcConvertProgress only = Assert.Single(reports.All);
                Assert.Equal(0, only.Completed);
                Assert.Equal(0, only.Total);
                Assert.Equal(1.0, only.Fraction);
            });
        }

        [Fact]
        public void ACancelWhileConverting_Throws_AndAskingAgainGivesTheWholeModelAsAFreshCacheDoes()
        {
            WithFile(500, (path, model) =>
            {
                var options = new IfcConvertOptions();
                using (var cancel = new CancellationTokenSource())
                {
                    var reports = new Reports(r =>
                    {
                        if (r.Completed >= 100)
                        {
                            cancel.Cancel();
                        }
                    });

                    Assert.Throws<OperationCanceledException>(() =>
                        model.GetAllGeometries(options, reports, cancel.Token)
                    );
                    Assert.True(reports.All.Last().Completed < 500, "the conversion stopped short of the end");
                }

                var after = model.GetAllGeometries(options);

                using (var fresh = IfcStoreCache.Open(model.FilePath))
                {
                    Assert.Equal(
                        fresh.GetAllGeometries(options).Select(p => p.GlobalId + p.Name),
                        after.Select(p => p.GlobalId + p.Name)
                    );
                }
            });
        }

        [Fact]
        public void ACancelledTokenGivenToConverting_ThrowsAtOnce()
        {
            WithFile(10, (path, model) =>
            {
                using (var cancelled = new CancellationTokenSource())
                {
                    cancelled.Cancel();

                    Assert.Throws<OperationCanceledException>(() =>
                        model.GetAllGeometries(new IfcConvertOptions(), null, cancelled.Token)
                    );
                }
            });
        }

        [Fact]
        public void TheOverloadsWithoutProgress_GiveWhatTheOnesWithNoneGive()
        {
            WithFile(50, (path, model) =>
            {
                var options = new IfcConvertOptions();

                Assert.Equal(
                    model.GetAllGeometries(options).Select(p => p.GlobalId),
                    model.GetAllGeometries(options, null, CancellationToken.None).Select(p => p.GlobalId)
                );
            });
        }
    }
}
