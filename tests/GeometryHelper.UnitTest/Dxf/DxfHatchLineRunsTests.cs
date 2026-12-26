using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The lines of a hatch's pattern kept as the stretches the loops cut (<c>HatchLineRuns</c>): those of
    /// <see cref="DxfHatch.GetHatchLinesData"/> to the bit and in its order, with no lines kept by the HATCH.
    /// </summary>
    public class DxfHatchLineRunsTests
    {
        // A square 300 by 200 with a circle of radius 40 in it, hatched with a pattern of dashes, a dot and a gap at three
        // angles, its base points away from the origin.
        private static DxfHatch Dashed(DxfHatchStyle style = DxfHatchStyle.Normal, double offset = 0.0)
        {
            var database = new DxfDatabase("AC1032");
            var hatch = new DxfHatch();
            database.ModelSpace.AppendEntity(hatch);
            hatch.SetHatchPattern(DxfHatchPatternType.UserDefined, "_USER");
            hatch.PatternSpace = 3.5;
            hatch.PatternAngle = 0.6;
            hatch.HatchStyle = style;
            var corners = new[]
            {
                new GeoPoint2(offset, offset),
                new GeoPoint2(offset + 300, offset),
                new GeoPoint2(offset + 300, offset + 200),
                new GeoPoint2(offset, offset + 200),
            };
            hatch.AppendLoop(DxfHatchLoopTypes.External, corners, new double[4]);
            var round = new[] { new GeoPoint2(offset + 60, offset + 90), new GeoPoint2(offset + 140, offset + 90) };
            hatch.AppendLoop(DxfHatchLoopTypes.Default, round, new[] { 1.0, 1.0 });
            return hatch;
        }

        private static List<long> Bits(IEnumerable<GeoLine2> lines) =>
            lines
                .SelectMany(l => new[] { l.StartPoint.X, l.StartPoint.Y, l.EndPoint.X, l.EndPoint.Y })
                .Select(BitConverter.DoubleToInt64Bits)
                .ToList();

        private static List<GeoLine2> Laid(DxfHatch.LineRuns runs)
        {
            var lines = new List<GeoLine2>();
            runs.Lay((a, b) => lines.Add(new GeoLine2(a, b)));
            return lines;
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(1e6)]
        [InlineData(1e8)]
        public void TheRunsLayTheLinesOfGetHatchLinesData(double offset)
        {
            DxfHatch hatch = Dashed(offset: offset);
            DxfHatch.LineRuns runs = hatch.HatchLineRuns();
            List<GeoLine2> laid = Laid(runs);

            Assert.Equal(runs.Count, laid.Count);
            Assert.Equal(Bits(Dashed(offset: offset).GetHatchLinesData()), Bits(laid));

            // Laid again, and from the lines the HATCH holds once asked for them.
            Assert.Equal(Bits(laid), Bits(Laid(runs)));
            Assert.Equal(Bits(laid), Bits(hatch.GetHatchLinesData()));
            Assert.Equal(Bits(laid), Bits(Laid(hatch.HatchLineRuns())));
        }

        [Fact]
        public void TheHatchKeepsNoLinesForRunsAsked()
        {
            DxfHatch hatch = Dashed();
            hatch.HatchLineRuns();

            // The snapshot of the record holds the lines only once GetHatchLinesData or the like is asked for.
            const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            object snapshot = typeof(DxfHatch).GetField("_snapshot", hidden).GetValue(hatch);
            PropertyInfo held = snapshot.GetType().GetProperty("HatchLines", hidden);
            Assert.Null(held.GetValue(snapshot));

            Assert.NotEqual(0, hatch.NumberOfHatchLines);
            Assert.NotNull(held.GetValue(snapshot));
        }

        [Fact]
        public void TheLoopsAreCutOnceForTheRunsAskedAgain()
        {
            // A program that makes its picture anew asks again: AutoCAD's ANSI31 in 5 000 squares took twice as long to draw
            // again when each asking cut the loops anew.
            DxfHatch hatch = Dashed();
            DxfHatch.LineRuns runs = hatch.HatchLineRuns();
            Assert.Same(runs, hatch.HatchLineRuns());

            hatch.PatternSpace = 7.0;
            Assert.NotSame(runs, hatch.HatchLineRuns());
        }

        [Fact]
        public void WhatIsGivenStaysWhenTheHatchChangesOrIsErased()
        {
            DxfHatch hatch = Dashed();
            DxfHatch.LineRuns runs = hatch.HatchLineRuns();
            List<long> before = Bits(Laid(runs));

            hatch.PatternSpace = 7.0;
            Assert.Equal(before, Bits(Laid(runs)));
            Assert.NotEqual(before.Count, Bits(Laid(hatch.HatchLineRuns())).Count);

            hatch.Erase();
            Assert.Equal(before, Bits(Laid(runs)));
        }

        [Fact]
        public void SeveralThreadsLayTheSameLines()
        {
            DxfHatch.LineRuns runs = Dashed().HatchLineRuns();
            List<long> once = Bits(Laid(runs));
            var all = new List<long>[8];

            System.Threading.Tasks.Parallel.For(0, all.Length, i => all[i] = Bits(Laid(runs)));

            Assert.All(all, lines => Assert.Equal(once, lines));
        }

        [Fact]
        public void TheLinesNearABoxAreAllFoundWithoutTheOthers()
        {
            DxfHatch.LineRuns runs = Dashed().HatchLineRuns();
            bool Near(GeoPoint2 a, GeoPoint2 b) =>
                Math.Max(a.X, b.X) >= 20.0
                && Math.Min(a.X, b.X) <= 30.0
                && Math.Max(a.Y, b.Y) >= 20.0
                && Math.Min(a.Y, b.Y) <= 30.0;

            var found = new List<GeoLine2>();
            runs.LayNear(Near, (a, b) =>
            {
                if (Near(a, b))
                {
                    found.Add(new GeoLine2(a, b));
                }
            });
            var given = 0;
            runs.LayNear(Near, (a, b) => given++);

            Assert.Equal(Bits(Laid(runs).Where(l => Near(l.StartPoint, l.EndPoint))), Bits(found));
            Assert.True(given < runs.Count / 2);
        }

        [Fact]
        public void ASolidFillHasNoRuns_AndAPatternWithNoLinesThrowsAsGetHatchLinesData()
        {
            var database = new DxfDatabase("AC1032");
            var solid = new DxfHatch();
            database.ModelSpace.AppendEntity(solid);
            Assert.Equal(0, solid.HatchLineRuns().Count);

            var unknown = new DxfHatch();
            database.ModelSpace.AppendEntity(unknown);
            unknown.SetHatchPattern(DxfHatchPatternType.PreDefined, "NOSUCH");
            Assert.Throws<NotSupportedException>(() => unknown.GetHatchLinesData());
            Assert.Throws<NotSupportedException>(() => unknown.HatchLineRuns());
        }
    }
}
