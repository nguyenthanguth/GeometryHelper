using System;
using System.IO;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The rows a table raises to hold its cells when it is drawn, as AutoCAD 2021 lays a table out. The heights are those
    /// AutoCAD 2021 gave the same tables in arial.ttf, read and laid out again in its console: 4 rows of 9 and 3 columns of
    /// 30, AutoCAD's Standard of text 4.5 (title 6) and margins 1.5.
    /// </summary>
    public class DxfTableRowGrowthTests
    {
        private const string Long = "alpha beta gamma delta epsilon zeta eta theta";

        private static DxfTable Table(out DxfDatabase db, bool fonts = true)
        {
            db = new DxfDatabase("AC1032");
            db.SetHeader("$MEASUREMENT", new DxfTypedValue(70, "1"));

            if (fonts)
            {
                db.FontSearchPath = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            }

            db.TextStyleTable["Standard"].FileName = "arial.ttf";
            db.NamedObjectsDictionary.SetAt("ACAD_TABLESTYLE", new DxfDBDictionary());
            db.TableStyleDictionary.SetAt("Standard", new DxfTableStyle());
            var table = new DxfTable(GeoPoint3.Origin, 4, 3, 9.0, 30.0);
            db.ModelSpace.AppendEntity(table);
            return table;
        }

        private static void AssertRows(DxfTable table, params double[] heights)
        {
            for (int r = 0; r < heights.Length; r++)
            {
                Assert.Equal(heights[r], table.RowHeight(r), 4);
            }
        }

        [Theory]
        [InlineData(Long, 52.57367)]
        [InlineData("a\\Pb\\Pc", 22.57367)]
        [InlineData("a\\Pb\\Pgy", 23.82299)]
        [InlineData("abcdefghijklmnopqrstuvwxyzabcdefghij", 38.97647)]
        [InlineData("\\S1^2;", 13.53683)]
        [InlineData("alpha\\P", 9.0)]
        public void ARowIsRaisedForItsWords(string words, double height)
        {
            DxfTable table = Table(out _);
            table.SetTextString(2, 1, words);

            table.RecomputeTableBlock();

            AssertRows(table, 11.0, 9.0, height, 9.0);
        }

        // A word too long for its cell starts a line of its own and is broken between its letters; those after go on from its
        // last piece.
        [Theory]
        [InlineData("epsilonepsilon", 30.07367)]
        [InlineData("ii epsilonepsilon", 37.57367)]
        [InlineData("epsilonepsilon ii", 30.07367)]
        [InlineData("epsilonepsilon epsilonepsilon", 60.07367)]
        [InlineData("i i i i epsilon", 22.57367)]
        [InlineData("i epsilonepsilonepsilonep", 61.24932)]
        [InlineData("a\\Pepsilonepsilon b", 37.57367)]
        public void ALongWordInANarrowColumnIsBrokenByItsLetters(string words, double height)
        {
            DxfTable table = Table(out _);
            table.SetColumnWidth(1, 15.0);
            table.SetTextString(2, 1, words);

            table.RecomputeTableBlock();

            AssertRows(table, 11.0, 9.0, height);
        }

        [Theory]
        [InlineData(1.0, 24.1792)]
        [InlineData(45.0, 32.28517)]
        [InlineData(90.0, 9.0)]
        [InlineData(135.0, 32.28517)]
        [InlineData(180.0, 23.82299)]
        [InlineData(270.0, 9.0)]
        public void WordsTurnedAskTheBoxTheyFill_AndAQuarterTurnNothing(double degrees, double height)
        {
            DxfTable table = Table(out _);
            table.SetTextString(2, 1, "alpha beta gamma");
            table.SetRotation(2, 1, 0, degrees * Math.PI / 180.0);

            table.RecomputeTableBlock();

            AssertRows(table, 11.0, 9.0, height, 9.0);
        }

        [Fact]
        public void TheFirstCellOfARowAsksOneLineOfItsHeight_AnotherCellOnlyForItsWords()
        {
            DxfTable table = Table(out _);
            table.SetTextHeight(2, 0, 20.0);
            table.SetTextHeight(3, 1, 20.0);

            table.RecomputeTableBlock();

            AssertRows(table, 11.0, 9.0, 29.66667, 9.0);
        }

        [Fact]
        public void ABlockOfCellsAcrossRowsRaisesThemInProportion()
        {
            DxfTable table = Table(out _);
            table.SetRowHeight(2, 12.0);
            table.SetRowHeight(3, 20.0);
            table.MergeCells(new DxfCellRange(2, 1, 3, 1));
            table.SetTextString(2, 1, "a\\Pb\\Pc\\Pd\\Pe\\Pf\\Pg\\Ph\\Pi\\Pj\\Pk\\Pl");

            table.RecomputeTableBlock();

            AssertRows(table, 11.0, 9.0, 33.77878, 56.29796);
        }

        [Fact]
        public void ARowHigherThanItsCellsAskStays_AndOneUnmergedIsRaisedForItsColumnAlone()
        {
            DxfTable table = Table(out _);
            table.SetRowHeight(3, 70.0);
            table.MergeCells(new DxfCellRange(2, 1, 2, 2));
            table.SetTextString(2, 1, Long);
            table.RecomputeTableBlock();
            AssertRows(table, 11.0, 9.0, 22.57367, 70.0);

            table.UnmergeCells(new DxfCellRange(2, 1, 2, 2));
            table.RecomputeTableBlock();

            AssertRows(table, 11.0, 9.0, 52.57367, 70.0);
        }

        [Fact]
        public void ABlockCellAsksItsBlocksHeight_AndAFittedOneNothing()
        {
            DxfTable table = Table(out DxfDatabase db);
            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(GeoPoint3.Origin, new GeoPoint3(10.0, 25.0, 0.0)));
            table.SetBlockTableRecord(2, 1, block, false);
            table.SetBlockScale(2, 1, 1.0);
            table.SetBlockTableRecord(3, 1, block, true);

            table.RecomputeTableBlock();

            AssertRows(table, 11.0, 9.0, 28.0, 9.0);
        }

        // AutoCAD 2021 keeps a block fitted to its cell in the format of the content (flag 0x100), and gave a row holding one
        // of 10 by 25 the height 28 where a DWG had lost it.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ABlockCellFittedOrNot_StaysSoInADwg(bool fitted)
        {
            DxfTable table = Table(out DxfDatabase db);
            var block = new DxfBlockTableRecord { Name = "MARK" };
            db.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(GeoPoint3.Origin, new GeoPoint3(10.0, 25.0, 0.0)));
            table.SetBlockTableRecord(2, 1, block, fitted);
            table.RecomputeTableBlock();

            using (var stream = new MemoryStream())
            {
                GeometryHelper.Dwg.DwgWriter.Write(db, stream, "AC1032");
                stream.Position = 0;
                DxfDatabase read = GeometryHelper.Dwg.DwgReader.Open(stream);

                Assert.Equal(fitted, read.ModelSpace.OfType<DxfTable>().Single().IsAutoScale(2, 1));
            }
        }

        [Fact]
        public void TheWordsAreDrawnWithTheRowsRaised()
        {
            DxfTable table = Table(out _);
            table.SetTextString(3, 1, Long);

            table.RecomputeTableBlock();

            double lowest = table.BlockTableRecord.OfType<DxfLine>().Min(l => Math.Min(l.StartPoint.Y, l.EndPoint.Y));
            Assert.Equal(-(11.0 + 9.0 + 9.0 + 52.57367), lowest, 4);
        }

        [Fact]
        public void WithNoFontsAndNoDrawingOfRows_TheRowsStay()
        {
            DxfTable table = Table(out _, fonts: false);
            table.SetTextString(2, 1, Long);
            table.RecomputeTableBlock();
            AssertRows(table, 9.0, 9.0, 9.0, 9.0);

            table = Table(out _);
            table.SetTextString(2, 1, Long);
            table.RecomputeTableBlockKeepingRows();
            // The title grew as the table was added, as AutoCAD lays out a table it makes.
            AssertRows(table, 11.0, 9.0, 9.0, 9.0);
        }

        // The words measured for one redraw are kept for the next: each change of what they are measured with asks them anew.
        [Theory]
        [InlineData("words")]
        [InlineData("column")]
        [InlineData("height")]
        [InlineData("font")]
        public void ATableDrawnBefore_AsksWhatItsWordsAskNow(string changed)
        {
            void Change(DxfTable t, DxfDatabase d)
            {
                switch (changed)
                {
                    case "words":
                        t.SetTextString(2, 1, Long + " " + Long);
                        break;
                    case "column":
                        t.SetColumnWidth(1, 20.0);
                        break;
                    case "height":
                        t.SetTextHeight(2, 1, 9.0);
                        break;
                    default:
                        d.TextStyleTable["Standard"].FileName = "cour.ttf";
                        break;
                }
            }

            DxfTable drawn = Table(out DxfDatabase db);
            drawn.SetTextString(2, 1, Long);
            drawn.RecomputeTableBlock();
            double before = drawn.RowHeight(2);
            Change(drawn, db);
            drawn.RecomputeTableBlock();

            DxfTable fresh = Table(out DxfDatabase other);
            fresh.SetTextString(2, 1, Long);
            Change(fresh, other);
            fresh.RecomputeTableBlock();

            Assert.True(fresh.RowHeight(2) > before);
            Assert.Equal(fresh.RowHeight(2), drawn.RowHeight(2), 6);
        }

        [Fact]
        public void ADrawingOpenedAndSaved_KeepsItsRows()
        {
            DxfTable table = Table(out DxfDatabase db);
            table.SetTextString(2, 1, Long);
            table.RecomputeTableBlockKeepingRows();
            string text = db.ToText();

            DxfDatabase read = DxfDatabase.Parse(text);
            read.FontSearchPath = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);

            Assert.Equal(text, read.ToText());
        }
    }
}
