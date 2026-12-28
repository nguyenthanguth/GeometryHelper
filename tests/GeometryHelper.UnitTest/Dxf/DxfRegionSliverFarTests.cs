using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Booleans whose answer was refused: a sliver far from the origin, whose own area does not say which way it faces, and a
    /// shrunk copy of a spline of degree one that shares a corner and two of its sides' directions with it.
    /// </summary>
    public class DxfRegionSliverFarTests
    {
        private static readonly Tolerance Tol = Tolerance.Default;

        private static DxfEllipse Half(double x, double y, double majorX, double majorY, double ratio) =>
            new DxfEllipse(
                new GeoPoint3(x, y, 5000),
                new GeoVector3(0, 0, -1),
                new GeoVector3(majorX, majorY, 0),
                ratio,
                0.0,
                Math.PI
            );

        // Four half ellipses and an arc of radius 69.19, at (10 000, -7 000, 5 000), moved by (x, y).
        private static DxfRegionShape Flower(double x, double y) =>
            DxfRegionShape.Create(
                new DxfCurve[]
                {
                    Half(
                        9973.7876754019926 + x,
                        -6961.0576405606953 + y,
                        -13.247167917281036,
                        1.5701168193465378,
                        0.33178434215103481
                    ),
                    Half(
                        9987.8312802677283 + x,
                        -6975.79459412244 + y,
                        -0.79643694845520763,
                        13.166836742398338,
                        0.20202602245939247
                    ),
                    Half(
                        9977.376229237896 + x,
                        -6994.8187689100214 + y,
                        11.251487978288003,
                        5.8573380451834867,
                        0.3709301398931677
                    ),
                    Half(
                        9959.2636473198982 + x,
                        -6991.0533016630743 + y,
                        6.8610939397097219,
                        -9.6228052921310834,
                        0.380520211151112
                    ),
                    new DxfArc(
                        new GeoPoint3(10020.411060465382 + x, -6994.1721582086884 + y, 5000),
                        GeoVector3.ZAxis,
                        69.191812971941147,
                        2.6165125160724485,
                        2.956385805635672
                    ),
                },
                null,
                Tol
            );

        [Fact]
        public void ASliverOfADifference_LiesInThePlaneOfTheRegionsItCameFrom()
        {
            DxfRegionShape left = DxfRegionShape.Subtract(new[] { Flower(0, 0) }, new[] { Flower(-7, 3.01) }, Tol);

            Assert.Equal(2, left.Loops.Count);
            Assert.Equal(348.6223113, left.Area, 5);
            Assert.Equal(1.0, left.Normal.Z, 9);
        }

        private static DxfRegionShape Ring(params double[] xy)
        {
            var knots = new[]
            {
                0.0,
                0.0,
                3.1397575508988265,
                3.5970347955809139,
                3.9923324679454475,
                6.0579253670097915,
                8.72632215042893,
                9.86169986867425,
                12.821127928104776,
                16.031604981902802,
                16.031604981902802,
            };
            var points = Enumerable.Range(0, xy.Length / 2).Select(i => new GeoPoint3(xy[2 * i], xy[2 * i + 1], 0));
            var spline = new DxfSpline(1, false, true, false, points.ToList(), knots, null, 1E-10, 1E-9);
            return DxfRegionShape.Create(new DxfCurve[] { spline }, null, Tol);
        }

        [Fact]
        public void AShrunkCopyOfASplineOfDegreeOne_IsUnitedAndIntersected()
        {
            DxfRegionShape a = Ring(
                2601.3123635781171,
                282.68128095261937,
                2606.4423588541285,
                294.48423914104069,
                2614.4282812248025,
                302.1054848528442,
                2607.4411000771684,
                307.7836967827165,
                2600.7962681119429,
                313.05579093264186,
                2589.7670689315892,
                311.54069156556562,
                2588.5126772436233,
                298.43926276721714,
                2593.4950107766567,
                291.54216680156,
                2601.3123635781171,
                282.68128095261937
            );
            DxfRegionShape b = Ring(
                2601.3123635781171,
                282.68128095261937,
                2603.54568721417,
                287.81965322769872,
                2607.022327683901,
                291.13753312203875,
                2603.9804853493933,
                293.60952076163773,
                2601.0876834096075,
                295.90470659379287,
                2596.2861641311397,
                295.2451139342669,
                2595.7400695530991,
                289.54145749266388,
                2597.9091092194813,
                286.53883339430342,
                2601.3123635781171,
                282.68128095261937
            );

            DxfRegionShape union = DxfRegionShape.Unite(new[] { a, b }, Tol);
            DxfRegionShape common = DxfRegionShape.Intersect(new[] { a, b }, Tol);

            Assert.Equal(a.Area + b.Area, union.Area + common.Area, 1E-3 * common.Perimeter);
            Assert.Equal(79.452426708197891, common.Area, 3);
        }

        [Fact]
        public void APieceOfASplineEndingAHairBeforeItsLastKnot_EndsThereAndNotOnTheKnot()
        {
            // The last span runs 1 000 in a ten thousandth of the parameter, so 5E-9 of the parameter, less than a billionth of
            // the whole, is 0.05 along the curve.
            var spline = new AcisSpline(
                1,
                new List<double> { 0.0, 0.0, 10.0, 10.0001, 10.0001 },
                new List<GeoPoint3> { new GeoPoint3(0, 0, 0), new GeoPoint3(1000, 0, 0), new GeoPoint3(2000, 0, 0) },
                null
            );

            AcisSpline piece = spline.Piece(5.0, spline.End - 5E-9);

            Assert.Equal(1999.95, piece.At(piece.End).X, 3);
        }
    }
}
