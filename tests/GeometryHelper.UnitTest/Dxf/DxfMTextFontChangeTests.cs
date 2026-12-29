using System;
using System.IO;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The width of an MTEXT whose words change font (<c>\f</c>), as AutoCAD 2021 measures it: each letter in its own font,
    /// braces that change no height or width keeping nothing back. The font is written by the test: an A inked from -10 to 610
    /// with an advance of 600, and a text 7 high, 0.01 of a unit to the unit.
    /// </summary>
    public class DxfMTextFontChangeTests
    {
        private static double Width(string words)
        {
            string folder = Path.Combine(Path.GetTempPath(), "gh-change-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);

            try
            {
                File.WriteAllBytes(Path.Combine(folder, "gh.ttf"), TrueTypeFile.Font(TrueTypeFile.Letters()));
                var db = new DxfDatabase("AC1032") { FontSearchPath = folder };
                db.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "GH", FileName = "gh.ttf" });
                var text = new DxfMText
                {
                    Contents = words,
                    TextHeight = 7.0,
                    TextStyleName = "GH",
                };
                db.ModelSpace.AppendEntity(text);
                return text.ActualWidth;
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Theory]
        // Two letters: the right of the last, 6 and 6.1, less the left of the first, which is no less than nought.
        [InlineData(@"\fGH Test|b0|i0|c0|p34;AA")]
        [InlineData(@"A\fGH Test;A")]
        [InlineData(@"{\fGH Test|b0|i0;A}A")]
        [InlineData(@"A{\fGH Test;A}")]
        [InlineData(@"A{A}")]
        public void TheWordsOfAnotherFontAreMeasured(string words)
        {
            Assert.Equal(Width("AA"), Width(words), 9);
            Assert.True(Width(words) > 12.0);
        }

        // A height changed inside the words sets the letters after it on from the ink of those before (the second A from 6.1,
        // not from the pen at 6, or 12 and 12.2 for two heights), as AutoCAD 2021 gave arial "A\H2x;BC" 4 high 18.819 wide
        // (DxfMTextHeightStackSizeTests); until G53 these were not measured.
        [Theory]
        [InlineData(@"A{\H2x;A}")]
        [InlineData(@"{\H2x;A}A")]
        public void AHeightChangedInsideTheWords_IsMeasured(string words) => Assert.Equal(18.3, Width(words), 9);

        [Theory]
        [InlineData(@"\fNo Such Face;AA")]
        public void WhatAutoCadSetsOtherwiseIsNotMeasured(string words) => Assert.Equal(0.0, Width(words));
    }
}
