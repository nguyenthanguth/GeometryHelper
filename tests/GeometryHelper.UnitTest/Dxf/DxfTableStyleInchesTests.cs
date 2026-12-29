using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A table style made in code and added to a drawing of inches takes AutoCAD's Standard of inches, the values AutoCAD 2021's
    /// <c>new TableStyle()</c> has: margins of 0.06, the title 0.25 and the header and the data 0.18 high.
    /// </summary>
    public class DxfTableStyleInchesTests
    {
        private static DxfTableStyle Added(DxfMeasurementValue measurement, DxfTableStyle style)
        {
            var db = new DxfDatabase("AC1032") { Measurement = measurement };
            db.NamedObjectsDictionary.SetAt("ACAD_TABLESTYLE", new DxfDBDictionary());
            db.TableStyleDictionary.SetAt("GH", style);
            return (DxfTableStyle)db.TableStyleDictionary.GetAt("GH");
        }

        [Fact]
        public void AStyleAddedToADrawingOfInches_TakesTheStandardOfInches()
        {
            DxfTableStyle style = Added(DxfMeasurementValue.English, new DxfTableStyle());
            Assert.Equal(0.06, style.HorizontalCellMargin, 9);
            Assert.Equal(0.06, style.VerticalCellMargin, 9);
            Assert.Equal(0.25, style.TextHeight(DxfRowType.TitleRow), 9);
            Assert.Equal(0.18, style.TextHeight(DxfRowType.HeaderRow), 9);
            Assert.Equal(0.18, style.TextHeight(DxfRowType.DataRow), 9);
        }

        [Fact]
        public void WhatWasSetBeforeItIsAdded_Stays()
        {
            var made = new DxfTableStyle { HorizontalCellMargin = 1.5 };
            made.SetTextHeight(6.0, DxfRowType.TitleRow);
            DxfTableStyle style = Added(DxfMeasurementValue.English, made);
            Assert.Equal(1.5, style.HorizontalCellMargin, 9);
            Assert.Equal(6.0, style.TextHeight(DxfRowType.TitleRow), 9);
            Assert.Equal(0.06, style.VerticalCellMargin, 9);
            Assert.Equal(0.18, style.TextHeight(DxfRowType.DataRow), 9);
        }

        [Fact]
        public void AStyleAddedToADrawingOfMillimetres_IsAsItWas()
        {
            DxfTableStyle style = Added(DxfMeasurementValue.Metric, new DxfTableStyle());
            Assert.Equal(1.5, style.HorizontalCellMargin, 9);
            Assert.Equal(6.0, style.TextHeight(DxfRowType.TitleRow), 9);
            Assert.Equal(4.5, style.TextHeight(DxfRowType.DataRow), 9);
        }

        [Fact]
        public void TheStyleInNoDrawing_KeepsItsOwnValues()
        {
            var made = new DxfTableStyle();
            Added(DxfMeasurementValue.English, new DxfTableStyle());
            Assert.Equal(1.5, made.HorizontalCellMargin, 9);
        }
    }
}
