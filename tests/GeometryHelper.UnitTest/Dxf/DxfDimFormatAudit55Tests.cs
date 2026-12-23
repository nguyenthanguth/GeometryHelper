using System.Globalization;
using System.Threading;
using GeometryHelper.Dxf;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Dimension text formatting verified against AutoCAD 2021 (audit55 row M1):
    /// leading-only zero suppression on zero values (<c>DIMZIN=4</c>, <c>DIMALTZ=4</c>, <c>DIMTZIN=4</c>,
    /// <c>DIMALTTZ=4</c>, <c>DIMAZIN=1</c>), including engineering zero and whole-foot measurements.
    /// </summary>
    public class DxfDimFormatAudit55Tests
    {
        private static DxfRotatedDimension Linear(out DxfDatabase db)
        {
            db = DxfDatabase.Parse(DxfDimensionDrawings.R2018);
            DxfRotatedDimension dim = ByHandle<DxfRotatedDimension>(db, "61");
            Plain(dim);
            return dim;
        }

        private static DxfPoint3AngularDimension Angular(out DxfDatabase db)
        {
            db = DxfDatabase.Parse(DxfDimensionDrawings.R2018);
            DxfPoint3AngularDimension dim = ByHandle<DxfPoint3AngularDimension>(db, "99");
            Plain(dim);
            return dim;
        }

        private static void Plain(DxfDimension dim)
        {
            dim.Dimlunit = 2;
            dim.Dimdec = 4;
            dim.Dimzin = 0;
            dim.Dimrnd = 0.0;
            dim.Dimlfac = 1.0;
            dim.Dimpost = string.Empty;
            dim.Dimalt = false;
            dim.Dimaltf = 25.4;
            dim.Dimaltd = 3;
            dim.Dimaltu = 2;
            dim.Dimaltz = 0;
            dim.Dimaltrnd = 0.0;
            dim.Dimalttd = 3;
            dim.Dimalttz = 0;
            dim.Dimapost = string.Empty;
            dim.Dimdsep = '.';
            dim.Dimfrac = 0;
            dim.Dimaunit = 0;
            dim.Dimadec = 4;
            dim.Dimazin = 0;
            dim.Dimtol = false;
            dim.Dimlim = false;
            dim.Dimtp = 0.0;
            dim.Dimtm = 0.0;
            dim.Dimtolj = 1;
            dim.Dimtdec = 3;
            dim.Dimtzin = 0;
            dim.Dimtfac = 1.0;
            dim.Dimtxt = 0.18;
            dim.Dimscale = 1.0;
        }

        [Theory]
        [InlineData(0.0, 4, 0, '.', "0.0000")]
        [InlineData(0.0, 4, 4, '.', ".0000")]
        [InlineData(0.00004, 4, 4, '.', ".0000")]
        [InlineData(0.0, 4, 8, '.', "0")]
        [InlineData(0.0, 4, 12, '.', "0")]
        [InlineData(0.0, 0, 0, '.', "0")]
        [InlineData(0.0, 0, 4, '.', "0")]
        [InlineData(0.0, 0, 8, '.', "0")]
        [InlineData(0.0, 0, 12, '.', "0")]
        [InlineData(0.0, 4, 4, ',', ",0000")]
        public void DimzinLeadingSuppressionOnZero_MatchesAutoCad2021(
            double value,
            int dec,
            int zin,
            char sep,
            string expected
        )
        {
            DxfRotatedDimension dim = Linear(out _);
            dim.Dimtolj = 0;
            dim.Dimdec = dec;
            dim.Dimzin = zin;
            dim.Dimdsep = sep;

            Assert.Equal(expected, dim.FormatMeasurement(value, string.Empty));
        }

        [Fact]
        public void ALimitBelowNoughtOnAHalf_IsRoundedTowardsNought_AndAToleranceAwayFromIt()
        {
            DxfRotatedDimension dim = Linear(out _);
            dim.Dimdec = 2;
            dim.Dimtdec = 2;
            dim.Dimlim = true;
            dim.Dimtp = -100.375;
            dim.Dimtm = 100.385;

            Assert.Contains("\\S-0.37^-0.38;", dim.FormatMeasurement(100.0, string.Empty));

            dim.Dimlim = false;
            dim.Dimtol = true;
            dim.Dimtp = -0.375;
            dim.Dimtm = 0.385;

            Assert.Contains("\\S-0.38^-0.39;", dim.FormatMeasurement(100.0, string.Empty));
        }

        [Fact]
        public void EngineeringLeadingSuppressionOnZeroAndWholeFeet_MatchesAutoCad2021()
        {
            DxfRotatedDimension dim = Linear(out _);
            dim.Dimtolj = 0;
            dim.Dimlunit = 3;
            dim.Dimdec = 2;

            // Zero length.
            dim.Dimzin = 0;
            Assert.Equal("0.00\"", dim.FormatMeasurement(0.0, string.Empty));
            dim.Dimzin = 1;
            Assert.Equal("0'-0.00\"", dim.FormatMeasurement(0.0, string.Empty));
            dim.Dimzin = 4;
            Assert.Equal(".00\"", dim.FormatMeasurement(0.0, string.Empty));
            dim.Dimzin = 5;
            Assert.Equal("0'-.00\"", dim.FormatMeasurement(0.0, string.Empty));
            dim.Dimzin = 6;
            Assert.Equal("0'", dim.FormatMeasurement(0.0, string.Empty));
            dim.Dimzin = 7;
            Assert.Equal(".00\"", dim.FormatMeasurement(0.0, string.Empty));
            dim.Dimzin = 8;
            Assert.Equal("0\"", dim.FormatMeasurement(0.0, string.Empty));
            dim.Dimzin = 12;
            Assert.Equal("0\"", dim.FormatMeasurement(0.0, string.Empty));

            // Whole feet (12" and 24"): DIMZIN 5 and 7 keep the zero-inch decimal part (1'-.00", 2'-.00").
            dim.Dimzin = 1;
            Assert.Equal("1'-0.00\"", dim.FormatMeasurement(12.0, string.Empty));
            dim.Dimzin = 3;
            Assert.Equal("1'-0.00\"", dim.FormatMeasurement(12.0, string.Empty));
            dim.Dimzin = 4;
            Assert.Equal("1'", dim.FormatMeasurement(12.0, string.Empty));
            dim.Dimzin = 5;
            Assert.Equal("1'-.00\"", dim.FormatMeasurement(12.0, string.Empty));
            Assert.Equal("2'-.00\"", dim.FormatMeasurement(24.0, string.Empty));
            dim.Dimzin = 6;
            Assert.Equal("1'", dim.FormatMeasurement(12.0, string.Empty));
            dim.Dimzin = 7;
            Assert.Equal("1'-.00\"", dim.FormatMeasurement(12.0, string.Empty));
            Assert.Equal("2'-.00\"", dim.FormatMeasurement(24.0, string.Empty));
            dim.Dimzin = 8;
            Assert.Equal("1'", dim.FormatMeasurement(12.0, string.Empty));
            dim.Dimzin = 12;
            Assert.Equal("1'", dim.FormatMeasurement(12.0, string.Empty));
        }

        [Fact]
        public void DimaltzDimtzinAndDimalttzLeadingSuppressionOnZero_MatchAutoCad2021()
        {
            DxfRotatedDimension dim = Linear(out _);
            dim.Dimtolj = 1;

            // DIMALTZ on zero alternate measurement.
            dim.Dimalt = true;
            dim.Dimaltd = 3;
            dim.Dimaltz = 0;
            Assert.Equal("0.0000 [0.000]", dim.FormatMeasurement(0.0, string.Empty));
            dim.Dimaltz = 4;
            Assert.Equal("0.0000 [.000]", dim.FormatMeasurement(0.0, string.Empty));
            dim.Dimaltz = 8;
            Assert.Equal("0.0000 [0]", dim.FormatMeasurement(0.0, string.Empty));
            dim.Dimaltz = 12;
            Assert.Equal("0.0000 [0]", dim.FormatMeasurement(0.0, string.Empty));

            // DIMTZIN on symmetric tolerance 0.0 and deviation tolerance +0.0 / -0.1.
            dim.Dimalt = false;
            dim.Dimtol = true;
            dim.Dimtdec = 3;
            dim.Dimtp = 0.0;
            dim.Dimtm = 0.0;
            dim.Dimtzin = 4;
            Assert.Equal("\\A1;10.0000\u00B1.000", dim.FormatMeasurement(10.0, string.Empty));
            dim.Dimtzin = 8;
            Assert.Equal("\\A1;10.0000\u00B10", dim.FormatMeasurement(10.0, string.Empty));

            dim.Dimtm = 0.1;
            dim.Dimtzin = 4;
            Assert.Equal("\\A1;10.0000\\S+.000^-.100;", dim.FormatMeasurement(10.0, string.Empty));
            dim.Dimtzin = 8;
            Assert.Equal("\\A1;10.0000\\S+0^-0.1;", dim.FormatMeasurement(10.0, string.Empty));
            dim.Dimtzin = 12;
            Assert.Equal("\\A1;10.0000\\S+0^-.1;", dim.FormatMeasurement(10.0, string.Empty));

            // DIMTZIN on limits 0.0 / 0.0.
            dim.Dimtol = false;
            dim.Dimlim = true;
            dim.Dimtp = 0.0;
            dim.Dimtm = 0.0;
            dim.Dimtzin = 4;
            Assert.Equal("\\A1;\\S.000^.000;", dim.FormatMeasurement(0.0, string.Empty));
            dim.Dimtzin = 8;
            Assert.Equal("\\A1;\\S0^0;", dim.FormatMeasurement(0.0, string.Empty));
            dim.Dimtzin = 12;
            Assert.Equal("\\A1;\\S0^0;", dim.FormatMeasurement(0.0, string.Empty));

            // DIMALTTZ on alternate tolerance 0.0 / -0.1.
            dim.Dimlim = false;
            dim.Dimtol = true;
            dim.Dimalt = true;
            dim.Dimaltd = 0;
            dim.Dimaltz = 0;
            dim.Dimtzin = 0;
            dim.Dimtp = 0.0;
            dim.Dimtm = 0.1;
            dim.Dimalttd = 3;
            dim.Dimalttz = 4;
            Assert.Equal(
                "\\A1;10.0000\\S+0.000^-0.100; {\\o\\l\\H0.432;[}254\\S+.000^-2.540;{\\o\\l\\H0.432;]}",
                dim.FormatMeasurement(10.0, string.Empty)
            );
            dim.Dimalttz = 8;
            Assert.Equal(
                "\\A1;10.0000\\S+0.000^-0.100; {\\o\\l\\H0.432;[}254\\S+0^-2.54;{\\o\\l\\H0.432;]}",
                dim.FormatMeasurement(10.0, string.Empty)
            );
            dim.Dimalttz = 12;
            Assert.Equal(
                "\\A1;10.0000\\S+0.000^-0.100; {\\o\\l\\H0.432;[}254\\S+0^-2.54;{\\o\\l\\H0.432;]}",
                dim.FormatMeasurement(10.0, string.Empty)
            );
        }

        [Theory]
        [InlineData(0, 4, 0, "0.0000\u00B0")]
        [InlineData(0, 4, 1, ".0000\u00B0")]
        [InlineData(0, 4, 2, "0\u00B0")]
        [InlineData(0, 4, 3, "0\u00B0")]
        [InlineData(2, 4, 0, "0.0000g")]
        [InlineData(2, 4, 1, ".0000g")]
        [InlineData(2, 4, 2, "0g")]
        [InlineData(2, 4, 3, "0g")]
        [InlineData(3, 4, 0, "0.0000r")]
        [InlineData(3, 4, 1, ".0000r")]
        [InlineData(3, 4, 2, "0r")]
        [InlineData(3, 4, 3, "0r")]
        [InlineData(0, 0, 1, "0\u00B0")]
        public void DimazinLeadingSuppressionOnZero_MatchesAutoCad2021(int aunit, int adec, int azin, string expected)
        {
            DxfPoint3AngularDimension ang = Angular(out _);
            ang.Dimtolj = 0;
            ang.Dimaunit = aunit;
            ang.Dimadec = adec;
            ang.Dimazin = azin;

            Assert.Equal(expected, ang.FormatMeasurement(0.0, string.Empty));
        }

        [Fact]
        public void DesktopLeadingSuppressionOnZero_MatchesAutoCad2021()
        {
            // Measured in AutoCAD 2021 (accoreconsole, DIMLUNIT=6, DIMTOLJ=0, en-US Windows locale):
            // 0.0 at DIMDEC=4: DIMZIN 0 -> "0.0000", 4 -> ".0000", 8 -> "0", 12 -> "0".
            // 0.00004 at DIMDEC=4, DIMZIN=4 -> ".0000"; 0.0 at DIMDEC=2, DIMZIN=4 -> ".00".
            // 0.0 at DIMDEC=0: DIMZIN 0/4/8/12 -> "0".
            // 0.5 at DIMDEC=4: DIMZIN 0 -> "0.5000", 4 -> ".5000", 8 -> "0.5", 12 -> ".5".
            // 1234.5 at DIMDEC=4, DIMZIN=4 -> "1,234.5000".
            // DIMDSEP=',' is ignored by Desktop units (still ".0000" under en-US).
            // DIMTOL=1, DIMTDEC=3, DIMTP=DIMTM=0 on 10.0: DIMTZIN 4 -> "10.0000±.000", 8 -> "10.0000±0".
            // DIMLIM=1, DIMTDEC=3, DIMTP=DIMTM=0 on 0.0: DIMTZIN 4 -> "\S.000^.000;".
            CultureInfo saved = CultureInfo.CurrentCulture;

            try
            {
                DxfRotatedDimension dim = Linear(out _);
                dim.Dimtolj = 0;
                dim.Dimlunit = 6;
                dim.Dimdec = 4;

                Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
                dim.Dimzin = 0;
                Assert.Equal("0.0000", dim.FormatMeasurement(0.0, string.Empty));
                dim.Dimzin = 4;
                Assert.Equal(".0000", dim.FormatMeasurement(0.0, string.Empty));
                Assert.Equal(".0000", dim.FormatMeasurement(0.00004, string.Empty));
                Assert.Equal("1,234.5000", dim.FormatMeasurement(1234.5, string.Empty));
                dim.Dimzin = 8;
                Assert.Equal("0", dim.FormatMeasurement(0.0, string.Empty));
                dim.Dimzin = 12;
                Assert.Equal("0", dim.FormatMeasurement(0.0, string.Empty));

                // DIMDEC 2 and 0.
                dim.Dimdec = 2;
                dim.Dimzin = 4;
                Assert.Equal(".00", dim.FormatMeasurement(0.0, string.Empty));
                dim.Dimdec = 0;
                foreach (int zin in new[] { 0, 4, 8, 12 })
                {
                    dim.Dimzin = zin;
                    Assert.Equal("0", dim.FormatMeasurement(0.0, string.Empty));
                }

                // Non-zero fractional values and DIMDSEP ignored.
                dim.Dimdec = 4;
                dim.Dimzin = 0;
                Assert.Equal("0.5000", dim.FormatMeasurement(0.5, string.Empty));
                dim.Dimzin = 4;
                Assert.Equal(".5000", dim.FormatMeasurement(0.5, string.Empty));
                dim.Dimzin = 8;
                Assert.Equal("0.5", dim.FormatMeasurement(0.5, string.Empty));
                dim.Dimzin = 12;
                Assert.Equal(".5", dim.FormatMeasurement(0.5, string.Empty));
                dim.Dimdsep = ',';
                dim.Dimzin = 4;
                Assert.Equal(".0000", dim.FormatMeasurement(0.0, string.Empty));
                dim.Dimdsep = '.';

                // Tolerances and limits under DIMLUNIT 6 on zero.
                dim.Dimzin = 0;
                dim.Dimtol = true;
                dim.Dimtdec = 3;
                dim.Dimtp = 0.0;
                dim.Dimtm = 0.0;
                dim.Dimtzin = 4;
                Assert.Equal("10.0000\u00B1.000", dim.FormatMeasurement(10.0, string.Empty));
                dim.Dimtzin = 8;
                Assert.Equal("10.0000\u00B10", dim.FormatMeasurement(10.0, string.Empty));

                dim.Dimtol = false;
                dim.Dimlim = true;
                dim.Dimtzin = 4;
                Assert.Equal("\\S.000^.000;", dim.FormatMeasurement(0.0, string.Empty));

                // Library behaviour under a comma decimal culture (de-DE); AutoCAD 2021 was measured only under en-US above.
                dim.Dimlim = false;
                dim.Dimdec = 4;
                dim.Dimzin = 4;
                Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
                Assert.Equal(",0000", dim.FormatMeasurement(0.0, string.Empty));
                Assert.Equal("1.234,5000", dim.FormatMeasurement(1234.5, string.Empty));
                dim.Dimzin = 0;
                Assert.Equal("0,0000", dim.FormatMeasurement(0.0, string.Empty));
                dim.Dimzin = 8;
                Assert.Equal("0", dim.FormatMeasurement(0.0, string.Empty));
                dim.Dimzin = 12;
                Assert.Equal("0", dim.FormatMeasurement(0.0, string.Empty));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }
    }
}
