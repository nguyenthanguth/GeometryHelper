namespace GeometryHelper.Dxf
{
    /// <summary>
    /// What a column of the block properties table of a dynamic block sets (<see cref="DxfBlockPropertiesTableColumn.Kind"/>).
    /// </summary>
    public enum DxfBlockPropertiesTableColumnKind
    {
        /// <summary>The distance of a linear or a polar parameter.</summary>
        Distance,

        /// <summary>The distance along x of an XY parameter, or the x of a point parameter.</summary>
        X,

        /// <summary>The distance along y of an XY parameter, or the y of a point parameter.</summary>
        Y,

        /// <summary>The angle of a rotation or a polar parameter, in radians.</summary>
        Angle,

        /// <summary>The state of the visibility parameter.</summary>
        Visibility,

        /// <summary>A user parameter, a text or a real.</summary>
        UserParameter,

        /// <summary>An attribute definition.</summary>
        Attribute,

        /// <summary>Another property, as the distance of a constraint parameter: the column is kept as the drawing holds it.</summary>
        Other,
    }
}
