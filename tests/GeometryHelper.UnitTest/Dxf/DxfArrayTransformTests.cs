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
            CirclePath,
            SplinePath,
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

        private static readonly GeoPoint3[] Through =
        {
            GeoPoint3.Origin,
            new GeoPoint3(30, 40, 0),
            new GeoPoint3(60, 0, 0),
        };

        // The curve of an edge parameter for a spline: its flags, degree and tolerance, then knots, weights and control points.
        private static string SplineEdge(DxfSpline spline) =>
            Pairs(90, 42, 70, 0, 70, 0, 90, 3, 40, 1E-09, 90, spline.Knots.Count, 90, spline.Knots.Count, 90, 8)
            + string.Concat(spline.Knots.Select(k => Pairs(40, k)))
            + Pairs(90, 0, 90, 0, 90, 8, 90, spline.NumControlPoints, 90, 8, 90, 8)
            + string.Concat(
                Enumerable
                    .Range(0, spline.NumControlPoints)
                    .Select(i => spline.GetControlPointAt(i))
                    .Select(p => Pairs(10, p.X, 20, p.Y, 30, p.Z))
            );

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
        /// source object is a line from (-5, 0) to (5, 0). A path may be a circle or a spline through three points too. The
        /// second item may stand (1, 2) off its place, moved by itself, and the item spacing be the expression 3*5.
        /// </summary>
        private static DxfDatabase Array(Kind kind, string version, bool moved = false, bool expression = false)
        {
            var db = new DxfDatabase(version);
            var source = new DxfBlockTableRecord { Name = "*U" };
            db.BlockTable.Add(source);
            source.AppendEntity(new DxfLine(new GeoPoint3(-5, 0, 0), new GeoPoint3(5, 0, 0)));
            var items = new DxfBlockTableRecord { Name = "*U" };
            db.BlockTable.Add(items);
            var first = new DxfBlockReference(new GeoPoint3(0, 0, 0), source);
            var second = new DxfBlockReference(moved ? new GeoPoint3(16, 2, 0) : new GeoPoint3(15, 0, 0), source);
            items.AppendEntity(first);
            items.AppendEntity(second);
            var array = new DxfBlockReference(
                kind == Kind.Rectangular ? new GeoPoint3(5, 2, 0) : GeoPoint3.Origin,
                items
            );
            db.ModelSpace.AppendEntity(array);
            DxfCurve curve =
                kind == Kind.ArcPath ? (DxfCurve)new DxfArc(GeoPoint3.Origin, 50, 0, Math.PI / 2)
                : kind == Kind.CirclePath ? new DxfCircle(GeoPoint3.Origin, new GeoVector3(0, 0, 1), 50)
                : kind == Kind.SplinePath ? new DxfSpline { FitData = new DxfFitData(Through, 3, 0.0) }
                : new DxfLine(GeoPoint3.Origin, new GeoPoint3(60, 0, 0));
            db.ModelSpace.AppendEntity(curve);
            bool path = kind != Kind.Rectangular && kind != Kind.Polar;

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

            var values = new List<string>
            {
                kind == Kind.Polar ? Value("ItemSpacing", 2, 40, Math.PI)
                : expression ? Pairs(90, 0, 1, "ItemSpacing", 90, 1, 90, 1, 90, 15, 330, "A019", 330, 0)
                : Value("ItemSpacing", 1, 40, 15.0),
            };
            values.Add(Value("Items", 0, 90, 2));
            values.Add(Value("RowSpacing", 1, 40, 20.0));

            if (kind == Kind.Polar)
            {
                values.Add(Value("Radius", 1, 40, 9.5));
            }

            if (path)
            {
                values.Add(Value("StartOffset", 1, 40, 4.0));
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
                + Pairs(100, "AcDbAssocArrayItem", 90, 0, 90, 1, 90, 0, 90, 0, 90, moved ? 14 : 12)
                + Matrix(15, 0)
                + (moved ? Matrix(1, 2) : string.Empty)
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
                        kind == Kind.ArcPath || kind == Kind.CirclePath
                            ? Pairs(90, 11, 10, 0.0, 20, 0.0, 30, 0.0, 10, 0.0, 20, 0.0, 30, 1.0)
                                + Pairs(10, 1.0, 20, 0.0, 30, 0.0, 40, 50.0, 40, 0.0)
                                + Pairs(40, kind == Kind.ArcPath ? Math.PI / 2 : 2 * Math.PI)
                        : kind == Kind.SplinePath ? SplineEdge((DxfSpline)curve)
                        : Pairs(90, 23, 10, 0.0, 20, 0.0, 30, 0.0, 10, 60.0, 20, 0.0, 30, 0.0)
                    );
            }

            if (expression)
            {
                objects +=
                    Pairs(0, "ACDBASSOCVARIABLE", 5, "A018", 102, "{ACAD_REACTORS", 330, "A019", 102, "}", 330, named)
                    + Pairs(100, "AcDbAssocAction", 90, later ? 2 : 1, 90, 0, 330, named, 360, 0, 90, 2, 90, 0, 90, 0)
                    + (later ? Pairs(90, 0, 90, 0, 90, 0, 90, 0) : string.Empty)
                    + Pairs(100, "AcDbAssocVariable", 90, 2, 1, "", 1, "3*5", 1, "AcDbCalc:1.0", 1, "", 90, 15)
                    + Pairs(290, 0, 290, 0, 90, 0)
                    + Pairs(0, "ACDBASSOCVALUEDEPENDENCY", 5, "A019", 330, "A010", 100, "AcDbAssocDependency", 90, 2)
                    + Pairs(90, 0, 290, 1, 290, 0, 290, 1, 290, 1, 90, 0, 330, "A018", 290, 0, 330, 0, 330, 0, 360, 0)
                    + Pairs(90, 4, 100, "AcDbAssocValueDependency", 90, 0, 1, "", 90, 15);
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
            Assert.Equal(0.0, edge[10], 6);
            Assert.Equal(Math.PI / 2, edge[11], 6);
            Assert.Equal(2.0, ValueOf(db, "AC1032", "PathDirection").Value, 6);
        }

        [Fact]
        public void ACirclePathTurnedWithItsArray_HasTheDirectionItsAnglesAreMeasuredFromTurned()
        {
            DxfDatabase db = Array(Kind.CirclePath, "AC1032");

            Assert.Single(Transform(db, Quarter, ArrayOf(db), PathOf(db)));

            List<double> edge = After(db, "A016", "AcDbAssocEdgeActionParam", 10, 20, 30, 40);
            Same(new[] { 0.0, 1, 0, 50, 0, 2 * Math.PI }, edge.Skip(6));
        }

        // AutoCAD 2021 fits the spline again as it opens a DXF, and took the array off its path where the knots differed: its
        // own DXF of a spline scaled with its array holds the old knots in the array and does not follow.
        [Fact]
        public void ASplinePathScaledWithItsArray_HasTheKnotsAutoCadFitsItWithInTheArray()
        {
            DxfDatabase db = Array(Kind.SplinePath, "AC1032");

            Assert.Single(Transform(db, Twice, ArrayOf(db), PathOf(db)));

            // Two chords of 50, twice as long.
            Same(
                new[] { 0.0, 0, 0, 0, 100, 200, 200, 200, 200 },
                After(db, "A016", "AcDbAssocEdgeActionParam", 40).Skip(1)
            );
        }

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void TheStartOffsetOfAPathArray_IsScaled(string version)
        {
            DxfDatabase db = Array(Kind.Path, version);

            Transform(db, Twice, ArrayOf(db), PathOf(db));

            Assert.Equal(8.0, ValueOf(db, version, "StartOffset").Value, 6);
        }

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void ASpacingGivenByAnExpression_IsScaledAndTheExpressionEmptied(string version)
        {
            DxfDatabase db = Array(Kind.Rectangular, version, expression: true);

            Transform(db, Twice, ArrayOf(db));

            Assert.Equal(30.0, ValueOf(db, version, "ItemSpacing").Value, 6);
            var variable = Record(db, "A018").SkipWhile(g => g.Value != "AcDbAssocVariable").Skip(2).ToList();
            Assert.Equal(new[] { "", "", "AcDbCalc:1.0", "" }, variable.Take(4).Select(g => g.Value));
            Assert.Equal(40, variable[4].Key);
            Assert.Equal(30.0, Real(variable[4].Value), 6);
        }

        // AutoCAD 2021 scales the place of an item moved by itself and not how far it stands from it: (15, 0) and (1, 2) by 2
        // make (31, 2).
        [Fact]
        public void AnItemMovedByItself_KeepsHowFarItStandsFromItsPlace()
        {
            DxfDatabase db = Array(Kind.Rectangular, "AC1032", moved: true);

            Assert.Single(Transform(db, Twice, ArrayOf(db)));

            At(31, 2, Items(db)[1]);
            List<double> reals = After(db, "A011", "AcDbAssocArrayActionBody", 40);
            Assert.Equal(new[] { 30.0, 1.0, 2.0 }, new[] { reals[3], reals[16 + 3], reals[16 + 7] });
        }

        [Fact]
        public void AnArrayGivenTwice_IsScaledOnce()
        {
            DxfDatabase db = Array(Kind.Rectangular, "AC1032");
            DxfBlockReference array = ArrayOf(db);
            array.TransformBy(Twice);

            Assert.Single(db.TransformAssociativeArrays(new DxfEntity[] { array, array }, Twice));

            At(30, 0, Items(db)[1]);
        }

        // ALIGN to a measured length gives such a scale: 0.4 on an array 100 000 long.
        [Fact]
        public void AScalingByFourMillionths_IsAScaling()
        {
            DxfDatabase db = Array(Kind.Rectangular, "AC1032");

            Assert.Single(Transform(db, GeoTransform3.Scaling(GeoPoint3.Origin, 1.000004), ArrayOf(db)));

            Assert.Equal(15.00006, ValueOf(db, "AC1032", "ItemSpacing").Value, 8);
            Assert.Equal(15.00006, Items(db)[1].X, 8);
            Assert.Equal(1.0, ArrayOf(db).BlockTransform.Transform(new GeoVector3(1, 0, 0)).Length, 9);
        }

        [Fact]
        public void APathArrayWhoseItemsAnotherInsertDraws_IsMovedWithItsPathByItsInsert()
        {
            DxfDatabase db = Array(Kind.Path, "AC1032");
            DxfBlockReference array = ArrayOf(db);
            DxfCurve path = PathOf(db);
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(500, 0, 0), db.BlockTable[array.Name]));

            Assert.Single(Transform(db, GeoTransform3.Translation(new GeoVector3(0, 37, 0)), array, path));

            At(0, 37, array.BlockTransform.Transform(GeoPoint3.Origin));
            At(15, 0, db.BlockTable[array.Name].OfType<DxfBlockReference>().Last().Position);
            Assert.Equal(3.0, ValueOf(db, "AC1032", "PathDirection").Value, 6);
            Same(new[] { 0.0, 37, 0, 60, 0, 0 }, After(db, "A016", "AcDbAssocEdgeActionParam", 10, 20, 30));
        }

        // A helix is an entity the library keeps and does not transform.
        [Fact]
        public void ASourceObjectThatCannotBeScaled_LeavesTheArrayAsItIs()
        {
            DxfDatabase db = Array(Kind.Rectangular, "AC1032");
            string text = db.ToText().Replace("\r", string.Empty);
            int line = text.IndexOf("\n  5\n" + Source(db).Handle + "\n", StringComparison.Ordinal);
            int next = text.IndexOf("\n  0\n", line, StringComparison.Ordinal);
            string owner = db.BlockTable[
                db.BlockTable[ArrayOf(db).Name].OfType<DxfBlockReference>().First().Name
            ].Handle;
            db = DxfDatabase.Parse(
                text.Insert(
                    next + 1,
                    Pairs(0, "HELIX", 5, "B001", 330, owner, 100, "AcDbEntity", 8, "0", 100, "AcDbSpline", 71, 3)
                )
            );
            DxfBlockReference array = ArrayOf(db);
            array.TransformBy(Twice);
            string before = db.ToText();

            Assert.Empty(db.TransformAssociativeArrays(new DxfEntity[] { array }, Twice));

            Assert.Equal(before, db.ToText());
        }

        // Mirrored about a line at 22.5 degrees the arc runs from 315 degrees to 45, past nought: AutoCAD 2021 writes 5.498 and
        // 7.069 in the array.
        [Fact]
        public void AnArcPathMirroredAcrossNought_IsWrittenFromAnAngleAboveNought()
        {
            DxfDatabase db = Array(Kind.ArcPath, "AC1032");
            var normal = new GeoVector3(-Math.Sin(Math.PI / 8), Math.Cos(Math.PI / 8), 0);

            Transform(db, GeoTransform3.Mirror(new GeoPlane3(GeoPoint3.Origin, normal)), ArrayOf(db), PathOf(db));

            List<double> edge = After(db, "A016", "AcDbAssocEdgeActionParam", 10, 20, 30, 40);
            Same(new[] { 1.75 * Math.PI, 2.25 * Math.PI }, edge.Skip(10));
        }

        [Fact]
        public void APathNamedByAnEdgeOfIt_IsThePathOfTheArray()
        {
            // As AutoCAD 2021 ties an array to one segment of a polyline or to a curve another action made.
            DxfDatabase plain = Array(Kind.Path, "AC1032");
            string path = PathOf(plain).Handle;
            string text = plain.ToText().Replace("\r", string.Empty);
            string was = Dependency("A015", path);
            Assert.Contains(was, text, StringComparison.Ordinal);
            string edge =
                was.Replace("ACDBASSOCDEPENDENCY", "ACDBASSOCGEOMDEPENDENCY")
                + Pairs(
                    100,
                    "AcDbAssocGeomDependency",
                    90,
                    0,
                    290,
                    1,
                    1,
                    "AcDbAssocSingleEdgePersSubentId",
                    90,
                    0,
                    290,
                    1
                );
            DxfDatabase db = DxfDatabase.Parse(text.Replace(was, edge));

            Assert.Single(Transform(db, Twice, ArrayOf(db), PathOf(db)));

            Assert.Contains(Record(db, "A016"), g => g.Key == 330 && g.Value == "A015");
            Same(new double[] { -10, -20, 0, 120, 0, 0 }, After(db, "A016", "AcDbAssocEdgeActionParam", 10, 20, 30));
        }

        [Fact]
        public void APathArrayCopiedIntoAnotherDrawingAndMoved_KeepsThePathCopiedWithIt()
        {
            DxfDatabase db = Array(Kind.Path, "AC1032");
            var other = new DxfDatabase("AC1032");
            db.WblockCloneObjects(new DxfEntity[] { ArrayOf(db), PathOf(db) }, other.ModelSpace);

            Assert.Single(
                Transform(other, GeoTransform3.Translation(new GeoVector3(0, 100, 0)), ArrayOf(other), PathOf(other))
            );

            string text = other.ToText().Replace("\r", string.Empty);
            int edge = text.IndexOf("\nACDBASSOCEDGEACTIONPARAM\n", StringComparison.Ordinal);
            string handle = text.Substring(edge).Split('\n')[3];
            Same(new double[] { 0, 100, 0, 60, 0, 0 }, After(other, handle, "AcDbAssocEdgeActionParam", 10, 20, 30));
            Assert.Contains(Record(other, PathOf(other).Handle), g => g.Key == 102 && g.Value == "{ACAD_REACTORS");
            Assert.Equal(100, Items(other)[0].Y, 6);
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
