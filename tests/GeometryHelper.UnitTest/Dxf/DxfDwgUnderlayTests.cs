using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>DWF and DGN underlays through a DWG, which holds them as it holds PDF underlays.</summary>
    public class DxfDwgUnderlayTests
    {
        // A DXF of one underlay of a kind, made of a PDF underlay by its names, as AutoCAD 2021 opens it.
        private static DxfDatabase Underlay(string kind)
        {
            var db = new DxfDatabase("AC1032");
            var definition = new DxfPdfDefinition("C:\\plans\\sheet." + kind.ToLowerInvariant(), "1");
            DxfPdfDefinition.CreatePdfDictionary(db).SetAt("a", definition);
            db.ModelSpace.AppendEntity(new DxfPdfUnderlay(definition) { Position = new GeoPoint3(10, 20, 0) });
            string upper = kind.ToUpperInvariant();
            return DxfDatabase.Parse(
                db.ToText()
                    .Replace("PDFUNDERLAY", upper + "UNDERLAY")
                    .Replace("PDFDEFINITION", upper + "DEFINITION")
                    .Replace("AcDbPdfReference", "AcDb" + kind + "Reference")
                    .Replace("AcDbPdfDefinition", "AcDb" + kind + "Definition")
                    .Replace("ACAD_PDFDEFINITIONS", "ACAD_" + upper + "DEFINITIONS")
            );
        }

        [Theory]
        [InlineData("Dwf", "AC1015")]
        [InlineData("Dwf", "AC1032")]
        [InlineData("Dgn", "AC1024")]
        public void AnUnderlayWrittenIntoADwg_IsReadBack(string kind, string version)
        {
            using (var written = new MemoryStream())
            {
                DwgWriter.Write(Underlay(kind), written, version);
                written.Position = 0;
                DxfDatabase read = DwgReader.Open(written);
                string text = read.ToText();
                Assert.Empty(read.UnreadEntityCounts);
                Assert.Single(read.ModelSpace.Cast<DxfEntity>());
                Assert.Contains(kind.ToUpperInvariant() + "UNDERLAY", text);
                Assert.Contains("C:\\plans\\sheet." + kind.ToLowerInvariant(), text);
            }
        }

        [Theory]
        [InlineData("Dwf")]
        [InlineData("Dgn")]
        public void AnUnderlayInsertedFromAnotherDrawing_IsListedAndWrittenIntoADwg(string kind)
        {
            var db = new DxfDatabase("AC1032");
            db.Insert(GeoTransform3.Identity, Underlay(kind), false);

            using (var written = new MemoryStream())
            {
                DwgWriter.Write(db, written, "AC1032");
                written.Position = 0;
                Assert.Single(DwgReader.Open(written).ModelSpace.Cast<DxfEntity>());
            }
        }
    }
}
