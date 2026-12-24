using System.Collections.Generic;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// The wires AutoCAD 2021 draws a solid, a body, a surface or a region by in its 2D Wireframe style, as
    /// <see cref="DxfUnknownEntity.GetWireframe"/> gives them: its edges and the isolines of its curved faces, in the
    /// coordinates of the entity's owner.
    /// </summary>
    /// <remarks>
    /// A cylinder of radius 10 and height 30 gives two edges, its circles, and at 4 isolines four lines up its side; a sphere of
    /// radius 15 no edge and at 4 isolines seven curves, four meridians and three parallels; a box its twelve edges. AutoCAD's
    /// object snaps END, MID, CEN and QUA work on the edges and not on the isolines.
    /// </remarks>
    public sealed class DxfWireframe
    {
        internal DxfWireframe(
            IReadOnlyList<DxfCurve> edges,
            IReadOnlyList<DxfCurve> isolines,
            IReadOnlyList<KeyValuePair<string, int>> skipped,
            GeoAabb3? extents
        )
        {
            Edges = edges;
            Isolines = isolines;
            Skipped = skipped;
            Extents = extents;
        }

        /// <summary>
        /// Gets the edges, each once however many faces meet there: a <see cref="DxfLine"/>, a <see cref="DxfCircle"/>, a
        /// <see cref="DxfArc"/>, a <see cref="DxfEllipse"/> or a <see cref="DxfSpline"/>, each in no drawing and with the
        /// entity's look, running as the edge of the data runs.
        /// </summary>
        public IReadOnlyList<DxfCurve> Edges { get; }

        /// <summary>
        /// Gets the isolines, cut to their faces, face by face: lines, circles, arcs, ellipses and splines like the
        /// <see cref="Edges"/>.
        /// </summary>
        public IReadOnlyList<DxfCurve> Isolines { get; }

        /// <summary>
        /// Gets what of the body was not read and so is missing from the wires: the name of the record in the ACIS data (such as
        /// <c>spline-surface</c> or <c>intcurve-curve</c>) and how many of it, in order of the names; <c>ACIS data</c> where
        /// none of the data was read. Empty where nothing is missing.
        /// </summary>
        public IReadOnlyList<KeyValuePair<string, int>> Skipped { get; }

        /// <summary>
        /// Gets the box of the faces and edges, as AutoCAD's <c>GeometricExtents</c>: a sphere of radius 15 fills 30 each way
        /// whatever its isolines; null where there is nothing to bound.
        /// </summary>
        /// <remarks>
        /// A face on a spline counts by the control points of its surface, as AutoCAD counts it, which may lie past the face:
        /// a spline through (0, 0), (20, 15), (40, 5) and (60, 20) extruded 25 fills from y = -3.2 to 23.2, not 0 to 20. A face
        /// made by turning a spline counts by the circles its control points run round, and one that is cut only as far as it is
        /// left.
        /// </remarks>
        public GeoAabb3? Extents { get; }
    }
}
