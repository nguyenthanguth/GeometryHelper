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
            "AC1032 seed 1 444DC289FC51EDA444C0209B",
            "AC1032 seed 2 8E150FA197A203B05FE10F1A",
            "AC1032 seed 3 45854E95B5022408B92C0A4A",
            "AC1032 seed 4 D7D7382FEE6D94888B503109",
            "AC1032 seed 5 9335B035787530B485A3B940",
            "AC1032 seed 6 E6E3C69E8B4A2A04538537BD",
            "AC1032 seed 7 F194327EFBD3F17CADCD624E",
            "AC1032 seed 8 3AEC35A3B8D8C06D16DB2A1A",
            "AC1027 seed 1 A263B44220462C5C62FE333C",
            "AC1027 seed 2 07E98F6B9DD7F94A151D4048",
            "AC1027 seed 3 C9C9BDCA44A4600EDEF7042A",
            "AC1027 seed 4 C40D6ACB833FB698BBB78FD8",
            "AC1027 seed 5 859C4679924EB6B01D367ACB",
            "AC1027 seed 6 73E062F3E4D759395030FB61",
            "AC1027 seed 7 010A001DD597251EAE0E03D1",
            "AC1027 seed 8 66454298A3CD44FB60B1D793",
            "AC1021 seed 1 F0C10F1350A04DC97FA94AE9",
            "AC1021 seed 2 8480EF168A370578C6DC51AE",
            "AC1021 seed 3 0D656A9AEB7A3966468F0BFA",
            "AC1021 seed 4 818D0F37BE1B8989F2BBC1BF",
            "AC1021 seed 5 FA2DAA7A3F92AF4ED0DC9854",
            "AC1021 seed 6 C7362409021F77D6CF03C057",
            "AC1021 seed 7 93B9A2D2AE4B9FAA7C0A28A0",
            "AC1021 seed 8 AC6ACA4A1A63EBBCEAC6E395",
            "AC1032 comment seed 1 4C15ADF116EA1D890D404C76",
            "AC1032 comment seed 2 2B82801A56FB03F53C147665",
            "AC1032 comment seed 3 62685871820CCC14240FAA02",
            "AC1021 comment seed 1 6515A4F7FC76EA1B2306B56A",
            "AC1021 comment seed 2 0463E0897C07D3DEDF5335E1",
            "AC1021 comment seed 3 B1AE54C51B44031485683E24",
            "AC1032 extended seed 1 053B64E7973B52E3C291F948",
            "AC1032 extended seed 2 6522D2ED4691478A11E19711",
            "AC1032 extended seed 3 5D62F6A019BFFF914C5849B0",
            "AC1021 extended seed 1 4EE6FCF85609D3CCC31FEE13",
            "AC1021 extended seed 2 923B37EEA0BEAA97A9047033",
            "AC1021 extended seed 3 2E36A61EE993C804EE8E074F",
            "AC1032 crlf seed 1 16BBBDE87EBB0F705CFF7F1F",
            "AC1032 crlf seed 2 1DB3BCEB1CA92910A3B063B4",
            "AC1032 crlf seed 3 10B6EDEB1E8EBC89A1950C98",
            "AC1021 crlf seed 1 8C80CE2C0BA241BC68C2CDD7",
            "AC1021 crlf seed 2 4C9C665AF3A749F7484F1610",
            "AC1021 crlf seed 3 4341A1EADB2B8F8D5CFEAA23",
            "AC1032 unpadded seed 1 8DCEE134FB87B1AA120805AF",
            "AC1032 unpadded seed 2 9A433E7592552A90F413E9A6",
            "AC1032 unpadded seed 3 820763EB621394E9C6576C51",
            "AC1021 unpadded seed 1 A4A88DEAAAAFD3E794C486E7",
            "AC1021 unpadded seed 2 EDE7815E412D09BFEA84E9D2",
            "AC1021 unpadded seed 3 E39559473F32E8A52D3363A3",
            "AC1032 escape seed 1 0BC6D32779E8C76A555C9C62",
            "AC1032 escape seed 2 DDD9EF5E8C94BD15459E45A8",
            "AC1032 escape seed 3 45854E95B5022408B92C0A4A",
            "AC1021 escape seed 1 F2BFD57E929F7748ECB994B4",
            "AC1021 escape seed 2 6F0AD57E72D87EFFB4B83014",
            "AC1021 escape seed 3 0D656A9AEB7A3966468F0BFA",
            "AC1032 letter seed 1 17A88D2C3171452182383B83",
            "AC1032 letter seed 2 F002DEED6CE11933CF2F6513",
            "AC1032 letter seed 3 45854E95B5022408B92C0A4A",
            "AC1021 letter seed 1 B20FE5B33006EA3BF294F593",
            "AC1021 letter seed 2 EF6807607E506500FC1C28CC",
            "AC1021 letter seed 3 0D656A9AEB7A3966468F0BFA",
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
