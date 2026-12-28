using System;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The flags of the transform record of a body mirrored and scaled, by which AutoCAD 2021 works out its box.
    /// </summary>
    /// <remarks>
    /// AutoCAD 2021 gave a sweep along a closed ellipse or a fit spline, mirrored in a plane of the axes and scaled by 2.5, no
    /// box at all where its record said <c>rotate reflect</c>, and the box of its own TransformBy where it said
    /// <c>no_rotate reflect</c>, a quarter turn with a scale likewise; mirrored in a plane of no axis and not scaled, only
    /// <c>rotate reflect</c> gave that box.
    /// </remarks>
    public class DxfBodyMirrorScaleTests
    {
        private static string FlagsAfter(string version, GeoTransform3 transform)
        {
            var db = new DxfDatabase(version);
            DxfRegionShape square = DxfRegionShape.Create(
                new DxfCurve[]
                {
                    new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(40, 0, 0)),
                    new DxfLine(new GeoPoint3(40, 0, 0), new GeoPoint3(40, 30, 0)),
                    new DxfLine(new GeoPoint3(40, 30, 0), new GeoPoint3(0, 30, 0)),
                    new DxfLine(new GeoPoint3(0, 30, 0), new GeoPoint3(0, 0, 0)),
                },
                null,
                Tolerance.Default
            );
            db.ModelSpace.AppendEntity(DxfUnknownEntity.CreateRegion(square, db));
            DxfDatabase solids = DxfDatabase.Parse(
                db.ToText().Replace("\r\n", "\n").Replace("\nREGION\n", "\n3DSOLID\n")
            );
            db = solids;
            DxfUnknownEntity region = db.ModelSpace.OfType<DxfUnknownEntity>().Single();

            region.TransformBy(transform);

            byte[] sab = db.File.AcisData(region.Handle);
            string sat =
                sab != null
                    ? DwgSat.ToSat(sab)
                    : string.Join(
                        "\n",
                        region
                            .Groups.Where(g => g.TypeCode == 1 || g.TypeCode == 3)
                            .Select(g => DxfUnknownEntity.Plain(g.Value))
                    );
            string record = sat.Split('\n').Single(l => l.StartsWith("transform ", StringComparison.Ordinal));
            string[] words = record.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return string.Join(" ", words.Reverse().Skip(1).Take(3).Reverse());
        }

        private static GeoTransform3 Mirror(double x, double y, double z) =>
            GeoTransform3.Mirror(
                new GeoPlane3(new GeoPoint3(0, 0, 0), new GeoVector3(x, y, z).Divide(new GeoVector3(x, y, z).Length))
            );

        [Theory]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void AMirrorInAPlaneOfTheAxesWithAScale_IsNoRotation(string version)
        {
            foreach (GeoTransform3 mirror in new[] { Mirror(0, 1, 0), Mirror(1, 1, 0), Mirror(0, 0, 1) })
            {
                Assert.Equal("no_rotate reflect no_shear", FlagsAfter(version, GeoTransform3.Scaling(2.5) * mirror));
            }
        }

        [Theory]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void AQuarterTurnWithAScale_IsNoRotation(string version)
        {
            Assert.Equal(
                "no_rotate no_reflect no_shear",
                FlagsAfter(version, GeoTransform3.Scaling(2.5) * GeoTransform3.RotationZ(Math.PI / 2))
            );
            Assert.Equal(
                "no_rotate no_reflect no_shear",
                FlagsAfter(version, GeoTransform3.Scaling(2.5) * GeoTransform3.RotationX(Math.PI))
            );
        }

        [Theory]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void AnyOtherMove_KeepsTheFlagsItHad(string version)
        {
            Assert.Equal("rotate reflect no_shear", FlagsAfter(version, Mirror(0, 1, 0)));
            Assert.Equal("rotate reflect no_shear", FlagsAfter(version, Mirror(1, 2, 3)));
            Assert.Equal("rotate reflect no_shear", FlagsAfter(version, GeoTransform3.Scaling(2.5) * Mirror(1, 2, 3)));
            Assert.Equal(
                "rotate no_reflect no_shear",
                FlagsAfter(version, GeoTransform3.Scaling(2.5) * GeoTransform3.RotationZ(0.5))
            );
            Assert.Equal("rotate no_reflect no_shear", FlagsAfter(version, GeoTransform3.RotationZ(Math.PI / 2)));
            Assert.Equal("no_rotate no_reflect no_shear", FlagsAfter(version, GeoTransform3.Scaling(2.5)));
        }
    }
}
