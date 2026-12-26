using System;
using System.IO;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The box of words as they stand, as AutoCAD 2021's <c>GeometricExtents</c>: a TEXT written backwards or upside down
    /// turned over about its position, a slanted one of a TrueType font boxed upright and then turned, and an MTEXT of a
    /// TrueType font tracked (<c>\T</c>) by the font's average width, in whole units, a letter's ink moved on the right. The
    /// font is written by the test: an A inked from -10 to 610 and 700 up with an advance of 600, an average width of 500, and
    /// a text 7 high, 0.01 of a unit to the unit.
    /// </summary>
    public class DxfTextBoxAsStandsTests
    {
        private static void In(Action<DxfDatabase> test)
        {
            string folder = Path.Combine(Path.GetTempPath(), "gh-stands-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);

            try
            {
                File.WriteAllBytes(
                    Path.Combine(folder, "gh.ttf"),
                    TrueTypeFile.Font(TrueTypeFile.Letters(), average: 500)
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

        private static void Box(Action<DxfDBText> set, double left, double bottom, double right, double top) =>
            In(db =>
            {
                var text = new DxfDBText
                {
                    TextString = "A",
                    Height = 7.0,
                    TextStyleName = "GH",
                };
                db.ModelSpace.AppendEntity(text);
                set(text);
                GeoAabb3 box = text.GeometricExtents;
                Assert.Equal(left, box.Min.X, 9);
                Assert.Equal(bottom, box.Min.Y, 9);
                Assert.Equal(right, box.Max.X, 9);
                Assert.Equal(top, box.Max.Y, 9);
            });

        [Fact]
        public void ATextWrittenBackwardsIsBoxedLeftOfItsPosition() =>
            Box(text => text.IsMirroredInX = true, -6.1, 0.0, 0.1, 7.0);

        [Fact]
        public void ATextWrittenUpsideDownIsBoxedBelowItsPosition() =>
            Box(text => text.IsMirroredInY = true, -0.1, -7.0, 6.1, 0.0);

        [Fact]
        public void ASlantedTextIsBoxedUprightAndThenTurned()
        {
            double slant = Math.Tan(Math.PI / 6.0);
            double turn = Math.Sqrt(0.5);

            // The upright box from -0.1 to 6.1 and 7 slants more, turned 45 degrees: its corners, not the letter's.
            Box(
                text =>
                {
                    text.Oblique = Math.PI / 6.0;
                    text.Rotation = Math.PI / 4.0;
                },
                (-0.1 - 7.0) * turn,
                -0.1 * turn,
                (6.1 + (7.0 * slant)) * turn,
                (6.1 + (7.0 * slant) + 7.0) * turn
            );
        }

        [Theory]
        // AA: 12.1 untracked, and 5 (half of 1 times 500 units, or all of it) on each letter.
        [InlineData(@"\T2;AA", 22.1)]
        [InlineData(@"\T1.5;AA", 17.1)]
        [InlineData(@"\T0.8;AA", 10.1)]
        // Kept between 0.75 and 4, as AutoCAD keeps it.
        [InlineData(@"\T10;AA", 42.1)]
        [InlineData(@"\T0.1;AA", 9.6)]
        // One written with an x multiplies the tracking there is, as AutoCAD 2021: 2 then 0.75x is 1.5.
        [InlineData(@"\T0.8x;AA", 10.1)]
        [InlineData(@"\T2;\T0.75x;AA", 17.1)]
        public void AnMTextIsTrackedByTheAverageWidthOfItsFont(string words, double width) =>
            In(db =>
            {
                var text = new DxfMText
                {
                    Contents = words,
                    TextHeight = 7.0,
                    TextStyleName = "GH",
                };
                db.ModelSpace.AppendEntity(text);
                Assert.Equal(width, text.ActualWidth, 9);
                Assert.Equal(width, text.GeometricExtents.Max.X - text.GeometricExtents.Min.X, 9);
            });
    }
}
