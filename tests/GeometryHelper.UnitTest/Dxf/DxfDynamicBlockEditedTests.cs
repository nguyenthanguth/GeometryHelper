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
    /// A block with constraints solved again after its entities were edited, and its dimensional constraints changed and
    /// removed. The blocks B1 to B3 of <c>Dxf\Data\Constraints\dimensional.dxf.gz</c> AutoCAD 2021 made headless of our own
    /// lines with AUTOCONSTRAIN and DIMCONSTRAINT: B1 a rectangle 100 by 50 of d1 = 100 along its foot and d2 = d1/2 up its
    /// right side.
    /// </summary>
    public class DxfDynamicBlockEditedTests
    {
        private static DxfDatabase Fixture(string name = "dimensional")
        {
            System.Reflection.Assembly assembly = typeof(DxfDynamicBlockEditedTests).Assembly;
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

        private static List<DxfLine> Lines(DxfBlockTableRecord block) => block.OfType<DxfLine>().ToList();

        private static double Width(DxfBlockTableRecord block) =>
            Lines(block).Max(l => Math.Max(l.StartPoint.X, l.EndPoint.X))
            - Lines(block).Min(l => Math.Min(l.StartPoint.X, l.EndPoint.X));

        private static double Height(DxfBlockTableRecord block) =>
            Lines(block).Max(l => Math.Max(l.StartPoint.Y, l.EndPoint.Y))
            - Lines(block).Min(l => Math.Min(l.StartPoint.Y, l.EndPoint.Y));

        private static int Dimensions(DxfBlockTableRecord block) => block.OfType<DxfDimension>().Count();

        /// <summary>A rectangle 100 by 50 of one polyline, its sides level and upright, Width on its foot.</summary>
        private static DxfBlockTableRecord Rectangle(DxfDatabase db, out DxfPolyline rectangle)
        {
            var block = new DxfBlockTableRecord { Name = "R" };
            db.BlockTable.Add(block);
            rectangle = new DxfPolyline { Closed = true };
            rectangle.AddVertexAt(0, new GeoPoint2(0, 0), 0, 0, 0);
            rectangle.AddVertexAt(1, new GeoPoint2(100, 0), 0, 0, 0);
            rectangle.AddVertexAt(2, new GeoPoint2(100, 50), 0, 0, 0);
            rectangle.AddVertexAt(3, new GeoPoint2(0, 50), 0, 0, 0);
            block.AppendEntity(rectangle);

            foreach (int side in new[] { 0, 1, 2, 3 })
            {
                block.AddGeometricConstraint(
                    side % 2 == 0 ? DxfGeometricConstraintType.Horizontal : DxfGeometricConstraintType.Vertical,
                    DxfConstraintReference.Segment(rectangle, side)
                );
            }

            block.AddHorizontalConstraintParameter(
                "Width",
                string.Empty,
                DxfConstraintReference.Vertex(rectangle, 0),
                DxfConstraintReference.Vertex(rectangle, 1),
                -20
            );
            return block;
        }

        [Fact]
        public void AShapeMovedInABlock_TakesItsParameterAlong_AfterTheConstraintsAreSolvedAgain()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Rectangle(db, out DxfPolyline rectangle);
            for (int i = 0; i < 4; i++)
            {
                GeoPoint2 at = rectangle.GetPoint2dAt(i);
                rectangle.SetPointAt(i, new GeoPoint2(at.X + 20, at.Y + (at.Y > 0 ? 25 : 5)));
            }

            block.SolveConstraints();

            DxfBlockConstraintParameter width = block.ConstraintParameters.Single();
            Assert.Equal(100.0, width.Distance, 9);
            Assert.Equal(20.0, width.BasePoint.X, 9);
            Assert.Equal(120.0, width.EndPoint.X, 9);
            Assert.Equal(75.0, rectangle.GetPoint2dAt(2).Y, 9);
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            DxfDynamicBlockReferenceProperty property = insert.DynamicBlockReferencePropertyCollection.Single(p =>
                p.PropertyName == "Width"
            );
            Assert.Equal(100.0, (double)property.Value, 9);
        }

        [Fact]
        public void OneEndMovedOffItsLevelAndUprightSides_TheConstraintsAreMetAgain()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Rectangle(db, out DxfPolyline rectangle);
            rectangle.SetPointAt(1, new GeoPoint2(130, 10));

            block.SolveConstraints();

            Assert.Equal(rectangle.GetPoint2dAt(0).Y, rectangle.GetPoint2dAt(1).Y, 9);
            Assert.Equal(rectangle.GetPoint2dAt(1).X, rectangle.GetPoint2dAt(2).X, 9);
            Assert.Equal(
                rectangle.GetPoint2dAt(1).X - rectangle.GetPoint2dAt(0).X,
                block.ConstraintParameters.Single().Distance,
                9
            );
        }

        [Fact]
        public void ASideStretchedAgainstAParameter_IsPutBackToItsValue()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Rectangle(db, out DxfPolyline rectangle);
            rectangle.SetPointAt(1, new GeoPoint2(120, 0));
            rectangle.SetPointAt(2, new GeoPoint2(120, 50));

            block.SolveConstraints();

            Assert.Equal(100.0, rectangle.GetPoint2dAt(1).X - rectangle.GetPoint2dAt(0).X, 9);
            Assert.Equal(100.0, block.ConstraintParameters.Single().Distance, 9);
        }

        [Fact]
        public void SolvingABlockOfManyUnconstrainedLines_CostsWhatTheConstrainedEntitiesCost()
        {
            long best = long.MaxValue;

            // The best of three: the first solving of a process, on a machine with other work, came near the limit by itself.
            for (int run = 0; run < 3; run++)
            {
                var db = new DxfDatabase("AC1032");
                DxfBlockTableRecord block = Rectangle(db, out DxfPolyline rectangle);
                var last = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 0, 0));

                for (int i = 0; i < 200_000; i++)
                {
                    last = new DxfLine(new GeoPoint3(0, 100 + i, 0), new GeoPoint3(10, 100 + i, 0));
                    block.AppendEntity(last);
                }

                rectangle.SetPointAt(1, new GeoPoint2(120, 0));
                rectangle.SetPointAt(2, new GeoPoint2(120, 50));
                var watch = System.Diagnostics.Stopwatch.StartNew();

                block.SolveConstraints();

                best = System.Math.Min(best, watch.ElapsedMilliseconds);
                Assert.Equal(100.0, rectangle.GetPoint2dAt(1).X - rectangle.GetPoint2dAt(0).X, 9);
                Assert.Equal(10.0, last.EndPoint.X);
            }

            // Keeping every entity of the block, so that a refusal writes nothing, took 770 ms.
            Assert.InRange(best, 0, 400);
        }

        [Fact]
        public void ABlockOfNoConstraint_IsLeftAsItIs()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "P" };
            db.BlockTable.Add(block);
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 1, 0));
            block.AppendEntity(line);

            block.SolveConstraints();

            Assert.Equal(1.0, line.EndPoint.Y);
        }

        [Fact]
        public void ADimensionalConstraintSet_MovesTheGeometryWithWhatReadsIt()
        {
            DxfDatabase db = Fixture();
            DxfBlockTableRecord block = db.BlockTable["B1"];
            Assert.Equal(100.0, Width(block), 6);

            block.SetDimensionalConstraint("d1", "Span", null, "150");

            // d1 was picked from (0, 0): its side stays, as AutoCAD 2021 keeps the first point of the constraint.
            Assert.Equal(150.0, Width(block), 6);
            Assert.Equal(75.0, Height(block), 6);
            Assert.Equal(0.0, Lines(block).Min(l => Math.Min(l.StartPoint.X, l.EndPoint.X)), 6);
            Assert.Equal(0.0, Lines(block).Min(l => Math.Min(l.StartPoint.Y, l.EndPoint.Y)), 6);
            Assert.Throws<ArgumentException>(() => block.SetDimensionalConstraint("d1", "d1", null, "10"));
        }

        [Fact]
        public void ADimensionalConstraintRefused_WritesNothing()
        {
            DxfDatabase db = Fixture();
            DxfBlockTableRecord block = db.BlockTable["B1"];
            var before = new MemoryStream();
            db.Save(before);

            Assert.Throws<ArgumentOutOfRangeException>(() => block.SetDimensionalConstraint("d1", "d1", null, "-1"));
            Assert.Throws<ArgumentException>(() => block.SetDimensionalConstraint("d9", "d9", null, "10"));

            var after = new MemoryStream();
            db.Save(after);
            Assert.Equal(before.ToArray(), after.ToArray());
        }

        [Fact]
        public void ADimensionalConstraintRemoved_TakesItsDimension_AndLeavesTheGeometry()
        {
            DxfDatabase db = Fixture();
            DxfBlockTableRecord block = db.BlockTable["B1"];
            Assert.Equal(2, Dimensions(block));

            block.RemoveDimensionalConstraint("d1");

            Assert.Equal(1, Dimensions(block));
            Assert.Equal(100.0, Width(block), 6);
            Assert.Equal(50.0, Height(block), 6);
            Assert.Throws<ArgumentException>(() => block.RemoveDimensionalConstraint("d1"));
            block.SetDimensionalConstraint("d2", "d2", null, "80");
            Assert.Equal(80.0, Height(block), 6);
        }

        private static DxfDynamicBlockReferenceProperty Property(DxfBlockReference insert, string name) =>
            insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == name);

        private static DxfBlockReference Place(DxfDatabase db, DxfBlockTableRecord block)
        {
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            return insert;
        }

        [Fact]
        public void TheDimensionalConstraintsOfABlock_BecomeParameters_WithTheirNamesAndExpressions()
        {
            DxfDatabase db = Fixture();
            DxfBlockTableRecord block = db.BlockTable["B1"];

            DxfBlockConstraintParameter d1 = block.ConvertDimensionalConstraint("d1");
            DxfBlockConstraintParameter d2 = block.ConvertDimensionalConstraint("d2", 2);

            Assert.Equal(DxfConstraintParameterType.Horizontal, d1.Type);
            Assert.Equal(DxfConstraintParameterType.Vertical, d2.Type);
            Assert.Equal("d1/2", d2.Expression);
            Assert.Equal(2, d2.Grips);
            Assert.Equal(100.0, d1.Distance, 9);
            Assert.Equal(-10.0, d1.LabelOffset, 6);
            Assert.Equal(-15.0, d2.LabelOffset, 6);
            Assert.Equal(0, Dimensions(block));
            DxfBlockReference insert = Place(db, block);
            Property(insert, "d1").Value = 160.0;
            Assert.Equal(160.0, Width(db.BlockTable[insert.Name]), 6);
            Assert.Equal(80.0, Height(db.BlockTable[insert.Name]), 6);
            Assert.Throws<ArgumentException>(() => block.ConvertDimensionalConstraint("d1"));
        }

        [Fact]
        public void ARadiusAndADiameterOfABlock_BecomeParameters()
        {
            DxfDatabase db = Fixture();
            DxfBlockTableRecord block = db.BlockTable["B3"];

            DxfBlockConstraintParameter diameter = block.ConvertDimensionalConstraint("dia1");
            DxfBlockConstraintParameter radius = block.ConvertDimensionalConstraint("rad1");

            Assert.Equal(DxfConstraintParameterType.Diametric, diameter.Type);
            Assert.Equal(DxfConstraintParameterType.Radial, radius.Type);
            DxfBlockReference insert = Place(db, block);
            Property(insert, "dia1").Value = 30.0;
            Property(insert, "rad1").Value = 18.0;
            DxfBlockTableRecord placed = db.BlockTable[insert.Name];
            Assert.Equal(15.0, placed.OfType<DxfCircle>().Single().Radius, 9);
            Assert.Equal(18.0, placed.OfType<DxfArc>().Single().Radius, 9);
        }

        [Fact]
        public void AnAngleOfTwoLines_BecomesAnAngularParameter()
        {
            DxfDatabase db = Fixture();
            DxfBlockTableRecord block = db.BlockTable["B3"];
            double drawn = Math.Atan2(30, 60);

            DxfBlockConstraintParameter angle = block.ConvertDimensionalConstraint("ang1");

            Assert.Equal(DxfConstraintParameterType.Angular, angle.Type);
            Assert.Equal(0.0, angle.Vertex.Value.X, 6);
            Assert.Equal(0.0, angle.Vertex.Value.Y, 6);
            DxfBlockReference insert = Place(db, block);
            Assert.Equal(drawn, (double)Property(insert, "ang1").Value, 9);

            // AutoCAD 2021 at another value keeps the line along x and turns the other: its end as measured there.
            Property(insert, "ang1").Value = 0.7;
            List<DxfLine> lines = db.BlockTable[insert.Name].OfType<DxfLine>().ToList();
            Assert.Contains(lines, line => line.EndPoint.IsEqualTo(new GeoPoint3(80, 0, 0), new Tolerance(1E-6, 1E-6)));
            Assert.Contains(lines, line =>
                line.EndPoint.IsEqualTo(new GeoPoint3(51.30717368, 43.21543623, 0), new Tolerance(1E-6, 1E-6))
            );
        }

        [Fact]
        public void AnAlignedDistanceAndAnAngleOfThreePoints_BecomeParameters()
        {
            DxfDatabase db = Fixture();
            DxfBlockTableRecord block = db.BlockTable["B4"];

            DxfBlockConstraintParameter length = block.ConvertDimensionalConstraint("d1");
            DxfBlockConstraintParameter angle = block.ConvertDimensionalConstraint("ang1");

            Assert.Equal(DxfConstraintParameterType.Aligned, length.Type);
            Assert.Equal(DxfConstraintParameterType.Angular, angle.Type);
            Assert.Equal(100.0, angle.Vertex.Value.X, 6);
            DxfBlockReference insert = Place(db, block);
            Assert.Equal(100.0, (double)Property(insert, "d1").Value, 6);
            Assert.Equal(Math.PI / 4, (double)Property(insert, "ang1").Value, 6);
        }

        [Fact]
        public void APieceOfAnExplodedDynamicBlock_IsTaggedWithItsOwnHandle()
        {
            DxfDatabase db = Fixture();
            DxfBlockTableRecord block = db.BlockTable["B1"];
            block.ConvertDimensionalConstraint("d1");
            DxfBlockReference insert = Place(db, block);
            Property(insert, "d1").Value = 140.0;

            var pieces = insert.Explode().ToList();
            foreach (DxfEntity piece in pieces)
            {
                db.ModelSpace.AppendEntity(piece);
            }

            // AutoCAD 2021 translates the tag's handle to the copy; one still naming the block's entity dangles once PURGE
            // erases the block, and its AUDIT says "XData Handle Unknown".
            List<DxfEntity> tagged = pieces.Where(p => p.GetXDataForApplication("AcDbBlockRepETag") != null).ToList();
            Assert.NotEmpty(tagged);
            Assert.All(tagged, piece =>
                Assert.Equal(
                    piece.Handle,
                    piece.GetXDataForApplication("AcDbBlockRepETag").Single(g => g.TypeCode == 1005).Value
                )
            );
        }

        [Theory]
        [InlineData("d1", 50.0, 80.0, 100.0, 80.0)]
        [InlineData("d2", 100.0, 150.0, 150.0, 50.0)]
        public void ADistanceFromALine_BecomesAParameterAnInsertIsSetBy(
            string name,
            double own,
            double value,
            double width,
            double height
        )
        {
            DxfDatabase db = Fixture();
            DxfBlockTableRecord block = db.BlockTable["B2"];

            DxfBlockConstraintParameter made = block.ConvertDimensionalConstraint(name);
            DxfBlockReference insert = Place(db, block);
            Property(insert, name).Value = value;

            Assert.Equal(DxfConstraintParameterType.Aligned, made.Type);
            Assert.Equal(own, made.Distance, 6);
            List<GeoPoint3> ends = db.BlockTable[insert.Name]
                .OfType<DxfLine>()
                .SelectMany(l => new[] { l.StartPoint, l.EndPoint })
                .ToList();
            Assert.Equal(width, ends.Max(p => p.X) - ends.Min(p => p.X), 6);
            Assert.Equal(height, ends.Max(p => p.Y) - ends.Min(p => p.Y), 6);
        }

        // The blocks of angles.dxf.gz, each of two lines and ang1 between them, and what AutoCAD 2021 made of the lines when
        // -PARAMETERS set ang1 to 90: G2 lines along x and to (60, 30), the second picked first; G3 lines that do not meet;
        // G7 and G8 two skew lines picked one way and the other; T2 an angle of three points picked clockwise.
        public static TheoryData<string, double[], double[]> AnglesAtNinety =>
            new TheoryData<string, double[], double[]>
            {
                { "G2", new[] { 0.0, 0, 80, 0 }, new[] { 0.0, 0, 0, 67.08203932 } },
                { "G3", new[] { 20.0, 0, 80, 0 }, new[] { 0, 22.36067977, 0, 67.08203932 } },
                { "G7", new[] { 0.0, 0, 80, 20 }, new[] { 0, 0, -18.94263787, 75.77055147 } },
                { "G8", new[] { 0.0, 0, 50, 60 }, new[] { 0, 0, 63.34914959, -52.79095799 } },
                { "T2", new[] { 100.0, 0, 140, 50 }, new[] { 100, 0, 148.29406872, -38.63525497 } },
            };

        private static void AssertLines(DxfBlockTableRecord block, params double[][] expected)
        {
            foreach (double[] e in expected)
            {
                Assert.Contains(Lines(block), l =>
                    Math.Abs(l.StartPoint.X - e[0]) < 1E-6
                    && Math.Abs(l.StartPoint.Y - e[1]) < 1E-6
                    && Math.Abs(l.EndPoint.X - e[2]) < 1E-6
                    && Math.Abs(l.EndPoint.Y - e[3]) < 1E-6
                );
            }
        }

        [Theory]
        [MemberData(nameof(AnglesAtNinety))]
        public void AConvertedAngle_IsSetAsAutoCadSetsIt(string name, double[] first, double[] second)
        {
            DxfDatabase db = Fixture("angles");
            DxfBlockTableRecord block = db.BlockTable[name];

            block.ConvertDimensionalConstraint("ang1");

            DxfBlockReference insert = Place(db, block);
            double drawn = (double)Property(insert, "ang1").Value;
            Assert.InRange(drawn, 0.0, Math.PI);
            Property(insert, "ang1").Value = Math.PI / 2;
            AssertLines(db.BlockTable[insert.Name], first, second);
        }

        [Theory]
        [MemberData(nameof(AnglesAtNinety))]
        public void ADimensionalAngleSet_TurnsTheLineAutoCadTurns(string name, double[] first, double[] second)
        {
            DxfDatabase db = Fixture("angles");
            DxfBlockTableRecord block = db.BlockTable[name];

            block.SetDimensionalConstraint("ang1", "ang1", null, "90");

            AssertLines(block, first, second);
        }

        [Fact]
        public void APieceCopiedWithinItsDynamicBlock_IsGivenATagOfItsOwn()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "D" };
            db.BlockTable.Add(block);
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            block.AppendEntity(line);
            block.AddLinearParameter("L1", "", new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0), -10, null);

            var copy = (DxfLine)line.Clone();
            block.AppendEntity(copy);
            block.AddLinearParameter("L2", "", new GeoPoint3(0, 0, 0), new GeoPoint3(0, 50, 0), -10, null);

            List<string> tags = block
                .Select(e => e.GetXDataForApplication("AcDbBlockRepETag").Single(g => g.TypeCode == 1071).Value)
                .ToList();
            Assert.Equal(tags.Count, tags.Distinct().Count());
            Assert.All(block, e =>
                Assert.Equal(
                    e.Handle,
                    e.GetXDataForApplication("AcDbBlockRepETag").Single(g => g.TypeCode == 1005).Value
                )
            );
        }

        private const double Degree = Math.PI / 180.0;

        /// <summary>Lines of 100 along x and at 30 degrees from one point, A the angle between them.</summary>
        private static DxfBlockTableRecord Wedge(DxfDatabase db)
        {
            var block = new DxfBlockTableRecord { Name = "W" };
            db.BlockTable.Add(block);
            var first = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            var second = new DxfLine(
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100 * Math.Cos(30 * Degree), 100 * Math.Sin(30 * Degree), 0)
            );
            block.AppendEntity(first);
            block.AppendEntity(second);
            block.AddGeometricConstraint(
                DxfGeometricConstraintType.Coincident,
                DxfConstraintReference.StartOf(first),
                DxfConstraintReference.StartOf(second)
            );
            block.AddGeometricConstraint(DxfGeometricConstraintType.Horizontal, DxfConstraintReference.Object(first));
            block.AddGeometricConstraint(DxfGeometricConstraintType.Fix, DxfConstraintReference.Object(first));
            block.AddAngularConstraintParameter(
                "A",
                string.Empty,
                DxfConstraintReference.StartOf(first),
                DxfConstraintReference.EndOf(first),
                DxfConstraintReference.EndOf(second),
                30
            );
            return block;
        }

        private static DxfBlockConstraintParameter Give(
            DxfBlockTableRecord block,
            DxfBlockParameterValueSet set,
            string expression = null
        )
        {
            DxfBlockConstraintParameter a = block.ConstraintParameters.Single();
            return block.SetConstraintParameter(a, a.Name, a.Description, expression ?? a.Expression, set, a.Grips);
        }

        [Fact]
        public void AnAngleIsGivenAListOfValues_AndAnInsertTakesTheNearest()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Wedge(db);

            Give(block, DxfBlockParameterValueSet.List(new[] { 30 * Degree, 45 * Degree, 90 * Degree }));

            Assert.Equal(3, block.ConstraintParameters.Single().ValueSet.Values.Count);
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            DxfDynamicBlockReferenceProperty a = insert.DynamicBlockReferencePropertyCollection.Single(p =>
                p.PropertyName == "A"
            );
            Assert.Equal(3, a.GetAllowedValues().Length);
            a.Value = 80 * Degree;
            Assert.Equal(90 * Degree, (double)a.Value, 9);
        }

        // What AutoCAD 2021 read of the library's own blocks set to these radians, in this order (accoreconsole).
        [Theory]
        [InlineData(false, 1.0, 45.0)]
        [InlineData(false, 3.0, 200.0)]
        [InlineData(false, 5.5, 30.0)]
        [InlineData(true, 1.0, 60.0)]
        [InlineData(true, 4.0, 120.0)]
        public void AnAngleSetOffItsValueSet_IsTakenAsAutoCadTakesIt(bool steps, double asked, double degrees)
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Wedge(db);
            Give(
                block,
                steps
                    ? DxfBlockParameterValueSet.Increments(0, 120 * Degree, 15 * Degree)
                    : DxfBlockParameterValueSet.List(new[] { 30 * Degree, 45 * Degree, 90 * Degree, 200 * Degree })
            );
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            DxfDynamicBlockReferenceProperty a = insert.DynamicBlockReferencePropertyCollection.Single(p =>
                p.PropertyName == "A"
            );

            a.Value = asked;

            Assert.Equal(degrees * Degree, (double)a.Value, 9);
        }

        [Fact]
        public void AnAngleWhoseSetIsTakenOff_TakesAnyValueAgain()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Wedge(db);
            Give(block, DxfBlockParameterValueSet.Increments(0, 120 * Degree, 15 * Degree));
            Assert.Equal(15 * Degree, block.ConstraintParameters.Single().ValueSet.Increment, 12);

            Give(block, null);

            Assert.Null(block.ConstraintParameters.Single().ValueSet);
        }

        [Fact]
        public void AnAngleOutsideItsValueSet_OrASetBeyondATurn_IsRefused()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Wedge(db);

            Assert.Throws<ArgumentException>(() =>
                Give(block, DxfBlockParameterValueSet.List(new[] { 45 * Degree, 90 * Degree }))
            );
            Assert.Throws<ArgumentException>(() =>
                Give(block, DxfBlockParameterValueSet.List(new[] { 30 * Degree, 400 * Degree }))
            );
            Assert.Null(block.ConstraintParameters.Single().ValueSet);
        }
    }
}
