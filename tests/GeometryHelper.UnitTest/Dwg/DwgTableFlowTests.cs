using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// The flow of a table's own, group 70 under bit 4 of its flags (93), which AutoCAD 2021 gives a table that MIRROR turns
    /// over a horizontal line: written as DWG and read back, it flows from bottom to top still.
    /// </summary>
    public class DwgTableFlowTests
    {
        [Theory]
        [InlineData("AC1032", 1)]
        [InlineData("AC1032", 0)]
        [InlineData("AC1024", 1)]
        [InlineData("AC1021", 1)]
        [InlineData("AC1018", 1)]
        [InlineData("AC1015", 1)]
        public void ATableThatFlowsItsOwnWay_WrittenAsDwg_KeepsItsFlow(string version, int flow)
        {
            var database = new DxfDatabase("AC1032");
            var table = new DxfTable(new GeoPoint3(0.0, 0.0, 0.0), 4, 3, 10.0, 30.0);
            database.ModelSpace.AppendEntity(table);

            DxfDatabase given = DxfDatabase.Parse(Flowing(database.ToText(), flow));
            DxfTable read = Reopened(given, version);

            DxfFlowDirection expected = flow == 1 ? DxfFlowDirection.BottomToTop : DxfFlowDirection.TopToBottom;
            Assert.Equal(expected, given.ModelSpace.OfType<DxfTable>().Single().FlowDirection);
            Assert.Equal(expected, read.FlowDirection);
            Assert.Equal(4, read.NumRows);
        }

        private static DxfTable Reopened(DxfDatabase database, string version)
        {
            byte[] dwg = DwgWriter.ToDwg(database, version);
            return DwgReader.Open(new MemoryStream(dwg, false)).ModelSpace.OfType<DxfTable>().Single();
        }

        // The table's flags 93 with bit 4 set, and the flow after the flags 96, as AutoCAD writes them.
        private static string Flowing(string text, int flow)
        {
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            int table = System.Array.FindIndex(lines, line => line == "AcDbTable");
            int flags = -1;
            int last = -1;

            for (int i = table + 1; i + 1 < lines.Length && (flags < 0 || last < 0); i += 2)
            {
                flags = flags < 0 && lines[i].Trim() == "93" ? i : flags;
                last = last < 0 && lines[i].Trim() == "96" ? i : last;
            }

            lines[flags + 1] = "4";
            var result = lines.ToList();
            result.InsertRange(last + 2, new[] { "70", flow.ToString() });
            return string.Join("\r\n", result);
        }
    }
}
