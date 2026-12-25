using System;
using System.Linq;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The work of tables9: the record of a table written from its own bytes where rows and columns are put in and taken out and
    /// where the heights of rows and the widths of columns are set (each cell that comes out as it was copied as it stands), the
    /// layout read taking the cells written one by one into it, and the fields a cell lets go of looked for in the file without
    /// reading the groups of a record that cannot name them. The speed is held by the bytes allocated, which do not vary with the
    /// machine as a time does; the bytes saved are held to what the library gave before.
    /// </summary>
    public class DxfSpeed21Tests
    {
        // The SHA-256 (24 hex) of the file each run of 120 edits saves, as the library gave it before the work of tables9.
        // Pins updated when the *Active VPORT group 72 (circle zoom) became 1000 and when adding a DxfTableStyle began listing TABLESTYLE in CLASSES.
        private static readonly string[] RunsBefore =
        {
            "AC1032 seed 1 text plain A578CD6A6450ED1D538941A1",
            "AC1032 seed 1 text content E7952DD65ABD073F13B029C2",
            "AC1032 seed 1 blocks plain 2B6F055276FFC80C6E4FF854",
            "AC1032 seed 1 blocks content E35EDB0177F903B3DAC4AF19",
            "AC1032 seed 2 text plain 7EEEFCBDB3ED0C7E83F4DE3B",
            "AC1032 seed 2 text content BF55540039B18BD4709B003C",
            "AC1032 seed 2 blocks plain B707029C59E415C9C29190C7",
            "AC1032 seed 2 blocks content E0279C655FE5A5DFE0B8034B",
            "AC1032 seed 3 text plain EDAF5201DF17C603B7D58E46",
            "AC1032 seed 3 text content 872E7EEB05823D92E42C61BB",
            "AC1032 seed 3 blocks plain AAE10932DBDD508AB1E200BE",
            "AC1032 seed 3 blocks content D55A2F87CAB1E41EB08029E8",
            "AC1032 seed 4 text plain B84A30658881E5860E20E619",
            "AC1032 seed 4 text content 25845E901CC55FEAC5EB4958",
            "AC1032 seed 4 blocks plain F5F259BCCB23129792A9CB09",
            "AC1032 seed 4 blocks content B8FE72F8322E9C9B20F7E645",
            "AC1027 seed 1 text plain 64BACA726B0CC15A623C836E",
            "AC1027 seed 1 text content D3BCD6FE3DDF74D74D6C98E7",
            "AC1027 seed 1 blocks plain C3726750AC882E53FC3FCF51",
            "AC1027 seed 1 blocks content B1724C49FFD88C35E28223BA",
            "AC1027 seed 2 text plain 4B550A5AB09F45315BCD4274",
            "AC1027 seed 2 text content E9FDC1F40A3FD442BE3858C0",
            "AC1027 seed 2 blocks plain 76F46ADB40749D15F177A263",
            "AC1027 seed 2 blocks content FD2BB2A906C0E1C0EA6A99CD",
            "AC1027 seed 3 text plain FEBD51EC7A0BD9B28785696B",
            "AC1027 seed 3 text content C2DD8B6015A08DFD315938E5",
            "AC1027 seed 3 blocks plain BCCEB0DACB25471E8B11F431",
            "AC1027 seed 3 blocks content 74745F2D34C3F5AEE9FEDE69",
            "AC1027 seed 4 text plain 74FDFEE726A8E7E862A9CAC3",
            "AC1027 seed 4 text content B1569B0228053A39A7F0A023",
            "AC1027 seed 4 blocks plain 91E09DB86A15AF447EA549C4",
            "AC1027 seed 4 blocks content 288B66E78555E8C12035E79D",
            "AC1021 seed 1 text plain A8D7D9CD60E068AE7A036F5A",
            "AC1021 seed 1 text content A6870DE48E70892C13289EBB",
            "AC1021 seed 1 blocks plain D659CC30046527F4AA0DAD11",
            "AC1021 seed 1 blocks content 08A50E7AF714101FBBAD0AE0",
            "AC1021 seed 2 text plain 10D168154D500F91C86CF43F",
            "AC1021 seed 2 text content E7457C36681DD6BFCD8A611B",
            "AC1021 seed 2 blocks plain C93FBD8ED59E37FCA4DD1F7C",
            "AC1021 seed 2 blocks content DBAB17807961ADC813D8AE78",
            "AC1021 seed 3 text plain 74E90D743E6A32B5DE4778EA",
            "AC1021 seed 3 text content 69347B9A30CE96E1402AD12D",
            "AC1021 seed 3 blocks plain 4677EC5ECC68D58D4E98876A",
            "AC1021 seed 3 blocks content FF7D4E1146BEBF11FC32161A",
            "AC1021 seed 4 text plain 01AFEF3B32B93289FCD81305",
            "AC1021 seed 4 text content 0DB29AEDB95671C3595B072A",
            "AC1021 seed 4 blocks plain 88B0B1D035F0377AF394801C",
            "AC1021 seed 4 blocks content 137630FD589C10075E5C2B01",
            "AC1018 seed 1 text plain 9C6D91D6A54B8322BB0CFF0D",
            "AC1018 seed 1 text content 9C6D91D6A54B8322BB0CFF0D",
            "AC1018 seed 1 blocks plain BF3D858BF17BA4779D6D1C5C",
            "AC1018 seed 1 blocks content BF3D858BF17BA4779D6D1C5C",
            "AC1018 seed 2 text plain 7BB1E22CA4DD0CEEC06448FC",
            "AC1018 seed 2 text content 7BB1E22CA4DD0CEEC06448FC",
            "AC1018 seed 2 blocks plain DC6F31BD20E5131187B9CB97",
            "AC1018 seed 2 blocks content DC6F31BD20E5131187B9CB97",
            "AC1018 seed 3 text plain B87C2903C11C2E507FDDCF1E",
            "AC1018 seed 3 text content B87C2903C11C2E507FDDCF1E",
            "AC1018 seed 3 blocks plain 7B83688BE3E7A146AD81E95C",
            "AC1018 seed 3 blocks content 7B83688BE3E7A146AD81E95C",
            "AC1018 seed 4 text plain ABCD49901DBF0A2CFBECB946",
            "AC1018 seed 4 text content ABCD49901DBF0A2CFBECB946",
            "AC1018 seed 4 blocks plain E9756E32838797932175458F",
            "AC1018 seed 4 blocks content E9756E32838797932175458F",
        };

        [Fact]
        public void RunsOfEdits_WithHeightsAndWidthsSetAmongThem_SaveToTheBytesTheyDidBefore()
        {
            Assert.Equal(RunsBefore, DxfSpeed21Scenarios.Runs());
        }

        [Theory]
        [InlineData("AC1032", 3, false, false)]
        [InlineData("AC1032", 8, true, false)]
        [InlineData("AC1032", 14, false, true)]
        [InlineData("AC1032", 21, true, true)]
        [InlineData("AC1027", 6, true, false)]
        [InlineData("AC1027", 19, true, true)]
        [InlineData("AC1021", 5, true, false)]
        [InlineData("AC1021", 12, false, true)]
        [InlineData("AC1021", 17, true, true)]
        [InlineData("AC1018", 9, false, false)]
        [InlineData("AC1018", 22, false, true)]
        public void RunsOfEdits_WithHeightsAndWidthsSetAmongThem_MakeTheTextOfTheSameEditsOnARecordReadAnewEachTime(
            string version,
            int seed,
            bool content,
            bool blocks
        )
        {
            Assert.Equal(
                DxfSpeed21Scenarios.Run(version, seed, 60, true, 8, 6, content, blocks, false),
                DxfSpeed21Scenarios.Run(version, seed, 60, false, 8, 6, content, blocks, false)
            );
        }

        private static DxfDatabase Table931() => DxfSpeed18Scenarios.Table("AC1032", 49, 19, true, false);

        [Fact]
        public void HeightsAndWidthsSetBetweenEditsOf931Cells_AllocateLessThan250Megabytes()
        {
            // A height or a width set wrote the record whole and left the table to read it again for the next edit: 341 MB for
            // these ten rounds of six edits (151 MB now).
            long allocated = DxfSpeed21Scenarios.Allocated(Table931(), DxfSpeed21Scenarios.SetThenEdit);

            Assert.True(allocated < 250_000_000L, "edits allocated " + allocated);
        }

        [Fact]
        public void TwentyRowsPutInAndTakenOutOf931Cells_AllocateLessThan250Megabytes()
        {
            // The record was written whole for each row: 293 MB for these 40 edits (199 MB now, each cell that comes out as it was
            // copied from the bytes of the record).
            DxfDatabase db = Table931();
            long allocated = DxfSpeed21Scenarios.Allocated(db, DxfSpeed21Scenarios.RowsInAndOut);

            Assert.Equal(49, db.ModelSpace.OfType<DxfTable>().Single().NumRows);
            Assert.True(allocated < 250_000_000L, "rows allocated " + allocated);
        }

        [Fact]
        public void TwentyMergesAcrossACellHoldingAField_AllocateLessThan100Megabytes()
        {
            // The fields the cell let go of were looked for among the groups of every record of the file, a list of the groups
            // of each: 175 MB for these 20 merges (49 MB now).
            long allocated = DxfSpeed21Scenarios.Allocated(Table931(), DxfSpeed21Scenarios.MergesAcrossFields);

            Assert.True(allocated < 100_000_000L, "merges allocated " + allocated);
        }

        // A table of the drawing AutoCAD wrote, its cell B-12 holding the field given (a text field, its child below it), and
        // an XRECORD pointing at the text given where there is one.
        private static string WithField(string field, string child, string pointer) =>
            DxfDimensionDrawings
                .R2018.Replace(
                    "  0\nENDSEC\n  0\nEOF\n",
                    "  0\nFIELD\n  5\n"
                        + field
                        + "\n330\nF6\n100\nAcDbField\n  1\n_text\n  2\n%<\\_FldIdx 0>%\n 90\n1\n360\n"
                        + child
                        + "\n 97\n0\n"
                        + "  0\nFIELD\n  5\n"
                        + child
                        + "\n330\n"
                        + field
                        + "\n100\nAcDbField\n  1\nAcExpr\n  2\n\\AcExpr (1+2)\n 90\n0\n 97\n0\n"
                        + (
                            pointer == null
                                ? string.Empty
                                : "  0\nXRECORD\n  5\nFB2\n330\nA\n100\nAcDbXrecord\n280\n1\n340\n" + pointer + "\n"
                        )
                        + "  0\nENDSEC\n  0\nEOF\n"
                )
                .Replace(
                    " 92\n0\n301\nCELL_VALUE\n 93\n6\n 90\n4\n  1\nB-12\n",
                    " 92\n0\n344\n" + field + "\n301\nCELL_VALUE\n 93\n6\n 90\n4\n  1\nB-12\n"
                );

        private static bool Holds(string text, string handle) =>
            text.IndexOf("  0\nFIELD\n  5\n" + handle + "\n", StringComparison.Ordinal) >= 0;

        [Theory]
        [InlineData("FA1", "FA2", "FA1", true)]
        [InlineData("FA1", "FA2", "fa1", true)]
        [InlineData("FA1", "FA2", "Fa1", true)]
        [InlineData("FA1", "FA2", "0FA1", true)]
        [InlineData("FA1", "FA2", " FA1", true)]
        [InlineData("FA1", "FA2", "000fa1", true)]
        [InlineData("FA1", "FA2", "FA3", false)]
        [InlineData("FA1", "FA2", "FA10", false)]
        [InlineData("FA1", "FA2", "A1", false)]
        [InlineData("FA1", "FA2", null, false)]
        [InlineData("70001", "70002", "70001", true)]
        [InlineData("70001", "70002", "0070001", true)]
        [InlineData("70001", "70002", "70003", false)]
        [InlineData("70001", "70002", null, false)]
        [InlineData("7FF01", "7FF02", "7ff01", true)]
        [InlineData("7FF01", "7FF02", "7FF02", false)]
        public void AFieldACellLetsGo_IsLeftWhereARecordPointsAtItInAnyCaseOrWithZerosBefore(
            string field,
            string child,
            string pointer,
            bool kept
        )
        {
            DxfDatabase db = DxfDatabase.Parse(WithField(field, child, pointer));

            db.ModelSpace.OfType<DxfTable>().Single().SetTextString(2, 0, "x");

            Assert.Equal(kept, Holds(db.ToText(), field));
        }

        [Fact]
        public void ARowHeightSetTwice_AndAColumnWidthSet_LeaveTheRecordAsOneReadAnewGives()
        {
            DxfDatabase db = DxfSpeed18Scenarios.Table("AC1032", 8, 6, true, false);
            db.ModelSpace.OfType<DxfTable>().Single().SetTextHeight(0, 1, 2.0);
            DxfDatabase anew = DxfDatabase.Parse(db.ToText());

            foreach (DxfDatabase d in new[] { db, anew })
            {
                DxfTable table = d.ModelSpace.OfType<DxfTable>().Single();
                table.SetRowHeight(3, 21.0);
                table.SetRowHeight(3, 22.5);
                table.SetColumnWidth(2, 41.0);
                table.SetTextString(4, 1, "after");
                table.InsertRows(2, 8.0, 1);
            }

            DxfTable set = db.ModelSpace.OfType<DxfTable>().Single();
            Assert.Equal(22.5, set.RowHeight(4));
            Assert.Equal(41.0, set.ColumnWidth(2));
            Assert.Equal("after", set.GetTextString(5, 1, 0));
            Assert.Equal(anew.ToText(), db.ToText());
        }
    }
}
