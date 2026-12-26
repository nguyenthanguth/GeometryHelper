using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Anonymous blocks drawn otherwise than the values give whose change the library does not work out are refused by name,
    /// not drawn anew with nothing said. AutoCAD 2021 changes such a block as it stands: an entity added to it stays, one
    /// erased stays erased, and an INSERT of it that keeps no values has no properties.
    /// </summary>
    public class DxfDynamicBlockDrawnOtherwiseTests
    {
        private static GeoPoint3 At(double x, double y) => new GeoPoint3(x, y, 0);

        // A line 100 long that W stretches, and a circle above it; one INSERT set to 130, its anonymous block changed by the
        // test, the drawing read back.
        private static DxfBlockReference Drawn(Action<DxfBlockTableRecord> change, bool keepsValues = true)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "R" };
            db.BlockTable.Add(block);
            var line = new DxfLine(At(0, 0), At(100, 0));
            block.AppendEntity(line);
            block.AppendEntity(new DxfCircle(At(20, 80), new GeoVector3(0, 0, 1), 5));
            DxfBlockLinearParameter width = block.AddLinearParameter("W", "", At(0, 0), At(100, 0), -20, null);
            block.AddStretchAction(width, new GeoPoint2(80, -10), new GeoPoint2(110, 60), new DxfEntity[] { line });
            db = DxfDatabase.Parse(db.ToText());
            db.ModelSpace.AppendEntity(new DxfBlockReference(At(0, 0), db.BlockTable["R"]));
            Set(Insert(db), 130.0);
            DxfBlockReference insert = Insert(db);
            change(insert.BlockTableRecord);

            if (!keepsValues)
            {
                insert.ExtensionDictionary.Remove("AcDbBlockRepresentation");
            }

            return Insert(DxfDatabase.Parse(db.ToText()));
        }

        private static DxfBlockReference Insert(DxfDatabase db) => db.ModelSpace.OfType<DxfBlockReference>().Single();

        private static void Set(DxfBlockReference insert, double width) =>
            insert.DynamicBlockReferencePropertyCollection.First(p => p.PropertyName == "W").Value = width;

        private static void Refused(DxfBlockReference insert, string why)
        {
            var refusal = Assert.Throws<NotSupportedException>(() => Set(insert, 150.0));
            Assert.Contains(why, refusal.Message);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AnEntityAddedOrErased_IsRefused(bool added)
        {
            DxfBlockReference insert = Drawn(anonymous =>
            {
                if (added)
                {
                    anonymous.AppendEntity(new DxfLine(At(0, 0), At(1, 1)));
                }
                else
                {
                    anonymous.OfType<DxfCircle>().Single().Erase();
                }
            });

            Refused(insert, "other entities than the definition");
        }

        [Fact]
        public void ABlockOffThatKeepsNoValues_IsRefused()
        {
            DxfBlockReference insert = Drawn(
                anonymous => anonymous.OfType<DxfCircle>().Single().Center = At(21, 82),
                keepsValues: false
            );

            Refused(insert, "keeps no values of its own");
        }

        [Fact]
        public void ADefinitionChangedInMemory_IsNotLaidOnItsStaleBlock()
        {
            DxfBlockReference insert = Drawn(_ => { });
            insert.Item.File.Database.BlockTable["R"].OfType<DxfCircle>().Single().Radius = 9;

            Set(insert, 150.0);

            Assert.Equal(9.0, insert.BlockTableRecord.OfType<DxfCircle>().Single().Radius, 9);
        }

        [Fact]
        public void AConstrainedBlockDrawnOff_IsRefused()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "C" };
            db.BlockTable.Add(block);
            var line = new DxfLine(At(0, 0), At(100, 0));
            block.AppendEntity(line);
            block.AppendEntity(new DxfCircle(At(20, 80), new GeoVector3(0, 0, 1), 5));
            block.AddHorizontalConstraintParameter(
                "W",
                "",
                DxfConstraintReference.StartOf(line),
                DxfConstraintReference.EndOf(line),
                -20
            );
            db = DxfDatabase.Parse(db.ToText());
            db.ModelSpace.AppendEntity(new DxfBlockReference(At(0, 0), db.BlockTable["C"]));
            Set(Insert(db), 130.0);
            Insert(db)
                .BlockTableRecord.OfType<DxfCircle>()
                .Single()
                .TransformBy(GeoTransform3.Translation(new GeoVector3(1, 2, 0)));

            Refused(Insert(DxfDatabase.Parse(db.ToText())), "has constraints");
        }
    }
}
