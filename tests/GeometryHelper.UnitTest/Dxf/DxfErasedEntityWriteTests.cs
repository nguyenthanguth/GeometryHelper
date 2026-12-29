using System;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// An erased entity is written, as AutoCAD 2021 writes one opened erased (colour, points, layer, extended data, an
    /// extension dictionary, the words of a text), and comes back as written; an erased record of a table is not.
    /// </summary>
    public class DxfErasedEntityWriteTests
    {
        private static GeoPoint3 P(double x, double y) => new GeoPoint3(x, y, 0);

        private static byte[] Bytes(DxfDatabase db)
        {
            var stream = new MemoryStream();
            db.Save(stream);
            return stream.ToArray();
        }

        private static DxfDatabase Opened(DxfDatabase db) => DxfDatabase.Open(new MemoryStream(Bytes(db)));

        private static void Write(DxfLine line, DxfDBText text, DxfPolyline polyline, DxfPolyline3d spatial)
        {
            line.ColorIndex = 3;
            line.StartPoint = P(2, 1);
            line.Layer = "NEW";
            line.XData = new[] { new DxfTypedValue(1001, "APPQ"), new DxfTypedValue(1000, "some text") };
            line.TransformBy(GeoTransform3.Translation(new GeoVector3(1, 0, 0)));
            line.CreateExtensionDictionary();
            line.ExtensionDictionary.SetAt("K", new DxfXrecord { Data = new[] { new DxfTypedValue(1, "kept") } });
            text.TextString = "xyz";
            polyline.SetPointAt(1, new GeoPoint2(7, 7));
            polyline.AddVertexAt(3, new GeoPoint2(0, 5), 0, 0, 0);
            spatial.First().Position = P(-1, -1);
        }

        private static (DxfDatabase, DxfEntity[]) Drawing()
        {
            var db = new DxfDatabase("AC1032");
            var line = new DxfLine(P(0, 0), P(10, 0));
            var text = new DxfDBText
            {
                Position = P(1, 1),
                TextString = "abc",
                Height = 2.5,
            };
            var polyline = new DxfPolyline();
            polyline.AddVertexAt(0, new GeoPoint2(0, 0), 0, 0, 0);
            polyline.AddVertexAt(1, new GeoPoint2(5, 0), 0, 0, 0);
            polyline.AddVertexAt(2, new GeoPoint2(5, 5), 0, 0, 0);
            var spatial = new DxfPolyline3d(DxfPoly3dType.SimplePoly, new[] { P(0, 0), P(1, 1), P(2, 0) }, false);
            var other = new DxfLine(P(50, 50), P(60, 50));
            var entities = new DxfEntity[] { line, text, polyline, spatial };

            foreach (DxfEntity entity in entities.Concat(new[] { other }))
            {
                db.ModelSpace.AppendEntity(entity);
            }

            return (db, entities);
        }

        // Written while erased and brought back, the drawing is that written while standing, byte for byte but for what a save
        // stamps; written after the erasure was saved, the same.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void WrittenWhileErased_ComesBackAsWritten(bool saved)
        {
            (DxfDatabase db, DxfEntity[] entities) = Drawing();

            foreach (DxfEntity entity in entities)
            {
                entity.Erase();
            }

            if (saved)
            {
                Bytes(db);
            }

            Write((DxfLine)entities[0], (DxfDBText)entities[1], (DxfPolyline)entities[2], (DxfPolyline3d)entities[3]);
            Assert.All(entities, e => Assert.True(e.IsErased));
            Assert.Equal(3, entities[0].ColorIndex);

            // Saved while erased: nothing of them, and nothing that points at them.
            DxfDatabase without = Opened(db);
            Assert.Single(without.ModelSpace.OfType<DxfLine>());
            Assert.Equal(0, without.Audit(false).Count);

            db.UneraseObjects(entities);
            DxfDatabase back = Opened(db);
            Assert.Equal(0, back.Audit(false).Count);
            var line = (DxfLine)back.ModelSpace.OfType<DxfLine>().First();
            Assert.Equal(3, line.ColorIndex);
            Assert.Equal("NEW", line.Layer);
            Assert.Equal(3.0, line.StartPoint.X, 9);
            Assert.Equal(11.0, line.EndPoint.X, 9);
            Assert.Equal("some text", line.XData[1].Value);
            Assert.Equal("kept", ((DxfXrecord)line.ExtensionDictionary.GetAt("K")).Data.Single().Value);
            Assert.Equal("xyz", back.ModelSpace.OfType<DxfDBText>().Single().TextString);
            DxfPolyline polyline = back.ModelSpace.OfType<DxfPolyline>().Single();
            Assert.Equal(4, polyline.NumberOfVertices);
            Assert.Equal(7.0, polyline.GetPoint2dAt(1).Y, 9);
            Assert.Equal(-1.0, back.ModelSpace.OfType<DxfPolyline3d>().Single().First().Position.X, 9);
        }

        // An erased entity written is not of the drawing's extents, and a layer it is given is in the drawing.
        [Fact]
        public void AnErasedEntityMovedFarAway_LeavesTheExtents()
        {
            (DxfDatabase db, DxfEntity[] entities) = Drawing();
            Bytes(db);
            var line = (DxfLine)entities[0];
            line.Erase();
            line.EndPoint = P(10000, 10000);
            Assert.True(Opened(db).Extmax.X < 1000);
            Assert.True(db.LayerTable.Has("0"));
        }

        // A save leaves the extension dictionary of an erased entity out; what is written into the entity after it still reaches
        // the contexts of an annotative one, and its own entries. Written after the save, it comes back as one written standing
        // and erased after: before, the TEXT moved 7 by 12 came back shown where it was, its context left as it stood.
        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void WrittenAfterTheSaveThatLeftItsDictionaryOut_ReachesItsContextsAndEntries(string version)
        {
            (DxfDatabase, DxfEntity[]) Annotated()
            {
                var db = new DxfDatabase(version);
                DxfObjectContextCollection scales = db.ObjectContextManager.GetContextCollection(
                    "ACDB_ANNOTATIONSCALES"
                );

                if (scales.GetContext("1:1") == null)
                {
                    scales.AddContext(
                        new DxfAnnotationScale
                        {
                            Name = "1:1",
                            PaperUnits = 1,
                            DrawingUnits = 1,
                        }
                    );
                }

                var text = new DxfDBText
                {
                    Position = P(10, 10),
                    TextString = "ABC",
                    Height = 2.5,
                };
                var words = new DxfMText
                {
                    Location = P(10, 30),
                    TextHeight = 2.5,
                    Contents = "MTX",
                    Width = 40.0,
                };
                var line = new DxfLine(P(0, 0), P(10, 0));

                foreach (DxfEntity entity in new DxfEntity[] { text, words, line })
                {
                    db.ModelSpace.AppendEntity(entity);
                }

                text.Annotative = DxfAnnotativeStates.True;
                words.Annotative = DxfAnnotativeStates.True;
                line.CreateExtensionDictionary();
                line.ExtensionDictionary.SetAt("K", Record("kept"));
                return (db, new DxfEntity[] { text, words, line });
            }

            static DxfXrecord Record(string value) => new DxfXrecord { Data = new[] { new DxfTypedValue(1, value) } };

            void Move(DxfEntity[] entities)
            {
                foreach (DxfEntity entity in entities)
                {
                    entity.TransformBy(GeoTransform3.Translation(new GeoVector3(7, 12, 0)));
                }

                ((DxfMText)entities[1]).Width = 55.0;
                entities[2].ExtensionDictionary.SetAt("L", Record("added"));
            }

            string Body(DxfDatabase db)
            {
                string text = Encoding.UTF8.GetString(Bytes(db));
                return text.Substring(text.IndexOf("CLASSES", StringComparison.Ordinal));
            }

            (DxfDatabase standing, DxfEntity[] theirs) = Annotated();
            Move(theirs);

            foreach (DxfEntity entity in theirs)
            {
                entity.Erase();
            }

            Bytes(standing);
            standing.UneraseObjects(theirs);

            (DxfDatabase db, DxfEntity[] mine) = Annotated();

            foreach (DxfEntity entity in mine)
            {
                entity.Erase();
            }

            Bytes(db);
            Move(mine);

            DxfDatabase without = Opened(db);
            Assert.Empty(without.ModelSpace);
            Assert.Equal(0, without.Audit(false).Count);

            db.UneraseObjects(mine);
            Assert.Equal(Body(standing), Body(db));
            Assert.Equal(0, Opened(db).Audit(false).Count);
        }

        // An INSERT erased takes no attribute, and the cells of an erased table and an erased record of a table are refused,
        // and say that they are. An erased POLYLINE takes vertices, as AutoCAD 2021's AppendVertex does
        // (DxfErasedPolylineRebuildTests).
        [Fact]
        public void WhatStaysRefused_SaysSo()
        {
            (DxfDatabase db, DxfEntity[] entities) = Drawing();
            var table = new DxfTable(P(0, 20), 3, 2, 9.0, 40.0);
            db.ModelSpace.AppendEntity(table);
            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            var insert = new DxfBlockReference(P(5, 5), block);
            db.ModelSpace.AppendEntity(insert);
            insert.Erase();
            table.Erase();
            var layer = new DxfLayerTableRecord { Name = "GONE" };
            db.LayerTable.Add(layer);
            layer.Erase();

            var attribute = Assert.Throws<InvalidOperationException>(() =>
                insert.AttributeCollection.AppendAttribute(new DxfAttributeReference(P(9, 9), "v", "T", null))
            );
            Assert.Contains("removed from its space", attribute.Message);
            Assert.Contains(
                "erased",
                Assert.Throws<InvalidOperationException>(() => table.SetTextString(1, 0, "a")).Message
            );
            Assert.Contains(
                "erased",
                Assert.Throws<InvalidOperationException>(() => table.SetRowHeight(1, 12.0)).Message
            );
            Assert.ThrowsAny<InvalidOperationException>(() => layer.IsOff = true);
            Assert.ThrowsAny<InvalidOperationException>(() => layer.Name = "OTHER");
        }
    }
}
