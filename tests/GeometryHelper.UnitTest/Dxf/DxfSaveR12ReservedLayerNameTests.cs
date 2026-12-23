using System.IO;
using System.Text;
using GeometryHelper;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A layer whose name starts with * in a drawing saved as R12 (AC1009), which takes such a name of an anonymous block alone:
    /// <c>*ADSK_SYSTEM_LIGHTS</c>, the layer of a drawing with lights, is written <c>_ADSK_SYSTEM_LIGHTS</c>.
    /// </summary>
    public class DxfSaveR12ReservedLayerNameTests
    {
        [Fact]
        public void ALayerNamedWithAStarFirst_IsRenamed_AndItsEntitiesFollow()
        {
            // No one can give a layer such a name; it comes with a drawing read.
            var drawing = new DxfDatabase("AC1032");
            drawing.LayerTable.Add(new DxfLayerTableRecord { Name = "LIGHTS_HERE" });
            drawing.ModelSpace.AppendEntity(
                new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(9, 0, 0)) { Layer = "LIGHTS_HERE" }
            );
            DxfDatabase database = DxfDatabase.Parse(drawing.ToText().Replace("LIGHTS_HERE", "*ADSK_SYSTEM_LIGHTS"));

            string text;

            using (var stream = new MemoryStream())
            {
                database.Save(stream, "AC1009");
                text = Encoding.GetEncoding(1252).GetString(stream.ToArray());
            }

            DxfDatabase read = DxfDatabase.Parse(text);

            Assert.DoesNotContain("*ADSK_SYSTEM_LIGHTS", text);
            Assert.Contains(read.LayerTable, layer => layer.Name == "_ADSK_SYSTEM_LIGHTS");
            Assert.Equal("_ADSK_SYSTEM_LIGHTS", Assert.Single(read.ModelSpace).Layer);
        }
    }
}
