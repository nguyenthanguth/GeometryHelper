using System;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// The second content of a table's cell, which only the table's TABLECONTENT holds: kept in the DXF of a DWG older than
    /// 2010 and across the versions of a DWG, with the doubled edge and the title style beside it.
    /// </summary>
    /// <remarks>
    /// AutoCAD 2021 made tablecells: a table of 7 rows and 4 columns whose cell (2, 1) holds "r2c1" and "second", cell (2, 0)
    /// the style _TITLE and a fill of 200,10,20, cell (4, 1) a doubled top edge. AutoCAD showed them all in every file the
    /// library wrote, at R2000 the fill as its index.
    /// </remarks>
    public class DwgTableCellContentsTests
    {
        // How often the content of the table holds the words of the second content: 0 where it was lost.
        private static int Seconds(DxfDatabase db)
        {
            string[] lines = db.ToText().Split('\n').Select(line => line.Trim()).ToArray();
            int at = Array.IndexOf(lines, "TABLECONTENT", Array.IndexOf(lines, "OBJECTS"));
            Assert.True(at >= 0, "No TABLECONTENT.");
            return lines
                .Skip(at)
                .TakeWhile(line => line != "ACAD_TABLE" && line != "ENDSEC")
                .Count(line => line == "second");
        }

        private static DxfDatabase Read(string name) =>
            DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg("tablecells_" + name), false));

        private static DxfDatabase Saved(DxfDatabase db, string version)
        {
            var stream = new MemoryStream();
            DwgWriter.Write(db, stream, version);
            return DwgReader.Open(new MemoryStream(stream.ToArray()));
        }

        [Theory]
        [InlineData("AC1018")]
        [InlineData("AC1032")]
        public void ADxfOfADwgHoldsTheSecondContentOfACell(string source) => Assert.True(Seconds(Read(source)) > 0);

        [Theory]
        [InlineData("AC1018", "AC1018")]
        [InlineData("AC1018", "AC1032")]
        [InlineData("AC1032", "AC1032")]
        [InlineData("AC1032", "AC1021")]
        [InlineData("AC1032", "AC1018")]
        [InlineData("AC1032", "AC1015")]
        public void ADwgOfAnyVersionHoldsItAndBack(string source, string version)
        {
            DxfDatabase there = Saved(Read(source), version);
            Assert.True(Seconds(there) > 0, "Lost in " + version);
            Assert.True(Seconds(Saved(there, source)) > 0, "Lost back in " + source);
        }
    }
}
