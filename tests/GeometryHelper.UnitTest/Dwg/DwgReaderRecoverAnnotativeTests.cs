using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// A damaged DWG of R2000 or R2004 whose annotative entities are kept as a decomposition: recovered, it is the drawing
    /// <see cref="DwgReader.Open(Stream)"/> gives of the sound file, each entity annotative again as from a DWG.
    /// </summary>
    public class DwgReaderRecoverAnnotativeTests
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

        // Two copies, at 1:1 and 1:2, of one entity, as AutoCAD takes an annotative one apart.
        private static DxfBlockReference Apart(DxfDatabase db, string name, System.Func<string, double, DxfEntity> copy)
        {
            var block = new DxfBlockTableRecord { Name = name };
            db.BlockTable.Add(block);
            block.AppendEntity(copy("0 @ 1", 1.0));
            block.AppendEntity(copy("0 @ 2", 2.0));
            var insert = new DxfBlockReference(GeoPoint3.Origin, block);
            db.ModelSpace.AppendEntity(insert);
            insert.XData = Decomposition;
            return insert;
        }

        // A text, a leader whose last segment takes a hook line, a dimension whose style is overridden, and a line that is
        // none of these, at y = -100.
        private static byte[] Decomposed(string version, out string leader, out string dimension, out string line)
        {
            var db = new DxfDatabase("AC1021");
            ScaleLayer(db, "0 @ 1", "1:1", 1.0);
            ScaleLayer(db, "0 @ 2", "1:2", 2.0);

            DxfBlockReference text = Apart(db, "TEXTS", (layer, height) => new DxfDBText
                {
                    Layer = layer,
                    TextString = "note",
                    Height = height,
                    Position = new GeoPoint3(10, 20, 0),
                });
            DxfBlockReference pointer = Apart(db, "LEADERS", (layer, size) =>
            {
                var made = new DxfLeader { Layer = layer };
                made.AppendVertex(new GeoPoint3(0, 0, 0));
                made.AppendVertex(new GeoPoint3(10, 10, 0));
                made.AppendVertex(new GeoPoint3(20, 25, 0));
                return made;
            });
            foreach (DxfLeader made in db.BlockTable["LEADERS"].OfType<DxfLeader>().ToList())
            {
                var words = new DxfMText
                {
                    Layer = made.Layer,
                    Location = new GeoPoint3(22, 25, 0),
                    TextHeight = 1,
                    Contents = "here",
                };
                db.ModelSpace.AppendEntity(words);
                made.Annotation = words;
            }

            var picture = new DxfBlockTableRecord { Name = "PICTURE" };
            db.BlockTable.Add(picture);
            picture.AppendEntity(new DxfLine(new GeoPoint3(0, 60, 0), new GeoPoint3(50, 60, 0)));
            DxfBlockReference measure = Apart(db, "DIMS", (layer, size) =>
                new DxfRotatedDimension(
                    0.0,
                    new GeoPoint3(0, 40, 0),
                    new GeoPoint3(50, 40, 0),
                    new GeoPoint3(50, 60, 0),
                    string.Empty,
                    null
                )
                {
                    Layer = layer,
                    DimBlock = picture,
                }
            );

            foreach (DxfRotatedDimension made in db.BlockTable["DIMS"].OfType<DxfRotatedDimension>().ToList())
            {
                made.XData = new[] { new DxfTypedValue(1001, "ACAD"), new DxfTypedValue(1000, "DSTYLE") }
                    .Append(new DxfTypedValue(1002, "{"))
                    .Concat(
                        new[] { "172", "1", "174", "1", "175", "1", "279", "2", "289", "1" }.Select(
                            value => new DxfTypedValue(1070, value)
                        )
                    )
                    .Append(new DxfTypedValue(1002, "}"))
                    .ToArray();
            }

            var other = new DxfLine(new GeoPoint3(0, -100, 0), new GeoPoint3(100, -100, 0));
            db.ModelSpace.AppendEntity(other);
            var list = new DxfXrecord();
            db.NamedObjectsDictionary.SetAt("ACDB_RECOMPOSE_DATA", list);
            list.Data = new[] { text, pointer, measure }
                .Select(entity => new DxfTypedValue(330, entity.Handle))
                .ToArray();
            leader = pointer.Handle;
            dimension = measure.Handle;
            line = other.Handle;
            return DwgWriter.ToDwg(db, version);
        }

        private static string Contexts(DxfDatabase db, string handle)
        {
            var entity = (DxfEntity)db.GetObject(handle);
            return entity.GetType().Name
                + " "
                + string.Join(",", entity.GetContexts().Select(context => context.Name))
                + "\n"
                + Saved(db);
        }

        private static string Saved(DxfDatabase db)
        {
            var saved = new MemoryStream();
            db.Save(saved);
            return System.Text.Encoding.UTF8.GetString(saved.ToArray());
        }

        [Theory]
        [InlineData("AC1015", 0x4F)]
        [InlineData("AC1018", 0x90)]
        public void ADamagedFile_GivesTheAnnotativeEntitiesTheSoundOneGives(string version, int at)
        {
            byte[] file = Decomposed(version, out string leader, out string dimension, out _);
            DxfDatabase sound = DwgReader.Open(new MemoryStream(file));
            Assert.IsType<DxfLeader>(sound.GetObject(leader));
            Assert.IsType<DxfRotatedDimension>(sound.GetObject(dimension));
            file[at] ^= 0x5A;

            DxfDatabase database = DwgReader.Recover(new MemoryStream(file), out DxfRepairReport report);

            Assert.True(report.Count > 0);
            Assert.Equal(Contexts(sound, leader), Contexts(database, leader));
            Assert.Equal(Contexts(sound, dimension), Contexts(database, dimension));
        }
    }
}
