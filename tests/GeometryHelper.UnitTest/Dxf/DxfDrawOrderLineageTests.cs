using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The token a file keeps for the order of a draw order table (<c>DxfFile.OrderLineageOf</c>), by which a drawing made in
    /// that order knows the table has not been reordered: it is the same after the cleaning that takes an erased entity's two
    /// groups out of the table, which writes the record again, and new after any other write of the record.
    /// </summary>
    public class DxfDrawOrderLineageTests
    {
        /// <summary>Six lines in model space with a draw order table that lists the last four (the third moved to the top, so that the lines after it take each the handle of the one before).</summary>
        private static DxfDatabase Six(out DxfLine[] lines, out DxfDrawOrderTable table)
        {
            var db = new DxfDatabase("AC1027");
            lines = Enumerable
                .Range(0, 6)
                .Select(i => new DxfLine(new GeoPoint3(0, i * 10, 0), new GeoPoint3(10, i * 10, 0)))
                .ToArray();

            foreach (DxfLine line in lines)
            {
                db.ModelSpace.AppendEntity(line);
            }

            table = db.ModelSpace.CreateDrawOrderTable();
            table.MoveToTop(new[] { lines[2] });
            return db;
        }

        private static object Lineage(DxfDrawOrderTable table) => table.Item.File.OrderLineageOf(table.Item);

        private static string[] Handles(DxfDrawOrderTable table) =>
            table.GetFullDrawOrder().Select(e => e.Handle).ToArray();

        [Fact]
        public void ATableOnWhichAnEntityIsErased_KeepsItsToken_ThroughTheCleaningThatWritesItAgain()
        {
            DxfDatabase db = Six(out DxfLine[] lines, out DxfDrawOrderTable table);
            object before = Lineage(table);
            string[] order = Handles(table);
            Assert.NotNull(before);
            Assert.Same(before, Lineage(table));
            Assert.Contains("331\n" + lines[3].Handle + "\n", db.ToText().Replace("\r\n", "\n"));

            lines[3].Erase();
            string text = db.ToText();

            Assert.Equal(1, table.Item.File.Cleanings);
            Assert.DoesNotContain("331\n" + lines[3].Handle + "\n", text.Replace("\r\n", "\n"));
            Assert.Same(before, Lineage(db.ModelSpace.DrawOrderTable));
            Assert.Equal(order.Where(h => h != lines[3].Handle), Handles(db.ModelSpace.DrawOrderTable));
        }

        [Fact]
        public void ATableCleanedTwice_KeepsItsToken_ThroughBothCleanings()
        {
            DxfDatabase db = Six(out DxfLine[] lines, out DxfDrawOrderTable table);
            object before = Lineage(table);

            lines[3].Erase();
            db.ToText();
            lines[5].Erase();
            db.ToText();

            Assert.Equal(2, table.Item.File.Cleanings);
            Assert.Same(before, Lineage(db.ModelSpace.DrawOrderTable));
        }

        [Fact]
        public void ATableReordered_GivesANewToken_AndOneCleanedAfterItKeepsThatOne()
        {
            DxfDatabase db = Six(out DxfLine[] lines, out DxfDrawOrderTable table);
            object before = Lineage(table);

            table.MoveToBottom(new[] { lines[5] });
            object reordered = Lineage(table);
            Assert.NotSame(before, reordered);

            Assert.Contains("331\n" + lines[0].Handle + "\n", db.ToText().Replace("\r\n", "\n"));
            lines[0].Erase();
            db.ToText();

            Assert.Same(reordered, Lineage(db.ModelSpace.DrawOrderTable));
        }

        [Fact]
        public void ATableReorderedBetweenTheErasingAndTheCleaning_GivesANewToken()
        {
            DxfDatabase db = Six(out DxfLine[] lines, out DxfDrawOrderTable table);
            object before = Lineage(table);

            lines[3].Erase();
            table.MoveToBottom(new[] { lines[5] });
            db.ToText();

            Assert.NotSame(before, Lineage(db.ModelSpace.DrawOrderTable));
        }

        [Fact]
        public void AnEntityBroughtBackByOops_GivesANewToken_AsTheTableListsItAgain()
        {
            DxfDatabase db = Six(out DxfLine[] lines, out DxfDrawOrderTable table);
            object before = Lineage(table);
            string[] order = Handles(table);

            lines[3].Erase();
            db.ToText();
            Assert.Same(before, Lineage(db.ModelSpace.DrawOrderTable));

            db.UneraseObjects(new[] { lines[3] });

            Assert.NotSame(before, Lineage(db.ModelSpace.DrawOrderTable));
            Assert.Equal(order, Handles(db.ModelSpace.DrawOrderTable));
        }

        [Fact]
        public void TheTablesOfTwoDrawings_HaveTokensOfTheirOwn()
        {
            Six(out _, out DxfDrawOrderTable first);
            Six(out _, out DxfDrawOrderTable second);

            Assert.NotSame(Lineage(first), Lineage(second));
        }
    }
}
