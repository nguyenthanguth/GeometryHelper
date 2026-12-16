using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// <see cref="DxfBlockReference.ExplodeKeeping"/>: an INSERT exploded without copying the entities of its block that a test
    /// leaves out, the others placed exactly as <see cref="DxfEntity.Explode"/> places them.
    /// </summary>
    public class DxfExplodeKeepingTests
    {
        // A block of a line, a circle, an arc, an ellipse and an INSERT of a block of one line, the last turned by 20 degrees.
        private static DxfBlockReference Insert(DxfDatabase db, double rotation, GeoVector3 scale)
        {
            var small = new DxfBlockTableRecord { Name = "SMALL" };
            db.BlockTable.Add(small);
            small.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(3, 4, 0)));
            var block = new DxfBlockTableRecord { Name = "PARTS" };
            db.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(new GeoPoint3(1, 2, 0), new GeoPoint3(11, 7, 0)));
            block.AppendEntity(new DxfCircle(new GeoPoint3(5, 5, 0), new GeoVector3(0, 0, 1), 2.5));
            block.AppendEntity(new DxfArc(new GeoPoint3(-4, 3, 0), 6.0, 0.2, 1.9));
            block.AppendEntity(
                new DxfEllipse(
                    new GeoPoint3(8, -2, 0),
                    new GeoVector3(0, 0, 1),
                    new GeoVector3(4, 1, 0),
                    0.5,
                    0.0,
                    2.0 * Math.PI
                )
            );
            block.AppendEntity(
                new DxfBlockReference(new GeoPoint3(20, 10, 0), small) { Rotation = 20.0 * (Math.PI / 180.0) }
            );
            var insert = new DxfBlockReference(new GeoPoint3(100, 50, 0), block)
            {
                Rotation = rotation,
                ScaleFactors = scale,
            };
            db.ModelSpace.AppendEntity(insert);
            return insert;
        }

        private static string Describe(DxfEntity e)
        {
            switch (e)
            {
                case DxfLine line:
                    return "LINE " + Bits(line.StartPoint) + " " + Bits(line.EndPoint);
                case DxfCircle circle:
                    return "CIRCLE " + Bits(circle.Center) + " " + Bits(circle.Radius);
                case DxfArc arc:
                    return "ARC "
                        + Bits(arc.Center)
                        + " "
                        + Bits(arc.Radius)
                        + " "
                        + Bits(arc.StartAngle)
                        + " "
                        + Bits(arc.EndAngle);
                case DxfEllipse ellipse:
                    return "ELLIPSE "
                        + Bits(ellipse.Center)
                        + " "
                        + Bits(ellipse.MajorAxis)
                        + " "
                        + Bits(ellipse.RadiusRatio);
                case DxfBlockReference insert:
                    return "INSERT " + Bits(insert.Position) + " " + Bits(insert.Rotation);
                default:
                    return e.GetType().Name;
            }
        }

        public static IEnumerable<object[]> Placings()
        {
            // Turned 30 degrees and moved; mirrored along x, which turns an arc the other way round; stretched 2 by 1, which
            // makes an ellipse of the circle and shears the turned INSERT; and a plain move.
            yield return new object[] { 30.0 * (Math.PI / 180.0), new GeoVector3(1, 1, 1) };
            yield return new object[] { 0.0, new GeoVector3(-1, 1, 1) };
            yield return new object[] { 0.0, new GeoVector3(2, 1, 1) };
            yield return new object[] { 0.0, new GeoVector3(1, 1, 1) };
        }

        [Theory]
        [MemberData(nameof(Placings))]
        public void KeepingEveryEntity_GivesWhatExplodeGives(double rotation, GeoVector3 scale)
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockReference insert = Insert(db, rotation, scale);

            string[] whole = insert.Explode().Select(Describe).ToArray();
            string[] kept = insert.ExplodeKeeping((entity, placing) => true).Select(Describe).ToArray();

            Assert.NotEmpty(whole);
            Assert.Equal(whole, kept);
        }

        [Theory]
        [MemberData(nameof(Placings))]
        public void KeepingTheLinesAndTheInsert_GivesThoseOfExplodeInTheirOrder_AndNoOther(
            double rotation,
            GeoVector3 scale
        )
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockReference insert = Insert(db, rotation, scale);

            string[] kept = insert
                .ExplodeKeeping((entity, placing) => entity is DxfLine || entity is DxfBlockReference)
                .Select(Describe)
                .ToArray();

            // Under 2 by 1 the turned INSERT is exploded into its line, which is one of the two lines wanted; the circle, the arc
            // and the ellipse are not made in any placing.
            string[] wanted = insert
                .Explode()
                .Where(e => e is DxfLine || e is DxfBlockReference)
                .Select(Describe)
                .ToArray();
            Assert.Equal(wanted, kept);
            Assert.Equal(2, kept.Length);
        }

        [Fact]
        public void TheTest_IsGivenEachEntityOfTheBlockAsItIs_AndThePlacingOfTheBlock()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockReference insert = Insert(db, 0.0, new GeoVector3(2, 2, 1));
            var seen = new List<string>();
            GeoTransform3 given = null;

            insert.ExplodeKeeping(
                (entity, placing) =>
                {
                    seen.Add(entity.GetType().Name);
                    given = placing;
                    return false;
                }
            );

            Assert.Equal(new[] { "DxfLine", "DxfCircle", "DxfArc", "DxfEllipse", "DxfBlockReference" }, seen);
            // The block's origin goes to the insertion point and its x axis is stretched to twice its length.
            Assert.Equal(100.0, given[0, 3], 12);
            Assert.Equal(50.0, given[1, 3], 12);
            Assert.Equal(2.0, given[0, 0], 12);
            Assert.Empty(insert.ExplodeKeeping((entity, placing) => false));
        }

        [Fact]
        public void ATestOfNull_IsRefused()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockReference insert = Insert(db, 0.0, new GeoVector3(1, 1, 1));

            Assert.Throws<ArgumentNullException>(() => insert.ExplodeKeeping(null));
        }
    }
}
