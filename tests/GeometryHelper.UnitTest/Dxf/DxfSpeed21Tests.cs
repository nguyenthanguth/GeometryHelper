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
            "AC1032 seed 1 text plain 9F8516E95D5679D486F8A790",
            "AC1032 seed 1 text content EE4700EB5BCB5BC1A18AE306",
            "AC1032 seed 1 blocks plain E1BAB8CCF80FE63B5828A04C",
            "AC1032 seed 1 blocks content 21D9CB6D928111648AC313EE",
            "AC1032 seed 2 text plain 6EF16E873EAD786EF220FD72",
            "AC1032 seed 2 text content 02416CE903EF7B2948E8889A",
            "AC1032 seed 2 blocks plain 680757A6D264A1316F7E46B2",
            "AC1032 seed 2 blocks content 3B4E0300BCCFA0591BA8C8B0",
            "AC1032 seed 3 text plain C248594C791347A4BF081D73",
            "AC1032 seed 3 text content 1F0E0BB838FF90C3CDF75CC6",
            "AC1032 seed 3 blocks plain 4078C58C020F1843C6EB8EBA",
            "AC1032 seed 3 blocks content 047994D8A2328E0C3642F246",
            "AC1032 seed 4 text plain 97E78E3321686A596F02DA07",
            "AC1032 seed 4 text content E646CEE455F6976E77A17A0F",
            "AC1032 seed 4 blocks plain 2F6CFA883CCEAD9DCE55C37E",
            "AC1032 seed 4 blocks content 6160C369DF9E9F716FC06F9C",
            "AC1027 seed 1 text plain 98F338DA684067DABDCB5A4A",
            "AC1027 seed 1 text content CA210F598F14F0C1EE623A3A",
            "AC1027 seed 1 blocks plain 4CCAF8DFD55ABF2B7455A32C",
            "AC1027 seed 1 blocks content 5509539D74F87ED99043DC96",
            "AC1027 seed 2 text plain 015F37DF29E9D11008C658D0",
            "AC1027 seed 2 text content E05B2D7ED27FE40137D7E478",
            "AC1027 seed 2 blocks plain 14FEC85DA87CC2333AB1033D",
            "AC1027 seed 2 blocks content 7E2CE32AEA4133EE93116190",
            "AC1027 seed 3 text plain 8368C3E372EA622BF6CDFA79",
            "AC1027 seed 3 text content C7B94288E93FF1C2D6B652BC",
            "AC1027 seed 3 blocks plain 30EE68289A53B1072D0A25B1",
            "AC1027 seed 3 blocks content F1170313496FC572394B0360",
            "AC1027 seed 4 text plain C95D998630B7489413E18F47",
            "AC1027 seed 4 text content 8A1839A1347D549F6C81BC10",
            "AC1027 seed 4 blocks plain 0100C5360E41E4D5188B3153",
            "AC1027 seed 4 blocks content EA74BFD97534EB7B5F2D9B60",
            "AC1021 seed 1 text plain A62415AE3B021FD9CA617750",
            "AC1021 seed 1 text content 03AE0CEAF74596684C82AF76",
            "AC1021 seed 1 blocks plain 1F87099AB380B269CB901779",
            "AC1021 seed 1 blocks content 60A9ACABE8831F4B15291F3F",
            "AC1021 seed 2 text plain 46B5AAE1D3A12F723D802D8B",
            "AC1021 seed 2 text content 48B1F94BAA6875C98FC9EC7E",
            "AC1021 seed 2 blocks plain CD65E00A27BCCC883B39E248",
            "AC1021 seed 2 blocks content E6D1A7B5BF09C59D386AD9DB",
            "AC1021 seed 3 text plain 89A1F8BEB1C2E3DF711D2ADA",
            "AC1021 seed 3 text content 8185ED7A407D5B654F89D51A",
            "AC1021 seed 3 blocks plain 1513AD7DB9323B73405BDA3D",
            "AC1021 seed 3 blocks content 613440847CA30428DEB96760",
            "AC1021 seed 4 text plain 86B2C24C2B10DAB4E9CDB8FD",
            "AC1021 seed 4 text content 4667E68DB2CFB178773564A3",
            "AC1021 seed 4 blocks plain 4B56EABE1D6C53EE3316A686",
            "AC1021 seed 4 blocks content FBFE3A429FD2FCCC5403B1E8",
            "AC1018 seed 1 text plain F36827046B8944000CD211B5",
            "AC1018 seed 1 text content F36827046B8944000CD211B5",
            "AC1018 seed 1 blocks plain 7CC960D482562439C84CDDBE",
            "AC1018 seed 1 blocks content 7CC960D482562439C84CDDBE",
            "AC1018 seed 2 text plain 404CED7A95BEFDD1001B576D",
            "AC1018 seed 2 text content 404CED7A95BEFDD1001B576D",
            "AC1018 seed 2 blocks plain 909AE0C8ADB485409D3253AA",
            "AC1018 seed 2 blocks content 909AE0C8ADB485409D3253AA",
            "AC1018 seed 3 text plain 2A76A764108CF498042FA568",
            "AC1018 seed 3 text content 2A76A764108CF498042FA568",
            "AC1018 seed 3 blocks plain 3D9E44D3FDE4404C5AADB43D",
            "AC1018 seed 3 blocks content 3D9E44D3FDE4404C5AADB43D",
            "AC1018 seed 4 text plain 433ADA4726F091B61E3D3EEA",
            "AC1018 seed 4 text content 433ADA4726F091B61E3D3EEA",
            "AC1018 seed 4 blocks plain 39C996D07548CFE6D2B95AA4",
            "AC1018 seed 4 blocks content 39C996D07548CFE6D2B95AA4",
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
