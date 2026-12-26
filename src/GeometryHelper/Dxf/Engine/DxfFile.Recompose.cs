using System;
using System.Collections.Generic;
using System.Linq;

namespace GeometryHelper.Dxf
{
    // The record work of putting an annotative entity of an R2000 to R2007 decomposition back together
    // (DxfDatabase.Recompose.cs says which and when).
    internal sealed partial class DxfFile
    {
        /// <summary>Adds a warning to those of the file, and logs it.</summary>
        internal void Warn(string said)
        {
            Warnings = Warnings.Concat(new[] { said }).ToArray();
            GeometryHelperLog.Warn("DxfDatabase: " + said);
        }

        /// <summary>The handle of the entry of a name in the root dictionary; null where it has none.</summary>
        internal string RootEntry(string name) => HoldsObjects ? Entry(RootDictionary(), name) : null;

        /// <summary>
        /// The records of a copy of an entity written as the entity an INSERT of its decomposition stands for: the copy's own
        /// records, with the INSERT's handle, owner and paper space, on the layer given, the reactors those of the copy and
        /// those given, and the extension dictionary the one given; an ATTRIB or a SEQEND that follows is owned by the
        /// INSERT's handle, a SEQEND on the layer. Nothing is written yet.
        /// </summary>
        internal List<Rec> RecordsInPlaceOf(
            DxfItem insert,
            DxfItem copy,
            string layer,
            IEnumerable<string> reactors,
            string dictionary
        )
        {
            Rec stands = RecordsOf(insert)[0];
            List<Rec> from = RecordsOf(copy);
            string handle = insert.Handle;
            string owner = OwnerOf(insert);
            Rec head = from[0];
            List<Pair> pairs = PairsOf(head);
            int data = DataAt(head, pairs);
            var kept = new List<string>();
            var said = new List<Pair>(PairsOf(stands));
            var theirs = new List<Pair>();
            bool braced = false;

            // The INSERT's paper space (67) and layout (410), which stand in the part all entities have.
            foreach (Pair pair in said)
            {
                if (pair.Code == 67 || pair.Code == 410)
                {
                    theirs.Add(pair);
                }
                else if (pair.Code == 1001)
                {
                    break;
                }
            }

            foreach (string reactor in reactors)
            {
                if (!kept.Contains(reactor, StringComparer.OrdinalIgnoreCase))
                {
                    kept.Add(reactor);
                }
            }

            var b = new Builder(this);
            b.Raw(head, pairs[0]);
            bool owned = false;
            bool placed = false;

            for (int i = 1; i < pairs.Count; i++)
            {
                Pair pair = pairs[i];

                if (i < data && pair.Code == 102)
                {
                    string group = Text(head, pair).Trim();

                    if (group == "{ACAD_REACTORS" || group == "{ACAD_XDICTIONARY")
                    {
                        // Written anew after the handle.
                        do
                        {
                            i++;
                        } while (i < data && pairs[i].Code != 102);

                        continue;
                    }

                    braced = group.StartsWith("{", StringComparison.Ordinal);
                    b.Raw(head, pair);
                    continue;
                }

                if (i < data && !braced && pair.Code == 5)
                {
                    b.Group(5, handle);

                    if (kept.Count > 0)
                    {
                        b.Group(102, "{ACAD_REACTORS");

                        foreach (string reactor in kept)
                        {
                            b.Group(330, reactor);
                        }

                        b.Group(102, "}");
                    }

                    if (dictionary != null)
                    {
                        b.Group(102, "{ACAD_XDICTIONARY");
                        b.Group(360, dictionary);
                        b.Group(102, "}");
                    }

                    continue;
                }

                if (i < data && !braced && (pair.Code == 67 || pair.Code == 410))
                {
                    continue;
                }

                if (i < data && !braced && pair.Code == 330 && !owned)
                {
                    owned = true;
                    b.Group(330, owner);
                    continue;
                }

                if (i < data && !braced && pair.Code == 8 && !placed)
                {
                    placed = true;

                    foreach (Pair one in theirs)
                    {
                        b.Raw(stands, one);
                    }

                    b.Group(8, layer);
                    continue;
                }

                b.Raw(head, pair);
            }

            var records = new List<Rec> { b.Done(head.Type) };

            for (int r = 1; r < from.Count; r++)
            {
                Rec follower = from[r];

                if (WithGroup(follower, 330, handle, false, out Rec repointed))
                {
                    follower = repointed;
                }

                if (follower.Type == "SEQEND" && WithGroup(follower, 8, layer, false, out Rec moved))
                {
                    follower = moved;
                }

                records.Add(follower);
            }

            return records;
        }

        /// <summary>
        /// Writes records into the place of an INSERT, once the block that held the copy they were made of is gone: the
        /// handles of the records that follow it are in use again.
        /// </summary>
        internal void PutInPlaceOf(DxfItem insert, List<Rec> records)
        {
            Editable(insert);
            RetireFollowers(insert);
            SetRecords(insert, records);
            insert.Changed(records[0].Type);
            insert.ReplaceWrapper(null);

            foreach (Rec record in records)
            {
                if (HandleOf(record, out ulong handle))
                {
                    _removed?.Remove(handle);
                }
            }

            EntityEdited(insert);
        }

        /// <summary>
        /// Gives an entity an associative HATCH is bounded by the HATCH among its reactors once, in the place of the
        /// reactors that name no object: those of the copies of a decomposition, which are gone.
        /// </summary>
        internal void React(DxfItem item, string hatch, ICollection<string> gone)
        {
            Rec record = RecordsOf(item)[0];
            List<Pair> pairs = PairsOf(record);
            var b = new Builder(this);
            bool inside = false;
            bool has = false;
            bool any = false;

            for (int i = 0; i < pairs.Count; i++)
            {
                Pair pair = pairs[i];
                string said = pair.Code == 102 || (inside && pair.Code == 330) ? Text(record, pair).Trim() : null;

                if (pair.Code == 102)
                {
                    if (inside && !has)
                    {
                        b.Group(330, hatch);
                        has = any = true;
                    }

                    inside = said == "{ACAD_REACTORS";
                }
                else if (said != null)
                {
                    if (said == "0" || gone.Contains(said))
                    {
                        any = true;
                        continue;
                    }

                    has |= string.Equals(said, hatch, StringComparison.OrdinalIgnoreCase);
                }

                b.Raw(record, pair);
            }

            if (any)
            {
                Editable(item);
                SetRecords(item, new List<Rec> { b.Done(record.Type) });
            }
        }

        /// <summary>Points every group 330 of a record of an object at another handle where it points at one: its owner and its reactors.</summary>
        internal void Repoint(DxfItem item, string from, string to)
        {
            Rec record = RecordsOf(item)[0];
            List<Pair> pairs = PairsOf(record);
            int data = DataAt(record, pairs);
            var b = new Builder(this);
            bool any = false;

            for (int i = 0; i < pairs.Count; i++)
            {
                Pair pair = pairs[i];

                if (
                    i > 0
                    && i < data
                    && pair.Code == 330
                    && string.Equals(Text(record, pair).Trim(), from, StringComparison.OrdinalIgnoreCase)
                )
                {
                    b.Group(330, to);
                    any = true;
                }
                else
                {
                    b.Raw(record, pair);
                }
            }

            if (any)
            {
                Editable(item);
                SetRecords(item, new List<Rec> { b.Done(record.Type) });
            }
        }
    }
}
