using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A dynamic block whose parameters and actions are all erased and others put in their place, as the presenter's Block Editor
    /// does when a block is made dynamic anew: the ids of the nodes of the graph that was emptied are not given again, so an INSERT's
    /// saved values of the old parameters match none of the new ones.
    /// </summary>
    public class DxfDynamicBlockReplaceIdsTests
    {
        private static readonly Tolerance Tol = new Tolerance(1E-6, 1E-6);

        [Fact]
        public void ReplacingEveryParameter_DoesNotGiveTheValuesOfTheOldOnesToTheNew()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "DOOR", Origin = new GeoPoint3(0, 0, 0) };
            db.BlockTable.Add(block);
            DxfLine[] lines =
            {
                new DxfLine(new GeoPoint3(900, 0, 0), new GeoPoint3(900, 50, 0)),
                new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(900, 0, 0)),
                new DxfLine(new GeoPoint3(0, 50, 0), new GeoPoint3(900, 50, 0)),
                new DxfLine(new GeoPoint3(0, 50, 0), new GeoPoint3(0, 0, 0)),
            };

            foreach (DxfLine line in lines)
            {
                block.AppendEntity(line);
            }

            DxfBlockLinearParameter width = block.AddLinearParameter(
                "Width",
                "",
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(900, 0, 0),
                -90,
                null
            );
            block.AddStretchAction(width, new GeoPoint2(850, -10), new GeoPoint2(950, 60), lines.Take(3));
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            insert.DynamicBlockReferencePropertyCollection.First(p => p.PropertyName == "Width").Value = 1000.0;
            int oldest = DxfBlockAuthoring.Elements(block).Max(e => e.Node);

            while (DxfBlockAuthoring.Elements(block).Count > 0)
            {
                DxfDynamicBlockWriter.Erase(block, DxfBlockAuthoring.Elements(block)[0].Node);
            }

            Assert.False(block.IsDynamicBlock);
            DxfBlockLinearParameter height = block.AddLinearParameter(
                "Height",
                "",
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(0, 50, 0),
                -5,
                null
            );
            block.AddStretchAction(height, new GeoPoint2(-10, 40), new GeoPoint2(910, 60), new[] { lines[2] });
            DxfDynamicBlockRepresentation.UpdateAnonymous(block);

            Assert.All(DxfBlockAuthoring.Elements(block), e => Assert.True(e.Node > oldest));
            DxfBlockReference placed = db.ModelSpace.OfType<DxfBlockReference>().Single();
            Assert.Equal(
                50.0,
                (double)placed.DynamicBlockReferencePropertyCollection.First(p => p.PropertyName == "Height").Value,
                6
            );
            Assert.Contains(placed.BlockTableRecord.OfType<DxfLine>(), l =>
                !l.IsErased
                && l.StartPoint.IsEqualTo(new GeoPoint3(0, 50, 0), Tol)
                && l.EndPoint.IsEqualTo(new GeoPoint3(900, 50, 0), Tol)
            );
        }
    }
}
