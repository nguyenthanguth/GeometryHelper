using System;
using System.IO;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The width of an MTEXT line all of Hebrew or Arabic letters in a TrueType font, as AutoCAD 2021 gives its
    /// <c>ActualWidth</c>: by the pen, not the ink of its first and last letters. Windows' arial.ttf; without it a test asserts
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
        [InlineData(@"\U+05D0\U+05D1\U+05D2 ", 210.095)]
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
    }
}
