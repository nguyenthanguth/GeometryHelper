using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A setter of a table style that has a map of its cell styles changes the map too, which AutoCAD 2021 reads the looks of
    /// such a style from: what it changed there when its own setters were used on a style of margins per kind of row.
    /// </summary>
    public class DxfTableStyleMapSettersTests
    {
        /// <summary>A drawing of a style that has a map, as a style of a drawing read and saved has.</summary>
        private static DxfTableStyle Mapped(out DxfDatabase db)
        {
            db = new DxfDatabase("AC1032");
            db.SetHeader("$MEASUREMENT", new DxfTypedValue(70, "1"));
            db.NamedObjectsDictionary.SetAt("ACAD_TABLESTYLE", new DxfDBDictionary());
            var style = new DxfTableStyle();
            db.TableStyleDictionary.SetAt("Mine", style);
            db.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "Bold", FileName = "arialbd.ttf" });
            style.AddCellStyle("Notes", "Data");
            return style;
        }

        /// <summary>The groups of the cell style of a name in the map, "code:value" each, from its 300 to its name.</summary>
        private static List<string> Entry(DxfDatabase db, string name)
        {
            // A drawing read of a DWG writes its codes without the leading spaces.
            string[] lines = db.ToText().Replace("\r\n", "\n").Split('\n');
            var groups = new List<string>();
            bool map = false;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                string code = lines[i].Trim();
                map = code == "0" ? lines[i + 1] == "CELLSTYLEMAP" : map;

                if (map)
                {
                    groups.Add(code + ":" + lines[i + 1]);
                }
            }

            int to = groups.IndexOf("300:" + name);
            int from = groups.FindLastIndex(to, g => g == "300:CELLSTYLE");
            return groups.GetRange(from, to - from + 1);
        }

        private static string Margins(List<string> entry)
        {
            int at = entry.IndexOf("1:CELLMARGIN_BEGIN");
            return string.Join(" ", entry.GetRange(at + 1, 4).Select(g => g.Substring(3)));
        }

        [Fact]
        public void AMarginSet_IsTheTitlesTheHeadersAndTheDatas_AndNotAUsersCellStyles()
        {
            DxfTableStyle style = Mapped(out DxfDatabase db);
            string notes = Margins(Entry(db, "Notes"));

            style.HorizontalCellMargin = 5.0;
            style.VerticalCellMargin = 3.0;

            foreach (string name in new[] { "_TITLE", "_HEADER", "_DATA" })
            {
                Assert.Equal("3.0 5.0 3.0 5.0", Margins(Entry(db, name)));
            }

            Assert.Equal(notes, Margins(Entry(db, "Notes")));
        }

        [Fact]
        public void TheLooksOfAKindOfRowSet_AreSetInItsCellStyleAlone()
        {
            DxfTableStyle style = Mapped(out DxfDatabase db);
            List<string> header = Entry(db, "_HEADER");
            const DxfRowType Rows = DxfRowType.TitleRow | DxfRowType.DataRow;

            style.SetTextStyle("Bold", Rows);
            style.SetTextHeight(0.33, Rows);
            style.SetAlignment(DxfCellAlignment.BottomRight, Rows);
            style.SetColor(DxfColor.OfIndex(3), Rows);
            style.SetBackgroundColor(DxfColor.OfIndex(4), Rows);
            style.SetDataType(DxfDataType.Double, DxfUnitType.Distance, Rows);
            style.SetFormat("%lu2%pr2", Rows);

            string bold = db.TextStyleTable["Bold"].Handle;

            foreach (string name in new[] { "_TITLE", "_DATA" })
            {
                List<string> entry = Entry(db, name);
                Assert.Equal("62:4", entry[entry.IndexOf("300:CONTENTFORMAT") - 2]);
                int at = entry.IndexOf("1:CONTENTFORMAT_BEGIN");
                Assert.Equal(
                    new[]
                    {
                        "92:2",
                        "93:1",
                        "300:%lu2%pr2",
                        "40:0.0",
                        "140:1.0",
                        "94:9",
                        "62:3",
                        "340:" + bold,
                        "144:0.33",
                    },
                    entry.GetRange(at + 3, 9)
                );
            }

            Assert.Equal(header, Entry(db, "_HEADER"));

            style.SetBackgroundColorNone(true, DxfRowType.DataRow);
            List<string> data = Entry(db, "_DATA");
            Assert.Equal("62:257", data[data.IndexOf("300:CONTENTFORMAT") - 2]);
        }

        [Fact]
        public void ALineSet_IsSetWhereItIsListed_AndPutInByItsNumberWhereItIsNot()
        {
            DxfTableStyle style = Mapped(out DxfDatabase db);

            style.SetGridColor(DxfColor.OfIndex(5), DxfGridLineType.HorizontalTop, DxfRowType.TitleRow);
            style.SetGridLineWeight(DxfLineWeight.LineWeight050, DxfGridLineType.HorizontalTop, DxfRowType.TitleRow);
            style.SetGridVisibility(false, DxfGridLineType.VerticalLeft, DxfRowType.TitleRow);

            List<string> title = Entry(db, "_TITLE");
            int top = title.IndexOf("95:1");
            Assert.Equal(new[] { "62:5", "92:50", "340:0", "93:0" }, title.GetRange(top + 5, 4));
            int left = title.IndexOf("95:8");
            Assert.Equal("93:1", title[left + 8]);
            Assert.Equal(6, title.Count(g => g == "302:GRIDFORMAT"));
        }

        [Fact]
        public void ALineAMapDoesNotList_IsPutIn_AndCounted()
        {
            // AutoCAD 2021 writes a cell style only the lines that have looks: none for a style just made.
            DxfTableStyle style = Mapped(out DxfDatabase db);
            string text = db.ToText().Replace("\r\n", "\n");
            int from = text.IndexOf("\nCELLSTYLEMAP\n  5\n", StringComparison.Ordinal);
            int to = text.IndexOf("  0\n", from + 1, StringComparison.Ordinal);
            string map = text.Substring(from, to - from);
            var bare = new System.Text.RegularExpressions.Regex(
                " 94\n6\n( 95\n.*?GRIDFORMAT_END\n)+",
                System.Text.RegularExpressions.RegexOptions.Singleline
            );
            Assert.Matches(bare, map);
            db = DxfDatabase.Parse(text.Substring(0, from) + bare.Replace(map, " 94\n0\n") + text.Substring(to));
            style = (DxfTableStyle)db.TableStyleDictionary.GetAt("Mine");

            style.SetGridColor(
                DxfColor.OfIndex(5),
                DxfGridLineType.VerticalRight | DxfGridLineType.HorizontalTop,
                DxfRowType.HeaderRow
            );

            List<string> header = Entry(db, "_HEADER");
            Assert.Equal("94:2", header[header.IndexOf("309:CELLMARGIN_END") + 1]);
            Assert.Equal(new[] { "95:1", "95:32" }, header.Where(g => g.StartsWith("95:", StringComparison.Ordinal)));
            Assert.Equal("94:0", Entry(db, "_DATA")[Entry(db, "_DATA").IndexOf("309:CELLMARGIN_END") + 1]);
        }

        [Theory]
        [InlineData("AC1021")]
        [InlineData("AC1032")]
        public void AStyleReadFromADwg_HasItsMapChangedToo(string version)
        {
            Mapped(out DxfDatabase db);
            var stream = new MemoryStream();
            DwgWriter.Write(db, stream, version);
            db = DxfDatabase.Open(new MemoryStream(DwgReader.ToDxf(stream.ToArray())));
            var style = (DxfTableStyle)db.TableStyleDictionary.GetAt("Mine");

            style.HorizontalCellMargin = 5.0;
            style.SetTextHeight(0.33, DxfRowType.DataRow);

            List<string> data = Entry(db, "_DATA");
            Assert.StartsWith("1.5 5.0 1.5 5.0", Margins(data));
            Assert.Contains("144:0.33", data);
        }

        [Theory]
        [InlineData("AC1021", "dxf", false)]
        [InlineData("AC1021", "dwg", false)]
        [InlineData("AC1024", "dxf", false)]
        [InlineData("AC1024", "dwg", false)]
        [InlineData("AC1027", "dxf", true)]
        [InlineData("AC1032", "dxf", false)]
        [InlineData("AC1032", "dxf", true)]
        [InlineData("AC1032", "dwg", false)]
        public void MarginsSetOnAStyleOfADrawingOpenedAgain_AreTheWordsOfEveryKindOfRow(
            string version,
            string way,
            bool mapDiffers
        )
        {
            // A table 60 wide of a style of margins 3, saved and opened again: its words 54 wide. With the style's margins set
            // to 8 and the table drawn anew, they are 44 wide and 8 inside, also where the map held other margins than the
            // style's record before.
            var made = new DxfDatabase(version);
            made.SetHeader("$MEASUREMENT", new DxfTypedValue(70, "1"));
            made.NamedObjectsDictionary.SetAt("ACAD_TABLESTYLE", new DxfDBDictionary());
            var style = new DxfTableStyle { HorizontalCellMargin = 3.0, VerticalCellMargin = 3.0 };
            made.TableStyleDictionary.SetAt("Standard", style);
            style.SetAlignment(
                DxfCellAlignment.MiddleLeft,
                DxfRowType.TitleRow | DxfRowType.HeaderRow | DxfRowType.DataRow
            );
            var drawn = new DxfTable(GeometryHelper.Geometry.GeoPoint3.Origin, 3, 1, 20.0, 60.0);
            made.ModelSpace.AppendEntity(drawn);
            drawn.SetTextString(0, 0, "TITLE");
            drawn.SetTextString(1, 0, "HEAD");
            drawn.SetTextString(2, 0, "some words that wrap in the cell");
            drawn.RecomputeTableBlock();
            DxfDatabase db = Opened(made, way);

            if (mapDiffers)
            {
                string text = db.ToText().Replace("\r\n", "\n");
                int from = text.IndexOf("\nCELLSTYLEMAP\n", StringComparison.Ordinal);
                Assert.True(from > 0);
                string map = text.Substring(from).Replace("\n3.0\n", "\n1.5\n");
                Assert.NotEqual(text.Substring(from), map);
                db = DxfDatabase.Parse(text.Substring(0, from) + map);
                Words(db, 57.0, 1.5);
            }
            else
            {
                Words(db, 54.0, 3.0);
            }

            var read = (DxfTableStyle)db.ModelSpace.OfType<DxfTable>().Single().TableStyle;
            read.HorizontalCellMargin = 8.0;
            read.VerticalCellMargin = 8.0;

            Words(db, 44.0, 8.0);
            Words(Opened(db, way), 44.0, 8.0);
        }

        private static DxfDatabase Opened(DxfDatabase db, string way)
        {
            var stream = new MemoryStream();

            if (way == "dxf")
            {
                db.Save(stream);
                return DxfDatabase.Open(new MemoryStream(stream.ToArray()));
            }

            DwgWriter.Write(db, stream, db.Version);
            return DxfDatabase.Open(new MemoryStream(DwgReader.ToDxf(stream.ToArray())));
        }

        /// <summary>The words of the three rows as the table is drawn anew: their width and where they begin.</summary>
        private static void Words(DxfDatabase db, double width, double left)
        {
            DxfTable table = db.ModelSpace.OfType<DxfTable>().Single();

            table.RecomputeTableBlock();

            List<DxfMText> words = table.BlockTableRecord.OfType<DxfMText>().ToList();
            Assert.Equal(3, words.Count);
            Assert.All(words, one =>
            {
                Assert.Equal(width, one.Width, 9);
                Assert.Equal(left, one.Location.X, 9);
            });
        }
    }
}
