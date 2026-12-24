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
