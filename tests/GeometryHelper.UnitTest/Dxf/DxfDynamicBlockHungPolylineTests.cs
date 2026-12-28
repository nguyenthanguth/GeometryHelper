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
    /// A distance set where polylines hang from the corners it measures: AutoCAD 2021 moved the point taken first, the
    /// polyline's first segment with it (VC, H), even from left to right where the polyline goes on from a side across the
    /// distance (VC19, K). The blocks of <c>Dxf\Data\Constraints\hanging.dxf.gz</c> AutoCAD 2021 made headless of our own
    /// lines, one a case, and the answers are those it gave where the value was set.
    /// </summary>
    public class DxfDynamicBlockHungPolylineTests
    {
        public static TheoryData<string, string, string, string> Moved() =>
            new TheoryData<string, string, string, string>
            {
                { "VC3", "d1", "60", "P -35 20 -35 -15 -55 -25; P 25 20 55 -5 110 10; P -35 70 -35 20 25 20 25 70" },
                {
                    "VC18",
                    "d1",
                    "150",
                    "P -500 -900 -500 -935 -520 -945; P -350 -900 -320 -925 -355 -910; L -500 -900 -350 -900; L -500 -850 -500 -900; L -350 -850 -500 -850; L -350 -900 -350 -850"
                },
                {
                    "VC19",
                    "d1",
                    "60",
                    "P 40 0 40 -35 -20 -45; L 100 0 130 -25; L 40 50 40 0; L 100 50 40 50; L 100 0 100 50; L 40 0 100 0"
                },
                {
                    "VC22",
                    "d1",
                    "60",
                    "P 4060 -2500 4060 -2535 4120 -2545; P 4000 -2500 4000 -2535 3980 -2545; L 4060 -2450 4060 -2500; L 4000 -2450 4060 -2450; L 4000 -2500 4000 -2450; L 4060 -2500 4000 -2500"
                },
                { "VC25", "d1", "150", "P 150 0 150 -35 120 -45; P 0 0 0 -35 -20 -45; P 0 0 0 50 150 50 150 0" },
                { "VC26", "d1", "150", "P 115 20 115 -15 85 -25; L -35 20 -65 -5; P 115 70 -35 70 -35 20 115 20" },
                {
                    "VC35",
                    "d1",
                    "150",
                    "P 4000 -2500 3970 -2525 3955 -2510; P 4150 -2500 4150 -2535 4120 -2545; P 4150 -2450 4150 -2500 4000 -2500 4000 -2450"
                },
                {
                    "VC37",
                    "d1",
                    "150",
                    "P 115 20 115 -15 85 -25; P -35 20 -65 -5 -80 10; P -35 20 115 20 115 70 -35 70"
                },
                {
                    "K25",
                    "d1",
                    "60",
                    "P 40 0 40 -35 -20 -45; L 100 0 130 -25; L 40 50 40 0; L 100 50 40 50; L 100 0 100 50; L 40 0 100 0"
                },
                {
                    "K221",
                    "d1",
                    "60",
                    "P 40 0 40 -35 -20 -45; L 40 50 40 0; L 100 50 40 50; L 100 0 100 50; L 40 0 100 0"
                },
                {
                    "K233",
                    "d1",
                    "60",
                    "P 40 0 40 -35 -20 -45; P 100 0 130 -25 145 -10; L 40 50 40 0; L 100 50 40 50; L 100 0 100 50; L 40 0 100 0"
                },
                {
                    "K238",
                    "d1",
                    "60",
                    "P 40 0 40 -35 -20 -45; L 40 50 40 0; L 100 50 40 50; L 100 0 100 50; L 40 0 100 0"
                },
                {
                    "H120",
                    "d1",
                    "30",
                    "P -400 -870 -365 -870 -355 -830; L -500 -900 -500 -870; L -400 -900 -500 -900; L -400 -870 -400 -900; L -500 -870 -400 -870"
                },
                {
                    "NF5",
                    "d1",
                    "90",
                    "P 4100 -2410 4135 -2410 4145 -2430; L 4100 -2500 4100 -2410; L 4000 -2500 4100 -2500; L 4000 -2410 4000 -2500; L 4100 -2410 4000 -2410"
                },
                {
                    "H13",
                    "d1",
                    "150",
                    "P 0 0 -30 -25 -45 -10; P 150 0 180 -25 145 -10; L 0 50 150 50; L 0 0 0 50; L 150 0 0 0; L 150 50 150 0"
                },
                {
                    "H24",
                    "d1",
                    "60",
                    "L -500 -900 -535 -900; P -440 -900 -410 -925 -355 -910; L -440 -900 -500 -900; L -440 -850 -440 -900; L -500 -850 -440 -850; L -500 -900 -500 -850"
                },
                { "H310", "d1", "60", "P 25 20 55 -5 110 10; L -35 20 -35 -15; P 25 70 25 20 -35 20 -35 70" },
                {
                    "H419",
                    "d1",
                    "150",
                    "P -500 -900 -535 -900 -545 -920; P -350 -900 -365 -900 -355 -920; L -500 -850 -350 -850; L -500 -900 -500 -850; L -350 -900 -500 -900; L -350 -850 -350 -900"
                },
                {
                    "H51",
                    "d1",
                    "150",
                    "P 4000 -2500 4000 -2535 3980 -2545; P 4150 -2500 4135 -2500 4145 -2520; P 4000 -2500 4000 -2450 4150 -2450 4150 -2500"
                },
            };

        [Theory]
        [MemberData(nameof(Moved))]
        public void ADistanceWithPolylinesHungAtItsPoints_IsSetAsAutoCadSetsIt(
            string name,
            string distance,
            string value,
            string expected
        )
        {
            DxfDatabase db = Fixture();
            DxfBlockTableRecord block = db.BlockTable[name];

            block.SetDimensionalConstraint(distance, distance, null, value);

            AssertShape(block, expected);
        }

        // The same blocks, the dimensional constraint made a constraint parameter and its value set on an INSERT: AutoCAD
        // 2021 keeps the parameter's base point there, whatever -PARAMETERS does with the block itself.
        public static TheoryData<string, string, string> OnAnInsert() =>
            new TheoryData<string, string, string>
            {
                {
                    "VC19",
                    "60",
                    "L 0 0 60 0; L 60 0 60 50; L 60 50 0 50; L 0 50 0 0; L 60 0 90 -25; P 0 0 0 -35 -20 -45"
                },
                {
                    "K25",
                    "60",
                    "L 0 0 60 0; L 60 0 60 50; L 60 50 0 50; L 0 50 0 0; L 60 0 90 -25; P 0 0 0 -35 -20 -45"
                },
                { "K221", "60", "L 0 0 60 0; L 60 0 60 50; L 60 50 0 50; L 0 50 0 0; P 0 0 0 -35 -20 -45" },
                {
                    "K233",
                    "60",
                    "L 0 0 60 0; L 60 0 60 50; L 60 50 0 50; L 0 50 0 0; P 60 0 90 -25 145 -10; P 0 0 0 -35 -20 -45"
                },
                { "K238", "60", "L 0 0 60 0; L 60 0 60 50; L 60 50 0 50; L 0 50 0 0; P 0 0 0 -35 -20 -45" },
                {
                    "H120",
                    "30",
                    "L -500 -850 -400 -850; L -400 -850 -400 -880; L -400 -880 -500 -880; L -500 -880 -500 -850; P -400 -850 -365 -850 -355 -830"
                },
                {
                    "NF5",
                    "90",
                    "L 4100 -2450 4000 -2450; L 4000 -2450 4000 -2540; L 4000 -2540 4100 -2540; L 4100 -2540 4100 -2450; P 4100 -2450 4135 -2450 4145 -2430"
                },
            };

        [Theory]
        [MemberData(nameof(OnAnInsert))]
        public void AConstraintParameterSetOnAnInsert_KeepsItsBasePoint(string name, string value, string expected)
        {
            DxfDatabase db = Fixture();
            DxfBlockReference reference = Placed(db, name);

            Property(reference, "d1").Value = double.Parse(value, CultureInfo.InvariantCulture);

            AssertShape(reference.BlockTableRecord, expected);
        }

        // Where AutoCAD 2021 kept the base point and moved a hung line by no rule the library knows, the value is refused
        // rather than drawn about the other point.
        [Theory]
        [InlineData("VC3", "60")]
        [InlineData("H13", "150")]
        public void AConstraintParameterWithALineNothingSaysOf_IsRefusedOnAnInsert(string name, string value)
        {
            DxfDatabase db = Fixture();
            DxfBlockReference reference = Placed(db, name);

            Assert.Throws<NotSupportedException>(() =>
                Property(reference, "d1").Value = double.Parse(value, CultureInfo.InvariantCulture)
            );
        }

        private static DxfBlockReference Placed(DxfDatabase db, string name)
        {
            db.BlockTable[name].ConvertDimensionalConstraint("d1");
            var reference = new DxfBlockReference(new GeoPoint3(0, 0, 0), db.BlockTable[name]);
            db.ModelSpace.AppendEntity(reference);
            return reference;
        }

        private static DxfDynamicBlockReferenceProperty Property(DxfBlockReference reference, string name) =>
            reference.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == name);

        // A line hung at the point kept runs on along the distance, which AutoCAD 2021 lengthened as well (H536): refused.
        [Fact]
        public void ALineHungAlongTheDistanceAtThePointKept_IsRefused()
        {
            DxfBlockTableRecord block = Fixture().BlockTable["H536"];

            Assert.Throws<NotSupportedException>(() => block.SetDimensionalConstraint("d1", "d1", null, "30"));
        }

        private static DxfDatabase Fixture()
        {
            System.Reflection.Assembly assembly = typeof(DxfDynamicBlockHungPolylineTests).Assembly;
            string found = assembly
                .GetManifestResourceNames()
                .Single(n => n.EndsWith(".Dxf.Data.Constraints.hanging.dxf.gz", StringComparison.Ordinal));

            using (Stream packed = assembly.GetManifestResourceStream(found))
            using (var unpack = new GZipStream(packed, CompressionMode.Decompress))
            {
                var copy = new MemoryStream();
                unpack.CopyTo(copy);
                copy.Position = 0;
                return DxfDatabase.Open(copy);
            }
        }

        private static void AssertShape(DxfBlockTableRecord block, string expected)
        {
            List<double[]> found = Sorted(block.Select(Numbers).Where(n => n != null));
            List<double[]> wanted = Sorted(
                expected
                    .Split(';')
                    .Select(part => part.Trim().Split(' '))
                    .Select(words =>
                        Lower(
                            new[] { words[0] == "L" ? 0.0 : 1.0 }
                                .Concat(words.Skip(1).Select(w => Convert.ToDouble(w, CultureInfo.InvariantCulture)))
                                .ToArray()
                        )
                    )
            );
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

        // A line as 0 and its ends, a polyline as 1 and its corners; null for the constraints' own entities.
        private static double[] Numbers(DxfEntity entity)
        {
            if (entity is DxfLine line)
            {
                return Lower(new[] { 0.0, line.StartPoint.X, line.StartPoint.Y, line.EndPoint.X, line.EndPoint.Y });
            }

            if (!(entity is DxfPolyline polyline))
            {
                return null;
            }

            var corners = new List<double> { 1.0 };

            for (int i = 0; i < polyline.NumberOfVertices; i++)
            {
                GeoPoint2 corner = polyline.GetPoint2dAt(i);
                corners.Add(corner.X);
                corners.Add(corner.Y);
            }

            return corners.ToArray();
        }

        // A line with its lower end first.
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
                .ThenBy(s => Math.Round(s[4], 3))
                .ToList();
    }
}
