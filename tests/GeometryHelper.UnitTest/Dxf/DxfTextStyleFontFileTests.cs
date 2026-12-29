using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Another font file takes the typeface of a text style, as AutoCAD 2021's <c>FileName</c> does: with the typeface left,
    /// AutoCAD draws it in place of the file.
    /// </summary>
    public class DxfTextStyleFontFileTests
    {
        private static DxfTextStyleTableRecord Arial(bool inADrawing)
        {
            var style = new DxfTextStyleTableRecord { Name = "A", FileName = "arial.ttf" };

            if (inADrawing)
            {
                new DxfDatabase("AC1032").TextStyleTable.Add(style);
            }

            style.Font = new DxfFontDescriptor("Arial", false, false, 0, 34);
            return style;
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AnotherFile_TakesTheTypeface(bool inADrawing)
        {
            DxfTextStyleTableRecord style = Arial(inADrawing);
            style.FileName = "romans.shx";
            Assert.Equal(string.Empty, style.Font.TypeFace);
            Assert.Equal("romans.shx", style.FileName);
        }

        [Theory]
        [InlineData("arial.ttf")]
        [InlineData("ARIAL.TTF")]
        public void TheSameFile_LeavesIt(string file)
        {
            DxfTextStyleTableRecord style = Arial(true);
            style.FileName = file;
            Assert.Equal("Arial", style.Font.TypeFace);
        }
    }
}
