using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// What names an entity that is erased lets it go, as AutoCAD 2021 does at ERASE (measured in accoreconsole): the
    /// association of a dimension, a hatch that follows its boundaries, a group of 2D constraints, an associative array and
    /// a centre mark; OOPS ties the dimension and the hatch again. And the identifiers of the vertices of a polyline older
    /// than R2010 move with its vertices.
    /// </summary>
    public class DxfErasedSourceTests
    {
        private static DxfDatabase Drawing(string version, out DxfLine first, out DxfLine second)
        {
            var db = new DxfDatabase(version);
            first = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            second = new DxfLine(new GeoPoint3(0, 50, 0), new GeoPoint3(100, 50, 0));
            db.ModelSpace.AppendEntity(first);
            db.ModelSpace.AppendEntity(second);
            return db;
        }

        private static DxfRotatedDimension Dimension(DxfDatabase db, DxfEntity first, DxfEntity second)
        {
            var block = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(block);
            var dimension = new DxfRotatedDimension(
                0.0,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                new GeoPoint3(100, 20, 0),
                string.Empty,
                null
            )
            {
                DimBlock = block,
            };
            db.ModelSpace.AppendEntity(dimension);
            Tie(dimension, first, second);
            return dimension;
        }

        private static void Saved(DxfDatabase db) => db.Save(new MemoryStream());

        private static void Tie(DxfRotatedDimension dimension, DxfEntity first, DxfEntity second) =>
            dimension.SetDimAssoc(
                new[]
                {
                    new DxfOsnapPointRef(
                        0,
                        DxfOsnapType.StartPoint,
                        first.Handle,
                        0,
                        0.0,
                        new GeoPoint3(0, 0, 0),
                        null
                    ),
                    new DxfOsnapPointRef(
                        1,
                        DxfOsnapType.Endpoint,
                        second.Handle,
                        0,
                        1.0,
                        new GeoPoint3(100, 0, 0),
                        null
                    ),
                }
            );

        private static DxfDatabase Reopened(DxfDatabase db, bool dwg, string version)
        {
            var stream = new MemoryStream();

            if (dwg)
            {
                return DwgReader.Open(new MemoryStream(DwgWriter.ToDwg(db, version)));
            }

            db.Save(stream, version);
            return DxfDatabase.Open(new MemoryStream(stream.ToArray()));
        }

        public static IEnumerable<object[]> Saves()
        {
            foreach (string version in new[] { "AC1015", "AC1021", "AC1024", "AC1032" })
            {
                yield return new object[] { version, false };
                yield return new object[] { version, true };
            }
        }

        [Theory]
        [MemberData(nameof(Saves))]
        public void ErasingWhatADimensionMeasures_TakesItsAssociationAway(string version, bool dwg)
        {
            DxfDatabase db = Drawing(version, out DxfLine line, out _);
            DxfRotatedDimension dimension = Dimension(db, line, line);

            line.Erase();
            Saved(db);

            Assert.Null(dimension.DimAssoc);
            Assert.Null(dimension.ExtensionDictionary);
            Assert.Empty(dimension.GetPersistentReactorIds());
            DxfDatabase back = Reopened(db, dwg, version);
            DxfRotatedDimension read = back.ModelSpace.OfType<DxfRotatedDimension>().Single();
            Assert.Null(read.DimAssoc);
            Assert.Empty(read.GetPersistentReactorIds());
        }

        [Theory]
        [MemberData(nameof(Saves))]
        public void ErasingOneOfTwoLines_LeavesTheOtherPointTied(string version, bool dwg)
        {
            DxfDatabase db = Drawing(version, out DxfLine first, out DxfLine second);
            DxfRotatedDimension dimension = Dimension(db, first, second);

            second.Erase();
            Saved(db);

            DxfDimAssoc assoc = dimension.DimAssoc;
            Assert.Equal(1, assoc.AssociativityFlags);
            Assert.Equal(first.Handle, assoc.PointReferences.Single().ObjectHandle);
            DxfDatabase back = Reopened(db, dwg, version);
            DxfRotatedDimension read = back.ModelSpace.OfType<DxfRotatedDimension>().Single();
            Assert.Equal(1, read.DimAssoc.AssociativityFlags);
            Assert.Equal(
                back.ModelSpace.OfType<DxfLine>().Single().Handle,
                read.DimAssoc.PointReferences.Single().ObjectHandle
            );
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void UnerasingTheLine_TiesTheDimensionAgain(bool savedBetween)
        {
            DxfDatabase db = Drawing("AC1032", out DxfLine first, out DxfLine second);
            DxfRotatedDimension dimension = Dimension(db, first, second);

            first.Erase();
            second.Erase();

            if (savedBetween)
            {
                Saved(db);
                Assert.Null(dimension.DimAssoc);
            }

            db.UneraseObjects(new DxfEntity[] { first, second });

            DxfDimAssoc assoc = dimension.DimAssoc;
            Assert.Equal(3, assoc.AssociativityFlags);
            Assert.Equal(2, assoc.PointReferences.Count);
            Assert.Contains(assoc.Handle, first.GetPersistentReactorIds());
            Assert.Contains(assoc.Handle, second.GetPersistentReactorIds());
        }

        [Theory]
        [InlineData("AC1015", false)]
        [InlineData("AC1032", false)]
        [InlineData("AC1032", true)]
        public void ErasingALineInABlockADimensionMeasuresThroughAnInsert_WritesNoAssociationNamingIt(
            string version,
            bool dwg
        )
        {
            var db = new DxfDatabase(version);
            var block = new DxfBlockTableRecord { Name = "PART" };
            db.BlockTable.Add(block);
            var inside = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            var stays = new DxfLine(new GeoPoint3(0, 10, 0), new GeoPoint3(100, 10, 0));
            block.AppendEntity(inside);
            block.AppendEntity(stays);
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            var drawn = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(drawn);
            var dimension = new DxfRotatedDimension(
                0.0,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                new GeoPoint3(100, 20, 0),
                string.Empty,
                null
            )
            {
                DimBlock = drawn,
            };
            db.ModelSpace.AppendEntity(dimension);
            dimension.SetDimAssoc(
                new[]
                {
                    new DxfOsnapPointRef(
                        0,
                        DxfOsnapType.StartPoint,
                        inside.Handle,
                        2,
                        0,
                        0.0,
                        new GeoPoint3(0, 0, 0),
                        null,
                        2,
                        0,
                        null,
                        null,
                        pathHandles: new[] { insert.Handle }
                    ),
                }
            );
            string dropped = inside.Handle;

            inside.Erase();
            DxfDatabase back = Reopened(db, dwg, version);

            DxfRotatedDimension read = back.ModelSpace.OfType<DxfRotatedDimension>().Single();
            Assert.DoesNotContain(
                read.DimAssoc?.PointReferences ?? (IReadOnlyList<DxfOsnapPointRef>)new DxfOsnapPointRef[0],
                r => r.ObjectHandle == dropped
            );
        }

        private static DxfHatch Hatch(DxfDatabase db, out DxfCircle outer, out DxfCircle island)
        {
            outer = new DxfCircle(new GeoPoint3(0, 0, 0), GeoVector3.ZAxis, 100.0);
            island = new DxfCircle(new GeoPoint3(0, 0, 0), GeoVector3.ZAxis, 20.0);
            db.ModelSpace.AppendEntity(outer);
            db.ModelSpace.AppendEntity(island);
            var hatch = new DxfHatch();

            foreach (
                (DxfHatchLoopTypes type, double r) in new[]
                {
                    (DxfHatchLoopTypes.External, 100.0),
                    (DxfHatchLoopTypes.Default, 20.0),
                }
            )
            {
                hatch.AppendLoop(type, new[] { new GeoPoint2(-r, 0), new GeoPoint2(r, 0) }, new[] { 1.0, 1.0 });
            }

            db.ModelSpace.AppendEntity(hatch);
            hatch.SetAssociatedObjects(
                new IReadOnlyList<DxfEntity>[] { new DxfEntity[] { outer }, new DxfEntity[] { island } }
            );
            return hatch;
        }

        [Fact]
        public void ErasingTheBoundaryOfAHatch_LeavesItFollowingNothing_AndUneraseTiesItAgain()
        {
            var db = new DxfDatabase("AC1032");
            DxfHatch hatch = Hatch(db, out DxfCircle outer, out DxfCircle island);

            outer.Erase();
            Saved(db);

            Assert.False(hatch.Associative);
            Assert.Equal(2, hatch.NumberOfLoops);
            Assert.Empty(island.GetPersistentReactorIds());

            db.UneraseObjects(new DxfEntity[] { outer });

            Assert.True(hatch.Associative);
            Assert.Equal(new[] { hatch.Handle }, outer.GetPersistentReactorIds());
            Assert.Equal(new[] { hatch.Handle }, island.GetPersistentReactorIds());
        }

        [Fact]
        public void ErasingAnIslandOfAHatch_TakesItsLoopAndTheHatchStillFollows()
        {
            var db = new DxfDatabase("AC1032");
            DxfHatch hatch = Hatch(db, out DxfCircle outer, out DxfCircle island);

            island.Erase();
            Saved(db);

            Assert.True(hatch.Associative);
            Assert.Equal(1, hatch.NumberOfLoops);
            Assert.Equal(new[] { hatch.Handle }, outer.GetPersistentReactorIds());
        }

        // ---- the associative framework, its records made by hand as AutoCAD nests them ----

        private static DxfItem Record(DxfDatabase db, string type, string owner, params object[] groups) =>
            db.File.AddObject(type, owner, b =>
            {
                for (int i = 0; i + 1 < groups.Length; i += 2)
                {
                    b.Group((int)groups[i], (string)groups[i + 1]);
                }
            });

        private static string HandleOf(DxfDatabase db, DxfItem item) => DxfDBObject.OfObject(item).Handle;

        private static string Network(DxfDatabase db) =>
            HandleOf(
                db,
                Record(
                    db,
                    "ACDBASSOCNETWORK",
                    db.NamedObjectsDictionary.Handle,
                    100,
                    "AcDbAssocNetwork",
                    90,
                    "0",
                    90,
                    "1",
                    90,
                    "1",
                    330,
                    "0",
                    90,
                    "0"
                )
            );

        // Gives a record the groups of its class, after its handle, reactors and owner.
        private static void Body(DxfDatabase db, DxfItem item, params (int Code, string Value)[] groups)
        {
            var all = db
                .File.TailOf(item, 0)
                .TakeWhile(g => g.TypeCode != 100)
                .Select(g => new KeyValuePair<int, string>(g.TypeCode, g.Value))
                .ToList();
            all.AddRange(groups.Select(g => new KeyValuePair<int, string>(g.Code, g.Value)));
            db.File.ReplaceTail(item, 0, all);
        }

        // Puts the one action into the network's list, in the place of the 330 0 it was made with.
        private static void Lists(DxfDatabase db, string network, string action) =>
            Body(
                db,
                db.File.ObjectItem(network),
                (100, "AcDbAssocNetwork"),
                (90, "0"),
                (90, "1"),
                (90, "1"),
                (360, action),
                (90, "0")
            );

        private static string Count(DxfDatabase db, string network) =>
            db.File.TailOf(db.File.ObjectItem(network), 0).Where(g => g.TypeCode == 90).Skip(2).First().Value.Trim();

        [Fact]
        public void ErasingALineUnderAGeometricConstraint_TakesTheGroupOut_AndADwgSaysSo()
        {
            DxfDatabase db = Drawing("AC1032", out DxfLine line, out DxfLine stays);
            string network = Network(db);
            Constrained(db, network, out _, line, stays);

            line.Erase();
            DwgWriter.ToDwg(db, "AC1032", out IDictionary<string, int> leftOut);

            Assert.Equal("0", Count(db, network));
            Assert.Equal(1, leftOut["ACDBASSOC2DCONSTRAINTGROUP"]);
        }

        private static DxfItem Action(
            DxfDatabase db,
            string network,
            string bodyType,
            DxfEntity on,
            bool writes,
            out DxfItem dependency
        )
        {
            DxfItem action = Record(db, "ACDBASSOCACTION", network, 100, "AcDbAssocAction", 90, "2");
            string handle = HandleOf(db, action);
            DxfItem body = Record(db, bodyType, handle, 100, "AcDbAssocActionBody", 90, "0");
            dependency = Record(
                db,
                "ACDBASSOCGEOMDEPENDENCY",
                handle,
                100,
                "AcDbAssocDependency",
                90,
                "2",
                90,
                "0",
                290,
                "1",
                290,
                writes ? "1" : "0",
                330,
                on.Handle
            );
            Body(
                db,
                action,
                (100, "AcDbAssocAction"),
                (90, "2"),
                (90, "0"),
                (330, network),
                (360, HandleOf(db, body)),
                (90, "1"),
                (90, "1"),
                (90, "1"),
                (360, HandleOf(db, dependency))
            );
            Lists(db, network, handle);
            db.File.SetReactor(on.Item, HandleOf(db, dependency), true);
            return action;
        }

        [Fact]
        public void ErasingThePathOfAnArray_TakesTheDependencyOutOfItsAction()
        {
            DxfDatabase db = Drawing("AC1032", out DxfLine path, out _);
            string network = Network(db);
            DxfItem action = Action(db, network, "ACDBASSOCARRAYACTIONBODY", path, false, out DxfItem dependency);
            string dropped = HandleOf(db, dependency);

            path.Erase();
            Saved(db);

            Assert.Equal("1", Count(db, network));
            Assert.DoesNotContain(db.File.TailOf(action, 0), g => g.Value.Trim() == dropped);
        }

        [Fact]
        public void ErasingWhatAnArrayWrites_TakesItsActionOutOfTheNetwork()
        {
            DxfDatabase db = Drawing("AC1032", out DxfLine array, out _);
            string network = Network(db);
            Action(db, network, "ACDBASSOCARRAYACTIONBODY", array, true, out _);

            array.Erase();
            Saved(db);

            Assert.Equal("0", Count(db, network));
        }

        [Fact]
        public void ErasingWhatACentreMarkIsOn_MarksItsDependency_AndUneraseTakesTheMarkOff()
        {
            DxfDatabase db = Drawing("AC1032", out DxfLine line, out _);
            string network = Network(db);
            Action(db, network, "AcDbCenterMarkActionBody", line, false, out DxfItem dependency);

            string Status() => db.File.TailOf(dependency, 0).Where(g => g.TypeCode == 90).Skip(1).First().Value.Trim();

            line.Erase();
            Saved(db);
            Assert.Equal("5", Status());

            db.UneraseObjects(new DxfEntity[] { line });
            Assert.Equal("0", Status());
        }

        // ---- what is let go only as the drawing is saved, so that a program that follows the erasure itself still finds it ----

        [Fact]
        public void TheTiesOfAnErasedLine_StandUntilTheDrawingIsSaved()
        {
            DxfDatabase db = Drawing("AC1032", out DxfLine line, out _);
            DxfRotatedDimension dimension = Dimension(db, line, line);

            line.Erase();

            Assert.Equal(new[] { dimension.DimAssoc.Handle }, line.GetPersistentReactorIds());
            Saved(db);
            Assert.Null(dimension.DimAssoc);
        }

        // A group of 2D constraints on both lines.
        private static DxfItem Constrained(
            DxfDatabase db,
            string network,
            out List<DxfItem> dependencies,
            params DxfLine[] on
        )
        {
            DxfItem group = Record(db, "ACDBASSOC2DCONSTRAINTGROUP", network, 100, "AcDbAssocAction", 90, "2");
            dependencies = new List<DxfItem>();

            foreach (DxfLine line in on)
            {
                DxfItem dependency = Record(
                    db,
                    "ACDBASSOCGEOMDEPENDENCY",
                    HandleOf(db, group),
                    100,
                    "AcDbAssocDependency",
                    90,
                    "2",
                    90,
                    "0",
                    330,
                    line.Handle
                );
                db.File.SetReactor(line.Item, HandleOf(db, dependency), true);
                dependencies.Add(dependency);
            }

            var groups = new List<(int, string)> { (100, "AcDbAssocAction") };
            groups.AddRange(dependencies.Select(d => (360, HandleOf(db, d))));
            Body(db, group, groups.ToArray());
            Lists(db, network, HandleOf(db, group));
            return group;
        }

        [Fact]
        public void AGroupOfConstraintsCutBeforeTheDrawingIsSaved_IsKept()
        {
            DxfDatabase db = Drawing("AC1032", out DxfLine first, out DxfLine second);
            string network = Network(db);
            DxfItem group = Constrained(db, network, out List<DxfItem> dependencies, first, second);

            first.Erase();
            Assert.Equal("1", Count(db, network));

            // As OpenCAD2D follows the erasure: the group keeps the constraints of the line that stays, its records used again.
            Body(db, dependencies[0], (100, "AcDbAssocDependency"), (90, "2"), (90, "0"), (330, second.Handle));
            Saved(db);

            Assert.Equal("1", Count(db, network));
            Assert.False(group.IsRemoved);
            Assert.Equal(0, db.File.ConstraintGroupsDropped);
        }

        [Fact]
        public void AGroupOfConstraintsInABlock_GoesWithALineOfTheBlock()
        {
            DxfDatabase db = Drawing("AC1032", out _, out _);
            var block = new DxfBlockTableRecord { Name = "PART" };
            db.BlockTable.Add(block);
            var first = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            var second = new DxfLine(new GeoPoint3(0, 50, 0), new GeoPoint3(100, 50, 0));
            block.AppendEntity(first);
            block.AppendEntity(second);
            string network = Network(db);
            Constrained(db, network, out _, first, second);

            first.Erase();
            Saved(db);

            Assert.Equal("0", Count(db, network));
        }

        [Fact]
        public void AGroupOfConstraintsTakenOut_IsSaidByASaveInAVersion()
        {
            DxfDatabase db = Drawing("AC1032", out DxfLine first, out DxfLine second);
            Constrained(db, Network(db), out _, first, second);

            first.Erase();

            Assert.Contains(
                "1 group of 2D constraints is left out: an entity it held was erased.",
                db.Save(new MemoryStream(), "AC1032")
            );
        }

        [Fact]
        public void AGroupOfConstraintsErasedWithAllItHolds_IsNotSaidToBeLeftOut()
        {
            DxfDatabase db = Drawing("AC1032", out DxfLine first, out DxfLine second);
            string network = Network(db);
            Constrained(db, network, out _, first, second);

            foreach (DxfEntity entity in db.ModelSpace)
            {
                entity.Erase();
            }

            DwgWriter.ToDwg(db, "AC1032", out IDictionary<string, int> leftOut);

            Assert.Equal("0", Count(db, network));
            Assert.False(leftOut.ContainsKey("ACDBASSOC2DCONSTRAINTGROUP"));
        }

        [Fact]
        public void ADimensionTiedAnewAfterAnErasure_IsTiedToTheNewLineByUnerase()
        {
            DxfDatabase db = Drawing("AC1032", out DxfLine first, out DxfLine second);
            DxfRotatedDimension dimension = Dimension(db, first, second);
            var third = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            db.ModelSpace.AppendEntity(third);

            first.Erase();
            second.Erase();
            Saved(db);
            db.UneraseObjects(new DxfEntity[] { first });
            Tie(dimension, third, third);
            third.Erase();
            Saved(db);
            db.UneraseObjects(new DxfEntity[] { third });

            Assert.Equal(
                new[] { third.Handle, third.Handle },
                dimension.DimAssoc.PointReferences.Select(r => r.ObjectHandle)
            );
            Assert.Empty(first.GetPersistentReactorIds());
        }

        [Fact]
        public void AHatchErasedBeforeItsBoundary_AndBroughtBackAlone_FollowsNothing()
        {
            var db = new DxfDatabase("AC1032");
            DxfHatch hatch = Hatch(db, out DxfCircle outer, out DxfCircle island);

            hatch.Erase();
            outer.Erase();
            Saved(db);
            db.UneraseObjects(new DxfEntity[] { hatch });

            Assert.False(hatch.Associative);
            Assert.Empty(island.GetPersistentReactorIds());

            db.UneraseObjects(new DxfEntity[] { outer });

            Assert.True(hatch.Associative);
            Assert.Equal(new[] { hatch.Handle }, outer.GetPersistentReactorIds());
        }

        [Fact]
        public void ADwg_HasNoAssociationOfNoPoint_WhereOnlyALastPointIsThere()
        {
            DxfDatabase db = Drawing("AC1032", out DxfLine line, out DxfLine other);
            DxfRotatedDimension dimension = Dimension(db, line, line);
            dimension.SetDimAssoc(
                new[]
                {
                    new DxfOsnapPointRef(
                        1,
                        DxfOsnapType.Perpendicular,
                        other.Handle,
                        0,
                        0.5,
                        new GeoPoint3(50, 50, 0),
                        null
                    ).WithLastPoint(new GeoPoint3(50, 0, 0)),
                }
            );
            var stream = new MemoryStream();
            db.Save(stream);
            // The object of the point is in no record of the file: no erasure saw to it.
            string text = System
                .Text.Encoding.UTF8.GetString(stream.ToArray())
                .Replace("331\r\n" + other.Handle + "\r\n", "331\r\nFFFF\r\n")
                .Replace("331\n" + other.Handle + "\n", "331\nFFFF\n");
            DxfDatabase broken = DxfDatabase.Parse(text);
            Assert.Equal(
                "FFFF",
                broken.ModelSpace.OfType<DxfRotatedDimension>().Single().DimAssoc.PointReferences[0].ObjectHandle
            );

            byte[] dwg = DwgWriter.ToDwg(broken, "AC1032", out IDictionary<string, int> leftOut);

            Assert.Equal(1, leftOut["DIMASSOC"]);
            DxfDatabase back = DwgReader.Open(new MemoryStream(dwg));
            Assert.Null(back.ModelSpace.OfType<DxfRotatedDimension>().Single().DimAssoc);
        }

        // 0.2 s here, and 3 s where each vertex asked whether a constraint is on the polyline.
        [Fact]
        public void TakingVerticesOutOfALongPolyline_DoesNotReadItsRecordAtEach()
        {
            var db = new DxfDatabase("AC1032");
            var polyline = new DxfPolyline();

            for (int i = 0; i < 10000; i++)
            {
                polyline.AddVertexAt(i, new GeoPoint2(i, i % 2), 0, 0, 0);
            }

            db.ModelSpace.AppendEntity(polyline);
            var watch = System.Diagnostics.Stopwatch.StartNew();

            for (int i = 9999; i >= 1000; i--)
            {
                polyline.RemoveVertexAt(i);
            }

            Assert.InRange(watch.Elapsed.TotalSeconds, 0.0, 1.5);
        }

        // ---- the identifiers of vertices older than R2010 ----

        private static DxfPolyline Identified(out DxfDatabase db)
        {
            db = new DxfDatabase("AC1015");
            var polyline = new DxfPolyline();

            for (int i = 0; i < 4; i++)
            {
                polyline.AddVertexAt(i, new GeoPoint2(i * 10, i % 2), 0, 0, 0);
            }

            db.ModelSpace.AppendEntity(polyline);
            polyline.CreateExtensionDictionary();
            var record = new DxfXrecord();
            polyline.ExtensionDictionary.SetAt("ACAD_XREC_ROUNDTRIP", record);
            record.SetKept(
                new[]
                {
                    new DxfTypedValue(102, "VERTEXIDENTIFIER"),
                    new DxfTypedValue(310, "0500000001000000020000000300000004000000"),
                }
            );
            return polyline;
        }

        [Fact]
        public void TheIdentifiersOfAnOlderPolyline_MoveWithItsVertices()
        {
            DxfPolyline polyline = Identified(out DxfDatabase db);
            Assert.Equal(new[] { 1, 2, 3, 4 }, polyline.VertexIds());

            polyline.RemoveVertexAt(1);
            Assert.Equal(new[] { 1, 3, 4 }, polyline.VertexIds());

            polyline.AddVertexAt(1, new GeoPoint2(5, 5), 0, 0, 0);
            Assert.Equal(new[] { 1, 0, 3, 4 }, polyline.VertexIds());

            polyline.ReverseCurve();
            Assert.Equal(new[] { 4, 3, 0, 1 }, polyline.VertexIds());

            DxfDatabase back = Reopened(db, true, "AC1015");
            Assert.Equal(new[] { 4, 3, 0, 1 }, back.ModelSpace.OfType<DxfPolyline>().Single().VertexIds());
        }
    }
}
