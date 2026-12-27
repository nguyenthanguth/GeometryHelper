using System;
using System.IO;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The letters of a TEXT its TrueType font has not, taken from a font Windows links to the font's family, as AutoCAD 2021
    /// takes them: the diameter sign of %%c in tahoma.ttf is MS UI Gothic's, half an em wide and 112 of its 256 units high,
    /// where arial.ttf, of no list of linked fonts, takes its Ø. The font is written by the test under the family's name, an
    /// em of 1000 and an A 700 high; the linked font is Windows' own, and a test without it asserts nothing.
    /// </summary>
    public class DxfLinkedFontTests
    {
        private static bool Linked =>
            File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "msgothic.ttc"));

        private static void In(string family, Action<DxfDatabase> test, int style = 0)
        {
            string folder = Path.Combine(Path.GetTempPath(), "gh-linked-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);

            try
            {
                File.WriteAllBytes(
                    Path.Combine(folder, "gh.ttf"),
                    TrueTypeFile.Font(TrueTypeFile.Letters(), family, style)
                );
                var db = new DxfDatabase("AC1032") { FontSearchPath = folder };
                db.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "GH", FileName = "gh.ttf" });
                test(db);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        private static DxfDBText Text(DxfDatabase db, string words)
        {
            var text = new DxfDBText
            {
                TextString = words,
                Height = 7.0,
                TextStyleName = "GH",
            };
            db.ModelSpace.AppendEntity(text);
            return text;
        }

        [Theory]
        [InlineData("%%c")]
        [InlineData("\u2205")]
        public void ATextTakesTheDiameterSignFromTheFontLinkedToItsFamily(string words)
        {
            if (!Linked)
            {
                return;
            }

            In("Tahoma", db =>
            {
                // Half an em of 1000 wide, 112 of 256 of it high, and a text 7 high is 0.01 of a unit to the unit.
                var box = Text(db, words).GeometricExtents;
                Assert.Equal(0.0, box.Min.X, 9);
                Assert.Equal(5.0, box.Max.X, 9);
                Assert.Equal(4.375, box.Max.Y, 9);
            });
        }

        [Fact]
        public void TheLinkedFaceOfALetterIsTheOneATextMeasuresItBy()
        {
            if (!Linked)
            {
                return;
            }

            // MS UI Gothic has 256 units to its em: 1000 of the test's font to them.
            DxfTrueTypeFont font = DxfTrueTypeFont.Read(TrueTypeFile.Font(TrueTypeFile.Letters(), "Tahoma", 0));
            DxfTrueTypeFont face = font.LinkedTextFaceOf(0x2205, out double size);
            Assert.Equal("MS UI Gothic", face.TypeFace);
            Assert.Equal(1000.0 / 256.0, size, 12);
            Assert.NotEmpty(face.OutlineOf(0x2205));

            // Its own letter, and a family with no list.
            Assert.Null(font.LinkedTextFaceOf('A', out _));
            DxfTrueTypeFont other = DxfTrueTypeFont.Read(TrueTypeFile.Font(TrueTypeFile.Letters(), "GH Test", 0));
            Assert.Null(other.LinkedTextFaceOf(0x2205, out _));
        }

        [Fact]
        public void ATextOfAFamilyWithNoLinkedFontTakesItsSlashedO()
        {
            In("GH Test", db => Assert.Equal(8.0, Text(db, "%%c").GeometricExtents.Max.X, 9));
        }

        [Fact]
        public void ABoldTextTakesALinkedLetterAUnitOfItsOwnFontWider()
        {
            if (!Linked)
            {
                return;
            }

            // MS UI Gothic is not bold here: AutoCAD 2021 emboldens its letter by a unit of the text's font, 0.01 at 7 high.
            In("Tahoma", db => Assert.Equal(5.01, Text(db, "%%c").GeometricExtents.Max.X, 9), style: 1);
        }

        [Fact]
        public void ATextOfAFamilyWhoseListOpensScaledKeepsItsSlashedO()
        {
            In("Ebrima", db => Assert.Equal(8.0, Text(db, "%%c").GeometricExtents.Max.X, 9));
        }

        [Theory]
        // Tahoma's U+2605 AutoCAD 2021 draws 94.43 wide at 100, not MS UI Gothic's full em; Segoe UI's U+8BF4 is that of a
        // scaled entry, and its U+2023 that of tahoma.ttf, whose line is higher than its em. None is measured.
        [InlineData("Tahoma", "\u2605")]
        [InlineData("Segoe UI", "\u8BF4")]
        [InlineData("Segoe UI", "\u2023")]
        public void ALetterAutoCadDrawsOtherwiseThanTheLinkedFontHasItIsNotMeasured(string family, string words)
        {
            In(family, db => Assert.Equal(0.0, Text(db, words).GeometricExtents.Max.X, 9));
        }

        [Fact]
        public void ATextTakesAChineseLetterFromTheFontLinkedToItsFamily()
        {
            if (!Linked)
            {
                return;
            }

            // MS UI Gothic's U+4E2D, an em wide: 10 at 7 high of an em of 1000 and an A 700 high.
            In("Tahoma", db => Assert.Equal(10.0, Text(db, "\u4E2D").GeometricExtents.Max.X, 9));
        }

        [Fact]
        public void AnMTextDrawsAutoCadsOwnDiameterSign()
        {
            In("Tahoma", db =>
            {
                var text = new DxfMText
                {
                    Contents = "%%c",
                    TextHeight = 7.0,
                    TextStyleName = "GH",
                };
                db.ModelSpace.AppendEntity(text);
                // Tahoma has no U+2205: AutoCAD 2021 draws a sign of its own, 70 wide at 100 (accoreconsole).
                Assert.Equal(4.9, text.ActualWidth, 9);
            });
        }
    }
}
