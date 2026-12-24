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
            "AC1032 seed 1 8223E01B0B38EFE51DB61FC5",
            "AC1032 seed 2 7D526761A98323BFB716A524",
            "AC1032 seed 3 C94D207BF2FBD4FB3653350B",
            "AC1032 seed 4 D44D5C56F81340CC53342415",
            "AC1032 seed 5 7F0ED70D29679B50828875B0",
            "AC1032 seed 6 475CDEA6AB893122B1C9D286",
            "AC1032 seed 7 F24CA99556B0511FD2483A28",
            "AC1032 seed 8 DFA0A8491B13F246A527675C",
            "AC1027 seed 1 953AEFBD413C3D4FABA05EEB",
            "AC1027 seed 2 7920C2D389DA350E502330C0",
            "AC1027 seed 3 AFBFF0864B80CE6218DFC4BB",
            "AC1027 seed 4 1A9715A279D5F6BBDB4629E6",
            "AC1027 seed 5 95E282398E9E8A05B371449A",
            "AC1027 seed 6 E87B2C25764022E6B16A8C2D",
            "AC1027 seed 7 9F3C4B849D187BB18D3DAD26",
            "AC1027 seed 8 75FF2CCA1E1BB5308FF4ACC1",
            "AC1021 seed 1 CF61B1793ADB18F6A4A72F5D",
            "AC1021 seed 2 C178CA978182F466679B1370",
            "AC1021 seed 3 F1C36C1E1444F73E45D9851F",
            "AC1021 seed 4 A0C81439D8BE71B5331300AC",
            "AC1021 seed 5 B450EEBF9D6274CDAE22BF3B",
            "AC1021 seed 6 4942D2520D864575F9BF6622",
            "AC1021 seed 7 1A41251F695EEB9AF254A782",
            "AC1021 seed 8 D1BFFA02B187FB0D4DB9BE2E",
            "AC1032 comment seed 1 CD3B74C6F7BCAF5BCCE8D451",
            "AC1032 comment seed 2 CF72F8A85D14C9B736EEC92A",
            "AC1032 comment seed 3 679320C2682ACE36CC9A34F2",
            "AC1021 comment seed 1 E8B64A3F70C288A7779E2A41",
            "AC1021 comment seed 2 A4661531CDBC30C7171FEC9B",
            "AC1021 comment seed 3 7763CB549B11529E0AEA0DB4",
            "AC1032 extended seed 1 0EE7B93E4DF302C83D3E4E38",
            "AC1032 extended seed 2 ECE467C8C05AFDD8D6FB3149",
            "AC1032 extended seed 3 74B6CDBDFFDF51E1A0D8587D",
            "AC1021 extended seed 1 F53C4E62E9CCF70A50659A13",
            "AC1021 extended seed 2 5FC8E835F10DC074C86D2B90",
            "AC1021 extended seed 3 5F768E7DC68460D82C333BD8",
            "AC1032 crlf seed 1 DA8776CD113FD6781E6383BC",
            "AC1032 crlf seed 2 14DCACD1E7FE8AA83DA595A0",
            "AC1032 crlf seed 3 61F94E220482504EAF124166",
            "AC1021 crlf seed 1 D0B73BECD12808ABD85FA2D8",
            "AC1021 crlf seed 2 85AAB26681C25ABF458DC936",
            "AC1021 crlf seed 3 B01343CEF4C31F12552A6F91",
            "AC1032 unpadded seed 1 3B3F2368ACBD77D3AF04C979",
            "AC1032 unpadded seed 2 5ED660F830740E3590DFA790",
            "AC1032 unpadded seed 3 7DDD44982A9A0CA5549F788C",
            "AC1021 unpadded seed 1 9A300353D4DC8D443CDEBEFC",
            "AC1021 unpadded seed 2 03F4AB5237CB329E9E8B8CEE",
            "AC1021 unpadded seed 3 EAB31E5DE45083D7F51A0B48",
            "AC1032 escape seed 1 E8063ACB8E4EBD224A263FC8",
            "AC1032 escape seed 2 ADF5E6009F51287D9B7D4639",
            "AC1032 escape seed 3 C94D207BF2FBD4FB3653350B",
            "AC1021 escape seed 1 B059B86F547F9A928E3A77CF",
            "AC1021 escape seed 2 8D7ED00B9228B568512A31F8",
            "AC1021 escape seed 3 F1C36C1E1444F73E45D9851F",
            "AC1032 letter seed 1 F3FAB492241279BB0321FEC2",
            "AC1032 letter seed 2 BF66C99D10C4BFE2802436E6",
            "AC1032 letter seed 3 C94D207BF2FBD4FB3653350B",
            "AC1021 letter seed 1 C4CF8CC5AF208296AC3D2108",
            "AC1021 letter seed 2 05402174DDF77219D3CF4BE6",
            "AC1021 letter seed 3 F1C36C1E1444F73E45D9851F",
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
