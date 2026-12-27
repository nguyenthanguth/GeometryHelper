using System;
using System.IO;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A style's TrueType file that is in a folder searched but not installed in Windows, for a program that draws a missing
    /// font in a replacement of its own: AutoCAD 2021 draws it in its replacement, so it is not measured. Windows' arial.ttf,
    /// copied under a name Windows has not; without it a test asserts nothing.
    /// </summary>
    public class DxfNotInstalledFontTests : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

        private static string Windows => Environment.GetFolderPath(Environment.SpecialFolder.Fonts);

        public DxfNotInstalledFontTests() => Directory.CreateDirectory(_folder);

        public void Dispose() => Directory.Delete(_folder, true);

        [Theory]
        [InlineData("gh-not-installed.ttf", true, false)]
        [InlineData("gh-not-installed.ttf", false, true)]
        [InlineData("arial.ttf", true, true)]
        [InlineData("arial.ttf", false, true)]
        public void AFileNotInstalled_IsNotMeasuredWhereTheProgramDrawsMissingFonts(
            string file,
            bool draws,
            bool measured
        )
        {
            string arial = Path.Combine(Windows, "arial.ttf");

            if (!File.Exists(arial))
            {
                return;
            }

            File.Copy(arial, Path.Combine(_folder, file));
            var db = new DxfDatabase("AC1032");
            db.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "A", FileName = file });
            var text = new DxfDBText
            {
                TextString = "AAAAAA",
                Height = 100.0,
                TextStyleName = "A",
            };
            var words = new DxfMText
            {
                Contents = "AAAAAA",
                TextHeight = 100.0,
                TextStyleName = "A",
            };
            db.ModelSpace.AppendEntity(text);
            db.ModelSpace.AppendEntity(words);

            using (db.BorrowFonts(_folder, draws))
            {
                Assert.Equal(measured, text.GeometricExtents.Max.X - text.GeometricExtents.Min.X > 1.0);
                Assert.Equal(measured, words.ActualWidth > 1.0);
            }
        }
    }
}
