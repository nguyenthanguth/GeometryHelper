using System;
using System.Collections.Generic;
using System.Linq;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// Ear clipping of a ring with holes given by the indexes of its corners, each corner of a ring a corner of a triangle:
    /// three in a line among them, which the edges of a mesh of a neighbouring face need.
    /// </summary>
    internal static class AcisEarClipping
    {
        private static double Cross(double ax, double ay, double bx, double by, double cx, double cy) =>
            (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);

        internal static List<int[]> Triangulate(
            List<int> outer,
            List<List<int>> holes,
            Func<int, double> x,
            Func<int, double> y
        )
        {
            var ring = new List<int>(outer);

            foreach (List<int> hole in holes.OrderByDescending(h => h.Max(i => x(i))).ThenBy(h => y(h[0])))
            {
                Bridge(ring, hole, x, y);
            }

            return Clip(ring, x, y);
        }

        // A hole joined to the ring from its rightmost corner to a corner of the ring it sees (Eberly's way).
        private static void Bridge(List<int> ring, List<int> hole, Func<int, double> x, Func<int, double> y)
        {
            int m = 0;

            for (int i = 1; i < hole.Count; i++)
            {
                if (x(hole[i]) > x(hole[m]))
                {
                    m = i;
                }
            }

            double mx = x(hole[m]);
            double my = y(hole[m]);
            double nearest = double.PositiveInfinity;
            int visible = -1;

            for (int i = 0; i < ring.Count; i++)
            {
                int a = ring[i];
                int b = ring[(i + 1) % ring.Count];

                if ((y(a) > my) == (y(b) > my) && y(a) != my && y(b) != my)
                {
                    continue;
                }

                if (y(a) == y(b))
                {
                    continue;
                }

                double t = (my - y(a)) / (y(b) - y(a));
                double at = x(a) + t * (x(b) - x(a));

                if (t >= 0.0 && t <= 1.0 && at >= mx && at < nearest)
                {
                    nearest = at;
                    visible = x(a) > x(b) ? i : (i + 1) % ring.Count;
                }
            }

            if (visible < 0)
            {
                // Broken rings: the nearest corner.
                visible = Enumerable
                    .Range(0, ring.Count)
                    .OrderBy(i => Math.Pow(x(ring[i]) - mx, 2) + Math.Pow(y(ring[i]) - my, 2))
                    .First();
            }
            else
            {
                double px = x(ring[visible]);
                double py = y(ring[visible]);
                double best = double.PositiveInfinity;
                int chosen = visible;

                for (int i = 0; i < ring.Count; i++)
                {
                    double qx = x(ring[i]);
                    double qy = y(ring[i]);

                    if (i != visible && qx > mx && Inside(mx, my, nearest, my, px, py, qx, qy))
                    {
                        double slope = Math.Abs(qy - my) / (qx - mx);

                        if (slope < best)
                        {
                            best = slope;
                            chosen = i;
                        }
                    }
                }

                visible = chosen;
            }

            // A corner an earlier bridge ran to stands in the ring twice or more: the bridge leaves from the copy whose two
            // sides it runs between, or it would cross the ring.
            for (int i = 0; i < ring.Count && !Opens(ring, visible, x, y, mx, my); i++)
            {
                if (ring[i] == ring[visible] && Opens(ring, i, x, y, mx, my))
                {
                    visible = i;
                }
            }

            var joined = new List<int>(ring.GetRange(0, visible + 1));

            for (int i = 0; i <= hole.Count; i++)
            {
                joined.Add(hole[(m + i) % hole.Count]);
            }

            joined.AddRange(ring.GetRange(visible, ring.Count - visible));
            ring.Clear();
            ring.AddRange(joined);
        }

        // Whether a point lies within the angle of a counter-clockwise ring at one of its corners.
        private static bool Opens(List<int> ring, int i, Func<int, double> x, Func<int, double> y, double px, double py)
        {
            int p = ring[(i + ring.Count - 1) % ring.Count];
            int v = ring[i];
            int n = ring[(i + 1) % ring.Count];
            bool afterIn = Cross(x(p), y(p), x(v), y(v), px, py) > 0.0;
            bool beforeOut = Cross(x(v), y(v), x(n), y(n), px, py) > 0.0;
            return Cross(x(p), y(p), x(v), y(v), x(n), y(n)) > 0.0 ? afterIn && beforeOut : afterIn || beforeOut;
        }

        private static bool Inside(
            double ax,
            double ay,
            double bx,
            double by,
            double cx,
            double cy,
            double px,
            double py
        )
        {
            double d1 = Cross(ax, ay, bx, by, px, py);
            double d2 = Cross(bx, by, cx, cy, px, py);
            double d3 = Cross(cx, cy, ax, ay, px, py);
            return (d1 >= 0 && d2 >= 0 && d3 >= 0) || (d1 <= 0 && d2 <= 0 && d3 <= 0);
        }

        private static List<int[]> Clip(List<int> ring, Func<int, double> x, Func<int, double> y)
        {
            int n = ring.Count;
            var next = new int[n];
            var previous = new int[n];
            var xs = new double[n];
            var ys = new double[n];

            for (int i = 0; i < n; i++)
            {
                next[i] = (i + 1) % n;
                previous[i] = (i + n - 1) % n;
                xs[i] = x(ring[i]);
                ys[i] = y(ring[i]);
            }

            double span = 0.0;

            for (int i = 0; i < n; i++)
            {
                span = Math.Max(span, Math.Abs(xs[i] - xs[0]) + Math.Abs(ys[i] - ys[0]));
            }

            double tiny = 1E-12 * span * span;
            var triangles = new List<int[]>(Math.Max(0, n - 2));
            var corners = new CornerGrid(xs, ys);
            int left = n;
            int at = 0;
            int failed = 0;

            double Turn(int i) => Cross(xs[previous[i]], ys[previous[i]], xs[i], ys[i], xs[next[i]], ys[next[i]]);

            bool Ear(int i)
            {
                if (!(Turn(i) > tiny))
                {
                    return false;
                }

                return !corners.Within(previous[i], i, next[i]);
            }

            while (left > 3)
            {
                if (Ear(at))
                {
                    failed = 0;
                }
                else if (++failed > left)
                {
                    // No ear is left (corners in a line, or rings that touch): the corner turning least is cut off.
                    int best = at;
                    double least = double.PositiveInfinity;

                    for (int k = next[at], seen = 0; seen < left; k = next[k], seen++)
                    {
                        double turn = Turn(k);
                        double value = turn >= -tiny ? turn : double.MaxValue;

                        if (value < least)
                        {
                            least = value;
                            best = k;
                        }
                    }

                    at = best;
                    failed = 0;
                }
                else
                {
                    at = next[at];
                    continue;
                }

                triangles.Add(new[] { ring[previous[at]], ring[at], ring[next[at]] });
                next[previous[at]] = next[at];
                previous[next[at]] = previous[at];
                corners.Remove(at);
                left--;
                at = previous[at];
            }

            if (left == 3)
            {
                triangles.Add(new[] { ring[previous[at]], ring[at], ring[next[at]] });
            }

            return triangles;
        }

        // The corners of a ring still to be cut, in the cells of a grid, so that whether one lies within a triangle is asked
        // of those near it: a plate with 400 holes has 19 000 of them.
        private sealed class CornerGrid
        {
            private readonly double[] _x;
            private readonly double[] _y;
            private readonly List<int>[] _cells;
            private readonly int[] _cell;
            private readonly double _minX;
            private readonly double _minY;
            private readonly double _size;
            private readonly int _across;
            private readonly int _up;

            internal CornerGrid(double[] x, double[] y)
            {
                _x = x;
                _y = y;
                _minX = x.Min();
                _minY = y.Min();
                double width = x.Max() - _minX;
                double height = y.Max() - _minY;
                int wanted = Math.Max(1, x.Length / 2);
                _size = Math.Sqrt(width * height / wanted);

                // A ring along a line has no area: its longer side alone is cut.
                _size = Math.Max(_size, Math.Max(width, height) / wanted);

                if (!(_size > 0.0))
                {
                    _size = 1.0;
                }

                _across = (int)(width / _size) + 1;
                _up = (int)(height / _size) + 1;
                _cells = new List<int>[_across * _up];
                _cell = new int[x.Length];

                for (int i = 0; i < x.Length; i++)
                {
                    int cell = Column(x[i]) + _across * Row(y[i]);
                    _cell[i] = cell;
                    (_cells[cell] ?? (_cells[cell] = new List<int>(4))).Add(i);
                }
            }

            private int Column(double x) => Math.Min(_across - 1, (int)((x - _minX) / _size));

            private int Row(double y) => Math.Min(_up - 1, (int)((y - _minY) / _size));

            internal void Remove(int i) => _cells[_cell[i]].Remove(i);

            // Whether a corner left, other than those at the three themselves, lies within the triangle a, i, b.
            internal bool Within(int a, int i, int b)
            {
                double ax = _x[a];
                double ay = _y[a];
                double ix = _x[i];
                double iy = _y[i];
                double bx = _x[b];
                double by = _y[b];
                int left = Column(Math.Min(ax, Math.Min(ix, bx)));
                int right = Column(Math.Max(ax, Math.Max(ix, bx)));
                int low = Row(Math.Min(ay, Math.Min(iy, by)));
                int high = Row(Math.Max(ay, Math.Max(iy, by)));

                for (int row = low; row <= high; row++)
                {
                    for (int column = left; column <= right; column++)
                    {
                        List<int> cell = _cells[column + _across * row];

                        if (cell == null)
                        {
                            continue;
                        }

                        foreach (int k in cell)
                        {
                            double px = _x[k];
                            double py = _y[k];

                            if (
                                !(px == ax && py == ay)
                                && !(px == ix && py == iy)
                                && !(px == bx && py == by)
                                && Inside(ax, ay, ix, iy, bx, by, px, py)
                            )
                            {
                                return true;
                            }
                        }
                    }
                }

                return false;
            }
        }
    }

    /// <summary>
    /// Triangles of a flat domain by the indexes of their corners, with the two triangles of each edge: turned as Delaunay
    /// turns them, and an edge between two split. An edge of one triangle is the boundary and stays.
    /// </summary>
    internal sealed class AcisMesh2
    {
        private readonly Func<int, double> _x;
        private readonly Func<int, double> _y;
        private readonly List<int[]> _triangles;
        private readonly Dictionary<(int, int), List<int>> _edges = new Dictionary<(int, int), List<int>>();

        internal AcisMesh2(Func<int, double> x, Func<int, double> y, List<int[]> triangles)
        {
            _x = x;
            _y = y;
            _triangles = triangles;

            for (int t = 0; t < triangles.Count; t++)
            {
                Link(t);
            }
        }

        internal IEnumerable<int[]> Triangles => _triangles;

        private static (int, int) Key(int a, int b) => a < b ? (a, b) : (b, a);

        private void Link(int t)
        {
            int[] corners = _triangles[t];

            for (int i = 0; i < 3; i++)
            {
                (int, int) key = Key(corners[i], corners[(i + 1) % 3]);

                if (!_edges.TryGetValue(key, out List<int> list))
                {
                    _edges.Add(key, list = new List<int>(2));
                }

                list.Add(t);
            }
        }

        private void Unlink(int t)
        {
            int[] corners = _triangles[t];

            for (int i = 0; i < 3; i++)
            {
                (int, int) key = Key(corners[i], corners[(i + 1) % 3]);
                _edges[key].Remove(t);

                if (_edges[key].Count == 0)
                {
                    _edges.Remove(key);
                }
            }
        }

        /// <summary>The edges between two triangles, in the order of the triangles.</summary>
        internal List<KeyValuePair<int, int>> Interior()
        {
            var seen = new HashSet<(int, int)>();
            var interior = new List<KeyValuePair<int, int>>();

            foreach (int[] corners in _triangles)
            {
                for (int i = 0; i < 3; i++)
                {
                    int a = corners[i];
                    int b = corners[(i + 1) % 3];

                    if (IsInterior(a, b) && seen.Add(Key(a, b)))
                    {
                        interior.Add(new KeyValuePair<int, int>(a, b));
                    }
                }
            }

            return interior;
        }

        internal bool IsInterior(int a, int b) => _edges.TryGetValue(Key(a, b), out List<int> list) && list.Count == 2;

        // The corner of a triangle that is neither end of an edge.
        private int Apex(int t, int a, int b)
        {
            foreach (int corner in _triangles[t])
            {
                if (corner != a && corner != b)
                {
                    return corner;
                }
            }

            return -1;
        }

        // Whether the edge runs from a to b in the triangle.
        private bool Runs(int t, int a, int b)
        {
            int[] c = _triangles[t];
            return (c[0] == a && c[1] == b) || (c[1] == a && c[2] == b) || (c[2] == a && c[0] == b);
        }

        private double Cross(int a, int b, int c) =>
            (_x(b) - _x(a)) * (_y(c) - _y(a)) - (_y(b) - _y(a)) * (_x(c) - _x(a));

        // Whether c is left of a-b by more than the rounding of its own numbers: a flip that leaves three corners of a line in
        // one triangle would make again the edge just split, and be split for ever.
        private bool Turns(int a, int b, int c)
        {
            double abx = _x(b) - _x(a);
            double aby = _y(b) - _y(a);
            double acx = _x(c) - _x(a);
            double acy = _y(c) - _y(a);
            return abx * acy - aby * acx > 1E-10 * (abx * abx + aby * aby + acx * acx + acy * acy);
        }

        // Whether d lies within the circle through a, b and c, counter-clockwise.
        private bool InCircle(int a, int b, int c, int d)
        {
            double ax = _x(a) - _x(d);
            double ay = _y(a) - _y(d);
            double bx = _x(b) - _x(d);
            double by = _y(b) - _y(d);
            double cx = _x(c) - _x(d);
            double cy = _y(c) - _y(d);
            double a2 = ax * ax + ay * ay;
            double b2 = bx * bx + by * by;
            double c2 = cx * cx + cy * cy;
            double det = ax * (by * c2 - b2 * cy) - ay * (bx * c2 - b2 * cx) + a2 * (bx * cy - by * cx);
            return det > 1E-10 * (a2 + b2 + c2) * (a2 + b2 + c2);
        }

        // Turns the edge a-b where the two triangles are not Delaunay and their union is convex; the new edge, or null.
        private KeyValuePair<int, int>? Flip(int a, int b)
        {
            if (!IsInterior(a, b))
            {
                return null;
            }

            List<int> pair = _edges[Key(a, b)];
            int one = pair[0];
            int other = pair[1];

            if (!Runs(one, a, b))
            {
                (one, other) = (other, one);
            }

            int c = Apex(one, a, b);
            int d = Apex(other, a, b);

            if (c < 0 || d < 0 || c == d || _edges.ContainsKey(Key(c, d)))
            {
                return null;
            }

            // One runs a-b-c, the other b-a-d.
            if (!InCircle(a, b, c, d) || !Turns(c, a, d) || !Turns(d, b, c))
            {
                return null;
            }

            Unlink(one);
            Unlink(other);
            _triangles[one] = new[] { a, d, c };
            _triangles[other] = new[] { d, b, c };
            Link(one);
            Link(other);
            return new KeyValuePair<int, int>(c, d);
        }

        /// <summary>Turns edges until the triangles are Delaunay where the boundary lets them be.</summary>
        internal void Delaunay() => Legalize(Interior());

        private List<KeyValuePair<int, int>> Legalize(IEnumerable<KeyValuePair<int, int>> edges)
        {
            var pending = new Stack<KeyValuePair<int, int>>(edges);
            var turned = new List<KeyValuePair<int, int>>();
            // Turning ears cut as a fan into a strip takes as many turns as the square of the triangles; the limit only ends a
            // run that rounding would keep going.
            long most = 20L * _triangles.Count + 1000 + (long)_triangles.Count * _triangles.Count;

            while (pending.Count > 0 && most-- > 0)
            {
                KeyValuePair<int, int> edge = pending.Pop();
                KeyValuePair<int, int>? made = Flip(edge.Key, edge.Value);

                if (made == null)
                {
                    continue;
                }

                turned.Add(made.Value);

                foreach (int end in new[] { edge.Key, edge.Value })
                {
                    pending.Push(new KeyValuePair<int, int>(end, made.Value.Key));
                    pending.Push(new KeyValuePair<int, int>(end, made.Value.Value));
                }
            }

            return turned;
        }

        /// <summary>Makes a corner within a triangle of one, cutting it in three; a corner outside every triangle is left.</summary>
        internal void Insert(int m)
        {
            for (int t = 0; t < _triangles.Count; t++)
            {
                int[] c = _triangles[t];

                if (Cross(c[0], c[1], m) > 0.0 && Cross(c[1], c[2], m) > 0.0 && Cross(c[2], c[0], m) > 0.0)
                {
                    Unlink(t);
                    _triangles[t] = new[] { c[0], c[1], m };
                    _triangles.Add(new[] { c[1], c[2], m });
                    _triangles.Add(new[] { c[2], c[0], m });
                    Link(t);
                    Link(_triangles.Count - 2);
                    Link(_triangles.Count - 1);
                    Legalize(
                        new[]
                        {
                            new KeyValuePair<int, int>(c[0], c[1]),
                            new KeyValuePair<int, int>(c[1], c[2]),
                            new KeyValuePair<int, int>(c[2], c[0]),
                        }
                    );
                    return;
                }
            }
        }

        /// <summary>Whether a corner lies so that splitting an edge at it leaves all four triangles the right way round.</summary>
        internal bool Holds(int a, int b, int m)
        {
            List<int> pair = _edges[Key(a, b)];
            int one = pair[0];
            int other = pair[1];

            if (!Runs(one, a, b))
            {
                (one, other) = (other, one);
            }

            int c = Apex(one, a, b);
            int d = Apex(other, a, b);
            return Turns(a, m, c) && Turns(m, b, c) && Turns(b, m, d) && Turns(m, a, d);
        }

        /// <summary>Splits an edge between two triangles at a corner in its middle; the edges made or turned.</summary>
        internal List<KeyValuePair<int, int>> Split(int a, int b, int m)
        {
            List<int> pair = _edges[Key(a, b)];
            int one = pair[0];
            int other = pair[1];

            if (!Runs(one, a, b))
            {
                (one, other) = (other, one);
            }

            int c = Apex(one, a, b);
            int d = Apex(other, a, b);
            Unlink(one);
            Unlink(other);
            _triangles[one] = new[] { a, m, c };
            _triangles[other] = new[] { b, m, d };
            _triangles.Add(new[] { m, b, c });
            _triangles.Add(new[] { m, a, d });
            Link(one);
            Link(other);
            Link(_triangles.Count - 2);
            Link(_triangles.Count - 1);

            var made = new List<KeyValuePair<int, int>>
            {
                new KeyValuePair<int, int>(a, m),
                new KeyValuePair<int, int>(m, b),
                new KeyValuePair<int, int>(m, c),
                new KeyValuePair<int, int>(m, d),
            };
            made.AddRange(
                Legalize(
                    new[]
                    {
                        new KeyValuePair<int, int>(a, c),
                        new KeyValuePair<int, int>(b, c),
                        new KeyValuePair<int, int>(b, d),
                        new KeyValuePair<int, int>(a, d),
                    }
                )
            );
            return made;
        }
    }
}
