using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// One piece of a broken table, as <see cref="DxfTable.GetBreakPieces"/> gives it: where it stands and which rows of the
    /// table it holds. The title and header rows a later piece repeats (<see cref="DxfTable.RepeatTopLabels"/>) are the rows
    /// before the first piece's <see cref="FirstRow"/>, and stand above the rows of each piece. A table in one piece holds
    /// every row in it, from nought.
    /// </summary>
    public sealed class DxfTableBreakPiece
    {
        internal DxfTableBreakPiece(GeoVector3 offset, int firstRow, int lastRow)
        {
            Offset = offset;
            FirstRow = firstRow;
            LastRow = lastRow;
        }

        /// <summary>Where the piece stands from the table's point, in world coordinates; nought for the first.</summary>
        public GeoVector3 Offset { get; }

        /// <summary>The first row of the table in the piece, from nought.</summary>
        public int FirstRow { get; }

        /// <summary>The last row of the table in the piece.</summary>
        public int LastRow { get; }
    }
}
