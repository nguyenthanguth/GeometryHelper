using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A smoothed polygon mesh as AutoCAD 2021 writes one (PEDIT Smooth and <c>SurfaceFit</c>, probed in accoreconsole): the
    /// first point of the frame, the points of the surface, then the rest of the frame.
    /// </summary>
    public class DxfSmoothedMeshOrderTests
    {
        private static DxfPolygonMesh Smoothed(DxfDatabase db)
        {
            var grid = new List<GeoPoint3>();

            for (int i = 0; i < 5; i++)
            {
                for (int j = 0; j < 4; j++)
                {
                    grid.Add(new GeoPoint3(i * 10, j * 10, i * j % 3));
                }
            }

            var mesh = new DxfPolygonMesh(DxfPolyMeshType.SimpleMesh, 5, 4, grid, false, false);
            db.ModelSpace.AppendEntity(mesh);
            mesh.SurfaceFit(DxfPolyMeshType.QuadSurfaceMesh, 6, 6);
            return mesh;
        }

        // Straightened and smoothed again, over and over, it is the surface of SURFU and SURFV each time; AutoCAD 2021 writes
        // 73 and 74 of 0 as it straightens one (PEDIT Desmooth and ConvertToPolyMeshType alike).
        [Fact]
        public void ASmoothedMesh_StraightenedAndSmoothedAgain_DoesNotGrow()
        {
            var db = new DxfDatabase("AC1032");
            DxfPolygonMesh mesh = Smoothed(db);

            for (int i = 0; i < 3; i++)
            {
                mesh.Straighten();

                Assert.Equal(0, mesh.MSurfaceDensity);
                Assert.Equal(0, mesh.NSurfaceDensity);

                mesh.ConvertToPolyMeshType(DxfPolyMeshType.QuadSurfaceMesh);

                Assert.Equal(7, mesh.MSurfaceDensity);
                Assert.Equal(69, mesh.Cast<DxfPolygonMeshVertex>().Count());
            }
        }

        [Fact]
        public void ASmoothedMesh_IsWrittenInAutoCadsOrder_AndReadFromItsFrame()
        {
            var db = new DxfDatabase("AC1032");
            DxfPolygonMesh mesh = Smoothed(db);
            string order = string.Concat(
                mesh.Cast<DxfPolygonMeshVertex>().Select(v => v.VertexType == DxfVertex3dType.ControlVertex ? "C" : "F")
            );

            Assert.Equal("C" + new string('F', 49) + new string('C', 19), order);
            Assert.Equal(7, mesh.MSurfaceDensity);
            Assert.Equal(7, mesh.NSurfaceDensity);
            Assert.Equal(36, mesh.Explode().Count);

            var stream = new MemoryStream();
            db.Save(stream);
            var read = (DxfPolygonMesh)DxfDatabase.Open(new MemoryStream(stream.ToArray())).GetObject(mesh.Handle);

            // The frame reaches from (0, 0, 0) to (40, 30, 2); the first 20 records, one of the frame and 19 of the surface,
            // would reach x = 15.
            Assert.Equal(new GeoPoint3(40, 30, 2), read.GeometricExtents.Max);

            // Smoothed again, the mesh's own record of 7 rows is 6 spans, as before.
            read.ConvertToPolyMeshType(DxfPolyMeshType.CubicSurfaceMesh);
            Assert.Equal(7, read.MSurfaceDensity);
            Assert.Equal(69, read.Cast<DxfPolygonMeshVertex>().Count());
        }
    }
}
