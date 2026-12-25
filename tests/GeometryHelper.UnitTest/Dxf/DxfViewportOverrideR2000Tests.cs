using System.IO;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A true colour and a transparency of a layer in one viewport of a drawing of R2000 that was never a DWG: AutoCAD 2021
    /// keeps them in the XRECORDs of the layer's extension dictionary, in its DXF of 2000 too (420 of -1039480802 for
    /// 10, 200, 30, 440 of 33554585 for 60 per cent clear). Both were refused.
    /// </summary>
    public class DxfViewportOverrideR2000Tests
    {
        private static DxfDatabase R2000() =>
            DxfDatabase.Parse(TextOf(Saved(DxfDatabase.Parse(DxfObjectsEzdxfDrawings.R2018), "AC1015")));

        private static byte[] Saved(DxfDatabase db, string version)
        {
            using (var stream = new MemoryStream())
            {
                db.Save(stream, version);
                return stream.ToArray();
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheOverridesAreTaken_AndKeptByASaveAsDxfOrDwg(bool dwg)
        {
            DxfDatabase db = R2000();
            DxfLayerViewportProperties look = db.LayerTable["hidden"]
                .GetViewportOverrides(ByHandle<DxfViewport>(db, "40"));

            look.Color = DxfColor.FromRgb(10, 200, 30);
            look.Transparency = new DxfTransparency(153);

            Assert.Equal("AC1015", db.Version);
            DxfDatabase again;

            if (dwg)
            {
                again = DwgReader.Open(new MemoryStream(DwgWriter.ToDwg(db, "AC1015")));
            }
            else
            {
                again = DxfDatabase.Parse(db.ToText());
            }

            DxfLayerViewportProperties back = again
                .LayerTable["hidden"]
                .GetViewportOverrides(ByHandle<DxfViewport>(again, "40"));
            Assert.Equal(0x0AC81E, back.Color.ColorValue);
            Assert.Equal(153, back.Transparency.Alpha);
        }

        [Fact]
        public void ALayersOwnTrueColour_IsStillRefused()
        {
            DxfDatabase db = R2000();

            Assert.Throws<System.InvalidOperationException>(() =>
                db.LayerTable["hidden"].Color = DxfColor.FromRgb(10, 200, 30)
            );
        }
    }
}
