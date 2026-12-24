using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// A colour of a table style's row given with a true colour (420 to 427 after 62 to 69) and the name of a colour of a book
    /// (430 to 437): the DWG writer took the group after the index for the next one and wrote the rest of the style with its
    /// defaults, so that AutoCAD 2021 found the fill, the other rows' colours and the lines gone; and a DWG read gave the
    /// indices alone.
    /// </summary>
    public class DwgTableStyleTrueColourTests
    {
        private static bool IsColour(int code) =>
            (code >= 62 && code <= 69) || (code >= 420 && code <= 427) || (code >= 430 && code <= 437);

        // The text of a saved drawing with a table style "Col" whose every colour of a row has a true colour of its own, and in
        // the books' case a name too; its cell style map likewise, where every colour is 62, 420 and 430.
        private static (string Text, string Handle) Drawing(bool books)
        {
            var db = new DxfDatabase("AC1032");
            if (db.TableStyleDictionary == null)
            {
                db.NamedObjectsDictionary.SetAt("ACAD_TABLESTYLE", new DxfDBDictionary());
            }

            db.TableStyleDictionary.SetAt("Col", new DxfTableStyle());
            string handle = db.TableStyleDictionary.GetAt("Col").Handle;
            string text;

            using (var stream = new MemoryStream())
            {
                db.Save(stream);
                text = Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n");
            }

            List<DwgAnswerKey.Record> records = DwgAnswerKey.Parse(Encoding.UTF8.GetBytes(text));
            string map = Value(records, "DICTIONARY", "ACAD_ROUNDTRIP_2008_TABLESTYLE_CELLSTYLEMAP");
            Assert.NotNull(map);
            int rgb = 0x101010;
            text = Coloured(text, "TABLESTYLE", handle, code => code - 62, books, ref rgb);
            return (Coloured(text, "CELLSTYLEMAP", null, code => 0, books, ref rgb), handle);

            string Value(List<DwgAnswerKey.Record> all, string type, string entry) =>
                all.Where(r => r.Type == type && r.Groups.Any(g => g.Key == 3 && g.Value.Trim() == entry))
                    .Select(r => r.Groups.First(g => g.Key == 360).Value.Trim())
                    .FirstOrDefault();
        }

        // The colours of the records of a type (the one of a handle where given) with the true colour put after each.
        private static string Coloured(
            string text,
            string type,
            string handle,
            Func<int, int> offset,
            bool books,
            ref int rgb
        )
        {
            string[] lines = text.Split('\n');
            var made = new StringBuilder();
            bool inside = false;
            var held = new List<string>();

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                string code = lines[i].Trim();

                if (code == "0")
                {
                    inside = lines[i + 1].Trim() == type && (handle == null || Has(lines, i, "5", handle));
                }

                int number = int.Parse(code, System.Globalization.CultureInfo.InvariantCulture);
                bool colour = inside && number >= 62 && number <= 69;

                // Every row is filled, so that it holds its fill colour in the cell styles of R2010 too.
                string value = inside && number == 283 ? "1" : lines[i + 1];

                if (colour)
                {
                    rgb += 0x010203;

                    // With a true colour AutoCAD gives the nearest index of the palette.
                    value = DxfColor
                        .OfRgb(rgb, null)
                        .ColorIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);
                }

                made.Append(lines[i]).Append('\n').Append(value).Append('\n');

                if (colour)
                {
                    made.Append(420 + offset(number)).Append('\n').Append(rgb).Append('\n');

                    if (books)
                    {
                        made.Append(430 + offset(number)).Append('\n').Append("BOOK$" + rgb).Append('\n');
                    }
                }
            }

            return made.ToString();
        }

        private static bool Has(string[] lines, int record, string code, string value)
        {
            for (int i = record + 2; i + 1 < lines.Length && lines[i].Trim() != "0"; i += 2)
            {
                if (lines[i].Trim() == code)
                {
                    return lines[i + 1].Trim() == value;
                }
            }

            return false;
        }

        // The colour groups and the others of the style Col and of its cell style map, as one text each.
        private static (string Style, string Map) Read(byte[] dxf, string handle)
        {
            List<DwgAnswerKey.Record> records = DwgAnswerKey.Parse(dxf);
            DwgAnswerKey.Record style = records.Single(r =>
                r.Type == "TABLESTYLE" && r.Groups.Any(g => g.Key == 5 && g.Value.Trim() == handle)
            );

            // Only the map of the style Col has a true colour put into it.
            DwgAnswerKey.Record map = records.FirstOrDefault(r =>
                r.Type == "CELLSTYLEMAP" && r.Groups.Any(g => g.Key == 420)
            );
            return (Groups(style), map == null ? null : Groups(map));

            string Groups(DwgAnswerKey.Record record) =>
                string.Join(
                    " ",
                    record
                        .Groups.Where(g =>
                            IsColour(g.Key) || g.Key == 283 || g.Key == 274 || g.Key == 284 || g.Key == 140
                        )
                        .Select(g => g.Key + "=" + g.Value.Trim())
                );
        }

        // The true colours and names the styles and cell style maps of a DXF hold.
        private static int Later(byte[] dxf) =>
            DwgAnswerKey
                .Parse(dxf)
                .Where(r => r.Type == "TABLESTYLE" || r.Type == "CELLSTYLEMAP")
                .Sum(r => r.Groups.Count(g => g.Key >= 420 && g.Key <= 437));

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

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ADxfOfR2000_HasNoTrueColourInItsTableStyles(bool books)
        {
            (string text, string handle) = Drawing(books);
            DxfDatabase db = DxfDatabase.Parse(text);
            int held = Later(Encoding.UTF8.GetBytes(text));

            Assert.Equal(0, Later(Saved(db, "AC1015")));
            Assert.Equal(held, Later(Saved(db, "AC1018")));

            // A drawing of R2000 read from a DWG, which keeps the true colours, is saved as a DXF without them; the drawing
            // in the memory holds them still and writes them to a DWG.
            using (var stream = new MemoryStream(DwgWriter.ToDwg(text, "AC1015")))
            {
                DxfDatabase read = DwgReader.Open(stream);
                string before = read.ToText();

                Assert.Equal(0, Later(Saved(read, null)));
                Assert.Equal(before, read.ToText());
                Assert.True(Later(Encoding.UTF8.GetBytes(before)) > 0);
            }
        }

        [Theory]
        [InlineData("AC1015", false)]
        [InlineData("AC1018", false)]
        [InlineData("AC1021", false)]
        [InlineData("AC1024", false)]
        [InlineData("AC1032", false)]
        [InlineData("AC1015", true)]
        [InlineData("AC1021", true)]
        [InlineData("AC1032", true)]
        public void TheTrueColoursOfATableStyle_AreWrittenAndReadBack(string version, bool books)
        {
            (string text, string handle) = Drawing(books);
            (string style, string map) = Read(Encoding.UTF8.GetBytes(text), handle);
            Assert.Contains("420=", style, StringComparison.Ordinal);

            (string styleBack, string mapBack) = Read(DwgReader.ToDxf(DwgWriter.ToDwg(text, version)), handle);

            Assert.Equal(style, styleBack);

            // A DWG of R2010 and later keeps the cell styles of the three rows in the style itself, and no map of them.
            if (string.CompareOrdinal(version, "AC1024") < 0)
            {
                Assert.Equal(map, mapBack);
            }
        }
    }
}
