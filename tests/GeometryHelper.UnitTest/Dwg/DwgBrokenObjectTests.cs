using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// The objects of a DWG that are broken, and the entities that are not read, are named by class and count: on the
    /// drawing, in what a DWG saved of it leaves out and in what a save in a version tells.
    /// </summary>
    public class DwgBrokenObjectTests
    {
        // A drawing of R2000, whose objects stand in the file as they are, with the data of its one line spoilt.
        private static byte[] WithABrokenLine()
        {
            DxfDatabase db = DxfDatabase.Parse(
                "0\nSECTION\n2\nENTITIES\n0\nLINE\n8\n0\n10\n0\n20\n0\n11\n30\n21\n20\n"
                    + "0\nCIRCLE\n8\n0\n10\n5\n20\n5\n40\n2\n0\nENDSEC\n0\nEOF\n"
            );
            byte[] dwg = DwgWriter.ToDwg(db, "AC1015");
            DxfDatabase read = DwgReader.Open(new MemoryStream(dwg));
            ulong line = Convert.ToUInt64(((DxfEntity)read.ModelSpace.Single(o => o is DxfLine)).Handle, 16);
            long at = DwgContainer.Read(dwg).ObjectMap.Single(p => p.Key == line).Value;
            dwg[at + 8] ^= 0xFF;
            return dwg;
        }

        [Fact]
        public void ABrokenObject_IsListedAmongWhatTheReadingLeftOut()
        {
            byte[] dwg = WithABrokenLine();

            DxfUnread broken = Assert.Single(DwgReader.Open(new MemoryStream(dwg)).Unread, u => u.ObjectType == "LINE");

            Assert.NotNull(broken.Handle);
            Assert.StartsWith("a broken object was left out: ", broken.Reason);
            DxfDatabase recovered = DwgReader.Recover(new MemoryStream(dwg), out _);
            Assert.Equal(broken.Handle, Assert.Single(recovered.Unread, u => u.ObjectType == "LINE").Handle);
        }

        [Fact]
        public void ABrokenObject_IsNamedOnTheDrawingAndWhereverItIsLeftOut()
        {
            DxfDatabase db = DwgReader.Open(new MemoryStream(WithABrokenLine()));

            Assert.Equal("LINE 1", Named(db.BrokenObjects));
            Assert.Single(db.ModelSpace);
            DwgWriter.ToDwg(db, "AC1032", out IDictionary<string, int> leftOut);
            Assert.Equal(1, leftOut["LINE"]);

            using (var saved = new MemoryStream())
            {
                IReadOnlyList<string> told = db.Save(saved, "AC1015");
                Assert.Contains("Broken objects of the DWG are left out: LINE 1.", string.Join(" ", told));
            }
        }

        [Fact]
        public void AnEntityNoBlockOwnsAnyMore_IsNamedAsBroken()
        {
            // Three lines of a block, the handles of the first two nought: the chain of R2000 ends at the first, and the
            // second, which names no owner, was in no block and named nowhere.
            var db = new DxfDatabase("AC1015");
            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            var handles = new List<ulong>();

            for (int i = 0; i < 3; i++)
            {
                var line = new DxfLine(new GeoPoint3(i, 0.0, 0.0), new GeoPoint3(i, 5.0, 0.0));
                block.AppendEntity(line);
                handles.Add(Convert.ToUInt64(line.Handle, 16));
            }

            byte[] dwg = DwgWriter.ToDwg(db, "AC1015");

            foreach (KeyValuePair<ulong, long> at in DwgContainer.Read(dwg).ObjectMap.Where(p => p.Key < handles[2]))
            {
                if (handles.Contains(at.Key))
                {
                    LoseTheHandles(dwg, at.Value);
                }
            }

            DxfDatabase read = DwgReader.Open(new MemoryStream(dwg));

            Assert.Equal(2, read.BlockTable["B"].OfType<DxfLine>().Count());
            Assert.Equal("LINE 1", Named(read.BrokenObjects));
        }

        // Makes nought of the handles an object of R2000 ends with, its check sum made anew.
        private static void LoseTheHandles(byte[] dwg, long offset)
        {
            var head = new DwgBitReader(dwg, offset * 8, dwg.LongLength * 8);
            long size = head.ModularShort();
            long start = head.Position / 8;
            head.BitShort();
            long bit = (start * 8) + (uint)head.RawLong();

            for (; bit < (start + size) * 8; bit++)
            {
                dwg[bit / 8] &= (byte)~(0x80 >> (int)(bit % 8));
            }

            int crc = DwgCrc.Of(dwg, offset, start - offset + size, DwgCrc.Seed);
            dwg[start + size] = (byte)crc;
            dwg[start + size + 1] = (byte)(crc >> 8);
        }

        [Fact]
        public void AWholeDrawing_HasNoBrokenObjects()
        {
            DxfDatabase db = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg("surfaces_AC1032")));

            Assert.Empty(db.BrokenObjects);
            Assert.Empty(db.UnreadEntityCounts);
        }

        [Fact]
        public void AutoCadsHelices_AreRead()
        {
            DxfDatabase db = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg("helices_AC1024")));

            Assert.Empty(db.UnreadEntityCounts);
            Assert.Equal(2, db.ModelSpace.OfType<DxfHelix>().Count());
            Assert.All(db.ModelSpace.OfType<DxfHelix>(), h => Assert.Single(h.GetGeometry()));
        }

        private static string Named(IReadOnlyDictionary<string, int> counts) =>
            string.Join(", ", counts.Select(p => p.Key + " " + p.Value));
    }
}
