using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The TEXT that EXPLODE takes out of a mirrored INSERT, each number as AutoCAD 2021's EXPLODE command wrote it
    /// (accoreconsole): a text 10 high at (20, 8) of a block, Arial, "ABC", its INSERT at (100, 50).
    /// </summary>
    public class DxfExplodeMirroredTextTests
    {
        private static DxfDBText Exploded(
            DxfTextHorizontalMode horizontal,
            DxfTextVerticalMode vertical,
            double x,
            double y,
            double z,
            double rotation
        )
        {
            var db = new DxfDatabase("AC1032")
            {
                FontSearchPath = Environment.GetFolderPath(Environment.SpecialFolder.Fonts),
            };
            db.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "AR", FileName = "arial.ttf" });
            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            block.AppendEntity(
                new DxfDBText
                {
                    TextString = "ABC",
                    Height = 10,
                    TextStyleName = "AR",
                    HorizontalMode = horizontal,
                    VerticalMode = vertical,
                    AlignmentPoint = new GeoPoint3(20, 8, 0),
                }
            );
            var insert = new DxfBlockReference(new GeoPoint3(100, 50, 0), block)
            {
                ScaleFactors = new GeoVector3(x, y, z),
                Rotation = rotation * Math.PI / 180.0,
            };
            db.ModelSpace.AppendEntity(insert);
            return Assert.IsType<DxfDBText>(insert.Explode().Single());
        }

        // A text fitted or aligned from (20, 8) to (60, 18), 10 high: out of a mirrored INSERT its first point is the second
        // one mirrored, and its second stands as far off as before the scale; the height of an aligned one and the width
        // factor of a fitted one are those the two points give.
        [Theory]
        [InlineData(3, -2, 2, 2, 0, -20, 86, 20, 76, 14.354008, 1.0)]
        [InlineData(3, -3, 3, 3, 61, -34.495196, -81.251828, -6.356614, -51.115136, 14.354008, 1.0)]
        [InlineData(3, -0.5, 0.5, 0.5, 0, 70, 59, 110, 49, 14.354008, 1.0)]
        [InlineData(3, 2, -2, 2, 35, 152.214382, 33.028880, 190.716228, 47.780417, 14.354008, 1.0)]
        [InlineData(5, -2, 2, 2, 0, -20, 86, 20, 76, 20.0, 0.717700)]
        [InlineData(5, -0.5, 0.5, 0.5, 0, 70, 59, 110, 49, 5.0, 2.870802)]
        [InlineData(5, -3, 3, 3, 61, -34.495196, -81.251828, -6.356614, -51.115136, 30.0, 0.478467)]
        public void AFittedOrAlignedTextOfAMirroredInsertScaledAlike_KeepsTheLengthOfItsBaseline(
            int horizontal,
            double x,
            double y,
            double z,
            double rotation,
            double firstX,
            double firstY,
            double secondX,
            double secondY,
            double height,
            double widthFactor
        )
        {
            var db = new DxfDatabase("AC1032")
            {
                FontSearchPath = Environment.GetFolderPath(Environment.SpecialFolder.Fonts),
            };
            db.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "AR", FileName = "arial.ttf" });
            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            block.AppendEntity(
                new DxfDBText
                {
                    TextString = "ABC",
                    Height = 10,
                    TextStyleName = "AR",
                    HorizontalMode = (DxfTextHorizontalMode)horizontal,
                    Position = new GeoPoint3(20, 8, 0),
                    AlignmentPoint = new GeoPoint3(60, 18, 0),
                    Rotation = Math.Atan2(10, 40),
                }
            );
            var insert = new DxfBlockReference(new GeoPoint3(100, 50, 0), block)
            {
                ScaleFactors = new GeoVector3(x, y, z),
                Rotation = rotation * Math.PI / 180.0,
            };
            db.ModelSpace.AppendEntity(insert);

            DxfDBText text = Assert.IsType<DxfDBText>(insert.Explode().Single());

            At(firstX, firstY, text.Position);
            At(secondX, secondY, text.AlignmentPoint);
            Assert.Equal(height, text.Height, 5);
            Assert.Equal(widthFactor, text.WidthFactor, 5);
        }

        // An attribute definition of model space is drawn as its tag, and AutoCAD 2021 turns it over by the tag's box: held
        // by its middle, its second point is the mirrored one and its first is worked out about it, across x = 40 and across
        // y = 40 (MIRROR, accoreconsole). Its value, "Wpg", reaches below the baseline where its tag does not.
        [Theory]
        [InlineData(40, 0, 1, 0, 50.079681, 35.278872, 49, 9)]
        [InlineData(0, 40, 0, 1, 32.079681, 97.278872, 31, 71)]
        public void AMiddleDefinitionOfModelSpaceMirrored_IsTurnedOverByItsTag(
            double x,
            double y,
            double across,
            double up,
            double firstX,
            double firstY,
            double secondX,
            double secondY
        )
        {
            var db = new DxfDatabase("AC1032")
            {
                FontSearchPath = Environment.GetFolderPath(Environment.SpecialFolder.Fonts),
            };
            db.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "AR", FileName = "arial.ttf" });
            var definition = new DxfAttributeDefinition
            {
                Tag = "MMMMMMMM",
                TextString = "Wpg",
                Height = 7,
                WidthFactor = 0.8,
                TextStyleName = "AR",
                HorizontalMode = DxfTextHorizontalMode.TextMid,
                Rotation = 100 * Math.PI / 180.0,
                Position = new GeoPoint3(4, -6, 0),
                AlignmentPoint = new GeoPoint3(31, 9, 0),
            };
            db.ModelSpace.AppendEntity(definition);

            definition.TransformBy(
                GeoTransform3.Mirror(new GeoPlane3(new GeoPoint3(x, y, 0), new GeoVector3(across, up, 0)))
            );

            At(secondX, secondY, definition.AlignmentPoint);
            At(firstX, firstY, definition.Position);
        }

        private static void At(double x, double y, GeoPoint3 point)
        {
            Assert.Equal(x, point.X, 5);
            Assert.Equal(y, point.Y, 5);
        }

        [Theory]
        // Centred and right on the baseline, centred at the middle of the line and left at its top: the first and the second
        // point of each out of an INSERT scaled (-2, 2, 2), mirrored and twice as large.
        [InlineData(1, 0, 18.049113, 66, 46.753070, 66)]
        [InlineData(2, 0, 31.275580, 66, 88.724420, 66)]
        [InlineData(1, 2, 18.049113, 51, 46.753070, 61)]
        [InlineData(0, 3, 3.697, 36, 3.697, 56)]
        public void ATextOfAMirroredInsertScaledAlike_IsPlacedByItsWordsBeforeTheScale(
            int horizontal,
            int vertical,
            double firstX,
            double firstY,
            double secondX,
            double secondY
        )
        {
            DxfDBText text = Exploded((DxfTextHorizontalMode)horizontal, (DxfTextVerticalMode)vertical, -2, 2, 2, 0);

            Assert.Equal(20.0, text.Height, 6);
            Assert.False(text.IsMirroredInX || text.IsMirroredInY);
            Assert.Equal(firstY, text.Position.Y, 2);
            Assert.Equal(firstX, text.Position.X, 2);
            Assert.Equal(secondX, text.AlignmentPoint.X, 2);
            Assert.Equal(secondY, text.AlignmentPoint.Y, 2);
        }

        [Theory]
        // Mirrored and not scaled alike, turned: upside down (71 of 4), half a turn from the turned text a mirror would leave.
        [InlineData(1, 35, 86.158211, 50.074072, 62.645307, 33.610159, 3.75245789)]
        [InlineData(1, 110, 96.345934, 36.649030, 106.163265, 9.676134, 5.06145483)]
        [InlineData(1, 250, 111.381015, 57.878648, 121.198347, 84.851544, 1.22173048)]
        [InlineData(4, 35, 89.026093, 45.978312, 62.645307, 33.610159, 3.75245789)]
        [InlineData(4, 110, 101.044397, 38.359131, 106.163265, 9.676134, 5.06145483)]
        [InlineData(4, 250, 106.682552, 59.588748, 121.198347, 84.851544, 1.22173048)]
        public void ACentredOrMiddleTextOfAMirroredUnevenInsertTurned_IsUpsideDown(
            int horizontal,
            double rotation,
            double firstX,
            double firstY,
            double secondX,
            double secondY,
            double angle
        )
        {
            DxfDBText text = Exploded(
                (DxfTextHorizontalMode)horizontal,
                DxfTextVerticalMode.TextBase,
                -2,
                1,
                1,
                rotation
            );

            Assert.True(text.IsMirroredInY);
            Assert.False(text.IsMirroredInX);
            Assert.Equal(0.0, Math.IEEERemainder(text.Rotation - angle, 2 * Math.PI), 6);
            Assert.Equal(2.0, text.WidthFactor, 6);
            At(firstX, firstY, text.Position);
            At(secondX, secondY, text.AlignmentPoint);
        }
    }
}
