using System;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// A dimension inside a block made with a base point away from the origin keeps its picture in the old coordinates and
    /// shifts it with group 12 (the DWG <c>clone_ins_pt</c>), with flag 32 of group 70 clear. Verified against AutoCAD 2021:
    /// group 12 is written in world coordinates in DXF (projected to the dimension's elevation along its normal) and stored in
    /// OCS in DWG.
    /// </summary>
    public class DwgDimensionBlockPositionTests
    {
        private static readonly Tolerance Tol = new Tolerance(1E-6, 1E-6);

        private static void Near(GeoPoint3 expected, GeoPoint3 actual) =>
            Assert.True(expected.IsEqualTo(actual, Tol), "expected " + expected + ", got " + actual);

        private static int Group70(DxfDimension dim)
        {
            var g = new DxfDimGroups(dim.Item);
            return g.Whole(70, g.Base, 0);
        }

        private static DxfDatabase RoundTrip(DxfDatabase source)
        {
            var stream = new MemoryStream();
            DwgWriter.Write(source, stream);
            return DwgReader.Open(new MemoryStream(stream.ToArray(), false));
        }

        /// <summary>
        /// Builds a DXF drawing with a block holding a rotated dimension whose picture lies at the old coordinates and is
        /// shifted back by group 12, with group 70 lacking bit 32 (as AutoCAD 2021 writes it after <c>-BLOCK</c>).
        /// </summary>
        private static DxfDatabase DrawingWithPlacedDimInBlock(
            GeoPoint3 group12Wcs,
            GeoVector3 normal,
            GeoPoint3 group11Ocs,
            int group70,
            GeoPoint3 pictureStart,
            GeoPoint3 pictureEnd
        )
        {
            var db = new DxfDatabase("AC1027");
            var picture = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(picture);
            picture.AppendEntity(new DxfLine(pictureStart, pictureEnd));

            var holder = new DxfBlockTableRecord { Name = "HOLDER" };
            db.BlockTable.Add(holder);

            var dim = new DxfRotatedDimension(
                0.0,
                new GeoPoint3(0.0, 0.0, 0.0),
                new GeoPoint3(100.0, 0.0, 0.0),
                new GeoPoint3(100.0, 20.0, 0.0),
                string.Empty,
                null
            )
            {
                DimBlock = picture,
            };
            holder.AppendEntity(dim);

            // Rewrite the dimension record to carry the exact group 11, 12, 70 and 210 AutoCAD 2021 writes.
            string dxf = db.ToText();
            string old = " 70\n32\n";
            Assert.Contains(old, dxf, StringComparison.Ordinal);

            string group11Block =
                " 11\n"
                + group11Ocs.X.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                + "\n 21\n"
                + group11Ocs.Y.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                + "\n 31\n"
                + group11Ocs.Z.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                + "\n";
            string group12Block =
                " 12\n"
                + group12Wcs.X.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                + "\n 22\n"
                + group12Wcs.Y.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                + "\n 32\n"
                + group12Wcs.Z.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                + "\n";
            string group70Block = group70 == 0 ? string.Empty : " 70\n" + group70 + "\n";
            string normalBlock =
                Math.Abs(normal.X) <= 1E-12 && Math.Abs(normal.Y) <= 1E-12 && Math.Abs(normal.Z - 1.0) <= 1E-12
                    ? string.Empty
                    : "210\n"
                        + normal.X.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                        + "\n220\n"
                        + normal.Y.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                        + "\n230\n"
                        + normal.Z.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                        + "\n";

            // Replace default 11 (if absent, insert before 70) and 70 in the AcDbDimension section.
            int at = dxf.IndexOf(old, StringComparison.Ordinal);
            string patched =
                dxf.Substring(0, at)
                + group11Block
                + group12Block
                + group70Block
                + normalBlock
                + dxf.Substring(at + old.Length);

            return DxfDatabase.Parse(patched);
        }

        [Fact]
        public void ADimensionInABlockWithGroup12AndClearBit32_SurvivesADwgRoundTrip()
        {
            DxfDatabase source = DrawingWithPlacedDimInBlock(
                new GeoPoint3(-10000.0, 5000.0, 0.0),
                new GeoVector3(0.0, 0.0, 1.0),
                new GeoPoint3(50.0, 20.0, 0.0),
                0,
                new GeoPoint3(10000.0, -5000.0, 0.0),
                new GeoPoint3(10100.0, -5000.0, 0.0)
            );

            DxfDatabase back = RoundTrip(source);
            DxfDimension dim = back.BlockTable["HOLDER"].OfType<DxfDimension>().Single();

            Near(new GeoPoint3(-10000.0, 5000.0, 0.0), dim.DimBlockPosition);
            Assert.Equal(0, Group70(dim) & 32);
            Assert.True(dim.UsingDefaultTextPosition);

            GeoAabb3 extents = dim.GeometricExtents;
            Near(new GeoPoint3(0.0, 0.0, 0.0), extents.Min);
            Near(new GeoPoint3(100.0, 0.0, 0.0), extents.Max);
        }

        [Fact]
        public void ADimensionWithUserTextPositionAndClearBit32_KeepsBit128AndClearBit32ThroughDwg()
        {
            DxfDatabase source = DrawingWithPlacedDimInBlock(
                new GeoPoint3(-2000.0, 3000.0, 0.0),
                new GeoVector3(0.0, 0.0, 1.0),
                new GeoPoint3(50.0, 20.0, 0.0),
                128,
                new GeoPoint3(2000.0, -3000.0, 0.0),
                new GeoPoint3(2100.0, -3000.0, 0.0)
            );

            DxfDatabase back = RoundTrip(source);
            DxfDimension dim = back.BlockTable["HOLDER"].OfType<DxfDimension>().Single();

            Near(new GeoPoint3(-2000.0, 3000.0, 0.0), dim.DimBlockPosition);
            Assert.Equal(0, Group70(dim) & 32);
            Assert.False(dim.UsingDefaultTextPosition);
        }

        [Fact]
        public void ATiltedElevatedDimensionWithGroup12_PlacesItsPictureWhereAutoCadDoes_AndSurvivesDwg()
        {
            // Measured in AutoCAD 2021 (BLK_TILTED): Normal=(0, 0.6, 0.8), 11=(950, 1400, -1390) OCS,
            // 12=(-1000, -1970, -260) WCS, *D line (0, 0, 0) -> (-100, -20.18, 0).
            // AutoCAD places (0, 0, 0) at (-1000, -1970, -260) and (-100, -20.18, 0) at (-900, -1953.856, -272.108).
            DxfDatabase source = DrawingWithPlacedDimInBlock(
                new GeoPoint3(-1000.0, -1970.0, -260.0),
                new GeoVector3(0.0, 0.6, 0.8),
                new GeoPoint3(950.0, 1400.0, -1390.0),
                0,
                new GeoPoint3(0.0, 0.0, 0.0),
                new GeoPoint3(-100.0, -20.18, 0.0)
            );

            DxfDimension fromDxf = source.BlockTable["HOLDER"].OfType<DxfDimension>().Single();
            Near(new GeoPoint3(-1000.0, -1970.0, -260.0), fromDxf.DimBlockPosition);
            GeoAabb3 dxfExtents = fromDxf.GeometricExtents;
            Near(new GeoPoint3(-1000.0, -1970.0, -272.108), dxfExtents.Min);
            Near(new GeoPoint3(-900.0, -1953.856, -260.0), dxfExtents.Max);

            DxfDatabase back = RoundTrip(source);
            DxfDimension fromDwg = back.BlockTable["HOLDER"].OfType<DxfDimension>().Single();
            Near(new GeoPoint3(-1000.0, -1970.0, -260.0), fromDwg.DimBlockPosition);
            Assert.Equal(0, Group70(fromDwg) & 32);
            GeoAabb3 dwgExtents = fromDwg.GeometricExtents;
            Near(new GeoPoint3(-1000.0, -1970.0, -272.108), dwgExtents.Min);
            Near(new GeoPoint3(-900.0, -1953.856, -260.0), dwgExtents.Max);
        }

        [Fact]
        public void ATiltedDimensionWhoseGroup12ZDiffersFromElevation_ProjectsOntoItsElevationPlaneAsAutoCadDoes()
        {
            // Measured in AutoCAD 2021 (v2_wcs_z0): Normal=(0, 0.6, 0.8), elevation=-1390, 12=(-1000, -1970, 0).
            // AutoCAD projects group 12 along normal onto elevation -1390 -> (-1000, -2094.8, -166.4).
            DxfDatabase source = DrawingWithPlacedDimInBlock(
                new GeoPoint3(-1000.0, -1970.0, 0.0),
                new GeoVector3(0.0, 0.6, 0.8),
                new GeoPoint3(950.0, 1400.0, -1390.0),
                0,
                new GeoPoint3(0.0, 0.0, 0.0),
                new GeoPoint3(-100.0, -20.18, 0.0)
            );

            DxfDimension dim = source.BlockTable["HOLDER"].OfType<DxfDimension>().Single();
            Near(new GeoPoint3(-1000.0, -2094.8, -166.4), dim.DimBlockPosition);
            GeoAabb3 extents = dim.GeometricExtents;
            Near(new GeoPoint3(-1000.0, -2094.8, -178.508), extents.Min);
            Near(new GeoPoint3(-900.0, -2078.656, -166.4), extents.Max);
        }

        [Fact]
        public void AVerticalAndFlippedNormalDimensionWithGroup12_RoundTripThroughDwg()
        {
            // Measured in AutoCAD 2021: BLK_NY (Normal=(0, 1, 0), elev=-1950, 12=(-1000, -1950, -300))
            // and BLK_NZNEG (Normal=(0, 0, -1), elev=350, 12=(-1000, -2000, -350)).
            DxfDatabase ny = RoundTrip(
                DrawingWithPlacedDimInBlock(
                    new GeoPoint3(-1000.0, -1950.0, -300.0),
                    new GeoVector3(0.0, 1.0, 0.0),
                    new GeoPoint3(950.0, -320.0, -1950.0),
                    0,
                    new GeoPoint3(0.0, 0.0, 0.0),
                    new GeoPoint3(-100.0, -20.18, 0.0)
                )
            );
            DxfDimension nyDim = ny.BlockTable["HOLDER"].OfType<DxfDimension>().Single();
            Near(new GeoPoint3(-1000.0, -1950.0, -300.0), nyDim.DimBlockPosition);
            Near(
                new GeoPoint3(-900.0, -1950.0, -320.18),
                nyDim.PicturePlacing(nyDim.DimBlock).Transform(new GeoPoint3(-100.0, -20.18, 0.0))
            );

            DxfDatabase nzNeg = RoundTrip(
                DrawingWithPlacedDimInBlock(
                    new GeoPoint3(-1000.0, -2000.0, -350.0),
                    new GeoVector3(0.0, 0.0, -1.0),
                    new GeoPoint3(950.0, -2020.0, 350.0),
                    0,
                    new GeoPoint3(0.0, 0.0, 0.0),
                    new GeoPoint3(-100.0, -20.18, 0.0)
                )
            );
            DxfDimension nzDim = nzNeg.BlockTable["HOLDER"].OfType<DxfDimension>().Single();
            Near(new GeoPoint3(-1000.0, -2000.0, -350.0), nzDim.DimBlockPosition);
            Near(
                new GeoPoint3(-900.0, -2020.18, -350.0),
                nzDim.PicturePlacing(nzDim.DimBlock).Transform(new GeoPoint3(-100.0, -20.18, 0.0))
            );
        }

        [Fact]
        public void ATiltedDimensionWithoutGroup12_PlacesItsPictureAtElevationAlongItsNormal()
        {
            // Measured in AutoCAD 2021 (NATIVE 2C): Normal=(0, 0.6, 0.8), 11=(-50, -20, 50), no group 12.
            // AutoCAD places *D (0, 0, 0) at (0, 30, 40) and (-100, -20.18, 0) at (100, 46.144, 27.892).
            DxfDatabase source = DrawingWithPlacedDimInBlock(
                new GeoPoint3(-1000.0, -1970.0, -260.0),
                new GeoVector3(0.0, 0.6, 0.8),
                new GeoPoint3(-50.0, -20.0, 50.0),
                32,
                new GeoPoint3(0.0, 0.0, 0.0),
                new GeoPoint3(-100.0, -20.18, 0.0)
            );
            DxfDimension dim = source.BlockTable["HOLDER"].OfType<DxfDimension>().Single();
            dim.ClearDimBlockPosition();

            Near(new GeoPoint3(0.0, 30.0, 40.0), dim.DimBlockPosition);
            GeoTransform3 placing = dim.PicturePlacing(dim.DimBlock);
            Near(new GeoPoint3(0.0, 30.0, 40.0), placing.Transform(new GeoPoint3(0.0, 0.0, 0.0)));
            Near(new GeoPoint3(100.0, 46.144, 27.892), placing.Transform(new GeoPoint3(-100.0, -20.18, 0.0)));
        }

        [Fact]
        public void ClearDimBlockPosition_RemovesGroup12_AndLeavesOrdinaryDimensionUntouched()
        {
            DxfDatabase source = DrawingWithPlacedDimInBlock(
                new GeoPoint3(-10000.0, 5000.0, 0.0),
                new GeoVector3(0.0, 0.0, 1.0),
                new GeoPoint3(50.0, 20.0, 0.0),
                0,
                new GeoPoint3(0.0, 0.0, 0.0),
                new GeoPoint3(100.0, 0.0, 0.0)
            );
            DxfDimension dim = source.BlockTable["HOLDER"].OfType<DxfDimension>().Single();

            dim.ClearDimBlockPosition();

            Near(new GeoPoint3(0.0, 0.0, 0.0), dim.DimBlockPosition);
            var groups = new DxfDimGroups(dim.Item);
            Assert.True(groups.Find(12, groups.All) < 0);
            Assert.True(groups.Find(22, groups.All) < 0);
            Assert.True(groups.Find(32, groups.All) < 0);
            string text = source.ToText();

            // Calling again when group 12 is already absent changes nothing.
            dim.ClearDimBlockPosition();
            Assert.Equal(text, source.ToText());
        }

        [Fact]
        public void HasFlatNormal_DistinguishesWorldPlanFromTiltedAndFlippedNormals()
        {
            DxfDatabase flatDb = DrawingWithPlacedDimInBlock(
                GeoPoint3.Origin,
                new GeoVector3(0.0, 0.0, 1.0),
                new GeoPoint3(50.0, 20.0, 0.0),
                32,
                GeoPoint3.Origin,
                new GeoPoint3(100.0, 0.0, 0.0)
            );
            Assert.True(flatDb.BlockTable["HOLDER"].OfType<DxfDimension>().Single().HasFlatNormal);

            DxfDatabase tiltedDb = DrawingWithPlacedDimInBlock(
                GeoPoint3.Origin,
                new GeoVector3(0.0, 0.6, 0.8),
                new GeoPoint3(50.0, 20.0, 0.0),
                32,
                GeoPoint3.Origin,
                new GeoPoint3(100.0, 0.0, 0.0)
            );
            Assert.False(tiltedDb.BlockTable["HOLDER"].OfType<DxfDimension>().Single().HasFlatNormal);

            DxfDatabase flippedDb = DrawingWithPlacedDimInBlock(
                GeoPoint3.Origin,
                new GeoVector3(0.0, 0.0, -1.0),
                new GeoPoint3(50.0, 20.0, 0.0),
                32,
                GeoPoint3.Origin,
                new GeoPoint3(100.0, 0.0, 0.0)
            );
            Assert.False(flippedDb.BlockTable["HOLDER"].OfType<DxfDimension>().Single().HasFlatNormal);
        }

        [Fact]
        public void RecordedMeasurement_AppliesDimlfacAsAutoCad2021Does_WithoutDimrndAndNeverOnAngles()
        {
            var db = new DxfDatabase("AC1027");
            var picture = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(picture);

            var modelLinear = new DxfRotatedDimension(
                0.0,
                new GeoPoint3(0.0, 0.0, 0.0),
                new GeoPoint3(102.0, 0.0, 0.0),
                new GeoPoint3(50.0, 20.0, 0.0),
                string.Empty,
                null
            )
            {
                DimBlock = picture,
            };
            db.ModelSpace.AppendEntity(modelLinear);
            modelLinear.Dimlfac = 0.5;
            modelLinear.Dimrnd = 5.0;
            Assert.Equal(51.0, modelLinear.RecordedMeasurement, 9);

            // Negative DIMLFAC acts as 1 in model space, and as its magnitude in paper space.
            modelLinear.Dimlfac = -2.0;
            Assert.Equal(102.0, modelLinear.RecordedMeasurement, 9);

            var paperLinear = new DxfRotatedDimension(
                0.0,
                new GeoPoint3(0.0, 0.0, 0.0),
                new GeoPoint3(100.0, 0.0, 0.0),
                new GeoPoint3(50.0, 20.0, 0.0),
                string.Empty,
                null
            )
            {
                DimBlock = picture,
            };
            db.PaperSpace.AppendEntity(paperLinear);
            paperLinear.Dimlfac = -2.0;
            Assert.Equal(200.0, paperLinear.RecordedMeasurement, 9);
            paperLinear.Dimlfac = 0.5;
            Assert.Equal(50.0, paperLinear.RecordedMeasurement, 9);

            // Angular dimensions ignore DIMLFAC.
            var angular = new DxfPoint3AngularDimension(
                new GeoPoint3(0.0, 0.0, 0.0),
                new GeoPoint3(100.0, 0.0, 0.0),
                new GeoPoint3(0.0, 100.0, 0.0),
                new GeoPoint3(50.0, 50.0, 0.0),
                string.Empty,
                null
            )
            {
                DimBlock = picture,
            };
            db.ModelSpace.AppendEntity(angular);
            angular.Dimlfac = 0.5;
            Assert.Equal(Math.PI / 2.0, angular.RecordedMeasurement, 9);
        }
    }
}
