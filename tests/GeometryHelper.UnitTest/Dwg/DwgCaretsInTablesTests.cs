using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// A DWG keeps the characters of a text as they are, while DXF writes a caret and a tab as <c>^ </c> and <c>^I</c>. The
    /// texts of a table, which the DWG writer takes from DXF groups, are turned back to characters on the way in, as those of
    /// TEXT and MTEXT are.
    /// </summary>
    public class DwgCaretsInTablesTests
    {
        [Theory]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void ACellWithACaretAndATab_ComesBackFromEveryDwgVersionUnchanged(string version)
        {
            var db = new DxfDatabase("AC1032");
            var table = new DxfTable(GeoPoint3.Origin, 2, 2, 10.0, 30.0);
            table.SetTextString(1, 0, "x^2 a\tb");
            table.SetTextString(1, 1, "m^^2");
            db.ModelSpace.AppendEntity(table);

            var stream = new MemoryStream();
            DwgWriter.Write(db, stream, version);
            stream.Position = 0;
            DxfTable back = DwgReader.Open(stream).ModelSpace.OfType<DxfTable>().Single();

            Assert.Equal("x^2 a\tb", back.TextString(1, 0));
            Assert.Equal("m^^2", back.TextString(1, 1));
        }
    }
}
