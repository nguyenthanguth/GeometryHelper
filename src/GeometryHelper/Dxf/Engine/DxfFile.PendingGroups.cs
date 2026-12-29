using System;
using System.Collections.Generic;
using System.Globalization;

namespace GeometryHelper.Dxf
{
    internal sealed partial class DxfFile
    {
        // The long lists of handles of objects, kept apart from their records while they are changed one handle at a time: the
        // list of actions of a drawing's network, and the reactors of a constraint parameter, each of which names every
        // anonymous block of the block. Written whole at each set, 4 000 sets took 34 s; kept apart, a set costs its own
        // handles, and the record is made once, when it is next read or saved, byte for byte as the writing at each set made it.

        /// <summary>The fewest handles a list has for it to be kept apart: a shorter one is written anew as it always was.</summary>
        private const int LongList = 32;

        /// <summary>The lists kept of the objects, to be taken up again where a record has not been written since it was made of them.</summary>
        private Dictionary<DxfItem, PendingGroups> _lists;

        /// <summary>One group of a record kept apart from it, or one handle of a list: its bytes, two lines and their ends.</summary>
        private byte[] GroupBytes(int code, string value)
        {
            var b = new Builder(this);
            b.Group(code, value);
            Rec made = b.Done(null);
            var bytes = new byte[made.End - made.Start];
            Buffer.BlockCopy(made.Bytes, made.Start, bytes, 0, bytes.Length);
            return bytes;
        }

        /// <summary>A count of a record, written anew where it changes.</summary>
        internal sealed class PendingCount
        {
            internal int Value;
            internal byte[] Bytes;
        }

        /// <summary>A list of handles of a record, one group each, in their order.</summary>
        internal sealed class PendingList
        {
            private readonly LinkedList<KeyValuePair<string, byte[]>> _entries =
                new LinkedList<KeyValuePair<string, byte[]>>();

            private readonly Dictionary<string, List<LinkedListNode<KeyValuePair<string, byte[]>>>> _at =
                new Dictionary<string, List<LinkedListNode<KeyValuePair<string, byte[]>>>>(
                    StringComparer.OrdinalIgnoreCase
                );

            private readonly Func<string, string> _key;

            /// <summary>A list whose handles are told apart by the key given of each.</summary>
            internal PendingList(Func<string, string> key)
            {
                _key = key;
            }

            internal int Count => _entries.Count;

            internal int Length { get; private set; }

            internal IEnumerable<KeyValuePair<string, byte[]>> Entries => _entries;

            /// <summary>How many times a handle stands in the list.</summary>
            internal int Named(string handle) =>
                _at.TryGetValue(_key(handle), out List<LinkedListNode<KeyValuePair<string, byte[]>>> nodes)
                    ? nodes.Count
                    : 0;

            internal void Add(string handle, byte[] bytes)
            {
                string key = _key(handle);

                if (!_at.TryGetValue(key, out List<LinkedListNode<KeyValuePair<string, byte[]>>> nodes))
                {
                    _at[key] = nodes = new List<LinkedListNode<KeyValuePair<string, byte[]>>>(1);
                }

                nodes.Add(_entries.AddLast(new KeyValuePair<string, byte[]>(key, bytes)));
                Length += bytes.Length;
            }

            /// <summary>Takes out the first place a handle stands at, or each; false where it stands nowhere.</summary>
            internal bool Remove(string handle, bool each)
            {
                string key = _key(handle);

                if (!_at.TryGetValue(key, out List<LinkedListNode<KeyValuePair<string, byte[]>>> nodes))
                {
                    return false;
                }

                for (int i = each ? nodes.Count - 1 : 0; i >= 0; i--)
                {
                    Length -= nodes[i].Value.Value.Length;
                    _entries.Remove(nodes[i]);
                    nodes.RemoveAt(i);
                }

                if (nodes.Count == 0)
                {
                    _at.Remove(key);
                }

                return true;
            }
        }

        /// <summary>
        /// A record as bytes that stay, counts and lists of handles, put together when it is next read: see
        /// <see cref="LongReactorsOf"/> and <see cref="NetworkListOf"/>.
        /// </summary>
        internal sealed class PendingGroups : PendingRecord
        {
            // Each part: a byte[] that stays, a PendingCount or a PendingList.
            private readonly List<object> _parts;
            private readonly Rec _bare;

            internal PendingGroups(Rec record, List<object> parts, PendingList[] lists, PendingCount[] counts)
            {
                _parts = parts;
                Lists = lists;
                Counts = counts;
                _bare = Made(record.Type, false);
                Settled = record;
            }

            /// <summary>The lists: the reactors, or the actions of a network and those it has still to evaluate.</summary>
            internal PendingList[] Lists { get; }

            /// <summary>The counts of a network: its status, its next index, how many actions and how many to evaluate.</summary>
            internal PendingCount[] Counts { get; }

            /// <summary>The record last made of the parts, or the one they were read from.</summary>
            internal Rec Settled { get; private set; }

            /// <summary>Whether the parts are the reactors of a record, the rest of which stays.</summary>
            internal bool OfReactors => Counts == null;

            /// <summary>The record with its lists left out.</summary>
            internal override Rec Base => _bare;

            /// <inheritdoc/>
            internal override Rec Settle(Rec record) => Settled = Made(record.Type, true);

            private Rec Made(string type, bool listed)
            {
                int length = 0;

                foreach (object part in _parts)
                {
                    length +=
                        part is byte[] fixedBytes ? fixedBytes.Length
                        : part is PendingCount count ? count.Bytes.Length
                        : listed ? ((PendingList)part).Length
                        : 0;
                }

                var bytes = new byte[length];
                int at = 0;

                void Put(byte[] from)
                {
                    Buffer.BlockCopy(from, 0, bytes, at, from.Length);
                    at += from.Length;
                }

                foreach (object part in _parts)
                {
                    if (part is PendingList list)
                    {
                        if (listed)
                        {
                            foreach (KeyValuePair<string, byte[]> entry in list.Entries)
                            {
                                Put(entry.Value);
                            }
                        }
                    }
                    else
                    {
                        Put(part is PendingCount count ? count.Bytes : (byte[])part);
                    }
                }

                return new Rec(bytes, 0, bytes.Length, type);
            }
        }

        /// <summary>
        /// The lists kept of an object, those it has pending or those made of its record as it stands; null where it has none
        /// made. <paramref name="kept"/> says whether a list may be made of it: it is an object, its records its own.
        /// </summary>
        private PendingGroups ListsOf(DxfItem item, out bool kept)
        {
            kept = false;

            if (item.Parent != null || item.Piece == null || item.IsRemoved || item.PendingRecords != null)
            {
                return null;
            }

            if (item.Piece.Pending is PendingGroups pending)
            {
                kept = true;
                return pending;
            }

            if (item.Piece.Pending != null || item.Space != null || !IsObject(item))
            {
                return null;
            }

            kept = true;
            return
                _lists != null
                && _lists.TryGetValue(item, out PendingGroups made)
                && ReferenceEquals(made.Settled.Bytes, item.Piece.Records[0].Bytes)
                ? made
                : null;
        }

        /// <summary>Leaves the record of an object to be made of its lists when it is next read, and sees to what its writing would.</summary>
        internal void ListsChanged(DxfItem item, PendingGroups lists)
        {
            if (KeepsTableNames)
            {
                TableWritten(lists.Base, null);
                _objects = null;
            }

            item.Piece.Defer(lists);
            UsageChanged();
            _editCount++;
        }

        /// <summary>
        /// The groups of an entity for a reader of its subclasses: all of them, but that the reactors kept apart are left out,
        /// so that they are not read, nor put into the record, for each of the thousands of sets that change them.
        /// </summary>
        internal IReadOnlyList<DxfTypedValue> SubclassGroupsOf(DxfItem item)
        {
            if (item.Parent != null || !(item.Piece?.Pending is PendingGroups pending) || !pending.OfReactors)
            {
                return GroupsOf(item);
            }

            var groups = new List<DxfTypedValue>();
            Rec record = pending.Base;
            EachGroup(record, (code, start, end) => groups.Add(DxfTypedValue.Read(code, Text(record, start, end))));
            return groups.AsReadOnly();
        }

        /// <summary>
        /// The reactors of an object with a long list of them, kept apart from its record: null where it is written as ever,
        /// which a short list, one the change would empty or one not written as this library writes it is.
        /// </summary>
        private PendingGroups LongReactorsOf(DxfItem item)
        {
            PendingGroups made = ListsOf(item, out bool kept);

            if (made != null)
            {
                return made.OfReactors ? made : null;
            }

            if (!kept || item.Piece.Records.Count != 1)
            {
                return null;
            }

            Rec head = item.Piece.Records[0];
            List<Pair> pairs = PairsOf(head);
            int data = DataAt(head, pairs);
            int open = -1;
            int close = -1;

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
            }

            if (open < 0 || close - open - 1 < LongList)
            {
                return null;
            }

            var list = new PendingList(handle => handle.Trim());

            for (int i = open + 1; i < close; i++)
            {
                if (pairs[i].Code != 330)
                {
                    return null;
                }

                var bytes = new byte[pairs[i].End - pairs[i].Start];
                Buffer.BlockCopy(head.Bytes, pairs[i].Start, bytes, 0, bytes.Length);
                list.Add(Text(head, pairs[i]).Trim(), bytes);
            }

            var parts = new List<object>
            {
                Slice(head, head.Start, pairs[open].End),
                list,
                Slice(head, pairs[close].Start, head.End),
            };

            made = new PendingGroups(head, parts, new[] { list }, null);
            Keep(item, made);
            return made;
        }

        private static byte[] Slice(Rec record, int start, int end)
        {
            var bytes = new byte[end - start];
            Buffer.BlockCopy(record.Bytes, start, bytes, 0, bytes.Length);
            return bytes;
        }

        private void Keep(DxfItem item, PendingGroups lists)
        {
            if (_lists == null)
            {
                _lists = new Dictionary<DxfItem, PendingGroups>();
            }

            _lists[item] = lists;
        }

        /// <summary>
        /// The list of actions of a network and that of those it has still to evaluate, kept apart from its record with their
        /// counts, where the list is long: null where the network is written as ever. The counts are the status of the action,
        /// the next index, the number of actions and the number to evaluate, the lists the actions and those to evaluate. Each
        /// group from the next index on is to be written as this library writes it, since taking out a handle moves the groups
        /// that follow, which are then written anew.
        /// </summary>
        internal PendingGroups NetworkListOf(DxfItem network)
        {
            PendingGroups made = ListsOf(network, out bool kept);

            if (made != null)
            {
                return made.OfReactors ? null : made;
            }

            if (!kept || network.Piece.Records.Count != 1)
            {
                return null;
            }

            Rec head = network.Piece.Records[0];
            List<Pair> pairs = PairsOf(head);
            int data = DataAt(head, pairs);
            int action = -1;
            int at = -1;

            for (int i = 1; i < data; i++)
            {
                if (pairs[i].Code == 999)
                {
                    return null;
                }

                if (pairs[i].Code == 100)
                {
                    string marker = Text(head, pairs[i]).Trim();
                    action = action < 0 && marker == "AcDbAssocAction" ? i + 1 : action;
                    at = at < 0 && marker == "AcDbAssocNetwork" ? i + 1 : at;
                }
            }

            bool Count(int i, out int value)
            {
                value = 0;
                return i < data
                    && pairs[i].Code == 90
                    && int.TryParse(
                        Text(head, pairs[i]).Trim(),
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out value
                    )
                    && value >= 0;
            }

            if (
                action < 0
                || at < 0
                || action + 1 >= at
                || !Count(action + 1, out int status)
                || !Count(at + 1, out int next)
                || !Count(at + 2, out int count)
                || count < LongList
                || !Count(at + 3 + count, out int pending)
                || at + 4 + count + pending > data
            )
            {
                return null;
            }

            var actions = new PendingList(DxfDatabase.HandleKey);
            var waiting = new PendingList(DxfDatabase.HandleKey);

            for (int i = at + 1; i < data; i++)
            {
                string value = Text(head, pairs[i]);
                byte[] normal = GroupBytes(pairs[i].Code, value);

                if (normal.Length != pairs[i].End - pairs[i].Start)
                {
                    return null;
                }

                for (int k = 0; k < normal.Length; k++)
                {
                    if (head.Bytes[pairs[i].Start + k] != normal[k])
                    {
                        return null;
                    }
                }

                if (i >= at + 3 && i < at + 3 + count)
                {
                    actions.Add(value.Trim(), normal);
                }
                else if (i >= at + 4 + count && i < at + 4 + count + pending)
                {
                    waiting.Add(value.Trim(), normal);
                }
            }

            PendingCount Counted(int i, int value) =>
                new PendingCount { Value = value, Bytes = Slice(head, pairs[i].Start, pairs[i].End) };

            var counts = new[]
            {
                Counted(action + 1, status),
                Counted(at + 1, next),
                Counted(at + 2, count),
                Counted(at + 3 + count, pending),
            };
            var parts = new List<object>
            {
                Slice(head, head.Start, pairs[action + 1].Start),
                counts[0],
                Slice(head, pairs[action + 1].End, pairs[at + 1].Start),
                counts[1],
                counts[2],
                actions,
                counts[3],
                waiting,
                Slice(head, pairs[at + 3 + count + pending].End, head.End),
            };

            made = new PendingGroups(head, parts, new[] { actions, waiting }, counts);
            Keep(network, made);
            return made;
        }

        /// <summary>Gives a count of a network the value given, written as this library writes a whole number.</summary>
        internal void SetCount(PendingCount count, int value) =>
            SetCount(count, value, value.ToString(CultureInfo.InvariantCulture));

        /// <summary>Gives a count of a network the value given, in the letters given of it.</summary>
        internal void SetCount(PendingCount count, int value, string text)
        {
            count.Value = value;
            count.Bytes = GroupBytes(90, text);
        }

        /// <summary>
        /// The first record of an entity for its handle and look: that of an object whose lists are kept apart without them, and
        /// that of a table whose cells are kept apart as it stood before them, which write neither.
        /// </summary>
        private Rec ObjectHead(DxfItem item) =>
            item.Parent == null
            && item.Piece?.Pending is PendingRecord pending
            && (
                pending is PendingGroups
                || pending is PendingSortents
                || pending is PendingCells
                || pending is PendingSat
            )
                ? pending.Base
                : HeadOf(item);

        /// <summary>Adds a handle at the end of a list of a network, as a group 330.</summary>
        internal void AddHandle(PendingList list, string handle) => list.Add(handle, GroupBytes(330, handle));
    }
}
