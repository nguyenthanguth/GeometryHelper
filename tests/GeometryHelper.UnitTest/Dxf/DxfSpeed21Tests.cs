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
        // Pins updated when the *Active VPORT group 72 (circle zoom) became 1000.
        // AC1018 pins updated when R2000/R2004 table append padded group 177 as DxfVersionConverter/AutoCAD does (audit14 #42).
        private static readonly string[] RunsBefore =
        {
            "AC1032 seed 1 text plain 70C9AA00E653207696291FF6",
            "AC1032 seed 1 text content E95202CF071160E28CFBF3FD",
            "AC1032 seed 1 blocks plain DC57BBAD3223E7865ADA7401",
            "AC1032 seed 1 blocks content A179988256A3A33CED8DB319",
            "AC1032 seed 2 text plain A39031E35E8AFC345498C891",
            "AC1032 seed 2 text content 8DA35276E3B81E8B5C61D14F",
            "AC1032 seed 2 blocks plain 35521F3823ADFA533EFEF18C",
            "AC1032 seed 2 blocks content B78EB2E39647920D05A2A98E",
            "AC1032 seed 3 text plain 0F4036A36800263C5A6A90FD",
            "AC1032 seed 3 text content 78D1345484FCA90906130ED7",
            "AC1032 seed 3 blocks plain CE6A86B5053E79CF5B850313",
            "AC1032 seed 3 blocks content 4C46C88169FB5464EBBC19C9",
            "AC1032 seed 4 text plain DDD1240071CD8AF1D5DB87B8",
            "AC1032 seed 4 text content C8B16625EE21B145B9DDDDD8",
            "AC1032 seed 4 blocks plain 1363715FB801FCC3565BDB1F",
            "AC1032 seed 4 blocks content C49A42A6831DC4CB45ED71ED",
            "AC1027 seed 1 text plain A90EA5777CBCB327E20CAEA3",
            "AC1027 seed 1 text content 31C74C609F4991B9E614BEA8",
            "AC1027 seed 1 blocks plain 5314B84A5EA38AC986D90474",
            "AC1027 seed 1 blocks content 3841EBB85C41CA7B611A5CB4",
            "AC1027 seed 2 text plain D622D5813735C34A70CC1B19",
            "AC1027 seed 2 text content DD4F02E4F84D39EA3C16CD12",
            "AC1027 seed 2 blocks plain 29A06FBB7C30816BC74AEE34",
            "AC1027 seed 2 blocks content 0CD811B078083A4BD5997001",
            "AC1027 seed 3 text plain FFB48B865E6F838C39286302",
            "AC1027 seed 3 text content 0880BA5CE6EF0DD696AF62C2",
            "AC1027 seed 3 blocks plain 31A128AD5918D2EB8056C830",
            "AC1027 seed 3 blocks content 47EAA65FED8655BBB0D23CFC",
            "AC1027 seed 4 text plain D38B154DCFD81DF7C2DFBB99",
            "AC1027 seed 4 text content 30C1CF997F977FBE365639F4",
            "AC1027 seed 4 blocks plain 62AC92D8D2BB53C7B11CFD72",
            "AC1027 seed 4 blocks content ACD5A50FD144478A4BDAE1BE",
            "AC1021 seed 1 text plain EE358737C203BDD4392D2D96",
            "AC1021 seed 1 text content 5B08F07616B984C099C56B0B",
            "AC1021 seed 1 blocks plain AAE8A64438128BEDE210E9A6",
            "AC1021 seed 1 blocks content 7B2498F7D828F0D7A692FC11",
            "AC1021 seed 2 text plain 7F5821718912AEB6C68CC8C2",
            "AC1021 seed 2 text content 885C4E4F02D8456CCD93872D",
            "AC1021 seed 2 blocks plain 63C12905A591679AA8A3042F",
            "AC1021 seed 2 blocks content 608CAC8A395CD08A4609F892",
            "AC1021 seed 3 text plain 032F8654900EB93DBF0A8D38",
            "AC1021 seed 3 text content 06ACCB765D83A0E952E31DE6",
            "AC1021 seed 3 blocks plain E2DA27ACFA639C16B8743808",
            "AC1021 seed 3 blocks content 47FA9ACC51C0C51E58424697",
            "AC1021 seed 4 text plain 9599A712BF8D4FE2D566CAB7",
            "AC1021 seed 4 text content CA9183280F6EAA7C42A02AA5",
            "AC1021 seed 4 blocks plain 5E41EDC011A8050CA0EC2964",
            "AC1021 seed 4 blocks content 809731D466BB98AE3F3D8089",
            "AC1018 seed 1 text plain C5D979B4B2EAB61C3A3955B6",
            "AC1018 seed 1 text content C5D979B4B2EAB61C3A3955B6",
            "AC1018 seed 1 blocks plain 008E2D1F11696C87A32BCB87",
            "AC1018 seed 1 blocks content 008E2D1F11696C87A32BCB87",
            "AC1018 seed 2 text plain D8B80FE27DF30828894C45CB",
            "AC1018 seed 2 text content D8B80FE27DF30828894C45CB",
            "AC1018 seed 2 blocks plain 5506B8E4E5126BF1CF74538F",
            "AC1018 seed 2 blocks content 5506B8E4E5126BF1CF74538F",
            "AC1018 seed 3 text plain 77F2892CD14A218B488656C2",
            "AC1018 seed 3 text content 77F2892CD14A218B488656C2",
            "AC1018 seed 3 blocks plain 67273B42F4A65DF2FE5DE412",
            "AC1018 seed 3 blocks content 67273B42F4A65DF2FE5DE412",
            "AC1018 seed 4 text plain 3E01FA735567FE6D3880B3D0",
            "AC1018 seed 4 text content 3E01FA735567FE6D3880B3D0",
            "AC1018 seed 4 blocks plain 98C45441A269FEB39D3F24C9",
            "AC1018 seed 4 blocks content 98C45441A269FEB39D3F24C9",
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
