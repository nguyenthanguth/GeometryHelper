using System;

namespace GeometryHelper.Dwg
{
    /// <content>
    /// What tells an object from other bytes, for the recovery of a file whose object map is lost: an object says its own
    /// size, type and handle, and ends with the check sum of all of them.
    /// </content>
    internal sealed partial class DwgObjectReader
    {
        /// <summary>The fewest bytes an object takes: its type and its handle.</summary>
        private const int SmallestObject = 3;

        /// <summary>The largest object looked for: the proxy graphics and the data of one object are far smaller.</summary>
        private const int LargestObject = 1 << 24;

        /// <summary>
        /// The head of the object at <paramref name="offset"/>, its check sum not looked at: its handle and the bytes it
        /// takes, its size and check sum with it. False where the bytes there cannot be an object: a size of nought or past
        /// the end of <paramref name="file"/>, a type no object has, a handle of nought or beyond 40 bits.
        /// </summary>
        public static bool TryHead(byte[] file, long offset, bool r2010, out ulong handle, out long total)
        {
            handle = 0;
            total = 0;

            if (offset < 0 || offset > file.LongLength - SmallestObject - 4)
            {
                return false;
            }

            var head = new DwgBitReader(file, offset * 8, Math.Min(file.LongLength, offset + 32) * 8);
            long size;
            long start;

            try
            {
                size = head.ModularShort();

                if (size < SmallestObject || size > LargestObject)
                {
                    return false;
                }

                if (r2010)
                {
                    head.ModularChar(false);
                }

                start = head.Position / 8;

                if (start + size + 2 > file.LongLength)
                {
                    return false;
                }

                var data = new DwgBitReader(file, start * 8, (start + size) * 8);
                int type;

                if (r2010)
                {
                    type = data.ObjectType();
                }
                else
                {
                    type = data.BitShort();
                    data.RawLong();
                }

                // The types of the specification, and those of the classes, numbered from 500.
                if (type <= 0 || (type > 0x52 && type < 500 && type != 0x1F2 && type != 0x1F3) || type > 4095)
                {
                    return false;
                }

                handle = data.Handle();
            }
            catch (FormatException)
            {
                return false;
            }

            total = start - offset + size + 2;
            return handle != 0 && handle < 1UL << 40;
        }

        /// <summary>Whether the last two bytes of the object of <paramref name="total"/> bytes at <paramref name="offset"/> are its check sum.</summary>
        public static bool HasItsCheckSum(byte[] file, long offset, long total)
        {
            int crc = file[offset + total - 2] | (file[offset + total - 1] << 8);
            return crc == DwgCrc.Of(file, offset, total - 2, DwgCrc.Seed);
        }
    }
}
