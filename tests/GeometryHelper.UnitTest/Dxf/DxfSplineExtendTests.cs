using System;
using System.Collections.Generic;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Extending an open <see cref="DxfSpline"/> past its start or end, measured against AutoCAD 2021's console
    /// (<c>accoreconsole.exe</c>): fit-point splines, CV splines of degrees 1 to 4, rational splines, 3D non-planar
    /// splines, and closed-spline refusal.
    /// </summary>
    public sealed class DxfSplineExtendTests
    {
        private static readonly Tolerance Exact = new Tolerance(1E-9, 1E-9);

        private static DxfSpline FitSpline(
            DxfKnotParameterizationEnum param = DxfKnotParameterizationEnum.Chord,
            GeoVector3? endTangent = null
        )
        {
            var spline = new DxfSpline();
            var fit = new DxfFitData(
                new[] { new GeoPoint3(0, 0, 0), new GeoPoint3(10, 10, 0), new GeoPoint3(20, 0, 0) },
                3,
                1E-10
            )
            {
                KnotParam = param,
            };

            if (endTangent.HasValue)
            {
                fit.TangentsExist = true;
                fit.EndTangent = endTangent.Value;
            }

            spline.FitData = fit;
            return spline;
        }

        private static DxfSpline CubicCv(double uMax) =>
            new DxfSpline(
                3,
                false,
                false,
                false,
                new[]
                {
                    new GeoPoint3(0, 0, 0),
                    new GeoPoint3(5, 10, 0),
                    new GeoPoint3(15, 10, 0),
                    new GeoPoint3(20, 0, 0),
                },
                new[] { 0.0, 0, 0, 0, uMax, uMax, uMax, uMax },
                null,
                1E-10,
                1E-9
            );

        private static void AssertBitForBit(
            IReadOnlyList<GeoPoint3> expected,
            IReadOnlyList<GeoPoint3> actual,
            int offset
        )
        {
            for (int i = 0; i < expected.Count; i++)
            {
                Assert.Equal(
                    BitConverter.DoubleToInt64Bits(expected[i].X),
                    BitConverter.DoubleToInt64Bits(actual[offset + i].X)
                );
                Assert.Equal(
                    BitConverter.DoubleToInt64Bits(expected[i].Y),
                    BitConverter.DoubleToInt64Bits(actual[offset + i].Y)
                );
                Assert.Equal(
                    BitConverter.DoubleToInt64Bits(expected[i].Z),
                    BitConverter.DoubleToInt64Bits(actual[offset + i].Z)
                );
            }
        }

        private static void AssertPoints(IReadOnlyList<GeoPoint3> expected, IReadOnlyList<GeoPoint3> actual)
        {
            Assert.Equal(expected.Count, actual.Count);

            for (int i = 0; i < expected.Count; i++)
            {
                Assert.True(
                    expected[i].IsEqualTo(actual[i], Exact),
                    "CP[" + i + "]: expected " + expected[i] + ", got " + actual[i]
                );
            }
        }

        private static void AssertNumbers(
            IReadOnlyList<double> expected,
            IReadOnlyList<double> actual,
            double tol = 1E-9
        )
        {
            Assert.Equal(expected.Count, actual.Count);

            for (int i = 0; i < expected.Count; i++)
            {
                Assert.True(
                    Math.Abs(expected[i] - actual[i]) <= tol,
                    "[" + i + "]: expected " + expected[i] + ", got " + actual[i]
                );
            }
        }

        private static int Flags70(DxfSpline spline)
        {
            var db = new DxfDatabase("AC1027");
            db.ModelSpace.AppendEntity((DxfSpline)spline.Clone());
            string dxf = db.ToText();
            string[] lines = dxf.Split('\n');
            bool inSpline = false;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                string code = lines[i].Trim();
                string value = lines[i + 1].Trim();

                if (code == "0" && value == "SPLINE")
                {
                    inSpline = true;
                }
                else if (inSpline && code == "0")
                {
                    break;
                }
                else if (inSpline && code == "70")
                {
                    return int.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
                }
            }

            return 0;
        }

        private static int RawGroupCount(DxfSpline spline, int groupCode)
        {
            var db = new DxfDatabase("AC1027");
            db.ModelSpace.AppendEntity((DxfSpline)spline.Clone());
            string dxf = db.ToText();
            string[] lines = dxf.Split('\n');
            bool inSpline = false;
            int count = 0;
            string wanted = groupCode.ToString(System.Globalization.CultureInfo.InvariantCulture);

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                string code = lines[i].Trim();
                string value = lines[i + 1].Trim();

                if (code == "0" && value == "SPLINE")
                {
                    inSpline = true;
                }
                else if (inSpline && code == "0")
                {
                    break;
                }
                else if (inSpline && code == wanted)
                {
                    count++;
                }
            }

            return count;
        }

        [Fact]
        public void NaturalFitSpline_ExtendedAtEndThenAgainAndAtStart_MatchesAutoCad2021()
        {
            // AutoCAD 2021 (accoreconsole): fit spline (0,0)-(10,10)-(20,0) extended to x=25 then x=35.
            DxfSpline spline = FitSpline();
            IReadOnlyList<GeoPoint3> original = spline.ControlPoints;
            GeoVector3 endTangentBefore = spline.GetFirstDerivative(spline.EndParam);

            spline.Extend(false, new GeoPoint3(25, -7.5, 0));

            Assert.Equal(3, spline.Degree);
            Assert.Equal(8, spline.NumControlPoints);
            Assert.Equal(0, RawGroupCount(spline, 11));
            Assert.Equal(0, RawGroupCount(spline, 44));
            Assert.Equal(1280, Flags70(spline) & ~8);
            AssertBitForBit(original, spline.ControlPoints, 0);
            AssertPoints(
                new[]
                {
                    original[0],
                    original[1],
                    original[2],
                    original[3],
                    original[4],
                    new GeoPoint3(21.666666666667, -2.5, 0),
                    new GeoPoint3(23.333333333333, -5.0, 0),
                    new GeoPoint3(25.0, -7.5, 0),
                },
                spline.ControlPoints
            );
            double s1 = Math.Sqrt(200.0);
            double s2 = 2.0 * s1;
            double s3 = 2.5 * s1;
            AssertNumbers(new[] { 0.0, 0, 0, 0, s1, s2, s2, s2, s3, s3, s3, s3 }, spline.Knots);
            Assert.True(spline.GetFirstDerivative(spline.EndParam).IsEqualTo(endTangentBefore, Exact));

            // Extending a second time to x=35 appends another straight span.
            IReadOnlyList<GeoPoint3> afterFirst = spline.ControlPoints;
            spline.Extend(false, new GeoPoint3(35, -22.5, 0));
            Assert.Equal(11, spline.NumControlPoints);
            Assert.Equal(1280, Flags70(spline) & ~8);
            AssertBitForBit(afterFirst, spline.ControlPoints, 0);
            double s4 = 3.5 * s1;
            AssertNumbers(new[] { 0.0, 0, 0, 0, s1, s2, s2, s2, s3, s3, s3, s4, s4, s4, s4 }, spline.Knots);
            Assert.True(spline.EndPoint.IsEqualTo(new GeoPoint3(35, -22.5, 0), Exact));

            // Extending at start to x=-5 prepends 3 CPs and keeps old 5 CPs bit-for-bit at indices 3..7.
            DxfSpline startSpline = FitSpline();
            IReadOnlyList<GeoPoint3> startOrig = startSpline.ControlPoints;
            startSpline.Extend(true, new GeoPoint3(-5, -7.5, 0));
            Assert.Equal(8, startSpline.NumControlPoints);
            Assert.Equal(1280, Flags70(startSpline) & ~8);
            AssertBitForBit(startOrig, startSpline.ControlPoints, 3);
            double sNeg = -0.5 * s1;
            AssertNumbers(new[] { sNeg, sNeg, sNeg, sNeg, 0.0, 0, 0, s1, s2, s2, s2, s2 }, startSpline.Knots);
            Assert.True(startSpline.StartPoint.IsEqualTo(new GeoPoint3(-5, -7.5, 0), Exact));
        }

        [Fact]
        public void FitSplineWithSqrtUniformAndExplicitEndTangent_MatchesAutoCad2021()
        {
            // SqrtChord: 70 1096 -> 1288, end knot 7.521206186173 -> 9.401507732716.
            DxfSpline sqrtSpline = FitSpline(DxfKnotParameterizationEnum.SqrtChord);
            IReadOnlyList<GeoPoint3> origSqrt = sqrtSpline.ControlPoints;
            sqrtSpline.Extend(false, new GeoPoint3(25, -7.5, 0));
            Assert.Equal(8, sqrtSpline.NumControlPoints);
            Assert.Equal(1280, Flags70(sqrtSpline) & ~8);
            AssertBitForBit(origSqrt, sqrtSpline.ControlPoints, 0);
            Assert.Equal(9.401507732716, sqrtSpline.EndParam, 9);

            // Uniform: 70 1160 -> 1288, end knot 2.0 -> 2.5.
            DxfSpline unifSpline = FitSpline(DxfKnotParameterizationEnum.Uniform);
            IReadOnlyList<GeoPoint3> origUnif = unifSpline.ControlPoints;
            unifSpline.Extend(false, new GeoPoint3(25, -7.5, 0));
            Assert.Equal(8, unifSpline.NumControlPoints);
            Assert.Equal(1280, Flags70(unifSpline) & ~8);
            AssertBitForBit(origUnif, unifSpline.ControlPoints, 0);
            Assert.Equal(2.5, unifSpline.EndParam, 9);

            // Explicit end tangent (1,0,0): nonzero end curvature -> 2 new spans (5 -> 11 CPs), group 13 removed.
            DxfSpline tanSpline = FitSpline(DxfKnotParameterizationEnum.Chord, new GeoVector3(1, 0, 0));
            IReadOnlyList<GeoPoint3> origTan = tanSpline.ControlPoints;
            tanSpline.Extend(false, new GeoPoint3(25.0, 0.166862703796, 0));
            Assert.Equal(11, tanSpline.NumControlPoints);
            Assert.Equal(0, RawGroupCount(tanSpline, 13));
            Assert.Equal(0, RawGroupCount(tanSpline, 11));
            Assert.Equal(1280, Flags70(tanSpline) & ~8);
            AssertBitForBit(origTan, tanSpline.ControlPoints, 0);
            Assert.Equal(33.238193384151, tanSpline.EndParam, 8);
            Assert.Equal(28.551038169361, tanSpline.Knots[8], 8);
        }

        [Fact]
        public void CubicCvSpline_OneSpanAndTwoSpanAndNonUniform_MatchesAutoCad2021()
        {
            // Single-span cubic [0..1] to x=22: 4 -> 7 CPs, end (22, -5.504363796069), end knot 1.158406063268.
            DxfSpline c1 = CubicCv(1.0);
            IReadOnlyList<GeoPoint3> orig1 = c1.ControlPoints;
            c1.Extend(false, new GeoPoint3(22.0, -5.504363796069, 0));
            Assert.Equal(3, c1.Degree);
            Assert.Equal(7, c1.NumControlPoints);
            AssertBitForBit(orig1, c1.ControlPoints, 0);
            Assert.Equal(1.158406063268, c1.EndParam, 9);
            Assert.True(c1.ControlPoints[4].IsEqualTo(new GeoPoint3(20.792030316339, -1.584060632678, 0), Exact));
            Assert.True(c1.ControlPoints[5].IsEqualTo(new GeoPoint3(21.458598228278, -3.419046074156, 0), Exact));
            Assert.True(c1.ControlPoints[6].IsEqualTo(new GeoPoint3(22.0, -5.504363796069, 0), Exact));

            // Two-span extension [0..10] to x=25: transition knot 10.670820393250, end knot 13.556940131083 (4 -> 10 CPs).
            DxfSpline c10 = CubicCv(10.0);
            IReadOnlyList<GeoPoint3> orig10 = c10.ControlPoints;
            c10.Extend(false, new GeoPoint3(25.0, -11.341640786500, 0));
            Assert.Equal(10, c10.NumControlPoints);
            AssertBitForBit(orig10, c10.ControlPoints, 0);
            Assert.Equal(10.670820393250, c10.Knots[7], 9);
            Assert.Equal(13.556940131083, c10.EndParam, 9);
            Assert.True(c10.ControlPoints[6].IsEqualTo(new GeoPoint3(20.961230589875, -2.102461179750, 0), Exact));
            Assert.True(c10.ControlPoints[9].IsEqualTo(new GeoPoint3(25.0, -11.341640786500, 0), Exact));

            // Non-uniform 5-CP cubic [0,0,0,0,0.3,1.7,1.7,1.7,1.7] at end and start.
            var pts = new[]
            {
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(5, 10, 0),
                new GeoPoint3(10, 12, 0),
                new GeoPoint3(15, 10, 0),
                new GeoPoint3(20, 0, 0),
            };
            var knots = new[] { 0.0, 0, 0, 0, 0.3, 1.7, 1.7, 1.7, 1.7 };
            var endSpline = new DxfSpline(3, false, false, false, pts, knots, null, 1E-10, 1E-9);
            endSpline.Extend(false, new GeoPoint3(25.0, -11.960217808379, 0));
            Assert.Equal(8, endSpline.NumControlPoints);
            AssertBitForBit(pts, endSpline.ControlPoints, 0);
            Assert.Equal(2.142163944062, endSpline.EndParam, 9);

            var startSpline = new DxfSpline(3, false, false, false, pts, knots, null, 1E-10, 1E-9);
            startSpline.Extend(true, new GeoPoint3(-5.0, -10.313980738573, 0));
            Assert.Equal(8, startSpline.NumControlPoints);
            AssertBitForBit(pts, startSpline.ControlPoints, 3);
            Assert.Equal(-0.081684456917, startSpline.StartParam, 9);
        }

        [Fact]
        public void Degree1Degree2AndDegree4Splines_MatchAutoCad2021()
        {
            // Curved degree 2 elevates to degree 3 at end and start.
            var qEnd = new DxfSpline(
                2,
                false,
                false,
                false,
                new[] { new GeoPoint3(0, 0, 0), new GeoPoint3(10, 10, 0), new GeoPoint3(20, 0, 0) },
                new[] { 0.0, 0, 0, 2, 2, 2 },
                null,
                1E-10,
                1E-9
            );
            qEnd.Extend(false, new GeoPoint3(25.0, -6.229166666667, 0));
            Assert.Equal(3, qEnd.Degree);
            Assert.Equal(7, qEnd.NumControlPoints);
            Assert.Equal(2.5, qEnd.EndParam, 9);
            Assert.True(qEnd.ControlPoints[6].IsEqualTo(new GeoPoint3(25.0, -6.229166666667, 0), Exact));

            var qStart = new DxfSpline(
                2,
                false,
                false,
                false,
                new[] { new GeoPoint3(0, 0, 0), new GeoPoint3(10, 10, 0), new GeoPoint3(20, 0, 0) },
                new[] { 0.0, 0, 0, 2, 2, 2 },
                null,
                1E-10,
                1E-9
            );
            qStart.Extend(true, new GeoPoint3(-5.0, -6.229166666667, 0));
            Assert.Equal(3, qStart.Degree);
            Assert.Equal(7, qStart.NumControlPoints);
            Assert.Equal(-0.5, qStart.StartParam, 9);
            Assert.True(qStart.ControlPoints[0].IsEqualTo(new GeoPoint3(-5.0, -6.229166666667, 0), Exact));

            // Straight degree 2 stays degree 2 and keeps old 3 CPs bit-for-bit.
            var qStraightPts = new[] { new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0), new GeoPoint3(20, 0, 0) };
            var qStraight = new DxfSpline(
                2,
                false,
                false,
                false,
                qStraightPts,
                new[] { 0.0, 0, 0, 1, 1, 1 },
                null,
                1E-10,
                1E-9
            );
            qStraight.Extend(false, new GeoPoint3(25, 0, 0));
            Assert.Equal(2, qStraight.Degree);
            Assert.Equal(5, qStraight.NumControlPoints);
            AssertBitForBit(qStraightPts, qStraight.ControlPoints, 0);
            AssertNumbers(new[] { 0.0, 0, 0, 1, 1, 1.25, 1.25, 1.25 }, qStraight.Knots);

            // Degree 1 stays degree 1.
            var d1Pts = new[] { new GeoPoint3(0, 0, 0), new GeoPoint3(20, 0, 0) };
            var d1 = new DxfSpline(1, false, false, false, d1Pts, new[] { 0.0, 0, 1, 1 }, null, 1E-10, 1E-9);
            d1.Extend(false, new GeoPoint3(25, 0, 0));
            Assert.Equal(1, d1.Degree);
            Assert.Equal(3, d1.NumControlPoints);
            AssertBitForBit(d1Pts, d1.ControlPoints, 0);
            AssertNumbers(new[] { 0.0, 0, 1, 1.25, 1.25 }, d1.Knots);

            // Degree 4 (two spans over [0..20]) stays degree 4 and keeps old 5 CPs bit-for-bit.
            var d4Pts = new[]
            {
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(5, 10, 0),
                new GeoPoint3(10, 15, 0),
                new GeoPoint3(15, 10, 0),
                new GeoPoint3(20, 0, 0),
            };
            var d4 = new DxfSpline(
                4,
                false,
                false,
                false,
                d4Pts,
                new[] { 0.0, 0, 0, 0, 0, 20, 20, 20, 20, 20 },
                null,
                1E-10,
                1E-9
            );
            d4.Extend(false, new GeoPoint3(25.0, -10.0556875, 0));
            Assert.Equal(4, d4.Degree);
            Assert.Equal(13, d4.NumControlPoints);
            AssertBitForBit(d4Pts, d4.ControlPoints, 0);
            Assert.Equal(20.15, d4.Knots[9], 9);
            Assert.Equal(25.0, d4.EndParam, 9);
            Assert.True(d4.ControlPoints[8].IsEqualTo(new GeoPoint3(20.15, -0.301125, 0), Exact));
            Assert.True(d4.ControlPoints[12].IsEqualTo(new GeoPoint3(25.0, -10.0556875, 0), Exact));
        }

        [Fact]
        public void RationalAnd3DNonPlanarSplines_MatchAutoCad2021()
        {
            // Rational degree 2 quarter circle -> degree 3, rational, exact weights and CPs.
            var arc = new DxfSpline(
                2,
                true,
                false,
                false,
                new[] { new GeoPoint3(10, 0, 0), new GeoPoint3(10, 10, 0), new GeoPoint3(0, 10, 0) },
                new[] { 0.0, 0, 0, 1, 1, 1 },
                new[] { 1.0, Math.Sqrt(0.5), 1.0 },
                1E-10,
                1E-9
            );
            arc.Extend(false, new GeoPoint3(-10.0, 0.357536207933, 0));
            Assert.Equal(3, arc.Degree);
            Assert.True(arc.IsRational);
            Assert.Equal(7, arc.NumControlPoints);
            Assert.Equal(1.989528006922, arc.EndParam, 9);
            Assert.True(arc.ControlPoints[6].IsEqualTo(new GeoPoint3(-10.0, 0.357536207933, 0), Exact));
            AssertNumbers(
                new[]
                {
                    1.0,
                    (1.0 + 2.0 * Math.Sqrt(0.5)) / 3.0,
                    (1.0 + 2.0 * Math.Sqrt(0.5)) / 3.0,
                    1.0,
                    1.0,
                    1.0,
                    1.0,
                },
                arc.Weights
            );

            // Rational degree 3 with end weights != 1 at end (weights kept bit-for-bit) and at start (weights normalized by 1/wStart).
            var rPts = new[]
            {
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(5, 10, 0),
                new GeoPoint3(15, 10, 0),
                new GeoPoint3(20, 0, 0),
            };
            var rWeights = new[] { 2.0, 3.0, 4.0, 0.5 };
            var rEnd = new DxfSpline(
                3,
                true,
                false,
                false,
                rPts,
                new[] { 0.0, 0, 0, 0, 1, 1, 1, 1 },
                rWeights,
                1E-10,
                1E-9
            );
            rEnd.Extend(false, new GeoPoint3(25.0, -10.258230050986, 0));
            Assert.Equal(7, rEnd.NumControlPoints);
            AssertBitForBit(rPts, rEnd.ControlPoints, 0);
            Assert.Equal(1.026782573450, rEnd.EndParam, 9);
            AssertNumbers(new[] { 2.0, 3.0, 4.0, 0.5, 0.5, 0.5, 0.5 }, rEnd.Weights);

            var rStart = new DxfSpline(
                3,
                true,
                false,
                false,
                rPts,
                new[] { 0.0, 0, 0, 0, 1, 1, 1, 1 },
                rWeights,
                1E-10,
                1E-9
            );
            rStart.Extend(true, new GeoPoint3(-5.0, -17.776715227214, 0));
            Assert.Equal(7, rStart.NumControlPoints);
            AssertBitForBit(rPts, rStart.ControlPoints, 3);
            Assert.Equal(-0.254625202336, rStart.StartParam, 9);
            AssertNumbers(new[] { 1.0, 1.0, 1.0, 1.0, 1.5, 2.0, 0.25 }, rStart.Weights);

            // 3D non-planar spline over [0..20] extended to x=25: 2 spans, transition at 20.183711730709, end at 26.727903910236.
            var pts3d = new[]
            {
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(5, 10, 5),
                new GeoPoint3(15, 10, 0),
                new GeoPoint3(20, 0, 0),
            };
            var s3d = new DxfSpline(
                3,
                false,
                false,
                false,
                pts3d,
                new[] { 0.0, 0, 0, 0, 20, 20, 20, 20 },
                null,
                1E-10,
                1E-9
            );
            s3d.Extend(false, new GeoPoint3(25.0, -10.183711730709, 0.045927932677));
            Assert.Equal(10, s3d.NumControlPoints);
            AssertBitForBit(pts3d, s3d.ControlPoints, 0);
            Assert.Equal(20.183711730709, s3d.Knots[7], 9);
            Assert.Equal(26.727903910236, s3d.EndParam, 9);
        }

        [Fact]
        public void TryExtensionPath_ProducesCurvedAndStraightSegmentsMatchingAutoCad2021()
        {
            // Natural fit spline (A = 0): straight ray only, hitting x=25 at (25, -7.5, 0).
            DxfSpline fit = FitSpline();
            Assert.True(
                fit.TryExtensionPath(
                    false,
                    1000.0,
                    out DxfSpline curvedFit,
                    out double curvedFitEnd,
                    out double fitTrans,
                    out DxfRay rayFit,
                    out double speedFit
                )
            );
            Assert.Null(curvedFit);
            Assert.Equal(0.0, curvedFitEnd);
            Assert.Equal(0.0, fitTrans);
            Assert.NotNull(rayFit);
            Assert.True(speedFit > 0.0);
            var wall25 = new DxfLine(new GeoPoint3(25, -50, 0), new GeoPoint3(25, 50, 0));
            GeoPoint3 fitHit = Assert.Single(rayFit.IntersectWith(wall25, DxfIntersect.OnBothOperands));
            Assert.True(fitHit.IsEqualTo(new GeoPoint3(25.0, -7.5, 0.0), Exact));

            // Cubic CV [0..10] (T = 0.670820393250): both curved transition span and straight ray; x=25 hits ray at (25, -11.3416407865).
            DxfSpline c10 = CubicCv(10.0);
            Assert.True(
                c10.TryExtensionPath(
                    false,
                    1000.0,
                    out DxfSpline curved10,
                    out double curved10End,
                    out double trans10,
                    out DxfRay ray10,
                    out double speed10
                )
            );
            Assert.NotNull(curved10);
            Assert.NotNull(ray10);
            Assert.Equal(trans10, curved10End, 12);
            Assert.Empty(curved10.IntersectWith(wall25, DxfIntersect.OnBothOperands));
            GeoPoint3 c10Hit = Assert.Single(ray10.IntersectWith(wall25, DxfIntersect.OnBothOperands));
            Assert.True(c10Hit.IsEqualTo(new GeoPoint3(25.0, -11.3416407865, 0.0), Exact));
            Assert.True(speed10 > 0.0);

            // Rational cubic with huge |A| (11784): clipped by reach=1000 so curved span stays well-conditioned and hits x=25 accurately.
            var rat = new DxfSpline(
                3,
                true,
                false,
                false,
                new[]
                {
                    new GeoPoint3(0, 0, 0),
                    new GeoPoint3(5, 10, 0),
                    new GeoPoint3(15, 10, 0),
                    new GeoPoint3(20, 0, 0),
                },
                new[] { 0.0, 0, 0, 0, 1, 1, 1, 1 },
                new[] { 2.0, 3.0, 4.0, 0.5 },
                1E-10,
                1E-9
            );
            Assert.True(
                rat.TryExtensionPath(
                    false,
                    1000.0,
                    out DxfSpline curvedRat,
                    out double curvedRatEnd,
                    out double transRat,
                    out DxfRay rayRat,
                    out _
                )
            );
            Assert.NotNull(curvedRat);
            Assert.True(curvedRatEnd < transRat);
            Assert.Null(rayRat);
            GeoPoint3 ratHit = Assert.Single(curvedRat.IntersectWith(wall25, DxfIntersect.OnBothOperands));
            Assert.True(ratHit.IsEqualTo(new GeoPoint3(25.0, -10.258230050986, 0.0), new Tolerance(1E-6, 1E-6)));

            // Closed spline returns false.
            DxfSpline closed = new DxfCircle(new GeoPoint3(0, 0, 0), new GeoVector3(0, 0, 1), 10).Spline;
            Assert.False(closed.TryExtensionPath(false, 1000.0, out _, out _, out _, out _, out _));

            // Multi-span degree-1 spline (3+ CPs, AutoCAD 2021 cases M / M2): refused at its end, extended at its start.
            var d1Two = new DxfSpline(
                1,
                false,
                false,
                false,
                new[] { new GeoPoint3(0, 0, 0), new GeoPoint3(20, 0, 0) },
                new[] { 0.0, 0, 1, 1 },
                null,
                1E-10,
                1E-9
            );
            Assert.True(d1Two.TryExtensionPath(false, 1000.0, out _, out _, out _, out DxfRay d1Ray, out _));
            Assert.NotNull(d1Ray);

            var d1Three = new DxfSpline(
                1,
                false,
                false,
                false,
                new[] { new GeoPoint3(0, 0, 0), new GeoPoint3(10, 10, 0), new GeoPoint3(20, 0, 0) },
                new[] { 0.0, 0, 1, 2, 2 },
                null,
                1E-10,
                1E-9
            );
            IReadOnlyList<GeoPoint3> d1ThreeOrig = d1Three.ControlPoints;
            Assert.False(d1Three.TryExtensionPath(false, 1000.0, out _, out _, out _, out _, out _));
            Assert.True(
                d1Three.TryExtensionPath(
                    true,
                    1000.0,
                    out DxfSpline d1StartCurved,
                    out _,
                    out _,
                    out DxfRay d1StartRay,
                    out _
                )
            );
            Assert.Null(d1StartCurved);
            Assert.NotNull(d1StartRay);

            d1Three.Extend(true, new GeoPoint3(-5, -5, 0));
            Assert.Equal(4, d1Three.NumControlPoints);
            AssertPoints(
                new[]
                {
                    new GeoPoint3(-5, -5, 0),
                    new GeoPoint3(0, 0, 0),
                    new GeoPoint3(10, 10, 0),
                    new GeoPoint3(20, 0, 0),
                },
                d1Three.ControlPoints
            );
            AssertBitForBit(d1ThreeOrig, d1Three.ControlPoints, 1);
            AssertNumbers(new[] { -0.5, -0.5, 0.0, 1.0, 2.0, 2.0 }, d1Three.Knots);
        }

        [Fact]
        public void CubicCvOnLargeKnotDomains_MatchesAutoCad2021CurvatureThreshold()
        {
            // AutoCAD 2021 (accoreconsole): cubic CV (0,0),(5,10),(15,10),(20,0) on [0, 1e4], [0, 1e5], [0, 1e6]
            // extended to x=40 gives 10, 10 (transition knot 100000.0000000067) and 7 CPs respectively.
            DxfSpline c1e4 = CubicCv(1E4);
            c1e4.Extend(false, new GeoPoint3(40.0, -40.000004472136, 0));
            Assert.Equal(10, c1e4.NumControlPoints);
            Assert.Equal(10000.0 + 6.708203932499369E-7, c1e4.Knots[7], 11);

            DxfSpline c1e5 = CubicCv(1E5);
            c1e5.Extend(false, new GeoPoint3(40.0, -40.000000044721, 0));
            Assert.Equal(10, c1e5.NumControlPoints);
            Assert.Equal(100000.0 + 6.708203932499369E-9, c1e5.Knots[7], 11);
            Assert.True(c1e5.EndPoint.IsEqualTo(new GeoPoint3(40.0, -40.0, 0), new Tolerance(1E-6, 1E-6)));

            DxfSpline c1e6 = CubicCv(1E6);
            c1e6.Extend(false, new GeoPoint3(40.0, -40.0, 0));
            Assert.Equal(7, c1e6.NumControlPoints);
            Assert.True(c1e6.EndPoint.IsEqualTo(new GeoPoint3(40.0, -40.0, 0), Exact));
        }

        [Fact]
        public void FitSplineParsedFromDxfWithFlags1064_WritesExactFlags1288AfterExtend()
        {
            // Build an AC1027 DXF containing a planar fit spline with exact group 70 = 1064 as AutoCAD 2021 writes it,
            // parse it, extend it, and assert the written group 70 is exactly 1288 (planar + method-by-knots + fit).
            DxfSpline seed = FitSpline();
            var dbSeed = new DxfDatabase("AC1027");
            dbSeed.ModelSpace.AppendEntity(seed);
            string dxf1064 = dbSeed
                .ToText()
                .Replace("\n 70\n1056\n", "\n 70\n1064\n")
                .Replace("\n  70\n1056\n", "\n  70\n1064\n");
            Assert.Contains("\n1064\n", dxf1064);

            DxfDatabase parsed = DxfDatabase.Parse(dxf1064);
            DxfSpline spline = Assert.IsType<DxfSpline>(Assert.Single(parsed.ModelSpace));
            Assert.Equal(1064, Flags70(spline));

            spline.Extend(false, new GeoPoint3(25, -7.5, 0));

            Assert.Equal(1288, Flags70(spline));
            Assert.Equal(8, spline.NumControlPoints);
            Assert.Equal(0, RawGroupCount(spline, 11));
            Assert.Equal(0, RawGroupCount(spline, 44));

            // Round-trip through DXF text keeps exact 70 = 1288.
            DxfDatabase roundTripped = DxfDatabase.Parse(parsed.ToText());
            DxfSpline afterRoundTrip = Assert.IsType<DxfSpline>(Assert.Single(roundTripped.ModelSpace));
            Assert.Equal(1288, Flags70(afterRoundTrip));
        }

        [Fact]
        public void ClosedSplineAndInvalidTargets_AreRefused()
        {
            DxfSpline closed = new DxfCircle(new GeoPoint3(0, 0, 0), new GeoVector3(0, 0, 1), 10).Spline;
            Assert.Throws<InvalidOperationException>(() => closed.Extend(7.0));
            Assert.Throws<InvalidOperationException>(() => closed.Extend(false, new GeoPoint3(15, 0, 0)));

            DxfSpline open = CubicCv(1.0);
            Assert.Throws<ArgumentOutOfRangeException>(() => open.Extend(0.5));
            Assert.Throws<ArgumentException>(() => open.Extend(false, new GeoPoint3(25, 0, 0)));
            Assert.Throws<ArgumentException>(() => open.Extend(false, new GeoPoint3(20, 0, 0)));
        }
    }
}
