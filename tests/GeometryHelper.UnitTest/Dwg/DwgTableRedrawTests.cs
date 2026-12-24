using System;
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
            Assert.Equal((short?)3, read.GetGridColor(2, 1, DxfGridLineType.VerticalLeft).ColorIndex);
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

        /// <summary>A table of 4 rows by 3 columns of words alone but 7 at (1, 0), saved as a DXF and so given the content kept for it.</summary>
        private static DxfDatabase Kept()
        {
            DxfDatabase made = Drawing();
            var table = new DxfTable(new GeoPoint3(0.0, 0.0, 0.0), 4, 3, 10.0, 30.0);
            made.ModelSpace.AppendEntity(table);
            table.SetValue(1, 0, 7);
            table.SetTextString(1, 1, "r1c1");
            table.SetTextString(2, 0, "r2c0");
            return Saved(made);
        }

        private static DxfTable Single(DxfDatabase db) => db.ModelSpace.OfType<DxfTable>().Single();

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void TheTurnOfACellsWordsAndTheScaleOfItsBlockAreInTheContentADwgKeeps(string version)
        {
            // A table with content kept for it, then changed: the content is made anew from its cells.
            DxfDatabase db = Kept();
            var block = new DxfBlockTableRecord { Name = "MARK" };
            db.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(new GeoPoint3(0.0, 0.0, 0.0), new GeoPoint3(1.0, 1.0, 0.0)));
            DxfTable made = Single(db);
            made.SetTextRotation(1, 1, DxfRotationAngle.Degrees090);
            made.SetBlockTableRecord(3, 2, block, false);
            made.SetBlockScale(3, 2, 2.5);

            DxfDatabase read = RereadDatabase(db, version);

            // The formats of the content, which AutoCAD 2021 draws the table anew from: overrides, flags, data type, unit,
            // format, rotation (40) and scale (140).
            string text = read.ToText().Replace("\r\n", "\n");
            var formats = text.Split(new[] { "\nCONTENTFORMAT_BEGIN\n" }, System.StringSplitOptions.None)
                .Skip(1)
                .Select(part => part.Split('\n'))
                .Select(lines =>
                    (Overrides: int.Parse(lines[1]), Rotation: Number(lines, "40"), Scale: Number(lines, "140"))
                )
                .ToArray();
            Assert.Contains(formats, f =>
                (f.Overrides & 4) != 0 && System.Math.Abs(f.Rotation - System.Math.PI / 2) < 1e-9
            );
            Assert.Contains(formats, f => (f.Overrides & 8) != 0 && System.Math.Abs(f.Scale - 2.5) < 1e-9);
        }

        private static double Number(string[] lines, string code)
        {
            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                if (lines[i].Trim() == code)
                {
                    return double.Parse(lines[i + 1], System.Globalization.CultureInfo.InvariantCulture);
                }
            }

            return double.NaN;
        }

        [Theory]
        [InlineData("AC1015", "AC1015")]
        [InlineData("AC1015", "AC1032")]
        [InlineData("AC1018", "AC1015")]
        public void TheLooksOfACellOfADrawingBeforeR2007StayAsItIsSavedInADwg(string from, string to)
        {
            DxfDatabase made = Drawing();
            Table(made);
            DxfDatabase old;

            using (var stream = new MemoryStream())
            {
                made.Save(stream, from);
                stream.Position = 0;
                old = DxfDatabase.Open(stream);
            }

            DxfTable read = Reread(old, to);

            Assert.Equal((short)1, read.ContentColor(2, 1).ColorIndex);
            Assert.Equal(DxfCellAlignment.MiddleCenter, read.Alignment(2, 1));
        }

        /// <summary>The TABLECONTENT of a drawing, which AutoCAD 2021 draws the table anew from, but for its handles.</summary>
        private static string Content(DxfDatabase db)
        {
            string[] lines = db.ToText().Replace("\r\n", "\n").Split('\n');
            var content = new System.Text.StringBuilder();
            bool within = false;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                string code = lines[i].Trim();

                if (code == "0")
                {
                    within = lines[i + 1] == "TABLECONTENT";
                }
                else if (within && code != "5" && code != "330" && code != "340" && code != "360")
                {
                    content.Append(code).Append(' ').Append(lines[i + 1]).Append('\n');
                }
            }

            Assert.True(content.Length > 0);
            return content.ToString();
        }

        [Theory]
        [InlineData("another number")]
        [InlineData("a number of another kind")]
        [InlineData("words for a number")]
        [InlineData("no words")]
        [InlineData("no number")]
        [InlineData("alignment")]
        [InlineData("fill")]
        [InlineData("colour")]
        [InlineData("height")]
        [InlineData("turn")]
        [InlineData("a line hidden")]
        [InlineData("a line's colour")]
        [InlineData("a line's weight")]
        public void AChangeSavedInADxfIsNotUndoneByTheContentKeptFromBeforeIt(string change)
        {
            // A table read from a DWG, its content as the file held it.
            DxfDatabase db = RereadDatabase(Kept(), "AC1032");
            DxfTable table = Single(db);
            string before = Content(db);

            switch (change)
            {
                case "another number":
                    table.SetValue(1, 0, 42);
                    break;
                case "a number of another kind":
                    table.SetValue(1, 0, 7.0);
                    break;
                case "words for a number":
                    table.SetTextString(1, 0, "seven");
                    break;
                case "no words":
                    table.SetTextString(1, 1, string.Empty);
                    break;
                case "no number":
                    table.SetTextString(1, 0, string.Empty);
                    break;
                case "alignment":
                    table.SetAlignment(2, 0, DxfCellAlignment.BottomRight);
                    break;
                case "fill":
                    table.SetBackgroundColor(2, 0, DxfColor.FromColorIndex(DxfColorMethod.ByAci, 3));
                    break;
                case "colour":
                    table.SetContentColor(2, 0, DxfColor.FromColorIndex(DxfColorMethod.ByAci, 1));
                    break;
                case "turn":
                    table.SetTextRotation(2, 0, DxfRotationAngle.Degrees090);
                    break;
                case "a line hidden":
                    table.SetGridVisibility(2, 0, DxfGridLineType.HorizontalBottom, false);
                    break;
                case "a line's colour":
                    table.SetGridColor(
                        2,
                        0,
                        DxfGridLineType.VerticalLeft,
                        DxfColor.FromColorIndex(DxfColorMethod.ByAci, 3)
                    );
                    break;
                case "a line's weight":
                    table.SetGridLineWeight(2, 0, DxfGridLineType.HorizontalTop, DxfLineWeight.LineWeight050);
                    break;
                default:
                    table.SetTextHeight(2, 0, 3.5);
                    break;
            }

            // Read again from a DXF, no table is known to be changed: the content tells by what it shows.
            string saved = Content(RereadDatabase(Saved(db), "AC1032"));
            string changed = Content(RereadDatabase(db, "AC1032"));

            Assert.NotEqual(before, saved);
            Assert.Equal(changed, saved);
        }

        [Theory]
        [InlineData("AC1021")]
        [InlineData("AC1032")]
        public void TheWordsACellGivesTheAttributesOfItsBlockAreInADwg(string version)
        {
            DxfDatabase db = Kept();
            var block = new DxfBlockTableRecord { Name = "TAG" };
            db.BlockTable.Add(block);
            var definition = new DxfAttributeDefinition
            {
                Tag = "NUMBER",
                Prompt = "Number",
                TextString = "1",
                Height = 2.5,
            };
            block.AppendEntity(definition);
            Single(db).SetBlockTableRecord(3, 2, block, false);
            Single(db).SetBlockAttributeValue(3, 2, definition, "6");

            DxfDatabase read = RereadDatabase(db, version);

            DxfAttributeDefinition held = read.BlockTable["TAG"].OfType<DxfAttributeDefinition>().Single();
            Assert.Equal("6", Single(read).GetBlockAttributeValue(3, 2, held));
        }

        [Theory]
        [InlineData("AC1015", "42")]
        [InlineData("AC1015", "seven")]
        [InlineData("AC1015", "")]
        [InlineData("AC1018", "42")]
        [InlineData("AC1018", "seven")]
        [InlineData("AC1018", "")]
        public void ANumberChangedInADxfIsNotTheOldOneInADwgBeforeR2007(string version, string words)
        {
            // Its value in the content of these versions shows no words: the checksum kept beside it tells it was 7.
            DxfDatabase db = RereadDatabase(Kept(), "AC1032");
            string before = Content(RereadDatabase(db, version));

            if (words == "42")
            {
                Single(db).SetValue(1, 0, 42);
            }
            else
            {
                Single(db).SetTextString(1, 0, words);
            }

            string saved = Content(RereadDatabase(Saved(db), version));

            Assert.NotEqual(before, saved);
            Assert.Equal(Content(RereadDatabase(db, version)), saved);
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1021")]
        [InlineData("AC1032")]
        public void TheAlignmentAndFillTakenBackAreNotGivenAgainByTheContentKept(string version)
        {
            DxfDatabase plain = RereadDatabase(Kept(), "AC1021");
            Single(plain).SetTextString(1, 1, "changed");
            DxfDatabase made = Kept();
            Single(made).SetAlignment(2, 0, DxfCellAlignment.BottomRight);
            Single(made).SetBackgroundColor(2, 0, DxfColor.FromColorIndex(DxfColorMethod.ByAci, 3));
            DxfDatabase db = RereadDatabase(made, "AC1021");
            Single(db).SetTextString(1, 1, "changed");
            Assert.NotEqual(
                Looks(Content(RereadDatabase(plain, version))),
                Looks(Content(RereadDatabase(db, version)))
            );

            Single(db).RemoveAllOverrides(2, 0);

            Assert.Equal(Looks(Content(RereadDatabase(plain, version))), Looks(Content(RereadDatabase(db, version))));
            Assert.Equal(
                Looks(Content(RereadDatabase(plain, version))),
                Looks(Content(RereadDatabase(Saved(db), version)))
            );
        }

        /// <summary>The overrides of each cell style of a content: the 91 after each <c>TABLEFORMAT_BEGIN</c>.</summary>
        private static string Looks(string content)
        {
            string[] lines = content.Split('\n');
            return string.Join(
                " ",
                lines
                    .Select((line, i) => line == "1 TABLEFORMAT_BEGIN" ? lines[i + 3].Trim() : null)
                    .Where(l => l != null)
            );
        }

        [Theory]
        [InlineData("colour")]
        [InlineData("turn")]
        [InlineData("alignment")]
        [InlineData("fill")]
        [InlineData("line")]
        public void ALookTakenBackAndSavedInADxfIsNotGivenAgainByTheContentKept(string look)
        {
            // The content made for the changed table gives the cell its red or turned words.
            DxfDatabase made = Kept();

            if (look == "colour")
            {
                Single(made).SetContentColor(2, 0, DxfColor.FromColorIndex(DxfColorMethod.ByAci, 1));
            }
            else if (look == "alignment")
            {
                Single(made).SetAlignment(2, 0, DxfCellAlignment.BottomRight);
            }
            else if (look == "fill")
            {
                Single(made).SetBackgroundColor(2, 0, DxfColor.FromColorIndex(DxfColorMethod.ByAci, 3));
            }
            else if (look == "line")
            {
                Single(made).SetGridVisibility(2, 0, DxfGridLineType.AllGridLines, false);
            }
            else
            {
                Single(made).SetTextRotation(2, 0, DxfRotationAngle.Degrees090);
            }

            DxfDatabase db = RereadDatabase(made, "AC1032");

            if (look == "line")
            {
                Single(db).SetGridVisibility(2, 0, DxfGridLineType.AllGridLines, true);
            }
            else if (look != "turn")
            {
                Single(db).RemoveAllOverrides(2, 0);
            }
            else
            {
                Single(db).SetTextRotation(2, 0, DxfRotationAngle.Degrees000);
            }

            Assert.Equal(Content(RereadDatabase(db, "AC1032")), Content(RereadDatabase(Saved(db), "AC1032")));
        }

        [Fact]
        public void TheContentOfALargeTableIsKeptInTimeByItsCells()
        {
            DxfDatabase made = Drawing();
            var table = new DxfTable(new GeoPoint3(0.0, 0.0, 0.0), 201, 20, 10.0, 30.0);
            made.ModelSpace.AppendEntity(table);

            for (int r = 1; r < table.NumRows; r++)
            {
                for (int c = 0; c < table.NumColumns; c++)
                {
                    table.SetTextString(r, c, "r" + r + "c" + c);
                }
            }

            DxfDatabase db = Saved(made);
            Single(db).SetTextString(1, 0, "changed");

            var watch = System.Diagnostics.Stopwatch.StartNew();

            using (var stream = new MemoryStream())
            {
                DwgWriter.Write(db, stream, "AC1032");
            }

            // A fifth of a second; with all the groups after a cell copied for it, three.
            Assert.True(watch.Elapsed.TotalSeconds < 1.5, watch.Elapsed.ToString());
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        public void TheLooksOfAChangedTableOfADwgBeforeR2007StayAsItIsSavedInOne(string version)
        {
            // A table of an older DWG, whose kept content holds its values as the DXF of that version does.
            DxfDatabase made = Kept();
            Single(made).SetContentColor(2, 0, DxfColor.FromColorIndex(DxfColorMethod.ByAci, 1));
            Single(made).SetAlignment(2, 0, DxfCellAlignment.BottomRight);
            DxfDatabase old = RereadDatabase(made, version);
            Single(old).SetTextString(1, 1, "changed");

            DxfTable read = Reread(old, version);

            Assert.Equal("changed", read.TextString(1, 1));
            Assert.Equal((short)1, read.ContentColor(2, 0).ColorIndex);
            Assert.Equal(DxfCellAlignment.BottomRight, read.Alignment(2, 0));
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        public void ATableWhoseCellsGiveTheirLooksBeforeTheTurnIsATableInADwgBeforeR2007(string version)
        {
            // As AutoCAD writes a cell: its overrides (170, 64) before its turn (145), and words as a general value (512).
            DxfDatabase made = Drawing();
            Table(made);
            string text = made.ToText().Replace("\r\n", "\n");
            string red = "145\n0.0\n170\n5\n 64\n1\n";
            Assert.Contains("\n" + red, text);
            text = text.Replace("\n" + red, "\n170\n5\n 64\n1\n145\n0.0\n");
            text = text.Replace("\n 93\n6\n 90\n4\n  1\nr2c", "\n 93\n6\n 90\n512\n  1\nr2c");
            Assert.Contains("\n 90\n512\n  1\nr2c0\n", text);

            DxfTable read = Reread(DxfDatabase.Parse(text), version);

            Assert.Equal("r2c1", read.TextString(2, 1));
            Assert.Equal((short)1, read.ContentColor(2, 1).ColorIndex);
        }

        [Fact]
        public void ANumberGivenToACellWithLinesBeforeItsValueIsKept()
        {
            // A table read from a DWG gives the overrides of a cell's lines before its value.
            DxfDatabase made = Drawing();
            Table(made).SetGridVisibility(3, 0, DxfGridLineType.AllGridLines, false);
            DxfDatabase db = RereadDatabase(made, "AC1032");
            Single(db).SetValue(3, 0, 42.5);

            DxfTable read = Single(Saved(db));

            Assert.Equal(42.5, read.Value(3, 0));
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        public void TheLooksOfAChangedTableStayAsItIsSavedInADwgBeforeR2007(string version)
        {
            DxfDatabase made = Kept();
            Single(made).SetContentColor(2, 0, DxfColor.FromColorIndex(DxfColorMethod.ByAci, 1));
            Single(made).SetAlignment(2, 0, DxfCellAlignment.BottomRight);
            DxfDatabase db = RereadDatabase(made, "AC1032");
            // The lock of a cell stands in the content kept alone, no group of the table giving it.
            Single(db).SetCellState(1, 1, DxfCellState.ContentLocked);
            Single(db).SetTextString(1, 1, "changed");

            DxfTable read = Reread(db, version);

            Assert.Equal("changed", read.TextString(1, 1));
            Assert.Equal("7", read.TextString(1, 0));
            Assert.Equal((short?)1, read.ContentColor(2, 0)?.ColorIndex);
            Assert.Equal(DxfCellAlignment.BottomRight, read.Alignment(2, 0));
            Assert.Equal(DxfCellState.ContentLocked, read.GetCellState(1, 1));
        }

        private static DxfColor Aci(int index) => DxfColor.FromColorIndex(DxfColorMethod.ByAci, (short)index);

        private static readonly DxfColor ByBlock = DxfColor.FromColorIndex(DxfColorMethod.ByBlock, 0);

        private static readonly DxfColor ByLayer = DxfColor.FromColorIndex(DxfColorMethod.ByLayer, 256);

        /// <summary>
        /// A table of words read from a DWG that holds the content kept for it, the lines given before it was first saved:
        /// those of a cell stand in the content, those of the rows of a kind would keep the table from having one.
        /// </summary>
        private static DxfDatabase WithContent(Action<DxfTable> lines)
        {
            DxfDatabase made = Kept();
            lines(Single(made));
            DxfDatabase db = RereadDatabase(made, "AC1032");
            Assert.True(Single(db).ExtensionDictionary.Contains("ACAD_XREC_ROUNDTRIP"));
            return db;
        }

        private static DxfTable Written(DxfDatabase db, string version, bool savedBetween) =>
            Single(RereadDatabase(savedBetween ? Saved(db) : db, version));

        [Theory]
        [InlineData("AC1032", false)]
        [InlineData("AC1032", true)]
        [InlineData("AC1024", true)]
        [InlineData("AC1021", true)]
        public void TheLinesGivenToTheRowsOfAKindAreNotUndoneByTheContentKept(string version, bool savedBetween)
        {
            DxfDatabase db = WithContent(t => { });
            DxfTable table = Single(db);
            table.SetGridColor(Aci(1), DxfGridLineType.HorizontalTop, DxfRowType.DataRow);
            table.SetGridLineWeight(DxfLineWeight.LineWeight050, DxfGridLineType.VerticalLeft, DxfRowType.DataRow);
            table.SetGridVisibility(false, DxfGridLineType.VerticalInside, DxfRowType.HeaderRow);

            DxfTable read = Written(db, version, savedBetween);

            Assert.Equal((short?)1, read.GridColor(DxfGridLineType.HorizontalTop, DxfRowType.DataRow)?.ColorIndex);
            Assert.Equal(
                DxfLineWeight.LineWeight050,
                read.GridLineWeight(DxfGridLineType.VerticalLeft, DxfRowType.DataRow)
            );
            Assert.False(read.GridVisibility(DxfGridLineType.VerticalInside, DxfRowType.HeaderRow));
        }

        [Theory]
        [InlineData("colour by block", false)]
        [InlineData("colour by block", true)]
        [InlineData("colour by layer", true)]
        [InlineData("weight by block", false)]
        [InlineData("weight by block", true)]
        [InlineData("shown", true)]
        public void ALineSetBackToItsDefaultIsNotUndoneByTheContentKept(string change, bool savedBetween)
        {
            DxfDatabase db = WithContent(t =>
            {
                t.SetGridColor(2, 1, DxfGridLineType.HorizontalBottom, Aci(1));
                t.SetGridLineWeight(2, 1, DxfGridLineType.HorizontalBottom, DxfLineWeight.LineWeight050);
                t.SetGridVisibility(2, 1, DxfGridLineType.VerticalRight, false);
            });
            DxfTable table = Single(db);

            switch (change)
            {
                case "colour by block":
                    table.SetGridColor(2, 1, DxfGridLineType.HorizontalBottom, ByBlock);
                    break;
                case "colour by layer":
                    table.SetGridColor(2, 1, DxfGridLineType.HorizontalBottom, ByLayer);
                    break;
                case "weight by block":
                    table.SetGridLineWeight(2, 1, DxfGridLineType.HorizontalBottom, DxfLineWeight.ByBlock);
                    break;
                default:
                    table.SetGridVisibility(2, 1, DxfGridLineType.VerticalRight, true);
                    break;
            }

            DxfTable read = Written(db, "AC1032", savedBetween);

            if (change == "shown")
            {
                Assert.NotEqual(false, read.GetGridVisibility(2, 1, DxfGridLineType.VerticalRight));
            }
            else if (change == "weight by block")
            {
                DxfLineWeight? weight = read.GetGridLineWeight(2, 1, DxfGridLineType.HorizontalBottom);
                Assert.True(weight == null || weight == DxfLineWeight.ByBlock, "the line weighs " + weight);
            }
            else
            {
                DxfColor colour = read.GetGridColor(2, 1, DxfGridLineType.HorizontalBottom);
                short expected = (short)(change == "colour by layer" ? 256 : 0);
                Assert.Equal(expected, colour?.ColorIndex ?? (short)0);
            }
        }

        [Theory]
        [InlineData("by block", false)]
        [InlineData("by block", true)]
        [InlineData("the other's", true)]
        public void ALineItsTwoCellsGiveDifferentlyIsNotUndoneByTheContentKept(string change, bool savedBetween)
        {
            // The bottom of (2, 1) red beside a top of (3, 1) green, which is what AutoCAD draws.
            DxfDatabase db = WithContent(t =>
            {
                t.SetGridColor(2, 1, DxfGridLineType.HorizontalBottom, Aci(1));
                t.SetGridColor(3, 1, DxfGridLineType.HorizontalTop, Aci(3));
            });
            DxfColor wanted = change == "by block" ? ByBlock : Aci(1);
            Single(db).SetGridColor(3, 1, DxfGridLineType.HorizontalTop, wanted);

            DxfTable read = Written(db, "AC1032", savedBetween);

            Assert.Equal(
                wanted.ColorIndex,
                read.GetGridColor(3, 1, DxfGridLineType.HorizontalTop)?.ColorIndex ?? (short)0
            );
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ALineOfACoveredCellIsNotUndoneByTheContentKept(bool savedBetween)
        {
            DxfDatabase db = WithContent(t =>
            {
                t.MergeCells(new DxfCellRange(2, 0, 2, 1));
                t.SetGridLineWeight(2, 1, DxfGridLineType.HorizontalBottom, DxfLineWeight.LineWeight050);
            });
            Single(db).SetGridLineWeight(2, 1, DxfGridLineType.HorizontalBottom, DxfLineWeight.ByBlock);

            DxfTable read = Written(db, "AC1032", savedBetween);

            DxfLineWeight? weight = read.GetGridLineWeight(2, 1, DxfGridLineType.HorizontalBottom);
            Assert.True(weight == null || weight == DxfLineWeight.ByBlock, "the line weighs " + weight);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ALineSetToWhatItsTableStyleDoesNotGiveIsNotUndoneByTheContentKept(bool savedBetween)
        {
            // A table style whose data lines are cyan and 0.50: a cell's own line set by block and of lineweight -2.
            DxfDatabase made = Drawing();
            var style = (DxfTableStyle)made.TableStyleDictionary.GetAt("Standard");
            style.SetGridColor(Aci(4), DxfGridLineType.AllGridLines, DxfRowType.DataRow);
            style.SetGridLineWeight(DxfLineWeight.LineWeight050, DxfGridLineType.AllGridLines, DxfRowType.DataRow);
            var table = new DxfTable(new GeoPoint3(0.0, 0.0, 0.0), 4, 3, 10.0, 30.0);
            made.ModelSpace.AppendEntity(table);
            table.SetTextString(2, 0, "r2c0");
            DxfDatabase db = RereadDatabase(Saved(made), "AC1032");
            Single(db).SetGridColor(3, 1, DxfGridLineType.HorizontalTop, ByBlock);
            Single(db).SetGridLineWeight(3, 1, DxfGridLineType.HorizontalTop, DxfLineWeight.ByBlock);

            DxfTable read = Written(db, "AC1032", savedBetween);

            Assert.Equal((short?)0, read.GetGridColor(3, 1, DxfGridLineType.HorizontalTop)?.ColorIndex);
            Assert.Equal(DxfLineWeight.ByBlock, read.GetGridLineWeight(3, 1, DxfGridLineType.HorizontalTop));
        }

        /// <summary>A table read from a DWG made of one whose data rows are red: each cell of them holds the lines of its row.</summary>
        private static DxfTable WithLinesOnItsCells(Action<DxfTable> own)
        {
            DxfDatabase made = Drawing();
            DxfTable table = Table(made);
            table.SetGridColor(Aci(1), DxfGridLineType.AllGridLines, DxfRowType.DataRow);
            own(table);
            return Single(RereadDatabase(made, "AC1032"));
        }

        [Fact]
        public void TheLinesOfTheRowsOfAKind_ChangedInATableReadFromADwg_AreChangedOnItsCells()
        {
            DxfTable table = WithLinesOnItsCells(t => t.SetGridColor(3, 1, DxfGridLineType.HorizontalBottom, Aci(3)));
            Assert.Equal((short?)1, table.GetGridColor(2, 1, DxfGridLineType.HorizontalTop)?.ColorIndex);

            table.SetGridColor(Aci(5), DxfGridLineType.AllGridLines, DxfRowType.DataRow);
            table.SetGridLineWeight(DxfLineWeight.LineWeight050, DxfGridLineType.AllGridLines, DxfRowType.DataRow);

            Assert.Equal((short?)5, table.GetGridColor(2, 1, DxfGridLineType.HorizontalTop)?.ColorIndex);
            Assert.Equal(DxfLineWeight.LineWeight050, table.GetGridLineWeight(2, 1, DxfGridLineType.HorizontalTop));

            // The cell's own green line stays.
            Assert.Equal((short?)3, table.GetGridColor(3, 1, DxfGridLineType.HorizontalBottom)?.ColorIndex);
        }

        [Fact]
        public void ALineASetterOfOneCellGave_StaysWhenTheRowsAreSetThoughItHadTheirValue()
        {
            // AutoCAD 2021: rows blue, the bottom of one cell set blue, the rows set yellow: that bottom stays blue.
            DxfDatabase db = Drawing();
            DxfTable table = Table(db);
            table.SetGridColor(Aci(5), DxfGridLineType.AllGridLines, DxfRowType.DataRow);
            table.SetGridColor(3, 1, DxfGridLineType.HorizontalBottom, Aci(5));

            table.SetGridColor(Aci(2), DxfGridLineType.AllGridLines, DxfRowType.DataRow);

            Assert.Equal((short?)5, table.GetGridColor(3, 1, DxfGridLineType.HorizontalBottom)?.ColorIndex);
        }

        [Theory]
        [InlineData("AC1015", "made")]
        [InlineData("AC1021", "made")]
        [InlineData("AC1032", "made")]
        [InlineData("AC1032", "saved")]
        [InlineData("AC1021", "saved")]
        [InlineData("AC1032", "read")]
        [InlineData("AC1021", "read")]
        public void ATableTurnedToRunFromBottomToTop_StillDoesInADwg(string version, string how)
        {
            // MIRROR over a horizontal line turns the flow of a table over, in a table made here, one read from a DXF or a DWG.
            DxfDatabase db = Drawing();
            Table(db);
            db =
                how == "saved" ? Saved(db)
                : how == "read" ? RereadDatabase(Saved(db), version)
                : db;
            DxfTable table = Single(db);
            table.TransformBy(GeoTransform3.Mirror(new GeoPlane3(new GeoPoint3(0, 0, 0), GeoVector3.YAxis)));
            Assert.Equal(DxfFlowDirection.BottomToTop, table.FlowDirection);

            Assert.Equal(DxfFlowDirection.BottomToTop, Reread(db, version).FlowDirection);
        }

        [Fact]
        public void ALineSetBackOverItsTableStylesIsKeptInATableWithNoContent()
        {
            DxfDatabase db = Drawing();
            var style = (DxfTableStyle)db.TableStyleDictionary.GetAt("Standard");
            style.SetGridColor(Aci(4), DxfGridLineType.AllGridLines, DxfRowType.DataRow);
            Table(db).SetGridColor(3, 1, DxfGridLineType.HorizontalTop, ByBlock);

            DxfTable read = Reread(db, "AC1032");

            Assert.Equal((short?)0, read.GetGridColor(3, 1, DxfGridLineType.HorizontalTop)?.ColorIndex);
        }
    }
}
