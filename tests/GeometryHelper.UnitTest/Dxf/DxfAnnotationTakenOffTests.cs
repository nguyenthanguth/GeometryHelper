using System;
using System.IO;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.UnitTest.Dwg;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// An annotative object taken out of annotation keeps what AutoCAD 2021 keeps of it: what it shows at the scale CANNOSCALE
    /// names, where it holds that scale, else at its default one.
    /// </summary>
    /// <remarks>
    /// AutoCAD 2021 made annotationoff: each object at its default scale, given a second one, moved (and a TEXT turned 0.3)
    /// with CANNOSCALE at the second; the expected numbers are its own after CHPROP Annotative No at the CANNOSCALE given.
    /// annotationmore is the same of a LEADER, multileaders, dimensions (the second scale's words dragged) and a HATCH.
    /// </remarks>
    public class DxfAnnotationTakenOffTests
    {
        private static T Taken<T>(string handle, string scale)
            where T : DxfEntity
        {
            DxfDatabase db = DxfDatabase.Open(new MemoryStream(DwgAnswerKey.Key("annotationoff_AC1032")));
            db.Cannoscale = scale;
            db.ModelSpace.OfType<T>().Single(e => e.Handle == handle).Annotative = DxfAnnotativeStates.False;
            return DxfDatabase.Parse(db.ToText()).ModelSpace.OfType<T>().Single(e => e.Handle == handle);
        }

        private static void Near(double expected, double actual) =>
            Assert.InRange(actual, expected - 1E-3, expected + 1E-3);

        [Theory]
        // Of 1:1 and 1:2: at 1:2 the second's place, twice as high; at 1:4, which it does not hold, the default's.
        [InlineData("225", "1:2", 7.0, 3.0, 5.0, 0.3)]
        [InlineData("22B", "1:1", 0.0, 1000.0, 2.5, 0.0)]
        [InlineData("237", "1:4", 0.0, 3000.0, 2.5, 0.0)]
        // Of 1:2, the default, and 1:1: at 1:1 half as high as the record, which holds the default's.
        [InlineData("23D", "1:1", 7.0, 4003.0, 2.5, 0.3)]
        public void ATextKeepsWhatItShowsAtTheCurrentScale(
            string handle,
            string scale,
            double x,
            double y,
            double height,
            double turned
        )
        {
            DxfDBText text = Taken<DxfDBText>(handle, scale);
            Near(x, text.Position.X);
            Near(y, text.Position.Y);
            Near(height, text.Height);
            Near(turned, text.Rotation);
        }

        [Fact]
        public void ATextHeldByItsMiddleKeepsBothItsPoints()
        {
            DxfDBText text = Taken<DxfDBText>("231", "1:2");
            Near(-7.378, text.Position.X);
            Near(1996.317, text.Position.Y);
            Near(9.0, text.AlignmentPoint.X);
            Near(2004.0, text.AlignmentPoint.Y);
            Near(5.0, text.Height);
        }

        [Fact]
        public void ADefinitionKeepsWhatItShowsAtTheCurrentScale()
        {
            DxfAttributeDefinition definition = Taken<DxfAttributeDefinition>("268", "1:2");
            Near(7.0, definition.Position.X);
            Near(12003.0, definition.Position.Y);
            Near(5.0, definition.Height);
        }

        [Theory]
        [InlineData("244", "1:2", 7.0, 6003.0, 5.0, 45.0)]
        [InlineData("24A", "1:1", 0.0, 7000.0, 2.5, 30.0)]
        [InlineData("250", "1:1", 7.0, 8003.0, 2.5, 45.0)]
        [InlineData("26E", "1:4", 0.0, 13000.0, 2.5, 30.0)]
        public void AnMTextKeepsWhatItShowsAtTheCurrentScale(
            string handle,
            string scale,
            double x,
            double y,
            double height,
            double width
        )
        {
            DxfMText text = Taken<DxfMText>(handle, scale);
            Near(x, text.Location.X);
            Near(y, text.Location.Y);
            Near(height, text.TextHeight);
            Near(width, text.Width);
        }

        [Theory]
        // Three static columns: AutoCAD left the columns of 1:2 in the record of each, whatever the default.
        [InlineData("27A", "1:2", 7.0, 5.0, 53.333, 10.0, 180.0)]
        [InlineData("280", "1:1", 7.0, 2.5, 13.333, 2.5, 45.0)]
        [InlineData("286", "1:1", 0.0, 2.5, 26.667, 5.0, 90.0)]
        public void AnMTextInColumnsKeepsThoseOfTheCurrentScale(
            string handle,
            string scale,
            double x,
            double height,
            double column,
            double gutter,
            double width
        )
        {
            DxfMText text = Taken<DxfMText>(handle, scale);
            Near(x, text.Location.X);
            Near(height, text.TextHeight);
            Assert.Equal(3, text.ColumnCount);
            Near(column, text.ColumnWidth);
            Near(gutter, text.ColumnGutterWidth);
            Near(width, text.Width);
        }

        private static T Other<T>(string handle, string scale)
            where T : DxfEntity
        {
            DxfDatabase db = DxfDatabase.Open(new MemoryStream(DwgAnswerKey.Key("annotationmore_AC1032")));
            db.Cannoscale = scale;
            db.ModelSpace.OfType<T>().Single(e => e.Handle == handle).Annotative = DxfAnnotativeStates.False;
            return DxfDatabase.Parse(db.ToText()).ModelSpace.OfType<T>().Single(e => e.Handle == handle);
        }

        [Theory]
        // Of 1:1 and 1:2 at 1:2: the second's vertices and DIMSCALE. Of 1:2, the default, and 1:1 at 1:1: the second's too.
        [InlineData("223", "1:2", 39.91, 2.0)]
        [InlineData("22B", "1:1", 40.0, 1.0)]
        public void ALeaderKeepsWhatItShowsAtTheCurrentScale(string handle, string scale, double last, double dimscale)
        {
            DxfLeader leader = Other<DxfLeader>(handle, scale);
            Near(last, leader.LastVertex.X);
            Near(dimscale, leader.Dimscale);
        }

        [Theory]
        [InlineData("232", "1:2", 2.0, 20.9, 2020.183)]
        // At 1:4, which it does not hold: the default's words, and the current scale as its own.
        [InlineData("23A", "1:4", 4.0, 20.45, 3020.091)]
        public void AMultileaderKeepsWhatItShowsAtTheCurrentScale(
            string handle,
            string scale,
            double overall,
            double x,
            double y
        )
        {
            DxfMLeader mleader = Other<DxfMLeader>(handle, scale);
            Near(overall, mleader.Scale);
            Near(x, mleader.TextLocation.X);
            Near(y, mleader.TextLocation.Y);
        }

        [Theory]
        // Words dragged at 1:2 are kept at 1:2; at 1:1 the default's picture, with a DIMSCALE of 1. The last is of a style
        // made annotative, whose DIMSCALE is 1: AutoCAD writes the scale's, 2, all the same.
        [InlineData("240", "1:2", 55.0, 4035.0, 4035.0, 2.0)]
        [InlineData("2A0", "1:1", 20.0, 5020.0, 5020.0, 1.0)]
        [InlineData("30D", "1:2", 55.0, 7035.0, 7035.0, 2.0)]
        public void ADimensionKeepsWhatItShowsAtTheCurrentScale(
            string handle,
            string scale,
            double x,
            double y,
            double line,
            double dimscale
        )
        {
            DxfRotatedDimension dimension = Other<DxfRotatedDimension>(handle, scale);
            Near(x, dimension.TextPosition.X);
            Near(y, dimension.TextPosition.Y);
            Near(line, dimension.DimLinePoint.Y);
            Near(dimscale, dimension.Dimscale);
            Assert.Equal(y != 5020.0, !dimension.UsingDefaultTextPosition);
            // The picture is the one laid out at the scale: its words stand where the record says.
            DxfMText words = dimension.DimBlock.OfType<DxfMText>().Single();
            Near(x, words.Location.X);
        }

        [Fact]
        public void AHatchKeepsTheLinesOfTheCurrentScale()
        {
            DxfHatch hatch = Other<DxfHatch>("302", "1:2");
            DxfPatternDefinition lines = hatch.GetPatternDefinitionAt(0);
            Near(-0.177, lines.OffsetX);
            Near(0.177, lines.OffsetY);
        }
    }
}
