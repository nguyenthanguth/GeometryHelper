using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A stretch or a move by another point of its parameter than the end (the start point, a corner of an XY parameter), and
    /// a stretch frame that is a crossing polygon (df1). The block is a panel of four lines, (0, 0)-(100, 0)-(100, 30)-(0, 20),
    /// with a circle of the radius 5 at (80, 10). Every number is what AutoCAD 2021 gave the same block written by the library.
    /// </summary>
    public class DxfDynamicBlockFollowedPointTests
    {
        // AutoCAD printed its points to six decimals.
        private static readonly Tolerance Printed = new Tolerance(2E-6, 1E-9);

        private static GeoPoint3 P(double x, double y) => new GeoPoint3(x, y, 0);

        private static DxfBlockTableRecord Panel(DxfDatabase db, out DxfEntity[] made)
        {
            var block = new DxfBlockTableRecord { Name = "GH_POINT" };
            db.BlockTable.Add(block);
            made = new DxfEntity[]
            {
                new DxfLine(P(0, 0), P(100, 0)),
                new DxfLine(P(100, 0), P(100, 30)),
                new DxfLine(P(100, 30), P(0, 20)),
                new DxfLine(P(0, 20), P(0, 0)),
                new DxfCircle(P(80, 10), GeoVector3.ZAxis, 5),
            };

            foreach (DxfEntity entity in made)
            {
                block.AppendEntity(entity);
            }

            return block;
        }

        private static DxfBlockReference Insert(DxfDatabase db, DxfBlockTableRecord block)
        {
            var insert = new DxfBlockReference(P(0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            return insert;
        }

        private static void Set(DxfBlockReference insert, string name, double value) =>
            insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == name).Value = value;

        private static void Follow(DxfBlockTableRecord block, bool baseX, bool baseY) =>
            DxfBlockAuthoring.SetFollowedPoint(DxfBlockAuthoring.Elements(block).Last(), baseX, baseY);

        private static void Lines(DxfBlockReference insert, params (double, double, double, double)[] expected)
        {
            DxfLine[] lines = insert.BlockTableRecord.OfType<DxfLine>().ToArray();
            Assert.Equal(expected.Length, lines.Length);

            foreach ((double ax, double ay, double bx, double by) in expected)
            {
                Assert.Contains(lines, l =>
                    l.StartPoint.IsEqualTo(P(ax, ay), Printed) && l.EndPoint.IsEqualTo(P(bx, by), Printed)
                );
            }
        }

        [Fact]
        public void TheCornersOfAnXYParameter_FollowOneDistanceEach_AsAutoCadWorkedThemOut()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Panel(db, out DxfEntity[] made);
            DxfBlockXYParameter size = block.AddXYParameter(
                "Wide",
                null,
                "Deep",
                null,
                P(0, 0),
                P(100, 30),
                null,
                null
            );
            // The top left corner (base x, end y) and the bottom right one (end x, base y).
            block.AddStretchAction(size, new GeoPoint2(-10, 15), new GeoPoint2(10, 40), new[] { made[2], made[3] });
            Follow(block, true, false);
            block.AddStretchAction(size, new GeoPoint2(90, -10), new GeoPoint2(110, 5), new[] { made[0], made[1] });
            Follow(block, false, true);
            DxfBlockReference insert = Insert(db, block);

            Set(insert, "Wide", 150);
            Lines(insert, (0, 0, 150, 0), (150, 0, 100, 30), (100, 30, 0, 20), (0, 20, 0, 0));

            Set(insert, "Deep", 50);
            Lines(insert, (0, 0, 150, 0), (150, 0, 100, 30), (100, 30, 0, 40), (0, 40, 0, 0));
        }

        [Fact]
        public void AStretchByTheStartPoint_StaysWhereTheStartPointDoes_WhenTheDistanceIsSet()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Panel(db, out DxfEntity[] made);
            DxfBlockLinearParameter width = block.AddLinearParameter("Width", null, P(0, 0), P(100, 0), -15, null);
            block.AddStretchAction(width, new GeoPoint2(-10, -10), new GeoPoint2(10, 40), new[] { made[0], made[3] });
            Follow(block, true, true);
            DxfBlockReference insert = Insert(db, block);

            Set(insert, "Width", 150);

            Lines(insert, (0, 0, 100, 0), (100, 0, 100, 30), (100, 30, 0, 20), (0, 20, 0, 0));
            DxfBlockElement action = DxfBlockAuthoring.Elements(block).Last();
            Assert.True(action.FollowsBaseX && action.FollowsBaseY);
        }

        [Fact]
        public void APolygonFrame_HoldsThePointsInsideItself_NotThoseOfItsBox()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Panel(db, out DxfEntity[] made);
            DxfBlockLinearParameter width = block.AddLinearParameter("Width", null, P(0, 0), P(100, 0), -15, null);
            // Notched round the circle's centre at (80, 10), which the polygon's box holds.
            GeoPoint2[] notched =
            {
                new GeoPoint2(70, -10),
                new GeoPoint2(130, -10),
                new GeoPoint2(130, 40),
                new GeoPoint2(70, 40),
                new GeoPoint2(70, 25),
                new GeoPoint2(90, 25),
                new GeoPoint2(90, 0),
                new GeoPoint2(70, 0),
            };

            Assert.Throws<ArgumentException>(() =>
                block.AddStretchWithin(width, notched, new[] { made[0], made[4] }, 1.0, 0.0)
            );
            Assert.DoesNotContain(DxfBlockAuthoring.Elements(block), e => !e.IsParameter);

            block.AddStretchWithin(width, notched, new[] { made[0], made[1], made[2] }, 1.0, 0.0);
            DxfBlockReference insert = Insert(db, block);
            Set(insert, "Width", 150);

            Lines(insert, (0, 0, 150, 0), (150, 0, 150, 30), (150, 30, 0, 20), (0, 20, 0, 0));
        }
    }
}
