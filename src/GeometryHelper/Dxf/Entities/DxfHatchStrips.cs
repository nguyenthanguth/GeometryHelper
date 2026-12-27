using System;
using System.Collections.Generic;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// Cuts the area a HATCH fills into the horizontal trapezoids AutoCAD 2021 draws a solid fill of in R12, each with a left and
    /// a right side that run from one level of the region's corners to the next, and says in which order and with which sides
    /// AutoCAD writes them.
    /// </summary>
    /// <remarks>
    /// A level is the height of a corner of any loop. A strip between two levels is cut by the edges that cross it, paired off
    /// from the left; a trapezoid runs on over a level as long as the same two edges bound it, so a square 100 by 100 with a hole
    /// 20 by 20 has trapezoids of different heights on its left and right, unless a convex tip of an outer loop stands at the
    /// level (the foot of an arch cuts a slanted piece far from it), and unless the level is the end of the shorter of two
    /// sides that meet at the highest or lowest corner of a hole that the loop is walked into by the right-hand side first: the
    /// piece beyond the longer side is cut there too, as AutoCAD cuts it. A trapezoid whose top or bottom is a point is a
    /// triangle.
    /// </remarks>
    internal static class DxfHatchStrips
    {
        /// <summary>One trapezoid: its four corners, and whether its top or bottom is a point.</summary>
        internal sealed class Trapezoid
        {
            internal Trapezoid(
                GeoPoint2 topLeft,
                GeoPoint2 topRight,
                GeoPoint2 bottomLeft,
                GeoPoint2 bottomRight,
                bool topPoint,
                bool bottomPoint
            )
            {
                TopLeft = topLeft;
                TopRight = topRight;
                BottomLeft = bottomLeft;
                BottomRight = bottomRight;
                TopPoint = topPoint;
                BottomPoint = bottomPoint;
            }

            internal GeoPoint2 TopLeft { get; }

            internal GeoPoint2 TopRight { get; }

            internal GeoPoint2 BottomLeft { get; }

            internal GeoPoint2 BottomRight { get; }

            /// <summary>Whether the top corners are one point.</summary>
            internal bool TopPoint { get; }

            /// <summary>Whether the bottom corners are one point.</summary>
            internal bool BottomPoint { get; }

            /// <summary>Whether the left side is left out of the lines, as it runs to a corner of the area that is pointed inwards.</summary>
            internal bool LeftPointed { get; set; }

            /// <summary>Whether the right side is left out of the lines, as the left is.</summary>
            internal bool RightPointed { get; set; }

            /// <summary>The level AutoCAD writes the trapezoid at: its bottom, or its top where that is a point.</summary>
            internal double Level { get; set; }

            /// <summary>Where it stands among those of one level: triangles on top, then triangles at the bottom, then the rest.</summary>
            internal int Class =>
                BottomPoint ? 1
                : TopPoint ? 0
                : 2;
        }

        private sealed class Edge
        {
            internal Edge(int id, GeoPoint2 top, GeoPoint2 bottom)
            {
                Id = id;
                Top = top;
                Bottom = bottom;
            }

            internal int Id { get; }

            internal GeoPoint2 Top { get; }

            internal GeoPoint2 Bottom { get; }

            /// <summary>Whether the corner at the top is one where the area is pointed inwards, a corner two edges leave downwards.</summary>
            internal bool TopPointed { get; set; }

            /// <summary>Whether the corner at the bottom is one where the area is pointed inwards, a corner two edges leave upwards.</summary>
            internal bool BottomPointed { get; set; }

            internal bool IsVertical(double eps) => Math.Abs(Top.X - Bottom.X) <= eps;

            internal double XAt(double y)
            {
                double dy = Bottom.Y - Top.Y;
                return Top.X + (y - Top.Y) * (Bottom.X - Top.X) / dy;
            }
        }

        private sealed class Open
        {
            internal Open(Edge left, Edge right, double top)
            {
                Left = left;
                Right = right;
                Top = top;
            }

            internal Edge Left { get; }

            internal Edge Right { get; }

            internal double Top { get; }
        }

        /// <summary>
        /// Cuts the area inside the loops, as the even-odd rule counts it, into trapezoids; sort what several areas give with <see cref="Compare"/> for the order AutoCAD writes them in.
        /// </summary>
        /// <param name="loops">The loops, each a closed run of corners (the first not written again); the first is the outer one, and the others the holes in it.</param>
        /// <param name="tolerance">What is the same height or place.</param>
        /// <param name="crossings">The heights at which sides cross (<see cref="CrossingHeights"/>): levels of their own, so that none cross within a strip; none where the loops do not.</param>
        /// <returns>The trapezoids, in no order.</returns>
        internal static List<Trapezoid> Cut(
            IReadOnlyList<IReadOnlyList<GeoPoint2>> loops,
            Tolerance tolerance,
            IReadOnlyList<double> crossings = null
        )
        {
            double eps = tolerance.EqualPoint;
            var edges = new List<Edge>();
            var heights = new List<double>();
            var tips = new List<double>();
            var breaks = new List<KeyValuePair<Edge, double>>();

            for (int l = 0; l < loops.Count; l++)
            {
                IReadOnlyList<GeoPoint2> loop = loops[l];
                int n = loop.Count;
                double orientation = Math.Sign(SignedArea(loop)) * (l == 0 ? 1.0 : -1.0);
                var made = new List<Edge>();

                for (int i = 0; i < n; i++)
                {
                    GeoPoint2 a = loop[i];
                    heights.Add(a.Y);
                    GeoPoint2 b = loop[(i + 1) % n];

                    if (Math.Abs(a.Y - b.Y) > eps)
                    {
                        made.Add(
                            a.Y > b.Y
                                ? new Edge(edges.Count + made.Count, a, b)
                                : new Edge(edges.Count + made.Count, b, a)
                        );
                    }
                }

                MarkPointed(loop, orientation, eps, made, tips, breaks, l > 0);
                edges.AddRange(made);
            }

            if (crossings != null)
            {
                heights.AddRange(crossings);
            }
            heights.Sort((p, q) => q.CompareTo(p));
            var levels = new List<double>();

            foreach (double height in heights)
            {
                if (levels.Count == 0 || levels[levels.Count - 1] - height > eps)
                {
                    levels.Add(height);
                }
            }

            var cut = new List<Trapezoid>();
            var open = new List<Open>();

            for (int k = 0; k + 1 < levels.Count; k++)
            {
                double top = levels[k];
                double bottom = levels[k + 1];
                double middle = (top + bottom) * 0.5;
                var crossing = new List<Edge>();

                foreach (Edge edge in edges)
                {
                    if (edge.Top.Y >= top - eps && edge.Bottom.Y <= bottom + eps)
                    {
                        crossing.Add(edge);
                    }
                }

                crossing.Sort(
                    (p, q) =>
                    {
                        int c = p.XAt(middle).CompareTo(q.XAt(middle));
                        return c != 0 ? c : p.Id.CompareTo(q.Id);
                    }
                );
                var spans = new List<Open>();

                for (int i = 0; i + 1 < crossing.Count; i += 2)
                {
                    spans.Add(new Open(crossing[i], crossing[i + 1], top));
                }

                var carried = new List<Open>();

                foreach (Open was in open)
                {
                    Open same = null;

                    foreach (Open span in spans)
                    {
                        if (
                            span.Left == was.Left
                            && span.Right == was.Right
                            && (
                                (was.Left.IsVertical(eps) && was.Right.IsVertical(eps))
                                || !tips.Exists(tip => Math.Abs(tip - top) <= eps)
                            )
                            && !breaks.Exists(b =>
                                (b.Key == was.Left || b.Key == was.Right) && Math.Abs(b.Value - top) <= eps
                            )
                        )
                        {
                            same = span;
                            break;
                        }
                    }

                    if (same == null)
                    {
                        cut.Add(Close(was, top, eps));
                    }
                    else
                    {
                        spans.Remove(same);
                        carried.Add(was);
                    }
                }

                carried.AddRange(spans);
                open = carried;
            }

            foreach (Open was in open)
            {
                cut.Add(Close(was, levels[levels.Count - 1], eps));
            }

            cut.RemoveAll(t => t == null);
            return cut;
        }

        /// <summary>
        /// The heights at which a side of one loop runs through a side of another, or of its own: each passes from one side of the
        /// other to the other side by more than the tolerance, so loops that only touch give none. Sorted along the x they begin
        /// at, so that a hatch of thousands of chords is not tried pair by pair.
        /// </summary>
        internal static List<double> CrossingHeights(IReadOnlyList<IReadOnlyList<GeoPoint2>> loops, double eps)
        {
            var sides = new List<(GeoPoint2 A, GeoPoint2 B, double Left, double Right)>();

            foreach (IReadOnlyList<GeoPoint2> loop in loops)
            {
                for (int i = 0; i < loop.Count; i++)
                {
                    GeoPoint2 a = loop[i];
                    GeoPoint2 b = loop[(i + 1) % loop.Count];
                    sides.Add((a, b, Math.Min(a.X, b.X), Math.Max(a.X, b.X)));
                }
            }

            var order = new int[sides.Count];

            for (int i = 0; i < order.Length; i++)
            {
                order[i] = i;
            }

            Array.Sort(order, (p, q) =>
            {
                int c = sides[p].Left.CompareTo(sides[q].Left);
                return c != 0 ? c : p.CompareTo(q);
            });
            var heights = new List<double>();

            for (int i = 0; i < order.Length; i++)
            {
                (GeoPoint2 a, GeoPoint2 b, double _, double right) = sides[order[i]];

                for (int j = i + 1; j < order.Length && sides[order[j]].Left < right - eps; j++)
                {
                    (GeoPoint2 c, GeoPoint2 d, double _, double _) = sides[order[j]];

                    if (Apart(a, b, c, d, eps) && Apart(c, d, a, b, eps))
                    {
                        double share = Away(c, d, a) / (Away(c, d, a) - Away(c, d, b));
                        heights.Add(a.Y + (b.Y - a.Y) * share);
                    }
                }
            }

            return heights;
        }

        // The signed distance of a point from the line of a side; nought for a side of no length.
        private static double Away(GeoPoint2 a, GeoPoint2 b, GeoPoint2 p)
        {
            double x = b.X - a.X;
            double y = b.Y - a.Y;
            double length = Math.Sqrt(x * x + y * y);
            return length > 0.0 ? (x * (p.Y - a.Y) - y * (p.X - a.X)) / length : 0.0;
        }

        // Whether the ends of c-d lie on the two sides of the line of a-b, each further than the tolerance from it.
        private static bool Apart(GeoPoint2 a, GeoPoint2 b, GeoPoint2 c, GeoPoint2 d, double eps)
        {
            double one = Away(a, b, c);
            double other = Away(a, b, d);
            return one > eps && other < -eps || one < -eps && other > eps;
        }

        /// <summary>Marks the edges that leave a corner where the area is pointed inwards: two edges that both go down, or both go up, from a corner the area wraps round.</summary>
        private static void MarkPointed(
            IReadOnlyList<GeoPoint2> loop,
            double orientation,
            double eps,
            List<Edge> made,
            List<double> tips,
            List<KeyValuePair<Edge, double>> breaks,
            bool hole
        )
        {
            int n = loop.Count;
            var notches = new List<(int Index, bool Down, List<Edge> Pair)>();

            for (int i = 0; i < n; i++)
            {
                GeoPoint2 before = loop[(i + n - 1) % n];
                GeoPoint2 corner = loop[i];
                GeoPoint2 after = loop[(i + 1) % n];
                bool down = before.Y < corner.Y - eps && after.Y < corner.Y - eps;
                bool up = before.Y > corner.Y + eps && after.Y > corner.Y + eps;

                if (!down && !up)
                {
                    continue;
                }

                double turn =
                    (corner.X - before.X) * (after.Y - corner.Y) - (corner.Y - before.Y) * (after.X - corner.X);

                if (turn * orientation >= 0.0)
                {
                    // A tip: a convex corner that both its edges leave the same way.
                    if (!hole)
                    {
                        tips.Add(corner.Y);
                    }

                    continue;
                }

                var pair = new List<Edge>();

                foreach (Edge edge in made)
                {
                    if (down ? Near(edge.Top, corner, eps) : Near(edge.Bottom, corner, eps))
                    {
                        pair.Add(edge);
                    }
                }

                if (pair.Count == 2)
                {
                    notches.Add((i, down, pair));
                }
            }

            foreach ((int index, bool down, List<Edge> pair) in notches)
            {
                GeoPoint2 before = loop[(index + n - 1) % n];
                GeoPoint2 corner = loop[index];
                double reach0 = down ? pair[0].Bottom.Y : pair[0].Top.Y;
                double reach1 = down ? pair[1].Bottom.Y : pair[1].Top.Y;
                bool even = Math.Abs(reach0 - reach1) <= eps;

                // Of two edges that reach as far, the corner of an outer loop with several such corners is pointed. Of two that do
                // not, or of a hole's, it depends on where the loop is walked from: if the edge on the right of the corner comes before
                // the one on its left, the corner is pointed and, where the edges reach differently far, the level at which the shorter
                // ends cuts the area beyond the longer one as well; if after, nothing is cut and both sides are drawn.
                double far = down ? Math.Max(reach0, reach1) : Math.Min(reach0, reach1);
                Edge left = pair[0].XAt(far) <= pair[1].XAt(far) ? pair[0] : pair[1];
                Edge right = left == pair[0] ? pair[1] : pair[0];

                if (!hole && notches.Count == 1 && EndsAtExtremes(loop, corner, pair, down, eps))
                {
                    // The one corner of an outer loop: as above, except that where the loop's first side (one that rises or falls)
                    // is one of the corner's two, the order is the other way: pointed if the side that comes in is on the left.
                    Edge incoming =
                        (down ? Near(pair[0].Bottom, before, eps) : Near(pair[0].Top, before, eps)) ? pair[0] : pair[1];
                    bool first = made.Count > 0 && (pair[0] == made[0] || pair[1] == made[0]);

                    if ((incoming == right) == first)
                    {
                        continue;
                    }
                }
                else if ((!even || hole) && right.Id > left.Id)
                {
                    continue;
                }

                foreach (Edge edge in pair)
                {
                    if (down)
                    {
                        edge.TopPointed = true;
                    }
                    else
                    {
                        edge.BottomPointed = true;
                    }
                }

                if (!even)
                {
                    Edge longer = (down ? reach0 < reach1 : reach0 > reach1) ? pair[0] : pair[1];
                    breaks.Add(new KeyValuePair<Edge, double>(longer, far));
                }
            }
        }

        /// <summary>Whether neither side of a corner runs on past its far end the way it runs from the corner: each ends at a corner of the loop that is a highest or lowest one.</summary>
        private static bool EndsAtExtremes(
            IReadOnlyList<GeoPoint2> loop,
            GeoPoint2 corner,
            List<Edge> pair,
            bool down,
            double eps
        )
        {
            foreach (Edge side in pair)
            {
                GeoPoint2 far = down ? side.Bottom : side.Top;

                for (int j = 0; j < loop.Count; j++)
                {
                    if (!Near(loop[j], far, eps))
                    {
                        continue;
                    }

                    foreach (
                        GeoPoint2 next in new[] { loop[(j + loop.Count - 1) % loop.Count], loop[(j + 1) % loop.Count] }
                    )
                    {
                        if (!Near(next, corner, eps) && (down ? next.Y < far.Y - eps : next.Y > far.Y + eps))
                        {
                            return false;
                        }
                    }
                }
            }

            return true;
        }

        private static bool Near(GeoPoint2 a, GeoPoint2 b, double eps) =>
            Math.Abs(a.X - b.X) <= eps && Math.Abs(a.Y - b.Y) <= eps;

        private static double SignedArea(IReadOnlyList<GeoPoint2> loop)
        {
            double area = 0.0;

            for (int i = 0; i < loop.Count; i++)
            {
                GeoPoint2 a = loop[i];
                GeoPoint2 b = loop[(i + 1) % loop.Count];
                area += a.X * b.Y - b.X * a.Y;
            }

            return area;
        }

        /// <summary>The trapezoid a span of two edges made from its top to a level; null where it has no area.</summary>
        private static Trapezoid Close(Open span, double bottom, double eps)
        {
            double top = span.Top;
            GeoPoint2 topLeft = Corner(span.Left, top, eps);
            GeoPoint2 topRight = Corner(span.Right, top, eps);
            GeoPoint2 bottomLeft = Corner(span.Left, bottom, eps);
            GeoPoint2 bottomRight = Corner(span.Right, bottom, eps);
            bool topPoint = Math.Abs(topLeft.X - topRight.X) <= eps;
            bool bottomPoint = Math.Abs(bottomLeft.X - bottomRight.X) <= eps;

            if (topPoint && bottomPoint)
            {
                return null;
            }

            return new Trapezoid(topLeft, topRight, bottomLeft, bottomRight, topPoint, bottomPoint)
            {
                Level = bottomPoint ? top : bottom,
                LeftPointed = IsPointed(span.Left, top, bottom, eps),
                RightPointed = IsPointed(span.Right, top, bottom, eps),
            };
        }

        /// <summary>Whether a side that runs along an edge from a level to another leaves out a pointed end of it.</summary>
        private static bool IsPointed(Edge edge, double top, double bottom, double eps)
        {
            if (Math.Abs(edge.Top.X - edge.Bottom.X) <= eps)
            {
                return false;
            }

            return (edge.TopPointed && Math.Abs(edge.Top.Y - top) <= eps)
                || (edge.BottomPointed && Math.Abs(edge.Bottom.Y - bottom) <= eps);
        }

        /// <summary>Where an edge stands at a level: the corner itself where the level is its end, so that no rounding comes in.</summary>
        private static GeoPoint2 Corner(Edge edge, double y, double eps)
        {
            if (Math.Abs(edge.Top.Y - y) <= eps)
            {
                return new GeoPoint2(edge.Top.X, y);
            }

            if (Math.Abs(edge.Bottom.Y - y) <= eps)
            {
                return new GeoPoint2(edge.Bottom.X, y);
            }

            return new GeoPoint2(edge.XAt(y), y);
        }

        /// <summary>
        /// AutoCAD's order: from the highest level down; at one level the triangles that stand on a point first, then those that
        /// hang from one, then the rest. Of each kind the rest run from the right to the left, the triangles from the left to the
        /// right. Every tie is broken by the corners.
        /// </summary>
        internal static int Compare(Trapezoid a, Trapezoid b)
        {
            int c = b.Level.CompareTo(a.Level);

            if (c != 0)
            {
                return c;
            }

            c = a.Class.CompareTo(b.Class);

            if (c != 0)
            {
                return c;
            }

            double middleA = a.TopLeft.X + a.TopRight.X + a.BottomLeft.X + a.BottomRight.X;
            double middleB = b.TopLeft.X + b.TopRight.X + b.BottomLeft.X + b.BottomRight.X;
            c = a.Class == 2 ? middleB.CompareTo(middleA) : middleA.CompareTo(middleB);

            if (c != 0)
            {
                return c;
            }

            c = b.TopLeft.Y.CompareTo(a.TopLeft.Y);
            return c != 0 ? c : a.BottomLeft.X.CompareTo(b.BottomLeft.X);
        }
    }
}
