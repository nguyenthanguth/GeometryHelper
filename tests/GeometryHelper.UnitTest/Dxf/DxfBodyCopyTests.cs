using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Enums;
using GeometryHelper.Export;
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
        public void ABodyThatCannotBeTurned_GivenByItself_RefusesTheCopyBeforeAnythingIsWritten()
        {
            string text = Encoding
                .UTF8.GetString(DwgAnswerKey.Key("acis_AC1024"))
                .Replace(DxfUnknownEntity.Cipher("lump "), DxfUnknownEntity.Cipher("zzzz "));
            DxfDatabase source = DxfDatabase.Parse(text);
            var target = new DxfDatabase("AC1032");
            string before = target.ToText();

            ArgumentException refused = Assert.Throws<ArgumentException>(() =>
                source.WblockCloneObjects(source.ModelSpace.Where(IsBody).ToList(), target.ModelSpace)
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

        // The SAT lines of a body in text, deciphered, the group 1 ending each.
        private static List<string> SatLines(DxfEntity body)
        {
            var lines = new List<string>();
            var line = new StringBuilder();

            foreach (DxfTypedValue group in ((DxfUnknownEntity)body).Groups)
            {
                if (group.TypeCode == 1 || group.TypeCode == 3)
                {
                    line.Append(group.Value);

                    if (group.TypeCode == 1)
                    {
                        lines.Add(DxfUnknownEntity.Plain(line.ToString()));
                        line.Clear();
                    }
                }
            }

            return lines;
        }

        private static double[] Numbers3(string[] words, int at) =>
            new[] { Numbers.Parse(words[at]), Numbers.Parse(words[at + 1]), Numbers.Parse(words[at + 2]) };

        // Each end of each edge of a SAT of R2004 or later, as far from its vertex as its parameter puts it on its curve.
        private static List<double> EdgeEnds(string sat)
        {
            List<string[]> records = sat.Split('\n').Skip(3).Select(line => line.Split(' ')).ToList();
            string[] Record(string pointer) => records[int.Parse(pointer.Substring(1))];
            var off = new List<double>();

            foreach (string[] edge in records.Where(r => r[0] == "edge"))
            {
                string[] curve = Record(edge[9]);

                foreach (int end in new[] { 4, 6 })
                {
                    string[] vertex = Record(edge[end]);
                    double[] point = Numbers3(Record(vertex[vertex.Length - 2]), 4);
                    double t = Numbers.Parse(edge[end + 1]);
                    double[] on;

                    if (curve[0] == "straight-curve")
                    {
                        double[] root = Numbers3(curve, 4);
                        double[] direction = Numbers3(curve, 7);
                        on = root.Select((v, i) => v + t * direction[i]).ToArray();
                    }
                    else
                    {
                        Assert.Equal("ellipse-curve", curve[0]);
                        double[] centre = Numbers3(curve, 4);
                        double[] n = Numbers3(curve, 7);
                        double[] major = Numbers3(curve, 10);
                        double ratio = Numbers.Parse(curve[13]);
                        double[] minor =
                        {
                            (n[1] * major[2] - n[2] * major[1]) * ratio,
                            (n[2] * major[0] - n[0] * major[2]) * ratio,
                            (n[0] * major[1] - n[1] * major[0]) * ratio,
                        };
                        on = centre.Select((v, i) => v + Math.Cos(t) * major[i] + Math.Sin(t) * minor[i]).ToArray();
                    }

                    off.Add(Math.Sqrt(on.Select((v, i) => (v - point[i]) * (v - point[i])).Sum()));
                }
            }

            return off;
        }

        [Theory]
        [InlineData("AC1018", 64.0)]
        [InlineData("AC1021", 64.0)]
        [InlineData("AC1024", 0.04)]
        [InlineData("AC1027", 64.0)]
        [InlineData("AC1032", 1.0)]
        public void TheEdgesOfABodyOfR2000_GoingUp_EndAtTheirVertices_WhateverTheLengthOfALinesDirection(
            string version,
            double length
        )
        {
            // The box and the circle's region of R2000, the direction of every line made as long as a loft's: AutoCAD 2021
            // writes a lofted surface's edges with directions 64 long, and their parameters in lengths of those.
            AcisFormat form = AcisFormat.For(version);
            int ends = 0;

            foreach (DxfEntity body in Key("solids_AC1015").ModelSpace.Where(IsBody))
            {
                List<string> lines = SatLines(body)
                    .Select(line =>
                    {
                        string[] words = line.Split(' ');

                        if (words[0] == "straight-curve")
                        {
                            for (int i = words.Length - 6; i < words.Length - 3; i++)
                            {
                                words[i] = (Numbers.Parse(words[i]) * length).ToString(
                                    "R",
                                    CultureInfo.InvariantCulture
                                );
                            }
                        }

                        return string.Join(" ", words);
                    })
                    .ToList();

                string sat = form.Binary
                    ? DwgSat.ToSat(DwgSat.ToSab(lines, form, string.Empty), form)
                    : DwgSat.ToSat(lines, form);

                List<double> off = EdgeEnds(sat);
                ends += off.Count;
                Assert.All(off, distance => Assert.InRange(distance, 0.0, 1e-6));
            }

            // The twelve edges of the box and the one of the circle.
            Assert.Equal(26, ends);
        }

        // The answer key of R2000 with a record the modeler's grammars do not know added after its solid's: a box of flat
        // faces the library reads, but whose records it cannot turn.
        private static DxfDatabase Odd()
        {
            DxfDatabase key = Key("solids_AC1015");
            string[] lines = key.ToText().Split('\n');
            int at = -1;

            for (int i = 0, solid = 0; i + 1 < lines.Length; i += 2)
            {
                string code = lines[i].Trim();

                if (code == "0")
                {
                    solid = lines[i + 1].Trim() == "3DSOLID" ? 1 : 0;
                }
                else if (code == "1" && solid == 1)
                {
                    at = i + 2;
                }
            }

            Assert.True(at > 0);
            var odd = lines.ToList();
            odd.InsertRange(at, new[] { "  1", DxfUnknownEntity.Cipher("odd_thing-attrib $-1 -1 $-1 $-1 $-1 $1 #") });
            return DxfDatabase.Parse(string.Join("\n", odd));
        }

        [Fact]
        public void AFlatSolidThatCannotBeTurned_IsRefused_NotWrittenAsARegion()
        {
            DxfDatabase db = Odd();
            var target = new DxfDatabase("AC1032");
            string before = target.ToText();
            List<DxfEntity> solid = db.ModelSpace.Where(e => e.DxfName == "3DSOLID").ToList();

            var refused = Assert.Throws<ArgumentException>(() => db.WblockCloneObjects(solid, target.ModelSpace));

            Assert.Contains("3DSOLID", refused.Message);
            Assert.Equal(before, target.ToText());
            Assert.Empty(target.CopyWarnings);
        }

        [Theory]
        [InlineData("insert")]
        [InlineData("insertblock")]
        [InlineData("wblock of an INSERT")]
        [InlineData("append of an INSERT")]
        public void ABodyThatCannotGoToTheVersion_IsLeftOutAndSaid_AndTheRestGoes(string way)
        {
            DxfDatabase db = Odd();
            var target = new DxfDatabase("AC1032");

            if (way.EndsWith("INSERT", StringComparison.Ordinal))
            {
                var box = new DxfBlockTableRecord { Name = "BOX" };
                db.BlockTable.Add(box);
                db.WblockCloneObjects(db.ModelSpace.Where(IsBody).ToList(), box);
                var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), box);
                db.ModelSpace.AppendEntity(insert);

                if (way.StartsWith("wblock", StringComparison.Ordinal))
                {
                    db.WblockCloneObjects(new DxfEntity[] { insert }, target.ModelSpace);
                }
                else
                {
                    target.ModelSpace.AppendEntity(insert.Clone());
                }
            }
            else if (way == "insert")
            {
                target.Insert(GeoTransform3.Identity, db, true);
            }
            else
            {
                target.Insert("NEWB", db, true);
            }

            Assert.Equal("REGION", Assert.Single(AllBodies(target)).DxfName);
            Assert.Equal(1, Held(target));
            string said = Assert.Single(target.CopyWarnings);
            Assert.Contains("AC1032", said);
            Assert.EndsWith("3DSOLID 1.", said);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ABodyOfAReferenceThatCannotGoToTheVersion_IsLeftOutOfTheBind_AndTheRestIsBound(bool insertBind)
        {
            DxfDatabase db = Odd();
            var target = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = target.AttachXref("odd.dxf", "odd");

            target.BindXref(block, db, insertBind);

            Assert.False(block.IsFromExternalReference);
            Assert.Equal("REGION", Assert.Single(block, IsBody).DxfName);
            Assert.Equal(1, Held(target));
            Assert.EndsWith("3DSOLID 1.", Assert.Single(target.CopyWarnings));
        }

        [Fact]
        public void AGroupOfABodyLeftOut_ComesWithItsOtherMembers()
        {
            DxfDatabase db = Odd();
            var first = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 0, 0));
            var second = new DxfLine(new GeoPoint3(0, 1, 0), new GeoPoint3(1, 1, 0));
            db.ModelSpace.AppendEntity(first);
            db.ModelSpace.AppendEntity(second);
            var group = new DxfGroup("three", true);
            db.GroupDictionary.SetAt("G1", group);
            group.Append(new[] { db.ModelSpace.First(e => e.DxfName == "3DSOLID"), first, second });
            var target = new DxfDatabase("AC1032");

            target.Insert(GeoTransform3.Identity, db, true);

            var copied = (DxfGroup)Assert.Single(target.GroupDictionary).Value;
            Assert.Equal(new[] { "LINE", "LINE" }, copied.GetAllEntityIds().Select(e => e.DxfName));
        }

        [Fact]
        public void ADrawingInsertedElsewhere_IsNotRefusedForABodyItLeavesOut()
        {
            DxfDatabase db = Odd();

            foreach (DxfEntity other in db.ModelSpace.Where(e => e.DxfName != "3DSOLID").ToList())
            {
                other.Erase();
            }

            db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 0, 0)));
            var target = new DxfDatabase("AC1032");

            target.Insert(GeoTransform3.Translation(new GeoVector3(5, 0, 0)), db, true);

            Assert.Equal(5.0, Assert.Single(target.ModelSpace.OfType<DxfLine>()).StartPoint.X, 9);
            Assert.EndsWith("3DSOLID 1.", Assert.Single(target.CopyWarnings));

            // Refused before anything is copied: nothing is said of the copy before it.
            Assert.Throws<ArgumentException>(() => target.Insert(GeoTransform3.Identity, target, true));
            Assert.Empty(target.CopyWarnings);
        }

        [Fact]
        public void ABodyWithNoData_IsSaidToHaveNone()
        {
            DxfDatabase db = Surfaces();
            string handle = db.ModelSpace.First(e => e.DxfName == "EXTRUDEDSURFACE").Handle;
            db.File.ForgetAcisData(handle);
            DxfEntity empty = db.ModelSpace.First(e => e.Handle == handle);
            var target = new DxfDatabase("AC1024");

            var refused = Assert.Throws<ArgumentException>(() =>
                db.WblockCloneObjects(new[] { empty }, target.ModelSpace)
            );
            Assert.Contains("no ACIS data", refused.Message);

            target.Insert(GeoTransform3.Identity, db, true);

            Assert.Contains(target.CopyWarnings, said =>
                said.Contains("no ACIS data") && said.Contains("EXTRUDEDSURFACE 1")
            );
        }

        [Fact]
        public void ALineThatTookABodysPlace_ErasedAndBroughtBack_BringsNoDataBack()
        {
            DxfDatabase db = Surfaces();
            DxfEntity surface = db.ModelSpace.First(e => e.DxfName == "EXTRUDEDSURFACE");
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 1, 0));
            surface.HandOverTo(line, false, false);

            line.Erase();
            Assert.Equal(3, Held(db));
            db.UneraseObjects(new[] { line });

            Assert.Equal(3, Held(db));
        }
    }
}
