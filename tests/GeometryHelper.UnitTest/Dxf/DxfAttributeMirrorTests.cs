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

        // AutoCAD 2021 carried the normal as a direction: +Z still where the INSERT is mirrored in the plane, -Z where its z
        // is turned over, the angle then that of the plane of -Z.
        [Theory]
        [InlineData(-1, 1, 1, 1.0, 330.0)]
        [InlineData(1, -1, 1, 1.0, 330.0)]
        [InlineData(1, 1, -1, -1.0, 330.0)]
        public void TheNormal_GoesAsADirection(int sx, int sy, int sz, double z, double read)
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db);
            DxfAttributeReference attribute = Filled(db, Define(block, 30), new GeoVector3(sx, sy, sz));

            Assert.Equal(z, attribute.Normal.Z, 9);
            Assert.Equal(read, attribute.Rotation * 180.0 / Math.PI, 6);
        }

        // On a tilted normal too: of an INSERT of normal (0, 0.6, 0.8) scaled by (-1, 1, 1), the words turned 30 degrees are
        // written 330 on that normal, as AutoCAD 2021 wrote them.
        [Fact]
        public void TheNormalOfATiltedInsert_GoesAsADirectionToo()
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db);
            DxfAttributeDefinition definition = Define(block, 30);
            var insert = new DxfBlockReference(P(300, 0), block) { ScaleFactors = new GeoVector3(-1, 1, 1) };
            db.ModelSpace.AppendEntity(insert);
            insert.Normal = new GeoVector3(0, 0.6, 0.8);
            var attribute = new DxfAttributeReference();

            attribute.SetAttributeFromBlock(definition, insert.BlockTransform);

            Assert.Equal(0.6, attribute.Normal.Y, 9);
            Assert.Equal(0.8, attribute.Normal.Z, 9);
            Assert.Equal(330.0, attribute.Rotation * 180.0 / Math.PI, 6);
        }

        // An attribute on no INSERT yet is measured in the fonts of its definition's drawing: one top justified, turned over to
        // the bottom, stands the font's descent above its point, as one filled again on its INSERT does.
        [Theory]
        [InlineData(DxfTextVerticalMode.TextTop)]
        [InlineData(DxfTextVerticalMode.TextBottom)]
        public void ANewAttributeTurnedOver_StandsAsOneFilledAgain(DxfTextVerticalMode up)
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db);
            db.FontSearchPath = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            db.TextStyleTable["Standard"].FileName = "arial.ttf";
            DxfAttributeDefinition definition = Define(block, 30, up: up);

            DxfAttributeReference attribute = Filled(db, definition, new GeoVector3(1, -1, 1));
            GeoPoint3 asNew = attribute.Position;
            attribute.SetAttributeFromBlock(
                definition,
                db.ModelSpace.OfType<DxfBlockReference>().Single().BlockTransform
            );

            Assert.True(asNew.IsEqualTo(attribute.Position, Printed), asNew + " then " + attribute.Position);
        }

        // A definition of two lines centred on (10, 30) and turned by 30 degrees, or held by its top left there.
        private static DxfAttributeDefinition DefineLines(
            DxfDatabase db,
            DxfBlockTableRecord block,
            double degrees,
            DxfTextHorizontalMode across,
            DxfTextVerticalMode up
        )
        {
            db.FontSearchPath = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            db.TextStyleTable["Standard"].FileName = "arial.ttf";
            DxfAttributeDefinition definition = Define(block, degrees, across, up);
            definition.MTextAttributeDefinition = new DxfMText
            {
                Contents = "Words\\Pmore",
                TextHeight = 5,
                Location = P(10, 30),
                Rotation = degrees * Math.PI / 180.0,
                Attachment =
                    across == DxfTextHorizontalMode.TextCenter
                        ? DxfAttachmentPoint.MiddleCenter
                        : DxfAttachmentPoint.TopLeft,
            };
            return definition;
        }

        // Several lines on a mirrored INSERT, as AutoCAD 2021: the normal +Z, the words read from the left, held where their
        // text is held, the first point half the height below the second along the upright, the words taking no width.
        [Theory]
        [InlineData(-1, 1, 290.0, 30.0)]
        [InlineData(1, -1, 310.0, -30.0)]
        public void SeveralLinesOnAMirroredInsert_ReadFromTheLeft(int sx, int sy, double x, double y)
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db);
            DxfAttributeDefinition definition = DefineLines(
                db,
                block,
                30,
                DxfTextHorizontalMode.TextCenter,
                DxfTextVerticalMode.TextVerticalMid
            );

            DxfAttributeReference attribute = Filled(db, definition, new GeoVector3(sx, sy, 1));

            Assert.Equal(1.0, attribute.Normal.Z, 9);
            Assert30(attribute, 330, x - 1.25, y - 2.5 * Math.Cos(Math.PI / 6));
            DxfMText lines = attribute.MTextAttribute;
            Assert.Equal(1.0, lines.Normal.Z, 9);
            Assert.Equal(330.0, lines.Rotation * 180.0 / Math.PI, 6);
            Assert.Equal(DxfAttachmentPoint.MiddleCenter, lines.Attachment);
            Assert.True(lines.Location.IsEqualTo(P(x, y), Printed), "lines at " + lines.Location);
        }

        // The top of several lines stays the top where the letters are turned over, as AutoCAD 2021 kept it.
        [Fact]
        public void SeveralLinesHeldByTheirTop_KeepIt()
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db);
            DxfAttributeDefinition definition = DefineLines(
                db,
                block,
                0,
                DxfTextHorizontalMode.TextLeft,
                DxfTextVerticalMode.TextTop
            );

            DxfAttributeReference attribute = Filled(db, definition, new GeoVector3(1, -1, 1));

            Assert.Equal(DxfTextVerticalMode.TextTop, attribute.VerticalMode);
            Assert30(attribute, 0, 310, -35);
            Assert.Equal(DxfAttachmentPoint.TopLeft, attribute.MTextAttribute.Attachment);
        }

        // The text leans where an INSERT scaled unlike along two axes turns it; its MTEXT cannot, and is placed by the text.
        [Theory]
        [InlineData(2, 1)]
        [InlineData(1, -3)]
        [InlineData(-2, 1)]
        public void SeveralLinesOnAnUnevenInsert_AreFilled(int sx, int sy)
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db);
            DxfAttributeDefinition definition = DefineLines(
                db,
                block,
                30,
                DxfTextHorizontalMode.TextCenter,
                DxfTextVerticalMode.TextVerticalMid
            );

            DxfAttributeReference attribute = Filled(db, definition, new GeoVector3(sx, sy, 1));

            DxfMText lines = attribute.MTextAttribute;
            Assert.Equal(attribute.Rotation, lines.Rotation, 9);
            Assert.True(lines.Location.IsEqualTo(attribute.AlignmentPoint, Printed), "lines at " + lines.Location);
            Assert.Equal(attribute.Height, lines.TextHeight, 9);
        }

        // Scaled unlike along two axes, a justified attribute that leans is measured anew: its first point is that of the same
        // words standing straight, as AutoCAD 2021 gives it, not the definition's carried.
        [Theory]
        [InlineData(2, 1)]
        [InlineData(1, 3)]
        public void AJustifiedAttributeThatLeans_IsMeasuredAnew(int sx, int sy)
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db);
            db.FontSearchPath = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            db.TextStyleTable["Standard"].FileName = "arial.ttf";
            DxfAttributeDefinition definition = Define(
                block,
                30,
                DxfTextHorizontalMode.TextCenter,
                DxfTextVerticalMode.TextVerticalMid
            );

            DxfAttributeReference attribute = Filled(db, definition, new GeoVector3(sx, sy, 1));

            var straight = new DxfDBText
            {
                TextString = "Words",
                Height = attribute.Height,
                WidthFactor = attribute.WidthFactor,
                Rotation = attribute.Rotation,
            };
            db.ModelSpace.AppendEntity(straight);
            straight.HorizontalMode = DxfTextHorizontalMode.TextCenter;
            straight.VerticalMode = DxfTextVerticalMode.TextVerticalMid;
            straight.AlignmentPoint = attribute.AlignmentPoint;
            Assert.True(
                attribute.Position.IsEqualTo(straight.Position, Printed),
                attribute.Position + " not " + straight.Position
            );
        }

        // The MTEXT of several lines is as wide against its letters as the definition's, however the INSERT is scaled: AutoCAD
        // 2021 gave the ATTRIB of a definition 30 wide and 5 high, on an INSERT scaled (2, 1, 1), 30 wide, and on one scaled
        // (1, 3, 1), 90.
        [Theory]
        [InlineData(2, 1, 30.0)]
        [InlineData(1, 3, 90.0)]
        [InlineData(-2, 1, 30.0)]
        [InlineData(1, -3, 90.0)]
        [InlineData(2, 2, 60.0)]
        public void SeveralLinesKeepTheirWidthAgainstTheirLetters(int sx, int sy, double width)
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db);
            DxfAttributeDefinition definition = DefineLines(
                db,
                block,
                0,
                DxfTextHorizontalMode.TextLeft,
                DxfTextVerticalMode.TextTop
            );
            DxfMText lines = definition.MTextAttributeDefinition;
            lines.Width = 30;
            definition.MTextAttributeDefinition = lines;

            DxfAttributeReference attribute = Filled(db, definition, new GeoVector3(sx, sy, 1));

            Assert.Equal(width, attribute.MTextAttribute.Width, 9);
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
