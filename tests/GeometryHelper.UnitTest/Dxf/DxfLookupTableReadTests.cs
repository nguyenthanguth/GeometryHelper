using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// <c>DxfDynamicProperties.LookupTable</c>, the one reader of a lookup action's table: a panel's Width and Height read from
    /// its XY parameter and a lookup parameter of two rows, the columns by the connection each has.
    /// </summary>
    public class DxfLookupTableReadTests
    {
        private static DxfDynamicProperties.LookupTableRead ReadOf(DxfBlockTableRecord block)
        {
            DxfBlockElement action = DxfBlockAuthoring
                .Elements(block)
                .Single(e => e.Kind == DxfBlockElementKind.LookupAction);
            return DxfDynamicProperties.LookupTable(
                DxfDynamicProperties.Section(action.Item.Groups, "AcDbBlockLookupAction")
            );
        }

        [Fact]
        public void ATableOfAnXyParameterAndALookup_IsReadWithItsCellsAndItsColumns()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "LK", Origin = new GeoPoint3(0, 0, 0) };
            db.BlockTable.Add(block);
            var outline = new DxfLine(new GeoPoint3(100, 0, 0), new GeoPoint3(100, 50, 0));
            block.AppendEntity(outline);
            DxfBlockXYParameter xy = block.AddXYParameter(
                "Width",
                null,
                "Depth",
                null,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 50, 0)
            );
            block.AddStretchAction(xy, new GeoPoint2(90, 40), new GeoPoint2(110, 60), new[] { outline });
            block.AddLookupParameter(
                "Size",
                null,
                new GeoPoint3(50, -30, 0),
                new[] { DxfBlockLookupInput.X(xy), DxfBlockLookupInput.Y(xy) },
                new[] { new DxfBlockLookupRow("Small", 100, 50), new DxfBlockLookupRow("Deep", 100, 120) }
            );

            DxfDynamicProperties.LookupTableRead read = ReadOf(block);

            Assert.True(read.IsWhole);
            Assert.Equal(2, read.Rows);
            Assert.Equal(3, read.Width);
            Assert.Equal(new[] { "100", "50", "Small", "100", "120", "Deep" }, read.Cells);
            Assert.Equal(
                new[] { "UpdatedDistanceX", "UpdatedDistanceY", "lookupString" },
                read.Columns.Select(c => c.Connection)
            );
            Assert.Equal(new[] { false, false, true }, read.Columns.Select(c => c.LookedUp));
            Assert.Equal(read.Columns[0].Node, read.Columns[1].Node);
            Assert.NotEqual(read.Columns[0].Node, read.Columns[2].Node);
        }
    }
}
