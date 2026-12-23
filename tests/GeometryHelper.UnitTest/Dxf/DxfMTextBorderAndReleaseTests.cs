using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The border polyline AutoCAD 2021 keeps with a framed MTEXT before R2018, brought into a drawing of R2018, and the
    /// maintenance release such a drawing has to name once it holds a frame (ghbg1).
    /// </summary>
    public sealed class DxfMTextBorderAndReleaseTests
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ClonedWithItsBorderIntoR2018_TheBorderIsNotBrought(bool borderFirst)
        {
            DxfDatabase from = Framed(out DxfMText text, out DxfPolyline border);
            var to = new DxfDatabase("AC1032");
            DxfEntity[] taken = borderFirst ? new DxfEntity[] { border, text } : new DxfEntity[] { text, border };

            IReadOnlyList<DxfEntity> made = from.WblockCloneObjects(taken, to.ModelSpace);

            Assert.Empty(Polylines(to));
            Assert.True(to.ModelSpace.OfType<DxfMText>().Single().ShowBorders);
            Assert.False(border.IsErased);

            // The list keeps its length and order: the border's place is a copy in no drawing, moved as any other.
            Assert.Equal(2, made.Count);
            DxfEntity left = made[borderFirst ? 0 : 1];
            Assert.IsType<DxfPolyline>(left);
            Assert.Null(left.OwnerHandle);
            Assert.False(left.IsErased);
            left.TransformBy(GeoTransform3.Translation(new GeoVector3(1.0, 0.0, 0.0)));
        }

        [Theory]
        [InlineData("space")]
        [InlineData("block")]
        [InlineData("bind")]
        [InlineData("insert entity")]
        public void BroughtWithItsDrawingOrBlockIntoR2018_TheBorderIsNotBrought(string way)
        {
            DxfDatabase from = Framed(out DxfMText text, out DxfPolyline border);
            var to = new DxfDatabase("AC1032");

            if (way == "space")
            {
                to.Insert(GeoTransform3.Identity, from, false);
            }
            else if (way == "block")
            {
                to.Insert("IN", from, false);
            }
            else if (way == "bind")
            {
                DxfBlockTableRecord reference = to.AttachXref("x.dxf", "x");
                to.ModelSpace.AppendEntity(new DxfBlockReference(GeoPoint3.Origin, reference));
                to.BindXref(reference, from, false);
            }
            else
            {
                // A block holding both, brought by the INSERT that places it.
                var block = new DxfBlockTableRecord { Name = "B" };
                from.BlockTable.Add(block);
                from.WblockCloneObjects(new DxfEntity[] { text, border }, block);
                var insert = new DxfBlockReference(GeoPoint3.Origin, block);
                from.ModelSpace.AppendEntity(insert);
                from.WblockCloneObjects(new DxfEntity[] { insert }, to.ModelSpace);
            }

            Assert.Empty(Polylines(to));
            Assert.Contains(to.BlockTable.SelectMany(b => b.OfType<DxfMText>()), m => m.ShowBorders);
            Assert.False(border.IsErased);
        }

        [Fact]
        public void ATextWithoutItsBorder_ABorderWithoutItsText_AndARectangleOfTheUsers_AreBrought()
        {
            DxfDatabase from = Framed(out DxfMText text, out DxfPolyline border);
            var rectangle = (DxfPolyline)border.Clone();
            from.ModelSpace.AppendEntity(rectangle);

            var alone = new DxfDatabase("AC1032");
            from.WblockCloneObjects(new DxfEntity[] { text }, alone.ModelSpace);
            Assert.True(alone.ModelSpace.OfType<DxfMText>().Single().ShowBorders);

            var bare = new DxfDatabase("AC1032");
            from.WblockCloneObjects(new DxfEntity[] { border }, bare.ModelSpace);
            Assert.Single(Polylines(bare));

            var both = new DxfDatabase("AC1032");
            from.WblockCloneObjects(new DxfEntity[] { text, border, rectangle }, both.ModelSpace);
            Assert.Single(Polylines(both));
        }

        [Fact]
        public void ADrawingBeforeR2018_StillTakesTheBorderWithItsText()
        {
            DxfDatabase from = Framed(out DxfMText text, out DxfPolyline border);
            var to = new DxfDatabase("AC1027");

            from.WblockCloneObjects(new DxfEntity[] { text, border }, to.ModelSpace);

            Assert.Single(Polylines(to));
        }

        [Fact]
        public void AGroupOfTheTextAndItsBorder_ComesWithTheRestOfIt()
        {
            DxfDatabase from = Framed(out DxfMText text, out DxfPolyline border);
            var line = new DxfLine(GeoPoint3.Origin, new GeoPoint3(1.0, 1.0, 0.0));
            from.ModelSpace.AppendEntity(line);
            var group = new DxfGroup();
            from.GroupDictionary.SetAt("G", group);
            group.Append(new DxfEntity[] { text, border, line });
            var to = new DxfDatabase("AC1032");

            to.Insert(GeoTransform3.Identity, from, false);

            var copied = (DxfGroup)Assert.Single(to.GroupDictionary).Value;
            Assert.Equal(2, copied.GetAllEntityIds().Length);
        }

        [Fact]
        public void AnInsertOfAFramedBlockClonedIntoADrawingOfReleaseZero_NamesTheRelease()
        {
            var from = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "B" };
            from.BlockTable.Add(block);
            block.AppendEntity(Text());
            var insert = new DxfBlockReference(GeoPoint3.Origin, block);
            from.ModelSpace.AppendEntity(insert);
            DxfDatabase to = ReleaseZero(new DxfDatabase("AC1032"));

            from.WblockCloneObjects(new DxfEntity[] { insert }, to.ModelSpace);

            Assert.Contains(Release(174), to.ToText().Replace("\r\n", "\n"), StringComparison.Ordinal);
        }

        [Fact]
        public void AFramedTextOfAnAttributeDefinitionInADrawingOfReleaseZero_NamesTheRelease()
        {
            DxfDatabase db = ReleaseZero(new DxfDatabase("AC1032"));
            var definition = new DxfAttributeDefinition { Tag = "T", Position = GeoPoint3.Origin };
            db.ModelSpace.AppendEntity(definition);

            definition.MTextAttributeDefinition = Text();

            Assert.Contains(Release(174), db.ToText().Replace("\r\n", "\n"), StringComparison.Ordinal);
        }

        [Fact]
        public void AFramedDrawingOfReleaseZero_OpenedAndSaved_NamesTheRelease()
        {
            var made = new DxfDatabase("AC1032");
            made.ModelSpace.AppendEntity(Text());
            string zero = made.ToText().Replace("\r\n", "\n").Replace(Release(174), Release(0));
            Assert.Contains(Release(0), zero, StringComparison.Ordinal);

            using (var stream = new MemoryStream())
            {
                DxfDatabase.Parse(zero).Save(stream);

                Assert.Contains(
                    Release(174),
                    System.Text.Encoding.UTF8.GetString(stream.ToArray()),
                    StringComparison.Ordinal
                );
            }
        }

        [Fact]
        public void ADrawingOfReleaseZeroWithNoFrame_KeepsItsBytes()
        {
            var made = new DxfDatabase("AC1032");
            made.ModelSpace.AppendEntity(new DxfMText { Contents = "abc", TextHeight = 2.5 });
            string zero = ReleaseZero(made).ToText();

            Assert.Equal(zero, DxfDatabase.Parse(zero).ToText());
        }

        private static string Release(int release) => "$ACADMAINTVER\n 90\n" + release + "\n";

        private static DxfDatabase ReleaseZero(DxfDatabase db)
        {
            string text = db.ToText().Replace("\r\n", "\n");

            if (!text.Contains("$ACADMAINTVER"))
            {
                text = text.Replace("$ACADVER\n  1\nAC1032\n", "$ACADVER\n  1\nAC1032\n  9\n" + Release(0));
            }

            Assert.Contains(Release(0), text, StringComparison.Ordinal);
            return DxfDatabase.Parse(text);
        }

        private static DxfMText Text() =>
            new DxfMText
            {
                Contents = "abc",
                TextHeight = 2.5,
                Width = 30.0,
                ShowBorders = true,
            };

        private static IEnumerable<DxfPolyline> Polylines(DxfDatabase db) =>
            db.BlockTable.SelectMany(b => b.OfType<DxfPolyline>());

        /// <summary>A drawing of R2013 as AutoCAD saves a framed MTEXT: its extended data naming the border polyline.</summary>
        private static DxfDatabase Framed(out DxfMText text, out DxfPolyline border)
        {
            var db = new DxfDatabase("AC1027");
            border = new DxfPolyline { Closed = true };
            border.AddVertexAt(0, new GeoPoint2(0, 0), 0, 0, 0);
            border.AddVertexAt(1, new GeoPoint2(5, 0), 0, 0, 0);
            border.AddVertexAt(2, new GeoPoint2(5, 5), 0, 0, 0);
            db.ModelSpace.AppendEntity(border);
            text = new DxfMText { Contents = "abc", TextHeight = 2.5 };
            db.ModelSpace.AppendEntity(text);
            text.ShowBorders = true;
            List<DxfTypedValue> data = text.XData.ToList();
            int end = data.FindIndex(v => v.Value == "ACAD_MTEXT_TEXT_BORDERS_END");
            data.InsertRange(end, new[] { new DxfTypedValue(1070, "5"), new DxfTypedValue(1005, border.Handle) });
            text.XData = data.ToArray();
            return db;
        }
    }
}
