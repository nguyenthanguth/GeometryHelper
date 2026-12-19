using System;
using GeometryHelper;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Solid
{
    /// <summary>
    /// Moving and turning an oriented box that has no size along one of its axes: the box of a segment, or of a point.
    /// </summary>
    public class GeoObb3FlatBoxTransformTests
    {
        private static readonly Tolerance Tol = Tolerance.Default;

        /// <summary>The box of a segment from (0, 0, 0) to (40, 0, 0): 40 long, nothing across.</summary>
        private static GeoObb3 OfASegment() => new GeoObb3(new GeoPoint3(20, 0, 0), 40, 0, 0);

        [Fact]
        public void TheBoxOfASegment_IsMovedByAVector()
        {
            GeoObb3 moved = OfASegment().Translate(new GeoVector3(5, 6, 7));

            Assert.True(moved.Center.IsEqualTo(new GeoPoint3(25, 6, 7), Tol));
            Assert.Equal(40.0, moved.SizeX, 12);
            Assert.Equal(0.0, moved.SizeY, 12);
            Assert.Equal(0.0, moved.SizeZ, 12);
            Assert.True(moved.AxisX.IsEqualTo(new GeoVector3(1, 0, 0), Tol));
        }

        [Fact]
        public void TheBoxOfAPlate_FlatInX_IsMovedByAVector()
        {
            var plate = new GeoObb3(new GeoPoint3(0, 0, 0), 0, 30, 20);

            GeoObb3 moved = plate.Translate(new GeoVector3(1, 2, 3));

            Assert.True(moved.Center.IsEqualTo(new GeoPoint3(1, 2, 3), Tol));
            Assert.Equal(0.0, moved.SizeX, 12);
            Assert.Equal(30.0, moved.SizeY, 12);
            Assert.Equal(20.0, moved.SizeZ, 12);
        }

        [Fact]
        public void TheBoxOfASegment_IsTurnedAndScaledAlongItsLength()
        {
            GeoObb3 turned = OfASegment()
                .TransformBy(GeoTransform3.RotationAxis(GeoPoint3.Origin, new GeoVector3(0, 0, 1), Math.PI / 2.0));

            Assert.True(turned.Center.IsEqualTo(new GeoPoint3(0, 20, 0), Tol));
            Assert.True(turned.AxisX.IsEqualTo(new GeoVector3(0, 1, 0), Tol));
            Assert.Equal(40.0, turned.SizeX, 9);

            GeoObb3 stretched = OfASegment().TransformBy(GeoTransform3.Scaling(2.0, 1.0, 1.0));

            Assert.Equal(80.0, stretched.SizeX, 9);
            Assert.Equal(0.0, stretched.SizeY, 12);
        }

        [Fact]
        public void TheBoxOfAPoint_IsMoved()
        {
            var point = new GeoObb3(new GeoPoint3(1, 2, 3), 0, 0, 0);

            GeoObb3 moved = point.Translate(new GeoVector3(10, 0, 0));

            Assert.True(moved.Center.IsEqualTo(new GeoPoint3(11, 2, 3), Tol));
            Assert.Equal(0.0, moved.Volume, 12);
        }
    }
}
