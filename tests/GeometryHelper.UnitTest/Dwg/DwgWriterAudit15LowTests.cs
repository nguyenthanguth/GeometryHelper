using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// Regression tests for the LOW (size S) writer-side findings of audit15 (#55, #58, #60).
    /// </summary>
    public class DwgWriterAudit15LowTests
    {
        private static readonly Tolerance Tol = new Tolerance(1E-6, 1E-6);

        private static string ReplaceFirst(string text, string pattern, string replacement)
        {
            var regex = new Regex(pattern, RegexOptions.Singleline);
            string result = regex.Replace(text, replacement, 1);
            Assert.NotEqual(text, result);
            return result;
        }

        [Fact]
        public void Row55_DwgContainerWriter21_Coding1UnalignedLengthMultipleOf8Blocks_DoesNotOverflowParityBuffer()
        {
            // Coding=1 with plain.Length=1759, pageSize=1024 => section.PageSize=1759, aligned=1760, blocks=8.
            // Previously allocated 1759 + 32 = 1791 bytes, then wrote 4 parity bytes at 1760 + 28 = 1788..1791 (needs 1792) -> ArgumentException.
            var writer = new DwgContainerWriter21(30);
            writer.Add("AcDb:Preview", new byte[1759], 1024, 1);
            writer.Add("AcDb:Header", new byte[64], 0x800, 4);
            writer.Add("AcDb:Classes", new byte[64], DwgContainerWriter21.LargePage, 4);
            writer.Add("AcDb:Handles", new byte[16], DwgContainerWriter21.LargePage, 4);
            writer.Add("AcDb:AcDbObjects", new byte[64], DwgContainerWriter21.LargePage, 4);

            byte[] dwg = writer.ToArray();
            Assert.True(dwg.Length > 1759);
        }

        [Fact]
        public void Row58_ThreeVertexSolid_SpatialFilterFrontClip_LayerMinColor_AndNoneColor257_WriteValidData()
        {
            // (1) 3-vertex SOLID missing 13/23 must repeat vertex 3 (12/22), not default to (0, 0).
            var dbSolid = new DxfDatabase("AC1032");
            var solid = new DxfSolid(
                new GeoPoint3(10, 10, 0),
                new GeoPoint3(20, 10, 0),
                new GeoPoint3(15, 20, 0),
                new GeoPoint3(15, 20, 0)
            );
            dbSolid.ModelSpace.AppendEntity(solid);
            // Strip groups 13, 23, 33 from the SOLID DXF so it is a 3-vertex SOLID.
            string dxfSolid = Regex.Replace(
                dbSolid.ToText(),
                @"(?m)^\s*13\r?\n[^\r\n]+\r?\n\s*23\r?\n[^\r\n]+\r?\n\s*33\r?\n[^\r\n]+\r?\n",
                string.Empty
            );
            byte[] dwgSolid = DwgWriter.ToDwg(dxfSolid, "AC1032");
            DxfDatabase afterSolid = DwgReader.Open(new MemoryStream(dwgSolid, false));
            DxfSolid readSolid = Assert.Single(afterSolid.ModelSpace.OfType<DxfSolid>());
            Assert.True(new GeoPoint3(15, 20, 0).IsEqualTo(readSolid.GetPointAt(3), Tol));

            // (2) SPATIAL_FILTER with front clip 72=1, 40=10.5 and no matrices must not leak 10.5 into matrix 2.
            byte[] xclipDwg = DwgAnswerKey.Dwg("xclip_AC1032");
            string xclipDxf = Encoding.UTF8.GetString(DwgReader.ToDxf(xclipDwg));
            // Strip all 40 groups inside AcDbSpatialFilter and set 72=1, 40=10.5 alone.
            int sfAt = xclipDxf.LastIndexOf("AcDbSpatialFilter", StringComparison.Ordinal);
            Assert.True(sfAt > 0);
            int sfEnd = xclipDxf.IndexOf("\r\n0\r\n", sfAt, StringComparison.Ordinal);
            string sfPart = xclipDxf.Substring(sfAt, sfEnd - sfAt);
            sfPart = Regex.Replace(sfPart, @"(?m)^(40|72)\r?\n[^\r\n]+\r?\n", string.Empty);
            sfPart = ReplaceFirst(sfPart, @"(\r?\n71\r?\n\d+\r?\n)", "${1}72\r\n1\r\n40\r\n10.5\r\n");
            string xclipMod = xclipDxf.Substring(0, sfAt) + sfPart + xclipDxf.Substring(sfEnd);
            byte[] xclipOut = DwgWriter.ToDwg(xclipMod, "AC1032");
            List<DwgAnswerKey.Record> sfRecords = DwgAnswerKey.Parse(DwgReader.ToDxf(xclipOut));
            DwgAnswerKey.Record sf = sfRecords.Last(r => r.Type == "SPATIAL_FILTER");
            List<string> forties = sf.Groups.Where(g => g.Key == 40).Select(g => g.Value).ToList();
            // First 40 is front clip 10.5; the 24 matrix entries after it must NOT contain 10.5!
            Assert.Equal("10.5", forties[0]);
            Assert.DoesNotContain("10.5", forties.Skip(1));

            // (3) LAYER with color 62 = int.MinValue (-2147483648) must not throw OverflowException on Math.Abs.
            var dbLayer = new DxfDatabase("AC1032");
            string dxfLayer = ReplaceFirst(
                dbLayer.ToText(),
                @"(100\r?\nAcDbLayerTableRecord\r?\n\s*2\r?\n0\r?\n.*?\s*62\r?\n)\s*7\r?\n",
                "${1}-2147483648\r\n"
            );
            byte[] dwgLayer = DwgWriter.ToDwg(dxfLayer, "AC1032");
            Assert.NotNull(DwgContainer.Read(dwgLayer));

            // (4) WriteColour with index 257 (None) must encode 0xC8000000 (None), not 0xC3000001 (Red).
            var dbNone = new DxfDatabase("AC1032");
            string dxfNone = ReplaceFirst(
                dbNone.ToText(),
                @"(100\r?\nAcDbLayerTableRecord\r?\n\s*2\r?\n0\r?\n.*?\s*62\r?\n)\s*7\r?\n",
                "${1}257\r\n"
            );
            byte[] dwgNone = DwgWriter.ToDwg(dxfNone, "AC1032");
            List<DwgAnswerKey.Record> noneRecs = DwgAnswerKey.Parse(DwgReader.ToDxf(dwgNone));
            DwgAnswerKey.Record layer0 = noneRecs.First(r =>
                r.Type == "LAYER" && r.Groups.Any(g => g.Key == 2 && g.Value == "0")
            );
            Assert.DoesNotContain(layer0.Groups, g => g.Key == 62 && g.Value == "1");
        }

        [Fact]
        public void Row60_DwgFileWriter_JulianRoundingAtMidnightAndOutOfRange_AreClampedCleanly()
        {
            System.Reflection.MethodInfo julian = typeof(DwgFileWriter).GetMethod(
                "Julian",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic
            );
            Assert.NotNull(julian);

            // (1) 2459000.9999999995 rounds ms to 86400000 -> must carry over to (2459001, 0).
            var argsMid = new object[] { "2459000.9999999995", 0, 0 };
            julian.Invoke(null, argsMid);
            Assert.Equal(2459001, (int)argsMid[1]);
            Assert.Equal(0, (int)argsMid[2]);

            // (2) 1E+30 must not overflow (int)Math.Floor to int.MinValue.
            var argsInf = new object[] { "1E+30", 0, 0 };
            julian.Invoke(null, argsInf);
            Assert.InRange((int)argsInf[1], 0, int.MaxValue);
            Assert.InRange((int)argsInf[2], 0, 86399999);
        }
    }
}
