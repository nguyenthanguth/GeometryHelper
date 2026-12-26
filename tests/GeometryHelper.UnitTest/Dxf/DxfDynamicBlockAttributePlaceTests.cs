using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>The attribute definitions of the anonymous block a property set on a dynamic block writes, placed anew.</summary>
    public class DxfDynamicBlockAttributePlaceTests
    {
        private static DxfDynamicBlockReferenceProperty Width(DxfBlockReference insert) =>
            insert.DynamicBlockReferencePropertyCollection.First(p => p.PropertyName == "Width");

        [Fact]
        public void ADefinitionStandingByItsTag_IsPlacedByItsDefaultInTheCopy()
        {
            var db = new DxfDatabase("AC1032");
            db.FontSearchPath = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            db.TextStyleTable["Standard"].FileName = "arial.ttf";
            var block = new DxfBlockTableRecord { Name = "Mark" };
            db.BlockTable.Add(block);
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            block.AppendEntity(line);
            var definition = new DxfAttributeDefinition
            {
                Tag = "VIEWNUMBER",
                TextString = "VIEWNUMBER",
                Height = 5,
                HorizontalMode = DxfTextHorizontalMode.TextCenter,
                AlignmentPoint = new GeoPoint3(20, 10, 0),
            };
            block.AppendEntity(definition);
            DxfBlockLinearParameter width = block.AddLinearParameter(
                "Width",
                string.Empty,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                -20,
                null
            );
            block.AddStretchAction(width, new GeoPoint2(90, -10), new GeoPoint2(110, 10), new DxfEntity[] { line });

            // The block holds the definition where its tag put it and a default of one letter, as AutoCAD's Elevation
            // sample holds VIEWNUMBER: at -10.848 in the block, at -0.939 in each copy.
            string text = db.ToText();
            string long1 = "  1\nVIEWNUMBER\n";
            Assert.Contains(long1, text);
            db = DxfDatabase.Parse(text.Replace(long1, "  1\n1\n"));
            db.FontSearchPath = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), db.BlockTable["Mark"]);
            db.ModelSpace.AppendEntity(insert);
            DxfAttributeDefinition own = db.BlockTable["Mark"].OfType<DxfAttributeDefinition>().Single();

            Width(insert).Value = 150.0;

            DxfAttributeDefinition copy = insert.BlockTableRecord.OfType<DxfAttributeDefinition>().Single();
            Assert.NotSame(own, copy);

            // "1" 5 high is some 3 wide, "VIEWNUMBER" some 48: the copy stands half of the first left of its point.
            Assert.InRange(own.Position.X, -10.0, 0.0);
            Assert.InRange(copy.Position.X, 17.0, 20.0);
            Assert.Equal(10.0, copy.Position.Y, 6);
        }
    }
}
