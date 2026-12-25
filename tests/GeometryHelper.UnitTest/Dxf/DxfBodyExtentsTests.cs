using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using GeometryHelper.UnitTest.Dwg;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>The extents of a REGION, a 3DSOLID, a BODY or a surface: the box of its faces.</summary>
    public class DxfBodyExtentsTests
    {
        private static DxfDatabase Bodies() =>
            DxfDatabase.Parse(Encoding.UTF8.GetString(DwgAnswerKey.Key("acis_AC1032")));

        [Fact]
        public void TheExtentsOfABody_AreTheBoxOfItsWires()
        {
            var bodies = Bodies()
                .ModelSpace.OfType<DxfUnknownEntity>()
                .Where(b => b.GetWireframe(4, Tolerance.Default) != null)
                .ToList();
            Assert.NotEmpty(bodies);

            foreach (DxfUnknownEntity body in bodies)
            {
                GeoAabb3 wires = body.GetWireframe(4, Tolerance.Default).Extents.Value;
                Assert.True(body.GeometricExtents.Min.IsEqualTo(wires.Min, Tolerance.Default));
                Assert.True(body.GeometricExtents.Max.IsEqualTo(wires.Max, Tolerance.Default));
            }
        }

        [Fact]
        public void ABodyMoved_HasItsBoxWhereItIs()
        {
            DxfDatabase db = Bodies();
            DxfUnknownEntity solid = db.ModelSpace.OfType<DxfUnknownEntity>().First(b => b.DxfName == "3DSOLID");
            GeoAabb3 before = solid.GeometricExtents;

            solid.TransformBy(GeoTransform3.Translation(new GeoVector3(1000, 0, 0)));

            Assert.True(
                solid.GeometricExtents.Min.IsEqualTo(before.Min + new GeoVector3(1000, 0, 0), Tolerance.Default)
            );
        }

        [Fact]
        public void UpdateExt_CountsTheBodies()
        {
            DxfDatabase db = Bodies();
            DxfUnknownEntity solid = db.ModelSpace.OfType<DxfUnknownEntity>().First(b => b.DxfName == "3DSOLID");
            solid.TransformBy(GeoTransform3.Translation(new GeoVector3(100000, 0, 0)));
            GeoAabb3 box = solid.GeometricExtents;

            db.UpdateExt(true);

            GeoPoint3 max = db.Extmax;
            Assert.True(max.X >= box.Max.X - 0.001);
        }
    }
}
