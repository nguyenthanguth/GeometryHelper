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
            "AC1032 seed 1 text plain F49474AD3D8B4CDC0D350146",
            "AC1032 seed 1 text content E483971562C540F119EF3509",
            "AC1032 seed 1 blocks plain 67618749791A5B127C513687",
            "AC1032 seed 1 blocks content 7ED51D1BAB0E91A700062DF1",
            "AC1032 seed 2 text plain D7164AEC66B8259474175896",
            "AC1032 seed 2 text content BB0D24110718E56DE23FBE76",
            "AC1032 seed 2 blocks plain 60CE84A001D5CC36D20ADA04",
            "AC1032 seed 2 blocks content 151FB6231D8EC834E828E408",
            "AC1032 seed 3 text plain E28D551C44DE41A3774A2052",
            "AC1032 seed 3 text content AD77408504D17B2B696FC0BD",
            "AC1032 seed 3 blocks plain 6D36D5593D2F02DBDB380BD3",
            "AC1032 seed 3 blocks content 80F030A0142B04D55B79995A",
            "AC1032 seed 4 text plain 8FB79D4A12F00B97686FD354",
            "AC1032 seed 4 text content 34FAA54EC3209C19B289AFC3",
            "AC1032 seed 4 blocks plain 23B295778B7043027EF2DFDA",
            "AC1032 seed 4 blocks content 9288DCE9F7AD5106981B3937",
            "AC1027 seed 1 text plain D940438CF69A4E80B71FF967",
            "AC1027 seed 1 text content B1ACE5456555A1CDF57CC1AB",
            "AC1027 seed 1 blocks plain 9E27FA2877C410F6227EF264",
            "AC1027 seed 1 blocks content A4D85A995C2D1D8E167CB368",
            "AC1027 seed 2 text plain 6726948A1BE0D32216183113",
            "AC1027 seed 2 text content 246A02B08939901A31104F16",
            "AC1027 seed 2 blocks plain AC811C82117D152B30158E85",
            "AC1027 seed 2 blocks content 96C00AC62066218C3DE5D5F5",
            "AC1027 seed 3 text plain 1C183B45DFC02B6CE43C9DA1",
            "AC1027 seed 3 text content 89ABAEA8F29439A8DCA1DF9A",
            "AC1027 seed 3 blocks plain 5966055EB78D6294532AF6D6",
            "AC1027 seed 3 blocks content 200AB83010426FF3210DD4CF",
            "AC1027 seed 4 text plain AC6AFD3ADC454EA55B53421C",
            "AC1027 seed 4 text content F947A0256CE3CA95FD5689F0",
            "AC1027 seed 4 blocks plain 0710B44ED5A04368E8EF51C6",
            "AC1027 seed 4 blocks content CF939D7F5621AA95AEEA0A78",
            "AC1021 seed 1 text plain A485D26BA354596985162A77",
            "AC1021 seed 1 text content 3E060677A641B0B2B0445A08",
            "AC1021 seed 1 blocks plain 64450962C4FF91EE8F29A5B0",
            "AC1021 seed 1 blocks content EC22509A65FAB16E1C0F1BCB",
            "AC1021 seed 2 text plain F28735D41BA7442A4275D8F8",
            "AC1021 seed 2 text content 37C431E21390F95AF49EE6B7",
            "AC1021 seed 2 blocks plain 31D9A99CC21B614D6A7E1026",
            "AC1021 seed 2 blocks content 7790D0AE740BEBFEE45F212F",
            "AC1021 seed 3 text plain 2EE97B8D7529597806A7A7CF",
            "AC1021 seed 3 text content 8915429C5D4F7C7318288C74",
            "AC1021 seed 3 blocks plain 8612BBD69818BA12892D24B8",
            "AC1021 seed 3 blocks content F550AE0C4B93E128EF632692",
            "AC1021 seed 4 text plain 1E7172B0AA41DA28BD33A224",
            "AC1021 seed 4 text content 9AC136B58925F4E0225086B8",
            "AC1021 seed 4 blocks plain 235879C28A000897B714E31F",
            "AC1021 seed 4 blocks content BD314C9AF2B7AF23B772F6DE",
            "AC1018 seed 1 text plain 3CE8196C7C05BE79C21279EE",
            "AC1018 seed 1 text content 3CE8196C7C05BE79C21279EE",
            "AC1018 seed 1 blocks plain FC9527E4D33BDE878A327175",
            "AC1018 seed 1 blocks content FC9527E4D33BDE878A327175",
            "AC1018 seed 2 text plain 439795B324DFEF1543F1B587",
            "AC1018 seed 2 text content 439795B324DFEF1543F1B587",
            "AC1018 seed 2 blocks plain 91FFD7FFE7692568A41577EE",
            "AC1018 seed 2 blocks content 91FFD7FFE7692568A41577EE",
            "AC1018 seed 3 text plain E43E41B159F36C91D1D12460",
            "AC1018 seed 3 text content E43E41B159F36C91D1D12460",
            "AC1018 seed 3 blocks plain 1E79BD06CEF549A1982B64AF",
            "AC1018 seed 3 blocks content 1E79BD06CEF549A1982B64AF",
            "AC1018 seed 4 text plain 81F73DD5387D0184E7FCAD03",
            "AC1018 seed 4 text content 81F73DD5387D0184E7FCAD03",
            "AC1018 seed 4 blocks plain 61733AF6D1104CB7961F554A",
            "AC1018 seed 4 blocks content 61733AF6D1104CB7961F554A",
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
