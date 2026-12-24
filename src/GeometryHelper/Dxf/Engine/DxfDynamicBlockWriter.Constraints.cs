using System;
using System.Collections.Generic;
using System.Globalization;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// Writes the constraint parameters and geometric constraints of a dynamic block, as AutoCAD 2021's BCPARAMETER and
    /// GEOMCONSTRAINT wrote them: the block's associative network and constraint group (<see cref="DxfConstraintSheet"/>), a
    /// parameter's node in the evaluation graph with its grips, and the node that stands for the network there.
    /// </summary>
    internal static partial class DxfDynamicBlockWriter
    {
        // The version of the object of a constraint parameter's node, its grip and the network's proxy (98 and 99).
        private const string ConstraintMinor = "174";

        /// <summary>A point, or a piece of geometry, a constraint is put on, resolved in the block's plane.</summary>
        private sealed class Spot
        {
            internal DxfEntity Entity;
            internal int Segment = -1; // of a polyline
            internal int Type = DxfConstraintReference.Whole;
            internal GeoPoint2 At; // a point's own place; a line's start, a circle's centre
            internal GeoPoint2 To; // a line's end
            internal double Radius;

            internal bool IsPoint => Type != DxfConstraintReference.Whole;

            internal bool IsLine => !IsPoint && (Entity is DxfLine || Entity is DxfPolyline);

            internal bool IsRound => !IsPoint && (Entity is DxfArc || Entity is DxfCircle);
        }

        /// <summary>
        /// Writes a constraint parameter: the geometry of its two points and their points in the constraint group, the variable of
        /// its value with the group's dependency on it, the parameter's node, the group's dependency on the parameter, the distance
        /// that ties the four, its grips and their edges. Everything is checked before anything is written.
        /// </summary>
        internal static DxfBlockConstraintParameter AddConstraint(
            DxfBlockTableRecord block,
            DxfConstraintParameterType type,
            string name,
            string description,
            DxfConstraintReference basePoint,
            DxfConstraintReference endPoint,
            double labelOffset,
            DxfBlockParameterValueSet valueSet,
            int grips
        )
        {
            Spot first = Resolve(block, basePoint, nameof(basePoint));
            Spot second = Resolve(block, endPoint, nameof(endPoint));
            Guard.Argument(first.IsPoint, nameof(basePoint), "A constraint parameter is put between two points.");
            Guard.Argument(second.IsPoint, nameof(endPoint), "A constraint parameter is put between two points.");
            double dx = second.At.X - first.At.X;
            double dy = second.At.Y - first.At.Y;
            double distance =
                type == DxfConstraintParameterType.Horizontal ? Math.Abs(dx)
                : type == DxfConstraintParameterType.Vertical ? Math.Abs(dy)
                : Math.Sqrt(dx * dx + dy * dy);

            if (!(distance > Tolerance.Default.EqualPoint))
            {
                throw new ArgumentException(
                    "The points of a constraint parameter are apart along what it measures, beyond the point tolerance.",
                    nameof(endPoint)
                );
            }

            if (valueSet != null && !valueSet.Holds(distance))
            {
                throw new ArgumentException(
                    "The value set "
                        + (valueSet.IsList ? "lists" : "steps through")
                        + " no distance of "
                        + distance.ToString("R", CultureInfo.InvariantCulture)
                        + ", the block's own between the two points.",
                    nameof(valueSet)
                );
            }

            DxfConstraintSheet sheet = DxfConstraintSheet.Of(block);
            HashSet<string> taken = Graph.ElementNames(block);

            foreach (DxfItem variable in sheet.Variables())
            {
                taken.Add(
                    DxfReader.NameOf(
                        DxfDynamicProperties.Text(DxfDynamicProperties.Section(variable.Groups, "AcDbAssocVariable"), 1)
                            ?? string.Empty
                    )
                );
            }

            if (taken.Contains(name))
            {
                throw new ArgumentException(
                    "The block " + block.Name + " has a parameter, an action or a variable named " + name + " already.",
                    nameof(name)
                );
            }

            // The way the distance is measured, from the second point to the first, as AutoCAD writes it.
            double[] along =
                type == DxfConstraintParameterType.Horizontal ? new double[] { -Math.Sign(dx), 0 }
                : type == DxfConstraintParameterType.Vertical ? new double[] { 0, -Math.Sign(dy) }
                : null;
            Refuse(block, sheet, first, second, along);

            Graph graph = Graph.Of(block);
            DxfFile file = graph.File;
            DxfConstraintSheet.Node from = Ensure(sheet, first);
            DxfConstraintSheet.Node to = Ensure(sheet, second);
            string value = sheet.AddVariable(name, distance);
            var start = new GeoPoint3(first.At.X, first.At.Y, 0);
            var end = new GeoPoint3(second.At.X, second.At.Y, 0);

            Proxy(graph, block);
            int p = graph.NextId;
            graph.FreeName(name);
            int endGrip = grips > 0 ? p + 1 : 0;
            int baseGrip = grips > 1 ? p + 4 : 0;
            double label =
                type == DxfConstraintParameterType.Horizontal ? Math.Sign(dx) * labelOffset
                : type == DxfConstraintParameterType.Vertical ? -Math.Sign(dy) * labelOffset
                : labelOffset;
            string upper = type.ToString().ToUpperInvariant();
            string subclass = "AcDbBlock" + type + "ConstraintParameter";

            DxfItem parameter = file.AddObject("BLOCK" + upper + "CONSTRAINTPARAMETER", null, b =>
            {
                ConstraintHead(b, graph.Handle, p, name);
                b.Group(100, "AcDbBlockParameter");
                b.Group(280, "1");
                b.Group(281, "0");
                b.Group(100, "AcDbBlock2PtParameter");
                Point(b, 1010, start);
                Point(b, 1011, end);
                b.Group(170, "4");
                b.Group(91, Int(baseGrip));
                b.Group(91, Int(endGrip));
                b.Group(91, "0");
                b.Group(91, "0");
                GripConnection(b, 171, 92, baseGrip, "DisplacementX");
                GripConnection(b, 172, 93, baseGrip, "DisplacementY");
                GripConnection(b, 173, 94, endGrip, "DisplacementX");
                GripConnection(b, 174, 95, endGrip, "DisplacementY");
                b.Group(177, "0");
                b.Group(100, "AcDbBlockConstraintParameter");
                b.Group(330, "0");
                b.Group(100, "AcDbBlockLinearConstraintParameter");
                b.Group(305, name);
                b.Group(306, description);
                b.Group(140, Real(label));
                b.Group(307, string.Empty);
                Values(b, valueSet);
                b.Group(100, subclass);
            });

            graph.Add(p, parameter.Handle);
            string driver = sheet.AddParameterDependency(parameter);
            List<DxfTypedValue> written = file.TailOf(parameter, 0);
            int marker = written.FindIndex(g => g.TypeCode == 100 && g.Value?.Trim() == "AcDbBlockConstraintParameter");
            file.SetValueAt(parameter, marker + 1, driver);
            sheet.Distance(from, to, along, value, driver);
            sheet.Save();

            if (grips > 0)
            {
                GeoVector3 way =
                    type == DxfConstraintParameterType.Horizontal ? new GeoVector3(Math.Sign(dx), 0, 0)
                    : type == DxfConstraintParameterType.Vertical ? new GeoVector3(0, Math.Sign(dy), 0)
                    : start.GetVectorTo(end);
                ConstraintGrip(graph, p, p + 1, "End Grip", end, way, "UpdatedEnd");
                graph.Link(p, p + 2, 1);
                graph.Link(p, p + 3, 1);
                graph.Link(p + 1, p, 2);

                if (grips > 1)
                {
                    var back = new GeoVector3(-way.X, -way.Y, -way.Z);
                    ConstraintGrip(graph, p, p + 4, "Base Grip", start, back, "UpdatedBase");
                    graph.Link(p, p + 5, 1);
                    graph.Link(p, p + 6, 1);
                    graph.Link(p + 4, p, 2);
                }

                file.AddClass("BLOCKLINEARGRIP", "AcDbBlockLinearGrip", 1153);
                file.AddClass("BLOCKGRIPLOCATIONCOMPONENT", "AcDbBlockGripExpr", 1153);
            }

            graph.Write();
            file.AddClass("BLOCK" + upper + "CONSTRAINTPARAMETER", subclass, 1153);
            return new DxfBlockConstraintParameter(
                block,
                type,
                p,
                parameter.Handle,
                name,
                description,
                start,
                end,
                labelOffset,
                valueSet
            );
        }

        /// <summary>Writes a geometric constraint, the geometry it is put on tied into the constraint group where it is not yet.</summary>
        internal static void AddGeometric(
            DxfBlockTableRecord block,
            DxfGeometricConstraintType type,
            IReadOnlyList<DxfConstraintReference> on
        )
        {
            if (type == DxfGeometricConstraintType.Symmetric)
            {
                throw new NotSupportedException(
                    "The library does not work out a symmetric constraint, and writes none."
                );
            }

            if (type < DxfGeometricConstraintType.Coincident || type > DxfGeometricConstraintType.Symmetric)
            {
                throw new ArgumentOutOfRangeException(nameof(type));
            }

            bool single =
                type == DxfGeometricConstraintType.Horizontal
                || type == DxfGeometricConstraintType.Vertical
                || type == DxfGeometricConstraintType.Fix;
            Guard.Argument(
                on.Count == (single ? 1 : 2),
                nameof(on),
                "A " + type + " constraint is put on " + (single ? "one." : "two.")
            );
            var spots = new List<Spot>();

            foreach (DxfConstraintReference reference in on)
            {
                spots.Add(Resolve(block, reference, nameof(on)));
            }

            // The point comes first of a point and what it lies on, the line of a line and what touches it.
            if (
                spots.Count == 2
                && (
                    !spots[0].IsPoint && spots[1].IsPoint
                    || type == DxfGeometricConstraintType.Tangent && spots[0].IsRound && spots[1].IsLine
                )
            )
            {
                spots.Reverse();
            }

            string kind = Kind(type, spots);
            Guard.Argument(kind != null, nameof(on), "A " + type + " constraint is not put on these.");
            Guard.Argument(
                spots.Count == 1
                    || spots[0].Entity != spots[1].Entity
                    || spots[0].Segment != spots[1].Segment
                    || spots[0].IsPoint && spots[1].IsPoint && spots[0].Type != spots[1].Type,
                nameof(on),
                "A constraint is put between two different things."
            );

            if (!Met(type, spots))
            {
                throw new ArgumentException(
                    "The block's geometry does not meet the "
                        + type
                        + " constraint as it stands; move it first, as the library does not move geometry to a constraint.",
                    nameof(on)
                );
            }

            DxfConstraintSheet sheet = DxfConstraintSheet.Of(block);
            var found = new DxfConstraintSheet.Node[spots.Count];

            for (int i = 0; i < spots.Count; i++)
            {
                DxfConstraintSheet.Node geometry = sheet.Geometry(spots[i].Entity, spots[i].Segment);
                found[i] = spots[i].IsPoint ? sheet.Point(geometry, spots[i].Type) : geometry;
            }

            if (sheet.Ties(kind, found))
            {
                throw new InvalidOperationException("The block " + block.Name + " holds this constraint already.");
            }

            Graph graph = Graph.Of(block);
            var nodes = new DxfConstraintSheet.Node[spots.Count];

            for (int i = 0; i < spots.Count; i++)
            {
                nodes[i] = Ensure(sheet, spots[i]);
            }

            // Segments of one polyline are joined as they are tied in: a constraint that joins them again is not written twice.
            if (!sheet.Ties(kind, nodes) && !(kind == "AcPointCoincidenceConstraint" && nodes[0] == nodes[1]))
            {
                if (type == DxfGeometricConstraintType.Horizontal || type == DxfGeometricConstraintType.Vertical)
                {
                    sheet.Level(nodes[0], type == DxfGeometricConstraintType.Vertical);
                }
                else
                {
                    sheet.Constrain(kind, false, nodes);
                }
            }

            sheet.Save();
            Proxy(graph, block);
            graph.Write();
        }

        private static string Kind(DxfGeometricConstraintType type, List<Spot> on)
        {
            Spot a = on[0];
            Spot b = on.Count > 1 ? on[1] : null;

            switch (type)
            {
                case DxfGeometricConstraintType.Coincident:
                    return !a.IsPoint ? null
                        : b.IsPoint ? "AcPointCoincidenceConstraint"
                        : "AcPointCurveConstraint";
                case DxfGeometricConstraintType.Horizontal:
                    return a.IsLine ? "AcHorizontalConstraint" : null;
                case DxfGeometricConstraintType.Vertical:
                    return a.IsLine ? "AcVerticalConstraint" : null;
                case DxfGeometricConstraintType.Parallel:
                    return a.IsLine && b.IsLine ? "AcParallelConstraint" : null;
                case DxfGeometricConstraintType.Perpendicular:
                    return a.IsLine && b.IsLine ? "AcPerpendicularConstraint" : null;
                case DxfGeometricConstraintType.Collinear:
                    return a.IsLine && b.IsLine ? "AcColinearConstraint" : null;
                case DxfGeometricConstraintType.Equal:
                    return a.IsLine && b.IsLine ? "AcEqualLengthConstraint"
                        : a.IsRound && b.IsRound ? "AcEqualRadiusConstraint"
                        : null;
                case DxfGeometricConstraintType.Tangent:
                    return (a.IsLine || a.IsRound) && b.IsRound ? "AcTangentConstraint" : null;
                case DxfGeometricConstraintType.Concentric:
                    return a.IsRound && b.IsRound ? "AcConcentricConstraint" : null;
                default:
                    return a.IsPoint ? "AcFixedConstraint" : null;
            }
        }

        private static bool Met(DxfGeometricConstraintType type, List<Spot> on)
        {
            double near = Tolerance.Default.EqualPoint;
            Spot a = on[0];
            Spot b = on.Count > 1 ? on[1] : null;

            switch (type)
            {
                case DxfGeometricConstraintType.Coincident:
                    return b.IsPoint ? Length(a.At, b.At) <= near
                        : b.IsLine ? Math.Abs(Off(b, a.At)) <= near
                        : Math.Abs(Length(a.At, b.At) - b.Radius) <= near;
                case DxfGeometricConstraintType.Horizontal:
                    return Math.Abs(a.To.Y - a.At.Y) <= near;
                case DxfGeometricConstraintType.Vertical:
                    return Math.Abs(a.To.X - a.At.X) <= near;
                case DxfGeometricConstraintType.Parallel:
                    return Math.Abs(Off(a, b.At) - Off(a, b.To)) <= near;
                case DxfGeometricConstraintType.Perpendicular:
                    return Math.Abs((a.To.X - a.At.X) * (b.To.X - b.At.X) + (a.To.Y - a.At.Y) * (b.To.Y - b.At.Y))
                            / Length(a.At, a.To)
                        <= near;
                case DxfGeometricConstraintType.Collinear:
                    return Math.Abs(Off(a, b.At)) <= near && Math.Abs(Off(a, b.To)) <= near;
                case DxfGeometricConstraintType.Equal:
                    return a.IsLine
                        ? Math.Abs(Length(a.At, a.To) - Length(b.At, b.To)) <= near
                        : Math.Abs(a.Radius - b.Radius) <= near;
                case DxfGeometricConstraintType.Tangent:
                    return a.IsLine
                        ? Math.Abs(Math.Abs(Off(a, b.At)) - b.Radius) <= near
                        : Math.Abs(Length(a.At, b.At) - (a.Radius + b.Radius)) <= near
                            || Math.Abs(Length(a.At, b.At) - Math.Abs(a.Radius - b.Radius)) <= near;
                case DxfGeometricConstraintType.Concentric:
                    return Length(a.At, b.At) <= near;
                default:
                    return true;
            }
        }

        private static double Length(GeoPoint2 a, GeoPoint2 b) =>
            Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));

        /// <summary>How far a point lies off the straight line of a piece of line, to its left.</summary>
        private static double Off(Spot line, GeoPoint2 point) =>
            ((line.To.X - line.At.X) * (point.Y - line.At.Y) - (line.To.Y - line.At.Y) * (point.X - line.At.X))
            / Length(line.At, line.To);

        private static DxfConstraintSheet.Node Ensure(DxfConstraintSheet sheet, Spot spot)
        {
            DxfConstraintSheet.Node geometry = sheet.Ensure(spot.Entity, spot.Segment);
            return spot.IsPoint ? sheet.Attach(geometry, spot.Type) : geometry;
        }

        /// <summary>Refuses a distance the block's constraints fix already, as AutoCAD refuses one that over-constrains.</summary>
        private static void Refuse(
            DxfBlockTableRecord block,
            DxfConstraintSheet sheet,
            Spot first,
            Spot second,
            double[] along
        )
        {
            DxfConstraintSheet.Node from = Held(first, out int a);
            DxfConstraintSheet.Node to = Held(second, out int b);

            if (
                from != null
                && to != null
                && DxfBlockConstraints.Of(block) is DxfBlockConstraints held
                && held.Determines(sheet.Group, from.Id, a, to.Id, b, along)
            )
            {
                throw new InvalidOperationException(
                    "The constraints of the block "
                        + block.Name
                        + " fix this distance already: a parameter on it would over-constrain the block."
                );
            }

            // The geometry the group holds a point by: of a vertex of a polyline whose segment ahead it does not, the one behind.
            DxfConstraintSheet.Node Held(Spot spot, out int type)
            {
                type = spot.Type;
                DxfConstraintSheet.Node node = sheet.Geometry(spot.Entity, spot.Segment);

                if (
                    node == null
                    && type == DxfConstraintReference.Start
                    && spot.Entity is DxfPolyline polyline
                    && (spot.Segment > 0 || polyline.Closed)
                )
                {
                    type = DxfConstraintReference.End;
                    node = sheet.Geometry(
                        polyline,
                        spot.Segment > 0 ? spot.Segment - 1 : polyline.NumberOfVertices - 1
                    );
                }

                return node;
            }
        }

        private static Spot Resolve(DxfBlockTableRecord block, DxfConstraintReference reference, string argument)
        {
            if (reference == null)
            {
                throw new ArgumentNullException(argument);
            }

            DxfEntity entity = reference.Entity;
            Guard.Argument(
                !entity.IsErased && entity.Handle != null && DxfDatabase.SameHandle(entity.OwnerHandle, block.Handle),
                argument,
                "A constraint is put on entities of the block " + block.Name + " itself."
            );
            var spot = new Spot { Entity = entity, Type = reference.Point };
            double near = Tolerance.Default.EqualPoint;

            if (entity is DxfPolyline polyline)
            {
                Flat(
                    Math.Abs(polyline.Elevation) <= near && polyline.Normal.Z > 0 && Upright(polyline.Normal),
                    argument
                );
                int count = polyline.Closed ? polyline.NumberOfVertices : polyline.NumberOfVertices - 1;
                spot.Segment = reference.SegmentIndex;

                if (reference.IsVertex)
                {
                    // A vertex is the start of the segment from it, or the end of the one to it where that is an arc or none.
                    int index = reference.SegmentIndex;
                    bool ahead = index < count && Straight(polyline, index);
                    spot.Segment =
                        ahead ? index
                        : index > 0 ? index - 1
                        : polyline.Closed ? count - 1
                        : -1;
                    spot.Type = ahead ? DxfConstraintReference.Start : DxfConstraintReference.End;
                }

                Guard.Argument(
                    spot.Segment >= 0 && spot.Segment < count && Straight(polyline, spot.Segment),
                    argument,
                    "A constraint is put on a straight segment of a polyline, or a vertex of one."
                );
                DxfConstraintSheet.Ends(polyline, spot.Segment, out GeoPoint2 start, out GeoPoint2 end);
                Guard.Argument(Length(start, end) > near, argument, "A segment of no length holds no constraint.");
                spot.At = spot.Type == DxfConstraintReference.End ? end : start;
                spot.To = end;
                return spot;
            }

            if (entity is DxfLine line)
            {
                Flat(Math.Abs(line.StartPoint.Z) <= near && Math.Abs(line.EndPoint.Z) <= near, argument);
                DxfConstraintSheet.Ends(line, -1, out GeoPoint2 start, out GeoPoint2 end);
                Guard.Argument(Length(start, end) > near, argument, "A line of no length holds no constraint.");
                spot.At =
                    spot.Type == DxfConstraintReference.End ? end
                    : spot.Type == DxfConstraintReference.Middle
                        ? new GeoPoint2((start.X + end.X) / 2, (start.Y + end.Y) / 2)
                    : start;
                spot.To = end;
                return spot;
            }

            if (entity is DxfArc arc)
            {
                Flat(Math.Abs(arc.Center.Z) <= near && Upright(arc.Normal), argument);
                GeoPoint3 at =
                    spot.Type == DxfConstraintReference.Start ? arc.StartPoint
                    : spot.Type == DxfConstraintReference.End ? arc.EndPoint
                    : arc.Center;
                spot.At = new GeoPoint2(at.X, at.Y);
                spot.Radius = arc.Radius;
                return spot;
            }

            var circle = entity as DxfCircle;
            Guard.Argument(
                circle != null,
                argument,
                "A constraint is put on a line, an arc, a circle or a polyline, not a " + entity.DxfName + "."
            );
            Flat(Math.Abs(circle.Center.Z) <= near && Upright(circle.Normal), argument);
            spot.At = new GeoPoint2(circle.Center.X, circle.Center.Y);
            spot.Radius = circle.Radius;
            return spot;

            void Flat(bool flat, string of) =>
                Guard.Argument(flat, of, "A constraint is put on geometry in the block's own xy plane.");
        }

        private static bool Upright(GeoVector3 normal) =>
            normal.Z > 0
            && Math.Abs(normal.X) <= Tolerance.Default.EqualVector
            && Math.Abs(normal.Y) <= Tolerance.Default.EqualVector;

        private static bool Straight(DxfPolyline polyline, int segment) =>
            Math.Abs(polyline.GetBulgeAt(segment)) <= Tolerance.Default.EqualVector;

        private static void Proxy(Graph graph, DxfBlockTableRecord block)
        {
            if (Has(block, "ACDB_DYNAMICBLOCKPROXYNODE"))
            {
                return;
            }

            int id = graph.NextId;
            DxfItem proxy = graph.File.AddObject("ACDB_DYNAMICBLOCKPROXYNODE", null, b =>
            {
                b.Group(330, graph.Handle);
                b.Group(100, "AcDbEvalExpr");
                b.Group(90, Int(id));
                b.Group(98, Major);
                b.Group(99, ConstraintMinor);
            });
            graph.Add(id, proxy.Handle);
            graph.File.AddClass("ACDB_DYNAMICBLOCKPROXYNODE", "AcDbDynamicBlockProxyNode", 1153);
        }

        private static void ConstraintHead(DxfFile.Builder b, string graph, int id, string element)
        {
            b.Group(330, graph);
            b.Group(100, "AcDbEvalExpr");
            b.Group(90, Int(id));
            b.Group(98, Major);
            b.Group(99, ConstraintMinor);
            b.Group(100, "AcDbBlockElement");
            b.Group(300, element);
            b.Group(98, Major);
            b.Group(99, ConstraintMinor);
            b.Group(1071, "0");
        }

        /// <summary>The connections of a parameter's point to its grip: none (0), or one with the grip's id and what it gives.</summary>
        private static void GripConnection(DxfFile.Builder b, int count, int node, int grip, string connection)
        {
            if (grip == 0)
            {
                b.Group(count, "0");
                return;
            }

            Connection(b, count, node, grip, connection);
        }

        /// <summary>A linear grip of a constraint parameter and its two location components, each of its own value.</summary>
        private static void ConstraintGrip(
            Graph graph,
            int parameter,
            int id,
            string name,
            GeoPoint3 at,
            GeoVector3 way,
            string connection
        )
        {
            DxfItem grip = graph.File.AddObject("BLOCKLINEARGRIP", null, b =>
            {
                ConstraintHead(b, graph.Handle, id, name);
                b.Group(100, "AcDbBlockGrip");
                b.Group(91, Int(id + 1));
                b.Group(92, Int(id + 2));
                Point(b, 1010, at);
                b.Group(280, "1");
                b.Group(93, "-1");
                b.Group(100, "AcDbBlockLinearGrip");
                b.Group(140, Real(way.X));
                b.Group(141, Real(way.Y));
                b.Group(142, Real(way.Z));
            });
            graph.Add(id, grip.Handle);
            Component(graph, parameter, id + 1, Real(at.X), connection + "X");
            Component(graph, parameter, id + 2, Real(at.Y), connection + "Y");
        }

        private sealed partial class Graph
        {
            /// <summary>The names of the elements of a block's graph, read without changing the drawing; none where it has no graph.</summary>
            internal static HashSet<string> ElementNames(DxfBlockTableRecord block)
            {
                DxfItem item = DxfDynamicProperties.Entry(block.ExtensionDictionary, "ACAD_ENHANCEDBLOCK")?.Item;

                if (item == null || item.Type != "ACAD_EVALUATION_GRAPH")
                {
                    return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                }

                var graph = new Graph(block.File, item);
                graph.Read();
                return graph._names;
            }
        }
    }
}
