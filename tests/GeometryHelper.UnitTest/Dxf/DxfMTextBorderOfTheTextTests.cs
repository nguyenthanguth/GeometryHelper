using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>The border polyline of a framed MTEXT before R2018 as part of the text: read, forgotten and left out.</summary>
    public sealed class DxfMTextBorderOfTheTextTests
    {
        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        public void ExplodingAnInsert_GivesTheFramedTextAndNoBorderPolyline(string version)
        {
            var db = new DxfDatabase(version);
            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            Framed(block, out _, out _);
            var rectangle = Rectangle();
            block.AppendEntity(rectangle);
            var insert = new DxfBlockReference(GeoPoint3.Origin, block);
            db.ModelSpace.AppendEntity(insert);

            var parts = insert.Explode();

            // The user's own rectangle stays.
            Assert.Single(parts.OfType<DxfPolyline>());
            Assert.True(parts.OfType<DxfMText>().Single().ShowBorders);
        }

        [Fact]
        public void TheBordersAreReadByTheHandleOfTheirText_AndForgottenWithTheFrameKept()
        {
            var db = new DxfDatabase("AC1027");
            Framed(db.ModelSpace, out DxfMText text, out DxfPolyline border);

            var named = db.File.TextBorders();

            Assert.Equal(border.Handle, named[text.Handle]);

            text.ForgetBorder();

            Assert.Null(db.File.TextBorders());
            Assert.Null(text.BorderHandle());
            Assert.True(text.ShowBorders);
            Assert.DoesNotContain(text.XData, v => v.TypeCode == 1005);
        }

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        public void ACopyOfAFramedText_NamesNoHandleNought_AndCopiedWithItsBorderNamesTheCopy(string version)
        {
            var db = new DxfDatabase(version);
            Framed(db.ModelSpace, out DxfMText text, out DxfPolyline border);

            // AutoCAD 2021 draws no frame for a text naming handle 0.
            var alone = (DxfMText)text.Clone();
            db.ModelSpace.AppendEntity(alone);
            Assert.DoesNotContain(alone.XData, v => v.TypeCode == 1005);
            Assert.True(alone.ShowBorders);

            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            var copies = db.WblockCloneObjects(new DxfEntity[] { text, border }, block);
            Assert.Equal(copies[1].Handle, ((DxfMText)copies[0]).BorderHandle());
            Assert.Equal(border.Handle, text.BorderHandle());
        }

        [Fact]
        public void ADrawingWithNoFramedText_NamesNone()
        {
            var db = new DxfDatabase("AC1027");
            db.ModelSpace.AppendEntity(new DxfMText { Contents = "abc", TextHeight = 2.5 });

            Assert.Null(db.File.TextBorders());
        }

        private static DxfPolyline Rectangle()
        {
            var border = new DxfPolyline { Closed = true };
            border.AddVertexAt(0, new GeoPoint2(0, 0), 0, 0, 0);
            border.AddVertexAt(1, new GeoPoint2(5, 0), 0, 0, 0);
            border.AddVertexAt(2, new GeoPoint2(5, 5), 0, 0, 0);
            return border;
        }

        private static void Framed(DxfBlockTableRecord owner, out DxfMText text, out DxfPolyline border)
        {
            border = Rectangle();
            owner.AppendEntity(border);
            text = new DxfMText { Contents = "abc", TextHeight = 2.5 };
            owner.AppendEntity(text);
            text.ShowBorders = true;
            var data = text.XData.ToList();
            int end = data.FindIndex(v => v.Value == "ACAD_MTEXT_TEXT_BORDERS_END");
            data.InsertRange(end, new[] { new DxfTypedValue(1070, "5"), new DxfTypedValue(1005, border.Handle) });
            text.XData = data.ToArray();
        }
    }
}
