using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// <see cref="DxfFonts.Listing"/>, what lists a folder's fonts: a file it leaves out is found neither by its name, nor by
    /// a path written in full, nor by its family.
    /// </summary>
    public class DxfFontsListingTests
    {
        [Fact]
        public void AFileTheListingLeavesOut_IsNotFoundByNameOrPathOrFamily()
        {
            string arial = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "arial.ttf");
            Assert.True(File.Exists(arial));
            string folder = Path.Combine(Path.GetTempPath(), "gh-listing-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            Func<string, IEnumerable<string>> listing = DxfFonts.Listing;

            try
            {
                string file = Path.Combine(folder, "gh_hidden.ttf");
                File.Copy(arial, file);
                Assert.NotNull(new DxfFonts(folder).Find("gh_hidden.ttf"));
                Assert.NotNull(new DxfFonts(folder).Find(file));
                Assert.NotNull(new DxfFonts(folder).Face("Arial", false, false));

                DxfFonts.Listing = inside => listing(inside).Where(p => Path.GetFileName(p) != "gh_hidden.ttf");

                Assert.Null(new DxfFonts(folder).Find("gh_hidden.ttf"));
                Assert.Null(new DxfFonts(folder).Find(file));
                Assert.Null(new DxfFonts(folder).Face("Arial", false, false));
            }
            finally
            {
                DxfFonts.Listing = listing;
                Directory.Delete(folder, true);
            }
        }
    }
}
