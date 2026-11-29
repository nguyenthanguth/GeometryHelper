using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The draw order of a block set whole from a list, for a program that moves the entities of another block into this one
    /// and brings their order with them: a list of the entities, the back first, which the table then gives back.
    /// </summary>
    public class DxfDrawOrderSetTests
    {
        private static DxfDatabase Three(out DxfCircle a, out DxfCircle b, out DxfCircle c)
        {
            var database = new DxfDatabase("AC1032");
            a = new DxfCircle(new GeoPoint3(0, 0, 0), GeoVector3.ZAxis, 1);
            b = new DxfCircle(new GeoPoint3(5, 0, 0), GeoVector3.ZAxis, 1);
            c = new DxfCircle(new GeoPoint3(10, 0, 0), GeoVector3.ZAxis, 1);
            database.ModelSpace.AppendEntity(a);
            database.ModelSpace.AppendEntity(b);
            database.ModelSpace.AppendEntity(c);
            return database;
        }

        [Fact]
        public void TheFullDrawOrderSetFromAList_IsTheListWhole_AndReadsBackAfterASave()
        {
            DxfDatabase database = Three(out DxfCircle a, out DxfCircle b, out DxfCircle c);
            DxfDrawOrderTable table = database.ModelSpace.CreateDrawOrderTable();

            table.SetFullDrawOrder(new DxfEntity[] { c, a, b });

            Assert.Equal(new[] { c.Handle, a.Handle, b.Handle }, table.GetFullDrawOrder().Select(e => e.Handle));
            DxfDatabase again = DxfDatabase.Parse(database.ToText());
            Assert.Equal(
                new[] { c.Handle, a.Handle, b.Handle },
                again.ModelSpace.DrawOrderTable.GetFullDrawOrder().Select(e => e.Handle)
            );
        }

        [Fact]
        public void TheFullDrawOrderSetFromAShortList_PutsWhatItLeavesOutOnTop_AndPassesOverWhatTheBlockDoesNotHold()
        {
            DxfDatabase database = Three(out DxfCircle a, out DxfCircle b, out DxfCircle c);
            DxfDrawOrderTable table = database.ModelSpace.CreateDrawOrderTable();
            var elsewhere = new DxfCircle(new GeoPoint3(0, 9, 0), GeoVector3.ZAxis, 1);
            database.PaperSpace.AppendEntity(elsewhere);

            table.SetFullDrawOrder(new DxfEntity[] { b, null, elsewhere, b });

            Assert.Equal(new[] { b.Handle, a.Handle, c.Handle }, table.GetFullDrawOrder().Select(e => e.Handle));
            Assert.Throws<ArgumentNullException>(() => table.SetFullDrawOrder(null));
        }
    }
}
