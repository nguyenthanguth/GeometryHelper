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
        // Pins updated when the *Active VPORT group 72 (circle zoom) became 1000.
        private static readonly string[] RunsBefore =
        {
            "AC1032 seed 1 7B4EA7315AB23EE3250662EC",
            "AC1032 seed 2 646DB2FBEF6FF88909BD62B0",
            "AC1032 seed 3 CC78E2BA67FADD1579BE1B3A",
            "AC1032 seed 4 44E71705A5D6076E513B45E2",
            "AC1032 seed 5 4F5D58164AFA5BF5983B3353",
            "AC1032 seed 6 6AD6AA00AB2619FD72E773F4",
            "AC1032 seed 7 861A9A1ABCFFCD54EC7B88AA",
            "AC1032 seed 8 520790A82A9A44BFD605ACA5",
            "AC1027 seed 1 CEEDB14B6AC295F34E9512B3",
            "AC1027 seed 2 5CDA7EF8F4DD9A347751CF0E",
            "AC1027 seed 3 DD47655C112F240D9DDE828C",
            "AC1027 seed 4 CC248F1ECFBC66B6DF841291",
            "AC1027 seed 5 BB87BD545D6E74683CB8BA1E",
            "AC1027 seed 6 856B840A07BC474C9A6E6601",
            "AC1027 seed 7 D56695790B43AB0F0069B7F2",
            "AC1027 seed 8 91587091D8AD8749A1DDCC6C",
            "AC1021 seed 1 F1B7617E86906D36316F8FFE",
            "AC1021 seed 2 C5407DDFA2BF86DEC96ABF9D",
            "AC1021 seed 3 AEF314C31DF09D2BAA798801",
            "AC1021 seed 4 88FB5E26F543F04CFAD0BD32",
            "AC1021 seed 5 E35A12F440878A08776BB8C4",
            "AC1021 seed 6 1A9EFA69A87FEDA80C9755E4",
            "AC1021 seed 7 6CD2CF78B300EE1717440592",
            "AC1021 seed 8 7D2E97089435F9632DA19129",
            "form 1 seed 1 FF9178C18CF3B54EFBE599A3",
            "form 1 seed 2 5E03FB1F57C8832DE725B5EA",
            "form 1 seed 3 E8CC1934FFFF05ADA1DDED19",
            "form 2 seed 1 7D72C40843536538AB3B67DB",
            "form 2 seed 2 AF2DF94A254AA063CCA986B5",
            "form 2 seed 3 D319AD226F4A5E54192B294F",
            "form 3 seed 1 0073999DE22C83F76B3B0FDA",
            "form 3 seed 2 7875E1267656C73A49875CF6",
            "form 3 seed 3 6A8288D0383620DD2E4A1D3E",
            "form 4 seed 1 6462A8C5D4997A921CCEE410",
            "form 4 seed 2 6DFD8F4FD770B48AB72DAD34",
            "form 4 seed 3 B94C68F8CF9CB632DAC09B71",
            "form 5 seed 1 C945A2F6B1DF811CAA4330B1",
            "form 5 seed 2 E780E4FAF052C897BAB7A1CA",
            "form 5 seed 3 614929771E5D5C18522878E7",
            "form 6 seed 1 C945A2F6B1DF811CAA4330B1",
            "form 6 seed 2 261A74465DF77E32A407CBE7",
            "form 6 seed 3 614929771E5D5C18522878E7",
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
