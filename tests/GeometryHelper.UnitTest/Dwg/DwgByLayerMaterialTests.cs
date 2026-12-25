using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>An entity of the ByLayer material names none in the DXF of a DWG, as AutoCAD 2021 lists none.</summary>
    public class DwgByLayerMaterialTests
    {
        [Fact]
        public void AHandleOfTheByLayerMaterial_GivesNoGroup347()
        {
            // A drawing of AutoCAD 2021, which has the materials.
            DxfDatabase db = DxfDatabase.Parse(System.Text.Encoding.UTF8.GetString(DwgAnswerKey.Key("trows_AC1032")));
            db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));
            string text = db.ToText().Replace("\r\n", "\n");
            string material = Regex
                .Match(text, @"\n  0\nMATERIAL\n  5\n([0-9A-F]+)\n(?:(?!\n  0\n)[\s\S])*?\n  1\nByLayer\n")
                .Groups[1]
                .Value;
            Assert.NotEqual("", material);
            text = Regex.Replace(text, @"(\n  0\nLINE\n(?:(?!\n  8\n)[\s\S])*)", "$1\n347\n" + material);
            var stream = new MemoryStream();
            DwgWriter.Write(DxfDatabase.Parse(text), stream, "AC1032");

            string read = System.Text.Encoding.UTF8.GetString(DwgReader.ToDxf(stream.ToArray()));

            List<DwgAnswerKey.Record> lines = DwgAnswerKey
                .Parse(System.Text.Encoding.UTF8.GetBytes(read))
                .Where(r => r.Type == "LINE")
                .ToList();
            Assert.NotEmpty(lines);
            Assert.All(lines, line => Assert.DoesNotContain(line.Groups, group => group.Key == 347));
        }
    }
}
