using System;
using System.Collections.Generic;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// A cheap proof that no point of a smooth spline's true offset comes nearer the spline than the distance, so that nothing
    /// is to be trimmed: from the control points of the spline's Bezier pieces alone, the spline not evaluated once.
    /// </summary>
    /// <remarks>
    /// Each piece is halved until its direction stays within 1/32 of a half turn of one way and the hodograph shows that it
    /// nowhere bends tighter than the distance toward the offset. Two pieces between which the direction turns less than some
    /// 1.37 radians keep the distance then, as <see cref="DxfSplineTrim"/> says of an arc turning less than a right angle;
    /// every other two have boxes at least twice the distance apart. A convex spline offset outward needs no boxes: it keeps any
    /// distance. Where the proof fails nothing is said: the spline may keep the distance all the same, and is tried point by
    /// point.
    /// </remarks>
    internal sealed class DxfSplineClear
    {
        // The most a piece's direction leaves its own way, and how often a span is halved to have it so.
        private const double Cone = Math.PI / 32.0;
        private const int Halvings = 6;

        // Between two pieces whose directions turn less than this, no two points come nearer than the distance.
        private const double Near = Math.PI / 2.0 - 2.0 * Cone;

        private readonly int _p;
        private readonly GeoVector3 _normal;
        private readonly double _distance;

        // Each piece: its way, how far the direction has turned up to it, and its box.
        private readonly List<GeoVector3> _way = new List<GeoVector3>();
        private readonly List<double> _turned = new List<double>();
        private readonly List<double[]> _boxes = new List<double[]>();
        private double[] _tree;

        // Whether no piece bends toward the offset.
        private bool _away = true;

        private DxfSplineClear(int degree, GeoVector3 normal, double distance)
        {
            _p = degree;
            _normal = normal;
            _distance = distance;
        }

        /// <summary>
        /// Whether every point of the offset is proven to keep the distance from the spline; false where that is not proven.
        /// </summary>
        /// <param name="nurbs">The spline, with no corner inside its domain.</param>
        /// <param name="spans">Its knots over the domain, each once.</param>
        /// <param name="normal">The unit normal of its plane.</param>
        /// <param name="distance">The distance, to the side its sign says.</param>
        /// <param name="round">Whether the spline runs smoothly from its end into its start.</param>
        internal static bool KeepsAll(
            DxfNurbs nurbs,
            List<double> spans,
            GeoVector3 normal,
            double distance,
            bool round
        )
        {
            var clear = new DxfSplineClear(nurbs.Degree, normal, distance);

            for (int s = 0; s + 1 < spans.Count; s++)
            {
                if (!clear.Add(nurbs.Bezier(spans[s], spans[s + 1]), 0))
                {
                    return false;
                }
            }

            return clear.Apart(round);
        }

        // Takes in a Bezier piece in homogeneous form, halved as far as it has to be; false where it cannot be vouched for.
        private bool Add(double[][] q, int halved)
        {
            if (Vouched(q))
            {
                return true;
            }

            if (halved == Halvings)
            {
                return false;
            }

            var left = new double[q.Length][];
            var right = (double[][])q.Clone();

            for (int r = 0; r < q.Length; r++)
            {
                left[r] = right[0];

                for (int i = 0; i + 1 < q.Length - r; i++)
                {
                    double[] a = right[i];
                    double[] b = right[i + 1];
                    right[i] = new[]
                    {
                        0.5 * (a[0] + b[0]),
                        0.5 * (a[1] + b[1]),
                        0.5 * (a[2] + b[2]),
                        0.5 * (a[3] + b[3]),
                    };
                }
            }

            return Add(left, halved + 1) && Add(right, halved + 1);
        }

        private bool Vouched(double[][] q)
        {
            bool rational = false;
            double heaviest = 0.0;

            foreach (double[] c in q)
            {
                if (!(c[3] > 0.0))
                {
                    return false;
                }

                rational |= c[3] != q[0][3];
                heaviest = Math.Max(heaviest, c[3]);
            }

            // The hodograph's control points: the derivative's where the weights are one, else those of A' w - A w', whose
            // direction is the derivative's and which is w squared times it.
            var d = new GeoVector3[rational ? 2 * _p : _p];

            if (rational)
            {
                for (int i = 0; i < _p; i++)
                {
                    for (int j = 0; j <= _p; j++)
                    {
                        double share = _p * Choose(_p - 1, i) * Choose(_p, j) / Choose(2 * _p - 1, i + j);
                        double w = q[j][3];
                        double dw = q[i + 1][3] - q[i][3];
                        d[i + j] = d[i + j]
                            .Add(
                                new GeoVector3(
                                    share * ((q[i + 1][0] - q[i][0]) * w - q[j][0] * dw),
                                    share * ((q[i + 1][1] - q[i][1]) * w - q[j][1] * dw),
                                    share * ((q[i + 1][2] - q[i][2]) * w - q[j][2] * dw)
                                )
                            );
                    }
                }
            }
            else
            {
                double share = _p / q[0][3];

                for (int i = 0; i < _p; i++)
                {
                    d[i] = new GeoVector3(
                        share * (q[i + 1][0] - q[i][0]),
                        share * (q[i + 1][1] - q[i][1]),
                        share * (q[i + 1][2] - q[i][2])
                    );
                }
            }

            var sum = default(GeoVector3);

            foreach (GeoVector3 v in d)
            {
                sum = sum.Add(v);
            }

            double length = sum.Length;

            if (!(length > 0.0))
            {
                return false;
            }

            GeoVector3 way = sum.Multiply(1.0 / length);
            double slowest = double.MaxValue;

            foreach (GeoVector3 v in d)
            {
                double along = v.DotProduct(way);

                if (!(along > 0.0) || along < Math.Cos(Cone) * v.Length)
                {
                    return false;
                }

                slowest = Math.Min(slowest, along);
            }

            // 1 + distance * curvature stays above nought: the cross of the hodograph and its derivative, a Bernstein
            // polynomial, against the cube of the least speed.
            int m = d.Length - 1;
            double most = 0.999 * slowest * slowest * slowest;
            double weight = rational ? heaviest * heaviest : 1.0;

            for (int k = 0; m > 0 && k <= 2 * m - 1; k++)
            {
                double cross = 0.0;

                for (int i = Math.Max(0, k - m + 1); i <= Math.Min(m, k); i++)
                {
                    GeoVector3 change = d[k - i + 1].Subtract(d[k - i]);
                    cross +=
                        m
                        * Choose(m, i)
                        * Choose(m - 1, k - i)
                        / Choose(2 * m - 1, k)
                        * d[i].CrossProduct(change).DotProduct(_normal);
                }

                if (!(-_distance * cross * weight <= most))
                {
                    return false;
                }

                _away &= _distance * cross >= 0.0;
            }

            var box = new[]
            {
                double.MaxValue,
                double.MaxValue,
                double.MaxValue,
                double.MinValue,
                double.MinValue,
                double.MinValue,
            };

            foreach (double[] c in q)
            {
                for (int a = 0; a < 3; a++)
                {
                    box[a] = Math.Min(box[a], c[a] / c[3]);
                    box[3 + a] = Math.Max(box[3 + a], c[a] / c[3]);
                }
            }

            _turned.Add(_way.Count == 0 ? 0.0 : _turned[_way.Count - 1] + Angle(_way[_way.Count - 1], way));
            _way.Add(way);
            _boxes.Add(box);
            return true;
        }

        private static double Angle(GeoVector3 a, GeoVector3 b) =>
            Math.Atan2(a.CrossProduct(b).Length, a.DotProduct(b));

        private static double Choose(int n, int k)
        {
            double result = 1.0;

            for (int i = 1; i <= k; i++)
            {
                result = result * (n - k + i) / i;
            }

            return result;
        }

        // Whether every two pieces too far apart in direction to be vouched for by it are far enough apart in place.
        private bool Apart(bool round)
        {
            int n = _boxes.Count;
            _tree = new double[24 * n];
            Build(1, 0, n);
            double whole = round ? _turned[n - 1] + Angle(_way[n - 1], _way[0]) : 0.0;

            // A convex curve lies on one side of each of its tangents, and its offset on the other, however far: a smooth
            // closed one that turns once round, or an arc that turns half round at most.
            if (_away && (round ? whole < 3.0 * Math.PI : _turned[n - 1] + 2.0 * Cone <= Math.PI))
            {
                return true;
            }

            for (int i = 0; i < n; i++)
            {
                // The pieces after this one that its direction does not vouch for: from first to before end.
                int first = After(_turned[i] + Near);
                int end = round ? After(_turned[i] + whole - Near) : n;

                if (first < end && Within(_boxes[i], 1, 0, n, first, end))
                {
                    return false;
                }
            }

            return true;
        }

        // The first piece up to which the direction has turned so far or further.
        private int After(double turned)
        {
            int low = 0;
            int high = _turned.Count;

            while (low < high)
            {
                int middle = (low + high) / 2;

                if (_turned[middle] < turned)
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle;
                }
            }

            return low;
        }

        private void Build(int node, int from, int to)
        {
            if (to - from == 1)
            {
                Array.Copy(_boxes[from], 0, _tree, 6 * node, 6);
                return;
            }

            int middle = (from + to) / 2;
            Build(2 * node, from, middle);
            Build(2 * node + 1, middle, to);

            for (int a = 0; a < 3; a++)
            {
                _tree[6 * node + a] = Math.Min(_tree[12 * node + a], _tree[12 * node + 6 + a]);
                _tree[6 * node + 3 + a] = Math.Max(_tree[12 * node + 3 + a], _tree[12 * node + 9 + a]);
            }
        }

        // Whether a box of the pieces from first to before end comes nearer another than twice the distance.
        private bool Within(double[] box, int node, int from, int to, int first, int end)
        {
            if (to <= first || from >= end)
            {
                return false;
            }

            double square = 0.0;

            for (int a = 0; a < 3; a++)
            {
                double gap = Math.Max(
                    0.0,
                    Math.Max(_tree[6 * node + a] - box[3 + a], box[a] - _tree[6 * node + 3 + a])
                );
                square += gap * gap;
            }

            if (square >= 4.0 * _distance * _distance)
            {
                return false;
            }

            if (to - from == 1)
            {
                return true;
            }

            int middle = (from + to) / 2;
            return Within(box, 2 * node, from, middle, first, end) || Within(box, 2 * node + 1, middle, to, first, end);
        }
    }
}
