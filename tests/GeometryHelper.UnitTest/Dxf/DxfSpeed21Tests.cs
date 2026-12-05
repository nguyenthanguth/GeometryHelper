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
            "AC1032 seed 1 text plain EF453C9306574E73B590B58B",
            "AC1032 seed 1 text content 61844F82927B81355C2FE119",
            "AC1032 seed 1 blocks plain B0A0FD187A7C3202B46BBD8E",
            "AC1032 seed 1 blocks content 6C803146A72ACE661774A36A",
            "AC1032 seed 2 text plain 1E991CB08B426D5C5AA35B0D",
            "AC1032 seed 2 text content E6B679B94D4A5BA79812A022",
            "AC1032 seed 2 blocks plain C464808BA266FD915D118214",
            "AC1032 seed 2 blocks content 99074A5490DB58C1D2AF0358",
            "AC1032 seed 3 text plain BBC0D9672695ADF1CCEA92C3",
            "AC1032 seed 3 text content 855F0ECDBE82562EB92887B8",
            "AC1032 seed 3 blocks plain A77742801DCE4DB55327B39A",
            "AC1032 seed 3 blocks content 349EB836117E98BCE95C3604",
            "AC1032 seed 4 text plain CA35984D110B8A2D5A059D9E",
            "AC1032 seed 4 text content F82CA7678A5F2C23F8821BE3",
            "AC1032 seed 4 blocks plain 86E1DB0D3A5D1AC686B602A3",
            "AC1032 seed 4 blocks content 1070B9960EC63A910887BDFC",
            "AC1027 seed 1 text plain 069ADB48084FEF5FE767A030",
            "AC1027 seed 1 text content 0C789F992514DAC42D47C090",
            "AC1027 seed 1 blocks plain CFC3DE11A733C445B3063755",
            "AC1027 seed 1 blocks content B22E72F158627DA4415CA929",
            "AC1027 seed 2 text plain CE23D9430AD94743011DC566",
            "AC1027 seed 2 text content 607C27E6BF12B9459E5BB4D4",
            "AC1027 seed 2 blocks plain F3014C51ECA6FCACECCBB0F5",
            "AC1027 seed 2 blocks content DAAF84A89F0327C3C12E67E5",
            "AC1027 seed 3 text plain C446A0B22EA13A23FEA957DD",
            "AC1027 seed 3 text content E940707B0BA156A22DA6006E",
            "AC1027 seed 3 blocks plain DC97D621D8857BF073ADB49D",
            "AC1027 seed 3 blocks content 9A8AD50230BEB1B51D70B5E0",
            "AC1027 seed 4 text plain CA252896EEDBD7844F6CB267",
            "AC1027 seed 4 text content C1B4C4CBE2A0E04A5700BC8D",
            "AC1027 seed 4 blocks plain 3E636954F0B7629714366299",
            "AC1027 seed 4 blocks content 8B2B8113D869B04D7CADE613",
            "AC1021 seed 1 text plain 5D030C396C5BC763A9F18A0F",
            "AC1021 seed 1 text content E9D0EAC0F04C0A7D0A904A5A",
            "AC1021 seed 1 blocks plain D408AB7D8D35C67B68B6ACF4",
            "AC1021 seed 1 blocks content 460F9BCDFE9944226E809157",
            "AC1021 seed 2 text plain 1474127A9AFB99FD1C1975F0",
            "AC1021 seed 2 text content 43160BE3334345F81C72D288",
            "AC1021 seed 2 blocks plain CE0EC9E71FC3412D9E594647",
            "AC1021 seed 2 blocks content 4DB7366052EB1012DD589BAC",
            "AC1021 seed 3 text plain B65FEE291AAF25FAA2182170",
            "AC1021 seed 3 text content 045F0630A6125E5921DE2090",
            "AC1021 seed 3 blocks plain B87772BD12372EDBEE0070AC",
            "AC1021 seed 3 blocks content 59382A2662CEC15386E0A03B",
            "AC1021 seed 4 text plain D563FA87D14BB7A835C6537A",
            "AC1021 seed 4 text content BE58739EB76B7B818D0AB511",
            "AC1021 seed 4 blocks plain D78F52A4CAB843C5AC5E6945",
            "AC1021 seed 4 blocks content 35153C7C145D04FF57DC7331",
            "AC1018 seed 1 text plain D321430CA54C8439A1EAB94A",
            "AC1018 seed 1 text content D321430CA54C8439A1EAB94A",
            "AC1018 seed 1 blocks plain DC391160C16453E6939327F8",
            "AC1018 seed 1 blocks content DC391160C16453E6939327F8",
            "AC1018 seed 2 text plain ADDF6496CFEF65CFB956C975",
            "AC1018 seed 2 text content ADDF6496CFEF65CFB956C975",
            "AC1018 seed 2 blocks plain 788EA046C8DEDF10D2B41896",
            "AC1018 seed 2 blocks content 788EA046C8DEDF10D2B41896",
            "AC1018 seed 3 text plain C39306023C76E04E47C79538",
            "AC1018 seed 3 text content C39306023C76E04E47C79538",
            "AC1018 seed 3 blocks plain 8FA5187C6F5AD48C0AAC5E30",
            "AC1018 seed 3 blocks content 8FA5187C6F5AD48C0AAC5E30",
            "AC1018 seed 4 text plain 086F55A78DB090BEA99AD647",
            "AC1018 seed 4 text content 086F55A78DB090BEA99AD647",
            "AC1018 seed 4 blocks plain 1DBE30C681CCEE4B847DF261",
            "AC1018 seed 4 blocks content 1DBE30C681CCEE4B847DF261",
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
