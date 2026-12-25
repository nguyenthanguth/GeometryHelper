using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// A block of merged cells whose top left cell says it is merged itself (<c>173 1</c>), as some writers give it and
    /// AutoCAD 2021 reads from a DXF, written to a DWG.
    /// </summary>
    public class DwgTableMergedAnchorTests
    {
        [Theory]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void AMergedTitleWhoseTopLeftCellSaysItIsMerged_StaysMergedInADwg(string version)
        {
            var db = new DxfDatabase(version);
            db.NamedObjectsDictionary.SetAt("ACAD_TABLESTYLE", new DxfDBDictionary());
            db.TableStyleDictionary.SetAt("Standard", new DxfTableStyle());
            db.ModelSpace.AppendEntity(new DxfTable(GeoPoint3.Origin, 3, 2, 10.0, 30.0));
            string text = db.ToText();
            string anchor = "173\n0\n174\n0\n175\n2\n";
            Assert.Contains(anchor, text);
            DxfDatabase read = DxfDatabase.Parse(text.Replace(anchor, "173\n1\n174\n0\n175\n2\n"));
            var stream = new MemoryStream();

            DwgWriter.Write(read, stream, version);

            var back = DxfDatabase.Open(new MemoryStream(DwgReader.ToDxf(stream.ToArray())));
            DxfTable table = back.ModelSpace.OfType<DxfTable>().Single();
            Assert.Equal(1, table.GetMergeRange(0, 1).LeftColumn + 1);
            Assert.Equal(1, table.GetMergeRange(0, 0).RightColumn);
        }
    }
}
