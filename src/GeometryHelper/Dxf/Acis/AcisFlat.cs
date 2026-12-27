using System;
using System.Collections.Generic;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// The points a spline edge is cut at to be walked as chords. They lie at its knots and at multiples of powers of two of
    /// its parameter, the power chosen by how the curve bends there, so that two splines that are pieces of one curve are cut
    /// at the same points where both run, but by their ends.
    /// </summary>
    internal static partial class AcisFlat
    {
        private const int Deepest = 40;

        /// <summary>The parameters a spline is cut at, both its ends among them, the chords straying from it by <paramref name="sagitta"/> at most.</summary>
        internal static List<double> Parameters(AcisSpline spline, double sagitta)
        {
            var cells = new List<double> { spline.Start };
            double size = Math.Pow(2.0, Math.Ceiling(Math.Log(spline.End - spline.Start, 2.0)));

            for (double m = Math.Floor(spline.Start / size); m * size < spline.End; m++)
            {
                Split(spline, m * size, size, sagitta, 0, cells.Add);
            }

            return Finished(spline, cells, sagitta);
        }

        // The ends of the cells as the chords' ends: points all but on one another and straight runs left out.
        private static List<double> Finished(AcisSpline spline, List<double> cells, double sagitta)
        {
            var cut = new List<double> { spline.Start };
            AcisVec last = spline.At(spline.Start);
            AcisVec end = spline.At(spline.End);

            for (int i = 1; i < cells.Count; i++)
            {
                Add(cells[i]);
            }

            // A point all but on the one before it, a knot beside a power of two, is left out; the last end is not.
            if (cut.Count > 1 && last.DistanceTo(end) <= 0.1 * sagitta && cut[cut.Count - 1] < spline.End)
            {
                cut.RemoveAt(cut.Count - 1);
            }

            if (cut[cut.Count - 1] < spline.End)
            {
                cut.Add(spline.End);
            }

            return Straightened(spline, cut, 1E-3 * sagitta);

            void Add(double t)
            {
                if (t < spline.End)
                {
                    AcisVec at = spline.At(t);

                    if (at.DistanceTo(last) > 0.1 * sagitta)
                    {
                        cut.Add(t);
                        last = at;
                    }
                }
            }
        }

        // The points of a straight run left out but for its two ends, so that a straight stretch of a spline, as each of one
        // of degree one, is one chord as a line is: the booleans join the sides that lie on one line.
        private static List<double> Straightened(AcisSpline spline, List<double> cut, double tiny)
        {
            var kept = new List<double> { cut[0] };
            var passed = new List<AcisVec>();
            AcisVec from = spline.At(cut[0]);

            for (int i = 1; i + 1 < cut.Count; i++)
            {
                passed.Add(spline.At(cut[i]));
                AcisVec to = spline.At(cut[i + 1]);

                // A long straight run is cut now and then, so that each point is not looked at again for every one after it.
                if (
                    passed.Count > 64
                    || passed.Exists(p => Stray(p, from, to) > tiny)
                    || Stray(spline.At(0.5 * (cut[i] + cut[i + 1])), from, to) > tiny
                )
                {
                    kept.Add(cut[i]);
                    from = passed[passed.Count - 1];
                    passed.Clear();
                }
            }

            kept.Add(cut[cut.Count - 1]);
            return kept;
        }

        // Gives the parameters a cell of the power-of-two grid ends its chords at: its knots and its end where the chords
        // between them are straight enough, else those of its two halves.
        private static void Split(
            AcisSpline spline,
            double from,
            double size,
            double sagitta,
            int depth,
            Action<double> add
        )
        {
            double low = Math.Max(from, spline.Start);
            double high = Math.Min(from + size, spline.End);

            if (!(high > low))
            {
                return;
            }

            var ends = new List<double>();

            for (int i = spline.Degree + 1; i < spline.Points.Count; i++)
            {
                double knot = spline.Knots[i];

                if (knot > low && knot < high && (ends.Count == 0 || knot > ends[ends.Count - 1]))
                {
                    ends.Add(knot);
                }
            }

            ends.Add(high);
            bool flat = depth >= 1;
            double start = low;

            for (int k = 0; flat && k < ends.Count; k++)
            {
                AcisVec a = spline.At(start);
                AcisVec b = spline.At(ends[k]);

                for (int i = 1; flat && i < 8; i++)
                {
                    flat = Stray(spline.At(start + (ends[k] - start) * i / 8.0), a, b) <= sagitta;
                }

                start = ends[k];
            }

            if (flat || depth >= Deepest)
            {
                ends.ForEach(add);
                return;
            }

            Split(spline, from, 0.5 * size, sagitta, depth + 1, add);
            Split(spline, from + 0.5 * size, 0.5 * size, sagitta, depth + 1, add);
        }

        /// <summary>The points of an edge's chords: a line its ends, a spline at <see cref="Parameters"/>, an arc by its own turn.</summary>
        internal static List<AcisVec> Points(AcisCurve curve, double sagitta)
        {
            var points = new List<AcisVec>();

            if (curve.IsSpline)
            {
                foreach (double t in Parameters(curve.Spline, sagitta))
                {
                    points.Add(curve.Spline.At(t));
                }

                return points;
            }

            if (curve.IsConic)
            {
                List<double> at = Grid(curve, sagitta);
                points.Add(curve.Start);

                for (int i = 1; i + 1 < at.Count; i++)
                {
                    points.Add(curve.At(at[i]));
                }
            }
            else
            {
                points.Add(curve.Start);
            }

            points.Add(curve.End);
            return points;
        }

        /// <summary>The parameters <see cref="Points"/> cuts an arc or an ellipse at, its two ends among them.</summary>
        internal static List<double> Grid(AcisCurve curve, double sagitta)
        {
            double radius = curve.Major.Length * Math.Max(1.0, curve.Ratio);
            double half = Math.Acos(1.0 - Math.Min(1.0, Math.Max(1E-9, sagitta / Math.Max(radius, 1E-12))));
            double needed = (curve.T1 - curve.T0) / (2.0 * Math.Max(half, 1E-6));
            int steps = (int)Math.Max(4.0, Math.Min(1 << 16, Math.Ceiling(needed)));
            var at = new List<double>(steps + 1) { curve.T0 };

            for (int i = 1; i < steps; i++)
            {
                at.Add(curve.T0 + (curve.T1 - curve.T0) * i / steps);
            }

            at.Add(curve.T1);
            return at;
        }

        private static double Stray(AcisVec point, AcisVec from, AcisVec to)
        {
            AcisVec along = to - from;
            double squared = along.Dot(along);
            double t = squared > 0.0 ? Math.Max(0.0, Math.Min(1.0, (point - from).Dot(along) / squared)) : 0.0;
            return point.DistanceTo(from + along * t);
        }
    }
}
