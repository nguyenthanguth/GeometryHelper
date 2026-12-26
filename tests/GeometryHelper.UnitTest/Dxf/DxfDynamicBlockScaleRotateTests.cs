using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Two actions of one entity that do not commute, as a scale about one point and a turn about another: AutoCAD 2021 takes
    /// what is drawn by what the change does to it, so the block shows the order the values were set in. Each number is
    /// AutoCAD's, read back from the same block with the same sets.
    /// </summary>
    public class DxfDynamicBlockScaleRotateTests
    {
        private const double Quarter = Math.PI / 2;

        private static GeoPoint3 At(double x, double y) => new GeoPoint3(x, y, 0);

        private static DxfCircle Circle(DxfBlockTableRecord block)
        {
            var circle = new DxfCircle(At(40, 80), new GeoVector3(0, 0, 1), 3);
            block.AppendEntity(circle);
            return circle;
        }

        // S scales about (0, 0), A turns about (0, 60).
        private static void ScaleAndRotate(DxfBlockTableRecord block, DxfEntity held)
        {
            DxfBlockLinearParameter size = block.AddLinearParameter("S", "", At(0, 0), At(100, 0), -20, null);
            block.AddScaleAction(size, new[] { held });
            DxfBlockRotationParameter angle = block.AddRotationParameter("A", "", At(0, 60), 30, 0);
            block.AddRotateAction(angle, new[] { held });
        }

        private static DxfBlockReference Inserted(Action<DxfBlockTableRecord> add)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            add(block);
            db = DxfDatabase.Parse(db.ToText());
            var insert = new DxfBlockReference(At(0, 0), db.BlockTable["B"]);
            db.ModelSpace.AppendEntity(insert);

            foreach (DxfAttributeDefinition definition in db.BlockTable["B"].OfType<DxfAttributeDefinition>())
            {
                var attribute = new DxfAttributeReference();
                attribute.SetAttributeFromBlock(definition, insert.BlockTransform);
                insert.AttributeCollection.AppendAttribute(attribute);
            }

            return insert;
        }

        private static DxfBlockReference Set(DxfBlockReference insert, string name, object value, bool reopen = false)
        {
            if (reopen)
            {
                string handle = insert.Handle;
                insert = DxfDatabase
                    .Parse(insert.Item.File.Database.ToText())
                    .ModelSpace.OfType<DxfBlockReference>()
                    .Single(r => r.Handle == handle);
            }

            insert.DynamicBlockReferencePropertyCollection.First(p => p.PropertyName == name).Value = value;
            return insert;
        }

        private static void Near(double x, double y, GeoPoint3 point) =>
            Assert.True(
                Math.Abs(point.X - x) < 1e-3 && Math.Abs(point.Y - y) < 1e-3,
                "(" + point.X + ", " + point.Y + ") for (" + x + ", " + y + ")"
            );

        private static GeoPoint3 Centre(DxfBlockReference insert) =>
            insert.BlockTableRecord.OfType<DxfCircle>().Single().Center;

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AScaleSetAfterATurn_ScalesWhatIsDrawn(bool reopen)
        {
            DxfBlockReference insert = Inserted(b => ScaleAndRotate(b, Circle(b)));
            insert = Set(insert, "S", 130.0, reopen);
            Near(52, 104, Centre(insert));
            insert = Set(insert, "A", Quarter, reopen);
            Near(-44, 112, Centre(insert));
            insert = Set(insert, "S", 210.0, reopen);
            Near(-71.0769, 180.9231, Centre(insert));
            Assert.Equal(6.3, insert.BlockTableRecord.OfType<DxfCircle>().Single().Radius, 4);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ATurnTakenBack_DoesNotBringTheBlockBack(bool reopen)
        {
            DxfBlockReference insert = Inserted(b => ScaleAndRotate(b, Circle(b)));
            insert = Set(insert, "A", Quarter, reopen);
            Near(-20, 100, Centre(insert));
            insert = Set(insert, "S", 130.0, reopen);
            Near(-26, 130, Centre(insert));
            insert = Set(insert, "A", 0.0, reopen);

            // S 130 alone draws the circle at (52, 104).
            Near(70, 86, Centre(insert));
        }

        [Fact]
        public void AMoveOfAFlippedEntity_IsFlippedWithIt()
        {
            DxfBlockReference insert = Inserted(b =>
            {
                DxfCircle circle = Circle(b);
                DxfBlockLinearParameter height = b.AddLinearParameter("H", "", At(0, 0), At(0, 50), 20, null);
                b.AddMoveAction(height, new DxfEntity[] { circle });
                DxfBlockFlipParameter flip = b.AddFlipParameter("F", "", At(0, 0), At(70, 70));
                b.AddFlipAction(flip, new DxfEntity[] { circle });
            });
            insert = Set(insert, "F", (short)1);
            Near(80, 40, Centre(insert));
            insert = Set(insert, "H", 85.0);
            Near(115, 40, Centre(insert));
        }

        // A polar stretch of another entity has nothing to do with where an ATTRIB goes: as with none, which is AutoCAD 2021's
        // answer for the scale and the turn of one entity.
        [Fact]
        public void AnAttributeUnderATurnAndAScale_GoesAsItsDefinition_BesideAPolarStretchOfAnother()
        {
            DxfBlockReference insert = Inserted(b =>
            {
                var definition = new DxfAttributeDefinition
                {
                    Position = At(40, 80),
                    Height = 4,
                    Tag = "T",
                    TextString = "xy",
                    LockPositionInBlock = true,
                };
                b.AppendEntity(definition);
                ScaleAndRotate(b, definition);
                var line = new DxfLine(At(40, 100), At(70, 100));
                b.AppendEntity(line);
                DxfBlockPolarParameter polar = b.AddPolarParameter(
                    "D",
                    "",
                    "G",
                    "",
                    At(0, 100),
                    At(60, 100),
                    20,
                    null,
                    null
                );
                b.AddPolarStretchAction(
                    polar,
                    new GeoPoint2(50, 90),
                    new GeoPoint2(90, 120),
                    new DxfEntity[] { line },
                    new DxfEntity[0]
                );
            });
            insert = Set(insert, "S", 130.0);
            insert = Set(insert, "A", Quarter);
            insert = Set(insert, "S", 210.0);

            Near(-71.0769, 180.9231, insert.BlockTableRecord.OfType<DxfAttributeDefinition>().Single().Position);
            Near(-71.0769, 180.9231, insert.AttributeCollection.Single().Position);
        }

        [Fact]
        public void AnAttributeGoesWithItsDefinition()
        {
            DxfBlockReference insert = Inserted(b =>
            {
                var definition = new DxfAttributeDefinition
                {
                    Position = At(40, 80),
                    Height = 4,
                    Tag = "T",
                    TextString = "xy",
                    LockPositionInBlock = true,
                };
                b.AppendEntity(definition);
                ScaleAndRotate(b, definition);
            });
            insert = Set(insert, "A", Quarter);
            Near(-20, 100, insert.AttributeCollection.Single().Position);
            insert = Set(insert, "S", 130.0);
            Near(-26, 130, insert.BlockTableRecord.OfType<DxfAttributeDefinition>().Single().Position);
            Near(-26, 130, insert.AttributeCollection.Single().Position);
        }
    }
}
