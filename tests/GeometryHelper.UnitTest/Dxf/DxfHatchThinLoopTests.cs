using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>The corners of a loop of a polyline are given as the file has them, however near one another.</summary>
    public class DxfHatchThinLoopTests
    {
        [Theory]
        [InlineData(0.0005)]
        [InlineData(0.000002)]
        public void ALoopThinnerThanTheTolerance_HasItsFourCorners_AndIsWrittenBackWithThem(double thickness)
        {
            var database = new DxfDatabase("AC1032");
            var hatch = new DxfHatch();
            database.ModelSpace.AppendEntity(hatch);
            var corners = new[]
            {
                new GeoPoint2(0.0, 0.0),
                new GeoPoint2(100.0, 0.0),
                new GeoPoint2(100.0, thickness),
                new GeoPoint2(0.0, thickness),
            };
            hatch.AppendLoop(DxfHatchLoopTypes.External, corners, null);

            DxfHatchLoop loop = hatch.GetLoopAt(0);
            hatch.AppendLoop(loop.LoopType, Flat(loop), null);

            Assert.Equal(corners, Flat(loop));
            Assert.Equal(corners, Flat(hatch.GetLoopAt(1)));
        }

        [Fact]
        public void TwoCornersHalfAThousandthApart_AreBothGiven()
        {
            var database = new DxfDatabase("AC1032");
            var hatch = new DxfHatch();
            database.ModelSpace.AppendEntity(hatch);
            var corners = new[]
            {
                new GeoPoint2(0.0, 0.0),
                new GeoPoint2(30.0, 0.0),
                new GeoPoint2(30.0, 20.0),
                new GeoPoint2(29.9995, 20.0),
                new GeoPoint2(0.0, 20.0),
            };
            hatch.AppendLoop(DxfHatchLoopTypes.External, corners, null);

            Assert.Equal(corners, Flat(hatch.GetLoopAt(0)));
        }

        [Fact]
        public void ACornerRepeatedToWithinRounding_OnATiltedPlane_IsNotOneMore()
        {
            var database = new DxfDatabase("AC1032");
            var hatch = new DxfHatch { Normal = new GeoVector3(1.0, 2.0, 2.0) / 3.0 };
            database.ModelSpace.AppendEntity(hatch);
            var corners = new[]
            {
                new GeoPoint2(0.0, 0.0),
                new GeoPoint2(30.0, 0.0),
                new GeoPoint2(30.0, 20.0),
                new GeoPoint2(0.0, 20.0),
                new GeoPoint2(1e-13, 0.0),
            };
            hatch.AppendLoop(DxfHatchLoopTypes.External, corners, null);

            Assert.Equal(4, Assert.IsType<GeoPolygonArc3>(hatch.GetLoopAt(0).Polyline).Vertices.Count);
        }

        private static List<GeoPoint2> Flat(DxfHatchLoop loop) =>
            Assert.IsType<GeoPolygonArc3>(loop.Polyline).Vertices.Select(v => new GeoPoint2(v.X, v.Y)).ToList();
    }
}
