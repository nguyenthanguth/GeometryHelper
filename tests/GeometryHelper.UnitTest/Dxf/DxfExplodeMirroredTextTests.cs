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
