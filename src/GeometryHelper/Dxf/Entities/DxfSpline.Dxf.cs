using System.Collections.Generic;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    public sealed partial class DxfSpline
    {
        /// <summary>
        /// Takes the record as the drawing holds a spline. A record of N control points and N + 1 knots with the flag 2, the
        /// periodic form a DXF and a DWG hold a periodic spline in, is clamped at its seam and flagged 2048, as AutoCAD 2021
        /// holds it: the cubic of the points (0, 0), (30, 0), (30, 15) and (20, 15) with the knots 0, 30, 45, 55 and 80 takes 7
        /// control points and 11 knots. Where <paramref name="asFile"/>, the record of a DXF is taken as AutoCAD reads it: a
        /// clamped record loses the flag 2048, its own periodic splines saved to a DXF being read as not periodic; with no fit
        /// points, a record flagged 1024 has the fit points at its knots (the flag 256) and the flags 32, 64 and 128 of fit
        /// data go; and the flags 8 and 16 and the normal are worked out from the points.
        /// True where the record was in the periodic form and is now clamped.
        /// </summary>
        internal bool ReadRecord(bool asFile)
        {
            Reading runs = Runs();
            var points = new List<GeoPoint3>(runs.Points);

            if (points.Count == 0)
            {
                return false;
            }

            int was = GetInt(70, 0);
            int flags = was;
            int degree = GetInt(71, 3);
            var knots = new List<double>(runs.Knots);
            var weights = new List<double>(runs.Weights);

            bool periodicForm =
                (flags & 2) != 0
                && DxfNurbsEdit.IsPeriodicFormRecord(degree, knots, points.Count, weights.Count)
                && runs.Fit.Count == 0;

            if (!asFile && !periodicForm)
            {
                return false;
            }

            if (periodicForm)
            {
                bool rational = weights.Count > 0;
                DxfNurbsEdit.ClampPeriodic(
                    degree,
                    knots,
                    DxfNurbsEdit.Homogeneous(points, rational ? weights : null),
                    out List<double> clamped,
                    out List<double[]> pw
                );
                DxfNurbsEdit.Split(pw, out points, out weights);
                WriteNumbers(40, KnotCodes, clamped, 72);
                WritePoints(10, ControlCodes, Rewritten(points), 73);

                if (rational)
                {
                    WriteNumbers(41, WeightCodes, weights, -1);
                }

                flags |= 1 | 2 | PeriodicFlag;
            }
            else
            {
                flags &= ~PeriodicFlag;
            }

            if (asFile && runs.Fit.Count == 0)
            {
                // With no fit points the kinds of fit data go, and a record of fit points at the knots (1024) has the flag
                // 256 alone: AutoCAD reads 1064, 1067 and 3115 alike as 1291.
                // Parameters by the square root of the chords or one step each stay said, as AutoCAD 2021 writes such a closed
                // spline, 70 1097 and 1161, and reads it back as it is.
                bool said = (flags & FitByKnots) != 0 && (flags & (FitBySquareRoot | FitByStep)) != 0;
                flags = said
                    ? flags & ~(FitMade | FitAtKnots)
                    : flags & ~FitKinds | ((flags & FitByKnots) != 0 ? FitAtKnots : 0);
            }

            // A record that makes no spline keeps its flag 8: there is no curve to say of.
            var normal = new List<KeyValuePair<int, string>>();
            bool spline = asFile && NumberList(40).Count == points.Count + degree + 1;
            int plane = spline ? PlaneGroups(points, flags, normal) : flags;

            if (((plane ^ flags) & (PlanarFlag | LinearFlag)) != 0)
            {
                WritePlane(plane, normal);
            }
            else if (flags != was)
            {
                SetInt(70, flags, 0);
            }

            return periodicForm;
        }

        /// <summary>
        /// Takes the fit points and the tangents out of a spline fitted with parameters that are no chord lengths (70 1024
        /// with 64, their square roots, or 128, one step each), as AutoCAD 2021 writes one to a DXF: its control points and
        /// knots alone, the flags kept, and it reads it back as fitted that way. Given the fit points, it fits them anew over
        /// the chord lengths: of an open spline through five points so read from its DXF, the control points differed.
        /// False, nothing written, where the record has no fit points or no curve without them.
        /// </summary>
        internal bool WriteWithoutFitPoints()
        {
            Reading runs = Runs();

            if (
                runs.Fit.Count == 0
                || runs.Points.Count == 0
                || runs.Knots.Count != runs.Points.Count + GetInt(71, 3) + 1
            )
            {
                return false;
            }

            WritePoints(11, FitCodes, new List<List<KeyValuePair<int, string>>>(), 74);
            SetGroups(
                new KeyValuePair<int, string>(12, null),
                new KeyValuePair<int, string>(22, null),
                new KeyValuePair<int, string>(32, null),
                new KeyValuePair<int, string>(13, null),
                new KeyValuePair<int, string>(23, null),
                new KeyValuePair<int, string>(33, null)
            );
            return true;
        }

        /// <summary>
        /// Writes a periodic spline in the periodic form, the control points of one period and a knot for each and one for its
        /// end, the flags 1 and 2 set: the form AutoCAD 2021 reads as periodic from a DXF, its clamped record it reads as not.
        /// False, nothing written, where the spline is not periodic or has fit points.
        /// </summary>
        internal bool WritePeriodicForm()
        {
            if (!IsPeriodic || Runs().Fit.Count > 0)
            {
                return false;
            }

            bool rational = RecordRational;

            if (!Nurbs().TryPeriodicForm(out List<double> knots, out List<GeoPoint3> points, out List<double> weights))
            {
                return false;
            }

            WriteNumbers(40, KnotCodes, knots, 72);
            WritePoints(10, ControlCodes, Rewritten(points), 73);

            if (rational)
            {
                WriteNumbers(41, WeightCodes, weights, -1);
            }

            SetInt(70, GetInt(70, 0) | 1 | 2, 0);
            return true;
        }
    }
}
