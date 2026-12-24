using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    // The lookup parameters and actions AutoCAD's Block Editor edits after they are made: a parameter without an action, an
    // action added to it, and the action's table read and written anew.
    internal static partial class DxfDynamicBlockWriter
    {
        /// <summary>
        /// Writes a lookup parameter with its grip and the grip's two location components and no action, as BPARAMETER leaves it
        /// before a lookup action is added: its 94, which names the action, is -1.
        /// </summary>
        internal static void AddLookupAlone(
            DxfBlockTableRecord block,
            string name,
            string description,
            GeoPoint3 location
        )
        {
            Graph graph = Graph.Of(block);
            LookupNodes(graph, graph.NextId, graph.FreeName("Lookup"), name, description, location, -1);
            graph.Write();
        }

        /// <summary>The lookup parameter, its grip and the grip's components, four nodes from <paramref name="p"/>, and their edges.</summary>
        private static void LookupNodes(
            Graph graph,
            int p,
            string element,
            string name,
            string description,
            GeoPoint3 location,
            int action
        )
        {
            DxfFile file = graph.File;
            DxfItem parameter = file.AddObject("BLOCKLOOKUPPARAMETER", null, b =>
            {
                Head(b, graph.Handle, p, element);
                b.Group(100, "AcDbBlockParameter");
                b.Group(280, "1");
                b.Group(281, "0");
                b.Group(100, "AcDbBlock1PtParameter");
                Point(b, 1010, location);
                b.Group(93, Int(p + 1));
                b.Group(170, "0");
                b.Group(171, "0");
                b.Group(100, "AcDbBlockLookUpParameter");
                b.Group(303, name);
                b.Group(304, description);
                b.Group(94, Int(action));
            });

            Environ(parameter, location);
            graph.Add(p, parameter.Handle);
            GripOf(graph, "BLOCKLOOKUPGRIP", "AcDbBlockLookUpGrip", p + 1, "Grip", location, "0", null);
            Components(graph, p, p + 1, "0.0", "Updated");
            graph.Link(p + 1, p, 1);
            graph.Link(p, p + 2, 1);
            graph.Link(p, p + 3, 1);
            file.AddClass("BLOCKLOOKUPPARAMETER", "AcDbBlockLookupParameter", 1153);
            file.AddClass("BLOCKLOOKUPGRIP", "AcDbBlockLookupGrip", 1153);
            file.AddClass("BLOCKGRIPLOCATIONCOMPONENT", "AcDbBlockGripExpr", 1153);
        }

        /// <summary>
        /// Adds a lookup action to a lookup parameter that has none, as BACTION Lookup does: its table of one looked-up column,
        /// the parameter's property, and no rows.
        /// </summary>
        /// <param name="parameter">The lookup parameter, as <see cref="DxfBlockAuthoring.Elements"/> gives it.</param>
        /// <param name="location">Where the action is shown, in the block's coordinates.</param>
        /// <exception cref="ArgumentException">Thrown when the element is no lookup parameter, or has a lookup action.</exception>
        internal static void AddLookupAction(DxfBlockElement parameter, GeoPoint3 location)
        {
            if (parameter.Kind != DxfBlockElementKind.Lookup)
            {
                throw new ArgumentException("A lookup action is added to a lookup parameter.", nameof(parameter));
            }

            DxfBlockTableRecord block = parameter.Block;

            if (LookupActionHeld(parameter))
            {
                throw new ArgumentException(
                    "The lookup parameter " + parameter.Name + " has a lookup action already.",
                    nameof(parameter)
                );
            }

            Graph graph = Graph.Of(block);
            int id = graph.NextId;
            string name = graph.FreeName("Lookup");
            DxfItem action = graph.File.AddObject("BLOCKLOOKUPACTION", null, b =>
            {
                ActionHead(b, graph, id, name, new List<DxfEntity>(), location);
                b.Group(100, "AcDbBlockLookupAction");
                b.Group(92, "0");
                b.Group(93, "1");
                b.Group(301, string.Empty);
                Column(b, parameter.Node, "1", "0", "1", "1", "lookupString");
                b.Group(280, "1");
            });

            graph.Add(id, action.Handle);
            graph.LinkPair(id, parameter.Node, 1);
            graph.Write();
            DxfBlockAuthoring.SetLookupAction(parameter, id);
            graph.File.AddClass("BLOCKLOOKUPACTION", "AcDbBlockLookupAction", 1153);
        }

        /// <summary>Whether a lookup parameter has a lookup action, which <see cref="AddLookupAction"/> would refuse.</summary>
        internal static bool LookupActionHeld(DxfBlockElement parameter)
        {
            int action = LookupActionOf(parameter.Item);
            return DxfBlockAuthoring
                .Elements(parameter.Block)
                .Any(e => e.Kind == DxfBlockElementKind.LookupAction && e.Node == action);
        }

        private static int LookupActionOf(DxfItem parameter) =>
            int.TryParse(
                DxfDynamicProperties
                    .Text(DxfDynamicProperties.Section(parameter.Groups, "AcDbBlockLookUpParameter"), 94)
                    ?.Trim(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out int action
            )
                ? action
                : -1;

        /// <summary>
        /// The columns a lookup table of the block may take: each property of each parameter it may read (AutoCAD's Add Parameter
        /// Properties dialog), as inputs, in the order of the parameters.
        /// </summary>
        internal static List<DxfBlockLookupInput> LookupInputs(DxfBlockTableRecord block)
        {
            var inputs = new List<DxfBlockLookupInput>();

            foreach (DxfBlockElement element in DxfBlockAuthoring.Elements(block))
            {
                switch (element.Parameter)
                {
                    case DxfBlockLinearParameter linear:
                        inputs.Add(DxfBlockLookupInput.Distance(linear));
                        break;
                    case DxfBlockPointParameter point:
                        inputs.Add(DxfBlockLookupInput.X(point));
                        inputs.Add(DxfBlockLookupInput.Y(point));
                        break;
                    case DxfBlockXYParameter xy:
                        inputs.Add(DxfBlockLookupInput.X(xy));
                        inputs.Add(DxfBlockLookupInput.Y(xy));
                        break;
                    case DxfBlockPolarParameter polar:
                        inputs.Add(DxfBlockLookupInput.Distance(polar));
                        inputs.Add(DxfBlockLookupInput.Angle(polar));
                        break;
                    case DxfBlockRotationParameter rotation:
                        inputs.Add(DxfBlockLookupInput.Angle(rotation));
                        break;
                }

                if (element.Kind == DxfBlockElementKind.Flip)
                {
                    inputs.Add(DxfBlockLookupInput.Flip(block, element.Node, element.Labels[0]));
                }
                else if (element.Kind == DxfBlockElementKind.Visibility)
                {
                    inputs.Add(DxfBlockLookupInput.Visibility(block, element.Node, element.Labels[0]));
                }
            }

            // The constraint parameters, which are no elements of the block.
            if (Has(block, type => type.EndsWith("CONSTRAINTPARAMETER", StringComparison.Ordinal)))
            {
                inputs.AddRange(ConstraintParameters(block).Select(DxfBlockLookupInput.Distance));
            }

            return inputs;
        }

        /// <summary>The table of a lookup action, to be changed and written back with <see cref="SetLookupGrid"/>.</summary>
        /// <param name="action">The lookup action, as <see cref="DxfBlockAuthoring.Elements"/> gives it.</param>
        /// <exception cref="ArgumentException">Thrown when the element is no lookup action, or its table cannot be read whole.</exception>
        internal static DxfBlockLookupGrid LookupGridOf(DxfBlockElement action)
        {
            if (action.Kind != DxfBlockElementKind.LookupAction)
            {
                throw new ArgumentException("A lookup table is of a lookup action.", nameof(action));
            }

            DxfDynamicProperties.LookupTableRead read = DxfDynamicProperties.LookupTable(
                DxfDynamicProperties.Section(action.Item.Groups, "AcDbBlockLookupAction")
            );

            if (read.Width != read.Columns.Count || read.Cells.Count != read.Rows * read.Width)
            {
                throw new ArgumentException("The lookup table cannot be read whole.", nameof(action));
            }

            var grid = new DxfBlockLookupGrid();
            List<List<KeyValuePair<int, string>>> raw = ColumnGroups(action.Item, out _, out _);
            List<DxfBlockElement> elements = DxfBlockAuthoring.Elements(action.Block);
            List<DxfBlockLookupInput> inputs = LookupInputs(action.Block);

            for (int c = 0; c < read.Width; c++)
            {
                DxfDynamicProperties.LookupColumn column = read.Columns[c];
                int.TryParse(column.Node, NumberStyles.Integer, CultureInfo.InvariantCulture, out int node);
                DxfBlockElement element = elements.Find(e => e.Node == node);
                grid.Columns.Add(
                    new DxfBlockLookupGridColumn
                    {
                        Node = node,
                        Connection = column.Connection,
                        LookedUp = column.LookedUp,
                        ReverseLookup = column.ReverseLookup,
                        Unmatched = column.Unmatched,
                        Name = column.LookedUp
                            ? element?.Labels.FirstOrDefault() ?? string.Empty
                            : inputs.Find(i => i.Node == node && i.Connection == column.Connection)?.Name
                                ?? string.Empty,
                        Groups = raw[c],
                    }
                );
            }

            for (int r = 0; r < read.Rows; r++)
            {
                grid.Rows.Add(read.Cells.GetRange(r * read.Width, read.Width).ToArray());
            }

            return grid;
        }

        /// <summary>
        /// The groups of each column of a lookup action's section, from its 303 up to the next or to the action's closing 280, and
        /// the object's groups before the section's and from the closing one on.
        /// </summary>
        private static List<List<KeyValuePair<int, string>>> ColumnGroups(
            DxfItem action,
            out int start,
            out List<KeyValuePair<int, string>> tail
        )
        {
            List<DxfTypedValue> groups = action.File.TailOf(action, 0);
            start = groups.FindIndex(g => g.TypeCode == 100 && g.Value?.Trim() == "AcDbBlockLookupAction") + 1;
            var columns = new List<List<KeyValuePair<int, string>>>();
            tail = new List<KeyValuePair<int, string>>();
            bool closed = false;

            for (int i = start; i < groups.Count; i++)
            {
                DxfTypedValue group = groups[i];
                closed |=
                    group.TypeCode == 100 || group.TypeCode == 1001 || (group.TypeCode == 280 && columns.Count > 0);

                if (closed)
                {
                    tail.Add(Pair2(group.TypeCode, group.Value));
                }
                else if (group.TypeCode == 303)
                {
                    columns.Add(new List<KeyValuePair<int, string>> { Pair2(group.TypeCode, group.Value) });
                }
                else if (columns.Count > 0)
                {
                    columns[columns.Count - 1].Add(Pair2(group.TypeCode, group.Value));
                }
            }

            return columns;
        }

        private static KeyValuePair<int, string> Pair2(int code, string value) =>
            new KeyValuePair<int, string>(code, value);

        /// <summary>
        /// Writes the table of a lookup action anew: its rows, its columns added, taken out or moved, what each looked-up column
        /// shows where no row holds the inputs (305) and whether it can be chosen from (281). A column read keeps the groups the
        /// library does not know; the edges of the action to its parameters are made anew where its columns changed, and each
        /// lookup parameter of a column names the action.
        /// </summary>
        /// <param name="action">The lookup action.</param>
        /// <param name="grid">The table.</param>
        /// <exception cref="ArgumentException">Thrown when the table has no looked-up column, a column twice or of no parameter it
        /// may read, a row of the wrong number of cells, or a cell its column does not take: a number or a list of numbers parted
        /// by commas, a distance above the point tolerance; a flip's state label; a visibility state's name; a label of one line,
        /// no two alike in a column that looks back. A range such as [600,900] is refused: AutoCAD 2021 broke the properties of
        /// an INSERT of a table holding one, in every form tried. Nothing is written then.</exception>
        internal static void SetLookupGrid(DxfBlockElement action, DxfBlockLookupGrid grid)
        {
            DxfBlockLookupGrid old = LookupGridOf(action);
            DxfBlockTableRecord block = action.Block;
            List<DxfBlockElement> elements = DxfBlockAuthoring.Elements(block);
            Check(action, grid, old, elements);

            Graph graph = Graph.Of(block);
            ColumnGroups(action.Item, out int start, out List<KeyValuePair<int, string>> tail);
            var written = new List<KeyValuePair<int, string>>
            {
                Pair2(92, Int(grid.Rows.Count)),
                Pair2(93, Int(grid.Columns.Count)),
                Pair2(301, string.Empty),
            };

            foreach (string[] row in grid.Rows)
            {
                written.AddRange(row.Select(cell => Pair2(302, cell)));
            }

            foreach (DxfBlockLookupGridColumn column in grid.Columns)
            {
                List<KeyValuePair<int, string>> groups = column.Groups?.ToList() ?? NewColumn(column, column.IsText);
                Put(groups, 305, column.Unmatched);
                Put(groups, 281, column.ReverseLookup ? "1" : "0");
                written.AddRange(groups);
            }

            written.AddRange(tail);
            graph.File.ReplaceTail(action.Item, start, written);

            // The inputs' edges are made in the order of their parameters' first columns, then the lookups', as AddLookup does.
            var inputs = new List<KeyValuePair<int, int>>();

            foreach (DxfBlockLookupGridColumn column in grid.Columns.Where(c => !c.LookedUp))
            {
                int at = inputs.FindIndex(i => i.Key == column.Node);

                if (at < 0)
                {
                    inputs.Add(new KeyValuePair<int, int>(column.Node, 1));
                }
                else
                {
                    inputs[at] = new KeyValuePair<int, int>(column.Node, inputs[at].Value + 1);
                }
            }

            List<int> outputs = grid.Columns.Where(c => c.LookedUp).Select(c => c.Node).ToList();
            graph.Relink(action.Node, inputs, outputs);
            graph.Write();

            foreach (DxfBlockElement parameter in elements.Where(e => e.Kind == DxfBlockElementKind.Lookup))
            {
                if (outputs.Contains(parameter.Node))
                {
                    DxfBlockAuthoring.SetLookupAction(parameter, action.Node);
                }
                else if (LookupActionOf(parameter.Item) == action.Node)
                {
                    DxfBlockAuthoring.SetLookupAction(parameter, -1);
                }
            }
        }

        private static void Check(
            DxfBlockElement action,
            DxfBlockLookupGrid grid,
            DxfBlockLookupGrid old,
            List<DxfBlockElement> elements
        )
        {
            Guard.Argument(grid.Columns.Exists(c => c.LookedUp), nameof(grid), "A lookup table has a lookup column.");
            List<DxfBlockLookupInput> inputs = LookupInputs(action.Block);
            var seen = new HashSet<string>(StringComparer.Ordinal);

            foreach (DxfBlockLookupGridColumn column in grid.Columns)
            {
                bool kept = old.Columns.Exists(c => c.Node == column.Node && c.Connection == column.Connection);
                Guard.Argument(
                    seen.Add(Int(column.Node) + " " + column.Connection),
                    nameof(grid),
                    "A property is of one column of a lookup table."
                );
                Guard.Argument(
                    kept
                        || (
                            column.LookedUp
                                ? elements.Exists(e => e.Node == column.Node && e.Kind == DxfBlockElementKind.Lookup)
                                : inputs.Exists(i => i.Node == column.Node && i.Connection == column.Connection)
                        ),
                    nameof(grid),
                    "A column of a lookup table is of a property of a parameter of its block."
                );

                if (column.LookedUp && !kept)
                {
                    DxfBlockElement parameter = elements.Find(e => e.Node == column.Node);
                    int held = LookupActionOf(parameter.Item);
                    Guard.Argument(
                        held == action.Node || !elements.Exists(e => e.Node == held),
                        nameof(grid),
                        "The lookup parameter " + parameter.Name + " is of another lookup action."
                    );
                }
            }

            foreach (string[] row in grid.Rows)
            {
                Guard.Argument(
                    row != null && row.Length == grid.Columns.Count && row.All(c => c != null),
                    nameof(grid),
                    "A row of a lookup table has a cell for each column."
                );
            }

            for (int c = 0; c < grid.Columns.Count; c++)
            {
                DxfBlockLookupGridColumn column = grid.Columns[c];
                int was = old.Columns.FindIndex(o => o.Node == column.Node && o.Connection == column.Connection);

                // A cell the table had is kept as it is, whatever it holds.
                var had = new HashSet<string>(
                    was < 0 ? Enumerable.Empty<string>() : old.Rows.Select(r => r[was]),
                    StringComparer.Ordinal
                );
                var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                bool unique =
                    column.ReverseLookup
                    && (
                        was < 0
                        || !old.Columns[was].ReverseLookup
                        || !old.Rows.Select(r => r[was]).SequenceEqual(grid.Rows.Select(r => r[c]))
                    );

                foreach (string[] row in grid.Rows)
                {
                    string cell = row[c];

                    if (column.LookedUp)
                    {
                        Guard.Argument(
                            !unique || labels.Add(cell.Trim()),
                            nameof(grid),
                            "No two rows of a column that looks back have the label " + cell + "."
                        );
                    }

                    if (!had.Contains(cell))
                    {
                        Guard.Argument(
                            Takes(action.Block, column, cell, inputs),
                            nameof(grid),
                            "The column " + column.Name + " does not take the value " + cell + "."
                        );
                    }
                }
            }
        }

        private static bool Takes(
            DxfBlockTableRecord block,
            DxfBlockLookupGridColumn column,
            string cell,
            List<DxfBlockLookupInput> inputs
        )
        {
            if (column.LookedUp)
            {
                return cell.Trim().Length > 0 && cell.IndexOf('\n') < 0 && cell.IndexOf('\r') < 0;
            }

            if (column.IsText)
            {
                return block.GetVisibilityStates().Any(s => string.Equals(s.Name, cell, StringComparison.Ordinal));
            }

            if (!DxfBlockLookupGridColumn.Numbers(cell, out List<double> numbers))
            {
                return false;
            }

            DxfBlockLookupInput input = inputs.Find(i => i.Node == column.Node && i.Connection == column.Connection);
            bool distance = column.Connection.StartsWith("UpdatedDistance", StringComparison.Ordinal);
            if (column.Connection == "UpdatedFlip")
            {
                return numbers.TrueForAll(n => n == 0.0 || n == 1.0);
            }

            return numbers.TrueForAll(n =>
                !distance || (n > Tolerance.Default.EqualPoint && (input?.ValueSet == null || input.ValueSet.Holds(n)))
            );
        }

        /// <summary>The groups of a new column, as <see cref="Column"/> writes them.</summary>
        private static List<KeyValuePair<int, string>> NewColumn(DxfBlockLookupGridColumn column, bool text) =>
            new List<KeyValuePair<int, string>>
            {
                Pair2(303, string.Empty),
                Pair2(94, Int(column.Node)),
                Pair2(
                    95,
                    text ? "1"
                        : column.Connection == "UpdatedFlip" ? "70"
                        : "40"
                ),
                Pair2(
                    96,
                    text || column.Connection == "UpdatedFlip" ? "0"
                        : column.Connection == "UpdatedAngle" ? "1"
                        : "2"
                ),
                Pair2(282, column.LookedUp ? "1" : "0"),
                Pair2(305, column.Unmatched),
                Pair2(281, column.ReverseLookup ? "1" : "0"),
                Pair2(304, column.Connection),
            };

        private static void Put(List<KeyValuePair<int, string>> groups, int code, string value)
        {
            int at = groups.FindIndex(g => g.Key == code);

            if (at < 0)
            {
                groups.Add(Pair2(code, value));
            }
            else
            {
                groups[at] = Pair2(code, value);
            }
        }
    }
}
