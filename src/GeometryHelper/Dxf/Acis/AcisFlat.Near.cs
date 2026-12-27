using System;
using System.Collections.Generic;
using GeometryHelper.Core;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    // The cutting of curves very large beside the tolerance. Cut everywhere within the tolerance, a region a kilometre across
    // has 200 000 chords, where the same one 40 across has 1 400, and the booleans and the checks take as long as its chords
    // are many. Only where curves come near one another do chords have to be that close to them: elsewhere they are coarse,
    // and where two chords are nearer than both stray together, their pieces are halved until they are not or are as fine as
    // the others. A halved piece is cut on the same grid as a fine one, so that near a crossing the chords are the same.
    internal static partial class AcisFlat
    {
        /// <summary>How many times the stray of a fine chord the size of the curves has to be for them to be cut this way: 10 000 across at 0.00025.</summary>
        private const double Large = 4E7;

        /// <summary>The stray of a coarse chord, as a share of the size of the curves.</summary>
        private const double Coarse = 1E-5;

        /// <summary>
        /// The share of the fine chords that halving may be asked for. Curves that run along one another over long stretches
        /// want more, and are cut fine everywhere at once, which costs less than halving the way there.
        /// </summary>
        private const double Share = 0.25;

        private sealed class Leaf
        {
            internal int Curve;

            // Of a spline the cell of the power-of-two grid and how deep it lies; of an arc the places in its fine parameters.
            internal double From;
            internal double Size;
            internal int Depth;
            internal int First;
            internal int Last;

            internal List<double> At;
            internal List<GeoPoint2> Points;
            internal double Stray;
        }

        /// <summary>
        /// The parameters each curve is cut at, fine where it comes near another and coarse elsewhere: chords within
        /// <paramref name="fine"/> of their curve wherever another chord is as near as the two stray. Null where the curves are
        /// not large enough for this to be worth it, or come near along too much of them, and they are to be cut fine
        /// everywhere.
        /// </summary>
        /// <param name="curves">The curves, in one plane.</param>
        /// <param name="grids">For each arc or ellipse the parameters it is cut at fine; null for lines and splines.</param>
        /// <param name="to2">A point of the plane in its own coordinates.</param>
        /// <param name="fine">How far a chord near another may stray from its curve.</param>
        internal static List<double>[] Adaptive(
            IReadOnlyList<AcisCurve> curves,
            Func<int, List<double>> grids,
            Func<AcisVec, GeoPoint2> to2,
            double fine
        )
        {
            double minX = double.MaxValue;
            double minY = double.MaxValue;
            double maxX = double.MinValue;
            double maxY = double.MinValue;
            bool curved = false;

            void Take(AcisVec p, double reach)
            {
                GeoPoint2 q = to2(p);
                minX = Math.Min(minX, q.X - reach);
                minY = Math.Min(minY, q.Y - reach);
                maxX = Math.Max(maxX, q.X + reach);
                maxY = Math.Max(maxY, q.Y + reach);
            }

            foreach (AcisCurve curve in curves)
            {
                curved |= !curve.IsLine;

                if (curve.IsSpline)
                {
                    foreach (GeoPoint3 p in curve.Spline.Points)
                    {
                        Take(new AcisVec(p.X, p.Y, p.Z), 0.0);
                    }
                }
                else if (curve.IsConic)
                {
                    Take(curve.Center, curve.Major.Length * Math.Max(1.0, curve.Ratio));
                }
                else
                {
                    Take(curve.Start, 0.0);
                    Take(curve.End, 0.0);
                }
            }

            double size = Math.Max(maxX - minX, maxY - minY);

            if (!curved || !(size > Large * fine) || double.IsInfinity(size))
            {
                return null;
            }

            double coarse = Coarse * size;
            var fineGrids = new List<double>[curves.Count];
            var leaves = new List<Leaf>();

            for (int c = 0; c < curves.Count; c++)
            {
                AcisCurve curve = curves[c];

                if (curve.IsSpline)
                {
                    AcisSpline spline = curve.Spline;
                    double cell = Math.Pow(2.0, Math.Ceiling(Math.Log(spline.End - spline.Start, 2.0)));

                    for (double m = Math.Floor(spline.Start / cell); m * cell < spline.End; m++)
                    {
                        Start(SplineLeaf(curve, c, m * cell, cell, 0, to2));
                    }
                }
                else if (curve.IsConic)
                {
                    fineGrids[c] = grids(c);
                    Start(ArcLeaf(curve, c, fineGrids[c], 0, fineGrids[c].Count - 1, to2));
                }
                else
                {
                    leaves.Add(
                        new Leaf
                        {
                            Curve = c,
                            At = new List<double> { 0.0, 1.0 },
                            Points = new List<GeoPoint2> { to2(curve.Start), to2(curve.End) },
                        }
                    );
                }
            }

            // Down to coarse chords first, no arc's chord longer than an eighth of its cut, so that each turns one way.
            void Start(Leaf leaf)
            {
                if (leaf == null)
                {
                    return;
                }

                AcisCurve curve = curves[leaf.Curve];
                bool more = curve.IsSpline
                    ? leaf.Depth < 1 || (leaf.Stray > coarse && leaf.Depth < Deepest)
                    : leaf.Last - leaf.First > 1
                        && (leaf.Stray > coarse || leaf.Last - leaf.First > (fineGrids[leaf.Curve].Count - 1) / 8);

                if (!more)
                {
                    leaves.Add(leaf);
                    return;
                }

                foreach (Leaf half in Halves(curves[leaf.Curve], leaf, fineGrids[leaf.Curve], to2))
                {
                    Start(half);
                }
            }

            while (true)
            {
                bool[] near = Near(leaves, fine);
                var next = new List<Leaf>(leaves.Count);
                bool split = false;
                double all = 0.0;
                double wanted = 0.0;

                // About how many chords each leaf is once fine: an arc's steps, a spline's chords as its stray asks.
                for (int i = 0; i < leaves.Count; i++)
                {
                    Leaf leaf = leaves[i];
                    AcisCurve curve = curves[leaf.Curve];
                    double chords =
                        curve.IsConic ? leaf.Last - leaf.First
                        : curve.IsSpline ? (leaf.At.Count - 1) * Math.Sqrt(Math.Max(1.0, leaf.Stray / fine))
                        : 1.0;
                    all += chords;
                    wanted += near[i] && leaf.Stray > fine ? chords : 0.0;
                }

                if (wanted > Share * all)
                {
                    return null;
                }

                for (int i = 0; i < leaves.Count; i++)
                {
                    Leaf leaf = leaves[i];
                    AcisCurve curve = curves[leaf.Curve];
                    bool can = curve.IsSpline ? leaf.Depth < Deepest : leaf.Last - leaf.First > 1;

                    if (near[i] && can && leaf.Stray > fine)
                    {
                        next.AddRange(Halves(curve, leaf, fineGrids[leaf.Curve], to2));
                        split = true;
                    }
                    else
                    {
                        next.Add(leaf);
                    }
                }

                leaves = next;

                if (!split)
                {
                    break;
                }
            }

            var cuts = new List<double>[curves.Count];

            // The leaves of a curve stand in its order: a leaf is replaced where it stood.
            foreach (Leaf leaf in leaves)
            {
                List<double> cut = cuts[leaf.Curve] ?? (cuts[leaf.Curve] = new List<double> { leaf.At[0] });

                for (int i = 1; i < leaf.At.Count; i++)
                {
                    cut.Add(leaf.At[i]);
                }
            }

            for (int c = 0; c < curves.Count; c++)
            {
                if (curves[c].IsSpline)
                {
                    cuts[c] = Finished(curves[c].Spline, cuts[c], fine);
                }
            }

            return cuts;
        }

        /// <summary>How far a curve strays from the chord between two of its parameters.</summary>
        internal static double StrayBetween(AcisCurve curve, double from, double to)
        {
            if (curve.IsLine)
            {
                return 0.0;
            }

            AcisVec a = curve.PointAt(from);
            AcisVec b = curve.PointAt(to);
            double stray = 0.0;

            for (int i = 1; i < 8; i++)
            {
                stray = Math.Max(stray, Stray(curve.PointAt(from + (to - from) * i / 8.0), a, b));
            }

            return stray;
        }

        private static IEnumerable<Leaf> Halves(
            AcisCurve curve,
            Leaf leaf,
            List<double> grid,
            Func<AcisVec, GeoPoint2> to2
        )
        {
            Leaf first;
            Leaf second;

            if (curve.IsSpline)
            {
                double half = 0.5 * leaf.Size;
                first = SplineLeaf(curve, leaf.Curve, leaf.From, half, leaf.Depth + 1, to2);
                second = SplineLeaf(curve, leaf.Curve, leaf.From + half, half, leaf.Depth + 1, to2);
            }
            else
            {
                int middle = (leaf.First + leaf.Last) / 2;
                first = ArcLeaf(curve, leaf.Curve, grid, leaf.First, middle, to2);
                second = ArcLeaf(curve, leaf.Curve, grid, middle, leaf.Last, to2);
            }

            if (first != null)
            {
                yield return first;
            }

            if (second != null)
            {
                yield return second;
            }
        }

        private static Leaf ArcLeaf(
            AcisCurve curve,
            int c,
            List<double> grid,
            int first,
            int last,
            Func<AcisVec, GeoPoint2> to2
        ) =>
            new Leaf
            {
                Curve = c,
                First = first,
                Last = last,
                At = new List<double> { grid[first], grid[last] },
                Points = new List<GeoPoint2> { to2(curve.At(grid[first])), to2(curve.At(grid[last])) },
                Stray = StrayBetween(curve, grid[first], grid[last]),
            };

        // The part of a cell of the grid the spline has, cut at its knots; null where it has none of the cell.
        private static Leaf SplineLeaf(
            AcisCurve curve,
            int c,
            double from,
            double size,
            int depth,
            Func<AcisVec, GeoPoint2> to2
        )
        {
            AcisSpline spline = curve.Spline;
            double low = Math.Max(from, spline.Start);
            double high = Math.Min(from + size, spline.End);

            if (!(high > low))
            {
                return null;
            }

            var at = new List<double> { low };

            for (int i = spline.Degree + 1; i < spline.Points.Count; i++)
            {
                double knot = spline.Knots[i];

                if (knot > low && knot < high && knot > at[at.Count - 1])
                {
                    at.Add(knot);
                }
            }

            at.Add(high);
            double stray = 0.0;

            for (int i = 1; i < at.Count; i++)
            {
                stray = Math.Max(stray, StrayBetween(curve, at[i - 1], at[i]));
            }

            return new Leaf
            {
                Curve = c,
                From = from,
                Size = size,
                Depth = depth,
                At = at,
                Points = at.ConvertAll(t => to2(spline.At(t))),
                Stray = stray,
            };
        }

        // Which leaves have a chord as near another's as the two stray together, but those next to it on its own curve. Sorted
        // along the axis with the fewest pairs.
        private static bool[] Near(List<Leaf> leaves, double fine)
        {
            var chords = new List<GeoEdge2>();
            var of = new List<int>();

            for (int i = 0; i < leaves.Count; i++)
            {
                for (int k = 0; k + 1 < leaves[i].Points.Count; k++)
                {
                    chords.Add(new GeoEdge2(leaves[i].Points[k], leaves[i].Points[k + 1], 0.0));
                    of.Add(i);
                }
            }

            // Each chord's box widened by its own stray and by half what two fine chords and the tolerance keep apart.
            int n = chords.Count;
            var low = new double[2][];
            var high = new double[2][];

            for (int axis = 0; axis < 2; axis++)
            {
                low[axis] = new double[n];
                high[axis] = new double[n];

                for (int i = 0; i < n; i++)
                {
                    GeoPoint2 a = chords[i].StartPoint;
                    GeoPoint2 b = chords[i].EndPoint;
                    double u = axis == 0 ? a.X : a.Y;
                    double v = axis == 0 ? b.X : b.Y;
                    double pad = leaves[of[i]].Stray + 8.0 * fine;
                    low[axis][i] = Math.Min(u, v) - pad;
                    high[axis][i] = Math.Max(u, v) + pad;
                }
            }

            long Pairs(int axis)
            {
                var lows = (double[])low[axis].Clone();
                var highs = (double[])high[axis].Clone();
                Array.Sort(lows);
                Array.Sort(highs);
                long pairs = 0;

                for (int i = 0, ended = 0; i < n; i++)
                {
                    while (highs[ended] < lows[i])
                    {
                        ended++;
                    }

                    pairs += i - ended;
                }

                return pairs;
            }

            int along = Pairs(0) <= Pairs(1) ? 0 : 1;
            int across = 1 - along;
            var order = new int[n];

            for (int i = 0; i < n; i++)
            {
                order[i] = i;
            }

            Array.Sort(order, (a, b) =>
                low[along][a] != low[along][b] ? low[along][a].CompareTo(low[along][b]) : a - b
            );
            var near = new bool[leaves.Count];

            for (int a = 0; a < n; a++)
            {
                int i = order[a];

                for (int b = a + 1; b < n && low[along][order[b]] <= high[along][i]; b++)
                {
                    int j = order[b];
                    int one = of[i];
                    int other = of[j];

                    if (
                        low[across][j] > high[across][i]
                        || low[across][i] > high[across][j]
                        || (near[one] && near[other])
                        || (leaves[one].Curve == leaves[other].Curve && Math.Abs(i - j) <= 1)
                    )
                    {
                        continue;
                    }

                    if (
                        ArcChain2.Gap(chords[i], chords[j], default(Tolerance))
                        <= leaves[one].Stray + leaves[other].Stray + 8.0 * fine
                    )
                    {
                        near[one] = true;
                        near[other] = true;
                    }
                }
            }

            return near;
        }
    }
}
