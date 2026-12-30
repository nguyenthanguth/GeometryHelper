using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace GeometryHelper.Dxf
{
    // What a save for a step of an undo list does besides: the records written since the file was read are joined into arrays
    // that are written once, so that a list which keeps a long run where it lies copies no drawing made in memory at every edit.
    internal sealed partial class DxfFile
    {
        // The length from which OpenCAD2D's undo list keeps a run where it lies, and copies what is shorter.
        private const int JoinedLeast = 64 * 1024;

        // The length at which one array of joined records ends and the next begins: an edit in one of them splits no more. An
        // array of 85 000 bytes and more is of the large object heap, which only the collections of the oldest generation
        // free: joined into 256 KB, a random edit of 30 000 lines took 0.9 ms of 4.2 longer on .NET Framework, and 1 000 of
        // them allocated 2.1 GB where this allocates 379 MB.
        private const int JoinedMost = 66 * 1024;

        /// <summary>The records of a piece as they stand joined with those of its neighbours in one array, which is never changed.</summary>
        internal sealed class JoinedImage
        {
            internal JoinedImage(byte[] bytes, int at, int length, Rec[] of)
            {
                Bytes = bytes;
                At = at;
                Length = length;
                Of = of;
            }

            internal byte[] Bytes { get; }

            internal int At { get; }

            internal int Length { get; }

            /// <summary>The records the bytes were copied from: the piece holding others, the copy is of no use.</summary>
            internal Rec[] Of { get; }
        }

        // What a step of an undo list holds after the EOF: the tables and table styles written since the drawing was read, whose
        // TABLECONTENT and cell style map a save makes in its copy. The step holds neither, as the drawing has neither.
        private const string WrittenMark = "999\nGeometryHelper written ";

        /// <summary>
        /// The handles of the tables and table styles written into the drawing before it was kept as the state it was read from
        /// (<see cref="TakeWritten"/>), which count as written still (<see cref="WrittenHandles"/>); null for none.
        /// </summary>
        internal List<string> CarriedHandles { get; set; }

        /// <summary>
        /// Notes after a state, where the drawing holds any, the handles of the tables and table styles written into it, which
        /// the drawing read from the state takes back (<see cref="TakeWritten"/>).
        /// </summary>
        /// <param name="stream">The stream the state was written to.</param>
        internal void NoteWrittenAfter(Stream stream)
        {
            if (!Supports(1021))
            {
                return;
            }

            List<string> written = WrittenHandles("ACAD_TABLE", "TABLESTYLE");

            if (written.Count > 0)
            {
                // On a line of its own: a file cut after its EOF ends it with none.
                string before = _length > 0 && _bytes[_length - 1] == '\n' ? string.Empty : "\n";
                byte[] note = Encoding.ASCII.GetBytes(before + WrittenMark + string.Join(",", written) + "\n");
                stream.Write(note, 0, note.Length);
            }
        }

        /// <summary>
        /// Takes the note <see cref="NoteWrittenAfter"/> left off the end of a state just read, before anything is written.
        /// </summary>
        internal void TakeWritten()
        {
            // The last line, and the lines of the mark before it.
            if (_length < WrittenMark.Length || _bytes[_length - 1] != '\n')
            {
                return;
            }

            int line = Array.LastIndexOf(_bytes, (byte)'\n', _length - 2) + 1;
            int from = line - "999\n".Length;
            int handles = from + WrittenMark.Length;

            if (
                from < 0
                || handles >= _length
                || Encoding.ASCII.GetString(_bytes, from, WrittenMark.Length) != WrittenMark
            )
            {
                return;
            }

            CarriedHandles = new List<string>(
                Encoding.ASCII.GetString(_bytes, handles, _length - 1 - handles).Split(',')
            );
            _length = from;
        }

        /// <summary>
        /// Writes the file as a step of an undo list keeps it: the bytes of <see cref="Save(Stream)"/>, or of
        /// <see cref="SaveWithoutSkipped(Stream, HashSet{ulong})"/> where <paramref name="skipped"/> holds handles, handed to the
        /// stream in runs as long as they can be. Records written anew that stand one after another are copied into one array
        /// the first time they make 64 KB together, and written from it from then on: 200 edits of a drawing of 30 000 lines made
        /// in memory handed the stream each record by itself at every save, 830 MB of copies in all.
        /// </summary>
        internal void SaveState(Stream stream, HashSet<ulong> skipped)
        {
            FlushToWrite();
            HashSet<ulong> absent = skipped == null || skipped.Count == 0 ? null : AbsentSkippedHandles(skipped);

            if (absent != null)
            {
                EachSliceWithoutSkipped(0, skipped, absent, stream.Write, false);
            }
            else if (_slots == null)
            {
                stream.Write(_bytes, 0, _length);
            }
            else
            {
                EachJoinedSlice(stream.Write);
            }
        }

        // The bytes of EachSlice(0, ...), the pieces between two long runs joined.
        private void EachJoinedSlice(Action<byte[], int, int> take)
        {
            EndBulkPlace();

            // The pieces met and not yet written. Those from runFirst on lie one after another in one array, run, from runStart
            // to runEnd.
            var held = new List<Piece>();
            byte[] run = null;
            int runFirst = 0;
            int runStart = 0;
            int runEnd = 0;

            // Writes what is held: a run long enough as it lies, after the pieces before it; else all of it joined.
            void Write()
            {
                if (run != null && runEnd - runStart >= JoinedLeast)
                {
                    WriteHeld(held, runFirst, take);
                    take(run, runStart, runEnd - runStart);
                }
                else
                {
                    WriteHeld(held, held.Count, take);
                }

                held.Clear();
                run = null;
            }

            int written = 0;

            // The places written since the file was read; all of them while records are left out for a save (LeaveOutStyles),
            // whose slots are not listed. A step of an undo list costs what was written, not what the file holds.
            int places = _leftOut ? _starts.Length : _writtenInOrder?.Count ?? 0;

            for (int p = 0; p < places; p++)
            {
                int i = _leftOut ? p : _writtenInOrder[p];
                List<Piece> slot = _slots[i];

                if (slot == null)
                {
                    continue;
                }

                if (_starts[i] > written)
                {
                    Write();
                    take(_bytes, written, _starts[i] - written);
                }

                foreach (Piece piece in slot)
                {
                    Lies(piece, out byte[] bytes, out int start, out int end);

                    if (bytes != null && bytes == run && start == runEnd)
                    {
                        runEnd = end;
                    }
                    else
                    {
                        if (run != null && runEnd - runStart >= JoinedLeast)
                        {
                            Write();
                        }

                        run = bytes;
                        runFirst = held.Count;
                        runStart = start;
                        runEnd = end;
                    }

                    held.Add(piece);
                }

                written = End(i);
            }

            Write();

            if (_length > written)
            {
                take(_bytes, written, _length - written);
            }
        }

        // Where the records of a piece lie together: in the joined array while they are those it was made of, else in their own
        // where they stand one after another in one array. Null where they lie apart, or there are none.
        private static void Lies(Piece piece, out byte[] bytes, out int start, out int end)
        {
            List<Rec> records = piece.Records;
            JoinedImage joined = piece.Joined;

            if (joined != null)
            {
                if (IsOf(joined, records))
                {
                    bytes = joined.Bytes;
                    start = joined.At;
                    end = joined.At + joined.Length;
                    return;
                }

                piece.Joined = null;
            }

            if (piece.OneJoined != null && records.Count == 1)
            {
                Rec one = records[0];

                if (one.Bytes == piece.OneOf && one.Start == piece.OneStart && one.End == piece.OneEnd)
                {
                    bytes = piece.OneJoined;
                    start = piece.OneAt;
                    end = piece.OneAt + (one.End - one.Start);
                    return;
                }

                piece.OneJoined = null;
                piece.OneOf = null;
            }

            bytes = null;
            start = 0;
            end = 0;

            for (int r = 0; r < records.Count; r++)
            {
                Rec record = records[r];

                if (r == 0)
                {
                    bytes = record.Bytes;
                    start = record.Start;
                }
                else if (record.Bytes != bytes || record.Start != end)
                {
                    bytes = null;
                    return;
                }

                end = record.End;
            }
        }

        private static bool IsOf(JoinedImage joined, List<Rec> records)
        {
            if (joined.Of.Length != records.Count)
            {
                return false;
            }

            for (int r = 0; r < records.Count; r++)
            {
                Rec was = joined.Of[r];
                Rec now = records[r];

                if (was.Bytes != now.Bytes || was.Start != now.Start || was.End != now.End)
                {
                    return false;
                }
            }

            return true;
        }

        private static int LengthOf(Piece piece)
        {
            int length = 0;

            foreach (Rec record in piece.Records)
            {
                length += record.End - record.Start;
            }

            return length;
        }

        // Writes the first count of the pieces: record by record where they make less than a long run together, else joined into
        // arrays of JoinedMost and a little, none shorter than JoinedLeast.
        private static void WriteHeld(List<Piece> pieces, int count, Action<byte[], int, int> take)
        {
            long left = 0;

            for (int p = 0; p < count; p++)
            {
                left += LengthOf(pieces[p]);
            }

            if (left < JoinedLeast)
            {
                for (int p = 0; p < count; p++)
                {
                    foreach (Rec record in pieces[p].Records)
                    {
                        if (record.End > record.Start)
                        {
                            take(record.Bytes, record.Start, record.End - record.Start);
                        }
                    }
                }

                return;
            }

            for (int first = 0; first < count; )
            {
                int next = first;
                int length = 0;

                while (next < count && (length < JoinedMost || left - length < JoinedLeast))
                {
                    length += LengthOf(pieces[next++]);
                }

                var bytes = new byte[length];
                int at = 0;

                for (int p = first; p < next; p++)
                {
                    Piece piece = pieces[p];
                    int from = at;

                    foreach (Rec record in piece.Records)
                    {
                        Buffer.BlockCopy(record.Bytes, record.Start, bytes, at, record.End - record.Start);
                        at += record.End - record.Start;
                    }

                    List<Rec> records = piece.Records;

                    if (records.Count == 1)
                    {
                        Rec one = records[0];
                        piece.Joined = null;
                        piece.OneJoined = bytes;
                        piece.OneAt = from;
                        piece.OneOf = one.Bytes;
                        piece.OneStart = one.Start;
                        piece.OneEnd = one.End;
                    }
                    else
                    {
                        piece.OneJoined = null;
                        piece.OneOf = null;
                        piece.Joined = new JoinedImage(bytes, from, at - from, records.ToArray());
                    }
                }

                take(bytes, 0, length);
                left -= length;
                first = next;
            }
        }
    }
}
