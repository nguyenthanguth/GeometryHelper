using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    // The actions that carry parameters with their entities, AutoCAD's chained parameters.
    public sealed partial class DxfBlockTableRecord
    {
        /// <summary>
        /// Gives the block a move action that carries parameters with its entities, as a selection set of AutoCAD's Block
        /// Editor that holds them does: the parameters and their grips go with the entities, so that an action following a
        /// parameter carried works from where the move took it, and its grip stands there.
        /// </summary>
        /// <param name="parameter">The linear, point, XY or polar parameter of this block the action follows.</param>
        /// <param name="entities">The entities of the block to move; may be empty where a parameter is carried.</param>
        /// <param name="carried">The linear, flip, rotation and point parameters of this block to carry, other than
        /// <paramref name="parameter"/>. A rotation parameter is one with no action; a point parameter is one with no action, or
        /// with moves of entities moved here; a linear parameter a scale follows is one whose scale works on entities moved here
        /// alone, and is added after the move.</param>
        /// <param name="distanceMultiplier">What the change of the parameter's point is multiplied by, as
        /// <see cref="AddMoveAction(DxfBlockLinearParameter, IEnumerable{DxfEntity}, double, double)"/> says.</param>
        /// <param name="angleOffset">The angle the move is turned by, counter-clockwise in radians.</param>
        /// <remarks>
        /// A level mark: a Stem length from (0, 0) to (0, 10) whose move takes the line at its top, from (0, 10) to (30, 10),
        /// and carries the Line length that stretches that line. Stem length set to 25 puts the line at y = 25 and the grip of
        /// Line length on its end at (30, 25); not carried, the grip would stay at (30, 10).
        /// </remarks>
        /// <exception cref="ArgumentNullException">Thrown when an argument or one of its items is null.</exception>
        /// <exception cref="ArgumentException">Thrown as <see cref="AddMoveAction(DxfBlockLinearParameter, IEnumerable{DxfEntity})"/>
        /// says, when <paramref name="parameter"/> is not one a move follows, when a parameter carried is of another block or is
        /// the move's own, and when neither an entity nor a parameter is given. Nothing is written then.</exception>
        /// <exception cref="NotSupportedException">Thrown as <see cref="AddMoveAction(DxfBlockLinearParameter, IEnumerable{DxfEntity})"/>
        /// says, and, naming the parameter, when a block that carried it so would be one whose INSERTs the library does not set:
        /// an XY or a polar parameter, a parameter whose Chain actions is on, a flip parameter carried by a move a flip holds, a
        /// rotation parameter with an action, a point parameter with an action of its own that does not move with the move, or a
        /// linear parameter with a scale that works on an entity the move leaves or was added before the move: AutoCAD 2021
        /// scaled such an entity about where the point stood when the value was set. Nothing is written then.</exception>
        public void AddMoveAction(
            IDxfBlockParameter parameter,
            IEnumerable<DxfEntity> entities,
            IEnumerable<IDxfBlockParameter> carried,
            double distanceMultiplier = 1.0,
            double angleOffset = 0.0
        )
        {
            (int node, string name, GeoPoint3 at, bool end) = parameter switch
            {
                null => throw new ArgumentNullException(nameof(parameter)),
                DxfBlockLinearParameter p => Followed(p.Block, p.Node, p.Name, p.EndPoint),
                DxfBlockXYParameter p => Followed(p.Block, p.Node, p.XName, p.EndPoint),
                DxfBlockPolarParameter p => Followed(p.Block, p.Node, p.DistanceName, p.EndPoint),
                DxfBlockPointParameter p => Followed(p.Block, p.Node, p.Name, p.Location, false),
                _ => throw new ArgumentException(
                    "A move follows a linear, a point, an XY or a polar parameter.",
                    nameof(parameter)
                ),
            };
            Factors(distanceMultiplier, angleOffset);
            List<DxfDynamicBlockWriter.Taken> taken = TakenOf(carried);
            List<DxfEntity> acted = Acted(this, name, node, entities, "move", angleOffset, taken);
            DxfDynamicBlockWriter.AddMove(
                this,
                node,
                name,
                end ? "EndXDelta" : "XDelta",
                end ? "EndYDelta" : "YDelta",
                at,
                acted,
                distanceMultiplier,
                angleOffset,
                taken
            );
        }

        /// <summary>
        /// Gives the block a stretch action that carries what its frame holds of parameters, as a crossing window of AutoCAD's
        /// Block Editor does: a parameter with both its points in the frame goes with them whole, a linear parameter with one
        /// point in it is made longer or shorter by that point.
        /// </summary>
        /// <param name="parameter">The linear, XY or polar parameter of this block the action follows.</param>
        /// <param name="frameCorner">A corner of the stretch frame, a rectangle along the block's x and y.</param>
        /// <param name="oppositeCorner">The corner across from it.</param>
        /// <param name="entities">The entities of the block to stretch, as
        /// <see cref="AddStretchAction(DxfBlockLinearParameter, GeoPoint2, GeoPoint2, IEnumerable{DxfEntity})"/> takes them; may
        /// be empty where a parameter is carried.</param>
        /// <param name="carried">The linear, flip and point parameters of this block whose points inside the frame the action
        /// moves. A flip parameter has both its points in the frame; a point parameter, and a linear parameter with one point in
        /// it, have no actions of their own.</param>
        /// <param name="distanceMultiplier">What the change of the parameter's point is multiplied by.</param>
        /// <param name="angleOffset">The angle the move is turned by, counter-clockwise in radians.</param>
        /// <remarks>
        /// A panel whose Width stretches its right half takes a Height measured up its right edge, with both its points in the
        /// frame: Width set from 100 to 150, the Height and its grips stand at x = 150.
        /// </remarks>
        /// <exception cref="ArgumentNullException">Thrown when an argument or one of its items is null.</exception>
        /// <exception cref="ArgumentException">Thrown as
        /// <see cref="AddStretchAction(DxfBlockLinearParameter, GeoPoint2, GeoPoint2, IEnumerable{DxfEntity})"/> says, when
        /// <paramref name="parameter"/> is not one a stretch follows, when a parameter carried is of another block, is the
        /// stretch's own or has no point in the frame. Nothing is written then.</exception>
        /// <exception cref="NotSupportedException">Thrown as
        /// <see cref="AddStretchAction(DxfBlockLinearParameter, GeoPoint2, GeoPoint2, IEnumerable{DxfEntity})"/> says, and,
        /// naming the parameter, when a block that carried it so would be one whose INSERTs the library does not set. Nothing is
        /// written then.</exception>
        public void AddStretchAction(
            IDxfBlockParameter parameter,
            GeoPoint2 frameCorner,
            GeoPoint2 oppositeCorner,
            IEnumerable<DxfEntity> entities,
            IEnumerable<IDxfBlockParameter> carried,
            double distanceMultiplier = 1.0,
            double angleOffset = 0.0
        )
        {
            (int node, string name, GeoPoint3 _, bool _) = parameter switch
            {
                null => throw new ArgumentNullException(nameof(parameter)),
                DxfBlockLinearParameter p => Followed(p.Block, p.Node, p.Name, p.EndPoint),
                DxfBlockXYParameter p => Followed(p.Block, p.Node, p.XName, p.EndPoint),
                DxfBlockPolarParameter p => Followed(p.Block, p.Node, p.DistanceName, p.EndPoint),
                _ => throw new ArgumentException(
                    "A stretch follows a linear, an XY or a polar parameter.",
                    nameof(parameter)
                ),
            };
            Stretch(
                this,
                node,
                name,
                frameCorner,
                oppositeCorner,
                entities,
                distanceMultiplier,
                angleOffset,
                null,
                TakenOf(carried)
            );
        }

        /// <summary>
        /// Gives the block a rotate action that turns parameters with its entities, as a selection set of AutoCAD's Block Editor
        /// that holds them does: an action following a parameter carried works first, and what it made is turned.
        /// </summary>
        /// <param name="parameter">The rotation parameter of this block the action follows.</param>
        /// <param name="entities">The entities of the block to turn, those the actions of a parameter carried work on among
        /// them; may be empty where a parameter is carried.</param>
        /// <param name="carried">The linear and point parameters of this block to turn.</param>
        /// <exception cref="ArgumentNullException">Thrown when an argument or one of its items is null.</exception>
        /// <exception cref="ArgumentException">Thrown as <see cref="AddRotateAction(DxfBlockRotationParameter, IEnumerable{DxfEntity})"/>
        /// says, and when a parameter carried is of another block. Nothing is written then.</exception>
        /// <exception cref="NotSupportedException">Thrown as
        /// <see cref="AddRotateAction(DxfBlockRotationParameter, IEnumerable{DxfEntity})"/> says, and, naming the parameter, when
        /// it is not of those kinds, has Chain actions on, or an action of its own works on an entity that is not turned here.
        /// Nothing is written then.</exception>
        public void AddRotateAction(
            DxfBlockRotationParameter parameter,
            IEnumerable<DxfEntity> entities,
            IEnumerable<IDxfBlockParameter> carried
        )
        {
            if (parameter == null)
            {
                throw new ArgumentNullException(nameof(parameter));
            }

            List<DxfDynamicBlockWriter.Taken> taken = TakenOf(carried);
            List<DxfEntity> acted = Acted(
                parameter.Block,
                parameter.Name,
                parameter.Node,
                entities,
                "turn",
                carried: taken
            );
            DxfDynamicBlockWriter.AddRotate(parameter, acted, taken);
        }

        /// <summary>
        /// Gives the block a scale action that takes parameters along, as a selection set of AutoCAD's Block Editor that holds
        /// them does: a point parameter carried is scaled about the base point, a rotation parameter's grip with it, its angle
        /// kept.
        /// </summary>
        /// <param name="parameter">The linear parameter of this block the action follows.</param>
        /// <param name="entities">The entities of the block to scale; may be empty where a parameter is carried.</param>
        /// <param name="carried">The point and rotation parameters of this block to take along. A rotation parameter is one with
        /// no action; the entities of a point parameter's actions are scaled too.</param>
        /// <exception cref="ArgumentNullException">Thrown when an argument or one of its items is null.</exception>
        /// <exception cref="ArgumentException">Thrown as <see cref="AddScaleAction(DxfBlockLinearParameter, IEnumerable{DxfEntity})"/>
        /// says, and when a parameter carried is of another block. Nothing is written then.</exception>
        /// <exception cref="NotSupportedException">Thrown as
        /// <see cref="AddScaleAction(DxfBlockLinearParameter, IEnumerable{DxfEntity})"/> says, and, naming the parameter, when it
        /// is not of those kinds. Nothing is written then.</exception>
        public void AddScaleAction(
            DxfBlockLinearParameter parameter,
            IEnumerable<DxfEntity> entities,
            IEnumerable<IDxfBlockParameter> carried
        )
        {
            if (parameter == null)
            {
                throw new ArgumentNullException(nameof(parameter));
            }

            List<DxfDynamicBlockWriter.Taken> taken = TakenOf(carried);
            List<DxfEntity> acted = Acted(
                parameter.Block,
                parameter.Name,
                parameter.Node,
                entities,
                "scale",
                carried: taken
            );
            DxfDynamicBlockWriter.AddScale(parameter, acted, taken);
        }

        /// <summary>
        /// Gives the block a flip action that mirrors parameters with its entities, as a selection set of AutoCAD's Block Editor
        /// that holds them does. A parameter whose actions work on flipped entities alone is carried without being given, as
        /// <see cref="AddFlipAction(DxfBlockFlipParameter, IEnumerable{DxfEntity})"/> says; this takes one that has no action,
        /// so that its grips are mirrored too.
        /// </summary>
        /// <param name="parameter">The flip parameter of this block the action follows.</param>
        /// <param name="entities">The entities of the block to flip; may be empty where a parameter is carried.</param>
        /// <param name="carried">The parameters of this block to mirror.</param>
        /// <exception cref="ArgumentNullException">Thrown when an argument or one of its items is null.</exception>
        /// <exception cref="ArgumentException">Thrown as <see cref="AddFlipAction(DxfBlockFlipParameter, IEnumerable{DxfEntity})"/>
        /// says, and when a parameter carried is of another block or is the flip's own. Nothing is written then.</exception>
        /// <exception cref="NotSupportedException">Thrown as
        /// <see cref="AddFlipAction(DxfBlockFlipParameter, IEnumerable{DxfEntity})"/> says, and, naming the parameter, when its
        /// Chain actions is on or an action of its own works on an entity that is not flipped here. Nothing is written then.</exception>
        public void AddFlipAction(
            DxfBlockFlipParameter parameter,
            IEnumerable<DxfEntity> entities,
            IEnumerable<IDxfBlockParameter> carried
        ) => Flip(parameter, entities, TakenOf(carried));

        /// <summary>The node, the label and the point of a parameter of this block an action is to follow.</summary>
        private (int, string, GeoPoint3, bool) Followed(
            DxfBlockTableRecord block,
            int node,
            string name,
            GeoPoint3 at,
            bool end = true
        )
        {
            Own(block, name);
            return (node, name, at, end);
        }

        /// <summary>The parameters an action is to carry, each once, with the points a stretch may take.</summary>
        private List<DxfDynamicBlockWriter.Taken> TakenOf(IEnumerable<IDxfBlockParameter> carried)
        {
            if (carried == null)
            {
                throw new ArgumentNullException(nameof(carried));
            }

            var found = new List<DxfDynamicBlockWriter.Taken>();

            foreach (IDxfBlockParameter parameter in carried)
            {
                (DxfBlockTableRecord block, int node, string label, GeoPoint3[] points) = parameter switch
                {
                    DxfBlockLinearParameter p => (p.Block, p.Node, p.Name, new[] { p.BasePoint, p.EndPoint }),
                    DxfBlockFlipParameter p => (p.Block, p.Node, p.Name, new[] { p.BasePoint, p.EndPoint }),
                    DxfBlockPointParameter p => (p.Block, p.Node, p.Name, new[] { p.Location }),
                    DxfBlockRotationParameter p => (p.Block, p.Node, p.Name, new[] { p.BasePoint }),
                    DxfBlockXYParameter p => (p.Block, p.Node, p.XName, new[] { p.BasePoint, p.EndPoint }),
                    DxfBlockPolarParameter p => (p.Block, p.Node, p.DistanceName, new[] { p.BasePoint, p.EndPoint }),
                    null => throw new ArgumentNullException(nameof(carried), "A parameter to carry is null."),
                    _ => throw new ArgumentException(
                        "A "
                            + parameter.GetType().Name
                            + " is no parameter of a block the library gives: an action carries a linear, point, XY, polar, rotation or flip parameter.",
                        nameof(carried)
                    ),
                };
                Own(block, label);

                if (found.Exists(t => t.Node == node))
                {
                    continue;
                }

                found.Add(
                    new DxfDynamicBlockWriter.Taken
                    {
                        Node = node,
                        Label = label,
                        At = points,
                    }
                );
            }

            return found;
        }

        /// <summary>
        /// The node ids of the parameters the overloads that carry took along through this object. A block read from a file,
        /// which AutoCAD made, is left to the reader as before; null where none was carried here.
        /// </summary>
        private HashSet<int> _carriedHere;

        /// <summary>
        /// Refuses a parameter carried, or an action on a parameter carried, that would make a block whose INSERTs the library
        /// does not set (see the reader of the blocks, which refuses the same).
        /// </summary>
        /// <param name="added">The action about to be written.</param>
        private void Carriable(DxfDynamicBlockWriter.Acting added)
        {
            if (added.Carried.Count == 0 && _carriedHere == null)
            {
                return;
            }

            List<DxfDynamicBlockWriter.Acting> actions = DxfDynamicBlockWriter.Actions(this);
            actions.Add(added);

            Dictionary<int, string> types = DxfDynamicBlockWriter.Types(this);
            var chaining = new HashSet<int>();
            var labels = new Dictionary<int, string>();

            foreach (DxfBlockElement element in DxfBlockAuthoring.Elements(this))
            {
                labels[element.Node] = element.Labels.Count > 0 ? element.Labels[0] : element.Name;

                if (element.ChainActions)
                {
                    chaining.Add(element.Node);
                }
            }

            List<DxfDynamicBlockWriter.Acting> flips = actions.FindAll(a => a.What == "flip");

            bool Flipped(DxfDynamicBlockWriter.Acting action) =>
                flips.Exists(f =>
                    action.Entities.TrueForAll(h => f.Entities.Contains(h, StringComparer.OrdinalIgnoreCase))
                );

            foreach (DxfDynamicBlockWriter.Acting carrier in actions)
            {
                foreach (DxfDynamicBlockWriter.Taken taken in carrier.Carried)
                {
                    // What a flip of the block holds already, the writing of the flips keeps right.
                    bool asked =
                        carrier == added
                        || (
                            carrier.What != "flip"
                            && _carriedHere != null
                            && _carriedHere.Contains(taken.Node)
                            && (added.Parameter == taken.Node || (added.What == "flip" && added != carrier))
                        );

                    if (!asked || !types.TryGetValue(taken.Node, out string type))
                    {
                        continue;
                    }

                    string label = labels.TryGetValue(taken.Node, out string named) ? named : type;

                    if (carrier.Parameter == taken.Node)
                    {
                        throw new ArgumentException(
                            "An action does not carry the parameter it follows, " + label + ".",
                            "carried"
                        );
                    }

                    List<DxfDynamicBlockWriter.Acting> own = actions.FindAll(a =>
                        a != carrier && a.Parameter == taken.Node && a.What != "lookup"
                    );
                    bool linear = type == "BLOCKLINEARPARAMETER",
                        flip = type == "BLOCKFLIPPARAMETER",
                        point = type == "BLOCKPOINTPARAMETER",
                        rotation = type == "BLOCKROTATIONPARAMETER";

                    bool Within(DxfDynamicBlockWriter.Acting a) =>
                        a.Entities.TrueForAll(h => carrier.Entities.Contains(h, StringComparer.OrdinalIgnoreCase));

                    bool works;

                    switch (carrier.What)
                    {
                        case "move":
                            // A rotate or a scale of a linear parameter taken along works about a point the move takes: in
                            // either order of the sets one shape only where the move takes all it works on, and works first.
                            bool about = own.TrueForAll(a =>
                                (a.What != "turn" && a.What != "scale")
                                || (Within(a) && actions.IndexOf(carrier) < actions.IndexOf(a))
                            );
                            works =
                                (linear && about)
                                || (rotation && own.Count == 0)
                                || (flip && !Flipped(carrier))
                                || (point && own.TrueForAll(a => a.What == "move" && Within(a)));
                            break;
                        case "stretch":
                            if (taken.Points.Count == 2)
                            {
                                works =
                                    (
                                        linear
                                        && own.TrueForAll(a =>
                                            a.What == "stretch" || a.What == "move" || a.What == "BLOCKARRAYACTION"
                                        )
                                    ) || (flip && !Flipped(carrier));
                            }
                            else
                            {
                                works = (linear || point) && own.Count == 0;
                            }

                            break;
                        case "turn":
                            works = (linear || point) && own.TrueForAll(Within);
                            break;
                        case "scale":
                            works = (rotation && own.Count == 0) || (point && own.TrueForAll(Within));
                            break;
                        default:
                            works = own.TrueForAll(Within);
                            break;
                    }

                    if (!works || chaining.Contains(taken.Node))
                    {
                        throw new NotSupportedException(
                            "The parameter "
                                + label
                                + " of the block "
                                + Name
                                + " is not carried by a "
                                + (carrier.What == "turn" ? "rotate" : carrier.What)
                                + " so: the library would not set the INSERTs of the block, for its kind, the actions that follow it, its Chain actions or a flip that holds the "
                                + (carrier.What == "turn" ? "rotate" : carrier.What)
                                + "."
                        );
                    }
                }
            }

            foreach (DxfDynamicBlockWriter.Taken taken in added.Carried)
            {
                (_carriedHere ??= new HashSet<int>()).Add(taken.Node);
            }
        }
    }
}
