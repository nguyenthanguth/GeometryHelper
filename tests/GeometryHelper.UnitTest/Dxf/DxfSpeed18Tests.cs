using System;
using System.Linq;
using System.Text.RegularExpressions;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The work of tables8: the TABLECONTENT of a table written into the bytes of the cells and rows an edit changes (the rest
    /// copied as it stands) where each edit read and wrote its 100 000 groups, and the layout of a table kept after the record
    /// is written, where rows and columns put in and taken out parsed it again. The speed is held by the bytes allocated, which
    /// do not vary with the machine as a time does; the bytes saved are held to what the library gave before.
    /// </summary>
    public class DxfSpeed18Tests
    {
        // The SHA-256 (24 hex) of the file each run of 120 edits saves, as the library gave it before the work of tables8.
        // Pins updated when the *Active VPORT group 72 (circle zoom) became 1000 and when adding a DxfTableStyle began listing TABLESTYLE in CLASSES.
        private static readonly string[] RunsBefore =
        {
            "AC1032 seed 1 text plain AE41591C7148C17180B83CDB",
            "AC1032 seed 1 text content 775125C4B400D7C16E6D5112",
            "AC1032 seed 1 blocks plain ED6F670E118696789F899975",
            "AC1032 seed 1 blocks content FD46223608CCCBDFCA6B1840",
            "AC1032 seed 2 text plain 4C27846FEF8ECA6D49B49D9A",
            "AC1032 seed 2 text content 6CB7E3B1817F7760B74CC04B",
            "AC1032 seed 2 blocks plain 4A6AC5F4D0BFB3DEBA287138",
            "AC1032 seed 2 blocks content C7BF1A6EFAC692F0459BBF71",
            "AC1032 seed 3 text plain 55CBA1573E02DA6CB3509F93",
            "AC1032 seed 3 text content 039F089128356844503C8BBE",
            "AC1032 seed 3 blocks plain F8917EF7ACA2976D7D11ADC6",
            "AC1032 seed 3 blocks content 7C02706ACA1E99C3422EDE1B",
            "AC1032 seed 4 text plain 2FDA995DAF5EF9E49D654728",
            "AC1032 seed 4 text content BD9485603F9C856FE735CDCF",
            "AC1032 seed 4 blocks plain 27C7F564A5471B8AB6928C8E",
            "AC1032 seed 4 blocks content 67DEE947894480BEBDB990D4",
            "AC1027 seed 1 text plain AFB27770A5DA0A1D1464A119",
            "AC1027 seed 1 text content B59F7D2C897DE8D41BADB779",
            "AC1027 seed 1 blocks plain 0C4C106552D397EB8C6DAC80",
            "AC1027 seed 1 blocks content 24AFCD5B1BF2B986A1459829",
            "AC1027 seed 2 text plain 31A815845CFE4400D83C2F92",
            "AC1027 seed 2 text content 4EA8162CACD22B6ECF11856C",
            "AC1027 seed 2 blocks plain 35E5A84511F8DC1D3A87B8E6",
            "AC1027 seed 2 blocks content 73939F7E6BDD19CB7C841320",
            "AC1027 seed 3 text plain 12944C608DB65194D8B1954C",
            "AC1027 seed 3 text content B47E989E4F8C315C8B9BE1A7",
            "AC1027 seed 3 blocks plain BD2E6B3C98F4F022BB479E41",
            "AC1027 seed 3 blocks content 32428CB57D40ABEE6AFBA941",
            "AC1027 seed 4 text plain CFEA3D66207A696A91264F2C",
            "AC1027 seed 4 text content 28087B99D1C83A305401B90C",
            "AC1027 seed 4 blocks plain 894C320FD0F857F10183DCA9",
            "AC1027 seed 4 blocks content 83DA3A5E53CB8E4FEF085A9A",
            "AC1021 seed 1 text plain 1E7E934E2B4669AC2F79F31F",
            "AC1021 seed 1 text content D5296EFD0905EFD92A863964",
            "AC1021 seed 1 blocks plain B294AD763EE4E192A5B8C9EE",
            "AC1021 seed 1 blocks content 2A55119545A930BB82147CC4",
            "AC1021 seed 2 text plain 1D828F4A2A14D329196FB777",
            "AC1021 seed 2 text content 45BDD4B3D11C821E96B40918",
            "AC1021 seed 2 blocks plain F5C6CFF907A35DBF97135C4B",
            "AC1021 seed 2 blocks content 63A71A9B22880E4BD4390263",
            "AC1021 seed 3 text plain 24C51E13518D6FDBE4B62759",
            "AC1021 seed 3 text content 657CBE7724A7E467CF3B5955",
            "AC1021 seed 3 blocks plain D325F222393D9A71436E6789",
            "AC1021 seed 3 blocks content 44421C5EF87E2E5D88B1579A",
            "AC1021 seed 4 text plain BC4495DEFD5F1E210AB905EA",
            "AC1021 seed 4 text content 35DCD3A1E984907D2FE90FEA",
            "AC1021 seed 4 blocks plain 8AD603AC39E59706A433E175",
            "AC1021 seed 4 blocks content E55764082049DCEA0BC3D213",
            "AC1018 seed 1 text plain 2DC5DDE7C785FE17474C8E26",
            "AC1018 seed 1 text content 2DC5DDE7C785FE17474C8E26",
            "AC1018 seed 1 blocks plain 98D29D395DBC0CA7C1208E49",
            "AC1018 seed 1 blocks content 98D29D395DBC0CA7C1208E49",
            "AC1018 seed 2 text plain CEA600BCE999CF958C11AA73",
            "AC1018 seed 2 text content CEA600BCE999CF958C11AA73",
            "AC1018 seed 2 blocks plain 93E53AB1F5C0AA953EDA1AB9",
            "AC1018 seed 2 blocks content 93E53AB1F5C0AA953EDA1AB9",
            "AC1018 seed 3 text plain 21FFDFB3ED84C6FD620CF355",
            "AC1018 seed 3 text content 21FFDFB3ED84C6FD620CF355",
            "AC1018 seed 3 blocks plain 2AA419B89F862080AA42709C",
            "AC1018 seed 3 blocks content 2AA419B89F862080AA42709C",
            "AC1018 seed 4 text plain 2123BEE5326253BA98AD0B6F",
            "AC1018 seed 4 text content 2123BEE5326253BA98AD0B6F",
            "AC1018 seed 4 blocks plain D4B6F013986314C77BBC5D05",
            "AC1018 seed 4 blocks content D4B6F013986314C77BBC5D05",
        };

        // The same for each run of 60 edits of the table AutoCAD 2021 wrote linked to data.
        private static readonly string[] LinkedRunsBefore =
        {
            "R2018 rows 3 plain seed 1 67B09ED37C12321C81832651",
            "R2018 rows 3 plain seed 2 00F47B351541908EB268554F",
            "R2018 rows 3 plain seed 3 D9ED0DA13A4BD89DCB986FC0",
            "R2018 rows 3 plain seed 4 0D0731C6E8ADA1F90F792325",
            "R2018 rows 3 field seed 1 DB3036D3C8F7DBDA0E57CA53",
            "R2018 rows 3 field seed 2 00F47B351541908EB268554F",
            "R2018 rows 3 field seed 3 D9ED0DA13A4BD89DCB986FC0",
            "R2018 rows 3 field seed 4 0D0731C6E8ADA1F90F792325",
            "R2018 rows 6 plain seed 1 DA56B7E251BD6D72450809E5",
            "R2018 rows 6 plain seed 2 2ECD8E72A08DA90B1AFD14CE",
            "R2018 rows 6 plain seed 3 5C19F4D487E8E9A3DE92F918",
            "R2018 rows 6 plain seed 4 1A2CE67C0CEA6EEDB26CD314",
            "R2018 rows 6 field seed 1 E4C20DC00990F70304094D4B",
            "R2018 rows 6 field seed 2 2ECD8E72A08DA90B1AFD14CE",
            "R2018 rows 6 field seed 3 5C19F4D487E8E9A3DE92F918",
            "R2018 rows 6 field seed 4 1A2CE67C0CEA6EEDB26CD314",
            "R2007 rows 3 plain seed 1 C22BB8165EC81C620813E1CF",
            "R2007 rows 3 plain seed 2 FBC10A48437915105A4C403A",
            "R2007 rows 3 plain seed 3 A4CDAD0839E1DBBD2C1F8469",
            "R2007 rows 3 plain seed 4 E364DDAA1E8E4780AB902255",
            "R2007 rows 3 field seed 1 4A91F2CEB23FF1DAAE13E282",
            "R2007 rows 3 field seed 2 FBC10A48437915105A4C403A",
            "R2007 rows 3 field seed 3 A4CDAD0839E1DBBD2C1F8469",
            "R2007 rows 3 field seed 4 E364DDAA1E8E4780AB902255",
            "R2007 rows 6 plain seed 1 7287886D6A7CA6F2B0C773C3",
            "R2007 rows 6 plain seed 2 8EEAC62AE6FBBDF880381B34",
            "R2007 rows 6 plain seed 3 F0D0A1574F03D06073794CC2",
            "R2007 rows 6 plain seed 4 0AAC7692B09DF3F002C4BB02",
            "R2007 rows 6 field seed 1 F512A8D7F0FFFC0E19A23749",
            "R2007 rows 6 field seed 2 8EEAC62AE6FBBDF880381B34",
            "R2007 rows 6 field seed 3 F0D0A1574F03D06073794CC2",
            "R2007 rows 6 field seed 4 0AAC7692B09DF3F002C4BB02",
        };

        [Fact]
        public void RunsOfEdits_WithRowsColumnsMergesAndResets_SaveToTheBytesTheyDidBefore()
        {
            Assert.Equal(RunsBefore, DxfSpeed18Scenarios.Runs());
        }

        [Fact]
        public void RunsOfEditsOfATableAutoCadWroteLinked_SaveToTheBytesTheyDidBefore()
        {
            Assert.Equal(LinkedRunsBefore, DxfSpeed18Scenarios.LinkedRuns());
        }

        [Theory]
        [InlineData("AC1032", 3, false, false)]
        [InlineData("AC1032", 11, true, false)]
        [InlineData("AC1032", 24, false, true)]
        [InlineData("AC1032", 37, true, true)]
        [InlineData("AC1032", 41, true, false)]
        [InlineData("AC1027", 6, true, false)]
        [InlineData("AC1027", 19, true, true)]
        [InlineData("AC1021", 5, true, false)]
        [InlineData("AC1021", 29, false, true)]
        [InlineData("AC1021", 43, true, true)]
        [InlineData("AC1018", 12, false, false)]
        [InlineData("AC1018", 33, false, true)]
        public void RunsOfEdits_MakeTheTextOfTheSameEditsOnARecordReadAnewEachTime(
            string version,
            int seed,
            bool content,
            bool blocks
        )
        {
            Assert.Equal(
                DxfSpeed18Scenarios.Run(version, seed, 60, true, 8, 6, content, blocks, false),
                DxfSpeed18Scenarios.Run(version, seed, 60, false, 8, 6, content, blocks, false)
            );
        }

        [Theory]
        [InlineData(3, false, 5)]
        [InlineData(3, true, 9)]
        [InlineData(6, false, 14)]
        [InlineData(6, true, 17)]
        public void RunsOfEditsOfATableAutoCadWroteLinked_MakeTheTextOfTheSameEditsOnARecordReadAnewEachTime(
            int rows,
            bool formula,
            int seed
        )
        {
            Assert.Equal(
                DxfSpeed18Scenarios.RunLinked(DxfDimensionDrawings.R2018, rows, formula, seed, 40, true, false),
                DxfSpeed18Scenarios.RunLinked(DxfDimensionDrawings.R2018, rows, formula, seed, 40, false, false)
            );
        }

        private const int Rows = 49;
        private const int Columns = 19;

        private static DxfTable TableOf(DxfDatabase db) => db.ModelSpace.OfType<DxfTable>().Single();

        /// <summary>The bytes the edits given allocate on a table of 49 rows and 19 columns, the first edit of it (which writes the rows AutoCAD merges on load) made before.</summary>
        private static long Allocated(DxfDatabase db, Action<DxfTable> edits)
        {
            DxfTable table = TableOf(db);
            table.SetTextHeight(0, 1, 2.0);
            long before = GC.GetAllocatedBytesForCurrentThread();
            edits(table);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        [Fact]
        public void TheResetOfEveryBlockCellOf931CellsOfAFile_AllocatesLessThan1500Megabytes()
        {
            // Each reset took the block's content out of the TABLECONTENT, which read and wrote its 100 000 groups: 12.7 GB for
            // these 456 resets of a table of 49 rows by 19 columns (0.5 GB now, the bytes of the TABLECONTENT copied once each).
            DxfDatabase db = DxfSpeed18Scenarios.Table("AC1032", Rows, Columns, true, true);
            long allocated = Allocated(db, t =>
            {
                for (int r = 1; r < Rows; r++)
                {
                    for (int c = 0; c < Columns; c++)
                    {
                        if ((r + c) % 2 == 0)
                        {
                            t.ResetValue(r, c);
                        }
                    }
                }
            });

            Assert.True(allocated < 1_500_000_000L, "resets allocated " + allocated);
        }

        [Fact]
        public void TwentyRowsPutInAndTakenOutOf931CellsOfAFile_AllocateLessThan400Megabytes()
        {
            // The rows go into the TABLECONTENT and the record, each read and written whole: 1.8 GB for these 40 edits (0.3 GB
            // now).
            DxfDatabase db = DxfSpeed18Scenarios.Table("AC1032", Rows, Columns, true, false);
            long allocated = Allocated(db, t =>
            {
                for (int k = 0; k < 20; k++)
                {
                    t.InsertRows(5 + (k * 3) % 20, 8.0, 1);
                }

                for (int k = 0; k < 20; k++)
                {
                    t.DeleteRows(10 + k % 7, 1);
                }
            });

            Assert.Equal(Rows, TableOf(db).NumRows);
            Assert.True(allocated < 400_000_000L, "rows allocated " + allocated);
        }

        [Fact]
        public void EightColumnsPutInAndTakenOutOf931CellsOfAFile_AllocateLessThan250Megabytes()
        {
            // 0.68 GB for these 16 edits (0.13 GB now).
            DxfDatabase db = DxfSpeed18Scenarios.Table("AC1032", Rows, Columns, true, false);
            long allocated = Allocated(db, t =>
            {
                for (int k = 0; k < 8; k++)
                {
                    t.InsertColumns(2 + (k * 3) % 9, 30.0, 1);
                }

                for (int k = 0; k < 8; k++)
                {
                    t.DeleteColumns(3 + k % 4, 1);
                }
            });

            Assert.Equal(Columns, TableOf(db).NumColumns);
            Assert.True(allocated < 250_000_000L, "columns allocated " + allocated);
        }

        /// <summary>
        /// The same edits made on a table in place and on a table read anew from its text before each one, the text of the
        /// drawing compared after each edit.
        /// </summary>
        private static void SameAsReadAnew(Func<DxfDatabase> make, params Action<DxfTable>[] edits)
        {
            DxfDatabase inPlace = make();
            DxfDatabase anew = make();
            DxfTable table = TableOf(inPlace);

            foreach (Action<DxfTable> edit in edits)
            {
                anew = DxfDatabase.Parse(anew.ToText());
                edit(TableOf(anew));
                edit(table);
                Assert.Equal(anew.ToText(), inPlace.ToText());
            }
        }

        [Fact]
        public void ACellOfATableContentThatHoldsAFieldMergedAway_LosesItsField_AsOnARecordReadAnew()
        {
            // The linked cell (1, 0) of the table AutoCAD wrote holds a field in its TABLECONTENT and in the ACAD_TABLE; a merge
            // whose top left cell is (0, 0) empties it, the fields it owned let go from the list after the rows and erased.
            string drawing = DxfAutoCadChecksD16Tests.LinkedByAutoCad(DxfDimensionDrawings.R2018, 4, true);
            Func<DxfDatabase> make = () => DxfDatabase.Parse(drawing);
            int Fields(DxfDatabase db) => Regex.Matches(db.ToText(), @"\r?\n  0\r?\nFIELD\r?\n").Count;
            DxfDatabase made = make();
            Assert.Equal(2, Fields(made));

            TableOf(made).MergeCells(new DxfCellRange(0, 0, 1, 1));

            // The file the library gave before the work of tables8.
            Assert.Equal(0, Fields(made));
            Assert.Equal(
                "B381A2744848D21892E19496",
                DxfSpeed12Scenarios.Hash(System.Text.Encoding.UTF8.GetBytes(made.ToText()))
            );

            SameAsReadAnew(
                make,
                t => t.MergeCells(new DxfCellRange(0, 0, 1, 1)),
                t => t.DeleteRows(2, 1),
                t => t.InsertRows(2, 8.0, 1),
                t => t.UnmergeCells(new DxfCellRange(0, 0, 1, 1))
            );
        }

        [Fact]
        public void ATableContentWithAComment_IsWrittenWholeByRowsColumnsAndResets_AsOnARecordReadAnew()
        {
            // A comment among the groups of the TABLECONTENT is not among those the file writes: each edit writes the record
            // whole, which leaves it without the comment.
            Func<DxfDatabase> make = () =>
            {
                string text = DxfSpeed18Scenarios.Table("AC1032", 6, 4, true, true).ToText();
                int at = Regex.Match(text, @"\r?\n  0\r?\nTABLECONTENT\r?\n").Index;
                int row = text.IndexOf("301\nROW\n", at, StringComparison.Ordinal);
                Assert.True(row > 0);
                return DxfDatabase.Parse(text.Insert(row, "999\nnote\n"));
            };

            SameAsReadAnew(
                make,
                t => t.SetTextString(2, 1, "x"),
                t => t.ResetValue(2, 2),
                t => t.InsertRows(3, 8.0, 2),
                t => t.DeleteRows(2, 1),
                t => t.InsertColumns(2, 30.0, 1),
                t => t.MergeCells(new DxfCellRange(3, 0, 4, 1)),
                t => t.DeleteColumns(1, 1)
            );
        }

        [Fact]
        public void ABlockCellReset_BetweenEditsOfTheStructure_LeavesTheTableContentAsOneReadAnew()
        {
            SameAsReadAnew(
                () => DxfSpeed18Scenarios.Table("AC1032", 8, 6, true, true),
                t => t.ResetValue(2, 2),
                t => t.InsertRows(3, 8.0, 1),
                t => t.ResetValue(4, 3),
                t => t.MergeCells(new DxfCellRange(2, 1, 3, 2)),
                t => t.InsertColumnsAndInherit(2, 1, 1),
                t => t.ResetValue(5, 1),
                t => t.DeleteRows(3, 2),
                t => t.UnmergeCells(new DxfCellRange(2, 1, 2, 1)),
                t => t.InsertRowsAndInherit(4, 3, 2),
                t => t.DeleteColumns(2, 1)
            );
        }
    }
}
