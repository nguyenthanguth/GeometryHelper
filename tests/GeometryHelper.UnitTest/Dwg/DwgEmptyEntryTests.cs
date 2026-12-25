using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// A dictionary of a DWG with an entry of the handle 0, as the one AutoCAD keeps a layer state of an xref in, has no
    /// such entry once it is read: a DXF saved with it is one audit error in AutoCAD 2021 (eNullObjectId),
    /// and AutoCAD's own DXF of the drawing leaves the entry out.
    /// </summary>
    public class DwgEmptyEntryTests
    {
        [Fact]
        public void AnEntryOfTheHandleNought_IsNotInTheDrawingNorInItsDxf()
        {
            var db = new DxfDatabase("AC1015");
            var states = new DxfDBDictionary();
            db.NamedObjectsDictionary.SetAt("GHSTATES", states);
            var kept = new DxfXrecord();
            var empty = new DxfXrecord();
            states.SetAt("KEPT", kept);
            states.SetAt("GONE", empty);
            byte[] dwg = DwgWriter.ToDwg(db, "AC1015");

            // The writer leaves out an entry that names nothing, so the handle of one is made 0 in its bytes.
            Empty(dwg, ulong.Parse(empty.Handle, NumberStyles.HexNumber, CultureInfo.InvariantCulture));
            DxfDatabase read = DwgReader.Open(new MemoryStream(dwg));

            string saved = read.ToText().Replace("\r", string.Empty);
            Assert.Contains("\nKEPT\n", saved, StringComparison.Ordinal);
            Assert.DoesNotContain("\nGONE\n", saved, StringComparison.Ordinal);
        }

        // Makes 0 the soft owner reference to a handle of two bytes in an R2000 DWG, and sums its object again.
        private static void Empty(byte[] dwg, ulong handle)
        {
            Assert.InRange(handle, 0x100UL, 0xFFFFUL);
            int reference = 0x220000 | (int)handle;
            var found = new List<(long Bit, int Start, int End)>();
            int window = 0;

            for (long bit = 0; bit < dwg.Length * 8L; bit++)
            {
                window = ((window << 1) | ((dwg[bit >> 3] >> (7 - (int)(bit & 7))) & 1)) & 0xFFFFFF;

                if (
                    bit >= 23
                    && window == reference
                    && ObjectAround(dwg, (int)((bit - 23) >> 3), out int start, out int end)
                )
                {
                    found.Add((bit - 15, start, end));
                }
            }

            (long first, int from, int to) = Assert.Single(found);

            for (long bit = first; bit < first + 16; bit++)
            {
                dwg[bit >> 3] &= (byte)~(1 << (7 - (int)(bit & 7)));
            }

            int crc = DwgCrc.Of(dwg, from, to - from, DwgCrc.Seed);
            dwg[to] = (byte)crc;
            dwg[to + 1] = (byte)(crc >> 8);
        }

        // An object is its size in two bytes, so many bytes and their check sum.
        private static bool ObjectAround(byte[] dwg, int at, out int start, out int end)
        {
            for (start = at - 2; start >= Math.Max(0, at - 200); start--)
            {
                int size = dwg[start] | (dwg[start + 1] << 8);
                end = start + 2 + size;

                if (
                    size < 0x8000
                    && end > at + 2
                    && end + 2 <= dwg.Length
                    && DwgCrc.Of(dwg, start, end - start, DwgCrc.Seed) == (dwg[end] | (dwg[end + 1] << 8))
                )
                {
                    return true;
                }
            }

            end = 0;
            return false;
        }
    }
}
