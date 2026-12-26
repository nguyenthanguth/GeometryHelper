using System;
using System.Collections.Generic;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// A surface a face of ACIS data lies on, in parameters of its own here: <c>u</c> and <c>v</c>. On a surface of revolution
    /// <c>u</c> is the angle about its axis; <c>v</c> the height on a cone or a cylinder, the latitude on a sphere, the angle
    /// about the tube on a torus. The normal points along the derivative by <c>u</c> crossed with that by <c>v</c>, or against it
    /// (<see cref="Inward"/>).
    /// </summary>
    internal abstract class AcisSurface
    {
        protected const double Turn = 2.0 * Math.PI;

        /// <summary>Whether the normal of the surface is against the cross product of its derivatives.</summary>
        internal bool Inward { get; set; }

        internal virtual double UPeriod => Turn;

        internal virtual double VPeriod => 0.0;

        internal virtual double VMin => double.NegativeInfinity;

        internal virtual double VMax => double.PositiveInfinity;

        /// <summary>
        /// The parameters of a point of the surface; <paramref name="u"/> and <paramref name="v"/> come in as a guess, the
        /// point's neighbour. False where <c>u</c> says nothing, as at the pole of a sphere or the apex of a cone.
        /// </summary>
        internal abstract bool TryParam(AcisVec point, ref double u, ref double v);

        internal abstract AcisVec Point(double u, double v);

        /// <summary>The curve of constant <c>u</c> from one <c>v</c> to another; null where it is of no length.</summary>
        internal abstract AcisPiece AlongV(double u, double v0, double v1);

        /// <summary>The curve of constant <c>v</c> from one <c>u</c> to another; null where it is of no length.</summary>
        internal abstract AcisPiece AlongU(double v, double u0, double u1);

        /// <summary>The angle about the axis a <c>v</c> stands for on a surface a spline gives of a turn; elsewhere v itself.</summary>
        internal virtual double AngleOf(double v) => v;

        /// <summary>The <c>v</c> of an angle <see cref="AngleOf"/> gives.</summary>
        internal virtual double AtAngle(double angle) => angle;

        /// <summary>An arc of the ellipse of two axes at right angles, from one parameter to another.</summary>
        protected static AcisPiece Arc(AcisVec center, AcisVec major, AcisVec minor, double t0, double t1)
        {
            double a = major.Length;
            double b = minor.Length;

            if (!(a > 0.0) || !(b > 0.0) || !(t1 > t0))
            {
                return null;
            }

            AcisVec normal = major.Cross(minor).Unit;
            double ratio = Math.Abs(a - b) <= 1E-12 * a ? 1.0 : b / a;
            return new AcisPiece(AcisCurve.Ellipse(center, normal, major, ratio, t0, Math.Min(t1, t0 + Turn)));
        }

        protected static AcisPiece Segment(AcisVec start, AcisVec end) =>
            start.DistanceTo(end) > 0.0 ? new AcisPiece(AcisCurve.Line(start, end)) : null;
    }

    internal sealed class AcisPlaneSurface : AcisSurface
    {
        private readonly AcisVec _origin;
        private readonly AcisVec _x;
        private readonly AcisVec _y;

        internal AcisPlaneSurface(AcisVec origin, AcisVec normal, AcisVec x)
        {
            _origin = origin;
            _x = x.Unit;
            _y = normal.Unit.Cross(_x);
        }

        internal AcisVec Origin => _origin;

        internal AcisVec X => _x;

        internal AcisVec Normal => _x.Cross(_y);

        internal override double UPeriod => 0.0;

        internal override bool TryParam(AcisVec point, ref double u, ref double v)
        {
            u = (point - _origin).Dot(_x);
            v = (point - _origin).Dot(_y);
            return true;
        }

        internal override AcisVec Point(double u, double v) => _origin + _x * u + _y * v;

        internal override AcisPiece AlongV(double u, double v0, double v1) => Segment(Point(u, v0), Point(u, v1));

        internal override AcisPiece AlongU(double v, double u0, double u1) => Segment(Point(u0, v), Point(u1, v));
    }

    /// <summary>A cone or a cylinder of a circle or an ellipse: its radius grows along the axis by sine over cosine.</summary>
    internal sealed class AcisConeSurface : AcisSurface
    {
        private readonly AcisVec _center;
        private readonly AcisVec _axis;
        private readonly AcisVec _major;
        private readonly AcisVec _minor;
        private readonly double _grow;
        private readonly double _apex;

        internal AcisConeSurface(AcisVec center, AcisVec axis, AcisVec major, double ratio, double sine, double cosine)
        {
            _center = center;
            _axis = axis.Unit;
            _major = major;
            _minor = _axis.Cross(major) * ratio;
            // The share of the base radius the radius gains over a unit of height.
            _grow = sine / cosine / major.Length;
            _apex = Math.Abs(sine) > 1E-12 ? -1.0 / _grow : double.NaN;
            Ratio = ratio;
            HalfAngle = Math.Abs(sine) > 1E-9 ? Math.Atan(sine / cosine) : 0.0;
        }

        /// <summary>The centre of the base ellipse.</summary>
        internal AcisVec Center => _center;

        /// <summary>The half-axis of the base ellipse where <c>u</c> is nought.</summary>
        internal AcisVec Major => _major;

        /// <summary>The share of the major half-axis the other one has.</summary>
        internal double Ratio { get; }

        /// <summary>The angle the radius grows by along the axis; nought on a cylinder.</summary>
        internal double HalfAngle { get; }

        internal override double VMin => _apex < 0.0 ? _apex : double.NegativeInfinity;

        internal override double VMax => _apex > 0.0 ? _apex : double.PositiveInfinity;

        internal AcisVec Axis => _axis;

        /// <summary>The <c>u</c> of the ruling that reaches farthest along a direction; the other turn is half a turn on.</summary>
        internal double FarthestU(AcisVec direction) => Math.Atan2(direction.Dot(_minor), direction.Dot(_major));

        internal override bool TryParam(AcisVec point, ref double u, ref double v)
        {
            AcisVec offset = point - _center;
            v = offset.Dot(_axis);
            double scale = 1.0 + v * _grow;

            if (Math.Abs(scale) < 1E-7)
            {
                return false;
            }

            u = Math.Atan2(
                offset.Dot(_minor) / _minor.Dot(_minor) / scale,
                offset.Dot(_major) / _major.Dot(_major) / scale
            );
            return true;
        }

        private AcisVec Base(double u) => _major * Math.Cos(u) + _minor * Math.Sin(u);

        internal override AcisVec Point(double u, double v) => _center + _axis * v + Base(u) * (1.0 + v * _grow);

        internal override AcisPiece AlongV(double u, double v0, double v1) => Segment(Point(u, v0), Point(u, v1));

        internal override AcisPiece AlongU(double v, double u0, double u1)
        {
            double scale = 1.0 + v * _grow;
            return Arc(_center + _axis * v, _major * scale, _minor * scale, u0, u1);
        }
    }

    internal sealed class AcisSphereSurface : AcisSurface
    {
        private readonly AcisVec _x;
        private readonly AcisVec _y;
        private readonly AcisVec _pole;

        internal AcisSphereSurface(AcisVec center, double radius, AcisVec x, AcisVec pole)
        {
            Center = center;
            Radius = radius;
            _pole = pole.Unit;
            _x = x.Unit;
            _y = _pole.Cross(_x);
        }

        internal AcisVec Center { get; }

        internal double Radius { get; }

        internal AcisVec Pole => _pole;

        internal AcisVec X => _x;

        internal override double VMin => -Math.PI / 2.0;

        internal override double VMax => Math.PI / 2.0;

        internal override bool TryParam(AcisVec point, ref double u, ref double v)
        {
            AcisVec offset = point - Center;
            double x = offset.Dot(_x);
            double y = offset.Dot(_y);
            double z = offset.Dot(_pole);
            double across = Math.Sqrt(x * x + y * y);
            v = Math.Atan2(z, across);

            if (across < 1E-7 * Radius)
            {
                return false;
            }

            u = Math.Atan2(y, x);
            return true;
        }

        private AcisVec Out(double u) => _x * Math.Cos(u) + _y * Math.Sin(u);

        internal override AcisVec Point(double u, double v) =>
            Center + Out(u) * (Radius * Math.Cos(v)) + _pole * (Radius * Math.Sin(v));

        internal override AcisPiece AlongV(double u, double v0, double v1) =>
            Arc(Center, Out(u) * Radius, _pole * Radius, v0, v1);

        internal override AcisPiece AlongU(double v, double u0, double u1)
        {
            double r = Radius * Math.Cos(v);

            return r > 1E-9 * Radius ? Arc(Center + _pole * (Radius * Math.Sin(v)), _x * r, _y * r, u0, u1) : null;
        }
    }

    internal sealed class AcisTorusSurface : AcisSurface
    {
        private readonly AcisVec _x;
        private readonly AcisVec _y;

        internal AcisTorusSurface(AcisVec center, AcisVec axis, double major, double minor, AcisVec x)
        {
            Center = center;
            Axis = axis.Unit;
            Major = major;
            Minor = minor;
            _x = x.Unit;
            _y = Axis.Cross(_x);
        }

        internal AcisVec Center { get; }

        internal AcisVec Axis { get; }

        /// <summary>The radius of the circle the tube runs about; negative on a lemon.</summary>
        internal double Major { get; }

        /// <summary>The radius of the tube.</summary>
        internal double Minor { get; }

        internal AcisVec X => _x;

        // The tube of a spindle (an apple) and of a lemon meets the axis: the surface is the part on its one side, from one
        // tip to the other, and v goes round no more.
        private bool HasTips => Math.Abs(Major) < Minor * (1.0 + 1E-9);

        internal override double VPeriod => HasTips ? 0.0 : Turn;

        internal override double VMin => HasTips ? -VMax : double.NegativeInfinity;

        internal override double VMax => HasTips ? Math.Acos(Math.Max(-1.0, -Major / Minor)) : double.PositiveInfinity;

        internal AcisVec Out(double u) => _x * Math.Cos(u) + _y * Math.Sin(u);

        internal double FarthestU(AcisVec direction) => Math.Atan2(direction.Dot(_y), direction.Dot(_x));

        internal override bool TryParam(AcisVec point, ref double u, ref double v)
        {
            AcisVec offset = point - Center;
            double x = offset.Dot(_x);
            double y = offset.Dot(_y);
            double z = offset.Dot(Axis);
            double across = Math.Sqrt(x * x + y * y);

            if (across < 1E-7 * Minor)
            {
                v = Math.Atan2(z, -Major);
                return false;
            }

            u = Math.Atan2(y, x);
            v = Math.Atan2(z, across - Major);
            return true;
        }

        internal override AcisVec Point(double u, double v) =>
            Center + Out(u) * (Major + Minor * Math.Cos(v)) + Axis * (Minor * Math.Sin(v));

        internal override AcisPiece AlongV(double u, double v0, double v1) =>
            Arc(Center + Out(u) * Major, Out(u) * Minor, Axis * Minor, v0, v1);

        internal override AcisPiece AlongU(double v, double u0, double u1)
        {
            double r = Major + Minor * Math.Cos(v);
            AcisVec center = Center + Axis * (Minor * Math.Sin(v));
            return Math.Abs(r) > 1E-9 * Minor ? Arc(center, _x * r, _y * r, u0, u1) : null;
        }
    }

    /// <summary>A surface the data gives as a B-spline, its own or the approximation of the shape it was made by.</summary>
    internal sealed class AcisSplineSurface : AcisSurface
    {
        private readonly int _pu;
        private readonly int _pv;
        private readonly List<double> _u;
        private readonly List<double> _v;
        private readonly List<double[]> _pw; // u runs fastest
        private readonly bool _rational;
        private readonly int _nu;
        private readonly int _nv;
        private readonly double _uPeriod;
        private readonly double _vPeriod;
        private double[][] _grid;
        private int _lost;
        private bool? _isTurned;

        private const int Grid = 24;
        private const int MostLost = 1000;

        // How far off a point may lie, in the body's own units, and still be taken for one of the surface.
        private const double Near = 1E-2;

        internal AcisSplineSurface(int pu, int pv, List<double> u, List<double> v, List<double[]> pw, bool rational)
        {
            _pu = pu;
            _pv = pv;
            _u = u;
            _v = v;
            _pw = pw;
            _rational = rational;
            _nu = u.Count - pu - 1;
            _nv = v.Count - pv - 1;
            _uPeriod = Closes(true) ? UMax - UMin : 0.0;
            _vPeriod = Closes(false) ? VMax - VMin : 0.0;
        }

        /// <summary>How many control points the surface has.</summary>
        internal int Count => _pw.Count;

        internal int DegreeU => _pu;

        internal int DegreeV => _pv;

        internal List<double> KnotsU => _u;

        internal List<double> KnotsV => _v;

        /// <summary>The control points in homogeneous coordinates, u running fastest.</summary>
        internal List<double[]> Homogeneous => _pw;

        internal int CountU => _nu;

        internal bool Rational => _rational;

        /// <summary>The curves along v the control points of the surface run by, of the part of it in a range each way.</summary>
        internal List<AcisPiece> Patch(double u0, double u1, double v0, double v1)
        {
            var across = new List<List<double[]>>();

            // A part over the seam of a closed surface is bounded with all of it.
            bool cutU = u0 >= UMin && u1 <= UMax && u1 > u0;
            bool cutV = v0 >= VMin && v1 <= VMax && v1 > v0;

            for (int j = 0; j < _nv; j++)
            {
                List<double[]> row = _pw.GetRange(j * _nu, _nu);

                if (cutU)
                {
                    AcisSpline cut = AcisSpline.FromHomogeneous(_pu, _u, row, true).Piece(u0, u1);
                    row = DxfNurbsEdit.Homogeneous(cut.Points, cut.Weights);
                }

                across.Add(row);
            }

            var patch = new List<AcisPiece>();

            for (int i = 0; i < across[0].Count; i++)
            {
                AcisSpline column = AcisSpline.FromHomogeneous(_pv, _v, across.ConvertAll(row => row[i]), _rational);
                patch.Add(new AcisPiece(cutV ? column.Piece(v0, v1) : column));
            }

            return patch;
        }

        /// <summary>Whether the data makes the surface by turning a curve about an axis, v the angle; a sphere made into a spline
        /// is divided by the spline's own parameter.</summary>
        internal bool Revolved { get; set; }

        /// <summary>Whether v is an angle: of a revolved surface, arcs of the second degree over knots as far apart as each arc
        /// turns.</summary>
        internal bool IsTurned
        {
            get
            {
                if (_isTurned == null)
                {
                    _isTurned = Revolved && _pv == 2 && _rational && _nv % 2 == 1;

                    for (int j = 0; _isTurned.Value && j + 2 < _nv; j += 2)
                    {
                        double angle = _v[j + 3] - _v[j + 2];
                        double weight = Math.Cos(0.5 * angle) * _pw[j * _nu][3];
                        _isTurned =
                            _v[j + 1] == _v[j + 2]
                            && _v[j + 3] == _v[j + 4]
                            && angle > 0.0
                            && angle < Math.PI
                            && Math.Abs(_pw[(j + 1) * _nu][3] - weight) <= 1E-9 * weight
                            && Math.Abs(_pw[(j + 2) * _nu][3] - _pw[j * _nu][3]) <= 1E-9 * weight;
                    }
                }

                return _isTurned.Value;
            }
        }

        internal override double AngleOf(double v) => Turned(v, true);

        internal override double AtAngle(double angle) => Turned(angle, false);

        // At the knots the angle and the parameter agree; between them the parameter runs r / (1 + r), where r is
        // sin(a / 2) / sin(h - a / 2) for the angle a from the arc's start and h half the arc.
        private double Turned(double value, bool toAngle)
        {
            if (!IsTurned)
            {
                return value;
            }

            double at = Wrap(value, VMin, VMax, _vPeriod);
            int span = DxfNurbsEdit.Span(_pv, _v, _nv, at);
            double start = _v[span];
            double length = _v[span + 1] - start;
            double half = 0.5 * length;
            double share = (at - start) / length;
            double sine = Math.Sin(share * half);
            double turned = toAngle
                ? 2.0 * Math.Atan2(share * Math.Sin(half), 1.0 - share + share * Math.Cos(half))
                : length * sine / (sine + Math.Sin(half - share * half));
            return value + start + turned - at;
        }

        internal double UMin => _u[_pu];

        internal double UMax => _u[_nu];

        internal override double VMin => _v[_pv];

        internal override double VMax => _v[_nv];

        internal override double UPeriod => _uPeriod;

        internal override double VPeriod => _vPeriod;

        // Whether the surface meets itself at the two ends of a direction.
        private bool Closes(bool alongU)
        {
            for (int i = 0; i <= 4; i++)
            {
                double s = i / 4.0;
                AcisVec a = alongU ? Point(UMin, VMin + (VMax - VMin) * s) : Point(UMin + (UMax - UMin) * s, VMin);
                AcisVec b = alongU ? Point(UMax, VMin + (VMax - VMin) * s) : Point(UMin + (UMax - UMin) * s, VMax);

                if (a.DistanceTo(b) > 1E-6 * (1.0 + a.Length * 1E-3))
                {
                    return false;
                }
            }

            return true;
        }

        private static double Wrap(double t, double low, double high, double period)
        {
            if (period > 0.0 && (t < low || t > high))
            {
                t -= period * Math.Floor((t - low) / period);
            }

            return Math.Max(low, Math.Min(high, t));
        }

        internal override AcisVec Point(double u, double v)
        {
            Evaluate(u, v, out AcisVec point, out _, out _);
            return point;
        }

        private void Evaluate(double u, double v, out AcisVec point, out AcisVec du, out AcisVec dv)
        {
            u = Wrap(u, UMin, UMax, _uPeriod);
            v = Wrap(v, VMin, VMax, _vPeriod);
            int i = DxfNurbsEdit.Span(_pu, _u, _nu, u);
            int j = DxfNurbsEdit.Span(_pv, _v, _nv, v);
            double[,] a = DxfNurbsEdit.BasisDerivatives(_pu, _u, i, u, 1);
            double[,] b = DxfNurbsEdit.BasisDerivatives(_pv, _v, j, v, 1);
            var s = new double[3, 4];

            for (int q = 0; q <= _pv; q++)
            {
                for (int p = 0; p <= _pu; p++)
                {
                    double[] control = _pw[(j - _pv + q) * _nu + i - _pu + p];

                    for (int c = 0; c < 4; c++)
                    {
                        s[0, c] += a[0, p] * b[0, q] * control[c];
                        s[1, c] += a[1, p] * b[0, q] * control[c];
                        s[2, c] += a[0, p] * b[1, q] * control[c];
                    }
                }
            }

            double w = s[0, 3];
            point = new AcisVec(s[0, 0] / w, s[0, 1] / w, s[0, 2] / w);
            du = (new AcisVec(s[1, 0], s[1, 1], s[1, 2]) - point * s[1, 3]) * (1.0 / w);
            dv = (new AcisVec(s[2, 0], s[2, 1], s[2, 2]) - point * s[2, 3]) * (1.0 / w);
        }

        internal override bool TryParam(AcisVec point, ref double u, ref double v)
        {
            double s = u;
            double t = v;

            if (!Newton(point, ref s, ref t))
            {
                // No guess to hand, or a poor one: from the nearest point of a grid over the surface.
                if (_grid == null)
                {
                    _grid = new double[(Grid + 1) * (Grid + 1)][];

                    for (int i = 0; i <= Grid; i++)
                    {
                        for (int j = 0; j <= Grid; j++)
                        {
                            double gu = UMin + (UMax - UMin) * i / Grid;
                            double gv = VMin + (VMax - VMin) * j / Grid;
                            AcisVec q = Point(gu, gv);
                            _grid[i * (Grid + 1) + j] = new[] { gu, gv, q.X, q.Y, q.Z };
                        }
                    }
                }

                double best = double.PositiveInfinity;

                foreach (double[] g in _grid)
                {
                    double d = new AcisVec(g[2], g[3], g[4]).DistanceTo(point);

                    if (d < best)
                    {
                        best = d;
                        s = g[0];
                        t = g[1];
                    }
                }

                // Loops that do not lie on the surface: each point would be looked for all over it in vain.
                if (!Newton(point, ref s, ref t) && ++_lost > MostLost)
                {
                    throw new FormatException("The edges of a face do not lie on its surface.");
                }
            }

            u = s;
            v = t;
            return true;
        }

        // Gauss-Newton to the point; whether it came to rest on it.
        private bool Newton(AcisVec target, ref double u, ref double v)
        {
            // A guess off the surface, as nought is of one that starts at 0.25, is no parameter of it.
            u = Wrap(u, UMin, UMax, _uPeriod);
            v = Wrap(v, VMin, VMax, _vPeriod);

            for (int i = 0; i < 30; i++)
            {
                Evaluate(u, v, out AcisVec point, out AcisVec du, out AcisVec dv);
                AcisVec off = target - point;

                if (off.Length < 1E-9)
                {
                    return true;
                }

                double a = du.Dot(du);
                double b = du.Dot(dv);
                double c = dv.Dot(dv);
                double det = a * c - b * b;

                if (!(Math.Abs(det) > 1E-20 * (a * c + 1E-30)))
                {
                    return false;
                }

                double stepU = (c * off.Dot(du) - b * off.Dot(dv)) / det;
                double stepV = (a * off.Dot(dv) - b * off.Dot(du)) / det;
                double nextU = Wrap(u + stepU, UMin, UMax, _uPeriod);
                double nextV = Wrap(v + stepV, VMin, VMax, _vPeriod);

                bool rests =
                    Math.Abs(nextU - u) <= 1E-10 * (UMax - UMin) && Math.Abs(nextV - v) <= 1E-10 * (VMax - VMin);
                u = nextU;
                v = nextV;

                // A point a hair off the surface, as an edge of an approximated one is, has its nearest there.
                if (rests)
                {
                    break;
                }
            }

            return target.DistanceTo(Point(u, v)) < Near;
        }

        internal override AcisPiece AlongV(double u, double v0, double v1) =>
            Iso(true, Wrap(u, UMin, UMax, _uPeriod), v0, v1);

        internal override AcisPiece AlongU(double v, double u0, double u1) =>
            Iso(false, Wrap(v, VMin, VMax, _vPeriod), u0, u1);

        // The B-spline of the surface at a fixed parameter: its control points the blend of those across, cut to the range.
        private AcisPiece Iso(bool fixedU, double at, double from, double to)
        {
            int p = fixedU ? _pu : _pv;
            List<double> knots = fixedU ? _u : _v;
            int count = fixedU ? _nu : _nv;
            int along = fixedU ? _nv : _nu;
            int span = DxfNurbsEdit.Span(p, knots, count, at);
            double[,] basis = DxfNurbsEdit.BasisDerivatives(p, knots, span, at, 0);
            var pw = new List<double[]>(along);

            for (int k = 0; k < along; k++)
            {
                var q = new double[4];

                for (int i = 0; i <= p; i++)
                {
                    int cross = span - p + i;
                    double[] control = _pw[fixedU ? k * _nu + cross : cross * _nu + k];

                    for (int c = 0; c < 4; c++)
                    {
                        q[c] += basis[0, i] * control[c];
                    }
                }

                pw.Add(q);
            }

            AcisSpline whole = AcisSpline.FromHomogeneous(
                fixedU ? _pv : _pu,
                new List<double>(fixedU ? _v : _u),
                pw,
                _rational
            );
            double low = fixedU ? VMin : UMin;
            double high = fixedU ? VMax : UMax;
            double period = fixedU ? _vPeriod : _uPeriod;
            double length = to - from;

            if (!(length > 1E-9 * (high - low)))
            {
                return null;
            }

            double start = Wrap(from, low, high, period);

            // Over the seam of a closed surface the curve is its end and then its beginning.
            if (period > 0.0 && start + length > high + 1E-9 * period)
            {
                if (high - start <= 1E-9 * period)
                {
                    return new AcisPiece(whole.Piece(low, low + length));
                }

                return new AcisPiece(
                    whole.Piece(start, high).Then(whole.Piece(low, Math.Min(high, start + length - period)))
                );
            }

            return new AcisPiece(whole.Piece(start, start + length));
        }
    }
}
