using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using GeometryHelper.UnitTest.Dwg;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A 3DSOLID, BODY, REGION or surface is moved, turned, mirrored and scaled as AutoCAD 2021 moves one, by the transform
    /// record of its ACIS data: its wires stand where the transformation puts them, after a save too, and nothing else of the
    /// data is written anew. The four surfaces made from a profile are refused by name.
    /// </summary>
    public class DxfBodyTransformTests
    {
        private static readonly GeoPoint3 Origin = new GeoPoint3(0, 0, 0);
        private static readonly GeoVector3 Up = new GeoVector3(0, 0, 1);

        private static DxfDatabase Key(string name) =>
            DxfDatabase.Parse(Encoding.UTF8.GetString(DwgAnswerKey.Key(name)));

        private static List<DxfUnknownEntity> Bodies(DxfBlockTableRecord block) =>
            block.Where(e => DxfUnknownEntity.IsAcisBody(e.DxfName)).Cast<DxfUnknownEntity>().ToList();

        private static GeoTransform3 Transform(string name)
        {
            switch (name)
            {
                case "move":
                    return GeoTransform3.Translation(new GeoVector3(100, 200, 300));
                case "turn":
                    return GeoTransform3.RotationAxis(new GeoPoint3(10, 20, 0), new GeoVector3(1, 2, 3), 0.7);
                case "mirror":
                    return GeoTransform3.Mirror(new GeoPlane3(new GeoPoint3(3, 0, 0), new GeoVector3(1, -1, 0)));
                case "scale":
                    return GeoTransform3.Scaling(new GeoPoint3(10, 20, 30), 2.5);
                default:
                    return GeoTransform3.Scaling(new GeoPoint3(10, 20, 30), 0.5)
                        * GeoTransform3.Mirror(new GeoPlane3(Origin, Up))
                        * GeoTransform3.RotationAxis(Origin, Up, 2.0)
                        * GeoTransform3.Translation(new GeoVector3(-7, 8, 9));
            }
        }

        // The points of the wires of a body: the ends and the centre of each, sorted, so that a mirror's order does not count.
        private static List<GeoPoint3> Wires(DxfUnknownEntity body)
        {
            var points = new List<GeoPoint3>();
            IReadOnlyList<DxfEntity> parts = body.WireParts(out int skipped);
            Assert.NotNull(parts);
            Assert.Equal(0, skipped);

            foreach (DxfEntity part in parts)
            {
                switch (part)
                {
                    case DxfLine line:
                        points.Add(line.StartPoint);
                        points.Add(line.EndPoint);
                        break;
                    case DxfCircle circle:
                        points.Add(circle.Center);
                        break;
                    case DxfArc arc:
                        points.Add(arc.Center);
                        break;
                    case DxfEllipse ellipse:
                        points.Add(ellipse.Center);
                        break;
                    case DxfDBPoint point:
                        points.Add(point.Position);
                        break;
                }
            }

            return points;
        }

        private static void AssertAt(IEnumerable<GeoPoint3> before, GeoTransform3 by, List<GeoPoint3> after)
        {
            List<GeoPoint3> expected = before.Select(p => by.Transform(p)).ToList();
            Assert.Equal(expected.Count, after.Count);
            var left = new List<GeoPoint3>(after);

            foreach (GeoPoint3 point in expected)
            {
                int at = left.FindIndex(p => p.DistanceTo(point) < 1E-6);
                Assert.True(at >= 0, "Nothing at " + point);
                left.RemoveAt(at);
            }
        }

        public static IEnumerable<object[]> EveryKeyAndTransform() =>
            from key in new[] { "acis_AC1018", "acis_AC1024", "acis_AC1027", "acis_AC1032" }
            from transform in new[] { "move", "turn", "mirror", "scale", "all" }
            select new object[] { key, transform };

        [Theory]
        [MemberData(nameof(EveryKeyAndTransform))]
        public void EveryBodyOfADrawing_IsMovedWhereTheTransformationPutsIt_AndStaysThereAfterASave(
            string key,
            string name
        )
        {
            DxfDatabase db = Key(key);
            List<DxfUnknownEntity> bodies = Bodies(db.ModelSpace);
            Assert.Equal(4, bodies.Count);
            List<List<GeoPoint3>> before = bodies.Select(Wires).ToList();
            GeoTransform3 transform = Transform(name);

            foreach (DxfUnknownEntity body in bodies)
            {
                body.TransformBy(transform);
            }

            List<DxfUnknownEntity> saved = Bodies(DxfDatabase.Parse(db.ToText()).ModelSpace);

            for (int i = 0; i < bodies.Count; i++)
            {
                AssertAt(before[i], transform, Wires(bodies[i]));
                AssertAt(before[i], transform, Wires(saved[i]));
            }
        }

        // The faces of a solid look out of it once mirrored, as AutoCAD 2021 writes the lines of one saved as R12 (210).
        [Theory]
        [InlineData("acis_AC1018", "mirror")]
        [InlineData("acis_AC1024", "all")]
        [InlineData("acis_AC1032", "mirror")]
        [InlineData("acis_AC1032", "all")]
        public void TheWiresOfASolidMirrored_CarryTheNormalsOfItsFacesMirrored(string key, string name)
        {
            DxfUnknownEntity solid = Bodies(Key(key).ModelSpace).First(b => b.DxfName == "3DSOLID");
            GeoTransform3 transform = Transform(name);
            List<GeoVector3> expected = solid
                .WireParts(out _)
                .Cast<DxfCurve>()
                .Select(NormalOf)
                .Select(transform.Transform)
                .ToList();

            solid.TransformBy(transform);

            List<GeoVector3> seen = solid.WireParts(out _).Cast<DxfCurve>().Select(NormalOf).ToList();
            Assert.Equal(expected.Count, seen.Count);
            Assert.All(expected.Zip(seen, (e, s) => e.DotProduct(s) / e.Length), cosine =>
                Assert.Equal(1.0, cosine, 9)
            );
        }

        private static GeoVector3 NormalOf(DxfCurve wire) =>
            wire is DxfLine line ? line.Normal
            : wire is DxfCircle circle ? circle.Normal
            : ((DxfArc)wire).Normal;

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void ABodyWhoseLastRecordIsCutShort_IsRefused(string version)
        {
            DxfDatabase db = Plain(version);
            DxfUnknownEntity solid = Assert.Single(Bodies(db.ModelSpace));
            GeoTransform3 transform = Transform("move");
            byte[] sab = db.File.AcisData(solid.Handle);

            if (sab != null)
            {
                Assert.NotNull(DwgSat.Moved(sab, transform));
                Assert.Null(DwgSat.Moved(sab.Take(Array.LastIndexOf(sab, (byte)0x11)).ToArray(), transform));
                return;
            }

            List<string> lines = Sat(db, solid).Split('\n').ToList();
            Assert.NotNull(DwgSat.Moved(lines, transform));
            int last = lines.FindLastIndex(l => l.Contains("#"));
            lines[last] = lines[last].Substring(0, lines[last].LastIndexOf('#') - 3);
            Assert.Null(DwgSat.Moved(lines, transform));
        }

        [Theory]
        [InlineData("acis_AC1024")]
        [InlineData("acis_AC1032")]
        public void ACopyOfASolidIsMoved_AndTheSolidStays(string key)
        {
            DxfDatabase db = Key(key);
            DxfUnknownEntity solid = Bodies(db.ModelSpace).First(b => b.DxfName == "3DSOLID");
            List<GeoPoint3> before = Wires(solid);
            GeoTransform3 transform = Transform("all");

            var copy = (DxfUnknownEntity)solid.GetTransformedCopy(transform);
            db.ModelSpace.AppendEntity(copy);

            List<DxfUnknownEntity> saved = Bodies(DxfDatabase.Parse(db.ToText()).ModelSpace);
            Assert.Equal(5, saved.Count);
            AssertAt(before, GeoTransform3.Identity, Wires(solid));
            AssertAt(before, transform, Wires(saved.Single(b => b.Handle == copy.Handle)));
        }

        [Theory]
        [InlineData("acis_AC1024")]
        [InlineData("acis_AC1032")]
        public void ADwgOfMovedSolids_KeepsThemWhereTheyWereMoved(string key)
        {
            DxfDatabase db = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg(key)));
            List<DxfUnknownEntity> bodies = Bodies(db.ModelSpace);
            List<List<GeoPoint3>> before = bodies.Select(Wires).ToList();
            GeoTransform3 transform = Transform("all");

            foreach (DxfUnknownEntity body in bodies)
            {
                body.TransformBy(transform);
            }

            var stream = new MemoryStream();
            DwgWriter.Write(db, stream, db.Version);
            List<DxfUnknownEntity> saved = Bodies(DwgReader.Open(new MemoryStream(stream.ToArray())).ModelSpace);

            Assert.Equal(bodies.Count, saved.Count);

            for (int i = 0; i < bodies.Count; i++)
            {
                AssertAt(before[i], transform, Wires(saved[i]));
            }
        }

        // A solid whose data the library wrote, with no transform record: the face of a region 40 by 30 named a 3DSOLID.
        private static DxfDatabase Plain(string version)
        {
            var database = new DxfDatabase(version);
            DxfRegionShape box = DxfRegionShape.Create(
                new DxfCurve[]
                {
                    new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(40, 0, 0)),
                    new DxfLine(new GeoPoint3(40, 0, 0), new GeoPoint3(40, 30, 0)),
                    new DxfLine(new GeoPoint3(40, 30, 0), new GeoPoint3(0, 30, 0)),
                    new DxfLine(new GeoPoint3(0, 30, 0), new GeoPoint3(0, 0, 0)),
                },
                null,
                Tolerance.Default
            );
            database.ModelSpace.AppendEntity(DxfUnknownEntity.CreateRegion(box, database));
            string text = database.ToText().Replace("\r\n", "\n");
            DxfDatabase solid = DxfDatabase.Parse(text.Replace("\nREGION\n", "\n3DSOLID\n"));
            Assert.Equal("3DSOLID", Assert.Single(Bodies(solid.ModelSpace)).DxfName);
            return solid;
        }

        // The records of the body in SAT, whatever form the file holds them in.
        private static string Sat(DxfDatabase db, DxfUnknownEntity body)
        {
            byte[] sab = db.File.AcisData(body.Handle);
            return sab != null
                ? DwgSat.ToSat(sab)
                : string.Join(
                    "\n",
                    body.Groups.Where(g => g.TypeCode == 1 || g.TypeCode == 3)
                        .Select(g => DxfUnknownEntity.Plain(g.Value))
                );
        }

        private static int Count(string text, string word) =>
            (text.Length - text.Replace(word, string.Empty).Length) / word.Length;

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void ABodyWithNoTransformRecord_IsGivenOne_AndAThousandMovesThereAndBack_LeaveOne(string version)
        {
            DxfDatabase db = Plain(version);
            DxfUnknownEntity solid = Assert.Single(Bodies(db.ModelSpace));
            List<GeoPoint3> before = Wires(solid);
            Assert.Equal(0, Count(Sat(db, solid), "transform $-1"));

            for (int i = 0; i < 1000; i++)
            {
                solid.TransformBy(GeoTransform3.Translation(new GeoVector3(1, 1, 1)));
                solid.TransformBy(GeoTransform3.Translation(new GeoVector3(-1, -1, -1)));
            }

            Assert.Equal(1, Count(Sat(db, solid), "transform $-1"));
            List<GeoPoint3> after = Wires(solid);

            for (int i = 0; i < before.Count; i++)
            {
                Assert.True(before[i].DistanceTo(after[i]) < 1E-9);
            }
        }

        [Theory]
        [InlineData("acis_AC1024")]
        [InlineData("acis_AC1032")]
        public void AThousandTurnsOfADegreeAndAHalf_ThatComeToFourTurns_GiveTheSolidBack(string key)
        {
            DxfDatabase db = Key(key);
            DxfUnknownEntity solid = Bodies(db.ModelSpace).First(b => b.DxfName == "3DSOLID");
            List<GeoPoint3> before = Wires(solid);
            GeoTransform3 turn = GeoTransform3.RotationAxis(Origin, Up, 1.44 * Math.PI / 180.0);

            for (int i = 0; i < 1000; i++)
            {
                solid.TransformBy(turn);
            }

            Assert.Equal(1, Count(Sat(db, solid), "transform $-1"));
            List<GeoPoint3> after = Wires(solid);

            for (int i = 0; i < before.Count; i++)
            {
                Assert.True(before[i].DistanceTo(after[i]) < 1E-8, before[i] + " " + after[i]);
            }
        }

        [Theory]
        [InlineData("acis_AC1024")]
        [InlineData("acis_AC1032")]
        public void ASolidMoved_IsLeftNoHistory_AndOneCopiedByTheIdentity_KeepsIt(string key)
        {
            // The solids of the drawing have no history: each is given a pointer to one here.
            DxfDatabase db = DxfDatabase.Parse(
                Encoding
                    .UTF8.GetString(DwgAnswerKey.Key(key))
                    .Replace("\r\n", "\n")
                    .Replace("\n350\n0\n", "\n350\nABCD\n")
            );
            string History(DxfEntity e) => ((DxfUnknownEntity)e).Groups.Single(g => g.TypeCode == 350).Value;
            DxfUnknownEntity solid = Bodies(db.ModelSpace).First(b => b.DxfName == "3DSOLID" && History(b) != "0");
            string held = History(solid);
            string before = db.ToText();

            solid.TransformBy(GeoTransform3.Identity);
            Assert.Equal(before, db.ToText());
            Assert.Equal(held, History(solid.GetTransformedCopy(GeoTransform3.Identity)));

            solid.TransformBy(Transform("move"));

            Assert.Equal("0", History(solid));
        }

        [Theory]
        [InlineData("acis_AC1024")]
        [InlineData("acis_AC1032")]
        public void ASolidScaledMoreOneWayThanAnother_IsRefusedByName_AndNothingIsWritten(string key)
        {
            DxfDatabase db = Key(key);
            DxfUnknownEntity solid = Bodies(db.ModelSpace).First(b => b.DxfName == "3DSOLID");
            string before = db.ToText();

            NotSupportedException refused = Assert.Throws<NotSupportedException>(() =>
                solid.TransformBy(GeoTransform3.Scaling(2.0, 1.0, 1.0))
            );

            Assert.Contains("3DSOLID", refused.Message);
            Assert.Contains("eCannotScaleNonUniformly", refused.Message);
            Assert.Equal(before, db.ToText());
        }

        [Theory]
        [InlineData("EXTRUDEDSURFACE")]
        [InlineData("LOFTEDSURFACE")]
        [InlineData("REVOLVEDSURFACE")]
        [InlineData("SWEPTSURFACE")]
        public void ASurfaceThatLacksTheGroupsOfItsClass_IsRefusedByName_AndNothingIsWritten(string kind)
        {
            DxfDatabase db = DxfDatabase.Parse(
                Encoding.UTF8.GetString(DwgAnswerKey.Key("acis_AC1032")).Replace("\n3DSOLID\r", "\n" + kind + "\r")
            );
            DxfUnknownEntity surface = Bodies(db.ModelSpace).First(b => b.DxfName == kind);
            string before = db.ToText();

            NotSupportedException refused = Assert.Throws<NotSupportedException>(() =>
                surface.TransformBy(Transform("move"))
            );

            Assert.Contains(kind, refused.Message);
            Assert.Equal(before, db.ToText());
        }

        [Theory]
        [InlineData("SURFACE")]
        [InlineData("PLANESURFACE")]
        [InlineData("NURBSURFACE")]
        [InlineData("BODY")]
        public void ABodyOrASurfaceOfNoProfile_IsMovedAsASolidIs(string kind)
        {
            DxfDatabase db = DxfDatabase.Parse(
                Encoding.UTF8.GetString(DwgAnswerKey.Key("acis_AC1032")).Replace("\n3DSOLID\r", "\n" + kind + "\r")
            );
            DxfUnknownEntity surface = Bodies(db.ModelSpace).First(b => b.DxfName == kind);
            List<GeoPoint3> before = Wires(surface);

            surface.TransformBy(Transform("all"));

            AssertAt(before, Transform("all"), Wires(surface));
        }

        [Theory]
        [InlineData("acis_AC1024")]
        [InlineData("acis_AC1032")]
        public void AnInsertOfABlockOfSolids_ExplodesIntoThemWhereItPutsThem(string key)
        {
            DxfDatabase db = Key(key);
            List<DxfUnknownEntity> bodies = Bodies(db.ModelSpace);
            List<List<GeoPoint3>> before = bodies.Select(Wires).ToList();
            var block = new DxfBlockTableRecord { Name = "BOX" };
            db.BlockTable.Add(block);
            db.WblockCloneObjects(bodies.Cast<DxfEntity>().ToList(), block);
            var insert = new DxfBlockReference(new GeoPoint3(100, 0, 0), block)
            {
                ScaleFactors = new GeoVector3(-2, 2, 2),
                Rotation = 0.5,
            };
            db.ModelSpace.AppendEntity(insert);
            GeoTransform3 placing =
                GeoTransform3.Translation(new GeoVector3(100, 0, 0))
                * GeoTransform3.RotationZ(0.5)
                * GeoTransform3.Scaling(-2, 2, 2);

            List<DxfUnknownEntity> parts = insert.Explode().Cast<DxfUnknownEntity>().ToList();

            Assert.Equal(4, parts.Count);

            for (int i = 0; i < parts.Count; i++)
            {
                db.ModelSpace.AppendEntity(parts[i]);
                AssertAt(before[i], placing, Wires(parts[i]));
            }

            // Scaled unlike along its axes, the solids are left out, as AutoCAD's EXPLODE leaves them.
            insert.ScaleFactors = new GeoVector3(2, 3, 1);
            Assert.DoesNotContain(insert.Explode(), part => ((DxfUnknownEntity)part).DxfName == "3DSOLID");
        }

        [Theory]
        [InlineData("acis_AC1024")]
        [InlineData("acis_AC1032")]
        public void ADrawingOfSolidsInsertedByAMove_BringsThemMoved(string key)
        {
            DxfDatabase source = Key(key);
            List<List<GeoPoint3>> before = Bodies(source.ModelSpace).Select(Wires).ToList();
            var target = new DxfDatabase(source.Version);
            GeoTransform3 transform = Transform("turn");

            target.Insert(transform, source, true);

            List<DxfUnknownEntity> saved = Bodies(DxfDatabase.Parse(target.ToText()).ModelSpace);
            Assert.Equal(4, saved.Count);

            for (int i = 0; i < saved.Count; i++)
            {
                AssertAt(before[i], transform, Wires(saved[i]));
            }
        }
    }
}
