using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>What a <see cref="DxfHelix"/> keeps when its turns, turn height or height is set (group 280), as AutoCAD's Constrain.</summary>
    public enum DxfHelixConstraint
    {
        /// <summary>The height of one turn.</summary>
        TurnHeight = 0,

        /// <summary>The number of turns.</summary>
        Turns = 1,

        /// <summary>The height of the helix.</summary>
        Height = 2,
    }

    /// <summary>
    /// A HELIX, as AutoCAD's <c>Helix</c>: a spline (AcDbSpline) with what it was made from (AcDbHelix), the point of the
    /// base of its axis, the point it starts at, the axis, its top radius, turns, turn height, handedness and what stays when
    /// one of them is set. A helix of 3 turns from a radius of 30 to one of 10, 40 high, has a turn height of 13.33.
    /// Setting one of these makes the spline again; a move, turn, mirror or a scale alike along every axis carries the spline
    /// as it is, but for a scale of a helix that keeps its turn height, which gains turns. Cut by
    /// <see cref="GetSplitCurves"/> or turned round by <see cref="ReverseCurve"/> it stays a helix, as AutoCAD's BREAK and
    /// REVERSE leave it.
    /// </summary>
    /// <remarks>
    /// The spline made here is a cubic of a piece for every eighth of a turn at most, C1 at its knots, its parameter the angle
    /// turned in radians, within 5E-6 of the radius of the true helix where the two radii are equal; one that widens lies
    /// further off, 1.5E-5 of 30 from radii 30 to 10 in 3 turns. AutoCAD 2021's own has other pieces, and lies further off: its
    /// lengths differ from these by up to 0.022 on 72, half a turn from a radius of 30 to the axis.
    /// </remarks>
    public sealed partial class DxfHelix : DxfCurve
    {
        private const string Marker = "AcDbHelix";

        // A start this near the axis is on it.
        private const double OnAxis = 1E-9;

        // The most eighths of a turn a spline is made of.
        private const int MostPieces = 100000;

        /// <summary>
        /// Makes a helix, on layer 0 in no file until it is added to one, with its spline: as AutoCAD's HELIX command, from
        /// the centre of its base and the point it starts at, whose distance from the axis is the base radius.
        /// </summary>
        /// <param name="axisBasePoint">The centre of the base.</param>
        /// <param name="startPoint">The point the helix starts at, at its base radius from the axis, in the plane of the base.</param>
        /// <param name="axisVector">The way the helix rises, of any length: it is written of unit length.</param>
        /// <param name="topRadius">The radius at the top, nought or more.</param>
        /// <param name="turns">The number of turns, above nought.</param>
        /// <param name="turnHeight">The height of one turn, nought for a flat spiral.</param>
        /// <param name="counterClockwise">Whether it turns counter-clockwise seen from where the axis points, AutoCAD's Twist CCW.</param>
        /// <exception cref="ArgumentException">Thrown when a point or number is not finite, the axis has no length, or both
        /// radii are nought.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the top radius or the turn height is below nought, or the
        /// turns are not above nought.</exception>
        public DxfHelix(
            GeoPoint3 axisBasePoint,
            GeoPoint3 startPoint,
            GeoVector3 axisVector,
            double topRadius,
            double turns,
            double turnHeight,
            bool counterClockwise = true
        )
            : base(
                "HELIX",
                Groups(
                    new Shape(
                        axisBasePoint,
                        startPoint,
                        UnitOf(axisVector),
                        topRadius,
                        turns,
                        turnHeight,
                        counterClockwise,
                        DxfHelixConstraint.Turns
                    )
                )
            ) { }

        private Tuple<DxfItem, int, DxfSpline> _plain;

        private DxfHelix(DxfItem item)
            : base(item) { }

        [DxfType("HELIX")]
        internal static DxfEntity Create(DxfItem item) => new DxfHelix(item);

        #region What it is made from

        /// <summary>Gets or sets the centre of the base (group 10 of AcDbHelix); set, the helix moves with it.</summary>
        public GeoPoint3 AxisBasePoint
        {
            get => Point(10);
            set
            {
                Shape shape = Read();
                GeoVector3 by = shape.Base.GetVectorTo(value);
                shape.Start = shape.Start + by;
                shape.Base = value;
                Make(shape);
            }
        }

        /// <summary>Gets or sets the point the helix starts at (group 11 of AcDbHelix), which gives the base radius and where it starts.</summary>
        public override GeoPoint3 StartPoint
        {
            get => Point(11);
            set
            {
                Shape shape = Read();
                // The way out of the old start, for one put on the axis.
                shape.KeepWay();
                shape.Start = value;
                Make(shape);
            }
        }

        /// <summary>
        /// Gets or sets the way the helix rises (group 12 of AcDbHelix); a scale stretches it, as AutoCAD 2021 writes it. Set, it
        /// is made of unit length, and the start is put into the plane of the base square to it, as AutoCAD 2021 does both: the
        /// axis (2, 2, 2) set on a helix from (30, 0, 0) is written (0.577, 0.577, 0.577) and starts it at (20, -10, -10).
        /// </summary>
        public GeoVector3 AxisVector
        {
            get
            {
                GeoPoint3 axis = Point(12);
                return new GeoVector3(axis.X, axis.Y, axis.Z);
            }
            set
            {
                Shape shape = Read();
                // The way out of the old axis, for a start the new one runs through.
                shape.KeepWay();
                shape.Axis = UnitOf(value);

                if (shape.Axis.Length > 0.0 && shape.Base.IsValid && shape.Start.IsValid)
                {
                    double off = shape.Base.GetVectorTo(shape.Start).DotProduct(shape.Axis);

                    if (Math.Abs(off) > OnAxis)
                    {
                        shape.Start = shape.Start - shape.Axis.Multiply(off);
                    }
                }

                Make(shape);
            }
        }

        /// <summary>Gets or sets the radius at the base, the distance of the start point from the axis; the start moves along its own way out.</summary>
        public double BaseRadius
        {
            get => Read().BaseRadius;
            set
            {
                Guard.NonNegative(value, nameof(value), "A radius has to be a finite number, nought or more.");
                Shape shape = Read();
                // Kept for a radius of nought: the spline still leaves the axis this way, as AutoCAD 2021 leaves it.
                shape.KeepWay();
                shape.Start = shape.Base + shape.Out().Multiply(value);
                Make(shape);
            }
        }

        /// <summary>Gets or sets the radius at the top (group 40 of AcDbHelix).</summary>
        public double TopRadius
        {
            get => Number(40);
            set
            {
                Shape shape = Read();
                shape.TopRadius = value;
                Make(shape);
            }
        }

        /// <summary>
        /// Gets or sets the number of turns (group 41 of AcDbHelix). Set, the turn height stays where
        /// <see cref="Constrain"/> is the turn height, the height otherwise, as AutoCAD 2021 keeps them: 3 turns 40 high made
        /// 5 keeps 40, its turns 8 high. Nought is taken, as AutoCAD 2021's Properties take it: the helix then has no shape,
        /// its spline four control points at the start.
        /// </summary>
        public double Turns
        {
            get => Number(41);
            set
            {
                Shape shape = Read();
                double height = shape.TurnHeight * shape.Turns;
                shape.Turns = value;

                if (shape.Constrain != DxfHelixConstraint.TurnHeight && value != 0.0)
                {
                    shape.TurnHeight = height / value;
                }

                Make(shape);
            }
        }

        /// <summary>
        /// Gets or sets the height of one turn (group 42 of AcDbHelix). Set, the turns stay where <see cref="Constrain"/> is
        /// the turns, the height otherwise. Nought is taken where the turns stay, which leaves a flat spiral, and of a flat helix,
        /// which keeps no turns where they do not stay, as AutoCAD 2021 has it.
        /// </summary>
        public double TurnHeight
        {
            get => Number(42);
            set
            {
                Guard.NonNegative(value, nameof(value), "A height has to be a finite number, nought or more.");
                Shape shape = Read();

                if (shape.Constrain != DxfHelixConstraint.Turns)
                {
                    if (value > 0.0)
                    {
                        shape.Turns = shape.TurnHeight * shape.Turns / value;
                    }
                    else if (shape.TurnHeight == 0.0)
                    {
                        // A flat helix set flat is left with no turns, as AutoCAD 2021 leaves it.
                        shape.Turns = 0.0;
                    }
                    else
                    {
                        throw new ArgumentOutOfRangeException(
                            nameof(value),
                            value,
                            "A turn of no height makes no turns of a helix whose height stays."
                        );
                    }
                }

                shape.TurnHeight = value;
                Make(shape);
            }
        }

        /// <summary>
        /// Gets or sets the height, the turns times the turn height. Set, the turn height stays where <see cref="Constrain"/>
        /// is the turn height (the turns change), the turns otherwise. Below nought it turns the axis over and sets that height,
        /// as AutoCAD 2021 does: -5 is 5 along (0, 0, -1) of a helix that rose along (0, 0, 1). Nought leaves no turns where the
        /// turn height stays, and a flat spiral where it does not.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the value is not finite, or is above nought for a flat
        /// helix whose turn height stays, or for one of no turns whose turns or height stay.</exception>
        public double Height
        {
            get => TurnHeight * Turns;
            set
            {
                Guard.Finite(value, nameof(value), "A height has to be a finite number.");
                Shape shape = Read();
                double height = value;

                if (height < 0.0)
                {
                    shape.KeepWay();
                    shape.Axis = shape.Axis.Multiply(-1.0);
                    height = -height;
                }

                if (shape.Constrain == DxfHelixConstraint.TurnHeight)
                {
                    if (!(shape.TurnHeight > 0.0) && height > 0.0)
                    {
                        throw new ArgumentOutOfRangeException(
                            nameof(value),
                            value,
                            "A flat helix whose turn height stays has no height."
                        );
                    }

                    shape.Turns = height > 0.0 ? height / shape.TurnHeight : 0.0;
                }
                else
                {
                    if (!(shape.Turns > 0.0) && height > 0.0)
                    {
                        throw new ArgumentOutOfRangeException(
                            nameof(value),
                            value,
                            "A helix of no turns whose turns or height stay has no height."
                        );
                    }

                    shape.TurnHeight = height > 0.0 ? height / shape.Turns : 0.0;
                }

                Make(shape);
            }
        }

        /// <summary>Gets or sets whether it turns counter-clockwise seen from where the axis points (group 290), as AutoCAD's Twist CCW.</summary>
        public bool CounterClockwise
        {
            get => GroupText(290) == "1";
            set
            {
                Shape shape = Read();
                shape.CounterClockwise = value;
                Make(shape);
            }
        }

        /// <summary>Gets or sets what stays when the turns, turn height or height is set (group 280); the spline is not changed.</summary>
        public DxfHelixConstraint Constrain
        {
            get => (DxfHelixConstraint)(int)Number(280);
            set
            {
                Guard.Argument(
                    Enum.IsDefined(typeof(DxfHelixConstraint), value),
                    nameof(value),
                    "A constraint is the turn height, the turns or the height."
                );
                Shape shape = Read();
                shape.Constrain = value;
                Write(SplinePart(), shape);
            }
        }

        #endregion

        #region Stretching

        /// <summary>
        /// Gets the points AutoCAD 2021's STRETCH takes a helix by: the point it starts at, and the point it ends at, at its
        /// top radius. Its centre is none of them: a window round it alone moves nothing. A helix that starts on its axis has
        /// the second on the axis, at its height.
        /// </summary>
        public IReadOnlyList<GeoPoint3> GetStretchPoints()
        {
            Shape shape = Read();
            return new[] { shape.Start, shape.TopPoint() };
        }

        /// <summary>
        /// Moves points of <see cref="GetStretchPoints"/> as AutoCAD 2021's STRETCH moves them: the start point takes the
        /// base radius with it and scales the top radius alike; the top point sets the top radius to its distance from the
        /// axis. A helix of radii 30 and 10 whose start moved by (5, 7) has a base radius of 35.69 and a top radius of 11.9;
        /// its top point alone moved so, a top radius of 16.55; both, 19.1. The start moves in the plane of the base only: by
        /// what of the offset lies square to the axis.
        /// </summary>
        /// <param name="indices">Which points, 0 the start and 1 the end.</param>
        /// <param name="offset">How far they move.</param>
        /// <exception cref="ArgumentNullException">Thrown when the indices are null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when an index is neither 0 nor 1.</exception>
        public void MoveStretchPointsAt(IReadOnlyList<int> indices, GeoVector3 offset)
        {
            if (indices == null)
            {
                throw new ArgumentNullException(nameof(indices));
            }

            foreach (int index in indices)
            {
                if (index != 0 && index != 1)
                {
                    throw new ArgumentOutOfRangeException(nameof(indices), index, "A helix has the points 0 and 1.");
                }
            }

            Shape shape = Read();
            GeoVector3 axis = shape.Axis.Normalize();
            GeoVector3 across = offset.Subtract(axis.Multiply(offset.DotProduct(axis)));
            double was = shape.BaseRadius;
            double top = shape.TopRadius;

            if (indices.Contains(0))
            {
                shape.Start = shape.Start + across;
                top = was > OnAxis ? top * shape.BaseRadius / was : top;
            }

            if (indices.Contains(1))
            {
                // The end, at its new top radius where the start moved too, moved and measured from the axis. A helix that
                // started on its axis has no way out to the end: AutoCAD 2021 takes the point on the axis.
                GeoVector3 end = was > OnAxis ? shape.EndOut().Multiply(top) : GeoVector3.Zero;
                top = end.Add(across).Length;
            }

            shape.TopRadius = top;
            Make(shape);
        }

        #endregion

        #region The curve

        /// <summary>Gets the spline of the helix, a new one in no file with its look.</summary>
        public override DxfSpline Spline
        {
            get
            {
                DxfSpline spline = ReadPlain();
                spline.SetPropertiesFrom(this);
                return spline;
            }
        }

        /// <inheritdoc />
        public override double StartParam => Plain().StartParam;

        /// <inheritdoc />
        public override double EndParam => Plain().EndParam;

        /// <summary>
        /// Gets the point the helix ends at; its start point for one of no turns, which has no shape, as AutoCAD 2021 gives
        /// it: a helix from (30, 0, 0) set to no turns ends at (30, 0, 0).
        /// </summary>
        public override GeoPoint3 EndPoint
        {
            get
            {
                DxfSpline plain = Plain();
                // A record with no data of a helix, or a broken one with turns, has no end to give.
                return plain.NumControlPoints == 0 && GroupText(41) != null && Turns == 0.0
                    ? StartPoint
                    : plain.EndPoint;
            }
        }

        /// <inheritdoc />
        public override bool Closed => Plain().Closed;

        /// <inheritdoc />
        public override GeoPoint3 GetPointAtParameter(double value) => Plain().GetPointAtParameter(value);

        /// <inheritdoc />
        public override double GetParameterAtPoint(GeoPoint3 point) => Plain().GetParameterAtPoint(point);

        /// <inheritdoc />
        public override double GetDistanceAtParameter(double value) => Plain().GetDistanceAtParameter(value);

        /// <inheritdoc />
        public override double GetParameterAtDistance(double dist) => Plain().GetParameterAtDistance(dist);

        /// <inheritdoc />
        public override double GetDistAtPoint(GeoPoint3 point) => Plain().GetDistAtPoint(point);

        /// <inheritdoc />
        public override GeoPoint3 GetPointAtDist(double value) => Plain().GetPointAtDist(value);

        /// <inheritdoc />
        public override GeoPoint3 GetClosestPointTo(GeoPoint3 givenPoint, bool extend) =>
            Plain().GetClosestPointTo(givenPoint, extend);

        /// <inheritdoc />
        public override GeoVector3 GetFirstDerivative(double value) => Plain().GetFirstDerivative(value);

        private protected override IReadOnlyList<object> OwnGeometry() => Plain().GetGeometry();

        /// <summary>
        /// Gets the area a flat helix closes, as <see cref="DxfSpline.Area"/> gives its spline's: closed by the chord from its end
        /// to its start, a part counted as often as the turns go round it. The flat one of radii 30 to 10 in 3 turns gives
        /// 4084.07, 1300 pi; AutoCAD 2021, measuring its own spline of it, gives 4080.55. Nought for one that rises.
        /// </summary>
        public override double Area => Plain().Area;

        /// <summary>Gets the spline of the helix, one entity, as AutoCAD's EXPLODE breaks it.</summary>
        /// <returns>The spline, a new one in no file with its look.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the helix has no shape, as one of no turns.</exception>
        public override IReadOnlyList<DxfEntity> Explode()
        {
            DxfSpline spline = Spline;

            if (spline.NumControlPoints == 0)
            {
                throw new InvalidOperationException("A helix of no turns has no shape to break into.");
            }

            return new DxfEntity[] { spline };
        }

        /// <summary>
        /// Gets the pieces the helix is cut into at parameters, as AutoCAD 2021's BREAK and TRIM cut one: helixes of its look in no
        /// file, each of its turn height, handedness and constraint, based where its axis is at the height it starts at, with the
        /// turns it covers and the radius at its own end. A helix of radii 30 to 10, 40 high in 3 turns cut in the middle gives two
        /// of 1.5 turns, the second based at (0, 0, 20) with a top radius of 10. A parameter at an end or within the point tolerance
        /// along it of another cuts nothing.
        /// </summary>
        /// <param name="parameters">The parameters to cut at, from <see cref="DxfCurve.StartParam"/> to <see cref="DxfCurve.EndParam"/>.</param>
        /// <returns>The pieces, in the order of the helix; a copy of it where nothing cuts it.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the parameters are null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when a parameter is past either end.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the helix has no shape, as one of no turns.</exception>
        public override IReadOnlyList<DxfCurve> GetSplitCurves(IReadOnlyList<double> parameters)
        {
            if (parameters == null)
            {
                throw new ArgumentNullException(nameof(parameters));
            }

            CheckData("cut");
            Shape shape = Read();
            DxfSpline curve = Plain();

            if (curve.NumControlPoints == 0 || !(shape.Turns > 0.0))
            {
                throw new InvalidOperationException("A helix of no turns has no curve to be cut.");
            }

            double start = curve.StartParam;
            double end = curve.EndParam;
            double slack = Tolerance.Default.EqualPoint;
            double length = curve.GetDistanceAtParameter(end);
            var cuts = new List<double>(parameters.Count);

            foreach (double parameter in parameters)
            {
                Guard.Finite(parameter, nameof(parameters), "A parameter has to be a finite number.");

                if (parameter < start - 1E-9 || parameter > end + 1E-9)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(parameters),
                        parameter,
                        "A parameter lies from " + start + " to " + end + "."
                    );
                }

                cuts.Add(Math.Max(start, Math.Min(end, parameter)));
            }

            cuts.Sort();
            double total = 2.0 * Math.PI * shape.Turns;
            GeoVector3 up = shape.Axis.Normalize();
            GeoVector3 u = shape.Out();
            GeoVector3 v = up.CrossProduct(u).Multiply(shape.CounterClockwise ? 1.0 : -1.0);
            var angles = new List<double> { 0.0 };
            double last = 0.0;

            foreach (double cut in cuts)
            {
                double at = curve.GetDistanceAtParameter(cut);

                if (at - last > slack && length - at > slack)
                {
                    // The angle turned at the point cut: the parameter of the spline made here, near that of another's.
                    double guess = (cut - start) / (end - start) * total;
                    GeoVector3 offset = shape.Base.GetVectorTo(curve.GetPointAtParameter(cut));
                    double x = offset.DotProduct(u);
                    double y = offset.DotProduct(v);
                    double angle = guess;

                    if (Math.Sqrt(x * x + y * y) > slack)
                    {
                        double seen = Math.Atan2(y, x);
                        seen += 2.0 * Math.PI * Math.Round((guess - seen) / (2.0 * Math.PI));

                        // A spline that is not the one of these data, as AutoCAD 2021 keeps one after its axis is set, says
                        // nothing of the angle: its parameter does.
                        if (Math.Abs(seen - guess) < 0.1)
                        {
                            angle = seen;
                        }
                    }

                    if (angle > angles[angles.Count - 1] && angle < total)
                    {
                        angles.Add(angle);
                        last = at;
                    }
                }
            }

            if (angles.Count == 1)
            {
                return new DxfCurve[] { (DxfHelix)Copy() };
            }

            angles.Add(total);
            var pieces = new List<DxfCurve>(angles.Count - 1);
            double baseRadius = shape.BaseRadius;
            double widen = (shape.TopRadius - baseRadius) / total;
            double rise = shape.TurnHeight / (2.0 * Math.PI);
            GeoPoint3 centre = shape.Centre();

            for (int i = 0; i + 1 < angles.Count; i++)
            {
                double from = angles[i];
                double to = angles[i + 1];
                GeoVector3 way = u.Multiply(Math.Cos(from)).Add(v.Multiply(Math.Sin(from)));
                var part = new Shape(
                    shape.Base,
                    shape.Start,
                    shape.Axis,
                    to == total ? shape.TopRadius : Math.Max(0.0, baseRadius + widen * to),
                    (to - from) / (2.0 * Math.PI),
                    shape.TurnHeight,
                    shape.CounterClockwise,
                    shape.Constrain
                )
                {
                    Way = way,
                };

                if (i > 0)
                {
                    GeoVector3 climbed = up.Multiply(rise * from);
                    part.Base = shape.Base + climbed;
                    part.Start = centre + climbed + way.Multiply(Math.Max(0.0, baseRadius + widen * from));
                }

                var piece = (DxfHelix)Copy();
                piece.Make(part);
                pieces.Add(piece);
            }

            return pieces;
        }

        /// <summary>
        /// Turns the helix to run from its end to its start, as AutoCAD 2021's <c>ReverseCurve</c>: based where its axis ended, the
        /// axis turned over, started where it ended, its two radii swapped, its turns, turn height, handedness and constraint as
        /// they were. A helix of radii 30 to 10, 40 high, is then based at (0, 0, 40) along (0, 0, -1), from radius 10 to 30.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the helix is erased.</exception>
        /// <exception cref="NotSupportedException">Thrown when the record holds no data of a helix.</exception>
        public override void ReverseCurve()
        {
            CheckData("turned round");
            Shape shape = Read();
            GeoVector3 climbed = shape.Axis.Normalize().Multiply(shape.TurnHeight * shape.Turns);
            GeoVector3 way = shape.EndOut();
            double baseRadius = shape.BaseRadius;
            shape.Start = shape.Centre() + climbed + way.Multiply(shape.TopRadius);
            shape.Base = shape.Base + climbed;
            shape.Axis = shape.Axis.Multiply(-1.0);
            shape.TopRadius = baseRadius;
            shape.Way = way;
            Make(shape);
        }

        // The spline the questions of the curve are asked of, kept until the records of the helix's file next change, as a
        // SPLINE keeps what it walks: made again for every question, its lengths were worked out again for every question.
        private DxfSpline Plain()
        {
            DxfItem item = Item;
            int edits = item.File.EditCount;
            Tuple<DxfItem, int, DxfSpline> kept = Volatile.Read(ref _plain);

            if (kept == null || !ReferenceEquals(kept.Item1, item) || kept.Item2 != edits)
            {
                DxfSpline spline = ReadPlain();

                if (spline.NumControlPoints > 0)
                {
                    spline.KeepUnchanged();
                }

                kept = Tuple.Create(item, edits, spline);
                Volatile.Write(ref _plain, kept);
            }

            return kept.Item3;
        }

        // The spline of the record's AcDbSpline part, in no file.
        private DxfSpline ReadPlain()
        {
            var points = new List<GeoPoint3>();
            var knots = new List<double>();
            double x = 0.0;
            double y = 0.0;

            foreach (DxfTypedValue group in GetOwnGroups(0))
            {
                if (group.TypeCode == 100 && group.Value.Trim() == Marker)
                {
                    break;
                }

                switch (group.TypeCode)
                {
                    case 10:
                        x = Read(group.Value);
                        break;
                    case 20:
                        y = Read(group.Value);
                        break;
                    case 30:
                        points.Add(new GeoPoint3(x, y, Read(group.Value)));
                        break;
                    case 40:
                        knots.Add(Read(group.Value));
                        break;
                }
            }

            // A record that holds no whole spline, as a broken one, has no shape; nor has one of no turns, all at one point.
            if (
                points.Count < 4
                || knots.Count != points.Count + 4
                || points.TrueForAll(p => p.DistanceTo(points[0]) <= 1E-9)
            )
            {
                return new DxfSpline();
            }

            bool closed = points[0].DistanceTo(points[points.Count - 1]) <= 1E-9;
            return new DxfSpline(3, false, closed, false, points, knots, null, 1E-10, 1E-9);
        }

        #endregion

        #region Moving

        /// <summary>
        /// Carries the helix by a transformation that scales alike in every direction, its spline as it is and what it is made
        /// from with it; a mirror turns it the other way round, and a scale stretches the axis vector and the turn height, as
        /// AutoCAD 2021 writes them. A scale of a helix whose turn height stays (<see cref="Constrain"/>) keeps the turn height
        /// and gives it turns for the new height, its spline made again: 3 turns 40 high scaled by 2.5 are 7.5 turns.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when the transformation is null.</exception>
        /// <exception cref="NotSupportedException">Thrown when the transformation scales more one way than another, or shears.</exception>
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

            if (!DxfOcsTransform.IsUniform3D(transform))
            {
                throw new NotSupportedException(
                    "A HELIX is moved by a transformation that scales alike in every direction: this one scales more one way than another or shears."
                );
            }

            CheckData("moved");

            Shape shape = Read();
            double scale = transform.Transform(new GeoVector3(1.0, 0.0, 0.0)).Length;
            bool mirrors = transform.GetDeterminant() < 0.0;
            var groups = new List<KeyValuePair<int, string>>();
            bool own = false;
            double x = 0.0;
            double y = 0.0;

            foreach (DxfTypedValue group in GetOwnGroups(0))
            {
                int code = group.TypeCode;
                own |= code == 100 && group.Value.Trim() == Marker;

                // The control points and the normal of the spline move with it; what the helix is made from is written anew.
                if (!own && (code == 10 || code == 210))
                {
                    x = Read(group.Value);
                }
                else if (!own && (code == 20 || code == 220))
                {
                    y = Read(group.Value);
                }
                else if (!own && code == 30)
                {
                    GeoPoint3 moved = transform.Transform(new GeoPoint3(x, y, Read(group.Value)));
                    Add(groups, 10, moved.X, moved.Y, moved.Z);
                }
                else if (!own && code == 230)
                {
                    GeoVector3 normal = transform.Transform(new GeoVector3(x, y, Read(group.Value))).Normalize();
                    Add(groups, 210, normal.X, normal.Y, normal.Z);
                }
                else if (!own)
                {
                    groups.Add(new KeyValuePair<int, string>(code, group.Value));
                }
            }

            shape.Base = transform.Transform(shape.Base);
            shape.Start = transform.Transform(shape.Start);
            shape.Axis = transform.Transform(shape.Axis);

            // Read before the move: the way out of a start on the axis turns with the helix.
            if (shape.Way is GeoVector3 way)
            {
                shape.Way = transform.Transform(way);
            }

            shape.TopRadius *= scale;
            shape.CounterClockwise ^= mirrors;

            if (
                shape.Constrain == DxfHelixConstraint.TurnHeight
                && shape.TurnHeight > 0.0
                && Math.Abs(scale - 1.0) > 1E-9
            )
            {
                shape.Turns *= scale;
                Make(shape);
                return;
            }

            shape.TurnHeight *= scale;
            Write(groups, shape);
        }

        #endregion

        #region The record

        private void CheckData(string done)
        {
            if (GroupText(41) == null)
            {
                throw new NotSupportedException(
                    "The HELIX " + (Handle ?? string.Empty) + " holds no data of a helix, and is not " + done + "."
                );
            }
        }

        // An axis of unit length; one of no length or not finite as it is, for the check to refuse.
        private static GeoVector3 UnitOf(GeoVector3 axis) =>
            axis.IsValid && axis.Length > 0.0 ? axis.Normalize() : axis;

        // What the helix is made from.
        private sealed class Shape
        {
            internal GeoPoint3 Base;
            internal GeoPoint3 Start;
            internal GeoVector3 Axis;
            internal double TopRadius;
            internal double Turns;
            internal double TurnHeight;
            internal bool CounterClockwise;
            internal DxfHelixConstraint Constrain;

            // The way out of the axis for a start on it, which the two points do not say.
            internal GeoVector3? Way;

            internal Shape(
                GeoPoint3 basePoint,
                GeoPoint3 start,
                GeoVector3 axis,
                double topRadius,
                double turns,
                double turnHeight,
                bool counterClockwise,
                DxfHelixConstraint constrain
            )
            {
                Base = basePoint;
                Start = start;
                Axis = axis;
                TopRadius = topRadius;
                Turns = turns;
                TurnHeight = turnHeight;
                CounterClockwise = counterClockwise;
                Constrain = constrain;
            }

            internal double BaseRadius => Across().Length;

            private GeoVector3 Across()
            {
                GeoVector3 axis = Axis.Normalize();
                GeoVector3 offset = Base.GetVectorTo(Start);
                return offset.Subtract(axis.Multiply(offset.DotProduct(axis)));
            }

            // Keeps the way the start lies, for a change that puts it on the axis; a record with no axis has none.
            internal void KeepWay()
            {
                if (Axis.IsValid && Axis.Length > 0.0)
                {
                    Way = Out();
                }
            }

            // The way the start lies from the axis; world x (or y) across it where it starts on the axis.
            internal GeoVector3 Out()
            {
                GeoVector3 across = Across();

                if (across.Length > OnAxis)
                {
                    return across.Normalize();
                }

                GeoVector3 axis = Axis.Normalize();
                GeoVector3 x = Math.Abs(axis.X) < 0.9 ? GeoVector3.XAxis : GeoVector3.YAxis;
                GeoVector3 plain = x.Subtract(axis.Multiply(x.DotProduct(axis))).Normalize();

                if (Way is GeoVector3 way)
                {
                    GeoVector3 square = way.Subtract(axis.Multiply(way.DotProduct(axis)));

                    // The way of x as it is, to the bit, for the spline made with it.
                    if (square.Length > 1E-6 && square.Normalize().Subtract(plain).Length > 1E-9)
                    {
                        return square.Normalize();
                    }
                }

                return plain;
            }

            // The point of the axis in the plane of the start.
            internal GeoPoint3 Centre()
            {
                GeoVector3 axis = Axis.Normalize();
                return Base + axis.Multiply(Base.GetVectorTo(Start).DotProduct(axis));
            }

            // The way the end lies from the axis: the way of the start, turned as the helix turns.
            internal GeoVector3 EndOut()
            {
                GeoVector3 u = Out();
                GeoVector3 v = Axis.Normalize().CrossProduct(u);
                double angle = 2.0 * Math.PI * (Turns - Math.Floor(Turns)) * (CounterClockwise ? 1.0 : -1.0);
                return u.Multiply(Math.Cos(angle)).Add(v.Multiply(Math.Sin(angle)));
            }

            internal GeoPoint3 TopPoint()
            {
                GeoPoint3 axisTop = Base + Axis.Normalize().Multiply(TurnHeight * Turns);
                return BaseRadius > OnAxis ? axisTop + EndOut().Multiply(TopRadius) : axisTop;
            }

            internal void Check()
            {
                if (!Base.IsValid || !Start.IsValid || !Axis.IsValid || !(Axis.Length > 0.0))
                {
                    throw new ArgumentException("A helix is made of finite points and an axis of a length.");
                }

                Guard.NonNegative(TopRadius, "topRadius", "A radius has to be a finite number, nought or more.");
                Guard.NonNegative(TurnHeight, "turnHeight", "A height has to be a finite number, nought or more.");

                if (!(Turns >= 0.0) || Turns > MostPieces / 8.0)
                {
                    throw new ArgumentOutOfRangeException(
                        "turns",
                        Turns,
                        "The turns of a helix are nought or more and at most 12 500."
                    );
                }

                if (!(TopRadius > 0.0 || BaseRadius > 0.0))
                {
                    throw new ArgumentException("A helix of no radius at either end is a line.");
                }
            }
        }

        private Shape Read()
        {
            var shape = new Shape(
                Point(10),
                Point(11),
                AxisVector,
                Number(40),
                Number(41),
                Number(42),
                CounterClockwise,
                Constrain
            );

            // A spline leaves a start on the axis the way its radius grows.
            if (shape.Axis.Length > 0.0 && !(shape.BaseRadius > OnAxis))
            {
                DxfSpline spline = ReadPlain();

                if (spline.NumControlPoints > 1)
                {
                    shape.Way = spline.ControlPoints[0].GetVectorTo(spline.ControlPoints[1]);
                }
            }

            return shape;
        }

        // The text of a group of the AcDbHelix part; null where it has none.
        private string GroupText(int code)
        {
            bool own = false;

            foreach (DxfTypedValue group in GetOwnGroups(0))
            {
                if (group.TypeCode == 100 && group.Value.Trim() == Marker)
                {
                    own = true;
                }
                else if (own && group.TypeCode == code)
                {
                    return group.Value.Trim();
                }
            }

            return null;
        }

        private double Number(int code) => Read(GroupText(code));

        private GeoPoint3 Point(int code) => new GeoPoint3(Number(code), Number(code + 10), Number(code + 20));

        private static double Read(string text) =>
            Numbers.TryRead(text, out double value) && Guard.IsFinite(value) ? value : 0.0;

        // The groups of the AcDbSpline part as they are.
        private List<KeyValuePair<int, string>> SplinePart() =>
            GetOwnGroups(0)
                .TakeWhile(g => !(g.TypeCode == 100 && g.Value.Trim() == Marker))
                .Select(g => new KeyValuePair<int, string>(g.TypeCode, g.Value))
                .ToList();

        // Makes the spline again and writes both parts.
        private void Make(Shape shape)
        {
            shape.Check();
            Write(SplineGroups(shape), shape);
        }

        private void Write(List<KeyValuePair<int, string>> spline, Shape shape)
        {
            var groups = new List<KeyValuePair<int, string>>(spline);
            AddHelix(groups, shape);
            // The record's own groups start at its first marker, which stays.
            var codes = new HashSet<int>(GetOwnGroups(0).Skip(1).Select(g => (int)g.TypeCode));
            codes.UnionWith(groups.Skip(1).Select(g => g.Key));
            ReplaceGroups(0, codes, groups.Skip(1).ToArray());
        }

        private static IEnumerable<DxfTypedValue> Groups(Shape shape)
        {
            shape.Check();

            // As AutoCAD's HELIX command, which makes none of no turns.
            if (!(shape.Turns > 0.0))
            {
                throw new ArgumentOutOfRangeException(
                    "turns",
                    shape.Turns,
                    "The turns of a new helix are above nought."
                );
            }

            List<KeyValuePair<int, string>> groups = SplineGroups(shape);
            AddHelix(groups, shape);
            return groups.Select(g => new DxfTypedValue(g.Key, g.Value));
        }

        private static void Add(List<KeyValuePair<int, string>> groups, int code, double value) =>
            groups.Add(new KeyValuePair<int, string>(code, Numbers.Exact(value + 0.0)));

        private static void Add(List<KeyValuePair<int, string>> groups, int code, double x, double y, double z)
        {
            Add(groups, code, x);
            Add(groups, code + 10, y);
            Add(groups, code + 20, z);
        }

        private static void AddWhole(List<KeyValuePair<int, string>> groups, int code, int value) =>
            groups.Add(new KeyValuePair<int, string>(code, value.ToString(CultureInfo.InvariantCulture)));

        private static void AddHelix(List<KeyValuePair<int, string>> groups, Shape shape)
        {
            groups.Add(new KeyValuePair<int, string>(100, Marker));
            // The release AutoCAD 2021 writes its helices as.
            AddWhole(groups, 90, 33);
            AddWhole(groups, 91, 174);
            Add(groups, 10, shape.Base.X, shape.Base.Y, shape.Base.Z);
            Add(groups, 11, shape.Start.X, shape.Start.Y, shape.Start.Z);
            Add(groups, 12, shape.Axis.X, shape.Axis.Y, shape.Axis.Z);
            Add(groups, 40, shape.TopRadius);
            Add(groups, 41, shape.Turns);
            Add(groups, 42, shape.TurnHeight);
            AddWhole(groups, 290, shape.CounterClockwise ? 1 : 0);
            AddWhole(groups, 280, (int)shape.Constrain);
        }

        private static List<KeyValuePair<int, string>> SplineGroups(Shape shape)
        {
            if (!(shape.Turns > 0.0))
            {
                return NoShape(shape.Start);
            }

            GeoVector3 up = shape.Axis.Normalize();
            GeoVector3 u = shape.Out();
            GeoVector3 v = up.CrossProduct(u);

            if (!shape.CounterClockwise)
            {
                v = v.Multiply(-1.0);
            }

            double baseRadius = shape.BaseRadius;
            double angle = 2.0 * Math.PI * shape.Turns;
            double rise = shape.TurnHeight / (2.0 * Math.PI);
            double widen = (shape.TopRadius - baseRadius) / angle;
            int pieces = Math.Max(1, Math.Min(MostPieces, (int)Math.Ceiling(angle / (Math.PI / 4.0) - 1E-9)));
            double step = angle / pieces;
            // The length of the handles that keeps a quarter of a circle, or less, nearest to it.
            double handle = 4.0 / 3.0 * Math.Tan(step / 4.0);
            var points = new List<GeoPoint3>(2 * pieces + 2);
            var knots = new List<double>(2 * pieces + 6) { 0.0, 0.0, 0.0, 0.0 };
            // The start itself, which may lie off the plane of the base.
            GeoVector3 offset = shape.Base.GetVectorTo(shape.Start);
            GeoPoint3 centre = shape.Base + up.Multiply(offset.DotProduct(up));

            (GeoPoint3, GeoVector3) At(double t)
            {
                double radius = baseRadius + widen * t;
                GeoVector3 out_ = u.Multiply(Math.Cos(t)).Add(v.Multiply(Math.Sin(t)));
                GeoVector3 along = v.Multiply(Math.Cos(t)).Subtract(u.Multiply(Math.Sin(t)));
                return (
                    centre + out_.Multiply(radius).Add(up.Multiply(rise * t)),
                    out_.Multiply(widen).Add(along.Multiply(radius)).Add(up.Multiply(rise))
                );
            }

            (GeoPoint3 from, GeoVector3 leaving) = At(0.0);
            points.Add(from);

            for (int i = 1; i <= pieces; i++)
            {
                double t = i == pieces ? angle : step * i;
                (GeoPoint3 to, GeoVector3 arriving) = At(t);
                points.Add(from + leaving.Multiply(handle));
                points.Add(to + arriving.Multiply(-handle));

                if (i < pieces)
                {
                    knots.Add(t);
                    knots.Add(t);
                }

                from = to;
                leaving = arriving;
            }

            points.Add(from);
            knots.AddRange(new[] { angle, angle, angle, angle });

            bool planar = !(shape.TurnHeight > 0.0);
            bool closed = points[0].DistanceTo(from) <= 1E-9;
            var groups = new List<KeyValuePair<int, string>> { new KeyValuePair<int, string>(100, "AcDbSpline") };

            if (planar)
            {
                Add(groups, 210, up.X, up.Y, up.Z);
            }

            AddWhole(groups, 70, (planar ? 8 : 0) | (closed ? 1 : 0));
            AddWhole(groups, 71, 3);
            AddWhole(groups, 72, knots.Count);
            AddWhole(groups, 73, points.Count);
            AddWhole(groups, 74, 0);
            Add(groups, 42, 1E-9);
            Add(groups, 43, 1E-10);

            foreach (double knot in knots)
            {
                Add(groups, 40, knot);
            }

            foreach (GeoPoint3 point in points)
            {
                Add(groups, 10, point.X, point.Y, point.Z);
            }

            return groups;
        }

        // A spline of no shape for a helix of no turns: closed and periodic, its control points at the start. AutoCAD 2021
        // writes three, and then does not open its own DXF ("Premature end of object"); four, with knots of a length, it opens.
        private static List<KeyValuePair<int, string>> NoShape(GeoPoint3 at)
        {
            var groups = new List<KeyValuePair<int, string>> { new KeyValuePair<int, string>(100, "AcDbSpline") };
            AddWhole(groups, 70, 3);
            AddWhole(groups, 71, 3);
            AddWhole(groups, 72, 8);
            AddWhole(groups, 73, 4);
            AddWhole(groups, 74, 0);
            Add(groups, 42, 1E-9);
            Add(groups, 43, 1E-10);

            for (int i = 0; i < 8; i++)
            {
                Add(groups, 40, i < 4 ? 0.0 : 1.0);
            }

            for (int i = 0; i < 4; i++)
            {
                Add(groups, 10, at.X, at.Y, at.Z);
            }

            return groups;
        }

        #endregion
    }
}
