using System;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A line of MTEXT exactly as wide as the width stays one line, and one a hair wider than the width moves down, as
    /// AutoCAD 2021 has it: it was asked for the least width of one line by halving, and that width is the line's own, to the
    /// last bit of a double.
    /// </summary>
    public class DxfMTextWidthEdgeTests
    {
        private static DxfMText Text(string contents, double height)
        {
            var db = new DxfDatabase("AC1032")
            {
                FontSearchPath = Environment.GetFolderPath(Environment.SpecialFolder.Fonts),
            };
            var style = new DxfTextStyleTableRecord { Name = "A", FileName = "arial.ttf" };
            db.TextStyleTable.Add(style);
            var text = new DxfMText
            {
                TextStyle = style,
                TextHeight = height,
                Contents = contents,
            };
            db.ModelSpace.AppendEntity(text);
            return text;
        }

        // The least width AutoCAD 2021 kept each on one line at, in Arial.
        [Theory]
        [InlineData("abc def", 2.5, 11.45804911323329)]
        [InlineData("H H t", 2.5, 7.8683492496589365)]
        [InlineData("Wall panel V A", 2.5, 22.910982264665762)]
        [InlineData("abc def", 100.0, 458.32196452933152)]
        [InlineData("Wall panel V A", 100.0, 916.43929058663036)]
        public void AWidthOfTheLineItself_KeepsOneLine_AndOneAHairNarrower_Wraps(
            string contents,
            double height,
            double width
        )
        {
            DxfMText text = Text(contents, height);
            text.Width = 0;
            double one = text.ActualHeight;

            text.Width = width;
            Assert.Equal(one, text.ActualHeight, 9);

            text.Width = BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(width) - 4);
            Assert.True(text.ActualHeight > one * 1.2, "one line at a width narrower than the line");
        }

        [Fact]
        public void AColumnExactlyAsHighAsItsLines_KeepsThemAll_AndOneAHairLower_MovesOne()
        {
            DxfMText text = Text(@"aa\Pbb\Pcc", 10);
            text.Width = 0;
            double all = text.ActualHeight;
            text.SetStaticColumns(80, 10, 3);

            text.Height = all;
            Assert.Equal(all, text.ActualHeight, 9);

            text.Height = all * (1 - 1E-9);
            Assert.True(text.ActualHeight < all - 5, "all three lines in a column too low for them");
        }

        [Fact]
        public void AnEmptyMTextInThreeStaticColumns_IsAsWideAsTheyAre_AndAsHighAsALine()
        {
            // AutoCAD 2021: 260 by 10, three columns 80 wide and two gutters of 10, the text 10 high.
            DxfMText text = Text(string.Empty, 10);
            text.SetStaticColumns(80, 10, 3);
            text.Height = 1000;

            Assert.Equal(260.0, text.ActualWidth, 9);
            Assert.Equal(10.0, text.ActualHeight, 9);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AnEmptyMTextInDynamicColumns_IsAsHighAsALine(bool automatic)
        {
            // AutoCAD 2021: 0 by 10, the text 10 high.
            DxfMText text = Text(string.Empty, 10);
            text.SetDynamicColumns(80, 10, automatic);
            text.Height = 1000;

            Assert.Equal(0.0, text.ActualWidth, 9);
            Assert.Equal(10.0, text.ActualHeight, 9);
        }
    }
}
