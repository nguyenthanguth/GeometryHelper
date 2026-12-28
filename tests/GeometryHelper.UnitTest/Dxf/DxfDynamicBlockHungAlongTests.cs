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
    /// A line or a polyline's segment that runs on from a corner of a box along the way a distance moves its point, set on an
    /// INSERT: where the point that moves lies left of the one kept, or below it, AutoCAD 2021 took the free end of each such
    /// line at a corner no distance is measured to along with the point. The blocks of
    /// <c>Dxf\Data\Constraints\along.dxf.gz</c> AutoCAD 2021 made headless of our own lines, a box 100 by 60 measured along
    /// its bottom, and the answers are those it gave on an INSERT.
    /// </summary>
    public class DxfDynamicBlockHungAlongTests
    {
        public static TheoryData<string, string, string> Set() =>
            new TheoryData<string, string, string>
            {
                { "AL1", "130", "P -30 0 100 0 100 60 -30 60; P -30 60 -65 60" },
                { "AL2", "130", "P -30 0 100 0 100 60 -30 60; L -30 60 -65 60" },
                { "AL3", "130", "P -30 0 100 0 100 60 -30 60; P -47 78 -65 60 -30 60" },
                { "AL4", "130", "P -30 0 100 0 100 60 -30 60; P -30 60 -65 60 -65 85" },
                { "AL5", "130", "P -30 0 100 0 100 60 -30 60; L -30 60 -65 60; L -65 60 -77 78" },
                { "AL6", "130", "P -30 0 100 0 100 60 -30 60; P 100 60 105 60 147 78" },
                { "AL8", "130", "P -30 0 100 0 100 60 -30 60; P -30 0 -35 0" },
                { "AL9", "130", "P 0 -30 0 100 -60 100 -60 -30; P -60 -30 -60 -65" },
                { "AL10", "130", "P -30 0 100 0 100 60 -30 60; P 100 60 35 60" },
                { "AL11", "130", "P 0 0 130 0 130 60 0 60; P 130 60 135 60 147 78" },
                { "AL12", "130", "P 0 0 130 0 130 60 0 60; P 0 60 -35 60" },
                {
                    "AL14",
                    "99.9",
                    "P 100000 70000 100095.534845 70029.207933 100077.992543 70086.586218 99982.457698 70057.378285; P 100077.992543 70086.586218 100116.340364 70098.310323"
                },
            };

        [Theory]
        [MemberData(nameof(Set))]
        public void ALineRunningOnAlongTheDistance_GoesAsAutoCadTakesIt(string name, string value, string expected)
        {
            DxfBlockReference reference = Placed(Fixture(), name);

            Property(reference).Value = double.Parse(value, CultureInfo.InvariantCulture);

            AssertShape(reference.BlockTableRecord, expected);
        }

        // Where AutoCAD 2021 followed no rule the library knows: a turned segment drawn to its corner 100 000 from nought
        // (AL13), which it carried whole, where nearer it kept its far end; a box with a Fix (AL15), whose line from the
        // measured corner it made longer at the other end.
        // And a free polyline of five corners turned, 100 000 from nought (AL16), which it left as it was at every value.
        [Theory]
        [InlineData("AL13", 99.9)]
        [InlineData("AL15", 130.0)]
        [InlineData("AL16", 93.295)]
        [InlineData("AL17", 99.9)]
        public void ALineNoRuleSaysOf_IsRefused(string name, double value)
        {
            DxfBlockReference reference = Placed(Fixture(), name);

            Assert.Throws<NotSupportedException>(() => Property(reference).Value = value);
        }

        // A line hung below a corner the distance is measured to, the top of the box fixed: -PARAMETERS moved it whole, where
        // the library would make it longer (DR357 of review G11).
        [Fact]
        public void ALineHungBelowAMeasuredCornerWithAFix_IsRefusedOnTheBlockItself()
        {
            DxfBlockTableRecord block = Fixture().BlockTable["AL17"];

            Assert.Throws<NotSupportedException>(() => block.SetDimensionalConstraint("d1", "d1", null, "99.9"));
        }

        // A box 100 by 60 with a Fix and one level distance along its bottom, set 130, a line 35 long on from a bottom corner.
        // AutoCAD 2021 kept the line's far end (AF1 to AF3), on the block itself as on an INSERT: the corner the right one, or
        // the Fix on the measured point that stays. AF6 is the measured line itself.
        [Theory]
        [InlineData("AF1", "130", "L 130 0 135 0")]
        [InlineData("AF2", "130", "L 0 0 -35 0")]
        [InlineData("AF3", "130", "L -30 0 -35 0")]
        [InlineData("AF6", "185", "L -135 0 50 0")]
        public void ALineAtAMeasuredCornerWithAFix_ThatKeepsItsFarEnd_IsSet(string name, string value, string expected)
        {
            DxfDatabase db = Fixture("alongfix");
            DxfBlockReference reference = Placed(db, name);
            Property(reference).Value = double.Parse(value, CultureInfo.InvariantCulture);
            AssertHolds(reference.BlockTableRecord, expected);

            DxfBlockTableRecord block = Fixture("alongfix").BlockTable[name];
            block.SetDimensionalConstraint("d1", "d1", null, value);
            AssertHolds(block, expected);
        }

        // On from the left bottom corner with the Fix on a side, AutoCAD 2021 took the far end by what the moving point moved.
        [Theory]
        [InlineData("AF4")]
        [InlineData("AF5")]
        public void ALineAtTheLeftMeasuredCornerWithAFixOfASide_IsRefused(string name)
        {
            DxfBlockReference reference = Placed(Fixture("alongfix"), name);
            Assert.Throws<NotSupportedException>(() => Property(reference).Value = 130.0);

            DxfBlockTableRecord block = Fixture("alongfix").BlockTable[name];
            Assert.Throws<NotSupportedException>(() => block.SetDimensionalConstraint("d1", "d1", null, "130"));
        }

        // Far from nought, a level line is taken as near it (AM1 on from the corner that moves, AM2 from the one that stays),
        // and an upright polyline drawn to its corner two segments in line and bent (AM5) as AutoCAD 2021 takes it.
        [Theory]
        [InlineData("AM1", "130", "P 99970 70060 99935 70060")]
        [InlineData("AM2", "130", "L 100100 70060 100105 70060")]
        [InlineData("AM5", "90", "P 118 65 100 65 100 45 100 60")]
        public void ALineAutoCadTakesAlongFarOutOrDrawnToItsCorner_IsSet(string name, string value, string expected)
        {
            DxfBlockReference reference = Placed(Fixture("alongmore"), name);
            Property(reference).Value = double.Parse(value, CultureInfo.InvariantCulture);
            AssertHolds(reference.BlockTableRecord, expected);
        }

        // AutoCAD 2021 left as they were a triangle of a polyline on from the corner that stays (AM3), and an upright polyline
        // drawn from it two segments in line and bent (AM4): the value is refused rather than the far vertices moved.
        [Theory]
        [InlineData("AM3", 130.0)]
        [InlineData("AM4", 90.0)]
        public void ALoopOrAnUprightChainFromACornerThatStays_IsNotMoved(string name, double value)
        {
            DxfBlockReference reference = Placed(Fixture("alongmore"), name);
            Assert.Throws<NotSupportedException>(() => Property(reference).Value = value);
        }

        private static void AssertHolds(DxfBlockTableRecord block, string line)
        {
            double[] wanted = line.Split(' ')
                .Skip(1)
                .Select(w => Convert.ToDouble(w, CultureInfo.InvariantCulture))
                .ToArray();
            Assert.Contains(block.Where(e => e.Visible).Select(Numbers), found =>
                found != null && wanted.Select((w, i) => Math.Abs(found[i + 1] - w)).All(off => off < 1E-5)
            );
        }

        private static DxfBlockReference Placed(DxfDatabase db, string name)
        {
            db.BlockTable[name].ConvertDimensionalConstraint("d1");
            var reference = new DxfBlockReference(new GeoPoint3(0, 0, 0), db.BlockTable[name]);
            db.ModelSpace.AppendEntity(reference);
            return reference;
        }

        private static DxfDynamicBlockReferenceProperty Property(DxfBlockReference reference) =>
            reference.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "d1");

        private static DxfDatabase Fixture(string name = "along")
        {
            System.Reflection.Assembly assembly = typeof(DxfDynamicBlockHungAlongTests).Assembly;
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

        // Each line and polyline as AutoCAD 2021 left it, a line as L and its ends, a polyline as P and its corners.
        private static void AssertShape(DxfBlockTableRecord block, string expected)
        {
            List<double[]> found = Sorted(block.Where(e => e.Visible).Select(Numbers).Where(n => n != null));
            List<double[]> wanted = Sorted(
                expected
                    .Split(';')
                    .Select(part => part.Trim().Split(' '))
                    .Select(words =>
                        new[] { words[0] == "L" ? 0.0 : 1.0 }
                            .Concat(words.Skip(1).Select(w => Convert.ToDouble(w, CultureInfo.InvariantCulture)))
                            .ToArray()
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

        private static double[] Numbers(DxfEntity entity)
        {
            if (entity is DxfLine line)
            {
                return new[] { 0.0, line.StartPoint.X, line.StartPoint.Y, line.EndPoint.X, line.EndPoint.Y };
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

        private static List<double[]> Sorted(IEnumerable<double[]> shapes) =>
            shapes
                .OrderBy(s => s[0])
                .ThenBy(s => s.Length)
                .ThenBy(s => Math.Round(s[1], 3))
                .ThenBy(s => Math.Round(s[2], 3))
                .ThenBy(s => Math.Round(s[3], 3))
                .ThenBy(s => Math.Round(s[4], 3))
                .ToList();
    }
}
