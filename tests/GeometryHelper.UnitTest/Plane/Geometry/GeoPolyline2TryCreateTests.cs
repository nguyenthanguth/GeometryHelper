using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Plane
{
    /// <summary>
    /// <see cref="GeoPolyline2.TryCreate"/> answers false, and no polyline, where the constructors throw for want of two
    /// distinct vertices, and is the constructor's polyline everywhere else.
    /// </summary>
    public class GeoPolyline2TryCreateTests
    {
        [Fact]
        public void NoVertices_IsFalseAndNull()
        {
            Assert.False(GeoPolyline2.TryCreate(null, out GeoPolyline2 fromNull));
            Assert.Null(fromNull);

            Assert.False(GeoPolyline2.TryCreate(new List<GeoPoint2>(), out GeoPolyline2 fromEmpty));
            Assert.Null(fromEmpty);
        }

        [Fact]
        public void OneVertex_IsFalseAndNull()
        {
            Assert.False(GeoPolyline2.TryCreate(new[] { new GeoPoint2(5, 5) }, out GeoPolyline2 polyline));
            Assert.Null(polyline);
        }

        [Fact]
        public void VerticesAllOnOnePoint_AreFalseAndNull()
        {
            // The same point three times, then a point 0.0005 from it: all inside the 0.001 point tolerance.
            var onePoint = new[]
            {
                new GeoPoint2(100, 200),
                new GeoPoint2(100, 200),
                new GeoPoint2(100.0005, 200),
                new GeoPoint2(100, 200.0005),
            };

            Assert.False(GeoPolyline2.TryCreate(onePoint, out GeoPolyline2 polyline));
            Assert.Null(polyline);
            Assert.Throws<System.ArgumentException>(() => new GeoPolyline2(onePoint));
        }

        [Fact]
        public void TwoDistinctVertices_GiveTheConstructorsPolyline()
        {
            var vertices = new[] { new GeoPoint2(0, 0), new GeoPoint2(30, 40) };

            Assert.True(GeoPolyline2.TryCreate(vertices, out GeoPolyline2 polyline));

            Assert.Equal(new GeoPolyline2(vertices), polyline);
            Assert.Equal(2, polyline.VertexCount);
            Assert.Equal(50.0, polyline.Length, 9);
        }

        [Fact]
        public void ARepeatedVertex_IsDroppedAsTheConstructorDropsIt()
        {
            // 0.0004 is within the point tolerance of (0, 0): the chain is the two legs of an L, three vertices.
            var vertices = new[]
            {
                new GeoPoint2(0, 0),
                new GeoPoint2(0.0004, 0),
                new GeoPoint2(10, 0),
                new GeoPoint2(10, 10),
            };

            Assert.True(GeoPolyline2.TryCreate(vertices, out GeoPolyline2 polyline));

            GeoPolyline2 constructed = new GeoPolyline2(vertices);
            Assert.Equal(3, polyline.VertexCount);
            Assert.Equal(constructed.Vertices.ToArray(), polyline.Vertices.ToArray());
            Assert.Equal(constructed, polyline);
        }

        [Fact]
        public void EachVertex_IsComparedWithTheLastOneKept_SoACreepingChainKeepsItsThirdVertex()
        {
            // Each step is 0.0008, within the 0.001 point tolerance of the one before it, but the third vertex is 0.0016
            // from the one kept (the first), so it stays.
            var creeping = new[]
            {
                new GeoPoint2(100, 200),
                new GeoPoint2(100.0008, 200),
                new GeoPoint2(100.0016, 200),
            };

            Assert.True(GeoPolyline2.TryCreate(creeping, out GeoPolyline2 polyline));

            Assert.Equal(2, polyline.VertexCount);
            Assert.Equal(new GeoPoint2(100, 200), polyline.Vertices.First());
            Assert.Equal(new GeoPoint2(100.0016, 200), polyline.Vertices.Last());
            Assert.Equal(new GeoPolyline2(creeping), polyline);
        }

        [Fact]
        public void ALazySequence_IsReadOnce()
        {
            int reads = 0;
            IEnumerable<GeoPoint2> Walk()
            {
                reads++;
                yield return new GeoPoint2(0, 0);
                yield return new GeoPoint2(10, 0);
            }

            Assert.True(GeoPolyline2.TryCreate(Walk(), out GeoPolyline2 polyline));

            Assert.Equal(1, reads);
            Assert.Equal(10.0, polyline.Length, 9);
        }
    }
}
