using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace GeometryHelper.Dxf
{
    internal sealed partial class DxfFile
    {
        #region Associative arrays copied from another drawing

        private const string AssocNetworkEntry = "ACAD_ASSOCNETWORK";

        /// <summary>
        /// Gives each associative array copied from another drawing its association, as AutoCAD 2021's <c>Insert</c>,
        /// <c>WblockCloneObjects</c> and <c>BindXrefs</c> bring it (measured on a rectangular, a polar and a path array): the
        /// action (ACDBASSOCACTION) with its body, its parameters and its dependencies, copied with handles of this drawing,
        /// listed in the associative network of the block the array's INSERT was copied into (one made where the block has
        /// none, and listed by the network of the named object dictionary) under the next index there; the INSERT and the
        /// blocks it draws by list the dependencies among their reactors. A dependency on what was not copied, as the path of
        /// a path array copied alone, is left out, and the action keeps the curve it holds, so that the array stands where it
        /// is and is still edited as an array. <paramref name="from"/> are the entities copied, those of the blocks brought
        /// among them, and <paramref name="to"/> their copies. Nothing within one drawing. A drawing that cannot hold the
        /// association (R12), or that keeps the network of a DWG unread, takes a static copy and says so
        /// (<see cref="DxfDatabase.CopyWarnings"/>).
        /// </summary>
        internal void CopyArrays(DxfFile origin, IReadOnlyList<DxfItem> from, IReadOnlyList<DxfItem> to)
        {
            if (ReferenceEquals(origin, this) || origin.Database == null || Database == null)
            {
                return;
            }

            var actions = new List<KeyValuePair<DxfItem, int>>();
            var met = new HashSet<DxfItem>();
            HashSet<ulong> unread = origin.Unread("ACDBASSOCDEPENDENCY", raw => raw.Handle);

            for (int i = 0; i < from.Count; i++)
            {
                if (from[i].Type != "INSERT")
                {
                    continue;
                }

                bool lost = false;

                foreach (string reactor in origin.ReactorsOf(from[i]))
                {
                    if (unread != null && TryHex(reactor, out ulong tie) && unread.Contains(tie))
                    {
                        lost = true;
                        continue;
                    }

                    DxfItem action = origin.ArrayActionOf(reactor);

                    if (action != null && met.Add(action))
                    {
                        actions.Add(new KeyValuePair<DxfItem, int>(action, i));
                    }
                }

                if (lost && DrawsItems(BlockNamed(origin.Database, origin.ValueOf(from[i], 2))))
                {
                    Losses?.BesideUnread();
                }
            }

            if (actions.Count == 0)
            {
                return;
            }

            if (!Supports(1015) || !HoldsObjects || !UsesHandles())
            {
                for (int i = 0; i < actions.Count; i++)
                {
                    Losses?.Body("associative array", true);
                }

                return;
            }

            // The layout of an array's action changed in R2013: across it, the objects are read from the other drawing as it
            // would be saved in this version, under the same handles: once for all the blocks of an Insert.
            DxfFile read =
                origin.Supports(1027) == Supports(1027) ? origin
                : Losses != null ? Losses.InVersion(origin, Version)
                : origin.Database.InVersion(Version);

            // What the pointers of the objects name: each entity copied, and each block an INSERT copied draws by.
            var entities = new Dictionary<ulong, DxfItem>();
            var records = new Dictionary<ulong, string>();
            var holders = new Dictionary<ulong, DxfItem>();
            var copies = new InsertCopies();

            for (int i = 0; i < from.Count; i++)
            {
                if (!TryHex(from[i].Handle ?? string.Empty, out ulong was) || was == 0)
                {
                    continue;
                }

                entities[was] = to[i];
                copies.Entity(from[i], to[i]);

                if (from[i].Type != "INSERT")
                {
                    continue;
                }

                DxfBlockTableRecord theirs = BlockNamed(origin.Database, origin.ValueOf(from[i], 2));
                DxfBlockTableRecord ours = BlockNamed(Database, ValueOf(to[i], 2));

                if (theirs != null && ours != null && TryHex(theirs.Handle ?? string.Empty, out ulong block))
                {
                    records[block] = ours.Handle;
                    holders[block] = ours.Item;
                }
            }

            string moved = MovesCopies ? Database.ModelSpace.Handle : null;
            var networks = new Dictionary<DxfItem, Additions>();
            HashSet<ulong> kept = Unread("ACDBASSOCNETWORK", raw => raw.Owner);
            int copied = 0;

            foreach (KeyValuePair<DxfItem, int> found in actions)
            {
                DxfItem insert = to[found.Value];

                if (kept != null && HasUnreadNetwork(Database.BlockTable.ByHandle(OwnerOf(insert)), kept))
                {
                    Losses?.BesideUnread();
                    continue;
                }

                bool alone = moved != null && OwnerOf(insert) == moved;
                CopyArray(read, found.Key, insert, alone, networks, entities, records, holders, copies);
                copied++;
            }

            // Each network's list is written once, however many arrays were copied into its block.
            foreach (KeyValuePair<DxfItem, Additions> network in networks)
            {
                AddToNetwork(network.Key, 360, network.Value.Handles);
            }

            GeometryHelperLog.Info(
                "DxfFile: "
                    + copied.ToString(CultureInfo.InvariantCulture)
                    + " associative arrays were copied with their associations."
            );
        }

        /// <summary>
        /// Set while <c>DxfDatabase.Insert</c> copies a drawing whose entities of model space it then moves.
        /// </summary>
        internal bool MovesCopies { get; set; }

        // A handle of each object of a class that a DWG gave and that was not read; null where there is none.
        private HashSet<ulong> Unread(string type, Func<Dwg.DwgRawObject, ulong> handle)
        {
            HashSet<ulong> found = null;

            foreach (Dwg.DwgRawObject raw in RawObjects ?? new List<Dwg.DwgRawObject>())
            {
                if (raw.Name == type)
                {
                    (found ?? (found = new HashSet<ulong>())).Add(handle(raw));
                }
            }

            return found;
        }

        // Whether a network an array copied into the block would be listed by is among those not read (their owners given), as
        // where the drawing has associative surfaces: a second of its name would take its place, and its records be lost.
        private bool HasUnreadNetwork(DxfBlockTableRecord block, HashSet<ulong> owners)
        {
            DxfDBObject own = DxfDynamicProperties.Entry(block?.ExtensionDictionary, AssocNetworkEntry);

            if (DxfDynamicProperties.Entry(own as DxfDBDictionary, AssocNetworkEntry) != null)
            {
                return false;
            }

            DxfDBObject top = DxfDynamicProperties.Entry(Database.NamedObjectsDictionary, AssocNetworkEntry);
            return (own != null && TryHex(own.Handle, out ulong held) && owners.Contains(held))
                || (top != null && TryHex(top.Handle, out ulong shared) && owners.Contains(shared));
        }

        // Whether a block may be the items of an array: an anonymous one that draws INSERTs and nothing else, which a dynamic
        // block's seldom is.
        private static bool DrawsItems(DxfBlockTableRecord block) =>
            block != null && IsAnonymous(block.Name) && block.Any() && block.All(e => e is DxfBlockReference);

        private static DxfBlockTableRecord BlockNamed(DxfDatabase database, string name)
        {
            name = name?.Trim();
            return !string.IsNullOrEmpty(name) && database.BlockTable.Has(name) ? database.BlockTable[name] : null;
        }

        // The action of an associative array a reactor belongs to: the reactor a dependency, its owner an action with the body
        // of an array; null for any other.
        private DxfItem ArrayActionOf(string reactor)
        {
            DxfItem dependency = ObjectItem(reactor);

            if (dependency == null || dependency.Type != "ACDBASSOCDEPENDENCY")
            {
                return null;
            }

            DxfItem action = ObjectItem(OwnerOf(dependency) ?? string.Empty);

            if (action == null || action.Type != "ACDBASSOCACTION")
            {
                return null;
            }

            foreach (DxfTypedValue group in TailOf(action, 0))
            {
                if (group.TypeCode == 360 && ObjectItem(group.Value.Trim())?.Type == "ACDBASSOCARRAYACTIONBODY")
                {
                    return action;
                }
            }

            return null;
        }

        // The actions of the items of an array changed one by one (ARRAYEDIT's Replace): those owning a body of changes that
        // an item of the array's body points to, each once, in the order the items name them.
        private List<DxfItem> ModifyActionsOf(DxfItem action)
        {
            var found = new List<DxfItem>();

            foreach (DxfTypedValue owned in TailOf(action, 0))
            {
                if (owned.TypeCode != 360 || !(ObjectItem(owned.Value.Trim()) is DxfItem body))
                {
                    continue;
                }

                if (body.Type != "ACDBASSOCARRAYACTIONBODY")
                {
                    continue;
                }

                foreach (DxfTypedValue group in TailOf(body, 0))
                {
                    if (
                        group.TypeCode == 330
                        && ObjectItem(group.Value.Trim()) is DxfItem changes
                        && changes.Type == "ACDBASSOCARRAYMODIFYACTIONBODY"
                        && ObjectItem(OwnerOf(changes) ?? string.Empty) is DxfItem changed
                        && !found.Contains(changed)
                    )
                    {
                        found.Add(changed);
                    }
                }
            }

            return found;
        }

        // Copies the action of one array with those of its changed items, written together as they point at one another. One
        // whose INSERT is moved after comes alone, tied to no path copied with it: a path array holds where its path is in the
        // drawing's own coordinates, which moving the INSERT does not move, and AutoCAD 2021 would neither edit it nor stand
        // it on the path. Without the path it is edited where it is, as what AutoCAD's own MOVE of the array leaves.
        private void CopyArray(
            DxfFile read,
            DxfItem action,
            DxfItem insert,
            bool alone,
            Dictionary<DxfItem, Additions> networks,
            Dictionary<ulong, DxfItem> entities,
            Dictionary<ulong, string> records,
            Dictionary<ulong, DxfItem> holders,
            InsertCopies copies
        )
        {
            DxfBlockTableRecord space = Database.BlockTable.ByHandle(OwnerOf(insert));

            if (read.ObjectItem(action.Handle) == null || space == null)
            {
                return;
            }

            var actions = new List<DxfItem> { read.ObjectItem(action.Handle) };
            actions.AddRange(read.ModifyActionsOf(actions[0]));
            var units = new List<Unit>(actions.Count);
            var dropped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var kept = new List<KeyValuePair<string, ulong>>();
            bool untied = false;

            foreach (DxfItem source in actions)
            {
                var unit = new Unit(null, source, null);
                Collect(read, source, null, unit);
                units.Add(unit);
                var ties = new List<KeyValuePair<string, ulong>>();

                // A dependency on what was not copied is left out.
                for (int i = unit.Order.Count - 1; i >= 0; i--)
                {
                    DxfItem item = unit.Order[i];

                    if (item.Type != "ACDBASSOCDEPENDENCY" || !TryHex(item.Handle, out ulong handle))
                    {
                        continue;
                    }

                    bool follows =
                        TryHex(read.DependedOn(item), out ulong on)
                        && (entities.ContainsKey(on) || records.ContainsKey(on));

                    if (
                        follows
                        && alone
                        && entities.TryGetValue(on, out DxfItem copy)
                        && !ReferenceEquals(copy, insert)
                    )
                    {
                        follows = false;
                        untied = true;
                    }

                    if (follows)
                    {
                        ties.Add(new KeyValuePair<string, ulong>(unit.Made[handle], on));
                    }
                    else
                    {
                        dropped.Add(unit.Made[handle]);
                        unit.Order.RemoveAt(i);
                        unit.Made.Remove(handle);
                    }
                }

                ties.Reverse();
                kept.AddRange(ties);
            }

            if (untied)
            {
                Losses?.MovedPathArray();
            }

            DxfItem network = NetworkOf(space, read);
            var made = new Dictionary<ulong, string>(records);

            foreach (DxfItem source in actions)
            {
                if (TryHex(read.OwnerOf(source) ?? string.Empty, out ulong theirs) && theirs != 0)
                {
                    made[theirs] = network.Handle;
                }
            }

            WriteUnits(read, copies, made, units, out _);

            if (!networks.TryGetValue(network, out Additions added))
            {
                networks.Add(network, added = new Additions(NextIndex(network)));
            }

            for (int i = 0; i < actions.Count; i++)
            {
                TryHex(actions[i].Handle, out ulong key);
                DxfItem copied = ObjectItem(units[i].Made[key]);
                SetAction(copied, added.Next + added.Handles.Count, dropped);
                added.Handles.Add(copied.Handle);
            }

            foreach (KeyValuePair<string, ulong> tie in kept)
            {
                SetUpToDate(ObjectItem(tie.Key));
                SetReactor(entities.TryGetValue(tie.Value, out DxfItem on) ? on : holders[tie.Value], tie.Key, true);
            }
        }

        // The actions to be listed by a network, and the index the first of them takes there.
        private sealed class Additions
        {
            internal Additions(int next) => Next = next;

            internal int Next { get; }

            internal List<string> Handles { get; } = new List<string>();
        }

        // What an ACDBASSOCDEPENDENCY depends on: the first pointer (330) of its subclass.
        private string DependedOn(DxfItem dependency)
        {
            bool inside = false;

            foreach (DxfTypedValue group in TailOf(dependency, 0))
            {
                if (group.TypeCode == 100)
                {
                    inside = group.Value.Trim() == "AcDbAssocDependency";
                }
                else if (inside && group.TypeCode == 330)
                {
                    return group.Value.Trim();
                }
            }

            return string.Empty;
        }

        // A dependency's status is the second whole number of its subclass: 0, up to date, as SetAction gives the action.
        private void SetUpToDate(DxfItem dependency)
        {
            List<DxfTypedValue> tail = TailOf(dependency, 0);
            int at = tail.FindIndex(g => g.TypeCode == 100 && g.Value.Trim() == "AcDbAssocDependency") + 2;

            if (at < 2 || at >= tail.Count || tail[at].TypeCode != 90 || Whole(tail[at]) == 0)
            {
                return;
            }

            var groups = new List<KeyValuePair<int, string>>(tail.Count);

            foreach (DxfTypedValue group in tail)
            {
                groups.Add(new KeyValuePair<int, string>(group.TypeCode, group.Value));
            }

            groups[at] = Number(90, 0);
            ReplaceTail(dependency, 0, groups);
        }

        // Gives a copied action its index in the network and takes out of its list the dependencies left out. It is up to date
        // (status 0), as AutoCAD 2021 leaves its own copies: AutoCAD saves one into R2000 and R2004 as changed, to be evaluated
        // by the network that lists it, and one so marked that no network lists is not evaluated when it is edited. Past its
        // subclass it holds the version, the status, the network, the body, its index, the greatest index of a dependency, the
        // count of them and their handles.
        private void SetAction(DxfItem action, int index, HashSet<string> dropped)
        {
            List<DxfTypedValue> tail = TailOf(action, 0);
            int at = tail.FindIndex(g => g.TypeCode == 100 && g.Value.Trim() == "AcDbAssocAction") + 1;

            if (at <= 0 || at + 6 >= tail.Count || tail[at + 4].TypeCode != 90 || tail[at + 6].TypeCode != 90)
            {
                return;
            }

            var groups = new List<KeyValuePair<int, string>>(tail.Count);

            foreach (DxfTypedValue group in tail)
            {
                groups.Add(new KeyValuePair<int, string>(group.TypeCode, group.Value));
            }

            int count = Whole(tail[at + 6]);
            int left = count;

            for (int i = Math.Min(at + 6 + count, groups.Count - 1); i > at + 6; i--)
            {
                // A pointer at a dependency left out was written null (0).
                if (groups[i].Value.Trim() == "0" || dropped.Contains(groups[i].Value.Trim()))
                {
                    groups.RemoveAt(i);
                    left--;
                }
            }

            if (Whole(tail[at + 1]) != 0)
            {
                groups[at + 1] = Number(90, 0);
            }

            groups[at + 4] = Number(90, index);
            groups[at + 6] = Number(90, left);
            ReplaceTail(action, 0, groups);
        }

        private static int Whole(DxfTypedValue group) =>
            int.TryParse(group.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
                ? value
                : 0;

        private static KeyValuePair<int, string> Number(int code, int value) =>
            new KeyValuePair<int, string>(code, value.ToString(CultureInfo.InvariantCulture));

        // Lists actions (360) or a network (330) at the end of a network's list, each under the next index there: past
        // AcDbAssocNetwork the network holds 0, the greatest index given, the count and the pointers.
        private void AddToNetwork(DxfItem network, int code, IReadOnlyList<string> handles)
        {
            List<DxfTypedValue> tail = TailOf(network, 0);
            int at = tail.FindIndex(g => g.TypeCode == 100 && g.Value.Trim() == "AcDbAssocNetwork") + 1;
            var groups = new List<KeyValuePair<int, string>>(tail.Count + handles.Count);

            foreach (DxfTypedValue group in tail)
            {
                groups.Add(new KeyValuePair<int, string>(group.TypeCode, group.Value));
            }

            int count = Whole(tail[at + 2]);
            groups[at + 1] = Number(90, Whole(tail[at + 1]) + handles.Count);
            groups[at + 2] = Number(90, count + handles.Count);
            groups.InsertRange(at + 3 + count, handles.Select(h => new KeyValuePair<int, string>(code, h)));
            ReplaceTail(network, 0, groups);
        }

        // The associative network of a block: under ACAD_ASSOCNETWORK of a dictionary of the same name in the block record's
        // extension dictionary. One made is listed by the network of the named object dictionary, made where there is none.
        private DxfItem NetworkOf(DxfBlockTableRecord block, DxfFile origin)
        {
            origin.CopyClass(this, "ACDBASSOCNETWORK");
            block.CreateExtensionDictionary();
            DxfDBDictionary entry = DictionaryIn(block.ExtensionDictionary);
            DxfDBObject held = DxfDynamicProperties.Entry(entry, AssocNetworkEntry);

            if (held?.Item != null)
            {
                return held.Item;
            }

            DxfDBDictionary shared = DictionaryIn(Database.NamedObjectsDictionary);
            DxfItem top = DxfDynamicProperties.Entry(shared, AssocNetworkEntry)?.Item ?? AddNetwork(shared, "0", 0);
            DxfItem made = AddNetwork(entry, top.Handle, NextIndex(top));
            AddToNetwork(top, 330, new[] { made.Handle });
            return made;
        }

        // The index the next action or network listed by a network takes.
        private int NextIndex(DxfItem network)
        {
            List<DxfTypedValue> tail = TailOf(network, 0);
            return Whole(tail[tail.FindIndex(g => g.TypeCode == 100 && g.Value.Trim() == "AcDbAssocNetwork") + 2]) + 1;
        }

        // An empty network as AutoCAD 2021 writes one: an action of no body at version 2 (1 before R2013), its network and
        // its index there, then the list.
        private DxfItem AddNetwork(DxfDBDictionary dictionary, string network, int index) =>
            dictionary.Add(AssocNetworkEntry, "ACDBASSOCNETWORK", b =>
            {
                bool later = Supports(1027);
                b.Group(100, "AcDbAssocAction");
                b.Group(90, later ? "2" : "1");
                b.Group(90, "0");
                b.Group(330, network);
                b.Group(360, "0");
                b.Group(90, index.ToString(CultureInfo.InvariantCulture));

                for (int i = 0; i < (later ? 6 : 2); i++)
                {
                    b.Group(90, "0");
                }

                b.Group(100, "AcDbAssocNetwork");

                for (int i = 0; i < 4; i++)
                {
                    b.Group(90, "0");
                }
            });

        private static DxfDBDictionary DictionaryIn(DxfDBDictionary holder) =>
            DxfDynamicProperties.Entry(holder, AssocNetworkEntry) as DxfDBDictionary
            ?? (DxfDBDictionary)DxfDBObject.OfObject(holder.Add(AssocNetworkEntry, "DICTIONARY", b =>
                    {
                        b.Group(100, "AcDbDictionary");
                        b.Group(281, "1");
                    }));

        #endregion
    }
}
