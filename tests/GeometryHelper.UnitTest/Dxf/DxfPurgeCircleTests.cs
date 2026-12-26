using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    public class DxfPurgeCircleTests
    {
        // D1's arrow is the block A, A holds an INSERT of B, and B holds a dimension in D1, drawn by the block PIC1.
        internal static DxfDatabase Circle()
        {
            var db = new DxfDatabase("AC1032");
            var a = new DxfBlockTableRecord { Name = "A" };
            db.BlockTable.Add(a);
            a.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(-1, 0, 0)));
            var b = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(b);
            var style = new DxfDimStyleTableRecord { Name = "D1" };
            db.DimStyleTable.Add(style);
            var dimension = new DxfRotatedDimension(
                0.0,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(10, 0, 0),
                new GeoPoint3(5, 5, 0),
                string.Empty,
                db.DimStyleTable["D1"]
            );
            var picture = new DxfBlockTableRecord { Name = "PIC1" };
            db.BlockTable.Add(picture);
            dimension.DimBlock = picture;
            db.ModelSpace.AppendEntity(dimension);
            b.AssumeOwnershipOf(new DxfEntity[] { dimension });
            a.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), b));
            db.DimStyleTable["D1"].Dimblk = a;
            return db;
        }

        private static List<DxfDBObject> Asked(DxfDatabase db) =>
            db.BlockTable.Cast<DxfDBObject>().Concat(db.DimStyleTable.Cast<DxfDBObject>()).ToList();

        private static string Name(DxfDBObject value) =>
            value is DxfBlockTableRecord block ? block.Name : ((DxfDimStyleTableRecord)value).Name;

        [Fact]
        public void BlocksAndAStyleThatOnlyOneAnotherUseAreGivenTogetherAndErased()
        {
            DxfDatabase db = Circle();

            Assert.DoesNotContain(db.Purge(Asked(db)), v => Name(v) == "A" || Name(v) == "B" || Name(v) == "D1");

            IReadOnlyList<DxfDBObject> circle = db.UsedByOneAnotherAlone(Asked(db), false);

            Assert.Contains(circle, v => Name(v) == "A");
            Assert.Contains(circle, v => Name(v) == "B");
            Assert.Contains(circle, v => Name(v) == "D1");

            db.EraseTogether(circle);
            DxfDatabase again = DxfDatabase.Parse(db.ToText());

            Assert.False(again.BlockTable.Has("A"));
            Assert.False(again.BlockTable.Has("B"));
            Assert.False(again.DimStyleTable.Has("D1"));
            Assert.Empty(again.Audit(false).Repairs);
        }

        // A layer nothing is on and the linetype only it has: given together, and the layer erased first whatever the order
        // they are asked in.
        [Fact]
        public void AnUnusedLayerAndItsLinetypeAreErasedTogether()
        {
            DxfDatabase db = Circle();
            db.LinetypeTable.Add(new DxfLinetypeTableRecord { Name = "DASH" });
            db.LayerTable.Add(new DxfLayerTableRecord { Name = "OLD", LinetypeName = "DASH" });
            List<DxfDBObject> asked = db
                .LinetypeTable.Cast<DxfDBObject>()
                .Concat(db.LayerTable.Cast<DxfDBObject>())
                .ToList();

            IReadOnlyList<DxfDBObject> unused = db.UsedByOneAnotherAlone(asked, false);

            Assert.Equal(2, unused.Count);

            db.EraseTogether(unused);
            DxfDatabase again = DxfDatabase.Parse(db.ToText());

            Assert.False(again.LayerTable.Has("OLD"));
            Assert.False(again.LinetypeTable.Has("DASH"));
        }

        [Fact]
        public void ACircleInsertedInModelSpaceIsUsed()
        {
            DxfDatabase db = Circle();
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), db.BlockTable["B"]));

            IReadOnlyList<DxfDBObject> circle = db.UsedByOneAnotherAlone(Asked(db), false);

            Assert.DoesNotContain(circle, v => Name(v) == "A" || Name(v) == "B" || Name(v) == "D1");
        }

        [Fact]
        public void AStyleThatIsCurrentKeepsTheCircle()
        {
            DxfDatabase db = Circle();
            db.Dimstyle = "D1";

            IReadOnlyList<DxfDBObject> circle = db.UsedByOneAnotherAlone(Asked(db), false);

            Assert.DoesNotContain(circle, v => Name(v) == "A" || Name(v) == "B" || Name(v) == "D1");
        }
    }
}
