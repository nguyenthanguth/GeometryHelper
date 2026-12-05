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
        // Pins updated when the *Active VPORT group 72 (circle zoom) became 1000.
        // AC1018 pins updated when R2000/R2004 table append padded group 177 as DxfVersionConverter/AutoCAD does (audit14 #42).
        private static readonly string[] RunsBefore =
        {
            "AC1032 seed 1 text plain 6833F7759BEB5BD9DDD816C5",
            "AC1032 seed 1 text content 836E3603A66E6667708DD8A3",
            "AC1032 seed 1 blocks plain CAFD2B5874883E11385DF885",
            "AC1032 seed 1 blocks content 911BBF5299DC3C8496A9FF5E",
            "AC1032 seed 2 text plain 4E16BE578CABEC021929B284",
            "AC1032 seed 2 text content 9BC8FC9A1CEC7BB231617743",
            "AC1032 seed 2 blocks plain 82D7DF0ECA2F5A2F22045BCE",
            "AC1032 seed 2 blocks content F183CAE2D59E4AA4B1EFDF3F",
            "AC1032 seed 3 text plain D6437061007C03A452744B29",
            "AC1032 seed 3 text content EC18156464EE993A065BBCBC",
            "AC1032 seed 3 blocks plain F9BD7BDE97E966F29D77073C",
            "AC1032 seed 3 blocks content C1CF2A39495EF2C90741E341",
            "AC1032 seed 4 text plain A3B600451FEC4A61D3F9757C",
            "AC1032 seed 4 text content 2D08B591F99DF86F2DAD21E1",
            "AC1032 seed 4 blocks plain 72CFFB869BE536B97ADF60DA",
            "AC1032 seed 4 blocks content 9EAE479A9CB08595FD802C90",
            "AC1027 seed 1 text plain 9288AE56EC53704026D98EB6",
            "AC1027 seed 1 text content 67422DAE23A04BBECCDE2470",
            "AC1027 seed 1 blocks plain C78B76A835451933C3D21E36",
            "AC1027 seed 1 blocks content D432B02BBD1E7E36F32DF2AF",
            "AC1027 seed 2 text plain D6377680CF3FDDB5989C8625",
            "AC1027 seed 2 text content 5F7FAF396D2C4833CAC3C3A7",
            "AC1027 seed 2 blocks plain A394F57820B0CCD7B8A04441",
            "AC1027 seed 2 blocks content 022F36C3A05D7836490176CA",
            "AC1027 seed 3 text plain CD66D17ED06BFACC892EF1F4",
            "AC1027 seed 3 text content A634A9A27BF3541F6D6EBC77",
            "AC1027 seed 3 blocks plain 2E81D69731FACC1E546095AE",
            "AC1027 seed 3 blocks content 5224F23AE6D7DAFD815CC385",
            "AC1027 seed 4 text plain A761E26E822518887986C5C2",
            "AC1027 seed 4 text content FB6D5F3EA3C5F6EF1846F8C8",
            "AC1027 seed 4 blocks plain 88BCC84E1C1114AAD2E5255E",
            "AC1027 seed 4 blocks content A93532E2573573D94C61D338",
            "AC1021 seed 1 text plain F947FCB94D3229059C1BFF0B",
            "AC1021 seed 1 text content 880F30F33410B59E3E2ECB94",
            "AC1021 seed 1 blocks plain 2A11280CF5C4D209CAB33E95",
            "AC1021 seed 1 blocks content E69655A962B2E1280950C4ED",
            "AC1021 seed 2 text plain C670258335CA1C5BEDFD1CCF",
            "AC1021 seed 2 text content 0898875366EB2D2412D28DBC",
            "AC1021 seed 2 blocks plain A34767ADFFEAE32728849673",
            "AC1021 seed 2 blocks content 417C5862CA083416AD4B697F",
            "AC1021 seed 3 text plain 419EE958BCFE7AE1DB30BF0D",
            "AC1021 seed 3 text content 9397519D7E55D3A497718B1C",
            "AC1021 seed 3 blocks plain AF15BF2B956499DC4F0852D5",
            "AC1021 seed 3 blocks content C17EBFBA66600B5C85169CD4",
            "AC1021 seed 4 text plain 10A6205B195ADAF087865B87",
            "AC1021 seed 4 text content 3F25269406C31264F12CBE40",
            "AC1021 seed 4 blocks plain E63CA26D645BC7E1B1474BDA",
            "AC1021 seed 4 blocks content 6C42CA85F3E3893786CF485F",
            "AC1018 seed 1 text plain 59F98CAB2D68A9FE4EEB224A",
            "AC1018 seed 1 text content 59F98CAB2D68A9FE4EEB224A",
            "AC1018 seed 1 blocks plain F5B49400631C721E6E168AFB",
            "AC1018 seed 1 blocks content F5B49400631C721E6E168AFB",
            "AC1018 seed 2 text plain D3C652EBA7D9E8B09522FCD8",
            "AC1018 seed 2 text content D3C652EBA7D9E8B09522FCD8",
            "AC1018 seed 2 blocks plain 3691D019868D3347D1DA9460",
            "AC1018 seed 2 blocks content 3691D019868D3347D1DA9460",
            "AC1018 seed 3 text plain 88792A5CA39532CCEE73E81B",
            "AC1018 seed 3 text content 88792A5CA39532CCEE73E81B",
            "AC1018 seed 3 blocks plain 6D56D579318396F8D9BEB311",
            "AC1018 seed 3 blocks content 6D56D579318396F8D9BEB311",
            "AC1018 seed 4 text plain FDB4214C44629E68DD55D84F",
            "AC1018 seed 4 text content FDB4214C44629E68DD55D84F",
            "AC1018 seed 4 blocks plain 7A6C6D75D21EFF729B48DF9A",
            "AC1018 seed 4 blocks content 7A6C6D75D21EFF729B48DF9A",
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
