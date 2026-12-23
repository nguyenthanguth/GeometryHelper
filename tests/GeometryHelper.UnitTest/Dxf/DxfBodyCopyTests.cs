using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Enums;
using GeometryHelper.Geometry;
using GeometryHelper.UnitTest.Dwg;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The ACIS data of a solid, region or surface goes with it wherever it is copied, and leaves the drawing with it: the
    /// SAB of the section ACDSDATA from R2013, the SAT of the entity before. AutoCAD 2021 has no body for an entity whose data
    /// stayed behind, and refuses a drawing whose data names an erased surface.
    /// </summary>
    public class DxfBodyCopyTests
    {
        private static DxfDatabase Key(string name) =>
            DxfDatabase.Parse(Encoding.UTF8.GetString(DwgAnswerKey.Key(name)));

        private static bool IsBody(DxfEntity entity) => DxfUnknownEntity.IsAcisBody(entity.DxfName);

        private static List<DxfUnknownEntity> Bodies(DxfBlockTableRecord block) =>
            block.Where(IsBody).Cast<DxfUnknownEntity>().ToList();

        // The bodies of model space moved into a block BOX, an INSERT of it in their place; nested, the INSERT is in a block
        // OUTER, which model space inserts.
        private static DxfDatabase Blocked(string key, bool nested = false)
        {
            DxfDatabase db = Key(key);
            var box = new DxfBlockTableRecord { Name = "BOX" };
            db.BlockTable.Add(box);
            db.WblockCloneObjects(db.ModelSpace.Where(IsBody).ToList(), box);

            foreach (DxfEntity entity in db.ModelSpace.ToList())
            {
                entity.Erase();
            }

            if (nested)
            {
                var outer = new DxfBlockTableRecord { Name = "OUTER" };
                db.BlockTable.Add(outer);
                outer.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), box));
                box = outer;
            }

            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), box));
            return db;
        }

        // Each body by its type and its records in SAT, whatever form its file holds them in.
        private static List<string> Records(DxfDatabase db, IEnumerable<DxfUnknownEntity> bodies) =>
            bodies
                .Select(body =>
                {
                    byte[] sab = db.File.AcisData(body.Handle);
                    string sat =
                        sab != null
                            ? DwgSat.ToSat(sab)
                            : string.Join(
                                "\n",
                                body.Groups.Where(g => g.TypeCode == 1 || g.TypeCode == 3)
                                    .Select(g => DxfUnknownEntity.Plain(g.Value))
                            );
                    // The head holds the version of the modeler; the records follow.
                    int records = sat.IndexOf("body", StringComparison.Ordinal);
                    Assert.True(records >= 0, body.DxfName + " has no data");
                    return body.DxfName + " " + (sab != null ? sat.Substring(records) : "text");
                })
                .OrderBy(s => s, StringComparer.Ordinal)
                .ToList();

        // How many records of ACIS data a saved drawing holds, and that each names a body that is in it.
        private static int Held(DxfDatabase db)
        {
            string text = db.ToText();
            List<DwgAnswerKey.Record> all = DwgAnswerKey.Parse(Encoding.UTF8.GetBytes(text));
            var bodies = new HashSet<string>(
                all.Where(r =>
                        (r.Section == "BLOCKS" || r.Section == "ENTITIES") && DxfUnknownEntity.IsAcisBody(r.Type)
                    )
                    .Select(r => r.Groups.First(g => g.Key == 5).Value.Trim())
            );
            List<DwgAnswerKey.Record> data = all.Where(r =>
                    r.Section == "ACDSDATA"
                    && r.Type == "ACDSRECORD"
                    && r.Groups.Any(g => g.Key == 2 && g.Value.Trim() == "ASM_Data")
                )
                .ToList();
            Assert.All(data, r => Assert.Contains(r.Groups.First(g => g.Key == 320).Value.Trim(), bodies));
            return data.Count;
        }

        private static IEnumerable<DxfUnknownEntity> AllBodies(DxfDatabase db) =>
            db.BlockTable.SelectMany(block => Bodies(block));

        [Theory]
        [InlineData("wblock")]
        [InlineData("wblocknested")]
        [InlineData("insert")]
        [InlineData("insertblock")]
        public void TheBodiesOfABlockCopiedToAnotherDrawing_KeepTheirData(string way)
        {
            DxfDatabase source = Blocked("acis_AC1032", way == "wblocknested");
            var target = new DxfDatabase("AC1032");

            if (way == "insert")
            {
                target.Insert(GeoTransform3.Identity, source, true);
            }
            else if (way == "insertblock")
            {
                target.Insert("NEW", source, true);
            }
            else
            {
                source.WblockCloneObjects(source.ModelSpace.ToList(), target.ModelSpace);
            }

            DxfDatabase saved = DxfDatabase.Parse(target.ToText());

            Assert.Equal(4, Bodies(saved.BlockTable["BOX"]).Count);
            Assert.Equal(
                Records(source, Bodies(source.BlockTable["BOX"])),
                Records(saved, Bodies(saved.BlockTable["BOX"]))
            );
            Assert.Equal(4, Held(saved));
        }

        [Fact]
        public void TheBodiesOfABlockOfADwg_KeepTheirData()
        {
            DxfDatabase source = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg("acis_AC1032")));
            var box = new DxfBlockTableRecord { Name = "BOX" };
            source.BlockTable.Add(box);
            source.WblockCloneObjects(source.ModelSpace.Where(IsBody).ToList(), box);
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), box);
            source.ModelSpace.AppendEntity(insert);
            var target = new DxfDatabase("AC1032");
            source.WblockCloneObjects(new List<DxfEntity> { insert }, target.ModelSpace);

            Assert.Equal(4, Held(target));
            Assert.Equal(Records(source, Bodies(box)), Records(target, Bodies(target.BlockTable["BOX"])));
        }

        [Theory]
        [InlineData("acis_AC1032", "AC1024")]
        [InlineData("acis_AC1032", "AC1018")]
        [InlineData("acis_AC1024", "AC1032")]
        [InlineData("acis_AC1018", "AC1027")]
        [InlineData("acis_AC1024", "AC1018")]
        public void TheBodiesOfABlockCopiedIntoAnotherVersion_AreGivenItsForm(string key, string version)
        {
            DxfDatabase source = Blocked(key);
            var target = new DxfDatabase(version);

            source.WblockCloneObjects(source.ModelSpace.ToList(), target.ModelSpace);

            bool binary = string.CompareOrdinal(version, "AC1027") >= 0;
            DxfDatabase saved = DxfDatabase.Parse(target.ToText());
            List<DxfUnknownEntity> bodies = Bodies(saved.BlockTable["BOX"]);
            Assert.Equal(4, bodies.Count);
            Assert.Equal(binary ? 4 : 0, Held(saved));
            Assert.All(bodies, body => Assert.Equal(!binary, body.Groups.Any(g => g.TypeCode == 1)));
            Assert.All(bodies.Where(body => body.DxfName == "3DSOLID"), body =>
                Assert.Equal(
                    string.CompareOrdinal(version, "AC1021") >= 0,
                    body.Groups.Any(g => g.TypeCode == 100 && g.Value == "AcDb3dSolid")
                )
            );
        }

        [Fact]
        public void ABodyThatCannotBeTurned_RefusesTheCopyBeforeAnythingIsWritten()
        {
            string text = Encoding
                .UTF8.GetString(DwgAnswerKey.Key("acis_AC1024"))
                .Replace(DxfUnknownEntity.Cipher("lump "), DxfUnknownEntity.Cipher("zzzz "));
            DxfDatabase source = DxfDatabase.Parse(text);
            var box = new DxfBlockTableRecord { Name = "BOX" };
            source.BlockTable.Add(box);
            source.WblockCloneObjects(source.ModelSpace.Where(IsBody).ToList(), box);
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), box);
            source.ModelSpace.AppendEntity(insert);
            var target = new DxfDatabase("AC1032");
            string before = target.ToText();

            ArgumentException refused = Assert.Throws<ArgumentException>(() =>
                source.WblockCloneObjects(new List<DxfEntity> { insert }, target.ModelSpace)
            );

            Assert.Contains("3DSOLID", refused.Message);
            Assert.Equal(before, target.ToText());
        }

        // The answer key with its solids named surfaces, whose data is held alike.
        private static DxfDatabase Surfaces() =>
            DxfDatabase.Parse(
                Encoding.UTF8.GetString(DwgAnswerKey.Key("acis_AC1032")).Replace("\n3DSOLID\r", "\nEXTRUDEDSURFACE\r")
            );

        [Fact]
        public void ErasedBodies_AreSavedWithoutTheirData_AndUneraseBringsItBack()
        {
            DxfDatabase db = Surfaces();
            List<DxfEntity> gone = db.ModelSpace.Where(IsBody).ToList();
            Assert.Equal(3, gone.Count(e => e.DxfName == "EXTRUDEDSURFACE"));
            List<string> before = Records(db, Bodies(db.ModelSpace));

            foreach (DxfEntity entity in gone)
            {
                entity.Erase();
            }

            Assert.Equal(0, Held(db));
            Assert.NotNull(db.File.AcisData(gone[0].Handle));

            db.UneraseObjects(gone);

            DxfDatabase saved = DxfDatabase.Parse(db.ToText());
            Assert.Equal(4, Held(saved));
            Assert.Equal(before, Records(saved, Bodies(saved.ModelSpace)));
        }

        [Fact]
        public void ABodyAddedAndErasedBeforeASave_LeavesNoData()
        {
            DxfDatabase db = Surfaces();
            DxfEntity copy = db.ModelSpace.First(IsBody).Clone();
            db.ModelSpace.AppendEntity(copy);
            copy.Erase();

            Assert.Equal(4, Held(db));
        }

        [Fact]
        public void ALineThatTakesTheHandleOfABody_LeavesNoData_AndTheBodyHandedBackHasIt()
        {
            DxfDatabase db = Surfaces();
            DxfEntity surface = db.ModelSpace.First(e => e.DxfName == "EXTRUDEDSURFACE");
            byte[] sab = db.File.AcisData(surface.Handle);
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 1, 0));

            surface.HandOverTo(line, false, false);

            Assert.Equal(3, Held(db));

            line.HandOverTo(surface, false, false);

            Assert.Equal(4, Held(db));
            Assert.Equal(sab, db.File.AcisData(surface.Handle));
        }

        [Fact]
        public void ACopyThatTakesThePlaceOfABody_IsGivenItsData()
        {
            DxfDatabase db = Surfaces();
            DxfEntity solid = db.ModelSpace.First(e => e.DxfName == "EXTRUDEDSURFACE");
            byte[] sab = db.File.AcisData(solid.Handle);
            string handle = solid.Handle;
            DxfEntity copy = solid.Clone();

            solid.HandOverTo(copy, true, true);

            Assert.Equal(4, Held(db));
            Assert.Equal(sab, db.File.AcisData(handle));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheSurfacesOfADwgThatAreNotRead_AreSaidToStayBehind(bool named)
        {
            DxfDatabase source = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg("acis_AC1032")));
            DwgRawObject raw = new DwgRawObject
            {
                Name = "EXTRUDEDSURFACE",
                Handle = 0xFFFF,
                Entity = new DwgRawEntity(),
            }.OwnedBy(Convert.ToUInt64(source.BlockTable["*Model_Space"].Handle, 16));
            source.File.RawObjects = new List<DwgRawObject> { raw };
            var said = new List<string>();
            var target = new DxfDatabase("AC1032");
            bool enabled = GeometryHelperLog.Enable;
            Action<GeometryHelperLogLevel, string, Exception> writer = GeometryHelperLog.Writer;

            try
            {
                GeometryHelperLog.Enable = true;
                GeometryHelperLog.Writer = (level, message, exception) =>
                {
                    if (level == GeometryHelperLogLevel.Warn)
                    {
                        said.Add(message);
                    }
                };

                if (named)
                {
                    target.Insert("NEW", source, true);
                }
                else
                {
                    target.Insert(GeoTransform3.Identity, source, true);
                }
            }
            finally
            {
                GeometryHelperLog.Writer = writer;
                GeometryHelperLog.Enable = enabled;
            }

            Assert.Contains(said, message => message.Contains("not copied: EXTRUDEDSURFACE 1."));
        }

        [Fact]
        public void FiveHundredRegionsCopiedAndMoved_TakeSecondsNotMinutes()
        {
            DxfDatabase db = Key("acis_AC1032");
            var region = (DxfUnknownEntity)db.ModelSpace.First(e => e.DxfName == "REGION");
            var clock = Stopwatch.StartNew();

            for (int i = 0; i < 500; i++)
            {
                db.ModelSpace.AppendEntity(region.Clone());
            }

            foreach (DxfEntity copy in db.ModelSpace.Where(e => e.DxfName == "REGION").ToList())
            {
                copy.TransformBy(GeoTransform3.Translation(new GeoVector3(0, 10, 0)));
            }

            // 0.2 s on the machine it was written on; 20 s when each step read the data of every other region.
            Assert.True(clock.Elapsed.TotalSeconds < 8.0, clock.Elapsed.ToString());
            Assert.Equal(504, Held(db));
        }
    }
}
