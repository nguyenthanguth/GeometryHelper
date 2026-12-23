using System;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The block <see cref="DxfTable.RecomputeTableBlock"/> draws anew against the one AutoCAD 2021 draws of the same table,
    /// each rule measured with its <c>RecomputeTableBlock(true)</c>.
    /// </summary>
    public class DxfTablePictureAsAutoCadTests
    {
        private static DxfDatabase Metric()
        {
            var db = new DxfDatabase("AC1027");
            db.SetHeader("$MEASUREMENT", new DxfTypedValue(70, "1"));

            if (db.TableStyleDictionary == null)
            {
                db.NamedObjectsDictionary.SetAt("ACAD_TABLESTYLE", new DxfDBDictionary());
            }

            db.TableStyleDictionary.SetAt("Standard", new DxfTableStyle());
            return db;
        }

        /// <summary>A table of rows 10 high and columns 30 wide at the origin of a metric drawing.</summary>
        private static DxfTable Table(DxfDatabase db, int rows, int columns)
        {
            var table = new DxfTable(new GeoPoint3(0.0, 0.0, 0.0), rows, columns, 10.0, 30.0);
            db.ModelSpace.AppendEntity(table);
            return table;
        }

        private static DxfLine[] Lines(DxfTable table) => table.BlockTableRecord.OfType<DxfLine>().ToArray();

        private static bool At(DxfLine line, double x0, double y0, double x1, double y1) =>
            Math.Abs(line.StartPoint.X - x0) < 1E-9
            && Math.Abs(line.StartPoint.Y - y0) < 1E-9
            && Math.Abs(line.EndPoint.X - x1) < 1E-9
            && Math.Abs(line.EndPoint.Y - y1) < 1E-9;

        [Fact]
        public void AHiddenEdge_IsALineOnDefpoints_GreyAndOfNoWidth()
        {
            DxfDatabase db = Metric();
            DxfTable table = Table(db, 3, 2);
            table.SetGridVisibility(2, 0, DxfGridLineType.HorizontalTop, false);
            table.RecomputeTableBlock();

            DxfLine hidden = Assert.Single(Lines(table), l => At(l, 0.0, -20.0, 30.0, -20.0));
            Assert.Equal("Defpoints", hidden.Layer);
            Assert.Equal(8, hidden.ColorIndex);
            Assert.Equal(DxfLineWeight.LineWeight000, hidden.LineWeight);
            Assert.Equal("ByBlock", hidden.Linetype);
            DxfLine shown = Assert.Single(Lines(table), l => At(l, 30.0, -20.0, 60.0, -20.0));
            Assert.Equal("0", shown.Layer);
            Assert.True(db.LayerTable.Has("Defpoints"));
        }

        [Fact]
        public void TheBlock_EndsInALineOfNoLengthOnDefpoints()
        {
            DxfDatabase db = Metric();
            DxfTable table = Table(db, 3, 2);
            table.RecomputeTableBlock();

            var last = Assert.IsType<DxfLine>(table.BlockTableRecord.Cast<DxfEntity>().Last());
            Assert.True(At(last, 0.0, 0.0, 0.0, 0.0));
            Assert.Equal("Defpoints", last.Layer);
            Assert.Equal(8, last.ColorIndex);
        }

        [Fact]
        public void ThePartsOfTheBlock_AreOnTheTablesLayer_ItsLinesByBlockInLinetype()
        {
            DxfDatabase db = Metric();
            db.LayerTable.Add(new DxfLayerTableRecord { Name = "SCHEDULE" });
            DxfTable table = Table(db, 3, 2);
            table.Layer = "SCHEDULE";
            table.LineWeight = DxfLineWeight.LineWeight025;
            table.SetTextString(2, 0, "B-12");
            table.RecomputeTableBlock();

            DxfMText words = Assert.Single(table.BlockTableRecord.OfType<DxfMText>());
            Assert.Equal("SCHEDULE", words.Layer);
            Assert.Equal(DxfLineWeight.LineWeight025, words.LineWeight);
            DxfLine[] drawn = Lines(table).Where(l => l.Layer != "Defpoints").ToArray();
            Assert.All(drawn, l => Assert.Equal("SCHEDULE", l.Layer));
            Assert.All(drawn, l => Assert.Equal("ByBlock", l.Linetype));
        }

        [Fact]
        public void ACellGivenABackgroundColour_IsFilledWithIt()
        {
            DxfDatabase db = Metric();
            DxfTable table = Table(db, 3, 2);
            table.SetBackgroundColor(2, 0, DxfColor.OfIndex(3));

            // AutoCAD 2021 writes 63 and 283 0 with the flags 0x04 and 0x02.
            Assert.False(table.IsBackgroundColorNone(2, 0));
            Assert.Contains("\n 63\n3\n283\n0\n", db.ToText().Replace("\r\n", "\n"), StringComparison.Ordinal);
        }

        [Fact]
        public void TheFillOfACell_HasItsCornersDownItsLeftSideThenItsRight()
        {
            DxfDatabase db = Metric();
            DxfTable table = Table(db, 3, 2);
            table.SetBackgroundColor(2, 0, DxfColor.OfIndex(3));
            table.RecomputeTableBlock();

            DxfSolid fill = Assert.Single(table.BlockTableRecord.OfType<DxfSolid>());
            Assert.Equal(0.0, fill.GetPointAt(1).X, 9);
            Assert.Equal(-30.0, fill.GetPointAt(1).Y, 9);
            Assert.Equal(30.0, fill.GetPointAt(2).X, 9);
            Assert.Equal(-20.0, fill.GetPointAt(2).Y, 9);
        }

        [Fact]
        public void WordsTurnedAQuarter_AreAsWideAsTheirCellIsHigh()
        {
            DxfDatabase db = Metric();
            DxfTable table = Table(db, 3, 2);
            table.SetTextString(2, 0, "UP");
            table.SetTextRotation(2, 0, DxfRotationAngle.Degrees090);
            table.RecomputeTableBlock();

            DxfMText words = Assert.Single(table.BlockTableRecord.OfType<DxfMText>());
            Assert.Equal(Math.PI / 2.0, words.Rotation, 9);
            Assert.Equal(7.0, words.Width, 9);
        }

        [Fact]
        public void ATableStyleOfBottomToTop_DrawsItsRowsUpwards()
        {
            DxfDatabase db = Metric();
            var up = new DxfTableStyle { FlowDirection = DxfFlowDirection.BottomToTop };
            db.TableStyleDictionary.SetAt("UP", up);
            DxfTable table = Table(db, 3, 2);
            table.TableStyle = up;
            table.RecomputeTableBlock();

            Assert.Equal(DxfFlowDirection.BottomToTop, table.FlowDirection);
            Assert.Contains(Lines(table), l => At(l, 0.0, 30.0, 60.0, 30.0));
            Assert.DoesNotContain(Lines(table), l => l.StartPoint.Y < -1E-9);
        }

        [Fact]
        public void AStyleWhoseCellsNameNoTextStyle_GivesItsColoursAsItsOwn()
        {
            DxfDatabase db = Metric();
            var red = new DxfTableStyle();
            db.TableStyleDictionary.SetAt("RED", red);
            red.SetGridColor(DxfColor.OfIndex(1), DxfGridLineType.AllGridLines, DxfRowType.DataRow);

            // AutoCAD 2021 writes no 7 for a cell of a style whose text style has no name.
            string text = db.ToText().Replace("\r\n", "\n").Replace("  7\nStandard\n140\n", "140\n");
            DxfDatabase read = DxfDatabase.Parse(text);
            var style = (DxfTableStyle)read.TableStyleDictionary["RED"];

            Assert.Equal(1, style.GridColor(DxfGridLineType.HorizontalInside, DxfRowType.DataRow).ColorIndex);
            Assert.Equal(4.5, style.TextHeight(DxfRowType.DataRow));
        }

        [Fact]
        public void ACellOfAFileBeforeR2008_WithAnEmptyShownText_ShowsItsText()
        {
            DxfDatabase db = Metric();
            DxfTable table = Table(db, 3, 2);
            table.SetTextString(2, 0, "B-12");

            string text = db.ToText().Replace("\r\n", "\n").Replace("302\nB-12\n", "302\n\n");
            DxfDatabase read = DxfDatabase.Parse(text);
            DxfTable back = read.ModelSpace.OfType<DxfTable>().Single();
            back.RecomputeTableBlock();

            Assert.Equal("B-12", back.TextString(2, 0));
            Assert.Equal("B-12", Assert.Single(back.BlockTableRecord.OfType<DxfMText>()).Contents);
        }

        [Fact]
        public void ACellOfAFieldWithNoTextOfItsOwn_ShowsWhatTheFieldLastShowed()
        {
            DxfDatabase db = Metric();
            DxfTable table = Table(db, 3, 2);
            table.SetTextString(2, 0, "B-12");
            table.SetFieldCode(2, 0, 0, "%<\\AcVar Lastsavedby>%");

            // AutoCAD 2021 writes such a cell with an empty text, and "----" after the value of a field it could not work out.
            string text = db.ToText().Replace("\r\n", "\n");
            text = text.Replace("  1\nB-12\n", "  1\n\n").Replace("302\nB-12\n", "302\n\n");
            text = text.Replace("304\nACVALUE_END\n301\n\n", "304\nACVALUE_END\n301\n----\n");
            DxfDatabase read = DxfDatabase.Parse(text);
            DxfTable back = read.ModelSpace.OfType<DxfTable>().Single();
            back.RecomputeTableBlock();

            Assert.Equal("----", Assert.Single(back.BlockTableRecord.OfType<DxfMText>()).Contents);
        }

        [Fact]
        public void ABlockFlatOneWay_IsNotFittedToItsCell()
        {
            DxfDatabase db = Metric();
            var rule = new DxfBlockTableRecord { Name = "RULE" };
            db.BlockTable.Add(rule);
            rule.AppendEntity(new DxfLine(new GeoPoint3(0.0, 0.0, 0.0), new GeoPoint3(5.0, 0.0, 0.0)));
            DxfTable table = Table(db, 3, 2);
            table.SetBlockTableRecord(2, 0, rule, true);
            table.RecomputeTableBlock();

            DxfBlockReference insert = Assert.Single(table.BlockTableRecord.OfType<DxfBlockReference>());
            Assert.Equal(1.0, insert.ScaleFactors.X, 9);
        }

        [Fact]
        public void ADrawingWithNoContinuousRecordAndNoDefpoints_IsDrawnAllTheSame()
        {
            DxfDatabase db = Metric();
            Table(db, 3, 2);

            // The table drew its picture as it was appended: both records are taken out of the text again.
            string text = WithoutRecord(db.ToText().Replace("\r\n", "\n"), "LTYPE", "Continuous");
            DxfDatabase read = DxfDatabase.Parse(WithoutRecord(text, "LAYER", "Defpoints"));
            DxfTable back = read.ModelSpace.OfType<DxfTable>().Single();
            Assert.False(read.LinetypeTable.Has("Continuous"));
            Assert.False(read.LayerTable.Has("Defpoints"));
            back.RecomputeTableBlock();

            Assert.NotEmpty(Lines(back));
            Assert.True(read.LinetypeTable.Has("Continuous"));
            Assert.True(read.LayerTable.Has("Defpoints"));
        }

        [Fact]
        public void ADrawingWithNoTables_IsDrawnAllTheSame()
        {
            DxfDatabase db = Metric();
            Table(db, 3, 2);

            string text = db.ToText().Replace("\r\n", "\n");
            int from = text.IndexOf("  0\nSECTION\n  2\nTABLES\n", StringComparison.Ordinal);
            int to = text.IndexOf("\n  0\nENDSEC\n", from, StringComparison.Ordinal) + "\n  0\nENDSEC\n".Length;
            DxfDatabase read = DxfDatabase.Parse(text.Remove(from, to - from));
            DxfTable back = read.ModelSpace.OfType<DxfTable>().Single();
            back.RecomputeTableBlock();

            Assert.NotEmpty(Lines(back));
        }

        /// <summary>A DXF without the record of a table of one name.</summary>
        private static string WithoutRecord(string text, string table, string record)
        {
            for (int from = 0; ; )
            {
                from = text.IndexOf("\n  0\n" + table + "\n", from + 1, StringComparison.Ordinal);
                int to = text.IndexOf("\n  0\n", from + 1, StringComparison.Ordinal);

                if (text.Substring(from, to - from).Contains("\n  2\n" + record + "\n"))
                {
                    return text.Remove(from, to - from);
                }
            }
        }

        [Fact]
        public void TheTopOfARowMergedAfterItsFirstCellWasGivenALook_IsThatLookAllAlong()
        {
            DxfDatabase db = Metric();
            DxfTable table = Table(db, 3, 4);
            table.SetGridVisibility(2, 0, DxfGridLineType.HorizontalTop, false);
            table.MergeCells(new DxfCellRange(2, 0, 2, 3));
            table.RecomputeTableBlock();

            Assert.Single(Lines(table), l => At(l, 0.0, -20.0, 120.0, -20.0) && l.Layer == "Defpoints");
        }

        [Fact]
        public void TheTopAndLeftOfAMergedBlock_AreThoseOfItsFirstCellAllAlong()
        {
            DxfDatabase db = Metric();
            DxfTable table = Table(db, 6, 5);
            table.SetGridColor(2, 1, DxfGridLineType.HorizontalTop, DxfColor.OfIndex(1));
            table.SetGridColor(2, 1, DxfGridLineType.VerticalLeft, DxfColor.OfIndex(3));
            table.SetGridColor(2, 1, DxfGridLineType.HorizontalBottom, DxfColor.OfIndex(5));
            table.SetGridColor(2, 1, DxfGridLineType.VerticalRight, DxfColor.OfIndex(6));
            table.MergeCells(new DxfCellRange(2, 1, 4, 3));
            table.RecomputeTableBlock();

            // The first cell's bottom and right lie inside the block, and give the block's far sides nothing.
            Assert.DoesNotContain(Lines(table), l => l.ColorIndex == 5 || l.ColorIndex == 6);

            Assert.Single(Lines(table), l => At(l, 30.0, -20.0, 120.0, -20.0) && l.ColorIndex == 1);
            Assert.Single(Lines(table), l => At(l, 30.0, -20.0, 30.0, -50.0) && l.ColorIndex == 3);
        }

        [Fact]
        public void TheBottomAndRightOfAMergedBlockOnTheTablesEdge_AreThoseOfItsFirstCellAlongThatEdge()
        {
            DxfDatabase db = Metric();
            DxfTable bottom = Table(db, 6, 5);
            bottom.MergeCells(new DxfCellRange(5, 0, 5, 4));
            bottom.SetGridColor(5, 0, DxfGridLineType.HorizontalBottom, DxfColor.OfIndex(1));
            bottom.SetGridColor(5, 1, DxfGridLineType.HorizontalBottom, DxfColor.OfIndex(5));
            bottom.RecomputeTableBlock();

            Assert.Single(Lines(bottom), l => At(l, 0.0, -60.0, 150.0, -60.0) && l.ColorIndex == 1);
            Assert.DoesNotContain(Lines(bottom), l => l.ColorIndex == 5);

            DxfTable right = Table(db, 6, 5);
            right.MergeCells(new DxfCellRange(1, 4, 5, 4));
            right.SetGridColor(1, 4, DxfGridLineType.VerticalRight, DxfColor.OfIndex(1));
            right.SetGridColor(2, 4, DxfGridLineType.VerticalRight, DxfColor.OfIndex(5));
            right.RecomputeTableBlock();

            Assert.Single(Lines(right), l => At(l, 150.0, -10.0, 150.0, -60.0) && l.ColorIndex == 1);
            Assert.DoesNotContain(Lines(right), l => l.ColorIndex == 5);
        }

        [Theory]
        [InlineData(DxfRowType.HeaderRow, DxfGridLineType.HorizontalBottom)]
        [InlineData(DxfRowType.DataRow, DxfGridLineType.HorizontalTop)]
        public void TheLineBetweenTwoKindsOfRow_IsHiddenWhereEitherStyleHidesIt_UnlessACellShowsIt(
            DxfRowType kind,
            DxfGridLineType side
        )
        {
            DxfDatabase db = Metric();
            var style = new DxfTableStyle();
            db.TableStyleDictionary.SetAt("H", style);
            style.SetGridVisibility(false, side, kind);
            DxfTable table = Table(db, 4, 2);
            table.TableStyle = style;
            table.SetGridVisibility(2, 1, DxfGridLineType.HorizontalTop, true);
            table.RecomputeTableBlock();

            Assert.Single(Lines(table), l => At(l, 0.0, -20.0, 30.0, -20.0) && l.Layer == "Defpoints");
            Assert.Single(Lines(table), l => At(l, 30.0, -20.0, 60.0, -20.0) && l.Layer == "0");
        }

        [Fact]
        public void TheTablesOwnLineInside_IsDrawnOnlyWithAnOuterOneBesideIt()
        {
            DxfDatabase db = Metric();
            DxfTable table = Table(db, 4, 2);
            table.SetGridVisibility(false, DxfGridLineType.HorizontalInside, DxfRowType.DataRow);
            table.SetGridColor(DxfColor.OfIndex(4), DxfGridLineType.VerticalInside, DxfRowType.DataRow);
            table.RecomputeTableBlock();

            Assert.DoesNotContain(Lines(table).Take(Lines(table).Length - 1), l => l.Layer == "Defpoints");
            Assert.DoesNotContain(Lines(table), l => l.ColorIndex == 4);

            table.SetGridColor(DxfColor.OfIndex(4), DxfGridLineType.VerticalLeft, DxfRowType.DataRow);
            table.RecomputeTableBlock();

            Assert.Single(Lines(table), l => At(l, 30.0, -20.0, 30.0, -40.0) && l.ColorIndex == 4);
        }

        [Fact]
        public void TheWordsOfAFieldInACell_AreEscapedAsMText()
        {
            DxfDatabase db = Metric();
            DxfTable table = Table(db, 3, 2);
            table.SetTextString(2, 0, "B-12");
            table.SetFieldCode(2, 0, 0, "%<\\AcVar Lastsavedby>%");

            string text = db.ToText().Replace("\r\n", "\n");
            text = text.Replace("  1\nB-12\n", "  1\n\n").Replace("302\nB-12\n", "302\n\n");
            text = text.Replace("304\nACVALUE_END\n301\n\n", "304\nACVALUE_END\n301\nC:\\{a}\n");
            DxfDatabase read = DxfDatabase.Parse(text);
            DxfTable back = read.ModelSpace.OfType<DxfTable>().Single();
            back.RecomputeTableBlock();

            Assert.Equal("C:\\\\\\{a\\}", Assert.Single(back.BlockTableRecord.OfType<DxfMText>()).Contents);
        }
    }
}
