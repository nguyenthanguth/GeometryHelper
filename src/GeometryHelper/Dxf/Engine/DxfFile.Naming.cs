using System;
using System.Collections.Generic;

namespace GeometryHelper.Dxf
{
    // Finding the records that name what was removed, for the cleaning. A record of the file as read never changes, so from
    // the second cleaning on they are looked up in an index of what each names, built once; only the places written since are
    // walked. In an opened drawing of 100 000 lines an erasure and a save of the state went from 38 ms to under 1. The first
    // cleaning walks every record, as a drawing cleaned once, opened and saved, needs no index.
    internal sealed partial class DxfFile
    {
        // The records of the file as read by the handles their pointers name: those that name the handle h are Records from
        // Starts[h] to Starts[h + 1]. Handles are given from one on, so that a list by the handle is the smallest there is;
        // Records is null for a file whose handles lie far apart, which is walked whole instead.
        private sealed class NamedIndex
        {
            internal int[] Starts;
            internal int[] Records;
        }

        private NamedIndex _named;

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

        private NamedIndex IndexNamed()
        {
            var handles = new List<ulong>(_starts.Length);
            var records = new List<int>(_starts.Length);
            ulong most = 0;

            for (int i = 0; i < _starts.Length; i++)
            {
                var walk = new GroupWalk(Original(i));

                while (walk.Next(out int code, out int start, out int end))
                {
                    if ((IsPointer(code) || code == 1005) && TryHex(_bytes, start, end, out ulong handle))
                    {
                        handles.Add(handle);
                        records.Add(i);
                        most = Math.Max(most, handle);
                    }
                }
            }

            var index = new NamedIndex();

            if (most > 4UL * (ulong)_starts.Length + 1024UL)
            {
                return index;
            }

            // Counted, summed to where each handle's records end, then filled from the last backwards to where they begin.
            var starts = new int[(int)most + 2];

            foreach (ulong handle in handles)
            {
                starts[(int)handle]++;
            }

            for (int h = 1; h < starts.Length; h++)
            {
                starts[h] += starts[h - 1];
            }

            var named = new int[handles.Count];

            for (int k = handles.Count - 1; k >= 0; k--)
            {
                named[--starts[(int)handles[k]]] = records[k];
            }

            index.Starts = starts;
            index.Records = named;
            return index;
        }

        // Marks the places of the records as read that name a handle.
        private void PlacesNaming(ulong handle, bool[] places)
        {
            if (handle + 1 >= (ulong)_named.Starts.Length)
            {
                return;
            }

            for (int k = _named.Starts[(int)handle]; k < _named.Starts[(int)handle + 1]; k++)
            {
                places[_named.Records[k]] = true;
            }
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

            if (all || _named.Records == null)
            {
                Visit(first, end, asked);
                return;
            }

            // What is held back to be placed together is placed first, so that its places are among those written.
            EndBulkPlace();
            var places = new bool[_starts.Length];

            foreach (ulong handle in gone)
            {
                PlacesNaming(handle, places);
            }

            foreach (int place in _editedSlots ?? new List<int>())
            {
                places[place] = true;
            }

            for (int place = first; place < end; place++)
            {
                if (!places[place])
                {
                    continue;
                }

                added?.Clear();
                Visit(place, place + 1, asked);

                foreach (ulong handle in added ?? new List<ulong>())
                {
                    PlacesNaming(handle, places);
                }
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
