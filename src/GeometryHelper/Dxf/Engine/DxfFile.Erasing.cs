using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace GeometryHelper.Dxf
{
    // What erasing an entity does to the records that name it among its reactors, as AutoCAD 2021 does at ERASE: the
    // dimension or leader tied to it, the hatch that follows it, and the associative actions that depend on it. The work is
    // done from the entity's own list of reactors, so that erasing 10 000 entities searches the drawing for nothing.
    internal sealed partial class DxfFile
    {
        /// <summary>A dimension or leader as it was tied before an erasure, for OOPS to tie it again.</summary>
        private sealed class Untied
        {
            internal IReadOnlyList<DxfOsnapPointRef> References;
            internal readonly List<string> Reactors = new List<string>();
        }

        // By the handle of the dimension or leader, of the hatch, and of the dependency; null until an erasure needs one.
        private Dictionary<string, Untied> _untied;
        private Dictionary<string, List<List<string>>> _unfollowed;
        private Dictionary<string, string> _erasedDependencies;

        /// <summary>
        /// How many groups of 2D constraints were taken out of the drawing because an entity they held was erased: AutoCAD 2021
        /// cuts such a group to what is left, which is not done here, so the whole group goes. A DWG saved names them as left out.
        /// </summary>
        internal int ConstraintGroupsDropped { get; private set; }

        /// <summary>Sees to what names an entity about to be removed, while it is still there.</summary>
        private void LetGo(DxfItem item)
        {
            List<string> reactors = ReactorsOf(item);

            if (reactors.Count == 0 || Database == null || item.Space == null)
            {
                return;
            }

            DxfDatabase database = Database;
            string erased = DxfEntity.Of(item).Handle;

            foreach (string reactor in reactors)
            {
                DxfItem named = ObjectItem(reactor);

                if (named != null)
                {
                    switch (named.Type)
                    {
                        case "DIMASSOC":
                            Untie((DxfDimAssoc)DxfDBObject.OfObject(named), erased);
                            break;
                        case "ACDBASSOCDEPENDENCY":
                        case "ACDBASSOCGEOMDEPENDENCY":
                            LetGoDependency(named, item);
                            break;
                    }
                }
                else if (database.TryGetObject(reactor, out DxfDBObject found) && found is DxfHatch hatch)
                {
                    Unfollow(hatch, erased);
                }
            }
        }

        private bool IsThere(string handle, string erased) =>
            !DxfDatabase.SameHandle(handle, erased)
            && Database.TryGetObject(handle, out DxfDBObject found)
            && !found.IsErased;

        // Whether every object a point of a dimension is snapped to is there, those of the nested blocks and of its last points
        // among them.
        private bool IsThere(DxfOsnapPointRef reference, string erased)
        {
            for (DxfOsnapPointRef at = reference; at != null; at = at.LastPointReference)
            {
                IEnumerable<string> named = at
                    .PathHandles.Concat(at.IntersectionPathHandles)
                    .Concat(new[] { at.ViewportHandle, at.ObjectHandle, at.IntersectionObjectHandle });

                if (named.Any(h => h != null && !IsThere(h, erased)))
                {
                    return false;
                }
            }

            return true;
        }

        private static IEnumerable<string> ObjectsOf(IEnumerable<DxfOsnapPointRef> references)
        {
            foreach (DxfOsnapPointRef reference in references)
            {
                for (DxfOsnapPointRef at = reference; at != null; at = at.LastPointReference)
                {
                    foreach (string handle in at.PathHandles.Concat(at.IntersectionPathHandles))
                    {
                        yield return handle;
                    }

                    foreach (string handle in new[] { at.ViewportHandle, at.ObjectHandle, at.IntersectionObjectHandle })
                    {
                        if (handle != null)
                        {
                            yield return handle;
                        }
                    }
                }
            }
        }

        // A point of a DIMASSOC may name an object that does not name the DIMASSOC back, a line in a block it measures through
        // an insert: one pass over the objects as the drawing is cleaned for saving, so that no DIMASSOC written names what
        // was removed.
        private void LetGoOfGone(HashSet<ulong> gone)
        {
            if (Database == null)
            {
                return;
            }

            var stale = new List<ulong>();

            foreach (Section section in _sections)
            {
                if (section.Name != "OBJECTS")
                {
                    continue;
                }

                VisitInside(section, (Rec record, out Rec? now) =>
                {
                    now = null;

                    if (record.Type != "DIMASSOC")
                    {
                        return false;
                    }

                    ulong own = 0;
                    bool names = false;

                    foreach (Pair pair in PairsOf(record))
                    {
                        if (
                            (pair.Code == 5 || pair.Code == 331 || pair.Code == 332)
                            && TryHex(record.Bytes, pair.ValueStart, pair.ValueEnd, out ulong handle)
                        )
                        {
                            if (pair.Code == 5)
                            {
                                own = handle;
                            }
                            else
                            {
                                names |= gone.Contains(handle);
                            }
                        }
                    }

                    if (names && !gone.Contains(own))
                    {
                        stale.Add(own);
                    }

                    return false;
                });
            }

            foreach (ulong handle in stale)
            {
                DxfItem named = ObjectItem(handle.ToString("X", CultureInfo.InvariantCulture));

                if (named != null)
                {
                    Untie((DxfDimAssoc)DxfDBObject.OfObject(named), null);
                }
            }
        }

        // Takes the points snapped to what is erased (or gone already) out of a DIMASSOC, and the DIMASSOC where none is left,
        // with the extension dictionary it leaves empty, as AutoCAD 2021 writes the dimension after ERASE.
        private void Untie(DxfDimAssoc assoc, string erased)
        {
            if (
                !Database.TryGetObject(assoc.DimensionHandle, out DxfDBObject owner)
                || !(owner is DxfEntity entity)
                || entity.IsErased
                || DxfDatabase.SameHandle(entity.Handle, erased)
            )
            {
                return;
            }

            IReadOnlyList<DxfOsnapPointRef> references = assoc.PointReferences;
            var kept = references.Where(r => IsThere(r, erased)).ToList();

            if (kept.Count == references.Count)
            {
                return;
            }

            _untied = _untied ?? new Dictionary<string, Untied>(StringComparer.OrdinalIgnoreCase);

            if (!_untied.TryGetValue(entity.Handle, out Untied was))
            {
                _untied.Add(entity.Handle, was = new Untied { References = references });
            }

            var needed = new HashSet<string>(ObjectsOf(kept), StringComparer.OrdinalIgnoreCase);
            string handle = assoc.Handle;

            foreach (string tied in ObjectsOf(references).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
            {
                if (
                    !needed.Contains(tied)
                    && Database.TryGetObject(tied, out DxfDBObject target)
                    && !target.IsErased
                    && target.GetPersistentReactorIds().Any(r => DxfDatabase.SameHandle(r, handle))
                )
                {
                    was.Reactors.Add(tied);
                    SetReactor(target.Item, handle, false);
                }
            }

            if (kept.Count == 0)
            {
                DxfDimension.Release(entity, assoc);
            }
            else
            {
                assoc.Rewrite(DxfDimAssoc.Body(entity.Handle, kept));
            }
        }

        // A hatch whose outer boundary goes follows nothing any more; one whose island goes loses that loop and follows the
        // others, its seed points dropped (measured in AutoCAD 2021, which brings back the first on OOPS and not the second).
        private void Unfollow(DxfHatch hatch, string erased)
        {
            if (hatch.IsErased || !hatch.Associative)
            {
                return;
            }

            List<List<string>> sources = hatch.LoopSources();
            var hit = new List<int>();

            for (int i = 0; i < sources.Count; i++)
            {
                if (sources[i].Any(h => DxfDatabase.SameHandle(h, erased)))
                {
                    hit.Add(i);
                }
            }

            if (hit.Count == 0)
            {
                return;
            }

            if (hit.Count == sources.Count || hit.Any(i => (hatch.LoopTypeAt(i) & DxfHatchLoopTypes.External) != 0))
            {
                _unfollowed = _unfollowed
                    ?? new Dictionary<string, List<List<string>>>(StringComparer.OrdinalIgnoreCase);

                if (!_unfollowed.ContainsKey(hatch.Handle))
                {
                    _unfollowed.Add(hatch.Handle, sources);
                }

                hatch.Associative = false;
                return;
            }

            hatch.Associative = false;

            for (int i = hit.Count - 1; i >= 0; i--)
            {
                sources.RemoveAt(hit[i]);
                hatch.RemoveLoopAt(hit[i]);
            }

            while (hatch.NumSeedPoints > 0)
            {
                hatch.RemoveSeedPointAt(hatch.NumSeedPoints - 1);
            }

            hatch.SetAssociatedObjects(sources.Select(loop => Present(loop, erased)).ToList());
        }

        private IReadOnlyList<DxfEntity> Present(List<string> handles, string erased) =>
            handles.Where(h => IsThere(h, erased)).Select(h => (DxfEntity)Database.GetObject(h)).ToList();

        // A dependency of an associative array, of a group of 2D constraints or of a centre mark or line on an entity erased.
        private void LetGoDependency(DxfItem dependency, DxfItem item)
        {
            DxfItem action = ObjectItem(OwnerOf(dependency));

            if (action == null)
            {
                return;
            }

            if (action.Type == "ACDBASSOC2DCONSTRAINTGROUP")
            {
                // Those of a block definition belong to its dynamic block, whose own code sees to them.
                if (
                    Database.TryGetObject(DxfEntity.Of(item).OwnerHandle, out DxfDBObject block)
                    && block is DxfBlockTableRecord record
                    && record.IsLayout
                )
                {
                    DropConstraintGroup(action);
                }

                return;
            }

            if (action.Type != "ACDBASSOCACTION")
            {
                return;
            }

            var bodies = TailOf(action, 0)
                .Where(g => g.TypeCode == 360)
                .Select(g => ObjectItem(g.Value.Trim())?.Type)
                .ToList();

            if (bodies.Contains("ACDBASSOCARRAYACTIONBODY"))
            {
                // The array depends on its own INSERT to write it (the second 290), and on its path to read it.
                if (WritesWhatItDependsOn(dependency))
                {
                    Unlist(ObjectItem(OwnerOf(action)), new[] { HandleOfObject(action) });
                    RemoveRecord(action);
                }
                else
                {
                    DropDependency(action, dependency);
                }
            }
            else if (bodies.Any(t => t == "AcDbCenterMarkActionBody" || t == "AcDbCenterLineActionBody"))
            {
                // AutoCAD keeps the dependency, naming what is erased, and marks it so: status 5.
                _erasedDependencies = _erasedDependencies
                    ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                string was = SetDependencyStatus(dependency, "5");

                if (was != null && was != "5")
                {
                    _erasedDependencies[HandleOfObject(dependency)] = was;
                }
            }
        }

        private static List<KeyValuePair<int, string>> Pairs(List<DxfTypedValue> groups) =>
            groups.Select(g => new KeyValuePair<int, string>(g.TypeCode, g.Value)).ToList();

        // The index of the first group after a subclass marker; -1 where the record has no such subclass.
        private static int After(List<DxfTypedValue> tail, string subclass)
        {
            int at = tail.FindIndex(g => g.TypeCode == 100 && g.Value.Trim() == subclass);
            return at < 0 ? -1 : at + 1;
        }

        private static int NumberIn(DxfTypedValue group) =>
            int.TryParse(group.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
                ? value
                : 0;

        private static KeyValuePair<int, string> Count(int value) =>
            new KeyValuePair<int, string>(90, value.ToString(CultureInfo.InvariantCulture));

        private bool WritesWhatItDependsOn(DxfItem dependency)
        {
            List<DxfTypedValue> tail = TailOf(dependency, 0);
            int at = After(tail, "AcDbAssocDependency");
            var flags = at < 0 ? new List<DxfTypedValue>() : tail.Skip(at).Where(g => g.TypeCode == 290).ToList();
            return flags.Count > 1 && flags[1].Value.Trim() == "1";
        }

        // Past AcDbAssocDependency come the class version and the status (90).
        private string SetDependencyStatus(DxfItem dependency, string status)
        {
            List<DxfTypedValue> tail = TailOf(dependency, 0);
            int at = After(tail, "AcDbAssocDependency") + 1;

            if (at < 1 || at >= tail.Count || tail[at].TypeCode != 90)
            {
                return null;
            }

            string was = tail[at].Value.Trim();
            List<KeyValuePair<int, string>> groups = Pairs(tail);
            groups[at] = new KeyValuePair<int, string>(90, status);
            ReplaceTail(dependency, 0, groups);
            return was;
        }

        // Takes actions out of a network's list: past AcDbAssocNetwork it holds a version, the greatest index given, the count
        // and the pointers. The greatest index stays, as AutoCAD leaves it.
        private void Unlist(DxfItem network, IReadOnlyList<string> handles)
        {
            if (network == null)
            {
                return;
            }

            List<DxfTypedValue> tail = TailOf(network, 0);
            int at = After(tail, "AcDbAssocNetwork");

            if (at < 0 || at + 2 >= tail.Count)
            {
                return;
            }

            List<KeyValuePair<int, string>> groups = Pairs(tail);
            int count = NumberIn(tail[at + 2]);
            int left = count;

            for (int i = Math.Min(at + 2 + count, groups.Count - 1); i > at + 2; i--)
            {
                if (handles.Any(h => DxfDatabase.SameHandle(h, groups[i].Value)))
                {
                    groups.RemoveAt(i);
                    left--;
                }
            }

            if (left != count)
            {
                groups[at + 2] = Count(left);
                ReplaceTail(network, 0, groups);
            }
        }

        // Takes a dependency out of its action (past AcDbAssocAction: version, status, network, body, index, greatest index of a
        // dependency, count and pointers), out of the parameters of the action that name it (330 = 0), and out of the drawing.
        private void DropDependency(DxfItem action, DxfItem dependency)
        {
            string dropped = HandleOfObject(dependency);
            List<DxfTypedValue> tail = TailOf(action, 0);
            int at = After(tail, "AcDbAssocAction");

            if (at < 0 || at + 6 >= tail.Count)
            {
                return;
            }

            List<KeyValuePair<int, string>> groups = Pairs(tail);
            int count = NumberIn(tail[at + 6]);
            int left = count;

            for (int i = Math.Min(at + 6 + count, groups.Count - 1); i > at + 6; i--)
            {
                if (DxfDatabase.SameHandle(groups[i].Value, dropped))
                {
                    groups.RemoveAt(i);
                    left--;
                }
            }

            groups[at + 6] = Count(left);
            ReplaceTail(action, 0, groups);

            foreach (KeyValuePair<int, string> owned in groups.Skip(at + 7 + left).Where(g => g.Key == 360))
            {
                if (ObjectItem(owned.Value.Trim()) is DxfItem parameter)
                {
                    List<DxfTypedValue> own = TailOf(parameter, 0);
                    int from = After(own, "AcDbAssocActionParam");
                    List<KeyValuePair<int, string>> changed = Pairs(own);
                    bool any = false;

                    for (int i = Math.Max(0, from); from >= 0 && i < changed.Count; i++)
                    {
                        if (changed[i].Key == 330 && DxfDatabase.SameHandle(changed[i].Value, dropped))
                        {
                            changed[i] = new KeyValuePair<int, string>(330, "0");
                            any = true;
                        }
                    }

                    if (any)
                    {
                        ReplaceTail(parameter, 0, changed);
                    }
                }
            }

            RemoveRecord(dependency);
        }

        // A group of 2D constraints, with the variables of its dimensional constraints alone, out of its network and the drawing;
        // its dependencies and their bodies, which it owns, go with it on saving.
        private void DropConstraintGroup(DxfItem group)
        {
            var owned = TailOf(group, 0)
                .Where(g => g.TypeCode == 360)
                .Select(g => ObjectItem(g.Value.Trim()))
                .Where(o => o != null)
                .ToList();
            var values = new HashSet<string>(
                owned.Where(o => o.Type == "ACDBASSOCVALUEDEPENDENCY").Select(HandleOfObject),
                StringComparer.OrdinalIgnoreCase
            );
            var variables = new List<DxfItem>();

            foreach (DxfItem value in owned.Where(o => o.Type == "ACDBASSOCVALUEDEPENDENCY"))
            {
                List<DxfTypedValue> tail = TailOf(value, 0);
                int at = After(tail, "AcDbAssocDependency");
                string on = at < 0 ? null : tail.Skip(at).FirstOrDefault(g => g.TypeCode == 330).Value?.Trim();

                if (
                    on != null
                    && ObjectItem(on) is DxfItem variable
                    && variable.Type == "ACDBASSOCVARIABLE"
                    && !variables.Contains(variable)
                    && ReactorsOf(variable).All(values.Contains)
                )
                {
                    variables.Add(variable);
                }
            }

            var gone = new List<DxfItem> { group };
            gone.AddRange(variables);
            Unlist(ObjectItem(OwnerOf(group)), gone.Select(HandleOfObject).ToList());

            foreach (DxfItem record in gone)
            {
                RemoveRecord(record);
            }

            ConstraintGroupsDropped++;
            GeometryHelperLog.Warn(
                "DxfFile: a group of 2D constraints holding an entity that was erased was taken out whole."
            );
        }

        /// <summary>
        /// Ties again what erasures untied, for the entities brought back, as AutoCAD's OOPS does: each dimension and leader to
        /// the points whose objects are there, each hatch to its boundaries once all are there.
        /// </summary>
        internal void TieAgain(IReadOnlyList<DxfEntity> back)
        {
            // A dimension erased before what it measures kept its DIMASSOC, which comes back naming what is still erased.
            foreach (DxfEntity entity in back)
            {
                if (entity is DxfDimension || entity is DxfLeader)
                {
                    DxfDBDictionary dictionary = entity.ExtensionDictionary;

                    if (dictionary != null && dictionary.Contains(DxfDimAssoc.Key))
                    {
                        if (dictionary.GetAt(DxfDimAssoc.Key) is DxfDimAssoc assoc)
                        {
                            Untie(assoc, null);
                        }
                    }
                }
            }

            foreach (string handle in Ordered(_untied))
            {
                TieAgain(handle, _untied[handle]);
            }

            foreach (string handle in Ordered(_unfollowed))
            {
                List<List<string>> sources = _unfollowed[handle];

                if (
                    Database.TryGetObject(handle, out DxfDBObject found)
                    && found is DxfHatch hatch
                    && !hatch.IsErased
                    && !hatch.Associative
                    && hatch.NumberOfLoops == sources.Count
                    && sources.All(loop => loop.All(h => IsThere(h, null)))
                )
                {
                    hatch.SetAssociatedObjects(sources.Select(loop => Present(loop, null)).ToList());
                    _unfollowed.Remove(handle);
                }
            }

            foreach (string handle in Ordered(_erasedDependencies))
            {
                if (ObjectItem(handle) is DxfItem dependency)
                {
                    List<DxfTypedValue> tail = TailOf(dependency, 0);
                    int at = After(tail, "AcDbAssocDependency");
                    string on = at < 0 ? null : tail.Skip(at).FirstOrDefault(g => g.TypeCode == 330).Value?.Trim();

                    if (on != null && IsThere(on, null))
                    {
                        SetDependencyStatus(dependency, _erasedDependencies[handle]);
                        _erasedDependencies.Remove(handle);
                    }
                }
            }
        }

        private static List<string> Ordered<T>(Dictionary<string, T> pending)
        {
            var handles = pending == null ? new List<string>() : pending.Keys.ToList();
            handles.Sort(StringComparer.Ordinal);
            return handles;
        }

        private void TieAgain(string handle, Untied was)
        {
            if (!Database.TryGetObject(handle, out DxfDBObject found) || !(found is DxfEntity owner) || owner.IsErased)
            {
                return;
            }

            DxfDBDictionary dictionary = owner.ExtensionDictionary;
            var now = new List<DxfOsnapPointRef>();

            if (dictionary != null && dictionary.Contains(DxfDimAssoc.Key))
            {
                now.AddRange(((DxfDimAssoc)dictionary.GetAt(DxfDimAssoc.Key)).PointReferences);
            }

            int before = now.Count;
            now.AddRange(
                was.References.Where(r => !now.Any(n => n.PointIndex == r.PointIndex) && IsThere(r, null)).ToList()
            );

            if (now.Count == before)
            {
                return;
            }

            now.Sort((a, b) => a.PointIndex.CompareTo(b.PointIndex));
            DxfDimAssoc assoc = DxfDimension.Tie(owner, now);

            foreach (string tied in was.Reactors)
            {
                if (IsThere(tied, null))
                {
                    SetReactor(((DxfDBObject)Database.GetObject(tied)).Item, assoc.Handle, true);
                }
            }

            if (now.Count == was.References.Count)
            {
                _untied.Remove(handle);
            }
        }

        /// <summary>
        /// Lets go of what was kept to tie again, as <see cref="ForgetUnerase"/> lets go of the rest, but for what involves an
        /// entity of the handles given.
        /// </summary>
        private void ForgetUntied(HashSet<ulong> keep)
        {
            bool Kept(string handle) => TryHex(handle.Trim(), out ulong key) && keep.Contains(key);

            foreach (string handle in Ordered(_untied))
            {
                if (!Kept(handle) && !ObjectsOf(_untied[handle].References).Any(Kept))
                {
                    _untied.Remove(handle);
                }
            }

            foreach (string handle in Ordered(_unfollowed))
            {
                if (!Kept(handle) && !_unfollowed[handle].Any(loop => loop.Any(Kept)))
                {
                    _unfollowed.Remove(handle);
                }
            }

            if (keep.Count == 0)
            {
                _erasedDependencies = null;
            }
        }
    }
}
