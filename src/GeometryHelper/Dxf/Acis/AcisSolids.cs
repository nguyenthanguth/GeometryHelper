using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Geometry;
using static GeometryHelper.Dxf.AcisBody;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// The ACIS records of the primitive solids, as AutoCAD 2021 writes them: each about the centre of its bounding box (a sphere
    /// and a torus about their centre) with its Z axis up, the body's transform record the identity, to be moved where the solid
    /// stands. Every face, edge and vertex carries the number AutoCAD knows it by in the solid's history
    /// (<c>persubent-acadSolidHistory-attrib</c>): without them it cannot fillet a solid that records its history.
    /// </summary>
    internal static class AcisSolids
    {
        private sealed class Vertex
        {
            public AcisVec At;
            public AcisRecord Record;
            public int Number;
        }

        private sealed class Edge
        {
            public Vertex From;
            public Vertex To;
            public double T0;
            public double T1;
            public Func<AcisFormat, AcisRecord> Curve;
            public AcisRecord Record;
            public int Number;
            public readonly List<AcisRecord> Coedges = new List<AcisRecord>();
        }

        private sealed class Face
        {
            public string Surface;
            public Action<AcisRecord> Fill;
            public int Number;
            public readonly List<List<KeyValuePair<Edge, bool>>> Loops = new List<List<KeyValuePair<Edge, bool>>>();
        }

        /// <summary>
        /// A box, or a wedge (its full height at the near end of X, none at the far end). A wedge to be mirrored once
        /// (<paramref name="mirrored"/>, one of its length and width below nought) is numbered as AutoCAD numbers it then.
        /// </summary>
        internal static List<AcisRecord> Box(
            double length,
            double width,
            double height,
            bool wedge,
            bool mirrored,
            AcisFormat format,
            int step
        )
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

            // The faces, edges and vertices by their corners, in the order AutoCAD numbers them.
            List<int[]> numbered = wedge
                ? new List<int[]>
                {
                    new[] { 1, 2, 5, 4 },
                    new[] { 2, 5 },
                    new[] { 1, 2 },
                    new[] { 2 },
                    new[] { 0, 4, 5, 3 },
                    new[] { 5, 3 },
                    new[] { 4, 5 },
                    new[] { 5 },
                    new[] { 0, 3, 2, 1 },
                    new[] { 3, 2 },
                    new[] { 0, 3 },
                    new[] { 3 },
                    new[] { 3, 5, 2 },
                    new[] { 0, 1, 4 },
                    new[] { 0, 1 },
                    new[] { 0 },
                    new[] { 1 },
                    new[] { 1, 4 },
                    new[] { 4 },
                    new[] { 4, 0 },
                }
                : Numbered(new[] { 1, 0, 3, 2 }, new[] { 6, 4, 5, 7 });

            if (mirrored)
            {
                // The upright face first, then the slope, each with its edges and vertex (AutoCAD 2021, a length of -10).
                int[] order = { 5, 6, 11, 12, 1, 2, 7, 8, 9, 10, 3, 4, 13, 14, 15, 16, 17, 20, 18, 19 };
                numbered = order.Select(n => numbered[n - 1]).ToList();
            }

            return Polyhedron(points, faces, numbered, format, step);
        }

        // The numbering of AutoCAD of a box or a pyramid: the corners of the base clockwise seen from above, and those of the
        // top over them, or the apex alone.
        private static List<int[]> Numbered(int[] q, int[] t)
        {
            int n = q.Length;
            bool apex = t.Length == 1;
            var all = new List<int[]>();

            if (!apex)
            {
                all.Add(t);
            }

            all.Add(q);

            for (int k = 0; k < n; k++)
            {
                int next = (k + 1) % n;
                all.Add(apex ? new[] { q[k], q[next], t[0] } : new[] { q[k], q[next], t[next], t[k] });

                if (k == n - 1)
                {
                    all.Add(new[] { q[0], t[0] });

                    if (apex)
                    {
                        all.Add(new[] { t[0] });
                    }

                    all.Add(new[] { q[0] });
                    all.Add(new[] { q[k], q[0] });
                    all.Add(new[] { q[k] });
                    all.Add(new[] { q[k], apex ? t[0] : t[k] });

                    if (!apex)
                    {
                        all.Add(new[] { t[k], t[0] });
                        all.Add(new[] { t[0] });
                        all.Add(new[] { t[k] });
                    }

                    continue;
                }

                all.Add(new[] { q[k], q[next] });

                if (k > 0)
                {
                    all.Add(new[] { q[k] });
                    all.Add(new[] { q[k], apex ? t[0] : t[k] });
                }

                if (!apex)
                {
                    all.Add(new[] { t[k], t[next] });

                    if (k > 0)
                    {
                        all.Add(new[] { t[k] });
                    }
                }
            }

            return all;
        }

        /// <summary>A pyramid of <paramref name="sides"/> sides, its corners on circles of the two radii; no top radius, an apex.</summary>
        internal static List<AcisRecord> Pyramid(
            int sides,
            double baseRadius,
            double topRadius,
            double height,
            AcisFormat format,
            int step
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

            var below = new int[sides];
            var above = new int[topRadius > 0.0 ? sides : 1];

            for (int k = 0; k < sides; k++)
            {
                below[k] = sides - 1 - k;
            }

            for (int k = 0; k < above.Length; k++)
            {
                above[k] = topRadius > 0.0 ? 2 * sides - 1 - k : sides;
            }

            return Polyhedron(points, faces, Numbered(below, above), format, step);
        }

        /// <summary>
        /// A cylinder or a cone of a circle or an ellipse: the radii of the base along X and Y, and that of the top along X (the
        /// top the base's shape); no top radius, an apex.
        /// </summary>
        internal static List<AcisRecord> Cone(
            double rx,
            double ry,
            double top,
            double height,
            AcisFormat format,
            int step
        )
        {
            double z = height / 2.0;
            bool alongY = ry > rx;
            double major = alongY ? ry : rx;
            double ratio = alongY ? rx / ry : ry / rx;
            double topMajor = top * major / rx;
            AcisVec Axis(double length) => alongY ? new AcisVec(0.0, length, 0.0) : new AcisVec(length, 0.0, 0.0);

            Edge Ring(double radiusX, double radius, double at, double normal, double start, int number)
            {
                var vertex = new Vertex { At = new AcisVec(radiusX, 0.0, at), Number = number + 1 };
                return new Edge
                {
                    Number = number,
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

            // AutoCAD numbers the side 1; then the base, its edge and its vertex, and the same of the top; a point of a cone
            // and its vertex before the base.
            int first = top > 0.0 ? 2 : 4;
            Edge below = Ring(rx, major, -z, -1.0, alongY ? Math.PI / 2.0 : 0.0, first + 1);
            double slant = Math.Sqrt((topMajor - major) * (topMajor - major) + height * height);
            double middle = (major + topMajor) / 2.0;
            var side = new Face
            {
                Number = 1,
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
            cap.Number = first;
            side.Loops.Add(Loop(below, true));
            cap.Loops.Add(Loop(below, false));

            if (top > 0.0)
            {
                Edge above = Ring(top, topMajor, z, 1.0, alongY ? -Math.PI / 2.0 : 0.0, 6);
                var lid = Plane(new AcisVec(0.0, 0.0, z), new AcisVec(0.0, 0.0, 1.0));
                lid.Number = 5;
                side.Loops.Add(Loop(above, true));
                lid.Loops.Add(Loop(above, false));
                faces.Add(lid);
                faces.Add(cap);
            }
            else
            {
                side.Loops.Add(Loop(Apex(new AcisVec(0.0, 0.0, z), 2), true));
                faces.Add(cap);
            }

            return Records(faces, format, step);
        }

        /// <summary>A sphere about the origin.</summary>
        internal static List<AcisRecord> Sphere(double radius, AcisFormat format, int step)
        {
            var face = new Face
            {
                Number = 1,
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

            return Records(new List<Face> { face }, format, step);
        }

        /// <summary>
        /// A torus about the origin. A tube thicker than the radius of the torus crosses itself on the axis: its outer sheet is
        /// kept, pointed at both crossings, as AutoCAD keeps it (a torus of radius 3 and tube 5 is pointed 4 above and below).
        /// </summary>
        internal static List<AcisRecord> Torus(double radius, double tube, AcisFormat format, int step)
        {
            var face = new Face
            {
                Number = 1,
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
                Edge over = Apex(new AcisVec(0.0, 0.0, z), 2);
                Edge under = Apex(new AcisVec(0.0, 0.0, -z), 4);

                // Of a tube as thick as the torus both points are one vertex, at the centre.
                if (!(z > 0.0))
                {
                    over.From.Number = 4;
                    under = new Edge
                    {
                        Number = 3,
                        From = over.From,
                        To = over.From,
                        T0 = 1.0,
                        T1 = 0.0,
                    };
                }

                face.Loops.Add(Loop(over, true));
                face.Loops.Add(Loop(under, true));
            }

            return Records(new List<Face> { face }, format, step);
        }

        // An edge of no length at a point of its face, with no curve.
        private static Edge Apex(AcisVec at, int number)
        {
            var vertex = new Vertex { At = at, Number = number + 1 };
            return new Edge
            {
                Number = number,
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
        private static List<AcisRecord> Polyhedron(
            List<AcisVec> points,
            List<int[]> faces,
            List<int[]> numbered,
            AcisFormat format,
            int step
        )
        {
            int Number(params int[] corners) =>
                1 + numbered.FindIndex(n => n.Length == corners.Length && corners.All(n.Contains));

            var vertices = points.Select((p, i) => new Vertex { At = p, Number = Number(i) }).ToList();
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
                face.Number = Number(corners);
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
                            Number = Number(a, b),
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

            return Records(made, format, step);
        }

        // The records of one lump of one shell holding the faces, numbered as ASM numbers them.
        private static List<AcisRecord> Records(List<Face> faces, AcisFormat format, int step)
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
                Persist(records[f], face.Number, step, format);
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
                            Persist(edge.Record, edge.Number, step, format);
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

                VertexRecord(edge.From, edge, format, step);
                VertexRecord(edge.To, edge, format, step);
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

        // Gives a face, an edge or a vertex its number in the step of the history, as the attribute its record names first.
        private static void Persist(AcisRecord owner, int number, int step, AcisFormat format)
        {
            AcisRecord attribute = Start("persubent-acadSolidHistory-attrib", format);
            attribute.Pointer(null).Pointer(owner).Whole(1).Whole(step).Whole(number).Whole(0);
            owner.Fields[0] = Pointer(attribute);
        }

        private static AcisField Pointer(AcisRecord target) =>
            new AcisField('p', target, 0, 0.0, default(AcisVec), null, null, null);

        // A vertex points at the first edge that uses it, from R2007 with the number of the end it is.
        private static void VertexRecord(Vertex vertex, Edge edge, AcisFormat format, int step)
        {
            if (vertex.Record != null)
            {
                return;
            }

            vertex.Record = Start("vertex", format);
            Persist(vertex.Record, vertex.Number, step, format);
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
