using System;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// A table with the words of a block's attribute in a cell keeps its whole content: in the DXF of a DWG, in a DWG of
    /// another version, and as the library makes such a cell.
    /// </summary>
    /// <remarks>
    /// AutoCAD 2021 made tableattribute (see DwgTableCellEditTests): cell (2, 1) holds "r2c1" and "second", cell (3, 1) a
    /// block whose attribute says "word", cell (4, 1) a top edge doubled 0.8 apart. The library left the content out of the
    /// DXF, so that the second content and the doubled edge were lost there, and lost the doubled edge of a DWG where a row or
    /// a column was put in or taken out; AutoCAD showed all three in the files written now.
    /// </remarks>
    public class DwgTableCellAttributeTests
    {
        private static DxfDatabase Read(byte[] dwg) => DwgReader.Open(new MemoryStream(dwg));

        private static byte[] Written(DxfDatabase db, string version)
        {
            var stream = new MemoryStream();
            DwgWriter.Write(db, stream, version);
            return stream.ToArray();
        }

        // How many lines of the TABLECONTENT of the drawing's table are the words given.
        private static int Count(DxfDatabase db, string words)
        {
            string[] lines = db.ToText().Split('\n').Select(line => line.Trim()).ToArray();
            int at = Array.IndexOf(lines, "TABLECONTENT", Array.IndexOf(lines, "OBJECTS"));
            Assert.True(at >= 0, "No TABLECONTENT.");
            return lines
                .Skip(at)
                .TakeWhile(line => line != "ACAD_TABLE" && line != "ENDSEC")
                .Count(line => line == words);
        }

        private static void HoldsAll(DxfDatabase db)
        {
            Assert.Equal(1, Count(db, "word"));
            Assert.True(Count(db, "second") > 0, "The second content is lost.");
            Assert.True(Count(db, "0.8") > 0, "The doubled edge is lost.");
        }

        private static DxfDatabase Attributed() => Read(DwgAnswerKey.Dwg("tableattribute_AC1032"));

        [Fact]
        public void ADxfOfADwgHoldsTheWordsTheSecondContentAndTheDoubledEdge() => HoldsAll(Attributed());

        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1024")]
        [InlineData("AC1018")]
        public void ADwgOfAnyVersionHoldsThem(string version) => HoldsAll(Read(Written(Attributed(), version)));

        [Theory]
        [InlineData("row put in")]
        [InlineData("row taken out")]
        [InlineData("column put in")]
        public void ATableWithARowOrAColumnPutInOrTakenOut_KeepsThem(string edit)
        {
            DxfDatabase db = Attributed();
            DxfTable table = db.ModelSpace.OfType<DxfTable>().First();

            if (edit == "row put in")
            {
                table.InsertRows(1, 9.0, 1);
            }
            else if (edit == "row taken out")
            {
                table.DeleteRows(1, 1);
            }
            else
            {
                table.InsertColumns(1, 25.0, 1);
            }

            HoldsAll(Read(Written(db, "AC1032")));
        }

        // The content names the attribute definition by its handle before the words, in the DXF of the DWG written too.
        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1018")]
        public void TheContentOfAWrittenDwg_NamesTheAttributeDefinition(string version)
        {
            DxfDatabase db = Read(Written(Attributed(), version));

            string[] lines = db.ToText().Split('\n').Select(line => line.Trim()).ToArray();
            int words = Array.IndexOf(
                lines,
                "word",
                Array.IndexOf(lines, "TABLECONTENT", Array.IndexOf(lines, "OBJECTS"))
            );
            Assert.Equal("330", lines[words - 3]);
            Assert.NotEqual("0", lines[words - 2]);
        }

        // A DWG the library wrote, read again and edited: its table held the two contents where AutoCAD 2021 holds a block
        // cell, so that the content made anew lost the second.
        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1024")]
        public void ADwgWrittenReadAndEditedAgain_KeepsThem(string version)
        {
            DxfDatabase db = Read(Written(Attributed(), version));
            db.ModelSpace.OfType<DxfTable>().First().SetTextString(0, 0, "AGAIN");

            HoldsAll(Read(Written(db, version)));
        }

        // A block cell the library puts into a table that has a TABLECONTENT of its own: the DWG made its content of the
        // table's groups and left the words out.
        [Fact]
        public void TheWordsOfABlockCellTheLibraryMade_AreInTheContentOfTheDwg()
        {
            DxfDatabase db = Read(DwgAnswerKey.Dwg("tablecells_AC1032"));
            var block = new DxfBlockTableRecord { Name = "TAGGED" };
            db.BlockTable.Add(block);
            var tag = new DxfAttributeDefinition(new GeoPoint3(0, 0, 0), "v", "TAG", "p", null);
            block.AppendEntity(tag);
            DxfTable table = db.ModelSpace.OfType<DxfTable>().First();
            table.SetBlockTableRecord(3, 1, block, true);
            table.SetBlockAttributeValue(3, 1, tag, "word");

            DxfDatabase read = Read(Written(db, "AC1032"));

            DxfTable back = read.ModelSpace.OfType<DxfTable>().First();
            DxfAttributeDefinition definition = read.BlockTable["TAGGED"].OfType<DxfAttributeDefinition>().Single();
            Assert.Equal("word", back.GetBlockAttributeValue(3, 1, definition));
            Assert.Equal(1, Count(read, "word"));
        }
    }
}
