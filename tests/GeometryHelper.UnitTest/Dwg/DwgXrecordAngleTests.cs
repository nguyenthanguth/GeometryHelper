using System;
using System.Globalization;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// The angles of an XRECORD (groups 50 to 59) are degrees in a DXF and radians in a DWG, as AutoCAD 2021 keeps them: its 1.0
    /// of each is 57.29577951308232 in its DXF, and written as they stood it read 28.6 degrees of ours as 28.6 radians.
    /// </summary>
    public class DwgXrecordAngleTests
    {
        [Theory]
        [InlineData(49, "1.0", 1.0)]
        [InlineData(50, "57.29577951308232", 1.0)]
        [InlineData(59, "57.29577951308232", 1.0)]
        [InlineData(140, "1.0", 1.0)]
        public void AnAngle_IsRadiansInTheDwg_AndDegreesReadBack(int code, string degrees, double held)
        {
            var db = new DxfDatabase("AC1015");
            var record = new DxfXrecord { Data = new[] { new DxfTypedValue(code, degrees) } };
            db.NamedObjectsDictionary.SetAt("ANGLES", record);

            byte[] dwg = DwgWriter.ToDwg(db.ToText(), "AC1015");

            // A DWG of R2000 is not compressed: the group is its code as a short and its value as a double, at any bit.
            byte[] group = BitConverter.GetBytes((short)code).Concat(BitConverter.GetBytes(held)).ToArray();
            Assert.True(Holds(dwg, group), "the DWG has no " + code + " of " + held);

            var back = (DxfXrecord)
                DxfDatabase
                    .Parse(System.Text.Encoding.UTF8.GetString(DwgReader.ToDxf(dwg)))
                    .NamedObjectsDictionary.GetAt("ANGLES");
            DxfTypedValue read = back.Data.Single(g => g.TypeCode == code);
            Assert.Equal(Number(degrees), Number(read.Value), 12);
        }

        private static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);

        // Whether the bits of the bytes sought stand in those of the file, the most significant of each byte first.
        private static bool Holds(byte[] file, byte[] sought)
        {
            for (int shift = 0; shift < 8; shift++)
            {
                for (int at = 0; at + sought.Length < file.Length; at++)
                {
                    int i = 0;

                    while (
                        i < sought.Length
                        && (byte)((file[at + i] << shift) | (file[at + i + 1] >> (8 - shift))) == sought[i]
                    )
                    {
                        i++;
                    }

                    if (i == sought.Length)
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }
}
