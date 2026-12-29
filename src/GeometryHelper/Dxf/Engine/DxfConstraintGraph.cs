using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// The nodes and dependencies of a group of 2D constraints (ACDBASSOC2DCONSTRAINTGROUP), taken apart to be cut to what is
    /// kept and put together again, as AutoCAD 2021 cuts a group when its entities are copied without the rest or erased:
    /// a geometry that no constraint is left on goes with its points, a constraint goes with whatever it ties that went,
    /// the node ids and the indices of the dependencies stay as they were. Both layouts are read and written: that of R2018,
    /// which lists the classes and ids first, and that of R2010, which writes each node after its class.
    /// </summary>
    internal sealed class DxfConstraintGraph
    {
        internal sealed class Node
        {
            internal int Id;
            internal string Class = string.Empty;
            internal List<int> Links = new List<int>();

            /// <summary>The group 70 of the node.</summary>
            internal KeyValuePair<int, string> Flags;

            /// <summary>The groups of the node's class.</summary>
            internal List<KeyValuePair<int, string>> Fields = new List<KeyValuePair<int, string>>();

            internal bool IsPoint => Class == "AcConstrainedImplicitPoint";

            internal bool IsHelper =>
                Class == "AcConstrainedDatumLine" || Class == "AcConstrained2PointsConstructionLine";

            internal bool IsGeometry => Class.StartsWith("AcConstrained", StringComparison.Ordinal) && !IsPoint;

            /// <summary>The geometry of a block, held as one: it has no dependency of its own, its members name it.</summary>
            internal bool IsRigidSet => Class == "AcConstrainedRigidSet";

            /// <summary>
            /// Where the node names the node it belongs to: the rigid set of a curve or a point (the 90 past its dependency),
            /// the constraint made of others of one of its parts (its first 90); -1 where it names none.
            /// </summary>
            internal int HolderAt
            {
                get
                {
                    int at = Class.StartsWith("AcConstrained", StringComparison.Ordinal) ? 1 : 0;

                    // The datum line of a horizontal or vertical constraint is the last 90, not this one.
                    return
                        at < Fields.Count
                        && Fields[at].Key == 90
                        && Whole(Fields[at].Value) > 0
                        && (Datum < 0 || Fields.FindLastIndex(f => f.Key == 90) != at)
                        ? at
                        : -1;
                }
            }

            /// <summary>The node it belongs to (<see cref="HolderAt"/>); -1 where none.</summary>
            internal int Holder => HolderAt < 0 ? -1 : Whole(Fields[HolderAt].Value);

            /// <summary>
            /// Where the count of the nodes a node lists past its links stands, the identifiers after it: the implicit points
            /// of a spline, the members of a rigid set, the parts of a smooth constraint; -1 for other classes.
            /// </summary>
            internal int ListAt
            {
                get
                {
                    if (Class != "AcConstrainedSpline" && !IsRigidSet && Class != "AcG2SmoothConstraint")
                    {
                        return -1;
                    }

                    // The count and the identifiers are the groups 90 the node ends in.
                    int first = Fields.FindLastIndex(f => f.Key != 90) + 1;
                    return first < Fields.Count && Whole(Fields[first].Value) == Fields.Count - first - 1 ? first : -1;
                }
            }

            /// <summary>Lists these nodes in place of those listed (<see cref="ListAt"/>).</summary>
            internal void SetList(List<int> ids)
            {
                int at = ListAt;

                if (at >= 0)
                {
                    Fields.RemoveRange(at, Fields.Count - at);
                    Fields.Add(Pair(90, ids.Count));
                    Fields.AddRange(ids.Select(i => Pair(90, i)));
                }
            }

            /// <summary>The nodes listed (<see cref="ListAt"/>).</summary>
            internal List<int> List =>
                ListAt < 0 ? new List<int>() : Fields.Skip(ListAt + 1).Select(f => Whole(f.Value)).ToList();

            /// <summary>Gives every identifier the node holds, its own, its links and those its class names, the one the map gives.</summary>
            internal void Renumber(Dictionary<int, int> ids)
            {
                int Now(int id) => ids.TryGetValue(id, out int moved) ? moved : id;

                if (IsPoint || Datum >= 0)
                {
                    int at = Fields.FindLastIndex(f => f.Key == 90);
                    Fields[at] = Pair(90, Now(Whole(Fields[at].Value)));
                }

                if (HolderAt >= 0)
                {
                    Fields[HolderAt] = Pair(90, Now(Holder));
                }

                if (ListAt >= 0)
                {
                    SetList(List.ConvertAll(Now));
                }

                Links = Links.ConvertAll(Now);
                Id = Now(Id);
            }

            internal bool IsDimensional =>
                Class == "AcDistanceConstraint"
                || Class == "AcAngleConstraint"
                || Class == "Ac3PointAngleConstraint"
                || Class == "AcRadiusDiameterConstraint";

            /// <summary>The curve an implicit point is a point of: the last group 90 of its class.</summary>
            internal int Owner => IsPoint ? Whole(Fields.Last(f => f.Key == 90).Value) : -1;

            /// <summary>The datum line a horizontal or vertical constraint takes its direction from; -1 where none.</summary>
            internal int Datum =>
                Class == "AcHorizontalConstraint" || Class == "AcVerticalConstraint"
                    ? Whole(Fields.Last(f => f.Key == 90).Value)
                    : -1;

            /// <summary>The dependency of a geometry on its entity; null for none.</summary>
            internal string Dependency =>
                IsGeometry && Fields.Count > 0 && Fields[0].Key == 330 && Fields[0].Value.Trim() != "0"
                    ? Fields[0].Value.Trim()
                    : null;

            /// <summary>The dependencies a dimensional constraint takes its value and its dimension from (340).</summary>
            internal IEnumerable<string> Values =>
                Fields.Where(f => f.Key == 340 && f.Value.Trim() != "0").Select(f => f.Value.Trim());
        }

        // The groups of the record before the subclass of the action, then those of it up to the count of the dependencies.
        internal List<KeyValuePair<int, string>> Head;
        internal List<string> Dependencies;

        // From the id of the next node to before the count of the nodes.
        internal List<KeyValuePair<int, string>> Between;
        internal List<Node> Nodes = new List<Node>();

        /// <summary>Whether the classes and ids of the nodes are listed first, as R2018 writes them.</summary>
        internal bool Listed;

        /// <summary>Whether a transformation has changed the nodes since the group was read.</summary>
        internal bool Moved;

        // Where the subclass of the action begins in the head, past its marker.
        private int _action;

        /// <summary>The index of the group among the actions of its network.</summary>
        internal int Index
        {
            get => Whole(Head[_action + 4].Value);
            set => Head[_action + 4] = Pair(90, value);
        }

        /// <summary>The network the group is listed by.</summary>
        internal string Network
        {
            set => Head[_action + 2] = new KeyValuePair<int, string>(330, value);
        }

        /// <summary>The greatest index a dependency of the group has been given.</summary>
        internal int LastDependency
        {
            get => Whole(Head[_action + 5].Value);
            set => Head[_action + 5] = Pair(90, value);
        }

        /// <summary>The greatest id a node of the group has been given.</summary>
        internal int LastNode
        {
            get => Whole(Between[0].Value);
            set => Between[0] = Pair(90, value);
        }

        private static KeyValuePair<int, string> Pair(int code, int value) =>
            new KeyValuePair<int, string>(code, value.ToString(CultureInfo.InvariantCulture));

        internal static int Whole(string text) =>
            int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 0;

        // The points that place the work plane of the group: its origin and its two axes.
        private int PlaneAt()
        {
            for (int i = _action; i + 8 < Head.Count; i++)
            {
                if (Head[i].Key == 10)
                {
                    return i;
                }
            }

            return -1;
        }

        internal GeoPoint3[] Plane
        {
            get
            {
                int at = PlaneAt();
                return Enumerable.Range(0, 3).Select(i => PointAt(Head, at + i * 3)).ToArray();
            }
            set
            {
                int at = PlaneAt();

                for (int i = 0; i < 3; i++)
                {
                    SetPoint(Head, at + i * 3, value[i]);
                }
            }
        }

        // The matrix of a rigid set, 4 by 4 by rows, moved with its members: its first three columns are directions, the
        // fourth the place, as AutoCAD 2021 copies one 300 along Y with 300 in that column.
        private static void PlaceMatrix(
            Node node,
            Func<GeoPoint3, GeoPoint3> point,
            Func<GeoVector3, GeoVector3> direction,
            double factor
        )
        {
            int first = node.Fields.FindIndex(f => f.Key == 40);

            if (first < 0 || first + 12 > node.Fields.Count)
            {
                return;
            }

            for (int column = 0; column < 4; column++)
            {
                var was = new double[3];

                for (int row = 0; row < 3; row++)
                {
                    was[row] = Numbers.Parse(node.Fields[first + 4 * row + column].Value);
                }

                double[] now;

                if (column == 3)
                {
                    GeoPoint3 moved = point(new GeoPoint3(was[0], was[1], was[2]));
                    now = new[] { moved.X, moved.Y, moved.Z };
                }
                else
                {
                    GeoVector3 turned = direction(new GeoVector3(was[0], was[1], was[2])) * factor;
                    now = new[] { turned.X, turned.Y, turned.Z };
                }

                for (int row = 0; row < 3; row++)
                {
                    node.Fields[first + 4 * row + column] = new KeyValuePair<int, string>(40, Numbers.Exact(now[row]));
                }
            }
        }

        private static GeoPoint3 PointAt(List<KeyValuePair<int, string>> groups, int at) =>
            new GeoPoint3(
                Numbers.Parse(groups[at].Value),
                Numbers.Parse(groups[at + 1].Value),
                Numbers.Parse(groups[at + 2].Value)
            );

        private static void SetPoint(List<KeyValuePair<int, string>> groups, int at, GeoPoint3 point)
        {
            groups[at] = new KeyValuePair<int, string>(groups[at].Key, Numbers.Exact(point.X));
            groups[at + 1] = new KeyValuePair<int, string>(groups[at + 1].Key, Numbers.Exact(point.Y));
            groups[at + 2] = new KeyValuePair<int, string>(groups[at + 2].Key, Numbers.Exact(point.Z));
        }

        /// <summary>
        /// Takes apart the groups of a constraint group's record, as <see cref="DxfFile.TailOf"/> reads them; null where they
        /// are not as either layout writes them.
        /// </summary>
        internal static DxfConstraintGraph Read(IReadOnlyList<DxfTypedValue> record)
        {
            var groups = record.Select(g => new KeyValuePair<int, string>(g.TypeCode, g.Value)).ToList();
            var graph = new DxfConstraintGraph();
            graph._action = groups.FindIndex(g => g.Key == 100 && g.Value.Trim() == "AcDbAssocAction") + 1;

            if (graph._action <= 0)
            {
                return null;
            }

            graph.Head = groups;
            int plane = graph.PlaneAt();

            // The plane is followed by the body (360), the count of the dependencies (90) and their pointers (360).
            if (plane < 0 || plane + 11 > groups.Count || groups[plane + 10].Key != 90)
            {
                return null;
            }

            int count = Whole(groups[plane + 10].Value);
            int after = plane + 11 + count;

            if (count < 0 || after >= groups.Count || groups.Skip(plane + 11).Take(count).Any(g => g.Key != 360))
            {
                return null;
            }

            graph.Dependencies = groups.GetRange(plane + 11, count).ConvertAll(g => g.Value.Trim());
            graph.Head = groups.GetRange(0, plane + 10);
            int first = groups.FindIndex(after, g => g.Key == 1);

            // A group of no nodes has nothing to take apart.
            if (first < after + 2 || groups[first - 1].Key != 90)
            {
                return null;
            }

            int nodes = Whole(groups[first - 1].Value);
            graph.Between = groups.GetRange(after, first - 1 - after);
            graph.Listed = first + 1 < groups.Count && groups[first + 1].Key == 90;
            return
                (graph.Listed ? graph.ReadListed(groups, first, nodes) : graph.ReadInline(groups, first))
                && graph.Nodes.Count == nodes
                ? graph
                : null;
        }

        private bool ReadInline(List<KeyValuePair<int, string>> groups, int at)
        {
            while (at < groups.Count)
            {
                int next = groups.FindIndex(at + 1, g => g.Key == 1);
                next = next < 0 ? groups.Count : next;

                // Its class, its group (330), its id, its flags and the count of its links.
                if (next - at < 5 || groups[at + 1].Key != 330)
                {
                    return false;
                }

                int links = Whole(groups[at + 4].Value);

                if (links < 0 || next - at < 5 + links)
                {
                    return false;
                }

                Nodes.Add(
                    new Node
                    {
                        Class = groups[at].Value.Trim(),
                        Id = Whole(groups[at + 2].Value),
                        Flags = groups[at + 3],
                        Links = groups.GetRange(at + 5, links).ConvertAll(g => Whole(g.Value)),
                        Fields = groups.GetRange(at + 5 + links, next - at - 5 - links),
                    }
                );
                at = next;
            }

            return true;
        }

        private bool ReadListed(List<KeyValuePair<int, string>> groups, int at, int count)
        {
            var listed = new List<KeyValuePair<int, string>>();

            for (; listed.Count < count && at + 1 < groups.Count && groups[at].Key == 1; at += 2)
            {
                listed.Add(new KeyValuePair<int, string>(Whole(groups[at + 1].Value), groups[at].Value.Trim()));
            }

            // Each node opens with its id, the count of its links, the links and its flags (70).
            bool Opens(int p, int id, out int links)
            {
                links = 0;

                if (
                    p + 1 >= groups.Count
                    || groups[p].Key != 90
                    || groups[p + 1].Key != 90
                    || Whole(groups[p].Value) != id
                    || (links = Whole(groups[p + 1].Value)) < 0
                    || p + 2 + links >= groups.Count
                )
                {
                    return false;
                }

                for (int i = 0; i < links; i++)
                {
                    if (groups[p + 2 + i].Key != 90)
                    {
                        return false;
                    }
                }

                return groups[p + 2 + links].Key == 70;
            }

            // Past the groups the class of a node gives it from p on; -1 where they are not there.
            int End(int p, string kind)
            {
                foreach (int code in DxfConstraintNodes.FieldCodes(kind, true, () => groups[p - 1].Value))
                {
                    if (p >= groups.Count || groups[p].Key != code)
                    {
                        return -1;
                    }

                    p++;
                }

                return p;
            }

            for (int k = 0; k < listed.Count; k++)
            {
                if (!Opens(at, listed[k].Key, out int links))
                {
                    return false;
                }

                int data = at + 3 + links;
                int end = groups.Count;

                if (k + 1 < listed.Count)
                {
                    // A node ends where what its class holds ends. A rigid set ends in the identifiers of its members, which a
                    // search for where the next node opens takes for that node: members 1, 3 and 5 before the node 3.
                    end = End(data, listed[k].Value);

                    if (end < 0 || !Opens(end, listed[k + 1].Key, out _))
                    {
                        end = data;

                        while (end < groups.Count && !Opens(end, listed[k + 1].Key, out _))
                        {
                            end++;
                        }
                    }
                }

                Nodes.Add(
                    new Node
                    {
                        Class = listed[k].Value,
                        Id = listed[k].Key,
                        Flags = groups[at + 2 + links],
                        Links = groups.GetRange(at + 2, links).ConvertAll(g => Whole(g.Value)),
                        Fields = groups.GetRange(data, end - data),
                    }
                );
                at = end;
            }

            return true;
        }

        /// <summary>The groups of the group's record as they are now, for <see cref="DxfFile.ReplaceTail"/>.</summary>
        internal List<KeyValuePair<int, string>> Groups(string handle)
        {
            var groups = new List<KeyValuePair<int, string>>(Head);
            groups.Add(Pair(90, Dependencies.Count));
            groups.AddRange(Dependencies.Select(d => new KeyValuePair<int, string>(360, d)));
            groups.AddRange(Between);
            groups.Add(Pair(90, Nodes.Count));

            if (Listed)
            {
                foreach (Node node in Nodes)
                {
                    groups.Add(new KeyValuePair<int, string>(1, node.Class));
                    groups.Add(Pair(90, node.Id));
                }
            }

            foreach (Node node in Nodes)
            {
                if (Listed)
                {
                    groups.Add(Pair(90, node.Id));
                    groups.Add(Pair(90, node.Links.Count));
                    groups.AddRange(node.Links.Select(l => Pair(90, l)));
                    groups.Add(node.Flags);
                }
                else
                {
                    groups.Add(new KeyValuePair<int, string>(1, node.Class));
                    groups.Add(new KeyValuePair<int, string>(330, handle));
                    groups.Add(Pair(90, node.Id));
                    groups.Add(node.Flags);
                    groups.Add(Pair(90, node.Links.Count));
                    groups.AddRange(node.Links.Select(l => Pair(90, l)));
                }

                groups.AddRange(node.Fields);
            }

            return groups;
        }

        /// <summary>
        /// Cuts the group to the geometry whose dependency stays, as AutoCAD 2021 does; without its dimensional constraints
        /// where <paramref name="dimensional"/> is false, as it inserts a drawing scaled. A constraint goes with whatever it
        /// ties that went, a geometry with no constraint left goes with its points, and a helper line with the constraints
        /// that take their direction from it or tie the points it goes through. A dimensional constraint whose value or dimension is one of those
        /// <paramref name="goes"/> names goes too, as it does when its dimension is erased. Gives the dependencies that stay:
        /// those of the geometry kept and those the dimensional constraints kept take their values and dimensions from.
        /// </summary>
        internal HashSet<string> Cut(Func<string, bool> stays, bool dimensional, Func<string, bool> goes = null)
        {
            Dictionary<int, Node> byId = Nodes.ToDictionary(n => n.Id);
            var dead = new HashSet<int>(
                Nodes
                    .Where(n => n.IsGeometry && !n.IsHelper && !n.IsRigidSet && !(n.Dependency is string d && stays(d)))
                    .Select(n => n.Id)
            );
            dead.UnionWith(Nodes.Where(n => n.IsPoint && dead.Contains(n.Owner)).Select(n => n.Id).ToList());

            // A point put on its own curve or on a helper line holds nothing of its own.
            bool Structural(Node n) =>
                !n.IsGeometry
                && !n.IsPoint
                && n.Links.Count == 2
                && n.Links.Any(a =>
                    byId.TryGetValue(a, out Node point)
                    && point.IsPoint
                    && n.Links.Any(b =>
                        b != a && byId.TryGetValue(b, out Node curve) && (point.Owner == b || curve.IsHelper)
                    )
                );

            // A helper line that lost one of the points put on it is gone, with the constraints that use it.
            dead.UnionWith(
                Nodes
                    .Where(n => Structural(n) && n.Links.Any(dead.Contains))
                    .SelectMany(n => n.Links)
                    .Where(l => byId.TryGetValue(l, out Node curve) && curve.IsHelper)
                    .ToList()
            );

            bool Real(Node n) => !n.IsGeometry && !n.IsPoint && !Structural(n);

            // A constraint made of others goes with any part of it that lost what it ties, and takes the other parts along;
            // what ties a constraint that went, a parameter of a point on it, goes too.
            for (bool more = true; more; )
            {
                more = false;

                foreach (Node node in Nodes.Where(n => Real(n) && !dead.Contains(n.Id)))
                {
                    bool gone =
                        node.Links.Any(dead.Contains)
                        || (node.Holder >= 0 && dead.Contains(node.Holder))
                        || node.List.Any(dead.Contains);

                    if (gone && (!node.IsDimensional || dimensional))
                    {
                        dead.Add(node.Id);
                        more = true;

                        if (node.Holder >= 0)
                        {
                            more |= dead.Add(node.Holder);
                        }
                    }
                }
            }
            var live = Nodes
                .Where(n =>
                    Real(n)
                    && (dimensional || !n.IsDimensional)
                    && (goes == null || !n.Values.Any(goes))
                    && !n.Links.Any(dead.Contains)
                    && !dead.Contains(n.Id)
                    && !(n.Datum >= 0 && dead.Contains(n.Datum))
                )
                .ToList();

            // The curve a node ties, itself or by a point of it.
            int Curve(int id) => byId.TryGetValue(id, out Node n) && n.IsPoint ? n.Owner : id;

            var used = new HashSet<int>();

            foreach (Node node in live)
            {
                used.UnionWith(node.Links.Select(Curve));

                if (node.Datum >= 0)
                {
                    used.Add(node.Datum);
                }
            }

            var kept = new HashSet<int>(live.Select(n => n.Id));

            // The lines a three point angle and a horizontal or vertical of two points stand on are put through its points and
            // named by nothing: each stays while a constraint ties the points it goes through.
            foreach (Node helper in Nodes.Where(n => n.IsHelper && !dead.Contains(n.Id) && !used.Contains(n.Id)))
            {
                var on = helper
                    .Links.Where(l => byId.TryGetValue(l, out Node put) && Structural(put))
                    .SelectMany(l => byId[l].Links)
                    .Where(l => l != helper.Id)
                    .ToList();

                if (
                    on.Count > 1
                    && byId[on[0]]
                        .Links.Any(l =>
                            kept.Contains(l) && byId.TryGetValue(l, out Node tie) && on.All(tie.Links.Contains)
                        )
                )
                {
                    used.Add(helper.Id);
                }
            }

            kept.UnionWith(Nodes.Where(n => n.IsGeometry && used.Contains(n.Id)).Select(n => n.Id).ToList());
            kept.UnionWith(Nodes.Where(n => n.IsPoint && kept.Contains(n.Owner)).Select(n => n.Id).ToList());
            kept.UnionWith(Nodes.Where(n => Structural(n) && n.Links.All(kept.Contains)).Select(n => n.Id).ToList());

            // A rigid set stays with the members that do.
            kept.UnionWith(
                Nodes
                    .Where(n => kept.Contains(n.Id) && n.Holder >= 0)
                    .Select(n => n.Holder)
                    .Where(byId.ContainsKey)
                    .ToList()
            );
            Nodes.RemoveAll(n => !kept.Contains(n.Id));

            foreach (Node node in Nodes)
            {
                node.Links.RemoveAll(l => !kept.Contains(l));
                node.SetList(node.List.FindAll(kept.Contains));
            }

            var needed = new HashSet<string>(
                Nodes.Select(n => n.Dependency).Where(d => d != null).Concat(Nodes.SelectMany(n => n.Values)),
                StringComparer.OrdinalIgnoreCase
            );
            Dependencies.RemoveAll(d => !needed.Contains(d));
            return needed;
        }

        /// <summary>
        /// Takes every point and direction of the nodes by the maps given, and every radius by the factor: a line its base,
        /// direction, start and end, a circle and an arc its centre, normal, reference direction and ends, an ellipse its
        /// centre, major axis and ends, a helper line and a distance its direction.
        /// </summary>
        internal void Place(Func<GeoPoint3, GeoPoint3> point, Func<GeoVector3, GeoVector3> direction, double factor) =>
            Place(Nodes, point, direction, factor, false);

        /// <summary>
        /// Takes the geometry of the dependencies given by a transformation of the world, as AutoCAD 2021 writes the nodes of
        /// objects moved: the points moved, the directions of lines and the axes of ellipses turned, the radii scaled; with
        /// them the geometry of a block held as one (its matrix) and the line of a constraint between two points, which have
        /// no dependency of their own. The normal and the reference direction of a circle or an arc are kept, and mirrored
        /// for a part of another entity, a polyline or a block, whose arc then runs about the other normal; of an ARC the
        /// ends are swapped by a mirror instead (<paramref name="ownNormal"/>: the entity is a CIRCLE or an ARC, which keeps
        /// its normal). False, and nothing changed, where the transformation takes the plane of the group to another or does
        /// not scale it alike; <paramref name="left"/> then says whether it takes the geometry of the dependencies out of that
        /// plane, a point of it off the plane or a circle tilted, where AutoCAD 2021 removes its constraints.
        /// </summary>
        internal bool Transform(HashSet<string> dependencies, GeoTransform3 transform, bool ownNormal, out bool left)
        {
            left = false;
            GeoPoint3[] plane = Plane;
            var x = new GeoVector3(plane[1].X, plane[1].Y, plane[1].Z);
            var y = new GeoVector3(plane[2].X, plane[2].Y, plane[2].Z);
            GeoVector3 z = x.CrossProduct(y);

            // A direction of the plane's own coordinates taken into the world, transformed, and taken back.
            GeoVector3 Linear(GeoVector3 d)
            {
                GeoVector3 world = transform.Transform(x * d.X + y * d.Y + z * d.Z);
                return new GeoVector3(world.DotProduct(x), world.DotProduct(y), world.DotProduct(z));
            }

            GeoPoint3 Point(GeoPoint3 p)
            {
                GeoVector3 from = plane[0] - GeoPoint3.Origin + x * p.X + y * p.Y + z * p.Z;
                GeoVector3 to = transform.Transform(GeoPoint3.Origin + from) - plane[0];
                return new GeoPoint3(to.DotProduct(x), to.DotProduct(y), to.DotProduct(z));
            }

            GeoVector3 along = Linear(new GeoVector3(1, 0, 0));
            GeoVector3 up = Linear(new GeoVector3(0, 1, 0));
            GeoVector3 normal = Linear(new GeoVector3(0, 0, 1));
            double factor = along.Length;
            double slack = Tolerance.Default.EqualVector * factor;

            if (
                !(factor > 0.0)
                || !(Math.Abs(up.Length - factor) <= slack)
                || !(Math.Abs(along.DotProduct(up)) <= slack * factor)
                || !(Math.Abs(along.Z) <= slack)
                || !(Math.Abs(up.Z) <= slack)
                || !(normal.Z > 0.0 && Math.Abs(normal.Z - factor) <= slack)
                || !(Math.Abs(Point(GeoPoint3.Origin).Z) <= Tolerance.Default.EqualPoint)
            )
            {
                bool tilted = !(Math.Abs(along.Z) <= slack) || !(Math.Abs(up.Z) <= slack);
                left = NodesOf(dependencies).Any(node => node.Dependency != null && Leaves(node, tilted, Point));
                return false;
            }

            List<Node> moved = NodesOf(dependencies);
            GeoVector3 Turned(GeoVector3 d) => Linear(d) * (1.0 / factor);
            Place(moved, Point, Turned, factor, true);

            // A mirror runs an arc the other way round.
            if (along.X * up.Y - along.Y * up.X < 0.0)
            {
                foreach (Node node in moved)
                {
                    if (!ownNormal && (node.Class == "AcConstrainedArc" || node.Class == "AcConstrainedCircle"))
                    {
                        Mirrored(node, Turned);
                    }
                    else if (node.Class == "AcConstrainedArc")
                    {
                        int end = node.Fields.FindLastIndex(f => f.Key == 11);
                        int start = end < 0 ? -1 : node.Fields.FindLastIndex(end, f => f.Key == 10);

                        if (start >= 0 && end + 2 < node.Fields.Count)
                        {
                            GeoPoint3 first = PointAt(node.Fields, start);
                            SetPoint(node.Fields, start, PointAt(node.Fields, end));
                            SetPoint(node.Fields, end, first);
                        }
                    }
                }
            }

            return moved.Count > 0;
        }

        // Whether a geometry is taken out of the plane: a circle, an arc or an ellipse whose plane is tilted, or a point of
        // the node taken off it. A line turned about itself stays.
        private static bool Leaves(Node node, bool tilted, Func<GeoPoint3, GeoPoint3> point) =>
            tilted
                && (
                    node.Class.EndsWith("Circle", StringComparison.Ordinal)
                    || node.Class.EndsWith("Arc", StringComparison.Ordinal)
                    || node.Class.EndsWith("Ellipse", StringComparison.Ordinal)
                )
            || Triples(node)
                .Where((at, k) => !IsDirection(node, k))
                .Any(at => !(Math.Abs(point(PointAt(node.Fields, at)).Z) <= Tolerance.Default.EqualPoint));

        // Whether the triple of a node at an index is a direction, not a place; the major axis of an ellipse is one.
        private static bool IsDirection(Node node, int k) =>
            !node.IsGeometry
            || (k > 0 && (node.IsHelper || node.Class == "AcConstrainedLine"))
            || (k == 1 && node.Class == "AcConstrainedBoundedLine")
            || (k == 1 && node.Class.EndsWith("Ellipse", StringComparison.Ordinal))
            || ((k == 1 || k == 2) && (node.Class == "AcConstrainedArc" || node.Class == "AcConstrainedCircle"));

        // The nodes by the dependency they are moved with: those of the dependency, and what has no dependency of its own and
        // goes with one that has, the geometry of a block with its first member and the line through two points with the
        // curve of the first, so that each is moved once however many of them are. Read once for all the moves of the graph.
        private Dictionary<string, List<Node>> _movedWith;

        private List<Node> NodesOf(HashSet<string> dependencies)
        {
            if (_movedWith == null)
            {
                _movedWith = new Dictionary<string, List<Node>>(StringComparer.OrdinalIgnoreCase);
                var byId = new Dictionary<int, Node>();

                foreach (Node node in Nodes)
                {
                    byId[node.Id] = node;
                }

                // The implicit point a constraint holds on a line, and the curve that point is of.
                Node CurveOf(int constraint) =>
                    byId.TryGetValue(constraint, out Node tie)
                    && tie
                        .Links.Select(l => byId.TryGetValue(l, out Node p) && p.IsPoint ? p : null)
                        .FirstOrDefault(p => p != null)
                        is Node point
                    && byId.TryGetValue(point.Owner, out Node curve)
                        ? curve
                        : null;

                foreach (Node node in Nodes)
                {
                    Node with =
                        node.IsRigidSet
                            ? node
                                .List.Select(id => byId.TryGetValue(id, out Node n) ? n : null)
                                .FirstOrDefault(n => n?.Dependency != null)
                        : node.Class == "AcConstrained2PointsConstructionLine" && node.Links.Count > 0
                            ? CurveOf(node.Links[0])
                        : node;

                    if (with?.Dependency is string dependency)
                    {
                        if (!_movedWith.TryGetValue(dependency, out List<Node> list))
                        {
                            _movedWith[dependency] = list = new List<Node>();
                        }

                        list.Add(node);
                    }
                }
            }

            var moved = new List<Node>();

            foreach (string dependency in dependencies)
            {
                if (_movedWith.TryGetValue(dependency, out List<Node> list))
                {
                    moved.AddRange(list);
                }
            }

            return moved;
        }

        // The normal of an arc or a circle run the other way, and its reference direction mirrored.
        private static void Mirrored(Node node, Func<GeoVector3, GeoVector3> direction)
        {
            List<int> at = Triples(node);

            if (at.Count < 3)
            {
                return;
            }

            GeoPoint3 normal = PointAt(node.Fields, at[1]);
            GeoPoint3 reference = PointAt(node.Fields, at[2]);
            GeoVector3 turned = direction(new GeoVector3(reference.X, reference.Y, reference.Z));
            SetPoint(node.Fields, at[1], new GeoPoint3(normal.X, normal.Y, -normal.Z));
            SetPoint(node.Fields, at[2], new GeoPoint3(turned.X, turned.Y, turned.Z));
        }

        // Where the points and directions of a node start among its groups.
        private static List<int> Triples(Node node)
        {
            var at = new List<int>();

            for (int i = 0; i + 2 < node.Fields.Count; i++)
            {
                if (node.Fields[i].Key == 10 || node.Fields[i].Key == 11)
                {
                    at.Add(i);
                    i += 2;
                }
            }

            return at;
        }

        private static void Place(
            List<Node> nodes,
            Func<GeoPoint3, GeoPoint3> point,
            Func<GeoVector3, GeoVector3> direction,
            double factor,
            bool circleAxesStay
        )
        {
            foreach (Node node in nodes)
            {
                if (node.IsRigidSet)
                {
                    PlaceMatrix(node, point, direction, factor);
                    continue;
                }

                List<int> at = Triples(node);

                for (int k = 0; k < at.Count; k++)
                {
                    GeoPoint3 was = PointAt(node.Fields, at[k]);
                    bool axis = k == 1 && node.Class.EndsWith("Ellipse", StringComparison.Ordinal);
                    bool vector = !axis && IsDirection(node, k);

                    if (
                        circleAxesStay
                        && vector
                        && (node.Class == "AcConstrainedArc" || node.Class == "AcConstrainedCircle")
                    )
                    {
                        continue;
                    }

                    if (vector || axis)
                    {
                        GeoVector3 turned = direction(new GeoVector3(was.X, was.Y, was.Z));
                        turned = axis ? turned * factor : turned;
                        SetPoint(node.Fields, at[k], new GeoPoint3(turned.X, turned.Y, turned.Z));
                    }
                    else
                    {
                        SetPoint(node.Fields, at[k], point(was));
                    }
                }

                if (factor != 1.0 && (node.Class == "AcConstrainedArc" || node.Class == "AcConstrainedCircle"))
                {
                    int radius = node.Fields.FindIndex(f => f.Key == 40);

                    if (radius >= 0)
                    {
                        node.Fields[radius] = new KeyValuePair<int, string>(
                            40,
                            Numbers.Exact(Numbers.Parse(node.Fields[radius].Value) * factor)
                        );
                    }
                }
            }
        }
    }
}
