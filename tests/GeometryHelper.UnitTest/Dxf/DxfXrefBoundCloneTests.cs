using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A block that was an external reference and is bound is an ordinary block of the drawing, in its copies too: copied
    /// flagged and with a path as it was, it lost its content in AutoCAD 2021 and in a DWG.
    /// </summary>
    public class DxfXrefBoundCloneTests
    {
        private static DxfDatabase Bound()
        {
            var reference = new DxfDatabase("AC1032") { Insbase = new GeoPoint3(70, 0, 0) };
            reference.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(70, 0, 0), new GeoPoint3(170, 0, 0)));
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = db.AttachXref(".\\grid.dxf", "GRID");
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), block));
            db.BindXref(block, reference, false);
            return db;
        }

        [Fact]
        public void ACopyOfABoundReference_IsAnOrdinaryBlockWithItsContentAndOrigin()
        {
            DxfDatabase db = Bound();
            var copy = new DxfDatabase("AC1032");

            db.WblockCloneObjects(db.ModelSpace.ToList(), copy.ModelSpace);

            DxfBlockTableRecord block = DxfDatabase.Parse(copy.ToText()).BlockTable["GRID"];
            Assert.False(block.IsFromExternalReference);
            Assert.Equal(70.0, block.Origin.X, 9);
            Assert.Single(block);
        }
    }
}
