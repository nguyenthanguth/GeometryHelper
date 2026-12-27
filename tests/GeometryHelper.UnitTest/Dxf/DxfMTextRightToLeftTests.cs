using System;
using System.IO;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The width of an MTEXT line of Hebrew or Arabic letters in a TrueType font, alone or beside Latin, as AutoCAD 2021 gives
    /// its <c>ActualWidth</c>: an end of such letters by the pen, not the ink of the letter there. Windows' arial.ttf; without it a test asserts
    /// nothing.
    /// </summary>
    public class DxfMTextRightToLeftTests
    {
        private static string Folder => Environment.GetFolderPath(Environment.SpecialFolder.Fonts);

        [Theory]
        [InlineData(@"\U+05D0\U+05D1\U+05D2", 210.095)]
        [InlineData(@"\U+05D0 \U+05D1", 193.179)]
        [InlineData(@"\U+05E9", 96.999)]
        [InlineData(@"\U+0627\U+0627", 57.844)]
        [InlineData(@"\U+0628\U+0628\U+0628", 298.977)]
        [InlineData(@"\U+0661\U+0662", 146.930)]
        // The spaces after the last letter are counted, those of the same look alone.
        [InlineData(@"\U+05D0\U+05D1\U+05D2 ", 248.909)]
        [InlineData(@"\U+05D0\U+05D1\U+05D2  ", 287.722)]
        [InlineData(@"{\C1;\U+05D0\U+05D1\U+05D2} ", 210.095)]
        [InlineData(@"{\C1;\U+05D0\U+05D1\U+05D2 }", 248.909)]
        // Each end of a line that is of Hebrew or Arabic is taken by the pen, the other by its ink.
        [InlineData(@"abc \U+05D0\U+05D1\U+05D2", 469.100)]
        [InlineData(@"\U+05D0\U+05D1\U+05D2 abc", 472.851)]
        [InlineData(@"abc \U+05D0\U+05D1\U+05D2 ", 507.913)]
        [InlineData(@"\U+05D0, \U+05D1", 231.992)]
        [InlineData(@"\U+05D0\U+05D1\U+05D2.", 236.767)]
        [InlineData(@"12 \U+05D0\U+05D1", 333.356)]
        // A letter inked past its pen sets the Hebrew after it on from its ink.
        [InlineData(@"A\U+05D0", 172.033)]
        // A presentation form of Hebrew is measured by its ink; a space after a mark leaves the mark's ink out.
        [InlineData(@"\U+FB1D", 13.302)]
        [InlineData(@"\U+05D0\U+05C1 ", 117.462)]
        // A mark inked past the pen.
        [InlineData(@"\U+05D0\U+05B8", 106.071)]
        [InlineData(@"\U+0628\U+064E", 127.763)]
        public void ALineOfHebrewOrArabic_IsAsWideAsItsPenMoves(string words, double width)
        {
            if (!File.Exists(Path.Combine(Folder, "arial.ttf")))
            {
                return;
            }

            var db = new DxfDatabase("AC1032") { FontSearchPath = Folder };
            db.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "A", FileName = "arial.ttf" });
            var text = new DxfMText
            {
                Contents = words,
                TextHeight = 100.0,
                TextStyleName = "A",
            };
            db.ModelSpace.AppendEntity(text);

            Assert.Equal(width, text.ActualWidth, 0.001);
        }

        [Theory]
        // AutoCAD 2021 does not break a line after Hebrew before Latin or a number, at any width.
        [InlineData(@"\U+05D0\U+05D1\U+05D2 abc", 250, 472.851, 101.637)]
        [InlineData(@"\U+05D0\U+05D1\U+05D2 12", 250, 396.930, 100.409)]
        [InlineData(@"abc \U+05D0\U+05D1\U+05D2 abc \U+05D0\U+05D1\U+05D2", 700, 472.851, 433.333)]
        [InlineData(@"\U+05D0\U+05D1\U+05D2 \U+05D0\U+05D1\U+05D2", 420, 248.909, 266.667)]
        public void AWrappedLineOfBothDirections_BreaksWhereAutoCadBreaksIt(
            string words,
            double box,
            double width,
            double height
        )
        {
            if (!File.Exists(Path.Combine(Folder, "arial.ttf")))
            {
                return;
            }

            var db = new DxfDatabase("AC1032") { FontSearchPath = Folder };
            db.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "A", FileName = "arial.ttf" });
            var text = new DxfMText
            {
                Contents = words,
                TextHeight = 100.0,
                TextStyleName = "A",
                Width = box,
            };
            db.ModelSpace.AppendEntity(text);

            Assert.Equal(width, text.ActualWidth, 0.01);
            // The height within a letter's foot: the library counts a space between two runs, 0.07 at 100.
            Assert.Equal(height, text.ActualHeight, 0.1);
        }
    }
}
