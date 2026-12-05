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
            "AC1032 seed 1 C68235325FB55493E82A9F55",
            "AC1032 seed 2 2FD9EEE9D143A620E75A08A5",
            "AC1032 seed 3 412982E5CE2F38AFAD25602D",
            "AC1032 seed 4 BC35D04A5475ABDA375B0D65",
            "AC1032 seed 5 1F12119B84E25A63F351D027",
            "AC1032 seed 6 BB3FFD2C630DC8A2BAA28E48",
            "AC1032 seed 7 84E2D88D7F1B5E960CE27CE0",
            "AC1032 seed 8 7CA236F5C29E16F391FA9488",
            "AC1027 seed 1 79D2A605F2BFF7FD9AF5A0EE",
            "AC1027 seed 2 B7C230FCB97028FE0431E521",
            "AC1027 seed 3 AD8BF8238C97495D48556F19",
            "AC1027 seed 4 201817F0C13486A8E68EF2A9",
            "AC1027 seed 5 85B5A0D9AA69FCFF9B41E45F",
            "AC1027 seed 6 B00A3FEB05A32E1C5200D14F",
            "AC1027 seed 7 90E61EFAB9650770085268B4",
            "AC1027 seed 8 365E458D3D82B5F26ECAC5B6",
            "AC1021 seed 1 CA924E528C474668930F0D52",
            "AC1021 seed 2 8FC51C3670565DC09C2C6481",
            "AC1021 seed 3 003E962BB5B7C45B6ABA5B71",
            "AC1021 seed 4 B1E36377442374C2032FBC61",
            "AC1021 seed 5 0DDCE66E30F3E047E76D06BC",
            "AC1021 seed 6 F82E1ACA0990FF8B39A87765",
            "AC1021 seed 7 F89B5D5B7A97286DB59D613E",
            "AC1021 seed 8 048CC2CA335B2C4B6B55D83C",
            "form 1 seed 1 A072FE5939996A20A0A2F924",
            "form 1 seed 2 8A02A9CCC8AF56AC453B5EA0",
            "form 1 seed 3 C9174127325ABC92FC2203AA",
            "form 2 seed 1 4CA6E1C00CA83EFFF22AC2D8",
            "form 2 seed 2 0E4CB04AC595B5A793BD4514",
            "form 2 seed 3 97DFE5D4E70B702DC84E9DAA",
            "form 3 seed 1 6A04C06A0BBFCEF31B3E7CA0",
            "form 3 seed 2 7D89A761B2FAABAEA8EB27F9",
            "form 3 seed 3 DAE9D08F3BB882E94C8043B5",
            "form 4 seed 1 398059BAC1CFD81C3D212283",
            "form 4 seed 2 1381A1080D227485AF32A712",
            "form 4 seed 3 96E95B0CC7066BA631C8D56C",
            "form 5 seed 1 446AB750D91E5498CD1B2F57",
            "form 5 seed 2 D6CA1725F56D5F2506C5F527",
            "form 5 seed 3 E5F413EDFF653DD5DC9462A9",
            "form 6 seed 1 446AB750D91E5498CD1B2F57",
            "form 6 seed 2 C562B0C3B636B272202BD124",
            "form 6 seed 3 E5F413EDFF653DD5DC9462A9",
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
