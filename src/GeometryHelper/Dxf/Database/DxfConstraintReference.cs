using System;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// What a constraint of a dynamic block is put on: a point of a line, an arc, a circle or a polyline of the block, or the
    /// line, arc, circle or polyline segment itself, as AutoCAD's Block Editor picks them for BCPARAMETER and the geometric
    /// constraints.
    /// </summary>
    /// <remarks>
    /// The lower side of a rectangle drawn as a closed polyline from (0, 0) by (100, 0) and (100, 50) is
    /// <c>Segment(rectangle, 0)</c>, its corner (100, 50) is <c>Vertex(rectangle, 2)</c>.
    /// </remarks>
    public sealed class DxfConstraintReference
    {
        // The kinds of point as AutoCAD numbers them in a constraint group (280), and the object itself.
        internal const int Whole = -1;
        internal const int Start = 0;
        internal const int End = 1;
        internal const int Middle = 2;
        internal const int Centre = 3;

        private DxfConstraintReference(DxfEntity entity, int segment, int point)
        {
            Entity = entity ?? throw new ArgumentNullException(nameof(entity));
            SegmentIndex = segment;
            Point = point;
        }

        /// <summary>Gets the entity of the block the constraint is put on.</summary>
        public DxfEntity Entity { get; }

        /// <summary>The segment of a polyline, from the vertex of this index to the next, or the index of a vertex of one; -1 for another entity.</summary>
        internal int SegmentIndex { get; }

        /// <summary>The point of the entity, or <see cref="Whole"/>; of a vertex of a polyline, <see cref="Start"/> with its index as the segment.</summary>
        internal int Point { get; }

        /// <summary>Whether the reference is a vertex of a polyline, whose index <see cref="SegmentIndex"/> gives.</summary>
        internal bool IsVertex => Entity is DxfPolyline && (Point == Start || Point == End);

        /// <summary>The line, arc or circle itself, as AutoCAD's Object option picks it.</summary>
        /// <param name="entity">A line, an arc or a circle of the block.</param>
        /// <returns>The reference.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the entity is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the entity is no line, arc or circle; a polyline is referred to by <see cref="Segment"/>.</exception>
        public static DxfConstraintReference Object(DxfEntity entity)
        {
            Kind(entity, entity is DxfLine || entity is DxfArc || entity is DxfCircle, "A line, an arc or a circle");
            return new DxfConstraintReference(entity, -1, Whole);
        }

        /// <summary>A segment of a polyline, straight or an arc, from the vertex of an index to the next, the last of a closed one back to the first.</summary>
        /// <param name="polyline">A polyline of the block.</param>
        /// <param name="index">The vertex the segment starts at, from 0.</param>
        /// <returns>The reference.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the polyline is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the polyline has no segment of the index.</exception>
        public static DxfConstraintReference Segment(DxfPolyline polyline, int index)
        {
            if (polyline == null)
            {
                throw new ArgumentNullException(nameof(polyline));
            }

            int count = polyline.Closed ? polyline.NumberOfVertices : polyline.NumberOfVertices - 1;
            if (index < 0 || index >= count)
            {
                throw new ArgumentOutOfRangeException(nameof(index), "The polyline has no segment of this index.");
            }

            return new DxfConstraintReference(polyline, index, Whole);
        }

        /// <summary>A vertex of a polyline.</summary>
        /// <param name="polyline">A polyline of the block.</param>
        /// <param name="index">The index of the vertex, from 0.</param>
        /// <returns>The reference.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the polyline is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the polyline has no vertex of the index.</exception>
        public static DxfConstraintReference Vertex(DxfPolyline polyline, int index)
        {
            if (polyline == null)
            {
                throw new ArgumentNullException(nameof(polyline));
            }

            if (index < 0 || index >= polyline.NumberOfVertices)
            {
                throw new ArgumentOutOfRangeException(nameof(index), "The polyline has no vertex of this index.");
            }

            return new DxfConstraintReference(polyline, index, Start);
        }

        /// <summary>The start point of a line or an arc.</summary>
        /// <param name="entity">A line or an arc of the block.</param>
        /// <returns>The reference.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the entity is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the entity is no line or arc.</exception>
        public static DxfConstraintReference StartOf(DxfEntity entity)
        {
            Kind(entity, entity is DxfLine || entity is DxfArc, "A line or an arc");
            return new DxfConstraintReference(entity, -1, Start);
        }

        /// <summary>The end point of a line or an arc.</summary>
        /// <param name="entity">A line or an arc of the block.</param>
        /// <returns>The reference.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the entity is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the entity is no line or arc.</exception>
        public static DxfConstraintReference EndOf(DxfEntity entity)
        {
            Kind(entity, entity is DxfLine || entity is DxfArc, "A line or an arc");
            return new DxfConstraintReference(entity, -1, End);
        }

        /// <summary>The middle of a line.</summary>
        /// <param name="line">A line of the block.</param>
        /// <returns>The reference.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the line is null.</exception>
        public static DxfConstraintReference MiddleOf(DxfLine line) => new DxfConstraintReference(line, -1, Middle);

        /// <summary>The middle of the curve of an arc, as AutoCAD's Midpoint snap picks it.</summary>
        /// <param name="arc">An arc of the block.</param>
        /// <returns>The reference.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the arc is null.</exception>
        public static DxfConstraintReference MiddleOf(DxfArc arc) => new DxfConstraintReference(arc, -1, Middle);

        /// <summary>
        /// The middle of a segment of a polyline, as AutoCAD's Midpoint snap picks it: of an arc segment the middle of its curve.
        /// </summary>
        /// <param name="polyline">A polyline of the block.</param>
        /// <param name="index">The segment, from the vertex of this index to the next, 0 for the first.</param>
        /// <returns>The reference.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the polyline is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the polyline has no segment of this index.</exception>
        public static DxfConstraintReference MiddleOf(DxfPolyline polyline, int index) =>
            new DxfConstraintReference(Segment(polyline, index).Entity, index, Middle);

        /// <summary>The centre of an arc segment of a polyline.</summary>
        /// <param name="polyline">A polyline of the block.</param>
        /// <param name="index">The segment, from the vertex of this index to the next, 0 for the first.</param>
        /// <returns>The reference.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the polyline is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the polyline has no segment of this index.</exception>
        /// <exception cref="ArgumentException">Thrown when the segment is straight.</exception>
        public static DxfConstraintReference CentreOf(DxfPolyline polyline, int index)
        {
            var found = new DxfConstraintReference(Segment(polyline, index).Entity, index, Centre);
            Guard.Argument(
                Math.Abs(polyline.GetBulgeAt(index)) > Tolerance.Default.EqualVector,
                nameof(index),
                "A straight segment of a polyline has no centre."
            );
            return found;
        }

        /// <summary>The centre of an arc or a circle.</summary>
        /// <param name="entity">An arc or a circle of the block.</param>
        /// <returns>The reference.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the entity is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the entity is no arc or circle.</exception>
        public static DxfConstraintReference CentreOf(DxfEntity entity)
        {
            Kind(entity, entity is DxfArc || entity is DxfCircle, "An arc or a circle");
            return new DxfConstraintReference(entity, -1, Centre);
        }

        /// <summary>A reference as a constraint group holds it, of a polyline its segment.</summary>
        internal static DxfConstraintReference Held(DxfEntity entity, int segment, int point) =>
            new DxfConstraintReference(entity, segment, point);

        private static void Kind(DxfEntity entity, bool fits, string wanted)
        {
            if (entity == null)
            {
                throw new ArgumentNullException(nameof(entity));
            }

            Guard.Argument(fits, nameof(entity), wanted + " is wanted here, not a " + entity.DxfName + ".");
        }
    }
}
