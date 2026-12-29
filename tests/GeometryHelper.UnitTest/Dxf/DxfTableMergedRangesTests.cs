using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>The merged blocks of a table listed at once (<see cref="DxfTable.GetMergedRanges"/>).</summary>
    public class DxfTableMergedRangesTests
    {
        private static string Block(DxfCellRange range) =>
            range.TopRow + "," + range.LeftColumn + "-" + range.BottomRow + "," + range.RightColumn;

        [Fact]
        public void TheBlocksAreListedOnce_RowByRow()
        {
            var db = new DxfDatabase("AC1032");
            var table = new DxfTable(new GeoPoint3(0.0, 0.0, 0.0), 6, 4, 9.0, 30.0);
            db.ModelSpace.AppendEntity(table);
            table.UnmergeCells(table.Cells[0, 0].GetMergeRange());
            Assert.Empty(table.GetMergedRanges());

            table.MergeCells(new DxfCellRange(3, 1, 5, 2));
            table.MergeCells(new DxfCellRange(1, 0, 2, 0));
            table.MergeCells(new DxfCellRange(1, 2, 1, 3));

            Assert.Equal(new[] { "1,0-2,0", "1,2-1,3", "3,1-5,2" }, table.GetMergedRanges().Select(Block));

            // Read from the file the same, and after the row above them goes, a row higher.
            DxfTable read = DxfDatabase.Parse(db.ToText()).ModelSpace.OfType<DxfTable>().Single();
            Assert.Equal(new[] { "1,0-2,0", "1,2-1,3", "3,1-5,2" }, read.GetMergedRanges().Select(Block));
            read.DeleteRows(0, 1);
            Assert.Equal(new[] { "0,0-1,0", "0,2-0,3", "2,1-4,2" }, read.GetMergedRanges().Select(Block));
        }

        [Fact]
        public void EveryListedBlockIsTheOneItsCellsGive()
        {
            var db = new DxfDatabase("AC1032");
            var table = new DxfTable(new GeoPoint3(0.0, 0.0, 0.0), 300, 4, 9.0, 30.0);
            db.ModelSpace.AppendEntity(table);

            for (int r = 1; r < 299; r += 2)
            {
                table.MergeCells(new DxfCellRange(r, 1, r + 1, 2));
            }

            var ranges = table.GetMergedRanges();

            // The title over the four columns, and 149 blocks of two by two.
            Assert.Equal(150, ranges.Count);

            foreach (DxfCellRange range in ranges)
            {
                Assert.Equal(Block(range), Block(table.GetMergeRange(range.BottomRow, range.RightColumn)));
            }
        }
    }
}
