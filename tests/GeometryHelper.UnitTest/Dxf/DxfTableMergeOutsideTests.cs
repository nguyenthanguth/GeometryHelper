using System;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    public class DxfTableMergeOutsideTests
    {
        private static DxfTable Table(DxfDatabase db) => db.ModelSpace.OfType<DxfTable>().Single();

        /// <summary>
        /// A table of five rows and four columns whose cell (row, column) spans <paramref name="wide"/> by
        /// <paramref name="high"/> cells, more than the table has: the spans a stale merged range leaves behind, written
        /// into the cell's own 175 and 176 in the DXF.
        /// </summary>
        private static DxfDatabase Stale(int row, int column, int wide, int high)
        {
            var db = new DxfDatabase("AC1032");
            db.ModelSpace.AppendEntity(new DxfTable(GeoPoint3.Origin, 5, 4, 10.0, 30.0));
            const string alone = "175\n1\n176\n1\n";
            string[] parts = db.ToText().Replace("\r\n", "\n").Split(new[] { alone }, StringSplitOptions.None);
            Assert.Equal(20, parts.Length); // every cell but the first, the title over its 4 columns
            var text = new StringBuilder(parts[0]);

            for (int k = 1; k < parts.Length; k++)
            {
                text.Append(k == row * 4 + column ? $"175\n{wide}\n176\n{high}\n" : alone).Append(parts[k]);
            }

            return DxfDatabase.Parse(text.ToString());
        }

        private static DxfDatabase ThroughDwg(DxfDatabase db)
        {
            var stream = new MemoryStream();
            DwgWriter.Write(db, stream, "AC1021");
            stream.Position = 0;
            return DwgReader.Open(stream);
        }

        public static TheoryData<int, int, int, int, bool> Spans()
        {
            var data = new TheoryData<int, int, int, int, bool>();

            foreach (bool dwg in new[] { false, true })
            {
                data.Add(4, 3, 3, 1, dwg);
                data.Add(2, 1, 1, 8, dwg);

                // The writer of DWG has no room for such spans: from a DXF alone.
                if (!dwg)
                {
                    data.Add(1, 1, int.MaxValue, int.MaxValue, dwg);
                }
            }

            return data;
        }

        [Theory]
        [MemberData(nameof(Spans))]
        public void ABlockReachingOutsideTheTable_IsGivenCutAtItsLastRowAndColumn(
            int row,
            int column,
            int wide,
            int high,
            bool dwg
        )
        {
            DxfDatabase db = Stale(row, column, wide, high);
            DxfTable table = Table(dwg ? ThroughDwg(db) : db);
            int bottom = (int)Math.Min(4, row + (long)high - 1);
            int right = (int)Math.Min(3, column + (long)wide - 1);

            DxfCellRange range = table.GetMergeRange(bottom, right);

            Assert.Equal(
                (row, column, bottom, right),
                (range.TopRow, range.LeftColumn, range.BottomRow, range.RightColumn)
            );
        }

        [Theory]
        [MemberData(nameof(Spans))]
        public void ATableWithABlockReachingOutsideIt_IsEditedAndDrawn(
            int row,
            int column,
            int wide,
            int high,
            bool dwg
        )
        {
            DxfDatabase db = Stale(row, column, wide, high);
            DxfTable table = Table(dwg ? ThroughDwg(db) : db);
            DxfCellRange range = table.GetMergeRange(row, column);

            for (int r = range.TopRow; r <= range.BottomRow; r++)
            {
                for (int c = range.LeftColumn; c <= range.RightColumn; c++)
                {
                    table.SetTextString(r, c, "edited");
                }
            }

            table.SetTextString(0, 0, "title");
            table.RecomputeTableBlock();

            Assert.Equal("edited", table.TextString(row, column));
            Assert.Equal(4, table.GetCellExtents(row, column, true).Count);
        }

        [Fact]
        public void ABlockOfTheLargestSpans_IsDrawnAndWrittenAsOneThatEndsAtTheTablesEdge()
        {
            string Edited(int wide, int high)
            {
                DxfDatabase db = Stale(1, 1, wide, high);
                Table(db).SetTextString(1, 1, "edited");
                Table(db).RecomputeTableBlock();
                return db.ToText().Replace("\r\n", "\n").Replace($"175\n{wide}\n176\n{high}\n", "175\n3\n176\n4\n");
            }

            Assert.Equal(Edited(3, 4), Edited(int.MaxValue, int.MaxValue));
        }
    }
}
