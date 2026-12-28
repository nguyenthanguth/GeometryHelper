using System;
using System.IO;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.UnitTest.Dwg;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// An annotative text taken out of annotation keeps what AutoCAD 2021 keeps of it: what it shows at the scale CANNOSCALE
    /// names, where it holds that scale, else at its default one.
    /// </summary>
    /// <remarks>
    /// AutoCAD 2021 made annotationoff: each object at its default scale, given a second one, moved (and a TEXT turned 0.3)
    /// with CANNOSCALE at the second; the expected numbers are its own after CHPROP Annotative No at the CANNOSCALE given.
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

        private static void Near(double expected, double actual) => Assert.InRange(actual, expected - 1E-3, expected + 1E-3);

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
    }
}
