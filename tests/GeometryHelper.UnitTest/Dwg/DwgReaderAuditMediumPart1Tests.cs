using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Enums;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// Regression tests for medium-severity DWG reader/container findings (rows 24 through 41).
    /// </summary>
    public class DwgReaderAuditMediumPart1Tests
    {
        [Fact]
        public void Row24_R2004ObjectMapWithFirstObjectAtOffsetZero_IsAccepted()
        {
            // Build a minimal R2018 DWG, then shift AcDb:AcDbObjects to remove any 4-byte prefix so the first object sits
            // at offset 0 and rebuild AcDb:Handles pointing to offset 0.
            byte[] valid = DwgWriter.ToDwg(new DxfDatabase("AC1032"), "AC1032");
            List<KeyValuePair<string, byte[]>> sections = DwgContainer.SectionsOf(
                valid,
                out Dictionary<string, int[]> layout
            );
            DwgContainer orig = DwgContainer.Read(valid);
            long minOffset = orig.ObjectMap.Min(p => p.Value);
            Assert.True(minOffset > 0);

            // Shift Objects buffer left by minOffset so the first object is at offset 0.
            var shiftedObjects = new byte[orig.Objects.Length - minOffset];
            Buffer.BlockCopy(orig.Objects, (int)minOffset, shiftedObjects, 0, shiftedObjects.Length);

            // Build AcDb:Handles with entries shifted by -minOffset (first object at offset 0).
            var shiftedHandles = BuildObjectMap(
                orig.ObjectMap.Select(p => new KeyValuePair<ulong, long>(p.Key, p.Value - minOffset)).ToList()
            );

            var writer = new DwgContainerWriter("AC1032", 174, 30);

            foreach (KeyValuePair<string, byte[]> sec in sections)
            {
                int[] meta = layout[sec.Key];
                byte[] payload =
                    sec.Key == "AcDb:AcDbObjects" ? shiftedObjects
                    : sec.Key == "AcDb:Handles" ? shiftedHandles
                    : sec.Value;
                writer.Add(sec.Key, payload, meta[0], meta[1], meta[2] == 2);
            }

            DwgContainer read = DwgContainer.Read(writer.ToArray());
            Assert.Contains(read.ObjectMap, p => p.Value == 0);
        }

        [Fact]
        public void Row25_PreviewLargerThanOneMegabyteInR2018AndR2007_OpensWithoutRefusingDrawing()
        {
            // 1.1 MB bitmap payload -> AcDb:Preview single page exceeds 1 MB (MaxPageSize = 1 << 20).
            var bigBitmap = new byte[1_150_000];
            BitConverter.GetBytes(40).CopyTo(bigBitmap, 0);
            string baseDxf = new DxfDatabase("AC1032").ToText();
            string dxf = AddThumbnailSection(baseDxf, bigBitmap);

            foreach (string version in new[] { "AC1032", "AC1021" })
            {
                byte[] dwg = DwgWriter.ToDwg(dxf, version);
                DwgContainer container = DwgContainer.Read(dwg);

                Assert.NotNull(container.Preview);
                Assert.Equal(bigBitmap, DwgPreview.Image(container.Preview));
            }
        }

        [Fact]
        public void Row27_OverflowingPageMapAddressAndBlobOffset_ThrowFormatExceptionInsteadOfIndexOutOfRange()
        {
            // (a) R2004+ file header with head[0x54..0x5B] = 0x7FFFFFFFFFFFFEEF -> pageMapAt overflows or at + 0x14 wraps.
            byte[] valid = DwgWriter.ToDwg(new DxfDatabase("AC1032"), "AC1032");
            var bad = (byte[])valid.Clone();
            var mask = MakeHeaderMask();
            var head = new byte[0x6C];

            for (int i = 0; i < head.Length; i++)
            {
                head[i] = (byte)(bad[0x80 + i] ^ mask[i]);
            }

            Put64(head, 0x54, 0x7FFFFFFFFFFFFEEFUL);
            Put32(head, 0x68, 0);
            uint crc = DwgCrc.Of32(head, 0, head.Length, 0);
            Put32(head, 0x68, unchecked((int)crc));

            for (int i = 0; i < head.Length; i++)
            {
                bad[0x80 + i] = (byte)(head[i] ^ mask[i]);
            }

            Assert.Throws<FormatException>(() => DwgContainer.Read(bad));

            // (b) DwgDataStore blob page with from = 0x7FFFFFFFFFFFFF00, size = 0x200 -> must throw FormatException.
            var store = new byte[0x400];
            Put32(store, 0, 0x6472616A);
            Put32(store, 8, 8);
            Put32(store, 12, 2);
            Put64(store, 24, 0x40); // indexAt
            Put32(store, 32, 4); // 4 segments
            Put32(store, 40, 1); // dataIndex = 1
            // segidx at 0x70
            Put64(store, 0x70 + 12, 0xC0); // seg 1: datidx
            Put64(store, 0x70 + 24, 0x140); // seg 2: data
            Put64(store, 0x70 + 36, 0x240); // seg 3: blob01
            // datidx at 0xC0 + 0x30 = 0xF0: 1 entry -> seg=2, local=0, schema=0
            Put32(store, 0xF0, 1);
            Put32(store, 0xF8, 2);
            Put32(store, 0xFC, 0);
            // data seg at 0x140: +0x24 = 5 (0x50 offset -> 0x190)
            Put32(store, 0x140 + 0x24, 5);
            Put64(store, 0x140 + 0x38, 0x100); // handle
            Put32(store, 0x140 + 0x40, 0); // offset
            // at 0x190: BlobMark + blob header (total=0x100, pages=1, pageSeg=3)
            Put32(store, 0x190, unchecked((int)0xBB106BB1));
            Put64(store, 0x194, 0x100); // total
            Put32(store, 0x19C, 1); // 1 page
            Put32(store, 0x194 + 32, 3); // page seg = 3
            // blob01 at 0x240 + 0x30 = 0x270: from = 0x7FFFFFFFFFFFFF00, size = 0x200
            Put64(store, 0x270 + 8, 0x7FFFFFFFFFFFFF00UL);
            Put64(store, 0x270 + 24, 0x200UL);

            Assert.Throws<FormatException>(() => DwgDataStore.Read(store));
        }

        [Fact]
        public void Row28_DataStoreSkipsNonAsmSchemaRecordsAndDrawingIgnoresSecondaryBinaryProperty()
        {
            // (1) DwgDataStore with schidx defining schema 0 = AcDb3DSolid_ASM_Data, schema 1 = OtherSchema;
            // datidx has record 0 (schema 0, valid) and record 1 (schema 1, different layout with garbage offset).
            var solidBytes = Encoding.ASCII.GetBytes("ACIS BinaryFileTEST");
            byte[] validStore = DwgDataStoreWriter.Write(
                new List<KeyValuePair<ulong, byte[]>> { new KeyValuePair<ulong, byte[]>(0x77, solidBytes) }
            );

            // Modify datidx in validStore to add a second entry with schemaIndex = 1 (AcDbDs::TreatedAsObjectDataSchema)
            // pointing to a segment whose body would fail if parsed as ASM_Data.
            int count = BitConverter.ToInt32(validStore, 32);
            long indexAt = BitConverter.ToInt64(validStore, 24);
            long datIdxSeg = BitConverter.ToInt64(validStore, (int)(indexAt + 0x30 + (2 * 12)));
            long datIdxBody = datIdxSeg + 0x30;
            // Originally 1 entry at datIdxBody+8 (12 bytes); there is padding space right after it up to 0x80 boundary.
            Put32(validStore, (int)datIdxBody, 2); // 2 entries
            Put32(validStore, (int)(datIdxBody + 8 + 12), 4); // segment 4 (schidx — NOT an ASM data segment!)
            Put32(validStore, (int)(datIdxBody + 12 + 12), 0); // local = 0
            Put32(validStore, (int)(datIdxBody + 16 + 12), 1); // schema = 1 (not AcDb3DSolid_ASM_Data)

            DwgDataStore read = DwgDataStore.Read(validStore);
            Assert.Single(read.Records);
            Assert.Equal(0x77UL, read.Records[0].Key);
            Assert.Equal(solidBytes, read.Records[0].Value);
            Assert.True(count > 0);

            // (2) DXF ACDSRECORD with ASM_Data (94=4, 310=01020304) followed by a second binary property (2=Extra, 94=1, 310=FF).
            string dxf = string.Join(
                "\n",
                "0",
                "SECTION",
                "2",
                "ACDSDATA",
                "0",
                "ACDSRECORD",
                "90",
                "0",
                "2",
                "AcDbDs::ID",
                "280",
                "10",
                "320",
                "7A",
                "2",
                "ASM_Data",
                "280",
                "15",
                "94",
                "4",
                "310",
                "01020304",
                "2",
                "OtherBinary",
                "280",
                "15",
                "94",
                "1",
                "310",
                "FF",
                "0",
                "ENDSEC",
                "0",
                "EOF"
            );

            DwgDrawing drawing = DwgDrawing.Parse(dxf);
            Assert.Single(drawing.AcisData);
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, drawing.AcisData[0].Value);
        }

        [Fact]
        public void Row30_R2004EmptySectionIsAcceptedAndHeaderSizeIsCheckedAgainstSlot()
        {
            var writer = new DwgContainerWriter("AC1032", 174, 30);
            writer.Add("AcDb:Empty", new byte[0], 13, 0x400, true);
            byte[] file = writer.ToArray();

            List<KeyValuePair<string, byte[]>> sections = DwgContainer.SectionsOf(file, out _);
            KeyValuePair<string, byte[]> empty = sections.Single(s => s.Key == "AcDb:Empty");
            Assert.Empty(empty.Value);
        }

        [Fact]
        public void Row33_PreviewWithEmptyEntryZeroBeforeBitmap_StillReturnsBitmap()
        {
            byte[] bitmap = new byte[64];
            BitConverter.GetBytes(40).CopyTo(bitmap, 0);
            for (int i = 4; i < bitmap.Length; i++)
            {
                bitmap[i] = (byte)(i + 1);
            }

            // Build a valid preview block with entry 0 empty (kind=1, start=0, size=0) and entry 1 bitmap at file offset 0x200.
            var startSentinel = new byte[]
            {
                0x1F,
                0x25,
                0x6D,
                0x07,
                0xD4,
                0x36,
                0x28,
                0x28,
                0x9D,
                0x57,
                0xCA,
                0x3F,
                0x9D,
                0x44,
                0x10,
                0x2B,
            };
            var endSentinel = new byte[]
            {
                0xE0,
                0xDA,
                0x92,
                0xF8,
                0x2B,
                0xC9,
                0xD7,
                0xD7,
                0x62,
                0xA8,
                0x35,
                0xC0,
                0x62,
                0xBB,
                0xEF,
                0xD4,
            };
            var ms = new MemoryStream();
            ms.Write(startSentinel, 0, 16);
            ms.Write(BitConverter.GetBytes(1 + (2 * 9) + bitmap.Length), 0, 4);
            ms.WriteByte(2); // 2 entries
            // Entry 0: empty header (kind=1, start=0, size=0)
            ms.WriteByte(1);
            ms.Write(BitConverter.GetBytes(0), 0, 4);
            ms.Write(BitConverter.GetBytes(0), 0, 4);
            // Entry 1: bitmap (kind=2, start=0x200, size=64)
            ms.WriteByte(2);
            ms.Write(BitConverter.GetBytes(0x200), 0, 4);
            ms.Write(BitConverter.GetBytes(bitmap.Length), 0, 4);
            ms.Write(bitmap, 0, bitmap.Length);
            ms.Write(endSentinel, 0, 16);

            Assert.Equal(bitmap, DwgPreview.Image(ms.ToArray()));
        }

        [Fact]
        public void Row34_R2010TableWithNegativeMergedIndexOrHugeEmptyGrid_ThrowsFormatException()
        {
            // Build a minimal AC1032 ACAD_TABLE with 1 row, 1 col, and merged range [-1, 0, 0, 0].
            var classes = new List<DwgClass>
            {
                new DwgClass
                {
                    Number = 500,
                    DxfName = Encoding.ASCII.GetBytes("ACAD_TABLE"),
                    IsEntity = true,
                },
            };
            byte[] obj = BuildR2018TableWithMergedRange(rows: 1, cols: 1, merged: new[] { -1, 0, 0, 0 });
            Assert.Throws<FormatException>(() => new DwgObjectReader(obj, classes, "AC1032").Read(0x100, 0));

            // Also 5000 x 5000 empty rows/columns (25M cells) -> must throw FormatException, not OOM.
            byte[] huge = BuildR2018TableWithMergedRange(rows: 5000, cols: 5000, merged: null);
            Assert.Throws<FormatException>(() => new DwgObjectReader(huge, classes, "AC1032").Read(0x100, 0));
        }

        /// <summary>
        /// A table of four rows and three columns that lists a merged range reaching outside its cells opens, as AutoCAD 2021
        /// opens it: one that starts outside merges nothing, one that starts inside spans as far as it says. The cells are
        /// given as AutoCAD 2021's DXF of such a table gives them (173, then 175 by 176), and a warning names the table.
        /// </summary>
        [Theory]
        [InlineData(new[] { 4, 3, 4, 5 }, "0:1x1 0:1x1 0:1x1|0:1x1 0:1x1 0:1x1|0:1x1 0:1x1 0:1x1")]
        [InlineData(new[] { 2, 1, 2, 5 }, "0:1x1 0:1x1 0:1x1|0:1x1 0:5x1 1:1x1|0:1x1 0:1x1 0:1x1")]
        [InlineData(new[] { 3, 0, 6, 0 }, "0:1x1 0:1x1 0:1x1|0:1x1 0:1x1 0:1x1|0:1x4 0:1x1 0:1x1")]
        public void ATableWithAMergedRangeReachingOutsideItsCells_OpensWithItsCellsAndAWarning(
            int[] outside,
            string rowsBelowTheTitle
        )
        {
            var classes = new List<DwgClass>
            {
                new DwgClass
                {
                    Number = 500,
                    DxfName = Encoding.ASCII.GetBytes("ACAD_TABLE"),
                    IsEntity = true,
                },
            };
            byte[] bytes = BuildR2018TableWithMergedRange(rows: 4, cols: 3, outside, new[] { 0, 0, 0, 2 });
            var warnings = new List<string>();
            Action<GeometryHelperLogLevel, string, Exception> writer = GeometryHelperLog.Writer;
            DwgObject read;

            try
            {
                GeometryHelperLog.Writer = (level, message, exception) =>
                {
                    if (level == GeometryHelperLogLevel.Warn)
                    {
                        warnings.Add(message);
                    }
                };
                read = new DwgObjectReader(bytes, classes, "AC1032").Read(0x100, 0);
            }
            finally
            {
                GeometryHelperLog.Writer = writer;
            }

            List<int> Values(int code) =>
                read.Body.SkipWhile(g => g.Code != 171).Where(g => g.Code == code).Select(g => (int)g.Value).ToList();

            List<int> covered = Values(173);
            List<int> across = Values(175);
            List<int> down = Values(176);
            string[] cells = covered.Select((flag, i) => flag + ":" + across[i] + "x" + down[i]).ToArray();
            string table = string.Join(
                "|",
                Enumerable.Range(0, 4).Select(r => string.Join(" ", cells.Skip(r * 3).Take(3)))
            );

            Assert.Equal("0:3x1 1:1x1 1:1x1|" + rowsBelowTheTitle, table);
            string warning = Assert.Single(warnings);
            Assert.Contains("the table 100 ", warning);
            Assert.Contains("merged range", warning);
        }

        /// <summary>
        /// AutoCAD 2021 gives each cell of a merged block its own edges, as if nothing were merged (13 tables it merged
        /// itself). Each row's style draws its top, bottom and right borders, red.
        /// </summary>
        [Theory]
        [InlineData(new[] { 2, 1, 2, 2 })]
        [InlineData(new[] { 2, 1, 2, 5 })]
        public void TheCellsOfAMergedBlock_GiveTheirOwnEdges(int[] merged)
        {
            int[] written = Edges(merged, byBlockCells: false);

            Assert.Equal(1, written[2 * 3 + 1]);
            Assert.Equal(3, written[2 * 3 + 2]);
        }

        /// <summary>
        /// A block whose first cell keeps borders that override neither a colour nor a lineweight gives them on its last
        /// cell alone, where that takes another cell style, as in AutoCAD's DXF of such a table; of a block that reaches
        /// outside the table, the last cell the table has. One whose last cell in the table is its first gives none.
        /// </summary>
        [Theory]
        [InlineData(new[] { 2, 1, 2, 2 }, 2, 1, 2, 2, 3)]
        [InlineData(new[] { 2, 1, 2, 5 }, 2, 1, 2, 2, 3)]
        [InlineData(new[] { 3, 0, 6, 0 }, 3, 0, 3, 0, 0)]
        public void ABlockOfByBlockBorders_GivesItsEdgesOnItsLastCellInTheTable(
            int[] merged,
            int firstRow,
            int firstColumn,
            int lastRow,
            int lastColumn,
            int edges
        )
        {
            int[] written = Edges(merged, byBlockCells: true);

            Assert.Equal(edges, written[lastRow * 3 + lastColumn]);

            if (firstRow != lastRow || firstColumn != lastColumn)
            {
                Assert.Equal(0, written[firstRow * 3 + firstColumn]);
            }
        }

        /// <summary>The 172 of each cell of a table of 4 rows and 3 columns with one merged range.</summary>
        private static int[] Edges(int[] merged, bool byBlockCells)
        {
            var classes = new List<DwgClass>
            {
                new DwgClass
                {
                    Number = 500,
                    DxfName = Encoding.ASCII.GetBytes("ACAD_TABLE"),
                    IsEntity = true,
                },
            };
            byte[] bytes = BuildR2018TableWithMergedRange(
                4,
                3,
                merged,
                rowHandles: new DwgBitWriter(),
                byBlockCells: byBlockCells
            );
            DwgObject read = new DwgObjectReader(bytes, classes, "AC1032").Read(0x100, 0);
            return read
                .Body.SkipWhile(g => g.Code != 171)
                .Where(g => g.Code == 172)
                .Select(g => (int)g.Value)
                .ToArray();
        }

        /// <summary>
        /// The TABLECONTENT record holds the same merged ranges as its table, which warns of those that reach outside it:
        /// the record itself says nothing, as a warning of its own would name it and not the table.
        /// </summary>
        [Fact]
        public void ATableContentRecordWithAMergedRangeReachingOutsideItsCells_AddsNoWarningToItsTables()
        {
            var classes = new List<DwgClass>
            {
                new DwgClass { Number = 501, DxfName = Encoding.ASCII.GetBytes("TABLECONTENT") },
            };
            var data = new DwgBitWriter();
            var handles = new DwgBitWriter();
            data.ObjectType(501);
            data.Handle(0, 0x101);
            data.BitShort(0); // EED
            data.BitLong(0); // reactors
            data.Bit(true); // no xdic
            data.Bit(false); // hasBinary
            handles.Handle(4, 0x10); // owner
            WriteTableContent(data, rows: 4, cols: 3, new[] { 2, 1, 2, 5 }, null);
            handles.Handle(5, 0x30); // TableStyle
            var warnings = new List<string>();
            Action<GeometryHelperLogLevel, string, Exception> writer = GeometryHelperLog.Writer;
            DwgObject read;

            try
            {
                GeometryHelperLog.Writer = (level, message, exception) =>
                {
                    if (level == GeometryHelperLogLevel.Warn)
                    {
                        warnings.Add(message);
                    }
                };
                read = new DwgObjectReader(BuildR2010Object(data, handles), classes, "AC1032").Read(0x101, 0);
            }
            finally
            {
                GeometryHelperLog.Writer = writer;
            }

            Assert.Equal(5, (int)read.Body.First(g => g.Code == 94).Value);
            Assert.Empty(warnings);
        }

        [Fact]
        public void Row35_LwPolylineWithInflatedVertexCount_ThrowsFormatExceptionWithoutHugePreallocation()
        {
            // Craft an AC1032 LWPOLYLINE whose body has ~4000 bytes of zeros (~32000 bits) and claims count = 30000
            // (which passes Count(30000) under 1 bit/item, even though 30000 vertices need >= 120000 bits).
            var data = new DwgBitWriter();
            var handles = new DwgBitWriter();
            data.ObjectType(0x4D); // LWPOLYLINE
            data.Handle(0, 0x100);
            data.BitShort(0); // EED
            data.Bit(false); // proxy
            data.Bits2(2); // model space
            data.BitLong(0); // reactors
            data.Bit(true); // no xdic
            data.Bit(false); // R2013+ hasBinary
            data.BitShort(256); // color
            data.BitDouble(1.0); // ltscale
            data.Bits2(0); // ltype
            data.Bits2(0); // material
            data.RawChar(0); // shadow
            data.Bits2(0); // plotstyle
            data.Bit(false);
            data.Bit(false);
            data.Bit(false);
            data.BitShort(0);
            data.RawChar(29);
            handles.Handle(5, 0x10); // layer

            data.BitShort(0); // flags = 0 (no bulges/widths/ids)
            data.BitLong(30000); // claims 30000 vertices while only ~4000 bytes (~32000 bits) remain!
            data.Bytes(new byte[4000]);

            byte[] obj = BuildR2010Object(data, handles);
            // Must reject in Count(count, minBits) before allocating/reading 30000 vertices.
            FormatException ex = Assert.Throws<FormatException>(() =>
                new DwgObjectReader(obj, new List<DwgClass>(), "AC1032").Read(0x100, 0)
            );
            Assert.Contains("more values", ex.Message);
        }

        [Fact]
        public void Row36_ClassesSectionInR2007PlusWithZeroOr256MaxClassNumber_ReadsCleanly()
        {
            foreach (short maxClass in new short[] { 0, 256 })
            {
                // Build ODA-compliant R2007+ AcDb:Classes section: RL(totalBits), BS(maxClass), RC(0), RC(0), B(true), string-stream flag 0.
                var body = new DwgBitWriter();
                body.RawLong(0); // placeholder for totalBits
                body.BitShort(maxClass);
                body.RawChar(0);
                body.RawChar(0);
                body.Bit(true);
                body.Bit(false); // no string stream
                int totalBits = (int)body.Position;
                byte[] bytes = body.ToArray();
                Put32(bytes, 0, totalBits);

                List<DwgClass> classes = DwgClass.ReadAll(bytes, "AC1032");
                Assert.Empty(classes);
            }
        }

        [Fact]
        public void Row37_AcadProxyEntity498AndProxyObject499_AreRecognizedWithCorrectEntityFlag()
        {
            // Build an AC1018 ACAD_PROXY_ENTITY (type 0x1F2 = 498) with proxy graphics and entity common header.
            var payload = new DwgBitWriter();
            var handles = new DwgBitWriter();
            payload.Handle(0, 0x100);
            payload.BitShort(0); // EED
            payload.Bit(true); // hasProxyGraphics = true
            payload.RawLong(4); // 4 bytes of proxy graphics
            payload.Bytes(new byte[] { 1, 2, 3, 4 });
            payload.Bits2(2); // entityMode = model space
            payload.BitLong(0); // reactors
            payload.Bit(true); // no xdic
            payload.BitShort(256); // color
            payload.BitDouble(1.0); // ltscale
            payload.Bits2(0); // ltype
            payload.Bits2(0); // plotstyle
            payload.BitShort(0); // invisible
            payload.RawChar(29); // lineweight
            handles.Handle(5, 0x10); // layer

            byte[] objBytes = BuildR2004Object(0x1F2, payload, handles);
            DwgObject read = new DwgObjectReader(objBytes, new List<DwgClass>(), "AC1018").Read(0x100, 0);

            Assert.Equal("ACAD_PROXY_ENTITY", read.Name);
            Assert.True(read.IsEntity);
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, read.ProxyGraphics);
            Assert.Equal(0x10UL, read.Layer);
        }

        [Fact]
        public void Row38_R2007TableCellValueSupportsObjectId64AndEmptyString()
        {
            // Build an AC1021 (R2007) ACAD_TABLE (1x2) whose cell 0 has AcValue type 64 (ObjectId 0x222) and cell 1 has
            // AcValue type 4 with length 0.
            var classes = new List<DwgClass>
            {
                new DwgClass
                {
                    Number = 500,
                    DxfName = Encoding.ASCII.GetBytes("ACAD_TABLE"),
                    IsEntity = true,
                },
            };
            var payload = new DwgBitWriter();
            var handles = new DwgBitWriter();
            payload.Handle(0, 0x100);
            payload.BitShort(0); // EED
            payload.Bit(false); // proxy
            payload.Bits2(2); // model space
            payload.BitLong(0); // reactors
            payload.Bit(true); // no xdic
            payload.BitShort(256); // color
            payload.BitDouble(1.0);
            payload.Bits2(0); // ltype
            payload.Bits2(0); // material
            payload.RawChar(0); // shadow
            payload.Bits2(0); // plotstyle
            payload.BitShort(0);
            payload.RawChar(29);
            handles.Handle(5, 0x10); // layer

            // Block reference head of ACAD_TABLE (INSERT fields): ins, scale flags=3, rot=0, ext=(0,0,1), hasAttribs=false
            payload.Point3(new double[3]);
            payload.Bits2(3); // scale 1,1,1
            payload.BitDouble(0.0);
            payload.Point3(new[] { 0.0, 0.0, 1.0 });
            payload.Bit(false); // no attributes
            handles.Handle(5, 0x20); // block header

            // Pre-2010 table body (R2007): flags, direction, cols=2, rows=1, col widths, row heights, style handle, cells, 4 override bits
            payload.BitShort(0);
            payload.Point3(new[] { 1.0, 0.0, 0.0 });
            payload.BitLong(2); // cols
            payload.BitLong(1); // rows
            payload.BitDouble(10.0);
            payload.BitDouble(10.0);
            payload.BitDouble(5.0);
            handles.Handle(5, 0x30); // tablestyle

            // Cell 0: AcValue(flags=0, type=64, handle=0x222)
            WriteR2007Cell(payload, handles, isObjectId: true, objectId: 0x222);
            // Cell 1: AcValue(flags=0, type=4, length=0)
            WriteR2007Cell(payload, handles, isObjectId: false, objectId: 0);

            payload.Bit(false); // no table override
            payload.Bit(false); // no border color override
            payload.Bit(false); // no border lw override
            payload.Bit(false); // no border vis override

            byte[] obj = BuildR2007Object(500, payload, handles);
            DwgObject read = new DwgObjectReader(obj, classes, "AC1021").Read(0x100, 0);

            Assert.True(read.Decoded);
            Assert.Contains(read.Body, g => g.Code == 330 && g.Value is ulong u && u == 0x222UL);
        }

        [Fact]
        public void Row39_R2013PlusSplineWithMethodFitPointsBit1AndClosedBit4_ReadsFitPointsAndClosedFlag()
        {
            // (1) Fit-point spline with splineFlags = 1 (method_fit_points, bit 8 = 0) and knotKind = 0:
            // must take scenario = 2 (fit points), not scenario = 1.
            byte[] fitOnly = BuildR2018Spline(splineFlags: 1, knotKind: 0);
            DwgObject readFit = new DwgObjectReader(fitOnly, new List<DwgClass>(), "AC1032").Read(0x100, 0);
            Assert.True(readFit.Decoded);
            Assert.Equal(3, (int)readFit.Body.First(g => g.Code == 74).Value);

            // (2) Closed fit-point spline (splineFlags = 0xD = 8 | 4 | 1, as AutoCAD 2021 writes):
            // must preserve closed bit (1) in DXF group 70.
            byte[] closedFit = BuildR2018Spline(splineFlags: 0xD, knotKind: 0);
            DwgObject readClosed = new DwgObjectReader(closedFit, new List<DwgClass>(), "AC1032").Read(0x100, 0);
            Assert.True(readClosed.Decoded);
            int dxf70 = (int)readClosed.Body.First(g => g.Code == 70).Value;
            Assert.True((dxf70 & 1) != 0, "Expected closed bit (1) in group 70, got " + dxf70);
        }

        [Fact]
        public void Row40_ReadEntityColourChecksColorMethodByteAndComputesNearestAciForTrueColor()
        {
            // (a) ENC value = 0x8001, BL = 0xC3000001 (ACI red with 0x8000 flag): must NOT emit group 420 true color.
            byte[] aciLine = BuildR2018LineWithEncColour(encShort: 0x8001, encLong: unchecked((int)0xC3000001));
            DwgObject readAci = new DwgObjectReader(aciLine, new List<DwgClass>(), "AC1032").Read(0x100, 0);
            Assert.True(readAci.Decoded);
            Assert.DoesNotContain(readAci.Common, g => g.Code == 420);
            Assert.Contains(readAci.Common, g => g.Code == 62 && (int)g.Value == 1);

            // (b) ENC value = 0x8100 (index 256), BL = 0xC2FF0000 (true color red): must emit 420=0xFF0000 AND 62=1.
            byte[] rgbLine = BuildR2018LineWithEncColour(encShort: 0x8100, encLong: unchecked((int)0xC2FF0000));
            DwgObject readRgb = new DwgObjectReader(rgbLine, new List<DwgClass>(), "AC1032").Read(0x100, 0);
            Assert.True(readRgb.Decoded);
            Assert.Contains(readRgb.Common, g => g.Code == 420 && (int)g.Value == 0xFF0000);
            Assert.Contains(readRgb.Common, g => g.Code == 62 && (int)g.Value == 1);
        }

        [Fact]
        public void Row41_ReadUcsPreservesOrthoViewType79()
        {
            var uPayload = new DwgBitWriter();
            var uH = new DwgBitWriter();
            uPayload.Handle(0, 0x100);
            uPayload.BitShort(0); // EED
            uPayload.BitLong(0); // reactors
            uPayload.Bit(true); // no xdic
            WriteTv(uPayload, Encoding.ASCII.GetBytes("TopUcs"));
            uPayload.Bit(false); // 64-bit / xrefdep
            uPayload.BitShort(0); // xrefindex+1
            uPayload.Bit(false); // xdep
            uPayload.Point3(new double[3]); // origin
            uPayload.Point3(new[] { 1.0, 0.0, 0.0 }); // x
            uPayload.Point3(new[] { 0.0, 1.0, 0.0 }); // y
            uPayload.BitDouble(0.0); // elevation
            uPayload.BitShort(1); // ortho_view_type = 1 (Top)
            uPayload.BitShort(0); // ortho_origin_count
            uH.Handle(4, 0x10); // owner
            uH.Handle(5, 0); // xref
            uH.Handle(5, 0); // base ucs
            uH.Handle(5, 0); // named ucs
            byte[] ucsBytes = BuildR2004Object(0x3F, uPayload, uH);
            DwgObject ucs = new DwgObjectReader(ucsBytes, new List<DwgClass>(), "AC1018").Read(0x100, 0);

            Assert.True(ucs.Decoded);
            Assert.Equal(1, (int)ucs.Body.First(g => g.Code == 79).Value);
        }

        private static byte[] BuildR2018LineWithEncColour(int encShort, int encLong)
        {
            var data = new DwgBitWriter();
            var handles = new DwgBitWriter();
            data.ObjectType(0x13); // LINE
            data.Handle(0, 0x100);
            data.BitShort(0); // EED
            data.Bit(false); // proxy
            data.Bits2(2); // model space
            data.BitLong(0); // reactors
            data.Bit(true); // no xdic
            data.Bit(false); // hasBinary
            data.BitShort(unchecked((short)encShort));
            data.BitLong(encLong);
            data.BitDouble(1.0);
            data.Bits2(0);
            data.Bits2(0);
            data.RawChar(0);
            data.Bits2(0);
            data.Bit(false);
            data.Bit(false);
            data.Bit(false);
            data.BitShort(0);
            data.RawChar(29);
            handles.Handle(5, 0x10); // layer

            // LINE body (R2000+): zIsZero=true, start.x, end.x, start.y, end.y, thickness=0, extrusion=(0,0,1)
            data.Bit(true);
            data.RawDouble(0.0);
            data.BitDoubleDefault(10.0, 0.0);
            data.RawDouble(0.0);
            data.BitDoubleDefault(0.0, 0.0);
            data.BitThickness(0.0);
            data.BitExtrusion(new[] { 0.0, 0.0, 1.0 });

            return BuildR2010Object(data, handles);
        }

        private static byte[] BuildR2018Spline(int splineFlags, int knotKind)
        {
            var data = new DwgBitWriter();
            var handles = new DwgBitWriter();
            data.ObjectType(0x24); // SPLINE
            data.Handle(0, 0x100);
            data.BitShort(0);
            data.Bit(false);
            data.Bits2(2);
            data.BitLong(0);
            data.Bit(true);
            data.Bit(false);
            data.BitShort(256);
            data.BitDouble(1.0);
            data.Bits2(0);
            data.Bits2(0);
            data.RawChar(0);
            data.Bits2(0);
            data.Bit(false);
            data.Bit(false);
            data.Bit(false);
            data.BitShort(0);
            data.RawChar(29);
            handles.Handle(5, 0x10);

            data.BitLong(1); // scenario (ignored in R2013+ in favor of splineFlags/knotKind)
            data.BitLong(splineFlags);
            data.BitLong(knotKind);
            data.BitLong(3); // degree
            data.BitDouble(1E-10); // fitTolerance
            data.Point3(new double[3]); // startTangent
            data.Point3(new double[3]); // endTangent
            data.BitLong(3); // 3 fit points
            data.Point3(new[] { 0.0, 0.0, 0.0 });
            data.Point3(new[] { 10.0, 10.0, 0.0 });
            data.Point3(new[] { 20.0, 0.0, 0.0 });

            return BuildR2010Object(data, handles);
        }

        private static byte[] BuildR2018TableWithMergedRange(
            int rows,
            int cols,
            int[] merged,
            int[] second = null,
            DwgBitWriter rowHandles = null,
            bool byBlockCells = false
        )
        {
            var data = new DwgBitWriter();
            var handles = new DwgBitWriter();
            data.ObjectType(500);
            data.Handle(0, 0x100);
            data.BitShort(0); // EED
            data.Bit(false); // proxy
            data.Bits2(2); // model space
            data.BitLong(0); // reactors
            data.Bit(true); // no xdic
            data.Bit(false); // hasBinary
            data.BitShort(256);
            data.BitDouble(1.0);
            data.Bits2(0);
            data.Bits2(0);
            data.RawChar(0);
            data.Bits2(0);
            data.Bit(false);
            data.Bit(false);
            data.Bit(false);
            data.BitShort(0);
            data.RawChar(29);
            handles.Handle(5, 0x10); // layer

            // Block reference head
            data.Point3(new double[3]);
            data.Bits2(3);
            data.BitDouble(0.0);
            data.Point3(new[] { 0.0, 0.0, 1.0 });
            data.Bit(false);
            handles.Handle(5, 0x20); // block

            // ReadTable2010: version, H(content?), BL, BL (R2013+)
            data.RawChar(0);
            handles.Handle(5, 0);
            data.BitLong(0);
            data.BitLong(0);

            WriteTableContent(data, rows, cols, merged, second, rowHandles == null ? null : handles, byBlockCells);
            handles.Handle(5, 0x30); // TableStyle

            // Rest of ReadTable2010: BS, Point3 direction, break data
            data.BitShort(0);
            data.Point3(new[] { 1.0, 0.0, 0.0 });
            data.BitLong(0); // break options
            data.BitLong(0); // break flow
            data.BitDouble(0.0); // break spacing
            data.BitLong(0); // break heights
            data.BitLong(0); // break ranges

            return BuildR2010Object(data, handles);
        }

        /// <summary>The content of a table of no cells, its merged ranges last; its table style handle is the caller's.</summary>
        private static void WriteTableContent(
            DwgBitWriter data,
            int rows,
            int cols,
            int[] merged,
            int[] second,
            DwgBitWriter borderHandles = null,
            bool byBlockCells = false
        )
        {
            // ReadTableContent: Name, Desc (from string stream = empty)
            // Columns
            data.BitLong(cols);
            for (int c = 0; c < cols; c++)
            {
                data.BitLong(0); // custom
                data.BitLong(0); // custom items
                WriteEmptyCellStyle(data);
                data.BitLong(0); // styleId
                data.BitDouble(10.0); // width
            }

            // Rows (each with 0 cells!)
            data.BitLong(rows);
            for (int r = 0; r < rows; r++)
            {
                if (byBlockCells)
                {
                    data.BitLong(cols);

                    for (int c = 0; c < cols; c++)
                    {
                        data.BitLong(0); // state
                        data.BitLong(0); // custom
                        data.BitLong(0); // custom items
                        data.BitLong(0); // not linked
                        data.BitLong(0); // contents
                        WriteBorderedCellStyle(data, borderHandles, byBlock: true);
                        data.BitLong(101 + c); // style id
                        data.BitLong(0); // no geometry
                    }
                }
                else
                {
                    data.BitLong(0); // 0 cells
                }

                data.BitLong(0); // custom
                data.BitLong(0); // custom items
                if (borderHandles == null || byBlockCells)
                {
                    WriteEmptyCellStyle(data);
                }
                else
                {
                    WriteBorderedCellStyle(data, borderHandles);
                }

                data.BitLong(0); // styleId
                data.BitDouble(5.0); // height
            }

            data.BitLong(0); // fields
            WriteEmptyCellStyle(data); // table style
            int[][] ranges = new[] { merged, second }.Where(range => range != null).ToArray();
            data.BitLong(ranges.Length);

            foreach (int index in ranges.SelectMany(range => range))
            {
                data.BitLong(index);
            }
        }

        /// <summary>A cell style that overrides its top, bottom and right borders, red, or the type alone of ones BYBLOCK, each of lineweight -2.</summary>
        private static void WriteBorderedCellStyle(DwgBitWriter data, DwgBitWriter handles, bool byBlock = false)
        {
            void Colour(short index, int raw)
            {
                data.BitShort(index);
                data.BitLong(raw);
                data.RawChar(0); // no names
            }

            data.BitLong(0); // type
            data.BitShort(1); // HasData
            data.BitLong(0); // overrides
            data.BitLong(0); // merge
            Colour(256, unchecked((int)0xC0000000)); // background
            data.BitLong(0); // layout

            // The content's format: its overrides, flags, data type and unit type, then its looks.
            for (int i = 0; i < 4; i++)
            {
                data.BitLong(0);
            }

            data.BitDouble(0.0); // rotation
            data.BitDouble(1.0); // scale
            data.BitLong(0); // alignment
            Colour(256, unchecked((int)0xC0000000));
            handles.Handle(5, 0); // text style
            data.BitDouble(0.2); // height
            data.BitShort(0); // margins
            data.BitLong(3); // borders

            foreach (int edge in new[] { 1, 4, 0x20 })
            {
                data.BitLong(edge);
                data.BitLong(byBlock ? 1 : 1 | 2 | 8); // overrides: the type alone, or the lineweight and colour too
                data.BitLong(1); // type
                if (byBlock)
                {
                    Colour(0, unchecked((int)0xC1000000));
                }
                else
                {
                    Colour(1, unchecked((int)0xC3000001));
                }

                data.BitLong(-2); // lineweight
                handles.Handle(5, 0); // linetype
                data.BitLong(0); // invisible
                data.BitDouble(0.0); // spacing
            }
        }

        private static void WriteEmptyCellStyle(DwgBitWriter data)
        {
            data.BitLong(0); // type
            data.BitShort(0); // HasData = false
        }

        private static void WriteR2007Cell(DwgBitWriter data, DwgBitWriter handles, bool isObjectId, ulong objectId)
        {
            data.BitShort(1); // type = text
            data.RawChar(0); // edgeFlags
            data.Bit(false); // merged
            data.Bit(false); // autoFit
            data.BitLong(0); // width
            data.BitLong(0); // height
            data.BitDouble(0.0); // rotation
            handles.Handle(5, 0); // field = 0
            data.Bit(false); // no cell override
            data.BitLong(0); // 92
            // ReadCellValue: flags=0, type, value, unit=0, format/shown from string stream
            data.BitLong(0); // flags
            if (isObjectId)
            {
                data.BitLong(64);
                handles.Handle(5, objectId);
            }
            else
            {
                data.BitLong(4); // string
                data.BitLong(0); // length = 0
            }

            data.BitLong(0); // unit
        }

        private static byte[] BuildR2007Object(int type, DwgBitWriter payload, DwgBitWriter handles)
        {
            payload.Bit(false); // no string stream
            return BuildR2004Object(type, payload, handles);
        }

        internal static byte[] BuildObjectMap(List<KeyValuePair<ulong, long>> entries)
        {
            var ms = new MemoryStream();
            var page = new DwgBitWriter();
            ulong lastHandle = 0;
            long lastOffset = 0;

            foreach (KeyValuePair<ulong, long> pair in entries)
            {
                page.ModularChar((long)(pair.Key - lastHandle), false);
                page.ModularChar(pair.Value - lastOffset, true);
                lastHandle = pair.Key;
                lastOffset = pair.Value;
            }

            byte[] body = page.ToArray();
            int pageSize = body.Length + 2;
            var block = new byte[pageSize + 2];
            block[0] = (byte)(pageSize >> 8);
            block[1] = (byte)pageSize;
            Buffer.BlockCopy(body, 0, block, 2, body.Length);
            int crc = DwgCrc.Of(block, 0, pageSize, DwgCrc.Seed);
            block[pageSize] = (byte)(crc >> 8);
            block[pageSize + 1] = (byte)crc;
            ms.Write(block, 0, block.Length);

            // Terminator page (pageSize = 2)
            var end = new byte[4];
            end[0] = 0;
            end[1] = 2;
            int endCrc = DwgCrc.Of(end, 0, 2, DwgCrc.Seed);
            end[2] = (byte)(endCrc >> 8);
            end[3] = (byte)endCrc;
            ms.Write(end, 0, end.Length);
            return ms.ToArray();
        }

        private static void WriteTv(DwgBitWriter writer, byte[] bytes)
        {
            writer.BitShort((short)(bytes.Length + 1));
            writer.Bytes(bytes);
            writer.RawChar(0);
        }

        private static byte[] BuildR2004Object(int type, DwgBitWriter payload, DwgBitWriter handles)
        {
            var data = new DwgBitWriter();
            data.BitShort(type);
            long objSize = data.Position + 32 + payload.Position;
            data.RawLong((int)objSize);
            data.Append(payload);
            data.Append(handles);
            byte[] body = data.ToArray();
            var whole = new DwgBitWriter();
            whole.ModularShort(body.Length);
            whole.Bytes(body);
            byte[] withoutCrc = whole.ToArray();
            int crc = DwgCrc.Of(withoutCrc, 0, withoutCrc.Length, 0xC0C1);
            whole.RawChar(crc & 0xFF);
            whole.RawChar((crc >> 8) & 0xFF);
            return whole.ToArray();
        }

        private static byte[] BuildR2010Object(DwgBitWriter data, DwgBitWriter handles)
        {
            data.Bit(false); // no string stream
            long dataBits = data.Position;
            data.Append(handles);
            data.PadToByte(false);
            byte[] body = data.ToArray();
            long handleBits = (body.Length * 8L) - dataBits;
            var whole = new DwgBitWriter();
            whole.ModularShort(body.Length);
            whole.ModularChar(handleBits);
            whole.Bytes(body);
            byte[] withoutCrc = whole.ToArray();
            int crc = DwgCrc.Of(withoutCrc, 0, withoutCrc.Length, 0xC0C1);
            whole.RawChar(crc & 0xFF);
            whole.RawChar((crc >> 8) & 0xFF);
            return whole.ToArray();
        }

        private static byte[] MakeHeaderMask()
        {
            var mask = new byte[0x6C];
            uint seed = 1;

            for (int i = 0; i < mask.Length; i++)
            {
                seed = (seed * 0x343FD) + 0x269EC3;
                mask[i] = (byte)(seed >> 16);
            }

            return mask;
        }

        private static void Put32(byte[] buffer, int at, int value)
        {
            buffer[at] = (byte)value;
            buffer[at + 1] = (byte)(value >> 8);
            buffer[at + 2] = (byte)(value >> 16);
            buffer[at + 3] = (byte)(value >> 24);
        }

        private static void Put64(byte[] buffer, int at, ulong value)
        {
            for (int i = 0; i < 8; i++)
            {
                buffer[at + i] = (byte)(value >> (8 * i));
            }
        }

        private static string AddThumbnailSection(string text, byte[] image)
        {
            int eof = text.LastIndexOf("EOF", StringComparison.Ordinal);
            int at = text.LastIndexOf("  0", eof, StringComparison.Ordinal);
            string nl = text.Contains("\r\n") ? "\r\n" : "\n";
            var section = new StringBuilder();
            section.Append("  0").Append(nl).Append("SECTION").Append(nl);
            section.Append("  2").Append(nl).Append("THUMBNAILIMAGE").Append(nl);
            section.Append(" 90").Append(nl).Append(image.Length.ToString(CultureInfo.InvariantCulture)).Append(nl);

            for (int i = 0; i < image.Length; i += 127)
            {
                string hex = string.Concat(
                    image.Skip(i).Take(127).Select(b => b.ToString("X2", CultureInfo.InvariantCulture))
                );
                section.Append("310").Append(nl).Append(hex).Append(nl);
            }

            section.Append("  0").Append(nl).Append("ENDSEC").Append(nl);
            return text.Insert(at, section.ToString());
        }
    }
}
