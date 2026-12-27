using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    // The breaks of a table read and set, as AutoCAD 2021's Properties take them.
    public class DxfTableBreaksTests
    {
        private static DxfTable Broken(string name = "broken") =>
            DxfTableBrokenTests.Tables(DxfTableBrokenTests.Open(DxfTableBrokenTests.Sample(name)))[0];

        // A table made here: 8 rows of 3 columns, the title and header 9 high, 30 wide.
        private static DxfTable Made(DxfDatabase database)
        {
            var table = new DxfTable(new GeoPoint3(0, 0, 0), 8, 3, 9.0, 30.0);
            database.ModelSpace.AppendEntity(table);

            for (int r = 1; r < 8; r++)
            {
                table.SetTextString(r, 0, "r" + r);
            }

            return table;
        }

        private static DxfDatabase Saved(DxfDatabase database) =>
            DxfTableBrokenTests.Open(DxfTableBrokenTests.Saved(database));

        [Fact]
        public void TheBreaksOfATableAutoCadBrokeAreRead()
        {
            DxfTable table = Broken();

            Assert.True(table.BreakEnabled);
            Assert.Equal(30.0, table.TableBreakHeight);
            Assert.Equal(24.75, table.BreakSpacing);
            Assert.Equal(DxfTableBreakFlowDirection.Right, table.BreakFlowDirection);
            Assert.False(table.RepeatTopLabels);
            Assert.False(table.RepeatBottomLabels);
            Assert.False(table.AllowManualPositions);
            Assert.False(table.AllowManualHeights);
            Assert.Equal(229.5, table.GetBreakOffset(2).X, 6);
            Assert.True(Broken("broken-repeat").RepeatTopLabels);
        }

        [Fact]
        public void ATableNeverBrokenReadsAsAutoCadHasIt()
        {
            var database = new DxfDatabase("AC1032");
            DxfTable table = Made(database);

            Assert.False(table.BreakEnabled);
            Assert.Equal(table.Height, table.TableBreakHeight);
            Assert.Equal(24.75, table.BreakSpacing);
            Assert.Equal(DxfTableBreakFlowDirection.Right, table.BreakFlowDirection);
        }

        [Fact]
        public void ATableBrokenHereIsSavedInItsPiecesAndOpenedAsOne()
        {
            var database = new DxfDatabase("AC1032");
            DxfTable table = Made(database);
            table.BreakEnabled = true;
            table.TableBreakHeight = 30.0;
            double whole = table.Height;

            DxfDatabase back = Saved(database);

            DxfTable read = Assert.Single(DxfTableBrokenTests.Tables(back));
            Assert.Equal(8, read.NumRows);
            Assert.Equal(whole, read.Height, 6);
            Assert.True(read.BreakEnabled);
            Assert.Equal(30.0, read.TableBreakHeight);

            // AutoCAD 2021 reads the height of a break only with its flag (2); without it, no height at all.
            Assert.Equal(2, read.ReadBreaks().Entries[0].Flags);
            Assert.Equal(8, table.NumRows);
            Assert.True(DxfTableBrokenTests.Records(DxfTableBrokenTests.Saved(database)).Count > 1);
        }

        [Fact]
        public void TheDirectionSpacingAndTurningOffAreWritten()
        {
            DxfDatabase database = DxfTableBrokenTests.Open(DxfTableBrokenTests.Sample("broken"));
            DxfTable table = DxfTableBrokenTests.Tables(database)[0];

            table.BreakFlowDirection = DxfTableBreakFlowDirection.Down;
            table.BreakSpacing = 5.0;
            var records = DxfTableBrokenTests.Records(DxfTableBrokenTests.Saved(database));
            double first = table.RowHeight(0) + table.RowHeight(1) + table.RowHeight(2);
            Assert.Contains(records, r => r.X == 0.0 && Math.Abs(r.Y + first + 5.0) < 1E-6);

            table.BreakFlowDirection = DxfTableBreakFlowDirection.Left;
            Assert.Equal(-95.0, table.GetBreakOffset(1).X, 6);

            table.BreakEnabled = false;
            Assert.Equal(2, DxfTableBrokenTests.Records(DxfTableBrokenTests.Saved(database)).Count);
            Assert.Equal(30.0, table.TableBreakHeight);
        }

        [Fact]
        public void ManualPositionsAndHeightsPlaceAndFillThePieces()
        {
            DxfTable table = Broken();

            table.SetBreakOffset(1, new GeoVector3(150, -20, 0));
            Assert.True(table.AllowManualPositions);
            Assert.Equal(-20.0, table.GetBreakOffset(1).Y, 6);
            Assert.Equal(264.75, table.GetBreakOffset(2).X, 6);

            table.AllowManualHeights = true;
            table.SetBreakHeight(1, 100.0);
            Assert.Equal(100.0, table.GetBreakHeight(1));
            Assert.Equal(2, table.BreakPieces().Count);
        }

        [Fact]
        public void RepeatedLabelsAreRepeatedInTheFileAndReadOnce()
        {
            DxfDatabase database = DxfTableBrokenTests.Open(DxfTableBrokenTests.Sample("broken"));
            DxfTable table = DxfTableBrokenTests.Tables(database)[0];
            table.RepeatTopLabels = true;

            var records = DxfTableBrokenTests.Records(DxfTableBrokenTests.Saved(database));

            Assert.Equal(6, records.Count(r => r.Rows == 3));
            Assert.Equal(8, DxfTableBrokenTests.Tables(Saved(database))[0].NumRows);
        }

        [Fact]
        public void RecomputeTableBlockDrawsEveryPiece()
        {
            DxfTable table = Broken();
            table.RecomputeTableBlock();

            DxfLine[] lines = table.BlockTableRecord.OfType<DxfLine>().ToArray();
            double right = lines.Max(line => Math.Max(line.StartPoint.X, line.EndPoint.X));
            double bottom = lines.Min(line => Math.Min(line.StartPoint.Y, line.EndPoint.Y));

            Assert.Equal(319.5, right, 6);
            Assert.True(bottom > -30.0);
            Assert.Equal(3, lines.Count(line => !line.Visible));
            Assert.Equal(22, table.BlockTableRecord.OfType<DxfMText>().Count());
        }

        [Fact]
        public void APieceMovedOnItsOwnStaysWhereItIsByAManualPosition()
        {
            byte[] read = DxfTableBrokenTests.Sample("broken");
            string text = System.Text.Encoding.UTF8.GetString(read);
            DxfTable table = DxfTableBrokenTests.Tables(
                DxfDatabase.Parse(
                    text.Replace(
                        "\r\n114.75\r\n 20\r\n0.0\r\n 30\r\n0.0\r\n100",
                        "\r\n200.0\r\n 20\r\n0.0\r\n 30\r\n0.0\r\n100"
                    )
                )
            )[0];

            Assert.True(table.AllowManualPositions);
            Assert.Equal(200.0, table.GetBreakOffset(1).X, 6);
        }
    }
}
