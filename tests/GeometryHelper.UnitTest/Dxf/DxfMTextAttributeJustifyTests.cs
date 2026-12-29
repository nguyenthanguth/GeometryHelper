using System;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// How an attribute of one line is held once it is made one of several lines, as AutoCAD 2021 holds it: its attachment and
    /// its MTEXT's point for each justification, and the first point of a text justified to the middle of its box.
    /// </summary>
    public class DxfMTextAttributeJustifyTests
    {
        private static DxfAttributeDefinition Made(
            DxfTextHorizontalMode horizontal,
            DxfTextVerticalMode vertical,
            bool fonts
        )
        {
            var db = new DxfDatabase("AC1032");

            if (fonts)
            {
                db.FontSearchPath = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
                db.TextStyleTable["Standard"].FileName = "arial.ttf";
            }

            var definition = new DxfAttributeDefinition
            {
                Tag = "J",
                TextString = "ABCD",
                Height = 2.5,
                Position = new GeoPoint3(10.0, 10.0, 0.0),
            };
            db.ModelSpace.AppendEntity(definition);
            definition.HorizontalMode = horizontal;
            definition.VerticalMode = vertical;
            definition.AlignmentPoint = new GeoPoint3(30.0, 20.0, 0.0);
            return definition;
        }

        // The width of the words of an MTEXT of the text's style and height, measured as one in the drawing.
        private static double WidthOfWords(double height)
        {
            var db = new DxfDatabase("AC1032")
            {
                FontSearchPath = Environment.GetFolderPath(Environment.SpecialFolder.Fonts),
            };
            db.TextStyleTable["Standard"].FileName = "arial.ttf";
            var words = new DxfMText { Contents = "ABCD" };
            db.ModelSpace.AppendEntity(words);
            words.TextHeight = height;
            return words.ActualWidth;
        }

        [Theory]
        [InlineData(DxfTextHorizontalMode.TextAlign, 0, DxfAttachmentPoint.TopCenter)]
        [InlineData(DxfTextHorizontalMode.TextAlign, 1, DxfAttachmentPoint.BottomCenter)]
        [InlineData(DxfTextHorizontalMode.TextAlign, 2, DxfAttachmentPoint.MiddleCenter)]
        [InlineData(DxfTextHorizontalMode.TextAlign, 3, DxfAttachmentPoint.TopCenter)]
        [InlineData(DxfTextHorizontalMode.TextFit, 0, DxfAttachmentPoint.TopCenter)]
        [InlineData(DxfTextHorizontalMode.TextFit, 1, DxfAttachmentPoint.BottomCenter)]
        [InlineData(DxfTextHorizontalMode.TextMid, 0, DxfAttachmentPoint.TopCenter)]
        [InlineData(DxfTextHorizontalMode.TextMid, 2, DxfAttachmentPoint.MiddleCenter)]
        [InlineData(DxfTextHorizontalMode.TextCenter, 0, DxfAttachmentPoint.TopCenter)]
        [InlineData(DxfTextHorizontalMode.TextRight, 0, DxfAttachmentPoint.TopRight)]
        public void EachJustification_TakesTheAttachmentAutoCadGivesIt(
            DxfTextHorizontalMode horizontal,
            int vertical,
            DxfAttachmentPoint expected
        )
        {
            DxfAttributeDefinition definition = Made(horizontal, (DxfTextVerticalMode)vertical, false);
            definition.IsMTextAttributeDefinition = true;
            Assert.Equal(expected, definition.MTextAttributeDefinition.Attachment);
        }

        [Theory]
        // On the baseline, AutoCAD 2021 counts from the text's first point, by the MTEXT's width: the tag drawn and the words
        // the MTEXT holds need not be as wide.
        [InlineData(DxfTextHorizontalMode.TextCenter, 0.5)]
        [InlineData(DxfTextHorizontalMode.TextRight, 1.0)]
        [InlineData(DxfTextHorizontalMode.TextMid, 0.5)]
        public void OnTheBaseline_TheMTextStandsByItsWidthFromTheFirstPoint(
            DxfTextHorizontalMode horizontal,
            double share
        )
        {
            DxfAttributeDefinition definition = Made(horizontal, DxfTextVerticalMode.TextBase, true);
            GeoPoint3 first = definition.Position;
            double width = WidthOfWords(2.5);
            definition.IsMTextAttributeDefinition = true;
            DxfMText text = definition.MTextAttributeDefinition;

            Assert.True(width > 5.0);
            Assert.Equal(first.X + share * width, text.Location.X, 6);
            Assert.Equal(first.Y + 2.5, text.Location.Y, 6);
        }

        [Theory]
        [InlineData(0.3)]
        [InlineData(-0.3)]
        public void LettersThatLean_AreAsMuchWiderAsAutoCadCountsThem(double oblique)
        {
            // AutoCAD 2021: centred, 2.5 high and leaning 0.3 either way, the MTEXT stands 2.5 tan 0.3 / 2 = 0.3867 further.
            DxfAttributeDefinition definition = Made(
                DxfTextHorizontalMode.TextCenter,
                DxfTextVerticalMode.TextBase,
                true
            );
            definition.Oblique = oblique;
            GeoPoint3 first = definition.Position;
            double width = WidthOfWords(2.5);
            definition.IsMTextAttributeDefinition = true;

            Assert.Equal(
                first.X + (width + 2.5 * Math.Tan(0.3)) / 2.0,
                definition.MTextAttributeDefinition.Location.X,
                6
            );
        }

        [Theory]
        [InlineData(DxfTextHorizontalMode.TextAlign)]
        [InlineData(DxfTextHorizontalMode.TextFit)]
        public void AlignedOrFitted_IsFittedBetweenItsPointsWhateverItsVerticalMode(DxfTextHorizontalMode horizontal)
        {
            // AutoCAD 2021 gives an aligned or fitted text the same height and width factor in each vertical mode.
            DxfAttributeDefinition expected = Made(horizontal, DxfTextVerticalMode.TextBase, true);

            foreach (
                DxfTextVerticalMode vertical in new[]
                {
                    DxfTextVerticalMode.TextBottom,
                    DxfTextVerticalMode.TextVerticalMid,
                    DxfTextVerticalMode.TextTop,
                }
            )
            {
                DxfAttributeDefinition definition = Made(horizontal, vertical, true);
                Assert.Equal(expected.Height, definition.Height, 9);
                Assert.Equal(expected.WidthFactor, definition.WidthFactor, 9);
                Assert.Equal(expected.Position.X, definition.Position.X, 9);
                Assert.Equal(expected.Position.Y, definition.Position.Y, 9);
            }
        }

        [Fact]
        public void Aligned_TheMTextStandsHalfItsWidthAlongTheTextAndAHeightUp()
        {
            DxfAttributeDefinition definition = Made(
                DxfTextHorizontalMode.TextAlign,
                DxfTextVerticalMode.TextBase,
                true
            );
            GeoPoint3 first = definition.Position;
            double angle = definition.Rotation;
            double up = definition.Height;
            double half = WidthOfWords(up) / 2.0;
            definition.IsMTextAttributeDefinition = true;
            DxfMText text = definition.MTextAttributeDefinition;

            Assert.True(half > 0.0);
            Assert.Equal(first.X + Math.Cos(angle) * half - Math.Sin(angle) * up, text.Location.X, 6);
            Assert.Equal(first.Y + Math.Sin(angle) * half + Math.Cos(angle) * up, text.Location.Y, 6);
        }

        [Theory]
        [InlineData(DxfTextVerticalMode.TextBottom)]
        [InlineData(DxfTextVerticalMode.TextVerticalMid)]
        [InlineData(DxfTextVerticalMode.TextTop)]
        public void JustifiedToTheMiddle_TheFirstPointStandsAsOnTheBaseline(DxfTextVerticalMode vertical)
        {
            // AutoCAD 2021's AdjustAlignment places a text of horizontal mode Mid about its second point whatever its vertical
            // mode says.
            GeoPoint3 expected = Made(DxfTextHorizontalMode.TextMid, DxfTextVerticalMode.TextBase, true).Position;
            GeoPoint3 first = Made(DxfTextHorizontalMode.TextMid, vertical, true).Position;

            Assert.Equal(expected.X, first.X, 6);
            Assert.Equal(expected.Y, first.Y, 6);
        }
    }
}
