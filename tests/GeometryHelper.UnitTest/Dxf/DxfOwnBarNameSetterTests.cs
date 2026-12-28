using System;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A name with a | that the drawing has a record of its own of is taken by every setter that takes a name, as AutoCAD 2021
    /// took CLAYER, CELTYPE, TEXTSTYLE and DIMSTYLE of x|z, x|zl, x|zs and x|zd, and LayerId, LinetypeId, TextStyleId and
    /// DimensionStyle of them; a name with a | and no record is refused as before.
    /// </summary>
    public class DxfOwnBarNameSetterTests
    {
        private static GeoPoint3 P(double x, double y) => new GeoPoint3(x, y, 0);

        [Fact]
        public void TheSettingsOfTheDrawing_TakeANameWithABarItHasARecordOf()
        {
            DxfDatabase db = WithOwnBars();

            db.Clayer = "x|z";
            db.Celtype = "x|zl";
            db.Textstyle = "x|zs";
            db.Dimstyle = "x|zd";

            Assert.Equal(("x|z", "x|zl", "x|zs", "x|zd"), (db.Clayer, db.Celtype, db.Textstyle, db.Dimstyle));
            Assert.Throws<ArgumentException>(() => db.Clayer = "q|q");
            Assert.Throws<ArgumentException>(() => db.Dimstyle = "q|q");
            Assert.Throws<ArgumentException>(() => db.Textstyle = "q|q");
            Assert.Throws<ArgumentException>(() => db.Celtype = "q|q");
        }

        [Fact]
        public void EntitiesOfTheDrawing_TakeThoseNames()
        {
            DxfDatabase db = WithOwnBars();
            var line = new DxfLine(P(0, 0), P(10, 0));
            var text = new DxfDBText
            {
                Position = P(0, 5),
                TextString = "a",
                Height = 2.5,
            };
            var words = new DxfMText
            {
                Location = P(0, 10),
                Contents = "m",
                TextHeight = 2.5,
            };
            var tag = new DxfAttributeDefinition
            {
                Position = P(0, 20),
                Tag = "T",
                Height = 2.5,
            };
            var dimension = new DxfAlignedDimension(
                P(0, 0),
                P(10, 0),
                P(5, 5),
                "",
                db.DimStyleTable["Standard"] as DxfDimStyleTableRecord
            );
            var leader = new DxfLeader();
            leader.AppendVertex(P(0, 30));
            leader.AppendVertex(P(10, 35));
            var tolerance = new DxfTolerance { Location = P(0, 40), Text = "{\\Fgdt;j}%%v0.1" };

            var drawn = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(drawn);
            dimension.DimBlock = drawn;

            foreach (DxfEntity entity in new DxfEntity[] { line, text, words, tag, dimension, leader, tolerance })
            {
                db.ModelSpace.AppendEntity(entity);
                entity.Layer = "x|z";
                entity.Linetype = "x|zl";
            }

            text.TextStyleName = "x|zs";
            words.TextStyleName = "x|zs";
            tag.TextStyleName = "x|zs";
            dimension.DimensionStyleName = "x|zd";
            leader.DimensionStyleName = "x|zd";
            tolerance.DimensionStyleName = "x|zd";

            Assert.All(db.ModelSpace, e => Assert.Equal(("x|z", "x|zl"), (e.Layer, e.Linetype)));
            Assert.Equal(("x|zs", "x|zs", "x|zs"), (text.TextStyleName, words.TextStyleName, tag.TextStyleName));
            Assert.Equal(
                ("x|zd", "x|zd", "x|zd"),
                (dimension.DimensionStyleName, leader.DimensionStyleName, tolerance.DimensionStyleName)
            );
            Assert.Throws<ArgumentException>(() => line.Layer = "q|q");
            Assert.Throws<ArgumentException>(() => text.TextStyleName = "q|q");
            Assert.Throws<ArgumentException>(() => line.Layer = "|z");
        }

        [Fact]
        public void EntitiesMadeInNoDrawing_TakeThemAndAreAppended_ButNotANameTheDrawingHasNoRecordOf()
        {
            DxfDatabase db = WithOwnBars();
            var line = new DxfLine(P(0, 0), P(10, 0)) { Layer = "x|z", Linetype = "x|zl" };
            var text = new DxfDBText
            {
                Position = P(0, 5),
                TextString = "a",
                Height = 2.5,
                Layer = "x|z",
                TextStyleName = "x|zs",
            };

            db.ModelSpace.AppendEntity(line);
            db.ModelSpace.AppendEntity(text);

            Assert.Equal(("x|z", "x|zl", "x|zs"), (line.Layer, line.Linetype, text.TextStyleName));
            Assert.Throws<ArgumentException>(() =>
                db.ModelSpace.AppendEntity(new DxfLine(P(0, 0), P(10, 0)) { Layer = "q|q" })
            );
            Assert.Throws<ArgumentException>(() =>
                db.ModelSpace.AppendEntity(
                    new DxfDBText
                    {
                        TextString = "a",
                        Height = 2.5,
                        TextStyleName = "q|q",
                    }
                )
            );
            Assert.False(db.LayerTable.Has("q|q"));
        }

        [Fact]
        public void TheLookOfAnEntity_IsCopiedWithItsLayerOfABar()
        {
            DxfDatabase db = WithOwnBars();
            var from = new DxfLine(P(0, 0), P(10, 0)) { Layer = "x|z" };
            var to = new DxfLine(P(0, 5), P(10, 5));
            db.ModelSpace.AppendEntity(from);
            db.ModelSpace.AppendEntity(to);

            to.SetPropertiesFrom(from);

            Assert.Equal("x|z", to.Layer);
        }

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void ADwgWithTheseNames_IsReadBack_AndItsSettingsAreTakenAgain(string version)
        {
            DxfDatabase db = WithOwnBars();
            db.Clayer = "x|z";
            db.Textstyle = "x|zs";
            db.ModelSpace.AppendEntity(new DxfLine(P(0, 0), P(10, 0)) { Layer = db.Clayer });
            var dwg = new MemoryStream();

            DwgWriter.Write(db, dwg, version);
            DxfDatabase read = DwgReader.Open(new MemoryStream(dwg.ToArray()));

            var line = new DxfLine(P(0, 0), P(10, 0)) { Layer = read.Clayer };
            var text = new DxfDBText
            {
                TextString = "a",
                Height = 2.5,
                TextStyleName = read.Textstyle,
            };
            read.ModelSpace.AppendEntity(line);
            read.ModelSpace.AppendEntity(text);
            Assert.Equal(("x|z", "x|zs"), (line.Layer, text.TextStyleName));
        }

        [Theory]
        [InlineData("q|q", "Standard")]
        [InlineData("0", "q|q")]
        public void AnAttributeOfANameTheDrawingHasNoRecordOf_IsRefusedBeforeAnythingIsAdded(
            string layer,
            string textStyle
        )
        {
            DxfDatabase db = WithOwnBars();
            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            var held = new DxfBlockReference(P(0, 0), block);
            db.ModelSpace.AppendEntity(held);
            var made = new DxfBlockReference(P(5, 0), block);
            made.AttributeCollection.AppendAttribute(Attribute(layer, textStyle));
            string before = db.ToText();

            Assert.Throws<ArgumentException>(() =>
                held.AttributeCollection.AppendAttribute(Attribute(layer, textStyle))
            );
            Assert.Throws<ArgumentException>(() => db.ModelSpace.AppendEntity(made));

            Assert.Equal(before, db.ToText());
            Assert.Empty(held.AttributeCollection);
        }

        [Fact]
        public void AnAttributeOfTheDrawingsOwnNames_IsAppended()
        {
            DxfDatabase db = WithOwnBars();
            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            var held = new DxfBlockReference(P(0, 0), block);
            db.ModelSpace.AppendEntity(held);
            var made = new DxfBlockReference(P(5, 0), block);
            made.AttributeCollection.AppendAttribute(Attribute("x|z", "x|zs"));

            held.AttributeCollection.AppendAttribute(Attribute("x|z", "x|zs"));
            db.ModelSpace.AppendEntity(made);

            foreach (DxfBlockReference reference in new[] { held, made })
            {
                DxfAttributeReference attribute = Assert.Single(reference.AttributeCollection);
                Assert.Equal(("x|z", "x|zs"), (attribute.Layer, attribute.TextStyleName));
            }
        }

        private static DxfAttributeReference Attribute(string layer, string textStyle) =>
            new DxfAttributeReference
            {
                Tag = "T",
                TextString = "v",
                Height = 2.5,
                Layer = layer,
                TextStyleName = textStyle,
            };

        // A drawing with its own layer x|z, linetype x|zl, text style x|zs and dimension style x|zd.
        private static DxfDatabase WithOwnBars()
        {
            var db = new DxfDatabase("AC1032");
            var layer = new DxfLayerTableRecord { Name = "z" };
            db.LayerTable.Add(layer);
            var linetype = new DxfLinetypeTableRecord { Name = "zl" };
            db.LinetypeTable.Add(linetype);
            var style = new DxfTextStyleTableRecord { Name = "zs" };
            db.TextStyleTable.Add(style);
            var dimensions = new DxfDimStyleTableRecord { Name = "zd" };
            db.DimStyleTable.Add(dimensions);
            layer.Name = "x|z";
            linetype.Name = "x|zl";
            style.Name = "x|zs";
            dimensions.Name = "x|zd";
            return db;
        }
    }
}
