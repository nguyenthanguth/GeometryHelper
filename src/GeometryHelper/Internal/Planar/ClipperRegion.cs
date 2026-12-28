using System;
using System.Collections.Generic;
using GeometryHelper;
using GeometryHelper.Clipper;
using GeometryHelper.Geometry;
using GeometryHelper.Internal.Planar;

namespace GeometryHelper.Core
{
    /// <summary>
    /// The bridge to Clipper2, which resolves regions for <see cref="Boolean2"/> and <see cref="Offset2"/>.
    /// <para>
    /// Everything crossing it is in a local frame: the caller moves its shapes so that one of their vertices
    /// sits at the origin, because Clipper2 rounds coordinates to a fixed number of decimal places and works on
    /// the integers that gives. Near the origin eight decimal places fit comfortably; a drawing hundreds of
    /// kilometres out would not, and would lose the digits that matter.
    /// </para>
    /// <para>
    /// A region handed to Clipper2 is a set of loops read under a fill rule; what comes back is cleaned up in
    /// three steps before the rest of the library sees it. A loop that touches itself at a vertex, as two pieces
    /// meeting at a point come back, is split there into simple loops. Every vertex then gets its full
    /// precision back: one that is an input vertex rounded is replaced by that vertex, and one where two input
    /// edges cross is replaced by their crossing computed in double precision, so rounding to the grid leaves
    /// no trace in the answer. Last, points closer than the point tolerance are merged, loops thinner than it
    /// are dropped, and the loops are grouped, every outer boundary with the holes directly inside it.
    /// </para>
    /// </summary>
    internal static class ClipperRegion
    {
        /// <summary>
        /// Chooses how many decimal places Clipper2 rounds to: eight, its finest, unless the drawing is so large
        /// that the integers would grow past 1e14, which leaves room for the products its tests form.
        /// </summary>
        public static int GetPrecision(double extent)
        {
            int precision = 8;
            double size = Math.Max(extent, 1.0);

            while (precision > 0 && size * Math.Pow(10.0, precision) > 1e14)
            {
                precision--;
            }

            return precision;
        }

        /// <summary>
        /// The distance below which a point lying off a straight run counts as lying on it, used to drop the
        /// points splitting leaves along straight edges: a hundredth of the point tolerance, but never finer
        /// than the grid Clipper2 rounds to.
        /// </summary>
        public static double GetStraightness(Tolerance tolerance, int precision)
        {
            return Math.Max(tolerance.EqualPoint * 1e-2, GetRounding(precision));
        }

        /// <summary>
        /// The distance within which a corner stands on a side as nearly as rounding can tell: four steps of the grid
        /// Clipper2 rounds to, 4E-8 for shapes up to a kilometre across.
        /// </summary>
        private static double GetRounding(int precision) => 4.0 * Math.Pow(10.0, -precision);

        /// <summary>
        /// Resolves a region given by loops under a fill rule and groups the result.
        /// </summary>
        public static List<LoopGroup> Resolve(
            IEnumerable<IReadOnlyList<GeoPoint2>> loops,
            Clipper.FillRule rule,
            int precision,
            Tolerance tolerance
        )
        {
            return Execute(ClipType.Union, loops, null, rule, precision, tolerance);
        }

        /// <summary>
        /// Resolves a region as <see cref="Resolve"/> does, but leaves a loop that comes back to itself whole: for a region
        /// that is only the next step's input, as an operand of a boolean or the material of an offset is, so that the step
        /// gets the very loops it always got.
        /// </summary>
        public static List<LoopGroup> ResolveAsGiven(
            IEnumerable<IReadOnlyList<GeoPoint2>> loops,
            Clipper.FillRule rule,
            int precision,
            Tolerance tolerance
        )
        {
            List<List<GeoPoint2>> traced = Trace(ClipType.Union, loops, null, rule, precision, tolerance);
            double straight = GetStraightness(tolerance, precision);
            double rounding = GetRounding(precision);
            List<List<GeoPoint2>> kept = new List<List<GeoPoint2>>(traced.Count);

            foreach (List<GeoPoint2> loop in traced)
            {
                if (!IsThin(loop, tolerance))
                {
                    kept.Add(loop);
                }
                else
                {
                    SplitAtTouches(loop, tolerance, straight, rounding, kept);
                }
            }

            return LoopTools.Group(kept);
        }

        /// <summary>
        /// Combines two regions, each given by loops, and groups the result. A loop of the answer that runs through itself
        /// within rounding is split there: a hole touching the outline at the middle of a side comes back as a hole, not
        /// folded into the boundary.
        /// </summary>
        public static List<LoopGroup> Execute(
            ClipType clipType,
            IEnumerable<IReadOnlyList<GeoPoint2>> subject,
            IEnumerable<IReadOnlyList<GeoPoint2>> clip,
            Clipper.FillRule rule,
            int precision,
            Tolerance tolerance
        )
        {
            List<List<GeoPoint2>> loops = Trace(clipType, subject, clip, rule, precision, tolerance);
            double straight = GetStraightness(tolerance, precision);
            double rounding = GetRounding(precision);
            List<List<GeoPoint2>> simple = new List<List<GeoPoint2>>(loops.Count);

            foreach (List<GeoPoint2> loop in loops)
            {
                SplitAtTouches(loop, tolerance, straight, rounding, simple);
            }

            return LoopTools.Group(simple);
        }

        // The cleaned loops of the combined region, as Clipper2 runs them, the thin ones still among them: a sliver can be all
        // that joins a part with area to it, and is left out only once the loop is split.
        private static List<List<GeoPoint2>> Trace(
            ClipType clipType,
            IEnumerable<IReadOnlyList<GeoPoint2>> subject,
            IEnumerable<IReadOnlyList<GeoPoint2>> clip,
            Clipper.FillRule rule,
            int precision,
            Tolerance tolerance
        )
        {
            List<IReadOnlyList<GeoPoint2>> inputs = new List<IReadOnlyList<GeoPoint2>>(subject);
            ClipperD clipper = new ClipperD(precision);
            clipper.AddSubject(ToPaths(inputs));

            if (clip != null)
            {
                List<IReadOnlyList<GeoPoint2>> clipLoops = new List<IReadOnlyList<GeoPoint2>>(clip);
                clipper.AddClip(ToPaths(clipLoops));
                inputs.AddRange(clipLoops);
            }

            PathsD solution = Run(clipper, clipType, rule);

            ExactPoints exact = new ExactPoints(inputs, precision);
            double straight = GetStraightness(tolerance, precision);
            List<List<GeoPoint2>> loops = new List<List<GeoPoint2>>();

            foreach (PathD path in solution)
            {
                foreach (List<GeoPoint2> piece in SplitAtRepeats(Points(path)))
                {
                    List<GeoPoint2> cleaned = LoopTools.Clean(exact.Restore(piece), tolerance.EqualPoint, straight);

                    if (cleaned != null)
                    {
                        loops.Add(cleaned);
                    }
                }
            }

            return loops;
        }

        /// <summary>
        /// Combines two regions as <see cref="Execute"/> does, but hands the loops back as Clipper2 gives them once their
        /// vertices have their full precision back: a loop running through a vertex twice is split there, and the loops are
        /// grouped, but nothing is merged within a tolerance and no thin loop left out. Pieces cut from one region side by
        /// side then keep the very points where they meet, as a mesh of them needs; only a point repeated in a row, a point
        /// standing on a straight run within rounding, and a loop enclosing nothing at all go.
        /// </summary>
        public static List<LoopGroup> ExecuteExact(
            ClipType clipType,
            IEnumerable<IReadOnlyList<GeoPoint2>> subject,
            IEnumerable<IReadOnlyList<GeoPoint2>> clip,
            Clipper.FillRule rule,
            int precision
        )
        {
            List<IReadOnlyList<GeoPoint2>> inputs = new List<IReadOnlyList<GeoPoint2>>(subject);
            ClipperD clipper = new ClipperD(precision) { PreserveCollinear = false };
            clipper.AddSubject(ToPaths(inputs));

            List<IReadOnlyList<GeoPoint2>> clipLoops = new List<IReadOnlyList<GeoPoint2>>(clip);
            clipper.AddClip(ToPaths(clipLoops));
            inputs.AddRange(clipLoops);

            PathsD solution = Run(clipper, clipType, rule);

            // Clipper2 crosses two long edges in its integers a few steps of its grid off where they cross: a cell's side
            // and an edge running a metre past it were crossed four steps off, and the cell beside it, whose crossing was
            // restored, then met it at a point of its own. Every crossing is restored from further off here, so that
            // pieces side by side come back with the same one.
            ExactPoints exact = new ExactPoints(inputs, precision, 16.0);
            List<List<GeoPoint2>> loops = new List<List<GeoPoint2>>();

            foreach (PathD path in solution)
            {
                foreach (List<GeoPoint2> piece in SplitAtRepeats(Points(path)))
                {
                    List<GeoPoint2> restored = exact.Restore(piece);
                    List<GeoPoint2> kept = new List<GeoPoint2>(restored.Count);

                    foreach (GeoPoint2 point in restored)
                    {
                        if (kept.Count == 0 || !kept[kept.Count - 1].Equals(point))
                        {
                            kept.Add(point);
                        }
                    }

                    while (kept.Count > 1 && kept[kept.Count - 1].Equals(kept[0]))
                    {
                        kept.RemoveAt(kept.Count - 1);
                    }

                    DropStraight(kept, 16.0 * Math.Pow(10.0, -precision));

                    if (kept.Count >= 3 && LoopTools.SignedArea(kept) != 0.0)
                    {
                        loops.Add(kept);
                    }
                }
            }

            return LoopTools.Group(loops);
        }

        /// <summary>
        /// Drops the points of a loop that stand on the line between their neighbours, within a distance.
        /// </summary>
        /// <remarks>
        /// Where edges of the two regions run along each other, Clipper2 can split the edge across from where they end, and
        /// hand the split back as a point of its own, rounded to its grid: a cell laid along the side of a rectangle came
        /// back with a corner halfway along its other side. Such a point is no crossing and no input vertex, so nothing
        /// gives it its digits back, and the pieces either side of that side would meet at it only in part. A point the
        /// pieces beside need is put back on the side by the mesh that joins them.
        /// </remarks>
        private static void DropStraight(List<GeoPoint2> loop, double within)
        {
            bool dropped = true;

            while (dropped && loop.Count > 3)
            {
                dropped = false;

                for (int i = 0; i < loop.Count && loop.Count > 3; i++)
                {
                    GeoPoint2 previous = loop[(i + loop.Count - 1) % loop.Count];
                    GeoPoint2 point = loop[i];
                    GeoPoint2 next = loop[(i + 1) % loop.Count];
                    double dx = next.X - previous.X;
                    double dy = next.Y - previous.Y;
                    double length = Math.Sqrt(dx * dx + dy * dy);

                    if (!(length > 0.0))
                    {
                        continue;
                    }

                    // On the chord between its neighbours, and between them along it rather than past either.
                    double off = Math.Abs((point.X - previous.X) * dy - (point.Y - previous.Y) * dx) / length;
                    double along = ((point.X - previous.X) * dx + (point.Y - previous.Y) * dy) / (length * length);

                    if (off <= within && along > 0.0 && along < 1.0)
                    {
                        loop.RemoveAt(i);
                        dropped = true;
                        i--;
                    }
                }
            }
        }

        /// <summary>
        /// Resolves loops under a fill rule and returns every boundary loop of the result, flat, with collinear
        /// points kept, so that each edge still lies along the input edge it came from. The vertices get their
        /// full precision back, but nothing is merged or dropped.
        /// </summary>
        public static List<List<GeoPoint2>> ResolveOutline(
            IEnumerable<IReadOnlyList<GeoPoint2>> loops,
            Clipper.FillRule rule,
            int precision
        )
        {
            List<IReadOnlyList<GeoPoint2>> inputs = new List<IReadOnlyList<GeoPoint2>>(loops);
            ClipperD clipper = new ClipperD(precision) { PreserveCollinear = true };
            clipper.AddSubject(ToPaths(inputs));

            PathsD solution = Run(clipper, ClipType.Union, rule);

            ExactPoints exact = new ExactPoints(inputs, precision);
            List<List<GeoPoint2>> result = new List<List<GeoPoint2>>(solution.Count);

            foreach (PathD path in solution)
            {
                result.Add(exact.Restore(Points(path)));
            }

            return result;
        }

        /// <summary>
        /// Runs the clipper and gives the closed paths of its answer. A sweep that fails, which no case tried has made it
        /// do, gives none, and a warning says so, rather than the part built before it failed passing for the region.
        /// </summary>
        public static PathsD Run(ClipperD clipper, ClipType clipType, Clipper.FillRule rule)
        {
            PathsD solution = new PathsD();

            if (!clipper.Execute(clipType, rule, solution))
            {
                solution.Clear();
                GeometryHelperLog.Warn(
                    $"Planar region: Clipper2 failed to resolve a {clipType} under the {rule} fill rule, so it is left empty."
                );
            }

            return solution;
        }

        #region Regions of the library's shapes

        /// <summary>
        /// The loops of a polygon's region, read under the even-odd rule as <see cref="Containment2"/> reads it,
        /// resolved into boundary loops with the region on their left.
        /// </summary>
        public static List<List<GeoPoint2>> RegionOf(
            GeoPolygon2 polygon,
            GeoPoint2 origin,
            int precision,
            Tolerance tolerance
        )
        {
            return Flatten(
                ResolveAsGiven(
                    new[] { ToLocal(polygon.Vertices, origin) },
                    Clipper.FillRule.EvenOdd,
                    precision,
                    tolerance
                )
            );
        }

        /// <summary>
        /// The loops of a face's region: inside its boundary and outside every hole, each read under the
        /// even-odd rule. The boundary's loops keep their winding and the holes' loops are reversed, so under the
        /// positive rule a point counts once for the boundary and loses one for every hole it lies in.
        /// </summary>
        public static List<List<GeoPoint2>> RegionOf(
            GeoFace2 face,
            GeoPoint2 origin,
            int precision,
            Tolerance tolerance
        )
        {
            List<List<GeoPoint2>> loops = RegionOf(face.Boundary, origin, precision, tolerance);

            foreach (GeoPolygon2 hole in face.Holes)
            {
                foreach (List<GeoPoint2> loop in RegionOf(hole, origin, precision, tolerance))
                {
                    loop.Reverse();
                    loops.Add(loop);
                }
            }

            return loops;
        }

        /// <summary>
        /// Every loop of a grouped region, outer boundaries and holes alike.
        /// </summary>
        public static List<List<GeoPoint2>> Flatten(List<LoopGroup> groups)
        {
            List<List<GeoPoint2>> loops = new List<List<GeoPoint2>>();

            foreach (LoopGroup group in groups)
            {
                loops.Add(group.Outer);
                loops.AddRange(group.Holes);
            }

            return loops;
        }

        #endregion

        #region Conversion

        public static List<GeoPoint2> ToLocal(IReadOnlyList<GeoPoint2> points, GeoPoint2 origin)
        {
            List<GeoPoint2> local = new List<GeoPoint2>(points.Count);

            foreach (GeoPoint2 point in points)
            {
                local.Add(new GeoPoint2(point.X - origin.X, point.Y - origin.Y));
            }

            return local;
        }

        /// <summary>
        /// Builds a polygon from a cleaned loop, reversed when asked. The loop has already been cleaned against
        /// the caller's tolerance, so the validated constructor is used rather than filtering again against the
        /// global one.
        /// </summary>
        public static GeoPolygon2 ToPolygon(IReadOnlyList<GeoPoint2> loop, GeoPoint2 origin, bool reverse)
        {
            GeoPoint2[] points = new GeoPoint2[loop.Count];

            for (int i = 0; i < loop.Count; i++)
            {
                GeoPoint2 local = reverse ? loop[loop.Count - 1 - i] : loop[i];
                points[i] = new GeoPoint2(local.X + origin.X, local.Y + origin.Y);
            }

            return new GeoPolygon2(points, points.Length);
        }

        /// <summary>
        /// Builds faces from grouped loops: the outer boundaries counter-clockwise and the holes clockwise, or
        /// all reversed when asked.
        /// </summary>
        public static GeoFace2[] ToFaces(List<LoopGroup> groups, GeoPoint2 origin, bool reverse)
        {
            GeoFace2[] faces = new GeoFace2[groups.Count];

            for (int i = 0; i < groups.Count; i++)
            {
                GeoPolygon2[] holes = new GeoPolygon2[groups[i].Holes.Count];

                for (int h = 0; h < holes.Length; h++)
                {
                    holes[h] = ToPolygon(groups[i].Holes[h], origin, reverse);
                }

                faces[i] = new GeoFace2(ToPolygon(groups[i].Outer, origin, reverse), holes);
            }

            return faces;
        }

        /// <summary>
        /// The largest absolute coordinate of a set of loops, which sets how finely Clipper2 can round them.
        /// </summary>
        public static double Extent(IEnumerable<IReadOnlyList<GeoPoint2>> loops)
        {
            double extent = 0.0;

            foreach (IReadOnlyList<GeoPoint2> loop in loops)
            {
                foreach (GeoPoint2 point in loop)
                {
                    extent = Math.Max(extent, Math.Max(Math.Abs(point.X), Math.Abs(point.Y)));
                }
            }

            return extent;
        }

        /// <summary>
        /// The largest absolute coordinate of some points measured from an origin.
        /// </summary>
        public static double Extent(IEnumerable<GeoPoint2> points, GeoPoint2 origin)
        {
            double extent = 0.0;

            foreach (GeoPoint2 point in points)
            {
                extent = Math.Max(extent, Math.Max(Math.Abs(point.X - origin.X), Math.Abs(point.Y - origin.Y)));
            }

            return extent;
        }

        private static PathsD ToPaths(IEnumerable<IReadOnlyList<GeoPoint2>> loops)
        {
            PathsD paths = new PathsD();

            foreach (IReadOnlyList<GeoPoint2> loop in loops)
            {
                PathD path = new PathD(loop.Count);

                foreach (GeoPoint2 point in loop)
                {
                    path.Add(new PointD(point.X, point.Y));
                }

                paths.Add(path);
            }

            return paths;
        }

        #endregion

        #region Clean-up

        private static List<GeoPoint2> Points(PathD path)
        {
            List<GeoPoint2> points = new List<GeoPoint2>(path.Count);

            foreach (PointD point in path)
            {
                points.Add(new GeoPoint2(point.x, point.y));
            }

            return points;
        }

        // How many times over a piece of a split loop is looked at again.
        private const int MostSplits = 8;

        // How many times the point tolerance a part must be wide to be taken back from a loop left out as a whole, and how
        // much more than that loop held all such parts together may hold.
        private const double RecoveredWidth = 5.0;
        private const double MostRecovered = 1.01;

        /// <summary>
        /// Adds a cleaned loop to the answer, or its simple pieces where it runs through itself: a vertex standing on a side
        /// of its own loop, or on another of its vertices that is not beside it, within rounding.
        /// </summary>
        /// <remarks>
        /// Clipper2 splits no edge where a vertex only comes near it, so a hole touching its outline at the middle of a side
        /// came back as one loop going round both. That vertex is put into the side, and the loop is split at the vertex it
        /// then has twice. No area changes: a vertex further off the side than rounding leaves the loop as it is, since
        /// bending the side to it would add or take up to half the side times the distance, and cutting across the gap
        /// instead would leave both pieces a side shorter than the tolerance, neither of them simple. So does a split that
        /// would cut off a part narrower than the point tolerance, unless it is no wider than rounding. A loop narrower than
        /// the tolerance as a whole is left out, so there the places are looked for within the tolerance, and a part joined to
        /// a sliver is kept if it is five times the tolerance wide, twice its area over its outline: a tab 0.3 by 0.3 is, a
        /// strip 0.0012 wide is not. Nothing is kept where the parts would hold more than the loop did, as the two sides of a
        /// sliver ring closed by the split would: a ring 0.0008 wide round a square of 100 would come back as the square.
        /// </remarks>
        private static void SplitAtTouches(
            List<GeoPoint2> loop,
            Tolerance tolerance,
            double straight,
            double rounding,
            List<List<GeoPoint2>> into
        )
        {
            bool thin = IsThin(loop, tolerance);
            double within = thin ? tolerance.EqualPoint : rounding;

            if (!thin)
            {
                straight = rounding;
            }

            List<GeoPoint2> joined = Joined(loop, within);

            if (joined == null)
            {
                if (!thin)
                {
                    into.Add(loop);
                }

                return;
            }

            List<List<GeoPoint2>> pieces = new List<List<GeoPoint2>>();
            Split(joined, within, straight, pieces, MostSplits);
            int kept = into.Count;

            if (thin)
            {
                double found = 0.0;

                foreach (List<GeoPoint2> piece in pieces)
                {
                    if (!IsThin(piece, RecoveredWidth * tolerance.EqualPoint))
                    {
                        into.Add(piece);
                        found += Math.Abs(LoopTools.SignedArea(piece));
                    }
                }

                if (found > MostRecovered * Math.Abs(LoopTools.SignedArea(loop)))
                {
                    into.RemoveRange(kept, into.Count - kept);
                }

                return;
            }

            foreach (List<GeoPoint2> piece in pieces)
            {
                if (!IsThin(piece, tolerance))
                {
                    into.Add(piece);
                }
                else if (!IsThin(piece, rounding))
                {
                    into.RemoveRange(kept, into.Count - kept);
                    into.Add(loop);
                    return;
                }
            }
        }

        // The cleaned pieces of a loop with its touching places written into it, the thin ones among them.
        private static void Split(
            List<GeoPoint2> joined,
            double within,
            double straight,
            List<List<GeoPoint2>> into,
            int left
        )
        {
            foreach (List<GeoPoint2> piece in SplitAtRepeats(joined))
            {
                List<GeoPoint2> cleaned = LoopTools.Clean(piece, within, straight);

                // Leaving out a point on a straight run can bring two points within the merging distance. Where a loop
                // left out as a whole is looked through, they are merged too.
                while (within > straight && cleaned != null)
                {
                    List<GeoPoint2> merged = LoopTools.Clean(cleaned, within, straight);

                    if (merged != null && merged.Count == cleaned.Count)
                    {
                        break;
                    }

                    cleaned = merged;
                }

                if (cleaned == null)
                {
                    continue;
                }

                // A piece cleaned again can come near itself where it did not before.
                List<GeoPoint2> again = left > 0 ? Joined(cleaned, within) : null;

                if (again == null)
                {
                    into.Add(cleaned);
                }
                else
                {
                    Split(again, within, straight, into, left - 1);
                }
            }
        }

        // Loops of no more vertices than this are tried side against vertex without sorting them first.
        private const int FewVertices = 24;

        /// <summary>
        /// The loop with every place it touches itself written into it as a vertex it runs through twice, or null where it
        /// touches itself nowhere.
        /// </summary>
        private static List<GeoPoint2> Joined(List<GeoPoint2> loop, double within)
        {
            int count = loop.Count;

            // A triangle that comes back to itself is thinner than the tolerance.
            if (count < 4)
            {
                return null;
            }

            List<(int Side, double Share, int Vertex)> on = null;
            List<(int First, int Second)> same = null;

            if (count <= FewVertices)
            {
                // A vertex further from the line of a side than the distance is left after one product, before anything else is
                // asked: every loop of every boolean comes through here, and next to none touches itself.
                GeoPoint2[] corners = loop.ToArray();
                double reach = within * within;

                for (int side = 0; side < count; side++)
                {
                    int end = side + 1 == count ? 0 : side + 1;
                    double fromX = corners[side].X,
                        fromY = corners[side].Y;
                    double dx = corners[end].X - fromX,
                        dy = corners[end].Y - fromY;
                    double widest = reach * (dx * dx + dy * dy);

                    for (int vertex = 0; vertex < count; vertex++)
                    {
                        double off = (corners[vertex].X - fromX) * dy - (corners[vertex].Y - fromY) * dx;

                        if (off * off <= widest && vertex != side && vertex != end)
                        {
                            Touch(loop, side, vertex, within, ref on, ref same);
                        }
                    }
                }
            }
            else
            {
                Sweep(loop, within, ref on, ref same);
            }

            if (on == null && same == null)
            {
                return null;
            }

            GeoPoint2[] points = loop.ToArray();

            if (same != null)
            {
                same.Sort();

                foreach ((int first, int second) in same)
                {
                    points[second] = points[first];
                }
            }

            on?.Sort();
            List<GeoPoint2> joined = new List<GeoPoint2>(count + (on?.Count ?? 0));
            int next = 0;

            for (int side = 0; side < count; side++)
            {
                joined.Add(points[side]);

                for (; on != null && next < on.Count && on[next].Side == side; next++)
                {
                    joined.Add(points[on[next].Vertex]);
                }
            }

            return joined;
        }

        // Tries the vertices against the sides that reach them along the axis on which the fewest are to be tried.
        private static void Sweep(
            List<GeoPoint2> loop,
            double within,
            ref List<(int Side, double Share, int Vertex)> on,
            ref List<(int First, int Second)> same
        )
        {
            int count = loop.Count;
            Reach reach = Filed(loop, 0, within);

            // Along the other axis only where this one has more than a few to try at each side.
            if (reach.Tried > 8L * count)
            {
                reach = Fewer(reach, Filed(loop, 1, within));
            }

            // Vertices crowded into a few of the slots along both axes, a small detail and a point far off, are sorted after all.
            if (reach.Tried > 32L * count)
            {
                reach = Fewer(Sorted(loop, 0, within), Sorted(loop, 1, within));
            }

            GeoPoint2[] corners = loop.ToArray();
            int[] order = reach.Order;

            for (int side = 0; side < count; side++)
            {
                GeoPoint2 from = corners[side];
                GeoPoint2 to = corners[side + 1 == count ? 0 : side + 1];
                double dx = to.X - from.X,
                    dy = to.Y - from.Y;
                double widest = within * within * (dx * dx + dy * dy);

                // Most that reach the side along the axis are far from its line, and left after one product.
                for (int k = reach.From[side], past = reach.Past[side]; k < past; k++)
                {
                    int vertex = order[k];
                    double off = (corners[vertex].X - from.X) * dy - (corners[vertex].Y - from.Y) * dx;

                    if (off * off <= widest)
                    {
                        Touch(loop, side, vertex, within, ref on, ref same);
                    }
                }
            }
        }

        // The vertices in an order along an axis, and for each side the stretch of that order holding every vertex it reaches.
        private sealed class Reach
        {
            public Reach(int count)
            {
                Order = new int[count];
                From = new int[count];
                Past = new int[count];
            }

            public int[] Order { get; }

            public int[] From { get; }

            public int[] Past { get; }

            public long Tried { get; set; }
        }

        private static Reach Fewer(Reach first, Reach second) => second.Tried < first.Tried ? second : first;

        // The vertices filed into as many slots along the axis as there are of them, which orders them well enough without a
        // sort, at a cost that grows with their number alone.
        private static Reach Filed(List<GeoPoint2> loop, int axis, double within)
        {
            int count = loop.Count;
            double[] keys = new double[count];
            double low = double.MaxValue,
                high = double.MinValue;

            for (int i = 0; i < count; i++)
            {
                double key = axis == 0 ? loop[i].X : loop[i].Y;
                keys[i] = key;
                low = key < low ? key : low;
                high = key > high ? key : high;
            }

            double scale = high > low ? count / (high - low) : 0.0;
            int[] starts = new int[count + 1];
            int[] slots = new int[count];

            for (int i = 0; i < count; i++)
            {
                slots[i] = Slot(keys[i], low, scale, count);
                starts[slots[i]]++;
            }

            for (int slot = 0, sum = 0; slot <= count; slot++)
            {
                sum += starts[slot];
                starts[slot] = sum;
            }

            Reach reach = new Reach(count);

            for (int i = count - 1; i >= 0; i--)
            {
                reach.Order[--starts[slots[i]]] = i;
            }

            for (int side = 0; side < count; side++)
            {
                double from = keys[side];
                double to = keys[side + 1 == count ? 0 : side + 1];
                reach.From[side] = starts[Slot((from < to ? from : to) - within, low, scale, count)];
                reach.Past[side] = starts[Slot((from < to ? to : from) + within, low, scale, count) + 1];
                reach.Tried += reach.Past[side] - reach.From[side];
            }

            return reach;
        }

        private static int Slot(double key, double low, double scale, int count)
        {
            double slot = (key - low) * scale;
            return slot >= count - 1 ? count - 1
                : slot > 0.0 ? (int)slot
                : 0;
        }

        // The vertices sorted along the axis.
        private static Reach Sorted(List<GeoPoint2> loop, int axis, double within)
        {
            int count = loop.Count;
            double[] keys = new double[count];
            Reach reach = new Reach(count);

            for (int i = 0; i < count; i++)
            {
                keys[i] = axis == 0 ? loop[i].X : loop[i].Y;
                reach.Order[i] = i;
            }

            Array.Sort(keys, reach.Order);

            for (int side = 0; side < count; side++)
            {
                double from = axis == 0 ? loop[side].X : loop[side].Y;
                double to = axis == 0 ? loop[(side + 1) % count].X : loop[(side + 1) % count].Y;
                reach.From[side] = FirstFrom(keys, Math.Min(from, to) - within);
                reach.Past[side] = FirstPast(keys, Math.Max(from, to) + within);
                reach.Tried += reach.Past[side] - reach.From[side];
            }

            return reach;
        }

        // The first of the sorted keys no lower than a value, or their number.
        private static int FirstFrom(double[] keys, double value)
        {
            int below = 0,
                above = keys.Length;

            while (below < above)
            {
                int middle = (below + above) >> 1;

                if (keys[middle] < value)
                {
                    below = middle + 1;
                }
                else
                {
                    above = middle;
                }
            }

            return below;
        }

        // The first of the sorted keys higher than a value, or their number.
        private static int FirstPast(double[] keys, double value)
        {
            int below = 0,
                above = keys.Length;

            while (below < above)
            {
                int middle = (below + above) >> 1;

                if (keys[middle] <= value)
                {
                    below = middle + 1;
                }
                else
                {
                    above = middle;
                }
            }

            return below;
        }

        // Notes where a vertex stands on a side it does not end, or on the start of one that is not beside it.
        private static void Touch(
            List<GeoPoint2> loop,
            int side,
            int vertex,
            double within,
            ref List<(int Side, double Share, int Vertex)> on,
            ref List<(int First, int Second)> same
        )
        {
            int count = loop.Count;
            int end = side + 1 == count ? 0 : side + 1;

            if (vertex == side || vertex == end)
            {
                return;
            }

            GeoPoint2 a = loop[side];
            GeoPoint2 b = loop[end];
            GeoPoint2 p = loop[vertex];

            if (
                p.X < Math.Min(a.X, b.X) - within
                || p.X > Math.Max(a.X, b.X) + within
                || p.Y < Math.Min(a.Y, b.Y) - within
                || p.Y > Math.Max(a.Y, b.Y) + within
            )
            {
                return;
            }

            double reach = within * within;

            if (p.DistanceSquaredTo(a) <= reach)
            {
                if ((vertex + 1) % count != side)
                {
                    (same ??= new List<(int, int)>()).Add((Math.Min(side, vertex), Math.Max(side, vertex)));
                }

                return;
            }

            if (p.DistanceSquaredTo(b) <= reach)
            {
                return;
            }

            double dx = b.X - a.X;
            double dy = b.Y - a.Y;
            double wx = p.X - a.X;
            double wy = p.Y - a.Y;
            double length = dx * dx + dy * dy;
            double along = wx * dx + wy * dy;
            double off = wx * dy - wy * dx;

            if (along > 0.0 && along < length && off * off <= reach * length)
            {
                (on ??= new List<(int, double, int)>()).Add((side, along / length, vertex));
            }
        }

        /// <summary>
        /// Splits a loop that runs through the same vertex more than once into simple loops, one per lobe. Two
        /// pieces touching at a point come back from Clipper2 as one such loop.
        /// </summary>
        private static List<List<GeoPoint2>> SplitAtRepeats(List<GeoPoint2> path)
        {
            List<List<GeoPoint2>> pieces = new List<List<GeoPoint2>>();
            List<GeoPoint2> stack = new List<GeoPoint2>(path.Count);
            Dictionary<(double, double), int> seen = new Dictionary<(double, double), int>();

            foreach (GeoPoint2 current in path)
            {
                if (seen.TryGetValue((current.X, current.Y), out int at))
                {
                    // Everything since the first visit closes a lobe here.
                    pieces.Add(stack.GetRange(at, stack.Count - at));

                    for (int k = at + 1; k < stack.Count; k++)
                    {
                        seen.Remove((stack[k].X, stack[k].Y));
                    }

                    stack.RemoveRange(at + 1, stack.Count - at - 1);
                }
                else
                {
                    seen.Add((current.X, current.Y), stack.Count);
                    stack.Add(current);
                }
            }

            pieces.Add(stack);
            pieces.RemoveAll(piece => piece.Count < 3);
            return pieces;
        }

        /// <summary>
        /// Whether a cleaned loop is narrower than the point tolerance: area over perimeter is half the width of a thin loop,
        /// and one narrower than that is a seam left where two edges almost met, not a shape.
        /// </summary>
        private static bool IsThin(List<GeoPoint2> loop, Tolerance tolerance) => IsThin(loop, tolerance.EqualPoint);

        private static bool IsThin(List<GeoPoint2> loop, double width) =>
            Math.Abs(LoopTools.SignedArea(loop)) <= 0.5 * width * LoopTools.Perimeter(loop);

        /// <summary>
        /// The input vertices and edges, used to give the vertices Clipper2 returns the digits its rounding took
        /// off.
        /// </summary>
        /// <remarks>
        /// A crossing was restored from the edges filed under the cell of a grid 64 cells across the drawing that the
        /// point falls in, each edge filed under every cell of its box. On a long shape those cells grew long with it,
        /// and every point looked through thousands of edges: a comb of 40 000 teeth took 4.4 seconds to offset by a
        /// half, where Clipper2 itself took a third of one. The edges are found in cells sized and shaped by them now, each
        /// filed under the cells along it rather than the whole of its box, and still kept only where they lie in the
        /// point's cell of the 64 and within reach of it, in the order they were added; and each input vertex is filed
        /// once, under its own cell, rather than under every cell a grid step from it. The same points are restored to
        /// the bit, and the comb is offset in 0.8 seconds.
        /// </remarks>
        private sealed class ExactPoints
        {
            private const int CellsAcross = 64;

            /// <summary>How many fine cells the edges are filed under, an edge on the whole, at most, beyond a few each.</summary>
            private const int CellsAnEdge = 16;

            /// <summary>
            /// Up to this many edges none is filed: a point asks each in turn whether it would have been filed under the point's
            /// cell, by the same sums, which costs less than filing them.
            /// </summary>
            private const int FewEdges = 64;

            private readonly double _grid;
            private readonly double _steps;
            private readonly double _cell;

            // Each input vertex once, under the cell of four grid steps it falls in: the last filed there, and before each the
            // one filed there before it.
            private readonly Dictionary<(long, long), int> _vertexCells = new Dictionary<(long, long), int>();
            private readonly List<GeoPoint2> _vertices = new List<GeoPoint2>();
            private readonly List<int> _filedBefore = new List<int>();
            private readonly List<int> _nearby = new List<int>();
            private readonly List<GeoPoint2> _from = new List<GeoPoint2>();
            private readonly List<GeoPoint2> _to = new List<GeoPoint2>();

            // The cells of the 64 each edge was filed under, four numbers an edge: first and last across, then up.
            private readonly List<long> _wide = new List<long>();

            // The finer cells edges are looked up in: their width and height, the corner of the drawing's box they are counted
            // from, and how many the box spans.
            private readonly Dictionary<long, List<int>> _fine = new Dictionary<long, List<int>>(PackedKeys.Instance);
            private readonly double _fineX;
            private readonly double _fineY;
            private readonly double _minX;
            private readonly double _minY;
            private readonly long _columns;
            private readonly long _rows;
            private readonly bool _fileEdges;

            /// <param name="loops">The loops handed to Clipper2.</param>
            /// <param name="precision">The decimal places it rounded to.</param>
            /// <param name="steps">
            /// How many steps of its grid a crossing it computed may stand off the crossing of the two edges it came from.
            /// </param>
            public ExactPoints(IEnumerable<IReadOnlyList<GeoPoint2>> loops, int precision, double steps = 4.0)
            {
                _grid = Math.Pow(10.0, -precision);
                _steps = steps;
                double extent = Extent(loops);
                _cell = Math.Max(extent * 2.0 / CellsAcross, _grid * 16.0);

                // Fine cells holding a few edges each: as many cells as edges where the drawing has an area, along its length
                // where it has none, each as much wider than tall as the edges run further across than up on the whole, so
                // that an edge is filed under few of them. An edge is filed under every cell along it, so the cells are no
                // finer than lets the edges fill sixteen of them an edge on the whole, and never coarser than the 64: 16 000
                // strips 100 000 long and 1 wide, side by side, filed under square cells as many as the edges, were filed 600
                // million times and took 4 GB.
                double minX = double.PositiveInfinity,
                    minY = double.PositiveInfinity;
                double maxX = double.NegativeInfinity,
                    maxY = double.NegativeInfinity;
                double acrossX = 0.0,
                    acrossY = 0.0;
                long count = 0;

                foreach (IReadOnlyList<GeoPoint2> loop in loops)
                {
                    for (int i = 0; i < loop.Count; i++)
                    {
                        GeoPoint2 point = loop[i];
                        GeoPoint2 next = loop[(i + 1) % loop.Count];
                        double dx = Math.Abs(next.X - point.X),
                            dy = Math.Abs(next.Y - point.Y);
                        minX = Math.Min(minX, point.X);
                        minY = Math.Min(minY, point.Y);
                        maxX = Math.Max(maxX, point.X);
                        maxY = Math.Max(maxY, point.Y);
                        count++;

                        if (dx < double.PositiveInfinity && dy < double.PositiveInfinity)
                        {
                            acrossX += dx;
                            acrossY += dy;
                        }
                    }
                }

                double width = count > 0 ? maxX - minX : 0.0;
                double height = count > 0 ? maxY - minY : 0.0;
                double edges = Math.Max(count, 1);
                double fineX,
                    fineY;

                if (width > 0.0 && height > 0.0 && acrossX > 0.0 && acrossY > 0.0)
                {
                    fineX = Math.Sqrt(width * height / edges * acrossX / acrossY);
                    fineY = Math.Sqrt(width * height / edges * acrossY / acrossX);
                }
                else
                {
                    fineX = fineY = Math.Max(width, height) / edges;
                }

                fineX = Math.Max(Math.Max(fineX, width / (CellsAnEdge * edges)), _grid * 16.0);
                fineY = Math.Max(Math.Max(fineY, height / (CellsAnEdge * edges)), _grid * 16.0);
                double filed = acrossX / fineX + acrossY / fineY;

                if (filed > CellsAnEdge * edges)
                {
                    fineX *= filed / (CellsAnEdge * edges);
                    fineY *= filed / (CellsAnEdge * edges);
                }

                _fineX = Math.Min(_cell, fineX);
                _fineY = Math.Min(_cell, fineY);
                _minX = count > 0 ? minX : 0.0;
                _minY = count > 0 ? minY : 0.0;
                _columns = (long)(width / _fineX) + 4;
                _rows = (long)(height / _fineY) + 4;

                // Cutting the twelve blind holes of a plate made 45 000 sets of loops of a few edges each, whose edges were filed
                // under 6.4 million lists made and thrown away: 0.9 GB of the 1.4 GB the cut took.
                _fileEdges = count > FewEdges;

                foreach (IReadOnlyList<GeoPoint2> loop in loops)
                {
                    for (int i = 0; i < loop.Count; i++)
                    {
                        GeoPoint2 a = loop[i];
                        GeoPoint2 b = loop[(i + 1) % loop.Count];
                        AddVertex(a);

                        if (a.DistanceSquaredTo(b) > 0.0)
                        {
                            AddEdge(a, b);
                        }
                    }
                }
            }

            public List<GeoPoint2> Restore(List<GeoPoint2> loop)
            {
                List<GeoPoint2> restored = new List<GeoPoint2>(loop.Count);

                foreach (GeoPoint2 point in loop)
                {
                    restored.Add(Restore(point));
                }

                return restored;
            }

            /// <summary>
            /// The exact point a rounded one stands for: the input vertex it was rounded from, the crossing of two
            /// input edges it was computed from, or the point itself when it is neither.
            /// </summary>
            public GeoPoint2 Restore(GeoPoint2 rounded)
            {
                // Rounding moves each coordinate by at most half a grid step, so a rounded input vertex lies
                // within a step of where it came from.
                double reachSquared = _grid * _grid;

                if (Nearby(Key(rounded)))
                {
                    bool found = false;
                    GeoPoint2 best = rounded;
                    double bestDistance = double.MaxValue;

                    foreach (int v in _nearby)
                    {
                        GeoPoint2 vertex = _vertices[v];
                        double distance = vertex.DistanceSquaredTo(rounded);

                        if (distance <= reachSquared && distance < bestDistance)
                        {
                            best = vertex;
                            bestDistance = distance;
                            found = true;
                        }
                    }

                    if (found)
                    {
                        return best;
                    }
                }

                return RestoreCrossing(rounded);
            }

            /// <summary>
            /// Recomputes a crossing of two input edges that both pass within a few grid steps of the point, taking
            /// the pair meeting at the widest angle, which pins the crossing down best.
            /// </summary>
            private GeoPoint2 RestoreCrossing(GeoPoint2 rounded)
            {
                if (!TryFine(rounded.X - _minX, rounded.Y - _minY, out long column, out long row))
                {
                    return rounded;
                }

                List<int> candidates = null;

                if (_fileEdges && !_fine.TryGetValue(FineKey(column, row), out candidates))
                {
                    return rounded;
                }

                (long x, long y) = CellOf(rounded);
                double reach = _steps * _grid;
                List<int> close = new List<int>();
                int count = _fileEdges ? candidates.Count : _from.Count;

                for (int k = 0; k < count; k++)
                {
                    int id = _fileEdges ? candidates[k] : k;

                    if (
                        (_fileEdges || FiledUnder(id, column, row))
                        && _wide[4 * id] <= x
                        && x <= _wide[4 * id + 1]
                        && _wide[4 * id + 2] <= y
                        && y <= _wide[4 * id + 3]
                        && DistanceToSegment(rounded, _from[id], _to[id]) <= reach
                    )
                    {
                        close.Add(id);
                    }
                }

                GeoPoint2 best = rounded;
                double bestSine = 1e-6;

                for (int i = 0; i < close.Count; i++)
                {
                    GeoPoint2 a = _from[close[i]];
                    GeoVector2 da = _to[close[i]] - a;

                    for (int j = i + 1; j < close.Count; j++)
                    {
                        GeoPoint2 c = _from[close[j]];
                        GeoVector2 dc = _to[close[j]] - c;
                        double cross = da.Cross(dc);
                        double sine = Math.Abs(cross) / (da.Length * dc.Length);

                        if (sine <= bestSine)
                        {
                            continue;
                        }

                        double t = (c - a).Cross(dc) / cross;
                        GeoPoint2 crossing = a + da * t;

                        // The recomputed crossing must be the one Clipper2 rounded, not another further along.
                        if (crossing.DistanceTo(rounded) <= reach)
                        {
                            best = crossing;
                            bestSine = sine;
                        }
                    }
                }

                return best;
            }

            private void AddVertex(GeoPoint2 vertex)
            {
                (long, long) key = Key(vertex);
                _filedBefore.Add(_vertexCells.TryGetValue(key, out int before) ? before : -1);
                _vertexCells[key] = _vertices.Count;
                _vertices.Add(vertex);
            }

            /// <summary>
            /// Gathers, in the order they were added, the input vertices that a rounded point in a cell may have been rounded
            /// from: near a cell border the rounded point may fall in the neighbouring cell, so those are the vertices a grid
            /// step or less from the cell, each filed under its own cell, one of the nine round it. Whether any were found.
            /// </summary>
            private bool Nearby((long, long) cell)
            {
                _nearby.Clear();
                bool any = false;

                for (long dx = -1; dx <= 1; dx++)
                {
                    for (long dy = -1; dy <= 1; dy++)
                    {
                        if (!_vertexCells.TryGetValue((cell.Item1 + dx, cell.Item2 + dy), out int v))
                        {
                            continue;
                        }

                        for (; v >= 0; v = _filedBefore[v])
                        {
                            GeoPoint2 vertex = _vertices[v];
                            (long left, long low) = Key(new GeoPoint2(vertex.X - _grid, vertex.Y - _grid));
                            (long right, long high) = Key(new GeoPoint2(vertex.X + _grid, vertex.Y + _grid));

                            if (left <= cell.Item1 && cell.Item1 <= right && low <= cell.Item2 && cell.Item2 <= high)
                            {
                                _nearby.Add(v);
                                any = true;
                            }
                        }
                    }
                }

                _nearby.Sort();
                return any;
            }

            private void AddEdge(GeoPoint2 a, GeoPoint2 b)
            {
                int id = _from.Count;
                _from.Add(a);
                _to.Add(b);

                double margin = _steps * _grid;
                _wide.Add((long)Math.Floor((Math.Min(a.X, b.X) - margin) / _cell));
                _wide.Add((long)Math.Floor((Math.Max(a.X, b.X) + margin) / _cell));
                _wide.Add((long)Math.Floor((Math.Min(a.Y, b.Y) - margin) / _cell));
                _wide.Add((long)Math.Floor((Math.Max(a.Y, b.Y) + margin) / _cell));

                if (!_fileEdges)
                {
                    return;
                }

                // Filed under every fine cell holding a point within twice the reach of it, which leaves rounding ample
                // room: cell by cell along its longer way, and across as far as it goes within that cell.
                Filing filing = FilingOf(a, b);

                for (long s = filing.First; s <= filing.Last; s++)
                {
                    filing.Across(s, out long first, out long last);

                    for (long t = first; t <= last; t++)
                    {
                        long key = filing.AlongX ? FineKey(s, t) : FineKey(t, s);

                        if (!_fine.TryGetValue(key, out List<int> list))
                        {
                            list = new List<int>();
                            _fine.Add(key, list);
                        }

                        list.Add(id);
                    }
                }
            }

            /// <summary>
            /// Determines whether an edge is filed under a fine cell, or would be were the edges filed.
            /// </summary>
            private bool FiledUnder(int id, long column, long row)
            {
                Filing filing = FilingOf(_from[id], _to[id]);
                long s = filing.AlongX ? column : row;
                long t = filing.AlongX ? row : column;

                if (s < filing.First || s > filing.Last)
                {
                    return false;
                }

                filing.Across(s, out long first, out long last);

                return t >= first && t <= last;
            }

            private Filing FilingOf(GeoPoint2 a, GeoPoint2 b)
            {
                bool alongX = Math.Abs(b.X - a.X) / _fineX >= Math.Abs(b.Y - a.Y) / _fineY;
                double sa = alongX ? a.X - _minX : a.Y - _minY;
                double sb = alongX ? b.X - _minX : b.Y - _minY;
                double ta = alongX ? a.Y - _minY : a.X - _minX;
                double tb = alongX ? b.Y - _minY : b.X - _minX;
                double margin = _steps * _grid;
                double wide = 2.0 * margin + 1E-12 * (Math.Abs(_minX) + Math.Abs(_minY) + Math.Abs(sa) + Math.Abs(ta));

                return new Filing(
                    alongX,
                    sa,
                    sb,
                    ta,
                    tb,
                    wide,
                    alongX ? _columns : _rows,
                    alongX ? _rows : _columns,
                    alongX ? _fineX : _fineY,
                    alongX ? _fineY : _fineX
                );
            }

            /// <summary>
            /// The fine cells an edge is filed under: cell by cell along its longer way, and in each across as far as it goes
            /// within that cell, both grown by twice the reach.
            /// </summary>
            private struct Filing
            {
                private readonly double _sa;
                private readonly double _sb;
                private readonly double _ta;
                private readonly double _tb;
                private readonly double _wide;
                private readonly long _limitT;
                private readonly double _cellS;
                private readonly double _cellT;
                private readonly double _lowS;
                private readonly double _highS;

                internal Filing(
                    bool alongX,
                    double sa,
                    double sb,
                    double ta,
                    double tb,
                    double wide,
                    long limitS,
                    long limitT,
                    double cellS,
                    double cellT
                )
                {
                    AlongX = alongX;
                    _sa = sa;
                    _sb = sb;
                    _ta = ta;
                    _tb = tb;
                    _wide = wide;
                    _limitT = limitT;
                    _cellS = cellS;
                    _cellT = cellT;
                    _lowS = Math.Min(sa, sb);
                    _highS = Math.Max(sa, sb);
                    First = Fine(_lowS - wide, cellS, limitS);
                    Last = Fine(_highS + wide, cellS, limitS);
                }

                internal bool AlongX { get; }

                internal long First { get; }

                internal long Last { get; }

                internal void Across(long s, out long first, out long last)
                {
                    double t1 = ClipperRegion.ExactPoints.Across(
                        Math.Max(s * _cellS - _wide, _lowS),
                        _sa,
                        _sb,
                        _ta,
                        _tb,
                        0.0
                    );
                    double t2 = ClipperRegion.ExactPoints.Across(
                        Math.Min((s + 1) * _cellS + _wide, _highS),
                        _sa,
                        _sb,
                        _ta,
                        _tb,
                        1.0
                    );

                    first = Fine(Math.Min(t1, t2) - _wide, _cellT, _limitT);
                    last = Fine(Math.Max(t1, t2) + _wide, _cellT, _limitT);
                }
            }

            /// <summary>
            /// Where across an edge from (sa, ta) to (sb, tb) is at a point along it, its fraction kept within the edge; where
            /// the edge has no length that way, the end the fraction stands for.
            /// </summary>
            private static double Across(double s, double sa, double sb, double ta, double tb, double fraction)
            {
                double f = sb != sa ? Math.Max(0.0, Math.Min(1.0, (s - sa) / (sb - sa))) : fraction;
                return ta + (tb - ta) * f;
            }

            /// <summary>
            /// The fine cell a distance from the corner of the box falls in, kept within four cells of the box.
            /// </summary>
            private static long Fine(double offset, double cell, long limit) =>
                Math.Max(-4L, Math.Min(limit + 4L, (long)Math.Floor(offset / cell)));

            private static long FineKey(long column, long row) => ((column + 4L) << 32) | (uint)(row + 4L);

            /// <summary>
            /// The fine cell a point at a distance from the corner of the box falls in; false where that is
            /// more than four cells off the box, which no edge is filed under.
            /// </summary>
            private bool TryFine(double dx, double dy, out long fineColumn, out long fineRow)
            {
                double column = Math.Floor(dx / _fineX);
                double row = Math.Floor(dy / _fineY);
                fineColumn = 0;
                fineRow = 0;

                if (!(column >= -4.0 && column <= _columns + 4.0 && row >= -4.0 && row <= _rows + 4.0))
                {
                    return false;
                }

                fineColumn = (long)column;
                fineRow = (long)row;
                return true;
            }

            private (long, long) Key(GeoPoint2 point) =>
                ((long)Math.Floor(point.X / (_grid * 4.0)), (long)Math.Floor(point.Y / (_grid * 4.0)));

            private (long, long) CellOf(GeoPoint2 point) =>
                ((long)Math.Floor(point.X / _cell), (long)Math.Floor(point.Y / _cell));

            private static double DistanceToSegment(GeoPoint2 point, GeoPoint2 a, GeoPoint2 b)
            {
                GeoVector2 direction = b - a;
                double lengthSquared = direction.LengthSquared;
                double t =
                    lengthSquared > 0.0
                        ? Math.Max(0.0, Math.Min(1.0, (point - a).Dot(direction) / lengthSquared))
                        : 0.0;
                return point.DistanceTo(a + direction * t);
            }
        }

        #endregion
    }
}
