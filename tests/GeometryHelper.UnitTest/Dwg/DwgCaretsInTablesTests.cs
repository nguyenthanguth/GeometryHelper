using System.IO;
using System.Linq;
using System.Text;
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

        [Theory]
        [InlineData("AC1024", "^b")]
        [InlineData("AC1032", "^b")]
        [InlineData("AC1024", "\tb")]
        [InlineData("AC1032", "\tb")]
        [InlineData("AC1032", "^^b")]
        public void ACellOfOver250LettersCutAtACaret_ComesBackFromDwgUnchanged(string version, string tail)
        {
            // 249 letters and then the caret or the tab: the 250th letter of the first piece would be the caret of ^ or ^I, cut
            // from the character it goes with.
            string words = new string('a', 249) + tail + new string('z', 20);
            var db = new DxfDatabase("AC1032");
            var table = new DxfTable(GeoPoint3.Origin, 2, 2, 10.0, 30.0);
            table.SetTextString(1, 0, words);
            db.ModelSpace.AppendEntity(table);

            var stream = new MemoryStream();
            DwgWriter.Write(db, stream, version);
            stream.Position = 0;
            DxfTable back = DwgReader.Open(stream).ModelSpace.OfType<DxfTable>().Single();

            Assert.Equal(words, back.TextString(1, 0));
        }

        [Fact]
        public void ATextStyleNamedWithACaret_StaysTheStyleOfTheCellThatNamesIt()
        {
            var db = new DxfDatabase("AC1032");
            DxfTextStyleTableRecord style = new DxfTextStyleTableRecord { Name = "A^B", FileName = "arial.ttf" };
            db.TextStyleTable.Add(style);
            var table = new DxfTable(GeoPoint3.Origin, 2, 2, 10.0, 30.0);
            db.ModelSpace.AppendEntity(table);
            table.SetTextString(1, 0, "x");
            table.SetTextStyle(1, 0, style);

            foreach (string version in new[] { "AC1018", "AC1021", "AC1024", "AC1032" })
            {
                var stream = new MemoryStream();
                DwgWriter.Write(db, stream, version);
                stream.Position = 0;
                DxfTable back = DwgReader.Open(stream).ModelSpace.OfType<DxfTable>().Single();

                // The style is found, not Standard, which a name lost on the way would leave the cell.
                Assert.StartsWith("A^", back.TextStyle(1, 0).Name);
            }
        }

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void ACellWhosePiecesAreCutBetweenACaretAndItsCharacter_ComesBackFromDwgUnchanged(string version)
        {
            // AutoCAD cuts its pieces of 250 letters where it likes: here the caret of ^ ends the first piece, as the library's
            // own pieces never do.
            string words = new string('a', 249) + "^b" + new string('z', 20);
            var db = new DxfDatabase("AC1032");
            var table = new DxfTable(GeoPoint3.Origin, 2, 2, 10.0, 30.0);
            table.SetTextString(1, 0, words);
            db.ModelSpace.AppendEntity(table);
            var saved = new MemoryStream();
            db.Save(saved);
            string text = Encoding.UTF8.GetString(saved.ToArray());
            string first = new string('a', 249);
            string[] lines = text.Replace("\r", string.Empty).Split('\n');

            for (int i = 0; i + 3 < lines.Length; i += 2)
            {
                if (lines[i + 1] == first && lines[i + 3].StartsWith("^ b", System.StringComparison.Ordinal))
                {
                    lines[i + 1] += "^";
                    lines[i + 3] = lines[i + 3].Substring(1);
                }
            }

            DxfDatabase cut = DxfDatabase.Parse(string.Join("\n", lines));
            Assert.Equal(words, cut.ModelSpace.OfType<DxfTable>().Single().TextString(1, 0));

            var stream = new MemoryStream();
            DwgWriter.Write(cut, stream, version);
            stream.Position = 0;
            DxfTable back = DwgReader.Open(stream).ModelSpace.OfType<DxfTable>().Single();

            Assert.Equal(words, back.TextString(1, 0));
        }
    }
}
