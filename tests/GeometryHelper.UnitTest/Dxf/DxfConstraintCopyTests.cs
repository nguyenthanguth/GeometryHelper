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

        // A radius dimension in the place of the first length, drawn by a block of its own.
        private static DxfDimension Round(DxfDatabase db, string text)
        {
            var block = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(block);
            var dimension = new DxfRadialDimension(new GeoPoint3(0, 100, 0), new GeoPoint3(50, 100, 0), 10, text, null)
            {
                DimBlock = block,
            };
            db.ModelSpace.AppendEntity(dimension);
            return dimension;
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

        private static Fixture Drawing(string version = "AC1032", bool radial = false)
        {
            var f = new Fixture { Db = new DxfDatabase(version) };
            DxfDatabase db = f.Db;
            f.First = new DxfLine(new GeoPoint3(0, 100, 0), new GeoPoint3(50, 100, 0));
            f.Second = new DxfLine(new GeoPoint3(0, 125, 0), new GeoPoint3(50, 125, 0));
            db.ModelSpace.AppendEntity(f.First);
            db.ModelSpace.AppendEntity(f.Second);
            f.Length = radial ? Round(db, "rad1=50.0000") : Measure(db, 100, "d1=50.0000");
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

        // The constraint group an entity is tied to.
        private static DxfItem GroupOf(DxfDatabase db, DxfEntity entity) =>
            db.File.ObjectItem(db.File.OwnerOf(db.File.ObjectItem(entity.GetPersistentReactorIds().Last())));

        private static List<string> Lines(DxfDatabase db) =>
            db.ModelSpace.ToList().OfType<DxfLine>().Select(l => l.Handle).ToList();

        // The drawing with d1 worked from d2, of the value given, instead of d2 from d1.
        private static Fixture Reading(string expression, string value)
        {
            Fixture f = Drawing();
            DxfFile file = f.Db.File;
            var network = (DxfDBDictionary)f.Db.ModelSpace.ExtensionDictionary.GetAt("ACAD_ASSOCNETWORK");
            List<DxfItem> variables = file.TailOf(network.GetAt("ACAD_ASSOCNETWORK").Item, 0)
                .Where(g => g.TypeCode == 360 && g.Value.Trim() != "0")
                .Select(g => file.ObjectItem(g.Value.Trim()))
                .Where(o => o.Type == "ACDBASSOCVARIABLE")
                .ToList();
            List<List<KeyValuePair<int, string>>> tails = variables
                .Select(v => file.TailOf(v, 0).Select(g => new KeyValuePair<int, string>(g.TypeCode, g.Value)).ToList())
                .ToList();
            int reads = tails[1].FindLastIndex(g => g.Key == 360);
            string dependency = tails[1][reads].Value;
            tails[0].RemoveAt(tails[0].Count - 1);
            tails[0].AddRange(tails[1].Skip(reads - 1));
            tails[1].RemoveRange(reads - 1, 2);

            void Set(int of, string text, string number)
            {
                int at = tails[of].FindIndex(g => g.Key == 1) + 1;
                tails[of][at] = new KeyValuePair<int, string>(1, text);
                at = tails[of].FindIndex(at, g => g.Key == 40);
                tails[of][at] = new KeyValuePair<int, string>(40, number);
            }

            Set(0, expression, "50");
            Set(1, value, value);
            file.ReplaceTail(variables[0], 0, tails[0]);
            file.ReplaceTail(variables[1], 0, tails[1]);
            DxfItem read = file.ObjectItem(dependency.Trim());
            Body(
                f.Db,
                read,
                file.TailOf(read, 0)
                    .SkipWhile(g => g.TypeCode != 100)
                    .Select(g => new KeyValuePair<int, string>(
                        g.TypeCode,
                        DxfDatabase.SameHandle(g.Value, HandleOf(variables[0])) ? HandleOf(variables[1]) : g.Value
                    ))
                    .ToList()
            );
            f.Length.DimensionText = "d1=" + expression;
            f.Half.DimensionText = "d2=" + value;
            return f;
        }

        private static List<string> Texts(DxfDatabase db) =>
            db.ModelSpace.ToList().OfType<DxfDimension>().Select(d => d.DimensionText).ToList();

        [Theory]
        [MemberData(nameof(Saves))]
        public void CopyingAllIntoANewDrawing_CarriesTheConstraints(string version, bool dwg)
        {
            Fixture f = Drawing();
            var to = new DxfDatabase("AC1032");

            f.Db.CloneWithConstraints(f.Db.ModelSpace.ToList(), to.ModelSpace, null, out _);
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

            IReadOnlyList<DxfEntity> made = f.Db.CloneWithConstraints(
                new DxfEntity[] { f.First },
                to.ModelSpace,
                null,
                out _
            );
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

            f.Db.CloneWithConstraints(new DxfEntity[] { f.Second }, to.ModelSpace, null, out _);

            Assert.Empty(Read(to, to.ModelSpace).Geometry);
            Assert.Empty(Texts(to));
        }

        [Fact]
        public void CopyingAConstraintDimensionWithoutItsLine_CopiesNothing()
        {
            Fixture f = Drawing();
            var to = new DxfDatabase("AC1032");

            f.Db.CloneWithConstraints(new DxfEntity[] { f.Length }, to.ModelSpace, null, out _);

            Assert.Empty(to.ModelSpace.ToList());
        }

        [Theory]
        [MemberData(nameof(Saves))]
        public void CopyingWithinTheDrawing_ExtendsTheGroupAndNamesTheNewLengths(string version, bool dwg)
        {
            Fixture f = Drawing();

            f.Db.CloneWithConstraints(f.Db.ModelSpace.ToList(), f.Db.ModelSpace, null, out _);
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

            f.Db.CloneWithConstraints(f.Db.ModelSpace.ToList(), to.ModelSpace, null, out _);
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
        public void CopyingByWblockCloneObjects_LeavesTheConstraints_AndAddsNothingUntold()
        {
            Fixture f = Drawing();
            var to = new DxfDatabase("AC1032");

            f.Db.WblockCloneObjects(new DxfEntity[] { f.First, f.Second }, to.ModelSpace);
            IReadOnlyList<DxfEntity> dimension = f.Db.WblockCloneObjects(new DxfEntity[] { f.Length }, to.ModelSpace);
            f.Db.WblockCloneObjects(new DxfEntity[] { f.First }, f.Db.ModelSpace);

            Assert.Equal(new[] { "LINE", "LINE", "DIMENSION" }, to.ModelSpace.Select(e => e.DxfName));
            Assert.NotNull(Assert.Single(dimension).Handle);
            Assert.Empty(Read(to, to.ModelSpace).Geometry);
            Assert.Equal(new[] { 15 }, Read(f.Db, f.Db.ModelSpace).Nodes);
            Assert.Equal(2, Texts(f.Db).Count);
        }

        [Fact]
        public void CopyingAnInsertByWblockCloneObjects_BringsTheConstraintsInItsBlock()
        {
            Fixture f = Drawing();
            var parts = new DxfDatabase("AC1032");
            var insert = new DxfBlockReference(new GeoPoint3(7, 0, 0), parts.Insert("PART", f.Db, true));
            parts.ModelSpace.AppendEntity(insert);
            var to = new DxfDatabase("AC1032");

            parts.WblockCloneObjects(new DxfEntity[] { insert }, to.ModelSpace);

            Assert.Equal(new[] { 15 }, Read(to, to.BlockTable["PART"]).Nodes);
        }

        [Fact]
        public void CopyingToBeMoved_TellsWhatItBrought_AndPutsTheGroupWhereTheCopiesGo()
        {
            Fixture f = Drawing();
            // DIMZIN 0: the block takes its values anew by the units of the drawing, 50.0000 as the dimension shows it.
            var to = new DxfDatabase("AC1032") { Dimzin = 0 };
            DxfBlockTableRecord block = to.Insert("PART", f.Db, true);
            GeoTransform3 move = GeoTransform3.Translation(new GeoVector3(900, 400, 0));

            IReadOnlyList<DxfEntity> made = to.CloneWithConstraints(
                block.OfType<DxfLine>().ToList(),
                to.ModelSpace,
                move,
                out IReadOnlyList<DxfEntity> brought
            );

            Assert.Equal(2, made.Count);
            Assert.Equal(new[] { "d1=50.0000", "d2=d1/2" }, brought.Cast<DxfDimension>().Select(d => d.DimensionText));
            Assert.Equal(4, to.ModelSpace.Count());
            Assert.True(
                Assert
                    .Single(Read(to, to.ModelSpace).Origins)
                    .IsEqualTo(new GeoPoint3(900, 400, 0), new Tolerance(1e-9, 1e-9))
            );
            // The block copied from stays as it was.
            Assert.True(Assert.Single(Read(to, block).Origins).IsEqualTo(GeoPoint3.Origin, new Tolerance(1e-9, 1e-9)));
        }

        [Fact]
        public void CopyingWithinTheDrawing_NamesADimensionShownByItsNameAlone()
        {
            Fixture f = Drawing();
            f.Length.DimensionText = "d1";

            f.Db.CloneWithConstraints(new DxfEntity[] { f.First }, f.Db.ModelSpace, null, out _);

            Assert.Equal(new[] { "d1", "d2=d1/2", "d3" }, Texts(f.Db));
        }

        [Theory]
        [InlineData("d2*2", "25", "d3=50", "d3:")]
        [InlineData("sqrt(d2)*10+D2/1e2", "25", "d3=sqrt(25)*10+25/1e2", "d3:sqrt(25)*10+25/1e2")]
        [InlineData("sqrt(4)-d2", "-3.5", "d3=sqrt(4)-(-3.5)", "d3:sqrt(4)-(-3.5)")]
        public void CopyingWithoutTheVariableRead_WritesItsValueInItsPlace(
            string expression,
            string value,
            string text,
            string variable
        )
        {
            Fixture f = Reading(expression, value);
            DxfDatabase to = Drawing().Db;

            f.Db.CloneWithConstraints(new DxfEntity[] { f.First }, to.ModelSpace, null, out _);

            Assert.Equal(text, Texts(to).Last());
            Assert.Contains(variable, Read(to, to.ModelSpace).Variables);
        }

        // d2 = d1/2+Wide reads a length that comes and a user variable that does not: the value of Wide stands in its place,
        // and what d2 reads by is the dependency on d1 alone.
        [Theory]
        [MemberData(nameof(Saves))]
        public void CopyingWithoutOneOfTwoVariablesRead_LeavesNoEmptyHandleInItsReads(string version, bool dwg)
        {
            Fixture f = Drawing();
            ReadingAlso(f, "Wide", "7");
            var to = new DxfDatabase("AC1032");

            f.Db.CloneWithConstraints(new DxfEntity[] { f.First, f.Second }, to.ModelSpace, null, out _);
            DxfDatabase read = Reopened(to, dwg, version);

            Assert.Equal(new[] { "d1:50", "d2:d1/2+7" }, Read(read, read.ModelSpace).Variables);
            Assert.Equal(new[] { "d1 <-", "d2 <- d1" }, WhatTheyRead(read));
        }

        // The other of the two goes: what is left to read stood second in the list, after the place (90) of the first.
        [Theory]
        [MemberData(nameof(Saves))]
        public void ErasingTheFirstOfTwoVariablesRead_LeavesTheSecondRead(string version, bool dwg)
        {
            Fixture f = Drawing();
            ReadingAlso(f, "Wide", "7");

            f.Length.Erase();
            DxfDatabase read = Reopened(f.Db, dwg, version);

            Assert.Equal(new[] { "Wide:7", "d2:50/2+Wide" }, Read(read, read.ModelSpace).Variables);
            Assert.Equal(new[] { "d2 <- Wide", "Wide <-" }, WhatTheyRead(read));
            Assert.Equal(new[] { "d2=50/2+Wide" }, Texts(read));
        }

        // A length of another plane has its group to itself: AutoCAD 2021 writes d2=50.0000 where it read a d1 that went.
        [Fact]
        public void ErasingALengthReadOnAnotherPlane_WritesItsValueInTheDimensionThere()
        {
            Fixture f = Drawing();
            DxfDatabase db = f.Db;
            DxfFile file = db.File;
            DxfItem group = GroupOf(db, f.First);
            var network = (DxfDBDictionary)db.ModelSpace.ExtensionDictionary.GetAt("ACAD_ASSOCNETWORK");
            DxfItem list = network.GetAt("ACAD_ASSOCNETWORK").Item;

            // The group taken apart in two: the lines with d2, and the first line with d1.
            DxfItem other = Record(db, "ACDBASSOC2DCONSTRAINTGROUP", HandleOf(list));
            string first = f.First.GetPersistentReactorIds().Last();
            string length = f.Length.GetPersistentReactorIds().Last();

            void Keep(DxfItem of, Func<string, bool> stays, Func<string, bool> goes)
            {
                DxfConstraintGraph graph = DxfConstraintGraph.Read(file.TailOf(group, 0));
                graph.Cut(stays, true, goes);
                Body(db, of, graph.Groups(HandleOf(of)).SkipWhile(g => g.Key != 100));
            }

            Keep(other, d => true, d => DxfDatabase.SameHandle(d, length));
            Keep(group, d => DxfDatabase.SameHandle(d, first), null);

            foreach (string handle in file.TailOf(other, 0).Where(g => g.TypeCode == 360).Select(g => g.Value.Trim()))
            {
                if (file.ObjectItem(handle) is DxfItem dependency && !DxfDatabase.SameHandle(handle, first))
                {
                    var groups = file.TailOf(dependency, 0)
                        .Select(g => new KeyValuePair<int, string>(g.TypeCode, g.Value))
                        .ToList();
                    int owner = groups.FindIndex(g => g.Key == 330 && DxfDatabase.SameHandle(g.Value, HandleOf(group)));
                    groups[owner] = new KeyValuePair<int, string>(330, HandleOf(other));
                    file.ReplaceTail(dependency, 0, groups);
                }
            }

            List<KeyValuePair<int, string>> actions = file.TailOf(list, 0)
                .Select(g => new KeyValuePair<int, string>(g.TypeCode, g.Value))
                .ToList();
            int count = actions.FindIndex(g => g.Key == 100 && g.Value == "AcDbAssocNetwork") + 2;
            actions[count] = new KeyValuePair<int, string>(90, "4");
            actions[count + 1] = new KeyValuePair<int, string>(90, "4");
            actions.Insert(
                actions.FindLastIndex(g => g.Key == 360) + 1,
                new KeyValuePair<int, string>(360, HandleOf(other))
            );
            file.ReplaceTail(list, 0, actions);

            f.Length.Erase();
            DxfDatabase read = Reopened(db, false, "AC1032");

            Assert.Equal(new[] { "d2=25" }, Texts(read));
        }

        // The variables of model space, each with the names of those it reads. What it reads by stands last in its record:
        // the count, then each dependency with its place, as AutoCAD 2021 writes d3 = d1+d2: 90=2 360=1FC 90=0 360=1FD 90=1.
        private static List<string> WhatTheyRead(DxfDatabase db)
        {
            string Name(DxfItem variable) =>
                db
                    .File.TailOf(variable, 0)
                    .SkipWhile(g => g.TypeCode != 100 || g.Value.Trim() != "AcDbAssocVariable")
                    .First(g => g.TypeCode == 1)
                    .Value.Trim();

            var said = new List<string>();

            foreach (DxfItem variable in Variables(db))
            {
                List<DxfTypedValue> tail = db.File.TailOf(variable, 0);
                int at = tail.FindLastIndex(g => g.TypeCode == 290) + 1;
                int count = int.Parse(tail[at].Value.Trim());
                Assert.Equal(at + 1 + 2 * count, tail.Count);
                string of = Name(variable) + " <-";

                for (int i = 0; i < count; i++)
                {
                    Assert.Equal(360, tail[at + 1 + 2 * i].TypeCode);
                    Assert.Equal(i.ToString(), tail[at + 2 + 2 * i].Value.Trim());
                    DxfItem dependency = db.File.ObjectItem(tail[at + 1 + 2 * i].Value.Trim());
                    Assert.NotNull(dependency);
                    string on = db
                        .File.TailOf(dependency, 0)
                        .SkipWhile(g => g.TypeCode != 100)
                        .First(g => g.TypeCode == 330)
                        .Value.Trim();
                    of += " " + Name(db.File.ObjectItem(on));
                }

                said.Add(of);
            }

            return said;
        }

        // The variables of the network of model space, in its order.
        private static List<DxfItem> Variables(DxfDatabase db)
        {
            var network = (DxfDBDictionary)db.ModelSpace.ExtensionDictionary.GetAt("ACAD_ASSOCNETWORK");
            return db
                .File.TailOf(network.GetAt("ACAD_ASSOCNETWORK").Item, 0)
                .Where(g => g.TypeCode == 360 && g.Value.Trim() != "0")
                .Select(g => db.File.ObjectItem(g.Value.Trim()))
                .Where(o => o.Type == "ACDBASSOCVARIABLE")
                .ToList();
        }

        // d2 of the drawing made to read, beside d1, a user variable of the name and value given.
        private static void ReadingAlso(Fixture f, string name, string value)
        {
            DxfDatabase db = f.Db;
            DxfFile file = db.File;
            var network = (DxfDBDictionary)db.ModelSpace.ExtensionDictionary.GetAt("ACAD_ASSOCNETWORK");
            DxfItem list = network.GetAt("ACAD_ASSOCNETWORK").Item;
            DxfItem half = Variables(db)[1];
            DxfItem user = Record(db, "ACDBASSOCVARIABLE", HandleOf(list));
            DxfItem read = Record(db, "ACDBASSOCVALUEDEPENDENCY", HandleOf(half));
            var names = new Dictionary<string, string> { { "net", HandleOf(list) }, { "user", HandleOf(user) } };
            Body(
                db,
                user,
                Groups(
                    "100=AcDbAssocAction 90=2 90=0 330={net} 360=0 90=4 90=0 90=0 90=0 90=0 90=0 90=0 "
                        + "100=AcDbAssocVariable 90=2 1="
                        + name
                        + " 1="
                        + value
                        + " 1=AcDbCalc:1.0 1= 40="
                        + value
                        + " 290=0 290=0 90=0",
                    names
                )
            );
            Body(
                db,
                read,
                Groups(
                    "100=AcDbAssocDependency 90=2 90=0 290=1 290=0 290=1 290=1 90=0 330={user} 290=0 330=0 330=0 "
                        + "360=0 90=2 100=AcDbAssocValueDependency 90=0 1= 40="
                        + value,
                    names
                )
            );
            file.SetReactor(user, HandleOf(read), true);
            List<KeyValuePair<int, string>> tail = file.TailOf(half, 0)
                .Select(g => new KeyValuePair<int, string>(g.TypeCode, g.Value))
                .ToList();
            int last = tail.FindLastIndex(g => g.Key == 360);
            tail[last - 1] = new KeyValuePair<int, string>(90, "2");
            tail.Insert(last + 2, new KeyValuePair<int, string>(360, HandleOf(read)));
            tail.Insert(last + 3, new KeyValuePair<int, string>(90, "1"));
            int text = tail.FindLastIndex(g => g.Key == 1 && g.Value == "d1/2");
            tail[text] = new KeyValuePair<int, string>(1, "d1/2+" + name);
            file.ReplaceTail(half, 0, tail);
            List<KeyValuePair<int, string>> actions = file.TailOf(list, 0)
                .Select(g => new KeyValuePair<int, string>(g.TypeCode, g.Value))
                .ToList();
            int count = actions.FindIndex(g => g.Key == 100 && g.Value == "AcDbAssocNetwork") + 2;
            actions[count] = new KeyValuePair<int, string>(90, "4");
            actions[count + 1] = new KeyValuePair<int, string>(90, "4");
            actions.Insert(
                actions.FindLastIndex(g => g.Key == 360) + 1,
                new KeyValuePair<int, string>(360, HandleOf(user))
            );
            file.ReplaceTail(list, 0, actions);
            f.Half.DimensionText = "d2=d1/2+" + name;
        }

        // d2 = d1/2+Wide, into a block definition as BLOCK makes one: AutoCAD 2021 brings Wide, which the expression reads,
        // and not Unused; the dimensions of the block hold their values alone.
        [Theory]
        [MemberData(nameof(Saves))]
        public void ABlockMadeOfConstrainedEntities_BringsTheUserVariablesItsExpressionsRead(string version, bool dwg)
        {
            Fixture f = Drawing();
            ReadingAlso(f, "Wide", "7");
            Unread(f, "Unused", "3");
            var block = new DxfBlockTableRecord { Name = "B" };
            f.Db.BlockTable.Add(block);

            f.Db.CloneWithConstraints(new DxfEntity[] { f.First, f.Second }, block, null, out _);
            DxfDatabase read = Reopened(f.Db, dwg, version);

            Assert.Equal(new[] { "Wide:7", "d1:50", "d2:d1/2+Wide" }, Read(read, read.BlockTable["B"]).Variables);
            Assert.Equal(new[] { "50", "25" }, TextsOf(read.BlockTable["B"]));
        }

        // d1 = d2*2 of the first line alone: AutoCAD 2021 brings d2 too, though its line stays behind.
        [Theory]
        [MemberData(nameof(Saves))]
        public void ABlockMadeOfConstrainedEntities_BringsALengthItReadsThoughItsLineStays(string version, bool dwg)
        {
            Fixture f = Reading("d2*2", "25");
            var block = new DxfBlockTableRecord { Name = "B" };
            f.Db.BlockTable.Add(block);

            f.Db.CloneWithConstraints(new DxfEntity[] { f.First }, block, null, out _);
            DxfDatabase read = Reopened(f.Db, dwg, version);

            Assert.Equal(new[] { "d1:d2*2", "d2:25" }, Read(read, read.BlockTable["B"]).Variables);
            Assert.Equal(new[] { "50" }, TextsOf(read.BlockTable["B"]));
        }

        [Fact]
        public void ABlockDefinitionOfAnotherDrawing_TakesTheVariablesRead_AndTheirNamesStay()
        {
            Fixture f = Drawing();
            ReadingAlso(f, "Wide", "7");
            var to = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "B" };
            to.BlockTable.Add(block);

            f.Db.CloneWithConstraints(new DxfEntity[] { f.First, f.Second }, block, null, out _);

            Assert.Equal(new[] { "Wide:7", "d1:50", "d2:d1/2+Wide" }, Read(to, block).Variables);
            Assert.Empty(Read(to, to.ModelSpace).Variables);
        }

        // Out of the block, the dimensions show name and expression again; in another drawing Wide is not there to be read.
        [Fact]
        public void CopyingOutOfABlockDefinition_ShowsNameAndExpressionAgain()
        {
            Fixture f = Drawing();
            f.Db.Dimzin = 0;
            ReadingAlso(f, "Wide", "7");
            var block = new DxfBlockTableRecord { Name = "B" };
            f.Db.BlockTable.Add(block);
            f.Db.CloneWithConstraints(new DxfEntity[] { f.First, f.Second }, block, null, out _);
            var to = new DxfDatabase("AC1032") { Dimzin = 0 };

            f.Db.CloneWithConstraints(block.OfType<DxfLine>().ToArray(), to.ModelSpace, null, out _);

            Assert.Equal(new[] { "d1=50.0000", "d2=d1/2+7" }, Texts(to));
        }

        // As AutoCAD 2021's WBLOCK command copies: Wide, which d2 = d1/2+Wide reads, comes into the model space of the new
        // drawing and not Unused, and each dimension shows name and expression.
        [Theory]
        [MemberData(nameof(Saves))]
        public void CopyingWithItsParameters_BringsTheVariablesItsExpressionsRead(string version, bool dwg)
        {
            Fixture f = Drawing();
            ReadingAlso(f, "Wide", "7");
            Unread(f, "Unused", "3");
            var to = new DxfDatabase(version);

            f.Db.CloneWithConstraints(new DxfEntity[] { f.First, f.Second }, to.ModelSpace, null, true, out _);
            DxfDatabase read = Reopened(to, dwg, version);

            Assert.Equal(new[] { "Wide:7", "d1:50", "d2:d1/2+Wide" }, Read(read, read.ModelSpace).Variables);
            Assert.Equal(new[] { "d1=50.0000", "d2=d1/2+Wide" }, Texts(read));
        }

        // d1 = d2*2 of the first line alone: d2 comes though its line stays behind.
        // A drawing whose d2 = d1/2+Wide is brought into one that has a Wide: as AutoCAD 2021 brings it, the variable of the
        // drawing stands for one of its value, and one of another value comes as Wide1, which the length brought reads.
        [Theory]
        [InlineData("7", true)]
        [InlineData("7", false)]
        [InlineData("100", true)]
        [InlineData("100", false)]
        public void BringingAUserVariableOfANameTheDrawingHas_KeepsItsValue(string value, bool insert)
        {
            Fixture f = Drawing();
            ReadingAlso(f, "Wide", value);
            Fixture to = Drawing();
            ReadingAlso(to, "Wide", "100");

            if (insert)
            {
                to.Db.Insert(GeoTransform3.Translation(new GeoVector3(0, 200, 0)), f.Db, true);
            }
            else
            {
                f.Db.CloneWithConstraints(
                    f.Db.ModelSpace.ToList(),
                    to.Db.ModelSpace,
                    null,
                    true,
                    out IReadOnlyList<DxfEntity> _
                );
            }

            string[] variables = Read(to.Db, to.Db.ModelSpace).Variables.ToArray();
            Assert.Contains("Wide:100", variables);

            if (value == "100")
            {
                Assert.Contains("d4:d3/2+Wide", variables);
                Assert.Equal(5, variables.Length);
            }
            else
            {
                Assert.Contains("Wide1:7", variables);
                Assert.Contains("d4:d3/2+Wide1", variables);
                Assert.Equal(6, variables.Length);
            }
        }

        [Fact]
        public void CopyingWithItsParameters_BringsALengthItReadsThoughItsLineStays()
        {
            Fixture f = Reading("d2*2", "25");
            var to = new DxfDatabase("AC1032");

            f.Db.CloneWithConstraints(new DxfEntity[] { f.First }, to.ModelSpace, null, true, out _);

            Assert.Equal(new[] { "d1:d2*2", "d2:25" }, Read(to, to.ModelSpace).Variables);
            Assert.Equal(new[] { "d1=d2*2" }, Texts(to));
        }

        // WBLOCK of a block by name: its entities go into model space, the variables with them, names and expressions shown.
        [Fact]
        public void CopyingTheEntitiesOfABlockWithItsParameters_ShowsNamesAndExpressionsInModelSpace()
        {
            Fixture f = Drawing();
            f.Db.Dimzin = 0;
            ReadingAlso(f, "Wide", "7");
            var block = new DxfBlockTableRecord { Name = "B" };
            f.Db.BlockTable.Add(block);
            f.Db.CloneWithConstraints(new DxfEntity[] { f.First, f.Second }, block, null, out _);
            var to = new DxfDatabase("AC1032") { Dimzin = 0 };

            f.Db.CloneWithConstraints(block.ToList().ToArray(), to.ModelSpace, null, true, out _);

            Assert.Equal(new[] { "Wide:7", "d1:50", "d2:d1/2+Wide" }, Read(to, to.ModelSpace).Variables);
            Assert.Equal(new[] { "d1=50.0000", "d2=d1/2+Wide" }, Texts(to));
        }

        // Without asking for them the values stand in their places, as AutoCAD 2021's .NET WblockCloneObjects writes them.
        [Fact]
        public void CopyingWithoutAskingForParameters_PutsTheValuesInTheirPlaces()
        {
            Fixture f = Drawing();
            ReadingAlso(f, "Wide", "7");
            var to = new DxfDatabase("AC1032");

            f.Db.CloneWithConstraints(new DxfEntity[] { f.First, f.Second }, to.ModelSpace, null, false, out _);

            Assert.Equal(new[] { "d1:50", "d2:d1/2+7" }, Read(to, to.ModelSpace).Variables);
        }

        // A copy within the block reads what the block holds: Wide is not brought a second time, and the text stays.
        [Fact]
        public void ACopyWithinTheBlockMade_ReadsTheVariablesItHolds()
        {
            Fixture f = Drawing();
            ReadingAlso(f, "Wide", "7");
            var block = new DxfBlockTableRecord { Name = "B" };
            f.Db.BlockTable.Add(block);
            f.Db.CloneWithConstraints(new DxfEntity[] { f.First, f.Second }, block, null, out _);

            f.Db.CloneWithConstraints(block.OfType<DxfLine>().ToArray(), block, null, out _);

            Assert.Equal(
                new[] { "Wide:7", "d1:50", "d2:d1/2+Wide", "d3:50", "d4:d3/2+Wide" },
                Read(f.Db, block).Variables
            );
            Assert.Equal(new[] { "50", "25", "50", "25" }, TextsOf(block));
        }

        // A block made after LUPREC was changed: AutoCAD 2021 writes every value anew by the units of the drawing, a plain
        // number too (d1=50.0000 goes in as 50.00 at LUPREC 2 with DIMZIN 0).
        [Fact]
        public void ADimensionPutIntoABlock_WritesItsValueByTheUnitsOfTheDrawing()
        {
            Fixture f = Drawing();
            f.Db.Luprec = 2;
            f.Db.Dimzin = 0;
            var block = new DxfBlockTableRecord { Name = "B" };
            f.Db.BlockTable.Add(block);

            f.Db.CloneWithConstraints(new DxfEntity[] { f.First, f.Second }, block, null, out _);

            Assert.Equal(new[] { "50.00", "25.00" }, TextsOf(block));
        }

        // A definition whose dimensions show names, as the Block Editor writes them, keeps what it shows where it is copied
        // into another definition, of the same drawing or another, as a block brought with its INSERT is.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ABlockDefinitionCopiedToAnother_KeepsTheTextsItHas(bool another)
        {
            Fixture f = Drawing();
            var block = new DxfBlockTableRecord { Name = "B" };
            f.Db.BlockTable.Add(block);
            f.Db.CloneWithConstraints(new DxfEntity[] { f.First, f.Second }, block, null, out _);
            var dimensions = block.OfType<DxfDimension>().ToList();
            dimensions[0].DimensionText = "d1=50.0000";
            dimensions[1].DimensionText = "d2=d1/2";
            DxfDatabase to = another ? new DxfDatabase("AC1032") : f.Db;
            var other = new DxfBlockTableRecord { Name = "C" };
            to.BlockTable.Add(other);

            f.Db.CloneWithConstraints(block.OfType<DxfLine>().ToArray(), other, null, out _);

            Assert.Equal(new[] { "d1=50.0000", "d2=d1/2" }, TextsOf(other));
        }

        // What AutoCAD 2021 draws in the picture of each dimension that goes into a block, and out of it again.
        [Theory]
        [InlineData(false, "d1=50.0000", "50.0000")]
        [InlineData(true, "rad1=50.0000", "R50.0000")]
        public void ADimensionPutIntoABlock_DrawsItsValueAlone(bool radial, string was, string shown)
        {
            Fixture f = Drawing(radial: radial);
            f.Db.Dimzin = 0;
            f.Length.DimBlock.AppendEntity(
                new DxfMText
                {
                    Location = new GeoPoint3(25, 110, 0),
                    Contents = "\\A1;" + was,
                    TextHeight = 2.5,
                }
            );
            var block = new DxfBlockTableRecord { Name = "B" };
            f.Db.BlockTable.Add(block);

            f.Db.CloneWithConstraints(new DxfEntity[] { f.First }, block, null, out _);
            DxfDimension inside = Assert.Single(block.OfType<DxfDimension>());

            Assert.Equal("50.0000", inside.DimensionText);
            Assert.Equal("\\A1;" + shown, Assert.Single(inside.DimBlock.OfType<DxfMText>()).Contents);
            Assert.NotEqual(f.Length.DimBlock.Name, inside.DimBlock.Name);
            Assert.Equal("\\A1;" + was, Assert.Single(f.Length.DimBlock.OfType<DxfMText>()).Contents);
        }

        // A copy within the drawing has a picture of its own though its text is that of the original.
        [Fact]
        public void ADimensionCopiedWithinTheDrawing_HasAPictureOfItsOwn()
        {
            Fixture f = Drawing();
            f.Half.DimBlock.AppendEntity(
                new DxfMText
                {
                    Location = new GeoPoint3(25, 135, 0),
                    Contents = "\\A1;d2=d1/2",
                    TextHeight = 2.5,
                }
            );

            f.Db.CloneWithConstraints(new DxfEntity[] { f.First, f.Second }, f.Db.ModelSpace, null, out _);

            var dimensions = f.Db.ModelSpace.OfType<DxfDimension>().ToList();
            Assert.Equal(4, dimensions.Select(d => d.DimBlock.Name).Distinct().Count());
        }

        private static string[] TextsOf(DxfBlockTableRecord block) =>
            block.OfType<DxfDimension>().Select(d => d.DimensionText).ToArray();

        // A user variable of the name and value given, which nothing reads, listed in the network of model space.
        private static void Unread(Fixture f, string name, string value)
        {
            DxfDatabase db = f.Db;
            var network = (DxfDBDictionary)db.ModelSpace.ExtensionDictionary.GetAt("ACAD_ASSOCNETWORK");
            DxfItem list = network.GetAt("ACAD_ASSOCNETWORK").Item;
            DxfItem user = Record(db, "ACDBASSOCVARIABLE", HandleOf(list));
            Body(
                db,
                user,
                Groups(
                    "100=AcDbAssocAction 90=2 90=0 330={net} 360=0 90=5 90=0 90=0 90=0 90=0 90=0 90=0 "
                        + "100=AcDbAssocVariable 90=2 1="
                        + name
                        + " 1="
                        + value
                        + " 1=AcDbCalc:1.0 1= 40="
                        + value
                        + " 290=0 290=0 90=0",
                    new Dictionary<string, string> { { "net", HandleOf(list) } }
                )
            );
            List<KeyValuePair<int, string>> actions = db
                .File.TailOf(list, 0)
                .Select(g => new KeyValuePair<int, string>(g.TypeCode, g.Value))
                .ToList();
            int count = actions.FindIndex(g => g.Key == 100 && g.Value == "AcDbAssocNetwork") + 2;
            actions[count] = new KeyValuePair<int, string>(90, "5");
            actions[count + 1] = new KeyValuePair<int, string>(90, "5");
            actions.Insert(
                actions.FindLastIndex(g => g.Key == 360) + 1,
                new KeyValuePair<int, string>(360, HandleOf(user))
            );
            db.File.ReplaceTail(list, 0, actions);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ADimensionCopiedUnderANewName_ShowsItInAPictureOfItsOwn(bool within)
        {
            Fixture f = Drawing();
            f.Length.DimBlock.AppendEntity(
                new DxfMText
                {
                    Location = new GeoPoint3(25, 110, 0),
                    Contents = "\\A1;d1=50.0000",
                    TextHeight = 2.5,
                }
            );
            DxfDatabase to = within ? f.Db : Drawing().Db;

            f.Db.CloneWithConstraints(new DxfEntity[] { f.First }, to.ModelSpace, null, out _);

            Assert.Equal("\\A1;d1=50.0000", Assert.Single(f.Length.DimBlock.OfType<DxfMText>()).Contents);
            DxfDimension copy = to.ModelSpace.OfType<DxfDimension>().Last();
            Assert.Equal("d3=50.0000", copy.DimensionText);
            Assert.Equal("\\A1;d3=50.0000", Assert.Single(copy.DimBlock.OfType<DxfMText>()).Contents);
        }

        [Theory]
        [InlineData(2.0, 1.0)]
        [InlineData(1.0, 2.0)]
        public void InsertingScaledAlongOneAxis_LeavesTheConstraintDimensionsOut(double x, double y)
        {
            var to = new DxfDatabase("AC1032");

            to.Insert(GeoTransform3.Scaling(x, y, 1.0), Drawing().Db, true);

            Assert.Empty(Texts(to));
            Assert.Equal(2, to.ModelSpace.Count());
            Assert.Contains("Groups of 2D constraints left out of the copy: 1.", to.CopyWarnings);
        }

        [Fact]
        public void InsertingAGroupThatCannotBeRead_KeepsItsDimensions_AndSaysSo()
        {
            Fixture f = Drawing();
            DxfItem group = GroupOf(f.Db, f.First);
            var groups = f
                .Db.File.TailOf(group, 0)
                .Select(g => new KeyValuePair<int, string>(g.TypeCode, g.Value))
                .ToList();
            groups.RemoveRange(groups.Count - 3, 3);
            groups.RemoveAll(g => g.Key == 1 && g.Value == "AcParallelConstraint");
            f.Db.File.ReplaceTail(group, 0, groups);
            var to = new DxfDatabase("AC1032");

            to.Insert(GeoTransform3.Identity, f.Db, true);

            Assert.Equal(4, to.ModelSpace.Count());
            Assert.Contains("Groups of 2D constraints left out of the copy: 1.", to.CopyWarnings);
        }

        [Fact]
        public void TwoGroupsOfOnePlane_GoIntoTheGroupOfThatPlaneTogether()
        {
            Fixture f = Drawing();
            f.Db.Insert(GeoTransform3.Translation(new GeoVector3(0, 0, 50)), Drawing().Db, true);
            DxfItem second = GroupOf(f.Db, f.Db.ModelSpace.OfType<DxfLine>().Last());
            var groups = f
                .Db.File.TailOf(second, 0)
                .Select(g => new KeyValuePair<int, string>(g.TypeCode, g.Value))
                .ToList();
            int z = groups.FindIndex(g => g.Key == 30);
            Assert.Equal("50", groups[z].Value);
            groups[z] = new KeyValuePair<int, string>(30, "0");
            f.Db.File.ReplaceTail(second, 0, groups);
            DxfDatabase to = Drawing().Db;

            to.Insert(GeoTransform3.Identity, f.Db, true);
            Held held = Read(to, to.ModelSpace);

            Assert.Equal(new[] { 45 }, held.Nodes);
            Assert.Equal(6, Assert.Single(held.Geometry).Count);
        }

        [Fact]
        public void AVariableRenamed_LeavesTheExponentsOfNumbersAlone()
        {
            var renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { { "e1", "e4" } };

            Assert.Equal("2e1+e4*E4_", DxfFile.Renamed("2e1+E1*E4_", renamed));
        }

        [Fact]
        public void CopyingAgainBesideConstraintsKeptUnread_TakesNamesTheyHaveNot_AndADxfSaysWhatItLeavesOut()
        {
            Fixture f = Drawing();
            DxfDatabase to = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg("assocsurface_AC1032")));
            f.Db.CloneWithConstraints(f.Db.ModelSpace.ToList(), to.ModelSpace, null, out _);
            Assert.DoesNotContain(to.Save(new MemoryStream(), "AC1032"), said => said.Contains("2D constraints"));
            to = DwgReader.Open(new MemoryStream(DwgWriter.ToDwg(to, "AC1032", out _)));

            f.Db.CloneWithConstraints(f.Db.ModelSpace.ToList(), to.ModelSpace, null, out _);

            Assert.Equal(new[] { "d3:50", "d4:d3/2" }, Read(to, to.ModelSpace).Variables);
            Assert.Equal(new[] { "d1=50.0000", "d2=d1/2", "d3=50.0000", "d4=d3/2" }, Texts(to));
            Assert.Contains(
                "Groups of 2D constraints of the DWG that are not read are left out of the DXF: 1.",
                to.Save(new MemoryStream(), "AC1032").Single(said => said.Contains("2D constraints"))
            );
        }

        // Erased here, the group is cut as AutoCAD 2021 cuts it at ERASE: a constraint goes with what it ties, a geometry
        // with no constraint left goes too, and so do the variable and the dimension of a length that went.
        [Theory]
        [MemberData(nameof(Saves))]
        public void ErasingOneLine_CutsTheGroupToWhatStays(string version, bool dwg)
        {
            Fixture f = Drawing();

            f.Second.Erase();
            DxfDatabase read = Reopened(f.Db, dwg, version);
            Held held = Read(read, read.ModelSpace);

            Assert.Equal(new[] { 8 }, held.Nodes);
            Assert.Equal(Lines(read), Assert.Single(held.Geometry));
            Assert.Equal(new[] { "d1:50" }, held.Variables);
            Assert.Equal(new[] { "d1=50.0000" }, Texts(read));
        }

        [Theory]
        [MemberData(nameof(Saves))]
        public void ErasingAConstraintDimension_TakesItsLengthAlone_AndWritesItsValueWhereItWasRead(
            string version,
            bool dwg
        )
        {
            Fixture f = Drawing();

            f.Length.Erase();
            DxfDatabase read = Reopened(f.Db, dwg, version);
            Held held = Read(read, read.ModelSpace);

            Assert.Equal(2, Assert.Single(held.Geometry).Count);
            Assert.Equal(new[] { 14 }, held.Nodes);
            Assert.Equal(new[] { "d2:" }, held.Variables);
            Assert.Equal(new[] { "d2=25" }, Texts(read));
        }

        [Fact]
        public void ErasingTheLineTheOthersAreTiedTo_LeavesNoGroupAndNoLength()
        {
            Fixture f = Drawing();

            f.First.Erase();
            DxfDatabase read = Reopened(f.Db, true, "AC1032");

            Assert.Empty(Read(read, read.ModelSpace).Geometry);
            Assert.Empty(Read(read, read.ModelSpace).Variables);
            Assert.Empty(Texts(read));
        }

        // A dynamic block: lines a (level, an aligned length on it) and b parallel to it, line c level alone, and a
        // rectangle of level and upright sides with a width on its first side.
        private static DxfBlockTableRecord Dynamic(DxfDatabase db)
        {
            var block = new DxfBlockTableRecord { Name = "E" };
            db.BlockTable.Add(block);
            var a = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            var b = new DxfLine(new GeoPoint3(0, 30, 0), new GeoPoint3(100, 30, 0));
            var c = new DxfLine(new GeoPoint3(0, 60, 0), new GeoPoint3(80, 60, 0));
            var p = new DxfPolyline { Closed = true };
            p.AddVertexAt(0, new GeoPoint2(200, 0), 0, 0, 0);
            p.AddVertexAt(1, new GeoPoint2(300, 0), 0, 0, 0);
            p.AddVertexAt(2, new GeoPoint2(300, 50), 0, 0, 0);
            p.AddVertexAt(3, new GeoPoint2(200, 50), 0, 0, 0);

            foreach (DxfEntity entity in new DxfEntity[] { a, b, c, p })
            {
                block.AppendEntity(entity);
            }

            void Constrain(DxfGeometricConstraintType type, params DxfConstraintReference[] on) =>
                block.AddGeometricConstraint(type, on);

            Constrain(DxfGeometricConstraintType.Horizontal, DxfConstraintReference.Object(a));
            Constrain(
                DxfGeometricConstraintType.Parallel,
                DxfConstraintReference.Object(a),
                DxfConstraintReference.Object(b)
            );
            Constrain(DxfGeometricConstraintType.Horizontal, DxfConstraintReference.Object(c));

            for (int side = 0; side < 4; side++)
            {
                Constrain(
                    side % 2 == 0 ? DxfGeometricConstraintType.Horizontal : DxfGeometricConstraintType.Vertical,
                    DxfConstraintReference.Segment(p, side)
                );
            }

            block.AddHorizontalConstraintParameter(
                "Width",
                string.Empty,
                DxfConstraintReference.Vertex(p, 0),
                DxfConstraintReference.Vertex(p, 1),
                -20
            );
            block.AddAlignedConstraintParameter(
                "Long",
                string.Empty,
                DxfConstraintReference.StartOf(a),
                DxfConstraintReference.EndOf(a),
                15
            );
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), block));
            return block;
        }

        // A three point angle and a level of two points stand on lines put through their points, which nothing names: without
        // them AutoCAD 2021's AUDIT counts an error for each constraint, 12 in its own sample of a hexagonal bolt.
        [Theory]
        [InlineData(4, 2)]
        [InlineData(3, 1)]
        [InlineData(0, 1)]
        public void ErasingAnotherLine_KeepsTheHelperLinesOfWhatStays(int erased, int left)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "E" };
            db.BlockTable.Add(block);
            var lines = new[]
            {
                new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0)),
                new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(70, 70, 0)),
                new DxfLine(new GeoPoint3(200, 0, 0), new GeoPoint3(240, 10, 0)),
                new DxfLine(new GeoPoint3(300, 10, 0), new GeoPoint3(340, 40, 0)),
                new DxfLine(new GeoPoint3(0, 100, 0), new GeoPoint3(80, 100, 0)),
            };

            foreach (DxfLine line in lines)
            {
                block.AppendEntity(line);
            }

            block.AddAngularConstraintParameter(
                "A",
                string.Empty,
                DxfConstraintReference.StartOf(lines[0]),
                DxfConstraintReference.EndOf(lines[0]),
                DxfConstraintReference.EndOf(lines[1]),
                50
            );
            block.AddGeometricConstraint(
                DxfGeometricConstraintType.Horizontal,
                DxfConstraintReference.EndOf(lines[2]),
                DxfConstraintReference.StartOf(lines[3])
            );
            block.AddGeometricConstraint(
                DxfGeometricConstraintType.Horizontal,
                DxfConstraintReference.Object(lines[4])
            );
            int Helpers(DxfDatabase of) =>
                of.ToText().Split('\n').Count(l => l.Trim() == "AcConstrained2PointsConstructionLine");
            Assert.Equal(2, Helpers(db));

            lines[erased].Erase();

            Assert.Equal(left, Helpers(Reopened(db, true, "AC1032")));
        }

        // What the group of the block holds, as letters: the entities by their order in the block.
        private static string Tied(DxfDatabase db)
        {
            DxfBlockTableRecord block = db.BlockTable["E"];
            List<string> handles = block.ToList().Select(e => e.Handle).ToList();
            Held held = Read(db, block);
            IEnumerable<string> on = held
                .Geometry.SelectMany(g => g)
                .Select(h => handles.IndexOf(h) < 0 ? "?" : handles.IndexOf(h).ToString())
                .OrderBy(x => x, StringComparer.Ordinal);
            return string.Join("", on) + " " + string.Join(",", held.Variables);
        }

        public static IEnumerable<object[]> Erasures()
        {
            // The entity erased, and what AutoCAD 2021 leaves of the group on the same block read from a DXF.
            // A DWG before R2010 holds no dynamic block.
            foreach (object[] save in Saves().Where(s => !(bool)s[1] || (string)s[0] is "AC1024" or "AC1032"))
            {
                yield return new[] { save[0], save[1], 0, "12222 Width:100" };
                yield return new[] { save[0], save[1], 1, "012222 Long:100,Width:100" };
                yield return new[] { save[0], save[1], 2, "012222 Long:100,Width:100" };
                yield return new[] { save[0], save[1], 3, "012 Long:100" };
            }
        }

        [Theory]
        [MemberData(nameof(Erasures))]
        public void ErasingInADynamicBlock_CutsTheGroup(string version, bool dwg, int erased, string left)
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Dynamic(db);

            block.ToList()[erased].Erase();
            DxfDatabase read = Reopened(db, dwg, version);

            Assert.Equal(left, Tied(read));
            Assert.Equal(
                new[] { "Long", "Width" },
                read.ModelSpace.OfType<DxfBlockReference>()
                    .Single()
                    .DynamicBlockReferencePropertyCollection.Select(p => p.PropertyName)
                    .Where(n => n == "Long" || n == "Width")
                    .OrderBy(n => n, StringComparer.Ordinal)
            );
            // The parameters stay, as AutoCAD 2021 keeps them.
            string[] lines = read.ToText().Split('\n').Select(l => l.Trim()).ToArray();
            Assert.Equal(
                new[] { "BLOCKALIGNEDCONSTRAINTPARAMETER", "BLOCKHORIZONTALCONSTRAINTPARAMETER" },
                Enumerable
                    .Range(1, lines.Length - 1)
                    .Where(i =>
                        lines[i - 1] == "0" && lines[i].EndsWith("CONSTRAINTPARAMETER", StringComparison.Ordinal)
                    )
                    .Select(i => lines[i])
                    .OrderBy(l => l, StringComparer.Ordinal)
            );
        }

        [Theory]
        [MemberData(nameof(Saves))]
        public void RemovingAVertexOfAConstrainedPolyline_TakesTheSegmentsThatWent(string version, bool dwg)
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Dynamic(db);

            // The two sides at the first vertex go, and the width with the first side.
            ((DxfPolyline)block.ToList()[3]).RemoveVertexAt(0);
            DxfDatabase read = Reopened(db, dwg, version);

            Assert.Equal("01233 Long:100", Tied(read));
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
