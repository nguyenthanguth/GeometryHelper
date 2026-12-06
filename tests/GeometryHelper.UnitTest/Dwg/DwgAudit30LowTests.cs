using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// Regression tests for the LOW-severity (size S) Dwg/ findings of audit30 (rows 50-55).
    /// </summary>
    public class DwgAudit30LowTests
    {
        private static string InsertBeforeSectionEnd(string dxf, string sectionName, string block)
        {
            var lines = new List<string>(dxf.Replace("\r\n", "\n").Split('\n'));
            int sec = -1;

            for (int i = 0; i + 1 < lines.Count; i += 2)
            {
                if (lines[i].Trim() == "2" && lines[i + 1].Trim() == sectionName)
                {
                    sec = i;
                    break;
                }
            }

            Assert.True(sec >= 0);

            for (int i = sec + 2; i + 1 < lines.Count; i += 2)
            {
                if (lines[i].Trim() == "0" && lines[i + 1].Trim() == "ENDSEC")
                {
                    lines.InsertRange(i, block.Replace("\r\n", "\n").Split('\n'));
                    break;
                }
            }

            return string.Join("\n", lines);
        }

        [Fact]
        public void Row50_DwgPreviewImageWithTrailingPadding_LocatesEndSentinelByOverallSize()
        {
            byte[] bitmap = new byte[64];
            BitConverter.GetBytes(40).CopyTo(bitmap, 0);
            bitmap[63] = 0x5A;

            byte[] block = DwgPreview.Build(bitmap, 0x120);
            Assert.Equal(bitmap, DwgPreview.Image(block));

            // Pad the preview block with 24 zero bytes as a page-aligned R2004+/R2007 AcDb:Preview section may have.
            var padded = new byte[block.Length + 24];
            Buffer.BlockCopy(block, 0, padded, 0, block.Length);

            Assert.Equal(bitmap, DwgPreview.Image(padded));
        }

        [Fact]
        public void Row51_MixedCaseClassNames_AreCountedAndNotDuplicated()
        {
            var db = new DxfDatabase("AC1032");
            string dxf = db.ToText();

            // Register mixed-case "DictionaryVar" and "MultiLeader" in CLASSES, plus 1 DICTIONARYVAR and 1 MULTILEADER.
            dxf = InsertBeforeSectionEnd(
                dxf,
                "CLASSES",
                string.Join(
                    "\n",
                    new[]
                    {
                        "0",
                        "CLASS",
                        "1",
                        "DictionaryVar",
                        "2",
                        "AcDbDictionaryVar",
                        "3",
                        "ObjectDBX Classes",
                        "90",
                        "0",
                        "91",
                        "0",
                        "280",
                        "0",
                        "281",
                        "0",
                        "0",
                        "CLASS",
                        "1",
                        "MultiLeader",
                        "2",
                        "AcDbMLeader",
                        "3",
                        "ACDB_MLEADER_CLASS",
                        "90",
                        "1025",
                        "91",
                        "0",
                        "280",
                        "0",
                        "281",
                        "1",
                    }
                )
            );
            dxf = InsertBeforeSectionEnd(
                dxf,
                "OBJECTS",
                "0\nDICTIONARYVAR\n5\n7D51\n330\nC\n100\nDictionaryVariables\n280\n0\n1\nVALUE"
            );
            dxf = InsertBeforeSectionEnd(
                dxf,
                "ENTITIES",
                "0\nMULTILEADER\n5\n7D52\n100\nAcDbEntity\n8\n0\n100\nAcDbMLeader\n300\nCONTEXT_DATA{\n301\n}"
            );

            byte[] dwg = DwgWriter.ToDwg(dxf, "AC1032");
            DwgContainer container = DwgContainer.Read(dwg);
            List<DwgClass> classes = DwgClass.ReadAll(container.Classes, container.Version);

            DwgClass dictVarClass = classes.Single(c =>
                string.Equals(Encoding.ASCII.GetString(c.DxfName), "DictionaryVar", StringComparison.OrdinalIgnoreCase)
            );
            Assert.True(dictVarClass.Count >= 1, $"Expected DictionaryVar count >= 1, got {dictVarClass.Count}.");

            List<DwgClass> mlClasses = classes
                .Where(c =>
                    string.Equals(
                        Encoding.ASCII.GetString(c.DxfName),
                        "MULTILEADER",
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                .ToList();
            Assert.Single(mlClasses);
            Assert.Equal(1, mlClasses[0].Count);
        }

        [Fact]
        public void Row52_TemplateDescriptionTruncatedAtSurrogateBoundary_DoesNotLeaveLoneHighSurrogate()
        {
            var db = new DxfDatabase("AC1032");
            string description = new string('a', ushort.MaxValue - 2) + "\U0001F600";

            byte[] dwg = DwgWriter.ToDwg(db.ToText(), "AC1032", out IDictionary<string, int> _, null, description);
            DwgContainer container = DwgContainer.Read(dwg);

            Assert.Equal(ushort.MaxValue - 2, container.TemplateDescription.Length);
            Assert.DoesNotContain('\uFFFD', container.TemplateDescription);
        }

        [Fact]
        public void Row53_ReadMTextInR2000_ConsumesUnknownBitLeavingZeroUnreadBits()
        {
            // AutoCAD 2021's own AC1015 text.dwg has MTEXT entities with the R2000 unknown_bit (ODA 20.4.46).
            byte[] dwg = DwgAnswerKey.Dwg("text");
            DwgContainer container = DwgContainer.Read(dwg);
            List<DwgClass> classes = DwgClass.ReadAll(container.Classes, container.Version);
            var reader = new DwgObjectReader(container.Objects, classes, container.Version);
            FieldInfo dataField = typeof(DwgObjectReader).GetField(
                "_data",
                BindingFlags.Instance | BindingFlags.NonPublic
            );
            Assert.NotNull(dataField);

            int mtextCount = 0;

            foreach (KeyValuePair<ulong, long> entry in container.ObjectMap)
            {
                DwgObject obj = reader.Read(entry.Key, entry.Value);

                if (obj.Name == "MTEXT")
                {
                    mtextCount++;
                    var data = (DwgBitReader)dataField.GetValue(reader);
                    Assert.Equal(0L, data.Remaining);
                }
            }

            Assert.True(mtextCount > 0);
        }

        [Fact]
        public void Row55_Acis4EllipseCurveWithHugeMajorAxis_DoesNotProduceNaNEdgeParameters()
        {
            // Minimal ACIS 4.00 SAT containing an edge on an ellipse-curve with major = (1e155, 0, 0), normal = (0, 0, 1), ratio = 1.0.
            // Converting to R2010+ SAB triggers DwgSat.Acis4 upgrade and Range() on the ellipse-curve.
            var lines = new List<string>
            {
                "400 6 1 0",
                "16 Autodesk AutoCAD 20 ASM 226.0.0.65535 NT 0 ",
                "1 9.9999999999999995e-007 1e-010",
                "edge $-1 $1 $2 $-1 $3 forward #",
                "vertex $-1 $0 $4 #",
                "vertex $-1 $0 $5 #",
                "ellipse-curve $-1 0 0 0 0 0 1 1e155 0 0 1 I I #",
                "point $-1 1e155 0 0 #",
                "point $-1 0 1e155 0 #",
            };

            byte[] sab = DwgSat.ToSab(lines, AcisFormat.For("AC1024"), string.Empty);
            Assert.NotNull(sab);

            string upgradedSat = DwgSat.ToSat(sab);
            Assert.NotNull(upgradedSat);
            Assert.DoesNotContain("NaN", upgradedSat, StringComparison.OrdinalIgnoreCase);
            // The angle from (1e155, 0, 0) to (0, 1e155, 0) is 0 to pi/2 (~1.5707963267948966).
            Assert.Contains("1.570796326794", upgradedSat);
        }

        [Fact]
        public void Row55_Acis4OrdinaryEllipseCurve_MatchesBaseEdgeParametersBitForBit()
        {
            // Ordinary rotated ellipse (major = (7.3, 4.1, 0), normal = (0, 0, 1), ratio = 0.37) from t = -1.1 to t = 0.7:
            // unscaled base formula yields from = -1.1000000000000003 (1 ULP away from always-scaled -1.1).
            double[] major = { 7.3, 4.1, 0.0 };
            double[] minor = { -4.1 * 0.37, 7.3 * 0.37, 0.0 };
            double[] start = { 4.6632132516199123, -0.54740698168107049, 0.0 };
            double[] end = { 4.6060697356371891, 4.8758849410954062, 0.0 };

            double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
            double expectedFrom = Math.Atan2(
                Dot(start, minor) / Dot(minor, minor),
                Dot(start, major) / Dot(major, major)
            );
            double expectedTo = Math.Atan2(Dot(end, minor) / Dot(minor, minor), Dot(end, major) / Dot(major, major));

            var lines = new List<string>
            {
                "400 6 1 0",
                "16 Autodesk AutoCAD 20 ASM 226.0.0.65535 NT 0 ",
                "1 9.9999999999999995e-007 1e-010",
                "edge $-1 $1 $2 $-1 $3 forward #",
                "vertex $-1 $0 $4 #",
                "vertex $-1 $0 $5 #",
                "ellipse-curve $-1 0 0 0 0 0 1 7.3 4.1 0 0.37 I I #",
                "point $-1 4.6632132516199123 -0.54740698168107049 0 #",
                "point $-1 4.6060697356371891 4.8758849410954062 0 #",
            };

            byte[] sab = DwgSat.ToSab(lines, AcisFormat.For("AC1024"), string.Empty);
            Assert.NotNull(sab);
            string upgradedSat = DwgSat.ToSat(sab);
            Assert.NotNull(upgradedSat);

            // Parse the two edge parameters from "edge $-1 -1 $-1 $2 <from> $3 <to> $-1 $4 forward @7 unknown #".
            string edgeLine = upgradedSat
                .Replace("\r\n", "\n")
                .Split('\n')
                .Single(l => l.StartsWith("edge ", StringComparison.Ordinal));
            string[] tokens = edgeLine.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            double actualFrom = double.Parse(tokens[5], System.Globalization.CultureInfo.InvariantCulture);
            double actualTo = double.Parse(tokens[7], System.Globalization.CultureInfo.InvariantCulture);

            Assert.Equal(BitConverter.DoubleToInt64Bits(expectedFrom), BitConverter.DoubleToInt64Bits(actualFrom));
            Assert.Equal(BitConverter.DoubleToInt64Bits(expectedTo), BitConverter.DoubleToInt64Bits(actualTo));
        }

        [Fact]
        public void Row54_LeaderWithMTextAndHookLine_PreservesGroup74And75AcrossDwgRoundTrip()
        {
            // Measured in AutoCAD 2021 DXFOUT (R2000 and R2018):
            // - MTEXT (73=0), straight (72=0), last segment > 15 deg from +/-X has a hookline (75=1):
            //   - 74=0 (text on right, hook opposite +X): AutoCAD writes 74=0 and 75=1;
            //   - 74=1 (text on left, hook along +X): AutoCAD omits 74 (default 1) and writes 75=1.
            // - Angle <= 15 deg (no hookline), or splined (72=1), or non-MTEXT (73!=0): AutoCAD omits both 74 and 75.
            var db = new DxfDatabase("AC1032");

            DxfLeader AddLeader(bool withMText, bool splined, int? group74, params GeoPoint3[] vertices)
            {
                var ldr = new DxfLeader();
                ldr.IsSplined = splined;
                foreach (GeoPoint3 v in vertices)
                {
                    ldr.AppendVertex(v);
                }

                db.ModelSpace.AppendEntity(ldr);

                if (withMText)
                {
                    var mtext = new DxfMText
                    {
                        Contents = "Note",
                        Location = vertices[vertices.Length - 1],
                        TextHeight = 2.5,
                    };
                    db.ModelSpace.AppendEntity(mtext);
                    ldr.Annotation = mtext;
                }

                // Set DXF 74 as AutoCAD writes it (or omit it when null to verify default 1 in DwgObjectWriter).
                if (group74.HasValue)
                {
                    ldr.SetMade(true, group74.Value != 0, 2.5, 5.0, new GeoVector3(1, 0, 0));
                }

                return ldr;
            }

            DxfLeader rightHook = AddLeader(true, false, 0, new GeoPoint3(0, 0, 0), new GeoPoint3(10, 10, 0));
            DxfLeader leftHookOmitted74 = AddLeader(
                true,
                false,
                null,
                new GeoPoint3(100, 0, 0),
                new GeoPoint3(90, 10, 0)
            );
            DxfLeader shallowNoHook = AddLeader(true, false, 0, new GeoPoint3(0, 50, 0), new GeoPoint3(10, 52.493, 0));
            DxfLeader splinedNoHook = AddLeader(true, true, 0, new GeoPoint3(0, 80, 0), new GeoPoint3(10, 90, 0));
            DxfLeader noAnnot = AddLeader(false, false, 0, new GeoPoint3(0, 110, 0), new GeoPoint3(10, 120, 0));

            // Strip explicit 74 and 75 from leftHookOmitted74 in the DXF text, as AutoCAD's DXFOUT writes a 74=1 hookline leader.
            string dxf = db.ToText();
            int leftMarker = dxf.IndexOf("\n  5\n" + leftHookOmitted74.Handle + "\n", StringComparison.Ordinal);
            Assert.True(leftMarker >= 0);
            int leftEnd = dxf.IndexOf("\n  0\n", leftMarker, StringComparison.Ordinal);
            string leftRecord = dxf.Substring(leftMarker, leftEnd - leftMarker);
            string stripped = leftRecord
                .Replace("\n 74\n     1\n", "\n")
                .Replace("\n 74\n1\n", "\n")
                .Replace("\n 75\n     0\n", "\n")
                .Replace("\n 75\n0\n", "\n");
            Assert.NotEqual(leftRecord, stripped);
            dxf = dxf.Substring(0, leftMarker) + stripped + dxf.Substring(leftEnd);
            byte[] dwg = DwgWriter.ToDwg(dxf, "AC1032");

            // Check the DWG bits written by DwgObjectWriter (leftHookOmitted74 must carry hooklineonxdir = 1 even when 74 is omitted).
            DwgContainer container = DwgContainer.Read(dwg);
            List<DwgClass> classes = DwgClass.ReadAll(container.Classes, container.Version);
            var objReader = new DwgObjectReader(container.Objects, classes, container.Version);

            DwgObject ReadByHandle(string hex)
            {
                ulong h = Convert.ToUInt64(hex, 16);
                long offset = container.ObjectMap.Single(e => e.Key == h).Value;
                return objReader.Read(h, offset);
            }

            DwgObject rightObj = ReadByHandle(rightHook.Handle);
            DwgObject leftObj = ReadByHandle(leftHookOmitted74.Handle);
            DwgObject shallowObj = ReadByHandle(shallowNoHook.Handle);
            DwgObject splinedObj = ReadByHandle(splinedNoHook.Handle);
            DwgObject noAnnotObj = ReadByHandle(noAnnot.Handle);

            Assert.Contains(rightObj.Body, g => g.Code == 74 && Equals(g.Value, 0));
            Assert.Contains(rightObj.Body, g => g.Code == 75 && Equals(g.Value, 1));

            Assert.DoesNotContain(leftObj.Body, g => g.Code == 74);
            Assert.Contains(leftObj.Body, g => g.Code == 75 && Equals(g.Value, 1));

            Assert.DoesNotContain(shallowObj.Body, g => g.Code == 74 || g.Code == 75);
            Assert.DoesNotContain(splinedObj.Body, g => g.Code == 74 || g.Code == 75);
            Assert.DoesNotContain(noAnnotObj.Body, g => g.Code == 74 || g.Code == 75);
        }
    }
}
