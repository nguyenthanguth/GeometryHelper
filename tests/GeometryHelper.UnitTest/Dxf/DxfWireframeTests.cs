using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Export;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The wires of solids, bodies, surfaces and regions against what AutoCAD 2021 keeps for them. The drawings under
    /// <c>Dxf\Data\Wireframe</c> were drawn headless by AutoCAD 2021; the <c>.txt</c> beside them lists for each shape its
    /// handle, its <c>GeometricExtents</c> and the isolines of the wireframe AutoCAD saved in the DWG of 2018, each as its
    /// length and points on it. <c>s</c> holds the plain shapes and the surfaces, <c>c</c> shapes cut, turned, mirrored and
    /// scaled, <c>m</c> more of the same, <c>r</c> a box with a filleted edge, <c>x</c> spline faces cut and turned, apples and
    /// lemons, holes that touch an isoline and a line imprinted on a cylinder, <c>y</c> three quarters of a loft; all at ISOLINES 8.
    /// </summary>
    public class DxfWireframeTests
    {
        private sealed class Wire
        {
            public double Length;
            public List<GeoPoint3> Points;
        }

        private sealed class Shape
        {
            public string Name;
            public string Handle;
            public GeoAabb3 Extents;
            public List<Wire> Isolines = new List<Wire>();
        }

        private static byte[] Resource(string name)
        {
            var assembly = typeof(DxfWireframeTests).Assembly;
            string found = assembly
                .GetManifestResourceNames()
                .Single(n => n.EndsWith(".Dxf.Data.Wireframe." + name, StringComparison.Ordinal));

            using (Stream packed = assembly.GetManifestResourceStream(found))
            using (var unpack = new GZipStream(packed, CompressionMode.Decompress))
            using (var copy = new MemoryStream())
            {
                unpack.CopyTo(copy);
                return copy.ToArray();
            }
        }

        private static double Read(string text)
        {
            Assert.True(Numbers.TryRead(text, out double value), text);
            return value;
        }

        private static GeoPoint3 Point(string text)
        {
            string[] a = text.Split(',');
            return new GeoPoint3(Read(a[0]), Read(a[1]), Read(a[2]));
        }

        private static List<Shape> Expected(string set)
        {
            var shapes = new List<Shape>();
            string text = Encoding.ASCII.GetString(Resource(set + ".txt.gz"));

            foreach (string line in text.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] a = line.Split(' ');

                if (a[0] == "shape")
                {
                    shapes.Add(
                        new Shape
                        {
                            Name = a[1],
                            Handle = a[2],
                            Extents = new GeoAabb3(
                                new GeoPoint3(Read(a[3]), Read(a[4]), Read(a[5])),
                                new GeoPoint3(Read(a[6]), Read(a[7]), Read(a[8]))
                            ),
                        }
                    );
                }
                else
                {
                    shapes[shapes.Count - 1]
                        .Isolines.Add(new Wire { Length = Read(a[1]), Points = a.Skip(2).Select(Point).ToList() });
                }
            }

            return shapes;
        }

        private static DxfDatabase Open(string file)
        {
            var stream = new MemoryStream(Resource(file + ".gz"));
            return file.EndsWith(".dwg", StringComparison.Ordinal) ? DwgReader.Open(stream) : DxfDatabase.Open(stream);
        }

        // The DWG reader gives no surfaces yet, so of a DWG only the solids, the bodies and the region are compared.
        private static List<Shape> Shapes(string set, string file)
        {
            var surfaces = new[]
            {
                "planesurf",
                "nurbsplane",
                "nurbssphere",
                "extsurf",
                "revsurf",
                "loftsurf",
                "sweptsurf",
            };
            return Expected(set)
                .Where(s => !file.EndsWith(".dwg", StringComparison.Ordinal) || !surfaces.Contains(s.Name))
                .ToList();
        }

        private static DxfUnknownEntity Entity(DxfDatabase database, string handle) =>
            database.ModelSpace.OfType<DxfUnknownEntity>().Single(e => e.Handle == handle);

        private static DxfUnknownEntity Named(DxfDatabase database, string set, string name) =>
            Entity(database, Expected(set).Single(s => s.Name == name).Handle);

        private static double Length(DxfCurve curve) =>
            curve.GetDistanceAtParameter(curve.EndParam) - curve.GetDistanceAtParameter(curve.StartParam);

        // Every wire of AutoCAD's is one of ours, on it and as long, and none of ours is left over.
        private static void Match(string shape, List<Wire> expected, IReadOnlyList<DxfCurve> ours, List<string> wrong)
        {
            var lengths = ours.Select(Length).ToList();
            var used = new bool[ours.Count];
            int missing = 0;

            foreach (Wire wire in expected)
            {
                int found = -1;

                for (int i = 0; i < ours.Count && found < 0; i++)
                {
                    if (
                        !used[i]
                        && Math.Abs(lengths[i] - wire.Length) <= 1E-3 * (1.0 + wire.Length)
                        && wire.Points.All(p => ours[i].GetClosestPointTo(p, false).DistanceTo(p) < 1E-3)
                    )
                    {
                        found = i;
                    }
                }

                if (found < 0)
                {
                    missing++;
                }
                else
                {
                    used[found] = true;
                }
            }

            int extra = used.Count(u => !u);

            if (missing > 0 || extra > 0)
            {
                wrong.Add(
                    shape + ": " + missing + " of " + expected.Count + " wires missing, " + extra + " not AutoCAD's"
                );
            }
        }

        [Theory]
        [InlineData("s", "s_07.dxf")]
        [InlineData("s", "s_18.dxf")]
        [InlineData("s", "s_18.dwg")]
        [InlineData("c", "c_07.dxf")]
        [InlineData("m", "m_07.dxf")]
        [InlineData("r", "r_07.dxf")]
        public void The_isolines_are_the_ones_AutoCAD_keeps_for_every_shape(string set, string file)
        {
            DxfDatabase database = Open(file);
            var wrong = new List<string>();

            foreach (Shape shape in Shapes(set, file))
            {
                DxfWireframe wires = Entity(database, shape.Handle).GetWireframe(8, Tolerance.Default);
                Assert.Empty(wires.Skipped);
                Match(shape.Name, shape.Isolines, wires.Isolines, wrong);
            }

            Assert.Empty(wrong);
        }

        // AutoCAD keeps a line that touches a hole in two pieces and ends the parallels of a sliced loft 0.07 off, so here its
        // points are looked for on our lines and the lengths added up.
        [Theory]
        [InlineData("x", "x_18.dxf", 1E-3)]
        [InlineData("y", "y_07.dxf", 0.07)]
        public void The_isolines_of_cut_faces_lie_where_AutoCAD_s_do(string set, string file, double off)
        {
            DxfDatabase database = Open(file);
            var wrong = new List<string>();

            foreach (Shape shape in Expected(set))
            {
                DxfWireframe wires = Entity(database, shape.Handle).GetWireframe(8, Tolerance.Default);
                Assert.Empty(wires.Skipped);
                double length = shape.Isolines.Sum(w => w.Length);
                double ours = wires.Isolines.Sum(Length);
                double farthest = shape
                    .Isolines.SelectMany(w => w.Points)
                    .Max(p =>
                        wires
                            .Isolines.Select(c => c.GetClosestPointTo(p, false).DistanceTo(p))
                            .DefaultIfEmpty(1E9)
                            .Min()
                    );

                if (Math.Abs(length - ours) > 1E-3 * length || farthest > (shape.Name == "loftslice" ? 0.07 : off))
                {
                    wrong.Add(shape.Name + ": " + ours + " for " + length + ", " + farthest + " off");
                }
            }

            Assert.Empty(wrong);
        }

        // The round of a cylinder's rim takes a quarter of 30 circles about the axis, 7.5: AutoCAD draws 8, beside the 30 lines
        // of the side and the 30 arcs of the round.
        [Fact]
        public void Half_a_circle_of_a_torus_is_one()
        {
            DxfWireframe wires = Named(Open("x_18.dxf"), "x", "roundcyl").GetWireframe(30, Tolerance.Default);

            Assert.Equal(68, wires.Isolines.Count);
        }

        // A body of faces with one edge each, or none: the surface, the curve and the two ends of the edge.
        private static DxfUnknownEntity Solid(IReadOnlyList<string[]> faces)
        {
            var records = new List<string>
            {
                "body $-1 $1 $-1 $-1 #",
                "lump $-1 $-1 $2 $0 #",
                "shell $-1 $-1 $-1 $3 $-1 $1 #",
            };

            for (int i = 0; i < faces.Count; i++)
            {
                string[] f = faces[i];
                int at = records.Count;
                string next = i + 1 < faces.Count ? "$" + (at + (f.Length == 1 ? 2 : 10)) : "$-1";
                string loop = f.Length == 1 ? "$-1" : "$" + (at + 2);
                records.Add("face $-1 " + next + " " + loop + " $2 $-1 $" + (at + 1) + " forward single #");
                records.Add(f[0]);

                if (f.Length > 1)
                {
                    records.Add("loop $-1 $-1 $" + (at + 3) + " $" + at + " #");
                    records.Add(
                        "coedge $-1 $"
                            + (at + 3)
                            + " $"
                            + (at + 3)
                            + " $-1 $"
                            + (at + 4)
                            + " forward $"
                            + (at + 2)
                            + " $-1 #"
                    );
                    records.Add(
                        "edge $-1 $" + (at + 6) + " $" + (at + 7) + " $" + (at + 3) + " $" + (at + 5) + " forward #"
                    );
                    records.Add(f[1]);
                    records.Add("vertex $-1 $" + (at + 4) + " $" + (at + 8) + " #");
                    records.Add("vertex $-1 $" + (at + 4) + " $" + (at + 9) + " #");
                    records.Add("point $-1 " + f[2] + " #");
                    records.Add("point $-1 " + f[3] + " #");
                }
            }

            records.InsertRange(
                0,
                new[]
                {
                    "400 " + records.Count + " 1 0 ",
                    "16 Autodesk AutoCAD 20 ASM 226.0.0.65535 NT 0 ",
                    "25.4 1e-06 1e-10 ",
                }
            );
            var groups = new List<DxfTypedValue>
            {
                new DxfTypedValue(100, "AcDbModelerGeometry"),
                new DxfTypedValue(70, "1"),
            };
            groups.AddRange(DxfUnknownEntity.SatGroups(records).Select(g => new DxfTypedValue(g.Key, g.Value)));
            return new DxfUnknownEntity(DxfFile.Detached("3DSOLID", groups.ToArray()));
        }

        private const string Plane = "plane-surface $-1 0 0 0 0 0 1 1 0 0 forward_v I I I I #";

        // A flat spline surface of count points each way, 0 to count - 1.
        private static string Flat(int count)
        {
            string knots = string.Join(" ", Enumerable.Range(0, count).Select(i => i + " 1"));
            var points = new StringBuilder();

            for (int j = 0; j < count; j++)
            {
                for (int i = 0; i < count; i++)
                {
                    points.Append(i).Append(' ').Append(j).Append(" 0 ");
                }
            }

            return "spline-surface $-1 forward { exactsur nubs 1 1 open open none none "
                + count
                + " "
                + count
                + " "
                + knots
                + " "
                + knots
                + " "
                + points
                + "0 0 0 0 0 0 0 } I I I I #";
        }

        [Theory]
        [InlineData("helix_int_cur 22600", "0 0 1 null_surface null_surface nullbs nullbs")]
        // R2007 gives no number after the name, and R2004 another name and no axis.
        [InlineData("helix_int_cur", "0 0 1 null_surface null_surface nullbs nullbs")]
        [InlineData("helixintcur", "")]
        public void The_edge_of_a_spring_is_a_helix_given_by_its_numbers(string name, string sides)
        {
            string Helix =
                "intcurve-curve $-1 forward { "
                + name
                + " F 0 F 18.849555921538759 100 0 0 20 0 0 0 20 0 0 0 10 0 "
                + sides
                + " I I } I I #";

            DxfWireframe wires = Solid(new[] { new[] { Plane, Helix, "120 0 0", "120 0 30" } })
                .GetWireframe(8, Tolerance.Default);

            DxfCurve edge = Assert.Single(wires.Edges);
            Assert.Empty(wires.Skipped);
            Assert.True(edge.StartPoint.DistanceTo(new GeoPoint3(120, 0, 0)) < 1E-9);
            Assert.True(edge.EndPoint.DistanceTo(new GeoPoint3(120, 0, 30)) < 1E-9);
            Assert.Equal(Math.Sqrt(Math.Pow(120 * Math.PI, 2) + 900), Length(edge), 4);
            var half = new GeoPoint3(80, 0, 15);
            Assert.True(edge.GetClosestPointTo(half, false).DistanceTo(half) < 1E-5);
        }

        // A reference is a few bytes and names a spline of any size: 1 000 faces of one of 90 000 points are 90 million.
        [Fact]
        public void A_body_that_names_one_big_spline_over_and_over_is_read_so_far_and_the_rest_told()
        {
            var faces = Enumerable
                .Range(0, 1000)
                .Select(i => new[] { i == 0 ? Flat(300) : "spline-surface $-1 forward { ref 0 } I I I I #" })
                .ToList();

            DxfWireframe wires = Solid(faces).GetWireframe(0, Tolerance.Default);

            KeyValuePair<string, int> skipped = Assert.Single(wires.Skipped);
            Assert.Equal("spline-surface", skipped.Key);
            Assert.InRange(skipped.Value, 940, 950);
        }

        [Fact]
        public void A_face_its_edges_do_not_lie_on_is_told_and_keeps_them()
        {
            // 3 000 points a long way off the surface, each looked for in vain.
            string knots = string.Join(" ", Enumerable.Range(0, 3000).Select(i => i + " 1"));
            string points = string.Join(" ", Enumerable.Range(0, 3000).Select(i => i + " " + 50 * (i % 2) + " 500"));
            string away =
                "intcurve-curve $-1 forward { exactcur nubs 1 open 3000 "
                + knots
                + " "
                + points
                + " 0 null_surface } I I #";

            DxfWireframe wires = Solid(
                    new[]
                    {
                        new[] { Flat(4), away, "0 0 500", "2999 50 500" },
                        new[] { "sphere-surface $-1 0 0 0 5 1 0 0 0 0 1 forward_v I I I I #" },
                    }
                )
                .GetWireframe(8, Tolerance.Default);

            Assert.Equal("face", Assert.Single(wires.Skipped).Key);
            Assert.Single(wires.Edges);
            Assert.Equal(15, wires.Isolines.Count);
        }

        // Where the two boxes differ, and by how much at most: AutoCAD bounds a torus cut in two by the whole torus, and a
        // lofted spline face a little more tightly than its control points.
        private static double Past(string shape) => shape == "loft" || shape == "loftsurf" ? 0.18 : 1E-2;

        private static double Short(string shape) =>
            shape == "slicedtorus" ? 34.0
            : shape == "loftslice" ? 0.04
            : 1E-2;

        [Theory]
        [InlineData("s", "s_07.dxf")]
        [InlineData("s", "s_18.dwg")]
        [InlineData("c", "c_07.dxf")]
        [InlineData("m", "m_07.dxf")]
        [InlineData("x", "x_18.dxf")]
        public void The_extents_are_AutoCAD_s(string set, string file)
        {
            DxfDatabase database = Open(file);
            var wrong = new List<string>();

            foreach (Shape shape in Shapes(set, file))
            {
                GeoAabb3 box = Entity(database, shape.Handle).GetWireframe(0, Tolerance.Default).Extents.Value;
                double[] ours = { box.Min.X, box.Min.Y, box.Min.Z, -box.Max.X, -box.Max.Y, -box.Max.Z };
                GeoAabb3 theirs = shape.Extents;
                double[] autocad =
                {
                    theirs.Min.X,
                    theirs.Min.Y,
                    theirs.Min.Z,
                    -theirs.Max.X,
                    -theirs.Max.Y,
                    -theirs.Max.Z,
                };

                for (int i = 0; i < 6; i++)
                {
                    // Each side as a least, the greatest ones turned over: positive where ours reaches past AutoCAD's.
                    double past = autocad[i] - ours[i];

                    if (past > Past(shape.Name) || -past > Short(shape.Name))
                    {
                        wrong.Add(
                            shape.Name + ": " + box.Min + " " + box.Max + " for " + theirs.Min + " " + theirs.Max
                        );
                        break;
                    }
                }
            }

            Assert.Empty(wrong);
        }

        [Theory]
        [InlineData("box", 12, 240.0)]
        [InlineData("cylinder", 2, 125.66370614359172)]
        [InlineData("sphere", 0, 0.0)]
        [InlineData("torus", 0, 0.0)]
        [InlineData("region", 1, 125.66370614359172)]
        public void Each_edge_is_given_once(string name, int count, double length)
        {
            DxfWireframe wires = Named(Open("s_07.dxf"), "s", name).GetWireframe(4, Tolerance.Default);

            Assert.Equal(count, wires.Edges.Count);
            Assert.Equal(length, wires.Edges.Sum(Length), 6);
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(4, 7)]
        [InlineData(8, 15)]
        public void A_sphere_has_as_many_meridians_as_ISOLINES_and_parallels_by_three_eighths_of_it(
            int isolines,
            int count
        )
        {
            DxfWireframe wires = Named(Open("s_07.dxf"), "s", "sphere").GetWireframe(isolines, Tolerance.Default);

            Assert.Equal(count, wires.Isolines.Count);
        }

        [Fact]
        public void A_surface_is_drawn_by_its_own_U_and_V_whatever_ISOLINES_is()
        {
            DxfDatabase database = Open("s_07.dxf");
            DxfUnknownEntity surface = Named(database, "s", "nurbsplane");

            Assert.Equal(
                surface.GetWireframe(0, Tolerance.Default).Isolines.Count,
                surface.GetWireframe(64, Tolerance.Default).Isolines.Count
            );
            Assert.NotEmpty(surface.GetWireframe(0, Tolerance.Default).Isolines);
        }

        // AutoCAD 2000 wrote no approximation of the surface; the curve and the line it is swept along give it. AutoCAD 2021
        // draws the same 12 isolines and AREA says 1866.31341.
        [Fact]
        public void A_surface_AutoCAD_2000_saved_without_its_spline_is_swept_again()
        {
            DxfUnknownEntity surface = Named(Open("s_00.dxf"), "s", "extsurf");

            DxfWireframe wires = surface.GetWireframe(8, Tolerance.Default);

            Assert.Empty(wires.Skipped);
            var wrong = new List<string>();
            Match("extsurf", Expected("s").Single(s => s.Name == "extsurf").Isolines, wires.Isolines, wrong);
            Assert.Empty(wrong);
            Assert.Equal(4, wires.Edges.Count);

            double area = surface
                .GetTriangles(0.002, Tolerance.Default)
                .Sum(t => t.A.GetVectorTo(t.B).CrossProduct(t.A.GetVectorTo(t.C)).Length / 2.0);
            Assert.InRange(area, 1866.31341 * 0.998, 1866.31341 * 1.002);
        }

        [Fact]
        public void Only_an_entity_of_ACIS_data_has_a_wireframe()
        {
            var line = new DxfUnknownEntity(DxfFile.Detached("MESH", new DxfTypedValue[0]));

            Assert.Null(line.GetWireframe(4, Tolerance.Default));
        }

        [Fact]
        public void A_solid_with_no_data_tells_so()
        {
            var solid = new DxfUnknownEntity(DxfFile.Detached("3DSOLID", new DxfTypedValue[0]));

            DxfWireframe wires = solid.GetWireframe(4, Tolerance.Default);

            Assert.Equal("ACIS data", Assert.Single(wires.Skipped).Key);
            Assert.Empty(wires.Edges);
            Assert.Null(wires.Extents);
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(2048)]
        public void ISOLINES_out_of_range_is_refused(int isolines)
        {
            var solid = new DxfUnknownEntity(DxfFile.Detached("3DSOLID", new DxfTypedValue[0]));

            Assert.Throws<ArgumentOutOfRangeException>(() => solid.GetWireframe(isolines, Tolerance.Default));
        }

        // Lines of the DXF with a number of the ACIS data turned into another, or cut short: whatever is left is read or told.
        [Theory]
        [InlineData("s_07.dxf")]
        [InlineData("s_18.dxf")]
        public void Broken_data_never_throws(string file)
        {
            byte[] good = Resource(file + ".gz");
            var random = new Random(4);

            for (int round = 0; round < 12; round++)
            {
                byte[] bad = (byte[])good.Clone();
                string text = Encoding.GetEncoding(28591).GetString(bad);
                int from = text.IndexOf("AcDbModelerGeometry", StringComparison.Ordinal);
                Assert.True(from > 0);
                int sab = text.IndexOf("ACDSDATA", StringComparison.Ordinal);

                // Digits after the first solid are changed here and there: counts, pointers and coordinates alike.
                for (int hit = 0; hit < 40 + 40 * round; hit++)
                {
                    int at =
                        sab > 0 && random.Next(2) == 0 ? random.Next(sab, bad.Length) : random.Next(from, bad.Length);

                    if (bad[at] >= '0' && bad[at] <= '9')
                    {
                        bad[at] = (byte)('0' + random.Next(10));
                    }
                }

                DxfDatabase database;

                try
                {
                    database = DxfDatabase.Open(new MemoryStream(bad));
                }
                catch (Exception e) when (e is FormatException || e is InvalidDataException)
                {
                    continue;
                }

                foreach (DxfUnknownEntity entity in database.ModelSpace.OfType<DxfUnknownEntity>())
                {
                    entity.GetWireframe(8, Tolerance.Default);
                }
            }
        }
    }
}
