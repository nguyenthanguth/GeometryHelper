using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The margins a cell is drawn with, as the editor of an application asks for them, and one override of a table taken
    /// back, as it gives a table its own back after scaling it into a reference and out again.
    /// </summary>
    public class DxfTableCellMarginTests
    {
        private static DxfTable Table(DxfDatabase db) => db.ModelSpace.OfType<DxfTable>().Single();

        private static DxfDatabase Styled()
        {
            var db = new DxfDatabase("AC1032");
            db.SetHeader("$MEASUREMENT", new DxfTypedValue(70, "1"));
            db.NamedObjectsDictionary.SetAt("ACAD_TABLESTYLE", new DxfDBDictionary());
            db.TableStyleDictionary.SetAt(
                "Standard",
                new DxfTableStyle { HorizontalCellMargin = 1.0, VerticalCellMargin = 0.8 }
            );
            db.ModelSpace.AppendEntity(new DxfTable(GeoPoint3.Origin, 3, 2, 10.0, 30.0));
            return db;
        }

        private static DxfDatabase Again(DxfDatabase db) => DxfDatabase.Parse(db.ToText());

        private static (double, double) Margins(DxfTable table, int row, int column)
        {
            table.CellMargins(row, column, out double across, out double down);
            return (Math.Round(across, 9), Math.Round(down, 9));
        }

        // The drawing with the map's data rows given margins of their own, as AutoCAD's Table Style dialog sets them.
        private static DxfDatabase DataMargins(DxfDatabase db, double down, double across)
        {
            // A cell style of the user's makes the style hold its CELLSTYLEMAP.
            ((DxfTableStyle)Table(db).TableStyle).AddCellStyle("Notes", "Data");
            string text = db.ToText();
            int data = 0;
            string[] lines = text.Split('\n');

            for (int i = 0; i + 9 < lines.Length; i++)
            {
                // The map's cell styles give their names after their margins and lines.
                if (lines[i].Trim() == "CELLMARGIN_BEGIN" && EntryName(lines, i) == "_DATA")
                {
                    for (int n = 0; n < 4; n++)
                    {
                        lines[i + 2 + 2 * n] = (n % 2 == 0 ? down : across).ToString("0.0###") + "\r";
                    }

                    data++;
                }
            }

            Assert.Equal(1, data);
            return DxfDatabase.Parse(string.Join("\n", lines));
        }

        private static string EntryName(string[] lines, int from) =>
            lines.Skip(from).Select(l => l.Trim()).FirstOrDefault(l => l == "_TITLE" || l == "_HEADER" || l == "_DATA");

        [Fact]
        public void EachCell_HasTheMarginsItIsDrawnWith_AKindTheMapGivesOthers_AndAMergedBlockItsOwnRow()
        {
            DxfDatabase db = DataMargins(Styled(), 2.0, 2.5);
            DxfTable table = Table(db);

            Assert.Equal((1.0, 0.8), Margins(table, 1, 1));
            Assert.Equal((2.5, 2.0), Margins(table, 2, 0));

            table.MergeCells(new DxfCellRange(table, 1, 0, 2, 0));

            Assert.Equal((1.0, 0.8), Margins(table, 2, 0));
        }

        [Fact]
        public void ATableOfItsOwnMargins_GivesThemToEveryCell_AndTheyAreReadAgainAfterAChange()
        {
            DxfDatabase db = Styled();
            DxfTable table = Table(db);
            Assert.Equal((1.0, 0.8), Margins(table, 2, 1));

            table.TransformBy(GeoTransform3.Scaling(2.0));

            Assert.Equal((2.0, 1.6), Margins(table, 2, 1));
        }

        [Fact]
        public void TheMarginsAreThoseTheWordsAreDrawnAt()
        {
            DxfDatabase db = DataMargins(Styled(), 2.0, 2.5);
            DxfTable table = Table(db);
            table.SetTextString(2, 0, "data");
            table.SetAlignment(2, 0, DxfCellAlignment.TopLeft);
            table.RecomputeTableBlock();

            Margins(table, 2, 0);
            DxfMText words = table.BlockTableRecord.OfType<DxfMText>().Single();

            Assert.Equal(2.5, words.Location.X, 9);
        }

        [Fact]
        public void AScaledTablesMarginsAndHeights_AreTakenBack_OneAtATime()
        {
            DxfDatabase db = Styled();
            DxfTable table = Table(db);
            table.SetCellState(1, 0, DxfCellState.ContentLocked);
            table.TransformBy(GeoTransform3.Scaling(2.0));
            table.TransformBy(GeoTransform3.Scaling(0.5));

            table.RemoveTableStyleOverride(DxfTableStyleOverride.HorizontalCellMargin);

            Assert.DoesNotContain(DxfTableStyleOverride.HorizontalCellMargin, table.TableStyleOverrides());
            Assert.Contains(DxfTableStyleOverride.VerticalCellMargin, table.TableStyleOverrides());

            foreach (
                DxfTableStyleOverride held in new[]
                {
                    DxfTableStyleOverride.VerticalCellMargin,
                    DxfTableStyleOverride.TitleRowTextHeight,
                    DxfTableStyleOverride.HeaderRowTextHeight,
                    DxfTableStyleOverride.DataRowTextHeight,
                }
            )
            {
                table.RemoveTableStyleOverride(held);
            }

            // AutoCAD reads the margins of a table with a TABLECONTENT from it: it holds none again, as before the scaling.
            Assert.DoesNotContain("CELLMARGIN_BEGIN", Content(db));
            DxfTable read = Table(Again(db));
            Assert.Empty(read.TableStyleOverrides());
            Assert.Equal((1.0, 0.8), Margins(read, 2, 1));

            // The table's style changed afterwards reaches it: the TABLECONTENT holds no margin of the table's.
            var style = (DxfTableStyle)read.TableStyle;
            style.HorizontalCellMargin = 3.0;
            Assert.Equal((3.0, 0.8), Margins(read, 2, 1));
        }

        private static string Content(DxfDatabase db) =>
            Records(db.ToText()).Single(r => r.StartsWith("  0\nTABLECONTENT\n", StringComparison.Ordinal));

        [Fact]
        public void ATurnedTablesFlow_IsTakenBack()
        {
            DxfDatabase db = Styled();
            DxfTable table = Table(db);
            table.TransformBy(GeoTransform3.Scaling(1.0, -1.0, 1.0));
            Assert.Equal(DxfFlowDirection.BottomToTop, table.FlowDirection);

            table.RemoveTableStyleOverride(DxfTableStyleOverride.FlowDirection);

            Assert.Equal(DxfFlowDirection.TopToBottom, Table(Again(db)).FlowDirection);
            Assert.Empty(table.TableStyleOverrides());
        }

        [Fact]
        public void ATableMirroredAndBack_HoldsNoFlowOfItsOwn()
        {
            DxfDatabase db = Styled();
            DxfTable table = Table(db);
            table.TransformBy(GeoTransform3.Scaling(1.0, -1.0, 1.0));
            table.TransformBy(GeoTransform3.Scaling(1.0, -1.0, 1.0));

            // AutoCAD 2021: overrides none after the second mirror (93 0, no 70).
            Assert.Equal(DxfFlowDirection.TopToBottom, table.FlowDirection);
            Assert.Empty(Table(Again(db)).TableStyleOverrides());
        }

        [Fact]
        public void ACopyInAnotherDrawing_DoesNotKeepTheOneItCameFrom()
        {
            var target = new DxfDatabase("AC1032");
            WeakReference source = CopyFromADroppedDrawing(target);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            Assert.False(source.IsAlive);
            Assert.Single(target.ModelSpace.OfType<DxfTable>());
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static WeakReference CopyFromADroppedDrawing(DxfDatabase target)
        {
            DxfDatabase db = Styled();
            var copy = (DxfTable)Table(db).Clone();
            Assert.Equal(DxfFlowDirection.TopToBottom, copy.FlowDirection);
            target.ModelSpace.AppendEntity(copy);
            return new WeakReference(db);
        }

        [Fact]
        public void ADrawingWithATableMadeInCode_IsNotKept()
        {
            WeakReference drawing = DroppedDrawing();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            Assert.False(drawing.IsAlive);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static WeakReference DroppedDrawing() => new WeakReference(Styled());

        [Fact]
        public void AnotherOverride_IsRefused()
        {
            DxfTable table = Table(Styled());

            Assert.Throws<ArgumentException>(() => table.RemoveTableStyleOverride(DxfTableStyleOverride.TitleRowColor));
        }
    }
}
