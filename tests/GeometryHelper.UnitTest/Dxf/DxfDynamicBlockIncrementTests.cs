using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A distance of a set of increments, as AutoCAD 2021 took it (plugin G40OPS): a step counted from the block's own
    /// distance, a tie down; a value above the maximum the greatest step within it, a value up to it the nearest step, which
    /// may pass it; and nought where the minimum is nought.
    /// </summary>
    public class DxfDynamicBlockIncrementTests
    {
        private static GeoPoint3 P(double x, double y) => new GeoPoint3(x, y, 0);

        [Theory]
        // 132.01 - 2 * 15 is 102.00999999999999, below the minimum: the first half step goes up.
        [InlineData(102.01, 200, 15, 132.01, 102.01, 117.01)]
        [InlineData(102.01, 200, 15, 132.01, 109.5, 117.01)]
        [InlineData(102.01, 200, 15, 132.01, 72.01, 102.01)]
        [InlineData(102.01, 200, 15, 132.01, 200, 207.01)]
        [InlineData(102.01, 200, 15, 132.01, 215, 192.01)]
        [InlineData(30, 200, 30, 90, 200, 210)]
        [InlineData(30, 200, 30, 90, 230, 180)]
        [InlineData(30, 200, 30, 90, 75, 60)]
        [InlineData(0, 100, 15, 90, 100, 105)]
        [InlineData(0, 100, 15, 90, 115, 90)]
        public void ALinearDistanceGoesToAStepFromTheBlocksOwn(
            double minimum,
            double maximum,
            double step,
            double own,
            double asked,
            double taken
        )
        {
            DxfBlockReference insert = Stretched(
                own,
                DxfBlockParameterValueSet.Increments(minimum, maximum, step),
                "stretch"
            );

            Width(insert).Value = asked;

            Assert.Equal(taken, (double)Width(insert).Value, 6);
        }

        [Theory]
        [InlineData("stretch")]
        [InlineData("move")]
        [InlineData("array")]
        public void ADistanceOfNoughtOfAMinimumOfNought_IsTaken_AndSetAgain(string action)
        {
            DxfBlockReference insert = Stretched(90, DxfBlockParameterValueSet.Increments(0, 300, 15), action);

            Width(insert).Value = 7.0;

            Assert.Equal(0.0, (double)Width(insert).Value);
            Width(insert).Value = 30.0;
            Assert.Equal(30.0, (double)Width(insert).Value);
        }

        [Fact]
        public void ADistanceOfNought_StretchesTheLineToNoLength()
        {
            DxfBlockReference insert = Stretched(90, DxfBlockParameterValueSet.Increments(0, 300, 15), "stretch");

            Width(insert).Value = 0.0;

            DxfLine line = insert.AnonymousBlockTableRecord.OfType<DxfLine>().First();
            Assert.Equal(P(0, 0), line.EndPoint);
        }

        [Fact]
        public void ADistanceOfNought_IsStillRefusedWhereAScaleFollowsIt_OrBelowNought()
        {
            DxfBlockReference scaled = Stretched(90, DxfBlockParameterValueSet.Increments(0, 300, 15), "scale");
            DxfBlockReference stretched = Stretched(90, DxfBlockParameterValueSet.Increments(0, 300, 15), "stretch");

            Assert.Throws<ArgumentOutOfRangeException>(() => Width(scaled).Value = 0.0);
            Assert.Throws<ArgumentOutOfRangeException>(() => Width(stretched).Value = -30.0);
        }

        private static DxfDynamicBlockReferenceProperty Width(DxfBlockReference insert) =>
            insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "Width");

        private static DxfBlockReference Stretched(double own, DxfBlockParameterValueSet values, string action)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            var line = new DxfLine(P(0, 0), P(own, 0));
            var other = new DxfLine(P(20, 10), P(40, 25));
            block.AppendEntity(line);
            block.AppendEntity(other);
            DxfBlockLinearParameter width = block.AddLinearParameter("Width", null, P(0, 0), P(own, 0), -20, values);

            if (action == "stretch")
            {
                block.AddStretchAction(
                    width,
                    new GeoPoint2(own - 5, -5),
                    new GeoPoint2(own + 5, 5),
                    new DxfEntity[] { line }
                );
            }
            else if (action == "move")
            {
                block.AddMoveAction(width, new DxfEntity[] { other });
            }
            else if (action == "scale")
            {
                block.AddScaleAction(width, new DxfEntity[] { other });
            }
            else
            {
                block.AddArrayAction(width, new DxfEntity[] { other }, 30);
            }

            var insert = new DxfBlockReference(P(0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            return insert;
        }
    }
}
