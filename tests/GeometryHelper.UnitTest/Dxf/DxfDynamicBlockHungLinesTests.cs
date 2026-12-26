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
    /// The LINEs hung on a corner a dimensional constraint moves, chains and loops of them, and the last line of a chain a
    /// distance takes further. The blocks of <c>Dxf\Data\Constraints\hung.dxf.gz</c> AutoCAD 2021 made headless of our own
    /// lines, one a case; the answers are those AutoCAD gave where -PARAMETERS set the value.
    /// </summary>
    public class DxfDynamicBlockHungLinesTests
    {
        public static TheoryData<string, string, string> Carried() =>
            new TheoryData<string, string, string>
            {
                {
                    "D1",
                    "160",
                    "L 190 -20 220 -20; L 160 0 190 -20; L 160 50 190 80; L 0 50 0 0; L 160 50 0 50; L 160 0 160 50; L 0 0 160 0"
                },
                {
                    "D2",
                    "150",
                    "L 180 30 150 0; L 150 50 180 30; L 0 50 0 0; L 150 50 0 50; L 150 0 150 50; L 0 0 150 0"
                },
                {
                    "D3",
                    "150",
                    "L 190 30 150 50; L 190 70 190 30; L 150 50 190 70; L 0 50 0 0; L 150 50 0 50; L 150 0 150 50; L 0 0 150 0"
                },
                { "D4", "150", "L 150 50 140 50; L 0 50 0 0; L 150 50 0 50; L 150 0 150 50; L 0 0 150 0" },
                { "D5", "150", "L 150 50 141.231056 50; L 0 50 0 0; L 150 50 0 50; L 150 0 150 50; L 0 0 150 0" },
                { "F1_60", "60", "L 60 50 140 50; L 0 50 0 0; L 60 50 0 50; L 60 0 60 50; L 0 0 60 0" },
                { "F3_150", "150", "L 150 50 150 90; L 0 50 0 0; L 150 50 0 50; L 150 0 150 50; L 0 0 150 0" },
                {
                    "F4_150",
                    "150",
                    "L 200 0 240 20; L 150 50 190 70; L 0 50 0 0; L 150 50 0 50; L 150 0 150 50; L 0 0 150 0"
                },
                {
                    "A5_60",
                    "60",
                    "L 200 0 239.847788 3.48623; L 60 50 99.847788 53.48623; L 0 50 0 0; L 60 50 0 50; L 60 0 60 50; L 0 0 60 0"
                },
                { "M1_150", "150", "L 150 50 140 50; L 0 50 0 0; L 150 50 0 50; L 150 0 150 50; L 0 0 150 0" },
                { "M13_60", "60", "L 60 50 140 50; L 0 50 0 0; L 60 50 0 50; L 60 0 60 50; L 0 0 60 0" },
                { "N3_150", "150", "L 150 0 140 0; L 0 50 0 0; L 150 50 0 50; L 150 0 150 50; L 0 0 150 0" },
                {
                    "N8_60",
                    "60",
                    "L 140 50 140 80; L 60 50 140 50; L 0 50 0 0; L 60 50 0 50; L 60 0 60 50; L 0 0 60 0"
                },
                {
                    "C1_150",
                    "150",
                    "L 180 -20 210 -20; L 150 0 180 -20; L 0 50 0 0; L 150 50 0 50; L 150 0 150 50; L 0 0 150 0"
                },
                { "C4_60", "60", "L 60 80 90 80; L 60 50 60 80; L 0 50 0 0; L 60 50 0 50; L 60 0 60 50; L 0 0 60 0" },
                {
                    "C6_150",
                    "150",
                    "L 220 90 230 60; L 180 80 220 90; L 150 50 180 80; L 0 50 0 0; L 150 50 0 50; L 150 0 150 50; L 0 0 150 0"
                },
                {
                    "O3_150",
                    "150",
                    "L 190 80 150 50; L 190 50 190 80; L 150 50 190 50; L 0 50 0 0; L 150 50 0 50; L 150 0 150 50; L 0 0 150 0"
                },
                {
                    "Q1_160",
                    "160",
                    "L 160 50 130 50; L 160 50 120 80; L 0 50 0 0; L 160 50 0 50; L 160 0 160 50; L 0 0 160 0"
                },
                {
                    "Q5_40",
                    "40",
                    "L 130 50 160 50; L 40 50 130 50; L 0 50 0 0; L 40 50 0 50; L 40 0 40 50; L 0 0 40 0"
                },
                {
                    "Q10_160",
                    "160",
                    "L 50 90 0 50; L 140 50 50 90; L 160 50 140 50; L 0 50 0 0; L 160 50 0 50; L 160 0 160 50; L 0 0 160 0"
                },
                { "Q11_40", "40", "L 40 90 80 90; L 40 50 40 90; L 0 50 0 0; L 40 50 0 50; L 40 0 40 50; L 0 0 40 0" },
                { "P1_150", "150", "L 150 25 180 25; L 0 50 0 0; L 150 50 0 50; L 150 0 150 50; L 0 0 150 0" },
                { "P4_60", "60", "L 200 0 230 0; L 60 25 90 25; L 0 50 0 0; L 60 50 0 50; L 60 0 60 50; L 0 0 60 0" },
                { "V1_30", "30", "L 100 30 100 90; L 0 30 0 0; L 100 30 0 30; L 100 0 100 30; L 0 0 100 0" },
                { "L13_150", "150", "L 100 50 100 150; L 50 50 100 50; L 50 0 50 50; L 0 0 50 0" },
                { "L14_60", "60", "L 100 50 100 60; L 50 50 100 50; L 50 0 50 50; L 0 0 50 0" },
                { "Y1", "150", "P 150 50 180 80; P 0 0 150 0 150 50 0 50" },
                { "Y2", "150", "P 150 50 180 80 160 70; P 0 0 150 0 150 50 0 50" },
                { "L1_160", "160", "P 160 50 190 80; L 0 50 0 0; L 160 50 0 50; L 160 0 160 50; L 0 0 160 0" },
                { "L2_40", "40", "P 40 50 70 80 160 70; L 0 50 0 0; L 40 50 0 50; L 40 0 40 50; L 0 0 40 0" },
                {
                    "L3_160",
                    "160",
                    "P 160 50 190 80 220 70 230 100; L 0 50 0 0; L 160 50 0 50; L 160 0 160 50; L 0 0 160 0"
                },
                { "L4_160", "160", "P 160 50 130 50 160 80; L 0 50 0 0; L 160 50 0 50; L 160 0 160 50; L 0 0 160 0" },
                { "L6_160", "160", "P 160 50 160 80 130 100; L 0 50 0 0; L 160 50 0 50; L 160 0 160 50; L 0 0 160 0" },
                { "L8_40", "40", "P 40 0 70 -30 170 -20; L 0 50 0 0; L 40 50 0 50; L 40 0 40 50; L 0 0 40 0" },
                {
                    "M1_160",
                    "160",
                    "L 190 80 220 70; P 160 50 190 80; L 0 50 0 0; L 160 50 0 50; L 160 0 160 50; L 0 0 160 0"
                },
                { "M2_40", "40", "P 70 80 100 70; L 40 50 70 80; L 0 50 0 0; L 40 50 0 50; L 40 0 40 50; L 0 0 40 0" },
                { "P2_160", "160", "P 160 50 190 80 160 70; P 0 0 160 0 160 50 0 50" },
                { "P9_40", "40", "P 160 70 70 80 40 50; P 0 0 40 0 40 50 0 50" },
            };

        [Theory]
        [MemberData(nameof(Carried))]
        public void ADistanceSet_TakesTheLinesHungAtItsPointsAsAutoCadTookThem(
            string name,
            string value,
            string expected
        )
        {
            DxfDatabase db = Fixture("hung");
            DxfBlockTableRecord block = db.BlockTable[name];

            block.SetDimensionalConstraint("d1", "d1", null, value);

            Same(expected, block);
        }

        [Theory]
        [MemberData(nameof(Carried))]
        public void ADistanceConverted_TakesTheHungLinesOfAnInsertAsAutoCadTookThem(
            string name,
            string value,
            string expected
        )
        {
            DxfDatabase db = Fixture("hung");

            Same(expected, SetOnAnInsert(db, name, "d1", double.Parse(value, CultureInfo.InvariantCulture)));
        }

        [Theory]
        [InlineData("T1_150", "150")]
        [InlineData("T2_150", "150")]
        [InlineData("E9_150", "150")]
        [InlineData("RC8", "66.5")]
        public void ALineAutoCadTookByTheOrderTheBlockWasMadeIn_IsRefused_AndNothingWritten(string name, string value)
        {
            // AutoCAD 2021 moved the middle point of T1's two lines and left that of T2's, which are made the other way round.
            DxfDatabase db = Fixture("hung");
            string before = db.ToText();

            Assert.Throws<NotSupportedException>(() =>
                db.BlockTable[name].SetDimensionalConstraint("d1", "d1", null, value)
            );
            Assert.Equal(before, db.ToText());
        }

        [Theory]
        [InlineData(
            "HA1",
            "266",
            "L 246 80 286 65; L 266 55 246 80; L 266 30 266 55; L 0 60 0 0; L 266 60 0 60; L 266 0 266 60; L 0 0 266 0"
        )]
        [InlineData(
            "HA19",
            "130",
            "L 130 45 90 30; L 130 20 130 45; L 0 40 0 0; L 130 40 0 40; L 130 0 130 40; L 0 0 130 0"
        )]
        public void AChainLaidOnASide_GoesWithItAsAutoCadTookIt(string name, string value, string expected)
        {
            DxfDatabase db = Fixture("chains");
            DxfBlockTableRecord block = db.BlockTable[name];

            block.SetDimensionalConstraint("d1", "d1", null, value);

            Same(expected, block);
        }

        [Fact]
        public void AChainWithAFreeLineBehindItsLast_IsRefused_AndNothingWritten()
        {
            // AutoCAD 2021 took the whole chain along, the base line shortened; a stretch of the last line alone is wrong.
            DxfDatabase db = Fixture("behind");
            string before = db.ToText();

            Assert.Throws<NotSupportedException>(() =>
                db.BlockTable["HD44"].SetDimensionalConstraint("d1", "d1", null, "38")
            );
            Assert.Equal(before, db.ToText());
        }

        [Fact]
        public void ALineInOneWithASide_WhoseEndAutoCadKept_IsRefused_AndNothingWritten()
        {
            // AutoCAD 2021 kept the free end of the upright line collinear with the side where the chain's others moved.
            DxfDatabase db = Fixture("chains");
            string before = db.ToText();

            Assert.Throws<NotSupportedException>(() =>
                db.BlockTable["HA64"].SetDimensionalConstraint("d1", "d1", null, "40")
            );
            Assert.Equal(before, db.ToText());
        }

        private static DxfBlockTableRecord SetOnAnInsert(DxfDatabase db, string name, string property, double value)
        {
            DxfBlockTableRecord block = db.BlockTable[name];
            block.ConvertDimensionalConstraint(property, 2);
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), block));
            var reopened = DxfDatabase.Parse(db.ToText());
            DxfBlockReference insert = reopened.ModelSpace.OfType<DxfBlockReference>().Last();
            insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == property).Value = value;

            return reopened.BlockTable[insert.Name];
        }

        private static DxfDatabase Fixture(string name)
        {
            System.Reflection.Assembly assembly = typeof(DxfDynamicBlockHungLinesTests).Assembly;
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
