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

        // AutoCAD 2021 holds the angle from 0 up to a full turn, never below 0.
        [Theory]
        [InlineData(3, -40, -10, Along + Math.PI)]
        [InlineData(5, -40, 10, Math.PI - Along)]
        [InlineData(5, 40, -10, (2 * Math.PI) - Along)]
        public void TheAngleOfPointsGoingDownOrBackIsOfAFullTurn(int align, double x, double y, double expected)
        {
            string text =
                "0\nSECTION\n2\nENTITIES\n0\nTEXT\n8\n0\n10\n0\n20\n0\n30\n0\n40\n5\n1\nABC\n72\n"
                + align
                + "\n11\n"
                + x
                + "\n21\n"
                + y
                + "\n31\n0\n0\nENDSEC\n0\nEOF\n";

            var read = Assert.IsType<DxfDBText>(Assert.Single(DxfDatabase.Parse(text).ModelSpace));

            Assert.Equal(expected, read.Rotation, 9);
        }

        private static DxfDBText Aligned(DxfDatabase database, DxfTextStyleTableRecord style, int align)
        {
            var text = new DxfDBText { TextString = "ABC", Height = 5 };

            if (style != null)
            {
                text.TextStyle = style;
            }

            database.ModelSpace.AppendEntity(text);
            text.HorizontalMode = (DxfTextHorizontalMode)align;
            text.AlignmentPoint = new GeoPoint3(40, 10, 0);
            return text;
        }

        [Theory]
        [InlineData(3, false, Along + (Math.PI / 2))]
        [InlineData(5, false, Along + (Math.PI / 2))]
        [InlineData(3, true, Along + (Math.PI * 3 / 2))]
        [InlineData(5, true, Along + (Math.PI * 3 / 2))]
        public void InAVerticalStyleTheLineBetweenThePointsIsAQuarterTurnOn(int align, bool backwards, double expected)
        {
            var database = new DxfDatabase("AC1032");
            var style = new DxfTextStyleTableRecord { Name = "V", FileName = "txt.shx" };
            database.TextStyleTable.Add(style);
            style.IsVertical = true;
            DxfDBText text = Aligned(database, style, align);

            text.IsMirroredInX = backwards;

            Assert.Equal(expected, text.Rotation, 9);
        }

        [Theory]
        [InlineData(3)]
        [InlineData(5)]
        public void WhereTheTwoPointsAreMadeOne_TheAngleIsNought(int align)
        {
            DxfDBText text = Aligned(new DxfDatabase("AC1032"), null, align);

            text.AlignmentPoint = text.Position;

            Assert.Equal(0.0, text.Rotation, 9);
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
