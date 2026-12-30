using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    internal sealed partial class DxfFile
    {
        private Dictionary<ulong, DxfItem> _objectItems;

        #region Objects of the OBJECTS section

        /// <summary>
        /// The item of an object of the OBJECTS section by its handle, the same item each time while the record is there: the
        /// first record of the handle, as the reader takes the first; null where there is none, it was removed, or the file was
        /// saved without it.
        /// </summary>
        internal DxfItem ObjectItem(string handle)
        {
            if (handle == null || !TryHex(handle.Trim(), out ulong key) || key == 0)
            {
                return null;
            }

            if (!ObjectIndex().TryGetValue(key, out DxfItem item) || item.IsRemoved)
            {
                return null;
            }

            // A record taken out on saving, as an object whose owner was erased, is gone.
            return RecordCount(item) == 0 ? null : item;
        }

        /// <summary>How many objects of the OBJECTS section there are, as <see cref="ObjectItem"/> finds them: those removed, or taken out on saving, left out.</summary>
        internal int ObjectCount()
        {
            int count = 0;

            foreach (DxfItem item in ObjectIndex().Values)
            {
                if (!item.IsRemoved && RecordCount(item) > 0)
                {
                    count++;
                }
            }

            return count;
        }

        /// <summary>
        /// The items of the objects by handle, those of the file as read made once, those added put in as they are added. Made
        /// whole before it is kept, and the first made kept, so that threads reading a drawing copied from at once find one item
        /// for each object.
        /// </summary>
        private Dictionary<ulong, DxfItem> ObjectIndex()
        {
            Dictionary<ulong, DxfItem> made = Volatile.Read(ref _objectItems);

            if (made != null)
            {
                return made;
            }

            var items = new Dictionary<ulong, DxfItem>();

            foreach (Section section in _sections)
            {
                for (int i = section.First + 1; section.Name == "OBJECTS" && i < section.Last; i++)
                {
                    Rec record;

                    if (_slots?[i] == null)
                    {
                        record = Original(i);
                    }
                    else
                    {
                        List<Rec> current = Current(i, i + 1);

                        if (current.Count == 0)
                        {
                            continue;
                        }

                        record = current[0];
                    }

                    if (HandleOf(record, out ulong handle) && handle != 0 && !items.ContainsKey(handle))
                    {
                        items.Add(handle, new DxfItem(this, i, 1, _types[i], null));
                    }
                }
            }

            return Interlocked.CompareExchange(ref _objectItems, items, null) ?? items;
        }

        /// <summary>Rebuilds <see cref="_objectItems"/> after an in-place audit changes object handles, keeping existing items and wrappers.</summary>
        private void RefreshObjectIndex()
        {
            Dictionary<ulong, DxfItem> previous = Volatile.Read(ref _objectItems);

            if (previous == null)
            {
                return;
            }

            var bySlot = new Dictionary<int, DxfItem>();
            var added = new List<DxfItem>();

            foreach (DxfItem item in previous.Values)
            {
                if (item.IsRemoved)
                {
                    continue;
                }

                item.Changed(item.Type);

                if (item.First >= 0)
                {
                    bySlot[item.First] = item;
                }
                else
                {
                    added.Add(item);
                }
            }

            var rebuilt = new Dictionary<ulong, DxfItem>();

            foreach (Section section in _sections)
            {
                for (int i = section.First + 1; section.Name == "OBJECTS" && i < section.Last; i++)
                {
                    List<Rec> current = _slots?[i] == null ? null : Current(i, i + 1);

                    if (current != null && current.Count == 0)
                    {
                        continue;
                    }

                    Rec record = current != null ? current[0] : Original(i);

                    if (HandleOf(record, out ulong handle) && handle != 0 && !rebuilt.ContainsKey(handle))
                    {
                        rebuilt.Add(
                            handle,
                            bySlot.TryGetValue(i, out DxfItem kept) ? kept : new DxfItem(this, i, 1, _types[i], null)
                        );
                    }
                }
            }

            foreach (DxfItem item in added)
            {
                if (
                    RecordsOf(item).Count > 0
                    && HandleOf(HeadOf(item), out ulong handle)
                    && handle != 0
                    && !rebuilt.ContainsKey(handle)
                )
                {
                    rebuilt.Add(handle, item);
                }
            }

            Volatile.Write(ref _objectItems, rebuilt);
        }

        /// <summary>
        /// An object taken out as what owned it went, or as a GROUP left empty: its item, where one was made, reads as it was,
        /// erased.
        /// </summary>
        private void ObjectGone(ulong handle, Rec record)
        {
            if (_objectItems != null && _objectItems.TryGetValue(handle, out DxfItem item) && !item.IsRemoved)
            {
                item.Piece = new Piece(new List<Rec> { record });
                item.IsRemoved = true;
            }
        }

        /// <summary>The ENDSEC of the last OBJECTS section, before which new objects go; -1 where there is none.</summary>
        private int ObjectsEnd()
        {
            int end = -1;

            foreach (Section section in _sections)
            {
                if (section.Name == "OBJECTS")
                {
                    end = section.Last;
                }
            }

            return end;
        }

        /// <summary>
        /// Adds an object at the end of the OBJECTS section, as AutoCAD writes a new one: its type, a handle of its own above every
        /// handle of the file, the list of reactors that names its owner and the owner (330), then the groups given, which begin
        /// with its subclass marker.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the file has no OBJECTS section, or writes no handles.</exception>
        internal DxfItem AddObject(string type, string owner, Action<Builder> groups)
        {
            int end = ObjectsEnd();

            if (end < 0 || !Style.Markers)
            {
                throw new InvalidOperationException(
                    "A DXF "
                        + VersionSaid()
                        + " has no OBJECTS section to hold a "
                        + type
                        + ": R13 (AC1012) brought it."
                );
            }

            if (!UsesHandles())
            {
                throw new InvalidOperationException(
                    "The file writes no handles, which an object of the OBJECTS section needs to be pointed at."
                );
            }

            Dictionary<ulong, DxfItem> index = ObjectIndex();
            string handle = NewHandle();
            var b = new Builder(this);
            b.Group(0, type);
            b.Group(5, handle);

            if (owner != null)
            {
                b.Group(102, "{ACAD_REACTORS");
                b.Group(330, owner);
                b.Group(102, "}");
                b.Group(330, owner);
            }

            groups(b);

            var piece = new Piece(new List<Rec> { b.Done(type) });
            var item = new DxfItem(this, piece, type) { Home = PutBefore(end, piece) };
            TryHex(handle, out ulong key);
            index[key] = item;
            ObjectEdited();
            return item;
        }

        /// <summary>
        /// The handle of an object as its first record writes it, read from the groups at its start: what <see cref="DxfItem.Handle"/>
        /// gives, without the reading of every group of the record that the entity's look takes, which a TABLECONTENT of 10 000
        /// cells has a million of.
        /// </summary>
        internal string HandleOfObject(DxfItem item) =>
            HandleOf(ObjectHead(item), out ulong handle) ? handle.ToString("X", CultureInfo.InvariantCulture) : null;

        /// <summary>
        /// Whether an item is an object of the OBJECTS section, the very item the objects by handle hold for its handle: false
        /// where they are not made yet (a record of a table is then asked of no reading of the section), and for a record of a
        /// table, an entity, or a record the file holds twice.
        /// </summary>
        private bool IsObject(DxfItem item)
        {
            Dictionary<ulong, DxfItem> made = Volatile.Read(ref _objectItems);
            string handle = made == null || item.Parent != null ? null : HandleOfObject(item);

            return handle != null
                && TryHex(handle, out ulong key)
                && made.TryGetValue(key, out DxfItem found)
                && ReferenceEquals(found, item);
        }

        /// <summary>
        /// What an object written into the OBJECTS section leaves to be read again: nothing of the placing, which reads the
        /// layers, the blocks and the INSERTs of the file and no object, so that the blocks it has read, the sizes of them and
        /// the extents of each INSERT are kept (<see cref="Edited()"/> forgets them).
        /// </summary>
        private void ObjectEdited() => _editCount++;

        /// <summary>
        /// Takes a record out of the file, an object or a record of a table: its handle not given again and what points at it
        /// seen to on saving, the objects it owns going with it; the item reads as it was, removed.
        /// </summary>
        internal void RemoveRecord(DxfItem item)
        {
            Standing(item);
            bool isObject = IsObject(item);
            List<Rec> records = RecordsOf(item);

            foreach (Rec record in records)
            {
                Retire(record);
            }

            if (KeepsTableNames)
            {
                TablesWritten(records);
                _objects = null;
            }

            if (item.First < 0)
            {
                // Emptied where it stands, not searched for: thousands of records taken out one by one, as a COPY of
                // path arrays takes its dependencies, are not each a walk of the list.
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

            item.Piece = new Piece(records);
            item.IsRemoved = true;

            if (isObject)
            {
                ObjectEdited();
            }
            else
            {
                Edited();
            }
        }

        /// <summary>
        /// Gives a record its extension dictionary, the group <c>{ACAD_XDICTIONARY</c> with the 360 of its handle, where AutoCAD
        /// writes it: after the handle and the groups of the applications that follow it, as its reactors, before the owner; or
        /// takes the group out, the handle being null. Nothing is written where the record is so already. Where <paramref name="beforeReactors"/>
        /// is set the group goes straight after the handle, before the reactors, as AutoCAD writes it in a table style.
        /// </summary>
        internal void SetExtensionDictionary(DxfItem item, string dictionary, bool beforeReactors = false)
        {
            Editable(item);
            List<Rec> records = RecordsOf(item);
            Rec head = records[0];

            // The groups are walked where they stand and the record is cut and joined as bytes, none of them kept in a list or
            // copied one at a time, as a table of 2 000 cells is a record of some 38 000 groups.
            int open = -1;
            int openStart = -1;
            int close = -1;
            int closeEnd = -1;
            int data = -1;
            int count = 0;
            string existing = null;
            var walk = new PairWalk(head);

            while (walk.Next(out Pair pair))
            {
                int i = count++;

                if (i == 0)
                {
                    continue;
                }

                if (pair.Code == 1001)
                {
                    data = i;
                    break;
                }

                if (open >= 0 && pair.Code == 360 && existing == null)
                {
                    existing = Text(head, pair).Trim();
                    continue;
                }

                if (pair.Code != 102)
                {
                    continue;
                }

                string said = Text(head, pair).Trim();

                if (said == "{ACAD_XDICTIONARY")
                {
                    open = i;
                    openStart = pair.Start;
                }
                else if (said == "}" && open >= 0)
                {
                    close = i;
                    closeEnd = pair.End;
                    break;
                }
            }

            byte[] bytes;

            if (dictionary == null)
            {
                if (open < 0)
                {
                    return;
                }

                // An unterminated group is not cut, the record written again as it is.
                bytes = close < 0 ? Spliced(head, head.End, head.End, null) : Spliced(head, openStart, closeEnd, null);
            }
            else if (open >= 0)
            {
                if (close < 0 || string.Equals(existing, dictionary, StringComparison.Ordinal))
                {
                    return;
                }

                var b = new Builder(this);
                b.Group(102, "{ACAD_XDICTIONARY");
                b.Group(360, dictionary);
                b.Group(102, "}");
                bytes = Spliced(head, openStart, closeEnd, b.ToArray());
            }
            else
            {
                // The extended data begins at the first 1001, or the groups end first.
                data = data < 0 ? count : data;
                var lead = new List<Pair>(16);
                var again = new PairWalk(head);

                bool At(int index, out Pair found)
                {
                    while (lead.Count <= index && again.Next(out Pair next))
                    {
                        lead.Add(next);
                    }

                    found = index < lead.Count ? lead[index] : default;
                    return index < lead.Count;
                }

                int put = 1;

                for (int i = 1; i < data && At(i, out Pair at) && at.Code != 330 && at.Code != 100; i++)
                {
                    if (at.Code == 5 || at.Code == 105)
                    {
                        put = i + 1;
                    }
                }

                // The groups of the applications after the handle, as its reactors, stay before it, but where the list goes
                // first, as AutoCAD writes it in a table style.
                while (
                    !beforeReactors
                    && put < data
                    && At(put, out Pair braced)
                    && braced.Code == 102
                    && Text(head, braced).Trim().StartsWith("{", StringComparison.Ordinal)
                )
                {
                    while (
                        put < data
                        && !(At(put, out Pair closing) && closing.Code == 102 && Text(head, closing).Trim() == "}")
                    )
                    {
                        put++;
                    }

                    put++;
                }

                var b = new Builder(this);
                b.Group(102, "{ACAD_XDICTIONARY");
                b.Group(360, dictionary);
                b.Group(102, "}");

                // Before the group at its place, or after the last where the place is the end of the record; where it is past it,
                // as a list of reactors that never closes leaves it, the record is written again as it is.
                bool inside = At(put, out Pair place);
                bool atEnd = !inside && At(put - 1, out _);
                bytes =
                    inside || atEnd
                        ? Spliced(head, inside ? place.Start : head.End, inside ? place.Start : head.End, b.ToArray())
                        : Spliced(head, head.End, head.End, null);
            }

            records[0] = new Rec(bytes, 0, bytes.Length, head.Type);
            SetRecords(item, records);
            item.Changed(head.Type);
            EntityEdited(item);
        }

        /// <summary>The bytes of a record with those from one place to another taken out and bytes put in their place; the record's own where there are none.</summary>
        private static byte[] Spliced(Rec record, int from, int to, byte[] put)
        {
            int added = put == null ? 0 : put.Length;
            var bytes = new byte[from - record.Start + added + record.End - to];
            Buffer.BlockCopy(record.Bytes, record.Start, bytes, 0, from - record.Start);

            if (added > 0)
            {
                Buffer.BlockCopy(put, 0, bytes, from - record.Start, added);
            }

            Buffer.BlockCopy(record.Bytes, to, bytes, from - record.Start + added, record.End - to);
            return bytes;
        }

        /// <summary>
        /// Puts a handle in the list of reactors of a record (330 in <c>{ACAD_REACTORS</c>), or takes it out, as AutoCAD writes a
        /// group into the reactors of its members: a list made where the record has none, just after its handle, as AutoCAD
        /// writes one, the handle last in a list it has; a list left empty taken out. Nothing is written where the record is so
        /// already.
        /// </summary>
        internal void SetReactor(DxfItem item, string reactor, bool present)
        {
            Editable(item);

            // A long list is kept apart from the record, but where the change would empty it, which takes the list out.
            if (LongReactorsOf(item) is PendingGroups lists)
            {
                PendingList list = lists.Lists[0];
                int named = list.Named(reactor);

                if (present == named > 0)
                {
                    return;
                }

                if (present || list.Count > named)
                {
                    if (present)
                    {
                        list.Add(reactor, GroupBytes(330, reactor));
                    }
                    else
                    {
                        list.Remove(reactor, true);
                    }

                    ListsChanged(item, lists);
                    return;
                }
            }

            List<Rec> records = RecordsOf(item);
            Rec head = records[0];
            List<Pair> pairs = PairsOf(head);
            int data = DataAt(head, pairs);
            int open = -1;
            int close = -1;
            int others = 0;
            var mine = new HashSet<int>();

            for (int i = 1; i < data && close < 0; i++)
            {
                if (pairs[i].Code == 102)
                {
                    string said = Text(head, pairs[i]).Trim();

                    if (open < 0 && said == "{ACAD_REACTORS")
                    {
                        open = i;
                    }
                    else if (open >= 0 && said == "}")
                    {
                        close = i;
                    }
                }
                else if (open >= 0 && pairs[i].Code == 330)
                {
                    if (string.Equals(Text(head, pairs[i]).Trim(), reactor, StringComparison.OrdinalIgnoreCase))
                    {
                        mine.Add(i);
                    }
                    else
                    {
                        others++;
                    }
                }
            }

            if (open >= 0 && close < 0)
            {
                open = -1;
                mine.Clear();
            }

            if (present == (mine.Count > 0))
            {
                return;
            }

            var b = new Builder(this);

            if (present && open >= 0)
            {
                for (int i = 0; i < pairs.Count; i++)
                {
                    if (i == close)
                    {
                        b.Group(330, reactor);
                    }

                    b.Raw(head, pairs[i]);
                }
            }
            else if (present)
            {
                int put = 1;

                for (int i = 1; i < data && pairs[i].Code != 330 && pairs[i].Code != 100 && pairs[i].Code != 102; i++)
                {
                    if (pairs[i].Code == 5 || pairs[i].Code == 105)
                    {
                        put = i + 1;
                    }
                }

                for (int i = 0; i < pairs.Count; i++)
                {
                    if (i == put)
                    {
                        b.Group(102, "{ACAD_REACTORS");
                        b.Group(330, reactor);
                        b.Group(102, "}");
                    }

                    b.Raw(head, pairs[i]);
                }

                if (put == pairs.Count)
                {
                    b.Group(102, "{ACAD_REACTORS");
                    b.Group(330, reactor);
                    b.Group(102, "}");
                }
            }
            else
            {
                for (int i = 0; i < pairs.Count; i++)
                {
                    bool emptied = others == 0 && (i == open || i == close);

                    if (!mine.Contains(i) && !emptied)
                    {
                        b.Raw(head, pairs[i]);
                    }
                }
            }

            records[0] = b.Done(head.Type);
            SetRecords(item, records);
            item.Changed(head.Type);
            EntityEdited(item);
        }

        /// <summary>
        /// The groups of a record from one of them (counted as <see cref="GroupsOf"/> counts them, after its group 0) to its
        /// extended data, comments left out, each text (codes 1 to 9 and 300 to 309) with its escapes (<c>\U+00E9</c>) read as
        /// letters: the data of an XRECORD, whose groups 102 belong to it.
        /// </summary>
        internal List<DxfTypedValue> TailOf(DxfItem item, int from)
        {
            Rec head = HeadOf(item);
            List<Pair> pairs = PairsOf(head);
            int data = DataAt(head, pairs);
            var groups = new List<DxfTypedValue>();
            int counted = 0;

            for (int i = 1; i < data; i++)
            {
                if (pairs[i].Code != 999 && counted++ >= from)
                {
                    groups.Add(DxfTypedValue.Read(pairs[i].Code, TailText(head, pairs[i])));
                }
            }

            return groups;
        }

        /// <summary>The value of a group of the data of an object as it is read: a text with its escapes read as letters.</summary>
        private string TailText(Rec record, Pair pair) => TailText(record, pair.Code, pair.ValueStart, pair.ValueEnd);

        private string TailText(Rec record, int code, int start, int end)
        {
            string text = Text(record, start, end);
            return (code >= 1 && code <= 9) || (code >= 300 && code <= 309) ? DxfReader.Decode(text) : text;
        }

        /// <summary>
        /// The values of the groups that follow a value in a record, at most as many as <see cref="TailOf"/> would find: for each
        /// line of the record whose text, its escapes read as letters and its spaces taken off, is the value given (a group's
        /// value in a record of the form a DXF writes), the value of the group after it, comments passed over, its spaces taken
        /// off, where that is of the code given. Each group <see cref="TailOf"/> reads of that value with such a group after it
        /// is among them, and any line of the value elsewhere besides, in extended data or out of its place; so that a count
        /// of them is never below the one of the groups read. The bytes are looked through for a letter of the value, the one
        /// given as the rarest in such records, and for a backslash, and a line made a text only where it holds the value's
        /// letters or an escape: the TABLECONTENT of a table of 400 rows and 3 columns, looked through for its W, in 0.4 ms on
        /// .NET Framework 4.8, where reading its groups takes 12.
        /// </summary>
        internal List<string> ValuesAfter(DxfItem item, string value, char rare, int next)
        {
            Rec head = HeadOf(item);
            byte[] bytes = head.Bytes;
            var found = new List<string>();
            int done = head.Start;
            int letter = Find(bytes, rare, head.Start, head.End);
            int escape = Find(bytes, '\\', head.Start, head.End);

            // Each line that holds the letter or a backslash, in their order, each looked at once.
            while (letter >= 0 || escape >= 0)
            {
                int at =
                    letter < 0 ? escape
                    : escape < 0 ? letter
                    : Math.Min(letter, escape);

                if (at >= done)
                {
                    int feed = Find(bytes, '\n', at, head.End);
                    int lineEnd = feed < 0 ? head.End : feed;
                    int line =
                        at > head.Start
                            ? Math.Max(Array.LastIndexOf(bytes, (byte)'\n', at - 1, at - head.Start) + 1, head.Start)
                            : head.Start;
                    done = feed < 0 ? head.End : feed + 1;

                    if ((escape >= at && escape < lineEnd) || Holds(bytes, line, lineEnd, value))
                    {
                        int end = lineEnd > line && bytes[lineEnd - 1] == '\r' ? lineEnd - 1 : lineEnd;

                        if (DxfReader.Decode(Text(head, line, end)).Trim() == value)
                        {
                            After(head, done, next, found);
                        }
                    }
                }

                letter = letter >= 0 && letter < done ? Find(bytes, rare, done, head.End) : letter;
                escape = escape >= 0 && escape < done ? Find(bytes, '\\', done, head.End) : escape;
            }

            return found;
        }

        /// <summary>Where a byte stands first in bytes from a place to an end; -1 where it is not there.</summary>
        private static int Find(byte[] bytes, char letter, int from, int end) =>
            from >= end ? -1 : Array.IndexOf(bytes, (byte)letter, from, end - from);

        /// <summary>The value of the group that begins at a place of a record, comments passed over, its spaces taken off, added where it is of the code given.</summary>
        private void After(Rec record, int at, int next, List<string> found)
        {
            while (at < record.End)
            {
                int codeEnd = LineEnd(record.Bytes, at, record.End, out int valueStart);
                TryCode(record.Bytes, at, codeEnd, out int code);
                int valueEnd = LineEnd(record.Bytes, valueStart, record.End, out at);

                if (code != 999)
                {
                    if (code == next)
                    {
                        found.Add(Text(record, valueStart, valueEnd).Trim());
                    }

                    return;
                }
            }
        }

        /// <summary>Whether the bytes of a line hold the letters of a value of ASCII one after another.</summary>
        private static bool Holds(byte[] bytes, int start, int end, string letters)
        {
            for (int i = start; i + letters.Length <= end; i++)
            {
                int k = 0;

                while (k < letters.Length && bytes[i + k] == letters[k])
                {
                    k++;
                }

                if (k == letters.Length)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Replaces the groups of a record from one of them (counted as <see cref="GroupsOf"/> counts them, after its group 0) to
        /// its extended data by the groups given, every group before and the extended data kept as they are: the data of an
        /// XRECORD, whose groups 102 belong to it. A group given as <see cref="TailOf"/> reads the one in its place keeps its
        /// bytes, and nothing is written where every group is so.
        /// </summary>
        internal void ReplaceTail(DxfItem item, int from, IList<KeyValuePair<int, string>> groups)
        {
            Editable(item);
            List<Rec> records = RecordsOf(item);
            Rec head = records[0];
            List<Pair> pairs = PairsOf(head);
            int data = DataAt(head, pairs);
            int start = data;
            int counted = 0;

            for (int i = 1; i < data; i++)
            {
                if (pairs[i].Code == 999)
                {
                    continue;
                }

                if (counted == from)
                {
                    start = i;
                    break;
                }

                counted++;
            }

            var taken = new List<int>();

            for (int i = start; i < data; i++)
            {
                if (pairs[i].Code != 999)
                {
                    taken.Add(i);
                }
            }

            bool same = taken.Count == groups.Count;

            for (int k = 0; k < taken.Count && k < groups.Count && same; k++)
            {
                same = SameTail(head, pairs[taken[k]], groups[k]);
            }

            if (same)
            {
                return;
            }

            var b = new Builder(this);

            for (int i = 0; i < start; i++)
            {
                b.Raw(head, pairs[i]);
            }

            for (int k = 0; k < groups.Count; k++)
            {
                if (k < taken.Count && SameTail(head, pairs[taken[k]], groups[k]))
                {
                    b.Raw(head, pairs[taken[k]]);
                }
                else
                {
                    b.Group(groups[k].Key, groups[k].Value);
                }
            }

            for (int i = data; i < pairs.Count; i++)
            {
                b.Raw(head, pairs[i]);
            }

            records[0] = b.Done(head.Type);
            SetRecords(item, records);
            item.Changed(head.Type);
            EntityEdited(item);
        }

        /// <summary>Whether a group of a record is one given, its code and its text as <see cref="TailOf"/> reads it.</summary>
        private bool SameTail(Rec record, Pair pair, KeyValuePair<int, string> group) =>
            pair.Code == group.Key && string.Equals(TailText(record, pair), group.Value, StringComparison.Ordinal);

        /// <summary>
        /// Sets the value of one group of a record (counted as <see cref="GroupsOf"/> counts them, after its group 0), its code
        /// line and line end kept: for a group the code of which a record has twice, in two of its subclasses, as the name (1)
        /// of a LAYOUT. Nothing is written where the value is the one it has.
        /// </summary>
        internal void SetValueAt(DxfItem item, int index, string value) =>
            SetValuesAtPlaces(item, new[] { new KeyValuePair<int, string>(index, value) });

        /// <summary>
        /// Sets the values of several groups of a record, each at its place as <see cref="SetValueAt"/> counts it, the record
        /// written once: 20 000 numbers of one record set one by one take 40 s. Of two values for one place the last is set.
        /// </summary>
        internal void SetValuesAtPlaces(DxfItem item, IReadOnlyList<KeyValuePair<int, string>> values)
        {
            Editable(item);
            List<Rec> records = RecordsOf(item);
            Rec head = records[0];
            List<Pair> pairs = PairsOf(head);
            var wanted = new Dictionary<int, string>();

            foreach (KeyValuePair<int, string> value in values)
            {
                wanted[value.Key] = value.Value;
            }

            var changes = new Dictionary<int, string>();
            int counted = 0;
            int past = pairs.Skip(1).Count(p => p.Code != 999);
            int missing = wanted.Keys.Where(k => k < 0 || k >= past).DefaultIfEmpty(int.MinValue).Max();

            if (missing != int.MinValue)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(values),
                    missing,
                    "The record has no group " + Number(missing) + "."
                );
            }

            for (int i = 1; i < pairs.Count; i++)
            {
                if (
                    pairs[i].Code != 999
                    && wanted.TryGetValue(counted++, out string value)
                    && !string.Equals(Text(head, pairs[i]), value, StringComparison.Ordinal)
                )
                {
                    changes.Add(i, value);
                }
            }

            if (changes.Count == 0)
            {
                return;
            }

            var b = new Builder(this);

            for (int k = 0; k < pairs.Count; k++)
            {
                if (!changes.TryGetValue(k, out string value))
                {
                    b.Raw(head, pairs[k]);
                    continue;
                }

                b.Raw(head, pairs[k].Start, pairs[k].ValueStart);
                b.Value(value);
                b.Raw(head, pairs[k].ValueEnd, pairs[k].End);
            }

            records[0] = b.Done(head.Type);
            SetRecords(item, records);
            item.Changed(head.Type);
            EntityEdited(item);
        }

        /// <summary>
        /// Takes one group of a record out (counted as <see cref="GroupsOf"/> counts them, after its group 0), every other group
        /// keeping its bytes: the last active viewport (331) of a LAYOUT whose viewport was erased.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the record has no group of the index.</exception>
        internal void RemoveGroupAt(DxfItem item, int index) => RemoveGroupsAt(item, new[] { index });

        /// <summary>
        /// Removes the groups at the places given, each counted as <see cref="RemoveGroupAt"/> counts one and all before any is
        /// taken out, the record written once: 150 000 entries of one dictionary taken out one by one take over 10 s.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the record has no group at one of the places; nothing is removed then.</exception>
        internal void RemoveGroupsAt(DxfItem item, IReadOnlyCollection<int> indices)
        {
            Editable(item);
            List<Rec> records = RecordsOf(item);
            Rec head = records[0];
            List<Pair> pairs = PairsOf(head);
            var places = new HashSet<int>(indices);
            var gone = new bool[pairs.Count];
            int counted = 0;
            int found = 0;

            for (int i = 1; i < pairs.Count; i++)
            {
                if (pairs[i].Code != 999 && places.Contains(counted++))
                {
                    gone[i] = true;
                    found++;
                }
            }

            if (found < places.Count)
            {
                int missing = places.Where(p => p < 0 || p >= counted).Max();
                throw new ArgumentOutOfRangeException(
                    nameof(indices),
                    missing,
                    "The record has no group " + Number(missing) + "."
                );
            }

            var b = new Builder(this);

            for (int k = 0; k < pairs.Count; k++)
            {
                if (!gone[k])
                {
                    b.Raw(head, pairs[k]);
                }
            }

            records[0] = b.Done(head.Type);
            SetRecords(item, records);
            item.Changed(head.Type);
            EntityEdited(item);
        }

        /// <summary>How many changes the records have had, so that what is worked out of them all is kept until the next.</summary>
        internal int EditCount => _editCount;

        // How many of the changes counted by EditCount were made removing entities.
        private int _eraseCount;

        /// <summary>The changes of <see cref="EditCount"/> that are no removal of an entity: what an index that a removal leaves good goes by.</summary>
        internal int EditCountButErasures => _editCount - _eraseCount;

        // The entities that joined a space since they were last taken, kept once someone asks for them.
        private List<DxfItem> _joined;
        private bool _joinedKept;

        /// <summary>Notes an entity that joined a space, for <see cref="TakeJoined"/>; nothing until that is first called.</summary>
        internal void Joined(DxfItem item)
        {
            if (_joinedKept)
            {
                (_joined = _joined ?? new List<DxfItem>()).Add(item);
            }
        }

        /// <summary>The entities that joined a space since this was last called, in their order; none the first time, from which they are kept.</summary>
        internal List<DxfItem> TakeJoined()
        {
            List<DxfItem> joined = _joined ?? new List<DxfItem>();
            _joined = null;
            _joinedKept = true;
            return joined;
        }

        /// <summary>
        /// How many records have been taken out of the file since it was read, and how many entities have been moved to another
        /// space (the item of a moved entity is a new one, though its handle is kept), so that what is kept of items read before
        /// is known to be out of date.
        /// </summary>
        internal int RemovedCount => (_removed?.Count ?? 0) + _moved + _unerased;

        private int _moved;

        /// <summary>Whether a record of a handle has been taken out of the file since it was opened, an entity erased among them.</summary>
        internal bool WasRemoved(string handle) =>
            _removed != null && handle != null && TryHex(handle.Trim(), out ulong key) && _removed.Contains(key);

        /// <summary>The groups of the own part of an object (from its first subclass marker), as <see cref="OwnGroupsOf(DxfItem, int)"/> reads an entity's.</summary>
        internal IReadOnlyList<DxfTypedValue> ObjectGroupsOf(DxfItem item) => OwnGroupsOf(item, 0);

        /// <summary>Whether the file holds objects of the OBJECTS section: from R13 on, with such a section.</summary>
        internal bool HoldsObjects => Style.Markers && ObjectsEnd() >= 0;

        /// <summary>Whether a record's bytes hold a list of reactors at all, told without reading its groups.</summary>
        internal bool HoldsReactors(DxfItem item)
        {
            // The one record, not the list of them all: asked of every MTEXT and INSERT erased.
            Rec head = HeadOf(item);
            return ContainsBytes(head.Bytes, head.Start, head.End, AcadReactorsBytes);
        }

        /// <summary>The handles of the list of reactors of a record (330 in <c>{ACAD_REACTORS</c>), in its order; none where it has none.</summary>
        internal List<string> ReactorsOf(DxfItem item)
        {
            Rec head = RecordsOf(item)[0];
            List<Pair> pairs = PairsOf(head);
            int data = DataAt(head, pairs);
            var found = new List<string>();
            bool open = false;

            for (int i = 1; i < data; i++)
            {
                if (pairs[i].Code == 102)
                {
                    string said = Text(head, pairs[i]).Trim();

                    if (said == "{ACAD_REACTORS")
                    {
                        open = true;
                    }
                    else if (open && said == "}")
                    {
                        break;
                    }
                }
                else if (open && pairs[i].Code == 330)
                {
                    found.Add(Text(head, pairs[i]).Trim());
                }
            }

            return found;
        }

        /// <summary>The bytes of the THUMBNAILIMAGE section: its groups 310 one after another; null where the file has none.</summary>
        internal byte[] Thumbnail()
        {
            IEnumerable<Rec> records = null;

            if (_thumbnailAdded != null)
            {
                records = _thumbnailAdded.Records;
            }
            else
            {
                foreach (Section section in _sections)
                {
                    if (section.Name == "THUMBNAILIMAGE")
                    {
                        records = Current(section.First, section.Last);
                        break;
                    }
                }
            }

            if (records == null)
            {
                return null;
            }

            var bytes = new List<byte>();

            foreach (Rec record in records)
            {
                EachGroup(record, (code, start, end) =>
                {
                    if (code == 310)
                    {
                        bytes.AddRange(DxfBinary.Bytes(Text(record, start, end)));
                    }
                });
            }

            return bytes.Count == 0 ? null : bytes.ToArray();
        }

        // The THUMBNAILIMAGE put into a file that was read with none; no section is made of it until the file is read again.
        private Piece _thumbnailAdded;
        private Piece _thumbnailEnd;

        /// <summary>Writes the THUMBNAILIMAGE section of the bytes given, in the place of the one there is; takes it out where null.</summary>
        internal void SetThumbnail(byte[] picture)
        {
            Rec Of(string name)
            {
                var b = new Builder(this);
                b.Group(0, name);

                if (name == "SECTION")
                {
                    b.Group(2, "THUMBNAILIMAGE");
                    b.Group(90, picture.Length);

                    foreach (string line in DxfBinary.Lines(picture))
                    {
                        b.Group(310, line);
                    }
                }

                return b.Done(name);
            }

            foreach (Section section in _sections)
            {
                if (section.Name != "THUMBNAILIMAGE" || _thumbnailAdded != null)
                {
                    continue;
                }

                // The groups of the picture are of the record SECTION: the section is written anew, or emptied.
                Put(
                    section.First,
                    picture == null ? new List<Piece>() : new List<Piece> { new Piece(new List<Rec> { Of("SECTION") }) }
                );
                Put(
                    section.Last,
                    picture == null ? new List<Piece>() : new List<Piece> { new Piece(new List<Rec> { Of("ENDSEC") }) }
                );
                _editCount++;
                return;
            }

            if (_thumbnailAdded != null)
            {
                _thumbnailAdded.Records = picture == null ? new List<Rec>() : new List<Rec> { Of("SECTION") };
                _thumbnailEnd.Records = picture == null ? new List<Rec>() : new List<Rec> { Of("ENDSEC") };
                _editCount++;
                return;
            }

            if (picture == null)
            {
                return;
            }

            // No section: it goes before the EOF, the last record of the file.
            _thumbnailAdded = new Piece(new List<Rec> { Of("SECTION") });
            _thumbnailEnd = new Piece(new List<Rec> { Of("ENDSEC") });
            PutBefore(_starts.Length - 1, _thumbnailAdded);
            PutBefore(_starts.Length - 1, _thumbnailEnd);
            _editCount++;
        }

        /// <summary>
        /// The handles of the <c>DICTIONARY</c> records in the OBJECTS section that contain an <c>ACAD_MLATT</c> entry
        /// (multiline attribute round-trip from R2000 to R2013); empty on drawings that hold none.
        /// </summary>
        internal List<string> AcadMlattDictionaryHandles()
        {
            var found = new List<string>();

            foreach (Section section in _sections)
            {
                if (section.Name != "OBJECTS")
                {
                    continue;
                }

                foreach (Rec record in Current(section.First, section.Last + 1))
                {
                    if (record.Type != "DICTIONARY")
                    {
                        continue;
                    }

                    bool hasEntry = false;
                    EachGroup(record, (code, start, end) =>
                    {
                        if (
                            !hasEntry
                            && code == 3
                            && Text(record, start, end).Trim() == DxfVersionConverter.MTextAttributeEntry
                        )
                        {
                            hasEntry = true;
                        }
                    });

                    if (hasEntry && HandleOf(record, out ulong handle) && handle != 0)
                    {
                        found.Add(handle.ToString("X", CultureInfo.InvariantCulture));
                    }
                }
            }

            return found;
        }

        /// <summary>
        /// Whether what a copy takes of this drawing has what came with R2004: a true colour, colour book or transparency of
        /// an entity (420, 430, 440), of a table's cells or of a multiline style, or a gradient fill (450 of 1). Read without
        /// making an item of any record. Kept while the file is not changed: a copy of one line out of 100,000 asked anew took
        /// 21 ms each time.
        /// </summary>
        internal bool HoldsColoursOfR2004()
        {
            if (_holdsColoursOfR2004 is KeyValuePair<int, bool> kept && kept.Key == EditCount)
            {
                return kept.Value;
            }

            bool holds =
                RecordsOfType(IsEntitySection, t => true).Any(HasColourOfR2004)
                || RecordsOfType(n => n == "OBJECTS", t => t == "MLINESTYLE").Any(r => HasGroupCode(r, 420));
            _holdsColoursOfR2004 = new KeyValuePair<int, bool>(EditCount, holds);
            return holds;
        }

        private KeyValuePair<int, bool>? _holdsColoursOfR2004;

        /// <summary>
        /// Whether a TEXT, ATTRIB or ATTDEF is one AutoCAD 2021 works out on opening a DXF and takes as it stands from a DWG:
        /// justified about a second point (not fitted or aligned) with one point for both, as some programs write a DXF, or
        /// fitted or aligned with another angle than its points'.
        /// </summary>
        internal bool HoldsTextsToWorkOut() =>
            RecordsOfType(IsEntitySection, t => t == "TEXT" || t == "ATTRIB" || t == "ATTDEF").Any(IsToWorkOut);

        private bool IsToWorkOut(Rec record)
        {
            var walk = new GroupWalk(record);
            int verticalCode = record.Type == "TEXT" ? 73 : 74;
            int horizontal = 0;
            int vertical = 0;
            int mirrored = 0;
            double angle = 0.0;
            var at = new double[6];
            bool second = false;

            while (walk.Next(out int code, out int start, out int end))
            {
                // An attribute's embedded words and extended data give points of their own.
                if (code == 101 || code == 1001)
                {
                    break;
                }

                int point = code == 10 || code == 20 || code == 30 ? code / 10 - 1 : -1;
                point = code == 11 || code == 21 || code == 31 ? (code - 1) / 10 + 2 : point;

                if (point >= 0)
                {
                    Numbers.TryRead(Text(record, start, end).Trim(), out at[point]);
                    second |= code == 11;
                }
                else if (code == 72 || code == verticalCode)
                {
                    Numbers.TryRead(Text(record, start, end).Trim(), out double value);
                    horizontal = code == 72 ? (int)value : horizontal;
                    vertical = code == 72 ? vertical : (int)value;
                }
                else if (code == 50 || code == 71)
                {
                    Numbers.TryRead(Text(record, start, end).Trim(), out double value);
                    angle = code == 50 ? value : angle;
                    mirrored = code == 71 ? (int)value & 2 : mirrored;
                }
            }

            if (horizontal == 3 || horizontal == 5)
            {
                // Its angle may be off; one of a vertical style, a quarter turn on, is looked at again by the text itself.
                double along = DxfOcsTransform.Degrees(Math.Atan2(at[4] - at[1], at[3] - at[0]));
                return second
                    && !(Math.Abs(Math.IEEERemainder(along + (mirrored == 0 ? 0.0 : 180.0) - angle, 360.0)) <= 1E-9);
            }

            return second
                && (horizontal != 0 || vertical != 0)
                && new GeoPoint3(at[0], at[1], at[2]).DistanceTo(new GeoPoint3(at[3], at[4], at[5]))
                    <= Tolerance.Default.EqualPoint;
        }

        private bool HasColourOfR2004(Rec record)
        {
            var walk = new GroupWalk(record);
            bool table = record.Type == "ACAD_TABLE";

            while (walk.Next(out int code, out int start, out int end))
            {
                // Extended data holds no colour of the entity's own.
                if (code == 1001)
                {
                    return false;
                }

                if (
                    code == 420
                    || code == 430
                    || code == 440
                    || (table && DxfTable.IsColourGroup(code))
                    || (code == 450 && record.Type == "HATCH" && Text(record, start, end).Trim() == "1")
                )
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Whether any <c>ATTDEF</c> or <c>ATTRIB</c> in BLOCKS or ENTITIES currently carries an inline embedded MTEXT (group 101).</summary>
        // Whether a HATCH has the groups of a gradient, read without making an item of any record.
        internal bool HasGradient() => RecordsOfType(IsEntitySection, t => t == "HATCH").Any(r => HasGroupCode(r, 450));

        // Asked before each save to a version that lacks it, each step of an undo list among them, so the records as read are
        // looked into once, the bytes read never changing, and after that only those written anew: a step of 200 000 lines
        // took 1.1 ms here for 0.4 ms of its own.
        internal bool HasEmbeddedMTextAttribute()
        {
            EndBulkPlace();
            _readWithMText = _readWithMText ?? ReadWithEmbeddedMText();

            foreach (Section section in _sections)
            {
                if (!IsEntitySection(section.Name))
                {
                    continue;
                }

                foreach (int i in _readWithMText)
                {
                    if (i >= section.First && i <= section.Last && _slots?[i] == null)
                    {
                        return true;
                    }
                }

                for (int i = section.First; _slots != null && i <= section.Last; i++)
                {
                    List<Piece> slot = _slots[i];

                    for (int p = 0; slot != null && p < slot.Count; p++)
                    {
                        foreach (Rec record in slot[p].Records)
                        {
                            if (HasEmbeddedMText(record))
                            {
                                return true;
                            }
                        }
                    }
                }
            }

            return false;
        }

        private int[] _readWithMText;

        // The records as read that hold an embedded MTEXT, of every section.
        private int[] ReadWithEmbeddedMText()
        {
            var found = new List<int>();

            for (int i = 0; i < _types.Length; i++)
            {
                if (HasEmbeddedMText(Original(i)))
                {
                    found.Add(i);
                }
            }

            return found.ToArray();
        }

        private static bool HasEmbeddedMText(Rec record) =>
            DxfVersionConverter.IsMTextAttributeEntity(record.Type)
            && HasGroupCode(record, DxfVersionConverter.EmbeddedMTextGroupCode);

        /// <summary>
        /// The handle and the type of each 3DSOLID, BODY and REGION in BLOCKS and ENTITIES that holds no ACIS data: no line of
        /// its solid (1) and nothing of the data store (290), as an <c>entmake</c> of the marker alone makes one. Before R2013,
        /// which has no data store, the head of the modeler's data with no body is none either, where the version
        /// <paramref name="written"/> (0: the file's own) is as old.
        /// AutoCAD 2021 throws away a DXF holding such a record, and leaves off its own of R2000 or R2010 where it comes to one.
        /// </summary>
        internal List<KeyValuePair<string, string>> ModelersWithoutData(int written = 0)
        {
            var found = new List<KeyValuePair<string, string>>();

            foreach (Rec record in RecordsOfType(IsEntitySection, t => t == "3DSOLID" || t == "BODY" || t == "REGION"))
            {
                string handle = null;
                bool modeler = false;
                bool data = false;
                // The lines of the data where they are few enough to be a head alone: three of the header, the head of the
                // file and its end.
                var lines = new List<string>(6);
                string pieces = string.Empty;
                var walk = new GroupWalk(record);

                while (walk.Next(out int code, out int start, out int end))
                {
                    if (code == 5 && handle == null)
                    {
                        handle = Text(record, start, end).Trim();
                    }
                    else if (code == 100 && Text(record, start, end).Trim() == "AcDbModelerGeometry")
                    {
                        modeler = true;
                    }
                    else if (modeler && code == 290)
                    {
                        data = true;
                        break;
                    }
                    else if (modeler && code == 3)
                    {
                        pieces += Text(record, start, end);
                    }
                    else if (modeler && code == 1)
                    {
                        lines.Add(pieces + Text(record, start, end));
                        pieces = string.Empty;

                        if (lines.Count > 5)
                        {
                            break;
                        }
                    }
                }

                // A head alone is the three lines of the header and no line past them but the head of the file and its end.
                bool head =
                    lines.Count >= 4
                    && lines.Count <= 5
                    && lines
                        .Skip(3)
                        .Select(DxfUnknownEntity.Plain)
                        .All(l =>
                            l.StartsWith("asmheader ", StringComparison.Ordinal)
                            || l.StartsWith("End-of-", StringComparison.Ordinal)
                        );
                // The file's version is asked for only here, as finding it reads the whole file.
                data = data || (lines.Count > 0 && !(head && (written > 0 ? written < 1027 : !Supports(1027))));

                if (modeler && !data && handle != null)
                {
                    found.Add(new KeyValuePair<string, string>(handle, record.Type));
                }
            }

            return found;
        }

        private static bool IsEntitySection(string name) => name == "BLOCKS" || name == "ENTITIES";

        // The records of the types asked for in the sections asked for, as they stand, in the order of the file.
        private IEnumerable<Rec> RecordsOfType(Func<string, bool> inSection, Func<string, bool> type)
        {
            EndBulkPlace();
            foreach (Section section in _sections)
            {
                if (!inSection(section.Name))
                {
                    continue;
                }

                for (int i = section.First; i <= section.Last; i++)
                {
                    List<Piece> slot = _slots?[i];

                    if (slot == null)
                    {
                        if (type(_types[i]))
                        {
                            yield return Original(i);
                        }

                        continue;
                    }

                    for (int p = 0; p < slot.Count; p++)
                    {
                        List<Rec> records = slot[p].Records;

                        for (int r = 0; r < records.Count; r++)
                        {
                            if (type(records[r].Type))
                            {
                                yield return records[r];
                            }
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Puts what was changed into the file before it is written. An R2018 file whose header names maintenance release 0
        /// and which holds a framed text names 174 instead: AutoCAD 2021 discards such a drawing of release 0, and opens one
        /// that names no release, 4, 20, 103 or 174. A file with no framed text keeps what it names.
        /// </summary>
        private void FlushToWrite()
        {
            Flush();

            if (!Supports(1032))
            {
                return;
            }

            IReadOnlyList<DxfTypedValue> named = HeaderOf("$ACADMAINTVER");

            if (named == null || named.Count != 1 || named[0].Value.Trim() != "0" || !HasFramedText())
            {
                return;
            }

            SetHeader("$ACADMAINTVER", new[] { new DxfTypedValue(named[0].TypeCode, "174") });
            Flush();
        }

        /// <summary>Whether an <c>MTEXT</c>, or the text of an attribute, in BLOCKS or ENTITIES has a text frame (90, bit 16).</summary>
        private bool HasFramedText() => AnyDrawnRecord(MayBeFramed, IsFramed);

        /// <summary>
        /// The border polylines the framed MTEXTs of the file name in their extended data (R2000 to R2013), each by the handle
        /// of its text; null where there is none. Read from the records, with no entity made.
        /// </summary>
        internal Dictionary<string, string> TextBorders()
        {
            Dictionary<string, string> named = null;
            AnyDrawnRecord(
                type => type == "MTEXT",
                record =>
                {
                    var walk = new GroupWalk(record);
                    string handle = null;
                    bool borders = false;

                    while (walk.Next(out int code, out int start, out int end))
                    {
                        if (code == 5 && handle == null)
                        {
                            handle = Text(record, start, end).Trim();
                        }
                        else if (code == 1000)
                        {
                            borders = Text(record, start, end).Trim() == "ACAD_MTEXT_TEXT_BORDERS_BEGIN";
                        }
                        else if (code == 1005 && borders && handle != null)
                        {
                            string border = Text(record, start, end).Trim();

                            if (border != "0")
                            {
                                named = named ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                                named[handle] = border;
                            }
                        }
                    }

                    return false;
                }
            );
            return named;
        }

        /// <summary>Whether <paramref name="found"/> says true of a record in BLOCKS or ENTITIES whose type <paramref name="wanted"/> takes.</summary>
        private bool AnyDrawnRecord(Func<string, bool> wanted, Func<Rec, bool> found)
        {
            EndBulkPlace();
            foreach (Section section in _sections)
            {
                if (section.Name != "BLOCKS" && section.Name != "ENTITIES")
                {
                    continue;
                }

                for (int i = section.First; i <= section.Last; i++)
                {
                    List<Piece> slot = _slots?[i];

                    if (slot == null)
                    {
                        if (wanted(_types[i]) && found(Original(i)))
                        {
                            return true;
                        }

                        continue;
                    }

                    for (int p = 0; p < slot.Count; p++)
                    {
                        List<Rec> records = slot[p].Records;

                        for (int r = 0; r < records.Count; r++)
                        {
                            if (wanted(records[r].Type) && found(records[r]))
                            {
                                return true;
                            }
                        }
                    }
                }
            }

            return false;
        }

        private static bool MayBeFramed(string type) =>
            type == "MTEXT" || DxfVersionConverter.IsMTextAttributeEntity(type);

        private bool IsFramed(Rec record)
        {
            // An MTEXT's own groups come before its 101, an attribute's text after it.
            bool own = record.Type == "MTEXT";
            var walk = new GroupWalk(record);

            while (walk.Next(out int code, out int start, out int end))
            {
                if (code == 1001 || (own && code == DxfVersionConverter.EmbeddedMTextGroupCode))
                {
                    break;
                }

                if (code == DxfVersionConverter.EmbeddedMTextGroupCode)
                {
                    own = true;
                }
                else if (own && code == 90 && int.TryParse(Text(record, start, end), out int fill) && (fill & 16) != 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasGroupCode(Rec record, int targetCode)
        {
            var walk = new GroupWalk(record);

            while (walk.Next(out int code, out _, out _))
            {
                if (code == targetCode)
                {
                    return true;
                }
            }

            return false;
        }

        #endregion
    }
}
