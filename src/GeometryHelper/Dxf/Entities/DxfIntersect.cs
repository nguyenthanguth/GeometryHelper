namespace GeometryHelper.Dxf
{
    /// <summary>
    /// Which of two entities is taken as running on past its ends when they are intersected, numbered as AutoCAD's
    /// <c>Intersect</c>: a line runs on as its infinite line, a ray too, back past its base point, and an arc as its circle;
    /// an open polyline by its end segments, the first back past its start and the last on past its end, a straight one as
    /// its line and an arc one as its circle. Any other entity, an elliptical arc, a spline and a closed polyline among them,
    /// is taken as it is.
    /// </summary>
    public enum DxfIntersect
    {
        /// <summary>Neither: the points both entities pass through as they are.</summary>
        OnBothOperands = 0,

        /// <summary>The entity whose <c>IntersectWith</c> is called.</summary>
        ExtendThis = 1,

        /// <summary>The entity it is given.</summary>
        ExtendArgument = 2,

        /// <summary>Both.</summary>
        ExtendBoth = 3,
    }
}
