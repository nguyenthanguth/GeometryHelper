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

        // An MTEXT of Arial 9 high, hung at its top left; null on a machine that has no Arial.
        private static DxfMText Arial(string contents)
        {
            string fonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);

            if (!System.IO.File.Exists(System.IO.Path.Combine(fonts, "arial.ttf")))
            {
                return null;
            }

            var database = new DxfDatabase("AC1032") { FontSearchPath = fonts };
            var style = new DxfTextStyleTableRecord { Name = "ARIAL" };
            database.TextStyleTable.Add(style);
            style.Font = new DxfFontDescriptor("Arial", false, false, 0, 0);
            var text = new DxfMText();
            database.ModelSpace.AppendEntity(text);
            text.Location = GeoPoint3.Origin;
            text.TextHeight = 9.0;
            text.Width = 0.0;
            text.TextStyleName = "ARIAL";
            text.Contents = contents;
            return text;
        }

        // A run of another look begins where the last letter before it is inked to, where that is past the pen: Arial's A is
        // inked to 1370 units of its font and moves the pen 1366, its italic f far more.
        [Theory]
        [InlineData("{\\C1;A}i", 8.4045, 10.3445)]
        [InlineData("{\\C1;A}{\\C2;A}i", 16.809, 18.749)]
        [InlineData("\\T0.75;{\\C1;A}i", 7.0171, 7.852)]
        [InlineData("\\fArial|b0|i1;{\\C1;f}i", 4.5553, 7.9195)]
        [InlineData("{\\C1;y}i", -1.0, -1.0)]
        public void ARunAfterALetterInkedPastItsPen_BeginsAtTheInk(string contents, double x, double width)
        {
            DxfMText text = Arial(contents);

            if (text == null)
            {
                return;
            }

            DxfDBText last = text.Explode().OfType<DxfDBText>().Last();

            if (x < 0.0)
            {
                // Arial's y is not inked past its pen: the i stands where it stands in one run.
                double plain = Arial("yi").ActualWidth;
                Assert.InRange(text.ActualWidth, plain - 1e-9, plain + 1e-9);
                return;
            }

            Assert.InRange(last.Position.X, x - 2e-4, x + 2e-4);
            Assert.InRange(text.ActualWidth, width - 2e-4, width + 2e-4);
        }

        // Tracked close, the first letter of a run is measured by the box of its two sides, a space before it or not.
        [Theory]
        [InlineData(" i", 2.9407)]
        [InlineData("  i", 5.0464)]
        [InlineData("{\\C1; }i", 2.9407)]
        [InlineData("{\\C1;A }i", 9.9393)]
        public void ANarrowLetterThatBeginsARun_IsMeasuredByBothItsSides(string words, double width)
        {
            DxfMText text = Arial("\\T0.75;" + words);

            if (text == null)
            {
                return;
            }

            Assert.InRange(text.ActualWidth, width - 2e-4, width + 2e-4);
        }
    }
}
