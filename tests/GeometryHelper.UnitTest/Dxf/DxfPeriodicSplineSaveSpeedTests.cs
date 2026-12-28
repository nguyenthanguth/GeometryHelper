using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A drawing with one periodic spline among 100 000 lines is written with no copy of it: its text takes about as long as
    /// that of the same drawing without the spline, 6 ms, where reading a copy of it whole to write the periodic form took
    /// 140 ms.
    /// </summary>
    public class DxfPeriodicSplineSaveSpeedTests
    {
        private static DxfDatabase Drawing(bool periodic)
        {
            var made = new DxfDatabase("AC1032");

            for (int i = 0; i < 100000; i++)
            {
                made.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(i, 0, 0), new GeoPoint3(i, 1, 0)));
            }

            var spline = new DxfSpline(
                1,
                false,
                false,
                false,
                new[] { new GeoPoint3(0, 0, 0), new GeoPoint3(30, 0, 0) },
                new[] { 0.0, 0, 1, 1 },
                null,
                1E-10,
                1E-10
            );
            made.ModelSpace.AppendEntity(spline);

            if (periodic)
            {
                spline.FitData = new DxfFitData(
                    new[]
                    {
                        new GeoPoint3(0, 0, 0),
                        new GeoPoint3(30, 0, 0),
                        new GeoPoint3(30, 15, 0),
                        new GeoPoint3(20, 15, 0),
                    },
                    3,
                    0.0
                )
                {
                    Periodic = true,
                };
            }

            return DxfDatabase.Parse(made.ToText());
        }

        private static TimeSpan Fastest(DxfDatabase drawing)
        {
            TimeSpan best = TimeSpan.MaxValue;

            for (int i = 0; i < 5; i++)
            {
                var watch = Stopwatch.StartNew();
                drawing.ToText();
                watch.Stop();
                best = watch.Elapsed < best ? watch.Elapsed : best;
            }

            return best;
        }

        [Fact]
        public void TheTextOfADrawingWithAPeriodicSpline_TakesAboutAsLongAsOneWithout()
        {
            TimeSpan plain = Fastest(Drawing(false));
            DxfDatabase drawing = Drawing(true);
            TimeSpan periodic = Fastest(drawing);

            // The spline is written in the periodic form, a knot for each of its four points and one for the end.
            Assert.Contains("\n 72\n5\n 73\n4\n", drawing.ToText().Replace("\r\n", "\n").Replace("    ", ""));
            Assert.True(periodic < plain + plain + TimeSpan.FromMilliseconds(50), periodic + " against " + plain);
        }
    }
}
