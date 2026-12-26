using System;
using System.IO;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A text style whose font file is not found, measured in the face AutoCAD 2021 puts in its place: that of the style's
    /// typeface, bold or italic as it says, whatever the file; else the family the file is named after ("Times New Roman.ttf",
    /// or "Courier New", with no extension); else its FONTALT, which the library does not measure. A style of nosuch.ttf and
    /// the typeface Times New Roman is 803.75 wide at 100 for "Plate Wg 123", as one of times.ttf. The font is written by the
    /// test: an A 6 wide at 7 high, the family "GH Test".
    /// </summary>
    public class DxfMissingFontFileTests
    {
        private static double Width(string file, string typeFace, bool mtext = false)
        {
            string folder = Path.Combine(Path.GetTempPath(), "gh-missing-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);

            try
            {
                File.WriteAllBytes(Path.Combine(folder, "gh.ttf"), TrueTypeFile.Font(TrueTypeFile.Letters()));
                var db = new DxfDatabase("AC1032") { FontSearchPath = folder };
                var style = new DxfTextStyleTableRecord { Name = "GH", FileName = file };
                db.TextStyleTable.Add(style);

                if (typeFace != null)
                {
                    style.Font = new DxfFontDescriptor(typeFace, false, false, 0, 34);
                }

                if (mtext)
                {
                    var words = new DxfMText
                    {
                        Contents = "A",
                        TextHeight = 7.0,
                        TextStyleName = "GH",
                    };
                    db.ModelSpace.AppendEntity(words);
                    return words.ActualWidth;
                }

                var text = new DxfDBText
                {
                    TextString = "A",
                    Height = 7.0,
                    TextStyleName = "GH",
                };
                db.ModelSpace.AppendEntity(text);
                return text.GeometricExtents.Max.X;
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Theory]
        [InlineData("nosuch.ttf", "GH Test")]
        [InlineData("nosuch.shx", "GH Test")]
        [InlineData("GH Test.ttf", null)]
        [InlineData("GH Test", null)]
        [InlineData("GH Test.ttf", "GH Test")]
        public void AMissingFileIsMeasuredInTheTypefaceOrTheFamilyItIsNamedAfter(string file, string typeFace)
        {
            // A's advance of 600 units, 0.01 of a unit each at 7 high.
            Assert.Equal(6.1, Width(file, typeFace), 9);
            Assert.Equal(6.1, Width(file, typeFace, mtext: true), 9);
        }

        [Theory]
        [InlineData("GH Test", null, 6.1, "GH Test")]
        [InlineData("GH Test.ttf", null, 6.1, "GH Test")]
        [InlineData("nosuch", "GH Test", 6.1, "GH Test")]
        [InlineData("txt", null, 0.0, "txt")]
        [InlineData("ROMANS", null, 0.0, "romans")]
        [InlineData("gdt", null, 0.0, "GDT")]
        [InlineData("txt.ttf", null, 6.1, "txt")]
        public void ABorrowWhoseBareNamesAreShxAsksNoFamilyOfAutoCadsOwnShxNames(
            string file,
            string typeFace,
            double width,
            string family
        )
        {
            // For a program that draws a missing SHX font in a replacement of its own, and so must not measure "txt" in the
            // family of that name, where AutoCAD has put its txt.ttf into Windows Fonts. "Tahoma" or "arial" of no extension
            // AutoCAD 2021 draws in the family.
            string folder = Path.Combine(Path.GetTempPath(), "gh-missing-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);

            try
            {
                File.WriteAllBytes(
                    Path.Combine(folder, "gh.ttf"),
                    TrueTypeFile.Font(TrueTypeFile.Letters(), family: family)
                );
                var db = new DxfDatabase("AC1032");
                var style = new DxfTextStyleTableRecord { Name = "GH", FileName = file };
                db.TextStyleTable.Add(style);

                if (typeFace != null)
                {
                    style.Font = new DxfFontDescriptor(typeFace, false, false, 0, 34);
                }

                var text = new DxfDBText
                {
                    TextString = "A",
                    Height = 7.0,
                    TextStyleName = "GH",
                };
                db.ModelSpace.AppendEntity(text);

                using (db.BorrowFonts(folder, bareNamesAreShx: true))
                {
                    Assert.Equal(width, text.GeometricExtents.Max.X, 9);
                }

                // The borrow of the same path without it is a set of its own, which measures as ever.
                using (db.BorrowFonts(folder))
                {
                    Assert.Equal(6.1, text.GeometricExtents.Max.X, 9);
                }
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Fact]
        public void ABareFamilyNameMeasuresAMultileaderAndABlockCellUnderABorrowOfTheApp()
        {
            string folder = Path.Combine(Path.GetTempPath(), "gh-missing-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);

            try
            {
                File.WriteAllBytes(Path.Combine(folder, "gh.ttf"), TrueTypeFile.Font(TrueTypeFile.Letters()));

                // The words of the multileader and the place of the attribute of the table's block cell, held by its middle.
                (double, double) Measured(bool fonts)
                {
                    DxfDatabase db = DxfDatabase.Parse(DxfDimensionDrawings.R2018);
                    db.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "GH", FileName = "GH Test" });
                    DxfTable table = db.ModelSpace.OfType<DxfTable>().First();

                    using (fonts ? db.BorrowFonts(folder, bareNamesAreShx: true) : null)
                    {
                        DxfBlockTableRecord bolt = db.BlockTable["BOLT"];
                        DxfAttributeDefinition definition = bolt.OfType<DxfAttributeDefinition>().Single();
                        definition.TextStyleName = "GH";
                        definition.HorizontalMode = DxfTextHorizontalMode.TextMid;
                        definition.AlignmentPoint = new GeoPoint3(22, 0, 0);
                        definition.TextString = "AAAA";
                        var leader = new DxfMLeader
                        {
                            MText = new DxfMText
                            {
                                Contents = "AAAAAAAAAAAAAAAAAAAA",
                                TextHeight = 7.0,
                                TextStyleName = "GH",
                                Location = new GeoPoint3(100, 50, 0),
                            },
                        };
                        leader.AddLeaderLine(new GeoPoint3(0, 0, 0));
                        db.ModelSpace.AppendEntity(leader);
                        table.RecomputeTableBlock();
                        DxfBlockReference cell = table.BlockTableRecord.OfType<DxfBlockReference>().Single();
                        return (leader.GeometricExtents.Max.X, cell.AttributeCollection.Single().Position.X);
                    }
                }

                (double words, double first) = Measured(true);
                (double wordsOfNone, double firstOfNone) = Measured(false);

                Assert.NotEqual(wordsOfNone, words, 3);
                Assert.NotEqual(first, firstOfNone, 3);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Theory]
        [InlineData("nosuch.ttf", null)]
        [InlineData("nosuch.ttf", "No Such Face")]
        [InlineData("GH Test.shx", null)]
        public void AMissingFileOfNoTypefaceFoundIsNotMeasured(string file, string typeFace) =>
            Assert.Equal(0.0, Width(file, typeFace), 9);
    }
}
