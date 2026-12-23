namespace GeometryHelper.Dxf
{
    /// <summary>The kinds of fault the Audit button of AutoCAD's Block Properties Table names.</summary>
    public enum DxfBlockPropertiesTableFaultKind
    {
        /// <summary>
        /// A cell that is empty, of a parameter's or the visibility state's column, or not of its column's kind: a text for a
        /// number or a number for a text; a polar or a constraint parameter's distance within the point tolerance of nought;
        /// or a row of another number of values than there are columns. AutoCAD's <c>InvalidCell</c>.
        /// </summary>
        InvalidCell,

        /// <summary>
        /// A number the column's parameter cannot take: not of its value set, a distance below nought, an angle below 0 or
        /// above a full turn; or the name of no state of the visibility parameter. AutoCAD's <c>NotInValueSet</c>.
        /// </summary>
        NotInValueSet,

        /// <summary>A row the same as a row before it. AutoCAD's <c>DuplicateRows</c>.</summary>
        DuplicateRow,

        /// <summary>
        /// A value where no row matches that is not of its column's kind, or that the column's parameter cannot take, as a
        /// cell cannot be. AutoCAD's <c>InvalidUnmatchedValue</c>.
        /// </summary>
        InvalidUnmatchedValue,

        /// <summary>
        /// A table the block's properties must match, of no row that holds the block's own values. AutoCAD's
        /// <c>NoMatchingRow</c>.
        /// </summary>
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
