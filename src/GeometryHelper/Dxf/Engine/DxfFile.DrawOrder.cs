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

        /// <summary>The draw orders kept of the tables written, by the table: see <see cref="DxfDrawOrderTable"/>.</summary>
        private Dictionary<DxfItem, SortentsOrder> _drawOrders;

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
        /// The order of the entities of a block as its table was last written: the entities, the back first, and the sort handle of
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

            /// <summary>Whether an entity taken out of the order since the table was written may still be listed in its record.</summary>
            internal bool ListsGone;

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

            internal PendingSortents(DxfFile file, SortentsOrder order, byte[] head, byte[] tail, Rec record)
            {
                _style = file.Style;
                _record = record;
                Order = order;
                Head = head;
                Tail = tail;
            }

            internal SortentsOrder Order { get; }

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
                SortentsEntry[] entries = Order.Entries;
                ulong[] keys = Order.Keys;
                int count = Order.Count;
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

            if (!table.IsRemoved && table.Piece != null && table.PendingRecords == null)
            {
                PendingRecord pending = table.Piece.Pending;

                if (pending != null ? ReferenceEquals(pending, order.Written) : Stands(order, table.Piece.Records[0]))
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
        /// Keeps the order a table was just written in, for the moves to come; nothing is kept where the record is not the groups
        /// before the pairs, the pairs of the order as they would be made of it, and the groups after them.
        /// </summary>
        internal void KeepDrawOrder(DxfItem table, SortentsOrder order, IReadOnlyList<int> codes)
        {
            _drawOrders?.Remove(table);

            if (table.Parent != null || table.Piece == null || table.PendingRecords != null || table.Piece.Count != 1)
            {
                return;
            }

            Rec record = table.Piece.Records[0];
            List<Pair> pairs = PairsOfSized(record, 2 * order.Count);
            int data = DataAt(record, pairs);
            int body = BodyAt(record, pairs, data);
            int put = -1;

            for (int i = body >= 0 ? body + 1 : 1; i < data && put < 0; i++)
            {
                if (pairs[i].Code == 331)
                {
                    put = i;
                }
            }

            // A table that lists nothing has its pairs put where the order of its groups says.
            if (put < 0)
            {
                put = OwnPlaceOf(record, pairs, 331, codes);
            }

            int head = put < pairs.Count ? pairs[put].Start - record.Start : record.End - record.Start;
            var none = new PendingSortents(this, order, Array.Empty<byte>(), Array.Empty<byte>(), record);
            byte[] listed = none.Bytes();
            int tail = record.End - record.Start - head - listed.Length;

            if (tail < 0 || !Matches(record, head, listed))
            {
                return;
            }

            var before = new byte[head];
            var after = new byte[tail];
            Buffer.BlockCopy(record.Bytes, record.Start, before, 0, head);
            Buffer.BlockCopy(record.Bytes, record.End - tail, after, 0, tail);
            order.Written = new PendingSortents(this, order, before, after, record);
            order.Written.Keep(record);

            if (_drawOrders == null)
            {
                _drawOrders = new Dictionary<DxfItem, SortentsOrder>();
            }

            _drawOrders[table] = order;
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
            order.ListsGone = false;

            if (KeepsTableNames)
            {
                TableWritten(was.Base, null);
                _objects = null;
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
