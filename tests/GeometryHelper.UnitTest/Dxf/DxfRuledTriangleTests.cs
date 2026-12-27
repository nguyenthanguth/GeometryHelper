using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The triangles of cylinders and cones AutoCAD 2021 cut, sliced and joined, against its STLOUT of the same solids at
    /// FACETRES 2: a straight side stays in long triangles.
    /// </summary>
    public class DxfRuledTriangleTests
    {
        private static DxfUnknownEntity Solid(string layer)
        {
            var assembly = typeof(DxfRuledTriangleTests).Assembly;
            string found = assembly
                .GetManifestResourceNames()
                .Single(n => n.EndsWith(".Dxf.Data.Faces.ruled_2018.dxf.gz", StringComparison.Ordinal));

            using (Stream packed = assembly.GetManifestResourceStream(found))
            using (var unpack = new GZipStream(packed, CompressionMode.Decompress))
            {
                var copy = new MemoryStream();
                unpack.CopyTo(copy);
                copy.Position = 0;
                return DxfDatabase.Open(copy).ModelSpace.OfType<DxfUnknownEntity>().Single(e => e.Layer == layer);
            }
        }

        [Theory]
        // The layer, the chord STLOUT cuts it by, the triangles and the volume AutoCAD writes.
        [InlineData("slant", 0.00515, 392, 784.827)]
        [InlineData("conecut", 0.0085, 226, 2412.036)]
        [InlineData("coneside", 0.01157, 292, 2857.355)]
        [InlineData("boss", 0.01319, 280, 13279.351)]
        [InlineData("half", 0.01164, 156, 8635.122)]
        public void ARuledSolid_IsCutIntoNoMoreTrianglesThanAutoCadCutsIt_AndCloses(
            string layer,
            double chord,
            int triangles,
            double volume
        )
        {
            GeoTriangle3[] made = Solid(layer).GetTriangles(chord, Tolerance.Default);

            Assert.InRange(made.Length, 4, triangles);
            Assert.Equal(volume, Volume(made), volume * 1E-3);

            // Every edge is run once each way.
            var edges = new Dictionary<(int, int), int>();
            var corners = new List<GeoPoint3>();

            int Corner(GeoPoint3 p)
            {
                int at = corners.FindIndex(q => q.DistanceTo(p) <= 1E-6);

                if (at < 0)
                {
                    at = corners.Count;
                    corners.Add(p);
                }

                return at;
            }

            foreach (GeoTriangle3 triangle in made)
            {
                int[] ids = { Corner(triangle.A), Corner(triangle.B), Corner(triangle.C) };

                for (int i = 0; i < 3; i++)
                {
                    int a = ids[i];
                    int b = ids[(i + 1) % 3];
                    var key = (Math.Min(a, b), Math.Max(a, b));
                    edges.TryGetValue(key, out int sum);
                    edges[key] = sum + (a < b ? 1 : 1000);
                }
            }

            Assert.All(edges.Values, sum => Assert.Equal(1001, sum));
        }

        private static double Volume(IEnumerable<GeoTriangle3> triangles) =>
            triangles.Sum(t =>
                t.A.X * (t.B.Y * t.C.Z - t.B.Z * t.C.Y)
                - t.A.Y * (t.B.X * t.C.Z - t.B.Z * t.C.X)
                + t.A.Z * (t.B.X * t.C.Y - t.B.Y * t.C.X)
            ) / 6.0;
    }
}
