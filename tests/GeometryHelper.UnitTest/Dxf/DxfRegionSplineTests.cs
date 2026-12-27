using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfRegionSplineSamples;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Regions edged by splines, against AutoCAD 2021 (accoreconsole): made of splines, read from AutoCAD's ACIS data,
    /// written for every version, combined, moved and exploded. The splines are the ones AutoCAD fitted through
    /// (0, 0), (20, 5), (25, 20), (10, 30), (-5, 15) closed, and through (0, 0), (10, 8), (20, 8), (30, 0) open. AutoCAD's
    /// areas are within 2E-5 of the integral along the curve, which the numbers here are checked within.
    /// </summary>
    public class DxfRegionSplineTests
    {
        private static readonly Tolerance Tol = new Tolerance(1e-3, 1e-5);

        public static readonly string[] Versions = { "AC1015", "AC1018", "AC1021", "AC1024", "AC1027", "AC1032" };

        public static IEnumerable<object[]> EveryVersion() => Versions.Select(v => new object[] { v });

        private static GeoPoint3 P(double x, double y) => new GeoPoint3(x, y, 0);

        private static DxfLine Line(double x0, double y0, double x1, double y1) => new DxfLine(P(x0, y0), P(x1, y1));

        private static DxfRegionShape Shape(params DxfCurve[] curves) => DxfRegionShape.Create(curves, null, Tol);

        // R1, the closed spline alone, and R2, the open one and the line back, each moved along x.
        private static DxfRegionShape Closed(double dx = 0) => Shape(ClosedSpline(dx));

        private static DxfRegionShape Open(double dx = 0) => Shape(OpenSpline(dx), Line(dx + 30, 0, dx, 0));

        private static DxfRegionShape Disc(double x, double y, double r) =>
            Shape(new DxfCircle(P(x, y), new GeoVector3(0, 0, 1), r));

        private static DxfRegionShape Box(double x0, double y0, double x1, double y1) =>
            Shape(Line(x0, y0, x1, y0), Line(x1, y0, x1, y1), Line(x1, y1, x0, y1), Line(x0, y1, x0, y0));

        private static DxfRegionShape Unite(DxfRegionShape a, DxfRegionShape b) =>
            DxfRegionShape.Unite(new[] { a, b }, Tol);

        private static DxfRegionShape Subtract(DxfRegionShape a, DxfRegionShape b) =>
            DxfRegionShape.Subtract(new[] { a }, new[] { b }, Tol);

        private static DxfRegionShape Intersect(DxfRegionShape a, DxfRegionShape b) =>
            DxfRegionShape.Intersect(new[] { a, b }, Tol);

        private static void AssertMeasures(double area, double perimeter, DxfRegionShape shape)
        {
            Assert.InRange(shape.Area, area * (1 - 2e-5), area * (1 + 2e-5));
            Assert.InRange(shape.Perimeter, perimeter - 2e-4, perimeter + 2e-4);
        }

        private static List<DxfCurve> CurvesOf(DxfRegionShape shape) => shape.Loops.SelectMany(l => l.Curves).ToList();

        private static int Points(DxfSpline spline) => spline.NurbsData.GetControlPoints().Count;

        private static int Flags(DxfSpline spline) =>
            (spline.Closed ? 1 : 0)
            | (spline.NurbsData.Periodic ? 2 : 0)
            | (spline.NurbsData.Rational ? 4 : 0)
            | (spline.IsPlanar ? 8 : 0);

        [Fact]
        public void ARegionOfAClosedSpline_HasTheAreaAndThePerimeterAutoCadGives()
        {
            DxfRegionShape shape = Closed();

            AssertMeasures(741.6562, 97.4076, shape);
            DxfSpline spline = Assert.IsType<DxfSpline>(Assert.Single(CurvesOf(shape)));
            Assert.True(spline.Closed);
            Assert.Equal(8, Points(spline));
            AssertMeasures(178.9332, 66.0721, Open());
        }

        [Fact]
        public void AutoCadsSabOfAClosedSpline_IsReadAsTheSpline()
        {
            DxfRegionShape shape = new DxfRegionShape(AcisReader.FromSab(Convert.FromBase64String(ClosedSab)));

            AssertMeasures(741.6562, 97.4076, shape);
            DxfSpline spline = Assert.IsType<DxfSpline>(Assert.Single(CurvesOf(shape)));
            Assert.Equal(ClosedSpline(0).NurbsData.GetKnots(), spline.NurbsData.GetKnots());
            Assert.Equal(11, Flags(spline));
        }

        [Fact]
        public void AutoCadsSatOfAnOpenSplineAndALine_IsReadWithTheSplineInItsOwnDirection()
        {
            DxfRegionShape shape = new DxfRegionShape(AcisReader.FromSat(OpenSat));

            AssertMeasures(178.9332, 66.0721, shape);
            DxfSpline spline = Assert.Single(CurvesOf(shape).OfType<DxfSpline>());

            // AutoCAD's Explode gives it from (100, 0) to (130, 0), as it was drawn, against the way the loop runs.
            Assert.Equal(100.0, spline.StartPoint.X, 9);
            Assert.Equal(130.0, spline.EndPoint.X, 9);
            Assert.Equal(8, Flags(spline));
        }

        [Theory]
        [MemberData(nameof(EveryVersion))]
        public void ARegionOfSplines_WrittenAndReadAgain_IsTheSame_AndExplodesIntoItsSpline(string version)
        {
            var database = new DxfDatabase(version);
            database.ModelSpace.AppendEntity(DxfUnknownEntity.CreateRegion(Closed(), database));
            database.ModelSpace.AppendEntity(DxfUnknownEntity.CreateRegion(Open(100), database));
            var stream = new MemoryStream();
            DwgWriter.Write(database, stream, version);

            foreach (
                DxfDatabase read in new[]
                {
                    DxfDatabase.Parse(database.ToText()),
                    DwgReader.Open(new MemoryStream(stream.ToArray())),
                }
            )
            {
                List<DxfUnknownEntity> regions = read.ModelSpace.OfType<DxfUnknownEntity>().ToList();
                AssertMeasures(741.6562, 97.4076, regions[0].GetRegionShape());
                AssertMeasures(178.9332, 66.0721, regions[1].GetRegionShape());
                DxfSpline spline = Assert.IsType<DxfSpline>(Assert.Single(regions[0].Explode()));
                Assert.Equal(11, Flags(spline));
                Assert.Equal(ClosedSpline(0).NurbsData.GetKnots(), spline.NurbsData.GetKnots());
                DxfSpline open = Assert.Single(regions[1].Explode().OfType<DxfSpline>());
                Assert.Equal(6, Points(open));
                Assert.Equal(100.0, open.StartPoint.X, 9);
            }
        }

        // AutoCAD 2021's areas and perimeters of the same booleans of the same regions.
        [Theory]
        [InlineData("circle, union", 857.4996, 111.7982, 3)]
        [InlineData("circle, subtract", 656.4377, 100.7464, 3)]
        [InlineData("circle, intersect", 85.2176, 35.8749, 2)]
        [InlineData("box over the seam, union", 771.8861, 103.9723, 4)]
        [InlineData("box over the seam, subtract", 705.8861, 101.2352, 4)]
        [InlineData("two closed, union", 1044.9895, 117.7665, 3)]
        [InlineData("two closed, intersect", 438.3221, 77.0487, 3)]
        [InlineData("two closed, subtract", 303.3322, 92.5556, 4)]
        [InlineData("open and disc, union", 235.4818, 72.9217, 4)]
        [InlineData("open and disc, intersect", 56.5487, 30.8496, 0)]
        public void SplineRegionsCombined_AreAsAutoCadCombinesThem(
            string which,
            double area,
            double perimeter,
            int pieces
        )
        {
            DxfRegionShape made;

            switch (which)
            {
                case "circle, union":
                    made = Unite(Closed(), Disc(25, 20, 8));
                    break;
                case "circle, subtract":
                    made = Subtract(Closed(100), Disc(125, 20, 8));
                    break;
                case "circle, intersect":
                    made = Intersect(Closed(200), Disc(225, 20, 8));
                    break;
                case "box over the seam, union":
                    made = Unite(Closed(300), Box(297, -3, 308, 3));
                    break;
                case "box over the seam, subtract":
                    made = Subtract(Closed(400), Box(397, -3, 408, 3));
                    break;
                case "two closed, union":
                    made = Unite(Closed(500), Closed(510));
                    break;
                case "two closed, intersect":
                    made = Intersect(Closed(600), Closed(610));
                    break;
                case "two closed, subtract":
                    made = Subtract(Closed(700), Closed(710));
                    break;
                case "open and disc, union":
                    made = Unite(Open(), Disc(15, 0, 6));
                    break;
                default:
                    made = Intersect(Open(), Disc(15, 0, 6));
                    break;
            }

            AssertMeasures(area, perimeter, made);

            if (pieces > 0)
            {
                Assert.Equal(pieces, CurvesOf(made).Count);
            }
        }

        [Fact]
        public void AClosedSplineGoneRoundOverItsSeam_IsLeftInTwoThere_AsAutoCadLeavesIt()
        {
            List<DxfSpline> splines = CurvesOf(Unite(Closed(), Disc(25, 20, 8))).OfType<DxfSpline>().ToList();

            // AutoCAD's Explode: from (20.2313, 26.4234) to the seam (0, 0) with 6 points, and on to (24.5832, 12.0109) with 5.
            Assert.Equal(new[] { 6, 5 }, splines.Select(Points));
            Assert.Equal(20.2313, splines[0].StartPoint.X, 4);
            Assert.Equal(0.0, splines[0].EndPoint.DistanceTo(splines[1].StartPoint), 9);
            Assert.Equal(12.0109, splines[1].EndPoint.Y, 4);
        }

        // Two regions of the open spline, one cut off at x = 818 and one from x = 812 on, share it between the two.
        [Fact]
        public void TwoRegionsSharingPartOfASpline_AreUnitedAlongIt_TheFirstKeptToItsEnd()
        {
            DxfRegionShape made = Unite(
                Intersect(Open(800), Box(795, -5, 818, 20)),
                Intersect(Open(800), Box(812, -5, 835, 20))
            );

            AssertMeasures(178.9335, 66.0721, made);
            List<DxfSpline> splines = CurvesOf(made).OfType<DxfSpline>().ToList();
            Assert.Equal(2, splines.Count);
            Assert.All(splines, s => Assert.Equal(5, Points(s)));
            Assert.Contains(splines, s => Math.Abs(s.EndPoint.X - 818) < 1e-6);
        }

        [Theory]
        [InlineData("same", 178.9332, 66.0721, 1)]
        [InlineData("a ten thousandth off", 178.9332, 66.0721, 1)]
        public void TwoSplinesAllButOnOneAnother_AreOne(string which, double area, double perimeter, int faces)
        {
            DxfRegionShape made = Unite(Open(), Open(which == "same" ? 0 : 0.0001));

            AssertMeasures(area, perimeter, made);
            Assert.Equal(faces, made.Loops.Count);
            Assert.Single(CurvesOf(made).OfType<DxfSpline>());
        }

        // The spline's top is at y = 8.842474823760059: a box a thousandth under, at and over it.
        [Theory]
        [InlineData(-0.001, 363.6883, 137.6789, 1)]
        [InlineData(0.0, 363.6564, 138.3872, 2)]
        [InlineData(0.001, 363.6289, 138.3852, 2)]
        public void ABoxAllButTouchingTheTopOfASpline_IsUnitedAsAutoCadUnitesIt(
            double off,
            double area,
            double perimeter,
            int loops
        )
        {
            DxfRegionShape made = Unite(Open(), Box(0, 8.842474823760059 + off, 30, 15));

            AssertMeasures(area, perimeter, made);
            Assert.Equal(loops, made.Loops.Count);
        }

        // Areas of polygons of thousands of chords; a spline of degree one is straight between its knots.
        [Fact]
        public void ASplineOfDegreeOne_IsCombinedAsTheLinesItIs()
        {
            var triangle = new DxfSpline(
                1,
                false,
                true,
                false,
                new[] { P(0, -5), P(20, 25), P(-10, 30), P(0, -5) },
                new[] { 0.0, 0, 1, 2.5, 4, 4 },
                null,
                1e-10,
                1e-9
            );
            DxfRegionShape lines = Shape(Line(0, -5, 20, 25), Line(20, 25, -10, 30), Line(-10, 30, 0, -5));

            DxfRegionShape made = Intersect(Closed(), Shape(triangle));
            DxfRegionShape wanted = Intersect(Closed(), lines);

            Assert.Equal(wanted.Area, made.Area, 4);
            Assert.Equal(wanted.Perimeter, made.Perimeter, 4);
        }

        // AutoCAD's REGION: "0 loops extracted" for a spline that crosses itself, "Vertex with degree greater than two" for
        // one that touches the line it closes with; it approximates one with a cusp, which is refused here.
        [Theory]
        [InlineData("crossing")]
        [InlineData("touching")]
        [InlineData("cusp")]
        public void ASplineThatCrossesOrTouchesItself_IsNoRegion(string which)
        {
            DxfCurve[] curves;

            if (which == "crossing")
            {
                curves = new DxfCurve[]
                {
                    Spline(3, new[] { 0.0, 0, 0, 0, 1, 1, 1, 1 }, P(0, 0), P(40, 30), P(-20, 30), P(20, 0)),
                    Line(20, 0, 0, 0),
                };
            }
            else if (which == "touching")
            {
                curves = new DxfCurve[]
                {
                    Spline(2, new[] { 0.0, 0, 0, 1, 2, 3, 3, 3 }, P(0, 0), P(0, 20), P(15, -20), P(30, 20), P(30, 0)),
                    Line(30, 0, 0, 0),
                };
            }
            else
            {
                curves = new DxfCurve[]
                {
                    Spline(3, new[] { 0.0, 0, 0, 0, 1, 1, 1, 1 }, P(0, 0), P(30, 20), P(0, 20), P(30, 0)),
                    Line(30, 0, 0, 0),
                };
            }

            ArgumentException refused = Assert.Throws<ArgumentException>(() => Shape(curves));
            Assert.Contains("intersects itself", refused.Message);
        }

        [Fact]
        public void ASplineThatLeavesALineSmoothly_IsARegion_AndARationalOneIsExact()
        {
            // A half of a slot: a line, and a quadratic that leaves its ends along it.
            DxfRegionShape slot = Shape(
                Line(-10, 0, 0, 0),
                Spline(2, new[] { 0.0, 0, 0, 1, 2, 2, 2 }, P(0, 0), P(10, 0), P(10, 10), P(0, 10)),
                Line(0, 10, -10, 10),
                Line(-10, 10, -10, 0)
            );
            Assert.True(slot.Area > 100);

            double r = Math.Sqrt(0.5);
            DxfRegionShape quarter = Shape(
                new DxfSpline(
                    2,
                    true,
                    false,
                    false,
                    new[] { P(10, 0), P(10, 10), P(0, 10) },
                    new[] { 0.0, 0, 0, 1, 1, 1 },
                    new[] { 1.0, r, 1.0 },
                    1e-10,
                    1e-9
                ),
                Line(0, 10, 0, 0),
                Line(0, 0, 10, 0)
            );
            Assert.Equal(25 * Math.PI, quarter.Area, 9);
            Assert.Equal(20 + 5 * Math.PI, quarter.Perimeter, 9);
        }

        [Theory]
        [MemberData(nameof(EveryVersion))]
        public void ASplineRegionMovedAndMirrored_KeepsItsMeasures_AndExplodesThere(string version)
        {
            var database = new DxfDatabase(version);
            DxfUnknownEntity region = DxfUnknownEntity.CreateRegion(Open(), database);
            database.ModelSpace.AppendEntity(region);

            region.TransformBy(GeoTransform3.Translation(new GeoVector3(100, 50, 0)));
            region.TransformBy(GeoTransform3.Mirror(new GeoPlane3(P(100, 0), new GeoVector3(1, 0, 0))));

            DxfUnknownEntity read = DxfDatabase.Parse(database.ToText()).ModelSpace.OfType<DxfUnknownEntity>().Single();
            AssertMeasures(178.9332, 66.0721, read.GetRegionShape());
            DxfSpline spline = Assert.Single(read.Explode().OfType<DxfSpline>());
            Assert.Equal(100.0, spline.StartPoint.X, 9);
            Assert.Equal(70.0, spline.EndPoint.X, 9);
            Assert.Equal(50.0, spline.StartPoint.Y, 9);
        }

        // The circle of radius 1000 about (cx, cy) as a rational spline of degree two, nine control points.
        private static DxfSpline RationalCircle(double cx, double cy)
        {
            double w = Math.Sqrt(0.5);
            double[] x = { 1, 1, 0, -1, -1, -1, 0, 1, 1 };
            double[] y = { 0, 1, 1, 1, 0, -1, -1, -1, 0 };
            return new DxfSpline(
                2,
                true,
                true,
                false,
                x.Select((v, i) => P(cx + 1000 * v, cy + 1000 * y[i])).ToList(),
                new double[] { 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 4 },
                Enumerable.Range(0, 9).Select(i => i % 2 == 0 ? 1.0 : w).ToList(),
                1e-10,
                1e-9
            );
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(1e7, 3e6)]
        public void TheAreaOfARationalSplineRegion_IsExactAndSoonTold(double x, double y)
        {
            DxfRegionShape shape = Shape(RationalCircle(x, y));
            var watch = System.Diagnostics.Stopwatch.StartNew();
            double area = shape.Area;
            watch.Stop();

            Assert.Equal(Math.PI * 1e6, area, 2);

            // Halved until the halves agreed to their own round-off, it took seconds.
            Assert.True(watch.ElapsedMilliseconds < 500, watch.ElapsedMilliseconds + " ms");
        }

        [Fact]
        public void AClosedSplineWhoseLastSideIsMostOfItsKnots_IsFollowedOverItsSeam()
        {
            // A triangle as a spline of degree one, the side that ends at the seam eight tenths of its parameters.
            DxfRegionShape triangle = Shape(
                Spline(1, new double[] { 0, 0, 1, 2, 10, 10 }, P(0, 0), P(20, 0), P(10, 15), P(0, 0))
            );
            DxfRegionShape box = Box(-5, -5, 10, 10);

            DxfRegionShape common = Intersect(triangle, box);
            DxfRegionShape left = Subtract(triangle, box);

            Assert.Equal(200.0 / 3, common.Area, 6);
            Assert.Equal(250.0 / 3, left.Area, 6);
            Assert.Equal(225 + 250.0 / 3, Unite(triangle, box).Area, 6);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1500)]
        [InlineData(1e7)]
        public void RegionsAHairApart_FarFromTheOrigin_KeepTheSumOfTheirAreas(double x)
        {
            DxfRegionShape a = Closed(x);

            foreach (double shift in new[] { 0.0015, 0.003, 0.05, 0.3 })
            {
                DxfRegionShape b = Closed(x + shift);

                double both = Unite(a, b).Area + Intersect(a, b).Area;
                double common = Intersect(a, b).Area + Subtract(a, b).Area;

                Assert.Equal(a.Area + b.Area, both, 1);
                Assert.Equal(a.Area, common, 1);
            }
        }

        [Theory]
        [InlineData(2, -2.86, 8.68)]
        [InlineData(1, -3, 8.5)]
        [InlineData(2, 3, 25)]
        public void ABoxAlongAStraightStretchOfASpline_UnitesIntoBothAreas(int degree, double x0, double x1)
        {
            // A closed spline whose first stretch runs straight along y = 0, and a box below that line, itself a spline of
            // degree one: they share a part of the line and nothing else.
            GeoPoint3[] points =
            {
                P(0, 0),
                P(5, 0),
                P(10, 0),
                P(15, 0),
                P(20, 0),
                P(22, 10),
                P(12, 17),
                P(-2, 9),
                P(0, 0),
            };
            var knots = new List<double>();
            knots.AddRange(Enumerable.Repeat(0.0, degree));
            knots.AddRange(Enumerable.Range(0, points.Length - degree + 1).Select(i => (double)i));
            knots.AddRange(Enumerable.Repeat((double)(points.Length - degree), degree));
            DxfRegionShape a = Shape(Spline(degree, knots.ToArray(), points));
            DxfRegionShape b = Shape(
                Spline(1, new double[] { 0, 0, 1, 2, 3, 4, 4 }, P(x0, 0), P(x1, 0), P(x1, -6), P(x0, -6), P(x0, 0))
            );

            DxfRegionShape both = Unite(a, b);

            Assert.Equal(a.Area + b.Area, both.Area, 6);
            Assert.Single(both.Loops);
        }

        [Fact]
        public void AShrunkSplineTouchingFromInside_IsTakenAway()
        {
            DxfRegionShape a = Closed();
            DxfSpline small = ClosedSpline(0);
            small.TransformBy(GeoTransform3.Scaling(P(0, 0), 0.4));
            DxfRegionShape b = Shape(small);

            DxfRegionShape left = Subtract(a, b);

            Assert.Equal(a.Area - b.Area, left.Area, 2);
        }

        [Fact]
        public void AShrunkCopySharingACornerAndPartOfTwoSides_KeepsTheSumOfTheAreas()
        {
            // A notched square as a spline of degree one, and the same half the size about its first corner, which pokes
            // out into the notch: their sides at that corner lie on one another.
            double[] knots = { 0, 0, 1, 2, 3, 4, 5, 5 };
            DxfRegionShape a = Shape(Spline(1, knots, P(0, 0), P(20, 0), P(20, 20), P(10, 4), P(0, 20), P(0, 0)));
            DxfRegionShape b = Shape(Spline(1, knots, P(0, 0), P(10, 0), P(10, 10), P(5, 2), P(0, 10), P(0, 0)));

            double common = Intersect(a, b).Area;

            Assert.Equal(a.Area + b.Area, Unite(a, b).Area + common, 6);
            Assert.Equal(a.Area - common, Subtract(a, b).Area, 6);
            Assert.Equal(b.Area - common, Subtract(b, a).Area, 6);
        }

        [Theory]
        [InlineData(double.NaN)]
        [InlineData(1e308)]
        public void TheAreaOfARationalSplineOfDamagedNumbers_IsSoonTold(double bad)
        {
            // What damaged ACIS data may give: a point of no number, or one so far that its squares are none.
            var spline = new AcisSpline(
                2,
                new List<double> { 0, 0, 0, 1, 2, 3, 4, 4, 4 },
                new List<GeoPoint3> { P(0, 0), P(10, 0), P(bad, 10), P(0, 10), P(-5, 5), P(0, 0) },
                new List<double> { 1, 0.7, 1, 0.7, 1, 1 }
            );
            var watch = System.Diagnostics.Stopwatch.StartNew();

            spline.AreaVector();

            Assert.True(watch.ElapsedMilliseconds < 500, watch.ElapsedMilliseconds + " ms");
        }

        [Theory]
        [InlineData(1, 3e-5)]
        [InlineData(1, 5e-4)]
        [InlineData(0.05, 3e-5)]
        [InlineData(0.05, 1e-4)]
        [InlineData(0.05, 5e-4)]
        public void TwoSplinesWithinTheToleranceOfEachOther_IntersectIntoOne(double scale, double shift)
        {
            DxfSpline one = ClosedSpline(0);
            one.TransformBy(GeoTransform3.Scaling(P(0, 0), scale));
            var other = (DxfSpline)one.Clone();
            other.TransformBy(GeoTransform3.Translation(new GeoVector3(shift, shift / 3, 0)));
            DxfRegionShape a = Shape(one);

            DxfRegionShape common = Intersect(a, Shape(other));

            Assert.NotNull(common);
            Assert.Equal(a.Area, common.Area, 2);
        }

        [Fact]
        public void ASmallSplineAndItsCopyLessThanTheToleranceAway_IntersectIntoIt()
        {
            // A six-sided spline of degree one 1.8 across, and the same moved by 0.0001.
            double[] knots = { 0, 0, 1.48, 1.89, 4.64, 6.00, 7.45, 8.88, 8.88 };
            double[] x = { 0.599, 0.967, 2.004, 1.854, 1.006, 0.168, 0.599 };
            double[] y = { 0.665, 0.456, 0.485, 1.401, 1.862, 1.310, 0.665 };
            DxfSpline Moved(double by) => Spline(1, knots, x.Select((v, i) => P(v + by, y[i] + by * 0.3)).ToArray());
            DxfRegionShape a = Shape(Moved(0));

            DxfRegionShape common = Intersect(a, Shape(Moved(9.4e-5)));

            Assert.NotNull(common);
            Assert.Equal(a.Area, common.Area, 3);
        }

        [Fact]
        public void AnAnswerThatCannotBeTracedBack_IsRefused_NeverGivenWithAWrongArea()
        {
            // An eight-sided spline of degree one and the same shrunk about its first corner, which pokes out of it: found by
            // random shapes, the intersection came back as the whole of the small one.
            double[] knots = { 0, 0, 3.14, 3.60, 3.99, 6.06, 8.73, 9.86, 12.82, 16.03, 16.03 };
            DxfRegionShape Of(double[] x, double[] y) =>
                Shape(Spline(1, knots, x.Select((v, i) => P(v, y[i])).ToArray()));
            DxfRegionShape a = Of(
                new[] { 1.312, 6.442, 14.428, 7.441, 0.796, -10.233, -11.487, -6.505, 1.312 },
                new[] { 2.681, 14.484, 22.105, 27.784, 33.056, 31.541, 18.439, 11.542, 2.681 }
            );
            DxfRegionShape b = Of(
                new[] { 1.312, 3.546, 7.022, 3.980, 1.088, -3.714, -4.260, -2.091, 1.312 },
                new[] { 2.681, 7.820, 11.138, 13.610, 15.905, 15.245, 9.541, 6.539, 2.681 }
            );

            try
            {
                DxfRegionShape common = Intersect(a, b);
                Assert.Equal(a.Area + b.Area, Unite(a, b).Area + common.Area, 2);
            }
            catch (ArgumentException refused)
            {
                Assert.Contains("cannot be traced back", refused.Message);
            }
        }

        private static DxfSpline Spline(int degree, double[] knots, params GeoPoint3[] points) =>
            new DxfSpline(degree, false, false, false, points, knots, null, 1e-10, 1e-9);
    }
}
