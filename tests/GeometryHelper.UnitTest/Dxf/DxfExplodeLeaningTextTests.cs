using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The TEXT and MTEXT that EXPLODE takes out of an INSERT whose three axes are not scaled alike, each number as AutoCAD
    /// 2021's EXPLODE command wrote it (accoreconsole): a text at (5, 3) of a block, its INSERT at (100, 50).
    /// </summary>
    public class DxfExplodeLeaningTextTests
    {
        private static DxfDatabase Drawing(out DxfBlockTableRecord block)
        {
            var db = new DxfDatabase("AC1032")
            {
                FontSearchPath = Environment.GetFolderPath(Environment.SpecialFolder.Fonts),
            };
            db.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "AR", FileName = "arial.ttf" });
            block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            return db;
        }

        private static DxfDBText Text(double oblique, double rotation = 0.0, double width = 1.0) =>
            new DxfDBText
            {
                TextString = "ABC",
                Position = new GeoPoint3(5, 3, 0),
                Height = 10,
                TextStyleName = "AR",
                Oblique = oblique * Math.PI / 180.0,
                Rotation = rotation * Math.PI / 180.0,
                WidthFactor = width,
            };

        private static DxfEntity[] Exploded(
            DxfDatabase db,
            DxfBlockTableRecord block,
            double x,
            double y,
            double z = 1.0,
            double rotation = 0.0
        )
        {
            var insert = new DxfBlockReference(new GeoPoint3(100, 50, 0), block)
            {
                ScaleFactors = new GeoVector3(x, y, z),
                Rotation = rotation * Math.PI / 180.0,
            };
            db.ModelSpace.AppendEntity(insert);
            return insert.Explode().ToArray();
        }

        private static void Near(double expected, double actual) => Assert.Equal(expected, actual, 6);

        private static void Turned(double expected, double actual) =>
            Assert.Equal(0.0, Math.IEEERemainder(actual - expected, 2 * Math.PI), 5);

        [Theory]
        // oblique, rotation, width, x, y, z; height, width factor, lean and angle in radians
        [InlineData(15, 0, 1, 2, 1, 1, 9.65925826, 2.07055236, 0.49195221, 0)]
        [InlineData(15, 0, 1, 1, 2, 1, 19.31851653, 0.51763809, 0.13318154, 0)]
        [InlineData(15, 30, 1, 2, 1, 1, 10.71598491, 1.68232379, -0.21091731, 0.28103490)]
        [InlineData(-20, 0, 1, 2, 1, 1, 9.39692621, 2.12835554, -0.62923340, 0)]
        [InlineData(15, 25, 0.7, 2, 1, 1, 10.37942894, 1.25523458, -0.10997600, 0.22906169)]
        // Scaled alike in its plane and not across it: the cosine of its lean comes off its height.
        [InlineData(15, 0, 1, 2, 2, 1, 19.31851653, 1.03527618, 0.26179939, 0)]
        [InlineData(15, 0, 1, 1, 1, 2, 9.65925826, 1.03527618, 0.26179939, 0)]
        // No lean past 85 degrees is taken: it keeps its 80.
        [InlineData(80, 10, 1, 3, 0.5, 1, 0.88125410, 33.53967500, 1.39626340, 0.02947125)]
        public void ALeaningTextOfAnUnevenInsert_TakesTheShapeTheScaleMakesOfIt(
            double oblique,
            double rotation,
            double width,
            double x,
            double y,
            double z,
            double height,
            double factor,
            double lean,
            double angle
        )
        {
            DxfDatabase db = Drawing(out DxfBlockTableRecord block);
            block.AppendEntity(Text(oblique, rotation, width));

            var text = (DxfDBText)Exploded(db, block, x, y, z).Single();

            Near(height, text.Height);
            Near(factor, text.WidthFactor);
            Turned(lean, text.Oblique);

            if (x < 3)
            {
                Turned(angle, text.Rotation);
            }
        }

        [Theory]
        [InlineData(-2, 1, 90.0, 53.0, Math.PI)]
        [InlineData(2, -1, 110.0, 47.0, 0.0)]
        public void AMirroredOne_IsWrittenUpsideDown_OnItsOwnNormal_WithTheLeanItHad(
            double x,
            double y,
            double px,
            double py,
            double angle
        )
        {
            DxfDatabase db = Drawing(out DxfBlockTableRecord block);
            block.AppendEntity(Text(15));

            var text = (DxfDBText)Exploded(db, block, x, y).Single();

            Near(px, text.Position.X);
            Near(py, text.Position.Y);
            Near(9.65925826, text.Height);
            Near(2.07055236, text.WidthFactor);
            Turned(15 * Math.PI / 180, text.Oblique);
            Turned(angle, text.Rotation);
            Assert.True(text.IsMirroredInY);
            Near(1.0, text.Normal.Z);
        }

        [Theory]
        // AutoCAD's first point of a text centred in the middle of (20, 8), turned with its INSERT by 40 degrees or not.
        [InlineData(2, 1, 0, 111.296044, 53.170371)]
        [InlineData(-2, 1, 0, 88.703956, 53.170371)]
        [InlineData(2, 1, 40, 106.615396, 59.689602)]
        public void AJustifiedOne_HasItsFirstPointWorkedOutFromItsSecond(
            double x,
            double y,
            double rotation,
            double px,
            double py
        )
        {
            DxfDatabase db = Drawing(out DxfBlockTableRecord block);
            DxfDBText centred = Text(15);
            centred.HorizontalMode = DxfTextHorizontalMode.TextCenter;
            centred.VerticalMode = DxfTextVerticalMode.TextVerticalMid;
            centred.AlignmentPoint = new GeoPoint3(20, 8, 0);
            block.AppendEntity(centred);
            // The first point as AutoCAD holds it for these words, centred on (20, 8).
            centred.Position = new GeoPoint3(5.648021828103683, 3, 0);

            var text = (DxfDBText)Exploded(db, block, x, y, 1, rotation).Single();

            Near(px, text.Position.X);
            Near(py, text.Position.Y);
        }

        [Fact]
        public void AnAttributeDefinition_IsShapedAsATextIs()
        {
            DxfDatabase db = Drawing(out DxfBlockTableRecord block);
            var definition = new DxfAttributeDefinition(new GeoPoint3(5, 3, 0), "ABC", "T", "p", null)
            {
                Height = 10,
                Oblique = 15 * Math.PI / 180,
                Rotation = 30 * Math.PI / 180,
            };
            block.AppendEntity(definition);

            var text = (DxfAttributeDefinition)Exploded(db, block, 2, 1).Single();

            Near(10.71598491, text.Height);
            Near(1.68232379, text.WidthFactor);
        }

        [Fact]
        public void APlainMTextOfAnUnevenInsert_ComesOutAsATextForEachOfItsLines()
        {
            DxfDatabase db = Drawing(out DxfBlockTableRecord block);
            block.AppendEntity(
                new DxfMText
                {
                    Contents = "ABC def",
                    Location = new GeoPoint3(5, 3, 0),
                    TextHeight = 10,
                    Width = 60,
                    TextStyleName = "AR",
                    Rotation = 30 * Math.PI / 180,
                }
            );

            var text = (DxfDBText)Exploded(db, block, 2, 1).Single();

            Assert.Equal("ABC def", text.TextString);
            Near(120.170532, text.Position.X);
            Near(44.192061, text.Position.Y);
            Near(11.09400392, text.Height);
            Near(1.625, text.WidthFactor);
            Turned(0.28103490, text.Rotation);
            Turned(5.70714826 - (2 * Math.PI), text.Oblique);
        }

        [Fact]
        public void AnMTextOfAnInsertScaledAlike_AndOneWithCodesOfItsOwn_StayMTexts()
        {
            DxfDatabase db = Drawing(out DxfBlockTableRecord block);
            var words = new DxfMText
            {
                Contents = "ABC def",
                TextHeight = 10,
                Width = 60,
            };
            block.AppendEntity(words);

            Assert.IsType<DxfMText>(Exploded(db, block, 2, 2, 2).Single());
            Assert.IsType<DxfMText>(Exploded(db, block, -1, 1).Single());

            words.Contents = "{\\C1;ABC} def";

            Assert.IsType<DxfMText>(Exploded(db, block, 2, 1).Single());
        }
    }
}
