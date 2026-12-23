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
            "AC1032 seed 1 F3926F7E7C92176F25E39F40",
            "AC1032 seed 2 0D7108FEBDD2A4B975B6643B",
            "AC1032 seed 3 142C06D7ECA6A9507CF3C914",
            "AC1032 seed 4 FBBC7E69FA76D362CEA6EB80",
            "AC1032 seed 5 B96BC827C2460D6928B60CCC",
            "AC1032 seed 6 91F0E14176F96130844751DA",
            "AC1032 seed 7 CDE77F92E3582DDBE8BD374C",
            "AC1032 seed 8 CEF96BCCB115972C05B311FA",
            "AC1027 seed 1 756B1C317958ECD5D8F56F02",
            "AC1027 seed 2 B1FFBE0D3CAEC76FD78C1B4D",
            "AC1027 seed 3 A62DB7D063E0CF741775130B",
            "AC1027 seed 4 09CDF093A8E405B684A9FC79",
            "AC1027 seed 5 8E9841BD81DD7471E903F11E",
            "AC1027 seed 6 5CE621AC3F90F57920848E6F",
            "AC1027 seed 7 AFB547E5C2958B054DBF0F3E",
            "AC1027 seed 8 2D3C0751E3BD62F88CA4003F",
            "AC1021 seed 1 B87144CF2013E553BC67509E",
            "AC1021 seed 2 2E6893929AA190139EABAA0A",
            "AC1021 seed 3 9CBE515F251939F9896BBC82",
            "AC1021 seed 4 0CB8D144F587EA06B4E91D39",
            "AC1021 seed 5 9B66C829B0793F31D3C9559F",
            "AC1021 seed 6 A9C5274D3491059A2898CCE7",
            "AC1021 seed 7 C6ABDE430AB54B6BD6F8D2EC",
            "AC1021 seed 8 24C1EDF3316398DD37A6D26E",
            "form 1 seed 1 B6EDCEE0B86EA95F84CE7C15",
            "form 1 seed 2 CC02AF3B452079A1076CE43E",
            "form 1 seed 3 34BDD329B4AB3ADB5B77EF24",
            "form 2 seed 1 ACA24234119CF40FBC923F58",
            "form 2 seed 2 6B1D47AB5A8AC631E571942B",
            "form 2 seed 3 940526529D3400BC85BCFD09",
            "form 3 seed 1 945CB55CDC2CE04420863ABA",
            "form 3 seed 2 0B1905C0DFC34E1D310AB76A",
            "form 3 seed 3 7F3CA7BEE8BA6640BAAF9742",
            "form 4 seed 1 D927068A69F5AC765543DB2C",
            "form 4 seed 2 005A3FF35F4B7C69635A5E4C",
            "form 4 seed 3 7C2DF35DE90D904A6797AFFE",
            "form 5 seed 1 3F59B1662576DAFA1C59CC9C",
            "form 5 seed 2 A2773DEFEA81F82BFAA37792",
            "form 5 seed 3 46BEC2A779B941D8B02BCF83",
            "form 6 seed 1 3F59B1662576DAFA1C59CC9C",
            "form 6 seed 2 4807398D65570BD7EC27C59E",
            "form 6 seed 3 46BEC2A779B941D8B02BCF83",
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
