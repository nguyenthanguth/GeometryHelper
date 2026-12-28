using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// An edit of a table of a DWG written in the version it was read from reaches the content AutoCAD 2021 draws the table by,
    /// and leaves the other cells what they were.
    /// </summary>
    /// <remarks>
    /// AutoCAD 2021 made tableattribute: a table of 5 rows and 3 columns whose cell (2, 1) holds "r2c1" and "second" and cell
    /// (3, 1) a block whose attribute says "word". The DXF once left such a content out, and the DWG held it as it was read,
    /// so that AutoCAD showed no edit at all; written anew, it showed each, with the second content, the word and the doubled
    /// edge. tablecells (see DwgTableCellContentsTests) is the same without an attribute.
    /// </remarks>
    public class DwgTableCellEditTests
    {
        private static DxfDatabase Read(byte[] dwg) => DwgReader.Open(new MemoryStream(dwg));

        private static byte[] Edited(string name, string version, System.Action<DxfTable> edit)
        {
            DxfDatabase db = Read(DwgAnswerKey.Dwg(name));
            edit(db.ModelSpace.OfType<DxfTable>().First());
            var stream = new MemoryStream();
            DwgWriter.Write(db, stream, version);
            return stream.ToArray();
        }

        // The lines of the content of the written DWG's table, as its DXF gives it.
        private static string[] ContentOf(byte[] dwg)
        {
            string[] lines = Read(dwg).ToText().Split('\n').Select(line => line.Trim()).ToArray();
            int at = System.Array.IndexOf(lines, "TABLECONTENT", System.Array.IndexOf(lines, "OBJECTS"));
            return lines.Skip(at).TakeWhile(line => line != "ACAD_TABLE" && line != "ENDSEC").ToArray();
        }

        [Fact]
        public void ATextSetInATableOfABlockWithAttributes_IsInItsContentWithTheRest()
        {
            string[] content = ContentOf(
                Edited("tableattribute_AC1032", "AC1032", table => table.SetTextString(1, 0, "EDITED"))
            );

            Assert.Contains("EDITED", content);
            Assert.Contains("r2c1", content);
            Assert.Contains("second", content);
            Assert.Contains("word", content);
        }

        [Fact]
        public void ARowPutInATableOfABlockWithAttributes_IsInItsContent()
        {
            string[] content = ContentOf(
                Edited("tableattribute_AC1032", "AC1032", table => table.InsertRows(1, 9.0, 1))
            );

            Assert.Equal(6, content.Count(line => line == "ROW"));
            Assert.Contains("second", content);
        }

        [Fact]
        public void ATextSetInATableWhoseContentTheDxfHolds_IsInThatContent()
        {
            DxfDatabase again = Read(
                Edited("tablecells_AC1032", "AC1032", table => table.SetTextString(1, 0, "EDITED"))
            );
            string[] lines = again.ToText().Split('\n').Select(line => line.Trim()).ToArray();
            int at = System.Array.IndexOf(lines, "TABLECONTENT", System.Array.IndexOf(lines, "OBJECTS"));

            Assert.True(at >= 0, "No TABLECONTENT.");
            string[] record = lines.Skip(at).TakeWhile(line => line != "ENDSEC").ToArray();
            Assert.Contains("EDITED", record);
            Assert.Contains("second", record);
        }

        [Fact]
        public void ARowPutInATableOfR2004_HasNewValuesAsThatVersionHoldsThem()
        {
            // AutoCAD 2021 did not open the R2004 DXF whose new cells held the values of R2007.
            DxfDatabase db = Read(DwgAnswerKey.Dwg("tablecells_AC1018"));
            db.ModelSpace.OfType<DxfTable>().First().InsertRows(1, 9.0, 1);
            string[] lines = db.ToText().Split('\n').Select(line => line.Trim()).ToArray();

            for (int i = 0; i + 1 < lines.Length; i++)
            {
                Assert.False(lines[i] == "DATAMAP_VALUE" && lines[i + 1] == "93", "A value of R2007 at line " + i);
            }
        }
    }
}
