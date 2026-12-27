using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The attributes of INSERTs nested in an INSERT exploded mirrored or uneven, against AutoCAD 2021's EXPLODE of the
    /// same drawing (accoreconsole).
    /// </summary>
    public class DxfExplodedNestedAttributeTests
    {
        // A block with one attribute, of several lines or of an annotative block, inserted at (10, 20) in a block that is
        // inserted at the origin and exploded: what comes out.
        private static IReadOnlyList<DxfEntity> Exploded(
            bool annotative,
            GeoVector3 factors,
            double turn,
            GeoVector3 inner,
            double innerTurn,
            double elevation = 0.0
        )
        {
            var db = new DxfDatabase("AC1032");
            var what = new DxfBlockTableRecord { Name = "A" };
            db.BlockTable.Add(what);
            what.Annotative = annotative ? DxfAnnotativeStates.True : DxfAnnotativeStates.False;
            what.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 3, 1)));
            var definition = new DxfAttributeDefinition
            {
                Tag = "T",
                TextString = "v",
                Height = 2,
                Position = new GeoPoint3(1, 2, 0),
            };
            what.AppendEntity(definition);
            definition.IsMTextAttributeDefinition = !annotative;
            var outer = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(outer);
            var held = new DxfBlockReference(new GeoPoint3(10, 20, elevation), what);
            outer.AppendEntity(held);
            held.ScaleFactors = inner;
            held.Rotation = innerTurn;
            var attribute = new DxfAttributeReference();
            attribute.SetAttributeFromBlock(definition, held.BlockTransform);
            held.AttributeCollection.AppendAttribute(attribute);
            var top = new DxfBlockReference(new GeoPoint3(0, 0, 0), outer);
            db.ModelSpace.AppendEntity(top);
            top.ScaleFactors = factors;
            top.Rotation = turn;
            return top.Explode();
        }

        private static DxfAttributeReference Attribute(IReadOnlyList<DxfEntity> pieces) =>
            Assert.Single(pieces.OfType<DxfBlockReference>().Single().AttributeCollection);

        // The second point (11) in the plane of the words, the justification (72 and 74) and whether it is upside down (4 of 71).
        private static void Held(
            DxfAttributeReference attribute,
            double x,
            double y,
            int horizontal,
            int vertical,
            bool upsideDown
        )
        {
            GeoPoint3 at = DxfEntity.WorldToOcs(attribute.Normal, attribute.AlignmentPoint);
            Assert.Equal(x, at.X, 4);
            Assert.Equal(y, at.Y, 4);
            Assert.Equal(horizontal, (int)attribute.HorizontalMode);
            Assert.Equal(vertical, (int)attribute.VerticalMode);
            Assert.Equal(upsideDown, attribute.IsMirroredInY);
        }

        [Theory]
        [InlineData(-1, -1, -1, 90, -1, 1, -1, 90, 19, -6, 0, 1, false)]
        [InlineData(-1, 1, 1, 0, 1, 1, 1, 0, 189, 24, 2, 3, false)]
        [InlineData(2, -2, 0.5, 0, 1, -1, 1, 0, 122, -32, 0, 3, true)]
        public void AnAttributeOfSeveralLines_IsHeldWhereAutoCadHoldsIt(
            double x,
            double y,
            double z,
            double turn,
            double ix,
            double iy,
            double iz,
            double innerTurn,
            double atX,
            double atY,
            int horizontal,
            int vertical,
            bool upsideDown
        )
        {
            // AutoCAD's numbers were taken with the INSERT at (100 k, 0): the point is moved back by it.
            double shift =
                atX == 189 ? 200
                : atX == 122 ? 100
                : 0;
            DxfAttributeReference attribute = Attribute(
                Exploded(
                    false,
                    new GeoVector3(x, y, z),
                    turn * Math.PI / 180,
                    new GeoVector3(ix, iy, iz),
                    innerTurn * Math.PI / 180
                )
            );

            Held(attribute, atX - shift, atY, horizontal, vertical, upsideDown);
        }

        [Fact]
        public void AnAnnotativeOne_KeepsTheElevationInItsSecondPoint()
        {
            DxfAttributeReference attribute = Attribute(
                Exploded(true, new GeoVector3(-1, 1, -1), 0, new GeoVector3(0.5, 0.5, 0.5), 0, 25)
            );

            Assert.True(
                DxfEntity.WorldToOcs(attribute.Normal, attribute.AlignmentPoint).DistanceTo(new GeoPoint3(0, 0, 25))
                    < 1E-9
            );
        }

        // AutoCAD 2021 keeps one, annotative or not, in an anonymous block of its own; the library explodes it one level
        // more, so that its picture stays.
        [Fact]
        public void AnAnnotativeInsertThatCannotHoldThePlacing_IsExplodedOneLevelMore()
        {
            IReadOnlyList<DxfEntity> pieces = Exploded(
                true,
                new GeoVector3(-1, -0.5, 2),
                Math.PI / 2,
                new GeoVector3(-2, 2, 2),
                4.4955
            );

            Assert.Single(pieces.OfType<DxfLine>());
            Assert.Single(pieces.OfType<DxfAttributeDefinition>());
        }

        // The first point (10) of an attribute of several lines, from its second (11), along its words and up from them in
        // heights: a multiline attribute of a block inserted in another, which is exploded with the given factors. The
        // attribute's first point starts on its second or a given number of heights above it.
        private static (double Along, double Up) FirstPoint(
            GeoVector3 factors,
            DxfTextHorizontalMode across,
            DxfTextVerticalMode up,
            double starts,
            string fonts = null,
            string words = "Value 12"
        )
        {
            var db = new DxfDatabase("AC1032");

            if (fonts != null)
            {
                db.FontSearchPath = fonts;
                db.TextStyleTable["Standard"].FileName = "arial.ttf";
            }

            var what = new DxfBlockTableRecord { Name = "A" };
            db.BlockTable.Add(what);
            var definition = new DxfAttributeDefinition
            {
                Tag = "T",
                TextString = words,
                Height = 2,
                Position = new GeoPoint3(1, 2, 0),
                HorizontalMode = across,
                VerticalMode = up,
                AlignmentPoint = new GeoPoint3(1, 2, 0),
            };
            what.AppendEntity(definition);
            definition.IsMTextAttributeDefinition = true;
            var outer = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(outer);
            var held = new DxfBlockReference(new GeoPoint3(10, 20, 0), what);
            outer.AppendEntity(held);
            var attribute = new DxfAttributeReference();
            attribute.SetAttributeFromBlock(definition, held.BlockTransform);
            held.AttributeCollection.AppendAttribute(attribute);
            attribute.Position = new GeoPoint3(attribute.AlignmentPoint.X, attribute.AlignmentPoint.Y + starts * 2, 0);
            var top = new DxfBlockReference(new GeoPoint3(0, 0, 0), outer);
            db.ModelSpace.AppendEntity(top);
            top.ScaleFactors = factors;

            DxfAttributeReference made = Attribute(top.Explode());
            GeoPoint3 first = DxfEntity.WorldToOcs(made.Normal, made.Position);
            GeoPoint3 second = DxfEntity.WorldToOcs(made.Normal, made.AlignmentPoint);
            double x = first.X - second.X;
            double y = first.Y - second.Y;
            double cos = Math.Cos(made.Rotation);
            double sin = Math.Sin(made.Rotation);
            return ((x * cos + y * sin) / made.Height, (y * cos - x * sin) / made.Height);
        }

        // AutoCAD 2021 mirrors the first point with the words and, turning them readable, moves it on: by a height where they
        // are turned over top for bottom, not at all where they are written upside down (scaled unevenly besides).
        [Theory]
        [InlineData(1, -1, DxfTextVerticalMode.TextTop, -1.0, 0.0)]
        [InlineData(1, -1, DxfTextVerticalMode.TextBottom, 1.0 / 3.0, -4.0 / 3.0)]
        [InlineData(1, -1, DxfTextVerticalMode.TextVerticalMid, -0.5, -0.5)]
        [InlineData(-2, 1, DxfTextVerticalMode.TextTop, -1.0, 1.0)]
        [InlineData(-2, 1, DxfTextVerticalMode.TextBottom, 1.0 / 3.0, -1.0 / 3.0)]
        [InlineData(1, -2, DxfTextVerticalMode.TextVerticalMid, -0.5, 0.5)]
        public void TurnedOverAttributesOfSeveralLines_HaveAutoCadsFirstPoint(
            double x,
            double y,
            DxfTextVerticalMode up,
            double starts,
            double expected
        )
        {
            foreach (var across in new[] { DxfTextHorizontalMode.TextLeft, DxfTextHorizontalMode.TextRight })
            {
                (double along, double above) = FirstPoint(new GeoVector3(x, y, 1), across, up, starts);
                Assert.Equal(0.0, along, 6);
                Assert.Equal(expected, above, 6);
            }
        }

        // Turned over left for right, the first point is a whole width of the words back, however they are held.
        [Fact]
        public void AnAttributeTurnedLeftForRight_StartsAWidthBackHoweverItIsHeld()
        {
            string fonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            List<double> along = new[]
            {
                DxfTextHorizontalMode.TextLeft,
                DxfTextHorizontalMode.TextCenter,
                DxfTextHorizontalMode.TextRight,
            }
                .Select(h => FirstPoint(new GeoVector3(-1, 1, 1), h, DxfTextVerticalMode.TextTop, -1.0, fonts).Along)
                .ToList();

            Assert.True(along[0] < -3.0, along[0].ToString());
            Assert.Equal(along[0], along[1], 6);
            Assert.Equal(along[0], along[2], 6);
        }

        // The words are moved on by the box of their ink: letters hanging below the baseline take the first point up by
        // their depth, where capitals leave it on the image.
        [Fact]
        public void TurnedTopForBottom_TheFirstPointMovesByTheBoxOfTheWords()
        {
            string fonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            double Above(string words) =>
                FirstPoint(
                    new GeoVector3(1, -1, 1),
                    DxfTextHorizontalMode.TextLeft,
                    DxfTextVerticalMode.TextTop,
                    -1.0,
                    fonts,
                    words
                ).Up;

            Assert.Equal(0.0, Above("HILT"), 1);
            Assert.InRange(Above("gjpq"), 0.15, 0.6);
        }
    }
}
