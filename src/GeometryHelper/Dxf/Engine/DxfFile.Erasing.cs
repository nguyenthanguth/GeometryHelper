using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace GeometryHelper.Dxf
{
    // What the erasure of an entity does to the records that name it among its reactors, as AutoCAD 2021 does at ERASE: the
    // dimension or leader tied to it, the hatch that follows it, and the associative actions that depend on it. It is done as
    // the drawing is cleaned for saving, with the groups, dictionaries and reactors that held the entity (Clean), and not in
    // Erase: a program that follows the erasure itself, as OpenCAD2D does after each edit, still finds the ties of the entity,
    // cuts a group of constraints as AutoCAD does, and leaves nothing to be let go here. The work is done from the entity's
    // own list of reactors, so that 10 000 entities erased search the drawing for nothing.
    internal sealed partial class DxfFile
    {
        /// <summary>A dimension or leader as it was tied before an erasure, for OOPS to tie it again.</summary>
        private sealed class Untied
        {
            internal IReadOnlyList<DxfOsnapPointRef> References = new List<DxfOsnapPointRef>();
            internal readonly List<string> Reactors = new List<string>();
        }

        // By the handle of the dimension or leader, of the hatch, and of the dependency; null until an erasure needs one.
        private Dictionary<string, Untied> _untied;
        private Dictionary<string, List<List<string>>> _unfollowed;
        private Dictionary<string, string> _erasedDependencies;

        /// <summary>
        /// How many groups of 2D constraints were taken out of the drawing whole because an entity they held was erased and
        /// their nodes are not read, so that they could not be cut to what is left. A DWG saved names them as left out.
        /// </summary>
        internal int ConstraintGroupsDropped { get; private set; }

        // The groups of 2D constraints an entity of which was erased or lost vertices, in the order met.
        private List<DxfItem> _toCut;

        // The polylines vertices were taken out of since the last saving.
        private List<DxfItem> _reshaped;

        // The entities erased since the last cleaning, in their order; null for none.
        private List<DxfItem> _toLetGo;

        /// <summary>Sees to what names the entities erased since the last cleaning, and to each DIMASSOC naming what is gone.</summary>
        private void LetGoOfRemoved(HashSet<ulong> gone)
        {
            List<DxfItem> erased = _toLetGo;
            _toLetGo = null;

            if (Database == null)
            {
                return;
            }

            foreach (DxfItem item in erased ?? new List<DxfItem>())
            {
                LetGo(item);
            }

            CutConstraintGroups();
            LetGoOfGone(gone);
        }

        private void LetGo(DxfItem item)
        {
            DxfDatabase database = Database;
            string erased = DxfEntity.Of(item).Handle;

            foreach (string reactor in ReactorsOf(item))
            {
                DxfItem named = ObjectItem(reactor);

                if (named != null)
                {
                    switch (named.Type)
                    {
                        case "ACDBASSOCDEPENDENCY":
                        case "ACDBASSOCGEOMDEPENDENCY":
                            // Whoever followed the erasure may have given the dependency another entity.
                            if (DxfDatabase.SameHandle(DependedOn(named), erased))
                            {
                                LetGoDependency(named, item);
                            }

                            break;
                    }
                }
                else if (
                    !WasRemoved(reactor)
                    && database.TryGetObject(reactor, out DxfDBObject found)
                    && found is DxfHatch hatch
                )
                {
                    Unfollow(hatch);
                }
            }
        }

        // A handle known to be removed is not looked up: each look for one erased walks the drawing again.
        private bool IsThere(string handle) => !WasRemoved(handle) && Database.TryGetObject(handle, out _);

        // Whether every object a point of a dimension is snapped to is there, those of the nested blocks and of its last points
        // among them.
        private bool IsThere(DxfOsnapPointRef reference)
        {
            for (DxfOsnapPointRef at = reference; at != null; at = at.LastPointReference)
            {
                IEnumerable<string> named = at
                    .PathHandles.Concat(at.IntersectionPathHandles)
                    .Concat(new[] { at.ViewportHandle, at.ObjectHandle, at.IntersectionObjectHandle });

                if (named.Any(h => h != null && !IsThere(h)))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// The handles of every object point references name, the INSERTs on the way into blocks among them, for any chained
        /// last-point reference too; one named twice is given twice.
        /// </summary>
        internal static IEnumerable<string> ObjectsOf(IEnumerable<DxfOsnapPointRef> references)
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
        // an insert: one pass over the objects, so that no DIMASSOC written names what was removed.
        private void LetGoOfGone(HashSet<ulong> gone)
        {
            var stale = new List<ulong>();

            foreach (Section section in _sections)
            {
                if (section.Name != "OBJECTS")
                {
                    continue;
                }

                VisitInsideNaming(section, gone, null, (Rec record, out Rec? now) =>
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
                    Untie((DxfDimAssoc)DxfDBObject.OfObject(named));
                }
            }
        }

        // Takes the points snapped to what is erased out of a DIMASSOC, and the DIMASSOC where none is left, with the extension
        // dictionary it leaves empty, as AutoCAD 2021 writes the dimension after ERASE. A perpendicular drawn from the end of a
        // line erased goes with the line, though it stands on another (measured).
        private void Untie(DxfDimAssoc assoc)
        {
            if (!Database.TryGetObject(assoc.DimensionHandle, out DxfDBObject owner) || !(owner is DxfEntity entity))
            {
                return;
            }

            IReadOnlyList<DxfOsnapPointRef> references = assoc.PointReferences;
            var kept = references.Where(IsThere).ToList();

            if (kept.Count == references.Count)
            {
                return;
            }

            _untied = _untied ?? new Dictionary<string, Untied>(StringComparer.OrdinalIgnoreCase);

            if (!_untied.TryGetValue(entity.Handle, out Untied was))
            {
                _untied.Add(entity.Handle, was = new Untied());
            }

            // As it is tied now, with the points an erasure before this one took: it may have been tied anew since.
            was.References = references
                .Concat(was.References.Where(r => references.All(now => now.PointIndex != r.PointIndex)))
                .ToList();

            var needed = new HashSet<string>(ObjectsOf(kept), StringComparer.OrdinalIgnoreCase);
            string handle = assoc.Handle;

            foreach (string tied in ObjectsOf(references).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
            {
                if (
                    !needed.Contains(tied)
                    && !WasRemoved(tied)
                    && Database.TryGetObject(tied, out DxfDBObject target)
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
        private void Unfollow(DxfHatch hatch)
        {
            if (!hatch.Associative)
            {
                return;
            }

            List<List<string>> sources = hatch.LoopSources();
            var hit = new List<int>();

            for (int i = 0; i < sources.Count; i++)
            {
                if (!sources[i].All(IsThere))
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
                _unfollowed[hatch.Handle] = sources;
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

            hatch.SetAssociatedObjects(sources.Select(EntitiesOf).ToList());
        }

        private IReadOnlyList<DxfEntity> EntitiesOf(List<string> handles) =>
            handles.Select(h => (DxfEntity)Database.GetObject(h)).ToList();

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
                ToCut(action);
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

        // Takes handles out of a list of them, which stands after its count (90) at the index given, and writes the count anew.
        private static bool TakeOut(List<KeyValuePair<int, string>> groups, int at, Func<string, bool> goes)
        {
            int.TryParse(groups[at].Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int count);
            int left = count;

            for (int i = Math.Min(at + count, groups.Count - 1); i > at; i--)
            {
                if (goes(groups[i].Value.Trim()))
                {
                    groups.RemoveAt(i);
                    left--;
                }
            }

            groups[at] = Number(90, left);
            return left != count;
        }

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

            if (was != status)
            {
                List<KeyValuePair<int, string>> groups = Pairs(tail);
                groups[at] = new KeyValuePair<int, string>(90, status);
                ReplaceTail(dependency, 0, groups);
            }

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

            bool Named(string listed) => handles.Any(h => DxfDatabase.SameHandle(h, listed));

            if (TakeOut(groups, at + 2, Named))
            {
                // Past the actions, those still to evaluate, a count and pointers again.
                int second = at + 3 + int.Parse(groups[at + 2].Value, CultureInfo.InvariantCulture);

                if (second < groups.Count && groups[second].Key == 90)
                {
                    TakeOut(groups, second, Named);
                }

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
            TakeOut(groups, at + 6, listed => DxfDatabase.SameHandle(listed, dropped));
            ReplaceTail(action, 0, groups);

            // The parameters of the action are the objects it owns with an AcDbAssocActionParam, and before R2013 those of
            // the body of an array.
            var held = groups.Skip(at + 3).Where(g => g.Key == 360).Select(g => g.Value.Trim()).ToList();

            foreach (string body in held.ToList())
            {
                if (ObjectItem(body) is DxfItem found && found.Type == "ACDBASSOCARRAYACTIONBODY")
                {
                    held.AddRange(TailOf(found, 0).Where(g => g.TypeCode == 360).Select(g => g.Value.Trim()));
                }
            }

            foreach (string owned in held)
            {
                if (ObjectItem(owned) is DxfItem parameter)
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

        private void ToCut(DxfItem group)
        {
            _toCut = _toCut ?? new List<DxfItem>();

            if (!_toCut.Contains(group))
            {
                _toCut.Add(group);
            }
        }

        /// <summary>
        /// Keeps a polyline vertices were taken out of, for the constraints of the segments that went to be cut when the drawing
        /// is saved. Whether a constraint is on it is asked then: asked here, at each vertex, 9 000 of 10 000 vertices took 3 s.
        /// </summary>
        internal void Reshaped(DxfItem item)
        {
            _reshaped = _reshaped ?? new List<DxfItem>();

            if (_reshaped.Count == 0 || _reshaped[_reshaped.Count - 1] != item)
            {
                _reshaped.Add(item);
            }
        }

        // The constraints on the polylines that lost vertices.
        private void CutReshaped()
        {
            List<DxfItem> reshaped = _reshaped;
            _reshaped = null;

            if (reshaped == null || Database == null)
            {
                return;
            }

            foreach (DxfItem item in reshaped.Distinct().Where(i => !i.IsRemoved))
            {
                foreach (string reactor in ReactorsOf(item))
                {
                    if (
                        ObjectItem(reactor) is DxfItem dependency
                        && dependency.Type == "ACDBASSOCGEOMDEPENDENCY"
                        && ObjectItem(OwnerOf(dependency)) is DxfItem group
                        && group.Type == "ACDBASSOC2DCONSTRAINTGROUP"
                    )
                    {
                        ToCut(group);
                    }
                }
            }

            CutConstraintGroups();
        }

        private void CutConstraintGroups()
        {
            List<DxfItem> groups = _toCut;
            _toCut = null;

            foreach (DxfItem group in groups ?? new List<DxfItem>())
            {
                if (!group.IsRemoved)
                {
                    CutConstraints(group);
                }
            }
        }

        // Whether what a dependency of a group of constraints depends on is gone: erased, or a segment of a polyline whose
        // vertices, named by their identifiers, are no longer in it; those of each polyline read are kept in the map given.
        private bool IsGone(string handle, Dictionary<string, HashSet<int>> vertices)
        {
            DxfItem dependency = ObjectItem(handle);

            if (dependency == null)
            {
                return true;
            }

            string on = DependedOn(dependency);

            if (!IsThere(on))
            {
                return true;
            }

            if (dependency.Type != "ACDBASSOCGEOMDEPENDENCY")
            {
                return false;
            }

            // The kind of the edge, then 90=0 and the identifiers of the vertex it runs from and of that it runs to.
            List<DxfTypedValue> edge = DxfDynamicProperties.Section(dependency.Groups, "AcDbAssocGeomDependency");
            int named = edge.FindIndex(g => g.TypeCode == 1);

            if (named < 0 || named + 3 >= edge.Count || edge[named].Value.Trim() != "AcDbAssocEdgePersSubentId")
            {
                return false;
            }

            if (!vertices.TryGetValue(on, out HashSet<int> ids))
            {
                ids = new HashSet<int>((Database.GetObject(on) as DxfPolyline)?.VertexIds() ?? Array.Empty<int>());
                vertices.Add(on, ids);
            }

            return ids.Any(id => id != 0)
                && !(ids.Contains(Whole(edge[named + 2])) && ids.Contains(Whole(edge[named + 3])));
        }

        // Cuts a group of 2D constraints to what is left of its entities, as AutoCAD 2021 does at ERASE (measured): a constraint
        // goes with whatever it ties that went, a geometry with no constraint left goes too, and a dimensional constraint
        // takes with it its variable and its dimension, which is erased. Where another variable read one that went, the value
        // stands in its place, as in a copy. The parameters of a dynamic block stay. A group left with no geometry goes.
        private void CutConstraints(DxfItem group)
        {
            DxfConstraintGraph graph = DxfConstraintGraph.Read(TailOf(group, 0));

            if (graph == null)
            {
                DropConstraintGroup(group);
                return;
            }

            var before = graph.Dependencies.ToList();
            var vertices = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
            var gone = new HashSet<string>(
                before.Where(d => _leftPlane?.Contains(d) == true || IsGone(d, vertices)),
                StringComparer.OrdinalIgnoreCase
            );

            if (gone.Count == 0)
            {
                return;
            }

            graph.Cut(d => !gone.Contains(d), true, gone.Contains);
            bool empty = !graph.Nodes.Any(n => n.Dependency != null);
            var kept = new HashSet<string>(
                empty ? new List<string>() : graph.Dependencies,
                StringComparer.OrdinalIgnoreCase
            );
            List<DxfItem> dropped = before
                .Where(d => !kept.Contains(d))
                .Select(ObjectItem)
                .Where(d => d != null)
                .ToList();
            DxfItem network = ObjectItem(OwnerOf(group));

            // The variables whose values the constraints that went had.
            var driven = new HashSet<string>(
                kept.Select(ObjectItem).Where(d => d?.Type == "ACDBASSOCVALUEDEPENDENCY").Select(DependedOn),
                StringComparer.OrdinalIgnoreCase
            );
            var variables = dropped
                .Where(d => d.Type == "ACDBASSOCVALUEDEPENDENCY")
                .Select(DependedOn)
                .Where(v => !driven.Contains(v) && ObjectItem(v)?.Type == "ACDBASSOCVARIABLE")
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (network != null && variables.Count > 0)
            {
                FixValuesRead(network, group, graph, variables);
            }

            // What a dimensional constraint showed its value by: a dimension, or a parameter of a dynamic block.
            var shown = dropped
                .Where(d => d.Type == "ACDBASSOCDEPENDENCY" && IsThere(DependedOn(d)))
                .Select(d => Database.GetObject(DependedOn(d)))
                .ToList();

            foreach (DxfDBObject parameter in shown.Where(o => !(o is DxfEntity)))
            {
                LetGoOfDependency(parameter.Item);
            }

            foreach (DxfItem dependency in dropped)
            {
                Unchain(dependency);
                RemoveRecord(dependency);
            }

            foreach (DxfDimension dimension in shown.OfType<DxfDimension>())
            {
                dimension.Erase();
            }

            var actions = variables.Select(ObjectItem).ToList();

            // What the variables that go read by leaves the chains of what stays.
            foreach (DxfItem variable in actions)
            {
                foreach (string read in VariableOf(this, HandleOfObject(variable))?.Reads ?? new List<string>())
                {
                    if (ObjectItem(read) is DxfItem dependency)
                    {
                        Unchain(dependency);
                    }
                }
            }

            if (empty)
            {
                actions.Add(group);
            }
            else
            {
                ReplaceTail(group, 0, graph.Groups(HandleOfObject(group)));
            }

            Unlist(network, actions.Select(HandleOfObject).ToList());

            foreach (DxfItem action in actions)
            {
                RemoveRecord(action);
            }
        }

        // A constraint parameter whose constraint went stays in its block, as AutoCAD 2021 keeps it, and names no dependency
        // (330 of its subclass): a DWG leaves out a whole dynamic block whose parameter names one it does not hold.
        private void LetGoOfDependency(DxfItem parameter)
        {
            List<DxfTypedValue> tail = TailOf(parameter, 0);
            int at = After(tail, "AcDbBlockConstraintParameter");
            int named = at < 0 ? -1 : tail.FindIndex(at, g => g.TypeCode == 330);

            if (named >= 0)
            {
                SetValueAt(parameter, named, "0");
            }
        }

        // The variables that stay and read one that goes, given its value in its place, their dimensions showing what they
        // read now.
        private void FixValuesRead(DxfItem network, DxfItem group, DxfConstraintGraph graph, List<string> going)
        {
            var goes = new HashSet<string>(going, StringComparer.OrdinalIgnoreCase);
            List<CopiedVariable> variables = ActionsOf(this, network)
                .Select(h => VariableOf(this, h))
                .Where(v => v != null)
                .ToList();
            var changed = new List<CopiedVariable>();

            foreach (CopiedVariable variable in variables.Where(v => !goes.Contains(v.Handle)))
            {
                List<string> reads = variable.Reads;
                var lost = reads.Where(r => ObjectItem(r) is DxfItem read && goes.Contains(DependedOn(read))).ToList();

                if (lost.Count == 0)
                {
                    continue;
                }

                KeepReads(this, variable, on => !goes.Contains(on), variables);
                var left = reads.Where(r => !variable.Reads.Contains(r)).ToList();

                foreach (string read in left)
                {
                    if (ObjectItem(read) is DxfItem dependency)
                    {
                        Unchain(dependency);
                        RemoveRecord(dependency);
                    }
                }

                SetVariable(ObjectItem(variable.Handle), variable.Name, variable.Expression, left.Contains);
                variable.Dimensional = true;
                changed.Add(variable);
            }

            if (changed.Count == 0)
            {
                return;
            }

            var source = new CopiedNetwork(network, network, false, false);
            source.Groups.Add(new KeyValuePair<DxfItem, DxfConstraintGraph>(group, graph));

            // A length of another plane, whose group is not cut, may read it too.
            foreach (string action in ActionsOf(this, network))
            {
                if (
                    ObjectItem(action) is DxfItem other
                    && other != group
                    && other.Type == "ACDBASSOC2DCONSTRAINTGROUP"
                    && DxfConstraintGraph.Read(TailOf(other, 0)) is DxfConstraintGraph held
                )
                {
                    source.Groups.Add(new KeyValuePair<DxfItem, DxfConstraintGraph>(other, held));
                }
            }

            ShowDimensions(
                source,
                changed,
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                changed.ToDictionary(v => v.Handle, v => v.Handle, StringComparer.OrdinalIgnoreCase),
                false
            );
        }

        // Takes a dependency out of the chain of those on the same object: the one before it and the one after it point at
        // each other.
        private void Unchain(DxfItem dependency)
        {
            if (DependencyGroups(dependency, out int at) is List<KeyValuePair<int, string>> groups)
            {
                string previous = groups[at + 9].Value.Trim();
                string next = groups[at + 10].Value.Trim();

                if (previous != "0" && ObjectItem(previous) is DxfItem before)
                {
                    SetDependencyChain(before, null, next);
                }

                if (next != "0" && ObjectItem(next) is DxfItem after)
                {
                    SetDependencyChain(after, previous, null);
                }
            }
        }

        // A group of 2D constraints whose nodes are not read, with the variables of its dimensional constraints alone, out of
        // its network and the drawing; its dependencies and their bodies, which it owns, go with it on saving.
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
                if (
                    ObjectItem(DependedOn(value)) is DxfItem variable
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

            // Nothing is left out where all it held was erased with it.
            if (!owned.Any(o => o.Type == "ACDBASSOCGEOMDEPENDENCY" && IsThere(DependedOn(o))))
            {
                return;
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
            // A dimension erased before what it measures kept its DIMASSOC, which comes back naming what is still erased, and a
            // hatch the handles of its boundaries.
            foreach (DxfEntity entity in back)
            {
                if (entity is DxfHatch hatch)
                {
                    Unfollow(hatch);
                }
                else if (entity is DxfDimension || entity is DxfLeader)
                {
                    DxfDBDictionary dictionary = entity.ExtensionDictionary;

                    if (dictionary != null && dictionary.Contains(DxfDimAssoc.Key))
                    {
                        if (dictionary.GetAt(DxfDimAssoc.Key) is DxfDimAssoc assoc)
                        {
                            Untie(assoc);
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
                    && !hatch.Associative
                    && hatch.NumberOfLoops == sources.Count
                    && sources.All(loop => loop.All(IsThere))
                )
                {
                    hatch.SetAssociatedObjects(sources.Select(EntitiesOf).ToList());
                    _unfollowed.Remove(handle);
                }
            }

            foreach (string handle in Ordered(_erasedDependencies))
            {
                if (ObjectItem(handle) is DxfItem dependency && IsThere(DependedOn(dependency)))
                {
                    SetDependencyStatus(dependency, _erasedDependencies[handle]);
                    _erasedDependencies.Remove(handle);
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
            if (!Database.TryGetObject(handle, out DxfDBObject found) || !(found is DxfEntity owner))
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
            now.AddRange(was.References.Where(r => !now.Any(n => n.PointIndex == r.PointIndex) && IsThere(r)).ToList());

            if (now.Count == before)
            {
                return;
            }

            now.Sort((a, b) => a.PointIndex.CompareTo(b.PointIndex));
            DxfDimAssoc assoc = DxfDimension.Tie(owner, now);

            var named = new HashSet<string>(ObjectsOf(now), StringComparer.OrdinalIgnoreCase);

            foreach (string tied in was.Reactors)
            {
                if (named.Contains(tied) && IsThere(tied))
                {
                    SetReactor(((DxfDBObject)Database.GetObject(tied)).Item, assoc.Handle, true);
                }
            }

            if (was.References.All(r => now.Any(n => n.PointIndex == r.PointIndex)))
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
