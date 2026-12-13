using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Solid
{
    /// <summary>An empty box has no place, so moving it leaves it empty: the union with a box 100 away does not start at its corner.</summary>
    public class AnEmptyBoxMovedTests
    {
        [Fact]
        public void AnEmptyBoxMoved_StaysEmpty()
        {
            GeoAabb3 moved = GeoAabb3.Empty.Translate(new GeoVector3(5, 5, 5));

            Assert.True(moved.IsEmpty);
        }

        [Fact]
        public void ABoxMoved_IsTheBoxInItsNewPlace()
        {
            var box = new GeoAabb3(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 20, 30));

            GeoAabb3 moved = box.Translate(new GeoVector3(5, -5, 100));

            Assert.False(moved.IsEmpty);
            Assert.Equal(5.0, moved.Min.X, 9);
            Assert.Equal(-5.0, moved.Min.Y, 9);
            Assert.Equal(100.0, moved.Min.Z, 9);
            Assert.Equal(15.0, moved.Max.X, 9);
            Assert.Equal(15.0, moved.Max.Y, 9);
            Assert.Equal(130.0, moved.Max.Z, 9);
        }
    }
}
