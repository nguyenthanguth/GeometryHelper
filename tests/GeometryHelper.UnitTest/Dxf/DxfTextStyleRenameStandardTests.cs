using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The text style Standard renamed: a TEXT of it names no style (no group 7), and named one that was not there any more,
    /// which in a DWG cost it its style, its justification and its second point.
    /// </summary>
    public class DxfTextStyleRenameStandardTests
    {
        [Fact]
        public void EveryTextThatNamedNoStyle_NamesTheNewNameInADwgToo()
        {
            DxfDatabase drawing = Drawing();

            drawing.TextStyleTable["Standard"].Name = "Notes";

            Named(drawing);
            var stream = new MemoryStream();
            DwgWriter.Write(drawing, stream, "AC1032");
            stream.Position = 0;
            DxfDatabase back = DwgReader.Open(stream);
            Named(back);
            DxfDBText text = back.ModelSpace.OfType<DxfDBText>().First(t => t.TextString == "middle");
            Assert.Equal(DxfTextHorizontalMode.TextCenter, text.HorizontalMode);
            Assert.Equal(5.0, text.AlignmentPoint.X, 9);
        }

        // AutoCAD 2021 gives a new text the current style.
        [Fact]
        public void ATextAddedAfterwards_IsOfTheCurrentStyle()
        {
            var drawing = new DxfDatabase("AC1032");
            drawing.TextStyleTable["Standard"].Name = "Notes";

            var text = new DxfDBText { TextString = "new", Height = 2 };
            var lines = new DxfMText { Contents = "new", TextHeight = 2 };
            drawing.ModelSpace.AppendEntity(text);
            drawing.ModelSpace.AppendEntity(lines);

            Assert.Equal("Notes", text.TextStyleName);
            Assert.NotNull(text.TextStyle);
            Assert.Equal("Notes", lines.TextStyleName);
        }

        // As AutoCAD 2021's WblockCloneObjects brings the style Standard with a text of it.
        [Fact]
        public void ATextCopiedInFromAnotherDrawing_BringsItsStandard()
        {
            var drawing = new DxfDatabase("AC1032");
            drawing.TextStyleTable["Standard"].Name = "Notes";
            var other = new DxfDatabase("AC1032");
            other.ModelSpace.AppendEntity(new DxfDBText { TextString = "from", Height = 2 });

            other.WblockCloneObjects(other.ModelSpace.ToList(), drawing.ModelSpace);

            Assert.NotNull(drawing.ModelSpace.OfType<DxfDBText>().Single().TextStyle);
        }

        private static DxfDatabase Drawing()
        {
            var drawing = new DxfDatabase("AC1032");
            drawing.ModelSpace.AppendEntity(new DxfDBText { TextString = "plain", Height = 2 });
            var middle = new DxfDBText { TextString = "middle", Height = 2 };
            drawing.ModelSpace.AppendEntity(middle);
            middle.HorizontalMode = DxfTextHorizontalMode.TextCenter;
            middle.AlignmentPoint = new GeoPoint3(5, 0, 0);
            drawing.ModelSpace.AppendEntity(new DxfMText { Contents = "lines", TextHeight = 2 });
            var block = new DxfBlockTableRecord { Name = "B" };
            drawing.BlockTable.Add(block);
            block.AppendEntity(
                new DxfAttributeDefinition
                {
                    Tag = "A",
                    TextString = "one",
                    Height = 2,
                }
            );
            var reference = new DxfBlockReference(GeoPoint3.Origin, block);
            drawing.ModelSpace.AppendEntity(reference);
            reference.AttributeCollection.AppendAttribute(
                new DxfAttributeReference
                {
                    Tag = "A",
                    TextString = "two",
                    Height = 2,
                }
            );
            return drawing;
        }

        private static void Named(DxfDatabase drawing)
        {
            Assert.All(drawing.ModelSpace.OfType<DxfDBText>(), t => Assert.Equal("Notes", t.TextStyleName));
            Assert.Equal("Notes", drawing.ModelSpace.OfType<DxfMText>().Single().TextStyleName);
            Assert.Equal("Notes", drawing.BlockTable["B"].OfType<DxfAttributeDefinition>().Single().TextStyleName);
            DxfBlockReference reference = drawing.ModelSpace.OfType<DxfBlockReference>().Single();
            Assert.Equal("Notes", reference.AttributeCollection.OfType<DxfAttributeReference>().Single().TextStyleName);
        }
    }
}
