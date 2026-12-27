using System;
using System.Collections.Generic;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// The ACIS records of the primitive solids, as AutoCAD 2021 writes them: each about the centre of its bounding box (a sphere
    /// and a torus about their centre) with its Z axis up, the body's transform record the identity, to be moved where the solid
    /// stands.
    /// </summary>
    internal static class AcisSolids
    {
        private sealed class Vertex
        {
            public AcisVec At;
            public AcisRecord Record;
        }

        private sealed class Edge
        {
            public Vertex From;
            public Vertex To;
            public double T0;
            public double T1;
            public Func<AcisFormat, AcisRecord> Curve;
            public AcisRecord Record;
            public readonly List<AcisRecord> Coedges = new List<AcisRecord>();
        }

        private sealed class Face
        {
            public string Surface;
            public Action<AcisRecord> Fill;
            public readonly List<List<KeyValuePair<Edge, bool>>> Loops = new List<List<KeyValuePair<Edge, bool>>>();
        }

        /// <summary>A box, or a wedge (its full height at the near end of X, none at the far end).</summary>
        internal static List<AcisRecord> Box(double length, double width, double height, bool wedge, AcisFormat format)
        {
            double x = length / 2.0;
            double y = width / 2.0;
            double z = height / 2.0;
            var points = new List<AcisVec>
            {
                new AcisVec(-x, -y, -z),
                new AcisVec(x, -y, -z),
                new AcisVec(x, y, -z),
                new AcisVec(-x, y, -z),
                new AcisVec(-x, -y, z),
                new AcisVec(-x, y, z),
            };
            List<int[]> faces;

            if (wedge)
            {
                faces = new List<int[]>
                {
                    new[] { 1, 2, 5, 4 },
                    new[] { 0, 4, 5, 3 },
                    new[] { 0, 3, 2, 1 },
                    new[] { 0, 1, 4 },
                    new[] { 3, 5, 2 },
                };
            }
            else
            {
                points.Add(new AcisVec(x, -y, z));
                points.Add(new AcisVec(x, y, z));
                faces = new List<int[]>
                {
                    new[] { 4, 6, 7, 5 },
                    new[] { 0, 3, 2, 1 },
                    new[] { 0, 1, 6, 4 },
                    new[] { 1, 2, 7, 6 },
                    new[] { 2, 3, 5, 7 },
                    new[] { 3, 0, 4, 5 },
                };
            }

            return Polyhedron(points, faces, format);
        }

        /// <summary>A pyramid of <paramref name="sides"/> sides, its corners on circles of the two radii; no top radius, an apex.</summary>
        internal static List<AcisRecord> Pyramid(
            int sides,
            double baseRadius,
            double topRadius,
            double height,
            AcisFormat format
        )
        {
            var points = new List<AcisVec>();
            var faces = new List<int[]>();
            double z = height / 2.0;

            AcisVec Corner(int k, double radius, double at)
            {
                double angle = (2 * k + 1) * Math.PI / sides;
                return new AcisVec(radius * Math.Cos(angle), radius * Math.Sin(angle), at);
            }

            for (int k = 0; k < sides; k++)
            {
                points.Add(Corner(k, baseRadius, -z));
            }

            var bottom = new int[sides];

            for (int k = 0; k < sides; k++)
            {
                bottom[k] = sides - 1 - k;
            }

            if (topRadius > 0.0)
            {
                var top = new int[sides];

                for (int k = 0; k < sides; k++)
                {
                    points.Add(Corner(k, topRadius, z));
                    top[k] = sides + k;
                }

                faces.Add(top);
                faces.Add(bottom);

                for (int k = 0; k < sides; k++)
                {
                    int next = (k + 1) % sides;
                    faces.Add(new[] { k, next, sides + next, sides + k });
                }
            }
            else
            {
                points.Add(new AcisVec(0.0, 0.0, z));
                faces.Add(bottom);

                for (int k = 0; k < sides; k++)
                {
                    faces.Add(new[] { k, (k + 1) % sides, sides });
                }
            }

            return Polyhedron(points, faces, format);
        }

        /// <summary>
        /// A cylinder or a cone of a circle or an ellipse: the radii of the base along X and Y, and that of the top along X (the
        /// top the base's shape); no top radius, an apex.
        /// </summary>
        internal static List<AcisRecord> Cone(double rx, double ry, double top, double height, AcisFormat format)
        {
            double z = height / 2.0;
            bool alongY = ry > rx;
            double major = alongY ? ry : rx;
            double ratio = alongY ? rx / ry : ry / rx;
            double topMajor = top * major / rx;
            AcisVec Axis(double length) => alongY ? new AcisVec(0.0, length, 0.0) : new AcisVec(length, 0.0, 0.0);

            Edge Ring(double radiusX, double radius, double at, double normal, double start)
            {
                var vertex = new Vertex { At = new AcisVec(radiusX, 0.0, at) };
                return new Edge
                {
                    From = vertex,
                    To = vertex,
                    T0 = start,
                    T1 = start + 2.0 * Math.PI,
                    Curve = f =>
                        Start("ellipse-curve", f)
                            .Position(new AcisVec(0.0, 0.0, at))
                            .Direction(new AcisVec(0.0, 0.0, normal))
                            .Direction(Axis(radius))
                            .Real(ratio)
                            .Bound(null)
                            .Bound(null),
                };
            }

            Edge below = Ring(rx, major, -z, -1.0, alongY ? Math.PI / 2.0 : 0.0);
            double slant = Math.Sqrt((topMajor - major) * (topMajor - major) + height * height);
            double middle = (major + topMajor) / 2.0;
            var side = new Face
            {
                Surface = "cone-surface",
                Fill = s =>
                    s.Position(new AcisVec(0.0, 0.0, 0.0))
                        .Direction(new AcisVec(0.0, 0.0, 1.0))
                        .Direction(Axis(middle))
                        .Real(ratio)
                        .Bound(null)
                        .Bound(null)
                        .Real((topMajor - major) / slant)
                        .Real(height / slant)
                        .Real(middle)
                        .Flag(false, "forward", "reversed")
                        .Bound(null)
                        .Bound(null)
                        .Bound(null)
                        .Bound(null),
            };
            var faces = new List<Face> { side };
            var cap = Plane(new AcisVec(0.0, 0.0, -z), new AcisVec(0.0, 0.0, -1.0));
            side.Loops.Add(Loop(below, true));
            cap.Loops.Add(Loop(below, false));

            if (top > 0.0)
            {
                Edge above = Ring(top, topMajor, z, 1.0, alongY ? -Math.PI / 2.0 : 0.0);
                var lid = Plane(new AcisVec(0.0, 0.0, z), new AcisVec(0.0, 0.0, 1.0));
                side.Loops.Add(Loop(above, true));
                lid.Loops.Add(Loop(above, false));
                faces.Add(lid);
                faces.Add(cap);
            }
            else
            {
                side.Loops.Add(Loop(Apex(new AcisVec(0.0, 0.0, z)), true));
                faces.Add(cap);
            }

            return Records(faces, format);
        }

        /// <summary>A sphere about the origin.</summary>
        internal static List<AcisRecord> Sphere(double radius, AcisFormat format)
        {
            var face = new Face
            {
                Surface = "sphere-surface",
                Fill = s =>
                    s.Position(new AcisVec(0.0, 0.0, 0.0))
                        .Real(radius)
                        .Direction(new AcisVec(1.0, 0.0, 0.0))
                        .Direction(new AcisVec(0.0, 0.0, 1.0))
                        .Flag(false, "forward_v", "reverse_v")
                        .Bound(null)
                        .Bound(null)
                        .Bound(null)
                        .Bound(null),
            };

            return Records(new List<Face> { face }, format);
        }

        /// <summary>
        /// A torus about the origin. A tube thicker than the radius of the torus crosses itself on the axis: its outer sheet is
        /// kept, pointed at both crossings, as AutoCAD keeps it (a torus of radius 3 and tube 5 is pointed 4 above and below).
        /// </summary>
        internal static List<AcisRecord> Torus(double radius, double tube, AcisFormat format)
        {
            var face = new Face
            {
                Surface = "torus-surface",
                Fill = s =>
                    s.Position(new AcisVec(0.0, 0.0, 0.0))
                        .Direction(new AcisVec(0.0, 0.0, 1.0))
                        .Real(radius)
                        .Real(tube)
                        .Direction(new AcisVec(1.0, 0.0, 0.0))
                        .Flag(false, "forward_v", "reverse_v")
                        .Bound(null)
                        .Bound(null)
                        .Bound(null)
                        .Bound(null),
            };

            if (tube >= radius)
            {
                double z = Math.Sqrt((tube - radius) * (tube + radius));
                face.Loops.Add(Loop(Apex(new AcisVec(0.0, 0.0, z)), true));

                if (z > 0.0)
                {
                    face.Loops.Add(Loop(Apex(new AcisVec(0.0, 0.0, -z)), true));
                }
            }

            return Records(new List<Face> { face }, format);
        }

        // An edge of no length at a point of its face, with no curve.
        private static Edge Apex(AcisVec at)
        {
            var vertex = new Vertex { At = at };
            return new Edge
            {
                From = vertex,
                To = vertex,
                T0 = 1.0,
                T1 = 0.0,
            };
        }

        private static List<KeyValuePair<Edge, bool>> Loop(Edge edge, bool reversed) =>
            new List<KeyValuePair<Edge, bool>> { new KeyValuePair<Edge, bool>(edge, reversed) };

        private static Face Plane(AcisVec origin, AcisVec normal) =>
            new Face
            {
                Surface = "plane-surface",
                Fill = s =>
                    s.Position(origin)
                        .Direction(normal)
                        .Direction(AcisBody.ArbitraryX(normal))
                        .Flag(false, "forward_v", "reverse_v")
                        .Bound(null)
                        .Bound(null)
                        .Bound(null)
                        .Bound(null),
            };

        // Flat faces of straight edges, each face its corners counter-clockwise seen from outside.
        private static List<AcisRecord> Polyhedron(List<AcisVec> points, List<int[]> faces, AcisFormat format)
        {
            var vertices = points.ConvertAll(p => new Vertex { At = p });
            var edges = new Dictionary<(int, int), Edge>();
            var made = new List<Face>();

            foreach (int[] corners in faces)
            {
                AcisVec centre = default(AcisVec);
                AcisVec turn = default(AcisVec);

                for (int i = 0; i < corners.Length; i++)
                {
                    centre += points[corners[i]] * (1.0 / corners.Length);
                }

                for (int i = 0; i < corners.Length; i++)
                {
                    turn += (points[corners[i]] - centre).Cross(points[corners[(i + 1) % corners.Length]] - centre);
                }

                Face face = Plane(centre, turn.Unit);
                var loop = new List<KeyValuePair<Edge, bool>>();

                for (int i = 0; i < corners.Length; i++)
                {
                    int a = corners[i];
                    int b = corners[(i + 1) % corners.Length];
                    bool reversed = edges.TryGetValue((b, a), out Edge edge);

                    if (!reversed)
                    {
                        AcisVec from = points[a];
                        AcisVec to = points[b];
                        double half = from.DistanceTo(to) / 2.0;
                        edge = new Edge
                        {
                            From = vertices[a],
                            To = vertices[b],
                            T0 = -half,
                            T1 = half,
                            Curve = f =>
                                Start("straight-curve", f)
                                    .Position((from + to) * 0.5)
                                    .Direction((to - from).Unit)
                                    .Bound(null)
                                    .Bound(null),
                        };
                        edges.Add((a, b), edge);
                    }

                    loop.Add(new KeyValuePair<Edge, bool>(edge, reversed));
                }

                face.Loops.Add(loop);
                made.Add(face);
            }

            return Records(made, format);
        }

        private static AcisRecord Start(string name, AcisFormat format)
        {
            var record = new AcisRecord(name);
            record.Pointer(null);

            if (format.History)
            {
                record.Whole(-1).Pointer(null);
            }

            return record;
        }

        // The records of one lump of one shell holding the faces, numbered as ASM numbers them.
        private static List<AcisRecord> Records(List<Face> faces, AcisFormat format)
        {
            var roots = new List<AcisRecord>();

            if (format.History)
            {
                roots.Add(new AcisRecord("asmheader").Pointer(null).Whole(-1).Text("226.0.0.65535"));
            }

            AcisRecord body = Start("body", format);
            AcisRecord lump = Start("lump", format);
            AcisRecord shell = Start("shell", format);
            var transform = new AcisRecord("transform");
            transform
                .Pointer(null)
                .Whole(-1)
                .Direction(new AcisVec(1.0, 0.0, 0.0))
                .Direction(new AcisVec(0.0, 1.0, 0.0))
                .Direction(new AcisVec(0.0, 0.0, 1.0))
                .Direction(default(AcisVec))
                .Real(1.0)
                .Flag(false, "no_rotate", "rotate")
                .Flag(false, "no_reflect", "reflect")
                .Flag(false, "no_shear", "shear");
            roots.Add(body);
            body.Pointer(lump).Pointer(null).Pointer(transform);
            lump.Pointer(null).Pointer(shell).Pointer(body);

            var records = faces.ConvertAll(f => Start("face", format));
            shell.Pointer(null).Pointer(null).Pointer(records[0]).Pointer(null).Pointer(lump);
            var edges = new List<Edge>();

            for (int f = 0; f < faces.Count; f++)
            {
                Face face = faces[f];
                var loops = face.Loops.ConvertAll(l => Start("loop", format));
                AcisRecord surface = Start(face.Surface, format);
                face.Fill(surface);
                records[f]
                    .Pointer(f + 1 < records.Count ? records[f + 1] : null)
                    .Pointer(loops.Count > 0 ? loops[0] : null)
                    .Pointer(shell)
                    .Pointer(null)
                    .Pointer(surface)
                    .Flag(false, "forward", "reversed")
                    .Flag(false, "single", "double");

                for (int l = 0; l < loops.Count; l++)
                {
                    List<KeyValuePair<Edge, bool>> ring = face.Loops[l];
                    var coedges = ring.ConvertAll(e => Start("coedge", format));
                    loops[l].Pointer(l + 1 < loops.Count ? loops[l + 1] : null).Pointer(coedges[0]).Pointer(records[f]);

                    for (int i = 0; i < ring.Count; i++)
                    {
                        Edge edge = ring[i].Key;

                        if (edge.Record == null)
                        {
                            edge.Record = Start("edge", format);
                            edges.Add(edge);
                        }

                        edge.Coedges.Add(coedges[i]);
                        coedges[i]
                            .Pointer(coedges[(i + 1) % ring.Count])
                            .Pointer(coedges[(i + ring.Count - 1) % ring.Count])
                            .Pointer(null)
                            .Pointer(edge.Record)
                            .Flag(ring[i].Value, "forward", "reversed")
                            .Pointer(loops[l]);

                        if (format.CoedgeNumber)
                        {
                            coedges[i].Whole(0);
                        }

                        coedges[i].Pointer(null);
                    }
                }
            }

            // The partner of a coedge stands third after its record's opening fields.
            int partner = (format.History ? 3 : 1) + 2;

            foreach (Edge edge in edges)
            {
                for (int i = 0; i < edge.Coedges.Count && edge.Coedges.Count == 2; i++)
                {
                    edge.Coedges[i].Fields[partner] = Pointer(edge.Coedges[1 - i]);
                }

                VertexRecord(edge.From, edge, format);
                VertexRecord(edge.To, edge, format);
                edge.Record.Pointer(edge.From.Record);

                if (format.History)
                {
                    edge.Record.Real(edge.T0);
                }

                edge.Record.Pointer(edge.To.Record);

                if (format.History)
                {
                    edge.Record.Real(edge.T1);
                }

                edge.Record.Pointer(edge.Coedges[0])
                    .Pointer(edge.Curve?.Invoke(format))
                    .Flag(false, "forward", "reversed");

                if (format.History)
                {
                    edge.Record.Text("unknown");
                }
            }

            return AcisWriter.Number(roots);
        }

        private static AcisField Pointer(AcisRecord target) =>
            new AcisField('p', target, 0, 0.0, default(AcisVec), null, null, null);

        // A vertex points at the first edge that uses it, from R2007 with the number of the end it is.
        private static void VertexRecord(Vertex vertex, Edge edge, AcisFormat format)
        {
            if (vertex.Record != null)
            {
                return;
            }

            vertex.Record = Start("vertex", format);
            vertex.Record.Pointer(edge.Record);

            if (format.VertexNumber)
            {
                vertex.Record.Whole(vertex == edge.From ? 0 : 1);
            }

            AcisRecord point = Start("point", format);
            point.Position(vertex.At);
            vertex.Record.Pointer(point);
        }
    }
}
