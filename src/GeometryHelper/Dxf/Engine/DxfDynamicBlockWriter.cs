using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// Writes the parameters and actions of a dynamic block made in code, in the form AutoCAD writes them and AutoCAD 2021 read
    /// back as dynamic (plugin v17): the BLOCK_RECORD's extended data (AcDbDynamicBlockTrueName, AcDbDynamicBlockGUID,
    /// AcDbBlockRepETag) and extension dictionary (ACAD_ENHANCEDBLOCK naming the ACAD_EVALUATION_GRAPH,
    /// AcDbDynamicBlockRoundTripPurgePreventer), a tag of AcDbBlockRepETag on each entity of the block, the nodes of the graph
    /// with their edges, and the classes in the CLASSES section.
    /// </summary>
    internal static partial class DxfDynamicBlockWriter
    {
        // The version of each node's object (98 and 99 of AcDbEvalExpr and AcDbBlockElement), as AutoCAD's files of R2010 hold it.
        private const string Major = "33";
        private const string Minor = "197";

        // The value of a grip location component of an end grip before AutoCAD evaluates it, as AutoCAD writes it.
        private const string Unset = "1.797693134862314E+99";

        /// <summary>
        /// Writes a linear parameter with its two grips, each with its two location components: seven nodes, and the six edges
        /// AutoCAD writes for them (the parameter to each component, each grip to the parameter).
        /// </summary>
        internal static DxfBlockLinearParameter AddLinear(
            DxfBlockTableRecord block,
            string name,
            string description,
            GeoPoint3 basePoint,
            GeoPoint3 endPoint,
            double labelOffset,
            DxfBlockParameterValueSet valueSet
        )
        {
            Graph graph = Graph.Of(block);
            DxfFile file = graph.File;
            int p = graph.NextId;
            string element = graph.FreeName("Linear");
            GeoVector3 along = basePoint.GetVectorTo(endPoint);

            DxfItem parameter = file.AddObject("BLOCKLINEARPARAMETER", null, b =>
            {
                Head(b, graph.Handle, p, element);
                b.Group(100, "AcDbBlockParameter");
                b.Group(280, "1");
                b.Group(281, "0");
                b.Group(100, "AcDbBlock2PtParameter");
                Point(b, 1010, basePoint);
                Point(b, 1011, endPoint);
                b.Group(170, "4");
                b.Group(91, Int(p + 4));
                b.Group(91, Int(p + 1));
                b.Group(91, "0");
                b.Group(91, "0");
                Connection(b, 171, 92, p + 4, "DisplacementX");
                Connection(b, 172, 93, p + 4, "DisplacementY");
                Connection(b, 173, 94, p + 1, "DisplacementX");
                Connection(b, 174, 95, p + 1, "DisplacementY");
                b.Group(177, "0");
                b.Group(100, "AcDbBlockLinearParameter");
                b.Group(305, name);
                b.Group(306, description);
                b.Group(140, Real(labelOffset));
                b.Group(307, string.Empty);
                Values(b, valueSet);
            });

            // The label stands off the middle of the line to its left, looking from the base to the end, by the offset.
            double flat = Math.Sqrt(along.X * along.X + along.Y * along.Y);
            GeoPoint3 middle = basePoint.GetMiddlePoint(endPoint);
            GeoPoint3 label =
                flat > 0.0
                    ? new GeoPoint3(
                        middle.X - along.Y / flat * labelOffset,
                        middle.Y + along.X / flat * labelOffset,
                        middle.Z
                    )
                    : middle;
            DxfDBObject.OfObject(parameter).XData = new[]
            {
                new DxfTypedValue(1001, "ACAUTHENVIRON"),
                new DxfTypedValue(1010, Real(label.X)),
                new DxfTypedValue(1020, Real(label.Y)),
                new DxfTypedValue(1030, Real(label.Z)),
            };

            graph.Add(p, parameter.Handle);
            Grip(graph, p, p + 1, "End Grip", endPoint, along, Unset, "UpdatedEnd");
            Grip(
                graph,
                p,
                p + 4,
                "Base Grip",
                basePoint,
                new GeoVector3(-along.X, -along.Y, -along.Z),
                "0.0",
                "UpdatedBase"
            );
            graph.Link(p, p + 2, 1);
            graph.Link(p, p + 3, 1);
            graph.Link(p + 1, p, 2);
            graph.Link(p, p + 5, 1);
            graph.Link(p, p + 6, 1);
            graph.Link(p + 4, p, 2);
            graph.Write();

            file.AddClass("BLOCKLINEARPARAMETER", "AcDbBlockLinearParameter", 1153);
            file.AddClass("BLOCKLINEARGRIP", "AcDbBlockLinearGrip", 1153);
            file.AddClass("BLOCKGRIPLOCATIONCOMPONENT", "AcDbBlockGripExpr", 1153);
            return new DxfBlockLinearParameter(
                block,
                p,
                parameter.Handle,
                name,
                description,
                basePoint,
                endPoint,
                labelOffset,
                valueSet
            );
        }

        /// <summary>
        /// Writes a point parameter with its grip and the grip's two location components: four nodes, and the three edges
        /// AutoCAD writes for them (the parameter to each component, the grip to the parameter), as AutoCAD saved the point
        /// parameter of ACadSharp's sample; the label at the point.
        /// </summary>
        internal static DxfBlockPointParameter AddPoint(
            DxfBlockTableRecord block,
            string name,
            string description,
            GeoPoint3 location
        )
        {
            Graph graph = Graph.Of(block);
            DxfFile file = graph.File;
            int p = graph.NextId;
            string element = graph.FreeName("Point");

            DxfItem parameter = file.AddObject("BLOCKPOINTPARAMETER", null, b =>
            {
                Head(b, graph.Handle, p, element);
                b.Group(100, "AcDbBlockParameter");
                b.Group(280, "1");
                b.Group(281, "0");
                b.Group(100, "AcDbBlock1PtParameter");
                Point(b, 1010, location);
                b.Group(93, Int(p + 1));
                b.Group(170, "1");
                b.Group(91, Int(p + 1));
                b.Group(301, "DisplacementX");
                b.Group(171, "1");
                b.Group(92, Int(p + 1));
                b.Group(302, "DisplacementY");
                b.Group(100, "AcDbBlockPointParameter");
                b.Group(303, name);
                b.Group(304, description);
                Point(b, 1011, location);
            });

            Environ(parameter, location);
            graph.Add(p, parameter.Handle);
            GripOf(graph, "BLOCKXYGRIP", "AcDbBlockXYGrip", p + 1, "Grip", location, "1", null);
            Components(graph, p, p + 1, "0.0", "Updated");
            graph.Link(p, p + 2, 1);
            graph.Link(p, p + 3, 1);
            graph.Link(p + 1, p, 2);
            graph.Write();

            file.AddClass("BLOCKPOINTPARAMETER", "AcDbBlockPointParameter", 1153);
            file.AddClass("BLOCKXYGRIP", "AcDbBlockXYGrip", 1153);
            file.AddClass("BLOCKGRIPLOCATIONCOMPONENT", "AcDbBlockGripExpr", 1153);
            return new DxfBlockPointParameter(block, p, parameter.Handle, name, description, location);
        }

        /// <summary>
        /// Writes a rotation parameter with its grip at the end point and the grip's two location components: four nodes, and
        /// the three edges AutoCAD writes for them, as AutoCAD saved the rotation parameter of ACadSharp's sample: the end point
        /// at the radius and the angle from the base point, the base angle point at the radius along the block's x axis, the
        /// angle's value set (96, 141 to 144, 175), of none the flags 3, nought to a whole turn.
        /// </summary>
        internal static DxfBlockRotationParameter AddRotation(
            DxfBlockTableRecord block,
            string name,
            string description,
            GeoPoint3 basePoint,
            double radius,
            double angle,
            DxfBlockParameterValueSet valueSet
        )
        {
            Graph graph = Graph.Of(block);
            DxfFile file = graph.File;
            int p = graph.NextId;
            string element = graph.FreeName("Rotation");
            var endPoint = new GeoPoint3(
                basePoint.X + radius * Math.Cos(angle),
                basePoint.Y + radius * Math.Sin(angle),
                basePoint.Z
            );
            var baseAngle = new GeoPoint3(basePoint.X + radius, basePoint.Y, basePoint.Z);

            DxfItem parameter = file.AddObject("BLOCKROTATIONPARAMETER", null, b =>
            {
                Head(b, graph.Handle, p, element);
                b.Group(100, "AcDbBlockParameter");
                b.Group(280, "1");
                b.Group(281, "0");
                b.Group(100, "AcDbBlock2PtParameter");
                Point(b, 1010, basePoint);
                Point(b, 1011, endPoint);
                b.Group(170, "4");
                b.Group(91, "0");
                b.Group(91, Int(p + 1));
                b.Group(91, "0");
                b.Group(91, "0");
                b.Group(171, "0");
                b.Group(172, "0");
                Connection(b, 173, 94, p + 1, "DisplacementX");
                Connection(b, 174, 95, p + 1, "DisplacementY");
                b.Group(177, "0");
                b.Group(100, "AcDbBlockRotationParameter");
                b.Group(305, name);
                b.Group(306, description);
                Point(b, 1011, baseAngle);
                b.Group(140, "0.0");
                b.Group(307, string.Empty);
                Values(b, 96, 141, 175, valueSet, "3", "0.0", Real(2.0 * Math.PI));
            });

            Environ(parameter, baseAngle);
            graph.Add(p, parameter.Handle);
            GripOf(graph, "BLOCKROTATIONGRIP", "AcDbBlockRotationGrip", p + 1, "Grip", endPoint, "0", null);
            Components(graph, p, p + 1, Unset, "UpdatedEnd");
            graph.Link(p, p + 2, 1);
            graph.Link(p, p + 3, 1);
            graph.Link(p + 1, p, 2);
            graph.Write();

            file.AddClass("BLOCKROTATIONPARAMETER", "AcDbBlockRotationParameter", 1153);
            file.AddClass("BLOCKROTATIONGRIP", "AcDbBlockRotationGrip", 1153);
            file.AddClass("BLOCKGRIPLOCATIONCOMPONENT", "AcDbBlockGripExpr", 1153);
            return new DxfBlockRotationParameter(
                block,
                p,
                parameter.Handle,
                name,
                description,
                basePoint,
                radius,
                angle,
                valueSet
            );
        }

        /// <summary>
        /// Writes a flip parameter with its grip and the grip's three components (the state, the base point's x and y): five
        /// nodes, and the four edges AutoCAD writes for them, as AutoCAD saved the flip parameter of ACadSharp's sample: the
        /// reflection line from the base point to the end point, the states labelled Not flipped and Flipped, the label and
        /// the grip at the line's end point.
        /// </summary>
        internal static DxfBlockFlipParameter AddFlip(
            DxfBlockTableRecord block,
            string name,
            string description,
            GeoPoint3 basePoint,
            GeoPoint3 endPoint
        )
        {
            Graph graph = Graph.Of(block);
            DxfFile file = graph.File;
            int p = graph.NextId;
            string element = graph.FreeName("Flip");
            GeoVector3 along = basePoint.GetVectorTo(endPoint);

            DxfItem parameter = file.AddObject("BLOCKFLIPPARAMETER", null, b =>
            {
                Head(b, graph.Handle, p, element);
                b.Group(100, "AcDbBlockParameter");
                b.Group(280, "1");
                b.Group(281, "0");
                b.Group(100, "AcDbBlock2PtParameter");
                Point(b, 1010, basePoint);
                Point(b, 1011, endPoint);
                b.Group(170, "4");
                b.Group(91, Int(p + 1));
                b.Group(91, "0");
                b.Group(91, "0");
                b.Group(91, "0");
                b.Group(171, "0");
                b.Group(172, "0");
                b.Group(173, "0");
                b.Group(174, "0");
                b.Group(177, "0");
                b.Group(100, "AcDbBlockFlipParameter");
                b.Group(305, name);
                b.Group(306, description);
                b.Group(307, "Not flipped");
                b.Group(308, "Flipped");
                Point(b, 1012, endPoint);
                b.Group(309, "UpdatedFlip");
                b.Group(96, Int(p + 1)); // the grip's node, as AutoCAD 2021 wrote 27 and 50 for the flips of its Door sample
            });

            Environ(parameter, endPoint);
            graph.Add(p, parameter.Handle);
            GripOf(
                graph,
                "BLOCKFLIPGRIP",
                "AcDbBlockFlipGrip",
                p + 1,
                "Grip",
                endPoint,
                "0",
                b =>
                {
                    b.Group(140, Real(along.X));
                    b.Group(141, Real(along.Y));
                    b.Group(142, Real(along.Z));
                    b.Group(93, Int(p + 2));
                },
                p + 3,
                p + 4
            );

            DxfItem state = file.AddObject("BLOCKGRIPLOCATIONCOMPONENT", null, b =>
            {
                Head(b, graph.Handle, p + 2, null);
                b.Group(1, string.Empty);
                b.Group(70, "70");
                b.Group(70, "0");
                b.Group(100, "AcDbBlockGripExpr");
                b.Group(91, Int(p));
                b.Group(300, "UpdatedFlip");
            });

            graph.Add(p + 2, state.Handle);
            Component(graph, p, p + 3, "0.0", "UpdatedBaseX");
            Component(graph, p, p + 4, "0.0", "UpdatedBaseY");
            graph.Link(p, p + 3, 1);
            graph.Link(p, p + 4, 1);
            graph.Link(p, p + 2, 1);
            graph.Link(p + 1, p, 1);
            graph.Write();

            file.AddClass("BLOCKFLIPPARAMETER", "AcDbBlockFlipParameter", 1153);
            file.AddClass("BLOCKFLIPGRIP", "AcDbBlockFlipGrip", 1153);
            file.AddClass("BLOCKGRIPLOCATIONCOMPONENT", "AcDbBlockGripExpr", 1153);
            return new DxfBlockFlipParameter(block, p, parameter.Handle, name, description, basePoint, endPoint);
        }

        /// <summary>
        /// Writes an XY parameter with its four grips (the end, the base, base x with end y, end x with base y), each with its
        /// two location components: thirteen nodes, and the twelve edges AutoCAD writes for them, as AutoCAD saved the XY
        /// parameter of ACadSharp's sample: the labels of y and x at 305 and 306, their descriptions at 307 and 308, the label
        /// offsets nought, the value set of y (97, 146 to 149, 176) and then of x (96, 142 to 145, 175), of none the flags 1.
        /// </summary>
        internal static DxfBlockXYParameter AddXY(
            DxfBlockTableRecord block,
            string xName,
            string xDescription,
            string yName,
            string yDescription,
            GeoPoint3 basePoint,
            GeoPoint3 endPoint,
            DxfBlockParameterValueSet xValueSet,
            DxfBlockParameterValueSet yValueSet
        )
        {
            Graph graph = Graph.Of(block);
            DxfFile file = graph.File;
            int p = graph.NextId;
            string element = graph.FreeName("XY");

            DxfItem parameter = file.AddObject("BLOCKXYPARAMETER", null, b =>
            {
                Head(b, graph.Handle, p, element);
                b.Group(100, "AcDbBlockParameter");
                b.Group(280, "1");
                b.Group(281, "0");
                b.Group(100, "AcDbBlock2PtParameter");
                Point(b, 1010, basePoint);
                Point(b, 1011, endPoint);
                b.Group(170, "4");
                b.Group(91, Int(p + 4));
                b.Group(91, Int(p + 1));
                b.Group(91, Int(p + 7));
                b.Group(91, Int(p + 10));
                Connections(b, 171, 92, p + 4, p + 7, "DisplacementX");
                Connections(b, 172, 93, p + 4, p + 10, "DisplacementY");
                Connections(b, 173, 94, p + 1, p + 10, "DisplacementX");
                Connections(b, 174, 95, p + 1, p + 7, "DisplacementY");
                b.Group(177, "0");
                b.Group(100, "AcDbBlockXYParameter");
                b.Group(305, yName);
                b.Group(306, xName);
                b.Group(307, yDescription);
                b.Group(308, xDescription);
                b.Group(141, "0.0");
                b.Group(140, "0.0");
                b.Group(309, string.Empty);
                Values(b, 97, 146, 176, yValueSet, "1", "0.0", "0.0");
                b.Group(410, string.Empty);
                Values(b, 96, 142, 175, xValueSet, "1", "0.0", "0.0");
            });

            Environ(parameter, endPoint);
            graph.Add(p, parameter.Handle);
            GripOf(graph, "BLOCKXYGRIP", "AcDbBlockXYGrip", p + 1, "End Grip", endPoint, "1", null);
            Components(graph, p, p + 1, Unset, "UpdatedEnd");
            GripOf(graph, "BLOCKXYGRIP", "AcDbBlockXYGrip", p + 4, "Base Grip", basePoint, "1", null);
            Components(graph, p, p + 4, "0.0", "UpdatedBase");
            GripOf(
                graph,
                "BLOCKXYGRIP",
                "AcDbBlockXYGrip",
                p + 7,
                "BaseX-EndY Grip",
                new GeoPoint3(basePoint.X, endPoint.Y, basePoint.Z),
                "1",
                null
            );
            Component(graph, p, p + 8, "0.0", "UpdatedBaseX");
            Component(graph, p, p + 9, Unset, "UpdatedEndY");
            GripOf(
                graph,
                "BLOCKXYGRIP",
                "AcDbBlockXYGrip",
                p + 10,
                "BaseY-EndX Grip",
                new GeoPoint3(endPoint.X, basePoint.Y, basePoint.Z),
                "1",
                null
            );
            Component(graph, p, p + 11, Unset, "UpdatedEndX");
            Component(graph, p, p + 12, "0.0", "UpdatedBaseY");

            for (int grip = p + 1; grip <= p + 10; grip += 3)
            {
                graph.Link(p, grip + 1, 1);
                graph.Link(p, grip + 2, 1);
                graph.Link(grip, p, 2);
            }

            graph.Write();
            file.AddClass("BLOCKXYPARAMETER", "AcDbBlockXYParameter", 1153);
            file.AddClass("BLOCKXYGRIP", "AcDbBlockXYGrip", 1153);
            file.AddClass("BLOCKGRIPLOCATIONCOMPONENT", "AcDbBlockGripExpr", 1153);
            return new DxfBlockXYParameter(
                block,
                p,
                parameter.Handle,
                xName,
                xDescription,
                yName,
                yDescription,
                basePoint,
                endPoint,
                xValueSet,
                yValueSet
            );
        }

        /// <summary>
        /// Writes a polar parameter with its two grips, each with its two location components: seven nodes, and the six edges
        /// AutoCAD writes for them, as AutoCAD saved the polar parameter of ACadSharp's sample: the grips and their connections
        /// as a linear parameter's, the label of the distance and of the angle at 305 and 307, their descriptions at 306 and 308,
        /// the label offset (140), the distance's value set (96, 141 to 144, 175), of none the flags 1, and the angle's (97, 145
        /// to 148, 176), of none the flags 3, nought to a whole turn.
        /// </summary>
        internal static DxfBlockPolarParameter AddPolar(
            DxfBlockTableRecord block,
            string distanceName,
            string distanceDescription,
            string angleName,
            string angleDescription,
            GeoPoint3 basePoint,
            GeoPoint3 endPoint,
            double labelOffset,
            DxfBlockParameterValueSet distanceValueSet,
            DxfBlockParameterValueSet angleValueSet
        )
        {
            Graph graph = Graph.Of(block);
            DxfFile file = graph.File;
            int p = graph.NextId;
            string element = graph.FreeName("Polar");
            GeoVector3 along = basePoint.GetVectorTo(endPoint);

            DxfItem parameter = file.AddObject("BLOCKPOLARPARAMETER", null, b =>
            {
                Head(b, graph.Handle, p, element);
                b.Group(100, "AcDbBlockParameter");
                b.Group(280, "1");
                b.Group(281, "0");
                b.Group(100, "AcDbBlock2PtParameter");
                Point(b, 1010, basePoint);
                Point(b, 1011, endPoint);
                b.Group(170, "4");
                b.Group(91, Int(p + 4));
                b.Group(91, Int(p + 1));
                b.Group(91, "0");
                b.Group(91, "0");
                Connection(b, 171, 92, p + 4, "DisplacementX");
                Connection(b, 172, 93, p + 4, "DisplacementY");
                Connection(b, 173, 94, p + 1, "DisplacementX");
                Connection(b, 174, 95, p + 1, "DisplacementY");
                b.Group(177, "0");
                b.Group(100, "AcDbBlockPolarParameter");
                b.Group(305, distanceName);
                b.Group(306, distanceDescription);
                b.Group(307, angleName);
                b.Group(308, angleDescription);
                b.Group(140, Real(labelOffset));
                b.Group(309, string.Empty);
                Values(b, 96, 141, 175, distanceValueSet, "1", "0.0", "0.0");
                b.Group(410, string.Empty);
                Values(b, 97, 145, 176, angleValueSet, "3", "0.0", Real(2.0 * Math.PI));
            });

            // The label stands off the middle of the line to its left, looking from the base to the end, by the offset.
            double flat = Math.Sqrt(along.X * along.X + along.Y * along.Y);
            GeoPoint3 middle = basePoint.GetMiddlePoint(endPoint);
            Environ(
                parameter,
                new GeoPoint3(
                    middle.X - along.Y / flat * labelOffset,
                    middle.Y + along.X / flat * labelOffset,
                    middle.Z
                )
            );
            graph.Add(p, parameter.Handle);
            GripOf(graph, "BLOCKPOLARGRIP", "AcDbBlockPolarGrip", p + 1, "End Grip", endPoint, "1", null);
            Components(graph, p, p + 1, Unset, "UpdatedEnd");
            GripOf(graph, "BLOCKPOLARGRIP", "AcDbBlockPolarGrip", p + 4, "Base Grip", basePoint, "1", null);
            Components(graph, p, p + 4, "0.0", "UpdatedBase");
            graph.Link(p, p + 2, 1);
            graph.Link(p, p + 3, 1);
            graph.Link(p + 1, p, 2);
            graph.Link(p, p + 5, 1);
            graph.Link(p, p + 6, 1);
            graph.Link(p + 4, p, 2);
            graph.Write();

            file.AddClass("BLOCKPOLARPARAMETER", "AcDbBlockPolarParameter", 1153);
            file.AddClass("BLOCKPOLARGRIP", "AcDbBlockPolarGrip", 1153);
            file.AddClass("BLOCKGRIPLOCATIONCOMPONENT", "AcDbBlockGripExpr", 1153);
            return new DxfBlockPolarParameter(
                block,
                p,
                parameter.Handle,
                distanceName,
                distanceDescription,
                angleName,
                angleDescription,
                basePoint,
                endPoint,
                labelOffset,
                distanceValueSet,
                angleValueSet
            );
        }

        /// <summary>
        /// Writes a polar stretch action driven by the end point of a polar parameter, as AutoCAD saved the polar stretch of
        /// ACadSharp's sample and of AutoCAD's own Annotation sample: the entities it stretches (330), its six connections
        /// (EndXDelta, EndYDelta, Base, End, UpdatedBase, UpdatedEnd), its frame of two corners (73, 1011), the entities it turns
        /// only (72, 331), each entity it stretches with the indices of its points inside the frame (74, 332, 75, 76), no codes
        /// (78), the distance multiplier 1 (141) and the angle offset nought (140), and 77 nought; one node, and the edge from the
        /// parameter (of six connections). An entity to turn only is not among the 330s: AutoCAD 2021 turned and moved a tick
        /// named there too, and turned it alone named among the 331s only (plugin D25).
        /// </summary>
        internal static void AddPolarStretch(
            DxfBlockPolarParameter parameter,
            IReadOnlyList<GeoPoint2> frame,
            List<KeyValuePair<DxfEntity, List<int>>> held,
            List<DxfEntity> turned
        )
        {
            // Two points are a rectangle's corners, high then low; more are a crossing polygon's.
            var low = new GeoPoint2(frame.Min(p => p.X), frame.Min(p => p.Y));
            var high = new GeoPoint2(frame.Max(p => p.X), frame.Max(p => p.Y));
            Graph graph = Graph.Of(parameter.Block);
            Known(graph, parameter.Block, parameter.Node, parameter.DistanceName);
            int s = graph.NextId;
            string element = graph.FreeName("Polar Stretch");
            int p = parameter.Node;
            List<DxfEntity> selected = held.ConvertAll(h => h.Key);
            DxfItem action = graph.File.AddObject("BLOCKPOLARSTRETCHACTION", null, b =>
            {
                ActionHead(
                    b,
                    graph,
                    s,
                    element,
                    selected,
                    new GeoPoint3((low.X + high.X) / 2.0, (low.Y + high.Y) / 2.0, 0.0)
                );
                b.Group(100, "AcDbBlockPolarStretchAction");
                b.Group(92, Int(p));
                b.Group(301, "EndXDelta");
                b.Group(93, Int(p));
                b.Group(302, "EndYDelta");
                b.Group(94, Int(p));
                b.Group(303, "Base");
                b.Group(95, Int(p));
                b.Group(304, "End");
                b.Group(96, Int(p));
                b.Group(305, "UpdatedBase");
                b.Group(97, Int(p));
                b.Group(306, "UpdatedEnd");
                b.Group(73, Int(frame.Count));

                foreach (GeoPoint2 point in frame)
                {
                    b.Group(1011, Real(point.X));
                    b.Group(1021, Real(point.Y));
                }

                b.Group(72, Int(turned.Count));
                turned.ForEach(e => b.Group(331, e.Handle));
                b.Group(74, Int(held.Count));

                foreach (KeyValuePair<DxfEntity, List<int>> entity in held)
                {
                    b.Group(332, entity.Key.Handle);
                    b.Group(75, Int(entity.Value.Count));
                    entity.Value.ForEach(i => b.Group(76, Int(i)));
                }

                b.Group(78, "0");
                b.Group(141, "1.0");
                b.Group(140, "0.0");
                b.Group(77, "0");
            });

            graph.Add(s, action.Handle);
            graph.Link(p, s, 6);
            graph.Write();
            graph.File.AddClass("BLOCKPOLARSTRETCHACTION", "AcDbBlockPolarStretchAction", 1153);
        }

        /// <summary>
        /// Writes a stretch action driven by the end point of a linear or an XY parameter (EndXDelta, EndYDelta): its frame of
        /// two corners, each entity with the indices of its points inside the frame, its distance multiplier and angle offset;
        /// one node, and the edge from the parameter.
        /// </summary>
        internal static void AddStretch(
            DxfBlockTableRecord block,
            int node,
            string name,
            IReadOnlyList<GeoPoint2> frame,
            List<KeyValuePair<DxfEntity, List<int>>> held,
            double multiplier,
            double angle,
            List<Taken> carried = null
        )
        {
            // Two points are a rectangle's corners, low then high; more are a crossing polygon's.
            var low = new GeoPoint2(frame.Min(p => p.X), frame.Min(p => p.Y));
            var high = new GeoPoint2(frame.Max(p => p.X), frame.Max(p => p.Y));
            Graph graph = Graph.Of(block);
            Known(graph, block, node, name);
            DxfFile file = graph.File;
            int s = graph.NextId;
            string element = graph.FreeName("Stretch");
            DxfItem action = file.AddObject("BLOCKSTRETCHACTION", null, b =>
            {
                Head(b, graph.Handle, s, element);
                b.Group(100, "AcDbBlockAction");
                b.Group(70, "0");
                b.Group(71, Int(held.Count));

                foreach (KeyValuePair<DxfEntity, List<int>> entity in held)
                {
                    b.Group(330, entity.Key.Handle);
                }

                Point(b, 1010, new GeoPoint3((low.X + high.X) / 2.0, (low.Y + high.Y) / 2.0, 0.0));
                b.Group(100, "AcDbBlockStretchAction");
                b.Group(92, Int(node));
                b.Group(301, "EndXDelta");
                b.Group(93, Int(node));
                b.Group(302, "EndYDelta");
                b.Group(72, Int(frame.Count));

                foreach (GeoPoint2 point in frame)
                {
                    b.Group(1011, Real(point.X));
                    b.Group(1021, Real(point.Y));
                }

                // An entity listed with no point of its own, a solid the frame crosses, moves whole.
                List<KeyValuePair<DxfEntity, List<int>>> pointed = held.FindAll(h => h.Value.Count > 0);
                b.Group(73, Int(pointed.Count));

                foreach (KeyValuePair<DxfEntity, List<int>> entity in pointed)
                {
                    b.Group(331, entity.Key.Handle);
                    b.Group(74, Int(entity.Value.Count));
                    entity.Value.ForEach(i => b.Group(94, Int(i)));
                }

                // The points of the parameters carried that are inside the frame: a node, the count of its points, their numbers.
                List<Taken> points = carried?.FindAll(t => t.Points.Count > 0) ?? new List<Taken>();
                b.Group(75, Int(points.Count));

                foreach (Taken taken in points)
                {
                    b.Group(95, Int(taken.Node));
                    b.Group(76, Int(taken.Points.Count));
                    taken.Points.ForEach(i => b.Group(94, Int(i)));
                }

                b.Group(140, Factor(multiplier));
                b.Group(141, Factor(angle));
                b.Group(280, "0");
            });

            graph.Add(s, action.Handle);
            graph.Take(action, block, carried);
            graph.Link(node, s, 2);
            graph.Write();
            file.AddClass("BLOCKSTRETCHACTION", "AcDbBlockStretchAction", 1153);
        }

        /// <summary>
        /// Writes a move action driven by a parameter's connections (EndXDelta and EndYDelta of a linear or an XY parameter,
        /// XDelta and YDelta of a point parameter), as AutoCAD saved the move of ACadSharp's point sample: the entities it
        /// moves, its distance multiplier and angle offset; one node, and the edge from the parameter.
        /// </summary>
        internal static void AddMove(
            DxfBlockTableRecord block,
            int node,
            string name,
            string x,
            string y,
            GeoPoint3 at,
            List<DxfEntity> entities,
            double multiplier,
            double angle,
            List<Taken> carried = null
        )
        {
            Graph graph = Graph.Of(block);
            Known(graph, block, node, name);
            int s = graph.NextId;
            string element = graph.FreeName("Move");
            DxfItem action = graph.File.AddObject("BLOCKMOVEACTION", null, b =>
            {
                ActionHead(b, graph, s, element, entities, at);
                b.Group(100, "AcDbBlockMoveAction");
                b.Group(92, Int(node));
                b.Group(301, x);
                b.Group(93, Int(node));
                b.Group(302, y);
                b.Group(140, Factor(multiplier));
                b.Group(141, Factor(angle));
                b.Group(280, "0");
            });

            graph.Add(s, action.Handle);
            graph.Take(action, block, carried);
            graph.Link(node, s, 2);
            graph.Write();
            graph.File.AddClass("BLOCKMOVEACTION", "AcDbBlockMoveAction", 1153);
        }

        /// <summary>
        /// Writes a scale action of a linear parameter, as AutoCAD saved the scale of ACadSharp's linear sample: its base the
        /// parameter's base point (dependent, of no offset), its connections Scale, XScale and YScale; one node, and the edge
        /// from the parameter (of five connections).
        /// </summary>
        internal static void AddScale(
            DxfBlockLinearParameter parameter,
            List<DxfEntity> entities,
            List<Taken> carried = null
        ) => AddScale(parameter.Block, parameter.Node, parameter.Name, parameter.EndPoint, entities, carried);

        /// <summary>The same of a parameter of two points given: a linear one, or a polar one by its distance.</summary>
        internal static void AddScale(
            DxfBlockTableRecord block,
            int p,
            string name,
            GeoPoint3 end,
            List<DxfEntity> entities,
            List<Taken> carried = null
        )
        {
            Graph graph = Graph.Of(block);
            Known(graph, block, p, name);
            int s = graph.NextId;
            string element = graph.FreeName("Scale");
            DxfItem action = graph.File.AddObject("BLOCKSCALEACTION", null, b =>
            {
                ActionHead(b, graph, s, element, entities, end);
                WithBase(b, p);
                b.Group(100, "AcDbBlockScaleAction");
                b.Group(94, Int(p));
                b.Group(95, Int(p));
                b.Group(96, Int(p));
                b.Group(303, "Scale");
                b.Group(304, "XScale");
                b.Group(305, "YScale");
            });

            graph.Add(s, action.Handle);
            graph.Take(action, block, carried);
            graph.Link(p, s, 5);
            graph.Write();
            graph.File.AddClass("BLOCKSCALEACTION", "AcDbBlockScaleAction", 1153);
        }

        /// <summary>
        /// Writes a rotate action of a rotation parameter, as AutoCAD saved the rotate of ACadSharp's rotation sample: its base
        /// the parameter's base point (dependent, of no offset), its connection AngleDelta; one node, and the edge from the
        /// parameter (of three connections).
        /// </summary>
        internal static void AddRotate(
            DxfBlockRotationParameter parameter,
            List<DxfEntity> entities,
            List<Taken> carried = null
        )
        {
            Graph graph = Graph.Of(parameter.Block);
            Known(graph, parameter.Block, parameter.Node, parameter.Name);
            int s = graph.NextId;
            string element = graph.FreeName("Rotate");
            int p = parameter.Node;
            DxfItem action = graph.File.AddObject("BLOCKROTATEACTION", null, b =>
            {
                ActionHead(b, graph, s, element, entities, parameter.BasePoint);
                WithBase(b, p);
                b.Group(100, "AcDbBlockRotationAction");
                b.Group(94, Int(p));
                b.Group(303, "AngleDelta");
            });

            graph.Add(s, action.Handle);
            graph.Take(action, parameter.Block, carried);
            graph.Link(p, s, 3);
            graph.Write();
            graph.File.AddClass("BLOCKROTATEACTION", "AcDbBlockRotateAction", 1153);
        }

        /// <summary>
        /// Writes a flip action of a flip parameter, as AutoCAD saved the flip of ACadSharp's sample: its connections Flip,
        /// UpdatedFlip, UpdatedBase and UpdatedEnd; one node, and the edge from the parameter (of four connections).
        /// </summary>
        internal static void AddFlipAction(
            DxfBlockFlipParameter parameter,
            List<DxfEntity> entities,
            List<Taken> carried = null
        )
        {
            Graph graph = Graph.Of(parameter.Block);
            Known(graph, parameter.Block, parameter.Node, parameter.Name);
            int s = graph.NextId;
            string element = graph.FreeName("Flip");
            int p = parameter.Node;
            DxfItem action = graph.File.AddObject("BLOCKFLIPACTION", null, b =>
            {
                ActionHead(b, graph, s, element, entities, parameter.BasePoint.GetMiddlePoint(parameter.EndPoint));
                b.Group(100, "AcDbBlockFlipAction");
                b.Group(92, Int(p));
                b.Group(93, Int(p));
                b.Group(94, Int(p));
                b.Group(95, Int(p));
                b.Group(301, "Flip");
                b.Group(302, "UpdatedFlip");
                b.Group(303, "UpdatedBase");
                b.Group(304, "UpdatedEnd");
            });

            graph.Add(s, action.Handle);
            graph.Take(action, parameter.Block, carried);
            graph.Link(p, s, 4);
            graph.Write();
            graph.File.AddClass("BLOCKFLIPACTION", "AcDbBlockFlipAction", 1153);
        }

        /// <summary>
        /// Writes an array action of a linear or an XY parameter, as AutoCAD saved the array of ACadSharp's XY sample: the
        /// entities it copies, its connections Base, End, UpdatedBase and UpdatedEnd, the row offset (140) and the column
        /// offset (141); one node, and the edge from the parameter (of four connections).
        /// </summary>
        internal static void AddArray(
            DxfBlockTableRecord block,
            int node,
            string name,
            GeoPoint3 at,
            List<DxfEntity> entities,
            double rows,
            double columns
        )
        {
            Graph graph = Graph.Of(block);
            Known(graph, block, node, name);
            int s = graph.NextId;
            string element = graph.FreeName("Array");
            DxfItem action = graph.File.AddObject("BLOCKARRAYACTION", null, b =>
            {
                ActionHead(b, graph, s, element, entities, at);
                b.Group(100, "AcDbBlockArrayAction");
                b.Group(92, Int(node));
                b.Group(93, Int(node));
                b.Group(94, Int(node));
                b.Group(95, Int(node));
                b.Group(301, "Base");
                b.Group(302, "End");
                b.Group(303, "UpdatedBase");
                b.Group(304, "UpdatedEnd");
                b.Group(140, Factor(rows));
                b.Group(141, Real(columns));
            });

            graph.Add(s, action.Handle);
            graph.Link(node, s, 4);
            graph.Write();
            graph.File.AddClass("BLOCKARRAYACTION", "AcDbBlockArrayAction", 1153);
        }

        /// <summary>The label a column of a lookup table shows where no row holds the values of the inputs (its 305), as AutoCAD's sample labels its input columns.</summary>
        internal const string Unmatched = "Custom";

        /// <summary>
        /// Writes a lookup parameter with its grip, the grip's two location components and its lookup action, as AutoCAD saved
        /// those of ACadSharp's lookup sample: five nodes; the edges of the grip to the parameter and of the parameter to each
        /// component; then, for each parameter of an input column in the order of the columns and last for the lookup
        /// parameter, a pair of edges each way between it and the action, of as many connections as the table reads of it,
        /// each edge naming its pair and of the flags 4, as AutoCAD writes them.
        /// </summary>
        internal static void AddLookup(
            DxfBlockTableRecord block,
            string name,
            string description,
            GeoPoint3 location,
            List<DxfBlockLookupInput> inputs,
            List<DxfBlockLookupRow> rows
        )
        {
            Graph graph = Graph.Of(block);
            inputs.ForEach(i => Known(graph, block, i.Node, i.Name));
            DxfFile file = graph.File;
            int p = graph.NextId;
            string element = graph.FreeName("Lookup");
            string table = graph.FreeName("Lookup");
            LookupNodes(graph, p, element, name, description, location, p + 4);

            DxfItem action = file.AddObject("BLOCKLOOKUPACTION", null, b =>
            {
                ActionHead(b, graph, p + 4, table, new List<DxfEntity>(), location);
                b.Group(100, "AcDbBlockLookupAction");
                b.Group(92, Int(rows.Count));
                b.Group(93, Int(inputs.Count + 1));
                b.Group(301, string.Empty);

                foreach (DxfBlockLookupRow row in rows)
                {
                    foreach (double value in row.Values)
                    {
                        b.Group(302, Real(value));
                    }

                    b.Group(302, row.Label);
                }

                foreach (DxfBlockLookupInput input in inputs)
                {
                    Column(b, input.Node, "40", input.IsAngle ? "1" : "2", "0", "0", input.Connection);
                }

                Column(b, p, "1", "0", "1", "1", "lookupString");
                b.Group(280, "1");
            });

            graph.Add(p + 4, action.Handle);
            var read = new List<int>();
            inputs.ForEach(i =>
            {
                if (!read.Contains(i.Node))
                {
                    read.Add(i.Node);
                }
            });

            foreach (int node in read)
            {
                graph.LinkPair(node, p + 4, inputs.FindAll(i => i.Node == node).Count);
            }

            graph.LinkPair(p + 4, p, 1);
            graph.Write();
            file.AddClass("BLOCKLOOKUPACTION", "AcDbBlockLookupAction", 1153);
        }

        /// <summary>
        /// Writes a block properties table with its grip and the grip's two location components, as AutoCAD 2021 keeps one
        /// (plugin D26): four nodes; the edge of the grip to the table and of the table to each component; then, for each
        /// parameter of a column in the order of the columns, a pair of edges each way between the table and it, the table's
        /// first, of as many connections as the table reads of it and of the flags 4; and the graph's extended data
        /// AcadBPTGraphNodeId naming the table. Each attribute definition of a column has the table among its reactors, as
        /// AutoCAD writes it, and so has each parameter.
        /// </summary>
        internal static void AddPropertiesTable(
            DxfBlockTableRecord block,
            GeoPoint3 location,
            List<DxfBlockPropertiesTableColumn> columns,
            List<DxfBlockPropertiesTableRow> rows
        )
        {
            Graph graph = Graph.Of(block);
            columns.FindAll(c => c.Definition == null).ForEach(c => Known(graph, block, c.Node, c.Name));
            DxfFile file = graph.File;
            int t = graph.NextId;
            string element = graph.FreeName("Block Table");

            DxfItem table = file.AddObject("BLOCKPROPERTIESTABLE", null, b =>
            {
                Head(b, graph.Handle, t, element);
                b.Group(100, "AcDbBlockParameter");
                b.Group(280, "1");
                b.Group(281, "0");
                b.Group(100, "AcDbBlock1PtParameter");
                Point(b, 1010, location);
                b.Group(93, Int(t + 1));
                b.Group(170, "0");
                b.Group(171, "0");
                b.Group(100, "AcDbBlockPropertiesTable");
                b.Group(90, "2");
                b.Group(300, element + "1");
                b.Group(301, string.Empty);
                b.Group(91, Int(columns.Count));

                foreach (DxfBlockPropertiesTableColumn column in columns)
                {
                    ColumnGroups(column).ForEach(g => b.Group(g.Key, g.Value));
                }

                b.Group(92, Int(rows.Count));

                for (int r = 0; r < rows.Count; r++)
                {
                    RowGroups(r, rows[r]).ForEach(g => b.Group(g.Key, g.Value));
                }

                b.Group(93, Int(rows.Count));
                b.Group(290, "0");
                b.Group(291, "1");
                b.Group(292, "0");
            });

            graph.Add(t, table.Handle);
            TableGrip(graph, t, t + 1, location);
            graph.Link(t + 1, t, 1);
            graph.Link(t, t + 2, 1);
            graph.Link(t, t + 3, 1);
            var read = new List<int>();
            columns.ForEach(c =>
            {
                if (c.Definition == null && !read.Contains(c.Node))
                {
                    read.Add(c.Node);
                }
            });

            foreach (int node in read)
            {
                graph.LinkPair(t, node, columns.FindAll(c => c.Definition == null && c.Node == node).Count);
            }

            graph.Write();
            graph.Name("AcadBPTGraphNodeId", t);

            foreach (DxfBlockPropertiesTableColumn column in columns)
            {
                DxfItem target = column.Definition != null ? column.Definition.Item : file.ObjectItem(column.Handle);

                if (target != null)
                {
                    file.SetReactor(target, table.Handle, true);
                }
            }

            file.AddClass("BLOCKPROPERTIESTABLE", "AcDbBlockPropertiesTable", 1153);
            file.AddClass("BLOCKPROPERTIESTABLEGRIP", "AcDbBlockPropertiesTableGrip", 1153);
            file.AddClass("BLOCKGRIPLOCATIONCOMPONENT", "AcDbBlockGripExpr", 1153);
        }

        /// <summary>The grip of a block properties table, of no subclass of its own, and its two location components.</summary>
        private static void TableGrip(Graph graph, int table, int id, GeoPoint3 location)
        {
            DxfItem grip = graph.File.AddObject("BLOCKPROPERTIESTABLEGRIP", null, b =>
            {
                Head(b, graph.Handle, id, "Grip");
                b.Group(100, "AcDbBlockGrip");
                b.Group(91, Int(id + 1));
                b.Group(92, Int(id + 2));
                Point(b, 1010, location);
                b.Group(280, "0");
                b.Group(93, "-1");
            });

            graph.Add(id, grip.Handle);
            Components(graph, table, id, "0.0", "Updated");
        }

        /// <summary>
        /// A column of a lookup table, as AutoCAD writes one: its node, the type of its cells (40 a real, 1 a text) and the
        /// units of its values (96: 2 a distance, 1 an angle, nought none, as AutoCAD's samples write a distance and a text),
        /// whether it is looked up (282), its label of no match, whether it looks back (281), its connection.
        /// </summary>
        private static void Column(
            DxfFile.Builder b,
            int node,
            string type,
            string kind,
            string lookedUp,
            string reverse,
            string connection
        )
        {
            b.Group(303, string.Empty);
            b.Group(94, Int(node));
            b.Group(95, type);
            b.Group(96, kind);
            b.Group(282, lookedUp);
            b.Group(305, Unmatched);
            b.Group(281, reverse);
            b.Group(304, connection);
        }

        /// <summary>
        /// Writes an alignment parameter with its grip at the base point and the grip's two location components: four nodes, and
        /// the three edges AutoCAD writes for them (the grip to the parameter, the parameter to each component), as AutoCAD
        /// saved the alignment parameter of ACadSharp's sample, of no label and no extended data.
        /// </summary>
        internal static void AddAlignment(DxfBlockTableRecord block, GeoPoint3 basePoint, GeoPoint3 endPoint)
        {
            if (Has(block, "BLOCKALIGNMENTPARAMETER"))
            {
                throw new InvalidOperationException(
                    "The block "
                        + block.Name
                        + " has an alignment parameter already, and AutoCAD's Block Editor gives a block one."
                );
            }

            Graph graph = Graph.Of(block);
            DxfFile file = graph.File;
            int p = graph.NextId;
            string element = graph.FreeName("Alignment");
            GeoVector3 along = basePoint.GetVectorTo(endPoint);

            DxfItem parameter = file.AddObject("BLOCKALIGNMENTPARAMETER", null, b =>
            {
                Head(b, graph.Handle, p, element);
                b.Group(100, "AcDbBlockParameter");
                b.Group(280, "1");
                b.Group(281, "0");
                b.Group(100, "AcDbBlock2PtParameter");
                Point(b, 1010, basePoint);
                Point(b, 1011, endPoint);
                b.Group(170, "4");
                b.Group(91, Int(p + 1));
                b.Group(91, "0");
                b.Group(91, "0");
                b.Group(91, "0");
                b.Group(171, "0");
                b.Group(172, "0");
                b.Group(173, "0");
                b.Group(174, "0");
                b.Group(177, "0");
                b.Group(100, "AcDbBlockAlignmentParameter");
                b.Group(280, "1");
            });

            graph.Add(p, parameter.Handle);
            GripOf(graph, "BLOCKALIGNMENTGRIP", "AcDbBlockAlignmentGrip", p + 1, "Grip", basePoint, "1", b =>
            {
                b.Group(140, Real(along.X));
                b.Group(141, Real(along.Y));
                b.Group(142, Real(along.Z));
            });

            Components(graph, p, p + 1, "0.0", "UpdatedBase");
            graph.Link(p + 1, p, 1);
            graph.Link(p, p + 2, 1);
            graph.Link(p, p + 3, 1);
            graph.Write();

            file.AddClass("BLOCKALIGNMENTPARAMETER", "AcDbBlockAlignmentParameter", 1153);
            file.AddClass("BLOCKALIGNMENTGRIP", "AcDbBlockAlignmentGrip", 1153);
            file.AddClass("BLOCKGRIPLOCATIONCOMPONENT", "AcDbBlockGripExpr", 1153);
        }

        /// <summary>
        /// Writes a base point parameter: one node and no edge, as AutoCAD saved the base point parameter of ACadSharp's sample,
        /// its own two points (1011, 1012) nought, of no extended data.
        /// </summary>
        internal static void AddBasePoint(DxfBlockTableRecord block, GeoPoint3 location)
        {
            if (Has(block, "BLOCKBASEPOINTPARAMETER"))
            {
                throw new InvalidOperationException(
                    "The block "
                        + block.Name
                        + " has a base point parameter already, and AutoCAD's Block Editor gives a block one."
                );
            }

            Graph graph = Graph.Of(block);
            DxfFile file = graph.File;
            int p = graph.NextId;
            string element = graph.FreeName("Base Point");

            DxfItem parameter = file.AddObject("BLOCKBASEPOINTPARAMETER", null, b =>
            {
                Head(b, graph.Handle, p, element);
                b.Group(100, "AcDbBlockParameter");
                b.Group(280, "1");
                b.Group(281, "0");
                b.Group(100, "AcDbBlock1PtParameter");
                Point(b, 1010, location);
                b.Group(93, "0");
                b.Group(170, "0");
                b.Group(171, "0");
                b.Group(100, "AcDbBlockBasepointParameter");
                Point(b, 1011, new GeoPoint3(0, 0, 0));
                Point(b, 1012, new GeoPoint3(0, 0, 0));
            });

            graph.Add(p, parameter.Handle);
            graph.Write();
            file.AddClass("BLOCKBASEPOINTPARAMETER", "AcDbBlockBasepointParameter", 1153);
        }

        /// <summary>
        /// Takes a parameter or an action out of the block's evaluation graph, as erasing it in AutoCAD's Block Editor does: a
        /// parameter goes with its grips, their location components and the actions that follow it, an action alone; the nodes
        /// are no longer listed in any visibility state, and the objects are erased. A graph left with no node is taken out of
        /// the block, which is no dynamic block then. A visibility parameter's entities are shown again.
        /// </summary>
        /// <exception cref="NotSupportedException">Thrown when the parameter is read by a lookup table or a block properties table.</exception>
        internal static void Erase(DxfBlockTableRecord block, int node)
        {
            Graph graph = Graph.Of(block);
            Known(graph, block, node, node.ToString(CultureInfo.InvariantCulture));
            DxfFile file = graph.File;
            List<int> doomed = graph.Attached(node);
            var handles = new List<string>();
            var items = new List<DxfItem>();

            foreach (int id in doomed)
            {
                string handle = graph.HandleOf(id);
                handles.Add(handle);
                items.Add(file.ObjectItem(handle));
            }

            if (items[0]?.Type == "BLOCKVISIBILITYPARAMETER")
            {
                foreach (DxfEntity entity in block)
                {
                    if (!entity.Visible && !DxfBlockVisibility.IsConstruction(entity))
                    {
                        entity.Visible = true;
                    }
                }
            }

            // A constraint parameter goes with the dimensional constraint it drives and that one's variable.
            if (items[0]?.Type.EndsWith("CONSTRAINTPARAMETER", StringComparison.Ordinal) == true)
            {
                DxfConstraintSheet sheet = DxfConstraintSheet.Of(block);
                sheet.RemoveDimension(items[0]);
            }

            graph.Uncarry(doomed, handles);

            foreach (DxfItem item in items)
            {
                if (item?.Type == "BLOCKPROPERTIESTABLE")
                {
                    Untie(block, item, DxfPropertiesTable.Of(item.Groups)?.Columns.Select(c => c.Handle));
                }
            }

            foreach (int id in doomed)
            {
                graph.Remove(id);
            }

            if (graph.Count == 0)
            {
                block.ExtensionDictionary.Remove("ACAD_ENHANCEDBLOCK");
            }
            else
            {
                graph.Write();

                if (items.Exists(i => i?.Type == "BLOCKPROPERTIESTABLE"))
                {
                    graph.Unname("AcadBPTGraphNodeId");
                }

                DxfBlockVisibility.Unlist(block, handles);
            }

            foreach (DxfItem item in items)
            {
                if (item != null && !item.IsRemoved)
                {
                    file.RemoveRecord(item);
                }
            }
        }

        /// <summary>Refuses a parameter whose node is no longer in the block's evaluation graph.</summary>
        private static void Known(Graph graph, DxfBlockTableRecord block, int node, string name)
        {
            if (!graph.HasNode(node))
            {
                throw new ArgumentException(
                    "The parameter " + name + " is no longer in the evaluation graph of the block " + block.Name + ".",
                    "parameter"
                );
            }
        }

        /// <summary>The head of an action: its node's head, then the entities it works on (330) and where it is shown (1010).</summary>
        private static void ActionHead(
            DxfFile.Builder b,
            Graph graph,
            int id,
            string element,
            List<DxfEntity> entities,
            GeoPoint3 at
        )
        {
            Head(b, graph.Handle, id, element);
            b.Group(100, "AcDbBlockAction");
            b.Group(70, "0");
            b.Group(71, Int(entities.Count));
            entities.ForEach(e => b.Group(330, e.Handle));
            Point(b, 1010, at);
        }

        /// <summary>
        /// The base of a scale or a rotate action: the parameter's base point (UpdatedBaseX, UpdatedBaseY), of no offset (1011),
        /// dependent (280 of 1), and 1012 nought, as AutoCAD's samples write it: AutoCAD 2021 adds 1012 to the parameter's base
        /// point, and turned an arrow about (100, 50) where 1012 was the base point (50, 25) itself (plugin v20, 24d-f).
        /// </summary>
        private static void WithBase(DxfFile.Builder b, int parameter)
        {
            b.Group(100, "AcDbBlockActionWithBasePt");
            b.Group(92, Int(parameter));
            b.Group(93, Int(parameter));
            b.Group(301, "UpdatedBaseX");
            b.Group(302, "UpdatedBaseY");
            Point(b, 1011, new GeoPoint3(0, 0, 0));
            b.Group(280, "1");
            Point(b, 1012, new GeoPoint3(0, 0, 0));
        }

        /// <summary>The extended data AutoCAD ends a parameter with: ACAUTHENVIRON and the point its label or action bar is shown at.</summary>
        private static void Environ(DxfItem parameter, GeoPoint3 at)
        {
            DxfDBObject.OfObject(parameter).XData = new[]
            {
                new DxfTypedValue(1001, "ACAUTHENVIRON"),
                new DxfTypedValue(1010, Real(at.X)),
                new DxfTypedValue(1020, Real(at.Y)),
                new DxfTypedValue(1030, Real(at.Z)),
            };
        }

        /// <summary>
        /// Writes a visibility parameter with its grip and the grip's two location components: four nodes, and the three edges
        /// AutoCAD writes for them (the grip to the parameter, the parameter to each component), as AutoCAD 2021 saved the
        /// visibility parameter of ACadSharp's sample. The entities the states name are governed, in the order of the block;
        /// each of them not shown in the first state is made invisible, as AutoCAD keeps the block in that state. Each state is
        /// written listing no parameter, and the graph written lists every one of the block's in it (Graph.ListInStates).
        /// </summary>
        internal static void AddVisibility(
            DxfBlockTableRecord block,
            string name,
            string description,
            GeoPoint3 location,
            List<DxfBlockVisibilityState> states
        )
        {
            if (Has(block, "BLOCKVISIBILITYPARAMETER"))
            {
                throw new InvalidOperationException(
                    "The block "
                        + block.Name
                        + " has a visibility parameter already, and AutoCAD's Block Editor gives a block one."
                );
            }

            var named = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            states.ForEach(s => named.UnionWith(Handles(s)));
            var governed = new List<DxfEntity>();

            foreach (DxfEntity entity in block)
            {
                if (named.Contains(entity.Handle))
                {
                    governed.Add(entity);
                }
            }

            Graph graph = Graph.Of(block);
            DxfFile file = graph.File;
            int p = graph.NextId;
            string element = graph.FreeName("Visibility State");
            HashSet<string> first = Handles(states[0]);
            governed.ForEach(e => e.Visible = first.Contains(e.Handle) && !DxfBlockVisibility.IsConstruction(e));

            DxfItem parameter = file.AddObject("BLOCKVISIBILITYPARAMETER", null, b =>
            {
                Head(b, graph.Handle, p, element);
                b.Group(100, "AcDbBlockParameter");
                b.Group(280, "1");
                b.Group(281, "0");
                b.Group(100, "AcDbBlock1PtParameter");
                Point(b, 1010, location);
                b.Group(93, Int(p + 1));
                b.Group(170, "0");
                b.Group(171, "0");
                b.Group(100, "AcDbBlockVisibilityParameter");
                b.Group(281, "1");
                b.Group(301, name);
                b.Group(302, description);
                b.Group(91, "0");
                b.Group(93, Int(governed.Count));
                governed.ForEach(e => b.Group(331, e.Handle));
                b.Group(92, Int(states.Count));

                foreach (DxfBlockVisibilityState state in states)
                {
                    HashSet<string> shown = Handles(state);
                    List<DxfEntity> visible = governed.FindAll(e => shown.Contains(e.Handle));
                    b.Group(303, state.Name);
                    b.Group(94, Int(visible.Count));
                    visible.ForEach(e => b.Group(332, e.Handle));
                    b.Group(95, "0");
                }
            });

            graph.Add(p, parameter.Handle);
            DxfItem grip = file.AddObject("BLOCKVISIBILITYGRIP", null, b =>
            {
                Head(b, graph.Handle, p + 1, "Grip");
                b.Group(100, "AcDbBlockGrip");
                b.Group(91, Int(p + 2));
                b.Group(92, Int(p + 3));
                Point(b, 1010, location);
                b.Group(280, "0");
                b.Group(93, "-1");
                b.Group(100, "AcDbBlockVisibilityGrip");
            });

            graph.Add(p + 1, grip.Handle);
            Components(graph, p, p + 1, "0.0", "Updated");
            graph.Link(p + 1, p, 1);
            graph.Link(p, p + 2, 1);
            graph.Link(p, p + 3, 1);
            graph.Write();

            file.AddClass("BLOCKVISIBILITYPARAMETER", "AcDbBlockVisibilityParameter", 1153);
            file.AddClass("BLOCKVISIBILITYGRIP", "AcDbBlockVisibilityGrip", 1153);
            file.AddClass("BLOCKGRIPLOCATIONCOMPONENT", "AcDbBlockGripExpr", 1153);
        }

        /// <summary>The handles of the entities a state shows.</summary>
        private static HashSet<string> Handles(DxfBlockVisibilityState state)
        {
            var handles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (DxfEntity entity in state.Entities)
            {
                handles.Add(entity.Handle);
            }

            return handles;
        }

        /// <summary>
        /// The handles of the entities the actions of a block's evaluation graph work on (the 330s of each AcDbBlockAction, and
        /// the 331s of a polar stretch), of the actions of the types given; read without writing anything, none where the block
        /// has no graph.
        /// </summary>
        internal static HashSet<string> ActedOn(DxfBlockTableRecord block, Func<string, bool> types)
        {
            var handles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            DxfDBDictionary dictionary = block.ExtensionDictionary;
            DxfItem item =
                dictionary != null && dictionary.Contains("ACAD_ENHANCEDBLOCK")
                    ? dictionary.GetAt("ACAD_ENHANCEDBLOCK")?.Item
                    : null;

            if (item == null || item.Type != "ACAD_EVALUATION_GRAPH")
            {
                return handles;
            }

            foreach (DxfTypedValue group in item.Groups)
            {
                DxfItem node = group.TypeCode == 360 ? item.File.ObjectItem(group.Value) : null;

                if (node != null && node.Type.EndsWith("ACTION", StringComparison.Ordinal) && types(node.Type))
                {
                    foreach (DxfTypedValue acted in DxfDynamicProperties.Section(node.Groups, "AcDbBlockAction"))
                    {
                        if (acted.TypeCode == 330)
                        {
                            handles.Add(acted.Value?.Trim());
                        }
                    }

                    // A polar stretch names the entities it turns only (331) apart from its selection too.
                    foreach (
                        DxfTypedValue acted in DxfDynamicProperties.Section(node.Groups, "AcDbBlockPolarStretchAction")
                    )
                    {
                        if (acted.TypeCode == 331)
                        {
                            handles.Add(acted.Value?.Trim());
                        }
                    }
                }
            }

            return handles;
        }

        /// <summary>An action of a block as a flip is checked against it: see <see cref="Actions"/>.</summary>
        internal sealed class Acting
        {
            /// <summary>Its node id.</summary>
            internal int Node { get; set; }

            /// <summary>"move", "stretch", "scale", "turn", "flip", "lookup", else the action's type.</summary>
            internal string What { get; set; }

            /// <summary>The node id of the parameter it follows.</summary>
            internal int Parameter { get; set; }

            /// <summary>The handles of the entities it works on.</summary>
            internal List<string> Entities { get; set; }

            /// <summary>The angle offset of a move and a stretch, in radians.</summary>
            internal double Angle { get; set; }

            /// <summary>Of a stretch, the handles of the entities it holds by one point (an arc by one end).</summary>
            internal List<string> Single { get; } = new List<string>();

            /// <summary>The parameters it carries: of a stretch those it holds points of (95), else the node ids of its head (91).</summary>
            internal List<Taken> Carried { get; } = new List<Taken>();
        }

        /// <summary>A parameter an action carries with its entities.</summary>
        internal sealed class Taken
        {
            /// <summary>The node id of the parameter.</summary>
            internal int Node { get; set; }

            /// <summary>Its label.</summary>
            internal string Label { get; set; }

            /// <summary>Its points in the block's coordinates, of a parameter about to be carried.</summary>
            internal GeoPoint3[] At { get; set; }

            /// <summary>Of a stretch, the numbers of its points inside the frame: 0 the base point or the position, 1 the end.</summary>
            internal List<int> Points { get; } = new List<int>();

            /// <summary>Whether a grip at a point goes with the action: every grip of a move, those inside a stretch's frame.</summary>
            internal Func<GeoPoint2, bool> Takes { get; set; } = _ => true;
        }

        /// <summary>The type of each node of the block's graph, by its id.</summary>
        internal static Dictionary<int, string> Types(DxfBlockTableRecord block)
        {
            var found = new Dictionary<int, string>();

            foreach (DxfItem node in Nodes(block))
            {
                found[NodeId(node)] = node.Type;
            }

            return found;
        }

        /// <summary>Whether a flip action of the block lists the node of that id among what it holds (91).</summary>
        internal static bool HeldByAFlip(DxfBlockTableRecord block, int node)
        {
            string id = Int(node);
            return Nodes(block)
                .Any(n =>
                    n.Type == "BLOCKFLIPACTION"
                    && DxfDynamicProperties
                        .Section(n.Groups, "AcDbBlockAction")
                        .Any(g => g.TypeCode == 91 && g.Value?.Trim() == id)
                );
        }

        /// <summary>The actions of a block, in the order of the graph; read without writing anything.</summary>
        internal static List<Acting> Actions(DxfBlockTableRecord block)
        {
            var found = new List<Acting>();
            Dictionary<int, string> types = Types(block);

            foreach (DxfItem node in Nodes(block))
            {
                if (!node.Type.EndsWith("ACTION", StringComparison.Ordinal))
                {
                    continue;
                }

                string what = node.Type;
                string own = null;

                switch (node.Type)
                {
                    case "BLOCKMOVEACTION":
                        what = "move";
                        own = "AcDbBlockMoveAction";
                        break;
                    case "BLOCKSTRETCHACTION":
                        what = "stretch";
                        own = "AcDbBlockStretchAction";
                        break;
                    case "BLOCKSCALEACTION":
                        what = "scale";
                        break;
                    case "BLOCKROTATEACTION":
                        what = "turn";
                        break;
                    case "BLOCKFLIPACTION":
                        what = "flip";
                        break;
                    case "BLOCKLOOKUPACTION":
                        what = "lookup";
                        break;
                }

                double angle = 0.0;

                if (own != null)
                {
                    Numbers.TryRead(
                        DxfDynamicProperties.Text(DxfDynamicProperties.Section(node.Groups, own), 141),
                        out angle
                    );
                }

                var acting = new Acting
                {
                    Node = NodeId(node),
                    What = what,
                    Parameter = Graph.ParameterOf(node),
                    Entities = EntitiesOf(block.File, node),
                    Angle = angle,
                };

                if (what != "stretch")
                {
                    foreach (DxfTypedValue group in DxfDynamicProperties.Section(node.Groups, "AcDbBlockAction"))
                    {
                        if (
                            group.TypeCode == 91
                            && int.TryParse(group.Value?.Trim(), out int id)
                            && types.TryGetValue(id, out string type)
                            && type.EndsWith("PARAMETER", StringComparison.Ordinal)
                        )
                        {
                            acting.Carried.Add(new Taken { Node = id });
                        }
                    }
                }

                if (what == "stretch")
                {
                    Taken taken = null;

                    foreach (DxfTypedValue group in DxfDynamicProperties.Section(node.Groups, own))
                    {
                        if (group.TypeCode == 95 && int.TryParse(group.Value?.Trim(), out int id))
                        {
                            acting.Carried.Add(taken = new Taken { Node = id });
                        }
                        else if (
                            group.TypeCode == 94
                            && taken != null
                            && int.TryParse(group.Value?.Trim(), out int index)
                        )
                        {
                            taken.Points.Add(index);
                        }
                    }

                    // Each entity held (331) is followed by the count of its points (74).
                    string handle = null;

                    foreach (DxfTypedValue group in DxfDynamicProperties.Section(node.Groups, own))
                    {
                        if (group.TypeCode == 331)
                        {
                            handle = group.Value?.Trim();
                        }
                        else if (group.TypeCode == 74 && handle != null && group.Value?.Trim() == "1")
                        {
                            acting.Single.Add(handle);
                        }
                    }
                }

                found.Add(acting);
            }

            return found;
        }

        /// <summary>The handles of the entities an action holds: its 330s but those of the graph's objects.</summary>
        internal static List<string> EntitiesOf(DxfFile file, DxfItem action)
        {
            var found = new List<string>();

            foreach (DxfTypedValue group in DxfDynamicProperties.Section(action.Groups, "AcDbBlockAction"))
            {
                if (group.TypeCode == 330 && file.ObjectItem(group.Value?.Trim()) == null)
                {
                    found.Add(group.Value?.Trim());
                }
            }

            return found;
        }

        /// <summary>
        /// Whether what an action of a block does gives one result before and after the flip of a flip parameter, both told by
        /// their node ids, the other being another flip parameter where <paramref name="what"/> is "flip"; see
        /// <see cref="Commutes(GeoTransform3, string, GeoPoint3, GeoVector3?, double)"/>. Read without writing anything.
        /// </summary>
        internal static bool Commutes(DxfBlockTableRecord block, int flip, string what, int parameter, double angle)
        {
            GeoTransform3 mirror = null,
                other = null;
            GeoPoint3 basePoint = default(GeoPoint3);
            GeoVector3? along = null;

            foreach (DxfItem node in Nodes(block))
            {
                int id = NodeId(node);

                if (id != flip && id != parameter)
                {
                    continue;
                }

                List<DxfTypedValue> two = DxfDynamicProperties.Section(node.Groups, "AcDbBlock2PtParameter");
                double[] from = DxfDynamicProperties.PointOf(two, 1010);
                double[] end = DxfDynamicProperties.PointOf(two, 1011);

                if (from == null || end == null)
                {
                    continue;
                }

                var first = new GeoPoint3(from[0], from[1], from[2]);
                var second = new GeoPoint3(end[0], end[1], end[2]);

                if (id == flip)
                {
                    mirror = Mirror(first, second);
                }
                else
                {
                    basePoint = first;
                    along = node.Type == "BLOCKLINEARPARAMETER" ? first.GetVectorTo(second) : (GeoVector3?)null;
                    other = node.Type == "BLOCKFLIPPARAMETER" ? Mirror(first, second) : null;
                }
            }

            if (mirror == null)
            {
                return false;
            }

            return what == "flip"
                ? other != null && Commute(mirror, other)
                : Commutes(mirror, what, basePoint, along, angle);
        }

        /// <summary>
        /// Whether what an action does, at any value of its parameter, gives one result before and after a mirror: worked out
        /// from the matrices of the changes it can make. A move and a stretch translate, along the direction of a linear
        /// parameter (<paramref name="along"/>) turned by the angle offset, or anywhere in the plane for another parameter (no
        /// <paramref name="along"/>); a scale scales about the parameter's base point; a rotate turns about it. So a move along
        /// the reflection line and a scale about a point on it commute, and a rotate, a polar stretch and an array do not.
        /// </summary>
        internal static bool Commutes(
            GeoTransform3 mirror,
            string what,
            GeoPoint3 basePoint,
            GeoVector3? along,
            double angle
        )
        {
            // A length a rounding of the direction shows at: the changes are compared as points of the drawing are.
            const double reach = 1000.0;

            switch (what)
            {
                case "move":
                case "stretch":
                    if (along.HasValue && along.Value.Length > Tolerance.Default.EqualPoint)
                    {
                        GeoVector3 u = along.Value.Multiply(reach / along.Value.Length);
                        double cos = Math.Cos(angle),
                            sin = Math.Sin(angle);
                        return Commute(
                            mirror,
                            GeoTransform3.Translation(new GeoVector3(u.X * cos - u.Y * sin, u.X * sin + u.Y * cos, 0.0))
                        );
                    }

                    return Commute(mirror, GeoTransform3.Translation(new GeoVector3(reach, 0.0, 0.0)))
                        && Commute(mirror, GeoTransform3.Translation(new GeoVector3(0.0, reach, 0.0)));
                case "scale":
                    return Commute(mirror, GeoTransform3.Scaling(basePoint, 2.0));
                case "turn":
                    return Commute(mirror, GeoTransform3.RotationAxis(basePoint, new GeoVector3(0.0, 0.0, 1.0), 1.0));
                default:
                    return false;
            }
        }

        /// <summary>The mirror about the line through two points, upright on the block's plane.</summary>
        internal static GeoTransform3 Mirror(GeoPoint3 from, GeoPoint3 to)
        {
            GeoVector3 along = from.GetVectorTo(to);
            return GeoTransform3.Mirror(new GeoPlane3(from, new GeoVector3(-along.Y, along.X, 0.0)));
        }

        private static bool Commute(GeoTransform3 first, GeoTransform3 second) =>
            first.Multiply(second).IsEqualTo(second.Multiply(first), Tolerance.Default);

        /// <summary>The node id of an object of the evaluation graph; -1 where it has none.</summary>
        private static int NodeId(DxfItem node) =>
            int.TryParse(
                DxfDynamicProperties.Text(DxfDynamicProperties.Section(node.Groups, "AcDbEvalExpr"), 90)?.Trim(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out int id
            )
                ? id
                : -1;

        /// <summary>The direction of a flip parameter's reflection line along x and y; null where its points cannot be read.</summary>
        private static GeoVector3? Along(DxfItem parameter)
        {
            List<DxfTypedValue> own = DxfDynamicProperties.Section(parameter.Groups, "AcDbBlock2PtParameter");
            double[] from = DxfDynamicProperties.PointOf(own, 1010);
            double[] end = DxfDynamicProperties.PointOf(own, 1011);
            return from == null || end == null
                ? (GeoVector3?)null
                : new GeoVector3(end[0] - from[0], end[1] - from[1], 0.0);
        }

        private static bool Square(GeoVector3? a, GeoVector3? b) =>
            a.HasValue
            && b.HasValue
            && Math.Abs(a.Value.X * b.Value.X + a.Value.Y * b.Value.Y)
                <= Tolerance.Default.EqualVector * a.Value.Length * b.Value.Length;

        /// <summary>The objects of the nodes of a block's evaluation graph, read without writing anything.</summary>
        private static IEnumerable<DxfItem> Nodes(DxfBlockTableRecord block)
        {
            DxfDBDictionary dictionary = block.ExtensionDictionary;
            DxfItem item =
                dictionary != null && dictionary.Contains("ACAD_ENHANCEDBLOCK")
                    ? dictionary.GetAt("ACAD_ENHANCEDBLOCK")?.Item
                    : null;

            if (item == null || item.Type != "ACAD_EVALUATION_GRAPH")
            {
                yield break;
            }

            foreach (DxfTypedValue group in item.Groups)
            {
                if (group.TypeCode == 360 && item.File.ObjectItem(group.Value) is DxfItem node)
                {
                    yield return node;
                }
            }
        }

        /// <summary>Whether the evaluation graph of a block holds a node of a type, read without writing anything.</summary>
        private static bool Has(DxfBlockTableRecord block, string type) => Has(block, t => t == type);

        /// <summary>Whether the evaluation graph of a block holds a node of the types given, read without writing anything.</summary>
        internal static bool Has(DxfBlockTableRecord block, Func<string, bool> types) => NodeOf(block, types) != null;

        /// <summary>The first node of the block's evaluation graph of a type; null where it has none.</summary>
        internal static DxfItem NodeOf(DxfBlockTableRecord block, string type) => NodeOf(block, t => t == type);

        /// <summary>The first node of the block's evaluation graph whose type is one asked; null where it has none.</summary>
        private static DxfItem NodeOf(DxfBlockTableRecord block, Func<string, bool> types)
        {
            DxfDBDictionary dictionary = block.ExtensionDictionary;
            DxfItem item =
                dictionary != null && dictionary.Contains("ACAD_ENHANCEDBLOCK")
                    ? dictionary.GetAt("ACAD_ENHANCEDBLOCK")?.Item
                    : null;

            if (item == null || item.Type != "ACAD_EVALUATION_GRAPH")
            {
                return null;
            }

            foreach (DxfTypedValue group in item.Groups)
            {
                DxfItem node = group.TypeCode == 360 ? item.File.ObjectItem(group.Value) : null;

                if (node != null && types(node.Type))
                {
                    return node;
                }
            }

            return null;
        }

        /// <summary>A grip of a linear parameter and its two location components, the nodes after it.</summary>
        private static void Grip(
            Graph graph,
            int parameter,
            int id,
            string name,
            GeoPoint3 at,
            GeoVector3 direction,
            string value,
            string connection
        )
        {
            DxfItem grip = graph.File.AddObject("BLOCKLINEARGRIP", null, b =>
            {
                Head(b, graph.Handle, id, name);
                b.Group(100, "AcDbBlockGrip");
                b.Group(91, Int(id + 1));
                b.Group(92, Int(id + 2));
                Point(b, 1010, at);
                b.Group(280, "1");
                b.Group(93, "-1");
                b.Group(100, "AcDbBlockLinearGrip");
                b.Group(140, Real(direction.X));
                b.Group(141, Real(direction.Y));
                b.Group(142, Real(direction.Z));
            });

            graph.Add(id, grip.Handle);
            Components(graph, parameter, id, value, connection);
        }

        /// <summary>
        /// A grip of a type other than linear: its two location components (by default the nodes after it), its location, its
        /// cycling flag (280) and what its own subclass holds.
        /// </summary>
        private static void GripOf(
            Graph graph,
            string type,
            string subclass,
            int id,
            string name,
            GeoPoint3 at,
            string cycling,
            Action<DxfFile.Builder> tail,
            int x = -1,
            int y = -1
        )
        {
            DxfItem grip = graph.File.AddObject(type, null, b =>
            {
                Head(b, graph.Handle, id, name);
                b.Group(100, "AcDbBlockGrip");
                b.Group(91, Int(x < 0 ? id + 1 : x));
                b.Group(92, Int(y < 0 ? id + 2 : y));
                Point(b, 1010, at);
                b.Group(280, cycling);
                b.Group(93, "-1");
                b.Group(100, subclass);
                tail?.Invoke(b);
            });

            graph.Add(id, grip.Handle);
        }

        /// <summary>The two location components of a grip, X and Y, the nodes after it: each of a value and of a connection with X or Y after it.</summary>
        private static void Components(Graph graph, int parameter, int id, string value, string connection)
        {
            Component(graph, parameter, id + 1, value, connection + "X");
            Component(graph, parameter, id + 2, value, connection + "Y");
        }

        /// <summary>A location component of a grip: its value, and the parameter's connection it follows.</summary>
        private static void Component(Graph graph, int parameter, int id, string value, string connection)
        {
            DxfItem component = graph.File.AddObject("BLOCKGRIPLOCATIONCOMPONENT", null, b =>
            {
                Head(b, graph.Handle, id, null);
                b.Group(1, string.Empty);
                b.Group(70, "40");
                b.Group(140, value);
                b.Group(100, "AcDbBlockGripExpr");
                b.Group(91, Int(parameter));
                b.Group(300, connection);
            });

            graph.Add(id, component.Handle);
        }

        /// <summary>Two connections of a parameter's point to grips: their count (2), then each grip's id and what it gives.</summary>
        private static void Connections(
            DxfFile.Builder b,
            int count,
            int node,
            int first,
            int second,
            string connection
        )
        {
            b.Group(count, "2");
            b.Group(node, Int(first));
            b.Group(count + 130, connection);
            b.Group(node, Int(second));
            b.Group(count + 130, connection);
        }

        /// <summary>The head of a node's object: its owner, the graph, its id, and its name where it is a named element.</summary>
        private static void Head(DxfFile.Builder b, string graph, int id, string element)
        {
            b.Group(330, graph);
            b.Group(100, "AcDbEvalExpr");
            b.Group(90, Int(id));
            b.Group(98, Major);
            b.Group(99, Minor);

            if (element != null)
            {
                b.Group(100, "AcDbBlockElement");
                b.Group(300, element);
                b.Group(98, Major);
                b.Group(99, Minor);
                b.Group(1071, "0");
            }
        }

        /// <summary>A connection of a parameter's point to a grip: its count (1), the grip's id and what it gives.</summary>
        private static void Connection(DxfFile.Builder b, int count, int node, int grip, string connection)
        {
            b.Group(count, "1");
            b.Group(node, Int(grip));
            b.Group(count + 130, connection);
        }

        /// <summary>
        /// The value set of a distance: its flags (96), minimum, maximum and increment (141 to 143), and the list counted by 175;
        /// the flags 1 and noughts where there is none, as AutoCAD writes a set of None.
        /// </summary>
        private static void Values(DxfFile.Builder b, DxfBlockParameterValueSet set) =>
            Values(b, 96, 141, 175, set, "1", "0", "0");

        /// <summary>
        /// A value set as AutoCAD writes one: its flags (of the code given), minimum, maximum and increment (the three codes from
        /// the one given) and the list counted by its code, each of the code after the increment's; an increment of the flags 7
        /// and a list of the flags 8, of a distance or an angle. Where there is none, the flags, the minimum and the maximum given,
        /// as AutoCAD's samples write a set of None: 1 and noughts for a distance, 3 from nought to a whole turn for an angle.
        /// </summary>
        private static void Values(
            DxfFile.Builder b,
            int flags,
            int first,
            int count,
            DxfBlockParameterValueSet set,
            string none,
            string least,
            string most
        )
        {
            if (set == null)
            {
                b.Group(flags, none);
                b.Group(first, least);
                b.Group(first + 1, most);
                b.Group(first + 2, least);
                b.Group(count, "0");
                return;
            }

            b.Group(flags, set.IsList ? "8" : "7");
            b.Group(first, Real(set.Minimum));
            b.Group(first + 1, Real(set.Maximum));
            b.Group(first + 2, Real(set.Increment));
            IReadOnlyList<double> list = set.Values;
            b.Group(count, Int(list.Count));

            foreach (double value in list)
            {
                b.Group(first + 3, Real(value));
            }
        }

        private static void Point(DxfFile.Builder b, int code, GeoPoint3 point)
        {
            b.Group(code, Real(point.X));
            b.Group(code + 10, Real(point.Y));
            b.Group(code + 20, Real(point.Z));
        }

        private static string Real(double value) => Numbers.Exact(value + 0.0);

        /// <summary>A distance multiplier or an angle offset: 1 and nought as AutoCAD writes them (1.0, 0.0), another as a real.</summary>
        private static string Factor(double value) =>
            value == 1.0 ? "1.0"
            : value == 0.0 ? "0.0"
            : Real(value);

        private static string Int(int value) => value.ToString(CultureInfo.InvariantCulture);

        /// <summary>
        /// Gives an action of a dynamic block other entities, and a stretch another frame, in its record itself, as the Block
        /// Editor's Modify Selection Set of an action does: its node, name, place, offsets, multiplier, independent base, the
        /// parameters and actions it carries and the attribute definitions it holds stay as they were. Nothing is written where
        /// the entities are those the action holds and the frame is not asked for.
        /// </summary>
        /// <param name="block">The block.</param>
        /// <param name="node">The id of the action's node.</param>
        /// <param name="entities">The handles of the entities it is to hold, attribute definitions not among them.</param>
        /// <param name="written">The same action written anew on a copy of the drawing over those entities (and the frame), for
        /// the points a stretch holds of each and the frame's points; null where nothing is added and no frame is asked.</param>
        /// <param name="frame">Whether the frame of <paramref name="written"/> is taken, with the points it holds.</param>
        /// <exception cref="NotSupportedException">Thrown when what is asked cannot be patched without losing what the action
        /// holds; nothing is changed then.</exception>
        internal static void Reselect(
            DxfBlockTableRecord block,
            int node,
            IReadOnlyList<string> entities,
            DxfItem written,
            bool frame
        )
        {
            DxfItem action = Nodes(block).First(n => NodeId(n) == node);
            DxfFile file = block.File;
            var attributes = new HashSet<string>(
                block.Where(e => e is DxfAttributeDefinition).Select(e => e.Handle),
                StringComparer.OrdinalIgnoreCase
            );
            var wanted = new HashSet<string>(entities, StringComparer.OrdinalIgnoreCase);
            List<DxfTypedValue> groups = file.TailOf(action, 0);
            int start = groups.FindIndex(g => g.TypeCode == 100 && g.Value?.Trim() == "AcDbBlockAction");
            int count = groups.FindIndex(start + 1, g => g.TypeCode == 71);
            int after = count + 1;

            while (after < groups.Count && groups[after].TypeCode == 330)
            {
                after++;
            }

            List<string> held = groups.GetRange(count + 1, after - count - 1).ConvertAll(g => g.Value?.Trim());
            bool Plain(string handle) => file.ObjectItem(handle) == null && !attributes.Contains(handle);
            bool Stays(string handle) =>
                file.ObjectItem(handle) != null || attributes.Contains(handle) || wanted.Contains(handle);
            var kept = held.Where(Stays).ToList();
            var has = new HashSet<string>(held, StringComparer.OrdinalIgnoreCase);
            List<string> added = entities.Where(h => !has.Contains(h)).ToList();

            if (added.Count == 0 && kept.Count == held.Count && !frame)
            {
                return;
            }

            var result = new List<KeyValuePair<int, string>>();

            for (int i = start + 1; i < count; i++)
            {
                result.Add(new KeyValuePair<int, string>(groups[i].TypeCode, groups[i].Value));
            }

            result.Add(new KeyValuePair<int, string>(71, Int(kept.Count + added.Count)));
            kept.Concat(added).ToList().ForEach(h => result.Add(new KeyValuePair<int, string>(330, h)));
            List<DxfTypedValue> rest = groups.GetRange(after, groups.Count - after);

            if (action.Type == "BLOCKSTRETCHACTION")
            {
                rest = Stretched(
                    rest,
                    "AcDbBlockStretchAction",
                    72,
                    73,
                    331,
                    74,
                    94,
                    75,
                    written,
                    added,
                    frame,
                    Stays,
                    Plain
                );
            }
            else if (action.Type == "BLOCKPOLARSTRETCHACTION")
            {
                var turned = new HashSet<string>(
                    DxfDynamicProperties
                        .Section(action.Groups, "AcDbBlockPolarStretchAction")
                        .Where(g => g.TypeCode == 331)
                        .Select(g => g.Value?.Trim()),
                    StringComparer.OrdinalIgnoreCase
                );

                if (added.Exists(turned.Contains))
                {
                    throw new NotSupportedException(
                        "The polar stretch turns an entity given to it without stretching it: it is not stretched as well."
                    );
                }

                rest = Stretched(
                    rest,
                    "AcDbBlockPolarStretchAction",
                    73,
                    74,
                    332,
                    75,
                    76,
                    78,
                    written,
                    added,
                    frame,
                    Stays,
                    Plain
                );
            }

            rest.ForEach(g => result.Add(new KeyValuePair<int, string>(g.TypeCode, g.Value)));
            Graph graph = Graph.Of(block);
            file.ReplaceTail(action, start + 1, result);
            graph.Write();
        }

        /// <summary>
        /// The part of a stretch or a polar stretch after the 330s with the entries of its entities (the handle, the count of
        /// its points and their numbers) those of the entities kept, as they were, and of the entities added; with another frame
        /// the frame and every entry are those of the action written anew.
        /// </summary>
        private static List<DxfTypedValue> Stretched(
            List<DxfTypedValue> rest,
            string marker,
            int frameCount,
            int entryCount,
            int handleCode,
            int pointCount,
            int pointCode,
            int carriedCount,
            DxfItem written,
            List<string> added,
            bool frame,
            Func<string, bool> stays,
            Func<string, bool> plain
        )
        {
            // The entries: from the count of them, a handle each, followed by the count of its points and their numbers.
            (int At, int End, List<List<DxfTypedValue>> Each) Entries(List<DxfTypedValue> of)
            {
                int section = of.FindIndex(g => g.TypeCode == 100 && g.Value?.Trim() == marker);
                int at = of.FindIndex(section + 1, g => g.TypeCode == entryCount);
                var each = new List<List<DxfTypedValue>>();
                int i = at + 1;

                while (i < of.Count && of[i].TypeCode == handleCode)
                {
                    int end = i + 1;

                    while (end < of.Count && (of[end].TypeCode == pointCount || of[end].TypeCode == pointCode))
                    {
                        end++;
                    }

                    each.Add(of.GetRange(i, end - i));
                    i = end;
                }

                return (at, i, each);
            }

            var old = Entries(rest);
            var entries = new List<List<DxfTypedValue>>();
            List<List<DxfTypedValue>> fresh = null;
            List<DxfTypedValue> anew = null;

            if (written != null)
            {
                anew = written.Groups.ToList();
                fresh = Entries(anew).Each;
            }

            if (frame)
            {
                // What the old frame holds of a part carried, an attribute definition or a grip is not worked out here.
                if (
                    rest.Any(g => g.TypeCode == carriedCount && g.Value?.Trim() != "0")
                    || old.Each.Any(e => !plain(e[0].Value?.Trim()))
                )
                {
                    throw new NotSupportedException(
                        "The action stretches an attribute definition, a grip or a part of what it carries: its frame is not changed in place."
                    );
                }

                entries = fresh;
            }
            else
            {
                entries.AddRange(old.Each.Where(e => stays(e[0].Value?.Trim())));

                if (fresh != null)
                {
                    var more = new HashSet<string>(added, StringComparer.OrdinalIgnoreCase);
                    entries.AddRange(fresh.Where(e => more.Contains(e[0].Value?.Trim())));
                }
            }

            var result = rest.GetRange(0, old.At);
            result.Add(new DxfTypedValue(entryCount, Int(entries.Count)));
            entries.ForEach(result.AddRange);
            result.AddRange(rest.GetRange(old.End, rest.Count - old.End));

            if (frame)
            {
                // The frame: its count and the points after it, up to the next group of another code.
                List<DxfTypedValue> Frame(List<DxfTypedValue> of, out int at, out int length)
                {
                    int section = of.FindIndex(g => g.TypeCode == 100 && g.Value?.Trim() == marker);
                    at = of.FindIndex(section + 1, g => g.TypeCode == frameCount);
                    int end = at + 1;

                    while (end < of.Count && (of[end].TypeCode == 1011 || of[end].TypeCode == 1021))
                    {
                        end++;
                    }

                    length = end - at;
                    return of.GetRange(at, length);
                }

                List<DxfTypedValue> points = Frame(anew, out _, out _);
                Frame(result, out int from, out int was);
                result.RemoveRange(from, was);
                result.InsertRange(from, points);
            }

            return result;
        }

        /// <summary>Tags the entities of a dynamic block that have no tag of their own, as AutoCAD's Block Editor does when it saves.</summary>
        internal static void Tag(DxfBlockTableRecord block) => Graph.Tag(block);

        /// <summary>
        /// The evaluation graph of a dynamic block, its nodes and edges as its record holds them, to which nodes and edges are
        /// added and the record written anew: the four links of each node (its first and last edge in, its first and last edge
        /// out) and the five of each edge (the edges before and after it into the same node and out of the same node, then the
        /// edge it pairs with the other way, -1 for none) worked out from the order of the edges, as AutoCAD writes them.
        /// </summary>
        private sealed partial class Graph
        {
            private readonly DxfItem _item;
            private readonly List<int[]> _nodes = new List<int[]>(); // flags, id
            private readonly List<string> _handles = new List<string>();
            private readonly List<int[]> _edges = new List<int[]>(); // flags, kind, from index, to index, index of its pair
            private readonly HashSet<string> _names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            private int _last;
            private int _read; // how many nodes the record held when read
            private readonly Dictionary<string, string> _shownWith = new Dictionary<string, string>(); // a grip: its parameter
            private Dictionary<int, Carrying> _carried; // what the rule of CarryInFlips gave each flip action when read

            private Graph(DxfFile file, DxfItem item)
            {
                File = file;
                _item = item;
            }

            internal DxfFile File { get; }

            internal string Handle => _item.Handle;

            /// <summary>The id the next node is given: one above the last the graph gave (96) and every id of its nodes.</summary>
            internal int NextId
            {
                get
                {
                    int last = _last;
                    _nodes.ForEach(n => last = Math.Max(last, n[1]));
                    return last + 1;
                }
            }

            /// <summary>
            /// The graph of a block, made where it has none: the BLOCK_RECORD given its extension dictionary with the graph and
            /// the purge preventer, and its extended data of the dynamic block (its true name and a new GUID) where it has none;
            /// each entity of the block without a tag given the next, and the record the tag after the last.
            /// </summary>
            internal static Graph Of(DxfBlockTableRecord block)
            {
                DxfFile file = block.File;
                block.CreateExtensionDictionary();
                DxfDBDictionary dictionary = block.ExtensionDictionary;
                DxfItem item = dictionary.Contains("ACAD_ENHANCEDBLOCK")
                    ? dictionary.GetAt("ACAD_ENHANCEDBLOCK")?.Item
                    : null;

                if (item == null || item.Type != "ACAD_EVALUATION_GRAPH")
                {
                    item = dictionary.Add("ACAD_ENHANCEDBLOCK", "ACAD_EVALUATION_GRAPH", b =>
                    {
                        b.Group(100, "AcDbEvalGraph");
                        b.Group(96, "0");
                        b.Group(97, "0");
                    });

                    if (!dictionary.Contains("AcDbDynamicBlockRoundTripPurgePreventer"))
                    {
                        dictionary.Add(
                            "AcDbDynamicBlockRoundTripPurgePreventer",
                            "ACDB_DYNAMICBLOCKPURGEPREVENTER_VERSION",
                            b =>
                            {
                                b.Group(100, "AcDbDynamicBlockPurgePreventer");
                                b.Group(70, "1");
                            }
                        );
                    }

                    file.AddClass("ACAD_EVALUATION_GRAPH", "AcDbEvalGraph", 1153);
                    file.AddClass("ACDB_DYNAMICBLOCKPURGEPREVENTER_VERSION", "AcDbDynamicBlockPurgePreventer", 1153);
                }

                Tag(block);
                var graph = new Graph(file, item);
                graph.Read();
                graph._carried = graph.Carries();

                // A graph made anew for a block whose graph was taken out goes on above the nodes its INSERTs still hold values of.
                if (graph._nodes.Count == 0 && graph._last == 0)
                {
                    graph._last = DxfDynamicProperties.HighestSavedNode(block);
                }

                return graph;
            }

            /// <summary>
            /// The extended data of the dynamic block on its BLOCK_RECORD, and a tag on each of its entities that has none: the
            /// application AcDbBlockRepETag with 1070 1, the tag (1071) and the entity's own handle (1005), as AutoCAD tags them;
            /// the record's 1071 the tag after the last. A copy that still holds the tag of the entity it was copied from is
            /// given one of its own.
            /// </summary>
            internal static void Tag(DxfBlockTableRecord block)
            {
                int next = Tagged(block.GetXDataForApplication("AcDbBlockRepETag"));
                var untagged = new List<DxfEntity>();
                var stale = new List<DxfEntity>();
                var own = new HashSet<int>();

                foreach (DxfEntity entity in block)
                {
                    IReadOnlyList<DxfTypedValue> tag = entity.GetXDataForApplication("AcDbBlockRepETag");

                    if (tag != null && HoldsHandle(tag, entity.Handle))
                    {
                        own.Add(Tagged(tag));
                    }
                }

                foreach (DxfEntity entity in block)
                {
                    IReadOnlyList<DxfTypedValue> tag = entity.GetXDataForApplication("AcDbBlockRepETag");

                    if (tag == null || !HoldsHandle(tag, entity.Handle) && !own.Add(Tagged(tag)))
                    {
                        untagged.Add(entity);
                    }
                    else
                    {
                        next = Math.Max(next, Tagged(tag) + 1);

                        // AutoCAD writes a null 1005 for an attribute definition: a tag that names nothing stays.
                        if (!HoldsHandle(tag, entity.Handle) && !HoldsHandle(tag, "0"))
                        {
                            stale.Add(entity);
                        }
                    }
                }

                // A tag no other entity holds that names another handle, as a copy whose source was erased in the editor: the
                // number is kept and the handle is the entity's own, else AutoCAD 2021's AUDIT finds "XData Handle Unknown".
                foreach (DxfEntity entity in stale)
                {
                    entity.XData = new[]
                    {
                        new DxfTypedValue(1001, "AcDbBlockRepETag"),
                        new DxfTypedValue(1070, "1"),
                        new DxfTypedValue(1071, Int(Tagged(entity.GetXDataForApplication("AcDbBlockRepETag")))),
                        new DxfTypedValue(1005, entity.Handle),
                    };
                }

                foreach (DxfEntity entity in untagged)
                {
                    entity.XData = new[]
                    {
                        new DxfTypedValue(1001, "AcDbBlockRepETag"),
                        new DxfTypedValue(1070, "1"),
                        new DxfTypedValue(1071, Int(next++)),
                        new DxfTypedValue(1005, entity.Handle),
                    };
                }

                var data = new List<DxfTypedValue>();

                if (block.GetXDataForApplication("AcDbDynamicBlockTrueName") == null)
                {
                    data.Add(new DxfTypedValue(1001, "AcDbDynamicBlockTrueName"));
                    data.Add(new DxfTypedValue(1000, block.Name));
                }

                if (block.GetXDataForApplication("AcDbDynamicBlockGUID") == null)
                {
                    data.Add(new DxfTypedValue(1001, "AcDbDynamicBlockGUID"));
                    data.Add(
                        new DxfTypedValue(
                            1000,
                            Guid.NewGuid().ToString("B", CultureInfo.InvariantCulture).ToUpperInvariant()
                        )
                    );
                }

                data.Add(new DxfTypedValue(1001, "AcDbBlockRepETag"));
                data.Add(new DxfTypedValue(1070, "1"));
                data.Add(new DxfTypedValue(1071, Int(next)));
                block.WriteXData(data, false);
            }

            private static bool HoldsHandle(IReadOnlyList<DxfTypedValue> tag, string handle)
            {
                return tag.Any(g => g.TypeCode == 1005 && DxfDatabase.SameHandle(g.Value?.Trim(), handle));
            }

            /// <summary>The tag of an application's data of AcDbBlockRepETag (its 1071); nought where it has none.</summary>
            private static int Tagged(IReadOnlyList<DxfTypedValue> data)
            {
                foreach (DxfTypedValue group in data ?? (IReadOnlyList<DxfTypedValue>)new DxfTypedValue[0])
                {
                    if (
                        group.TypeCode == 1071
                        && int.TryParse(
                            group.Value?.Trim(),
                            NumberStyles.Integer,
                            CultureInfo.InvariantCulture,
                            out int tag
                        )
                    )
                    {
                        return tag;
                    }
                }

                return 0;
            }

            /// <summary>Whether a node of the id is in the graph.</summary>
            internal bool HasNode(int id) => _nodes.Exists(n => n[1] == id);

            /// <summary>The ids of the nodes that go with a parameter or an action, itself first: for a parameter its grips, their location components and the actions it has; for an action itself alone.</summary>
            /// <exception cref="NotSupportedException">Thrown when the parameter is read by a lookup action or a block properties table, which take it as an input.</exception>
            internal List<int> Attached(int id)
            {
                int at = _nodes.FindIndex(n => n[1] == id);
                var found = new List<int> { id };
                string root = at < 0 ? null : File.ObjectItem(_handles[at])?.Type;

                if (at < 0 || root == null || root.EndsWith("ACTION", StringComparison.Ordinal))
                {
                    return found;
                }

                foreach (int[] edge in _edges)
                {
                    int other =
                        edge[2] == at ? edge[3]
                        : edge[3] == at ? edge[2]
                        : -1;

                    if (other < 0 || found.Contains(_nodes[other][1]))
                    {
                        continue;
                    }

                    string type = File.ObjectItem(_handles[other])?.Type ?? string.Empty;

                    if (type.EndsWith("GRIP", StringComparison.Ordinal) || type == "BLOCKGRIPLOCATIONCOMPONENT")
                    {
                        found.Add(_nodes[other][1]);
                    }
                    else if (type == "BLOCKLOOKUPACTION" && root != "BLOCKLOOKUPPARAMETER")
                    {
                        throw new NotSupportedException("The parameter is an input of a lookup table.");
                    }
                    else if (type == "BLOCKPROPERTIESTABLE" && root != "BLOCKPROPERTIESTABLE")
                    {
                        throw new NotSupportedException("The parameter is a column of a block properties table.");
                    }
                    else if (type.EndsWith("ACTION", StringComparison.Ordinal))
                    {
                        found.Add(_nodes[other][1]);
                    }
                }

                return found;
            }

            /// <summary>The handle of the object of a node; null where there is none.</summary>
            internal string HandleOf(int id)
            {
                int at = _nodes.FindIndex(n => n[1] == id);
                return at < 0 ? null : _handles[at];
            }

            /// <summary>The ids of the graph's nodes.</summary>
            internal IEnumerable<int> Ids => _nodes.ConvertAll(n => n[1]);

            /// <summary>Gives the nodes copied the edges among the nodes they are copies of, by ids.</summary>
            /// <summary>
            /// The edges of an action given to its copy, the other end the copy of a node where
            /// <paramref name="nodes"/> names one. An edge to what the action holds, or from a flip that holds it, is given only
            /// to the copy of that other end.
            /// </summary>
            internal void CopyEdgesOf(int action, int copy, IReadOnlyDictionary<int, int> nodes)
            {
                int count = _edges.Count;
                var made = new Dictionary<int, int>();

                for (int k = 0; k < count; k++)
                {
                    int[] edge = _edges[k];
                    int from = _nodes[edge[2]][1],
                        to = _nodes[edge[3]][1];

                    if (from != action && to != action)
                    {
                        continue;
                    }

                    if (
                        (from == action && !nodes.ContainsKey(to))
                        || (
                            to == action
                            && !nodes.ContainsKey(from)
                            && (
                                File.ObjectItem(_handles[edge[2]])?.Type.EndsWith("ACTION", StringComparison.Ordinal)
                                ?? false
                            )
                        )
                    )
                    {
                        continue;
                    }

                    made[k] = _edges.Count;
                    Link(
                        from == action ? copy
                            : nodes.TryGetValue(from, out int of) ? of
                            : from,
                        to == action ? copy
                            : nodes.TryGetValue(to, out int at) ? at
                            : to,
                        edge[1]
                    );
                    _edges[_edges.Count - 1][0] = edge[0];
                    _edges[_edges.Count - 1][4] = edge[4];
                }

                PairCopies(made);
            }

            internal void CopyEdges(Dictionary<int, int> copies)
            {
                int count = _edges.Count;
                var made = new Dictionary<int, int>();

                for (int k = 0; k < count; k++)
                {
                    int[] edge = _edges[k];

                    if (
                        copies.TryGetValue(_nodes[edge[2]][1], out int from)
                        && copies.TryGetValue(_nodes[edge[3]][1], out int to)
                    )
                    {
                        made[k] = _edges.Count;
                        Link(from, to, edge[1]);
                        _edges[_edges.Count - 1][0] = edge[0];
                        _edges[_edges.Count - 1][4] = edge[4];
                    }
                }

                PairCopies(made);
            }

            /// <summary>
            /// Makes edges copied name the copies of their pairs, by their places in the graph: a copy whose pair was not
            /// copied names none. An action and a parameter it carries are two edges that name each other, and AutoCAD 2021
            /// listed no property of a block whose copies of them did not.
            /// </summary>
            private void PairCopies(Dictionary<int, int> made)
            {
                foreach (int copy in made.Values)
                {
                    int pair = _edges[copy][4];
                    _edges[copy][4] = pair >= 0 && made.TryGetValue(pair, out int moved) ? moved : -1;
                }
            }

            /// <summary>The number of nodes the graph holds.</summary>
            internal int Count => _nodes.Count;

            /// <summary>Takes a node and every edge that touches it out of the graph; the ids of the others stay, and the next id is not one given before.</summary>
            internal void Remove(int id)
            {
                int at = _nodes.FindIndex(n => n[1] == id);

                if (at < 0)
                {
                    return;
                }

                _nodes.RemoveAt(at);
                _handles.RemoveAt(at);

                if (at < _read)
                {
                    _read--;
                }

                Unlink(edge => edge[2] == at || edge[3] == at);

                foreach (int[] edge in _edges)
                {
                    edge[2] -= edge[2] > at ? 1 : 0;
                    edge[3] -= edge[3] > at ? 1 : 0;
                }
            }

            /// <summary>Takes the edges from one node to another, by their places in the graph, out of it.</summary>
            private void Unlink(int from, int to) => Unlink(edge => edge[2] == from && edge[3] == to);

            /// <summary>Takes the edges the test picks out of the graph, the links of the others to their pairs kept.</summary>
            private void Unlink(Predicate<int[]> doomed)
            {
                var kept = new List<int[]>();
                var moved = new int[_edges.Count];

                for (int k = 0; k < _edges.Count; k++)
                {
                    int[] edge = _edges[k];

                    if (doomed(edge))
                    {
                        moved[k] = -1;
                        continue;
                    }

                    moved[k] = kept.Count;
                    kept.Add(edge);
                }

                foreach (int[] edge in kept)
                {
                    edge[4] = edge[4] >= 0 && edge[4] < moved.Length ? moved[edge[4]] : -1;
                }

                _edges.Clear();
                _edges.AddRange(kept);
            }

            /// <summary>Gives the graph's record the extended data of an application naming a node by its id (1071), as AutoCAD names its block properties table (AcadBPTGraphNodeId).</summary>
            internal void Name(string application, int id) =>
                DxfDBObject.OfObject(_item).XData = new[]
                {
                    new DxfTypedValue(1001, application),
                    new DxfTypedValue(1071, Int(id)),
                };

            /// <summary>Takes an application's extended data off the graph's record.</summary>
            internal void Unname(string application) =>
                DxfDBObject.OfObject(_item).XData = new[] { new DxfTypedValue(1001, application) };

            /// <summary>The first of a name, then of the name with 1, 2 and on after it, that no element of the graph has, as AutoCAD names its parameters and actions.</summary>
            internal string FreeName(string name)
            {
                string free = name;

                for (int i = 1; _names.Contains(free); i++)
                {
                    free = name + i.ToString(CultureInfo.InvariantCulture);
                }

                _names.Add(free);
                return free;
            }

            internal void Add(int id, string handle)
            {
                _nodes.Add(new[] { 32, id });
                _handles.Add(handle);
            }

            /// <summary>An edge from one node to another, by their ids, of a kind (94): 1 to a grip's component, 2 to a parameter or an action.</summary>
            internal void Link(int from, int to, int kind) =>
                _edges.Add(
                    new[] { 0, kind, _nodes.FindIndex(n => n[1] == from), _nodes.FindIndex(n => n[1] == to), -1 }
                );

            /// <summary>
            /// Two edges between two nodes, by their ids, one each way, of a kind (the connections the action reads or sets), each
            /// naming the other as its pair (its fifth link) and of the flags 4 (93), as AutoCAD pairs and flags the edges of a
            /// lookup action and its parameters: AutoCAD 2021 read a block whose pairs were of the flags nought as dynamic, but
            /// no INSERT of it (plugin v21, 24e-e).
            /// </summary>
            internal void LinkPair(int from, int to, int kind)
            {
                int k = _edges.Count;
                int a = _nodes.FindIndex(n => n[1] == from);
                int b = _nodes.FindIndex(n => n[1] == to);
                _edges.Add(new[] { 4, kind, a, b, k + 1 });
                _edges.Add(new[] { 4, kind, b, a, k });
            }

            /// <summary>
            /// The edges of a lookup action to the parameters its table reads and to those it gives, by their ids, made anew as
            /// <see cref="LinkPair"/> makes them: the inputs' first, each of as many connections as the table reads of it. The
            /// edges are left as they are where they say the same already.
            /// </summary>
            internal void Relink(int action, List<KeyValuePair<int, int>> inputs, List<int> outputs)
            {
                int at = _nodes.FindIndex(n => n[1] == action);
                Func<int, int> place = id => _nodes.FindIndex(n => n[1] == id);
                var wanted = new List<string>();
                inputs.ForEach(i =>
                {
                    wanted.Add(place(i.Key) + " " + at + " " + i.Value);
                    wanted.Add(at + " " + place(i.Key) + " " + i.Value);
                });
                outputs.ForEach(o =>
                {
                    wanted.Add(at + " " + place(o) + " 1");
                    wanted.Add(place(o) + " " + at + " 1");
                });
                List<string> now = _edges
                    .FindAll(e => e[2] == at || e[3] == at)
                    .ConvertAll(e => e[2] + " " + e[3] + " " + e[1]);
                now.Sort(StringComparer.Ordinal);
                wanted.Sort(StringComparer.Ordinal);

                if (string.Join(";", now) == string.Join(";", wanted))
                {
                    return;
                }

                Unlink(edge => edge[2] == at || edge[3] == at);
                inputs.ForEach(i => LinkPair(i.Key, action, i.Value));
                outputs.ForEach(o => LinkPair(action, o, 1));
            }

            /// <summary>Reads the nodes and edges the record holds, and the names of the elements of its nodes.</summary>
            private void Read()
            {
                List<DxfTypedValue> groups = File.TailOf(_item, 0);
                int at = groups.FindIndex(g => g.TypeCode == 100 && g.Value?.Trim() == "AcDbEvalGraph") + 1;

                if (at < groups.Count && groups[at].TypeCode == 96)
                {
                    _last = Number(groups[at].Value);
                }

                while (at < groups.Count && (groups[at].TypeCode == 96 || groups[at].TypeCode == 97))
                {
                    at++;
                }

                while (at + 7 < groups.Count && groups[at].TypeCode == 91)
                {
                    _nodes.Add(new[] { Number(groups[at + 1].Value), Number(groups[at + 2].Value) });
                    _handles.Add(groups[at + 3].Value?.Trim());
                    at += 8;
                }

                _read = _nodes.Count;

                while (at + 9 < groups.Count && groups[at].TypeCode == 92)
                {
                    _edges.Add(
                        new[]
                        {
                            Number(groups[at + 1].Value),
                            Number(groups[at + 2].Value),
                            Number(groups[at + 3].Value),
                            Number(groups[at + 4].Value),
                            Number(groups[at + 9].Value),
                        }
                    );
                    at += 10;
                }

                foreach (string handle in _handles)
                {
                    DxfItem node = File.ObjectItem(handle);
                    IReadOnlyList<DxfTypedValue> own = node?.Groups
                        ?? (IReadOnlyList<DxfTypedValue>)new DxfTypedValue[0];
                    int marker = -1;

                    for (int i = 0; i < own.Count; i++)
                    {
                        if (own[i].TypeCode == 100)
                        {
                            marker = own[i].Value?.Trim() == "AcDbBlockElement" ? i : -1;
                        }
                        else if (marker >= 0 && own[i].TypeCode == 300)
                        {
                            _names.Add(DxfReader.NameOf(own[i].Value ?? string.Empty));
                            break;
                        }
                    }
                }
            }

            /// <summary>Writes the record anew after its subclass marker: the last id given, twice, then the nodes and the edges.</summary>
            internal void Write()
            {
                CarryInFlips();
                List<DxfTypedValue> groups = File.TailOf(_item, 0);
                int from = groups.FindIndex(g => g.TypeCode == 100 && g.Value?.Trim() == "AcDbEvalGraph") + 1;
                var written = new List<KeyValuePair<int, string>>();
                string last = Int(NextId - 1);
                written.Add(Pair(96, last));
                written.Add(Pair(97, last));

                for (int i = 0; i < _nodes.Count; i++)
                {
                    List<int> into = Edges(3, i);
                    List<int> outOf = Edges(2, i);
                    written.Add(Pair(91, Int(i)));
                    written.Add(Pair(93, Int(_nodes[i][0])));
                    written.Add(Pair(95, Int(_nodes[i][1])));
                    written.Add(Pair(360, _handles[i]));
                    written.Add(Pair(92, Int(into.Count > 0 ? into[0] : -1)));
                    written.Add(Pair(92, Int(into.Count > 0 ? into[into.Count - 1] : -1)));
                    written.Add(Pair(92, Int(outOf.Count > 0 ? outOf[0] : -1)));
                    written.Add(Pair(92, Int(outOf.Count > 0 ? outOf[outOf.Count - 1] : -1)));
                }

                for (int k = 0; k < _edges.Count; k++)
                {
                    int[] edge = _edges[k];
                    List<int> into = Edges(3, edge[3]);
                    List<int> outOf = Edges(2, edge[2]);
                    int i = into.IndexOf(k);
                    int o = outOf.IndexOf(k);
                    written.Add(Pair(92, Int(k)));
                    written.Add(Pair(93, Int(edge[0])));
                    written.Add(Pair(94, Int(edge[1])));
                    written.Add(Pair(91, Int(edge[2])));
                    written.Add(Pair(91, Int(edge[3])));
                    written.Add(Pair(92, Int(i > 0 ? into[i - 1] : -1)));
                    written.Add(Pair(92, Int(i + 1 < into.Count ? into[i + 1] : -1)));
                    written.Add(Pair(92, Int(o > 0 ? outOf[o - 1] : -1)));
                    written.Add(Pair(92, Int(o + 1 < outOf.Count ? outOf[o + 1] : -1)));
                    written.Add(Pair(92, Int(edge[4])));
                }

                File.ReplaceTail(_item, from, written);
                ListInStates();
            }

            /// <summary>What goes over with a flip: the node ids of the parameters and of the actions.</summary>
            private sealed class Carrying
            {
                internal List<int> Parameters { get; } = new List<int>();

                internal List<int> Actions { get; } = new List<int>();

                /// <summary>The parameters the flip cannot hold: an action of theirs works on an entity it leaves.</summary>
                internal HashSet<int> Left { get; } = new HashSet<int>();
            }

            /// <summary>
            /// Gives each flip action what goes over with the entities it mirrors, as AutoCAD 2021 wrote the flips of its Door
            /// sample: the parameters all of whose actions have all their entities among the flip's, those actions, and the
            /// parameters' grips. The node ids of the parameters and actions are listed after the count 70 (91), their objects and
            /// the grips among what the flip works on (330), and an edge leads from the flip to each action, so that the action is
            /// worked before the flip. Without them AutoCAD 2021 stretched a flipped panel from where its last flip left it. An
            /// action of a parameter the flip cannot hold is not listed either: AutoCAD 2021 mirrored the angle offset of one
            /// that was, and not the parameter's change it turns (check df1). A flip holds another flip parameter where it
            /// mirrors all that one's flip does and the two lines cross at a right angle. Only what an edit changes is written: a
            /// flip AutoCAD made keeps what it was given in BEDIT where the block is edited elsewhere.
            /// </summary>
            private void CarryInFlips()
            {
                Dictionary<int, Carrying> now = Carries();

                for (int f = 0; f < _nodes.Count; f++)
                {
                    int id = _nodes[f][1];

                    if (!now.TryGetValue(id, out Carrying carrying))
                    {
                        continue;
                    }

                    if (!_carried.TryGetValue(id, out Carrying before))
                    {
                        before = new Carrying();
                    }

                    Carry(
                        f,
                        carrying.Parameters.FindAll(p => !before.Parameters.Contains(p)),
                        carrying.Actions.FindAll(a => !before.Actions.Contains(a)),
                        before.Parameters.FindAll(carrying.Left.Contains),
                        before.Actions.FindAll(a => !carrying.Actions.Contains(a))
                    );
                }

                _carried = now;
            }

            /// <summary>What the rule of <see cref="CarryInFlips"/> gives each flip action of the graph as it stands, by the flip's node id.</summary>
            private Dictionary<int, Carrying> Carries()
            {
                var found = new Dictionary<int, Carrying>();
                var nodes = new List<DxfItem>();
                _handles.ForEach(h => nodes.Add(File.ObjectItem(h)));

                for (int f = 0; f < nodes.Count; f++)
                {
                    if (nodes[f]?.Type != "BLOCKFLIPACTION")
                    {
                        continue;
                    }

                    var flipped = new HashSet<string>(EntitiesOf(File, nodes[f]), StringComparer.OrdinalIgnoreCase);
                    int own = ParameterOf(nodes[f]);
                    var carrying = new Carrying();

                    // The parameters whose actions the flip holds, and those with an action it does not hold.
                    var held = new List<int>();
                    HashSet<int> left = carrying.Left;
                    var actions = new List<KeyValuePair<int, int>>(); // the action's node, its parameter

                    for (int a = 0; a < nodes.Count; a++)
                    {
                        string type = nodes[a]?.Type ?? string.Empty;

                        if (!type.EndsWith("ACTION", StringComparison.Ordinal) || type == "BLOCKLOOKUPACTION" || a == f)
                        {
                            continue;
                        }

                        List<string> acted = EntitiesOf(File, nodes[a]);
                        int parameter = ParameterOf(nodes[a]);
                        bool all = acted.Count > 0 && acted.TrueForAll(flipped.Contains);

                        if (type == "BLOCKFLIPACTION")
                        {
                            if (all && parameter != own && Square(own, parameter) && !held.Contains(parameter))
                            {
                                held.Add(parameter);
                            }
                        }
                        else if (all)
                        {
                            actions.Add(new KeyValuePair<int, int>(_nodes[a][1], parameter));

                            if (!held.Contains(parameter))
                            {
                                held.Add(parameter);
                            }
                        }
                        else
                        {
                            left.Add(parameter);
                        }
                    }

                    held.RemoveAll(left.Contains);
                    carrying.Parameters.AddRange(held);
                    actions.ForEach(a =>
                    {
                        if (!left.Contains(a.Value))
                        {
                            carrying.Actions.Add(a.Key);
                        }
                    });
                    found[_nodes[f][1]] = carrying;
                }

                return found;
            }

            /// <summary>
            /// Writes into a flip action's record the parameters and actions it now holds, by their node ids, that it does not
            /// list yet, with the edges to the actions, and takes off those it holds no more.
            /// </summary>
            private void Carry(
                int flip,
                List<int> parameters,
                List<int> actions,
                List<int> droppedParameters,
                List<int> droppedActions
            )
            {
                DxfItem record = File.ObjectItem(_handles[flip]);
                List<DxfTypedValue> groups = File.TailOf(record, 0);
                int from = groups.FindIndex(g => g.TypeCode == 100 && g.Value?.Trim() == "AcDbBlockAction");
                int to = groups.FindIndex(from + 1, g => g.TypeCode == 1010);

                if (from < 0 || to < 0)
                {
                    return;
                }

                List<DxfTypedValue> head = groups.GetRange(from, to - from);
                List<string> ids = head.FindAll(g => g.TypeCode == 91).ConvertAll(g => g.Value?.Trim());
                List<string> acted = head.FindAll(g => g.TypeCode == 330).ConvertAll(g => g.Value?.Trim());
                bool changed = false;

                void Take(int at)
                {
                    if (!acted.Exists(h => DxfDatabase.SameHandle(h, _handles[at])))
                    {
                        acted.Add(_handles[at]);
                        changed = true;
                    }
                }

                void List(int at)
                {
                    string id = Int(_nodes[at][1]);

                    if (!ids.Contains(id))
                    {
                        ids.Add(id);
                        changed = true;
                    }

                    Take(at);
                }

                void Drop(int at)
                {
                    changed |= acted.RemoveAll(h => DxfDatabase.SameHandle(h, _handles[at])) > 0;
                }

                List<int> Grips(int at) =>
                    _edges
                        .FindAll(e =>
                            e[3] == at
                            && (
                                File.ObjectItem(_handles[e[2]])?.Type.EndsWith("GRIP", StringComparison.Ordinal)
                                ?? false
                            )
                        )
                        .ConvertAll(e => e[2]);

                foreach (int parameter in droppedParameters)
                {
                    int at = _nodes.FindIndex(n => n[1] == parameter);

                    if (at >= 0)
                    {
                        changed |= ids.Remove(Int(parameter));
                        Drop(at);
                        Grips(at).ForEach(Drop);
                    }
                }

                foreach (int action in droppedActions)
                {
                    int at = _nodes.FindIndex(n => n[1] == action);

                    if (at >= 0)
                    {
                        changed |= ids.Remove(Int(action));
                        Drop(at);
                        Unlink(flip, at);
                    }
                }

                foreach (int parameter in parameters)
                {
                    int at = _nodes.FindIndex(n => n[1] == parameter);

                    if (at >= 0)
                    {
                        List(at);
                        Grips(at).ForEach(Take);
                    }
                }

                foreach (int action in actions)
                {
                    int at = _nodes.FindIndex(n => n[1] == action);

                    if (at < 0)
                    {
                        continue;
                    }

                    List(at);

                    if (!_edges.Exists(e => e[2] == flip && e[3] == at))
                    {
                        Link(_nodes[flip][1], action, 1);
                    }
                }

                if (changed)
                {
                    WriteHead(record, groups, from, to, ids, acted);
                }
            }

            /// <summary>Writes the head of an action's record anew: the node ids it carries (91) and what it works on (330).</summary>
            private void WriteHead(
                DxfItem record,
                List<DxfTypedValue> groups,
                int from,
                int to,
                List<string> ids,
                List<string> acted
            )
            {
                var written = new List<KeyValuePair<int, string>>
                {
                    Pair(100, "AcDbBlockAction"),
                    Pair(70, Int(ids.Count)),
                };
                ids.ForEach(id => written.Add(Pair(91, id)));
                written.Add(Pair(71, Int(acted.Count)));
                acted.ForEach(h => written.Add(Pair(330, h)));

                for (int i = to; i < groups.Count; i++)
                {
                    written.Add(Pair(groups[i].TypeCode, groups[i].Value));
                }

                File.ReplaceTail(record, from, written);
            }

            /// <summary>
            /// Gives an action just written the parameters carried, as AutoCAD's Block Editor writes a selection that holds them:
            /// their node ids (91, counted by 70), and among what it works on (330) each one's object and grips.
            /// </summary>
            internal void Take(DxfItem action, DxfBlockTableRecord block, List<Taken> carried)
            {
                if (carried == null || carried.Count == 0)
                {
                    return;
                }

                List<DxfTypedValue> groups = File.TailOf(action, 0);
                int from = groups.FindIndex(g => g.TypeCode == 100 && g.Value?.Trim() == "AcDbBlockAction");
                int to = groups.FindIndex(from + 1, g => g.TypeCode == 1010);
                List<DxfTypedValue> head = groups.GetRange(from, to - from);
                List<string> ids = head.FindAll(g => g.TypeCode == 91).ConvertAll(g => g.Value?.Trim());
                List<string> acted = head.FindAll(g => g.TypeCode == 330).ConvertAll(g => g.Value?.Trim());

                foreach (Taken taken in carried)
                {
                    Known(this, block, taken.Node, taken.Label);
                    int at = _nodes.FindIndex(n => n[1] == taken.Node);
                    ids.Add(Int(taken.Node));
                    acted.Add(_handles[at]);

                    foreach (int[] edge in _edges)
                    {
                        DxfItem grip = edge[3] == at ? File.ObjectItem(_handles[edge[2]]) : null;

                        if (grip == null || !grip.Type.EndsWith("GRIP", StringComparison.Ordinal))
                        {
                            continue;
                        }

                        double[] p = DxfDynamicProperties.PointOf(
                            DxfDynamicProperties.Section(grip.Groups, "AcDbBlockGrip"),
                            1010
                        );

                        if (p != null && taken.Takes(new GeoPoint2(p[0], p[1])))
                        {
                            acted.Add(grip.Handle);
                        }
                    }
                }

                WriteHead(action, groups, from, to, ids, acted);
            }

            /// <summary>Takes the nodes about to be removed, by their ids and handles, off what each action left holds.</summary>
            internal void Uncarry(List<int> ids, List<string> handles)
            {
                foreach (string handle in _handles)
                {
                    DxfItem node = File.ObjectItem(handle);

                    if (node?.Type != "BLOCKFLIPACTION" || handles.Contains(handle))
                    {
                        continue;
                    }

                    List<DxfTypedValue> groups = File.TailOf(node, 0);
                    int from = groups.FindIndex(g => g.TypeCode == 100 && g.Value?.Trim() == "AcDbBlockAction");
                    int to = groups.FindIndex(from + 1, g => g.TypeCode == 1010);

                    if (from < 0 || to < 0)
                    {
                        continue;
                    }

                    List<DxfTypedValue> head = groups.GetRange(from, to - from);
                    List<DxfTypedValue> kept = head.FindAll(g =>
                        !(g.TypeCode == 91 && ids.Exists(id => Int(id) == g.Value?.Trim()))
                        && !(g.TypeCode == 330 && handles.Exists(h => DxfDatabase.SameHandle(h, g.Value?.Trim())))
                    );

                    if (kept.Count == head.Count)
                    {
                        continue;
                    }

                    var written = new List<KeyValuePair<int, string>>();

                    foreach (DxfTypedValue group in kept)
                    {
                        int code = group.TypeCode;
                        string value =
                            code == 70 ? Int(kept.FindAll(g => g.TypeCode == 91).Count)
                            : code == 71 ? Int(kept.FindAll(g => g.TypeCode == 330).Count)
                            : group.Value;
                        written.Add(Pair(code, value));
                    }

                    for (int i = to; i < groups.Count; i++)
                    {
                        written.Add(Pair(groups[i].TypeCode, groups[i].Value));
                    }

                    File.ReplaceTail(node, from, written);
                }
            }

            /// <summary>The id of the parameter an action follows: the first connection (92) after its selection; -1 for none.</summary>
            internal static int ParameterOf(DxfItem action)
            {
                bool past = false;

                foreach (DxfTypedValue group in action.Groups)
                {
                    past |= group.TypeCode == 100 && group.Value?.Trim() == "AcDbBlockAction";

                    if (past && group.TypeCode == 92)
                    {
                        return Number(group.Value);
                    }
                }

                return -1;
            }

            /// <summary>Whether the reflection lines of two flip parameters, by their ids, cross at a right angle.</summary>
            private bool Square(int first, int second)
            {
                GeoVector3? Of(int id)
                {
                    int at = _nodes.FindIndex(n => n[1] == id);
                    DxfItem parameter = at < 0 ? null : File.ObjectItem(_handles[at]);
                    return parameter == null ? null : Along(parameter);
                }

                return DxfDynamicBlockWriter.Square(Of(first), Of(second));
            }

            /// <summary>Has the visibility states list a grip added, by its node's id, only where they list its parameter.</summary>
            internal void ShowWith(int grip, int parameter) => _shownWith[HandleOf(grip)] = HandleOf(parameter);

            /// <summary>
            /// Lists in each state of the block's visibility parameter (the 333s after its 95) the parameters, their grips and the
            /// actions added since the record was read, after those it lists; every one of the graph where the visibility
            /// parameter is new. AutoCAD 2021 saved each state of its Door sample so: every parameter but the visibility parameter
            /// and the base point, every grip but the visibility grip and every action, in the order of the nodes; a state that
            /// lists none hides them, AutoCAD reading their properties as not visible in it and showing none of their grips
            /// (plugin GhDb1). A node a state lists already is not listed again; a state that leaves out a node read is left so,
            /// and a grip made for a parameter read (<see cref="ShowWith"/>) is listed only where its parameter is.
            /// </summary>
            private void ListInStates()
            {
                int v = _handles.FindIndex(h => File.ObjectItem(h)?.Type == "BLOCKVISIBILITYPARAMETER");

                if (v < 0)
                {
                    return;
                }

                var added = new List<string>();

                for (int i = v >= _read ? 0 : _read; i < _handles.Count; i++)
                {
                    if (Listed(File.ObjectItem(_handles[i])?.Type))
                    {
                        added.Add(_handles[i]);
                    }
                }

                DxfItem visibility = File.ObjectItem(_handles[v]);
                List<DxfTypedValue> groups = File.TailOf(visibility, 0);
                int at = groups.FindIndex(g => g.TypeCode == 100 && g.Value?.Trim() == "AcDbBlockVisibilityParameter");

                if (added.Count == 0 || at < 0)
                {
                    return;
                }

                var written = new List<KeyValuePair<int, string>>();
                bool state = false;

                for (int i = at; i < groups.Count; i++)
                {
                    DxfTypedValue group = groups[i];
                    state |= group.TypeCode == 303;

                    if (!state || group.TypeCode != 95)
                    {
                        written.Add(Pair(group.TypeCode, group.Value));
                        continue;
                    }

                    var shown = new List<string>();

                    while (i + 1 < groups.Count && groups[i + 1].TypeCode == 333)
                    {
                        shown.Add(groups[++i].Value?.Trim());
                    }

                    added.ForEach(h =>
                    {
                        if (
                            !shown.Exists(s => DxfDatabase.SameHandle(s, h))
                            && (
                                !_shownWith.TryGetValue(h, out string parameter)
                                || shown.Exists(s => DxfDatabase.SameHandle(s, parameter))
                            )
                        )
                        {
                            shown.Add(h);
                        }
                    });

                    written.Add(Pair(95, Int(shown.Count)));
                    shown.ForEach(h => written.Add(Pair(333, h)));
                }

                File.ReplaceTail(visibility, at, written);
            }

            /// <summary>Whether a state of a visibility parameter lists a node of a type: a parameter but the visibility parameter and the base point, a grip but the visibility grip, an action.</summary>
            private static bool Listed(string type) =>
                type != null
                && type.StartsWith("BLOCK", StringComparison.Ordinal)
                && type != "BLOCKGRIPLOCATIONCOMPONENT"
                && type != "BLOCKVISIBILITYPARAMETER"
                && type != "BLOCKVISIBILITYGRIP"
                && type != "BLOCKBASEPOINTPARAMETER";

            /// <summary>The indices of the edges whose end of a place (2 from, 3 to) is a node, in the order of the edges.</summary>
            private List<int> Edges(int end, int node)
            {
                var found = new List<int>();

                for (int k = 0; k < _edges.Count; k++)
                {
                    if (_edges[k][end] == node)
                    {
                        found.Add(k);
                    }
                }

                return found;
            }

            private static KeyValuePair<int, string> Pair(int code, string value) =>
                new KeyValuePair<int, string>(code, value);

            private static int Number(string text) =>
                int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
                    ? value
                    : 0;
        }
    }
}
