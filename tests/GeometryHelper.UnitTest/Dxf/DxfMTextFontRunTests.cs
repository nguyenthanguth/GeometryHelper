using System;
using System.IO;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Runs of an MTEXT that <c>\f</c> names a font for, as AutoCAD 2021 lays them out: a change of font begins a run, which
    /// starts where the ink of the letters before it ends where that is past their pen, as an italic letter's is.
    /// </summary>
    public class DxfMTextFontRunTests
    {
        // Arial 9 high; null on a machine that has not the fonts.
        private static DxfMText Arial(string contents)
        {
            string fonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);

            if (!File.Exists(Path.Combine(fonts, "arial.ttf")) || !File.Exists(Path.Combine(fonts, "calibri.ttf")))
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
            text.Attachment = DxfAttachmentPoint.TopLeft;
            text.TextStyleName = "ARIAL";
            text.Contents = contents;
            return text;
        }

        [Theory]
        [InlineData(@"{\fArial|b0|i1;f}T", 11.983629, 2)]
        [InlineData(@"{\fCalibri|b0|i0;BiA}{\fArial|b0|i1;i}{\fCalibri|b0|i0;a}", 27.096564, 3)]
        // The style's own font named again is no change of font.
        [InlineData(@"{\fArial|b0|i0;f}T", 10.804911, 1)]
        public void ARunOfAnotherFont_IsPlacedAndExplodedAsAutoCadHasIt(string contents, double width, int pieces)
        {
            DxfMText text = Arial(contents);

            if (text == null)
            {
                return;
            }

            Assert.InRange(text.ActualWidth, width - 2e-3, width + 2e-3);
            Assert.Equal(pieces, text.Explode().OfType<DxfDBText>().Count());
        }
    }
}
