using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// <see cref="DxfDBText.SetPlacement"/>: the record it writes is the record the properties set one by one write, for texts
    /// and attributes of every justification.
    /// </summary>
    public class DxfTextSetPlacementTests
    {
        private static DxfDatabase Drawing(int seed, out List<DxfDBText> texts)
        {
            var random = new Random(seed);
            var db = new DxfDatabase(seed % 2 == 0 ? "AC1032" : "AC1015");
            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));
            var reference = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(reference);
            texts = new List<DxfDBText>();

            for (int i = 0; i < 30; i++)
            {
                DxfDBText text;
                var at = new GeoPoint3(random.Next(100), random.Next(100), i % 4 == 0 ? random.Next(5) : 0);

                if (i % 2 == 0)
                {
                    text = new DxfDBText
                    {
                        Position = at,
                        TextString = "Value " + i,
                        Height = 2.5,
                    };
                    db.ModelSpace.AppendEntity(text);
                }
                else
                {
                    var attribute = new DxfAttributeReference
                    {
                        Tag = "T" + i,
                        TextString = i % 9 == 1 ? string.Empty : "Value " + i,
                        Height = 2.5,
                        Position = at,
                    };
                    reference.AttributeCollection.AppendAttribute(attribute);
                    text = attribute;
                }

                if (i % 3 != 0)
                {
                    text.HorizontalMode = (DxfTextHorizontalMode)random.Next(6);
                    int horizontal = (int)text.HorizontalMode;

                    if (horizontal < 3)
                    {
                        text.VerticalMode = (DxfTextVerticalMode)random.Next(4);
                    }

                    if (!text.IsDefaultAlignment)
                    {
                        text.AlignmentPoint = new GeoPoint3(at.X + 7, at.Y + random.Next(3), at.Z);
                    }
                }

                texts.Add(text);
            }

            return db;
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void OneCall_WritesWhatThePropertiesSetOneByOneWrite(int seed)
        {
            DxfDatabase one = Drawing(seed, out List<DxfDBText> first);
            DxfDatabase each = Drawing(seed, out List<DxfDBText> second);
            var random = new Random(seed + 100);

            for (int round = 0; round < 8; round++)
            {
                for (int i = 0; i < first.Count; i++)
                {
                    DxfDBText a = first[i];
                    DxfDBText b = second[i];
                    bool same = random.Next(4) == 0;
                    GeoVector3 normal =
                        random.Next(9) == 0 ? new GeoVector3(0, 0.6, 0.8)
                        : random.Next(2) == 0 ? GeoVector3.ZAxis
                        : new GeoVector3(0, 0, -1);
                    double rotation = same ? b.Rotation : random.Next(8) * Math.PI / 4;
                    double oblique = same ? b.Oblique : random.Next(3) * 0.2;
                    bool backwards = !same && random.Next(3) == 0;
                    bool upsideDown = !same && random.Next(3) == 0;
                    GeoPoint3 position = same
                        ? b.Position
                        : new GeoPoint3(random.Next(100), random.Next(100), b.Position.Z);
                    GeoPoint3? alignment =
                        b.IsDefaultAlignment && random.Next(3) != 0 ? (GeoPoint3?)null
                        : random.Next(4) == 0 ? b.AlignmentPoint
                        : new GeoPoint3(position.X + 3 + random.Next(9), position.Y, position.Z);

                    a.SetPlacement(normal, rotation, oblique, backwards, upsideDown, position, alignment);
                    b.Normal = normal;
                    b.Oblique = oblique;
                    b.IsMirroredInX = backwards;
                    b.IsMirroredInY = upsideDown;
                    b.Rotation = rotation;
                    b.Position = position;

                    if (alignment is GeoPoint3 value)
                    {
                        b.AlignmentPoint = value;
                    }

                    // The records, group for group.
                    Assert.Equal(
                        string.Join("\n", b.Item.File.GroupsOf(b.Item).Select(g => g.TypeCode + " " + g.Value)),
                        string.Join("\n", a.Item.File.GroupsOf(a.Item).Select(g => g.TypeCode + " " + g.Value))
                    );
                }
            }
        }

        [Fact]
        public void TheValuesGivenAreRead_AndWhatIsNoNumberIsRefused()
        {
            var db = new DxfDatabase("AC1032");
            var text = new DxfDBText { TextString = "ABC", Height = 3 };
            db.ModelSpace.AppendEntity(text);
            text.SetPlacement(GeoVector3.ZAxis, 0.5, 0.1, true, false, new GeoPoint3(4, 5, 0), null);

            Assert.Equal(new GeoPoint3(4, 5, 0), text.Position);
            Assert.Equal(0.5, text.Rotation, 12);
            Assert.True(text.IsMirroredInX);
            Assert.Throws<ArgumentException>(() =>
                text.SetPlacement(new GeoVector3(0, 0, 0), 0, 0, false, false, new GeoPoint3(0, 0, 0), null)
            );
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                text.SetPlacement(GeoVector3.ZAxis, double.NaN, 0, false, false, new GeoPoint3(0, 0, 0), null)
            );
        }
    }
}
