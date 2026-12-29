using System;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The size of an MTEXT of a TrueType style whose words change their height (<c>\H</c>) or hold a stack (<c>\S</c>): it
    /// measured 0 by 0. The expected sizes are groups 42 and 43 AutoCAD 2021 gave the same MTEXT, 2 high in arial.ttf, in its
    /// console. Windows' arial.ttf; without it a test asserts nothing.
    /// </summary>
    public class DxfMTextHeightStackSizeTests
    {
        [Theory]
        [InlineData(@"{\H4;big}", 0, 6.71759891, 5.17598909)]
        [InlineData(@"{\H0.5x;small}", 0, 3.11869031, 1.01637108)]
        [InlineData(@"Big \H0.5x;small", 0, 7.77148704, 2.58799454)]
        [InlineData(@"one\P\H0.5x;two", 0, 4.45293315, 4.34970441)]
        [InlineData(@"a\P{\H5;b}\Pc", 0, 3.14120055, 12.69940882)]
        [InlineData(@"{\H2x;{\H0.5x;a}b}", 0, 4.33151432, 4.06548431)]
        [InlineData(@"Hello {\H4;big} x", 15, 14.00272851, 8.0)]
        [InlineData(@"\S1/2;", 0, 1.32469304, 4.68303774)]
        [InlineData(@"\S1#2;", 0, 2.72805821, 4.01637108)]
        [InlineData(@"\S+0.1^-0.2;", 0, 4.84720327, 4.75125057)]
        [InlineData(@"{\H2x;\S1/2;}", 0, 2.64938608, 9.36607549)]
        [InlineData(@"\S1/2;\Psecond", 0, 8.72169168, 7.38244657)]
        public void ItsSizeIsAutoCads(string contents, double wrap, double width, double height)
        {
            DxfMText text = Text(contents, wrap);

            if (text == null)
            {
                return;
            }

            Assert.Equal(width, text.ActualWidth, 2);
            Assert.Equal(height, text.ActualHeight, 2);
            Assert.Equal(height, text.GeometricExtents.Max.Y - text.GeometricExtents.Min.Y, 2);
        }

        [Fact]
        public void TheLettersAfterAChangeOfHeight_AreSetOnFromTheInkOfThoseBefore()
        {
            DxfMText text = Text(@"A\H2x;BC", 0);

            if (text == null)
            {
                return;
            }

            text.TextHeight = 4;
            Assert.Equal(18.819, text.ActualWidth, 3);
        }

        // AutoCAD 2021 counts the height of a group with no letter, and boxes a stack with nothing above its line otherwise:
        // neither is measured, and none is measured wrong.
        [Theory]
        [InlineData(@"{\H4;}t")]
        [InlineData(@"a\S^2;")]
        public void WhatIsNotMeasuredAsAutoCadDoes_IsNotMeasured(string contents)
        {
            DxfMText text = Text(contents, 0);

            if (text != null)
            {
                Assert.Equal(0.0, text.ActualHeight);
            }
        }

        // Of an SHX font the stacks laid out are not AutoCAD's size (romans.shx "\S1#2;" 6 high: 7.43 wide, 9.71 laid), so
        // what the file says stands: nought of an MTEXT made here. AutoCAD's romans.shx; without it a test asserts nothing.
        [Theory]
        [InlineData(@"\S1#2;")]
        [InlineData(@"5'-6\S1/4;")]
        public void AStackOfAnShxFont_IsNotMeasured(string contents)
        {
            const string fonts = @"D:\Autodesk\AutoCAD\AutoCAD 2021\Fonts";

            if (!System.IO.File.Exists(System.IO.Path.Combine(fonts, "romans.shx")))
            {
                return;
            }

            var drawing = new DxfDatabase("AC1032") { FontSearchPath = fonts };
            drawing.TextStyleTable["Standard"].FileName = "romans.shx";
            var text = new DxfMText { Contents = contents, TextHeight = 2 };
            drawing.ModelSpace.AppendEntity(text);

            Assert.Equal(0.0, text.ActualWidth);
        }

        private static DxfMText Text(string contents, double wrap)
        {
            string folder = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);

            if (!System.IO.File.Exists(System.IO.Path.Combine(folder, "arial.ttf")))
            {
                return null;
            }

            var drawing = new DxfDatabase("AC1032") { FontSearchPath = folder };
            drawing.TextStyleTable["Standard"].FileName = "arial.ttf";
            var text = new DxfMText
            {
                Contents = contents,
                TextHeight = 2,
                Width = wrap,
            };
            drawing.ModelSpace.AppendEntity(text);
            return text;
        }
    }
}
