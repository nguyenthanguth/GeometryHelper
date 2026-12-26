using System;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    public class DxfTextMirrorWithoutFontsTests
    {
        private static readonly Tolerance Fine = new Tolerance(1E-9, 1E-9);

        // A TEXT 3 high as AutoCAD writes one: its first point beside the second, which holds it. No fonts are given.
        private static DxfDBText Held(int horizontal, int vertical, GeoPoint3 first, GeoPoint3 second)
        {
            string text =
                "0\nSECTION\n2\nHEADER\n9\n$ACADVER\n1\nAC1027\n0\nENDSEC\n0\nSECTION\n2\nENTITIES\n0\nTEXT\n5\n100\n100\nAcDbEntity\n8\n0\n"
                + "100\nAcDbText\n10\n"
                + Number(first.X)
                + "\n20\n"
                + Number(first.Y)
                + "\n30\n0\n40\n3\n1\nABC\n72\n"
                + horizontal
                + "\n11\n"
                + Number(second.X)
                + "\n21\n"
                + Number(second.Y)
                + "\n31\n0\n100\nAcDbText\n73\n"
                + vertical
                + "\n0\nENDSEC\n0\nEOF\n";
            return Assert.IsType<DxfDBText>(Assert.Single(DxfDatabase.Parse(text).ModelSpace));
        }

        private static string Number(double value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

        private static void Stands(DxfDBText text, double x, double y, double heldX, double heldY)
        {
            Assert.False(text.IsMirroredInX);
            Assert.False(text.IsMirroredInY);
            Assert.True(text.Normal.IsEqualTo(new GeoVector3(0, 0, 1), Fine), text.Normal.ToString());
            Assert.Equal(0.0, text.Rotation, 9);
            Assert.True(text.Position.IsEqualTo(new GeoPoint3(x, y, 0), Fine), text.Position.ToString());
            Assert.True(
                text.AlignmentPoint.IsEqualTo(new GeoPoint3(heldX, heldY, 0), Fine),
                text.AlignmentPoint.ToString()
            );
        }

        private static GeoTransform3 AcrossX40 =>
            GeoTransform3.Mirror(new GeoPlane3(new GeoPoint3(40, 0, 0), new GeoVector3(1, 0, 0)));

        private static GeoTransform3 AcrossY30 =>
            GeoTransform3.Mirror(new GeoPlane3(new GeoPoint3(0, 30, 0), new GeoVector3(0, 1, 0)));

        // AutoCAD 2021's MIRROR across x = 40 of "ABC" centred on (30, 45) from (26, 45): (46, 45) held at (50, 45).
        [Fact]
        public void ACentredTextReadsRightlyWithNoFonts()
        {
            DxfDBText text = Held(1, 0, new GeoPoint3(26, 45, 0), new GeoPoint3(30, 45, 0));

            text.TransformBy(AcrossX40);

            Stands(text, 46, 45, 50, 45);
        }

        // Held by the right end of its top: the two points carry its width.
        [Fact]
        public void ATextHeldByTheRightOfItsTopReadsRightlyWithNoFonts()
        {
            DxfDBText text = Held(2, 3, new GeoPoint3(22, 42, 0), new GeoPoint3(30, 45, 0));

            text.TransformBy(AcrossX40);

            Stands(text, 50, 42, 58, 45);
        }

        // Across its baseline it is turned over about the middle of its height, which needs no width, however it is held.
        [Theory]
        [InlineData(0, 0, 26, 45, 0, 0, 26, 12, 0, 0)]
        [InlineData(1, 0, 26, 45, 30, 45, 26, 12, 30, 12)]
        [InlineData(1, 3, 26, 42, 30, 45, 26, 15, 30, 18)]
        [InlineData(1, 2, 26, 43.5, 30, 45, 26, 13.5, 30, 15)]
        public void ATextAcrossItsBaselineReadsRightlyWithNoFonts(
            int horizontal,
            int vertical,
            double x,
            double y,
            double heldX,
            double heldY,
            double atX,
            double atY,
            double toX,
            double toY
        )
        {
            DxfDBText text = Held(horizontal, vertical, new GeoPoint3(x, y, 0), new GeoPoint3(heldX, heldY, 0));

            text.TransformBy(AcrossY30);

            if (horizontal == 0 && vertical == 0)
            {
                Assert.False(text.IsMirroredInX || text.IsMirroredInY);
                Assert.True(text.Position.IsEqualTo(new GeoPoint3(atX, atY, 0), Fine), text.Position.ToString());
            }
            else
            {
                Stands(text, atX, atY, toX, toY);
            }
        }

        // Left aligned across its upright the width is needed, and no point says it: mirrored as before.
        [Fact]
        public void ALeftAlignedTextAcrossItsUprightIsMirroredWithNoFonts()
        {
            DxfDBText text = Held(0, 0, new GeoPoint3(26, 45, 0), new GeoPoint3(0, 0, 0));

            text.TransformBy(AcrossX40);

            Assert.True(text.IsMirroredInX || text.Normal.Z < 0.0);
        }
    }
}
