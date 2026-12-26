using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A copy of the INSERT of a dynamic block keeps the values it is set to, as AutoCAD 2021's COPY, DeepCloneObjects,
    /// WblockCloneObjects, and WBLOCK with INSERT keep the entry AcDbBlockRepresentation of its extension dictionary.
    /// </summary>
    public class DxfDynamicBlockCopiedValuesTests
    {
        private static GeoPoint3 At(double x, double y) => new GeoPoint3(x, y, 0);

        // A circle S scales about (0, 0) and A turns about (0, 60).
        private static DxfDatabase Holding(double x)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            var circle = new DxfCircle(At(x, 80), new GeoVector3(0, 0, 1), 3);
            block.AppendEntity(circle);
            DxfBlockLinearParameter size = block.AddLinearParameter("S", "", At(0, 0), At(100, 0), -20, null);
            block.AddScaleAction(size, new DxfEntity[] { circle });
            DxfBlockRotationParameter angle = block.AddRotationParameter("A", "", At(0, 60), 30, 0);
            block.AddRotateAction(angle, new DxfEntity[] { circle });
            return DxfDatabase.Parse(db.ToText());
        }

        private static DxfBlockReference Inserted()
        {
            DxfDatabase db = Holding(40);
            var insert = new DxfBlockReference(At(0, 0), db.BlockTable["B"]);
            db.ModelSpace.AppendEntity(insert);
            Set(insert, "S", 130.0);
            return insert;
        }

        private static DxfDynamicBlockReferenceProperty Property(DxfBlockReference insert, string name) =>
            insert.DynamicBlockReferencePropertyCollection.First(p => p.PropertyName == name);

        private static void Set(DxfBlockReference insert, string name, double value) =>
            Property(insert, name).Value = value;

        private static GeoPoint3 Centre(DxfBlockReference insert) =>
            insert.BlockTableRecord.OfType<DxfCircle>().Single().Center;

        private static void Near(double x, double y, GeoPoint3 point)
        {
            Assert.Equal(x, point.X, 3);
            Assert.Equal(y, point.Y, 3);
        }

        [Theory]
        [InlineData("Clone")]
        [InlineData("WblockCloneObjects")]
        [InlineData("GetTransformedCopy")]
        public void ACopyInTheSameDrawing_ReadsAsItsOriginalAndIsSetAsIt(string how)
        {
            DxfBlockReference insert = Inserted();
            DxfDatabase db = insert.Item.File.Database;
            DxfBlockReference copy;

            if (how == "WblockCloneObjects")
            {
                copy = (DxfBlockReference)db.WblockCloneObjects(new DxfEntity[] { insert }, db.ModelSpace)[0];
            }
            else
            {
                copy =
                    how == "Clone"
                        ? (DxfBlockReference)insert.Clone()
                        : (DxfBlockReference)
                            insert.GetTransformedCopy(GeoTransform3.Translation(new GeoVector3(500, 0, 0)));
                db.ModelSpace.AppendEntity(copy);
            }

            Assert.Equal(130.0, (double)Property(copy, "S").Value, 9);

            Set(copy, "A", System.Math.PI / 2);
            Assert.Equal(130.0, (double)Property(copy, "S").Value, 9);
            Near(-44, 112, Centre(copy));

            // The original keeps its own.
            Near(52, 104, Centre(insert));
        }

        [Fact]
        public void ACopyOfACopyInNoDrawing_KeepsTheValues()
        {
            DxfBlockReference insert = Inserted();
            var copy = (DxfBlockReference)((DxfBlockReference)insert.Clone()).Clone();
            insert.Item.File.Database.ModelSpace.AppendEntity(copy);

            Assert.Equal(130.0, (double)Property(copy, "S").Value, 9);
        }

        // The other drawing keeps its own block B, its circle elsewhere: what was brought is changed as it is drawn, as
        // AutoCAD 2021 changed it after WblockCloneObjects, not drawn anew from the other block.
        [Fact]
        public void ACopyIntoADrawingWithAnotherBlockOfTheName_IsChangedAsItIsDrawn()
        {
            DxfBlockReference insert = Inserted();
            DxfDatabase other = Holding(60);

            insert.Item.File.Database.WblockCloneObjects(new DxfEntity[] { insert }, other.ModelSpace);
            DxfBlockReference copy = other.ModelSpace.OfType<DxfBlockReference>().Single();
            Set(copy, "A", System.Math.PI / 2);

            Near(-44, 112, Centre(copy));
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void ABlockLeftByItsSetsAndCopiedIntoAnotherDrawing_IsSetAsItWas(bool wholeDrawing, bool saved)
        {
            DxfBlockReference insert = Inserted();
            Set(insert, "A", System.Math.PI / 2);
            Set(insert, "S", 210.0);
            Near(-71.0769, 180.9231, Centre(insert));

            if (saved)
            {
                // As read from a file, none of its blocks written since.
                DxfDatabase read = DxfDatabase.Parse(insert.Item.File.Database.ToText());
                insert = read.ModelSpace.OfType<DxfBlockReference>().Single();
            }

            var other = new DxfDatabase("AC1032");

            if (wholeDrawing)
            {
                other.Insert(GeoTransform3.Identity, insert.Item.File.Database, false);
            }
            else
            {
                insert.Item.File.Database.WblockCloneObjects(new DxfEntity[] { insert }, other.ModelSpace);
            }

            DxfBlockReference copy = other.ModelSpace.OfType<DxfBlockReference>().Single();

            // Turned back, what is drawn turns back about (0, 60); drawn from the values it would stand at (84, 168).
            Set(copy, "A", 0.0);
            Near(120.9231, 131.0769, Centre(copy));
        }
    }
}
