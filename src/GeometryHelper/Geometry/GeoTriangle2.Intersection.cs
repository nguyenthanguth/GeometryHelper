using System;
using GeometryHelper;
using GeometryHelper.Core;
using GeometryHelper.Enums;

namespace GeometryHelper.Geometry
{
    public readonly partial struct GeoTriangle2
    {
        /// <summary>
        /// Gets every point where the edges of this triangle meet an arc, using the default tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoArc2 arc) => GetIntersections(arc, Tolerance.Global);

        /// <summary>
        /// Gets every point where the edges of this triangle meet an arc, within a tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoArc2 arc, Tolerance tolerance) =>
            IsValid ? Triangle2.GetIntersections(this, arc, tolerance) : Array.Empty<GeoPoint2>();

        /// <summary>
        /// Gets every point where the edges of this triangle meet a curved loop, using the default tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoPolygonArc2 loop) => GetIntersections(loop, Tolerance.Global);

        /// <summary>
        /// Gets every point where the edges of this triangle meet a curved loop, within a tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoPolygonArc2 loop, Tolerance tolerance)
        {
            if (loop == null)
            {
                throw new ArgumentNullException(nameof(loop));
            }

            return IsValid ? Triangle2.GetIntersections(this, loop, tolerance) : Array.Empty<GeoPoint2>();
        }

        /// <summary>
        /// Gets every point where the edges of this triangle meet a curved chain, using the default tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoPolylineArc2 chain) => GetIntersections(chain, Tolerance.Global);

        /// <summary>
        /// Gets every point where the edges of this triangle meet a curved chain, within a tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoPolylineArc2 chain, Tolerance tolerance)
        {
            if (chain == null)
            {
                throw new ArgumentNullException(nameof(chain));
            }

            return IsValid ? Triangle2.GetIntersections(this, chain, tolerance) : Array.Empty<GeoPoint2>();
        }

        /// <summary>
        /// Gets every point where the edges of this triangle meet a rectangle, using the default tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoRectangle2 rect) => GetIntersections(rect, Tolerance.Global);

        /// <summary>
        /// Gets every point where the edges of this triangle meet a rectangle, within a tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoRectangle2 rect, Tolerance tolerance) =>
            IsValid ? Triangle2.GetIntersections(this, rect, tolerance) : Array.Empty<GeoPoint2>();

        /// <summary>
        /// Gets every point where the edges of this triangle meet a segment, using the default tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoLine2 line) => GetIntersections(line, Tolerance.Global);

        /// <summary>
        /// Gets every point where the edges of this triangle meet a segment, within a tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoLine2 line, Tolerance tolerance) =>
            line.IsValid && IsValid ? Triangle2.GetIntersections(this, line, tolerance) : Array.Empty<GeoPoint2>();

        /// <summary>
        /// Gets every point where the edges of this triangle meet a polygon, using the default tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoPolygon2 polygon) => GetIntersections(polygon, Tolerance.Global);

        /// <summary>
        /// Gets every point where the edges of this triangle meet a polygon, within a tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoPolygon2 polygon, Tolerance tolerance)
        {
            if (polygon == null)
            {
                throw new ArgumentNullException(nameof(polygon));
            }

            return IsValid ? Triangle2.GetIntersections(this, polygon, tolerance) : Array.Empty<GeoPoint2>();
        }

        /// <summary>
        /// Gets every point where the edges of this triangle meet a circle, using the default tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoCircle2 circle) => GetIntersections(circle, Tolerance.Global);

        /// <summary>
        /// Gets every point where the edges of this triangle meet a circle, within a tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoCircle2 circle, Tolerance tolerance) =>
            IsValid ? Triangle2.GetIntersections(this, circle, tolerance) : Array.Empty<GeoPoint2>();

        /// <summary>
        /// Gets every point where the edges of this triangle meet a polyline, using the default tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoPolyline2 polyline) => GetIntersections(polyline, Tolerance.Global);

        /// <summary>
        /// Gets every point where the edges of this triangle meet a polyline, within a tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoPolyline2 polyline, Tolerance tolerance)
        {
            if (polyline == null)
            {
                throw new ArgumentNullException(nameof(polyline));
            }

            return IsValid ? Triangle2.GetIntersections(this, polyline, tolerance) : Array.Empty<GeoPoint2>();
        }

        /// <summary>
        /// Gets every point where the edges of this triangle meet a face, using the default tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoFace2 face) => GetIntersections(face, Tolerance.Global);

        /// <summary>
        /// Gets every point where the edges of this triangle meet a face, within a tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoFace2 face, Tolerance tolerance)
        {
            if (face == null)
            {
                throw new ArgumentNullException(nameof(face));
            }

            return IsValid && face.IsFinite()
                ? Triangle2.GetIntersections(this, face, tolerance)
                : Array.Empty<GeoPoint2>();
        }

        /// <summary>
        /// Gets every point where the edges of this triangle meet an edge, using the default tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoEdge2 edge) => GetIntersections(edge, Tolerance.Global);

        /// <summary>
        /// Gets every point where the edges of this triangle meet an edge, within a tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoEdge2 edge, Tolerance tolerance) =>
            IsValid ? Triangle2.GetIntersections(this, edge, tolerance) : Array.Empty<GeoPoint2>();

        /// <summary>
        /// Gets every point where the edges of this triangle meet another triangle, using the default tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoTriangle2 other) => GetIntersections(other, Tolerance.Global);

        /// <summary>
        /// Gets every point where the edges of this triangle meet another triangle, within a tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoTriangle2 other, Tolerance tolerance) =>
            IsValid && other.IsValid ? Triangle2.GetIntersections(this, other, tolerance) : Array.Empty<GeoPoint2>();

        /// <summary>
        /// Tries to find where the edges of this triangle meet an arc, using the default tolerance.
        /// </summary>
        /// <param name="arc">The shape to test against.</param>
        /// <param name="intersections">The places they meet when the method returns true; empty otherwise.</param>
        /// <returns>true when they meet anywhere; otherwise, false.</returns>
        public bool TryIntersectWith(GeoArc2 arc, out GeoPoint2[] intersections) =>
            TryIntersectWith(arc, out intersections, Tolerance.Global);

        /// <summary>
        /// Tries to find where the edges of this triangle meet an arc, within a tolerance.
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
        /// Tries to find where the edges of this triangle meet a curved loop, using the default tolerance.
        /// </summary>
        /// <param name="loop">The shape to test against.</param>
        /// <param name="intersections">The places they meet when the method returns true; empty otherwise.</param>
        /// <returns>true when they meet anywhere; otherwise, false.</returns>
        public bool TryIntersectWith(GeoPolygonArc2 loop, out GeoPoint2[] intersections) =>
            TryIntersectWith(loop, out intersections, Tolerance.Global);

        /// <summary>
        /// Tries to find where the edges of this triangle meet a curved loop, within a tolerance.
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
        /// Tries to find where the edges of this triangle meet a curved chain, using the default tolerance.
        /// </summary>
        /// <param name="chain">The shape to test against.</param>
        /// <param name="intersections">The places they meet when the method returns true; empty otherwise.</param>
        /// <returns>true when they meet anywhere; otherwise, false.</returns>
        public bool TryIntersectWith(GeoPolylineArc2 chain, out GeoPoint2[] intersections) =>
            TryIntersectWith(chain, out intersections, Tolerance.Global);

        /// <summary>
        /// Tries to find where the edges of this triangle meet a curved chain, within a tolerance.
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
        /// Tries to find where the edges of this triangle meet a rectangle, using the default tolerance.
        /// </summary>
        /// <param name="rect">The shape to test against.</param>
        /// <param name="intersections">The places they meet when the method returns true; empty otherwise.</param>
        /// <returns>true when they meet anywhere; otherwise, false.</returns>
        public bool TryIntersectWith(GeoRectangle2 rect, out GeoPoint2[] intersections) =>
            TryIntersectWith(rect, out intersections, Tolerance.Global);

        /// <summary>
        /// Tries to find where the edges of this triangle meet a rectangle, within a tolerance.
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

        /// <summary>
        /// Tries to find where the edges of this triangle meet a segment, using the default tolerance.
        /// </summary>
        /// <param name="line">The shape to test against.</param>
        /// <param name="intersections">The places they meet when the method returns true; empty otherwise.</param>
        /// <returns>true when they meet anywhere; otherwise, false.</returns>
        public bool TryIntersectWith(GeoLine2 line, out GeoPoint2[] intersections) =>
            TryIntersectWith(line, out intersections, Tolerance.Global);

        /// <summary>
        /// Tries to find where the edges of this triangle meet a segment, within a tolerance.
        /// </summary>
        /// <param name="line">The shape to test against.</param>
        /// <param name="intersections">The places they meet when the method returns true; empty otherwise.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true when they meet anywhere; otherwise, false.</returns>
        /// <remarks>
        /// A segment or a triangle with a coordinate that is not a finite number meets nothing, and the answer is false.
        /// </remarks>
        public bool TryIntersectWith(GeoLine2 line, out GeoPoint2[] intersections, Tolerance tolerance)
        {
            if (!line.IsValid || !IsValid)
            {
                intersections = Array.Empty<GeoPoint2>();
                return false;
            }

            intersections = GetIntersections(line, tolerance);

            return intersections.Length > 0;
        }

        /// <summary>
        /// Tries to find where the edges of this triangle meet a polygon, using the default tolerance.
        /// </summary>
        /// <param name="polygon">The shape to test against.</param>
        /// <param name="intersections">The places they meet when the method returns true; empty otherwise.</param>
        /// <returns>true when they meet anywhere; otherwise, false.</returns>
        public bool TryIntersectWith(GeoPolygon2 polygon, out GeoPoint2[] intersections) =>
            TryIntersectWith(polygon, out intersections, Tolerance.Global);

        /// <summary>
        /// Tries to find where the edges of this triangle meet a polygon, within a tolerance.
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
        /// Tries to find where the edges of this triangle meet a circle, using the default tolerance.
        /// </summary>
        /// <param name="circle">The shape to test against.</param>
        /// <param name="intersections">The places they meet when the method returns true; empty otherwise.</param>
        /// <returns>true when they meet anywhere; otherwise, false.</returns>
        public bool TryIntersectWith(GeoCircle2 circle, out GeoPoint2[] intersections) =>
            TryIntersectWith(circle, out intersections, Tolerance.Global);

        /// <summary>
        /// Tries to find where the edges of this triangle meet a circle, within a tolerance.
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
        /// Tries to find where the edges of this triangle meet a polyline, using the default tolerance.
        /// </summary>
        /// <param name="polyline">The shape to test against.</param>
        /// <param name="intersections">The places they meet when the method returns true; empty otherwise.</param>
        /// <returns>true when they meet anywhere; otherwise, false.</returns>
        public bool TryIntersectWith(GeoPolyline2 polyline, out GeoPoint2[] intersections) =>
            TryIntersectWith(polyline, out intersections, Tolerance.Global);

        /// <summary>
        /// Tries to find where the edges of this triangle meet a polyline, within a tolerance.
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
        /// Tries to find where the edges of this triangle meet a face, using the default tolerance.
        /// </summary>
        /// <param name="face">The shape to test against.</param>
        /// <param name="intersections">The places they meet when the method returns true; empty otherwise.</param>
        /// <returns>true when they meet anywhere; otherwise, false.</returns>
        public bool TryIntersectWith(GeoFace2 face, out GeoPoint2[] intersections) =>
            TryIntersectWith(face, out intersections, Tolerance.Global);

        /// <summary>
        /// Tries to find where the edges of this triangle meet a face, within a tolerance.
        /// </summary>
        /// <param name="face">The shape to test against.</param>
        /// <param name="intersections">The places they meet when the method returns true; empty otherwise.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true when they meet anywhere; otherwise, false.</returns>
        public bool TryIntersectWith(GeoFace2 face, out GeoPoint2[] intersections, Tolerance tolerance)
        {
            intersections = GetIntersections(face, tolerance);

            return intersections.Length > 0;
        }

        /// <summary>
        /// Tries to find where the edges of this triangle meet an edge, using the default tolerance.
        /// </summary>
        /// <param name="edge">The shape to test against.</param>
        /// <param name="intersections">The places they meet when the method returns true; empty otherwise.</param>
        /// <returns>true when they meet anywhere; otherwise, false.</returns>
        public bool TryIntersectWith(GeoEdge2 edge, out GeoPoint2[] intersections) =>
            TryIntersectWith(edge, out intersections, Tolerance.Global);

        /// <summary>
        /// Tries to find where the edges of this triangle meet an edge, within a tolerance.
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
        /// Tries to find where the edges of this triangle meet another triangle, using the default tolerance.
        /// </summary>
        /// <param name="other">The shape to test against.</param>
        /// <param name="intersections">The places they meet when the method returns true; empty otherwise.</param>
        /// <returns>true when they meet anywhere; otherwise, false.</returns>
        public bool TryIntersectWith(GeoTriangle2 other, out GeoPoint2[] intersections) =>
            TryIntersectWith(other, out intersections, Tolerance.Global);

        /// <summary>
        /// Tries to find where the edges of this triangle meet another triangle, within a tolerance.
        /// </summary>
        /// <param name="other">The shape to test against.</param>
        /// <param name="intersections">The places they meet when the method returns true; empty otherwise.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true when they meet anywhere; otherwise, false.</returns>
        public bool TryIntersectWith(GeoTriangle2 other, out GeoPoint2[] intersections, Tolerance tolerance)
        {
            intersections = GetIntersections(other, tolerance);

            return intersections.Length > 0;
        }

        #region Rays

        /// <summary>
        /// Gets every point where the edges of this triangle meet a ray, using the default tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoRay2 ray) => GetIntersections(ray, Tolerance.Global);

        /// <summary>
        /// Gets every point where the edges of this triangle meet a ray, within a tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoRay2 ray, Tolerance tolerance) =>
            IsValid ? Triangle2.GetIntersections(this, ray, tolerance) : Array.Empty<GeoPoint2>();

        /// <summary>
        /// Tries to find where the edges of this triangle meet a ray, using the default tolerance.
        /// </summary>
        public bool TryIntersectWith(GeoRay2 ray, out GeoPoint2[] intersections) =>
            TryIntersectWith(ray, out intersections, Tolerance.Global);

        /// <summary>
        /// Tries to find where the edges of this triangle meet a ray, within a tolerance.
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
        /// Gets the points where this triangle crosses an infinite line, using the default tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoXLine2 xline) => GetIntersections(xline, Tolerance.Global);

        /// <summary>
        /// Gets the points where this triangle crosses an infinite line, within a tolerance.
        /// </summary>
        public GeoPoint2[] GetIntersections(GeoXLine2 xline, Tolerance tolerance) =>
            IsValid ? Triangle2.GetIntersections(this, xline, tolerance) : Array.Empty<GeoPoint2>();

        /// <summary>
        /// Tries to find where this triangle crosses an infinite line, using the default tolerance.
        /// </summary>
        /// <param name="xline">The infinite line.</param>
        /// <param name="intersections">The crossing points when the method returns true; empty otherwise.</param>
        public bool TryIntersectWith(GeoXLine2 xline, out GeoPoint2[] intersections) =>
            TryIntersectWith(xline, out intersections, Tolerance.Global);

        /// <summary>
        /// Tries to find where this triangle crosses an infinite line, within a tolerance.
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
