using System.Diagnostics;
using System.IO;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A height of a row or a width of a column set costs that group, not the table: a tool that set each row's height of a
    /// table of 2,000 rows in a loop waited 20 s and more. And the merged blocks of a table of thousands of them are not
    /// walked for each cell asked.
    /// </summary>
    public class DxfTableSizeSpeedTests
    {
        private static DxfTable Table(int rows, int columns, out DxfDatabase db)
        {
            db = new DxfDatabase("AC1032");
            var table = new DxfTable(new GeoPoint3(0, 0, 0), rows, columns, 9.0, 40.0);
            db.ModelSpace.AppendEntity(table);

            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < columns; c++)
                {
                    table.SetTextString(r, c, "a");
                }
            }

            return table;
        }

        private static DxfTable Reopened(DxfDatabase db)
        {
            var stream = new MemoryStream();
            db.Save(stream);
            return DxfDatabase.Open(new MemoryStream(stream.ToArray())).ModelSpace.OfType<DxfTable>().Single();
        }

        // 2,000 heights and 2,000 widths: a few milliseconds, where each wrote the record anew, 8 ms a time.
        [Fact]
        public void TheSizesSetOneByOne_DoNotWriteTheTableAnew()
        {
            DxfTable table = Table(2000, 4, out DxfDatabase db);

            // The first edit writes the record whole, and the second finds where its groups stand: once each.
            table.SetRowHeight(0, 10.0);
            table.SetRowHeight(0, 10.5);
            var watch = Stopwatch.StartNew();

            for (int r = 0; r < 2000; r++)
            {
                table.SetRowHeight(r, 11.0 + r % 3);
                Assert.Equal(11.0 + r % 3, table.RowHeight(r), 9);
                Assert.Equal(DxfTableCellType.TextCell, table.CellType(r, 0));
                Assert.Equal(1.5, table.VerticalCellMargin, 9);
                Assert.NotEqual(DxfRowType.UnknownRow, table.RowType(r));
                table.SetColumnWidth(r % 4, 30.0 + r % 7);
            }

            Assert.True(watch.ElapsedMilliseconds < 1000, watch.ElapsedMilliseconds + " ms");

            DxfTable opened = Reopened(db);
            Assert.Equal(table.Height, opened.Height, 9);
            Assert.Equal(table.Width, opened.Width, 9);
            Assert.Equal(11.0 + 1999 % 3, opened.RowHeight(1999), 9);
            Assert.Equal(30.0 + 1999 % 7, opened.ColumnWidth(3), 9);
            Assert.Equal("a", opened.TextString(1999, 3));
        }

        // Sizes set between texts, merges, unmerges and rows put in, read back as written and as the drawing saved reads them.
        [Fact]
        public void TheSizesSetBetweenOtherWrites_AreThoseRead()
        {
            DxfTable table = Table(200, 3, out DxfDatabase db);
            table.SetRowHeight(0, 12.0);

            for (int r = 0; r < 200; r++)
            {
                table.SetRowHeight(r, 100.0 + r);
                table.SetTextString(r, r % 3, "row " + r);
                Assert.Equal(100.0 + r, table.RowHeight(r), 9);
                Assert.Equal("row " + r, table.TextString(r, r % 3));
            }

            table.MergeCells(new DxfCellRange(3, 0, 4, 1));
            table.SetRowHeight(3, 7.0);
            Assert.Equal(4, table.GetMergeRange(4, 1).BottomRow);
            table.SetColumnWidth(2, 55.0);
            table.InsertRows(5, 6.0, 1);
            table.SetRowHeight(6, 8.0);
            table.SetRowHeight(5.0);
            table.SetRowHeight(200, 9.0);
            table.UnmergeCells(new DxfCellRange(3, 0, 3, 0));

            Assert.Equal(200 * 5.0 + 9.0, table.Height, 9);
            Assert.Equal(135.0, table.Width, 9);
            DxfTable opened = Reopened(db);
            Assert.Equal(table.Height, opened.Height, 9);
            Assert.Equal(table.Width, opened.Width, 9);
            Assert.Equal(9.0, opened.RowHeight(200), 9);
            Assert.Equal("row 100", opened.TextString(101, 100 % 3));
            Assert.Equal(3, opened.GetMergeRange(3, 0).BottomRow);
        }

        // A table in no drawing, its sizes set one by one and then added to one, and a table of a block.
        [Fact]
        public void TheSizesOfATableInNoDrawingOrInABlock_AreKept()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            var loose = new DxfTable(new GeoPoint3(0, 0, 0), 4, 3, 9.0, 40.0);
            var inBlock = new DxfTable(new GeoPoint3(0, 0, 0), 4, 3, 9.0, 40.0);
            block.AppendEntity(inBlock);

            foreach (DxfTable table in new[] { loose, inBlock })
            {
                table.SetTextString(2, 1, "a");

                for (int r = 0; r < 4; r++)
                {
                    table.SetRowHeight(r, 10.0 + r);
                    table.SetColumnWidth(r % 3, 100.0 + r);
                }

                Assert.Equal(46.0, table.Height, 9);
            }

            db.ModelSpace.AppendEntity(loose);
            var stream = new MemoryStream();
            db.Save(stream);
            DxfDatabase opened = DxfDatabase.Open(new MemoryStream(stream.ToArray()));
            var tables = opened
                .ModelSpace.OfType<DxfTable>()
                .Concat(opened.BlockTable["B"].OfType<DxfTable>())
                .ToList();
            Assert.Equal(2, tables.Count);

            foreach (DxfTable table in tables)
            {
                Assert.Equal(46.0, table.Height, 9);
                Assert.Equal(103.0 + 101.0 + 102.0, table.Width, 9);
                Assert.Equal("a", table.TextString(2, 1));
            }
        }

        // Every cell of a table of 4,000 rows by 4 columns whose rows are merged in pairs of cells: 8,000 blocks, walked for
        // each of the 16,000 cells.
        [Fact]
        public void TheMergeRangesOfEveryCell_DoNotWalkEveryBlockEachTime()
        {
            DxfTable table = Table(4000, 4, out _);

            for (int r = 1; r < 4000; r++)
            {
                table.MergeCells(new DxfCellRange(r, 0, r, 1));
                table.MergeCells(new DxfCellRange(r, 2, r, 3));
            }

            table.GetMergeRange(0, 0);
            var watch = Stopwatch.StartNew();

            for (int r = 1; r < 4000; r++)
            {
                for (int c = 0; c < 4; c++)
                {
                    DxfCellRange range = table.GetMergeRange(r, c);
                    Assert.Equal((r, c / 2 * 2, r, c / 2 * 2 + 1), Corners(range));
                }
            }

            Assert.True(watch.ElapsedMilliseconds < 300, watch.ElapsedMilliseconds + " ms");

            // The blocks as they stand after one more of them is taken apart and another made across two rows.
            table.UnmergeCells(new DxfCellRange(10, 0, 10, 0));
            table.MergeCells(new DxfCellRange(20, 0, 21, 3));

            for (int i = 0; i < 4; i++)
            {
                for (int r = 1; r < 4000; r++)
                {
                    Assert.Equal(
                        r == 10 ? (10, 1, 10, 1)
                            : r == 20 || r == 21 ? (20, 0, 21, 3)
                            : (r, 0, r, 1),
                        Corners(table.GetMergeRange(r, 1))
                    );
                }
            }
        }

        private static (int, int, int, int) Corners(DxfCellRange range) =>
            (range.TopRow, range.LeftColumn, range.BottomRow, range.RightColumn);
    }
}
