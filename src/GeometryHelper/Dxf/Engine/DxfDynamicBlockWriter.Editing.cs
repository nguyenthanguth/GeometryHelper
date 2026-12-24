using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>A grip of a parameter of a dynamic block's evaluation graph.</summary>
    internal sealed class DxfBlockGripNode
    {
        internal DxfBlockGripNode(DxfItem item, int node, int slot)
        {
            Item = item;
            Node = node;
            Slot = slot;
        }

        /// <summary>The grip's object.</summary>
        internal DxfItem Item { get; }

        /// <summary>The id of the grip's node.</summary>
        internal int Node { get; }

        /// <summary>Which point of the parameter it is at: 0 the base or the one point, 1 the end, 2 base x with end y, 3 end x with base y.</summary>
        internal int Slot { get; }

        private List<DxfTypedValue> Own => DxfDynamicProperties.Section(Item.Groups, "AcDbBlockGrip");

        /// <summary>Where the grip stands.</summary>
        internal GeoPoint3 Location
        {
            get
            {
                double[] at = DxfDynamicProperties.PointOf(Own, 1010) ?? new double[3];
                return new GeoPoint3(at[0], at[1], at[2]);
            }
        }

        /// <summary>Whether insertion cycling goes through the grip (280), AutoCAD's Insertion Cycling Order.</summary>
        internal bool Cycling => DxfDynamicProperties.Text(Own, 280)?.Trim() == "1";

        /// <summary>The grip's place in the insertion cycling order (93); -1 for none given.</summary>
        internal int CyclingOrder =>
            int.TryParse(
                DxfDynamicProperties.Text(Own, 93)?.Trim(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out int order
            )
                ? order
                : -1;
    }

    // The grips of parameters, and elements moved and copied, as AutoCAD's Block Editor does.
    internal static partial class DxfDynamicBlockWriter
    {
        /// <summary>The grips a parameter has, in the order of their slots.</summary>
        internal static List<DxfBlockGripNode> GripsOf(DxfBlockElement parameter)
        {
            var grips = new List<DxfBlockGripNode>();
            List<DxfTypedValue> two = DxfDynamicProperties.Section(parameter.Item.Groups, "AcDbBlock2PtParameter");
            List<string> slots =
                two.Count > 0
                    ? two.FindAll(g => g.TypeCode == 91).ConvertAll(g => g.Value?.Trim())
                    : DxfDynamicProperties
                        .Section(parameter.Item.Groups, "AcDbBlock1PtParameter")
                        .FindAll(g => g.TypeCode == 93)
                        .ConvertAll(g => g.Value?.Trim());
            Dictionary<int, DxfItem> nodes = NodesOf(parameter.Block);

            for (int slot = 0; slot < slots.Count; slot++)
            {
                if (
                    int.TryParse(slots[slot], NumberStyles.Integer, CultureInfo.InvariantCulture, out int id)
                    && id != 0
                    && nodes.TryGetValue(id, out DxfItem item)
                    && item.Type.EndsWith("GRIP", StringComparison.Ordinal)
                )
                {
                    grips.Add(new DxfBlockGripNode(item, id, slot));
                }
            }

            return grips;
        }

        private static Dictionary<int, DxfItem> NodesOf(DxfBlockTableRecord block)
        {
            Graph graph = Graph.Of(block);
            var nodes = new Dictionary<int, DxfItem>();

            foreach (int id in graph.Ids)
            {
                DxfItem item = graph.File.ObjectItem(graph.HandleOf(id));

                if (item != null)
                {
                    nodes[id] = item;
                }
            }

            return nodes;
        }

        /// <summary>The numbers of grips AutoCAD's Block Editor offers a parameter of this kind.</summary>
        internal static int[] GripCounts(DxfBlockElementKind kind)
        {
            switch (kind)
            {
                case DxfBlockElementKind.Linear:
                case DxfBlockElementKind.Polar:
                    return new[] { 0, 1, 2 };
                case DxfBlockElementKind.XY:
                    return new[] { 0, 1, 2, 4 };
                case DxfBlockElementKind.Point:
                case DxfBlockElementKind.Rotation:
                case DxfBlockElementKind.Flip:
                case DxfBlockElementKind.Visibility:
                case DxfBlockElementKind.Lookup:
                case DxfBlockElementKind.BlockTable:
                    return new[] { 0, 1 };
                default:
                    return new int[0];
            }
        }

        /// <summary>The slots of the grips a count gives: one is the end's, but the one point's and a flip's at the first.</summary>
        private static int[] SlotsFor(DxfBlockElement parameter, int count)
        {
            bool first =
                DxfDynamicProperties.Section(parameter.Item.Groups, "AcDbBlock2PtParameter").Count == 0
                || parameter.Kind == DxfBlockElementKind.Flip;

            if (count == 1)
            {
                return new[] { first ? 0 : 1 };
            }

            return Enumerable.Range(0, count).ToArray();
        }

        /// <summary>
        /// Gives a parameter a number of grips, AutoCAD's BGRIPSET: those no longer wanted are taken out with their location
        /// components, the missing ones made where the parameter's points are.
        /// </summary>
        /// <param name="parameter">The parameter.</param>
        /// <param name="count">One of <see cref="GripCounts"/> of its kind.</param>
        /// <exception cref="ArgumentException">Thrown when the parameter's kind has no such number of grips.</exception>
        internal static void SetGripCount(DxfBlockElement parameter, int count)
        {
            Guard.Argument(
                GripCounts(parameter.Kind).Contains(count),
                nameof(count),
                "A " + parameter.Kind + " parameter has not this number of grips."
            );
            int[] wanted = SlotsFor(parameter, count);
            List<DxfBlockGripNode> grips = GripsOf(parameter);
            DxfBlockTableRecord block = parameter.Block;
            Graph graph = Graph.Of(block);
            DxfFile file = graph.File;
            var ids = new Dictionary<int, int>();
            grips.ForEach(g => ids[g.Slot] = g.Node);
            var doomed = new List<int>();

            foreach (DxfBlockGripNode grip in grips.Where(g => !wanted.Contains(g.Slot)))
            {
                List<DxfTypedValue> own = DxfDynamicProperties.Section(grip.Item.Groups, "AcDbBlockGrip");
                doomed.Add(grip.Node);
                doomed.AddRange(
                    own.FindAll(g => g.TypeCode == 91 || g.TypeCode == 92)
                        .Select(g => int.Parse(g.Value.Trim(), CultureInfo.InvariantCulture))
                );
                ids.Remove(grip.Slot);
            }

            List<string> handles = doomed.Select(graph.HandleOf).Where(h => h != null).ToList();
            List<DxfItem> removed = handles.Select(file.ObjectItem).ToList();
            graph.Uncarry(doomed, handles);
            doomed.ForEach(graph.Remove);

            foreach (int slot in wanted.Where(s => !ids.ContainsKey(s)))
            {
                ids[slot] = AddGrip(graph, parameter, slot);
                graph.ShowWith(ids[slot], parameter.Node);
            }

            Connect(graph, parameter, ids);
            graph.Write();

            // A visibility state that lists a grip taken out lets it go, else AutoCAD does not read the DXF.
            DxfBlockVisibility.Unlist(block, handles);

            foreach (DxfItem item in removed)
            {
                if (item != null && !item.IsRemoved)
                {
                    file.RemoveRecord(item);
                }
            }
        }

        /// <summary>Makes the grip of a slot with its location components and their edges, and returns its node's id.</summary>
        private static int AddGrip(Graph graph, DxfBlockElement parameter, int slot)
        {
            GeoPoint3 from = parameter.Base ?? new GeoPoint3(0, 0, 0),
                to = parameter.End ?? from;
            GeoPoint3[] points = { from, to, new GeoPoint3(from.X, to.Y, from.Z), new GeoPoint3(to.X, from.Y, from.Z) };
            int p = parameter.Node,
                id = graph.NextId;
            string name = slot == 0 ? "Base Grip" : "End Grip";
            string end = slot == 0 ? "UpdatedBase" : "UpdatedEnd";

            switch (parameter.Kind)
            {
                case DxfBlockElementKind.Linear:
                {
                    GeoVector3 along = from.GetVectorTo(to);
                    Grip(
                        graph,
                        p,
                        id,
                        name,
                        points[slot],
                        slot == 0 ? new GeoVector3(-along.X, -along.Y, -along.Z) : along,
                        slot == 0 ? "0.0" : Unset,
                        end
                    );
                    break;
                }

                case DxfBlockElementKind.XY:
                {
                    string[] names = { "Base Grip", "End Grip", "BaseX-EndY Grip", "BaseY-EndX Grip" };
                    GripOf(graph, "BLOCKXYGRIP", "AcDbBlockXYGrip", id, names[slot], points[slot], "1", null);

                    if (slot == 2)
                    {
                        Component(graph, p, id + 1, "0.0", "UpdatedBaseX");
                        Component(graph, p, id + 2, Unset, "UpdatedEndY");
                    }
                    else if (slot == 3)
                    {
                        Component(graph, p, id + 1, Unset, "UpdatedEndX");
                        Component(graph, p, id + 2, "0.0", "UpdatedBaseY");
                    }
                    else
                    {
                        Components(graph, p, id, slot == 0 ? "0.0" : Unset, end);
                    }

                    break;
                }

                case DxfBlockElementKind.Polar:
                    GripOf(graph, "BLOCKPOLARGRIP", "AcDbBlockPolarGrip", id, name, points[slot], "1", null);
                    Components(graph, p, id, slot == 0 ? "0.0" : Unset, end);
                    break;
                case DxfBlockElementKind.Rotation:
                    GripOf(graph, "BLOCKROTATIONGRIP", "AcDbBlockRotationGrip", id, "Grip", to, "0", null);
                    Components(graph, p, id, "0.0", "Updated");
                    break;
                case DxfBlockElementKind.Lookup:
                    GripOf(graph, "BLOCKLOOKUPGRIP", "AcDbBlockLookUpGrip", id, "Grip", from, "0", null);
                    Components(graph, p, id, "0.0", "Updated");
                    break;
                case DxfBlockElementKind.Point:
                    GripOf(graph, "BLOCKXYGRIP", "AcDbBlockXYGrip", id, "Grip", from, "1", null);
                    Components(graph, p, id, "0.0", "Updated");
                    break;
                case DxfBlockElementKind.BlockTable:
                    TableGrip(graph, p, id, from);
                    graph.File.AddClass("BLOCKPROPERTIESTABLEGRIP", "AcDbBlockPropertiesTableGrip", 1153);
                    graph.File.AddClass("BLOCKGRIPLOCATIONCOMPONENT", "AcDbBlockGripExpr", 1153);
                    break;
                default:
                    throw new NotSupportedException(
                        "A grip of a " + parameter.Kind + " parameter is not made again once taken out."
                    );
            }

            graph.Link(p, id + 1, 1);
            graph.Link(p, id + 2, 1);
            graph.Link(
                id,
                p,
                DxfDynamicProperties.Section(parameter.Item.Groups, "AcDbBlock2PtParameter").Count > 0 ? 2 : 1
            );
            return id;
        }

        /// <summary>Writes into a parameter the grips of its slots, and the connections of its points to them.</summary>
        private static void Connect(Graph graph, DxfBlockElement parameter, Dictionary<int, int> ids) =>
            Connect(graph, parameter.Item, ids);

        private static void Connect(Graph graph, DxfItem item, Dictionary<int, int> ids)
        {
            List<DxfTypedValue> groups = graph.File.TailOf(item, 0);
            int two = groups.FindIndex(g => g.TypeCode == 100 && g.Value?.Trim() == "AcDbBlock2PtParameter");
            Func<int, string> at = slot => Int(ids.TryGetValue(slot, out int id) ? id : 0);

            if (two < 0)
            {
                int one = groups.FindIndex(g => g.TypeCode == 100 && g.Value?.Trim() == "AcDbBlock1PtParameter");
                int grip = groups.FindIndex(one, g => g.TypeCode == 93);
                graph.File.SetValueAt(item, grip, at(0));
                return;
            }

            int first = groups.FindIndex(two, g => g.TypeCode == 91);
            int last = groups.FindIndex(two, g => g.TypeCode == 177);
            var written = new List<KeyValuePair<int, string>>();

            for (int slot = 0; slot < 4; slot++)
            {
                written.Add(Pair2(91, at(slot)));
            }

            // Which slots give the base's x, the base's y, the end's x and the end's y.
            int[][] gives = { new[] { 0, 2 }, new[] { 0, 3 }, new[] { 1, 3 }, new[] { 1, 2 } };

            for (int c = 0; c < 4; c++)
            {
                List<int> givers = gives[c].Where(ids.ContainsKey).ToList();
                written.Add(Pair2(171 + c, Int(givers.Count)));

                foreach (int slot in givers)
                {
                    written.Add(Pair2(92 + c, at(slot)));
                    written.Add(Pair2(301 + c, c % 2 == 0 ? "DisplacementX" : "DisplacementY"));
                }
            }

            written.AddRange(groups.Skip(last).Select(g => Pair2(g.TypeCode, g.Value)));
            graph.File.ReplaceTail(item, first, written);
        }

        /// <summary>Puts every grip of a parameter back where the parameter's points are, AutoCAD's Reposition of BGRIPSET.</summary>
        internal static void ResetGrips(DxfBlockElement parameter)
        {
            GeoPoint3 from = parameter.Base ?? new GeoPoint3(0, 0, 0),
                to = parameter.End ?? from;

            foreach (DxfBlockGripNode grip in GripsOf(parameter))
            {
                GeoPoint3 at =
                    grip.Slot == 1 ? to
                    : grip.Slot == 2 ? new GeoPoint3(from.X, to.Y, from.Z)
                    : grip.Slot == 3 ? new GeoPoint3(to.X, from.Y, from.Z)
                    : parameter.Kind == DxfBlockElementKind.Flip ? to
                    : from;
                Place(grip.Item, "AcDbBlockGrip", 1010, at);
            }
        }

        /// <summary>Sets whether insertion cycling goes through a grip (280) and its place in the order (93, -1 for none).</summary>
        internal static void SetCycling(DxfBlockGripNode grip, bool cycling, int order)
        {
            SetGroup(grip.Item, "AcDbBlockGrip", 280, cycling ? "1" : "0");
            SetGroup(grip.Item, "AcDbBlockGrip", 93, Int(order));
        }

        /// <summary>Moves a grip alone, as AutoCAD's MOVE of a grip in the Block Editor.</summary>
        internal static void MoveGrip(DxfBlockGripNode grip, GeoVector3 by) =>
            Place(grip.Item, "AcDbBlockGrip", 1010, grip.Location + by);

        /// <summary>
        /// Moves a parameter with its points, its label and its grips, as AutoCAD's MOVE; or an action's bar. The actions of a
        /// parameter and their frames stay where they are.
        /// </summary>
        internal static void Move(DxfBlockElement element, GeoVector3 by)
        {
            if (!element.IsParameter)
            {
                if (element.At.HasValue)
                {
                    DxfBlockAuthoring.SetLocation(element, element.At.Value + by);
                }

                return;
            }

            foreach (DxfBlockGripNode grip in GripsOf(element))
            {
                MoveGrip(grip, by);
            }

            Shift(element.Item, "AcDbBlock2PtParameter", by, 1010, 1011);
            Shift(element.Item, "AcDbBlock1PtParameter", by, 1010);
            Shift(element.Item, "AcDbBlockFlipParameter", by, 1012);
            Shift(element.Item, "AcDbBlockRotationParameter", by, 1011);

            if (
                DxfDBObject.OfObject(element.Item).GetXDataForApplication("ACAUTHENVIRON") != null
                && element.At.HasValue
            )
            {
                Environ(element.Item, element.At.Value + by);
            }
        }

        private static void Shift(DxfItem item, string marker, GeoVector3 by, params int[] codes)
        {
            foreach (int code in codes)
            {
                double[] at = DxfDynamicProperties.PointOf(DxfDynamicProperties.Section(item.Groups, marker), code);

                if (at != null)
                {
                    Place(item, marker, code, new GeoPoint3(at[0] + by.X, at[1] + by.Y, at[2] + by.Z));
                }
            }
        }

        private static void Place(DxfItem item, string marker, int code, GeoPoint3 at)
        {
            SetGroup(item, marker, code, Real(at.X));
            SetGroup(item, marker, code + 10, Real(at.Y));
            SetGroup(item, marker, code + 20, Real(at.Z));
        }

        private static void SetGroup(DxfItem item, string marker, int code, string value)
        {
            List<DxfTypedValue> groups = item.File.TailOf(item, 0);
            int start = groups.FindIndex(g => g.TypeCode == 100 && g.Value?.Trim() == marker);
            int at = start < 0 ? -1 : groups.FindIndex(start + 1, g => g.TypeCode == code || g.TypeCode == 100);

            if (at >= 0 && groups[at].TypeCode == code)
            {
                item.File.SetValueAt(item, at, value);
            }
        }

        /// <summary>
        /// Copies a parameter with its grips, moved by a vector, as AutoCAD's COPY of a parameter alone: its name and its labels
        /// the next free ones. Its actions are not copied.
        /// </summary>
        /// <returns>The id of the new parameter's node.</returns>
        /// <exception cref="ArgumentException">Thrown when the element is a kind a block has one of, or no parameter.</exception>
        internal static int CopyParameter(DxfBlockElement parameter, GeoVector3 by)
        {
            Guard.Argument(
                parameter.IsParameter
                    && parameter.Kind != DxfBlockElementKind.Visibility
                    && parameter.Kind != DxfBlockElementKind.Alignment
                    && parameter.Kind != DxfBlockElementKind.BasePoint
                    && parameter.Kind != DxfBlockElementKind.BlockTable
                    && parameter.Kind != DxfBlockElementKind.OtherParameter,
                nameof(parameter),
                "A " + parameter.Kind + " is not copied."
            );
            DxfBlockTableRecord block = parameter.Block;
            Graph graph = Graph.Of(block);
            DxfFile file = graph.File;
            var sources = new List<int> { parameter.Node };

            foreach (DxfBlockGripNode grip in GripsOf(parameter))
            {
                sources.Add(grip.Node);
                sources.AddRange(
                    DxfDynamicProperties
                        .Section(grip.Item.Groups, "AcDbBlockGrip")
                        .FindAll(g => g.TypeCode == 91 || g.TypeCode == 92)
                        .Select(g => int.Parse(g.Value.Trim(), CultureInfo.InvariantCulture))
                );
            }

            var ids = new Dictionary<string, string>(StringComparer.Ordinal);
            int next = graph.NextId;
            sources.ForEach(s => ids[Int(s)] = Int(next++));
            var names = new List<string>();

            foreach (int source in sources)
            {
                DxfItem item = file.ObjectItem(graph.HandleOf(source));
                List<DxfTypedValue> groups = file.TailOf(item, 0);
                string name = null;

                if (source == parameter.Node)
                {
                    name = graph.FreeName(Stem(parameter.Name));
                }

                string marker = null;
                DxfItem copy = file.AddObject(item.Type, null, b =>
                {
                    foreach (DxfTypedValue group in groups)
                    {
                        if (group.TypeCode == 1001)
                        {
                            break;
                        }

                        string value = group.Value;

                        // The copy is given a handle of its own.
                        if (group.TypeCode == 5)
                        {
                            continue;
                        }

                        if (group.TypeCode == 100)
                        {
                            marker = value?.Trim();
                        }
                        else if (Refers(marker, group.TypeCode) && ids.TryGetValue(value.Trim(), out string mapped))
                        {
                            value = mapped;
                        }
                        else if (name != null && marker == "AcDbBlockElement" && group.TypeCode == 300)
                        {
                            value = name;
                        }

                        b.Group(group.TypeCode, value);
                    }
                });

                IReadOnlyList<DxfTypedValue> environ = DxfDBObject
                    .OfObject(item)
                    .GetXDataForApplication("ACAUTHENVIRON");

                if (environ != null && parameter.At.HasValue)
                {
                    Environ(copy, parameter.At.Value);
                }

                graph.Add(int.Parse(ids[Int(source)], CultureInfo.InvariantCulture), copy.Handle);
            }

            graph.CopyEdges(sources.ToDictionary(s => s, s => int.Parse(ids[Int(s)], CultureInfo.InvariantCulture)));
            graph.Write();
            int made = int.Parse(ids[Int(parameter.Node)], CultureInfo.InvariantCulture);
            DxfBlockElement element = DxfBlockAuthoring.Elements(block).Find(e => e.Node == made);

            for (int which = 0; which < element.Labels.Count; which++)
            {
                string label = element.Labels[which];
                // Distance1 copied is Distance2, not Distance11.
                string stem = label.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');

                for (int i = 1; !DxfBlockAuthoring.IsFreeLabel(block, element, which, label); i++)
                {
                    label = stem + i.ToString(CultureInfo.InvariantCulture);
                }

                if (label != element.Labels[which])
                {
                    DxfBlockAuthoring.SetLabel(element, which, label);
                    element = DxfBlockAuthoring.Elements(block).Find(e => e.Node == made);
                }
            }

            // The action of a lookup parameter is the original's: the copy has none, as a new one.
            if (element.Kind == DxfBlockElementKind.Lookup)
            {
                DxfBlockAuthoring.SetLookupAction(element, -1);
            }

            Move(element, by);
            return made;
        }

        // Distance1 copied is Distance2 and Stretch1 is Stretch2, not Distance11 and Stretch11.
        private static string Stem(string name) => name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');

        /// <summary>
        /// Copies an action under the next free name, as AutoCAD's COPY: it follows the copy of its parameter where
        /// <paramref name="nodes"/> names one, else the same parameter, and works on the copies of its objects that
        /// <paramref name="entities"/> names, else the same objects. Its bar is moved by the vector; its stretch frame too where
        /// its parameter was copied with it. What a move or a flip holds beside objects (parameters with their grips, and
        /// actions) is held by the copy as their copies, and dropped where they were not copied: so a flip is copied after the
        /// actions it holds.
        /// </summary>
        /// <param name="action">The action.</param>
        /// <param name="by">How far the copy's bar stands from the action's.</param>
        /// <param name="nodes">The node ids of the parameters and actions copied, each to its copy's.</param>
        /// <param name="entities">The handles of the objects copied, each to its copy's.</param>
        /// <returns>The id of the new action's node.</returns>
        /// <exception cref="ArgumentException">Thrown when the element is a parameter, a lookup action or a kind unknown.</exception>
        internal static int CopyAction(
            DxfBlockElement action,
            GeoVector3 by,
            IReadOnlyDictionary<int, int> nodes,
            IReadOnlyDictionary<string, string> entities
        )
        {
            Guard.Argument(
                !action.IsParameter
                    && action.Kind != DxfBlockElementKind.LookupAction
                    && action.Kind != DxfBlockElementKind.OtherAction,
                nameof(action),
                "A " + action.Kind + " is not copied."
            );
            DxfBlockTableRecord block = action.Block;
            Graph graph = Graph.Of(block);
            DxfFile file = graph.File;
            DxfItem item = file.ObjectItem(graph.HandleOf(action.Node));
            List<DxfTypedValue> groups = HeldByCopy(graph, block, file.TailOf(item, 0), nodes);
            int id = graph.NextId;
            string name = graph.FreeName(Stem(action.Name));
            bool follows = nodes.ContainsKey(action.ParameterNode);
            string marker = null;
            DxfItem copy = file.AddObject(item.Type, null, b =>
            {
                for (int i = 0; i < groups.Count && groups[i].TypeCode != 1001; i++)
                {
                    int code = groups[i].TypeCode;
                    string value = groups[i].Value;

                    // The copy is given a handle of its own.
                    if (code == 5)
                    {
                        continue;
                    }

                    // AcDbBlockActionWithBasePt, a scale's and a rotate's base, is an action's subclass too.
                    bool acting = marker != null && marker.Contains("Action");

                    if (code == 100)
                    {
                        marker = value?.Trim();
                    }
                    else if (marker == "AcDbEvalExpr" && code == 90)
                    {
                        value = Int(id);
                    }
                    else if (marker == "AcDbBlockElement" && code == 300)
                    {
                        value = name;
                    }
                    else if (
                        // A connection is the node of its parameter and the name of what is read of it.
                        acting
                        && NamesANode(groups, i)
                        && int.TryParse(value?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int node)
                        && nodes.TryGetValue(node, out int copied)
                    )
                    {
                        value = Int(copied);
                    }
                    else if (acting && code >= 330 && code <= 333 && entities.TryGetValue(value.Trim(), out string of))
                    {
                        value = of;
                    }

                    b.Group(code, value);
                }
            });

            if (action.At.HasValue)
            {
                Shift(copy, "AcDbBlockAction", by, 1010);

                if (DxfDBObject.OfObject(item).GetXDataForApplication("ACAUTHENVIRON") != null)
                {
                    Environ(copy, action.At.Value + by);
                }
            }

            if (follows)
            {
                ShiftAll(copy, "AcDbBlockStretchAction", by, 1011);
                ShiftAll(copy, "AcDbBlockPolarStretchAction", by, 1011);
            }

            graph.Add(id, copy.Handle);
            graph.CopyEdgesOf(action.Node, id, nodes);
            graph.Write();
            return id;
        }

        // The head of a copied action (AcDbBlockAction): the node ids it holds (91, counted by 70) and the elements among
        // what it works on (330, counted by 71) are those of the copies, and what was not copied is dropped.
        private static List<DxfTypedValue> HeldByCopy(
            Graph graph,
            DxfBlockTableRecord block,
            List<DxfTypedValue> groups,
            IReadOnlyDictionary<int, int> nodes
        )
        {
            int from = groups.FindIndex(g => g.TypeCode == 100 && g.Value?.Trim() == "AcDbBlockAction");
            int to = from < 0 ? -1 : groups.FindIndex(from + 1, g => g.TypeCode == 1010);

            if (to < 0)
            {
                return groups;
            }

            var copies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            List<DxfBlockElement> elements = DxfBlockAuthoring.Elements(block);

            foreach (KeyValuePair<int, int> pair in nodes)
            {
                DxfBlockElement of = elements.Find(e => e.Node == pair.Key);
                DxfBlockElement made = elements.Find(e => e.Node == pair.Value);
                copies[graph.HandleOf(pair.Key)] = graph.HandleOf(pair.Value);

                if (of.IsParameter)
                {
                    List<DxfBlockGripNode> grips = GripsOf(made);

                    foreach (DxfBlockGripNode grip in GripsOf(of))
                    {
                        copies[grip.Item.Handle] = grips.Find(g => g.Slot == grip.Slot).Item.Handle;
                    }
                }
            }

            var graphed = new HashSet<string>(graph.Ids.Select(graph.HandleOf), StringComparer.OrdinalIgnoreCase);
            List<DxfTypedValue> head = groups.GetRange(from, to - from);
            var ids = new List<string>();
            var acted = new List<string>();

            foreach (DxfTypedValue group in head)
            {
                string value = group.Value?.Trim();

                if (group.TypeCode == 91)
                {
                    if (nodes.TryGetValue(int.Parse(value, CultureInfo.InvariantCulture), out int made))
                    {
                        ids.Add(Int(made));
                    }
                }
                else if (group.TypeCode == 330)
                {
                    if (copies.TryGetValue(value, out string copy))
                    {
                        acted.Add(copy);
                    }
                    else if (!graphed.Contains(value))
                    {
                        acted.Add(value);
                    }
                }
            }

            var written = groups.GetRange(0, from + 1);
            written.AddRange(
                head.Skip(1).Where(g => g.TypeCode != 70 && g.TypeCode != 71 && g.TypeCode != 91 && g.TypeCode != 330)
            );
            written.Add(new DxfTypedValue(70, Int(ids.Count)));
            written.AddRange(ids.Select(i => new DxfTypedValue(91, i)));
            written.Add(new DxfTypedValue(71, Int(acted.Count)));
            written.AddRange(acted.Select(h => new DxfTypedValue(330, h)));
            written.AddRange(groups.Skip(to));
            return written;
        }

        // The nodes of an action's connections stand in a run, their names after the last: 92 93 94 95 301 302 303 304.
        private static bool NamesANode(List<DxfTypedValue> groups, int index)
        {
            int after = index;

            while (after < groups.Count && groups[after].TypeCode >= 92 && groups[after].TypeCode <= 97)
            {
                after++;
            }

            return after > index
                && after < groups.Count
                && groups[after].TypeCode >= 301
                && groups[after].TypeCode <= 309;
        }

        /// <summary>Moves a stretch's frame with it, for a stretch moved together with its parameter; nothing for another action.</summary>
        internal static void MoveFrame(DxfBlockElement action, GeoVector3 by)
        {
            ShiftAll(action.Item, "AcDbBlockStretchAction", by, 1011);
            ShiftAll(action.Item, "AcDbBlockPolarStretchAction", by, 1011);
        }

        // Every point of a code in a subclass, as the corners of a stretch frame.
        private static void ShiftAll(DxfItem item, string marker, GeoVector3 by, int code)
        {
            List<DxfTypedValue> groups = item.File.TailOf(item, 0);
            int start = groups.FindIndex(g => g.TypeCode == 100 && g.Value?.Trim() == marker);

            for (int i = start + 1; start >= 0 && i < groups.Count && groups[i].TypeCode != 100; i++)
            {
                double offset =
                    groups[i].TypeCode == code ? by.X
                    : groups[i].TypeCode == code + 10 ? by.Y
                    : 0.0;

                if (offset != 0.0)
                {
                    item.File.SetValueAt(item, i, Real(Numbers.Parse(groups[i].Value.Trim()) + offset));
                }
            }
        }

        /// <summary>Whether a group of a code in a subclass names a node of the graph.</summary>
        private static bool Refers(string marker, int code)
        {
            switch (marker)
            {
                case "AcDbEvalExpr":
                    return code == 90;
                case "AcDbBlockGrip":
                    return code == 91 || code == 92;
                case "AcDbBlockGripExpr":
                    return code == 91;
                case "AcDbBlock1PtParameter":
                    return code == 93;
                case "AcDbBlock2PtParameter":
                    return code >= 91 && code <= 95;
                case "AcDbBlockFlipParameter":
                    return code == 96;
                default:
                    return false;
            }
        }
    }
}
