using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A TEXT written backwards or upside down under a mirrored INSERT and under MIRROR, as AutoCAD 2021 leaves it
    /// (accoreconsole, MIRRTEXT 0): turned over, its flags kept, on the normal (0, 0, 1). "Wpg 17" of Arial 7 high and 0.8 wide,
    /// turned 10 degrees, held by the points (4, -6) or (31, 9) as AutoCAD stored them.
    /// </summary>
    public class DxfTextBackwardMirrorTests
    {
        [Theory]
        // An INSERT scaled (-1, 1, 1), then one scaled (1.6, -1.6, 1.6) turned 250 degrees, of backwards and upside-down texts.
        [InlineData(2, 0, 0, 4.0, -6.0, -1.0, 1.0, 1.0, 0.0, 122.29557618, 39.36338045, 7.0, 6.10865238)]
        [InlineData(2, 1, 2, 44.88346080, 7.89403558, -3.0, 3.0, 3.0, 61.0, 86.82536102, 22.51306502, 21.0, 0.89011792)]
        [InlineData(
            6,
            1,
            0,
            44.27569218,
            11.34086272,
            1.6,
            -1.6,
            1.6,
            250.0,
            84.12496385,
            33.64019488,
            11.2,
            1.04719755
        )]
        public void ExplodedOutOfAMirroredInsert_ItIsTurnedOver(
            int generation,
            int horizontal,
            int vertical,
            double x,
            double y,
            double sx,
            double sy,
            double sz,
            double turn,
            double expectedX,
            double expectedY,
            double height,
            double rotation
        )
        {
            DxfDatabase db = Drawing();
            var block = new DxfBlockTableRecord { Name = "T" };
            db.BlockTable.Add(block);
            block.AppendEntity(Text(generation, horizontal, vertical, x, y));
            var insert = new DxfBlockReference(new GeoPoint3(100, 50, 0), block)
            {
                ScaleFactors = new GeoVector3(sx, sy, sz),
                Rotation = turn * Math.PI / 180,
            };
            db.ModelSpace.AppendEntity(insert);

            var text = (DxfDBText)insert.Explode().Single();

            Expect(text, generation, expectedX, expectedY, height, rotation);
        }

        [Fact]
        public void AnAlignedBackwardsText_IsShapedAnewOutOfAScaledMirroredInsert()
        {
            // Aligned on (4, -6) and (31, 9): out of an INSERT scaled (-3, 3, 3) turned 61 degrees its points stay as far apart.
            DxfDatabase db = Drawing();
            var block = new DxfBlockTableRecord { Name = "T" };
            db.BlockTable.Add(block);
            DxfDBText made = Text(2, 3, 0, 4, -6);
            made.Rotation = 209.0546040990771 * Math.PI / 180;
            block.AppendEntity(made);
            var insert = new DxfBlockReference(new GeoPoint3(100, 50, 0), block)
            {
                ScaleFactors = new GeoVector3(-3, 3, 3),
                Rotation = 61 * Math.PI / 180,
            };
            db.ModelSpace.AppendEntity(insert);

            var text = (DxfDBText)insert.Explode().Single();

            Expect(text, 2, 31.29797322, -18.24977302, 8.01930103, 3.69914499);
            Assert.Equal(57.50712858, text.AlignmentPoint.X, 4);
            Assert.Equal(-1.90718523, text.AlignmentPoint.Y, 4);
        }

        [Theory]
        // MIRROR about the upright line x = 40, then about the x axis.
        [InlineData(2, 0, 0, 4.0, -6.0, true, 102.29557618, -10.63661955, 6.10865238)]
        [InlineData(4, 2, 0, 4.44861564, 4.31827456, true, 49.0, 9.0, 6.10865238)]
        [InlineData(4, 1, 2, 17.29273406, 9.10671371, false, 17.97968672, -5.21081155, 6.10865238)]
        public void Mirrored_ItIsTurnedOver(
            int generation,
            int horizontal,
            int vertical,
            double x,
            double y,
            bool upright,
            double expectedX,
            double expectedY,
            double rotation
        )
        {
            DxfDatabase db = Drawing();
            DxfDBText text = Text(generation, horizontal, vertical, x, y);
            db.ModelSpace.AppendEntity(text);

            text.TransformBy(
                GeoTransform3.Mirror(
                    new GeoPlane3(new GeoPoint3(40, 0, 0), upright ? new GeoVector3(1, 0, 0) : new GeoVector3(0, 1, 0))
                )
            );

            Expect(text, generation, expectedX, expectedY, 7.0, rotation);
        }

        [Theory]
        // Where AutoCAD stored the first point of each, held by (31, 9).
        [InlineData(2, 1, 2, 44.88346080, 7.89403558)]
        [InlineData(4, 2, 0, 4.44861564, 4.31827456)]
        [InlineData(6, 1, 0, 44.27569218, 11.34086272)]
        [InlineData(2, 4, 0, 44.70726594, 8.89328629)]
        public void ItsFirstPoint_IsWorkedOutFromItsSecond(
            int generation,
            int horizontal,
            int vertical,
            double x,
            double y
        )
        {
            DxfDatabase db = Drawing();
            DxfDBText text = Text(generation, horizontal, vertical, 0, 0);
            db.ModelSpace.AppendEntity(text);

            text.TextString = "Wpg 17.";
            text.TextString = "Wpg 17";

            Assert.Equal(x, text.Position.X, 4);
            Assert.Equal(y, text.Position.Y, 4);
        }

        private static DxfDatabase Drawing()
        {
            var db = new DxfDatabase("AC1032");
            db.FontSearchPath = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            db.TextStyleTable["Standard"].FileName = "arial.ttf";
            return db;
        }

        private static DxfDBText Text(int generation, int horizontal, int vertical, double x, double y)
        {
            var text = new DxfDBText
            {
                TextString = "Wpg 17",
                Position = new GeoPoint3(x, y, 0),
                Height = 7,
                WidthFactor = 0.8,
                Rotation = 10 * Math.PI / 180,
                IsMirroredInX = (generation & 2) != 0,
                IsMirroredInY = (generation & 4) != 0,
                HorizontalMode = (DxfTextHorizontalMode)horizontal,
                VerticalMode = (DxfTextVerticalMode)vertical,
            };

            if (horizontal != 0 || vertical != 0)
            {
                text.AlignmentPoint = new GeoPoint3(31, 9, 0);
            }

            return text;
        }

        private static void Expect(DxfDBText text, int generation, double x, double y, double height, double rotation)
        {
            Assert.Equal((generation & 2) != 0, text.IsMirroredInX);
            Assert.Equal((generation & 4) != 0, text.IsMirroredInY);
            Assert.Equal(1.0, text.Normal.Z, 6);
            Assert.Equal(x, text.Position.X, 4);
            Assert.Equal(y, text.Position.Y, 4);
            Assert.Equal(height, text.Height, 4);
            double turned = Math.IEEERemainder(text.Rotation - rotation, 2 * Math.PI);
            Assert.InRange(turned, -1e-6, 1e-6);
        }
    }
}
