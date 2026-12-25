using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The lines of a HATCH whose loops meet, as AutoCAD 2021's EXPLODE gives them: cut where they pass from one loop into
    /// another, and none of no length.
    /// </summary>
    public class DxfHatchExplodeSharedEdgeTests
    {
        private static void Square(DxfHatch hatch, double x, double y, double wide, double high) =>
            hatch.AppendLoop(
                DxfHatchLoopTypes.External,
                new[]
                {
                    new GeoPoint2(x, y),
                    new GeoPoint2(x + wide, y),
                    new GeoPoint2(x + wide, y + high),
                    new GeoPoint2(x, y + high),
                },
                null
            );

        private static DxfHatch Lines()
        {
            var hatch = new DxfHatch();
            hatch.SetHatchPattern(DxfHatchPatternType.UserDefined, "_USER");
            hatch.PatternSpace = 3;
            return hatch;
        }

        [Fact]
        public void TwoSquaresSideBySide_GiveALineEach()
        {
            DxfHatch hatch = Lines();
            Square(hatch, 0, 0, 10, 10);
            Square(hatch, 10, 0, 10, 10);

            DxfLine[] lines = hatch.Explode().Cast<DxfLine>().ToArray();

            Assert.Equal(6, lines.Length);
            Assert.All(lines, l => Assert.Equal(10.0, l.StartPoint.DistanceTo(l.EndPoint), 9));
        }

        [Fact]
        public void AnInnerSquareAlongTheOuterEdge_GivesNoLineOfNoLength()
        {
            DxfHatch hatch = Lines();
            Square(hatch, 0, 0, 20, 20);
            Square(hatch, 0, 5, 10, 10);

            Assert.All(hatch.Explode().Cast<DxfLine>(), l => Assert.True(l.StartPoint.DistanceTo(l.EndPoint) > 1.0));
        }
    }
}
