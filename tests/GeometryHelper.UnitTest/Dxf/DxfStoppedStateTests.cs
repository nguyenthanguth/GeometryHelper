using System;
using System.IO;
using System.Text;
using System.Threading;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A state given a token (<see cref="DxfDatabase.SaveState(Stream, CancellationToken)"/>) is given up where the token is
    /// stopped, nothing written; a state makes no table content, which was the long part of one of a drawing of many tables.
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
        public void AStateOfTablesMadeInCode_MakesNoneOfTheirContent_AndOneStoppedWritesNothing()
        {
            DxfDatabase db = Tables();
            var stopped = new MemoryStream();

            using (var stop = new CancellationTokenSource())
            {
                stop.Cancel();
                Assert.ThrowsAny<OperationCanceledException>(() => db.SaveState(stopped, stop.Token));
            }

            Assert.Equal(0, stopped.Length);

            var state = new MemoryStream();
            db.SaveState(state);
            Assert.DoesNotContain("TABLECONTENT", Encoding.UTF8.GetString(state.ToArray()));

            var saved = new MemoryStream();
            DxfDatabase.OpenState(new MemoryStream(state.ToArray())).Save(saved);
            var direct = new MemoryStream();
            db.Save(direct);
            Assert.Equal(direct.ToArray(), saved.ToArray());
        }
    }
}
