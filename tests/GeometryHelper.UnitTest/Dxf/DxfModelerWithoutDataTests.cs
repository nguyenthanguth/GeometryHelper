using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A 3DSOLID, BODY or REGION with no ACIS data, as an <c>entmake</c> of the marker alone makes one, is left out of a DXF:
    /// AutoCAD 2021 throws away the file holding it, its own DXF of R2000 and R2010 among them.
    /// </summary>
    public class DxfModelerWithoutDataTests
    {
        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void SavedInAVersion_TheEmptyModelerIsLeftOut_AndSaid(string version)
        {
            DxfDatabase db = Drawing();
            var stream = new MemoryStream();

            IReadOnlyList<string> said = db.Save(stream, version);

            string text = Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n");
            Assert.DoesNotContain("AcDbModelerGeometry", text, StringComparison.Ordinal);
            Assert.Contains(said, s => s.Contains("3DSOLID 1") && s.Contains("BODY 1") && s.Contains("REGION 1"));
            Assert.Single(DxfDatabase.Parse(text).ModelSpace);
            Assert.Equal(4, db.ModelSpace.Count());
        }

        [Fact]
        public void SavedAsItStands_TheEmptyModelerIsLeftOut()
        {
            DxfDatabase db = Drawing();
            var stream = new MemoryStream();

            db.Save(stream);

            Assert.DoesNotContain(
                "AcDbModelerGeometry",
                Encoding.UTF8.GetString(stream.ToArray()),
                StringComparison.Ordinal
            );
        }

        // A line beside a solid, a body and a region of the marker alone.
        private static DxfDatabase Drawing()
        {
            var db = new DxfDatabase("AC1032");
            db.ModelSpace.AppendEntity(
                new DxfLine(
                    new GeometryHelper.Geometry.GeoPoint3(0, 0, 0),
                    new GeometryHelper.Geometry.GeoPoint3(10, 10, 0)
                )
            );
            var made = new StringBuilder();
            string[] types = { "3DSOLID", "BODY", "REGION" };

            for (int i = 0; i < types.Length; i++)
            {
                made.Append("  0\n" + types[i] + "\n  5\n" + (0x900 + i).ToString("X") + "\n100\nAcDbEntity\n  8\n0\n")
                    .Append("100\nAcDbModelerGeometry\n");
            }

            string text = db.ToText().Replace("\r\n", "\n");
            int at = text.IndexOf("  0\nLINE\n", StringComparison.Ordinal);
            return DxfDatabase.Parse(text.Insert(at, made.ToString()));
        }
    }
}
