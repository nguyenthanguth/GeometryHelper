using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Enums;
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
            int sfAt = xclipDxf.LastIndexOf("AcDbSpatialFilter\r\n", StringComparison.Ordinal);
            Assert.True(sfAt > 0);
            int pos = sfAt + "AcDbSpatialFilter\r\n".Length;
            var sfBase = new StringBuilder("AcDbSpatialFilter\r\n");

            while (pos < xclipDxf.Length)
            {
                int codeEnd = xclipDxf.IndexOf("\r\n", pos, StringComparison.Ordinal);
                Assert.True(codeEnd > pos);
                string code = xclipDxf.Substring(pos, codeEnd - pos).Trim();
                if (code == "0")
                {
                    break;
                }

                int valStart = codeEnd + 2;
                int valEnd = xclipDxf.IndexOf("\r\n", valStart, StringComparison.Ordinal);
                Assert.True(valEnd >= valStart);
                string val = xclipDxf.Substring(valStart, valEnd - valStart);
                pos = valEnd + 2;

                if (code == "40" || code == "41" || code == "72" || code == "73")
                {
                    continue;
                }

                sfBase.Append(code).Append("\r\n").Append(val).Append("\r\n");
            }

            int sfEnd = pos;
            string xclipMod =
                xclipDxf.Substring(0, sfAt)
                + sfBase
                + "72\r\n1\r\n40\r\n10.5\r\n73\r\n0\r\n"
                + xclipDxf.Substring(sfEnd);
            byte[] xclipOut = DwgWriter.ToDwg(xclipMod, "AC1032");
            List<DwgAnswerKey.Record> sfRecords = DwgAnswerKey.Parse(DwgReader.ToDxf(xclipOut));
            DwgAnswerKey.Record sf = sfRecords.Last(r => r.Type == "SPATIAL_FILTER");
            List<string> forties = sf.Groups.Where(g => g.Key == 40).Select(g => g.Value).ToList();
            // First 40 is front clip 10.5; the 24 matrix entries after it must NOT contain 10.5!
            Assert.Equal("10.5", forties[0]);
            Assert.DoesNotContain("10.5", forties.Skip(1));

            // (2b) SPATIAL_FILTER with back clip 73=1 given as group 40=25.5 and no matrices must read 25.5 as back clip
            // (group 41 on readback) and must NOT leak 25.5 into matrix 2.
            string xclipBackMod =
                xclipDxf.Substring(0, sfAt)
                + sfBase
                + "72\r\n0\r\n73\r\n1\r\n40\r\n25.5\r\n"
                + xclipDxf.Substring(sfEnd);
            byte[] xclipBackOut = DwgWriter.ToDwg(xclipBackMod, "AC1032");
            List<DwgAnswerKey.Record> sfBackRecords = DwgAnswerKey.Parse(DwgReader.ToDxf(xclipBackOut));
            DwgAnswerKey.Record sfBack = sfBackRecords.Last(r => r.Type == "SPATIAL_FILTER");
            Assert.Contains(sfBack.Groups, g => g.Key == 41 && g.Value == "25.5");
            Assert.DoesNotContain(sfBack.Groups, g => g.Key == 40 && g.Value == "25.5");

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

        [Fact]
        public void Row61_DwgHandleSetAndDwgDxfWriter_GuardCapacityOverflowAndSupportUint()
        {
            // (1) DwgHandleSet(0x20000001) previously looped forever when doubling size overflowed int32.
            Exception caught = null;
            var thread = new Thread(() =>
            {
                try
                {
                    _ = new DwgHandleSet(0x20000001);
                }
                catch (Exception ex)
                {
                    caught = ex;
                }
            })
            {
                IsBackground = true,
            };
            thread.Start();
            Assert.True(thread.Join(500), "DwgHandleSet(0x20000001) hung in an infinite loop.");
            Assert.IsType<ArgumentOutOfRangeException>(caught);

            // (2) DwgDxfWriter.WriteValue must accept uint (matching DwgObject.Add(int, uint)).
            var dxfWriter = new DwgDxfWriter();
            dxfWriter.WriteValue(90, 42u);
            string written = Encoding.ASCII.GetString(dxfWriter.ToArray());
            Assert.Contains("90\r\n42\r\n", written);

            // (3) DwgDxfWriter.WriteChunks with size < 4 on a 4-byte UTF-8 character must terminate.
            bool chunksDone = false;
            var chunkThread = new Thread(() =>
            {
                var w = new DwgDxfWriter();
                w.WriteChunks(3, 1, Encoding.UTF8.GetBytes("\U0001F600"), 2, false, true);
                chunksDone = w.ToArray().Length > 0;
            })
            {
                IsBackground = true,
            };
            chunkThread.Start();
            Assert.True(chunkThread.Join(500), "DwgDxfWriter.WriteChunks hung with size < 4.");
            Assert.True(chunksDone);
        }

        [Fact]
        public void Row48Nit_OverlongCounts_LogWarningInsteadOfSilentTruncation()
        {
            var warnings = new List<string>();
            Action<GeometryHelperLogLevel, string, Exception> prevWriter = GeometryHelperLog.Writer;
            bool prevEnable = GeometryHelperLog.Enable;
            GeometryHelperLog.Enable = true;
            GeometryHelperLog.Writer = (level, message, _) =>
            {
                if (level == GeometryHelperLogLevel.Warn)
                {
                    warnings.Add(message);
                }
            };

            try
            {
                var db = new DxfDatabase("AC1032");
                db.LinetypeTable.Add(new DxfLinetypeTableRecord { Name = "WarnDashes" });
                var dashes = new StringBuilder();
                for (int i = 0; i < 256; i++)
                {
                    dashes.Append("49\r\n0.5\r\n74\r\n0\r\n");
                }

                string dxf = ReplaceFirst(
                    db.ToText(),
                    @"(2\r?\nWarnDashes\r?\n.*?\s*73\r?\n\s*)0(\r?\n\s*40\r?\n0(\.0)?\r?\n)",
                    "${1}256${2}" + dashes
                );
                _ = DwgWriter.ToDwg(dxf, "AC1032");

                Assert.Contains(warnings, w => w.Contains("LTYPE") && w.Contains("255"));
            }
            finally
            {
                GeometryHelperLog.Writer = prevWriter;
                GeometryHelperLog.Enable = prevEnable;
            }
        }
    }
}
