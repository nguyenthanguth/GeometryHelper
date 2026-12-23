using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// What a table written as a DWG keeps, which AutoCAD 2021 draws the table anew from: its cells, each in its place.
    /// </summary>
    public class DwgTableRedrawTests
    {
        private static DxfDatabase Drawing()
        {
            var db = new DxfDatabase("AC1032");
            db.SetHeader("$MEASUREMENT", new DxfTypedValue(70, "1"));

            if (db.TableStyleDictionary == null)
            {
                db.NamedObjectsDictionary.SetAt("ACAD_TABLESTYLE", new DxfDBDictionary());
            }

            db.TableStyleDictionary.SetAt("Standard", new DxfTableStyle());
            return db;
        }

        /// <summary>A table of 4 rows by 3 columns, its cells reading r0c0 to r3c2 past the title, row 2 red and centred.</summary>
        private static DxfTable Table(DxfDatabase db)
        {
            var table = new DxfTable(new GeoPoint3(0.0, 0.0, 0.0), 4, 3, 10.0, 30.0);
            db.ModelSpace.AppendEntity(table);

            for (int r = 1; r < 4; r++)
            {
                for (int c = 0; c < 3; c++)
                {
                    table.SetTextString(r, c, "r" + r + "c" + c);
                }
            }

            for (int c = 0; c < 3; c++)
            {
                table.SetContentColor(2, c, DxfColor.FromColorIndex(DxfColorMethod.ByAci, 1));
                table.SetAlignment(2, c, DxfCellAlignment.MiddleCenter);
            }

            return table;
        }

        private static string[] Words(DxfTable table) =>
            Enumerable
                .Range(0, table.NumRows * table.NumColumns)
                .Select(i => table.TextString(i / table.NumColumns, i % table.NumColumns))
                .ToArray();

        private static DxfTable Reread(DxfDatabase db, string version) =>
            RereadDatabase(db, version).ModelSpace.OfType<DxfTable>().Single();

        private static DxfDatabase RereadDatabase(DxfDatabase db, string version)
        {
            using (var stream = new MemoryStream())
            {
                DwgWriter.Write(db, stream, version);
                stream.Position = 0;
                return DwgReader.Open(stream);
            }
        }

        private static DxfDatabase Saved(DxfDatabase db)
        {
            using (var stream = new MemoryStream())
            {
                db.Save(stream);
                stream.Position = 0;
                return DxfDatabase.Open(stream);
            }
        }

        [Theory]
        [InlineData("AC1015", false)]
        [InlineData("AC1021", false)]
        [InlineData("AC1032", false)]
        [InlineData("AC1015", true)]
        [InlineData("AC1021", true)]
        [InlineData("AC1032", true)]
        public void TheContentKeptForATableShowsAWordChangedSinceTheDrawingWasRead(string version, bool savedBetween)
        {
            // A table of words alone: one with a cell's own looks is given no content.
            DxfDatabase made = Drawing();
            var table = new DxfTable(new GeoPoint3(0.0, 0.0, 0.0), 4, 3, 10.0, 30.0);
            made.ModelSpace.AppendEntity(table);
            table.SetTextString(1, 0, "r1c0");

            // Saved as a DXF the table is given the content AutoCAD keeps for it, which AutoCAD 2021 draws it anew from.
            DxfDatabase db = Saved(made);
            Assert.Contains("\nTABLECONTENT\n", db.ToText().Replace("\r\n", "\n"));
            db.ModelSpace.OfType<DxfTable>().Single().SetTextString(1, 0, "changed");

            // Read again from a DXF, no table is known to be changed: its words are what tell.
            if (savedBetween)
            {
                db = Saved(db);
            }

            DxfDatabase read = RereadDatabase(db, version);

            Assert.Equal("changed", read.ModelSpace.OfType<DxfTable>().Single().TextString(1, 0));

            // No record of the file, the kept content among them, still says the old word.
            Assert.DoesNotContain("\nr1c0\n", read.ToText().Replace("\r\n", "\n"));
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1032")]
        public void ADrawingWithNoTablesSectionKeepsItsTableAsItIsSavedAsADwg(string version)
        {
            DxfDatabase made = Drawing();
            Table(made);
            made.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0.0, 0.0, 0.0), new GeoPoint3(5.0, 5.0, 0.0)));

            // The entities still name the block record of model space as their owner, which no longer stands anywhere.
            string text = made.ToText().Replace("\r\n", "\n");
            int from = text.IndexOf("  0\nSECTION\n  2\nTABLES\n", System.StringComparison.Ordinal);
            int to = text.IndexOf("ENDSEC\n", from, System.StringComparison.Ordinal) + "ENDSEC\n".Length;
            Assert.True(from > 0 && to > from);
            DxfDatabase db = DxfDatabase.Parse(text.Remove(from, to - from));

            DxfDatabase read = RereadDatabase(db, version);

            Assert.Single(read.ModelSpace.OfType<DxfLine>());
            Assert.Equal("r3c2", read.ModelSpace.OfType<DxfTable>().Single().TextString(3, 2));
        }

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void TheBorderOverridesOfAnR2007TableStayAsItIsSavedInALaterDwg(string version)
        {
            DxfDatabase db = Drawing();
            DxfTable made = Table(db);
            made.SetGridVisibility(1, 1, DxfGridLineType.HorizontalBottom, false);
            made.SetGridColor(2, 1, DxfGridLineType.VerticalLeft, DxfColor.FromColorIndex(DxfColorMethod.ByAci, 3));
            made.SetGridLineWeight(3, 2, DxfGridLineType.HorizontalTop, DxfLineWeight.LineWeight050);

            DxfDatabase old = RereadDatabase(db, "AC1021");
            DxfTable read = Reread(old, version);

            Assert.False(read.GetGridVisibility(1, 1, DxfGridLineType.HorizontalBottom));
            Assert.Equal(3, read.GetGridColor(2, 1, DxfGridLineType.VerticalLeft).ColorIndex);
            Assert.Equal(DxfLineWeight.LineWeight050, read.GetGridLineWeight(3, 2, DxfGridLineType.HorizontalTop));
        }

        [Fact]
        public void ACellThatOverridesOnePropertyOfALineKeepsTheOthersOfItsTableStyle()
        {
            DxfDatabase db = Drawing();
            var style = (DxfTableStyle)db.TableStyleDictionary.GetAt("Standard");
            style.SetGridColor(
                DxfColor.FromColorIndex(DxfColorMethod.ByAci, 4),
                DxfGridLineType.AllGridLines,
                DxfRowType.DataRow
            );
            DxfTable made = Table(db);
            made.SetGridLineWeight(3, 1, DxfGridLineType.HorizontalTop, DxfLineWeight.LineWeight050);

            DxfTable read = Reread(db, "AC1032");

            Assert.Equal(DxfLineWeight.LineWeight050, read.GetGridLineWeight(3, 1, DxfGridLineType.HorizontalTop));
            DxfColor colour = read.GetGridColor(3, 1, DxfGridLineType.HorizontalTop);
            Assert.True(colour == null || colour.ColorIndex == 4, "the line took " + colour?.ColorIndex);
        }

        [Fact]
        public void ALineOfAMergedCellOnlySaidToBeShownIsKept()
        {
            DxfDatabase db = Drawing();
            DxfTable made = Table(db);
            made.SetGridVisibility(0, 0, DxfGridLineType.HorizontalTop, true);

            DxfTable read = Reread(db, "AC1032");

            Assert.True(read.GetGridVisibility(0, 0, DxfGridLineType.HorizontalTop));
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        public void TheHiddenBottomAndLeftLinesOfACellStayHiddenInADwgBeforeR2007(string version)
        {
            DxfDatabase db = Drawing();
            DxfTable made = Table(db);
            made.SetGridVisibility(3, 0, DxfGridLineType.HorizontalBottom, false);
            made.SetGridVisibility(2, 1, DxfGridLineType.VerticalLeft, false);

            DxfTable read = Reread(db, version);

            Assert.False(read.GetGridVisibility(3, 0, DxfGridLineType.HorizontalBottom));
            Assert.False(read.GetGridVisibility(2, 1, DxfGridLineType.VerticalLeft));
        }

        [Theory]
        [InlineData("AC1015", true)]
        [InlineData("AC1021", true)]
        [InlineData("AC1024", true)]
        [InlineData("AC1032", true)]
        [InlineData("AC1015", false)]
        [InlineData("AC1021", false)]
        [InlineData("AC1024", false)]
        [InlineData("AC1032", false)]
        public void CellsKeepTheirPlacesPastTheCellsOfARowOrAColumnPutInWithTheLookOfAnother(string version, bool rows)
        {
            DxfDatabase db = Drawing();
            DxfTable table = Table(db);

            if (rows)
            {
                table.InsertRowsAndInherit(2, 2, 1);
            }
            else
            {
                table.InsertColumnsAndInherit(1, 1, 1);
            }

            string[] words = Words(table);
            DxfTable read = Reread(db, version);

            Assert.Equal(table.NumRows, read.NumRows);
            Assert.Equal(words, Words(read));

            // The cells put in have the look copied to them, which stands after their value in their groups.
            (int Row, int Column) put = rows ? (2, 0) : (2, 1);
            Assert.Equal((short)1, read.ContentColor(put.Row, put.Column).ColorIndex);
            Assert.Equal(DxfCellAlignment.MiddleCenter, read.Alignment(put.Row, put.Column));
        }
    }
}
