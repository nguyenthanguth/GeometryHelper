using System.Collections.Generic;

namespace GeometryHelper.Dxf
{
    internal sealed partial class DxfFile
    {
        /// <summary>
        /// The handles of the SPLINEs of a file just read in the periodic form; where <paramref name="asFile"/>, also those
        /// AutoCAD 2021 reads otherwise than their records say, as <see cref="IsSplineToRead(DxfItem, bool)"/> tells them.
        /// <paramref name="unnamed"/> says that one of them has no handle, as a file of another program's may have none. The
        /// records are read as they stand, no item made of any.
        /// </summary>
        internal List<string> SplinesToRead(bool asFile, out bool unnamed)
        {
            var handles = new List<string>();
            unnamed = false;

            foreach (Rec record in RecordsOfType(IsEntitySection, t => t == "SPLINE"))
            {
                if (!IsSplineToRead(record, asFile, out int handle, out int handleEnd))
                {
                    continue;
                }

                if (handleEnd > 0)
                {
                    handles.Add(Text(record, handle, handleEnd).Trim());
                }
                else
                {
                    unnamed = true;
                }
            }

            return handles;
        }

        /// <summary>
        /// Whether a SPLINE is to be read otherwise than its record stands: one in the periodic form; and where
        /// <paramref name="asFile"/>, one of the flag 2048, one with flags of fit data and no fit points, and one of control
        /// points whose flag 8 is not the one their heights suggest: all in one height and not flagged, or flagged and not all
        /// in one height. A spline in space not flagged is left as it stands: a tilted plane is not looked for, which costs the
        /// parsing of every spline in space.
        /// </summary>
        internal bool IsSplineToRead(DxfItem item, bool asFile) => IsSplineToRead(HeadOf(item), asFile, out _, out _);

        // As above, read from the bytes, no string made: a drawing may hold thousands. Where the handle stands is given too.
        private static bool IsSplineToRead(Rec record, bool asFile, out int handle, out int handleEnd)
        {
            byte[] bytes = record.Bytes;
            handle = 0;
            handleEnd = 0;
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

            return (flags & 2) != 0 && knots == points + 1
                || asFile
                    && (
                        (flags & 2048) != 0
                        || (flags & (32 | 64 | 128 | 256 | 1024)) != 0 && fit == 0
                        || points > 0 && heights == ((flags & 8) != 0)
                    );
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

        /// <summary>
        /// The handles of the SPLINEs of the flag 2048, those a DXF may have to hold in the periodic form;
        /// <paramref name="unnamed"/> says that one of them has no handle.
        /// </summary>
        internal List<string> PeriodicSplines(out bool unnamed)
        {
            var handles = new List<string>();
            unnamed = false;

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
                        if ((Whole(record.Bytes, start, end) & 2048) != 0)
                        {
                            if (handleEnd > 0)
                            {
                                handles.Add(Text(record, handle, handleEnd).Trim());
                            }
                            else
                            {
                                unnamed = true;
                            }
                        }

                        break;
                    }
                }
            }

            return handles;
        }
    }
}
