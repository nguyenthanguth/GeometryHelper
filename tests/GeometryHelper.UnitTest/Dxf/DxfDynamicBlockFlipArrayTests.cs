using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A flip of an entity an array copies: once it is set, to 1 or to 0, AutoCAD 2021 draws the array at the value its
    /// parameter has, though that was never set (plugin G40OPS): a line arrayed 50 apart along a width of 100 is two.
    /// </summary>
    public class DxfDynamicBlockFlipArrayTests
    {
        private static GeoPoint3 P(double x, double y) => new GeoPoint3(x, y, 0);

        [Theory]
        [InlineData("1", "-60,20;-10,20")]
        [InlineData("0", "30,20;80,20")]
        [InlineData("1 0", "30,20;80,20")]
        [InlineData("1 0 1", "-60,20;-10,20")]
        public void AFlipSetDrawsTheArrayOfWhatItFlips(string set, string starts)
        {
            DxfBlockReference insert = Arrayed(flipsTheArrayed: true);

            foreach (string value in set.Split(' '))
            {
                Hand(insert).Value = int.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
            }

            Assert.Equal(starts, Starts(insert));
        }

        [Fact]
        public void AFlipOfOtherEntities_DrawsNoCopies()
        {
            DxfBlockReference insert = Arrayed(flipsTheArrayed: false);

            Hand(insert).Value = 1;

            Assert.Single(insert.AnonymousBlockTableRecord.OfType<DxfLine>(), line =>
                Math.Abs(line.StartPoint.Y - 20) < 1e-6
            );
        }

        // The starts of the arrayed lines, those at y 20, from the left.
        private static string Starts(DxfBlockReference insert) =>
            string.Join(
                ";",
                insert
                    .AnonymousBlockTableRecord.OfType<DxfLine>()
                    .Where(line => line.Visible && Math.Abs(line.StartPoint.Y - 20) < 1e-6)
                    .Select(line => Math.Round(line.StartPoint.X, 6))
                    .OrderBy(x => x)
                    .Select(x => x.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",20")
            );

        private static DxfDynamicBlockReferenceProperty Hand(DxfBlockReference insert) =>
            insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "Hand");

        private static DxfBlockReference Arrayed(bool flipsTheArrayed)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            var arrayed = new DxfLine(P(30, 20), P(60, 20));
            var other = new DxfLine(P(30, 40), P(55, 52));
            block.AppendEntity(arrayed);
            block.AppendEntity(other);
            DxfBlockLinearParameter width = block.AddLinearParameter("Width", null, P(0, 0), P(100, 0), -20, null);
            block.AddArrayAction(width, new DxfEntity[] { arrayed }, 50);
            DxfBlockFlipParameter hand = block.AddFlipParameter("Hand", null, P(10, -30), P(10, 30));
            block.AddFlipAction(hand, new DxfEntity[] { flipsTheArrayed ? arrayed : other });
            var insert = new DxfBlockReference(P(0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            return insert;
        }
    }
}
