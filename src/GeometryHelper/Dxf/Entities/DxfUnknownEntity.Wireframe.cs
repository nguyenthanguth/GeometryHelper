using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <content>
    /// The wireframe of an entity of ACIS data: a REGION, a 3DSOLID, a BODY or a surface.
    /// </content>
    public sealed partial class DxfUnknownEntity
    {
        /// <summary>
        /// Gets the wires AutoCAD 2021 draws a REGION, a 3DSOLID, a BODY or a surface by in its 2D Wireframe style, worked out
        /// from the ACIS data of the entity: its edges, the isolines of its curved faces and the box they fill; null for an
        /// entity of another type.
        /// </summary>
        /// <param name="isolines">The drawing's ISOLINES (<see cref="DxfDatabase.Isolines"/>), 0 to 2047, for a REGION, a 3DSOLID
        /// and a BODY; a surface is drawn by its own U and V isolines (its groups 71 and 72) instead.</param>
        /// <param name="tolerance">The tolerance: a wire no longer than its <see cref="Tolerance.EqualPoint"/> is left out.</param>
        /// <returns>The wireframe, or null.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="isolines"/> is below 0 or above 2047.</exception>
        /// <remarks>
        /// <para>
        /// Flat faces of a solid have no isolines. Round a cylinder, a cone, a sphere and a torus run ISOLINES lines, or the
        /// share of them its angle takes where the face spans less than a turn, at least one: a quarter cylinder at 8 has 2,
        /// evenly spaced short of its two straight edges. A torus has as many circles about its tube as about its axis; a
        /// sphere 2 x floor(3 x ISOLINES / 8) + 1 parallels, 7 at 8, whatever its size; a face on a spline ISOLINES less 4
        /// lines each way. A whole turn starts at nought of the surface's own angle on a cone and a cylinder and half way round
        /// on a sphere and a torus, so the lines turn with the solid. Each line is cut to its face: the isolines of a cylinder
        /// stop at a hole through its side. At an odd ISOLINES AutoCAD starts some whole faces elsewhere (a cone to its point,
        /// an elliptical cylinder and a hole half a turn on, a sphere cut by a plane a quarter turn on, at 2 and 30 too, and one
        /// cut aslant at any), which is not followed.
        /// </para>
        /// <para>
        /// Every wire is exactly a curve of the library, so none is flattened into a polyline; only a helix, which the data
        /// gives by its numbers, becomes a spline within 2E-7 of its radius. Nothing is kept: the data is read
        /// again on each call, in well under a millisecond for a box, so keep the result while the entity and ISOLINES do not
        /// change. What of the data is not read is told in <see cref="DxfWireframe.Skipped"/>; broken data gives no wires and
        /// does not throw. Silhouettes, which AutoCAD draws by the view (<c>DISPSILH</c>), are not among them.
        /// </para>
        /// </remarks>
        public DxfWireframe GetWireframe(int isolines, Tolerance tolerance)
        {
            if (isolines < 0 || isolines > 2047)
            {
                throw new ArgumentOutOfRangeException(nameof(isolines), isolines, "ISOLINES is 0 to 2047.");
            }

            if (!IsAcisBody(DxfName))
            {
                return null;
            }

            AcisFrame frame = ReadAcis(AcisReader.FrameFromSab, AcisReader.FrameFromSat);

            if (frame != null)
            {
                try
                {
                    return Wires(frame, isolines, tolerance);
                }
                catch (Exception e) when (AcisReader.IsBroken(e))
                {
                    // Numbers no curve or box can be made of: told below as data not read.
                }
            }

            var none = new[] { new KeyValuePair<string, int>("ACIS data", 1) };
            return new DxfWireframe(new DxfCurve[0], new DxfCurve[0], none, null);
        }

        // The box of a body's faces, and the count of edits of its file when it was read.
        private GeoAabb3? _bodyBox;
        private int _bodyBoxEdits = -1;

        /// <summary>
        /// Gets the box the entity's shapes fill, as AutoCAD's <c>GeometricExtents</c>: of a REGION, a 3DSOLID, a BODY or a
        /// surface the box of its faces (<see cref="DxfWireframe.Extents"/>), read from its ACIS data and kept while the file
        /// is not changed; a box 10 by 20 by 30 about the origin gives (-5, -10, -15) to (5, 10, 15). A face on a spline counts by
        /// its control points, so that a spline sweep, a loft or a helix sweep may differ from AutoCAD's. An entity of another type,
        /// and one whose data is not read, gives what the shapes of <see cref="DxfEntity.GetGeometry"/> reach.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the entity has no shape the library reads.</exception>
        public override GeoAabb3 GeometricExtents
        {
            get
            {
                if (!IsAcisBody(DxfName))
                {
                    return base.GeometricExtents;
                }

                int edits = IsResident ? Item.File.EditCount : -1;

                if (edits < 0 || edits != _bodyBoxEdits)
                {
                    // The box does not follow ISOLINES.
                    _bodyBox = GetWireframe(0, Tolerance.Default).Extents;
                    _bodyBoxEdits = edits;
                }

                return _bodyBox ?? base.GeometricExtents;
            }
        }

        // The box of the body's faces where a placing puts them, one that scales unevenly or mirrors too, as AutoCAD 2021 boxes
        // a body inside an INSERT (a box 10 by 20 by 30 turned 30 degrees and scaled 3 along y fills x from -30 to 8.66); null
        // where its data is not read.
        internal GeoAabb3? PlacedBodyBox(GeoTransform3 placing)
        {
            AcisFrame frame = ReadAcis(AcisReader.FrameFromSab, AcisReader.FrameFromSat);

            if (frame == null)
            {
                return null;
            }

            try
            {
                frame.Transform = frame.Transform == null ? placing : placing.Multiply(frame.Transform);
                // The box takes no account of which way round a mirror leaves the faces.
                return Box(frame, FacesOf(frame, Density(0), null, null), false);
            }
            catch (Exception e) when (AcisReader.IsBroken(e))
            {
                return null;
            }
        }

        // The faces of a body cut to their loops, each given its isolines to draw (none for a flat face of a solid, which its
        // edges bound); a face its surface does not hold the loops of is skipped.
        private static List<AcisTrimmedFace> FacesOf(
            AcisFrame frame,
            AcisDensity density,
            List<DxfCurve> lines,
            Action<List<DxfCurve>, AcisPiece> keep
        )
        {
            var faces = new List<AcisTrimmedFace>();

            foreach (AcisFrameFace face in frame.Faces)
            {
                // A flat face of a solid has no isolines, and its edges bound it.
                if (face.Surface == null || (face.Surface is AcisPlaneSurface && !density.IsSurface))
                {
                    continue;
                }

                int before = lines?.Count ?? 0;

                try
                {
                    var trimmed = new AcisTrimmedFace(face, frame);

                    foreach (AcisPiece piece in trimmed.Isolines(density))
                    {
                        keep?.Invoke(lines, piece);
                    }

                    faces.Add(trimmed);
                }
                catch (Exception e) when (AcisReader.IsBroken(e))
                {
                    // Of a face the loops of which its surface does not hold only the edges are drawn.
                    lines?.RemoveRange(before, lines.Count - before);
                    frame.Skip("face");
                }
            }

            return faces;
        }

        private DxfWireframe Wires(AcisFrame frame, int isolines, Tolerance tolerance)
        {
            var edges = new List<DxfCurve>();
            var lines = new List<DxfCurve>();
            bool mirrors = frame.Transform != null && AcisBody.Mirrors(frame.Transform);

            void Keep(List<DxfCurve> into, AcisPiece piece)
            {
                piece = frame.Transform == null ? piece : piece.Transformed(frame.Transform, mirrors);

                if (IsShort(piece, tolerance.EqualPoint))
                {
                    return;
                }

                DxfCurve curve = ToCurve(piece);
                GiveLook(curve);
                into.Add(curve);
            }

            foreach (AcisFrameEdge edge in frame.Edges)
            {
                if (edge.Piece != null)
                {
                    Keep(edges, edge.Piece);
                }
            }

            List<AcisTrimmedFace> faces = FacesOf(frame, Density(isolines), lines, Keep);

            return new DxfWireframe(
                edges.AsReadOnly(),
                lines.AsReadOnly(),
                frame.Skipped.ToList().AsReadOnly(),
                Box(frame, faces, mirrors)
            );
        }

        // The box of the edges and of the farthest points of each face, along the axes of the world.
        private static GeoAabb3? Box(AcisFrame frame, List<AcisTrimmedFace> faces, bool mirrors)
        {
            var axes = new AcisVec[] { new AcisVec(1, 0, 0), new AcisVec(0, 1, 0), new AcisVec(0, 0, 1) };
            var box = new double[6];
            bool any = false;

            for (int axis = 0; axis < 3; axis++)
            {
                // The world's axis as the body's own coordinates see it, which its transformation turns and scales alike.
                AcisVec direction = axes[axis];

                if (frame.Transform != null)
                {
                    direction = new AcisVec(
                        AcisCurve.Turned(frame.Transform, axes[0]).Dot(axes[axis]),
                        AcisCurve.Turned(frame.Transform, axes[1]).Dot(axes[axis]),
                        AcisCurve.Turned(frame.Transform, axes[2]).Dot(axes[axis])
                    ).Unit;
                }

                double low = double.PositiveInfinity;
                double high = double.NegativeInfinity;

                void Take(AcisVec point)
                {
                    AcisVec world = frame.Transform == null ? point : AcisCurve.Moved(frame.Transform, point);
                    double value = world.Dot(axes[axis]);
                    low = Math.Min(low, value);
                    high = Math.Max(high, value);
                }

                foreach (AcisVec way in new[] { direction, -direction })
                {
                    double farthest = double.NegativeInfinity;

                    void Far(AcisVec point)
                    {
                        farthest = Math.Max(farthest, point.Dot(way));
                        Take(point);
                    }

                    foreach (AcisFrameEdge edge in frame.Edges)
                    {
                        edge.Piece?.Reach(way, farthest, Far);
                    }

                    foreach (AcisTrimmedFace face in faces)
                    {
                        face.Reach(way, farthest, Far);
                    }
                }

                any = low <= high;
                box[axis] = low;
                box[axis + 3] = high;
            }

            return any
                ? new GeoAabb3(new GeoPoint3(box[0], box[1], box[2]), new GeoPoint3(box[3], box[4], box[5]))
                : (GeoAabb3?)null;
        }

        // Whether a wire stays within a tolerance of where it starts.
        private static bool IsShort(AcisPiece piece, double tolerance)
        {
            AcisVec start = piece.At(piece.T0);

            for (int i = 1; i <= 4; i++)
            {
                if (piece.At(piece.T0 + (piece.T1 - piece.T0) * i / 4.0).DistanceTo(start) > tolerance)
                {
                    return false;
                }
            }

            return true;
        }

        private static DxfCurve ToCurve(AcisPiece piece)
        {
            AcisSpline spline = piece.Spline;

            if (spline == null)
            {
                // An arc keeps the direction its curve turns by.
                return DxfRegionShape.ToEntity(piece.Conic, piece.Conic.Normal);
            }

            bool rational = spline.Weights != null;
            return new DxfSpline(
                spline.Degree,
                rational,
                false,
                false,
                spline.Points,
                spline.Knots,
                rational ? spline.Weights : null,
                1E-10,
                1E-10
            );
        }

        // The isolines a face is drawn with: a surface keeps its own after the marker AcDbSurface.
        private AcisDensity Density(int isolines)
        {
            if (DxfName == "REGION" || DxfName == "3DSOLID" || DxfName == "BODY")
            {
                return AcisDensity.Solid(isolines);
            }

            int u = 6;
            int v = 6;
            bool inside = false;

            foreach (DxfTypedValue group in GetOwnGroups(0))
            {
                if (group.TypeCode == 100)
                {
                    inside = string.Equals(group.Value.Trim(), "AcDbSurface", StringComparison.Ordinal);
                }
                else if (inside && (group.TypeCode == 71 || group.TypeCode == 72))
                {
                    if (Numbers.TryRead(group.Value, out double read) && read >= 0.0 && read <= 2047.0)
                    {
                        if (group.TypeCode == 71)
                        {
                            u = (int)read;
                        }
                        else
                        {
                            v = (int)read;
                        }
                    }
                }
            }

            return AcisDensity.Surface(u, v);
        }
    }
}
