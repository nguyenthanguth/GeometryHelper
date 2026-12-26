using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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
        /// it (measured by MOVE, ROTATE3D, SCALE and MIRROR3D): the matrix of each primitive is composed with the
        /// transformation, without its scale, and the lengths of the primitives, the radii of fillets and the distances of
        /// chamfers are scaled. A box 10 by 20 by 30 scaled by 2 is a box 20 by 40 by 60 in its history. False, with nothing
        /// changed, for a history with a step whose curves or body would have to move (an extrusion, a revolution, a sweep, a
        /// loft or a BREP), which the library does not do.
        /// </summary>
        public bool TryMove(GeoTransform3 transform)
        {
            if (Records.Skip(2).Any(n => !Movable.Contains(n.Type)) || !DxfOcsTransform.IsUniform3D(transform))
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

            foreach (Node node in Records.Skip(2))
            {
                // A boolean, a fillet and a chamfer stand where their operands do, and AutoCAD leaves their places as they are.
                if (!StepsOfOthers.Contains(node.Type))
                {
                    MovePlace(node, map, scale);
                }

                MoveLengths(node, scale);
            }

            return true;
        }

        private static readonly HashSet<string> Movable = new HashSet<string>(StringComparer.Ordinal)
        {
            "ACSH_BOX_CLASS",
            "ACSH_WEDGE_CLASS",
            "ACSH_CYLINDER_CLASS",
            "ACSH_CONE_CLASS",
            "ACSH_SPHERE_CLASS",
            "ACSH_TORUS_CLASS",
            "ACSH_PYRAMID_CLASS",
            "ACSH_BOOLEAN_CLASS",
            "ACSH_FILLET_CLASS",
            "ACSH_CHAMFER_CLASS",
        };

        private static readonly HashSet<string> StepsOfOthers = new HashSet<string>(StringComparer.Ordinal)
        {
            "ACSH_BOOLEAN_CLASS",
            "ACSH_FILLET_CLASS",
            "ACSH_CHAMFER_CLASS",
        };

        // The 16 numbers (40 to 55) before the material (347), by rows, those from 50 in degrees.
        private static void MovePlace(Node node, double[][] map, double scale)
        {
            int start = node.Groups.FindIndex(g => g.Key == 40);

            if (start < 0 || start + 16 > node.Groups.Count || node.Groups[start + 15].Key != 55)
            {
                return;
            }

            var held = new double[16];

            for (int i = 0; i < 16; i++)
            {
                double value = Numbers.Parse(node.Groups[start + i].Value);
                held[i] = i < 10 ? value : value * Math.PI / 180.0;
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

                    // The place holds no scale: it goes into the lengths.
                    value = column < 3 ? value / scale : value + map[row][3];
                    int at = (row * 4) + column;
                    node.Groups[start + at] = new KeyValuePair<int, string>(
                        40 + at,
                        Numbers.Exact(at < 10 ? value : value * 180.0 / Math.PI)
                    );
                }
            }
        }

        private static void MoveLengths(Node node, double scale)
        {
            if (scale == 1.0)
            {
                return;
            }

            // The lengths of a step stand past its own marker, after the material (347), under 40 to 43.
            int after = node.Groups.FindIndex(g => g.Key == 347);

            for (int i = after + 1; after >= 0 && i < node.Groups.Count; i++)
            {
                KeyValuePair<int, string> group = node.Groups[i];

                if (group.Key >= 40 && group.Key <= 43)
                {
                    node.Groups[i] = new KeyValuePair<int, string>(
                        group.Key,
                        Numbers.Exact(Numbers.Parse(group.Value) * scale)
                    );
                }
            }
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
                if (group.Key == 360 && Read(history, group.Value, "ACSH_") == null)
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

        /// <summary>Writes the groups of a history moved (<see cref="DxfSolidHistory.TryMove"/>) back to its records.</summary>
        internal void RewriteHistory(DxfSolidHistory history)
        {
            foreach (DxfSolidHistory.Node node in history.Records.Skip(2))
            {
                DxfItem item = ObjectItem(node.Handle);
                IReadOnlyList<DxfTypedValue> groups = GroupsOf(item);
                int start = 0;

                while (start < groups.Count && groups[start].TypeCode != 100)
                {
                    start++;
                }

                for (int i = 0; i < node.Groups.Count && start + i < groups.Count; i++)
                {
                    SetValueAt(item, start + i, node.Groups[i].Value);
                }
            }
        }
    }
}
