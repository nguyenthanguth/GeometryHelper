using System;
using System.IO;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The first state of a drawing made in code joins its records into long runs, and keeps what tells whether they stand
    /// still: every state is the drawing as it is saved, records written anew between two of them too.
    /// </summary>
    public class DxfStateJoinedTests
    {
        // What a state was handed over in: its bytes, and how many of them came in runs shorter than 64 KB.
        private sealed class Runs : MemoryStream
        {
            internal long Short;

            public override void Write(byte[] buffer, int offset, int count)
            {
                Short += count < 64 * 1024 ? count : 0;
                base.Write(buffer, offset, count);
            }
        }

        [Fact]
        public void TheFirstStateJoinsEveryRecord_AndEveryStateIsTheDrawingAsItIsSaved()
        {
            var db = new DxfDatabase("AC1027");
            var lines = new DxfLine[40000];

            for (int i = 0; i < lines.Length; i++)
            {
                lines[i] = new DxfLine(new GeoPoint3(i, 0, 0), new GeoPoint3(i, 5, 0));
                db.ModelSpace.AppendEntity(lines[i]);
            }

            for (int k = 0; k < 6; k++)
            {
                var state = new Runs();
                db.SaveState(state);
                var saved = new MemoryStream();
                db.Save(saved);

                Assert.Equal(Convert.ToBase64String(saved.ToArray()), Convert.ToBase64String(state.ToArray()));

                // Some 4 MB of records, all in long runs but the little around what was written since.
                Assert.True(state.Short < 512 << 10, "Short runs of state " + k + ": " + state.Short);

                lines[5000 * k + 1].EndPoint = new GeoPoint3(k, 9, 0);
                lines[5000 * k + 2].Erase();
                db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(k, -10, 0), new GeoPoint3(k, -5, 0)));
            }
        }
    }
}
