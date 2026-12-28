using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The words <see cref="DxfRegionShape.Create"/> refuses with, which an application shows the person drawing.
    /// </summary>
    public class DxfRegionShapeRefusalTests
    {
        private static readonly Tolerance Tol = new Tolerance(1E-3, 1E-3, Tolerance.DefaultEqualAngleRad, 1E-3);

        [Fact]
        public void ASplineTooLongToBeChecked_SaysToBreakIt_AndAsksNothingOfAProgrammer()
        {
            // A cubic through the corners of a polygon of 20 sides gone round 1 000 times, each turn 0.0011 outside the one
            // before: the search gives up. The words told the reader to "ask each".
            var points = new List<GeoPoint3>();

            for (int i = 0; i < 20000; i++)
            {
                double grow = 1.0 + 0.0011 * i / 20.0 / 100.0;
                points.Add(
                    new GeoPoint3(
                        100.0 * grow * Math.Cos(i * Math.PI / 10.0),
                        100.0 * grow * Math.Sin(i * Math.PI / 10.0),
                        0
                    )
                );
            }

            var knots = new List<double>(Enumerable.Repeat(0.0, 4));
            knots.AddRange(Enumerable.Range(1, points.Count - 4).Select(i => (double)i));
            knots.AddRange(Enumerable.Repeat((double)(points.Count - 3), 4));
            var spline = new DxfSpline(3, false, false, false, points, knots, null, 1E-10, 1E-9);

            ArgumentException refused = Assert.Throws<ArgumentException>(() =>
                DxfRegionShape.Create(
                    new DxfCurve[] { spline, new DxfLine(spline.EndPoint, spline.StartPoint) },
                    null,
                    Tol
                )
            );

            Assert.StartsWith(
                "The outer loop could not be checked for intersecting itself: a spline of it runs beside itself too "
                    + "often. Break the spline into shorter ones.",
                refused.Message
            );
            Assert.IsType<InvalidOperationException>(refused.InnerException);
        }
    }
}
