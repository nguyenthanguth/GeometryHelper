using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    public class DxfBlockBaseLocationTests
    {
        // A line from 0 to 100 under a linear parameter Width over it, its end stretched.
        private static DxfBlockReference Inserted(bool midpoint)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "BAR", Origin = new GeoPoint3(0, 0, 0) };
            db.BlockTable.Add(block);
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            block.AppendEntity(line);
            DxfBlockLinearParameter width = block.AddLinearParameter(
                "Width",
                null,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                -20,
                null
            );
            block.AddStretchAction(width, new GeoPoint2(90, -10), new GeoPoint2(110, 10), new[] { line });
            DxfBlockAuthoring.SetBaseLocation(DxfBlockAuthoring.Elements(block)[0], midpoint);
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            insert.DynamicBlockReferencePropertyCollection.First(p => p.PropertyName == "Width").Value = 140.0;
            return insert;
        }

        [Theory]
        [InlineData(false, 140.0)]
        [InlineData(true, 120.0)]
        public void TheEndMovesByTheWholeChangeFromTheStartPointAndByHalfOfItFromTheMidpoint(bool midpoint, double end)
        {
            DxfLine drawn = Assert.Single(Inserted(midpoint).BlockTableRecord.OfType<DxfLine>());

            Assert.Equal(end, Math.Max(drawn.StartPoint.X, drawn.EndPoint.X), 9);
        }

        [Fact]
        public void AnElementThatIsNoLinearParameterTakesNoBaseLocation()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "FRAME", Origin = new GeoPoint3(0, 0, 0) };
            db.BlockTable.Add(block);
            block.AddAlignmentParameter(new GeoPoint3(0, 0, 0), new GeoPoint3(50, 0, 0));

            Assert.Throws<NotSupportedException>(() =>
                DxfBlockAuthoring.SetBaseLocation(DxfBlockAuthoring.Elements(block).Single(), true)
            );
        }
    }
}
