using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A cell's text is held in a DXF as AutoCAD writes it, a caret as <c>^ </c> and a tab as <c>^I</c>. What a cell shows, and
    /// the checksum AutoCAD works out of its letters, are those of the characters, not of the caret form.
    /// </summary>
    public class DxfTableCaretsTests
    {
        private const string Words = "x^2 a\tb";

        private static DxfDatabase Drawing(string words)
        {
            var db = new DxfDatabase("AC1032");
            var table = new DxfTable(GeoPoint3.Origin, 3, 2, 10.0, 30.0);
            db.ModelSpace.AppendEntity(table);
            table.SetTextString(1, 0, words);
            table.SetTextString(2, 1, "m^^2");
            return db;
        }

        /// <summary>The checksums of the cells of the TABLECONTENT of a saved drawing, in the order of its cells.</summary>
        private static List<double> Checksums(DxfDatabase db)
        {
            var stream = new MemoryStream();
            db.Save(stream);
            string[] lines = Encoding.UTF8.GetString(stream.ToArray()).Replace("\r", string.Empty).Split('\n');
            var sums = new List<double>();
            bool marked = false;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                string code = lines[i].Trim();
                string value = lines[i + 1].Trim();

                if (value == "ACAD_ROUNDTRIP_2008_CELL_CHECKSUM")
                {
                    marked = true;
                }
                else if (marked && code == "140")
                {
                    sums.Add(double.Parse(value, System.Globalization.CultureInfo.InvariantCulture));
                    marked = false;
                }
            }

            return sums;
        }

        private static double SumOf(string words) => words.Select((c, k) => c * (double)(k + 1)).Sum();

        [Fact]
        public void TheTableBlockMTextOfACell_HoldsTheCellsCharacters()
        {
            DxfDatabase db = Drawing(Words);
            var table = db.ModelSpace.OfType<DxfTable>().Single();

            table.RecomputeTableBlock();

            string[] shown = table.BlockTableRecord.OfType<DxfMText>().Select(m => m.Text).ToArray();
            Assert.Contains(Words, shown);
            Assert.Contains("m^^2", shown);
        }

        [Fact]
        public void TheChecksumOfACell_IsThatOfItsCharacters_WhetherMadeInCodeOrAsAutoCadWritesIt()
        {
            DxfDatabase inCode = Drawing(Words);
            List<double> made = Checksums(inCode);

            Assert.Contains(SumOf(Words), made);
            Assert.Contains(SumOf("m^^2"), made);

            // The table as a file of AutoCAD holds it: the caret form in its groups, its TABLECONTENT with the checksums made.
            var saved = new MemoryStream();
            inCode.Save(saved);
            string text = Encoding.UTF8.GetString(saved.ToArray());
            Assert.Contains("x^ 2 a^Ib", text);

            DxfDatabase kept = DxfDatabase.Parse(text);
            Assert.Equal(made, Checksums(kept));
        }

        [Theory]
        [InlineData("^b")]
        [InlineData("\tb")]
        [InlineData("^^b")]
        public void ACellOfOver250Letters_IsNotCutBetweenACaretAndTheCharacterItGoesWith(string tail)
        {
            // 249 letters and then the caret or the tab: the 250th place of the first piece falls on the caret of ^ or ^I.
            string words = new string('a', 249) + tail + new string('z', 20);
            DxfDatabase db = Drawing(words);
            var saved = new MemoryStream();
            db.Save(saved);
            string[] lines = Encoding.UTF8.GetString(saved.ToArray()).Replace("\r", string.Empty).Split('\n');
            var pieces = new List<string>();

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                if (lines[i].Trim() == "303")
                {
                    pieces.Add(lines[i + 1]);
                }
            }

            Assert.NotEmpty(pieces);
            Assert.All(pieces, piece => Assert.False(piece.EndsWith("^", System.StringComparison.Ordinal), piece));
            Assert.Equal(words, db.ModelSpace.OfType<DxfTable>().Single().TextString(1, 0));
        }
    }
}
