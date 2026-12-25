using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A block properties table of a column of a user parameter of an angle: its cells are radians, the block's parameter is
    /// kept in degrees. AutoCAD 2021 read the column, set the parameter to 1.5708 radians by the row 1 and audited the
    /// drawing clean.
    /// </summary>
    public class DxfBlockTableUserAngleTests
    {
        private static DxfDatabase Plate()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "Plate" };
            db.BlockTable.Add(block);
            var bottom = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            var right = new DxfLine(new GeoPoint3(100, 0, 0), new GeoPoint3(100, 50, 0));
            block.AppendEntity(bottom);
            block.AppendEntity(right);
            DxfBlockLinearParameter width = block.AddLinearParameter(
                "Width",
                string.Empty,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                -10,
                null
            );
            block.AddStretchAction(
                width,
                new GeoPoint2(90, -5),
                new GeoPoint2(110, 55),
                new DxfEntity[] { bottom, right }
            );
            DxfBlockUserParameter angle = block.AddUserParameter("A", DxfUserParameterType.Angle, "30");
            block.AddBlockPropertiesTable(
                new GeoPoint3(0, -20, 0),
                new[]
                {
                    DxfBlockPropertiesTableColumn.Distance(width),
                    DxfBlockPropertiesTableColumn.UserParameter(angle),
                },
                new[]
                {
                    new DxfBlockPropertiesTableRow(100.0, Math.PI / 6),
                    new DxfBlockPropertiesTableRow(200.0, Math.PI / 2),
                }
            );
            db.ModelSpace.AppendEntity(new DxfBlockReference(GeoPoint3.Origin, block));
            return db;
        }

        private static DxfDynamicBlockReferenceProperty Property(DxfDatabase db, string name) =>
            db
                .ModelSpace.OfType<DxfBlockReference>()
                .Single()
                .DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == name);

        [Fact]
        public void ARowSetsAnAngleInRadians()
        {
            DxfDatabase db = Plate();
            Assert.Equal((short)0, Property(db, "Block Table1").Value);

            Property(db, "Block Table1").Value = (short)1;

            Assert.Equal(Math.PI / 2, (double)Property(db, "A").Value, 9);
            Assert.Equal(200.0, (double)Property(db, "Width").Value, 9);
            Assert.Equal((short)1, Property(db, "Block Table1").Value);
            DxfDatabase again = DxfDatabase.Parse(db.ToText());
            Assert.Equal(Math.PI / 2, (double)Property(again, "A").Value, 9);
            Assert.Equal((short)1, Property(again, "Block Table1").Value);
        }

        [Fact]
        public void TheAngleSetBackReadsTheFirstRowOnceTheWidthIsItsToo()
        {
            DxfDatabase db = Plate();
            Property(db, "Block Table1").Value = (short)1;

            Property(db, "A").Value = Math.PI / 6;
            Assert.Equal((short)(-1), Property(db, "Block Table1").Value);

            Property(db, "Width").Value = 100.0;
            Assert.Equal((short)0, Property(db, "Block Table1").Value);
        }

        [Fact]
        public void TheTableReadsBackItsRadians()
        {
            DxfDatabase db = DxfDatabase.Parse(Plate().ToText());
            DxfBlockPropertiesTable table = db.BlockTable["Plate"].BlockPropertiesTable;

            Assert.Equal(Math.PI / 6, (double)table.Rows[0].Values[1], 9);
        }
    }
}
