using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The point a level distance keeps where it is measured from right to left from a corner a hung line is at: the
    /// second, the point being of the hung line, whether a hung line starts at the other too or not, or of the side across
    /// the distance, where the hung line goes on the same way (from ED25), with a Fix (VB5) or a second distance (VE13). The blocks of <c>Dxf\Data\Constraints\kept.dxf.gz</c>
    /// AutoCAD 2021 made headless of our own lines, one a case, and the answers are those it gave where the value was set.
    /// </summary>
    public class DxfDynamicBlockKeptPointTests
    {
        public static TheoryData<string, string, string, string> Moved() =>
            new TheoryData<string, string, string, string>
            {
                {
                    "EA13",
                    "d1",
                    "150",
                    "L 150 0 180 -25; L 0 0 -35 0; L 0 50 0 0; L 150 50 0 50; L 150 0 150 50; L 0 0 150 0"
                },
                { "EB13", "d1", "60", "L 60 0 135 0; L 0 0 -35 0; L 0 0 0 50; L 60 0 0 0; L 60 50 60 0; L 0 50 60 50" },
                { "EB27", "d1", "60", "P 0 0 -30 -25 -45 -10; L 90 -25 105 -10; L 60 0 90 -25; P 0 0 0 50 60 50 60 0" },
                {
                    "EC16",
                    "d1",
                    "60",
                    "L 0 0 0 -35; L 60 0 90 -25; L 60 0 60 50; L 0 0 60 0; L 0 50 0 0; L 60 50 0 50"
                },
                {
                    "ED44",
                    "d1",
                    "150",
                    "L 0 0 0 -35; L 180 -25 195 -10; L 150 0 180 -25; L 0 0 150 0; L 0 50 0 0; L 150 50 0 50; L 150 0 150 50"
                },
                {
                    "FA3",
                    "d1",
                    "150",
                    "L 150 0 180 -25; L 0 0 -30 -25; L -30 -55 -30 -25; L 150 50 0 50; L 150 0 150 50; L 0 0 150 0; L 0 50 0 0"
                },
                { "ED25", "d1", "60", "L 60 0 60 -35; L 0 50 0 0; L 60 50 0 50; L 60 0 60 50; L 0 0 60 0" },
                {
                    "FB4",
                    "d1",
                    "150",
                    "L 150 -40 150 0; L 150 -40 165 -60; L 0 0 -35 0; L 150 50 150 0; L 0 50 150 50; L 0 0 0 50; L 150 0 0 0"
                },
                {
                    "GC17",
                    "d1",
                    "60",
                    "L -65 -5 -65 -35; L -35 20 -65 -5; L 25 -20 25 20; L 25 -20 40 -40; L 25 70 -35 70; L 25 20 25 70; L -35 20 25 20; L -35 70 -35 20"
                },
                {
                    "GC23",
                    "d1",
                    "60",
                    "L -440 -900 -440 -935; L -500 -900 -530 -925; L -530 -955 -530 -925; P -440 -850 -440 -900 -500 -900 -500 -850"
                },
                {
                    "EC28",
                    "d1",
                    "60",
                    "L 100 0 100 -35; L 40 0 -35 0; L 40 50 100 50; L 40 0 40 50; L 100 0 40 0; L 100 50 100 0"
                },
                {
                    "FB31",
                    "d1",
                    "150",
                    "L -80 -25 -120 -25; L -50 0 -80 -25; L 100 -40 100 0; L 100 -40 115 -60; L 100 0 -50 0; L 100 50 100 0; L -50 50 100 50; L -50 0 -50 50"
                },
                {
                    "VB5",
                    "d1",
                    "60",
                    "L -2940 500 -2940 465; L -2940 550 -3000 550; L -2940 500 -2940 550; L -3000 500 -2940 500; L -3000 550 -3000 500"
                },
                {
                    "VE13",
                    "d2",
                    "150",
                    "L -500 -900 -500 -935; L -350 -935 -350 -900; L -350 -850 -350 -900; L -500 -850 -350 -850; L -500 -900 -500 -850; L -350 -900 -500 -900"
                },
            };

        [Theory]
        [MemberData(nameof(Moved))]
        public void ADistanceMeasuredFromRightToLeft_MovesThePointAtTheHungCorner(
            string name,
            string distance,
            string value,
            string expected
        )
        {
            DxfDatabase db = Fixture("kept");
            DxfBlockTableRecord block = db.BlockTable[name];

            block.SetDimensionalConstraint(distance, distance, null, value);

            Same(expected, block);
        }

        private static DxfDatabase Fixture(string name)
        {
            System.Reflection.Assembly assembly = typeof(DxfDynamicBlockKeptPointTests).Assembly;
            string found = assembly
                .GetManifestResourceNames()
                .Single(n => n.EndsWith(".Dxf.Data.Constraints." + name + ".dxf.gz", StringComparison.Ordinal));

            using (Stream packed = assembly.GetManifestResourceStream(found))
            using (var unpack = new GZipStream(packed, CompressionMode.Decompress))
            {
                var copy = new MemoryStream();
                unpack.CopyTo(copy);
                copy.Position = 0;
                return DxfDatabase.Open(copy);
            }
        }

        // Lines ("L x y x y") and polylines ("P x y x y ..."), a line's ends the lower first, in order.
        private static void Same(string expected, DxfBlockTableRecord block)
        {
            List<double[]> wanted = Sorted(
                expected
                    .Split(';')
                    .Select(part => part.Trim().Split(' '))
                    .Select(words =>
                        new[] { "LCAP".IndexOf(words[0], StringComparison.Ordinal) + 0.0 }
                            .Concat(words.Skip(1).Select(w => double.Parse(w, CultureInfo.InvariantCulture)))
                            .ToArray()
                    )
                    .Select(s => Lower(s))
            );
            var shapes = new List<double[]>();

            foreach (DxfEntity entity in block)
            {
                if (entity is DxfLine line)
                {
                    GeoPoint3 a = line.StartPoint,
                        b = line.EndPoint;
                    shapes.Add(Lower(new[] { 0.0, a.X, a.Y, b.X, b.Y }));
                }
                else if (entity is DxfPolyline plate)
                {
                    var corners = new List<double> { 3.0 };

                    for (int i = 0; i < plate.NumberOfVertices; i++)
                    {
                        GeoPoint2 corner = plate.GetPoint2dAt(i);
                        corners.Add(corner.X);
                        corners.Add(corner.Y);
                    }

                    shapes.Add(corners.ToArray());
                }
                else if (entity is DxfCircle circle)
                {
                    shapes.Add(new[] { 1.0, circle.Center.X, circle.Center.Y, circle.Radius });
                }
                else if (entity is DxfArc arc)
                {
                    shapes.Add(new[] { 2.0, arc.Center.X, arc.Center.Y, arc.Radius });
                }
            }

            List<double[]> found = Sorted(shapes);
            Assert.Equal(wanted.Count, found.Count);

            for (int i = 0; i < wanted.Count; i++)
            {
                Assert.Equal(wanted[i].Length, found[i].Length);

                for (int k = 0; k < wanted[i].Length; k++)
                {
                    Assert.Equal(wanted[i][k], found[i][k], 1E-5);
                }
            }
        }

        // A line with its lower end first; circles and arcs as they are.
        private static double[] Lower(double[] s) =>
            s[0] == 0.0 && (s[1] > s[3] + 1E-6 || Math.Abs(s[1] - s[3]) <= 1E-6 && s[2] > s[4])
                ? new[] { 0.0, s[3], s[4], s[1], s[2] }
                : s;

        private static List<double[]> Sorted(IEnumerable<double[]> shapes) =>
            shapes
                .OrderBy(s => s[0])
                .ThenBy(s => Math.Round(s[1], 3))
                .ThenBy(s => Math.Round(s[2], 3))
                .ThenBy(s => Math.Round(s[3], 3))
                .ThenBy(s => s.Length > 4 ? Math.Round(s[4], 3) : 0.0)
                .ToList();
    }
}
