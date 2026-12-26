using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// The dynamic properties of an INSERT, read as AutoCAD saved them: each parameter of the dynamic block's evaluation graph
    /// (the ACAD_EVALUATION_GRAPH under ACAD_ENHANCEDBLOCK of its BLOCK_RECORD's extension dictionary), in the order of the
    /// graph's nodes, its value the one the INSERT's representation data keeps of the parameter's node (the XRECORD named by
    /// the node's id under AcDbBlockRepresentation, AppDataCache and ACAD_ENHANCEDBLOCKDATA of the INSERT's extension
    /// dictionary), else the block's own. Nothing is worked out anew: a length is that of the points saved.
    /// </summary>
    internal static partial class DxfDynamicProperties
    {
        private const double Turn = 2.0 * Math.PI;

        private static readonly object[] None = new object[0];

        private static readonly object[] FlipStates = { (short)0, (short)1 };

        /// <summary>
        /// The properties of an INSERT of a dynamic block, as <see cref="DxfBlockReference.DynamicBlockReferencePropertyCollection"/>
        /// gives them; none for a block of no graph. A length is scaled by the INSERT's largest scale factor.
        /// </summary>
        internal static IReadOnlyList<DxfDynamicBlockReferenceProperty> Of(
            DxfBlockReference insert,
            DxfBlockTableRecord dynamic
        )
        {
            var properties = new List<DxfDynamicBlockReferenceProperty>();
            DxfDBObject graph = Entry(dynamic?.ExtensionDictionary, "ACAD_ENHANCEDBLOCK");

            if (graph?.Item == null || graph.Item.Type != "ACAD_EVALUATION_GRAPH")
            {
                return properties.AsReadOnly();
            }

            // A length is scaled by the largest factor, a mirror as its size: AutoCAD 2021 read 7.5 along x as 22.5 at the
            // scale (2, 3, 2) and as 15 at (2, 2, 1) and at (-2, 2, 2).
            GeoVector3 factors = insert.ScaleFactors;
            double scale = Math.Max(Math.Abs(factors.X), Math.Max(Math.Abs(factors.Y), Math.Abs(factors.Z)));

            DxfFile file = graph.Item.File;
            var nodes = new List<DxfItem>();
            IReadOnlyList<DxfTypedValue> drawn = graph.Item.Groups;

            foreach (DxfTypedValue group in drawn)
            {
                if (group.TypeCode == 360 && file.ObjectItem(group.Value) is DxfItem node)
                {
                    nodes.Add(node);
                }
            }

            Dictionary<string, DxfXrecord> saved = Saved(insert);
            HashSet<string> shown = ShownInState(nodes, saved);

            // The parameters an action of the graph follows, a lookup action among them: AutoCAD 2021 reads the properties of a
            // linear, an XY, a polar, a point, a rotation or a flip parameter no action follows as read only.
            HashSet<string> acting = Acting(drawn, file);

            // The properties each parameter gave, by its node's id, for a block properties table to read; and each table, by
            // the place of its property.
            var given = new Dictionary<string, List<DxfDynamicBlockReferenceProperty>>(StringComparer.Ordinal);
            var tables = new List<KeyValuePair<int, DxfItem>>();
            DxfBlockConstraints constraints = null;
            bool constrained = false;

            foreach (DxfItem node in nodes)
            {
                // Actions and grips give no property: their groups are not read.
                if (
                    node.Type != "BLOCKPROPERTIESTABLE"
                    && (
                        !node.Type.StartsWith("BLOCK", StringComparison.Ordinal)
                        || !node.Type.EndsWith("PARAMETER", StringComparison.Ordinal)
                    )
                )
                {
                    continue;
                }

                IReadOnlyList<DxfTypedValue> groups = node.SubclassGroups;
                string id = Text(Section(groups, "AcDbEvalExpr"), 90)?.Trim();
                IReadOnlyList<DxfTypedValue> cache =
                    id != null && saved.TryGetValue(id, out DxfXrecord record) ? record.Data : null;
                int before = properties.Count;

                switch (node.Type)
                {
                    case "BLOCKPROPERTIESTABLE":
                        tables.Add(new KeyValuePair<int, DxfItem>(properties.Count, node));
                        properties.Add(null);
                        break;
                    case "BLOCKUSERPARAMETER":
                        if (User(groups, cache, scale, file, properties))
                        {
                            Bind(properties, before, insert, id);
                        }

                        break;
                    case "BLOCKHORIZONTALCONSTRAINTPARAMETER":
                    case "BLOCKVERTICALCONSTRAINTPARAMETER":
                    case "BLOCKRADIALCONSTRAINTPARAMETER":
                    case "BLOCKALIGNEDCONSTRAINTPARAMETER":
                    case "BLOCKANGULARCONSTRAINTPARAMETER":
                    case "BLOCKDIAMETRICCONSTRAINTPARAMETER":
                        constraints = constrained ? constraints : DxfBlockConstraints.Of(dynamic, expressed: true);
                        constrained = true;
                        string driven = constraints?.DimensionOf(node.Handle)?.Variable;
                        Constraint(node.Type, groups, cache, scale, constraints?.Expressed(driven) == true, properties);
                        Bind(properties, before, insert, id);
                        break;
                    case "BLOCKLINEARPARAMETER":
                        Linear(groups, cache, scale, properties);
                        Bind(properties, before, insert, id);
                        break;
                    case "BLOCKPOLARPARAMETER":
                        Polar(groups, cache, scale, properties);
                        Bind(properties, before, insert, id);
                        break;
                    case "BLOCKXYPARAMETER":
                        Xy(groups, cache, scale, properties);
                        Bind(properties, before, insert, id);
                        break;
                    case "BLOCKROTATIONPARAMETER":
                        Rotation(groups, cache, properties);
                        Bind(properties, before, insert, id);
                        break;
                    case "BLOCKPOINTPARAMETER":
                        Point(groups, cache, scale, properties);
                        Bind(properties, before, insert, id);
                        break;
                    case "BLOCKFLIPPARAMETER":
                        Flip(groups, cache, properties);
                        Bind(properties, before, insert, id);
                        break;
                    case "BLOCKVISIBILITYPARAMETER":
                        Visibility(groups, cache, Led(nodes, saved), properties);
                        Bind(properties, before, insert, id);
                        break;
                    case "BLOCKLOOKUPPARAMETER":
                        Lookup(groups, id, cache, nodes, saved, KeepsLabel(graph.Item, id), properties);
                        Bind(properties, before, insert, id);
                        break;
                }

                if (id != null && !acting.Contains(id) && Followed(node.Type))
                {
                    for (int p = before; p < properties.Count; p++)
                    {
                        properties[p]?.ReadsReadOnly();
                    }
                }

                if (id != null && properties.Count > before && properties[before] != null && !given.ContainsKey(id))
                {
                    given.Add(id, properties.GetRange(before, properties.Count - before));
                }

                Shown(properties, before, node, shown);

                if (properties.Count > before && properties[before] != null)
                {
                    int origin = properties.Count;
                    Origin(node.Type, groups, cache, properties, properties[before].VisibleInCurrentVisibilityState);

                    // The Origin of a linear, an XY or a polar parameter is set (it moves the base point and the end point
                    // together); a rotation's and a constraint parameter's is read only and stays unbound.
                    if (id != null && properties.Count > origin && !properties[origin].ReadOnly)
                    {
                        properties[origin].Bind(insert, id, origin - before);

                        // AutoCAD 2021 reads it read only where no grip stands at the base point (the first 91), as it did
                        // the 153 of its sample blocks.
                        if (Text(Section(groups, "AcDbBlock2PtParameter"), 91)?.Trim() == "0")
                        {
                            properties[origin].ReadsReadOnly();
                        }
                    }
                }
            }

            // Each table reads the values the other properties show, so it is read last, in its place; one that cannot be read
            // whole gives no property.
            for (int t = tables.Count - 1; t >= 0; t--)
            {
                int at = tables[t].Key;
                DxfPropertiesTable table = DxfPropertiesTable.Of(tables[t].Value.SubclassGroups);

                if (table == null)
                {
                    properties.RemoveAt(at);
                    continue;
                }

                string id = Text(Section(tables[t].Value.SubclassGroups, "AcDbEvalExpr"), 90)?.Trim();
                short row = (short)table.Row(column => Now(column, given, nodes, scale));
                properties[at] = new DxfDynamicBlockReferenceProperty(
                    table.Name,
                    table.Description,
                    row,
                    3,
                    DxfDynamicBlockReferencePropertyUnitsType.NoUnits,
                    false,
                    None
                );

                if (id != null)
                {
                    properties[at].Bind(insert, id, 0);
                }

                // What a table to match holds reads as read only where its column holds a value twice, as AutoCAD 2021 read Width
                // of the rows 100 x 50, 200 x 80 and 200 x 50, a constraint parameter's and a user parameter's too.
                for (int c = 0; table.MustMatch && c < table.Columns.Count; c++)
                {
                    DxfPropertiesTable.Column column = table.Columns[c];

                    if (
                        column.IsAttribute
                        || column.Node == null
                        || !given.TryGetValue(column.Node, out List<DxfDynamicBlockReferenceProperty> held)
                    )
                    {
                        continue;
                    }

                    string type = nodes
                        .Find(n => Text(Section(n.SubclassGroups, "AcDbEvalExpr"), 90)?.Trim() == column.Node)
                        ?.Type;
                    int part =
                        column.Connection == "UpdatedY"
                        || column.Connection == "UpdatedDistanceY"
                        || (column.Connection == "UpdatedAngle" && type == "BLOCKPOLARPARAMETER")
                            ? 1
                            : 0;

                    if (part < held.Count && table.Twice(c))
                    {
                        held[part].ReadsReadOnly();
                    }
                }
            }

            return properties.AsReadOnly();
        }

        /// <summary>
        /// The block properties table of a block's evaluation graph, as <see cref="DxfBlockTableRecord.BlockPropertiesTable"/>
        /// gives it: the first node of the kind; each column named after the property it sets (the label of a linear, a
        /// rotation or a constraint parameter's distance, 305; of an XY parameter's x, 306, and y, 305; of a polar parameter's
        /// distance, 305, and angle, 307; of a point parameter's x and y, 303 with " X" and " Y"; the name of a user parameter's
        /// variable; the label of the visibility parameter, 301) or the tag of its attribute definition; null where the block
        /// has none or it cannot be read whole.
        /// </summary>
        internal static DxfBlockPropertiesTable Table(DxfBlockTableRecord block)
        {
            DxfDBObject graph = Entry(block.ExtensionDictionary, "ACAD_ENHANCEDBLOCK");

            if (graph?.Item == null || graph.Item.Type != "ACAD_EVALUATION_GRAPH")
            {
                return null;
            }

            DxfFile file = graph.Item.File;
            var nodes = new List<DxfItem>();

            foreach (DxfTypedValue group in graph.Item.Groups)
            {
                if (group.TypeCode == 360 && file.ObjectItem(group.Value) is DxfItem node)
                {
                    nodes.Add(node);
                }
            }

            DxfItem found = nodes.Find(n => n.Type == "BLOCKPROPERTIESTABLE");
            DxfPropertiesTable table = found == null ? null : DxfPropertiesTable.Of(found.SubclassGroups);

            if (table == null)
            {
                return null;
            }

            var columns = new List<DxfBlockPropertiesTableColumn>();
            List<DxfBlockElement> elements = DxfBlockAuthoring.Elements(block);

            foreach (DxfPropertiesTable.Column column in table.Columns)
            {
                DxfItem node = column.IsAttribute
                    ? null
                    : nodes.Find(n => Text(Section(n.SubclassGroups, "AcDbEvalExpr"), 90)?.Trim() == column.Node);
                columns.Add(Column(block, column, node, elements, file));
            }

            var rows = new List<DxfBlockPropertiesTableRow>();

            for (int r = 0; r < table.Rows.Count; r++)
            {
                rows.Add(DxfBlockPropertiesTableRow.Read(table.Rows[r], table.RowIds[r]));
            }

            return new DxfBlockPropertiesTable(table.Name, table.Description, table.MustMatch, columns, rows);
        }

        /// <summary>A column of a block properties table as the public API gives it, of the node of its parameter or its attribute definition.</summary>
        private static DxfBlockPropertiesTableColumn Column(
            DxfBlockTableRecord block,
            DxfPropertiesTable.Column column,
            DxfItem node,
            List<DxfBlockElement> elements,
            DxfFile file
        )
        {
            int.TryParse(column.Node, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id);

            if (column.IsAttribute)
            {
                DxfAttributeDefinition definition = null;

                foreach (DxfEntity e in block)
                {
                    if (DxfDatabase.SameHandle(e.Handle, column.Handle))
                    {
                        definition = e as DxfAttributeDefinition;
                        break;
                    }
                }

                return DxfBlockPropertiesTableColumn.Read(
                    block,
                    0,
                    column.Handle,
                    definition?.Tag ?? string.Empty,
                    string.Empty,
                    null,
                    definition,
                    null,
                    column.Unmatched,
                    true,
                    false,
                    false
                );
            }

            DxfBlockElement element = elements.Find(e => e.Node == id);
            bool constraint = node != null && node.Type.EndsWith("CONSTRAINTPARAMETER", StringComparison.Ordinal);
            bool polar = node?.Type == "BLOCKPOLARPARAMETER";
            int part = column.Connection == "UpdatedDistanceY" || column.Connection == "UpdatedAngle" && polar ? 1 : 0;
            DxfBlockParameterValueSet set = null;
            List<string> states = null;
            bool text = false;
            bool angle = false;

            if (constraint)
            {
                set = DxfBlockAuthoring.ValueSetOf(
                    Section(node.SubclassGroups, ConstraintSubclass(node.Type)),
                    96,
                    141,
                    175,
                    false
                );
            }
            else if (element != null && part < element.ValueSets.Count)
            {
                set = element.ValueSets[part];
            }

            if (node?.Type == "BLOCKVISIBILITYPARAMETER")
            {
                states = new List<string>();

                foreach (DxfTypedValue state in Section(node.SubclassGroups, "AcDbBlockVisibilityParameter"))
                {
                    if (state.TypeCode == 303)
                    {
                        states.Add(DxfReader.Decode(state.Value ?? string.Empty));
                    }
                }
            }
            else if (node?.Type == "BLOCKUSERPARAMETER")
            {
                string type = Text(Section(node.SubclassGroups, "AcDbBlockUserParameter"), 170)?.Trim();
                text = type == "5";
                angle = type == "4";
            }

            return DxfBlockPropertiesTableColumn.Read(
                block,
                id,
                column.Handle,
                node == null ? string.Empty : ColumnName(node, column.Connection, file),
                column.Connection,
                set,
                null,
                states?.AsReadOnly(),
                column.Unmatched,
                text,
                constraint,
                polar,
                angle
            );
        }

        /// <summary>The name of the property a column of a block properties table sets, of its parameter's node and connection.</summary>
        private static string ColumnName(DxfItem node, string connection, DxfFile file)
        {
            IReadOnlyList<DxfTypedValue> groups = node.SubclassGroups;

            switch (node.Type)
            {
                case "BLOCKXYPARAMETER":
                    return Name(Section(groups, "AcDbBlockXYParameter"), connection == "UpdatedDistanceY" ? 305 : 306);
                case "BLOCKPOLARPARAMETER":
                    return Name(Section(groups, "AcDbBlockPolarParameter"), connection == "UpdatedAngle" ? 307 : 305);
                case "BLOCKPOINTPARAMETER":
                    return Name(Section(groups, "AcDbBlockPointParameter"), 303)
                        + (connection == "UpdatedY" ? " Y" : " X");
                case "BLOCKLINEARPARAMETER":
                    return Name(Section(groups, "AcDbBlockLinearParameter"), 305);
                case "BLOCKROTATIONPARAMETER":
                    return Name(Section(groups, "AcDbBlockRotationParameter"), 305);
                case "BLOCKVISIBILITYPARAMETER":
                    return Name(Section(groups, "AcDbBlockVisibilityParameter"), 301);
                case "BLOCKRADIALCONSTRAINTPARAMETER":
                case "BLOCKANGULARCONSTRAINTPARAMETER":
                case "BLOCKDIAMETRICCONSTRAINTPARAMETER":
                    return Name(Section(groups, ConstraintSubclass(node.Type)), 305);
                case "BLOCKUSERPARAMETER":
                    DxfItem variable = file.ObjectItem(Text(Section(groups, "AcDbBlockUserParameter"), 330));
                    List<DxfTypedValue> held =
                        variable == null ? new List<DxfTypedValue>() : Section(variable.Groups, "AcDbAssocVariable");
                    return held.Count > 1 && held[1].TypeCode == 1
                        ? DxfReader.NameOf(held[1].Value ?? string.Empty)
                        : string.Empty;
                default:
                    return Name(Section(groups, "AcDbBlockLinearConstraintParameter"), 305);
            }
        }

        /// <summary>
        /// The value a column of a block properties table reads now, in the block's units, of the properties the parameter of
        /// its node gave: the distance of a linear, a polar or a constraint parameter (UpdatedDistance), the distance along x or
        /// along y of an XY parameter (UpdatedDistanceX, UpdatedDistanceY), the angle of a polar or a rotation parameter
        /// (UpdatedAngle), the x or the y of a point parameter (UpdatedX, UpdatedY), the text of a user parameter
        /// (UserVariable), the state of the visibility parameter (VisibilityState); null where the parameter gave none.
        /// </summary>
        private static object Now(
            DxfPropertiesTable.Column column,
            Dictionary<string, List<DxfDynamicBlockReferenceProperty>> given,
            List<DxfItem> nodes,
            double scale
        )
        {
            if (!given.TryGetValue(column.Node, out List<DxfDynamicBlockReferenceProperty> read))
            {
                return null;
            }

            string type = nodes
                .Find(n => Text(Section(n.SubclassGroups, "AcDbEvalExpr"), 90)?.Trim() == column.Node)
                ?.Type;
            int part;

            switch (column.Connection)
            {
                case "UpdatedDistanceY":
                case "UpdatedY":
                    part = 1;
                    break;
                case "UpdatedAngle":
                    part = type == "BLOCKPOLARPARAMETER" ? 1 : 0;
                    break;
                case "UpdatedDistance":
                case "UpdatedDistanceX":
                case "UpdatedX":
                case "UserVariable":
                case "VisibilityState":
                    part = 0;
                    break;
                default:
                    return null;
            }

            if (part >= read.Count)
            {
                return null;
            }

            DxfDynamicBlockReferenceProperty property = read[part];

            // A column of a user parameter of an angle gives radians, as the property does: the block keeps degrees.
            if (
                property.UserFactor != 0.0
                && property.UnitsType != DxfDynamicBlockReferencePropertyUnitsType.Angular
                && property.Value is double typed
            )
            {
                return typed / property.UserFactor;
            }

            if (property.Value is double number)
            {
                return property.UnitsType == DxfDynamicBlockReferencePropertyUnitsType.Distance
                    ? number / scale
                    : number;
            }

            return property.Value as string;
        }

        /// <summary>The group code a user parameter of a type (170) keeps its value by: 1 of a text, 40 of a number, 0 of no type known.</summary>
        internal static int UserValueCode(string type) =>
            type == "5" ? 1
            : type == "0" || type == "1" || type == "2" || type == "3" || type == "4" ? 40
            : 0;

        /// <summary>
        /// What a user parameter's number is multiplied by for an INSERT's property, as AutoCAD 2021 read 1.5 on an INSERT of
        /// scale 2: a distance by the scale, 3; an area by its square, 6; a volume by its cube, 12; an angle, kept in degrees,
        /// into radians.
        /// </summary>
        internal static double UserFactor(string type, double scale) =>
            type == "0" ? scale
            : type == "1" ? scale * scale
            : type == "2" ? scale * scale * scale
            : type == "4" ? Math.PI / 180.0
            : 1.0;

        /// <summary>
        /// A user parameter, of text (170 of 5) or of a number (170 of 0 to 4, <see cref="DxfUserParameterType"/>): its name, the
        /// first text of the ACDBASSOCVARIABLE it names (330) after its count, its description (301, which alone AutoCAD 2021
        /// shows, not that of the variable, its fourth text), and its value,
        /// the one the INSERT saved (1 or 40 of its data) else the variable's (the group after those four texts), a
        /// <see cref="string"/> or a <see cref="double"/> of its type's units (<see cref="UserFactor"/>), nothing allowed, as AutoCAD 2021 read Spaces of its
        /// Parking sample and Size of its Concrete Pipe (plugin D26). A user parameter of another kind gives no property;
        /// false then.
        /// </summary>
        private static bool User(
            IReadOnlyList<DxfTypedValue> groups,
            IReadOnlyList<DxfTypedValue> cache,
            double scale,
            DxfFile file,
            List<DxfDynamicBlockReferenceProperty> properties
        )
        {
            List<DxfTypedValue> own = Section(groups, "AcDbBlockUserParameter");
            string type = Text(own, 170)?.Trim();
            int code = UserValueCode(type);

            if (
                code == 0
                || !(file.ObjectItem(Text(own, 330)) is DxfItem variable)
                || variable.Type != "ACDBASSOCVARIABLE"
            )
            {
                return false;
            }

            List<DxfTypedValue> held = Section(variable.Groups, "AcDbAssocVariable");

            if (
                held.Count < 6
                || held[0].TypeCode != 90
                || held.GetRange(1, 4).Exists(g => g.TypeCode != 1)
                || (held[5].TypeCode != code && !(code == 40 && held[5].TypeCode == 90))
            )
            {
                return false;
            }

            string name = DxfReader.NameOf(held[1].Value ?? string.Empty);
            string description = DxfReader.Decode(DxfReader.Carets(Text(own, 301) ?? string.Empty));

            if (code == 1)
            {
                string text = DxfConstraintSheet.ReadText(
                    cache?.Any(g => g.TypeCode == 1) == true ? cache.First(g => g.TypeCode == 1) : held[5]
                );
                properties.Add(
                    new DxfDynamicBlockReferenceProperty(
                        name,
                        description,
                        text,
                        5,
                        DxfDynamicBlockReferencePropertyUnitsType.NoUnits,
                        false,
                        None
                    )
                );
                return true;
            }

            string kept = held[5].Value;

            foreach (DxfTypedValue group in cache ?? (IReadOnlyList<DxfTypedValue>)new DxfTypedValue[0])
            {
                if (group.TypeCode == 40)
                {
                    kept = group.Value;
                    break;
                }
            }

            if (!Number(kept, out double real))
            {
                return false;
            }

            double factor = UserFactor(type, scale);
            properties.Add(
                new DxfDynamicBlockReferenceProperty(
                    name,
                    description,
                    real * factor,
                    1,
                    type == "0" ? DxfDynamicBlockReferencePropertyUnitsType.Distance
                        : type == "1" ? DxfDynamicBlockReferencePropertyUnitsType.Area
                        : type == "4" ? DxfDynamicBlockReferencePropertyUnitsType.Angular
                        : DxfDynamicBlockReferencePropertyUnitsType.NoUnits,
                    DxfConstraintExpression.NamesVariable(DxfConstraintSheet.ReadText(held[2])),
                    None
                )
                {
                    UserFactor = factor,
                }
            );
            return true;
        }

        /// <summary>
        /// A constraint parameter a block properties table reads: its distance (305 its label, 306 its description), the length
        /// between its two points along x of a horizontal one, along y of a vertical one, and straight of an aligned or a radial
        /// one, as AutoCAD 2021 read Width and Height of its Fluorescent sample (plugin D26); of no allowed value, as AutoCAD
        /// read them. A horizontal, a vertical or a radial one is set by solving the block's constraints
        /// (<see cref="DxfBlockConstraints"/>, plugin D27), and an aligned one as AutoCAD 2021 set a block it wrote itself.
        /// </summary>
        private static void Constraint(
            string type,
            IReadOnlyList<DxfTypedValue> groups,
            IReadOnlyList<DxfTypedValue> cache,
            double scale,
            bool worked,
            List<DxfDynamicBlockReferenceProperty> properties
        )
        {
            List<DxfTypedValue> own = Section(groups, ConstraintSubclass(type));

            if (!TwoPoints(groups, cache, out double[] from, out double[] to))
            {
                return;
            }

            DxfDynamicBlockReferenceProperty property;

            if (type == "BLOCKANGULARCONSTRAINTPARAMETER")
            {
                List<double[]> points = Points(cache);
                double[] vertex = points.Count >= 4 ? points[3] : PointOf(own, 1011);
                double[] ownVertex = PointOf(own, 1011);

                if (vertex == null || ownVertex == null)
                {
                    return;
                }

                bool clockwise = Own(groups, (f, t) => Clockwise(own, ownVertex, f, t) ? 1.0 : 0.0) > 0.0;
                double angle = clockwise ? Sweep(vertex, to, from) : Sweep(vertex, from, to);
                double ownAngle = Own(groups, (f, t) => clockwise ? Sweep(ownVertex, t, f) : Sweep(ownVertex, f, t));
                property = Angle(
                    own,
                    305,
                    306,
                    Mirrored(cache) ? Normal(-angle) : angle,
                    List(own, 175, 1.0, ownAngle, true)
                );
            }
            else
            {
                property = Length(own, 305, 306, Constrained(type, from, to) * scale, List(own, 175, scale));
            }

            // AutoCAD 2021 keeps a distance worked out from an expression read only.
            if (worked)
            {
                property.HeldByExpression();
            }

            properties.Add(property);
        }

        /// <summary>The name of the subclass a constraint parameter of a type keeps its label and value set in.</summary>
        internal static string ConstraintSubclass(string type) =>
            type == "BLOCKRADIALCONSTRAINTPARAMETER" ? "AcDbBlockRadialConstraintParameter"
            : type == "BLOCKANGULARCONSTRAINTPARAMETER" ? "AcDbBlockAngularConstraintParameter"
            : type == "BLOCKDIAMETRICCONSTRAINTPARAMETER" ? "AcDbBlockDiametricConstraintParameter"
            : "AcDbBlockLinearConstraintParameter";

        /// <summary>The angle round a vertex from one point to another, anticlockwise in x and y, from 0 up to a turn.</summary>
        internal static double Sweep(double[] vertex, double[] from, double[] to) =>
            Normal(
                Math.Atan2(to[1] - vertex[1], to[0] - vertex[0]) - Math.Atan2(from[1] - vertex[1], from[0] - vertex[0])
            );

        /// <summary>
        /// Whether an angular constraint parameter runs clockwise from its first point to its second: the point of its arc
        /// (1012) stands outside the anticlockwise sweep. AutoCAD 2021 showed 315 degrees of one from 0 to 45 whose arc and
        /// constraint went the long way round, and turned its second line clockwise.
        /// </summary>
        internal static bool Clockwise(List<DxfTypedValue> own, double[] vertex, double[] from, double[] to) =>
            PointOf(own, 1012) is double[] arc && Sweep(vertex, from, arc) > Sweep(vertex, from, to);

        /// <summary>The distance a constraint parameter of a type gives between its two points: along x of a horizontal one, along y of a vertical one, else straight.</summary>
        private static double Constrained(string type, double[] from, double[] to) =>
            type == "BLOCKHORIZONTALCONSTRAINTPARAMETER" ? Math.Abs(to[0] - from[0])
            : type == "BLOCKVERTICALCONSTRAINTPARAMETER" ? Math.Abs(to[1] - from[1])
            : Distance(from, to);

        /// <summary>
        /// The property Origin of a parameter that has a base point, after the properties the parameter gave: the base point the
        /// INSERT saved of it, else the block's own, in the block's coordinates (a <see cref="GeoPoint3"/>, not scaled), of the
        /// kind 12, no units, not shown and visible where the parameter is, as AutoCAD 2021 read it of a linear, an XY, a polar,
        /// a rotation and a constraint parameter, and of no other (plugin GhDy3a). Read only for a rotation and a constraint
        /// parameter, as AutoCAD read it; bound to the INSERT where it is set, and not otherwise.
        /// </summary>
        private static void Origin(
            string type,
            IReadOnlyList<DxfTypedValue> groups,
            IReadOnlyList<DxfTypedValue> cache,
            List<DxfDynamicBlockReferenceProperty> properties,
            bool visible
        )
        {
            bool fixedBase;

            switch (type)
            {
                case "BLOCKLINEARPARAMETER":
                case "BLOCKPOLARPARAMETER":
                case "BLOCKXYPARAMETER":
                    fixedBase = false;
                    break;
                case "BLOCKROTATIONPARAMETER":
                case "BLOCKHORIZONTALCONSTRAINTPARAMETER":
                case "BLOCKVERTICALCONSTRAINTPARAMETER":
                case "BLOCKRADIALCONSTRAINTPARAMETER":
                case "BLOCKALIGNEDCONSTRAINTPARAMETER":
                case "BLOCKANGULARCONSTRAINTPARAMETER":
                case "BLOCKDIAMETRICCONSTRAINTPARAMETER":
                    fixedBase = true;
                    break;
                default:
                    return;
            }

            if (!TwoPoints(groups, cache, out double[] from, out double[] _))
            {
                return;
            }

            properties.Add(
                new DxfDynamicBlockReferenceProperty(
                    "Origin",
                    string.Empty,
                    new GeoPoint3(from[0], from[1], from[2]),
                    12,
                    DxfDynamicBlockReferencePropertyUnitsType.NoUnits,
                    fixedBase,
                    None
                )
                {
                    Show = false,
                    VisibleInCurrentVisibilityState = visible,
                }
            );
        }

        /// <summary>
        /// The ids of the parameters an action follows: an edge of the graph leads from each to an action, and not for the
        /// action carrying it alone, as a rotate and a scale of AutoCAD's samples name what they carry by an edge back.
        /// </summary>
        private static HashSet<string> Acting(IReadOnlyList<DxfTypedValue> graph, DxfFile file)
        {
            var acting = new HashSet<string>(StringComparer.Ordinal);
            var heads = new Dictionary<string, List<DxfTypedValue>>(StringComparer.Ordinal);

            foreach ((string from, DxfItem parameter, string to, DxfItem action) in Edges(graph, file))
            {
                if (
                    from == null
                    || to == null
                    || action?.Type.EndsWith("ACTION", StringComparison.Ordinal) != true
                    || !Followed(parameter?.Type)
                    || acting.Contains(from)
                )
                {
                    continue;
                }

                if (!heads.TryGetValue(to, out List<DxfTypedValue> head))
                {
                    // What the action carries stands in its head (91); the parameter it follows in the first 92 after it.
                    IReadOnlyList<DxfTypedValue> groups = action.SubclassGroups;
                    head = Section(groups, "AcDbBlockAction").FindAll(g => g.TypeCode == 91);
                    head.Insert(
                        0,
                        groups
                            .SkipWhile(g => g.TypeCode != 100 || g.Value?.Trim() != "AcDbBlockAction")
                            .FirstOrDefault(g => g.TypeCode == 92)
                    );
                    heads.Add(to, head);
                }

                if (head[0].Value?.Trim() == from || !head.Exists(g => g.TypeCode == 91 && g.Value?.Trim() == from))
                {
                    acting.Add(from);
                }
            }

            return acting;
        }

        /// <summary>Whether a parameter of the type is one actions follow: its properties are read only where none does.</summary>
        private static bool Followed(string type) =>
            type == "BLOCKLINEARPARAMETER"
            || type == "BLOCKXYPARAMETER"
            || type == "BLOCKPOLARPARAMETER"
            || type == "BLOCKPOINTPARAMETER"
            || type == "BLOCKROTATIONPARAMETER"
            || type == "BLOCKFLIPPARAMETER";

        /// <summary>Ties each property a parameter gave, where it gave one, to the INSERT, the parameter's node and its place among them, for its value to be set.</summary>
        private static void Bind(
            List<DxfDynamicBlockReferenceProperty> properties,
            int at,
            DxfBlockReference insert,
            string id
        )
        {
            for (int i = at; id != null && i < properties.Count; i++)
            {
                properties[i].Bind(insert, id, i - at);
            }
        }

        /// <summary>A linear parameter: its distance, the length from its base point to its end point (305 its label, 306 its description).</summary>
        private static void Linear(
            IReadOnlyList<DxfTypedValue> groups,
            IReadOnlyList<DxfTypedValue> cache,
            double scale,
            List<DxfDynamicBlockReferenceProperty> properties
        )
        {
            List<DxfTypedValue> own = Section(groups, "AcDbBlockLinearParameter");

            if (!TwoPoints(groups, cache, out double[] from, out double[] to))
            {
                return;
            }

            properties.Add(
                Length(own, 305, 306, Distance(from, to) * scale, List(own, 175, scale, Own(groups, Distance), false))
            );
        }

        /// <summary>
        /// A polar parameter: its distance, from its base point to its end point (305 and 306), and the angle of that line
        /// from the block's x axis (307 and 308); the list of the distance's value set counted by 175, the angle's by 176.
        /// </summary>
        private static void Polar(
            IReadOnlyList<DxfTypedValue> groups,
            IReadOnlyList<DxfTypedValue> cache,
            double scale,
            List<DxfDynamicBlockReferenceProperty> properties
        )
        {
            List<DxfTypedValue> own = Section(groups, "AcDbBlockPolarParameter");

            if (!TwoPoints(groups, cache, out double[] from, out double[] to))
            {
                return;
            }

            properties.Add(
                Length(own, 305, 306, Distance(from, to) * scale, List(own, 175, scale, Own(groups, Distance), false))
            );
            properties.Add(
                Angle(
                    own,
                    307,
                    308,
                    PolarAngle(cache, from, to),
                    List(own, 176, 1.0, Own(groups, (f, t) => Normal(Math.Atan2(t[1] - f[1], t[0] - f[0]))), true)
                )
            );
        }

        /// <summary>
        /// An XY parameter: its distance along x (306 its label, 308 its description, its list counted by 175) and along y
        /// (305, 307, 176), each the length between its two points along that axis, as AutoCAD writes the y first.
        /// </summary>
        private static void Xy(
            IReadOnlyList<DxfTypedValue> groups,
            IReadOnlyList<DxfTypedValue> cache,
            double scale,
            List<DxfDynamicBlockReferenceProperty> properties
        )
        {
            List<DxfTypedValue> own = Section(groups, "AcDbBlockXYParameter");

            if (!TwoPoints(groups, cache, out double[] from, out double[] to))
            {
                return;
            }

            properties.Add(
                Length(
                    own,
                    306,
                    308,
                    Math.Abs(to[0] - from[0]) * scale,
                    List(own, 175, scale, Own(groups, (f, t) => Math.Abs(t[0] - f[0])), false)
                )
            );
            properties.Add(
                Length(
                    own,
                    305,
                    307,
                    Math.Abs(to[1] - from[1]) * scale,
                    List(own, 176, scale, Own(groups, (f, t) => Math.Abs(t[1] - f[1])), false)
                )
            );
        }

        /// <summary>
        /// A rotation parameter: the angle of the line from its base point to its end point, from that to its base angle point
        /// (1011 of its own, the fourth point saved), counter-clockwise, from nought up to a whole turn.
        /// </summary>
        private static void Rotation(
            IReadOnlyList<DxfTypedValue> groups,
            IReadOnlyList<DxfTypedValue> cache,
            List<DxfDynamicBlockReferenceProperty> properties
        )
        {
            List<DxfTypedValue> own = Section(groups, "AcDbBlockRotationParameter");

            if (!TwoPoints(groups, cache, out double[] from, out double[] to))
            {
                return;
            }

            List<double[]> points = Points(cache);
            double[] basis = points.Count >= 4 ? points[3] : PointOf(own, 1011);

            if (basis == null)
            {
                return;
            }

            double angle =
                Math.Atan2(to[1] - from[1], to[0] - from[0]) - Math.Atan2(basis[1] - from[1], basis[0] - from[0]);
            double[] ownBasis = PointOf(own, 1011) ?? basis;
            double ownAngle = Own(groups, (f, t) =>
                Normal(Math.Atan2(t[1] - f[1], t[0] - f[0]) - Math.Atan2(ownBasis[1] - f[1], ownBasis[0] - f[0]))
            );
            properties.Add(
                Angle(own, 305, 306, Normal(Mirrored(cache) ? -angle : angle), List(own, 175, 1.0, ownAngle, true))
            );
        }

        /// <summary>
        /// Whether a flip has mirrored the points a parameter's record keeps: the direction after its two points, down (0, 0,
        /// -1) where not, is up, as AutoCAD 2021 wrote the records of a parameter a flip holds. Every point of the record is
        /// mirrored then, the base angle point of a rotation and of a polar parameter too, and an angle runs the other way round.
        /// </summary>
        private static bool Mirrored(IReadOnlyList<DxfTypedValue> cache)
        {
            List<double[]> points = Points(cache);
            return points.Count >= 3 && points[2][2] > 0.5;
        }

        /// <summary>The angle of a polar parameter from its record's points: of the line to its end point from the x axis, or, mirrored by a flip, from the fourth point back to the line.</summary>
        private static double PolarAngle(IReadOnlyList<DxfTypedValue> cache, double[] from, double[] to)
        {
            double angle = Math.Atan2(to[1] - from[1], to[0] - from[0]);
            List<double[]> points = Points(cache);
            return Normal(
                Mirrored(cache) && points.Count >= 4
                    ? Math.Atan2(points[3][1] - from[1], points[3][0] - from[0]) - angle
                    : angle
            );
        }

        /// <summary>A point parameter: its position's x and y, the label (303) with " X" and " Y" after it, both of its description (304).</summary>
        private static void Point(
            IReadOnlyList<DxfTypedValue> groups,
            IReadOnlyList<DxfTypedValue> cache,
            double scale,
            List<DxfDynamicBlockReferenceProperty> properties
        )
        {
            List<DxfTypedValue> own = Section(groups, "AcDbBlockPointParameter");
            List<double[]> points = Points(cache);
            double[] at = points.Count >= 1 ? points[0] : PointOf(Section(groups, "AcDbBlock1PtParameter"), 1010);

            if (at == null)
            {
                return;
            }

            string name = Name(own, 303);
            string description = Words(own, 304);
            properties.Add(
                new DxfDynamicBlockReferenceProperty(
                    name + " X",
                    description,
                    at[0] * scale,
                    1,
                    DxfDynamicBlockReferencePropertyUnitsType.Distance,
                    false,
                    None
                )
            );
            properties.Add(
                new DxfDynamicBlockReferenceProperty(
                    name + " Y",
                    description,
                    at[1] * scale,
                    1,
                    DxfDynamicBlockReferencePropertyUnitsType.Distance,
                    false,
                    None
                )
            );
        }

        /// <summary>A flip parameter: 1 where the INSERT saved it flipped (the last 70 of its data after the two of its head), else 0.</summary>
        private static void Flip(
            IReadOnlyList<DxfTypedValue> groups,
            IReadOnlyList<DxfTypedValue> cache,
            List<DxfDynamicBlockReferenceProperty> properties
        )
        {
            List<DxfTypedValue> own = Section(groups, "AcDbBlockFlipParameter");
            short state = 0;
            int seen = 0;

            foreach (DxfTypedValue group in cache ?? (IReadOnlyList<DxfTypedValue>)new DxfTypedValue[0])
            {
                if (
                    group.TypeCode == 70
                    && ++seen > 2
                    && short.TryParse(
                        group.Value?.Trim(),
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out short read
                    )
                )
                {
                    state = read;
                }
            }

            properties.Add(
                new DxfDynamicBlockReferenceProperty(
                    Name(own, 305),
                    Words(own, 306),
                    state,
                    3,
                    DxfDynamicBlockReferencePropertyUnitsType.NoUnits,
                    false,
                    FlipStates
                )
                {
                    StateNames = FlipNames(groups),
                }
            );
        }

        /// <summary>
        /// A visibility parameter: the state the INSERT saved (1 of its data), else the one its values lead to by chained
        /// lookup tables (<see cref="Led"/>), else the first of the parameter's states (each a 303 of its own), as AutoCAD
        /// inserts a block in it; every state allowed.
        /// </summary>
        private static void Visibility(
            IReadOnlyList<DxfTypedValue> groups,
            IReadOnlyList<DxfTypedValue> cache,
            string led,
            List<DxfDynamicBlockReferenceProperty> properties
        )
        {
            List<DxfTypedValue> own = Section(groups, "AcDbBlockVisibilityParameter");
            var states = new List<object>();

            foreach (DxfTypedValue group in own)
            {
                if (group.TypeCode == 303)
                {
                    states.Add(DxfReader.Decode(group.Value ?? string.Empty));
                }
            }

            string state = Saved(cache) ?? led ?? (states.Count > 0 ? (string)states[0] : string.Empty);
            properties.Add(
                new DxfDynamicBlockReferenceProperty(
                    Name(own, 301),
                    Words(own, 302),
                    state,
                    5,
                    DxfDynamicBlockReferencePropertyUnitsType.NoUnits,
                    false,
                    states.ToArray()
                )
            );
        }

        /// <summary>Whether the table of a lookup action, of its node's groups, looks the lookup of a node up.</summary>
        internal static bool LooksUp(IReadOnlyList<DxfTypedValue> action, string id) =>
            LookupTable(Section(action, "AcDbBlockLookupAction")).Columns.Exists(c => c.LookedUp && c.Node == id);

        /// <summary>
        /// The tables of the lookup actions no lookup parameter names (94) that look the lookup of a node up beside its own, in
        /// the graph's order: as AutoCAD writes a block where a size and a view choose the visibility state, and runs them.
        /// </summary>
        private static List<List<DxfTypedValue>> Chained(List<DxfItem> nodes, string id)
        {
            var named = new List<string>();

            foreach (DxfItem node in nodes)
            {
                if (node.Type == "BLOCKLOOKUPPARAMETER")
                {
                    named.Add(Text(Section(node.SubclassGroups, "AcDbBlockLookUpParameter"), 94)?.Trim());
                }
            }

            var chained = new List<List<DxfTypedValue>>();

            foreach (DxfItem node in nodes)
            {
                if (
                    node.Type == "BLOCKLOOKUPACTION"
                    && !named.Contains(Text(Section(node.SubclassGroups, "AcDbEvalExpr"), 90)?.Trim())
                    && LooksUp(node.SubclassGroups, id)
                )
                {
                    chained.Add(Section(node.SubclassGroups, "AcDbBlockLookupAction"));
                }
            }

            return chained;
        }

        /// <summary>
        /// The label of a chained lookup the values give: of the first of its tables, its own and the chained ones, that reads
        /// no visibility state and has a row of them, whichever of them the parameter names; null where none has. AutoCAD 2021
        /// showed a new INSERT by its sizes and not by the state the block is drawn in.
        /// </summary>
        private static string ChainedLabel(
            List<List<DxfTypedValue>> tables,
            string id,
            List<DxfItem> nodes,
            Dictionary<string, DxfXrecord> saved
        )
        {
            foreach (List<DxfTypedValue> table in tables)
            {
                LookupTableRead read = LookupTable(table);
                int column = read.Columns.FindIndex(c => c.LookedUp && c.Node == id);
                string label =
                    read.IsWhole && column >= 0 && !ReadsState(read)
                        ? Matched(read.Cells, read.Columns, read.Width, column, nodes, saved)
                        : null;

                if (label != null)
                {
                    return label;
                }
            }

            return null;
        }

        /// <summary>Whether a column of a lookup table takes the visibility state.</summary>
        private static bool ReadsState(LookupTableRead read) =>
            read.Columns.Exists(c => !c.LookedUp && c.Connection == "VisibilityState");

        /// <summary>
        /// The visibility state of an INSERT that saved none, of a block whose lookup tables are chained: the state of the
        /// first row, of a lookup's own table, of the label the chained tables give the values, as AutoCAD 2021 showed a new
        /// INSERT in the state its sizes are the row of and not in the block's first; null where the block has no such tables,
        /// no row holds the values or the INSERT saved a state.
        /// </summary>
        private static string Led(List<DxfItem> nodes, Dictionary<string, DxfXrecord> saved)
        {
            DxfItem visibility = nodes.Find(n => n.Type == "BLOCKVISIBILITYPARAMETER");
            string state =
                visibility == null ? null : Text(Section(visibility.SubclassGroups, "AcDbEvalExpr"), 90)?.Trim();

            if (state == null || saved.ContainsKey(state))
            {
                return null;
            }

            foreach (DxfItem parameter in nodes)
            {
                if (parameter.Type != "BLOCKLOOKUPPARAMETER")
                {
                    continue;
                }

                string id = Text(Section(parameter.SubclassGroups, "AcDbEvalExpr"), 90)?.Trim();
                string action = Text(Section(parameter.SubclassGroups, "AcDbBlockLookUpParameter"), 94)?.Trim();
                DxfItem own = nodes.Find(n =>
                    n.Type == "BLOCKLOOKUPACTION"
                    && Text(Section(n.SubclassGroups, "AcDbEvalExpr"), 90)?.Trim() == action
                );
                List<List<DxfTypedValue>> chained = id == null ? null : Chained(nodes, id);

                if (own == null || chained == null || chained.Count == 0)
                {
                    continue;
                }

                var tables = new List<List<DxfTypedValue>> { Section(own.SubclassGroups, "AcDbBlockLookupAction") };
                tables.AddRange(chained);
                LookupTableRead read = tables.Select(LookupTable).FirstOrDefault(r => r.IsWhole && ReadsState(r));
                int column = read?.Columns.FindIndex(c => c.LookedUp && c.Node == id) ?? -1;
                int states = read?.Columns.FindIndex(c => c.Node == state && c.Connection == "VisibilityState") ?? -1;
                string label =
                    saved.TryGetValue(id, out DxfXrecord record) && Saved(record.Data) is string kept
                        ? kept
                        : ChainedLabel(tables, id, nodes, saved);

                if (column < 0 || states < 0 || label == null)
                {
                    continue;
                }

                for (int row = 0; row < read.Rows; row++)
                {
                    if (read.Cells[row * read.Width + column] != label)
                    {
                        continue;
                    }

                    string cell = read.Cells[row * read.Width + states].Trim();

                    foreach (DxfTypedValue group in Section(visibility.SubclassGroups, "AcDbBlockVisibilityParameter"))
                    {
                        if (
                            group.TypeCode == 303
                            && string.Equals(
                                DxfReader.Decode(group.Value ?? string.Empty).Trim(),
                                cell,
                                StringComparison.OrdinalIgnoreCase
                            )
                        )
                        {
                            return DxfReader.Decode(group.Value ?? string.Empty);
                        }
                    }

                    break;
                }
            }

            return null;
        }

        /// <summary>One column of a lookup table, as <see cref="LookupTable"/> reads it: the first group of each code of its description.</summary>
        internal sealed class LookupColumn
        {
            /// <summary>The id of the parameter the column is of (94), trimmed; null where the column gives none.</summary>
            internal string Node { get; set; }

            /// <summary>What the column connects to on its parameter (304), trimmed: <c>UpdatedDistance</c>, <c>UpdatedAngle</c>, <c>VisibilityState</c>, <c>lookupString</c>; null where none.</summary>
            internal string Connection { get; set; }

            /// <summary>Whether the column is looked up (282 of 1), else an input.</summary>
            internal bool LookedUp { get; set; }

            /// <summary>The column's label of no match (305), its escapes read; empty where none.</summary>
            internal string Unmatched { get; set; } = string.Empty;

            /// <summary>Whether the column allows a reverse lookup (281 of 1).</summary>
            internal bool ReverseLookup { get; set; }
        }

        /// <summary>A lookup table as <see cref="LookupTable"/> reads it.</summary>
        internal sealed class LookupTableRead
        {
            /// <summary>The cells, row by row, their escapes read and otherwise as the file holds them.</summary>
            internal List<string> Cells { get; } = new List<string>();

            /// <summary>The columns, in the order the file describes them.</summary>
            internal List<LookupColumn> Columns { get; } = new List<LookupColumn>();

            /// <summary>The number of rows the table says it has (92); 0 where it says none.</summary>
            internal int Rows { get; set; }

            /// <summary>The number of columns the table says it has (93); 0 where it says none.</summary>
            internal int Width { get; set; }

            /// <summary>Whether the table holds what it says: a description for each column, and a cell for each row of each; a table of no rows too.</summary>
            internal bool IsWhole => Width == Columns.Count && Cells.Count == Rows * Width;
        }

        /// <summary>
        /// Reads the table of a lookup action: the groups of its <c>AcDbBlockLookupAction</c> section are the row count (92), the
        /// column count (93), the cells (302) before the first column, and then a description of each column that starts at a 303,
        /// of which the first group of each code counts.
        /// </summary>
        /// <param name="action">The groups of the action's section (<see cref="Section"/> of <c>AcDbBlockLookupAction</c>).</param>
        internal static LookupTableRead LookupTable(List<DxfTypedValue> action)
        {
            var read = new LookupTableRead
            {
                Rows = int.TryParse(
                    Text(action, 92)?.Trim(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int rows
                )
                    ? rows
                    : 0,
                Width = int.TryParse(
                    Text(action, 93)?.Trim(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int width
                )
                    ? width
                    : 0,
            };
            var seen = new HashSet<int>();

            foreach (DxfTypedValue group in action)
            {
                if (group.TypeCode == 302 && read.Columns.Count == 0)
                {
                    read.Cells.Add(DxfReader.Decode(group.Value ?? string.Empty));
                }
                else if (group.TypeCode == 303)
                {
                    read.Columns.Add(new LookupColumn());
                    seen.Clear();
                }
                else if (read.Columns.Count > 0 && seen.Add(group.TypeCode))
                {
                    LookupColumn column = read.Columns[read.Columns.Count - 1];
                    string value = group.Value ?? string.Empty;

                    switch (group.TypeCode)
                    {
                        case 94:
                            column.Node = value.Trim();
                            break;
                        case 282:
                            column.LookedUp = value.Trim() == "1";
                            break;
                        case 281:
                            column.ReverseLookup = value.Trim() == "1";
                            break;
                        case 305:
                            column.Unmatched = DxfReader.Decode(value);
                            break;
                        case 304:
                            column.Connection = value.Trim();
                            break;
                    }
                }
            }

            return read;
        }

        /// <summary>
        /// A lookup parameter: the value the INSERT saved (1 of its data); its column of the lookup table of the action its 94
        /// names, the column whose node (94) is the parameter's, gives the values allowed, each once, in the order of the rows.
        /// Where the INSERT saved none, a table with columns to look up from gives the cell of the first row whose inputs are
        /// the values the INSERT shows, as <see cref="Matched"/> says, else the column's label of no match (305), which is then
        /// allowed too; a table of none its first value. Read only where the column allows no reverse lookup (281 of 0), and
        /// then of its label of no match allowed last whatever it reads, as AutoCAD 2021 gave Custom last of the values of each
        /// read-only lookup of its samples, Bore Tolerance, Ball Count and Static Load of Roller Bearing among them (plugin
        /// D26b). A lookup that <see cref="KeepsLabel"/> its row shows an empty text until a row of it is set.
        /// </summary>
        private static void Lookup(
            IReadOnlyList<DxfTypedValue> groups,
            string id,
            IReadOnlyList<DxfTypedValue> cache,
            List<DxfItem> nodes,
            Dictionary<string, DxfXrecord> saved,
            bool keepsLabel,
            List<DxfDynamicBlockReferenceProperty> properties
        )
        {
            List<DxfTypedValue> own = Section(groups, "AcDbBlockLookUpParameter");
            string action = Text(own, 94)?.Trim();
            List<DxfTypedValue> table = null;

            foreach (DxfItem node in nodes)
            {
                if (
                    node.Type == "BLOCKLOOKUPACTION"
                    && Text(Section(node.SubclassGroups, "AcDbEvalExpr"), 90)?.Trim() == action
                )
                {
                    table = Section(node.SubclassGroups, "AcDbBlockLookupAction");
                    break;
                }
            }

            // A parameter no lookup action is added to shows an empty text, read only, as AutoCAD 2021 gave Spare.
            if (table == null && id != null)
            {
                properties.Add(
                    new DxfDynamicBlockReferenceProperty(
                        Name(own, 303),
                        Words(own, 304),
                        string.Empty,
                        5,
                        DxfDynamicBlockReferencePropertyUnitsType.NoUnits,
                        true,
                        None
                    )
                );
                return;
            }

            if (
                table == null
                || id == null
                || !int.TryParse(
                    Text(table, 93)?.Trim(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int width
                )
                || width <= 0
            )
            {
                return;
            }

            LookupTableRead read = LookupTable(table);
            List<string> cells = read.Cells;
            List<LookupColumn> columns = read.Columns;
            int column = columns.FindIndex(c => c.Node == id);

            if (column < 0 || column >= width)
            {
                return;
            }

            var allowed = new List<object>();

            for (int at = column; at < cells.Count; at += width)
            {
                if (!allowed.Contains(cells[at]))
                {
                    allowed.Add(cells[at]);
                }
            }

            bool inputs = columns.Exists(c => !c.LookedUp);
            string unmatched = columns[column].Unmatched;
            List<List<DxfTypedValue>> chained = Chained(nodes, id);
            string sized = null;

            if (chained.Count > 0)
            {
                var tables = new List<List<DxfTypedValue>> { table };
                tables.AddRange(chained);

                // A table of sizes of its own with no row of them shows its label of no match.
                sized = ChainedLabel(tables, id, nodes, saved) ?? (ReadsState(read) ? null : unmatched);
            }

            string value = Saved(cache)
                ?? (
                    keepsLabel ? string.Empty
                    : sized != null ? sized
                    : inputs ? Matched(cells, columns, width, column, nodes, saved) ?? unmatched
                    : allowed.Count > 0 ? (string)allowed[0]
                    : unmatched
                );

            bool readOnly = !columns[column].ReverseLookup;

            if (inputs && (value == unmatched || readOnly) && !allowed.Contains(unmatched))
            {
                allowed.Add(unmatched);
            }

            properties.Add(
                new DxfDynamicBlockReferenceProperty(
                    Name(own, 303),
                    Words(own, 304),
                    value,
                    5,
                    DxfDynamicBlockReferencePropertyUnitsType.NoUnits,
                    readOnly,
                    allowed.ToArray()
                )
            );
        }

        /// <summary>
        /// Whether a lookup parameter, by its node's id, keeps the label last set whatever its inputs are set to: where an edge
        /// of the graph leads to it from an action that carries it, a scale, a rotate or a move, as AutoCAD 2021 read Size of
        /// its Hex Nut (mm) samples, whose scale carries the lookup, empty at Nut Size 5, at 0.5 and at 17.5, and M35 once Size
        /// was set to it. An action that lists the lookup with no edge to it, as the scale of Hex Socket Bolt (Side), and a
        /// flip leave it reading its rows (check df4).
        /// </summary>
        internal static bool KeepsLabel(DxfItem graph, string id) =>
            EdgesInto(graph, id)
                .Exists(from =>
                    from.Type == "BLOCKSCALEACTION"
                    || from.Type == "BLOCKROTATEACTION"
                    || from.Type == "BLOCKMOVEACTION"
                );

        /// <summary>
        /// The nodes of an evaluation graph an edge leads from to the node of an id, each with its id and its type, in the
        /// order of the edges; none where the graph has no node of the id.
        /// </summary>
        internal static List<(string Id, string Type)> EdgesInto(DxfItem graph, string id) =>
            Edges(graph.Groups, graph.File).FindAll(e => e.To == id).ConvertAll(e => (e.From, e.FromNode?.Type));

        /// <summary>The edges of an evaluation graph, in their order: the ids of the two nodes of each and the nodes.</summary>
        private static List<(string From, DxfItem FromNode, string To, DxfItem ToNode)> Edges(
            IReadOnlyList<DxfTypedValue> groups,
            DxfFile file
        )
        {
            var ids = new List<string>();
            var nodes = new List<DxfItem>();
            var edges = new List<(string From, DxfItem FromNode, string To, DxfItem ToNode)>();
            int at = 0;

            while (at < groups.Count && groups[at].TypeCode != 91)
            {
                at++;
            }

            for (; at + 7 < groups.Count && groups[at].TypeCode == 91; at += 8)
            {
                ids.Add(groups[at + 2].Value?.Trim());
                nodes.Add(file.ObjectItem(groups[at + 3].Value));
            }

            for (; at + 9 < groups.Count && groups[at].TypeCode == 92; at += 10)
            {
                if (
                    int.TryParse(groups[at + 3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int from)
                    && int.TryParse(
                        groups[at + 4].Value,
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out int to
                    )
                    && from >= 0
                    && from < ids.Count
                    && to >= 0
                    && to < ids.Count
                )
                {
                    edges.Add((ids[from], nodes[from], ids[to], nodes[to]));
                }
            }

            return edges;
        }

        /// <summary>
        /// The cell of a lookup's column, by its index, of the first row whose input cells are the values the INSERT shows its
        /// inputs at, within the point tolerance of <see cref="Tolerance.Default"/>, in the block's units, or an angle, taken
        /// into a turn, within its vector tolerance: the distance of a linear or a polar parameter (UpdatedDistance), the x or the
        /// y of a point parameter (UpdatedX, UpdatedY), the distance along x or along y of an XY parameter (UpdatedDistanceX,
        /// UpdatedDistanceY), the angle of a polar or a rotation parameter (UpdatedAngle), each as the INSERT saved it, else the
        /// block's own, as AutoCAD 2021 read Small on an INSERT of a lookup block itself whose Width 100 and Height 50 were the
        /// row Small's (plugin v21b); the state a visibility parameter shows (VisibilityState), the text alike, as AutoCAD read
        /// Part Number SSI-4 of its Shoulder Screw sample by its length and its state 4-40 (plugin D26b); null where no row
        /// holds them, or an input is of another kind.
        /// </summary>
        private static string Matched(
            List<string> cells,
            List<LookupColumn> columns,
            int width,
            int column,
            List<DxfItem> nodes,
            Dictionary<string, DxfXrecord> saved
        )
        {
            var inputs = new List<KeyValuePair<int, double>>();
            var angles = new HashSet<int>();
            var states = new List<KeyValuePair<int, string>>();

            for (int c = 0; c < width; c++)
            {
                if (c >= columns.Count)
                {
                    return null;
                }

                LookupColumn described = columns[c];

                if (described.LookedUp)
                {
                    continue;
                }

                string node = described.Node;
                string connection = described.Connection;
                DxfItem parameter =
                    node == null
                        ? null
                        : nodes.Find(n => Text(Section(n.SubclassGroups, "AcDbEvalExpr"), 90)?.Trim() == node);
                IReadOnlyList<DxfTypedValue> cache =
                    node != null && saved.TryGetValue(node, out DxfXrecord record) ? record.Data : null;

                if (
                    (parameter?.Type == "BLOCKLINEARPARAMETER" || parameter?.Type == "BLOCKPOLARPARAMETER")
                    && connection == "UpdatedDistance"
                    && TwoPoints(parameter.SubclassGroups, cache, out double[] from, out double[] to)
                )
                {
                    inputs.Add(new KeyValuePair<int, double>(c, Distance(from, to)));
                }
                else if (
                    parameter?.Type.EndsWith("CONSTRAINTPARAMETER", StringComparison.Ordinal) == true
                    && parameter.Type != "BLOCKANGULARCONSTRAINTPARAMETER"
                    && connection == "UpdatedDistance"
                    && TwoPoints(parameter.SubclassGroups, cache, out from, out to)
                )
                {
                    inputs.Add(new KeyValuePair<int, double>(c, Constrained(parameter.Type, from, to)));
                }
                else if (
                    parameter?.Type == "BLOCKXYPARAMETER"
                    && (connection == "UpdatedDistanceX" || connection == "UpdatedDistanceY")
                    && TwoPoints(parameter.SubclassGroups, cache, out from, out to)
                )
                {
                    inputs.Add(
                        new KeyValuePair<int, double>(
                            c,
                            connection == "UpdatedDistanceX" ? Math.Abs(to[0] - from[0]) : Math.Abs(to[1] - from[1])
                        )
                    );
                }
                else if (
                    parameter?.Type == "BLOCKPOLARPARAMETER"
                    && connection == "UpdatedAngle"
                    && TwoPoints(parameter.SubclassGroups, cache, out from, out to)
                )
                {
                    inputs.Add(new KeyValuePair<int, double>(c, PolarAngle(cache, from, to)));
                    angles.Add(c);
                }
                else if (
                    (
                        parameter?.Type == "BLOCKROTATIONPARAMETER"
                        || parameter?.Type == "BLOCKANGULARCONSTRAINTPARAMETER"
                    )
                    && connection == "UpdatedAngle"
                )
                {
                    var turned = new List<DxfDynamicBlockReferenceProperty>();

                    if (parameter.Type == "BLOCKROTATIONPARAMETER")
                    {
                        Rotation(parameter.SubclassGroups, cache, turned);
                    }
                    else
                    {
                        Constraint(parameter.Type, parameter.SubclassGroups, cache, 1.0, false, turned);
                    }

                    if (turned.Count == 0)
                    {
                        return null;
                    }

                    inputs.Add(new KeyValuePair<int, double>(c, (double)turned[0].Value));
                    angles.Add(c);
                }
                else if (parameter?.Type == "BLOCKFLIPPARAMETER" && connection == "UpdatedFlip")
                {
                    var flipped = new List<DxfDynamicBlockReferenceProperty>();
                    Flip(parameter.SubclassGroups, cache, flipped);

                    if (flipped.Count == 0)
                    {
                        return null;
                    }

                    inputs.Add(new KeyValuePair<int, double>(c, Convert.ToDouble(flipped[0].Value)));
                }
                else if (parameter?.Type == "BLOCKVISIBILITYPARAMETER" && connection == "VisibilityState")
                {
                    var shown = new List<DxfDynamicBlockReferenceProperty>();
                    Visibility(parameter.SubclassGroups, cache, null, shown);
                    states.Add(new KeyValuePair<int, string>(c, (string)shown[0].Value));
                }
                else if (
                    parameter?.Type == "BLOCKPOINTPARAMETER"
                    && (connection == "UpdatedX" || connection == "UpdatedY")
                )
                {
                    List<double[]> points = Points(cache);
                    double[] at =
                        points.Count >= 1
                            ? points[0]
                            : PointOf(Section(parameter.SubclassGroups, "AcDbBlock1PtParameter"), 1010);

                    if (at == null)
                    {
                        return null;
                    }

                    inputs.Add(new KeyValuePair<int, double>(c, connection == "UpdatedX" ? at[0] : at[1]));
                }
                else
                {
                    return null;
                }
            }

            for (int row = 0; row + width <= cells.Count; row += width)
            {
                if (
                    inputs.TrueForAll(i =>
                        DxfBlockLookupGridColumn.Holds(
                            cells[row + i.Key],
                            i.Value,
                            angles.Contains(i.Key) ? Tolerance.Default.EqualVector : Tolerance.Default.EqualPoint
                        )
                    ) && states.TrueForAll(s => string.Equals(cells[row + s.Key], s.Value, StringComparison.Ordinal))
                )
                {
                    return cells[row + column];
                }
            }

            return null;
        }

        /// <summary>A length property of a label and a description of the codes given.</summary>
        private static DxfDynamicBlockReferenceProperty Length(
            List<DxfTypedValue> own,
            int name,
            int description,
            double value,
            object[] allowed
        ) =>
            new DxfDynamicBlockReferenceProperty(
                Name(own, name),
                Words(own, description),
                value,
                1,
                DxfDynamicBlockReferencePropertyUnitsType.Distance,
                false,
                allowed
            );

        /// <summary>An angle property of a label and a description of the codes given.</summary>
        private static DxfDynamicBlockReferenceProperty Angle(
            List<DxfTypedValue> own,
            int name,
            int description,
            double value,
            object[] allowed
        ) =>
            new DxfDynamicBlockReferenceProperty(
                Name(own, name),
                Words(own, description),
                value,
                1,
                DxfDynamicBlockReferencePropertyUnitsType.Angular,
                false,
                allowed
            );

        /// <summary>
        /// The base point and end point of a parameter of two points: the first two points the INSERT saved, else the block's
        /// own (1010 and 1011 of AcDbBlock2PtParameter); false where neither can be read.
        /// </summary>
        private static bool TwoPoints(
            IReadOnlyList<DxfTypedValue> groups,
            IReadOnlyList<DxfTypedValue> cache,
            out double[] from,
            out double[] to
        )
        {
            List<double[]> points = Points(cache);

            if (points.Count >= 2)
            {
                from = points[0];
                to = points[1];
                return true;
            }

            List<DxfTypedValue> two = Section(groups, "AcDbBlock2PtParameter");
            from = PointOf(two, 1010);
            to = PointOf(two, 1011);
            return from != null && to != null;
        }

        /// <summary>A measure of the block's own two points of a parameter (1010 and 1011 of AcDbBlock2PtParameter); not a number where they cannot be read.</summary>
        private static double Own(IReadOnlyList<DxfTypedValue> groups, Func<double[], double[], double> measure) =>
            TwoPoints(groups, null, out double[] from, out double[] to) ? measure(from, to) : double.NaN;

        /// <summary>The points of an INSERT's data of a node (10, 20, 30 each), in order; none where it has none.</summary>
        private static List<double[]> Points(IReadOnlyList<DxfTypedValue> cache)
        {
            var points = new List<double[]>();

            for (int i = 0; cache != null && i + 2 < cache.Count; i++)
            {
                if (
                    cache[i].TypeCode == 10
                    && cache[i + 1].TypeCode == 20
                    && cache[i + 2].TypeCode == 30
                    && Number(cache[i].Value, out double x)
                    && Number(cache[i + 1].Value, out double y)
                    && Number(cache[i + 2].Value, out double z)
                )
                {
                    points.Add(new[] { x, y, z });
                    i += 2;
                }
            }

            return points;
        }

        /// <summary>The text an INSERT saved of a node (its 1), letters read; null where it saved none.</summary>
        private static string Saved(IReadOnlyList<DxfTypedValue> cache)
        {
            foreach (DxfTypedValue group in cache ?? (IReadOnlyList<DxfTypedValue>)new DxfTypedValue[0])
            {
                if (group.TypeCode == 1)
                {
                    return DxfReader.Decode(group.Value ?? string.Empty);
                }
            }

            return null;
        }

        /// <summary>
        /// The highest id of a node that an INSERT of an anonymous block of the block still saves data of, nought for none: a block
        /// whose evaluation graph was taken out (every parameter erased in the Block Editor and saved) keeps its anonymous blocks
        /// and their INSERTs, which hold the values of the parameters it had by their node's id, so that a graph made anew for it
        /// starts above that id and gives the new parameters none of the old numbers.
        /// </summary>
        internal static int HighestSavedNode(DxfBlockTableRecord block)
        {
            IReadOnlyList<DxfBlockTableRecord> anonymous = block.GetAnonymousBlocks();
            DxfDatabase database = block.File?.Database;
            int highest = 0;

            if (anonymous.Count == 0 || database == null)
            {
                return highest;
            }

            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (DxfBlockTableRecord record in anonymous)
            {
                names.Add(record.Name);
            }

            foreach (DxfBlockTableRecord owner in database.BlockTable)
            {
                foreach (DxfEntity entity in owner)
                {
                    if (!(entity is DxfBlockReference insert) || insert.IsErased || !names.Contains(insert.Name))
                    {
                        continue;
                    }

                    foreach (string key in Saved(insert).Keys)
                    {
                        if (int.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id))
                        {
                            highest = Math.Max(highest, id);
                        }
                    }
                }
            }

            return highest;
        }

        /// <summary>
        /// The data the INSERT's representation keeps of each node of its dynamic block, by the node's id: the XRECORDs of
        /// ACAD_ENHANCEDBLOCKDATA under AppDataCache under AcDbBlockRepresentation of its extension dictionary; none where it
        /// has none, as an INSERT of the dynamic block itself.
        /// </summary>
        internal static Dictionary<string, DxfXrecord> Saved(DxfBlockReference insert)
        {
            var saved = new Dictionary<string, DxfXrecord>(StringComparer.Ordinal);
            DxfDBDictionary data =
                Entry(
                    Entry(
                        Entry(insert.ExtensionDictionary, "AcDbBlockRepresentation") as DxfDBDictionary,
                        "AppDataCache"
                    ) as DxfDBDictionary,
                    "ACAD_ENHANCEDBLOCKDATA"
                ) as DxfDBDictionary;

            if (data == null)
            {
                return saved;
            }

            foreach (DxfDBDictionaryEntry entry in data)
            {
                if (entry.Value is DxfXrecord record && !saved.ContainsKey(entry.Key.Trim()))
                {
                    saved.Add(entry.Key.Trim(), record);
                }
            }

            return saved;
        }

        /// <summary>
        /// Gives the INSERTs of a dynamic block that saved a visibility state under a name it has given up, renamed or
        /// deleted, the first state instead, as AutoCAD 2021's BEDIT leaves them.
        /// </summary>
        /// <param name="block">The dynamic block, its visibility parameter written already.</param>
        /// <param name="was">The name the INSERTs saved.</param>
        /// <param name="now">The name they are given.</param>
        internal static void Restate(DxfBlockTableRecord block, string was, string now)
        {
            DxfItem node = DxfDynamicBlockWriter.NodeOf(block, "BLOCKVISIBILITYPARAMETER");
            string id = node == null ? null : Text(Section(node.SubclassGroups, "AcDbEvalExpr"), 90)?.Trim();

            if (id == null)
            {
                return;
            }

            foreach (DxfBlockTableRecord owner in block.Item.File.Database.BlockTable)
            {
                foreach (DxfEntity entity in owner)
                {
                    if (
                        !(entity is DxfBlockReference insert)
                        || insert.IsErased
                        || !DxfDatabase.SameHandle(insert.DynamicBlockTableRecord?.Handle, block.Handle)
                        || !Saved(insert).TryGetValue(id, out DxfXrecord record)
                        || !string.Equals(Saved(record.Data), was, StringComparison.OrdinalIgnoreCase)
                    )
                    {
                        continue;
                    }

                    record.SetKept(record.Data.Select(g => g.TypeCode == 1 ? new DxfTypedValue(1, now) : g).ToList());
                }
            }
        }

        /// <summary>
        /// The base point the INSERT saved of each node it saved two points or more of, by the node's id, and the point saved
        /// after it, the end point: the first two points of the record of a linear, an XY, a polar, a rotation or a flip
        /// parameter, six numbers; none where it saved none.
        /// </summary>
        internal static Dictionary<string, double[]> SavedBases(DxfBlockReference insert)
        {
            var bases = new Dictionary<string, double[]>(StringComparer.Ordinal);

            foreach (KeyValuePair<string, DxfXrecord> saved in Saved(insert))
            {
                List<double[]> points = Points(saved.Value.Data);

                if (points.Count >= 2)
                {
                    bases.Add(saved.Key, points[0].Concat(points[1]).ToArray());
                }
            }

            return bases;
        }

        /// <summary>The object of a dictionary's entry; null where the dictionary is none or has no entry of the name.</summary>
        internal static DxfDBObject Entry(DxfDBDictionary dictionary, string name) =>
            dictionary != null && dictionary.Contains(name) ? dictionary.GetAt(name) : null;

        /// <summary>
        /// The groups of a subclass of an object's record: those after its marker (100) up to the next marker or the
        /// extended data; none where the record has no such marker.
        /// </summary>
        internal static List<DxfTypedValue> Section(IReadOnlyList<DxfTypedValue> groups, string marker)
        {
            var section = new List<DxfTypedValue>();
            bool inside = false;

            foreach (DxfTypedValue group in groups)
            {
                if (group.TypeCode == 100 || group.TypeCode == 1001)
                {
                    if (inside)
                    {
                        break;
                    }

                    inside =
                        group.TypeCode == 100 && string.Equals(group.Value?.Trim(), marker, StringComparison.Ordinal);
                    continue;
                }

                if (inside)
                {
                    section.Add(group);
                }
            }

            return section;
        }

        /// <summary>The value of the first group of a code; null where there is none.</summary>
        internal static string Text(List<DxfTypedValue> groups, int code)
        {
            foreach (DxfTypedValue group in groups)
            {
                if (group.TypeCode == code)
                {
                    return group.Value;
                }
            }

            return null;
        }

        /// <summary>
        /// A label: the first group of a code, its escapes read, its spaces kept, as AutoCAD 2021 lists a property whose
        /// label ends in one.
        /// </summary>
        private static string Name(List<DxfTypedValue> groups, int code) => Words(groups, code);

        /// <summary>A description: the first group of a code, its escapes read, its spaces kept.</summary>
        private static string Words(List<DxfTypedValue> groups, int code) =>
            DxfReader.Decode(Text(groups, code) ?? string.Empty);

        /// <summary>The point of a code and the two after it by ten (1010, 1020, 1030); null where it cannot be read.</summary>
        internal static double[] PointOf(List<DxfTypedValue> groups, int code) =>
            Number(Text(groups, code), out double x)
            && Number(Text(groups, code + 10), out double y)
            && Number(Text(groups, code + 20) ?? "0", out double z)
                ? new[] { x, y, z }
                : null;

        /// <summary>
        /// The list of a value set: the reals after the group of a code that counts them (175 or 176), each scaled, where the
        /// flags of the set (96 before 175, 97 before 176) hold 8, a list; none where they do not, as AutoCAD 2021 gave none
        /// of a list of three under the flags 1, 2 and 4, and the three under 8; none where the count is nought, or the list
        /// cannot be read whole. The block's own value is one of the list where it was written without it, put after the last
        /// value below it (the first where none is), as AutoCAD 2021 gave Door Size of its Door sample, own 750, the values
        /// 600, 700, 750, 800, 900, 1000 of the list written without 750, and the own 100 of the list written 300, 200, 50 last
        /// (plugin D26b); a value the INSERT shows off the list is not added. A distance within the point tolerance of
        /// <see cref="Tolerance.Default"/> of the own one, an angle within its vector tolerance round the circle, is it.
        /// </summary>
        private static object[] List(
            List<DxfTypedValue> groups,
            int countCode,
            double scale,
            double own = double.NaN,
            bool angle = false
        )
        {
            int at = groups.FindIndex(g => g.TypeCode == countCode);
            int flags = groups.FindIndex(g => g.TypeCode == (countCode == 175 ? 96 : 97));

            if (
                flags < 0
                || !int.TryParse(
                    groups[flags].Value?.Trim(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int set
                )
                || (set & 8) == 0
            )
            {
                return None;
            }

            if (
                at < 0
                || !int.TryParse(
                    groups[at].Value?.Trim(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int count
                )
                || count <= 0
                || at + count >= groups.Count
            )
            {
                return None;
            }

            var values = new List<double>(count + 1);

            for (int i = 0; i < count; i++)
            {
                if (!Number(groups[at + 1 + i].Value, out double value))
                {
                    return None;
                }

                values.Add(value);
            }

            if (
                !double.IsNaN(own)
                && !values.Exists(v =>
                    angle
                        ? Round(v, own) <= Tolerance.Default.EqualVector
                        : Math.Abs(v - own) <= Tolerance.Default.EqualPoint
                )
            )
            {
                values.Insert(values.FindLastIndex(v => v < own) + 1, own);
            }

            return values.ConvertAll(v => (object)(v * scale)).ToArray();
        }

        /// <summary>How far apart two angles are round the circle, from nought to pi.</summary>
        internal static double Round(double a, double b)
        {
            double apart = Math.Abs(a - b) % Turn;
            return apart > Math.PI ? Turn - apart : apart;
        }

        internal static bool Number(string text, out double value) =>
            Numbers.TryRead(text?.Trim(), out value) && Guard.IsFinite(value);

        private static double Distance(double[] from, double[] to)
        {
            double dx = to[0] - from[0];
            double dy = to[1] - from[1];
            double dz = to[2] - from[2];
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        /// <summary>An angle taken into a turn: from nought up to, not including, 2 pi.</summary>
        internal static double Normal(double angle)
        {
            double turned = angle % Turn;

            if (turned < 0.0)
            {
                turned += Turn;
            }

            return turned >= Turn ? 0.0 : turned;
        }
    }
}
