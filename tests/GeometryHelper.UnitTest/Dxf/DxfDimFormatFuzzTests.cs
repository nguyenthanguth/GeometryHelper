using System;
using GeometryHelper.Dxf;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The half a dimension's words round up, as AutoCAD 2021 rounds it: a measurement is taken 1E-10 further from nought, and
    /// by one part in 1E10 under one (measured with real dimensions in its console).
    /// </summary>
    public class DxfDimFormatFuzzTests
    {
        private static DxfRotatedDimension Linear(int places)
        {
            var db = DxfDatabase.Parse(DxfDimensionDrawings.R2018);
            DxfRotatedDimension dim = ByHandle<DxfRotatedDimension>(db, "61");
            dim.Dimlunit = 2;
            dim.Dimdec = places;
            dim.Dimzin = 0;
            dim.Dimrnd = 0.0;
            dim.Dimlfac = 1.0;
            dim.Dimpost = string.Empty;
            dim.Dimdsep = '.';
            dim.Dimalt = false;
            dim.Dimtol = false;
            dim.Dimlim = false;
            dim.Dimtolj = 0;
            return dim;
        }

        [Theory]
        [InlineData(4.4999999999999, 0, "5")]
        [InlineData(4.4999999999, 0, "5")]
        [InlineData(4.49999999985, 0, "4")]
        [InlineData(4.0000499999, 4, "4.0001")]
        [InlineData(4.00004999985, 4, "4.0000")]
        [InlineData(400.4999999999, 0, "401")]
        // Under one the step is one part in 1E10 of the measurement.
        [InlineData(0.49999999996, 0, "1")]
        [InlineData(0.4999999999, 0, "0")]
        [InlineData(0.0049999999999, 2, "0.01")]
        [InlineData(0.004999999999, 2, "0.00")]
        public void AHalfJustMissed_RoundsUp(double measurement, int places, string expected) =>
            Assert.Equal(expected, Linear(places).FormatMeasurement(measurement, string.Empty));

        [Fact]
        public void ALimitTakesTheStepAndAToleranceDoesNot()
        {
            DxfRotatedDimension dim = Linear(0);
            dim.Dimtdec = 0;
            dim.Dimlim = true;
            dim.Dimtp = 1.0;
            dim.Dimtm = 0.0;

            Assert.Contains("\\S6^5;", dim.FormatMeasurement(4.4999999999, string.Empty));

            dim.Dimlim = false;
            dim.Dimtol = true;
            dim.Dimtp = 4.4999999999;
            dim.Dimtm = 4.4999999999;

            Assert.Contains("\u00B14", dim.FormatMeasurement(10.0, string.Empty));
        }

        // An angle of a degree or more is taken 1E-10 radians further, 5.7E-9 degrees, whatever it is written in.
        [Theory]
        [InlineData(4.5 - 5E-9, 0, "5")]
        [InlineData(4.5 - 7E-9, 0, "4")]
        [InlineData(0.5 - 4E-11, 0, "1")]
        [InlineData(0.5 - 1E-10, 0, "0")]
        public void AnAngle_TakesItsStepInRadians(double degrees, int places, string expected)
        {
            var db = DxfDatabase.Parse(DxfDimensionDrawings.R2018);
            DxfPoint3AngularDimension dim = ByHandle<DxfPoint3AngularDimension>(db, "99");
            dim.Dimaunit = 0;
            dim.Dimadec = places;
            dim.Dimazin = 0;
            dim.Dimpost = string.Empty;
            dim.Dimdsep = '.';
            dim.Dimtol = false;
            dim.Dimlim = false;
            dim.Dimtolj = 0;

            Assert.Equal(expected + "\u00B0", dim.FormatMeasurement(degrees * Math.PI / 180.0, string.Empty));
        }
    }
}
