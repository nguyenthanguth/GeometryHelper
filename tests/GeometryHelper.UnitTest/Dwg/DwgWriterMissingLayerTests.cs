using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// A drawing whose entities name a layer its LAYER table has not, as a DXF of another program may: the DWG written of it
    /// has the layer, as AutoCAD 2021 makes it reading the DXF, where the entities were left with no layer (AUDIT: "Invalid
    /// layer eNullObjectId").
    /// </summary>
    public class DwgWriterMissingLayerTests
    {
        [Fact]
        public void ALayerTheTableHasNot_IsMade()
        {
            DxfDatabase db = DxfDatabase.Parse(GeometryHelper.UnitTest.Dxf.DxfDimensionDrawings.R2018);
            string[] named = db.ModelSpace.Select(e => e.Layer).ToArray();
            Assert.Contains("DIMS", named);
            Assert.False(db.LayerTable.Has("DIMS"));
            var stream = new MemoryStream();

            DwgWriter.Write(db, stream);

            stream.Position = 0;
            DxfDatabase back = DwgReader.Open(stream);
            Assert.Equal(named, back.ModelSpace.Select(e => e.Layer).ToArray());
            Assert.True(back.LayerTable.Has("DIMS"));
            Assert.True(back.LayerTable.Has("TABLES"));
        }
    }
}
