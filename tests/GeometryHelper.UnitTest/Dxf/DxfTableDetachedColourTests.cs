using System;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    public class DxfTableDetachedColourTests
    {
        private static DxfDatabase Drawing(string version)
        {
            var db = new DxfDatabase(version);
            db.NamedObjectsDictionary.SetAt("ACAD_TABLESTYLE", new DxfDBDictionary());
            db.TableStyleDictionary.SetAt("Standard", new DxfTableStyle());
            return db;
        }

        [Fact]
        public void ADetachedTableOfATrueCellColour_IsRefusedByADrawingOfR2000()
        {
            var copy = new DxfTable(GeoPoint3.Origin, 4, 2, 15.0, 30.0);
            copy.SetContentColor(2, 0, DxfColor.FromRgb(10, 120, 130));
            DxfDatabase to = Drawing("AC1015");

            ArgumentException refused = Assert.Throws<ArgumentException>(() => to.ModelSpace.AppendEntity(copy));

            Assert.Contains("true colours", refused.Message, StringComparison.Ordinal);
            Assert.Empty(to.ModelSpace);
        }
    }
}
