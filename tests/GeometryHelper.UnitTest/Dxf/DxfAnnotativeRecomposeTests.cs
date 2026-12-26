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
    /// The annotative entities AutoCAD keeps in a drawing of R2000 to R2007 as a decomposition: an INSERT of an anonymous
    /// block with one copy for each scale, each on a layer that names its scale, put together again on opening.
    /// </summary>
    public class DxfAnnotativeRecomposeTests
    {
        private static readonly DxfTypedValue[] Decomposition =
        {
            new DxfTypedValue(1001, "AcadAnnotativeDecomposition"),
            new DxfTypedValue(1000, "AnnotativeData"),
            new DxfTypedValue(1002, "{"),
            new DxfTypedValue(1070, "1"),
            new DxfTypedValue(1070, "1"),
            new DxfTypedValue(1002, "}"),
        };

        // The layer of the copies of a scale: its name ends in a number, and its extension dictionary names both.
        private static void ScaleLayer(DxfDatabase db, string name, string scaleName, double drawingUnits)
        {
            var scales = db.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES");

            if (scales.GetContext(scaleName) == null)
            {
                scales.AddContext(
                    new DxfAnnotationScale
                    {
                        Name = scaleName,
                        PaperUnits = 1.0,
                        DrawingUnits = drawingUnits,
                    }
                );
            }

            var layer = new DxfLayerTableRecord { Name = name };
            db.LayerTable.Add(layer);
            layer.XData = Decomposition;
            layer.CreateExtensionDictionary();
            var info = new DxfXrecord();
            layer.ExtensionDictionary.SetAt("ASDK_XREC_ANNO_SCALE_INFO", info);
            info.Data = new[]
            {
                new DxfTypedValue(70, "1"),
                new DxfTypedValue(340, ((DxfAnnotationScale)scales.GetContext(scaleName)).Handle),
                new DxfTypedValue(340, db.LayerTable["0"].Handle),
                new DxfTypedValue(70, "-1"),
            };
        }

        private static DxfDBText Text(string layer, string words, double height) =>
            new DxfDBText
            {
                Layer = layer,
                TextString = words,
                Height = height,
                Position = new GeoPoint3(10.0, 20.0, 0.0),
            };

        private static void List(DxfDatabase db, params DxfEntity[] entities)
        {
            var list = new DxfXrecord();
            db.NamedObjectsDictionary.SetAt("ACDB_RECOMPOSE_DATA", list);
            list.Data = entities.Select(entity => new DxfTypedValue(330, entity.Handle)).ToArray();
        }

        /// <summary>A drawing of R2007 with one TEXT shown at 1:1 and 1:2, 1 and 2 high, taken apart; the handle of the INSERT.</summary>
        private static DxfDatabase Decomposed(out string handle, string secondWords = "note")
        {
            var db = new DxfDatabase("AC1021");
            ScaleLayer(db, "0 @ 1", "1:1", 1.0);
            ScaleLayer(db, "0 @ 2", "1:2", 2.0);
            var block = new DxfBlockTableRecord { Name = "COPIES" };
            db.BlockTable.Add(block);
            block.AppendEntity(Text("0 @ 1", "note", 1.0));
            block.AppendEntity(Text("0 @ 2", secondWords, 2.0));
            var insert = new DxfBlockReference(GeoPoint3.Origin, block);
            db.ModelSpace.AppendEntity(insert);
            insert.XData = Decomposition;
            List(db, insert);
            handle = insert.Handle;
            return db;
        }

        private static string[] Contexts(DxfDBObject entity) =>
            entity.GetContexts().Select(context => context.Name).ToArray();

        [Fact]
        public void A_text_of_two_scales_is_put_together_under_the_handle_of_its_INSERT()
        {
            string written = Decomposed(out string handle).ToText();

            DxfDatabase db = DxfDatabase.Parse(written);

            var text = Assert.IsType<DxfDBText>(db.GetObject(handle));
            Assert.Equal("note", text.TextString);
            Assert.Equal("0", text.Layer);
            Assert.Equal(1.0, text.Height, 9);
            Assert.Equal(new[] { "1:1", "1:2" }, Contexts(text));
            Assert.Single(db.ModelSpace);
            Assert.False(db.BlockTable.Has("COPIES"));
            Assert.False(db.LayerTable.Has("0 @ 1"));
            Assert.False(db.LayerTable.Has("0 @ 2"));
            Assert.Empty(db.Warnings);

            // Saved and opened again it is the same drawing, with nothing left to put together.
            DxfDatabase again = DxfDatabase.Parse(db.ToText());
            Assert.Equal(new[] { "1:1", "1:2" }, Contexts(again.GetObject(handle)));
            Assert.Single(again.ModelSpace);
        }

        [Fact]
        public void A_decomposition_read_from_a_DWG_of_R2007_is_put_together()
        {
            DxfDatabase made = Decomposed(out string handle);
            var bytes = new MemoryStream();
            DwgWriter.Write(made, bytes, "AC1021");

            DxfDatabase db = DwgReader.Open(new MemoryStream(bytes.ToArray()));

            var text = Assert.IsType<DxfDBText>(db.GetObject(handle));
            Assert.Equal("0", text.Layer);
            Assert.Equal(new[] { "1:1", "1:2" }, Contexts(text));
        }

        [Fact]
        public void An_entity_of_one_scale_on_the_layer_of_its_scale_is_moved_back()
        {
            var db = new DxfDatabase("AC1021");
            ScaleLayer(db, "0 @ 1", "1:2", 2.0);
            DxfDBText alone = Text("0 @ 1", "note", 2.0);
            db.ModelSpace.AppendEntity(alone);
            List(db, alone);

            DxfDatabase read = DxfDatabase.Parse(db.ToText());

            var text = Assert.IsType<DxfDBText>(read.GetObject(alone.Handle));
            Assert.Equal("0", text.Layer);
            Assert.Equal(new[] { "1:2" }, Contexts(text));
            Assert.False(read.LayerTable.Has("0 @ 1"));
        }

        [Fact]
        public void Copies_that_are_not_of_one_entity_are_left_as_they_stand_and_named()
        {
            string written = Decomposed(out string handle, "other words").ToText();

            DxfDatabase db = DxfDatabase.Parse(written);

            Assert.IsType<DxfBlockReference>(db.GetObject(handle));
            Assert.True(db.BlockTable.Has("COPIES"));
            Assert.True(db.LayerTable.Has("0 @ 2"));
            Assert.Contains(db.Warnings, warning =>
                warning.IndexOf(handle + " (its copies", StringComparison.Ordinal) >= 0
            );
        }
    }
}
