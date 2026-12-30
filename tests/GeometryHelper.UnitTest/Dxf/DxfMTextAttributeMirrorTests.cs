using System;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The MTEXT AutoCAD 2021 makes of an attribute written backwards, or of a style with a width factor or a slant: the
    /// direction it gives it and the width it measures, probed in accoreconsole on attributes of the text ABCD words 2.5 high.
    /// </summary>
    public class DxfMTextAttributeMirrorTests
    {
        private static DxfAttributeDefinition Definition(
            DxfDatabase db,
            int horizontal,
            int vertical,
            string style = "Standard"
        )
        {
            var definition = new DxfAttributeDefinition
            {
                Tag = "J31",
                TextString = "ABCD words",
                Height = 2.5,
                Position = new GeoPoint3(10, 10, 0),
                TextStyleName = style,
            };
            db.ModelSpace.AppendEntity(definition);
            definition.HorizontalMode = (DxfTextHorizontalMode)horizontal;
            definition.VerticalMode = (DxfTextVerticalMode)vertical;

            if (horizontal != 0 || vertical != 0)
            {
                definition.AlignmentPoint = new GeoPoint3(30, 20, 0);
            }

            return definition;
        }

        private static DxfMText Several(DxfAttributeDefinition definition)
        {
            definition.IsMTextAttributeDefinition = true;
            return definition.MTextAttributeDefinition;
        }

        // AutoCAD 2021 (the groups of its DXF, probed in accoreconsole): the MTEXT on the normal opposite to the attribute's,
        // along the opposite of the text's direction, whatever the justification; the text's part keeps its angle and mirroring.
        [Theory]
        [InlineData(0, 0, 0.7, 1, -0.764842, -0.644218)]
        [InlineData(1, 0, 0.7, 1, -0.764842, -0.644218)]
        [InlineData(4, 0, 0.7, 1, -0.764842, -0.644218)]
        [InlineData(0, 1, 0.7, 1, -0.764842, -0.644218)]
        [InlineData(2, 3, 0.7, 1, -0.764842, -0.644218)]
        [InlineData(0, 1, 0.0, -1, 1.0, 0.0)]
        public void ABackwardAttribute_HoldsItsMTextTurnedOver(
            int horizontal,
            int vertical,
            double rotation,
            int normal,
            double x,
            double y
        )
        {
            var db = new DxfDatabase("AC1032");
            DxfAttributeDefinition definition = Definition(db, horizontal, vertical);
            definition.Normal = new GeoVector3(0, 0, normal);
            definition.IsMirroredInX = true;
            definition.Rotation = rotation;
            definition.Oblique = 0.2;

            for (int update = 0; update < 2; update++)
            {
                DxfMText lines = Several(definition);

                Assert.Equal(-normal, lines.Normal.Z, 12);
                Assert.Equal(x, lines.Direction.X, 5);
                Assert.Equal(y, lines.Direction.Y, 5);
                Assert.Equal(normal, definition.Normal.Z, 12);
                Assert.Equal(rotation, definition.Rotation, 9);
                Assert.Equal(0.2, definition.Oblique, 9);
                Assert.True(definition.IsMirroredInX);
                definition.UpdateMTextAttributeDefinition();
            }
        }

        // The style's own width and slant are left out of the measure: only the attribute's width factor narrows the words,
        // and only its own slant adds its height times the tangent. AutoCAD 2021: centred, the MTEXT is held half the width
        // of the words along from the first point.
        [Theory]
        [InlineData(0.7, 0.0, 1.0, 0.0)]
        [InlineData(0.7, 0.0, 0.5, 0.0)]
        [InlineData(1.0, 0.3, 1.0, 0.0)]
        [InlineData(1.0, 0.3, 1.0, 0.3)]
        [InlineData(0.7, 0.3, 0.7, 0.3)]
        public void TheWordsOfASlantedOrNarrowedStyle_AreMeasuredAsAutoCadMeasuresThem(
            double styleWidth,
            double styleSlant,
            double width,
            double slant
        )
        {
            double Along(double widthOfStyle, double slantOfStyle, double slantOfText)
            {
                var db = new DxfDatabase("AC1032");
                db.FontSearchPath = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
                db.TextStyleTable.Add(
                    new DxfTextStyleTableRecord
                    {
                        Name = "S",
                        FileName = "arial.ttf",
                        XScale = widthOfStyle,
                        ObliquingAngle = slantOfStyle,
                    }
                );
                DxfAttributeDefinition definition = Definition(db, 1, 0, "S");
                definition.WidthFactor = width;
                definition.Oblique = slantOfText;
                double first = definition.Position.X;
                return Several(definition).Location.X - first;
            }

            double plain = Along(1.0, 0.0, 0.0);
            Assert.True(plain > 1.0);
            Assert.Equal(plain + (2.5 * Math.Tan(slant) / 2.0), Along(styleWidth, styleSlant, slant), 9);
        }
    }
}
