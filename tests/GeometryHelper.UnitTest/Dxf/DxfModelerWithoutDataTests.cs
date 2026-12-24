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
    /// AutoCAD 2021 throws away the file holding it, and leaves off its own DXF of R2000 or R2010 where it comes to one.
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

        /// <summary>
        /// AutoCAD 2021 gives some of its empty solids, saved in R2018, ACIS data of a head alone, with no body. It opens them in
        /// R2018, but throws away a DXF of R2004 to R2010 with one ("No ShapeManager body was read") and refuses a DWG of R2000.
        /// </summary>
        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        public void DataOfAHeadAlone_IsLeftOutOfAnOlderVersion_AndSaid(string version)
        {
            DxfDatabase later = OfAHeadAlone();
            var stream = new MemoryStream();

            IReadOnlyList<string> said = later.Save(stream, version);

            string text = Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n");
            Assert.DoesNotContain("AcDbModelerGeometry", text, StringComparison.Ordinal);
            Assert.Contains(said, s => s.Contains(version) && s.Contains("3DSOLID 1"));
            Assert.Single(DxfDatabase.Parse(text).ModelSpace);

            string dwg = Encoding.UTF8.GetString(
                GeometryHelper.Dwg.DwgReader.ToDxf(GeometryHelper.Dwg.DwgWriter.ToDwg(later.ToText(), version))
            );
            Assert.Single(DxfDatabase.Parse(dwg).ModelSpace);
        }

        [Theory]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void DataOfAHeadAlone_StaysFromR2013(string version)
        {
            var stream = new MemoryStream();

            OfAHeadAlone().Save(stream, version);

            Assert.Equal(2, DxfDatabase.Parse(Encoding.UTF8.GetString(stream.ToArray())).ModelSpace.Count());
        }

        // A line beside a solid whose data is the head of the modeler's data and no body, in R2018 as AutoCAD keeps it.
        private static DxfDatabase OfAHeadAlone()
        {
            string[] head =
            {
                "21500 1 1 24 ",
                "16 Autodesk AutoCAD 19 ASM 226.0.0.5600 NT 0  ",
                "25.399999999999999 9.9999999999999995e-07 1e-10 ",
                "asmheader $-1 -1 @12 226.0.0.5600 #",
            };
            var made = new StringBuilder(
                "  0\n3DSOLID\n  5\n900\n100\nAcDbEntity\n  8\n0\n100\nAcDbModelerGeometry\n 70\n1\n"
            );

            foreach (KeyValuePair<int, string> group in DxfUnknownEntity.SatGroups(head))
            {
                made.Append(group.Key).Append('\n').Append(group.Value).Append('\n');
            }

            made.Append("100\nAcDb3dSolid\n350\n0\n");
            var db = new DxfDatabase("AC1024");
            db.ModelSpace.AppendEntity(
                new DxfLine(
                    new GeometryHelper.Geometry.GeoPoint3(0, 0, 0),
                    new GeometryHelper.Geometry.GeoPoint3(10, 10, 0)
                )
            );
            string text = db.ToText().Replace("\r\n", "\n");
            int at = text.IndexOf("  0\nLINE\n", StringComparison.Ordinal);
            var stream = new MemoryStream();
            DxfDatabase.Parse(text.Insert(at, made.ToString())).Save(stream, "AC1032");
            string later = Encoding.UTF8.GetString(stream.ToArray());
            Assert.Contains("ACDSDATA", later, StringComparison.Ordinal);
            return DxfDatabase.Parse(later);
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
