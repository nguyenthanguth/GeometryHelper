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
        // A letter inked past its pen sets the sign on from its ink, as a run of another look.
        [InlineData("tahoma.ttf", "A%%c", 163.143)]
        [InlineData("tahoma.ttf", "f%%c", 126.676)]
        // Tracked, the sign is spread by its own average width, not the font's.
        [InlineData("tahoma.ttf", @"\T2;%%c", 145.833)]
        [InlineData("segoeui.ttf", @"\T1.25;%%c", 88.939)]
        [InlineData("tahoma.ttf", @"\T0.75;%%c%%c", 122.121)]
        // A font the words name, and the sign of its bold and italic faces.
        [InlineData("tahoma.ttf", @"{\fTahoma|b0|i0;%%c}", 70.0)]
        [InlineData("tahoma.ttf", @"{\fTahoma|b1|i0;%%c}", 70.990)]
        [InlineData("tahoma.ttf", @"{\fTahoma|b1|i0;%%cA}", 174.020)]
        [InlineData("tahoma.ttf", @"{\fTahoma|b1|i0;\T2;%%c%%c}", 310.345)]
        [InlineData("segoeui.ttf", @"{\fSegoe UI|b0|i1;%%cA}", 152.008)]
        [InlineData("segoeui.ttf", @"{\fSegoe UI|b0|i1;%%c%%c}", 163.182)]
        [InlineData("segoeui.ttf", @"{\fSegoe UI|b0|i1;\T2;%%c%%c}", 295.152)]
        [InlineData("segoeui.ttf", @"{\fSegoe UI|b1|i1;%%c%%c}", 163.268)]
        [InlineData("segoeui.ttf", @"{\fSegoe UI|b1|i1;\T2;%%c%%c}", 294.003)]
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
