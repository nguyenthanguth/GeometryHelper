using System.Collections.Generic;
using System.Linq;
using GeometryHelper;
using GeometryHelper.Core;
using GeometryHelper.Enums;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Solid
{
    /// <summary>
    /// Gluing cells back into a body drops a face with the face lying against it only when they are one another turned over,
    /// holes and all.
    /// </summary>
    public class GluingHoledFacesTests
    {
        private static readonly Tolerance Tol = Tolerance.Default;

        private static GeoPolygon3 Square(double low, double high, double z) =>
            new GeoPolygon3(
                new GeoPoint3(low, low, z),
                new GeoPoint3(high, low, z),
                new GeoPoint3(high, high, z),
                new GeoPoint3(low, high, z)
            );

        [Fact]
        public void ASquareWithASlotAndASquareWithoutOneLyingAgainstIt_AreNotDroppedAsOneAnother()
        {
            // The top of a block with a slot cut in it, and the bottom of a block set on it.
            GeoPolygon3 slot = new GeoPolygon3(
                new GeoPoint3(4, 1, 10),
                new GeoPoint3(6, 1, 10),
                new GeoPoint3(6, 9, 10),
                new GeoPoint3(4, 9, 10)
            );
            var top = new GeoFace3(Square(0, 10, 10), new[] { slot });
            var bottom = new GeoFace3(Square(0, 10, 10).Flip());

            List<GeoFace3> kept = Boolean3.DropMatchedPairs(new List<GeoFace3> { top, bottom }, Tol);

            Assert.Equal(2, kept.Count);
        }

        [Fact]
        public void TwoSquaresWithTheSameSlotLyingBackToBack_AreDropped()
        {
            GeoPolygon3 slot = new GeoPolygon3(
                new GeoPoint3(4, 1, 10),
                new GeoPoint3(6, 1, 10),
                new GeoPoint3(6, 9, 10),
                new GeoPoint3(4, 9, 10)
            );
            var top = new GeoFace3(Square(0, 10, 10), new[] { slot });

            List<GeoFace3> kept = Boolean3.DropMatchedPairs(new List<GeoFace3> { top, top.Flip() }, Tol);

            Assert.Empty(kept);
        }

        [Fact]
        public void TwoSquaresWithADifferentSlotLyingBackToBack_AreNotDropped()
        {
            GeoPolygon3 slot = new GeoPolygon3(
                new GeoPoint3(4, 1, 10),
                new GeoPoint3(6, 1, 10),
                new GeoPoint3(6, 9, 10),
                new GeoPoint3(4, 9, 10)
            );
            GeoPolygon3 shorter = new GeoPolygon3(
                new GeoPoint3(4, 1, 10),
                new GeoPoint3(6, 1, 10),
                new GeoPoint3(6, 5, 10),
                new GeoPoint3(4, 5, 10)
            );
            var top = new GeoFace3(Square(0, 10, 10), new[] { slot });
            var other = new GeoFace3(Square(0, 10, 10).Flip(), new[] { shorter.Flip() });

            List<GeoFace3> kept = Boolean3.DropMatchedPairs(new List<GeoFace3> { top, other }, Tol);

            Assert.Equal(2, kept.Count);
        }

        [Fact]
        public void ABlockSetOnABlockWithASlotInItsTop_KeepsTheCeilingOfTheSlot()
        {
            GeoSolid3 lower = new GeoAabb3(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 10, 10)).ToObb().ToSolid();
            GeoSolid3 slot = new GeoAabb3(new GeoPoint3(4, 1, 6), new GeoPoint3(6, 9, 11)).ToObb().ToSolid();
            Assert.True(Boolean3.TrySubtract(lower, slot, out GeoSolid3 grooved));
            GeoSolid3 upper = new GeoAabb3(new GeoPoint3(0, 0, 10), new GeoPoint3(10, 10, 20)).ToObb().ToSolid();

            Assert.True(Boolean3.TryUnion(grooved, upper, out GeoSolid3 joined));

            // 1000 of the block, 2 by 8 by 4 of the slot taken out of it, 1000 of the block on top: the slot is a cavity.
            Assert.Equal(1000.0 + 1000.0 - 64.0, joined.GetVolume(), 6);
            Assert.Equal(PointLocation.OutSide, joined.Locate(new GeoPoint3(5, 5, 8), Tol));
            Assert.Equal(PointLocation.Inside, joined.Locate(new GeoPoint3(5, 5, 3), Tol));
        }
    }
}
