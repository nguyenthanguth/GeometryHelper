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
    /// What stands and what goes with it where a dimensional constraint is set and other constraints hold the lines. The
    /// blocks of <c>Dxf\Data\Constraints\arms.dxf.gz</c> and <c>free.dxf.gz</c> AutoCAD 2021 made headless of our own
    /// lines, one a case: an angle ang1 with arms held upright, fixed, parallel, perpendicular, level by two points, equal
    /// or collinear (<c>across.dxf.gz</c>: level by a point of each arm), and a distance d1 along a rectangle or a line with lines free at a corner of it. The answers are those
    /// AutoCAD gave where -PARAMETERS set the value.
    /// </summary>
    public class DxfDynamicBlockHeldLinesTests
    {
        public static TheoryData<string, string> Arms() =>
            new TheoryData<string, string>
            {
                { "A0", "L 0 0 91.961524 -39.282032; L 0 0 80 60" },
                { "AH", "L 0 0 100 0; L 0 0 50 86.60254" },
                { "AF", "L 0 0 100 0; L 0 0 50 86.60254" },
                { "AH2", "L 0 0 100 0; L 0 0 50 86.60254" },
                { "APf", "L 0 -40 100 -40; L 0 0 100 0; L 0 0 50 86.60254" },
                { "APh", "L 0 -40 100 -40; L 0 0 100 0; L 0 0 50 86.60254" },
                { "AQf", "L 120 -20 120 40; L 0 0 100 0; L 0 0 50 86.60254" },
                { "AE", "L 0 -40 100 -40; L 0 0 91.961524 -39.282032; L 0 0 80 60" },
                { "AEf", "L 0 -40 100 -40; L 0 0 91.961524 -39.282032; L 0 0 80 60" },
                { "ACf", "L 120 0 200 0; L 0 0 100 0; L 0 0 50 86.60254" },
                { "AC0", "L 110.353829 -47.138439 183.923048 -78.564065; L 0 0 91.961524 -39.282032; L 0 0 80 60" },
                { "A1F", "L 0 0 91.961524 -39.282032; L 0 0 80 60" },
                { "UV", "L 0 0 0 100; L 0 0 86.60254 50" },
                { "U0", "L -11.961524 99.282032 0 0; L 0 0 80 60" },
            };

        public static TheoryData<string, string, string> Corners() =>
            new TheoryData<string, string, string>
            {
                { "S5", "150", "L 150 50 180 80; L 0 0 0 50; L 0 50 150 50; L 150 0 150 50; L 0 0 150 0" },
                { "S6", "150", "L 100 50 130 80; L -50 0 -50 50; L -50 50 100 50; L 100 0 100 50; L -50 0 100 0" },
                {
                    "F1",
                    "150",
                    "L 180 80 210 70; L 150 50 180 80; L 0 0 0 50; L 0 50 150 50; L 150 0 150 50; L 0 0 150 0"
                },
                { "F2", "150", "L 130 50 150 50; L 0 0 0 50; L 0 50 150 50; L 150 0 150 50; L 0 0 150 0" },
                { "F3", "150", "L 150 50 180 80; L 0 0 0 50; L 0 50 150 50; L 150 0 150 50; L 0 0 150 0" },
                {
                    "F4",
                    "150",
                    "L 150 0 180 -30; L 150 50 180 80; L 0 0 0 50; L 0 50 150 50; L 150 0 150 50; L 0 0 150 0"
                },
                { "F5", "150", "L 150 0 180 40; L 0 0 150 0" },
                { "F6", "150", "L -20 30 0 0; L 150 0 180 40; L 0 0 150 0" },
                { "F7", "150", "L 100 0 130 40; L -50 0 100 0" },
                { "F8", "150", "L 50 50 60 80; L 0 0 0 50; L 0 50 150 50; L 150 0 150 50; L 0 0 150 0" },
                { "F10", "150", "A 170 50 20; L 0 0 0 50; L 0 50 150 50; L 150 0 150 50; L 0 0 150 0" },
                { "F11", "150", "C 150 50 10; L 0 0 0 50; L 0 50 150 50; L 150 0 150 50; L 0 0 150 0" },
                { "F12", "80", "L 100 80 130 110; L 0 0 0 80; L 0 80 100 80; L 100 0 100 80; L 0 0 100 0" },
                { "F13", "150", "L 150 25 180 40; L 0 0 0 50; L 0 50 150 50; L 150 0 150 50; L 0 0 150 0" },
            };

        // AutoCAD 2021 works these otherwise than the lines alone say, each by a rule no other case bears out, so they are
        // refused rather than guessed: a fixed side beside the one measured (W1), a diagonal from the corner that stays
        // (V0), a level line going on as a free segment (U0), an angle to a hung line that does not meet its other arm
        // (P652), a hung line inside a side whose end moves (HA26c, RF13a), a triangle with a right corner (HA70d), a
        // hung line at the end a distance keeps (S1), a stair's riser (M417), and hung lines at a turning arm or at a
        // corner a distance is read from (FB_60, FOt006, MtAL150).
        [Theory]
        [InlineData("refused-sides", "W1", "d1", "104")]
        [InlineData("refused-sides", "V0", "d1", "50")]
        [InlineData("refused-sides", "U0", "d1", "100.1")]
        [InlineData("refused-angle", "P652", "ang1", "45;30")]
        [InlineData("refused-fk", "HA26c", "ang1", "20")]
        [InlineData("refused-fk", "RF13a", "ang1", "60")]
        [InlineData("refused-fk", "HA70d", "ang1", "90;75")]
        [InlineData("refused-gd", "S1", "d1;d2", "32;5")]
        [InlineData("refused-fa", "FB_60", "d1", "60")]
        [InlineData("refused-ff", "FOt006", "d1", "60")]
        [InlineData("refused-m4", "M417", "d1", "266")]
        [InlineData("refused-fd", "MtAL150", "d1", "150")]
        public void APlaceAutoCadWorksOtherwise_IsRefused(string fixture, string name, string parameters, string values)
        {
            DxfDatabase db = Fixture(fixture);
            DxfBlockTableRecord block = db.BlockTable[name];
            string[] names = parameters.Split(';');

            Assert.Throws<NotSupportedException>(() =>
            {
                string[] set = values.Split(';');

                for (int k = 0; k < set.Length; k++)
                {
                    string parameter = names[k % names.Length];
                    block.SetDimensionalConstraint(parameter, parameter, null, set[k]);
                }
            });
        }

        [Theory]
        [MemberData(nameof(Arms))]
        public void AnAngleSet_TurnsTheArmAutoCadTurned(string name, string expected)
        {
            DxfDatabase db = Fixture("arms");
            DxfBlockTableRecord block = db.BlockTable[name];

            block.SetDimensionalConstraint("ang1", "ang1", null, "60");

            Same(expected, block);
        }

        [Theory]
        [MemberData(nameof(Arms))]
        public void AnAngleConverted_IsSetOnAnInsertAsAutoCadSetIt(string name, string expected)
        {
            DxfDatabase db = Fixture("arms");

            Same(expected, SetOnAnInsert(db, name, "ang1", Math.PI / 3));
        }

        [Theory]
        [InlineData("AP0")]
        [InlineData("APr")]
        [InlineData("AQ0")]
        public void AnAngleWhoseArmIsFollowedByAFreeLine_IsRefused_AndNothingWritten(string name)
        {
            // AutoCAD 2021 turns the second arm and the free line with it.
            DxfDatabase db = Fixture("arms");
            string before = db.ToText();

            Assert.Throws<NotSupportedException>(() =>
                db.BlockTable[name].SetDimensionalConstraint("ang1", "ang1", null, "60")
            );
            Assert.Equal(before, db.ToText());
        }

        [Fact]
        public void AnAngleWhoseArmsAreLevelByAPointOfEach_IsRefused_AndNothingWritten()
        {
            // AutoCAD 2021 keeps the line picked first and turns the level one about its far end, which stays level with the
            // start of the first: (100, 0) stays and (0, 0) goes to (8.04, 39.28). The library turned the first.
            DxfDatabase db = Fixture("across");
            string before = db.ToText();

            Assert.Throws<NotSupportedException>(() =>
                db.BlockTable["X1"].SetDimensionalConstraint("ang1", "ang1", null, "60")
            );
            Assert.Equal(before, db.ToText());
        }

        [Theory]
        [MemberData(nameof(Corners))]
        public void ADistanceSet_TakesTheFreeLinesAtItsCornerAsAutoCadTookThem(
            string name,
            string value,
            string expected
        )
        {
            DxfDatabase db = Fixture("free");
            DxfBlockTableRecord block = db.BlockTable[name];

            block.SetDimensionalConstraint("d1", "d1", null, value);

            Same(expected, block);
        }

        [Theory]
        [MemberData(nameof(Corners))]
        public void ADistanceConverted_TakesTheFreeLinesOfAnInsertAsAutoCadTookThem(
            string name,
            string value,
            string expected
        )
        {
            DxfDatabase db = Fixture("free");

            Same(expected, SetOnAnInsert(db, name, "d1", double.Parse(value, CultureInfo.InvariantCulture)));
        }

        [Theory]
        [InlineData("F9", "150")]
        public void ADistanceThatWouldStretchAHeldPost_IsRefused_AndNothingWritten(string name, string value)
        {
            // AutoCAD 2021 slides the corner of F9 along its fixed line.
            DxfDatabase db = Fixture("free");
            string before = db.ToText();

            Assert.Throws<NotSupportedException>(() =>
                db.BlockTable[name].SetDimensionalConstraint("d1", "d1", null, value)
            );
            Assert.Equal(before, db.ToText());
        }

        [Theory]
        [InlineData("arms")]
        [InlineData("free")]
        [InlineData("lines")]
        [InlineData("dimensional")]
        [InlineData("angles")]
        [InlineData("across")]
        public void SolveConstraintsOfAnUneditedBlock_WritesNothing(string fixture)
        {
            DxfDatabase db = Fixture(fixture);
            string before = db.ToText();
            int solved = 0;

            foreach (DxfBlockTableRecord block in db.BlockTable.Where(b => b.GeometricConstraints.Count > 0).ToList())
            {
                block.SolveConstraints();
                solved++;
            }

            Assert.True(solved > 0);
            Assert.Equal(before, db.ToText());
        }

        // AutoCAD 2021's answers for the angle of 80 by 60 to the level line, set in the Parameters Manager.
        [Theory]
        [InlineData("0", "L 0 0 80 60; L 0 0 80 60")]
        [InlineData("0.001", "L 0 0 80.001047 59.998604; L 0 0 80 60")]
        [InlineData("180", "L -80 -60 0 0; L 0 0 80 60")]
        [InlineData("360", "L 0 0 80 60; L 0 0 80 60")]
        [InlineData("400", "L 0 0 99.850812 -5.460342; L 0 0 80 60")]
        [InlineData("-30", "L 0 0 39.282032 91.961524; L 0 0 80 60")]
        [InlineData("-90", "L -60 80 0 0; L 0 0 80 60")]
        [InlineData("-200", "L -54.654201 -83.743169 0 0; L 0 0 80 60")]
        public void AnAngleOfAnyValue_IsTakenAsAutoCadTakesIt(string value, string expected)
        {
            DxfDatabase db = Fixture("arms");
            DxfBlockTableRecord block = db.BlockTable["A0"];

            block.SetDimensionalConstraint("ang1", "ang1", null, value);

            Same(expected, block);
        }

        [Fact]
        public void AnAngleSetBelowNought_IsSolvedAndSetAgain()
        {
            DxfDatabase db = Fixture("arms");
            DxfBlockTableRecord block = db.BlockTable["A0"];
            block.SetDimensionalConstraint("ang1", "ang1", null, "-30");
            string set = db.ToText();

            block.SolveConstraints();

            Assert.Equal(set, db.ToText());
            block.SetDimensionalConstraint("ang1", "ang1", null, "60");
            Same("L 0 0 91.961524 -39.282032; L 0 0 80 60", block);
        }

        [Fact]
        public void ConstraintsMetOnlyByACircleShrunkToNothing_AreRefused_AndNothingWritten()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "Z" };
            db.BlockTable.Add(block);
            var line = new DxfLine(new GeoPoint3(-50, 0, 0), new GeoPoint3(50, 0, 0));
            var circle = new DxfCircle(new GeoPoint3(0, 10, 0), GeoVector3.ZAxis, 10);
            block.AppendEntity(line);
            block.AppendEntity(circle);
            block.AddGeometricConstraint(DxfGeometricConstraintType.Fix, DxfConstraintReference.CentreOf(circle));
            block.AddGeometricConstraint(
                DxfGeometricConstraintType.Tangent,
                DxfConstraintReference.Object(line),
                DxfConstraintReference.Object(circle)
            );

            // The line moved through the centre: a circle of radius nought alone would touch it.
            line.StartPoint = new GeoPoint3(-50, 10, 0);
            line.EndPoint = new GeoPoint3(50, 10, 0);
            block.AddGeometricConstraint(DxfGeometricConstraintType.Fix, DxfConstraintReference.StartOf(line));
            block.AddGeometricConstraint(DxfGeometricConstraintType.Fix, DxfConstraintReference.EndOf(line));
            string before = db.ToText();

            Assert.Throws<NotSupportedException>(() => block.SolveConstraints());
            Assert.Equal(before, db.ToText());
        }

        [Theory]
        [InlineData(0.1)]
        [InlineData(0.0)]
        public void SolveConstraintsAfterAConstrainedSegmentIsBulged_IsRefused_AndNothingWritten(double off)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "Bulged" };
            db.BlockTable.Add(block);
            var plate = new DxfPolyline { Closed = true };
            double[] corners = { 0, 0, 1002.7, 0, 1002.7, 50.3, 0, 50.3 };

            for (int i = 0; i < 4; i++)
            {
                plate.AddVertexAt(i, new GeoPoint2(corners[2 * i] + off, corners[2 * i + 1] + off), 0, 0, 0);
            }

            block.AppendEntity(plate);

            for (int i = 0; i < 4; i++)
            {
                block.AddGeometricConstraint(
                    i % 2 == 0 ? DxfGeometricConstraintType.Horizontal : DxfGeometricConstraintType.Vertical,
                    DxfConstraintReference.Segment(plate, i)
                );
            }

            // The segment's ends are where they were: the constraints' network written again says nothing new.
            plate.SetBulgeAt(0, 0.3);
            string before = db.ToText();

            var refused = Assert.Throws<NotSupportedException>(() => block.SolveConstraints());

            Assert.Contains("was changed after it was constrained", refused.Message);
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
            System.Reflection.Assembly assembly = typeof(DxfDynamicBlockHeldLinesTests).Assembly;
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

        // Lines ("L x y x y"), circles ("C x y r") and arcs ("A x y r"), a line's ends the lower first, in order.
        private static void Same(string expected, DxfBlockTableRecord block)
        {
            List<double[]> wanted = Sorted(
                expected
                    .Split(';')
                    .Select(part => part.Trim().Split(' '))
                    .Select(words =>
                        new[] { "LCA".IndexOf(words[0], StringComparison.Ordinal) + 0.0 }
                            .Concat(words.Skip(1).Select(w => double.Parse(w, CultureInfo.InvariantCulture)))
                            .ToArray()
                    )
            );
            var shapes = new List<double[]>();

            foreach (DxfEntity entity in block)
            {
                if (entity is DxfLine line)
                {
                    GeoPoint3 a = line.StartPoint,
                        b = line.EndPoint;

                    if (a.X > b.X + 1E-6 || Math.Abs(a.X - b.X) <= 1E-6 && a.Y > b.Y)
                    {
                        (a, b) = (b, a);
                    }

                    shapes.Add(new[] { 0.0, a.X, a.Y, b.X, b.Y });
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
