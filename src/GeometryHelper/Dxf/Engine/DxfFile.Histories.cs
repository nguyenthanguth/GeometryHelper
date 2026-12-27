using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// The history of a 3DSOLID as records of their own: its ACSH_HISTORY_CLASS (the solid names it, 350), the evaluation graph
    /// the history owns (360) and the node of each step the graph owns. Each is held by its handle in the drawing it was taken
    /// from and its groups from the first subclass marker on, to be written into a drawing for a copy of the solid.
    /// </summary>
    internal sealed class DxfSolidHistory
    {
        /// <summary>The records: the history, the graph, then the nodes in the order of the graph.</summary>
        public readonly List<Node> Records = new List<Node>();

        /// <summary>The drawing the records were taken from.</summary>
        public DxfFile Source;

        /// <summary>Whether the drawing was of R2013 or later, which keeps the bits of a spline another way.</summary>
        public bool After2013;

        /// <summary>One record of a history: its type, its handle and its groups (code and value) from its first marker.</summary>
        internal sealed class Node
        {
            public string Type;
            public string Handle;
            public List<KeyValuePair<int, string>> Groups;
        }

        /// <summary>A copy whose groups can be moved without moving these, for a clone of a clone.</summary>
        public DxfSolidHistory Copy()
        {
            var copy = new DxfSolidHistory { Source = Source, After2013 = After2013 };
            copy.Records.AddRange(
                Records.Select(r => new Node
                {
                    Type = r.Type,
                    Handle = r.Handle,
                    Groups = new List<KeyValuePair<int, string>>(r.Groups),
                })
            );
            return copy;
        }

        /// <summary>
        /// Whether a curve the history holds is a spline (the entity type 36 before its bits: a profile or a path under 92 or 93,
        /// a section, a guide or a path of a loft under 93, 96 or 98), which a drawing across R2013 from its own cannot read.
        /// </summary>
        public bool HoldsSpline =>
            Records.Any(r =>
                Enumerable
                    .Range(0, Math.Max(0, r.Groups.Count - 2))
                    .Any(i =>
                        (
                            r.Groups[i].Key == 92
                            || r.Groups[i].Key == 93
                            || r.Groups[i].Key == 96
                            || r.Groups[i].Key == 98
                        )
                        && r.Groups[i].Value.Trim() == "36"
                        && r.Groups[i + 2].Key == 310
                    )
            );

        /// <summary>
        /// Moves the history with its solid by a move, a turn, a mirror or a scale alike along every axis, as AutoCAD 2021 moves
        /// it (measured by MOVE, ROTATE3D, SCALE and MIRROR3D).         /// (measured by MOVE, ROTATE3D, SCALE and MIRROR3D). The matrix of each primitive and of each step made of curves is
        /// composed with the transformation;
        /// that of a primitive without its scale, which its lengths, like the radii of a fillet and the distances of a chamfer,
        /// take: a box 10 by 20 by 30 scaled by 2 is a box 20 by 40 by 60 in its history. An extrusion, a sweep, a revolution
        /// and a loft keep the scale in their matrix, and what they were made from is written anew, moved: the curves
        /// (<see cref="DwgEmbeddedCurve"/>) and ACIS data, the direction of an extrusion, the axis of a revolution and the
        /// matrices of a sweep. Of a BREP step the body alone is moved. False, with nothing changed, where a step holds
        /// something that cannot be moved: a class not known, a number that is none or a curve of a kind the library does not read.
        /// </summary>
        public bool TryMove(GeoTransform3 transform)
        {
            if (!DxfOcsTransform.IsUniform3D(transform))
            {
                return false;
            }

            GeoVector3 x = transform.Transform(new GeoVector3(1.0, 0.0, 0.0));
            GeoVector3 y = transform.Transform(new GeoVector3(0.0, 1.0, 0.0));
            GeoVector3 z = transform.Transform(new GeoVector3(0.0, 0.0, 1.0));
            GeoPoint3 shift = transform.Transform(new GeoPoint3(0.0, 0.0, 0.0));
            double scale = x.Length;

            // A turn scales by 1 but for its rounding.
            if (Math.Abs(scale - 1.0) <= 1E-12)
            {
                scale = 1.0;
            }

            double[][] map =
            {
                new[] { x.X, y.X, z.X, shift.X },
                new[] { x.Y, y.Y, z.Y, shift.Y },
                new[] { x.Z, y.Z, z.Z, shift.Z },
            };

            var moved = new List<List<KeyValuePair<int, string>>>();

            foreach (Node node in Records.Skip(2))
            {
                var groups = new List<KeyValuePair<int, string>>(node.Groups);
                bool made = MadeOfCurves.Contains(node.Type);

                if (!made && !Primitives.Contains(node.Type) && !StepsOfOthers.Contains(node.Type))
                {
                    return false;
                }

                // A boolean, a fillet and a chamfer stand where their operands do, and AutoCAD leaves their places as they are,
                // and that of a BREP step, whose body alone it moves.
                if (
                    !StepsOfOthers.Contains(node.Type)
                    && node.Type != "ACSH_BREP_CLASS"
                    && !MovePlace(groups, map, made ? 1.0 : scale)
                )
                {
                    return false;
                }

                if (made)
                {
                    groups = MovedCurves(node.Type, groups, transform);
                }
                else if (!MoveLengths(groups, scale))
                {
                    groups = null;
                }

                if (groups == null)
                {
                    return false;
                }

                moved.Add(groups);
            }

            for (int i = 0; i < moved.Count; i++)
            {
                Records[i + 2].Groups = moved[i];
            }

            return true;
        }

        private static readonly HashSet<string> Primitives = new HashSet<string>(StringComparer.Ordinal)
        {
            "ACSH_BOX_CLASS",
            "ACSH_WEDGE_CLASS",
            "ACSH_CYLINDER_CLASS",
            "ACSH_CONE_CLASS",
            "ACSH_SPHERE_CLASS",
            "ACSH_TORUS_CLASS",
            "ACSH_PYRAMID_CLASS",
        };

        private static readonly HashSet<string> StepsOfOthers = new HashSet<string>(StringComparer.Ordinal)
        {
            "ACSH_BOOLEAN_CLASS",
            "ACSH_FILLET_CLASS",
            "ACSH_CHAMFER_CLASS",
        };

        private static readonly HashSet<string> MadeOfCurves = new HashSet<string>(StringComparer.Ordinal)
        {
            "ACSH_EXTRUSION_CLASS",
            "ACSH_SWEEP_CLASS",
            "ACSH_REVOLVE_CLASS",
            "ACSH_LOFT_CLASS",
            "ACSH_BREP_CLASS",
        };

        // The groups of a step made of curves or a body, moved; null where one of them cannot be. The groups before the
        // second class marker past the node's own are the node's, whose place MovePlace moves.
        private List<KeyValuePair<int, string>> MovedCurves(
            string type,
            List<KeyValuePair<int, string>> groups,
            GeoTransform3 transform
        )
        {
            int start = groups.FindIndex(g => g.Key == 347) + 1;

            if (start == 0)
            {
                return null;
            }

            var by = new DwgEmbeddedCurve.Similarity(transform);
            var made = groups.GetRange(0, start);
            bool sweep = type == "ACSH_SWEEP_CLASS" || type == "ACSH_EXTRUSION_CLASS";
            bool revolve = type == "ACSH_REVOLVE_CLASS";
            bool loft = type == "ACSH_LOFT_CLASS";

            for (int i = start; i < groups.Count; )
            {
                int code = groups[i].Key;

                if (code == 70 && i + 1 < groups.Count && (groups[i + 1].Key == 1 || groups[i + 1].Key == 3))
                {
                    made.Add(groups[i++]);
                    List<string> lines = DxfUnknownEntity.SatLinesAt(groups, ref i);
                    List<string> turned = DwgSat.Moved(lines, transform);

                    if (turned == null)
                    {
                        return null;
                    }

                    made.AddRange(DxfUnknownEntity.SatGroups(turned));
                    continue;
                }

                // The direction of an extrusion and of a sweep, the point and the direction of the axis of a revolution.
                if (i + 2 < groups.Count && ((code == 10 && (sweep || revolve)) || (code == 11 && revolve)))
                {
                    if (!TryRead(groups, i, 3, out double[] v))
                    {
                        return null;
                    }

                    if (code == 10 && revolve)
                    {
                        GeoPoint3 point = by.Point(new GeoPoint3(v[0], v[1], v[2]));
                        v = new[] { point.X, point.Y, point.Z };
                    }
                    else
                    {
                        GeoVector3 vector = by.Vector(new GeoVector3(v[0], v[1], v[2]));
                        v = new[] { vector.X, vector.Y, vector.Z };
                    }

                    for (int k = 0; k < 3; k++)
                    {
                        made.Add(new KeyValuePair<int, string>(groups[i++].Key, Numbers.Exact(v[k] + 0.0)));
                    }

                    continue;
                }

                // The matrices of the profile and of the path of a sweep; an extrusion has no path and keeps its second.
                if (sweep && (code == 46 || (code == 47 && type == "ACSH_SWEEP_CLASS")) && i + 15 < groups.Count)
                {
                    if (!TryRead(groups, i, 16, out double[] matrix) || groups[i + 15].Key != code)
                    {
                        return null;
                    }

                    DxfUnknownEntity.AddMoved(made, code, matrix, transform);
                    i += 16;
                    continue;
                }

                // A curve: its type, the count of its bits and the bits.
                bool typed =
                    (sweep && (code == 92 || code == 93))
                    || (revolve && code == 92)
                    || (loft && (code == 93 || code == 96 || code == 98));

                if (typed && i + 2 < groups.Count && groups[i + 2].Key == 310)
                {
                    int end = i + 2;

                    while (end < groups.Count && groups[end].Key == 310)
                    {
                        end++;
                    }

                    byte[] data = DwgEmbeddedCurve.Bytes(groups, i + 2, end);

                    if (
                        data == null
                        || !int.TryParse(groups[i].Value.Trim(), out int curve)
                        || !int.TryParse(groups[i + 1].Value.Trim(), out int bits)
                    )
                    {
                        return null;
                    }

                    // The arc of a path turns in a mirror as that of a profile does, unlike that of the path of a surface.
                    byte[] turned = DwgEmbeddedCurve.Moved(false, curve, data, bits, After2013, by);

                    if (turned == null)
                    {
                        return null;
                    }

                    made.Add(groups[i]);
                    int count = made.Count;
                    DwgEmbeddedCurve.AddData(made, turned);
                    made[count] = new KeyValuePair<int, string>(groups[i + 1].Key, made[count].Value);
                    i = end;
                    continue;
                }

                made.Add(groups[i++]);
            }

            return made;
        }

        private static bool TryRead(List<KeyValuePair<int, string>> groups, int at, int count, out double[] values)
        {
            values = new double[count];

            for (int i = 0; i < count; i++)
            {
                if (!Numbers.TryRead(groups[at + i].Value.Trim(), out values[i]))
                {
                    return false;
                }
            }

            return true;
        }

        // The 16 numbers (40 to 55) before the material (347), by rows, those from 50 in degrees.
        private static bool MovePlace(List<KeyValuePair<int, string>> groups, double[][] map, double scale)
        {
            int start = groups.FindIndex(g => g.Key == 40);

            if (start < 0 || start + 16 > groups.Count || groups[start + 15].Key != 55)
            {
                return false;
            }

            if (!TryRead(groups, start, 16, out double[] held))
            {
                return false;
            }

            for (int i = 10; i < 16; i++)
            {
                held[i] = held[i] * Math.PI / 180.0;
            }

            for (int row = 0; row < 3; row++)
            {
                for (int column = 0; column < 4; column++)
                {
                    double value = 0.0;

                    for (int k = 0; k < 3; k++)
                    {
                        value += map[row][k] * held[(k * 4) + column];
                    }

                    // The place of a primitive holds no scale: it goes into the lengths.
                    value = column < 3 ? value / scale : value + map[row][3];
                    int at = (row * 4) + column;
                    groups[start + at] = new KeyValuePair<int, string>(
                        40 + at,
                        Numbers.Exact(at < 10 ? value : value * 180.0 / Math.PI)
                    );
                }
            }

            return true;
        }

        private static bool MoveLengths(List<KeyValuePair<int, string>> groups, double scale)
        {
            if (scale == 1.0)
            {
                return true;
            }

            // The lengths of a step stand past its own marker, after the material (347), under 40 to 43.
            int after = groups.FindIndex(g => g.Key == 347);

            for (int i = after + 1; after >= 0 && i < groups.Count; i++)
            {
                KeyValuePair<int, string> group = groups[i];

                if (group.Key >= 40 && group.Key <= 43)
                {
                    if (!Numbers.TryRead(group.Value.Trim(), out double length))
                    {
                        return false;
                    }

                    groups[i] = new KeyValuePair<int, string>(group.Key, Numbers.Exact(length * scale));
                }
            }

            return true;
        }
    }

    internal sealed partial class DxfFile
    {
        /// <summary>
        /// The history named by the handle, with its graph and nodes; null where one of them is missing or is not of its type,
        /// which no copy is made of.
        /// </summary>
        internal DxfSolidHistory HistoryOf(string handle)
        {
            if (handle == null || handle.Trim() == "0" || !Style.Markers || !UsesHandles())
            {
                return null;
            }

            var history = new DxfSolidHistory { Source = this, After2013 = Supports(1027) };

            if (
                !(Read(history, handle, "ACSH_HISTORY_CLASS") is DxfSolidHistory.Node top)
                || !(Read(history, Pointer(top, 360), "ACAD_EVALUATION_GRAPH") is DxfSolidHistory.Node graph)
            )
            {
                return null;
            }

            foreach (KeyValuePair<int, string> group in graph.Groups)
            {
                // A node's type is ACSH_ and the name of its class before _CLASS, as ACSH_BOX_CLASS, which a copy is named by.
                if (
                    group.Key == 360
                    && !(
                        Read(history, group.Value, "ACSH_") is DxfSolidHistory.Node node
                        && node.Type.Length > 11
                        && node.Type.EndsWith("_CLASS", StringComparison.Ordinal)
                    )
                )
                {
                    return null;
                }
            }

            return history;
        }

        private static string Pointer(DxfSolidHistory.Node node, int code) =>
            node.Groups.FirstOrDefault(g => g.Key == code).Value;

        // The record of the handle added to the history, where it is of the type, or of a type that starts with it ("ACSH_").
        private DxfSolidHistory.Node Read(DxfSolidHistory history, string handle, string type)
        {
            DxfItem item = handle == null ? null : ObjectItem(handle.Trim());

            if (item == null || item.IsRemoved || !item.Type.StartsWith(type, StringComparison.Ordinal))
            {
                return null;
            }

            IReadOnlyList<DxfTypedValue> groups = GroupsOf(item);
            var node = new DxfSolidHistory.Node
            {
                Type = item.Type,
                Handle = handle.Trim(),
                Groups = new List<KeyValuePair<int, string>>(groups.Count),
            };

            for (int i = 0; i < groups.Count; i++)
            {
                if (node.Groups.Count > 0 || groups[i].TypeCode == 100)
                {
                    node.Groups.Add(new KeyValuePair<int, string>(groups[i].TypeCode, groups[i].Value));
                }
            }

            history.Records.Add(node);
            return node;
        }

        /// <summary>
        /// Whether this drawing can hold the history: from R2007, with handles and objects, and not across R2013 where it holds a
        /// spline.
        /// </summary>
        internal bool CanHold(DxfSolidHistory history) =>
            history != null
            && Supports(1021)
            && Style.Markers
            && UsesHandles()
            && ObjectsEnd() >= 0
            && (history.After2013 == Supports(1027) || !history.HoldsSpline);

        /// <summary>
        /// Writes a copy of the history into this drawing for the solid of the handle, and gives the handle of the new
        /// ACSH_HISTORY_CLASS: records of their own under new handles, the pointers among them taken to the new ones, the
        /// material (347) of a node to the one of the same name here, or none; the classes listed.
        /// </summary>
        internal string WriteHistory(DxfSolidHistory history, string solid)
        {
            var handles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var items = new List<DxfItem>();

            foreach (DxfSolidHistory.Node node in history.Records)
            {
                AddClass(node.Type, ClassOfHistory(node.Type), 1153, count: 1);
                DxfItem item = AddObject(node.Type, null, b =>
                {
                    b.Group(330, "0");

                    foreach (KeyValuePair<int, string> group in node.Groups)
                    {
                        string value = group.Value;

                        if (group.Key == 347 && history.Source != this)
                        {
                            value = Equivalent(history.Source, value)
                                ?? DefinitionBrought(history.Source, value)
                                ?? "0";
                        }

                        b.Group(group.Key, value);
                    }
                });
                handles[node.Handle] = item.Handle;
                items.Add(item);
            }

            for (int n = 0; n < items.Count; n++)
            {
                IReadOnlyList<DxfTypedValue> groups = GroupsOf(items[n]);
                string owner =
                    n == 0 ? solid
                    : n == 1 ? items[0].Handle
                    : items[1].Handle;

                for (int i = 0; i < groups.Count; i++)
                {
                    int code = groups[i].TypeCode;

                    if (code == 330)
                    {
                        SetValueAt(items[n], i, owner);
                    }
                    else if (code == 360 && handles.TryGetValue(groups[i].Value.Trim(), out string now))
                    {
                        SetValueAt(items[n], i, now);
                    }
                }
            }

            return items[0].Handle;
        }

        // AcDbShBox for ACSH_BOX_CLASS, AcDbShHistory and AcDbEvalGraph for the two that hold the steps.
        private static string ClassOfHistory(string type)
        {
            if (type == "ACAD_EVALUATION_GRAPH")
            {
                return "AcDbEvalGraph";
            }

            string middle = type.Substring(5, type.Length - 11);
            return "AcDbSh" + middle[0] + middle.Substring(1).ToLower(CultureInfo.InvariantCulture);
        }

        /// <summary>Takes the history of a solid out of the drawing, its graph and nodes, which it owns, with it.</summary>
        internal void RemoveHistory(string handle)
        {
            DxfItem item = handle == null ? null : ObjectItem(handle.Trim());

            if (item != null && !item.IsRemoved && item.Type == "ACSH_HISTORY_CLASS")
            {
                RemoveRecord(item);
            }
        }

        /// <summary>
        /// Writes the groups of a history changed (<see cref="DxfSolidHistory.TryMove"/>) back to its nodes, and with
        /// <paramref name="switches"/> to the history itself.
        /// </summary>
        internal void RewriteHistory(DxfSolidHistory history, bool switches = false)
        {
            foreach (DxfSolidHistory.Node node in history.Records.Where((_, i) => i >= 2 || (switches && i == 0)))
            {
                SetClassGroups(ObjectItem(node.Handle), node.Groups);
            }
        }

        // The groups of an object from its first subclass marker on, written anew; the count of the bits of a curve moved,
        // and with it that of its groups, may change.
        private void SetClassGroups(DxfItem item, List<KeyValuePair<int, string>> groups)
        {
            Editable(item);
            List<Rec> records = RecordsOf(item);
            Rec head = records[0];
            var b = new Builder(this);

            foreach (Pair pair in PairsOf(head))
            {
                if (pair.Code == 100)
                {
                    break;
                }

                b.Raw(head, pair);
            }

            foreach (KeyValuePair<int, string> group in groups)
            {
                b.Group(group.Key, group.Value);
            }

            records[0] = b.Done(head.Type);
            SetRecords(item, records);
            item.Changed(head.Type);
            EntityEdited(item);
        }
    }
}
