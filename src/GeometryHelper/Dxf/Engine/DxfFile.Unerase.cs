using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace GeometryHelper.Dxf
{
    internal sealed partial class DxfFile
    {
        // The lists a removed entity is taken out of when the file is cleaned (see Clean), each the kind of one pointer.
        private const int Kinds = 4;

        private enum TakenKind
        {
            None = -1,
            Reactor = 0,
            Group = 1,
            Sort = 2,
            Dictionary = 3,
        }

        /// <summary>One pointer a cleaning took out of a list, kept so that the entity it pointed at can be put back: the bytes of its groups, and which of its kind it was in its record.</summary>
        private sealed class Taken
        {
            internal ulong Holder;
            internal ulong Pointed;
            internal TakenKind Kind;
            internal int Ordinal;
            internal int Sequence;
            internal byte[] Bytes;
        }

        /// <summary>One object a cleaning removed because the object that owned it went, as it was written.</summary>
        private sealed class TakenObject
        {
            internal ulong Owner;
            internal ulong Handle;
            internal int Sequence;
            internal Rec Record;
        }

        private Dictionary<ulong, List<Taken>> _taken;
        private Dictionary<ulong, List<TakenObject>> _takenObjects;
        private int _tookSequence;
        private int _unerased;

        /// <summary>The kind of list a group of a record is in, with the code the lists of its kind point by; none for any other group.</summary>
        private static TakenKind KindAt(Rec record, int code, bool braced, bool reactors)
        {
            if (reactors)
            {
                return code == 330 ? TakenKind.Reactor : TakenKind.None;
            }

            if (braced)
            {
                return TakenKind.None;
            }

            switch (code)
            {
                case 340:
                    return record.Type == "GROUP" ? TakenKind.Group : TakenKind.None;
                case 331:
                    return record.Type == "SORTENTSTABLE" ? TakenKind.Sort : TakenKind.None;
                case 350:
                case 360:
                    return IsDictionary(record.Type) ? TakenKind.Dictionary : TakenKind.None;
                default:
                    return TakenKind.None;
            }
        }

        private static bool IsDictionary(string type) => type == "DICTIONARY" || type == "ACDBDICTIONARYWDFLT";

        /// <summary>Keeps the groups of one pointer a cleaning took out of a record, for <see cref="Unerase"/>.</summary>
        private void Took(
            Rec record,
            ref ulong holder,
            ref bool holderKnown,
            TakenKind kind,
            int ordinal,
            ulong pointed,
            int from,
            int to
        )
        {
            if (!holderKnown)
            {
                holderKnown = true;
                HandleOf(record, out holder);
            }

            if (holder == 0 || kind == TakenKind.None || _roots == null || !_roots.Contains(pointed))
            {
                return;
            }

            var bytes = new byte[to - from];
            Buffer.BlockCopy(record.Bytes, from, bytes, 0, bytes.Length);

            if (_taken == null)
            {
                _taken = new Dictionary<ulong, List<Taken>>();
            }

            if (!_taken.TryGetValue(pointed, out List<Taken> list))
            {
                list = new List<Taken>();
                _taken.Add(pointed, list);
            }

            list.Add(
                new Taken
                {
                    Holder = holder,
                    Pointed = pointed,
                    Kind = kind,
                    Ordinal = ordinal,
                    Sequence = _tookSequence++,
                    Bytes = bytes,
                }
            );
        }

        /// <summary>Keeps an object a cleaning removed with what owned it, for <see cref="Unerase"/>.</summary>
        private void TookObject(ulong owner, ulong handle, Rec record)
        {
            if (_roots == null || !_roots.Contains(owner))
            {
                return;
            }

            _roots.Add(handle);

            if (_takenObjects == null)
            {
                _takenObjects = new Dictionary<ulong, List<TakenObject>>();
            }

            if (!_takenObjects.TryGetValue(owner, out List<TakenObject> list))
            {
                list = new List<TakenObject>();
                _takenObjects.Add(owner, list);
            }

            list.Add(
                new TakenObject
                {
                    Owner = owner,
                    Handle = handle,
                    Sequence = _tookSequence++,
                    Record = record,
                }
            );
        }

        /// <summary>Whether an item was removed from its space with its records kept, as an entity erased is; false for one that never was in the file, or is not removed.</summary>
        internal bool CanUnerase(DxfItem item) => item.IsRemoved && item.Piece != null;

        /// <summary>Adds the handles of the records of a removed entity to a set.</summary>
        internal void NoteHandles(DxfItem item, HashSet<ulong> handles)
        {
            foreach (Rec record in item.Piece.Records)
            {
                if (HandleOf(record, out ulong handle) && handle != 0)
                {
                    handles.Add(handle);
                }
            }
        }

        // The entry each object erased by its dictionary stood under: the dictionary's handle and the name.
        private Dictionary<DxfItem, KeyValuePair<string, string>> _erasedEntries;

        /// <summary>Notes the entry an object is erased from, for it to be brought back under.</summary>
        internal void NoteErasedEntry(DxfItem item, string dictionary, string name)
        {
            if (_erasedEntries == null)
            {
                _erasedEntries = new Dictionary<DxfItem, KeyValuePair<string, string>>();
            }

            _erasedEntries[item] = new KeyValuePair<string, string>(dictionary, name);

            // Its extension dictionary goes at the next saving, what it holds kept to be written again with the object.
            if (ExtensionDictionaryOf(item) != null)
            {
                Rooted(new List<Rec> { RecordAt(item, 0) });
            }
        }

        /// <summary>The dictionary's handle and the name an erased object stood under; false for one that did not go from an entry.</summary>
        internal bool TryErasedEntry(DxfItem item, out KeyValuePair<string, string> entry)
        {
            entry = default;
            return item.IsRemoved && _erasedEntries != null && _erasedEntries.TryGetValue(item, out entry);
        }

        /// <summary>Whether a handle is that of an object of the OBJECTS section that was erased.</summary>
        internal bool IsErasedObject(string handle) =>
            TryHex(handle?.Trim() ?? string.Empty, out ulong key)
            && ObjectIndex().TryGetValue(key, out DxfItem item)
            && item.IsRemoved;

        /// <summary>
        /// Puts an erased object back into the OBJECTS section with its handle, the item of it given; the entry of its
        /// dictionary is the caller's to add.
        /// </summary>
        internal DxfItem UneraseObject(DxfItem item)
        {
            string extension = ExtensionDictionaryOf(item);

            if (extension != null && ObjectItem(extension) == null)
            {
                // What the cleaning has not yet taken out is taken out first, as for an entity.
                if (_removed != null && _removed.Count > _cleaned)
                {
                    Clean();
                }

                HandleOf(item.Piece.Records[0], out ulong owner);
                var queue = new List<ulong> { owner };
                var back = new HashSet<ulong>();
                PutBackTaken(queue, back);
                GiveBack(back);
            }

            var records = new List<Rec>(item.Piece.Records);
            int given = 0;

            foreach (Rec record in records)
            {
                if (HandleOf(record, out ulong handle) && _removed != null && _removed.Remove(handle))
                {
                    given++;
                }
            }

            _cleaned = Math.Min(_cleaned, _removed?.Count ?? 0);
            _unerased += 2 * given;
            _erasedEntries.Remove(item);
            var piece = new Piece(records);
            var made = new DxfItem(this, piece, item.Type) { Home = PutBefore(ObjectsEnd(), piece) };

            if (HandleOf(records[0], out ulong key) && key != 0)
            {
                ObjectIndex()[key] = made;
            }

            ObjectEdited();
            return made;
        }

        /// <summary>The handles of the records of entities taken out of a space, whose cleaning is kept to be put back.</summary>
        private HashSet<ulong> _roots;

        /// <summary>Notes the handles of the records of an entity just removed: what its removal takes out of other records is kept.</summary>
        private void Rooted(List<Rec> records)
        {
            foreach (Rec record in records)
            {
                if (HandleOf(record, out ulong handle) && handle != 0)
                {
                    if (_roots == null)
                    {
                        _roots = new HashSet<ulong>();
                    }

                    _roots.Add(handle);
                }
            }
        }

        /// <summary>
        /// Lets go of what the cleaning kept for entities to be put back, but for that of the entities given (their handles and
        /// what went with them); none given lets go of all of it. An entity erased and not given comes back with no group, no
        /// reactor and no object it had.
        /// </summary>
        internal void ForgetUnerase(HashSet<ulong> keep)
        {
            var wanted = new HashSet<ulong>(keep);
            var queue = new List<ulong>(wanted);
            queue.Sort();

            for (int q = 0; q < queue.Count; q++)
            {
                if (_takenObjects != null && _takenObjects.TryGetValue(queue[q], out List<TakenObject> owned))
                {
                    foreach (TakenObject taken in owned)
                    {
                        if (wanted.Add(taken.Handle))
                        {
                            queue.Add(taken.Handle);
                        }
                    }
                }
            }

            if (_takenObjects != null)
            {
                foreach (ulong owner in new List<ulong>(_takenObjects.Keys))
                {
                    if (!wanted.Contains(owner))
                    {
                        _takenObjects.Remove(owner);
                    }
                }
            }

            if (_taken != null)
            {
                foreach (ulong pointed in new List<ulong>(_taken.Keys))
                {
                    if (!wanted.Contains(pointed))
                    {
                        _taken.Remove(pointed);
                    }
                }
            }

            if (_roots != null)
            {
                _roots.IntersectWith(wanted);
            }

            ForgetUntied(keep);
        }

        /// <summary>How many pointers and objects are kept to put entities back, for the tests.</summary>
        internal int UnerasePending =>
            (_taken?.Values.Sum(list => list.Count) ?? 0) + (_takenObjects?.Values.Sum(list => list.Count) ?? 0);

        /// <summary>
        /// Puts entities that were removed back, each with the handles of its records, as <see cref="DxfDatabase.UneraseObjects(IEnumerable{DxfEntity})"/>
        /// says: at the place it stood in its space, its handles given back, the objects the cleaning removed with it written
        /// again at the end of the OBJECTS section and the pointers it took out of lists put back into them; a pointer of its
        /// own at what has gone since is not written again.
        /// </summary>
        /// <param name="items">The entities removed, each once, of spaces the file still holds.</param>
        /// <returns>The item of each, in the order given.</returns>
        internal DxfItem[] Unerase(IReadOnlyList<DxfItem> items)
        {
            // Putting back orders the list it writes into (Arrange), and a piece held is in no list yet: it would be written by
            // Arrange and again as the holding ends. Whatever is held goes in first, and nothing is held until it is done.
            bool holding = _holding;
            EndBulkPlace();
            _holding = false;

            try
            {
                return PutBackAll(items);
            }
            finally
            {
                _holding = holding;
            }
        }

        /// <summary>
        /// Writes again, at the end of the OBJECTS section, the objects the cleaning removed with what owned them: those of the
        /// owners of <paramref name="queue"/>, and those of those, their handles added to both.
        /// </summary>
        private void PutBackTaken(List<ulong> queue, HashSet<ulong> back)
        {
            var objects = new List<TakenObject>();

            for (int q = 0; q < queue.Count; q++)
            {
                if (_takenObjects != null && _takenObjects.TryGetValue(queue[q], out List<TakenObject> owned))
                {
                    _takenObjects.Remove(queue[q]);
                    owned.Sort((a, b) => a.Sequence.CompareTo(b.Sequence));

                    foreach (TakenObject taken in owned)
                    {
                        objects.Add(taken);
                        back.Add(taken.Handle);
                        queue.Add(taken.Handle);
                    }
                }
            }

            objects.Sort((a, b) => a.Sequence.CompareTo(b.Sequence));
            Dictionary<ulong, DxfItem> index = Volatile.Read(ref _objectItems);

            foreach (TakenObject taken in objects)
            {
                var piece = new Piece(new List<Rec> { taken.Record });
                List<Piece> home = PutBefore(ObjectsEnd(), piece);

                if (index != null)
                {
                    var made = new DxfItem(this, piece, taken.Record.Type) { Home = home };
                    index.TryGetValue(taken.Handle, out DxfItem old);
                    index[taken.Handle] = made;

                    if (old?.Wrapper is DxfDBObject wrapper)
                    {
                        wrapper.Bind(made);
                    }
                }
            }
        }

        // The handles are given back, and a reader that kept what it read by the count of what was removed reads again.
        private void GiveBack(HashSet<ulong> back)
        {
            int given = 0;

            foreach (ulong handle in back)
            {
                if (_removed != null && _removed.Remove(handle))
                {
                    given++;
                }

                _roots?.Remove(handle);
            }

            _cleaned = _removed?.Count ?? 0;
            _unerased += 2 * given;
        }

        /// <summary>
        /// Whether the extension dictionary of an erased object, which a saving has since left out, can be written again: what
        /// it held was kept (the object was erased from its dictionary by itself) and is plain, dictionaries and XRECORDs alone.
        /// </summary>
        internal bool CanPutBackExtension(DxfItem item, string extension)
        {
            if (
                !TryHex(extension, out ulong wanted)
                || _takenObjects == null
                || !HandleOf(item.Piece.Records[0], out ulong owner)
                || !_takenObjects.TryGetValue(owner, out List<TakenObject> own)
            )
            {
                return false;
            }

            var queue = new List<TakenObject>(own.FindAll(taken => taken.Handle == wanted));

            for (int q = 0; q < queue.Count; q++)
            {
                string type = queue[q].Record.Type;

                if (!IsDictionary(type) && type != "XRECORD")
                {
                    return false;
                }

                if (_takenObjects.TryGetValue(queue[q].Handle, out List<TakenObject> owned))
                {
                    queue.AddRange(owned);
                }
            }

            return queue.Count > 0;
        }

        /// <summary>
        /// Writes again the extension dictionary of an erased entity, with what it holds, where a save has left it out, before
        /// it is read: AutoCAD 2021 keeps it with the entity, so that what is written into the entity reaches it, the contexts
        /// of an annotative one among them (a TEXT erased, saved and then moved 7 by 12 came back shown where it had stood).
        /// The next saving leaves it out again. Nothing where nothing was left out, or <see cref="ForgetUnerase"/> let go of it.
        /// </summary>
        internal void StandByExtension(DxfItem item)
        {
            if (!item.IsRemoved || _takenObjects == null || !IsErasedEntity(item))
            {
                return;
            }

            string extension = ExtensionDictionaryOf(item);

            if (
                extension == null
                || ObjectItem(extension) != null
                || !HandleOf(RecordAt(item, 0), out ulong owner)
                || !_takenObjects.ContainsKey(owner)
            )
            {
                return;
            }

            var queue = new List<ulong> { owner };
            var back = new HashSet<ulong>();
            PutBackTaken(queue, back);
            GiveBack(back);
            PutBackPointers(back, new HashSet<ulong>());
            _cleaned = -1;
        }

        private DxfItem[] PutBackAll(IReadOnlyList<DxfItem> items)
        {
            // What the cleaning has not yet taken out is taken out first, so that every pointer it takes is kept to be put back.
            if (_removed != null && _removed.Count > _cleaned)
            {
                Clean();
            }

            var back = new HashSet<ulong>();

            foreach (DxfItem item in items)
            {
                foreach (Rec record in item.Piece.Records)
                {
                    if (HandleOf(record, out ulong handle) && handle != 0)
                    {
                        back.Add(handle);
                    }
                }
            }

            var entityHandles = new HashSet<ulong>(back);

            // The objects removed with them, and those removed with those.
            var queue = new List<ulong>(back);
            queue.Sort();
            PutBackTaken(queue, back);
            GiveBack(back);

            foreach (ulong handle in queue)
            {
                PutBackAcisData(handle);
            }

            // Each entity back in its place in its space.
            var result = new DxfItem[items.Count];
            var spaces = new List<DxfSpace>();
            var perSpace = new Dictionary<DxfSpace, List<DxfItem>>();
            var slotOf = new Dictionary<DxfItem, int>();

            for (int i = 0; i < items.Count; i++)
            {
                DxfSpace space = items[i].Space;
                slotOf[items[i]] = i;

                if (!perSpace.TryGetValue(space, out List<DxfItem> batch))
                {
                    batch = new List<DxfItem>();
                    perSpace.Add(space, batch);
                    spaces.Add(space);
                }

                batch.Add(items[i]);
            }

            foreach (DxfSpace space in spaces)
            {
                var placed = new PlacedBack();
                space.Reinsert(perSpace[space], (old, before) =>
                {
                    DxfItem to = PutBack(old, space, before, placed);
                    result[slotOf[old]] = to;
                    return to;
                });
                Arrange(placed, space);
            }

            PutBackPointers(back, entityHandles);
            Edited();
            return result;
        }

        /// <summary>
        /// Puts the pointers the cleaning took out of lists back into the records that held them: those at the handles of
        /// <paramref name="back"/>, and those the entities of <paramref name="entityHandles"/> held of what is in the drawing.
        /// </summary>
        private void PutBackPointers(HashSet<ulong> back, HashSet<ulong> entityHandles)
        {
            // The pointers they were taken out of lists by, each put back into the record that held it: those at the entities
            // now back, and those the entities now back held of what is in the drawing.
            var byHolder = new Dictionary<ulong, List<Taken>>();

            if (_taken != null)
            {
                var causes = new List<ulong>(_taken.Keys);
                causes.Sort();

                foreach (ulong cause in causes)
                {
                    List<Taken> list = _taken[cause];
                    var kept = new List<Taken>();

                    foreach (Taken taken in list)
                    {
                        bool at = back.Contains(taken.Pointed);
                        bool by = entityHandles.Contains(taken.Holder) && !(_removed?.Contains(taken.Pointed) ?? false);

                        if (!at && !by)
                        {
                            kept.Add(taken);
                            continue;
                        }

                        if (!byHolder.TryGetValue(taken.Holder, out List<Taken> held))
                        {
                            held = new List<Taken>();
                            byHolder.Add(taken.Holder, held);
                        }

                        held.Add(taken);
                    }

                    if (kept.Count == 0)
                    {
                        _taken.Remove(cause);
                    }
                    else if (kept.Count != list.Count)
                    {
                        _taken[cause] = kept;
                    }
                }
            }

            if (byHolder.Count > 0)
            {
                var found = new HashSet<ulong>();

                foreach (Section section in _sections)
                {
                    Visit(section.First, section.Last + 1, (Rec record, out Rec? now) =>
                    {
                        now = null;

                        if (
                            !HandleOf(record, out ulong handle)
                            || !byHolder.TryGetValue(handle, out List<Taken> entries)
                        )
                        {
                            return false;
                        }

                        found.Add(handle);
                        now = Putback(record, entries);
                        return now.HasValue;
                    });
                }

                // A pointer whose record is erased itself stays kept: it is put back where the record comes back.
                foreach (KeyValuePair<ulong, List<Taken>> holder in byHolder)
                {
                    if (found.Contains(holder.Key))
                    {
                        continue;
                    }

                    foreach (Taken taken in holder.Value)
                    {
                        if (!_taken.TryGetValue(taken.Pointed, out List<Taken> list))
                        {
                            list = new List<Taken>();
                            _taken.Add(taken.Pointed, list);
                        }

                        list.Add(taken);
                    }
                }
            }
        }

        /// <summary>The pieces an unerase put among those added to a space, each with the piece of the entity that stood before it, to be put in order at once.</summary>
        private sealed class PlacedBack
        {
            internal List<Piece> Zone;
            internal readonly List<KeyValuePair<Piece, Piece>> Pieces = new List<KeyValuePair<Piece, Piece>>();
        }

        /// <summary>
        /// Puts the pieces an unerase added to a space into their order in one walk of the list: each after the piece of the entity
        /// that stood before it where there is one in the list, else first of those added (last, before the end of the block,
        /// for a block made in code). One entity at a time it would walk the list for each of them: 80 000 of them took 7 s.
        /// </summary>
        private void Arrange(PlacedBack placed, DxfSpace space)
        {
            List<Piece> zone = placed.Zone;

            if (zone == null)
            {
                return;
            }

            var moving = new HashSet<Piece>();

            foreach (KeyValuePair<Piece, Piece> put in placed.Pieces)
            {
                moving.Add(put.Key);
            }

            var rest = new List<Piece>(zone.Count);
            var restSet = new HashSet<Piece>();

            foreach (Piece piece in zone)
            {
                if (!moving.Contains(piece))
                {
                    rest.Add(piece);
                    restSet.Add(piece);
                }
            }

            var follow = new Dictionary<Piece, List<Piece>>();
            var front = new List<Piece>();

            foreach (KeyValuePair<Piece, Piece> put in placed.Pieces)
            {
                Piece anchor = put.Value;

                if (anchor != null && (moving.Contains(anchor) || restSet.Contains(anchor)))
                {
                    if (!follow.TryGetValue(anchor, out List<Piece> list))
                    {
                        list = new List<Piece>();
                        follow.Add(anchor, list);
                    }

                    list.Add(put.Key);
                }
                else
                {
                    front.Add(put.Key);
                }
            }

            var result = new List<Piece>(zone.Count);

            void Emit(IEnumerable<Piece> roots)
            {
                var pending = new Stack<IEnumerator<Piece>>();
                pending.Push(roots.GetEnumerator());

                while (pending.Count > 0)
                {
                    IEnumerator<Piece> top = pending.Peek();

                    if (!top.MoveNext())
                    {
                        pending.Pop();
                        continue;
                    }

                    result.Add(top.Current);

                    if (follow.TryGetValue(top.Current, out List<Piece> next))
                    {
                        pending.Push(next.GetEnumerator());
                    }
                }
            }

            // First of those added: at the start of the list where the zone is the end of a block of the file, else right after
            // the BLOCK of a block made in code (its zone is the list of every block made in code, its ENDBLK among them).
            bool slotZone = space.Block?.Home == null;
            Piece head = slotZone ? null : space.Block.Head?.Piece;
            Piece end = slotZone ? null : space.Block.EndPiece;
            bool frontDone = false;

            if (slotZone || head == null)
            {
                Emit(front);
                frontDone = true;
            }

            for (int i = 0; i < rest.Count; i++)
            {
                if (!frontDone && ReferenceEquals(rest[i], end))
                {
                    Emit(front);
                    frontDone = true;
                }

                Emit(new[] { rest[i] });

                if (!frontDone && ReferenceEquals(rest[i], head))
                {
                    Emit(front);
                    frontDone = true;
                }
            }

            if (!frontDone)
            {
                Emit(front);
            }
            zone.Clear();
            zone.AddRange(result);
            _editCount++;
        }

        /// <summary>
        /// Writes the records of an entity that was removed back where it stood: an entity read from the file in the place of its
        /// first record, one added after the entity that stood before it among those added. The pointers of its own at what has
        /// gone since (a GROUP or an object erased) are left out.
        /// </summary>
        private DxfItem PutBack(DxfItem old, DxfSpace space, DxfItem before, PlacedBack placed)
        {
            var records = new List<Rec>(old.Piece.Records);

            if (_removed != null && _removed.Count > 0)
            {
                var left = new List<string>();
                int unlisted = 0;

                for (int r = 0; r < records.Count; r++)
                {
                    if (Unlisted(records[r], _removed, left, ref unlisted, out Rec? now) && now.HasValue)
                    {
                        records[r] = now.Value;
                    }
                }
            }

            var piece = new Piece(records);
            List<Piece> home;

            int origin = old.First >= 0 ? old.First : old.OriginSlot;

            if (origin >= 0)
            {
                Put(origin, new List<Piece> { piece });
                home = _slots[origin];
            }
            else
            {
                home = Place(space, piece);
                // Put in order by Arrange once the space has them all: after the entity that stood before it where that one is
                // added too, else first of those added (a block made in code last).
                placed.Zone = home;
                bool afterAdded =
                    before != null && before.First < 0 && before.Piece != null && ReferenceEquals(before.Home, home);
                placed.Pieces.Add(new KeyValuePair<Piece, Piece>(piece, afterAdded ? before.Piece : null));
            }

            var to = new DxfItem(this, piece, old.Type)
            {
                Home = home,
                IsPaper = space.Kind == DxfSpaceKind.Paper,
                Block = space.Block?.Name,
            };
            TakeFollowers(old, to);

            if (origin >= 0)
            {
                to.OriginSlot = origin;
            }

            return to;
        }

        /// <summary>
        /// A record with the pointers a cleaning took out of its lists put back, each at its place among those of its kind as
        /// the record stood, or last where the record has fewer now; a list of reactors it has none of is written after its
        /// handle. A pointer the record holds already is not written twice. Null where nothing is to be put back.
        /// </summary>
        private Rec? Putback(Rec record, List<Taken> entries)
        {
            List<Pair> pairs = PairsOf(record);
            var held = new HashSet<ulong>[Kinds];
            var queues = new List<Taken>[Kinds];

            for (int k = 0; k < Kinds; k++)
            {
                held[k] = new HashSet<ulong>();
                queues[k] = new List<Taken>();
            }

            bool braced = false;
            bool reactors = false;
            bool hasReactors = false;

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
                    braced = said.StartsWith("{", StringComparison.Ordinal);
                    reactors = said == "{ACAD_REACTORS";
                    hasReactors |= reactors;
                    continue;
                }

                TakenKind kind = KindAt(record, pair.Code, braced, reactors);

                if (kind != TakenKind.None && TryHex(record.Bytes, pair.ValueStart, pair.ValueEnd, out ulong pointed))
                {
                    held[(int)kind].Add(pointed);
                }
            }

            int todo = 0;

            foreach (Taken entry in entries)
            {
                if (!held[(int)entry.Kind].Contains(entry.Pointed))
                {
                    queues[(int)entry.Kind].Add(entry);
                    todo++;
                }
            }

            if (todo == 0)
            {
                return null;
            }

            foreach (List<Taken> queue in queues)
            {
                queue.Sort(
                    (a, b) =>
                    {
                        int byOrdinal = a.Ordinal.CompareTo(b.Ordinal);
                        return byOrdinal != 0 ? byOrdinal : a.Sequence.CompareTo(b.Sequence);
                    }
                );
            }

            var seen = new int[Kinds];
            var b = new Builder(this);
            bool placed = hasReactors;
            braced = false;
            reactors = false;
            b.Raw(record, pairs[0]);

            for (int i = 1; i < pairs.Count; i++)
            {
                Pair pair = pairs[i];

                if (pair.Code == 999)
                {
                    b.Raw(record, pair);
                    continue;
                }

                if (pair.Code == 102)
                {
                    string said = Text(record, pair).Trim();

                    if (said.StartsWith("{", StringComparison.Ordinal))
                    {
                        braced = true;
                        reactors = said == "{ACAD_REACTORS";
                    }
                    else
                    {
                        // The pointers of the list of reactors still to be put back go at its end.
                        if (reactors)
                        {
                            Write(b, queues[(int)TakenKind.Reactor], int.MaxValue);
                        }

                        braced = false;
                        reactors = false;
                    }

                    b.Raw(record, pair);
                    continue;
                }

                if (pair.Code == 3 && !braced && IsDictionary(record.Type))
                {
                    Write(b, queues[(int)TakenKind.Dictionary], seen[(int)TakenKind.Dictionary]);
                }

                TakenKind kind = KindAt(record, pair.Code, braced, reactors);

                if (kind != TakenKind.None)
                {
                    if (kind != TakenKind.Dictionary)
                    {
                        Write(b, queues[(int)kind], seen[(int)kind]);
                    }

                    seen[(int)kind]++;
                }

                b.Raw(record, pair);

                if (!placed && i > 0 && !braced && pair.Code == 5)
                {
                    placed = true;

                    if (queues[(int)TakenKind.Reactor].Count > 0)
                    {
                        b.Group(102, "{ACAD_REACTORS");
                        Write(b, queues[(int)TakenKind.Reactor], int.MaxValue);
                        b.Group(102, "}");
                    }
                }
            }

            foreach (TakenKind kind in new[] { TakenKind.Group, TakenKind.Sort, TakenKind.Dictionary })
            {
                Write(b, queues[(int)kind], int.MaxValue);
            }

            return b.Done(record.Type);
        }

        /// <summary>Writes the pointers of a queue that stood at or before an ordinal, and takes them out of it.</summary>
        private static void Write(Builder b, List<Taken> queue, int ordinal)
        {
            while (queue.Count > 0 && queue[0].Ordinal <= ordinal)
            {
                b.Bytes(queue[0].Bytes);
                queue.RemoveAt(0);
            }
        }
    }
}
