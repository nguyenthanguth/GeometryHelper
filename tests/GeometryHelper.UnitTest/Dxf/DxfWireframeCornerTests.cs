using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The isolines of a sphere with a box added at its corner, against the wireframe AutoCAD 2021 saved of it at ISOLINES 4:
    /// where an isoline runs along an edge of the face, the part on the edge is drawn too, as a line of its own. Of two
    /// bodies written out by -WBLOCK: a box of 20 and a sphere of radius 8 on its corner at the origin, and one of radius 9 on
    /// the far corner, turned about an axis of no coordinate.
    /// </summary>
    public class DxfWireframeCornerTests
    {
        public static IEnumerable<object[]> Bodies()
        {
            yield return new object[]
            {
                0,
                new[]
                {
                    "0,0,-8 -8,0,0 0,0,8",
                    "0,0,-8 0,-8,0 0,0,8",
                    "0,0,-8 5.657,0,-5.657 8,0,0",
                    "8,0,0 5.657,0,5.657 0,0,8",
                    "0,0,-8 0,5.657,-5.657 0,8,0",
                    "0,8,0 0,5.657,5.657 0,0,8",
                    "8,0,0 5.657,5.657,0 0,8,0",
                    "0,8,0 -5.657,-5.657,0 8,0,0",
                    "0,5.657,5.657 -4,-4,5.657 5.657,0,5.657",
                    "-5.657,0,-5.657 5.657,0,-5.657 -5.657,0,-5.657",
                },
            };
            yield return new object[]
            {
                1,
                new[]
                {
                    "469.89,15.042,24.342 472.902,18.665,19.316 477.791,23.51,19.063",
                    "477.791,23.51,19.063 481.695,26.74,23.73 482.325,26.462,30.584",
                    "469.89,15.042,24.342 469.822,27.139,28.3 482.325,26.462,30.584",
                    "469.89,15.042,24.342 474.424,17.994,35.863 482.325,26.462,30.584",
                    "469.89,15.042,24.342 476.156,12.199,24.664 482.393,14.365,26.625",
                    "482.393,14.365,26.625 484.949,20.274,29.077 482.325,26.462,30.584",
                    "472.902,18.665,19.316 467.727,18.529,29.874 476.156,12.199,24.664",
                    "482.393,14.365,26.625 481.743,18.186,20.931 477.791,23.51,19.063",
                    "477.791,23.51,19.063 470.473,23.318,33.994 482.393,14.365,26.625",
                    "484.949,20.274,29.077 476.06,29.306,30.262 484.949,20.274,29.077",
                },
            };
        }

        [Theory]
        [MemberData(nameof(Bodies))]
        public void TheIsolinesOfASphereWithABoxOnItsCorner_AreAutoCadS(int body, string[] expected)
        {
            Stream packed = typeof(DxfWireframeCornerTests).Assembly.GetManifestResourceStream(
                "GeometryHelper.UnitTest.Dxf.Data.Wireframe.corners.dwg.gz"
            );
            var data = new MemoryStream();
            new GZipStream(packed, CompressionMode.Decompress).CopyTo(data);
            data.Position = 0;
            DxfUnknownEntity solid = DwgReader
                .Open(data)
                .ModelSpace.OfType<DxfUnknownEntity>()
                .Where(e => e.DxfName == "3DSOLID")
                .ElementAt(body);

            List<DxfCurve> ours = solid.GetWireframe(4, Tolerance.Default).Isolines.ToList();

            Assert.Equal(expected.Length, ours.Count);

            // Each of AutoCAD's lines is one of ours by a point of it and its two ends, a whole circle by its points.
            foreach (string line in expected)
            {
                GeoPoint3[] points = line.Split(' ').Select(Point).ToArray();
                DxfCurve found = ours.FirstOrDefault(c =>
                    points.All(p => c.GetClosestPointTo(p, false).DistanceTo(p) < 1E-2)
                    && (
                        points[0].DistanceTo(points[2]) < 1E-2
                            ? c is DxfCircle
                            : Joins(c, points[0], points[2]) || Joins(c, points[2], points[0])
                    )
                );
                Assert.True(found != null, line);
                ours.Remove(found);
            }
        }

        [Fact]
        public void AMeridianThroughACornerOfTheFace_IsDrawnInTwoPieces_AsAutoCadDrawsIt()
        {
            // A sphere of radius 9 on the edge of a box added to it, turned: at ISOLINES 12 two meridians run through the
            // corners where its two rims meet, and AutoCAD ends a piece at each.
            var assembly = typeof(DxfWireframeCornerTests).Assembly;
            string found = assembly
                .GetManifestResourceNames()
                .Single(n => n.EndsWith(".Dxf.Data.Faces.touched_2018.dxf.gz", StringComparison.Ordinal));
            DxfUnknownEntity solid;

            using (Stream packed = assembly.GetManifestResourceStream(found))
            using (var unpack = new GZipStream(packed, CompressionMode.Decompress))
            {
                var copy = new MemoryStream();
                unpack.CopyTo(copy);
                copy.Position = 0;
                solid = DxfDatabase
                    .Open(copy)
                    .ModelSpace.OfType<DxfUnknownEntity>()
                    .Single(e => e.DxfName == "3DSOLID");
            }

            List<DxfCurve> ours = solid.GetWireframe(12, Tolerance.Default).Isolines.ToList();

            Assert.Equal(28, ours.Count);

            foreach (GeoPoint3 corner in new[] { Point("325.246,186.115,7.174"), Point("334.704,170.835,8.208") })
            {
                int ends = ours.Count(c =>
                    c.GetPointAtParameter(c.StartParam).DistanceTo(corner) < 1E-2
                    || c.GetPointAtParameter(c.EndParam).DistanceTo(corner) < 1E-2
                );
                Assert.Equal(2, ends);
            }
        }

        [Fact]
        public void ACircleThroughOneCornerOfTheFace_StaysOneLine_AsAutoCadDrawsIt()
        {
            // A sphere of radius 9 at (600, 0, 0) with a box added at its side: at ISOLINES 4 the circle of latitude 6.364
            // up runs through a corner of the face, and AutoCAD draws it whole.
            var assembly = typeof(DxfWireframeCornerTests).Assembly;
            string found = assembly
                .GetManifestResourceNames()
                .Single(n => n.EndsWith(".Dxf.Data.Faces.closed_2018.dxf.gz", StringComparison.Ordinal));
            DxfUnknownEntity solid;

            using (Stream packed = assembly.GetManifestResourceStream(found))
            using (var unpack = new GZipStream(packed, CompressionMode.Decompress))
            {
                var copy = new MemoryStream();
                unpack.CopyTo(copy);
                copy.Position = 0;
                solid = DxfDatabase
                    .Open(copy)
                    .ModelSpace.OfType<DxfUnknownEntity>()
                    .Single(e => e.DxfName == "3DSOLID");
            }

            List<DxfCurve> ours = solid.GetWireframe(4, Tolerance.Default).Isolines.ToList();

            Assert.Equal(8, ours.Count);
            var corner = new GeoPoint3(604.5, 4.5, 6.364);
            DxfCurve through = Assert.Single(ours, c => c.GetClosestPointTo(corner, false).DistanceTo(corner) < 1E-2);
            Assert.True(through.GetPointAtDist(0.0).DistanceTo(through.GetPointAtParameter(through.EndParam)) < 1E-9);
        }

        private static bool Joins(DxfCurve curve, GeoPoint3 from, GeoPoint3 to) =>
            curve.GetPointAtParameter(curve.StartParam).DistanceTo(from) < 1E-2
            && curve.GetPointAtParameter(curve.EndParam).DistanceTo(to) < 1E-2;

        private static GeoPoint3 Point(string text)
        {
            double[] a = text.Split(',').Select(n => double.Parse(n, CultureInfo.InvariantCulture)).ToArray();
            return new GeoPoint3(a[0], a[1], a[2]);
        }
    }
}
