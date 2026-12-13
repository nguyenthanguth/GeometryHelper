using GeometryHelper.Core;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Solid
{
    /// <summary>
    /// <see cref="Splition3.TrySplitBy(GeoPolygon3, GeoPolyline3, out GeoPolygon3[], Tolerance)"/> of a concave polygon refuses a
    /// chain whose segment runs out of the region across a notch and in again, as it refuses one whose vertex lies outside.
    /// </summary>
    public class PolygonSplitByCrossingChainTests
    {
        private static readonly Tolerance Tol = Tolerance.Default;

        /// <summary>A plate 17 by 10 with a slot 2 wide cut into its top edge, from y = 3 up: the U, of 156 square units.</summary>
        private static GeoPolygon3 Plate() =>
            new GeoPolygon3(
                new[]
                {
                    new GeoPoint3(0, 0, 0),
                    new GeoPoint3(17, 0, 0),
                    new GeoPoint3(17, 10, 0),
                    new GeoPoint3(11, 10, 0),
                    new GeoPoint3(11, 3, 0),
                    new GeoPoint3(9, 3, 0),
                    new GeoPoint3(9, 10, 0),
                    new GeoPoint3(0, 10, 0),
                }
            );

        [Fact]
        public void ASingleSegmentAcrossTheSlot_LeavesTheRegionAndComesBack_AndIsRefused()
        {
            GeoPolygon3 plate = Plate();
            var chain = new GeoPolyline3(new GeoPoint3(0, 5, 0), new GeoPoint3(17, 5, 0));

            bool split = Splition3.TrySplitBy(plate, chain, out GeoPolygon3[] pieces, Tol);

            Assert.False(split);
            Assert.Same(plate, Assert.Single(pieces));
        }

        [Fact]
        public void ASegmentAcrossTheSlotInSeveralEdges_IsRefusedToo()
        {
            var chain = new GeoPolyline3(new GeoPoint3(0, 5, 0), new GeoPoint3(5, 5, 0), new GeoPoint3(17, 5, 0));

            Assert.False(Splition3.TrySplitBy(Plate(), chain, out _, Tol));
        }

        [Fact]
        public void ASegmentBelowTheSlot_DividesThePlateIntoTwoPiecesOfTheWholeArea()
        {
            GeoPolygon3 plate = Plate();
            var chain = new GeoPolyline3(new GeoPoint3(0, 2, 0), new GeoPoint3(17, 2, 0));

            bool split = Splition3.TrySplitBy(plate, chain, out GeoPolygon3[] pieces, Tol);

            Assert.True(split);
            Assert.Equal(2, pieces.Length);
            Assert.Equal(plate.Area, pieces[0].Area + pieces[1].Area, 9);
            Assert.Equal(34.0, System.Math.Min(pieces[0].Area, pieces[1].Area), 9);
        }
    }
}
