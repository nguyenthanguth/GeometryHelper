using System.Collections.Generic;

namespace GeometryHelper.Dxf
{
    internal sealed partial class DxfFile
    {
        /// <summary>
        /// The handles of the SPLINEs of a file just read in the periodic form; where <paramref name="asFile"/>, also those
        /// AutoCAD 2021 reads otherwise than their records say: those of the flag 2048, those with flags of fit data and no
        /// fit points, and those of control points whose flag 8 is not the one their heights suggest: all in one height and not
        /// flagged, or flagged and not all in one height. A spline in space not flagged is left as it stands: a tilted plane
        /// is not looked for, which costs the parsing of every spline in space. The records are read as they stand, no item
        /// made of any.
        /// </summary>
        internal List<string> SplinesToRead(bool asFile)
        {
            var handles = new List<string>();

            foreach (Rec record in RecordsOfType(IsEntitySection, t => t == "SPLINE"))
            {
                // Read from the bytes, no string made but the handle of a record to be read: a drawing may hold thousands.
                byte[] bytes = record.Bytes;
                int handle = 0;
                int handleEnd = 0;
                int height = 0;
                int heightEnd = 0;
                int flags = 0;
                int knots = 0;
                int points = 0;
                int fit = 0;
                bool heights = false;
                var walk = new GroupWalk(record);

                while (walk.Next(out int code, out int start, out int end))
                {
                    if (code == 5 && handleEnd == 0)
                    {
                        handle = start;
                        handleEnd = end;
                    }
                    else if (code == 70)
                    {
                        flags = Whole(bytes, start, end);
                    }
                    else if (code == 72)
                    {
                        knots = Whole(bytes, start, end);
                    }
                    else if (code == 73)
                    {
                        points = Whole(bytes, start, end);
                    }
                    else if (code == 74)
                    {
                        fit = Whole(bytes, start, end);
                    }
                    else if (code == 30)
                    {
                        if (heightEnd == 0)
                        {
                            height = start;
                            heightEnd = end;
                        }
                        else if (!heights)
                        {
                            heights = !Same(bytes, height, heightEnd, start, end);
                        }
                    }
                }

                bool read =
                    (flags & 2) != 0 && knots == points + 1
                    || asFile
                        && (
                            (flags & 2048) != 0
                            || (flags & (32 | 64 | 128 | 256 | 1024)) != 0 && fit == 0
                            || points > 0 && heights == ((flags & 8) != 0)
                        );

                if (read && handleEnd > 0)
                {
                    handles.Add(Text(record, handle, handleEnd).Trim());
                }
            }

            return handles;
        }

        // The whole number a value's bytes spell, blanks before it passed over; what is no digit ends it.
        private static int Whole(byte[] bytes, int start, int end)
        {
            while (start < end && bytes[start] == ' ')
            {
                start++;
            }

            int value = 0;

            while (start < end && bytes[start] >= '0' && bytes[start] <= '9' && value < 100000000)
            {
                value = value * 10 + (bytes[start++] - '0');
            }

            return value;
        }

        // Whether two values are written alike.
        private static bool Same(byte[] bytes, int first, int firstEnd, int second, int secondEnd)
        {
            if (firstEnd - first != secondEnd - second)
            {
                return false;
            }

            while (first < firstEnd)
            {
                if (bytes[first++] != bytes[second++])
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>The handles of the SPLINEs of the flag 2048, those a DXF may have to hold in the periodic form.</summary>
        internal List<string> PeriodicSplines()
        {
            var handles = new List<string>();

            foreach (Rec record in RecordsOfType(IsEntitySection, t => t == "SPLINE"))
            {
                int handle = 0;
                int handleEnd = 0;
                var walk = new GroupWalk(record);

                while (walk.Next(out int code, out int start, out int end))
                {
                    if (code == 5 && handleEnd == 0)
                    {
                        handle = start;
                        handleEnd = end;
                    }
                    else if (code == 70)
                    {
                        if ((Whole(record.Bytes, start, end) & 2048) != 0 && handleEnd > 0)
                        {
                            handles.Add(Text(record, handle, handleEnd).Trim());
                        }

                        break;
                    }
                }
            }

            return handles;
        }
    }
}
