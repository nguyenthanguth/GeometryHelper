using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>A nested INSERT of a dynamic block scaled unevenly is worked out anew when the block's definition is edited.</summary>
    public class DxfDynamicBlockUnevenUpdateTests
    {
        [Fact]
        public void TheAnonymousBlockOfAnUnevenlyScaledNestedInsertIsUpdated()
        {
            var db = new DxfDatabase("AC1027");
            var panel = new DxfBlockTableRecord { Name = "P" };
            db.BlockTable.Add(panel);
            var right = new DxfLine(new GeoPoint3(100, 0, 0), new GeoPoint3(100, 50, 0));
            var bottom = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            panel.AppendEntity(right);
            panel.AppendEntity(bottom);
            DxfBlockLinearParameter width = panel.AddLinearParameter(
                "Width",
                "Width",
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                -20,
                DxfBlockParameterValueSet.Increments(50, 300, 10)
            );
            panel.AddStretchAction(
                width,
                new GeoPoint2(90, -10),
                new GeoPoint2(110, 60),
                new DxfEntity[] { right, bottom }
            );
            var wrap = new DxfBlockTableRecord { Name = "W" };
            db.BlockTable.Add(wrap);
            var nested = new DxfBlockReference(new GeoPoint3(0, 0, 0), panel);
            wrap.AppendEntity(nested);
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), wrap));
            nested.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "Width").Value = 200.0;
            nested.ScaleFactors = new GeoVector3(2, 3, 1);
            panel.AppendEntity(new DxfCircle(new GeoPoint3(10, 10, 0), GeoVector3.ZAxis, 3));

            DxfDynamicBlockRepresentation.UpdateAnonymous(panel);

            DxfBlockTableRecord placed = db.BlockTable[nested.Name];
            Assert.Single(placed.OfType<DxfCircle>());
            Assert.Contains(placed.OfType<DxfLine>(), l => l.EndPoint.IsEqualTo(new GeoPoint3(200, 50, 0)));
        }
    }
}
