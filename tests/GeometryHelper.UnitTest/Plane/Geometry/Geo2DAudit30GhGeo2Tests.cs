using System;
using System.Globalization;
using System.Threading;
using GeometryHelper;
using GeometryHelper.Enums;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Plane
{
    /// <summary>
    /// Regression tests for the audit30 2D Geometry/ findings in package ghgeo2.
    /// </summary>
    public class Geo2DAudit30GhGeo2Tests
    {
        private static readonly Tolerance DefaultTol = new Tolerance(1E-3, 1E-5);

        private static readonly Tolerance Tight = new Tolerance(1E-9, 1E-9);

        private static void AssertSamePointSet(GeoPoint2[] expected, GeoPoint2[] actual, Tolerance tolerance)
        {
            Assert.Equal(expected.Length, actual.Length);

            foreach (GeoPoint2 p in expected)
            {
                Assert.Contains(actual, q => p.IsEqualTo(q, tolerance));
            }
        }

        [Fact]
        public void Row18_ArcChainAndLoop_RejectNonFiniteBulgeAndZeroChordEdgeOnlyChain()
        {
            GeoPoint2[] chainPts = { GeoPoint2.Origin, new GeoPoint2(10.0, 0.0) };
            GeoPoint2[] loopPts = { GeoPoint2.Origin, new GeoPoint2(10.0, 0.0), new GeoPoint2(10.0, 10.0) };

            Assert.Throws<ArgumentOutOfRangeException>(() => new GeoPolylineArc2(chainPts, new[] { double.NaN }));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new GeoPolylineArc2(chainPts, new[] { double.PositiveInfinity })
            );
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new GeoPolygonArc2(loopPts, new[] { 0.0, double.NaN, 0.0 })
            );
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new GeoPolygonArc2(loopPts, new[] { 0.0, double.NegativeInfinity, 0.0 })
            );

            // A chain built only from zero-length edges has no two distinct vertices and must be refused up front.
            Assert.Throws<ArgumentException>(() =>
                new GeoPolylineArc2(new[] { new GeoEdge2(GeoPoint2.Origin, GeoPoint2.Origin) })
            );

            // A zero-length edge beside a real one is dropped so Clone/Translate/RotateBy/Flatten all succeed.
            var cleaned = new GeoPolylineArc2(
                new[]
                {
                    new GeoEdge2(GeoPoint2.Origin, GeoPoint2.Origin),
                    new GeoEdge2(GeoPoint2.Origin, new GeoPoint2(10.0, 0.0)),
                }
            );
            Assert.Equal(2, cleaned.VertexCount);
            Assert.Equal(2, cleaned.Clone().VertexCount);
            Assert.Equal(2, cleaned.Translate(GeoVector2.XAxis).VertexCount);
            Assert.Equal(2, cleaned.RotateBy(0.5, GeoPoint2.Origin).VertexCount);
            Assert.Equal(2, cleaned.Flatten().VertexCount);

            // A tiny finite edge (1E-170 long) does not underflow to zero and stays.
            var tinyKept = new GeoPolylineArc2(
                new[]
                {
                    new GeoEdge2(GeoPoint2.Origin, new GeoPoint2(1E-170, 0.0)),
                    new GeoEdge2(new GeoPoint2(1E-170, 0.0), new GeoPoint2(10.0, 0.0)),
                }
            );
            Assert.Equal(3, tinyKept.VertexCount);
        }

        [Fact]
        public void Row28_InvalidTriangleIntersections_AgreeAcrossAllEightShapes()
        {
            var tri = new GeoTriangle2(GeoPoint2.Origin, new GeoPoint2(10.0, 0.0), new GeoPoint2(double.NaN, 10.0));
            var arc = new GeoArc2(new GeoPoint2(5.0, 0.0), 3.0, 0.0, Math.PI);
            var circle = new GeoCircle2(new GeoPoint2(5.0, 0.0), 3.0);
            var edge = new GeoEdge2(new GeoPoint2(5.0, -5.0), new GeoPoint2(5.0, 5.0));
            var face = new GeoFace2(
                new GeoPolygon2(
                    new GeoPoint2(4.0, -5.0),
                    new GeoPoint2(6.0, -5.0),
                    new GeoPoint2(6.0, 5.0),
                    new GeoPoint2(4.0, 5.0)
                )
            );
            var polygon = face.Boundary;
            var polyArc = new GeoPolygonArc2(polygon);
            var polyline = new GeoPolyline2(new GeoPoint2(5.0, -5.0), new GeoPoint2(5.0, 5.0));
            var chainArc = new GeoPolylineArc2(polyline);

            Assert.Empty(arc.GetIntersections(tri, DefaultTol));
            Assert.Empty(arc.GetIntersections(tri));
            Assert.Empty(circle.GetIntersections(tri, DefaultTol));
            Assert.Empty(circle.GetIntersections(tri));
            Assert.Empty(edge.GetIntersections(tri, DefaultTol));
            Assert.Empty(edge.GetIntersections(tri));
            Assert.Empty(face.GetIntersections(tri, DefaultTol));
            Assert.Empty(face.GetIntersections(tri));
            Assert.False(face.TryIntersectWith(tri, out GeoPoint2[] faceTryPts, DefaultTol));
            Assert.Empty(faceTryPts);
            Assert.False(face.TryIntersectWith(tri, out GeoPoint2[] faceTryDefaultPts));
            Assert.Empty(faceTryDefaultPts);
            Assert.Empty(polygon.GetIntersections(tri, DefaultTol));
            Assert.Empty(polygon.GetIntersections(tri));
            Assert.Empty(polyArc.GetIntersections(tri, DefaultTol));
            Assert.Empty(polyArc.GetIntersections(tri));
            Assert.Empty(polyline.GetIntersections(tri, DefaultTol));
            Assert.Empty(polyline.GetIntersections(tri));
            Assert.Empty(chainArc.GetIntersections(tri, DefaultTol));
            Assert.Empty(chainArc.GetIntersections(tri));
        }

        [Fact]
        public void Row29_FaceWithNonFiniteVertex_AgreesInBothDirectionsAndBetweenGetAndTryOnFiniteSides()
        {
            // Documented rule (docs/common.md): finite sides of a face with a NaN corner still meet shapes,
            // and GetIntersections / TryIntersectWith agree in both directions across all shape types.
            var face = new GeoFace2(
                new GeoPolygon2(
                    new GeoPoint2(double.NaN, 0.0),
                    new GeoPoint2(100.0, 0.0),
                    new GeoPoint2(100.0, 100.0),
                    new GeoPoint2(0.0, 100.0)
                )
            );

            var seg = new GeoLine2(new GeoPoint2(90.0, 50.0), new GeoPoint2(110.0, 50.0));
            var arc = new GeoArc2(new GeoPoint2(100.0, 50.0), 10.0, 0.0, Math.PI);
            var rect = new GeoRectangle2(new GeoPoint2(100.0, 50.0), 20.0, 20.0);
            var polyline = new GeoPolyline2(new GeoPoint2(90.0, 50.0), new GeoPoint2(110.0, 50.0));
            var polygon = rect.ToPolygon();
            var polyArc = new GeoPolygonArc2(polygon);
            var chainArc = new GeoPolylineArc2(polyline);
            var circle = new GeoCircle2(new GeoPoint2(100.0, 50.0), 10.0);
            var edge = new GeoEdge2(new GeoPoint2(90.0, 50.0), new GeoPoint2(110.0, 50.0));

            // Segment: Get and Try agree both ways, meeting the finite right side at (100, 50).
            GeoPoint2[] faceSegGet = face.GetIntersections(seg, DefaultTol);
            GeoPoint2[] segFaceGet = seg.GetIntersections(face, DefaultTol);
            Assert.Single(faceSegGet);
            Assert.True(faceSegGet[0].IsEqualTo(new GeoPoint2(100.0, 50.0), DefaultTol));
            AssertSamePointSet(faceSegGet, segFaceGet, DefaultTol);
            Assert.True(face.TryIntersectWith(seg, out GeoPoint2[] faceSegTry, DefaultTol));
            Assert.True(seg.TryIntersectWith(face, out GeoPoint2[] segFaceTry, DefaultTol));
            AssertSamePointSet(faceSegGet, faceSegTry, DefaultTol);
            AssertSamePointSet(faceSegGet, segFaceTry, DefaultTol);

            // A segment crossing only the NaN side meets nothing.
            var nanSideSeg = new GeoLine2(new GeoPoint2(50.0, -10.0), new GeoPoint2(50.0, 10.0));
            Assert.Empty(face.GetIntersections(nanSideSeg, DefaultTol));
            Assert.False(face.TryIntersectWith(nanSideSeg, out _, DefaultTol));

            // Seven shapes from the review probe (both directions, Get and Try).
            AssertSamePointSet(
                face.GetIntersections(arc, DefaultTol),
                arc.GetIntersections(face, DefaultTol),
                DefaultTol
            );
            Assert.True(face.TryIntersectWith(arc, out GeoPoint2[] faTry, DefaultTol));
            Assert.True(arc.TryIntersectWith(face, out GeoPoint2[] afTry, DefaultTol));
            AssertSamePointSet(faTry, afTry, DefaultTol);
            Assert.NotEmpty(faTry);

            AssertSamePointSet(
                face.GetIntersections(rect, DefaultTol),
                rect.GetIntersections(face, DefaultTol),
                DefaultTol
            );
            Assert.True(face.TryIntersectWith(rect, out GeoPoint2[] frTry, DefaultTol));
            Assert.True(rect.TryIntersectWith(face, out GeoPoint2[] rfTry, DefaultTol));
            AssertSamePointSet(frTry, rfTry, DefaultTol);
            Assert.Equal(2, frTry.Length);

            AssertSamePointSet(
                face.GetIntersections(polyline, DefaultTol),
                polyline.GetIntersections(face, DefaultTol),
                DefaultTol
            );
            Assert.True(face.TryIntersectWith(polyline, out GeoPoint2[] fplTry, DefaultTol));
            Assert.True(polyline.TryIntersectWith(face, out GeoPoint2[] plfTry, DefaultTol));
            AssertSamePointSet(fplTry, plfTry, DefaultTol);
            Assert.Single(fplTry);

            AssertSamePointSet(
                face.GetIntersections(polygon, DefaultTol),
                polygon.GetIntersections(face, DefaultTol),
                DefaultTol
            );
            Assert.True(face.TryIntersectWith(polygon, out GeoPoint2[] fpgTry, DefaultTol));
            Assert.True(polygon.TryIntersectWith(face, out GeoPoint2[] pgfTry, DefaultTol));
            AssertSamePointSet(fpgTry, pgfTry, DefaultTol);
            Assert.Equal(2, fpgTry.Length);

            AssertSamePointSet(
                face.GetIntersections(polyArc, DefaultTol),
                polyArc.GetIntersections(face, DefaultTol),
                DefaultTol
            );
            Assert.True(face.TryIntersectWith(polyArc, out GeoPoint2[] fpaTry, DefaultTol));
            Assert.True(polyArc.TryIntersectWith(face, out GeoPoint2[] pafTry, DefaultTol));
            AssertSamePointSet(fpaTry, pafTry, DefaultTol);
            Assert.Equal(2, fpaTry.Length);

            AssertSamePointSet(
                face.GetIntersections(chainArc, DefaultTol),
                chainArc.GetIntersections(face, DefaultTol),
                DefaultTol
            );
            Assert.True(face.TryIntersectWith(chainArc, out GeoPoint2[] fcaTry, DefaultTol));
            Assert.True(chainArc.TryIntersectWith(face, out GeoPoint2[] cafTry, DefaultTol));
            AssertSamePointSet(fcaTry, cafTry, DefaultTol);
            Assert.Single(fcaTry);

            AssertSamePointSet(
                face.GetIntersections(circle, DefaultTol),
                circle.GetIntersections(face, DefaultTol),
                DefaultTol
            );
            Assert.True(face.TryIntersectWith(circle, out GeoPoint2[] fcTry, DefaultTol));
            Assert.True(circle.TryIntersectWith(face, out GeoPoint2[] cfTry, DefaultTol));
            AssertSamePointSet(fcTry, cfTry, DefaultTol);
            Assert.Equal(2, fcTry.Length);

            AssertSamePointSet(
                face.GetIntersections(edge, DefaultTol),
                edge.GetIntersections(face, DefaultTol),
                DefaultTol
            );
            Assert.True(face.TryIntersectWith(edge, out GeoPoint2[] feTry, DefaultTol));
            Assert.True(edge.TryIntersectWith(face, out GeoPoint2[] efTry, DefaultTol));
            AssertSamePointSet(feTry, efTry, DefaultTol);
            Assert.Single(feTry);
        }

        [Fact]
        public void Row31_RemainingNine2DTypesToString_UseInvariantCulture()
        {
            CultureInfo previous = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");

                var arc = new GeoArc2(new GeoPoint2(1.5, 2.5), 3.5, 0.5, 1.5);
                var circle = new GeoCircle2(new GeoPoint2(1.5, 2.5), 3.5);
                var edge = new GeoEdge2(new GeoPoint2(0.0, 0.0), new GeoPoint2(10.0, 0.0), 0.25);
                var poly = new GeoPolygon2(
                    new GeoPoint2(0.0, 0.0),
                    new GeoPoint2(1.5, 0.0),
                    new GeoPoint2(1.5, 1.0),
                    new GeoPoint2(0.0, 1.0)
                );
                var face = new GeoFace2(poly);
                var polyArc = new GeoPolygonArc2(poly);
                var polyline = new GeoPolyline2(new GeoPoint2(0.0, 0.0), new GeoPoint2(1.5, 0.0));
                var chainArc = new GeoPolylineArc2(polyline);
                var spline = new GeoSpline2(
                    1,
                    new[] { new GeoPoint2(0.0, 0.0), new GeoPoint2(1.5, 2.5) },
                    new[] { 0.5, 0.5, 1.5, 1.5 }
                );

                Assert.Equal("GeoArc2[Center:(1.5, 2.5), R:3.5, 28.6° sweep 57.3°]", arc.ToString());
                Assert.Equal("GeoCircle2[Center:(1.5, 2.5), Radius:3.5]", circle.ToString());
                Assert.Equal("GeoEdge2[(0, 0) -> (10, 0), bulge 0.25]", edge.ToString());
                Assert.Equal("GeoFace2[Area:1.5, Holes:0]", face.ToString());
                Assert.Equal("GeoPolygon2[4 vertices, Area:1.5]", poly.ToString());
                Assert.Equal("GeoPolygonArc2[4 vertices, 4 edges, Length:5]", polyArc.ToString());
                var polyArcDecimal = new GeoPolygonArc2(
                    new GeoPolygon2(
                        new GeoPoint2(0.0, 0.0),
                        new GeoPoint2(1.25, 0.0),
                        new GeoPoint2(1.25, 1.0),
                        new GeoPoint2(0.0, 1.0)
                    )
                );
                Assert.Equal("GeoPolygonArc2[4 vertices, 4 edges, Length:4.5]", polyArcDecimal.ToString());
                Assert.Equal("GeoPolyline2[2 vertices, Length:1.5]", polyline.ToString());
                Assert.Equal("GeoPolylineArc2[2 vertices, 1 edges, Length:1.5]", chainArc.ToString());
                Assert.Equal("GeoSpline2[Degree:1, 2 control points, Domain:[0.5, 1.5]]", spline.ToString());
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = previous;
            }
        }

        [Fact]
        public void Row47a_VectorLengthNormalizeAndAngles_DoNotOverflowOrUnderflow()
        {
            var huge = new GeoVector2(1E200, 0.0);
            Assert.Equal(1E200, huge.Length);
            Assert.True(huge.Normalize().IsEqualTo(GeoVector2.XAxis, Tight));

            var tiny = new GeoVector2(3E-200, 4E-200);
            Assert.InRange(Math.Abs(tiny.Length - 5E-200) / 5E-200, 0.0, 1E-12);
            Assert.True(tiny.TryGetNormal(out GeoVector2 tinyUnit, default(Tolerance)));
            Assert.True(tinyUnit.IsEqualTo(new GeoVector2(0.6, 0.8), Tight));
            Assert.False(tiny.IsZeroLength(default(Tolerance)));

            var diag = new GeoVector2(1E155, 1E155);
            Assert.Equal(0.0, diag.GetAngleTo(diag), 12);
            Assert.Equal(0.0, diag.GetSignedAngleTo(diag), 12);
            Assert.Equal(Math.PI * 0.5, diag.GetSignedAngleTo(new GeoVector2(-1E155, 1E155)), 12);
        }

        [Fact]
        public void Row47b_TransformTryGetInverse_HandlesHugeTinyAndSubnormalDeterminants()
        {
            double[] scales = { 1E-308, 1E-200, 1E-160, 1E-157, 1E-155, 1E-154, 1E155, 1E200, 1E308 };

            foreach (double s in scales)
            {
                Assert.True(GeoTransform2.Scaling(s).TryGetInverse(out GeoTransform2 inv, DefaultTol));
                double expected = 1.0 / s;
                Assert.InRange(Math.Abs(inv[0, 0] - expected) / expected, 0.0, 1E-12);
                Assert.InRange(Math.Abs(inv[1, 1] - expected) / expected, 0.0, 1E-12);
            }

            // 1 / 1E-310 overflows double.MaxValue, so no finite inverse exists.
            Assert.False(GeoTransform2.Scaling(1E-310).TryGetInverse(out GeoTransform2 overflowInv, DefaultTol));
            Assert.True(overflowInv.IsEqualTo(GeoTransform2.Identity, Tight));
        }

        [Fact]
        public void Row47c_EllipseEccentricityAndAxes_PreserveOrdinaryBitsAndHandleExtremes()
        {
            var rng = new Random(42);
            for (int i = 0; i < 200; i++)
            {
                double a = 500.0 + rng.NextDouble() * 1000.0;
                double b = 1.0 + rng.NextDouble() * 200.0;
                var ordinary = new GeoEllipse2(GeoPoint2.Origin, GeoVector2.XAxis, a, b);
                double expectedBits = Math.Sqrt((a - b) * (a + b)) / a;

                Assert.Equal(
                    BitConverter.DoubleToInt64Bits(expectedBits),
                    BitConverter.DoubleToInt64Bits(ordinary.Eccentricity)
                );
            }

            var hugeEllipse = new GeoEllipse2(GeoPoint2.Origin, new GeoVector2(1E200, 0.0), 1E200, 5E199);
            Assert.Equal(Math.Sqrt(0.75), hugeEllipse.Eccentricity, 12);
            Assert.True(hugeEllipse.MajorAxis.IsEqualTo(GeoVector2.XAxis, Tight));

            var tinyEllipse = new GeoEllipse2(GeoPoint2.Origin, new GeoVector2(3E-200, 4E-200), 1E-200, 5E-201);
            Assert.Equal(Math.Sqrt(0.75), tinyEllipse.Eccentricity, 12);
            Assert.True(tinyEllipse.MajorAxis.IsEqualTo(new GeoVector2(0.6, 0.8), Tight));

            // Subnormal (a - b)(a + b) products around 1E-155..1E-160 must also keep full precision.
            foreach (double a in new[] { 1E-155, 1E-157, 1E-160, 1E-162 })
            {
                var subnormalEllipse = new GeoEllipse2(GeoPoint2.Origin, GeoVector2.XAxis, a, a * 0.5);
                double expected = Math.Sqrt(0.75);
                Assert.InRange(Math.Abs(subnormalEllipse.Eccentricity - expected) / expected, 0.0, 1E-14);
            }

            var tinyAxisCs = new GeoCoordinateSystem2(GeoPoint2.Origin, new GeoVector2(3E-200, 4E-200));
            Assert.True(tinyAxisCs.XAxis.IsEqualTo(new GeoVector2(0.6, 0.8), Tight));
            var hugeAxisCs = new GeoCoordinateSystem2(GeoPoint2.Origin, new GeoVector2(3E200, 4E200));
            Assert.True(hugeAxisCs.XAxis.IsEqualTo(new GeoVector2(0.6, 0.8), Tight));
        }

        [Fact]
        public void Row48a_ArcFromThreePoints_DoesNotOverflowAt1e105()
        {
            GeoArc2 arc = GeoArc2.FromThreePoints(
                GeoPoint2.Origin,
                new GeoPoint2(1E105, 1E105),
                new GeoPoint2(2E105, 0.0),
                DefaultTol
            );
            Assert.InRange(Math.Abs(arc.Center.X - 1E105) / 1E105, 0.0, 1E-12);
            Assert.InRange(Math.Abs(arc.Center.Y) / 1E105, 0.0, 1E-12);
            Assert.InRange(Math.Abs(arc.Radius - 1E105) / 1E105, 0.0, 1E-12);
        }

        [Fact]
        public void Row48b_FaceAndPolygonArcCentroids_DoNotOverflowAt1e105()
        {
            var square = new GeoPolygon2(
                GeoPoint2.Origin,
                new GeoPoint2(1E105, 0.0),
                new GeoPoint2(1E105, 1E105),
                new GeoPoint2(0.0, 1E105)
            );
            GeoPoint2 faceCentroid = new GeoFace2(square).Centroid;
            Assert.True(faceCentroid.IsValid);
            Assert.InRange(Math.Abs(faceCentroid.X - 5E104) / 5E104, 0.0, 1E-12);
            Assert.InRange(Math.Abs(faceCentroid.Y - 5E104) / 5E104, 0.0, 1E-12);

            var hole = new GeoPolygon2(
                new GeoPoint2(1E104, 1E104),
                new GeoPoint2(2E104, 1E104),
                new GeoPoint2(2E104, 2E104),
                new GeoPoint2(1E104, 2E104)
            );
            GeoPoint2 holedCentroid = new GeoFace2(square, new[] { hole }).Centroid;
            double expected = (5E104 * 100.0 - 1.5E104 * 1.0) / 99.0;
            Assert.True(holedCentroid.IsValid);
            Assert.InRange(Math.Abs(holedCentroid.X - expected) / expected, 0.0, 1E-12);
            Assert.InRange(Math.Abs(holedCentroid.Y - expected) / expected, 0.0, 1E-12);

            GeoPoint2 loopCentroid = new GeoPolygonArc2(square).Centroid;
            Assert.True(loopCentroid.IsValid);
            Assert.InRange(Math.Abs(loopCentroid.X - 5E104) / 5E104, 0.0, 1E-12);
            Assert.InRange(Math.Abs(loopCentroid.Y - 5E104) / 5E104, 0.0, 1E-12);
        }

        [Fact]
        public void Row49a_TransformRectangle_RefusesNonUniformHugeScalingAndNaNMatrix()
        {
            var unitRect = new GeoRectangle2(GeoPoint2.Origin, 1.0, 1.0);
            Assert.Throws<InvalidOperationException>(() => GeoTransform2.Scaling(1E200, 2E200).Transform(unitRect));

            var nanMatrix = new GeoTransform2(
                new double[,]
                {
                    { double.NaN, 0.0, 0.0 },
                    { 0.0, 1.0, 0.0 },
                    { 0.0, 0.0, 1.0 },
                }
            );
            var nanEx = Assert.Throws<InvalidOperationException>(() => nanMatrix.Transform(unitRect));
            Assert.Contains("finite", nanEx.Message, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void Row49b_SplineFromArc_RefusesOverflowingOrCollapsedControlPoints()
        {
            Assert.Throws<ArgumentException>(() =>
                GeoSpline2.FromArc(new GeoArc2(new GeoPoint2(1E308, 0.0), 1E308, 0.0, Math.PI * 0.5))
            );
            Assert.Throws<ArgumentException>(() =>
                GeoSpline2.FromArc(new GeoArc2(new GeoPoint2(1E10, 1E10), 1.0, 0.0, 1E-17))
            );
        }

        [Fact]
        public void Row59_SplineOperatorsWithNull_ThrowArgumentNullException()
        {
            var exPlus = Assert.Throws<ArgumentNullException>(() => (GeoSpline2)null + GeoVector2.XAxis);
            Assert.Equal("spline", exPlus.ParamName);

            var exMinus = Assert.Throws<ArgumentNullException>(() => (GeoSpline2)null - GeoVector2.XAxis);
            Assert.Equal("spline", exMinus.ParamName);
        }

        [Fact]
        public void Row60_MiddlePointAndTriangleCentroid_DoNotOverflowAt1e308()
        {
            GeoPoint2 mid = new GeoPoint2(1E308, 0.0).GetMiddlePoint(new GeoPoint2(1E308, 0.0));
            Assert.True(mid.IsValid);
            Assert.Equal(1E308, mid.X);
            Assert.Equal(0.0, mid.Y);

            var tri = new GeoTriangle2(
                new GeoPoint2(1E308, 0.0),
                new GeoPoint2(1E308, 0.0),
                new GeoPoint2(1E308, 1E308)
            );
            GeoPoint2 c = tri.Centroid;
            Assert.True(c.IsValid);
            Assert.InRange(Math.Abs(c.X - 1E308) / 1E308, 0.0, 1E-12);
            Assert.InRange(Math.Abs(c.Y - (1E308 / 3.0)) / (1E308 / 3.0), 0.0, 1E-12);
        }

        [Fact]
        public void Row61_XLineGetSide_HandlesOverflowingOffsetDifference()
        {
            var xline = new GeoXLine2(new GeoPoint2(-1E308, 0.0), GeoVector2.XAxis);

            Assert.Equal(LineSide.Left, xline.GetSide(new GeoPoint2(1E308, 10.0), DefaultTol));
            Assert.Equal(LineSide.Right, xline.GetSide(new GeoPoint2(1E308, -10.0), DefaultTol));
            Assert.Equal(LineSide.On, xline.GetSide(new GeoPoint2(1E308, 0.0), DefaultTol));
        }

        [Fact]
        public void Row62_SplineCurvature_DoesNotOverflowAtLargeRadius()
        {
            GeoSpline2 c105 = GeoSpline2.FromCircle(new GeoCircle2(GeoPoint2.Origin, 1E105));
            double k105 = c105.GetCurvatureAtParameter(0.5);
            Assert.InRange(Math.Abs(k105 - 1E-105) / 1E-105, 0.0, 1E-12);

            GeoSpline2 c155 = GeoSpline2.FromCircle(new GeoCircle2(GeoPoint2.Origin, 1E155));
            double k155 = c155.GetCurvatureAtParameter(0.5);
            Assert.InRange(Math.Abs(k155 - 1E-155) / 1E-155, 0.0, 1E-12);
        }

        [Fact]
        public void Row63a_EdgeGetParameterAtPoint_HandlesNaNAndLargeCoordinates()
        {
            var zeroEdge = new GeoEdge2(GeoPoint2.Origin, GeoPoint2.Origin);
            Assert.True(double.IsNaN(zeroEdge.GetParameterAtPoint(new GeoPoint2(double.NaN, 0.0), DefaultTol)));

            var hugeEdge = new GeoEdge2(GeoPoint2.Origin, new GeoPoint2(1E155, 0.0));
            Assert.Equal(0.5, hugeEdge.GetParameterAtPoint(new GeoPoint2(5E154, 0.0), DefaultTol), 12);
        }

        [Fact]
        public void Row63b_DefaultArcGetParameterAtPoint_ReturnsNaN()
        {
            GeoArc2 defaultArc = default;
            Assert.True(double.IsNaN(defaultArc.GetParameterAtPoint(new GeoPoint2(10.0, 0.0), DefaultTol)));
            Assert.True(double.IsNaN(defaultArc.GetParameterAtPoint(new GeoPoint2(0.0, 10.0), DefaultTol)));
        }

        [Fact]
        public void Row63c_NaNLineOffsetAndExtend_KeepNaNResultInsteadOfTooShortException()
        {
            var nanLine = new GeoLine2(new GeoPoint2(double.NaN, 0.0), new GeoPoint2(10.0, 0.0));
            Assert.False(nanLine.IsValid);
            Assert.False(nanLine.Offset(5.0, DefaultTol).IsValid);
            Assert.False(nanLine.Extend(5.0, LineEnd.End, DefaultTol).IsValid);
        }

        [Fact]
        public void AHugeArcUnderATinyNearlyEvenScale_IsCheckedOnTheSlowPath_WhenTheQuickTestUnderflows()
        {
            // err * err underflows to 0 here, which the quick similarity test must not take as an exact match:
            // a bulge 1 edge 1E100 long under Scaling(1E-90, 1E-90 * (1 + 4E-10)) bends 2.0 off a circle.
            var hugeArc = new GeoEdge2(GeoPoint2.Origin, new GeoPoint2(1E100, 0.0), 1.0);
            Assert.Throws<InvalidOperationException>(() =>
                hugeArc.TransformBy(GeoTransform2.Scaling(1E-90, 1E-90 * (1.0 + 4E-10)))
            );
        }

        [Fact]
        public void Row64_EdgeTransformBy_ChecksLongArcSimilarityAndZeroChordNonUniformScale()
        {
            var longArcEdge = new GeoEdge2(GeoPoint2.Origin, new GeoPoint2(2E10, 0.0), 1.0);
            Assert.Throws<InvalidOperationException>(() =>
                longArcEdge.TransformBy(GeoTransform2.Scaling(1.0 + 4E-13, 1.0))
            );
            Assert.Throws<InvalidOperationException>(() =>
                longArcEdge.TransformBy(GeoTransform2.Scaling(1.0 + 5E-13, 1.0))
            );

            var zeroChordBulged = new GeoEdge2(GeoPoint2.Origin, GeoPoint2.Origin, 1.0);
            GeoEdge2 scaled = zeroChordBulged.TransformBy(GeoTransform2.Scaling(2.0, 1.0));
            Assert.Equal(GeoPoint2.Origin, scaled.StartPoint);
            Assert.Equal(GeoPoint2.Origin, scaled.EndPoint);
            Assert.False(scaled.IsArc);

            // A non-zero-chord edge whose tiny bulge reads as its chord must keep its transformed bulge under skew/stretch.
            var tinyBulgeEdge = new GeoEdge2(new GeoPoint2(1000.0, 2000.0), new GeoPoint2(1100.0, 2050.0), 1E-9);
            var skew = new GeoTransform2(
                new double[,]
                {
                    { 1.0, 0.3, 0.0 },
                    { 0.0, 1.0, 0.0 },
                    { 0.0, 0.0, 1.0 },
                }
            );
            GeoEdge2 skewed = tinyBulgeEdge.TransformBy(skew);
            Assert.Equal(7.9491257342642247E-10, skewed.Bulge, 15);
            Assert.NotEqual(0.0, tinyBulgeEdge.TransformBy(GeoTransform2.Scaling(2.0, 1.0)).Bulge);
        }

        [Theory]
        [InlineData(1E-200)]
        [InlineData(1E-250)]
        [InlineData(1E-300)]
        [InlineData(1E-307)]
        public void ATinyChordBulgedEdge_UnderNonUniformScalingOrSkew_ThrowsInvalidOperationExceptionNotArgumentOutOfRange(
            double chord
        )
        {
            var edge = new GeoEdge2(GeoPoint2.Origin, new GeoPoint2(chord, 0.0), 1.0);
            var arc = new GeoArc2(GeoPoint2.Origin, chord, 0.0, Math.PI);
            var skew = new GeoTransform2(
                new double[,]
                {
                    { 1.0, 0.3, 0.0 },
                    { 0.0, 1.0, 0.0 },
                    { 0.0, 0.0, 1.0 },
                }
            );

            Assert.Throws<InvalidOperationException>(() => edge.TransformBy(GeoTransform2.Scaling(2.0, 1.0)));
            Assert.Throws<InvalidOperationException>(() => edge.TransformBy(skew));
            Assert.Throws<InvalidOperationException>(() => arc.TransformBy(GeoTransform2.Scaling(2.0, 1.0)));
        }

        [Theory]
        [InlineData(1E160)]
        [InlineData(1E200)]
        [InlineData(1E300)]
        public void AHugeChordBulgedEdge_UnderNonUniformScalingOrSkew_ThrowsInvalidOperationExceptionNotArgumentOutOfRange(
            double chord
        )
        {
            var edge = new GeoEdge2(GeoPoint2.Origin, new GeoPoint2(chord, 0.0), 1.0);
            var arc = new GeoArc2(GeoPoint2.Origin, chord, 0.0, Math.PI);
            var skew = new GeoTransform2(
                new double[,]
                {
                    { 1.0, 0.3, 0.0 },
                    { 0.0, 1.0, 0.0 },
                    { 0.0, 0.0, 1.0 },
                }
            );

            Assert.Throws<InvalidOperationException>(() => edge.TransformBy(GeoTransform2.Scaling(2.0, 1.0)));
            Assert.Throws<InvalidOperationException>(() => edge.TransformBy(skew));
            Assert.Throws<InvalidOperationException>(() => arc.TransformBy(GeoTransform2.Scaling(2.0, 1.0)));
        }
    }
}
