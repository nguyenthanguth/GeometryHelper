using System;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    public class DxfTextAlignedAngleTests
    {
        private static readonly Tolerance Fine = new Tolerance(1E-9, 1E-9);

        // AutoCAD 2021's angle of a text between (0, 0) and (40, 10): atan(1/4), and half a turn more written backwards.
        private const double Along = 0.24497866312686415;

        [Theory]
        [InlineData(3, 0, Along)]
        [InlineData(5, 0, Along)]
        [InlineData(3, 2, Along + Math.PI)]
        [InlineData(5, 2, Along + Math.PI)]
        [InlineData(5, 4, Along)]
        [InlineData(5, 6, Along + Math.PI)]
        public void ATextHeldBetweenTwoPointsWithoutAnAngleTakesThatOfItsPoints(int align, int flags, double expected)
        {
            string text =
                "0\nSECTION\n2\nENTITIES\n0\nTEXT\n8\n0\n10\n0\n20\n0\n30\n0\n40\n5\n1\nABC\n"
                + (flags == 0 ? string.Empty : "71\n" + flags + "\n")
                + "72\n"
                + align
                + "\n11\n40\n21\n10\n31\n0\n0\nENDSEC\n0\nEOF\n";

            var read = Assert.IsType<DxfDBText>(Assert.Single(DxfDatabase.Parse(text).ModelSpace));

            Assert.Equal(expected, read.Rotation, 9);
        }

        [Fact]
        public void AnAlignedDefinitionIsTurnedAsItsPointsAreSet()
        {
            var database = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "Mark" };
            database.BlockTable.Add(block);
            var definition = new DxfAttributeDefinition
            {
                Tag = "ALIGNED",
                TextString = "1",
                Height = 5,
            };
            block.AppendEntity(definition);

            definition.HorizontalMode = DxfTextHorizontalMode.TextAlign;
            definition.AlignmentPoint = new GeoPoint3(40, 10, 0);

            Assert.True(Math.Abs(definition.Rotation - Along) <= Fine.EqualPoint);
            Assert.Matches("\n *50\n14\\.03624346792", database.ToText().Replace("\r", string.Empty));
        }
    }
}
