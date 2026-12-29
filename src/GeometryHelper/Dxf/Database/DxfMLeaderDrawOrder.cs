namespace GeometryHelper.Dxf
{
    /// <summary>Which end of a leader a multileader style draws first, as AutoCAD's <c>DrawLeaderOrderType</c> (group 172).</summary>
    public enum DxfDrawLeaderOrderType
    {
        /// <summary>The head, at the arrow, 0.</summary>
        DrawLeaderHeadFirst = 0,

        /// <summary>The tail, at the landing, 1.</summary>
        DrawLeaderTailFirst = 1,
    }

    /// <summary>Whether a multileader style draws its content or its leaders first, as AutoCAD's <c>DrawMLeaderOrderType</c> (group 171).</summary>
    public enum DxfDrawMLeaderOrderType
    {
        /// <summary>The words or the block, 0.</summary>
        DrawContentFirst = 0,

        /// <summary>The leaders, 1.</summary>
        DrawLeaderFirst = 1,
    }
}
