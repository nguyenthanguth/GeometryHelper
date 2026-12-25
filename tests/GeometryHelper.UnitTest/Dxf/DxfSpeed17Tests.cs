using System;
using System.Linq;
using System.Text.RegularExpressions;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The work of tables7: <c>MergeCells</c> and <c>UnmergeCells</c> written into the bytes of the cells they change and of the
    /// table's TABLECONTENT, where each rebuilt the whole record (192 merges of two cells in a table of 931 cells took 1.6 s and
    /// 1.8 GB, and 6 s and 6.8 GB with a TABLECONTENT, which AutoCAD writes). The speed is held by the bytes allocated, which do
    /// not vary with the machine as a time does; the bytes saved are held to what the library gave before.
    /// </summary>
    public class DxfSpeed17Tests
    {
        // The SHA-256 (24 hex) of the file each run of 120 edits saves, as the library gave it before the work of tables7.
        // Pins updated when the *Active VPORT group 72 (circle zoom) became 1000 and when adding a DxfTableStyle began listing TABLESTYLE in CLASSES.
        private static readonly string[] RunsBefore =
        {
            "AC1032 seed 1 text FCD8830B2F0DA71559D99F43",
            "AC1032 seed 1 content 26D3FAD9C5478916C7393EA9",
            "AC1032 seed 1 blocks BE154ED3FB1F25414DD5E5DF",
            "AC1032 seed 2 text 011169B7CD4B853C37025966",
            "AC1032 seed 2 content E9F40ED0E069B63E9238CF92",
            "AC1032 seed 2 blocks D6272EB4BA92F6224F22FF64",
            "AC1032 seed 3 text 1096452C58CB03D97F231C1E",
            "AC1032 seed 3 content 3836BFF9F1E4F67AB1613C65",
            "AC1032 seed 3 blocks EC3A1B542CE69C71DA20C24C",
            "AC1032 seed 4 text 35EC355B4E195F220752E612",
            "AC1032 seed 4 content 762CBC1131B2D8D0BB9F8994",
            "AC1032 seed 4 blocks CAEF018A3DBDDD2476ABA7CE",
            "AC1027 seed 1 text B3236CACD097D25C06C162E3",
            "AC1027 seed 1 content 21FA16313F6B0D68A3139C62",
            "AC1027 seed 1 blocks 4B237CB2962E1860D22B577D",
            "AC1027 seed 2 text F2273F1353130683F78D69D7",
            "AC1027 seed 2 content 473F66C509AEFF00624D6F65",
            "AC1027 seed 2 blocks D85AE3CC7C0FCDA18637E6EA",
            "AC1027 seed 3 text FC678E16921D22F483B63E01",
            "AC1027 seed 3 content 30FEE29B8D08FE6192CF44D8",
            "AC1027 seed 3 blocks 3F11F6738B3E9117DD45435D",
            "AC1027 seed 4 text 2B590821F9AB419BAAD991FB",
            "AC1027 seed 4 content A116AE71001BB74CF4315BBA",
            "AC1027 seed 4 blocks EB00C3DAC6296DF54B423A7D",
            "AC1021 seed 1 text FEFE12A29E55789673F2F46C",
            "AC1021 seed 1 content FB81B9EC129FE3FF4F17CFAD",
            "AC1021 seed 1 blocks 4282AFE37FE56F3699AF4A4B",
            "AC1021 seed 2 text DF548C5A736E654C9709D908",
            "AC1021 seed 2 content 6C33A2F7E533217F122F2FFB",
            "AC1021 seed 2 blocks ABC1AC23C08AD522200F2E64",
            "AC1021 seed 3 text 54575AC03D9E77603EAB7FCE",
            "AC1021 seed 3 content 5B81625CA556EBECBCAA1FBE",
            "AC1021 seed 3 blocks E8F06BB5C438A4195EE88C02",
            "AC1021 seed 4 text 1898FC933BD1CA99DD551471",
            "AC1021 seed 4 content 90B183E42EBADADEEFD4CE1B",
            "AC1021 seed 4 blocks 61D60247D9ACA814B36A2FCF",
            "AC1018 seed 1 text 409DD09B3D1F32E12F863BF5",
            "AC1018 seed 1 content 409DD09B3D1F32E12F863BF5",
            "AC1018 seed 1 blocks 1FDAD671895682862E48F1E6",
            "AC1018 seed 2 text 014F051306F4FECFA6BBB74F",
            "AC1018 seed 2 content 014F051306F4FECFA6BBB74F",
            "AC1018 seed 2 blocks 7FA46048FF64E0E3A00786B0",
            "AC1018 seed 3 text 96F71C4384240BB620AF05AF",
            "AC1018 seed 3 content 96F71C4384240BB620AF05AF",
            "AC1018 seed 3 blocks 27E703F824218154AA7B0D29",
            "AC1018 seed 4 text C80E15B1EDE772C69E75BEF2",
            "AC1018 seed 4 content C80E15B1EDE772C69E75BEF2",
            "AC1018 seed 4 blocks 28B66370141ACB1B2A3A4EA2",
        };

        [Fact]
        public void RunsOfEdits_WithMergesAmongTheSettersAndTheStructure_SaveToTheBytesTheyDidBefore()
        {
            Assert.Equal(RunsBefore, DxfSpeed17Scenarios.Runs());
        }

        [Theory]
        [InlineData("AC1032", 3, false, false)]
        [InlineData("AC1032", 11, true, false)]
        [InlineData("AC1032", 24, false, true)]
        [InlineData("AC1032", 37, true, false)]
        [InlineData("AC1027", 6, true, false)]
        [InlineData("AC1027", 19, false, false)]
        [InlineData("AC1021", 8, true, false)]
        [InlineData("AC1021", 29, false, true)]
        [InlineData("AC1018", 12, false, false)]
        [InlineData("AC1018", 33, false, true)]
        public void RunsOfEdits_WithMergesAmongTheSettersAndTheStructure_MakeTheTextOfTheSameEditsOnARecordReadAnewEachTime(
            string version,
            int seed,
            bool content,
            bool blocks
        )
        {
            Assert.Equal(
                DxfSpeed17Scenarios.Run(version, seed, 60, true, 8, 6, content, blocks),
                DxfSpeed17Scenarios.Run(version, seed, 60, false, 8, 6, content, blocks)
            );
        }

        private const int Rows = 49;
        private const int Columns = 19;

        /// <summary>Merges the two cells at the left of each of four places of every row but the first of the table, 192 merges.</summary>
        private static void MergeEachRow(DxfTable table)
        {
            for (int r = 1; r < Rows; r++)
            {
                for (int c = 0; c + 1 < Columns; c += 5)
                {
                    table.MergeCells(new DxfCellRange(r, c, r, c + 1));
                }
            }
        }

        private static void UnmergeEachRow(DxfTable table)
        {
            for (int r = 1; r < Rows; r++)
            {
                for (int c = 0; c + 1 < Columns; c += 5)
                {
                    table.UnmergeCells(new DxfCellRange(r, c, r, c + 1));
                }
            }
        }

        // The merges and unmerges are timed by the bytes they allocate; what they made is checked after them.
        private static void Measure(DxfDatabase db, long limit)
        {
            DxfTable table = db.ModelSpace.OfType<DxfTable>().Single();

            // The first edit of a table merges the rows AutoCAD merges on load and writes the record whole.
            table.SetTextHeight(0, 1, 2.0);
            long before = GC.GetAllocatedBytesForCurrentThread();
            MergeEachRow(table);
            long merged = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.True(table.IsMergedCell(30, 5, out DxfCellRange range));
            Assert.Equal(new DxfCellRange(30, 5, 30, 6), range);
            Assert.False(table.IsMergedCell(30, 7, out _));

            before = GC.GetAllocatedBytesForCurrentThread();
            UnmergeEachRow(table);
            long unmerged = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.False(table.IsMergedCell(30, 5, out _));
            Assert.True(merged < limit, "merges allocated " + merged);
            Assert.True(unmerged < limit, "unmerges allocated " + unmerged);
        }

        [Fact]
        public void TheMergeOfTwoCellsInEachRowOf931Cells_AllocatesLessThan150Megabytes()
        {
            // 1.8 GB for these 192 merges, and as much for the unmerges (53 and 29 MB now).
            Measure(DxfSpeed17Scenarios.TextTable("AC1032", Rows, Columns, false), 150_000_000L);
        }

        [Fact]
        public void TheMergeOfTwoCellsInEachRowOf931CellsOfAFile_AllocatesLessThan600Megabytes()
        {
            // The table of a file holds its TABLECONTENT, which each merge read and wrote whole: 6.8 GB for these 192 merges,
            // and 7.0 GB for the unmerges (235 and 196 MB now, 130 MB of them the one reading of the TABLECONTENT).
            Measure(DxfSpeed17Scenarios.TextTable("AC1032", Rows, Columns, true), 600_000_000L);
        }

        [Fact]
        public void TheMergeOfTwoCellsInEachRowOf931CellsOfBlockAndTextCells_AllocatesLessThan150Megabytes()
        {
            Measure(DxfSpeed16Scenarios.WithBlockCells("AC1032", Rows, Columns), 150_000_000L);
        }

        /// <summary>
        /// The same edits made on a table in place and on a table read anew from its text before each one (which writes its
        /// record whole), the text of the drawing compared at the end and after each edit.
        /// </summary>
        private static void SameAsReadAnew(Func<DxfDatabase> make, params Action<DxfTable>[] edits)
        {
            DxfDatabase inPlace = make();
            DxfDatabase anew = make();
            DxfTable table = inPlace.ModelSpace.OfType<DxfTable>().Single();

            foreach (Action<DxfTable> edit in edits)
            {
                anew = DxfDatabase.Parse(anew.ToText());
                edit(anew.ModelSpace.OfType<DxfTable>().Single());
                edit(table);
                Assert.Equal(anew.ToText(), inPlace.ToText());
            }
        }

        [Fact]
        public void ABlockCellSetToText_BetweenMerges_LeavesTheNextMergeAsOnARecordReadAnew()
        {
            // A cell set to another kind changes what the kept blocks of merged cells stand on; the merges after it read them again.
            SameAsReadAnew(
                () => DxfSpeed16Scenarios.WithBlockCells("AC1032", 6, 5),
                t => t.SetTextString(1, 2, "x"),
                t => t.MergeCells(new DxfCellRange(1, 0, 1, 1)),
                t => t.SetCellType(2, 0, DxfTableCellType.TextCell),
                t => t.MergeCells(new DxfCellRange(2, 0, 3, 1)),
                t => t.SetTextString(2, 1, "y"),
                t => t.UnmergeCells(new DxfCellRange(1, 0, 1, 0)),
                t => t.MergeCells(new DxfCellRange(1, 0, 3, 2)),
                t => t.UnmergeCells(new DxfCellRange(2, 1, 2, 1)),
                t => t.MergeCells(new DxfCellRange(4, 3, 5, 4))
            );
        }

        [Fact]
        public void ACellMergedInAFileBySomeFlagNoBlockHolds_IsLeftAsAWholeWritingLeavesIt()
        {
            // A cell of 173 of 1 among no block: the first merge writes the record whole and sets it right, as it always did;
            // the merges after it are written in place and leave the table as one read anew would.
            Func<DxfDatabase> make = () =>
            {
                string text = DxfSpeed17Scenarios.TextTable("AC1032", 6, 4, false).ToText();
                int at = Regex.Match(text, @"\r?\n  0\r?\nACAD_TABLE\r?\n").Index;
                int cell = 0;
                string stray = Regex.Replace(
                    text.Substring(at),
                    @"(\r?\n173\r?\n)0(\r?\n)",
                    m => ++cell == 6 ? m.Groups[1].Value + "1" + m.Groups[2].Value : m.Value,
                    RegexOptions.None
                );
                return DxfDatabase.Parse(text.Substring(0, at) + stray);
            };

            DxfTable table = make().ModelSpace.OfType<DxfTable>().Single();
            Assert.False(table.IsMergedCell(1, 1, out _));

            SameAsReadAnew(
                make,
                t => t.SetTextString(2, 2, "x"),
                t => t.MergeCells(new DxfCellRange(2, 0, 2, 1)),
                t => t.MergeCells(new DxfCellRange(3, 0, 4, 1)),
                t => t.UnmergeCells(new DxfCellRange(2, 0, 2, 0)),
                t => t.MergeCells(new DxfCellRange(3, 2, 5, 3))
            );
        }

        [Fact]
        public void ATableContentWithAComment_IsWrittenWholeByAMerge_AsOnARecordReadAnew()
        {
            // A comment among the groups of the TABLECONTENT is not among the groups the file writes: the merges are written by
            // the whole writing, which leaves the record without it.
            Func<DxfDatabase> make = () =>
            {
                string text = DxfSpeed17Scenarios.TextTable("AC1032", 6, 4, true).ToText();
                int at = Regex.Match(text, @"\r?\n  0\r?\nTABLECONTENT\r?\n").Index;
                int row = text.IndexOf("301\nROW\n", at, StringComparison.Ordinal);
                Assert.True(row > 0);
                return DxfDatabase.Parse(text.Insert(row, "999\nnote\n"));
            };

            SameAsReadAnew(
                make,
                t => t.SetTextString(2, 2, "x"),
                t => t.MergeCells(new DxfCellRange(2, 0, 2, 1)),
                t => t.MergeCells(new DxfCellRange(3, 0, 4, 1)),
                t => t.UnmergeCells(new DxfCellRange(2, 0, 2, 0)),
                t => t.MergeCells(new DxfCellRange(3, 2, 5, 3))
            );
        }

        [Fact]
        public void ACellWithAFormulaMergedAway_LosesItsField_AsOnARecordReadAnew()
        {
            int Fields(DxfDatabase db) => Regex.Matches(db.ToText(), @"\r?\n  0\r?\nFIELD\r?\n").Count;

            DxfDatabase db = DxfSpeed17Scenarios.TextTable("AC1032", 6, 4, false);
            DxfTable table = db.ModelSpace.OfType<DxfTable>().Single();
            table.SetFormula(2, 1, 0, "=A1+B1");
            table.SetFormula(2, 2, 0, "=C2");
            table.MergeCells(new DxfCellRange(4, 0, 4, 1));
            int before = Fields(db);
            Assert.Equal(2, before);

            table.MergeCells(new DxfCellRange(2, 0, 2, 1));
            Assert.Equal(1, Fields(db));

            SameAsReadAnew(
                () =>
                {
                    DxfDatabase made = DxfSpeed17Scenarios.TextTable("AC1032", 6, 4, true);
                    DxfTable t = made.ModelSpace.OfType<DxfTable>().Single();
                    t.SetFormula(2, 1, 0, "=A1+B1");
                    t.SetFormula(2, 2, 0, "=C2");
                    return DxfDatabase.Parse(made.ToText());
                },
                t => t.MergeCells(new DxfCellRange(4, 0, 4, 1)),
                t => t.MergeCells(new DxfCellRange(2, 0, 2, 1)),
                t => t.UnmergeCells(new DxfCellRange(2, 0, 2, 1))
            );
        }
    }
}
