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
            "AC1032 seed 1 DB739FBD6B289326A308FCCF",
            "AC1032 seed 2 F6AA8A08311C00546F228569",
            "AC1032 seed 3 A817A520152426B87B299A0D",
            "AC1032 seed 4 9E79AD62F576DF65625515FB",
            "AC1032 seed 5 436273C034A5D6E6FBABD90B",
            "AC1032 seed 6 FD3B4EB8136E81D58B706FF3",
            "AC1032 seed 7 20CD28349EB72066011088AC",
            "AC1032 seed 8 831E03B2B3599606949C998F",
            "AC1027 seed 1 C4777340DDAE9A41509171A1",
            "AC1027 seed 2 8412DF127F198435D9B53F93",
            "AC1027 seed 3 886808B2BD471D8D178B47FE",
            "AC1027 seed 4 10F401213BDCE569E5B7EB5C",
            "AC1027 seed 5 04FA2D56F2D9906BD146B90A",
            "AC1027 seed 6 A5AE9835D04C28202160E3F1",
            "AC1027 seed 7 816BD4FBC4A88C6D5B1711CB",
            "AC1027 seed 8 70B1E80DEA30BF2F690A5FA5",
            "AC1021 seed 1 93D53E82ED975E56ED02E408",
            "AC1021 seed 2 8CE3B2D794271EBC752F84E4",
            "AC1021 seed 3 81ED436254A485E2CD1E7AB1",
            "AC1021 seed 4 CD638F42A941765902F9E721",
            "AC1021 seed 5 0FCFA17F7E573B06EA6DB921",
            "AC1021 seed 6 F6B9458B3D9845F9AF8A55DA",
            "AC1021 seed 7 1E3A7B78015CE5D9398259B4",
            "AC1021 seed 8 66893B40F2E23C663C44647B",
            "form 1 seed 1 A3620791F49F849FE230AE52",
            "form 1 seed 2 46C97383D4C76AE585B2EB63",
            "form 1 seed 3 6AC4F2B84A28C4EE069DFC79",
            "form 2 seed 1 8D8603661785A312FCC0D08D",
            "form 2 seed 2 C1821C59EC184E4A0F18CB80",
            "form 2 seed 3 525023A0693257EEFFC220DC",
            "form 3 seed 1 206442A9EA86781881068AB9",
            "form 3 seed 2 2B736BCB8BD6ECC6A8BDF94C",
            "form 3 seed 3 02B50C79C92135196E737E29",
            "form 4 seed 1 1B14BD70D4F2992A77E8D3DD",
            "form 4 seed 2 AC427F2397DBF208B67CDEAB",
            "form 4 seed 3 330D6E8C6EEA360075A35F87",
            "form 5 seed 1 3E55E9EC984758FEC2BA0D67",
            "form 5 seed 2 F2078597947CA16835949D5F",
            "form 5 seed 3 0D764C487F08F772246DE379",
            "form 6 seed 1 3E55E9EC984758FEC2BA0D67",
            "form 6 seed 2 18A88F957F07926DAF77E98D",
            "form 6 seed 3 0D764C487F08F772246DE379",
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
