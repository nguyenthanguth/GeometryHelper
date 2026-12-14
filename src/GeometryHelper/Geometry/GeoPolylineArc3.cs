using System;
using System.Collections.Generic;
using System.Threading;
using GeometryHelper.Core;
using GeometryHelper.Enums;

namespace GeometryHelper.Geometry
{
    /// <summary>
    /// An open chain in space whose pieces may be arcs.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The twin of <see cref="GeoPolylineArc2"/>, laid out the way a drawing holds one: vertices, with the
    /// bulge of the edge <em>leaving</em> each, and now the plane that bulge is read in as well. A chain
    /// like this is what a reinforcing bar is: straight runs with a tangent arc at every bend, and the
    /// bends need not all lie in one plane.
    /// </para>
    /// <para>
    /// Coplanarity is <b>not</b> required, exactly as <see cref="GeoPolyline3"/> requires none. A chain
    /// that does happen to be flat says so through <see cref="IsPlanar()"/>, and a closed loop of arcs that
    /// is flat belongs in <see cref="GeoPolygonArc3"/> instead, which enforces it and can therefore answer
    /// about area and about what is inside.
    /// </para>
    /// <para>
    /// What is exact here is what can be worked out on the curve itself: its length, walking along it,
    /// the point of it nearest another point, its box, moving it, turning it round, and flattening it.
    /// Measuring it against another shape in space is not, because the distance from an arc to anything but
    /// a point has no closed form once the two are not in one plane. For that, sample it with
    /// <see cref="ToPolyline3(double)"/>, which puts the accuracy in the call.
    /// </para>
    /// </remarks>
    public sealed partial class GeoPolylineArc3 : IEquatable<GeoPolylineArc3>
    {
        private readonly GeoPoint3[] _vertices;
        private readonly double[] _bulges;

        // The normal of the edge leaving each vertex. Where every arc of the chain has the one same normal, and the last vertex
        // (which no edge leaves) carries neither a bulge nor a normal, as a polyline with a bulge read from a drawing is, the
        // array is not kept: the normal of an edge is _arcNormal where its bulge is not nought and of no length where it is, and
        // the array is made the first time Normals is asked for.
        private GeoVector3[] _normals;
        private readonly GeoVector3 _arcNormal;

        /// <summary>
        /// Gets the vertices of the chain, in order.
        /// </summary>
        public IReadOnlyList<GeoPoint3> Vertices => _vertices;

        /// <summary>
        /// Gets the bulge of each edge: the one at an index belongs to the edge leaving that vertex, so the
        /// last vertex of an open chain has none.
        /// </summary>
        public IReadOnlyList<double> Bulges => _bulges;

        /// <summary>
        /// Gets the normal each bulge is read about, laid out the way the bulges are; of no length at all
        /// where the edge is straight.
        /// </summary>
        /// <remarks>
        /// A chain whose arcs all share one normal holds no list of them until this is asked for: the list is then made and
        /// kept, the same one for every call. <see cref="GetNormalAt(int)"/> reads the normal of one edge without making it.
        /// </remarks>
        public IReadOnlyList<GeoVector3> Normals => _normals ?? KeepNormals();

        /// <summary>The array of the normals of a chain whose arcs share one, made and kept: the same array for every call and every thread.</summary>
        private GeoVector3[] KeepNormals()
        {
            GeoVector3[] made = NormalsMade();
            return Interlocked.CompareExchange(ref _normals, made, null) ?? made;
        }

        /// <summary>The normal of each vertex as an array of its own, not kept.</summary>
        private GeoVector3[] NormalsMade()
        {
            var made = new GeoVector3[_bulges.Length];

            for (int i = 0; i < made.Length; i++)
            {
                made[i] = _bulges[i] != 0.0 ? _arcNormal : default(GeoVector3);
            }

            return made;
        }

        /// <summary>The normal an edge is read about.</summary>
        private GeoVector3 NormalAt(int index) =>
            _normals != null ? _normals[index]
            : _bulges[index] != 0.0 ? _arcNormal
            : default(GeoVector3);

        /// <summary>
        /// Initializes a chain of straight pieces.
        /// </summary>
        /// <param name="vertices">The vertices, in order; at least two, and no two neighbours in the same place.</param>
        /// <exception cref="ArgumentNullException">Thrown when the vertices are null.</exception>
        /// <exception cref="ArgumentException">Thrown when fewer than two distinct vertices are given.</exception>
        public GeoPolylineArc3(IEnumerable<GeoPoint3> vertices)
            : this(vertices, null, null) { }

        /// <summary>
        /// Initializes a chain whose pieces may be arcs.
        /// </summary>
        /// <param name="vertices">The vertices, in order; at least two, and no two neighbours in the same place.</param>
        /// <param name="bulges">The bulge of the edge leaving each vertex; null or short means the rest are straight, and anything past the last edge is ignored.</param>
        /// <param name="normals">The plane each bulge is read about, laid out the way the bulges are; only wanted where a bulge is not nought.</param>
        /// <exception cref="ArgumentNullException">Thrown when the vertices are null.</exception>
        /// <exception cref="ArgumentException">Thrown when fewer than two distinct vertices are given, or when a bulge that is not nought comes with no usable plane.</exception>
        public GeoPolylineArc3(
            IEnumerable<GeoPoint3> vertices,
            IEnumerable<double> bulges,
            IEnumerable<GeoVector3> normals
        )
            : this(vertices, bulges, normals, Tolerance.Global) { }

        /// <summary>
        /// Initializes a chain whose pieces may be arcs, within a tolerance.
        /// </summary>
        /// <param name="vertices">The vertices, in order; at least two, and no two neighbours in the same place.</param>
        /// <param name="bulges">The bulge of the edge leaving each vertex; null or short means the rest are straight.</param>
        /// <param name="normals">The plane each bulge is read about; only wanted where a bulge is not nought.</param>
        /// <param name="tolerance">The tolerance, which decides when two vertices are in the same place and how square to its chord a normal must be.</param>
        /// <remarks>
        /// A vertex within the point tolerance of the one kept before it is dropped, and so is the edge between the
        /// two, which has no length; the edge running on from the dropped vertex keeps its own bulge and normal. The
        /// chain (0, 0, 0), (10, 0, 0), (10.0004, 0, 0), (20, 0, 0) with bulges 0, 0, 1 about Z is the straight edge
        /// to (10, 0, 0) and then the half circle of bulge 1 from there to (20, 0, 0).
        /// </remarks>
        /// <exception cref="ArgumentException">
        /// Thrown when a bulge is not a finite number, or a vertex at either end of an edge that bulges is not a finite point.
        /// </exception>
        public GeoPolylineArc3(
            IEnumerable<GeoPoint3> vertices,
            IEnumerable<double> bulges,
            IEnumerable<GeoVector3> normals,
            Tolerance tolerance
        )
        {
            if (vertices == null)
                throw new ArgumentNullException(nameof(vertices));

            // What is given is read where it stands when it can be, a list or an array, and copied only when it is a sequence.
            IReadOnlyList<double> givenBulges =
                bulges == null ? Array.Empty<double>() : bulges as IReadOnlyList<double> ?? new List<double>(bulges);

            Guard.Argument(Guard.AreFinite(givenBulges), nameof(bulges), "A bulge has to be a finite number.");
            IReadOnlyList<GeoVector3> givenNormals =
                normals == null
                    ? Array.Empty<GeoVector3>()
                    : normals as IReadOnlyList<GeoVector3> ?? new List<GeoVector3>(normals);
            IReadOnlyList<GeoPoint3> given = vertices as IReadOnlyList<GeoPoint3> ?? new List<GeoPoint3>(vertices);

            // The vertices kept, in arrays that are the size of the vertices given and shrink only where some are dropped.
            int room = given.Count;
            var kept = new GeoPoint3[room];
            var keptBulges = new double[room];

            // The normals are kept in an array only once two arcs are given different ones, or the last vertex is given a bulge or
            // a normal: a normal given with no bulge is never read (the edge below takes none), and the arcs that share one are
            // told by their bulges.
            GeoVector3[] keptNormals = null;
            GeoVector3 common = default(GeoVector3);
            GeoVector3 lastNormal = default(GeoVector3);
            bool haveCommon = false;
            int count = 0;

            for (int index = 0; index < given.Count; index++)
            {
                GeoPoint3 vertex = given[index];
                double bulge = index < givenBulges.Count ? givenBulges[index] : 0.0;
                GeoVector3 normal = index < givenNormals.Count ? givenNormals[index] : default(GeoVector3);

                // Two vertices in the same place leave an edge with no length, which no arc and no segment
                // can be drawn along; the later one goes, as GeoPolyline3 drops it too. The edge that vanishes
                // is the one between them, so the vertex kept takes the bulge and the plane of the edge running
                // on from the one dropped, which still has its length.
                if (count > 0 && kept[count - 1].IsEqualTo(vertex, tolerance))
                {
                    keptNormals = keptNormals ?? NormalsOfSharedArcs(keptBulges, count, common, room);
                    keptBulges[count - 1] = bulge;
                    keptNormals[count - 1] = normal;
                    continue;
                }

                kept[count] = vertex;
                keptBulges[count] = bulge;
                lastNormal = normal;

                if (keptNormals != null)
                {
                    keptNormals[count] = normal;
                }
                else if (bulge != 0.0)
                {
                    if (!haveCommon)
                    {
                        common = normal;
                        haveCommon = true;
                    }
                    else if (!SameBits(common, normal))
                    {
                        keptNormals = NormalsOfSharedArcs(keptBulges, count, common, room);
                        keptNormals[count] = normal;
                    }
                }

                count++;
            }

            if (count < 2)
            {
                throw new ArgumentException("A chain needs at least 2 distinct vertices.", nameof(vertices));
            }

            // No edge leaves the last vertex, so what it is given is kept as it was given, which only an array can do unless it
            // is nothing at all: no bulge and a normal of no length.
            if (keptNormals == null && (keptBulges[count - 1] != 0.0 || !SameBits(lastNormal, default(GeoVector3))))
            {
                keptNormals = NormalsOfSharedArcs(keptBulges, count - 1, common, room);
                keptNormals[count - 1] = lastNormal;
            }

            if (count != kept.Length)
            {
                Array.Resize(ref kept, count);
                Array.Resize(ref keptBulges, count);

                if (keptNormals != null)
                {
                    Array.Resize(ref keptNormals, count);
                }
            }

            _vertices = kept;
            _bulges = keptBulges;
            _normals = keptNormals;

            GeoVector3 unit = default(GeoVector3);

            // Building every edge once here is what turns a bad plane into an exception at construction
            // rather than into a wrong answer somewhere later on.
            for (int i = 0; i < EdgeCount; i++)
            {
                // An arc bulges between two finite vertices, which the edge would refuse by names of its own; a straight
                // edge, as a segment, may have an end of NaN.
                Guard.Argument(
                    _bulges[i] == 0.0 || (_vertices[i].IsValid && _vertices[i + 1].IsValid),
                    nameof(vertices),
                    Guard.NotFinitePoint
                );

                GeoEdge3 edge = new GeoEdge3(
                    _vertices[i],
                    _vertices[i + 1],
                    _bulges[i],
                    _normals != null ? _normals[i]
                        : _bulges[i] != 0.0 ? common
                        : default(GeoVector3),
                    tolerance
                );

                _bulges[i] = edge.Bulge;

                if (_normals != null)
                {
                    _normals[i] = edge.Normal;
                }
                else if (edge.Bulge != 0.0)
                {
                    // The one normal the arcs share, as an edge makes it of the one given: the same for each.
                    unit = edge.Normal;
                }
            }

            _arcNormal = unit;
        }

        /// <summary>The normals of the vertices of a chain whose arcs shared the one given so far, in an array of its own to put different ones in.</summary>
        private static GeoVector3[] NormalsOfSharedArcs(double[] bulges, int count, GeoVector3 common, int room)
        {
            var normals = new GeoVector3[room];

            for (int i = 0; i < count; i++)
            {
                normals[i] = bulges[i] != 0.0 ? common : default(GeoVector3);
            }

            return normals;
        }

        /// <summary>Whether two vectors are the same to the last bit, so that a normal taken for one is the other.</summary>
        private static bool SameBits(GeoVector3 a, GeoVector3 b) =>
            BitConverter.DoubleToInt64Bits(a.X) == BitConverter.DoubleToInt64Bits(b.X)
            && BitConverter.DoubleToInt64Bits(a.Y) == BitConverter.DoubleToInt64Bits(b.Y)
            && BitConverter.DoubleToInt64Bits(a.Z) == BitConverter.DoubleToInt64Bits(b.Z);

        /// <summary>
        /// Initializes a chain from edges that run end to end.
        /// </summary>
        /// <param name="edges">The edges, each starting where the one before it ended.</param>
        /// <exception cref="ArgumentNullException">Thrown when the edges are null.</exception>
        /// <exception cref="ArgumentException">Thrown when no edges are given, or one does not start where the one before it ended.</exception>
        public GeoPolylineArc3(IEnumerable<GeoEdge3> edges)
        {
            if (edges == null)
                throw new ArgumentNullException(nameof(edges));

            var vertices = new List<GeoPoint3>();
            var bulges = new List<double>();
            var normals = new List<GeoVector3>();

            foreach (GeoEdge3 edge in edges)
            {
                if (vertices.Count == 0)
                {
                    vertices.Add(edge.StartPoint);
                }
                else if (!vertices[vertices.Count - 1].IsEqualTo(edge.StartPoint))
                {
                    throw new ArgumentException("The edges of a chain must run end to end.", nameof(edges));
                }

                bulges.Add(edge.Bulge);
                normals.Add(edge.Normal);
                vertices.Add(edge.EndPoint);
            }

            if (vertices.Count < 2)
            {
                throw new ArgumentException("A chain needs at least one edge.", nameof(edges));
            }

            bulges.Add(0.0);
            normals.Add(default(GeoVector3));

            _vertices = vertices.ToArray();
            _bulges = bulges.ToArray();
            _normals = normals.ToArray();
        }

        /// <summary>
        /// Initializes a chain from a straight one, with no bulges.
        /// </summary>
        /// <param name="polyline">The straight chain to widen.</param>
        /// <exception cref="ArgumentNullException">Thrown when the chain is null.</exception>
        /// <remarks>
        /// Widening loses nothing: every edge simply carries a bulge of zero. It is <see cref="Flatten()"/>
        /// going the other way that throws the curves away.
        /// </remarks>
        public GeoPolylineArc3(GeoPolyline3 polyline)
            : this(Required(polyline).Vertices, null, null) { }

        /// <summary>
        /// Gets the number of vertices.
        /// </summary>
        public int VertexCount => _vertices.Length;

        /// <summary>
        /// Gets the number of edges, which is one fewer than the number of vertices.
        /// </summary>
        public int EdgeCount => _vertices.Length - 1;

        /// <summary>
        /// Gets the vertex at an index.
        /// </summary>
        public GeoPoint3 this[int index] => _vertices[index];

        /// <summary>
        /// Gets the point the chain starts from.
        /// </summary>
        public GeoPoint3 StartPoint => _vertices[0];

        /// <summary>
        /// Gets the point the chain ends at.
        /// </summary>
        public GeoPoint3 EndPoint => _vertices[_vertices.Length - 1];

        /// <summary>
        /// Gets the point half way along the chain, measured along its arcs.
        /// </summary>
        public GeoPoint3 MidPoint => GetPointAtDistance(Length * 0.5);

        /// <summary>
        /// Gets the bulge of the edge leaving a vertex.
        /// </summary>
        public double GetBulgeAt(int index) => _bulges[index];

        /// <summary>
        /// Gets the plane the bulge leaving a vertex is read about.
        /// </summary>
        public GeoVector3 GetNormalAt(int index) => NormalAt(index);

        /// <summary>
        /// Gets the edge at an index.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when there is no edge at that index.</exception>
        public GeoEdge3 GetEdgeAt(int index)
        {
            if (index < 0 || index >= EdgeCount)
            {
                throw new ArgumentOutOfRangeException(nameof(index), "The chain has no edge at that index.");
            }

            return _bulges[index] == 0.0
                ? new GeoEdge3(_vertices[index], _vertices[index + 1])
                : new GeoEdge3(_vertices[index], _vertices[index + 1], _bulges[index], NormalAt(index));
        }

        /// <summary>
        /// Gets the edges of the chain, in order.
        /// </summary>
        public IEnumerable<GeoEdge3> GetEdges()
        {
            for (int i = 0; i < EdgeCount; i++)
            {
                yield return GetEdgeAt(i);
            }
        }

        /// <summary>
        /// Gets the length of the chain, measured along its arcs rather than across their chords.
        /// </summary>
        public double Length => ArcChain3.LengthOf(ArcChain3.EdgesOf(this));

        /// <summary>
        /// Gets the point a given way along the chain, from nought at the start to one at the end.
        /// </summary>
        public GeoPoint3 GetPointAtParameter(double parameter) => GetPointAtDistance(GetDistanceAtParameter(parameter));

        /// <summary>
        /// Gets the point a given distance along the chain, walked along its arcs.
        /// </summary>
        public GeoPoint3 GetPointAtDistance(double distance) =>
            ArcChain3.PointAtDistance(ArcChain3.EdgesOf(this), distance);

        /// <summary>
        /// Gets the distance along the chain at a given parameter.
        /// </summary>
        public double GetDistanceAtParameter(double parameter)
        {
            double held =
                parameter < 0.0 ? 0.0
                : parameter > 1.0 ? 1.0
                : parameter;

            return held * Length;
        }

        /// <summary>
        /// Gets the parameter at a given distance along the chain.
        /// </summary>
        public double GetParameterAtDistance(double distance)
        {
            double length = Length;

            if (length <= 0.0)
            {
                return 0.0;
            }

            double held =
                distance < 0.0 ? 0.0
                : distance > length ? length
                : distance;

            return held / length;
        }

        /// <summary>
        /// Gets the distance along the chain to the point on it nearest another point.
        /// </summary>
        public double GetDistanceAtPoint(GeoPoint3 point) => GetDistanceAtPoint(point, Tolerance.Global);

        /// <summary>
        /// Gets the distance along the chain to the point on it nearest another point, within a tolerance.
        /// </summary>
        /// <remarks>
        /// A straight edge is the edge it is however short, as <see cref="GetClosestPointOnBoundary(GeoPoint3, Tolerance)"/>
        /// reads it: at a hundredth, the chain from (-7, -7, 0) to the origin, on to (0.008, 0, 0) and to (7, -7, 0) puts
        /// (0.006, 0.02, 0) 9.9055 along, 0.006 along its edge 0.008 long, where it put it 9.9075 along, at the start of the next
        /// edge.
        /// </remarks>
        public double GetDistanceAtPoint(GeoPoint3 point, Tolerance tolerance) =>
            ArcChain3.DistanceAtPoint(ArcChain3.EdgesOf(this), point, tolerance);

        /// <summary>
        /// Gets the parameter of the point on the chain nearest another point.
        /// </summary>
        public double GetParameterAtPoint(GeoPoint3 point) => GetParameterAtPoint(point, Tolerance.Global);

        /// <summary>
        /// Gets the parameter of the point on the chain nearest another point, within a tolerance.
        /// </summary>
        public double GetParameterAtPoint(GeoPoint3 point, Tolerance tolerance) =>
            GetParameterAtDistance(GetDistanceAtPoint(point, tolerance));

        /// <summary>
        /// Determines whether a point lies on the chain.
        /// </summary>
        public bool IsPointOn(GeoPoint3 point) => IsPointOn(point, Tolerance.Global);

        /// <summary>
        /// Determines whether a point lies on the chain, within a tolerance.
        /// </summary>
        public bool IsPointOn(GeoPoint3 point, Tolerance tolerance) =>
            DistanceTo(point, tolerance) <= tolerance.EqualPoint;

        /// <summary>
        /// Says where a point sits relative to the chain; a curve never answers Inside.
        /// </summary>
        public PointLocation Locate(GeoPoint3 point) => Locate(point, Tolerance.Global);

        /// <summary>
        /// Says where a point sits relative to the chain, within a tolerance.
        /// </summary>
        public PointLocation Locate(GeoPoint3 point, Tolerance tolerance) =>
            IsPointOn(point, tolerance) ? PointLocation.OnSide : PointLocation.OutSide;

        /// <summary>
        /// Gets the smallest axis-aligned box holding the chain.
        /// </summary>
        /// <remarks>
        /// Each arc is boxed by the arc and not by its chord, so a bulge reaching out past its ends is
        /// inside the box that comes back.
        /// </remarks>
        public GeoAabb3 GetAabb()
        {
            GeoAabb3 box = GetEdgeAt(0).GetAabb();

            for (int i = 1; i < EdgeCount; i++)
            {
                box = box.Union(GetEdgeAt(i).GetAabb());
            }

            return box;
        }

        /// <summary>
        /// Determines whether the whole chain, arcs and all, lies in one plane.
        /// </summary>
        public bool IsPlanar() => IsPlanar(Tolerance.Global);

        /// <summary>
        /// Determines whether the whole chain, arcs and all, lies in one plane, within a tolerance.
        /// </summary>
        public bool IsPlanar(Tolerance tolerance) => TryGetPlane(out _, tolerance);

        /// <summary>
        /// Gets the plane the whole chain lies in, when it lies in one.
        /// </summary>
        public bool TryGetPlane(out GeoPlane3 plane) => TryGetPlane(out plane, Tolerance.Global);

        /// <summary>
        /// Gets the plane the whole chain lies in, when it lies in one, within a tolerance.
        /// </summary>
        /// <param name="plane">The plane, when there is one.</param>
        /// <param name="tolerance">The tolerance; the planar threshold decides how flat is flat enough.</param>
        /// <returns>true if one plane holds every vertex and every arc; otherwise, false.</returns>
        /// <remarks>
        /// <para>
        /// The vertices alone are not enough to settle it: two straight runs and the bends between them can
        /// all share a plane while an arc bulges out of it, so every arc is asked how far it stands off the
        /// plane, and the planar tolerance decides. The angle of its own plane decides nothing: a half circle
        /// 1 000 across turned 0.99 degrees out stands 8.64 off, and a bend that barely bows lies in the plane
        /// however it is turned.
        /// </para>
        /// <para>
        /// The plane is the one the vertices lie in (see <see cref="GeoPolyline3.TryGetPlane(out GeoPlane3, Tolerance)"/>).
        /// Where the vertices all lie on one line, as the two ends of a half circle do, the first arc's own plane
        /// is taken, and holds the chain when the vertices lie in it and every other arc turns in it too.
        /// </para>
        /// </remarks>
        public bool TryGetPlane(out GeoPlane3 plane, Tolerance tolerance)
        {
            if (
                !new GeoPolyline3(_vertices).TryGetPlane(out plane, tolerance)
                && !TryGetPlaneOfFirstArc(tolerance, out plane)
            )
            {
                return false;
            }

            for (int i = 0; i < EdgeCount; i++)
            {
                if (_bulges[i] == 0.0)
                {
                    continue;
                }

                if (!Arc3.LiesIn(plane, _vertices[i], _vertices[i + 1], _bulges[i], NormalAt(i), tolerance))
                {
                    plane = default(GeoPlane3);
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// The plane of the first arc, through its start: the one plane a chain whose vertices lie on one line can
        /// lie in. None when the chain has no arc or the vertices stand off that plane.
        /// </summary>
        private bool TryGetPlaneOfFirstArc(Tolerance tolerance, out GeoPlane3 plane)
        {
            plane = default(GeoPlane3);

            for (int i = 0; i < EdgeCount; i++)
            {
                if (_bulges[i] == 0.0)
                {
                    continue;
                }

                if (!NormalAt(i).TryGetNormal(out GeoVector3 normal, tolerance))
                {
                    return false;
                }

                GeoPlane3 candidate = new GeoPlane3(_vertices[i], normal);

                if (!candidate.ContainsAll(_vertices, tolerance))
                {
                    return false;
                }

                plane = candidate;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Gets the chain with its arcs thrown away, leaving the chords.
        /// </summary>
        /// <remarks>
        /// This is the one operation here that loses something, and it loses it in the obvious way: each
        /// arc becomes the straight line between its ends. <see cref="ToPolyline3(double)"/> keeps the shape
        /// to whatever accuracy is asked for instead, as <see cref="GeoPolylineArc2.Flatten()"/> cuts each arc into pieces.
        /// Every vertex is kept, however short a leg: at a millionth, the chain (0, 0, 0), (10, 0, 0), (10, 0, 10) filleted
        /// at 0.0005 flattens turning at both ends of its arc, 0.0007 apart, where it was put back together within the
        /// global tolerance of a thousandth and came back turning once.
        /// </remarks>
        public GeoPolyline3 Flatten() => new GeoPolyline3(_vertices, false);

        /// <summary>
        /// Gets the chain as a straight one following its arcs to a given accuracy.
        /// </summary>
        /// <param name="chordTolerance">How far the straight pieces may fall inside an arc.</param>
        /// <returns>A straight chain no point of which stands further than the chord tolerance from this one.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the tolerance is not a positive number, or needs more than 1 048 576 pieces for one arc.</exception>
        /// <remarks>
        /// This is how to measure a curved chain against anything but a point: the distance from an arc in
        /// space to a segment, to another arc or to a body has no closed form, so the library does not
        /// pretend to one. Sampling here puts the accuracy in the call, where it can be seen. The promise holds however fine
        /// the tolerance and however large the radius: a bend of radius 50 000 turning a quarter within 1E-4 is 12 419
        /// pieces. The chain merges points closer together than the point tolerance, so chords shorter than that are not kept,
        /// as for <see cref="GeoPolylineArc2.Flatten(double)"/>; the writers keep every chord.
        /// </remarks>
        public GeoPolyline3 ToPolyline3(double chordTolerance) => ToPolyline3(chordTolerance, Tolerance.Global);

        /// <summary>
        /// Samples the chain as a straight one, a point going only where it lands further than a tolerance from the one kept
        /// before it.
        /// </summary>
        /// <remarks>
        /// For a body swept along the chain at a tolerance of its own: the public form merges within the global tolerance, so
        /// that chords shorter than it are not kept.
        /// </remarks>
        internal GeoPolyline3 ToPolyline3(double chordTolerance, Tolerance tolerance)
        {
            if (double.IsNaN(chordTolerance) || chordTolerance <= 0.0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(chordTolerance),
                    "A chord tolerance has to be a positive number."
                );
            }

            var points = new List<GeoPoint3> { StartPoint };

            for (int i = 0; i < EdgeCount; i++)
            {
                GeoEdge3 edge = GetEdgeAt(i);

                if (!edge.IsArc)
                {
                    points.Add(edge.EndPoint);
                    continue;
                }

                GeoArc3 arc = edge.ToArc();
                GeoPolyline3 sampled = arc.ToPolyline(
                    Internal.Tessellation.SegmentsForArc(arc.Radius, Math.Abs(arc.SweptAngle), chordTolerance),
                    tolerance
                );

                for (int j = 1; j < sampled.VertexCount; j++)
                {
                    points.Add(sampled[j]);
                }
            }

            return new GeoPolyline3(points, tolerance);
        }

        /// <summary>
        /// Rounds every corner of this chain by the same radius.
        /// </summary>
        /// <remarks>
        /// This is how a reinforcing bar is built: the points it turns at, and one bending radius. Each
        /// corner is rounded in the plane of its own two legs, so the bends need not share a plane, and a
        /// corner with too little edge to give, or none to turn, is left as it was.
        /// </remarks>
        public GeoPolylineArc3 Fillet(double radius) => Corner3.Fillet(this, radius);

        /// <summary>
        /// Rounds every corner of this chain by the same radius, within a tolerance.
        /// </summary>
        public GeoPolylineArc3 Fillet(double radius, Tolerance tolerance) => Corner3.Fillet(this, radius, tolerance);

        /// <summary>
        /// Rounds the corners of this chain, each by its own radius.
        /// </summary>
        /// <param name="radii">The radius wanted at each vertex, read the way the bulges are read. A radius of nought leaves that corner alone, and a short list leaves the rest of the chain alone.</param>
        public GeoPolylineArc3 Fillet(System.Collections.Generic.IReadOnlyList<double> radii) =>
            Corner3.Fillet(this, radii);

        /// <summary>
        /// Rounds the corners of this chain, each by its own radius, within a tolerance.
        /// </summary>
        public GeoPolylineArc3 Fillet(System.Collections.Generic.IReadOnlyList<double> radii, Tolerance tolerance) =>
            Corner3.Fillet(this, radii, tolerance);

        /// <summary>
        /// Rounds one named corner of this chain.
        /// </summary>
        public bool TryFilletAt(int index, double radius, out GeoPolylineArc3 result) =>
            Corner3.TryFilletAt(this, index, radius, out result);

        /// <summary>
        /// Rounds one named corner of this chain, within a tolerance.
        /// </summary>
        public bool TryFilletAt(int index, double radius, out GeoPolylineArc3 result, Tolerance tolerance) =>
            Corner3.TryFilletAt(this, index, radius, out result, tolerance);

        /// <summary>
        /// Cuts every corner of the chain back by the same distance.
        /// </summary>
        /// <remarks>Only a corner between two straight legs is cut. A leg that curves leaves at a tangent, so cutting the corner off it would move the cut onto the arc and change its radius.</remarks>
        public GeoPolylineArc3 Chamfer(double distance) => Corner3.Chamfer(this, distance);

        /// <summary>
        /// Cuts every corner of the chain back by the same distance, within a tolerance.
        /// </summary>
        public GeoPolylineArc3 Chamfer(double distance, Tolerance tolerance) =>
            Corner3.Chamfer(this, distance, tolerance);

        /// <summary>
        /// Cuts every corner of the chain back, by one distance along the way in and another along the way out.
        /// </summary>
        public GeoPolylineArc3 Chamfer(double distance1, double distance2) =>
            Corner3.Chamfer(this, distance1, distance2);

        /// <summary>
        /// Cuts every corner of the chain back, by one distance along the way in and another along the way out,
        /// within a tolerance.
        /// </summary>
        public GeoPolylineArc3 Chamfer(double distance1, double distance2, Tolerance tolerance) =>
            Corner3.Chamfer(this, distance1, distance2, tolerance);

        /// <summary>
        /// Cuts one corner of the chain back; the two ends of a chain are not corners.
        /// </summary>
        public bool TryChamferAt(int index, double distance1, double distance2, out GeoPolylineArc3 result) =>
            Corner3.TryChamferAt(this, index, distance1, distance2, out result);

        /// <summary>
        /// Cuts one corner of the chain back within a tolerance; the two ends of a chain are not corners.
        /// </summary>
        public bool TryChamferAt(
            int index,
            double distance1,
            double distance2,
            out GeoPolylineArc3 result,
            Tolerance tolerance
        ) => Corner3.TryChamferAt(this, index, distance1, distance2, out result, tolerance);

        #region Offsetting

        /// <summary>
        /// Gets the curve parallel to this chain at a distance to its left within its plane.
        /// </summary>
        /// <remarks>
        /// The chain has to lie in one plane, and that plane is taken from its arcs rather than from its
        /// vertices, because any three vertices are flat. An arc comes back as an arc with its radius moved by
        /// the distance, so a bar set out at one cover can be moved to another without being straightened.
        /// </remarks>
        /// <exception cref="InvalidOperationException">Thrown when the chain has a coordinate that is not a finite number.</exception>
        public GeoPolylineArc3[] OffsetInPlane(double distance, GeoVector3 planeNormal) =>
            Offset3.OffsetInPlane(Finite(), distance, planeNormal);

        /// <summary>
        /// Gets the curve parallel to this chain at a distance to its left within its plane, within a tolerance.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the chain has a coordinate that is not a finite number.</exception>
        public GeoPolylineArc3[] OffsetInPlane(double distance, GeoVector3 planeNormal, Tolerance tolerance) =>
            Offset3.OffsetInPlane(Finite(), distance, planeNormal, tolerance);

        /// <summary>
        /// Gets the curve parallel to this chain at a distance to its left within its plane, with the given shape
        /// of corner.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the chain has a coordinate that is not a finite number.</exception>
        public GeoPolylineArc3[] OffsetInPlane(double distance, GeoVector3 planeNormal, OffsetJoin join) =>
            Offset3.OffsetInPlane(Finite(), distance, planeNormal, join);

        /// <summary>
        /// Gets the curve parallel to this chain at a distance to its left within its plane, with the given shape
        /// of corner, within a tolerance.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the chain has a coordinate that is not a finite number.</exception>
        public GeoPolylineArc3[] OffsetInPlane(
            double distance,
            GeoVector3 planeNormal,
            OffsetJoin join,
            Tolerance tolerance
        ) => Offset3.OffsetInPlane(Finite(), distance, planeNormal, join, tolerance);

        /// <summary>
        /// Gets the curve parallel to this chain at a distance to its left within its plane, as the options say.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the chain has a coordinate that is not a finite number.</exception>
        public GeoPolylineArc3[] OffsetInPlane(double distance, GeoVector3 planeNormal, OffsetOptions options) =>
            Offset3.OffsetInPlane(Finite(), distance, planeNormal, options);

        /// <summary>
        /// Gets the curve parallel to this chain at a distance to its left within its plane, as the options say,
        /// within a tolerance. A negative distance goes to the right.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the chain has a coordinate that is not a finite number.</exception>
        public GeoPolylineArc3[] OffsetInPlane(
            double distance,
            GeoVector3 planeNormal,
            OffsetOptions options,
            Tolerance tolerance
        ) => Offset3.OffsetInPlane(Finite(), distance, planeNormal, options, tolerance);

        /// <summary>
        /// This chain, refused where a coordinate of it is not a finite number; its bulges are refused by the
        /// constructor, and a straight edge carries no normal.
        /// </summary>
        private GeoPolylineArc3 Finite()
        {
            Guard.FiniteShape(Guard.AreValid(_vertices));

            return this;
        }

        #endregion


        /// <summary>
        /// Gets the chain walked the other way, drawing the same curve.
        /// </summary>
        public GeoPolylineArc3 Reverse()
        {
            var edges = new List<GeoEdge3>();

            for (int i = EdgeCount - 1; i >= 0; i--)
            {
                edges.Add(GetEdgeAt(i).Reverse());
            }

            return new GeoPolylineArc3(edges);
        }

        /// <summary>
        /// Creates a copy of this chain.
        /// </summary>
        /// <remarks>
        /// The copy holds every edge of the chain, however small, as <see cref="Translate(GeoVector3)"/> keeps it.
        /// </remarks>
        public GeoPolylineArc3 Clone() =>
            new GeoPolylineArc3(_vertices, _bulges, _normals ?? NormalsMade(), GeoPolygonArc3.EdgeForEdge);

        /// <summary>
        /// Moves the chain by a vector.
        /// </summary>
        /// <remarks>
        /// The chain is moved edge for edge, every arc and leg however small: at a millionth, the chain (0, 0, 0),
        /// (10, 0, 0), (10, 0, 10) filleted at 0.0005 moves with its arc 0.0007 across, where it was put back together
        /// within the global tolerance of a thousandth and came back turning at a corner.
        /// </remarks>
        /// <exception cref="ArgumentException">
        /// Thrown when the vector is not finite: the ends of the arcs would not be finite, which their edges refuse.
        /// </exception>
        public GeoPolylineArc3 Translate(GeoVector3 vector)
        {
            Guard.Argument(vector.IsValid, nameof(vector), Guard.NotFiniteVector);

            var moved = new GeoPoint3[_vertices.Length];

            for (int i = 0; i < _vertices.Length; i++)
            {
                moved[i] = _vertices[i].Add(vector);
            }

            return new GeoPolylineArc3(moved, _bulges, _normals ?? NormalsMade(), GeoPolygonArc3.EdgeForEdge);
        }

        /// <summary>
        /// Applies a transformation to the chain.
        /// </summary>
        /// <param name="transform">The transformation.</param>
        /// <exception cref="ArgumentNullException">Thrown when the transformation is null.</exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the transformation would skew or stretch an arc into part of an ellipse it would land visibly off, as
        /// <see cref="GeoEdge3.TransformBy(GeoTransform3)"/> refuses it.
        /// </exception>
        /// <exception cref="ArgumentException">Thrown when the transformation has an entry that is not a finite number.</exception>
        /// <remarks>
        /// Every edge is carried across on its own, so a transformation that mirrors turns each arc over
        /// with the rest of the chain rather than leaving it bulging the wrong way.
        /// </remarks>
        public GeoPolylineArc3 TransformBy(GeoTransform3 transform)
        {
            if (transform == null)
            {
                throw new ArgumentNullException(nameof(transform));
            }

            Guard.Argument(transform.IsFinite, nameof(transform), Guard.NotFiniteTransform);

            var edges = new List<GeoEdge3>();

            for (int i = 0; i < EdgeCount; i++)
            {
                edges.Add(GetEdgeAt(i).TransformBy(transform));
            }

            return new GeoPolylineArc3(edges);
        }

        /// <summary>
        /// Determines whether this chain draws the same curve as another.
        /// </summary>
        public bool IsEqualTo(GeoPolylineArc3 other) => IsEqualTo(other, Tolerance.Global);

        /// <summary>
        /// Determines whether this chain draws the same curve as another, within a tolerance.
        /// </summary>
        public bool IsEqualTo(GeoPolylineArc3 other, Tolerance tolerance)
        {
            if (other == null || other.EdgeCount != EdgeCount)
            {
                return false;
            }

            for (int i = 0; i < EdgeCount; i++)
            {
                if (!GetEdgeAt(i).IsEqualTo(other.GetEdgeAt(i), tolerance))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Indicates whether the current chain holds the same vertices, bulges and planes as another.
        /// </summary>
        public bool Equals(GeoPolylineArc3 other)
        {
            if (other == null || other.VertexCount != VertexCount)
            {
                return false;
            }

            for (int i = 0; i < VertexCount; i++)
            {
                if (
                    !_vertices[i].Equals(other._vertices[i])
                    || !_bulges[i].Equals(other._bulges[i])
                    || !NormalAt(i).Equals(other.NormalAt(i))
                )
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Indicates whether this instance and a specified object are equal.
        /// </summary>
        public override bool Equals(object obj) => obj is GeoPolylineArc3 other && Equals(other);

        /// <summary>
        /// Returns the hash code for this instance.
        /// </summary>
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = 17;

                for (int i = 0; i < VertexCount; i++)
                {
                    hash = (hash * 397) ^ _vertices[i].GetHashCode();
                    hash = (hash * 397) ^ _bulges[i].GetHashCode();
                }

                return hash;
            }
        }

        /// <summary>
        /// Determines whether two chains hold the same vertices, bulges and planes.
        /// </summary>
        public static bool operator ==(GeoPolylineArc3 left, GeoPolylineArc3 right) =>
            left is null ? right is null : left.Equals(right);

        /// <summary>
        /// Determines whether two chains differ.
        /// </summary>
        public static bool operator !=(GeoPolylineArc3 left, GeoPolylineArc3 right) => !(left == right);

        /// <summary>
        /// Returns a string describing the chain.
        /// </summary>
        public override string ToString()
        {
            int arcs = 0;

            for (int i = 0; i < EdgeCount; i++)
            {
                if (_bulges[i] != 0.0 && GetEdgeAt(i).IsArc)
                {
                    arcs++;
                }
            }

            return string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "GeoPolylineArc3[{0} vertices, {1} of {2} edges curved, length {3:0.###}]",
                VertexCount,
                arcs,
                EdgeCount,
                Length
            );
        }

        /// <summary>
        /// Guards a chain being widened, so the null check reads before the base call rather than after it.
        /// </summary>
        private static GeoPolyline3 Required(GeoPolyline3 polyline)
        {
            if (polyline == null)
            {
                throw new ArgumentNullException(nameof(polyline));
            }

            return polyline;
        }

        #region Cutting

        /// <summary>
        /// Cuts the chain at a point on it.
        /// </summary>
        /// <param name="point">The point to cut at; it has to be on the chain.</param>
        /// <param name="pieces">The pieces, in order along the chain, when the cut was made.</param>
        /// <returns>true when the chain came apart; otherwise, false, and it is handed back whole.</returns>
        public bool TrySplitBy(GeoPoint3 point, out GeoPolylineArc3[] pieces) =>
            Core.ArcChain3.TrySplitBy(this, point, out pieces);

        /// <summary>
        /// Cuts the chain at a point on it, within a tolerance.
        /// </summary>
        /// <param name="point">The point to cut at; it has to be on the chain.</param>
        /// <param name="pieces">The pieces, in order along the chain, when the cut was made.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true when the chain came apart; otherwise, false, and it is handed back whole.</returns>
        /// <remarks>
        /// The chain is cut where its distance to the point is measured to, so a point near the centre of a bend, which is on
        /// it, cuts the bend where it is nearest the point: at a tolerance of a thousandth, the chain (0.01, 0, 0),
        /// (0.001, 0, 0), (-0.001, 0, 0), (-0.01, 0, 0) with a bulge of 1 on its middle edge about Z comes apart at
        /// (0, 0.001, 0) when cut by (0, 0.0007, 0).
        /// <para>
        /// A point on the chain only beside a straight edge no longer than the tolerance, further than the tolerance from both
        /// its ends, cuts nothing and is refused, the chain handed back whole: at a tolerance of a thousandth, the hairpin built
        /// of the straight edges from (0, 0, 0) to (10, 0, 0), on to (10, 0.0006, 0) and back to (0, 0.0006, 0) holds
        /// (10.00098, 0.0003, 0), 0.00098 from it, and is not cut there.
        /// </para>
        /// </remarks>
        public bool TrySplitBy(GeoPoint3 point, out GeoPolylineArc3[] pieces, Tolerance tolerance) =>
            Core.ArcChain3.TrySplitBy(this, point, out pieces, tolerance);

        /// <summary>
        /// Cuts the chain at a distance measured along it.
        /// </summary>
        /// <param name="distance">How far along to cut, measured along the arcs rather than across the chords.</param>
        /// <param name="pieces">The two pieces when the cut was made.</param>
        /// <returns>true when the chain came apart; otherwise, false.</returns>
        public bool TrySplitAtDistance(double distance, out GeoPolylineArc3[] pieces) =>
            Core.ArcChain3.TrySplitAtDistance(this, distance, out pieces);

        /// <summary>
        /// Cuts the chain at a distance measured along it, within a tolerance.
        /// </summary>
        /// <param name="distance">How far along to cut, measured along the arcs rather than across the chords.</param>
        /// <param name="pieces">The two pieces when the cut was made.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true when the chain came apart; otherwise, false.</returns>
        public bool TrySplitAtDistance(double distance, out GeoPolylineArc3[] pieces, Tolerance tolerance) =>
            Core.ArcChain3.TrySplitAtDistance(this, distance, out pieces, tolerance);

        /// <summary>
        /// Splits the chain at an arc length from its start into the piece before and the piece after, using the
        /// default tolerance.
        /// </summary>
        public bool TrySplitAtDistance(double distance, out GeoPolylineArc3 first, out GeoPolylineArc3 second) =>
            TrySplitAtDistance(distance, out first, out second, Tolerance.Global);

        /// <summary>
        /// Splits the chain at an arc length from its start into the piece before and the piece after, within a
        /// tolerance.
        /// </summary>
        /// <param name="distance">How far along the chain to cut.</param>
        /// <param name="first">The piece holding the start; null when the method returns false.</param>
        /// <param name="second">The piece holding the end; null when the method returns false.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true when the chain was cut in two; false when the distance falls at or beyond an end.</returns>
        public bool TrySplitAtDistance(
            double distance,
            out GeoPolylineArc3 first,
            out GeoPolylineArc3 second,
            Tolerance tolerance
        )
        {
            first = null;
            second = null;

            if (!TrySplitAtDistance(distance, out GeoPolylineArc3[] pieces, tolerance) || pieces.Length != 2)
            {
                return false;
            }

            first = pieces[0];
            second = pieces[1];
            return true;
        }

        /// <summary>
        /// Cuts the chain wherever it crosses a plane.
        /// </summary>
        /// <param name="cutter">The plane to cut at.</param>
        /// <param name="pieces">The pieces, in order along the chain, when any cut was made.</param>
        /// <returns>true when the chain came apart; otherwise, false.</returns>
        public bool TrySplitBy(GeoPlane3 cutter, out GeoPolylineArc3[] pieces) =>
            Core.ArcChain3.TrySplitBy(this, cutter, out pieces);

        /// <summary>
        /// Cuts the chain wherever it crosses a plane, within a tolerance.
        /// </summary>
        /// <param name="cutter">The plane to cut at.</param>
        /// <param name="pieces">The pieces, in order along the chain, when any cut was made.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true when the chain came apart; otherwise, false.</returns>
        /// <remarks>
        /// This is the pour break. The pieces keep their bends, so each one's length is still a length a bar
        /// schedule can use.
        /// </remarks>
        public bool TrySplitBy(GeoPlane3 cutter, out GeoPolylineArc3[] pieces, Tolerance tolerance) =>
            Core.ArcChain3.TrySplitBy(this, cutter, out pieces, tolerance);

        /// <summary>
        /// Cuts the chain wherever it crosses a face.
        /// </summary>
        /// <param name="cutter">The face to cut at; only its material cuts, so a hole lets the chain through.</param>
        /// <param name="pieces">The pieces, in order along the chain, when any cut was made.</param>
        /// <returns>true when the chain came apart; otherwise, false.</returns>
        public bool TrySplitBy(GeoFace3 cutter, out GeoPolylineArc3[] pieces) =>
            Core.ArcChain3.TrySplitBy(this, cutter, out pieces);

        /// <summary>
        /// Cuts the chain wherever it crosses a face, within a tolerance.
        /// </summary>
        /// <param name="cutter">The face to cut at; only its material cuts, so a hole lets the chain through.</param>
        /// <param name="pieces">The pieces, in order along the chain, when any cut was made.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true when the chain came apart; otherwise, false.</returns>
        public bool TrySplitBy(GeoFace3 cutter, out GeoPolylineArc3[] pieces, Tolerance tolerance) =>
            Core.ArcChain3.TrySplitBy(this, cutter, out pieces, tolerance);

        /// <summary>
        /// Cuts the chain where it crosses the surface of a solid, telling what is in from what is out.
        /// </summary>
        /// <param name="cutter">The body to cut against.</param>
        /// <param name="inside">The pieces within the material, in order along the chain.</param>
        /// <param name="outside">The pieces outside it, in order along the chain.</param>
        /// <returns>true when the chain came apart; otherwise, false.</returns>
        public bool TrySplitBy(GeoSolid3 cutter, out GeoPolylineArc3[] inside, out GeoPolylineArc3[] outside) =>
            Core.ArcChain3.TrySplitBy(this, cutter, out inside, out outside);

        /// <summary>
        /// Cuts the chain where it crosses the surface of a solid, telling what is in from what is out, within
        /// a tolerance.
        /// </summary>
        /// <param name="cutter">The body to cut against.</param>
        /// <param name="inside">The pieces within the material, in order along the chain.</param>
        /// <param name="outside">The pieces outside it, in order along the chain.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>true when the chain came apart; otherwise, false.</returns>
        /// <remarks>
        /// This is a bar trimmed to a member: what is in the concrete and what is sticking out of it.
        /// </remarks>
        public bool TrySplitBy(
            GeoSolid3 cutter,
            out GeoPolylineArc3[] inside,
            out GeoPolylineArc3[] outside,
            Tolerance tolerance
        ) => Core.ArcChain3.TrySplitBy(this, cutter, out inside, out outside, tolerance);

        /// <summary>
        /// Cuts the chain where it crosses a box, telling what is in from what is out.
        /// </summary>
        /// <remarks>
        /// Which side a piece is on is settled at its middle and never at an end, because every end is on a
        /// surface by construction and a surface belongs to neither side. A box is asked as itself rather than as the body it bounds: the same answer by a shorter road.
        /// </remarks>
        public bool TrySplitBy(GeoObb3 cutter, out GeoPolylineArc3[] inside, out GeoPolylineArc3[] outside) =>
            Core.ArcChain3.TrySplitBy(this, cutter, out inside, out outside);

        /// <summary>
        /// Cuts the chain where it crosses a box, telling what is in from what is out, within a tolerance.
        /// </summary>
        public bool TrySplitBy(
            GeoObb3 cutter,
            out GeoPolylineArc3[] inside,
            out GeoPolylineArc3[] outside,
            Tolerance tolerance
        ) => Core.ArcChain3.TrySplitBy(this, cutter, out inside, out outside, tolerance);

        /// <summary>
        /// Cuts the chain where it crosses a square box, telling what is in from what is out.
        /// </summary>
        /// <remarks>
        /// Which side a piece is on is settled at its middle and never at an end, because every end is on a
        /// surface by construction and a surface belongs to neither side. A box is asked as itself rather than as the body it bounds: the same answer by a shorter road.
        /// </remarks>
        public bool TrySplitBy(GeoAabb3 cutter, out GeoPolylineArc3[] inside, out GeoPolylineArc3[] outside) =>
            Core.ArcChain3.TrySplitBy(this, cutter, out inside, out outside);

        /// <summary>
        /// Cuts the chain where it crosses a square box, telling what is in from what is out, within a tolerance.
        /// </summary>
        public bool TrySplitBy(
            GeoAabb3 cutter,
            out GeoPolylineArc3[] inside,
            out GeoPolylineArc3[] outside,
            Tolerance tolerance
        ) => Core.ArcChain3.TrySplitBy(this, cutter, out inside, out outside, tolerance);

        /// <summary>
        /// Cuts the chain where it crosses several bodies, telling what is in from what is out.
        /// </summary>
        /// <remarks>
        /// Which side a piece is on is settled at its middle and never at an end, because every end is on a
        /// surface by construction and a surface belongs to neither side. A piece is inside when it is inside any one of them, so overlapping cutters behave as the one region they cover, and a gap in the array is passed over.
        /// </remarks>
        public bool TrySplitBy(GeoSolid3[] cutters, out GeoPolylineArc3[] inside, out GeoPolylineArc3[] outside) =>
            Core.ArcChain3.TrySplitBy(this, cutters, out inside, out outside);

        /// <summary>
        /// Cuts the chain where it crosses several bodies, telling what is in from what is out, within a tolerance.
        /// </summary>
        public bool TrySplitBy(
            GeoSolid3[] cutters,
            out GeoPolylineArc3[] inside,
            out GeoPolylineArc3[] outside,
            Tolerance tolerance
        ) => Core.ArcChain3.TrySplitBy(this, cutters, out inside, out outside, tolerance);

        /// <summary>
        /// Cuts the chain where it crosses several boxes, telling what is in from what is out.
        /// </summary>
        /// <remarks>
        /// Which side a piece is on is settled at its middle and never at an end, because every end is on a
        /// surface by construction and a surface belongs to neither side. A piece is inside when it is inside any one of them, so overlapping cutters behave as the one region they cover, and a gap in the array is passed over.
        /// </remarks>
        public bool TrySplitBy(GeoObb3[] cutters, out GeoPolylineArc3[] inside, out GeoPolylineArc3[] outside) =>
            Core.ArcChain3.TrySplitBy(this, cutters, out inside, out outside);

        /// <summary>
        /// Cuts the chain where it crosses several boxes, telling what is in from what is out, within a tolerance.
        /// </summary>
        public bool TrySplitBy(
            GeoObb3[] cutters,
            out GeoPolylineArc3[] inside,
            out GeoPolylineArc3[] outside,
            Tolerance tolerance
        ) => Core.ArcChain3.TrySplitBy(this, cutters, out inside, out outside, tolerance);

        /// <summary>
        /// Cuts the chain where it crosses several square boxes, telling what is in from what is out.
        /// </summary>
        /// <remarks>
        /// Which side a piece is on is settled at its middle and never at an end, because every end is on a
        /// surface by construction and a surface belongs to neither side. A piece is inside when it is inside any one of them, so overlapping cutters behave as the one region they cover, and a gap in the array is passed over.
        /// </remarks>
        public bool TrySplitBy(GeoAabb3[] cutters, out GeoPolylineArc3[] inside, out GeoPolylineArc3[] outside) =>
            Core.ArcChain3.TrySplitBy(this, cutters, out inside, out outside);

        /// <summary>
        /// Cuts the chain where it crosses several square boxes, telling what is in from what is out, within a tolerance.
        /// </summary>
        public bool TrySplitBy(
            GeoAabb3[] cutters,
            out GeoPolylineArc3[] inside,
            out GeoPolylineArc3[] outside,
            Tolerance tolerance
        ) => Core.ArcChain3.TrySplitBy(this, cutters, out inside, out outside, tolerance);

        /// <summary>
        /// Cuts the chain at a set of distances measured along it.
        /// </summary>
        /// <remarks>
        /// Cutting a bar into a schedule of lengths is the usual way round, and one cut at a time was all there
        /// was here while a loop could already be cut at several.
        /// </remarks>
        public bool SplitAtDistances(
            System.Collections.Generic.IEnumerable<double> distances,
            out GeoPolylineArc3[] pieces
        ) => Core.ArcChain3.SplitAtDistances(this, distances, out pieces);

        /// <summary>
        /// Cuts the chain at a set of distances measured along it, within a tolerance.
        /// </summary>
        public bool SplitAtDistances(
            System.Collections.Generic.IEnumerable<double> distances,
            out GeoPolylineArc3[] pieces,
            Tolerance tolerance
        ) => Core.ArcChain3.SplitAtDistances(this, distances, out pieces, tolerance);

        /// <summary>
        /// Cuts the chain at a set of distances measured along it, the pieces handed back as the other chains
        /// hand theirs, using the default tolerance.
        /// </summary>
        public GeoPolylineArc3[] SplitAtDistances(System.Collections.Generic.IEnumerable<double> distances) =>
            SplitAtDistances(distances, Tolerance.Global);

        /// <summary>
        /// Cuts the chain at a set of distances measured along it, the pieces handed back as the other chains
        /// hand theirs, within a tolerance.
        /// </summary>
        /// <param name="distances">How far along to cut; anything off the chain is passed over.</param>
        /// <param name="tolerance">The tolerance.</param>
        /// <returns>The pieces in order along the chain; the chain whole when nothing was cut.</returns>
        public GeoPolylineArc3[] SplitAtDistances(
            System.Collections.Generic.IEnumerable<double> distances,
            Tolerance tolerance
        )
        {
            Core.ArcChain3.SplitAtDistances(this, distances, out GeoPolylineArc3[] pieces, tolerance);
            return pieces;
        }

        #endregion

        #region Extending and trimming

        /// <summary>
        /// Lengthens the chain along its end leg, round if that leg curves, keeping its radius.
        /// </summary>
        /// <remarks>
        /// Every other leg is untouched, so the bends and their radii survive. A chain is carried outwards only;
        /// the splitting family shortens one, and <c>TryTrimTo</c> below is that cut with the end named rather
        /// than the piece.
        /// </remarks>
        public GeoPolylineArc3 Extend(double distance, LineEnd end) => Lengthen3.Extend(this, distance, end);

        /// <summary>
        /// Lengthens the chain along its end leg, within a tolerance.
        /// </summary>
        public GeoPolylineArc3 Extend(double distance, LineEnd end, Tolerance tolerance) =>
            Lengthen3.Extend(this, distance, end, tolerance);

        /// <summary>
        /// Lengthens the chain along its end leg until the whole chain is a given length.
        /// </summary>
        public GeoPolylineArc3 ExtendToLength(double length, LineEnd end) =>
            Lengthen3.ExtendToLength(this, length, end);

        /// <summary>
        /// Lengthens the chain along its end leg until the whole chain is a given length, within a tolerance.
        /// </summary>
        public GeoPolylineArc3 ExtendToLength(double length, LineEnd end, Tolerance tolerance) =>
            Lengthen3.ExtendToLength(this, length, end, tolerance);

        /// <summary>
        /// Shortens the chain at one end back to a point on it.
        /// </summary>
        public bool TryTrimTo(GeoPoint3 point, LineEnd end, out GeoPolylineArc3 result) =>
            Lengthen3.TryTrimTo(this, point, end, out result);

        /// <summary>
        /// Shortens the chain at one end back to a point on it, within a tolerance.
        /// </summary>
        /// <remarks>
        /// The chain is cut where <see cref="TrySplitBy(GeoPoint3, out GeoPolylineArc3[], Tolerance)"/> cuts it, so a point
        /// near the centre of a bend trims it to where the bend is nearest the point.
        /// </remarks>
        public bool TryTrimTo(GeoPoint3 point, LineEnd end, out GeoPolylineArc3 result, Tolerance tolerance) =>
            Lengthen3.TryTrimTo(this, point, end, out result, tolerance);

        #endregion
    }
}
