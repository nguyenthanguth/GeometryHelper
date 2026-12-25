using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// An ATTRIB filled from its definition on a mirrored INSERT, and put back by <see cref="DxfBlockReference.ResetBlock"/>,
    /// as AutoCAD 2021 placed them: the words readable, the justification kept.
    /// </summary>
    public class DxfAttributeMirrorTests
    {
        private static readonly Tolerance Printed = new Tolerance(1E-6, 1E-6);

        private static GeoPoint3 P(double x, double y) => new GeoPoint3(x, y, 0);

        // A definition turned by a number of degrees at (10, 30), its words 35 long: the first point stands that far before the
        // second along them where it is justified right, 5 below it where it is justified top.
        private static DxfAttributeDefinition Define(
            DxfBlockTableRecord block,
            double degrees,
            DxfTextHorizontalMode across = DxfTextHorizontalMode.TextLeft,
            DxfTextVerticalMode up = DxfTextVerticalMode.TextBase
        )
        {
            double turn = degrees * Math.PI / 180.0;
            var definition = new DxfAttributeDefinition
            {
                Tag = "MARK",
                TextString = "Words",
                Height = 5,
                Position = P(10, 30),
                Rotation = turn,
                LockPositionInBlock = true,
            };
            block.AppendEntity(definition);
            definition.HorizontalMode = across;
            definition.VerticalMode = up;

            if (across != DxfTextHorizontalMode.TextLeft || up != DxfTextVerticalMode.TextBase)
            {
                definition.AlignmentPoint = P(10, 30);
                definition.Position =
                    across == DxfTextHorizontalMode.TextRight
                        ? P(10 - 35 * Math.Cos(turn), 30 - 35 * Math.Sin(turn))
                        : P(10 + 5 * Math.Sin(turn), 30 - 5 * Math.Cos(turn));
            }

            return definition;
        }

        private static DxfAttributeReference Filled(DxfDatabase db, DxfAttributeDefinition definition, GeoVector3 scale)
        {
            var insert = new DxfBlockReference(P(300, 0), db.BlockTable["B"]) { ScaleFactors = scale };
            db.ModelSpace.AppendEntity(insert);
            var attribute = new DxfAttributeReference();
            attribute.SetAttributeFromBlock(definition, insert.BlockTransform);
            insert.AttributeCollection.AppendAttribute(attribute);
            return attribute;
        }

        private static DxfBlockTableRecord Block(out DxfDatabase db)
        {
            db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            return block;
        }

        private static void Assert30(DxfAttributeReference attribute, double degrees, double x, double y)
        {
            Assert.Equal(degrees, attribute.Rotation * 180.0 / Math.PI, 6);
            Assert.True(attribute.Position.IsEqualTo(P(x, y), Printed), "at " + attribute.Position);
        }

        [Theory]
        [InlineData(-1, 1, 30, 330, 290, 30)]
        [InlineData(1, -1, 30, 330, 310, -30)]
        [InlineData(-1, 1, 0, 0, 290, 30)]
        [InlineData(1, -1, 0, 0, 310, -30)]
        // Straight up reads downwards once turned over; straight down stays.
        [InlineData(-1, 1, 90, 270, 290, 30)]
        [InlineData(1, -1, 90, 270, 310, -30)]
        [InlineData(-1, 1, -90, 270, 290, 30)]
        [InlineData(1, -1, -90, 270, 310, -30)]
        public void WordsOnAMirroredInsert_ReadFromTheLeft(int sx, int sy, double turn, double read, double x, double y)
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db);
            DxfAttributeReference attribute = Filled(db, Define(block, turn), new GeoVector3(sx, sy, 1));

            Assert30(attribute, read, x, y);
        }

        [Theory]
        [InlineData(-1, 1, 259.689110867545, 47.5)]
        [InlineData(1, -1, 279.689110867545, -12.5)]
        public void WordsJustifiedRight_StillEndAtTheirMirroredPoint(int sx, int sy, double x, double y)
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db);
            DxfAttributeReference attribute = Filled(
                db,
                Define(block, 30, DxfTextHorizontalMode.TextRight),
                new GeoVector3(sx, sy, 1)
            );

            Assert30(attribute, 330, x, y);
            Assert.Equal(DxfTextHorizontalMode.TextRight, attribute.HorizontalMode);
            Assert.True(attribute.AlignmentPoint.IsEqualTo(P(300 + 10 * sx, 30 * sy), Printed));
        }

        [Theory]
        [InlineData(-1, 1, DxfTextVerticalMode.TextTop)]
        [InlineData(1, -1, DxfTextVerticalMode.TextBottom)]
        public void TopAndBottomChangePlaces_WhereTheLettersAreTurnedOver(int sx, int sy, DxfTextVerticalMode read)
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db);
            DxfAttributeReference attribute = Filled(
                db,
                Define(block, 30, up: DxfTextVerticalMode.TextTop),
                new GeoVector3(sx, sy, 1)
            );

            Assert.Equal(read, attribute.VerticalMode);
            Assert.Equal(330.0, attribute.Rotation * 180.0 / Math.PI, 6);

            if (read == DxfTextVerticalMode.TextTop)
            {
                // Below its mirrored point by the height, as AutoCAD 2021 had it at (287.5, 45.669873) of (290, 50).
                Assert30(attribute, 330, 287.5, 25.669872981);
            }
        }

        // AutoCAD 2021 hid and showed the ATTRIB of a locked ATTDEF with the state set, and left one not locked as it was.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AVisibilityStateSet_HidesTheLockedAttribsItHides(bool locked)
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db);
            DxfAttributeDefinition first = Define(block, 0);
            DxfAttributeDefinition second = Define(block, 0);
            second.Tag = "OTHER";
            first.LockPositionInBlock = locked;
            second.LockPositionInBlock = locked;
            block.AddVisibilityParameter(
                "Show",
                null,
                P(50, -20),
                new[]
                {
                    new DxfBlockVisibilityState("One", new DxfEntity[] { first }),
                    new DxfBlockVisibilityState("Two", new DxfEntity[] { second }),
                }
            );
            var insert = new DxfBlockReference(P(0, 0), block);
            db.ModelSpace.AppendEntity(insert);

            foreach (DxfAttributeDefinition definition in new[] { first, second })
            {
                var attribute = new DxfAttributeReference();
                attribute.SetAttributeFromBlock(definition, insert.BlockTransform);
                insert.AttributeCollection.AppendAttribute(attribute);
            }

            DxfDynamicBlockReferenceProperty state = insert.DynamicBlockReferencePropertyCollection.First(p =>
                p.PropertyName == "Show"
            );
            state.Value = "Two";

            Assert.Equal(
                locked ? new[] { false, true } : new[] { true, false },
                insert.AttributeCollection.Select(a => a.Visible)
            );

            insert.DynamicBlockReferencePropertyCollection.First(p => p.PropertyName == "Show").Value = "One";

            Assert.Equal(new[] { true, false }, insert.AttributeCollection.Select(a => a.Visible));
        }

        [Fact]
        public void ResetBlock_PutsTheLockedAttribOfAMirroredInsertBack()
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db);
            var line = new DxfLine(P(0, 0), P(100, 0));
            block.AppendEntity(line);
            DxfAttributeDefinition definition = Define(block, 30);
            DxfBlockLinearParameter width = block.AddLinearParameter("Width", null, P(0, 0), P(100, 0), -10, null);
            block.AddStretchAction(width, new GeoPoint2(90, -5), new GeoPoint2(105, 5), new DxfEntity[] { line });
            DxfAttributeReference attribute = Filled(db, definition, new GeoVector3(-1, 1, 1));
            var insert = db.ModelSpace.OfType<DxfBlockReference>().Single();
            attribute.TransformBy(GeoTransform3.Translation(new GeoVector3(7, 3, 0)));
            insert.DynamicBlockReferencePropertyCollection.First(p => p.PropertyName == "Width").Value = 130.0;

            insert.ResetBlock();

            Assert30(insert.AttributeCollection.Single(), 330, 290, 30);
        }
    }
}
