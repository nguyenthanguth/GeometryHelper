using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using GeometryHelper.Export;

namespace GeometryHelper.Dxf
{
    internal sealed partial class DxfFile
    {
        // The types whose entity the reader reads as a shape of the library, which can be given another.
        private static readonly HashSet<string> Shaped = new HashSet<string>(StringComparer.Ordinal)
        {
            "POINT",
            "LINE",
            "RAY",
            "XLINE",
            "CIRCLE",
            "ARC",
            "ELLIPSE",
            "SPLINE",
            "LWPOLYLINE",
            "POLYLINE",
            "3DFACE",
            "SOLID",
            "TRACE",
            "TEXT",
            "MTEXT",
        };

        // The types that have a thickness.
        private static readonly HashSet<string> Thick = new HashSet<string>(StringComparer.Ordinal)
        {
            "LINE",
            "POINT",
            "CIRCLE",
            "ARC",
            "LWPOLYLINE",
            "POLYLINE",
            "TEXT",
            "SOLID",
            "TRACE",
        };

        // The types AutoCAD has from R13 on, which a file of R12 cannot hold.
        private static readonly HashSet<string> SinceR13 = new HashSet<string>(StringComparer.Ordinal)
        {
            "SPLINE",
            "ELLIPSE",
            "MTEXT",
            "RAY",
            "XLINE",
        };

        // The groups of an entity's look, in the order AutoCAD writes them in the part all entities have.
        private static readonly int[] LookOrder = { 67, 410, 8, 6, 62, 370, 48, 60, 420, 430 };

        private List<Piece>[] _slots;

        // The places of _slots that have held records written since the file was read, in the order they first did, so that saving
        // without the skipped handles reads those and not every place. The one write to _slots is in Put.
        private List<int> _editedSlots;

        // The places of _slots that are not null, in the order of the file, for a save that walks those alone.
        private List<int> _writtenInOrder;

        // How many changes the records have had, so that what is worked out of them all, as the layers in use, is kept until the next.
        private int _editCount;
        private Writing _writing;

        /// <summary>Whether the file pads group codes and whole numbers as AutoCAD does.</summary>
        internal bool IsPadded => Style.Padded;
        private bool _handlesKnown;
        private ulong _nextHandle;
        private ulong _seed;
        private ulong _mostHandle;

        // Whether a drawing of R12 had a $HANDSEED and no entity when its handles were first asked for.
        private bool _seedOfAnEmpty;

        // What the walk over the records found of handles, outside the HEADER: the greatest a record has and the greatest a group
        // points to; the file's own, as it was read.
        private ulong _walkedHandle;
        private ulong _walkedPointed;

        // Whether a record of the file as it was read lacks a handle or a subclass marker, and the names of table records its
        // records give: what a save of a file of R13 or later looks at (LacksForAutoCad).
        private bool _walkedBare;
        private bool _walkedClash;

        /// <summary>Whether no two records of the file as walked have one handle.</summary>
        internal bool HandlesOnce => !_walkedClash;
        private bool _walkedBareViewport;

        // Of the records walked: how many code lines end with CR LF, with LF alone, and are padded; null for a file not walked.
        private int[] _walkedLines;
        private HashSet<(string Table, string Name)> _walkedNames;
        private HashSet<(string Table, string Name)> _walkedSuspects;
        private HashSet<ulong> _removed;
        private int _cleaned;
        private double[] _modelGrown;
        private double[] _paperGrown;
        private List<DxfItem> _growLater;
        private HashSet<DxfItem> _growingLater;
        private int _blockVersion;
        private Dictionary<string, BlockBounds> _blockBounds;
        private Dictionary<DxfItem, PlacedExtents> _insertExtents;
        private bool _headerStale;
        private bool _ownerKnown;
        private string _modelOwner;
        private List<string> _linetypes;

        #region What is written

        /// <summary>
        /// Records written in the place of one of the file, in the order they stand in: an entity's once it is changed or
        /// added, a layer added before the end of the layer table, a header with a variable set.
        /// </summary>
        internal sealed class Piece
        {
            private List<Rec> _records;
            private PendingRecord _pending;

            internal Piece(List<Rec> records)
            {
                _records = records;
            }

            /// <summary>
            /// Whether the piece was taken out of the list it stood in (<see cref="DxfFile.TakeOut(List{Piece}, Piece)"/>): it holds no records
            /// and no entity reaches it, and it stands in the list until the next sweep.
            /// </summary>
            internal bool Gone;

            /// <summary>The piece's records as a save for an undo list joined them with their neighbours'; null before one has.</summary>
            internal JoinedImage Joined;

            /// <summary>
            /// The same for a piece of one record, as nearly every entity made in code is, kept in the piece itself: the record it
            /// was joined from and where its bytes lie in the joined array. An image of its own for each of 300 000 pieces, with
            /// a list of one record, took the first state 100 ms of collections.
            /// </summary>
            internal byte[] OneJoined;
            internal byte[] OneOf;
            internal int OneAt;
            internal int OneStart;
            internal int OneEnd;

            /// <summary>
            /// The records, as they stand: the cells a table has had written since its record was last read (<see cref="Defer"/>)
            /// are put into it first, once, so that whoever reads the records reads those. Set, the records are those given and
            /// nothing is pending.
            /// </summary>
            internal List<Rec> Records
            {
                get
                {
                    PendingRecord pending = Volatile.Read(ref _pending);

                    if (pending != null)
                    {
                        lock (pending)
                        {
                            if (ReferenceEquals(_pending, pending))
                            {
                                _records[pending.At] = pending.Settle(_records[pending.At]);
                                Volatile.Write(ref _pending, null);
                            }
                        }
                    }

                    return _records;
                }
                set
                {
                    _pending = null;
                    _records = value;
                }
            }

            /// <summary>How many records there are, none of them put together to be counted.</summary>
            internal int Count => _records.Count;

            /// <summary>What is written into a record of the piece and not yet put in it; null where there is nothing.</summary>
            internal PendingRecord Pending => Volatile.Read(ref _pending);

            /// <summary>Keeps what is to be put into the first record when it is next read, the record as it stands now being the one it was counted from.</summary>
            internal void Defer(PendingRecord pending) => Volatile.Write(ref _pending, pending);
        }

        /// <summary>What is written into the first record of an entity and put in it when the record is next read.</summary>
        internal abstract class PendingRecord
        {
            /// <summary>The place among its piece's records of the record written into: the first, but for data of ACIS.</summary>
            internal virtual int At => 0;

            /// <summary>The record that was written into, as it stood before.</summary>
            internal abstract Rec Base { get; }

            /// <summary>The record with what was written put in it.</summary>
            internal abstract Rec Settle(Rec record);
        }

        /// <summary>
        /// Vertices put at the end of a LWPOLYLINE, kept as their own bytes and put into its record once, with the count, when
        /// it is next read or saved: each of 20 000 vertices added one at a time copied the megabyte of the record, 6 s in all,
        /// and costs the bytes of each vertex so.
        /// </summary>
        internal sealed class PendingVertices : PendingRecord
        {
            private readonly Rec _record;
            private readonly int _countFrom;
            private readonly int _countTo;
            private readonly int _at;
            private readonly Action<Rec, int> _settled;
            private readonly List<byte[]> _added = new List<byte[]>();
            private byte[] _count;
            private int _length;

            /// <summary>
            /// Keeps the vertices of a record that go in at <paramref name="at"/>, after its count, which stands from
            /// <paramref name="countFrom"/> to <paramref name="countTo"/>, all counted from the record's start;
            /// <paramref name="settled"/> is called with the record made and the bytes its count grew by.
            /// </summary>
            internal PendingVertices(Rec record, int countFrom, int countTo, int at, Action<Rec, int> settled)
            {
                _record = record;
                _countFrom = countFrom;
                _countTo = countTo;
                _at = at;
                _settled = settled;
                _length = record.End - record.Start;
            }

            /// <inheritdoc/>
            internal override Rec Base => _record;

            /// <summary>Puts a vertex after those already there, with the count that then stands.</summary>
            internal void Add(byte[] vertex, byte[] count)
            {
                _added.Add(vertex);
                _length += vertex.Length + count.Length - (_count?.Length ?? _countTo - _countFrom);
                _count = count;
            }

            /// <inheritdoc/>
            internal override Rec Settle(Rec record)
            {
                var bytes = new byte[_length];
                int at = 0;

                void Put(byte[] from, int start, int length)
                {
                    Buffer.BlockCopy(from, start, bytes, at, length);
                    at += length;
                }

                Put(_record.Bytes, _record.Start, _countFrom);
                Put(_count, 0, _count.Length);
                Put(_record.Bytes, _record.Start + _countTo, _at - _countTo);

                foreach (byte[] vertex in _added)
                {
                    Put(vertex, 0, vertex.Length);
                }

                Put(_record.Bytes, _record.Start + _at, _record.End - _record.Start - _at);
                var settled = new Rec(bytes, 0, bytes.Length, record.Type);
                _settled(settled, _count.Length - (_countTo - _countFrom));
                return settled;
            }
        }

        /// <summary>
        /// Cells written into the first record of a table, kept as their own bytes and put in their places once, when the record
        /// is next read or saved: setting the text of each of the 10 000 cells of a table copied the 2.5 MB of its record each
        /// time, 13.5 GB in all, and costs the bytes of each cell so.
        /// </summary>
        internal sealed class PendingCells : PendingRecord
        {
            private readonly Rec _record;
            private readonly int[] _from;
            private readonly byte[][] _put;

            // The groups of the head given other bytes, by where each begins in the record: where it ends, and the bytes.
            private SortedDictionary<int, KeyValuePair<int, byte[]>> _head;
            private int _length;

            /// <summary>
            /// Keeps the cells of a record, <paramref name="from"/> being where each begins, counted from the record's start (the
            /// next cell's place being where it ends, the last place being where the last cell ends).
            /// </summary>
            internal PendingCells(Rec record, int[] from, Action<Rec, int[]> settled)
            {
                _record = record;
                _from = (int[])from.Clone();
                _put = new byte[from.Length][];
                _length = record.End - record.Start;
                Settled = settled;
            }

            /// <summary>Called with the record once the cells are put in it, and where each cell now begins.</summary>
            private Action<Rec, int[]> Settled { get; }

            /// <summary>The record the cells were counted from, which holds the groups before the cells as they stand once the cells are put in it.</summary>
            internal override Rec Base => _record;

            /// <summary>The bytes of the record as they will stand.</summary>
            internal int Length => _length;

            /// <summary>The bytes given a cell, null where it has been given none.</summary>
            internal byte[] Put(int index) => _put[index];

            /// <summary>The cell's groups as they are held: those given it, else those of the record's own bytes.</summary>
            internal Rec Held(int index) =>
                _put[index] != null
                    ? new Rec(_put[index], 0, _put[index].Length, _record.Type)
                    : new Rec(
                        _record.Bytes,
                        _record.Start + _from[index],
                        _record.Start + _from[index + 1],
                        _record.Type
                    );

            /// <summary>Gives a cell the bytes to be written in its place.</summary>
            internal void Replace(int index, byte[] bytes)
            {
                int was = _put[index] != null ? _put[index].Length : _from[index + 1] - _from[index];
                _length += bytes.Length - was;
                _put[index] = bytes;
            }

            /// <summary>
            /// Gives the bytes to be written in the place of those of a group of the head, before the first cell, from
            /// <paramref name="from"/> to <paramref name="to"/> in the record the cells were counted from: a row's height or a
            /// column's width.
            /// </summary>
            internal void ReplaceHead(int from, int to, byte[] bytes)
            {
                _head = _head ?? new SortedDictionary<int, KeyValuePair<int, byte[]>>();
                _length += bytes.Length - (_head.TryGetValue(from, out var was) ? was.Value.Length : to - from);
                _head[from] = new KeyValuePair<int, byte[]>(to, bytes);
            }

            /// <summary>The record with the cells and the groups of the head put in their places, the rest of its bytes copied as they are.</summary>
            internal override Rec Settle(Rec record)
            {
                var bytes = new byte[_length];
                var from = new int[_from.Length];
                int at = 0;
                int taken = 0;

                if (_head != null)
                {
                    foreach (KeyValuePair<int, KeyValuePair<int, byte[]>> group in _head)
                    {
                        Buffer.BlockCopy(_record.Bytes, _record.Start + taken, bytes, at, group.Key - taken);
                        at += group.Key - taken;
                        Buffer.BlockCopy(group.Value.Value, 0, bytes, at, group.Value.Value.Length);
                        at += group.Value.Value.Length;
                        taken = group.Value.Key;
                    }
                }

                for (int k = 0; k < _from.Length; k++)
                {
                    // The bytes between the cells already written, up to this one's start.
                    int start = _from[k];

                    if (start > taken)
                    {
                        Buffer.BlockCopy(_record.Bytes, _record.Start + taken, bytes, at, start - taken);
                        at += start - taken;
                        taken = start;
                    }

                    from[k] = at;

                    if (_put[k] != null)
                    {
                        Buffer.BlockCopy(_put[k], 0, bytes, at, _put[k].Length);
                        at += _put[k].Length;
                        taken = _from[k + 1];
                    }
                }

                int rest = _record.End - _record.Start - taken;
                Buffer.BlockCopy(_record.Bytes, _record.Start + taken, bytes, at, rest);
                var settled = new Rec(bytes, 0, bytes.Length, record.Type);
                Settled?.Invoke(settled, from);
                return settled;
            }
        }

        /// <summary>
        /// A group as it stands in a record: its code, where its code line begins, where its value begins and ends (a carriage
        /// return at the end of the line left out), and where the next group begins.
        /// </summary>
        internal readonly struct Pair
        {
            internal Pair(int code, int start, int valueStart, int valueEnd, int end)
            {
                Code = code;
                Start = start;
                ValueStart = valueStart;
                ValueEnd = valueEnd;
                End = end;
            }

            internal int Code { get; }

            internal int Start { get; }

            internal int ValueStart { get; }

            internal int ValueEnd { get; }

            internal int End { get; }
        }

        /// <summary>The groups of a record as they stand, its group 0 the first and its comments among them.</summary>
        private static List<Pair> PairsOf(Rec record) => PairsOfSized(record, 16);

        /// <summary>The groups of a record as they stand, in a list made for as many as the capacity says, which a record of megabytes is told so that its list is not grown by doubling.</summary>
        private static List<Pair> PairsOfSized(Rec record, int capacity)
        {
            var pairs = new List<Pair>(Math.Max(capacity, 16));
            int at = record.Start;

            while (at < record.End)
            {
                int codeEnd = LineEnd(record.Bytes, at, record.End, out int valueStart);
                TryCode(record.Bytes, at, codeEnd, out int code);
                int valueEnd = LineEnd(record.Bytes, valueStart, record.End, out int next);
                pairs.Add(new Pair(code, at, valueStart, valueEnd, next));
                at = next;
            }

            return pairs;
        }

        /// <summary>The groups of a record as <see cref="PairsOf"/> finds them, one at a time, none kept: for a record of megabytes, of which a few groups are looked at.</summary>
        private struct PairWalk
        {
            private readonly Rec _record;
            private int _at;

            internal PairWalk(Rec record)
            {
                _record = record;
                _at = record.Start;
            }

            /// <summary>The next group; false where the record has no more.</summary>
            internal bool Next(out Pair pair)
            {
                if (_at >= _record.End)
                {
                    pair = default;
                    return false;
                }

                byte[] bytes = _record.Bytes;
                int codeEnd = LineEnd(bytes, _at, _record.End, out int valueStart);
                TryCode(bytes, _at, codeEnd, out int code);
                int valueEnd = LineEnd(bytes, valueStart, _record.End, out int next);
                pair = new Pair(code, _at, valueStart, valueEnd, next);
                _at = next;
                return true;
            }
        }

        private string Text(Rec record, Pair pair) => Text(record, pair.ValueStart, pair.ValueEnd);

        /// <summary>
        /// How a file writes what is new in it, as found in it: the line end most of its records' first lines end in (a
        /// carriage return and a line feed where as many end in each), whether most of them pad the code to three places, as
        /// AutoCAD does, and its version.
        /// </summary>
        private sealed class Writing
        {
            internal byte[] LineEnd { get; set; }

            internal bool Padded { get; set; }

            internal int Version { get; set; }

            /// <summary>Subclass markers, owners and the types of R13: from R13 (AC1012) on.</summary>
            internal bool Markers => Version >= 1012;

            /// <summary>The lightweight polyline: from R14 (AC1014) on.</summary>
            internal bool Lightweight => Version >= 1014;

            internal bool Lineweights => Version >= 1015;

            internal bool TrueColours => Version >= 1018;
        }

        private Writing Style => _writing ?? (_writing = NewWriting());

        /// <summary>The end the file gives its lines, the more common of the two.</summary>
        internal string LineEndText => Style.LineEnd.Length == 2 ? "\r\n" : "\n";

        private Writing NewWriting()
        {
            int crlf = 0;
            int lf = 0;
            int padded = 0;
            int plain = 0;

            if (_walkedLines != null)
            {
                crlf = _walkedLines[0];
                lf = _walkedLines[1];
                padded = _walkedLines[2];
                plain = _starts.Length - padded;
            }

            for (int i = 0; _walkedLines == null && i < _starts.Length; i++)
            {
                int at = _starts[i];
                int end = LineEnd(at, out int next);

                if (next - end == 2)
                {
                    crlf++;
                }
                else if (next - end == 1)
                {
                    lf++;
                }

                if (at < end && (_bytes[at] == ' ' || _bytes[at] == '\t'))
                {
                    padded++;
                }
                else
                {
                    plain++;
                }
            }

            // A file with no $ACADVER is read by AutoCAD as one of R12, unless its records are of a later version: one whose
            // records carry subclass markers is written in the forms of R2000, as they are.
            int version = 1009;
            string named = Version;

            if (
                named != null
                && named.StartsWith("AC", StringComparison.Ordinal)
                && int.TryParse(named.Substring(2), NumberStyles.None, CultureInfo.InvariantCulture, out int number)
            )
            {
                version = number;
            }
            else if (named == null && WritesMarkers())
            {
                version = 1015;
            }

            return new Writing
            {
                LineEnd = crlf >= lf ? new[] { (byte)'\r', (byte)'\n' } : new[] { (byte)'\n' },
                Padded = padded >= plain,
                Version = version,
            };
        }

        /// <summary>Whether a record of the file outside its header has a subclass marker (100).</summary>
        private bool WritesMarkers()
        {
            foreach (Section section in _sections)
            {
                for (int i = section.First; section.Name != "HEADER" && i <= section.Last; i++)
                {
                    var walk = new GroupWalk(Original(i));

                    while (walk.Next(out int code, out _, out _))
                    {
                        if (code == 100)
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        /// <summary>The whole number of the first group of a variable of the header; null where there is none.</summary>
        private int? HeaderWhole(string variable) =>
            _header.TryGetValue(variable, out IReadOnlyList<DxfTypedValue> groups)
            && groups.Count > 0
            && int.TryParse(groups[0].Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
                ? value
                : (int?)null;

        /// <summary>
        /// The bytes of a text in the file: in its code page, a letter it cannot hold as its escape, as the reading of its text
        /// reads it back. A file all ASCII is read in its page, or in UTF-8, from the first letter beyond ASCII written into it.
        /// </summary>
        private byte[] Encoded(string text)
        {
            if (_decoding.CodePage == null)
            {
                foreach (char c in text)
                {
                    if (c >= 0x80)
                    {
                        _decoding = _decoding.WithLetters(Version, _namedPage) ?? _decoding;
                        _tableNames?.Clear();
                        _applications = null;
                        _objects = null;
                        _insertNames = null;
                        ForgetInserted();
                        _usage = null;
                        break;
                    }
                }
            }

            byte[] bytes = _decoding.Encode(text);

            // Letters of a code page whose bytes read as UTF-8 would be read so by the next reader, which takes a file before
            // R2007 whose bytes beyond ASCII are all UTF-8 for one in UTF-8: they are written as their escapes instead.
            return _decoding.CodePage != "UTF-8" && ReadsAsUtf8(bytes) ? Escaped(text) : bytes;
        }

        /// <summary>Whether bytes have some beyond ASCII and are all UTF-8.</summary>
        private static bool ReadsAsUtf8(byte[] bytes)
        {
            bool beyond = false;

            foreach (byte b in bytes)
            {
                beyond |= b >= 0x80;
            }

            if (!beyond)
            {
                return false;
            }

            try
            {
                new UTF8Encoding(false, true).GetString(bytes);
                return true;
            }
            catch (DecoderFallbackException)
            {
                return false;
            }
        }

        /// <summary>A text in ASCII, each letter beyond it its escape, as <c>\U+00E9</c> for é.</summary>
        internal static byte[] Escaped(string text)
        {
            var escaped = new StringBuilder(text.Length + 16);

            foreach (char c in text)
            {
                if (c < 0x80)
                {
                    escaped.Append(c);
                }
                else
                {
                    escaped.Append("\\U+").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                }
            }

            return Encoding.ASCII.GetBytes(escaped.ToString());
        }

        /// <summary>How many bytes <see cref="Builder.Group(int, string)"/> writes a group in: its code padded as the file pads one, its value, and the two line ends.</summary>
        internal int GroupLength(int code, string value)
        {
            Writing style = Style;
            int number = code.ToString(CultureInfo.InvariantCulture).Length;
            return (style.Padded ? Math.Max(3, number) : number) + 2 * style.LineEnd.Length + Encoded(value).Length;
        }

        /// <summary>The bytes of a record written anew, in the file's own line end, padding and code page.</summary>
        internal sealed class Builder
        {
            private readonly DxfFile _file;
            private readonly MemoryStream _bytes = new MemoryStream(256);

            // Where a value all ASCII and the digits of a number are made into bytes before they are written: one for each thread, not
            // one for each record written.
            [ThreadStatic]
            private static byte[] _scratchOfThread;

            private static byte[] Scratch => _scratchOfThread ?? (_scratchOfThread = new byte[256]);

            // The bytes of the codes below 1 000, as the file writes them, made as they are first written.
            private const int Codes = 1000;
            private static readonly byte[][] PaddedCodes = new byte[Codes][];
            private static readonly byte[][] PlainCodes = new byte[Codes][];

            internal Builder(DxfFile file)
            {
                _file = file;
            }

            /// <summary>Bytes of a record as they stand.</summary>
            internal void Raw(Rec record, int start, int end) => _bytes.Write(record.Bytes, start, end - start);

            /// <summary>A group as it stands, its two lines and their ends.</summary>
            internal void Raw(Rec record, Pair pair) => Raw(record, pair.Start, pair.End);

            /// <summary>The bytes of a value, with no line end.</summary>
            internal void Value(string value)
            {
                // A value all ASCII is the same bytes in every code page, and is written with no array of its own.
                byte[] scratch = Scratch;

                if (value.Length <= scratch.Length)
                {
                    for (int i = 0; i < value.Length; i++)
                    {
                        char c = value[i];

                        if (c >= 0x80)
                        {
                            Encoded(value);
                            return;
                        }

                        scratch[i] = (byte)c;
                    }

                    _bytes.Write(scratch, 0, value.Length);
                    return;
                }

                Encoded(value);
            }

            private void Encoded(string value)
            {
                byte[] bytes = _file.Encoded(value);
                _bytes.Write(bytes, 0, bytes.Length);
            }

            /// <summary>A group: its code, padded as the file pads one, and its value, each on a line.</summary>
            internal void Group(int code, string value)
            {
                Writing style = _file.Style;
                Code(code, style);
                Value(value);
                _bytes.Write(style.LineEnd, 0, style.LineEnd.Length);
            }

            /// <summary>A group whose value is a whole number, written as <c>ToString</c> with the invariant culture writes it.</summary>
            internal void Group(int code, int value)
            {
                Writing style = _file.Style;
                Code(code, style);

                if (value < 0)
                {
                    Value(value.ToString(CultureInfo.InvariantCulture));
                }
                else
                {
                    byte[] scratch = Scratch;
                    int at = scratch.Length;
                    int rest = value;

                    do
                    {
                        scratch[--at] = (byte)('0' + rest % 10);
                        rest /= 10;
                    } while (rest > 0);

                    _bytes.Write(scratch, at, scratch.Length - at);
                }

                _bytes.Write(style.LineEnd, 0, style.LineEnd.Length);
            }

            /// <summary>The bytes of a code below 1 000 as the file writes it, padded to three places where it pads, with no line end.</summary>
            internal static byte[] CodeLine(int code, bool padded)
            {
                byte[][] known = padded ? PaddedCodes : PlainCodes;
                byte[] line = known[code];

                if (line == null)
                {
                    string number = code.ToString(CultureInfo.InvariantCulture);
                    line = Encoding.ASCII.GetBytes(padded ? number.PadLeft(3) : number);
                    known[code] = line;
                }

                return line;
            }

            /// <summary>The code of a group and the line end after it, padded as the file pads one.</summary>
            private void Code(int code, Writing style)
            {
                byte[] line;

                if (code >= 0 && code < Codes)
                {
                    line = CodeLine(code, style.Padded);
                }
                else
                {
                    string number = code.ToString(CultureInfo.InvariantCulture);
                    line = Encoding.ASCII.GetBytes(style.Padded ? number.PadLeft(3) : number);
                }

                _bytes.Write(line, 0, line.Length);
                _bytes.Write(style.LineEnd, 0, style.LineEnd.Length);
            }

            /// <summary>Makes room for a record of about this many bytes, so that writing it grows the buffer once.</summary>
            internal void Reserve(int length)
            {
                if (_bytes.Capacity < length)
                {
                    _bytes.Capacity = length;
                }
            }

            /// <summary>Bytes already written as groups, such as a block of them written once, as they stand.</summary>
            internal void Bytes(byte[] bytes) => _bytes.Write(bytes, 0, bytes.Length);

            /// <summary>The bytes written so far, as a copy.</summary>
            internal byte[] ToArray() => _bytes.ToArray();

            /// <summary>How many bytes are written so far.</summary>
            internal int Length => (int)_bytes.Length;

            internal Rec Done(string type)
            {
                byte[] bytes = _bytes.ToArray();
                return new Rec(bytes, 0, bytes.Length, type);
            }
        }

        #endregion

        #region Where it goes

        /// <summary>Puts records in the place of one of the file: the pieces given, in their order, nothing where none is given.</summary>
        private void Put(int record, List<Piece> pieces)
        {
            if (_slots == null)
            {
                _slots = new List<Piece>[_starts.Length];
            }

            if (_types[record] == "CLASS" || pieces.Exists(piece => piece.Records.Exists(r => r.Type == "CLASS")))
            {
                ClassWritten();
            }

            if (KeepsTableNames && InTables(record))
            {
                TablesWritten(Current(record, record + 1));
                pieces.ForEach(piece => TablesWritten(piece.Records));
            }

            if (_objects != null && InObjectsOrTables(record))
            {
                _objects = null;
            }

            if (_insertNames != null)
            {
                pieces.ForEach(piece => InsertsWritten(piece.Records));
            }

            if (_usage != null)
            {
                UsageGone(Current(record, record + 1));
                pieces.ForEach(piece => UsagePut(piece.Records));
            }

            if (_slots[record] == null)
            {
                (_editedSlots ?? (_editedSlots = new List<int>())).Add(record);
                NoteWritten(record);
            }

            _slots[record] = pieces;
            _editCount++;
        }

        // Lists a place whose slot is filled among those in the order of the file: mostly past the last of them.
        private void NoteWritten(int record)
        {
            List<int> order = _writtenInOrder ?? (_writtenInOrder = new List<int>());

            if (order.Count == 0 || record > order[order.Count - 1])
            {
                order.Add(record);
                return;
            }

            int at = order.BinarySearch(record);

            if (at < 0)
            {
                order.Insert(~at, record);
            }
        }

        /// <summary>Puts a piece before a record of the file, after what was put before it already; the list of pieces it is in.</summary>
        private List<Piece> PutBefore(int record, Piece piece)
        {
            List<Piece> slot = _slots?[record];

            if (slot == null)
            {
                slot = new List<Piece> { new Piece(new List<Rec> { Original(record) }) };
                Put(record, slot);
            }

            slot.Insert(slot.Count - 1, piece);
            _editCount++;

            if (piece.Records.Exists(r => r.Type == "CLASS"))
            {
                ClassWritten();
            }

            if (KeepsTableNames && InTables(record))
            {
                TablesAdded(record, slot, piece);
            }

            if (_objects != null && InObjectsOrTables(record))
            {
                _objects = null;
            }

            if (_insertNames != null)
            {
                InsertsWritten(piece.Records);
            }

            if (_usage != null)
            {
                UsagePut(piece.Records);
            }

            return slot;
        }

        /// <summary>
        /// The records of an entity written anew: in the place of its first record, its others put out. Where
        /// <paramref name="namesKept"/> says so, the names the first record gives to the INSERTs are kept already.
        /// </summary>
        private void SetRecords(DxfItem item, List<Rec> records, bool namesKept = false)
        {
            // A record of no space, as one of a table or an object, may be one of the tables read by name, or of the objects.
            if (KeepsTableNames && item.Parent == null && item.Space == null)
            {
                TablesWritten(RecordsOf(item));
                TablesWritten(records);
                _objects = null;
            }

            // An INSERT is the first record of its entity: the records that follow one (an ATTRIB, a VERTEX, a SEQEND) are not
            // read, as 20 000 vertices set one at a time would read them all each time.
            if (_insertNames != null && item.Parent == null && !namesKept)
            {
                InsertsWritten(records[0]);
            }

            // Records written anew in their place may have been changed in it already, so that what they used is not known.
            if (item.Parent == null && item.Piece != null)
            {
                UsageChanged();
            }

            TakePendingData(item, records);
            _editCount++;

            // An MTEXT written anew may name others of its block as its columns, which are then no entities of their own.
            if (_drawOrders != null && item.Space != null && item.Type == "MTEXT")
            {
                ForgetDrawOrders(item.Space);
            }

            // A record that follows an entity is written in its place among the entity's records.
            if (item.Parent != null)
            {
                // In place where the entity's records are written anew already, as a VERTEX set one at a time would copy
                // all of them each time.
                List<Rec> all = item.Parent.Piece != null ? item.Parent.Piece.Records : RecordsOf(item.Parent);
                all[item.Index] = records[0];
                SetRecords(item.Parent, all);
                item.Parent.Changed(all[0].Type);
                return;
            }

            if (item.Piece != null)
            {
                item.Piece.Records = records;
                return;
            }

            var piece = new Piece(records);
            Put(item.First, new List<Piece> { piece });

            for (int i = item.First + 1; i < item.First + item.Count; i++)
            {
                Put(i, new List<Piece>());
            }

            item.Piece = piece;
        }

        /// <summary>The ENDSEC of the last ENTITIES section, before which new entities go.</summary>
        private int EntitiesEnd()
        {
            int end = -1;

            foreach (Section section in _sections)
            {
                if (section.Name == "ENTITIES")
                {
                    end = section.Last;
                }
            }

            return end;
        }

        /// <summary>
        /// Writes the file as it stands: the bytes as read, but where records were written in the place of others, each run
        /// of records not changed written at once.
        /// </summary>
        private void WriteEdited(Stream stream) => EachSlice(0, stream.Write);

        /// <summary>
        /// Walks the byte slices of the file as it stands from <paramref name="from"/> (0 for raw bytes including any UTF-8
        /// mark, <see cref="DxfReader.TextDecoding.Start"/> for decoded text): each unchanged run in one slice, each edited
        /// record in its own.
        /// </summary>
        private void EachSlice(int from, Action<byte[], int, int> take)
        {
            EndBulkPlace();
            if (_slots == null)
            {
                if (_length > from)
                {
                    take(_bytes, from, _length - from);
                }

                return;
            }

            int run = from;

            for (int i = 0; i < _starts.Length; i++)
            {
                List<Piece> slot = _slots[i];

                if (slot == null)
                {
                    continue;
                }

                if (_starts[i] > run)
                {
                    take(_bytes, run, _starts[i] - run);
                }

                foreach (Piece piece in slot)
                {
                    foreach (Rec record in piece.Records)
                    {
                        int count = record.End - record.Start;

                        if (count > 0)
                        {
                            take(record.Bytes, record.Start, count);
                        }
                    }
                }

                run = End(i);
            }

            if (_length > run)
            {
                take(_bytes, run, _length - run);
            }
        }

        /// <summary>
        /// Gets the current <c>$ACADVER</c> header value after flushing pending edits; null where the header names none.
        /// </summary>
        internal string CurrentVersion()
        {
            Flush();
            return
                _header.TryGetValue("$ACADVER", out IReadOnlyList<DxfTypedValue> groups)
                && groups.Count > 0
                && groups[0].TypeCode == 1
                ? groups[0].Value.Trim()
                : null;
        }

        /// <summary>
        /// Walks every (code, value) pair of the file as <see cref="ToText"/> would decode it, straight from the file's byte
        /// slices without building a whole-file <see cref="MemoryStream"/> or <see cref="string"/>. Returning false from
        /// <paramref name="take"/> stops the walk early. <see cref="EachSlice"/> cuts only on record boundaries, so no line
        /// crosses a slice.
        /// </summary>
        internal void ReadGroups(Func<int, string, long, long, bool> take, out bool firstLinePadded)
        {
            Flush();
            long total = 0;
            EachSlice(_decoding.Start, (_, __, count) => total += count);

            var interned = new string[8192];
            long read = 0;
            bool first = true;
            bool padded = false;
            bool stopped = false;

            EachSlice(_decoding.Start, (bytes, offset, count) =>
            {
                if (stopped || count <= 0)
                {
                    return;
                }

                int at = offset;
                int end = offset + count;

                while (at < end && !stopped)
                {
                    int code;

                    if (!first && TryPlainCode(bytes, at, end, out int plainCode, out int afterCode))
                    {
                        read += afterCode - at;
                        at = afterCode;
                        code = plainCode;
                    }
                    else
                    {
                        int codeEnd = LineEnd(bytes, at, end, out int next);
                        int codeLen = codeEnd - at;
                        read += next - at;

                        if (first)
                        {
                            first = false;
                            padded = codeLen > 0 && bytes[at] == (byte)' ';
                        }

                        if (read >= total && IsAsciiWhitespace(bytes, at, codeLen))
                        {
                            break;
                        }

                        if (!TryCode(bytes, at, codeEnd, out code))
                        {
                            string text = _decoding.GetString(bytes, at, codeLen).Trim();

                            if (read >= total && text.Length == 0)
                            {
                                break;
                            }

                            if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out code))
                            {
                                throw new FormatException(
                                    "The DXF text has a group code that is not a number: " + text + "."
                                );
                            }
                        }

                        at = next;
                    }

                    string value;

                    if (at >= end)
                    {
                        value = string.Empty;
                    }
                    else
                    {
                        int valueEnd = LineEnd(bytes, at, end, out int next);
                        read += next - at;
                        value = DecodeInterned(bytes, at, valueEnd - at, interned);
                        at = next;
                    }

                    if (!take(code, value, read, total))
                    {
                        stopped = true;
                    }
                }
            });

            firstLinePadded = padded;
        }

        private string DecodeInterned(byte[] bytes, int start, int length, string[] interned)
        {
            if (length == 0)
            {
                return string.Empty;
            }

            if (length <= 32)
            {
                uint hash = 2166136261;
                int stop = start + length;
                bool ascii = true;

                for (int i = start; i < stop; i++)
                {
                    byte b = bytes[i];

                    if (b >= 0x80)
                    {
                        ascii = false;
                        break;
                    }

                    hash = unchecked((hash ^ b) * 16777619);
                }

                if (ascii)
                {
                    int slot = (int)(hash & (uint)(interned.Length - 1));
                    string held = interned[slot];

                    if (held != null && held.Length == length && Spells(held, bytes, start))
                    {
                        return held;
                    }

                    held = Encoding.ASCII.GetString(bytes, start, length);
                    interned[slot] = held;
                    return held;
                }
            }

            return _decoding.GetString(bytes, start, length);
        }

        private static bool IsAsciiWhitespace(byte[] bytes, int start, int length)
        {
            int stop = start + length;

            for (int i = start; i < stop; i++)
            {
                byte b = bytes[i];

                if (b != (byte)' ' && b != (byte)'\t' && b != (byte)'\r' && b != (byte)'\v' && b != (byte)'\f')
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Sees to what changes leave for the saving: what pointed at an entity removed, and the header's <c>$HANDSEED</c>
        /// and extents.
        /// </summary>
        private void Flush()
        {
            WriteMovedNodes();
            CutLeftPlane();
            CutReshaped();

            if (_removed != null && _removed.Count > _cleaned)
            {
                Clean();
            }

            FlushHeader();
        }

        /// <summary>
        /// Sees to the header alone, its <c>$HANDSEED</c> and extents, for reading it: what pointed at what was erased is seen
        /// to when the file is saved or its text asked for, so that reading the header after each erasure costs nothing more.
        /// </summary>
        private void FlushHeader()
        {
            GrowPending();

            if (_headerStale)
            {
                _headerStale = false;
                UpdateHeader();
            }
        }

        #endregion

        #region Changing an entity

        /// <summary>
        /// An item taken out of the file is not changed, but for an entity erased from its space
        /// (<see cref="IsErasedEntity"/>), which AutoCAD 2021 writes where it is opened erased.
        /// </summary>
        private void Editable(DxfItem item)
        {
            if (item.IsRemoved)
            {
                if (!IsErasedEntity(item))
                {
                    Refuse(item);
                }

                // What the change may have pointed at the entity, as a new extension dictionary of its own or a reactor of an
                // entity of the drawing, goes at the next saving as at its erasing.
                _cleaned = -1;
            }

            NoteChanged(item);
        }

        /// <summary>
        /// Whether an item is an entity erased from its space, or a record that follows one (a VERTEX, an ATTRIB): one that
        /// can be brought back with what was written into it. An object of the OBJECTS section, a record of a table and a
        /// follower taken out of its entity are none.
        /// </summary>
        internal static bool IsErasedEntity(DxfItem item) =>
            item.Parent == null ? item.Space != null && item.Piece != null : item.Parent.IsRemoved;

        /// <summary>
        /// As <see cref="Editable"/>, for the vertices put into a 2D or 3D POLYLINE and those a change of its type makes and
        /// takes out, which AutoCAD 2021 does to an erased one too; a mesh (flag 16 or 64 of group 70) and an INSERT's ATTRIBs
        /// are refused as <see cref="Standing(DxfItem)"/> refuses them.
        /// </summary>
        private void Vertexing(DxfItem item)
        {
            // The flags are read of an erased one alone: a standing item is asked nothing more for each vertex it is given.
            if (
                item.IsRemoved
                && item.Type == "POLYLINE"
                && item.Parent == null
                && !(int.TryParse(ValueOf(item, 70)?.Trim(), out int flags) && (flags & 80) != 0)
            )
            {
                Editable(item);
            }
            else
            {
                Standing(item);
            }
        }

        /// <summary>As <see cref="Editable"/>, for what takes records out or puts them in, which an erased entity is refused.</summary>
        private void Standing(DxfItem item)
        {
            if (item.IsRemoved)
            {
                Refuse(item);
            }

            NoteChanged(item);
        }

        private static void Refuse(DxfItem item) =>
            throw new InvalidOperationException(
                "The " + item.Type + " was removed from its space, and is not changed."
            );

        /// <summary>
        /// Notes a table of a drawing that is changed: a DWG writer makes its content anew. One in no file is not noted: the
        /// file it waits in is shared and long-lived, and would keep every table ever made, with what each one read.
        /// </summary>
        private void NoteChanged(DxfItem item)
        {
            if (!_detached && item.Type == "ACAD_TABLE")
            {
                ChangedTables.Add(item);
            }
        }

        /// <summary>What an entity's change leaves to be read again: the placing of the INSERTs, which reads the layers of the drawing.</summary>
        private void Edited()
        {
            _placerKept = null;
            _placer = new Lazy<DxfReader.Placer>(NewPlacer);
            _editCount++;
            _blockVersion++;
            _blockBounds = null;
            _insertExtents = null;
            _unplacedBlocks = null;
        }

        /// <summary>
        /// What the change of an entity leaves to be read again, as <see cref="Edited()"/>, but for the blocks of the placing,
        /// which an entity of model or paper space does not write to: they are kept, and only the layers are read again. An
        /// entity of a block, or one that is in no space (a table's record, the BLOCK of a block), leaves the whole placing to
        /// be read again, but for an entity of a block no INSERT names (a dimension's picture), which leaves it as it is
        /// (<see cref="KeepPlacing"/>), and an object of the OBJECTS section: the placing reads the layers, the blocks and the
        /// INSERTs, none of which an object holds.
        /// </summary>
        private void EntityEdited(DxfItem item)
        {
            DxfSpace space = (item.Parent ?? item).Space;

            if (space == null && IsObject(item))
            {
                ObjectEdited();
                return;
            }

            if (space != null && space.Kind == DxfSpaceKind.Block && KeepPlacing((item.Parent ?? item).Block))
            {
                return;
            }

            if (space == null || space.Kind == DxfSpaceKind.Block)
            {
                Edited();
                return;
            }

            _placer = new Lazy<DxfReader.Placer>(NewPlacer);
            _editCount++;
        }

        internal void SetLayer(DxfItem item, string value, bool partsOfItsLayerOnly = false)
        {
            if (string.Equals(value, item.Layer, StringComparison.Ordinal))
            {
                return;
            }

            // DXF has every entity name its layer: none is refused where the record names one.
            if (value == null)
            {
                throw new ArgumentNullException(
                    nameof(value),
                    "An entity is on a layer: give one, 0 where it is to be on none of its own."
                );
            }

            Editable(item);

            if (value != null)
            {
                if (!TakesBarName("LAYER", value))
                {
                    CheckName(value, nameof(value));
                }

                EnsureLayer(value);
            }

            SetGroup(item, 8, value, true, partsOfItsLayerOnly ? DxfReader.NameOf(item.Layer ?? "0") : null);
        }

        internal void SetColour(DxfItem item, int? value)
        {
            if (value == item.Colour)
            {
                return;
            }

            Editable(item);

            if (value.HasValue && (value.Value < 0 || value.Value > 256))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(value),
                    value,
                    "The colour of an entity is an AutoCAD colour index from 1 to 255, 0 for BYBLOCK or 256 for BYLAYER."
                );
            }

            SetGroup(item, 62, value?.ToString(CultureInfo.InvariantCulture), false);
        }

        internal void SetTrueColour(DxfItem item, int? value)
        {
            if (value == item.TrueColour)
            {
                return;
            }

            Editable(item);

            if (value.HasValue && (value.Value < 0 || value.Value > 0xFFFFFF))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(value),
                    value,
                    "A true colour is red, green and blue, 0 to 0xFFFFFF."
                );
            }

            if (value.HasValue && !TakesTrueColours)
            {
                throw new InvalidOperationException(
                    "A DXF " + VersionSaid() + " has no true colours, which came with R2004 (AC1018)."
                );
            }

            SetGroup(item, 420, value?.ToString(CultureInfo.InvariantCulture), false);
        }

        internal void SetLinetype(DxfItem item, string value)
        {
            if (string.Equals(value, item.Linetype, StringComparison.Ordinal))
            {
                return;
            }

            Editable(item);

            if (
                value != null
                && !HasLinetype(value)
                && !(Database != null && Database.Resolved(Database.LinetypeTable, value) && HasLinetype(value))
            )
            {
                throw new ArgumentException(
                    "The linetype "
                        + value
                        + " is not in the file's linetype table: give one of it, BYLAYER or BYBLOCK.",
                    nameof(value)
                );
            }

            SetGroup(item, 6, value, false);
        }

        internal void SetLineweight(DxfItem item, int? value)
        {
            if (value == item.Lineweight)
            {
                return;
            }

            Editable(item);

            if (value.HasValue && !(value.Value >= -3 && value.Value <= -1) && !DxfShape.IsLineweight(value.Value))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(value),
                    value,
                    "A lineweight is -3 for the default, -2 by block, -1 by layer, or one of AutoCAD's in hundredths of a millimetre, such as 25 or 35."
                );
            }

            if (value.HasValue && !Style.Lineweights)
            {
                throw new InvalidOperationException(
                    "A DXF " + VersionSaid() + " has no lineweights, which came with R2000 (AC1015)."
                );
            }

            SetGroup(item, 370, value?.ToString(CultureInfo.InvariantCulture), false);
        }

        /// <summary>The text of the first group of a code among those every entity has (AcDbEntity), outside the groups of the applications; null where it has none.</summary>
        internal string CommonValue(DxfItem item, int code)
        {
            Rec record = RecordAt(item, 0);
            List<Pair> pairs = PairsOf(record);
            int data = DataAt(record, pairs);
            int body = BodyAt(record, pairs, data);
            bool braced = false;

            for (int i = 1; i < (body >= 0 ? body : data); i++)
            {
                if (pairs[i].Code == 102)
                {
                    braced = Text(record, pairs[i]).Trim().StartsWith("{", StringComparison.Ordinal);
                }
                else if (!braced && pairs[i].Code == code)
                {
                    return Text(record, pairs[i]);
                }
            }

            return null;
        }

        /// <summary>Writes the plot style of an entity, its groups 380 and 390 where AutoCAD writes them, last of those every entity has; each left out where null.</summary>
        internal void SetPlotStyle(DxfItem item, string type, string handle)
        {
            if (
                string.Equals(CommonValue(item, 380)?.Trim(), type, StringComparison.Ordinal)
                && DxfDatabase.SameHandle(CommonValue(item, 390)?.Trim() ?? string.Empty, handle ?? string.Empty)
            )
            {
                return;
            }

            Editable(item);
            List<Rec> records = RecordsOf(item);
            Rec record = records[0];
            List<Pair> pairs = PairsOf(record);
            int data = DataAt(record, pairs);
            int body = BodyAt(record, pairs, data);
            int end = body >= 0 ? body : data;
            var b = new Builder(this);
            bool braced = false;

            void Put()
            {
                if (type != null)
                {
                    b.Group(380, type);
                }

                if (handle != null)
                {
                    b.Group(390, handle);
                }
            }

            for (int i = 0; i < pairs.Count; i++)
            {
                if (i == end)
                {
                    Put();
                }

                if (i > 0 && i < end)
                {
                    if (pairs[i].Code == 102)
                    {
                        braced = Text(record, pairs[i]).Trim().StartsWith("{", StringComparison.Ordinal);
                    }
                    else if (!braced && (pairs[i].Code == 380 || pairs[i].Code == 390))
                    {
                        continue;
                    }
                }

                b.Raw(record, pairs[i]);
            }

            if (end == pairs.Count)
            {
                Put();
            }

            records[0] = b.Done(record.Type);
            SetRecords(item, records);
            item.Changed(records[0].Type);
            EntityEdited(item);
        }

        internal void SetThickness(DxfItem item, double value)
        {
            if (BitConverter.DoubleToInt64Bits(value) == BitConverter.DoubleToInt64Bits(item.Thickness))
            {
                return;
            }

            Editable(item);
            Guard.Finite(value, nameof(value), "A thickness has to be a finite number.");

            if (value != 0.0 && !Thick.Contains(item.Type))
            {
                throw new InvalidOperationException(
                    "A "
                        + item.Type
                        + " has no thickness: the LINE, POINT, CIRCLE, ARC, LWPOLYLINE, POLYLINE, TEXT, SOLID and TRACE have one."
                );
            }

            SetGroup(item, 39, value == 0.0 ? null : Numbers.Exact(value + 0.0), false);
        }

        /// <summary>
        /// Sets a group of the look of an entity's record: the value of the first group of its code in place, or a new group
        /// where AutoCAD writes it, or none where the value is null. A layer is set on the vertices and the end of a POLYLINE
        /// and the end of an INSERT's attributes too, where they name one; every group of the look of a POLYLINE is set on its
        /// vertices, as <see cref="VertexLook"/> says.
        /// </summary>
        private void SetGroup(DxfItem item, int code, string value, bool following, string followingLayer = null)
        {
            List<Rec> records = RecordsOf(item);
            bool changed = false;
            bool common = code == 60 || (code != 39 && BodyReusesLookCodes(records[0].Type));

            if (WithGroup(records[0], code, value, true, out Rec head, common))
            {
                records[0] = head;
                changed = true;
            }

            bool polyline = records[0].Type == "POLYLINE";

            // A group of the look goes on every vertex, a colour but on a face record; a face is read only for a colour.
            bool look = polyline && TakesLook(code, false);
            bool colour = look && !TakesLook(code, true);

            for (int i = 1; i < records.Count; i++)
            {
                Rec next;

                if (followingLayer != null && !IsOnLayer(records[i], followingLayer))
                {
                    continue;
                }

                if (look && records[i].Type == "VERTEX" && !(colour && IsFaceRecord(records[i])))
                {
                    if (WithGroup(records[i], code, value, true, out next, common))
                    {
                        records[i] = next;
                        changed = true;
                    }

                    continue;
                }

                bool belongs = polyline || records[i].Type == "SEQEND";

                if (following && belongs && WithGroup(records[i], code, value, false, out next, common))
                {
                    records[i] = next;
                    changed = true;
                }
            }

            if (!changed)
            {
                return;
            }

            SetRecords(item, records);
            item.Changed(records[0].Type);
            EntityEdited(item);
        }

        /// <summary>Whether a record names a layer (group 8), letters of either case the same.</summary>
        private bool IsOnLayer(Rec record, string layer)
        {
            List<Pair> pairs = PairsOf(record);
            int data = DataAt(record, pairs);

            for (int i = 1; i < data; i++)
            {
                if (pairs[i].Code == 8)
                {
                    return string.Equals(
                        DxfReader.NameOf(Text(record, pairs[i])),
                        layer,
                        StringComparison.OrdinalIgnoreCase
                    );
                }
            }

            return false;
        }

        /// <summary>
        /// A record with the first group of a code, before its extended data and outside the groups of an application
        /// (102), given a value: in place, its code line and line end kept and a whole number padded as the old one was; put
        /// where AutoCAD writes it, where asked to and there is none; or taken out, the value being null. False where nothing
        /// changes. When <paramref name="common"/> is true, the search stops at the entity's own subclass marker
        /// (<see cref="BodyAt"/>) so groups inside an entity's body (such as a table cell's colour 62) are not read or overwritten.
        /// </summary>
        private bool WithGroup(Rec record, int code, string value, bool insert, out Rec changed, bool common = false)
        {
            changed = record;
            List<Pair> pairs = PairsOf(record);
            int data = DataAt(record, pairs);
            int body = common ? BodyAt(record, pairs, data) : -1;
            int scanEnd = body >= 0 ? body : data;
            int at = -1;
            bool braced = false;

            for (int i = 1; i < scanEnd && at < 0; i++)
            {
                if (pairs[i].Code == 102)
                {
                    braced = Text(record, pairs[i]).Trim().StartsWith("{", StringComparison.Ordinal);
                }
                else if (!braced && pairs[i].Code == code)
                {
                    at = i;
                }
            }

            int put = -1;

            if (at < 0)
            {
                if (value == null || !insert)
                {
                    return false;
                }

                put = PlaceOf(record, pairs, code, data);
            }
            else if (value != null)
            {
                string was = Text(record, pairs[at]);

                if (string.Equals(was, value, StringComparison.Ordinal))
                {
                    return false;
                }

                // A whole number right-aligned, as AutoCAD writes its colours and flags, stays so.
                if (IsWhole(code) && was.Length > value.Length && was.StartsWith(" ", StringComparison.Ordinal))
                {
                    value = value.PadLeft(was.Length);
                }
            }

            var b = new Builder(this);

            for (int i = 0; i < pairs.Count; i++)
            {
                if (i == put)
                {
                    b.Group(code, value);
                }

                if (i != at)
                {
                    b.Raw(record, pairs[i]);
                }
                else if (value != null)
                {
                    b.Raw(record, pairs[i].Start, pairs[i].ValueStart);
                    b.Value(value);
                    b.Raw(record, pairs[i].ValueEnd, pairs[i].End);
                }
            }

            if (put == pairs.Count)
            {
                b.Group(code, value);
            }

            changed = b.Done(record.Type);
            return true;
        }

        /// <summary>
        /// Where a new group of the look goes in a record, as AutoCAD orders them: after the last of those it writes before it
        /// in the part all entities have (67, 410, 8, 6, 62, 370, 48, 60, 420, 430), else after the handle, the groups of the
        /// applications, the owner and the marker AcDbEntity; a thickness first in the type's own part where it has one.
        /// </summary>
        private int PlaceOf(Rec record, List<Pair> pairs, int code, int data)
        {
            int body = BodyAt(record, pairs, data);

            if (code == 39 && body >= 0)
            {
                return body + 1;
            }

            // A transparency (440) goes after all of the look, the name of a colour book (430) among it; a plot style (390) after
            // the transparency, as AutoCAD writes them.
            int rank =
                code == 39 || code == 440 ? LookOrder.Length
                : code == 390 ? LookOrder.Length + 1
                : Array.IndexOf(LookOrder, code);
            int end = body >= 0 ? body : data;
            int after = -1;
            int lead = 1;
            bool braced = false;

            for (int i = 1; i < end; i++)
            {
                Pair pair = pairs[i];

                if (pair.Code == 102)
                {
                    string said = Text(record, pair).Trim();
                    braced = said.StartsWith("{", StringComparison.Ordinal);
                    lead = braced ? lead : i + 1;
                    continue;
                }

                if (braced)
                {
                    continue;
                }

                int order = code == 390 && pair.Code == 440 ? LookOrder.Length : Array.IndexOf(LookOrder, pair.Code);

                if (order >= 0 && order < rank)
                {
                    after = i;
                }

                if (
                    pair.Code == 5
                    || pair.Code == 105
                    || pair.Code == 330
                    || (pair.Code == 100 && Text(record, pair).Trim() == "AcDbEntity")
                )
                {
                    lead = i + 1;
                }
            }

            return after >= 0 ? after + 1 : lead;
        }

        /// <summary>Where the extended data of a record begins: its first group 1001; the end of the record where it has none.</summary>
        private static int DataAt(Rec record, List<Pair> pairs)
        {
            for (int i = 1; i < pairs.Count; i++)
            {
                if (pairs[i].Code == 1001)
                {
                    return i;
                }
            }

            return pairs.Count;
        }

        /// <summary>
        /// Where the part of a record of its type's own begins: its first subclass marker other than AcDbEntity, outside the
        /// groups of the applications and before its extended data; -1 where it has none, as a record of R12 has none.
        /// </summary>
        private int BodyAt(Rec record, List<Pair> pairs, int data)
        {
            bool braced = false;

            for (int i = 1; i < data; i++)
            {
                if (pairs[i].Code == 102)
                {
                    braced = Text(record, pairs[i]).Trim().StartsWith("{", StringComparison.Ordinal);
                }
                else if (!braced && pairs[i].Code == 100 && !ValueIs(record, pairs[i], "AcDbEntity"))
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>
        /// Whether the value of a group, trimmed, begins with a brace, as <c>Text(record, start, end).Trim().StartsWith("{")</c>
        /// reads it: told from the bytes up to the first that is not ASCII white space (a space, 9 to 13), which every
        /// code page the reader takes reads as itself; read as text where that byte is beyond ASCII. The group 102 that opens or
        /// closes an application's group is made no string, as an entity's registered applications and reactors are asked of
        /// every entity of a drawing that has them.
        /// </summary>
        private bool StartsWithBrace(Rec record, int start, int end)
        {
            byte[] bytes = record.Bytes;

            for (int i = start; i < end; i++)
            {
                byte b = bytes[i];

                if (b == ' ' || (b >= 9 && b <= 13))
                {
                    continue;
                }

                return b < 0x80
                    ? b == (byte)'{'
                    : Text(record, start, end).Trim().StartsWith("{", StringComparison.Ordinal);
            }

            return false;
        }

        /// <summary>
        /// Whether the value of a group, trimmed, is a text of ASCII letters, as <c>Text(record, pair).Trim() == text</c> reads
        /// it: told from the bytes where they are ASCII with no control but a tab, as every code page the reader takes reads
        /// them as themselves, so that the subclass markers of every entity drawn are not made strings; read as text otherwise.
        /// </summary>
        private bool ValueIs(Rec record, Pair pair, string text)
        {
            byte[] bytes = record.Bytes;
            int start = pair.ValueStart;
            int end = pair.ValueEnd;

            for (int i = start; i < end; i++)
            {
                if (bytes[i] >= 0x80 || (bytes[i] < 0x20 && bytes[i] != '\t'))
                {
                    return Text(record, pair).Trim() == text;
                }
            }

            while (start < end && (bytes[start] == ' ' || bytes[start] == '\t'))
            {
                start++;
            }

            while (end > start && (bytes[end - 1] == ' ' || bytes[end - 1] == '\t'))
            {
                end--;
            }

            if (end - start != text.Length)
            {
                return false;
            }

            for (int i = 0; i < text.Length; i++)
            {
                if (bytes[start + i] != text[i])
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsWhole(int code) =>
            (code >= 60 && code <= 99)
            || (code >= 170 && code <= 179)
            || (code >= 270 && code <= 289)
            || (code >= 370 && code <= 379)
            || (code >= 420 && code <= 429);

        /// <summary>Whether a name of a layer is one <see cref="CheckName"/> takes.</summary>
        internal static bool IsLayerName(string name)
        {
            if (name.Length == 0 || name.Trim().Length != name.Length)
            {
                return false;
            }

            foreach (char c in name)
            {
                if (c < ' ' || NotInNames.IndexOf(c) >= 0)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Whether a name with a | between other letters is one a setter takes: one the table has a record of the drawing's own
        /// of (its flag 16 not set), letters of either case the same, as AutoCAD 2021 took CLAYER x|z and a TextStyleId of
        /// x|zs; for an entity in no file, any such name, which the drawing it is added to checks.
        /// </summary>
        /// <param name="table">The table: LAYER, STYLE or DIMSTYLE.</param>
        /// <param name="name">The name set.</param>
        /// <param name="own">Whether a record of an external reference is none: an object takes a text style xr|TXT of one.</param>
        internal bool TakesBarName(string table, string name, bool own = true) =>
            name.IndexOf('|') > 0
            && name[name.Length - 1] != '|'
            && IsLayerName(name.Replace('|', '_'))
            && (_detached || HasRecordNamed(table, name, own));

        /// <summary>Whether a table lists a record of a name, letters of either case the same; of the drawing's own alone where asked.</summary>
        internal bool HasRecordNamed(string table, string name, bool own)
        {
            string plain = DxfReader.NameOf(name);
            string key = table + "\n" + plain;

            // The record found for the name before is asked first, as it stands now: 50 000 objects put on x|z one by one
            // walked a table of 500 layers for each, 15 s. Renamed, erased or flagged since, it is not the one, and the table
            // is walked.
            if (
                _foundByName != null
                && _foundByName.TryGetValue(key, out DxfItem before)
                && IsStillHeld(before)
                && IsRecordNamed(before, plain, own)
            )
            {
                return true;
            }

            foreach (DxfItem record in TableItems(table))
            {
                if (IsRecordNamed(record, plain, own))
                {
                    LazyInitializer.EnsureInitialized(ref _foundByName, () =>
                        new ConcurrentDictionary<string, DxfItem>(StringComparer.OrdinalIgnoreCase)
                    )[key] = record;
                    return true;
                }
            }

            return false;
        }

        // The records HasRecordNamed found, each by its table and name: a hint checked each time, never taken on its word.
        // Concurrent, for the drawing of a reference is asked by whatever thread copies entities out of it.
        private ConcurrentDictionary<string, DxfItem> _foundByName;

        private bool IsRecordNamed(DxfItem record, string plain, bool own) =>
            string.Equals(
                DxfReader.NameOf(ValueOf(record, 2) ?? string.Empty),
                plain,
                StringComparison.OrdinalIgnoreCase
            )
            && (
                !own
                || !int.TryParse(
                    ValueOf(record, 70)?.Trim(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int flags
                )
                || (flags & 16) == 0
            );

        // Whether a record of a table found earlier is in the file still.
        private bool IsStillHeld(DxfItem item)
        {
            if (item.IsRemoved)
            {
                return false;
            }

            if (item.First < 0)
            {
                return item.Piece != null && !item.Piece.Gone && item.Piece.Records.Count > 0;
            }

            return _slots?[item.First] == null || Current(item.First, item.First + item.Count).Count > 0;
        }

        // The characters AutoCAD takes in no name of a layer, past the control characters.
        private const string NotInNames = "<>/\":;?*|=`";

        /// <summary>A name of a layer AutoCAD takes: not empty, no space at either end, no control character and none of &lt;&gt;/":;?*|=`.</summary>
        private static void CheckName(string name, string parameter)
        {
            if (name.Length == 0 || name.Trim().Length != name.Length)
            {
                throw new ArgumentException(
                    "The name of a layer has to be given, with no space at either end: '" + name + "' is not one.",
                    parameter
                );
            }

            foreach (char c in name)
            {
                if (c < ' ' || NotInNames.IndexOf(c) >= 0)
                {
                    throw new ArgumentException(
                        "The name of a layer cannot have a control character or any of < > / \" : ; ? * | = ` in it, as AutoCAD does not take them: '"
                            + name
                            + "' has one.",
                        parameter
                    );
                }
            }
        }

        private string VersionSaid() =>
            Version != null ? "of version " + Version : "with no version, which is one of R12";

        #endregion

        #region Setting the shape

        /// <summary>
        /// Writes an entity anew from a shape: the groups of its geometry from the shape, by the writer's overload of Add for
        /// it, and every other group kept as it was, in its order; its type changed where the shape is written as another,
        /// what the old type alone had then left out. A POLYLINE's vertices are written anew, its end kept. Where
        /// <paramref name="given"/> are given, they are written in the place of the shape's, the type and own groups of the
        /// entity followed by those of the records that follow it, as a polyline converted to the other kind takes the place of
        /// the old one, its handle and look kept. Where <paramref name="heavy"/> is set, a chain or loop of a plane is written
        /// as the POLYLINE of the plane the writer writes for a file older than R14, as a <see cref="DxfPolyline2d"/> takes one.
        /// Where <paramref name="sameAs"/> is given, it stands for the shape the entity has now in the test of whether the shape
        /// is written as that one is, written by the same route as the new shape.
        /// </summary>
        internal void SetShape(
            DxfItem item,
            object shape,
            List<KeyValuePair<string, List<DxfTypedValue>>> given = null,
            bool heavy = false,
            object sameAs = null
        )
        {
            if (shape == null && given == null)
            {
                // No shape where the entity has none is the value its getter gives, and changes nothing; so too for a LEADER or a
                // MULTILEADER, read as its lines since but given none, as before.
                if (item.Shape == null || item.Type == "LEADER" || item.Type == "MULTILEADER")
                {
                    return;
                }

                throw new ArgumentNullException("value");
            }

            IReadOnlyList<object> now = item.Shapes;

            if (given == null && now.Count == 1 && ReferenceEquals(now[0], shape))
            {
                return;
            }

            Editable(item);

            if (given == null && !Shaped.Contains(item.Type))
            {
                throw new InvalidOperationException(
                    "A "
                        + item.Type
                        + " has no shape of the library's to set: those of the types a shape is written as do, "
                        + string.Join(", ", new SortedSet<string>(Shaped, StringComparer.Ordinal))
                        + "; an INSERT is placed as it stands, and a LEADER and a MULTILEADER are read as their lines but not written from a shape."
                );
            }

            List<Rec> records = RecordsOf(item);
            Rec head = records[0];
            List<Pair> pairs = PairsOf(head);
            int hidden = item.Type == "3DFACE" ? FirstWhole(head, pairs, 70) : 0;
            double thickness = item.Thickness;
            double[] extents = null;
            List<KeyValuePair<string, List<DxfTypedValue>>> written = given
                ?? Written(shape, hidden, thickness, "value", out extents, heavy);

            // A shape written as the entity is written now, group for group, is the shape it has: nothing to change.
            if (given == null && now.Count == 1 && SameWriting(written, sameAs ?? now[0], hidden, thickness, heavy))
            {
                return;
            }

            string type = written[0].Key;
            bool same = type == head.Type;
            int data = DataAt(head, pairs);
            int body = BodyAt(head, pairs, data);
            var before = new List<int>();
            var after = new List<int>();
            int raised = -1;
            bool braced = false;
            bool embedded = false;

            for (int i = 1; i < data; i++)
            {
                Pair pair = pairs[i];
                bool inHead = body >= 0 && i < body;
                List<int> keep = inHead || body < 0 ? before : after;

                if (pair.Code == 102)
                {
                    braced = Text(head, pair).Trim().StartsWith("{", StringComparison.Ordinal);
                    keep.Add(i);
                    continue;
                }

                if (braced)
                {
                    keep.Add(i);
                    continue;
                }

                // The thickness is written where the new type has one, as the file spelled it where it is the same.
                if (pair.Code == 39)
                {
                    raised = raised < 0 ? i : raised;
                    continue;
                }

                // An object embedded in the record, as an MTEXT's columns, runs to its extended data and goes with the geometry.
                if (pair.Code == 101 || embedded)
                {
                    embedded = true;
                    continue;
                }

                if (pair.Code == 999)
                {
                    keep.Add(i);
                    continue;
                }

                // Before a marker that comes late, the groups of the geometry are the old shape's, and go as those after it do.
                if (inHead)
                {
                    if (same ? !IsShapeGroup(head.Type, pair.Code) : IsCommon(pair.Code) || pair.Code == 100)
                    {
                        keep.Add(i);
                    }

                    continue;
                }

                if (pair.Code == 100)
                {
                    if (Text(head, pair).Trim() == "AcDbEntity")
                    {
                        keep.Add(i);
                    }

                    continue;
                }

                if (same ? !IsShapeGroup(head.Type, pair.Code) : IsCommon(pair.Code))
                {
                    keep.Add(i);
                }
            }

            var b = new Builder(this);

            if (same)
            {
                b.Raw(head, pairs[0]);
            }
            else
            {
                b.Group(0, type);
            }

            // A record of R13 or later with no marker AcDbEntity is given it where AutoCAD writes it, after its handle, the
            // groups of the applications and its owner, as a record with markers has to have it.
            int marked =
                Style.Markers && !HasEntityMarker(head, pairs, data) ? EntityMarkerAt(head, pairs, before) : -1;

            for (int n = 0; n < before.Count; n++)
            {
                if (n == marked)
                {
                    b.Group(100, "AcDbEntity");
                }

                b.Raw(head, pairs[before[n]]);
            }

            if (marked == before.Count)
            {
                b.Group(100, "AcDbEntity");
            }

            List<DxfTypedValue> groups = written[0].Value;
            int k = 0;

            if (groups.Count > 0 && groups[0].TypeCode == 100)
            {
                b.Group(100, groups[0].Value);
                k = 1;
            }

            // The justification of a text is kept: a TEXT's 73 after the second marker of its text, where AutoCAD writes it,
            // and an MTEXT's attachment in the place of the writer's.
            var late = new List<int>();
            var keptCodes = new HashSet<int>();

            foreach (int i in after)
            {
                keptCodes.Add(pairs[i].Code);

                if (same && type == "TEXT" && pairs[i].Code == 73)
                {
                    late.Add(i);
                    continue;
                }

                b.Raw(head, pairs[i]);
            }

            for (; k < groups.Count; k++)
            {
                if (
                    same
                    && type == "MTEXT"
                    && (groups[k].TypeCode == 71 || groups[k].TypeCode == 72)
                    && keptCodes.Contains(groups[k].TypeCode)
                )
                {
                    continue;
                }

                if (groups[k].TypeCode == 39 && raised >= 0 && SameNumber(Text(head, pairs[raised]), groups[k].Value))
                {
                    b.Raw(head, pairs[raised]);
                }
                else
                {
                    b.Group(groups[k].TypeCode, groups[k].Value);
                }
            }

            foreach (int i in late)
            {
                b.Raw(head, pairs[i]);
            }

            for (int i = data; i < pairs.Count; i++)
            {
                b.Raw(head, pairs[i]);
            }

            Rec rewritten = b.Done(type);

            // A TEXT justified other than on the left of its baseline, aligned or fitted stands at its alignment point (11):
            // the new place is written there too, as ezdxf places one.
            if (same && type == "TEXT" && IsJustified(head, pairs))
            {
                var at = new Dictionary<int, string>();

                foreach (DxfTypedValue group in groups)
                {
                    if (
                        (group.TypeCode == 10 || group.TypeCode == 20 || group.TypeCode == 30)
                        && !at.ContainsKey(group.TypeCode)
                    )
                    {
                        at.Add(group.TypeCode, group.Value);
                    }
                }

                foreach (int code in new[] { 10, 20, 30 })
                {
                    if (
                        at.TryGetValue(code, out string value)
                        && WithOwnGroup(rewritten, code + 1, value, TextOrder, out Rec placed)
                    )
                    {
                        rewritten = placed;
                    }
                }
            }

            var result = new List<Rec> { rewritten };

            // The vertices are new; the end of a POLYLINE that stays one is kept, with its handle.
            string owner = item.Handle;
            bool endKept = false;
            Rec end = records[records.Count - 1];
            bool hasEnd = head.Type == "POLYLINE" && records.Count > 1 && end.Type == "SEQEND";

            for (int r = 1; r < written.Count; r++)
            {
                if (written[r].Key == "SEQEND" && hasEnd)
                {
                    result.Add(end);
                    endKept = true;
                    continue;
                }

                KeyValuePair<string, List<DxfTypedValue>> follower = written[r];
                result.Add(
                    Follower(follower, owner, f =>
                        KeepSpaceAndLayer(
                            f,
                            head,
                            pairs,
                            data,
                            follower.Key,
                            IsFaceRecord(follower.Key, follower.Value)
                        )
                    )
                );
            }

            for (int r = 1; r < records.Count; r++)
            {
                if (!(endKept && r == records.Count - 1))
                {
                    Retire(records[r]);
                }
            }

            RetireFollowers(item);
            SetRecords(item, result);
            item.Changed(type);

            if (given != null)
            {
                GrowBy(item);
            }
            else if (item.Block == null)
            {
                Grow(extents, item.IsPaper);
            }

            EntityEdited(item);
        }

        /// <summary>
        /// The records a shape is written as in this file, checked to be one entity the file's version can hold: a POLYLINE
        /// with its vertices and end is one. Heavy, a chain or loop of a plane is written as a POLYLINE whatever the version.
        /// </summary>
        private List<KeyValuePair<string, List<DxfTypedValue>>> Written(
            object shape,
            int hidden,
            double thickness,
            string parameter,
            out double[] extents,
            bool heavy = false
        )
        {
            Writing style = Style;
            List<KeyValuePair<string, List<DxfTypedValue>>> written = DxfWriter.RecordsOf(
                shape,
                hidden,
                thickness,
                style.Markers,
                style.Lightweight && !heavy,
                out extents
            );
            int entities = 0;

            foreach (KeyValuePair<string, List<DxfTypedValue>> record in written)
            {
                entities += record.Key == "VERTEX" || record.Key == "SEQEND" ? 0 : 1;
            }

            string name = shape.GetType().Name;

            if (entities != 1)
            {
                throw new ArgumentException(
                    "A "
                        + name
                        + " is written as "
                        + Number(entities)
                        + " entities, where an entity is one: give each part as an entity of its own.",
                    parameter
                );
            }

            if (!style.Markers && SinceR13.Contains(written[0].Key))
            {
                throw new ArgumentException(
                    "A "
                        + name
                        + " is written as a "
                        + written[0].Key
                        + ", which a DXF "
                        + VersionSaid()
                        + " cannot hold, and which has no form of R12 that is the same.",
                    parameter
                );
            }

            return written;
        }

        /// <summary>Whether a shape the entity has now is written as the records given, group for group.</summary>
        private bool SameWriting(
            List<KeyValuePair<string, List<DxfTypedValue>>> written,
            object was,
            int hidden,
            double thickness,
            bool heavy
        )
        {
            List<KeyValuePair<string, List<DxfTypedValue>>> before;

            try
            {
                before = DxfWriter.RecordsOf(was, hidden, thickness, Style.Markers, Style.Lightweight && !heavy, out _);
            }
            catch (ArgumentException)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }

            if (before.Count != written.Count)
            {
                return false;
            }

            for (int r = 0; r < before.Count; r++)
            {
                if (before[r].Key != written[r].Key || before[r].Value.Count != written[r].Value.Count)
                {
                    return false;
                }

                for (int g = 0; g < before[r].Value.Count; g++)
                {
                    if (
                        before[r].Value[g].TypeCode != written[r].Value[g].TypeCode
                        || !string.Equals(before[r].Value[g].Value, written[r].Value[g].Value, StringComparison.Ordinal)
                    )
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        /// <summary>
        /// A record that follows an entity, a VERTEX or a SEQEND: its type, a handle of its own, the entity as its owner, the
        /// marker AcDbEntity, what the entity's head gives it (its space and layer), then its own groups.
        /// </summary>
        private Rec Follower(KeyValuePair<string, List<DxfTypedValue>> written, string owner, Action<Builder> head)
        {
            Writing style = Style;
            var b = new Builder(this);
            b.Group(0, written.Key);

            if (UsesHandles())
            {
                b.Group(5, NewHandle());
            }

            if (style.Markers && owner != null)
            {
                b.Group(330, owner);
            }

            if (style.Markers)
            {
                b.Group(100, "AcDbEntity");
            }

            head(b);

            foreach (DxfTypedValue group in written.Value)
            {
                b.Group(group.TypeCode, group.Value);
            }

            return b.Done(written.Key);
        }

        /// <summary>
        /// The space (67) and the layer (8) of an entity's record, as it writes them, for a record that follows it; for a VERTEX
        /// of a POLYLINE the rest of its look too, as <see cref="VertexLook"/> says.
        /// </summary>
        private void KeepSpaceAndLayer(Builder b, Rec head, List<Pair> pairs, int data, string type, bool face)
        {
            bool vertex = type == "VERTEX" && head.Type == "POLYLINE";

            foreach (int code in vertex ? SpaceAndVertexLook : SpaceAndLayer)
            {
                if (vertex && !TakesLook(code, face) && code != 67)
                {
                    continue;
                }

                bool braced = false;

                for (int i = 1; i < data; i++)
                {
                    if (pairs[i].Code == 102)
                    {
                        braced = Text(head, pairs[i]).Trim().StartsWith("{", StringComparison.Ordinal);
                    }
                    else if (!braced && pairs[i].Code == code)
                    {
                        b.Raw(head, pairs[i]);
                        break;
                    }
                }
            }
        }

        private static readonly int[] SpaceAndLayer = { 67, 8 };

        /// <summary>
        /// The groups of the look of a POLYLINE its vertices carry, in the order AutoCAD writes them: the layer, linetype,
        /// colour, lineweight, linetype scale, visibility, true colour, colour book and transparency, which AutoCAD's setters
        /// of a polyline set on its vertices as well (their <c>doSubents</c>), and whose difference AUDIT reports
        /// (<c>AcDb2dVertex color != owner's</c>). A face record of a polyface mesh keeps a colour of its own.
        /// </summary>
        private static readonly int[] VertexLook = { 8, 6, 62, 370, 48, 60, 420, 430, 440 };

        private static readonly int[] SpaceAndVertexLook = { 67, 8, 6, 62, 370, 48, 60, 420, 430, 440 };

        /// <summary>Whether a VERTEX takes a group of its POLYLINE's look: every one of <see cref="VertexLook"/>, but the colour for a face record.</summary>
        private static bool TakesLook(int code, bool face) =>
            Array.IndexOf(VertexLook, code) >= 0 && !(face && (code == 62 || code == 420 || code == 430));

        /// <summary>Whether a VERTEX is the record of a face of a polyface mesh: flag 128 of its group 70 without 64.</summary>
        private static bool IsFace(int flags) => (flags & 128) != 0 && (flags & 64) == 0;

        /// <summary>Whether a record is a VERTEX that is the record of a face of a polyface mesh.</summary>
        private bool IsFaceRecord(Rec record)
        {
            if (record.Type != "VERTEX")
            {
                return false;
            }

            List<Pair> pairs = PairsOf(record);
            int data = DataAt(record, pairs);

            for (int i = 1; i < data; i++)
            {
                if (pairs[i].Code == 70)
                {
                    return int.TryParse(
                            Text(record, pairs[i]).Trim(),
                            NumberStyles.Integer,
                            CultureInfo.InvariantCulture,
                            out int flags
                        ) && IsFace(flags);
                }
            }

            return false;
        }

        /// <summary>Whether the groups of a record that follows an entity make it the record of a face of a polyface mesh.</summary>
        private static bool IsFaceRecord(string type, IEnumerable<DxfTypedValue> groups)
        {
            if (type != "VERTEX")
            {
                return false;
            }

            foreach (DxfTypedValue group in groups)
            {
                if (group.TypeCode == 70)
                {
                    return int.TryParse(
                            group.Value.Trim(),
                            NumberStyles.Integer,
                            CultureInfo.InvariantCulture,
                            out int flags
                        ) && IsFace(flags);
                }
            }

            return false;
        }

        /// <summary>
        /// Whether a group of a type is of its geometry, which a new shape writes anew: the points, the extrusion, the radii,
        /// angles, flags, counts and widths the type is drawn from, and a text's words, height and alignment.
        /// </summary>
        private static bool IsShapeGroup(string type, int code)
        {
            bool point = code == 10 || code == 20 || code == 30;
            bool second = code == 11 || code == 21 || code == 31;
            bool extrusion = code == 210 || code == 220 || code == 230;
            bool corners = (code >= 10 && code <= 13) || (code >= 20 && code <= 23) || (code >= 30 && code <= 33);

            switch (type)
            {
                case "POINT":
                    return point || extrusion || code == 50;
                case "LINE":
                    return point || second || extrusion;
                case "RAY":
                case "XLINE":
                    return point || second;
                case "CIRCLE":
                    return point || extrusion || code == 40;
                case "ARC":
                    return point || extrusion || code == 40 || code == 50 || code == 51;
                case "ELLIPSE":
                    return point || second || extrusion || code == 40 || code == 41 || code == 42;
                case "LWPOLYLINE":
                    return code == 90
                        || code == 70
                        || code == 38
                        || code == 10
                        || code == 20
                        || (code >= 40 && code <= 43)
                        || code == 91
                        || extrusion;
                case "SPLINE":
                    return corners || extrusion || (code >= 40 && code <= 44) || (code >= 70 && code <= 74);
                case "3DFACE":
                    return corners || code == 70;
                case "SOLID":
                case "TRACE":
                    return corners || extrusion;
                case "TEXT":
                    return point || extrusion || code == 1 || code == 40 || code == 41 || code == 50;
                case "MTEXT":
                    return point
                        || second
                        || extrusion
                        || code == 1
                        || code == 3
                        || (code >= 40 && code <= 43)
                        || code == 46
                        || code == 50;
                case "POLYLINE":
                    return point
                        || extrusion
                        || code == 66
                        || code == 70
                        || code == 40
                        || code == 41
                        || (code >= 71 && code <= 75);
                default:
                    return false;
            }
        }

        /// <summary>Whether a group is of the part all entities have, which an entity keeps when its type changes.</summary>
        // The groups of AcDbText in the order AutoCAD writes them, its second marker before the vertical justification.
        private static readonly IReadOnlyList<int> TextOrder = Array.AsReadOnly(
            new[] { 100, 39, 10, 20, 30, 40, 1, 50, 41, 51, 7, 71, 72, 11, 21, 31, 210, 220, 230, 100, 73 }
        );

        /// <summary>Whether a record has the marker AcDbEntity, outside the groups of the applications and before its extended data.</summary>
        private bool HasEntityMarker(Rec record, List<Pair> pairs, int data)
        {
            bool braced = false;

            for (int i = 1; i < data; i++)
            {
                if (pairs[i].Code == 102)
                {
                    braced = Text(record, pairs[i]).Trim().StartsWith("{", StringComparison.Ordinal);
                }
                else if (!braced && pairs[i].Code == 100 && Text(record, pairs[i]).Trim() == "AcDbEntity")
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Where among the groups kept before the type's own the marker AcDbEntity goes: after the handle, the groups of the applications and the owner.</summary>
        private int EntityMarkerAt(Rec record, List<Pair> pairs, List<int> kept)
        {
            int at = 0;
            bool braced = false;

            for (int n = 0; n < kept.Count; n++)
            {
                Pair pair = pairs[kept[n]];

                if (pair.Code == 102)
                {
                    braced = Text(record, pair).Trim().StartsWith("{", StringComparison.Ordinal);
                    at = n + 1;
                }
                else if (braced || pair.Code == 5 || pair.Code == 105 || pair.Code == 330 || pair.Code == 360)
                {
                    at = n + 1;
                }
            }

            return at;
        }

        /// <summary>Whether a TEXT stands at its alignment point: justified other than on the left of its baseline, aligned or fitted.</summary>
        private bool IsJustified(Rec record, List<Pair> pairs)
        {
            int horizontal = FirstWhole(record, pairs, 72);
            int vertical = FirstWhole(record, pairs, 73);
            return (horizontal != 0 || vertical != 0) && horizontal != 3 && horizontal != 5;
        }

        internal static bool IsCommon(int code) =>
            code == 5
            || code == 330
            || code == 360
            || code == 67
            || code == 410
            || code == 8
            || code == 6
            || code == 62
            || code == 370
            || code == 48
            || code == 60
            || code == 92
            || code == 310
            || code == 420
            || code == 430
            || code == 440
            || code == 390
            || code == 284
            || code == 347
            || code == 348;

        private static bool SameNumber(string written, string value) =>
            Numbers.TryRead(written, out double a)
            && Numbers.TryRead(value, out double b)
            && BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b);

        private int FirstWhole(Rec record, List<Pair> pairs, int code)
        {
            for (int i = 1; i < pairs.Count; i++)
            {
                if (pairs[i].Code == code)
                {
                    return int.TryParse(
                        Text(record, pairs[i]).Trim(),
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out int value
                    )
                        ? value
                        : 0;
                }
            }

            return 0;
        }

        /// <summary>Grows the extents the header is to hold by those of a shape written, of model space or of paper space.</summary>
        private void Grow(double[] extents, bool paper)
        {
            if (extents == null || _detached)
            {
                return;
            }

            double[] grown = paper ? _paperGrown : _modelGrown;

            if (grown == null)
            {
                grown = (double[])extents.Clone();
            }
            else
            {
                for (int i = 0; i < 3; i++)
                {
                    grown[i] = Math.Min(grown[i], extents[i]);
                    grown[i + 3] = Math.Max(grown[i + 3], extents[i + 3]);
                }
            }

            if (paper)
            {
                _paperGrown = grown;
            }
            else
            {
                _modelGrown = grown;
            }

            _headerStale = true;
        }

        #endregion

        #region Adding and removing

        /// <summary>A shape written as a new entity of model space, at the end of the ENTITIES section, with the look given.</summary>
        internal DxfItem Add(
            DxfSpace space,
            object shape,
            string layer,
            int? colour,
            int? trueColour,
            string linetype,
            int? lineweight,
            double thickness,
            int hidden
        )
        {
            if (shape == null)
            {
                throw new ArgumentNullException(nameof(shape));
            }

            string onLayer = string.IsNullOrWhiteSpace(layer) ? "0" : layer;
            CheckName(onLayer, nameof(layer));
            Writing style = Style;

            if (lineweight.HasValue && !style.Lineweights)
            {
                throw new ArgumentException(
                    "A DXF " + VersionSaid() + " has no lineweights, which came with R2000 (AC1015).",
                    nameof(lineweight)
                );
            }

            if (trueColour.HasValue && !TakesTrueColours)
            {
                throw new ArgumentException(
                    "A DXF " + VersionSaid() + " has no true colours, which came with R2004 (AC1018).",
                    nameof(trueColour)
                );
            }

            if (linetype != null && !HasLinetype(linetype))
            {
                throw new ArgumentException(
                    "The linetype "
                        + linetype
                        + " is not in the file's linetype table: give one of it, BYLAYER or BYBLOCK.",
                    nameof(linetype)
                );
            }

            List<KeyValuePair<string, List<DxfTypedValue>>> written = Written(
                shape,
                hidden,
                thickness,
                nameof(shape),
                out double[] extents
            );
            EnsureLayer(onLayer);

            string type = written[0].Key;
            string handle = UsesHandles() ? NewHandle() : null;
            string owner = style.Markers ? ModelOwner() : null;
            var b = new Builder(this);
            b.Group(0, type);

            if (handle != null)
            {
                b.Group(5, handle);
            }

            if (owner != null)
            {
                b.Group(330, owner);
            }

            if (style.Markers)
            {
                b.Group(100, "AcDbEntity");
            }

            b.Group(8, onLayer);

            if (linetype != null)
            {
                b.Group(6, linetype);
            }

            if (colour.HasValue)
            {
                b.Group(62, colour.Value.ToString(CultureInfo.InvariantCulture));
            }

            if (lineweight.HasValue)
            {
                b.Group(370, lineweight.Value.ToString(CultureInfo.InvariantCulture));
            }

            if (trueColour.HasValue)
            {
                b.Group(420, trueColour.Value.ToString(CultureInfo.InvariantCulture));
            }

            foreach (DxfTypedValue group in written[0].Value)
            {
                b.Group(group.TypeCode, group.Value);
            }

            Rec made = b.Done(type);
            var records = new List<Rec> { made };
            List<Pair> madePairs = PairsOf(made);
            int madeData = DataAt(made, madePairs);

            for (int r = 1; r < written.Count; r++)
            {
                KeyValuePair<string, List<DxfTypedValue>> follower = written[r];
                records.Add(
                    Follower(follower, handle, f =>
                        KeepSpaceAndLayer(
                            f,
                            made,
                            madePairs,
                            madeData,
                            follower.Key,
                            IsFaceRecord(follower.Key, follower.Value)
                        )
                    )
                );
            }

            var piece = new Piece(records);

            // A file that holds entities not yet in a file keeps none of them: each holds its own records.
            if (_detached)
            {
                Edited();
                return new DxfItem(this, piece, type);
            }

            var item = new DxfItem(this, piece, type) { Home = PutBefore(EntitiesEnd(), piece) };
            space.Append(item);
            Grow(extents, false);
            EntityEdited(item);
            return item;
        }

        /// <summary>An entity removed with its records, their handles kept from being given again and what points at them seen to on saving.</summary>
        internal bool Remove(DxfSpace space, DxfItem item)
        {
            if (item.Space != space || item.IsRemoved)
            {
                return false;
            }

            int edits = _editCount;

            // What names the entity among its reactors is seen to on saving, as the lists that hold it are.
            (_toLetGo ?? (_toLetGo = new List<DxfItem>())).Add(item);
            List<Rec> records = RecordsOf(item);

            foreach (Rec record in records)
            {
                Retire(record);
            }

            Rooted(records);

            if (item.First < 0)
            {
                if (!item.Piece.Gone)
                {
                    if (_usage != null)
                    {
                        UsageGone(item.Piece.Records);
                    }

                    TakeOut(item.Home, item.Piece);
                }
            }
            else
            {
                for (int i = item.First; i < item.First + item.Count; i++)
                {
                    Put(i, new List<Piece>());
                }
            }

            // The entity is read still as it was, from records the file no longer holds.
            item.Piece = new Piece(records);
            item.IsRemoved = true;
            space.Removed();
            EntityEdited(item);

            // All that was counted here is the removal's: the records emptied and the placing to be read again.
            _eraseCount += _editCount - edits;
            return true;
        }

        // How many pieces of a list are gone and not yet swept out of it.
        private Dictionary<List<Piece>, int> _gone;

        /// <summary>
        /// Takes a piece out of the list it stands in without looking for it: it is emptied where it stands, and the list is
        /// swept once half of it or more is gone. Erasing the last 10 000 of 100 000 entities added one by one, each sought in
        /// the list and closed up behind, took 2.7 s.
        /// </summary>
        private void TakeOut(List<Piece> home, Piece piece)
        {
            piece.Records = new List<Rec>();
            piece.Gone = true;

            if (_gone == null)
            {
                _gone = new Dictionary<List<Piece>, int>();
            }

            _gone.TryGetValue(home, out int gone);

            if (++gone * 2 >= home.Count)
            {
                home.RemoveAll(one => one.Gone);
                _gone.Remove(home);
            }
            else
            {
                _gone[home] = gone;
            }
        }

        /// <summary>The handle of a record put out: never given again, and what points at it seen to on saving.</summary>
        private void Retire(Rec record)
        {
            if (HandleOf(record, out ulong handle))
            {
                if (_removed == null)
                {
                    _removed = new HashSet<ulong>();
                }

                _removed.Add(handle);
            }
        }

        #endregion

        #region Handles and tables

        /// <summary>
        /// The handles of the records of the kinds given that were written in this session, added or changed, in the order of the
        /// file; none where nothing was written. A record of the file as read, whose bytes are the file's own, is not one of them.
        /// </summary>
        /// <param name="first">The first kind, such as ACAD_TABLE.</param>
        /// <param name="second">The second kind, such as TABLESTYLE.</param>
        internal List<string> WrittenHandles(string first, string second)
        {
            EndBulkPlace();
            var handles = CarriedHandles == null ? new List<string>() : new List<string>(CarriedHandles);

            if (_slots == null)
            {
                return handles;
            }

            var carried = new HashSet<string>(handles, StringComparer.OrdinalIgnoreCase);

            foreach (List<Piece> slot in _slots)
            {
                if (slot == null)
                {
                    continue;
                }

                foreach (Piece piece in slot)
                {
                    foreach (Rec record in piece.Records)
                    {
                        if (
                            !ReferenceEquals(record.Bytes, _bytes)
                            && (record.Type == first || record.Type == second)
                            && HandleOf(record, out ulong handle)
                        )
                        {
                            string said = handle.ToString("X", CultureInfo.InvariantCulture);

                            if (!carried.Contains(said))
                            {
                                handles.Add(said);
                            }
                        }
                    }
                }
            }

            return handles;
        }

        /// <summary>
        /// A file opened from the bytes this one is saved as, as <see cref="DxfFile.Parse(string)"/> opens its text, without the
        /// text: the same records, with no string of the whole file made and no UTF-8 made of it again. Null where the file's
        /// text is not its bytes as UTF-8 (a mark at its start, a code page, bytes read as the replacement character), for which
        /// the text is the way.
        /// </summary>
        internal DxfFile CopyFromBytes()
        {
            if (
                _decoding.Start != 0
                || Warnings.Count != 0
                || (_decoding.CodePage != null && _decoding.CodePage != "UTF-8")
            )
            {
                return null;
            }

            FlushToWrite();

            using (var saved = new MemoryStream(_length))
            {
                if (_slots == null)
                {
                    saved.Write(_bytes, 0, _length);
                }
                else
                {
                    WriteEdited(saved);
                }

                return OpenText(saved.GetBuffer(), (int)saved.Length);
            }
        }

        /// <summary>
        /// The ACAD_TABLEs of the handles given among the entities of the ENTITIES section of a file as it was read, found in
        /// its records alone, in one pass: the drawing's entities are not made and no other entity's handle read, which for a
        /// drawing of 100 000 entities is the most of what finding one table by its handle costs. Each is given a space of its
        /// kind, model or paper, of its own, so that it is changed as any entity is. A handle with no table of the section
        /// is not in the result, nor is any where the drawing's entities are made already, or a record has been written in
        /// (the entities by handle are the way then); the key is the handle as it was given.
        /// </summary>
        internal Dictionary<string, DxfItem> TableEntitiesByHandle(List<string> handles)
        {
            var found = new Dictionary<string, DxfItem>(StringComparer.OrdinalIgnoreCase);

            if (_drawing.IsValueCreated || _drawingAhead != null || _slots != null)
            {
                return found;
            }

            var wanted = new Dictionary<ulong, string>();

            foreach (string handle in handles)
            {
                if (TryHex(handle.Trim(), out ulong key) && key != 0 && !wanted.ContainsKey(key))
                {
                    wanted.Add(key, handle);
                }
            }

            var model = new List<DxfItem>();
            var paper = new List<DxfItem>();

            foreach (Section section in _sections)
            {
                if (section.Name != "ENTITIES")
                {
                    continue;
                }

                for (int i = section.First + 1; i < section.Last; i++)
                {
                    if (
                        _types[i] == "ACAD_TABLE"
                        && HandleOf(Original(i), out ulong own)
                        && wanted.TryGetValue(own, out string handle)
                        && !found.ContainsKey(handle)
                    )
                    {
                        var item = new DxfItem(this, i, 1, "ACAD_TABLE", null);
                        item.IsPaper = InPaperSpace(Original(i));
                        (item.IsPaper ? paper : model).Add(item);
                        found.Add(handle, item);
                    }
                }
            }

            _ = new DxfSpace(this, model);
            _ = new DxfSpace(this, paper, DxfSpaceKind.Paper);
            return found;
        }

        /// <summary>
        /// The handle of a record: its first group 5, or 105 for a DIMSTYLE, whose 5 is the name of its arrow block in a file of
        /// R12, read as hexadecimal; false where it has none.
        /// </summary>
        private static bool HandleOf(Rec record, out ulong handle)
        {
            handle = 0;
            int at = record.Start;
            bool opening = true;
            int wanted = record.Type == "DIMSTYLE" ? 105 : 5;

            while (at < record.End)
            {
                int codeEnd = LineEnd(record.Bytes, at, record.End, out int valueStart);
                TryCode(record.Bytes, at, codeEnd, out int code);
                int valueEnd = LineEnd(record.Bytes, valueStart, record.End, out at);

                if (!opening && (code == wanted || (wanted == 5 && code == 105)))
                {
                    return TryHex(record.Bytes, valueStart, valueEnd, out handle);
                }

                opening = false;
            }

            return false;
        }

        private static bool TryHex(byte[] bytes, int start, int end, out ulong value)
        {
            value = 0;

            while (start < end && (bytes[start] == ' ' || bytes[start] == '\t'))
            {
                start++;
            }

            while (end > start && (bytes[end - 1] == ' ' || bytes[end - 1] == '\t'))
            {
                end--;
            }

            if (start == end || end - start > 16)
            {
                return false;
            }

            for (int i = start; i < end; i++)
            {
                int c = bytes[i];
                int digit =
                    c >= '0' && c <= '9' ? c - '0'
                    : c >= 'A' && c <= 'F' ? c - 'A' + 10
                    : c >= 'a' && c <= 'f' ? c - 'a' + 10
                    : -1;

                if (digit < 0)
                {
                    return false;
                }

                value = (value << 4) | (uint)digit;
            }

            return true;
        }

        private static bool TryHex(string text, out ulong value)
        {
            byte[] bytes = Encoding.ASCII.GetBytes(text);
            return TryHex(bytes, 0, bytes.Length, out value);
        }

        /// <summary>
        /// Gives an entity whose record has no handle a new one, after the record's name, as AutoCAD 2021 gives one on opening
        /// such a file: what lists entities by handle, as a draw order table does, can list it then.
        /// </summary>
        internal void GiveHandle(DxfItem item)
        {
            Editable(item);
            List<Rec> records = item.Parent == null && item.Piece != null ? item.Piece.Records : RecordsOf(item);
            Rec record = records[0];
            List<Pair> pairs = PairsOf(record);
            var b = new Builder(this);
            b.Raw(record, pairs[0]);
            b.Group(record.Type == "DIMSTYLE" ? 105 : 5, NewHandle());

            // An empty group 5 goes, so that the record gives one handle.
            for (int i = 1; i < pairs.Count; i++)
            {
                if (pairs[i].Code != 5 || Text(record, pairs[i]).Trim().Length > 0)
                {
                    b.Raw(record, pairs[i]);
                }
            }

            records[0] = b.Done(record.Type);
            Rewritten(item, records, false);
        }

        /// <summary>
        /// A new handle, in hexadecimal: the next above every handle of the file as it was read and above <c>$HANDSEED</c>
        /// less one, and above every one given before; <c>$HANDSEED</c> set above it on saving.
        /// </summary>
        private string NewHandle()
        {
            KnowHandles();

            if (_nextHandle == 0 || _nextHandle == ulong.MaxValue)
            {
                throw new InvalidOperationException(
                    "The file has reached the greatest handle a DXF holds (FFFFFFFFFFFFFFFF) and has no handle left to give."
                );
            }

            _headerStale = true;
            return (_nextHandle++).ToString("X", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Whether what is written gets handles, as the file's own records have them: from R13 on where any record of the file
        /// has one or the header has a <c>$HANDSEED</c>, and in a file of R12 where <c>$HANDLING</c> is 1, or is not given and a
        /// record has a handle. A file written with
        /// none, whose reader gives each entity a handle of its own, is given none, which would stand in the way of those.
        /// </summary>
        private bool UsesHandles()
        {
            if (_detached)
            {
                return false;
            }

            KnowHandles();
            if (Style.Markers)
            {
                return _mostHandle > 0 || _seed > 0;
            }

            // A file of R12 that does not say $HANDLING has handles where its records carry them. AutoCAD 2021 reads them by
            // $HANDSEED alone, which a save of a changed drawing therefore writes (RepairR12). Where no record is there to carry
            // one, the seed alone says so: AutoCAD discards the drawing for an entity added to it without a handle.
            return HeaderWhole("$HANDLING") is int handling ? handling == 1 : _mostHandle > 0 || _seedOfAnEmpty;
        }

        /// <summary>Whether a record added to the file is given a handle, as <see cref="UsesHandles"/> says.</summary>
        internal bool WritesHandles => UsesHandles();

        /// <summary>The greatest handle of the file as it was read, the header's left out, and its <c>$HANDSEED</c>: read once.</summary>
        private void KnowHandles() => KnowHandles(CancellationToken.None);

        /// <summary>
        /// Settles the greatest handle of the file as <see cref="KnowHandles()"/> does, for the presenter, which asks it of a
        /// drawing it opens on a worker thread that Esc stops. The handles themselves were found as the walk over the records
        /// went by (a pass of its own took 0.25 s at 1 000 000 entities), so that only the token is looked at.
        /// </summary>
        /// <exception cref="OperationCanceledException">Thrown when the token is stopped.</exception>
        internal void KnowHandles(CancellationToken stop)
        {
            if (_handlesKnown)
            {
                return;
            }

            // The greatest handle of a record and the greatest a group points to, which the walk over the records found as it
            // went by their groups; a handle something points at is taken too, though no record has it, so that nothing comes
            // to point at a new entity by chance.
            stop.ThrowIfCancellationRequested();
            ulong mostPointed = _walkedPointed;
            _mostHandle = _walkedHandle;
            _seed =
                _header.TryGetValue("$HANDSEED", out IReadOnlyList<DxfTypedValue> seed)
                && seed.Count > 0
                && TryHex(seed[0].Value, out ulong read)
                    ? read
                    : 0;
            // A seed with no room after it, FFFFFFFFFFFFFFFF say, tells nothing of the handles there are.
            ulong given = _seed > 0 && _seed <= LastSeed ? _seed - 1 : 0;
            ulong highest = Math.Max(Math.Max(given, _mostHandle), mostPointed);
            _nextHandle = highest == ulong.MaxValue ? 0 : highest + 1;
            _seedOfAnEmpty =
                !Style.Markers
                && _seed > 0
                && !Array.Exists(_sections, section =>
                    (section.Name == "BLOCKS" || section.Name == "ENTITIES")
                    && Inside(section).Exists(record => record.Type != "BLOCK" && record.Type != "ENDBLK")
                );
            _handlesKnown = true;
        }

        /// <summary>The handle of the BLOCK_RECORD of <c>*Model_Space</c>, the owner of the entities of model space; null where there is none.</summary>
        private string ModelOwner()
        {
            if (!_ownerKnown && !_detached)
            {
                _ownerKnown = true;

                foreach (Rec record in TableRecords("BLOCK_RECORD"))
                {
                    DxfReader.Record read = Record(record);

                    if (
                        string.Equals(
                            DxfReader.NameOf(read.Text(2) ?? string.Empty),
                            "*Model_Space",
                            StringComparison.OrdinalIgnoreCase
                        )
                    )
                    {
                        _modelOwner = read.Text(5)?.Trim();
                        break;
                    }
                }
            }

            return _modelOwner;
        }

        /// <summary>The records of a type in the TABLES sections, as they stand.</summary>
        private List<Rec> TableRecords(string type)
        {
            var records = new List<Rec>();

            foreach (Section section in _sections)
            {
                if (section.Name == "TABLES")
                {
                    foreach (Rec record in Inside(section))
                    {
                        if (record.Type == type)
                        {
                            records.Add(record);
                        }
                    }
                }
            }

            return records;
        }

        // While DxfDatabase.Insert or WblockCloneObjects lasts (how many calls hold them), the records of each type of the TABLES
        // sections by name, read once rather than for each entity copied: a record added after every one of its type, as at the
        // end of its table, is taken in, and a type is taken out by any other write into TABLES that adds, rewrites or takes out
        // a record of it, to be read again when next asked for. Null at any other time.
        private Dictionary<string, TableNames> _tableNames;
        private int _tableNamesHeld;

        // The records of the table of applications by name, kept from the first one asked for, each write into the table taken
        // as for the names above: each block copied asks for its applications, and reading them passed over every BLOCK_RECORD,
        // so that a property set on 8 000 INSERTs, each copying its block, read 32 000 000 records. Null until asked for.
        private TableNames _applications;

        /// <summary>How many times the table of applications was read by name, for the tests of the cost of copying blocks.</summary>
        internal int ApplicationReadings { get; private set; }

        private bool KeepsTableNames => _tableNames != null || _applications != null;

        // While a call holds the records of the tables by name, the records of the TABLES and OBJECTS sections by handle, as
        // Objects reads them, read once rather than for each pointer copied: null again after any write into those sections.
        private Dictionary<ulong, KeyValuePair<Rec, bool>> _objects;

        // While a call holds the records of the tables by name, the number after each first name AutoCAD gives a block itself
        // (*D, *U ...) up to which every name is taken: names are only taken while the call lasts, so that the next free one
        // is sought from there. Cleared where a block is renamed or erased.
        private Dictionary<string, int> _anonymousFrom;

        // How many times a name was freed: a block of the file erased or renamed, or the names the INSERTs give forgotten. The
        // table of blocks keeps the number its next *D is sought from only while this count is the one it kept it at.
        private int _blocksFreed;

        /// <summary>How many times a block name was given back or an INSERT's name forgotten, for the block table's memory of the next name AutoCAD gives a block.</summary>
        internal int BlocksFreed => _blocksFreed;

        // While a call holds the records of the tables by name, what is read of each drawing copied from, kept here rather than
        // in that drawing, which is only read.
        private Dictionary<DxfFile, CopiedDrawing> _copiedFrom;

        /// <summary>The records of a type of the TABLES sections by name: the first of each, in their order, letters of either case the same.</summary>
        private sealed class TableNames
        {
            /// <summary>By the name as written, its escapes read.</summary>
            internal Dictionary<string, Rec> Named { get; } =
                new Dictionary<string, Rec>(StringComparer.OrdinalIgnoreCase);

            /// <summary>By that name with the spaces around it taken off.</summary>
            internal Dictionary<string, Rec> Trimmed { get; } =
                new Dictionary<string, Rec>(StringComparer.OrdinalIgnoreCase);

            /// <summary>The last record of the file, as read, in whose place a record of the type stands; -1 where none does.</summary>
            internal int Last { get; set; } = -1;

            /// <summary>Takes a record of the type, after every one taken before it, among the records by name.</summary>
            internal void Take(Rec record, string own, int at)
            {
                string plain = own.Trim();

                if (!Named.ContainsKey(own))
                {
                    Named.Add(own, record);
                }

                if (!Trimmed.ContainsKey(plain))
                {
                    Trimmed.Add(plain, record);
                }

                Last = Math.Max(Last, at);
            }
        }

        /// <summary>
        /// Keeps the records of the tables by name, the objects by handle, where the names AutoCAD gives blocks itself are free
        /// from and the copies of the blocks AutoCAD names itself made so far (<see cref="_anonymousCopies"/>), until
        /// <see cref="ReleaseTableNames"/>, as <c>DxfDatabase.Insert</c> and <c>WblockCloneObjects</c> keep them
        /// for the length of one call: so that the layer of each of 10 000 entities copied is found without reading every record
        /// of the tables, 10 000 BLOCK_RECORDs among them, each time, nor the objects read again for each pointer.
        /// </summary>
        internal void HoldTableNames()
        {
            if (_tableNamesHeld++ == 0)
            {
                _tableNames = new Dictionary<string, TableNames>(StringComparer.Ordinal);
                _anonymousFrom = new Dictionary<string, int>(StringComparer.Ordinal);
                _copiedFrom = new Dictionary<DxfFile, CopiedDrawing>();
                _anonymousCopies = new Dictionary<DxfFileBlock, string>();
            }
        }

        /// <summary>Lets go of what <see cref="HoldTableNames"/> keeps, once every call that holds it has ended.</summary>
        internal void ReleaseTableNames()
        {
            if (--_tableNamesHeld == 0)
            {
                _tableNames = null;
                _objects = null;
                _anonymousFrom = null;
                _copiedFrom = null;
                _anonymousCopies = null;
                SayDangling();
            }
        }

        /// <summary>
        /// The first record of a type of the TABLES sections, in their order, whose name (2), its escapes read, is the one given,
        /// letters of either case the same, and the spaces around it taken off too where asked; null where none is. Read from
        /// the records by name while a call holds them, else from the records as they stand.
        /// </summary>
        private Rec? TableRecord(string type, string name, bool trimmed)
        {
            TableNames names = null;

            if (type == "APPID")
            {
                if (_applications == null)
                {
                    _applications = ReadTableNames(type);
                    ApplicationReadings++;
                }

                names = _applications;
            }
            else if (_tableNames == null)
            {
                foreach (Rec record in TableRecords(type))
                {
                    string own = DxfReader.NameOf(Record(record).Text(2) ?? string.Empty);

                    if (string.Equals(trimmed ? own.Trim() : own, name, StringComparison.OrdinalIgnoreCase))
                    {
                        return record;
                    }
                }

                return null;
            }

            if (names == null && !_tableNames.TryGetValue(type, out names))
            {
                names = ReadTableNames(type);
                _tableNames.Add(type, names);
            }

            return name != null && (trimmed ? names.Trimmed : names.Named).TryGetValue(name, out Rec found)
                ? found
                : (Rec?)null;
        }

        /// <summary>The records of a type of the TABLES sections by name, as <see cref="TableRecords"/> gives them: read, nothing of the file written.</summary>
        private TableNames ReadTableNames(string type)
        {
            var names = new TableNames();

            // The records in the place of each record of the file as read.
            foreach (Section section in _sections)
            {
                if (section.Name != "TABLES")
                {
                    continue;
                }

                for (int i = section.First + 1; i <= section.Last; i++)
                {
                    List<Piece> slot = _slots?[i];

                    if (slot == null)
                    {
                        if (i < section.Last && _types[i] == type)
                        {
                            Rec record = Original(i);
                            names.Take(record, DxfReader.NameOf(Record(record).Text(2) ?? string.Empty), i);
                        }

                        continue;
                    }

                    for (int p = 0; p < (i < section.Last ? slot.Count : slot.Count - 1); p++)
                    {
                        foreach (Rec record in slot[p].Records)
                        {
                            if (record.Type == type)
                            {
                                names.Take(record, DxfReader.NameOf(Record(record).Text(2) ?? string.Empty), i);
                            }
                        }
                    }
                }
            }

            return names;
        }

        /// <summary>Whether a record of the file, as read, is of a TABLES section: its SECTION, its ENDSEC or one between.</summary>
        private bool InTables(int record)
        {
            foreach (Section section in _sections)
            {
                if (section.Name == "TABLES" && record >= section.First && record <= section.Last)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Whether a record of the file, as read, is of a TABLES or an OBJECTS section, whose records <see cref="Objects"/> reads.</summary>
        private bool InObjectsOrTables(int record)
        {
            foreach (Section section in _sections)
            {
                if (
                    (section.Name == "TABLES" || section.Name == "OBJECTS")
                    && record >= section.First
                    && record <= section.Last
                )
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Takes records put into a TABLES section, before a record of the file, into the records by name: each that comes after
        /// every record of its type, as one added at the end of its table does, kept with them; its type read again otherwise.
        /// </summary>
        private void TablesAdded(int record, List<Piece> slot, Piece piece)
        {
            foreach (Rec added in piece.Records)
            {
                TableNames names = null;
                bool application = added.Type == "APPID";

                if (application)
                {
                    names = _applications;
                }
                else if (added.Type != null)
                {
                    _tableNames?.TryGetValue(added.Type, out names);
                }

                if (names == null)
                {
                    continue;
                }

                // In the place of a later record of the file than any of its type, or of the same one, before the last piece
                // there, which holds none of its type.
                if (
                    record > names.Last
                    || (record == names.Last && !slot[slot.Count - 1].Records.Exists(r => r.Type == added.Type))
                )
                {
                    names.Take(added, DxfReader.NameOf(Record(added).Text(2) ?? string.Empty), record);
                }
                else if (application)
                {
                    _applications = null;
                }
                else
                {
                    _tableNames.Remove(added.Type);
                }
            }
        }

        /// <summary>Takes the types of records written into the TABLES sections, or out of them, out of the records by name, to be read again.</summary>
        private void TablesWritten(List<Rec> records)
        {
            foreach (Rec record in records)
            {
                TableWritten(record, null);
            }
        }

        /// <summary>Takes the type of a record of the TABLES sections rewritten or taken out, and of what it became, out of the records by name.</summary>
        private void TableWritten(Rec record, Rec? now)
        {
            if (record.Type == "APPID" || now?.Type == "APPID")
            {
                _applications = null;
            }

            if (record.Type != null)
            {
                _tableNames?.Remove(record.Type);
            }

            if (now?.Type != null)
            {
                _tableNames?.Remove(now.Value.Type);
            }
        }

        // The names the INSERTs of the file give, letters of either case the same, and the dimensions and tables that draw by a
        // block of their own (NamesABlock): read in one walk of the file once a walk for a round has gone down many blocks, or the
        // first time a name is asked of InsertNames (an anonymous block named, or a block made static under a name), and those of
        // every such record written since added, so that it holds every name one of them gives, and the name of one rewritten or
        // taken out too. Null until then, and again once the code page changes.
        private HashSet<string> _insertNames;

        // Of those names, the ones an INSERT gives (a dimension or a table gives a name too, but the reader places no block for
        // it): kept and reset with them, so that the placing is left as it is by a block no INSERT names.
        private HashSet<string> _insertedNames;

        // The one INSERT that places each block, by its handle, null where more than one may: read in one walk of the file the
        // first time PlacedOnlyBy asks, and kept with the names from then on. An INSERT erased stays in it, which only makes
        // PlacedOnlyBy walk the blocks.
        private Dictionary<string, string> _soleInserts;

        // The blocks written to, or added, while no INSERT named them, with the caches of the placing left as they were: the
        // placing holds none of what they hold now, which the first INSERT that names one must not find. Null where none is.
        private HashSet<string> _unplacedBlocks;

        /// <summary>
        /// Leaves the caches of the placing as they are for a write into a block no INSERT of the file names, where the names
        /// the INSERTs give are kept: the placing places the blocks INSERTs name, so that a block they do not name is read by
        /// none of it, a dimension's picture and a block just added among them. It is written down, so that the INSERT that
        /// names it later makes them be read again (<see cref="InsertNamed"/>).
        /// </summary>
        /// <returns>Whether the caches are left; false where an INSERT names the block or the names are not kept.</returns>
        private bool KeepPlacing(string block)
        {
            if (block == null || _insertedNames == null || _insertedNames.Contains(block))
            {
                return false;
            }

            (_unplacedBlocks ?? (_unplacedBlocks = new HashSet<string>(StringComparer.OrdinalIgnoreCase))).Add(block);
            _editCount++;
            return true;
        }

        /// <summary>
        /// Reads the placing again where a block is placed that was written to while no INSERT of the file named it, as
        /// <see cref="KeepPlacing"/> left it: an INSERT that names it now is one that is not a record of the file (a copy
        /// in no file, given the block by name), or one the names the INSERTs give missed. The blocks the placing kept are
        /// those it read before the write.
        /// </summary>
        private void PlacingCurrent(string block)
        {
            // The field is read once: a placing on another thread may clear it (Edited sets it to null) in between.
            HashSet<string> unplaced = _unplacedBlocks;
            if (block != null && unplaced != null && unplaced.Contains(block))
            {
                Edited();
            }
        }

        /// <summary>An INSERT came to name a block: where the block was written to without one naming it, the caches of the placing are read again.</summary>
        private void InsertNamed(string name)
        {
            if (_insertedNames.Add(name) && _unplacedBlocks != null && _unplacedBlocks.Contains(name))
            {
                Edited();
            }
        }

        /// <summary>The names the INSERTs give are not kept any more: the blocks left out of the placing are read again with it.</summary>
        private void ForgetInserted()
        {
            _insertedNames = null;
            _soleInserts = null;
            _blocksFreed++;

            if (_unplacedBlocks != null)
            {
                Edited();
            }
        }

        /// <summary>
        /// Whether no INSERT of the file, in model space, paper space or a block, names a block, letters of either case the same,
        /// as the names the INSERTs give, where they are kept, say: so that a block nothing inserts is known at once to be
        /// inserted by no block it inserts, at any depth, as a block is built from the bottom up. False where they are not kept,
        /// and where a dimension or a table names it, whose names are kept with them.
        /// </summary>
        internal bool InsertsNone(string name) => _insertNames != null && !_insertNames.Contains(name);

        /// <summary>
        /// Whether an INSERT of the file, in model space, paper space or a block, names a block now, letters of either case the
        /// same, or a dimension or a table drawn by it (<see cref="NamesABlock"/>): none where the names they give, kept from now
        /// on, say so; else the names they give now, read in one walk of the file into <paramref name="now"/> where it holds none
        /// yet, as the names kept keep the name of a record rewritten or taken out too. Several names are tested against one
        /// reading, while nothing is written between. So that a block AutoCAD names itself is not given a name a DIMENSION gives
        /// of a block the drawing has not, which that dimension would then draw by: <c>*D1</c> named so comes as <c>*D2</c>.
        /// </summary>
        internal bool InsertNames(string name, ref HashSet<string> now)
        {
            KeepInsertNames();

            if (InsertsNone(name))
            {
                return false;
            }

            if (now == null)
            {
                now = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (Rec record in Current(0, _starts.Length))
                {
                    if (!NamesABlock(record.Type))
                    {
                        continue;
                    }

                    foreach (Pair pair in PairsOf(record))
                    {
                        if (pair.Code == 2)
                        {
                            now.Add(DxfReader.NameOf(Text(record, pair)));
                        }
                    }
                }
            }

            return now.Contains(name);
        }

        /// <summary>
        /// Whether an INSERT of the file, or a dimension or a table, may name a block the file has not, as the names they give,
        /// kept from now on, say (a name of a record taken out among them): where none does, no block of the file inserts one
        /// it has not, so that a block brought into it under a name of its own cannot come back to itself through the file's
        /// blocks, as <see cref="CheckRounds"/> walks them.
        /// </summary>
        internal bool MayNameMissingBlock()
        {
            KeepInsertNames();

            foreach (string name in _insertNames)
            {
                if (
                    !Blocks.TryGetValue(name, out DxfFileBlock block)
                    || (block.Head != null && block.Head.IsRemoved)
                    || (Database != null && !Database.BlockTable.Has(name))
                )
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// The anonymous blocks, by handle, a set of a dynamic property wrote drawn otherwise than the INSERT's values give:
        /// the next set lays its change on them too (see <c>DxfDynamicBlockRepresentation.OwnState</c>). Each with the shape
        /// its dynamic block had then (<c>ShapeOf</c>): of a definition changed since, what was kept says nothing.
        /// </summary>
        internal Dictionary<string, long> BlocksLeftOtherwise { get; } =
            new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The last dependency of the chain of each object, by the object's handle, as
        /// <see cref="DxfBlockConstraints.Copy"/> left it: where the next walk of that chain starts.
        /// </summary>
        internal Dictionary<string, string> DependencyEnds { get; } =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Whether no INSERT of the drawing but one places a block, as <see cref="DxfBlockTableRecord.GetBlockReferences"/>
        /// says, without reading every block where nothing has placed the block since it was last found so: 1 000 INSERTs of a
        /// dynamic block, each with its own *U block, are set without reading 1 000 blocks 1 000 times.
        /// </summary>
        internal bool PlacedOnlyBy(DxfBlockTableRecord block, DxfBlockReference insert)
        {
            if (_soleInserts == null)
            {
                KeepInsertNames();
                _soleInserts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                foreach (Rec record in Current(0, _starts.Length))
                {
                    InsertPlaces(record);
                }
            }

            string name = block.Name;

            if (_soleInserts.TryGetValue(name, out string sole) && DxfDatabase.SameHandle(sole, insert.Handle))
            {
                return true;
            }

            foreach (DxfBlockReference other in block.GetBlockReferences(true))
            {
                if (!DxfDatabase.SameHandle(other.Handle, insert.Handle))
                {
                    return false;
                }
            }

            _soleInserts[name] = insert.Handle;
            return true;
        }

        /// <summary>Counts the INSERT a record is, where it is one, among those that place its block, as <see cref="_soleInserts"/> keeps them.</summary>
        private void InsertPlaces(Rec record)
        {
            if (record.Type != "INSERT")
            {
                return;
            }

            string name = null;
            string handle = null;

            foreach (Pair pair in PairsOf(record))
            {
                if (pair.Code == 2 && name == null)
                {
                    name = DxfReader.NameOf(Text(record, pair));
                }
                else if (pair.Code == 5 && handle == null)
                {
                    handle = Text(record, pair).Trim();
                }
            }

            if (name != null)
            {
                _soleInserts[name] =
                    !_soleInserts.TryGetValue(name, out string sole) || DxfDatabase.SameHandle(sole, handle)
                        ? handle
                        : null;
            }
        }

        // The handles of the dimensions that have named each block to be drawn by, kept with the names: more than name it now,
        // never fewer, so that whether one dimension alone does is asked of those listed and not of every record.
        private Dictionary<string, List<string>> _dimensionsNaming;

        private void DimensionNames(string name, Rec record)
        {
            string handle = Record(record).Text(5)?.Trim();

            if (handle == null)
            {
                return;
            }

            if (!_dimensionsNaming.TryGetValue(name, out List<string> handles))
            {
                _dimensionsNaming.Add(name, handles = new List<string>(1));
            }

            // Written one after another, as a dimension whose groups are set, it is listed once.
            if (handles.Count == 0 || !DxfDatabase.SameHandle(handles[handles.Count - 1], handle))
            {
                handles.Add(handle);
            }
        }

        /// <summary>Whether no dimension but the one of a handle, and no INSERT, draws by a block now.</summary>
        internal bool DrawnOnlyBy(string name, string handle)
        {
            KeepInsertNames();

            if (_insertedNames.Contains(name) || !_dimensionsNaming.TryGetValue(name, out List<string> handles))
            {
                return false;
            }

            ForgetNoLonger(handles, name, handle);
            return handles.Count == 1 && DxfDatabase.SameHandle(handles[0], handle);
        }

        /// <summary>Whether a dimension other than the one of a handle draws by a block.</summary>
        internal bool DrawnByAnotherDimension(string name, string handle)
        {
            KeepInsertNames();

            if (!_dimensionsNaming.TryGetValue(name, out List<string> handles))
            {
                return false;
            }

            ForgetNoLonger(handles, name, handle);
            return handles.Exists(other => !DxfDatabase.SameHandle(other, handle));
        }

        // Those of the dimensions that named a block, erased since or naming another now, are forgotten.
        private void ForgetNoLonger(List<string> handles, string name, string kept) =>
            handles.RemoveAll(other =>
                !DxfDatabase.SameHandle(other, kept)
                && !(
                    Database.ItemByHandle(other) is DxfItem item
                    && !item.IsRemoved
                    && string.Equals(
                        DxfReader.NameOf(ValueOf(item, 2) ?? string.Empty),
                        name,
                        StringComparison.OrdinalIgnoreCase
                    )
                )
            );

        /// <summary>Keeps the names the INSERTs of the file give from now on, read in one walk of the file where they are not kept.</summary>
        internal void KeepInsertNames()
        {
            if (_insertNames == null)
            {
                _insertNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                _insertedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                _dimensionsNaming = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                InsertsWritten(Current(0, _starts.Length));
            }
        }

        /// <summary>
        /// Whether records of a type name the block they place or are drawn by in their group 2: an INSERT, and a dimension or an
        /// ACAD_TABLE, drawn by a block AutoCAD names itself, as <c>BlockDrawnBy</c> reads them.
        /// </summary>
        internal static bool NamesABlock(string type) =>
            type == "INSERT"
            || type == "DIMENSION"
            || type == "ARC_DIMENSION"
            || type == "LARGE_RADIAL_DIMENSION"
            || type == "ACAD_TABLE";

        /// <summary>Adds the names of the INSERTs, dimensions and tables among records written into the file to the names the INSERTs give: each group 2 of each, read as an INSERT's name is read, or none.</summary>
        private void InsertsWritten(List<Rec> records)
        {
            foreach (Rec record in records)
            {
                InsertsWritten(record);
            }
        }

        /// <summary>Adds the names of a record written into the file, an INSERT, a dimension or a table, to the names the INSERTs give, as <see cref="InsertsWritten(List{Rec})"/> adds them.</summary>
        private void InsertsWritten(Rec record)
        {
            if (!NamesABlock(record.Type))
            {
                return;
            }

            if (_soleInserts != null)
            {
                InsertPlaces(record);
            }

            bool inserts = record.Type == "INSERT";
            bool named = false;

            foreach (Pair pair in PairsOf(record))
            {
                if (pair.Code == 2)
                {
                    string name = DxfReader.NameOf(Text(record, pair));
                    _insertNames.Add(name);
                    named = true;

                    if (IsDimensionType(record.Type))
                    {
                        DimensionNames(name, record);
                    }

                    if (inserts)
                    {
                        InsertNamed(name);
                    }
                }
            }

            if (!named)
            {
                _insertNames.Add(string.Empty);

                if (inserts)
                {
                    InsertNamed(string.Empty);
                }
            }
        }

        /// <summary>The names of the linetype table, as written, the spaces around them taken off.</summary>
        private List<string> Linetypes()
        {
            if (_linetypes == null)
            {
                _linetypes = TableRecords("LTYPE").ConvertAll(r => (Record(r).Text(2) ?? string.Empty).Trim());
            }

            return _linetypes;
        }

        /// <summary>Whether a linetype is in the linetype table, letters of either case the same, or is BYLAYER or BYBLOCK.</summary>
        private bool HasLinetype(string name)
        {
            // An entity not yet in a file takes any linetype, which the file it is added to checks.
            if (_detached)
            {
                return true;
            }

            string plain = DxfReader.NameOf(name);

            if (
                string.Equals(plain, "BYLAYER", StringComparison.OrdinalIgnoreCase)
                || string.Equals(plain, "BYBLOCK", StringComparison.OrdinalIgnoreCase)
            )
            {
                return true;
            }

            foreach (string linetype in Linetypes())
            {
                if (string.Equals(DxfReader.NameOf(linetype), plain, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Adds a layer to the layer table where it does not list it, letters of either case the same: a plain LAYER record,
        /// in the colour 7 with the linetype CONTINUOUS as the table spells it, the lineweight and plot style of layer 0, before
        /// the table's ENDTAB, the table's count raised by one; said in the log. Defpoints is written not plotted (290 0) from
        /// R2000 on, as AutoCAD 2021 reads no drawing whose Defpoints is plotted ("Invalid AcDbLayerTableRecord plot flag").
        /// </summary>
        private void EnsureLayer(string name)
        {
            // An entity not yet in a file is on any layer, which the file it is added to adds to its table.
            if (_detached)
            {
                return;
            }

            string plain = DxfReader.NameOf(name);

            if (LayerNames().Contains(plain))
            {
                return;
            }

            int table = -1;
            int end = -1;

            foreach (Section section in _sections)
            {
                for (int i = section.First + 1; section.Name == "TABLES" && i < section.Last && end < 0; i++)
                {
                    if (
                        table < 0
                        && _types[i] == "TABLE"
                        && string.Equals(
                            DxfReader.NameOf(Record(Original(i)).Text(2) ?? string.Empty),
                            "LAYER",
                            StringComparison.OrdinalIgnoreCase
                        )
                    )
                    {
                        table = i;
                    }
                    else if (table >= 0 && _types[i] == "ENDTAB")
                    {
                        end = i;
                    }
                }
            }

            if (end < 0)
            {
                GeometryHelperLog.Debug(
                    "DxfFile: the layer " + plain + " is not in a layer table, and the file has none to add it to."
                );
                return;
            }

            Writing style = Style;
            Rec header = Current(table, table + 1)[0];
            string tableHandle = Record(header).Text(5)?.Trim();
            string continuous = Linetypes()
                .Find(l => string.Equals(DxfReader.NameOf(l), "CONTINUOUS", StringComparison.OrdinalIgnoreCase))
                ?? "CONTINUOUS";
            var b = new Builder(this);
            b.Group(0, "LAYER");

            if (UsesHandles())
            {
                b.Group(5, NewHandle());
            }

            if (style.Markers)
            {
                if (!string.IsNullOrEmpty(tableHandle))
                {
                    b.Group(330, tableHandle);
                }

                b.Group(100, "AcDbSymbolTableRecord");
                b.Group(100, "AcDbLayerTableRecord");
            }

            b.Group(2, name);
            b.Group(70, "0");
            b.Group(62, "7");
            b.Group(6, continuous);

            if (style.Lineweights && string.Equals(plain, "Defpoints", StringComparison.OrdinalIgnoreCase))
            {
                b.Group(290, "0");
            }

            // The lineweight and the plot style of layer 0, which a layer of R2000 on has.
            if (style.Markers)
            {
                ZeroLayerLook(b, true);
            }

            var added = new Piece(new List<Rec> { b.Done("LAYER") });
            List<Piece> home = PutBefore(end, added);
            Listed("LAYER", added, home);

            List<Pair> pairs = PairsOf(header);
            int count = FirstWhole(header, pairs, 70);

            if (WithGroup(header, 70, (count + 1).ToString(CultureInfo.InvariantCulture), false, out Rec counted))
            {
                Put(table, new List<Piece> { new Piece(new List<Rec> { counted }) });
            }

            GeometryHelperLog.Info(
                "DxfFile: the layer "
                    + plain
                    + " was not in the layer table, so a LAYER record was added for it, in the colour 7 with the linetype "
                    + continuous
                    + "."
            );
        }

        #endregion

        #region Saving

        /// <summary>What a record becomes: false where it stays as it is; else the record written anew, or null where it goes.</summary>
        private delegate bool Rewrite(Rec record, out Rec? now);

        /// <summary>Goes through the records from one to the one before another as they stand, rewriting or taking out each as asked.</summary>
        private void Visit(int first, int end, Rewrite rewrite)
        {
            EndBulkPlace();
            for (int i = first; i < end; i++)
            {
                List<Piece> slot = _slots?[i];

                if (slot == null)
                {
                    if (rewrite(Original(i), out Rec? now))
                    {
                        Put(
                            i,
                            now.HasValue
                                ? new List<Piece> { new Piece(new List<Rec> { now.Value }) }
                                : new List<Piece>()
                        );
                    }

                    continue;
                }

                foreach (Piece piece in slot)
                {
                    for (int k = 0; k < piece.Records.Count; k++)
                    {
                        if (!rewrite(piece.Records[k], out Rec? now))
                        {
                            continue;
                        }

                        if (KeepsTableNames && InTables(i))
                        {
                            TableWritten(piece.Records[k], now);
                        }

                        if (piece.Records[k].Type == "CLASS")
                        {
                            ClassWritten();
                        }

                        if (_objects != null && InObjectsOrTables(i))
                        {
                            _objects = null;
                        }

                        if (_insertNames != null && now.HasValue)
                        {
                            InsertsWritten(now.Value);
                        }

                        if (_usage != null)
                        {
                            CountUsage(_usage, piece.Records[k], -1);

                            if (now.HasValue)
                            {
                                CountUsage(_usage, now.Value, 1);
                            }
                        }

                        if (now.HasValue)
                        {
                            piece.Records[k] = now.Value;
                        }
                        else
                        {
                            piece.Records.RemoveAt(k);
                            k--;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Sees to what pointed at what was removed: an object it owned, by the owner of the object (330), goes with it, and
        /// what that owned with that; a GROUP no longer lists it (340), and an anonymous one it leaves with no member goes, a
        /// named one kept empty, as AutoCAD 2021 keeps G_ERASE when its one line is erased; a list of reactors no longer holds
        /// it (330 in {ACAD_REACTORS), nor a SORTENTSTABLE (331
        /// with the 5 after it), nor a dictionary (350 or 360 with the name 3 before it); any other pointer at it is kept and
        /// said in the log.
        /// </summary>
        private void Clean()
        {
            Cleanings++;
            HashSet<ulong> gone = _removed;
            _asked = null;
            _askedAll = false;
            LetGoOfRemoved(gone);

            // The data of the bodies removed, which no record owns; in any order, each its own record taken out.
            if (HasSection("ACDSDATA") || _acdsHome != null)
            {
                foreach (ulong handle in gone)
                {
                    TakeAcisData(handle);
                }
            }

            int owned = 0;
            int unlisted = 0;
            var left = new List<string>();
            var added = new List<ulong>();
            int listed;

            do
            {
                bool more = true;

                while (more)
                {
                    more = false;

                    foreach (Section section in _sections)
                    {
                        if (section.Name != "OBJECTS")
                        {
                            continue;
                        }

                        VisitInsideNaming(section, gone, added, (Rec record, out Rec? now) =>
                        {
                            now = null;

                            if (!OwnedBy(record, gone, out ulong handle, out ulong ownedBy))
                            {
                                return false;
                            }

                            ObjectGone(handle, record);
                            TookObject(ownedBy, handle, record);
                            gone.Add(handle);
                            added.Add(handle);
                            owned++;
                            more = true;
                            return true;
                        });
                    }
                }

                // An anonymous GROUP emptied goes too, and then what lists it: once more until nothing more goes.
                listed = gone.Count;
                left.Clear();

                foreach (Section section in _sections)
                {
                    VisitNaming(section.First, section.Last + 1, gone, null, (Rec record, out Rec? now) =>
                    {
                        bool changed = Unlisted(record, gone, left, ref unlisted, out now);

                        if (changed && now.HasValue && record.Type == "SORTENTSTABLE")
                        {
                            FollowOrderLineage(record, now.Value);
                        }

                        return changed;
                    });
                }
            } while (gone.Count > listed);

            _cleaned = gone.Count;
            _asked = null;

            if (owned > 0 || unlisted > 0)
            {
                GeometryHelperLog.Info(
                    "DxfFile: what was removed was taken out of "
                        + Number(unlisted)
                        + " lists that held it (GROUPs, reactors, SORTENTSTABLEs and dictionaries), and "
                        + Number(owned)
                        + " objects it owned were removed with it."
                );
            }

            // Each pointer left is named once, at the first saving that finds it, not again at every saving after.
            _leftSaid = _leftSaid ?? new HashSet<string>(StringComparer.Ordinal);
            left.RemoveAll(said => !_leftSaid.Add(said));

            if (left.Count > 0)
            {
                GeometryHelperLog.Warn(
                    "DxfFile: "
                        + Number(left.Count)
                        + " pointers at what was removed are left where they stand, no list holding them: "
                        + string.Join(", ", left.GetRange(0, Math.Min(left.Count, 10)))
                        + (left.Count > 10 ? ", ..." : ".")
                );
            }
        }

        // The pointers at what was removed that the log has named, each as "TYPE handle (code) at handle".
        private HashSet<string> _leftSaid;

        /// <summary>
        /// Where a draw order table (SORTENTSTABLE) stands in the file, by its handle, and the token that stands for the order it
        /// gives: see <see cref="OrderLineageOf"/>.
        /// </summary>
        private sealed class OrderLineage
        {
            internal readonly object Token = new object();
            internal byte[] Bytes;
            internal int Start;
            internal int End;

            internal OrderLineage(Rec record) => Follow(record);

            /// <summary>The record still to be made that the token was given for; null where it was given for a record.</summary>
            internal PendingSortents Moved;

            internal bool Stands(Rec record) =>
                Moved != null
                    ? Moved.IsMade && Same(Moved.Made, record)
                    : ReferenceEquals(Bytes, record.Bytes) && Start == record.Start && End == record.End;

            internal void Follow(Rec record)
            {
                Bytes = record.Bytes;
                Start = record.Start;
                End = record.End;
            }
        }

        private Dictionary<ulong, OrderLineage> _orderLineages;

        /// <summary>
        /// Gets a token that is the same for as long as the draw order table of an entity is changed by nothing but the
        /// cleaning that takes the entities removed out of it: erasing an entity takes its two groups out of the table and leaves
        /// the order of the others as it was, so that a drawing made in that order is still in it, which the bytes of the record
        /// no longer say. Any other change of the record, such as the table reordered or entities brought back by OOPS, gives
        /// the next call a new token.
        /// </summary>
        /// <param name="item">The SORTENTSTABLE.</param>
        /// <returns>The token, kept by the file; null where the record has no handle.</returns>
        // It writes a Dictionary, so it is not safe off the UI thread (no caller does so today).
        internal object OrderLineageOf(DxfItem item)
        {
            // A table whose order was moved and whose record is not made of it yet goes on as the move left it, unmade.
            var moved = item.Parent == null ? item.Piece?.Pending as PendingSortents : null;
            Rec record = moved != null ? moved.Base : RecordAt(item, 0);

            if (record.Bytes == null || !HandleOf(record, out ulong handle))
            {
                return null;
            }

            _orderLineages = _orderLineages ?? new Dictionary<ulong, OrderLineage>();

            if (
                !_orderLineages.TryGetValue(handle, out OrderLineage lineage)
                || (moved != null ? lineage.Moved != moved : !lineage.Stands(record))
            )
            {
                lineage = new OrderLineage(record) { Moved = moved };
                _orderLineages[handle] = lineage;
            }

            return lineage.Token;
        }

        /// <summary>A draw order table that the cleaning wrote again, with the entities removed taken out of it, goes on under its token.</summary>
        private void FollowOrderLineage(Rec before, Rec after)
        {
            FollowDrawOrder(before, after);

            if (
                _orderLineages != null
                && HandleOf(before, out ulong handle)
                && _orderLineages.TryGetValue(handle, out OrderLineage lineage)
                && lineage.Stands(before)
            )
            {
                lineage.Moved = null;
                lineage.Follow(after);
            }
        }

        /// <summary>Whether a record is an object owned by something removed (its first 330 outside the groups of the applications), and its handle.</summary>
        private bool OwnedBy(Rec record, HashSet<ulong> gone, out ulong handle, out ulong ownedBy)
        {
            handle = 0;
            ownedBy = 0;
            bool own = false;
            bool hasOwner = false;
            ulong owner = 0;
            bool braced = false;
            List<Pair> pairs = PairsOf(record);

            for (int i = 1; i < pairs.Count; i++)
            {
                Pair pair = pairs[i];

                if (pair.Code == 999)
                {
                    continue;
                }

                if (pair.Code == 102)
                {
                    braced = Text(record, pair).Trim().StartsWith("{", StringComparison.Ordinal);
                    continue;
                }

                if (braced)
                {
                    continue;
                }

                if (pair.Code == 5 && !own)
                {
                    own = TryHex(record.Bytes, pair.ValueStart, pair.ValueEnd, out handle);

                    if (own && gone.Contains(handle))
                    {
                        return false;
                    }
                }
                else if (pair.Code == 330 && !hasOwner)
                {
                    hasOwner = true;

                    if (!TryHex(record.Bytes, pair.ValueStart, pair.ValueEnd, out owner) || !gone.Contains(owner))
                    {
                        return false;
                    }
                }

                if (own && hasOwner)
                {
                    ownedBy = owner;
                    return gone.Contains(owner);
                }
            }

            return false;
        }

        /// <summary>A record with what was removed taken out of its lists; the other pointers at it noted.</summary>
        private bool Unlisted(Rec record, HashSet<ulong> gone, List<string> left, ref int unlisted, out Rec? now)
        {
            now = null;
            List<Pair> pairs = PairsOf(record);
            var drop = new bool[pairs.Count];
            bool any = false;
            bool braced = false;
            bool reactors = false;
            int open = -1;
            int kept = 0;
            int taken = 0;
            int[] instances = null;
            ulong holder = 0;
            bool holderKnown = false;
            bool layerGroup = false;

            for (int i = 1; i < pairs.Count; i++)
            {
                Pair pair = pairs[i];

                if (pair.Code == 999)
                {
                    continue;
                }

                if (pair.Code == 102)
                {
                    string said = Text(record, pair).Trim();

                    if (said.StartsWith("{", StringComparison.Ordinal))
                    {
                        braced = true;
                        reactors = said == "{ACAD_REACTORS";
                        open = i;
                        kept = 0;
                        taken = 0;
                    }
                    else
                    {
                        // A list of reactors left empty goes, as AutoCAD writes none.
                        if (reactors && kept == 0 && taken > 0)
                        {
                            drop[open] = true;
                            drop[i] = true;
                        }

                        braced = false;
                        reactors = false;
                    }

                    continue;
                }

                // What an XRECORD of a layer group filter holds past its 1 AcLyLayerGroup names its layers by 330. A filter's
                // data begin with those words, after the 280 of the subclass: a tool's record that only holds them is none.
                layerGroup |=
                    pair.Code == 1
                    && !braced
                    && pairs[i - 1].Code == 280
                    && i > 1
                    && pairs[i - 2].Code == 100
                    && record.Type == "XRECORD"
                    && ValueIs(record, pair, "AcLyLayerGroup");
                TakenKind kind = KindAt(record, pair.Code, braced, reactors);
                int ordinal = 0;

                if (kind != TakenKind.None)
                {
                    instances = instances ?? new int[Kinds];
                    ordinal = instances[(int)kind]++;
                }

                bool pointer =
                    (pair.Code >= 320 && pair.Code <= 369)
                    || (pair.Code >= 390 && pair.Code <= 399)
                    || pair.Code == 480
                    || pair.Code == 481
                    || pair.Code == 1005;

                if (
                    !pointer
                    || !TryHex(record.Bytes, pair.ValueStart, pair.ValueEnd, out ulong handle)
                    || !gone.Contains(handle)
                )
                {
                    kept += braced ? 1 : 0;
                    continue;
                }

                if (reactors && pair.Code == 330)
                {
                    drop[i] = true;
                    taken++;
                    Took(record, ref holder, ref holderKnown, kind, ordinal, handle, pair.Start, pair.End);
                }
                else if (!braced && layerGroup && pair.Code == 330)
                {
                    drop[i] = true;
                }
                else if (!braced && record.Type == "GROUP" && pair.Code == 340)
                {
                    drop[i] = true;
                    Took(record, ref holder, ref holderKnown, kind, ordinal, handle, pair.Start, pair.End);
                }
                else if (!braced && record.Type == "SORTENTSTABLE" && pair.Code == 331)
                {
                    drop[i] = true;
                    int next = i + 1;

                    while (next < pairs.Count && pairs[next].Code == 999)
                    {
                        next++;
                    }

                    int taken331 = pair.End;

                    if (next < pairs.Count && pairs[next].Code == 5)
                    {
                        drop[next] = true;
                        taken331 = pairs[next].End;
                        i = next;
                    }

                    Took(record, ref holder, ref holderKnown, kind, ordinal, handle, pair.Start, taken331);
                }
                else if (
                    !braced
                    && (record.Type == "DICTIONARY" || record.Type == "ACDBDICTIONARYWDFLT")
                    && (pair.Code == 350 || pair.Code == 360)
                )
                {
                    drop[i] = true;
                    int prev = i - 1;

                    while (prev > 0 && pairs[prev].Code == 999)
                    {
                        prev--;
                    }

                    int takenFrom = pair.Start;

                    if (prev > 0 && pairs[prev].Code == 3)
                    {
                        drop[prev] = true;
                        takenFrom = pairs[prev].Start;
                    }

                    Took(record, ref holder, ref holderKnown, kind, ordinal, handle, takenFrom, pair.End);
                }
                else
                {
                    kept += braced ? 1 : 0;
                    HandleOf(record, out ulong self);
                    left.Add(
                        record.Type
                            + " "
                            + self.ToString("X", CultureInfo.InvariantCulture)
                            + " ("
                            + Number(pair.Code)
                            + ") at "
                            + handle.ToString("X", CultureInfo.InvariantCulture)
                    );
                    continue;
                }

                any = true;
                unlisted++;
            }

            if (!any)
            {
                return false;
            }

            var b = new Builder(this);

            for (int i = 0; i < pairs.Count; i++)
            {
                if (!drop[i])
                {
                    b.Raw(record, pairs[i]);
                }
            }

            now = b.Done(record.Type);
            return true;
        }

        /// <summary>
        /// Sets the header to what the changes need, each value in place and every other byte of it as it was: <c>$HANDSEED</c>
        /// above every handle given, and <c>$EXTMIN</c> and <c>$EXTMAX</c> (<c>$PEXTMIN</c> and <c>$PEXTMAX</c> for paper
        /// space) grown to hold the shapes written since it was last brought up to date, each axis on its own and never shrunk.
        /// A variable the header does not have is not added.
        /// </summary>
        private void UpdateHeader()
        {
            var wanted = new Dictionary<string, Func<int, string, string>>(StringComparer.Ordinal);

            if (_handlesKnown && _nextHandle > _seed)
            {
                wanted["$HANDSEED"] = (code, text) =>
                    code == 5 && TryHex(text, out ulong seed) && seed < _nextHandle
                        ? _nextHandle.ToString("X", CultureInfo.InvariantCulture)
                        : null;
            }

            // What was grown since the header was last brought up to date: taken here once, so that what is written after it
            // grows the header as it then stands, extents set or erased since not brought back by what came before.
            double[] model = _modelGrown;
            double[] paper = _paperGrown;
            _modelGrown = null;
            _paperGrown = null;

            if (model != null && HoldsExtents("$EXTMIN", "$EXTMAX"))
            {
                wanted["$EXTMIN"] = Bound(model, 0, true);
                wanted["$EXTMAX"] = Bound(model, 3, false);
            }

            if (paper != null && HoldsExtents("$PEXTMIN", "$PEXTMAX"))
            {
                wanted["$PEXTMIN"] = Bound(paper, 0, true);
                wanted["$PEXTMAX"] = Bound(paper, 3, false);
            }

            if (wanted.Count == 0)
            {
                return;
            }

            // Where each is last given, as the reader reads it: the record and the groups after its group 9.
            var last = new Dictionary<string, KeyValuePair<int, List<int>>>(StringComparer.Ordinal);

            foreach (Section section in _sections)
            {
                for (int i = section.First; section.Name == "HEADER" && i < section.Last; i++)
                {
                    List<Rec> now = Current(i, i + 1);

                    if (now.Count != 1)
                    {
                        continue;
                    }

                    List<Pair> pairs = PairsOf(now[0]);
                    List<int> groups = null;

                    for (int p = 1; p < pairs.Count; p++)
                    {
                        if (pairs[p].Code == 9)
                        {
                            string name = Text(now[0], pairs[p]).Trim();
                            groups = wanted.ContainsKey(name) ? new List<int>() : null;

                            if (groups != null)
                            {
                                last[name] = new KeyValuePair<int, List<int>>(i, groups);
                            }
                        }
                        else
                        {
                            groups?.Add(p);
                        }
                    }
                }
            }

            var changes = new SortedDictionary<int, SortedDictionary<int, string>>();

            foreach (KeyValuePair<string, KeyValuePair<int, List<int>>> variable in last)
            {
                Rec record = Current(variable.Value.Key, variable.Value.Key + 1)[0];
                List<Pair> pairs = PairsOf(record);

                foreach (int p in variable.Value.Value)
                {
                    string value = wanted[variable.Key](pairs[p].Code, Text(record, pairs[p]));

                    if (value == null)
                    {
                        continue;
                    }

                    if (!changes.TryGetValue(variable.Value.Key, out SortedDictionary<int, string> atRecord))
                    {
                        atRecord = new SortedDictionary<int, string>();
                        changes.Add(variable.Value.Key, atRecord);
                    }

                    atRecord[p] = value;
                }
            }

            foreach (KeyValuePair<int, SortedDictionary<int, string>> change in changes)
            {
                Rec record = Current(change.Key, change.Key + 1)[0];
                List<Pair> pairs = PairsOf(record);
                var b = new Builder(this);

                for (int p = 0; p < pairs.Count; p++)
                {
                    if (change.Value.TryGetValue(p, out string value))
                    {
                        b.Raw(record, pairs[p].Start, pairs[p].ValueStart);
                        b.Value(value);
                        b.Raw(record, pairs[p].ValueEnd, pairs[p].End);
                    }
                    else
                    {
                        b.Raw(record, pairs[p]);
                    }
                }

                Put(change.Key, new List<Piece> { new Piece(new List<Rec> { b.Done(record.Type) }) });
            }

            if (changes.Count > 0)
            {
                ReadHeader();
            }
        }

        /// <summary>
        /// Whether the header holds extents to grow: both variables, each with its x, y and z. Each axis is grown on its own,
        /// so that extents left empty, the least above the most as the 1E+20 and -1E+20 ezdxf writes for a drawing it has not
        /// measured, become the box of the shapes written, as AutoCAD grows them from empty, and no axis is ever shrunk.
        /// </summary>
        private bool HoldsExtents(string least, string most) => TryReadHeaderExtents(least, most, out _);

        /// <summary>
        /// Reads the header extents for model or paper space and folds in any pending growth accumulated since the header was
        /// last flushed; false when the header does not hold both extent variables with finite x, y and z coordinates.
        /// </summary>
        private bool TryReadCurrentExtents(bool paper, out double[] current)
        {
            string least = paper ? "$PEXTMIN" : "$EXTMIN";
            string most = paper ? "$PEXTMAX" : "$EXTMAX";

            if (!TryReadHeaderExtents(least, most, out current))
            {
                return false;
            }

            double[] grown = paper ? _paperGrown : _modelGrown;

            if (grown != null)
            {
                for (int i = 0; i < 3; i++)
                {
                    current[i] = Math.Min(current[i], grown[i]);
                    current[i + 3] = Math.Max(current[i + 3], grown[i + 3]);
                }
            }

            return true;
        }

        private bool TryReadHeaderExtents(string least, string most, out double[] box)
        {
            box = null;

            if (
                !_header.TryGetValue(least, out IReadOnlyList<DxfTypedValue> low)
                || !_header.TryGetValue(most, out IReadOnlyList<DxfTypedValue> high)
            )
            {
                return false;
            }

            var readBox = new double[6];

            for (int axis = 0; axis < 3; axis++)
            {
                int code = (axis + 1) * 10;
                double a = double.NaN;
                double b = double.NaN;

                foreach (DxfTypedValue group in low)
                {
                    a = group.TypeCode == code && Numbers.TryRead(group.Value, out double read) ? read : a;
                }

                foreach (DxfTypedValue group in high)
                {
                    b = group.TypeCode == code && Numbers.TryRead(group.Value, out double read) ? read : b;
                }

                if (double.IsNaN(a) || double.IsNaN(b))
                {
                    return false;
                }

                readBox[axis] = a;
                readBox[axis + 3] = b;
            }

            box = readBox;
            return true;
        }

        /// <summary>The value of a group 10, 20 or 30 of an extent grown to hold a box: lower where it is the least, higher where the most; null where it holds it already.</summary>
        private static Func<int, string, string> Bound(double[] grown, int offset, bool least) =>
            (code, text) =>
            {
                int axis =
                    code == 10 ? 0
                    : code == 20 ? 1
                    : code == 30 ? 2
                    : -1;

                if (axis < 0 || !Numbers.TryRead(text, out double now))
                {
                    return null;
                }

                double bound = grown[offset + axis];
                return (least ? bound < now : bound > now) ? Numbers.Exact(bound + 0.0) : null;
            };

        #endregion
    }
}
