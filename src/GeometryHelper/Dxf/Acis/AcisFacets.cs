using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Core;
using GeometryHelper.Geometry;
using GeometryHelper.Internal;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// The triangles of a body within a chord tolerance, closed where the body is: each edge sampled once for both its faces,
    /// each face laid flat in the parameters of its surface, cut into triangles there and refined until every edge between two
    /// of them lies within the tolerance of the surface.
    /// </summary>
    internal sealed class AcisFacets
    {
        private const double Turn = 2.0 * Math.PI;

        // The most points one face is cut into; broken data stops here.
        private const int MostPoints = 200000;

        // How much a length along a straight line of a surface counts when its triangles are chosen.
        private const double Straight = 1E-3;

        private readonly double _chord;
        private readonly VertexWelder _welder;
        private readonly List<AcisVec> _points = new List<AcisVec>();
        private readonly Dictionary<AcisFrameEdge, List<int>> _edges = new Dictionary<AcisFrameEdge, List<int>>();
        private readonly List<int[]> _triangles = new List<int[]>();

        // The ends of the edges that do not close on themselves: where one meets a closed edge, the loop goes over to it.
        private readonly List<AcisVec> _ends = new List<AcisVec>();
        private readonly double _near;

        // The faces each corner of the edges stands on, by their places in the frame; found when a cylinder or a cone asks.
        private Dictionary<int, List<int>> _on;
        private AcisFrame _frame;

        private AcisFacets(double chord, Tolerance tolerance)
        {
            _near = tolerance.EqualPoint;
            _chord = chord;
            _welder = new VertexWelder(tolerance);
        }

        /// <summary>The corners of the triangles, in the body's own coordinates, and the triangles, counter-clockwise from outside.</summary>
        internal static void Triangulate(
            AcisFrame frame,
            double chord,
            Tolerance tolerance,
            out List<AcisVec> points,
            out List<int[]> triangles
        )
        {
            var facets = new AcisFacets(chord, tolerance) { _frame = frame };

            foreach (AcisFrameEdge edge in frame.Edges)
            {
                if (edge.Piece != null && !facets.IsClosed(edge.Piece))
                {
                    facets._ends.Add(edge.Piece.At(edge.Piece.T0));
                    facets._ends.Add(edge.Piece.At(edge.Piece.T1));
                }
            }

            foreach (AcisFrameFace face in frame.Faces)
            {
                facets.Face(face);
            }

            points = facets._points;
            triangles = facets._triangles;
        }

        private int Point(AcisVec point)
        {
            int id = _welder.GetIndex(new GeoPoint3(point.X, point.Y, point.Z));

            if (id == _points.Count)
            {
                _points.Add(point);
            }

            return id;
        }

        // The angle a chord of an arc of a radius may span and stay within the tolerance of it.
        private double Step(double radius)
        {
            double share = radius > 0.0 ? 1.0 - _chord / radius : -1.0;
            return Math.Min(Math.PI / 4.0, 2.0 * Math.Acos(Math.Max(-1.0, Math.Min(1.0, share))));
        }

        // The points of an edge as it runs, the same for every face that uses it.
        private List<int> Samples(AcisFrameEdge edge)
        {
            if (_edges.TryGetValue(edge, out List<int> ids))
            {
                return ids;
            }

            AcisPiece piece = edge.Piece;
            var places = new List<double> { piece.T0 };

            if (piece.Spline == null && !piece.Conic.IsLine)
            {
                double span = piece.T1 - piece.T0;
                int count = (int)
                    Math.Ceiling(
                        span / Step(Math.Max(piece.Conic.Major.Length, piece.Conic.Major.Length * piece.Conic.Ratio))
                    );
                count = Math.Max(piece.Conic.IsFull ? 8 : 1, count);

                for (int i = 1; i <= count; i++)
                {
                    places.Add(piece.T0 + span * i / count);
                }
            }
            else if (piece.Spline != null)
            {
                // The knots first, so that no span is passed over, then halved until the chord is near enough.
                var knots = piece.Spline.Knots.Where(k => k > piece.T0 && k < piece.T1).Distinct().ToList();
                knots.Add(piece.T1);
                double last = piece.T0;

                foreach (double knot in knots)
                {
                    for (int i = 1; i <= 2; i++)
                    {
                        Halve(piece, places, last + (knot - last) * (i - 1) / 2.0, last + (knot - last) * i / 2.0, 0);
                    }

                    last = knot;
                }
            }
            else
            {
                places.Add(piece.T1);
            }

            if (IsClosed(piece))
            {
                Vertices(piece, places);
            }

            ids = places.Select(t => Point(piece.At(t))).ToList();
            _edges.Add(edge, ids);
            return ids;
        }

        private bool IsClosed(AcisPiece piece) => piece.At(piece.T0).DistanceTo(piece.At(piece.T1)) <= _near;

        // The corners of other edges on a closed one stand among its samples: its own start need not be at one.
        private void Vertices(AcisPiece piece, List<double> places)
        {
            var added = new List<double>();

            foreach (AcisVec end in _ends)
            {
                double at;

                if (piece.Spline != null)
                {
                    at = piece.Spline.ParameterOf(end);
                }
                else
                {
                    at = piece.Conic.ParameterOf(end);
                    at += 2.0 * Math.PI * Math.Ceiling((piece.T0 - at) / (2.0 * Math.PI) - 1E-9);
                }

                if (at > piece.T0 && at < piece.T1 && piece.At(at).DistanceTo(end) <= _near)
                {
                    added.Add(at);
                }
            }

            if (added.Count > 0)
            {
                places.AddRange(added);
                places.Sort();
                // A sample a hair from a corner is that corner: only the first of two at one place stays.
                for (int i = places.Count - 1; i > 0; i--)
                {
                    if (piece.At(places[i]).DistanceTo(piece.At(places[i - 1])) <= _near)
                    {
                        places.RemoveAt(i == places.Count - 1 ? i - 1 : i);
                    }
                }
            }
        }

        private void Halve(AcisPiece piece, List<double> places, double from, double to, int depth)
        {
            AcisVec a = piece.At(from);
            AcisVec b = piece.At(to);
            bool near = true;

            for (int i = 1; i <= 3 && near; i++)
            {
                double s = i / 4.0;
                near = Off(piece.At(from + (to - from) * s), a, b) <= _chord;
            }

            if (near || depth >= 16 || places.Count > MostPoints)
            {
                places.Add(to);
                return;
            }

            double middle = 0.5 * (from + to);
            Halve(piece, places, from, middle, depth + 1);
            Halve(piece, places, middle, to, depth + 1);
        }

        private static double Off(AcisVec point, AcisVec a, AcisVec b)
        {
            AcisVec along = b - a;
            double squared = along.Dot(along);
            double t = squared > 0.0 ? Math.Max(0.0, Math.Min(1.0, (point - a).Dot(along) / squared)) : 0.0;
            return point.DistanceTo(a + along * t);
        }

        // One face laid flat: its points by their place (x, y) in the plane of its parameters, turned so that a loop with the
        // face on its left runs counter-clockwise, x the way the surface closes on itself where its loops go round it.
        private sealed class Sheet
        {
            internal AcisSurface Surface;
            internal int Sense;
            internal bool Swapped;
            internal readonly List<double> X = new List<double>();
            internal readonly List<double> Y = new List<double>();
            internal readonly List<int> Ids = new List<int>();

            // Whether a corner stands at a pole, where x says nothing of the place on the surface.
            internal readonly List<bool> Poles = new List<bool>();

            internal int Add(double x, double y, int id, bool pole = false)
            {
                X.Add(x);
                Y.Add(y);
                Ids.Add(id);
                Poles.Add(pole);
                return X.Count - 1;
            }

            internal void Parameters(double x, double y, out double u, out double v)
            {
                if (Swapped)
                {
                    u = -Sense * y;
                    v = x;
                }
                else
                {
                    u = Sense * x;
                    v = y;
                }
            }

            // The loop each point of the face's boundary stands on, and the pairs of them that are one step apart.
            internal readonly Dictionary<int, int> LoopOf = new Dictionary<int, int>();
            internal readonly HashSet<(int, int)> Steps = new HashSet<(int, int)>();

            // Whether two points of one loop stand apart on it: a chord between them across a curved face may be the chord of
            // the flat face the loop is shared with.
            internal bool Across(int a, int b) =>
                LoopOf.TryGetValue(a, out int one)
                && LoopOf.TryGetValue(b, out int other)
                && one == other
                && !Steps.Contains(a < b ? (a, b) : (b, a))
                && (Beside == null || Beside(a, b));

            // Where set, whether another face has both corners too: only there is a chord across one it may draw as well.
            internal Func<int, int, bool> Beside;

            // The way from a chart of the surface laid flat with no seam, where one is used instead of (u, v).
            internal Func<double, double, AcisVec> Chart;

            internal AcisVec At(double x, double y)
            {
                if (Chart != null)
                {
                    return Chart(x, y);
                }

                Parameters(x, y, out double u, out double v);
                return Surface.Point(u, v);
            }

            internal double PeriodX => Swapped ? Surface.VPeriod : Surface.UPeriod;

            internal double PeriodY => Swapped ? Surface.UPeriod : Surface.VPeriod;
        }

        private sealed class Loop
        {
            internal readonly List<double> X = new List<double>();
            internal readonly List<double> Y = new List<double>();
            internal readonly List<int> Ids = new List<int>();
            internal readonly List<bool> Poles = new List<bool>();

            // How many times the loop goes round the surface in x and in y.
            internal int RoundX;
            internal int RoundY;

            internal double Area
            {
                get
                {
                    double twice = 0.0;

                    for (int i = 0; i < X.Count; i++)
                    {
                        int j = (i + 1) % X.Count;
                        twice += X[i] * Y[j] - X[j] * Y[i];
                    }

                    return 0.5 * twice;
                }
            }
        }

        private Dictionary<int, List<int>> On()
        {
            if (_on != null)
            {
                return _on;
            }

            _on = new Dictionary<int, List<int>>();

            for (int f = 0; f < _frame.Faces.Count; f++)
            {
                foreach (List<AcisCoedge> loop in _frame.Faces[f].Loops)
                {
                    foreach (AcisCoedge coedge in loop.Where(c => c.Edge.Piece != null))
                    {
                        foreach (int id in Samples(coedge.Edge))
                        {
                            if (!_on.TryGetValue(id, out List<int> faces))
                            {
                                _on.Add(id, faces = new List<int>(2));
                            }

                            if (!faces.Contains(f))
                            {
                                faces.Add(f);
                            }
                        }
                    }
                }
            }

            return _on;
        }

        private void Face(AcisFrameFace face)
        {
            AcisSurface surface = face.Surface;
            var sheet = new Sheet { Surface = surface, Sense = surface.Inward != face.Reversed ? -1 : 1 };
            var loops = new List<Loop>();

            // Round a cylinder or a cone the long chords from rim to rim lie on it: only one a neighbour has too is held
            // closer.
            if (surface is AcisConeSurface)
            {
                Dictionary<int, List<int>> on = On();
                int own = 0;

                while (!ReferenceEquals(_frame.Faces[own], face))
                {
                    own++;
                }

                sheet.Beside = (a, b) =>
                    on.TryGetValue(a, out List<int> one)
                    && on.TryGetValue(b, out List<int> other)
                    && one.Exists(f => f != own && other.Contains(f));
            }

            for (int l = 0; l < face.Loops.Count; l++)
            {
                List<KeyValuePair<AcisVec, int>> places = Places(face.Loops[l]);

                for (int i = 0; i < places.Count; i++)
                {
                    int a = places[i].Value;
                    int b = places[(i + 1) % places.Count].Value;
                    sheet.LoopOf[a] = l;
                    sheet.Steps.Add(a < b ? (a, b) : (b, a));
                }
            }

            // A closed spline surface whole, its loops the seam alone, each edge run along both ways.
            if (
                surface is AcisSplineSurface closed
                && (closed.UPeriod > 0.0 || closed.VPeriod > 0.0)
                && face.Loops.Count > 0
                && face.Loops.SelectMany(l => l).GroupBy(c => c.Edge).All(g => g.Count() == 2)
            )
            {
                Closed(sheet, closed);
                return;
            }

            if (surface is AcisSphereSurface ball && face.Loops.Any(l => l.Any(c => c.Edge.Piece != null)))
            {
                Ball(sheet, ball, face);
                return;
            }

            foreach (List<AcisCoedge> coedges in face.Loops)
            {
                Loop loop = Walk(sheet, coedges);

                if (loop != null)
                {
                    loops.Add(loop);
                }
            }

            // Loops that go round the surface the other way are read in x: a torus' tube is cut along its circles.
            if (loops.Any(l => l.RoundY != 0) && loops.All(l => l.RoundX == 0))
            {
                sheet.Swapped = true;
                loops = face.Loops.Select(c => Walk(sheet, c)).Where(l => l != null).ToList();
            }

            if (loops.Any(l => l.RoundY != 0 || Math.Abs(l.RoundX) > 1))
            {
                throw new NotSupportedException(
                    "A face whose loops go round its surface more than one way is not cut into triangles."
                );
            }

            if (loops.Count == 0)
            {
                Whole(sheet);
                return;
            }

            var winding = loops.Where(l => l.RoundX != 0).ToList();
            var holes = loops.Where(l => l.RoundX == 0).ToList();
            var outer = new List<int>();
            double period = sheet.PeriodX;

            if (winding.Count == 0)
            {
                Loop round = holes.OrderByDescending(l => l.Area).First();

                if (round.Area > 0.0)
                {
                    holes.Remove(round);

                    for (int i = 0; i < round.X.Count; i++)
                    {
                        outer.Add(sheet.Add(round.X[i], round.Y[i], round.Ids[i], round.Poles[i]));
                    }
                }
                else
                {
                    Around(sheet, holes, outer);
                }
            }
            else
            {
                Loop below = winding.SingleOrDefault(l => l.RoundX > 0);
                Loop above = winding.SingleOrDefault(l => l.RoundX < 0);

                if (below == null && above == null)
                {
                    throw new NotSupportedException("A face whose loops do not bound it is not cut into triangles.");
                }

                // On a surface closed this way too (the tube of a torus), the loop above is the one met going up from the loop
                // below, a whole turn on where its numbers are the lower ones; holes lie between the two.
                if (below != null && sheet.PeriodY > 0.0)
                {
                    Raise(sheet.PeriodY, below.Y.Average(), above);

                    foreach (Loop hole in holes)
                    {
                        Raise(sheet.PeriodY, below.Y.Average(), hole);
                    }
                }

                Band(sheet, below, above, holes, outer);
            }

            var rings = new List<List<int>>();
            double left = outer.Min(i => sheet.X[i]);

            foreach (Loop hole in holes)
            {
                double shift = 0.0;

                if (period > 0.0)
                {
                    shift = period * Math.Ceiling((left - hole.X.Min()) / period - 1E-9);
                }

                var ring = new List<int>();

                for (int i = 0; i < hole.X.Count; i++)
                {
                    ring.Add(sheet.Add(hole.X[i] + shift, hole.Y[i], hole.Ids[i], hole.Poles[i]));
                }

                rings.Add(ring);
            }

            Cut(sheet, outer, rings);
        }

        // Moves a loop up by whole turns until its middle lies above a height.
        private static void Raise(double period, double height, Loop loop)
        {
            if (loop == null)
            {
                return;
            }

            double shift = period * Math.Ceiling((height - loop.Y.Average()) / period - 1E-9);

            for (int i = 0; i < loop.Y.Count; i++)
            {
                loop.Y[i] += shift;
            }
        }

        // A face of a sphere laid flat by seeing it from a point of the sphere the face has not, as a map is: no seam and no
        // pole cuts it. The chart turns the way round as the face does, so that the outer loop runs counter-clockwise; seen
        // from a point of the face every loop would run the other way, and that point is passed over.
        private void Ball(Sheet sheet, AcisSphereSurface sphere, AcisFrameFace face)
        {
            var loops = face.Loops.Select(Places).Where(l => l.Count > 0).ToList();
            double radius = sphere.Radius;

            foreach (AcisVec away in Outside(sphere, face))
            {
                AcisVec helper = Math.Abs(away.Z) < 0.9 ? new AcisVec(0.0, 0.0, 1.0) : new AcisVec(1.0, 0.0, 0.0);
                AcisVec east = helper.Cross(away).Unit;
                AcisVec north = east.Cross(away);
                // Seen from outside at the far side, east and north turn as the outward normal there does.
                double turn = east.Cross(north).Dot(away) < 0.0 ? 1.0 : -1.0;
                double side = turn * sheet.Sense * (sphere.Inward ? -1.0 : 1.0);
                var flat = new List<double[][]>(loops.Count);

                foreach (List<KeyValuePair<AcisVec, int>> loop in loops)
                {
                    flat.Add(
                        loop.ConvertAll(place =>
                            {
                                AcisVec d = (place.Key - sphere.Center) * (1.0 / radius);
                                double depth = 1.0 - d.Dot(away);
                                return new[]
                                {
                                    2.0 * radius * d.Dot(east) / depth * side,
                                    2.0 * radius * d.Dot(north) / depth,
                                };
                            })
                            .ToArray()
                    );
                }

                int largest = Enumerable.Range(0, flat.Count).OrderByDescending(i => AreaOf(flat[i])).First();

                if (!(AreaOf(flat[largest]) > 0.0))
                {
                    continue;
                }

                sheet.Chart = (x, y) =>
                {
                    double a = x * side / (2.0 * radius);
                    double b = y / (2.0 * radius);
                    double square = a * a + b * b;
                    AcisVec direction =
                        (east * (2.0 * a) + north * (2.0 * b) + away * (square - 1.0)) * (1.0 / (square + 1.0));
                    return sphere.Center + direction * radius;
                };

                var rings = new List<List<int>>(flat.Count);

                for (int l = 0; l < flat.Count; l++)
                {
                    var ring = new List<int>(flat[l].Length);

                    for (int i = 0; i < flat[l].Length; i++)
                    {
                        ring.Add(sheet.Add(flat[l][i][0], flat[l][i][1], loops[l][i].Value));
                    }

                    rings.Add(ring);
                }

                List<int> outer = rings[largest];
                rings.RemoveAt(largest);
                Cut(sheet, outer, rings);
                return;
            }

            throw new NotSupportedException("A sphere with no part outside its face is not cut into triangles.");
        }

        private static double AreaOf(double[][] ring)
        {
            double twice = 0.0;

            for (int i = 0; i < ring.Length; i++)
            {
                int j = (i + 1) % ring.Length;
                twice += ring[i][0] * ring[j][1] - ring[j][0] * ring[i][1];
            }

            return 0.5 * twice;
        }

        // The directions from the centre to points of the sphere to see the face from: those the face has not by its loops
        // first, the farthest from them first.
        private IEnumerable<AcisVec> Outside(AcisSphereSurface sphere, AcisFrameFace face)
        {
            var frame = new AcisFrame();
            var trimmed = new AcisTrimmedFace(face, frame);
            var on = face.Loops.SelectMany(Places).Select(p => p.Key).ToList();
            var found = new List<(bool Has, double Near, AcisVec Way)>();

            for (int i = 0; i < 24; i++)
            {
                for (int j = 0; j <= 12; j++)
                {
                    double u = Turn * i / 24.0;
                    double v = -Math.PI / 2.0 + Math.PI * (j + 0.01) / 12.02;
                    AcisVec point = sphere.Point(u, v);
                    double near = on.Min(p => p.DistanceTo(point));

                    if (near > 1E-3 * sphere.Radius)
                    {
                        found.Add((trimmed.Contains(u, v), near, (point - sphere.Center).Unit));
                    }
                }
            }

            // Equal ones stay in the order of the grid, as OrderBy keeps them.
            return found.OrderBy(f => f.Has).ThenByDescending(f => f.Near).Select(f => f.Way);
        }

        // The corners of a loop as it runs, each edge's last left to the next.
        private List<KeyValuePair<AcisVec, int>> Places(List<AcisCoedge> coedges)
        {
            var places = new List<KeyValuePair<AcisVec, int>>();
            var runs = coedges
                .Where(c => c.Edge.Piece != null)
                .Select(c => c.Reversed ? Samples(c.Edge).AsEnumerable().Reverse().ToList() : Samples(c.Edge))
                .ToList();

            for (int r = 0; r < runs.Count; r++)
            {
                List<int> ids = runs[r];
                int count = ids.Count;
                int from = 0;

                // A closed edge is walked from where the edge before it comes to it.
                if (count > 2 && ids[0] == ids[count - 1] && runs.Count > 1)
                {
                    List<int> before = runs[(r + runs.Count - 1) % runs.Count];
                    from = Math.Max(0, ids.IndexOf(before[before.Count - 1]));
                }

                for (int i = 0; i + 1 < count; i++)
                {
                    int id = ids[(from + i) % (count - 1)];
                    places.Add(new KeyValuePair<AcisVec, int>(_points[id], id));
                }
            }

            return places;
        }

        // The loop of the face in (x, y), walked edge by edge; a pole, where u says nothing, stands at both the u it is
        // reached and left by. Null for a loop of no edge with a curve.
        private Loop Walk(Sheet sheet, List<AcisCoedge> coedges)
        {
            List<KeyValuePair<AcisVec, int>> places = Places(coedges);

            if (places.Count == 0)
            {
                return null;
            }

            AcisSurface surface = sheet.Surface;
            var us = new double[places.Count + 1];
            var vs = new double[places.Count + 1];
            var known = new bool[places.Count + 1];
            double u = 0.0;
            double v = 0.0;

            for (int i = 0; i <= places.Count; i++)
            {
                double nu = u;
                double nv = v;
                known[i] = surface.TryParam(places[i % places.Count].Key, ref nu, ref nv);

                if (i > 0 && surface.UPeriod > 0.0 && known[i])
                {
                    nu = u + Math.IEEERemainder(nu - u, surface.UPeriod);
                }

                if (i > 0 && surface.VPeriod > 0.0)
                {
                    nv = v + Math.IEEERemainder(nv - v, surface.VPeriod);
                }

                u = known[i] ? nu : u;
                v = nv;
                us[i] = u;
                vs[i] = v;
            }

            // A pole the loop starts at takes the u of the point after it.
            for (int i = 0; i < places.Count && !known[0]; i++)
            {
                if (known[i])
                {
                    us[0] = us[i];
                    break;
                }
            }

            var loop = new Loop();
            double turnsU = surface.UPeriod > 0.0 ? (us[places.Count] - us[0]) / surface.UPeriod : 0.0;
            double turnsV = surface.VPeriod > 0.0 ? (vs[places.Count] - vs[0]) / surface.VPeriod : 0.0;
            loop.RoundX = (int)Math.Round(sheet.Swapped ? turnsV : turnsU * sheet.Sense);
            loop.RoundY = (int)Math.Round(sheet.Swapped ? -turnsU * sheet.Sense : turnsV);

            for (int i = 0; i < places.Count; i++)
            {
                void Add(double pu, double pv)
                {
                    loop.X.Add(sheet.Swapped ? pv : sheet.Sense * pu);
                    loop.Y.Add(sheet.Swapped ? -sheet.Sense * pu : pv);
                    loop.Ids.Add(places[i].Value);
                    loop.Poles.Add(!known[i]);
                }

                Add(us[i], vs[i]);

                if (!known[i])
                {
                    // Left by the u of the next point.
                    double next = i + 1 < places.Count ? us[i + 1] : us[places.Count];

                    for (int k = i + 1; k <= places.Count; k++)
                    {
                        if (known[k])
                        {
                            next = us[k];
                            break;
                        }
                    }

                    if (Math.Abs(next - us[i]) > 1E-9)
                    {
                        Add(next, vs[i]);
                    }
                }
            }

            return loop;
        }

        // The domain of a face that is its whole surface but for holes (a sphere or a torus): the rectangle of its
        // parameters, its sides the seam, its ends the poles of a sphere (the tips of a lemon) or the other seam of a torus.
        private void Around(Sheet sheet, List<Loop> holes, List<int> outer)
        {
            AcisSurface surface = sheet.Surface;
            // A sphere, an apple and a lemon end in points; a torus closes on itself the other way too.
            bool tips = surface is AcisSphereSurface || (surface is AcisTorusSurface && !(surface.VPeriod > 0.0));

            if (sheet.Swapped || !(tips || surface is AcisTorusSurface))
            {
                throw new NotSupportedException("A face bounded by holes alone is not cut into triangles.");
            }

            double period = surface.UPeriod;
            double low = tips ? surface.VMin : holes.Min(h => h.Y.Min()) - surface.VPeriod / 16.0;
            double high = tips ? surface.VMax : low + surface.VPeriod;

            // The seam clear of the holes, at an x none of them spans.
            double x0 = holes.Max(h => h.X.Max()) + 1E-3;

            for (int k = 0; k < 64 && Crosses(holes, x0, low, x0, high, period); k++)
            {
                x0 += period / 64.0;
            }

            if (Crosses(holes, x0, low, x0, high, period))
            {
                throw new NotSupportedException("No seam clear of its holes cuts a face round its surface open.");
            }

            int across = Math.Max(8, (int)Math.Ceiling(period / Step(Scale(sheet, true, x0, 0.5 * (low + high)))));
            int up = Math.Max(4, SeamSteps(sheet, x0, low, x0, high));
            var side = new int[up + 1];

            for (int k = 1; k < up; k++)
            {
                side[k] = Point(sheet.At(x0, low + (high - low) * k / up));
            }

            var bottom = new int[across + 1];
            var top = new int[across + 1];

            for (int k = 0; k <= across; k++)
            {
                double x = x0 + period * k / across;
                bottom[k] = Point(sheet.At(x, low));
                top[k] = tips ? Point(sheet.At(x, high)) : bottom[k];
            }

            side[0] = bottom[0];
            side[up] = top[0];

            for (int k = 0; k < across; k++)
            {
                outer.Add(sheet.Add(x0 + period * k / across, low, bottom[k], tips));
            }

            for (int k = 0; k < up; k++)
            {
                outer.Add(sheet.Add(x0 + period, low + (high - low) * k / up, side[k], tips && k == 0));
            }

            for (int k = across; k > 0; k--)
            {
                outer.Add(sheet.Add(x0 + period * k / across, high, top[k], tips));
            }

            for (int k = up; k > 0; k--)
            {
                outer.Add(sheet.Add(x0, low + (high - low) * k / up, side[k], tips && k == up));
            }
        }

        // The domain of a face between a loop going round below it and one above, or a loop and a pole: cut open along a
        // seam from a point of one to a point of the other, the seam's points used on both sides.
        private void Band(Sheet sheet, Loop below, Loop above, List<Loop> holes, List<int> outer)
        {
            double period = sheet.PeriodX;
            Loop first = below ?? above;
            bool pole = below == null || above == null;
            double poleY = 0.0;

            if (pole)
            {
                // Below the loop going forwards lies the pole the face closes on, above the one going back.
                double min = sheet.Swapped ? double.NegativeInfinity : sheet.Surface.VMin;
                double max = sheet.Swapped ? double.PositiveInfinity : sheet.Surface.VMax;
                poleY = below != null ? max : min;

                if (double.IsInfinity(poleY))
                {
                    throw new NotSupportedException(
                        "A face with one loop round its surface and no pole is not cut into triangles."
                    );
                }
            }

            // The seam from a point of the first loop: the first of those that keeps clear of the holes.
            for (int start = 0; start < first.X.Count; start++)
            {
                if (!pole && holes.Count > 0 && start > 0 && start % Math.Max(1, first.X.Count / 16) != 0)
                {
                    continue;
                }

                double x0 = first.X[start];
                double y0 = first.Y[start];
                var path = new List<KeyValuePair<double, KeyValuePair<double, int>>>();
                double x1 = x0;
                double y1 = poleY;
                int end = -1;

                if (!pole)
                {
                    int best = 0;
                    double near = double.PositiveInfinity;

                    for (int i = 0; i < above.X.Count; i++)
                    {
                        double off = Math.Abs(Math.IEEERemainder(above.X[i] - x0, period));

                        if (off < near)
                        {
                            near = off;
                            best = i;
                        }
                    }

                    end = best;
                    x1 = x0 + Math.IEEERemainder(above.X[best] - x0, period);
                    y1 = above.Y[best];
                }

                if (Crosses(holes, x0, y0, x1, y1, period))
                {
                    continue;
                }

                int steps = SeamSteps(sheet, x0, y0, x1, y1);
                var seam = new int[steps + 1];

                for (int k = 1; k < steps; k++)
                {
                    double s = (double)k / steps;
                    seam[k] = Point(sheet.At(x0 + (x1 - x0) * s, y0 + (y1 - y0) * s));
                }

                Loop walked = first == below ? below : above;
                int direction = walked.RoundX;

                // The loop, from the seam round to where it comes to the seam again a turn on.
                for (int k = 0; k <= walked.X.Count; k++)
                {
                    int i = (start + k) % walked.X.Count;
                    double turn = period * Math.Floor((start + k) / (double)walked.X.Count) * direction;
                    double shift = x0 - walked.X[start];
                    outer.Add(sheet.Add(walked.X[i] + turn + shift, walked.Y[i], walked.Ids[i], walked.Poles[i]));
                }

                for (int k = 1; k < steps; k++)
                {
                    double s = (double)k / steps;
                    outer.Add(sheet.Add(x0 + (x1 - x0) * s + direction * period, y0 + (y1 - y0) * s, seam[k]));
                }

                if (pole)
                {
                    AcisVec tip = sheet.At(x0, poleY);
                    int id = Point(tip);
                    int across = Math.Max(
                        2,
                        (int)Math.Ceiling(period / Step(Scale(sheet, true, x0, 0.5 * (y0 + poleY))))
                    );

                    for (int k = 0; k <= across; k++)
                    {
                        outer.Add(sheet.Add(x0 + direction * period * (across - k) / across, poleY, id, true));
                    }
                }
                else
                {
                    double shift = x1 - above.X[end];

                    for (int k = 0; k <= above.X.Count; k++)
                    {
                        int i = (end + k) % above.X.Count;
                        double turn = period * Math.Floor((end + k) / (double)above.X.Count) * above.RoundX;

                        // Run the other way, the upper loop starts a turn on from where it ends.
                        outer.Add(
                            sheet.Add(
                                above.X[i] + turn + shift + direction * period,
                                above.Y[i],
                                above.Ids[i],
                                above.Poles[i]
                            )
                        );
                    }
                }

                for (int k = steps - 1; k >= 1; k--)
                {
                    double s = (double)k / steps;
                    outer.Add(sheet.Add(x0 + (x1 - x0) * s, y0 + (y1 - y0) * s, seam[k]));
                }

                return;
            }

            throw new NotSupportedException("No seam clear of its holes cuts a face round its surface open.");
        }

        private int SeamSteps(Sheet sheet, double x0, double y0, double x1, double y1)
        {
            AcisVec a = sheet.At(x0, y0);
            AcisVec b = sheet.At(x1, y1);
            int steps = 1;

            while (steps < 4096)
            {
                bool near = true;

                for (int k = 0; k < steps && near; k++)
                {
                    double s = (k + 0.5) / steps;
                    double from = (double)k / steps;
                    double to = (double)(k + 1) / steps;
                    near =
                        Off(
                            sheet.At(x0 + (x1 - x0) * s, y0 + (y1 - y0) * s),
                            sheet.At(x0 + (x1 - x0) * from, y0 + (y1 - y0) * from),
                            sheet.At(x0 + (x1 - x0) * to, y0 + (y1 - y0) * to)
                        ) <= _chord;
                }

                if (near)
                {
                    break;
                }

                steps *= 2;
            }

            return steps;
        }

        private static bool Crosses(List<Loop> holes, double x0, double y0, double x1, double y1, double period)
        {
            foreach (Loop hole in holes)
            {
                for (int i = 0; i < hole.X.Count; i++)
                {
                    int j = (i + 1) % hole.X.Count;

                    for (int turn = -2; turn <= 2; turn++)
                    {
                        double shift = turn * period;

                        if (Meets(x0, y0, x1, y1, hole.X[i] + shift, hole.Y[i], hole.X[j] + shift, hole.Y[j]))
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        private static double Cross(double ax, double ay, double bx, double by, double cx, double cy) =>
            (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);

        // Whether two segments meet, touching too: a seam through a corner of a hole, or along its side, cuts the hole as
        // one through a side does.
        private static bool Meets(
            double ax,
            double ay,
            double bx,
            double by,
            double cx,
            double cy,
            double dx,
            double dy
        )
        {
            // A side of the sign of nought within the rounding of the numbers.
            static int Side(double px, double py, double qx, double qy, double rx, double ry)
            {
                double cross = Cross(px, py, qx, qy, rx, ry);
                double size = Math.Abs(qx - px) + Math.Abs(qy - py) + Math.Abs(rx - px) + Math.Abs(ry - py);
                return Math.Abs(cross) <= 1E-12 * size * size ? 0 : Math.Sign(cross);
            }

            int d1 = Side(cx, cy, dx, dy, ax, ay);
            int d2 = Side(cx, cy, dx, dy, bx, by);
            int d3 = Side(ax, ay, bx, by, cx, cy);
            int d4 = Side(ax, ay, bx, by, dx, dy);

            if (d1 * d2 > 0 || d3 * d4 > 0)
            {
                return false;
            }

            // In one line: they meet where their boxes do.
            return d1 != 0
                || d2 != 0
                || (
                    Math.Max(ax, bx) >= Math.Min(cx, dx) - 1E-9
                    && Math.Max(cx, dx) >= Math.Min(ax, bx) - 1E-9
                    && Math.Max(ay, by) >= Math.Min(cy, dy) - 1E-9
                    && Math.Max(cy, dy) >= Math.Min(ay, by) - 1E-9
                );
        }

        // The arc length a unit of x or of y spans at a place.
        private static double Scale(Sheet sheet, bool alongX, double x, double y)
        {
            const double Step = 1E-4;
            AcisVec a = sheet.At(x - (alongX ? Step : 0.0), y - (alongX ? 0.0 : Step));
            AcisVec b = sheet.At(x + (alongX ? Step : 0.0), y + (alongX ? 0.0 : Step));
            double length = a.DistanceTo(b) / (2.0 * Step);
            return length > 0.0 ? length : 1.0;
        }

        // A surface closed both ways and no loop on it (a sphere or a torus whole): a grid over it.
        private void Whole(Sheet sheet)
        {
            AcisSurface surface = sheet.Surface;
            bool sphere = surface is AcisSphereSurface;

            if (!(sphere || surface is AcisTorusSurface))
            {
                throw new NotSupportedException("A face with no loop is not cut into triangles.");
            }

            double y0 = sphere ? surface.VMin : 0.0;
            double high =
                sphere ? surface.VMax - surface.VMin
                : surface.VPeriod > 0.0 ? surface.VPeriod
                : surface.VMax - surface.VMin;

            if (!sphere && !(surface.VPeriod > 0.0))
            {
                y0 = surface.VMin;
            }

            double period = surface.UPeriod;
            double big = surface is AcisTorusSurface torus
                ? Math.Abs(torus.Major) + torus.Minor
                : ((AcisSphereSurface)surface).Radius;
            double small = surface is AcisTorusSurface tube ? tube.Minor : big;
            // Half the chord each way, the two of them together within it.
            int across = Math.Max(8, (int)Math.Ceiling(period / (Step(big) * 0.7)));
            int up = Math.Max(4, (int)Math.Ceiling(high / (Step(small) * 0.7)));
            var grid = new int[across, up + 1];

            for (int i = 0; i < across; i++)
            {
                for (int j = 0; j <= up; j++)
                {
                    grid[i, j] = Point(surface.Point(period * i / across, y0 + high * j / up));
                }
            }

            for (int i = 0; i < across; i++)
            {
                for (int j = 0; j < up; j++)
                {
                    int a = grid[i, j];
                    int b = grid[(i + 1) % across, j];
                    int c = grid[(i + 1) % across, j + 1];
                    int d = grid[i, j + 1];
                    Emit(sheet.Sense > 0 ? new[] { a, b, c } : new[] { a, c, b });
                    Emit(sheet.Sense > 0 ? new[] { a, c, d } : new[] { a, d, c });
                }
            }
        }

        // A grid over the whole of a closed spline surface, fine enough both ways for its isocurves to lie within half the chord
        // of it; where an edge of the domain is one point (a pole of a sphere made of splines) its corners are welded.
        private void Closed(Sheet sheet, AcisSplineSurface surface)
        {
            double x0 = surface.UMin;
            double y0 = surface.VMin;
            double width = surface.UMax - x0;
            double height = surface.VMax - y0;
            int across = 8;
            int up = 8;

            for (int i = 0; i <= 4; i++)
            {
                double y = y0 + height * i / 4.0;
                double x = x0 + width * i / 4.0;
                across = Math.Max(across, Steps(s => surface.Point(x0 + width * s, y)));
                up = Math.Max(up, Steps(s => surface.Point(x, y0 + height * s)));
            }

            if ((long)across * up > MostPoints)
            {
                throw new NotSupportedException("A face is not cut into triangles within the chord tolerance.");
            }

            var grid = new int[across + 1, up + 1];

            for (int i = 0; i <= across; i++)
            {
                for (int j = 0; j <= up; j++)
                {
                    // The last row of a direction the surface is closed in is the first one again.
                    double x = i == across && surface.UPeriod > 0.0 ? x0 : x0 + width * i / across;
                    double y = j == up && surface.VPeriod > 0.0 ? y0 : y0 + height * j / up;
                    grid[i, j] = Point(surface.Point(x, y));
                }
            }

            for (int i = 0; i < across; i++)
            {
                for (int j = 0; j < up; j++)
                {
                    int a = grid[i, j];
                    int b = grid[i + 1, j];
                    int c = grid[i + 1, j + 1];
                    int d = grid[i, j + 1];
                    Emit(sheet.Sense > 0 ? new[] { a, b, c } : new[] { a, c, b });
                    Emit(sheet.Sense > 0 ? new[] { a, c, d } : new[] { a, d, c });
                }
            }
        }

        // The steps of a curve, its parameter from nought to one, whose chords lie within half the chord tolerance of it:
        // doubled from eight until they do, then as few as the last doubling's deviation asks, which falls as their square.
        private int Steps(Func<double, AcisVec> at)
        {
            double Worst(int count)
            {
                double worst = 0.0;

                for (int k = 0; k < count && worst <= 0.5 * _chord; k++)
                {
                    worst = Math.Max(
                        worst,
                        Off(at((k + 0.5) / count), at((double)k / count), at((double)(k + 1) / count))
                    );
                }

                return worst;
            }

            int steps = 8;

            while (steps < 4096 && Worst(steps) > 0.5 * _chord)
            {
                steps *= 2;
            }

            double last = 0.0;

            for (int k = 0; k < steps; k++)
            {
                last = Math.Max(last, Off(at((k + 0.5) / steps), at((double)k / steps), at((double)(k + 1) / steps)));
            }

            int fewer = Math.Max(8, (int)Math.Ceiling(steps * Math.Sqrt(last / (0.5 * _chord))));
            return fewer < steps && Worst(fewer) <= 0.5 * _chord ? fewer : steps;
        }

        private void Emit(int[] triangle)
        {
            if (triangle[0] != triangle[1] && triangle[1] != triangle[2] && triangle[2] != triangle[0])
            {
                _triangles.Add(triangle);
            }
        }

        // The domain cut into triangles: the holes bridged to the outer ring, ears clipped, then the edges within turned as
        // Delaunay turns them and split until they lie within the chord tolerance of the surface.
        private void Cut(Sheet sheet, List<int> outer, List<List<int>> holes)
        {
            double midX = outer.Average(i => sheet.X[i]);
            double midY = outer.Average(i => sheet.Y[i]);
            bool flat = sheet.Surface is AcisPlaneSurface;
            bool mapped = sheet.Chart != null;
            double sx = flat || mapped ? 1.0 : Scale(sheet, true, midX, midY);
            double sy = flat || mapped ? 1.0 : Scale(sheet, false, midX, midY);

            // A cylinder or a cone is straight the way of y: seen squashed that way, Delaunay joins the corners nearest each
            // other round the surface, whose chords lie as near it as the rims', and a long face stays in long triangles.
            if (sheet.Surface is AcisConeSurface)
            {
                sy *= Straight;
            }

            var mesh = new AcisMesh2(
                i => sheet.X[i] * sx,
                i => sheet.Y[i] * sy,
                AcisEarClipping.Triangulate(outer, holes, i => sheet.X[i] * sx, i => sheet.Y[i] * sy)
            );
            mesh.Delaunay();

            if (!flat)
            {
                Refine(sheet, mesh);
            }

            foreach (int[] triangle in mesh.Triangles)
            {
                Emit(new[] { sheet.Ids[triangle[0]], sheet.Ids[triangle[1]], sheet.Ids[triangle[2]] });
            }
        }

        private void Refine(Sheet sheet, AcisMesh2 mesh)
        {
            // The middle of an edge in (x, y): of one that ends at a pole, along the x of its other end.
            (double, double) Middle(int a, int b)
            {
                double x =
                    sheet.Poles[a] && !sheet.Poles[b] ? sheet.X[b]
                    : sheet.Poles[b] && !sheet.Poles[a] ? sheet.X[a]
                    : 0.5 * (sheet.X[a] + sheet.X[b]);
                return (x, 0.5 * (sheet.Y[a] + sheet.Y[b]));
            }

            // How far the chord of an edge stands off the surface: its points from the surface, not the chord from a place of
            // the chart, which lies to one side along the surface where the chart is not to scale and would never come near.
            double Deviation(int a, int b)
            {
                AcisVec from = _points[sheet.Ids[a]];
                AcisVec to = _points[sheet.Ids[b]];
                (double x, double y) = Middle(a, b);

                if (sheet.Surface is AcisSplineSurface)
                {
                    return Off(sheet.At(x, y), from, to);
                }

                double worst = 0.0;

                for (int i = 1; i <= 3; i++)
                {
                    AcisVec on = from + (to - from) * (i / 4.0);
                    double u = 0.0;
                    double v = 0.0;

                    if (!sheet.Surface.TryParam(on, ref u, ref v))
                    {
                        return Off(sheet.At(x, y), from, to);
                    }

                    worst = Math.Max(worst, on.DistanceTo(sheet.Surface.Point(u, v)));
                }

                return worst;
            }

            var pending = new Stack<KeyValuePair<int, int>>(mesh.Interior());

            // An edge split once is not split again: where corners stand in a line in (x, y) a flip makes it anew, and it
            // would be split for ever.
            var split = new HashSet<(int, int)>();

            while (pending.Count > 0)
            {
                // A face this would take more points than any real one is not given part refined.
                if (sheet.X.Count >= MostPoints)
                {
                    throw new NotSupportedException("A face is not cut into triangles within the chord tolerance.");
                }

                KeyValuePair<int, int> edge = pending.Pop();

                if (!mesh.IsInterior(edge.Key, edge.Value))
                {
                    continue;
                }

                bool across = sheet.Across(sheet.Ids[edge.Key], sheet.Ids[edge.Value]);

                if (
                    Deviation(edge.Key, edge.Value) <= (across ? 0.01 * _chord : _chord)
                    || !split.Add((Math.Min(edge.Key, edge.Value), Math.Max(edge.Key, edge.Value)))
                )
                {
                    continue;
                }

                (double x, double y) = Middle(edge.Key, edge.Value);
                int middle = sheet.Add(x, y, -1);

                // Along the x of its other end, the middle of an edge to a pole may fall outside the two triangles.
                if (!mesh.Holds(edge.Key, edge.Value, middle))
                {
                    x = sheet.X[middle] = 0.5 * (sheet.X[edge.Key] + sheet.X[edge.Value]);

                    // A corner beside the edge stands on it: no cut of it leaves four triangles.
                    if (!mesh.Holds(edge.Key, edge.Value, middle))
                    {
                        continue;
                    }
                }

                sheet.Ids[middle] = Point(sheet.At(x, y));

                foreach (KeyValuePair<int, int> changed in mesh.Split(edge.Key, edge.Value, middle))
                {
                    pending.Push(changed);
                }
            }

            // Triangles that do not lie on the surface are not handed out as it: an edge left far off it (a face the
            // parameters of its surface do not lay flat) refuses the face.
            if (mesh.Interior().Exists(e => Deviation(e.Key, e.Value) > 4.0 * _chord))
            {
                throw new NotSupportedException("A face is not cut into triangles within the chord tolerance.");
            }
        }
    }
}
