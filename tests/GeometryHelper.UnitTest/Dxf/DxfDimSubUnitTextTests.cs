using System.Collections.Generic;
using System.Globalization;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The text of a dimension with sub-units (DIMMZF, DIMMZS, DIMALTMZF, DIMALTMZS) and tolerance alignment (DIMTALN), each
    /// as AutoCAD 2021 wrote it into the block of a rotated dimension of its template acad.dwt, given the same overrides.
    /// </summary>
    public class DxfDimSubUnitTextTests
    {
        private const string Cm = "297=100;298$cm;";

        private const string Alt = "170i1;285i4;296$x;";

        private const string Tol = "71i1;47=0.2;48=0.1;";

        /// <summary>
        /// A rotated dimension of a drawing of acad.dwt's variables with the overrides given: <c>code=real</c>, <c>codeiwhole</c>
        /// and <c>code$text</c>, and <c>T</c> a whole DIMTALN in the data of its own application.
        /// </summary>
        private static string Text(double measurement, string overrides)
        {
            var dimension = new DxfRotatedDimension();
            var data = new List<DxfTypedValue>
            {
                new DxfTypedValue(1001, "ACAD"),
                new DxfTypedValue(1000, "DSTYLE"),
                new DxfTypedValue(1002, "{"),
            };
            string aligned = null;

            // In no drawing, the variables not overridden are those of acad.dwt: DIMZIN 0, four decimals, a point.
            foreach (string entry in overrides.Split(';'))
            {
                if (entry.Length == 0)
                {
                    continue;
                }

                if (entry[0] == 'T')
                {
                    aligned = entry.Substring(1);
                    continue;
                }

                int at = entry.IndexOfAny(new[] { '=', 'i', '$' });
                int code = int.Parse(entry.Substring(0, at), CultureInfo.InvariantCulture);
                int kind =
                    entry[at] == '=' ? 1040
                    : entry[at] == 'i' ? 1070
                    : 1000;
                int found = -1;

                // The names stand at every other place from the fourth: a value of 4 is no name of DIMAPOST.
                for (int i = 3; i + 1 < data.Count; i += 2)
                {
                    if (data[i].Value == code.ToString(CultureInfo.InvariantCulture))
                    {
                        found = i;
                    }
                }
                var value = new DxfTypedValue(kind, entry.Substring(at + 1));

                if (found >= 0)
                {
                    data[found + 1] = value;
                }
                else
                {
                    data.Add(new DxfTypedValue(1070, code.ToString(CultureInfo.InvariantCulture)));
                    data.Add(value);
                }
            }

            data.Add(new DxfTypedValue(1002, "}"));

            if (aligned != null)
            {
                data.Add(new DxfTypedValue(1001, "ACAD_DSTYLE_DIMTALN"));
                data.Add(new DxfTypedValue(1070, "392"));
                data.Add(new DxfTypedValue(1070, aligned));
            }

            dimension.XData = data;
            return dimension.FormatMeasurement(measurement, string.Empty);
        }

        [Theory]
        [InlineData(0.5, Cm + "78i4", "50.0000cm")]
        [InlineData(0.5, Cm + "78i0", "0.5000")]
        [InlineData(0.5, Cm + "78i8", "0.5")]
        [InlineData(0.5, Cm + "78i12", "50cm")]
        [InlineData(1.0, Cm + "78i4", "1.0000")]
        [InlineData(1.5, Cm + "78i4", "1.5000")]
        [InlineData(0.999999, Cm + "78i4", "99.9999cm")]
        [InlineData(0.00001, Cm + "78i4", ".0010cm")]
        [InlineData(0.0, Cm + "78i4", ".0000cm")]
        [InlineData(0.0, Cm + "78i12", "0cm")]
        [InlineData(0.5, "297=100;78i4", ".5000")]
        [InlineData(0.5, "298$cm;78i4", "50.0000cm")]
        [InlineData(0.5, "297=0;298$cm;78i4", ".5000")]
        [InlineData(0.5, "297=-100;298$cm;78i4", "-50.0000cm")]
        // A negative factor's lengths are rounded towards nought by DIMRND.
        [InlineData(0.53, "297=-100;298$cm;78i4;45=7", "-49.0000cm")]
        [InlineData(0.59, "297=-100;298$cm;78i4;45=10", "-50.0000cm")]
        [InlineData(0.55, "297=-100;298$cm;78i4;45=2", "-54.0000cm")]
        [InlineData(0.569, "297=-100;298$cm;78i4;45=0.5", "-56.5000cm")]
        [InlineData(0.53, "297=-100;298$cm;78i4;45=10", "-50.0000cm")]
        [InlineData(0.53, "297=100;298$cm;78i4;45=7", "56.0000cm")]
        [InlineData(0.5, Cm + "78i4;3$ m", "50.0000cm")]
        [InlineData(1.5, Cm + "78i4;3$ m", "1.5000 m")]
        [InlineData(0.5, Cm + "78i4;3$A<>B", "A50.0000cm")]
        [InlineData(0.5, Cm + "78i4;3$A<>", "A50.0000cm")]
        [InlineData(0.53, Cm + "78i4;45=10", "50.0000cm")]
        [InlineData(0.9, Cm + "78i4;45=0.25", "1.0000")]
        [InlineData(1.1, Cm + "78i4;45=3", "111.0000cm")]
        [InlineData(5.0, Cm + "78i4;144=0.1", "50.0000cm")]
        [InlineData(0.5, Cm + "78i4;277i6", "50.0000cm")]
        [InlineData(0.5, Cm + "78i4;277i1", "5.0000E-01")]
        [InlineData(0.5, Cm + "78i4;277i3", ".5000\"")]
        public void ALengthUnderOne_IsWrittenInSubUnits_AsAutoCadWritesIt(
            double measurement,
            string overrides,
            string text
        ) => Assert.Equal(text, Text(measurement, overrides));

        [Theory]
        // Tolerances are not multiplied but take the suffix; limits are added to the length in sub-units.
        [InlineData(0.5, Cm + "78i4;" + Tol + "284i4", "\\A1;50.0000cm\\S+.2000cm^-.1000cm;")]
        [InlineData(0.5, Cm + "78i4;71i1;47=0.2;48=0.2;284i4", "\\A1;50.0000cm\u00B1.2000cm")]
        [InlineData(0.5, Cm + "78i4;72i1;47=0.7;48=0.1", "\\A1;\\S50.7000cm^49.9000cm;")]
        [InlineData(0.9, Cm + "78i4;72i1;47=0.7;48=100", "\\A1;\\S90.7000cm^-10.0000cm;")]
        [InlineData(1.5, Cm + "78i4;72i1;47=0.7;48=0.9", "\\A1;\\S2.2000^0.6000;")]
        public void TolerancesBesideSubUnits_AreWrittenAsAutoCadWritesThem(
            double measurement,
            string overrides,
            string text
        ) => Assert.Equal(text, Text(measurement, overrides));

        [Theory]
        [InlineData(0.02, Alt + "295=10", "0.0200 [50.80x]")]
        [InlineData(0.02, Alt + "295=7", "0.0200 [24.89x]")]
        [InlineData(0.02, Alt + "295=3", "0.0200 [4.57x]")]
        [InlineData(0.02, Alt + "295=-10", "0.0200 [50.80x]")]
        [InlineData(0.02, Alt, "0.0200 [5080.00x]")]
        [InlineData(0.02, Alt + "295=0", "0.0200 [.51]")]
        [InlineData(0.02, "170i1;285i4;295=10", "0.0200 [.51]")]
        [InlineData(0.02, "170i1;285i0;295=10;296$x", "0.0200 [0.51]")]
        [InlineData(0.5, Alt + "295=10", "0.5000 [12.70]")]
        [InlineData(0.02, Alt + "295=3;148=4", "0.0200 [.00x]")]
        [InlineData(0.02, Alt + "295=10;148=2", "0.0200 [60.00x]")]
        [InlineData(0.02, Alt + "295=10;148=10", "0.0200 [100.00x]")]
        [InlineData(0.02, Alt + "295=10;4$A[]B", "0.0200 [A50.80x]")]
        [InlineData(0.02, Alt + "295=10;273i1", "0.0200 [5.08E-01]")]
        [InlineData(0.02, Alt + "295=10;" + Cm + "78i4;3$ m;4$ q", "2.0000cm [50.80x]")]
        public void AnAlternateLengthUnderOne_IsMultipliedByItsFactorTwice_AsAutoCadWritesIt(
            double measurement,
            string overrides,
            string text
        ) => Assert.Equal(text, Text(measurement, overrides));

        [Theory]
        [InlineData(10.0, Tol + "T1", "\\A1;10.0000\\S+0.2000~.-0.1000;")]
        [InlineData(10.0, Tol + "T0", "\\A1;10.0000\\S+0.2000^-0.1000;")]
        [InlineData(10.0, Tol + "T2", "\\A1;10.0000\\S+0.2000^-0.1000;")]
        [InlineData(10.0, "71i1;47=0.2;48=0.2;T1", "\\A1;10.0000\u00B10.2000")]
        [InlineData(10.0, "72i1;47=0.2;48=0.1;T1", "\\A1;\\S10.2000~.9.9000;")]
        [InlineData(10.0, Tol + "278i44;T1", "\\A1;10,0000\\S+0,2000~,-0,1000;")]
        [InlineData(10.0, Tol + "277i4;T1", "\\A1;10\"\\S+3\\/16\"~.-1\\/8\";")]
        public void DimtalnStacksTolerancesAtTheirDecimalSeparators(
            double measurement,
            string overrides,
            string text
        ) => Assert.Equal(text, Text(measurement, overrides));
    }
}
