using GeometryHelper.Dxf;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Dimension words of lengths of 1E5 and more, as AutoCAD 2021 writes them: a length a hair under a half is rounded up
    /// within 1E-10 and about one and a half units of its sixteenth figure (2.5E-10 at 100000, 1.5E-8 at 1E7), and DIMRND
    /// takes no such step.
    /// </summary>
    public class DxfDimFormatLargeTests
    {
        private static string Words(double value, double rnd)
        {
            DxfDatabase db = DxfDatabase.Parse(DxfDimensionDrawings.R2018);
            DxfRotatedDimension dim = ByHandle<DxfRotatedDimension>(db, "61");
            dim.Dimlunit = 2;
            dim.Dimdec = 0;
            dim.Dimzin = 0;
            dim.Dimrnd = rnd;
            dim.Dimlfac = 1.0;
            dim.Dimpost = string.Empty;
            dim.Dimalt = false;
            dim.Dimtol = false;
            dim.Dimlim = false;
            return dim.FormatMeasurement(value, string.Empty);
        }

        [Theory]
        [InlineData(100000.5, 2.0E-10, "100001")]
        [InlineData(100000.5, 3.5E-10, "100000")]
        [InlineData(300000.5, 4.0E-10, "300000")]
        [InlineData(1000000.5, 1.0E-9, "1000001")]
        [InlineData(1000000.5, 5.0E-9, "1000000")]
        [InlineData(10000000.5, 1.0E-8, "10000001")]
        [InlineData(10000000.5, 3.0E-8, "10000000")]
        public void ALengthAHairUnderAHalfIsRoundedAsAutoCadRoundsIt(double half, double under, string expected) =>
            Assert.Equal(expected, Words(half - under, 0.0));

        [Theory]
        [InlineData(100001.5, 1.0E-10, "100001")]
        [InlineData(100001.5, 0.0, "100002")]
        [InlineData(1000001.5, 1.0E-9, "1000001")]
        public void DimrndRoundsALargeLengthAsItIs(double half, double under, string expected) =>
            Assert.Equal(expected, Words(half - under, 1.0));
    }
}
