using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// A DXF with no CLASSES section, as a drawing made by another program may come, holds records of the types that need a
    /// class in a DWG: the writer lists the classes of a table, a picture and a wipeout itself, and writes them, where it left
    /// them out.
    /// </summary>
    public class DwgWriterDrawingWithoutClassesTests
    {
        /// <summary>
        /// The text of a drawing of R2018 of a line, a table of 3 rows by 2 columns, a picture of 4 by 3 pixels and a wipeout of
        /// a triangle, with its CLASSES section taken out.
        /// </summary>
        private static string WithoutClasses()
        {
            var db = new DxfDatabase("AC1032");
            db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));
            db.ModelSpace.AppendEntity(new DxfTable(new GeoPoint3(0, 0, 0), 3, 2, 8.0, 30.0));
            DxfRasterImageDef definition = new DxfRasterImageDef(@"C:\pictures\px43.png", new GeoVector2(4, 3));
            DxfRasterImageDef.CreateImageDictionary(db).SetAt("px43", definition);
            db.ModelSpace.AppendEntity(new DxfRasterImage(definition));
            var wipeout = new DxfWipeout();
            wipeout.SetFrom(
                new[]
                {
                    new GeoPoint2(-30, -10),
                    new GeoPoint2(10, -10),
                    new GeoPoint2(10, 20),
                    new GeoPoint2(-30, -10),
                },
                new GeoVector3(0, 0, 1)
            );
            db.ModelSpace.AppendEntity(wipeout);
            string text = db.ToText().Replace("\r\n", "\n");
            int start = text.IndexOf("  0\nSECTION\n  2\nCLASSES\n", StringComparison.Ordinal);
            Assert.True(start >= 0);
            int end = text.IndexOf("  0\nENDSEC\n", start, StringComparison.Ordinal) + "  0\nENDSEC\n".Length;
            return text.Remove(start, end - start);
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void ATableAPictureAndAWipeout_OfADrawingWithNoClasses_AreWrittenAndReadBack(string version)
        {
            string text = WithoutClasses();
            Assert.DoesNotContain("  2\nCLASSES\n", text);

            byte[] dwg = DwgWriter.ToDwg(text, version, out IDictionary<string, int> leftOut);

            Assert.Empty(leftOut);
            string[] types = DwgAnswerKey.Parse(DwgReader.ToDxf(dwg)).Select(r => r.Type).ToArray();
            Assert.Contains("ACAD_TABLE", types);
            Assert.Contains("IMAGE", types);
            Assert.Contains("IMAGEDEF", types);
            Assert.Contains("WIPEOUT", types);
            Assert.Contains("RASTERVARIABLES", types);
            Assert.Contains("WIPEOUTVARIABLES", types);
        }
    }
}
