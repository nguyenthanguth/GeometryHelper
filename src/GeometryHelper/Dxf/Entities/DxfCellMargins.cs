using System;

namespace GeometryHelper.Dxf
{
    /// <summary>The sides of a table cell's margins, as AutoCAD's <c>CellMargins</c>.</summary>
    [Flags]
    public enum DxfCellMargins
    {
        /// <summary>Above the content, 1.</summary>
        Top = 1,

        /// <summary>Left of the content, 2.</summary>
        Left = 2,

        /// <summary>Below the content, 4.</summary>
        Bottom = 4,

        /// <summary>Right of the content, 8.</summary>
        Right = 8,
    }
}
