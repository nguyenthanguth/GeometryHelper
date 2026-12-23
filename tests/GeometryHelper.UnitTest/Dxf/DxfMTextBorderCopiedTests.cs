using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>A framed MTEXT and its border polyline copied in a block, and exploded from a nest.</summary>
    public sealed class DxfMTextBorderCopiedTests
    {
        [Theory]
        [InlineData("AC1015", false)]
        [InlineData("AC1024", false)]
        [InlineData("AC1027", false)]
        [InlineData("AC1027", true)]
        public void AnInsertCopiedToAnotherDrawing_KeepsItsTextNamingItsPolyline(string version, bool borderFirst)
        {
            DxfDatabase from = Block(version, borderFirst, out DxfBlockReference insert);
            var to = new DxfDatabase(version);

            from.WblockCloneObjects(new DxfEntity[] { insert }, to.ModelSpace);

            DxfBlockTableRecord block = to.BlockTable["B"];
            string polyline = block.OfType<DxfPolyline>().Single().Handle;
            Assert.Equal(polyline, block.OfType<DxfMText>().Single().BorderHandle());
        }

        [Fact]
        public void ExplodingANestedInsertThatCannotHoldThePlacing_GivesNoBorderPolyline()
        {
            DxfDatabase db = Block("AC1027", false, out DxfBlockReference nested);
            var outer = new DxfBlockTableRecord { Name = "OUTER" };
            db.BlockTable.Add(outer);
            db.WblockCloneObjects(new DxfEntity[] { nested }, outer);
            outer.OfType<DxfBlockReference>().Single().Rotation = 0.5;
            var insert = new DxfBlockReference(GeoPoint3.Origin, outer)
            {
                ScaleFactors = new GeoVector3(2.0, 1.0, 1.0),
            };
            db.ModelSpace.AppendEntity(insert);

            var parts = insert.Explode();

            Assert.NotEmpty(parts);
            Assert.DoesNotContain(parts, part => part is DxfPolyline);
        }

        /// <summary>A block B of a framed MTEXT and its border polyline, placed once.</summary>
        private static DxfDatabase Block(string version, bool borderFirst, out DxfBlockReference insert)
        {
            var db = new DxfDatabase(version);
            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            var border = new DxfPolyline { Closed = true };
            border.AddVertexAt(0, new GeoPoint2(0, 0), 0, 0, 0);
            border.AddVertexAt(1, new GeoPoint2(5, 0), 0, 0, 0);
            border.AddVertexAt(2, new GeoPoint2(5, 5), 0, 0, 0);
            var text = new DxfMText { Contents = "abc", TextHeight = 2.5 };

            if (borderFirst)
            {
                block.AppendEntity(border);
                block.AppendEntity(text);
            }
            else
            {
                block.AppendEntity(text);
                block.AppendEntity(border);
            }

            if (version == "AC1015")
            {
                // R2000 has no setter for the frame; its file holds it in the extended data.
                text.XData = new[]
                {
                    new DxfTypedValue(1001, "ACAD"),
                    new DxfTypedValue(1000, "ACAD_MTEXT_TEXT_BORDERS_BEGIN"),
                    new DxfTypedValue(1070, "80"),
                    new DxfTypedValue(1070, "16"),
                    new DxfTypedValue(1070, "46"),
                    new DxfTypedValue(1040, "1.5"),
                    new DxfTypedValue(1070, "81"),
                    new DxfTypedValue(1070, "1"),
                    new DxfTypedValue(1000, "ACAD_MTEXT_TEXT_BORDERS_END"),
                };
            }
            else
            {
                text.ShowBorders = true;
            }

            var data = text.XData.ToList();
            int end = data.FindIndex(v => v.Value == "ACAD_MTEXT_TEXT_BORDERS_END");
            data.InsertRange(end, new[] { new DxfTypedValue(1070, "5"), new DxfTypedValue(1005, border.Handle) });
            text.XData = data.ToArray();
            insert = new DxfBlockReference(GeoPoint3.Origin, block);
            db.ModelSpace.AppendEntity(insert);
            return db;
        }
    }
}
