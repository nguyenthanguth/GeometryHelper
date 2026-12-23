namespace GeometryHelper.Dxf
{
    /// <summary>The kinds of fault the Audit button of AutoCAD's Block Properties Table names.</summary>
    public enum DxfBlockPropertiesTableFaultKind
    {
        /// <summary>A row with every cell empty.</summary>
        EmptyRow,

        /// <summary>An empty cell of a parameter's or of the visibility state's column.</summary>
        EmptyCell,

        /// <summary>
        /// A cell its column does not take: a text for a number or a number for a text, a distance not above the point
        /// tolerance, a text naming no visibility state, or a row of more or fewer cells than there are columns.
        /// </summary>
        InvalidCell,

        /// <summary>A number the value set of the column's parameter does not hold.</summary>
        NotInValueSet,

        /// <summary>A row the same as a row before it.</summary>
        DuplicateRow,

        /// <summary>A value where no row matches that is not of its column's kind.</summary>
        InvalidUnmatchedValue,

        /// <summary>A table the block's properties must match, of no row that holds the block's own values.</summary>
        NoMatchingRow,
    }

    /// <summary>
    /// A fault of a block properties table, as <see cref="DxfBlockTableRecord.AuditBlockPropertiesTable"/> finds it: its
    /// kind, the row and the column it stands in, and a sentence that says so.
    /// </summary>
    /// <remarks>Of the rows 100 x 50 and 100 x 50, the second is a <see cref="DxfBlockPropertiesTableFaultKind.DuplicateRow"/>
    /// of row 1, column -1.</remarks>
    public sealed class DxfBlockPropertiesTableFault
    {
        internal DxfBlockPropertiesTableFault(
            DxfBlockPropertiesTableFaultKind kind,
            int row,
            int column,
            string message
        )
        {
            Kind = kind;
            Row = row;
            Column = column;
            Message = message;
        }

        /// <summary>Gets the kind of the fault.</summary>
        public DxfBlockPropertiesTableFaultKind Kind { get; }

        /// <summary>Gets the index of the row, from nought; -1 for a fault of a column or of the whole table.</summary>
        public int Row { get; }

        /// <summary>Gets the index of the column, from nought; -1 for a fault of a whole row or of the whole table.</summary>
        public int Column { get; }

        /// <summary>Gets a sentence that names the row and the column.</summary>
        public string Message { get; }

        /// <summary>Returns the message.</summary>
        /// <returns>The message.</returns>
        public override string ToString() => Message;
    }
}
