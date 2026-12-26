using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Which loops of a HATCH the outer style and the one ignoring islands take, as AutoCAD 2021 draws them: those their flags
    /// say, whatever lies inside what. Measured in its console by EXPLODE for a pattern and by saving as R12 for a solid fill,
    /// on four rectangles one inside the other: 400 by 200, 300 by 160, 200 by 120 and 100 by 80.
    /// </summary>
    public class DxfHatchStyleFlagTests
    {
        [Theory]
        // The type of each rectangle from the outside in: 1 external, 16 outermost, 0 neither.
        [InlineData(DxfHatchStyle.Outer, new[] { 0, 0, 0, 0 }, 0.0)]
        [InlineData(DxfHatchStyle.Ignore, new[] { 0, 0, 0, 0 }, 0.0)]
        [InlineData(DxfHatchStyle.Ignore, new[] { 16, 16, 16, 16 }, 0.0)]
        [InlineData(DxfHatchStyle.Outer, new[] { 1, 0, 0, 0 }, 80000.0)]
        [InlineData(DxfHatchStyle.Outer, new[] { 0, 0, 16, 0 }, 24000.0)]
        [InlineData(DxfHatchStyle.Outer, new[] { 1, 0, 1, 0 }, 56000.0)]
        [InlineData(DxfHatchStyle.Outer, new[] { 1, 1, 1, 1 }, 48000.0)]
        [InlineData(DxfHatchStyle.Ignore, new[] { 1, 17, 0, 0 }, 32000.0)]
        [InlineData(DxfHatchStyle.Normal, new[] { 0, 0, 0, 0 }, 48000.0)]
        public void ASolidFillAndAPattern_TakeTheLoopsTheStyleTakesByTheirFlags(
            DxfHatchStyle style,
            int[] flags,
            double area
        )
        {
            var solid = new DxfHatch { HatchStyle = style };
            var pattern = new DxfHatch { HatchStyle = style };
            pattern.SetHatchPattern(DxfHatchPatternType.UserDefined, "_USER");
            pattern.PatternSpace = 10.0;

            foreach (DxfHatch hatch in new[] { solid, pattern })
            {
                for (int i = 0; i < flags.Length; i++)
                {
                    double x = 50.0 * i;
                    // Five above the lines of the pattern, so that none runs along a side.
                    double y = 20.0 * i;
                    hatch.AppendLoop(
                        (DxfHatchLoopTypes)flags[i],
                        new[]
                        {
                            new GeoPoint2(x, y + 5),
                            new GeoPoint2(400 - x, y + 5),
                            new GeoPoint2(400 - x, 205 - y),
                            new GeoPoint2(x, 205 - y),
                        },
                        null
                    );
                }
            }

            Assert.Equal(area, Filled(solid), 6);
            // Lines 10 apart along x: their length in all is a tenth of the area they cover.
            Assert.Equal(area / 10.0, pattern.GetHatchLinesData().Sum(l => l.StartPoint.DistanceTo(l.EndPoint)), 6);
        }

        [Fact]
        public void APolylineNotClosedAndNotFlaggedSo_IsFilledWithoutItsLastVertex()
        {
            var hatch = new DxfHatch();
            var square = new[]
            {
                new GeoPoint3(50, 50, 0),
                new GeoPoint3(150, 50, 0),
                new GeoPoint3(150, 150, 0),
                new GeoPoint3(50, 150, 0),
            };
            hatch.AppendLoop(new DxfHatchLoop(DxfHatchLoopTypes.External, new GeoPolylineArc3(square)));

            // The triangle of the first three vertices, as AutoCAD 2021 writes it in R12.
            Assert.Equal(5000.0, Filled(hatch), 6);
        }

        private static double Filled(DxfHatch hatch) =>
            hatch
                .FillSolids()
                .OfType<DxfSolid>()
                .Sum(solid =>
                {
                    GeoPoint3 a = solid.GetPointAt(0);
                    GeoPoint3 b = solid.GetPointAt(1);
                    GeoPoint3 c = solid.GetPointAt(2);
                    GeoPoint3 d = solid.GetPointAt(3);
                    return System.Math.Abs(
                            a.X * b.Y
                                - b.X * a.Y
                                + (b.X * d.Y - d.X * b.Y)
                                + (d.X * c.Y - c.X * d.Y)
                                + (c.X * a.Y - a.X * c.Y)
                        ) / 2.0;
                });
    }
}
