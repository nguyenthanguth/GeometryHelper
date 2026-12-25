using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// The lines of the rows of a table against AutoCAD 2021, which saved each of these drawings as a DWG and wrote the DXF of
    /// it, of a table of five rows and four columns made here: trows, its data rows red, the bottom of one cell and the left of
    /// another hidden; tkinds, the header's lines blue and the data's of 0.50; ttitle, a title given red borders of 0.50; tspan,
    /// red borders on a merged range of three rows; tright, a table style whose data rows have a right line unlike the one
    /// inside across, and cells that override one property of them.
    /// </summary>
    public class DwgTableLinesOfRowsTests
    {
        private static readonly string[] None = new string[0];

        private static DxfColor Aci(int index) => DxfColor.FromColorIndex(DxfColorMethod.ByAci, (short)index);

        private static DxfTable Single(DxfDatabase db) => db.ModelSpace.OfType<DxfTable>().Single();

        private static byte[] Written(DxfDatabase db, string version)
        {
            using (var stream = new MemoryStream())
            {
                DwgWriter.Write(db, stream, version);
                return stream.ToArray();
            }
        }

        private static DxfDatabase Reread(DxfDatabase db, string version = "AC1032")
        {
            using (var stream = new MemoryStream(Written(db, version)))
            {
                return DwgReader.Open(stream);
            }
        }

        private static DxfDatabase Fixture(string name)
        {
            using (var stream = new MemoryStream(DwgAnswerKey.Dwg(name + "_AC1032")))
            {
                return DwgReader.Open(stream);
            }
        }

        /// <summary>A drawing of one table of five rows and four columns with no words.</summary>
        private static DxfDatabase Made(Action<DxfTable> edit)
        {
            var db = new DxfDatabase("AC1032");
            db.SetHeader("$MEASUREMENT", new DxfTypedValue(70, "1"));

            if (db.TableStyleDictionary == null)
            {
                db.NamedObjectsDictionary.SetAt("ACAD_TABLESTYLE", new DxfDBDictionary());
            }

            db.TableStyleDictionary.SetAt("Standard", new DxfTableStyle());
            var table = new DxfTable(new GeoPoint3(0.0, 0.0, 0.0), 5, 4, 10.0, 30.0);
            db.ModelSpace.AppendEntity(table);
            edit(table);
            return db;
        }

        /// <summary>The edges each cell of the table gives (172) and the colours and lineweights of them, one line a cell; a covered cell "covered".</summary>
        private static List<string> Edges(List<DwgAnswerKey.Record> records)
        {
            var cells = new List<List<KeyValuePair<int, string>>>();

            foreach (KeyValuePair<int, string> group in Assert.Single(records, r => r.Type == "ACAD_TABLE").Groups)
            {
                if (group.Key == 171)
                {
                    cells.Add(new List<KeyValuePair<int, string>>());
                }

                cells.LastOrDefault()?.Add(group);
            }

            var codes = new HashSet<int> { 172, 275, 276, 278, 279, 65, 66, 68, 69 };
            return cells.ConvertAll(cell =>
                cell.Any(g => g.Key == 173 && g.Value.Trim() == "1")
                    ? "covered"
                    : string.Join(
                        " ",
                        cell.TakeWhile(g => g.Key != 301)
                            .Where(g => codes.Contains(g.Key))
                            .Select(g => g.Key + "=" + g.Value.Trim())
                    )
            );
        }

        /// <summary>
        /// The borders of a cell that override a colour, lineweight or showing in the TABLECONTENT of a DWG: "4:5" for a bottom
        /// line of colour 5.
        /// </summary>
        private static string[] Borders(byte[] dwg, int row, int column)
        {
            var found = new List<string>();
            int r = -1;
            int c = -1;
            bool within = false;
            string edge = null;
            int overrides = 0;

            foreach (
                KeyValuePair<int, string> group in DwgAnswerKey
                    .Parse(DwgReader.ToDxf(dwg))
                    .First(record => record.Type == "TABLECONTENT")
                    .Groups
            )
            {
                switch (group.Value)
                {
                    case "LINKEDTABLEDATAROW_BEGIN":
                        r++;
                        c = -1;
                        break;
                    case "LINKEDTABLEDATACELL_BEGIN":
                        c++;
                        break;
                    case "CELLTABLEFORMAT":
                        within = r == row && c == column;
                        break;
                    case "ROWTABLEFORMAT":
                    case "COLUMNTABLEFORMAT":
                    case "TABLEFORMAT":
                        within = false;
                        break;
                    case "GRIDFORMAT_BEGIN":
                        overrides = -1;
                        break;
                }

                if (group.Key == 95)
                {
                    edge = group.Value.Trim();
                }
                else if (group.Key == 90 && overrides == -1)
                {
                    overrides = int.Parse(group.Value.Trim());
                }
                else if (group.Key == 62 && within && overrides > 0 && (overrides & 0x1A) != 0)
                {
                    found.Add(edge + ":" + group.Value.Trim());
                    overrides = 0;
                }
            }

            return found.ToArray();
        }

        // The linetype of every line a cell's grid format gives one, as "row,column edge:name".
        private static List<string> CellLinetypes(byte[] dwg)
        {
            List<DwgAnswerKey.Record> records = DwgAnswerKey.Parse(DwgReader.ToDxf(dwg));
            var names = records
                .Where(r => r.Type == "LTYPE")
                .ToDictionary(
                    r => r.Groups.First(g => g.Key == 5).Value.Trim(),
                    r => r.Groups.First(g => g.Key == 2).Value.Trim()
                );
            var found = new List<string>();
            int row = -1;
            int column = -1;
            string edge = null;
            bool cell = false;

            foreach (KeyValuePair<int, string> group in records.First(r => r.Type == "TABLECONTENT").Groups)
            {
                switch (group.Value)
                {
                    case "LINKEDTABLEDATAROW_BEGIN":
                        row++;
                        column = -1;
                        break;
                    case "LINKEDTABLEDATACELL_BEGIN":
                        column++;
                        break;
                    case "CELLTABLEFORMAT":
                        cell = true;
                        break;
                    case "ROWTABLEFORMAT":
                    case "COLUMNTABLEFORMAT":
                    case "TABLEFORMAT":
                        cell = false;
                        break;
                }

                if (group.Key == 95)
                {
                    edge = group.Value.Trim();
                }
                else if (
                    cell
                    && group.Key == 340
                    && names.TryGetValue(group.Value.Trim(), out string name)
                    && name == "DASHED"
                )
                {
                    found.Add(row + "," + column + " " + edge + ":" + name);
                }
            }

            return found;
        }

        [Fact]
        public void ALineTypeOfACell_IsKept_WhereTheGroupsGiveItsColourOrItsShowing()
        {
            // A table of four rows and three columns AutoCAD 2021 wrote: the top of (1,1) dashed and hidden, the left of (2,0)
            // dashed and red. Its groups give the colour and the showing alone, and its TABLECONTENT the linetypes.
            DxfDatabase db = DxfDatabase.Parse(
                System.Text.Encoding.UTF8.GetString(DwgAnswerKey.Key("tcelllines_AC1032"))
            );

            List<string> kept = CellLinetypes(Written(db, "AC1032"));

            Assert.Contains("1,1 1:DASHED", kept);
            Assert.Contains("2,0 8:DASHED", kept);
        }

        private static int Drawn(DxfTable table, short colour, bool across)
        {
            table.RecomputeTableBlock();
            return table
                .BlockTableRecord.OfType<DxfLine>()
                .Count(l =>
                    l.Visible
                    && l.Color.ColorIndex == colour
                    && Math.Abs(l.StartPoint.Y - l.EndPoint.Y) < 1e-6 == across
                    && l.StartPoint.DistanceTo(l.EndPoint) > 1e-6
                );
        }

        [Theory]
        [InlineData("trows")]
        [InlineData("tkinds")]
        [InlineData("ttitle")]
        [InlineData("tspan")]
        [InlineData("tright")]
        public void TheEdgesOfTheCells_OfADwgOfAutoCads_AreThoseOfTheDxfItWritesOfIt(string name)
        {
            List<string> expected = Edges(DwgAnswerKey.Parse(DwgAnswerKey.Key(name + "_AC1032")));
            List<string> read = Edges(DwgAnswerKey.Parse(DwgReader.ToDxf(DwgAnswerKey.Dwg(name + "_AC1032"))));

            Assert.Equal(20, read.Count);
            Assert.Contains(expected, cell => cell.Contains("="));
            Assert.Equal(expected, read);
        }

        [Fact]
        public void TheLinesOfTheKindsOfRow_AreReadAlikeFromADwgAndTheDxfOfAutoCads()
        {
            // AutoCAD writes the groups of a code for the data, then the title, then the header.
            foreach (
                DxfTable table in new[]
                {
                    Single(Fixture("tkinds")),
                    Single(DxfDatabase.Parse(System.Text.Encoding.UTF8.GetString(DwgAnswerKey.Key("tkinds_AC1032")))),
                }
            )
            {
                Assert.Equal(
                    (short?)5,
                    table.GridColor(DxfGridLineType.VerticalLeft, DxfRowType.HeaderRow)?.ColorIndex
                );
                Assert.Null(table.GridColor(DxfGridLineType.VerticalLeft, DxfRowType.DataRow));
                Assert.Equal(
                    DxfLineWeight.LineWeight050,
                    table.GridLineWeight(DxfGridLineType.VerticalLeft, DxfRowType.DataRow)
                );
                Assert.Equal(
                    DxfLineWeight.LineWeight050,
                    table.GridLineWeight(DxfGridLineType.HorizontalBottom, DxfRowType.HeaderRow)
                );
                Assert.Null(table.GridLineWeight(DxfGridLineType.VerticalLeft, DxfRowType.HeaderRow));
            }
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void TheLooksAndLinesOfEachKindOfRow_StayThoseOfTheKind_InADwgOfEachVersion(string version)
        {
            string text = Made(t =>
                {
                    t.SetGridColor(Aci(1), DxfGridLineType.VerticalLeft, DxfRowType.TitleRow);
                    t.SetGridColor(Aci(2), DxfGridLineType.VerticalLeft, DxfRowType.HeaderRow);
                    t.SetGridColor(Aci(3), DxfGridLineType.VerticalLeft, DxfRowType.DataRow);
                })
                .ToText();
            string lines = " 63\n3\n 63\n1\n 63\n2\n";
            Assert.Contains(lines, text, StringComparison.Ordinal);

            // The text heights of the three kinds, flags 0x700000 of 93, in AutoCAD's order: data, title, header.
            int at = text.IndexOf("\n 93\n0\n 94\n", StringComparison.Ordinal);
            Assert.True(at > 0);
            text =
                text.Substring(0, at)
                + text.Substring(at)
                    .Replace("\n 93\n0\n 94\n", "\n 93\n7340032\n 94\n")
                    .Replace(lines, "140\n3.3\n140\n3.1\n140\n3.2\n" + lines);

            DxfDatabase db = Reread(DxfDatabase.Parse(text), version);
            DxfTable read = Single(db);

            var kinds = new[] { DxfRowType.TitleRow, DxfRowType.HeaderRow, DxfRowType.DataRow };
            Assert.Equal(
                new short?[] { 1, 2, 3 },
                kinds.Select(k => read.GridColor(DxfGridLineType.VerticalLeft, k)?.ColorIndex)
            );
            Assert.Contains(
                "140\n3.3\n140\n3.1\n140\n3.2\n",
                db.ToText().Replace("\r", string.Empty),
                StringComparison.Ordinal
            );
        }

        [Fact]
        public void ACellOfRedDataRows_ReadFromADwg_HoldsTheLinesDownInsideThem()
        {
            DxfTable read = Single(
                Reread(Made(t => t.SetGridColor(Aci(1), DxfGridLineType.AllGridLines, DxfRowType.DataRow)))
            );

            Assert.Equal((short?)1, read.GetGridColor(2, 1, DxfGridLineType.VerticalLeft)?.ColorIndex);
            Assert.Equal((short?)1, read.GetGridColor(2, 1, DxfGridLineType.VerticalRight)?.ColorIndex);
        }

        [Fact]
        public void TheTopOfTheDataRows_IsDrawnOnEachOfThem_AndTheLineInsideAcrossOnNone()
        {
            Assert.Equal(
                Drawn(
                    Single(Made(t => t.SetGridColor(Aci(1), DxfGridLineType.HorizontalBottom, DxfRowType.DataRow))),
                    1,
                    true
                ),
                Drawn(
                    Single(Made(t => t.SetGridColor(Aci(1), DxfGridLineType.HorizontalTop, DxfRowType.DataRow))),
                    1,
                    true
                )
            );
            Assert.True(
                Drawn(
                    Single(Made(t => t.SetGridColor(Aci(1), DxfGridLineType.HorizontalTop, DxfRowType.DataRow))),
                    1,
                    true
                ) >= 3
            );
            Assert.Equal(
                0,
                Drawn(
                    Single(Made(t => t.SetGridColor(Aci(1), DxfGridLineType.HorizontalInside, DxfRowType.DataRow))),
                    1,
                    true
                )
            );
        }

        [Fact]
        public void ALineUnderATitle_WhoseHeaderGivesItsLineweightAlone_IsOneBorderInADwg()
        {
            // AutoCAD draws the header's top alone where both hold one, and the title's blue was lost.
            DxfTable read = Single(
                Reread(
                    Made(t =>
                    {
                        t.SetGridColor(Aci(5), DxfGridLineType.AllGridLines, DxfRowType.TitleRow);
                        t.SetGridLineWeight(
                            DxfLineWeight.LineWeight050,
                            DxfGridLineType.AllGridLines,
                            DxfRowType.HeaderRow
                        );
                    })
                )
            );

            Assert.Equal(
                DxfLineWeight.LineWeight050,
                read.GridLineWeight(DxfGridLineType.HorizontalBottom, DxfRowType.TitleRow)
            );
            Assert.Equal((short?)5, read.GridColor(DxfGridLineType.HorizontalBottom, DxfRowType.TitleRow)?.ColorIndex);
            Assert.Null(read.GridLineWeight(DxfGridLineType.HorizontalTop, DxfRowType.HeaderRow));
            Assert.Equal((short?)5, read.GetGridColor(1, 2, DxfGridLineType.HorizontalTop)?.ColorIndex);
        }

        [Fact]
        public void TheParts_ATableIsDrawnWith_AreTransparentByBlock_AndOfItsLinetypeAndLineweight()
        {
            // As AutoCAD 2021 draws them: parts by layer left a table half transparent solid once drawn anew.
            DxfDatabase db = Made(t => t.SetTextString(2, 0, "a"));
            DxfTable table = Single(db);
            var mark = new DxfBlockTableRecord { Name = "MARK" };
            db.BlockTable.Add(mark);
            mark.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(5, 5, 0)));
            table.SetBlockTableRecord(3, 1, mark, true);
            table.SetBackgroundColor(2, 1, Aci(3));
            table.Transparency = new DxfTransparency((byte)128);
            table.Linetype = "ByBlock";
            table.LineWeight = DxfLineWeight.LineWeight050;
            table.RecomputeTableBlock();

            List<DxfEntity> drawn = table.BlockTableRecord.ToList();
            Assert.All(drawn, part => Assert.True(part.Transparency.IsByBlock));
            Assert.All(table.Explode(), part => Assert.Equal(new DxfTransparency((byte)128), part.Transparency));
            Assert.All(drawn.Take(drawn.Count - 1), part => Assert.Equal("ByBlock", part.Linetype, true));
            Assert.Equal(DxfLineWeight.LineWeight050, Assert.Single(drawn.OfType<DxfMText>()).LineWeight);
            Assert.Equal(DxfLineWeight.LineWeight050, Assert.Single(drawn.OfType<DxfBlockReference>()).LineWeight);
            Assert.Equal(DxfLineWeight.ByLayer, Assert.Single(drawn.OfType<DxfSolid>()).LineWeight);

            // The line of no length is not visible; the others are.
            Assert.False(drawn[drawn.Count - 1].Visible);
            Assert.All(drawn.Take(drawn.Count - 1), part => Assert.True(part.Visible));
        }

        [Fact]
        public void TheRedLineUnderATitle_StaysOnTheCellsOfTheTitle_WhenAnotherCellIsEdited()
        {
            // AutoCAD opens the DWG with the bottoms of the merged cells: with the tops of the header alone the line was red
            // under its first column only.
            DxfDatabase db = Fixture("ttitle");
            Single(db).SetTextString(3, 3, "w");

            byte[] dwg = Written(db, "AC1032");

            for (int column = 0; column < 4; column++)
            {
                Assert.Contains("4:1", Borders(dwg, 0, column));
                Assert.Equal(None, Borders(dwg, 1, column));
            }
        }

        [Theory]
        [InlineData(DxfGridLineType.HorizontalTop, DxfGridLineType.HorizontalTop, 5)]
        [InlineData(DxfGridLineType.HorizontalBottom, DxfGridLineType.HorizontalTop, 5)]
        [InlineData(DxfGridLineType.VerticalInside, DxfGridLineType.VerticalLeft, 5)]
        [InlineData(DxfGridLineType.VerticalLeft, DxfGridLineType.VerticalLeft, 1)]
        [InlineData(DxfGridLineType.VerticalRight, DxfGridLineType.VerticalLeft, 1)]
        public void ALineOfTheRows_SetInATableOfAutoCads_GoesToTheEdgesOfItsCells(
            DxfGridLineType set,
            DxfGridLineType edge,
            short expected
        )
        {
            DxfTable table = Single(Fixture("trows"));
            Assert.Equal((short?)1, table.GetGridColor(4, 1, edge)?.ColorIndex);

            table.SetGridColor(Aci(5), set, DxfRowType.DataRow);

            Assert.Equal((short?)expected, table.GetGridColor(4, 1, edge)?.ColorIndex);
        }

        [Fact]
        public void ALineOneCellAloneWasGiven_LikeThatOfItsRows_StaysWhenTheRowsAreSet()
        {
            DxfTable table = Single(
                Made(t =>
                {
                    t.SetGridColor(Aci(1), DxfGridLineType.AllGridLines, DxfRowType.DataRow);
                    t.SetGridLineWeight(DxfLineWeight.LineWeight050, DxfGridLineType.AllGridLines, DxfRowType.DataRow);
                    t.SetGridColor(3, 1, DxfGridLineType.HorizontalTop, Aci(1));
                    t.SetGridLineWeight(3, 1, DxfGridLineType.HorizontalTop, DxfLineWeight.LineWeight050);
                })
            );

            table.SetGridColor(Aci(5), DxfGridLineType.AllGridLines, DxfRowType.DataRow);

            Assert.Equal((short?)1, table.GetGridColor(3, 1, DxfGridLineType.HorizontalTop)?.ColorIndex);
        }

        [Fact]
        public void ALeftLineGivenToACellInside_LikeTheOuterOneOfItsRow_IsKept()
        {
            // The row's left line is drawn at the start of the row alone.
            DxfDatabase db = Reread(
                Made(t =>
                {
                    t.SetTextString(2, 0, "a");
                    t.SetGridColor(Aci(1), DxfGridLineType.VerticalLeft, DxfRowType.DataRow);
                })
            );
            Single(db).SetGridColor(2, 1, DxfGridLineType.VerticalLeft, Aci(1));

            DxfTable read = Single(Reread(db));

            Assert.Equal((short?)1, read.GetGridColor(2, 1, DxfGridLineType.VerticalLeft)?.ColorIndex);
            Assert.NotEqual((short?)1, read.GetGridColor(3, 1, DxfGridLineType.VerticalLeft)?.ColorIndex);
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        public void AColumnPutInLikeOneOfNumbers_LeavesTheTableATable_InTheOlderVersions(string version)
        {
            // Its cells take the type of the numbers and hold none (93 5, 90 1), as AutoCAD writes them too.
            DxfDatabase db = Fixture("tclean");
            Single(db).InsertColumnsAndInherit(1, 1, 1);

            DxfTable read = Single(Reread(db, version));

            Assert.Equal(4, read.NumColumns);
            Assert.Equal("12", read.TextString(2, 2));
            Assert.Equal(string.Empty, read.TextString(2, 1));
        }
    }
}
