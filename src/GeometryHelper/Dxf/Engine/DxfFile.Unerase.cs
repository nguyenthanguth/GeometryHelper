using System;
using System.Collections.Generic;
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

            if (holder == 0 || kind == TakenKind.None)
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

        /// <summary>
        /// Puts entities that were removed back, each with the handles of its records, as <see cref="DxfDatabase.UneraseObjects"/>
        /// says: at the end of the space it left, its handles given back, the objects the cleaning removed with it written again
        /// at the end of the OBJECTS section and the pointers it took out of lists put back into them.
        /// </summary>
        /// <param name="items">The entities removed, each once, of spaces the file still holds.</param>
        /// <returns>The item of each, in the order given, a new one at the end of its space.</returns>
        internal DxfItem[] Unerase(IReadOnlyList<DxfItem> items)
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

            // The objects removed with them, and those removed with those.
            var objects = new List<TakenObject>();
            var queue = new List<ulong>(back);
            queue.Sort();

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

            // The pointers they were taken out of lists by, each put back into the record that held it.
            var byHolder = new Dictionary<ulong, List<Taken>>();
            var causes = new List<ulong>(back);
            causes.Sort();

            foreach (ulong cause in causes)
            {
                if (_taken != null && _taken.TryGetValue(cause, out List<Taken> list))
                {
                    _taken.Remove(cause);

                    foreach (Taken taken in list)
                    {
                        if (!byHolder.TryGetValue(taken.Holder, out List<Taken> held))
                        {
                            held = new List<Taken>();
                            byHolder.Add(taken.Holder, held);
                        }

                        held.Add(taken);
                    }
                }
            }

            if (byHolder.Count > 0)
            {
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

                        now = Putback(record, entries);
                        return now.HasValue;
                    });
                }
            }

            // The handles are given back, and a reader that kept what it read by the count of what was removed reads again.
            int given = 0;

            foreach (ulong handle in back)
            {
                if (_removed != null && _removed.Remove(handle))
                {
                    given++;
                }
            }

            _cleaned = _removed?.Count ?? 0;
            _unerased += 2 * given;

            var result = new DxfItem[items.Count];

            for (int i = 0; i < items.Count; i++)
            {
                DxfItem item = items[i];
                DxfSpace space = item.Space;
                var piece = new Piece(new List<Rec>(item.Piece.Records));
                var to = new DxfItem(this, piece, item.Type)
                {
                    Home = Place(space, piece),
                    IsPaper = space.Kind == DxfSpaceKind.Paper,
                    Block = space.Block?.Name,
                };
                TakeFollowers(item, to);
                space.Append(to);
                result[i] = to;
            }

            Edited();
            return result;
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
