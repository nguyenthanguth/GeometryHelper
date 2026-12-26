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

        // A block of one ATTDEF, and an INSERT of it in another block for each scale given, each ATTRIB on the layer of its
        // scale holding the context of that scale, as AutoCAD writes annotative attributes of a block that is not annotative.
        private static DxfBlockTableRecord AttributeCopies(DxfDatabase db, string[] scaleLayers, string[] values)
        {
            var tagged = new DxfBlockTableRecord { Name = "TAGGED" };
            db.BlockTable.Add(tagged);
            tagged.AppendEntity(Text("0", "line", 1.0));
            var copies = new DxfBlockTableRecord { Name = "COPIES" };
            db.BlockTable.Add(copies);

            for (int i = 0; i < scaleLayers.Length; i++)
            {
                var copy = new DxfBlockReference(new GeoPoint3(10.0, 20.0, 0.0), tagged);
                copies.AppendEntity(copy);
                copy.AttributeCollection.AppendAttribute(
                    new DxfAttributeReference
                    {
                        Tag = "T",
                        TextString = values[i],
                        Height = i + 1.0,
                        Position = new GeoPoint3(10.0, 22.0, 0.0),
                        Layer = scaleLayers[i],
                    }
                );
            }

            return copies;
        }

        private static DxfBlockReference Insert(DxfDatabase db, DxfBlockTableRecord block, string application)
        {
            var insert = new DxfBlockReference(GeoPoint3.Origin, block);
            db.ModelSpace.AppendEntity(insert);
            DxfTypedValue[] said = Decomposition.ToArray();
            said[0] = new DxfTypedValue(1001, application);
            insert.XData = said;
            return insert;
        }

        private static DxfDatabase TwoScales()
        {
            var db = new DxfDatabase("AC1021");
            ScaleLayer(db, "0 @ 1", "1:1", 1.0);
            ScaleLayer(db, "0 @ 2", "1:2", 2.0);
            return db;
        }

        [Fact]
        public void An_INSERT_of_an_ordinary_block_with_annotative_attributes_is_put_together()
        {
            DxfDatabase made = TwoScales();
            DxfBlockTableRecord copies = AttributeCopies(made, new[] { "0 @ 1", "0 @ 2" }, new[] { "A7", "A7" });
            DxfBlockReference outer = Insert(made, copies, "AcadAnnotativeAttributeDecomposition");
            // AutoCAD lists the ATTRIBs of the copies beside the INSERT.
            List(
                made,
                new DxfEntity[] { outer }
                    .Concat(copies.OfType<DxfBlockReference>().Select(copy => (DxfEntity)copy.AttributeCollection[0]))
                    .ToArray()
            );

            DxfDatabase db = DxfDatabase.Parse(made.ToText());

            // Nothing that was put together or taken away is listed still.
            Assert.Empty(((DxfXrecord)db.NamedObjectsDictionary.GetAt("ACDB_RECOMPOSE_DATA")).Data);
            var insert = Assert.IsType<DxfBlockReference>(db.GetObject(outer.Handle));
            Assert.Equal("TAGGED", insert.Name);
            Assert.Equal(new GeoPoint3(10.0, 20.0, 0.0), insert.Position);
            DxfAttributeReference attribute = Assert.Single(insert.AttributeCollection);
            Assert.Equal("A7", attribute.TextString);
            Assert.Equal("0", attribute.Layer);
            Assert.Equal(1.0, attribute.Height, 9);
            Assert.Equal(new[] { "1:1", "1:2" }, Contexts(attribute));
            Assert.False(db.BlockTable.Has("COPIES"));
            Assert.False(db.LayerTable.Has("0 @ 2"));
            Assert.Empty(db.Warnings);
        }

        [Fact]
        public void Attribute_copies_of_other_words_are_left_as_they_stand()
        {
            DxfDatabase made = TwoScales();
            DxfBlockTableRecord copies = AttributeCopies(made, new[] { "0 @ 1", "0 @ 2" }, new[] { "A7", "B9" });
            DxfBlockReference outer = Insert(made, copies, "AcadAnnotativeAttributeDecomposition");
            List(made, outer);

            DxfDatabase db = DxfDatabase.Parse(made.ToText());

            Assert.Equal("COPIES", Assert.IsType<DxfBlockReference>(db.GetObject(outer.Handle)).Name);
            Assert.Equal(2, db.BlockTable["COPIES"].Count());
            Assert.Contains(db.Warnings, warning => warning.Contains(outer.Handle + " (its copies"));
        }

        [Fact]
        public void A_decomposition_another_INSERT_draws_is_left_as_it_stands()
        {
            DxfDatabase made = Decomposed(out string handle);
            var other = new DxfBlockReference(new GeoPoint3(500.0, 0.0, 0.0), made.BlockTable["COPIES"]);
            made.ModelSpace.AppendEntity(other);

            DxfDatabase db = DxfDatabase.Parse(made.ToText());

            Assert.True(db.BlockTable.Has("COPIES"));
            Assert.Equal("COPIES", Assert.IsType<DxfBlockReference>(db.GetObject(other.Handle)).Name);
            Assert.Equal("COPIES", Assert.IsType<DxfBlockReference>(db.GetObject(handle)).Name);
            Assert.Contains(db.Warnings, warning => warning.Contains(handle + " (its block"));
        }

        [Fact]
        public void A_decomposition_mirrored_by_its_normal_is_left_as_it_stands()
        {
            DxfDatabase made = Decomposed(out string handle);
            ((DxfBlockReference)made.GetObject(handle)).Normal = new GeoVector3(0.0, 0.0, -1.0);

            DxfDatabase db = DxfDatabase.Parse(made.ToText());

            Assert.IsType<DxfBlockReference>(db.GetObject(handle));
            Assert.Contains(db.Warnings, warning => warning.Contains(handle + " (its block is inserted"));
        }

        // An annotative block inserted once for each scale, as AutoCAD writes it: each copy and each ATTRIB holds its own
        // context, the default of its own dictionary, the ATTRIB's with that of its MTEXT in several lines.
        private static DxfDatabase HeldCopies(out DxfBlockReference outer, string secondBlock = "TAGGED")
        {
            DxfDatabase db = TwoScales();
            string[] layers = { "0 @ 1", "0 @ 2" };
            string[] blocks = { "TAGGED", secondBlock };
            var copies = new DxfBlockTableRecord { Name = "COPIES" };

            foreach (string name in blocks.Distinct())
            {
                var block = new DxfBlockTableRecord { Name = name };
                db.BlockTable.Add(block);
                block.AppendEntity(Text("0", "line", 1.0));
            }

            db.BlockTable.Add(copies);

            for (int i = 0; i < 2; i++)
            {
                var copy = new DxfBlockReference(new GeoPoint3(10.0, 20.0, 0.0), db.BlockTable[blocks[i]]);
                copies.AppendEntity(copy);
                copy.Layer = layers[i];
                copy.AttributeCollection.AppendAttribute(
                    new DxfAttributeReference
                    {
                        Tag = "T",
                        TextString = "A7",
                        Height = i + 1.0,
                        Position = new GeoPoint3(10.0, 22.0, 0.0),
                    }
                );
                var scale = (DxfAnnotationScale)
                    db
                        .ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES")
                        .GetContext(i == 0 ? "1:1" : "1:2");
                Hold(copy.Item, scale, "ACDB_BLKREFOBJECTCONTEXTDATA_CLASS", (70, "0"), (50, "0"));
                Hold(
                    copy.AttributeCollection[0].Item,
                    scale,
                    DxfDBText.AttributeContextType,
                    (70, "0"),
                    (290, "1"),
                    (101, "Embedded Object"),
                    (100, "AcDbObjectContextData"),
                    (70, "4"),
                    (290, "1")
                );
            }

            outer = Insert(db, copies, "AcadAnnotativeDecomposition");
            outer.Layer = "0";
            List(db, outer);
            return db;
        }

        private static void Hold(
            DxfItem owner,
            DxfAnnotationScale scale,
            string type,
            params (int Code, string Value)[] groups
        ) =>
            DxfDBObject.WriteCopyContexts(
                owner,
                new[]
                {
                    Tuple.Create(
                        scale,
                        type,
                        groups
                            .Select(g => new System.Collections.Generic.KeyValuePair<int, string>(g.Code, g.Value))
                            .ToList()
                    ),
                }
            );

        [Fact]
        public void A_context_added_to_an_attribute_in_several_lines_is_no_default_in_its_MTEXT_either()
        {
            string written = HeldCopies(out DxfBlockReference outer).ToText();

            DxfDatabase db = DxfDatabase.Parse(written);

            var insert = Assert.IsType<DxfBlockReference>(db.GetObject(outer.Handle));
            Assert.Equal("TAGGED", insert.Name);
            DxfAttributeReference attribute = Assert.Single(insert.AttributeCollection);
            var manager = (DxfDBDictionary)attribute.ExtensionDictionary.GetAt("AcDbContextDataManager");
            var scales = (DxfDBDictionary)manager.GetAt("ACDB_ANNOTATIONSCALES");

            // Of each context its own 290 (the default), that before its MTEXT (there is one) and the MTEXT's own.
            string[] defaults = scales
                .OrderBy(entry => entry.Key, StringComparer.Ordinal)
                .SelectMany(entry => entry.Value.Item.File.ObjectGroupsOf(entry.Value.Item))
                .Where(group => group.TypeCode == 290)
                .Select(group => group.Value.Trim())
                .ToArray();
            Assert.Equal(new[] { "1", "1", "1", "0", "1", "0" }, defaults);
        }

        [Fact]
        public void Copies_of_an_INSERT_of_another_block_are_left_as_they_stand()
        {
            string written = HeldCopies(out DxfBlockReference outer, "OTHER").ToText();

            DxfDatabase db = DxfDatabase.Parse(written);

            Assert.Equal("COPIES", Assert.IsType<DxfBlockReference>(db.GetObject(outer.Handle)).Name);
            Assert.Contains(db.Warnings, warning => warning.Contains(outer.Handle + " (its copies"));
        }
    }
}
