using GeometryHelper;
using GeometryHelper.Core;
using GeometryHelper.Geometry;
using GeometryHelper.Spatial;
using Xunit;

namespace GeometryHelper.UnitTest.Solid
{
    /// <summary>
    /// A body cut in two by a through opening has a piece inside another body when the piece the first triangle of its
    /// mesh belongs to is clear of it.
    /// </summary>
    public class CollisionOfABodyInPiecesTests
    {
        private static readonly Tolerance Tol = Tolerance.Default;

        private static GeoSolid3 Box(double x0, double y0, double z0, double x1, double y1, double z1) =>
            new GeoAabb3(new GeoPoint3(x0, y0, z0), new GeoPoint3(x1, y1, z1)).ToObb().ToSolid();

        /// <summary>A beam 100 by 10 by 10 with an opening through it 20 wide: a piece 0 to 40 and a piece 60 to 100.</summary>
        private static GeoSolid3 CutBeam() =>
            Box(0, 0, 0, 100, 10, 10).WithOpenings(new[] { Box(40, -5, -5, 60, 15, 15) });

        /// <summary>A block 55 to 110 in x that holds the far piece of the beam and meets none of its faces.</summary>
        private static GeoSolid3 BlockAroundTheFarPiece() => Box(55, -10, -10, 110, 20, 20);

        /// <summary>A block -10 to 45 in x that holds the near piece of the beam and meets none of its faces.</summary>
        private static GeoSolid3 BlockAroundTheNearPiece() => Box(-10, -10, -10, 45, 20, 20);

        [Fact]
        public void ABlockAroundOnePieceOfABeamCutInTwo_CollidesWithItWhicheverPieceItIs()
        {
            GeoSolid3 beam = CutBeam();

            foreach (GeoSolid3 block in new[] { BlockAroundTheFarPiece(), BlockAroundTheNearPiece() })
            {
                Assert.True(Collision3.CollidesWith(beam, block, Tol));
                Assert.True(Collision3.CollidesWith(block, beam, Tol));
            }
        }

        [Fact]
        public void ABlockAroundOnePieceOfABeamCutInTwo_CollidesWithItPrepared()
        {
            var beam = new GeoPreparedSolid3(CutBeam(), Tol);

            foreach (GeoSolid3 around in new[] { BlockAroundTheFarPiece(), BlockAroundTheNearPiece() })
            {
                var block = new GeoPreparedSolid3(around, Tol);

                Assert.True(beam.CollidesWith(block, Tol));
                Assert.True(block.CollidesWith(beam, Tol));
                Assert.Equal(0.0, beam.DistanceTo(block, Tol));
            }
        }

        [Fact]
        public void ABlockInTheOpeningOfTheBeamTouchesNeitherPiece()
        {
            var beam = new GeoPreparedSolid3(CutBeam(), Tol);
            var block = new GeoPreparedSolid3(Box(45, 2, 2, 55, 8, 8), Tol);

            Assert.False(beam.CollidesWith(block, Tol));
            Assert.False(Collision3.CollidesWith(CutBeam(), Box(45, 2, 2, 55, 8, 8), Tol));
        }
    }
}
