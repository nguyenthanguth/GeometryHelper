using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Export;
using GeometryHelper.Geometry;
using GeometryHelper.UnitTest.Dwg;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The faces of solids, a region and surfaces AutoCAD 2021 made and saved as DXF of R2010 (SAT) and R2018 (SAB), against
    /// what its EXPLODE and AREA give for the same entities.
    /// </summary>
    public class DxfBodyFaceTests
    {
        private static DxfDatabase Open(string name)
        {
            var assembly = typeof(DxfBodyFaceTests).Assembly;
            string found = assembly
                .GetManifestResourceNames()
                .Single(n => n.EndsWith(".Dxf.Data.Faces." + name + ".gz", StringComparison.Ordinal));

            using (Stream packed = assembly.GetManifestResourceStream(found))
            using (var unpack = new GZipStream(packed, CompressionMode.Decompress))
            {
                var copy = new MemoryStream();
                unpack.CopyTo(copy);
                copy.Position = 0;
                return DxfDatabase.Open(copy);
            }
        }

        private static DxfBodyFaces Faces(string file, string layer) =>
            Open(file)
                .ModelSpace.OfType<DxfUnknownEntity>()
                .Single(e => e.Layer == layer)
                .GetBodyFaces(Tolerance.Default);

        private static List<GeoPoint3> Ring(IReadOnlyList<DxfCurve> loop)
        {
            var points = new List<GeoPoint3>();

            foreach (DxfCurve curve in loop)
            {
                for (int i = 0; i < 2000; i++)
                {
                    double at = curve.StartParam + (curve.EndParam - curve.StartParam) * i / 2000.0;
                    points.Add(curve.GetPointAtParameter(at));
                }
            }

            return points;
        }

        // The area of a flat face, positive where its loops run counter-clockwise about the side it faces and its holes the
        // other way.
        private static double FlatArea(DxfBodyFace face)
        {
            GeoVector3 outward = face.IsReversed ? face.Axis.Multiply(-1.0) : face.Axis;
            double twice = 0.0;

            foreach (IReadOnlyList<DxfCurve> loop in face.Loops)
            {
                List<GeoPoint3> ring = Ring(loop);

                for (int i = 1; i + 1 < ring.Count; i++)
                {
                    twice += ring[0]
                        .GetVectorTo(ring[i])
                        .CrossProduct(ring[0].GetVectorTo(ring[i + 1]))
                        .DotProduct(outward);
                }
            }

            return twice / 2.0;
        }

        private static string Kinds(DxfBodyFaces faces) =>
            string.Join(" ", faces.Faces.GroupBy(f => f.Kind).OrderBy(g => g.Key).Select(g => g.Key + "x" + g.Count()));

        public static IEnumerable<object[]> Bodies()
        {
            // The layer, the kinds of its faces and the areas of its flat faces as AutoCAD's EXPLODE gives them.
            var bodies = new[]
            {
                new object[] { "box", "Planex6", new[] { 200.0, 200, 300, 600, 300, 600 } },
                new object[] { "wedge", "Planex5", new[] { 632.45553203, 600, 200, 150, 150 } },
                new object[] { "cyl", "Planex2 Cylinderx1", new[] { 78.53981634, 78.53981634 } },
                new object[] { "cone", "Planex1 Conex1", new[] { 78.53981634 } },
                new object[] { "frustum", "Planex2 Conex1", new[] { 78.53981634, 12.56637061 } },
                new object[] { "ellcyl", "Planex2 Cylinderx1", new[] { 56.54866776, 56.54866776 } },
                new object[] { "sphere", "Spherex1", new double[0] },
                new object[] { "torus", "Torusx1", new double[0] },
                new object[]
                {
                    "pyramid",
                    "Planex5",
                    new[] { 256.0, 248.38679514, 248.38679514, 248.38679514, 248.38679514 },
                },
                new object[] { "exspl", "Planex2 Splinex1", new[] { 304.13229006, 304.13229006 } },
                new object[] { "exline", "Planex6", new[] { 200.0, 100, 200, 100, 200, 200 } },
                new object[] { "rev", "Planex2 Cylinderx2", new[] { 235.61944902, 235.61944902 } },
                new object[] { "rev90", "Planex4 Cylinderx2", new[] { 58.90486225, 58.90486225, 100, 100 } },
                new object[] { "sweep", "Planex2 Torusx1", new[] { 12.56637061, 12.56637061 } },
                new object[] { "loft", "Planex2 Conex1", new[] { 50.26548246, 201.06192983 } },
                new object[] { "bool", "Planex6 Cylinderx1", new[] { 349.73451754, 349.73451754, 200, 200, 200, 200 } },
                new object[]
                {
                    "fillet",
                    "Planex6 Cylinderx1",
                    new[] { 170, 398.06858347, 398.06858347, 170, 200, 200.0 },
                },
                new object[] { "chamfer", "Planex7", new[] { 42.42640687, 170, 395.5, 395.5, 170, 200, 200.0 } },
                new object[] { "region", "Planex1", new[] { 165.22689823 } },
            };

            foreach (string file in new[] { "solids_2010.dxf", "solids_2018.dxf" })
            {
                foreach (object[] body in bodies)
                {
                    yield return new[] { file, body[0], body[1], body[2] };
                }
            }
        }

        [Theory]
        [MemberData(nameof(Bodies))]
        public void TheFacesAreThoseAutoCadExplodesTheBodyInto(string file, string layer, string kinds, double[] flat)
        {
            DxfBodyFaces faces = Faces(file, layer);

            Assert.Empty(faces.Skipped);
            Assert.Equal(kinds, Kinds(faces));
            double[] ours = faces
                .Faces.Where(f => f.Kind == DxfSurfaceKind.Plane)
                .Select(FlatArea)
                .OrderBy(a => a)
                .ToArray();
            double[] theirs = flat.OrderBy(a => a).ToArray();
            Assert.Equal(theirs.Length, ours.Length);

            for (int i = 0; i < ours.Length; i++)
            {
                Assert.Equal(theirs[i], ours[i], 3);
            }
        }

        [Fact]
        public void TheNumbersOfTheSurfacesAreThoseTheSolidsWereMadeWith()
        {
            DxfBodyFace Curved(string layer) =>
                Faces("solids_2018.dxf", layer).Faces.First(f => f.Kind != DxfSurfaceKind.Plane);

            DxfBodyFace cylinder = Curved("cyl");
            Assert.Equal(5.0, cylinder.Radius, 9);
            Assert.Equal(5.0, cylinder.MinorRadius, 9);
            Assert.Equal(80.0, cylinder.Origin.X, 9);
            Assert.Equal(1.0, Math.Abs(cylinder.Axis.Z), 9);
            Assert.False(cylinder.IsReversed);

            DxfBodyFace cone = Curved("cone");
            // AutoCAD places the surface half way up: the radius there is 2.5, at the base 5, at the point nought.
            Assert.Equal(15.0, cone.Origin.Z, 9);
            Assert.Equal(2.5, cone.Radius, 9);
            Assert.Equal(5.0, cone.Radius - 15.0 * cone.Axis.Z * Math.Tan(cone.HalfAngle), 9);
            Assert.Equal(-Math.Atan(5.0 / 30.0), cone.HalfAngle * cone.Axis.Z, 9);

            DxfBodyFace sphere = Curved("sphere");
            Assert.Equal(8.0, sphere.Radius, 9);
            Assert.Equal(160.0, sphere.Origin.X, 9);
            Assert.False(sphere.IsReversed);
            Assert.Empty(sphere.Loops);

            DxfBodyFace torus = Curved("torus");
            Assert.Equal(10.0, torus.Radius, 9);
            Assert.Equal(2.0, torus.MinorRadius, 9);
            Assert.Equal(190.0, torus.Origin.X, 9);

            // The wall of a hole faces its axis.
            Assert.True(Curved("bool").IsReversed);
            Assert.Equal(4.0, Curved("bool").Radius, 9);

            DxfNurbsSurface spline = Curved("exspl").Spline;
            Assert.Equal(spline.ControlPoints.Count, spline.CountU * spline.CountV);
            Assert.Equal(spline.KnotsU.Count, spline.CountU + spline.DegreeU + 1);
            Assert.Equal(spline.KnotsV.Count, spline.CountV + spline.DegreeV + 1);
        }

        public static IEnumerable<object[]> FlatSolids()
        {
            // The layer and the areas of the regions AutoCAD's EXPLODE gives, in its order.
            var solids = new[]
            {
                new object[] { "box", new[] { 200.0, 200, 300, 600, 300, 600 } },
                new object[] { "wedge", new[] { 632.45553203, 600, 200, 150, 150 } },
                new object[] { "pyramid", new[] { 256.0, 248.38679514, 248.38679514, 248.38679514, 248.38679514 } },
                new object[] { "exline", new[] { 200.0, 100, 200, 100, 200, 200 } },
                new object[] { "chamfer", new[] { 42.42640687, 170, 395.5, 395.5, 170, 200, 200.0 } },
            };

            foreach (string file in new[] { "solids_2010.dxf", "solids_2018.dxf" })
            {
                foreach (object[] solid in solids)
                {
                    yield return new[] { file, solid[0], solid[1] };
                }
            }
        }

        private static DxfUnknownEntity Solid(DxfDatabase database, string layer) =>
            database.ModelSpace.OfType<DxfUnknownEntity>().Single(e => e.Layer == layer);

        [Theory]
        [MemberData(nameof(FlatSolids))]
        public void ASolidOfFlatFacesExplodesIntoAutoCadsRegions(string file, string layer, double[] areas)
        {
            DxfDatabase database = Open(file);
            IReadOnlyList<DxfEntity> parts = Solid(database, layer).Explode();

            Assert.Equal(areas.Length, parts.Count);
            var saved = new MemoryStream();

            foreach (DxfEntity part in parts)
            {
                database.ModelSpace.AppendEntity(part);
            }

            database.Save(saved);
            DxfDatabase again = DxfDatabase.Open(new MemoryStream(saved.ToArray()));
            var regions = again
                .ModelSpace.OfType<DxfUnknownEntity>()
                .Where(e => e.DxfName == "REGION" && e.Layer == layer)
                .ToList();
            Assert.Equal(areas.Length, regions.Count);

            for (int i = 0; i < areas.Length; i++)
            {
                DxfRegionShape shape = regions[i].GetRegionShape();
                Assert.Equal(areas[i], shape.Area, 6);
                DxfBodyFaces faces = regions[i].GetBodyFaces(Tolerance.Default);
                Assert.Empty(faces.Skipped);
                Assert.Equal(areas[i], FlatArea(Assert.Single(faces.Faces)), 3);
            }
        }

        public static IEnumerable<object[]> CurvedSolids()
        {
            // The layer and the parts AutoCAD's EXPLODE gives, in its order: S a SURFACE, R a REGION, each with its area.
            var solids = new[]
            {
                new object[] { "cyl", "S 942.47779608 R 78.53981634 R 78.53981634" },
                new object[] { "cone", "S 477.73905197 R 78.53981634" },
                new object[] { "sphere", "S 804.24771932" },
                new object[] { "torus", "S 789.56835209" },
                new object[] { "exspl", "S 628.78878764 R 304.13229006 R 304.13229006" },
                new object[] { "loft", "R 50.26548246 R 201.06192983 S 1140.98216416" },
                new object[] { "rev90", "S 314.15926536 R 58.90486225 S 157.07963268 R 58.90486225 R 100 R 100" },
            };

            foreach (string file in new[] { "solids_2010.dxf", "solids_2018.dxf" })
            {
                foreach (object[] solid in solids)
                {
                    yield return new[] { file, solid[0], solid[1] };
                }
            }
        }

        [Theory]
        [MemberData(nameof(CurvedSolids))]
        public void ASolidOfCurvedFacesExplodesIntoSurfacesAndRegions(string file, string layer, string expected)
        {
            DxfDatabase database = Open(file);
            IReadOnlyList<DxfEntity> parts = Solid(database, layer).Explode();

            foreach (DxfEntity part in parts)
            {
                database.ModelSpace.AppendEntity(part);
            }

            var saved = new MemoryStream();
            database.Save(saved);
            DxfDatabase again = DxfDatabase.Open(new MemoryStream(saved.ToArray()));
            var made = again
                .ModelSpace.OfType<DxfUnknownEntity>()
                .Where(e => e.Layer == layer && (e.DxfName == "SURFACE" || e.DxfName == "REGION"))
                .ToList();
            string[] words = expected.Split(' ');
            Assert.Equal(words.Length / 2, made.Count);

            for (int i = 0; i < made.Count; i++)
            {
                Assert.Equal(words[2 * i] == "S" ? "SURFACE" : "REGION", made[i].DxfName);
                Measure(made[i].GetTriangles(0.002, Tolerance.Default), out double area, out _);
                Assert.True(Numbers.TryRead(words[2 * i + 1], out double theirs));
                Assert.InRange(area, theirs * 0.998, theirs * 1.002);
            }
        }

        // The layer, the area and the volume of AutoCAD's MASSPROP.
        private static readonly object[][] Solids =
        {
            new object[] { "box", 2200.0, 6000.0 },
            new object[] { "wedge", 1732.45553203, 3000.0 },
            new object[] { "cyl", 1099.55742876, 2356.1945 },
            new object[] { "cone", 556.27886831, 785.3982 },
            new object[] { "frustum", 754.13111079, 1225.2211 },
            new object[] { "ellcyl", 694.40422876, 1130.9734 },
            new object[] { "sphere", 804.24771932, 2144.6606 },
            new object[] { "torus", 789.56835209, 789.5684 },
            new object[] { "pyramid", 1249.54718056, 2560.0 },
            new object[] { "exspl", 1237.05336777, 3041.3240 },
            new object[] { "exline", 1000.0, 2000.0 },
            new object[] { "rev", 2356.19449019, 4712.3890 },
            new object[] { "rev90", 789.04862255, 1178.0972 },
            new object[] { "sweep", 419.91691727, 394.7842 },
            new object[] { "loft", 1392.30957644, 3518.5838 },
            new object[] { "bool", 1750.79644737, 3497.3452 },
            new object[] { "fillet", 1583.26105675, 3980.6858 },
            new object[] { "chamfer", 1573.42640687, 3955.0 },
        };

        public static IEnumerable<object[]> ClosedSolids() =>
            from file in new[] { "solids_2010.dxf", "solids_2018.dxf" }
            from solid in Solids
            select new[] { file, solid[0], solid[1], solid[2] };

        private static void AssertClosed(GeoTriangle3[] triangles)
        {
            var edges = new Dictionary<(GeoPoint3, GeoPoint3), int>();

            foreach (GeoTriangle3 t in triangles)
            {
                foreach ((GeoPoint3 a, GeoPoint3 b) in new[] { (t.A, t.B), (t.B, t.C), (t.C, t.A) })
                {
                    edges.TryGetValue((a, b), out int count);
                    edges[(a, b)] = count + 1;
                }
            }

            var open = edges.Where(e => e.Value != 1 || !edges.ContainsKey((e.Key.Item2, e.Key.Item1))).ToList();
            Assert.Empty(open);
        }

        private static void Measure(GeoTriangle3[] triangles, out double area, out double volume)
        {
            area = 0.0;
            volume = 0.0;
            GeoPoint3 at = triangles[0].A;

            foreach (GeoTriangle3 t in triangles)
            {
                GeoVector3 a = at.GetVectorTo(t.A);
                GeoVector3 b = at.GetVectorTo(t.B);
                GeoVector3 c = at.GetVectorTo(t.C);
                area += t.A.GetVectorTo(t.B).CrossProduct(t.A.GetVectorTo(t.C)).Length / 2.0;
                volume += a.DotProduct(b.CrossProduct(c)) / 6.0;
            }
        }

        [Theory]
        [MemberData(nameof(ClosedSolids))]
        public void TheTrianglesCloseAndFillWhatMassPropGives(string file, string layer, double area, double volume)
        {
            DxfUnknownEntity solid = Solid(Open(file), layer);
            GeoTriangle3[] triangles = solid.GetTriangles(0.005, Tolerance.Default);

            AssertClosed(triangles);
            Measure(triangles, out double ours, out double held);
            // Chords within 0.005 of the surface take less than the area times 0.005 off the volume.
            Assert.InRange(held, volume - area * 0.006, volume + area * 0.006);
            Assert.InRange(ours, area * 0.995, area * 1.005);
        }

        [Theory]
        [InlineData("sphere")]
        [InlineData("fillet")]
        [InlineData("exspl")]
        public void AMirroredSolidStillHasItsTrianglesOutwards(string layer)
        {
            DxfUnknownEntity solid = Solid(Open("solids_2018.dxf"), layer);
            Measure(solid.GetTriangles(0.01, Tolerance.Default), out _, out double before);
            solid.TransformBy(GeoTransform3.Mirror(new GeoPlane3(new GeoPoint3(1, 2, 3), new GeoVector3(1, 0, 0))));
            GeoTriangle3[] triangles = solid.GetTriangles(0.01, Tolerance.Default);

            AssertClosed(triangles);
            Measure(triangles, out _, out double after);
            Assert.Equal(before, after, 6);
            Assert.All(solid.GetBodyFaces(Tolerance.Default).Faces.Where(f => f.Kind == DxfSurfaceKind.Plane), f =>
                Assert.True(FlatArea(f) > 0.0)
            );
        }

        [Fact]
        public void AStlFileHoldsTheTriangles()
        {
            GeoTriangle3[] triangles = Solid(Open("solids_2010.dxf"), "box").GetTriangles(0.01, Tolerance.Default);
            var writer = new StlWriter().Add(triangles);

            Assert.Equal(12, writer.Count);
            Assert.Equal(84 + 50 * 12, writer.ToBytes().Length);
            string text = writer.ToString();
            Assert.StartsWith("solid ", text);
            Assert.Equal(36, text.Split('\n').Count(l => l.Contains("vertex")));
        }

        // Two sweeps and a loft of AutoCAD whose SAB of 2018 holds tolerant edges, vertices and coedges with their curves:
        // saved as 2010, AutoCAD's SAVEAS keeps them all.
        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1021")]
        [InlineData("AC1018")]
        public void TolerantSweptBodiesGoToAnEarlierVersion(string version)
        {
            DxfDatabase database = Open("tolerant_2018.dxf");
            var expected = database
                .ModelSpace.OfType<DxfUnknownEntity>()
                .Select(e => e.DxfName)
                .OrderBy(n => n)
                .ToList();
            var saved = new MemoryStream();
            DwgWriter.Write(database, saved, version);

            DxfDatabase again = DwgReader.Open(new MemoryStream(saved.ToArray()));
            var bodies = again.ModelSpace.OfType<DxfUnknownEntity>().ToList();

            Assert.Equal(expected, bodies.Select(e => e.DxfName).OrderBy(n => n));
            Assert.All(bodies, e => Assert.NotEmpty(e.GetBodyFaces(Tolerance.Default).Faces));
        }

        // Back up from R2010, each tolerant coedge ends in the curve it runs along, of none, as AutoCAD 2021's SAVEAS writes
        // it: without it AutoCAD gives the sweep and the loft no area and drops the solid. From R2007 and R2004 the splines
        // have no form in R2018, and the bodies are left out by name.
        [Fact]
        public void TolerantBodiesGoneToR2010ComeUpAgainWithTheirCoedgesEnded()
        {
            var down = new MemoryStream();
            DwgWriter.Write(Open("tolerant_2018.dxf"), down, "AC1024");
            var up = new MemoryStream();
            DwgWriter.Write(DwgReader.Open(new MemoryStream(down.ToArray())), up, "AC1032");

            var coedges = new List<string>();

            foreach (
                DxfUnknownEntity body in DwgReader
                    .Open(new MemoryStream(up.ToArray()))
                    .ModelSpace.OfType<DxfUnknownEntity>()
            )
            {
                string sat = DwgSat.ToSat(body.StoredSab(), AcisFormat.For("AC1032"), false);
                coedges.AddRange(
                    sat.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries)
                        .Where(line => line.StartsWith("tcoedge-coedge ", StringComparison.Ordinal))
                );
            }

            Assert.NotEmpty(coedges);
            Assert.All(coedges, line => Assert.EndsWith(" 0 null_curve #", line.TrimEnd()));
        }

        // Bodies of the wireframe tests' drawings that cut through a pole or a seam: a sphere cut by a plane, a cone to its
        // apex, a sphere with a part taken off, and a loft whose seam meets a closed spline between its ends.
        [Theory]
        [InlineData("Wireframe", "c_07.dxf", "178")]
        [InlineData("Wireframe", "m_07.dxf", "19F")]
        [InlineData("Wireframe", "s_07.dxf", "167")]
        public void ABodyWithAPoleOrAClosedEdgeHasClosedTriangles(string folder, string file, string handle)
        {
            Assert.NotNull(folder);
            var assembly = typeof(DxfBodyFaceTests).Assembly;
            string found = assembly
                .GetManifestResourceNames()
                .Single(n => n.EndsWith(".Dxf.Data." + folder + "." + file + ".gz", StringComparison.Ordinal));

            using (var unpack = new GZipStream(assembly.GetManifestResourceStream(found), CompressionMode.Decompress))
            {
                var copy = new MemoryStream();
                unpack.CopyTo(copy);
                copy.Position = 0;
                DxfUnknownEntity solid = DxfDatabase
                    .Open(copy)
                    .ModelSpace.OfType<DxfUnknownEntity>()
                    .Single(e => e.Handle == handle);
                GeoTriangle3[] triangles = solid.GetTriangles(0.01, Tolerance.Default);

                AssertClosed(triangles);
                Measure(triangles, out _, out double volume);
                Assert.True(volume > 0.0);
            }
        }

        // The review's own bodies, whose meshes closed on a wrong shape or were refused: a box, a cylinder and a sphere on its
        // corner, tori cut by a plane and a box, a cone sliced beside its axis. AutoCAD's MASSPROP of each.
        [Theory]
        [InlineData("ubcs", 2636.106096521, 7346.8434)]
        [InlineData("bto", 2268.2165120585, 2212.7123)]
        [InlineData("sltz", 1075.7223956972, 1258.1530)]
        [InlineData("sltx", 810.3935611923, 1121.5506)]
        [InlineData("torf", 1075.7223956972, 1258.1530)]
        [InlineData("slpar", 1135.3359978, 2397.2594)]
        public void ACutSphereTorusOrConeIsMeshedAsMassPropMeasuresIt(string layer, double area, double volume)
        {
            GeoTriangle3[] triangles = Solid(Open("review_2018.dxf"), layer).GetTriangles(0.005, Tolerance.Default);

            AssertClosed(triangles);
            Measure(triangles, out double ours, out double held);
            Assert.InRange(held, volume - area * 0.006, volume + area * 0.006);
            Assert.InRange(ours, area * 0.995, area * 1.005);
        }

        // Bodies of the library's test drawings, AutoCAD's MASSPROP of each: a window cut across the seam of a cylinder, lemon
        // tori cut by a plane.
        [Theory]
        [InlineData("c_07.dxf", "170", 10621.3423280392, 73440.29)]
        [InlineData("x_18.dxf", "193", 699.8625686049, 1418.2394)]
        [InlineData("x_18.dxf", "19B", 546.2808126293, 994.651)]
        public void ABodyCutAcrossASeamOrALemonTorusIsMeshedAsMassPropMeasuresIt(
            string file,
            string handle,
            double area,
            double volume
        )
        {
            GeoTriangle3[] triangles = Wireframe(file, handle).GetTriangles(0.005, Tolerance.Default);

            AssertClosed(triangles);
            Measure(triangles, out double ours, out double held);
            Assert.InRange(held, volume - area * 0.006, volume + area * 0.006);
            Assert.InRange(ours, area * 0.995, area * 1.005);
        }

        // A plate with 400 holes: its two faces with a loop a hole are cut into ears by bridges that meet in corners.
        [Fact]
        public void APlateOfFourHundredHolesHasClosedTriangles()
        {
            DxfUnknownEntity plate = DwgReader
                .Open(new MemoryStream(DwgAnswerKey.Dwg("acisbig_AC1032")))
                .ModelSpace.OfType<DxfUnknownEntity>()
                .Single(e => e.Handle == "78");
            GeoTriangle3[] triangles = plate.GetTriangles(0.05, Tolerance.Default);

            AssertClosed(triangles);
            Measure(triangles, out _, out double held);
            // AutoCAD's MASSPROP gives 1 398 938.0702.
            Assert.InRange(held, 1398938.07 - 396318.58 * 0.05, 1398938.07 + 396318.58 * 0.05);
        }

        // The ears of a face with 400 holes are cut as a fan from one corner: turning it into a strip takes as many turns as
        // the square of its triangles, and a limit of 20 times them left 2 500 slivers on each hole's wall, split until they
        // lay on it: 1 048 012 triangles in 13 s.
        [Fact]
        public void APlateOfFourHundredHolesAtOneHundredthOfAMillimetre_IsNotCutIntoSlivers()
        {
            DxfUnknownEntity plate = DwgReader
                .Open(new MemoryStream(DwgAnswerKey.Dwg("acisbig_AC1032")))
                .ModelSpace.OfType<DxfUnknownEntity>()
                .Single(e => e.Handle == "78");
            GeoTriangle3[] triangles = plate.GetTriangles(0.01, Tolerance.Default);

            Assert.InRange(triangles.Length, 40_000, 100_000);
            AssertClosed(triangles);
            Measure(triangles, out _, out double held);
            Assert.InRange(held, 1398938.07 - 396318.58 * 0.01, 1398938.07 + 396318.58 * 0.01);
        }

        // A closed spline extruded 10 up, saved as R2000: ACIS 4.00 holds the wall as the sum of the spline and a line
        // (sumsur), with no surface of its own. AutoCAD's AREA is 1 237.05337, MASSPROP's volume 3 041.3240.
        [Fact]
        public void ASolidOfR2000ExtrudedFromASpline_IsExplodedAndCutIntoTriangles()
        {
            DxfUnknownEntity solid = Open("splinesum_2000.dxf")
                .ModelSpace.OfType<DxfUnknownEntity>()
                .Single(e => e.DxfName == "3DSOLID");
            GeoTriangle3[] triangles = solid.GetTriangles(0.002, Tolerance.Default);

            AssertClosed(triangles);
            Measure(triangles, out double area, out double volume);
            Assert.InRange(area, 1237.05337 * 0.998, 1237.05337 * 1.002);
            Assert.InRange(volume, 3041.324 * 0.998, 3041.324 * 1.002);
            Assert.Equal(3, solid.Explode().Count);
        }

        // A sphere of radius 15 turned into a surface of splines (CONVTONURBS): its face runs along its seam alone, both
        // ways. AutoCAD's AREA is 2 827.4334, four pi by the square of 15.
        [Fact]
        public void ASurfaceOfSplinesClosedWithItsSeamForALoop_IsCutIntoTriangles()
        {
            DxfUnknownEntity surface = Open("nurbssphere_2000.dxf")
                .ModelSpace.OfType<DxfUnknownEntity>()
                .Single(e => e.DxfName.Contains("SURFACE"));
            GeoTriangle3[] triangles = surface.GetTriangles(0.01, Tolerance.Default);

            AssertClosed(triangles);
            Measure(triangles, out double area, out double volume);
            Assert.InRange(area, 2827.4334 * 0.995, 2827.4334 * 1.002);
            Assert.InRange(Math.Abs(volume), 14137.17 * 0.99, 14137.17 * 1.002);
        }

        // AutoCAD writes a solid of R2000 with edges run against their curves, after a shell, a fillet or a draft.
        [Theory]
        [InlineData("shb", 12, 4456.0)]
        [InlineData("fc3", 10, 2284.4247478164)]
        [InlineData("ftp", 6, 1929.1643335368)]
        public void ASolidOfR2000WithEdgesRunBackExplodesIntoItsFaces(string layer, int count, double area)
        {
            DxfDatabase database = Open("review_2000.dxf");
            IReadOnlyList<DxfEntity> parts = Solid(database, layer).Explode();

            Assert.Equal(count, parts.Count);

            foreach (DxfEntity part in parts)
            {
                database.ModelSpace.AppendEntity(part);
            }

            var saved = new MemoryStream();
            database.Save(saved);
            DxfDatabase again = DxfDatabase.Open(new MemoryStream(saved.ToArray()));
            double sum = 0.0;

            foreach (
                DxfUnknownEntity made in again
                    .ModelSpace.OfType<DxfUnknownEntity>()
                    .Where(e => e.Layer == layer && (e.DxfName == "SURFACE" || e.DxfName == "REGION"))
            )
            {
                Measure(made.GetTriangles(0.002, Tolerance.Default), out double one, out _);
                sum += one;
            }

            Assert.InRange(sum, area * 0.998, area * 1.002);
        }

        // Surfaces of splines whose parameters do not lay them flat: refused, rather than handed out as triangles off them.
        [Theory]
        [InlineData("turned_AC1032", "15E")]
        public void ASurfaceNotLaidFlatIsRefusedRatherThanMeshedOffItself(string key, string handle)
        {
            DxfUnknownEntity surface = DxfDatabase
                .Open(new MemoryStream(DwgAnswerKey.Key(key)))
                .ModelSpace.OfType<DxfUnknownEntity>()
                .Single(e => e.Handle == handle);

            Assert.Throws<NotSupportedException>(() => surface.GetTriangles(0.01, Tolerance.Default));
        }

        // AutoCAD 2021's AREA of this surface of a closed spline bounded by its seam is 2146.377; it was refused before.
        [Fact]
        public void AClosedSplineSurfaceBoundedByItsSeam_HasAutoCadsArea()
        {
            DxfUnknownEntity surface = DxfDatabase
                .Open(new MemoryStream(DwgAnswerKey.Key("surfkinds_none_AC1032")))
                .ModelSpace.OfType<DxfUnknownEntity>()
                .Single(e => e.Handle == "15C");

            Measure(surface.GetTriangles(0.002, Tolerance.Default), out double area, out _);

            Assert.InRange(area, 2146.377 * 0.998, 2146.377 * 1.002);
        }

        private static DxfUnknownEntity Wireframe(string file, string handle)
        {
            var assembly = typeof(DxfBodyFaceTests).Assembly;
            string found = assembly
                .GetManifestResourceNames()
                .Single(n => n.EndsWith(".Dxf.Data.Wireframe." + file + ".gz", StringComparison.Ordinal));

            using (var unpack = new GZipStream(assembly.GetManifestResourceStream(found), CompressionMode.Decompress))
            {
                var copy = new MemoryStream();
                unpack.CopyTo(copy);
                copy.Position = 0;
                return DxfDatabase.Open(copy).ModelSpace.OfType<DxfUnknownEntity>().Single(e => e.Handle == handle);
            }
        }
    }
}
