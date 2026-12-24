using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace GeometryHelper.Dxf
{
    // The variables of a block's network and the constraints of its group, read and changed: what AutoCAD 2021's Parameters
    // Manager works on.
    internal sealed partial class DxfConstraintSheet
    {
        private const string Subclass = "AcDbAssocVariable";

        /// <summary>A variable of the network: its name, expression, description and value, and the dependencies through which its expression reads others.</summary>
        internal sealed class Variable
        {
            internal DxfItem Item;
            internal string Name;
            internal string Expression;
            internal string Description;
            internal string Text; // the value of a text one; null of a number
            internal double Number;
            internal bool Whole;
            internal List<string> Reads = new List<string>();

            /// <summary>The expression, or for a variable of none its value written out.</summary>
            internal string Shown => Expression.Length > 0 ? Expression : Text ?? DxfBlockConstraints.Written(Number);
        }

        /// <summary>The variables of the network, in its order.</summary>
        internal List<Variable> ReadVariables() => Variables().ConvertAll(Read);

        /// <summary>A variable as its record holds it.</summary>
        internal Variable Read(DxfItem item)
        {
            List<DxfTypedValue> held = DxfDynamicProperties.Section(item.Groups, Subclass);

            if (held.Count < 9 || held[1].TypeCode != 1 || held[2].TypeCode != 1 || held[4].TypeCode != 1)
            {
                throw Unwritable("a variable it cannot read");
            }

            var variable = new Variable
            {
                Item = item,
                Name = DxfReader.NameOf(held[1].Value ?? string.Empty),
                Expression = ReadText(held[2]).Trim(),
                Description = ReadText(held[4]),
                Whole = held[5].TypeCode == 90,
            };

            if (held[5].TypeCode == 1)
            {
                variable.Text = ReadText(held[5]);
            }
            else if (!DxfDynamicProperties.Number(held[5].Value, out variable.Number))
            {
                throw Unwritable("a variable of a value it cannot read");
            }

            variable.Reads = held.FindAll(g => g.TypeCode == 360).ConvertAll(g => g.Value?.Trim());
            return variable;
        }

        /// <summary>A text as a DXF holds it, its escapes and its carets read: a caret stands as <c>^ </c> there.</summary>
        internal static string ReadText(DxfTypedValue group) =>
            DxfReader.Decode(DxfReader.Carets(group.Value ?? string.Empty));

        /// <summary>Whether a dimensional constraint of the group reads the variable: whether it is one of a distance, a radius or an angle.</summary>
        internal bool Drives(DxfItem variable) =>
            _nodes.Exists(n =>
                n.Fields.Count > 0
                && n.Fields.Exists(f => f.Key == 340)
                && On(_file.ObjectItem(n.Fields.Find(f => f.Key == 340).Value?.Trim())) is DxfItem of
                && DxfDatabase.SameHandle(of.Handle, variable.Handle)
            );

        /// <summary>Lists a new variable of a name in the network, of the value nought and no expression, for <see cref="Write"/> to fill.</summary>
        internal Variable NewVariable(string name)
        {
            Make();
            int index = Listed(_network, out string network);
            DxfItem item = _file.AddObject("ACDBASSOCVARIABLE", null, b =>
            {
                b.Group(330, network);
                Head(b, network, index);
                b.Group(100, Subclass);
                b.Group(90, "2");
                b.Group(1, name);
                b.Group(1, string.Empty);
                b.Group(1, "AcDbCalc:1.0");
                b.Group(1, string.Empty);
                b.Group(90, "0");
                b.Group(290, "0");
                b.Group(290, "0");
                b.Group(90, "0");
            });
            List(_network, item.Handle, 360);
            _file.AddClass("ACDBASSOCVARIABLE", "AcDbAssocVariable", 1025);
            return Read(item);
        }

        /// <summary>
        /// Writes a variable's name, expression, description and value, and makes anew the dependencies by which its expression
        /// reads the variables given, one for each time it names one, in the chain of dependencies on the one it reads, and with
        /// its place among the symbols of the expression, without which AutoCAD 2021 does not follow it.
        /// </summary>
        internal void Write(Variable variable, IReadOnlyList<KeyValuePair<Variable, int>> reads)
        {
            DxfItem item = variable.Item;
            variable.Reads.ForEach(Forget);
            var made = new List<string>();

            foreach (KeyValuePair<Variable, int> read in reads)
            {
                made.Add(ReadOn(item, read.Key));
            }

            variable.Reads = made;
            List<DxfTypedValue> groups = _file.TailOf(item, 0);
            int at = groups.FindIndex(g => g.TypeCode == 100 && g.Value?.Trim() == Subclass);
            var written = new List<KeyValuePair<int, string>>
            {
                Pair(100, Subclass),
                Pair(90, "2"),
                Pair(1, variable.Name),
                Pair(1, DxfReader.InCaretForm(variable.Expression)),
                Pair(1, "AcDbCalc:1.0"),
                Pair(1, DxfReader.InCaretForm(variable.Description)),
                ValueOf(variable),
                Pair(290, "0"),
                Pair(290, "0"),
                Pair(90, Text(made.Count)),
            };

            for (int i = 0; i < made.Count; i++)
            {
                written.Add(Pair(360, made[i]));
                written.Add(Pair(90, Text(reads[i].Value)));
            }

            _file.ReplaceTail(item, at, written);
        }

        private static KeyValuePair<int, string> ValueOf(Variable variable) =>
            variable.Text != null ? Pair(1, DxfReader.InCaretForm(variable.Text))
            : variable.Whole ? Pair(90, ((long)variable.Number).ToString(CultureInfo.InvariantCulture))
            : Pair(40, Real(variable.Number));

        /// <summary>The dependency by which a variable's expression reads another, last in the chain of those on it, counted in the variable.</summary>
        private string ReadOn(DxfItem owner, Variable read)
        {
            List<DxfTypedValue> groups = _file.TailOf(owner, 0);
            int head = groups.FindIndex(g => g.TypeCode == 100 && g.Value?.Trim() == Action);
            int index = Int(groups[head + 6].Value) + 1;
            _file.SetValueAt(owner, head + 6, Text(index));
            string before = "0";

            foreach (string reactor in Reactors(read.Item))
            {
                if (
                    _file.ObjectItem(reactor) is DxfItem other
                    && DxfDynamicProperties.Section(other.Groups, "AcDbAssocDependency") is List<DxfTypedValue> held
                    && held.FindAll(g => g.TypeCode == 330) is List<DxfTypedValue> chain
                    && chain.Count > 2
                    && chain[2].Value?.Trim() == "0"
                )
                {
                    before = reactor;
                }
            }

            KeyValuePair<int, string> value = ValueOf(read);
            string handle = owner.Handle;
            DxfItem made = _file.AddObject("ACDBASSOCVALUEDEPENDENCY", null, b =>
            {
                b.Group(330, handle);
                b.Group(100, "AcDbAssocDependency");
                b.Group(90, "2");
                b.Group(90, "0");
                b.Group(290, "1");
                b.Group(290, "0");
                b.Group(290, "1");
                b.Group(290, "1");
                b.Group(90, "0");
                b.Group(330, read.Item.Handle);
                b.Group(290, "0");
                b.Group(330, before);
                b.Group(330, "0");
                b.Group(360, "0");
                b.Group(90, Text(index));
                b.Group(100, "AcDbAssocValueDependency");
                b.Group(90, "0");
                b.Group(1, string.Empty);
                b.Group(value.Key, value.Value);
            });

            if (before != "0")
            {
                Chain(_file.ObjectItem(before), 3, made.Handle);
            }

            _file.SetReactor(read.Item, made.Handle, true);
            _file.AddClass("ACDBASSOCVALUEDEPENDENCY", "AcDbAssocValueDependency", 1025);
            return made.Handle;
        }

        private List<string> Reactors(DxfItem item)
        {
            var found = new List<string>();
            bool inside = false;

            foreach (DxfTypedValue group in item.Groups)
            {
                if (group.TypeCode == 102)
                {
                    inside = group.Value?.Trim() == "{ACAD_REACTORS";
                }
                else if (inside && group.TypeCode == 330)
                {
                    found.Add(group.Value?.Trim());
                }
            }

            return found;
        }

        /// <summary>Takes a dependency out: out of the chain of those on its object and out of that object's reactors.</summary>
        private void Forget(string handle)
        {
            if (!(_file.ObjectItem(handle) is DxfItem dependency))
            {
                return;
            }

            List<DxfTypedValue> held = DxfDynamicProperties.Section(dependency.Groups, "AcDbAssocDependency");
            List<string> chain = held.FindAll(g => g.TypeCode == 330).ConvertAll(g => g.Value?.Trim() ?? "0");

            if (chain.Count > 2)
            {
                if (chain[1] != "0")
                {
                    Chain(_file.ObjectItem(chain[1]), 3, chain[2]);
                }

                if (chain[2] != "0")
                {
                    Chain(_file.ObjectItem(chain[2]), 2, chain[1]);
                }

                if (_file.ObjectItem(chain[0]) is DxfItem on)
                {
                    _file.SetReactor(on, dependency.Handle, false);
                }
            }

            _file.RemoveRecord(dependency);
        }

        /// <summary>
        /// Makes each expression that reads a variable the value it has now, as AutoCAD 2021 left Height 50 and no expression
        /// where it was <c>Width*0.5</c> and Width was erased.
        /// </summary>
        internal void Settle(DxfItem variable)
        {
            Regex named = Named(Read(variable).Name);

            foreach (Variable other in ReadVariables())
            {
                if (
                    !DxfDatabase.SameHandle(other.Item.Handle, variable.Handle)
                    && other.Text == null
                    && named.IsMatch(other.Expression)
                )
                {
                    other.Expression = string.Empty;
                    Write(other, new KeyValuePair<Variable, int>[0]);
                }
            }
        }

        /// <summary>Takes a variable out of the network, with the dependencies its expression reads through and that of the group on it.</summary>
        internal void Drop(Variable variable)
        {
            variable.Reads.ForEach(Forget);

            foreach (string reactor in Reactors(variable.Item))
            {
                if (_dependencies.Exists(d => DxfDatabase.SameHandle(d, reactor)))
                {
                    _dependencies.RemoveAll(d => DxfDatabase.SameHandle(d, reactor));
                    Forget(reactor);
                }
            }

            Save();
            Unlist(_network, variable.Item.Handle);
            _file.RemoveRecord(variable.Item);
        }

        /// <summary>A pattern that finds a variable's name in an expression, letters of either case the same, and no function of its name.</summary>
        internal static Regex Named(string name) =>
            new Regex(
                "(?<![\\p{L}\\p{Nd}_])" + Regex.Escape(name) + "(?![\\p{L}\\p{Nd}_]|\\s*\\()",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
            );

        /// <summary>
        /// The values of variables with their expressions worked out, each number one's and whether it is whole, written into
        /// them; an expression that names no variable of a number, one that works itself out and one that is none refused.
        /// </summary>
        internal static void Work(IReadOnlyList<Variable> variables)
        {
            var done = new HashSet<Variable>();
            var open = new HashSet<Variable>();
            variables.ToList().ForEach(v => Value(v));

            double Value(Variable variable)
            {
                if (done.Contains(variable) || variable.Expression.Length == 0 || variable.Text != null)
                {
                    return variable.Number;
                }

                if (!open.Add(variable))
                {
                    throw new ArgumentException("The variable " + variable.Name + " would be worked out from itself.");
                }

                variable.Number = DxfConstraintExpression.Evaluate(
                    variable.Expression,
                    name => Value(Used(name, variable)),
                    name => Used(name, variable).Whole,
                    out bool whole
                );
                variable.Whole = whole && Math.Abs(variable.Number) <= int.MaxValue;
                done.Add(variable);
                return variable.Number;
            }

            Variable Used(string name, Variable by) =>
                variables.FirstOrDefault(v =>
                    v.Text == null && string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase)
                )
                ?? throw new ArgumentException(
                    "The expression " + by.Expression + " names " + name + ", no variable of a number of the block."
                );
        }

        // ----- the geometric constraints -----

        /// <summary>
        /// The geometric constraints of the group as AutoCAD shows them, each its node's id, its kind and what it is put on:
        /// those AutoCAD adds by itself to hold a point to its geometry left out.
        /// </summary>
        internal List<
            KeyValuePair<int, KeyValuePair<DxfGeometricConstraintType, List<DxfConstraintReference>>>
        > Constraints()
        {
            var found =
                new List<KeyValuePair<int, KeyValuePair<DxfGeometricConstraintType, List<DxfConstraintReference>>>>();

            foreach (Node node in _nodes.OrderBy(n => n.Id))
            {
                DxfGeometricConstraintType? type = KindOf(node);

                if (type == null)
                {
                    continue;
                }

                var on = new List<DxfConstraintReference>();

                foreach (int id in node.Links)
                {
                    Node other = Find(id);

                    // A horizontal or a vertical constraint lists its datum line by a field, not among its links.
                    if (
                        other != null
                        && other.Class != "AcConstrainedDatumLine"
                        && Refers(other) is DxfConstraintReference r
                    )
                    {
                        on.Add(r);
                    }
                }

                if (on.Count == 0)
                {
                    continue;
                }

                found.Add(
                    new KeyValuePair<int, KeyValuePair<DxfGeometricConstraintType, List<DxfConstraintReference>>>(
                        node.Id,
                        new KeyValuePair<DxfGeometricConstraintType, List<DxfConstraintReference>>(type.Value, on)
                    )
                );
            }

            return found;
        }

        private DxfGeometricConstraintType? KindOf(Node node)
        {
            switch (node.Class)
            {
                case "AcPointCurveConstraint":
                    bool own = node.Fields.Count > 1 && node.Fields[1].Value?.Trim() != "0";
                    return own ? (DxfGeometricConstraintType?)null : DxfGeometricConstraintType.Coincident;
                case "AcPointCoincidenceConstraint":
                    return DxfGeometricConstraintType.Coincident;
                case "AcHorizontalConstraint":
                    return DxfGeometricConstraintType.Horizontal;
                case "AcVerticalConstraint":
                    return DxfGeometricConstraintType.Vertical;
                case "AcParallelConstraint":
                    return DxfGeometricConstraintType.Parallel;
                case "AcPerpendicularConstraint":
                    return DxfGeometricConstraintType.Perpendicular;
                case "AcColinearConstraint":
                    return DxfGeometricConstraintType.Collinear;
                case "AcEqualLengthConstraint":
                case "AcEqualRadiusConstraint":
                    return DxfGeometricConstraintType.Equal;
                case "AcTangentConstraint":
                    return DxfGeometricConstraintType.Tangent;
                case "AcConcentricConstraint":
                    return DxfGeometricConstraintType.Concentric;
                case "AcFixedConstraint":
                    return DxfGeometricConstraintType.Fix;
                case "AcSymmetricConstraint":
                    return DxfGeometricConstraintType.Symmetric;
                default:
                    return null;
            }
        }

        /// <summary>
        /// What the dimensional constraint a constraint parameter drives is put on, in its order: two points, a circle or an
        /// arc of a radius or a diameter, the vertex and two points of an angle; none where the parameter drives none.
        /// </summary>
        internal List<DxfConstraintReference> References(DxfItem parameter)
        {
            var found = new List<DxfConstraintReference>();

            foreach (int id in Driven(parameter, out _, out _)?.Links ?? new List<int>())
            {
                if (Find(id) is Node node && Refers(node) is DxfConstraintReference reference)
                {
                    found.Add(reference);
                }
            }

            return found;
        }

        /// <summary>The reference a node of geometry or of a point stands for; null where its entity is gone or is none the library names.</summary>
        private DxfConstraintReference Refers(Node node)
        {
            int point = DxfConstraintReference.Whole;

            if (node.Class == "AcConstrainedImplicitPoint")
            {
                if (node.Fields.Count < 5)
                {
                    return null;
                }

                point = Int(node.Fields[2].Value);
                node = Find(Int(node.Fields[4].Value));
            }

            if (
                node == null
                || !TiedTo(node, out string handle, out int vertex)
                || !(_block.EntityByHandle(handle) is DxfEntity entity)
            )
            {
                return null;
            }

            int segment = -1;

            if (entity is DxfPolyline polyline)
            {
                segment = Array.IndexOf(polyline.VertexIds(), vertex);

                if (segment < 0)
                {
                    return null;
                }

                if (point == DxfConstraintReference.Start)
                {
                    return DxfConstraintReference.Vertex(polyline, segment);
                }

                if (point == DxfConstraintReference.End)
                {
                    return DxfConstraintReference.Vertex(polyline, (segment + 1) % polyline.NumberOfVertices);
                }
            }

            return DxfConstraintReference.Held(entity, segment, point);
        }

        /// <summary>Takes a geometric constraint out, its ties from the nodes it was put on; the geometry stays, as AutoCAD keeps it.</summary>
        internal bool RemoveConstraint(int id)
        {
            Node node = Find(id);

            if (node == null || KindOf(node) == null)
            {
                return false;
            }

            var on = new List<int>(node.Links);
            _nodes.Remove(node);
            _nodes.ForEach(n => n.Links.Remove(id));

            if ((node.Class == "AcHorizontalConstraint" || node.Class == "AcVerticalConstraint") && on.Count == 2)
            {
                RemoveArms(on[0], on[1]);
            }
            else if (
                node.Class == "AcFixedConstraint"
                && on.Count == 1
                && Find(on[0]) is Node held
                && held.Class != "AcConstrainedImplicitPoint"
            )
            {
                Flagged(held, 1);
            }

            Save();
            return true;
        }
    }
}
