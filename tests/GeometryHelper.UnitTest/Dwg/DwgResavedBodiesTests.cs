using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// Bodies AutoCAD 2021 writes once a drawing lowered to an older version is saved by it as R2018 again, each with a form
    /// the older text takes and that was left out of it: a curve carried on past its ends, a surface turned about an axis
    /// with no spline of its own and periodic one way, and a tolerant coedge's curve that another record names.
    /// </summary>
    public class DwgResavedBodiesTests
    {
        [Theory]
        [InlineData("resavedcurves_AC1032", "AC1015")]
        [InlineData("resavedcurves_AC1032", "AC1018")]
        [InlineData("resavedcurves_AC1032", "AC1024")]
        [InlineData("resavedcoedges_AC1032", "AC1015")]
        [InlineData("resavedcoedges_AC1032", "AC1018")]
        [InlineData("resavedcoedges_AC1032", "AC1024")]
        [InlineData("resavedturned_AC1032", "AC1018")]
        [InlineData("resavedturned_AC1032", "AC1024")]
        public void EverySolidAutoCadSavedAgain_IsInADwgOfAnOlderVersion(string drawing, string version)
        {
            DxfDatabase database = DxfDatabase.Open(new MemoryStream(DwgAnswerKey.Key(drawing), false));
            int solids = database.ModelSpace.Count(entity => entity.DxfName == "3DSOLID");
            var written = new MemoryStream();

            DwgWriter.Write(database, written, version);

            written.Position = 0;
            Assert.True(solids > 0);
            Assert.Equal(solids, DwgReader.Open(written).ModelSpace.Count(entity => entity.DxfName == "3DSOLID"));
        }
    }
}
