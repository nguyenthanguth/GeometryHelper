using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    // Lists, changes and takes out what a dynamic block's parameters manager holds: its constraint parameters, its geometric
    // constraints and its user parameters. A change of a value moves the block's own geometry as its constraints say, as the
    // Block Editor does.
    internal static partial class DxfDynamicBlockWriter
    {
        /// <summary>What kind of constraint parameter a node is; null where it is none the library lists.</summary>
        private static DxfConstraintParameterType? ConstraintType(DxfItem item)
        {
            switch (item?.Type)
            {
                case "BLOCKHORIZONTALCONSTRAINTPARAMETER":
                    return DxfConstraintParameterType.Horizontal;
                case "BLOCKVERTICALCONSTRAINTPARAMETER":
                    return DxfConstraintParameterType.Vertical;
                case "BLOCKALIGNEDCONSTRAINTPARAMETER":
                    return DxfConstraintParameterType.Aligned;
                case "BLOCKRADIALCONSTRAINTPARAMETER":
                    return DxfConstraintParameterType.Radial;
                case "BLOCKANGULARCONSTRAINTPARAMETER":
                    return DxfConstraintParameterType.Angular;
                case "BLOCKDIAMETRICCONSTRAINTPARAMETER":
                    return DxfConstraintParameterType.Diametric;
                default:
                    return null;
            }
        }

        internal static List<DxfBlockConstraintParameter> ConstraintParameters(DxfBlockTableRecord block)
        {
            var found = new List<DxfBlockConstraintParameter>();
            DxfConstraintSheet sheet = null;

            foreach (KeyValuePair<int, DxfItem> node in Graph.Items(block))
            {
                if (ConstraintType(node.Value) != null)
                {
                    sheet = sheet ?? DxfConstraintSheet.Of(block);
                    found.Add(Describe(block, sheet, node.Key, node.Value));
                }
            }

            return found;
        }

        private static DxfBlockConstraintParameter Describe(
            DxfBlockTableRecord block,
            DxfConstraintSheet sheet,
            int id,
            DxfItem item
        )
        {
            DxfConstraintParameterType type = ConstraintType(item).Value;
            List<DxfTypedValue> two = DxfDynamicProperties.Section(item.Groups, "AcDbBlock2PtParameter");
            List<DxfTypedValue> own = DxfDynamicProperties.Section(
                item.Groups,
                DxfDynamicProperties.ConstraintSubclass(item.Type)
            );
            double[] p = DxfDynamicProperties.PointOf(two, 1010) ?? new double[3];
            double[] q = DxfDynamicProperties.PointOf(two, 1011) ?? new double[3];
            DxfDynamicProperties.Number(DxfDynamicProperties.Text(own, 140), out double label);
            DxfItem driven = sheet.VariableOf(item);
            DxfConstraintSheet.Variable variable = driven == null ? null : sheet.Read(driven);
            var start = new GeoPoint3(p[0], p[1], p[2]);
            var end = new GeoPoint3(q[0], q[1], q[2]);
            bool angular = type == DxfConstraintParameterType.Angular;
            GeoPoint3? vertex = null;
            bool clockwise = false;
            double offset = label * Side(type, end.X - start.X, end.Y - start.Y);

            // An angle keeps its arc by a point of it (1012) about its vertex (1011), and not by the number (140).
            if (angular)
            {
                double[] o = DxfDynamicProperties.PointOf(own, 1011) ?? new double[3];
                double[] arc = DxfDynamicProperties.PointOf(own, 1012) ?? o;
                vertex = new GeoPoint3(o[0], o[1], o[2]);
                clockwise = DxfDynamicProperties.Clockwise(own, o, p, q);
                offset = vertex.Value.DistanceTo(new GeoPoint3(arc[0], arc[1], arc[2]));
            }

            return new DxfBlockConstraintParameter(
                block,
                type,
                id,
                item.Handle,
                variable?.Name ?? DxfReader.NameOf(DxfDynamicProperties.Text(own, 305) ?? string.Empty),
                DxfReader.Decode(DxfDynamicProperties.Text(own, 306) ?? string.Empty),
                start,
                end,
                offset,
                DxfBlockAuthoring.ValueSetOf(own, 96, 141, 175, false),
                two.FindAll(g => g.TypeCode == 91).Take(2).Count(g => g.Value?.Trim() != "0"),
                variable?.Shown ?? string.Empty,
                sheet.References(item).AsReadOnly(),
                vertex,
                clockwise
            );
        }

        // The sign between the offset asked, to the left of the way from the base to the end, and the offset written (140),
        // which of a horizontal parameter goes up and of a vertical one to the right: its own inverse.
        private static int Side(DxfConstraintParameterType type, double dx, double dy) =>
            type == DxfConstraintParameterType.Horizontal ? Math.Sign(dx)
            : type == DxfConstraintParameterType.Vertical ? -Math.Sign(dy)
            : 1;

        internal static List<DxfBlockUserParameter> UserParameters(DxfBlockTableRecord block)
        {
            var found = new List<DxfBlockUserParameter>();
            DxfConstraintSheet sheet = DxfConstraintSheet.Of(block);

            foreach (DxfConstraintSheet.Variable variable in sheet.ReadVariables())
            {
                if (!sheet.Drives(variable.Item))
                {
                    found.Add(Describe(block, variable));
                }
            }

            return found;
        }

        private static DxfBlockUserParameter Describe(DxfBlockTableRecord block, DxfConstraintSheet.Variable variable)
        {
            // The node that shows the variable, the first of the graph's: its type (170), a real where it says none.
            int node = 0;
            string handle = null;
            DxfUserParameterType type = DxfUserParameterType.Real;

            foreach (KeyValuePair<int, DxfItem> held in Graph.Items(block))
            {
                if (held.Value.Type != "BLOCKUSERPARAMETER")
                {
                    continue;
                }

                List<DxfTypedValue> own = DxfDynamicProperties.Section(held.Value.Groups, "AcDbBlockUserParameter");

                if (DxfDatabase.SameHandle(DxfDynamicProperties.Text(own, 330), variable.Item.Handle))
                {
                    node = held.Key;
                    handle = held.Value.Handle;

                    if (
                        int.TryParse(DxfDynamicProperties.Text(own, 170)?.Trim(), out int code)
                        && code >= 0
                        && code < (int)DxfUserParameterType.Text
                    )
                    {
                        type = (DxfUserParameterType)code;
                    }

                    break;
                }
            }

            return new DxfBlockUserParameter(
                block,
                variable.Item.Handle,
                variable.Name,
                variable.Description,
                variable.Text != null ? DxfUserParameterType.Text : type,
                variable.Expression,
                (object)variable.Text ?? variable.Number,
                node,
                handle
            );
        }

        /// <summary>Whether the block's evaluation graph holds the node of an id and a handle.</summary>
        internal static bool Holds(DxfBlockTableRecord block, int node, string handle) =>
            Graph.Items(block).Exists(n => n.Key == node && DxfDatabase.SameHandle(n.Value.Handle, handle));

        internal static List<DxfBlockGeometricConstraint> GeometricConstraints(DxfBlockTableRecord block)
        {
            DxfConstraintSheet sheet = DxfConstraintSheet.Of(block);
            return sheet
                .Constraints()
                .ConvertAll(c => new DxfBlockGeometricConstraint(
                    block,
                    c.Key,
                    c.Value.Key,
                    c.Value.Value.AsReadOnly()
                ));
        }

        internal static void RemoveGeometric(DxfBlockTableRecord block, DxfBlockGeometricConstraint constraint)
        {
            DxfConstraintSheet sheet = DxfConstraintSheet.Of(block);

            if (!sheet.RemoveConstraint(constraint.Node))
            {
                throw new ArgumentException(
                    "The block " + block.Name + " holds this constraint no more.",
                    nameof(constraint)
                );
            }
        }

        /// <summary>The graph's node of a constraint parameter listed before.</summary>
        private static DxfItem Held(DxfBlockTableRecord block, DxfBlockConstraintParameter parameter)
        {
            DxfItem item = Graph.Items(block).Find(n => n.Key == parameter.Node).Value;
            Guard.Argument(
                item != null && DxfDatabase.SameHandle(item.Handle, parameter.Handle),
                nameof(parameter),
                "The block " + block.Name + " holds this parameter no more."
            );
            return item;
        }

        internal static void RemoveConstraint(DxfBlockTableRecord block, DxfBlockConstraintParameter parameter)
        {
            Held(block, parameter);
            Erase(block, parameter.Node);
        }

        internal static DxfBlockConstraintParameter SetConstraint(
            DxfBlockTableRecord block,
            DxfBlockConstraintParameter parameter,
            string name,
            string description,
            string expression,
            DxfBlockParameterValueSet valueSet,
            int grips
        )
        {
            DxfItem item = Held(block, parameter);

            bool angular = parameter.Type == DxfConstraintParameterType.Angular;
            DxfConstraintSheet sheet = DxfConstraintSheet.Of(block);
            List<DxfConstraintSheet.Variable> variables = sheet.ReadVariables();
            DxfItem driven = sheet.VariableOf(item);
            DxfConstraintSheet.Variable target = variables.Find(v =>
                driven != null && DxfDatabase.SameHandle(v.Item.Handle, driven.Handle)
            );

            if (target == null)
            {
                throw new NotSupportedException(
                    "The parameter " + parameter.Name + " of the block " + block.Name + " drives no constraint."
                );
            }

            string was = target.Name;
            Rename(block, variables, target, name, parameter.Node);
            target.Description = description;

            if (expression.Trim() != target.Shown)
            {
                Express(target, expression, false);
            }

            Commit(block, sheet, variables, target, was, parameter.Node, valueSet);

            // The parameter's own record: its name, description and value set, and its grips.
            DxfFile file = block.File;
            List<DxfTypedValue> groups = file.TailOf(item, 0);
            int element = groups.FindIndex(g => g.TypeCode == 100 && g.Value?.Trim() == "AcDbBlockElement");
            string subclass = DxfDynamicProperties.ConstraintSubclass(item.Type);
            int labelled = groups.FindIndex(g => g.TypeCode == 100 && g.Value?.Trim() == subclass);
            file.SetValueAt(item, groups.FindIndex(element, g => g.TypeCode == 300), target.Name);
            file.SetValueAt(item, groups.FindIndex(labelled, g => g.TypeCode == 305), target.Name);
            file.SetValueAt(item, groups.FindIndex(labelled, g => g.TypeCode == 306), description);

            // An angle of no set stays as it was made; one whose set is taken off is written as AutoCAD 2021 writes an angle
            // of none, from nought to a whole turn.
            if (!angular || valueSet != null)
            {
                SetValues(file, item, labelled, valueSet);
            }
            else if (parameter.ValueSet != null)
            {
                SetValues(file, item, labelled, null, "3", 2.0 * Math.PI);
            }

            if (grips != parameter.Grips)
            {
                Regrip(block, parameter.Node, item, grips);
            }

            return Describe(block, DxfConstraintSheet.Of(block), parameter.Node, item);
        }

        private static void SetValues(
            DxfFile file,
            DxfItem item,
            int labelled,
            DxfBlockParameterValueSet set,
            string none = "1",
            double most = 0.0
        )
        {
            List<DxfTypedValue> groups = file.TailOf(item, 0);
            int from = groups.FindIndex(labelled, g => g.TypeCode == 96);
            int to = groups.FindIndex(from, g => g.TypeCode == 100);
            to = to < 0 ? groups.Count : to;
            var written = new List<KeyValuePair<int, string>>();
            written.Add(
                Pair2(
                    96,
                    set == null ? none
                        : set.IsList ? "8"
                        : "7"
                )
            );
            written.Add(Pair2(141, Real(set?.Minimum ?? 0.0)));
            written.Add(Pair2(142, Real(set?.Maximum ?? most)));
            written.Add(Pair2(143, Real(set?.Increment ?? 0.0)));
            written.Add(Pair2(175, Int(set?.Values.Count ?? 0)));

            foreach (double value in set?.Values ?? (IReadOnlyList<double>)new double[0])
            {
                written.Add(Pair2(144, Real(value)));
            }

            written.AddRange(groups.Skip(to).Select(g => Pair2(g.TypeCode, g.Value)));
            file.ReplaceTail(item, from, written);
        }

        /// <summary>Takes a constraint parameter's grips out and gives it the number asked, at its points.</summary>
        private static void Regrip(DxfBlockTableRecord block, int node, DxfItem item, int count)
        {
            Graph graph = Graph.Of(block);
            DxfFile file = graph.File;
            List<DxfTypedValue> two = DxfDynamicProperties.Section(item.Groups, "AcDbBlock2PtParameter");
            var doomed = new List<int>();

            foreach (DxfTypedValue slot in two.FindAll(g => g.TypeCode == 91).Take(2))
            {
                int id = Number(slot.Value);

                if (id != 0)
                {
                    DxfItem grip = file.ObjectItem(graph.HandleOf(id));
                    doomed.Add(id);
                    doomed.AddRange(
                        DxfDynamicProperties
                            .Section(grip.Groups, "AcDbBlockGrip")
                            .FindAll(g => g.TypeCode == 91 || g.TypeCode == 92)
                            .Select(g => Number(g.Value))
                    );
                }
            }

            List<string> handles = doomed.Select(graph.HandleOf).Where(h => h != null).ToList();
            List<DxfItem> removed = handles.Select(file.ObjectItem).ToList();
            graph.Uncarry(doomed, handles);
            doomed.ForEach(graph.Remove);
            double[] p = DxfDynamicProperties.PointOf(two, 1010);
            double[] q = DxfDynamicProperties.PointOf(two, 1011);
            var start = new GeoPoint3(p[0], p[1], p[2]);
            var end = new GeoPoint3(q[0], q[1], q[2]);
            var ids = new Dictionary<int, int>();
            DxfConstraintParameterType type = ConstraintType(item).Value;
            double[] o = DxfDynamicProperties.PointOf(
                DxfDynamicProperties.Section(item.Groups, DxfDynamicProperties.ConstraintSubclass(item.Type)),
                1011
            );
            GeoVector3 way = Way(type, start, end, o);

            // The end's grip is the first made, as for a new parameter.
            foreach (int slot in new[] { 1, 0 }.Take(count))
            {
                int id = graph.NextId;
                ConstraintGrip(
                    graph,
                    node,
                    id,
                    slot == 1 ? "End Grip" : "Base Grip",
                    slot == 1 ? end : start,
                    slot == 1 ? way : way.Negate(),
                    slot == 1 ? "UpdatedEnd" : "UpdatedBase"
                );
                graph.Link(node, id + 1, 1);
                graph.Link(node, id + 2, 1);
                graph.Link(id, node, 2);
                graph.ShowWith(id, node);
                ids[slot] = id;
            }

            Connect(graph, item, ids);
            graph.Write();
            DxfBlockVisibility.Unlist(block, handles);
            graph.File.AddClass("BLOCKLINEARGRIP", "AcDbBlockLinearGrip", 1153);
            graph.File.AddClass("BLOCKGRIPLOCATIONCOMPONENT", "AcDbBlockGripExpr", 1153);
            removed.FindAll(i => i != null && !i.IsRemoved).ForEach(file.RemoveRecord);
        }

        /// <summary>The direction of the end grip of a constraint parameter.</summary>
        private static GeoVector3 Way(
            DxfConstraintParameterType type,
            GeoPoint3 start,
            GeoPoint3 end,
            double[] vertex
        ) =>
            // An angle's grip points along its arc at the end, as AutoCAD 2021 wrote it.
            type == DxfConstraintParameterType.Angular
            && vertex != null
                ? new GeoVector3(vertex[1] - end.Y, end.X - vertex[0], 0)
            : type == DxfConstraintParameterType.Horizontal ? new GeoVector3(Math.Sign(end.X - start.X), 0, 0)
            : type == DxfConstraintParameterType.Vertical ? new GeoVector3(0, Math.Sign(end.Y - start.Y), 0)
            : start.GetVectorTo(end);

        private static void Rename(
            DxfBlockTableRecord block,
            List<DxfConstraintSheet.Variable> variables,
            DxfConstraintSheet.Variable target,
            string name,
            int node
        )
        {
            if (name == target.Name)
            {
                return;
            }

            HashSet<string> taken = Graph.ElementNames(block);

            if (node >= 0)
            {
                taken.Remove(target.Name);
            }

            variables.FindAll(v => v != target).ForEach(v => taken.Add(v.Name));

            if (taken.Contains(name))
            {
                throw new ArgumentException(
                    "The block " + block.Name + " has a parameter, an action or a variable named " + name + " already.",
                    nameof(name)
                );
            }

            foreach (DxfConstraintSheet.Variable other in variables)
            {
                if (other != target && other.Expression.Length > 0)
                {
                    other.Expression = DxfConstraintSheet.Named(target.Name).Replace(other.Expression, name);
                }
            }

            target.Name = name;
        }

        /// <summary>
        /// Gives a variable an expression: a number stands as the value, written into the expression of a constraint's variable
        /// and none into a user parameter's, as AutoCAD writes them; anything else is kept to be worked out.
        /// </summary>
        private static void Express(DxfConstraintSheet.Variable variable, string expression, bool user)
        {
            expression = expression.Trim();

            if (GeometryHelper.Export.Numbers.TryRead(expression, out double number))
            {
                string written = DxfBlockConstraints.Written(number);
                variable.Expression = user ? string.Empty : written;
                variable.Number = number;
                variable.Whole = written.IndexOfAny(new[] { '.', 'e', 'E' }) < 0 && Math.Abs(number) <= int.MaxValue;
                return;
            }

            Guard.Argument(expression.Length > 0, nameof(expression), "A parameter has a value or an expression.");
            variable.Expression = expression;
        }

        /// <summary>
        /// Writes variables changed: their expressions worked out and checked, the block's geometry moved where a constraint
        /// reads a new value, the constraint parameters' points and grips with it, and the variables' records. Nothing is
        /// written where any of it is refused.
        /// </summary>
        private static void Commit(
            DxfBlockTableRecord block,
            DxfConstraintSheet sheet,
            List<DxfConstraintSheet.Variable> variables,
            DxfConstraintSheet.Variable target,
            string was,
            int node,
            DxfBlockParameterValueSet valueSet,
            bool keepFirstPoints = false
        )
        {
            List<DxfConstraintSheet.Variable> before = sheet.ReadVariables();
            DxfConstraintSheet.Work(variables);
            var given = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            var bases = new Dictionary<string, GeoPoint3>(StringComparer.OrdinalIgnoreCase);
            bool moved = false;
            DxfBlockConstraints constraints = DxfBlockConstraints.Of(block);
            List<KeyValuePair<int, DxfItem>> parameters = Graph
                .Items(block)
                .FindAll(n => ConstraintType(n.Value) != null);

            // A parameter's own base point, taken below, stands over the first point of its distance.
            foreach (
                KeyValuePair<string, GeoPoint3> first in keepFirstPoints && constraints != null
                    ? constraints.FirstPoints()
                    : new Dictionary<string, GeoPoint3>()
            )
            {
                bases[first.Key] = first.Value;
            }

            for (int i = 0; i < variables.Count; i++)
            {
                DxfConstraintSheet.Variable now = variables[i];
                DxfConstraintSheet.Variable old = before.Find(v =>
                    DxfDatabase.SameHandle(v.Item?.Handle, now.Item?.Handle)
                );

                if (now.Text != null || old == null)
                {
                    continue;
                }

                // A value worked out stands as it was worked out: with the geometry at twelve digits of 200*cos(45), 3e-10
                // off, AutoCAD 2021 dropped the expression without a word and listed the parameter as one to set. One that does
                // not change stays to the last digit: at twelve, 3.8E-10 off its line, it was dropped the same way.
                double value =
                    old.Number == now.Number
                    || now.Expression.Length > 0 && !GeometryHelper.Export.Numbers.TryRead(now.Expression, out _)
                        ? now.Number
                        : DxfBlockConstraints.Rounded(now.Number);
                given[old.Name] = value;

                if (old.Number != now.Number && sheet.Drives(now.Item))
                {
                    moved = true;

                    // An angle, unlike a length or a radius, may be nought: AutoCAD 2021 took an angular parameter and a
                    // dimensional angle to it, the second line onto the first. A dimensional angle may be below nought too, -30
                    // the same lines as 330; an angular parameter's was not measured there.
                    bool ofParameter = parameters.Exists(p =>
                        ConstraintType(p.Value) == DxfConstraintParameterType.Angular
                        && sheet.VariableOf(p.Value) is DxfItem of
                        && DxfDatabase.SameHandle(of.Handle, now.Item.Handle)
                    );
                    bool turn = ofParameter || constraints?.Angular(old.Name) == true;

                    if (
                        !(value > Tolerance.Default.EqualPoint)
                        && !(turn && (value >= 0.0 || !ofParameter && value < 0.0))
                    )
                    {
                        throw new ArgumentOutOfRangeException(
                            "expression",
                            value,
                            "The value of " + now.Name + " would not be above nought."
                        );
                    }
                }
            }

            foreach (KeyValuePair<int, DxfItem> parameter in parameters)
            {
                DxfBlockConstraints.Dimension dimension = constraints?.DimensionOf(parameter.Value.Handle);

                if (dimension == null)
                {
                    continue;
                }

                double[] at = DxfDynamicProperties.PointOf(
                    DxfDynamicProperties.Section(parameter.Value.Groups, "AcDbBlock2PtParameter"),
                    1010
                );
                bases[dimension.Variable] = new GeoPoint3(at[0], at[1], at[2]);
                bool turns = ConstraintType(parameter.Value) == DxfConstraintParameterType.Angular;
                DxfBlockParameterValueSet set =
                    parameter.Key == node
                        ? valueSet
                        : DxfBlockAuthoring.ValueSetOf(
                            DxfDynamicProperties.Section(
                                parameter.Value.Groups,
                                DxfDynamicProperties.ConstraintSubclass(parameter.Value.Type)
                            ),
                            96,
                            141,
                            175,
                            false
                        );

                if (
                    set != null
                    && given.TryGetValue(dimension.Variable, out double value)
                    && !(turns ? DxfBlockTableRecord.HoldsAngle(set, value * Math.PI / 180.0) : set.Holds(value))
                )
                {
                    throw new ArgumentException(
                        "The value set of "
                            + dimension.Variable
                            + " holds no value "
                            + DxfBlockConstraints.Written(value)
                            + "."
                    );
                }
            }

            var own = block.ToDictionary(e => e.Handle, StringComparer.OrdinalIgnoreCase);
            DxfBlockConstraints.Solution solution = null;

            if (moved && constraints != null)
            {
                foreach (KeyValuePair<int, DxfItem> action in Graph.Items(block))
                {
                    string type = action.Value.Type;

                    if (
                        type.EndsWith("ACTION", StringComparison.Ordinal)
                        && type != "BLOCKFLIPACTION"
                        && type != "BLOCKARRAYACTION"
                        && constraints.Parts(EntitiesOf(block.File, action.Value))
                    )
                    {
                        throw new NotSupportedException(
                            "An action of the block "
                                + block.Name
                                + " moves some of what a constraint ties and leaves the rest, and the library does not move the block's geometry under it."
                        );
                    }
                }

                solution = constraints.Solve(given, bases, new[] { was }, constraints);
                solution?.Write(own, null);
            }

            // Everything is checked: the block is written.
            if (solution != null)
            {
                solution.Write(own, own);
                PlaceParameters(block, constraints, solution, parameters);
            }

            constraints?.Restate(own, given);
            Write(sheet, variables, before);
        }

        /// <summary>Writes the records of the variables that changed, and of those that read one that did.</summary>
        private static void Write(
            DxfConstraintSheet sheet,
            List<DxfConstraintSheet.Variable> variables,
            List<DxfConstraintSheet.Variable> before
        )
        {
            var changed = new List<DxfConstraintSheet.Variable>();

            foreach (DxfConstraintSheet.Variable now in variables)
            {
                DxfConstraintSheet.Variable old = before.Find(v =>
                    DxfDatabase.SameHandle(v.Item.Handle, now.Item.Handle)
                );

                if (
                    old == null
                    || old.Name != now.Name
                    || old.Expression != now.Expression
                    || old.Description != now.Description
                    || old.Text != now.Text
                    || old.Number != now.Number
                )
                {
                    changed.Add(now);
                }
            }

            foreach (DxfConstraintSheet.Variable variable in variables)
            {
                if (
                    changed.Contains(variable)
                    || changed.Exists(v => DxfConstraintSheet.Named(v.Name).IsMatch(variable.Expression))
                )
                {
                    sheet.Write(variable, Reads(variables, variable));
                }
            }
        }

        // Each time the expression names one, in the order AutoCAD lists them, with its place among the symbols.
        private static List<KeyValuePair<DxfConstraintSheet.Variable, int>> Reads(
            List<DxfConstraintSheet.Variable> variables,
            DxfConstraintSheet.Variable variable
        ) =>
            variable.Text != null || variable.Expression.Length == 0
                ? new List<KeyValuePair<DxfConstraintSheet.Variable, int>>()
                : DxfConstraintExpression
                    .Names(variable.Expression, name => Of(variables, name).Number)
                    .ConvertAll(n => new KeyValuePair<DxfConstraintSheet.Variable, int>(Of(variables, n.Key), n.Value));

        private static DxfConstraintSheet.Variable Of(List<DxfConstraintSheet.Variable> variables, string name) =>
            variables.Find(v => v.Text == null && string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase));

        /// <summary>Takes the points of the constraint parameters, and their grips, where the geometry solved puts them.</summary>
        private static void PlaceParameters(
            DxfBlockTableRecord block,
            DxfBlockConstraints constraints,
            DxfBlockConstraints.Solution solution,
            List<KeyValuePair<int, DxfItem>> parameters
        )
        {
            DxfFile file = block.File;
            List<KeyValuePair<int, DxfItem>> nodes = Graph.Items(block);

            foreach (KeyValuePair<int, DxfItem> parameter in parameters)
            {
                DxfItem item = parameter.Value;
                DxfBlockConstraints.Dimension dimension = constraints.DimensionOf(item.Handle);

                if (dimension == null)
                {
                    continue;
                }

                List<DxfTypedValue> two = DxfDynamicProperties.Section(item.Groups, "AcDbBlock2PtParameter");
                double[] p = DxfDynamicProperties.PointOf(two, 1010);
                double[] q = DxfDynamicProperties.PointOf(two, 1011);
                var ownStart = new GeoPoint3(p[0], p[1], p[2]);
                var ownEnd = new GeoPoint3(q[0], q[1], q[2]);
                string subclass = DxfDynamicProperties.ConstraintSubclass(item.Type);
                double[] o = null;
                GeoPoint3 start,
                    end;

                if (ConstraintType(item) == DxfConstraintParameterType.Angular)
                {
                    List<DxfTypedValue> own = DxfDynamicProperties.Section(item.Groups, subclass);
                    double[] was = DxfDynamicProperties.PointOf(own, 1011);
                    double[] arc = DxfDynamicProperties.PointOf(own, 1012);
                    var corner = new GeoPoint3(was[0], was[1], was[2]);
                    constraints.PlacesAngle(
                        dimension,
                        solution,
                        corner,
                        ownStart,
                        ownEnd,
                        out GeoPoint3 vertex,
                        out start,
                        out end
                    );
                    o = new[] { vertex.X, vertex.Y, vertex.Z };
                    double radius = Math.Sqrt(
                        (arc[0] - was[0]) * (arc[0] - was[0]) + (arc[1] - was[1]) * (arc[1] - was[1])
                    );
                    double first = Math.Atan2(start.Y - vertex.Y, start.X - vertex.X);
                    double[] from =  { start.X, start.Y },
                        to =  { end.X, end.Y };
                    double middle = DxfDynamicProperties.Clockwise(own, was, p, q)
                        ? first - DxfDynamicProperties.Sweep(o, to, from) / 2.0
                        : first + DxfDynamicProperties.Sweep(o, from, to) / 2.0;
                    SetPoint(file, item, subclass, 1011, vertex);
                    SetPoint(
                        file,
                        item,
                        subclass,
                        1012,
                        new GeoPoint3(
                            vertex.X + radius * Math.Cos(middle),
                            vertex.Y + radius * Math.Sin(middle),
                            vertex.Z
                        )
                    );
                }
                else
                {
                    constraints.Places(dimension, solution, ownStart, ownEnd, out start, out end);
                }

                List<int> grips = two.FindAll(g => g.TypeCode == 91).Take(2).Select(g => Number(g.Value)).ToList();
                SetPoint(file, item, "AcDbBlock2PtParameter", 1010, start);
                SetPoint(file, item, "AcDbBlock2PtParameter", 1011, end);
                GeoVector3 way = Way(ConstraintType(item).Value, start, end, o);

                for (int slot = 0; slot < grips.Count; slot++)
                {
                    DxfItem grip = nodes.Find(n => n.Key == grips[slot]).Value;

                    if (grips[slot] == 0 || grip == null)
                    {
                        continue;
                    }

                    GeoPoint3 at = slot == 0 ? start : end;
                    GeoVector3 along = slot == 0 ? way.Negate() : way;
                    SetPoint(file, grip, "AcDbBlockGrip", 1010, at);
                    SetPoint(file, grip, "AcDbBlockLinearGrip", 140, new GeoPoint3(along.X, along.Y, along.Z), 1);
                    List<int> components = DxfDynamicProperties
                        .Section(grip.Groups, "AcDbBlockGrip")
                        .FindAll(g => g.TypeCode == 91 || g.TypeCode == 92)
                        .ConvertAll(g => Number(g.Value));

                    for (int c = 0; c < components.Count; c++)
                    {
                        DxfItem component = nodes.Find(n => n.Key == components[c]).Value;

                        if (component != null)
                        {
                            List<DxfTypedValue> groups = file.TailOf(component, 0);
                            file.SetValueAt(
                                component,
                                groups.FindIndex(g => g.TypeCode == 140),
                                Real(c == 0 ? at.X : at.Y)
                            );
                        }
                    }
                }
            }
        }

        /// <summary>Sets the three groups of a point after a subclass marker: of one code, ten and twenty above, or the three from it (<paramref name="step"/> of 1).</summary>
        private static void SetPoint(
            DxfFile file,
            DxfItem item,
            string marker,
            int code,
            GeoPoint3 point,
            int step = 10
        )
        {
            double[] values = { point.X, point.Y, point.Z };
            List<DxfTypedValue> groups = file.TailOf(item, 0);
            int from = groups.FindIndex(g => g.TypeCode == 100 && g.Value?.Trim() == marker);

            for (int i = 0; i < 3; i++)
            {
                int at = groups.FindIndex(from, g => g.TypeCode == code + step * i);

                if (at >= 0)
                {
                    file.SetValueAt(item, at, Real(values[i]));
                }
            }
        }

        internal static DxfBlockUserParameter AddUser(
            DxfBlockTableRecord block,
            string name,
            DxfUserParameterType type,
            string expression,
            string description
        )
        {
            DxfConstraintSheet sheet = DxfConstraintSheet.Of(block);
            List<DxfConstraintSheet.Variable> variables = sheet.ReadVariables();
            var added = new DxfConstraintSheet.Variable
            {
                Name = name,
                Description = description,
                Expression = string.Empty,
            };

            if (
                Graph.ElementNames(block).Contains(name)
                || variables.Exists(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase))
            )
            {
                throw new ArgumentException(
                    "The block " + block.Name + " has a parameter, an action or a variable named " + name + " already.",
                    nameof(name)
                );
            }

            if (type == DxfUserParameterType.Text)
            {
                added.Text = expression;
            }
            else
            {
                Express(added, expression, true);
                variables.Add(added);
                DxfConstraintSheet.Work(variables);
                variables.Remove(added);
            }

            Graph graph = Graph.Of(block);
            DxfConstraintSheet.Variable variable = sheet.NewVariable(name);
            added.Item = variable.Item;
            added.Reads = variable.Reads;
            variables.Add(added);
            sheet.Write(added, Reads(variables, added));
            ShowUser(graph, added, type);
            return Describe(block, added);
        }

        /// <summary>Writes the node that shows a user parameter as a property of each INSERT.</summary>
        private static void ShowUser(Graph graph, DxfConstraintSheet.Variable variable, DxfUserParameterType type)
        {
            int id = graph.NextId;
            DxfItem node = graph.File.AddObject("BLOCKUSERPARAMETER", null, b =>
            {
                b.Group(330, graph.Handle);
                b.Group(100, "AcDbEvalExpr");
                b.Group(90, Int(id));
                b.Group(98, Major);
                b.Group(99, ConstraintMinor);
                b.Group(100, "AcDbBlockElement");
                b.Group(300, string.Empty);
                b.Group(98, Major);
                b.Group(99, ConstraintMinor);
                b.Group(1071, "1");
                b.Group(100, "AcDbBlockParameter");
                b.Group(280, "1");
                b.Group(281, "0");
                b.Group(100, "AcDbBlock1PtParameter");
                Point(b, 1010, new GeoPoint3(0, 0, 0));
                b.Group(93, "0");
                b.Group(170, "0");
                b.Group(171, "0");
                b.Group(100, "AcDbBlockUserParameter");
                b.Group(90, "0");
                b.Group(330, variable.Item.Handle);
                b.Group(301, DxfReader.InCaretForm(variable.Description));
                b.Group(309, "AcDbEvalVariant NULL = -9999");
                b.Group(170, Int((int)type));
            });
            graph.Add(id, node.Handle);
            graph.Write();
            graph.File.AddClass("BLOCKUSERPARAMETER", "AcDbBlockUserParameter", 1153);
        }

        internal static DxfBlockUserParameter SetUser(
            DxfBlockTableRecord block,
            DxfBlockUserParameter parameter,
            string name,
            string description,
            string expression
        )
        {
            DxfConstraintSheet sheet = DxfConstraintSheet.Of(block);
            List<DxfConstraintSheet.Variable> variables = sheet.ReadVariables();
            DxfConstraintSheet.Variable target = Held(block, sheet, variables, parameter);
            string was = target.Name;
            Rename(block, variables, target, name, -1);
            target.Description = description;

            if (target.Text != null)
            {
                target.Text = expression;
            }
            else if (expression.Trim() != target.Shown)
            {
                Express(target, expression, true);
            }

            Commit(block, sheet, variables, target, was, -1, null);

            // The property shows the description of the node, not of the variable.
            foreach (DxfItem node in Shown(block, target).Select(n => n.Value))
            {
                List<DxfTypedValue> groups = block.File.TailOf(node, 0);
                int own = groups.FindIndex(g => g.TypeCode == 100 && g.Value?.Trim() == "AcDbBlockUserParameter");
                int at = groups.FindIndex(own, g => g.TypeCode == 301);

                if (at >= 0)
                {
                    block.File.SetValueAt(node, at, DxfReader.InCaretForm(description));
                }
            }

            return Describe(block, sheet.Read(target.Item));
        }

        private static DxfConstraintSheet.Variable Held(
            DxfBlockTableRecord block,
            DxfConstraintSheet sheet,
            List<DxfConstraintSheet.Variable> variables,
            DxfBlockUserParameter parameter
        )
        {
            DxfConstraintSheet.Variable found = variables.Find(v =>
                DxfDatabase.SameHandle(v.Item.Handle, parameter.Handle) && !sheet.Drives(v.Item)
            );
            Guard.Argument(
                found != null,
                nameof(parameter),
                "The block " + block.Name + " holds this parameter no more."
            );
            return found;
        }

        /// <summary>The nodes of the block's graph that show a user parameter.</summary>
        private static List<KeyValuePair<int, DxfItem>> Shown(
            DxfBlockTableRecord block,
            DxfConstraintSheet.Variable variable
        ) =>
            Graph
                .Items(block)
                .FindAll(n =>
                    n.Value.Type == "BLOCKUSERPARAMETER"
                    && DxfDatabase.SameHandle(
                        DxfDynamicProperties.Text(
                            DxfDynamicProperties.Section(n.Value.Groups, "AcDbBlockUserParameter"),
                            330
                        ),
                        variable.Item.Handle
                    )
                );

        internal static void RemoveUser(DxfBlockTableRecord block, DxfBlockUserParameter parameter)
        {
            DxfConstraintSheet sheet = DxfConstraintSheet.Of(block);
            List<DxfConstraintSheet.Variable> variables = sheet.ReadVariables();
            DxfConstraintSheet.Variable target = Held(block, sheet, variables, parameter);

            List<KeyValuePair<int, DxfItem>> shown = Shown(block, target);

            foreach (KeyValuePair<int, DxfItem> node in shown)
            {
                // Refused where a lookup table or a block properties table reads it.
                Graph.Of(block).Attached(node.Key);
            }

            foreach (KeyValuePair<int, DxfItem> node in shown)
            {
                Erase(block, node.Key);
            }

            sheet.Settle(target.Item);
            sheet.Drop(target);
        }

        private sealed partial class Graph
        {
            /// <summary>The nodes of a block's graph and their ids, in the ids' order, read without changing the drawing.</summary>
            internal static List<KeyValuePair<int, DxfItem>> Items(DxfBlockTableRecord block)
            {
                var found = new List<KeyValuePair<int, DxfItem>>();

                if (Existing(block) is Graph graph)
                {
                    for (int i = 0; i < graph._nodes.Count; i++)
                    {
                        if (graph.File.ObjectItem(graph._handles[i]) is DxfItem item)
                        {
                            found.Add(new KeyValuePair<int, DxfItem>(graph._nodes[i][1], item));
                        }
                    }
                }

                found.Sort((a, b) => a.Key.CompareTo(b.Key));
                return found;
            }

            private static Graph Existing(DxfBlockTableRecord block)
            {
                DxfItem item = DxfDynamicProperties.Entry(block.ExtensionDictionary, "ACAD_ENHANCEDBLOCK")?.Item;

                if (item == null || item.Type != "ACAD_EVALUATION_GRAPH")
                {
                    return null;
                }

                var graph = new Graph(block.File, item);
                graph.Read();
                return graph;
            }
        }
    }
}
