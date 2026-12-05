using System;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Plane
{
    /// <summary>
    /// Regression tests for 2D region, polygon, polyline and arc-chain fixes (package ghgeob).
    /// </summary>
    public class PlaneRegionAndChainAuditTests
    {
        private static readonly Tolerance Tol = new Tolerance(1E-3, 1E-5);

        #region Row 4: GeoPolygonArc2.Centroid and SignedAreaOf

        [Fact]
        public void ShallowArcOnBottomOfRectangle_CentroidStaysInsideAtExactValue()
        {
            var loop = new GeoPolygonArc2(
                new[] { new GeoPoint2(0, 0), new GeoPoint2(100, 0), new GeoPoint2(100, 1), new GeoPoint2(0, 1) },
                new[] { 1E-7, 0.0, 0.0, 0.0 }
            );

            // Chord c = 100, bulge b = 1e-7 -> sag = 5e-6, segment area = 2/3 * c * sag = 1/3e3,
            // segment centroid y = -2/5 * sag = -2e-6; combined with 100x1 rectangle (area 100, centroid y = 0.5).
            double segArea = (100.0 * 100.0 * 1E-7) / 3.0;
            double expectedY = (100.0 * 0.5 + segArea * (-2E-6)) / (100.0 + segArea);

            GeoPoint2 centroid = loop.Centroid;

            Assert.Equal(50.0, centroid.X, 9);
            Assert.Equal(expectedY, centroid.Y, 9);
            Assert.Equal(100.0 + segArea, loop.SignedArea, 9);
        }

        [Fact]
        public void RotatedRectangleCancelledBySemicircle_CentroidFallsBackToStraightCentroid()
        {
            double height = 1.25 * Math.PI;
            var raw = new GeoPolygonArc2(
                new[]
                {
                    new GeoPoint2(0, 0),
                    new GeoPoint2(10, 0),
                    new GeoPoint2(10, height),
                    new GeoPoint2(0, height),
                },
                new[] { -1.0, 0.0, 0.0, 0.0 }
            );
            GeoPolygonArc2 loop = raw.RotateBy(0.3, GeoPoint2.Origin);
            var straight = new GeoPolygon2(loop.Vertices);

            GeoPoint2 centroid = loop.Centroid;

            Assert.True(centroid.IsEqualTo(straight.Centroid, new Tolerance(1E-9, 1E-9)));
        }

        [Fact]
        public void FarFromOriginLoopWithArc_CentroidKeepsPrecision()
        {
            const double offset = 1E12;
            const double height = 39.5;
            var loop = new GeoPolygonArc2(
                new[]
                {
                    new GeoPoint2(offset, 0),
                    new GeoPoint2(offset + 100, 0),
                    new GeoPoint2(offset + 100, height),
                    new GeoPoint2(offset, height),
                },
                new[] { -1.0, 0.0, 0.0, 0.0 }
            );

            // Rectangle 100 x 39.5 (area 3950, y = 19.75) minus inward semicircle of radius 50 on bottom
            // (area 0.5 * pi * 2500 = 3926.99..., centroid y = 4 * 50 / (3 * pi)).
            double rectArea = 100.0 * height;
            double semiArea = 0.5 * Math.PI * 50.0 * 50.0;
            double semiY = 4.0 * 50.0 / (3.0 * Math.PI);
            double expectedY = (rectArea * (height * 0.5) - semiArea * semiY) / (rectArea - semiArea);

            GeoPoint2 centroid = loop.Centroid;

            Assert.Equal(offset + 50.0, centroid.X, 4);
            Assert.Equal(expectedY, centroid.Y, 4);
        }

        #endregion

        #region Row 5: GeoPolygonArc2.IsSimple

        [Fact]
        public void LoopWithCollinearBacktrackingEdge_IsNotSimple()
        {
            var loop = new GeoPolygonArc2(
                new[]
                {
                    new GeoPoint2(0, 0),
                    new GeoPoint2(10, 0),
                    new GeoPoint2(10, 10),
                    new GeoPoint2(0, 10),
                    new GeoPoint2(0, 2),
                    new GeoPoint2(0, 8),
                }
            );

            Assert.False(loop.IsSimple(Tol));
        }

        [Fact]
        public void CollinearThreeVertexLoop_IsNotSimple()
        {
            var loop = new GeoPolygonArc2(new[] { new GeoPoint2(0, 0), new GeoPoint2(10, 0), new GeoPoint2(5, 0) });

            Assert.False(loop.IsSimple(Tol));
        }

        [Fact]
        public void ConcentricOverlappingArcs_IsNotSimple()
        {
            double q = Math.Tan(Math.PI / 8.0);
            double threeQ = Math.Tan(3.0 * Math.PI / 8.0);
            var loop = new GeoPolygonArc2(
                new[] { new GeoPoint2(10, 0), new GeoPoint2(0, 10), new GeoPoint2(-10, 0), new GeoPoint2(0, -10) },
                new[] { q, -threeQ, q, q }
            );

            Assert.False(loop.IsSimple(Tol));
        }

        [Fact]
        public void ClosingArcPassingThroughMiddleVertex_IsNotSimple()
        {
            // Three edges (all pairwise neighbours): edge 0 is (0,0)->(10,0), edge 1 is (10,0)->(10,10),
            // and closing edge 2 is CW semicircle (10,10)->(0,0) passing directly through V1 = (10,0).
            // Base exempted both StartPoint and EndPoint of edge i for every neighbour pair, exempting V1 in all three pairs.
            var loop = new GeoPolygonArc2(
                new[] { new GeoPoint2(0, 0), new GeoPoint2(10, 0), new GeoPoint2(10, 10) },
                new[] { 0.0, 0.0, -1.0 }
            );

            Assert.False(loop.IsSimple(Tol));
        }

        [Fact]
        public void ShortStraightEdgeCrossingAnotherEdge_IsNotSimple()
        {
            // Edge 2 has length 0.5 <= coarse.EqualPoint (1.0) and crosses edge 0 at (5, 0).
            var loop = new GeoPolygonArc2(
                new[] { new GeoPoint2(0, 0), new GeoPoint2(10, 0), new GeoPoint2(5, 0.25), new GeoPoint2(5, -0.25) }
            );

            Assert.False(loop.IsSimple(new Tolerance(1.0, 1E-5)));
        }

        #endregion

        #region Row 6: GeoPolylineArc2 trailing bulge

        [Fact]
        public void OpenChainIgnoresBulgePastLastEdge_InEqualityReverseAndClosing()
        {
            var withTrailing = new GeoPolylineArc2(
                new[] { new GeoPoint2(0, 0), new GeoPoint2(10, 0) },
                new[] { 0.5, 1.0 }
            );
            var withoutTrailing = new GeoPolylineArc2(
                new[] { new GeoPoint2(0, 0), new GeoPoint2(10, 0) },
                new[] { 0.5 }
            );

            Assert.Equal(0.0, withTrailing.GetBulgeAt(1), 12);
            Assert.True(withTrailing.Equals(withoutTrailing));
            Assert.Equal(withoutTrailing.GetHashCode(), withTrailing.GetHashCode());
            Assert.True(withTrailing.Reverse().Reverse().Equals(withTrailing));

            var open = new GeoPolylineArc2(
                new[] { new GeoPoint2(0, 0), new GeoPoint2(10, 0), new GeoPoint2(10, 10) },
                new[] { 0.0, 0.0, 1.0 }
            );
            GeoPolygonArc2 closed = open.ToPolygonArc2();
            Assert.Equal(0.0, closed.GetBulgeAt(2), 12);
            Assert.False(closed.HasArcs);

            var trailingNaN = new GeoPolylineArc2(
                new[] { new GeoPoint2(0, 0), new GeoPoint2(10, 0) },
                new[] { 0.0, double.NaN }
            );
            Assert.True(
                trailingNaN.TryIntersectWith(
                    new GeoLine2(new GeoPoint2(5, -5), new GeoPoint2(5, 5)),
                    out GeoPoint2[] hits,
                    Tol
                )
            );
            Assert.Single(hits);
            Assert.True(hits[0].IsEqualTo(new GeoPoint2(5, 0), Tol));
        }

        #endregion

        #region Row 9: GeoFace2.Centroid

        [Fact]
        public void FaceFarFromOriginWithConcentricHole_CentroidKeepsPrecision()
        {
            const double x0 = 1E12;
            var boundary = new GeoPolygon2(
                new GeoPoint2(x0, 0),
                new GeoPoint2(x0 + 100, 0),
                new GeoPoint2(x0 + 100, 100),
                new GeoPoint2(x0, 100)
            );
            var hole = new GeoPolygon2(
                new GeoPoint2(x0 + 0.05, 0.05),
                new GeoPoint2(x0 + 99.95, 0.05),
                new GeoPoint2(x0 + 99.95, 99.95),
                new GeoPoint2(x0 + 0.05, 99.95)
            );
            var face = new GeoFace2(boundary, new[] { hole });

            GeoPoint2 centroid = face.Centroid;

            Assert.Equal(x0 + 50.0, centroid.X, 9);
            Assert.Equal(50.0, centroid.Y, 9);
        }

        [Fact]
        public void FaceWhoseHolesExceedBoundaryArea_CentroidFallsBackToBoundaryCentroid()
        {
            var boundary = new GeoPolygon2(
                new GeoPoint2(0, 0),
                new GeoPoint2(10, 0),
                new GeoPoint2(10, 10),
                new GeoPoint2(0, 10)
            );
            var hole = new GeoPolygon2(
                new GeoPoint2(0, 0),
                new GeoPoint2(9, 0),
                new GeoPoint2(9, 9),
                new GeoPoint2(0, 9)
            );
            var face = new GeoFace2(boundary, new[] { hole, hole });

            Assert.Equal(0.0, face.Area, 12);
            Assert.True(face.Centroid.IsEqualTo(boundary.Centroid, new Tolerance(1E-9, 1E-9)));
        }

        #endregion

        #region Row 14: Preserving small edges when widening and converting

        [Fact]
        public void ConvertingBetweenLoopAndChainAndWidening_PreservesEdgesShorterThanGlobalTolerance()
        {
            var fine = new Tolerance(1E-6, 1E-6);
            var rect = new GeoPolygonArc2(
                new[] { new GeoPoint2(0, 0), new GeoPoint2(100, 0), new GeoPoint2(100, 50), new GeoPoint2(0, 50) }
            );
            GeoPolygonArc2 filleted = rect.Fillet(0.0005, fine);
            Assert.Equal(8, filleted.EdgeCount);

            GeoPolylineArc2 opened = filleted.ToPolylineArc2();
            Assert.Equal(8, opened.EdgeCount);
            Assert.True(opened.HasArcs);

            GeoPolygonArc2 closed = opened.ToPolygonArc2();
            Assert.Equal(8, closed.EdgeCount);
            Assert.True(closed.HasArcs);

            GeoPolygon2 smallPoly = new GeoPolygon2(
                new GeoPoint2(0, 0),
                new GeoPoint2(1, 0),
                new GeoPoint2(1, 1),
                new GeoPoint2(0, 1)
            ).TransformBy(GeoTransform2.Scaling(0.0005));
            GeoPolyline2 smallLine = smallPoly.ToPolyline();

            var widenedLoop = new GeoPolygonArc2(smallPoly);
            Assert.Equal(4, widenedLoop.EdgeCount);

            var widenedChain = new GeoPolylineArc2(smallLine);
            Assert.Equal(4, widenedChain.EdgeCount);
        }

        [Fact]
        public void ToPolygonArc2_DropsClosingVertexWithinToleranceWhileKeepingShortInnerEdges()
        {
            var roundingGap = new GeoPolylineArc2(
                new[] { new GeoPoint2(0, 0), new GeoPoint2(10, 0), new GeoPoint2(10, 10), new GeoPoint2(1E-13, 0) },
                new[] { 0.0, 0.0, 0.0 }
            );
            Assert.Equal(3, roundingGap.ToPolygonArc2().VertexCount);

            var smallGap = new GeoPolylineArc2(
                new[] { new GeoPoint2(0, 0), new GeoPoint2(10, 0), new GeoPoint2(10, 10), new GeoPoint2(1E-6, 0) },
                new[] { 0.0, 0.0, 0.0 }
            );
            Assert.Equal(3, smallGap.ToPolygonArc2().VertexCount);

            var rotated = new GeoPolylineArc2(
                new[]
                {
                    new GeoPoint2(100, 100),
                    new GeoPoint2(110, 100),
                    new GeoPoint2(110, 110),
                    new GeoPoint2(100, 100),
                },
                new[] { 0.0, 0.3, 0.0 }
            )
                .RotateBy(0.7, new GeoPoint2(3, 7))
                .RotateBy(-0.7, new GeoPoint2(3, 7));
            Assert.Equal(3, rotated.ToPolygonArc2().VertexCount);
        }

        #endregion

        #region Row 22: GeoFace2.IsEqualTo bipartite hole matching

        [Fact]
        public void FaceHoleMatching_UsesBacktrackingAndIsSymmetricRegardlessOfOrder()
        {
            var boundary = new GeoPolygon2(
                new GeoPoint2(0, 0),
                new GeoPoint2(100, 0),
                new GeoPoint2(100, 100),
                new GeoPoint2(0, 100)
            );
            GeoPolygon2 SquareAt(double x) =>
                new GeoPolygon2(
                    new GeoPoint2(x, 10),
                    new GeoPoint2(x + 5, 10),
                    new GeoPoint2(x + 5, 15),
                    new GeoPoint2(x, 15)
                );

            var loose = new Tolerance(1.0, 1E-5);
            var face1 = new GeoFace2(boundary, new[] { SquareAt(20.0), SquareAt(20.8) });
            var face2 = new GeoFace2(boundary, new[] { SquareAt(20.4), SquareAt(19.6) });
            var face3 = new GeoFace2(boundary, new[] { SquareAt(20.4), SquareAt(18.0) });

            Assert.True(face1.IsEqualTo(face2, loose));
            Assert.True(face2.IsEqualTo(face1, loose));
            Assert.False(face1.IsEqualTo(face3, loose));
            Assert.False(face3.IsEqualTo(face1, loose));
        }

        #endregion

        #region Row 24: GeoPolygonArc2.TransformBy non-finite transform guard

        [Fact]
        public void PolygonArcTransformByNonFiniteMatrix_ThrowsArgumentExceptionNamingTransform()
        {
            var straight = new GeoPolygonArc2(
                new[] { new GeoPoint2(0, 0), new GeoPoint2(10, 0), new GeoPoint2(0, 10) }
            );
            var curved = new GeoPolygonArc2(
                new[] { new GeoPoint2(0, 0), new GeoPoint2(10, 0), new GeoPoint2(0, 10) },
                new[] { 0.5, 0.0, 0.0 }
            );
            GeoTransform2 nanTransform = GeoTransform2.Translation(new GeoVector2(double.NaN, 0));

            Assert.Equal(
                "transform",
                Assert.Throws<ArgumentException>(() => straight.TransformBy(nanTransform)).ParamName
            );
            Assert.Equal(
                "transform",
                Assert.Throws<ArgumentException>(() => curved.TransformBy(nanTransform)).ParamName
            );
        }

        #endregion

        #region Row 28: GeoPolygon2.Centroid scaling against overflow and underflow

        [Fact]
        public void HugeAndTinyPolygonCentroid_AvoidsOverflowAndUnderflow()
        {
            const double huge = 1E110;
            var hugeSquare = new GeoPolygon2(
                new GeoPoint2(0, 0),
                new GeoPoint2(huge, 0),
                new GeoPoint2(huge, huge),
                new GeoPoint2(0, huge)
            );
            GeoPoint2 hugeCentroid = hugeSquare.Centroid;
            Assert.True(hugeCentroid.IsValid);
            Assert.Equal(0.5 * huge, hugeCentroid.X, 1E95);
            Assert.Equal(0.5 * huge, hugeCentroid.Y, 1E95);

            const double tiny = 1E-120;
            GeoPolygon2 tinySquare = new GeoPolygon2(
                new GeoPoint2(0, 0),
                new GeoPoint2(1, 0),
                new GeoPoint2(1, 1),
                new GeoPoint2(0, 1)
            ).TransformBy(GeoTransform2.Scaling(tiny));
            GeoPoint2 tinyCentroid = tinySquare.Centroid;
            Assert.True(tinyCentroid.IsValid);
            Assert.True(Math.Abs(tinyCentroid.X - 0.5 * tiny) <= 1E-132);
            Assert.True(Math.Abs(tinyCentroid.Y - 0.5 * tiny) <= 1E-132);
        }

        #endregion

        #region Row 31: GeoPolyline2.ToPolygon closing threshold uses whole polyline extent

        [Fact]
        public void LargePolylineEndingARoundingOffOrigin_DropsClosingVertex()
        {
            var closedWithRounding = new GeoPolyline2(
                new GeoPoint2(0, 0),
                new GeoPoint2(1E8, 0),
                new GeoPoint2(1E8, 1E8),
                new GeoPoint2(0, 1E8),
                new GeoPoint2(1E-8, 0)
            );

            Assert.Equal(4, closedWithRounding.ToPolygon().VertexCount);

            var openGap = new GeoPolyline2(
                new GeoPoint2(0, 0),
                new GeoPoint2(100, 0),
                new GeoPoint2(100, 100),
                new GeoPoint2(0, 100),
                new GeoPoint2(0.0001, 0)
            );

            Assert.Equal(5, openGap.ToPolygon().VertexCount);
        }

        #endregion

        #region Row 33: GeoPolylineArc2 and GeoPolygonArc2 Flatten validates chordTolerance even without arcs

        [Fact]
        public void FlattenStraightChainAndLoop_RefusesNegativeOrNaNChordTolerance()
        {
            var chain = new GeoPolylineArc2(new[] { new GeoPoint2(0, 0), new GeoPoint2(10, 0) });
            var loop = new GeoPolygonArc2(new[] { new GeoPoint2(0, 0), new GeoPoint2(10, 0), new GeoPoint2(0, 10) });

            Assert.Equal(
                "chordTolerance",
                Assert.Throws<ArgumentOutOfRangeException>(() => chain.Flatten(-1.0)).ParamName
            );
            Assert.Equal(
                "chordTolerance",
                Assert.Throws<ArgumentOutOfRangeException>(() => chain.Flatten(double.NaN)).ParamName
            );
            Assert.Equal(
                "chordTolerance",
                Assert.Throws<ArgumentOutOfRangeException>(() => loop.Flatten(-1.0)).ParamName
            );
            Assert.Equal(
                "chordTolerance",
                Assert.Throws<ArgumentOutOfRangeException>(() => loop.Flatten(double.NaN)).ParamName
            );
        }

        #endregion

        #region Row 34: GeoPolylineArc2.TryIntersectWith(GeoPolygonArc2) argument order

        [Fact]
        public void ChainTryIntersectWithLoop_MatchesGetIntersectionsOrder()
        {
            var loop = new GeoPolygonArc2(
                new[] { new GeoPoint2(0, 0), new GeoPoint2(10, 0), new GeoPoint2(10, 10), new GeoPoint2(0, 10) }
            );
            // Edge 0 crosses top of loop at (5, 10); edge 1 crosses bottom of loop at (5, 0).
            var chain = new GeoPolylineArc2(new[] { new GeoPoint2(5, 15), new GeoPoint2(5, 5), new GeoPoint2(5, -5) });

            GeoPoint2[] expected = chain.GetIntersections(loop, Tol);
            Assert.Equal(2, expected.Length);
            Assert.True(expected[0].IsEqualTo(new GeoPoint2(5, 10), Tol));
            Assert.True(expected[1].IsEqualTo(new GeoPoint2(5, 0), Tol));

            Assert.True(chain.TryIntersectWith(loop, out GeoPoint2[] actual, Tol));
            Assert.Equal(expected.Length, actual.Length);
            Assert.True(actual[0].IsEqualTo(expected[0], Tol));
            Assert.True(actual[1].IsEqualTo(expected[1], Tol));

            Assert.True(chain.TryIntersectWith(loop, out GeoPoint2[] actualDefault));
            Assert.Equal(expected.Length, actualDefault.Length);
            Assert.True(actualDefault[0].IsEqualTo(expected[0], Tol));
            Assert.True(actualDefault[1].IsEqualTo(expected[1], Tol));
        }

        #endregion

        #region Row 37: Null operand guard on translation operators

        [Fact]
        public void TranslationOperatorsOnNullChainOrLoop_ThrowArgumentNullException()
        {
            GeoVector2 v = GeoVector2.XAxis;

            Assert.Throws<ArgumentNullException>(() => (GeoPolyline2)null + v);
            Assert.Throws<ArgumentNullException>(() => (GeoPolyline2)null - v);
            Assert.Throws<ArgumentNullException>(() => (GeoPolygon2)null + v);
            Assert.Throws<ArgumentNullException>(() => (GeoPolygon2)null - v);
            Assert.Throws<ArgumentNullException>(() => (GeoPolylineArc2)null + v);
            Assert.Throws<ArgumentNullException>(() => (GeoPolylineArc2)null - v);
            Assert.Throws<ArgumentNullException>(() => (GeoPolygonArc2)null + v);
            Assert.Throws<ArgumentNullException>(() => (GeoPolygonArc2)null - v);
        }

        #endregion
    }
}
