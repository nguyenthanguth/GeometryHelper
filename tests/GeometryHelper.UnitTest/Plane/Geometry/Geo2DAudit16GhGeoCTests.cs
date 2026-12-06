using System;
using System.Globalization;
using System.Threading;
using GeometryHelper;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Plane
{
    /// <summary>
    /// Regression tests for the audit16 2D geometry findings in package ghgeoc.
    /// </summary>
    public class Geo2DAudit16GhGeoCTests
    {
        private static readonly Tolerance Strict = new Tolerance(1E-3, 1E-5);

        private static readonly Tolerance Tight = new Tolerance(1E-9, 1E-9);

        [Fact]
        public void Row10_RankOneTinyScaling_RefusesCircleAndFullArc()
        {
            GeoTransform2 collapseX = GeoTransform2.Scaling(0.0, 1E-6);
            GeoTransform2 collapseY = GeoTransform2.Scaling(1E-6, 0.0);
            var collinear = new GeoTransform2(
                new double[,]
                {
                    { 1E-6, 1E-6, 0.0 },
                    { 0.0, 0.0, 0.0 },
                    { 0.0, 0.0, 1.0 },
                }
            );
            var circle = new GeoCircle2(GeoPoint2.Origin, 100.0);
            var fullArc = new GeoArc2(GeoPoint2.Origin, 100.0, 0.0, 0.0);
            var nearlyFullArc = new GeoArc2(GeoPoint2.Origin, 100.0, 0.0, 2.0 * Math.PI - 1E-7);

            Assert.Throws<InvalidOperationException>(() => collapseX.Transform(circle));
            Assert.Throws<InvalidOperationException>(() => collapseY.Transform(circle));
            Assert.Throws<InvalidOperationException>(() => collinear.Transform(circle));
            Assert.Throws<InvalidOperationException>(() => fullArc.TransformBy(collapseX));
            Assert.Throws<InvalidOperationException>(() => nearlyFullArc.TransformBy(collapseX));
        }

        [Fact]
        public void Row15_TransformRayAndXLine_AcceptsSmallScalingAndRefusesNaNMatrix()
        {
            GeoTransform2 mmToKm = GeoTransform2.Scaling(1E-6);
            GeoRay2 ray = new GeoRay2(new GeoPoint2(1000.0, 2000.0), GeoVector2.XAxis).TransformBy(mmToKm);
            GeoXLine2 xline = new GeoXLine2(new GeoPoint2(1000.0, 2000.0), GeoVector2.XAxis).TransformBy(mmToKm);

            Assert.True(ray.Origin.IsEqualTo(new GeoPoint2(0.001, 0.002), Tight));
            Assert.True(ray.Direction.IsEqualTo(GeoVector2.XAxis, Tight));
            Assert.True(xline.Origin.IsEqualTo(new GeoPoint2(0.001, 0.002), Tight));
            Assert.True(xline.Direction.IsEqualTo(GeoVector2.XAxis, Tight));

            var nanMatrix = new GeoTransform2(
                new double[,]
                {
                    { double.NaN, 0.0, 0.0 },
                    { 0.0, 1.0, 0.0 },
                    { 0.0, 0.0, 1.0 },
                }
            );

            Assert.Throws<InvalidOperationException>(() =>
                new GeoRay2(GeoPoint2.Origin, GeoVector2.XAxis).TransformBy(nanMatrix)
            );
            Assert.Throws<InvalidOperationException>(() =>
                new GeoXLine2(GeoPoint2.Origin, GeoVector2.XAxis).TransformBy(nanMatrix)
            );
        }

        [Fact]
        public void Row16_XLineTryIntersectWithNullFace_ThrowsArgumentNullException()
        {
            var xline = new GeoXLine2(GeoPoint2.Origin, GeoVector2.XAxis);

            Assert.Throws<ArgumentNullException>(() => xline.TryIntersectWith((GeoFace2)null, out _));
            Assert.Throws<ArgumentNullException>(() => xline.TryIntersectWith((GeoFace2)null, out _, Strict));
        }

        [Fact]
        public void Row17_TransformTryGetInverseAndIsEqualTo_RejectNaNAndOverflow()
        {
            var nanLinear = new GeoTransform2(
                new double[,]
                {
                    { double.NaN, 0.0, 0.0 },
                    { 0.0, 1.0, 0.0 },
                    { 0.0, 0.0, 1.0 },
                }
            );
            var nanTranslation = new GeoTransform2(
                new double[,]
                {
                    { 1.0, 0.0, double.NaN },
                    { 0.0, 1.0, 0.0 },
                    { 0.0, 0.0, 1.0 },
                }
            );

            Assert.False(nanLinear.TryGetInverse(out GeoTransform2 inv1, Strict));
            Assert.True(inv1.IsEqualTo(GeoTransform2.Identity, Tight));
            Assert.False(nanTranslation.TryGetInverse(out GeoTransform2 inv2, Strict));
            Assert.True(inv2.IsEqualTo(GeoTransform2.Identity, Tight));
            Assert.False(nanLinear.IsEqualTo(GeoTransform2.Identity, Strict));
            Assert.False(GeoTransform2.Identity.IsEqualTo(nanLinear, Strict));

            Assert.False(GeoTransform2.Scaling(1E-310).TryGetInverse(out GeoTransform2 inv3, default(Tolerance)));
            Assert.True(inv3.IsEqualTo(GeoTransform2.Identity, Tight));
        }

        [Fact]
        public void Row19_TriangleHugeAndInfiniteCoordinates_DoNotOverflowOrThrow()
        {
            var infiniteTriangle = new GeoTriangle2(
                GeoPoint2.Origin,
                new GeoPoint2(double.PositiveInfinity, 0.0),
                new GeoPoint2(0.0, 1.0)
            );

            Assert.True(infiniteTriangle.IsDegenerate(Strict));
            Assert.False(infiniteTriangle.TryGetCircumcircle(out _));
            Assert.False(infiniteTriangle.TryGetIncircle(out _));

            var large105 = new GeoTriangle2(GeoPoint2.Origin, new GeoPoint2(1E105, 0.0), new GeoPoint2(0.0, 1E105));

            Assert.True(large105.TryGetCircumcircle(out GeoCircle2 circum105));
            Assert.InRange(Math.Abs(circum105.Center.X - 5E104) / 5E104, 0.0, 1E-12);
            Assert.InRange(Math.Abs(circum105.Center.Y - 5E104) / 5E104, 0.0, 1E-12);
            double expectedR105 = 5E104 * Math.Sqrt(2.0);
            Assert.InRange(Math.Abs(circum105.Radius - expectedR105) / expectedR105, 0.0, 1E-12);

            var large155 = new GeoTriangle2(GeoPoint2.Origin, new GeoPoint2(1E155, 0.0), new GeoPoint2(0.0, 1E155));

            Assert.False(large155.IsDegenerate(Strict));
            Assert.True(large155.TryGetCircumcircle(out GeoCircle2 circum155));
            double expectedR155 = 5E154 * Math.Sqrt(2.0);
            Assert.InRange(Math.Abs(circum155.Radius - expectedR155) / expectedR155, 0.0, 1E-12);

            Assert.True(large155.TryGetIncircle(out GeoCircle2 incircle155));
            double expectedInRadius = 1E155 / (2.0 + Math.Sqrt(2.0));
            Assert.InRange(Math.Abs(incircle155.Radius - expectedInRadius) / expectedInRadius, 0.0, 1E-12);
            Assert.InRange(Math.Abs(incircle155.Center.X - expectedInRadius) / expectedInRadius, 0.0, 1E-12);
            Assert.InRange(Math.Abs(incircle155.Center.Y - expectedInRadius) / expectedInRadius, 0.0, 1E-12);

            Assert.True(
                large155.TryGetBarycentric(new GeoPoint2(1E154, 1E154), out double u, out double v, out double w)
            );
            Assert.Equal(0.8, u, 12);
            Assert.Equal(0.1, v, 12);
            Assert.Equal(0.1, w, 12);

            double[] angles = large155.GetAngles();
            Assert.Equal(Math.PI / 2.0, angles[0], 12);
            Assert.Equal(Math.PI / 4.0, angles[1], 12);
            Assert.Equal(Math.PI / 4.0, angles[2], 12);

            var collinearHuge = new GeoTriangle2(
                GeoPoint2.Origin,
                new GeoPoint2(1E155, 1E155),
                new GeoPoint2(2E155, 2E155)
            );
            Assert.True(collinearHuge.IsDegenerate(Strict));
        }

        [Fact]
        public void Row21_RectangleCombineWithNaNPointOrRectangle_ThrowsArgumentException()
        {
            var rect = new GeoRectangle2(GeoPoint2.Origin, 10.0, 10.0);

            Assert.Throws<ArgumentException>(() => rect.Combine(new GeoPoint2(double.NaN, 0.0)));
            Assert.Throws<ArgumentException>(() => rect.Combine(new GeoPoint2(0.0, double.NaN)));
            Assert.Throws<ArgumentException>(() =>
                rect.Combine(new[] { new GeoPoint2(double.NaN, 0.0), new GeoPoint2(5.0, 0.0) })
            );
            Assert.Throws<ArgumentException>(() =>
                rect.Combine(new GeoRectangle2(new GeoPoint2(double.NaN, 0.0), 5.0, 5.0))
            );
        }

        [Fact]
        public void Row26_DefaultAndNaNXLine_IsSameLineAsAndGetSide()
        {
            var alongX = new GeoXLine2(GeoPoint2.Origin, GeoVector2.XAxis);
            var alongY = new GeoXLine2(GeoPoint2.Origin, GeoVector2.YAxis);

            Assert.False(alongX.IsSameLineAs(default(GeoXLine2), Strict));
            Assert.False(alongY.IsSameLineAs(default(GeoXLine2), Strict));
            Assert.False(default(GeoXLine2).IsSameLineAs(alongX, Strict));
            Assert.False(default(GeoXLine2).IsSameLineAs(default(GeoXLine2), Strict));

            Assert.Throws<InvalidOperationException>(() =>
                default(GeoXLine2).GetSide(new GeoPoint2(1000.0, 1000.0), Strict)
            );
            Assert.Throws<ArgumentException>(() => alongX.GetSide(new GeoPoint2(double.NaN, 0.0), Strict));
        }

        [Fact]
        public void Row27_InvalidTriangleIntersections_AgreeBetweenGetAndTry()
        {
            var invalid = new GeoTriangle2(GeoPoint2.Origin, new GeoPoint2(10.0, 0.0), new GeoPoint2(double.NaN, 10.0));
            var line = new GeoLine2(new GeoPoint2(5.0, -1.0), new GeoPoint2(5.0, 1.0));
            var xline = new GeoXLine2(new GeoPoint2(5.0, -1.0), GeoVector2.YAxis);

            Assert.False(invalid.TryIntersectWith(line, out GeoPoint2[] tryLinePts, Strict));
            Assert.Empty(tryLinePts);
            Assert.Empty(invalid.GetIntersections(line, Strict));
            Assert.Empty(invalid.GetIntersections(line));
            Assert.Empty(line.GetIntersections(invalid, Strict));

            Assert.False(invalid.TryIntersectWith(xline, out GeoPoint2[] tryXLinePts, Strict));
            Assert.Empty(tryXLinePts);
            Assert.Empty(invalid.GetIntersections(xline, Strict));
        }

        [Fact]
        public void Row29_TransformConstructor_RejectsNonAffineBottomRow()
        {
            double[,] scaledW =
            {
                { 1.0, 0.0, 0.0 },
                { 0.0, 1.0, 0.0 },
                { 0.0, 0.0, 2.0 },
            };
            double[,] projective =
            {
                { 1.0, 0.0, 0.0 },
                { 0.0, 1.0, 0.0 },
                { 1.0, 0.0, 1.0 },
            };
            double[,] nanBottom =
            {
                { 1.0, 0.0, 0.0 },
                { 0.0, 1.0, 0.0 },
                { 0.0, 0.0, double.NaN },
            };

            Assert.Throws<ArgumentException>(() => new GeoTransform2(scaledW));
            Assert.Throws<ArgumentException>(() => new GeoTransform2(projective));
            Assert.Throws<ArgumentException>(() => new GeoTransform2(nanBottom));
        }

        [Fact]
        public void Row30_CoordinateSystemTransformBy_RejectsRankOneScalingSymmetrically()
        {
            var collinear = new GeoTransform2(
                new double[,]
                {
                    { 1.0, 1.0, 0.0 },
                    { 0.0, 0.0, 0.0 },
                    { 0.0, 0.0, 1.0 },
                }
            );

            Assert.Throws<InvalidOperationException>(() =>
                GeoCoordinateSystem2.Global.TransformBy(GeoTransform2.Scaling(1.0, 0.0))
            );
            Assert.Throws<InvalidOperationException>(() =>
                GeoCoordinateSystem2.Global.TransformBy(GeoTransform2.Scaling(0.0, 1.0))
            );
            Assert.Throws<InvalidOperationException>(() => GeoCoordinateSystem2.Global.TransformBy(collinear));

            GeoCoordinateSystem2 small = GeoCoordinateSystem2.Global.TransformBy(GeoTransform2.Scaling(1E-6));
            Assert.True(small.XAxis.IsEqualTo(GeoVector2.XAxis, Tight));
            Assert.True(small.YAxis.IsEqualTo(GeoVector2.YAxis, Tight));
        }

        [Fact]
        public void Row32_TransformFromFrame_AcceptsShortNonZeroAxis()
        {
            GeoTransform2 frame = GeoTransform2.FromFrame(new GeoPoint2(10.0, 20.0), new GeoVector2(6E-7, 8E-7));

            Assert.True(frame.Transform(GeoPoint2.Origin).IsEqualTo(new GeoPoint2(10.0, 20.0), Tight));
            Assert.True(frame.Transform(GeoVector2.XAxis).IsEqualTo(new GeoVector2(0.6, 0.8), Tight));
            Assert.Throws<InvalidOperationException>(() => GeoTransform2.FromFrame(GeoPoint2.Origin, GeoVector2.Zero));
            Assert.Throws<ArgumentException>(() =>
                GeoTransform2.FromFrame(GeoPoint2.Origin, new GeoVector2(double.NaN, 1.0))
            );
        }

        [Fact]
        public void Row35_InScope2DTypesToString_UseInvariantCulture()
        {
            CultureInfo previous = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");

                Assert.Equal("(1.5, 2.5)", new GeoPoint2(1.5, 2.5).ToString());
                Assert.Equal("(1.5, 2.5)", new GeoVector2(1.5, 2.5).ToString());
                Assert.Equal("GeoLine2[(1.5, 2.5) -> (3.5, 4.5)]", new GeoLine2(1.5, 2.5, 3.5, 4.5).ToString());
                Assert.Equal(
                    "Ray2(Origin: (1.5, 2.5), Direction: (1, 0))",
                    new GeoRay2(new GeoPoint2(1.5, 2.5), GeoVector2.XAxis).ToString()
                );
                Assert.Equal(
                    "XLine2(Origin: (1.5, 2.5), Direction: (1, 0))",
                    new GeoXLine2(new GeoPoint2(1.5, 2.5), GeoVector2.XAxis).ToString()
                );
                Assert.Equal(
                    "GeoTriangle2[(1.5, 0), (2.5, 0), (0, 3.5)]",
                    new GeoTriangle2(
                        new GeoPoint2(1.5, 0.0),
                        new GeoPoint2(2.5, 0.0),
                        new GeoPoint2(0.0, 3.5)
                    ).ToString()
                );
                Assert.Equal(
                    "GeoRectangle2[Center:(1.5, 2.5), Width:3.5, Height:4.5, AngleRad:0.5]",
                    new GeoRectangle2(new GeoPoint2(1.5, 2.5), 3.5, 4.5, 0.5).ToString()
                );
                Assert.Equal(
                    "GeoEllipse2[Center:(1.5, 2.5), MajorAxis:(1, 0), MajorRadius:3.5, MinorRadius:1.5]",
                    new GeoEllipse2(new GeoPoint2(1.5, 2.5), GeoVector2.XAxis, 3.5, 1.5).ToString()
                );
                Assert.Equal(
                    "LCS(Origin: (1.5, 2.5), X: (1, 0), Y: (0, 1))",
                    new GeoCoordinateSystem2(new GeoPoint2(1.5, 2.5), GeoVector2.XAxis).ToString()
                );
                Assert.Equal(
                    "GeoTransform2[[1, 0, 1.5], [0, 1, 2.5]]",
                    GeoTransform2.Translation(new GeoVector2(1.5, 2.5)).ToString()
                );
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = previous;
            }
        }
    }
}
