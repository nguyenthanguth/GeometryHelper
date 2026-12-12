using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GeometryHelper.Geometry;
using GeometryHelper.IfcConvert.Core;
using GeometryHelper.IfcConvert.Models;
using Xunit;

namespace GeometryHelper.TeklaConvert.UnitTest
{
    /// <summary>
    /// The IFC side of <c>ToIfcGeometries</c> with progress and a cancellation token: it passes both on, and a cancel
    /// ends the call instead of being logged as a file that could not be read and left out.
    /// </summary>
    [Collection("IfcEngine")]
    public class ReferenceModelProgressAndCancelTests
    {
        private sealed class Reports : IProgress<IfcConvertProgress>
        {
            public List<IfcConvertProgress> All { get; } = new List<IfcConvertProgress>();

            public void Report(IfcConvertProgress value)
            {
                lock (All)
                {
                    All.Add(value);
                }
            }
        }

        [Fact]
        public void ConvertWholeModel_ReportsTheProductsDone_AndGivesWhatItGivesWithoutProgress()
        {
            using (ManyWallsIfcFile file = new ManyWallsIfcFile(120))
            {
                IfcStoreCache cache = ReferenceModelConvert.TryOpen(file.FilePath);
                IfcConvertOptions options = ReferenceModelConvert.CreateOptions(1.0, null, true);
                GeoTransform3 move = GeoTransform3.Translation(new GeoVector3(0, 0, 10000));
                var reports = new Reports();

                List<IfcProductGeometry> withProgress = ReferenceModelConvert.ConvertWholeModel(
                    cache,
                    options,
                    move,
                    reports,
                    CancellationToken.None
                );
                List<IfcProductGeometry> without = ReferenceModelConvert.ConvertWholeModel(cache, options, move);

                Assert.Equal(without.Select(g => g.GlobalId), withProgress.Select(g => g.GlobalId));
                Assert.All(reports.All, r => Assert.Equal(IfcConvertPhase.Converting, r.Phase));
                Assert.Equal(120, reports.All.Last().Total);
                Assert.Equal(120, reports.All.Last().Completed);
            }
        }

        [Fact]
        public void ConvertWholeModel_ACancel_EndsTheCall_AndIsNotTakenForAFileThatFailed()
        {
            using (ManyWallsIfcFile file = new ManyWallsIfcFile(120))
            {
                IfcStoreCache cache = ReferenceModelConvert.TryOpen(file.FilePath);
                IfcConvertOptions options = ReferenceModelConvert.CreateOptions(1.0, null, true);

                using (var cancelled = new CancellationTokenSource())
                {
                    cancelled.Cancel();

                    Assert.Throws<OperationCanceledException>(() =>
                        ReferenceModelConvert.ConvertWholeModel(
                            cache,
                            options,
                            GeoTransform3.Identity,
                            null,
                            cancelled.Token
                        )
                    );
                }

                // The cache is whole: the same call goes through afterwards.
                Assert.Equal(
                    120,
                    ReferenceModelConvert.ConvertWholeModel(cache, options, GeoTransform3.Identity).Count
                );
            }
        }

        [Fact]
        public void TryOpen_ACancel_EndsTheCall_WhereAFileThatCannotBeReadIsStillLeftOut()
        {
            using (TwoWallsIfcFile file = new TwoWallsIfcFile())
            using (var cancelled = new CancellationTokenSource())
            {
                cancelled.Cancel();

                Assert.Throws<OperationCanceledException>(() =>
                    ReferenceModelConvert.TryOpen(file.FilePath, null, cancelled.Token)
                );
            }

            Assert.Null(ReferenceModelConvert.TryOpen(@"C:\no\such\folder\missing.ifc", null, CancellationToken.None));
        }

        [Fact]
        public void TryOpen_ReportsTheOpeningOfTheFile()
        {
            using (TwoWallsIfcFile file = new TwoWallsIfcFile())
            {
                var reports = new Reports();

                Assert.NotNull(ReferenceModelConvert.TryOpen(file.FilePath, reports, CancellationToken.None));

                Assert.Equal(100, reports.All.Last().Completed);
                Assert.All(reports.All, r => Assert.Equal(IfcConvertPhase.Opening, r.Phase));
            }
        }
    }
}
