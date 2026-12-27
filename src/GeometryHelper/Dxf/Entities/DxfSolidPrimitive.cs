using System;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>The kind of a primitive solid, as AutoCAD's <c>SolidType</c> names it.</summary>
    public enum DxfSolidType
    {
        /// <summary>A box.</summary>
        Box,

        /// <summary>A wedge: a box cut across from its top edge at one end of its length to its bottom edge at the other.</summary>
        Wedge,

        /// <summary>A cylinder, round or elliptical.</summary>
        Cylinder,

        /// <summary>A cone, to a point or cut short (a frustum).</summary>
        Cone,

        /// <summary>A sphere.</summary>
        Sphere,

        /// <summary>A torus.</summary>
        Torus,

        /// <summary>A pyramid, to a point or cut short.</summary>
        Pyramid,
    }

    /// <summary>
    /// The primitive a 3DSOLID was made as and is still: its kind, its sizes, where its base stands and whether its history is
    /// recorded and shown, the properties AutoCAD 2021 lists for it. It is read from the solid's history
    /// (<see cref="DxfUnknownEntity.GetSolidPrimitive"/>), changed here, and given back
    /// (<see cref="DxfUnknownEntity.SetSolidPrimitive"/>), which makes the body again with <see cref="SolidPosition"/> kept
    /// where it is. A size the kind has not reads as <see cref="double.NaN"/> and cannot be set.
    /// </summary>
    public sealed class DxfSolidPrimitive
    {
        // The numbers of the history node: a box's and a wedge's length, width, height; a cylinder's and a cone's height, base
        // radius along X and Y, top radius; a sphere's radius; a torus's radius and tube; a pyramid's height and the radii of
        // the circles its corners stand on.
        internal double A;
        internal double B;
        internal double C;
        internal double D;

        // AutoCAD 2021 refuses a size of this or less, and reads two radii this close or closer as one circle (a cylinder
        // copied 1200 along holds radii of 1 and 1.00000000000009).
        private const double Smallest = 1E-6;
        private const double SameRadius = 1E-10;

        private int _sides;

        internal DxfSolidPrimitive(DxfSolidType type) => SolidType = type;

        /// <summary>Gets the kind of the primitive.</summary>
        public DxfSolidType SolidType { get; }

        /// <summary>
        /// Gets or sets the length of a box or a wedge, along its own X axis, above 0.000001. That of a wedge may be below
        /// -0.000001 too: the wedge is mirrored, its full height at the far end, as AutoCAD 2021 takes it.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown for a number AutoCAD refuses.</exception>
        public double Length
        {
            get => IsBox ? A : double.NaN;
            set => A = Side(value, nameof(Length));
        }

        /// <summary>
        /// Gets or sets the width of a box or a wedge, along its own Y axis, above 0.000001; that of a wedge may be below
        /// -0.000001 too.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown for a number AutoCAD refuses.</exception>
        public double Width
        {
            get => IsBox ? B : double.NaN;
            set => B = Side(value, nameof(Width));
        }

        /// <summary>
        /// Gets or sets the height of a box, wedge, cylinder, cone or pyramid. A height below nought turns the solid over, down
        /// from its base, as AutoCAD 2021 does: a box set -10 high is 10 high below the point it stood on.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown for a number within 0.000001 of nought or one not finite.</exception>
        public double Height
        {
            get =>
                IsBox ? (Flip ? -C : C)
                : HasHeight ? (Flip ? -A : A)
                : double.NaN;
            set
            {
                if (!HasHeight)
                {
                    throw Lacks(nameof(Height));
                }

                if (!(Math.Abs(value) > Smallest) || double.IsInfinity(value))
                {
                    throw new ArgumentOutOfRangeException(nameof(value), value, "A height is not nought.");
                }

                Flip = value < 0.0;

                if (IsBox)
                {
                    C = Math.Abs(value);
                }
                else
                {
                    A = Math.Abs(value);
                }
            }
        }

        // Set below nought and not yet given to the solid.
        internal bool Flip;

        /// <summary>
        /// Gets or sets the radius of a cylinder or of a sphere; set on a cone, that of its base, as AutoCAD takes
        /// <c>Radius</c> there. A cone and an elliptical cylinder read <see cref="double.NaN"/>; set on an elliptical one,
        /// the radius is that along its X axis, as AutoCAD sets it.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown for a number of 0.000001 or less.</exception>
        public double Radius
        {
            get =>
                SolidType == DxfSolidType.Sphere ? A
                : SolidType == DxfSolidType.Cylinder && IsRound ? B
                : double.NaN;
            set
            {
                if (SolidType == DxfSolidType.Sphere)
                {
                    A = Positive(value, nameof(Radius));
                    return;
                }

                if (SolidType != DxfSolidType.Cylinder && SolidType != DxfSolidType.Cone)
                {
                    throw Lacks(nameof(Radius));
                }

                Positive(value, nameof(Radius));
                bool round = IsRound;
                B = value;
                C = round ? value : C;

                if (SolidType == DxfSolidType.Cylinder)
                {
                    D = value;
                }
            }
        }

        /// <summary>
        /// Gets or sets the radius of the base of a cone, or of the circle inside the base of a pyramid (that touches the middle
        /// of its sides): a pyramid of 4 sides of base radius 10 is 20 by 20 at its base. An elliptical cone reads
        /// <see cref="double.NaN"/>; set, its base is made a circle and its top keeps its radius along X, as AutoCAD 2021
        /// does.
        /// </summary>
        public double BaseRadius
        {
            get =>
                SolidType == DxfSolidType.Cone ? (IsRound ? B : double.NaN)
                : SolidType == DxfSolidType.Pyramid ? B * Math.Cos(Math.PI / _sides)
                : double.NaN;
            set
            {
                if (SolidType == DxfSolidType.Cone)
                {
                    B = C = Positive(value, nameof(BaseRadius));
                }
                else if (SolidType == DxfSolidType.Pyramid)
                {
                    // The limit is that of the circle the corners stand on, which the history holds.
                    B = Positive(value / Math.Cos(Math.PI / _sides), nameof(BaseRadius));
                }
                else
                {
                    throw Lacks(nameof(BaseRadius));
                }
            }
        }

        /// <summary>
        /// Gets or sets the radius of the top of a cone or a pyramid, nought for a point. A pyramid cut short cannot be made
        /// pointed again, which AutoCAD 2021 refuses too. An elliptical cone reads <see cref="double.NaN"/>; set, the radius
        /// is that along its X axis.
        /// </summary>
        public double TopRadius
        {
            get =>
                SolidType == DxfSolidType.Cone ? (IsRound ? D : double.NaN)
                : SolidType == DxfSolidType.Pyramid ? C * Math.Cos(Math.PI / _sides)
                : double.NaN;
            set
            {
                if (SolidType != DxfSolidType.Cone && SolidType != DxfSolidType.Pyramid)
                {
                    throw Lacks(nameof(TopRadius));
                }

                if (!(value >= 0.0) || double.IsInfinity(value))
                {
                    throw new ArgumentOutOfRangeException(nameof(value), value, "A top radius is nought or more.");
                }

                if (SolidType == DxfSolidType.Cone)
                {
                    D = value;
                }
                else if (value == 0.0 && C != 0.0)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        "A pyramid cut short keeps a top: AutoCAD refuses to make it pointed."
                    );
                }
                else
                {
                    C = value / Math.Cos(Math.PI / _sides);
                }
            }
        }

        /// <summary>
        /// Gets or sets the radius of a torus, from its centre to the middle of its tube. One below nought, by less than the
        /// tube radius, makes a lemon, as AutoCAD 2021 takes it: radius -5 and tube 12 is a spindle 10.9 high each way.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown for a radius within 0.000001 of nought, or not above minus the tube radius.</exception>
        public double TorusRadius
        {
            get => SolidType == DxfSolidType.Torus ? A : double.NaN;
            set
            {
                if (SolidType != DxfSolidType.Torus)
                {
                    throw Lacks(nameof(TorusRadius));
                }

                A =
                    Math.Abs(value) > Smallest && value + B > Smallest && !double.IsInfinity(value)
                        ? value
                        : throw new ArgumentOutOfRangeException(
                            nameof(value),
                            value,
                            "A torus radius is not nought, and above minus the tube radius."
                        );
            }
        }

        /// <summary>Gets or sets the radius of the tube of a torus; one above the torus radius makes a torus that fills its hole.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown for 0.000001 or less, or not above minus a torus radius below nought.</exception>
        public double TubeRadius
        {
            get => SolidType == DxfSolidType.Torus ? B : double.NaN;
            set
            {
                if (SolidType != DxfSolidType.Torus)
                {
                    throw Lacks(nameof(TubeRadius));
                }

                B =
                    A + Positive(value, nameof(TubeRadius)) > Smallest
                        ? value
                        : throw new ArgumentOutOfRangeException(
                            nameof(value),
                            value,
                            "The tube of a torus of a radius below nought is thicker than that radius."
                        );
            }
        }

        /// <summary>
        /// Gets or sets the number of sides of a pyramid, 3 to 64 as AutoCAD 2021 takes them (0 for another kind). The corners stay on the circle
        /// they were on, so that <see cref="BaseRadius"/> changes: 4 sides of base radius 10 set to 6 have 12.247.
        /// </summary>
        public int Sides
        {
            get => _sides;
            set
            {
                if (SolidType != DxfSolidType.Pyramid)
                {
                    throw Lacks(nameof(Sides));
                }

                if (value < 3 || value > 64)
                {
                    throw new ArgumentOutOfRangeException(nameof(value), value, "A pyramid has 3 to 64 sides.");
                }

                _sides = value;
            }
        }

        /// <summary>Gets or sets the centre of the base of the solid, of a sphere or a torus its centre, in world coordinates.</summary>
        public GeoPoint3 SolidPosition { get; set; }

        /// <summary>Gets or sets whether the history of the solid is shown (its primitive drawn with it in AutoCAD).</summary>
        public bool ShowHistory { get; set; }

        /// <summary>Gets or sets whether the history of the solid is recorded.</summary>
        public bool RecordHistory { get; set; }

        // Whether the sizes make a body: all above nought, but a top that may be a point, the length and width of a wedge and
        // the radius of a torus that may be below nought.
        internal bool IsSound =>
            SolidType == DxfSolidType.Sphere ? A > 0.0
            : SolidType == DxfSolidType.Torus ? A != 0.0 && B > 0.0 && A + B > 0.0
            : SolidType == DxfSolidType.Wedge ? A != 0.0 && B != 0.0 && C > 0.0
            : A > 0.0 && B > 0.0 && (SolidType == DxfSolidType.Pyramid || C > 0.0) && C >= 0.0 && D >= 0.0;

        // Whether the base of a cylinder or a cone is a circle.
        private bool IsRound => Math.Abs(B - C) <= SameRadius;

        internal bool IsBox => SolidType == DxfSolidType.Box || SolidType == DxfSolidType.Wedge;

        private bool HasHeight => SolidType != DxfSolidType.Sphere && SolidType != DxfSolidType.Torus;

        /// <summary>The height the body is made of, nought for a sphere and a torus, which stand about their position.</summary>
        internal double BodyHeight =>
            !HasHeight ? 0.0
            : IsBox ? C
            : A;

        // The length or the width of a box or a wedge; those of a wedge may be below nought.
        private double Side(double value, string name)
        {
            if (!IsBox)
            {
                throw Lacks(name);
            }

            Positive(SolidType == DxfSolidType.Wedge ? Math.Abs(value) : value, name);
            return value;
        }

        private static double Positive(double value, string name) =>
            value > Smallest && !double.IsInfinity(value)
                ? value
                : throw new ArgumentOutOfRangeException(nameof(value), value, name + " is above 0.000001.");

        private InvalidOperationException Lacks(string name) =>
            new InvalidOperationException("A " + SolidType.ToString().ToLowerInvariant() + " has no " + name + ".");
    }
}
