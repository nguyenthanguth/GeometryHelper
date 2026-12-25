using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>The object snap a point of an associative dimension was taken by (group 72 of its point reference), as AutoCAD numbers them.</summary>
    public enum DxfOsnapType
    {
        /// <summary>No snap.</summary>
        None = 0,

        /// <summary>The end of a curve (ENDpoint), the far end: a line's end point, an arc's end.</summary>
        Endpoint = 1,

        /// <summary>The middle of a curve (MIDpoint).</summary>
        Midpoint = 2,

        /// <summary>The center of an arc or a circle (CENter).</summary>
        Center = 3,

        /// <summary>A POINT object (NODe).</summary>
        Node = 4,

        /// <summary>A quadrant of an arc or a circle (QUAdrant), its angle the reference's parameter.</summary>
        Quadrant = 5,

        /// <summary>Where two objects cross (INTersection).</summary>
        Intersection = 6,

        /// <summary>The insertion point of a block or a text (INSertion).</summary>
        Insertion = 7,

        /// <summary>The foot of a perpendicular (PERpendicular).</summary>
        Perpendicular = 8,

        /// <summary>A point of tangency (TANgent).</summary>
        Tangent = 9,

        /// <summary>A point on a curve (NEArest), at the reference's parameter.</summary>
        Nearest = 10,

        /// <summary>Where two objects would cross if both ran on (APParent intersection).</summary>
        ApparentIntersection = 11,

        /// <summary>A point on a line parallel to another (PARallel).</summary>
        Parallel = 12,

        /// <summary>The start of a curve: what AutoCAD 2021 writes for an ENDpoint snap at a line's start point or an arc's start.</summary>
        StartPoint = 13,
    }

    /// <summary>
    /// One point of an associative dimension tied to an object (AutoCAD's <c>AcDbOsnapPointRef</c>): which point of the
    /// dimension it is, the object snap it was taken by, the object, the parameter of the point on it and the point itself.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Which point of the dimension (<see cref="PointIndex"/>, the bit <c>1 &lt;&lt; PointIndex</c> of the DIMASSOC's group 90)
    /// is that of AutoCAD's <c>AcDbDimAssoc</c>: for a linear or an aligned dimension 0 is the first extension line's origin
    /// and 1 the second's; for a radius or a diameter 1 is the center of the arc or the circle; for an angle of three points 0
    /// and 1 are the ends of the two rays and 2 their vertex.
    /// </para>
    /// <para>
    /// AutoCAD 2021 writes a DIMLINEAR snapped to both ends of a line from (0, 0) to (100, 0) as two references to the line:
    /// <see cref="DxfOsnapType.StartPoint"/> of parameter 0 at point 0 and <see cref="DxfOsnapType.Endpoint"/> of parameter 1
    /// at point 1; the parameter of a line runs from 0 at its start to 1 at its end, that of an arc and a circle is the angle
    /// in radians.
    /// </para>
    /// </remarks>
    public sealed class DxfOsnapPointRef
    {
        /// <summary>Makes a point reference to an entity.</summary>
        /// <param name="pointIndex">Which point of the dimension it is, 0 to 3 (see the remarks).</param>
        /// <param name="osnapType">The object snap it was taken by.</param>
        /// <param name="objectHandle">The handle of the entity snapped to.</param>
        /// <param name="gsMarker">The segment of a polyline snapped to, 1 for its first; 0 for a line, an arc or a circle.</param>
        /// <param name="nearParameter">The parameter of the point on the entity: 0 to 1 along a line or a segment of a polyline,
        /// the angle on an arc or a circle.</param>
        /// <param name="point">The point snapped, in world coordinates.</param>
        /// <param name="intersectionObjectHandle">The handle of the second entity of an intersection; null for any other snap.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the index is not 0 to 3.</exception>
        /// <exception cref="ArgumentNullException">Thrown when the handle is null.</exception>
        /// <exception cref="ArgumentException">Thrown when a handle holds a carriage return or a line feed, or the parameter or a point coordinate is not finite.</exception>
        public DxfOsnapPointRef(
            int pointIndex,
            DxfOsnapType osnapType,
            string objectHandle,
            int gsMarker,
            double nearParameter,
            GeoPoint3 point,
            string intersectionObjectHandle
        )
            : this(
                pointIndex,
                osnapType,
                objectHandle ?? throw new ArgumentNullException(nameof(objectHandle)),
                2,
                gsMarker,
                nearParameter,
                point,
                intersectionObjectHandle,
                2,
                0,
                null,
                null
            )
        {
            DxfTypedValue.CheckSingleLine(objectHandle, nameof(objectHandle));

            if (intersectionObjectHandle != null)
            {
                DxfTypedValue.CheckSingleLine(intersectionObjectHandle, nameof(intersectionObjectHandle));
            }

            Guard.Finite(nearParameter, nameof(nearParameter), "A snap parameter has to be a finite number.");
            Guard.Argument(point.IsValid, nameof(point), Guard.NotFinitePoint);
        }

        internal DxfOsnapPointRef(
            int pointIndex,
            DxfOsnapType osnapType,
            string objectHandle,
            int subentType,
            int gsMarker,
            double nearParameter,
            GeoPoint3 point,
            string intersectionObjectHandle,
            int intersectionSubentType,
            int intersectionGsMarker,
            DxfOsnapPointRef lastPointReference,
            string viewportHandle,
            IReadOnlyList<string> xrefHandles = null,
            IReadOnlyList<string> intersectionXrefHandles = null,
            IReadOnlyList<string> pathHandles = null,
            IReadOnlyList<string> intersectionPathHandles = null
        )
        {
            if (pointIndex < 0 || pointIndex > 3)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(pointIndex),
                    pointIndex,
                    "A dimension has four points to tie, 0 to 3."
                );
            }

            PointIndex = pointIndex;
            OsnapType = osnapType;
            ObjectHandle = objectHandle;
            SubentType = subentType;
            GsMarker = gsMarker;
            NearParameter = nearParameter;
            Point = point;
            IntersectionObjectHandle = intersectionObjectHandle;
            IntersectionSubentType = intersectionSubentType;
            IntersectionGsMarker = intersectionGsMarker;
            LastPointReference = lastPointReference;
            ViewportHandle = viewportHandle;
            XrefHandles = xrefHandles ?? Array.Empty<string>();
            IntersectionXrefHandles = intersectionXrefHandles ?? Array.Empty<string>();
            PathHandles = pathHandles ?? Array.Empty<string>();
            IntersectionPathHandles = intersectionPathHandles ?? Array.Empty<string>();
        }

        /// <summary>Gets which point of the dimension the reference ties, 0 to 3.</summary>
        public int PointIndex { get; }

        /// <summary>Gets the object snap the point was taken by (group 72).</summary>
        public DxfOsnapType OsnapType { get; }

        /// <summary>
        /// Gets the handle of the entity snapped to (group 331); null for a <see cref="LastPointReference"/> of a point tied to
        /// nothing, which AutoCAD writes with no 331.
        /// </summary>
        public string ObjectHandle { get; }

        /// <summary>Gets the kind of the part of the entity snapped to (group 73): 2, an edge, for a line, an arc or a circle.</summary>
        public int SubentType { get; }

        /// <summary>
        /// Gets the marker of the part of the entity snapped to (group 91): 0 for a line, an arc or a circle; the segment of a
        /// polyline, 1 for its first, as AutoCAD 2021 writes the end of the first segment of a rectangle with marker 1 and parameter 1.
        /// </summary>
        public int GsMarker { get; }

        /// <summary>Gets the parameter of the point on the entity (group 40).</summary>
        public double NearParameter { get; }

        /// <summary>Gets the point snapped, in world coordinates (group 10).</summary>
        public GeoPoint3 Point { get; }

        /// <summary>Gets the handle of the second entity of an intersection (group 332); null where there is none.</summary>
        public string IntersectionObjectHandle { get; }

        internal int IntersectionSubentType { get; }

        internal int IntersectionGsMarker { get; }

        internal IReadOnlyList<string> XrefHandles { get; }

        internal IReadOnlyList<string> IntersectionXrefHandles { get; }

        /// <summary>The handles of the objects a snap through nested blocks goes through, each a group 331 before that of <see cref="ObjectHandle"/> (and after the viewport's); empty for an object in the space itself.</summary>
        internal IReadOnlyList<string> PathHandles { get; }

        /// <summary>The handles of the nested blocks the second entity of an intersection is reached through, each a group 332 before that of <see cref="IntersectionObjectHandle"/> (and after the viewport's); empty for an object in the space itself.</summary>
        internal IReadOnlyList<string> IntersectionPathHandles { get; }

        /// <summary>
        /// Gets the handle of the viewport the point was snapped through, for a dimension on a layout tied to objects of model
        /// space as AutoCAD's trans-spatial association ties it (DIMASSOC 70 written 1): AutoCAD writes it as a group 331 before
        /// the object's, and before the second object's 332 of an intersection. Null for a point snapped in the space the
        /// dimension is in.
        /// </summary>
        public string ViewportHandle { get; }

        /// <summary>
        /// Gets the reference of the point a perpendicular or a tangent was drawn from (group 75 written 1, then that reference),
        /// as AutoCAD 2021 writes a DIMALIGNED from the start of a line to the foot of its perpendicular on another: the
        /// start of the first line; its <see cref="ObjectHandle"/> null and its snap <see cref="DxfOsnapType.None"/> where that
        /// point was tied to nothing. Its <see cref="PointIndex"/> is not written. Null for a point of any other snap.
        /// </summary>
        public DxfOsnapPointRef LastPointReference { get; }

        /// <summary>
        /// Gives a copy of the reference that names the reference of the point its perpendicular or tangent was drawn from, as
        /// AutoCAD 2021 writes a PERpendicular or a TANgent snap: the second point of a DIMALIGNED snapped perpendicular to a
        /// line from the start of another is <c>perpendicular.WithLastPoint(start)</c>.
        /// </summary>
        /// <param name="lastPoint">The reference of the point drawn from; its own last point is left out.</param>
        /// <returns>The copy.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the reference is null.</exception>
        public DxfOsnapPointRef WithLastPoint(DxfOsnapPointRef lastPoint)
        {
            if (lastPoint == null)
            {
                throw new ArgumentNullException(nameof(lastPoint));
            }

            var last = new DxfOsnapPointRef(
                lastPoint.PointIndex,
                lastPoint.OsnapType,
                lastPoint.ObjectHandle,
                lastPoint.SubentType,
                lastPoint.GsMarker,
                lastPoint.NearParameter,
                lastPoint.Point,
                lastPoint.IntersectionObjectHandle,
                lastPoint.IntersectionSubentType,
                lastPoint.IntersectionGsMarker,
                null,
                null,
                lastPoint.XrefHandles,
                lastPoint.IntersectionXrefHandles,
                lastPoint.PathHandles,
                lastPoint.IntersectionPathHandles
            );
            return new DxfOsnapPointRef(
                PointIndex,
                OsnapType,
                ObjectHandle,
                SubentType,
                GsMarker,
                NearParameter,
                Point,
                IntersectionObjectHandle,
                IntersectionSubentType,
                IntersectionGsMarker,
                last,
                ViewportHandle,
                XrefHandles,
                IntersectionXrefHandles,
                PathHandles,
                IntersectionPathHandles
            );
        }

        /// <summary>
        /// Gives a copy of the reference whose perpendicular or tangent was drawn from a point tied to nothing, as AutoCAD 2021
        /// writes one: a last point reference of no snap and no object, at the point.
        /// </summary>
        /// <param name="point">The point drawn from, in world coordinates.</param>
        /// <returns>The copy.</returns>
        /// <exception cref="ArgumentException">Thrown when a coordinate of the point is not a finite number.</exception>
        public DxfOsnapPointRef WithLastPoint(GeoPoint3 point)
        {
            Guard.Argument(point.IsValid, nameof(point), Guard.NotFinitePoint);
            return new DxfOsnapPointRef(
                PointIndex,
                OsnapType,
                ObjectHandle,
                SubentType,
                GsMarker,
                NearParameter,
                Point,
                IntersectionObjectHandle,
                IntersectionSubentType,
                IntersectionGsMarker,
                new DxfOsnapPointRef(PointIndex, DxfOsnapType.None, null, 0, 0, 0.0, point, null, 0, 0, null, null),
                ViewportHandle,
                XrefHandles,
                IntersectionXrefHandles,
                PathHandles,
                IntersectionPathHandles
            );
        }

        /// <summary>
        /// Gives a copy of the reference snapped through a viewport, as AutoCAD 2021 ties a dimension on a layout to the model
        /// space objects a viewport shows (trans-spatial association, DIMASSOC 70 written 1): the handle of the viewport goes
        /// before the handle of the object, and of the second object of an intersection, in the DIMASSOC, and the DIMASSOC is
        /// among the reactors of the viewport. The point of the reference is kept as no point there, as AutoCAD keeps none (it
        /// writes 0, 0, 0 and, for an end, 2E50 for its Z): the object and the parameter say where the point is.
        /// </summary>
        /// <param name="viewportHandle">The handle of the viewport; null for a point snapped in the space of the dimension.</param>
        /// <returns>The copy.</returns>
        public DxfOsnapPointRef WithViewport(string viewportHandle) =>
            new DxfOsnapPointRef(
                PointIndex,
                OsnapType,
                ObjectHandle,
                SubentType,
                GsMarker,
                NearParameter,
                Point,
                IntersectionObjectHandle,
                IntersectionSubentType,
                IntersectionGsMarker,
                LastPointReference,
                viewportHandle,
                XrefHandles,
                IntersectionXrefHandles,
                PathHandles,
                IntersectionPathHandles
            );

        /// <summary>
        /// Gives a copy of the reference with its point (and those of its last points) moved by the transformation, as the copy
        /// of a dimension moved after it was made is tied to the places the objects now stand; a point snapped through a
        /// viewport, or the 2E50 AutoCAD writes for a point it keeps none of, is left as it is.
        /// </summary>
        internal DxfOsnapPointRef Transformed(GeoTransform3 transform)
        {
            var chain = new List<DxfOsnapPointRef>();

            for (DxfOsnapPointRef at = this; at != null; at = at.LastPointReference)
            {
                chain.Add(at);
            }

            DxfOsnapPointRef built = null;

            for (int i = chain.Count - 1; i >= 0; i--)
            {
                DxfOsnapPointRef at = chain[i];
                bool kept = at.ViewportHandle != null || Math.Abs(at.Point.Z) > 1E40;
                built = new DxfOsnapPointRef(
                    at.PointIndex,
                    at.OsnapType,
                    at.ObjectHandle,
                    at.SubentType,
                    at.GsMarker,
                    at.NearParameter,
                    kept ? at.Point : transform.Transform(at.Point),
                    at.IntersectionObjectHandle,
                    at.IntersectionSubentType,
                    at.IntersectionGsMarker,
                    built,
                    at.ViewportHandle,
                    at.XrefHandles,
                    at.IntersectionXrefHandles,
                    at.PathHandles,
                    at.IntersectionPathHandles
                );
            }

            return built;
        }

        /// <summary>
        /// Gives a copy of the reference that names what <paramref name="map"/> gives for each handle it names (the object, the
        /// second object of an intersection, the viewport), and the same for the references of its last points; null where the
        /// object it ties, or its second object or viewport, has none. A last point whose object has none is kept as a point of
        /// no object, as <see cref="WithLastPoint(GeoPoint3)"/> makes one.
        /// <para>
        /// A reference into a block or an external reference is kept where the INSERT in the space came along, as AutoCAD 2021
        /// keeps it: that INSERT is what <paramref name="copied"/> gives, null where it was not copied; each step inside the
        /// block and the object there are what <paramref name="inside"/> gives, null where the block was not brought with the
        /// copy. The handles in an external reference's own file stay.
        /// </para>
        /// </summary>
        internal DxfOsnapPointRef Mapped(
            Func<string, string> map,
            Func<string, string> copied,
            Func<string, string> inside
        )
        {
            // The last points are walked in a loop, as they are read and written: a chain of thousands is no recursion.
            var chain = new List<DxfOsnapPointRef>();

            for (DxfOsnapPointRef at = this; at != null; at = at.LastPointReference)
            {
                chain.Add(at);
            }

            DxfOsnapPointRef built = null;

            for (int i = chain.Count - 1; i >= 0; i--)
            {
                DxfOsnapPointRef at = chain[i];
                DxfOsnapPointRef made = at.MappedOne(map, copied, inside, built);

                if (made == null)
                {
                    if (i == 0)
                    {
                        return null;
                    }

                    made = new DxfOsnapPointRef(
                        at.PointIndex,
                        DxfOsnapType.None,
                        null,
                        0,
                        0,
                        0.0,
                        at.Point,
                        null,
                        0,
                        0,
                        null,
                        null
                    );
                }

                built = made;
            }

            return built;
        }

        /// <summary>
        /// Gives the reference with each object it names in an external reference bound since, by the handle of the INSERT and its
        /// own there, named by what <paramref name="copy"/> gives for them, the INSERT the last step of the way to it; the
        /// reference itself where none is.
        /// </summary>
        internal DxfOsnapPointRef Bound(Func<string, string, string> copy)
        {
            // The last points are walked in a loop, as they are read and written: a chain of thousands is no recursion.
            var chain = new List<DxfOsnapPointRef>();

            for (DxfOsnapPointRef at = this; at != null; at = at.LastPointReference)
            {
                chain.Add(at);
            }

            DxfOsnapPointRef built = null;

            for (int i = chain.Count - 1; i >= 0; i--)
            {
                built = chain[i].BoundOne(copy, built);
            }

            return built;
        }

        private DxfOsnapPointRef BoundOne(Func<string, string, string> copy, DxfOsnapPointRef last)
        {
            string[] first = Copies(ObjectHandle, XrefHandles);
            string[] second = Copies(IntersectionObjectHandle, IntersectionXrefHandles);

            if (first == null && second == null && ReferenceEquals(last, LastPointReference))
            {
                return this;
            }

            return new DxfOsnapPointRef(
                PointIndex,
                OsnapType,
                first == null ? ObjectHandle : first[first.Length - 1],
                SubentType,
                GsMarker,
                NearParameter,
                Point,
                second == null ? IntersectionObjectHandle : second[second.Length - 1],
                IntersectionSubentType,
                IntersectionGsMarker,
                last,
                ViewportHandle,
                first == null ? XrefHandles : null,
                second == null ? IntersectionXrefHandles : null,
                first == null ? PathHandles : Way(PathHandles, ObjectHandle, first),
                second == null
                    ? IntersectionPathHandles
                    : Way(IntersectionPathHandles, IntersectionObjectHandle, second)
            );

            // The copies of the nested INSERTs and the object named in a reference seen through an INSERT; null unless all came.
            string[] Copies(string insert, IReadOnlyList<string> xrefs)
            {
                var made = new string[xrefs.Count];

                for (int i = 0; i < made.Length; i++)
                {
                    if ((made[i] = copy(insert, xrefs[i])) == null)
                    {
                        return null;
                    }
                }

                return made.Length == 0 ? null : made;
            }

            // The way to the object in the bound block: the INSERT of the reference, then the nested INSERTs.
            static IReadOnlyList<string> Way(IReadOnlyList<string> steps, string insert, string[] made) =>
                new List<string>(steps) { insert }
                    .Concat(made.Take(made.Length - 1))
                    .ToList()
                    .AsReadOnly();
        }

        private DxfOsnapPointRef MappedOne(
            Func<string, string> map,
            Func<string, string> copied,
            Func<string, string> inside,
            DxfOsnapPointRef last
        )
        {
            if (
                !MappedSide(ObjectHandle, PathHandles, XrefHandles, out string handle, out string[] path)
                || !MappedSide(
                    IntersectionObjectHandle,
                    IntersectionPathHandles,
                    IntersectionXrefHandles,
                    out string other,
                    out string[] otherPath
                )
            )
            {
                return null;
            }

            string viewport = ViewportHandle == null ? null : map(ViewportHandle);

            if (ViewportHandle != null && viewport == null)
            {
                return null;
            }

            return new DxfOsnapPointRef(
                PointIndex,
                OsnapType,
                handle,
                SubentType,
                GsMarker,
                NearParameter,
                Point,
                other,
                IntersectionSubentType,
                IntersectionGsMarker,
                last,
                viewport,
                XrefHandles,
                IntersectionXrefHandles,
                path,
                otherPath
            );

            // One object of the reference with the nested blocks on the way to it; false where what it names has no copy.
            bool MappedSide(
                string named,
                IReadOnlyList<string> steps,
                IReadOnlyList<string> xrefs,
                out string madeNamed,
                out string[] madeSteps
            )
            {
                madeSteps = new string[steps.Count];
                madeNamed = null;

                for (int i = 0; i < steps.Count; i++)
                {
                    madeSteps[i] = (i == 0 ? copied : inside)(steps[i]);

                    if (madeSteps[i] == null)
                    {
                        return false;
                    }
                }

                if (named == null)
                {
                    return true;
                }

                // With no step, the object named is in the space: the INSERT of an external reference where there is one.
                madeNamed =
                    steps.Count > 0 ? inside(named)
                    : xrefs.Count > 0 ? copied(named)
                    : map(named);
                return madeNamed != null;
            }
        }

        /// <inheritdoc/>
        public override string ToString() =>
            PointIndex.ToString(CultureInfo.InvariantCulture) + " " + OsnapType + " " + ObjectHandle;

        /// <summary>Reads the references of a DIMASSOC from its groups after its 71.</summary>
        internal static List<DxfOsnapPointRef> Read(
            IReadOnlyList<DxfTypedValue> groups,
            int from,
            int flags,
            bool transSpace
        )
        {
            var found = new List<DxfOsnapPointRef>();
            int next = 0;

            for (int i = from; i < groups.Count; i++)
            {
                if (groups[i].TypeCode != 1)
                {
                    continue;
                }

                // The references follow the bits of group 90 from the lowest, as AutoCAD writes them.
                while (next < 4 && (flags & (1 << next)) == 0)
                {
                    next++;
                }

                DxfOsnapPointRef reference = ReadOne(groups, ref i, Math.Min(next, 3), transSpace);

                if (next < 4 && reference.ObjectHandle != null)
                {
                    found.Add(reference);
                }

                next++;
            }

            return found;
        }

        /// <summary>
        /// Reads one reference from its group 1 at <paramref name="i"/>, and the reference of its last point after it where its
        /// 75 is 1, as AutoCAD writes a perpendicular or a tangent; <paramref name="i"/> left at the last group read.
        /// </summary>
        private static DxfOsnapPointRef ReadOne(
            IReadOnlyList<DxfTypedValue> groups,
            ref int i,
            int index,
            bool transSpace
        )
        {
            // The references of last points follow one another however many there are: they are read in a loop, each built
            // once the one after it is, so that a file with thousands of them does not run the stack out.
            var builders = new List<Func<DxfOsnapPointRef, DxfOsnapPointRef>>();
            bool more;

            do
            {
                int type = 0;
                var handles = new List<string>();
                var xrefs = new List<string>();
                var others = new List<string>();
                var otherXrefs = new List<string>();
                int subent = 0;
                int marker = 0;
                double parameter = 0.0;
                double x = 0.0;
                double y = 0.0;
                double z = 0.0;
                int otherSubent = 0;
                int otherMarker = 0;
                bool hasLast = false;
                int j = i + 1;

                for (; j < groups.Count && groups[j].TypeCode != 1; j++)
                {
                    string value = (groups[j].Value ?? string.Empty).Trim();

                    switch (groups[j].TypeCode)
                    {
                        case 72:
                            type = Whole(value);
                            break;
                        case 331:
                            handles.Add(value);
                            break;
                        case 73:
                            subent = Whole(value);
                            break;
                        case 91:
                            marker = Whole(value);
                            break;
                        case 301:
                            xrefs.Add(value);
                            break;
                        case 40:
                            parameter = Real(value);
                            break;
                        case 10:
                            x = Real(value);
                            break;
                        case 20:
                            y = Real(value);
                            break;
                        case 30:
                            z = Real(value);
                            break;
                        case 332:
                            others.Add(value);
                            break;
                        case 74:
                            otherSubent = Whole(value);
                            break;
                        case 92:
                            otherMarker = Whole(value);
                            break;
                        case 302:
                            otherXrefs.Add(value);
                            break;
                        case 75:
                            hasLast = Whole(value) == 1;
                            break;
                    }
                }

                i = j - 1;
                more = hasLast && j < groups.Count;

                if (more)
                {
                    i = j;
                }

                // A trans-spatial reference (DIMASSOC 70 = 1) has the viewport's handle before each object's; the handles between
                // it and the object's are those of the nested blocks the snap goes through, and so are those of the 332 of an intersection.
                string handle = handles.Count == 0 ? null : handles[handles.Count - 1];
                string other = others.Count == 0 ? null : others[others.Count - 1];
                int first = transSpace && handles.Count > 1 ? 1 : 0;
                string viewport = first == 1 ? handles[0] : null;
                IReadOnlyList<string> path =
                    handles.Count - 1 > first ? handles.GetRange(first, handles.Count - 1 - first).AsReadOnly() : null;
                int otherFirst = viewport != null && others.Count > 1 ? 1 : 0;
                IReadOnlyList<string> otherPath =
                    others.Count - 1 > otherFirst
                        ? others.GetRange(otherFirst, others.Count - 1 - otherFirst).AsReadOnly()
                        : null;
                IReadOnlyList<string> xrefHandles = xrefs.Count == 0 ? null : xrefs.AsReadOnly();
                IReadOnlyList<string> otherXrefHandles = otherXrefs.Count == 0 ? null : otherXrefs.AsReadOnly();
                builders.Add(last => new DxfOsnapPointRef(
                    index,
                    (DxfOsnapType)type,
                    handle,
                    subent,
                    marker,
                    parameter,
                    new GeoPoint3(x, y, z),
                    other,
                    otherSubent,
                    otherMarker,
                    last,
                    viewport,
                    xrefHandles,
                    otherXrefHandles,
                    path,
                    otherPath
                ));
            } while (more);

            DxfOsnapPointRef built = null;

            for (int k = builders.Count - 1; k >= 0; k--)
            {
                built = builders[k](built);
            }

            return built;
        }

        /// <summary>
        /// Writes the reference as AutoCAD 2021 writes one: 1, 72, 331, 73, 91, 40, 10, the second entity of an intersection,
        /// 75, then its last point's reference where it has one; a last point tied to nothing with no 331, 73 and 91.
        /// </summary>
        internal void Write(List<KeyValuePair<int, string>> groups)
        {
            // The references of last points are written in a loop, as they are read: a chain of thousands is no recursion.
            for (DxfOsnapPointRef at = this; at != null; at = at.LastPointReference)
            {
                at.WriteOne(groups);
            }
        }

        private void WriteOne(List<KeyValuePair<int, string>> groups)
        {
            groups.Add(Pair(1, "AcDbOsnapPointRef"));
            groups.Add(Pair(72, ((int)OsnapType).ToString(CultureInfo.InvariantCulture)));

            if (ObjectHandle != null)
            {
                if (ViewportHandle != null)
                {
                    groups.Add(Pair(331, ViewportHandle));
                }

                foreach (string step in PathHandles)
                {
                    groups.Add(Pair(331, step));
                }

                groups.Add(Pair(331, ObjectHandle));
                groups.Add(Pair(73, SubentType.ToString(CultureInfo.InvariantCulture)));
                groups.Add(Pair(91, GsMarker.ToString(CultureInfo.InvariantCulture)));

                foreach (string xref in XrefHandles)
                {
                    groups.Add(Pair(301, xref));
                }
            }

            groups.Add(Pair(40, Numbers.Exact(NearParameter)));

            // A point snapped through a viewport is kept as no point: 0, 0 and, for an end, the 2E50 AutoCAD writes for Z.
            bool unplaced = ViewportHandle != null;
            bool end = OsnapType == DxfOsnapType.Endpoint || OsnapType == DxfOsnapType.StartPoint;
            groups.Add(Pair(10, Numbers.Exact(unplaced ? 0.0 : Point.X)));
            groups.Add(Pair(20, Numbers.Exact(unplaced ? 0.0 : Point.Y)));
            groups.Add(Pair(30, Numbers.Exact(unplaced ? (end ? 2E50 : 0.0) : Point.Z)));

            if (IntersectionObjectHandle != null)
            {
                if (ViewportHandle != null)
                {
                    groups.Add(Pair(332, ViewportHandle));
                }

                foreach (string step in IntersectionPathHandles)
                {
                    groups.Add(Pair(332, step));
                }

                groups.Add(Pair(332, IntersectionObjectHandle));
                groups.Add(Pair(74, IntersectionSubentType.ToString(CultureInfo.InvariantCulture)));
                groups.Add(Pair(92, IntersectionGsMarker.ToString(CultureInfo.InvariantCulture)));

                foreach (string xref in IntersectionXrefHandles)
                {
                    groups.Add(Pair(302, xref));
                }
            }

            groups.Add(Pair(75, LastPointReference == null ? "0" : "1"));
        }

        private static KeyValuePair<int, string> Pair(int code, string value) =>
            new KeyValuePair<int, string>(code, value);

        private static int Whole(string value) =>
            int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) ? number : 0;

        private static double Real(string value) => Numbers.TryRead(value, out double number) ? number : 0.0;
    }

    /// <summary>
    /// The DIMASSOC of an associative dimension, as AutoCAD's <c>AcDbDimAssoc</c>: kept under ACAD_DIMASSOC in the extension
    /// dictionary of the dimension, it names the dimension (group 330) and ties its points to the objects they were snapped
    /// to (<see cref="PointReferences"/>), each of which lists it among its reactors, so that the dimension follows them.
    /// </summary>
    /// <remarks>
    /// <see cref="DxfDimension.DimAssoc"/> gives the DIMASSOC of a dimension, <see cref="DxfDimension.SetDimAssoc"/> ties a
    /// dimension and <see cref="DxfDimension.ReleaseDimAssoc"/> unties it. The library writes the ties and reads them back; the
    /// dimension's points are moved by whoever moves the objects, as the presenter does after each edit.
    /// </remarks>
    public sealed class DxfDimAssoc : DxfDBObject
    {
        /// <summary>The name of the DIMASSOC in the extension dictionary of its dimension, as AutoCAD names it.</summary>
        internal const string Key = "ACAD_DIMASSOC";

        internal DxfDimAssoc(DxfItem item)
            : base(item) { }

        /// <summary>Gets the handle of the dimension the object ties (the group 330 after its subclass marker).</summary>
        public string DimensionHandle
        {
            get
            {
                IReadOnlyList<DxfTypedValue> groups = Groups(out int at);
                return at >= 0 && at + 1 < groups.Count && groups[at + 1].TypeCode == 330
                    ? (groups[at + 1].Value ?? string.Empty).Trim()
                    : null;
            }
        }

        /// <summary>Gets which points of the dimension are tied (group 90): bit 1 the first, 2 the second, 4 the third, 8 the fourth.</summary>
        public int AssociativityFlags => Whole(90);

        /// <summary>Gets whether the dimension is in paper space and its objects in model space, seen through a viewport (group 70).</summary>
        public bool IsTransSpace => Whole(70) != 0;

        /// <summary>Gets the point references, in the order of their points, each once; a new list on each call.</summary>
        public IReadOnlyList<DxfOsnapPointRef> PointReferences
        {
            get
            {
                IReadOnlyList<DxfTypedValue> groups = Groups(out int at);
                return at < 0
                    ? (IReadOnlyList<DxfOsnapPointRef>)Array.Empty<DxfOsnapPointRef>()
                    : DxfOsnapPointRef.Read(groups, at + 1, AssociativityFlags, IsTransSpace).AsReadOnly();
            }
        }

        /// <inheritdoc/>
        public override string ToString() => "DIMASSOC " + (Handle ?? string.Empty);

        /// <summary>The groups AutoCAD 2021 writes after the subclass marker: the dimension, the flags 90, 70 and 71, then each reference.</summary>
        internal static List<KeyValuePair<int, string>> Body(
            string dimension,
            IReadOnlyList<DxfOsnapPointRef> references
        )
        {
            int flags = 0;
            bool transSpace = false;

            foreach (DxfOsnapPointRef reference in references)
            {
                flags |= 1 << reference.PointIndex;
                transSpace |= reference.ViewportHandle != null;
            }

            var groups = new List<KeyValuePair<int, string>>
            {
                new KeyValuePair<int, string>(100, "AcDbDimAssoc"),
                new KeyValuePair<int, string>(330, dimension),
                new KeyValuePair<int, string>(90, flags.ToString(CultureInfo.InvariantCulture)),
                new KeyValuePair<int, string>(70, transSpace ? "1" : "0"),
                new KeyValuePair<int, string>(71, "0"),
            };

            foreach (DxfOsnapPointRef reference in references)
            {
                reference.Write(groups);
            }

            return groups;
        }

        /// <summary>Writes the groups after the subclass marker anew, the handle, reactors and owner kept.</summary>
        internal void Rewrite(List<KeyValuePair<int, string>> body)
        {
            DxfFile file = InFile("be changed");
            List<DxfTypedValue> tail = file.TailOf(Item, 0);
            int from = tail.FindIndex(g =>
                g.TypeCode == 100
                && string.Equals((g.Value ?? string.Empty).Trim(), "AcDbDimAssoc", StringComparison.Ordinal)
            );
            file.ReplaceTail(Item, from < 0 ? tail.Count : from, body);
        }

        private IReadOnlyList<DxfTypedValue> Groups(out int at)
        {
            at = -1;

            if (Item == null || IsErased)
            {
                return Array.Empty<DxfTypedValue>();
            }

            IReadOnlyList<DxfTypedValue> groups = Item.File.ObjectGroupsOf(Item);

            for (int i = 0; i < groups.Count; i++)
            {
                if (
                    groups[i].TypeCode == 100
                    && string.Equals((groups[i].Value ?? string.Empty).Trim(), "AcDbDimAssoc", StringComparison.Ordinal)
                )
                {
                    at = i;
                    break;
                }
            }

            return groups;
        }

        private int Whole(int code)
        {
            IReadOnlyList<DxfTypedValue> groups = Groups(out int at);

            for (int i = Math.Max(0, at); i < groups.Count && groups[i].TypeCode != 1; i++)
            {
                if (
                    groups[i].TypeCode == code
                    && int.TryParse(
                        (groups[i].Value ?? string.Empty).Trim(),
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out int value
                    )
                )
                {
                    return value;
                }
            }

            return 0;
        }
    }
}
