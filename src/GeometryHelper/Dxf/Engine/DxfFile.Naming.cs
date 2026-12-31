using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace GeometryHelper.Dxf
{
    // Finding the records that name what was removed, for the cleaning. A record of the file as read never changes, so from
    // the second cleaning on they are looked up in an index of what each names, built once; only the places written since are
    // walked. In an opened drawing of 100 000 lines an erasure and a save of the state went from 38 ms to under 1. The first
    // cleaning walks every record, as a drawing cleaned once, opened and saved, needs no index.
    internal sealed partial class DxfFile
    {
        // The records of the file as read by the handles their pointers name: Records[k] names Keys[k], the keys in rising
        // order, so that those naming one stand together however far apart the handles lie, as they do in a drawing worked
        // on for years. A key is the handle, or the greatest of 32 bits for one beyond that: eight bytes a pointer, and
        // records asked about for such a handle that need not be are told apart by their own bytes.
        private sealed class NamedIndex
        {
            internal uint[] Keys;
            internal int[] Records;
        }

        private NamedIndex _named;

        // The places to ask about in the cleaning under way, those of the handles removed (as many as counted) and those
        // written (as far down their list): kept from one section to the next, as looking up every handle removed anew for
        // each of them cost more, after half a drawing was erased, than the index saved.
        private bool[] _asked;
        private int _askedGone;
        private int _askedWritten;

        // Whether every record is asked from here on in the cleaning under way, the places no longer looked at.
        private bool _askedAll;

        // Whether a pointer of a record names a handle of the set, told without making the list of its groups.
        private static bool PointsAt(Rec record, HashSet<ulong> handles)
        {
            var walk = new GroupWalk(record);

            while (walk.Next(out int code, out int start, out int end))
            {
                if (
                    (IsPointer(code) || code == 1005)
                    && TryHex(record.Bytes, start, end, out ulong handle)
                    && handles.Contains(handle)
                )
                {
                    return true;
                }
            }

            return false;
        }

        private static uint KeyOf(ulong handle) => (uint)Math.Min(handle, uint.MaxValue);

        private NamedIndex IndexNamed()
        {
            var keys = new List<uint>(_starts.Length);
            var records = new List<int>(_starts.Length);

            for (int i = 0; i < _starts.Length; i++)
            {
                var walk = new GroupWalk(Original(i));

                while (walk.Next(out int code, out int start, out int end))
                {
                    // A record often names its owner again among its reactors: once is enough.
                    if (
                        (IsPointer(code) || code == 1005)
                        && TryHex(_bytes, start, end, out ulong handle)
                        && (
                            records.Count == 0
                            || records[records.Count - 1] != i
                            || keys[keys.Count - 1] != KeyOf(handle)
                        )
                    )
                    {
                        keys.Add(KeyOf(handle));
                        records.Add(i);
                    }
                }
            }

            var index = new NamedIndex { Keys = keys.ToArray(), Records = records.ToArray() };
            // The records of one handle come in no order of their own: they are only marked.
            Array.Sort(index.Keys, index.Records);
            return index;
        }

        // Marks the places of the records as read that name a handle.
        private void PlacesNaming(ulong handle, bool[] places)
        {
            uint key = KeyOf(handle);
            int k = Array.BinarySearch(_named.Keys, key);

            if (k < 0)
            {
                return;
            }

            while (k > 0 && _named.Keys[k - 1] == key)
            {
                k--;
            }

            for (; k < _named.Keys.Length && _named.Keys[k] == key; k++)
            {
                places[_named.Records[k]] = true;
            }
        }

        /// <summary>
        /// The records a file has at least for those naming something removed to be found on several threads. Set by the tests
        /// alone; what is saved is the same whatever it is.
        /// </summary>
        internal static int FindingRecords = 1 << 16;

        /// <summary>How many times the records naming something removed were found on several threads.</summary>
        internal int FoundNaming { get; private set; }

        /// <summary>How many times a cleaning turned to asking every record, one having removed another.</summary>
        internal int TurnedToAll { get; private set; }

        /// <summary>How many places the cleanings have asked one by one.</summary>
        internal int AskedOneByOne { get; private set; }

        // Marks the places of the records as read that name one of the handles, asked of every record on several threads:
        // asking reads the record and nothing more.
        private void FindNaming(HashSet<ulong> handles, bool[] places)
        {
            FoundNaming++;
            Parallel.ForEach(Partitioner.Create(0, _starts.Length), range =>
            {
                for (int i = range.Item1; i < range.Item2; i++)
                {
                    places[i] |= PointsAt(Original(i), handles);
                }
            });
        }

        private bool[] PlacesToAsk(HashSet<ulong> gone, bool find)
        {
            if (_asked == null)
            {
                _asked = new bool[_starts.Length];
                _askedGone = 0;
                _askedWritten = 0;
            }

            // More was removed than was marked from: by what let go of the erased, or at the end of a section.
            if (gone.Count != _askedGone)
            {
                if (find)
                {
                    FindNaming(gone, _asked);
                }
                else
                {
                    foreach (ulong handle in gone)
                    {
                        PlacesNaming(handle, _asked);
                    }
                }

                _askedGone = gone.Count;
            }

            while (_askedWritten < (_editedSlots?.Count ?? 0))
            {
                _asked[_editedSlots[_askedWritten++]] = true;
            }

            return _asked;
        }

        /// <summary>
        /// As <see cref="Visit"/>, for a rewrite that changes only records naming something removed: the others are not asked
        /// about. A rewrite that removes a record puts its handle in <paramref name="added"/>, and what names it is asked about
        /// from there on, in its turn.
        /// </summary>
        private void VisitNaming(int first, int end, HashSet<ulong> gone, List<ulong> added, Rewrite rewrite)
        {
            Rewrite asked = Asking(gone, rewrite);

            // Every record is asked at the first cleaning of a file, as one cleaned once needs no index, and where so much was
            // removed since the last one (one object to sixteen records) that looking it up would save nothing.
            bool all = Cleanings < 2 || (long)(gone.Count - _cleaned) * 16 > _starts.Length;
            _named = all ? _named : _named ?? IndexNamed();

            // Of a large file they are found first, and the walk asks those alone: a layer state removed by LAYUNISO, named by
            // its dictionary, was walked for through every record two and three times, 0.2 to 0.4 s of a drawing of 40 000
            // entities and 6 000 blocks.
            // A save behind other work, on a thread of low priority, takes no more than its own, as a reading does.
            bool find =
                all
                && _starts.Length >= FindingRecords
                && Environment.ProcessorCount > 1
                && Thread.CurrentThread.Priority >= ThreadPriority.Normal;

            if (all && (!find || _askedAll))
            {
                Visit(first, end, asked);
                return;
            }

            // What is held back to be placed together is placed first, so that its places are among those written.
            EndBulkPlace();
            bool[] places = PlacesToAsk(gone, find);

            for (int place = first; place < end; place++)
            {
                if (!places[place])
                {
                    continue;
                }

                added?.Clear();
                AskedOneByOne++;
                Visit(place, place + 1, asked);

                if (find)
                {
                    if (added?.Count > 0)
                    {
                        // What names a handle removed now stands anywhere: every record is asked from here on, in one run,
                        // as the plain walk asks them. Every place marked after each record that removed something, the
                        // first save of a DWG of 40 000 entities took 9 to 15 s for 0.5.
                        _askedAll = true;
                        TurnedToAll++;
                        Visit(place + 1, end, asked);
                        return;
                    }

                    continue;
                }

                foreach (ulong handle in added ?? new List<ulong>())
                {
                    PlacesNaming(handle, places);
                }

                _askedGone += added?.Count ?? 0;
            }
        }

        private static Rewrite Asking(HashSet<ulong> gone, Rewrite rewrite) =>
            (Rec record, out Rec? now) =>
            {
                now = null;
                return PointsAt(record, gone) && rewrite(record, out now);
            };

        // VisitInside for a rewrite that changes only records naming something removed.
        private void VisitInsideNaming(Section section, HashSet<ulong> gone, List<ulong> added, Rewrite rewrite)
        {
            VisitNaming(section.First + 1, section.Last, gone, added, rewrite);
            VisitAppended(section, Asking(gone, rewrite));
        }
    }
}
