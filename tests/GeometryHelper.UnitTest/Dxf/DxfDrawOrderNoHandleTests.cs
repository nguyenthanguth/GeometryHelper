using System;
using System.Linq;
using System.Text.RegularExpressions;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The draw order of a drawing one of whose entities has no handle, as some programs write a DXF: it could not be saved
    /// once the order was changed. The entity is given a handle when the order is, and listed with it.
    /// </summary>
    public class DxfDrawOrderNoHandleTests
    {
        // Two lines, the first at y 0 with no handle, the second at y 10.
        private static DxfDatabase TwoLines()
        {
            var db = new DxfDatabase("AC1015");
            var first = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0));
            db.ModelSpace.AppendEntity(first);
            db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 10, 0), new GeoPoint3(10, 10, 0)));
            string text = db.ToText().Replace("\r", string.Empty);
            string without = Regex.Replace(text, "(\nLINE\n)\\s*5\n" + first.Handle + "\n", "$1");
            Assert.NotEqual(text, without);
            return DxfDatabase.Parse(without);
        }

        private static string Ys(DxfBlockTableRecord block) =>
            string.Join(
                " ",
                block.CreateDrawOrderTable().GetFullDrawOrder().Cast<DxfLine>().Select(line => line.StartPoint.Y)
            );

        [Theory]
        [InlineData(1, "10 0")]
        // The one with no handle is moved as any other is.
        [InlineData(0, "0 10")]
        public void TheOrderIsChangedAndSaved(int moved, string drawn)
        {
            DxfDatabase db = TwoLines();
            DxfEntity entity = db.ModelSpace.Cast<DxfEntity>().ElementAt(moved);

            db.ModelSpace.CreateDrawOrderTable().MoveToBottom(new[] { entity });

            Assert.Equal(drawn, Ys(db.ModelSpace));
            DxfDatabase read = DxfDatabase.Parse(db.ToText());
            Assert.Equal(drawn, Ys(read.ModelSpace));
            Assert.All(read.ModelSpace.Cast<DxfEntity>(), line => Assert.NotNull(line.Handle));
        }

        [Fact]
        public void ARefusalChangesNothing()
        {
            DxfDatabase db = TwoLines();
            DxfDrawOrderTable table = db.ModelSpace.CreateDrawOrderTable();
            string before = db.ToText();

            Assert.Throws<ArgumentException>(() => table.MoveToBottom(new DxfEntity[] { new DxfLine() }));

            Assert.Equal(before, db.ToText());
        }
    }
}
