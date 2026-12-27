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
    /// Triangles, parallelograms and chains with an angle constraint. The blocks of
    /// <c>Dxf\Data\Constraints\angled.dxf.gz</c> AutoCAD 2021 made headless of our own lines, one a case; the answers are
    /// those AutoCAD gave where -PARAMETERS set the angle, in degrees.
    /// </summary>
    public class DxfDynamicBlockAngledShapesTests
    {
        public static TheoryData<string, string, string> Turned() =>
            new TheoryData<string, string, string>
            {
                { "G7_45", "45", "L 57.008771 57.008771 0 0; L 120 0 57.008771 57.008771; L 0 0 120 0" },
                { "G7_75", "75", "L 20.866659 77.87543 0 0; L 120 0 20.866659 77.87543; L 0 0 120 0" },
                {
                    "G9_45",
                    "45",
                    "L 41.231056 41.231056 0 0; L 141.231056 41.231056 41.231056 41.231056; L 100 0 141.231056 41.231056; L 0 0 100 0"
                },
                {
                    "G9_75",
                    "75",
                    "L 15.091614 56.32267 0 0; L 115.091614 56.32267 15.091614 56.32267; L 100 0 115.091614 56.32267; L 0 0 100 0"
                },
                {
                    "G14_20",
                    "20",
                    "L 93.969262 34.202014 163.969262 34.202014; L 0 0 93.969262 34.202014; L 0 0 100 0"
                },
                { "G14_60", "60", "L 50 86.60254 120 86.60254; L 0 0 50 86.60254; L 0 0 100 0" },
                {
                    "AA0",
                    "20",
                    "L 84.572336 30.781813 0 0; L 184.572336 30.781813 84.572336 30.781813; L 100 0 184.572336 30.781813; L 0 0 100 0"
                },
                { "AA1", "90", "L 0 70 40 70; L 0 0 0 70; L 0 0 140 0" },
                { "AA6", "20", "L 84.572336 30.781813 168.572336 30.781813; L 0 0 84.572336 30.781813; L 140 0 0 0" },
                { "AA7", "90", "L 0 90 84 90; L 0 0 0 90; L 140 0 0 0" },
                { "AA10", "90", "L 0 50 40 50; L 0 0 0 50; L 0 0 140 0" },
                { "AA15", "60", "L 45 77.942286 115 77.942286; L 0 0 45 77.942286; L 0 0 80 0" },
                { "AA32", "160", "L -65.778483 23.94141 -25.778483 23.94141; L 0 0 -65.778483 23.94141; L 0 0 140 0" },
                { "AA51", "20", "L 46.984631 17.101007 94.984631 17.101007; L 0 0 46.984631 17.101007; L 80 0 0 0" },
                { "AB1", "20", "L 84.572336 30.781813 154.572336 30.781813; L 0 0 84.572336 30.781813; L 0 0 100 0" },
                {
                    "AB12",
                    "20",
                    "L 65.778484 23.94141 0 0; L 205.778484 23.94141 65.778484 23.94141; L 140 0 205.778484 23.94141; L 0 0 140 0"
                },
                {
                    "AB47",
                    "160",
                    "L -65.778484 23.94141 0 0; L 14.221516 23.94141 -65.778484 23.94141; L 80 0 14.221516 23.94141; L 0 0 80 0"
                },
                { "AB61", "45", "L 63.63961 63.63961 0 0; L 100 0 63.63961 63.63961; L 0 0 100 0" },
            };

        [Theory]
        [MemberData(nameof(Turned))]
        public void AnAngleSet_TurnsTheArmAutoCadTurned(string name, string value, string expected)
        {
            DxfDatabase db = Fixture("angled");
            DxfBlockTableRecord block = db.BlockTable[name];

            block.SetDimensionalConstraint("ang1", "ang1", null, value);

            Same(expected, block);
        }

        [Theory]
        [MemberData(nameof(Turned))]
        public void AnAngleConverted_TurnsTheArmOfAnInsertAsAutoCadDid(string name, string value, string expected)
        {
            DxfDatabase db = Fixture("angled");
            double radians = double.Parse(value, CultureInfo.InvariantCulture) * Math.PI / 180;

            Same(expected, SetOnAnInsert(db, name, "ang1", radians));
        }

        [Theory]
        [InlineData("AA2", "20")]
        [InlineData("AA68", "130")]
        [InlineData("AB4", "90")]
        public void AnAngleWhoseAnswerCannotBeKnown_IsRefused_AndNothingWritten(string name, string value)
        {
            // AA68 and AB4: two arms nothing joins but a distance. AutoCAD 2021 moved the level one. AA2: a free line at the
            // tip of the turning arm.
            DxfDatabase db = Fixture("angled");
            string before = db.ToText();

            Assert.Throws<NotSupportedException>(() =>
                db.BlockTable[name].SetDimensionalConstraint("ang1", "ang1", null, value)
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

        internal static DxfDatabase Fixture(string name)
        {
            System.Reflection.Assembly assembly = typeof(DxfDynamicBlockAngledShapesTests).Assembly;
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
        internal static void Same(string expected, DxfBlockTableRecord block)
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
