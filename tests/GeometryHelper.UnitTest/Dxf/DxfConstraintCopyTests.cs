using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using GeometryHelper.UnitTest.Dwg;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The 2D constraints of what is copied come with the copies, cut to what was copied, as AutoCAD 2021 does at INSERT,
    /// WBLOCKCLONEOBJECTS, XBIND and COPY (measured in accoreconsole). The drawing is as AutoCAD writes one: two lines, the
    /// first horizontal, the second parallel to it, a length d1 of the first and a length d2 = d1/2 of the second.
    /// </summary>
    public class DxfConstraintCopyTests
    {
        // The group of AutoCAD 2018's drawing of the two lines, from its plane on; a name in braces is a record's handle.
        private const string Group =
            "90=2 70=0 10=0 20=0 30=0 10=1 20=0 30=0 10=0 20=1 30=0 360=0 "
            + "90=6 360={g1} 360={v1} 360={g2} 360={m1} 360={v2} 360={m2} 90=67 90=0 90=0 290=0 "
            + "90=15 1=AcConstrainedBoundedLine 90=1 1=AcConstrainedImplicitPoint 90=2 1=AcPointCurveConstraint 90=3 "
            + "1=AcConstrainedImplicitPoint 90=4 1=AcPointCurveConstraint 90=5 1=AcConstrainedDatumLine 90=6 "
            + "1=AcHorizontalConstraint 90=8 1=AcConstrainedBoundedLine 90=9 1=AcConstrainedImplicitPoint 90=10 "
            + "1=AcPointCurveConstraint 90=11 1=AcConstrainedImplicitPoint 90=12 1=AcPointCurveConstraint 90=13 "
            + "1=AcParallelConstraint 90=14 1=AcDistanceConstraint 90=15 1=AcDistanceConstraint 90=16 "
            + "90=1 90=4 90=3 90=5 90=8 90=14 70=1 330={g1} 90=0 10=0 20=100 30=0 10=1 20=0 30=0 290=0 10=0 20=100 30=0 "
            + "11=50 21=100 31=0 "
            + "90=2 90=3 90=3 90=15 90=16 70=1 330=0 90=0 280=0 90=-1 90=1 "
            + "90=3 90=2 90=2 90=1 70=0 90=0 290=1 290=1 "
            + "90=4 90=2 90=5 90=15 70=1 330=0 90=0 280=1 90=-1 90=1 "
            + "90=5 90=2 90=4 90=1 70=0 90=0 290=1 290=1 "
            + "90=6 90=0 70=0 330=0 90=0 10=0 20=0 30=0 10=1 20=0 30=0 "
            + "90=8 90=1 90=1 70=0 90=0 290=0 290=1 90=6 "
            + "90=9 90=3 90=11 90=13 90=14 70=1 330={g2} 90=0 10=0 20=125 30=0 10=1 20=0 30=0 290=0 10=0 20=125 30=0 "
            + "11=50 21=125 31=0 "
            + "90=10 90=2 90=11 90=16 70=1 330=0 90=0 280=0 90=-1 90=9 "
            + "90=11 90=2 90=10 90=9 70=0 90=0 290=1 290=1 "
            + "90=12 90=1 90=13 70=1 330=0 90=0 280=1 90=-1 90=9 "
            + "90=13 90=2 90=12 90=9 70=0 90=0 290=1 290=1 "
            + "90=14 90=2 90=1 90=9 70=0 90=0 290=0 290=1 "
            + "90=15 90=2 90=2 90=4 70=0 90=0 290=0 290=1 340={v1} 340={m1} 280=1 10=-1 20=0 30=0 "
            + "90=16 90=2 90=2 90=10 70=0 90=0 290=0 290=1 340={v2} 340={m2} 280=1 10=0 20=-1 30=0";

        private sealed class Fixture
        {
            internal DxfDatabase Db;
            internal DxfLine First;
            internal DxfLine Second;
            internal DxfDimension Length;
            internal DxfDimension Half;
        }

        private static IEnumerable<KeyValuePair<int, string>> Groups(string text, Dictionary<string, string> names)
        {
            foreach (string pair in text.Split(' '))
            {
                int equals = pair.IndexOf('=');
                string value = pair.Substring(equals + 1);

                if (value.Length > 2 && value[0] == '{')
                {
                    value = names[value.Substring(1, value.Length - 2)];
                }

                yield return new KeyValuePair<int, string>(int.Parse(pair.Substring(0, equals)), value);
            }
        }

        private static string HandleOf(DxfItem item) => DxfDBObject.OfObject(item).Handle;

        private static DxfItem Record(DxfDatabase db, string type, string owner) =>
            db.File.AddObject(type, owner, b => { });

        private static void Body(DxfDatabase db, DxfItem item, IEnumerable<KeyValuePair<int, string>> groups)
        {
            var all = db
                .File.TailOf(item, 0)
                .TakeWhile(g => g.TypeCode != 100)
                .Select(g => new KeyValuePair<int, string>(g.TypeCode, g.Value))
                .ToList();
            all.AddRange(groups);
            db.File.ReplaceTail(item, 0, all);
        }

        private static DxfDimension Measure(DxfDatabase db, double y, string text)
        {
            var block = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(block);
            var dimension = new DxfRotatedDimension(
                0.0,
                new GeoPoint3(0, y, 0),
                new GeoPoint3(50, y, 0),
                new GeoPoint3(50, y + 10, 0),
                text,
                null
            )
            {
                DimBlock = block,
            };
            db.ModelSpace.AppendEntity(dimension);
            return dimension;
        }

        private static Fixture Drawing(string version = "AC1032")
        {
            var f = new Fixture { Db = new DxfDatabase(version) };
            DxfDatabase db = f.Db;
            f.First = new DxfLine(new GeoPoint3(0, 100, 0), new GeoPoint3(50, 100, 0));
            f.Second = new DxfLine(new GeoPoint3(0, 125, 0), new GeoPoint3(50, 125, 0));
            db.ModelSpace.AppendEntity(f.First);
            db.ModelSpace.AppendEntity(f.Second);
            f.Length = Measure(db, 100, "d1=50.0000");
            f.Half = Measure(db, 125, "d2=d1/2");

            foreach (
                (string type, string of) in new[]
                {
                    ("ACDBASSOCNETWORK", "AcDbAssocNetwork"),
                    ("ACDBASSOC2DCONSTRAINTGROUP", "AcDbAssoc2dConstraintGroup"),
                    ("ACDBASSOCVARIABLE", "AcDbAssocVariable"),
                    ("ACDBASSOCGEOMDEPENDENCY", "AcDbAssocGeomDependency"),
                    ("ACDBASSOCVALUEDEPENDENCY", "AcDbAssocValueDependency"),
                    ("ACDBASSOCDEPENDENCY", "AcDbAssocDependency"),
                    ("ASSOCDIMDEPENDENCYBODY", "AcDbAssocDimDependencyBody"),
                }
            )
            {
                db.File.AddClass(type, of, 1025);
            }

            db.ModelSpace.CreateExtensionDictionary();
            DxfItem held = db.ModelSpace.ExtensionDictionary.Add("ACAD_ASSOCNETWORK", "DICTIONARY", b =>
            {
                b.Group(100, "AcDbDictionary");
                b.Group(281, "1");
            });
            DxfItem network = ((DxfDBDictionary)DxfDBObject.OfObject(held)).Add(
                "ACAD_ASSOCNETWORK",
                "ACDBASSOCNETWORK",
                b => b.Group(100, "AcDbAssocAction")
            );
            DxfItem group = Record(db, "ACDBASSOC2DCONSTRAINTGROUP", HandleOf(network));
            DxfItem d1 = Record(db, "ACDBASSOCVARIABLE", HandleOf(network));
            DxfItem d2 = Record(db, "ACDBASSOCVARIABLE", HandleOf(network));

            var names = new Dictionary<string, string> { { "net", HandleOf(network) } };
            var records = new Dictionary<string, DxfItem>();

            foreach (string name in new[] { "g1", "v1", "g2", "m1", "v2", "m2" })
            {
                records[name] = Record(
                    db,
                    name[0] == 'g' ? "ACDBASSOCGEOMDEPENDENCY"
                        : name[0] == 'v' ? "ACDBASSOCVALUEDEPENDENCY"
                        : "ACDBASSOCDEPENDENCY",
                    HandleOf(group)
                );
                names[name] = HandleOf(records[name]);
            }

            records["r"] = Record(db, "ACDBASSOCVALUEDEPENDENCY", HandleOf(d2));
            records["b1"] = Record(db, "ASSOCDIMDEPENDENCYBODY", names["m1"]);
            records["b2"] = Record(db, "ASSOCDIMDEPENDENCYBODY", names["m2"]);

            void Dependency(string name, string status, string on, string tail) =>
                Body(
                    db,
                    records[name],
                    Groups("100=AcDbAssocDependency 90=2 90=0 " + status + " 330=" + on + " 290=0 " + tail, names)
                );

            string geometry = " 100=AcDbAssocGeomDependency 90=0 290=1 1=AcDbAssocSingleEdgePersSubentId 290=0";
            string geom = "290=1 290=1 290=1 290=1 90=-10000";
            string value = "290=1 290=0 290=1 290=1 90=0";
            string dim = "290=0 290=1 290=1 290=1 90=0";
            string Value(string of) => " 100=AcDbAssocValueDependency 90=0 1= 40=" + of;

            Dependency("g1", geom, f.First.Handle, "330=0 330=0 360=0 90=1" + geometry);
            Dependency("g2", geom, f.Second.Handle, "330=0 330=0 360=0 90=2" + geometry);
            Dependency("v1", value, HandleOf(d1), "330=0 330=0 360=0 90=3" + Value("50"));
            Dependency("m1", dim, f.Length.Handle, "330=0 330=0 360=" + HandleOf(records["b1"]) + " 90=4");
            Dependency("v2", value, HandleOf(d2), "330=0 330=0 360=0 90=5" + Value("25"));
            Dependency("m2", dim, f.Half.Handle, "330=0 330=0 360=" + HandleOf(records["b2"]) + " 90=6");
            Dependency("r", value, HandleOf(d1), "330=0 330=0 360=0 90=1" + Value("50"));

            foreach ((string body, string text) in new[] { ("b1", "d1=50.0000"), ("b2", "d2=d1/2") })
            {
                Body(
                    db,
                    records[body],
                    Groups(
                        "100=AcDbAssocDependencyBody 90=1 100=AcDbImpAssocDimDependencyBodyBase 90=1 1="
                            + text
                            + " 100=AcDbAssocDimDependencyBody 90=1",
                        names
                    )
                );
            }

            string Variable(int index, string name, string expression, string number, string reads) =>
                "100=AcDbAssocAction 90=2 90=0 330={net} 360=0 90="
                + index
                + " 90=0 90=0 90=0 90=0 90=0 90=0 100=AcDbAssocVariable 90=2 1="
                + name
                + " 1="
                + expression
                + " 1=AcDbCalc:1.0 1= 40="
                + number
                + " 290=0 290=0 "
                + reads;

            Body(db, d1, Groups(Variable(2, "d1", "50", "50", "90=0"), names));
            Body(
                db,
                d2,
                Groups(Variable(3, "d2", "d1/2", "25", "90=1 360=" + HandleOf(records["r"]) + " 90=0"), names)
            );
            Body(
                db,
                group,
                Groups(
                    "100=AcDbAssocAction 90=2 90=0 330={net} 360=0 90=1 90=6 90=0 90=0 90=0 90=0 90=0 " + Group,
                    names
                )
            );
            Body(
                db,
                network,
                Groups(
                    "100=AcDbAssocAction 90=2 90=0 330=0 360=0 90=1 90=0 90=0 90=0 90=0 90=0 90=0 "
                        + "100=AcDbAssocNetwork 90=0 90=3 90=3 360="
                        + HandleOf(group)
                        + " 360="
                        + HandleOf(d1)
                        + " 360="
                        + HandleOf(d2)
                        + " 90=0",
                    names
                )
            );

            db.File.SetReactor(f.First.Item, names["g1"], true);
            db.File.SetReactor(f.Second.Item, names["g2"], true);
            db.File.SetReactor(f.Length.Item, names["m1"], true);
            db.File.SetReactor(f.Half.Item, names["m2"], true);
            db.File.SetReactor(d1, names["v1"], true);
            db.File.SetReactor(d1, HandleOf(records["r"]), true);
            db.File.SetReactor(d2, names["v2"], true);
            return f;
        }

        // What a drawing holds of constraints, read through the network of a block.
        private sealed class Held
        {
            internal List<List<string>> Geometry = new List<List<string>>();
            internal List<int> Nodes = new List<int>();
            internal List<GeoPoint3> Origins = new List<GeoPoint3>();
            internal List<string> Variables = new List<string>();
        }

        private static Held Read(DxfDatabase db, DxfBlockTableRecord block)
        {
            var held = new Held();
            var dictionary = block.ExtensionDictionary?.GetAt("ACAD_ASSOCNETWORK") as DxfDBDictionary;

            DxfDBObject network =
                dictionary != null && dictionary.Contains("ACAD_ASSOCNETWORK")
                    ? dictionary.GetAt("ACAD_ASSOCNETWORK")
                    : null;

            if (network == null)
            {
                return held;
            }

            List<DxfTypedValue> list = db.File.TailOf(network.Item, 0);
            int start = list.FindIndex(g => g.TypeCode == 100 && g.Value.Trim() == "AcDbAssocNetwork");

            foreach (DxfTypedValue listed in list.Skip(start).Where(g => g.TypeCode == 360))
            {
                DxfItem action = db.File.ObjectItem(listed.Value.Trim());
                Assert.NotNull(action);
                List<DxfTypedValue> tail = db.File.TailOf(action, 0);

                if (action.Type == "ACDBASSOCVARIABLE")
                {
                    int at = tail.FindIndex(g => g.TypeCode == 100 && g.Value.Trim() == "AcDbAssocVariable");
                    var texts = tail.Skip(at).Where(g => g.TypeCode == 1).Select(g => g.Value).ToList();
                    held.Variables.Add(texts[0] + ":" + texts[1]);
                    continue;
                }

                var on = new List<string>();

                foreach (DxfTypedValue owned in tail.Where(g => g.TypeCode == 360 && g.Value.Trim() != "0"))
                {
                    DxfItem dependency = db.File.ObjectItem(owned.Value.Trim());
                    Assert.NotNull(dependency);

                    if (dependency.Type == "ACDBASSOCGEOMDEPENDENCY")
                    {
                        List<DxfTypedValue> of = db.File.TailOf(dependency, 0);
                        int past = of.FindIndex(g => g.TypeCode == 100);
                        on.Add(of.Skip(past).First(g => g.TypeCode == 330).Value.Trim());
                    }
                }

                held.Geometry.Add(on);
                held.Nodes.Add(tail.Count(g => g.TypeCode == 1 && g.Value.StartsWith("Ac", StringComparison.Ordinal)));
                int origin = tail.FindIndex(g => g.TypeCode == 10);
                held.Origins.Add(
                    new GeoPoint3(
                        double.Parse(tail[origin].Value, System.Globalization.CultureInfo.InvariantCulture),
                        double.Parse(tail[origin + 1].Value, System.Globalization.CultureInfo.InvariantCulture),
                        double.Parse(tail[origin + 2].Value, System.Globalization.CultureInfo.InvariantCulture)
                    )
                );
            }

            held.Variables.Sort(StringComparer.Ordinal);
            return held;
        }

        private static DxfDatabase Reopened(DxfDatabase db, bool dwg, string version)
        {
            if (dwg)
            {
                byte[] bytes = DwgWriter.ToDwg(db, version, out IDictionary<string, int> left);
                Assert.True(left.Count == 0, string.Join(",", left.Select(p => p.Key + " " + p.Value)));
                return DwgReader.Open(new MemoryStream(bytes));
            }

            var stream = new MemoryStream();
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

        private static List<string> Lines(DxfDatabase db) =>
            db.ModelSpace.ToList().OfType<DxfLine>().Select(l => l.Handle).ToList();

        private static List<string> Texts(DxfDatabase db) =>
            db.ModelSpace.ToList().OfType<DxfDimension>().Select(d => d.DimensionText).ToList();

        [Theory]
        [MemberData(nameof(Saves))]
        public void CopyingAllIntoANewDrawing_CarriesTheConstraints(string version, bool dwg)
        {
            Fixture f = Drawing();
            var to = new DxfDatabase("AC1032");

            f.Db.WblockCloneObjects(f.Db.ModelSpace.ToList(), to.ModelSpace);
            DxfDatabase read = Reopened(to, dwg, version);
            Held held = Read(read, read.ModelSpace);

            Assert.Equal(new[] { 15 }, held.Nodes);
            Assert.Equal(Lines(read), Assert.Single(held.Geometry));
            Assert.Equal(new[] { "d1:50", "d2:d1/2" }, held.Variables);
            Assert.Equal(new[] { "d1=50.0000", "d2=d1/2" }, Texts(read));
        }

        [Fact]
        public void CopyingOneLine_CutsTheGroupToIt_AndBringsItsDimension()
        {
            Fixture f = Drawing();
            var to = new DxfDatabase("AC1032");

            IReadOnlyList<DxfEntity> made = f.Db.WblockCloneObjects(new DxfEntity[] { f.First }, to.ModelSpace);
            Held held = Read(to, to.ModelSpace);

            Assert.Single(made);
            Assert.Equal(new[] { 8 }, held.Nodes);
            Assert.Equal(Lines(to), Assert.Single(held.Geometry));
            Assert.Equal(new[] { "d1:50" }, held.Variables);
            Assert.Equal(new[] { "d1=50.0000" }, Texts(to));
        }

        [Fact]
        public void CopyingWhatNothingHoldsByItself_CarriesNoConstraint()
        {
            Fixture f = Drawing();
            var to = new DxfDatabase("AC1032");

            f.Db.WblockCloneObjects(new DxfEntity[] { f.Second }, to.ModelSpace);

            Assert.Empty(Read(to, to.ModelSpace).Geometry);
            Assert.Empty(Texts(to));
        }

        [Fact]
        public void CopyingAConstraintDimensionWithoutItsLine_CopiesNothing()
        {
            Fixture f = Drawing();
            var to = new DxfDatabase("AC1032");

            f.Db.WblockCloneObjects(new DxfEntity[] { f.Length }, to.ModelSpace);

            Assert.Empty(to.ModelSpace.ToList());
        }

        [Theory]
        [MemberData(nameof(Saves))]
        public void CopyingWithinTheDrawing_ExtendsTheGroupAndNamesTheNewLengths(string version, bool dwg)
        {
            Fixture f = Drawing();

            f.Db.WblockCloneObjects(f.Db.ModelSpace.ToList(), f.Db.ModelSpace);
            DxfDatabase read = Reopened(f.Db, dwg, version);
            Held held = Read(read, read.ModelSpace);

            Assert.Equal(new[] { 30 }, held.Nodes);
            Assert.Equal(Lines(read), Assert.Single(held.Geometry).OrderBy(h => Lines(read).IndexOf(h)));
            Assert.Equal(new[] { "d1:50", "d2:d1/2", "d3:50", "d4:d3/2" }, held.Variables);
            Assert.Equal(new[] { "d1=50.0000", "d2=d1/2", "d3=50.0000", "d4=d3/2" }, Texts(read));
        }

        [Theory]
        [MemberData(nameof(Saves))]
        public void InsertingMoved_MovesThePlaneOfTheConstraints(string version, bool dwg)
        {
            Fixture f = Drawing();
            var to = new DxfDatabase("AC1032");

            to.Insert(GeoTransform3.Translation(new GeoVector3(1000, 20, 0)), f.Db, true);
            DxfDatabase read = Reopened(to, dwg, version);
            Held held = Read(read, read.ModelSpace);

            Assert.Equal(new[] { 15 }, held.Nodes);
            Assert.True(Assert.Single(held.Origins).IsEqualTo(new GeoPoint3(1000, 20, 0), new Tolerance(1e-9, 1e-9)));
            Assert.Equal(new[] { "d1=50.0000", "d2=d1/2" }, Texts(read));
        }

        [Fact]
        public void InsertingScaled_LeavesTheDimensionalConstraintsAndKeepsTheVariables()
        {
            Fixture f = Drawing();
            var to = new DxfDatabase("AC1032");

            to.Insert(GeoTransform3.Scaling(2), f.Db, true);
            Held held = Read(to, to.ModelSpace);

            Assert.Equal(new[] { 13 }, held.Nodes);
            Assert.Empty(Texts(to));
            Assert.Equal(new[] { "d1:50", "d2:d1/2" }, held.Variables);
        }

        [Fact]
        public void CopyingIntoADrawingWithSurfaces_JoinsTheirNetworkInTheDwg()
        {
            Fixture f = Drawing();
            DxfDatabase to = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg("assocsurface_AC1032")));
            List<ulong> surfaces = to
                .File.RawObjects.Single(o => o.Name == "ACDBASSOCNETWORK" && o.Entry == "ACAD_ASSOCNETWORK")
                .Actions.Select(a => a.Value)
                .ToList();

            f.Db.WblockCloneObjects(f.Db.ModelSpace.ToList(), to.ModelSpace);
            byte[] dwg = DwgWriter.ToDwg(to, "AC1032", out IDictionary<string, int> leftOut);
            DxfDatabase back = DwgReader.Open(new MemoryStream(dwg));

            Assert.Empty(leftOut);
            DwgRawObject network = Assert.Single(back.File.RawObjects, o =>
                o.Name == "ACDBASSOCNETWORK" && o.Entry == "ACAD_ASSOCNETWORK"
            );
            // The actions of the surfaces, then the group and its two variables.
            Assert.Equal(surfaces.Count + 3, network.Actions.Count);
            Assert.Equal(surfaces, network.Actions.Take(surfaces.Count).Select(a => a.Value));
            // A network kept unread keeps what it lists unread too, as one AutoCAD wrote with both does.
            Assert.Equal(
                new[] { "ACDBASSOC2DCONSTRAINTGROUP", "ACDBASSOCVARIABLE", "ACDBASSOCVARIABLE" },
                network
                    .Actions.Skip(surfaces.Count)
                    .Select(a => back.File.RawObjects.Single(o => o.Handle == a.Value).Name)
            );
            Assert.True(network.LastIndex >= surfaces.Count + 3);
        }

        [Fact]
        public void InsertingAsABlock_CarriesTheConstraintsIntoIt()
        {
            Fixture f = Drawing();
            var to = new DxfDatabase("AC1032");

            DxfBlockTableRecord block = to.Insert("PART", f.Db, true);

            Assert.Equal(new[] { 15 }, Read(to, block).Nodes);
            Assert.Empty(Read(to, to.ModelSpace).Geometry);
        }
    }
}
