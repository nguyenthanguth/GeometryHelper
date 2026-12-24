using System.Linq;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The work of tables12: the first data link put into a table read from a file reading its TABLECONTENT for the links from
    /// the bytes of the cells it keeps, making the strings of the markers alone; the links read of it kept while its record
    /// stands, so that a height or a text set in the table's own record does not read it again; the kinds of the rows read of
    /// the rows the table keeps of its TABLECONTENT, not of the bytes of its record. The saved bytes and what the table says are
    /// held to what the library gave before, the speed to what it allocates, which does not vary with the machine as a time
    /// does.
    /// </summary>
    public class DxfSpeed29Tests
    {
        // The SHA-256 (24 hex) of what each run of 100 edits saves and says, as the library gave it before the work of tables12.
        // Pins updated when the *Active VPORT group 72 (circle zoom) became 1000 and when adding a DxfTableStyle began listing TABLESTYLE in CLASSES.
        private static readonly string[] RunsBefore =
        {
            "AC1032 seed 1 A8DCF27905262B31DD054DCE",
            "AC1032 seed 2 5BBCEB55E4F25A78AC6730B9",
            "AC1032 seed 3 9AD5AEA08D7E13CFC3260683",
            "AC1032 seed 4 AB6C12264B8A24FEB09EB99F",
            "AC1032 seed 5 C328442380E35319DFD76D85",
            "AC1032 seed 6 BD3DD8A35F05B9A2AFB391D3",
            "AC1032 seed 7 EB435298C2682B414F987021",
            "AC1032 seed 8 3A869F3FD47F732BBEE238A1",
            "AC1027 seed 1 FEDFA6E3D180BFCA0F71504C",
            "AC1027 seed 2 2BEB8758848E0DD36B4029E2",
            "AC1027 seed 3 4695739F72E0CDD0192A22C0",
            "AC1027 seed 4 55260B617A68FE55ACF1C525",
            "AC1027 seed 5 053B26F65AE0FA7E4645C242",
            "AC1027 seed 6 EE2F81C460AF1E20303E549A",
            "AC1027 seed 7 0A8DAB6F9908970AA05DFB6F",
            "AC1027 seed 8 8A8909A4097CC78104D796B9",
            "AC1021 seed 1 A95EA75663A37FBB97A9F782",
            "AC1021 seed 2 579E081FCA44CCA5548667CD",
            "AC1021 seed 3 B039721D3C1FF90668C3D9FA",
            "AC1021 seed 4 6A193BC6D34C11E032CF0A2E",
            "AC1021 seed 5 764D58219BD5BE31077BD874",
            "AC1021 seed 6 1CE321BE2B3E201619EFE8D1",
            "AC1021 seed 7 EF90238E1FE9D9ACBB5F88C3",
            "AC1021 seed 8 3D4E3430355CE204A7F098D3",
            "form 1 seed 1 D3309494C2DD39C57C03D29C",
            "form 1 seed 2 97AE229687A86FEDCBAB7DCD",
            "form 1 seed 3 52608A16831CEBC48746A090",
            "form 2 seed 1 FF196EDC744A879EADA63A20",
            "form 2 seed 2 6EC82A3827F2394E20D6D3D5",
            "form 2 seed 3 0A37A1B050B7878AB2CCD7B0",
            "form 3 seed 1 F32452F25BCA6578703FC346",
            "form 3 seed 2 33E83A5A6C5D8A8FD6010F58",
            "form 3 seed 3 BC955A45EA394DD8628134E7",
            "form 4 seed 1 B2D94669BBF99E8401BE9E19",
            "form 4 seed 2 3964C53623DB838BA10538ED",
            "form 4 seed 3 D9A7FC3494CE0034E24B2823",
            "form 5 seed 1 24437593660179F30BE524A0",
            "form 5 seed 2 F2444D2E9AB6160D71E5CEDA",
            "form 5 seed 3 316CEEB7BD32F51F6A94273F",
            "form 6 seed 1 24437593660179F30BE524A0",
            "form 6 seed 2 BF7B7D2DE668B039840722AB",
            "form 6 seed 3 316CEEB7BD32F51F6A94273F",
        };

        [Fact]
        public void RunsOfEdits_AmongLinksHeightsAndRowsAtTheTop_SaveAndSayWhatTheyDidBefore()
        {
            Assert.Equal(RunsBefore, DxfSpeed29Scenarios.Runs());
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
        public void WhatATableSaysOfItsLinksAndRows_AfterEachEditOfARun_IsWhatATableReadAnewFromItsTextSays(
            string version,
            int seed,
            int form
        )
        {
            // The form is how the TABLECONTENT stands in the file: as the library writes it, with a comment among its groups,
            // with extended data after, with carriage returns, with its codes not padded, with an escape in a text, and with a
            // letter beyond ASCII in one. A table read anew has nothing kept of its TABLECONTENT, so that what is kept of it
            // between two questions of the table edited is found stale where the two differ.
            Assert.Equal(string.Empty, DxfSpeed29Scenarios.Mismatches(version, seed, 60, 9, 6, form));
        }

        [Fact]
        public void TheFirstLink_PutIntoATableOf1800CellsReadFromAFile_AllocatesLessThan24Megabytes()
        {
            // The links of the TABLECONTENT were read from the groups of every cell, 150 000 strings of them, to put the first link
            // in: 31.0 MB on .NET Framework 4.8 (18.3 MB now, the groups of the cells that are not changed left in their bytes).
            long allocated = DxfSpeed25Scenarios.Allocated(DxfSpeed29Scenarios.FirstLink, false);

            Assert.True(allocated < 24_000_000L, "first link allocated " + allocated);
        }

        [Fact]
        public void TwentyHeightsSetEachFollowedByWhatTheTableSaysOfItsLinks_OfATableOf1800Cells_AllocateLessThan100Megabytes()
        {
            // What the table said of its links was read again from the TABLECONTENT after each height set, though the height is in
            // the table's own record: 336.3 MB for these 20 heights and 40 questions, of which the heights are 41 MB (59.6 MB now,
            // the TABLECONTENT read for its links once).
            long allocated = DxfSpeed25Scenarios.Allocated(DxfSpeed29Scenarios.HeightsThenAsked, false);

            Assert.True(allocated < 100_000_000L, "heights and questions allocated " + allocated);
        }

        [Fact]
        public void ALinkPutIn_ThenAHeightSetAndARowAboveItTakenOut_IsOnTheCellsItMovedTo()
        {
            DxfDatabase db = DxfSpeed25Scenarios.Table("AC1032", 20, 5);
            DxfTable table = db.ModelSpace.OfType<DxfTable>().Single();
            var link = (DxfDataLink)db.GetObject("FFF01");
            table.SetDataLink(new DxfCellRange(4, 1, 5, 2), link);

            table.SetRowHeight(7, 12.0);

            Assert.Same(link, table.GetDataLink(5, 2));
            Assert.Equal(new DxfCellRange(4, 1, 5, 2), table.GetDataLinkRange(5, 1));

            table.DeleteRows(1, 1);

            Assert.True(table.IsLinked(3, 1));
            Assert.Same(link, table.GetDataLink(4, 2));
            Assert.Equal(new DxfCellRange(3, 1, 4, 2), table.GetDataLinkRange(4, 1));
        }
    }
}
