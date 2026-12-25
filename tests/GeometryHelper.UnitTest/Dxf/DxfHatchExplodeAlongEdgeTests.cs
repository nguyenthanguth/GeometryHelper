using System;
using System.Globalization;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A pattern line that runs along an edge of a loop for a part of its way, as AutoCAD 2021's EXPLODE gives it: nothing of
    /// it is drawn along the edge, the top of a hole and the slit of a loop that runs back on itself too.
    /// </summary>
    public class DxfHatchExplodeAlongEdgeTests
    {
        // Lines along the x axis 5 apart over the loops given, each "x,y x,y ..."; the lines drawn, "x1,y x2,y; ...".
        [Theory]
        [InlineData(
            "0,0 30,0 30,20 0,20|5,5 15,5 15,15 5,15",
            "0,5 5,5; 15,5 30,5; 0,10 5,10; 15,10 30,10; 0,15 5,15; 15,15 30,15"
        )]
        [InlineData("0,0 30,0 30,20 0,20 0,10 15,10 0,10", "0,5 30,5; 15,10 30,10; 0,15 30,15")]
        [InlineData("0,0 30,0 30,10 15,10 30,10 30,20 0,20", "0,5 30,5; 0,10 15,10; 0,15 30,15")]
        [InlineData("0,0 30,0 30,20 0,20 0,10 5,10 20,10 5,10 0,10", "0,5 30,5; 20,10 30,10; 0,15 30,15")]
        [InlineData("0,0 30,0 30,20 0,20 0,10 15,10 15,15 15,10 0,10", "0,5 30,5; 15,10 30,10; 0,15 30,15")]
        [InlineData("0,0 30,0 30,10 15,10 15,20 0,20", "0,5 30,5; 0,10 15,10; 0,15 15,15")]
        [InlineData(
            "0,0 30,0 30,20 0,20|5,5 15,5 15,10 25,10 15,10 15,15 5,15",
            "0,5 5,5; 15,5 30,5; 0,10 5,10; 25,10 30,10; 0,15 5,15; 15,15 30,15"
        )]
        public void NothingIsDrawnAlongAnEdge(string loops, string expected) => Drawn(loops, 5, expected);

        // A pattern line that crosses a slit is cut there; one through the end of it is not.
        [Theory]
        [InlineData(
            "0,0 30,0 30,20 15,20 15,2 15,20 0,20",
            "0,4 15,4; 15,4 30,4; 0,8 15,8; 15,8 30,8; 0,12 15,12; 15,12 30,12; 0,16 15,16; 15,16 30,16"
        )]
        [InlineData(
            "0,0 30,0 30,20 15,20 15,4 15,20 0,20",
            "0,4 30,4; 0,8 15,8; 15,8 30,8; 0,12 15,12; 15,12 30,12; 0,16 15,16; 15,16 30,16"
        )]
        [InlineData(
            "0,0 30,0 30,20 0,20 0,0 12,12 0,0",
            "0,4 4,4; 4,4 30,4; 0,8 8,8; 8,8 30,8; 0,12 30,12; 0,16 30,16"
        )]
        [InlineData(
            "0,0 30,0 30,20 15,20 15,2 15,10 15,20 0,20",
            "0,4 15,4; 15,4 30,4; 0,8 15,8; 15,8 30,8; 0,12 15,12; 15,12 30,12; 0,16 15,16; 15,16 30,16"
        )]
        public void ALineIsCutWhereItCrossesASlit(string loop, string expected) => Drawn(loop, 4, expected);

        private static void Drawn(string loops, double apart, string expected)
        {
            var hatch = new DxfHatch();
            hatch.SetHatchPattern(DxfHatchPatternType.UserDefined, "_USER");
            hatch.PatternSpace = apart;

            foreach (string loop in loops.Split('|'))
            {
                hatch.AppendLoop(DxfHatchLoopTypes.External, loop.Split(' ').Select(Point).ToArray(), null);
            }

            string[] drawn = hatch
                .Explode()
                .Cast<DxfLine>()
                .OrderBy(l => Math.Round(l.StartPoint.Y, 6))
                .ThenBy(l => Math.Min(l.StartPoint.X, l.EndPoint.X))
                .Select(l => Text(l.StartPoint) + " " + Text(l.EndPoint))
                .ToArray();

            Assert.Equal(expected.Split(new[] { "; " }, StringSplitOptions.None), drawn);
        }

        private static GeoPoint2 Point(string text)
        {
            double[] of = text.Split(',').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
            return new GeoPoint2(of[0], of[1]);
        }

        private static string Text(GeoPoint3 p) =>
            Math.Round(p.X, 6).ToString(CultureInfo.InvariantCulture)
            + ","
            + Math.Round(p.Y, 6).ToString(CultureInfo.InvariantCulture);
    }
}
