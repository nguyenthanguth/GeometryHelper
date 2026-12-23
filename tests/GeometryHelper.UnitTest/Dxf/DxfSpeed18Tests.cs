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
            "AC1032 seed 1 text plain B5ED4168851DFB41DA742560",
            "AC1032 seed 1 text content 722E41D1B4BF14AA1262C1D5",
            "AC1032 seed 1 blocks plain 71100704A5D493BB30315B0C",
            "AC1032 seed 1 blocks content AE47E343090FB38CAD0D06BD",
            "AC1032 seed 2 text plain CB3C91E22576107570FEB7EC",
            "AC1032 seed 2 text content 4473CCC149CFBC81181BE8DF",
            "AC1032 seed 2 blocks plain C7B9AC3121DB977BD8281578",
            "AC1032 seed 2 blocks content 561F5AB821488A6ECBB7F669",
            "AC1032 seed 3 text plain 4F96F5CAA52A7C11EDC99037",
            "AC1032 seed 3 text content F9E79E11C3E947D1035329CF",
            "AC1032 seed 3 blocks plain 83CCB07FD97E2BA868CBF1EF",
            "AC1032 seed 3 blocks content B81D4F257B1E039D725F581C",
            "AC1032 seed 4 text plain 1059C2056AF02F11A6B5FC23",
            "AC1032 seed 4 text content 5E2D474A1071F0AAC5E1B146",
            "AC1032 seed 4 blocks plain E9862462F130EDF2A01D7CBE",
            "AC1032 seed 4 blocks content C6DDB4020231261D52EABB60",
            "AC1027 seed 1 text plain 646842CF8E730A5E28488EE7",
            "AC1027 seed 1 text content 01517690AE1D54EE2F883101",
            "AC1027 seed 1 blocks plain 9D5D7076F3B273828D9356B8",
            "AC1027 seed 1 blocks content AF104F09A62DCB0912ED4206",
            "AC1027 seed 2 text plain 9BBD98DC6B80C273C03659B7",
            "AC1027 seed 2 text content EB98C47AB0AD94F0D9E690CB",
            "AC1027 seed 2 blocks plain 188E78470B2639238C199872",
            "AC1027 seed 2 blocks content B0C0CAF7B85D10CB7FB90BF0",
            "AC1027 seed 3 text plain E690FC172C66B68852BBBF43",
            "AC1027 seed 3 text content 6143D4C662D6D90161776C6F",
            "AC1027 seed 3 blocks plain 90E986E111B9BDF179F9CB48",
            "AC1027 seed 3 blocks content 865503BFF9FB496054F3B92C",
            "AC1027 seed 4 text plain CB53737F836E14419B727DBC",
            "AC1027 seed 4 text content 20F1584ABC5CDB971C39169F",
            "AC1027 seed 4 blocks plain 40B5AD8E261DE10EAE70C6AE",
            "AC1027 seed 4 blocks content E7BF07EA488B85B450FE4670",
            "AC1021 seed 1 text plain 30EBC804D75AD4620C32550F",
            "AC1021 seed 1 text content BE6C8A4060839FD3373AE957",
            "AC1021 seed 1 blocks plain F8BB79BE2E4E7BC73E8F8635",
            "AC1021 seed 1 blocks content CB41772F03E19E98B474E986",
            "AC1021 seed 2 text plain 63E9326FE057C8EE074EEB93",
            "AC1021 seed 2 text content 793DE25CA6965B96AA1ABBAA",
            "AC1021 seed 2 blocks plain 3F8938052AFCA035DCF37C72",
            "AC1021 seed 2 blocks content 22F6F6862EA9D6968551A261",
            "AC1021 seed 3 text plain C24CB70E53FC0ADF13E3EE54",
            "AC1021 seed 3 text content C62C78EEB251E68ACF26E7AD",
            "AC1021 seed 3 blocks plain 35BBE28CAFF50E32843AC5C4",
            "AC1021 seed 3 blocks content F36717DD61AC771152098BE4",
            "AC1021 seed 4 text plain 405838B3D42DE0C1C0007FBA",
            "AC1021 seed 4 text content BCD0AC3CC25A94C0CA3A6666",
            "AC1021 seed 4 blocks plain 52559922042E5DAFC3CAF68E",
            "AC1021 seed 4 blocks content 84ACD7EAA3F6FF501AF3BBD2",
            "AC1018 seed 1 text plain 1806AD6FF79AFA2F9194BEEB",
            "AC1018 seed 1 text content 1806AD6FF79AFA2F9194BEEB",
            "AC1018 seed 1 blocks plain 76DE740F028921073177ABC9",
            "AC1018 seed 1 blocks content 76DE740F028921073177ABC9",
            "AC1018 seed 2 text plain 25309B936ACC481A34936CF6",
            "AC1018 seed 2 text content 25309B936ACC481A34936CF6",
            "AC1018 seed 2 blocks plain 2876F7A1352E25A58B1B2201",
            "AC1018 seed 2 blocks content 2876F7A1352E25A58B1B2201",
            "AC1018 seed 3 text plain 1E98D5E12C3D00AC2E2059BF",
            "AC1018 seed 3 text content 1E98D5E12C3D00AC2E2059BF",
            "AC1018 seed 3 blocks plain 0B5AD74C668EE44D4BD0C722",
            "AC1018 seed 3 blocks content 0B5AD74C668EE44D4BD0C722",
            "AC1018 seed 4 text plain 09874FC520D76DAE0A0208DD",
            "AC1018 seed 4 text content 09874FC520D76DAE0A0208DD",
            "AC1018 seed 4 blocks plain CA98FA3A46FAAA39B83CB1E5",
            "AC1018 seed 4 blocks content CA98FA3A46FAAA39B83CB1E5",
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
