using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Vertices added after the last of a LWPOLYLINE are kept apart from its record until it is read: the record written is
    /// that of the same vertices put in one before another at the front, each spliced into it as it is added.
    /// </summary>
    public class DxfPolylineAppendTests
    {
        private const int Count = 40;

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void VerticesAddedAfterTheLast_AreWrittenAsThoseSplicedIn(bool readBetween)
        {
            var database = new DxfDatabase("AC1032");
            var appended = new DxfPolyline();
            database.ModelSpace.AppendEntity(appended);

            for (int i = 0; i < Count; i++)
            {
                appended.AddVertexAt(i, At(i), i % 3 == 0 ? 0.5 : 0.0, 0.0, 0.0);

                if (readBetween && i % 7 == 6)
                {
                    Assert.Equal(At(i).X, appended.GetPoint2dAt(i).X, 9);
                    appended.SetPointAt(0, At(0));
                }
            }

            var spliced = new DxfDatabase("AC1032");
            var other = new DxfPolyline();
            spliced.ModelSpace.AppendEntity(other);

            for (int i = Count - 1; i >= 0; i--)
            {
                other.AddVertexAt(0, At(i), i % 3 == 0 ? 0.5 : 0.0, 0.0, 0.0);
            }

            Assert.Equal(Record(spliced), Record(database));
            Assert.Equal(Count, appended.NumberOfVertices);
            Assert.Equal(other.Length, appended.Length, 9);
        }

        [Fact]
        public void APolylineInNoDrawing_HoldsTheVerticesAddedToIt_WhenItIsAppended()
        {
            var polyline = new DxfPolyline();

            for (int i = 0; i < Count; i++)
            {
                polyline.AddVertexAt(i, At(i), 0.0, 0.0, 0.0);
            }

            var database = new DxfDatabase("AC1032");
            database.ModelSpace.AppendEntity(polyline);
            polyline.AddVertexAt(Count, At(Count), 0.0, 0.0, 0.0);

            DxfPolyline read = DxfDatabase.Parse(database.ToText()).ModelSpace.OfType<DxfPolyline>().Single();

            Assert.Equal(Count + 1, read.NumberOfVertices);
            Assert.Equal(At(Count).X, read.GetPoint2dAt(Count).X, 9);
        }

        [Fact]
        public void TwentyThousandVerticesAddedOneByOne_TakeUnderOneAndAHalfSeconds()
        {
            DxfPolyline polyline = null;
            SpeedGuard.AssertWithin(
                1.5,
                () =>
                {
                    var database = new DxfDatabase("AC1032");
                    polyline = new DxfPolyline();
                    database.ModelSpace.AppendEntity(polyline);
                    return polyline;
                },
                added =>
                {
                    for (int i = 0; i < 20000; i++)
                    {
                        added.AddVertexAt(i, At(i), 0.0, 0.0, 0.0);
                    }
                }
            );

            Assert.Equal(20000, polyline.NumberOfVertices);
        }

        private static GeoPoint2 At(int i) => new GeoPoint2(1000.0 * System.Math.Cos(i), 1000.0 * System.Math.Sin(i));

        // The groups of the drawing's one LWPOLYLINE as it is written.
        private static string Record(DxfDatabase database)
        {
            string text = database.ToText().Replace("\r", "");
            int from = text.IndexOf("\nLWPOLYLINE\n", System.StringComparison.Ordinal);
            return text.Substring(from, text.IndexOf("\nENDSEC\n", from, System.StringComparison.Ordinal) - from);
        }
    }
}
