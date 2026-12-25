using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>A flip that holds a linear parameter mirrors the arrow of its grip with it: from the base point to the end.</summary>
    public class DxfDynamicBlockFlippedGripTests
    {
        [Fact]
        public void TheArrowOfALinearGripPointsFromTheBaseToTheEndOnceFlipped()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "Plate" };
            db.BlockTable.Add(block);
            var bottom = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            var right = new DxfLine(new GeoPoint3(100, 0, 0), new GeoPoint3(100, 30, 0));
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
                new GeoPoint2(110, 35),
                new DxfEntity[] { bottom, right }
            );
            block.AddFlipAction(
                block.AddFlipParameter("Swing", null, new GeoPoint3(20, -10, 0), new GeoPoint3(20, 40, 0)),
                new DxfEntity[] { bottom, right }
            );
            var insert = new DxfBlockReference(new GeoPoint3(1000, 500, 0), block);
            db.ModelSpace.AppendEntity(insert);

            insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "Swing").Value = (short)1;

            DxfDynamicBlockGrip grip = insert
                .GetDynamicGrips()
                .Single(g => g.GripType == DxfDynamicBlockGripType.Linear);
            Assert.True(grip.Position.IsEqualTo(new GeoPoint3(940, 500, 0), new Tolerance(1E-9, 1E-9)));
            Assert.True(grip.Direction.IsEqualTo(new GeoVector3(-1, 0, 0), new Tolerance(1E-9, 1E-9)));
        }
    }
}
