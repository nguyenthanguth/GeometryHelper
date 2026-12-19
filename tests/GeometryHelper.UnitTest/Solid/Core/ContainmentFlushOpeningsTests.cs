using GeometryHelper;
using GeometryHelper.Core;
using GeometryHelper.Enums;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Solid
{
    /// <summary>
    /// Where a point stands against a body whose opening reaches a face of it, or whose openings touch each other.
    /// </summary>
    /// <remarks>
    /// A body keeps its openings whole, so the face of the body goes on across the mouth of an opening that ends flush with
    /// it, and the openings that abut share a wall in the middle of the void they make. A point on either is in empty space.
    /// </remarks>
    public class ContainmentFlushOpeningsTests
    {
        private static readonly Tolerance Tol = Tolerance.Default;

        private static GeoSolid3 Box(double x0, double y0, double z0, double x1, double y1, double z1) =>
            new GeoAabb3(new GeoPoint3(x0, y0, z0), new GeoPoint3(x1, y1, z1)).ToObb().ToSolid();

        /// <summary>A cube 10 on a side with a pocket 6 by 6 and 5 deep, its mouth flush with the top.</summary>
        private static GeoSolid3 CubeWithPocket() =>
            Box(0, 0, 0, 10, 10, 10).WithOpenings(new[] { Box(2, 2, 5, 8, 8, 10) });

        /// <summary>A cube 10 on a side with two openings from the bottom to the top that abut at x = 5.</summary>
        private static GeoSolid3 CubeWithTwoAbuttingOpenings() =>
            Box(0, 0, 0, 10, 10, 10).WithOpenings(new[] { Box(2, 2, 0, 5, 8, 10), Box(5, 2, 0, 8, 8, 10) });

        [Fact]
        public void APointInTheMouthOfAPocketFlushWithTheTop_IsOutside()
        {
            GeoSolid3 cube = CubeWithPocket();

            Assert.Equal(PointLocation.OutSide, cube.Locate(new GeoPoint3(5, 5, 10), Tol));
            Assert.Equal(PointLocation.OutSide, cube.Locate(new GeoPoint3(3, 7, 10), Tol));
            Assert.Equal(PointLocation.OutSide, cube.Locate(new GeoPoint3(5, 5, 9.9996), Tol));
        }

        [Fact]
        public void TheRimOfThePocketAndTheTopAroundIt_AreOnTheSurface()
        {
            GeoSolid3 cube = CubeWithPocket();

            Assert.Equal(PointLocation.OnSide, cube.Locate(new GeoPoint3(2, 5, 10), Tol));
            Assert.Equal(PointLocation.OnSide, cube.Locate(new GeoPoint3(1.9996, 5, 10), Tol));
            Assert.Equal(PointLocation.OnSide, cube.Locate(new GeoPoint3(1, 5, 10), Tol));
            Assert.Equal(PointLocation.OnSide, cube.Locate(new GeoPoint3(2, 5, 7), Tol));
            Assert.Equal(PointLocation.OnSide, cube.Locate(new GeoPoint3(5, 5, 5), Tol));
        }

        [Fact]
        public void TheFloorAndTheWallsOfAPocketOnlyOneAndAHalfPointTolerancesThick_AreOnTheSurface()
        {
            // A cube 10 on a side with a pocket flush with the top, its floor and its four walls 0.0015 thick at a point
            // tolerance of 0.001: the material behind a wall is thinner than two tolerances, and is there.
            GeoSolid3 cube = Box(0, 0, 0, 10, 10, 10)
                .WithOpenings(new[] { Box(0.0015, 0.0015, 0.0015, 9.9985, 9.9985, 10) });

            Assert.Equal(PointLocation.OnSide, cube.Locate(new GeoPoint3(5, 5, 0.0015), Tol));
            Assert.Equal(PointLocation.OnSide, cube.Locate(new GeoPoint3(0.0015, 5, 5), Tol));
            Assert.Equal(PointLocation.OnSide, cube.Locate(new GeoPoint3(5, 9.9985, 5), Tol));
            Assert.Equal(PointLocation.OutSide, cube.Locate(new GeoPoint3(5, 5, 10), Tol));
            Assert.Equal(PointLocation.OutSide, cube.Locate(new GeoPoint3(5, 5, 5), Tol));
        }

        [Fact]
        public void TheFloorOfAPocketTwoCoarseTolerancesThick_IsOnTheSurface()
        {
            var coarse = new Tolerance(0.1, 0.1);
            GeoSolid3 cube = Box(0, 0, 0, 10, 10, 10).WithOpenings(new[] { Box(2, 2, 0.2, 8, 8, 10) });

            Assert.Equal(PointLocation.OnSide, cube.Locate(new GeoPoint3(5, 5, 0.2), coarse));
            Assert.Equal(PointLocation.OnSide, cube.Locate(new GeoPoint3(2, 5, 5), coarse));
            Assert.Equal(PointLocation.OutSide, cube.Locate(new GeoPoint3(5, 5, 10), coarse));
        }

        [Fact]
        public void TheInsideOfThePocketIsOutsideAndTheMaterialAroundItIsInside()
        {
            GeoSolid3 cube = CubeWithPocket();

            Assert.Equal(PointLocation.OutSide, cube.Locate(new GeoPoint3(5, 5, 7), Tol));
            Assert.Equal(PointLocation.Inside, cube.Locate(new GeoPoint3(5, 5, 2), Tol));
            Assert.Equal(PointLocation.Inside, cube.Locate(new GeoPoint3(1, 5, 7), Tol));
        }

        [Fact]
        public void APointOnTheWallTwoAbuttingOpeningsShare_IsOutside()
        {
            GeoSolid3 cube = CubeWithTwoAbuttingOpenings();

            Assert.Equal(PointLocation.OutSide, cube.Locate(new GeoPoint3(5, 5, 5), Tol));
            Assert.Equal(PointLocation.OutSide, cube.Locate(new GeoPoint3(5, 5, 10), Tol));
            Assert.Equal(PointLocation.OutSide, cube.Locate(new GeoPoint3(5.0004, 5, 5), Tol));
        }

        [Fact]
        public void TheWallsOfTheTwoAbuttingOpeningsOnTheOutside_AreOnTheSurface()
        {
            GeoSolid3 cube = CubeWithTwoAbuttingOpenings();

            Assert.Equal(PointLocation.OnSide, cube.Locate(new GeoPoint3(2, 5, 5), Tol));
            Assert.Equal(PointLocation.OnSide, cube.Locate(new GeoPoint3(8, 5, 5), Tol));
            Assert.Equal(PointLocation.OnSide, cube.Locate(new GeoPoint3(5, 2, 5), Tol));
            Assert.Equal(PointLocation.Inside, cube.Locate(new GeoPoint3(1, 5, 5), Tol));
        }

        [Fact]
        public void TheSeamOfTwoOpeningsThatAbutOnlyPartWayUp_IsOnTheSurfaceWhereMaterialStandsOverTheLowerOne()
        {
            GeoSolid3 cube = Box(0, 0, 0, 10, 10, 10)
                .WithOpenings(new[] { Box(2, 2, 0, 5, 8, 10), Box(5, 2, 0, 8, 8, 6) });

            Assert.Equal(PointLocation.OutSide, cube.Locate(new GeoPoint3(5, 5, 3), Tol));
            Assert.Equal(PointLocation.OnSide, cube.Locate(new GeoPoint3(5, 5, 8), Tol));
            Assert.Equal(PointLocation.OnSide, cube.Locate(new GeoPoint3(6.5, 5, 6), Tol));
        }
    }
}
