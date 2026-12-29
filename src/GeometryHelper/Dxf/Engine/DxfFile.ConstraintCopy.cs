using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    internal sealed partial class DxfFile
    {
        #region 2D constraints copied

        /// <summary>Set while entities are copied that are then moved so: by <c>Insert</c>, or by the caller of <c>CloneWithConstraints</c>.</summary>
        internal GeoTransform3 CopyTransform { get; set; }

        /// <summary>The handle of the block whose copies <see cref="CopyTransform"/> moves: those of the blocks brought stay.</summary>
        internal string MovedBlock { get; set; }

        /// <summary>Set while entities are copied with every variable their expressions read, as AutoCAD's WBLOCK command copies.</summary>
        internal bool CopyParameters { get; set; }

        /// <summary>Whether this drawing can be given a group of 2D constraints.</summary>
        private bool HoldsConstraints => Supports(1015) && HoldsObjects && UsesHandles();

        // The transformation a copy into a block is moved by after; null for none.
        private GeoTransform3 TransformOf(DxfBlockTableRecord owner) =>
            CopyTransform != null && DxfDatabase.SameHandle(owner.Handle, MovedBlock) ? CopyTransform : null;

        // A drawing inserted scaled, along one axis alone too, keeps no dimensional constraint: its values would be other
        // than its geometry.
        private static bool Scales(GeoTransform3 transform) =>
            transform != null
            && new[] { new GeoVector3(1, 0, 0), new GeoVector3(0, 1, 0), new GeoVector3(0, 0, 1) }.Any(axis =>
                Math.Abs(transform.Transform(axis).Length - 1.0) > 1e-9
            );

        // The constraints of one group that touch what is copied: the group, the entities copied it ties (by the handle of
        // their dependency) and whether they are of a block brought whole with an INSERT.
        private sealed class Touched
        {
            internal DxfItem Group;
            internal readonly HashSet<string> Stays = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            internal DxfItem First;
            internal bool Brought;
        }

        // The groups of 2D constraints the entities are tied to, in the order met, and the dimensions among them, each with
        // its group. Those of a dynamic
        // block go with what makes it dynamic (CopyDynamicBlocks), and those of an anonymous block stand for them.
        private List<Touched> ConstraintsOn(
            IReadOnlyList<DxfItem> from,
            int given,
            List<KeyValuePair<DxfItem, DxfItem>> dimensions
        )
        {
            var found = new List<Touched>();
            var byGroup = new Dictionary<DxfItem, Touched>();
            var blocks = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

            bool OfBlock(DxfItem entity)
            {
                string owner = OwnerOf(entity) ?? string.Empty;

                if (!blocks.TryGetValue(owner, out bool own))
                {
                    DxfBlockTableRecord record = Database.BlockTable.ByHandle(owner);
                    blocks[owner] = own =
                        record != null && (record.IsLayout || !record.IsAnonymous && !record.IsDynamicBlock);
                }

                return own;
            }

            for (int i = 0; i < from.Count; i++)
            {
                foreach (string reactor in ReactorsOf(from[i]))
                {
                    DxfItem dependency = ObjectItem(reactor);
                    bool geometry = dependency?.Type == "ACDBASSOCGEOMDEPENDENCY";

                    // Those of an entity that left the plane are cut when the file is saved: a copy takes none of them.
                    if (!geometry && dependency?.Type != "ACDBASSOCDEPENDENCY" || _leftPlane?.Contains(reactor) == true)
                    {
                        continue;
                    }

                    DxfItem group = ObjectItem(OwnerOf(dependency) ?? string.Empty);

                    if (
                        group?.Type != "ACDBASSOC2DCONSTRAINTGROUP"
                        || !DxfDatabase.SameHandle(DependedOn(dependency), DxfEntity.Of(from[i]).Handle)
                        || !OfBlock(from[i])
                    )
                    {
                        continue;
                    }

                    if (!geometry)
                    {
                        dimensions?.Add(new KeyValuePair<DxfItem, DxfItem>(from[i], group));
                        continue;
                    }

                    if (!byGroup.TryGetValue(group, out Touched touched))
                    {
                        byGroup.Add(
                            group,
                            touched = new Touched
                            {
                                Group = group,
                                First = from[i],
                                Brought = i >= given,
                            }
                        );
                        found.Add(touched);
                    }

                    touched.Stays.Add(reactor);
                }
            }

            return found;
        }

        /// <summary>
        /// The dimensions of the constraints that stay when the entities given are copied into the file of the owner, as
        /// AutoCAD 2021 brings each with its geometry (<paramref name="brought"/>, those not among the entities), and the
        /// dimensions of constraints among them that do not stay, which it leaves behind: a constraint dimension copied
        /// without what it measures, and every one of a drawing inserted scaled. Nothing into a drawing that holds no
        /// constraint, and a dimension of a group that cannot be read is an entity like any other.
        /// </summary>
        internal void ConstraintDimensions(
            DxfBlockTableRecord owner,
            IReadOnlyList<DxfItem> entities,
            out List<DxfItem> brought,
            out HashSet<DxfItem> left
        )
        {
            brought = null;
            left = null;
            DxfFile target = owner.File;

            if (!target.HoldsConstraints || Database == null)
            {
                return;
            }

            var dimensions = new List<KeyValuePair<DxfItem, DxfItem>>();
            List<Touched> groups = ConstraintsOn(entities, entities.Count, dimensions);

            if (groups.Count == 0 && dimensions.Count == 0)
            {
                return;
            }

            bool scaled = Scales(target.TransformOf(owner));
            var needed = new HashSet<DxfItem>();
            var ordered = new List<DxfItem>();
            var unread = new HashSet<DxfItem>();

            foreach (Touched touched in groups)
            {
                DxfConstraintGraph graph = DxfConstraintGraph.Read(TailOf(touched.Group, 0));

                if (graph == null)
                {
                    unread.Add(touched.Group);
                    continue;
                }

                graph.Cut(touched.Stays.Contains, !scaled);

                foreach (string handle in graph.Dependencies)
                {
                    if (
                        ObjectItem(handle) is DxfItem dependency
                        && dependency.Type == "ACDBASSOCDEPENDENCY"
                        && Database.ItemByHandle(DependedOn(dependency)) is DxfItem dimension
                        && !dimension.IsRemoved
                        && needed.Add(dimension)
                    )
                    {
                        ordered.Add(dimension);
                    }
                }
            }

            var given = new HashSet<DxfItem>(entities);
            brought = ordered.Where(d => !given.Contains(d)).ToList();
            left = new HashSet<DxfItem>(
                dimensions.Where(d => !needed.Contains(d.Key) && !unread.Contains(d.Value)).Select(d => d.Key)
            );
        }

        /// <summary>
        /// Gives the copies of entities their 2D constraints, those of the blocks brought alone where <paramref name="own"/> is
        /// not set, as AutoCAD 2021's <c>Insert</c>, <c>WblockCloneObjects</c>,
        /// <c>BindXrefs</c> and copies within a drawing carry them: the constraints among what was copied, the group cut to them,
        /// with the variables and dimensions of the dimensional ones. A group of the block copied into on the same plane takes
        /// them, its new nodes and dependencies numbered after its own; else a group of their own is listed by the block's
        /// network. A variable whose name the drawing has is named after it with the first number free (<c>d1</c> becomes
        /// <c>d4</c> beside d1, d2 and d3), and expressions follow. A reference to a variable not copied is kept within a
        /// drawing; in another, its value stands in its place (d2 = d1*2 - 7 of d1*2 - Wide), the expression left empty where
        /// nothing but numbers remains, but for a drawing inserted whole, which brings its user variables, one of the name and
        /// value the drawing has standing for it and one of another value named anew. <paramref name="from"/> are the
        /// entities copied, the first <paramref name="given"/> those given and the rest those of the blocks brought, and
        /// <paramref name="to"/> their copies.
        /// </summary>
        internal void CopyConstraints(
            DxfFile origin,
            IReadOnlyList<DxfItem> from,
            IReadOnlyList<DxfItem> to,
            int given,
            bool own
        )
        {
            if (origin.Database == null || Database == null)
            {
                return;
            }

            List<Touched> groups = origin.ConstraintsOn(from, given, null);

            if (!own)
            {
                groups.RemoveAll(touched => !touched.Brought);
            }

            if (groups.Count == 0)
            {
                return;
            }

            if (!HoldsConstraints)
            {
                Losses?.Constraints(groups.Count);
                return;
            }

            // The layout of a constraint group changed in R2013 and R2018: across them, the objects are read from the other
            // drawing as it would be saved in this version, under the same handles.
            DxfFile read =
                origin.Supports(1027) == Supports(1027) && origin.Supports(1032) == Supports(1032) ? origin
                : Losses != null ? Losses.InVersion(origin, Version)
                : origin.Database.InVersion(Version);

            var entities = new Dictionary<ulong, DxfItem>();
            var copyOf = new Dictionary<DxfItem, DxfItem>();

            for (int i = 0; i < from.Count; i++)
            {
                copyOf[from[i]] = to[i];

                if (TryHex(from[i].Handle ?? string.Empty, out ulong was) && was != 0)
                {
                    entities[was] = to[i];
                }
            }

            // What a drawing inserted or bound brings: all of each network, its user variables among it.
            bool whole = Copies != null && !Copies.BringsDynamicBlocks;
            var sources = new List<CopiedNetwork>();
            int copied = 0;

            foreach (Touched touched in groups)
            {
                DxfItem group = read.ObjectItem(touched.Group.Handle);
                DxfConstraintGraph graph = group == null ? null : DxfConstraintGraph.Read(read.TailOf(group, 0));
                DxfItem network = group == null ? null : read.ObjectItem(read.OwnerOf(group) ?? string.Empty);
                DxfBlockTableRecord space = Database.BlockTable.ByHandle(OwnerOf(copyOf[touched.First]));

                if (space == null)
                {
                    continue;
                }

                if (graph == null || network == null)
                {
                    Losses?.Constraints(1);
                    continue;
                }

                GeoPoint3[] plane = graph.Plane;
                GeoTransform3 transform = TransformOf(space);

                if (transform != null && !Moved(graph, transform, ref plane))
                {
                    Losses?.Constraints(1);
                    continue;
                }

                // A block the drawing copied into has already is not brought, and the object its path names in it is not there:
                // what is tied through it stays behind.
                bool lost = false;

                bool Reached(string dependency)
                {
                    bool there =
                        ReferenceEquals(origin, this)
                        || !(read.ObjectItem(dependency) is DxfItem item)
                        || read.TailOf(item, 0)
                            .All(g =>
                                g.TypeCode != 332
                                || !TryHex(g.Value.Trim(), out ulong on)
                                || on == 0
                                || entities.ContainsKey(on)
                                || Copies != null && Copies.Entities.ContainsKey(on)
                            );
                    lost |= !there;
                    return there;
                }

                graph.Cut(d => touched.Stays.Contains(d) && Reached(d), !Scales(transform));

                if (lost)
                {
                    Losses?.Constraints(1);
                }

                if (graph.Nodes.Count == 0)
                {
                    continue;
                }

                CopiedNetwork source = sources.Find(s => s.Source == network);

                if (source == null)
                {
                    DxfItem target = NetworkOf(space, read);
                    bool defined =
                        origin.Database.BlockTable.ByHandle(origin.OwnerOf(touched.First))?.IsLayout == false;
                    sources.Add(
                        source = new CopiedNetwork(network, target, whole || touched.Brought, !space.IsLayout)
                        {
                            FromDefinition = defined,
                        }
                    );
                }

                source.Groups.Add(new KeyValuePair<DxfItem, DxfConstraintGraph>(group, graph));
                source.Planes.Add(plane);
                copied++;
            }

            foreach (CopiedNetwork source in sources)
            {
                CopyNetwork(origin, read, source, entities);
            }

            if (copied > 0)
            {
                GeometryHelperLog.Info(
                    "DxfFile: "
                        + copied.ToString(CultureInfo.InvariantCulture)
                        + " groups of 2D constraints were copied with their entities."
                );
            }
        }

        // The groups of one network of the drawing copied from, cut, and the network of this drawing they go into.
        private sealed class CopiedNetwork
        {
            internal CopiedNetwork(DxfItem source, DxfItem target, bool whole, bool definition)
            {
                Source = source;
                Target = target;
                Whole = whole;
                Definition = definition;
            }

            internal DxfItem Source { get; }

            internal DxfItem Target { get; }

            internal bool Whole { get; }

            // Whether the groups go into a block definition, and not into model or paper space, and whether they come from
            // one. A dimension copied from one definition into another shows what it showed: the Block Editor's "d1=50"
            // stays so.
            internal bool Definition { get; }

            internal bool FromDefinition { get; set; }

            internal List<KeyValuePair<DxfItem, DxfConstraintGraph>> Groups { get; } =
                new List<KeyValuePair<DxfItem, DxfConstraintGraph>>();

            internal List<GeoPoint3[]> Planes { get; } = new List<GeoPoint3[]>();
        }

        // Takes the plane of a group as Insert moves its drawing, the geometry scaled in it, as AutoCAD 2021 does; false where
        // the transformation does not keep its shapes.
        private static bool Moved(DxfConstraintGraph graph, GeoTransform3 transform, ref GeoPoint3[] plane)
        {
            GeoPoint3 origin = transform.Transform(plane[0]);
            GeoVector3 x = transform.Transform(new GeoVector3(plane[1].X, plane[1].Y, plane[1].Z));
            GeoVector3 y = transform.Transform(new GeoVector3(plane[2].X, plane[2].Y, plane[2].Z));
            double factor = x.Length;

            if (
                factor <= 0.0
                || Math.Abs(y.Length - factor) > 1e-9 * factor
                || Math.Abs(x.DotProduct(y)) > 1e-9 * factor * factor
            )
            {
                return false;
            }

            x = x * (1.0 / factor);
            y = y * (1.0 / factor);
            plane = new[] { origin, new GeoPoint3(x.X, x.Y, x.Z), new GeoPoint3(y.X, y.Y, y.Z) };
            graph.Plane = plane;

            if (Math.Abs(factor - 1.0) > 1e-9)
            {
                graph.Place(p => new GeoPoint3(p.X * factor, p.Y * factor, p.Z * factor), v => v, factor);
            }

            return true;
        }

        // A variable of a network: the record, its name and expression, and the dependencies it reads other variables by.
        private sealed class CopiedVariable
        {
            internal string Handle { get; set; }

            internal DxfItem Item;
            internal string Name;
            internal string NewName;
            internal string Expression;

            // The value of each variable the expression named that was not copied, to stand in its place.
            internal readonly Dictionary<string, string> Fixed = new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase
            );
            internal List<string> Reads = new List<string>();
            internal bool Dimensional;
        }

        private static List<string> ActionsOf(DxfFile file, DxfItem network)
        {
            List<DxfTypedValue> tail = file.TailOf(network, 0);
            int at = After(tail, "AcDbAssocNetwork");

            if (at < 0 || at + 2 >= tail.Count)
            {
                return new List<string>();
            }

            return tail.Skip(at + 3).Take(Whole(tail[at + 2])).Select(g => g.Value.Trim()).ToList();
        }

        private CopiedVariable VariableOf(DxfFile file, string handle)
        {
            DxfItem item = file.ObjectItem(handle);

            if (item == null || item.Type != "ACDBASSOCVARIABLE")
            {
                return null;
            }

            List<DxfTypedValue> tail = file.TailOf(item, 0);
            int at = After(tail, "AcDbAssocVariable");
            var texts =
                at < 0 ? new List<string>() : tail.Skip(at).Where(g => g.TypeCode == 1).Select(g => g.Value).ToList();

            if (texts.Count < 2)
            {
                return null;
            }

            return new CopiedVariable
            {
                Item = item,
                Handle = file.HandleOfObject(item),
                Name = texts[0].Trim(),
                NewName = texts[0].Trim(),
                Expression = texts[1],
                Reads = tail.Skip(at).Where(g => g.TypeCode == 360).Select(g => g.Value.Trim()).ToList(),
            };
        }

        // Copies the groups of one network, with the variables their dimensions drive, into the network of this drawing.
        private void CopyNetwork(
            DxfFile origin,
            DxfFile read,
            CopiedNetwork source,
            Dictionary<ulong, DxfItem> entities
        )
        {
            var listed = ActionsOf(read, source.Source);
            var variables = listed.Select(h => VariableOf(read, h)).Where(v => v != null).ToList();
            var byHandle = variables.ToDictionary(v => v.Handle, StringComparer.OrdinalIgnoreCase);

            // A block definition made of constrained entities, as BLOCK makes one, takes all its expressions read; so does
            // any copy asked for with its parameters, as AutoCAD's WBLOCK command makes one.
            bool made =
                (source.Definition || CopyParameters)
                && !(ReferenceEquals(origin, this) && source.Source == source.Target);

            // Of a network brought whole, or read through, the variables a group of it drives: the others are the user's.
            foreach (string handle in source.Whole || made ? listed : new List<string>())
            {
                if (read.ObjectItem(handle) is DxfItem group && group.Type == "ACDBASSOC2DCONSTRAINTGROUP")
                {
                    foreach (DxfTypedValue owned in read.TailOf(group, 0).Where(g => g.TypeCode == 360))
                    {
                        if (
                            read.ObjectItem(owned.Value.Trim()) is DxfItem dependency
                            && dependency.Type == "ACDBASSOCVALUEDEPENDENCY"
                            && byHandle.TryGetValue(read.DependedOn(dependency), out CopiedVariable driven)
                        )
                        {
                            driven.Dimensional = true;
                        }
                    }
                }
            }

            // Those the groups copied take their values from.
            var needed = new HashSet<CopiedVariable>();

            foreach (KeyValuePair<DxfItem, DxfConstraintGraph> pair in source.Groups)
            {
                foreach (string handle in pair.Value.Dependencies)
                {
                    if (
                        read.ObjectItem(handle) is DxfItem dependency
                        && dependency.Type == "ACDBASSOCVALUEDEPENDENCY"
                        && byHandle.TryGetValue(read.DependedOn(dependency), out CopiedVariable driven)
                    )
                    {
                        driven.Dimensional = true;
                        needed.Add(driven);
                    }
                }
            }

            // As AutoCAD 2021's BLOCK does: every variable the ones needed read, and those they read in turn, a length that
            // was not copied among them (d2 = d1*2 - wide of the second line alone brings d1, tall and wide), each under its
            // own name and with its expression. One no expression reads stays behind.
            var reading = new Queue<CopiedVariable>(made ? variables.Where(needed.Contains) : new CopiedVariable[0]);

            while (reading.Count > 0)
            {
                foreach (string handle in reading.Dequeue().Reads)
                {
                    if (
                        read.ObjectItem(handle) is DxfItem dependency
                        && read.DependedOn(dependency) is string on
                        && byHandle.TryGetValue(on, out CopiedVariable other)
                        && needed.Add(other)
                    )
                    {
                        reading.Enqueue(other);
                    }
                }
            }

            // Into a network that lists nothing, each action keeps the index it had, as AutoCAD 2021 leaves it.
            bool empty = ActionsOf(this, source.Target).Count == 0;
            var there = ActionsOf(this, source.Target).Select(h => VariableOf(this, h)).Where(v => v != null).ToList();
            var names = new HashSet<string>(there.Select(v => v.Name), StringComparer.OrdinalIgnoreCase);
            names.UnionWith(UnreadVariables(source.Target));
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var carried = new List<CopiedVariable>();

            foreach (CopiedVariable variable in variables)
            {
                if (!source.Whole && !needed.Contains(variable))
                {
                    continue;
                }

                // A user variable of a drawing inserted stands for the one of its name and value; one of another value
                // comes under a name of its own, as AutoCAD 2021 brings it (Wide=7 into a drawing with Wide=100 is
                // Wide1, one of 50*2 is taken for the 100).
                CopiedVariable same = variable.Dimensional
                    ? null
                    : there.Find(v =>
                        string.Equals(v.Name, variable.Name, StringComparison.OrdinalIgnoreCase)
                        && SameNumber(NumberOf(read, variable.Item), NumberOf(this, v.Item))
                    );

                if (same != null)
                {
                    map[variable.Handle] = same.Handle;
                }
                else
                {
                    carried.Add(variable);
                }
            }

            var renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var taken = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
            taken.UnionWith(carried.Select(v => v.Name));

            foreach (CopiedVariable variable in carried.Where(v => names.Contains(v.Name)))
            {
                string stem = variable.Name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
                int number = 1;

                while (taken.Contains(stem + number.ToString(CultureInfo.InvariantCulture)))
                {
                    number++;
                }

                variable.NewName = stem + number.ToString(CultureInfo.InvariantCulture);
                taken.Add(variable.NewName);
                renamed[variable.Name] = variable.NewName;
            }

            var records = new List<DxfItem>();
            var graphs = source.Groups;

            // The dependencies by which the variables carried read others: kept where what they read is here. The value of
            // any other stands in the expression, as AutoCAD 2021 writes it (d2=d1*2-7 of d2=d1*2-Wide), one below nought
            // in brackets, since two signs together are refused; an expression left with numbers alone is emptied.
            foreach (CopiedVariable variable in carried)
            {
                KeepReads(
                    read,
                    variable,
                    on =>
                        map.ContainsKey(on)
                        || carried.Any(c => DxfDatabase.SameHandle(c.Handle, on))
                        || ReferenceEquals(origin, this) && ReferenceEquals(source.Source, source.Target),
                    variables
                );
                records.Add(variable.Item);
                records.AddRange(variable.Reads.Select(read.ObjectItem));
            }

            // The groups: into a group of the same plane, else a group of their own.
            var targets = new List<KeyValuePair<DxfItem, DxfConstraintGraph>>();

            // Read once, so that two groups that go into one extend it together.
            var held = new List<KeyValuePair<DxfItem, DxfConstraintGraph>>();

            foreach (string handle in ActionsOf(this, source.Target))
            {
                if (
                    ObjectItem(handle) is DxfItem group
                    && group.Type == "ACDBASSOC2DCONSTRAINTGROUP"
                    && DxfConstraintGraph.Read(TailOf(group, 0)) is DxfConstraintGraph graph
                )
                {
                    held.Add(new KeyValuePair<DxfItem, DxfConstraintGraph>(group, graph));
                }
            }

            for (int i = 0; i < graphs.Count; i++)
            {
                DxfConstraintGraph graph = graphs[i].Value;
                KeyValuePair<DxfItem, DxfConstraintGraph> target = held.Find(h =>
                    Coplanar(source.Planes[i], h.Value.Plane)
                );
                DxfItem into = target.Key;
                targets.Add(target);

                if (into == null)
                {
                    records.Add(graphs[i].Key);
                }

                foreach (string handle in graph.Dependencies)
                {
                    DxfItem dependency = read.ObjectItem(handle);

                    if (dependency == null)
                    {
                        continue;
                    }

                    records.Add(dependency);

                    // The body of a dimension's dependency is owned by it.
                    records.AddRange(
                        read.TailOf(dependency, 0)
                            .Where(g => g.TypeCode == 360 && g.Value.Trim() != "0")
                            .Select(g => read.ObjectItem(g.Value.Trim()))
                            .Where(body => body != null)
                    );
                }
            }

            // The copies made first, empty, so that each may name any other.
            var copies = new List<KeyValuePair<DxfItem, DxfItem>>();

            foreach (DxfItem item in records)
            {
                if (!ReferenceEquals(origin, this))
                {
                    read.CopyClass(this, item.Type);
                }

                DxfItem copy = AddObject(item.Type, null, b => { });
                map[read.HandleOfObject(item)] = HandleOfObject(copy);
                copies.Add(new KeyValuePair<DxfItem, DxfItem>(item, copy));
            }

            map[read.HandleOfObject(source.Source)] = HandleOfObject(source.Target);

            for (int i = 0; i < graphs.Count; i++)
            {
                if (targets[i].Key != null)
                {
                    map[read.HandleOfObject(graphs[i].Key)] = HandleOfObject(targets[i].Key);
                }
            }

            string Mapped(string pointer)
            {
                string key = pointer.Trim();

                if (map.TryGetValue(key, out string now))
                {
                    return now;
                }

                if (TryHex(key, out ulong handle) && entities.TryGetValue(handle, out DxfItem entity))
                {
                    return DxfEntity.Of(entity).Handle;
                }

                // An object in a block a drawing inserted whole brought: what its path goes through.
                if (Copies != null && TryHex(key, out ulong was) && Copies.Entities.TryGetValue(was, out string there))
                {
                    return there;
                }

                // A variable read within the drawing.
                return ReferenceEquals(origin, this) ? key : "0";
            }

            foreach (KeyValuePair<DxfItem, DxfItem> pair in copies)
            {
                if (pair.Key.Type == "ACDBASSOC2DCONSTRAINTGROUP")
                {
                    continue;
                }

                var groups = WithoutBlocks(read.TailOf(pair.Key, 0));

                for (int i = 0; i < groups.Count; i++)
                {
                    int code = groups[i].Key;

                    if (code == 5)
                    {
                        groups[i] = new KeyValuePair<int, string>(5, HandleOfObject(pair.Value));
                    }
                    else if (code == 330 || code == 332 || code == 340 || code == 350 || code == 360)
                    {
                        groups[i] = new KeyValuePair<int, string>(code, Mapped(groups[i].Value));
                    }
                }

                ReplaceTail(pair.Value, 0, groups);
            }

            var dependencies = new List<string>();

            for (int i = 0; i < graphs.Count; i++)
            {
                dependencies.AddRange(PlaceGroup(read, source, i, targets[i], map, Mapped, empty));
            }

            int highest = 0;

            // The variables: named, listed, their expressions following the new names.
            foreach (CopiedVariable variable in carried)
            {
                DxfItem copy = ObjectItem(map[variable.Handle]);

                var copied = new HashSet<string>(variable.Reads.Select(h => map[h]), StringComparer.OrdinalIgnoreCase);
                SetVariable(copy, variable.NewName, Renamed(variable.Expression, renamed), r => !copied.Contains(r));
                List<DxfTypedValue> tail = TailOf(copy, 0);
                List<KeyValuePair<int, string>> groups = Pairs(tail);
                int action = After(tail, "AcDbAssocAction");
                groups[action + 1] = Number(90, 0);
                int index = empty ? Whole(tail[action + 4]) : NextIndex(source.Target);
                groups[action + 4] = Number(90, index);
                highest = Math.Max(highest, index);
                ReplaceTail(copy, 0, groups);
                AddToNetwork(source.Target, 360, new[] { HandleOfObject(copy) });
            }

            foreach (CopiedVariable variable in carried)
            {
                dependencies.AddRange(variable.Reads.Select(h => map[h]));
            }

            if (empty)
            {
                HighestIndex(source.Target, highest);
            }

            Chain(dependencies);
            ShowDimensions(source, carried, renamed, map, ReferenceEquals(origin, this));
        }

        // Keeps of what a variable reads those that are here, and puts the value of each other one in its place, one below
        // nought in brackets, since two signs together are refused; an expression left with numbers alone, or that reads a
        // variable whose value is not known, is emptied.
        private void KeepReads(
            DxfFile read,
            CopiedVariable variable,
            Func<string, bool> here,
            List<CopiedVariable> variables
        )
        {
            var reads = new List<string>();

            foreach (string handle in variable.Reads)
            {
                DxfItem dependency = read.ObjectItem(handle);
                string on = dependency == null ? null : read.DependedOn(dependency);

                if (on != null && here(on))
                {
                    reads.Add(handle);
                    continue;
                }

                CopiedVariable left = on == null ? null : variables.Find(v => DxfDatabase.SameHandle(v.Handle, on));

                if (left == null || !(NumberOf(read, left.Item) is double value))
                {
                    reads.Clear();
                    variable.Fixed.Clear();
                    variable.Expression = string.Empty;
                    break;
                }

                string text = DxfBlockConstraints.Written(value);
                variable.Fixed[left.Name] = value < 0.0 ? "(" + text + ")" : text;
            }

            if (variable.Fixed.Count > 0)
            {
                variable.Expression = Renamed(variable.Expression, variable.Fixed);

                if (!NamesInExpression.IsMatch(variable.Expression))
                {
                    variable.Fixed.Clear();
                    variable.Expression = string.Empty;
                }
            }

            variable.Reads = reads;
        }

        // Writes the name and expression of a variable and takes out of what it reads by the dependencies that go. What it
        // reads by stands last: the count, then each dependency (360) with its place among them (90), counted from nought.
        private void SetVariable(DxfItem variable, string name, string expression, Func<string, bool> goes)
        {
            List<DxfTypedValue> tail = TailOf(variable, 0);
            List<KeyValuePair<int, string>> groups = Pairs(tail);
            int at = After(tail, "AcDbAssocVariable");
            int named = groups.FindIndex(at, g => g.Key == 1);
            groups[named] = new KeyValuePair<int, string>(1, name);
            groups[named + 1] = new KeyValuePair<int, string>(1, expression);
            int first = groups.FindIndex(at, g => g.Key == 360);

            if (first > 0)
            {
                var reads = groups.Skip(first).Where(g => g.Key == 360 && !goes(g.Value.Trim())).ToList();
                groups.RemoveRange(first, groups.Count - first);
                groups[first - 1] = Number(90, reads.Count);

                for (int i = 0; i < reads.Count; i++)
                {
                    groups.Add(reads[i]);
                    groups.Add(Number(90, i));
                }
            }

            ReplaceTail(variable, 0, groups);
        }

        // The names of the variables of the network a DWG kept unread in the place of the one given: the two are one in a DWG.
        private IEnumerable<string> UnreadVariables(DxfItem network)
        {
            if (RawObjects == null || !TryHex(OwnerOf(network) ?? string.Empty, out ulong holder))
            {
                return Enumerable.Empty<string>();
            }

            var beside = new HashSet<ulong>(
                RawObjects.Where(raw => raw.Actions != null && raw.Owner == holder).Select(raw => raw.Handle)
            );
            return RawObjects
                .Where(raw => raw.Variable != null && beside.Contains(raw.Owner))
                .Select(raw => raw.Variable);
        }

        // Makes the last index of a network that of its highest action, where the actions copied into it keep theirs.
        private void HighestIndex(DxfItem network, int highest)
        {
            List<DxfTypedValue> tail = TailOf(network, 0);
            int at = After(tail, "AcDbAssocNetwork") + 1;
            List<KeyValuePair<int, string>> groups = Pairs(tail);

            foreach (string handle in ActionsOf(this, network))
            {
                if (ObjectItem(handle) is DxfItem action && action.Type == "ACDBASSOC2DCONSTRAINTGROUP")
                {
                    highest = Math.Max(highest, DxfConstraintGraph.Read(TailOf(action, 0))?.Index ?? 0);
                }
            }

            groups[at] = Number(90, highest);
            ReplaceTail(network, 0, groups);
        }

        // The groups of a record without its lists of reactors and of its extension dictionary.
        private static List<KeyValuePair<int, string>> WithoutBlocks(List<DxfTypedValue> tail)
        {
            var groups = new List<KeyValuePair<int, string>>(tail.Count);
            bool inside = false;

            foreach (DxfTypedValue group in tail)
            {
                if (group.TypeCode == 102)
                {
                    inside = group.Value.Trim() != "}";
                }
                else if (!inside)
                {
                    groups.Add(new KeyValuePair<int, string>(group.TypeCode, group.Value));
                }
            }

            return groups;
        }

        private static bool Coplanar(GeoPoint3[] plane, GeoPoint3[] other)
        {
            GeoVector3 normal = Vector(plane[1]).CrossProduct(Vector(plane[2]));
            GeoVector3 theirs = Vector(other[1]).CrossProduct(Vector(other[2]));
            return normal.CrossProduct(theirs).Length <= 1e-5
                && Math.Abs((plane[0] - other[0]).DotProduct(theirs)) <= 1e-3;
        }

        private static GeoVector3 Vector(GeoPoint3 point) => new GeoVector3(point.X, point.Y, point.Z);

        // Puts the group of index given where it goes, and gives the handles here of its dependencies.
        private List<string> PlaceGroup(
            DxfFile read,
            CopiedNetwork source,
            int index,
            KeyValuePair<DxfItem, DxfConstraintGraph> target,
            Dictionary<string, string> map,
            Func<string, string> mapped,
            bool empty
        )
        {
            DxfItem original = source.Groups[index].Key;
            DxfConstraintGraph graph = source.Groups[index].Value;
            List<string> dependencies = graph.Dependencies.ConvertAll(d => mapped(d));
            graph.Dependencies = dependencies;

            if (CopyTransform != null)
            {
                _placedAhead.UnionWith(dependencies);
            }

            foreach (DxfConstraintGraph.Node node in graph.Nodes)
            {
                for (int i = 0; i < node.Fields.Count; i++)
                {
                    int code = node.Fields[i].Key;

                    if ((code == 330 || code == 340) && node.Fields[i].Value.Trim() != "0")
                    {
                        node.Fields[i] = new KeyValuePair<int, string>(code, mapped(node.Fields[i].Value));
                    }
                }
            }

            if (target.Key == null)
            {
                DxfItem copy = ObjectItem(map[read.HandleOfObject(original)]);

                for (int i = 0; i < graph.Head.Count; i++)
                {
                    int code = graph.Head[i].Key;

                    if (code == 5)
                    {
                        graph.Head[i] = new KeyValuePair<int, string>(5, HandleOfObject(copy));
                    }
                    else if (code == 330)
                    {
                        graph.Head[i] = new KeyValuePair<int, string>(330, mapped(graph.Head[i].Value));
                    }
                }

                graph.Index = empty ? graph.Index : NextIndex(source.Target);
                ReplaceTail(copy, 0, graph.Groups(HandleOfObject(copy)));
                AddToNetwork(source.Target, 360, new[] { HandleOfObject(copy) });
                return dependencies;
            }

            DxfConstraintGraph held = target.Value;
            GeoPoint3[] was = source.Planes[index];
            GeoPoint3[] now = held.Plane;
            GeoVector3 x = Vector(was[1]);
            GeoVector3 y = Vector(was[2]);
            GeoVector3 z = x.CrossProduct(y);
            GeoVector3 u = Vector(now[1]);
            GeoVector3 v = Vector(now[2]);
            GeoVector3 w = u.CrossProduct(v);

            GeoVector3 Turned(GeoVector3 d)
            {
                GeoVector3 world = x * d.X + y * d.Y + z * d.Z;
                return new GeoVector3(world.DotProduct(u), world.DotProduct(v), world.DotProduct(w));
            }

            if (!was.SequenceEqual(now))
            {
                graph.Place(
                    p =>
                    {
                        GeoVector3 from = was[0] - now[0] + x * p.X + y * p.Y + z * p.Z;
                        return new GeoPoint3(from.DotProduct(u), from.DotProduct(v), from.DotProduct(w));
                    },
                    Turned,
                    1.0
                );
            }

            // The nodes after those of the group, the dependencies after its own.
            var ids = new Dictionary<int, int>();

            foreach (DxfConstraintGraph.Node node in graph.Nodes)
            {
                ids[node.Id] = held.LastNode + ids.Count + 1;
            }

            foreach (DxfConstraintGraph.Node node in graph.Nodes)
            {
                node.Renumber(ids);
                held.Nodes.Add(node);
            }

            held.LastNode += ids.Count;

            foreach (string handle in dependencies)
            {
                SetDependencyIndex(ObjectItem(handle), ++held.LastDependency);
                held.Dependencies.Add(handle);
            }

            ReplaceTail(target.Key, 0, held.Groups(HandleOfObject(target.Key)));
            return dependencies;
        }

        // The groups of a dependency past AcDbAssocDependency: its version, status, four flags, order, what it depends on, a
        // flag, the dependencies before and after it on that object, its body and its index.
        private List<KeyValuePair<int, string>> DependencyGroups(DxfItem dependency, out int at)
        {
            List<DxfTypedValue> tail = TailOf(dependency, 0);
            at = After(tail, "AcDbAssocDependency");
            return at >= 0 && at + 12 < tail.Count && tail[at + 7].TypeCode == 330 && tail[at + 12].TypeCode == 90
                ? Pairs(tail)
                : null;
        }

        private void SetDependencyIndex(DxfItem dependency, int index)
        {
            if (DependencyGroups(dependency, out int at) is List<KeyValuePair<int, string>> groups)
            {
                groups[at + 12] = Number(90, index);
                ReplaceTail(dependency, 0, groups);
            }
        }

        private void SetDependencyChain(DxfItem dependency, string previous, string next)
        {
            if (DependencyGroups(dependency, out int at) is List<KeyValuePair<int, string>> groups)
            {
                if (previous != null)
                {
                    groups[at + 9] = new KeyValuePair<int, string>(330, previous);
                }

                if (next != null)
                {
                    groups[at + 10] = new KeyValuePair<int, string>(330, next);
                }

                ReplaceTail(dependency, 0, groups);
            }
        }

        // Chains the copied dependencies on each object, after those it had, and names each among its reactors.
        private void Chain(List<string> dependencies)
        {
            var on = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            var order = new List<string>();

            foreach (string handle in dependencies)
            {
                string target = DependedOn(ObjectItem(handle));

                if (!on.TryGetValue(target, out List<string> list))
                {
                    on.Add(target, list = new List<string>());
                    order.Add(target);
                }

                list.Add(handle);
            }

            foreach (string target in order)
            {
                DxfItem item = ObjectItem(target) ?? Database.ItemByHandle(target);

                if (item == null || item.IsRemoved)
                {
                    continue;
                }

                List<string> added = on[target];
                string previous = "0";

                // The end of the chain of those it had.
                foreach (string reactor in ReactorsOf(item))
                {
                    if (
                        !added.Contains(reactor, StringComparer.OrdinalIgnoreCase)
                        && ObjectItem(reactor) is DxfItem held
                        && DependencyGroups(held, out int at) is List<KeyValuePair<int, string>> groups
                        && DxfDatabase.SameHandle(groups[at + 7].Value, target)
                        && groups[at + 10].Value.Trim() == "0"
                    )
                    {
                        previous = reactor;
                    }
                }

                if (previous != "0")
                {
                    SetDependencyChain(ObjectItem(previous), null, added[0]);
                }

                for (int i = 0; i < added.Count; i++)
                {
                    SetDependencyChain(
                        ObjectItem(added[i]),
                        i == 0 ? previous : added[i - 1],
                        i + 1 < added.Count ? added[i + 1] : "0"
                    );
                    SetReactor(item, added[i], true);
                }
            }
        }

        // The value of a variable: it stands after the name and the three texts beside it.
        // Whether two variables hold one value, as two written of one computation do.
        private static bool SameNumber(double? first, double? second) =>
            first is double a && second is double b
                ? Math.Abs(a - b) <= 1e-9 * Math.Max(1.0, Math.Abs(b))
                : first.HasValue == second.HasValue;

        private static double? NumberOf(DxfFile file, DxfItem variable)
        {
            List<DxfTypedValue> tail = file.TailOf(variable, 0);

            foreach (
                DxfTypedValue group in tail.Skip(After(tail, "AcDbAssocVariable"))
                    .SkipWhile(g => g.TypeCode != 1)
                    .SkipWhile(g => g.TypeCode == 1)
                    .Take(1)
            )
            {
                return group.TypeCode == 40 || group.TypeCode == 90 ? Numbers.Parse(group.Value) : (double?)null;
            }

            return null;
        }

        // A name in an expression, which the exponent of a number is not.
        private static readonly Regex NamesInExpression = new Regex(@"(?<![\p{L}\p{N}_$.])[\p{L}_$][\p{L}\p{N}_$]*");

        internal static string Renamed(string expression, Dictionary<string, string> renamed)
        {
            if (renamed.Count == 0 || string.IsNullOrEmpty(expression))
            {
                return expression;
            }

            return NamesInExpression.Replace(expression, match =>
                renamed.TryGetValue(match.Value, out string now) ? now : match.Value
            );
        }

        // Writes the name and expression of each dimensional constraint copied into its dimension and the dependency's body,
        // where either changed: "d4=d5/2", and the value where the expression was left empty. In a block definition AutoCAD
        // 2021 writes the value alone ("50.0100", "R10.0000" in the picture), and name and expression again out of one. A
        // copy within the drawing is given a picture of its own.
        private void ShowDimensions(
            CopiedNetwork source,
            List<CopiedVariable> carried,
            Dictionary<string, string> renamed,
            Dictionary<string, string> map,
            bool shared
        )
        {
            Dictionary<string, DxfConstraintGraph.Node> constraints = null;

            foreach (CopiedVariable variable in carried.Where(v => v.Dimensional))
            {
                string here = map[variable.Handle];
                bool changed = variable.NewName != variable.Name;
                bool emptied = variable.Expression.Length == 0;
                bool follows = renamed.Count > 0 && Renamed(variable.Expression, renamed) != variable.Expression;
                bool rewritten = changed || emptied || follows || variable.Fixed.Count > 0;

                bool into = source.Definition && !source.FromDefinition;
                bool outOf = source.FromDefinition && !source.Definition;

                if (!rewritten && !shared && !into && !outOf)
                {
                    continue;
                }

                // The dependencies of the value and of the dimension come to the constraint together.
                constraints = constraints ?? ConstraintsOf(source);

                if (
                    !constraints.TryGetValue(here, out DxfConstraintGraph.Node constraint)
                    || !(
                        constraint.Values.Select(ObjectItem).FirstOrDefault(d => d?.Type == "ACDBASSOCDEPENDENCY")
                        is DxfItem dependency
                    )
                )
                {
                    continue;
                }

                DxfItem body = TailOf(dependency, 0)
                    .Where(g => g.TypeCode == 360 && g.Value.Trim() != "0")
                    .Select(g => ObjectItem(g.Value.Trim()))
                    .FirstOrDefault(o => o != null);
                double? number = NumberOf(this, ObjectItem(here));
                bool angle = constraint.Class.EndsWith("AngleConstraint", StringComparison.Ordinal);
                string value = number is double read ? DxfBlockConstraints.Shown(read, Database, angle) : null;

                string Text(string was)
                {
                    int equals = was.IndexOf('=');
                    bool named = string.Equals(was.Trim(), variable.Name, StringComparison.OrdinalIgnoreCase);

                    if (into)
                    {
                        // AutoCAD 2021 writes the value anew by the drawing's units, a plain number too.
                        return value != null && (equals >= 0 || named || Numbers.TryRead(was, out double _))
                            ? value
                            : was;
                    }

                    if (outOf && equals < 0 && !named && value != null && was.Length > 0)
                    {
                        string expression = Renamed(variable.Expression, renamed);
                        bool plain = expression.Length == 0 || Numbers.TryRead(expression, out double _);
                        return variable.NewName + "=" + (plain ? was : expression);
                    }

                    if (!rewritten)
                    {
                        return was;
                    }

                    // Shown by its name alone, or by its value alone.
                    if (equals < 0)
                    {
                        return named ? variable.NewName : was;
                    }

                    string right = emptied
                        ? value ?? was.Substring(equals + 1)
                        : Renamed(Renamed(was.Substring(equals + 1), variable.Fixed), renamed);
                    return variable.NewName + "=" + right;
                }

                if (body != null)
                {
                    List<DxfTypedValue> tail = TailOf(body, 0);
                    int text = tail.FindIndex(g => g.TypeCode == 1);

                    if (text >= 0)
                    {
                        List<KeyValuePair<int, string>> groups = Pairs(tail);
                        groups[text] = new KeyValuePair<int, string>(1, Text(groups[text].Value));
                        ReplaceTail(body, 0, groups);
                    }
                }

                if (
                    Database.ItemByHandle(DependedOn(dependency)) is DxfItem drawn
                    && DxfEntity.Of(drawn) is DxfDimension dimension
                )
                {
                    if (shared)
                    {
                        OwnPicture(dimension);
                    }

                    string was = dimension.DimensionText;
                    dimension.DimensionText = Text(was);

                    if (was.Length > 0 && dimension.DimensionText != was)
                    {
                        string name = variable.NewName;
                        ShowInPicture(dimension, was, IsValueAlone(dimension.DimensionText, name));
                    }
                }
            }
        }

        // A copy within the drawing is drawn by the block of what it was copied from, and is given one of its own, as
        // AutoCAD 2021 gives every dimension copied; an annotative one a block of its own for each scale too.
        internal static void OwnPicture(DxfDimension dimension, Queue<DxfBlockTableRecord> spare = null)
        {
            DxfBlockTableRecord picture = dimension.DimBlock;

            if (picture == null)
            {
                return;
            }

            List<DxfDBObject.DimensionPicture> scales =
                dimension.Annotative == DxfAnnotativeStates.True ? dimension.DimensionPictures() : null;
            DxfBlockTableRecord own = CopyOf(picture);
            dimension.DimBlock = own;

            foreach (DxfDBObject.DimensionPicture scale in scales ?? new List<DxfDBObject.DimensionPicture>())
            {
                if (scale.Block != null)
                {
                    dimension.SetContextBlock(scale.Key, scale.Block == picture ? own : CopyOf(scale.Block));
                }
            }

            DxfBlockTableRecord CopyOf(DxfBlockTableRecord drawn)
            {
                DxfBlockTableRecord copy;

                if (spare == null || spare.Count == 0)
                {
                    return CopyOfPicture(dimension.Item.File.Database, drawn, "*D");
                }

                copy = spare.Dequeue();
                copy.ToList().ForEach(old => old.Erase());

                foreach (DxfEntity entity in drawn.ToList())
                {
                    copy.AppendEntity((DxfEntity)entity.Clone());
                }

                return copy;
            }
        }

        /// <summary>A new block of a name AutoCAD gives itself, <paramref name="prefix"/> and a number, holding a copy of each entity of another.</summary>
        internal static DxfBlockTableRecord CopyOfPicture(
            DxfDatabase database,
            DxfBlockTableRecord drawn,
            string prefix
        )
        {
            var copy = new DxfBlockTableRecord { Name = prefix };
            database.BlockTable.Add(copy);

            foreach (DxfEntity entity in drawn.ToList())
            {
                copy.AppendEntity((DxfEntity)entity.Clone());
            }

            return copy;
        }

        /// <summary>
        /// Gives each dimension of a dynamic block's anonymous block a picture no other dimension names, or none, as AutoCAD
        /// 2021 writes them: a dimension of the block's constraints (on <c>*ADSK_CONSTRAINTS</c>) names no block and is hidden,
        /// any other has a block of its own. AutoCAD renames the blocks it names itself as it reads a DXF, and refuses one of
        /// a constraint whose block another dimension took ("Invalid dimension block name.").
        /// </summary>
        internal static void SettlePictures(
            DxfBlockTableRecord dynamic,
            DxfBlockTableRecord anonymous,
            Queue<DxfBlockTableRecord> spare = null
        )
        {
            var taken = PicturesOf(dynamic);

            foreach (DxfDimension dimension in anonymous.OfType<DxfDimension>().ToList())
            {
                string named = dimension.PictureName;

                if (named.Length == 0 || IsOfConstraints(dimension))
                {
                    // AutoCAD keeps these hidden in its own anonymous copies (Parking's six read as hidden, plugin D26b).
                    dimension.DropPicture();
                    dimension.Visible = false;
                }
                else if (!taken.Add(named))
                {
                    OwnPicture(dimension, spare);
                    taken.Add(dimension.PictureName);
                }
            }
        }

        /// <summary>The names of the blocks that draw the dimensions of a block, those of each scale of an annotative one too.</summary>
        internal static HashSet<string> PicturesOf(DxfBlockTableRecord block)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (DxfDimension dimension in block.OfType<DxfDimension>())
            {
                if (dimension.PictureName.Length > 0)
                {
                    names.Add(dimension.PictureName);
                }

                if (dimension.Annotative == DxfAnnotativeStates.True)
                {
                    names.UnionWith(
                        dimension.DimensionPictures().Where(p => p.Block != null).Select(p => p.Block.Name)
                    );
                }
            }

            return names;
        }

        /// <summary>
        /// The blocks of the dimensions of an anonymous block that are theirs to erase with them: those nothing else draws by,
        /// as an exploded copy does, and none the definition's dimensions name, as those of a file written before
        /// <see cref="SettlePictures"/> do. Found without a walk of the file for each INSERT set.
        /// </summary>
        internal HashSet<string> OwnPicturesOf(DxfBlockTableRecord anonymous, DxfBlockTableRecord dynamic)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> definitions = null;

            foreach (DxfDimension dimension in anonymous.OfType<DxfDimension>())
            {
                string name = dimension.PictureName;

                if (!name.StartsWith("*D", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // Asked first: the definition's picture is named by every copy ever made of its dimension.
                definitions = definitions ?? PicturesOf(dynamic);

                if (definitions.Contains(name) || !DrawnOnlyBy(name, dimension.Handle))
                {
                    continue;
                }

                names.Add(name);

                if (dimension.Annotative == DxfAnnotativeStates.True)
                {
                    names.UnionWith(
                        dimension
                            .DimensionPictures()
                            .Where(p => p.Block != null && !definitions.Contains(p.Block.Name))
                            .Select(p => p.Block.Name)
                    );
                }
            }

            return names;
        }

        /// <summary>
        /// The blocks of the names <see cref="OwnPicturesOf"/> gave, to draw the dimensions copied anew: a block taken out and
        /// another named in its place had 1 000 INSERTs set again walk the whole drawing for each name.
        /// </summary>
        internal Queue<DxfBlockTableRecord> SparePictures(HashSet<string> names) =>
            new Queue<DxfBlockTableRecord>(
                names
                    .Where(Database.BlockTable.Has)
                    .OrderBy(n => n, StringComparer.Ordinal)
                    .Select(n => Database.BlockTable[n])
            );

        private static bool IsDimensionType(string type) =>
            type == "DIMENSION" || type == "ARC_DIMENSION" || type == "LARGE_RADIAL_DIMENSION";

        /// <summary>Whether a dimension is one of dynamic constraints, on AutoCAD's hidden layer for them.</summary>
        internal static bool IsOfConstraints(DxfDimension dimension) =>
            string.Equals(dimension.Layer, "*ADSK_CONSTRAINTS", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Takes the name of the picture out of each dimension of constraints in an anonymous block of the drawing that shares
        /// it with another dimension, or out of one exploded into a space, as a file written before
        /// <see cref="SettlePictures"/> holds them; whether any was.
        /// </summary>
        internal bool DropSharedConstraintPictures()
        {
            var named = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            Flush();

            foreach (Rec record in RecordsOfType(IsEntitySection, IsDimensionType))
            {
                string name = DxfReader.NameOf(Record(record).Text(2) ?? string.Empty);
                named.TryGetValue(name, out int times);
                named[name] = times + 1;
            }

            if (named.All(n => n.Key.Length == 0 || n.Value < 2))
            {
                return false;
            }

            bool dropped = false;
            DxfDatabase database = Database ?? DxfDatabase.AsWritten(this);

            foreach (DxfBlockTableRecord block in database.BlockTable.ToList())
            {
                if (!block.IsLayout && !block.Name.StartsWith("*U", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                foreach (DxfDimension dimension in block.OfType<DxfDimension>().ToList())
                {
                    string name = dimension.PictureName;

                    if (name.Length > 0 && named[name] > 1 && IsOfConstraints(dimension))
                    {
                        dimension.DropPicture();
                        dimension.Visible = false;
                        named[name]--;
                        dropped = true;
                    }
                }
            }

            return dropped;
        }

        private static bool IsValueAlone(string text, string name) =>
            text.IndexOf('=') < 0 && !string.Equals(text.Trim(), name, StringComparison.OrdinalIgnoreCase);

        // Writes the text of a copied dimension in its picture, in the place of the one it had. About a value alone AutoCAD
        // 2021 draws what the dimension measures: R before a radius, the sign of a diameter, degrees after an angle.
        private void ShowInPicture(DxfDimension dimension, string was, bool alone)
        {
            string before =
                dimension is DxfRadialDimension || dimension is DxfRadialDimensionLarge ? "R"
                : dimension is DxfDiametricDimension ? "\u2205"
                : string.Empty;
            string after =
                dimension is DxfLineAngularDimension2 || dimension is DxfPoint3AngularDimension
                    ? "\u00B0"
                    : string.Empty;

            foreach (DxfMText text in dimension.DimBlock?.OfType<DxfMText>().ToList() ?? new List<DxfMText>())
            {
                string contents = text.Contents;

                // The signs about the text it had go with it.
                if (after.Length > 0 && contents.EndsWith(was + after, StringComparison.Ordinal))
                {
                    contents = contents.Substring(0, contents.Length - after.Length);
                }

                if (!contents.EndsWith(was, StringComparison.Ordinal))
                {
                    continue;
                }

                string head = contents.Substring(0, contents.Length - was.Length);

                if (before.Length > 0 && was.IndexOf('=') < 0 && head.EndsWith(before, StringComparison.Ordinal))
                {
                    head = head.Substring(0, head.Length - before.Length);
                }

                text.Contents = alone
                    ? head + before + dimension.DimensionText + after
                    : head + dimension.DimensionText;
            }
        }

        // The dimensional constraints of the groups placed, by the handle here of the variable each takes its value from.
        private Dictionary<string, DxfConstraintGraph.Node> ConstraintsOf(CopiedNetwork source)
        {
            var found = new Dictionary<string, DxfConstraintGraph.Node>(StringComparer.OrdinalIgnoreCase);

            foreach (DxfConstraintGraph.Node node in source.Groups.SelectMany(g => g.Value.Nodes))
            {
                foreach (string held in node.IsDimensional ? node.Values : Enumerable.Empty<string>())
                {
                    if (
                        ObjectItem(held) is DxfItem dependency
                        && dependency.Type == "ACDBASSOCVALUEDEPENDENCY"
                        && !found.ContainsKey(DependedOn(dependency))
                    )
                    {
                        found.Add(DependedOn(dependency), node);
                    }
                }
            }

            return found;
        }

        #endregion
    }
}
