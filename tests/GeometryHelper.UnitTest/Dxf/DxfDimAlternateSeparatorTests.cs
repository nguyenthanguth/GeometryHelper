using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The separator and the units of the alternate measurement, as AutoCAD 2021 wrote them in its console for a dimension of
    /// 70.438: DIMDSEP goes into them only where the dimension's own units are decimal, and the tolerances of the Windows
    /// desktop's alternate units are architectural ones.
    /// </summary>
    public class DxfDimAlternateSeparatorTests
    {
        [Theory]
        [InlineData(1, 1, ',', "7.0438E+01 [1.789E+03]")]
        [InlineData(1, 2, ',', "7.0438E+01 [1789.125]")]
        [InlineData(1, 8, ',', "7.0438E+01 [1789.125]")]
        [InlineData(2, 1, ',', "70,4380 [1,789E+03]")]
        [InlineData(2, 2, ',', "70,4380 [1789,125]")]
        [InlineData(2, 2, '.', "70.4380 [1789.125]")]
        [InlineData(2, 8, ',', "70,4380 [1789,125]")]
        [InlineData(3, 2, ',', "5'-10.4380\" [1789.125]")]
        [InlineData(4, 2, ',', "5'-10{\\H1x;\\S7/16;}\" [1789.125]")]
        [InlineData(5, 8, ',', "70{\\H1x;\\S7/16;} [1789.125]")]
        public void TheAlternateMeasurement_TakesDimdsepWhereTheDimensionsOwnUnitsAreDecimal(
            int units,
            int alternate,
            char separator,
            string expected
        )
        {
            DxfRotatedDimension dimension = Dimension(units, alternate, separator);

            Assert.Equal(expected, dimension.FormatMeasurement(70.438, string.Empty).Replace("\\A1;", string.Empty));
        }

        [Theory]
        [InlineData(1, "1789.125\\S+1'-0 1\\/2\"^-6 1\\/2\";")]
        [InlineData(3, "1789.125\\S+1'-0 3\\/4\"^-6 3\\/8\";")]
        public void TheTolerancesOfTheDesktopsAlternateUnits_AreArchitectural(int places, string expected)
        {
            DxfRotatedDimension dimension = Dimension(2, 8, '.');
            dimension.Dimalttd = places;
            dimension.Dimtol = true;
            dimension.Dimtp = 0.5;
            dimension.Dimtm = 0.25;
            dimension.Dimtdec = 3;

            Assert.Contains(expected, dimension.FormatMeasurement(70.438, string.Empty));
        }

        private static DxfRotatedDimension Dimension(int units, int alternate, char separator) =>
            new DxfRotatedDimension
            {
                Dimalt = true,
                Dimaltf = 25.4,
                Dimaltd = 3,
                Dimalttd = 3,
                Dimdec = 4,
                Dimzin = 0,
                Dimaltz = 0,
                Dimalttz = 0,
                Dimtzin = 0,
                Dimlunit = units,
                Dimaltu = alternate,
                Dimdsep = separator,
                Dimpost = string.Empty,
                Dimapost = string.Empty,
            };
    }
}
