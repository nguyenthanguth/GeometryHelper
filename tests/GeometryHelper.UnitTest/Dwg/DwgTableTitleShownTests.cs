using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// The title a table of a DWG of AutoCAD 2000 to 2007 shows over a table style that leaves titles out, kept through a DWG.
    /// </summary>
    /// <remarks>
    /// AutoCAD 2021 made titleshown of ten tables of 4 rows by 3 columns, half of them of a style that leaves the title and
    /// the header out, and saved them as R2007. Opening that DWG it shows the title of the tables 3, 4 and 6 (counted from
    /// nought), whose records say <c>280 0</c>; a DWG we wrote of it left their titles out.
    /// </remarks>
    public class DwgTableTitleShownTests
    {
        private static DxfDatabase Drawing() => DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg("titleshown_AC1021")));

        // The records of one type of a DXF text, each its pairs of code and value.
        private static List<List<(string Code, string Value)>> Records(string dxf, string type)
        {
            string[] lines = dxf.Replace("\r", string.Empty).Split('\n');
            var records = new List<List<(string, string)>>();
            List<(string, string)> current = null;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                string code = lines[i].Trim();

                if (code == "0")
                {
                    current = lines[i + 1].Trim() == type ? new List<(string, string)>() : null;

                    if (current != null)
                    {
                        records.Add(current);
                    }
                }
                else
                {
                    current?.Add((code, lines[i + 1].Trim()));
                }
            }

            return records;
        }

        // What each table says of its title and header itself: its 280 and 281 before its first row height (141).
        private static List<string> Own(DxfDatabase db) =>
            Records(db.ToText(), "ACAD_TABLE")
                .Select(table =>
                    string.Join(
                        " ",
                        table
                            .SkipWhile(g => g.Code != "93")
                            .TakeWhile(g => g.Code != "141")
                            .Where(g => g.Code == "280" || g.Code == "281")
                            .Select(g => g.Code + ":" + g.Value)
                    )
                )
                .ToList();

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        public void ATitleShownOverItsStyle_StaysShownThroughAnOlderDwg(string release)
        {
            DxfDatabase db = Drawing();

            DxfDatabase again = DwgReader.Open(new MemoryStream(DwgWriter.ToDwg(db, release, out _)));

            List<string> own = Own(again);
            Assert.Equal(10, own.Count);
            Assert.All(new[] { 3, 4, 6 }, i => Assert.Contains("280:0", own[i]));
        }

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void ATitleShownOverItsStyle_IsNotLeftOutInANewerDwg(string release)
        {
            DxfDatabase db = Drawing();

            DxfDatabase again = DwgReader.Open(new MemoryStream(DwgWriter.ToDwg(db, release, out _)));

            List<string> own = Own(again);
            Assert.All(new[] { 3, 4, 6 }, i => Assert.DoesNotContain("280:1", own[i]));
            // The title AutoCAD's DWG leaves out by the table's own word stays left out.
            Assert.Contains("280:1", own[2]);
        }

        private static List<DxfTable> Tables(DxfDatabase db) => db.ModelSpace.OfType<DxfTable>().ToList();

        [Fact]
        public void ATitleShownOverItsStyle_IsNotSaidToBeLeftOut()
        {
            List<DxfTable> tables = Tables(Drawing());

            Assert.All(new[] { 3, 4, 6 }, i =>
            {
                Assert.False(tables[i].IsTitleSuppressed);
                Assert.Equal(DxfRowType.TitleRow, tables[i].RowType(0));
            });
            Assert.True(tables[2].IsTitleSuppressed);
        }

        [Theory]
        [InlineData("AC1021")]
        [InlineData("AC1032")]
        public void ACopyOfATableThatShowsItsTitle_ShowsItToo(string release)
        {
            DxfDatabase db = Drawing();
            var copy = (DxfTable)Tables(db)[3].Clone();
            db.ModelSpace.AppendEntity(copy);

            Assert.False(copy.IsTitleSuppressed);
            DxfDatabase again = DwgReader.Open(new MemoryStream(DwgWriter.ToDwg(db, release, out _)));
            Assert.DoesNotContain("280:1", Own(again).Last());
            Assert.False(Tables(again).Last().IsTitleSuppressed);
        }

        [Fact]
        public void ACopyOfATableOfAnOlderDrawing_KeepsItsOwnWordOnItsTitle()
        {
            // The third table leaves its title out by its own 280 1, the fourth shows its by its own 280 0: a copy of either
            // lost the group, taken for the version of the table's record.
            DxfDatabase db = Drawing();

            foreach (int i in new[] { 2, 3 })
            {
                db.ModelSpace.AppendEntity((DxfTable)Tables(db)[i].Clone());
            }

            List<string> own = Own(db);
            Assert.Equal(own[2], own[10]);
            Assert.Equal(own[3], own[11]);
            Assert.True(Tables(db)[10].IsTitleSuppressed);
        }

        [Fact]
        public void ATableTakenToAnotherDrawing_ShowsItsTitleThere()
        {
            DxfDatabase db = Drawing();
            var to = new DxfDatabase("AC1021");

            db.WblockCloneObjects(new DxfEntity[] { Tables(db)[3] }, to.ModelSpace);

            Assert.False(Tables(to).Single().IsTitleSuppressed);
            DxfDatabase again = DwgReader.Open(new MemoryStream(DwgWriter.ToDwg(to, "AC1021", out _)));
            Assert.False(Tables(again).Single().IsTitleSuppressed);
        }
    }
}
