using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The rows a table raises, and the columns it widens, for words that the MTEXT of no drawing is laid out as: at a width
    /// factor or an oblique angle of their style, of codes of height, fonts, stacks and tabs, and turned. The sizes are those
    /// AutoCAD 2021 gave the same tables in arial.ttf in its console, its margins of 0.06 taken off and 1.5 put on: 4 rows of
    /// 9 and 3 columns, the words 4.5 high in a column that leaves them 27.
    /// </summary>
    public class DxfTableCellWordsTests
    {
        private const string Long = "alpha beta gamma delta epsilon zeta eta theta";

        private static DxfTable Table(double factor = 1.0, double oblique = 0.0, double column = 30.0) =>
            Table(out _, factor, oblique, column);

        private static DxfTable Table(
            out DxfDatabase db,
            double factor = 1.0,
            double oblique = 0.0,
            double column = 30.0
        )
        {
            db = new DxfDatabase("AC1032");
            db.SetHeader("$MEASUREMENT", new DxfTypedValue(70, "1"));
            db.FontSearchPath = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            db.TextStyleTable["Standard"].FileName = "arial.ttf";
            db.TextStyleTable["Standard"].XScale = factor;
            db.TextStyleTable["Standard"].ObliquingAngle = oblique * Math.PI / 180.0;
            db.NamedObjectsDictionary.SetAt("ACAD_TABLESTYLE", new DxfDBDictionary());
            db.TableStyleDictionary.SetAt("Standard", new DxfTableStyle());
            var table = new DxfTable(GeoPoint3.Origin, 4, 3, 9.0, column);
            db.ModelSpace.AppendEntity(table);
            return table;
        }

        private static void AssertRow(DxfTable table, double height) => Assert.Equal(height, table.RowHeight(2), 4);

        [Theory]
        [InlineData(0.8, 0.0, 37.57367)]
        [InlineData(1.5, 0.0, 67.57367)]
        [InlineData(1.0, 15.0, 52.57367)]
        [InlineData(1.0, -15.0, 52.57367)]
        [InlineData(1.0, 30.0, 52.57367)]
        [InlineData(0.8, 15.0, 45.07367)]
        public void ARowIsRaisedForWordsAtTheStylesWidthFactorAndObliqueAngle(
            double factor,
            double oblique,
            double height
        )
        {
            DxfTable table = Table(factor, oblique);
            table.SetTextString(2, 1, Long);

            table.RecomputeTableBlock();

            AssertRow(table, height);
        }

        // \H inside the words, stacks, a long word after a stack, a font named inside the words and its bold face, tabs.
        [Theory]
        [InlineData("alpha {\\H2x;beta} gamma", 29.82299)]
        [InlineData("\\S1^2; abcdefghijklmnopqrstuvwxyz", 42.11357)]
        [InlineData("1\\S3/4; of abcdefghijklmnopqrstuvwxyz", 42.17497)]
        [InlineData("abcdefghijklmnop\\S1^2;", 22.43656)]
        [InlineData("abcdefghijklmnopqrstuvwxyz \\S1^2;", 36.11357)]
        [InlineData("{\\fArial|b1;bold words that wrap a lot}", 37.57367)]
        [InlineData("some {\\fArial|b1;bold words that wrap} a lot", 45.07367)]
        public void ARowIsRaisedForWordsOfCodes(string words, double height)
        {
            DxfTable table = Table();
            table.SetTextString(2, 1, words);

            table.RecomputeTableBlock();

            Assert.InRange(table.RowHeight(2), height - 0.01, height + 0.01);
        }

        // A tab sets on to the next stop, every four heights of the text, and moves down with the word after it.
        [Theory]
        [InlineData("ab\tcd\tef", 30.0, 15.15041)]
        [InlineData("ab\tcd\tef", 63.0, 9.0)]
        [InlineData("a\tb\tc", 30.0, 15.07367)]
        [InlineData("a\tb\tc", 43.0, 9.0)]
        [InlineData("abcde\tfg", 30.0, 9.0)]
        [InlineData("aaa bbb\tcc", 30.0, 15.07367)]
        [InlineData("aaa bbb\tcc", 43.0, 15.07367)]
        [InlineData("ab\tab ab\tab", 30.0, 15.07367)]
        public void ARowIsRaisedForWordsSetOnByTabs(string words, double column, double height)
        {
            DxfTable table = Table(column: column);
            table.SetTextString(2, 1, words);

            table.RecomputeTableBlock();

            AssertRow(table, height);
        }

        [Fact]
        public void ARowIsRaisedForBoldWordsTallerThanTheyFit()
        {
            DxfTable table = Table();
            table.SetTextHeight(2, 1, 16.3);
            table.SetTextString(2, 1, "{\\fArial|b1;bold words}");

            table.RecomputeTableBlock();

            AssertRow(table, 128.23352);
        }

        // Turned a quarter, the words are wrapped in the row's height and the column is widened for their lines.
        [Theory]
        [InlineData("alpha beta gamma delta", 1.0, DxfRotationAngle.Degrees090, 67.57367)]
        [InlineData("alpha beta gamma delta", 1.0, DxfRotationAngle.Degrees270, 67.57367)]
        [InlineData("alpha beta gamma delta", 0.8, DxfRotationAngle.Degrees090, 67.57367)]
        [InlineData("a\\Pb\\Pc\\Pd", 1.0, DxfRotationAngle.Degrees090, 30.07367)]
        public void AColumnIsWidenedForWordsTurnedAQuarter(
            string words,
            double factor,
            DxfRotationAngle turn,
            double width
        )
        {
            DxfTable table = Table(factor, column: 18.0);
            table.SetRowHeight(2, 11.88);
            table.SetTextString(2, 1, words);
            table.SetTextRotation(2, 1, turn);

            table.RecomputeTableBlock();

            Assert.Equal(width, table.ColumnWidth(1), 4);
            Assert.Equal(18.0, table.ColumnWidth(0));
            AssertRow(table, 11.88);
        }

        [Fact]
        public void TheWordsOfAMergedCellTurnedAQuarterWidenItsColumnsInProportion()
        {
            DxfTable table = Table(column: 12.0);
            table.SetRowHeight(2, 11.88);
            table.MergeCells(new DxfCellRange(2, 0, 2, 1));
            table.SetTextString(2, 0, "a\\Pb\\Pc\\Pd\\Pe\\Pf\\Pg\\Ph");
            table.SetTextRotation(2, 0, DxfRotationAngle.Degrees090);

            table.RecomputeTableBlock();

            Assert.Equal(table.ColumnWidth(0), table.ColumnWidth(1), 6);
            Assert.True(table.ColumnWidth(0) > 30.0);
            Assert.Equal(12.0, table.ColumnWidth(2));
        }

        // The words of a table are measured further than an MTEXT's, which stays as it was: a style of a width factor lays
        // out no MTEXT, and the table's picture still draws the words at their cell.
        [Fact]
        public void AnMTextOfSuchAStyleIsMeasuredAsBefore()
        {
            DxfTable table = Table(out DxfDatabase db, 0.8);
            var text = new DxfMText
            {
                Contents = Long,
                TextHeight = 4.5,
                Width = 27.0,
            };
            db.ModelSpace.AppendEntity(text);

            Assert.Equal(0.0, text.ActualWidth);

            table.SetTextString(2, 1, Long);
            table.RecomputeTableBlock();
            DxfMText drawn = table.BlockTableRecord.OfType<DxfMText>().Single();
            Assert.Equal(27.0, drawn.Width);
        }

        [Fact]
        public void ATabWhoseWordDoesNotFitALineLeavesTheRowsAsTheyWere()
        {
            DxfTable table = Table(column: 18.0);
            table.SetTextString(2, 1, "a\tbcdefgh");

            table.RecomputeTableBlock();

            AssertRow(table, 9.0);
        }

        // Tabs are laid out in a table's cell alone: an MTEXT of its own is measured as it was, this one not at all.
        [Fact]
        public void AnMTextOfNoTable_WithATab_IsNotMeasuredByTabStops()
        {
            Table(out DxfDatabase db);
            var words = new DxfMText { TextHeight = 4.5, Width = 27.0 };
            db.ModelSpace.AppendEntity(words);
            words.Contents = "one\ttwo\tthree four five six";

            Assert.Equal(0.0, words.ActualWidth);
            Assert.Equal(0.0, words.ActualHeight);
        }

        // The title wraps in the 90 of the table as it was, not in the width the turned words give it.
        [Fact]
        public void ARowIsAskedOfTheColumnsAsTheTurnedWordsWidenThem()
        {
            const string Title = "alpha beta gamma delta epsilon zeta eta";
            DxfTable table = Table();
            table.SetTextString(0, 0, Title);
            table.SetTextString(2, 1, Long);
            table.SetTextRotation(2, 1, DxfRotationAngle.Degrees090);
            table.RecomputeTableBlock();

            DxfTable wide = Table();
            wide.SetColumnWidth(1, table.ColumnWidth(1));
            wide.SetTextString(0, 0, Title);
            wide.RecomputeTableBlock();

            Assert.True(table.ColumnWidth(1) > 60.0);
            Assert.Equal(wide.RowHeight(0), table.RowHeight(0), 4);
        }
    }
}
