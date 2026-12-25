using System;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>The words the library writes of a constraint's value: as AutoCAD 2021's rtos and angtos write it.</summary>
    public class DxfConstraintWordsTests
    {
        private static DxfDatabase Units(int lunits, int luprec, int aunits, int auprec, int dimzin) =>
            new DxfDatabase("AC1032")
            {
                Lunits = lunits,
                Luprec = luprec,
                Aunits = aunits,
                Auprec = auprec,
                Dimzin = dimzin,
            };

        [Theory]
        [InlineData(2, 4, 0, 64.5, "64.5000")]
        [InlineData(2, 4, 8, 64.5, "64.5")]
        [InlineData(1, 4, 0, 64.5, "6.4500E+01")]
        [InlineData(3, 4, 0, 64.5, "5'-4.5000\"")]
        [InlineData(4, 4, 0, 64.5, "5'-4 1/2\"")]
        [InlineData(5, 4, 0, 64.5, "64 1/2")]
        public void ALength_IsWrittenByTheDrawingsUnits(
            int lunits,
            int luprec,
            int dimzin,
            double value,
            string words
        ) => Assert.Equal(words, DxfBlockConstraints.Shown(value, Units(lunits, luprec, 0, 0, dimzin), false));

        [Theory]
        [InlineData(0, 2, 0, "30.00")]
        [InlineData(0, 2, 8, "30")]
        [InlineData(1, 4, 0, "30d0'0\"")]
        [InlineData(2, 2, 0, "33.33g")]
        [InlineData(3, 2, 4, ".52r")]
        public void AnAngle_IsWrittenByTheDrawingsAngleUnits(int aunits, int auprec, int dimzin, string words) =>
            Assert.Equal(words, DxfBlockConstraints.Shown(30.0, Units(2, 4, aunits, auprec, dimzin), true));
    }
}
