using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A flip that holds a point parameter with Chain actions on and none of what its move moves, as AutoCAD's Weld Symbols
    /// samples are built: a circle at (30, 8) moved by a point at (10, 8), two lines flipped about the x axis. Every place is
    /// what AutoCAD 2021 drew for the same block and sets: the circle goes with the point where the flip shows it.
    /// </summary>
    public class DxfDynamicBlockFlipChainedPointTests
    {
        [Theory]
        [InlineData("Side=1", 30, -8)]
        [InlineData("Position X=14", 34, 8)]
        [InlineData("Side=1;Position X=14", 34, -8)]
        [InlineData("Position X=14;Side=1", 34, -8)]
        [InlineData("Side=1;Position Y=5", 30, 5)]
        [InlineData("Position Y=12;Side=1", 30, -12)]
        [InlineData("Side=1;Position Y=5;Side=0", 30, -5)]
        [InlineData("Position Y=12;Side=1;Side=0", 30, 12)]
        [InlineData("Side=1;Side=0;Position X=14", 34, 8)]
        [InlineData("Position X=14;Position Y=12;Side=1", 34, -12)]
        public void AChainedPointAFlipHolds_TakesItsMoveWhereTheFlipShowsIt(string sets, double x, double y)
        {
            DxfDatabase db = Block();
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), db.BlockTable["W"]);
            db.ModelSpace.AppendEntity(insert);

            foreach (string[] set in sets.Split(';').Select(s => s.Split('=')))
            {
                DxfDynamicBlockReferenceProperty property = insert.DynamicBlockReferencePropertyCollection.Single(p =>
                    p.PropertyName == set[0]
                );
                double value = Convert.ToDouble(set[1], CultureInfo.InvariantCulture);
                property.Value = set[0] == "Side" ? (object)(short)value : value;
            }

            DxfCircle circle = insert.BlockTableRecord.OfType<DxfCircle>().Single();
            Assert.Equal(x, circle.Center.X, 9);
            Assert.Equal(y, circle.Center.Y, 9);
        }

        private static DxfDatabase Block()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "W" };
            db.BlockTable.Add(block);
            var level = new DxfLine(new GeoPoint3(0, 2, 0), new GeoPoint3(20, 2, 0));
            var slant = new DxfLine(new GeoPoint3(20, 2, 0), new GeoPoint3(10, 12, 0));
            var circle = new DxfCircle(new GeoPoint3(30, 8, 0), GeoVector3.ZAxis, 2);

            foreach (DxfEntity entity in new DxfEntity[] { level, slant, circle })
            {
                block.AppendEntity(entity);
            }

            DxfBlockPointParameter position = block.AddPointParameter("Position", null, new GeoPoint3(10, 8, 0));
            block.AddMoveAction(position, new DxfEntity[] { circle });
            block.AddFlipAction(
                block.AddFlipParameter("Side", null, new GeoPoint3(-5, 0, 0), new GeoPoint3(40, 0, 0)),
                new DxfEntity[] { level, slant, circle }
            );

            // What the library does not author, written as AutoCAD's Block Editor wrote its sample: Chain actions on the point
            // (281), and the flip holding the point but neither its move nor the circle.
            List<DxfBlockElement> elements = DxfBlockAuthoring.Elements(block).ToList();
            DxfItem point = elements.First(e => e.Kind == DxfBlockElementKind.Point).Item;
            Rewrite(point, groups => Set(groups, "AcDbBlockParameter", 281, "1"));

            DxfItem flip = elements.First(e => e.Kind == DxfBlockElementKind.FlipAction).Item;
            Rewrite(flip, groups =>
            {
                int from = groups.FindIndex(g => g.Key == 100 && g.Value == "AcDbBlockAction");
                int held = groups.FindIndex(from, g => g.Key == 70);
                Assert.Equal("2", groups[held].Value.Trim());
                groups[held] = new KeyValuePair<int, string>(70, "1");
                groups.RemoveAt(held + 2);
                groups.RemoveAt(groups.FindIndex(from, g => g.Key == 330 && g.Value.Trim() == circle.Handle));
                int count = groups.FindIndex(from, g => g.Key == 71);
                groups[count] = new KeyValuePair<int, string>(
                    71,
                    (int.Parse(groups[count].Value, CultureInfo.InvariantCulture) - 1).ToString(
                        CultureInfo.InvariantCulture
                    )
                );
            });

            return DxfDatabase.Parse(db.ToText());
        }

        private static void Set(List<KeyValuePair<int, string>> groups, string subclass, int code, string value)
        {
            int from = groups.FindIndex(g => g.Key == 100 && g.Value == subclass);
            groups[groups.FindIndex(from, g => g.Key == code)] = new KeyValuePair<int, string>(code, value);
        }

        private static void Rewrite(DxfItem node, Action<List<KeyValuePair<int, string>>> change)
        {
            List<KeyValuePair<int, string>> groups = node
                .File.TailOf(node, 0)
                .Select(g => new KeyValuePair<int, string>(g.TypeCode, g.Value?.Trim()))
                .ToList();
            change(groups);
            node.File.ReplaceTail(node, 0, groups);
        }
    }
}
