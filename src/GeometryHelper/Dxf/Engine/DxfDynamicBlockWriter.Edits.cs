using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    // A block with constraints edited by its user: solved again, and its dimensional constraints that are no parameter's.
    internal static partial class DxfDynamicBlockWriter
    {
        /// <summary>
        /// Solves a block's constraints as its entities stand, as <see cref="DxfBlockTableRecord.SolveConstraints"/> says:
        /// the network is written from the geometry, what is left unmet is moved the least it can, and the constraint
        /// parameters and their grips go where the geometry is. Nothing is written where it is refused.
        /// </summary>
        internal static void SolveAgain(DxfBlockTableRecord block)
        {
            DxfBlockConstraints was = DxfBlockConstraints.Of(block);

            if (was == null)
            {
                return;
            }

            if (was.Refusal != null)
            {
                throw new NotSupportedException(was.Refusal);
            }

            Dictionary<string, DxfEntity> own = was.Tied(block);
            var none = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            Action undo = was.Keep(own.Values, out Func<bool> unsaid);

            try
            {
                was.Restate(own, none);
                DxfBlockConstraints now = DxfBlockConstraints.Of(block);
                DxfBlockConstraints.Solution settled = now.Settle();

                // Refuses geometry that is not as its constraints hold it, as a segment given a bulge, which the network written
                // again does not say.
                (settled ?? now.AsDrawn()).Write(own, null);

                // Nothing was edited: the network written again says what it said, within rounding, and nothing is left to
                // move. The records are left as they were, to the last digit.
                if ((settled == null || settled.Stays()) && unsaid())
                {
                    undo();
                    return;
                }

                if (settled != null)
                {
                    settled.Write(own, own);
                    now.Restate(own, none);
                    now = DxfBlockConstraints.Of(block);
                }

                // The geometry as it is now, in the terms of the constraints as they were, which the parameters' points are of.
                DxfBlockConstraints.Solution moved = was.Solve(
                    none,
                    new Dictionary<string, GeoPoint3>(StringComparer.OrdinalIgnoreCase),
                    null,
                    now
                );

                if (moved != null)
                {
                    PlaceParameters(
                        block,
                        was,
                        moved,
                        Graph.Items(block).FindAll(n => ConstraintType(n.Value) != null)
                    );
                }
            }
            catch (NotSupportedException)
            {
                undo();
                throw;
            }
        }

        internal static void SetDimensional(
            DxfBlockTableRecord block,
            string name,
            string newName,
            string description,
            string expression
        )
        {
            DxfConstraintSheet sheet = DxfConstraintSheet.Of(block);
            List<DxfConstraintSheet.Variable> variables = sheet.ReadVariables();
            DxfConstraintSheet.Variable target = Dimensional(block, sheet, variables, name, out _);
            string was = target.Name;
            Rename(block, variables, target, newName, -1);
            target.Description = description;

            if (expression.Trim() != target.Shown)
            {
                Express(target, expression, false);
            }

            Commit(block, sheet, variables, target, was, -1, null, keepFirstPoints: true);
        }

        internal static void RemoveDimensional(DxfBlockTableRecord block, string name)
        {
            DxfConstraintSheet sheet = DxfConstraintSheet.Of(block);
            Dimensional(block, sheet, sheet.ReadVariables(), name, out DxfItem drawn);
            string handle = drawn.Handle;
            sheet.RemoveDimension(drawn);

            // Erased as any entity is, after its constraint is gone.
            block.FirstOrDefault(e => DxfDatabase.SameHandle(e.Handle, handle))?.Erase();
        }

        /// <summary>
        /// Makes a constraint parameter of a dimensional constraint, as AutoCAD's BCPARAMETER Convert: the constraint and its
        /// variable stay, the parameter takes the DIMENSION's place.
        /// </summary>
        internal static DxfBlockConstraintParameter ConvertDimensional(
            DxfBlockTableRecord block,
            string name,
            int grips
        )
        {
            DxfConstraintSheet sheet = DxfConstraintSheet.Of(block);
            List<DxfConstraintSheet.Variable> variables = sheet.ReadVariables();
            DxfConstraintSheet.Variable target = Dimensional(block, sheet, variables, name, out DxfItem drawn);
            DxfDimension dimension = block
                .OfType<DxfDimension>()
                .FirstOrDefault(d => DxfDatabase.SameHandle(d.Handle, drawn.Handle));
            sheet.Drawn(drawn, out string kind, out IReadOnlyList<DxfConstraintSheet.Node> tied, out double[] along);

            if (dimension == null || tied == null)
            {
                throw new NotSupportedException(
                    "The dimensional constraint " + target.Name + " of the block " + block.Name + " cannot be read."
                );
            }

            if (Graph.ElementNames(block).Contains(target.Name))
            {
                throw new ArgumentException(
                    "The block " + block.Name + " has a parameter or an action named " + target.Name + " already.",
                    nameof(name)
                );
            }

            DxfConstraintParameterType type;
            Measure measure;

            switch (kind)
            {
                case "AcDistanceConstraint" when tied.All(DxfConstraintSheet.IsPoint):
                    type =
                        along == null ? DxfConstraintParameterType.Aligned
                        : Math.Abs(along[1]) <= Tolerance.Default.EqualVector ? DxfConstraintParameterType.Horizontal
                        : Math.Abs(along[0]) <= Tolerance.Default.EqualVector ? DxfConstraintParameterType.Vertical
                        : throw new NotSupportedException(
                            "The dimensional constraint "
                                + target.Name
                                + " measures along a direction no parameter does."
                        );
                    measure = Between(block, sheet, type, tied, DefinedAt(drawn, 10));
                    break;
                // Of a point and a line, or of two lines, which AutoCAD writes as measured straight.
                case "AcDistanceConstraint" when along == null:
                    type = DxfConstraintParameterType.Aligned;
                    measure = SquareTo(block, sheet, tied, DefinedAt(drawn, 13), DefinedAt(drawn, 10));
                    break;
                case "AcRadiusDiameterConstraint":
                    bool diametric = dimension is DxfDiametricDimension;
                    type = diametric ? DxfConstraintParameterType.Diametric : DxfConstraintParameterType.Radial;
                    measure = Across(block, sheet, type, tied[0], DefinedAt(drawn, 15));
                    break;
                case "Ac3PointAngleConstraint" when tied.Count == 3:
                    type = DxfConstraintParameterType.Angular;
                    var corner = DefinedAt(drawn, 15);
                    var on = tied.Select(sheet.Reference).ToArray();

                    if (DxfBlockConstraints.Of(block).SecondStands(target.Name))
                    {
                        (on[1], on[2]) = (on[2], on[1]);
                    }

                    measure = Measured(block, type, on, corner.DistanceTo(DefinedAt(drawn, 10)));
                    Turn(measure, target);
                    break;
                case "AcAngleConstraint":
                    type = DxfConstraintParameterType.Angular;
                    Spot line = Resolve(block, sheet.Reference(tied[0]), "name");
                    bool stands = DxfBlockConstraints.Of(block).SecondStands(target.Name);
                    Spot other = Resolve(block, sheet.Reference(tied[1]), "name");
                    measure = Between2Lines(drawn, target, line, other, stands);
                    break;
                default:
                    throw new NotSupportedException(
                        "The library converts a dimensional constraint of two points, of an angle, of a radius or of a diameter, not "
                            + target.Name
                            + " of the block "
                            + block.Name
                            + "."
                    );
            }

            DxfBlockConstraintParameter made = WriteConstraint(
                block,
                sheet,
                type,
                target.Name,
                target.Description,
                null,
                grips,
                measure.Label,
                measure,
                () =>
                    driver =>
                    {
                        sheet.Retie(drawn, driver);
                    }
            );
            dimension.Erase();
            return ConstraintParameters(block).Find(p => p.Handle == made.Handle);
        }

        // An angle of three points measured counterclockwise from the base point's arm, turned the other way about where
        // the constraint holds it so: its arc between the arms clockwise, as AutoCAD 2021 draws a pick made clockwise.
        private static void Turn(Measure measure, DxfConstraintSheet.Variable variable)
        {
            if (Math.Abs(measure.Value - variable.Number) <= 1E-6)
            {
                return;
            }

            if (Math.Abs(360.0 - measure.Value - variable.Number) > 1E-6)
            {
                throw new NotSupportedException(
                    "The dimensional constraint " + variable.Name + " is an angle its points do not stand at."
                );
            }

            measure.Value = variable.Number;
            measure.Arc = new GeoPoint3(
                2.0 * measure.Vertex.X - measure.Arc.X,
                2.0 * measure.Vertex.Y - measure.Arc.Y,
                0.0
            );
        }

        // A distance's measure from its two points and where its dimension line stands.
        private static Measure Between(
            DxfBlockTableRecord block,
            DxfConstraintSheet sheet,
            DxfConstraintParameterType type,
            IReadOnlyList<DxfConstraintSheet.Node> tied,
            GeoPoint3 line
        )
        {
            DxfConstraintReference[] on = tied.Select(sheet.Reference).ToArray();
            Measure measure = Measured(block, type, on, 0.0);
            double dx = measure.End.X - measure.Base.X,
                dy = measure.End.Y - measure.Base.Y;

            // How far the dimension line stands to the left of the way from the base point to the end point.
            double offset =
                type == DxfConstraintParameterType.Horizontal ? Math.Sign(dx) * (line.Y - measure.Base.Y)
                : type == DxfConstraintParameterType.Vertical ? -Math.Sign(dy) * (line.X - measure.Base.X)
                : (dx * (line.Y - measure.Base.Y) - dy * (line.X - measure.Base.X)) / Math.Sqrt(dx * dx + dy * dy);
            return Measured(block, type, on, offset);
        }

        // A distance's measure from a point to a line, or between two lines: its two points in the order the constraint ties
        // them, a point of its own or the foot of the other on the line, of two lines the DIMENSION's first point (13) put on
        // the first and its foot on the second.
        private static Measure SquareTo(
            DxfBlockTableRecord block,
            DxfConstraintSheet sheet,
            IReadOnlyList<DxfConstraintSheet.Node> tied,
            GeoPoint3 defined,
            GeoPoint3 line
        )
        {
            Spot[] on = tied.Select(node => Resolve(block, sheet.Reference(node), "name")).ToArray();
            GeoPoint2 Foot(GeoPoint2 point, Spot onto)
            {
                double ux = onto.To.X - onto.At.X,
                    uy = onto.To.Y - onto.At.Y;
                double along = ((point.X - onto.At.X) * ux + (point.Y - onto.At.Y) * uy) / (ux * ux + uy * uy);
                return new GeoPoint2(onto.At.X + ux * along, onto.At.Y + uy * along);
            }

            GeoPoint2 first =
                on[0].IsPoint ? on[0].At
                : on[1].IsPoint ? Foot(on[1].At, on[0])
                : Foot(new GeoPoint2(defined.X, defined.Y), on[0]);
            GeoPoint2 second = on[1].IsPoint ? on[1].At : Foot(first, on[1]);
            var from = new GeoPoint3(first.X, first.Y, 0.0);
            var to = new GeoPoint3(second.X, second.Y, 0.0);
            double value = from.DistanceTo(to);

            if (!(value > Tolerance.Default.EqualPoint))
            {
                throw new NotSupportedException(
                    "The points of a constraint parameter are apart, and those of this distance to a line are not."
                );
            }

            return new Measure
            {
                On = on,
                Base = from,
                End = to,
                Value = value,
                Way = from.GetVectorTo(to),
                Label = ((to.X - from.X) * (line.Y - from.Y) - (to.Y - from.Y) * (line.X - from.X)) / value,
            };
        }

        // A radius' or a diameter's measure from its circle and the point of it the dimension's leader stands at.
        private static Measure Across(
            DxfBlockTableRecord block,
            DxfConstraintSheet sheet,
            DxfConstraintParameterType type,
            DxfConstraintSheet.Node round,
            GeoPoint3 chord
        )
        {
            Measure measure = Measured(block, type, new[] { sheet.Reference(round) }, 0.0);
            var centre = new GeoPoint3(measure.On[0].At.X, measure.On[0].At.Y, 0.0);
            var way = new GeoVector3(chord.X - centre.X, chord.Y - centre.Y, 0.0);
            double radius = centre.DistanceTo(measure.End);

            if (way.Length > Tolerance.Default.EqualPoint)
            {
                way = way.Normalize();
                measure.End = centre + way * radius;
                measure.Base = type == DxfConstraintParameterType.Diametric ? centre - way * radius : centre;
                measure.Way = measure.Base.GetVectorTo(measure.End);
            }

            return measure;
        }

        // An angle of two lines, from the DIMENSION that draws it: its lines from 13 to 14 and from 15 to 10, its arc through
        // 16. The vertex is where the lines cross; each arm is the way along its line that leaves the arc between them, its
        // point the line's end farther that way. The base point is on the constraint's first line, given by its ends, as
        // AutoCAD 2021 turns the second line of such a constraint at another value; on the second where that one is held and
        // the first is not (secondStands). A DIMENSION left standing where the lines were before SetDimensionalConstraint
        // moved them says nothing of where they are: the arms are then taken from the lines, the angle whose middle is
        // nearest the way the DIMENSION's arc stood.
        private static Measure Between2Lines(
            DxfItem dimension,
            DxfConstraintSheet.Variable variable,
            Spot line,
            Spot other,
            bool secondStands
        )
        {
            GeoPoint2 from = line.At,
                to = line.To;
            GeoPoint3 a = DefinedAt(dimension, 13),
                b = DefinedAt(dimension, 14),
                c = DefinedAt(dimension, 15),
                d = DefinedAt(dimension, 10),
                arc = DefinedAt(dimension, 16);
            double ux = b.X - a.X,
                uy = b.Y - a.Y,
                vx = d.X - c.X,
                vy = d.Y - c.Y;
            double cross = ux * vy - uy * vx;
            double along = Math.Abs(cross) > 0.0 ? ((c.X - a.X) * vy - (c.Y - a.Y) * vx) / cross : double.NaN;
            var vertex = new GeoPoint3(a.X + along * ux, a.Y + along * uy, 0.0);

            // The dimension's lines in the order of the constraint's.
            if (Math.Abs(Off(a, b)) > Math.Abs(Off(c, d)))
            {
                (a, b, c, d) = (c, d, a, b);
            }
            double degrees = variable.Number;
            bool stale =
                Off(a, b) > Tolerance.Default.EqualPoint
                || OffOf(other.At, other.To, c, d) > Tolerance.Default.EqualPoint;
            double way = 0.0;

            if (stale)
            {
                way = Math.Atan2(arc.Y - vertex.Y, arc.X - vertex.X);
                double radius = Math.Sqrt(
                    (arc.X - vertex.X) * (arc.X - vertex.X) + (arc.Y - vertex.Y) * (arc.Y - vertex.Y)
                );
                (a, b) = (new GeoPoint3(from.X, from.Y, 0.0), new GeoPoint3(to.X, to.Y, 0.0));
                (c, d) = (new GeoPoint3(other.At.X, other.At.Y, 0.0), new GeoPoint3(other.To.X, other.To.Y, 0.0));
                (ux, uy, vx, vy) = (b.X - a.X, b.Y - a.Y, d.X - c.X, d.Y - c.Y);
                cross = ux * vy - uy * vx;
                along = Math.Abs(cross) > 0.0 ? ((c.X - a.X) * vy - (c.Y - a.Y) * vx) / cross : double.NaN;
                vertex = new GeoPoint3(a.X + along * ux, a.Y + along * uy, 0.0);
                degrees = (degrees % 360.0 + 360.0) % 360.0;
                arc = new GeoPoint3(radius, 0.0, 0.0);
            }

            double value = degrees * Math.PI / 180.0;
            double[] o = { vertex.X, vertex.Y };
            double[] through = { arc.X, arc.Y };
            Measure nearest = null;
            double near = double.NegativeInfinity;

            foreach (GeoPoint3 first in Arms(a, b))
            {
                foreach (GeoPoint3 second in Arms(c, d))
                {
                    double[] p = { first.X, first.Y };
                    double[] q = { second.X, second.Y };
                    double sweep = DxfDynamicProperties.Sweep(o, p, q);
                    bool clockwise = Math.Abs(2.0 * Math.PI - sweep - value) <= 1E-6;

                    if (!clockwise && Math.Abs(sweep - value) > 1E-6)
                    {
                        continue;
                    }

                    GeoPoint3 start = clockwise ? second : first;
                    double middle = Math.Atan2(start.Y - vertex.Y, start.X - vertex.X) + value / 2.0;
                    GeoPoint3 on = stale
                        ? new GeoPoint3(vertex.X + arc.X * Math.Cos(middle), vertex.Y + arc.X * Math.Sin(middle), 0.0)
                        : new GeoPoint3(arc.X, arc.Y, 0.0);

                    if (
                        !stale
                        && (
                            clockwise
                                ? DxfDynamicProperties.Sweep(o, q, through) > value
                                : DxfDynamicProperties.Sweep(o, p, through) > value
                        )
                    )
                    {
                        continue;
                    }

                    GeoPoint3 kept = secondStands ? second : first,
                        turned = secondStands ? first : second;
                    var measure = new Measure
                    {
                        Base = kept,
                        End = turned,
                        Vertex = vertex,
                        Arc = on,
                        Value = degrees,
                        Way = new GeoVector3(vertex.Y - turned.Y, turned.X - vertex.X, 0.0),
                    };

                    if (!stale)
                    {
                        return measure;
                    }

                    // Of two equally near, the first stands.
                    if (Math.Cos(middle - way) > near + 1E-9)
                    {
                        nearest = measure;
                        near = Math.Cos(middle - way);
                    }
                }
            }

            if (nearest != null)
            {
                return nearest;
            }

            throw new NotSupportedException(
                "The dimensional constraint "
                    + variable.Name
                    + " is an angle whose arms cannot be told from its dimension."
            );

            // How far a line's ends stand off the constraint's first line, its direction taken into account.
            double Off(GeoPoint3 start, GeoPoint3 end) => OffOf(from, to, start, end);

            double OffOf(GeoPoint2 begin, GeoPoint2 finish, GeoPoint3 start, GeoPoint3 end)
            {
                double dx = finish.X - begin.X,
                    dy = finish.Y - begin.Y,
                    length = Math.Sqrt(dx * dx + dy * dy);
                return (
                        Math.Abs((start.X - begin.X) * dy - (start.Y - begin.Y) * dx)
                        + Math.Abs((end.X - begin.X) * dy - (end.Y - begin.Y) * dx)
                    ) / length;
            }

            // The ends of a line a way from the vertex: the farther each way, where there is one.
            IEnumerable<GeoPoint3> Arms(GeoPoint3 start, GeoPoint3 end)
            {
                var ends = new[] { start, end }
                    .Select(e => new GeoPoint3(e.X, e.Y, 0.0))
                    .Where(e => e.DistanceTo(vertex) > Tolerance.Default.EqualPoint)
                    .OrderByDescending(e => e.DistanceTo(vertex))
                    .ToList();

                if (ends.Count == 0)
                {
                    yield break;
                }

                GeoPoint3 far = ends[0];
                yield return far;
                int other = ends.FindIndex(e =>
                    (e.X - vertex.X) * (far.X - vertex.X) + (e.Y - vertex.Y) * (far.Y - vertex.Y) < 0.0
                );

                // A line that ends at the vertex, or before it, is followed the other way by a point of its own.
                yield return other >= 0 ? ends[other] : new GeoPoint3(2 * vertex.X - far.X, 2 * vertex.Y - far.Y, 0.0);
            }
        }

        // A point of a DIMENSION's definition (10, 15 and so on, the two codes ten and twenty above).
        private static GeoPoint3 DefinedAt(DxfItem dimension, int code)
        {
            double[] at = DxfDynamicProperties.PointOf(dimension.Groups.ToList(), code);
            return at == null ? default(GeoPoint3) : new GeoPoint3(at[0], at[1], at[2]);
        }

        // The variable of a dimensional constraint of a name that a DIMENSION draws, no constraint parameter's.
        private static DxfConstraintSheet.Variable Dimensional(
            DxfBlockTableRecord block,
            DxfConstraintSheet sheet,
            List<DxfConstraintSheet.Variable> variables,
            string name,
            out DxfItem drawn
        )
        {
            DxfConstraintSheet.Variable found = variables.Find(v =>
                v.Text == null && string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase)
            );
            drawn = found == null ? null : sheet.DimensionDrawing(found.Item);
            Guard.Argument(
                drawn != null,
                nameof(name),
                "The block " + block.Name + " has no dimensional constraint named " + name + "."
            );
            return found;
        }
    }
}
