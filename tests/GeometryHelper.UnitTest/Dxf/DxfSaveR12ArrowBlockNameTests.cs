using System;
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
    /// The arrowhead a dimension style names in a drawing saved as R12 (AC1009): its block's name is cleaned for R12 (capitals, no
    /// spaces, 26 characters at most) and the DIMSTYLE has to name it the same way, or the arrowhead points at no block. AutoCAD
    /// 2021 writes the three names (5, 6, 7) of a style from the blocks it draws with, cleaned as the blocks are, and no group for
    /// the leader arrow (DIMLDRBLK): a style of <c>Arrow three</c>, <c>Arrow one with spaces and a very long name 1</c> and
    /// <c>Arrow {2}.x</c> has the names <c>ARROW_THREE</c>, <c>ARROW_ONE_WITH_SPACES_AND_</c> and <c>ARROW__2__X</c>.
    /// </summary>
    public class DxfSaveR12ArrowBlockNameTests
    {
        private const string LongName = "Arrow one with spaces and a very long name 1";

        private static DxfBlockTableRecord ArrowBlock(DxfDatabase database, string name)
        {
            var block = new DxfBlockTableRecord { Name = name, Origin = new GeoPoint3(0, 0, 0) };
            database.BlockTable.Add(block);
            block.AppendEntity(new DxfLine { StartPoint = new GeoPoint3(-1, 0, 0), EndPoint = new GeoPoint3(0, 0, 0) });
            return block;
        }

        private static string SaveR12(DxfDatabase database)
        {
            using (var stream = new MemoryStream())
            {
                database.Save(stream, "AC1009");
                return Encoding.GetEncoding(1252).GetString(stream.ToArray());
            }
        }

        /// <summary>The groups of the DIMSTYLE record named <paramref name="style"/> and the names of the blocks, of the text of a drawing saved as R12.</summary>
        private static void Read(
            string text,
            string style,
            out List<KeyValuePair<int, string>> groups,
            out List<string> blockNames
        )
        {
            string[] lines = text.Replace("\r", string.Empty).Split('\n');
            var records = new List<List<KeyValuePair<int, string>>>();
            blockNames = new List<string>();
            string section = null;
            string table = null;
            List<KeyValuePair<int, string>> record = null;
            bool inBlock = false;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                int code = int.Parse(lines[i].Trim());
                string value = lines[i + 1];

                if (code == 0)
                {
                    record = null;
                    inBlock = false;

                    if (value == "SECTION" || value == "TABLE")
                    {
                        if (value == "SECTION")
                        {
                            section = lines[i + 3];
                        }
                        else
                        {
                            table = lines[i + 3];
                        }

                        i += 2;
                    }
                    else if (value == "DIMSTYLE" && section == "TABLES" && table == "DIMSTYLE")
                    {
                        record = new List<KeyValuePair<int, string>>();
                        records.Add(record);
                    }
                    else if (value == "BLOCK" && section == "BLOCKS")
                    {
                        inBlock = true;
                    }

                    continue;
                }

                record?.Add(new KeyValuePair<int, string>(code, value));

                if (inBlock && code == 2)
                {
                    blockNames.Add(value);
                    inBlock = false;
                }
            }

            groups = records.Single(r => r.Any(g => g.Key == 2 && g.Value == style));
        }

        private static string Arrow(List<KeyValuePair<int, string>> groups, int code) =>
            groups.Where(g => g.Key == code).Select(g => g.Value).Single();

        private static DxfDatabase DrawingOfAStyleOfThreeArrows()
        {
            var database = new DxfDatabase("AC1032");
            DxfBlockTableRecord third = ArrowBlock(database, "Arrow three");
            DxfBlockTableRecord first = ArrowBlock(database, LongName);
            DxfBlockTableRecord second = ArrowBlock(database, "Arrow {2}.x");
            database.DimStyleTable.Add(
                new DxfDimStyleTableRecord
                {
                    Name = "MyDim",
                    Dimsah = true,
                    Dimblk = third,
                    Dimblk1 = first,
                    Dimblk2 = second,
                }
            );
            return database;
        }

        [Fact]
        public void AStyleOfArrowBlocksOfNamesR12DoesNotAllow_NamesThemAsTheBlocksAre()
        {
            Read(
                SaveR12(DrawingOfAStyleOfThreeArrows()),
                "MYDIM",
                out List<KeyValuePair<int, string>> groups,
                out List<string> blockNames
            );

            Assert.Equal("ARROW_THREE", Arrow(groups, 5));
            Assert.Equal("ARROW_ONE_WITH_SPACES_AND_", Arrow(groups, 6));
            Assert.Equal("ARROW__2__X", Arrow(groups, 7));
            Assert.Equal(3, groups.Count(g => g.Key >= 5 && g.Key <= 7));

            foreach (string name in new[] { "ARROW_THREE", "ARROW_ONE_WITH_SPACES_AND_", "ARROW__2__X" })
            {
                Assert.Contains(name, blockNames);
            }
        }

        [Fact]
        public void AStyleOfAFileThatNamesItsArrowsInGroups5To7_NamesThemAsTheBlocksAre()
        {
            var database = new DxfDatabase("AC1018");
            ArrowBlock(database, "Arrow three");
            ArrowBlock(database, LongName);
            ArrowBlock(database, "Arrow {2}.x");
            database.DimStyleTable.Add(new DxfDimStyleTableRecord { Name = "MyDim" });
            string text = database
                .ToText()
                .Replace("\n  2\nMyDim\n", "\n  2\nMyDim\n  5\nArrow three\n  6\n" + LongName + "\n  7\nArrow {2}.x\n");
            Assert.Contains("\n  5\nArrow three\n", text);

            Read(
                SaveR12(DxfDatabase.Parse(text)),
                "MYDIM",
                out List<KeyValuePair<int, string>> groups,
                out List<string> blockNames
            );

            Assert.Equal("ARROW_THREE", Arrow(groups, 5));
            Assert.Equal("ARROW_ONE_WITH_SPACES_AND_", Arrow(groups, 6));
            Assert.Equal("ARROW__2__X", Arrow(groups, 7));

            foreach (string name in new[] { "ARROW_THREE", "ARROW_ONE_WITH_SPACES_AND_", "ARROW__2__X" })
            {
                Assert.Contains(name, blockNames);
            }
        }

        [Fact]
        public void AStyleSavedAsR12AndReadAgain_DrawsWithTheBlocksOfTheCleanedNames()
        {
            DxfDatabase again = DxfDatabase.Parse(SaveR12(DrawingOfAStyleOfThreeArrows()));
            DxfDimStyleTableRecord style = again.DimStyleTable["MYDIM"];

            Assert.Equal("ARROW_THREE", style.Dimblk.Name);
            Assert.Equal("ARROW_ONE_WITH_SPACES_AND_", style.Dimblk1.Name);
            Assert.Equal("ARROW__2__X", style.Dimblk2.Name);
        }

        private static DxfDatabase DrawingOfADimensionOverridingThreeArrows()
        {
            var database = new DxfDatabase("AC1018");
            var dim = new DxfRotatedDimension(
                0.0,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                new GeoPoint3(50, 20, 0),
                string.Empty,
                null
            );
            var picture = new DxfBlockTableRecord { Name = "*D" };
            database.BlockTable.Add(picture);
            dim.DimBlock = picture;
            database.ModelSpace.AppendEntity(dim);
            dim.Dimsah = true;
            dim.Dimblk = ArrowBlock(database, "Arrow three");
            dim.Dimblk1 = ArrowBlock(database, LongName);
            dim.Dimblk2 = ArrowBlock(database, "Arrow {2}.x");
            return database;
        }

        /// <summary>The names the overrides of the DIMENSION of a drawing saved as R12 give the arrowheads: the 1000 after each 1070 of 5, 6 and 7.</summary>
        private static List<KeyValuePair<int, string>> OverrideNames(string text)
        {
            string[] lines = text.Replace("\r", string.Empty).Split('\n');
            var names = new List<KeyValuePair<int, string>>();
            bool inDimension = false;

            for (int i = 0; i + 3 < lines.Length; i += 2)
            {
                if (lines[i].Trim() == "0")
                {
                    inDimension = lines[i + 1] == "DIMENSION";
                }

                if (
                    inDimension
                    && lines[i].Trim() == "1070"
                    && int.TryParse(lines[i + 1].Trim(), out int variable)
                    && variable >= 5
                    && variable <= 7
                    && lines[i + 2].Trim() == "1000"
                )
                {
                    names.Add(new KeyValuePair<int, string>(variable, lines[i + 3]));
                }
            }

            return names;
        }

        [Fact]
        public void ADimensionOverridingItsArrowsByHandle_NamesThemAsTheBlocksAre()
        {
            List<KeyValuePair<int, string>> names = OverrideNames(SaveR12(DrawingOfADimensionOverridingThreeArrows()));

            Assert.Equal(
                new[] { "5=ARROW_THREE", "6=ARROW_ONE_WITH_SPACES_AND_", "7=ARROW__2__X" },
                names.Select(n => n.Key + "=" + n.Value).ToArray()
            );
        }

        [Fact]
        public void AnotherApplicationsDataLikeTheOverrides_IsKeptAsItIs()
        {
            DxfDatabase database = DrawingOfADimensionOverridingThreeArrows();
            DxfDimension dim = database.ModelSpace.OfType<DxfDimension>().Single();
            dim.XData = new[]
            {
                new DxfTypedValue(1001, "MYAPP"),
                new DxfTypedValue(1000, "DSTYLE"),
                new DxfTypedValue(1002, "{"),
                new DxfTypedValue(1070, "5"),
                new DxfTypedValue(1000, "my value"),
                new DxfTypedValue(1002, "}"),
            };

            string text = SaveR12(database).Replace("\r", string.Empty);

            Assert.Contains("\nMYAPP\n", text);
            Assert.Contains("\n1000\nmy value\n", text);
        }

        [Fact]
        public void ADimensionOverridingItsArrowsByName_NamesThemAsTheBlocksAre()
        {
            string[] lines = DrawingOfADimensionOverridingThreeArrows()
                .ToText()
                .Replace("\r", string.Empty)
                .Split('\n');
            var names = new Dictionary<string, string>
            {
                ["342"] = "Arrow three",
                ["343"] = LongName,
                ["344"] = "Arrow {2}.x",
            };
            var made = new List<string>();

            for (int i = 0; i < lines.Length; i++)
            {
                if (
                    i + 2 < lines.Length
                    && lines[i].Trim() == "1070"
                    && names.TryGetValue(lines[i + 1].Trim(), out string name)
                    && lines[i + 2].Trim() == "1005"
                )
                {
                    made.Add(lines[i]);
                    made.Add((int.Parse(lines[i + 1]) - 337).ToString());
                    made.Add("1000");
                    made.Add(name);
                    i += 3;
                    continue;
                }

                made.Add(lines[i]);
            }

            string text = string.Join("\n", made);
            Assert.Contains("\n1000\nArrow three\n", text);

            List<KeyValuePair<int, string>> result = OverrideNames(SaveR12(DxfDatabase.Parse(text)));

            Assert.Equal(
                new[] { "5=ARROW_THREE", "6=ARROW_ONE_WITH_SPACES_AND_", "7=ARROW__2__X" },
                result.Select(n => n.Key + "=" + n.Value).ToArray()
            );
        }
    }
}
