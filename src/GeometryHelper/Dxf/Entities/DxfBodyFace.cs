using System.Collections.Generic;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>The kind of surface a face of a body lies on.</summary>
    public enum DxfSurfaceKind
    {
        /// <summary>A plane.</summary>
        Plane,

        /// <summary>A cylinder of a circle or an ellipse.</summary>
        Cylinder,

        /// <summary>A cone of a circle or an ellipse.</summary>
        Cone,

        /// <summary>A sphere.</summary>
        Sphere,

        /// <summary>A torus, its apple and lemon forms among them.</summary>
        Torus,

        /// <summary>A B-spline surface, of the data itself or the approximation of the shape it was made by.</summary>
        Spline,
    }

    /// <summary>
    /// A B-spline surface, rational where it has weights: its control points, <see cref="CountU"/> along u times
    /// <see cref="CountV"/> along v, u running fastest, and its knots each way.
    /// </summary>
    public sealed class DxfNurbsSurface
    {
        internal DxfNurbsSurface(
            int degreeU,
            int degreeV,
            IReadOnlyList<double> knotsU,
            IReadOnlyList<double> knotsV,
            int countU,
            IReadOnlyList<GeoPoint3> controlPoints,
            IReadOnlyList<double> weights
        )
        {
            DegreeU = degreeU;
            DegreeV = degreeV;
            KnotsU = knotsU;
            KnotsV = knotsV;
            CountU = countU;
            ControlPoints = controlPoints;
            Weights = weights;
        }

        /// <summary>Gets the degree along u.</summary>
        public int DegreeU { get; }

        /// <summary>Gets the degree along v.</summary>
        public int DegreeV { get; }

        /// <summary>Gets the knots along u, every repeat written out.</summary>
        public IReadOnlyList<double> KnotsU { get; }

        /// <summary>Gets the knots along v, every repeat written out.</summary>
        public IReadOnlyList<double> KnotsV { get; }

        /// <summary>Gets how many control points run along u.</summary>
        public int CountU { get; }

        /// <summary>Gets how many control points run along v.</summary>
        public int CountV => ControlPoints.Count / CountU;

        /// <summary>Gets the control points, those of the first row along u first.</summary>
        public IReadOnlyList<GeoPoint3> ControlPoints { get; }

        /// <summary>Gets the weight of each control point; null where the surface is not rational.</summary>
        public IReadOnlyList<double> Weights { get; }
    }

    /// <summary>
    /// A face of a 3DSOLID, a BODY, a REGION or a surface: the surface it lies on, which way it faces and the loops of edges
    /// that bound it, in the coordinates of the entity's owner.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="Origin"/>, <see cref="Axis"/> and <see cref="MajorAxis"/> place the surface: on a plane a point of it, its
    /// normal and a unit direction in it; on a cylinder and a cone the centre of a cross section, which need not be an end of
    /// the face, the axis and the half-axis of the section where the angle is nought, the radius growing by <c>tan(HalfAngle)</c> for each unit along the axis; on a sphere the
    /// centre, the pole and the direction of the zero meridian, its length the radius; on a torus the centre, the axis and the
    /// direction to the tube's circle where the angle is nought, its length the radius of that circle, the tube's radius
    /// <see cref="MinorRadius"/>. A box 10 by 20 by 30 gives six planes; a cylinder of radius 5 and height 30 a cylinder of
    /// area 942.48 and two planes of 78.54.
    /// </para>
    /// <para>
    /// The natural normal of a surface points along <see cref="Axis"/> on a plane, away from the axis on a cylinder and a
    /// cone, away from the centre on a sphere, away from the tube's circle on a torus, and along the derivative by u crossed
    /// with that by v on a spline. The face faces out along it, or against it where <see cref="IsReversed"/> is true, as
    /// the wall of a hole does.
    /// </para>
    /// </remarks>
    public sealed class DxfBodyFace
    {
        internal DxfBodyFace(
            DxfSurfaceKind kind,
            GeoPoint3 origin,
            GeoVector3 axis,
            GeoVector3 majorAxis,
            double radius,
            double minorRadius,
            double halfAngle,
            DxfNurbsSurface spline,
            bool isReversed,
            IReadOnlyList<IReadOnlyList<DxfCurve>> loops
        )
        {
            Kind = kind;
            Origin = origin;
            Axis = axis;
            MajorAxis = majorAxis;
            Radius = radius;
            MinorRadius = minorRadius;
            HalfAngle = halfAngle;
            Spline = spline;
            IsReversed = isReversed;
            Loops = loops;
        }

        /// <summary>Gets the kind of the surface.</summary>
        public DxfSurfaceKind Kind { get; }

        /// <summary>Gets the point the surface is placed by; the origin of the coordinates for a spline.</summary>
        public GeoPoint3 Origin { get; }

        /// <summary>Gets the unit normal of a plane or the unit axis of a cylinder, cone, sphere or torus; zero for a spline.</summary>
        public GeoVector3 Axis { get; }

        /// <summary>Gets the direction the angle of the surface is nought along, its length <see cref="Radius"/>; on a plane a unit direction in it; zero for a spline.</summary>
        public GeoVector3 MajorAxis { get; }

        /// <summary>Gets the radius: of the section through <see cref="Origin"/> along <see cref="MajorAxis"/> on a cylinder or a cone, of a sphere, of the tube's circle on a torus (negative on a lemon); zero otherwise.</summary>
        public double Radius { get; }

        /// <summary>Gets the other half-axis of that section of a cylinder or a cone (its <see cref="Radius"/> where round), or the radius of the tube of a torus; zero otherwise.</summary>
        public double MinorRadius { get; }

        /// <summary>Gets the angle in radians the radius of a cone grows by along <see cref="Axis"/>, negative where it narrows; zero for any other surface.</summary>
        public double HalfAngle { get; }

        /// <summary>Gets the B-spline surface of a face of <see cref="DxfSurfaceKind.Spline"/>; null otherwise.</summary>
        public DxfNurbsSurface Spline { get; }

        /// <summary>Gets whether the face faces against the natural normal of its surface.</summary>
        public bool IsReversed { get; }

        /// <summary>
        /// Gets the loops that bound the face, each its edges in the order it runs, the face on its left seen from the side it
        /// faces: a <see cref="DxfLine"/>, a <see cref="DxfArc"/>, a <see cref="DxfCircle"/>, a <see cref="DxfEllipse"/> or a
        /// <see cref="DxfSpline"/> each, in no drawing and with the entity's look. A whole sphere or torus has none, and an edge
        /// of no curve (the point of a cone) is not among them.
        /// </summary>
        public IReadOnlyList<IReadOnlyList<DxfCurve>> Loops { get; }
    }

    /// <summary>The faces of an entity of ACIS data, as <see cref="DxfUnknownEntity.GetBodyFaces"/> reads them.</summary>
    public sealed class DxfBodyFaces
    {
        internal DxfBodyFaces(IReadOnlyList<DxfBodyFace> faces, IReadOnlyList<KeyValuePair<string, int>> skipped)
        {
            Faces = faces;
            Skipped = skipped;
        }

        /// <summary>Gets the faces in the order the data keeps them.</summary>
        public IReadOnlyList<DxfBodyFace> Faces { get; }

        /// <summary>
        /// Gets what of the body was not read, by the name of the record in the ACIS data and how many of it, in order of the
        /// names; <c>ACIS data</c> where none of the data was read. A face whose surface is not read is left out of
        /// <see cref="Faces"/>, and an edge not read out of its loop. Empty where nothing is missing.
        /// </summary>
        public IReadOnlyList<KeyValuePair<string, int>> Skipped { get; }
    }
}
