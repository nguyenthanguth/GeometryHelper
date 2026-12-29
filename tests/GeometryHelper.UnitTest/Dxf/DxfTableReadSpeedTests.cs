using System;
using System.Diagnostics;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The reads of a table between its writes cost the cell or the number they ask for, not the table: a table of 2,000 rows
    /// by 8 columns filled by a caller that reads between its writes took 9 s.
    /// </summary>
    public class DxfTableReadSpeedTests
    {
        private const int Rows = 2000;
        private const int Columns = 8;

        // A table of 2,000 rows by 8 columns, every cell set, so that its cells are written one by one.
        private static DxfTable Filled()
        {
            var db = new DxfDatabase("AC1032");
            var table = new DxfTable(new GeoPoint3(0, 0, 0), Rows, Columns, 9.0, 40.0);
            db.ModelSpace.AppendEntity(table);

            for (int r = 0; r < Rows; r++)
            {
                for (int c = 0; c < Columns; c++)
                {
                    table.SetTextString(r, c, "a");
                }
            }

            return table;
        }

        public static TheoryData<string> Reads =>
            new TheoryData<string>
            {
                "Handle",
                "NumRows",
                "TextString",
                "GetMergeRange",
                "GetCellState",
                "RowType",
                "TableStyle",
                "Position",
            };

        // 200 writes, each after a read: a few milliseconds, where reading the table anew at each took 0.6 to 6 ms a time.
        [Theory]
        [MemberData(nameof(Reads))]
        public void AReadBetweenWrites_DoesNotReadTheTableAnew(string read)
        {
            DxfTable table = Filled();
            Action act = Reader(table, read);
            act();
            table.SetTextString(1, 1, "b");
            act();
            var watch = Stopwatch.StartNew();

            for (int i = 0; i < 200; i++)
            {
                table.SetTextString(1 + i, i % Columns, "c" + i);
                act();
            }

            Assert.True(watch.ElapsedMilliseconds < 100, read + ": " + watch.ElapsedMilliseconds + " ms");
        }

        private static Action Reader(DxfTable table, string read)
        {
            switch (read)
            {
                case "Handle":
                    return () => Assert.NotNull(table.Handle);
                case "NumRows":
                    return () => Assert.Equal(Rows, table.NumRows);
                case "TextString":
                    return () => Assert.Equal("a", table.TextString(Rows - 1, 0));
                case "GetMergeRange":
                    return () => Assert.Equal(0, table.GetMergeRange(Rows - 1, 1).LeftColumn - 1);
                case "GetCellState":
                    return () => Assert.Equal(DxfCellState.None, table.GetCellState(3, 3));
                case "RowType":
                    return () => Assert.Equal(DxfRowType.DataRow, table.RowType(Rows - 1));
                case "TableStyle":
                    return () => Assert.NotNull(table.TableStyleName);
                default:
                    return () => Assert.Equal(0.0, table.Position.X, 9);
            }
        }

        // What is read between the writes is what was written: texts, the blocks merged and unmerged since a merge range was
        // first read, and the same again of the drawing saved and opened.
        [Fact]
        public void TheReadsBetweenWrites_GiveWhatWasWritten()
        {
            var db = new DxfDatabase("AC1032");
            var table = new DxfTable(new GeoPoint3(0, 0, 0), 6, 4, 9.0, 40.0);
            db.ModelSpace.AppendEntity(table);

            for (int r = 1; r < 6; r++)
            {
                for (int c = 0; c < 4; c++)
                {
                    table.SetTextString(r, c, "a");
                }
            }

            string handle = table.Handle;
            Assert.Equal(2, table.GetMergeRange(2, 2).LeftColumn);
            table.MergeCells(new DxfCellRange(2, 1, 3, 2));
            table.SetTextString(5, 3, "last");
            DxfCellRange range = table.GetMergeRange(3, 2);
            Assert.Equal((2, 1, 3, 2), (range.TopRow, range.LeftColumn, range.BottomRow, range.RightColumn));
            table.SetTextString(4, 0, "four");
            Assert.Equal("four", table.TextString(4, 0));
            Assert.Equal("last", table.TextString(5, 3));
            Assert.Equal(handle, table.Handle);
            table.UnmergeCells(new DxfCellRange(2, 1, 2, 1));
            Assert.Equal(2, table.GetMergeRange(3, 2).LeftColumn);
            Assert.Equal(3, table.GetMergeRange(3, 2).TopRow);
            Assert.Throws<ArgumentOutOfRangeException>(() => table.TextString(6, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => table.GetMergeRange(0, 4));

            var stream = new System.IO.MemoryStream();
            db.Save(stream);
            DxfTable opened = DxfDatabase
                .Open(new System.IO.MemoryStream(stream.ToArray()))
                .ModelSpace.OfType<DxfTable>()
                .Single();
            Assert.Equal("four", opened.TextString(4, 0));
        }
    }
}
