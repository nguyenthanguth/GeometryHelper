using System;
using System.Collections.Generic;
using System.Globalization;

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
        /// association (R12) takes a static copy and says so (<see cref="DxfDatabase.CopyWarnings"/>).
        /// </summary>
        internal void CopyArrays(DxfFile origin, IReadOnlyList<DxfItem> from, IReadOnlyList<DxfItem> to)
        {
            if (ReferenceEquals(origin, this) || origin.Database == null || Database == null)
            {
                return;
            }

            var actions = new List<KeyValuePair<DxfItem, int>>();
            var met = new HashSet<DxfItem>();

            for (int i = 0; i < from.Count; i++)
            {
                if (from[i].Type != "INSERT")
                {
                    continue;
                }

                foreach (string reactor in origin.ReactorsOf(from[i]))
                {
                    DxfItem action = origin.ArrayActionOf(reactor);

                    if (action != null && met.Add(action))
                    {
                        actions.Add(new KeyValuePair<DxfItem, int>(action, i));
                    }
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
            // would be saved in this version, under the same handles.
            DxfFile read = origin.Supports(1027) == Supports(1027) ? origin : origin.Database.InVersion(Version);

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
            int copied = 0;

            foreach (KeyValuePair<DxfItem, int> found in actions)
            {
                DxfItem insert = to[found.Value];

                // A path array holds where its items and its path are in the drawing's own coordinates, which moving its
                // INSERT does not move: AutoCAD 2021 then no longer makes it follow its path, so it comes without the tie.
                if (moved != null && OwnerOf(insert) == moved && origin.IsPathArray(found.Key))
                {
                    Losses?.MovedPathArray();
                    continue;
                }

                CopyArray(origin, read, found.Key, insert, entities, records, holders, copies);
                copied++;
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

        private bool IsPathArray(DxfItem action)
        {
            foreach (DxfTypedValue group in TailOf(action, 0))
            {
                if (
                    group.TypeCode == 360
                    && ObjectItem(group.Value.Trim()) is DxfItem body
                    && body.Type == "ACDBASSOCARRAYACTIONBODY"
                )
                {
                    return TailOf(body, 0)
                        .Exists(g => g.TypeCode == 1 && g.Value.Trim() == "AcDbAssocArrayPathParameters");
                }
            }

            return false;
        }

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

        // Copies the action of one array with those of its changed items, written together as they point at one another.
        private void CopyArray(
            DxfFile origin,
            DxfFile read,
            DxfItem action,
            DxfItem insert,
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

                    if (
                        TryHex(read.DependedOn(item), out ulong on)
                        && (entities.ContainsKey(on) || records.ContainsKey(on))
                    )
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

            for (int i = 0; i < actions.Count; i++)
            {
                TryHex(actions[i].Handle, out ulong key);
                DxfItem copied = ObjectItem(units[i].Made[key]);
                SetAction(copied, AddToNetwork(network, 360, copied.Handle), dropped);
            }

            foreach (KeyValuePair<string, ulong> tie in kept)
            {
                SetReactor(entities.TryGetValue(tie.Value, out DxfItem on) ? on : holders[tie.Value], tie.Key, true);
            }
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

        // Gives a copied action its index in the network and takes out of its list the dependencies left out. Past its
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

        // Lists an action (360) or a network (330) at the end of a network's list and gives the index it takes there: past
        // AcDbAssocNetwork the network holds 0, the greatest index given, the count and the pointers.
        private int AddToNetwork(DxfItem network, int code, string handle)
        {
            List<DxfTypedValue> tail = TailOf(network, 0);
            int at = tail.FindIndex(g => g.TypeCode == 100 && g.Value.Trim() == "AcDbAssocNetwork") + 1;
            var groups = new List<KeyValuePair<int, string>>(tail.Count + 1);

            foreach (DxfTypedValue group in tail)
            {
                groups.Add(new KeyValuePair<int, string>(group.TypeCode, group.Value));
            }

            int index = Whole(tail[at + 1]) + 1;
            int count = Whole(tail[at + 2]);
            groups[at + 1] = Number(90, index);
            groups[at + 2] = Number(90, count + 1);
            groups.Insert(at + 3 + count, new KeyValuePair<int, string>(code, handle));
            ReplaceTail(network, 0, groups);
            return index;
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
            AddToNetwork(top, 330, made.Handle);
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
