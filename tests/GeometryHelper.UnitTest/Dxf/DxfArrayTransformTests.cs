using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// An associative array transformed with MOVE, ROTATE, SCALE or MIRROR keeps what AutoCAD 2021 keeps (measured in
    /// accoreconsole): the INSERT never ends scaled, the lengths and the source objects are scaled instead, and a path array
    /// stays tied to the path transformed with it and lets go of one left behind. The drawings built here hold the records
    /// the transformation goes by, in the layout before R2013 (the parameters and values in the body) and from R2013 on
    /// (on the action).
    /// </summary>
    public class DxfArrayTransformTests
    {
        private static readonly Tolerance Near = new Tolerance(1e-6, 1e-6);

        private enum Kind
        {
            Rectangular,
            Polar,
            Path,
            ArcPath,
        }

        private static string Pairs(params object[] codesAndValues)
        {
            var text = new System.Text.StringBuilder();

            for (int i = 0; i < codesAndValues.Length; i += 2)
            {
                text.Append("  ").Append(codesAndValues[i]).Append('\n');
                text.Append(Convert.ToString(codesAndValues[i + 1], CultureInfo.InvariantCulture)).Append('\n');
            }

            return text.ToString();
        }

        private static string Into(string text, string handle, string groups)
        {
            string at = "\n  5\n" + handle + "\n";
            int i = text.IndexOf(at, StringComparison.Ordinal);
            Assert.True(i >= 0, "No record " + handle);
            return text.Insert(i + at.Length, groups);
        }

        // The second flag says the array writes what it depends on: its INSERT, and the block of its items.
        private static string Dependency(string handle, string on, int writes = 0) =>
            Pairs(0, "ACDBASSOCDEPENDENCY", 5, handle, 330, "A010", 100, "AcDbAssocDependency", 90, 2, 90, 0)
            + Pairs(290, 1, 290, writes, 290, 1, 290, 1, 90, 0, 330, on, 290, 0, 330, 0, 330, 0, 360, 0, 90, 1);

        private static string Value(string name, int type, int code, object value) =>
            Pairs(90, 0, 1, name, 90, type, 90, 1, code, value, 330, 0, 330, 0);

        private static readonly object[] Unit = { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };

        private static string Matrix(double x, double y) =>
            Pairs(
                Unit.SelectMany(
                        (v, i) =>
                            new object[]
                            {
                                40,
                                i == 3 ? x
                                : i == 7 ? y
                                : v,
                            }
                    )
                    .ToArray()
            );

        /// <summary>
        /// An array in model space of two items 15 apart along X: a rectangular one with its INSERT at (5, 2), a polar one of
        /// radius 9.5, or a path array on the line (0, 0) to (60, 0) or on the arc of radius 50 from 0 to 90 degrees. The
        /// source object is a line from (-5, 0) to (5, 0).
        /// </summary>
        private static DxfDatabase Array(Kind kind, string version)
        {
            var db = new DxfDatabase(version);
            var source = new DxfBlockTableRecord { Name = "*U" };
            db.BlockTable.Add(source);
            source.AppendEntity(new DxfLine(new GeoPoint3(-5, 0, 0), new GeoPoint3(5, 0, 0)));
            var items = new DxfBlockTableRecord { Name = "*U" };
            db.BlockTable.Add(items);
            var first = new DxfBlockReference(new GeoPoint3(0, 0, 0), source);
            var second = new DxfBlockReference(new GeoPoint3(15, 0, 0), source);
            items.AppendEntity(first);
            items.AppendEntity(second);
            var array = new DxfBlockReference(
                kind == Kind.Rectangular ? new GeoPoint3(5, 2, 0) : GeoPoint3.Origin,
                items
            );
            db.ModelSpace.AppendEntity(array);
            DxfCurve curve =
                kind == Kind.ArcPath
                    ? (DxfCurve)new DxfArc(GeoPoint3.Origin, 50, 0, Math.PI / 2)
                    : new DxfLine(GeoPoint3.Origin, new GeoPoint3(60, 0, 0));
            db.ModelSpace.AppendEntity(curve);
            bool path = kind == Kind.Path || kind == Kind.ArcPath;

            string text = db.ToText().Replace("\r", string.Empty);
            string named = db.NamedObjectsDictionary.Handle;
            bool later = version != "AC1024";

            string Reactor(string handle) => Pairs(102, "{ACAD_REACTORS", 330, handle, 102, "}");

            text = Into(text, items.Handle, Reactor("A012"));
            text = Into(text, source.Handle, Reactor("A013"));
            text = Into(text, array.Handle, Reactor("A014"));

            if (path)
            {
                text = Into(text, curve.Handle, Reactor("A015"));
            }

            var dependencies = new List<string> { "A012", "A013", "A014" };

            if (path)
            {
                dependencies.Add("A015");
            }

            var parameters = new List<string> { "A017" };

            if (path)
            {
                parameters.Add("A016");
            }

            var values = new List<string> { Value("ItemSpacing", 1, 40, kind == Kind.Polar ? Math.PI : 15.0) };
            values.Add(Value("Items", 0, 90, 2));
            values.Add(Value("RowSpacing", 1, 40, 20.0));

            if (kind == Kind.Polar)
            {
                values.Add(Value("Radius", 1, 40, 9.5));
            }

            string held =
                Pairs(90, 0, 90, parameters.Count)
                + string.Concat(parameters.Select(p => Pairs(360, p)))
                + Pairs(90, 0, 90, values.Count)
                + string.Concat(values);
            string parameterOwner = later ? "A010" : "A011";
            string name =
                kind == Kind.Rectangular ? "AcDbAssocArrayRectangularParameters"
                : kind == Kind.Polar ? "AcDbAssocArrayPolarParameters"
                : "AcDbAssocArrayPathParameters";

            string objects =
                Pairs(0, "ACDBASSOCACTION", 5, "A010", 330, named, 100, "AcDbAssocAction", 90, later ? 2 : 1)
                + Pairs(90, 0, 330, named, 360, "A011", 90, 1, 90, dependencies.Count, 90, dependencies.Count)
                + string.Concat(dependencies.Select(d => Pairs(360, d)))
                + (later ? held : string.Empty)
                + Pairs(0, "ACDBASSOCARRAYACTIONBODY", 5, "A011", 330, "A010", 100, "AcDbAssocActionBody", 90, 2)
                + (later ? string.Empty : Pairs(100, "AcDbAssocParamBasedActionBody", 90, 0) + held)
                + Pairs(100, "AcDbAssocArrayActionBody", 90, 1, 1, name, 90, 0, 90, 2, 1, "AcDbAssocArrayItem")
                + Pairs(100, "AcDbAssocArrayItem", 90, 0, 90, 0, 90, 0, 90, 0, 90, 8)
                + Pairs(11, 0.0, 21, 0.0, 31, 0.0, 330, first.Handle)
                + Pairs(100, "AcDbAssocArrayItem", 90, 0, 90, 1, 90, 0, 90, 0, 90, 12)
                + Matrix(15, 0)
                + Pairs(330, second.Handle)
                + (kind == Kind.Rectangular ? Matrix(5, 2) : Matrix(0, 0))
                + Dependency("A012", items.Handle, 1)
                + Dependency("A013", source.Handle)
                + Dependency("A014", array.Handle, 1)
                + Pairs(0, "ACDBASSOCVERTEXACTIONPARAM", 5, "A017", 330, parameterOwner)
                + Pairs(100, "AcDbAssocActionParam", 90, 0, 1, "BaseNormal")
                + Pairs(100, "AcDbAssocSingleDependencyActionParam", 90, 0, 330, 0)
                + Pairs(100, "AcDbAssocVertexActionParam", 90, 0, 10, 0.0, 20, 0.0, 30, 1.0);

            if (path)
            {
                objects +=
                    Dependency("A015", curve.Handle)
                    + Pairs(0, "ACDBASSOCEDGEACTIONPARAM", 5, "A016", 330, parameterOwner)
                    + Pairs(100, "AcDbAssocActionParam", 90, 0, 1, "RowProfile")
                    + Pairs(100, "AcDbAssocSingleDependencyActionParam", 90, 0, 330, "A015")
                    + Pairs(100, "AcDbAssocEdgeActionParam", 90, 0, 330, 0, 290, 1)
                    + (
                        kind == Kind.ArcPath
                            ? Pairs(90, 11, 10, 0.0, 20, 0.0, 30, 0.0, 10, 0.0, 20, 0.0, 30, 1.0)
                                + Pairs(10, 1.0, 20, 0.0, 30, 0.0, 40, 50.0, 40, 0.0, 40, Math.PI / 2)
                            : Pairs(90, 23, 10, 0.0, 20, 0.0, 30, 0.0, 10, 60.0, 20, 0.0, 30, 0.0)
                    );
            }

            int root = text.IndexOf("\n  5\n" + named + "\n", StringComparison.Ordinal);
            int next = text.IndexOf("\n  0\n", root, StringComparison.Ordinal);
            text = text.Insert(next + 1, objects);
            return DxfDatabase.Parse(text);
        }

        private static DxfBlockReference ArrayOf(DxfDatabase db) => db.ModelSpace.OfType<DxfBlockReference>().Single();

        private static DxfCurve PathOf(DxfDatabase db) => db.ModelSpace.OfType<DxfCurve>().Single();

        // The groups of the record with the handle given, as the drawing is saved.
        private static List<KeyValuePair<int, string>> Record(DxfDatabase db, string handle)
        {
            string[] lines = db.ToText().Replace("\r", string.Empty).Split('\n');
            var groups = new List<KeyValuePair<int, string>>();
            var current = new List<KeyValuePair<int, string>>();

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                int code = int.Parse(lines[i].Trim(), CultureInfo.InvariantCulture);

                if (code == 0)
                {
                    if (current.Any(g => g.Key == 5 && g.Value == handle))
                    {
                        groups = current;
                    }

                    current = new List<KeyValuePair<int, string>>();
                }

                current.Add(new KeyValuePair<int, string>(code, lines[i + 1].Trim()));
            }

            return groups;
        }

        private static double Real(string text) => double.Parse(text, CultureInfo.InvariantCulture);

        // A value of the array: the group after its name, its kind and its unit.
        private static double? ValueOf(DxfDatabase db, string version, string name)
        {
            var groups = Record(db, version == "AC1024" ? "A011" : "A010");
            int at = groups.FindIndex(g => g.Key == 1 && g.Value == name);
            return at < 0 ? (double?)null : Real(groups[at + 3].Value);
        }

        // The numbers of a code that follow a subclass marker.
        private static List<double> After(DxfDatabase db, string handle, string marker, params int[] codes)
        {
            var groups = Record(db, handle);
            int at = groups.FindIndex(g => g.Key == 100 && g.Value == marker);
            return groups.Skip(at + 1).Where(g => codes.Contains(g.Key)).Select(g => Real(g.Value)).ToList();
        }

        private static void Same(IEnumerable<double> expected, IEnumerable<double> actual)
        {
            List<double> a = expected.ToList(),
                b = actual.ToList();
            Assert.Equal(a.Count, b.Count);

            for (int i = 0; i < a.Count; i++)
            {
                Assert.Equal(a[i], b[i], 6);
            }
        }

        private static IReadOnlyList<DxfBlockReference> Transform(
            DxfDatabase db,
            GeoTransform3 transform,
            params DxfEntity[] entities
        )
        {
            foreach (DxfEntity entity in entities)
            {
                entity.TransformBy(transform);
            }

            return db.TransformAssociativeArrays(entities, transform);
        }

        private static readonly GeoTransform3 Twice = GeoTransform3.Scaling(new GeoPoint3(10, 20, 0), 2);

        private static readonly GeoTransform3 Quarter = GeoTransform3.RotationAxis(
            GeoPoint3.Origin,
            new GeoVector3(0, 0, 1),
            Math.PI / 2
        );

        private static List<GeoPoint3> Items(DxfDatabase db) =>
            db.BlockTable[ArrayOf(db).Name]
                .OfType<DxfBlockReference>()
                .Select(i => i.BlockTransform.Transform(GeoPoint3.Origin))
                .ToList();

        private static DxfLine Source(DxfDatabase db) =>
            db.BlockTable[db.BlockTable[ArrayOf(db).Name].OfType<DxfBlockReference>().First().Name]
                .OfType<DxfLine>()
                .Single();

        private static void At(double x, double y, GeoPoint3 point) =>
            Assert.True(point.IsEqualTo(new GeoPoint3(x, y, 0), Near), point.ToString());

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void ARectangularArrayScaled_HasItsSpacingsAndSourceScaledAndTheInsertNot(string version)
        {
            DxfDatabase db = Array(Kind.Rectangular, version);

            Assert.Single(Transform(db, Twice, ArrayOf(db)));

            // The INSERT at (5, 2) goes to (0, -16) and has no scale: its X axis is still 1 long.
            GeoTransform3 insert = ArrayOf(db).BlockTransform;
            At(0, -16, insert.Transform(GeoPoint3.Origin));
            At(1, -16, insert.Transform(new GeoPoint3(1, 0, 0)));
            At(30, 0, Items(db)[1]);
            At(10, 0, Source(db).EndPoint);
            Assert.Equal(30.0, ValueOf(db, version, "ItemSpacing").Value, 6);
            Assert.Equal(40.0, ValueOf(db, version, "RowSpacing").Value, 6);
            Assert.Equal(2.0, ValueOf(db, version, "Items").Value, 6);
            Same(new[] { 0.0, 0, 2 }, After(db, "A017", "AcDbAssocVertexActionParam", 10, 20, 30));

            // The body keeps the item's matrix, its translation doubled, and ends with the INSERT's.
            List<double> reals = After(db, "A011", "AcDbAssocArrayActionBody", 40);
            Assert.Equal(32, reals.Count);
            Assert.Equal(30.0, reals[3], 6);
            Assert.Equal(-16.0, reals[16 + 7], 6);
        }

        [Fact]
        public void ARectangularArrayMoved_KeepsItsItemsAndItsBodyTheNewPlace()
        {
            DxfDatabase db = Array(Kind.Rectangular, "AC1032");

            Assert.Single(Transform(db, GeoTransform3.Translation(new GeoVector3(100, 0, 0)), ArrayOf(db)));

            At(15, 0, Items(db)[1]);
            At(5, 0, Source(db).EndPoint);
            Assert.Equal(105.0, After(db, "A011", "AcDbAssocArrayActionBody", 40)[16 + 3], 6);
        }

        [Fact]
        public void APolarArrayScaled_KeepsTheAngleBetweenItemsAndScalesTheRadius()
        {
            DxfDatabase db = Array(Kind.Polar, "AC1032");

            Assert.Single(Transform(db, Twice, ArrayOf(db)));

            Assert.Equal(Math.PI, ValueOf(db, "AC1032", "ItemSpacing").Value, 6);
            Assert.Equal(19.0, ValueOf(db, "AC1032", "Radius").Value, 6);
        }

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void APathArrayScaledWithItsPath_StaysTiedAndItsInsertWhereItWas(string version)
        {
            DxfDatabase db = Array(Kind.Path, version);

            Assert.Single(Transform(db, Twice, ArrayOf(db), PathOf(db)));

            At(0, 0, ArrayOf(db).BlockTransform.Transform(GeoPoint3.Origin));
            At(-10, -20, Items(db)[0]);
            At(20, -20, Items(db)[1]);
            At(10, 0, Source(db).EndPoint);
            Assert.Equal(30.0, ValueOf(db, version, "ItemSpacing").Value, 6);
            Assert.Null(ValueOf(db, version, "PathDirection"));
            Same(new[] { -10.0, -20, 0, 120, 0, 0 }, After(db, "A016", "AcDbAssocEdgeActionParam", 10, 20, 30));
            Assert.Contains("A015", PathOf(db).GetPersistentReactorIds());
        }

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void APathArrayTurnedWithItsPath_HasTheInsertTurnedAndSaysSoInPathDirection(string version)
        {
            DxfDatabase db = Array(Kind.Path, version);

            Assert.Single(Transform(db, Quarter, ArrayOf(db), PathOf(db)));

            At(0, 1, ArrayOf(db).BlockTransform.Transform(new GeoPoint3(1, 0, 0)));
            At(15, 0, Items(db)[1]);
            Assert.Equal(3.0, ValueOf(db, version, "PathDirection").Value, 6);
            Same(new[] { 0.0, 0, 0, 0, 60, 0 }, After(db, "A016", "AcDbAssocEdgeActionParam", 10, 20, 30));
        }

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void APathArrayScaledAlone_LetsItsPathGoAndKeepsTheCurve(string version)
        {
            DxfDatabase db = Array(Kind.Path, version);
            string path = PathOf(db).Handle;

            Assert.Single(Transform(db, Twice, ArrayOf(db)));

            At(-10, -20, ArrayOf(db).BlockTransform.Transform(GeoPoint3.Origin));
            At(30, 0, Items(db)[1]);
            Assert.Empty(Record(db, "A015"));
            Assert.Empty(((DxfEntity)db.GetObject(path)).GetPersistentReactorIds());
            Assert.Equal(
                "0",
                Record(db, "A016")
                    .SkipWhile(g => g.Value != "AcDbAssocSingleDependencyActionParam")
                    .First(g => g.Key == 330)
                    .Value
            );
            Same(new[] { 0.0, 0, 0, 120, 0, 0 }, After(db, "A016", "AcDbAssocEdgeActionParam", 10, 20, 30));
            Assert.Equal(1.0, ValueOf(db, version, "PathDirection").Value, 6);
        }

        [Fact]
        public void AnArcPathMirroredWithItsArray_IsWrittenRunningAsTheMirroredArcRuns()
        {
            DxfDatabase db = Array(Kind.ArcPath, "AC1032");
            var mirror = GeoTransform3.Mirror(new GeoPlane3(GeoPoint3.Origin, new GeoVector3(1, -1, 0).Normalize()));

            Assert.Single(Transform(db, mirror, ArrayOf(db), PathOf(db)));

            // Mirrored about y = x, the quarter arc is itself run from the other end: from (50, 0), and turned (bit 2).
            var arc = (DxfArc)PathOf(db);
            List<double> edge = After(db, "A016", "AcDbAssocEdgeActionParam", 10, 20, 30, 40);
            Same(new[] { 0.0, 0, 0 }, edge.Take(3));
            Assert.Equal(arc.Normal.Z, edge[5], 6);
            Assert.Equal(50.0, edge[9], 6);
            Assert.Equal(0.0, Math.IEEERemainder(edge[11] - edge[10] - (Math.PI / 2), 2 * Math.PI), 6);
            Assert.Equal(2.0, ValueOf(db, "AC1032", "PathDirection").Value, 6);
        }

        [Fact]
        public void AnUnevenScaling_LeavesTheArrayAsItIs()
        {
            DxfDatabase db = Array(Kind.Rectangular, "AC1032");

            Assert.Empty(
                db.TransformAssociativeArrays(new DxfEntity[] { ArrayOf(db) }, GeoTransform3.Scaling(2, 1, 1))
            );

            Assert.Equal(15.0, ValueOf(db, "AC1032", "ItemSpacing").Value, 6);
            At(5, 0, Source(db).EndPoint);
        }

        [Fact]
        public void AnItemBlockAnotherInsertDraws_IsNotChanged()
        {
            DxfDatabase db = Array(Kind.Rectangular, "AC1032");
            DxfBlockReference array = ArrayOf(db);
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(500, 0, 0), db.BlockTable[array.Name]));
            array.TransformBy(Twice);

            Assert.Empty(db.TransformAssociativeArrays(new DxfEntity[] { array }, Twice));

            Assert.Equal(15.0, ValueOf(db, "AC1032", "ItemSpacing").Value, 6);
        }

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void APathErased_IsNamedByNoParameterOfTheArray(string version)
        {
            DxfDatabase db = Array(Kind.Path, version);

            PathOf(db).Erase();

            Assert.Equal(
                "0",
                Record(db, "A016")
                    .SkipWhile(g => g.Value != "AcDbAssocSingleDependencyActionParam")
                    .First(g => g.Key == 330)
                    .Value
            );
        }
    }
}
