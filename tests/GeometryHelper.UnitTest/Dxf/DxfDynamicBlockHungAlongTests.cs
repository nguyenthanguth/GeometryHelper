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

        private static DxfBlockReference Placed(DxfDatabase db, string name)
        {
            db.BlockTable[name].ConvertDimensionalConstraint("d1");
            var reference = new DxfBlockReference(new GeoPoint3(0, 0, 0), db.BlockTable[name]);
            db.ModelSpace.AppendEntity(reference);
            return reference;
        }

        private static DxfDynamicBlockReferenceProperty Property(DxfBlockReference reference) =>
            reference.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "d1");

        private static DxfDatabase Fixture()
        {
            System.Reflection.Assembly assembly = typeof(DxfDynamicBlockHungAlongTests).Assembly;
            string found = assembly
                .GetManifestResourceNames()
                .Single(n => n.EndsWith(".Dxf.Data.Constraints.along.dxf.gz", StringComparison.Ordinal));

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
