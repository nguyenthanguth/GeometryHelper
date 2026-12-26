using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <content>
    /// The faces of an entity of ACIS data: a REGION, a 3DSOLID, a BODY or a surface.
    /// </content>
    public sealed partial class DxfUnknownEntity
    {
        /// <summary>
        /// Gets the faces of a REGION, a 3DSOLID, a BODY or a surface, read from its ACIS data: for each the surface it lies on,
        /// which way it faces and the loops of its edges, in the coordinates of the entity's owner; null for an entity of
        /// another type.
        /// </summary>
        /// <param name="tolerance">The tolerance: an edge no longer than its <see cref="Tolerance.EqualPoint"/> is left out.</param>
        /// <returns>The faces, or null.</returns>
        /// <remarks>
        /// Nothing is kept: the data is read again on each call. What is not read is told in <see cref="DxfBodyFaces.Skipped"/>;
        /// broken data gives no faces and does not throw.
        /// </remarks>
        public DxfBodyFaces GetBodyFaces(Tolerance tolerance)
        {
            if (!IsAcisBody(DxfName))
            {
                return null;
            }

            AcisFrame frame = ReadAcis(AcisReader.FrameFromSab, AcisReader.FrameFromSat);

            if (frame != null)
            {
                try
                {
                    return Faces(frame, tolerance);
                }
                catch (Exception e) when (AcisReader.IsBroken(e))
                {
                    // Numbers no curve or surface can be made of: told below as data not read.
                }
            }

            return new DxfBodyFaces(new DxfBodyFace[0], new[] { new KeyValuePair<string, int>("ACIS data", 1) });
        }

        /// <summary>
        /// Gets the triangles of the faces of a 3DSOLID, a BODY, a REGION or a surface within a chord tolerance, counter-clockwise
        /// seen from the side each face faces; null for an entity of another type. Of a closed solid the triangles close: each
        /// edge between two is run once each way, their corners the same values.
        /// </summary>
        /// <param name="chordTolerance">How far a chord may stand off the surface: 0.01 cuts a sphere of radius 8 into about 8 000
        /// triangles.</param>
        /// <param name="tolerance">The tolerance: corners nearer than its <see cref="Tolerance.EqualPoint"/> are one.</param>
        /// <returns>The triangles, or null.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="chordTolerance"/> is not above zero.</exception>
        /// <exception cref="NotSupportedException">Thrown where a face or an edge of the body is not read, or cannot be cut into
        /// triangles: a part of a body is not a mesh of it. Thrown too where the triangles of a 3DSOLID do not close.</exception>
        /// <remarks>
        /// The mesh is that of the body's own numbers, not AutoCAD's STLOUT, whose count of triangles its FACETRES sets; STLOUT
        /// also moves a solid that reaches below zero up to the positive side, which is left to the caller.
        /// </remarks>
        public GeoTriangle3[] GetTriangles(double chordTolerance, Tolerance tolerance)
        {
            if (!(chordTolerance > 0.0))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(chordTolerance),
                    chordTolerance,
                    "A chord tolerance is above zero."
                );
            }

            if (!IsAcisBody(DxfName))
            {
                return null;
            }

            AcisFrame frame = ReadAcis(AcisReader.FrameFromSab, AcisReader.FrameFromSat);

            if (frame == null || frame.Skipped.Count > 0)
            {
                throw new NotSupportedException(
                    "The "
                        + DxfName
                        + " "
                        + (Handle ?? string.Empty)
                        + " has data the library does not read: "
                        + (frame == null ? "ACIS data" : string.Join(", ", frame.Skipped.Keys))
                        + "."
                );
            }

            AcisFacets.Triangulate(
                frame,
                // The body's own units: its transformation scales them.
                chordTolerance / ScaleOf(frame.Transform),
                tolerance,
                out List<AcisVec> points,
                out List<int[]> triangles
            );
            bool mirrors = frame.Transform != null && AcisBody.Mirrors(frame.Transform);
            var corners = new GeoPoint3[points.Count];

            for (int i = 0; i < corners.Length; i++)
            {
                AcisVec p = frame.Transform == null ? points[i] : AcisCurve.Moved(frame.Transform, points[i]);
                corners[i] = new GeoPoint3(p.X, p.Y, p.Z);
            }

            var made = new GeoTriangle3[triangles.Count];

            for (int i = 0; i < made.Length; i++)
            {
                int[] t = triangles[i];
                made[i] = mirrors
                    ? new GeoTriangle3(corners[t[0]], corners[t[2]], corners[t[1]])
                    : new GeoTriangle3(corners[t[0]], corners[t[1]], corners[t[2]]);
            }

            // A solid's mesh closes, or there is none: a face the parameters of its surface do not lay flat is not guessed at.
            if (DxfName == "3DSOLID" && !Closes(made))
            {
                throw new NotSupportedException(
                    "The faces of the 3DSOLID " + (Handle ?? string.Empty) + " are not cut into triangles that close."
                );
            }

            return made;
        }

        private static bool Closes(GeoTriangle3[] triangles)
        {
            var edges = new HashSet<(GeoPoint3, GeoPoint3)>();

            foreach (GeoTriangle3 t in triangles)
            {
                if (!edges.Add((t.A, t.B)) || !edges.Add((t.B, t.C)) || !edges.Add((t.C, t.A)))
                {
                    return false;
                }
            }

            foreach ((GeoPoint3 from, GeoPoint3 to) in edges)
            {
                if (!edges.Contains((to, from)))
                {
                    return false;
                }
            }

            return true;
        }

        private static double ScaleOf(GeoTransform3 transform) =>
            transform == null ? 1.0 : AcisCurve.Turned(transform, new AcisVec(1.0, 0.0, 0.0)).Length;

        // The parts of a 3DSOLID, as AutoCAD's Explode gives them: a REGION for each flat face and a SURFACE for each curved
        // one, its data the face's own records taken out whole. A solid with a face that cannot be read is refused whole.
        private IReadOnlyList<DxfEntity> SolidParts()
        {
            AcisFrame frame = ReadAcis(AcisReader.FrameFromSab, AcisReader.FrameFromSat);
            List<string> lines = SatLines(out bool binary);
            byte[] sab = binary ? SabOfRegion() : null;
            var parts = new List<DxfEntity>();

            if (frame != null && frame.Faces.Count > 0 && frame.Faces.All(f => f.Surface != null))
            {
                for (int i = 0; i < frame.Faces.Count; i++)
                {
                    string name = frame.Faces[i].Surface is AcisPlaneSurface ? "REGION" : "SURFACE";
                    DxfUnknownEntity part = FaceEntity(name, binary, sab, lines, i);

                    if (part == null)
                    {
                        break;
                    }

                    GiveLook(part);
                    parts.Add(part);
                }

                if (parts.Count == frame.Faces.Count)
                {
                    return parts.AsReadOnly();
                }
            }

            throw new NotSupportedException(
                "The 3DSOLID "
                    + (Handle ?? string.Empty)
                    + " has faces or data the library does not read: explode it in AutoCAD, whose solid modeler breaks it."
            );
        }

        // An entity of one face of this body, in no file, its data of the form and the version this one's is.
        private DxfUnknownEntity FaceEntity(string name, bool binary, byte[] sab, List<string> lines, int face)
        {
            var groups = new List<DxfTypedValue> { new DxfTypedValue(100, "AcDbModelerGeometry") };
            byte[] made = null;

            if (binary)
            {
                made = sab == null ? null : DwgSat.FaceBody(sab, face);

                if (made == null)
                {
                    return null;
                }

                groups.Add(new DxfTypedValue(290, "1"));
                groups.Add(new DxfTypedValue(2, Guid.NewGuid().ToString("B")));
            }
            else
            {
                List<string> text = DwgSat.FaceBody(lines, face);

                if (text == null)
                {
                    return null;
                }

                groups.Add(new DxfTypedValue(70, "1"));
                groups.AddRange(SatGroups(text).Select(g => new DxfTypedValue(g.Key, g.Value)));
            }

            if (name == "SURFACE")
            {
                // AutoCAD's SURFU and SURFV, 6 each, which its EXPLODE gives a surface.
                groups.Add(new DxfTypedValue(100, "AcDbSurface"));
                groups.Add(new DxfTypedValue(71, "6"));
                groups.Add(new DxfTypedValue(72, "6"));
            }

            var part = new DxfUnknownEntity(DxfFile.Detached(name, groups));
            part.Carry(made, RegionVersion);
            return part;
        }

        private DxfBodyFaces Faces(AcisFrame frame, Tolerance tolerance)
        {
            GeoTransform3 transform = frame.Transform;
            bool mirrors = transform != null && AcisBody.Mirrors(transform);
            var faces = new List<DxfBodyFace>(frame.Faces.Count);

            foreach (AcisFrameFace face in frame.Faces)
            {
                if (face.Surface == null)
                {
                    continue;
                }

                var loops = new List<IReadOnlyList<DxfCurve>>(face.Loops.Count);

                foreach (List<AcisCoedge> coedges in face.Loops)
                {
                    var loop = new List<DxfCurve>(coedges.Count);

                    // A mirror turns the way round over: the loop is run back, so that the face stays on its left.
                    for (int i = 0; i < coedges.Count; i++)
                    {
                        AcisCoedge coedge = coedges[mirrors ? coedges.Count - 1 - i : i];
                        AcisPiece piece = coedge.Edge.Piece;

                        if (piece == null)
                        {
                            continue;
                        }

                        piece = transform == null ? piece : piece.Transformed(transform, mirrors);
                        piece = coedge.Reversed != mirrors ? piece.Reversed() : piece;

                        if (IsShort(piece, tolerance.EqualPoint))
                        {
                            continue;
                        }

                        DxfCurve curve = ToCurve(piece);
                        GiveLook(curve);
                        loop.Add(curve);
                    }

                    if (loop.Count > 0)
                    {
                        loops.Add(loop.AsReadOnly());
                    }
                }

                faces.Add(Face(face, transform, mirrors, loops.AsReadOnly()));
            }

            return new DxfBodyFaces(faces.AsReadOnly(), frame.Skipped.ToList().AsReadOnly());
        }

        // The face with its surface's numbers put where the body's transformation puts them.
        private static DxfBodyFace Face(
            AcisFrameFace face,
            GeoTransform3 transform,
            bool mirrors,
            IReadOnlyList<IReadOnlyList<DxfCurve>> loops
        )
        {
            AcisSurface surface = face.Surface;
            bool reversed = surface.Inward != face.Reversed;
            double scale = ScaleOf(transform);

            GeoPoint3 Point(AcisVec p)
            {
                p = transform == null ? p : AcisCurve.Moved(transform, p);
                return new GeoPoint3(p.X, p.Y, p.Z);
            }

            GeoVector3 Vector(AcisVec v)
            {
                v = transform == null ? v : AcisCurve.Turned(transform, v);
                return new GeoVector3(v.X, v.Y, v.Z);
            }

            GeoVector3 Unit(AcisVec v)
            {
                v = transform == null ? v : AcisCurve.Turned(transform, v);
                v = v.Unit;
                return new GeoVector3(v.X, v.Y, v.Z);
            }

            switch (surface)
            {
                case AcisPlaneSurface plane:
                    return new DxfBodyFace(
                        DxfSurfaceKind.Plane,
                        Point(plane.Origin),
                        Unit(plane.Normal),
                        Unit(plane.X),
                        0.0,
                        0.0,
                        0.0,
                        null,
                        reversed,
                        loops
                    );
                case AcisConeSurface cone:
                    double radius = cone.Major.Length * scale;
                    return new DxfBodyFace(
                        cone.HalfAngle == 0.0 ? DxfSurfaceKind.Cylinder : DxfSurfaceKind.Cone,
                        Point(cone.Center),
                        Unit(cone.Axis),
                        Vector(cone.Major),
                        radius,
                        radius * cone.Ratio,
                        cone.HalfAngle,
                        null,
                        reversed,
                        loops
                    );
                case AcisSphereSurface sphere:
                    return new DxfBodyFace(
                        DxfSurfaceKind.Sphere,
                        Point(sphere.Center),
                        Unit(sphere.Pole),
                        Vector(sphere.X * sphere.Radius),
                        sphere.Radius * scale,
                        0.0,
                        0.0,
                        null,
                        reversed,
                        loops
                    );
                case AcisTorusSurface torus:
                    return new DxfBodyFace(
                        DxfSurfaceKind.Torus,
                        Point(torus.Center),
                        Unit(torus.Axis),
                        Vector(torus.X * Math.Abs(torus.Major)),
                        torus.Major * scale,
                        torus.Minor * scale,
                        0.0,
                        null,
                        reversed,
                        loops
                    );
                default:
                    var spline = (AcisSplineSurface)surface;
                    var points = new List<GeoPoint3>(spline.Count);
                    var weights = spline.Rational ? new List<double>(spline.Count) : null;

                    foreach (double[] pw in spline.Homogeneous)
                    {
                        points.Add(Point(new AcisVec(pw[0] / pw[3], pw[1] / pw[3], pw[2] / pw[3])));
                        weights?.Add(pw[3]);
                    }

                    // A mirror turns the cross product of the derivatives over, and with it the natural normal.
                    return new DxfBodyFace(
                        DxfSurfaceKind.Spline,
                        default(GeoPoint3),
                        default(GeoVector3),
                        default(GeoVector3),
                        0.0,
                        0.0,
                        0.0,
                        new DxfNurbsSurface(
                            spline.DegreeU,
                            spline.DegreeV,
                            spline.KnotsU.AsReadOnly(),
                            spline.KnotsV.AsReadOnly(),
                            spline.CountU,
                            points.AsReadOnly(),
                            weights?.AsReadOnly()
                        ),
                        reversed != mirrors,
                        loops
                    );
            }
        }
    }
}
