using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// The true colour and the name of a colour of a book of a cell's own fill (63, 421, 431), words (64, 422, 432) and edges (65
    /// to 69, 423 to 427, 433 to 437), as AutoCAD 2021 writes them: each 358 and 368 on from the index. A DWG lost them, and a DXF
    /// of R2000 with them, or with one in the TABLECONTENT, was thrown away ("TABLECONTENT ... Premature end of object").
    /// </summary>
    public class DwgTableCellTrueColourTests
    {
        private const string Book = "RAL CLASSIC$RAL ";

        private static DxfColor Index(int index) => DxfColor.FromColorIndex(DxfColorMethod.ByAci, (short)index);

        // The tables of a drawing of AutoCAD with colours of their own in the first column's cells and in the last cell, each
        // with a true colour after its index, and every other one a name. The colours of the TABLECONTENT likewise.
        private static string Drawing()
        {
            DxfDatabase db = DxfDatabase.Open(new MemoryStream(DwgAnswerKey.Key("table_AC1032")));

            foreach (DxfTable table in db.ModelSpace.OfType<DxfTable>())
            {
                for (int r = 0; r < table.NumRows; r++)
                {
                    table.SetContentColor(r, 0, Index(31 + r));
                    table.SetBackgroundColor(r, 0, Index(41 + r));
                    table.SetGridColor(r, 0, DxfGridLineType.HorizontalBottom, Index(51 + r));
                }

                // Of the whole table, the lines of its title and of its data, which a DWG of R2010 keeps on its rows of data.
                if (table.NumRows > 2)
                {
                    table.SetGridColor(Index(57), DxfGridLineType.HorizontalInside, DxfRowType.DataRow);
                }

                table.SetGridColor(Index(58), DxfGridLineType.HorizontalInside, DxfRowType.TitleRow);
                table.SetContentColor(table.NumRows - 1, table.NumColumns - 1, Index(39));
                table.SetBackgroundColor(table.NumRows - 1, table.NumColumns - 1, Index(49));
            }

            string[] lines = Encoding.UTF8.GetString(Saved(db, "AC1032")).Replace("\r\n", "\n").Split('\n');
            var made = new StringBuilder();
            string type = null;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                int code = int.Parse(lines[i].Trim(), CultureInfo.InvariantCulture);
                string value = lines[i + 1].Trim();
                type = code == 0 ? value : type;
                bool cell = type == "ACAD_TABLE" && code >= 63 && code <= 69;
                bool content = type == "TABLECONTENT" && code == 62;

                if (
                    (!cell && !content)
                    || value == "257"
                    || (cell && !(int.Parse(value) > 30 && int.Parse(value) < 60))
                )
                {
                    made.Append(lines[i]).Append('\n').Append(lines[i + 1]).Append('\n');
                    continue;
                }

                int number = int.Parse(value, CultureInfo.InvariantCulture);
                int rgb = 0x0A1B00 + number * 0x020301;
                made.Append(lines[i]).Append('\n').Append(DxfColor.OfRgb(rgb, null).ColorIndex).Append('\n');
                made.Append(code + 358).Append('\n').Append(rgb).Append('\n');

                if (number % 2 != 0)
                {
                    made.Append(code + 368).Append('\n').Append(Book + number).Append('\n');
                }
            }

            return made.ToString();
        }

        private static byte[] Saved(DxfDatabase db, string version)
        {
            using (var stream = new MemoryStream())
            {
                if (version == null)
                {
                    db.Save(stream);
                }
                else
                {
                    db.Save(stream, version);
                }

                return stream.ToArray();
            }
        }

        // The colours each table's cells hold with a true colour: the table, the cell, the code of the index, the colour, the name.
        private static List<string> Cells(byte[] dxf)
        {
            var found = new List<string>();
            int table = 0;

            foreach (DwgAnswerKey.Record record in DwgAnswerKey.Parse(dxf).Where(r => r.Type == "ACAD_TABLE"))
            {
                int cell = -1;
                table++;

                for (int i = 0; i < record.Groups.Count; i++)
                {
                    int code = record.Groups[i].Key;
                    cell += code == 171 ? 1 : 0;

                    if (code >= 421 && code <= 427)
                    {
                        Assert.Equal(code - 358, record.Groups[i - 1].Key);
                        bool named = i + 1 < record.Groups.Count && record.Groups[i + 1].Key == code + 10;
                        found.Add(
                            table
                                + ":"
                                + cell
                                + " "
                                + record.Groups[i - 1].Key
                                + "="
                                + record.Groups[i - 1].Value.Trim()
                                + " "
                                + record.Groups[i].Value.Trim()
                                + (named ? " " + record.Groups[i + 1].Value.Trim() : string.Empty)
                        );
                    }
                }
            }

            return found;
        }

        private static int Later(byte[] dxf) =>
            DwgAnswerKey
                .Parse(dxf)
                .Where(r => r.Type == "ACAD_TABLE" || r.Type == "TABLECONTENT")
                .Sum(r => r.Groups.Count(g => g.Key >= 420 && g.Key <= 437));

        [Fact]
        public void ADxfOfR2000_HasNoTrueColourInItsTables()
        {
            string text = Drawing();
            Assert.True(Later(Encoding.UTF8.GetBytes(text)) > 40);

            Assert.Equal(0, Later(Saved(DxfDatabase.Parse(text), "AC1015")));

            // Of a DWG of R2000 or later, which keeps them, saved as it stands or as R2000.
            foreach (string version in new[] { "AC1015", "AC1032" })
            {
                using (var stream = new MemoryStream(DwgWriter.ToDwg(text, version)))
                {
                    DxfDatabase read = DwgReader.Open(stream);
                    Assert.True(Later(Saved(read, "AC1032")) > 0, version);

                    Assert.Equal(0, Later(Saved(read, "AC1015")));

                    if (version == "AC1015")
                    {
                        Assert.Equal(0, Later(Saved(read, null)));
                    }
                }
            }
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void TheTrueColoursOfACell_AreWrittenToADwgAndReadBack(string version)
        {
            string text = Drawing();
            List<string> wanted = Cells(Encoding.UTF8.GetBytes(text));
            Assert.True(wanted.Count >= 15, string.Join("\n", wanted));

            List<string> back = Cells(DwgReader.ToDxf(DwgWriter.ToDwg(text, version)));

            // The line under a cell is written from R2010 as the top of the cell below it, as AutoCAD writes it.
            foreach (string one in wanted.Except(back))
            {
                Assert.Contains(" 66=", one, StringComparison.Ordinal);
                string colour = one.Substring(one.IndexOf('='));
                Assert.Contains(back, given => given.EndsWith(" 69" + colour, StringComparison.Ordinal));
            }

            // A line may be given on both cells beside it; no other cell has a colour more.
            Assert.DoesNotContain(back.Except(wanted), extra => extra.Contains(" 63=") || extra.Contains(" 64="));
        }

        [Fact]
        public void ADxfOfR2004OrLater_KeepsThemInEveryVersion()
        {
            string text = Drawing();
            List<string> wanted = Cells(Encoding.UTF8.GetBytes(text));

            foreach (string first in new[] { "AC1018", "AC1021", "AC1032" })
            {
                byte[] made = Saved(DxfDatabase.Parse(text), first);
                Assert.Empty(wanted.Except(Cells(made)));

                foreach (string then in new[] { "AC1018", "AC1024", "AC1032" })
                {
                    byte[] again = Saved(DxfDatabase.Open(new MemoryStream(made)), then);
                    Assert.Empty(wanted.Except(Cells(again)));

                    // Its cells are of the form of the version: 177 before R2007, 91 and a value from it on.
                    int old = DwgAnswerKey
                        .Parse(again)
                        .Where(r => r.Type == "ACAD_TABLE")
                        .Sum(r => r.Groups.Count(g => g.Key == 177));
                    Assert.Equal(then == "AC1018", old > 0);
                }
            }
        }

        [Fact]
        public void AnIndexSetOverATrueColour_OfTheTableOrACell_TakesItsPlace()
        {
            DxfDatabase db = DxfDatabase.Parse(Drawing());
            DxfTable table = db.ModelSpace.OfType<DxfTable>().First();
            DxfColor held = table.ContentColor(0, 0);
            Assert.Contains(Cells(Encoding.UTF8.GetBytes(db.ToText())), one => one.StartsWith("1:0 64="));

            // The index the true colour has beside it, too.
            table.SetContentColor(0, 0, Index(held.ColorIndex));
            Assert.Equal(Index(held.ColorIndex), table.ContentColor(0, 0));
            List<string> left = Cells(Encoding.UTF8.GetBytes(db.ToText()));
            Assert.DoesNotContain(left, one => one.StartsWith("1:0 64="));
            Assert.Contains(left, one => one.StartsWith("1:0 63="));

            // A line of the table's own likewise, the other kind of row keeping its own.
            Assert.Equal(2, left.Count(one => one.StartsWith("1:-1 65=")));
            table.SetGridColor(Index(5), DxfGridLineType.HorizontalInside, DxfRowType.DataRow);
            Assert.Equal(Index(5), table.GridColor(DxfGridLineType.HorizontalInside, DxfRowType.DataRow));
            left = Cells(Encoding.UTF8.GetBytes(db.ToText()));
            Assert.Single(left, one => one.StartsWith("1:-1 65="));

            // None of a cell's own left has none left behind.
            table.RemoveAllOverrides(0, 0);
            Assert.DoesNotContain(Cells(Encoding.UTF8.GetBytes(db.ToText())), one =>
                one.StartsWith("1:0 63=") || one.StartsWith("1:0 64=")
            );
        }

        [Theory]
        [InlineData("AC1018")]
        [InlineData("AC1032")]
        public void ACellOfTrueColour_IsReadAndSetAsAnyOther(string version)
        {
            DxfDatabase plain = DxfDatabase.Open(new MemoryStream(DwgAnswerKey.Key("table_AC1032")));
            DxfDatabase db = DxfDatabase.Open(new MemoryStream(Saved(DxfDatabase.Parse(Drawing()), version)));
            List<DxfTable> before = plain.ModelSpace.OfType<DxfTable>().ToList();
            List<DxfTable> tables = db.ModelSpace.OfType<DxfTable>().ToList();

            for (int i = 0; i < tables.Count; i++)
            {
                DxfTable table = tables[i];

                // The last cell, whose value stood after its colours, is whole.
                int row = table.NumRows - 1;
                int column = table.NumColumns - 1;
                Assert.Equal(before[i].TextString(row, column), table.TextString(row, column));

                table.SetContentColor(row, column, Index(1));
                table.SetBackgroundColor(row, column, Index(3));
                table.SetContentColor(0, 0, Index(2));
                Assert.Equal(Index(1), table.ContentColor(row, column));
                Assert.Equal(Index(3), table.BackgroundColor(row, column));
                Assert.Equal(before[i].TextString(row, column), table.TextString(row, column));
            }

            List<string> left = Cells(Encoding.UTF8.GetBytes(db.ToText()));

            // The colours set are of the index alone, those not set as they were.
            Assert.DoesNotContain(left, one =>
                one.Contains(" 64=1 ") || one.Contains(" 63=3 ") || one.Contains(" 64=2 ")
            );
            Assert.Contains(left, one => one.StartsWith("1:0 63=", StringComparison.Ordinal));
            Assert.DoesNotContain(left, one => one.StartsWith("1:0 64=", StringComparison.Ordinal));
        }
    }
}
