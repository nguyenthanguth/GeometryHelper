using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// Regression tests for size-S low-severity DWG reader/container/SAT/drawing findings (rows 54, 59, 61).
    /// </summary>
    public class DwgReaderAuditLowTests
    {
        [Fact]
        public void Row54_R2007EncryptedSummaryInfo_OpensDrawingWithoutSummaryInfo()
        {
            // Build an AC1021 DWG whose AcDb:SummaryInfo section descriptor has Encrypted = 1 (properties-only encryption).
            // ReadR21 must skip SummaryInfo cleanly instead of throwing NotSupportedException.
            var db = new DxfDatabase("AC1021")
            {
                SummaryInfo = new DxfDatabaseSummaryInfoBuilder { Title = "Secret" }.ToDatabaseSummaryInfo(),
            };
            byte[] dwg = DwgWriter.ToDwg(db, "AC1021");
            // Verify baseline reads SummaryInfo.
            Assert.NotNull(DwgContainer.Read(dwg).SummaryInfo);

            // Re-pack the same AC1021 container with SummaryInfo's Encrypted flag set to 1 in the section map?
            // Easier: build a container via DwgContainerWriter21 is internal, or patch AcDb:SummaryInfo Encrypted=1.
            // Wait: DwgContainerWriter21 writes Encrypted = 0; let's verify by setting security = 2 and Encrypted = 1 in
            // an AC1021 container built from dwg's sections? Actually let's check if DwgContainer.ReadR21 checks Encrypted!
            // Build an AC1021 file with Encrypted = 1 on AcDb:SummaryInfo by unpacking/repacking section map.
            byte[] encrypted = SetR2007SectionEncrypted(dwg, "AcDb:SummaryInfo");
            DwgContainer opened = DwgContainer.Read(encrypted);

            Assert.Equal("AC1021", opened.Version);
            Assert.Null(opened.SummaryInfo);
        }

        [Fact]
        public void Row59Part1_PreR2010LwPolylineIgnoresBit400()
        {
            // (1) Pre-R2010 (AC1018) LWPOLYLINE with flags bit 0x400 set: must NOT read idCount.
            var payload = new DwgBitWriter();
            var handles = new DwgBitWriter();
            payload.Handle(0, 0x100);
            payload.BitShort(0); // EED
            payload.Bit(false); // proxy
            payload.Bits2(2); // model space
            payload.BitLong(0); // reactors
            payload.Bit(true); // no xdic
            payload.BitShort(256);
            payload.BitDouble(1.0);
            payload.Bits2(0);
            payload.Bits2(0);
            payload.BitShort(0);
            payload.RawChar(29);
            handles.Handle(5, 0x10); // layer

            payload.BitShort(0x400); // bit 0x400 set on AC1018 (pre-R2010!)
            payload.BitLong(2); // 2 vertices (NO idCount follows in R2004!)
            payload.RawDouble(1.5);
            payload.RawDouble(2.5);
            payload.BitDoubleDefault(10.5, 1.5);
            payload.BitDoubleDefault(20.5, 2.5);

            byte[] lwObj = BuildR2004Object(0x4D, payload, handles);
            DwgObject readLw = new DwgObjectReader(lwObj, new List<DwgClass>(), "AC1018").Read(0x100, 0);
            Assert.True(readLw.Decoded);
            Assert.Equal(2, (int)readLw.Body.First(g => g.Code == 90).Value);
            Assert.Equal(1.5, (double)readLw.Body.First(g => g.Code == 10).Value, 6);
        }

        [Fact]
        public void Row59Part3_MultileaderContextWithBothTextAndBlockContentReadsCleanly()
        {
            // Build an AC1032 MULTILEADER (class 500) whose context data sets BOTH has_content_text = true
            // AND has_content_block = true. ReadMultiLeaderContext must read both blocks without misaligning.
            var classes = new List<DwgClass>
            {
                new DwgClass
                {
                    Number = 500,
                    DxfName = Encoding.ASCII.GetBytes("MULTILEADER"),
                    IsEntity = true,
                },
            };

            var data = new DwgBitWriter();
            var handles = new DwgBitWriter();
            data.ObjectType(500);
            data.Handle(0, 0x200);
            data.BitShort(0); // EED
            data.Bit(false); // proxy
            data.Bits2(2); // model space
            data.BitLong(0); // reactors
            data.Bit(true); // no xdic
            data.Bit(false); // hasBinary
            data.BitShort(256); // color
            data.BitDouble(1.0); // ltscale
            data.Bits2(0); // lt
            data.Bits2(0); // plotstyle
            data.RawChar(0); // material
            data.Bits2(0); // shadow
            data.Bit(false);
            data.Bit(false);
            data.Bit(false);
            data.BitShort(0); // invisibility
            data.RawChar(29); // lw
            handles.Handle(5, 0x10); // layer

            // ReadMultiLeader (R2018): version = 2
            data.BitShort(2);
            // ReadMultiLeaderContext: 0 leader roots
            data.BitLong(0);
            data.BitDouble(1.0); // 40 overall scale
            data.Point3(new[] { 0.0, 0.0, 0.0 }); // 10 content base
            data.BitDouble(2.5); // 41 text height
            data.BitDouble(1.0); // 140 arrowhead size
            data.BitDouble(0.5); // 145 landing gap
            data.BitShort(1); // 174
            data.BitShort(1); // 175
            data.BitShort(0); // 176
            data.BitShort(0); // 177

            // has_content_text = true
            data.Bit(true);
            // T() reads from string stream (empty string when _strings == null)
            data.Point3(new[] { 0.0, 0.0, 1.0 }); // 11 normal
            handles.Handle(5, 0x20); // 340 text style
            data.Point3(new[] { 1.0, 2.0, 0.0 }); // 12 location
            data.Point3(new[] { 1.0, 0.0, 0.0 }); // 13 direction
            data.BitDouble(0.0); // 42 rotation
            data.BitDouble(0.0); // 43 width
            data.BitDouble(0.0); // 44 height
            data.BitDouble(1.0); // 45 line spacing factor
            data.BitShort(1); // 170 line spacing style
            WriteR2004Colour(data, 256); // 90 text colour
            data.BitShort(1); // 171 alignment
            data.BitShort(1); // 172 flow direction
            WriteR2004Colour(data, 256); // 91 bg fill colour
            data.BitDouble(1.5); // 141 bg scale
            data.BitLong(0); // 92 bg transparency
            data.Bit(false); // 291 bg fill
            data.Bit(false); // 292 bg mask
            data.BitShort(0); // 173 column type
            data.Bit(false); // 293 text height auto
            data.BitDouble(0.0); // 142 column width
            data.BitDouble(0.0); // 143 column gutter
            data.Bit(false); // 294 column flow reversed
            data.BitLong(0); // 0 column heights
            data.Bit(false); // 295 word break

            // has_content_block = true (BOTH text AND block!)
            data.Bit(true);
            handles.Handle(5, 0x77); // 341 block handle
            data.Point3(new[] { 0.0, 0.0, 1.0 }); // 14 block normal
            data.Point3(new[] { 5.0, 6.0, 0.0 }); // 15 block location
            data.Point3(new[] { 1.0, 1.0, 1.0 }); // 16 block scale
            data.BitDouble(0.0); // 46 block rotation
            WriteR2004Colour(data, 256); // 93 block colour

            for (int i = 0; i < 16; i++)
            {
                data.BitDouble(i % 5 == 0 ? 1.0 : 0.0); // 47 identity transform
            }

            // Remaining context fields
            data.Point3(new[] { 0.0, 0.0, 0.0 }); // 110 base point
            data.Point3(new[] { 1.0, 0.0, 0.0 }); // 111 base dir
            data.Point3(new[] { 0.0, 1.0, 0.0 }); // 112 base vertical
            data.Bit(false); // 297 normal reversed
            data.BitShort(9); // 273 top (R2010+)
            data.BitShort(9); // 272 bottom (R2010+)

            // Remaining ReadMultiLeader fields
            handles.Handle(5, 0x30); // 340 leader style
            data.BitLong(0); // 90 property override flags
            data.BitShort(1); // 170 leader type
            WriteR2004Colour(data, 256); // 91 leader line colour
            handles.Handle(5, 0x0); // 341 linetype
            data.BitLong(-1); // 171 lineweight
            data.Bit(true); // 290 enable landing
            data.Bit(true); // 291 enable dogleg
            data.BitDouble(8.0); // 41 dogleg length
            handles.Handle(5, 0x0); // 342 arrowhead
            data.BitDouble(1.0); // 42 arrowhead size
            data.BitShort(2); // 172 content type
            handles.Handle(5, 0x20); // 343 text style
            data.BitShort(1); // 173 text left attachment
            data.BitShort(1); // 95 text right attachment
            data.BitShort(1); // 174 text angle type
            data.BitShort(1); // 175 text alignment type
            WriteR2004Colour(data, 256); // 92 text colour
            data.Bit(false); // 292 enable frame text
            handles.Handle(5, 0x77); // 344 block content
            WriteR2004Colour(data, 256); // 93 block colour
            data.Point3(new[] { 1.0, 1.0, 1.0 }); // 10 block scale
            data.BitDouble(0.0); // 43 block rotation
            data.BitShort(0); // 176 block connection type
            data.Bit(false); // 293 is annotative
            data.BitLong(0); // 0 block attribute labels
            data.Bit(false); // 294 text dir negative
            data.BitShort(0); // 178 IPE align
            data.BitShort(1); // 179 text attachment point
            data.BitDouble(1.0); // 45 scale
            data.BitShort(0); // 271 text attachment direction (R2010+)
            data.BitShort(9); // 272 bottom (R2010+)
            data.BitShort(9); // 273 top (R2010+)
            data.Bit(false); // 295 extend leader to text (R2013+)

            byte[] obj = BuildR2010Object(data, handles);
            DwgObject read = new DwgObjectReader(obj, classes, "AC1032").Read(0x200, 0);

            Assert.True(read.Decoded);
            Assert.Contains(read.Body, g => g.Code == 290 && g.Value is int v && v == 1);
            Assert.Contains(read.Body, g => g.Code == 296 && g.Value is int v && v == 1);
            Assert.Contains(read.Body, g => g.Code == 341 && g.Value is ulong h && h == 0x77UL);
        }

        [Fact]
        public void Row60Part1_ReadR15HandlesNonContiguousSectionLocators()
        {
            // Take a metric AC1015 DWG (sections 0..5, section 4 = Template/Measurement = 1) and rewrite its R15 file
            // header to declare only 4 sections with non-contiguous IDs {0, 1, 2, 4} (omitting section 3).
            // ReadR15 must still record section 4 and read Measurement == 1.
            var db = new DxfDatabase("AC1015");
            string metricDxf = db.ToText()
                .Replace("\r\n", "\n")
                .Replace("$MEASUREMENT\n 70\n0", "$MEASUREMENT\n 70\n1")
                .Replace("$MEASUREMENT\n  70\n     0", "$MEASUREMENT\n  70\n     1");
            byte[] valid = DwgWriter.ToDwg(metricDxf, "AC1015");
            Assert.Equal(1, DwgContainer.Read(valid).Measurement);

            int origCount = BitConverter.ToInt32(valid, 0x15);
            var kept = new List<(byte Num, uint Seeker, uint Size)>();

            for (int i = 0; i < origCount; i++)
            {
                int at = 0x19 + (i * 9);
                byte num = valid[at];
                uint seeker = BitConverter.ToUInt32(valid, at + 1);
                uint size = BitConverter.ToUInt32(valid, at + 5);

                if (num == 0 || num == 1 || num == 2 || num == 4)
                {
                    kept.Add((num, seeker, size));
                }
            }

            Assert.Equal(4, kept.Count);
            byte[] patched = (byte[])valid.Clone();
            BitConverter.GetBytes(kept.Count).CopyTo(patched, 0x15);

            for (int i = 0; i < kept.Count; i++)
            {
                int at = 0x19 + (i * 9);
                patched[at] = kept[i].Num;
                BitConverter.GetBytes(kept[i].Seeker).CopyTo(patched, at + 1);
                BitConverter.GetBytes(kept[i].Size).CopyTo(patched, at + 5);
            }

            int crcAt = 0x19 + (kept.Count * 9);
            int[] masks = { 0, 0, 0, 0xA598, 0x8101, 0x3CC4, 0x8461 };
            int crc = DwgCrc.Of(patched, 0, crcAt, 0) ^ masks[kept.Count];
            patched[crcAt] = (byte)crc;
            patched[crcAt + 1] = (byte)(crc >> 8);
            // Copy the 16-byte FileHeaderEnd sentinel right after the new CRC.
            int origSentinelAt = 0x19 + (origCount * 9) + 2;
            Buffer.BlockCopy(valid, origSentinelAt, patched, crcAt + 2, 16);

            DwgContainer read = DwgContainer.Read(patched);
            Assert.Equal(1, read.Measurement);
        }

        [Fact]
        public void Row60Part2_DwgReaderOpenChecksCancellationBeforeReadingFile()
        {
            string missingPath = Path.Combine(
                Path.GetTempPath(),
                "gh-row60-never-exists-" + Guid.NewGuid().ToString("N") + ".dwg"
            );

            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();
                Assert.Throws<OperationCanceledException>(() => DwgReader.Open(missingPath, null, null, cts.Token));
            }
        }

        [Fact]
        public void Row60Part3_SummaryInfoReadPreservesLastCharWhenTrailingNulIsAbsent()
        {
            foreach (bool unicode in new[] { true, false })
            {
                var ms = new MemoryStream();
                // 8 texts: Title = "ABC" WITHOUT trailing NUL terminator, remaining 7 empty (length 0).
                ms.WriteByte(3);
                ms.WriteByte(0);
                byte[] titleBytes = unicode ? Encoding.Unicode.GetBytes("ABC") : Encoding.ASCII.GetBytes("ABC");
                ms.Write(titleBytes, 0, titleBytes.Length);

                for (int i = 1; i < 8; i++)
                {
                    ms.WriteByte(0);
                    ms.WriteByte(0);
                }

                // 6 x 32-bit dates/times + 16-bit custom count (0) + 2 x 32-bit trailing zeros.
                ms.Write(new byte[(6 * 4) + 2 + 8], 0, (6 * 4) + 2 + 8);

                DwgSummaryInfo.Fields fields = DwgSummaryInfo.Read(ms.ToArray(), unicode);
                Assert.NotNull(fields);
                Assert.Equal("ABC", Encoding.UTF8.GetString(fields.Texts[0]));
            }
        }

        [Fact]
        public void Row60Part4_R2004ReadSectionMapRejectsNegativeSectionCount()
        {
            byte[] valid = DwgWriter.ToDwg(new DxfDatabase("AC1032"), "AC1032");
            byte[] crafted = BuildAc1032WithNegativeSectionMapCount(valid);

            // DwgContainer.SectionsOf calls ReadSectionMap directly: on base, negative count returned an empty list!
            FormatException ex = Assert.Throws<FormatException>(() => DwgContainer.SectionsOf(crafted, out _));
            Assert.Contains("section map", ex.Message, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void Row61Part1_DwgSatToSatNullReturnsNull()
        {
            // DwgSat.ToSat((byte[])null) must return null, not throw NullReferenceException.
            Assert.Null(DwgSat.ToSat((byte[])null));
        }

        [Fact]
        public void Row61Part2_DwgSatToSabRejectsNegativeArrayCount()
        {
            // Verify baseline exactsur with count 0 succeeds, while negative count -1 in grammar "A" is rejected.
            var validA = new[]
            {
                "21200 0 1 0",
                "7 OpenCAD 7 ACIS 21 1 0",
                "1 9.9999999999999995e-007 1e-010",
                "spline-surface $-1 -1 $-1 reversed { exactsur full nullbs 0 0 0 0 0 0 0 I I I I } I I I I #",
            };
            Assert.NotNull(DwgSat.ToSab(validA, AcisFormat.For("AC1021"), string.Empty));

            var negA = new[]
            {
                "21200 0 1 0",
                "7 OpenCAD 7 ACIS 21 1 0",
                "1 9.9999999999999995e-007 1e-010",
                "spline-surface $-1 -1 $-1 reversed { exactsur full nullbs 0 -1 0 0 0 0 0 I I I I } I I I I #",
            };
            Assert.Null(DwgSat.ToSab(negA, AcisFormat.For("AC1021"), string.Empty));
        }

        [Fact]
        public void Row61Part3_DrawingEnsureEntityHandlesSetsOwnerOnExistingVertexAndSeqEnd()
        {
            // DwgDrawing.EnsureEntityHandlesAndOwners sets Owner on VERTEX/SEQEND even when they already have handles.
            string dxf = string.Join(
                "\n",
                "0",
                "SECTION",
                "2",
                "ENTITIES",
                "0",
                "POLYLINE",
                "5",
                "100",
                "100",
                "AcDbEntity",
                "8",
                "0",
                "100",
                "AcDb2dPolyline",
                "66",
                "1",
                "0",
                "VERTEX",
                "5",
                "101",
                "100",
                "AcDbEntity",
                "8",
                "0",
                "100",
                "AcDbVertex",
                "100",
                "AcDb2dVertex",
                "10",
                "0.0",
                "20",
                "0.0",
                "30",
                "0.0",
                "0",
                "SEQEND",
                "5",
                "102",
                "100",
                "AcDbEntity",
                "8",
                "0",
                "0",
                "ENDSEC",
                "0",
                "EOF"
            );
            DwgDrawing drawing = DwgDrawing.Parse(dxf);
            ulong seed = 0x200;
            drawing.EnsureEntityHandlesAndOwners(0x1F, 0x1B, () => seed++);
            DwgRecord pline = drawing.Entities.Single(e => e.Type == "POLYLINE");

            Assert.Equal(0x100UL, pline.Owned[0].Owner);
            Assert.Equal(0x100UL, pline.SeqEnd.Owner);
        }

        [Fact]
        public void Row61Part4_Acis4EmptyAttributeNameLiftsCleanly()
        {
            // ACIS 4.00 int64_attrib with empty attribute name (length == 0) must lift cleanly to SAB.
            var emptyNameSat = new[]
            {
                "400 0 1 0",
                "7 OpenCAD 8 ACIS 4.0 1 0",
                "1 9.9999999999999995e-007 1e-010",
                "int64_attrib-name_attrib-gen-attrib $-1 $-1 $-1 $-1 copy keep_all ignore 0 42 #",
            };
            byte[] sab = DwgSat.ToSab(emptyNameSat, AcisFormat.For("AC1021"), string.Empty);
            Assert.NotNull(sab);
            string back = DwgSat.ToSat(sab);
            Assert.NotNull(back);
            Assert.Contains("@0  42", back);
        }

        [Fact]
        public void Row61Part5_Acis4ShiftedPointerOverflowIsRejected()
        {
            // ACIS 4.00 pointer $2147483647 must not overflow int to $-2147483648 when shifted by +1.
            var overflowPointerSat = new[]
            {
                "400 0 1 0",
                "7 OpenCAD 8 ACIS 4.0 1 0",
                "1 9.9999999999999995e-007 1e-010",
                "point $2147483647 0 0 0 #",
            };
            Assert.Null(DwgSat.ToSab(overflowPointerSat, AcisFormat.For("AC1021"), string.Empty));
        }

        private static void WriteR2004Colour(DwgBitWriter data, int index)
        {
            int rgb =
                index == 256 ? unchecked((int)0xC0000000)
                : index == 0 ? unchecked((int)0xC1000000)
                : unchecked((int)0xC3000000) | (index & 0xFF);
            data.BitShort(index);
            data.BitLong(rgb);
            data.RawChar(0);
        }

        private static byte[] BuildR2010Object(DwgBitWriter data, DwgBitWriter handles)
        {
            data.Bit(false);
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

        private static byte[] BuildAc1032WithNegativeSectionMapCount(byte[] valid)
        {
            var copy = (byte[])valid.Clone();
            var mask = new byte[0x6C];
            uint seed = 1;

            for (int i = 0; i < mask.Length; i++)
            {
                seed = (seed * 0x343FD) + 0x269EC3;
                mask[i] = (byte)(seed >> 16);
            }

            var head = new byte[0x6C];

            for (int i = 0; i < head.Length; i++)
            {
                head[i] = (byte)(copy[0x80 + i] ^ mask[i]);
            }

            long pageMapAt = BitConverter.ToInt64(head, 0x54) + 0x100;
            uint sectionMapId = BitConverter.ToUInt32(head, 0x5C);
            int pmPlain = BitConverter.ToInt32(copy, (int)pageMapAt + 4);
            int pmComp = BitConverter.ToInt32(copy, (int)pageMapAt + 8);
            var pmData = new byte[pmPlain];
            DwgLz77.Decompress(copy, pageMapAt + 20, pmComp, pmData);

            long smAt = -1;
            long run = 0x100;

            for (int i = 0; i + 8 <= pmData.Length; i += 8)
            {
                int num = BitConverter.ToInt32(pmData, i);
                int sz = BitConverter.ToInt32(pmData, i + 4);

                if (num == (int)sectionMapId)
                {
                    smAt = run;
                    break;
                }

                run += sz;

                if (num < 0)
                {
                    i += 16;
                }
            }

            Assert.True(smAt >= 0x100);

            // Write a valid compressed 20-byte SectionMap system page whose count is -1 (0xFFFFFFFF) at smAt.
            var badSm = new byte[20];
            BitConverter.GetBytes(-1).CopyTo(badSm, 0);
            byte[] packed = DwgLz77.Compress(badSm, 0, badSm.Length);
            var smHead = new byte[20];
            BitConverter.GetBytes(0x4163003Bu).CopyTo(smHead, 0);
            BitConverter.GetBytes(badSm.Length).CopyTo(smHead, 4);
            BitConverter.GetBytes(packed.Length).CopyTo(smHead, 8);
            BitConverter.GetBytes(2u).CopyTo(smHead, 12);
            uint sumSeed = DwgCrc.OfPage(smHead, 0, 20, 0);
            BitConverter.GetBytes(DwgCrc.OfPage(packed, 0, packed.Length, sumSeed)).CopyTo(smHead, 16);

            Buffer.BlockCopy(smHead, 0, copy, (int)smAt, 20);
            Buffer.BlockCopy(packed, 0, copy, (int)smAt + 20, packed.Length);
            return copy;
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

        private static byte[] SetR2007SectionEncrypted(byte[] dwg, string sectionName)
        {
            var copy = (byte[])dwg.Clone();
            byte[] coded = Deinterleave239(copy, 0x80, 3, 3 * 239);
            int size = BitConverter.ToInt32(coded, 0x18);
            int length = size < 0 ? -size : size;
            var headerPlain = new byte[0x110];

            if (size < 0)
            {
                Buffer.BlockCopy(coded, 0x20, headerPlain, 0, length);
            }
            else
            {
                DwgLz21.Decompress(coded, 0x20, length, headerPlain);
            }

            long pagesMapAt = BitConverter.ToInt64(headerPlain, 0x38);
            long pmComp = BitConverter.ToInt64(headerPlain, 0x50);
            long pmPlain = BitConverter.ToInt64(headerPlain, 0x58);
            long pmRepeat = BitConverter.ToInt64(headerPlain, 0x18);
            long smId = BitConverter.ToInt64(headerPlain, 0xC0);
            long smComp = BitConverter.ToInt64(headerPlain, 0xB0);
            long smPlain = BitConverter.ToInt64(headerPlain, 0xC8);
            long smRepeat = BitConverter.ToInt64(headerPlain, 0xD8);
            ulong seed = (ulong)BitConverter.ToInt64(headerPlain, 0xF0);

            byte[] pm = ReadSys21(copy, pagesMapAt, pmComp, pmPlain, pmRepeat);
            long smAt = 0;
            long run = 0;

            for (int i = 0; i + 16 <= pm.Length; i += 16)
            {
                long sz = BitConverter.ToInt64(pm, i);
                long id = BitConverter.ToInt64(pm, i + 8);

                if (id == smId)
                {
                    smAt = run;
                    break;
                }

                run += sz;
            }

            byte[] sm = ReadSys21(copy, smAt, smComp, smPlain, smRepeat);
            int pos = 0;

            while (pos + 64 <= sm.Length)
            {
                long nameLen = BitConverter.ToInt64(sm, pos + 32);
                long pageCount = BitConverter.ToInt64(sm, pos + 56);
                string name = Encoding.Unicode.GetString(sm, pos + 64, (int)nameLen & ~1).TrimEnd('\0');

                if (name == sectionName)
                {
                    BitConverter.GetBytes(1L).CopyTo(sm, pos + 16);
                }

                pos += 64 + (int)nameLen + (int)(pageCount * 56);
            }

            long newSmOffset = copy.Length - 0x480;
            int aligned = (sm.Length + 7) & ~7;
            int blocks = (aligned + 238) / 239;
            int packedLen = (blocks * 255 + 31) & ~31;
            byte[] encodedSm = DwgReedSolomon.Of239.Interleave(sm, blocks);
            var paddedSm = new byte[packedLen];
            Buffer.BlockCopy(encodedSm, 0, paddedSm, 0, encodedSm.Length);
            ulong smCrc = DwgCrc.Of64(sm, 0, sm.Length, DwgCrc.Seed1(seed, sm.Length), true);

            var fileOut = new System.IO.MemoryStream();
            fileOut.Write(copy, 0, copy.Length);
            fileOut.Write(paddedSm, 0, paddedSm.Length);

            long totalPages = 0;
            var pmCopy = (byte[])pm.Clone();

            for (int i = 0; i + 16 <= pmCopy.Length; i += 16)
            {
                long sz = BitConverter.ToInt64(pmCopy, i);
                long id = BitConverter.ToInt64(pmCopy, i + 8);

                if (id == smId)
                {
                    BitConverter.GetBytes(0L).CopyTo(pmCopy, i + 8);
                }

                totalPages += sz;
            }

            var pmNew = new System.IO.MemoryStream();
            pmNew.Write(pmCopy, 0, pmCopy.Length);

            if (newSmOffset > totalPages)
            {
                pmNew.Write(BitConverter.GetBytes(newSmOffset - totalPages), 0, 8);
                pmNew.Write(BitConverter.GetBytes(0L), 0, 8);
            }

            pmNew.Write(BitConverter.GetBytes((long)paddedSm.Length), 0, 8);
            pmNew.Write(BitConverter.GetBytes(smId), 0, 8);
            byte[] pmNewBytes = pmNew.ToArray();

            long newPmOffset = fileOut.Length - 0x480;
            int pmAligned = (pmNewBytes.Length + 7) & ~7;
            int pmBlocks = (pmAligned + 238) / 239;
            int pmPackedLen = (pmBlocks * 255 + 31) & ~31;
            byte[] encodedPm = DwgReedSolomon.Of239.Interleave(pmNewBytes, pmBlocks);
            var paddedPm = new byte[pmPackedLen];
            Buffer.BlockCopy(encodedPm, 0, paddedPm, 0, encodedPm.Length);
            ulong pmCrc = DwgCrc.Of64(pmNewBytes, 0, pmNewBytes.Length, DwgCrc.Seed1(seed, pmNewBytes.Length), true);
            fileOut.Write(paddedPm, 0, paddedPm.Length);

            BitConverter.GetBytes(newPmOffset).CopyTo(headerPlain, 0x38);
            BitConverter.GetBytes((long)pmNewBytes.Length).CopyTo(headerPlain, 0x50);
            BitConverter.GetBytes((long)pmNewBytes.Length).CopyTo(headerPlain, 0x58);
            BitConverter.GetBytes(1L).CopyTo(headerPlain, 0x18);
            BitConverter.GetBytes(pmCrc).CopyTo(headerPlain, 0x10);
            BitConverter.GetBytes(pmCrc).CopyTo(headerPlain, 0x80);

            BitConverter.GetBytes((long)sm.Length).CopyTo(headerPlain, 0xB0);
            BitConverter.GetBytes((long)sm.Length).CopyTo(headerPlain, 0xC8);
            BitConverter.GetBytes(1L).CopyTo(headerPlain, 0xD8);
            BitConverter.GetBytes(smCrc).CopyTo(headerPlain, 0xD0);
            BitConverter.GetBytes(smCrc).CopyTo(headerPlain, 0xA8);

            // Recompute inner meta CRC at 0x108
            for (int i = 0x108; i < 0x110; i++)
            {
                headerPlain[i] = 0;
            }

            ulong innerCrc = DwgCrc.Of64(
                headerPlain,
                0,
                headerPlain.Length,
                DwgCrc.Seed2(0, headerPlain.Length),
                false
            );
            BitConverter.GetBytes(innerCrc).CopyTo(headerPlain, 0x108);

            // Update outer coded header (keep bytes 0..0x0F key/check untouched, set CRC at 0x10 and size=-0x110 at 0x18)
            var newCoded = (byte[])coded.Clone();
            BitConverter.GetBytes(-headerPlain.Length).CopyTo(newCoded, 0x18);
            Buffer.BlockCopy(headerPlain, 0, newCoded, 0x20, headerPlain.Length);
            ulong outerCrc = DwgCrc.Of64(
                newCoded,
                0x20,
                headerPlain.Length,
                DwgCrc.Seed2(0, headerPlain.Length),
                false
            );
            BitConverter.GetBytes(outerCrc).CopyTo(newCoded, 0x10);
            byte[] encodedMeta = DwgReedSolomon.Of239.Interleave(newCoded, 3);

            byte[] result = fileOut.ToArray();
            Buffer.BlockCopy(encodedMeta, 0, result, 0x80, encodedMeta.Length);
            return result;
        }

        private static byte[] Deinterleave239(byte[] file, long at, long blocks, long count)
        {
            var data = new byte[count];
            long m = 0;

            for (long j = 0; m < count; j++)
            {
                long from = at + j;

                for (int i = 0; i < 239 && m < count; i++, m++, from += blocks)
                {
                    data[m] = file[from];
                }
            }

            return data;
        }

        private static byte[] ReadSys21(byte[] file, long offset, long compLen, long plainLen, long repeat)
        {
            long aligned = (compLen + 7) & ~7L;
            long blocks = ((aligned * repeat) + 238) / 239;
            byte[] coded = Deinterleave239(file, 0x480 + offset, blocks, compLen);

            if (compLen == plainLen)
            {
                return coded;
            }

            var plain = new byte[plainLen];
            DwgLz21.Decompress(coded, 0, coded.Length, plain);
            return plain;
        }
    }
}
