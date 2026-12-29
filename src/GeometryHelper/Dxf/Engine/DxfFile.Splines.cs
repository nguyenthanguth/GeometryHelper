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
        /// The file with each periodic spline in the periodic form, the one AutoCAD 2021 reads as periodic from a DXF; null
        /// where there is none. No copy of the file is made: what is given shares its bytes and every record written, but
        /// those of the splines, so that 100 000 lines and one periodic spline cost a walk of their places, and nothing of
        /// this file is changed. It is for writing the text or the bytes of, at once, before the next change.
        /// </summary>
        internal DxfFile InPeriodicForm(bool forAFile = false)
        {
            FlushToWrite();
            EndBulkPlace();
            DxfFile written = null;

            foreach (Section section in _sections)
            {
                if (!IsEntitySection(section.Name))
                {
                    continue;
                }

                for (int i = section.First; i <= section.Last; i++)
                {
                    List<Piece> slot = _slots?[i];
                    List<Piece> pieces = null;

                    if (slot == null)
                    {
                        if (_types[i] == "SPLINE" && TryPeriodicForm(Original(i), forAFile, out Rec periodic))
                        {
                            pieces = new List<Piece> { new Piece(new List<Rec> { periodic }) };
                        }
                    }
                    else
                    {
                        for (int p = 0; p < slot.Count; p++)
                        {
                            List<Rec> records = slot[p].Records;
                            List<Rec> changed = null;

                            for (int r = 0; r < records.Count; r++)
                            {
                                if (
                                    records[r].Type == "SPLINE"
                                    && TryPeriodicForm(records[r], forAFile, out Rec periodic)
                                )
                                {
                                    changed = changed ?? new List<Rec>(records);
                                    changed[r] = periodic;
                                }
                            }

                            if (changed != null)
                            {
                                pieces = pieces ?? new List<Piece>(slot);
                                pieces[p] = new Piece(changed);
                            }
                        }
                    }

                    if (pieces == null)
                    {
                        continue;
                    }

                    if (written == null)
                    {
                        written = (DxfFile)MemberwiseClone();
                        written._slots =
                            _slots == null ? new List<Piece>[_starts.Length] : (List<Piece>[])_slots.Clone();
                        written._editedSlots = _editedSlots == null ? new List<int>() : new List<int>(_editedSlots);
                        written._writtenInOrder =
                            _writtenInOrder == null ? new List<int>() : new List<int>(_writtenInOrder);
                    }

                    // A save without the skipped handles writes from the places listed as written, and the rest as read.
                    written._editedSlots.Add(i);
                    written.NoteWritten(i);
                    written._slots[i] = pieces;
                }
            }

            return written;
        }

        // The record of a SPLINE of the flag 2048 in the periodic form, and for a file that of a fit spline whose parameters are
        // no chord lengths without its fit points, written in an entity of its own that holds the record; false where there is
        // nothing to write otherwise.
        private bool TryPeriodicForm(Rec record, bool forAFile, out Rec periodic)
        {
            periodic = default;
            var walk = new GroupWalk(record);

            while (walk.Next(out int code, out int start, out int end))
            {
                if (code != 70)
                {
                    continue;
                }

                int flags = Whole(record.Bytes, start, end);

                // 1024 with 64 or 128: see DxfSpline.WriteWithoutFitPoints.
                bool kinds = forAFile && (flags & 1024) != 0 && (flags & (64 | 128)) != 0;

                if ((flags & 2048) == 0 && !kinds)
                {
                    return false;
                }

                DxfItem alone = Holder().Hold(new List<Rec> { record }, record.Type);
                var spline = (DxfSpline)DxfEntity.Of(alone);
                bool written = kinds && spline.WriteWithoutFitPoints();

                if (!spline.WritePeriodicForm() && !written)
                {
                    return false;
                }

                periodic = alone.Piece.Records[0];
                return true;
            }

            return false;
        }
    }
}
