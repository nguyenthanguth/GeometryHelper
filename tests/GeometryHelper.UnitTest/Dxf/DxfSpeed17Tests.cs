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
        // Pins updated when the *Active VPORT group 72 (circle zoom) became 1000.
        // AC1018 pins updated when R2000/R2004 table append padded group 177 as DxfVersionConverter/AutoCAD does (audit14 #42).
        private static readonly string[] RunsBefore =
        {
            "AC1032 seed 1 text 9E430BB89D0D3B9F9F295FF1",
            "AC1032 seed 1 content B42693195124CF3DD7D72C2C",
            "AC1032 seed 1 blocks 06A9F5B24553A6CEF6072854",
            "AC1032 seed 2 text 293D718894AE279EAA425008",
            "AC1032 seed 2 content FB01E40A856CF316242C3FBD",
            "AC1032 seed 2 blocks E08C982CCD42B6E6C6AFC99F",
            "AC1032 seed 3 text 1CC40BC6197EED7ED7C74993",
            "AC1032 seed 3 content C9BBE482016409810DC4C137",
            "AC1032 seed 3 blocks 74193983DB0B211FF7500B19",
            "AC1032 seed 4 text C73E93DB452C04FEC8BCD922",
            "AC1032 seed 4 content 0A8F64C2B2C50B604C3E85C2",
            "AC1032 seed 4 blocks EA484032F8E8C490E1D6D5E3",
            "AC1027 seed 1 text 465430ED449A433E3E91817E",
            "AC1027 seed 1 content A4A469BAC7836DB53E62C9F7",
            "AC1027 seed 1 blocks 139C4A023BFDD0FD70D18D58",
            "AC1027 seed 2 text FE1B9E820721A70F642FBBF5",
            "AC1027 seed 2 content 03710371E6266ED5EA7B5BC2",
            "AC1027 seed 2 blocks 3E4A807BFBEC22DDADF957A5",
            "AC1027 seed 3 text B34AECA2E5795567E60DE0C9",
            "AC1027 seed 3 content 567937FFFE46628D848F2920",
            "AC1027 seed 3 blocks 7E9A6CDDA19E8A7A78F6E0EC",
            "AC1027 seed 4 text CA7F95C22E217ECE8A725A0F",
            "AC1027 seed 4 content A9AD55BC394C064D3B800464",
            "AC1027 seed 4 blocks 0EDB641FE4718F8C2E091DB5",
            "AC1021 seed 1 text 8B2E763C8AECB82968D61890",
            "AC1021 seed 1 content 22D9C85D6B5A574C868A30D6",
            "AC1021 seed 1 blocks 576AC97B24B33319A3AB6F42",
            "AC1021 seed 2 text 4F38BB1B4EE19932E7DC8F8D",
            "AC1021 seed 2 content 841408C8C13EC4CF65EDE7B6",
            "AC1021 seed 2 blocks E4FB81A572C03C427876668A",
            "AC1021 seed 3 text 2CCFDE15606CDBB6E09C8774",
            "AC1021 seed 3 content 105A36233DE889921C678E3A",
            "AC1021 seed 3 blocks 59A81B3F53BF60B7A9E40E20",
            "AC1021 seed 4 text D0D2A50A568D7FEF7D8C2C9E",
            "AC1021 seed 4 content 7C39B77720BA03DB84937284",
            "AC1021 seed 4 blocks 4B5F584228F4B442D42A9990",
            "AC1018 seed 1 text 451C4B457F13C0A19FD4AF04",
            "AC1018 seed 1 content 451C4B457F13C0A19FD4AF04",
            "AC1018 seed 1 blocks 47DB04E735A88E6FD2FE9554",
            "AC1018 seed 2 text 7CB383ED20544B3EE2C26294",
            "AC1018 seed 2 content 7CB383ED20544B3EE2C26294",
            "AC1018 seed 2 blocks 533AF10330BC183AAA0D9B41",
            "AC1018 seed 3 text 5DCE368BCA159D2193B7F962",
            "AC1018 seed 3 content 5DCE368BCA159D2193B7F962",
            "AC1018 seed 3 blocks 63E8DDC5C2D933ED46960EF5",
            "AC1018 seed 4 text 02D06DC452B99233440D1C17",
            "AC1018 seed 4 content 02D06DC452B99233440D1C17",
            "AC1018 seed 4 blocks EED194D463892B9DAC7D72C6",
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
