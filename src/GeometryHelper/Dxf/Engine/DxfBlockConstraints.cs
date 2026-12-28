using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// The geometric and dimensional constraints of a block, as AutoCAD keeps them in the associative network of its
    /// BLOCK_RECORD (ACAD_ASSOCNETWORK of its extension dictionary): the constraint groups (ACDBASSOC2DCONSTRAINTGROUP), each a
    /// list of nodes, the geometry (bounded lines, arcs, circles, datum lines and the implicit points of their ends, middles
    /// and centres, each line, arc or circle tied by an ACDBASSOCGEOMDEPENDENCY to a LINE, an ARC, a CIRCLE or an edge of an
    /// LWPOLYLINE of the block) and the constraints between them; and the variables (ACDBASSOCVARIABLE) the dimensional
    /// constraints read their values from, some worked out from expressions of others. Solved at new values of variables by
    /// Newton's method from the block's own geometry, as AutoCAD 2021 solved its Dynamic Blocks samples once
    /// <c>AssocManager.EvaluateTopLevelNetwork</c> ran (plugin D27): its Fluorescent, Window and Channel to 1E-12 at 18 values
    /// set. Geometry the constraints leave free keeps the base point of each constraint parameter set where it is along its
    /// distance, and whole where that can be, as AutoCAD 2021 kept the left side of its Door Elevation at a new Width where the
    /// least change would move both sides; a value is set from where the values before left the geometry, and of base points
    /// that move each other the first is kept (see the order of <c>Based</c>); what is still free is held where the block has it, the radii and the arcs' ends first where all at once cannot
    /// be met, as it kept the fillets of its Hex Head Bolt whole (plugin D27b), and a line that is then moved at one end only, or turned,
    /// is refused, as AutoCAD 2021 follows no rule known there; but LINEs and polyline segments hung on a corner that moves,
    /// held by their joins and their directions alone, go whole with it or keep their far end (<c>Hanging</c>). A group of
    /// R2018 (AC1032) is read as one of
    /// R2010, and a copy of the network is written into an anonymous block standing for the block (DxfBlockConstraints.Network).
    /// </summary>
    internal sealed partial class DxfBlockConstraints
    {
        private const double Turn = 2.0 * Math.PI;

        // The kind of a point the library makes up: the foot of another point on a line.
        private const int FootOf = 4;

        /// <summary>How far geometry goes before it counts as moved.</summary>
        private const double Moved = 1E-7;

        // How far from nought, in drawing units, a block's geometry stands before AutoCAD 2021's answer for a turned line hung
        // on it is no longer the one it gives near nought (see Hanging): it gave the near one to 33 000, another at 40 000.
        private const double Distant = 30000.0;

        // Whether the block itself is solved again with nothing Taken, the taking having led to a refusal (see Step).
        private bool _untaken;

        // The nodes of every group by their group's handle and id, the geometry of unknowns in the order read, the constraints
        // in the order read, and the variables in the order of the network.
        private readonly Dictionary<string, Node> _nodes = new Dictionary<string, Node>(StringComparer.Ordinal);
        private readonly List<Node> _shapes = new List<Node>();
        private readonly List<Rule> _rules = new List<Rule>();
        private readonly List<Variable> _variables = new List<Variable>();
        private readonly Dictionary<string, Rule> _parameters = new Dictionary<string, Rule>(
            StringComparer.OrdinalIgnoreCase
        );
        private readonly List<double> _start = new List<double>();

        // The point the geometry is solved about (see About): nought of a block drawn about its base point.
        private readonly double[] _about = { 0.0, 0.0 };

        // Where two edges of a polyline of the block meet, whether the network has a node for both or not.
        private readonly List<double[]> _joints = new List<double[]>();
        private DxfFile _file;
        private string _block;
        private DxfItem _network;

        // Whether what is solved for is an INSERT's parameters, where each keeps its base point (see Solve).
        private bool _placed;

        /// <summary>Why the constraints cannot be solved, where they cannot: a kind of node or a tie the library does not work out; null where they can.</summary>
        internal string Refusal { get; private set; }

        /// <summary>
        /// The constraints of a block; null where it has no associative network. Read whole, a node of a kind the library does
        /// not work out recorded in <see cref="Refusal"/> rather than thrown. Of <paramref name="expressed"/>, null also where no
        /// variable of it is worked out from an expression, told by the variables alone: the properties of 1 000 INSERTs of a
        /// box of a Width and a Height are listed in 40 ms against 205.
        /// </summary>
        internal static DxfBlockConstraints Of(DxfBlockTableRecord block, bool expressed = false)
        {
            DxfDBObject entry = DxfDynamicProperties.Entry(block?.ExtensionDictionary, "ACAD_ASSOCNETWORK");
            DxfDBObject network = DxfDynamicProperties.Entry(entry as DxfDBDictionary, "ACAD_ASSOCNETWORK");

            if (network?.Item == null || network.Item.Type != "ACDBASSOCNETWORK")
            {
                return null;
            }

            if (
                expressed
                && !DxfDynamicProperties
                    .Section(network.Item.Groups, "AcDbAssocNetwork")
                    .Exists(g =>
                        g.TypeCode == 360
                        && network.Item.File.ObjectItem(g.Value) is DxfItem action
                        && action.Type == "ACDBASSOCVARIABLE"
                        && Variable.Of(action)?.Worked == true
                    )
            )
            {
                return null;
            }

            var constraints = new DxfBlockConstraints
            {
                _file = network.Item.File,
                _block = block.Name,
                _network = network.Item,
            };
            constraints.Read(network.Item);
            constraints.About();

            foreach (DxfPolyline line in block.OfType<DxfPolyline>())
            {
                int count = line.NumberOfVertices;

                for (int i = line.Closed ? 0 : 1; i < (line.Closed ? count : count - 1); i++)
                {
                    GeoPoint2 vertex = line.GetPoint2dAt(i);
                    constraints._joints.Add(new[] { vertex.X, vertex.Y });
                }
            }

            return constraints;
        }

        /// <summary>Whether a variable of the block is worked out from an expression.</summary>
        internal bool HasExpressions => _variables.Exists(v => v.Worked);

        /// <summary>Whether the variable of a name is worked out from an expression.</summary>
        internal bool Expressed(string name) =>
            _variables.Exists(v => v.Worked && string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase));

        /// <summary>Whether a constraint of an angle reads the variable of a name.</summary>
        internal bool Angular(string name) =>
            _rules.Exists(r => IsAngle(r) && string.Equals(r.Variable?.Name, name, StringComparison.OrdinalIgnoreCase));

        /// <summary>The name of the variable of a handle; null where the network has none.</summary>
        internal string NameOf(string handle) => _variables.Find(v => DxfDatabase.SameHandle(v.Handle, handle))?.Name;

        /// <summary>The values of the block's variables of numbers, by their names, at the values given to some of them.</summary>
        internal Dictionary<string, double> Work(IDictionary<string, double> given) => Values(given);

        /// <summary>The dimensional constraint a constraint parameter of the block's graph drives, by the parameter's handle; null where none does.</summary>
        internal Dimension DimensionOf(string parameter) =>
            _parameters.TryGetValue(parameter ?? string.Empty, out Rule rule) ? rule.Dimension : null;

        /// <summary>
        /// The base points of the dimensional constraints that are no parameter's, by their variables' names: what AutoCAD
        /// 2021 kept where one was given another value. Of a distance its first point, whichever side of the geometry it was
        /// (100 to 150 picked from the right moved the left side); of an angle the far end of its first arm, so that the second
        /// turns about the vertex, or of the second where <see cref="SecondStands(Rule)"/>.
        /// </summary>
        /// <remarks>They are solved from then on as a parameter's are, their base points these.</remarks>
        internal Dictionary<string, GeoPoint3> FirstPoints()
        {
            var found = new Dictionary<string, GeoPoint3>(StringComparer.OrdinalIgnoreCase);
            double[] start = _start.ToArray();

            foreach (Rule rule in _rules)
            {
                double[] at = null;

                if (rule.Class == "AcDistanceConstraint" && rule.Variable != null)
                {
                    rule.Dimension = rule.Dimension ?? new Dimension(_rules.IndexOf(rule), rule.Variable.Name);
                    at = Point(rule.Ends[0], start);
                }
                else if (IsAngle(rule) && rule.Variable != null)
                {
                    at = Tip(rule, SecondStands(rule), start);
                }

                if (at != null)
                {
                    found[rule.Variable.Name] = new GeoPoint3(at[0], at[1], 0.0);
                }
            }

            return found;
        }

        /// <summary>Whether the base point of the angle of a variable's name is to stand on its second arm, as <see cref="SecondStands(Rule)"/> says.</summary>
        internal bool SecondStands(string variable) =>
            _rules.Exists(rule =>
                IsAngle(rule)
                && string.Equals(rule.Variable?.Name, variable, StringComparison.OrdinalIgnoreCase)
                && SecondStands(rule)
            );

        // Whether the second arm of an angle stands and the first turns: the other constraints say the way the second runs and
        // not the first's, whatever holds it: level, upright or fixed itself, level by two points, or parallel, square or in one
        // with a line so held. AutoCAD 2021 set an angle picked from (60, 30) to a level line by turning the first; with the
        // second only of the first's length, or parallel to a free line, it turned the second.
        private bool SecondStands(Rule rule)
        {
            double[] start = Local(_start);
            Dictionary<string, double> values = Values(
                new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
            );
            List<Func<double[], double>> others = Residuals(start, values, values, rule);

            bool Held(bool second)
            {
                double[] way = Way(rule, second, start);
                return FixedBy(others, start, Gradient(x => Sine(Way(rule, second, x), way), start));
            }

            return Held(true) && !Held(false);
        }

        private void Read(DxfItem network)
        {
            List<DxfTypedValue> own = DxfDynamicProperties.Section(network.Groups, "AcDbAssocNetwork");
            var groups = new List<DxfItem>();
            var dependencies = new Dictionary<string, Variable>(StringComparer.OrdinalIgnoreCase);

            foreach (DxfTypedValue group in own)
            {
                if (group.TypeCode != 360 || !(_file.ObjectItem(group.Value) is DxfItem action))
                {
                    continue;
                }

                if (action.Type == "ACDBASSOC2DCONSTRAINTGROUP")
                {
                    groups.Add(action);
                }
                else if (action.Type == "ACDBASSOCVARIABLE")
                {
                    Variable variable = Variable.Of(action);

                    if (variable == null)
                    {
                        Refuse("a variable it cannot read");
                    }
                    else
                    {
                        _variables.Add(variable);
                    }
                }
            }

            foreach (DxfItem group in groups)
            {
                ReadGroup(group);
            }

            // What was tied to an entity erased since is gone with it, as AutoCAD 2021 set the Width of a plate whose hole, held by
            // two parameters of its own, was erased. A point of a point, as a broken group may say, even of itself, is no way
            // on: Tie refuses it.
            bool Gone(Node node)
            {
                Node shape = node?.Kind == Kind.Point ? node.Owner : node;
                return shape?.Dependency != null && shape.Dependency != "0" && EntityOf(shape) == null;
            }

            _rules.RemoveAll(r => r.Links.Exists(Gone));
            _shapes.RemoveAll(Gone);

            foreach (Rule rule in _rules)
            {
                Tie(rule);
            }
        }

        /// <summary>The entity a geometry of a constraint group is tied to, by its dependency; null where it is of none, or that is erased.</summary>
        private DxfItem EntityOf(Node shape)
        {
            DxfItem dependency = shape?.Dependency == null ? null : _file.ObjectItem(shape.Dependency);
            string entity =
                dependency == null
                    ? null
                    : DxfDynamicProperties
                        .Text(DxfDynamicProperties.Section(dependency.Groups, "AcDbAssocDependency"), 330)
                        ?.Trim();
            DxfItem item = string.IsNullOrEmpty(entity) ? null : _file.Database.ItemByHandle(entity);
            return item == null || item.IsRemoved ? null : item;
        }

        private void Refuse(string why)
        {
            if (Refusal == null)
            {
                Refusal =
                    "The constraints of the block "
                    + _block
                    + " hold "
                    + why
                    + ", which the library does not work out.";
            }
        }

        /// <summary>
        /// Reads the nodes of a constraint group. A group of R2010 (AC1024) writes each node as its class (1), its group (330),
        /// its id (90), its flags (70) and the ids of the nodes it is tied to (a count, 90, and as many 90s), then the groups
        /// of its class, up to the next class; one of R2018 (AC1032), as AutoCAD 2021 saved its samples (plugin D27b), lists
        /// the classes and ids of its nodes first (a 1 and a 90 each) and writes each node as its id, the count and the ids it
        /// is tied to, its flags (70) and the same groups of its class, up to the next node's id so followed.
        /// </summary>
        private void ReadGroup(DxfItem group)
        {
            IReadOnlyList<DxfTypedValue> groups = group.Groups;
            int marker = -1;

            for (int i = 0; i < groups.Count && marker < 0; i++)
            {
                if (groups[i].TypeCode == 100 && groups[i].Value?.Trim() == "AcDbAssocAction")
                {
                    marker = i;
                }
            }

            List<DxfTypedValue> head = DxfDynamicProperties.Section(groups, "AcDbAssocAction");
            int first = head.FindIndex(g => g.TypeCode == 1);
            List<double[]> plane = Points(head.GetRange(0, first < 0 ? head.Count : first));

            // The group's work plane: its origin and its axes, the block's own as every sample has it.
            if (
                plane.Count < 3
                || !Same(plane[0], 0, 0)
                || !Same(plane[1], 1, 0)
                || !Same(plane[2], 0, 1)
                || plane[0][2] != 0.0
                || plane[1][2] != 0.0
                || plane[2][2] != 0.0
            )
            {
                Refuse("a group off the block's own plane");
                return;
            }

            var read = new List<KeyValuePair<Node, List<DxfTypedValue>>>();

            if (first > 0 && first + 1 < head.Count && head[first + 1].TypeCode != 330)
            {
                if (!ReadListed(group, head, first, marker + 1, read))
                {
                    Refuse("a node it cannot read");
                    return;
                }
            }

            for (int i = read.Count > 0 ? -1 : first; i >= 0 && i < head.Count; )
            {
                int next = head.FindIndex(i + 1, g => g.TypeCode == 1);
                List<DxfTypedValue> tail = head.GetRange(i + 1, (next < 0 ? head.Count : next) - i - 1);

                if (
                    tail.Count < 4
                    || tail[0].TypeCode != 330
                    || !Whole(tail[1], out int id)
                    || !Whole(tail[3], out int count)
                    || count < 0
                    || tail.Count < 4 + count
                )
                {
                    Refuse("a node it cannot read");
                    return;
                }

                var node = new Node
                {
                    Class = head[i].Value?.Trim() ?? string.Empty,
                    Key = group.Handle + ":" + id.ToString(CultureInfo.InvariantCulture),
                    Group = group,
                    DataAt = marker + 1 + i + 5 + count,
                };

                for (int k = 0; k < count; k++)
                {
                    node.LinkIds.Add(Whole(tail[4 + k], out int link) ? link : int.MinValue);
                }

                _nodes[node.Key] = node;
                read.Add(
                    new KeyValuePair<Node, List<DxfTypedValue>>(node, tail.GetRange(4 + count, tail.Count - 4 - count))
                );
                i = next;
            }

            foreach (KeyValuePair<Node, List<DxfTypedValue>> pair in read)
            {
                Node node = pair.Key;
                List<DxfTypedValue> rest = pair.Value;

                foreach (int link in node.LinkIds)
                {
                    node.Links.Add(
                        _nodes.TryGetValue(
                            group.Handle + ":" + link.ToString(CultureInfo.InvariantCulture),
                            out Node linked
                        )
                            ? linked
                            : null
                    );
                }

                if (node.Class.StartsWith("AcConstrained", StringComparison.Ordinal))
                {
                    Shape(node, rest, group.Handle);
                }
                else
                {
                    _rules.Add(
                        new Rule
                        {
                            Class = node.Class,
                            Links = node.Links,
                            Rest = rest,
                            Group = group.Handle,
                        }
                    );
                }
            }
        }

        /// <summary>
        /// Reads the nodes of a group of R2018: the list of their classes and ids from the place given, then each node in the
        /// list's order, as <see cref="ReadGroup"/> says; false where they cannot be read so. The place of each node's groups
        /// of its class is kept counted in the group's record, from the offset given.
        /// </summary>
        private bool ReadListed(
            DxfItem group,
            List<DxfTypedValue> head,
            int from,
            int offset,
            List<KeyValuePair<Node, List<DxfTypedValue>>> read
        )
        {
            var listed = new List<KeyValuePair<int, string>>();
            int at = from;

            while (
                at + 1 < head.Count
                && head[at].TypeCode == 1
                && head[at + 1].TypeCode == 90
                && Whole(head[at + 1], out int id)
            )
            {
                listed.Add(new KeyValuePair<int, string>(id, head[at].Value?.Trim() ?? string.Empty));
                at += 2;
            }

            for (int k = 0; k < listed.Count; k++)
            {
                if (!Opens(head, at, listed[k].Key, out int count))
                {
                    return false;
                }

                int data = at + 3 + count;
                int end = head.Count;

                if (k + 1 < listed.Count)
                {
                    end = -1;

                    for (int p = data; p < head.Count && end < 0; p++)
                    {
                        if (Opens(head, p, listed[k + 1].Key, out _))
                        {
                            end = p;
                        }
                    }

                    if (end < 0)
                    {
                        return false;
                    }
                }

                var node = new Node
                {
                    Class = listed[k].Value,
                    Key = group.Handle + ":" + listed[k].Key.ToString(CultureInfo.InvariantCulture),
                    Group = group,
                    DataAt = offset + data,
                };

                for (int i = 0; i < count; i++)
                {
                    node.LinkIds.Add(Whole(head[at + 2 + i], out int link) ? link : int.MinValue);
                }

                _nodes[node.Key] = node;
                read.Add(new KeyValuePair<Node, List<DxfTypedValue>>(node, head.GetRange(data, end - data)));
                at = end;
            }

            return listed.Count > 0;
        }

        /// <summary>Whether a node of a group of R2018 opens at a place: its id given (90), a count (90), as many ids (90) and its flags (70).</summary>
        private static bool Opens(List<DxfTypedValue> head, int at, int id, out int count)
        {
            count = 0;

            if (
                at + 1 >= head.Count
                || head[at].TypeCode != 90
                || head[at + 1].TypeCode != 90
                || !Whole(head[at], out int said)
                || said != id
                || !Whole(head[at + 1], out count)
                || count < 0
                || at + 2 + count >= head.Count
            )
            {
                return false;
            }

            for (int i = 0; i < count; i++)
            {
                if (head[at + 2 + i].TypeCode != 90)
                {
                    return false;
                }
            }

            return head[at + 2 + count].TypeCode == 70;
        }

        /// <summary>Reads a node of geometry: its unknowns from where the block has it, or its datum, or its owner and kind of point.</summary>
        private void Shape(Node node, List<DxfTypedValue> rest, string group)
        {
            List<double[]> points = Points(rest);
            List<double> reals = rest.FindAll(g => g.TypeCode == 40)
                .ConvertAll(g => DxfDynamicProperties.Number(g.Value, out double v) ? v : double.NaN);
            node.Dependency = rest.Count > 0 && rest[0].TypeCode == 330 ? rest[0].Value?.Trim() : null;

            switch (node.Class)
            {
                case "AcConstrainedBoundedLine":
                    if (points.Count < 4)
                    {
                        break;
                    }

                    node.Kind = Kind.Line;
                    Unknowns(node, points[2][0], points[2][1], points[3][0], points[3][1]);
                    return;
                case "AcConstrainedArc":
                    if (points.Count < 5 || reals.Count < 1 || !Same(points[1], 0, 0) || points[1][2] == 0.0)
                    {
                        break;
                    }

                    // About (0, 0, -1), as AutoCAD 2021 writes the edge of a polyline of a negative bulge: clockwise from its start.
                    node.Kind = Kind.Arc;
                    node.Clockwise = points[1][2] < 0.0;
                    double[] c = points[0];
                    Unknowns(
                        node,
                        c[0],
                        c[1],
                        reals[0],
                        Math.Atan2(points[3][1] - c[1], points[3][0] - c[0]),
                        Math.Atan2(points[4][1] - c[1], points[4][0] - c[0])
                    );
                    return;
                case "AcConstrainedCircle":
                    if (points.Count < 3 || reals.Count < 1 || !Same(points[1], 0, 0) || points[1][2] <= 0.0)
                    {
                        break;
                    }

                    node.Kind = Kind.Circle;
                    Unknowns(node, points[0][0], points[0][1], reals[0]);
                    return;
                case "AcConstrainedDatumLine":
                    if (points.Count < 2)
                    {
                        break;
                    }

                    node.Kind = Kind.Datum;
                    node.Datum = new[] { points[1][0], points[1][1] };
                    return;
                case "AcConstrained2PointsConstructionLine":
                    // A line of no entity, through its point along its direction, as the Hex Head Bolt's lines through the
                    // centres and the ends of its fillets: two points of it are its unknowns.
                    if (
                        points.Count < 2
                        || node.Dependency != "0"
                        || !(Math.Abs(points[1][0]) + Math.Abs(points[1][1]) > 0.0)
                    )
                    {
                        break;
                    }

                    node.Kind = Kind.Construction;
                    Unknowns(
                        node,
                        points[0][0],
                        points[0][1],
                        points[0][0] + points[1][0],
                        points[0][1] + points[1][1]
                    );
                    return;
                case "AcConstrainedImplicitPoint":
                    if (
                        rest.Count < 5
                        || !Whole(rest[2], out int type)
                        || !Whole(rest[4], out int owner)
                        || !_nodes.TryGetValue(group + ":" + owner.ToString(CultureInfo.InvariantCulture), out Node of)
                    )
                    {
                        break;
                    }

                    node.Kind = Kind.Point;
                    node.PointType = type;
                    node.Owner = of;
                    return;
            }

            Refuse("an " + node.Class);
        }

        /// <summary>
        /// Takes the middle of a block's geometry drawn far from its base point, more than twice its own size off along x
        /// or y, as the point to solve it about, along that axis: features of 0.05 at (18 867, 35 248) lose their digits to the
        /// coordinates, and Newton's method then does not come to rest (a folding door of a real drawing), and one circle of
        /// 0.02 round another at 999 came out 1E-5 off. So near its middle each coordinate taken about the point and back is
        /// the same to the bit; along an axis the block stands near nought of, 0.1 about 30 and back is not.
        /// </summary>
        private void About()
        {
            var low = new[] { double.PositiveInfinity, double.PositiveInfinity };
            var high = new[] { double.NegativeInfinity, double.NegativeInfinity };

            foreach (int unknown in Coordinates())
            {
                int axis = unknown & 1;
                low[axis] = Math.Min(low[axis], _start[unknown >> 1]);
                high[axis] = Math.Max(high[axis], _start[unknown >> 1]);
            }

            double size = Math.Max(high[0] - low[0], high[1] - low[1]);

            for (int axis = 0; axis < 2; axis++)
            {
                double middle = (low[axis] + high[axis]) / 2.0;

                if (Math.Abs(middle) > Math.Max(1.0, 2.0 * size))
                {
                    _about[axis] = Math.Round(middle);
                }
            }
        }

        /// <summary>The unknowns that are coordinates, each as twice its place among the unknowns and its axis, 0 x or 1 y.</summary>
        private IEnumerable<int> Coordinates()
        {
            foreach (Node shape in _shapes)
            {
                int points = shape.Kind == Kind.Line || shape.Kind == Kind.Construction ? 2 : 1;

                for (int k = 0; k < 2 * points; k++)
                {
                    yield return 2 * (shape.At + k) + (k & 1);
                }
            }
        }

        /// <summary>Unknowns as they are about the point the block is solved about.</summary>
        private double[] Local(IEnumerable<double> unknowns)
        {
            double[] x = unknowns.ToArray();

            foreach (int unknown in Coordinates())
            {
                x[unknown >> 1] -= _about[unknown & 1];
            }

            return x;
        }

        /// <summary>Unknowns solved about that point back in the block's own place; those not moved are the block's own to the bit.</summary>
        private double[] Back(double[] solved)
        {
            var x = (double[])solved.Clone();

            foreach (int unknown in Coordinates())
            {
                x[unknown >> 1] += _about[unknown & 1];
            }

            return x;
        }

        private GeoPoint3 Local(GeoPoint3 point) => new GeoPoint3(point.X - _about[0], point.Y - _about[1], point.Z);

        private void Unknowns(Node node, params double[] values)
        {
            node.At = _start.Count;
            _start.AddRange(values);
            _shapes.Add(node);
        }

        /// <summary>
        /// Checks a constraint's ties: the kinds of geometry each class is tied to, as the samples tie them; and, of a
        /// dimensional constraint, its variable (the object of the value dependency, its first 340) and the constraint
        /// parameter of the block's graph that drives it (the object of its second 340), where one does.
        /// </summary>
        private void Tie(Rule rule)
        {
            Node a = rule.Links.Count > 0 ? rule.Links[0] : null;
            Node b = rule.Links.Count > 1 ? rule.Links[1] : null;

            foreach (Node point in rule.Links)
            {
                if (point != null && point.Kind == Kind.Point && !Placed(point))
                {
                    Refuse("a point of an " + point.Owner.Class);
                    return;
                }
            }

            bool ok;

            switch (rule.Class)
            {
                case "AcPointCurveConstraint":
                    ok =
                        Is(a, Kind.Point)
                        && (Is(b, Kind.Line) || Is(b, Kind.Construction) || Is(b, Kind.Arc) || Is(b, Kind.Circle));
                    break;
                case "AcPointCoincidenceConstraint":
                    ok = Is(a, Kind.Point) && Is(b, Kind.Point);
                    break;
                case "AcParallelConstraint":
                case "AcPerpendicularConstraint":
                case "AcColinearConstraint":
                case "AcEqualLengthConstraint":
                    ok = Is(a, Kind.Line) && Is(b, Kind.Line);
                    break;
                case "AcHorizontalConstraint":
                case "AcVerticalConstraint":
                    rule.Datum =
                        rule.Rest.Count > 3
                        && Whole(rule.Rest[3], out int datum)
                        && _nodes.TryGetValue(
                            rule.Group + ":" + datum.ToString(CultureInfo.InvariantCulture),
                            out Node line
                        )
                            ? line
                            : null;
                    ok =
                        (rule.Links.Count == 1 ? Is(a, Kind.Line) : Is(a, Kind.Point) && Is(b, Kind.Point))
                        && rule.Links.Count <= 2
                        && Is(rule.Datum, Kind.Datum);
                    break;
                case "AcEqualRadiusConstraint":
                case "AcConcentricConstraint":
                    ok = (Is(a, Kind.Arc) || Is(a, Kind.Circle)) && (Is(b, Kind.Arc) || Is(b, Kind.Circle));
                    break;
                case "AcMidPointConstraint":
                    ok = Is(a, Kind.Point) && (Is(b, Kind.Line) || Is(b, Kind.Arc));
                    break;
                case "AcCenterPointConstraint":
                    ok = Is(a, Kind.Point) && (Is(b, Kind.Arc) || Is(b, Kind.Circle));
                    break;
                case "AcFixedConstraint":
                    ok =
                        rule.Links.Count > 0 && rule.Links.TrueForAll(n => Is(n, Kind.Point))
                        || rule.Links.Count == 1 && (Is(a, Kind.Line) || Is(a, Kind.Arc) || Is(a, Kind.Circle));
                    break;
                case "AcTangentConstraint":
                    ok =
                        (Is(a, Kind.Line) || Is(a, Kind.Arc) || Is(a, Kind.Circle))
                        && (Is(b, Kind.Line) || Is(b, Kind.Arc) || Is(b, Kind.Circle))
                        && !(Is(a, Kind.Line) && Is(b, Kind.Line));
                    break;
                case "AcDistanceConstraint":
                    // Of two points, of a point and a line, or of two lines, the last two measured straight (280 of 0).
                    ok =
                        (Is(a, Kind.Point) || Is(a, Kind.Line))
                        && (Is(b, Kind.Point) || Is(b, Kind.Line))
                        && Dimensional(rule, true)
                        && (rule.Along == null || Is(a, Kind.Point) && Is(b, Kind.Point));

                    if (ok)
                    {
                        rule.Ends = Ends(a, b);
                    }

                    break;
                case "AcAngleConstraint":
                    ok = Is(a, Kind.Line) && Is(b, Kind.Line) && Dimensional(rule, false);
                    break;
                case "Ac3PointAngleConstraint":
                    ok =
                        rule.Links.Count == 3
                        && rule.Links.TrueForAll(n => Is(n, Kind.Point))
                        && Dimensional(rule, false);
                    break;
                case "AcRadiusDiameterConstraint":
                    ok =
                        rule.Links.Count == 1
                        && (Is(a, Kind.Arc) || Is(a, Kind.Circle))
                        && Dimensional(rule, false)
                        && (Flag(rule, 280) == 0 || Flag(rule, 280) == 1);
                    break;
                default:
                    Refuse("an " + rule.Class);
                    return;
            }

            if (!ok)
            {
                Refuse("an " + rule.Class + " tied to geometry the library does not tie it to");
            }
        }

        /// <summary>
        /// The two points a distance is measured between, in the order it ties them: its own where it ties two; of a point and
        /// a line, the point and its foot on the line; of two lines, the middle of the first and its foot on the second.
        /// </summary>
        private static Node[] Ends(Node a, Node b)
        {
            Node Foot(Node line, Node of) =>
                new Node
                {
                    Kind = Kind.Point,
                    Owner = line,
                    PointType = FootOf,
                    Of = of,
                };

            Node first =
                a.Kind == Kind.Point ? a
                : b.Kind == Kind.Point ? Foot(a, b)
                : new Node
                {
                    Kind = Kind.Point,
                    Owner = a,
                    PointType = 2,
                };
            return new[] { first, b.Kind == Kind.Point ? b : Foot(b, first) };
        }

        /// <summary>Whether a distance is measured to a line, or between two, and so square to it.</summary>
        private static bool ToLine(Rule rule) =>
            rule.Class == "AcDistanceConstraint"
            && (rule.Links[0].Kind == Kind.Line || rule.Links[1].Kind == Kind.Line);

        /// <summary>
        /// Where two points that stand for the two things a distance to a line ties go at a solution, one on each in either
        /// order, as a parameter's or a DIMENSION's: a point goes to its own, a point on a line keeps how far along it stands,
        /// from its start where the line is the first of two and else from the foot of the other.
        /// </summary>
        private static double[][] Shown(Rule rule, double[] one, double[] two, double[] start, double[] x)
        {
            Node a = rule.Links[0],
                b = rule.Links[1];
            double Off(Node link, double[] at) =>
                link.Kind == Kind.Point ? Length(Point(link, start), at) : Math.Abs(Across(link, at, start));
            bool turned = Off(a, one) + Off(b, two) > Off(a, two) + Off(b, one);
            double[] first = turned ? two : one;
            double[] second = turned ? one : two;
            bool swapped = a.Kind != Kind.Point && b.Kind == Kind.Point;
            Node from = swapped ? b : a;
            Node to = swapped ? a : b;
            double[] anchor = swapped ? second : first;
            double[] other = swapped ? first : second;

            double Along(Node line, double[] at, double[] of)
            {
                double[] way = Direction(line, of);
                return Dot(Minus(at, new[] { of[line.At], of[line.At + 1] }), way) / Norm(way);
            }

            double[] At(Node line, double along, double[] of)
            {
                double[] way = Direction(line, of);
                double length = Norm(way);
                return new[] { of[line.At] + way[0] * along / length, of[line.At + 1] + way[1] * along / length };
            }

            double[] moved = from.Kind == Kind.Point ? Point(from, x) : At(from, Along(from, anchor, start), x);
            double offset = Along(to, other, start) - Along(to, anchor, start);
            double[] opposite = At(to, Along(to, moved, x) + offset, x);
            return (turned ^ swapped) ? new[] { opposite, moved } : new[] { moved, opposite };
        }

        /// <summary>
        /// Reads a dimensional constraint's variable and its direction, where it measures along one (a distance of 280 1 along
        /// its point 10, as every sample's measures along x or y); false where the variable cannot be found or the distance is
        /// measured another way.
        /// </summary>
        private bool Dimensional(Rule rule, bool distance)
        {
            List<DxfTypedValue> handles = rule.Rest.FindAll(g => g.TypeCode == 340);

            if (handles.Count < 2)
            {
                return false;
            }

            DxfItem value = _file.ObjectItem(handles[0].Value);
            string held =
                value == null
                    ? null
                    : DxfDynamicProperties
                        .Text(DxfDynamicProperties.Section(value.Groups, "AcDbAssocDependency"), 330)
                        ?.Trim();
            rule.Variable = _variables.Find(v => DxfDatabase.SameHandle(v.Handle, held));

            if (rule.Variable == null || !(rule.Variable.Value is double))
            {
                return false;
            }

            // A distance of 280 0 is measured straight from point to point, along no direction, as AutoCAD writes an aligned one.
            if (distance && Flag(rule, 280) != 0)
            {
                List<double[]> along = Points(rule.Rest);

                if (
                    Flag(rule, 280) != 1
                    || along.Count != 1
                    || Math.Abs(Math.Sqrt(along[0][0] * along[0][0] + along[0][1] * along[0][1]) - 1.0) > 1E-9
                    || along[0][2] != 0.0
                )
                {
                    return false;
                }

                rule.Along = new[] { along[0][0], along[0][1] };
            }

            DxfItem tie = _file.ObjectItem(handles[1].Value);
            string driver =
                tie == null
                    ? null
                    : DxfDynamicProperties
                        .Text(DxfDynamicProperties.Section(tie.Groups, "AcDbAssocDependency"), 330)
                        ?.Trim();

            if (
                driver != null
                && _file.ObjectItem(driver) is DxfItem parameter
                && parameter.Type.StartsWith("BLOCK", StringComparison.Ordinal)
                && parameter.Type.EndsWith("CONSTRAINTPARAMETER", StringComparison.Ordinal)
            )
            {
                rule.Dimension = new Dimension(_rules.IndexOf(rule), rule.Variable.Name);
                _parameters[parameter.Handle] = rule;
            }

            return true;
        }

        private static int Flag(Rule rule, int code) =>
            rule.Rest.Find(g => g.TypeCode == code) is DxfTypedValue g && Whole(g, out int flag) ? flag : -1;

        private static bool Is(Node node, Kind kind) => node != null && node.Kind == kind;

        /// <summary>Whether a point is one the library places: the start (0), the end (1) or the middle (2) of a line or an arc, the centre (3) of an arc or a circle.</summary>
        private static bool Placed(Node point)
        {
            switch (point.Owner.Kind)
            {
                case Kind.Line:
                    return point.PointType >= 0 && point.PointType <= 2;
                case Kind.Arc:
                    return point.PointType >= 0 && point.PointType <= 3;
                case Kind.Circle:
                    return point.PointType == 3;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Whether the constraints fix the distance between two points of a group already, each a kind of point (0 a start, 1 an
        /// end, 2 a middle, 3 a centre) of a node of geometry, along a direction or straight (null):
        /// whether no way to move the geometry that meets them, from where the block has it, changes it.
        /// </summary>
        internal bool Determines(string group, int first, int firstPoint, int second, int secondPoint, double[] along)
        {
            if (
                Refusal != null
                || !_nodes.TryGetValue(group + ":" + first.ToString(CultureInfo.InvariantCulture), out Node from)
                || !_nodes.TryGetValue(group + ":" + second.ToString(CultureInfo.InvariantCulture), out Node to)
            )
            {
                return false;
            }

            var a = new Node { Owner = from, PointType = firstPoint };
            var b = new Node { Owner = to, PointType = secondPoint };

            double[] start = Local(_start);
            Dictionary<string, double> values = Values(
                new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
            );
            List<Func<double[], double>> residuals = Residuals(start, values, values);

            double[] gradient = Gradient(
                along == null
                    ? x => Length(Point(a, x), Point(b, x))
                    : (Func<double[], double>)(x => Dot(Minus(Point(b, x), Point(a, x)), along)),
                start
            );
            return FixedBy(residuals, start, gradient);
        }

        /// <summary>Whether the constraints fix the radius of an arc's or a circle's node already, as <see cref="Determines"/> says of a distance.</summary>
        internal bool DeterminesRadius(string group, int node) =>
            Refusal == null
            && _nodes.TryGetValue(group + ":" + node.ToString(CultureInfo.InvariantCulture), out Node round)
            && Fixes(x => x[round.At + 2]);

        /// <summary>Whether the constraints fix the angle at a point from a second point to a third already, each given as in <see cref="Determines"/>.</summary>
        internal bool DeterminesAngle(
            string group,
            int vertex,
            int vertexPoint,
            int from,
            int fromPoint,
            int to,
            int toPoint
        )
        {
            if (
                Refusal != null
                || !_nodes.TryGetValue(group + ":" + vertex.ToString(CultureInfo.InvariantCulture), out Node at)
                || !_nodes.TryGetValue(group + ":" + from.ToString(CultureInfo.InvariantCulture), out Node first)
                || !_nodes.TryGetValue(group + ":" + to.ToString(CultureInfo.InvariantCulture), out Node second)
            )
            {
                return false;
            }

            var o = new Node { Owner = at, PointType = vertexPoint };
            var a = new Node { Owner = first, PointType = fromPoint };
            var b = new Node { Owner = second, PointType = toPoint };
            return Fixes(x => Angle(o, a, b, x));
        }

        private bool Fixes(Func<double[], double> measure)
        {
            double[] start = Local(_start);
            Dictionary<string, double> values = Values(
                new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
            );
            return FixedBy(Residuals(start, values, values), start, Gradient(measure, start));
        }

        /// <summary>
        /// Whether the equations leave no way to move the unknowns along a gradient. Only the equations joined to the unknowns it
        /// takes, by the unknowns they share, are looked at, as no other changes that: with all of them 200 level lines of a
        /// block took 31 s to be given a length each, and 7 s so.
        /// </summary>
        private static bool FixedBy(List<Func<double[], double>> residuals, double[] x, double[] gradient)
        {
            var rows = new Dictionary<int, double[]>();
            var reached = new List<int>();
            var seen = new HashSet<int>();
            Reach(gradient);

            for (int at = 0; at < reached.Count; at++)
            {
                double[] probe = (double[])x.Clone();
                double h = 1E-5 * Math.Max(1.0, Math.Abs(x[reached[at]]));
                probe[reached[at]] += h;
                double[] up = Evaluate(residuals, probe);
                probe[reached[at]] = x[reached[at]] - h;
                double[] down = Evaluate(residuals, probe);

                for (int i = 0; i < residuals.Count; i++)
                {
                    if (up[i] != down[i] && !rows.ContainsKey(i))
                    {
                        Reach(rows[i] = Gradient(residuals[i], x));
                    }
                }
            }

            List<int> order = rows.Keys.OrderBy(i => i).ToList();
            reached.Sort();
            return order.Count > 0
                && !Decompose(
                        reached.ConvertAll(j => order.ConvertAll(i => rows[i][j]).ToArray()).ToArray(),
                        order.Count
                    )
                    .Frees(reached.ConvertAll(j => gradient[j]).ToArray());

            void Reach(double[] by)
            {
                for (int j = 0; j < by.Length; j++)
                {
                    if (by[j] != 0.0 && seen.Add(j))
                    {
                        reached.Add(j);
                    }
                }
            }
        }

        /// <summary>
        /// Solves the constraints at the values of the variables given, by name (letters of either case the same), the others
        /// at the values the network keeps, those of an expression worked out from it: null where no dimensional constraint
        /// then measures other than at the block's own values, else the geometry solved; the base point of each parameter whose
        /// distance changes, by its variable's name (<paramref name="bases"/>), kept as <see cref="DxfBlockConstraints"/> says.
        /// </summary>
        /// <param name="given">The values of the variables, by name.</param>
        /// <param name="bases">The base points of the constraint parameters in the block, by their variables' names.</param>
        /// <param name="set">The variables set now, by name, the first one's base point kept before the next one's; the others
        /// changed were set before, in an order not known where <paramref name="from"/> is null.</param>
        /// <param name="from">The constraints the geometry is moved from, as AutoCAD 2021 moves it: those of the block, or of
        /// the anonymous block an INSERT places now (<see cref="Copy"/>); null where the values set before are not known.</param>
        /// <param name="own">The variables whose parameters hold the block's own values: see <see cref="Snapped"/>.</param>
        /// <param name="placed">Whether the values are an INSERT's. AutoCAD 2021 kept the parameter's base point there in 500
        /// blocks with hung lines, 86 of which -PARAMETERS on the block itself draws about the other point: see
        /// <c>Gives</c>.</param>
        /// <exception cref="NotSupportedException">Thrown when the constraints hold a node the library does not work out, an
        /// expression it does not evaluate, or cannot be met at the values.</exception>
        internal Solution Solve(
            IDictionary<string, double> given,
            IDictionary<string, GeoPoint3> bases,
            IReadOnlyList<string> set = null,
            DxfBlockConstraints from = null,
            ICollection<string> own = null,
            bool placed = false
        )
        {
            _placed = placed;

            if (Refusal != null)
            {
                throw new NotSupportedException(Refusal);
            }

            set = set ?? new string[0];
            var none = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, double> before = Values(none);
            given = Snapped(Unworked(given), before, own);
            Dictionary<string, double> after = Values(given);
            double[] start = Local(_start);
            bases = bases?.ToDictionary(b => b.Key, b => Local(b.Value), StringComparer.OrdinalIgnoreCase);

            // Where a distance stands at nought the geometry there has lost which way it ran: it is moved from the block's own.
            Dictionary<string, double> moved = from != null && Alike(from) ? from.Values(none) : null;

            if (moved != null && !Nought(moved))
            {
                double[] unmoved = start;
                bool changed = _rules.Exists(rule => Changed(rule, before, after));
                before = moved;
                start = Local(from._start);

                if (_rules.Exists(rule => Changed(rule, before, after)))
                {
                    start = Step(start, before, after, bases, set);
                }

                return changed || start.Zip(unmoved, (p, q) => Math.Abs(p - q)).Any(off => off > Moved)
                    ? new Solution(this, Back(start))
                    : null;
            }

            if (!_rules.Exists(rule => Changed(rule, before, after)))
            {
                return null;
            }

            if (!Together(start, before, after, bases))
            {
                // One value after the other, as AutoCAD 2021 is given them: each keeps its base point where the ones before
                // left it, so that two parameters of one chain from bases at its two ends both move it.
                List<Variable> order = _variables.FindAll(v => given.ContainsKey(v.Name) && !Last(v));
                List<Variable> ending = _variables.FindAll(v => given.ContainsKey(v.Name) && Last(v));
                bool Last(Variable v) => set.Contains(v.Name, StringComparer.OrdinalIgnoreCase);
                double[] Ordered()
                {
                    var so = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                    Dictionary<string, double> was = before;
                    double[] x = start;

                    foreach (Variable variable in order)
                    {
                        so[variable.Name] = given[variable.Name];
                        To(new[] { variable.Name });
                    }

                    // Those set now go at once, as a row sets them.
                    ending.ForEach(v => so[v.Name] = given[v.Name]);
                    To(set);
                    return x;

                    void To(IReadOnlyList<string> now)
                    {
                        Dictionary<string, double> next = Values(so);
                        x = _rules.Exists(r => Changed(r, was, next)) ? Step(x, was, next, bases, now) : x;
                        was = next;
                    }
                }

                double[] solved = Ordered();
                order.Reverse();

                if (
                    order.FindAll(v => !Near(before[v.Name], after[v.Name])).Count > 1
                    && Ordered()
                        .Zip(solved, (p, q) => Math.Abs(p - q))
                        .Any(off => off > 1E-6 * Math.Max(1.0, solved.Max(v => Math.Abs(v))))
                )
                {
                    throw new NotSupportedException(
                        "The values of the parameters of the block "
                            + _block
                            + " place its geometry by the order they were set in, which the library does not know: fix one of its points."
                    );
                }

                return new Solution(this, Back(solved));
            }

            return new Solution(this, Back(Step(start, before, after, bases, set)));
        }

        /// <summary>
        /// The block's geometry moved the least that meets its constraints to the last digit, their values as they are; null
        /// where it meets them already, or they hold what the library does not work out. AutoCAD 2021 took a constraint of any
        /// kind out of the drawing as it read it where the geometry stood 1E-9 off it.
        /// </summary>
        /// <exception cref="NotSupportedException">Thrown when the constraints cannot all be met.</exception>
        internal Solution Settle()
        {
            if (Refusal != null)
            {
                return null;
            }

            double[] start = Local(_start);
            Dictionary<string, double> values = Values(
                new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
            );
            List<Func<double[], double>> residuals = Residuals(start, values, values);
            double[] met = Newton(residuals, start);

            // Points held 1E-7 apart are not met, though Newton's method takes a solution 1E-9 off.
            double near = 1E-10 + 1E-15 * start.Max(v => Math.Abs(v));

            if (met == null || Evaluate(residuals, met).Any(off => Math.Abs(off) > near))
            {
                throw new NotSupportedException(
                    "The constraints of the block " + _block + " cannot all be met as it is drawn."
                );
            }

            var solution = new Solution(this, Back(met));
            return solution.Unknowns.SequenceEqual(_start) ? null : solution;
        }

        /// <summary>The solution that leaves every unknown where the network has it.</summary>
        internal Solution AsDrawn() => new Solution(this, _start.ToArray());

        /// <summary>
        /// The unknowns with the ends of lines a Coincident joins at one place, and every line a Horizontal or a Vertical
        /// holds exactly so, what met one of its ends kept with it. Newton's method stops within its tolerance, 2E-10 off on
        /// a line 142 long or at a corner, and AutoCAD 2021 takes a constraint that is so far off out of the drawing as it
        /// reads it (an audit error in a DWG).
        /// </summary>
        private double[] Squared(double[] solved)
        {
            var x = (double[])solved.Clone();

            // The one of two numbers that moved the less is given to both, so that a fixed point stays where it is.
            double Size(int unknown, int axis) => Math.Max(1.0, Math.Abs(x[unknown] - _about[axis]));
            bool Near(int one, int other, int axis) => Math.Abs(x[one] - x[other]) <= 1E-8 * Size(one, axis);
            double Kept(int one, int other) =>
                Math.Abs(x[one] - _start[one]) <= Math.Abs(x[other] - _start[other]) ? x[one] : x[other];

            foreach (Rule rule in _rules)
            {
                if (rule.Class != "AcPointCoincidenceConstraint")
                {
                    continue;
                }

                Node a = rule.Links[0],
                    b = rule.Links[1];

                if (!End(a) || !End(b))
                {
                    continue;
                }

                for (int axis = 0; axis < 2; axis++)
                {
                    int one = a.Owner.At + 2 * a.PointType + axis,
                        other = b.Owner.At + 2 * b.PointType + axis;

                    if (x[one] != x[other] && Near(one, other, axis))
                    {
                        x[one] = x[other] = Kept(one, other);
                    }
                }
            }

            foreach (Rule rule in _rules)
            {
                if (rule.Class != "AcHorizontalConstraint" && rule.Class != "AcVerticalConstraint")
                {
                    continue;
                }

                // The coordinate the two ends share: y along a datum that runs along x, else x; none along a turned one.
                double[] way = rule.Datum.Datum;
                int axis =
                    way[1] == 0.0 ? 1
                    : way[0] == 0.0 ? 0
                    : -1;

                if (axis < 0)
                {
                    continue;
                }

                // Of a line its two ends; between two points, the two, where each is a number of its own.
                int first = rule.Links.Count == 1 ? rule.Links[0].At + axis : Slot(rule.Links[0], axis),
                    second = rule.Links.Count == 1 ? first + 2 : Slot(rule.Links[1], axis);

                if (first < 0 || second < 0 || x[first] == x[second] || !Near(first, second, axis))
                {
                    continue;
                }

                double one = x[first],
                    other = x[second],
                    kept = Kept(first, second),
                    near = 1E-8 * Size(first, axis);

                foreach (Node shape in _shapes)
                {
                    bool twice = shape.Kind == Kind.Line || shape.Kind == Kind.Construction;

                    for (int at = shape.At + axis; at <= shape.At + axis + (twice ? 2 : 0); at += 2)
                    {
                        if (Math.Abs(x[at] - one) <= near || Math.Abs(x[at] - other) <= near)
                        {
                            x[at] = kept;
                        }
                    }
                }
            }

            return x;

            bool End(Node point) =>
                point.Kind == Kind.Point
                && point.PointType < 2
                && (point.Owner.Kind == Kind.Line || point.Owner.Kind == Kind.Construction);

            // The unknown a point's coordinate is: an end of a line, a centre; -1 of one worked out from others.
            int Slot(Node point, int axis) =>
                End(point) ? point.Owner.At + 2 * point.PointType + axis
                : point.PointType == 3 ? point.Owner.At + axis
                : -1;
        }

        /// <summary>
        /// The values given, one the block's own parameter holds within 1E-10 of its size of the network's taken as the
        /// network's: a parameter that holds 6.0000000001 where its variable holds 6 changes nothing, and nothing is solved
        /// again. A value set is taken as given, however near: AutoCAD 2021 moved a side of 10000 set to 10000.0000009. One
        /// that is the network's at the twelve digits AutoCAD writes is left as given, the geometry held as before.
        /// </summary>
        private static Dictionary<string, double> Snapped(
            Dictionary<string, double> given,
            Dictionary<string, double> network,
            ICollection<string> own
        )
        {
            foreach (string name in given.Keys.Where(name => own?.Contains(name) == true).ToList())
            {
                if (
                    network.TryGetValue(name, out double held)
                    && Math.Abs(given[name] - held) <= 1E-10 * Math.Max(1.0, Math.Abs(held))
                    && !Near(DxfBlockConstraints.Rounded(held), given[name])
                )
                {
                    given[name] = held;
                }
            }

            return given;
        }

        /// <summary>The values given but those of variables an expression works out to the same.</summary>
        private Dictionary<string, double> Unworked(IDictionary<string, double> given)
        {
            var kept = given.ToDictionary(v => v.Key, v => v.Value, StringComparer.OrdinalIgnoreCase);
            _variables.FindAll(v => v.Worked).ForEach(v => kept.Remove(v.Name));
            Dictionary<string, double> values = kept.Count < given.Count ? Values(kept) : null;

            foreach (KeyValuePair<string, double> value in given)
            {
                if (
                    !kept.ContainsKey(value.Key)
                    && !(
                        values.TryGetValue(value.Key, out double worked)
                        && Near(DxfBlockConstraints.Rounded(worked), value.Value)
                    )
                )
                {
                    kept[value.Key] = value.Value;
                }
            }

            return kept;
        }

        /// <summary>Whether the constraints of a block's copy are its own still: the same geometry, constraints, variables and expressions.</summary>
        private bool Alike(DxfBlockConstraints copy) =>
            copy == this
            || (
                copy.Refusal == null
                && copy._start.Count == _start.Count
                && copy._shapes.Select(s => s.Class).SequenceEqual(_shapes.Select(s => s.Class))
                && copy._rules.Select(r => r.Class + " " + r.Variable?.Name)
                    .SequenceEqual(_rules.Select(r => r.Class + " " + r.Variable?.Name))
                && copy._variables.Select(v => v.Name + "=" + (v.Worked ? v.Expression : string.Empty))
                    .SequenceEqual(_variables.Select(v => v.Name + "=" + (v.Worked ? v.Expression : string.Empty)))
            );

        private static bool Changed(Rule rule, Dictionary<string, double> before, Dictionary<string, double> after) =>
            rule.Variable != null && !Near(before[rule.Variable.Name], after[rule.Variable.Name]);

        /// <summary>
        /// Whether the values that change can be set at once: whether what the constraints leave free lets the base points of
        /// their parameters be kept each apart from the others.
        /// </summary>
        private bool Together(
            double[] start,
            Dictionary<string, double> before,
            Dictionary<string, double> after,
            IDictionary<string, GeoPoint3> bases
        )
        {
            if (_rules.Count(rule => Changed(rule, before, after) && Based(rule, bases, out _)) < 2)
            {
                return true;
            }

            var kept = new List<KeyValuePair<double[], double[]>>();
            Decomposition plain = null;

            foreach (Rule rule in _rules)
            {
                if (!Changed(rule, before, after) || !Based(rule, bases, out Node at))
                {
                    continue;
                }

                double[] place = Point(at, start);
                Func<double[], double>[] ways = { x => Point(at, x)[0], x => Point(at, x)[1] };

                if (plain == null)
                {
                    List<Func<double[], double>> residuals = Residuals(start, before, after);
                    plain = Decompose(Jacobian(residuals, start), residuals.Count);
                }

                foreach (Func<double[], double> way in ways)
                {
                    double[] free = plain.Free(Gradient(way, start));
                    double size = Norms(free);

                    if (!(size > 1E-6))
                    {
                        continue;
                    }

                    foreach (KeyValuePair<double[], double[]> other in kept)
                    {
                        double part = 0.0;

                        for (int j = 0; j < free.Length; j++)
                        {
                            part += free[j] * other.Value[j];
                        }

                        // Two parameters from the one base point keep it alike.
                        if (Math.Abs(part) > 1E-6 * size * Norms(other.Value) && Length(place, other.Key) > Moved)
                        {
                            return false;
                        }
                    }

                    kept.Add(new KeyValuePair<double[], double[]>(place, free));
                }
            }

            return true;
        }

        private static double Norms(double[] vector)
        {
            double sum = 0.0;
            Array.ForEach(vector, v => sum += v * v);
            return Math.Sqrt(sum);
        }

        /// <summary>The point of a distance's two that is its parameter's base point, where the block has one of its name.</summary>
        private bool Based(Rule rule, IDictionary<string, GeoPoint3> bases, out Node at)
        {
            at = null;

            if (
                rule.Dimension == null
                || rule.Class != "AcDistanceConstraint"
                || bases == null
                || !bases.TryGetValue(rule.Variable.Name, out GeoPoint3 basePoint)
            )
            {
                return false;
            }

            double[] own = Local(_start);
            double Off(Node link)
            {
                if (link.Kind != Kind.Point)
                {
                    return Math.Abs(Across(link, new[] { basePoint.X, basePoint.Y }, own));
                }

                double[] p = Point(link, own);
                return Math.Abs(p[0] - basePoint.X) + Math.Abs(p[1] - basePoint.Y);
            }

            at = Off(rule.Links[0]) <= Off(rule.Links[1]) ? rule.Ends[0] : rule.Ends[1];

            if (at == rule.Ends[0] && !_placed && Gives(rule, own))
            {
                at = rule.Ends[1];
            }

            return true;
        }

        // Whether a distance between two points level or one above the other has AutoCAD 2021 move the first of them and keep
        // the other. Asked only where the block itself is edited (-PARAMETERS): on an INSERT it keeps the parameter's base
        // point. There it does so in three cases, at a corner a hung line is at.
        // Where the point is of the side that runs across the distance and the hung line goes on from the corner the same way,
        // the first point right of the other or above it: of 450 and 200 boxes it did whatever else held them, a Fix of the
        // bottom or a second distance too.
        // Where the hung line is a polyline that goes on from a side LINE across the distance, both points being of such sides
        // and nothing hung that way at the other: whichever point is first, with one distance and nothing fixed. A box 100 by
        // 50 drawn from its bottom left, measured along the bottom from the left, a polyline hung down from that corner, set
        // 60: the left side went to 40.
        // Where the point is of the hung line, the first right of the other or above it, and only as the only distance with
        // nothing fixed: of a box 40 by 80, its right side measured from a top corner a line hung there was picked by, set
        // 104, the top went up to 104; picked by the side's own end, the line drawn after the distance, the bottom went down
        // to -24. A hung line starting at the other point too changes nothing: of 89 boxes 100 by 50 measured from right to
        // left from a hung line's point, AutoCAD 2021 kept the other point every time.
        // A point measured to a line, and two points neither level nor upright, it took as any other distance.
        private bool Gives(Rule rule, double[] start)
        {
            Node taken = rule.Ends[0],
                other = rule.Ends[1];

            if (
                other == null
                || ToLine(rule)
                || taken?.Kind != Kind.Point
                || other.Kind != Kind.Point
                || taken.Owner.Kind != Kind.Line
                || other.Owner.Kind != Kind.Line
            )
            {
                return false;
            }

            double[] at = Point(taken, start),
                to = Point(other, start);
            double[] apart = Minus(at, to);
            bool level = Math.Abs(apart[1]) <= Moved;

            if (!level && Math.Abs(apart[0]) > Moved)
            {
                return false;
            }

            int along = level ? 0 : 1;
            HashSet<Node> loose = Loosely();
            List<Node> here = _shapes.FindAll(line => line.Kind == Kind.Line && Ends(line, at));

            if (here.Count(loose.Contains) != 1)
            {
                return false;
            }

            Node hung = here.Find(loose.Contains);
            bool alone = !_rules.Exists(r =>
                r.Class == "AcFixedConstraint" || r.Class == "AcDistanceConstraint" && r.Variable != rule.Variable
            );

            if (
                alone
                && IsSegment(hung)
                && Across(hung)
                && Side(taken.Owner)
                && Side(other.Owner)
                && Dot(Away(hung), Away(taken.Owner)) < 0.0
                && !_shapes.Exists(line =>
                    line.Kind == Kind.Line && loose.Contains(line) && Across(line) && Ends(line, to)
                )
            )
            {
                return true;
            }

            if (apart[along] <= Moved)
            {
                return false;
            }

            if (!loose.Contains(taken.Owner))
            {
                // Of an upright distance, a polyline that goes on level from the corner does it whichever side the point is
                // of: of a box 100 by 50, its height measured down from the top right corner a level polyline goes on from,
                // set 30, AutoCAD 2021 took the top down to 30.
                bool polyline = !level && IsSegment(hung) && !Across(taken.Owner) && Across(hung);

                // But where a line hung at the other point runs on along the distance, AutoCAD 2021 lengthened that one too.
                if (
                    polyline
                    && _shapes.Find(line =>
                        line.Kind == Kind.Line && loose.Contains(line) && !Across(line) && Ends(line, to)
                    )
                        is Node along2
                )
                {
                    throw Undecided(along2);
                }

                return polyline || Across(taken.Owner) && Across(hung);
            }

            // At a corner of two lines of the geometry, one hung line besides. Of a polyline segment with other hung lines in
            // the block, AutoCAD 2021 kept it (a case of 500 more), but where each of them hangs from one of the two points
            // measured, and from nothing else: 42 boxes of polylines hung so, AutoCAD moved the point taken first.
            return alone
                && !(IsSegment(taken.Owner) && loose.Count > 1 && !HungFromMeasured())
                && here.Count(line => !loose.Contains(line)) >= 2;

            bool Ends(Node line, double[] point) =>
                Length(Place(line, 0, start), point) <= Moved || Length(Place(line, 1, start), point) <= Moved;

            bool Across(Node line) => Math.Abs(Place(line, 1, start)[along] - Place(line, 0, start)[along]) <= Moved;

            // A LINE of the geometry, no segment of a polyline, that runs across the distance.
            bool Side(Node line) => !loose.Contains(line) && !IsSegment(line) && Across(line);

            // The way a line goes from the point taken first.
            double[] Away(Node line) =>
                Minus(Place(line, Length(Place(line, 0, start), at) <= Moved ? 1 : 0, start), at);

            // Whether every hung chain or loop meets the geometry at one point only, one of the two measured.
            bool HungFromMeasured()
            {
                List<Node> left = _shapes.FindAll(loose.Contains);

                while (left.Count > 0)
                {
                    var chain = new List<Node> { left[0] };
                    left.RemoveAt(0);

                    for (int i = 0; i < chain.Count; i++)
                    {
                        Node one = chain[i];
                        List<Node> met = left.FindAll(next =>
                            Ends(next, Place(one, 0, start)) || Ends(next, Place(one, 1, start))
                        );
                        chain.AddRange(met);
                        left.RemoveAll(met.Contains);
                    }

                    List<double[]> held = chain
                        .SelectMany(line => new[] { Place(line, 0, start), Place(line, 1, start) })
                        .Where(point =>
                            _shapes.Exists(line => line.Kind == Kind.Line && !loose.Contains(line) && Ends(line, point))
                        )
                        .ToList();

                    if (
                        held.Count == 0
                        || !held.TrueForAll(point => Length(point, held[0]) <= Moved)
                        || Length(held[0], at) > Moved && Length(held[0], to) > Moved
                    )
                    {
                        return false;
                    }
                }

                return true;
            }
        }

        /// <summary>
        /// The distances that change and have a base point, in the order AutoCAD 2021 kept their base points: those set, as they
        /// were set, a row's or a label's by its columns, then those an expression works out, the leftmost base point first and
        /// the lowest of two as far left (review of cp1: 48 of 48 boxes of a Width and a Height, whatever the order they were
        /// made, named or drawn in).
        /// </summary>
        private List<Rule> Based(
            double[] start,
            Dictionary<string, double> before,
            Dictionary<string, double> after,
            IDictionary<string, GeoPoint3> bases,
            IReadOnlyList<string> set
        )
        {
            int Place(Rule rule)
            {
                int at = set.ToList()
                    .FindIndex(n => string.Equals(n, rule.Variable.Name, StringComparison.OrdinalIgnoreCase));
                return at < 0 ? int.MaxValue : at;
            }

            double Along(Rule rule, int axis) =>
                Based(rule, bases, out Node at) ? Math.Round(Point(at, start)[axis], 6) : 0.0;

            return _rules
                .FindAll(rule => Changed(rule, before, after) && Based(rule, bases, out _))
                .OrderBy(Place)
                .ThenBy(rule => Along(rule, 0))
                .ThenBy(rule => Along(rule, 1))
                .ThenBy(rule => _rules.IndexOf(rule))
                .ToList();
        }

        /// <summary>
        /// What an angular parameter keeps of the geometry of its constraint: one arm, the first or the second, whole; the other
        /// line's end at the vertex, or the vertex; and the other's length. AutoCAD 2021 set the angle of two lines of 100 and 99
        /// by turning the second about their common end, its length kept.
        /// </summary>
        private static List<Func<double[], double>> Arm(Rule rule, double[] start, bool second)
        {
            var held = new List<Func<double[], double>>();

            void Keep(int unknown) => held.Add(x => x[unknown] - start[unknown]);

            if (rule.Class == "Ac3PointAngleConstraint")
            {
                Node vertex = rule.Links[0];
                double[] o = Point(vertex, start);
                Node still = rule.Links[second ? 2 : 1],
                    turning = rule.Links[second ? 1 : 2];
                double length = Length(o, Point(turning, start));
                held.Add(x => Point(vertex, x)[0] - o[0]);
                held.Add(x => Point(vertex, x)[1] - o[1]);
                held.Add(x => Point(still, x)[0] - Point(still, start)[0]);
                held.Add(x => Point(still, x)[1] - Point(still, start)[1]);
                held.Add(x => Length(Point(vertex, x), Point(turning, x)) - length);

                if (turning.Owner.Kind == Kind.Arc)
                {
                    Keep(turning.Owner.At + 2);
                }

                return held;
            }

            Node fixedLine = rule.Links[second ? 1 : 0],
                moved = rule.Links[second ? 0 : 1];

            for (int k = 0; k < 4; k++)
            {
                Keep(fixedLine.At + k);
            }

            int near = moved.At + (Far(rule, moved, start) == 0 ? 2 : 0);
            double[] direction = Direction(moved, start);
            double size = Norm(direction);
            double[] corner = Crossing(rule, start);
            double[] end = { start[near], start[near + 1] };

            if (Length(end, corner) <= Moved)
            {
                Keep(near);
                Keep(near + 1);
            }
            else
            {
                // Lines that do not end at the vertex are turned about it, each end as far from it on the same side: AutoCAD
                // 2021 took a line from (20, 10) to (60, 30) at 90 degrees from (0, 22.361) up.
                double along = Dot(Minus(end, corner), direction) / size;

                for (int k = 0; k < 2; k++)
                {
                    int axis = k;
                    held.Add(x =>
                        x[near + axis] - corner[axis] - along * Direction(moved, x)[axis] / Norm(Direction(moved, x))
                    );
                }
            }

            held.Add(x => Norm(Direction(moved, x)) - size);
            return held;
        }

        /// <summary>Whether the base point of an angle stands on the second of its two arms, as the block itself is drawn.</summary>
        private bool Second(Rule rule, GeoPoint3 basePoint)
        {
            double[] at = { basePoint.X, basePoint.Y };
            double[] start = Local(_start);

            if (rule.Class != "Ac3PointAngleConstraint")
            {
                return Math.Abs(Across(rule.Links[1], at, start)) < Math.Abs(Across(rule.Links[0], at, start));
            }

            double[] o = Point(rule.Links[0], start);
            return Cosine(Minus(at, o), Minus(Point(rule.Links[2], start), o))
                > Cosine(Minus(at, o), Minus(Point(rule.Links[1], start), o));
        }

        /// <summary>The end (0 the start, 1 the end) of a line of an angle farther from where the two cross.</summary>
        private static int Far(Rule rule, Node line, double[] start)
        {
            double[] corner = Crossing(rule, start);
            return
                Length(corner, new[] { start[line.At], start[line.At + 1] })
                <= Length(corner, new[] { start[line.At + 2], start[line.At + 3] })
                ? 1
                : 0;
        }

        /// <summary>The far end of the first or the second arm of an angle.</summary>
        private static double[] Tip(Rule rule, bool second, double[] start)
        {
            if (rule.Class == "Ac3PointAngleConstraint")
            {
                return Point(rule.Links[second ? 2 : 1], start);
            }

            Node line = rule.Links[second ? 1 : 0];
            int far = line.At + 2 * Far(rule, line, start);
            return new[] { start[far], start[far + 1] };
        }

        /// <summary>An angle that changes: which of its arms its base point is on, and what stands about it.</summary>
        private sealed class Elbow
        {
            internal Rule Rule;

            /// <summary>Whether the second arm stands first, the first arm turned about the vertex, and not the other way round.</summary>
            internal bool Second;

            /// <summary>Whether another parameter's base point holds the far end of the arm the base point is not on.</summary>
            internal bool Held;

            /// <summary>Whether another line ends at the far end of an arm, so that what turns carries more than the arm.</summary>
            internal bool Linked;

            /// <summary>
            /// Whether either arm may stand: other parameters' base points hold both, or a distance from the vertex was set
            /// to other than the block's own. AutoCAD 2021 then turned the one or the other, by no rule its answers show.
            /// </summary>
            internal bool Either;

            /// <summary>Whether a distance from the vertex along the arm the base point is not on holds the vertex.</summary>
            internal bool Pinned;
        }

        /// <summary>
        /// The angles that change. AutoCAD 2021 kept the arm of the base point and turned the other, but turned the first where
        /// another parameter has its base point at the other's far end, or where any distance of the block, of a line apart too,
        /// is at other than the block's own value, unless a base point holds the first's far end (review of cp1).
        /// </summary>
        private List<Elbow> Elbows(
            double[] start,
            Dictionary<string, double> before,
            Dictionary<string, double> after,
            IDictionary<string, GeoPoint3> bases
        )
        {
            var elbows = new List<Elbow>();
            bool other = _rules.Exists(r =>
                r.Class == "AcDistanceConstraint"
                && r.Variable?.Value is double value
                && !Near(value, after[r.Variable.Name])
            );

            foreach (Rule rule in _rules)
            {
                if (!Turned(rule, before, after, bases, out GeoPoint3 basePoint))
                {
                    continue;
                }

                bool second = Second(rule, basePoint);
                double[] vertex =
                    rule.Class == "Ac3PointAngleConstraint" ? Point(rule.Links[0], start) : Crossing(rule, start);
                bool held = Holds(Tip(rule, !second, start)) || other && !Holds(Tip(rule, second, start));
                elbows.Add(
                    new Elbow
                    {
                        Rule = rule,
                        Second = second != held,
                        Held = held,
                        Linked =
                            _shapes.FindAll(shape => Ends(shape, Tip(rule, false, start), Tip(rule, true, start))).Count
                            > 2,
                        Either =
                            held && Holds(Tip(rule, second, start))
                            || _rules.Exists(r =>
                                Based(r, bases, out Node at)
                                && Length(Point(at, start), vertex) <= Moved
                                && !Near(r.Variable.Value is double own ? own : 0.0, after[r.Variable.Name])
                            ),
                        Pinned = _rules.Exists(r =>
                            Based(r, bases, out Node at)
                            && Length(Point(at, start), vertex) <= Moved
                            && r.Links.Exists(end => Length(Point(end, start), Tip(rule, !second, start)) <= Moved)
                        ),
                    }
                );

                bool Holds(double[] tip) =>
                    _rules.Exists(r =>
                        Based(r, bases, out Node own)
                            ? Length(Point(own, start), tip) <= Moved
                            : r != rule
                                && IsAngle(r)
                                && r.Variable != null
                                && bases.TryGetValue(r.Variable.Name, out GeoPoint3 its)
                                && Length(Tip(r, Second(r, its), start), tip) <= Moved
                    );
            }

            return elbows;

            bool Ends(Node shape, params double[][] tips) =>
                (shape.Kind == Kind.Line || shape.Kind == Kind.Arc)
                && Array.Exists(tips, tip =>
                    Length(Place(shape, 0, start), tip) <= Moved || Length(Place(shape, 1, start), tip) <= Moved
                );
        }

        /// <summary>Whether a rule is an angle that changes, of a parameter with a base point.</summary>
        private static bool Turned(
            Rule rule,
            Dictionary<string, double> before,
            Dictionary<string, double> after,
            IDictionary<string, GeoPoint3> bases,
            out GeoPoint3 basePoint
        )
        {
            basePoint = default(GeoPoint3);
            return Changed(rule, before, after)
                && IsAngle(rule)
                && bases != null
                && bases.TryGetValue(rule.Variable.Name, out basePoint);
        }

        private static bool Apart(double[] a, double[] b) => a.Where((v, j) => Math.Abs(v - b[j]) > Moved).Any();

        private static bool IsAngle(Rule rule) =>
            rule.Class == "AcAngleConstraint" || rule.Class == "Ac3PointAngleConstraint";

        /// <summary>The far end of the base point's arm and the lengths of both, kept, the vertex free to move.</summary>
        private static IEnumerable<Func<double[], double>> Lengths(Elbow turn, double[] start)
        {
            bool second = turn.Second != turn.Held;
            double[] tip = Tip(turn.Rule, second, start);
            return new Func<double[], double>[]
            {
                x => Tip(turn.Rule, second, x)[0] - tip[0],
                x => Tip(turn.Rule, second, x)[1] - tip[1],
            }.Concat(Lengths(turn.Rule, start));
        }

        /// <summary>From the vertex of an angle to the far end of the first or the second of its arms.</summary>
        private static double[] Way(Rule rule, bool second, double[] x) =>
            rule.Class == "Ac3PointAngleConstraint"
                ? Minus(Point(rule.Links[second ? 2 : 1], x), Point(rule.Links[0], x))
                : Direction(rule.Links[second ? 1 : 0], x);

        /// <summary>The lengths of the two arms of an angle, kept.</summary>
        private static IEnumerable<Func<double[], double>> Lengths(Rule rule, double[] start)
        {
            bool points = rule.Class == "Ac3PointAngleConstraint";

            foreach (Node arm in rule.Links.Skip(points ? 1 : 0))
            {
                Func<double[], double> length = points
                    ? x => Length(Point(rule.Links[0], x), Point(arm, x))
                    : (Func<double[], double>)(x => Norm(Direction(arm, x)));
                double own = length(start);
                yield return x => length(x) - own;
            }
        }

        /// <summary>
        /// Refuses to set anew an angle of a triangle that has a right angle: AutoCAD 2021, a corner typed to 90 and then
        /// to 75, moved the other end of the other arm from where it moves it after 89 or 91, and one typed to 60, which
        /// leaves the third side square to an arm, and then to 75 kept that side's direction.
        /// </summary>
        /// <exception cref="NotSupportedException">Thrown when an angle changes between two arms a third line joins, one of the corners square.</exception>
        private void RefuseSquare(Dictionary<string, double> before, Dictionary<string, double> after)
        {
            double[] start = Local(_start);

            // Whether a line joins the two arms of an angle, as the third side of a triangle does, and one of the three
            // corners stands square.
            bool Square(Rule angle)
            {
                if (angle.Links[0].Kind != Kind.Line || angle.Links[1].Kind != Kind.Line)
                {
                    return false;
                }

                bool Meet(Node one, Node two) =>
                    new[] { 0, 1 }.Any(a =>
                        new[] { 0, 1 }.Any(b => Length(Place(one, a, start), Place(two, b, start)) <= Moved)
                    );
                bool Right(Node one, Node two) =>
                    Math.Abs(Dot(Chord(one, start), Chord(two, start)))
                    <= 1E-6 * Norm(Chord(one, start)) * Norm(Chord(two, start));

                Node first = angle.Links[0],
                    second = angle.Links[1];
                return _shapes.Exists(third =>
                    third.Kind == Kind.Line
                    && third != first
                    && third != second
                    && Meet(third, first)
                    && Meet(third, second)
                    && (Right(first, second) || Right(first, third) || Right(second, third))
                );
            }

            if (_rules.Exists(r => IsAngle(r) && Changed(r, before, after) && Square(r)))
            {
                throw new NotSupportedException(
                    "An angle of the block "
                        + _block
                        + " stands in a triangle with a right angle, from where AutoCAD 2021 does not set it as the library would."
                );
            }
        }

        /// <summary>
        /// Refuses a solution that turns the arm an angle was picked from first, where AutoCAD 2021 was measured to do
        /// otherwise. With the slanted side of a triangle picked first, one drawn at the block's origin turned about its
        /// corner as the library turns it, the same one drawn at (-1000, 0) about its apex, and lines that only hang from
        /// it turned with the side though nothing holds them to it. With the level side picked first it did neither.
        /// </summary>
        /// <exception cref="NotSupportedException">
        /// Thrown when the first arm turns and the box about the two arms does not reach the block's origin, or a line
        /// that only hangs from it keeps its direction.
        /// </exception>
        private void RefuseFirstArm(
            double[] start,
            double[] solved,
            Dictionary<string, double> before,
            Dictionary<string, double> after
        )
        {
            double Turned(double[] from, double[] to) => Math.Atan2(from[0] * to[1] - from[1] * to[0], Dot(from, to));

            List<Rule> set = _rules.FindAll(r => IsAngle(r) && Changed(r, before, after));

            if (set.Count > 0)
            {
                RefuseHungAtArm(set, start, solved);
            }

            foreach (Rule rule in set)
            {
                Node first = rule.Links[0];
                double turned =
                    first.Kind == Kind.Line
                        ? Turned(Chord(first, start), Chord(first, solved))
                        : Turned(
                            Minus(Point(rule.Links[1], start), Point(first, start)),
                            Minus(Point(rule.Links[1], solved), Point(first, solved))
                        );

                if (Math.Abs(turned) <= 1E-6)
                {
                    continue;
                }

                if (Away(rule, start))
                {
                    throw new NotSupportedException(
                        "An angle of the block "
                            + _block
                            + " turns its first arm away from the block's origin, where AutoCAD 2021 does not turn it as the"
                            + " library would."
                    );
                }

                HashSet<Node> loose = Loosely();

                // An arm of an angle is no line that only hangs, whatever else holds it.
                bool Arm(Node line) =>
                    _rules.Exists(r => IsAngle(r) && r.Links.Exists(link => link == line || link?.Owner == line));

                foreach (
                    Node hung in _shapes.FindAll(line => line.Kind == Kind.Line && loose.Contains(line) && !Arm(line))
                )
                {
                    // One of its ends is on a line held and the other on none, as neither end of a triangle's third side is.
                    bool On(int one) =>
                        _shapes.Exists(line =>
                            line.Kind == Kind.Line
                            && (!loose.Contains(line) || Arm(line))
                            && new[] { 0, 1 }.Any(two =>
                                Length(Place(hung, one, start), Place(line, two, start)) <= Moved
                            )
                        );
                    bool goes = On(0) != On(1);

                    if (
                        goes
                        && !_rules.Exists(r => Directs(r) && r.Links.Contains(hung))
                        && Math.Abs(Math.IEEERemainder(Turned(Chord(hung, start), Chord(hung, solved)) - turned, Turn))
                            > 1E-6
                    )
                    {
                        throw Undecided(hung);
                    }
                }
            }
        }

        /// <summary>
        /// Refuses the places of a distance that takes geometry which only hangs from the constrained,
        /// where AutoCAD 2021 was measured to draw otherwise. The middle of a free line held in its way,
        /// whose ends no distance takes, and moved along itself: AutoCAD stretched the line and left one
        /// end, by no rule. The middle of a line and an end of one as long as it (GCEQUAL): AutoCAD moved
        /// the point taken first too. With another distance in the block, the end of a collinear line
        /// running on outward from the points measured: of a box 100 by 40 with a line 45 long going on
        /// below its right side, set 50 high and then wide, AutoCAD made the line 35. An end of a line hung
        /// in its way whose other end is fixed: AutoCAD moved the end across. An end of the lines that go
        /// from corner to corner along a side a second time: AutoCAD moved the other corner. A line a
        /// distance from a line to its end would turn end for end: AutoCAD kept its way and moved the
        /// chain. And, with one distance, a slanting line in one with another (collinear) running on from a
        /// corner of several lines past the end that stays: of a triangle turned so, a distance set 39.96,
        /// AutoCAD stretched its first line by what the other end moved.
        /// </summary>
        /// <exception cref="NotSupportedException">Thrown when the value set stands in one of those places.</exception>
        private void RefuseHung(double[] start, double[] solved)
        {
            if (!Apart(start, solved))
            {
                return;
            }

            List<Rule> distances = _rules.FindAll(r => r.Class == "AcDistanceConstraint");
            HashSet<Node> loose = Loosely();
            bool Directed(Node line) => _rules.Exists(r => Directs(r) && r.Links.Contains(line));

            // Whether two lines lie on one straight line as the block is drawn.
            bool InOne(Node one, Node other) =>
                Across(one, Place(other, 0, start), start) <= Moved
                && Across(one, Place(other, 1, start), start) <= Moved;

            foreach (Rule rule in distances)
            {
                for (int side = 0; side < 2; side++)
                {
                    Node taken = rule.Links[side];
                    Node second = rule.Links[1 - side];
                    Node line = taken?.Kind == Kind.Point ? taken.Owner : null;

                    if (line?.Kind != Kind.Line)
                    {
                        continue;
                    }

                    if (taken.PointType == 2)
                    {
                        double[] way = Chord(line, start);
                        double[] moved = Minus(Point(taken, solved), Point(taken, start));
                        Node other = second?.Kind == Kind.Point && second.PointType < 2 ? second.Owner : null;

                        if (
                            FreeEnd(line, 0)
                                && FreeEnd(line, 1)
                                && !distances.Exists(r =>
                                    r.Links.Exists(n => n?.Kind == Kind.Point && n.Owner == line && n.PointType < 2)
                                )
                                && Directed(line)
                                && Math.Abs(Dot(moved, way)) > Moved * Norm(way)
                            || other != null && other != line && AsLong(line, other)
                        )
                        {
                            throw Undecided(line);
                        }
                    }
                    else if (taken.PointType < 2)
                    {
                        if (
                            distances.Count > 1
                                && (loose.Contains(line) || FreeEnd(line, 1 - taken.PointType))
                                && _rules.Exists(r => r.Class == "AcColinearConstraint" && r.Links.Contains(line))
                                && RunsOn(rule, side)
                            || Directed(line) && FixedAt(line, 1 - taken.PointType) && Slants(rule, line)
                            || Doubles(rule, side)
                        )
                        {
                            throw Undecided(line);
                        }
                    }
                }
            }

            // A line turned end for end by a distance from a line to its end: AutoCAD 2021 kept its way and moved the chain.
            if (
                _shapes.Find(line =>
                    line.Kind == Kind.Line
                    && distances.Exists(r => ToLine(r) && r.Links.Exists(n => n?.Kind == Kind.Point && n.Owner == line))
                    && Math.Abs(Sine(Chord(line, start), Chord(line, solved))) <= 1E-6
                    && Dot(Chord(line, start), Chord(line, solved)) < 0.0
                )
                is Node turned
            )
            {
                throw Undecided(turned);
            }

            // A chain running on from a corner of several lines, in one with a line, past the end of the one slanting distance
            // that stays: of a triangle turned so, AutoCAD stretched its first line by what the other end moved.
            if (
                distances.Count == 1
                && !_rules.Exists(r =>
                    (r.Class == "AcHorizontalConstraint" || r.Class == "AcVerticalConstraint") && r.Links.Count == 1
                )
                && _shapes.Find(line => line.Kind == Kind.Line && ChainOn(distances[0], line)) is Node chain
            )
            {
                throw Undecided(chain);
            }

            // Whether Equal ties the two lines, or one of them and a line in one with the other.
            bool AsLong(Node one, Node other) =>
                _rules.Exists(r =>
                    r.Class == "AcEqualLengthConstraint"
                    && r.Links.Contains(other)
                    && r.Links.Exists(n => n != other && n.Kind == Kind.Line && (n == one || InOne(n, one)))
                );

            // The ends of other lines that stand at the end of a line, as the block is drawn.
            List<KeyValuePair<Node, int>> At(Node line, int end) =>
                _shapes
                    .Where(other => other != line && other.Kind == Kind.Line)
                    .SelectMany(other => new[] { 0, 1 }.Select(two => new KeyValuePair<Node, int>(other, two)))
                    .Where(met => Length(Place(met.Key, met.Value, start), Place(line, end, start)) <= Moved)
                    .ToList();

            bool ChainOn(Rule rule, Node line)
            {
                bool first = Length(Point(rule.Ends[0], solved), Point(rule.Ends[0], start)) > Moved;

                if (
                    first == Length(Point(rule.Ends[1], solved), Point(rule.Ends[1], start)) > Moved
                    || rule.Links.Exists(link => link?.Owner == line || link == line)
                    || !_rules.Exists(r => r.Class == "AcColinearConstraint" && r.Links.Contains(line))
                )
                {
                    return false;
                }

                // The way from the end of the distance that moves to the one that stays.
                double[] outward = Minus(
                    Point(rule.Ends[first ? 1 : 0], start),
                    Point(rule.Ends[first ? 0 : 1], start)
                );

                return new[] { 0, 1 }.Any(end =>
                {
                    double[] on = Minus(Place(line, 1 - end, start), Place(line, end, start));
                    List<KeyValuePair<Node, int>> next = At(line, 1 - end);

                    return Math.Min(Math.Abs(on[0]), Math.Abs(on[1])) > 1E-3 * Norm(on)
                        && Math.Abs(Sine(on, outward)) <= 1E-6
                        && Dot(on, outward) > 0.0
                        && At(line, end).Count >= 3
                        && next.Count == 1
                        && At(next[0].Key, 1 - next[0].Value).Count == 1;
                });
            }

            bool FixedAt(Node line, int end) =>
                _rules.Exists(r =>
                    r.Class == "AcFixedConstraint"
                    && r.Links.Exists(n => n?.Kind == Kind.Point && n.Owner == line && n.PointType == end)
                );

            // Whether the line stands neither along the distance nor square to it.
            bool Slants(Rule rule, Node line)
            {
                double[] way = rule.Along ?? Minus(Point(rule.Ends[0], start), Point(rule.Ends[1], start));
                double[] chord = Chord(line, start);

                return Norm(way) > Moved
                    && Norm(chord) > Moved
                    && Math.Abs(Sine(chord, way)) is double sine
                    && sine > 1E-6
                    && sine < 1.0 - 1E-9;
            }

            // Whether the line runs along the distance from the end taken, away from the other point of it.
            bool RunsOn(Rule rule, int side)
            {
                Node taken = rule.Links[side];
                double[] at = Point(taken, start);
                double[] apart = Minus(Point(rule.Ends[side], start), Point(rule.Ends[1 - side], start));
                double[] way = rule.Along ?? apart;
                double[] on = Minus(Place(taken.Owner, 1 - taken.PointType, start), at);

                return Norm(way) > Moved
                    && Norm(on) > Moved
                    && Math.Abs(Sine(on, way)) <= 1E-6
                    && Dot(on, way) * Dot(apart, way) > 0.0;
            }

            // Whether the end taken is where a side ends that other lines go along from its one corner to its other.
            bool Doubles(Rule rule, int side)
            {
                Node taken = rule.Links[side];
                Node piece = taken.Owner;
                double[] at = Point(taken, start);
                double[] other = Point(rule.Ends[1 - side], start);

                return _shapes.Exists(whole =>
                {
                    if (
                        whole == piece
                        || whole.Kind != Kind.Line
                        || !InOne(whole, piece)
                        || Across(whole, other, start) <= Moved
                    )
                    {
                        return false;
                    }

                    double[] from = Place(whole, 0, start);
                    double[] chord = Chord(whole, start);
                    double square = Dot(chord, chord);

                    // How far along the side a point of its straight line stands, from 0 at its start to 1 at its end.
                    double Along(double[] point) => Dot(Minus(point, from), chord) / square;

                    List<Node> pieces = _shapes.FindAll(part =>
                        part != whole
                        && part.Kind == Kind.Line
                        && InOne(whole, part)
                        && Along(Place(part, 0, start)) is double a
                        && Along(Place(part, 1, start)) is double b
                        && Math.Min(a, b) > -1E-9
                        && Math.Max(a, b) < 1.0 + 1E-9
                    );

                    // Two pieces or more, as long together as the side, from the one corner to the other.
                    return pieces.Count > 1
                        && pieces.Contains(piece)
                        && (Length(at, from) <= Moved || Length(at, Place(whole, 1, start)) <= Moved)
                        && new[] { 0, 1 }.All(end =>
                            pieces.Exists(part =>
                                new[] { 0, 1 }.Any(two =>
                                    Length(Place(part, two, start), Place(whole, end, start)) <= Moved
                                )
                            )
                        )
                        && Math.Abs(pieces.Sum(part => Norm(Chord(part, start))) - Norm(chord)) <= Moved;
                });
            }
        }

        /// <summary>
        /// Refuses an angle set where a line that only hangs would be turned and given another length, or hangs from the end
        /// of an arm that turns and would not turn with it though nothing holds its direction: AutoCAD 2021 kept such a
        /// line's length, and turned it with the arm.
        /// </summary>
        /// <exception cref="NotSupportedException">Thrown when such a line hangs.</exception>
        private void RefuseHungAtArm(List<Rule> set, double[] start, double[] solved)
        {
            HashSet<Node> loose = Loosely();
            double Turned(Node line)
            {
                double[] was = Chord(line, start),
                    now = Chord(line, solved);
                return Math.Atan2(was[0] * now[1] - was[1] * now[0], Dot(was, now));
            }

            bool Arm(Node line) => set.Exists(r => r.Links.Exists(link => link == line || link?.Owner == line));
            List<Node> turning = _shapes.FindAll(line =>
                line.Kind == Kind.Line && Arm(line) && Math.Abs(Turned(line)) > 1E-6
            );

            foreach (Node hung in _shapes.FindAll(line => line.Kind == Kind.Line && loose.Contains(line) && !Arm(line)))
            {
                int free = Array.FindIndex(new[] { 0, 1 }, end => FreeEnd(hung, end));

                if (free < 0)
                {
                    continue;
                }

                double[] at = Place(hung, 1 - free, start);
                bool longer =
                    Math.Abs(Turned(hung)) > 1E-6
                    && Math.Abs(Norm(Chord(hung, solved)) - Norm(Chord(hung, start))) > Moved;
                bool left =
                    !_rules.Exists(r => Directs(r) && r.Links.Contains(hung))
                    && turning.Exists(arm =>
                        new[] { 0, 1 }.Any(end => Length(Place(arm, end, start), at) <= Moved)
                        && Math.Abs(Math.IEEERemainder(Turned(hung) - Turned(arm), Turn)) > 1E-6
                    );

                if (longer || left)
                {
                    throw Undecided(hung);
                }
            }
        }

        /// <summary>Whether the block's origin lies outside the box about the arms of an angle, by more than a hundredth of its size.</summary>
        private bool Away(Rule angle, double[] start)
        {
            var ends = new List<double[]>();

            foreach (Node node in angle.Links)
            {
                if (node.Kind == Kind.Line)
                {
                    ends.Add(Place(node, 0, start));
                    ends.Add(Place(node, 1, start));
                }
                else
                {
                    ends.Add(Point(node, start));
                }
            }

            double[] low = { ends.Min(p => p[0]), ends.Min(p => p[1]) };
            double[] high = { ends.Max(p => p[0]), ends.Max(p => p[1]) };
            double margin = 0.01 * Math.Max(high[0] - low[0], high[1] - low[1]) + Moved;

            // The unknowns are solved about a point of the block's own, not its origin.
            return new[] { 0, 1 }.Any(axis =>
                -_about[axis] < low[axis] - margin || -_about[axis] > high[axis] + margin
            );
        }

        // Whether a distance constraint is at nought, which takes what it measures to a point, as AutoCAD 2021 takes it. One
        // the solver left a hair off (a width set to 0 read back as 3.6E-15) is at nought as well.
        private bool Nought(Dictionary<string, double> values) =>
            _rules.Exists(r =>
                r.Class == "AcDistanceConstraint" && r.Variable != null && Math.Abs(values[r.Variable.Name]) <= Moved
            );

        /// <summary>
        /// The geometry at the values after, from where it is at the values before. On the block itself, where what
        /// <see cref="Taken"/> takes leads to a refusal, solved again without it: of 9 400 values set so, 8 it had refused
        /// were right before it.
        /// </summary>
        private double[] Step(
            double[] start,
            Dictionary<string, double> before,
            Dictionary<string, double> after,
            IDictionary<string, GeoPoint3> bases,
            IReadOnlyList<string> set
        )
        {
            try
            {
                return Stepped(start, before, after, bases, set);
            }
            catch (NotSupportedException) when (!_placed && !_untaken)
            {
                _untaken = true;

                try
                {
                    return Stepped(start, before, after, bases, set);
                }
                finally
                {
                    _untaken = false;
                }
            }
        }

        private double[] Stepped(
            double[] start,
            Dictionary<string, double> before,
            Dictionary<string, double> after,
            IDictionary<string, GeoPoint3> bases,
            IReadOnlyList<string> set
        )
        {
            RefuseSquare(before, after);
            RefuseFreeAndDistant(start);

            // Where not all the base points can be kept, each is as far as those before it leave it free.
            bool apart = !Together(start, before, after, bases);
            var kept = new List<Func<double[], double>>();
            var whole = new List<Func<double[], double>>();
            var turns = new List<Func<double[], double>>();

            // The base point of each constraint parameter whose distance changes is kept where it is along the distance, as a
            // linear parameter keeps its own: AutoCAD 2021 kept its Door Elevation's left side at a new Width (plugin D27b).
            foreach (Rule rule in apart ? Based(start, before, after, bases, set) : _rules)
            {
                if (Changed(rule, before, after) && Based(rule, bases, out Node at))
                {
                    double[] own = Point(at, start);
                    double[] along = rule.Along;

                    if (ToLine(rule))
                    {
                        Node link = at == rule.Ends[0] ? rule.Links[0] : rule.Links[1];
                        Node other = link == rule.Links[0] ? rule.Links[1] : rule.Links[0];
                        int held = kept.Count;

                        if (link.Kind == Kind.Line)
                        {
                            // A line kept where it lies, its ends free to slide along it.
                            double[] from = Place(link, 0, start);
                            double[] way = Chord(link, start);
                            double length = Norm(way);

                            for (int end = 0; end < 2; end++)
                            {
                                int which = end;
                                kept.Add(x =>
                                    (
                                        way[0] * (Place(link, which, x)[1] - from[1])
                                        - way[1] * (Place(link, which, x)[0] - from[0])
                                    ) / length
                                );
                            }
                        }
                        else
                        {
                            // A point kept, the line moved square to itself: AutoCAD 2021 turned none.
                            kept.Add(x => Point(at, x)[0] - own[0]);
                            kept.Add(x => Point(at, x)[1] - own[1]);

                            if (other.Kind == Kind.Line)
                            {
                                double[] way = Chord(other, start);
                                Func<double[], double> turn = x => Sine(Chord(other, x), way);
                                kept.Add(turn);
                                turns.Add(turn);
                            }
                        }

                        whole.AddRange(kept.GetRange(held, kept.Count - held));
                        continue;
                    }

                    // An aligned one keeps its base point and, where nothing else gives it one, its direction, as AutoCAD 2021
                    // took a line from (300, 0) to (330, 40) alone to (360, 80) at twice its length.
                    if (along == null)
                    {
                        Node other = at == rule.Ends[0] ? rule.Ends[1] : rule.Ends[0];
                        double[] way = Minus(Point(other, start), own);
                        Func<double[], double> turn = x => Sine(Minus(Point(other, x), Point(at, x)), way);
                        kept.Add(x => Point(at, x)[0] - own[0]);
                        kept.Add(x => Point(at, x)[1] - own[1]);
                        kept.Add(turn);
                        turns.Add(turn);
                        whole.AddRange(kept.GetRange(kept.Count - 3, 3));
                    }
                    else
                    {
                        kept.Add(x => Dot(Minus(Point(at, x), own), along));
                        whole.Add(kept[kept.Count - 1]);
                        whole.Add(x => Dot(Minus(Point(at, x), own), new[] { -along[1], along[0] }));
                    }
                }
            }

            // What the angles that change keep, tried in turn: one arm still, the other turned about the vertex; the base point
            // still and both arms' lengths, the vertex moved; the other arm still.
            List<Elbow> turned = Elbows(start, before, after, bases);
            var ways = new List<List<Func<double[], double>>> { new List<Func<double[], double>>() };

            if (turned.Count > 0)
            {
                ways = new List<List<Func<double[], double>>>
                {
                    turned.SelectMany(t => Arm(t.Rule, start, t.Second)).ToList(),
                    turned
                        .SelectMany(t => t.Held && !t.Either ? Arm(t.Rule, start, t.Second) : Lengths(t, start))
                        .ToList(),
                    turned.SelectMany(t => Arm(t.Rule, start, !t.Second)).ToList(),
                };
            }

            var keptWays = ways.ConvertAll(way => kept.Concat(way).ToList());
            var wholeWays = ways.ConvertAll(way => whole.Concat(way).ToList());

            // The decomposition of the equations at the block's own geometry, by the list of those added to them: the base-point
            // check and the first stage of each attempt with the same equations read the one made first.
            var none = new List<Func<double[], double>>();
            var decomposed = new Dictionary<List<Func<double[], double>>, Decomposition>();

            // A base point the constraints fix already is not kept again: keeping it adds nothing where it need not move, and
            // makes the equations unmeetable where it must.
            if (keptWays[0].Count > 0)
            {
                List<Func<double[], double>> residuals = Residuals(start, before, after);
                decomposed[none] = Decompose(Jacobian(residuals, start), residuals.Count);

                for (int way = 0; way < ways.Count; way++)
                {
                    keptWays[way] = Freed(keptWays[way]);
                    wholeWays[way] = Freed(wholeWays[way]);
                }

                List<Func<double[], double>> Freed(List<Func<double[], double>> equations)
                {
                    equations = equations.FindAll(e => decomposed[none].Frees(Gradient(e, start)));
                    return apart ? InTurn(equations) : equations;
                }

                List<Func<double[], double>> InTurn(List<Func<double[], double>> equations)
                {
                    var taken = new List<Func<double[], double>>();
                    Decomposition now = decomposed[none];

                    foreach (Func<double[], double> equation in equations)
                    {
                        if (now.Frees(Gradient(equation, start)))
                        {
                            taken.Add(equation);
                            residuals.Add(equation);
                            now = Decompose(Jacobian(residuals, start), residuals.Count);
                        }
                    }

                    residuals.RemoveRange(residuals.Count - taken.Count, taken.Count);
                    return taken;
                }
            }

            // Tried in turn: the base points kept whole, as AutoCAD 2021 keeps them, then along their distances alone, then not,
            // the free unknowns held all at once, then staged.
            bool freed = false;
            List<Func<double[], double>> used = null;
            double[] solved = null;

            bool undecided = false;

            for (int way = 0; way < ways.Count && solved == null; way++)
            {
                // What carries more lines with it turns only where the constraints fix the straight line of the arm that stands.
                if (
                    turned.Exists(t =>
                        way == 1 ? t.Linked || t.Pinned : t.Linked && !Straight(t.Rule, t.Second == (way == 0))
                    )
                )
                {
                    undecided |= way == 0;
                    continue;
                }

                solved = Kept(way);

                if (way == 2 && solved != null && !Stands(solved))
                {
                    solved = null;
                }

                if (way == 2 && solved != null && turned.Exists(t => Followed(t.Rule, !t.Second, start)))
                {
                    undecided = true;
                    solved = null;
                }

                if (solved != null && way < 2 && turned.Exists(t => t.Either))
                {
                    List<Func<double[], double>> first = used;
                    undecided =
                        way == 0 && Kept(1) is double[] moved && Apart(moved, solved)
                        || Kept(2) is double[] other && Stands(other) && Apart(other, solved);
                    solved = undecided ? null : solved;
                    used = first;

                    if (undecided)
                    {
                        break;
                    }
                }
            }

            if (solved == null && undecided)
            {
                throw new NotSupportedException(Undecided());
            }

            string Undecided() =>
                "The constraints of the block "
                + _block
                + " do not say which arm of an angle turns at these values, and AutoCAD 2021 follows no rule the library knows there: fix one of them.";

            bool Straight(Rule rule, bool second)
            {
                double[] way = Way(rule, second, start);
                return !decomposed[none].Frees(Gradient(x => Sine(Way(rule, second, x), way), start));
            }

            // Whether it is free to move across itself besides.
            bool Adrift(Rule rule, bool second)
            {
                double[] way = Way(rule, second, start);
                double[] tip = Tip(rule, second, start);
                double[] square = { -way[1], way[0] };
                return decomposed[none].Frees(Gradient(x => Dot(Minus(Tip(rule, second, x), tip), square), start));
            }

            // Whether the arm of each angle that stands last stands where it was.
            bool Stands(double[] x) =>
                turned.TrueForAll(t => Length(Tip(t.Rule, !t.Second, start), Tip(t.Rule, !t.Second, x)) <= Moved);

            double[] Kept(int way)
            {
                kept = keptWays[way];
                whole = wholeWays[way];
                double[] found = null;

                if (whole.Count > kept.Count || (apart && whole.Count > 0))
                {
                    used = whole;
                    found = Attempt(start, before, after, whole, false, decomposed, out _);
                }

                if (found == null && kept.Count > 0)
                {
                    used = kept;
                    found = Attempt(start, before, after, kept, false, decomposed, out _);
                }

                return found;
            }

            kept = keptWays[0];

            if (solved == null)
            {
                used = none;
                solved = Attempt(start, before, after, none, false, decomposed, out freed);
            }

            if (solved == null && kept.Count > 0)
            {
                used = kept;
                solved = Attempt(start, before, after, kept, true, decomposed, out _);
            }

            if (solved == null)
            {
                used = none;
                solved = Attempt(start, before, after, none, true, decomposed, out _);
            }

            // A point on an arc or a circle fixed as a whole cannot keep the direction of an aligned distance: it is let go
            // then, as AutoCAD 2021 slid the end of a fixed arc round it.
            if (
                solved == null
                && kept.Exists(turns.Contains)
                && _rules.Exists(r =>
                    r.Class == "AcFixedConstraint" && (Is(r.Links[0], Kind.Arc) || Is(r.Links[0], Kind.Circle))
                )
            )
            {
                used = kept.FindAll(e => !turns.Contains(e));
                solved = Attempt(start, before, after, used, true, decomposed, out _);
            }

            // The arms of the angles that stay, at their lengths: AutoCAD 2021 carried the second line of an elbow whole with
            // the end of the first at a new length.
            List<Func<double[], double>> arms = _rules
                .FindAll(rule => IsAngle(rule) && !Changed(rule, before, after))
                .SelectMany(rule => Lengths(rule, start))
                .ToList();

            if (solved == null && arms.Count > 0)
            {
                Decomposition free = decomposed.TryGetValue(none, out Decomposition cached)
                    ? cached
                    : Decompose(
                        Jacobian(Residuals(start, before, after), start),
                        Residuals(start, before, after).Count
                    );
                used = wholeWays[0].Concat(arms.FindAll(e => free.Frees(Gradient(e, start)))).ToList();
                solved = Attempt(start, before, after, used, false, decomposed, out _);
            }

            // What the constraints leave free held by its ways, not by its unknowns: the centre of a circle tangent to a line
            // that runs askew is free along the line alone, and keeps its place there at a new radius.
            if (solved == null)
            {
                used = kept.Count > 0 ? kept : none;
                List<Func<double[], double>> held = used.Concat(
                        decomposed[used]
                            .Kernel()
                            .Select(way =>
                                (Func<double[], double>)(x => way.Select((v, j) => v * (x[j] - start[j])).Sum())
                            )
                    )
                    .ToList();
                solved = Attempt(start, before, after, held, false, decomposed, out _);

                // So held, a line whose length changes is stretched to both sides, where AutoCAD kept one end.
                if (
                    solved != null
                    && _shapes.Exists(shape =>
                        shape.Kind == Kind.Line
                        && Length(Chord(shape, solved), Chord(shape, start)) > Moved
                        && Length(Place(shape, 0, solved), Place(shape, 0, start)) > Moved
                        && Length(Place(shape, 1, solved), Place(shape, 1, start)) > Moved
                    )
                )
                {
                    solved = null;
                }
            }

            // A line hung from a corner may run a way a constraint holds, its far end then not where it was: solved with such
            // lines not held, to see where the points they hang from go, and held again below as they hang.
            bool hanging = false;

            if (solved == null && Loosely() is HashSet<Node> loose && loose.Count > 0)
            {
                used = kept.Count > 0 ? kept : none;
                solved = Attempt(start, before, after, used, false, decomposed, out _, loose);
                hanging = solved != null;
            }

            if (solved == null)
            {
                throw new NotSupportedException(
                    freed
                        ? "The constraints of the block "
                            + _block
                            + " cannot be met at these values without moving geometry they leave free other than as AutoCAD 2021 moved it (each parameter's base point kept, the rest held, radii and the ends of arcs first): the library does not set them."
                        : "The constraints of the block " + _block + " cannot be met at these values."
                );
            }

            // Two arms level or upright by a point of each: where only the arm that should stand turned, as the least movement
            // turns it, AutoCAD 2021 had turned the other about its own end.
            if (turned.Exists(t => AcrossArms(t.Rule) && !SameWay(t.Rule, t.Second) && SameWay(t.Rule, !t.Second)))
            {
                throw new NotSupportedException(Undecided());
            }

            // Two arms nothing joins but a distance from a point of the angle's first to one of its second: AutoCAD 2021 turned
            // the arm it names second, the level one, where the library turns the other.
            if (turned.Exists(t => Tied(t.Rule)))
            {
                throw new NotSupportedException(Undecided());
            }

            bool Tied(Rule angle)
            {
                if (angle.Class != "AcAngleConstraint")
                {
                    return false;
                }

                Node one = angle.Links[0],
                    two = angle.Links[1];
                bool Between(Rule r) =>
                    r.Links.Count > 1
                    && r.Links[0]?.Kind == Kind.Point
                    && r.Links[1]?.Kind == Kind.Point
                    && r.Links[0].Owner == one
                    && r.Links[1].Owner == two;

                return !_rules.Exists(r => r.Class == "AcPointCoincidenceConstraint" && Between(r))
                    && _rules.Exists(r => r.Class == "AcDistanceConstraint" && Between(r));
            }

            bool AcrossArms(Rule angle)
            {
                Node Arm(int i) => angle.Class == "Ac3PointAngleConstraint" ? angle.Links[i + 1].Owner : angle.Links[i];
                return _rules.Exists(r =>
                    (r.Class == "AcHorizontalConstraint" || r.Class == "AcVerticalConstraint")
                    && r.Links.Count == 2
                    && r.Links.Exists(n => n.Owner == Arm(0))
                    && r.Links.Exists(n => n.Owner == Arm(1))
                );
            }

            bool SameWay(Rule rule, bool second)
            {
                double[] was = Way(rule, second, start);
                double[] now = Way(rule, second, solved);
                return Math.Abs(Sine(now, was)) <= 1E-7 && Dot(now, was) > 0.0;
            }

            // What follows a line, or a point it is level with, across the way between them is carried whole, its place along that
            // way kept where nothing else says so; what is carried may carry more. Not where distances measured more than one
            // way change at once, as those an expression ties do: AutoCAD 2021 carried nothing along then.
            List<Rule> distances = _rules.FindAll(rule =>
                rule.Class == "AcDistanceConstraint" && Changed(rule, before, after)
            );
            bool several = distances.Exists(rule =>
                (rule.Along == null) != (distances[0].Along == null)
                || rule.Along != null
                    && Math.Abs(rule.Along[0] * distances[0].Along[1] - rule.Along[1] * distances[0].Along[0]) > 1E-9
            );

            for (int round = 0; round <= _rules.Count; round++)
            {
                Decomposition now = decomposed[used];
                var taken = new List<Func<double[], double>>(used);
                var stretched = new List<Func<double[], double>>();
                var carried = new List<Func<double[], double>>();
                Hanging(
                    start,
                    solved,
                    turned.SelectMany(t => t.Rule.Links.Select(n => n.Kind == Kind.Point ? n.Owner : n)).ToList(),
                    turned.Exists(t => Adrift(t.Rule, t.Second)),
                    stretched,
                    carried
                );

                foreach (
                    Func<double[], double> place in stretched
                        .Concat(
                            _rules.SelectMany(rule =>
                                Carried(rule, start, solved, own => !several && now.Frees(Gradient(own, start)))
                            )
                        )
                        .Concat(carried)
                        .Concat(Drags(start, solved, before, after))
                        .ToList()
                )
                {
                    if (now.Frees(Gradient(place, start)))
                    {
                        taken.Add(place);
                        List<Func<double[], double>> residuals = Residuals(start, before, after);
                        residuals.AddRange(taken);
                        now = Decompose(Jacobian(residuals, start), residuals.Count);
                    }
                }

                if (taken.Count == used.Count)
                {
                    break;
                }

                used = taken;
                solved = Attempt(start, before, after, used, false, decomposed, out _)
                    ?? Attempt(start, before, after, used, true, decomposed, out _)
                    ?? throw new NotSupportedException(
                        "The constraints of the block "
                            + _block
                            + " cannot be met at these values with what follows a line or a level carried along it, as AutoCAD 2021 carries it: constrain it too."
                    );
            }

            if (
                hanging
                && !(
                    Attempt(start, before, after, used, false, decomposed, out _) is double[] again
                    && !Apart(again, solved)
                )
            )
            {
                throw new NotSupportedException(
                    "The constraints of the block "
                        + _block
                        + " cannot be met at these values without moving geometry they leave free other than as AutoCAD 2021 moved it (each parameter's base point kept, the rest held, radii and the ends of arcs first): the library does not set them."
                );
            }

            foreach (Node shape in _shapes)
            {
                if (
                    (
                        (shape.Kind == Kind.Line || shape.Kind == Kind.Construction)
                        && !(
                            Math.Abs(solved[shape.At + 2] - solved[shape.At])
                                + Math.Abs(solved[shape.At + 3] - solved[shape.At + 1])
                            > 0.0
                        )
                        && !Nought(after)
                    ) || ((shape.Kind == Kind.Arc || shape.Kind == Kind.Circle) && !(solved[shape.At + 2] > 0.0))
                )
                {
                    throw new NotSupportedException(
                        "The constraints of the block "
                            + _block
                            + " at these values take a line to a point or an arc to no radius."
                    );
                }
            }

            RefuseUndecided(start, solved, used, turns, decomposed, before, after);
            RefuseLeft(start, solved, before, after);
            RefuseArcs(start, solved, before, after, bases);
            RefuseUnheld(start, solved, Dragged(start, solved, before, after).ConvertAll(d => d.Item1.Owner));
            RefuseOpen(start, solved, before, after);
            RefuseFirstArm(start, solved, before, after);
            RefuseHung(start, solved);
            RefuseFixedEnds(start, solved);
            RefuseMeasured(start, solved, before, after);

            // Nor the length of an arm of an angle where nothing fixes it, nor its direction where no angle changes: AutoCAD 2021
            // kept them where it could, and moved instead other geometry than the library.
            foreach (Rule rule in _rules.FindAll(IsAngle))
            {
                IEnumerable<Func<double[], double>> stays =
                    turned.Count > 0
                        ? Lengths(rule, start)
                        : Lengths(rule, start)
                            .Concat(
                                new[] { false, true }.Select(second =>
                                    (Func<double[], double>)(
                                        x =>
                                            Sine(Way(rule, second, x), Way(rule, second, start))
                                            * Norm(Way(rule, second, start))
                                    )
                                )
                            );

                foreach (Func<double[], double> length in stays)
                {
                    if (Math.Abs(length(solved)) > Moved)
                    {
                        if (!decomposed.ContainsKey(none))
                        {
                            List<Func<double[], double>> residuals = Residuals(start, before, after);
                            decomposed[none] = Decompose(Jacobian(residuals, start), residuals.Count);
                        }

                        if (decomposed[none].Frees(Gradient(length, start)))
                        {
                            throw new NotSupportedException(
                                "The constraints of the block "
                                    + _block
                                    + " do not say how an arm of an angle lies at these values, and AutoCAD 2021 follows no rule the library knows there: constrain it too."
                            );
                        }
                    }
                }
            }

            return solved;
        }

        /// <summary>
        /// What a constraint keeps of the place of one thing along another, where the solution moves both across that: of two
        /// points held level how far apart they are, of a point on a line, a circle tangent to one or a line in one with it how
        /// far from the line's ends. AutoCAD 2021 carried a circle whose centre is level with the end of a line by (23, 15)
        /// where the end went by (23, 15), and left it where the end went by (23, 0), along the level (review of cp1).
        /// </summary>
        private IEnumerable<Func<double[], double>> Carried(
            Rule rule,
            double[] start,
            double[] solved,
            Func<Func<double[], double>, bool> free
        )
        {
            Node a = rule.Links.Count > 0 ? rule.Links[0] : null;
            Node b = rule.Links.Count > 1 ? rule.Links[1] : null;
            var pairs = new List<KeyValuePair<Func<double[], double[]>, Func<double[], double[]>>>();
            Func<double[], double[]> way;

            switch (rule.Class)
            {
                case "AcHorizontalConstraint":
                case "AcVerticalConstraint":
                    if (b == null)
                    {
                        yield break;
                    }

                    way = x => rule.Datum.Datum;
                    Pair(x => Point(a, x), x => Point(b, x));
                    break;
                case "AcPointCurveConstraint":
                    if (b.Kind != Kind.Line || a.Owner == b)
                    {
                        yield break;
                    }

                    way = x => Chord(b, x);
                    Pair(x => Place(b, 0, x), x => Point(a, x));
                    Pair(x => Place(b, 1, x), x => Point(a, x));
                    break;
                case "AcTangentConstraint":
                    Node line = a.Kind == Kind.Line ? a : b;
                    Node round = a.Kind == Kind.Line ? b : a;

                    if (line.Kind != Kind.Line)
                    {
                        yield break;
                    }

                    way = x => Chord(line, x);
                    Pair(x => Place(line, 0, x), x => Centre(round, x));
                    Pair(x => Place(line, 1, x), x => Centre(round, x));
                    break;
                case "AcColinearConstraint":
                    way = x => Chord(a, x);
                    Pair(x => Place(a, 0, x), x => Place(b, 0, x));
                    Pair(x => Place(a, 0, x), x => Place(b, 1, x));
                    Pair(x => Place(a, 1, x), x => Place(b, 0, x));
                    break;
                case "AcDistanceConstraint":
                    // The lines joined end to end with the point a distance from a line takes go whole where they are free
                    // to, as AutoCAD 2021 moved them: a line of its own, or a chain of them.
                    Node end =
                        a.Kind == Kind.Point && b.Kind == Kind.Line ? a
                        : a.Kind == Kind.Line && b.Kind == Kind.Point ? b
                        : null;

                    if (
                        end == null
                        || end.PointType > 1
                        || !(Length(Point(end, solved), Point(end, start)) > Moved)
                        || !(Loose(end.Owner, rule) is List<Node> joined)
                    )
                    {
                        yield break;
                    }

                    foreach (Node side in joined)
                    {
                        double[] chord = Chord(side, start);
                        yield return x => Chord(side, x)[0] - chord[0];
                        yield return x => Chord(side, x)[1] - chord[1];
                    }

                    yield break;
                default:
                    yield break;
            }

            double[] own = way(start);

            if (!pairs.Exists(p => Across(p.Key) > Moved && Across(p.Value) > Moved))
            {
                yield break;
            }

            foreach (KeyValuePair<Func<double[], double[]>, Func<double[], double[]>> pair in pairs)
            {
                // What goes along the way for itself is not carried, nor is what the constraints hold where it was: the two
                // halves of a flange in one line, of AutoCAD's WF Beam, each went with its own side of a thicker web.
                bool from = Along(pair.Key) > Moved;
                bool to = Along(pair.Value) > Moved;

                if (from && to || from != to && !Free(from ? pair.Value : pair.Key))
                {
                    continue;
                }

                double apart = Dot(Minus(pair.Value(start), pair.Key(start)), own) / Norm(own);
                yield return x => Dot(Minus(pair.Value(x), pair.Key(x)), way(x)) / Norm(way(x)) - apart;
            }

            void Pair(Func<double[], double[]> from, Func<double[], double[]> to) =>
                pairs.Add(new KeyValuePair<Func<double[], double[]>, Func<double[], double[]>>(from, to));

            double Along(Func<double[], double[]> point) =>
                Math.Abs(Dot(Minus(point(solved), point(start)), own)) / Norm(own);

            bool Free(Func<double[], double[]> point) => free(x => Dot(point(x), own) / Norm(own));

            double Across(Func<double[], double[]> point)
            {
                double[] move = Minus(point(solved), point(start));
                return Math.Abs(own[0] * move[1] - own[1] * move[0]) / Norm(own);
            }
        }

        /// <summary>
        /// The points of hung lines on the sides of the geometry that go with a level, upright or point to line distance
        /// which moves its first point, where a Fix of a line through its second holds that one, each with the side and its
        /// moving end: AutoCAD 2021 moved them as that end. Of a box 100 by 60 with its right side fixed, a line hung at
        /// (30, 0) on the bottom went to (-20, 0) as the width, measured from the left, was set to 150; so did one hung on
        /// the top. Taken from the right, or aligned, the distance left them where they were.
        /// </summary>
        private List<Tuple<Node, Node, int>> Dragged(
            double[] start,
            double[] solved,
            Dictionary<string, double> before,
            Dictionary<string, double> after
        )
        {
            HashSet<Node> loose = Loosely();
            var found = new List<Tuple<Node, Node, int>>();

            foreach (Rule rule in _rules)
            {
                if (
                    rule.Class != "AcDistanceConstraint"
                    || (rule.Along == null && !ToLine(rule))
                    || !Changed(rule, before, after)
                )
                {
                    continue;
                }

                double[] by = Minus(Point(rule.Ends[0], solved), Point(rule.Ends[0], start));
                double[] held = Point(rule.Ends[1], start);

                if (
                    !(Norm(by) > Moved)
                    || Length(Point(rule.Ends[1], solved), held) > Moved
                    || !_rules.Exists(fix =>
                        fix.Class == "AcFixedConstraint"
                        && Is(fix.Links[0], Kind.Line)
                        && !loose.Contains(fix.Links[0])
                        && (
                            Length(Place(fix.Links[0], 0, start), held) <= Moved
                            || Length(Place(fix.Links[0], 1, start), held) <= Moved
                        )
                    )
                )
                {
                    continue;
                }

                foreach (Rule on in _rules.Where(r => r.Class == "AcPointCurveConstraint"))
                {
                    Node point = on.Links[0],
                        side = on.Links[1];

                    // Not a vertex of a polyline: AutoCAD 2021 left one on the top where it was as the side it is on grew.
                    if (
                        point.Kind != Kind.Point
                        || point.PointType > 1
                        || IsSegment(point.Owner)
                        || side.Kind != Kind.Line
                        || !loose.Contains(point.Owner)
                        || loose.Contains(side)
                    )
                    {
                        continue;
                    }

                    for (int end = 0; end < 2; end++)
                    {
                        if (
                            Length(Minus(Place(side, end, solved), Place(side, end, start)), by) <= Moved
                            && Length(Place(side, 1 - end, solved), Place(side, 1 - end, start)) <= Moved
                        )
                        {
                            found.Add(Tuple.Create(point, side, end));
                        }
                    }
                }
            }

            // Only where the lines joined to the point's are held in no way of their own, and by nothing but such points.
            return found.FindAll(dragged =>
            {
                var chain = new List<Node> { dragged.Item1.Owner };

                for (int i = 0; i < chain.Count; i++)
                {
                    if (_rules.Exists(r => Directs(r) && r.Links.Contains(chain[i])))
                    {
                        return false;
                    }

                    foreach (Rule rule in _rules.Where(r => Joins(r) && r.Links.Exists(n => Of(n) == chain[i])))
                    {
                        foreach (Node other in rule.Links.Where(n => Of(n) != chain[i]))
                        {
                            if (loose.Contains(Of(other)))
                            {
                                if (!chain.Contains(Of(other)))
                                {
                                    chain.Add(Of(other));
                                }
                            }
                            else if (!rule.Links.Exists(n => found.Exists(f => f.Item1 == n)))
                            {
                                return false;
                            }
                        }
                    }
                }

                return true;
            });

            Node Of(Node n) => n.Kind == Kind.Point ? n.Owner : n;
        }

        // Each dragged point kept where it is from the end of its side that moves.
        private IEnumerable<Func<double[], double>> Drags(
            double[] start,
            double[] solved,
            Dictionary<string, double> before,
            Dictionary<string, double> after
        )
        {
            foreach (Tuple<Node, Node, int> dragged in Dragged(start, solved, before, after))
            {
                Node point = dragged.Item1,
                    side = dragged.Item2;
                int end = dragged.Item3;
                double[] apart = Minus(Point(point, start), Place(side, end, start));
                yield return x => Point(point, x)[0] - Place(side, end, x)[0] - apart[0];
                yield return x => Point(point, x)[1] - Place(side, end, x)[1] - apart[1];
            }
        }

        /// <summary>
        /// The LINEs that may hang from a moved point: those no constraint holds but the ones that join their ends, and those
        /// held besides only in the way they run (level, upright, parallel, square or in one with a line) that one point parts
        /// from all the geometry a dimension takes, as a line, a chain or a loop at a corner of a box.
        /// </summary>
        private HashSet<Node> Loosely() => _loose ?? (_loose = FindLoose());

        // Worked out once: it hangs on the rules and the block's own geometry alone.
        private HashSet<Node> _loose;

        private HashSet<Node> FindLoose()
        {
            double[] start = Local(_start);

            // Where a dimension, a Fix or another such constraint takes the geometry: a point, or the two ends of a line.
            var taken = new List<double[]>();

            foreach (Node node in _rules.Where(r => !Joins(r) && !Directs(r)).SelectMany(r => r.Links))
            {
                if (node?.Kind == Kind.Point)
                {
                    taken.Add(Point(node, start));
                }
                else if (node?.Kind == Kind.Line)
                {
                    taken.Add(Place(node, 0, start));
                    taken.Add(Place(node, 1, start));
                }
            }

            var meets = new Dictionary<Node, List<KeyValuePair<Node, double[]>>>();

            foreach (Rule rule in _rules.Where(Joins))
            {
                Node a = rule.Links[0],
                    b = rule.Links[1];
                Node one = a.Kind == Kind.Point ? a.Owner : a,
                    other = b.Kind == Kind.Point ? b.Owner : b;

                if (one.Kind != Kind.Line || other.Kind != Kind.Line)
                {
                    continue;
                }
                double[] at = Point(a, start);
                Meet(one, other, at);
                Meet(other, one, at);
            }

            // The lines some joint parts from every place a constraint takes: walked from those places once a joint.
            HashSet<Node> parted = null;
            var joints = new List<double[]>();

            return new HashSet<Node>(
                _shapes.FindAll(shape =>
                    (IsWholeLine(shape) || IsSegment(shape))
                    && !_rules.Exists(r => !Joins(r) && r.Links.Contains(shape) && !(Directs(r) && Hung(shape)))
                )
            );

            void Meet(Node from, Node to, double[] at)
            {
                if (!meets.TryGetValue(from, out List<KeyValuePair<Node, double[]>> list))
                {
                    meets[from] = list = new List<KeyValuePair<Node, double[]>>();
                }

                list.Add(new KeyValuePair<Node, double[]>(to, at));
            }

            bool Hung(Node line)
            {
                if (parted == null)
                {
                    parted = new HashSet<Node>();

                    foreach (KeyValuePair<Node, double[]> meet in meets.Values.SelectMany(list => list))
                    {
                        if (!joints.Exists(other => Length(other, meet.Value) <= Moved))
                        {
                            joints.Add(meet.Value);
                        }
                    }

                    foreach (double[] parting in joints)
                    {
                        HashSet<Node> reached = Reaching(parting);
                        parted.UnionWith(meets.Keys.Where(one => !reached.Contains(one)));
                    }
                }

                // A line nothing joins is parted by any joint where no constraint takes an end of it elsewhere.
                return meets.ContainsKey(line)
                    ? parted.Contains(line)
                    : joints.Exists(parting => !Taken(line, parting));
            }

            // The lines that reach, by joints other than one, a place a constraint takes that is not that one.
            HashSet<Node> Reaching(double[] parting)
            {
                var reached = new HashSet<Node>();
                var walk = new Stack<Node>();

                foreach (Node line in meets.Keys)
                {
                    if (Taken(line, parting) && reached.Add(line))
                    {
                        walk.Push(line);
                    }
                }

                while (walk.Count > 0)
                {
                    foreach (KeyValuePair<Node, double[]> meet in meets[walk.Pop()])
                    {
                        if (Length(meet.Value, parting) > Moved && reached.Add(meet.Key))
                        {
                            walk.Push(meet.Key);
                        }
                    }
                }

                return reached;
            }

            // Whether a constraint takes an end of the line at a place that is not the one given.
            bool Taken(Node line, double[] parting)
            {
                double[] first = Place(line, 0, start),
                    second = Place(line, 1, start);
                return taken.Exists(t =>
                    Length(t, parting) > Moved && (Length(first, t) <= Moved || Length(second, t) <= Moved)
                );
            }
        }

        /// <summary>
        /// Refuses more places AutoCAD 2021 was measured to work otherwise. A Fix on a side parallel to the one a distance
        /// measures, whose length the value changes: of a box 50 by 80 with its left side fixed, its right side set 104
        /// high, AutoCAD kept the top. A diagonal from the corner a distance keeps to one it moves: AutoCAD moved the other
        /// corner. A level line hung from a corner that stays and going on as a segment no constraint takes: AutoCAD moved
        /// the vertex between them. An angle between two lines that do not meet, one of them free at an end: AutoCAD kept
        /// another corner.
        /// </summary>
        /// <exception cref="NotSupportedException">Thrown when the value set stands in one of those places.</exception>
        private void RefuseOpen(
            double[] start,
            double[] solved,
            Dictionary<string, double> before,
            Dictionary<string, double> after
        )
        {
            if (!Apart(start, solved))
            {
                return;
            }

            HashSet<Node> loose = Loosely();
            bool several = _rules.Count(r => r.Class == "AcDistanceConstraint") > 1;
            bool Moves(double[] from, double[] to) => Length(from, to) > Moved;
            bool Directed(Node line) => _rules.Exists(r => Directs(r) && r.Links.Contains(line));

            // An angle between two lines that meet others but not each other, one of them hung: AutoCAD 2021 kept the corner.
            bool Touches(Node arm, int end) =>
                _shapes.Exists(n =>
                    n != arm
                    && n.Kind == Kind.Line
                    && new[] { 0, 1 }.Any(k => Length(Place(n, k, start), Place(arm, end, start)) <= Moved)
                );

            foreach (Rule rule in _rules.FindAll(r => IsAngle(r) && Changed(r, before, after)))
            {
                Node first = rule.Links[0],
                    second = rule.Links[1];

                if (
                    first.Kind == Kind.Line
                    && second.Kind == Kind.Line
                    && !new[] { 0, 1 }.Any(a =>
                        new[] { 0, 1 }.Any(b => Length(Place(first, a, start), Place(second, b, start)) <= Moved)
                    )
                    && new[] { first, second }.All(arm => Touches(arm, 0) || Touches(arm, 1))
                    && new[] { first, second }.Any(arm => !Touches(arm, 0) || !Touches(arm, 1))
                )
                {
                    throw Undecided(first);
                }
            }

            foreach (Rule rule in _rules)
            {
                if (
                    rule.Class != "AcDistanceConstraint"
                    || !Changed(rule, before, after)
                    || rule.Links[0]?.Kind != Kind.Point
                    || rule.Links[1]?.Kind != Kind.Point
                )
                {
                    continue;
                }

                double[] from = Point(rule.Links[0], start),
                    to = Point(rule.Links[1], start);
                double[] along = rule.Along ?? Minus(to, from);

                foreach (Rule fix in _rules.Where(r => several))
                {
                    Node line = fix.Class == "AcFixedConstraint" ? fix.Links[0] : null;

                    if (line?.Kind != Kind.Line)
                    {
                        continue;
                    }

                    double[] chord = Chord(line, start),
                        off = Minus(from, Place(line, 0, start));

                    if (
                        Math.Abs(chord[0] * along[1] - chord[1] * along[0]) <= 1E-6 * Norm(chord) * Norm(along)
                        && Math.Abs(chord[0] * off[1] - chord[1] * off[0]) > Moved * Norm(chord)
                        && Math.Abs(Norm(Chord(line, solved)) - Norm(chord)) > Moved
                    )
                    {
                        throw Undecided(line);
                    }
                }

                bool keptFirst = !Moves(from, Point(rule.Links[0], solved));

                if (keptFirst == !Moves(to, Point(rule.Links[1], solved)))
                {
                    continue;
                }

                double[] kept = keptFirst ? from : to;

                foreach (Node line in _shapes.FindAll(n => n.Kind == Kind.Line && loose.Contains(n) && !Directed(n)))
                {
                    for (int end = 0; end < 2; end++)
                    {
                        double[] far = Place(line, 1 - end, start),
                            chord = Chord(line, start);

                        if (
                            Length(Place(line, end, start), kept) <= Moved
                            && Moves(far, Place(line, 1 - end, solved))
                            && Math.Abs(chord[0] * along[1] - chord[1] * along[0]) > 1E-6 * Norm(chord) * Norm(along)
                            && Math.Abs(chord[0] * along[0] + chord[1] * along[1]) > 1E-6 * Norm(chord) * Norm(along)
                            && _shapes.Count(n =>
                                n != line
                                && n.Kind == Kind.Line
                                && new[] { 0, 1 }.Any(k => Length(Place(n, k, start), far) <= Moved)
                            ) >= 2
                        )
                        {
                            throw Undecided(line);
                        }
                    }
                }
            }

            // A line hung along a value set from a corner that stays, going on as an edge of a polyline no constraint takes:
            // AutoCAD 2021 moved the vertex between them with the value.
            foreach (Node hung in _shapes.FindAll(n => n.Kind == Kind.Line && loose.Contains(n)))
            {
                for (int end = 0; end < 2; end++)
                {
                    double[] at = Place(hung, end, start),
                        far = Place(hung, 1 - end, start),
                        chord = Chord(hung, start);
                    double[] joint = Place(hung, 1 - end, _start.ToArray());

                    if (
                        several
                        && Directed(hung)
                        && !Moves(at, Place(hung, end, solved))
                        && !Moves(far, Place(hung, 1 - end, solved))
                        && _joints.Exists(vertex => Length(vertex, joint) <= Moved)
                        && _shapes.Count(n =>
                            n != hung
                            && n.Kind == Kind.Line
                            && new[] { 0, 1 }.Any(k => Length(Place(n, k, start), at) <= Moved)
                        ) >= 2
                        && !_shapes.Exists(n =>
                            n != hung
                            && n.Kind == Kind.Line
                            && new[] { 0, 1 }.Any(k => Length(Place(n, k, start), far) <= Moved)
                        )
                        && _rules.Exists(r =>
                        {
                            if (
                                r.Class != "AcDistanceConstraint"
                                || !Changed(r, before, after)
                                || r.Links[0]?.Kind != Kind.Point
                                || r.Links[1]?.Kind != Kind.Point
                            )
                            {
                                return false;
                            }

                            double[] along = r.Along ?? Minus(Point(r.Links[1], start), Point(r.Links[0], start));
                            double[] from = Minus(at, Point(r.Links[0], start)),
                                to = Minus(at, Point(r.Links[1], start));
                            return Math.Abs(chord[0] * along[1] - chord[1] * along[0])
                                    <= 1E-6 * Norm(chord) * Norm(along)
                                && (
                                    !Moves(Point(r.Links[0], start), Point(r.Links[0], solved))
                                        && Math.Abs(from[0] * along[0] + from[1] * along[1]) <= Moved * Norm(along)
                                    || !Moves(Point(r.Links[1], start), Point(r.Links[1], solved))
                                        && Math.Abs(to[0] * along[0] + to[1] * along[1]) <= Moved * Norm(along)
                                );
                        })
                    )
                    {
                        throw Undecided(hung);
                    }
                }
            }
        }

        /// <summary>
        /// Refuses two solutions AutoCAD 2021 was seen to work otherwise, both with a line only joins and directions hold.
        /// A distance measured first from the end of such a line at a corner, where no Fix says what stays: of a box 100 wide
        /// with a line at its top right corner AutoCAD moved that corner and kept the left side, whichever point was picked
        /// first. It kept the first where it is left of the other and below it, so only that is carried. And such a line that
        /// ends inside a side whose length changes, on it or in one with it, or is stretched in line with the side from its
        /// end, where the side's left end, the lower one of an upright side, moves: of a box made 150 wide from its left, AutoCAD took a line on the middle of the top 50 to the
        /// left with the end, and left one on the bottom where it was.
        /// </summary>
        private void RefuseUnheld(double[] start, double[] solved, List<Node> dragged)
        {
            HashSet<Node> loose = Loosely();

            if (loose.Count == 0 || !Apart(start, solved))
            {
                return;
            }

            bool Stays(Node point) => Length(Point(point, solved), Point(point, start)) <= Moved;

            foreach (Rule rule in _rules)
            {
                if (rule.Links.Count < 2 || rule.Links[0] == null || rule.Links[1] == null)
                {
                    continue;
                }

                Node a = rule.Links[0],
                    b = rule.Links[1];

                if (rule.Class == "AcDistanceConstraint")
                {
                    // Where another distance takes the end moved, nothing is fixed and a line hangs from the end kept, AutoCAD
                    // 2021 moved that end, the hung line with it, and kept the other.
                    if (
                        a.Kind == Kind.Point
                        && b.Kind == Kind.Point
                        && Stays(a) != Stays(b)
                        && Shared(Stays(a) ? b : a, rule)
                    )
                    {
                        double[] kept = Point(Stays(a) ? a : b, start);
                        Node tail = _shapes.Find(line =>
                            line.Kind == Kind.Line
                            && loose.Contains(line)
                            && !_rules.Exists(r => Directs(r) && r.Links.Contains(line))
                            && new[] { 0, 1 }.Any(end =>
                                Length(Place(line, end, start), kept) <= Moved && Away(line, 1 - end, kept)
                            )
                        );

                        if (tail != null)
                        {
                            throw Undecided(tail);
                        }
                    }

                    if (a.Kind != Kind.Point || b.Kind != Kind.Point || !(loose.Contains(a.Owner) || Lying(a.Owner)))
                    {
                        continue;
                    }

                    double[] from = Point(a, start),
                        to = Point(b, start);

                    // Two lines of the geometry meet there: a corner.
                    if (
                        (from[0] <= to[0] + Moved && from[1] <= to[1] + Moved)
                        || !Stays(a)
                        || Stays(b)
                        || _rules.Exists(r =>
                            r.Class == "AcFixedConstraint"
                            && r.Links[0]?.Kind == Kind.Line
                            && (
                                Length(Place(r.Links[0], 0, start), from) <= Moved
                                || Length(Place(r.Links[0], 1, start), from) <= Moved
                            )
                        )
                        || _shapes
                            .FindAll(line =>
                                line != a.Owner
                                && line.Kind == Kind.Line
                                && !loose.Contains(line)
                                && (
                                    Length(Place(line, 0, start), from) <= Moved
                                    || Length(Place(line, 1, start), from) <= Moved
                                )
                            )
                            .Count < 2
                    )
                    {
                        continue;
                    }

                    throw Undecided(a.Owner);
                }

                if (!Joins(rule) && rule.Class != "AcColinearConstraint")
                {
                    continue;
                }

                Node one = a.Kind == Kind.Point ? a.Owner : a,
                    other = b.Kind == Kind.Point ? b.Owner : b;

                Ending(one, other);
                Ending(other, one);
            }

            // Whether the lines that hang from an end of a line lead neither back to a point nor to a line held.
            bool Away(Node tail, int end, double[] from)
            {
                var chain = new List<Node> { tail };
                var ends = new List<double[]> { Place(tail, end, start) };

                for (int i = 0; i < ends.Count; i++)
                {
                    double[] at = ends[i];

                    if (Length(at, from) <= Moved)
                    {
                        return false;
                    }

                    foreach (Node next in _shapes.FindAll(n => n.Kind == Kind.Line && !chain.Contains(n)))
                    {
                        for (int k = 0; k < 2; k++)
                        {
                            if (Length(Place(next, k, start), at) <= Moved)
                            {
                                if (!loose.Contains(next))
                                {
                                    return false;
                                }

                                chain.Add(next);
                                ends.Add(Place(next, 1 - k, start));
                            }
                        }
                    }
                }

                return true;
            }

            // Whether a distance other than the one given takes a point, in a block with nothing fixed.
            bool Shared(Node point, Rule distance)
            {
                double[] at = Point(point, start);
                return !_rules.Exists(r => r.Class == "AcFixedConstraint")
                    && _rules.Exists(r =>
                        r != distance
                        && r.Class == "AcDistanceConstraint"
                        && r.Links.Exists(link => link?.Kind == Kind.Point && Length(Point(link, start), at) <= Moved)
                    );
            }

            // A line laid along a part of a side, from one of its ends: what was picked at that corner is the side's to the eye.
            bool Lying(Node line)
            {
                if (line.Kind != Kind.Line)
                {
                    return false;
                }

                double[] first = Place(line, 0, start),
                    second = Place(line, 1, start);
                return _shapes.Exists(side =>
                {
                    if (side == line || side.Kind != Kind.Line)
                    {
                        return false;
                    }

                    double[] from = Place(side, 0, start),
                        to = Place(side, 1, start);
                    double whole = Length(from, to);
                    bool On(double[] p) => Length(p, from) + Length(p, to) - whole <= Moved;
                    return On(first) && On(second) && Length(first, second) < whole - Moved;
                });
            }

            // Whether a distance takes a side at its two ends.
            bool Spanned(Node side) =>
                _rules.Exists(r =>
                    r.Class == "AcDistanceConstraint"
                    && r.Links[0]?.Kind == Kind.Point
                    && r.Links[1]?.Kind == Kind.Point
                    && new[] { 0, 1 }.Any(end =>
                        Length(Point(r.Links[0], start), Place(side, end, start)) <= Moved
                        && Length(Point(r.Links[1], start), Place(side, 1 - end, start)) <= Moved
                    )
                );

            // Whether the end of a side a hung line is at moves.
            bool Pushed(Node hung, Node side) =>
                new[] { 0, 1 }.Any(end =>
                    Meets(hung, side, end) && Length(Place(side, end, solved), Place(side, end, start)) > Moved
                );

            // A hung line in one with a side, from an end of it. AutoCAD took it along with a side that moves as a whole; of a
            // side whose length changes while its left end, the lower one of an upright side, moves, it moved now the far end
            // of such a line and now left it.
            foreach (Node hung in _shapes)
            {
                if (hung.Kind != Kind.Line || !loose.Contains(hung))
                {
                    continue;
                }

                foreach (Node side in _shapes)
                {
                    if (side.Kind != Kind.Line || loose.Contains(side) || !InOne(hung, side))
                    {
                        continue;
                    }

                    double[] by = Minus(Place(side, 0, solved), Place(side, 0, start)),
                        other = Minus(Place(side, 1, solved), Place(side, 1, start));

                    if (Norm(by) <= Moved && Norm(other) <= Moved)
                    {
                        continue;
                    }

                    if (Length(by, other) <= Moved)
                    {
                        if (
                            Length(Minus(Place(hung, 0, solved), Place(hung, 0, start)), by) <= Moved
                            && Length(Minus(Place(hung, 1, solved), Place(hung, 1, start)), by) <= Moved
                        )
                        {
                            continue;
                        }

                        throw Undecided(hung);
                    }

                    if (Spanned(side) && Pushed(hung, side))
                    {
                        continue;
                    }

                    // Taken toward the end that moves from a corner no distance is measured to, as measured (see Taken).
                    if (WentAlong(hung, side))
                    {
                        continue;
                    }

                    // And of a chain a collinear constraint ties to the side, from its end that stays, it carried the rest in some
                    // blocks of two distances by what the other end moved, though the lower end stayed.
                    if (
                        Norm(Low(Chord(side, start)) == 0 ? by : other) > Moved
                        || _rules.Exists(r =>
                            r.Class == "AcColinearConstraint" && r.Links.Contains(hung) && r.Links.Contains(side)
                        )
                            && _rules.FindAll(r => r.Class == "AcDistanceConstraint").Count > 1
                            && (
                                (Norm(by) <= Moved && Meets(hung, side, 0) && Followed(hung, side, 0))
                                || (Norm(other) <= Moved && Meets(hung, side, 1) && Followed(hung, side, 1))
                            )
                    )
                    {
                        throw Undecided(hung);
                    }
                }
            }

            // Whether a line hung at the end of a side went as Taken has it: its end at the corner with the corner, the other
            // with the distance's point, or, from a corner the distance is measured to, not at all.
            bool WentAlong(Node hung, Node side)
            {
                if (
                    !OneDistance(start, solved, out double[] moves, out double[] stays, out double[] step, out _)
                    || !Leftward(moves, stays)
                    || _rules.Exists(r => r.Class == "AcFixedConstraint")
                )
                {
                    return false;
                }

                for (int end = 0; end < 2; end++)
                {
                    double[] corner = Place(side, end, start);

                    bool measured = Length(corner, moves) <= Moved || Length(corner, stays) <= Moved;

                    if (FarAndTurned(corner, Chord(hung, start)))
                    {
                        continue;
                    }

                    for (int near = 0; near < 2; near++)
                    {
                        if (Length(Place(hung, near, start), corner) <= Moved)
                        {
                            return Length(
                                    Minus(Place(hung, near, solved), Place(hung, near, start)),
                                    Minus(Place(side, end, solved), corner)
                                ) <= Moved
                                && Length(
                                    Minus(Place(hung, 1 - near, solved), Place(hung, 1 - near, start)),
                                    measured && _placed ? new[] { 0.0, 0.0 } : step
                                ) <= Moved;
                        }
                    }
                }

                return false;
            }

            // A chain that runs from a side inwards and back: AutoCAD 2021 left its middle, a point of the side, where it was.
            foreach (Node hung in _shapes)
            {
                if (
                    hung.Kind == Kind.Line
                    && loose.Contains(hung)
                    && (
                        Length(Place(hung, 0, solved), Place(hung, 0, start)) > Moved
                        || Length(Place(hung, 1, solved), Place(hung, 1, start)) > Moved
                    )
                    && _shapes.Exists(other =>
                        other != hung
                        && other.Kind == Kind.Line
                        && loose.Contains(other)
                        && new[] { 0, 1 }.All(end =>
                            Length(Place(hung, end, start), Place(other, 1 - end, start)) <= Moved
                        )
                    )
                    && _shapes.Exists(side =>
                        side.Kind == Kind.Line
                        && !loose.Contains(side)
                        && new[] { 0, 1 }.Any(end => Inside(Place(hung, end, start), side))
                    )
                )
                {
                    throw Undecided(hung);
                }
            }

            // Whether a point lies on a side between its ends.
            bool Inside(double[] at, Node side)
            {
                double one = Length(at, Place(side, 0, start)),
                    two = Length(at, Place(side, 1, start));
                return one > Moved && two > Moved && one + two - Norm(Chord(side, start)) <= Moved;
            }

            // Whether an end of a line is at the end of a side given.
            bool Meets(Node hung, Node side, int end)
            {
                double[] at = Place(side, end, start);
                return Length(Place(hung, 0, start), at) <= Moved || Length(Place(hung, 1, start), at) <= Moved;
            }

            // Whether another line is joined to the end of a hung line away from the end of the side given.
            bool Followed(Node hung, Node side, int end) =>
                !FreeEnd(hung, Length(Place(hung, 0, start), Place(side, end, start)) <= Moved ? 1 : 0);

            // Whether a line lies on the straight line of a side and has an end at one of the side's.
            bool InOne(Node hung, Node side)
            {
                double[] from = Place(side, 0, start),
                    to = Place(side, 1, start),
                    along = Minus(to, from);

                for (int end = 0; end < 2; end++)
                {
                    double[] at = Place(hung, end, start),
                        far = Minus(Place(hung, 1 - end, start), from);

                    if (
                        (Length(at, from) <= Moved || Length(at, to) <= Moved)
                        && Math.Abs(far[0] * along[1] - far[1] * along[0]) <= Moved * Norm(along)
                    )
                    {
                        return true;
                    }
                }

                return false;
            }

            // The end of a side that is left of the other, or below it where the side is upright.
            int Low(double[] chord) => chord[0] > Moved || (Math.Abs(chord[0]) <= Moved && chord[1] > 0.0) ? 0 : 1;

            // A hung line that ends inside a side it is joined to or in one with.
            void Ending(Node hung, Node side)
            {
                if (
                    hung.Kind != Kind.Line
                    || side.Kind != Kind.Line
                    || !loose.Contains(hung)
                    || loose.Contains(side)
                    || dragged.Contains(hung)
                    || WentAlong(hung, side)
                )
                {
                    return;
                }

                double[] first = Place(side, 0, start),
                    second = Place(side, 1, start),
                    chord = Chord(side, start);

                if (!(Math.Abs(Norm(Chord(side, solved)) - Norm(chord)) > Moved) || Spanned(side))
                {
                    return;
                }

                // A side that grows at both its ends left the line where it was.
                int low = Low(chord);

                if (
                    !(Length(Place(side, low, solved), Place(side, low, start)) > Moved)
                    || Length(Place(side, 1 - low, solved), Place(side, 1 - low, start)) > Moved
                )
                {
                    return;
                }

                for (int end = 0; end < 2; end++)
                {
                    double[] on = Place(hung, end, start);
                    double from = Length(on, first),
                        to = Length(on, second);

                    if (from > Moved && to > Moved && from + to - Norm(chord) <= Moved)
                    {
                        throw Undecided(hung);
                    }
                }
            }
        }

        private static bool Joins(Rule r) =>
            r.Class == "AcPointCoincidenceConstraint" || r.Class == "AcPointCurveConstraint";

        private static bool Directs(Rule r) =>
            (r.Class == "AcHorizontalConstraint" || r.Class == "AcVerticalConstraint") && r.Links.Count == 1
            || r.Class == "AcParallelConstraint"
            || r.Class == "AcPerpendicularConstraint"
            || r.Class == "AcColinearConstraint";

        /// <summary>
        /// What the LINEs that hang from moved points keep, chains and loops of them as one (see <see cref="Loosely"/>). Put in
        /// <paramref name="stretched"/>, the far end of a line whose way a constraint holds and whose end is joined to a point
        /// that moves along it: AutoCAD 2021 kept that end and stretched the line, as a level line from the corner of a box
        /// made wider. Put in <paramref name="whole"/>, the others, carried whole: by AutoCAD a free line from that corner, one
        /// parallel to a line 5 degrees off the way, or a point on a side with its line. Nothing where the points move by
        /// different vectors or one stays: a chain from a moving corner to a still one AutoCAD 2021 bent by the order its
        /// lines were made.
        /// </summary>
        private void Hanging(
            double[] start,
            double[] solved,
            List<Node> turning,
            bool adrift,
            List<Func<double[], double>> stretched,
            List<Func<double[], double>> whole
        )
        {
            Node Of(Node n) => n.Kind == Kind.Point ? n.Owner : n;
            var loose = new HashSet<Node>(Loosely());
            var seen = new HashSet<Node>();

            for (int s = 0; s < _shapes.Count; s++)
            {
                Node first = _shapes[s];

                if (!loose.Contains(first) || !seen.Add(first))
                {
                    continue;
                }

                var hung = new List<Node> { first };
                bool arm = false;

                // The points of the hung lines something else holds: 2 an end joined to a corner, 1 a point on a side, 0 else.
                var held = new List<KeyValuePair<Node, int>>();

                for (int i = 0; i < hung.Count; i++)
                {
                    foreach (Rule rule in _rules.Where(Joins))
                    {
                        if (!rule.Links.Exists(n => Of(n) == hung[i]))
                        {
                            continue;
                        }

                        foreach (Node other in rule.Links.Where(n => Of(n) != hung[i]))
                        {
                            if (!loose.Contains(Of(other)))
                            {
                                bool side =
                                    rule.Class == "AcPointCurveConstraint"
                                    && other.Kind == Kind.Line
                                    && !loose.Contains(other);

                                // At a corner of the geometry that is no hung line, where two of its lines meet at an angle.
                                bool corner(Node point)
                                {
                                    if (rule.Class != "AcPointCoincidenceConstraint" || point.PointType > 1)
                                    {
                                        return false;
                                    }

                                    double[] at = Point(point, start);
                                    List<Node> there = _shapes.FindAll(line =>
                                        line.Kind == Kind.Line
                                        && !loose.Contains(line)
                                        && (
                                            Length(Place(line, 0, start), at) <= Moved
                                            || Length(Place(line, 1, start), at) <= Moved
                                        )
                                    );
                                    return there.Exists(line =>
                                        Math.Abs(Sine(Chord(line, start), Chord(there[0], start))) > 1E-7
                                    );
                                }

                                // The end of an arm an angle turns carries what hangs there as a side of the geometry does.
                                bool turns = turning.Contains(Of(other));
                                arm |= turns;
                                side = side || turns;
                                held.AddRange(
                                    rule.Links.Where(n => n.Kind == Kind.Point && Of(n) == hung[i])
                                        .Select(n => new KeyValuePair<Node, int>(
                                            n,
                                            corner(n) ? 2
                                                : side ? 1
                                                : 0
                                        ))
                                );
                            }
                            else if (seen.Add(Of(other)))
                            {
                                hung.Add(Of(other));
                            }
                        }
                    }
                }

                // Its points another constraint takes hold it there too, as a dimension picked on the corner does.
                held.AddRange(
                    _rules
                        .Where(r => !Joins(r))
                        .SelectMany(r => r.Links)
                        .Where(n => n != null && n.Kind == Kind.Point && hung.Contains(n.Owner))
                        .Select(n => new KeyValuePair<Node, int>(n, 0))
                );

                // An end joined there by way of another hung line is at the corner too.
                foreach (Node point in held.Where(h => h.Value == 2).Select(h => h.Key).ToList())
                {
                    foreach (Node line in hung)
                    {
                        for (int end = 0; end < 2; end++)
                        {
                            if (
                                Length(Place(line, end, start), Point(point, start)) <= Moved
                                && !held.Exists(h => h.Key.Owner == line && h.Key.PointType == end)
                            )
                            {
                                var node = new Node
                                {
                                    Kind = Kind.Point,
                                    Owner = line,
                                    PointType = end,
                                };
                                held.Add(new KeyValuePair<Node, int>(node, 2));
                            }
                        }
                    }
                }

                double[] By(Node point) => Minus(Point(point, solved), Point(point, start));
                List<KeyValuePair<Node, int>> moving = held.FindAll(h => Norm(By(h.Key)) > Moved);

                if (Taken(hung, held, start, solved, stretched))
                {
                    continue;
                }

                // Lines held in the way they run that cannot go so are let be, and the free lines beside them grouped again
                // without them.
                List<Node> directed = hung.FindAll(line => _rules.Exists(r => Directs(r) && r.Links.Contains(line)));

                void Regroup()
                {
                    loose.ExceptWith(directed);
                    seen.Clear();
                    stretched.Clear();
                    whole.Clear();
                    s = -1;
                }

                if (moving.Count == 0 || moving.Any(h => Length(By(h.Key), By(moving[0].Key)) > Moved))
                {
                    if (directed.Count > 0)
                    {
                        Regroup();
                    }

                    continue;
                }

                // At the end of an arm that turns, where the standing arm may be moved as a whole, AutoCAD 2021 moved a line
                // held in the way it runs along and turned some free ones with the arm.
                if (
                    arm
                    && adrift
                    && !hung.TrueForAll(line =>
                        turning.Contains(line) || _rules.Exists(r => Directs(r) && r.Links.Contains(line))
                    )
                )
                {
                    continue;
                }

                // Lines held in the way they run go so only from a corner or a side of the other geometry: from a point of a
                // chain a distance moves, AutoCAD 2021 stretched some and carried others.
                if (
                    directed.Count > 0
                    && moving.Exists(h =>
                        !held.Exists(k => k.Value > 0 && Length(Point(k.Key, start), Point(h.Key, start)) <= Moved)
                    )
                )
                {
                    Regroup();
                    continue;
                }

                double[] by = By(moving[0].Key);

                // The lines that keep their far end, and which end that is.
                var kept = new Dictionary<Node, int>();

                foreach (KeyValuePair<Node, int> hold in moving.Where(h => h.Value == 2))
                {
                    Node line = hold.Key.Owner;
                    int far = 1 - hold.Key.PointType;
                    double[] chord = Chord(line, start);

                    if (
                        _rules.Exists(r => Directs(r) && r.Links.Contains(line))
                        && Math.Abs(chord[0] * by[1] - chord[1] * by[0]) <= Moved * Norm(chord)
                        && !held.Exists(h => h.Key.Owner == line && h.Key.PointType == far)
                    )
                    {
                        kept[line] = far;
                    }
                }

                // What goes whole: the lines at the points that move, and what is joined to them, one whose far end is reached
                // so among them.
                var carried = hung.FindAll(line => !kept.ContainsKey(line) && moving.Any(h => h.Key.Owner == line));

                for (int i = 0; i < carried.Count; i++)
                {
                    foreach (Rule rule in _rules.Where(Joins))
                    {
                        if (!rule.Links.Exists(n => Of(n) == carried[i]))
                        {
                            continue;
                        }

                        foreach (Node other in rule.Links.Where(n => hung.Contains(Of(n)) && !carried.Contains(Of(n))))
                        {
                            if (!kept.TryGetValue(Of(other), out int far))
                            {
                                carried.Add(Of(other));
                            }
                            else if (other.Kind == Kind.Point && other.PointType == far)
                            {
                                kept.Remove(Of(other));
                                carried.Add(Of(other));
                            }
                        }
                    }
                }

                if (carried.Count > 0 && moving.Count < held.Count)
                {
                    if (directed.Count > 0)
                    {
                        Regroup();
                    }

                    continue;
                }

                // A line collinear with one of the geometry that hangs not, moving along itself, one end free: AutoCAD 2021
                // kept that end where it is in the one such chain measured (HA64), which is no rule to stretch it by.
                Node along = carried.Find(line =>
                {
                    double[] chord = Chord(line, start);
                    return _rules.Exists(r =>
                            r.Class == "AcColinearConstraint"
                            && r.Links.Contains(line)
                            && r.Links.Exists(n => !hung.Contains(n))
                        )
                        && Math.Abs(chord[0] * by[1] - chord[1] * by[0]) <= Moved * Norm(chord)
                        && (FreeEnd(line, 0) || FreeEnd(line, 1));
                });

                if (along != null)
                {
                    throw Undecided(along);
                }

                foreach (Node line in hung)
                {
                    if (kept.TryGetValue(line, out int far))
                    {
                        int at = line.At + 2 * far;
                        stretched.Add(x => x[at] - start[at]);
                        stretched.Add(x => x[at + 1] - start[at + 1]);
                    }
                    else if (carried.Contains(line))
                    {
                        double[] chord = Chord(line, start);
                        whole.Add(x => Chord(line, x)[0] - chord[0]);
                        whole.Add(x => Chord(line, x)[1] - chord[1]);
                    }
                }
            }
        }

        /// <summary>
        /// The one distance of a block with no other dimensional constraint, where one of its two points moves and the other
        /// stays: the points where the block has them, the way the moving one goes, and whether it is the first of the two.
        /// </summary>
        private bool OneDistance(
            double[] start,
            double[] solved,
            out double[] moves,
            out double[] stays,
            out double[] by,
            out bool first
        )
        {
            moves = stays = by = null;
            first = false;
            List<Rule> dimensions = _rules.FindAll(r => r.Variable != null);

            if (dimensions.Count != 1 || dimensions[0].Class != "AcDistanceConstraint" || ToLine(dimensions[0]))
            {
                return false;
            }

            Node one = dimensions[0].Ends[0],
                two = dimensions[0].Ends[1];

            if (one?.Kind != Kind.Point || two?.Kind != Kind.Point)
            {
                return false;
            }

            bool a = Length(Point(one, solved), Point(one, start)) > Moved,
                b = Length(Point(two, solved), Point(two, start)) > Moved;

            if (a == b)
            {
                return false;
            }

            first = a;
            moves = Point(a ? one : two, start);
            stays = Point(a ? two : one, start);
            by = Minus(Point(a ? one : two, solved), moves);
            return true;
        }

        // Whether the first point lies left of the second, or below it where neither is left.
        private static bool Leftward(double[] one, double[] two) =>
            one[0] - two[0] < -Moved || Math.Abs(one[0] - two[0]) <= Moved && one[1] - two[1] < -Moved;

        /// <summary>
        /// Puts in <paramref name="moved"/> where the free ends of the lines hung at one corner go, where AutoCAD 2021 took
        /// them the way the distance's point moves though no constraint asks it: where the block has one dimensional
        /// constraint, a distance, whose point that moves lies left of the one that stays, or below it where neither is left,
        /// a line or a polyline's segment that runs on from a corner along that way, a corner no distance is measured to,
        /// ended where that point took it, whichever side its corner is on. Of a box 100 by 60 measured along its bottom from
        /// its right end and set 130, a line on from its top left corner went left by 30 whole, one from its top right corner
        /// got its far end 30 to the left, one from the bottom left corner, which is measured, was made longer; measured from
        /// the left end, the right side moving, each was made longer or shorter. LINEs joined on went whole, and a polyline's
        /// next segments while they run a way a constraint holds. 500 blocks and more, boxes of LINEs and of polylines, level
        /// and turned.
        /// </summary>
        /// <returns>True where the chain was dealt with so.</returns>
        /// <exception cref="NotSupportedException">Thrown where AutoCAD 2021 followed no rule: a box with a Fix, and a
        /// turned line drawn to its corner far from nought.</exception>
        private bool Taken(
            List<Node> hung,
            List<KeyValuePair<Node, int>> held,
            double[] start,
            double[] solved,
            List<Func<double[], double>> moved
        )
        {
            if (
                _untaken
                || !OneDistance(start, solved, out double[] moves, out double[] stays, out double[] by, out bool first)
            )
            {
                return false;
            }

            List<KeyValuePair<Node, int>> corners = held.FindAll(h => h.Value == 2);

            if (corners.Count == 0)
            {
                return false;
            }

            double[] corner = Point(corners[0].Key, start);

            // Lines held at one corner and nowhere else.
            if (held.Exists(h => h.Value != 2 || Length(Point(h.Key, start), corner) > Moved))
            {
                return false;
            }

            var on = corners
                .Where(h =>
                {
                    Node line = h.Key.Owner;
                    double[] chord = Chord(line, start);
                    return Math.Abs(chord[0] * by[1] - chord[1] * by[0]) <= Moved * Norm(chord)
                        && _rules.Exists(r => Directs(r) && r.Links.Contains(line));
                })
                .ToList();

            if (on.Count == 0)
            {
                return false;
            }

            bool left = Leftward(moves, stays);

            // Far from nought AutoCAD 2021 carried a turned line drawn to its corner, which it kept nearer, a LINE as a
            // segment of a polyline: at 100 000 as at 40 000 from nought, by no rule.
            KeyValuePair<Node, int> odd = on.Find(h =>
            {
                double[] chord = Chord(h.Key.Owner, start);
                return (left || h.Key.PointType == 1) && FarAndTurned(corner, chord);
            });

            if (odd.Key != null)
            {
                throw Undecided(odd.Key.Owner);
            }

            // Nor far from nought where more than one segment hangs there: AutoCAD 2021 kept an upright polyline of three at
            // the corner of a box 140 by 50 drawn 100 000 from it, and took a single level or upright line as near nought.
            // Nor with a Fix in the block (see RefuseFixedEnds).
            if (
                !left
                || hung.Count > 1
                    && Math.Max(Math.Abs(corner[0] + _about[0]), Math.Abs(corner[1] + _about[1])) > Distant
                || _rules.Exists(r => r.Class == "AcFixedConstraint")
                || Length(corner, moves) <= Moved
                || Length(corner, stays) <= Moved
            )
            {
                return false;
            }

            Node Of(Node n) => n.Kind == Kind.Point ? n.Owner : n;
            // From a corner that moves, what is hung there askew goes too, as it always did.
            bool moving = Length(Point(corners[0].Key, solved), corner) > Moved;
            var carried = (moving ? corners : on).Select(h => h.Key.Owner).Distinct().ToList();

            for (int i = 0; i < carried.Count; i++)
            {
                foreach (Rule rule in _rules.Where(Joins))
                {
                    // Joined away from the corner, where every line that hangs there meets every other.
                    if (
                        !rule.Links.Exists(n => Of(n) == carried[i])
                        || rule.Links.Exists(n => n.Kind == Kind.Point && Length(Point(n, start), corner) <= Moved)
                    )
                    {
                        continue;
                    }

                    foreach (Node other in rule.Links.Select(Of).Where(n => hung.Contains(n) && !carried.Contains(n)))
                    {
                        // On the block itself AutoCAD 2021 moved such a segment's far end too, in a way not measured.
                        if (
                            !_placed
                            && IsSegment(carried[i])
                            && IsSegment(other)
                            && !_rules.Exists(r => Directs(r) && r.Links.Contains(other))
                        )
                        {
                            return false;
                        }

                        // A polyline's next segment that runs no way of its own is stretched, where a LINE goes whole.
                        if (
                            !(IsSegment(carried[i]) && IsSegment(other))
                            || _rules.Exists(r => Directs(r) && r.Links.Contains(other))
                        )
                        {
                            carried.Add(other);
                        }
                    }
                }
            }

            // A polyline that leaves the corner twice the same way, one segment over a part of another, was not measured.
            if (
                carried.Exists(c =>
                    _shapes.Exists(other =>
                        other != c
                        && other.Kind == Kind.Line
                        && Overlaps(c, other)
                        && (hung.Contains(other) || Norm(Chord(other, start)) < Norm(Chord(c, start)))
                    )
                )
            )
            {
                return false;
            }

            bool Overlaps(Node one, Node two)
            {
                for (int i = 0; i < 2; i++)
                {
                    for (int j = 0; j < 2; j++)
                    {
                        double[] shared = Place(one, i, start);
                        double[] a = Minus(Place(one, 1 - i, start), shared),
                            b = Minus(Place(two, 1 - j, start), shared);

                        if (
                            Length(shared, corner) <= Moved
                            && Length(shared, Place(two, j, start)) <= Moved
                            && Math.Abs(a[0] * b[1] - a[1] * b[0]) <= Moved * Norm(a)
                            && Dot(a, b) > 0.0
                            && Math.Abs(Norm(a) - Norm(b)) > Moved
                        )
                        {
                            return true;
                        }
                    }
                }

                return false;
            }

            // Lines that lead round in a loop from a corner that stays were not taken: a triangle of a polyline AutoCAD
            // 2021 left as it was.
            if (!moving && Loops(hung, start))
            {
                return false;
            }

            // Nor, upright, a polyline drawn from the corner two segments in a line and then bent: AutoCAD 2021 left its far
            // vertices, where it took one drawn to the corner, and a level one either way.
            if (Math.Abs(by[0]) <= Moved && on.Exists(h => Bent(h.Key.Owner)))
            {
                return false;
            }

            bool Bent(Node first)
            {
                if (!IsSegment(first) || Length(Place(first, 0, start), corner) > Moved)
                {
                    return false;
                }

                List<Node> From(Node one) =>
                    hung.FindAll(two =>
                        two != one && IsSegment(two) && Length(Place(two, 0, start), Place(one, 1, start)) <= Moved
                    );

                bool InLine(Node one) => Math.Abs(Chord(one, start)[0]) <= Moved;

                return From(first).Exists(next => InLine(next) && From(next).Exists(last => !InLine(last)));
            }

            foreach (Node line in hung)
            {
                for (int end = 0; end < 2; end++)
                {
                    double[] at = Place(line, end, start);

                    // The ends of what is taken go, and every other end stays; an end at the corner is the corner's.
                    if (Length(at, corner) <= Moved)
                    {
                        continue;
                    }

                    bool goes = carried.Exists(c =>
                        Length(Place(c, 0, start), at) <= Moved || Length(Place(c, 1, start), at) <= Moved
                    );
                    int slot = line.At + 2 * end;
                    double[] step = goes ? by : new[] { 0.0, 0.0 };
                    moved.Add(x => x[slot] - start[slot] - step[0]);
                    moved.Add(x => x[slot + 1] - start[slot + 1] - step[1]);
                }
            }

            return true;
        }

        /// <summary>Whether a line that is neither level nor upright is hung more than <see cref="Distant"/> from nought.</summary>
        private bool FarAndTurned(double[] corner, double[] chord) =>
            Math.Abs(chord[0]) > Moved
            && Math.Abs(chord[1]) > Moved
            && Math.Max(Math.Abs(corner[0] + _about[0]), Math.Abs(corner[1] + _about[1])) > Distant;

        /// <summary>Whether the lines, taken by where they end, lead round in a loop.</summary>
        private bool Loops(List<Node> lines, double[] start)
        {
            var points = new List<double[]>();
            var group = new List<int>();

            int Root(double[] at)
            {
                int i = points.FindIndex(p => Length(p, at) <= Moved);

                if (i < 0)
                {
                    i = points.Count;
                    points.Add(at);
                    group.Add(i);
                }

                while (group[i] != i)
                {
                    i = group[i];
                }

                return i;
            }

            foreach (Node line in lines)
            {
                int one = Root(Place(line, 0, start)),
                    two = Root(Place(line, 1, start));

                if (one == two)
                {
                    return true;
                }

                group[one] = two;
            }

            return false;
        }

        /// <summary>
        /// Refuses, on an INSERT, a polyline of more than one segment that nothing but one turned distance constrains, more
        /// than 30 000 from nought: AutoCAD 2021 left such a polyline of five vertices 100 000 from nought as it was at every
        /// value set, where it moved it nearer.
        /// </summary>
        private void RefuseFreeAndDistant(double[] start)
        {
            if (
                !_placed
                || _rules.Exists(r => r.Variable == null && !Joins(r))
                || _rules.FindAll(r => r.Variable != null) is var dimensions && dimensions.Count != 1
                || dimensions[0].Class != "AcDistanceConstraint"
                || ToLine(dimensions[0])
                || _shapes.Count(s => s.Kind == Kind.Line && IsSegment(s)) < 2
            )
            {
                return;
            }

            Node one = dimensions[0].Ends[0],
                two = dimensions[0].Ends[1];

            if (one?.Kind != Kind.Point || two?.Kind != Kind.Point)
            {
                return;
            }

            double[] a = Point(one, start),
                b = Point(two, start);

            if (
                Math.Abs(a[0] - b[0]) > Moved
                && Math.Abs(a[1] - b[1]) > Moved
                && Math.Max(Math.Abs(a[0] + _about[0]), Math.Abs(a[1] + _about[1])) > Distant
            )
            {
                throw Undecided(_shapes.Find(s => s.Kind == Kind.Line));
            }
        }

        /// <summary>
        /// Refuses, in a block with a Fix, a line that runs on from a measured corner along the way the one distance moves its
        /// point, its far end free, where that point is the first of the two and the corner is the left one, or the lower
        /// where neither is left: AutoCAD 2021 took such a far end by what the point moved (see <see cref="Taken"/>), whether
        /// its corner is the one that moves or the one that stays. At the right corner, and with a Fix of the point that
        /// stays itself, it left the far end where the lines say: a box 100 by 60 set 130, on the block itself as on an INSERT.
        /// </summary>
        private void RefuseFixedEnds(double[] start, double[] solved)
        {
            if (
                !_rules.Exists(r => r.Class == "AcFixedConstraint")
                || !OneDistance(start, solved, out double[] moves, out double[] stays, out double[] by, out bool first)
                || !first
            )
            {
                return;
            }

            if (
                _rules.Exists(r =>
                    r.Class == "AcFixedConstraint"
                    && r.Links.Exists(n => n?.Kind == Kind.Point && Length(Point(n, start), stays) <= Moved)
                )
            )
            {
                return;
            }

            double[] low = Leftward(moves, stays) ? moves : stays;

            foreach (Node line in _shapes)
            {
                if (line.Kind != Kind.Line || !_rules.Exists(r => Directs(r) && r.Links.Contains(line)))
                {
                    continue;
                }

                double[] chord = Chord(line, start);

                if (Math.Abs(chord[0] * by[1] - chord[1] * by[0]) > Moved * Norm(chord))
                {
                    continue;
                }

                for (int end = 0; end < 2; end++)
                {
                    double[] at = Place(line, end, start);

                    if (FreeEnd(line, 1 - end) && Length(at, low) <= Moved && !FreeEnd(line, end))
                    {
                        throw Undecided(line);
                    }
                }
            }
        }

        /// <summary>
        /// Whether no other end is joined to an end of a line, by a coincidence or by ending there: one only laid on a line,
        /// as AUTOCONSTRAIN lays the end of a line collinear with another on it, is free to stay.
        /// </summary>
        private bool FreeEnd(Node line, int end)
        {
            double[] start = Local(_start);
            double[] at = Place(line, end, start);
            return !_rules.Exists(r =>
                    r.Class == "AcPointCoincidenceConstraint"
                    && r.Links.Exists(n => n.Kind == Kind.Point && n.Owner == line && n.PointType == end)
                )
                && !_shapes.Exists(other =>
                    other != line
                    && (IsWholeLine(other) || IsSegment(other))
                    && (Length(Place(other, 0, start), at) <= Moved || Length(Place(other, 1, start), at) <= Moved)
                );
        }

        /// <summary>
        /// Whether a line that is no arm of an angle stands parallel or square to the first or the second arm of it, free to
        /// turn: AutoCAD 2021 turned that arm and the line with it where the library turns the other arm.
        /// </summary>
        private bool Followed(Rule angle, bool second, double[] start)
        {
            Node Arm(bool other) =>
                angle.Class == "Ac3PointAngleConstraint"
                    ? angle.Links[other ? 2 : 1].Owner
                    : angle.Links[other ? 1 : 0];
            Node arm = Arm(second);
            List<Func<double[], double>> others = null;

            return _rules.Exists(r =>
            {
                if (
                    r.Class != "AcParallelConstraint" && r.Class != "AcPerpendicularConstraint"
                    || !r.Links.Contains(arm)
                )
                {
                    return false;
                }

                Node line = r.Links.Find(n => n != arm);

                if (line == null || line == Arm(!second))
                {
                    return false;
                }

                if (others == null)
                {
                    Dictionary<string, double> values = Values(
                        new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
                    );
                    others = Residuals(start, values, values, angle);
                }

                double[] way = Chord(line, start);
                return !FixedBy(others, start, Gradient(x => Sine(Chord(line, x), way), start));
            });
        }

        /// <summary>Whether a shape is a straight segment of a polyline.</summary>
        private bool IsSegment(Node shape) =>
            shape.Kind == Kind.Line
            && shape.Dependency != null
            && _file.ObjectItem(shape.Dependency) is DxfItem dependency
            && DxfDynamicProperties
                .Section(dependency.Groups, "AcDbAssocGeomDependency")
                .Exists(g => g.TypeCode == 1 && g.Value?.Trim() == "AcDbAssocEdgePersSubentId");

        /// <summary>Whether a shape is a LINE, not a segment of a polyline.</summary>
        private bool IsWholeLine(Node shape)
        {
            DxfItem dependency =
                shape.Kind == Kind.Line && shape.Dependency != null ? _file.ObjectItem(shape.Dependency) : null;

            return dependency != null
                && DxfDynamicProperties
                    .Section(dependency.Groups, "AcDbAssocGeomDependency")
                    .Exists(g => g.TypeCode == 1 && g.Value?.Trim() == "AcDbAssocSingleEdgePersSubentId");
        }

        /// <summary>
        /// The LINEs a line is joined with end to end, itself among them: null where one of them is no LINE, is the other side
        /// of the distance given, is held by a Fix, or is tied to anything outside them.
        /// </summary>
        private List<Node> Loose(Node line, Rule distance)
        {
            var joined = new List<Node> { line };

            for (int i = 0; i < joined.Count; i++)
            {
                foreach (Rule rule in _rules)
                {
                    if (rule.Class == "AcPointCoincidenceConstraint" && rule.Links.Exists(n => n.Owner == joined[i]))
                    {
                        joined.AddRange(rule.Links.Select(n => n.Owner).Where(o => !joined.Contains(o)).ToList());
                    }
                }
            }

            bool In(Node node) => node != null && joined.Contains(node.Kind == Kind.Point ? node.Owner : node);
            return
                joined.TrueForAll(IsWholeLine)
                && !distance.Links.Exists(n => n.Kind == Kind.Line && joined.Contains(n))
                && !_rules.Exists(r =>
                    r != distance
                    && r.Links.Exists(In)
                    && (r.Class == "AcFixedConstraint" || !r.Links.TrueForAll(n => n == null || In(n)))
                )
                ? joined
                : null;
        }

        /// <summary>
        /// Refuses a solution that stretches or turns a line, or moves an arc's end along it, where no constraint says so.
        /// AutoCAD 2021 stretched such a line in some blocks and carried it whole in others, by no rule its answers show: of 348
        /// values set on random outlines it drew 102 of the 228 such otherwise than the library would, and 1 of the other 118
        /// (review of cp1). The radii and the angles of arcs' ends no constraint fixes count as held, as it held them, but for the direction of
        /// a line.
        /// </summary>
        private void RefuseUndecided(
            double[] start,
            double[] solved,
            List<Func<double[], double>> used,
            List<Func<double[], double>> turns,
            Dictionary<List<Func<double[], double>>, Decomposition> decomposed,
            Dictionary<string, double> before,
            Dictionary<string, double> after
        )
        {
            Decomposition made = decomposed[used];

            Decomposition With(List<Func<double[], double>> extra)
            {
                List<Func<double[], double>> residuals = Residuals(start, before, after);
                residuals.AddRange(extra);
                return Decompose(Jacobian(residuals, start), residuals.Count);
            }

            var radii = new List<Func<double[], double>>(used);

            foreach (Node shape in _shapes)
            {
                int last =
                    shape.Kind == Kind.Arc ? 4
                    : shape.Kind == Kind.Circle ? 2
                    : 0;

                for (int k = 2; k <= last; k++)
                {
                    int unknown = shape.At + k;
                    var gradient = new double[start.Length];
                    gradient[unknown] = 1.0;

                    if (!made.Frees(gradient))
                    {
                        continue;
                    }

                    if (Math.Abs(solved[unknown] - start[unknown]) > Moved)
                    {
                        throw Undecided(shape);
                    }

                    radii.Add(x => x[unknown] - start[unknown]);
                }
            }

            Decomposition round = radii.Count > used.Count ? With(radii) : made;

            // Without the direction an aligned parameter keeps where nothing gives it one.
            Decomposition turning = radii.Exists(turns.Contains) ? With(radii.FindAll(e => !turns.Contains(e))) : round;

            foreach (Node shape in _shapes)
            {
                if (shape.Kind != Kind.Line && shape.Kind != Kind.Arc)
                {
                    continue;
                }

                double[] a = Place(shape, 0, start);
                double[] b = Place(shape, 1, start);
                double[] from = Minus(Place(shape, 0, solved), a);
                double[] to = Minus(Place(shape, 1, solved), b);
                double[] by = Minus(to, from);

                if (Norm(by) <= Moved)
                {
                    continue;
                }

                double[] longer = Gradient(x => Dot(Chord(shape, x), by), start);
                double[] way = Minus(b, a);

                if (
                    round.Frees(longer) && !Joined(round, start, solved, shape, from, to) && !Anchored(shape, from, to)
                    || (Norm(from) > Moved && Norm(to) > Moved && turning != round && turning.Frees(longer))
                    || (
                        shape.Kind == Kind.Line
                        && round != made
                        && made.Frees(Gradient(x => Sine(Chord(shape, x), way), start))
                        && !round.Frees(Gradient(x => Sine(Chord(shape, x), way), start))
                    )
                )
                {
                    throw Undecided(shape);
                }
            }
        }

        /// <summary>
        /// Whether the last line of a chain, held in the way it runs, is stretched along itself at its free end: AutoCAD 2021
        /// kept its end joined to the chain where a distance took the free one further along it. Where the moving end is joined
        /// to more lines it stretched now one and now another, so those are left refused; and where a line behind it may run
        /// any way, AutoCAD took the whole chain along instead (HD44).
        /// </summary>
        private bool Anchored(Node shape, double[] from, double[] to)
        {
            if (shape.Kind != Kind.Line || Norm(from) > Moved == Norm(to) > Moved)
            {
                return false;
            }

            int still = Norm(from) > Moved ? 1 : 0;
            double[] by = still == 1 ? from : to;
            double[] chord = Chord(shape, Local(_start));

            return Math.Abs(chord[0] * by[1] - chord[1] * by[0]) <= Moved * Norm(chord)
                && _rules.Exists(r => Directs(r) && r.Links.Contains(shape))
                && !_rules.Exists(r =>
                    r.Class == "AcPointCoincidenceConstraint"
                    && r.Links.Exists(point => point.Owner == shape && point.PointType == 1 - still)
                )
                && _shapes.Exists(other => other != shape && Meets(other))
                && _shapes
                    .FindAll(other => other != shape && Meets(other))
                    .TrueForAll(other =>
                        other.Kind == Kind.Line
                        && _rules.Exists(r => Directs(r) && r.Links.Contains(other))
                        && Math.Abs(Dot(Chord(other, Local(_start)), by)) <= Moved * Norm(by)
                    )
                && Chained()
                    .TrueForAll(other => _rules.Exists(r => Directs(r) && r.Links.Contains(other)) && Whole(other))
                && !Chained().Exists(Spare);

            // Another line of the chain that runs the same way, where a distance takes the stretched line from elsewhere: where
            // the last line runs back against it, or a Fix holds geometry and the distance is from a point, AutoCAD 2021
            // stretched the other, a lower riser of a stair; else the last line.
            bool Spare(Node other)
            {
                double[] its = Chord(other, Local(_start));

                return Math.Abs(its[0] * chord[1] - its[1] * chord[0]) <= Moved * Norm(chord)
                    && !Measured(other)
                    && !Measured(shape)
                    && (
                        Dot(chord, its) < 0.0
                        || !_rules.Exists(r => r.Class == "AcDistanceConstraint" && r.Links[0]?.Kind == Kind.Line)
                            && _rules.Exists(r => r.Class == "AcFixedConstraint")
                    );
            }

            // Whether a distance is that of a line, from one of its ends to the other.
            bool Measured(Node line) =>
                _rules.Exists(r =>
                    r.Class == "AcDistanceConstraint" && r.Links.TrueForAll(link => link == line || link?.Owner == line)
                );

            // Whether no edge of a polyline the network has no node for, a diagonal, follows an end of the line: AutoCAD 2021
            // moved the whole chain where one did. At the moving end it stretched the line all the same (a level edge before a
            // diagonal), but where a distance from a line, not from a point, took that end.
            bool Whole(Node line) =>
                Enumerable
                    .Range(0, 2)
                    .All(end =>
                    {
                        double[] at = Place(line, end, _start.ToArray());

                        if (
                            line == shape
                            && end == 1 - still
                            && !_rules.Exists(r => r.Class == "AcDistanceConstraint" && r.Links[0]?.Kind == Kind.Line)
                        )
                        {
                            return true;
                        }

                        return !_joints.Exists(joint => Length(joint, at) <= Moved)
                            || _shapes
                                .FindAll(other =>
                                    other.Kind == Kind.Line
                                    && (
                                        Length(Place(other, 0, _start.ToArray()), at) <= Moved
                                        || Length(Place(other, 1, _start.ToArray()), at) <= Moved
                                    )
                                )
                                .Count > 1;
                    });

            // The lines behind the one, joined end to end.
            List<Node> Chained()
            {
                double[] start = Local(_start);
                var reached = new List<Node> { shape };

                for (int i = 0; i < reached.Count; i++)
                {
                    for (int end = 0; end < 2; end++)
                    {
                        double[] at = Place(reached[i], end, start);
                        reached.AddRange(
                            _shapes.FindAll(other =>
                                other.Kind == Kind.Line
                                && !reached.Contains(other)
                                && (
                                    Length(Place(other, 0, start), at) <= Moved
                                    || Length(Place(other, 1, start), at) <= Moved
                                )
                            )
                        );
                    }
                }

                return reached;
            }

            bool Meets(Node other)
            {
                if (other.Kind != Kind.Line && other.Kind != Kind.Arc)
                {
                    return false;
                }

                double[] start = Local(_start);
                double[] at = Place(shape, still, start);
                return Length(Place(other, 0, start), at) <= Moved || Length(Place(other, 1, start), at) <= Moved;
            }
        }

        /// <summary>
        /// Refuses a solution that leaves behind, or takes only a part of the way, what a constraint ties to a point that moves
        /// and the constraints leave free to go with it. AutoCAD 2021 carried it whole in some blocks and left it in others: of
        /// what the library left so in random blocks it carried two of five (review 4 of cp1). It left it each time where the end
        /// of a line that is stretched moves along the tie, as a hole held at its distance from a plate's side alone.
        /// </summary>
        private void RefuseLeft(
            double[] start,
            double[] solved,
            Dictionary<string, double> before,
            Dictionary<string, double> after
        )
        {
            Decomposition standing = null;

            if (_shapes.Find(Tilts) is Node tilted)
            {
                throw Undecided(tilted);
            }

            foreach (
                Rule rule in _rules.FindAll(r => r.Links.Count > 1 && r.Links[1] != null && !Changed(r, before, after))
            )
            {
                // The two things tied, and the way the constraint does not let one go without the other.
                Node a = rule.Links[0];
                Node b = rule.Links[1];
                double[] said;

                switch (rule.Class)
                {
                    case "AcHorizontalConstraint":
                    case "AcVerticalConstraint":
                        said = new[] { -rule.Datum.Datum[1], rule.Datum.Datum[0] };
                        break;
                    case "AcDistanceConstraint" when a.Kind == Kind.Point && b.Kind == Kind.Point && !Ends(a, b):
                        said = rule.Along;
                        break;
                    case "AcTangentConstraint" when a.Kind != Kind.Line && b.Kind != Kind.Line:
                        said = null;
                        break;
                    case "AcPointCurveConstraint" when b.Kind == Kind.Line && a.Owner != b:
                        if (Slides(a, b))
                        {
                            throw Undecided(a.Owner);
                        }

                        double[] chord = Chord(b, start);
                        said = new[] { -chord[1], chord[0] };
                        break;
                    default:
                        continue;
                }

                Left(a, b);
                Left(b, a);

                void Left(Node driver, Node follower)
                {
                    double[] own = Spot(driver, start);
                    double[] by = Minus(Spot(driver, solved), own);
                    double[] left = Minus(by, Minus(Spot(follower, solved), Spot(follower, start)));

                    bool along = said != null && Math.Abs(Dot(by, said)) <= Moved * Norm(said);

                    // Along the tie, where a line that goes from there is stretched.
                    if (!(Norm(by) > Moved) || !(Norm(left) > Moved) || along && Stretches(own))
                    {
                        return;
                    }

                    List<Func<double[], double>> residuals = Residuals(start, before, after);
                    residuals.Add(x => Spot(driver, x)[0] - own[0]);
                    residuals.Add(x => Spot(driver, x)[1] - own[1]);
                    Decomposition held = Decompose(Jacobian(residuals, start), residuals.Count);

                    // Along the line tied to, itself stretched, its direction said: a side of AutoCAD's Hex Head Bolt grew at
                    // both its ends about the points on it. One free to turn it kept whole, a fillet of it made smaller.
                    if (
                        along
                        && follower.Kind == Kind.Line
                        && Longer(follower)
                        && !held.Frees(Gradient(x => Sine(Chord(follower, x), Chord(follower, start)), start))
                    )
                    {
                        return;
                    }

                    if (held.Frees(Gradient(x => Dot(Spot(follower, x), left), start)))
                    {
                        throw Undecided(
                            follower.Owner ?? (follower.Kind == Kind.Point ? driver.Owner ?? driver : follower)
                        );
                    }
                }
            }

            // Whether a point left where it was on a line both of whose ends go along it is free to go with one of them, the
            // line said by nothing that stands: AutoCAD 2021 then took the point as far as the line's end, and left it where
            // it was where a distance from a line held by a Fix says where the line stands.
            bool Slides(Node point, Node line)
            {
                double[] own = Chord(line, start);
                double[] square = { -own[1], own[0] };
                bool Goes(Func<double[], double[]> at) =>
                    Math.Abs(Dot(Minus(at(solved), at(start)), own)) > Moved * Norm(own);

                if (Goes(x => Point(point, x)) || !Goes(x => Place(line, 0, x)) || !Goes(x => Place(line, 1, x)))
                {
                    return false;
                }

                return Standing().Frees(Gradient(x => Dot(Point(point, x), own), start))
                    && Standing().Frees(Gradient(x => Dot(Place(line, 0, x), square), start));
            }

            // Whether a side of a fillet that grows or shrinks is free to turn about one end said across it: AutoCAD 2021 kept
            // the other end where it was and gave the fillet another radius, in 66 of 66 sets, and not where neither is said.
            bool Tilts(Node line)
            {
                if (
                    line.Kind != Kind.Line
                    || !Longer(line)
                    || !_rules.Exists(r =>
                        r.Class == "AcTangentConstraint"
                        && r.Links.Contains(line)
                        && r.Links.Exists(link => link.Kind == Kind.Arc)
                    )
                )
                {
                    return false;
                }

                double[] own = Chord(line, start);
                double[] square = { -own[1], own[0] };
                return Standing().Frees(Gradient(x => Sine(Chord(line, x), own), start))
                    && Standing().Frees(Gradient(x => Dot(Place(line, 0, x), square), start))
                        != Standing().Frees(Gradient(x => Dot(Place(line, 1, x), square), start));
            }

            // What the constraints leave free where the lines a Fix holds keep their ends too.
            Decomposition Standing()
            {
                if (standing == null)
                {
                    List<Func<double[], double>> residuals = Residuals(start, before, after);

                    foreach (
                        Rule rule in _rules.FindAll(r => r.Class == "AcFixedConstraint" && Is(r.Links[0], Kind.Line))
                    )
                    {
                        for (int k = 0; k < 4; k++)
                        {
                            int unknown = rule.Links[0].At + k;
                            residuals.Add(x => x[unknown] - start[unknown]);
                        }
                    }

                    standing = Decompose(Jacobian(residuals, start), residuals.Count);
                }

                return standing;
            }

            // Where a point is, the centre of an arc or a circle, and of a line the end that moves less.
            double[] Spot(Node node, double[] x)
            {
                if (node.Kind == Kind.Point)
                {
                    return Point(node, x);
                }

                if (node.Kind != Kind.Line)
                {
                    return Centre(node, x);
                }

                double Goes(int end) => Length(Place(node, end, solved), Place(node, end, start));
                return Place(node, Goes(1) < Goes(0) ? 1 : 0, x);
            }

            // The two ends of one line or arc: its own length, and how it turns is said above.
            bool Ends(Node one, Node two) =>
                _shapes.Exists(shape =>
                    (shape.Kind == Kind.Line || shape.Kind == Kind.Arc)
                    && Enumerable
                        .Range(0, 2)
                        .Any(end =>
                            Length(Place(shape, end, start), Point(one, start)) <= Moved
                            && Length(Place(shape, 1 - end, start), Point(two, start)) <= Moved
                        )
                );

            bool Stretches(double[] corner) =>
                _shapes.Exists(shape =>
                    shape.Kind == Kind.Line
                    && Enumerable.Range(0, 2).Any(end => Length(Place(shape, end, start), corner) <= Moved)
                    && Longer(shape)
                );

            bool Longer(Node line) => Length(Chord(line, solved), Chord(line, start)) > Moved;
        }

        /// <summary>
        /// Values refused because blocks of this kind were measured to be drawn otherwise by AutoCAD 2021 (review of G23, eight
        /// sets of measured values, about 8,700), and no rule was found: each condition is that of one or a few of them, and as
        /// narrow as the right ones beside them allow. A side is a LINE or segment that stands in a loop of them, a hung line
        /// one that stands in none.
        /// </summary>
        private void RefuseMeasured(
            double[] start,
            double[] solved,
            Dictionary<string, double> before,
            Dictionary<string, double> after
        )
        {
            List<Rule> distances = _rules.FindAll(rule => rule.Class == "AcDistanceConstraint");
            List<Rule> changed = distances.FindAll(rule => Changed(rule, before, after));

            if (changed.Count == 0)
            {
                return;
            }

            List<Node> lines = _shapes.FindAll(shape => shape.Kind == Kind.Line);
            List<Node> sides = Looped(lines, start);
            List<Node> hung = lines.FindAll(line => !sides.Contains(line));
            // Each hung line's end inside a side, with the side.
            var inside = new List<Tuple<Node, int, Node>>();

            foreach (Node line in hung)
            {
                for (int end = 0; end < 2; end++)
                {
                    foreach (Node side in sides)
                    {
                        if (!Corner(Place(line, end, start)) && Within(Place(line, end, start), side))
                        {
                            inside.Add(Tuple.Create(line, end, side));
                        }
                    }
                }
            }

            bool fix = _rules.Exists(r => r.Class == "AcFixedConstraint");
            bool center = _rules.Exists(r => r.Class.IndexOf("Center", StringComparison.Ordinal) >= 0);
            // The rules first: whether a line is a segment is read from the file.
            bool collinearOfSegments =
                _rules.Exists(r => r.Class.IndexOf("inear", StringComparison.Ordinal) >= 0) && lines.Exists(IsSegment);
            bool toLine = changed.Exists(ToLine);
            List<Rule> equals = _rules.FindAll(r => r.Class.StartsWith("AcEqual", StringComparison.Ordinal));
            bool equalStretched = equals.Exists(r => r.Links.Exists(n => Of(n).Kind == Kind.Line && Stretched(Of(n))));
            bool equalHung = equals.Exists(r => r.Links.Exists(n => hung.Contains(Of(n))));
            bool equalBoth = equals.Exists(r =>
                r.Links.Exists(n => hung.Contains(Of(n))) && r.Links.Exists(n => sides.Contains(Of(n)))
            );
            bool collinearHung = _rules.Exists(r =>
                (r.Class == "AcColinearConstraint" || r.Class == "AcCollinearConstraint")
                && r.Links.Exists(n => hung.Contains(Of(n)))
            );

            // A hung line in one with a side that moves, an end of it inside the side (W26, W344, N348).
            bool inLine = inside.Exists(i => InLine(i.Item1, i.Item3));
            bool inLineMoving = inside.Exists(i =>
                InLine(i.Item1, i.Item3) && (Moves(i.Item3, 0) || Moves(i.Item3, 1))
            );
            bool past = inside.Exists(i => Passed(i.Item1, i.Item2, i.Item3));

            // What each run of joined hung lines hangs by: whether at a corner and inside a side at once, or twice inside.
            bool cornerAndInside = false,
                twiceInside = false;
            var seen = new HashSet<Node>();

            foreach (Node first in hung)
            {
                if (!seen.Add(first))
                {
                    continue;
                }

                var run = new List<Node> { first };

                for (int i = 0; i < run.Count; i++)
                {
                    foreach (Node line in hung)
                    {
                        if (!seen.Contains(line) && Meets(run[i], line))
                        {
                            seen.Add(line);
                            run.Add(line);
                        }
                    }
                }

                var at = new List<double[]>();

                foreach (Tuple<Node, int, Node> i in inside.Where(i => run.Contains(i.Item1)))
                {
                    double[] point = Place(i.Item1, i.Item2, start);

                    if (!at.Exists(q => Length(q, point) <= Moved))
                    {
                        at.Add(point);
                    }
                }

                cornerAndInside |=
                    at.Count >= 1 && run.Exists(l => Corner(Place(l, 0, start)) || Corner(Place(l, 1, start)));
                twiceInside |= at.Count >= 2;
            }

            bool across = !_rules.Exists(r =>
                r.Class == "AcFixedConstraint"
                || r.Class == "AcHorizontalConstraint"
                || r.Class == "AcVerticalConstraint"
            );

            bool refused =
                (equals.Count > 0 && fix && (collinearHung || equalStretched))
                || (equalStretched && equalHung)
                || (equals.Count > 0 && inLineMoving)
                || (distances.Count > 1 && inLineMoving && cornerAndInside && changed.TrueForAll(AlongInside))
                || (collinearOfSegments && _rules.Exists(r => r.Class == "AcMidPointConstraint"))
                || (
                    across
                    && (collinearOfSegments || center)
                    && sides.Count > 4
                    && changed.Exists(d => sides.Contains(Of(d.Links[0])) && sides.Contains(Of(d.Links[1])))
                )
                || (toLine && equalBoth)
                || (distances.Count > 1 && collinearOfSegments && past)
                || (center && !inLine && inside.Exists(i => Stretched(i.Item3)))
                || Retraced()
                || (distances.Count == 1 && changed.Exists(Given))
                || changed.Exists(d => Extended(d, twiceInside));

            if (refused)
            {
                throw new NotSupportedException(
                    "The constraints of the block "
                        + _block
                        + " at these values are of a kind AutoCAD 2021 was measured to draw otherwise than the library's rules: constrain what hangs on the geometry too."
                );
            }

            Node Of(Node n) => n.Kind == Kind.Point ? n.Owner : n;
            bool Moves(Node line, int end) => Length(Place(line, end, solved), Place(line, end, start)) > Moved;
            bool Stretched(Node line) => Math.Abs(Norm(Chord(line, solved)) - Norm(Chord(line, start))) > Moved;

            // How far a point stands off a side's line, and how far along it from the side's start.
            double Off(double[] point, Node side) => Math.Abs(Across(side, point, start));
            double Along(double[] point, Node side) =>
                Dot(Minus(point, Place(side, 0, start)), Chord(side, start)) / Norm(Chord(side, start));
            bool Within(double[] point, Node side) =>
                Off(point, side) <= Moved
                && Along(point, side) > Moved
                && Along(point, side) < Norm(Chord(side, start)) - Moved;
            bool InLine(Node line, Node side) =>
                Off(Place(line, 0, start), side) <= Moved && Off(Place(line, 1, start), side) <= Moved;
            bool Ends(Node line, double[] point) =>
                Length(Place(line, 0, start), point) <= Moved || Length(Place(line, 1, start), point) <= Moved;
            bool Meets(Node one, Node two) => Ends(two, Place(one, 0, start)) || Ends(two, Place(one, 1, start));
            bool Corner(double[] point) => sides.Exists(side => Ends(side, point));

            // Whether an end inside a side is left past the side's end as the side shrinks (RV581, RV813).
            bool Passed(Node line, int end, Node side)
            {
                double length = Norm(Chord(side, start));
                double along = Along(Place(line, end, start), side);
                double held =
                    !Moves(side, 0) ? along
                    : !Moves(side, 1) ? length - along
                    : Math.Max(along, length - along);
                return Norm(Chord(side, solved)) < held;
            }

            // Whether every end inside a side is on a side the distance runs along.
            bool AlongInside(Rule distance) =>
                distance.Ends == null
                || inside.TrueForAll(i =>
                    Math.Abs(
                        Sine(
                            Chord(i.Item3, start),
                            Minus(Point(distance.Ends[1], start), Point(distance.Ends[0], start))
                        )
                    ) <= 1E-6
                );

            // Two segments over one another, a hung polyline gone back along itself: an end of them inside another line that
            // is left past its end (RV813).
            bool Retraced()
            {
                List<Node> back = lines.FindAll(l =>
                    lines.Exists(m => m != l && Ends(m, Place(l, 0, start)) && Ends(m, Place(l, 1, start)))
                );
                return back.Exists(line =>
                    lines.Exists(side =>
                        !back.Contains(side)
                        && (
                            Within(Place(line, 0, start), side) && Passed(line, 0, side)
                            || Within(Place(line, 1, start), side) && Passed(line, 1, side)
                        )
                    )
                );
            }

            // Both points of the only distance on one fixed side, the first of them a hung line's (DR132, DR222, RV397).
            bool Given(Rule distance)
            {
                Node one = distance.Links[0],
                    two = distance.Links[1];
                return one.Kind == Kind.Point
                    && two.Kind == Kind.Point
                    && hung.Contains(one.Owner)
                    && _rules.Exists(r =>
                        r.Class == "AcFixedConstraint"
                        && sides.Contains(r.Links[0])
                        && Off(Point(one, start), r.Links[0]) <= Moved
                        && Off(Point(two, start), r.Links[0]) <= Moved
                    );
            }

            // A hung line going on from a corner of a side the distance runs along, in one with that side (RV582, GV146,
            // GV151, DR16, GV394).
            bool Extended(Rule distance, bool twice)
            {
                double[] way = Minus(Point(distance.Ends[1], solved), Point(distance.Ends[0], solved));
                double[] was = Minus(Point(distance.Ends[1], start), Point(distance.Ends[0], start));
                way = Norm(was) > 0.0 ? was : way;
                bool Runs(Node side) => Math.Abs(Sine(Chord(side, start), way)) <= 1E-6;
                bool onSide = inside.Exists(i => Runs(i.Item3));
                bool offSide = inside.Exists(i => !Runs(i.Item3));

                foreach (Node side in sides.Where(Runs))
                {
                    foreach (Node line in hung)
                    {
                        for (int end = 0; end < 2; end++)
                        {
                            double[] corner = Place(line, end, start),
                                far = Place(line, 1 - end, start);

                            if (
                                !Ends(side, corner)
                                || Off(far, side) > Moved
                                || (Along(far, side) > -Moved && Along(far, side) < Norm(Chord(side, start)) + Moved)
                            )
                            {
                                continue;
                            }

                            // A run that hangs twice inside sides, one of them across the distance.
                            if (twice && offSide)
                            {
                                return true;
                            }

                            // Measured to a line, the side going on a polyline with a collinear constraint, or the point at
                            // the corner moved.
                            if (
                                ToLine(distance)
                                && (
                                    collinearOfSegments
                                    || distance.Ends.Any(n =>
                                        Length(Point(n, start), corner) <= Moved
                                        && Length(Point(n, solved), Point(n, start)) > Moved
                                    )
                                )
                            )
                            {
                                return true;
                            }

                            // A fix square to the side that holds the corner the line goes on from.
                            if (
                                onSide
                                && _rules.Exists(r =>
                                    r.Class == "AcFixedConstraint"
                                    && r.Links[0].Kind == Kind.Line
                                    && Math.Abs(Cosine(Chord(r.Links[0], start), Chord(side, start))) <= 1E-6
                                    && Ends(r.Links[0], corner)
                                )
                            )
                            {
                                return true;
                            }
                        }
                    }
                }

                return false;
            }
        }

        // The lines that stand in a loop: whose two ends are joined by other lines too.
        private static List<Node> Looped(List<Node> lines, double[] start)
        {
            // Each line's ends as numbers of the places they stand at, and the lines at each place.
            var places = new List<double[]>();
            var ends = new int[lines.Count, 2];
            var at = new List<List<int>>();

            for (int i = 0; i < lines.Count; i++)
            {
                for (int end = 0; end < 2; end++)
                {
                    double[] point = Place(lines[i], end, start);
                    int place = places.FindIndex(q => Length(q, point) <= Moved);

                    if (place < 0)
                    {
                        place = places.Count;
                        places.Add(point);
                        at.Add(new List<int>());
                    }

                    ends[i, end] = place;
                    at[place].Add(i);
                }
            }

            var looped = new List<Node>();

            for (int i = 0; i < lines.Count; i++)
            {
                var reached = new bool[places.Count];
                var next = new Stack<int>();
                reached[ends[i, 0]] = true;
                next.Push(ends[i, 0]);

                while (next.Count > 0 && !reached[ends[i, 1]])
                {
                    int place = next.Pop();

                    foreach (int other in at[place])
                    {
                        int far = ends[other, 0] == place ? ends[other, 1] : ends[other, 0];

                        if (other != i && !reached[far])
                        {
                            reached[far] = true;
                            next.Push(far);
                        }
                    }
                }

                if (reached[ends[i, 1]])
                {
                    looped.Add(lines[i]);
                }
            }

            return looped;
        }

        private NotSupportedException Undecided(Node shape)
        {
            double[] own = _start.ToArray();
            string At(double[] point) => "(" + Written(point[0]) + ", " + Written(point[1]) + ")";
            return new NotSupportedException(
                "The constraints of the block "
                    + _block
                    + " do not say what becomes of the "
                    + (
                        shape.Kind == Kind.Circle
                            ? "circle about " + At(Centre(shape, own))
                            : (shape.Kind == Kind.Arc ? "arc" : "line")
                                + " from "
                                + At(Place(shape, 0, own))
                                + " to "
                                + At(Place(shape, 1, own))
                    )
                    + " at these values, and AutoCAD 2021 follows no rule the library knows there: constrain it too."
            );
        }

        /// <summary>
        /// Whether a stretched line, its ends on other lines but at no corner of them, stays at its other end with geometry that
        /// stands: whether another line the constraints leave free to stretch ties what stays with it to a point they place, and
        /// which stays too. AutoCAD 2021 stretched such a line each time, as the walls of its Concrete Pipe sample and 94 of 94
        /// rails between three plates, and carried it each time where nothing tied it so (review of cp1).
        /// </summary>
        private bool Joined(Decomposition made, double[] start, double[] solved, Node shape, double[] from, double[] to)
        {
            if (
                Norm(from) > Moved == Norm(to) > Moved
                || _rules.Exists(r =>
                    r.Class == "AcPointCoincidenceConstraint" && r.Links.Exists(point => point.Owner == shape)
                )
            )
            {
                return false;
            }

            double[] way = Norm(from) > Moved ? from : to;
            double[] Pushed(Func<double[], double[]> point) => Gradient(x => Dot(point(x), way), start);
            double[] push = made.Free(
                Norm(from) > Moved ? Pushed(x => Place(shape, 1, x)) : Pushed(x => Place(shape, 0, x))
            );

            return _shapes.Exists(other =>
            {
                if (other == shape || other.Kind != Kind.Line)
                {
                    return false;
                }

                double along = 0.0;
                double[] chord = Pushed(x => Chord(other, x));

                for (int j = 0; j < push.Length; j++)
                {
                    along += chord[j] * push[j];
                }

                return Math.Abs(along) > 1E-6 * Norms(chord) * Norms(push) && (Stands(0) || Stands(1));

                bool Stands(int end) =>
                    Math.Abs(Dot(Minus(Place(other, end, solved), Place(other, end, start)), way)) <= Moved * Norm(way)
                    && !made.Frees(Pushed(x => Place(other, end, x)));
            });
        }

        /// <summary>Whether the constraints hold geometry of one of the entities of the handles given.</summary>
        internal bool Ties(IEnumerable<string> entities)
        {
            var held = new HashSet<string>(entities, StringComparer.OrdinalIgnoreCase);
            return held.Count > 0 && _shapes.Exists(s => EntityOf(s) is DxfItem entity && held.Contains(entity.Handle));
        }

        /// <summary>Whether a constraint ties one of the entities of the handles given to an entity that is none of them.</summary>
        internal bool Parts(IEnumerable<string> entities)
        {
            var held = new HashSet<string>(entities, StringComparer.OrdinalIgnoreCase);
            return _rules.Exists(r =>
            {
                List<string> tied = r
                    .Links.ConvertAll(n => EntityOf(n?.Kind == Kind.Point ? n.Owner : n)?.Handle)
                    .FindAll(h => h != null);
                return tied.Exists(held.Contains) && !tied.TrueForAll(held.Contains);
            });
        }

        /// <summary>The start (0) or the end (1) of a line or an arc.</summary>
        private static double[] Place(Node shape, int end, double[] x) =>
            shape.Kind == Kind.Line ? new[] { x[shape.At + 2 * end], x[shape.At + 2 * end + 1] } : End(shape, end, x);

        /// <summary>From the start of a line or an arc to its end.</summary>
        private static double[] Chord(Node shape, double[] x) => Minus(Place(shape, 1, x), Place(shape, 0, x));

        /// <summary>The start (0) or the end (1) of an arc.</summary>
        private static double[] End(Node arc, int which, double[] x)
        {
            double angle = x[arc.At + 3 + which];
            return new[]
            {
                x[arc.At] + x[arc.At + 2] * Math.Cos(angle),
                x[arc.At + 1] + x[arc.At + 2] * Math.Sin(angle),
            };
        }

        /// <summary>
        /// Solves the equations of the constraints and those given, from the block's own geometry, the unknowns they leave
        /// free held, whether any is so; null where Newton's method does not meet them. The decomposition of the equations and
        /// those given at the block's own geometry is read from those given by the list of the equations given, where made
        /// before, and put there where not; a stage that holds nothing more reads the one before's.
        /// </summary>
        private double[] Attempt(
            double[] start,
            Dictionary<string, double> before,
            Dictionary<string, double> after,
            List<Func<double[], double>> extra,
            bool staged,
            Dictionary<List<Func<double[], double>>, Decomposition> decomposed,
            out bool freed,
            ICollection<Node> unheld = null
        )
        {
            List<Func<double[], double>> residuals = Residuals(start, before, after);
            int own = residuals.Count;
            residuals.AddRange(extra);
            int held = residuals.Count;

            // The unknowns the constraints leave free about the block's own geometry (the null space of their Jacobian there)
            // are held where they are: a solution that keeps them is the one AutoCAD's least change gave in every sample. A
            // construction line's two points, free to slide along it, are not: it is drawn nowhere. Staged, the radii are held
            // first, the angles of the arcs' ends next and the rest last, each stage of the null space left by those before,
            // as AutoCAD 2021 kept the fillets of its Hex Head Bolt whole and moved their centres (plugin D27b).
            var stage = new int[start.Length];

            foreach (Node shape in _shapes)
            {
                int count =
                    shape.Kind == Kind.Arc ? 5
                    : shape.Kind == Kind.Circle ? 3
                    : 4;

                for (int k = 0; k < count; k++)
                {
                    stage[shape.At + k] =
                        shape.Kind == Kind.Construction || unheld?.Contains(shape) == true ? -1
                        : !staged ? 0
                        : k == 2 && shape.Kind != Kind.Line ? 0
                        : k >= 3 && shape.Kind == Kind.Arc ? 1
                        : 2;
                }
            }

            Decomposition made = null;

            for (int now = 0; now <= (staged ? 2 : 0); now++)
            {
                if (now == 0 && decomposed.TryGetValue(extra, out Decomposition cached))
                {
                    made = cached;
                }
                else if (made == null || made.Rows != residuals.Count)
                {
                    made = Decompose(Jacobian(residuals, start), residuals.Count);

                    if (now == 0)
                    {
                        decomposed[extra] = made;
                    }
                }

                for (int j = 0; j < start.Length; j++)
                {
                    if (stage[j] != now)
                    {
                        continue;
                    }

                    if (Math.Sqrt(made.Weight(j)) > 1E-6)
                    {
                        int unknown = j;
                        double was = start[j];
                        residuals.Add(x => x[unknown] - was);
                    }
                }
            }

            freed = residuals.Count > held;
            double[] solved = Newton(residuals, start);
            double turn = Turned();
            return turn > 30.0 ? Nearest(Stepped((int)Math.Ceiling(turn / 30.0))) : solved;

            // How far, in degrees, an angle changes, or the solution turns a line of a block that has one.
            double Turned()
            {
                double most = 0.0;

                if (_rules.Exists(IsAngle))
                {
                    _rules
                        .FindAll(IsAngle)
                        .ForEach(rule => most = Math.Max(most, Math.Abs(Change(rule.Variable.Name))));

                    foreach (Node line in _shapes.FindAll(s => solved != null && s.Kind == Kind.Line))
                    {
                        double cosine = Cosine(Direction(line, start), Direction(line, solved));
                        most = Math.Max(most, Math.Acos(Math.Max(-1.0, Math.Min(1.0, cosine))) * 180.0 / Math.PI);
                    }
                }

                return most;
            }

            // The answer the geometry turns to, where no other moves it less: a loop of lines has two where a corner may stand on
            // either side, and AutoCAD 2021 took now the one and now the other (review of cp1).
            double[] Nearest(double[] stepped)
            {
                var answers = new List<double[]> { solved, stepped };
                answers.RemoveAll(x => x == null);
                double[] near = answers.LastOrDefault();

                if (near == null)
                {
                    return null;
                }

                foreach (double[] other in answers.Concat(Mirrored(near).Select(turned => Newton(residuals, turned))))
                {
                    if (other != null && Way(other) < Way(near) - Moved)
                    {
                        throw new NotSupportedException(
                            "The constraints of the block "
                                + _block
                                + " can be met in two ways at these values, and AutoCAD 2021 follows no rule the library knows there: constrain it too."
                        );
                    }
                }

                return near;

                double Way(double[] x) =>
                    _shapes
                        .FindAll(shape => shape.Kind != Kind.Construction)
                        .Sum(shape =>
                            Math.Pow(x[shape.At] - start[shape.At], 2)
                            + Math.Pow(x[shape.At + 1] - start[shape.At + 1], 2)
                            + (
                                shape.Kind == Kind.Line
                                    ? Math.Pow(x[shape.At + 2] - start[shape.At + 2], 2)
                                        + Math.Pow(x[shape.At + 3] - start[shape.At + 3], 2)
                                    : 0.0
                            )
                        );
            }

            // The geometry with one corner of two lines, one of which moved, on the other side: of the straight line between
            // their other ends, or of the foot of one's other end on the other line.
            IEnumerable<double[]> Mirrored(double[] x)
            {
                List<Node> lines = _shapes.FindAll(shape => shape.Kind == Kind.Line);
                List<bool> moved = lines.ConvertAll(line =>
                    Enumerable.Range(line.At, 4).Any(k => Math.Abs(x[k] - start[k]) > Moved)
                );

                for (int i = 0; i < lines.Count; i++)
                {
                    for (int j = i + 1; j < lines.Count; j++)
                    {
                        if (!moved[i] && !moved[j])
                        {
                            continue;
                        }

                        for (int ends = 0; ends < 4; ends++)
                        {
                            int p = lines[i].At + 2 * (ends / 2),
                                q = lines[j].At + 2 * (ends % 2);
                            double[] corner = { x[p], x[p + 1] };

                            if (Length(corner, new[] { x[q], x[q + 1] }) > Moved)
                            {
                                continue;
                            }

                            double[] a = Place(lines[i], 1 - ends / 2, x),
                                b = Place(lines[j], 1 - ends % 2, x);

                            foreach (
                                double[] to in new[]
                                {
                                    Across(corner, a, b),
                                    About(corner, Foot(a, b, corner)),
                                    About(corner, Foot(b, a, corner)),
                                }
                            )
                            {
                                var turned = (double[])x.Clone();
                                turned[p] = turned[q] = to[0];
                                turned[p + 1] = turned[q + 1] = to[1];
                                yield return turned;
                            }
                        }
                    }
                }

                double[] About(double[] point, double[] centre) =>
                    new[] { 2 * centre[0] - point[0], 2 * centre[1] - point[1] };

                double[] Across(double[] point, double[] a, double[] b) => About(point, Foot(point, a, b));

                double[] Foot(double[] point, double[] a, double[] b)
                {
                    double[] way = Minus(b, a);
                    double square = Dot(way, way);
                    double along = square > 0.0 ? Dot(Minus(point, a), way) / square : 0.0;
                    return new[] { a[0] + along * way[0], a[1] + along * way[1] };
                }
            }

            // By steps of a twelfth of a turn: at once, Newton's method does not always come round to a large turn.
            double[] Stepped(int steps)
            {
                double[] x = start;

                for (int step = 1; step <= steps && x != null; step++)
                {
                    double part = (double)step / steps;
                    List<Func<double[], double>> equations =
                        step == steps
                            ? residuals
                            : Residuals(
                                    start,
                                    before,
                                    before.ToDictionary(
                                        v => v.Key,
                                        v => v.Value + part * Change(v.Key),
                                        StringComparer.OrdinalIgnoreCase
                                    )
                                )
                                .Concat(residuals.Skip(own))
                                .ToList();
                    x = Newton(equations, x);
                }

                return x;
            }

            // An angle the shorter way round.
            double Change(string name) =>
                _rules.Exists(rule => IsAngle(rule) && rule.Variable.Name == name)
                    ? Math.IEEERemainder(after[name] - before[name], 360.0)
                    : after[name] - before[name];
        }

        private static bool Near(double a, double b) => Math.Abs(a - b) <= 1E-12 * Math.Max(1.0, Math.Abs(a));

        /// <summary>
        /// The values of the numeric variables: those given, the others the network's, an expression worked out where a
        /// variable has one; whether each is whole put in the dictionary given, where one is.
        /// </summary>
        private Dictionary<string, double> Values(
            IDictionary<string, double> given,
            Dictionary<string, bool> wholes = null
        )
        {
            var values = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            wholes = wholes ?? new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

            foreach (Variable variable in _variables)
            {
                if (variable.Value is double value)
                {
                    values[variable.Name] = value;
                    wholes[variable.Name] = variable.IsWhole;
                }
            }

            var worked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (Variable variable in _variables)
            {
                if (variable.Value is double)
                {
                    Value(variable, given, values, wholes, worked, 0);
                }
            }

            return values;
        }

        private double Value(
            Variable variable,
            IDictionary<string, double> given,
            Dictionary<string, double> values,
            Dictionary<string, bool> wholes,
            HashSet<string> worked,
            int depth
        )
        {
            if (given.TryGetValue(variable.Name, out double set))
            {
                wholes[variable.Name] = Written(set).IndexOfAny(new[] { '.', 'e' }) < 0;
                return values[variable.Name] = set;
            }

            if (!variable.Worked || worked.Contains(variable.Name))
            {
                return values[variable.Name];
            }

            if (depth > _variables.Count)
            {
                throw new NotSupportedException(
                    "The variable " + variable.Name + " of the block " + _block + " is worked out from itself."
                );
            }

            double result = DxfConstraintExpression.Evaluate(
                variable.Expression,
                name =>
                {
                    Variable used = _variables.Find(v =>
                        string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase)
                    );

                    if (used == null || !(used.Value is double))
                    {
                        throw new NotSupportedException(
                            "The expression "
                                + variable.Expression
                                + " of the block "
                                + _block
                                + " names "
                                + name
                                + ", no variable of a number of it."
                        );
                    }

                    return Value(used, given, values, wholes, worked, depth + 1);
                },
                name => wholes.TryGetValue(name, out bool whole) && whole,
                out bool isWhole
            );

            worked.Add(variable.Name);
            wholes[variable.Name] = isWhole;
            return values[variable.Name] = result;
        }

        /// <summary>
        /// The equations of the constraints, each nought where its constraint is met, at the values after; a sign or a side
        /// each takes (a distance along its direction, the side of a line an arc touches, how an angle is read) from the
        /// block's own geometry at the values before. One constraint may be left out.
        /// </summary>
        private List<Func<double[], double>> Residuals(
            double[] start,
            Dictionary<string, double> before,
            Dictionary<string, double> after,
            Rule without = null
        )
        {
            var residuals = new List<Func<double[], double>>();

            foreach (Rule rule in _rules.FindAll(r => r != without))
            {
                Node a = rule.Links.Count > 0 ? rule.Links[0] : null;
                Node b = rule.Links.Count > 1 ? rule.Links[1] : null;

                switch (rule.Class)
                {
                    case "AcPointCurveConstraint":
                        if (a.Owner == b)
                        {
                            break;
                        }

                        if (b.Kind == Kind.Line || b.Kind == Kind.Construction)
                        {
                            residuals.Add(x => Across(b, Point(a, x), x));
                        }
                        else
                        {
                            residuals.Add(x => Length(Point(a, x), Centre(b, x)) - x[b.At + 2]);
                        }

                        break;
                    case "AcPointCoincidenceConstraint":
                        residuals.Add(x => Point(a, x)[0] - Point(b, x)[0]);
                        residuals.Add(x => Point(a, x)[1] - Point(b, x)[1]);
                        break;
                    case "AcParallelConstraint":
                        residuals.Add(x => Sine(Direction(a, x), Direction(b, x)));
                        break;
                    case "AcHorizontalConstraint":
                    case "AcVerticalConstraint":
                        Node datum = rule.Datum;

                        if (b == null)
                        {
                            residuals.Add(x => Sine(Direction(a, x), Direction(datum, x)));
                        }
                        else
                        {
                            // Between two points: the second no further across the datum than the first.
                            double[] way = datum.Datum;
                            residuals.Add(x =>
                                (
                                    way[0] * (Point(b, x)[1] - Point(a, x)[1])
                                    - way[1] * (Point(b, x)[0] - Point(a, x)[0])
                                ) / Norm(way)
                            );
                        }

                        break;
                    case "AcPerpendicularConstraint":
                        residuals.Add(x => Cosine(Direction(a, x), Direction(b, x)));
                        break;
                    case "AcColinearConstraint":
                        residuals.Add(x => Sine(Direction(a, x), Direction(b, x)));
                        residuals.Add(x => Across(a, new[] { x[b.At], x[b.At + 1] }, x));
                        break;
                    case "AcEqualLengthConstraint":
                        residuals.Add(x => Norm(Direction(a, x)) - Norm(Direction(b, x)));
                        break;
                    case "AcEqualRadiusConstraint":
                        residuals.Add(x => x[a.At + 2] - x[b.At + 2]);
                        break;
                    case "AcConcentricConstraint":
                        residuals.Add(x => x[a.At] - x[b.At]);
                        residuals.Add(x => x[a.At + 1] - x[b.At + 1]);
                        break;
                    case "AcMidPointConstraint":
                        if (a.Owner == b && a.PointType == 2)
                        {
                            break;
                        }

                        residuals.Add(x => Point(a, x)[0] - Spot(b, x)[0]);
                        residuals.Add(x => Point(a, x)[1] - Spot(b, x)[1]);
                        break;
                    case "AcCenterPointConstraint":
                        if (a.Owner == b && a.PointType == 3)
                        {
                            break;
                        }

                        residuals.Add(x => Point(a, x)[0] - x[b.At]);
                        residuals.Add(x => Point(a, x)[1] - x[b.At + 1]);
                        break;
                    case "AcFixedConstraint":
                        if (a.Kind == Kind.Line)
                        {
                            // A Fix on a line holds the straight line it lies on; its ends may slide along it, as AutoCAD 2021
                            // slid them when a distance between them was set.
                            double[] from = Place(a, 0, start);
                            double[] way = Chord(a, start);
                            double length = Norm(way);

                            for (int end = 0; end < 2; end++)
                            {
                                int which = end;
                                residuals.Add(x =>
                                    (
                                        way[0] * (Place(a, which, x)[1] - from[1])
                                        - way[1] * (Place(a, which, x)[0] - from[0])
                                    ) / length
                                );
                            }
                        }
                        else if (a.Kind == Kind.Arc || a.Kind == Kind.Circle)
                        {
                            // On an arc or a circle, its centre and radius; an arc's ends may slide round it.
                            for (int k = 0; k < 3; k++)
                            {
                                int unknown = a.At + k;
                                double own = start[unknown];
                                residuals.Add(x => x[unknown] - own);
                            }
                        }
                        else
                        {
                            foreach (Node point in rule.Links)
                            {
                                double[] own = Point(point, start);
                                residuals.Add(x => Point(point, x)[0] - own[0]);
                                residuals.Add(x => Point(point, x)[1] - own[1]);
                            }
                        }

                        break;
                    case "AcTangentConstraint":
                        Tangent(a, b, start, residuals);
                        break;
                    case "AcDistanceConstraint":
                        double[] along = rule.Along;
                        double distance = after[rule.Variable.Name];

                        if (ToLine(rule))
                        {
                            // Square to the line, on the side the block has it; two lines held alike besides, as the distance
                            // of AutoCAD 2021 holds them with no Parallel of its own.
                            Node line = a.Kind == Kind.Line ? a : b;
                            Node point = rule.Ends[line == a ? 1 : 0];
                            double sign = Across(line, Point(point, start), start) < 0.0 ? -1.0 : 1.0;
                            residuals.Add(x => sign * Across(line, Point(point, x), x) - distance);

                            if (a.Kind == Kind.Line && b.Kind == Kind.Line)
                            {
                                residuals.Add(x => Sine(Direction(a, x), Direction(b, x)));
                            }

                            break;
                        }

                        if (along == null)
                        {
                            residuals.Add(x => Length(Point(b, x), Point(a, x)) - distance);
                            break;
                        }

                        double side = Dot(Minus(Point(b, start), Point(a, start)), along) < 0.0 ? -1.0 : 1.0;
                        residuals.Add(x => Dot(Minus(Point(b, x), Point(a, x)), along) - side * distance);
                        break;
                    case "AcRadiusDiameterConstraint":
                        // 280 of 1 measures the diameter, as AutoCAD writes a diameter parameter's.
                        double radius = after[rule.Variable.Name] / (Flag(rule, 280) == 1 ? 2.0 : 1.0);
                        residuals.Add(x => x[a.At + 2] - radius);
                        break;
                    case "AcAngleConstraint":
                        Func<double, double> read = Reading(
                            Angle(a, b, start),
                            before[rule.Variable.Name] * Math.PI / 180.0,
                            Flag(rule, 280)
                        )
                            ?? throw new NotSupportedException(
                                "An angle constraint of the block "
                                    + _block
                                    + " measures its lines in a way the library does not read."
                            );
                        double angle = after[rule.Variable.Name] * Math.PI / 180.0;
                        residuals.Add(x => Math.IEEERemainder(read(Angle(a, b, x)) - angle, Turn));
                        break;
                    case "Ac3PointAngleConstraint":
                        // The angle at the first point from the second to the third, as the Hex Head Bolt holds each fillet's
                        // sweep at its centre from its start to its end.
                        Node c = rule.Links[2];
                        // Its sector says which way it turns, 3 as 0 and 1 as 2: a line that runs towards the vertex turns no point.
                        int sector = Flag(rule, 280);
                        Func<double, double> reads = Reading(
                            Angle(a, b, c, start),
                            before[rule.Variable.Name] * Math.PI / 180.0,
                            sector == 3 ? 0
                                : sector == 1 ? 2
                                : sector
                        )
                            ?? throw new NotSupportedException(
                                "An angle constraint of the block "
                                    + _block
                                    + " measures its points in a way the library does not read."
                            );
                        double turned = after[rule.Variable.Name] * Math.PI / 180.0;
                        residuals.Add(x => Math.IEEERemainder(reads(Angle(a, b, c, x)) - turned, Turn));
                        break;
                }
            }

            return residuals;
        }

        /// <summary>The angle at a point from a second point to a third.</summary>
        private static double Angle(Node at, Node from, Node to, double[] x)
        {
            double[] o = Point(at, x);
            double[] u = Minus(Point(from, x), o);
            double[] v = Minus(Point(to, x), o);
            return Math.Atan2(u[0] * v[1] - u[1] * v[0], Dot(u, v));
        }

        /// <summary>A tangency: the centre of an arc or a circle as far from a line as its radius, on the side it is; two arcs or circles apart by the sum of their radii, or by the difference, as they touch.</summary>
        private static void Tangent(Node a, Node b, double[] start, List<Func<double[], double>> residuals)
        {
            if (a.Kind == Kind.Line || b.Kind == Kind.Line)
            {
                Node line = a.Kind == Kind.Line ? a : b;
                Node round = a.Kind == Kind.Line ? b : a;
                double side = Across(line, Centre(round, start), start) < 0.0 ? -1.0 : 1.0;
                residuals.Add(x => Across(line, Centre(round, x), x) - side * x[round.At + 2]);
                return;
            }

            double apart = Length(Centre(a, start), Centre(b, start));
            bool outside =
                Math.Abs(apart - (start[a.At + 2] + start[b.At + 2]))
                <= Math.Abs(apart - Math.Abs(start[a.At + 2] - start[b.At + 2]));

            if (outside)
            {
                residuals.Add(x => Length(Centre(a, x), Centre(b, x)) - (x[a.At + 2] + x[b.At + 2]));
            }
            else
            {
                double sign = start[a.At + 2] >= start[b.At + 2] ? 1.0 : -1.0;
                residuals.Add(x => Length(Centre(a, x), Centre(b, x)) - sign * (x[a.At + 2] - x[b.At + 2]));
            }
        }

        /// <summary>
        /// How an angle constraint reads the angle from its first line to its second: as its sector says (0 anticlockwise, 2
        /// clockwise, 3 and 1 the same with one line turned round), or, where that does not give its value at the block's own
        /// geometry, the first of the readings that does. The value alone does not tell at a right angle or a straight one:
        /// an angle of 270 is as far anticlockwise as it is clockwise from the opposite way.
        /// </summary>
        private static Func<double, double> Reading(double own, double value, int sector)
        {
            if (sector >= 0 && sector <= 3)
            {
                double way = sector == 0 || sector == 3 ? 1.0 : -1.0;
                double turned = sector == 1 || sector == 3 ? Math.PI : 0.0;

                if (Math.Abs(Math.IEEERemainder(way * own + turned - value, Turn)) <= 1E-6)
                {
                    return t => way * t + turned;
                }
            }

            var readings = new Func<double, double>[]
            {
                t => t,
                t => -t,
                t => Math.PI - t,
                t => t - Math.PI,
                t => Math.PI + t,
                t => -Math.PI - t,
                t => t + Turn,
                t => Turn - t,
            };

            foreach (Func<double, double> reading in readings)
            {
                if (Math.Abs(reading(own) - value) <= 1E-6)
                {
                    return reading;
                }
            }

            return null;
        }

        private static double Angle(Node a, Node b, double[] x)
        {
            double[] u = Direction(a, x);
            double[] v = Direction(b, x);
            return Math.Atan2(u[0] * v[1] - u[1] * v[0], Dot(u, v));
        }

        /// <summary>
        /// Newton's method from the start given, each step the least that meets the equations as they run there (by the
        /// singular values of their Jacobian, those below 1E-9 of the largest taken as nought): the solution once every
        /// equation is within 1E-12 of nought, or within 1E-10 and a step no nearer; within 1E-9 once four steps in a row
        /// do not halve the worst, or after 60 steps; else null.
        /// </summary>
        private static double[] Newton(List<Func<double[], double>> residuals, double[] start)
        {
            double[] x = (double[])start.Clone();
            double previous = double.PositiveInfinity;
            int stalled = 0;

            for (int step = 0; step < 60; step++)
            {
                double[] f = Evaluate(residuals, x);
                double worst = 0.0;
                Array.ForEach(f, v => worst = Math.Max(worst, Math.Abs(v)));

                // Met to rounding, or as near as rounding lets the steps come; given up where four steps in a row do not halve
                // what is left, as on equations that cannot all be met.
                if (worst < 1E-12 || (worst <= 1E-10 && worst >= previous))
                {
                    return x;
                }

                stalled = worst > 0.5 * previous ? stalled + 1 : 0;

                if (stalled >= 4)
                {
                    return worst <= 1E-9 ? x : null;
                }

                previous = worst;

                Decompose(Jacobian(residuals, x), residuals.Count).Step(f, x);
            }

            double[] last = Evaluate(residuals, x);
            double end = 0.0;
            Array.ForEach(last, v => end = Math.Max(end, Math.Abs(v)));
            return end <= 1E-9 ? x : null;
        }

        private static double[] Evaluate(List<Func<double[], double>> residuals, double[] x)
        {
            var f = new double[residuals.Count];

            for (int i = 0; i < f.Length; i++)
            {
                f[i] = residuals[i](x);
            }

            return f;
        }

        /// <summary>
        /// The Jacobian of the equations by central differences, each unknown stepped by 1E-5 of its size, or of 1 where
        /// smaller: a column of the derivatives of every equation by each unknown.
        /// </summary>
        private static double[][] Jacobian(List<Func<double[], double>> residuals, double[] x)
        {
            int m = residuals.Count;
            var jacobian = new double[x.Length][];
            double[] probe = (double[])x.Clone();

            for (int j = 0; j < x.Length; j++)
            {
                double h = 1E-5 * Math.Max(1.0, Math.Abs(x[j]));
                probe[j] = x[j] + h;
                double[] up = Evaluate(residuals, probe);
                probe[j] = x[j] - h;
                double[] down = Evaluate(residuals, probe);
                probe[j] = x[j];
                var column = jacobian[j] = new double[m];

                for (int i = 0; i < m; i++)
                {
                    column[i] = (up[i] - down[i]) / (2.0 * h);
                }
            }

            return jacobian;
        }

        /// <summary>The derivatives of one equation by each unknown.</summary>
        private static double[] Gradient(Func<double[], double> equation, double[] x) =>
            Array.ConvertAll(Jacobian(new List<Func<double[], double>> { equation }, x), column => column[0]);

        /// <summary>
        /// The singular value decomposition of a matrix of the rows given, its columns given, by one-sided Jacobi rotations of
        /// its columns: the columns left as the left singular vectors times their values, the values and the right singular
        /// vectors.
        /// </summary>
        private static Decomposition Decompose(double[][] a, int m) =>
            (a.Length >= LargeSystem ? Spanned(a, m) : null) ?? Rotated(a, m);

        /// <summary>
        /// The unknowns from which a system whose equations are all independent is decomposed by them (<see cref="Spanned"/>):
        /// about 24 lines. Smaller ones keep the rotations, whose work grows with the cube of the unknowns: a chain of 60
        /// lines took 3.9 s for one value so, and takes 1.3 s by its equations.
        /// </summary>
        private const int LargeSystem = 96;

        /// <summary>
        /// The decomposition of a matrix of the columns given by its rows, or by its columns where the rows are more, where
        /// none of those follows from the others: an orthonormal basis of them by Gram-Schmidt, each taken being the one with
        /// most of it left, and each in that basis. Null where less than 1E-6 of the first is left of one: the rank is then
        /// for the singular values to say.
        /// </summary>
        private static Decomposition Spanned(double[][] a, int m)
        {
            int n = a.Length;
            bool tall = m > n;
            int count = Math.Min(m, n),
                length = Math.Max(m, n);
            var left = new double[count][];
            var squares = new double[count];
            var order = new int[count];

            for (int i = 0; i < count; i++)
            {
                var row = left[i] = new double[length];

                for (int j = 0; j < length; j++)
                {
                    row[j] = tall ? a[i][j] : a[j][i];
                }

                squares[i] = Product(row, row);
                order[i] = i;
            }

            var basis = new double[count][];
            var factor = new double[count][]; // what each vector has of each of the basis before it and of its own
            double first = 0.0;

            for (int i = 0; i < count; i++)
            {
                factor[i] = new double[count];
            }

            for (int k = 0; k < count; k++)
            {
                int most = k;

                for (int i = k + 1; i < count; i++)
                {
                    if (squares[order[i]] > squares[order[most]])
                    {
                        most = i;
                    }
                }

                (order[k], order[most]) = (order[most], order[k]);
                int taken = order[k];
                double[] vector = left[taken];

                // A second pass takes what rounding left of the basis in it.
                for (int again = 0; again < k; again++)
                {
                    double along = Product(vector, basis[again]);
                    factor[taken][again] += along;
                    Take(vector, basis[again], along);
                }

                double size = Math.Sqrt(Product(vector, vector));
                first = k == 0 ? size : first;

                if (!(size > 1E-6 * first))
                {
                    return null;
                }

                for (int j = 0; j < length; j++)
                {
                    vector[j] /= size;
                }

                basis[k] = vector;
                factor[taken][k] = size;

                for (int i = k + 1; i < count; i++)
                {
                    double[] row = left[order[i]];
                    double along = Product(row, vector);

                    if (along != 0.0)
                    {
                        factor[order[i]][k] = along;
                        Take(row, vector, along);
                        squares[order[i]] = Product(row, row);
                    }
                }
            }

            return new Decomposition(a, m, basis, factor, order);
        }

        private static double Product(double[] u, double[] v)
        {
            double sum = 0.0;

            for (int j = 0; j < u.Length; j++)
            {
                sum += u[j] * v[j];
            }

            return sum;
        }

        private static void Take(double[] from, double[] unit, double along)
        {
            if (along == 0.0)
            {
                return;
            }

            for (int j = 0; j < from.Length; j++)
            {
                from[j] -= along * unit[j];
            }
        }

        /// <summary>The decomposition by one-sided Jacobi rotations, which turn the columns given.</summary>
        private static Decomposition Rotated(double[][] a, int m)
        {
            int n = a.Length;
            var right = new double[n][];

            // A column of a square size within 1E-200 of the largest's is nought: a rotation of it moves nothing else, and in
            // numbers that small, its squares below the least normal double, gives no end of rotations, each slow.
            double nought = 0.0;

            for (int j = 0; j < n; j++)
            {
                right[j] = new double[n];
                right[j][j] = 1.0;
                double size = 0.0;

                for (int i = 0; i < m; i++)
                {
                    size += a[j][i] * a[j][i];
                }

                nought = Math.Max(nought, 1E-200 * size);
            }

            // The columns that share no row, by others in between, have no part in one another: their products are exactly
            // nought and no rotation is made of them, so each set of those that hang together is turned by itself, in its own
            // rows. The values are the same to the bit, and those of 40 boxes apart come 40 times as fast.
            List<KeyValuePair<int[], int[]>> parts = Parts(a, m);
            var squares = new double[n];

            for (int j = 0; j < n; j++)
            {
                double sum = 0.0;

                for (int i = 0; i < m; i++)
                {
                    sum += a[j][i] * a[j][i];
                }

                squares[j] = sum;
            }

            for (int sweep = 0; sweep < 80; sweep++)
            {
                bool rotated = false;

                foreach (KeyValuePair<int[], int[]> part in parts)
                {
                    int[] columns = part.Key,
                        rows = part.Value;

                    for (int first = 0; first < columns.Length - 1; first++)
                    {
                        int p = columns[first];
                        double[] ap = a[p];
                        double[] vp = right[p];

                        for (int second = first + 1; second < columns.Length; second++)
                        {
                            int q = columns[second];
                            double[] aq = a[q];
                            double alpha = squares[p],
                                beta = squares[q];

                            if (alpha <= nought || beta <= nought)
                            {
                                continue;
                            }

                            double gamma = 0.0;

                            foreach (int i in rows)
                            {
                                gamma += ap[i] * aq[i];
                            }

                            if (Math.Abs(gamma) <= 1E-15 * Math.Sqrt(alpha * beta))
                            {
                                continue;
                            }

                            rotated = true;
                            double zeta = (beta - alpha) / (2.0 * gamma);
                            double t = (zeta >= 0.0 ? 1.0 : -1.0) / (Math.Abs(zeta) + Math.Sqrt(1.0 + zeta * zeta));
                            double c = 1.0 / Math.Sqrt(1.0 + t * t);
                            double s = c * t;
                            double ahead = 0.0,
                                behind = 0.0;

                            foreach (int i in rows)
                            {
                                double p0 = ap[i];
                                double q0 = aq[i];
                                double p1 = c * p0 - s * q0;
                                double q1 = s * p0 + c * q0;
                                ap[i] = p1;
                                aq[i] = q1;
                                ahead += p1 * p1;
                                behind += q1 * q1;
                            }

                            squares[p] = ahead;
                            squares[q] = behind;
                            double[] vq = right[q];

                            foreach (int i in columns)
                            {
                                double p0 = vp[i];
                                double q0 = vq[i];
                                vp[i] = c * p0 - s * q0;
                                vq[i] = s * p0 + c * q0;
                            }
                        }
                    }
                }

                if (!rotated)
                {
                    break;
                }
            }

            var singular = new double[n];
            double largest = 0.0;

            for (int j = 0; j < n; j++)
            {
                double sum = 0.0;

                for (int i = 0; i < m; i++)
                {
                    sum += a[j][i] * a[j][i];
                }

                singular[j] = Math.Sqrt(sum);
                largest = Math.Max(largest, singular[j]);
            }

            return new Decomposition(m, a, singular, right, largest);
        }

        /// <summary>
        /// The columns of a matrix of the rows given in the sets that hang together, two columns by a row neither has nought
        /// in: each set's columns and rows, both from the least up, the sets by their least column.
        /// </summary>
        private static List<KeyValuePair<int[], int[]>> Parts(double[][] a, int m)
        {
            int n = a.Length;
            var head = new int[n];
            var row = new int[m]; // a column of the row, one above; nought where none was seen

            int Head(int j)
            {
                while (head[j] != j)
                {
                    j = head[j] = head[head[j]];
                }

                return j;
            }

            for (int j = 0; j < n; j++)
            {
                head[j] = j;

                for (int i = 0; i < m; i++)
                {
                    if (a[j][i] == 0.0)
                    {
                        continue;
                    }

                    if (row[i] == 0)
                    {
                        row[i] = j + 1;
                    }
                    else
                    {
                        head[Head(j)] = Head(row[i] - 1);
                    }
                }
            }

            var at = new int[n];
            var columns = new List<List<int>>();
            var rows = new List<List<int>>();

            for (int j = 0; j < n; j++)
            {
                int top = Head(j);

                if (at[top] == 0)
                {
                    columns.Add(new List<int>());
                    rows.Add(new List<int>());
                    at[top] = columns.Count;
                }

                columns[at[top] - 1].Add(j);
            }

            for (int i = 0; i < m; i++)
            {
                if (row[i] != 0)
                {
                    rows[at[Head(row[i] - 1)] - 1].Add(i);
                }
            }

            return columns.Select((c, k) => new KeyValuePair<int[], int[]>(c.ToArray(), rows[k].ToArray())).ToList();
        }

        /// <summary>
        /// A decomposition of a matrix: the count of its rows, and either its singular value decomposition (its columns made
        /// the left singular vectors times their values, the values, the largest of them, and the right singular vectors,
        /// each an array) or, of one whose rows are all independent, an orthonormal basis of its rows and the rows in it.
        /// </summary>
        private sealed class Decomposition
        {
            private readonly double[][] _columns;
            private readonly double[] _singular;
            private readonly double[][] _right;
            private readonly double _largest;

            private readonly double[][] _matrix;
            private readonly double[][] _basis;
            private readonly double[][] _factor;
            private readonly int[] _order;

            internal Decomposition(int rows, double[][] columns, double[] singular, double[][] right, double largest)
            {
                Rows = rows;
                _columns = columns;
                _singular = singular;
                _right = right;
                _largest = largest;
            }

            internal Decomposition(double[][] matrix, int rows, double[][] basis, double[][] factor, int[] order)
            {
                Rows = rows;
                _matrix = matrix;
                _basis = basis;
                _factor = factor;
                _order = order;
            }

            internal int Rows { get; }

            /// <summary>
            /// Moves the unknowns by the least step that meets the equations as they run, their values given: the singular
            /// values below 1E-9 of the largest taken as nought.
            /// </summary>
            internal void Step(double[] f, double[] x)
            {
                if (_basis != null && Rows > x.Length)
                {
                    // Least squares: the values along the basis of the columns, then back through the columns in it.
                    var rest = (double[])f.Clone();
                    var along = new double[x.Length];
                    var step = new double[x.Length];

                    for (int k = 0; k < x.Length; k++)
                    {
                        double part = Product(rest, _basis[k]);
                        Take(rest, _basis[k], part);
                        along[k] = -part;
                    }

                    for (int k = x.Length - 1; k >= 0; k--)
                    {
                        double sum = along[k];

                        for (int j = k + 1; j < x.Length; j++)
                        {
                            sum -= _factor[_order[j]][k] * step[_order[j]];
                        }

                        step[_order[k]] = sum / _factor[_order[k]][k];
                        x[_order[k]] += step[_order[k]];
                    }

                    return;
                }

                if (_basis != null)
                {
                    var y = new double[Rows];

                    for (int k = 0; k < Rows; k++)
                    {
                        int row = _order[k];
                        double sum = -f[row];

                        for (int j = 0; j < k; j++)
                        {
                            sum -= _factor[row][j] * y[j];
                        }

                        y[k] = sum / _factor[row][k];
                        Take(x, _basis[k], -y[k]);
                    }

                    return;
                }

                for (int k = 0; k < x.Length; k++)
                {
                    if (!(_singular[k] > 1E-9 * _largest))
                    {
                        continue;
                    }

                    // The column k of the decomposed matrix is the k-th left singular vector times its singular value.
                    double along = 0.0;
                    double[] column = _columns[k];
                    double[] vector = _right[k];

                    for (int i = 0; i < Rows; i++)
                    {
                        along -= column[i] * f[i];
                    }

                    along /= _singular[k] * _singular[k];

                    for (int j = 0; j < x.Length; j++)
                    {
                        x[j] += vector[j] * along;
                    }
                }
            }

            /// <summary>The part of a gradient along the null space of the equations: what they leave free of it.</summary>
            internal double[] Free(double[] gradient)
            {
                if (_basis != null && Rows > gradient.Length)
                {
                    return new double[gradient.Length];
                }

                if (_basis != null)
                {
                    var rest = (double[])gradient.Clone();

                    foreach (double[] unit in _basis)
                    {
                        Take(rest, unit, Product(rest, unit));
                    }

                    return rest;
                }

                var free = new double[gradient.Length];

                for (int k = 0; k < _singular.Length; k++)
                {
                    if (!(_singular[k] > 1E-8 * _largest))
                    {
                        double along = 0.0;

                        for (int j = 0; j < gradient.Length; j++)
                        {
                            along += gradient[j] * _right[k][j];
                        }

                        for (int j = 0; j < gradient.Length; j++)
                        {
                            free[j] += along * _right[k][j];
                        }
                    }
                }

                return free;
            }

            /// <summary>The square of how far the unknown given is free to change.</summary>
            internal double Weight(int unknown)
            {
                if (_basis != null)
                {
                    var alone = new double[_matrix.Length];
                    alone[unknown] = 1.0;
                    double[] free = Free(alone);
                    return Product(free, free);
                }

                double weight = 0.0;

                for (int k = 0; k < _singular.Length; k++)
                {
                    if (!(_singular[k] > 1E-8 * _largest))
                    {
                        weight += _right[k][unknown] * _right[k][unknown];
                    }
                }

                return weight;
            }

            /// <summary>The ways to move the unknowns the equations leave free, each at right angles to the others.</summary>
            internal IEnumerable<double[]> Kernel()
            {
                if (_basis != null)
                {
                    var copy = new double[_matrix.Length][];

                    for (int j = 0; j < copy.Length; j++)
                    {
                        copy[j] = (double[])_matrix[j].Clone();
                    }

                    return Rows > copy.Length ? Enumerable.Empty<double[]>() : Rotated(copy, Rows).Kernel();
                }

                return _right.Where((way, k) => !(_singular[k] > 1E-8 * _largest));
            }

            /// <summary>Whether the equations leave what has this gradient free to change.</summary>
            internal bool Frees(double[] gradient)
            {
                double size = Norms(gradient);
                return size > 0.0 && Norms(Free(gradient)) / size > 1E-6;
            }
        }

        /// <summary>The middle of a line, or of the curve of an arc.</summary>
        private static double[] Spot(Node shape, double[] x)
        {
            int at = shape.At;

            if (shape.Kind != Kind.Arc)
            {
                return new[] { 0.5 * (x[at] + x[at + 2]), 0.5 * (x[at + 1] + x[at + 3]) };
            }

            double sweep = shape.Clockwise
                ? -DxfDynamicProperties.Normal(x[at + 3] - x[at + 4])
                : DxfDynamicProperties.Normal(x[at + 4] - x[at + 3]);
            double angle = x[at + 3] + 0.5 * sweep;
            return new[] { x[at] + x[at + 2] * Math.Cos(angle), x[at + 1] + x[at + 2] * Math.Sin(angle) };
        }

        /// <summary>A point: the start (0), the end (1) or the middle (2) of its line or arc, the centre (3) of its arc or circle.</summary>
        private static double[] Point(Node point, double[] x)
        {
            Node owner = point.Owner;
            int at = owner.At;

            if (point.PointType == FootOf)
            {
                double[] of = Point(point.Of, x);
                double[] way = Direction(owner, x);
                double along = Dot(Minus(of, new[] { x[at], x[at + 1] }), way) / Dot(way, way);
                return new[] { x[at] + way[0] * along, x[at + 1] + way[1] * along };
            }

            if (owner.Kind == Kind.Line)
            {
                switch (point.PointType)
                {
                    case 0:
                        return new[] { x[at], x[at + 1] };
                    case 1:
                        return new[] { x[at + 2], x[at + 3] };
                    default:
                        return Spot(owner, x);
                }
            }

            if (point.PointType == 3)
            {
                return new[] { x[at], x[at + 1] };
            }

            if (point.PointType == 2)
            {
                return Spot(owner, x);
            }

            return End(owner, point.PointType == 0 ? 0 : 1, x);
        }

        private static double[] Centre(Node round, double[] x) => new[] { x[round.At], x[round.At + 1] };

        private static double[] Direction(Node line, double[] x) =>
            line.Kind == Kind.Datum
                ? line.Datum
                : new[] { x[line.At + 2] - x[line.At], x[line.At + 3] - x[line.At + 1] };

        /// <summary>How far a point stands off a line, to its left positive.</summary>
        private static double Across(Node line, double[] point, double[] x)
        {
            double[] d = Direction(line, x);
            return (d[0] * (point[1] - x[line.At + 1]) - d[1] * (point[0] - x[line.At])) / Norm(d);
        }

        // A line of no length, one a constraint parameter of nought leaves, lies every way: it is level, upright and alongside.
        // The solver leaves such a line 1E-13 or so long, whichever way; the steps it takes to feel its way are 1E-5 and more.
        private static double Sine(double[] u, double[] v)
        {
            double one = Norm(u);
            double other = Norm(v);
            return one > 1E-7 && other > 1E-7 ? (u[0] * v[1] - u[1] * v[0]) / (one * other) : 0.0;
        }

        private static double Cosine(double[] u, double[] v) => Dot(u, v) / (Norm(u) * Norm(v));

        private static double Dot(double[] u, double[] v) => u[0] * v[0] + u[1] * v[1];

        private static double Norm(double[] u) => Math.Sqrt(u[0] * u[0] + u[1] * u[1]);

        private static double[] Minus(double[] u, double[] v) => new[] { u[0] - v[0], u[1] - v[1] };

        private static double Length(double[] u, double[] v) => Norm(Minus(u, v));

        private static bool Same(double[] point, double x, double y) => point[0] == x && point[1] == y;

        private static bool Whole(DxfTypedValue group, out int value) =>
            int.TryParse(group.Value?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

        /// <summary>The points of groups in order: each a 10 or an 11 with the 20 or 21 and the 30 or 31 after it.</summary>
        private static List<double[]> Points(List<DxfTypedValue> groups)
        {
            var points = new List<double[]>();

            for (int i = 0; i + 2 < groups.Count; i++)
            {
                int code = groups[i].TypeCode;

                if (
                    (code == 10 || code == 11)
                    && groups[i + 1].TypeCode == code + 10
                    && groups[i + 2].TypeCode == code + 20
                    && DxfDynamicProperties.Number(groups[i].Value, out double x)
                    && DxfDynamicProperties.Number(groups[i + 1].Value, out double y)
                    && DxfDynamicProperties.Number(groups[i + 2].Value, out double z)
                )
                {
                    points.Add(new[] { x, y, z });
                    i += 2;
                }
            }

            return points;
        }

        private enum Kind
        {
            None,
            Line,
            Arc,
            Circle,
            Datum,
            Point,
            Construction,
        }

        /// <summary>A node of a group: its class, key and ties; of geometry, its kind, where its unknowns start, its dependency, its datum direction, or its owner and kind of point.</summary>
        private sealed class Node
        {
            internal string Class { get; set; }

            internal string Key { get; set; }

            internal List<int> LinkIds { get; } = new List<int>();

            internal List<Node> Links { get; } = new List<Node>();

            internal Kind Kind { get; set; }

            internal int At { get; set; } = -1;

            internal string Dependency { get; set; }

            internal double[] Datum { get; set; }

            internal int PointType { get; set; }

            /// <summary>Whether an arc runs clockwise from its start to its end.</summary>
            internal bool Clockwise { get; set; }

            internal Node Owner { get; set; }

            /// <summary>Of a point that stands for the foot of another on a line, that other (<see cref="FootOf"/>).</summary>
            internal Node Of { get; set; }

            /// <summary>The constraint group the node is written in.</summary>
            internal DxfItem Group { get; set; }

            /// <summary>Where the groups of the node's class begin among the groups of its group's record.</summary>
            internal int DataAt { get; set; }
        }

        /// <summary>A constraint: its class, the geometry it ties, the groups of its class, its group; a horizontal one's datum line, a dimensional one's variable and direction.</summary>
        private sealed class Rule
        {
            internal string Class { get; set; }

            internal List<Node> Links { get; set; }

            internal List<DxfTypedValue> Rest { get; set; }

            internal string Group { get; set; }

            internal Node Datum { get; set; }

            internal Variable Variable { get; set; }

            internal double[] Along { get; set; }

            /// <summary>Of a distance, the two points it is measured between: the point and its foot, or a middle and its foot.</summary>
            internal Node[] Ends { get; set; }

            internal Dimension Dimension { get; set; }
        }

        /// <summary>
        /// A variable of the network (AcDbAssocVariable): its handle, its name, its expression and the value it keeps, a real
        /// (40), a whole number (90) or a text (1); whether its expression names other variables, and so is worked out.
        /// </summary>
        private sealed class Variable
        {
            internal string Handle { get; private set; }

            internal string Name { get; private set; }

            internal string Expression { get; private set; }

            internal object Value { get; private set; }

            internal bool Worked { get; private set; }

            /// <summary>Whether the value kept is a whole number (90) rather than a real (40).</summary>
            internal bool IsWhole { get; private set; }

            internal static Variable Of(DxfItem item)
            {
                List<DxfTypedValue> held = DxfDynamicProperties.Section(item.Groups, "AcDbAssocVariable");

                if (held.Count < 6 || held[1].TypeCode != 1 || held[2].TypeCode != 1)
                {
                    return null;
                }

                object value = null;

                if (
                    (held[5].TypeCode == 40 || held[5].TypeCode == 90)
                    && DxfDynamicProperties.Number(held[5].Value, out double number)
                )
                {
                    value = number;
                }
                else if (held[5].TypeCode == 1)
                {
                    value = DxfConstraintSheet.ReadText(held[5]);
                }

                string expression = DxfConstraintSheet.ReadText(held[2]).Trim();
                return new Variable
                {
                    Handle = item.Handle,
                    Name = DxfReader.NameOf(held[1].Value ?? string.Empty),
                    Expression = expression,
                    Value = value,
                    Worked = DxfConstraintExpression.NamesVariable(expression),
                    IsWhole = held[5].TypeCode == 90,
                };
            }
        }

        /// <summary>A dimensional constraint a constraint parameter of the block's graph drives: its place among the constraints, and the name of its variable.</summary>
        internal sealed class Dimension
        {
            internal Dimension(int index, string variable)
            {
                Index = index;
                Variable = variable;
            }

            internal int Index { get; }

            /// <summary>The name of the variable the constraint reads its value from.</summary>
            internal string Variable { get; }
        }

        /// <summary>
        /// The base point and the end point a constraint parameter shows at a solution, from its own two points in the block:
        /// of a distance the constraint's two points, in the order the parameter's own are; of a radius the centre and the point
        /// of the arc the parameter's own end shows the way to.
        /// </summary>
        internal void Places(
            Dimension dimension,
            Solution solution,
            GeoPoint3 ownBase,
            GeoPoint3 ownEnd,
            out GeoPoint3 basePoint,
            out GeoPoint3 endPoint
        )
        {
            Rule rule = _rules[dimension.Index];
            double[] start = _start.ToArray();
            double[] x = solution.Unknowns;
            Node a = rule.Links[0];

            if (rule.Class == "AcRadiusDiameterConstraint")
            {
                double dx = ownEnd.X - ownBase.X,
                    dy = ownEnd.Y - ownBase.Y;
                double length = Math.Sqrt(dx * dx + dy * dy);
                double r = x[a.At + 2];
                double ux = length > 0.0 ? dx / length : 1.0,
                    uy = length > 0.0 ? dy / length : 0.0;
                // A diameter's two points stand across the circle from each other; a radius's base is its centre.
                double back = Flag(rule, 280) == 1 ? r : 0.0;
                basePoint = new GeoPoint3(x[a.At] - ux * back, x[a.At + 1] - uy * back, ownBase.Z);
                endPoint = new GeoPoint3(x[a.At] + ux * r, x[a.At + 1] + uy * r, ownEnd.Z);
                return;
            }

            Node b = rule.Links[1];

            if (ToLine(rule))
            {
                double[][] shown = Shown(rule, new[] { ownBase.X, ownBase.Y }, new[] { ownEnd.X, ownEnd.Y }, start, x);
                basePoint = new GeoPoint3(shown[0][0], shown[0][1], ownBase.Z);
                endPoint = new GeoPoint3(shown[1][0], shown[1][1], ownEnd.Z);
                return;
            }

            double[] first = Point(a, start);
            double[] second = Point(b, start);
            bool turned =
                Math.Abs(first[0] - ownBase.X) + Math.Abs(first[1] - ownBase.Y)
                > Math.Abs(second[0] - ownBase.X) + Math.Abs(second[1] - ownBase.Y);
            double[] p = Point(turned ? b : a, x);
            double[] q = Point(turned ? a : b, x);
            basePoint = new GeoPoint3(p[0], p[1], ownBase.Z);
            // What the solver left a hair off level or upright is so to the last digit, that a distance of 0 reads 0.
            endPoint = new GeoPoint3(
                Math.Abs(q[0] - p[0]) <= Moved ? p[0] : q[0],
                Math.Abs(q[1] - p[1]) <= Moved ? p[1] : q[1],
                ownEnd.Z
            );
        }

        /// <summary>
        /// The vertex and the two points an angular parameter shows at a solution, from its own: the vertex where the two lines
        /// of the constraint cross, or its first point; each point as far from the vertex as the parameter's own, along the line
        /// or towards the point it stands on in the block.
        /// </summary>
        internal void PlacesAngle(
            Dimension dimension,
            Solution solution,
            GeoPoint3 ownVertex,
            GeoPoint3 ownBase,
            GeoPoint3 ownEnd,
            out GeoPoint3 vertex,
            out GeoPoint3 basePoint,
            out GeoPoint3 endPoint
        )
        {
            Rule rule = _rules[dimension.Index];
            double[] start = _start.ToArray();
            double[] x = solution.Unknowns;
            bool points = rule.Class == "Ac3PointAngleConstraint";
            double[] was = points ? Point(rule.Links[0], start) : Crossing(rule, start);
            double[] now = points ? Point(rule.Links[0], x) : Crossing(rule, x);
            double dx = now[0] - was[0],
                dy = now[1] - was[1];
            var corner = new GeoPoint3(ownVertex.X + dx, ownVertex.Y + dy, ownVertex.Z);
            vertex = corner;
            basePoint = Towards(ownBase);
            endPoint = Towards(ownEnd);

            GeoPoint3 Towards(GeoPoint3 own)
            {
                double[] arm = { own.X - ownVertex.X, own.Y - ownVertex.Y };
                double length = Norm(arm);
                double[] best = arm;
                double most = double.NegativeInfinity;

                foreach (Node link in rule.Links.Skip(points ? 1 : 0))
                {
                    double[] before = points ? Minus(Point(link, start), was) : Direction(link, start);
                    double[] after = points ? Minus(Point(link, x), now) : Direction(link, x);
                    double cosine = Cosine(arm, before);
                    // A line is followed either way along it, a point only towards it.
                    double match = points ? cosine : Math.Abs(cosine);

                    if (match > most)
                    {
                        most = match;
                        double way = (cosine < 0.0 && !points ? -1.0 : 1.0) / Norm(after);
                        best = new[] { after[0] * way, after[1] * way };
                    }
                }

                return new GeoPoint3(corner.X + best[0] * length, corner.Y + best[1] * length, own.Z);
            }
        }

        /// <summary>Where the two lines of an angle constraint cross; the start of the first where they run alike.</summary>
        private static double[] Crossing(Rule rule, double[] x)
        {
            Node a = rule.Links[0],
                b = rule.Links[1];
            double[] u = Direction(a, x),
                v = Direction(b, x);
            double cross = u[0] * v[1] - u[1] * v[0];

            if (Math.Abs(cross) <= 1E-9 * Norm(u) * Norm(v))
            {
                // Two lines of an angle of nought or of half a turn share the end they are joined at.
                double[][] ends = { new[] { x[a.At], x[a.At + 1] }, new[] { x[a.At + 2], x[a.At + 3] } };
                return ends.OrderBy(p =>
                        Math.Min(
                            Length(p, new[] { x[b.At], x[b.At + 1] }),
                            Length(p, new[] { x[b.At + 2], x[b.At + 3] })
                        )
                    )
                    .First();
            }

            double along = ((x[b.At] - x[a.At]) * v[1] - (x[b.At + 1] - x[a.At + 1]) * v[0]) / cross;
            return new[] { x[a.At] + u[0] * along, x[a.At + 1] + u[1] * along };
        }

        /// <summary>The geometry solved: the unknowns, and the writing of them into the copies of the block's entities.</summary>
        internal sealed class Solution
        {
            private readonly DxfBlockConstraints _owner;

            internal Solution(DxfBlockConstraints owner, double[] unknowns)
            {
                _owner = owner;
                Unknowns = owner.Squared(unknowns);
            }

            internal double[] Unknowns { get; }

            /// <summary>Whether the solution leaves every point, direction and radius where it is, within rounding.</summary>
            internal bool Stays() => Unknowns.Zip(_owner._start, Rounding).All(kept => kept);

            /// <summary>
            /// Writes the geometry into the copies of the entities each node is tied to (by the handle of the block's own):
            /// a LINE its ends, an ARC its centre, radius and angles, a CIRCLE its centre and radius, an LWPOLYLINE the vertices
            /// of each edge (found by the vertex identifiers, 91, of the block's own) and the bulge of an arc's edge. With no
            /// copies, the ties are checked and nothing is written.
            /// </summary>
            /// <exception cref="NotSupportedException">Thrown when a node is tied to an entity or a part of one the library does not write.</exception>
            internal void Write(
                IReadOnlyDictionary<string, DxfEntity> sources,
                IReadOnlyDictionary<string, DxfEntity> copies
            )
            {
                double[] x = Unknowns;
                double[] start = _owner._start.ToArray();
                bool writing = copies != null;

                foreach (Node shape in _owner._shapes)
                {
                    if (shape.Kind == Kind.Construction)
                    {
                        continue;
                    }

                    DxfItem dependency = shape.Dependency == null ? null : _owner._file.ObjectItem(shape.Dependency);
                    List<DxfTypedValue> held =
                        dependency == null
                            ? null
                            : DxfDynamicProperties.Section(dependency.Groups, "AcDbAssocDependency");
                    string handle = held == null ? null : DxfDynamicProperties.Text(held, 330)?.Trim();
                    DxfEntity source = null;
                    DxfEntity copy = null;

                    if (
                        dependency == null
                        || dependency.Type != "ACDBASSOCGEOMDEPENDENCY"
                        || handle == null
                        || !sources.TryGetValue(handle, out source)
                        || (writing ? !copies.TryGetValue(handle, out copy) : (copy = source) == null)
                    )
                    {
                        throw new NotSupportedException(
                            "A geometry of the constraints of the block "
                                + _owner._block
                                + " is tied to no entity of it."
                        );
                    }

                    List<DxfTypedValue> part = DxfDynamicProperties.Section(
                        dependency.Groups,
                        "AcDbAssocGeomDependency"
                    );
                    int named = part.FindIndex(g => g.TypeCode == 1);
                    string kind = named < 0 ? null : part[named].Value?.Trim();
                    int at = shape.At;

                    // Constraints that are met only by a circle or an arc shrunk to nothing are not met.
                    if (
                        (shape.Kind == Kind.Arc || shape.Kind == Kind.Circle)
                        && x[at + 2] <= Tolerance.Default.EqualPoint
                        && start[at + 2] - x[at + 2] > Tolerance.Default.EqualPoint
                    )
                    {
                        throw new NotSupportedException(
                            "The constraints of the block "
                                + _owner._block
                                + " would shrink a circle or an arc to nothing."
                        );
                    }

                    if (kind == "AcDbAssocSingleEdgePersSubentId")
                    {
                        Place(shape, copy, x, writing);
                    }
                    else if (
                        kind == "AcDbAssocEdgePersSubentId"
                        && named + 3 < part.Count
                        && copy is DxfPolyline polyline
                        && source is DxfPolyline own
                        && Whole(part[named + 2], out int from)
                        && Whole(part[named + 3], out int to)
                    )
                    {
                        int[] ids = own.VertexIds();
                        int i = Array.IndexOf(ids, from);
                        int j = Array.IndexOf(ids, to);

                        if (
                            i < 0
                            || j < 0
                            || ids.Length != polyline.NumberOfVertices
                            || !(own.Normal.Z > 0.0)
                            || own.Normal.X != 0.0
                            || own.Normal.Y != 0.0
                        )
                        {
                            throw new NotSupportedException(
                                "An edge of a polyline of the constraints of the block "
                                    + _owner._block
                                    + " cannot be found, or the polyline is off the block's plane."
                            );
                        }

                        if (shape.Kind == Kind.Circle)
                        {
                            throw new NotSupportedException(
                                "A circle of the constraints of the block "
                                    + _owner._block
                                    + " is tied to an edge of a polyline."
                            );
                        }

                        if (!writing)
                        {
                            GeoPoint2 a = own.GetPoint2dAt(i);
                            GeoPoint2 b = own.GetPoint2dAt(j);
                            double bulge = own.GetBulgeAt(i);
                            bool arc = shape.Kind == Kind.Arc;
                            int head = (bulge < 0.0) != shape.Clockwise ? 1 : 0;
                            double[] p = arc ? DxfBlockConstraints.Place(shape, head, start) : null;
                            double[] q = arc ? DxfBlockConstraints.Place(shape, 1 - head, start) : null;
                            Stands(
                                shape,
                                j == (i + 1) % ids.Length && arc != (bulge == 0.0),
                                arc ? new[] { p[0], p[1], q[0], q[1] } : start.Skip(at).Take(4),
                                a.X,
                                a.Y,
                                b.X,
                                b.Y
                            );
                            continue;
                        }

                        if (shape.Kind == Kind.Line)
                        {
                            polyline.SetPointAt(i, new GeoPoint2(x[at], x[at + 1]));
                            polyline.SetPointAt(j, new GeoPoint2(x[at + 2], x[at + 3]));
                            polyline.SetBulgeAt(i, 0.0);
                        }
                        else
                        {
                            // The arc runs from its start counter-clockwise, or clockwise: from the edge's first vertex where it
                            // starts there, else backwards, its bulge's sign then the other way.
                            GeoPoint2 vertex = own.GetPoint2dAt(i);
                            double[] begins = Point(new Node { Owner = shape, PointType = 0 }, start);
                            double[] ends = Point(new Node { Owner = shape, PointType = 1 }, start);
                            bool forward =
                                Math.Abs(begins[0] - vertex.X) + Math.Abs(begins[1] - vertex.Y)
                                <= Math.Abs(ends[0] - vertex.X) + Math.Abs(ends[1] - vertex.Y);
                            double[] s = Point(new Node { Owner = shape, PointType = 0 }, x);
                            double[] e = Point(new Node { Owner = shape, PointType = 1 }, x);
                            double sweep = Normal(shape.Clockwise ? x[at + 3] - x[at + 4] : x[at + 4] - x[at + 3]);
                            polyline.SetPointAt(i, forward ? new GeoPoint2(s[0], s[1]) : new GeoPoint2(e[0], e[1]));
                            polyline.SetPointAt(j, forward ? new GeoPoint2(e[0], e[1]) : new GeoPoint2(s[0], s[1]));
                            polyline.SetBulgeAt(i, (forward != shape.Clockwise ? 1.0 : -1.0) * Math.Tan(sweep / 4.0));
                        }
                    }
                    else
                    {
                        throw new NotSupportedException(
                            "A geometry of the constraints of the block "
                                + _owner._block
                                + " is tied to a part of an entity the library does not write."
                        );
                    }
                }
            }

            /// <summary>
            /// Refuses a geometry that is no more where the constraints hold it, as one moved, or a polyline given a vertex, after
            /// it was constrained: AutoCAD 2021 then left the block as it was, or drew one of its own.
            /// </summary>
            private void Stands(Node shape, bool whole, IEnumerable<double> held, params double[] now)
            {
                // Against the size of the block, not how far it stands: 0.02 is seen at 35 000. A third number alone is a radius.
                double size = Math.Max(
                    1.0,
                    now.Select((v, k) => Math.Abs(now.Length == 3 && k == 2 ? v : v - _owner._about[k & 1])).Max()
                );

                if (!whole || held.Zip(now, (a, b) => Math.Abs(a - b)).Any(off => off > 1E-6 * size))
                {
                    throw new NotSupportedException(
                        "The "
                            + shape.Kind.ToString().ToLowerInvariant()
                            + " at ("
                            + string.Join(
                                ", ",
                                now.Take(2).Select(v => v.ToString("0.####", CultureInfo.InvariantCulture))
                            )
                            + ") of the block "
                            + _owner._block
                            + " was changed after it was constrained: its constraints hold it elsewhere."
                    );
                }
            }

            private void Place(Node shape, DxfEntity copy, double[] x, bool writing)
            {
                int at = shape.At;
                IEnumerable<double> start = _owner._start.Skip(at);

                if (shape.Kind == Kind.Line && copy is DxfLine line)
                {
                    if (writing)
                    {
                        line.StartPoint = new GeoPoint3(x[at], x[at + 1], line.StartPoint.Z);
                        line.EndPoint = new GeoPoint3(x[at + 2], x[at + 3], line.EndPoint.Z);
                    }
                    else
                    {
                        Stands(
                            shape,
                            true,
                            start,
                            line.StartPoint.X,
                            line.StartPoint.Y,
                            line.EndPoint.X,
                            line.EndPoint.Y
                        );
                    }
                }
                else if (
                    shape.Kind == Kind.Arc
                    && copy is DxfArc arc
                    && arc.Normal.Z > 0.0
                    && arc.Normal.X == 0.0
                    && arc.Normal.Y == 0.0
                )
                {
                    if (writing)
                    {
                        arc.Center = new GeoPoint3(x[at], x[at + 1], arc.Center.Z);
                        arc.Radius = x[at + 2];
                        arc.StartAngle = Normal(x[at + 3]);
                        arc.EndAngle = Normal(x[at + 4]);
                    }
                    else
                    {
                        double[] from = DxfBlockConstraints.Place(shape, 0, _owner._start.ToArray());
                        double[] to = DxfBlockConstraints.Place(shape, 1, _owner._start.ToArray());
                        Stands(
                            shape,
                            true,
                            new[] { from[0], from[1], to[0], to[1] },
                            arc.StartPoint.X,
                            arc.StartPoint.Y,
                            arc.EndPoint.X,
                            arc.EndPoint.Y
                        );
                        Stands(shape, true, start, arc.Center.X, arc.Center.Y, arc.Radius);
                    }
                }
                else if (
                    shape.Kind == Kind.Circle
                    && copy is DxfCircle circle
                    && circle.Normal.Z > 0.0
                    && circle.Normal.X == 0.0
                    && circle.Normal.Y == 0.0
                )
                {
                    if (writing)
                    {
                        circle.Center = new GeoPoint3(x[at], x[at + 1], circle.Center.Z);
                        circle.Radius = x[at + 2];
                    }
                    else
                    {
                        Stands(shape, true, start, circle.Center.X, circle.Center.Y, circle.Radius);
                    }
                }
                else
                {
                    throw new NotSupportedException(
                        "A geometry of the constraints of the block "
                            + _owner._block
                            + " is tied to a "
                            + copy.GetType().Name
                            + " the library does not write so, or one off the block's plane."
                    );
                }
            }

            private static double Normal(double angle) => DxfDynamicProperties.Normal(angle);
        }
    }
}
