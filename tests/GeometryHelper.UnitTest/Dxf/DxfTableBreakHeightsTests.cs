using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    // The break heights, directions and pieces of a table, as AutoCAD 2021 gave and drew them.
    public class DxfTableBreakHeightsTests
    {
        // 8 rows of 3 columns, 30 wide, the title 11 and the rest 9 high: 74 in all.
        private static (DxfDatabase Database, DxfTable Table) Broken(double height)
        {
            var database = new DxfDatabase("AC1032");
            var table = new DxfTable(new GeoPoint3(0, 0, 0), 8, 3, 9.0, 30.0);
            database.ModelSpace.AppendEntity(table);
            table.SetRowHeight(0, 11.0);
            table.BreakEnabled = true;
            table.TableBreakHeight = height;
            return (database, table);
        }

        private static DxfTable Reopened(DxfDatabase database) =>
            DxfTableBrokenTests.Tables(DxfTableBrokenTests.Open(DxfTableBrokenTests.Saved(database)))[0];

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ATableInOnePieceGivesItsEveryRowInIt(bool repeated)
        {
            var (_, table) = Broken(1000);
            table.RepeatTopLabels = repeated;

            DxfTableBreakPiece piece = Assert.Single(table.GetBreakPieces());

            Assert.Equal((0, 7), (piece.FirstRow, piece.LastRow));
        }

        private static double[] Heights(DxfTable table) =>
            Enumerable.Range(0, 4).Select(table.GetBreakHeight).ToArray();

        [Fact]
        public void ALaterPieceHasAHeightOnlyWithManualHeightsAndOneOfItsOwn()
        {
            var (_, table) = Broken(40);
            Assert.Equal(new[] { 40.0, 0.0, 0.0, 0.0 }, Heights(table));

            table.AllowManualHeights = true;
            Assert.Equal(new[] { 40.0, 0.0, 0.0, 0.0 }, Heights(table));

            table.SetBreakHeight(1, 20);
            Assert.Equal(new[] { 40.0, 20.0, 0.0, 0.0 }, Heights(table));
            Assert.Equal(3, table.GetBreakPieces().Count);
        }

        [Fact]
        public void ThePiecesGiveTheirRowsAndPlaces()
        {
            var (_, table) = Broken(40);

            IReadOnlyList<DxfTableBreakPiece> pieces = table.GetBreakPieces();

            Assert.Equal(new[] { (0, 3), (4, 7) }, pieces.Select(p => (p.FirstRow, p.LastRow)));
            Assert.Equal(90 + table.BreakSpacing, pieces[1].Offset.X, 9);
            table.BreakEnabled = false;
            Assert.Equal((0, 7), (table.GetBreakPieces().Single().FirstRow, table.GetBreakPieces().Single().LastRow));
        }

        // AutoCAD 2021 takes 3 from setpropertyvalue and draws the pieces one below the other.
        [Fact]
        public void ADirectionOfBothRightAndDownIsReadAndLaidOutAsDown()
        {
            var (database, table) = Broken(40);
            table.BreakFlowDirection = DxfTableBreakFlowDirection.Down;
            var record = table.BreakRecord();
            var data = record.Data.ToList();
            int flow = data.FindIndex(g => g.TypeCode == 40 && g.Value.Trim().StartsWith("24.75")) - 1;
            Assert.Equal("2", data[flow].Value.Trim());
            data[flow] = new DxfTypedValue(90, "3");
            record.SetKept(data);
            table.RecomputeTableBlock();

            table = Reopened(database);

            Assert.Equal(DxfTableBreakFlowDirection.Down, table.BreakFlowDirection);
            GeoVector3 second = table.GetBreakPieces()[1].Offset;
            Assert.Equal(0.0, second.X, 9);
            Assert.Equal(-(38 + table.BreakSpacing), second.Y, 9);
            Assert.Throws<ArgumentOutOfRangeException>(() => table.BreakFlowDirection = (DxfTableBreakFlowDirection)3);
        }

        // AutoCAD 2021 takes a break height of -1 and draws a piece a row, 8 tables side by side 893.25 wide.
        [Fact]
        public void ABreakHeightBelowNoughtInAFileGivesAPieceARow()
        {
            var (database, table) = Broken(40);
            var record = table.BreakRecord();
            var data = record.Data.ToList();
            int height = data.FindIndex(g => g.TypeCode == 40 && g.Value.Trim().StartsWith("40"));
            data[height] = new DxfTypedValue(40, "-1.0");
            record.SetKept(data);
            table.RecomputeTableBlock();

            table = Reopened(database);

            Assert.Equal(-1.0, table.TableBreakHeight);
            Assert.Equal(8, table.GetBreakPieces().Count);
            Assert.Equal(7 * (90 + table.BreakSpacing), table.GetBreakPieces()[7].Offset.X, 9);
            Assert.Throws<ArgumentOutOfRangeException>(() => table.TableBreakHeight = -1);
        }

        // A table turned or copied takes its breaks with it, and one never broken is left without.
        [Fact]
        public void TurnedAndCopiedATableKeepsItsBreaksOrHasNone()
        {
            var (database, table) = Broken(40);
            table.TransformBy(GeoTransform3.Scaling(new GeoPoint3(0, 0, 0), 2.0));
            Assert.Equal(80.0, table.TableBreakHeight);
            var copy = (DxfTable)table.Clone();
            database.ModelSpace.AppendEntity(copy);
            Assert.Equal((true, 80.0), (copy.BreakEnabled, copy.TableBreakHeight));

            var whole = new DxfTable(new GeoPoint3(500, 0, 0), 3, 2, 9.0, 30.0);
            database.ModelSpace.AppendEntity(whole);
            whole.TransformBy(GeoTransform3.RotationAxis(new GeoPoint3(0, 0, 0), new GeoVector3(0, 0, 1), Math.PI / 2));
            var again = (DxfTable)whole.Clone();
            database.ModelSpace.AppendEntity(again);
            Assert.False(again.BreakEnabled);
            Assert.Single(again.GetBreakPieces());
        }
    }
}
