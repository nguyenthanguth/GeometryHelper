using System;
using System.Collections.Generic;
using GeometryHelper;
using GeometryHelper.Core;
using GeometryHelper.Enums;

namespace GeometryHelper.Geometry
{
    /// <summary>
    /// Where a face crosses another shape.
    /// </summary>
    public sealed partial class GeoFace2
    {
        /// <summary>
        /// Gets every point where a segment crosses the boundary of this face.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoLine2 line) => GetIntersections(line, Tolerance.Global);

        /// <summary>
        /// Gets every point where a segment crosses the boundary of this face, within a tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoLine2 line, Tolerance tolerance) =>
            line.IsValid && IsFinite() ? Face2.GetIntersections(this, line, tolerance) : Array.Empty<GeoPoint2>();

        /// <summary>
        /// Gets every point where a arc crosses the boundary of this face.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoArc2 arc) => GetIntersections(arc, Tolerance.Global);

        /// <summary>
        /// Gets every point where a arc crosses the boundary of this face, within a tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoArc2 arc, Tolerance tolerance) =>
            IsFinite() ? Face2.GetIntersections(this, arc, tolerance) : Array.Empty<GeoPoint2>();

        /// <summary>
        /// Gets every point where a circle crosses the boundary of this face.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoCircle2 circle) => GetIntersections(circle, Tolerance.Global);

        /// <summary>
        /// Gets every point where a circle crosses the boundary of this face, within a tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoCircle2 circle, Tolerance tolerance) =>
            IsFinite() ? Face2.GetIntersections(this, circle, tolerance) : Array.Empty<GeoPoint2>();

        /// <summary>
        /// Gets every point where a rectangle crosses the boundary of this face.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoRectangle2 rect) => GetIntersections(rect, Tolerance.Global);

        /// <summary>
        /// Gets every point where a rectangle crosses the boundary of this face, within a tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoRectangle2 rect, Tolerance tolerance) =>
            IsFinite() ? Face2.GetIntersections(this, rect, tolerance) : Array.Empty<GeoPoint2>();

        /// <summary>
        /// Gets every point where a polyline crosses the boundary of this face.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoPolyline2 polyline) => GetIntersections(polyline, Tolerance.Global);

        /// <summary>
        /// Gets every point where a polyline crosses the boundary of this face, within a tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoPolyline2 polyline, Tolerance tolerance)
        {
            if (polyline == null)
            {
                throw new ArgumentNullException(nameof(polyline));
            }

            return IsFinite() ? Face2.GetIntersections(this, polyline, tolerance) : Array.Empty<GeoPoint2>();
        }

        /// <summary>
        /// Gets every point where a polygon crosses the boundary of this face.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoPolygon2 polygon) => GetIntersections(polygon, Tolerance.Global);

        /// <summary>
        /// Gets every point where a polygon crosses the boundary of this face, within a tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoPolygon2 polygon, Tolerance tolerance)
        {
            if (polygon == null)
            {
                throw new ArgumentNullException(nameof(polygon));
            }

            return IsFinite() ? Face2.GetIntersections(this, polygon, tolerance) : Array.Empty<GeoPoint2>();
        }

        /// <summary>
        /// Gets every point where a curved loop crosses the boundary of this face.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoPolygonArc2 loop) => GetIntersections(loop, Tolerance.Global);

        /// <summary>
        /// Gets every point where a curved loop crosses the boundary of this face, within a tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoPolygonArc2 loop, Tolerance tolerance)
        {
            if (loop == null)
            {
                throw new ArgumentNullException(nameof(loop));
            }

            return IsFinite() ? Face2.GetIntersections(this, loop, tolerance) : Array.Empty<GeoPoint2>();
        }

        /// <summary>
        /// Gets every point where a curved chain crosses the boundary of this face.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoPolylineArc2 chain) => GetIntersections(chain, Tolerance.Global);

        /// <summary>
        /// Gets every point where a curved chain crosses the boundary of this face, within a tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoPolylineArc2 chain, Tolerance tolerance)
        {
            if (chain == null)
            {
                throw new ArgumentNullException(nameof(chain));
            }

            return IsFinite() ? Face2.GetIntersections(this, chain, tolerance) : Array.Empty<GeoPoint2>();
        }

        /// <summary>
        /// Gets every point where this face crosses an edge.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoEdge2 edge) => GetIntersections(edge, Tolerance.Global);

        /// <summary>
        /// Gets every point where this face crosses an edge, within a tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoEdge2 edge, Tolerance tolerance)
        {
            if (!edge.StartPoint.IsValid || !edge.EndPoint.IsValid || !IsFinite())
            {
                return Array.Empty<GeoPoint2>();
            }

            return edge.IsArc ? GetIntersections(edge.ToArc(), tolerance) : GetIntersections(edge.ToLine(), tolerance);
        }

        /// <summary>
        /// Tries to find where this face meets an arc.
        /// </summary>
        /// <remarks>
        /// This is <see cref="GetIntersections(GeoArc2, Tolerance)"/> read a second way -- the list, plus
        /// whether it is empty -- so a caller who only wants to know <i>whether</i> need not measure the array.
        /// It is built here rather than forwarded to <c>Core</c> because there is no arithmetic in it: the
        /// crossing itself is worked out in one place and this only reports on it.
        /// </remarks>
        public bool TryIntersectWith(GeoArc2 arc, out GeoPoint2[] intersections) =>
            TryIntersectWith(arc, out intersections, Tolerance.Global);

        /// <summary>
        /// Tries to find where this face meets an arc, within a tolerance.
        /// </summary>
        /// <param name="arc">The shape to test against.</param>
        /// <param name="intersections">The places they meet when the method returns true; empty otherwise.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true when they meet anywhere; otherwise, false.</returns>
        public bool TryIntersectWith(GeoArc2 arc, out GeoPoint2[] intersections, Tolerance tolerance)
        {
            intersections = GetIntersections(arc, tolerance);

            return intersections.Length > 0;
        }

        /// <summary>
        /// Tries to find where this face meets a circle.
        /// </summary>
        public bool TryIntersectWith(GeoCircle2 circle, out GeoPoint2[] intersections) =>
            TryIntersectWith(circle, out intersections, Tolerance.Global);

        /// <summary>
        /// Tries to find where this face meets a circle, within a tolerance.
        /// </summary>
        /// <param name="circle">The shape to test against.</param>
        /// <param name="intersections">The places they meet when the method returns true; empty otherwise.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true when they meet anywhere; otherwise, false.</returns>
        public bool TryIntersectWith(GeoCircle2 circle, out GeoPoint2[] intersections, Tolerance tolerance)
        {
            intersections = GetIntersections(circle, tolerance);

            return intersections.Length > 0;
        }

        /// <summary>
        /// Tries to find where this face meets an edge.
        /// </summary>
        public bool TryIntersectWith(GeoEdge2 edge, out GeoPoint2[] intersections) =>
            TryIntersectWith(edge, out intersections, Tolerance.Global);

        /// <summary>
        /// Tries to find where this face meets an edge, within a tolerance.
        /// </summary>
        /// <param name="edge">The shape to test against.</param>
        /// <param name="intersections">The places they meet when the method returns true; empty otherwise.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true when they meet anywhere; otherwise, false.</returns>
        public bool TryIntersectWith(GeoEdge2 edge, out GeoPoint2[] intersections, Tolerance tolerance)
        {
            intersections = GetIntersections(edge, tolerance);

            return intersections.Length > 0;
        }

        /// <summary>
        /// Tries to find where this face meets a segment.
        /// </summary>
        public bool TryIntersectWith(GeoLine2 line, out GeoPoint2[] intersections) =>
            TryIntersectWith(line, out intersections, Tolerance.Global);

        /// <summary>
        /// Tries to find where this face meets a segment, within a tolerance.
        /// </summary>
        /// <param name="line">The shape to test against.</param>
        /// <param name="intersections">The places they meet when the method returns true; empty otherwise.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true when they meet anywhere; otherwise, false.</returns>
        /// <remarks>
        /// A segment or a face with a coordinate that is not a finite number meets nothing, and the answer is false.
        /// </remarks>
        public bool TryIntersectWith(GeoLine2 line, out GeoPoint2[] intersections, Tolerance tolerance)
        {
            intersections = GetIntersections(line, tolerance);

            return intersections.Length > 0;
        }

        /// <summary>
        /// Determines whether every vertex of the boundary and of the holes is a valid point.
        /// </summary>
        internal bool IsFinite()
        {
            if (!Guard.AreValid(Boundary.Vertices))
            {
                return false;
            }

            foreach (GeoPolygon2 hole in _holes)
            {
                if (!Guard.AreValid(hole.Vertices))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Tries to find where this face meets a polygon.
        /// </summary>
        public bool TryIntersectWith(GeoPolygon2 polygon, out GeoPoint2[] intersections) =>
            TryIntersectWith(polygon, out intersections, Tolerance.Global);

        /// <summary>
        /// Tries to find where this face meets a polygon, within a tolerance.
        /// </summary>
        /// <param name="polygon">The shape to test against.</param>
        /// <param name="intersections">The places they meet when the method returns true; empty otherwise.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true when they meet anywhere; otherwise, false.</returns>
        public bool TryIntersectWith(GeoPolygon2 polygon, out GeoPoint2[] intersections, Tolerance tolerance)
        {
            intersections = GetIntersections(polygon, tolerance);

            return intersections.Length > 0;
        }

        /// <summary>
        /// Tries to find where this face meets a loop that may curve.
        /// </summary>
        public bool TryIntersectWith(GeoPolygonArc2 loop, out GeoPoint2[] intersections) =>
            TryIntersectWith(loop, out intersections, Tolerance.Global);

        /// <summary>
        /// Tries to find where this face meets a loop that may curve, within a tolerance.
        /// </summary>
        /// <param name="loop">The shape to test against.</param>
        /// <param name="intersections">The places they meet when the method returns true; empty otherwise.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true when they meet anywhere; otherwise, false.</returns>
        public bool TryIntersectWith(GeoPolygonArc2 loop, out GeoPoint2[] intersections, Tolerance tolerance)
        {
            intersections = GetIntersections(loop, tolerance);

            return intersections.Length > 0;
        }

        /// <summary>
        /// Tries to find where this face meets a chain.
        /// </summary>
        public bool TryIntersectWith(GeoPolyline2 polyline, out GeoPoint2[] intersections) =>
            TryIntersectWith(polyline, out intersections, Tolerance.Global);

        /// <summary>
        /// Tries to find where this face meets a chain, within a tolerance.
        /// </summary>
        /// <param name="polyline">The shape to test against.</param>
        /// <param name="intersections">The places they meet when the method returns true; empty otherwise.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true when they meet anywhere; otherwise, false.</returns>
        public bool TryIntersectWith(GeoPolyline2 polyline, out GeoPoint2[] intersections, Tolerance tolerance)
        {
            intersections = GetIntersections(polyline, tolerance);

            return intersections.Length > 0;
        }

        /// <summary>
        /// Tries to find where this face meets a chain that may curve.
        /// </summary>
        public bool TryIntersectWith(GeoPolylineArc2 chain, out GeoPoint2[] intersections) =>
            TryIntersectWith(chain, out intersections, Tolerance.Global);

        /// <summary>
        /// Tries to find where this face meets a chain that may curve, within a tolerance.
        /// </summary>
        /// <param name="chain">The shape to test against.</param>
        /// <param name="intersections">The places they meet when the method returns true; empty otherwise.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true when they meet anywhere; otherwise, false.</returns>
        public bool TryIntersectWith(GeoPolylineArc2 chain, out GeoPoint2[] intersections, Tolerance tolerance)
        {
            intersections = GetIntersections(chain, tolerance);

            return intersections.Length > 0;
        }

        /// <summary>
        /// Tries to find where this face meets a rectangle.
        /// </summary>
        public bool TryIntersectWith(GeoRectangle2 rect, out GeoPoint2[] intersections) =>
            TryIntersectWith(rect, out intersections, Tolerance.Global);

        /// <summary>
        /// Tries to find where this face meets a rectangle, within a tolerance.
        /// </summary>
        /// <param name="rect">The shape to test against.</param>
        /// <param name="intersections">The places they meet when the method returns true; empty otherwise.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true when they meet anywhere; otherwise, false.</returns>
        public bool TryIntersectWith(GeoRectangle2 rect, out GeoPoint2[] intersections, Tolerance tolerance)
        {
            intersections = GetIntersections(rect, tolerance);

            return intersections.Length > 0;
        }

        #region Triangles

        /// <summary>
        /// Gets every point where this face meets the edges of a triangle, using the default tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoTriangle2 triangle) => triangle.GetIntersections(this);

        /// <summary>
        /// Gets every point where this face meets the edges of a triangle, within a tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoTriangle2 triangle, Tolerance tolerance) =>
            triangle.GetIntersections(this, tolerance);

        /// <summary>
        /// Tries to find where this face meets the edges of a triangle, using the default tolerance.
        /// </summary>
        /// <param name="triangle">The triangle to test against.</param>
        /// <param name="intersections">The places they meet when the method returns true; empty otherwise.</param>
        /// <returns>true when they meet anywhere; otherwise, false.</returns>
        public bool TryIntersectWith(GeoTriangle2 triangle, out GeoPoint2[] intersections)
        {
            intersections = GetIntersections(triangle, Tolerance.Global);

            return intersections.Length > 0;
        }

        /// <summary>
        /// Tries to find where this face meets the edges of a triangle, within a tolerance.
        /// </summary>
        /// <param name="triangle">The triangle to test against.</param>
        /// <param name="intersections">The places they meet when the method returns true; empty otherwise.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true when they meet anywhere; otherwise, false.</returns>
        public bool TryIntersectWith(GeoTriangle2 triangle, out GeoPoint2[] intersections, Tolerance tolerance)
        {
            intersections = GetIntersections(triangle, tolerance);

            return intersections.Length > 0;
        }

        #endregion

        /// <summary>
        /// Gets every point where the boundary of this face crosses the boundary of another.
        /// </summary>
        /// <remarks>
        /// The crossings of the outline and then each hole of this face, each against the outline and then each hole of
        /// the other. The square 100 by 100 with a corner at the origin and a hole 40 by 40 in its middle crosses the
        /// square 20 by 20 about (30, 50) twice, at (30, 40) and (30, 60), on the rim of the hole.
        /// </remarks>
        /// <exception cref="ArgumentNullException">Thrown when the other face is null.</exception>
        public GeoPoint2[] GetIntersections(GeoFace2 other) => GetIntersections(other, Tolerance.Global);

        /// <summary>
        /// Gets every point where the boundary of this face crosses the boundary of another, within a tolerance.
        /// </summary>
        /// <remarks>
        /// The crossings of the outline and then each hole of this face, each against the outline and then each hole of
        /// the other. The square 100 by 100 with a corner at the origin and a hole 40 by 40 in its middle crosses the
        /// square 20 by 20 about (30, 50) twice, at (30, 40) and (30, 60), on the rim of the hole.
        /// </remarks>
        /// <exception cref="ArgumentNullException">Thrown when the other face is null.</exception>
        public GeoPoint2[] GetIntersections(GeoFace2 other, Tolerance tolerance)
        {
            if (other == null)
            {
                throw new ArgumentNullException(nameof(other));
            }

            return IsFinite() && other.IsFinite()
                ? Face2.GetIntersections(this, other, tolerance)
                : Array.Empty<GeoPoint2>();
        }

        /// <summary>
        /// Tries to find where the boundary of this face crosses the boundary of another.
        /// </summary>
        /// <remarks>
        /// This is <see cref="GetIntersections(GeoFace2, Tolerance)"/> read a second way, the list and whether it is
        /// empty, as for every other shape. The square 100 by 100 with a corner at the origin and a hole 40 by 40 in its
        /// middle meets the square 20 by 20 about (30, 50) at two points; a face lying in its hole without touching the
        /// rim meets it nowhere, and the answer is false.
        /// </remarks>
        /// <exception cref="ArgumentNullException">Thrown when the other face is null.</exception>
        public bool TryIntersectWith(GeoFace2 other, out GeoPoint2[] intersections) =>
            TryIntersectWith(other, out intersections, Tolerance.Global);

        /// <summary>
        /// Tries to find where the boundary of this face crosses the boundary of another, within a tolerance.
        /// </summary>
        /// <param name="other">The other face.</param>
        /// <param name="intersections">The places they meet when the method returns true; empty otherwise.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true when the boundaries meet anywhere; otherwise, false.</returns>
        /// <remarks>
        /// The points are those of <see cref="GetIntersections(GeoFace2, Tolerance)"/>, in the same order. The square 100
        /// by 100 with a corner at the origin and a hole 40 by 40 in its middle meets the square 20 by 20 about (30, 50)
        /// at two points.
        /// </remarks>
        /// <exception cref="ArgumentNullException">Thrown when the other face is null.</exception>
        public bool TryIntersectWith(GeoFace2 other, out GeoPoint2[] intersections, Tolerance tolerance)
        {
            intersections = GetIntersections(other, tolerance);

            return intersections.Length > 0;
        }

        #region Rays

        /// <summary>
        /// Gets every point where a ray crosses the boundary of this face, using the default tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoRay2 ray) => GetIntersections(ray, Tolerance.Global);

        /// <summary>
        /// Gets every point where a ray crosses the boundary of this face, within a tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoRay2 ray, Tolerance tolerance) =>
            IsFinite() ? Face2.GetIntersections(this, ray, tolerance) : Array.Empty<GeoPoint2>();

        /// <summary>
        /// Tries to find where this face meets a ray.
        /// </summary>
        public bool TryIntersectWith(GeoRay2 ray, out GeoPoint2[] intersections) =>
            TryIntersectWith(ray, out intersections, Tolerance.Global);

        /// <summary>
        /// Tries to find where this face meets a ray, within a tolerance.
        /// </summary>
        /// <param name="ray">The ray.</param>
        /// <param name="intersections">The places they meet when the method returns true; empty otherwise.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true when they meet anywhere; otherwise, false.</returns>
        public bool TryIntersectWith(GeoRay2 ray, out GeoPoint2[] intersections, Tolerance tolerance)
        {
            intersections = GetIntersections(ray, tolerance);

            return intersections.Length > 0;
        }

        #endregion

        #region XLines

        /// <summary>
        /// Gets the points where this face crosses an infinite line, using the default tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoXLine2 xline) => GetIntersections(xline, Tolerance.Global);

        /// <summary>
        /// Gets the points where this face crosses an infinite line, within a tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoXLine2 xline, Tolerance tolerance) =>
            IsFinite() ? Face2.GetIntersections(this, xline, tolerance) : Array.Empty<GeoPoint2>();

        /// <summary>
        /// Tries to find where this face crosses an infinite line, using the default tolerance.
        /// </summary>
        /// <param name="xline">The infinite line.</param>
        /// <param name="intersections">The crossing points when the method returns true; empty otherwise.</param>
        public bool TryIntersectWith(GeoXLine2 xline, out GeoPoint2[] intersections) =>
            TryIntersectWith(xline, out intersections, Tolerance.Global);

        /// <summary>
        /// Tries to find where this face crosses an infinite line, within a tolerance.
        /// </summary>
        /// <param name="xline">The infinite line.</param>
        /// <param name="intersections">The crossing points when the method returns true; empty otherwise.</param>
        /// <param name="tolerance">The tolerance.</param>
        public bool TryIntersectWith(GeoXLine2 xline, out GeoPoint2[] intersections, Tolerance tolerance)
        {
            intersections = GetIntersections(xline, tolerance);

            return intersections.Length > 0;
        }

        #endregion
    }
}
