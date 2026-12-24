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
            "AC1032 seed 1 text 3ED4A87103D7D6297F75C730",
            "AC1032 seed 1 content 74B532958A76AAD52547D326",
            "AC1032 seed 1 blocks 7ECC75096AA9C040AA464B7D",
            "AC1032 seed 2 text 1856A62B4463DD3F46240D21",
            "AC1032 seed 2 content 0511968E2905AFFA8D0D2BFD",
            "AC1032 seed 2 blocks 9F1D24C3B91125D3D85A7218",
            "AC1032 seed 3 text 918D51D54720EAC6B9F1A1D4",
            "AC1032 seed 3 content 005EEAAA7FD6E446F6A5E1F0",
            "AC1032 seed 3 blocks 1F4AC3F977ECE84A5167F82F",
            "AC1032 seed 4 text D919B94768269442E7BC4450",
            "AC1032 seed 4 content A253754B41D05A7FEF8D8FA3",
            "AC1032 seed 4 blocks 323169196315B4E3DF756232",
            "AC1027 seed 1 text 21646089DD578EE55658A655",
            "AC1027 seed 1 content A99DDC0FED876538BB979453",
            "AC1027 seed 1 blocks 4645D17320C53BC58F04721A",
            "AC1027 seed 2 text 753790CC624FD58DD686BB11",
            "AC1027 seed 2 content 1DB46D39800B8770243DC4CA",
            "AC1027 seed 2 blocks 809AD46574B7893E7B9EB197",
            "AC1027 seed 3 text C6108C8E3169847C2B60D9B5",
            "AC1027 seed 3 content AE70B22D082C60D59E58C783",
            "AC1027 seed 3 blocks 51E492D34994254B31A4A6A3",
            "AC1027 seed 4 text 24AE95F7098CC4953C7C5C50",
            "AC1027 seed 4 content 85C1E194FD6946F8A732334C",
            "AC1027 seed 4 blocks C4633870D32BCCB3C758A39F",
            "AC1021 seed 1 text D266DBF751879A0FCBEE1AAF",
            "AC1021 seed 1 content DF2BD692E0852E7B20F1349A",
            "AC1021 seed 1 blocks 3E9517621A2385B7B052BB12",
            "AC1021 seed 2 text A8AAA8B59D530451BDF2ED37",
            "AC1021 seed 2 content F80F9727158153679F586C27",
            "AC1021 seed 2 blocks 4A1E654D61ACFAF03CEC3B17",
            "AC1021 seed 3 text A22571892ABC3D230020E1A0",
            "AC1021 seed 3 content 2A9BA6814DF0F4212D532E71",
            "AC1021 seed 3 blocks 4A88C4C46E79530FA7A775E4",
            "AC1021 seed 4 text 3B0CE5A2BA577731DF3E95CB",
            "AC1021 seed 4 content 1C681C6D78584FD336926B91",
            "AC1021 seed 4 blocks 5B9A03C8F2F486152820CB3D",
            "AC1018 seed 1 text D8217F676720F878B120E33C",
            "AC1018 seed 1 content D8217F676720F878B120E33C",
            "AC1018 seed 1 blocks 75637BF25FB56CC6BCF98843",
            "AC1018 seed 2 text A30B7D6B0B79D5913205C52B",
            "AC1018 seed 2 content A30B7D6B0B79D5913205C52B",
            "AC1018 seed 2 blocks 87A5BE225F00C8A7DA5BC233",
            "AC1018 seed 3 text A37BE76825C71882F70C472A",
            "AC1018 seed 3 content A37BE76825C71882F70C472A",
            "AC1018 seed 3 blocks 9A8FDBD899501008796593F7",
            "AC1018 seed 4 text 9249722B553E6ADFF857AB8E",
            "AC1018 seed 4 content 9249722B553E6ADFF857AB8E",
            "AC1018 seed 4 blocks F4F13D3954B6011C2F4721E2",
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
