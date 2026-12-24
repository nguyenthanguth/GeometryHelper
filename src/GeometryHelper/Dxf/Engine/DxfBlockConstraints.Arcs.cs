using System;
using System.Collections.Generic;
using System.Linq;

namespace GeometryHelper.Dxf
{
    // The arcs the constraints leave free to slide or to change their radius, where AutoCAD 2021 draws another shape than the
    // library: refused. Its answers were taken on some 3,500 values set on arcs of polylines and arcs by themselves.
    internal sealed partial class DxfBlockConstraints
    {
        /// <summary>
        /// Refuses a solution that carries an arc, or gives it another radius, where AutoCAD 2021 does otherwise: it kept the
        /// line from the base point as it was where the arc after it could take the change, so that a half circle after a line
        /// from (0, 0) to (100, 0), its centre set from 100 to 150, was drawn from (100, 0) to (150, 80.9) where the library
        /// drew it from (150, 0) to (150, 50). It shared a change of the middle of a fillet between its place and its radius,
        /// kept the radius of an ARC between two lines moved apart, and slid the end of a side round one.
        /// </summary>
        private void RefuseArcs(
            double[] start,
            double[] solved,
            Dictionary<string, double> before,
            Dictionary<string, double> after,
            IDictionary<string, GeometryHelper.Geometry.GeoPoint3> bases
        )
        {
            List<Node> arcs = _shapes.FindAll(shape => shape.Kind == Kind.Arc && (Meets(shape, 0) || Meets(shape, 1)));

            foreach (Rule rule in arcs.Count == 0 ? new List<Rule>() : _rules.FindAll(r => Changed(r, before, after)))
            {
                if (rule.Class != "AcDistanceConstraint")
                {
                    continue;
                }

                Node at = Based(rule, bases, out Node named) ? named : rule.Links[0];
                Node to = at == rule.Links[0] ? rule.Links[1] : rule.Links[0];

                if (
                    arcs.Find(arc =>
                        Kept(arc, rule, at, to)
                        || Shared(arc, at, to)
                        || Pulled(arc, at, to)
                        || Shrunk(arc, rule, at, to)
                        || Slid(arc, at, to)
                    )
                    is Node loose
                )
                {
                    double[] own = _start.ToArray();
                    string At(int end) =>
                        "(" + Written(Place(loose, end, own)[0]) + ", " + Written(Place(loose, end, own)[1]) + ")";
                    throw new NotSupportedException(
                        "The constraints of the block "
                            + _block
                            + " leave the arc from "
                            + At(0)
                            + " to "
                            + At(1)
                            + " free to change its shape at these values, and AutoCAD 2021 draws it otherwise than the library: put a Tangent at each of its ends, and a radius on it where both have one."
                    );
                }
            }

            // Whether a Coincident joins an end of an arc to other geometry, and whether a line that ends there touches it.
            bool Meets(Node arc, int end) =>
                _rules.Exists(r =>
                    r.Class == "AcPointCoincidenceConstraint"
                    && r.Links.Exists(p => p.Owner == arc && p.PointType == end)
                    && r.Links.Exists(p => p.Owner != arc)
                );

            bool Touched(Node arc, int end) => Touching(arc, end) != null;

            Node Touching(Node arc, int end) =>
                _rules
                    .FindAll(r => r.Class == "AcTangentConstraint" && r.Links.Contains(arc))
                    .ConvertAll(r => r.Links.Find(other => other != arc))
                    .Find(other => other.Kind != Kind.Circle && Ends(other, Place(arc, end, start)));

            // The equations with one constraint left out, and at an end a line touches the centre square to the line: at first
            // order the end on the line and the tangency alone say the same thing twice, and leave the centre free along it.
            List<Func<double[], double>> Equations(Node arc, Rule without)
            {
                List<Func<double[], double>> residuals = Residuals(start, before, before, without);

                for (int end = 0; end < 2; end++)
                {
                    int which = end;

                    if (Touching(arc, end) is Node other)
                    {
                        residuals.Add(x =>
                        {
                            double[] spoke = Minus(Place(arc, which, x), Centre(arc, x));
                            return other.Kind == Kind.Line
                                ? Cosine(spoke, Chord(other, x))
                                : Sine(spoke, Minus(Place(arc, which, x), Centre(other, x)));
                        });
                    }
                }

                return residuals;
            }

            bool Ends(Node shape, double[] point) =>
                Is(Place(shape, 0, start), point) || Is(Place(shape, 1, start), point);

            bool Is(double[] one, double[] other) => Length(one, other) <= Moved;

            bool Goes(Func<double[], double[]> point) => Length(point(solved), point(start)) > Moved;

            int Joins(Node arc) => Enumerable.Range(0, 2).Count(end => Meets(arc, end));

            int Tangents(Node arc) => Enumerable.Range(0, 2).Count(end => Meets(arc, end) && Touched(arc, end));

            // A line from the base point, or from an end of the arc the base point is of, whose other end the solution takes
            // with the arc, where the arc alone could take the change.
            bool Kept(Node arc, Rule rule, Node at, Node to)
            {
                if (Joins(arc) == Tangents(arc) || to.PointType == 2 && Tangents(arc) > 0)
                {
                    return false;
                }

                return _shapes.Exists(line =>
                {
                    if (line.Kind != Kind.Line)
                    {
                        return false;
                    }

                    for (int end = 0; end < 2; end++)
                    {
                        double[] near = Place(line, end, start);

                        if (
                            (Is(Point(at, start), near) || at.Owner.Kind == Kind.Arc && Ends(at.Owner, near))
                            && Goes(x => Place(line, 1 - end, x))
                            && Ends(arc, Place(line, 1 - end, start))
                        )
                        {
                            List<Func<double[], double>> residuals = Equations(arc, rule);

                            for (int k = 0; k < 4; k++)
                            {
                                int unknown = line.At + k;
                                residuals.Add(x => x[unknown] - start[unknown]);
                            }

                            // An arc a line touches keeps its radius: its other end slides round it, or the line goes along.
                            if (Enumerable.Range(0, 2).Any(k => Touching(arc, k) == line))
                            {
                                residuals.Add(x => x[arc.At + 2] - start[arc.At + 2]);
                            }

                            double[] measured = rule.Along ?? Minus(Point(to, start), Point(at, start));
                            return Decompose(Jacobian(residuals, start), residuals.Count)
                                .Frees(Gradient(x => Dot(Minus(Point(to, x), Point(at, x)), measured), start));
                        }
                    }

                    return false;
                });
            }

            // The middle of a fillet between two lines it touches, its radius said by nothing where both points stand.
            bool Shared(Node arc, Node at, Node to)
            {
                return to.Owner == arc && to.PointType == 2 && Tangents(arc) == 2 && Swells(arc, new[] { at, to });
            }

            // The centre of an arc that rounds a corner, measured to the far end of a line, touched by the other: the line went sideways.
            bool Pulled(Node arc, Node at, Node to) =>
                at.Owner == arc
                && at.PointType == 3
                && Enumerable
                    .Range(0, 2)
                    .Any(end => Touched(arc, 1 - end) && Meets(arc, end) && Reached(to, Place(arc, end, start)))
                && Math.Abs(Sine(Spoke(arc, 0), Spoke(arc, 1))) > Moved
                && Upright(at, to)
                && Swells(arc, at);

            double[] Spoke(Node arc, int end) => Minus(Place(arc, end, start), Centre(arc, start));

            // Whether the radius may change where the points stand.
            bool Swells(Node arc, params Node[] points)
            {
                List<Func<double[], double>> residuals = Equations(arc, null);

                foreach (Node point in points)
                {
                    double[] own = Point(point, start);
                    residuals.Add(x => Point(point, x)[0] - own[0]);
                    residuals.Add(x => Point(point, x)[1] - own[1]);
                }

                return Decompose(Jacobian(residuals, start), residuals.Count)
                    .Frees(Gradient(x => x[arc.At + 2], start));
            }

            // An ARC joined at both ends, or an arc of a polyline touched at one of them, not touched at each and held by
            // nothing more, given another radius; not where the value is measured to its centre.
            bool Shrunk(Node arc, Rule rule, Node at, Node to) =>
                Math.Abs(solved[arc.At + 2] - start[arc.At + 2]) > Moved
                && Joins(arc) == 2
                && Tangents(arc) < 2
                && (Tangents(arc) == 1 || EntityOf(arc)?.Type == "ARC")
                && !new[] { at, to }.Any(point => point.Owner == arc && point.PointType == 3)
                && !_rules.Exists(r =>
                    r != rule
                    && r.Links.Exists(n => n == arc || n?.Owner == arc)
                    && r.Links.Exists(n => n != null && n != arc && n.Owner != arc)
                    && r.Class != "AcTangentConstraint"
                    && !(
                        r.Class == "AcPointCoincidenceConstraint"
                        && r.Links.Exists(p => p.Owner == arc && p.PointType < 2)
                    )
                );

            // Whether a point is moved up or down from another: AutoCAD does not answer an upright and a level value alike.
            bool Upright(Node from, Node to) =>
                Math.Abs(Point(to, solved)[0] - Point(from, solved)[0] - Point(to, start)[0] + Point(from, start)[0])
                <= Moved;

            // Whether a line goes from a point to a place.
            bool Reached(Node from, double[] place) =>
                _shapes.Exists(line => line.Kind == Kind.Line && Ends(line, Point(from, start)) && Ends(line, place));

            // The far end of a side that goes from the line of the base point, taken along the side to an arc that does not
            // touch it there: the end could slide round the arc, which stays.
            bool Slid(Node arc, Node at, Node to)
            {
                double[] own = Point(to, start);
                int end = Is(Place(arc, 0, start), own) ? 0 : 1;

                if (
                    Joins(arc) < 2
                    || !Upright(at, to)
                    || !Is(Place(arc, end, start), own)
                    || Touched(arc, end)
                    || !Touched(arc, 1 - end) && EntityOf(arc)?.Type != "ARC"
                    || !_shapes.Exists(side =>
                        side.Kind == Kind.Line
                        && Enumerable
                            .Range(0, 2)
                            .Any(k => Is(Place(side, k, start), own) && Reached(at, Place(side, 1 - k, start)))
                        && !Ends(side, Point(at, start))
                        && Math.Abs(Sine(Chord(side, start), Minus(Point(to, solved), own))) <= Moved
                    )
                )
                {
                    return false;
                }

                List<Func<double[], double>> residuals = Residuals(start, before, after);
                double[] stays = Place(arc, 1 - end, start);

                for (int k = 0; k < 3; k++)
                {
                    int unknown = arc.At + k;
                    residuals.Add(x => x[unknown] - start[unknown]);
                }

                residuals.Add(x => Place(arc, 1 - end, x)[0] - stays[0]);
                residuals.Add(x => Place(arc, 1 - end, x)[1] - stays[1]);
                return Newton(residuals, start) != null;
            }
        }
    }
}
