using System;
using System.IO;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    public class DxfTextStaleAngleTests
    {
        // AutoCAD 2021's angle of a text between (0, 0) and (40, 10): atan(1/4), and half a turn more written backwards.
        private const double Along = 0.24497866312686415;

        private static string Drawing(int align, int flags, string angle, int vertical = 0) =>
            "0\nSECTION\n2\nHEADER\n9\n$ACADVER\n1\nAC1027\n0\nENDSEC\n0\nSECTION\n2\nENTITIES\n0\nTEXT\n5\n100\n100\nAcDbEntity\n8\n0\n"
            + "100\nAcDbText\n10\n0\n20\n0\n30\n0\n40\n5\n1\nABC\n50\n"
            + angle
            + "\n"
            + (flags == 0 ? string.Empty : "71\n" + flags + "\n")
            + "72\n"
            + align
            + "\n11\n40\n21\n10\n31\n0\n100\nAcDbText\n73\n"
            + vertical
            + "\n0\nENDSEC\n0\nEOF\n";

        private static DxfDBText Only(DxfDatabase database) =>
            Assert.IsType<DxfDBText>(Assert.Single(database.ModelSpace));

        // On opening a DXF AutoCAD 2021 gives an aligned or fitted text the angle of its points, whatever its group 50 says.
        [Theory]
        [InlineData(3, 0, "0", Along)]
        [InlineData(5, 0, "45", Along)]
        [InlineData(3, 2, "45", Along + Math.PI)]
        [InlineData(5, 4, "90", Along)]
        public void AStaleAngleOfADxfIsThatOfThePoints(int align, int flags, string angle, double expected)
        {
            Assert.Equal(expected, Only(DxfDatabase.Parse(Drawing(align, flags, angle))).Rotation, 9);
        }

        // AutoCAD 2021 reads an aligned or fitted text with no vertical mode, whatever its group 73 says.
        [Theory]
        [InlineData(3, 1)]
        [InlineData(5, 3)]
        public void AStaleAngleWithAVerticalModeIsThatOfThePointsToo(int align, int vertical)
        {
            DxfDatabase database = DxfDatabase.Parse(Drawing(align, 0, "50", vertical));
            var written = new MemoryStream();

            DwgWriter.Write(database, written, "AC1027");
            written.Position = 0;

            Assert.Equal(Along, Only(database).Rotation, 9);
            Assert.Equal(Along, Only(DwgReader.Open(written)).Rotation, 9);
        }

        [Fact]
        public void ATextLeftAlignedKeepsItsAngle()
        {
            Assert.Equal(Math.PI / 4.0, Only(DxfDatabase.Parse(Drawing(0, 0, "45"))).Rotation, 9);
        }

        // Written as DWG, which AutoCAD takes as it stands, the angle is the one AutoCAD would have given the DXF.
        [Theory]
        [InlineData(3, "0")]
        [InlineData(5, "45")]
        public void ADwgWrittenOfItHoldsTheAngleOfThePoints(int align, string angle)
        {
            DxfDatabase database = DxfDatabase.Parse(Drawing(align, 0, angle));
            var written = new MemoryStream();

            DwgWriter.Write(database, written, "AC1027");
            written.Position = 0;

            Assert.Equal(Along, Only(DwgReader.Open(written)).Rotation, 9);
        }
    }
}
