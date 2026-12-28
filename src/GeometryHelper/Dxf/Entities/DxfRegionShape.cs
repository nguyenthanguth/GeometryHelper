using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// One loop of a REGION: the curves that bound it, joined end to end in the order the loop runs, as AutoCAD's <c>Explode</c>
    /// gives them for the region.
    /// </summary>
    /// <remarks>
    /// An outer loop runs counter-clockwise about the normal of its region and a hole clockwise. A whole circle or ellipse is one
    /// <see cref="DxfCircle"/> or <see cref="DxfEllipse"/>; each straight piece is a <see cref="DxfLine"/>, each piece of a circle
    /// a <see cref="DxfArc"/>, each piece of an ellipse a <see cref="DxfEllipse"/> of the parameters it spans, and each piece of a
    /// spline a <see cref="DxfSpline"/> of control points over the knots it spans, running as its edge does. The curves are in no
    /// drawing: <see cref="DxfBlockTableRecord.AppendEntity(DxfEntity)"/> adds them to one.
    /// </remarks>
    public sealed class DxfRegionLoop
    {
        private readonly AcisLoop _loop;
        private readonly AcisVec _normal;
        private IReadOnlyList<DxfCurve> _curves;

        internal DxfRegionLoop(AcisLoop loop, AcisVec normal)
        {
            _loop = loop;
            _normal = normal;
        }

        internal AcisLoop Loop => _loop;

        /// <summary>Gets whether the loop is a hole in the face it bounds.</summary>
        public bool IsHole => _loop.IsHole;

        /// <summary>Gets the area the loop encloses, not taking away its holes: a square of side 10 gives 100, hole or not.</summary>
        public double Area => _loop.Area(_normal);

        /// <summary>Gets the length of the loop: a circle of radius 7 gives 43.9823.</summary>
        public double Perimeter => _loop.Perimeter;

        /// <summary>The curves of the loop made anew, as <see cref="Curves"/> gives them, for the parts an Explode returns.</summary>
        internal IReadOnlyList<DxfCurve> NewCurves() =>
            _loop.Curves.Select(c => DxfRegionShape.ToEntity(c, _normal)).ToList().AsReadOnly();

        /// <summary>
        /// Gets the curves of the loop in the order it runs, each a new entity in no drawing; the same list on each call.
        /// </summary>
        public IReadOnlyList<DxfCurve> Curves
        {
            get
            {
                if (_curves == null)
                {
                    _curves = _loop.Curves.Select(c => DxfRegionShape.ToEntity(c, _normal)).ToList().AsReadOnly();
                }

                return _curves;
            }
        }
    }

    /// <summary>
    /// The shape of a planar REGION: the loops that bound its faces, outer loops and holes, with the area and the perimeter
    /// AutoCAD's <c>Region</c> gives for it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A box 40 by 30 with a circular hole of radius 5 in its middle has two loops, the circle first, a hole, then the box, and
    /// area 1 121.46 (1 200 less 78.54) and perimeter 171.42 (140 and 31.42). <see cref="Create"/> makes the shape of closed loops
    /// of lines, arcs, circles, ellipses, splines and polylines with bulges; <see cref="DxfUnknownEntity.GetRegionShape"/> reads the
    /// shape of a REGION that AutoCAD or this library wrote, and <see cref="DxfUnknownEntity.CreateRegion"/> makes a REGION of
    /// one.
    /// </para>
    /// <para>
    /// A spline edge is the spline itself, never a run of chords: its area and length are integrals along it, the booleans cut
    /// it at the parameters where it meets another curve, and ACIS data keeps its knots and control points. The closed spline
    /// through (0, 0), (20, 5), (25, 20), (10, 30) and (-5, 15) is a region of area 741.6562 and perimeter 97.4076, as
    /// AutoCAD 2021 has it.
    /// </para>
    /// <para>
    /// A region of AutoCAD whose ACIS body holds a face that is not flat has no shape here.
    /// </para>
    /// </remarks>
    public sealed class DxfRegionShape
    {
        private readonly List<DxfRegionLoop> _loops;

        internal DxfRegionShape(AcisBody body)
        {
            Body = body;
            _loops = new List<DxfRegionLoop>();

            foreach (AcisFace face in body.Faces)
            {
                foreach (AcisLoop loop in face.Loops)
                {
                    _loops.Add(new DxfRegionLoop(loop, face.Normal));
                }
            }
        }

        internal AcisBody Body { get; }

        /// <summary>Gets the loops of every face, the holes of a face before its outer loop.</summary>
        public IReadOnlyList<DxfRegionLoop> Loops => _loops.AsReadOnly();

        /// <summary>Gets the unit normal of the plane of the first face, as AutoCAD's <c>Region.Normal</c>: (0, 0, 1) for a region lying flat on the XY plane.</summary>
        public GeoVector3 Normal =>
            new GeoVector3(Body.Faces[0].Normal.X, Body.Faces[0].Normal.Y, Body.Faces[0].Normal.Z);

        /// <summary>Gets the area of the region: that of its outer loops less that of its holes, as AutoCAD's <c>Region.Area</c>.</summary>
        public double Area => Body.Area;

        /// <summary>Gets the perimeter of the region: the length of every loop, holes too, as AutoCAD's <c>Region.Perimeter</c>.</summary>
        public double Perimeter => Body.Perimeter;

        /// <summary>
        /// Makes the shape of one flat face from the curves of its outer loop and of each hole. The curves of a loop may come in
        /// any order and any way round, the lines and arcs of a loop joining end to end within the point tolerance; a circle,
        /// a whole ellipse or a closed polyline is a loop of itself. The outer loop is made to run counter-clockwise about the
        /// normal of its plane (+Z for a loop that lies flat on the XY plane) and a hole clockwise.
        /// </summary>
        /// <param name="outer">The curves of the outer loop: <see cref="DxfLine"/>, <see cref="DxfArc"/>, <see cref="DxfCircle"/>,
        /// <see cref="DxfEllipse"/>, <see cref="DxfSpline"/> (one of fit points alone is the cubic through them),
        /// <see cref="DxfPolyline"/> or <see cref="DxfPolyline2d"/>, the polylines with their bulges.</param>
        /// <param name="holes">The curves of each hole, or null for none. A hole lies inside the outer loop and apart from the
        /// other holes: it may touch them, but not go more than the tolerance over. Circles of some thousands of
        /// kilometres are compared by chords that stray up to 0.005 from them: of those, going over by 0.01 may pass.</param>
        /// <param name="tolerance">The tolerance: two ends within its point tolerance meet, and a point within it of the plane lies in it.</param>
        /// <returns>The shape.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the outer curves or a curve is null.</exception>
        /// <exception cref="ArgumentException">Thrown when a curve is of a type that cannot bound a region (a ray, a polyline of
        /// one vertex, a spline whose data makes no curve or breaks apart), a loop does not close, a loop intersects itself, a
        /// hole does not lie inside the outer loop (a circle of radius 5 on the side of a box), two holes overlap, or the loops
        /// do not lie in one plane. A spline with a cusp is refused too, as a loop that intersects itself: AutoCAD
        /// approximates such a curve.</exception>
        /// <example>
        /// A box 40 by 30 with a hole of radius 5: <c>DxfRegionShape.Create(new[] { box }, new[] { new[] { circle } },
        /// Tolerance.Default)</c> has area 1 121.46.
        /// </example>
        public static DxfRegionShape Create(
            IEnumerable<DxfCurve> outer,
            IEnumerable<IEnumerable<DxfCurve>> holes,
            Tolerance tolerance
        )
        {
            if (outer == null)
            {
                throw new ArgumentNullException(nameof(outer));
            }

            var holeCurves = new List<IReadOnlyList<AcisCurve>>();

            foreach (IEnumerable<DxfCurve> hole in holes ?? Enumerable.Empty<IEnumerable<DxfCurve>>())
            {
                holeCurves.Add(Curves(hole, nameof(holes)));
            }

            AcisBody body = AcisBody.Create(Curves(outer, nameof(outer)), holeCurves, tolerance.EqualPoint);
            return new DxfRegionShape(body);
        }

        /// <summary>Gets whether every edge of the shape lies in the plane of the first face of another, within the point tolerance.</summary>
        /// <param name="other">The other shape.</param>
        /// <param name="tolerance">The tolerance: a point within its point tolerance of the plane lies in it.</param>
        /// <returns>True where they lie in one plane: two regions on the XY plane, or one on the plane z = 5 and one on z = 5.0004.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the other shape is null.</exception>
        public bool IsCoplanarWith(DxfRegionShape other, Tolerance tolerance)
        {
            if (other == null)
            {
                throw new ArgumentNullException(nameof(other));
            }

            return AcisBoolean.Coplanar(Body, other.Body, tolerance.EqualPoint);
        }

        /// <summary>
        /// Gets what any of the shapes covers: a box 40 by 30 and a circle of radius 10 centred on its right edge give a shape of
        /// area 1 357.08 whose one loop is five lines and a half circle, the circle still a circle.
        /// </summary>
        /// <param name="shapes">The shapes, in one plane.</param>
        /// <param name="tolerance">The tolerance: its point tolerance is the distance within which two points are one.</param>
        /// <returns>The shape; two that lie far apart are one shape of two faces (a region of two lumps, as AutoCAD keeps them), a box
        /// and a circle inside it the box; null where nothing is covered.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the shapes or one of them is null.</exception>
        /// <exception cref="ArgumentException">Thrown when there is no shape, or the shapes do not lie in one plane, or an answer
        /// with splines cannot be traced back to them.</exception>
        /// <remarks>
        /// The library's booleans work on straight edges, so each curve is cut into chords, the booleans are run on them, and each
        /// edge of the answer is traced back to the curve it lies on: a line, an arc, an ellipse or a spline of the answer is that
        /// curve between exact ends (the meeting of two curves, or the end of one of the shapes' edges), as AutoCAD's solid
        /// modeler gives them, not a run of chords. A closed spline the answer goes round over its seam is two splines there.
        /// </remarks>
        public static DxfRegionShape Unite(IEnumerable<DxfRegionShape> shapes, Tolerance tolerance) =>
            Combine(shapes, null, tolerance, (bodies, tools) => AcisBoolean.Unite(bodies, tolerance));

        /// <summary>
        /// Gets what the shapes cover less what the tools cover: a box 40 by 30 less a circle of radius 10 centred on its right
        /// edge has area 1 042.92 and perimeter 151.42, the circle a notch of one arc in the right side; less a circle of radius
        /// 5 inside it, a face of two loops, the circle a hole.
        /// </summary>
        /// <param name="shapes">The shapes to take from, in one plane; their union is what is taken from.</param>
        /// <param name="tools">The shapes taken away, in the same plane.</param>
        /// <param name="tolerance">The tolerance, as <see cref="Unite"/> says.</param>
        /// <returns>The shape; null where nothing is left.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the shapes, the tools or one of them is null.</exception>
        /// <exception cref="ArgumentException">Thrown when there is no shape to take from, or the shapes and tools do not lie in one
        /// plane, or an answer with splines cannot be traced back to them.</exception>
        public static DxfRegionShape Subtract(
            IEnumerable<DxfRegionShape> shapes,
            IEnumerable<DxfRegionShape> tools,
            Tolerance tolerance
        )
        {
            if (tools == null)
            {
                throw new ArgumentNullException(nameof(tools));
            }

            return Combine(shapes, tools, tolerance, (bodies, away) => AcisBoolean.Subtract(bodies, away, tolerance));
        }

        /// <summary>
        /// Gets what every one of the shapes covers: a circle of radius 10 about (0, 0) and one about (10, 0) have a lens of area
        /// 122.84 and perimeter 41.89, two arcs.
        /// </summary>
        /// <param name="shapes">The shapes, in one plane.</param>
        /// <param name="tolerance">The tolerance, as <see cref="Unite"/> says.</param>
        /// <returns>The shape; null where they have nothing in common.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the shapes or one of them is null.</exception>
        /// <exception cref="ArgumentException">Thrown when there is no shape, or the shapes do not lie in one plane, or an answer
        /// with splines cannot be traced back to them.</exception>
        public static DxfRegionShape Intersect(IEnumerable<DxfRegionShape> shapes, Tolerance tolerance) =>
            Combine(shapes, null, tolerance, (bodies, tools) => AcisBoolean.Intersect(bodies, tolerance));

        private static DxfRegionShape Combine(
            IEnumerable<DxfRegionShape> shapes,
            IEnumerable<DxfRegionShape> tools,
            Tolerance tolerance,
            Func<IReadOnlyList<AcisBody>, IReadOnlyList<AcisBody>, AcisBody> run
        )
        {
            if (shapes == null)
            {
                throw new ArgumentNullException(nameof(shapes));
            }

            List<AcisBody> bodies = Bodies(shapes, nameof(shapes));
            List<AcisBody> away = tools == null ? new List<AcisBody>() : Bodies(tools, nameof(tools));

            if (bodies.Count == 0)
            {
                throw new ArgumentException("There is no shape to work on.", nameof(shapes));
            }

            AcisBody body = run(bodies, away);
            return body == null ? null : new DxfRegionShape(body);
        }

        private static List<AcisBody> Bodies(IEnumerable<DxfRegionShape> shapes, string name)
        {
            var bodies = new List<AcisBody>();

            foreach (DxfRegionShape shape in shapes)
            {
                bodies.Add((shape ?? throw new ArgumentNullException(name, "A shape is null.")).Body);
            }

            return bodies;
        }

        private static IReadOnlyList<AcisCurve> Curves(IEnumerable<DxfCurve> curves, string name)
        {
            if (curves == null)
            {
                throw new ArgumentNullException(name);
            }

            var made = new List<AcisCurve>();

            foreach (DxfCurve curve in curves)
            {
                if (curve == null)
                {
                    throw new ArgumentNullException(name, "A curve of a loop is null.");
                }

                made.AddRange(AcisInput.From(curve));
            }

            return made;
        }

        /// <summary>The entity of a curve of a loop: a line, a whole circle or ellipse about the face's normal, an arc, an elliptical arc, or a spline.</summary>
        internal static DxfCurve ToEntity(AcisCurve curve, AcisVec faceNormal)
        {
            if (curve.IsSpline)
            {
                // In the direction of its edge, as a line is, and with the flags AutoCAD's Explode gives it.
                AcisSpline spline = curve.AgainstEdge ? curve.Spline.Reversed() : curve.Spline;

                // A knot run turned over twice is the run it was, its sign of nought made plain.
                return new DxfSpline(
                    spline.Degree,
                    spline.Weights != null,
                    curve.Closure > 0,
                    curve.Closure == 2,
                    spline.Points,
                    spline.Knots.Select(k => k == 0.0 ? 0.0 : k),
                    spline.Weights,
                    1E-10,
                    1E-9
                );
            }

            if (curve.IsLine)
            {
                return curve.AgainstEdge
                    ? new DxfLine(Point(curve.End), Point(curve.Start))
                    : new DxfLine(Point(curve.Start), Point(curve.End));
            }

            // An arc comes out counter-clockwise about the face's normal, as AutoCAD's Explode gives it, whichever way its loop
            // runs: the notch a circle cuts in a box is an arc from its far end to its near one.
            if (!curve.IsFull && curve.Normal.Dot(faceNormal) < 0.0)
            {
                curve = curve.Reversed();
            }

            bool circle = Math.Abs(curve.Ratio - 1.0) < 1E-12;

            if (curve.IsFull)
            {
                if (circle)
                {
                    return new DxfCircle(Point(curve.Center), Vector(faceNormal), curve.Major.Length);
                }

                // As AutoCAD's Explode gives it: the major axis of the curve, the parameter running from -pi to pi, so that the
                // ellipse starts where the loop does. Normalize ACIS ratio > 1 by swapping major/minor axes and shifting by -pi/2.
                AcisVec major = curve.Major;
                double ratio = curve.Ratio;
                double t0 = curve.T0;
                double t1 = curve.T1;

                if (ratio > 1.0)
                {
                    major = faceNormal.Cross(major) * ratio;
                    ratio = 1.0 / ratio;
                    t0 -= Math.PI / 2.0;
                    t1 -= Math.PI / 2.0;
                }

                var whole = new DxfEllipse(
                    Point(curve.Center),
                    Vector(faceNormal),
                    Vector(major),
                    ratio,
                    0.0,
                    2.0 * Math.PI
                );
                whole.StartParam = t0;
                whole.EndParam = t1;
                return whole;
            }

            if (circle)
            {
                AcisVec x = AcisBody.ArbitraryX(curve.Normal);
                AcisVec y = curve.Normal.Cross(x);
                double Angle(AcisVec p) => Math.Atan2((p - curve.Center).Dot(y), (p - curve.Center).Dot(x));
                return new DxfArc(
                    Point(curve.Center),
                    Vector(curve.Normal),
                    curve.Major.Length,
                    Angle(curve.Start),
                    Angle(curve.End)
                );
            }

            AcisVec arcMajor = curve.Major;
            double arcRatio = curve.Ratio;
            double arcT0 = curve.T0;
            double arcT1 = curve.T1;

            if (arcRatio > 1.0)
            {
                arcMajor = curve.Normal.Cross(arcMajor) * arcRatio;
                arcRatio = 1.0 / arcRatio;
                arcT0 -= Math.PI / 2.0;
                arcT1 -= Math.PI / 2.0;
            }

            var ellipse = new DxfEllipse(
                Point(curve.Center),
                Vector(curve.Normal),
                Vector(arcMajor),
                arcRatio,
                0.0,
                2.0 * Math.PI
            );
            ellipse.StartParam = arcT0;
            ellipse.EndParam = arcT1;
            return ellipse;
        }

        private static GeoPoint3 Point(AcisVec v) => new GeoPoint3(v.X, v.Y, v.Z);

        private static GeoVector3 Vector(AcisVec v) => new GeoVector3(v.X, v.Y, v.Z);
    }
}
