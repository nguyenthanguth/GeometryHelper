using System;
using System.IO;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The typeface a text style takes from its TrueType file, as AutoCAD 2021 sets it with the style's <c>FileName</c>
    /// (probed in accoreconsole on the fonts of Windows).
    /// </summary>
    public class DxfTextStyleTypefaceTests
    {
        private static DxfDatabase Drawing()
        {
            var db = new DxfDatabase("AC1032");
            db.FontSearchPath = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            return db;
        }

        [Theory]
        [InlineData("arial.ttf", "Arial", false, false, 0, 34)]
        [InlineData("arialbd.ttf", "Arial", true, false, 0, 34)]
        [InlineData("arialbi.ttf", "Arial", true, true, 0, 34)]
        [InlineData("times.ttf", "Times New Roman", false, false, 0, 18)]
        [InlineData("cour.ttf", "Courier New", false, false, 0, 49)]
        [InlineData("consola.ttf", "Consolas", false, false, 0, 49)]
        [InlineData("symbol.ttf", "Symbol", false, false, 2, 18)]
        [InlineData("wingding.ttf", "Wingdings", false, false, 2, 2)]
        [InlineData("ariblk.ttf", "Arial Black", true, false, 0, 34)]
        public void ATrueTypeFile_GivesTheStyleItsTypeface(
            string file,
            string face,
            bool bold,
            bool italic,
            int characters,
            int pitch
        )
        {
            var wanted = new DxfFontDescriptor(face, bold, italic, characters, pitch);
            DxfDatabase db = Drawing();

            // Made in code and added, and given to a style of the drawing.
            db.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "A", FileName = file });
            db.TextStyleTable["Standard"].FileName = file;

            Assert.Equal(wanted, db.TextStyleTable["A"].Font);
            Assert.Equal(wanted, db.TextStyleTable["Standard"].Font);
            var stream = new MemoryStream();
            db.Save(stream);
            Assert.Equal(wanted, DxfDatabase.Open(new MemoryStream(stream.ToArray())).TextStyleTable["A"].Font);
        }

        [Theory]
        [InlineData("nosuchfont.ttf")]
        [InlineData("arial")]
        [InlineData("romans.shx")]
        public void AFileNotFoundOrNoTrueType_LeavesNoTypeface(string file)
        {
            DxfDatabase db = Drawing();
            db.TextStyleTable["Standard"].FileName = "times.ttf";
            db.TextStyleTable["Standard"].FileName = file;

            Assert.Equal(string.Empty, db.TextStyleTable["Standard"].Font.TypeFace);
        }

        // The face the typeface now names is the one the words were measured in before it was named.
        [Theory]
        [InlineData("arial.ttf")]
        [InlineData("arialbd.ttf")]
        [InlineData("ariblk.ttf")]
        [InlineData("times.ttf")]
        public void TheStylesWords_AreMeasuredInItsFile(string file)
        {
            DxfDatabase db = Drawing();
            db.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "A", FileName = file });
            var text = new DxfMText
            {
                Contents = "ABCD words",
                TextHeight = 2.5,
                TextStyleName = "A",
            };
            db.ModelSpace.AppendEntity(text);
            double named = text.ActualWidth;
            db.TextStyleTable["A"].Font = new DxfFontDescriptor(string.Empty, false, false, 0, 0);

            Assert.True(named > 1.0);
            Assert.Equal(text.ActualWidth, named, 9);
        }
    }
}
