using System.Linq;
using GeometryHelper.Core;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Solid
{
    /// <summary>
    /// <see cref="Merge3.Join(System.Collections.Generic.IEnumerable{GeoLine3}, Tolerance)"/> at a tolerance finer than the global
    /// one builds its chains at that tolerance: a segment half a thousandth long is a segment at a millionth, not none.
    /// </summary>
    public class MergeJoinFineToleranceTests
    {
        private static readonly Tolerance Fine = new Tolerance(1E-6, 1E-9, 1E-6, 1E-6);

        [Fact]
        public void ASegmentHalfAThousandthLong_JoinedAtAMillionth_IsOneChainOfThatLength()
        {
            GeoLine3[] lines = { new GeoLine3(GeoPoint3.Origin, new GeoPoint3(5E-4, 0, 0)) };

            GeoPolyline3 chain = Assert.Single(Merge3.Join(lines, Fine));

            Assert.Equal(2, chain.VertexCount);
            Assert.Equal(5E-4, chain.Length, 12);
        }

        [Fact]
        public void TwoSegmentsEachHalfAThousandthLong_JoinedAtAMillionth_AreOneChainOfThreeVertices()
        {
            GeoLine3[] lines =
            {
                new GeoLine3(new GeoPoint3(5E-4, 0, 0), new GeoPoint3(1E-3, 0, 0)),
                new GeoLine3(GeoPoint3.Origin, new GeoPoint3(5E-4, 0, 0)),
            };

            GeoPolyline3 chain = Assert.Single(Merge3.Join(lines, Fine));

            Assert.Equal(3, chain.VertexCount);
            Assert.Equal(1E-3, chain.Length, 12);
        }

        [Fact]
        public void ChainsOfAMillimetreAndMore_JoinedAtTheDefaultTolerance_AreJoinedAsBefore()
        {
            GeoLine3[] lines =
            {
                new GeoLine3(new GeoPoint3(10, 0, 0), new GeoPoint3(10, 10, 0)),
                new GeoLine3(GeoPoint3.Origin, new GeoPoint3(10, 0, 0)),
            };

            GeoPolyline3 chain = Assert.Single(Merge3.Join(lines, Tolerance.Default));

            Assert.Equal(3, chain.VertexCount);
            Assert.Equal(20.0, chain.Length, 9);
        }
    }
}
