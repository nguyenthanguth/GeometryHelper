using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// The constraint group and the variables of a block's associative network as they are written: the group read into its
    /// nodes, in the layout of R2010 (the version 1) or of R2018 (the version 2), added to or taken from, and written anew in
    /// the same layout, every object and group as AutoCAD 2021 wrote a block it was given constraint parameters in.
    /// </summary>
    internal sealed partial class DxfConstraintSheet
    {
        /// <summary>The entry that holds a network, in the extension dictionary of a block and the drawing's named object dictionary, and in the dictionary there.</summary>
        internal const string Entry = "ACAD_ASSOCNETWORK";

        private const string Action = "AcDbAssocAction";

        private readonly DxfFile _file;
        private readonly DxfBlockTableRecord _block;
        private DxfItem _network;
        private DxfItem _group;
        private bool _later; // the layout of R2013 and later (the version 2)

        private List<DxfTypedValue> _action; // the group's groups of AcDbAssocAction, up to its own
        private List<DxfTypedValue> _plane; // its number, flag, plane and owner
        private List<string> _dependencies = new List<string>();
        private int _last; // the last id given to a node
        private readonly List<Node> _nodes = new List<Node>();

        /// <summary>A node of the group: its class, id, byte, the ids it is tied to and what its class holds.</summary>
        internal sealed class Node
        {
            internal string Class;
            internal int Id;
            internal int Byte;
            internal readonly List<int> Links = new List<int>();
            internal readonly List<KeyValuePair<int, string>> Fields = new List<KeyValuePair<int, string>>();
        }

        private DxfConstraintSheet(DxfFile file, DxfBlockTableRecord block)
        {
            _block = block;
            _file = file;
            _later = file.Supports(1027);
        }

        /// <summary>The handle of the constraint group; null before the first node is written.</summary>
        internal string Group => _group?.Handle;

        /// <summary>
        /// The network and constraint group a block has, read; where it has none, a sheet that writes them when first saved.
        /// Nothing is changed by reading.
        /// </summary>
        /// <exception cref="NotSupportedException">Thrown when the block's network holds what the library cannot write again.</exception>
        internal static DxfConstraintSheet Of(DxfBlockTableRecord block)
        {
            var sheet = new DxfConstraintSheet(block.File, block);
            DxfDBObject entry = DxfDynamicProperties.Entry(block.ExtensionDictionary, Entry);
            sheet._network = DxfDynamicProperties.Entry(entry as DxfDBDictionary, Entry)?.Item;

            if (sheet._network == null)
            {
                return sheet;
            }

            foreach (DxfTypedValue value in DxfDynamicProperties.Section(sheet._network.Groups, "AcDbAssocNetwork"))
            {
                if (
                    value.TypeCode == 360
                    && block.File.ObjectItem(value.Value) is DxfItem action
                    && action.Type == "ACDBASSOC2DCONSTRAINTGROUP"
                )
                {
                    if (sheet._group != null)
                    {
                        throw sheet.Unwritable("two constraint groups");
                    }

                    sheet._group = action;
                    sheet.Read();
                }
            }

            return sheet;
        }

        private NotSupportedException Unwritable(string what) =>
            new NotSupportedException(
                "The constraints of "
                    + (_block == null ? "the drawing" : "the block " + _block.Name)
                    + " hold "
                    + what
                    + ", which the library does not write."
            );

        private void Read()
        {
            List<DxfTypedValue> groups = _file.TailOf(_group, 0);
            int marker = groups.FindIndex(g => g.TypeCode == 100 && g.Value?.Trim() == Action);
            int plane = marker < 0 ? -1 : groups.FindIndex(marker, g => g.TypeCode == 10);
            var head = new double[9];

            if (plane < marker + 3 || plane + 11 >= groups.Count)
            {
                throw Unwritable("a group it cannot read");
            }

            for (int i = 0; i < 9; i++)
            {
                if (!DxfDynamicProperties.Number(groups[plane + i].Value, out head[i]))
                {
                    throw Unwritable("a group it cannot read");
                }
            }

            double[] own = { 0, 0, 0, 1, 0, 0, 0, 1, 0 };

            for (int i = 0; i < 9; i++)
            {
                if (head[i] != own[i])
                {
                    throw Unwritable("a group off the block's own plane");
                }
            }

            _action = groups.GetRange(marker, plane - 2 - marker);
            _plane = groups.GetRange(plane - 2, 12);
            _later = Int(_action[1].Value) >= 2;
            int at = plane + 10;

            for (int count = Take(groups, ref at, 90); count > 0; count--)
            {
                _dependencies.Add(Text(groups, ref at, 360));
            }

            _last = Take(groups, ref at, 90);

            if (_later)
            {
                Take(groups, ref at, 90);
                Take(groups, ref at, 90);
                Take(groups, ref at, 290);
            }

            int nodes = Take(groups, ref at, 90);

            if (_later)
            {
                for (int i = 0; i < nodes; i++)
                {
                    var node = new Node { Class = Known(Text(groups, ref at, 1)) };
                    node.Id = Take(groups, ref at, 90);
                    _nodes.Add(node);
                }

                foreach (Node node in _nodes)
                {
                    Take(groups, ref at, 90);

                    for (int count = Take(groups, ref at, 90); count > 0; count--)
                    {
                        node.Links.Add(Take(groups, ref at, 90));
                    }

                    node.Byte = Take(groups, ref at, 70);

                    foreach (int code in DxfConstraintNodes.FieldCodes(node.Class, true))
                    {
                        int before = node.Fields.Count - 1;

                        if (
                            before >= 0
                            && DxfConstraintNodes.Ends(
                                node.Class,
                                code,
                                node.Fields[before].Key,
                                node.Fields[before].Value
                            )
                        )
                        {
                            break;
                        }

                        node.Fields.Add(new KeyValuePair<int, string>(code, Text(groups, ref at, code)));
                    }
                }

                return;
            }

            for (int i = 0; i < nodes; i++)
            {
                var node = new Node { Class = Known(Text(groups, ref at, 1)) };
                Text(groups, ref at, 330);
                node.Id = Take(groups, ref at, 90);
                node.Byte = Take(groups, ref at, 70);

                for (int count = Take(groups, ref at, 90); count > 0; count--)
                {
                    node.Links.Add(Take(groups, ref at, 90));
                }

                while (at < groups.Count && groups[at].TypeCode != 1)
                {
                    node.Fields.Add(new KeyValuePair<int, string>(groups[at].TypeCode, groups[at++].Value));
                }

                _nodes.Add(node);
            }
        }

        private string Known(string kind)
        {
            kind = kind.Trim();
            return DxfConstraintNodes.IsKnown(kind) ? kind : throw Unwritable("a node of the class " + kind);
        }

        private string Text(List<DxfTypedValue> groups, ref int at, int code) =>
            at < groups.Count && groups[at].TypeCode == code
                ? groups[at++].Value ?? string.Empty
                : throw Unwritable("a group it cannot read");

        private int Take(List<DxfTypedValue> groups, ref int at, int code) => Int(Text(groups, ref at, code));

        private static int Int(string value) =>
            int.TryParse(value?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : 0;

        private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);

        private static string Real(double value) => Numbers.Exact(value + 0.0);

        private static KeyValuePair<int, string> Pair(int code, string value) =>
            new KeyValuePair<int, string>(code, value);

        // ----- the nodes -----

        private Node Find(int id) => _nodes.Find(n => n.Id == id);

        private string Field(Node node, int index) => node.Fields[index].Value?.Trim();

        /// <summary>
        /// The entity a node of geometry is tied to by its dependency, and of a polyline the identifier of the vertex its edge
        /// starts at (nought of another entity); false where it is tied to none.
        /// </summary>
        private bool TiedTo(Node node, out string entity, out int vertex)
        {
            entity = null;
            vertex = 0;

            if (
                node.Fields.Count == 0
                || node.Fields[0].Key != 330
                || !(_file.ObjectItem(Field(node, 0)) is DxfItem tie)
            )
            {
                return false;
            }

            entity = DxfDynamicProperties
                .Text(DxfDynamicProperties.Section(tie.Groups, "AcDbAssocDependency"), 330)
                ?.Trim();
            List<DxfTypedValue> edge = DxfDynamicProperties.Section(tie.Groups, "AcDbAssocGeomDependency");
            int path = edge.FindIndex(g => g.TypeCode == 1 && g.Value?.Trim() == "AcDbAssocEdgePersSubentId");

            if (path >= 0 && path + 2 < edge.Count)
            {
                vertex = Int(edge[path + 2].Value);
            }

            return entity != null;
        }

        /// <summary>The node of geometry of an entity, or of a segment of a polyline; null where the group has none.</summary>
        internal Node Geometry(DxfEntity entity, int segment)
        {
            int[] ids = entity is DxfPolyline polyline ? polyline.VertexIds() : null;

            if (ids != null && (segment < 0 || segment >= ids.Length || ids[segment] <= 0))
            {
                return null;
            }

            int wanted = ids == null ? 0 : ids[segment];
            return _nodes.Find(n =>
                n.Class.StartsWith("AcConstrained", StringComparison.Ordinal)
                && n.Class != "AcConstrainedImplicitPoint"
                && TiedTo(n, out string handle, out int of)
                && of == wanted
                && DxfDatabase.SameHandle(handle, entity.Handle)
            );
        }

        /// <summary>The implicit point of a kind of a node of geometry; null where the group has none.</summary>
        internal Node Point(Node geometry, int type) =>
            geometry == null
                ? null
                : _nodes.Find(n =>
                    n.Class == "AcConstrainedImplicitPoint"
                    && n.Fields.Count > 4
                    && Int(n.Fields[2].Value) == type
                    && Int(n.Fields[4].Value) == geometry.Id
                );

        /// <summary>Whether a constraint of a class ties the nodes given already, in either order.</summary>
        internal bool Ties(string kind, params Node[] nodes) =>
            _nodes.Exists(n =>
                n.Class == kind
                && n.Links.Count == nodes.Length
                && Array.TrueForAll(nodes, m => m != null && n.Links.Contains(m.Id))
            );

        private Node Append(string kind, int flag)
        {
            var node = new Node
            {
                Class = kind,
                Id = ++_last,
                Byte = flag,
            };
            _nodes.Add(node);
            return node;
        }

        /// <summary>A constraint on nodes, each of which lists it, with the two flags AutoCAD writes: 1 and 1 of one it adds itself.</summary>
        internal Node Constrain(string kind, bool own, params Node[] on)
        {
            Node rule = Append(kind, 0);
            rule.Fields.Add(Pair(90, "0"));
            rule.Fields.Add(Pair(290, own ? "1" : "0"));
            rule.Fields.Add(Pair(290, "1"));

            foreach (Node node in on)
            {
                rule.Links.Add(node.Id);
                node.Links.Add(rule.Id);
            }

            return rule;
        }

        /// <summary>
        /// A horizontal or a vertical constraint of a line, or between two points, with the datum line of its direction, made
        /// where the group has none. Two points that are no two ends of one line stand on a construction line of their own
        /// through the first, at its place given, as AutoCAD 2021 writes them.
        /// </summary>
        internal Node Level(bool vertical, double[] at, params Node[] on)
        {
            double[] way = vertical ? new double[] { 0, 1 } : new double[] { 1, 0 };
            Node datum = _nodes.Find(n =>
                n.Class == "AcConstrainedDatumLine"
                && n.Fields.Count >= 8
                && DxfDynamicProperties.Number(n.Fields[5].Value, out double x)
                && DxfDynamicProperties.Number(n.Fields[6].Value, out double y)
                && Math.Abs(x - way[0]) + Math.Abs(y - way[1]) < 1E-9
            );

            if (datum == null)
            {
                datum = Append("AcConstrainedDatumLine", 0);
                datum.Fields.Add(Pair(330, "0"));
                datum.Fields.Add(Pair(90, "0"));
                AddPoint(datum, 10, 0, 0, 0);
                AddPoint(datum, 10, way[0], way[1], 0);
            }

            if (on.Length == 2 && !OfOneLine(on[0], on[1]))
            {
                Line(at, way, on[0], on[1]);
            }

            Node rule = Constrain(vertical ? "AcVerticalConstraint" : "AcHorizontalConstraint", false, on);
            rule.Fields.Add(Pair(90, Text(datum.Id)));
            return rule;

            bool OfOneLine(Node a, Node b) =>
                a.Fields.Count > 4
                && b.Fields.Count > 4
                && Int(a.Fields[4].Value) == Int(b.Fields[4].Value)
                && Int(a.Fields[2].Value) < DxfConstraintReference.Middle
                && Int(b.Fields[2].Value) < DxfConstraintReference.Middle
                && Find(Int(a.Fields[4].Value))?.Class == "AcConstrainedBoundedLine";
        }

        /// <summary>A construction line through a point and along a direction, the two points given put on it.</summary>
        private void Line(double[] at, double[] way, Node first, Node second)
        {
            Node line = Append("AcConstrained2PointsConstructionLine", 1);
            line.Fields.Add(Pair(330, "0"));
            line.Fields.Add(Pair(90, "0"));
            AddPoint(line, 10, at[0], at[1], 0);
            AddPoint(line, 10, way[0], way[1], 0);
            Constrain("AcPointCurveConstraint", true, first, line);
            Constrain("AcPointCurveConstraint", true, second, line);
        }

        /// <summary>A Fix on a line, an arc or a circle itself, whose node and centre AutoCAD 2021 then writes with no flag.</summary>
        internal Node Fix(Node geometry)
        {
            Node rule = Constrain("AcFixedConstraint", false, geometry);
            Flagged(geometry, 0);
            return rule;
        }

        /// <summary>The flag of a node of geometry and of its centre.</summary>
        private void Flagged(Node geometry, int flag)
        {
            geometry.Byte = flag;
            Node centre = Point(geometry, DxfConstraintReference.Centre);

            if (centre != null)
            {
                centre.Byte = flag;
            }
        }

        /// <summary>A distance from a point to another, along a direction or straight (null), of a value and a parameter by their dependencies.</summary>
        internal void Distance(Node from, Node to, double[] along, string value, string parameter)
        {
            Node rule = Constrain("AcDistanceConstraint", false, from, to);
            rule.Fields.Add(Pair(340, value));
            rule.Fields.Add(Pair(340, parameter));
            rule.Fields.Add(Pair(280, along == null ? "0" : "1"));

            if (along != null)
            {
                AddPoint(rule, 10, along[0], along[1], 0);
            }
        }

        /// <summary>
        /// The dimensional constraint drawn by a DIMENSION: its kind, the geometry and points it ties in their order, and the
        /// direction it measures along, null for straight; false where none is drawn by it.
        /// </summary>
        internal bool Drawn(DxfItem dimension, out string kind, out IReadOnlyList<Node> tied, out double[] along)
        {
            Node rule = Driven(dimension, out _, out _);
            kind = rule?.Class;
            tied = rule?.Links.ConvertAll(Find);
            along = null;
            int flag = rule == null ? -1 : rule.Fields.FindIndex(f => f.Key == 280);

            if (
                kind == "AcDistanceConstraint"
                && Field(rule, flag) == "1"
                && DxfDynamicProperties.Number(rule.Fields[flag + 1].Value, out double x)
                && DxfDynamicProperties.Number(rule.Fields[flag + 2].Value, out double y)
            )
            {
                along = new[] { x, y };
            }

            return rule != null;
        }

        /// <summary>Whether a node is a point: a constrained point of some geometry.</summary>
        internal static bool IsPoint(Node node) => node?.Class == "AcConstrainedImplicitPoint";

        /// <summary>The reference a node of geometry or of a point stands for; null where its entity is gone or is none the library names.</summary>
        internal DxfConstraintReference Reference(Node node) => node == null ? null : Refers(node);

        /// <summary>
        /// Hands the dimensional constraint a DIMENSION draws to another dependency, a constraint parameter's, keeping its
        /// node and its variable; the dependency on the DIMENSION goes.
        /// </summary>
        internal void Retie(DxfItem dimension, string parameter)
        {
            Node rule = Driven(dimension, out DxfItem tie, out _);
            int at = rule.Fields.FindLastIndex(f => f.Key == 340);
            rule.Fields[at] = Pair(340, parameter);
            var doomed = new List<DxfItem> { tie };

            foreach (DxfTypedValue group in tie.Groups)
            {
                if (group.TypeCode == 360 && _file.ObjectItem(group.Value) is DxfItem body)
                {
                    doomed.Add(body);
                }
            }

            _dependencies.RemoveAll(d => DxfDatabase.SameHandle(d, tie.Handle));
            _file.SetReactor(dimension, tie.Handle, false);
            Save();
            doomed.ForEach(_file.RemoveRecord);
        }

        /// <summary>A radius or a diameter of an arc or a circle, of a value and a parameter by their dependencies.</summary>
        internal void Radius(Node round, bool diameter, string value, string parameter)
        {
            Node rule = Constrain("AcRadiusDiameterConstraint", false, round);
            rule.Fields.Add(Pair(340, value));
            rule.Fields.Add(Pair(340, parameter));
            rule.Fields.Add(Pair(280, diameter ? "1" : "0"));
        }

        /// <summary>
        /// The angle at a point anticlockwise from a first point to a second, of a value and a parameter by their dependencies.
        /// An arm no line of the group runs along, through its point and the vertex both, has a construction line of its own,
        /// as AutoCAD 2021 ties one: without it, it took the value set and moved nothing. The sector is 0 where the two lines
        /// run alike from the vertex and 3 where one of them runs towards it, as AutoCAD writes them; with the other it took
        /// the value and moved nothing as well.
        /// </summary>
        internal void Angle(
            Node vertex,
            Node from,
            Node to,
            double[] at,
            double[] toFrom,
            double[] toTo,
            string value,
            string parameter
        )
        {
            bool alike = Arm(from, toFrom) == Arm(to, toTo);
            Node rule = Constrain("Ac3PointAngleConstraint", false, vertex, from, to);
            rule.Fields.Add(Pair(340, value));
            rule.Fields.Add(Pair(340, parameter));
            rule.Fields.Add(Pair(280, alike ? "0" : "3"));

            // Whether the line of an arm runs from the vertex to the arm's point; the line made where there is none.
            bool Arm(Node point, double[] way)
            {
                foreach (Node line in _nodes)
                {
                    if (
                        (
                            line.Class == "AcConstrainedBoundedLine"
                            || line.Class == "AcConstrained2PointsConstructionLine"
                        )
                        && line.Fields.Count >= 8
                        && Through(line, vertex)
                        && Through(line, point)
                        && DxfDynamicProperties.Number(line.Fields[5].Value, out double x)
                        && DxfDynamicProperties.Number(line.Fields[6].Value, out double y)
                    )
                    {
                        return x * way[0] + y * way[1] > 0.0;
                    }
                }

                Line(at, way, vertex, point);
                return true;
            }

            bool Through(Node line, Node point) =>
                _nodes.Exists(n =>
                    n.Class == "AcPointCurveConstraint" && n.Links.Contains(line.Id) && n.Links.Contains(point.Id)
                );
        }

        private static void AddPoint(Node node, int code, double x, double y, double z)
        {
            node.Fields.Add(Pair(code, Real(x)));
            node.Fields.Add(Pair(code + 10, Real(y)));
            node.Fields.Add(Pair(code + 20, Real(z)));
        }

        /// <summary>
        /// The node of geometry of an entity (or a segment of a polyline), made where the group has none, with the points AutoCAD
        /// ties to it: the two ends of a line, the ends and the centre of an arc, the centre of a circle; a segment of a polyline
        /// joined to those of its neighbours the group holds, as AutoCAD joins them.
        /// </summary>
        internal Node Ensure(DxfEntity entity, int segment)
        {
            Node found = Geometry(entity, segment);

            if (found != null)
            {
                return found;
            }

            Make();
            string dependency = GeometryDependency(entity, segment);

            if (entity is DxfCircle circle)
            {
                Node round = Round("AcConstrainedCircle", dependency, circle.Center, circle.Radius);
                Attach(round, DxfConstraintReference.Centre);
                return round;
            }

            if (entity is DxfArc arc)
            {
                Node round = Round("AcConstrainedArc", dependency, arc.Center, arc.Radius);
                AddPoint(round, 10, arc.StartPoint.X, arc.StartPoint.Y, 0);
                AddPoint(round, 11, arc.EndPoint.X, arc.EndPoint.Y, 0);
                Attach(round, DxfConstraintReference.Start);
                Attach(round, DxfConstraintReference.End);
                Attach(round, DxfConstraintReference.Centre);
                return round;
            }

            Ends(entity, segment, out GeoPoint2 start, out GeoPoint2 end);

            if (entity is DxfPolyline curved && Math.Abs(curved.GetBulgeAt(segment)) > Tolerance.Default.EqualVector)
            {
                // The edge of a negative bulge runs clockwise: about (0, 0, -1), from its own start to its end.
                GeoArc2 curve = curved.GetArcSegment2dAt(segment);
                var centre = new GeoPoint3(curve.Center.X, curve.Center.Y, 0.0);
                Node round = Round(
                    "AcConstrainedArc",
                    dependency,
                    centre,
                    curve.Radius,
                    curve.IsClockwise ? -1.0 : 1.0
                );
                AddPoint(round, 10, start.X, start.Y, 0);
                AddPoint(round, 11, end.X, end.Y, 0);
                Attach(round, DxfConstraintReference.Start);
                Attach(round, DxfConstraintReference.End);
                Attach(round, DxfConstraintReference.Centre);
                Join(curved, segment, round);
                return round;
            }

            double length = Math.Sqrt((end.X - start.X) * (end.X - start.X) + (end.Y - start.Y) * (end.Y - start.Y));
            Node line = Append("AcConstrainedBoundedLine", 1);
            line.Fields.Add(Pair(330, dependency));
            line.Fields.Add(Pair(90, "0"));
            AddPoint(line, 10, start.X, start.Y, 0);
            AddPoint(line, 10, (end.X - start.X) / length, (end.Y - start.Y) / length, 0);
            line.Fields.Add(Pair(290, "0"));
            AddPoint(line, 10, start.X, start.Y, 0);
            AddPoint(line, 11, end.X, end.Y, 0);
            Node first = Attach(line, DxfConstraintReference.Start);
            Node second = Attach(line, DxfConstraintReference.End);

            if (entity is DxfPolyline polyline)
            {
                Join(polyline, segment, line);
            }

            return line;
        }

        /// <summary>Joins a segment of a polyline, its two ends tied, to those of its neighbours the group holds.</summary>
        private void Join(DxfPolyline polyline, int segment, Node node)
        {
            int count = polyline.Closed ? polyline.NumberOfVertices : polyline.NumberOfVertices - 1;
            Node before = Point(
                Geometry(polyline, segment > 0 || polyline.Closed ? (segment + count - 1) % count : -2),
                DxfConstraintReference.End
            );
            Node after = Point(
                Geometry(polyline, segment + 1 < count || polyline.Closed ? (segment + 1) % count : -2),
                DxfConstraintReference.Start
            );

            if (before != null)
            {
                Constrain("AcPointCoincidenceConstraint", true, before, Point(node, DxfConstraintReference.Start));
            }

            if (after != null)
            {
                Constrain("AcPointCoincidenceConstraint", true, Point(node, DxfConstraintReference.End), after);
            }
        }

        /// <summary>The two ends of a line, or of a segment of a polyline, in the block's plane.</summary>
        internal static void Ends(DxfEntity entity, int segment, out GeoPoint2 start, out GeoPoint2 end)
        {
            if (entity is DxfPolyline polyline)
            {
                start = polyline.GetPoint2dAt(segment);
                end = polyline.GetPoint2dAt((segment + 1) % polyline.NumberOfVertices);
                return;
            }

            var line = (DxfLine)entity;
            start = new GeoPoint2(line.StartPoint.X, line.StartPoint.Y);
            end = new GeoPoint2(line.EndPoint.X, line.EndPoint.Y);
        }

        private Node Round(string kind, string dependency, GeoPoint3 centre, double radius, double up = 1.0)
        {
            Node node = Append(kind, 1);
            node.Fields.Add(Pair(330, dependency));
            node.Fields.Add(Pair(90, "0"));
            AddPoint(node, 10, centre.X, centre.Y, 0);
            AddPoint(node, 10, 0, 0, up);
            AddPoint(node, 10, up, 0, 0);
            node.Fields.Add(Pair(40, Real(radius)));
            node.Fields.Add(Pair(40, Real(0.0)));
            node.Fields.Add(Pair(40, Real(2.0 * Math.PI)));

            if (_later)
            {
                node.Fields.Add(Pair(40, Real(0.0)));
            }

            return node;
        }

        /// <summary>The implicit point of a kind of a node of geometry and the constraints that tie it there, as AutoCAD writes them.</summary>
        internal Node Attach(Node geometry, int type)
        {
            Node point = Point(geometry, type);

            if (point != null)
            {
                return point;
            }

            point = Append("AcConstrainedImplicitPoint", 1);
            point.Fields.Add(Pair(330, "0"));
            point.Fields.Add(Pair(90, "0"));
            point.Fields.Add(Pair(280, Text(type)));
            point.Fields.Add(Pair(90, "-1"));
            point.Fields.Add(Pair(90, Text(geometry.Id)));

            // A middle is on its line as well: without it AutoCAD 2021 drops the parameter measured to it, or leaves the line.
            if (type == DxfConstraintReference.Middle)
            {
                Constrain("AcPointCurveConstraint", true, point, geometry);
            }

            Constrain(
                type == DxfConstraintReference.Middle ? "AcMidPointConstraint"
                    : type == DxfConstraintReference.Centre ? "AcCenterPointConstraint"
                    : "AcPointCurveConstraint",
                true,
                point,
                geometry
            );
            return point;
        }

        // ----- the objects -----

        /// <summary>Makes the block's network, the drawing's and the constraint group where there is none.</summary>
        private void Make()
        {
            if (_group != null)
            {
                return;
            }

            if (_network == null)
            {
                DxfDBDictionary root = _file.Database?.NamedObjectsDictionary;
                DxfItem top = Network(
                    root ?? throw new InvalidOperationException("The drawing has no dictionary to hold a network."),
                    null
                );
                _block.CreateExtensionDictionary();
                _network = Network(_block.ExtensionDictionary, top);
            }

            int index = Listed(_network, out string owner);
            _group = _file.AddObject("ACDBASSOC2DCONSTRAINTGROUP", null, b =>
            {
                b.Group(330, owner);
                Head(b, owner, index);
                b.Group(90, "2");
                b.Group(70, "0");
                string[] plane = { "0.0", "0.0", "0.0", "1.0", "0.0", "0.0", "0.0", "1.0", "0.0" };

                for (int i = 0; i < 9; i++)
                {
                    b.Group(10 * (i % 3 + 1), plane[i]);
                }

                b.Group(360, "0");
                b.Group(90, "0");
                b.Group(90, "0");

                if (_later)
                {
                    b.Group(90, "0");
                    b.Group(90, "0");
                    b.Group(290, "0");
                }

                b.Group(90, "0");
            });
            List(_network, _group.Handle, 360);
            _file.AddClass("ACDBASSOC2DCONSTRAINTGROUP", "AcDbAssoc2dConstraintGroup", 1025);
            Read();
        }

        /// <summary>The network a dictionary holds under its entry ACAD_ASSOCNETWORK, made where there is none, listed by the network given.</summary>
        private DxfItem Network(DxfDBDictionary holder, DxfItem top)
        {
            if (!(DxfDynamicProperties.Entry(holder, Entry) is DxfDBDictionary dictionary))
            {
                DxfItem made = holder.Add(Entry, "DICTIONARY", b =>
                {
                    b.Group(100, "AcDbDictionary");
                    b.Group(281, "1");
                });
                dictionary = (DxfDBDictionary)DxfDBObject.OfObject(made);
            }

            DxfItem network = DxfDynamicProperties.Entry(dictionary, Entry)?.Item;

            if (network != null)
            {
                return network;
            }

            string owner = "0";
            int index = 0;

            if (top != null)
            {
                index = Listed(top, out owner);
            }

            network = dictionary.Add(Entry, "ACDBASSOCNETWORK", b =>
            {
                Head(b, owner, index);
                b.Group(100, "AcDbAssocNetwork");
                b.Group(90, "0");
                b.Group(90, "0");
                b.Group(90, "0");
                b.Group(90, "0");
            });

            if (top != null)
            {
                List(top, network.Handle, 330);
            }

            _file.AddClass("ACDBASSOCNETWORK", "AcDbAssocNetwork", 1025);
            return network;
        }

        /// <summary>Lists a network in the drawing's own, made where there is none: gives the handle of that one and the place it takes there.</summary>
        internal static string Enlist(DxfFile file, DxfItem network, out int index)
        {
            var sheet = new DxfConstraintSheet(file, null);
            DxfItem top = sheet.Network(file.Database.NamedObjectsDictionary, null);
            index = sheet.Listed(top, out string owner);
            sheet.List(top, network.Handle, 330);
            return owner;
        }

        /// <summary>The groups of an action of a network: its version, its network, no body, its place there and no dependencies yet.</summary>
        private void Head(DxfFile.Builder b, string network, int index)
        {
            b.Group(100, Action);
            b.Group(90, _later ? "2" : "1");
            b.Group(90, "0");
            b.Group(330, network);
            b.Group(360, "0");
            b.Group(90, Text(index));
            b.Group(90, "0");
            b.Group(90, "0");

            for (int i = 0; _later && i < 4; i++)
            {
                b.Group(90, "0");
            }
        }

        /// <summary>The place the next action of a network takes: one above the last it gave.</summary>
        private int Listed(DxfItem network, out string handle)
        {
            handle = network.Handle;
            return Int(Own(network, out _, out List<DxfTypedValue> groups, out int marker)) + 1;
        }

        private string Own(DxfItem network, out int count, out List<DxfTypedValue> groups, out int marker)
        {
            groups = _file.TailOf(network, 0);
            marker = groups.FindIndex(g => g.TypeCode == 100 && g.Value?.Trim() == "AcDbAssocNetwork");

            if (marker < 0 || marker + 3 >= groups.Count)
            {
                throw Unwritable("a network it cannot read");
            }

            count = Int(groups[marker + 3].Value);
            return groups[marker + 2].Value;
        }

        /// <summary>Adds an action to a network's list, as the next it gives a place (330 or 360).</summary>
        private void List(DxfItem network, string action, int code)
        {
            int last = Int(Own(network, out int count, out List<DxfTypedValue> groups, out int marker));
            var written = new List<KeyValuePair<int, string>>();
            groups.ForEach(g => written.Add(Pair(g.TypeCode, g.Value)));
            written.Insert(marker + 4 + count, Pair(code, action));
            written[marker + 2] = Pair(90, Text(last + 1));
            written[marker + 3] = Pair(90, Text(count + 1));
            _file.ReplaceTail(network, 0, written);
        }

        /// <summary>Takes an action out of the network's list.</summary>
        private void Unlist(DxfItem network, string action)
        {
            Own(network, out int count, out List<DxfTypedValue> groups, out int marker);
            var written = new List<KeyValuePair<int, string>>();
            groups.ForEach(g => written.Add(Pair(g.TypeCode, g.Value)));
            int at = -1;

            for (int i = marker + 4; i < marker + 4 + count && i < groups.Count && at < 0; i++)
            {
                at = DxfDatabase.SameHandle(groups[i].Value?.Trim(), action) ? i : -1;
            }

            if (at < 0)
            {
                return;
            }

            written.RemoveAt(at);
            written[marker + 3] = Pair(90, Text(count - 1));
            _file.ReplaceTail(network, 0, written);
        }

        /// <summary>The next place a dependency of the group takes, counted in the group.</summary>
        private int NextDependency()
        {
            int next = Int(_action[6].Value) + 1;
            _action[6] = DxfTypedValue.Read(90, Text(next));
            return next;
        }

        /// <summary>A dependency of the group on an object: its flags, order and the object, the chain of those on an entity, its body and place.</summary>
        private DxfItem Dependency(
            string type,
            bool[] flags,
            int order,
            string on,
            string before,
            Action<DxfFile.Builder> tail
        )
        {
            int index = NextDependency();
            string group = _group.Handle;
            DxfItem made = _file.AddObject(type, null, b =>
            {
                b.Group(330, group);
                b.Group(100, "AcDbAssocDependency");
                b.Group(90, "2");
                b.Group(90, "0");
                Array.ForEach(flags, f => b.Group(290, f ? "1" : "0"));
                b.Group(90, Text(order));
                b.Group(330, on);
                b.Group(290, "0");
                b.Group(330, before);
                b.Group(330, "0");
                b.Group(360, "0");
                b.Group(90, Text(index));
                tail?.Invoke(b);
            });
            _dependencies.Add(made.Handle);
            return made;
        }

        /// <summary>The dependency on an entity, or on a segment of a polyline, chained after the one the group made on it last.</summary>
        private string GeometryDependency(DxfEntity entity, int segment)
        {
            string last = "0";

            foreach (string handle in _dependencies)
            {
                if (
                    _file.ObjectItem(handle) is DxfItem tie
                    && tie.Type == "ACDBASSOCGEOMDEPENDENCY"
                    && DxfDynamicProperties.Section(tie.Groups, "AcDbAssocDependency") is List<DxfTypedValue> held
                    && DxfDatabase.SameHandle(DxfDynamicProperties.Text(held, 330)?.Trim(), entity.Handle)
                )
                {
                    List<DxfTypedValue> chain = held.FindAll(g => g.TypeCode == 330);

                    if (chain.Count > 2 && chain[2].Value?.Trim() == "0")
                    {
                        last = handle;
                    }
                }
            }

            DxfItem made = Dependency(
                "ACDBASSOCGEOMDEPENDENCY",
                new[] { true, true, true, true },
                -10000,
                entity.Handle,
                last,
                b =>
                {
                    b.Group(100, "AcDbAssocGeomDependency");
                    b.Group(90, "0");
                    b.Group(290, "1");

                    if (segment < 0)
                    {
                        b.Group(1, "AcDbAssocSingleEdgePersSubentId");
                    }
                    else
                    {
                        int[] ids = ((DxfPolyline)entity).IdentifyVertices();
                        b.Group(1, "AcDbAssocEdgePersSubentId");
                        b.Group(90, "0");
                        b.Group(90, Text(ids[segment]));
                        b.Group(90, Text(ids[(segment + 1) % ids.Length]));
                    }

                    b.Group(290, "0");
                }
            );

            if (last != "0")
            {
                Chain(_file.ObjectItem(last), 3, made.Handle);
            }

            _file.SetReactor(entity.Item, made.Handle, true);
            _file.AddClass("ACDBASSOCGEOMDEPENDENCY", "AcDbAssocGeomDependency", 1025);
            return made.Handle;
        }

        /// <summary>Gives a dependency the one before (2) or after (3) it on its object.</summary>
        private void Chain(DxfItem dependency, int which, string handle)
        {
            if (dependency == null)
            {
                return;
            }

            List<DxfTypedValue> groups = _file.TailOf(dependency, 0);
            int at = groups.FindIndex(g => g.TypeCode == 100 && g.Value?.Trim() == "AcDbAssocDependency");

            for (int i = at + 1, seen = 0; at >= 0 && i < groups.Count; i++)
            {
                if (groups[i].TypeCode == 330 && ++seen == which)
                {
                    _file.SetValueAt(dependency, i, handle);
                    return;
                }
            }
        }

        /// <summary>A variable of the network, holding a value, and the group's dependency on it; the handle of the dependency.</summary>
        internal string AddVariable(string name, double value)
        {
            Make();
            int index = Listed(_network, out string network);
            bool whole = value == Math.Floor(value) && Math.Abs(value) <= int.MaxValue;
            string written = whole ? Text((int)value) : Real(value);
            DxfItem variable = _file.AddObject("ACDBASSOCVARIABLE", null, b =>
            {
                b.Group(330, network);
                Head(b, network, index);
                b.Group(100, "AcDbAssocVariable");
                b.Group(90, "2");
                b.Group(1, name);
                b.Group(1, written);
                b.Group(1, "AcDbCalc:1.0");
                b.Group(1, string.Empty);
                b.Group(whole ? 90 : 40, written);
                b.Group(290, "0");
                b.Group(290, "0");
                b.Group(90, "0");
            });
            List(_network, variable.Handle, 360);
            DxfItem tie = Dependency(
                "ACDBASSOCVALUEDEPENDENCY",
                new[] { true, false, true, true },
                0,
                variable.Handle,
                "0",
                b =>
                {
                    b.Group(100, "AcDbAssocValueDependency");
                    b.Group(90, "0");
                    b.Group(1, string.Empty);
                    b.Group(whole ? 90 : 40, written);
                }
            );
            _file.SetReactor(variable, tie.Handle, true);
            _file.AddClass("ACDBASSOCVARIABLE", "AcDbAssocVariable", 1025);
            _file.AddClass("ACDBASSOCVALUEDEPENDENCY", "AcDbAssocValueDependency", 1025);
            return tie.Handle;
        }

        /// <summary>The group's dependency on a constraint parameter, with the body that says it is one; its handle.</summary>
        internal string AddParameterDependency(DxfItem parameter)
        {
            Make();
            DxfItem tie = Dependency(
                "ACDBASSOCDEPENDENCY",
                new[] { false, true, false, true },
                0,
                parameter.Handle,
                "0",
                null
            );
            DxfItem body = _file.AddObject("BLOCKPARAMDEPENDENCYBODY", null, b =>
            {
                b.Group(330, tie.Handle);
                b.Group(100, "AcDbAssocDependencyBody");
                b.Group(90, "1");
                b.Group(100, "AcDbImpAssocDimDependencyBodyBase");
                b.Group(90, "1");
                b.Group(1, string.Empty);
                b.Group(100, "AcDbBlockParameterDependencyBody");
                b.Group(90, "0");
            });
            int at = _file.TailOf(tie, 0).FindIndex(g => g.TypeCode == 360);
            _file.SetValueAt(tie, at, body.Handle);
            _file.SetReactor(parameter, tie.Handle, true);
            _file.AddClass("ACDBASSOCDEPENDENCY", "AcDbAssocDependency", 1025);
            _file.AddClass("BLOCKPARAMDEPENDENCYBODY", "AcDbBlockParameterDependencyBody", 1);
            return tie.Handle;
        }

        /// <summary>Writes the group anew: its action, plane, dependencies and nodes.</summary>
        internal void Save()
        {
            if (_group == null)
            {
                return;
            }

            var written = new List<KeyValuePair<int, string>>();
            List<DxfTypedValue> groups = _file.TailOf(_group, 0);
            int marker = groups.FindIndex(g => g.TypeCode == 100 && g.Value?.Trim() == Action);
            _action.ForEach(g => written.Add(Pair(g.TypeCode, g.Value)));
            _plane.ForEach(g => written.Add(Pair(g.TypeCode, g.Value)));
            written.Add(Pair(90, Text(_dependencies.Count)));
            _dependencies.ForEach(d => written.Add(Pair(360, d)));
            written.Add(Pair(90, Text(_last)));

            if (_later)
            {
                written.Add(Pair(90, "0"));
                written.Add(Pair(90, "0"));
                written.Add(Pair(290, "0"));
                written.Add(Pair(90, Text(_nodes.Count)));
                _nodes.ForEach(n =>
                {
                    written.Add(Pair(1, n.Class));
                    written.Add(Pair(90, Text(n.Id)));
                });
            }
            else
            {
                written.Add(Pair(90, Text(_nodes.Count)));
            }

            foreach (Node node in _nodes)
            {
                if (!_later)
                {
                    written.Add(Pair(1, node.Class));
                    written.Add(Pair(330, _group.Handle));
                }

                written.Add(Pair(90, Text(node.Id)));

                if (!_later)
                {
                    written.Add(Pair(70, Text(node.Byte)));
                }

                written.Add(Pair(90, Text(node.Links.Count)));
                node.Links.ForEach(l => written.Add(Pair(90, Text(l))));

                if (_later)
                {
                    written.Add(Pair(70, Text(node.Byte)));
                }

                written.AddRange(node.Fields);
            }

            _file.ReplaceTail(_group, marker, written);
        }

        // ----- taking a dimension out -----

        /// <summary>The variable a constraint parameter's dimensional constraint reads; null where it drives none.</summary>
        internal DxfItem VariableOf(DxfItem parameter) =>
            Driven(parameter, out _, out DxfItem value) == null ? null : On(value);

        private Node Driven(DxfItem parameter, out DxfItem tie, out DxfItem value)
        {
            tie = null;
            value = null;

            foreach (Node node in _nodes)
            {
                List<KeyValuePair<int, string>> held = node.Fields.FindAll(f => f.Key == 340);

                if (held.Count < 2 || !(_file.ObjectItem(held[1].Value?.Trim()) is DxfItem driver))
                {
                    continue;
                }

                if (On(driver) is DxfItem of && DxfDatabase.SameHandle(of.Handle, parameter.Handle))
                {
                    tie = driver;
                    value = _file.ObjectItem(held[0].Value?.Trim());
                    return node;
                }
            }

            return null;
        }

        // An object, or an entity as the DIMENSION of a dimensional constraint.
        private DxfItem On(DxfItem dependency)
        {
            string handle =
                dependency == null
                    ? null
                    : DxfDynamicProperties
                        .Text(DxfDynamicProperties.Section(dependency.Groups, "AcDbAssocDependency"), 330)
                        ?.Trim();
            return handle == null ? null : _file.ObjectItem(handle) ?? _file.Database.ItemByHandle(handle);
        }

        /// <summary>
        /// The DIMENSION a dimensional constraint that reads a variable is drawn by; null where none does, or a constraint
        /// parameter drives it.
        /// </summary>
        internal DxfItem DimensionDrawing(DxfItem variable)
        {
            foreach (Node node in _nodes)
            {
                List<KeyValuePair<int, string>> held = node.Fields.FindAll(f => f.Key == 340);

                if (
                    held.Count >= 2
                    && On(_file.ObjectItem(held[0].Value?.Trim())) is DxfItem of
                    && DxfDatabase.SameHandle(of.Handle, variable.Handle)
                    && On(_file.ObjectItem(held[1].Value?.Trim())) is DxfItem drawn
                    && drawn.Type == "DIMENSION"
                )
                {
                    return drawn;
                }
            }

            return null;
        }

        /// <summary>The network's variables, in its order.</summary>
        internal List<DxfItem> Variables()
        {
            var found = new List<DxfItem>();

            if (_network != null)
            {
                foreach (DxfTypedValue value in DxfDynamicProperties.Section(_network.Groups, "AcDbAssocNetwork"))
                {
                    if (
                        value.TypeCode == 360
                        && _file.ObjectItem(value.Value) is DxfItem action
                        && action.Type == "ACDBASSOCVARIABLE"
                    )
                    {
                        found.Add(action);
                    }
                }
            }

            return found;
        }

        /// <summary>
        /// The construction lines through two points that no angle left is measured along, nor a level between them left
        /// stands on, with what tied them.
        /// </summary>
        private void RemoveArms(int vertex, int point)
        {
            if (
                _nodes.Exists(n =>
                    (n.Class == "AcHorizontalConstraint" || n.Class == "AcVerticalConstraint")
                        && n.Links.Count == 2
                        && n.Links.Contains(vertex)
                        && n.Links.Contains(point)
                    || n.Class == "Ac3PointAngleConstraint"
                        && n.Links.Count == 3
                        && (
                            n.Links[0] == vertex && (n.Links[1] == point || n.Links[2] == point)
                            || n.Links[0] == point && (n.Links[1] == vertex || n.Links[2] == vertex)
                        )
                )
            )
            {
                return;
            }

            foreach (Node arm in _nodes.FindAll(n => n.Class == "AcConstrained2PointsConstructionLine"))
            {
                List<Node> ties = _nodes.FindAll(n => n.Class == "AcPointCurveConstraint" && n.Links.Contains(arm.Id));

                if (
                    ties.Count == 2
                    && ties.Exists(t => t.Links.Contains(vertex))
                    && ties.Exists(t => t.Links.Contains(point))
                )
                {
                    ties.Add(arm);

                    foreach (Node gone in ties)
                    {
                        _nodes.Remove(gone);
                        _nodes.ForEach(n => n.Links.Remove(gone.Id));
                    }
                }
            }
        }

        /// <summary>
        /// Takes out the dimensional constraint a parameter drives, with its variable and their dependencies; the geometry it
        /// measured stays, as do the geometric constraints.
        /// </summary>
        internal void RemoveDimension(DxfItem parameter)
        {
            Node rule = Driven(parameter, out DxfItem tie, out DxfItem value);

            if (rule == null)
            {
                return;
            }

            DxfItem variable = On(value);

            if (variable != null)
            {
                Settle(variable);
                Read(variable).Reads.ForEach(Forget);
            }

            _nodes.Remove(rule);
            _nodes.ForEach(n => n.Links.Remove(rule.Id));

            if (rule.Class == "Ac3PointAngleConstraint" && rule.Links.Count == 3)
            {
                RemoveArms(rule.Links[0], rule.Links[1]);
                RemoveArms(rule.Links[0], rule.Links[2]);
            }
            var doomed = new List<DxfItem>();

            foreach (DxfTypedValue group in tie.Groups)
            {
                if (group.TypeCode == 360 && _file.ObjectItem(group.Value) is DxfItem body)
                {
                    doomed.Add(body);
                }
            }

            foreach (DxfItem dependency in new[] { tie, value })
            {
                if (dependency != null)
                {
                    _dependencies.RemoveAll(d => DxfDatabase.SameHandle(d, dependency.Handle));
                    doomed.Add(dependency);
                }
            }

            _file.SetReactor(parameter, tie.Handle, false);

            if (variable != null)
            {
                Unlist(_network, variable.Handle);
                doomed.Add(variable);
            }

            Save();
            doomed.ForEach(_file.RemoveRecord);
        }
    }
}
