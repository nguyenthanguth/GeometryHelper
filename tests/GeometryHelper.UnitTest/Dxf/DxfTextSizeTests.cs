using System.Text.RegularExpressions;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The height new texts are given where a file gives no <c>$TEXTSIZE</c>: as AutoCAD 2021 opens it, the current text
    /// style's last height (group 42), else 0.2.
    /// </summary>
    public class DxfTextSizeTests
    {
        [Fact]
        public void ANewDrawingGivesTheHeightOfItsStandardStyle()
        {
            var db = new DxfDatabase("AC1015");

            Assert.Equal(2.5, db.Textsize);
            Assert.Equal(2.5, DxfDatabase.Parse(db.ToText()).Textsize);
        }

        [Fact]
        public void AFileThatGivesNoneReadsTheCurrentStylesLastHeight()
        {
            var db = new DxfDatabase("AC1032");
            db.TextStyleTable["Standard"].PriorSize = 7.0;

            // Setting it on the current style writes $TEXTSIZE too: the file is read without that.
            var written = new Regex(@"[ \t]*9\r?\n\$TEXTSIZE\r?\n[ \t]*40\r?\n[^\r\n]*\r?\n");
            string text = db.ToText();
            Assert.Matches(written, text);

            Assert.Equal(7.0, DxfDatabase.Parse(written.Replace(text, string.Empty)).Textsize);
        }

        [Fact]
        public void AFileThatGivesNoneAndNoStyleHeightReadsPointTwo()
        {
            var db = DxfDatabase.Parse("0\r\nSECTION\r\n2\r\nENTITIES\r\n0\r\nENDSEC\r\n0\r\nEOF\r\n");

            Assert.Equal(0.2, db.Textsize);
        }
    }
}
