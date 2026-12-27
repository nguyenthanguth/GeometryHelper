using System.IO;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>A drawing the geometry writer writes says it is metric, which AutoCAD 2021 takes a header that says nothing not to be.</summary>
    public class DxfWriterMeasurementTests
    {
        private static MemoryStream Written() =>
            new MemoryStream(
                Encoding.ASCII.GetBytes(
                    new DxfWriter().Add(new GeoLine2(new GeoPoint2(0, 0), new GeoPoint2(10, 0)), "a").ToString()
                )
            );

        [Fact]
        public void TheWritersDrawing_IsReadAsMetric()
        {
            Assert.Equal(DxfMeasurementValue.Metric, DxfDatabase.Open(Written()).Measurement);
        }

        [Fact]
        public void TheWritersDrawingAsADwg_IsReadAsMetric()
        {
            var stream = new MemoryStream();
            DwgWriter.Write(DxfReader.Read(Written()), stream);
            stream.Position = 0;

            Assert.Equal(DxfMeasurementValue.Metric, DwgReader.Open(stream).Measurement);
        }
    }
}
