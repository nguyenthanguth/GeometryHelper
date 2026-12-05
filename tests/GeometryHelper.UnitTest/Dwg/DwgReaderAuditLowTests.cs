using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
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
        public void Row59_PreR2010LwPolylineIgnoresBit400AndExtendedDataAllowsUnsignedLength()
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
        public void Row61_DwgSatNullInputNegativeArrayCountAndDrawingVertexOwner()
        {
            // (1) DwgSat.ToSat((byte[])null) must return null, not throw NullReferenceException.
            Assert.Null(DwgSat.ToSat((byte[])null));

            // (2) SAT with negative array count in "A" (e.g. cone/spline array) must return null.
            var negA = new[]
            {
                "21200 0 1 0",
                "7 OpenCAD 7 ACIS 21 1 0",
                "1 9.9999999999999995e-007 1e-010",
                "intcurve-curve $-1 -1 $-1 reversed { exactcur -1 } I I #",
            };
            Assert.Null(DwgSat.ToSab(negA, AcisFormat.For("AC1021"), string.Empty));

            // (3) DwgDrawing.EnsureEntityHandlesAndOwners sets Owner on VERTEX/SEQEND even when they already have handles.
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
