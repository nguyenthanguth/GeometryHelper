using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>The colours of a new gradient: its first is AutoCAD's index colour 5, not the true colour of the same blue.</summary>
    public class DxfHatchNewGradientTests
    {
        [Fact]
        public void TheBlueOfANewGradient_IsTheIndexColourFive_AsAutoCadWritesIt()
        {
            var db = new DxfDatabase("AC1032");
            var hatch = new DxfHatch();
            db.ModelSpace.AppendEntity(hatch);
            hatch.SetGradient(DxfGradientPatternType.PreDefinedGradient, "LINEAR");

            DxfGradientColor[] colours = hatch.GetGradientColors();

            Assert.True(colours[0].Color.IsByAci);
            Assert.Equal(5, colours[0].Color.ColorIndex);
            Assert.False(colours[1].Color.IsByAci);

            // Index colours given are kept as such through SetGradient again.
            hatch.SetGradientColors(
                new[] { new DxfGradientColor(DxfColor.OfIndex(1), 0f), new DxfGradientColor(DxfColor.OfIndex(30), 1f) }
            );
            hatch.SetGradient(DxfGradientPatternType.PreDefinedGradient, "CYLINDER");
            colours = hatch.GetGradientColors();
            Assert.Equal(1, colours[0].Color.ColorIndex);
            Assert.Equal(30, colours[1].Color.ColorIndex);
            Assert.True(colours[1].Color.IsByAci);
        }
    }
}
