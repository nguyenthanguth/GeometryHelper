using System;
using System.Collections.Generic;
using System.Globalization;

namespace GeometryHelper.Dxf
{
    internal sealed partial class DxfFile
    {
        // A draw order table whose entities are moved lists every entity between a moved one's old place and its new one, half
        // of 100 000 where a piece is put over a line in the middle. Read and written whole at each move, one move took 120 ms on
        // .NET 10 and 220 ms on .NET Framework: the order is kept as it stands instead, and the record is made of it once, when
        // it is next read or saved, byte for byte as the writing at each move made it.

        /// <summary>The draw orders kept of the tables read or moved, by the table: see <see cref="DxfDrawOrderTable"/>.</summary>
        private Dictionary<DxfItem, SortentsOrder> _drawOrders;

        /// <summary>
        /// Held while an order kept is found, brought up to its block and listed: a read does that, and the drawing is read
        /// by several threads while it is left as it is. A record's own lock is taken inside it, never the other way round.
        /// </summary>
        internal object DrawOrdersLock { get; } = new object();

        /// <summary>
        /// One entity of an order kept: its item, its handle as a number, and as it is written where that is not the number in
        /// hexadecimal (else null, so that the record is made of the numbers, with no string reached for each entity).
        /// </summary>
        internal struct SortentsEntry
        {
            internal DxfItem Item;
            internal string Handle;
            internal ulong Own;
        }

        /// <summary>
        /// The order of the entities of a block as its table gives it: the entities, the back first, and the sort handle of
        /// each place, ascending, so that the table lists every entity whose sort handle is not its own. A move changes the
        /// entities where they are and leaves the sort handles as they stand.
        /// </summary>
        internal sealed class SortentsOrder
        {
            /// <summary>The space of the block, and its version when the entities were last matched with it.</summary>
            internal DxfSpace Space;
            internal int Version;

            internal SortentsEntry[] Entries;
            internal ulong[] Keys;
            internal int Count;

            /// <summary>The greatest handle an entity of the order has had: one above it is an entity added since.</summary>
            internal ulong Top;

            /// <summary>Whether the record may not be what the order writes: it lists an entity since taken out, or in another order.</summary>
            internal bool RecordDiffers;

            /// <summary>The record as last made or to be made.</summary>
            internal PendingSortents Written;
        }

        /// <summary>
        /// The record of a draw order table still to be made of the order kept: the groups before the pairs, a pair for each
        /// entity whose sort handle is not its own, and the groups after them.
        /// </summary>
        internal sealed class PendingSortents : PendingRecord
        {
            private readonly Rec _record;
            private readonly Writing _style;

            // The order as it stood when the record was left to be made: entities a read finds added later go on past the
            // count, into larger arrays where these are full.
            private readonly SortentsEntry[] _entries;
            private readonly ulong[] _keys;
            private readonly int _count;

            internal PendingSortents(DxfFile file, SortentsOrder order, byte[] head, byte[] tail, Rec record)
            {
                _style = file.Style;
                _record = record;
                _entries = order.Entries;
                _keys = order.Keys;
                _count = order.Count;
                Head = head;
                Tail = tail;
            }

            internal byte[] Head { get; }

            internal byte[] Tail { get; }

            /// <summary>The record made, once it has been; <see cref="IsMade"/> says whether.</summary>
            internal Rec Made { get; private set; }

            internal bool IsMade => Made.Bytes != null;

            /// <summary>A record already as the order stands, nothing left to be made.</summary>
            internal void Keep(Rec record) => Made = record;

            /// <inheritdoc/>
            internal override Rec Base => _record;

            /// <inheritdoc/>
            internal override Rec Settle(Rec record)
            {
                byte[] bytes = Bytes();
                Made = new Rec(bytes, 0, bytes.Length, _record.Type);
                return Made;
            }

            /// <summary>The bytes of the record the order makes.</summary>
            internal byte[] Bytes()
            {
                byte[] end = _style.LineEnd;
                byte[] entity = Builder.CodeLine(331, _style.Padded);
                byte[] sort = Builder.CodeLine(5, _style.Padded);
                SortentsEntry[] entries = _entries;
                ulong[] keys = _keys;
                int count = _count;
                int each = entity.Length + sort.Length + 4 * end.Length;
                int length = Head.Length + Tail.Length;

                for (int i = 0; i < count; i++)
                {
                    if (entries[i].Own != keys[i])
                    {
                        length += each + (entries[i].Handle?.Length ?? Digits(entries[i].Own)) + Digits(keys[i]);
                    }
                }

                // What stands before the entity's handle, and between it and the sort handle.
                byte[] before = Join(entity, end);
                byte[] between = Join(end, sort, end);
                var bytes = new byte[length];
                Buffer.BlockCopy(Head, 0, bytes, 0, Head.Length);
                int at = Head.Length;

                for (int i = 0; i < count; i++)
                {
                    ulong key = keys[i];
                    ulong own = entries[i].Own;

                    if (own == key)
                    {
                        continue;
                    }

                    for (int k = 0; k < before.Length; k++)
                    {
                        bytes[at++] = before[k];
                    }

                    string written = entries[i].Handle;

                    if (written == null)
                    {
                        at = Hex(bytes, at, own);
                    }
                    else
                    {
                        foreach (char c in written)
                        {
                            bytes[at++] = (byte)c;
                        }
                    }

                    for (int k = 0; k < between.Length; k++)
                    {
                        bytes[at++] = between[k];
                    }

                    at = Hex(bytes, at, key);

                    for (int k = 0; k < end.Length; k++)
                    {
                        bytes[at++] = end[k];
                    }
                }

                Buffer.BlockCopy(Tail, 0, bytes, at, Tail.Length);
                return bytes;
            }

            private static byte[] Join(params byte[][] parts)
            {
                var all = new List<byte>();

                foreach (byte[] part in parts)
                {
                    all.AddRange(part);
                }

                return all.ToArray();
            }

            // Writes a number in hexadecimal as ToString("X") does, and returns where it ends.
            private static int Hex(byte[] bytes, int at, ulong value)
            {
                int end = at + Digits(value);

                for (int d = end - 1; d >= at; d--)
                {
                    int nibble = (int)(value & 15);
                    bytes[d] = (byte)(nibble < 10 ? '0' + nibble : 'A' + nibble - 10);
                    value >>= 4;
                }

                return end;
            }

            private static int Digits(ulong value)
            {
                int digits = 1;

                while ((value >>= 4) != 0)
                {
                    digits++;
                }

                return digits;
            }
        }

        /// <summary>The handle as an order keeps it: null where the number in hexadecimal writes it.</summary>
        internal static string AsKept(string handle, ulong own) =>
            handle == own.ToString("X", CultureInfo.InvariantCulture) ? null : handle;

        /// <summary>The order kept of a table; null where there is none, or where its record was written by another since.</summary>
        internal SortentsOrder DrawOrderOf(DxfItem table)
        {
            if (_drawOrders == null || !_drawOrders.TryGetValue(table, out SortentsOrder order))
            {
                return null;
            }

            if (!table.IsRemoved && table.PendingRecords == null)
            {
                // A table of an opened file has no piece until it is written: its record is the file's own.
                PendingRecord pending = table.Piece?.Pending;

                if (pending != null ? ReferenceEquals(pending, order.Written) : Stands(order, RecordAt(table, 0)))
                {
                    return order;
                }
            }

            _drawOrders.Remove(table);
            return null;
        }

        private static bool Stands(SortentsOrder order, Rec record) =>
            order.Written.IsMade && Same(order.Written.Made, record);

        private static bool Same(Rec a, Rec b) =>
            ReferenceEquals(a.Bytes, b.Bytes) && a.Start == b.Start && a.End == b.End;

        /// <summary>
        /// Reads the order of a table from its record and keeps it: each entity of the block has the sort handle the record
        /// lists for it, or its own. Nothing is kept, and null given, where the pairs of the record do not stand in one run, two
        /// entities share a sort handle, one lies above every entity's handle, or an entity has no handle.
        /// </summary>
        internal SortentsOrder ReadDrawOrder(DxfItem table, DxfSpace space, DxfItem[] items, IReadOnlyList<int> codes)
        {
            _drawOrders?.Remove(table);

            if (table.Parent != null || table.IsRemoved || table.PendingRecords != null || RecordCount(table) != 1)
            {
                return null;
            }

            Rec record = RecordAt(table, 0);
            List<Pair> pairs = PairsOfSized(record, 2 * items.Length);
            int data = DataAt(record, pairs);
            int body = BodyAt(record, pairs, data);

            if (body < 0)
            {
                return null;
            }

            var sorts = new Dictionary<ulong, ulong>(items.Length);
            int put = -1;
            int until = -1;
            bool braced = false;

            for (int i = body + 1; i < data; i++)
            {
                int code = pairs[i].Code;

                if (code == 102)
                {
                    braced = Text(record, pairs[i]).Trim().StartsWith("{", StringComparison.Ordinal);
                    continue;
                }

                if (braced || (code != 331 && code != 5))
                {
                    continue;
                }

                if ((put >= 0 && i != until) || code != 331 || i + 1 >= data || pairs[i + 1].Code != 5)
                {
                    return null;
                }

                if (
                    TryHex(record.Bytes, pairs[i].ValueStart, pairs[i].ValueEnd, out ulong entity)
                    && TryHex(record.Bytes, pairs[i + 1].ValueStart, pairs[i + 1].ValueEnd, out ulong sort)
                )
                {
                    sorts[entity] = sort;
                }

                put = put < 0 ? i : put;
                until = i + 2;
                i++;
            }

            // A table that lists nothing has its pairs put where the order of its groups says.
            if (put < 0)
            {
                put = until = OwnPlaceOf(record, pairs, 331, codes);
            }

            int room = items.Length + items.Length / 8 + 16;
            var entries = new SortentsEntry[room];
            var keys = new ulong[room];
            ulong top = 0;

            for (int i = 0; i < items.Length; i++)
            {
                string handle = items[i].Handle;

                if (
                    items[i].IsRemoved
                    || !ulong.TryParse(
                        handle,
                        NumberStyles.AllowHexSpecifier,
                        CultureInfo.InvariantCulture,
                        out ulong own
                    )
                )
                {
                    return null;
                }

                entries[i] = new SortentsEntry
                {
                    Item = items[i],
                    Handle = AsKept(handle, own),
                    Own = own,
                };
                keys[i] = sorts.TryGetValue(own, out ulong sort) ? sort : own;
                top = Math.Max(top, own);
            }

            Array.Sort(keys, entries, 0, items.Length);

            for (int i = 1; i < items.Length; i++)
            {
                if (keys[i] == keys[i - 1])
                {
                    return null;
                }
            }

            // A sort handle above every entity's own, as a damaged table may give, would not stay below those added.
            if (items.Length > 0 && keys[items.Length - 1] > top)
            {
                return null;
            }

            var order = new SortentsOrder
            {
                Space = space,
                Version = space.Version,
                Entries = entries,
                Keys = keys,
                Count = items.Length,
                Top = top,
            };
            int from = put < pairs.Count ? pairs[put].Start : record.End;
            int to = until < pairs.Count ? pairs[until].Start : record.End;
            var before = new byte[from - record.Start];
            var after = new byte[record.End - to];
            Buffer.BlockCopy(record.Bytes, record.Start, before, 0, before.Length);
            Buffer.BlockCopy(record.Bytes, to, after, 0, after.Length);
            byte[] listed = new PendingSortents(this, order, Array.Empty<byte>(), Array.Empty<byte>(), record).Bytes();
            order.RecordDiffers = listed.Length != to - from || !Matches(record, before.Length, listed);
            order.Written = new PendingSortents(this, order, before, after, record);
            order.Written.Keep(record);

            if (_drawOrders == null)
            {
                _drawOrders = new Dictionary<DxfItem, SortentsOrder>();
            }

            _drawOrders[table] = order;
            return order;
        }

        private static bool Matches(Rec record, int from, byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                if (record.Bytes[record.Start + from + i] != bytes[i])
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Leaves the record of a table to be made of its order when it is next read, and sees to what its writing would; called
        /// with the lock of the record last to be made held, the order having been changed under it.
        /// </summary>
        internal void DrawOrderChanged(DxfItem table, SortentsOrder order)
        {
            PendingSortents was = order.Written;
            order.Written = new PendingSortents(this, order, was.Head, was.Tail, was.IsMade ? was.Made : was.Base);
            order.RecordDiffers = false;

            if (KeepsTableNames)
            {
                TableWritten(was.Base, null);
                _objects = null;
            }

            if (table.Piece == null)
            {
                SetRecords(table, RecordsOf(table));
            }

            table.Piece.Defer(order.Written);
            UsageChanged();
            _editCount++;
        }

        /// <summary>
        /// A table the cleaning wrote again, with what was erased taken out of it, goes on as the record of its order where only
        /// its pairs are others.
        /// </summary>
        private void FollowDrawOrder(Rec before, Rec after)
        {
            if (_drawOrders == null)
            {
                return;
            }

            foreach (SortentsOrder order in _drawOrders.Values)
            {
                PendingSortents was = order.Written;

                if (
                    Stands(order, before)
                    && after.End - after.Start >= was.Head.Length + was.Tail.Length
                    && Matches(after, 0, was.Head)
                    && Matches(after, after.End - after.Start - was.Tail.Length, was.Tail)
                )
                {
                    order.Written = new PendingSortents(this, order, was.Head, was.Tail, after);
                    order.Written.Keep(after);
                }
            }
        }

        /// <summary>Forgets the orders kept of the tables of a space, or all of them where none is named.</summary>
        internal void ForgetDrawOrders(DxfSpace space = null)
        {
            if (_drawOrders == null)
            {
                return;
            }

            if (space == null)
            {
                _drawOrders = null;
                return;
            }

            var gone = new List<DxfItem>();

            foreach (KeyValuePair<DxfItem, SortentsOrder> kept in _drawOrders)
            {
                if (kept.Value.Space == space)
                {
                    gone.Add(kept.Key);
                }
            }

            foreach (DxfItem table in gone)
            {
                _drawOrders.Remove(table);
            }
        }
    }
}
