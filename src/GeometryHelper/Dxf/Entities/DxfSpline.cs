using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// A SPLINE of a DXF file, as AutoCAD's <c>Spline</c>: a NURBS curve of its <see cref="Degree"/>, control points, knots and
    /// weights, in the world, or given by the points it passes through alone.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The control points are groups 10, 20 and 30, the knots 40 and the weights 41, each counted in groups 73, 72 and 41's
    /// count; the fit points 11, 21 and 31, counted in 74. The parameter is AutoCAD's, the knot value: a cubic of five control
    /// points with the knots 0, 0, 0, 0, 1, 2, 2, 2, 2 runs from <see cref="DxfCurve.StartParam"/> 0 to
    /// <see cref="DxfCurve.EndParam"/> 2, and a closed periodic spline from its knot of index degree to that of index count of
    /// its points. A spline given by its fit points alone is walked on the spline <see cref="DxfReader"/> passes through them,
    /// whose parameters are its own.
    /// </para>
    /// <para>
    /// A file of R12 has no SPLINE: <see cref="DxfBlockTableRecord.AppendEntity(DxfEntity)"/> refuses one there.
    /// </para>
    /// </remarks>
    public sealed partial class DxfSpline : DxfCurve
    {
        // The flag of group 70 AutoCAD reads a periodic spline by, and the one it gives the points of the curve at its knots as
        // fit points by where the record holds none (its 17-h).
        private const int PeriodicFlag = 2048;
        private const int FitByKnots = 1024;

        // The flag of group 70 AutoCAD gives a spline its fit data are set on and takes off with its NURBS data (its 17-k, 17-l).
        private const int FitMade = 32;

        // A flag of group 70 AutoCAD 2021 set, with 1024, on its spline of fit points given a knot (70 1288), whose fit points are
        // those at its knots by parameters of its own (its CustomParameterization).
        private const int FitAtKnots = 256;

        // The flag of group 70 AutoCAD 2021 sets while it shows a spline's control frame (CVSHOW).
        private const int ControlFrameShown = 512;

        // The flags of group 70 AutoCAD 2021 writes for fit points given parameters by the square root of the chord (70 1096)
        // and one step each (1160), in place of the 32 of the chord, with no fit points (its D32b run).
        private const int FitBySquareRoot = 64;
        private const int FitByStep = 128;

        // The flags of how fit points are given their parameters, which go with the fit data.
        private const int FitKinds = FitMade | FitBySquareRoot | FitByStep | FitAtKnots;

        // The flags of group 70 AutoCAD 2021 gives a spline whose points lie in one plane (8), and on one line (16 with it).
        private const int PlanarFlag = 8;
        private const int LinearFlag = 16;

        // How far from a plane or a line AutoCAD 2021 took the points of a spline to lie in it: its SPLINE through (0, 0), (10, 10),
        // (20, 0) and (30, 10, z) was saved 70 1064 for a z of 1E-10 and 70 1056 for 2E-10, its control vertices the same (70 8 and 0).
        private const double FlatSlack = DxfCurveTools.AutoCadSlack;

        // The points of Tolerance.Default and the angle within which a seam runs on in one direction: AutoCAD 2021 wrote the
        // flag 2 on its closed splines whose seams turn by 4E-16 of a radian at most, and not on one turned by a hundred-millionth
        // of a degree, 1.75E-10 (its 17-x).
        private static readonly Tolerance SeamTurn = new Tolerance(
            Tolerance.Default.EqualPoint,
            Tolerance.Default.EqualVector,
            1E-12,
            Tolerance.Default.EqualPlanar
        );

        // The groups of AcDbSpline in the order AutoCAD writes them.
        private static readonly IReadOnlyList<int> Order = Array.AsReadOnly(
            new[]
            {
                100,
                210,
                220,
                230,
                70,
                71,
                72,
                73,
                74,
                42,
                43,
                44,
                12,
                22,
                32,
                13,
                23,
                33,
                40,
                41,
                10,
                20,
                30,
                11,
                21,
                31,
            }
        );

        private static readonly IReadOnlyCollection<int> ControlCodes = Array.AsReadOnly(new[] { 10, 20, 30 });

        private static readonly IReadOnlyCollection<int> FitCodes = Array.AsReadOnly(new[] { 11, 21, 31 });

        private static readonly IReadOnlyCollection<int> NormalCodes = Array.AsReadOnly(new[] { 210, 220, 230 });

        private static readonly IReadOnlyCollection<int> KnotCodes = Array.AsReadOnly(new[] { 40 });

        private static readonly IReadOnlyCollection<int> WeightCodes = Array.AsReadOnly(new[] { 41 });

        private static readonly GeoVector3 None = new GeoVector3(0.0, 0.0, 0.0);

        private static readonly DxfTypedValue[] NoGroups = new DxfTypedValue[0];

        /// <summary>
        /// Initializes a spline of degree 3 with no points, as AutoCAD's <c>new Spline()</c>, on layer 0 in no file; give it its
        /// control points, knots and weights.
        /// </summary>
        public DxfSpline()
            : base("SPLINE", Head(3, 0, 1E-10, 1E-10)) { }

        /// <summary>
        /// Initializes a spline of its control points, as AutoCAD's <c>new Spline(degree, rational, closed, periodic,
        /// controlPoints, knots, weights, controlPointTolerance, knotTolerance)</c>, on layer 0 in no file until it is added to one.
        /// </summary>
        /// <param name="degree">The degree, 1 or more.</param>
        /// <param name="rational">Whether the weights are written (flag 4 of group 70).</param>
        /// <param name="closed">Whether it is closed (flag 1); a curve whose ends meet is closed whatever this says, as
        /// <see cref="SetNurbsData"/> writes it.</param>
        /// <param name="periodic">Whether it is periodic as the DXF reference has it (flag 2), the <see cref="DxfNurbsData.Periodic"/>
        /// of its data, which a curve closed round a smooth seam is whatever this says; AutoCAD reads a spline as periodic by the
        /// flag 2048 (<see cref="IsPeriodic"/>), which is not written.</param>
        /// <param name="controlPoints">The control points, in the world.</param>
        /// <param name="knots">The knots, as many as the points and the degree and one.</param>
        /// <param name="weights">The weights, one to each point where the spline is rational; empty or null otherwise.</param>
        /// <param name="controlPointTolerance">The tolerance of the control points (group 43).</param>
        /// <param name="knotTolerance">The tolerance of the knots (group 42).</param>
        /// <exception cref="ArgumentNullException">Thrown when the points or the knots are null.</exception>
        /// <exception cref="ArgumentException">Thrown when a point is not finite, or the counts do not make a spline.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the degree is below 1, or a number is not finite.</exception>
        public DxfSpline(
            int degree,
            bool rational,
            bool closed,
            bool periodic,
            IEnumerable<GeoPoint3> controlPoints,
            IEnumerable<double> knots,
            IEnumerable<double> weights,
            double controlPointTolerance,
            double knotTolerance
        )
            : base(
                "SPLINE",
                Head(
                    degree,
                    (closed ? 1 : 0) | (periodic ? 2 : 0) | (rational ? 4 : 0),
                    knotTolerance,
                    controlPointTolerance
                )
            )
        {
            if (controlPoints == null)
            {
                throw new ArgumentNullException(nameof(controlPoints));
            }

            if (knots == null)
            {
                throw new ArgumentNullException(nameof(knots));
            }

            SetNurbsData(degree, rational, closed, periodic, controlPoints, knots, weights);
        }

        private DxfSpline(DxfItem item)
            : base(item) { }

        #region The spline

        /// <summary>
        /// Gets or sets the degree (group 71), as AutoCAD's <c>Degree</c>; 3 where the record gives none, and 3, the degree of the
        /// cubic AutoCAD fits, for a spline of fit points it reads as that cubic (<see cref="NurbsData"/>): AutoCAD 2021 gave 3
        /// for a record of fit points alone of 71 2 or 5 (its D32 c3-deg2 and c3-deg5).
        /// </summary>
        /// <value>
        /// Set, 1 or more; a spline read as the cubic through its fit points is given that cubic's control points and knots first. A spline of control points is given, with it, a clamped uniform knot vector for the same points over
        /// the span of knots it ran over, as AutoCAD's change of degree gives one, and is no longer periodic (flags 2 and 2048 of
        /// group 70 taken off): a cubic of 5 points made of degree 4 has the knots 0, 0, 0, 0, 0, 1, 1, 1, 1, 1 over its span from 0 to
        /// 1. Its points and weights are kept, so the curve changes with the degree. A spline given by its fit points alone has
        /// its group 71 alone set.
        /// </value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the degree set is below 1.</exception>
        /// <exception cref="ArgumentException">Thrown when the spline has fewer control points than the degree set and one.</exception>
        /// <exception cref="InvalidOperationException">Thrown when set on a spline that is erased.</exception>
        public int Degree
        {
            get => ReadsAsFit(out DxfNurbsData refit) ? refit.Degree : RecordDegree;
            set
            {
                if (value < 1)
                {
                    throw new ArgumentOutOfRangeException(nameof(value), value, "A spline is of degree 1 or more.");
                }

                if (value == Degree)
                {
                    return;
                }

                int count = Points(10).Count;

                if (count == 0 && !ReadsAsFit(out _))
                {
                    SetInt(71, value, 3);
                    return;
                }

                int effectiveCount = ReadsAsFit(out DxfNurbsData fitData) ? fitData.GetControlPoints().Count : count;

                if (effectiveCount < value + 1)
                {
                    throw new ArgumentException(
                        "A spline of degree "
                            + value.ToString(CultureInfo.InvariantCulture)
                            + " has "
                            + (value + 1).ToString(CultureInfo.InvariantCulture)
                            + " control points at least, and this one has "
                            + effectiveCount.ToString(CultureInfo.InvariantCulture)
                            + ".",
                        nameof(value)
                    );
                }

                TakeRefit();
                TakeFitOut();
                count = Points(10).Count;

                double start = 0.0;
                double end = 1.0;
                IReadOnlyList<double> knots = Knots;
                int degree = Degree;

                if (knots.Count == count + degree + 1 && knots[count] > knots[degree])
                {
                    start = knots[degree];
                    end = knots[count];
                }

                var uniform = new List<double>(count + value + 1);

                for (int i = 0; i <= value; i++)
                {
                    uniform.Add(start);
                }

                for (int i = 1; i < count - value; i++)
                {
                    uniform.Add(start + (end - start) * i / (count - value));
                }

                for (int i = 0; i <= value; i++)
                {
                    uniform.Add(end);
                }

                int flags = GetInt(70, 0);
                var head = new List<KeyValuePair<int, string>>
                {
                    new KeyValuePair<int, string>(71, value.ToString(CultureInfo.InvariantCulture)),
                };

                if ((flags & (2 | PeriodicFlag)) != 0)
                {
                    head.Add(
                        new KeyValuePair<int, string>(
                            70,
                            (flags & ~(2 | PeriodicFlag)).ToString(CultureInfo.InvariantCulture)
                        )
                    );
                }

                SetGroups(head.ToArray());
                WriteNumbers(40, KnotCodes, uniform, 72);
            }
        }

        /// <summary>
        /// Gets how many control points the spline has, as AutoCAD's <c>NumControlPoints</c>: its groups 10, or those of the cubic
        /// AutoCAD reads a spline of fit points as (<see cref="NurbsData"/>), 7 for five fit points alone (its D32 c1-fitonly).
        /// </summary>
        public int NumControlPoints =>
            ReadsAsFit(out DxfNurbsData refit) ? refit.GetControlPoints().Count : Runs().Points.Count;

        /// <summary>
        /// Gets how many fit points the spline has, as AutoCAD's <c>NumFitPoints</c>: its groups 11, or where it has none and the
        /// flag 1024 of its group 70 is set, the points of the curve at its knots (<see cref="FitPoints"/>), as AutoCAD 2021
        /// reads them: 5 on its periodic cubic through (0, 0), (30, 0), (30, 15) and (20, 15), saved with 70 3115 and 74 0.
        /// </summary>
        public int NumFitPoints
        {
            get
            {
                Reading runs = Runs();
                int count = runs.Fit.Count;
                return count > 0 || (Whole(runs.First(70), 0) & FitByKnots) == 0 ? count : FitKnots(out _).Count;
            }
        }

        /// <summary>Gets whether the spline has fit points, as AutoCAD's <c>HasFitData</c>: <see cref="NumFitPoints"/> above nought.</summary>
        public bool HasFitData => NumFitPoints > 0;

        /// <summary>
        /// Gets or sets whether the control frame of the spline is shown, "Display CV frame", as AutoCAD's <c>CVSHOW</c> and
        /// <c>CVHIDE</c> set it: the flag 512 of group 70, in a DXF and in a DWG of R2013 and later. A DWG of an older version
        /// has no place for it.
        /// </summary>
        /// <value>
        /// False unless set. AutoCAD 2021 writes the flag to a DXF while it shows the frame (70 1576 for a spline of fit points
        /// of 70 1064) and shows it on a spline of a DWG of R2018 the library writes; it takes none from a DXF, and its own
        /// SAVEAS to DWG in the console kept none.
        /// </value>
        /// <exception cref="InvalidOperationException">Thrown when set on a spline that is erased.</exception>
        public bool DisplayCVFrame
        {
            get => (GetInt(70, 0) & ControlFrameShown) != 0;
            set
            {
                int flags = GetInt(70, 0);
                int wanted = value ? flags | ControlFrameShown : flags & ~ControlFrameShown;

                if (wanted != flags)
                {
                    SetInt(70, wanted, 0);
                }
            }
        }

        /// <summary>Gets whether the spline has neither control points nor fit points, as AutoCAD's <c>IsNull</c>.</summary>
        public bool IsNull => NumControlPoints == 0 && NumFitPoints == 0;

        /// <summary>
        /// Gets whether the spline has weights (flag 4 of group 70), as AutoCAD's <c>IsRational</c>; false for a spline of fit points
        /// AutoCAD reads as the cubic through them (<see cref="NurbsData"/>), as it read the library's cubic through five points
        /// given a weight of 2 (its D32 B0-setweight).
        /// </summary>
        public bool IsRational => !ReadsAsFit(out _) && RecordRational;

        /// <summary>Gets whether the record says the spline lies in a plane (flag 8 of group 70), as AutoCAD's <c>IsPlanar</c>.</summary>
        public override bool IsPlanar => (GetInt(70, 0) & 8) != 0;

        /// <summary>Gets whether the spline is closed (flag 1 of group 70), as AutoCAD's <c>Closed</c>.</summary>
        public override bool Closed => (GetInt(70, 0) & 1) != 0;

        /// <summary>
        /// Gets whether the spline is periodic, as AutoCAD's <c>IsPeriodic</c>: the flag 2048 of group 70, on a curve that runs on
        /// round its seam as one periodic curve. AutoCAD 2021 writes the flag 2 on its closed splines of a smooth seam too and
        /// reads no period from it: its periodic cubic of 70 3115 is periodic, its closed cubic of 70 11 is not, and either is
        /// the other with the flag 2048 alone taken out or put in (its 17-h). Its 2059 with the control point 1 moved down by 5,
        /// or the point 5 up by 5, a corner at the seam, is not periodic (17-n, 17-o).
        /// Those are records as the drawing holds them: of a DXF, AutoCAD reads a clamped record as not periodic and its
        /// periodic form, a knot for each control point of one period and one for its end, as periodic, and so the library
        /// reads and writes it.
        /// </summary>
        /// <value>
        /// The seam is read as AutoCAD's periodic form is made: the curve clamped at its ends, then unclamped at its start and at
        /// its end (The NURBS Book, A12.1), and its first degree of points set against those a period on, each within 1E-10,
        /// AutoCAD's own point tolerance, and 1E-14 of the spline's size (one and its largest coordinate) for rounding, and of
        /// the same weight within 1E-10 of the largest. Such a curve runs on across its seam as smoothly as along its knots
        /// (twice over for a cubic). AutoCAD's own periodic splines are off by 1.3E-15 of their size at most, so that one scaled
        /// to millions or far from the origin stays periodic; of its 2059 of size 61.5 with the control point 1 moved, it read
        /// a seam off by 4.1E-11 as periodic and one off by 4.1E-10 as not (its 17-w), as the library does. A spline of fewer control points than twice the degree and one has no such form, and is not
        /// periodic.
        /// </value>
        public override bool IsPeriodic => (GetInt(70, 0) & PeriodicFlag) != 0 && Seamless();

        /// <summary>Whether the flag 2 of group 70 is set, the periodic of the DXF reference, which the NURBS and fit data carry and the library writes.</summary>
        private bool FlaggedPeriodic => (GetInt(70, 0) & 2) != 0;

        /// <summary>Whether the curve of the control points has a periodic form, as <see cref="IsPeriodic"/> reads it; false where its data make no spline.</summary>
        private bool Seamless()
        {
            if (Points(10).Count == 0)
            {
                return false;
            }

            DxfNurbs nurbs;

            try
            {
                nurbs = Nurbs();
            }
            catch (InvalidOperationException)
            {
                // Data that make no spline have no seam to run on round.
                return false;
            }

            return nurbs.HasPeriodicForm();
        }

        /// <summary>Gets how the spline is given, as AutoCAD's <c>Type</c>: by its fit points where it has some, else by its control points.</summary>
        public DxfSplineType Type => HasFitData ? DxfSplineType.FitPoints : DxfSplineType.ControlPoints;

        /// <summary>
        /// Gets or sets the control points (groups 10, 20, 30), in the world, a new list on each call; their count (73) with them.
        /// A spline of fit points AutoCAD reads as the cubic through them (<see cref="NurbsData"/>) gives that cubic's, as AutoCAD
        /// 2021 gave the cubic's 7 for a record of five fit points whose control point 1 was moved (its D32 c2) or that had none
        /// (c1); its <see cref="Knots"/>, <see cref="Weights"/> (none) and <see cref="Degree"/> (3) go with them.
        /// </summary>
        /// <value>
        /// Set, the record given that cubic first where it is read as one; the points, as many as the knots ask for (their count less the degree and one) and as the weights are where the
        /// spline has some: the knots and weights are not changed with them. <see cref="SetNurbsData"/> sets points of another
        /// count with their knots. A spline of fit points has its fit data taken out with them, as <see cref="SetControlPointAt"/>.
        /// </value>
        /// <exception cref="ArgumentNullException">Thrown when the points set are null.</exception>
        /// <exception cref="ArgumentException">Thrown when a point set is not finite, or their count disagrees with the knots or
        /// the weights, which would leave the spline no spline.</exception>
        /// <exception cref="InvalidOperationException">Thrown when set on a spline that is erased.</exception>
        public IReadOnlyList<GeoPoint3> ControlPoints
        {
            get => ReadsAsFit(out DxfNurbsData refit) ? refit.GetControlPoints() : RecordPoints;
            set
            {
                if (value == null)
                {
                    throw new ArgumentNullException(nameof(value));
                }

                if (SamePoints(value, ControlPoints))
                {
                    return;
                }

                CheckNurbs(Degree, value.Count, Knots, Weights.Count, nameof(value));

                foreach (GeoPoint3 p in value)
                {
                    if (!p.IsValid)
                    {
                        throw new ArgumentException(
                            "A point has to be of finite numbers: " + p + " is not.",
                            nameof(value)
                        );
                    }
                }

                TakeRefit();
                List<List<KeyValuePair<int, string>>> points = Points(10);
                var written = new List<List<KeyValuePair<int, string>>>(value.Count);

                for (int i = 0; i < value.Count; i++)
                {
                    written.Add(Point(10, value[i], i < points.Count ? points[i] : null, nameof(value)));
                }

                WritePoints(10, ControlCodes, written, 73);
                TakeFitOut();
                SettlePlane(value);
            }
        }

        /// <summary>Gets or sets the knots (groups 40), a new list on each call; their count (72) with them.</summary>
        /// <value>
        /// Set, as many as the control points and the degree and one, none going down: a cubic of 5 points has 9. The points are
        /// not changed with them; <see cref="SetNurbsData"/> sets knots of another count with their points. A spline of fit
        /// points has its fit data taken out with them, as <see cref="SetControlPointAt"/>.
        /// </value>
        /// <exception cref="ArgumentNullException">Thrown when the knots set are null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when a knot set is not finite.</exception>
        /// <exception cref="ArgumentException">Thrown when their count disagrees with the control points and the degree, or a
        /// knot is below the one before it, which would leave the spline no spline.</exception>
        /// <exception cref="InvalidOperationException">Thrown when set on a spline that is erased.</exception>
        public IReadOnlyList<double> Knots
        {
            get => ReadsAsFit(out DxfNurbsData refit) ? refit.GetKnots() : RecordKnots;
            set
            {
                if (value == null)
                {
                    throw new ArgumentNullException(nameof(value));
                }

                if (SameNumbers(value, Knots))
                {
                    return;
                }

                CheckNurbs(Degree, NumControlPoints, value, Weights.Count, nameof(value));
                TakeRefit();
                WriteNumbers(40, KnotCodes, value, 72);
                TakeFitOut();
            }
        }

        /// <summary>
        /// Gets or sets the weights (groups 41), a new list on each call: empty for a spline that is not rational, as the file has
        /// none.
        /// </summary>
        /// <value>Set, one to each control point, or none; flag 4 of group 70 said with them.</value>
        /// <exception cref="ArgumentNullException">Thrown when the weights set are null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when a weight set is not above nought.</exception>
        /// <exception cref="ArgumentException">Thrown when the weights are neither none nor one to each control point.</exception>
        /// <exception cref="InvalidOperationException">Thrown when set on a spline that is erased.</exception>
        public IReadOnlyList<double> Weights
        {
            get => ReadsAsFit(out _) ? new List<double>() : RecordWeights;
            set
            {
                if (value == null)
                {
                    throw new ArgumentNullException(nameof(value));
                }

                if (SameNumbers(value, Weights))
                {
                    return;
                }

                foreach (double weight in value)
                {
                    Guard.Positive(weight, nameof(value), "A weight has to be a finite number above nought.");
                }

                CheckNurbs(Degree, NumControlPoints, Knots, value.Count, nameof(value));
                TakeRefit();
                TakeFitOut();
                WriteWeights(value);
            }
        }

        /// <summary>
        /// Gives the spline its whole NURBS data at once, as setting AutoCAD's <c>NurbsData</c> does: degree, flags, control
        /// points, knots and weights, checked together and written in one go, its fit data (fit points and end tangents) taken
        /// out, as the spline is given by its control points from then on. A cubic of 4 points from (0, 0, 0) to (4, 0, 0) takes
        /// the knots 0, 0, 0, 0, 1, 1, 1, 1. A curve whose ends meet (within 1E-3) is written closed, the flag 1 of group 70, and
        /// where it runs on across its seam in the one direction (within 1E-12 of a radian, whatever its size), with the flag 2
        /// as well, whatever <paramref name="closed"/> and <paramref name="periodic"/> say, as AutoCAD 2021 writes one: its
        /// closed cubic of 70 11 given its own data back not periodic, or not closed, was saved 70 11 and read closed (its
        /// 17-k), and with its seam turned by a hundred-millionth of a degree saved 70 9 (17-x); the flags 32 and 1024 of fit data go
        /// with the fit data, its periodic cubic of 70 3115 given its own data back being saved 70 2059.
        /// </summary>
        /// <param name="degree">The degree, 1 or more.</param>
        /// <param name="rational">Whether the weights are written (flag 4 of group 70).</param>
        /// <param name="closed">Whether it is closed (flag 1); a curve whose ends meet is closed whatever this says.</param>
        /// <param name="periodic">Whether it is periodic as the DXF reference has it (flag 2), which a curve closed round a smooth
        /// seam is whatever this says; where it is not, AutoCAD's flag 2048 of a periodic spline (<see cref="IsPeriodic"/>) is
        /// taken off too, and kept as it was where it is.</param>
        /// <param name="controlPoints">The control points, in the world, the degree and one at least.</param>
        /// <param name="knots">The knots, as many as the points and the degree and one, none going down.</param>
        /// <param name="weights">The weights, one to each point above nought where the spline is rational; not read, and may be
        /// null, where it is not.</param>
        /// <exception cref="ArgumentNullException">Thrown when the points or the knots are null, or the weights of a rational spline.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the degree is below 1, or a knot or weight is not finite, or a
        /// weight not above nought.</exception>
        /// <exception cref="ArgumentException">Thrown when a point is not finite, or the counts do not make a spline.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the spline is erased.</exception>
        public void SetNurbsData(
            int degree,
            bool rational,
            bool closed,
            bool periodic,
            IEnumerable<GeoPoint3> controlPoints,
            IEnumerable<double> knots,
            IEnumerable<double> weights
        )
        {
            if (degree < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(degree), degree, "A spline is of degree 1 or more.");
            }

            if (controlPoints == null)
            {
                throw new ArgumentNullException(nameof(controlPoints));
            }

            if (knots == null)
            {
                throw new ArgumentNullException(nameof(knots));
            }

            if (rational && weights == null)
            {
                throw new ArgumentNullException(nameof(weights));
            }

            var points = new List<GeoPoint3>(controlPoints);
            var knotList = new List<double>(knots);
            var weightList = rational ? new List<double>(weights) : new List<double>();

            foreach (double knot in knotList)
            {
                Guard.Finite(knot, nameof(knots), "A knot has to be a finite number.");
            }

            foreach (double weight in weightList)
            {
                Guard.Positive(weight, nameof(weights), "A weight has to be a finite number above nought.");
            }

            if (rational && weightList.Count != points.Count)
            {
                throw new ArgumentException(
                    "A rational spline has a weight for each control point: "
                        + weightList.Count.ToString(CultureInfo.InvariantCulture)
                        + " for "
                        + points.Count.ToString(CultureInfo.InvariantCulture)
                        + ".",
                    nameof(weights)
                );
            }

            if (points.Count < degree + 1)
            {
                throw new ArgumentException(
                    "A spline of degree "
                        + degree.ToString(CultureInfo.InvariantCulture)
                        + " has "
                        + (degree + 1).ToString(CultureInfo.InvariantCulture)
                        + " control points at least, and was given "
                        + points.Count.ToString(CultureInfo.InvariantCulture)
                        + ".",
                    nameof(controlPoints)
                );
            }

            CheckNurbs(degree, points.Count, knotList, weightList.Count, nameof(knots));
            List<List<KeyValuePair<int, string>>> written = Rewritten(points);
            Seam(degree, knotList, points, rational ? weightList : null, out bool meet, out bool smooth);
            // AutoCAD's flag of a periodic spline goes with the flag 2 taken off, and its flags of fit data (32 and 1024) with the
            // fit data; a curve whose ends meet is closed, and has the flag 2 where its seam is smooth, whatever it is given.
            int flags =
                (GetInt(70, 0) & ~7 & ~FitMade & ~FitByKnots & ~(periodic ? 0 : PeriodicFlag))
                | (closed || meet ? 1 : 0)
                | (periodic || smooth ? 2 : 0)
                | (rational ? 4 : 0);
            var normal = new List<KeyValuePair<int, string>>();
            WritePlane(PlaneGroups(points, flags, normal), normal);
            SetInt(71, degree, 3);
            WriteNumbers(40, KnotCodes, knotList, 72);
            WriteNumbers(41, WeightCodes, weightList, -1);
            WritePoints(10, ControlCodes, written, 73);
            RemoveFitData();
        }

        /// <summary>
        /// Whether the curve of NURBS data checked as <see cref="CheckNurbs"/> checks them has its ends meet, within the point
        /// tolerance of <see cref="Tolerance.Default"/>, and runs on across its seam smoothly, leaving its start in the
        /// direction it reaches its end (within 1E-12 of a radian, whatever its size); neither where its knots span nothing.
        /// </summary>
        private static void Seam(
            int degree,
            List<double> knots,
            List<GeoPoint3> points,
            List<double> weights,
            out bool meet,
            out bool smooth
        )
        {
            meet = false;
            smooth = false;

            if (!(knots[points.Count] > knots[degree]))
            {
                return;
            }

            var nurbs = new DxfNurbs(degree, knots, points, weights);
            nurbs.Evaluate(nurbs.Start, out GeoPoint3 start, out GeoVector3 leaving, out _);
            nurbs.EvaluateArriving(nurbs.End, out GeoPoint3 end, out GeoVector3 arriving, out _);
            meet = start.IsEqualTo(end, Tolerance.Default);
            smooth = meet && leaving.IsCodirectionalTo(arriving, SeamTurn);
        }

        /// <summary>
        /// Gets the fit points (groups 11, 21, 31), in the world, a new list on each call; where the record holds none and the
        /// flag 1024 of its group 70 is set, the points of the curve at each of its knots from its start to its end, as AutoCAD
        /// 2021 gives them: (0, 0), (30, 0), (30, 15), (20, 15) and (0, 0) again for its periodic cubic of the knots 0, 30, 45,
        /// 55 and 80, saved with 70 3115 and no fit points.
        /// </summary>
        public IReadOnlyList<GeoPoint3> FitPoints
        {
            get
            {
                List<List<KeyValuePair<int, string>>> points = Points(11);
                return points.Count > 0 || (GetInt(70, 0) & FitByKnots) == 0 ? Read(points) : KnotPoints().AsReadOnly();
            }
        }

        /// <summary>Gets or sets the tolerance the spline is fitted to its fit points within (group 44), as AutoCAD's <c>FitTolerance</c>; nought where the record gives none.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the tolerance set is below nought or not finite.</exception>
        /// <exception cref="InvalidOperationException">Thrown when set on a spline that is erased.</exception>
        public double FitTolerance
        {
            get => GetDouble(44, 0.0);
            set
            {
                Guard.NonNegative(value, nameof(value), "A tolerance has to be a finite number, nought or more.");
                SetDouble(44, value, 0.0);
            }
        }

        /// <summary>
        /// Gets the direction the spline starts in at its first fit point (groups 12, 22, 32), as AutoCAD's <c>StartFitTangent</c>;
        /// of no length where the record gives none. A spline not periodic whose fit points are those at its knots (the flag 1024
        /// and no groups 11) gives its derivative at its start, as AutoCAD 2021 read its own of SqrtChord parameters through five
        /// points, (7.01, -1.77, 0), and its cubic given a knot (70 1288), (1.11, -0.34, 0) (its D32b run).
        /// </summary>
        public GeoVector3 StartFitTangent => EndOfKnotFit(true, out GeoVector3 derivative) ? derivative : Direction(12);

        /// <summary>
        /// Gets the direction the spline ends in at its last fit point (groups 13, 23, 33), as AutoCAD's <c>EndFitTangent</c>; of
        /// no length where the record gives none, and as <see cref="StartFitTangent"/> the derivative at the end of a spline whose
        /// fit points are those at its knots.
        /// </summary>
        public GeoVector3 EndFitTangent => EndOfKnotFit(false, out GeoVector3 derivative) ? derivative : Direction(13);

        /// <summary>
        /// Whether the spline is one not periodic whose fit points are the points at its knots (the flag 1024 of group 70 and no
        /// groups 11 or tangents), and its derivative at its start or as it reaches its end, the tangent AutoCAD gives there.
        /// </summary>
        private bool EndOfKnotFit(bool start, out GeoVector3 derivative)
        {
            derivative = default(GeoVector3);
            int flags = GetInt(70, 0);

            if (
                (flags & FitByKnots) == 0
                || (flags & PeriodicFlag) != 0
                || Points(11).Count > 0
                || GetString(start ? 12 : 13) != null
                || Points(10).Count == 0
            )
            {
                return false;
            }

            DxfNurbs nurbs;

            try
            {
                nurbs = Nurbs();
            }
            catch (InvalidOperationException)
            {
                // Data that make no spline give no tangent at its ends.
                return false;
            }

            if (start)
            {
                nurbs.Evaluate(nurbs.Start, out _, out derivative, out _);
            }
            else
            {
                nurbs.EvaluateArriving(nurbs.End, out _, out derivative, out _);
            }

            return true;
        }

        /// <summary>Gets a control point, as AutoCAD's <c>GetControlPointAt</c>: one of <see cref="ControlPoints"/>.</summary>
        /// <param name="index">The index of the point, from nought.</param>
        /// <returns>The point, in the world.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when there is no point of the index.</exception>
        public GeoPoint3 GetControlPointAt(int index)
        {
            if (!ReadsAsFit(out DxfNurbsData refit))
            {
                List<GeoPoint3> record = Runs().Points;
                CheckIndex(record, index);
                return record[index];
            }

            IReadOnlyList<GeoPoint3> points = refit.GetControlPoints();

            if (index < 0 || index >= points.Count)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(index),
                    index,
                    "The spline has "
                        + points.Count.ToString(CultureInfo.InvariantCulture)
                        + " control points, from nought."
                );
            }

            return points[index];
        }

        /// <summary>
        /// Moves a control point, as AutoCAD's <c>SetControlPointAt</c>: its groups written anew, the others kept. A spline of fit
        /// data has them taken out with it (<see cref="PurgeFitData"/>), as AutoCAD 2021 saved its cubic through five points of
        /// 70 1064 with its control point 2 moved 70 8 and no fit points, its 1067 11 and its 3115 2059: it fits a spline of fit
        /// points anew through them when it reads one, which would put the point back. A point set where it is, to the bit,
        /// changes nothing.
        /// <para>
        /// A spline without fit data whose ends meet and which passes them without a corner or a change of speed stays so, as
        /// AutoCAD 2021 keeps it: of the closed cubic of 8 control points its SPLINE makes, the seam (the first and the last
        /// point, one) takes the second and the seventh along by the same step, and the second or the seventh moved takes the
        /// seam to stand between them again, in the ratio of the end knot spans and weights. One whose ends meet at a corner
        /// has only the point given moved; where that takes its ends apart it is closed no more, as AutoCAD answers
        /// <c>Closed</c> false.
        /// </para>
        /// </summary>
        /// <param name="index">The index of the point, from nought.</param>
        /// <param name="point">Where it is to be, in the world.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when there is no point of the index.</exception>
        /// <exception cref="ArgumentException">Thrown when a coordinate is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the spline is erased.</exception>
        public void SetControlPointAt(int index, GeoPoint3 point)
        {
            GeoPoint3 was = GetControlPointAt(index);

            if (point.IsValid && Same(was.X, point.X) && Same(was.Y, point.Y) && Same(was.Z, point.Z))
            {
                return;
            }

            if (point.IsValid && AtSeamOfEndsThatMeet(index))
            {
                MoveAtSeam(new[] { new KeyValuePair<int, GeoPoint3>(index, point) }, nameof(point));
                return;
            }

            TakeRefit();
            List<List<KeyValuePair<int, string>>> points = Points(10);
            points[index] = Point(10, point, points[index], nameof(point));
            WritePoints(10, ControlCodes, points, 73);
            TakeFitOut();

            if (!KeepsItsPlane(points, index, point))
            {
                SettlePlane(Read(points));
            }
        }

        /// <summary>Whether a control point is one of the two at either end of a spline whose ends meet, which a move there is about.</summary>
        private bool AtSeamOfEndsThatMeet(int index)
        {
            int n = NumControlPoints;

            // The points are read only for a move at an end: one inside costs what it did.
            if (n < 2 || index > 1 && index < n - 2)
            {
                return false;
            }

            IReadOnlyList<GeoPoint3> points = ControlPoints;

            // A periodic spline of one period (GetGripPoints) is moved by the points of its period, not by these.
            return points[0].IsEqualTo(points[n - 1], Tolerance.Default)
                && !(IsPeriodic && TryPeriod(out _, out _, out _));
        }

        /// <summary>
        /// Moves control points of a spline whose ends meet to the points given, each in turn from where the ones before left
        /// the others, as AutoCAD 2021 moves grips and sets a point: a smooth seam kept smooth, and a spline flagged closed
        /// whose ends part closed no more.
        /// </summary>
        private void MoveAtSeam(IReadOnlyList<KeyValuePair<int, GeoPoint3>> moves, string parameterName)
        {
            var moved = new List<GeoPoint3>(ControlPoints);
            var changed = new bool[moved.Count];
            bool fitted = HasFitData;
            int degree = Degree;
            IReadOnlyList<double> knots = Knots;
            IReadOnlyList<double> weights = IsRational ? Weights : null;

            void Set(int index, GeoPoint3 point)
            {
                moved[index] = point;
                changed[index] = true;
            }

            foreach (KeyValuePair<int, GeoPoint3> move in moves)
            {
                int index = move.Key;
                GeoPoint3 target = move.Value;
                int n = moved.Count;

                if (
                    (index > 1 && index < n - 2)
                    || fitted
                    || !HasSmoothSeam(moved, degree, knots, weights, out double share)
                )
                {
                    Set(index, target);
                }
                else if (index == 0 || index == n - 1)
                {
                    GeoVector3 step = target - moved[index];
                    Set(1, moved[1] + step);
                    Set(n - 2, moved[n - 2] + step);
                    Set(0, target);
                    Set(n - 1, target);
                }
                else
                {
                    Set(index, target);
                    GeoPoint3 seam = moved[n - 2] + (moved[1] - moved[n - 2]) * share;
                    Set(0, seam);
                    Set(n - 1, seam);
                }
            }

            TakeRefit();
            List<List<KeyValuePair<int, string>>> points = Points(10);

            for (int i = 0; i < points.Count && i < moved.Count; i++)
            {
                if (changed[i])
                {
                    points[i] = Point(10, moved[i], points[i], parameterName);
                }
            }

            WritePoints(10, ControlCodes, points, 73);
            TakeFitOut();
            SettlePlane(moved);

            if (Closed && !moved[0].IsEqualTo(moved[moved.Count - 1], Tolerance.Default))
            {
                SetInt(70, GetInt(70, 0) & ~(1 | 2 | PeriodicFlag), 0);
            }
        }

        /// <summary>
        /// Whether the first control point of a spline whose ends meet is the last and the curve passes it without a corner or
        /// a change of speed, and where that point stands on the way from the last point but one to the second.
        /// </summary>
        private static bool HasSmoothSeam(
            List<GeoPoint3> points,
            int degree,
            IReadOnlyList<double> knots,
            IReadOnlyList<double> weights,
            out double share
        )
        {
            share = 0.0;
            int n = points.Count;

            if (
                degree < 2
                || n < 4
                || knots.Count < n + degree + 1
                || !points[0].IsEqualTo(points[n - 1], Tolerance.Default)
            )
            {
                return false;
            }

            double first = knots[degree + 1] - knots[degree];
            double last = knots[n] - knots[n - 1];

            if (!(first > 0.0) || !(last > 0.0))
            {
                return false;
            }

            bool rational = weights != null && weights.Count == n;
            double leaving = (rational ? weights[1] / weights[0] : 1.0) / first;
            double arriving = (rational ? weights[n - 2] / weights[n - 1] : 1.0) / last;
            GeoVector3 away = (points[1] - points[0]) * leaving;
            GeoVector3 into = (points[0] - points[n - 2]) * arriving;

            // The two derivatives the same to a part in 1E9.
            if (!(away.Subtract(into).Length <= 1E-9 * (away.Length + into.Length)))
            {
                return false;
            }

            share = leaving / (arriving + leaving);
            return true;
        }

        /// <summary>
        /// Whether a spline the record says lies in a plane (flag 8, not 16) by the normal it gives is still flagged as a settling
        /// of all its points would flag it with a control point moved to <paramref name="point"/>. The flags were set with every
        /// point within <see cref="FlatSlack"/> of the plane through the first point square to that normal, so a point other than
        /// the first moved to within the slack of that plane leaves them so; and it leaves the spline not straight where the point
        /// is off the line through the first point and another that stays, so that only the first point and one other are read.
        /// A move of the first point, or one that leaves the plane or may make the points one line, is settled from all of them.
        /// </summary>
        private bool KeepsItsPlane(List<List<KeyValuePair<int, string>>> points, int index, GeoPoint3 point)
        {
            GeoVector3 normal = Direction(210);
            double length = normal.Length;

            if (
                (GetInt(70, 0) & (PlanarFlag | LinearFlag)) != PlanarFlag
                || index == 0
                || points.Count < 3
                || !(length > 0.0)
                || double.IsInfinity(length)
            )
            {
                return false;
            }

            GeoPoint3 first = Read(new List<List<KeyValuePair<int, string>>> { points[0] })[0];
            GeoVector3 moved = first.GetVectorTo(point);

            if (!(Math.Abs(moved.DotProduct(normal)) <= FlatSlack * length))
            {
                return false;
            }

            GeoPoint3 other = Read(new List<List<KeyValuePair<int, string>>> { points[index == 1 ? 2 : 1] })[0];
            GeoVector3 along = first.GetVectorTo(other);
            double reach = along.Length;

            if (!(reach > FlatSlack) || double.IsInfinity(reach))
            {
                return false;
            }

            GeoVector3 off = moved.Subtract(along.Multiply(moved.DotProduct(along) / (reach * reach)));
            return off.Length > FlatSlack;
        }

        /// <summary>
        /// Takes the fit data out of a spline that has some, fit points (groups 11) or the flags 1024 or 32 of fit data, whose
        /// control points or knots were changed: AutoCAD 2021 saved its 3115 so changed 2059 and its 1067 11 (its D32 run).
        /// </summary>
        private void TakeFitOut()
        {
            if (Points(11).Count > 0 || (GetInt(70, 0) & (FitByKnots | FitKinds)) != 0)
            {
                RemoveFitData();
            }
        }

        /// <summary>Gets a fit point, as AutoCAD's <c>GetFitPointAt</c>: one of <see cref="FitPoints"/>.</summary>
        /// <param name="index">The index of the point, from nought.</param>
        /// <returns>The point, in the world.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when there is no point of the index.</exception>
        public GeoPoint3 GetFitPointAt(int index)
        {
            Reading runs = Runs();

            if (runs.Fit.Count > 0 || (Whole(runs.First(70), 0) & FitByKnots) == 0)
            {
                CheckIndex(runs.Fit, index);
                return runs.Fit[index];
            }

            List<GeoPoint3> atKnots = KnotPoints();

            if (index < 0 || index >= atKnots.Count)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(index),
                    index,
                    "The spline has "
                        + atKnots.Count.ToString(CultureInfo.InvariantCulture)
                        + " such points, from nought."
                );
            }

            return atKnots[index];
        }

        /// <summary>Gets the weight of a control point, as AutoCAD's <c>WeightAt</c>: 1 for every point of a spline that is not rational.</summary>
        /// <param name="index">The index of the point, from nought.</param>
        /// <returns>The weight.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when there is no point of the index.</exception>
        public double WeightAt(int index)
        {
            GetControlPointAt(index);
            IReadOnlyList<double> weights = Weights;
            return index < weights.Count ? weights[index] : 1.0;
        }

        /// <summary>
        /// Sets the weight of a control point, as AutoCAD's <c>SetWeightAt</c>: a spline that was not rational is made so, every
        /// other point weighing 1.
        /// </summary>
        /// <param name="index">The index of the point, from nought.</param>
        /// <param name="weight">The weight, above nought.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when there is no point of the index, or the weight is not above nought.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the spline is erased.</exception>
        public void SetWeightAt(int index, double weight)
        {
            Guard.Positive(weight, nameof(weight), "A weight has to be a finite number above nought.");
            int count = NumControlPoints;

            if (index < 0 || index >= count)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(index),
                    index,
                    "The spline has " + count.ToString(CultureInfo.InvariantCulture) + " control points, from nought."
                );
            }

            if (Same(weight, WeightAt(index)) && (IsRational || weight == 1.0))
            {
                return;
            }

            TakeRefit();
            var weights = new List<double>(Weights);

            while (weights.Count < count)
            {
                weights.Add(1.0);
            }

            weights[index] = weight;
            Weights = weights;
        }

        /// <summary>
        /// Inserts a knot, as AutoCAD's <c>InsertKnot</c>, by Boehm's rule: one control point more, the curve the same. A spline
        /// with weights has them carried too. A spline of fit points has them taken out and its fit points read at its knots
        /// from then on (the flag 1024), as AutoCAD 2021 saved its cubic through five points given the knot 72.27: 70 1288, 8
        /// control points and the 6 points at its knots as fit points, where the 5 fit points left in it would fit anew of 7.
        /// </summary>
        /// <param name="param">The knot, inside the spline's domain, from <see cref="DxfCurve.StartParam"/> to <see cref="DxfCurve.EndParam"/>.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the knot is outside the domain, or not finite.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the spline has no control points, its data do not make a spline, or it is erased.</exception>
        public void InsertKnot(double param)
        {
            Guard.Finite(param, nameof(param), "A knot has to be a finite number.");

            if (Points(10).Count == 0)
            {
                throw new InvalidOperationException(
                    "A spline given by its fit points alone has no knots of its own to insert one into."
                );
            }

            TakeRefit();
            IReadOnlyList<GeoPoint3> points = ControlPoints;

            DxfNurbs nurbs = Nurbs();

            if (param < nurbs.Start || param > nurbs.End)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(param),
                    param,
                    "The knot lies outside the spline, which runs from "
                        + nurbs.Start.ToString("R", CultureInfo.InvariantCulture)
                        + " to "
                        + nurbs.End.ToString("R", CultureInfo.InvariantCulture)
                        + "."
                );
            }

            int p = Degree;
            var u = new List<double>(Knots);
            bool rational = IsRational;
            IReadOnlyList<double> weights = Weights;
            int k = p;

            if (u.FindAll(x => x == param).Count >= p)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(param),
                    param,
                    "The knot stands as many times as the degree already: one more would break the curve."
                );
            }

            while (k + 1 < points.Count && u[k + 1] <= param)
            {
                k++;
            }

            var h = new List<double[]>(points.Count + 1);

            for (int i = 0; i < points.Count; i++)
            {
                double w = rational ? weights[i] : 1.0;
                h.Add(new[] { points[i].X * w, points[i].Y * w, points[i].Z * w, w });
            }

            var inserted = new List<double[]>(points.Count + 1);

            for (int i = 0; i <= points.Count; i++)
            {
                if (i <= k - p)
                {
                    inserted.Add(h[i]);
                }
                else if (i > k)
                {
                    inserted.Add(h[i - 1]);
                }
                else
                {
                    double a = (param - u[i]) / (u[i + p] - u[i]);
                    var q = new double[4];

                    for (int c = 0; c < 4; c++)
                    {
                        q[c] = (1.0 - a) * h[i - 1][c] + a * h[i][c];
                    }

                    inserted.Add(q);
                }
            }

            u.Insert(k + 1, param);
            var newPoints = new List<GeoPoint3>(inserted.Count);
            var newWeights = new List<double>(inserted.Count);

            foreach (double[] q in inserted)
            {
                newPoints.Add(new GeoPoint3(q[0] / q[3], q[1] / q[3], q[2] / q[3]));
                newWeights.Add(q[3]);
            }

            WriteNumbers(40, KnotCodes, u, 72);
            WritePoints(10, ControlCodes, Rewritten(newPoints), 73);
            SettlePlane(newPoints);

            if (rational)
            {
                WriteNumbers(41, WeightCodes, newWeights, -1);
            }

            if (Points(11).Count > 0 || (GetInt(70, 0) & FitByKnots) != 0)
            {
                // Its fit points at its knots from then on, as AutoCAD saved its cubic through five points given a knot: 70 1288,
                // the flags 1024 and 256 with no fit points, the 32 taken off (its 1067 1291, its 3115 3339). Fit points left in
                // AutoCAD would fit anew, of one control point fewer.
                RemoveFitData();
                SetInt(70, GetInt(70, 0) | FitByKnots | FitAtKnots, 0);
            }
        }

        /// <summary>
        /// Takes the fit data out, as AutoCAD's <c>PurgeFitData</c>: the fit points, their count, and the tangents at the ends; the
        /// spline is given by its control points from then on, the flag 1024 of its group 70, by which AutoCAD gives the points at
        /// its knots as fit points, and the flag 32 taken off too, as AutoCAD 2021 saved its cubic through five points of 70 1064
        /// purged 70 8. A spline AutoCAD reads as the cubic through its fit points (<see cref="NurbsData"/>) keeps that cubic's
        /// control points; one with no control points keeps its fit points.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the spline is erased.</exception>
        public void PurgeFitData()
        {
            if (Points(10).Count == 0)
            {
                return;
            }

            TakeRefit();
            RemoveFitData();
        }

        /// <summary>
        /// Takes the fit points, their count, the tangents at the ends and the flags 1024, 32, 64, 128 and 256 of fit data out, as
        /// AutoCAD 2021 saved its cubic of 70 1064 purged 70 8 (its D32 B0-purge); nothing where there are none.
        /// </summary>
        private void RemoveFitData()
        {
            int flags = GetInt(70, 0);

            if ((flags & (FitByKnots | FitKinds)) != 0)
            {
                SetInt(70, flags & ~(FitByKnots | FitKinds), 0);
            }

            if (Points(11).Count == 0 && GetString(12) == null && GetString(13) == null && GetInt(74, 0) == 0)
            {
                return;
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
        }

        /// <summary>
        /// The flags 8 and 16 of group 70 and the normal (210, 220, 230) AutoCAD 2021 writes of the plane the points of a spline lie
        /// in, as it writes them each time the points are given: the flag 8 and the normal where they all lie in one plane, within
        /// 1E-10, and the flag 16 as well where they lie on one line; neither where they do not, the normal taken out. Its SPLINE
        /// through (0, -20), (10, -10), (20, -20) and (30, -10) was saved 70 1064 with the normal (0, 0, 1), where the library
        /// saved 1056. A normal the record has that the points still lie square to is kept. The flags go in <paramref name="flags"/>,
        /// which is returned; the three groups of the normal, or of their going, are added to <paramref name="groups"/> where they
        /// differ from the record's.
        /// </summary>
        private int PlaneGroups(IReadOnlyList<GeoPoint3> points, int flags, List<KeyValuePair<int, string>> groups)
        {
            // The groups 210, 220 and 230 as the record has them, found in one pass over it; a record not flagged planar is
            // taken to have none, and gives a spline of new points its normal without the pass.
            var held = new string[3];
            var number = new double[3];

            foreach (DxfTypedValue group in (GetInt(70, 0) & PlanarFlag) != 0 ? GetOwnGroups(0) : NoGroups)
            {
                int axis =
                    group.TypeCode == 210 ? 0
                    : group.TypeCode == 220 ? 1
                    : group.TypeCode == 230 ? 2
                    : -1;

                if (axis >= 0 && held[axis] == null)
                {
                    held[axis] = group.Value;
                    Numbers.TryRead(group.Value, out number[axis]);
                }
            }

            bool planar = DxfCurveTools.TryPlane(
                points,
                new GeoVector3(number[0], number[1], number[2]),
                FlatSlack,
                true,
                out GeoVector3 normal,
                out bool linear
            );
            double[] axes = { normal.X + 0.0, normal.Y + 0.0, normal.Z + 0.0 };

            bool differs = false;

            for (int i = 0; i < axes.Length; i++)
            {
                differs |= planar ? held[i] == null || !Same(axes[i], number[i]) : held[i] != null;
            }

            if (differs)
            {
                for (int i = 0; i < axes.Length; i++)
                {
                    groups.Add(new KeyValuePair<int, string>(210 + 10 * i, planar ? Numbers.Exact(axes[i]) : null));
                }
            }

            return (flags & ~(PlanarFlag | LinearFlag)) | (planar ? PlanarFlag : 0) | (linear ? LinearFlag : 0);
        }

        /// <summary>Writes the flags of group 70 where they differ from the record's and the groups of the normal as <see cref="PlaneGroups"/> gives them, the normal in one writing.</summary>
        private void WritePlane(int flags, List<KeyValuePair<int, string>> normal)
        {
            if (flags != GetInt(70, 0))
            {
                SetInt(70, flags, 0);
            }

            if (normal.Count > 0 && normal[0].Value != null)
            {
                ReplaceGroups(0, NormalCodes, normal.ToArray());
            }
            else
            {
                SetGroups(normal.ToArray());
            }
        }

        /// <summary>Settles the flags and the normal of a spline whose control points were given, as <see cref="PlaneGroups"/> says.</summary>
        private void SettlePlane(IReadOnlyList<GeoPoint3> points)
        {
            var normal = new List<KeyValuePair<int, string>>();
            WritePlane(PlaneGroups(points, GetInt(70, 0), normal), normal);
        }

        /// <summary>
        /// Whether the control points lie in a plane, and its normal, for the offsets, the area and the flattening of the spline:
        /// its own normal (210) where they lie square to it, else that of the plane they lie in, as
        /// <see cref="DxfCurveTools.TryPlane(IReadOnlyList{GeoPoint3}, GeoVector3, out GeoVector3)"/> gives it. A straight spline
        /// (flag 16) is given the plane through it nearest the floor, as before the library wrote AutoCAD's vertical one in 210.
        /// </summary>
        private bool TryPlane(IReadOnlyList<GeoPoint3> points, out GeoVector3 normal) =>
            DxfCurveTools.TryPlane(
                points,
                (GetInt(70, 0) & LinearFlag) != 0 ? default(GeoVector3) : Direction(210),
                out normal
            );

        /// <summary>
        /// The points of the curve of the control points at each of its knots from its start to its end, a knot standing more
        /// than once taken once, as <see cref="UpdateFitData"/> writes them; none where the spline has no control points, or its
        /// data make no spline.
        /// </summary>
        private List<GeoPoint3> KnotPoints()
        {
            List<double> knots = FitKnots(out DxfNurbs nurbs);
            return nurbs == null ? new List<GeoPoint3>() : knots.ConvertAll(nurbs.PointAt);
        }

        /// <summary>The knots <see cref="KnotPoints"/> stands its points at, and the curve of the control points; none and null where there is none.</summary>
        private List<double> FitKnots(out DxfNurbs nurbs)
        {
            var knots = new List<double>();
            nurbs = null;

            if (Points(10).Count == 0)
            {
                return knots;
            }

            try
            {
                nurbs = Nurbs();
            }
            catch (InvalidOperationException)
            {
                // Data that make no spline give no curve to stand fit points on, as they give no NURBS data to read.
                return knots;
            }

            double last = double.NaN;

            foreach (double knot in RecordKnots)
            {
                if (knot >= nurbs.Start && knot <= nurbs.End && !Same(knot, last))
                {
                    knots.Add(knot);
                    last = knot;
                }
            }

            return knots;
        }

        /// <summary>The groups of points to be written, those of the points the spline has kept where a coordinate is the same to the bit.</summary>
        private List<List<KeyValuePair<int, string>>> Rewritten(IReadOnlyList<GeoPoint3> points)
        {
            List<List<KeyValuePair<int, string>>> was = Points(10);
            var written = new List<List<KeyValuePair<int, string>>>(points.Count);

            for (int i = 0; i < points.Count; i++)
            {
                written.Add(Point(10, points[i], i < was.Count ? was[i] : null, "controlPoints"));
            }

            return written;
        }

        /// <summary>Whether two lists of numbers are the same, number for number to the bit.</summary>
        private static bool SameNumbers(IReadOnlyList<double> a, IReadOnlyList<double> b)
        {
            if (a.Count != b.Count)
            {
                return false;
            }

            for (int i = 0; i < a.Count; i++)
            {
                if (!Same(a[i], b[i]))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Whether two lists of points are the same, coordinate for coordinate to the bit.</summary>
        private static bool SamePoints(IReadOnlyList<GeoPoint3> a, IReadOnlyList<GeoPoint3> b)
        {
            if (a.Count != b.Count)
            {
                return false;
            }

            for (int i = 0; i < a.Count; i++)
            {
                if (!Same(a[i].X, b[i].X) || !Same(a[i].Y, b[i].Y) || !Same(a[i].Z, b[i].Z))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Writes the weights and says with flag 4 of group 70 whether there are any.</summary>
        private void WriteWeights(IReadOnlyList<double> weights)
        {
            WriteNumbers(41, WeightCodes, weights, -1);
            int flags = GetInt(70, 0);
            SetInt(70, weights.Count > 0 ? flags | 4 : flags & ~4, 0);
        }

        /// <summary>
        /// Refuses NURBS data whose counts disagree: knots as many as the control points and the degree and one, none going
        /// down, and the weights none or one to each point. A spline of no control points, no knots and no weights, as one given
        /// by its fit points alone, is let be.
        /// </summary>
        /// <exception cref="ArgumentException">Thrown when the counts disagree.</exception>
        private static void CheckNurbs(
            int degree,
            int points,
            IReadOnlyList<double> knots,
            int weights,
            string parameter
        )
        {
            if (points == 0 && knots.Count == 0 && weights == 0)
            {
                return;
            }

            if (knots.Count != points + degree + 1)
            {
                throw new ArgumentException(
                    "A spline of degree "
                        + degree.ToString(CultureInfo.InvariantCulture)
                        + " and "
                        + points.ToString(CultureInfo.InvariantCulture)
                        + " control points has "
                        + (points + degree + 1).ToString(CultureInfo.InvariantCulture)
                        + " knots, and would have "
                        + knots.Count.ToString(CultureInfo.InvariantCulture)
                        + ": set them together with SetNurbsData.",
                    parameter
                );
            }

            if (weights != 0 && weights != points)
            {
                throw new ArgumentException(
                    "A spline has a weight for each control point or none, and would have "
                        + weights.ToString(CultureInfo.InvariantCulture)
                        + " for "
                        + points.ToString(CultureInfo.InvariantCulture)
                        + ".",
                    parameter
                );
            }

            for (int i = 1; i < knots.Count; i++)
            {
                if (!(knots[i] >= knots[i - 1]))
                {
                    throw new ArgumentException(
                        "The knots of a spline do not go down, and the knot "
                            + i.ToString(CultureInfo.InvariantCulture)
                            + " would be below the one before it.",
                        parameter
                    );
                }
            }
        }

        #endregion

        #region The curve

        /// <summary>Gets the parameter at the start: the knot of index degree, as AutoCAD's.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the spline's data do not make a spline.</exception>
        public override double StartParam => Nurbs().Start;

        /// <summary>Gets the parameter at the end: the knot of index count of the control points, as AutoCAD's.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the spline's data do not make a spline.</exception>
        public override double EndParam => Nurbs().End;

        /// <summary>
        /// Gets the area the spline encloses in the plane it lies in, as AutoCAD's <c>vlax-curve-getArea</c> gives it: by
        /// Green's theorem over its pieces with the origin shifted to its first control point, an open spline taken as closed
        /// by the chord from its end to its start. It is the size of the signed sum, so the lobes of a spline that crosses
        /// itself or its closing chord cancel (a figure eight gives about 0, where the <c>AREA</c> command adds them); nought
        /// where the spline does not lie in one plane or its data do not make a spline.
        /// </summary>
        public override double Area
        {
            get
            {
                DxfNurbs nurbs;

                try
                {
                    nurbs = Nurbs();
                }
                catch (InvalidOperationException)
                {
                    return 0.0;
                }

                if (!TryPlane(nurbs.ControlPoints, out GeoVector3 normal))
                {
                    return 0.0;
                }

                OcsAxes(normal, out GeoVector3 u, out GeoVector3 v);
                return nurbs.Area(u, v);
            }
        }

        /// <summary>Gets the point at a parameter, a knot value, as AutoCAD's <c>GetPointAtParameter</c>.</summary>
        /// <param name="value">The parameter, from <see cref="StartParam"/> to <see cref="EndParam"/>.</param>
        /// <returns>The point.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the parameter is past either end.</exception>
        public override GeoPoint3 GetPointAtParameter(double value)
        {
            DxfNurbs nurbs = Nurbs();
            Within(value - nurbs.Start, nurbs.End - nurbs.Start, nameof(value));
            return nurbs.PointAt(value);
        }

        /// <summary>Gets the parameter at a point of the spline, as AutoCAD's <c>GetParameterAtPoint</c>.</summary>
        /// <param name="point">The point, within the point tolerance of the spline.</param>
        /// <returns>The parameter.</returns>
        /// <exception cref="ArgumentException">Thrown when the point is not on the spline.</exception>
        public override double GetParameterAtPoint(GeoPoint3 point) => ParameterOn(Nurbs(), point);

        /// <summary>Gets the length along the spline from its start to a parameter, as AutoCAD's <c>GetDistanceAtParameter</c>.</summary>
        /// <param name="value">The parameter, from <see cref="StartParam"/> to <see cref="EndParam"/>.</param>
        /// <returns>The distance.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the parameter is past either end.</exception>
        public override double GetDistanceAtParameter(double value)
        {
            DxfNurbs nurbs = Nurbs();
            Within(value - nurbs.Start, nurbs.End - nurbs.Start, nameof(value));
            return nurbs.LengthTo(value);
        }

        /// <summary>Gets the parameter at a length along the spline from its start, as AutoCAD's <c>GetParameterAtDistance</c>.</summary>
        /// <param name="dist">The distance, from nought to the spline's length.</param>
        /// <returns>The parameter.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the distance is past either end.</exception>
        public override double GetParameterAtDistance(double dist)
        {
            DxfNurbs nurbs = Nurbs();
            Within(dist, nurbs.Length, nameof(dist));
            return nurbs.ParameterAtLength(dist);
        }

        /// <summary>Gets the length along the spline from its start to a point of it, as AutoCAD's <c>GetDistAtPoint</c>.</summary>
        /// <param name="point">The point, within the point tolerance of the spline.</param>
        /// <returns>The distance.</returns>
        /// <exception cref="ArgumentException">Thrown when the point is not on the spline.</exception>
        public override double GetDistAtPoint(GeoPoint3 point)
        {
            DxfNurbs nurbs = Nurbs();
            return nurbs.LengthTo(ParameterOn(nurbs, point));
        }

        /// <summary>Gets the point at a length along the spline from its start, as AutoCAD's <c>GetPointAtDist</c>.</summary>
        /// <param name="value">The distance, from nought to the spline's length.</param>
        /// <returns>The point.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the distance is past either end.</exception>
        public override GeoPoint3 GetPointAtDist(double value)
        {
            DxfNurbs nurbs = Nurbs();
            Within(value, nurbs.Length, nameof(value));
            return nurbs.PointAt(nurbs.ParameterAtLength(value));
        }

        /// <summary>Gets the point of the spline nearest a point, as AutoCAD's <c>GetClosestPointTo</c>: of the least parameter where two are as near.</summary>
        /// <param name="givenPoint">The point.</param>
        /// <param name="extend">Not read: the spline is taken as it is.</param>
        /// <returns>The nearest point.</returns>
        public override GeoPoint3 GetClosestPointTo(GeoPoint3 givenPoint, bool extend)
        {
            Nurbs().Closest(givenPoint, out GeoPoint3 nearest);
            return nearest;
        }

        /// <summary>Gets the derivative of the point by the knot parameter, as AutoCAD's <c>GetFirstDerivative</c>.</summary>
        /// <param name="value">The parameter, from <see cref="StartParam"/> to <see cref="EndParam"/>.</param>
        /// <returns>The derivative.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the parameter is past either end.</exception>
        public override GeoVector3 GetFirstDerivative(double value)
        {
            DxfNurbs nurbs = Nurbs();
            Within(value - nurbs.Start, nurbs.End - nurbs.Start, nameof(value));
            nurbs.Evaluate(value, out _, out GeoVector3 first, out _);
            return first;
        }

        /// <summary>Gets the second derivative of the point by the knot parameter, as AutoCAD's <c>GetSecondDerivative</c>.</summary>
        /// <param name="value">The parameter, from <see cref="StartParam"/> to <see cref="EndParam"/>.</param>
        /// <returns>The second derivative.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the parameter is past either end.</exception>
        public override GeoVector3 GetSecondDerivative(double value)
        {
            DxfNurbs nurbs = Nurbs();
            Within(value - nurbs.Start, nurbs.End - nurbs.Start, nameof(value));
            nurbs.Evaluate(value, out _, out _, out GeoVector3 second);
            return second;
        }

        /// <summary>
        /// Turns the spline to run from its end to its start, as AutoCAD's <c>ReverseCurve</c>: its control points, weights and fit
        /// points in the other order, each knot u made a + b - u of the first and last and their order turned, the tangents at
        /// the ends swapped and turned.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the spline is erased.</exception>
        public override void ReverseCurve()
        {
            List<List<KeyValuePair<int, string>>> points = Points(10);
            List<List<KeyValuePair<int, string>>> fit = Points(11);
            IReadOnlyList<double> knots = RecordKnots;
            var weights = new List<double>(RecordWeights);
            GeoVector3 start = Direction(12);
            GeoVector3 end = Direction(13);
            bool hasStart = GetString(12) != null || GetString(22) != null || GetString(32) != null;
            bool hasEnd = GetString(13) != null || GetString(23) != null || GetString(33) != null;
            points.Reverse();
            fit.Reverse();
            weights.Reverse();
            var reversed = new List<double>(knots.Count);

            for (int i = knots.Count - 1; i >= 0; i--)
            {
                reversed.Add(knots[0] + knots[knots.Count - 1] - knots[i]);
            }

            WritePoints(10, ControlCodes, points, 73);
            WritePoints(11, FitCodes, fit, 74);
            WriteNumbers(40, KnotCodes, reversed, 72);

            if (weights.Count > 0)
            {
                WriteNumbers(41, WeightCodes, weights, -1);
            }

            var tangents = new List<KeyValuePair<int, string>>();

            if (hasEnd)
            {
                tangents.AddRange(PointGroups(12, new GeoPoint3(-end.X, -end.Y, -end.Z), new GeoPoint3(0.0, 0.0, 0.0)));
            }

            if (hasStart)
            {
                tangents.AddRange(
                    PointGroups(13, new GeoPoint3(-start.X, -start.Y, -start.Z), new GeoPoint3(0.0, 0.0, 0.0))
                );
            }

            if (hasStart && !hasEnd)
            {
                tangents.AddRange(
                    new[]
                    {
                        new KeyValuePair<int, string>(12, null),
                        new KeyValuePair<int, string>(22, null),
                        new KeyValuePair<int, string>(32, null),
                    }
                );
            }

            if (hasEnd && !hasStart)
            {
                tangents.AddRange(
                    new[]
                    {
                        new KeyValuePair<int, string>(13, null),
                        new KeyValuePair<int, string>(23, null),
                        new KeyValuePair<int, string>(33, null),
                    }
                );
            }

            SetGroups(tangents.ToArray());
        }

        /// <summary>
        /// Gets the spline as the library's, as AutoCAD's <c>GetGeCurve</c> and the AutoCAD bridge's <c>ToGeoSpline3</c> give
        /// it: the shape <see cref="DxfEntity.GetGeometry"/> gives, to the bit, of its degree, knots, weights and control points,
        /// one whose knots are not clamped clamped by knot insertion, and one of fit points alone the cubic AutoCAD 2021 fits
        /// through them. The cubic with the control points (0, 0, 0), (100, 150, 0), (200, 150, 0) and (300, 0, 0) is the
        /// <see cref="GeoSpline3"/> of those points and the knots 0, 0, 0, 0, 1, 1, 1, 1.
        /// </summary>
        /// <returns>The spline, in world coordinates.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the reader reads no spline of the record (one it does not take,
        /// or a number that is not finite), or the spline is erased.</exception>
        public GeoSpline3 ToGeoSpline3() => ShapeAs<GeoSpline3>(nameof(ToGeoSpline3), false, Tolerance.Default);

        /// <summary>
        /// Gets the spline in the plane, as <see cref="DxfReader"/> reads it with <see cref="DxfReadOptions.PlanAs2D"/> within
        /// the default tolerance: the cubic above is the <see cref="GeoSpline2"/> of the control points (0, 0), (100, 150),
        /// (200, 150) and (300, 0). One with a control point at a height does not lie on the floor, and is refused.
        /// </summary>
        /// <returns>The spline in the plane.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the spline does not lie on the floor, the reader reads no spline
        /// of the record, or it is erased.</exception>
        public GeoSpline2 ToGeoSpline2() => ToGeoSpline2(Tolerance.Default);

        /// <summary>
        /// Gets the spline in the plane, as <see cref="ToGeoSpline2()"/> does, within a tolerance, which says which fit points
        /// are one.
        /// </summary>
        /// <param name="tolerance">The tolerance, as <see cref="DxfReadOptions.Tolerance"/> reads it.</param>
        /// <returns>The spline in the plane.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the spline does not lie on the floor, the reader reads no spline
        /// of the record, or it is erased.</exception>
        public GeoSpline2 ToGeoSpline2(Tolerance tolerance) =>
            ShapeAs<GeoSpline2>(nameof(ToGeoSpline2), true, tolerance);

        /// <summary>
        /// Gives the spline the degree, knots, control points and weights of a <see cref="GeoSpline3"/>, as AutoCAD's
        /// <c>SetFromGeCurve</c>: its fit data taken out. A <see cref="GeoSpline2"/> is written as <see cref="DxfWriter"/>
        /// writes one, at z = 0, planar on the normal (0, 0, 1), flagged closed only where its ends are one point exactly, and
        /// comes back from <see cref="ToGeoSpline2()"/> to the bit.
        /// </summary>
        /// <param name="geCurve">The spline, a <see cref="GeoSpline3"/> or a <see cref="GeoSpline2"/>.</param>
        /// <exception cref="ArgumentException">Thrown when the shape is not a <see cref="GeoSpline3"/> or a <see cref="GeoSpline2"/>.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the spline is erased.</exception>
        public override void SetFromGeCurve(object geCurve)
        {
            if (geCurve is GeoSpline2 flat)
            {
                SetShape(flat);
                return;
            }

            if (!(geCurve is GeoSpline3 spline))
            {
                throw new ArgumentException(
                    "A spline takes a GeoSpline3 or a GeoSpline2, and was given "
                        + (geCurve == null ? "null" : "a " + geCurve.GetType().Name)
                        + ".",
                    nameof(geCurve)
                );
            }

            SetNurbsData(
                spline.Degree,
                spline.IsRational,
                spline.IsClosed(Tolerance.Default),
                false,
                spline.ControlPoints,
                spline.Knots,
                spline.Weights
            );
        }

        /// <summary>
        /// Moves, turns, scales or mirrors the spline, as AutoCAD's <c>TransformBy</c>, as ezdxf carries one: its control points
        /// and fit points moved in the world, the tangents at its ends and its normal carried as directions, its knots and
        /// weights kept. A tangent keeps its length, the speed AutoCAD fits the spline by: its cubic through five points of the
        /// tangents (5, 0, 0) and (0, 5, 0) scaled by 2 kept them so, and turned by 30 degrees had (4.33, 2.5, 0) and (-2.5, 4.33,
        /// 0) (its D32 run).
        /// </summary>
        /// <param name="transform">The transformation.</param>
        /// <exception cref="ArgumentNullException">Thrown when the transformation is null.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the spline is erased.</exception>
        private protected override void TransformEntity(GeoTransform3 transform)
        {
            if (transform == null)
            {
                throw new ArgumentNullException(nameof(transform));
            }

            if (DxfOcsTransform.IsIdentity(transform))
            {
                return;
            }

            foreach (int code in new[] { 10, 11 })
            {
                List<List<KeyValuePair<int, string>>> points = Points(code);

                for (int i = 0; i < points.Count; i++)
                {
                    points[i] = Point(code, transform.Transform(Read(points[i])), points[i], nameof(transform));
                }

                WritePoints(code, code == 10 ? ControlCodes : FitCodes, points, code == 10 ? 73 : 74);
            }

            var directions = new List<KeyValuePair<int, string>>();

            foreach (int code in new[] { 12, 13, 210 })
            {
                if (GetString(code) != null || GetString(code + 10) != null || GetString(code + 20) != null)
                {
                    GeoVector3 given = Direction(code);
                    GeoVector3 moved;

                    if (code == 210)
                    {
                        if (given.Length > 0.0)
                        {
                            try
                            {
                                moved = DxfOcsTransform.OfImage(given, transform).NewExtrusion;
                            }
                            catch (ArgumentException)
                            {
                                moved = transform.Transform(given);

                                if (moved.Length > 0.0)
                                {
                                    moved = moved.Divide(moved.Length);
                                }
                            }
                        }
                        else
                        {
                            moved = given;
                        }
                    }
                    else
                    {
                        moved = transform.Transform(given);

                        // A tangent keeps its length, the speed AutoCAD fits by (its D32 c5-tan5: (5, 0, 0) scaled by 2 stayed so).
                        if (moved.Length > 0.0)
                        {
                            moved = moved * (given.Length / moved.Length);
                        }
                    }

                    directions.AddRange(
                        PointGroups(code, new GeoPoint3(moved.X, moved.Y, moved.Z), new GeoPoint3(0.0, 0.0, 0.0))
                    );
                }
            }

            SetGroups(directions.ToArray());

            // A transformation that does not scale alike can take points into a plane (a scale of no height flattens them onto the
            // floor) or onto a line, and turns the plane of the rest to a normal of its own; AutoCAD settles the flags and the
            // normal when it writes, so they are settled here as for the points of a spline given. A turn, a move, a mirror or a
            // scale alike keeps the record's flags as it has them.
            if (!DxfOcsTransform.IsUniform3D(transform))
            {
                List<List<KeyValuePair<int, string>>> control = Points(10);

                if (control.Count > 0)
                {
                    SettlePlane(Read(control));
                }
            }
        }

        #endregion

        [DxfType("SPLINE")]
        internal static DxfEntity Create(DxfItem item) => new DxfSpline(item);

        /// <inheritdoc/>
        private protected override IReadOnlyList<int> GroupOrder => Order;

        // The spline to walk as last read, kept until the records of its file next change, as the index of DxfDatabase.GetObject
        // is kept: each question read every control point of the record again.
        private Tuple<DxfItem, int, DxfNurbs> _nurbs;

        // The spline to walk of a spline no one changes, kept for good (KeepUnchanged).
        private DxfNurbs _unchanged;

        /// <summary>
        /// Keeps the spline to walk for good, for a spline no one changes or is given: the one a splined leader is fitted to and
        /// keeps for itself, in the file that holds every entity in no file, which any entity made anywhere changes.
        /// </summary>
        internal void KeepUnchanged() => _unchanged = ReadNurbs();

        /// <summary>
        /// The spline to walk, as <see cref="ReadNurbs"/> reads it: the one read last where the spline's file has not changed
        /// since, or the one kept for good (<see cref="KeepUnchanged"/>).
        /// </summary>
        private DxfNurbs Nurbs()
        {
            if (_unchanged != null)
            {
                return _unchanged;
            }

            DxfItem item = Item;
            int edits = item.File.EditCount;
            Tuple<DxfItem, int, DxfNurbs> kept = Volatile.Read(ref _nurbs);

            if (kept != null && ReferenceEquals(kept.Item1, item) && kept.Item2 == edits)
            {
                return kept.Item3;
            }

            DxfNurbs nurbs = ReadNurbs();

            // Records of the file have changed, not this spline's: the one read before is walked on, with the lengths it has
            // worked out.
            if (kept != null && kept.Item3.SameAs(nurbs))
            {
                nurbs = kept.Item3;
            }

            Volatile.Write(ref _nurbs, Tuple.Create(item, edits, nurbs));
            return nurbs;
        }

        // The record's runs of control points, fit points, knots and weights as last read, in one pass over its groups, and the
        // NURBS data AutoCAD reads it as where those are not its own, kept until the records of its file next change.
        private Reading _reading;

        /// <summary>The runs of a SPLINE record and the cubic AutoCAD reads it as, read once (<see cref="Runs"/>).</summary>
        private sealed class Reading
        {
            internal DxfItem Item;
            internal int Edits;

            // The record read, and where the spline's own groups begin in it (DxfFile.SameOwn).
            internal byte[] Bytes;
            internal int Start;
            internal int End;
            internal int OwnAt;
            internal readonly List<GeoPoint3> Points = new List<GeoPoint3>();
            internal readonly List<GeoPoint3> Fit = new List<GeoPoint3>();
            internal readonly List<double> Knots = new List<double>();
            internal readonly List<double> Weights = new List<double>();

            // The first group of each code read once, as GetString reads it: 70, 71, the tangents 12 and 13, and 42, 43 and 44.
            internal readonly string[] Firsts = new string[FirstCodes.Length];
            internal bool Refitted;
            internal DxfNurbsData Refit;

            internal string First(int code) => Firsts[Array.IndexOf(FirstCodes, code)];
        }

        // The codes whose first group a Reading keeps.
        private static readonly int[] FirstCodes = { 70, 71, 12, 22, 32, 13, 23, 33, 42, 43, 44 };

        /// <summary>
        /// The record's runs of control points (groups 10, 20, 30), fit points (11, 21, 31), knots (40) and weights (41), read in one
        /// pass over its groups as <see cref="Points"/>, <see cref="Read(List{List{KeyValuePair{int, string}}})"/> and
        /// <see cref="NumberList"/> read them, and the cubic AutoCAD reads it as (<see cref="ReadsAsFit"/>): the one read last
        /// where the spline's file has not changed since, or the spline's own groups have not (its record the same but before
        /// them, as after its colour or layer is set, or after a write of any other entity).
        /// </summary>
        private Reading Runs()
        {
            DxfItem item = Item;
            int edits = item.File.EditCount;
            Reading kept = Volatile.Read(ref _reading);

            if (kept != null && ReferenceEquals(kept.Item, item) && kept.Edits == edits)
            {
                return kept;
            }

            DxfFile.Rec record = item.File.RecordAt(item, 0);

            if (kept != null && ReferenceEquals(kept.Item, item))
            {
                bool same =
                    ReferenceEquals(record.Bytes, kept.Bytes) && record.Start == kept.Start && record.End == kept.End;

                if (same || DxfFile.SameOwn(kept.Bytes, kept.Start, kept.End, kept.OwnAt, record, out _))
                {
                    // The record kept stays the one compared with: its own bytes are those of the record as it stands.
                    kept.Edits = edits;
                    return kept;
                }
            }

            var places = new List<int>();
            IReadOnlyList<DxfTypedValue> own = item.File.OwnGroupsOf(item, 0, places);
            var reading = new Reading
            {
                Item = item,
                Edits = edits,
                Bytes = record.Bytes,
                Start = record.Start,
                End = record.End,
                OwnAt = own.Count > 0 && own[0].TypeCode == 100 ? places[0] : -1,
            };

            foreach (DxfTypedValue group in own)
            {
                int code = group.TypeCode;

                switch (code)
                {
                    case 10:
                    case 11:
                        (code == 10 ? reading.Points : reading.Fit).Add(new GeoPoint3(Number(group.Value), 0.0, 0.0));
                        break;
                    case 20:
                    case 30:
                    case 21:
                    case 31:
                        List<GeoPoint3> run = code % 10 == 0 ? reading.Points : reading.Fit;

                        if (run.Count > 0)
                        {
                            GeoPoint3 last = run[run.Count - 1];
                            double value = Number(group.Value);
                            run[run.Count - 1] =
                                code < 30 ? new GeoPoint3(last.X, value, last.Z) : new GeoPoint3(last.X, last.Y, value);
                        }

                        break;
                    case 40:
                        reading.Knots.Add(Number(group.Value));
                        break;
                    case 41:
                        reading.Weights.Add(Number(group.Value));
                        break;
                    default:
                        int at = Array.IndexOf(FirstCodes, code);

                        if (at >= 0 && reading.Firsts[at] == null)
                        {
                            reading.Firsts[at] = group.Value;
                        }

                        break;
                }
            }

            reading.Refitted = ReadRefit(reading, out reading.Refit);
            Volatile.Write(ref _reading, reading);
            return reading;
        }

        /// <summary>A number of a group as the record's runs are read: nought where it is not a finite number.</summary>
        private static double Number(string text) =>
            Numbers.TryRead(text, out double value) && Guard.IsFinite(value) ? value : 0.0;

        /// <summary>A number as <c>GetDouble</c> reads one: the fallback where there is none, or it is not a finite number.</summary>
        private static double Number(string text, double fallback) =>
            Numbers.TryRead(text, out double value) && Guard.IsFinite(value) ? value : fallback;

        /// <summary>A whole number as <c>GetInt</c> reads one: the fallback where there is none, or it is not a whole number.</summary>
        private static int Whole(string text, int fallback) =>
            int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
                ? value
                : fallback;

        /// <summary>A tangent as <see cref="Direction(int)"/> reads one, from the first groups of its codes kept.</summary>
        private static GeoVector3 Direction(Reading reading, int code) =>
            new GeoVector3(
                Number(reading.First(code), 0.0),
                Number(reading.First(code + 10), 0.0),
                Number(reading.First(code + 20), 0.0)
            );

        /// <summary>
        /// The spline to walk: of the record's control points, or where it is read as the cubic through its fit points, that
        /// cubic (<see cref="ReadsAsFit"/>).
        /// </summary>
        private DxfNurbs ReadNurbs()
        {
            Reading reading = Runs();

            if (reading.Refitted)
            {
                return new DxfNurbs(
                    reading.Refit.Degree,
                    reading.Refit.GetKnots(),
                    reading.Refit.GetControlPoints(),
                    null
                );
            }

            if (reading.Points.Count > 0)
            {
                bool rational = (Whole(reading.First(70), 0) & 4) != 0;
                return new DxfNurbs(
                    Whole(reading.First(71), 3),
                    reading.Knots,
                    reading.Points,
                    rational ? reading.Weights : null
                );
            }

            throw new InvalidOperationException(
                "The SPLINE has no control points, and no fit points the reader passes a spline through."
            );
        }

        /// <summary>
        /// Whether AutoCAD 2021 reads the spline as the cubic it fits through its fit points rather than as its record's control
        /// points, and that cubic's data, kept until the records of its file next change: a record of two fit points or more
        /// and none of control points is read as the cubic the reader passes through them; one whose control points are not its
        /// fit (<see cref="DxfNurbsEdit.FitsAnew"/>) as that fit, as AutoCAD read the library's closed cubics of 70 11 of v9
        /// (17-g) through their 5 and 6 fit points, their control points another curve. False where it has fewer than two fit
        /// points (groups 11), or its control points are its fit to AutoCAD's point tolerance, as AutoCAD's own are.
        /// </summary>
        private bool ReadsAsFit(out DxfNurbsData refit)
        {
            Reading reading = Runs();
            refit = reading.Refit;
            return reading.Refitted;
        }

        /// <summary>The data <see cref="ReadsAsFit"/> keeps, read from the record's runs.</summary>
        private bool ReadRefit(Reading reading, out DxfNurbsData refit)
        {
            refit = default(DxfNurbsData);

            if (reading.Fit.Count < 2)
            {
                return false;
            }

            int flags = Whole(reading.First(70), 0);
            GeoVector3 start = Direction(reading, 12);
            GeoVector3 end = Direction(reading, 13);
            List<double> knots;
            List<GeoPoint3> cubic;

            if (reading.Points.Count > 0)
            {
                IReadOnlyList<double> weights = (flags & 4) != 0 ? reading.Weights : new List<double>();

                if (
                    !DxfNurbsEdit.FitsAnew(
                        reading.Fit,
                        start,
                        end,
                        Number(reading.First(44), 0.0),
                        flags,
                        Whole(reading.First(71), 3),
                        reading.Points,
                        reading.Knots,
                        weights,
                        out knots,
                        out cubic
                    )
                )
                {
                    return false;
                }
            }
            else if (
                !DxfNurbsEdit.InterpolateCubic(
                    reading.Fit,
                    start,
                    end,
                    DxfNurbsEdit.Parameters(flags),
                    out _,
                    out knots,
                    out cubic
                )
            )
            {
                return false;
            }

            refit = new DxfNurbsData(
                3,
                false,
                (flags & 1) != 0,
                (flags & 2) != 0,
                cubic,
                knots,
                null,
                Number(reading.First(43), 0.0),
                Number(reading.First(42), 0.0)
            );
            return true;
        }

        /// <summary>
        /// Writes the cubic AutoCAD reads a spline of fit points as (<see cref="ReadsAsFit"/>) as the record's control points, knots
        /// and degree, no weights, its fit data kept, before an edit of them, as AutoCAD edits the curve it holds: nothing where
        /// the spline is read as its record.
        /// </summary>
        private void TakeRefit()
        {
            if (!ReadsAsFit(out DxfNurbsData refit))
            {
                return;
            }

            SetInt(70, GetInt(70, 0) & ~4, 0);
            SetInt(71, refit.Degree, 3);
            WriteNumbers(40, KnotCodes, refit.GetKnots(), 72);
            WriteNumbers(41, WeightCodes, new List<double>(), -1);
            WritePoints(10, ControlCodes, Rewritten(refit.GetControlPoints()), 73);
        }

        /// <summary>The degree the record gives (group 71), 3 where it gives none.</summary>
        private int RecordDegree => Whole(Runs().First(71), 3);

        /// <summary>The control points the record gives (groups 10, 20, 30), a new list.</summary>
        private IReadOnlyList<GeoPoint3> RecordPoints => new List<GeoPoint3>(Runs().Points);

        /// <summary>The knots the record gives (groups 40), a new list.</summary>
        private IReadOnlyList<double> RecordKnots => new List<double>(Runs().Knots);

        /// <summary>The weights the record gives (groups 41), a new list.</summary>
        private IReadOnlyList<double> RecordWeights => new List<double>(Runs().Weights);

        /// <summary>Whether the record says the spline is rational (flag 4 of group 70).</summary>
        private bool RecordRational => (Whole(Runs().First(70), 0) & 4) != 0;

        private static double ParameterOn(DxfNurbs nurbs, GeoPoint3 point)
        {
            double parameter = nurbs.Closest(point, out GeoPoint3 nearest);

            if (!nearest.IsEqualTo(point, Tolerance.Default))
            {
                throw new ArgumentException("The point " + point + " is not on the spline.", nameof(point));
            }

            return parameter;
        }

        private static IEnumerable<DxfTypedValue> Head(
            int degree,
            int flags,
            double knotTolerance,
            double controlPointTolerance
        )
        {
            if (degree < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(degree), degree, "A spline is of degree 1 or more.");
            }

            Guard.NonNegative(
                knotTolerance,
                nameof(knotTolerance),
                "A tolerance has to be a finite number, nought or more."
            );
            Guard.NonNegative(
                controlPointTolerance,
                nameof(controlPointTolerance),
                "A tolerance has to be a finite number, nought or more."
            );
            return new[]
            {
                new DxfTypedValue(100, "AcDbSpline"),
                new DxfTypedValue(70, flags.ToString(CultureInfo.InvariantCulture)),
                new DxfTypedValue(71, degree.ToString(CultureInfo.InvariantCulture)),
                new DxfTypedValue(72, "0"),
                new DxfTypedValue(73, "0"),
                new DxfTypedValue(74, "0"),
                new DxfTypedValue(42, Numbers.Exact(knotTolerance + 0.0)),
                new DxfTypedValue(43, Numbers.Exact(controlPointTolerance + 0.0)),
            };
        }

        /// <summary>A direction of the record (12, 13 or 210 and the codes 10 and 20 above), of no length where it gives none.</summary>
        private GeoVector3 Direction(int code)
        {
            GeoPoint3 p = GetPoint(code, new GeoPoint3(0.0, 0.0, 0.0));
            return new GeoVector3(p.X, p.Y, p.Z);
        }

        /// <summary>The points of a code (10 or 11) as the record gives them, each its groups of that code and those 10 and 20 above, as the reader reads them.</summary>
        private List<List<KeyValuePair<int, string>>> Points(int code)
        {
            var points = new List<List<KeyValuePair<int, string>>>();

            foreach (DxfTypedValue group in GetOwnGroups(0))
            {
                if (group.TypeCode == code)
                {
                    points.Add(
                        new List<KeyValuePair<int, string>> { new KeyValuePair<int, string>(code, group.Value) }
                    );
                }
                else if ((group.TypeCode == code + 10 || group.TypeCode == code + 20) && points.Count > 0)
                {
                    points[points.Count - 1].Add(new KeyValuePair<int, string>(group.TypeCode, group.Value));
                }
            }

            return points;
        }

        private List<double> NumberList(int code)
        {
            var numbers = new List<double>();

            foreach (DxfTypedValue group in GetOwnGroups(0))
            {
                if (group.TypeCode == code)
                {
                    numbers.Add(Numbers.TryRead(group.Value, out double value) && Guard.IsFinite(value) ? value : 0.0);
                }
            }

            return numbers;
        }

        private static IReadOnlyList<GeoPoint3> Read(List<List<KeyValuePair<int, string>>> points)
        {
            var read = new List<GeoPoint3>(points.Count);

            foreach (List<KeyValuePair<int, string>> point in points)
            {
                read.Add(Read(point));
            }

            return read.AsReadOnly();
        }

        /// <summary>A point of the record, as the reader reads it: the last of each coordinate, a coordinate it leaves out nought.</summary>
        private static GeoPoint3 Read(List<KeyValuePair<int, string>> point)
        {
            var c = new double[3];

            foreach (KeyValuePair<int, string> group in point)
            {
                int axis = (group.Key % 100) / 10 - 1;
                c[axis] = Numbers.TryRead(group.Value, out double value) && Guard.IsFinite(value) ? value : 0.0;
            }

            return new GeoPoint3(c[0], c[1], c[2]);
        }

        /// <summary>The groups of a point of a code, those of a point it was kept where a coordinate is the same to the bit.</summary>
        private static List<KeyValuePair<int, string>> Point(
            int code,
            GeoPoint3 value,
            List<KeyValuePair<int, string>> was,
            string parameter
        )
        {
            if (!value.IsValid)
            {
                throw new ArgumentException("A point has to be of finite numbers: " + value + " is not.", parameter);
            }

            GeoPoint3 old = was == null ? default(GeoPoint3) : Read(was);
            double[] wanted = { value.X, value.Y, value.Z };
            double[] read = { old.X, old.Y, old.Z };
            var groups = new List<KeyValuePair<int, string>>(3);

            for (int i = 0; i < 3; i++)
            {
                int at = code + 10 * i;
                string text = was?.FindLast(g => g.Key == at).Value;
                groups.Add(
                    new KeyValuePair<int, string>(
                        at,
                        text != null && Same(wanted[i], read[i]) ? text : Numbers.Exact(wanted[i] + 0.0)
                    )
                );
            }

            return groups;
        }

        private static List<KeyValuePair<int, string>> At(List<List<KeyValuePair<int, string>>> points, int index)
        {
            CheckIndex(points, index);
            return points[index];
        }

        private static int CheckIndex<T>(IReadOnlyCollection<T> points, int index)
        {
            if (index < 0 || index >= points.Count)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(index),
                    index,
                    "The spline has "
                        + points.Count.ToString(CultureInfo.InvariantCulture)
                        + " such points, from nought."
                );
            }

            return index;
        }

        private void WritePoints(
            int code,
            IReadOnlyCollection<int> codes,
            List<List<KeyValuePair<int, string>>> points,
            int countCode
        )
        {
            var run = new List<KeyValuePair<int, string>>();

            foreach (List<KeyValuePair<int, string>> point in points)
            {
                run.AddRange(point);
            }

            ReplaceGroups(0, codes, run.ToArray());
            SetInt(countCode, points.Count, 0);
        }

        private void WriteNumbers(int code, IReadOnlyCollection<int> codes, IReadOnlyList<double> values, int countCode)
        {
            if (values == null)
            {
                throw new ArgumentNullException(nameof(values));
            }

            List<double> now = NumberList(code);
            var texts = new List<string>();

            foreach (DxfTypedValue group in GetOwnGroups(0))
            {
                if (group.TypeCode == code)
                {
                    texts.Add(group.Value);
                }
            }

            var run = new KeyValuePair<int, string>[values.Count];

            for (int i = 0; i < values.Count; i++)
            {
                Guard.Finite(values[i], nameof(values), "A number has to be a finite number.");
                run[i] = new KeyValuePair<int, string>(
                    code,
                    i < now.Count && Same(values[i], now[i]) ? texts[i] : Numbers.Exact(values[i] + 0.0)
                );
            }

            ReplaceGroups(0, codes, run);

            if (countCode > 0)
            {
                SetInt(countCode, values.Count, 0);
            }
        }
    }
}
