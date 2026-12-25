using System.Collections.Generic;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using GeometryHelper.UnitTest.Dwg;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The height a dimension's picture stands at and the separator its units take, as AutoCAD 2021 moved and wrote them.
    /// </summary>
    public class DxfDimensionHeightAndUnitsTests
    {
        private static DxfDimension Dimension()
        {
            DxfDatabase database = DxfDatabase.Parse(Encoding.UTF8.GetString(DwgAnswerKey.Key("acis_AC1032")));
            var picture = new DxfBlockTableRecord { Name = "*D" };
            database.BlockTable.Add(picture);
            picture.AppendEntity(new DxfLine(new GeoPoint3(0, 30, 0), new GeoPoint3(100, 30, 0)));
            var dimension = new DxfRotatedDimension
            {
                XLine1Point = new GeoPoint3(0, 0, 0),
                XLine2Point = new GeoPoint3(100, 0, 0),
                DimLinePoint = new GeoPoint3(100, 30, 0),
                TextPosition = new GeoPoint3(50, 30, 0),
                DimBlock = picture,
            };
            database.ModelSpace.AppendEntity(dimension);
            return dimension;
        }

        [Fact]
        public void MovedUp_ThePictureStaysAtNought_AndIsDrawnAtTheElevation()
        {
            DxfDimension dimension = Dimension();

            dimension.TransformBy(GeoTransform3.Translation(new GeoVector3(10, 0, 7)));

            var line = (DxfLine)dimension.DimBlock.Single();
            Assert.Equal(10.0, line.StartPoint.X, 9);
            Assert.Equal(0.0, line.StartPoint.Z, 9);
            Assert.Equal(7.0, dimension.Elevation, 9);
            Assert.Equal(7.0, ((DxfLine)dimension.Explode().Single()).StartPoint.Z, 9);
            Assert.Equal(7.0, dimension.GeometricExtents.Max.Z, 9);
        }

        // The text a dimension of the units given measures, DIMDSEP a comma.
        private static string Written(int unit, int zin, double length, int alternate = 0)
        {
            var values = new Dictionary<string, object>
            {
                ["Dimpost"] = "",
                ["Dimdsep"] = ',',
                ["Dimtol"] = false,
                ["Dimlim"] = false,
                ["Dimtfac"] = 1.0,
                ["Dimlfac"] = 1.0,
                ["Dimrnd"] = 0.0,
                ["Dimlunit"] = unit,
                ["Dimdec"] = 2,
                ["Dimzin"] = zin,
                ["Dimfrac"] = 0,
                ["Dimmzs"] = "",
                ["Dimmzf"] = 100.0,
                ["Dimalt"] = alternate != 0,
                ["Dimaltu"] = alternate,
                ["Dimaltf"] = 1.0,
                ["Dimaltrnd"] = 0.0,
                ["Dimaltd"] = 2,
                ["Dimaltz"] = zin,
                ["Dimapost"] = "",
                ["Dimaltmzs"] = "",
                ["Dimaltmzf"] = 100.0,
                ["Dimtaln"] = 0,
            };
            return DxfDimFormat.Text("", length, false, false, name => values[name]);
        }

        [Theory]
        [InlineData(1, 0, 123.0, "1.23E+02")]
        [InlineData(1, 8, 12.0, "1.20E+01")]
        [InlineData(2, 0, 123.0, "123,00")]
        [InlineData(3, 0, 123.0, "10'-3.00\"")]
        [InlineData(3, 12, 0.5, ".5\"")]
        public void ScientificAndEngineeringUnits_KeepThePoint(int unit, int zin, double length, string expected)
        {
            Assert.Equal(expected, Written(unit, zin, length));
        }

        [Theory]
        [InlineData(1, "1,20E+01")]
        [InlineData(3, "1'-0,00\"")]
        [InlineData(8, "12,00")]
        public void TheAlternateUnits_TakeTheSeparator(int alternate, string expected)
        {
            Assert.Equal("12,00 [" + expected + "]", Written(2, alternate == 3 ? 1 : 0, 12.0, alternate));
        }
    }
}
