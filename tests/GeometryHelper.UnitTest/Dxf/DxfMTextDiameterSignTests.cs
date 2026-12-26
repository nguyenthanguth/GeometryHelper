using System;
using System.IO;
using System.Linq;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The %%c of an MTEXT in a font Windows links others to and that has no U+2205, as AutoCAD 2021 draws it: a sign of its
    /// own, inked from 10 to 80 at 100 and moving the pen 90. Windows' tahoma.ttf and arial.ttf; without them a test asserts nothing.
    /// </summary>
    public class DxfMTextDiameterSignTests
    {
        private static string Folder => Environment.GetFolderPath(Environment.SpecialFolder.Fonts);

        private static double Width(string font, string words)
        {
            var db = new DxfDatabase("AC1032") { FontSearchPath = Folder };
            db.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "A", FileName = font });
            var text = new DxfMText
            {
                Contents = words,
                TextHeight = 100.0,
                TextStyleName = "A",
            };
            db.ModelSpace.AppendEntity(text);
            return text.ActualWidth;
        }

        [Theory]
        [InlineData("tahoma.ttf", "%%c", 70.0)]
        [InlineData("tahoma.ttf", "%%c%%c", 160.0)]
        [InlineData("segoeui.ttf", "%%c", 70.0)]
        [InlineData("tahoma.ttf", "%%c1", 143.936)]
        [InlineData("tahoma.ttf", "1%%c", 139.906)]
        [InlineData("arial.ttf", "%%c", 97.817)]
        public void TheDiameterSignOfAnMText_IsAsAutoCadDrawsIt(string font, string words, double width)
        {
            if (!File.Exists(Path.Combine(Folder, font)))
            {
                return;
            }

            Assert.Equal(width, Width(font, words), 0.001);
        }

        [Fact]
        public void TheDiameterSignOfAnExplodedMText_IsATextsOwn()
        {
            if (!File.Exists(Path.Combine(Folder, "tahoma.ttf")))
            {
                return;
            }

            var db = new DxfDatabase("AC1032") { FontSearchPath = Folder };
            db.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "A", FileName = "tahoma.ttf" });
            var text = new DxfMText
            {
                Contents = "%%c20",
                TextHeight = 100.0,
                TextStyleName = "A",
            };
            db.ModelSpace.AppendEntity(text);

            DxfDBText word = text.Explode().OfType<DxfDBText>().Single();

            Assert.EndsWith("20", word.TextString, StringComparison.Ordinal);
            Assert.True(word.TextString == "%%c20" || word.TextString == "\u220520", word.TextString);
        }
    }
}
