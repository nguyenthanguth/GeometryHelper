using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The tags of the entities of a dynamic block (extended data AcDbBlockRepETag: 1071 the tag, 1005 the entity's own handle)
    /// once its anonymous blocks are made anew: AutoCAD 2021 draws a block with an untagged entity no more when a property is
    /// set there.
    /// </summary>
    public class DxfDynamicBlockTagTests
    {
        private const string App = "AcDbBlockRepETag";

        private static DxfBlockTableRecord Door(out DxfLine side)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "DOOR", Origin = new GeoPoint3(0, 0, 0) };
            db.BlockTable.Add(block);
            side = new DxfLine(new GeoPoint3(900, 0, 0), new GeoPoint3(900, 50, 0));
            block.AppendEntity(side);
            block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(0, 50, 0)));
            DxfBlockLinearParameter width = block.AddLinearParameter(
                "Width",
                "",
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(900, 0, 0),
                -90,
                null
            );
            block.AddStretchAction(width, new GeoPoint2(850, -10), new GeoPoint2(950, 60), new[] { side });
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            insert.DynamicBlockReferencePropertyCollection.First(p => p.PropertyName == "Width").Value = 1000.0;
            return block;
        }

        private static int TagOf(IEnumerable<DxfTypedValue> data) =>
            int.Parse(data.Single(g => g.TypeCode == 1071).Value, CultureInfo.InvariantCulture);

        private static void AssertEachHasItsOwnTag(DxfBlockTableRecord block)
        {
            var tags = new List<int>();

            foreach (DxfEntity entity in block)
            {
                IReadOnlyList<DxfTypedValue> data = entity.GetXDataForApplication(App);
                Assert.NotNull(data);
                Assert.Equal(entity.Handle, data.Single(g => g.TypeCode == 1005).Value);
                tags.Add(TagOf(data));
            }

            Assert.Equal(tags.Count, tags.Distinct().Count());
            Assert.True(TagOf(block.GetXDataForApplication(App)) > tags.Max());
        }

        [Fact]
        public void AnEntityAddedToADynamicBlock_IsTaggedWhenItsAnonymousBlocksAreMadeAnew()
        {
            DxfBlockTableRecord block = Door(out DxfLine side);
            string before = string.Join("|", side.GetXDataForApplication(App).Select(g => g.Value));
            var circle = new DxfCircle(new GeoPoint3(100, 25, 0), GeoVector3.ZAxis, 10);
            block.AppendEntity(circle);
            Assert.Null(circle.GetXDataForApplication(App));

            Assert.Single(DxfDynamicBlockRepresentation.UpdateAnonymous(block));

            AssertEachHasItsOwnTag(block);
            Assert.Equal(before, string.Join("|", side.GetXDataForApplication(App).Select(g => g.Value)));
        }

        [Fact]
        public void ACopyOfATaggedEntity_IsGivenATagOfItsOwn()
        {
            DxfBlockTableRecord block = Door(out DxfLine side);
            string before = string.Join("|", side.GetXDataForApplication(App).Select(g => g.Value));
            var copy = new DxfLine(new GeoPoint3(500, 0, 0), new GeoPoint3(500, 50, 0));
            block.AppendEntity(copy);
            copy.XData = side.GetXDataForApplication(App).ToArray();

            DxfDynamicBlockRepresentation.UpdateAnonymous(block);

            AssertEachHasItsOwnTag(block);
            Assert.Equal(before, string.Join("|", side.GetXDataForApplication(App).Select(g => g.Value)));
        }

        [Fact]
        public void ABlockThatIsNotDynamic_IsLeftWithoutTags()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "PLAIN", Origin = new GeoPoint3(0, 0, 0) };
            db.BlockTable.Add(block);
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 0, 0));
            block.AppendEntity(line);

            Assert.Empty(DxfDynamicBlockRepresentation.UpdateAnonymous(block));

            Assert.Null(line.GetXDataForApplication(App));
            Assert.Null(block.GetXDataForApplication(App));
        }
    }
}
