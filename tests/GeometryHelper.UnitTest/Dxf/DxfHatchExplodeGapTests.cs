using System;
using System.Globalization;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The pattern line across a narrow gap between two holes, or two edges of one loop, as AutoCAD 2021's EXPLODE gives it:
    /// drawn however narrow the gap, down to the noise of its coordinates.
    /// </summary>
    public class DxfHatchExplodeGapTests
    {
        [Theory]
        [InlineData(0.0, 1E-9)]
        [InlineData(0.0, 1E-7)]
        [InlineData(0.0, 1E-5)]
        [InlineData(0.0, 1E-3)]
        [InlineData(1E6, 3E-10)]
        [InlineData(1E8, 3E-8)]
        public void TwoHolesAGapApart_HaveTheLineAcrossTheGap(double offset, double gap)
        {
            double[] widths = Widths(offset, "0,0 30,0 30,20 0,20", "5,5 15,5 15,15 5,15", "R,5 25,5 25,15 R,15", gap);

            // Three lines, y = 5, 10 and 15, each in three parts: beside the holes and between them.
            Assert.Equal(9, widths.Length);
            Assert.Equal(3, widths.Count(w => w < 1.0));
            Assert.All(widths.Where(w => w < 1.0), w => Assert.InRange(w, gap / 2.0, gap * 2.0));
        }

        [Theory]
        [InlineData(1E-9)]
        [InlineData(1E-3)]
        public void ANotchAGapWide_HasTheLineAcrossIt(double gap) =>
            Assert.Equal(6, Widths(0.0, "0,0 30,0 30,20 R,20 R,2 15,2 15,20 0,20", null, null, gap).Length);

        [Fact]
        public void TwoHolesThatShareAnEdge_HaveNoLineOfNoLength() =>
            Assert.Equal(
                6,
                Widths(0.0, "0,0 30,0 30,20 0,20", "5,5 15,5 15,15 5,15", "R,5 25,5 25,15 R,15", 0.0).Length
            );

        // The widths of the parts drawn by lines along the x axis 5 apart; "R" in a loop stands for x = 15 + gap.
        private static double[] Widths(double offset, string outer, string one, string other, double gap)
        {
            var hatch = new DxfHatch();
            hatch.SetHatchPattern(DxfHatchPatternType.UserDefined, "_USER");
            hatch.PatternSpace = 5;

            foreach (string loop in new[] { outer, one, other }.OfType<string>())
            {
                GeoPoint2[] points = loop.Split(' ').Select(p => Point(p, offset, gap)).ToArray();
                hatch.AppendLoop(DxfHatchLoopTypes.External, points, null);
            }

            return hatch.Explode().Cast<DxfLine>().Select(l => Math.Abs(l.EndPoint.X - l.StartPoint.X)).ToArray();
        }

        private static GeoPoint2 Point(string text, double offset, double gap)
        {
            string[] parts = text.Split(',');
            double x = parts[0] == "R" ? 15.0 + gap : double.Parse(parts[0], CultureInfo.InvariantCulture);
            return new GeoPoint2(x + offset, double.Parse(parts[1], CultureInfo.InvariantCulture) + offset);
        }
    }
}
