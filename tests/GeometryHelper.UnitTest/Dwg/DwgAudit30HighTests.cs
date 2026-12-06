using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// Regression tests for the HIGH-severity Dwg/ findings of audit30 (rows 1-7).
    /// </summary>
    public class DwgAudit30HighTests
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
        public void Row01_CyclicAndSelfOwnedXRecord_DoesNotStackOverflow()
        {
            var db = new DxfDatabase("AC1032");
            string dxf = InsertBeforeSectionEnd(
                db.ToText(),
                "OBJECTS",
                string.Join(
                    "\n",
                    new[]
                    {
                        "0",
                        "XRECORD",
                        "5",
                        "7F01",
                        "330",
                        "7F01",
                        "100",
                        "AcDbXrecord",
                        "280",
                        "1",
                        "0",
                        "XRECORD",
                        "5",
                        "7F02",
                        "330",
                        "7F03",
                        "100",
                        "AcDbXrecord",
                        "280",
                        "1",
                        "0",
                        "XRECORD",
                        "5",
                        "7F03",
                        "330",
                        "7F02",
                        "100",
                        "AcDbXrecord",
                        "280",
                        "1",
                    }
                )
            );

            byte[] dwg = DwgWriter.ToDwg(dxf, "AC1032");
            Assert.NotNull(DwgContainer.Read(dwg));
        }

        [Fact]
        public void Row02_DataStoreBlob_RepeatedPagesExceedingRecordSize_ThrowsFormatException()
        {
            // Build a valid AcDsPrototype_1b store with a real ASM schema via DwgDataStoreWriter, then craft a blob
            // pointing 50 times to the same 4096-byte page (total = 4096, cumulative copy = 204,800 > total).
            var sampleSab = new byte[0x100000];
            sampleSab[0] = 0x41;
            byte[] validStore = DwgDataStoreWriter.Write(
                new List<KeyValuePair<ulong, byte[]>> { new KeyValuePair<ulong, byte[]>(0x100, sampleSab) }
            );
            // Sanity: validStore parses fine.
            DwgDataStore ok = DwgDataStore.Read(validStore);
            Assert.Single(ok.Records);

            // Find the BlobMark (0xBB106BB1) in validStore and mutate its page pointers so both pages point to the same
            // blob01 segment (same from=0, cumulative copied > total).
            var mutated = (byte[])validStore.Clone();
            int markAt = -1;
            for (int i = 0; i + 4 <= mutated.Length; i++)
            {
                if (BitConverter.ToUInt32(mutated, i) == 0xBB106BB1u)
                {
                    markAt = i;
                    break;
                }
            }

            Assert.True(markAt > 0);
            int pages = BitConverter.ToInt32(mutated, markAt + 4 + 8);
            Assert.True(pages >= 2);
            // Copy page 0's segment index into page 1's slot -> duplicate from=0 and cumulative size > total.
            int firstSeg = BitConverter.ToInt32(mutated, markAt + 4 + 32);
            Buffer.BlockCopy(BitConverter.GetBytes(firstSeg), 0, mutated, markAt + 4 + 32 + 8, 4);

            Assert.Throws<FormatException>(() => DwgDataStore.Read(mutated));
        }

        [Fact]
        public void Row03_ClassTypedXRecordContainingAcDbEntityResbuf_RoundTripsAsNonEntityObject()
        {
            var db = new DxfDatabase("AC1032");
            string dxf = db.ToText();
            if (!dxf.Contains("\nXRECORD\n") && !dxf.Contains("\r\nXRECORD\r\n"))
            {
                dxf = InsertBeforeSectionEnd(
                    dxf,
                    "CLASSES",
                    "0\nCLASS\n1\nXRECORD\n2\nAcDbXrecord\n3\nObjectDBX Classes\n90\n0\n91\n1\n280\n0\n281\n0"
                );
            }

            Match rootMatch = Regex.Match(dxf, @"0\r?\nDICTIONARY\r?\n\s*5\r?\n([0-9A-Fa-f]+)\r?\n");
            Assert.True(rootMatch.Success);
            string rootHandle = rootMatch.Groups[1].Value.Trim();

            dxf = InsertBeforeSectionEnd(
                dxf,
                "OBJECTS",
                $"0\nXRECORD\n5\n7F10\n330\n{rootHandle}\n100\nAcDbXrecord\n280\n1\n100\nAcDbEntity\n1\nHELLO"
            );

            byte[] dwg = DwgWriter.ToDwg(dxf, "AC1032");
            DwgContainer container = DwgContainer.Read(dwg);
            List<DwgClass> classes = DwgClass.ReadAll(container.Classes, container.Version);
            var reader = new DwgObjectReader(container.Objects, classes, container.Version);
            KeyValuePair<ulong, long> entry = container.ObjectMap.Single(kv => kv.Key == 0x7F10UL);

            DwgObject decoded = reader.Read(entry.Key, entry.Value);
            Assert.False(decoded.IsEntity);
            Assert.True(decoded.Decoded);
            Assert.Contains(decoded.Body, g =>
                g.Code == 1 && g.Value is byte[] b && Encoding.UTF8.GetString(b) == "HELLO"
            );
        }

        [Fact]
        public void Row03_ClassTypedLwPolylineWithoutAcDbEntitySubclass_RoundTripsAsEntity()
        {
            var db = new DxfDatabase("AC1032");
            string dxf = db.ToText();
            if (!dxf.Contains("LWPOLYLINE"))
            {
                dxf = InsertBeforeSectionEnd(
                    dxf,
                    "CLASSES",
                    "0\nCLASS\n1\nLWPOLYLINE\n2\nAcDbPolyline\n3\nObjectDBX Classes\n90\n0\n91\n1\n280\n0\n281\n1"
                );
            }

            // Minimal LWPOLYLINE omitting (100, "AcDbEntity")
            dxf = InsertBeforeSectionEnd(
                dxf,
                "ENTITIES",
                "0\nLWPOLYLINE\n5\n7F11\n8\n0\n100\nAcDbPolyline\n90\n2\n70\n0\n10\n0.0\n20\n0.0\n10\n10.0\n20\n0.0"
            );

            byte[] dwg = DwgWriter.ToDwg(dxf, "AC1032");
            DwgContainer container = DwgContainer.Read(dwg);
            List<DwgClass> classes = DwgClass.ReadAll(container.Classes, container.Version);
            var reader = new DwgObjectReader(container.Objects, classes, container.Version);
            KeyValuePair<ulong, long> entry = container.ObjectMap.Single(kv => kv.Key == 0x7F11UL);

            DwgObject decoded = reader.Read(entry.Key, entry.Value);
            Assert.True(decoded.IsEntity);
            Assert.True(decoded.Decoded);
        }

        [Fact]
        public void Row04_ClosedFitPointSplineInR2013Plus_PreservesClosedFlagOnRoundTrip()
        {
            var db = new DxfDatabase("AC1032");
            string dxf = InsertBeforeSectionEnd(
                db.ToText(),
                "ENTITIES",
                string.Join(
                    "\n",
                    new[]
                    {
                        "0",
                        "SPLINE",
                        "5",
                        "7F20",
                        "100",
                        "AcDbEntity",
                        "8",
                        "0",
                        "100",
                        "AcDbSpline",
                        "210",
                        "0.0",
                        "220",
                        "0.0",
                        "230",
                        "1.0",
                        "70",
                        "11",
                        "71",
                        "3",
                        "72",
                        "0",
                        "73",
                        "0",
                        "74",
                        "4",
                        "44",
                        "1e-10",
                        "11",
                        "0.0",
                        "21",
                        "0.0",
                        "31",
                        "0.0",
                        "11",
                        "10.0",
                        "21",
                        "0.0",
                        "31",
                        "0.0",
                        "11",
                        "10.0",
                        "21",
                        "10.0",
                        "31",
                        "0.0",
                        "11",
                        "0.0",
                        "21",
                        "10.0",
                        "31",
                        "0.0",
                    }
                )
            );

            foreach (string version in new[] { "AC1027", "AC1032" })
            {
                byte[] dwg = DwgWriter.ToDwg(dxf, version);
                DxfDatabase back = DwgReader.Open(new MemoryStream(dwg, false));
                DxfSpline spline = Assert.Single(back.ModelSpace.OfType<DxfSpline>());
                Assert.True(spline.Closed, $"Expected closed fit-point spline in {version}");
            }
        }

        [Fact]
        public void Row05_AcadTableCellWith303And302ChunkedText_PreservesDisplayedTextWithoutTableContentRoundTrip()
        {
            // Take tlong_AC1032 DXF (which has a 600-char cell using 303 + 303 + 302) and remove TABLECONTENT so
            // TableCellOf builds the cell content directly from AcDbTable.
            string dxf = Encoding.UTF8.GetString(DwgAnswerKey.Key("tlong_AC1032"));
            var lines = new List<string>(dxf.Replace("\r\n", "\n").Split('\n'));
            // Remove the TABLECONTENT object so TableContentOf cannot take styles/content from round-trip.
            for (int i = 0; i + 1 < lines.Count; i += 2)
            {
                if (lines[i].Trim() == "0" && lines[i + 1].Trim() == "TABLECONTENT")
                {
                    int end = i + 2;
                    while (end + 1 < lines.Count && lines[end].Trim() != "0")
                    {
                        end += 2;
                    }

                    lines.RemoveRange(i, end - i);
                    break;
                }
            }

            byte[] dwg = DwgWriter.ToDwg(string.Join("\n", lines), "AC1032");
            string backDxf = Encoding.UTF8.GetString(DwgReader.ToDxf(dwg));
            DwgDrawing back = DwgDrawing.Parse(backDxf);
            DwgRecord table = back.All.Single(r => r.Type == "ACAD_TABLE");
            // Verify the 303 + 303 + 302 chunked shown text (600 chars) survived intact.
            Assert.Contains(table.Of("AcDbTable").All, g => g.Key == 302 && g.Value.Length == 600);
        }

        [Fact]
        public void Row05_Pre2007AcadTableCellWithGroup3AndGroup1ChunkedText_PreservesFullText()
        {
            // tlong_AC1018 has a 600-char cell encoded as group 3 (250) + group 3 (250) + group 1 (100).
            string dxf = Encoding.UTF8.GetString(DwgAnswerKey.Key("tlong_AC1018"));
            byte[] dwg = DwgWriter.ToDwg(dxf, "AC1032");
            string backDxf = Encoding.UTF8.GetString(DwgReader.ToDxf(dwg));
            DwgDrawing back = DwgDrawing.Parse(backDxf);
            DwgRecord table = back.All.Single(r => r.Type == "ACAD_TABLE");
            Assert.Contains(table.Of("AcDbTable").All, g => g.Key == 302 && g.Value.Length == 600);
        }

        [Fact]
        public void Row06_MultiLeaderUnclosedLeaderBlock_DoesNotThrowArgumentOutOfRange()
        {
            var db = new DxfDatabase("AC1032");
            string dxf = InsertBeforeSectionEnd(
                db.ToText(),
                "ENTITIES",
                string.Join(
                    "\n",
                    new[]
                    {
                        "0",
                        "MULTILEADER",
                        "5",
                        "7F40",
                        "100",
                        "AcDbEntity",
                        "8",
                        "0",
                        "100",
                        "AcDbMLeader",
                        "300",
                        "CONTEXT_DATA{",
                        "302",
                        "LEADER{",
                        "301",
                        "}",
                    }
                )
            );

            byte[] dwg = DwgWriter.ToDwg(dxf, "AC1032");
            Assert.NotNull(DwgContainer.Read(dwg));
        }

        [Fact]
        public void Row07_InflatedProxyGraphicsCount_DoesNotThrowOutOfMemory()
        {
            var db = new DxfDatabase("AC1032");
            string proxyDxf = InsertBeforeSectionEnd(
                db.ToText(),
                "ENTITIES",
                "0\nLINE\n5\n7F50\n100\nAcDbEntity\n8\n0\n92\n2147483647\n100\nAcDbLine\n10\n0.0\n20\n0.0\n30\n0.0\n11\n10.0\n21\n0.0\n31\n0.0"
            );
            Assert.NotNull(DwgContainer.Read(DwgWriter.ToDwg(proxyDxf, "AC1032")));
        }

        [Fact]
        public void Row07_HatchNegativeGradientCountAndInflatedSplineFits_RoundTripSafely()
        {
            var db = new DxfDatabase("AC1032");
            string hatchDxf = InsertBeforeSectionEnd(
                db.ToText(),
                "ENTITIES",
                string.Join(
                    "\n",
                    new[]
                    {
                        "0",
                        "HATCH",
                        "5",
                        "7F51",
                        "100",
                        "AcDbEntity",
                        "8",
                        "0",
                        "100",
                        "AcDbHatch",
                        "10",
                        "0.0",
                        "20",
                        "0.0",
                        "30",
                        "0.0",
                        "210",
                        "0.0",
                        "220",
                        "0.0",
                        "230",
                        "1.0",
                        "2",
                        "SOLID",
                        "70",
                        "1",
                        "71",
                        "0",
                        "91",
                        "1",
                        "92",
                        "1",
                        "93",
                        "1",
                        "72",
                        "4",
                        "94",
                        "3",
                        "73",
                        "0",
                        "74",
                        "0",
                        "95",
                        "0",
                        "96",
                        "0",
                        "97",
                        "250000000",
                        "75",
                        "0",
                        "76",
                        "1",
                        "98",
                        "0",
                        "450",
                        "0",
                        "451",
                        "0",
                        "460",
                        "0.0",
                        "461",
                        "0.0",
                        "452",
                        "0",
                        "462",
                        "0.0",
                        "453",
                        "-1",
                        "470",
                        "LINEAR",
                    }
                )
            );
            byte[] hatchDwg = DwgWriter.ToDwg(hatchDxf, "AC1032");
            Assert.NotNull(DwgReader.ToDxf(hatchDwg));
        }

        [Fact]
        public void Row07_InflatedTableAndBlockPropertiesTableCounts_AreClampedToRemainingGroups()
        {
            var db = new DxfDatabase("AC1032");
            string baseDxf = db.ToText();

            // ACAD_TABLE with inflated 91 = 300, 92 = 300 and 0 cell groups.
            string tableDxf = InsertBeforeSectionEnd(
                baseDxf,
                "ENTITIES",
                "0\nACAD_TABLE\n5\n7F52\n100\nAcDbEntity\n8\n0\n100\nAcDbBlockReference\n2\n*T1\n10\n0.0\n20\n0.0\n30\n0.0\n100\nAcDbTable\n90\n0\n91\n300\n92\n300"
            );
            byte[] tableDwg = DwgWriter.ToDwg(tableDxf, "AC1032");
            Assert.True(tableDwg.Length < 32768, $"Expected clamped table DWG < 32 KB, got {tableDwg.Length} bytes.");

            // BLOCKPROPERTIESTABLE with inflated 91 = 300, 92 = 300 and 0 column/row groups.
            DwgDrawing drawing = DwgDrawing.Parse(baseDxf);
            var bpt = new DwgRecord
            {
                Type = "BLOCKPROPERTIESTABLE",
                Handle = 0x7F53,
                Owner = 0xC,
            };
            bpt.Body.Add(new KeyValuePair<int, string>(100, "AcDbEvalExpr"));
            bpt.Body.Add(new KeyValuePair<int, string>(100, "AcDbBlockElement"));
            bpt.Body.Add(new KeyValuePair<int, string>(100, "AcDbBlockParameter"));
            bpt.Body.Add(new KeyValuePair<int, string>(100, "AcDbBlock1PtParameter"));
            bpt.Body.Add(new KeyValuePair<int, string>(100, "AcDbBlockPropertiesTable"));
            bpt.Body.Add(new KeyValuePair<int, string>(90, "0"));
            bpt.Body.Add(new KeyValuePair<int, string>(300, ""));
            bpt.Body.Add(new KeyValuePair<int, string>(301, ""));
            bpt.Body.Add(new KeyValuePair<int, string>(91, "300"));
            bpt.Body.Add(new KeyValuePair<int, string>(92, "300"));
            var writer = new DwgObjectWriter(
                drawing,
                1032,
                new List<string> { "BLOCKPROPERTIESTABLE" },
                new HashSet<ulong> { 0xC, 0x7F53 }
            );
            byte[] bptBytes = writer.Write(bpt);
            Assert.True(bptBytes.Length < 4096, $"Expected clamped BPT < 4 KB, got {bptBytes.Length} bytes.");
        }
    }
}
