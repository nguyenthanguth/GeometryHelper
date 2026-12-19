using System.Linq;
using GeometryHelper;
using GeometryHelper.Core;
using GeometryHelper.Enums;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Solid
{
    /// <summary>
    /// An opening the plane crosses, and that cannot be cut by it, goes to both halves of the body.
    /// </summary>
    public class SplitStraddlingOpeningTests
    {
        private static readonly Tolerance Tol = Tolerance.Default;

        private static GeoSolid3 Box(double x0, double y0, double z0, double x1, double y1, double z1) =>
            new GeoAabb3(new GeoPoint3(x0, y0, z0), new GeoPoint3(x1, y1, z1)).ToObb().ToSolid();

        [Fact]
        public void AnOpeningTheCutCannotPart_IsKeptByBothHalvesNotByTheSideOfItsCentroid()
        {
            // A box 10 by 10 by 12 standing 5 to 17 in z, with one of its sides left out, cannot be capped where the
            // plane z = 10 crosses it. Its centroid is above the plane, where the opening used to go whole.
            GeoSolid3 whole = Box(5, 5, 5, 15, 15, 17);
            GeoSolid3 open = new GeoSolid3(whole.Faces.Where(face => face.Normal.X < 0.5).ToList());
            GeoSolid3 block = Box(0, 0, 0, 20, 20, 20).WithOpenings(new[] { open });

            Assert.True(
                Splition3.TrySplitBy(
                    block,
                    new GeoPlane3(new GeoPoint3(0, 0, 10), new GeoVector3(0, 0, 1)),
                    out GeoSolid3 above,
                    out GeoSolid3 below,
                    Tol
                )
            );

            Assert.Single(above.Openings);
            Assert.Single(below.Openings);

            // The hollow is in each half: a point of it 2 under the plane and one 2 over it are not material of either, and a
            // point of the block clear of the hollow is.
            Assert.Equal(PointLocation.OutSide, below.Locate(new GeoPoint3(10, 10, 8), Tol));
            Assert.Equal(PointLocation.OutSide, above.Locate(new GeoPoint3(10, 10, 12), Tol));
            Assert.Equal(PointLocation.Inside, below.Locate(new GeoPoint3(2, 2, 8), Tol));
            Assert.Equal(PointLocation.Inside, above.Locate(new GeoPoint3(2, 2, 12), Tol));
        }
    }
}
