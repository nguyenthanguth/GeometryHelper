using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// An MTEXT whose letters are tracked close (\T below 1) in a TrueType font: where its first letter is narrower than what
    /// the tracking takes off it, AutoCAD 2021 draws the line from the right of that letter, not from its ink. The places are
    /// those of the TEXT its EXPLODE made, Arial 9 high.
    /// </summary>
    public class DxfMTextTrackedCloseTests
    {
        [Theory]
        [InlineData("i", DxfAttachmentPoint.TopLeft, -0.5525)]
        [InlineData("llll", DxfAttachmentPoint.TopLeft, -0.5218)]
        [InlineData(".i.", DxfAttachmentPoint.TopLeft, -1.0130)]
        [InlineData("BBBB", DxfAttachmentPoint.TopLeft, -0.9209)]
        [InlineData("i", DxfAttachmentPoint.TopRight, -0.8349)]
        public void ALineOfNarrowLetters_IsDrawnWhereAutoCadDrawsIt(string words, DxfAttachmentPoint at, double x)
        {
            string arial = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Fonts),
                "arial.ttf"
            );

            if (!System.IO.File.Exists(arial))
            {
                return;
            }

            var database = new DxfDatabase("AC1032")
            {
                FontSearchPath = Environment.GetFolderPath(Environment.SpecialFolder.Fonts),
            };
            var style = new DxfTextStyleTableRecord { Name = "ARIAL" };
            database.TextStyleTable.Add(style);
            style.Font = new DxfFontDescriptor("Arial", false, false, 0, 0);
            var text = new DxfMText();
            database.ModelSpace.AppendEntity(text);
            text.Location = GeoPoint3.Origin;
            text.TextHeight = 9.0;
            text.Width = 0.0;
            text.Attachment = at;
            text.TextStyleName = "ARIAL";
            text.Contents = "\\T0.75;" + words;

            DxfDBText drawn = text.Explode().OfType<DxfDBText>().Single();

            Assert.InRange(drawn.Position.X, x - 2e-4, x + 2e-4);
        }
    }
}
