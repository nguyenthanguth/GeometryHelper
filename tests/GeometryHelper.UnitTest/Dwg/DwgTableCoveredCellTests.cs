using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    public class DwgTableCoveredCellTests
    {
        [Theory]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void TheWordsOfACellUnderAMerge_ComeBackFromDwg(string version)
        {
            // Row 1 merged over its two columns; the covered cell keeps its words, as AutoCAD 2021 keeps them in a table
            // whose cells were written before they were merged.
            var db = new DxfDatabase("AC1032");
            var table = new DxfTable(GeoPoint3.Origin, 3, 2, 10.0, 30.0);
            db.ModelSpace.AppendEntity(table);
            table.MergeCells(new DxfCellRange(table, 1, 0, 1, 1));
            table.SetTextString(1, 0, "shown");
            table.SetTextString(1, 1, "kept");
            Assert.Equal("kept", table.TextString(1, 1));

            var stream = new MemoryStream();
            DwgWriter.Write(db, stream, version);
            stream.Position = 0;
            DxfTable back = DwgReader.Open(stream).ModelSpace.OfType<DxfTable>().Single();

            Assert.Equal("shown", back.TextString(1, 0));
            Assert.Equal("kept", back.TextString(1, 1));
        }

        [Theory]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void TheFieldOfACellUnderAMerge_ComesBackFromDwg(string version)
        {
            // AutoCAD 2021 drops the field a cell has when it is merged over, and keeps one a covered cell is given after.
            var db = new DxfDatabase("AC1032");
            var table = new DxfTable(GeoPoint3.Origin, 3, 2, 10.0, 30.0);
            db.ModelSpace.AppendEntity(table);
            table.MergeCells(new DxfCellRange(table, 1, 0, 1, 1));
            table.SetFieldCode(1, 1, 0, "%<\\AcVar Login>%");
            string code = table.GetFieldCode(1, 1, 0);
            Assert.Contains("AcVar Login", code);

            var stream = new MemoryStream();
            DwgWriter.Write(db, stream, version);
            stream.Position = 0;
            DxfTable back = DwgReader.Open(stream).ModelSpace.OfType<DxfTable>().Single();

            Assert.Equal(code, back.GetFieldCode(1, 1, 0));
        }
    }
}
