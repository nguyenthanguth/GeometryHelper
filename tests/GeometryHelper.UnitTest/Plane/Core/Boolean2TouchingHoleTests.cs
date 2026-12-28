using System.Collections.Generic;
using System.Linq;
using GeometryHelper;
using GeometryHelper.Core;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Plane
{
    /// <summary>
    /// A hole that touches its outline at the middle of a side, to within rounding, comes back as a hole and not folded into
    /// the boundary. No area changes for it: a corner that stands further off a side, though within the point tolerance,
    /// leaves the loop as it is.
    /// </summary>
    public class Boolean2TouchingHoleTests
    {
        private static readonly Tolerance Fine = new Tolerance(1E-3, 1E-3, Tolerance.DefaultEqualAngleRad, 1E-3);

        private static GeoPolygon2 Polygon(params double[] xy)
        {
            var points = new GeoPoint2[xy.Length / 2];
            for (int i = 0; i < points.Length; i++)
            {
                points[i] = new GeoPoint2(xy[2 * i], xy[2 * i + 1]);
            }
            return new GeoPolygon2(points, points.Length);
        }

        private static GeoPolygon2 Turned(int quarters, GeoPolygon2 polygon)
        {
            GeoPoint2[] points = polygon.Vertices.ToArray();
            for (int i = 0; i < points.Length; i++)
            {
                for (int q = 0; q < quarters; q++)
                {
                    points[i] = new GeoPoint2(-points[i].Y, points[i].X);
                }
            }
            return new GeoPolygon2(points, points.Length);
        }

        private static void AreSimple(GeoFace2[] faces)
        {
            Assert.All(faces, f => Assert.True(f.Boundary.IsSimple(Fine), "the boundary runs through itself"));
            Assert.All(faces.SelectMany(f => f.Holes), h =>
                Assert.True(h.IsSimple(Fine), "a hole runs through itself")
            );
        }

        // A plate 100 by 100 and a cut-out of four corners, one of them on the bottom side or a hair off it.
        private static GeoPolygon2 Plate => Polygon(0, 0, 100, 0, 100, 100, 0, 100);

        private static GeoPolygon2 CutOut(double off) => Polygon(50, off, 70, 30, 50, 60, 30, 30);

        public static IEnumerable<object[]> Offs()
        {
            foreach (double off in new[] { 0.0, 1E-8, 0.00016, 0.0008, -1E-8 })
                for (int quarters = 0; quarters < 4; quarters++)
                    yield return new object[] { off, quarters };
        }

        [Theory]
        [MemberData(nameof(Offs))]
        public void ACutOutTouchingTheMiddleOfASide_IsAHoleOfThePlate(double off, int quarters)
        {
            GeoFace2 face = Assert.Single(
                Boolean2.Subtract(Turned(quarters, Plate), Turned(quarters, CutOut(off)), Fine)
            );

            GeoPolygon2 hole = Assert.Single(face.Holes);
            AreSimple(new[] { face });
            Assert.InRange(hole.Area, 1199.9, 1200.1);
            Assert.InRange(face.Area, 8799.9, 8800.1);
            Assert.False(face.Contains(Turned(quarters, Polygon(50, 30, 51, 30, 51, 31)).Vertices[0]));
        }

        // The corner 0.00016 past the side: the opening it leaves is 0.0002 wide, and closing it would bend a side.
        [Fact]
        public void ACutOutAHairPastTheSide_KeepsTheAreaToTheDigit()
        {
            GeoFace2 face = Assert.Single(Boolean2.Subtract(Plate, CutOut(-0.00016), Fine));

            Assert.Empty(face.Holes);
            Assert.Equal(8799.9968, face.Area, 6);
        }

        // What the guide tells a caller whose corner stands off a side within the tolerance: move it onto the side first.
        [Theory]
        [InlineData(-0.00016)]
        [InlineData(-0.0008)]
        public void ACornerAHairOffASide_MovedOntoItFirst_IsAHoleOfThePlate(double off)
        {
            GeoPoint2[] corners = CutOut(off).Vertices.ToArray();
            corners[0] = Projection2.ProjectToPolygon(Plate, corners[0]);

            GeoFace2 face = Assert.Single(Boolean2.Subtract(Plate, new GeoPolygon2(corners, corners.Length), Fine));

            AreSimple(new[] { face });
            Assert.Equal(1200, Assert.Single(face.Holes).Area, 6);
            Assert.Equal(8800, face.Area, 6);
        }

        [Theory]
        [InlineData(0.00016)]
        [InlineData(-1E-8)]
        public void AHoleDrawnTouchingTheOutline_StaysAHoleThroughAUnion(double off)
        {
            var plate = new GeoFace2(Plate, new[] { CutOut(off) });
            var apart = new GeoFace2(Polygon(200, 0, 210, 0, 210, 10, 200, 10));

            GeoFace2[] union = Boolean2.Union(plate, apart, Fine);

            Assert.Equal(2, union.Length);
            AreSimple(union);
            Assert.Single(union[0].Holes);
            Assert.InRange(union[0].Area, 8799.9, 8800.1);
        }

        [Fact]
        public void TwoCutOutsTouchingBothSidesAndEachOther_AreTwoHoles()
        {
            GeoFace2 face = Assert.Single(
                Boolean2.Subtract(
                    Plate,
                    new[]
                    {
                        Polygon(25, 0.00000001, 40, 20, 50.00000001, 30, 25, 50, 10, 20),
                        Polygon(50, 30, 90, 20, 99.99999999, 60, 70, 99.99999999, 60, 60),
                    },
                    Fine
                )
            );

            Assert.Equal(2, face.Holes.Count);
            AreSimple(new[] { face });
        }

        [Fact]
        public void ACutOutInsideTheCornerAHairAway_IsAHole()
        {
            GeoFace2 face = Assert.Single(
                Boolean2.Subtract(Plate, Polygon(0.0004, 0.0004, 70, 30, 50, 60, 30, 70), Fine)
            );

            Assert.Single(face.Holes);
            AreSimple(new[] { face });
        }

        // Fifty teeth of cut-outs along one long side, each a hair off it: the outline with them folded in has hundreds of
        // corners, tried side against corner along the axis that leaves the fewest.
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        public void ManyCutOutsAlongALongSide_AreAllHoles(int quarters)
        {
            GeoPolygon2 strip = Turned(quarters, Polygon(0, 0, 5000, 0, 5000, 100, 0, 100));
            var cuts = new List<GeoPolygon2>();

            for (int i = 0; i < 50; i++)
            {
                double x = 100 * i + 50;
                cuts.Add(Turned(quarters, Polygon(x, 0.0003, x + 20, 30, x, 60, x - 20, 30)));
            }

            GeoFace2 face = Assert.Single(Boolean2.Subtract(strip, cuts, Fine));

            Assert.Equal(50, face.Holes.Count);
            AreSimple(new[] { face });
            Assert.InRange(face.Area, 5000 * 100 - 50 * 1200 - 1, 5000 * 100 - 50 * 1200 + 1);
        }

        [Fact]
        public void APolygonDrawnThroughItsOwnSide_IsMadeValidWithAHole()
        {
            // The plate and its cut-out drawn as one outline: along the bottom to past the corner that touches it, and round
            // the cut-out from there.
            GeoPolygon2 drawn = Polygon(
                0,
                0,
                100,
                0,
                100,
                100,
                0,
                100,
                0,
                0.0001,
                50,
                0.00016,
                30,
                30,
                50,
                60,
                70,
                30,
                50,
                0.00016,
                0,
                0
            );

            GeoFace2 face = Assert.Single(Boolean2.MakeValid(drawn, Fine));

            Assert.Single(face.Holes);
            AreSimple(new[] { face });
        }

        // A plate with a spike a kilometre out and sixty small teeth: nearly every corner then lies in the first of the slots
        // the corners are filed under along either axis, and they are sorted instead.
        [Fact]
        public void ACutOutTouchingAPlateWithAFarSpikeAndSmallTeeth_IsAHole()
        {
            var xy = new List<double> { 0, 0, 100, 0, 100, 100, 1000000, 1000000, 90, 100 };

            for (int i = 29; i >= 0; i--)
            {
                xy.AddRange(new double[] { 3 * i + 2, 100, 3 * i + 1, 101 });
            }

            xy.AddRange(new double[] { 0, 100 });

            GeoFace2 face = Assert.Single(Boolean2.Subtract(Polygon(xy.ToArray()), CutOut(-1E-8), Fine));

            Assert.Single(face.Holes);
            AreSimple(new[] { face });
        }

        // A notch of the right side ends in a side of its own; the square closing it stands a little inside it, its corners
        // on the sides of the notch.
        private static GeoFace2 ClosedNotch(double near)
        {
            GeoPolygon2 notched = Polygon(0, 0, 30000, 0, 15000, 12000, 15000, 18000, 30000, 30000, 0, 30000);
            GeoPolygon2 closing = Polygon(
                30000 - near,
                -near,
                60000,
                -near,
                60000,
                30000 - near,
                30000 - near,
                30000 - near
            );

            return Assert.Single(Boolean2.Union(notched, closing, Fine));
        }

        // The union came back as one loop going round the outline and the hole.
        [Theory]
        [InlineData(3E-8)]
        [InlineData(2E-8)]
        public void ANotchWithABluntTipClosedByASquare_IsAHole(double near)
        {
            GeoFace2 face = ClosedNotch(near);

            Assert.Single(face.Holes);
            AreSimple(new[] { face });
        }

        // A thousandth inside, the square's corner is 0.0003 off the side of the notch: split there, the side of 19 000 would
        // be bent and the area of 1 530 000 000 would move by about 19.
        [Fact]
        public void ANotchClosedAThousandthInside_KeepsItsArea()
        {
            Assert.Equal(1530000015.0, ClosedNotch(0.001).Area, 2);
        }

        [Fact]
        public void APartJoinedToASliver_StaysWhenTheSliverGoes()
        {
            // A square of 100 with a tab of 0.3 by 0.3, less a square drawn a ten-thousandth inside it that runs out past the
            // left side: what is left is one loop, the tab and a strip a ten-thousandth wide, 0.1 of area round 200 of length,
            // and the whole loop was left out as narrower than the tolerance.
            GeoPolygon2 tabbed = Polygon(0, 0, 100, 0, 100, 40, 100.3, 40, 100.3, 40.3, 100, 40.3, 100, 100, 0, 100);
            GeoPolygon2 inside = Polygon(-1, 0.0001, 99.9999, 0.0001, 99.9999, 99.9999, -1, 99.9999);

            GeoFace2 tab = Assert.Single(Boolean2.Subtract(tabbed, inside, Fine));

            AreSimple(new[] { tab });
            Assert.InRange(tab.Area, 0.089, 0.091);
        }

        [Fact]
        public void AStripALittleWiderThanTheTolerance_StaysLeftOutWithTheSliverItIsPartOf()
        {
            // A square of 10 000 less a square that runs out past its left side, 0.0008 inside it below and on the right and
            // 0.0012 inside it above: one loop, 0.00093 wide on average. Cut at the inner corner, the upper strip alone is
            // wider than the tolerance, by so little that it is still a seam and no part.
            GeoPolygon2 plate = Polygon(0, 0, 10000, 0, 10000, 10000, 0, 10000);
            GeoPolygon2 inside = Polygon(-1, 0.0008, 9999.9992, 0.0008, 9999.9992, 9999.9988, -1, 9999.9988);

            Assert.Empty(Boolean2.Subtract(plate, inside, Fine));
        }

        [Fact]
        public void ASliverRingOpenByAHair_IsNotClosedIntoAFace()
        {
            // A ring 0.0008 wide round a square of 100, slit 0.0005 wide on its right side, drawn as one outline: closing
            // the slit gave a face of the 9 999 square units inside the ring, where there is nothing.
            GeoPolygon2 ring = Polygon(
                100,
                50.0005,
                100,
                100,
                0,
                100,
                0,
                0,
                100,
                0,
                100,
                50,
                99.9992,
                50,
                99.9992,
                0.0008,
                0.0008,
                0.0008,
                0.0008,
                99.9992,
                99.9992,
                99.9992,
                99.9992,
                50.0005
            );

            Assert.Empty(Boolean2.MakeValid(ring, Fine));
        }

        [Fact]
        public void TwoCutOutsAHairPastTheEdgesOfTwoPlates_LeaveTheCornerBetweenThem()
        {
            // Two plates of 1 by 1, a fifth of a thousandth apart, each with a cut-out poking a ten-thousandth past its edge:
            // the corner of the second's cut-out above the first's is part of the difference, and was left out with the sliver
            // that joined it to the rest.
            var first = new GeoFace2(
                Polygon(-0.1884067, 0.9801769, -0.1884067, 1.9801769, -1.1884067, 1.9801769, -1.1884067, 0.9801769),
                new[]
                {
                    Polygon(
                        -1.1068939,
                        1.9802869,
                        -1.1885167,
                        1.8474495,
                        -1.1145531,
                        1.7736529,
                        -0.9759912,
                        1.8149196,
                        -1.003622,
                        1.9305951
                    ),
                }
            );
            var second = new GeoFace2(
                Polygon(-0.1885067, 0.9800269, -1.1885067, 0.9800269, -1.1885067, 1.9800269, -0.1885067, 1.9800269),
                new[]
                {
                    Polygon(
                        -1.1886167,
                        1.8985141,
                        -1.0557793,
                        1.9801369,
                        -0.9819827,
                        1.9061733,
                        -1.0232494,
                        1.7676114,
                        -1.1389249,
                        1.7952422
                    ),
                }
            );

            GeoFace2[] left = Boolean2.Subtract(first, second, Fine);

            AreSimple(left);
            Assert.Contains(left, f => f.Contains(new GeoPoint2(-1.0519414, 1.9623335)));
        }

        [Fact]
        public void AnOffsetWhoseHoleComesToTouchTheOutline_KeepsItAHole()
        {
            // The cut-out's corner stands 5.00016 above the bottom side; shrinking the plate by 5 leaves it touching the new
            // one, on the outer side of the hole it grows into by nothing but the hair.
            var plate = new GeoFace2(Polygon(-5, -5, 105, -5, 105, 105, -5, 105), new[] { CutOut(0.00016) });

            GeoFace2[] shrunk = Offset2.Offset(plate, -2.5, Enums.OffsetJoin.Miter, Fine);

            AreSimple(shrunk);
        }
    }
}
