using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// An INSERT whose anonymous block is drawn otherwise than its values give: AutoCAD 2021 lays what a change does on the
    /// block as it is drawn. Each number is AutoCAD's, read back from the same block with every entity of the anonymous
    /// block moved by (1, 2) before the set.
    /// </summary>
    public class DxfDynamicBlockOwnStateTests
    {
        private static GeoPoint3 At(double x, double y) => new GeoPoint3(x, y, 0);

        private static DxfPolyline Rectangle(DxfBlockTableRecord block)
        {
            var rectangle = new DxfPolyline { Closed = true };
            rectangle.AddVertexAt(0, new GeoPoint2(0, 0), 0, 0, 0);
            rectangle.AddVertexAt(1, new GeoPoint2(100, 0), 0, 0, 0);
            rectangle.AddVertexAt(2, new GeoPoint2(100, 50), 0, 0, 0);
            rectangle.AddVertexAt(3, new GeoPoint2(0, 50), 0, 0, 0);
            block.AppendEntity(rectangle);
            return rectangle;
        }

        /// <summary>
        /// A rectangle 100 by 50 that Width stretches, a circle and a line above it that a turn, a flip or a scale takes,
        /// and an array where asked; one INSERT set to Width 130, its anonymous block moved by (1, 2), the drawing read back.
        /// </summary>
        private static DxfBlockReference Drawn(string kind)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "R" };
            db.BlockTable.Add(block);
            DxfPolyline rectangle = Rectangle(block);
            var circle = new DxfCircle(At(20, 80), new GeoVector3(0, 0, 1), 5);
            block.AppendEntity(circle);
            var line = new DxfLine(At(0, 80), At(40, 80));
            block.AppendEntity(line);
            DxfBlockLinearParameter width = block.AddLinearParameter("W", "", At(0, 0), At(100, 0), -20, null);
            block.AddStretchAction(
                width,
                new GeoPoint2(80, -10),
                new GeoPoint2(110, 60),
                new DxfEntity[] { rectangle }
            );

            if (kind == "turn")
            {
                DxfBlockRotationParameter angle = block.AddRotationParameter("A", "", At(0, 80), 30, 0);
                block.AddRotateAction(angle, new DxfEntity[] { circle, line });
            }
            else if (kind == "flip")
            {
                DxfBlockFlipParameter flip = block.AddFlipParameter("F", "", At(0, 70), At(100, 70));
                block.AddFlipAction(flip, new DxfEntity[] { circle, line });
            }
            else if (kind == "array")
            {
                block.AddArrayAction(width, new DxfEntity[] { circle }, 30);
            }

            db = DxfDatabase.Parse(db.ToText());
            db.ModelSpace.AppendEntity(new DxfBlockReference(At(0, 0), db.BlockTable["R"]));
            Set(Insert(db), "W", 130.0);

            foreach (DxfEntity entity in Insert(db).BlockTableRecord)
            {
                entity.TransformBy(GeoTransform3.Translation(new GeoVector3(1, 2, 0)));
            }

            // Read back, as a drawing AutoCAD saved is.
            return Insert(DxfDatabase.Parse(db.ToText()));
        }

        private static DxfBlockReference Insert(DxfDatabase db) => db.ModelSpace.OfType<DxfBlockReference>().Single();

        private static void Set(DxfBlockReference insert, string name, object value) =>
            insert.DynamicBlockReferencePropertyCollection.First(p => p.PropertyName == name).Value = value;

        private static void Near(double x, double y, GeoPoint3 point) =>
            Assert.True(
                Math.Abs(point.X - x) < 1e-5 && Math.Abs(point.Y - y) < 1e-5,
                "(" + point.X + ", " + point.Y + ") for (" + x + ", " + y + ")"
            );

        private static GeoPoint2 Vertex(DxfBlockReference insert, int index) =>
            insert.BlockTableRecord.OfType<DxfPolyline>().Single().GetPoint2dAt(index);

        private static DxfCircle Circle(DxfBlockReference insert) =>
            insert.BlockTableRecord.OfType<DxfCircle>().First();

        [Fact]
        public void AStretch_MovesWhatIsDrawn()
        {
            DxfBlockReference insert = Drawn("stretch");

            Set(insert, "W", 150.0);

            Assert.Equal(151.0, Vertex(insert, 1).X, 9);
            Assert.Equal(2.0, Vertex(insert, 1).Y, 9);
            Assert.Equal(1.0, Vertex(insert, 0).X, 9);
            Near(21, 82, Circle(insert).Center);
        }

        [Fact]
        public void ATurn_TurnsWhatWasOff()
        {
            DxfBlockReference insert = Drawn("turn");

            Set(insert, "A", Math.PI / 4);

            Near(13.435029, 96.263456, Circle(insert).Center);
            Near(-0.707107, 82.12132, insert.BlockTableRecord.OfType<DxfLine>().Single().StartPoint);
            Assert.Equal(131.0, Vertex(insert, 1).X, 9);
        }

        [Fact]
        public void AFlip_MirrorsWhatWasOff()
        {
            DxfBlockReference insert = Drawn("flip");

            Set(insert, "F", (short)1);

            Near(21, 58, Circle(insert).Center);
        }

        [Fact]
        public void AnArray_IsRefusedByName_AndNothingIsWritten()
        {
            DxfBlockReference insert = Drawn("array");
            var db = insert.Item.File.Database;
            string before = db.ToText();

            NotSupportedException refused = Assert.Throws<NotSupportedException>(() => Set(insert, "W", 170.0));

            Assert.Contains("drawn otherwise than its values give", refused.Message);
            Assert.Equal(before, db.ToText());
        }
    }
}
