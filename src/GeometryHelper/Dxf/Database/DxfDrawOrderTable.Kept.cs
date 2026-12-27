using System;
using System.Collections.Generic;
using System.Globalization;

namespace GeometryHelper.Dxf
{
    // The order kept of a table written, so that a move among 100 000 entities costs the entities it moves and those between
    // the two places, not the reading and the writing of the whole table: see DxfFile.DrawOrder.cs.
    public sealed partial class DxfDrawOrderTable
    {
        // As many entities as are sought one by one before a set of them is made.
        private const int Few = 4;

        private ArgumentException NotOfTheBlock() =>
            new ArgumentException(
                "An entity to reorder is null or not of the block " + (_block.Name ?? string.Empty) + ".",
                "entities"
            );

        private ArgumentException NotAgainst() =>
            new ArgumentException(
                "The entity to reorder against is not of the block "
                    + (_block.Name ?? string.Empty)
                    + ", or is among those moved.",
                "target"
            );

        /// <summary>The entities of an order kept, the back first, a new list.</summary>
        private static IReadOnlyList<DxfEntity> Listed(DxfFile.SortentsOrder order)
        {
            var entities = new DxfEntity[order.Count];

            for (int i = 0; i < entities.Length; i++)
            {
                entities[i] = DxfEntity.Of(order.Entries[i].Item);
            }

            return Array.AsReadOnly(entities);
        }

        /// <summary>
        /// The order kept of the table, brought up to the entities of the block: those erased since left out, those added since put
        /// on top, where they are drawn. Null where none is kept, or where the block changed in another way.
        /// </summary>
        private DxfFile.SortentsOrder Kept()
        {
            if (_block == null || Item == null || IsErased)
            {
                return null;
            }

            DxfFile.SortentsOrder order = Item.File.DrawOrderOf(Item);
            DxfSpace space = order == null ? null : _block.Space;

            if (space == null || space != order.Space)
            {
                return null;
            }

            if (space.Version == order.Version)
            {
                return order;
            }

            int count = space.Count;
            int kept = 0;

            while (kept < order.Count && Stays(order.Entries[kept].Item, space))
            {
                kept++;
            }

            if (kept < order.Count && !order.Written.IsMade)
            {
                // The record of the last move lists what is about to be taken out, which OOPS would bring back to it.
                _ = Item.Piece.Records;
            }

            for (int i = kept; i < order.Count; i++)
            {
                if (Stays(order.Entries[i].Item, space))
                {
                    order.Entries[kept] = order.Entries[i];
                    order.Keys[kept] = order.Keys[i];
                    kept++;
                }
                else
                {
                    order.ListsGone |= order.Entries[i].Own != order.Keys[i];
                }
            }

            order.Count = kept;

            // Added at the end of the block, each with a handle above every one before it, and so its own sort handle and the
            // last. A block changed in another way (entities brought back, moved in from another) does not add up.
            var added = new List<DxfFile.SortentsEntry>();

            for (int i = count - 1; i >= 0 && added.Count < count - kept; i--)
            {
                DxfItem item = space[i];
                string handle = item.Handle;

                if (
                    !TryHex(handle, out ulong own)
                    || own <= order.Top
                    || (item.Type == "MTEXT" && DxfBlockTableRecord.LinkedColumns(new[] { item }) != null)
                )
                {
                    break;
                }

                added.Add(
                    new DxfFile.SortentsEntry
                    {
                        Item = item,
                        Handle = DxfFile.AsKept(handle, own),
                        Own = own,
                    }
                );
            }

            if (kept + added.Count != count)
            {
                // The order is of no more use, and the record lists what stands: it is read again.
                order.Space = null;
                return null;
            }

            added.Sort((a, b) => a.Own.CompareTo(b.Own));

            if (count > order.Entries.Length)
            {
                int room = count + count / 8 + 16;
                Array.Resize(ref order.Entries, room);
                Array.Resize(ref order.Keys, room);
            }

            foreach (DxfFile.SortentsEntry entry in added)
            {
                order.Entries[order.Count] = entry;
                order.Keys[order.Count] = entry.Own;
                order.Top = entry.Own;
                order.Count++;
            }

            order.Version = space.Version;
            return order;
        }

        private static bool Stays(DxfItem item, DxfSpace space) => !item.IsRemoved && item.Space == space;

        /// <summary>Keeps the order just written, where the block's entities can be kept track of.</summary>
        private void Keep(DxfFile file, List<string> ordered, ulong[] keys)
        {
            DxfSpace space = _block.Space;

            // An entity kept unread has a place in the table and none in the block, a linked column a place in the block and
            // none of its own: neither is followed.
            if (space == null || space.Count != ordered.Count || file.UnreadEntityHandles(_block.Handle) != null)
            {
                return;
            }

            var items = new Dictionary<string, DxfItem>(ordered.Count, StringComparer.OrdinalIgnoreCase);

            foreach (DxfEntity entity in _block)
            {
                if (entity.Handle != null)
                {
                    items[DxfDatabase.HandleKey(entity.Handle)] = entity.Item;
                }
            }

            if (items.Count != ordered.Count)
            {
                return;
            }

            var order = new DxfFile.SortentsOrder
            {
                Space = space,
                Version = space.Version,
                Entries = new DxfFile.SortentsEntry[ordered.Count + ordered.Count / 8 + 16],
                Keys = new ulong[ordered.Count + ordered.Count / 8 + 16],
                Count = ordered.Count,
            };

            for (int i = 0; i < ordered.Count; i++)
            {
                if (
                    !TryHex(ordered[i], out ulong own)
                    || !items.TryGetValue(DxfDatabase.HandleKey(ordered[i]), out DxfItem item)
                    || (i > 0 && keys[i] <= keys[i - 1])
                )
                {
                    return;
                }

                order.Entries[i] = new DxfFile.SortentsEntry
                {
                    Item = item,
                    Handle = DxfFile.AsKept(ordered[i], own),
                    Own = own,
                };
                order.Keys[i] = keys[i];
                order.Top = Math.Max(order.Top, own);
            }

            // A sort handle above every entity's own, as a damaged table may give, would not stay below those added.
            if (ordered.Count > 0 && keys[ordered.Count - 1] > order.Top)
            {
                return;
            }

            file.KeepDrawOrder(Item, order, Order);
        }

        /// <summary>
        /// Moves entities in the order kept as <see cref="Reorder"/> moves them; false where nothing moves and the record still
        /// lists what was erased, which writing it anew takes out.
        /// </summary>
        private bool Move(
            DxfFile file,
            DxfFile.SortentsOrder order,
            IEnumerable<DxfEntity> entities,
            DxfEntity target,
            bool over
        )
        {
            var moving = new HashSet<DxfItem>();
            var few = new List<DxfItem>();

            foreach (DxfEntity entity in entities)
            {
                if (entity == null || entity.Item == null || entity.IsErased || !IsMine(entity.Item, order))
                {
                    throw NotOfTheBlock();
                }

                if (moving.Add(entity.Item) && few.Count <= Few)
                {
                    few.Add(entity.Item);
                }
            }

            if (
                target != null
                && (
                    target.Item == null
                    || target.IsErased
                    || !IsMine(target.Item, order)
                    || moving.Contains(target.Item)
                )
            )
            {
                throw NotAgainst();
            }

            if (moving.Count == 0)
            {
                return true;
            }

            DxfFile.SortentsEntry[] entries = order.Entries;
            int count = order.Count;
            var places = new List<int>(moving.Count);

            if (moving.Count <= Few)
            {
                foreach (DxfItem item in few)
                {
                    places.Add(PlaceOf(entries, count, item));
                }

                places.Sort();
            }
            else
            {
                for (int i = 0; i < count; i++)
                {
                    if (moving.Contains(entries[i].Item))
                    {
                        places.Add(i);
                    }
                }
            }

            // Where the moved go among the rest.
            int rest = count - places.Count;
            int at = over ? rest : 0;

            if (target != null)
            {
                int place = PlaceOf(entries, count, target.Item);
                int before = 0;

                while (before < places.Count && places[before] < place)
                {
                    before++;
                }

                at = place - before + (over ? 1 : 0);
            }

            if (places[0] == at && places[places.Count - 1] == at + places.Count - 1)
            {
                return !order.ListsGone;
            }

            lock (order.Written)
            {
                Shift(entries, count, places, at);
                file.DrawOrderChanged(Item, order);
            }

            return true;
        }

        // Takes the entries at the places given out and puts them back together at an index among the rest: one entry moves
        // only those between its two places.
        private static void Shift(DxfFile.SortentsEntry[] entries, int count, List<int> places, int at)
        {
            if (places.Count == 1)
            {
                int place = places[0];
                DxfFile.SortentsEntry one = entries[place];

                if (at < place)
                {
                    Array.Copy(entries, at, entries, at + 1, place - at);
                }
                else
                {
                    Array.Copy(entries, place + 1, entries, place, at - place);
                }

                entries[at] = one;
                return;
            }

            var moved = new DxfFile.SortentsEntry[places.Count];
            int to = places[0];

            for (int k = 0; k < places.Count; k++)
            {
                moved[k] = entries[places[k]];
                int from = places[k] + 1;
                int until = k + 1 < places.Count ? places[k + 1] : count;
                Array.Copy(entries, from, entries, to, until - from);
                to += until - from;
            }

            Array.Copy(entries, at, entries, at + moved.Length, count - moved.Length - at);
            Array.Copy(moved, 0, entries, at, moved.Length);
        }

        private bool IsMine(DxfItem item, DxfFile.SortentsOrder order) =>
            item.File == Item.File && Stays(item, order.Space);

        private static int PlaceOf(DxfFile.SortentsEntry[] entries, int count, DxfItem item)
        {
            for (int i = 0; i < count; i++)
            {
                if (ReferenceEquals(entries[i].Item, item))
                {
                    return i;
                }
            }

            throw new InvalidOperationException("The draw order kept does not hold an entity of its block.");
        }
    }
}
