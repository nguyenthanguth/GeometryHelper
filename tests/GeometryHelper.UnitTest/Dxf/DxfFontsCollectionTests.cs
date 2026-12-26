using System;
using System.IO;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The faces of a collection, a .ttc, found by their family names: a collection the tests write (<see cref="TrueTypeFile"/>),
    /// its first face "GH Test" and its second "GH Other", as msgothic.ttc holds MS PGothic after MS Gothic.
    /// </summary>
    public class DxfFontsCollectionTests
    {
        private static void InFolder(Action<DxfDatabase> test)
        {
            string folder = Path.Combine(Path.GetTempPath(), "gh-ttc-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);

            try
            {
                File.WriteAllBytes(Path.Combine(folder, "gh.ttc"), TrueTypeFile.Collection(TrueTypeFile.Letters()));
                test(new DxfDatabase("AC1032") { FontSearchPath = folder });
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        private static DxfDBText Text(DxfDatabase db, string typeFace, bool bold = false)
        {
            var style = new DxfTextStyleTableRecord { Name = "GH", FileName = "gh.ttc" };
            db.TextStyleTable.Add(style);
            style.Font = new DxfFontDescriptor(typeFace, bold, false, 0, 0);
            var text = new DxfDBText
            {
                TextString = "HA",
                Height = 7,
                TextStyleName = "GH",
                Position = new GeoPoint3(0, 0, 0),
            };
            db.ModelSpace.AppendEntity(text);
            return text;
        }

        [Fact]
        public void AFaceAfterTheFirst_IsFoundByItsFamily() =>
            InFolder(db =>
            {
                Assert.Equal(
                    "GH Other",
                    Assert.IsType<DxfTrueTypeFont>(db.Fonts.Face("gh other", false, false)).TypeFace
                );
                Assert.Equal(
                    "GH Test",
                    Assert.IsType<DxfTrueTypeFont>(db.Fonts.Face("GH Test", false, false)).TypeFace
                );
                Assert.Null(db.Fonts.Face("GH Other", true, false));
                Assert.Null(db.Fonts.Face("GH None", false, false));
            });

        [Fact]
        public void AStyleNamingAFaceAfterTheFirst_IsMeasuredInIt() =>
            InFolder(db =>
            {
                GeoAabb3 box = Text(db, "GH Other").GeometricExtents;

                Assert.Equal(13.1, box.Max.X, 9);
                Assert.Equal(7.2, box.Max.Y, 9);
            });

        // The names of a collection's faces are read once, not again for each text measured: 2 000 texts in MS PGothic of
        // msgothic.ttc opened the file 2 000 times. With the file gone after the first, the second is still measured.
        [Fact]
        public void TheFacesOfACollection_AreReadOnce()
        {
            string folder = Path.Combine(Path.GetTempPath(), "gh-ttc-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);

            try
            {
                string file = Path.Combine(folder, "gh.ttc");
                File.WriteAllBytes(file, TrueTypeFile.Collection(TrueTypeFile.Letters()));
                var db = new DxfDatabase("AC1032") { FontSearchPath = folder };
                DxfDBText first = Text(db, "GH Other");
                Assert.Equal(13.1, first.GeometricExtents.Max.X, 9);
                File.Delete(file);
                var second = new DxfDBText
                {
                    TextString = "HA",
                    Height = 7,
                    TextStyleName = "GH",
                    Position = new GeoPoint3(0, 0, 0),
                };
                db.ModelSpace.AppendEntity(second);

                Assert.Equal(13.1, second.GeometricExtents.Max.X, 9);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Fact]
        public void AStyleNamingNoFaceOfItsCollection_IsNotMeasured() =>
            InFolder(db => Assert.Equal(0.0, Text(db, "GH Other", bold: true).GeometricExtents.Max.X, 9));
    }
}
