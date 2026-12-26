using System;
using System.IO;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Where the ink of a TrueType letter stands across, and the box of a line of them, as AutoCAD 2021 boxes a TEXT: a
    /// letter from the left side bearing of its <c>hmtx</c>, as Windows places it, not from the left of its glyf header, and
    /// a line from the left of its first letter to the right of its last. Measured in times.ttf and timesi.ttf: the letters
    /// between them are not asked. The font is written by the test, an em of 1000 and an A 700 high, so that a text 7 high is
    /// 0.01 of a unit to the unit.
    /// </summary>
    public class DxfTrueTypeBearingTests
    {
        private static readonly Tolerance Close = new Tolerance(1E-9, 1E-9);

        // b: its header from 100 to 500, its bearing -50, so inked from -50 to 350. d: header 0 to 200, bearing 200, inked
        // past its advance of 300 to 400. q: inked far past both its sides, -900 to 900, an advance of 100.
        private static byte[] Font()
        {
            var letters = TrueTypeFile.Letters();
            letters.Add(new TrueTypeFile.Letter('b', 600, 100, 0, 500, 700) { Bearing = -50 });
            letters.Add(new TrueTypeFile.Letter('d', 300, 0, 0, 200, 700) { Bearing = 200 });
            letters.Add(new TrueTypeFile.Letter('q', 100, -900, 0, 900, 700));
            // c is made of b and uses its metrics (flag 0x200), its own bearing 0: it is moved as b is, by -150.
            int b = letters.FindIndex(l => l.Number == 'b');
            letters.Add(
                new TrueTypeFile.Letter('c', 600, 100, 0, 500, 700)
                {
                    Bearing = 0,
                    Record = new byte[]
                    {
                        0xFF,
                        0xFF,
                        0,
                        100,
                        0,
                        0,
                        1,
                        0xF4,
                        2,
                        0xBC,
                        2,
                        3,
                        (byte)(b >> 8),
                        (byte)b,
                        0,
                        0,
                        0,
                        0,
                    },
                }
            );
            return TrueTypeFile.Font(letters);
        }

        private static GeoAabb3 Box(string words, Action<DxfDBText> set = null, Action<DxfDatabase> also = null)
        {
            string folder = Path.Combine(Path.GetTempPath(), "gh-bearing-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);

            try
            {
                File.WriteAllBytes(Path.Combine(folder, "gh.ttf"), Font());
                var db = new DxfDatabase("AC1032") { FontSearchPath = folder };
                db.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "GH", FileName = "gh.ttf" });
                var text = new DxfDBText
                {
                    TextString = words,
                    Height = 7.0,
                    TextStyleName = "GH",
                };
                db.ModelSpace.AppendEntity(text);
                set?.Invoke(text);
                also?.Invoke(db);
                return text.GeometricExtents;
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        private static void Across(double left, double right, GeoAabb3 box)
        {
            Assert.True(
                Math.Abs(box.Min.X - left) <= Close.EqualPoint && Math.Abs(box.Max.X - right) <= Close.EqualPoint,
                "expected " + left + " to " + right + ", got " + box.Min.X + " to " + box.Max.X
            );
        }

        [Fact]
        public void ALetterIsInkedFromItsBearing() => Across(-0.5, 6.0, Box("b"));

        [Fact]
        public void ALetterWhoseBearingPutsItPastItsAdvanceReachesThere() => Across(0.0, 4.0, Box("d"));

        [Fact]
        public void ALetterMadeOfAnotherThatGivesItsMetricsIsMovedAsThatOneIs() => Across(-0.5, 6.0, Box("c"));

        [Theory]
        [InlineData("AqA", -0.1, 13.1)]
        [InlineData("Aq", -0.1, 15.0)]
        [InlineData("qA", -9.0, 7.1)]
        [InlineData("q ", -9.0, 3.5)]
        [InlineData(" q", 0.0, 11.5)]
        public void ALineIsBoxedByTheLeftOfItsFirstLetterAndTheRightOfItsLast(
            string words,
            double left,
            double right
        ) => Across(left, right, Box(words));

        // An MTEXT from the left of its first letter, where that is right of the start, to the right of its last.
        [Theory]
        [InlineData("AqA", 13.1)]
        [InlineData("qA", 7.1)]
        [InlineData("Ab", 9.5)]
        public void TheWidthOfAnMTextReachesTheRightOfItsLastLetter(string words, double width)
        {
            double actual = 0.0;
            Box("A", also: db => actual = Width(db, words));

            Assert.Equal(width, actual, 9);
        }

        private static double Width(DxfDatabase db, string words)
        {
            var text = new DxfMText
            {
                Contents = words,
                TextHeight = 7.0,
                TextStyleName = "GH",
            };
            db.ModelSpace.AppendEntity(text);
            return text.ActualWidth;
        }

        [Fact]
        public void ARightJustifiedTextStandsByTheRightOfItsLastLetter()
        {
            // q inked from -900 to 900, then A inked to 610 past the pen at 1: the box reaches 7.1 past the start, A's right,
            // and not q's 9 before it.
            GeoAabb3 box = Box("qA", text =>
            {
                text.HorizontalMode = DxfTextHorizontalMode.TextRight;
                text.AlignmentPoint = new GeoPoint3(100.0, 0.0, 0.0);
            });

            Across(100.0 - 16.1, 100.0, box);
        }
    }
}
