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

        [Fact]
        public void AnAnnotativeInsertThatCannotHoldThePlacing_IsLeftOut()
        {
            Assert.Empty(Exploded(true, new GeoVector3(-1, -0.5, 2), Math.PI / 2, new GeoVector3(-2, 2, 2), 4.4955));
        }
    }
}
