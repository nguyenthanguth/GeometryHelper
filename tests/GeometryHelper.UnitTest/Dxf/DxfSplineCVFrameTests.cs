using System.IO;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>"Display CV frame" of a spline, the flag 512 of its group 70, read and written in DXF and DWG.</summary>
    public class DxfSplineCVFrameTests
    {
        private static DxfSpline Spline(DxfDatabase db)
        {
            var spline = new DxfSpline(
                3,
                false,
                false,
                false,
                new[]
                {
                    new GeoPoint3(0, 0, 0),
                    new GeoPoint3(1, 2, 0),
                    new GeoPoint3(3, 2, 0),
                    new GeoPoint3(4, 0, 0),
                },
                new double[] { 0, 0, 0, 0, 1, 1, 1, 1 },
                null,
                1E-10,
                1E-10
            );
            db.ModelSpace.AppendEntity(spline);
            return spline;
        }

        private static DxfSpline Only(DxfDatabase db) => Assert.IsType<DxfSpline>(Assert.Single(db.ModelSpace));

        [Fact]
        public void TheFrameShown_IsKeptThroughADxfAndADwg()
        {
            var db = new DxfDatabase("AC1032");
            DxfSpline spline = Spline(db);
            Assert.False(spline.DisplayCVFrame);

            spline.DisplayCVFrame = true;

            var dxf = new MemoryStream();
            db.Save(dxf);
            Assert.True(Only(DxfDatabase.Open(new MemoryStream(dxf.ToArray()))).DisplayCVFrame);

            var dwg = new MemoryStream();
            DwgWriter.Write(db, dwg, "AC1032");
            DxfSpline read = Only(DxfDatabase.Open(new MemoryStream(DwgReader.ToDxf(dwg.ToArray()))));
            Assert.True(read.DisplayCVFrame);
            Assert.Equal(4, read.NumControlPoints);

            spline.DisplayCVFrame = false;
            var again = new MemoryStream();
            DwgWriter.Write(db, again, "AC1032");
            Assert.False(Only(DxfDatabase.Open(new MemoryStream(DwgReader.ToDxf(again.ToArray())))).DisplayCVFrame);
        }
    }
}
