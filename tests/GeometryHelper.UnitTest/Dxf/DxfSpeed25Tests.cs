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
            "AC1032 seed 1 3FF65810F2FED70F49F7A8EB",
            "AC1032 seed 2 78ED4493F125ABF4E56F1901",
            "AC1032 seed 3 AC7A7AA5132FEFCAC0ABC8FD",
            "AC1032 seed 4 C1A2EBC2D7DEE67F2BFC6E1B",
            "AC1032 seed 5 A8DEF7641D61A84DCE47DC63",
            "AC1032 seed 6 07EDBDB4C7BC73250680D97D",
            "AC1032 seed 7 B7B41DD15AD87B9B89A8C736",
            "AC1032 seed 8 A9694FCC370950F37BC6223B",
            "AC1027 seed 1 DC8AC4F5D11487D103631E0A",
            "AC1027 seed 2 B53FFFBBCEB15F8EC2DC15E1",
            "AC1027 seed 3 070DC9D3AEF978A80F9FBCD8",
            "AC1027 seed 4 524A15E63D865674880562F4",
            "AC1027 seed 5 9A15554D9BE111FAC4F87ACD",
            "AC1027 seed 6 588EB594E9909000386D2229",
            "AC1027 seed 7 33E116ABB8B86FC396BAD22E",
            "AC1027 seed 8 7C4ECDBC6B9E26CF4D345985",
            "AC1021 seed 1 9704A73854634428C93488B1",
            "AC1021 seed 2 054945BA5019146A0234B46C",
            "AC1021 seed 3 960EC9460237213EADD8EAB8",
            "AC1021 seed 4 082BF9C995E99868587B605D",
            "AC1021 seed 5 EBF0DF1C9887C0419852AFCF",
            "AC1021 seed 6 8E1EF4AC9B84222BC8478B5D",
            "AC1021 seed 7 7565E3D83EC51C0C97B610B3",
            "AC1021 seed 8 EE961D3B48D4339EC17707DB",
            "AC1032 comment seed 1 D03FC604B0A90A2C052C2B62",
            "AC1032 comment seed 2 D46032122F2AEEB3AC76921E",
            "AC1032 comment seed 3 2137D2E1C3A40DF5076DD19D",
            "AC1021 comment seed 1 67C24CA941F04FAB8CE0DF09",
            "AC1021 comment seed 2 9B577E7FFB27B5DBFDC10C85",
            "AC1021 comment seed 3 890D16B7976C9ECDDFCC5081",
            "AC1032 extended seed 1 C05B613CD74A75FED7995CDB",
            "AC1032 extended seed 2 F124383D2C90A0FB08A99C99",
            "AC1032 extended seed 3 6C4934BF05294605D22DC649",
            "AC1021 extended seed 1 5CC5BFB49610B6FE588B3227",
            "AC1021 extended seed 2 57ED75A4DAFD3CDD46E43A9C",
            "AC1021 extended seed 3 0E7DFEC42B21D2EAE4BBEA3A",
            "AC1032 crlf seed 1 6D98F3AB7086F2F45CDEF24B",
            "AC1032 crlf seed 2 A2579320B6C09B973A1A126B",
            "AC1032 crlf seed 3 59F843A4FC4CEAB38AF649E8",
            "AC1021 crlf seed 1 97ADDF3C83626AC4616D2206",
            "AC1021 crlf seed 2 DAEB9D6F16F3BD0C51F2217E",
            "AC1021 crlf seed 3 1910056EA8435DCA1995CE70",
            "AC1032 unpadded seed 1 B9E6F3F999BCF248E2B7D9FB",
            "AC1032 unpadded seed 2 90B5782FCFFEE1F1B61D50E8",
            "AC1032 unpadded seed 3 D469AFC0851FF48B4EA44A3E",
            "AC1021 unpadded seed 1 47513CE78EBD5658FF26CBBB",
            "AC1021 unpadded seed 2 72C5054F54A16C2A90AF6EB8",
            "AC1021 unpadded seed 3 5A9724D9C76EFC0C64CF835F",
            "AC1032 escape seed 1 C698FE0B04DF1143C01FFBE3",
            "AC1032 escape seed 2 5077442D35E9FBB33E12B40F",
            "AC1032 escape seed 3 AC7A7AA5132FEFCAC0ABC8FD",
            "AC1021 escape seed 1 FC6C5258FDB9ACD8883D12BB",
            "AC1021 escape seed 2 C14F4234EB8A2C86E4203408",
            "AC1021 escape seed 3 960EC9460237213EADD8EAB8",
            "AC1032 letter seed 1 1808FDA2A82A350B48F3CB2D",
            "AC1032 letter seed 2 1B3CD51E53C0845C516D7356",
            "AC1032 letter seed 3 AC7A7AA5132FEFCAC0ABC8FD",
            "AC1021 letter seed 1 2E9EC4D0B15C662090BDBB8B",
            "AC1021 letter seed 2 3ECEF655AD59B7C43156C31D",
            "AC1021 letter seed 3 960EC9460237213EADD8EAB8",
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
