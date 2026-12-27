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
        public void AnEntityAddedOrErased_StaysSo(bool added)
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

            Set(insert, 150.0);

            DxfEntity[] drawn = insert.BlockTableRecord.ToArray();
            Assert.Equal(added ? 3 : 1, drawn.Length);
            Assert.Equal(150.0, ((DxfLine)drawn[0]).EndPoint.X, 9);

            // And the next set, in the same drawing and after saving it, keeps them so.
            DxfBlockReference again = Insert(DxfDatabase.Parse(insert.Item.File.Database.ToText()));
            Set(again, 170.0);
            Assert.Equal(added ? 3 : 1, again.BlockTableRecord.Count());
        }

        [Fact]
        public void APolylineOfTheBlockWithAVertexMore_IsRefused()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "P" };
            db.BlockTable.Add(block);
            var shape = new DxfPolyline();
            shape.AddVertexAt(0, new GeoPoint2(0, 0), 0, 0, 0);
            shape.AddVertexAt(1, new GeoPoint2(100, 0), 0, 0, 0);
            block.AppendEntity(shape);
            DxfBlockLinearParameter width = block.AddLinearParameter("W", "", At(0, 0), At(100, 0), -20, null);
            block.AddStretchAction(width, new GeoPoint2(80, -10), new GeoPoint2(110, 60), new DxfEntity[] { shape });
            db = DxfDatabase.Parse(db.ToText());
            db.ModelSpace.AppendEntity(new DxfBlockReference(At(0, 0), db.BlockTable["P"]));
            Set(Insert(db), 130.0);
            Insert(db).BlockTableRecord.OfType<DxfPolyline>().Single().AddVertexAt(2, new GeoPoint2(0, 25), 0, 0, 0);

            Refused(Insert(DxfDatabase.Parse(db.ToText())), "is not the shape the values give");
        }

        [Fact]
        public void AnInsertThatKeepsNoEntry_IsNoDynamicBlock()
        {
            DxfBlockReference insert = Drawn(
                anonymous => anonymous.OfType<DxfCircle>().Single().Center = At(21, 82),
                keepsValues: false
            );

            Assert.False(insert.IsDynamicBlock);
            Assert.Empty(insert.DynamicBlockReferencePropertyCollection);
        }

        [Fact]
        public void AnInsertWhoseEntryKeepsNoValues_IsStillADynamicBlock()
        {
            DxfBlockReference insert = Drawn(_ => { });
            var entry = (DxfDBDictionary)
                insert.ExtensionDictionary.First(x => x.Key == "AcDbBlockRepresentation").Value;
            entry.Remove("AppDataCache");

            Assert.True(Insert(DxfDatabase.Parse(insert.Item.File.Database.ToText())).IsDynamicBlock);
        }

        [Fact]
        public void ADefinitionChangedInMemory_IsNotLaidOnItsStaleBlock()
        {
            DxfBlockReference insert = Drawn(_ => { });
            insert.Item.File.Database.BlockTable["R"].OfType<DxfCircle>().Single().Radius = 9;

            Set(insert, 150.0);

            Assert.Equal(9.0, insert.BlockTableRecord.OfType<DxfCircle>().Single().Radius, 9);
        }

        // A block this drawing has kept as drawn otherwise, its definition then changed and not yet saved by
        // UpdateAnonymousBlocks: what it kept says nothing of the new definition.
        [Fact]
        public void ADefinitionChangedAfterASetOnABlockDrawnOff_IsDrawnFromTheValues()
        {
            DxfBlockReference insert = Drawn(anonymous => anonymous.OfType<DxfCircle>().Single().Center = At(21, 82));
            Set(insert, 150.0);
            Assert.Equal(21.0, insert.BlockTableRecord.OfType<DxfCircle>().Single().Center.X, 9);
            insert.Item.File.Database.BlockTable["R"].OfType<DxfCircle>().Single().Radius = 9;

            Set(insert, 170.0);

            DxfCircle circle = insert.BlockTableRecord.OfType<DxfCircle>().Single();
            Assert.Equal(9.0, circle.Radius, 9);
            Assert.Equal(20.0, circle.Center.X, 9);
        }

        // A line W measures and a circle nothing holds, one INSERT set to 130 and the line or the circle moved in its
        // anonymous block.
        private static DxfBlockReference Constrained(Func<DxfBlockTableRecord, DxfEntity> moved)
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
            moved(Insert(db).BlockTableRecord).TransformBy(GeoTransform3.Translation(new GeoVector3(1, 2, 0)));

            return Insert(DxfDatabase.Parse(db.ToText()));
        }

        [Fact]
        public void AConstrainedBlockDrawnOff_IsRefused() =>
            Refused(Constrained(anonymous => anonymous.OfType<DxfLine>().Single()), "has constraints");

        // AutoCAD 2021 left a circle no constraint holds where it was moved to as the width was set again.
        [Fact]
        public void WhatNoConstraintHoldsOfAConstrainedBlockDrawnOff_StaysAsDrawn()
        {
            DxfBlockReference insert = Constrained(anonymous => anonymous.OfType<DxfCircle>().Single());

            Set(insert, 150.0);

            DxfCircle circle = insert.BlockTableRecord.OfType<DxfCircle>().Single();
            Assert.Equal(21.0, circle.Center.X, 9);
            Assert.Equal(82.0, circle.Center.Y, 9);
            DxfLine line = insert.BlockTableRecord.OfType<DxfLine>().Single();
            Assert.Equal(150.0, line.EndPoint.X - line.StartPoint.X, 9);
        }
    }
}
