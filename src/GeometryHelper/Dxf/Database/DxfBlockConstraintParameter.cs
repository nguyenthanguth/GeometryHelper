using System.Collections.Generic;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>What a constraint parameter of a dynamic block measures between its two points.</summary>
    public enum DxfConstraintParameterType
    {
        /// <summary>The distance along x, AutoCAD's Horizontal (BLOCKHORIZONTALCONSTRAINTPARAMETER).</summary>
        Horizontal,

        /// <summary>The distance along y, AutoCAD's Vertical (BLOCKVERTICALCONSTRAINTPARAMETER).</summary>
        Vertical,

        /// <summary>The straight distance, AutoCAD's Aligned (BLOCKALIGNEDCONSTRAINTPARAMETER).</summary>
        Aligned,

        /// <summary>The radius of an arc or a circle, AutoCAD's Radius (BLOCKRADIALCONSTRAINTPARAMETER).</summary>
        Radial,

        /// <summary>An angle at a vertex, from a first point anticlockwise to a second, AutoCAD's Angular (BLOCKANGULARCONSTRAINTPARAMETER).</summary>
        Angular,

        /// <summary>The diameter of an arc or a circle, AutoCAD's Diameter (BLOCKDIAMETRICCONSTRAINTPARAMETER).</summary>
        Diametric,
    }

    /// <summary>A geometric constraint of a dynamic block, as AutoCAD's GEOMCONSTRAINT names them.</summary>
    public enum DxfGeometricConstraintType
    {
        /// <summary>Two points, or a point and a line, arc or circle it lies on.</summary>
        Coincident,

        /// <summary>A line or a polyline segment along x.</summary>
        Horizontal,

        /// <summary>A line or a polyline segment along y.</summary>
        Vertical,

        /// <summary>Two lines of one direction.</summary>
        Parallel,

        /// <summary>Two lines at a right angle.</summary>
        Perpendicular,

        /// <summary>Two lines on one straight line.</summary>
        Collinear,

        /// <summary>Two lines of one length, or two arcs or circles of one radius.</summary>
        Equal,

        /// <summary>A line and an arc or circle that touch, or two arcs or circles that touch.</summary>
        Tangent,

        /// <summary>Two arcs or circles of one centre.</summary>
        Concentric,

        /// <summary>A point that stays where it is.</summary>
        Fix,

        /// <summary>Two objects mirrored across a line; the library does not work it out, and writes none.</summary>
        Symmetric,
    }

    /// <summary>
    /// A constraint parameter of a dynamic block, as <see cref="DxfBlockTableRecord.AddHorizontalConstraintParameter"/> and its
    /// like wrote it: a distance between two points of the block's geometry, shown on every INSERT of the block as the dynamic
    /// property of its name, which the block's constraints hold the geometry to.
    /// </summary>
    /// <remarks>
    /// The parameter Width between the lower corners of a rectangle 100 by 50 gives each INSERT the property Width of 100; set
    /// to 150, by AutoCAD or by <see cref="DxfDynamicBlockReferenceProperty.Value"/>, the right side moves to x = 150 where the
    /// rectangle's constraints keep it a rectangle. What it holds is read once it is written: changing the block afterwards
    /// does not change it.
    /// </remarks>
    public sealed class DxfBlockConstraintParameter
    {
        // Whether an angle runs clockwise from its first point to its second, as AutoCAD makes one whose arc stands so.
        private readonly bool _clockwise;

        internal DxfBlockConstraintParameter(
            DxfBlockTableRecord block,
            DxfConstraintParameterType type,
            int node,
            string handle,
            string name,
            string description,
            GeoPoint3 basePoint,
            GeoPoint3 endPoint,
            double labelOffset,
            DxfBlockParameterValueSet valueSet,
            int grips,
            string expression,
            IReadOnlyList<DxfConstraintReference> references,
            GeoPoint3? vertex = null,
            bool clockwise = false
        )
        {
            Vertex = vertex;
            _clockwise = clockwise;
            Block = block;
            Type = type;
            Node = node;
            Handle = handle;
            Name = name;
            Description = description;
            BasePoint = basePoint;
            EndPoint = endPoint;
            LabelOffset = labelOffset;
            ValueSet = valueSet;
            Grips = grips;
            Expression = expression;
            References = references;
        }

        /// <summary>
        /// Gets what the parameter is on, as its dimensional constraint holds it, so that an application can list it and
        /// highlight its entities: two points; the arc or circle of a radius or a diameter; the vertex and the two points of an
        /// angle. Empty where it drives no constraint, its geometry erased.
        /// </summary>
        public IReadOnlyList<DxfConstraintReference> References { get; }

        /// <summary>Gets the vertex an angle is measured at; null of another parameter.</summary>
        public GeoPoint3? Vertex { get; }

        /// <summary>The block the parameter is of.</summary>
        internal DxfBlockTableRecord Block { get; }

        /// <summary>The id of the parameter's node in the block's evaluation graph (90).</summary>
        internal int Node { get; }

        /// <summary>Gets what the parameter measures: along x, along y, straight or a radius.</summary>
        public DxfConstraintParameterType Type { get; }

        /// <summary>Gets the handle of the parameter's object, such as the BLOCKHORIZONTALCONSTRAINTPARAMETER of the OBJECTS section.</summary>
        public string Handle { get; }

        /// <summary>Gets the name of the parameter, of its variable and of the property it gives each INSERT, as Width.</summary>
        public string Name { get; }

        /// <summary>Gets the description of the property; empty where none was given.</summary>
        public string Description { get; }

        /// <summary>Gets the first point, which stays where it is when the value is set and nothing else holds it.</summary>
        public GeoPoint3 BasePoint { get; }

        /// <summary>Gets the second point.</summary>
        public GeoPoint3 EndPoint { get; }

        /// <summary>
        /// Gets how far the dimension line stands off the base point, to the left of the way from the base to the end: -20 puts
        /// that of a horizontal Width from left to right 20 below its base point.
        /// </summary>
        public double LabelOffset { get; }

        /// <summary>Gets the values the distance may take; null where it may take any.</summary>
        public DxfBlockParameterValueSet ValueSet { get; }

        /// <summary>Gets the number of grips the parameter is shown with.</summary>
        public int Grips { get; }

        /// <summary>Gets the expression of the parameter's variable as the parameters manager shows it, as <c>100</c> or <c>Width*0.5</c>.</summary>
        public string Expression { get; }

        /// <summary>
        /// Gets what the parameter measures, the value every INSERT of the block shows until its property is set: a length, or of
        /// an angle parameter the angle in radians, from the base point the way its arc goes.
        /// </summary>
        public double Distance =>
            Vertex is GeoPoint3 vertex
                ? DxfDynamicProperties.Sweep(
                    new[] { vertex.X, vertex.Y },
                    _clockwise ? new[] { EndPoint.X, EndPoint.Y } : new[] { BasePoint.X, BasePoint.Y },
                    _clockwise ? new[] { BasePoint.X, BasePoint.Y } : new[] { EndPoint.X, EndPoint.Y }
                )
            : Type == DxfConstraintParameterType.Horizontal ? System.Math.Abs(EndPoint.X - BasePoint.X)
            : Type == DxfConstraintParameterType.Vertical ? System.Math.Abs(EndPoint.Y - BasePoint.Y)
            : BasePoint.GetVectorTo(EndPoint).Length;
    }
}
