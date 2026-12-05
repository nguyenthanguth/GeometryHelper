using System;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The work of tables11: a data link put in or taken away from a table read from a file with its TABLECONTENT, read from
    /// the cells the table keeps of it and written by copying the bytes of the cells it does not change; the first edit of
    /// such a table making no string of the groups of the cells it does not touch; the groups of a table's own record not copied
    /// twice for an edit; a table's handle read from its first groups, not by walking its record. The saved bytes are held to
    /// what the library gave before, the speed to what it allocates, which does not vary with the machine as a time does.
    /// </summary>
    public class DxfSpeed25Tests
    {
        // The SHA-256 (24 hex) of what each run of 120 edits saves and says, as the library gave it before the work of tables11.
        // Pins updated when the *Active VPORT group 72 (circle zoom) became 1000 and when adding a DxfTableStyle began listing TABLESTYLE in CLASSES.
        private static readonly string[] RunsBefore =
        {
            "AC1032 seed 1 42D1C3987FB821BC88EF860F",
            "AC1032 seed 2 1782D7C301935E8BC30470E9",
            "AC1032 seed 3 89CA0C66CD7C3A109E7C133D",
            "AC1032 seed 4 9D88D81EBEB18E70E6C975D3",
            "AC1032 seed 5 0D77C5022B2DDDC55437ABEC",
            "AC1032 seed 6 7178342569847E1850072EE6",
            "AC1032 seed 7 9F8CE3E7D46B5F14C9C126A8",
            "AC1032 seed 8 B1420742D5CCC990F2076BA2",
            "AC1027 seed 1 A68DACD8A351DDF6F0DDAFE2",
            "AC1027 seed 2 F847A0932127A2509A79B7BC",
            "AC1027 seed 3 A01E41179705B33340A5CCCE",
            "AC1027 seed 4 5CE29C77F7EC252D00E68AD0",
            "AC1027 seed 5 A437777D4E65DC79B3CEB52A",
            "AC1027 seed 6 CE5E73D20B58C7D250047EDD",
            "AC1027 seed 7 D9F0E00BA1D6041876DFE244",
            "AC1027 seed 8 361F377CD35BC271BF40845A",
            "AC1021 seed 1 CBDD1AD597BEEC126AE0A6ED",
            "AC1021 seed 2 9C4BB6C4C9DEE9C552694EA5",
            "AC1021 seed 3 3CCD23445ED1B1B9122BD7CA",
            "AC1021 seed 4 5498B2A9BF27D398D5AB8E54",
            "AC1021 seed 5 0AB27536033A8A5CD5449684",
            "AC1021 seed 6 AEC633F862F6D6AD6EBDBD79",
            "AC1021 seed 7 9282277CABFAA9975D5E325A",
            "AC1021 seed 8 054D3E6BDA175FCF53502554",
            "AC1032 comment seed 1 81A211F9894BFF09DBEDA8B5",
            "AC1032 comment seed 2 BD12187E8A922D702E448139",
            "AC1032 comment seed 3 D1BFE3760C29E2E561485C58",
            "AC1021 comment seed 1 CAA8DD0F0DB42C33962DE24E",
            "AC1021 comment seed 2 FB8646F8A66C3BB1BA92CC1D",
            "AC1021 comment seed 3 614A737EB0C18F2E113C20E9",
            "AC1032 extended seed 1 B720456B9E141A410A0554AE",
            "AC1032 extended seed 2 905FD92E1786D054D68656CC",
            "AC1032 extended seed 3 EC24EFEF96B9D6E1462769CE",
            "AC1021 extended seed 1 A4F02CF386A9272874614D98",
            "AC1021 extended seed 2 5BBE461D38BEE13A8066309F",
            "AC1021 extended seed 3 5B7D5A655D82C52F11830A07",
            "AC1032 crlf seed 1 8A58BEA2B5581D9A91364752",
            "AC1032 crlf seed 2 C6586F1846809E730FC28A45",
            "AC1032 crlf seed 3 7E951896663C8D8FDB86B44F",
            "AC1021 crlf seed 1 8CF14D477EEAC26DE935C1E8",
            "AC1021 crlf seed 2 F5872722268FF65BE88830CC",
            "AC1021 crlf seed 3 1E9E2EC3B25203441328C551",
            "AC1032 unpadded seed 1 5FB4610F93B0AB6EE5036F45",
            "AC1032 unpadded seed 2 1A8719A328581CD44A518534",
            "AC1032 unpadded seed 3 9020EA30A0FC3FA5C17BE546",
            "AC1021 unpadded seed 1 1377419BD21EA2EE07DEA776",
            "AC1021 unpadded seed 2 18B91C76DA145E807591CEF5",
            "AC1021 unpadded seed 3 54019F1EC9867AAA2D8B3326",
            "AC1032 escape seed 1 2315CC166F7A9E854FFFCA8D",
            "AC1032 escape seed 2 334F01A6664DB76D25E741D7",
            "AC1032 escape seed 3 89CA0C66CD7C3A109E7C133D",
            "AC1021 escape seed 1 CE16D54B5597A3FAF68AB1E7",
            "AC1021 escape seed 2 A893B5C47D21760199FC14DD",
            "AC1021 escape seed 3 3CCD23445ED1B1B9122BD7CA",
            "AC1032 letter seed 1 F4F7F8B49DD35FC41D5BD97A",
            "AC1032 letter seed 2 37BD2F5E40DD9D55320B4702",
            "AC1032 letter seed 3 89CA0C66CD7C3A109E7C133D",
            "AC1021 letter seed 1 C0ED5AF1A1526CA779273A7A",
            "AC1021 letter seed 2 F6BB6807C9681460BA036773",
            "AC1021 letter seed 3 3CCD23445ED1B1B9122BD7CA",
        };

        [Fact]
        public void RunsOfEdits_AmongDataLinksOfATableOfAFile_SaveAndSayWhatTheyDidBefore()
        {
            Assert.Equal(RunsBefore, DxfSpeed25Scenarios.Runs());
        }

        [Theory]
        [InlineData("AC1032", 3, 0)]
        [InlineData("AC1032", 7, 0)]
        [InlineData("AC1021", 5, 0)]
        [InlineData("AC1027", 11, 0)]
        [InlineData("AC1032", 4, 1)]
        [InlineData("AC1032", 6, 2)]
        [InlineData("AC1032", 8, 3)]
        [InlineData("AC1021", 9, 4)]
        [InlineData("AC1032", 12, 5)]
        [InlineData("AC1021", 13, 6)]
        public void RunsOfEdits_AmongDataLinks_MakeTheTextOfTheSameEditsOnATableReadAnewEachTime(
            string version,
            int seed,
            int form
        )
        {
            // The form is how the TABLECONTENT stands in the file: as the library writes it, with a comment among its groups,
            // with extended data after, with carriage returns, with its codes not padded, with an escape in a text, and with a
            // letter beyond ASCII in one.
            Assert.Equal(
                DxfSpeed25Scenarios.Run(version, seed, 60, true, 8, 6, form),
                DxfSpeed25Scenarios.Run(version, seed, 60, false, 8, 6, form)
            );
        }

        [Fact]
        public void TenLinksPutInAndTakenAway_OfATableOf1800CellsReadFromAFile_AllocateLessThan200Megabytes()
        {
            // Each link put in or taken away read the groups of the TABLECONTENT of 1.6 MB three or four times and wrote them all
            // again: 1 551 MB for these 20 edits (147 MB now).
            long allocated = DxfSpeed25Scenarios.Allocated(DxfSpeed25Scenarios.LinksPutInAndTakenAway);

            Assert.True(allocated < 200_000_000L, "links allocated " + allocated);
        }

        [Fact]
        public void TheFirstMerge_OfATableOf1800CellsReadFromAFile_AllocatesLessThan32Megabytes()
        {
            // The first merge made a string of every group of the TABLECONTENT, 90 000 of them, to know where its rows and cells
            // stand: 46.3 MB (24.1 MB now, the groups of the cells it leaves alone made only when they are asked for).
            long allocated = DxfSpeed25Scenarios.Allocated(DxfSpeed25Scenarios.FirstMerge, false);

            Assert.True(allocated < 32_000_000L, "first merge allocated " + allocated);
        }

        [Fact]
        public void TwentyHeightsSet_OfATableOf1800Cells_AllocateLessThan48Megabytes()
        {
            // An edit copied the groups of the table's own record twice, the second to compare with them once it was written:
            // 60.4 MB for these 20 edits (41.6 MB now).
            long allocated = DxfSpeed25Scenarios.Allocated(DxfSpeed25Scenarios.HeightsSet);

            Assert.True(allocated < 48_000_000L, "heights allocated " + allocated);
        }

        // The map of the groups of the TABLECONTENT of a table of the form given (see the theory above).
        private static DxfFile.TailMap MapOf(int form, out DxfFile file)
        {
            DxfDatabase db = DxfSpeed25Scenarios.Table("AC1032", 8, 6, form);
            file = db.File;
            string text = db.ToText();
            Match content = Regex.Match(text, "\n *0\r?\nTABLECONTENT\r?\n *5\r?\n([0-9A-Fa-f]+)\r?\n");
            Assert.True(content.Success, "form " + form);
            return db.File.MapTail(db.File.ObjectItem(content.Groups[1].Value));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        [InlineData(6)]
        public void AGroupOfATableContent_IsTheCodeAndTextAskedFor_ExactlyWhereItsValueTrimmedIs(int form)
        {
            DxfFile.TailMap map = MapOf(form, out _);
            int escaped = 0;

            for (int i = 0; i < map.Count; i++)
            {
                string value = map.Value(i);
                escaped += value.IndexOf('\\') >= 0 || value.Any(c => c > 0x7E) ? 1 : 0;

                foreach (
                    string asked in new[] { value.Trim(), value, "ROW", "CELL", "TABLECELL_END", string.Empty, "x" }
                )
                {
                    Assert.Equal(value.Trim() == asked, map.Is(i, map.Code(i), asked));
                    Assert.False(map.Is(i, map.Code(i) + 1, asked));
                }
            }

            Assert.True(form < 5 || escaped > 0, "a group with an escape or a letter beyond ASCII, form " + form);
        }

        [Theory]
        [InlineData(0, true)]
        [InlineData(1, false)]
        [InlineData(2, true)]
        [InlineData(3, true)]
        [InlineData(4, false)]
        [InlineData(5, false)]
        [InlineData(6, true)]
        public void TheGroupsOfATableContent_StandAsTheFileWritesThem_ExactlyWhereWritingThemGivesTheBytes(
            int form,
            bool stands
        )
        {
            // A comment among the groups, a code not padded and an escape (written as the letter it stands for) are not as the
            // file writes a group; extended data after the last group, carriage returns throughout and a letter beyond ASCII in
            // a file of UTF-8 are.
            DxfFile.TailMap map = MapOf(form, out DxfFile file);

            Assert.Equal(stands, file.TailStandsAsWritten(map, 0));
        }

        // The check as it was made before the work of tables11: every group from the one given on written through a builder and
        // the bytes compared with those of the record, which makes a string of every group.
        private static bool StandsWrittenWhole(DxfFile file, DxfFile.TailMap map, int from)
        {
            if (from >= map.Count)
            {
                return true;
            }

            var builder = new DxfFile.Builder(file);

            for (int k = from; k < map.Count; k++)
            {
                builder.Group(map.Code(k), map.Value(k));
            }

            byte[] written = builder.ToArray();
            int start = map.Record.Start + map.Start(from);
            int end = map.Record.Start + map.End(map.Count - 1);

            if (end - start != written.Length || map.End(map.Count - 1) != map.DataEnd)
            {
                return false;
            }

            return !written.Where((b, i) => map.Record.Bytes[start + i] != b).Any();
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        [InlineData(6)]
        public void TheGroupsOfATableContent_StandAsTheFileWritesThem_WhereWritingEveryGroupOfThemGivesTheBytesToo(
            int form
        )
        {
            DxfFile.TailMap map = MapOf(form, out DxfFile file);

            foreach (
                int from in new[] { 0, 1, 5, map.Count / 3, map.Count / 2, map.Count - 2, map.Count - 1, map.Count }
            )
            {
                Assert.Equal(StandsWrittenWhole(file, map, from), file.TailStandsAsWritten(map, from));
            }
        }

        [Fact]
        public void ALinkTakenAwayFromATableOfAFile_LeavesTheTextOfItsCells_AndNoLinkInTheTable()
        {
            DxfDatabase db = DxfSpeed25Scenarios.Table("AC1032", 20, 5);
            DxfTable table = db.ModelSpace.OfType<DxfTable>().Single();
            var link = (DxfDataLink)db.GetObject("FFF01");
            table.SetTextString(3, 2, "kept");
            table.SetDataLink(new DxfCellRange(3, 1, 4, 2), link);

            Assert.Same(link, table.GetDataLink(4, 2));
            Assert.Equal(new DxfCellRange(3, 1, 4, 2), table.GetDataLinkRange(4, 1));

            table.RemoveDataLink(4, 2);

            Assert.Null(table.GetDataLink(4, 2));
            Assert.Empty(table.GetDataLink());
            Assert.Equal("kept", table.TextString(3, 2));
            Assert.Equal(20, table.NumRows);
        }

        [Fact]
        public void TheHandleOfATable_AfterAnEdit_IsReadFromItsFirstGroups()
        {
            // The handle was found by the walk that finds a look, over every group of the record, after each edit that wrote
            // the record anew: a quarter of the time of a height set (0.26 ms against 1.1) for the 1 MB of the record of 1 800
            // cells. Read from its first groups it takes a hundredth. The time of the reads is held to a ratio of that of the edits.
            double best = double.MaxValue;

            for (int attempt = 0; attempt < 3; attempt++)
            {
                DxfDatabase db = DxfSpeed25Scenarios.Table("AC1032", 300, 6);
                DxfTable table = db.ModelSpace.OfType<DxfTable>().Single();
                table.SetTextHeight(0, 1, 2.0);
                string handle = table.Handle;
                var edits = new Stopwatch();
                var reads = new Stopwatch();

                for (int k = 0; k < 60; k++)
                {
                    edits.Start();
                    table.SetRowHeight(40 + k % 20, 9.0 + k % 7);
                    edits.Stop();
                    reads.Start();
                    string read = table.Handle;
                    reads.Stop();
                    Assert.Equal(handle, read);
                }

                best = Math.Min(best, reads.Elapsed.TotalMilliseconds / edits.Elapsed.TotalMilliseconds);
            }

            Assert.True(best < 0.05, "the reads took " + best.ToString("F3") + " of the time of the edits");
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheHandleOfEveryRecordOfADrawing_ReadFromItsFirstGroups_IsTheOneItsLookIsReadWith(bool r2007)
        {
            string text = r2007
                ? DxfDimensionDrawings.R2018.Replace("$ACADVER\n  1\nAC1032\n", "$ACADVER\n  1\nAC1021\n")
                : DxfDimensionDrawings.R2018;
            DxfDatabase db = DxfDatabase.Parse(text);
            var items = db.ModelSpace.Select(e => e.Item).ToList();

            foreach (string table in new[] { "LAYER", "LTYPE", "STYLE", "DIMSTYLE", "BLOCK_RECORD", "VPORT", "APPID" })
            {
                items.AddRange(db.File.TableItems(table));
            }

            foreach (Match handle in Regex.Matches(text, "\n  5\n([0-9A-Fa-f]+)\n"))
            {
                DxfItem item = db.File.ObjectItem(handle.Groups[1].Value);

                if (item != null)
                {
                    items.Add(item);
                }
            }

            Assert.True(items.Count > 40, "records found " + items.Count);

            foreach (DxfItem item in items)
            {
                Assert.Equal(item.Handle, db.File.HandleOf(item));
            }
        }
    }
}
