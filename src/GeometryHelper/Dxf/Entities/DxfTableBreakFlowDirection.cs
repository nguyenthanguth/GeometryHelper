namespace GeometryHelper.Dxf
{
    /// <summary>
    /// Where each piece of a broken table stands from the one before it, as AutoCAD's <c>TableBreakFlowDirection</c>: its
    /// Properties row Direction.
    /// </summary>
    public enum DxfTableBreakFlowDirection
    {
        /// <summary>To the right of the piece before it, the break spacing apart.</summary>
        Right = 1,

        /// <summary>Below the piece before it, the break spacing apart.</summary>
        Down = 2,

        /// <summary>To the left of the piece before it, the break spacing apart.</summary>
        Left = 4,
    }
}
