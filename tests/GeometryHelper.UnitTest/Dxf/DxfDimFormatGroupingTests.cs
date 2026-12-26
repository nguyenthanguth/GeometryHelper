using System.Globalization;
using System.Threading;
using GeometryHelper.Dxf;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The figures grouped in a dimension's words, and the noughts of degrees, minutes and seconds, as AutoCAD 2021 writes
    /// them under an en-US Windows.
    /// </summary>
    public class DxfDimFormatGroupingTests
    {
        [Theory]
        // In a dimension of the desktop's units every number is grouped; in another none, the alternate desktop's neither.
        [InlineData(6, 2, "1,234.563 [1,524,067.406]")]
        [InlineData(6, 7, "1,234.563 [1,524,067 3/8]")]
        [InlineData(6, 6, "1,234.563 [127,005'-7 3/8\"]")]
        [InlineData(6, 1, "1,234.563 [1.524E+06]")]
        [InlineData(2, 8, "1234.563 [1524067.406]")]
        [InlineData(2, 2, "1234.563 [1524067.406]")]
        public void TheFiguresAreGroupedByTheDimensionsUnits(int units, int alternate, string expected)
        {
            CultureInfo saved = CultureInfo.CurrentCulture;

            try
            {
                Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
                DxfDatabase db = DxfDatabase.Parse(DxfDimensionDrawings.R2018);
                DxfRotatedDimension dim = ByHandle<DxfRotatedDimension>(db, "61");
                dim.Dimlunit = units;
                dim.Dimdec = 3;
                dim.Dimzin = 0;
                dim.Dimrnd = 0.0;
                dim.Dimlfac = 1.0;
                dim.Dimpost = string.Empty;
                dim.Dimtol = false;
                dim.Dimlim = false;
                dim.Dimfrac = 0;
                dim.Dimalt = true;
                dim.Dimaltf = 1234.5;
                dim.Dimaltd = 3;
                dim.Dimaltz = 0;
                dim.Dimaltu = alternate;
                dim.Dimaltrnd = 0.0;
                dim.Dimapost = string.Empty;
                dim.Dimdsep = '.';

                Assert.Equal(expected, dim.FormatMeasurement(1234.5625, string.Empty));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Theory]
        [InlineData(5, "14°0'0.0\"")]
        [InlineData(6, "14°0'0.00\"")]
        public void TheNoughtsOfTheSecondsStayUnderDimazin(int places, string expected)
        {
            DxfDatabase db = DxfDatabase.Parse(DxfDimensionDrawings.R2018);
            DxfPoint3AngularDimension dim = ByHandle<DxfPoint3AngularDimension>(db, "99");
            dim.Dimpost = string.Empty;
            dim.Dimtol = false;
            dim.Dimlim = false;
            dim.Dimalt = false;
            dim.Dimaunit = 1;
            dim.Dimadec = places;
            dim.Dimazin = 3;
            dim.Dimdsep = '.';

            Assert.Equal(expected, dim.FormatMeasurement(14.0 * System.Math.PI / 180.0, string.Empty));
        }
    }
}
