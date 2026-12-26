using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The scale factors, angle and normal of an INSERT mirrored, or left by EXPLODE of a block that holds it mirrored, as
    /// AutoCAD 2021 writes them: its factor along x turned round, the one along y kept (probe G20, 60 nestings of mirrored,
    /// turned and tilted inserts; the cases here are four of them).
    /// </summary>
    public class DxfExplodeNestedMirrorTests
    {
        private static void Is(
            DxfBlockReference insert,
            GeoVector3 factors,
            double angle,
            GeoVector3 normal,
            int digits = 7
        )
        {
            Assert.Equal(factors.X, insert.ScaleFactors.X, 9);
            Assert.Equal(factors.Y, insert.ScaleFactors.Y, 9);
            Assert.Equal(factors.Z, insert.ScaleFactors.Z, 9);
            Assert.Equal(angle, insert.Rotation, digits);
            Assert.Equal(normal.X, insert.Normal.X, 6);
            Assert.Equal(normal.Y, insert.Normal.Y, 6);
            Assert.Equal(normal.Z, insert.Normal.Z, 6);
        }

        private static DxfBlockReference Insert(
            DxfBlockTableRecord owner,
            DxfBlockTableRecord block,
            GeoVector3 factors,
            double angle,
            GeoVector3 normal
        )
        {
            var insert = new DxfBlockReference(new GeoPoint3(100, 50, 0), block);
            owner.AppendEntity(insert);
            insert.Normal = normal;
            insert.ScaleFactors = factors;
            insert.Rotation = angle;
            return insert;
        }

        [Theory]
        // Inner: factors, angle; outer: factors, angle, normal; then what AutoCAD leaves.
        [InlineData(
            new double[] { -2, 2, 2, 4.71238898038469, -1, -1, -1, 0.5235987755982988, 0, 0, 1 },
            new double[] { 2, 2, 2, 4.1887902, 0, 0, -1 }
        )]
        [InlineData(
            new double[] { -1, 1, -1, 0.5235987755982988, -0.5, 0.5, 0.5, 0.5235987755982988, 0, 0, 1 },
            new double[] { 0.5, 0.5, -0.5, 0, 0, 0, 1 }
        )]
        [InlineData(
            new double[]
            {
                -2,
                -2,
                -2,
                3.141592653589793,
                -0.5,
                -0.5,
                -0.5,
                0.5319709898605254,
                -0.5430394809483406,
                -0.6568208841761553,
                0.5231581484039128,
            },
            new double[] { 1, -1, -1, 5.75121432, 0.54303948, 0.65682088, -0.52315815 }
        )]
        [InlineData(
            new double[] { -2, 2, 2, 1.5707963267948966, 2, 2, -2, 4.71238898038469, 0, 0, 1 },
            new double[] { 4, 4, 4, 3.14159265, 0, 0, 1 }
        )]
        public void ExplodedOutOfAMirroredInsert_ItIsWrittenAsAutoCADWritesIt(double[] given, double[] left)
        {
            var db = new DxfDatabase("AC1032");
            var inner = new DxfBlockTableRecord { Name = "A" };
            var outer = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(inner);
            db.BlockTable.Add(outer);
            inner.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 3, 1)));
            // Case 24 of the probe held its inner INSERT with the normal turned down.
            var down = given[0] == -2 && given[7] == 4.71238898038469 ? -1 : 1;
            Insert(outer, inner, new GeoVector3(given[0], given[1], given[2]), given[3], new GeoVector3(0, 0, down));
            DxfBlockReference placed = Insert(
                db.ModelSpace,
                outer,
                new GeoVector3(given[4], given[5], given[6]),
                given[7],
                new GeoVector3(given[8], given[9], given[10])
            );

            DxfBlockReference piece = placed.Explode().OfType<DxfBlockReference>().Single();

            Is(piece, new GeoVector3(left[0], left[1], left[2]), left[3], new GeoVector3(left[4], left[5], left[6]));
        }

        [Theory]
        [InlineData(0, 1, -1, 1, 0.0)]
        [InlineData(1, 0, -1, 1, Math.PI)]
        [InlineData(1, 1, -1, 1, 1.5 * Math.PI)]
        public void Mirrored_ItsFactorAlongXIsTurned(double x, double y, double sx, double sy, double angle)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "A" };
            db.BlockTable.Add(block);
            DxfBlockReference insert = Insert(db.ModelSpace, block, new GeoVector3(1, 1, 1), 0, GeoVector3.ZAxis);
            var across = new GeoVector3(-y, x, 0).Normalize();

            insert.TransformBy(GeoTransform3.Mirror(new GeoPlane3(new GeoPoint3(0, 0, 0), across)));

            Is(insert, new GeoVector3(sx, sy, 1), angle, GeoVector3.ZAxis);
        }

        [Theory]
        // Inner: factors, angle, normal's z; outer: the same; then what AutoCAD leaves: factors, angle, normal's z.
        [InlineData(
            new double[] { 1, -1, 1, 0, -1 },
            new double[] { 0.5, 1, 0.5, 0, -1 },
            new double[] { 0.5, 1, -0.5, 180, -1 }
        )]
        [InlineData(
            new double[] { 2, -2, -2, 90, -1 },
            new double[] { 2, -1, 1, 181.93212063141732, 1 },
            new double[] { 2, 4, -2, 88.0679, -1 }
        )]
        [InlineData(
            new double[] { -0.5, -0.5, 0.5, 0, -1 },
            new double[] { -2, 1, 2, 0, -1 },
            new double[] { 1, 0.5, -1, 180, -1 }
        )]
        [InlineData(
            new double[] { -2, -2, -2, 90, -1 },
            new double[] { 1, -2, -2, 316.69484644974335, 1 },
            new double[] { 4, 2, -4, 46.6948, 1 }
        )]
        public void ExplodedOutOfAnUnevenInsert_ItsFactorsAlongXAndYArePositive(
            double[] inner,
            double[] outer,
            double[] left
        )
        {
            DxfBlockReference piece = Nested(inner, outer, null).Explode().OfType<DxfBlockReference>().Single();

            Is(
                piece,
                new GeoVector3(left[0], left[1], left[2]),
                left[3] * Math.PI / 180.0,
                new GeoVector3(0, 0, left[4]),
                4
            );
        }

        [Fact]
        public void AnArrayExplodedOutOfAnUnevenInsert_ItsSpacingsTurnWithItsAxes()
        {
            // An array of 3 columns 30 apart by 2 rows 20 apart, scaled (1, 1, -1) and turned 270 degrees, out of an INSERT of
            // (1, -2, 2) turned 270 degrees: AutoCAD 2021 leaves (2, 1, 2) at 180 degrees about -z, spacings 60 and 20.
            var array = new DxfMInsertBlock
            {
                Columns = 3,
                Rows = 2,
                ColumnSpacing = 30,
                RowSpacing = 20,
            };
            DxfBlockReference placed = Nested(
                new double[] { 1, 1, -1, 270, 1 },
                new double[] { 1, -2, 2, 270, 1 },
                array
            );

            var piece = (DxfMInsertBlock)placed.Explode().Single();

            Is(piece, new GeoVector3(2, 1, 2), Math.PI, new GeoVector3(0, 0, -1), 4);
            Assert.Equal(60.0, piece.ColumnSpacing, 9);
            Assert.Equal(20.0, piece.RowSpacing, 9);
        }

        [Theory]
        [InlineData(-2, 2, 2)]
        [InlineData(2, -2, 2)]
        [InlineData(-3, 1, 1)]
        public void TheAttributeOfAnInsertExplodedOutOfAMirroredOne_IsReadableAsATextBesideItIs(
            double x,
            double y,
            double z
        )
        {
            var db = new DxfDatabase("AC1032")
            {
                FontSearchPath = Environment.GetFolderPath(Environment.SpecialFolder.Fonts),
            };
            var style = new DxfTextStyleTableRecord { Name = "AR", FileName = "arial.ttf" };
            db.TextStyleTable.Add(style);
            var inner = new DxfBlockTableRecord { Name = "A" };
            var outer = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(inner);
            db.BlockTable.Add(outer);
            outer.AppendEntity(
                new DxfDBText
                {
                    TextString = "ABC",
                    Height = 10,
                    TextStyleName = "AR",
                    Position = new GeoPoint3(20, 8, 0),
                }
            );
            var held = new DxfBlockReference(new GeoPoint3(0, 0, 0), inner);
            outer.AppendEntity(held);
            held.AttributeCollection.AppendAttribute(
                new DxfAttributeReference(new GeoPoint3(20, 8, 0), "ABC", "T", style) { Height = 10 }
            );
            var placed = new DxfBlockReference(new GeoPoint3(100, 50, 0), outer)
            {
                ScaleFactors = new GeoVector3(x, y, z),
            };
            db.ModelSpace.AppendEntity(placed);

            IReadOnlyList<DxfEntity> pieces = placed.Explode();

            DxfDBText text = pieces.OfType<DxfDBText>().Single();
            DxfAttributeReference mark = pieces.OfType<DxfBlockReference>().Single().AttributeCollection.Single();
            Assert.Equal(text.Position.X, mark.Position.X, 6);
            Assert.Equal(text.Position.Y, mark.Position.Y, 6);
            Assert.Equal(text.Rotation, mark.Rotation, 7);
            Assert.Equal(text.Normal.Z, mark.Normal.Z, 6);
            Assert.Equal(text.Height, mark.Height, 6);
            Assert.Equal(text.IsMirroredInX, mark.IsMirroredInX);
            Assert.Equal(text.IsMirroredInY, mark.IsMirroredInY);
        }

        [Fact]
        public void UnderMirrtext_TheAttributeOfAnInsertExplodedOutOfAMirroredOne_StaysMirrored()
        {
            // AutoCAD 2021 with MIRRTEXT 1 leaves the attribute as the mirror takes it, backwards (probe G20: 71 of 2).
            var db = new DxfDatabase("AC1032")
            {
                FontSearchPath = Environment.GetFolderPath(Environment.SpecialFolder.Fonts),
                Mirrtext = true,
            };
            var style = new DxfTextStyleTableRecord { Name = "AR", FileName = "arial.ttf" };
            db.TextStyleTable.Add(style);
            var inner = new DxfBlockTableRecord { Name = "A" };
            var outer = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(inner);
            db.BlockTable.Add(outer);
            var held = new DxfBlockReference(new GeoPoint3(0, 0, 0), inner);
            outer.AppendEntity(held);
            held.AttributeCollection.AppendAttribute(
                new DxfAttributeReference(new GeoPoint3(20, 8, 0), "ABC", "T", style) { Height = 10 }
            );
            var placed = new DxfBlockReference(new GeoPoint3(100, 50, 0), outer)
            {
                ScaleFactors = new GeoVector3(-2, 2, 2),
            };
            db.ModelSpace.AppendEntity(placed);

            DxfAttributeReference mark = placed
                .Explode()
                .OfType<DxfBlockReference>()
                .Single()
                .AttributeCollection.Single();

            // Its point the mirror image of (20, 8), its letters running from it towards -x.
            GeoPoint3 at = mark.Position;
            Assert.Equal(60.0, at.X, 6);
            Assert.Equal(66.0, at.Y, 6);
            Assert.Equal(mark.Normal.Z < 0.0, !mark.IsMirroredInX);
        }

        private static DxfBlockReference Nested(double[] inner, double[] outer, DxfMInsertBlock array)
        {
            var db = new DxfDatabase("AC1032");
            var a = new DxfBlockTableRecord { Name = "A" };
            var b = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(a);
            db.BlockTable.Add(b);
            a.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 3, 1)));

            DxfBlockReference held;

            if (array == null)
            {
                held = Insert(
                    b,
                    a,
                    new GeoVector3(inner[0], inner[1], inner[2]),
                    inner[3] * Math.PI / 180.0,
                    new GeoVector3(0, 0, inner[4])
                );
            }
            else
            {
                array.BlockTableRecord = a;
                b.AppendEntity(array);
                array.ScaleFactors = new GeoVector3(inner[0], inner[1], inner[2]);
                array.Rotation = inner[3] * Math.PI / 180.0;
                held = array;
            }

            return Insert(
                db.ModelSpace,
                b,
                new GeoVector3(outer[0], outer[1], outer[2]),
                outer[3] * Math.PI / 180.0,
                new GeoVector3(0, 0, outer[4])
            );
        }
    }
}
