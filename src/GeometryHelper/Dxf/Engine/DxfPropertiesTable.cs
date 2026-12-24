using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// A block properties table as AutoCAD 2021 keeps it (BLOCKPROPERTIESTABLE, plugin D26), read from its node's groups: its
    /// property's name (300) and description (301) of AcDbBlockPropertiesTable, its columns (91), each the handle of its
    /// parameter or attribute definition (340), its connection (301), its parameter's node (90), its default and its unmatched
    /// value and its flags (290 constant, 291 editable, 292 removable, 294 an attribute definition's); its rows (92), each
    /// its index (90) and a value for each column; and the table's flags (290 must match).
    /// </summary>
    internal sealed class DxfPropertiesTable
    {
        private const double Turn = 2.0 * Math.PI;

        /// <summary>
        /// The tolerance a cell holds a value within, 1E-7, distances and angles alike: AutoCAD 2021 read the row of 200 at
        /// Width 200.00000001 and 199.9999999 and of 20 000 at 20 000.00000001, and no row at 200.0000002, 200.000001, 199.9999
        /// and 20 000.0000001 (plugin D26b).
        /// </summary>
        internal static readonly Tolerance Held = new Tolerance(1E-7, 1E-7);

        internal string Name { get; private set; }

        internal string Description { get; private set; }

        internal List<Column> Columns { get; } = new List<Column>();

        /// <summary>The rows, each a value for each column: a <see cref="double"/>, a <see cref="string"/>, or null where the cell is empty.</summary>
        internal List<object[]> Rows { get; } = new List<object[]>();

        /// <summary>The number each row is kept by (its 90), as AutoCAD numbers them: not their places once rows are taken out.</summary>
        internal List<int> RowIds { get; } = new List<int>();

        /// <summary>Whether the block's properties must match a row (the table's 290), as AutoCAD's <c>MustMatch</c>.</summary>
        internal bool MustMatch { get; private set; }

        /// <summary>The table of a node's groups; null where AcDbBlockPropertiesTable cannot be read whole.</summary>
        internal static DxfPropertiesTable Of(IReadOnlyList<DxfTypedValue> groups)
        {
            List<DxfTypedValue> own = DxfDynamicProperties.Section(groups, "AcDbBlockPropertiesTable");
            var table = new DxfPropertiesTable();
            int at = 0;

            if (
                !Next(own, ref at, 90, out _)
                || !Next(own, ref at, 300, out string name)
                || !Next(own, ref at, 301, out string description)
                || !Count(own, ref at, 91, out int columns)
            )
            {
                return null;
            }

            table.Name = DxfReader.NameOf(name);
            table.Description = DxfReader.Decode(description);

            for (int c = 0; c < columns; c++)
            {
                var column = new Column();

                if (
                    !Next(own, ref at, 340, out string handle)
                    || !Next(own, ref at, 170, out _)
                    || !Next(own, ref at, 171, out _)
                    || !Next(own, ref at, 300, out _)
                    || !Next(own, ref at, 301, out string connection)
                    || !Next(own, ref at, 90, out string node)
                    || !Variant(own, ref at, out _)
                    || !Variant(own, ref at, out object unmatched)
                    || !Flag(own, ref at, 290, out bool constant)
                    || !Next(own, ref at, 291, out _)
                    || !Next(own, ref at, 292, out _)
                    || !Next(own, ref at, 293, out _)
                    || !Flag(own, ref at, 294, out bool attribute)
                    || !Next(own, ref at, 302, out _)
                    || !Next(own, ref at, 340, out _)
                )
                {
                    return null;
                }

                column.Handle = handle.Trim();
                column.Connection = connection.Trim();
                column.Node = node.Trim();
                column.Unmatched = unmatched;
                column.IsConstant = constant;
                column.IsAttribute = attribute;
                table.Columns.Add(column);
            }

            if (!Count(own, ref at, 92, out int rows))
            {
                return null;
            }

            for (int r = 0; r < rows; r++)
            {
                var row = new object[columns];

                if (!Count(own, ref at, 90, out int id))
                {
                    return null;
                }

                table.RowIds.Add(id);

                for (int c = 0; c < columns; c++)
                {
                    if (!Variant(own, ref at, out row[c]))
                    {
                        return null;
                    }
                }

                table.Rows.Add(row);
            }

            if (!Next(own, ref at, 93, out _) || !Flag(own, ref at, 290, out bool must))
            {
                return null;
            }

            table.MustMatch = must;
            return table;
        }

        /// <summary>
        /// The index of the first row whose every cell of a parameter's column holds the value the column reads now, as AutoCAD
        /// 2021 read the row of an INSERT (plugin D26): a number, an angle taken into a turn, within <see cref="Held"/>; a text
        /// alike, letters of either case apart. A column of an
        /// attribute definition is not matched: AutoCAD read the row 1 of an INSERT whose attribute was another row's text. -1
        /// where no row holds them, or a value now cannot be read (<paramref name="now"/> gives null).
        /// </summary>
        internal int Row(Func<Column, object> now)
        {
            var values = new object[Columns.Count];

            for (int c = 0; c < Columns.Count; c++)
            {
                if (!Columns[c].IsAttribute && (values[c] = now(Columns[c])) == null)
                {
                    return -1;
                }
            }

            for (int r = 0; r < Rows.Count; r++)
            {
                bool all = true;

                for (int c = 0; c < Columns.Count && all; c++)
                {
                    if (!Columns[c].IsAttribute)
                    {
                        all = Same(Rows[r][c], values[c], Columns[c].Connection == "UpdatedAngle");
                    }
                }

                if (all)
                {
                    return r;
                }
            }

            return -1;
        }

        /// <summary>
        /// The faults of columns and rows, as <see cref="DxfBlockTableRecord.AuditBlockPropertiesTable"/> lists them: the
        /// columns' values of no match, then each row's cells and whether it is a row before it again. AutoCAD 2021's
        /// <c>Audit</c> faulted its Parking sample's table with an empty distance (an empty row is its empty cells), a text for a distance, a real
        /// for a text, a negative distance, two rows the same and a real as the value of no match of a user parameter of text,
        /// and passed an empty cell of that user parameter.
        /// </summary>
        internal static List<DxfBlockPropertiesTableFault> Audit(
            List<DxfBlockPropertiesTableColumn> columns,
            List<DxfBlockPropertiesTableRow> rows
        )
        {
            var faults = new List<DxfBlockPropertiesTableFault>();

            for (int c = 0; c < columns.Count; c++)
            {
                DxfBlockPropertiesTableColumn column = columns[c];
                object value = column.UnmatchedValue;

                if (value != null && value is string != IsText(column))
                {
                    faults.Add(
                        new DxfBlockPropertiesTableFault(
                            DxfBlockPropertiesTableFaultKind.InvalidUnmatchedValue,
                            -1,
                            c,
                            "The column "
                                + column.Name
                                + " has a value of no match that is not "
                                + (IsText(column) ? "a text." : "a number.")
                        )
                    );
                }
                else if (value != null)
                {
                    // AutoCAD 2021 took the property of the table off every INSERT where it was a state the block has not, a
                    // distance below nought, an angle of 7 or a number not of the value set.
                    int at = c;
                    Cell(column, value, (_, what) =>
                        faults.Add(
                            new DxfBlockPropertiesTableFault(
                                DxfBlockPropertiesTableFaultKind.InvalidUnmatchedValue,
                                -1,
                                at,
                                "The value of no match" + what
                            )
                        )
                    );
                }
            }

            for (int r = 0; r < rows.Count; r++)
            {
                IReadOnlyList<object> cells = rows[r].Values;
                string at = "The row " + r.ToString(CultureInfo.InvariantCulture);

                void Fault(DxfBlockPropertiesTableFaultKind kind, int column, string what) =>
                    faults.Add(new DxfBlockPropertiesTableFault(kind, r, column, at + what));

                if (cells.Count != columns.Count)
                {
                    Fault(
                        DxfBlockPropertiesTableFaultKind.InvalidCell,
                        -1,
                        " has "
                            + cells.Count.ToString(CultureInfo.InvariantCulture)
                            + " values for "
                            + columns.Count.ToString(CultureInfo.InvariantCulture)
                            + " columns."
                    );
                    continue;
                }

                for (int c = 0; c < columns.Count; c++)
                {
                    Cell(columns[c], cells[c], (kind, what) => Fault(kind, c, what));
                }

                for (int before = 0; before < r; before++)
                {
                    if (rows[before].Values.Count == columns.Count && Alike(rows[before], rows[r], columns))
                    {
                        Fault(DxfBlockPropertiesTableFaultKind.DuplicateRow, -1, " is the same as a row before it.");
                        break;
                    }
                }
            }

            return faults;
        }

        private static bool IsText(DxfBlockPropertiesTableColumn column)
        {
            switch (column.Kind)
            {
                case DxfBlockPropertiesTableColumnKind.Attribute:
                case DxfBlockPropertiesTableColumnKind.Visibility:
                    return true;
                case DxfBlockPropertiesTableColumnKind.UserParameter:
                    return column.IsText;
                default:
                    return false;
            }
        }

        private static void Cell(
            DxfBlockPropertiesTableColumn column,
            object value,
            Action<DxfBlockPropertiesTableFaultKind, string> fault
        )
        {
            const DxfBlockPropertiesTableFaultKind invalid = DxfBlockPropertiesTableFaultKind.InvalidCell;

            if (column.Kind == DxfBlockPropertiesTableColumnKind.Attribute)
            {
                if (value is double)
                {
                    fault(invalid, " gives the attribute " + column.Name + " a number, not a text.");
                }
            }
            else if (column.Kind == DxfBlockPropertiesTableColumnKind.Visibility)
            {
                if (!(value is string state) || column.States == null || !column.States.Contains(state))
                {
                    fault(
                        value is string ? DxfBlockPropertiesTableFaultKind.NotInValueSet : invalid,
                        " gives the visibility parameter " + column.Name + " no name of one of its states."
                    );
                }
            }
            else if (column.Kind == DxfBlockPropertiesTableColumnKind.UserParameter)
            {
                if (value != null && value is string != column.IsText)
                {
                    fault(
                        invalid,
                        " gives " + column.Name + (column.IsText ? " a number, not a text." : " a text, not a number.")
                    );
                }
            }
            else if (value == null)
            {
                fault(invalid, " leaves " + column.Name + " empty, which AutoCAD's audit of a table refuses.");
            }
            else if (!(value is double number))
            {
                fault(invalid, " gives " + column.Name + " a text, not a number.");
            }
            else if (column.IsAngle)
            {
                // With no tolerance, as AutoCAD 2021's Audit: it faulted -1E-15 and a full turn and 4E-15, passed a full turn,
                // and took the property of a table with such an angle off an INSERT once a row was set.
                if (number < 0.0 || number > 2.0 * Math.PI)
                {
                    fault(
                        DxfBlockPropertiesTableFaultKind.NotInValueSet,
                        " gives "
                            + column.Name
                            + " an angle not from 0 to a full turn, which AutoCAD's audit of a table refuses."
                    );
                }
                else if (column.ValueSet != null && !DxfBlockTableRecord.HoldsAngle(column.ValueSet, number))
                {
                    fault(
                        DxfBlockPropertiesTableFaultKind.NotInValueSet,
                        " gives " + column.Name + " an angle not of its value set."
                    );
                }
            }
            else if (column.Connection.StartsWith("UpdatedDistance", StringComparison.Ordinal))
            {
                // AutoCAD 2021 took a linear and an XY parameter's distance of nought, and refused -1E-12; a polar
                // parameter's nought it passed and did not apply.
                bool nought = column.Connection != "UpdatedDistance" || (!column.IsPolar && !column.IsConstraint);

                if (number < 0.0 || (column.ValueSet != null && !column.ValueSet.Holds(number)))
                {
                    fault(
                        DxfBlockPropertiesTableFaultKind.NotInValueSet,
                        " gives " + column.Name + " a distance below nought, or not of its value set."
                    );
                }
                else if (!nought && !(number > Tolerance.Default.EqualPoint))
                {
                    fault(invalid, " gives " + column.Name + " a distance not above the point tolerance.");
                }
            }
        }

        /// <summary>
        /// Whether two rows of a block properties table give each column the same: numbers within <see cref="Held"/>, as
        /// AutoCAD 2021's <c>Audit</c>, which took rows 9.9E-8 apart for one and rows 1E-7 apart for two, an angle of nought
        /// and one of a full turn for two; texts and empty cells alike.
        /// </summary>
        private static bool Alike(
            DxfBlockPropertiesTableRow a,
            DxfBlockPropertiesTableRow b,
            List<DxfBlockPropertiesTableColumn> columns
        )
        {
            for (int i = 0; i < columns.Count; i++)
            {
                if (!(a.Values[i] is double x) || !(b.Values[i] is double y))
                {
                    if (!Equals(a.Values[i], b.Values[i]))
                    {
                        return false;
                    }
                }
                else if (Math.Abs(x - y) > (columns[i].IsAngle ? Held.EqualVector : Held.EqualPoint))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Whether two rows hold the same value in a column.</summary>
        internal bool Twice(int column)
        {
            bool angle = Columns[column].Connection == "UpdatedAngle";

            for (int a = 0; a < Rows.Count; a++)
            {
                for (int b = a + 1; b < Rows.Count; b++)
                {
                    if (Rows[a][column] != null && Same(Rows[a][column], Rows[b][column], angle))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>Whether a cell holds a value: numbers within <see cref="Held"/>, texts alike; an empty cell holds nothing.</summary>
        internal static bool Same(object cell, object value, bool angle)
        {
            if (cell is string text)
            {
                return value is string other && string.Equals(text, other, StringComparison.Ordinal);
            }

            if (!(cell is double number) || !(value is double now))
            {
                return false;
            }

            return angle
                ? DxfDynamicProperties.Round(number, now) <= Held.EqualVector
                : Math.Abs(number - now) <= Held.EqualPoint;
        }

        /// <summary>The value of the group at a place, where it is of the code given; the place moved past it.</summary>
        private static bool Next(List<DxfTypedValue> own, ref int at, int code, out string value)
        {
            value = at < own.Count && own[at].TypeCode == code ? own[at].Value ?? string.Empty : null;

            if (value == null)
            {
                return false;
            }

            at++;
            return true;
        }

        private static bool Count(List<DxfTypedValue> own, ref int at, int code, out int count)
        {
            count = 0;
            return Next(own, ref at, code, out string text)
                && int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out count)
                && count >= 0;
        }

        private static bool Flag(List<DxfTypedValue> own, ref int at, int code, out bool flag)
        {
            flag = Next(own, ref at, code, out string text) && text.Trim() == "1";
            return text != null;
        }

        /// <summary>
        /// A value as AutoCAD writes one (an AcDbEvalVariant): its type (170), then a real (140) of the type 40, a text (300) of
        /// the type 1; nothing for an empty one (-9999). False for a type of no value the library reads.
        /// </summary>
        private static bool Variant(List<DxfTypedValue> own, ref int at, out object value)
        {
            value = null;

            if (!Next(own, ref at, 170, out string type))
            {
                return false;
            }

            switch (type.Trim())
            {
                case "-9999":
                    return true;
                case "40":
                    if (Next(own, ref at, 140, out string real) && DxfDynamicProperties.Number(real, out double number))
                    {
                        value = number;
                        return true;
                    }

                    return false;
                case "1":
                    if (Next(own, ref at, 300, out string text))
                    {
                        value = DxfReader.Decode(text);
                        return true;
                    }

                    return false;
                default:
                    return false;
            }
        }

        /// <summary>A column of the table.</summary>
        internal sealed class Column
        {
            /// <summary>The handle of the column's parameter or attribute definition.</summary>
            internal string Handle { get; set; }

            /// <summary>What the column reads of its parameter: UpdatedDistance, UpdatedDistanceX, UpdatedDistanceY, UpdatedAngle, UserVariable; empty for an attribute definition.</summary>
            internal string Connection { get; set; }

            /// <summary>The id of the node of the column's parameter; 0 for an attribute definition.</summary>
            internal string Node { get; set; }

            /// <summary>The value of the column where no row matches, as a user parameter's Custom; null for none.</summary>
            internal object Unmatched { get; set; }

            internal bool IsConstant { get; set; }

            /// <summary>Whether the column is of an attribute definition (294).</summary>
            internal bool IsAttribute { get; set; }
        }
    }
}
