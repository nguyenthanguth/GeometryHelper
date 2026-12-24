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
            "AC1032 seed 1 text plain 4C870FF9DAB4DE6D82549882",
            "AC1032 seed 1 text content 1D1EBF82C35025D4F5E14687",
            "AC1032 seed 1 blocks plain 0517320835015DE0839F737D",
            "AC1032 seed 1 blocks content 71B964699D3AB719FC29ABD8",
            "AC1032 seed 2 text plain 27E6F300FAE17FF556CD0D50",
            "AC1032 seed 2 text content B00B859F8E2896D7C49B8204",
            "AC1032 seed 2 blocks plain 187447CB6EE01CFC20428E69",
            "AC1032 seed 2 blocks content E177AB038873095C128DE258",
            "AC1032 seed 3 text plain DFB5E36EE6E954A58C533DC4",
            "AC1032 seed 3 text content 5DDAA69D80A292229059E31A",
            "AC1032 seed 3 blocks plain 559168DF9745A46EB83CD719",
            "AC1032 seed 3 blocks content F58B01512F91715C96E50B33",
            "AC1032 seed 4 text plain FDFD273953D4A8611F2E000A",
            "AC1032 seed 4 text content 917DD67C32FE6B95BB409EFB",
            "AC1032 seed 4 blocks plain ECE8CF2915A2AC7D3E60C8F3",
            "AC1032 seed 4 blocks content F5E266673C897BB0F9934541",
            "AC1027 seed 1 text plain 8EB41411842166CE94F85701",
            "AC1027 seed 1 text content D88A2E13E49650C89716489D",
            "AC1027 seed 1 blocks plain 90A1C5F511E121F1219E8EAA",
            "AC1027 seed 1 blocks content 54DBF3228D8F4E6316EB3341",
            "AC1027 seed 2 text plain 28A95E73E522FD920E132E4A",
            "AC1027 seed 2 text content 6A3C68E67CF1857D6028E765",
            "AC1027 seed 2 blocks plain 916413D3029073D7DE8357A2",
            "AC1027 seed 2 blocks content F74020D1C0857C8FED1C4D3E",
            "AC1027 seed 3 text plain 6E48514753CF78E531E06ECD",
            "AC1027 seed 3 text content 0FD9CEF28368BC6659173291",
            "AC1027 seed 3 blocks plain DE7033DE81967BBEFE5C0E9D",
            "AC1027 seed 3 blocks content D8AA7F81AC32D360C5275797",
            "AC1027 seed 4 text plain 77CE105B82BEB12375472AEF",
            "AC1027 seed 4 text content D61B141E6C94A5153CB62ABE",
            "AC1027 seed 4 blocks plain A42ED28F7FF382786FFC323F",
            "AC1027 seed 4 blocks content 565977BD9991B32946A41816",
            "AC1021 seed 1 text plain FA556AA2EEFBED044EC9F80B",
            "AC1021 seed 1 text content 7A146EFA09F3D91B25A60122",
            "AC1021 seed 1 blocks plain 0A907F33A8D4629555A5E706",
            "AC1021 seed 1 blocks content 8877098D4606AF9FD8857CE0",
            "AC1021 seed 2 text plain A44D3E30218271FA57910D06",
            "AC1021 seed 2 text content C1CEA96EBA189C1E97533D02",
            "AC1021 seed 2 blocks plain EA874B1D19C2A06035A8455B",
            "AC1021 seed 2 blocks content E6B6BD31B4025653D2F38D9B",
            "AC1021 seed 3 text plain 455F21BCDEC111DA53FAA439",
            "AC1021 seed 3 text content B84DB3C939EDB2AD4024F2BC",
            "AC1021 seed 3 blocks plain 99BF09BB9EA14282E94D9CDA",
            "AC1021 seed 3 blocks content 0CB932B44B900DE17B6282CB",
            "AC1021 seed 4 text plain 5C691D0B2353B50A1756BD32",
            "AC1021 seed 4 text content 8DEC04C75DD724E3C2E9F680",
            "AC1021 seed 4 blocks plain F78F2FCB91D4580C22EA447C",
            "AC1021 seed 4 blocks content FDE756ACF3347155286F850B",
            "AC1018 seed 1 text plain 3BD107C7B8A6CF0878FED001",
            "AC1018 seed 1 text content 3BD107C7B8A6CF0878FED001",
            "AC1018 seed 1 blocks plain BCE6733B357849898A58D54D",
            "AC1018 seed 1 blocks content BCE6733B357849898A58D54D",
            "AC1018 seed 2 text plain 5CAAD2881442D13CB80C745D",
            "AC1018 seed 2 text content 5CAAD2881442D13CB80C745D",
            "AC1018 seed 2 blocks plain 30763B0352B4A977C76E8336",
            "AC1018 seed 2 blocks content 30763B0352B4A977C76E8336",
            "AC1018 seed 3 text plain 76A6CD060BFB7EE97B79FB01",
            "AC1018 seed 3 text content 76A6CD060BFB7EE97B79FB01",
            "AC1018 seed 3 blocks plain 3969D2D137A7ABA3E22DC675",
            "AC1018 seed 3 blocks content 3969D2D137A7ABA3E22DC675",
            "AC1018 seed 4 text plain 0103FBE33AE380DAD2361B06",
            "AC1018 seed 4 text content 0103FBE33AE380DAD2361B06",
            "AC1018 seed 4 blocks plain C4D3EC848E9BCBA0473FF567",
            "AC1018 seed 4 blocks content C4D3EC848E9BCBA0473FF567",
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
