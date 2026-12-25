using System;
using System.IO;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A flip over an attribute definition about a line not square to its baseline turns it and its ATTRIB, the values as
    /// AutoCAD 2021 set them in its console on the same drawing (G6): txt.shx 5 high, so the fonts of AutoCAD must be found.
    /// </summary>
    public class DxfDynamicBlockFlipTurnedTextTests
    {
        private const string Fonts = @"D:\Autodesk\AutoCAD\AutoCAD 2021\Fonts";

        private static (DxfDatabase, DxfBlockReference) Block(
            double textDegrees,
            double lineDegrees,
            string words = "ABCD"
        )
        {
            var db = new DxfDatabase("AC1032") { FontSearchPath = Fonts };
            var block = new DxfBlockTableRecord { Name = "Flip" };
            db.BlockTable.Add(block);
            double line = lineDegrees * Math.PI / 180;
            var text = new DxfAttributeDefinition(new GeoPoint3(10, 7, 0), "ABCD", "T", "p", null)
            {
                Height = 5,
                Rotation = line - Math.PI / 2,
                LockPositionInBlock = true,
            };
            var other = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 1, 0));
            block.AppendEntity(text);
            block.AppendEntity(other);
            block.AddFlipAction(
                block.AddFlipParameter(
                    "Swing",
                    null,
                    new GeoPoint3(3, 2, 0),
                    new GeoPoint3(3 + 50 * Math.Cos(line), 2 + 50 * Math.Sin(line), 0)
                ),
                new DxfEntity[] { text, other }
            );
            text.Rotation = textDegrees * Math.PI / 180;
            var insert = new DxfBlockReference(GeoPoint3.Origin, block);
            db.ModelSpace.AppendEntity(insert);
            var attribute = new DxfAttributeReference();
            attribute.SetAttributeFromBlock(text, insert.BlockTransform);
            attribute.TextString = words;
            insert.AttributeCollection.AppendAttribute(attribute);
            return (db, insert);
        }

        public static bool HasFonts => File.Exists(Path.Combine(Fonts, "txt.shx"));

        [Theory]
        // text and line in degrees, then where AutoCAD 2021 put the text and how it turned it, in radians
        [InlineData(0.5, 90.0, -22.332635256176474, 7.1599864841368568, 6.2744586609196151)]
        [InlineData(90.0, 30.0, 8.330127018922191, 1.2320508075688776, 5.7595865315812871)]
        [InlineData(270.0, 30.0, 13.330127018922191, 9.8923048454132623, 2.6179938779914944)]
        public void AFlipTurnsATextAsAutoCadDoes(double text, double line, double x, double y, double rotation)
        {
            if (!HasFonts)
            {
                return;
            }

            (DxfDatabase db, DxfBlockReference insert) = Block(text, line);
            insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "Swing").Value = (short)1;

            DxfAttributeDefinition moved = insert.BlockTableRecord.OfType<DxfAttributeDefinition>().Single();
            DxfAttributeReference attribute = insert.AttributeCollection.Single();

            foreach (
                (GeoPoint3 at, double turn) in new[]
                {
                    (moved.Position, moved.Rotation),
                    (attribute.Position, attribute.Rotation),
                }
            )
            {
                Assert.Equal(x, at.X, 6);
                Assert.Equal(y, at.Y, 6);
                Assert.Equal(0.0, Math.IEEERemainder(turn - rotation, 2 * Math.PI), 6);
            }
        }

        [Fact]
        public void AnAttributeOfOtherWordsIsKeptReadableByItsOwnAndGoesBack()
        {
            if (!HasFonts)
            {
                return;
            }

            (DxfDatabase db, DxfBlockReference insert) = Block(0.0, 90.0, "ABCDABCDAB");
            DxfDynamicBlockReferenceProperty swing = insert.DynamicBlockReferencePropertyCollection.Single(p =>
                p.PropertyName == "Swing"
            );
            GeoPoint3 at = insert.AttributeCollection.Single().Position;

            swing.Value = (short)1;
            DxfAttributeReference attribute = insert.AttributeCollection.Single();
            Assert.Equal(-52.333333333333329, attribute.Position.X, 6);
            Assert.Equal(7.0, attribute.Position.Y, 6);

            swing.Value = (short)0;
            Assert.True(insert.AttributeCollection.Single().Position.IsEqualTo(at, new Tolerance(1E-6, 1E-6)));
        }

        [Fact]
        public void AMirroredBaselineUprightThoughTheTextIsNotIsRefused()
        {
            if (!HasFonts)
            {
                return;
            }

            (DxfDatabase db, DxfBlockReference insert) = Block(180.0, 45.0);
            string before = db.ToText();

            Assert.Throws<NotSupportedException>(() =>
                insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "Swing").Value = (short)1
            );
            Assert.Equal(before, db.ToText());
        }
    }
}
