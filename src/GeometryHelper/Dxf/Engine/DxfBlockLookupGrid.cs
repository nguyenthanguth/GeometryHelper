using System;
using System.Collections.Generic;
using System.Globalization;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// The table of a lookup action as AutoCAD's Lookup Table dialog shows it, to be changed and written back: its columns,
    /// inputs and looked-up ones, and its rows, each a cell of text for each column. Read by
    /// <see cref="DxfDynamicBlockWriter.LookupGridOf"/>, written by <see cref="DxfDynamicBlockWriter.SetLookupGrid"/>.
    /// </summary>
    /// <remarks>
    /// A cell of a distance, an angle (in radians) or a position is a number, or a list of numbers parted by commas, each of
    /// which the row holds for: a row of "150,200" is shown at Width 150 and at 200, and choosing it sets 150, as AutoCAD 2021
    /// did. A cell of a flip is 0 (not flipped) or 1, one of a visibility state the state's name, one of a lookup column the
    /// label the property shows.
    /// </remarks>
    internal sealed class DxfBlockLookupGrid
    {
        /// <summary>The columns, in the order of the table.</summary>
        internal List<DxfBlockLookupGridColumn> Columns { get; } = new List<DxfBlockLookupGridColumn>();

        /// <summary>The rows, each a cell for each column.</summary>
        internal List<string[]> Rows { get; } = new List<string[]>();
    }

    /// <summary>A column of a <see cref="DxfBlockLookupGrid"/>.</summary>
    internal sealed class DxfBlockLookupGridColumn
    {
        /// <summary>The id of the node of the parameter the column is of.</summary>
        internal int Node { get; set; }

        /// <summary>What the column reads or sets on its parameter (304): UpdatedDistance, VisibilityState, lookupString and on.</summary>
        internal string Connection { get; set; }

        /// <summary>Whether the column is looked up (a lookup parameter's property), else an input.</summary>
        internal bool LookedUp { get; set; }

        /// <summary>Whether a looked-up column can be chosen from, AutoCAD's Allow reverse lookup (281); else its property is read only.</summary>
        internal bool ReverseLookup { get; set; }

        /// <summary>What a looked-up column shows where no row holds the inputs' values (305).</summary>
        internal string Unmatched { get; set; } = DxfDynamicBlockWriter.Unmatched;

        /// <summary>The name of the property the column is of, as the dialog heads it; empty where it is not known.</summary>
        internal string Name { get; set; } = string.Empty;

        /// <summary>The groups the column was read with, so that what the library does not know is written back; null for a new column.</summary>
        internal List<KeyValuePair<int, string>> Groups { get; set; }

        /// <summary>The column of an input, a property of a parameter of the block.</summary>
        internal static DxfBlockLookupGridColumn Of(DxfBlockLookupInput input) =>
            new DxfBlockLookupGridColumn
            {
                Node = input.Node,
                Connection = input.Connection,
                Name = input.Name,
            };

        /// <summary>The looked-up column of a lookup parameter of the block, allowing a reverse lookup.</summary>
        internal static DxfBlockLookupGridColumn Lookup(DxfBlockElement parameter) =>
            new DxfBlockLookupGridColumn
            {
                Node = parameter.Node,
                Connection = "lookupString",
                LookedUp = true,
                ReverseLookup = true,
                Name = parameter.Labels.Count > 0 ? parameter.Labels[0] : parameter.Name,
            };

        /// <summary>Whether the cells of the column are text (a visibility state's name, a label), else numbers.</summary>
        internal bool IsText => LookedUp || Connection == "VisibilityState";

        /// <summary>Reads a cell of numbers, one or a list parted by commas; false where a part of it is no finite number.</summary>
        internal static bool Numbers(string cell, out List<double> values)
        {
            values = new List<double>();

            foreach (string part in (cell ?? string.Empty).Split(','))
            {
                if (
                    !double.TryParse(part.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                    || double.IsNaN(value)
                    || double.IsInfinity(value)
                )
                {
                    return false;
                }

                values.Add(value);
            }

            return true;
        }

        /// <summary>Whether a cell of numbers holds a value: one of its numbers within the tolerance of it.</summary>
        internal static bool Holds(string cell, double value, double tolerance) =>
            Numbers(cell, out List<double> numbers) && numbers.Exists(n => Math.Abs(n - value) <= tolerance);
    }
}
