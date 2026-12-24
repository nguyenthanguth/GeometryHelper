using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// What a loop flagged <see cref="DxfHatchLoopTypes.NotClosed"/> does to a HATCH, as AutoCAD 2021 draws one: measured in
    /// its console on a rectangle 400 by 100 with loose lines in it, by EXPLODE for a pattern and by saving as R12 for a solid
    /// fill.
    /// </summary>
    public class DxfHatchOpenLoopTests
    {
        [Theory]
        // The rectangle's sides are at 0 and 400; loose lines stand at the places given. Where they make the crossings of a line
        // of the pattern odd in number, the middle one is left out.
        [InlineData(new[] { 50.0 }, new[] { 0.0, 400.0 })]
        [InlineData(new[] { 50.0, 90.0 }, new[] { 0.0, 50.0, 90.0, 400.0 })]
        [InlineData(new[] { 50.0, 90.0, 150.0 }, new[] { 0.0, 50.0, 150.0, 400.0 })]
        [InlineData(new[] { 50.0, 90.0, 150.0, 220.0, 300.0 }, new[] { 0.0, 50.0, 90.0, 220.0, 300.0, 400.0 })]
        public void APatternLeavesOutTheMiddleCrossing_WhereLooseLinesMakeThemOdd(double[] loose, double[] parts)
        {
            DxfHatch hatch = Lines(true, loose);

            Assert.Equal(parts, At(hatch, 45));
        }

        [Theory]
        [InlineData(new[] { 50.0 }, new double[0])]
        [InlineData(new[] { 50.0, 90.0 }, new[] { 50.0, 90.0 })]
        [InlineData(new[] { 50.0, 90.0, 150.0 }, new[] { 50.0, 150.0 })]
        public void APatternOfLooseLinesAlone_IsDrawnBetweenThem(double[] loose, double[] parts)
        {
            DxfHatch hatch = Lines(false, loose);

            Assert.Equal(parts, At(hatch, 45));
        }

        [Theory]
        // A loose loop of four sides closing a square, or of three of them, beside a closed rectangle or alone.
        [InlineData(true, 4)]
        [InlineData(true, 3)]
        [InlineData(false, 4)]
        [InlineData(false, 3)]
        public void ASolidFill_TakesNothingFromALooseLoop_EvenOneThatClosesASquare(bool closedToo, int sides)
        {
            var hatch = new DxfHatch();

            if (closedToo)
            {
                Square(hatch, DxfHatchLoopTypes.External, 0, 0, 400, 200);
            }

            hatch.AppendLoop(
                new DxfHatchLoop(
                    DxfHatchLoopTypes.External | DxfHatchLoopTypes.NotClosed,
                    Sides(100, 50, 200, 150).Take(sides).Cast<object>()
                )
            );

            IReadOnlyList<DxfEntity> parts = hatch.FillSolids();

            // The loose loop is no hole in the rectangle, and alone draws nothing.
            Assert.Equal(closedToo ? 80000.0 : 0.0, parts.OfType<DxfSolid>().Sum(Area), 6);
            Assert.Equal(closedToo ? 4 : 0, parts.Count);
        }

        [Theory]
        // Lines at 45 degrees 5 apart, as ANSI31 at the scale 40 draws them in inches, over the closed outline of a hatched INSERT and
        // its loose lines, polylines and arcs: the lines and their length in all are those of AutoCAD 2021's EXPLODE.
        [InlineData("title block", 113, 13104.221)]
        [InlineData("arc, polyline and line", 95, 16316.847)]
        [InlineData("line outside", 29, 3836.854)]
        public void TheLooseLinesOfAHatchedInsert_AreCrossedAsAutoCadCrossesThem(string shape, int count, double length)
        {
            var hatch = new DxfHatch();
            hatch.SetHatchPattern(DxfHatchPatternType.UserDefined, "_USER");
            hatch.PatternSpace = 5.0;
            hatch.PatternAngle = Math.PI / 4.0;

            if (shape == "title block")
            {
                Square(hatch, DxfHatchLoopTypes.External, 0, 0, 400, 200);
                Loose(hatch, Line(0, 50, 400, 50));
                Loose(hatch, Line(100, 0, 100, 50));
                Loose(hatch, Line(200, 0, 200, 200));
            }
            else if (shape == "line outside")
            {
                Square(hatch, DxfHatchLoopTypes.External, 0, 0, 100, 100);
                Loose(hatch, Line(150, 50, 150, 200));
            }
            else
            {
                Square(hatch, DxfHatchLoopTypes.External, 0, 0, 300, 300);
                hatch.AppendLoop(
                    new DxfHatchLoop(
                        DxfHatchLoopTypes.External | DxfHatchLoopTypes.NotClosed,
                        new object[]
                        {
                            // From 0 to 90 degrees of the drawing: the angles of an arc in space run from the Y axis here.
                            new GeoArc3(new GeoPoint3(150, 150, 0), GeoVector3.ZAxis, 60.0, -Math.PI / 2.0, 0.0),
                        }
                    )
                );
                hatch.AppendLoop(
                    new DxfHatchLoop(
                        DxfHatchLoopTypes.External | DxfHatchLoopTypes.NotClosed,
                        new object[] { Line(50, 50, 100, 50), Line(100, 50, 100, 120) }
                    )
                );
                Loose(hatch, Line(200, 20, 200, 90));
            }

            IReadOnlyList<GeoLine2> lines = hatch.GetHatchLinesData();

            Assert.Equal(count, lines.Count);
            Assert.Equal(length, lines.Sum(l => l.StartPoint.DistanceTo(l.EndPoint)), 2);
        }

        [Fact]
        public void AnOpenPolyline_IsNotClosedByItsLastVertex()
        {
            DxfHatch hatch = Lines(true, new double[0]);
            hatch.AppendLoop(
                new DxfHatchLoop(
                    DxfHatchLoopTypes.External | DxfHatchLoopTypes.NotClosed,
                    new GeoPolylineArc3(
                        new[] { new GeoPoint3(50, 10, 0), new GeoPoint3(150, 50, 0), new GeoPoint3(100, 90, 0) }
                    )
                )
            );

            // Nine lines right through; the one along the bottom of the rectangle is not drawn.
            Assert.Equal(9, hatch.NumberOfHatchLines);
            Assert.All(hatch.GetHatchLinesData(), l => Assert.Equal(400.0, l.StartPoint.DistanceTo(l.EndPoint), 6));
            Assert.Equal(new[] { 0.0, 400.0 }, At(hatch, 35));
        }

        [Theory]
        // Loose lines, each of four numbers, over the pattern line at y = 40 of a rectangle 400 by 100.
        // The upper end and the lower end of a line on the pattern line: a crossing either way.
        [InlineData(new[] { 50.0, 10, 50, 40, 300, 0, 300, 100 }, new[] { 0.0, 50, 300, 400 })]
        [InlineData(new[] { 50.0, 40, 50, 80, 300, 0, 300, 100 }, new[] { 0.0, 50, 300, 400 })]
        // The point of a V, from below and from above: none.
        [InlineData(
            new[] { 50.0, 10, 70, 40, 70, 40, 90, 10, 200, 0, 200, 100, 300, 0, 300, 100 },
            new[] { 0.0, 200, 300, 400 }
        )]
        [InlineData(
            new[] { 50.0, 80, 70, 40, 70, 40, 90, 80, 200, 0, 200, 100, 300, 0, 300, 100 },
            new[] { 0.0, 200, 300, 400 }
        )]
        // A line along the pattern line: a crossing at both ends and nothing drawn along it.
        [InlineData(new[] { 50.0, 40, 150, 40 }, new[] { 0.0, 50, 150, 400 })]
        [InlineData(new[] { 50.0, 40, 150, 40, 300, 0, 300, 100 }, new[] { 0.0, 50, 300, 400 })]
        [InlineData(new[] { 50.0, 40, 150, 40, 20, 0, 20, 100 }, new[] { 0.0, 20, 150, 400 })]
        // One that steps up along it.
        [InlineData(
            new[] { 50.0, 10, 50, 40, 50, 40, 150, 40, 150, 40, 150, 80, 300, 0, 300, 100 },
            new[] { 0.0, 50, 300, 400 }
        )]
        public void APatternLineThroughTheEndsOfLooseLines_CrossesThemAsAutoCadCountsThem(
            double[] loose,
            double[] parts
        )
        {
            DxfHatch hatch = Lines(true, new double[0]);

            for (int i = 0; i < loose.Length; i += 4)
            {
                Loose(hatch, Line(loose[i], loose[i + 1], loose[i + 2], loose[i + 3]));
            }

            Assert.Equal(parts, At(hatch, 45));
        }

        [Theory]
        // Squares one in the other, the outer one external, the next outermost, the third neither, one of them loose. The areas
        // are those of the SOLIDs AutoCAD 2021 writes in R12.
        [InlineData(DxfHatchStyle.Outer, 0, 360.0 * 168)]
        [InlineData(DxfHatchStyle.Outer, 1, 400.0 * 200)]
        [InlineData(DxfHatchStyle.Outer, 2, 400.0 * 200 - 360 * 168)]
        [InlineData(DxfHatchStyle.Ignore, 0, 0.0)]
        [InlineData(DxfHatchStyle.Ignore, 1, 400.0 * 200)]
        [InlineData(DxfHatchStyle.Normal, 0, 360.0 * 168 - 320 * 136)]
        public void ASolidFillBesideALooseLoop_FillsTheLoopsItsStyleTakesByTheirFlags(
            DxfHatchStyle style,
            int loose,
            double area
        )
        {
            var hatch = new DxfHatch { HatchStyle = style };
            var flags = new[] { DxfHatchLoopTypes.External, DxfHatchLoopTypes.Outermost, DxfHatchLoopTypes.Default };

            for (int i = 0; i < 3; i++)
            {
                Square(
                    hatch,
                    flags[i] | (i == loose ? DxfHatchLoopTypes.NotClosed : DxfHatchLoopTypes.Default),
                    20 * i,
                    16 * i,
                    400 - 20 * i,
                    200 - 16 * i
                );
            }

            Assert.Equal(area, hatch.FillSolids().OfType<DxfSolid>().Sum(Area), 6);
        }

        private static GeoLine3 Line(double x0, double y0, double x1, double y1) =>
            new GeoLine3(new GeoPoint3(x0, y0, 0), new GeoPoint3(x1, y1, 0));

        private static double Area(DxfSolid solid)
        {
            GeoPoint3 a = solid.GetPointAt(0);
            GeoPoint3 b = solid.GetPointAt(1);
            GeoPoint3 c = solid.GetPointAt(2);
            return Math.Abs((b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y)) / 2.0;
        }

        private static IEnumerable<GeoLine3> Sides(double x0, double y0, double x1, double y1)
        {
            var a = new GeoPoint3(x0, y0, 0);
            var b = new GeoPoint3(x1, y0, 0);
            var c = new GeoPoint3(x1, y1, 0);
            var d = new GeoPoint3(x0, y1, 0);
            return new[] { new GeoLine3(a, b), new GeoLine3(b, c), new GeoLine3(c, d), new GeoLine3(d, a) };
        }

        private static void Square(
            DxfHatch hatch,
            DxfHatchLoopTypes type,
            double x0,
            double y0,
            double x1,
            double y1
        ) => hatch.AppendLoop(new DxfHatchLoop(type, Sides(x0, y0, x1, y1).Cast<object>()));

        private static void Loose(DxfHatch hatch, GeoLine3 line) =>
            hatch.AppendLoop(
                new DxfHatchLoop(DxfHatchLoopTypes.External | DxfHatchLoopTypes.NotClosed, new object[] { line })
            );

        /// <summary>Lines 10 apart along x, over a rectangle 400 by 100 or over none, and loose upright lines.</summary>
        private static DxfHatch Lines(bool rectangle, double[] loose)
        {
            var hatch = new DxfHatch();
            hatch.SetHatchPattern(DxfHatchPatternType.UserDefined, "_USER");
            hatch.PatternSpace = 10.0;

            if (rectangle)
            {
                Square(hatch, DxfHatchLoopTypes.External, 0, 0, 400, 100);
            }

            foreach (double x in loose)
            {
                Loose(hatch, new GeoLine3(new GeoPoint3(x, 0, 0), new GeoPoint3(x, 100, 0)));
            }

            return hatch;
        }

        /// <summary>The ends of the parts of the line of the pattern at a height, from left to right.</summary>
        private static double[] At(DxfHatch hatch, double height) =>
            hatch
                .GetHatchLinesData()
                .Where(l => Math.Abs(l.StartPoint.Y - (height - 5)) < 1E-6)
                .SelectMany(l => new[] { l.StartPoint.X, l.EndPoint.X })
                .OrderBy(x => x)
                .Select(x => Math.Round(x, 6))
                .ToArray();
    }
}
