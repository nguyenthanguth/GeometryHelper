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
            "AC1032 seed 1 text 9C7439C94D837C9C7E223BA6",
            "AC1032 seed 1 content 3DB4E65B8F078648BCE27F6D",
            "AC1032 seed 1 blocks 865F27A51B7CBE9EC8B781EA",
            "AC1032 seed 2 text 3CF0065A971A35723EC5F75A",
            "AC1032 seed 2 content C66E9DA9C55360ABE02FAFF0",
            "AC1032 seed 2 blocks 081D5A64C8327A52DCD1DF11",
            "AC1032 seed 3 text 3283B38B7D0B8419984D0A5F",
            "AC1032 seed 3 content A10438645582950459B8C1AD",
            "AC1032 seed 3 blocks 20A321ECA930D0786A4DBBEB",
            "AC1032 seed 4 text CD95CCC9D079514562B04D40",
            "AC1032 seed 4 content 4AC0E05165B54B7DC015D858",
            "AC1032 seed 4 blocks C0C30493DFD521861D90AA15",
            "AC1027 seed 1 text FD6FC19BF616D4840BBD6567",
            "AC1027 seed 1 content B5145BDC1DE7E50D0E204D7E",
            "AC1027 seed 1 blocks 6F35A6B0AE8F39A5A2DEB260",
            "AC1027 seed 2 text 6FC4A8CF8B7FEEA5EE11EB12",
            "AC1027 seed 2 content 6B1390FA832E638638A095AA",
            "AC1027 seed 2 blocks A201935C47586FC76423A687",
            "AC1027 seed 3 text 0B7F236B920DF1C31AE925BF",
            "AC1027 seed 3 content A752F381D87ED41762E0EDA5",
            "AC1027 seed 3 blocks E1BBD850822224C3FB678ABF",
            "AC1027 seed 4 text DFFD7F269E9FB86A3365FA12",
            "AC1027 seed 4 content F65AF9C3E025F8A49FF072F7",
            "AC1027 seed 4 blocks E7539236ACDE0BEA2F54E686",
            "AC1021 seed 1 text 0AF1A46D89362C49957850FA",
            "AC1021 seed 1 content F3F8DC99B8E51A4F273E8224",
            "AC1021 seed 1 blocks A58E85ECEEB5CFFE9BC2CA84",
            "AC1021 seed 2 text 573EF58B785E70DA74B6DCED",
            "AC1021 seed 2 content 0FDCA2BB9369727D4D619F44",
            "AC1021 seed 2 blocks 01392B0045FC139688250A74",
            "AC1021 seed 3 text D82CAD8B00547936EB52F692",
            "AC1021 seed 3 content 222B5862D3F8F229C0117F5E",
            "AC1021 seed 3 blocks 9566C040D8C2BD544DD89637",
            "AC1021 seed 4 text 616B4E49F73C59A7ED1C0902",
            "AC1021 seed 4 content 412CE39C36A77EF1E0011F8E",
            "AC1021 seed 4 blocks 8DB33C2C1402D2B55D8ADD1D",
            "AC1018 seed 1 text D288D430DB7CA7F42A6C2DEE",
            "AC1018 seed 1 content D288D430DB7CA7F42A6C2DEE",
            "AC1018 seed 1 blocks 89E2377F46F51FA929962235",
            "AC1018 seed 2 text B35AD64EFA16E581157B8469",
            "AC1018 seed 2 content B35AD64EFA16E581157B8469",
            "AC1018 seed 2 blocks DE2DD1904CD615E3D38CA930",
            "AC1018 seed 3 text 31B7DBB194AE16300BCA9331",
            "AC1018 seed 3 content 31B7DBB194AE16300BCA9331",
            "AC1018 seed 3 blocks B485DA781B60FF6D4E32F168",
            "AC1018 seed 4 text D854309BD84A7504C58B1AB7",
            "AC1018 seed 4 content D854309BD84A7504C58B1AB7",
            "AC1018 seed 4 blocks 39C0FEFE9747434BA450891A",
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
