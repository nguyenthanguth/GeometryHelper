using System;
using System.Collections.Generic;
using System.Text;

namespace GeometryHelper.Dwg
{
    /// <content>
    /// The objects of the associative network a dynamic block keeps for its constraint parameters and user parameters: the
    /// networks, the variables, the dependencies and their bodies, and the constraint parameters that lean on them. No
    /// source gives their layouts: each is read from AutoCAD 2021's own DWG bytes and checked, group for group, against its
    /// DXF of the same drawing.
    /// </content>
    internal sealed partial class DwgObjectReader
    {
        /// <summary>
        /// The start of every action (AcDbAssocAction): a version, a status, three numbers DXF gives after its two pointers (the
        /// network it belongs to, as a soft pointer, and an action body, hard owned).
        /// </summary>
        private int ReadAssocAction()
        {
            int version = _data.BitLong();
            int status = _data.BitLong();
            int index = _data.BitLong();
            int first = _data.BitLong();
            int second = _data.BitLong();
            _object.Add(100, "AcDbAssocAction");
            _object.Add(90, version);
            _object.Add(90, status);
            _object.Add(330, H());
            _object.Add(360, H());
            _object.Add(90, index);
            _object.Add(90, first);
            _object.Add(90, second);

            // AutoCAD 2018 writes the version 2 of an action, which holds four numbers more.
            if (version >= 2)
            {
                for (int i = 0; i < 4; i++)
                {
                    _object.Add(90, _data.BitLong());
                }
            }

            return version;
        }

        /// <summary>
        /// A value an association keeps (an AcDbEvalVariant): a kind (none, a text, a real of 40, a whole number of 90, a
        /// short one of 70 or an object of 330) and the value under the code that names its kind, left out for none.
        /// </summary>
        private void ReadAssocValue(int textCode)
        {
            int kind = _data.BitShort();

            switch (kind)
            {
                case -9999:
                    break;
                case 1:
                    _object.Add(textCode, T());
                    break;
                case 40:
                    _object.Add(40, _data.BitDouble());
                    break;
                case 90:
                    _object.Add(90, _data.BitLong());
                    break;
                case 70:
                    _object.Add(70, _data.BitShort());
                    break;
                case 330:
                    _object.Add(330, H());
                    break;
                default:
                    throw new FormatException("An association holds a value of a kind the reader does not know.");
            }
        }

        /// <summary>
        /// A variable (AcDbAssocVariable): its version, name, expression, evaluator and a text, its value, two flags and the
        /// objects it feeds, each a hard owned pointer and a number.
        /// </summary>
        private void ReadAssocVariable()
        {
            ReadAssocAction();
            _object.Add(100, "AcDbAssocVariable");
            _object.Add(90, _data.BitLong());
            _object.Add(1, T());
            _object.Add(1, T());
            _object.Add(1, T());
            _object.Add(1, T());
            ReadAssocValue(1);
            _object.Add(290, _data.Bit() ? 1 : 0);
            _object.Add(290, _data.Bit() ? 1 : 0);
            int count = Count(_data.BitLong());
            _object.Add(90, count);

            for (int i = 0; i < count; i++)
            {
                _object.Add(360, H());
                _object.Add(90, _data.BitLong());
            }
        }

        /// <summary>
        /// A network (AcDbAssocNetwork): its version, the highest index of its actions and their count; each action is a pointer,
        /// hard owned (360) where a bit before the list is set and soft (330) where it is not; then the count of a second list
        /// of soft pointers (330), 0 in the networks of AutoCAD's dynamic block samples and 1 in one its API made (the action
        /// it holds is listed again).
        /// </summary>
        private void ReadAssocNetwork()
        {
            ReadAssocAction();
            _object.Add(100, "AcDbAssocNetwork");
            _object.Add(90, _data.BitLong());
            _object.Add(90, _data.BitLong());
            int count = Count(_data.BitLong());
            _object.Add(90, count);
            var owned = new List<bool>(InitialCapacity(count));

            for (int i = 0; i < count; i++)
            {
                owned.Add(_data.Bit());
            }

            int pending = Count(_data.BitLong());

            for (int i = 0; i < count; i++)
            {
                _object.Add(owned[i] ? 360 : 330, H());
            }

            _object.Add(90, pending);

            for (int i = 0; i < pending; i++)
            {
                _object.Add(330, H());
            }
        }

        /// <summary>A dependency (AcDbAssocDependency): the numbers, flags and pointers every dependency carries.</summary>
        private void ReadAssocDependency()
        {
            _object.Add(100, "AcDbAssocDependency");
            _object.Add(90, _data.BitLong());
            _object.Add(90, _data.BitLong());

            for (int i = 0; i < 4; i++)
            {
                _object.Add(290, _data.Bit() ? 1 : 0);
            }

            _object.Add(90, _data.BitLong());
            _object.Add(330, H());
            bool path = _data.Bit();
            _object.Add(290, path ? 1 : 0);

            if (path)
            {
                ReadDependentPath();
            }

            _object.Add(330, H());
            _object.Add(330, H());
            _object.Add(360, H());
            _object.Add(90, _data.BitLong());
        }

        /// <summary>
        /// The path of a dependency on an object in a block (290 1), as one on the insert of a block or on an attribute of it
        /// has it: its class (<c>AcDbImpBlockRefPathObjectId</c>, the one met), a number, the count of the objects on the way,
        /// and for each its two bytes and its pointer.
        /// </summary>
        private void ReadDependentPath()
        {
            byte[] name = T();

            if (!Is(name, "AcDbImpBlockRefPathObjectId"))
            {
                throw new FormatException("A dependency names what it depends on in a way the reader does not know.");
            }

            _object.Add(1, name);
            _object.Add(90, _data.BitLong());
            int count = Count(_data.BitLong());
            _object.Add(91, count);
            for (int i = 0; i < count; i++)
            {
                _object.Add(281, _data.RawChar());
                _object.Add(280, _data.RawChar());
                _object.Add(332, H());
            }
        }

        /// <summary>
        /// A dependency on a piece of geometry (AcDbAssocGeomDependency): a number, a flag, the class of the way it names the
        /// edge (without a number, or with three numbers, the simple and the other edges) and a flag.
        /// </summary>
        private void ReadAssocGeomDependency()
        {
            ReadAssocDependency();
            _object.Add(100, "AcDbAssocGeomDependency");
            _object.Add(90, _data.BitLong());
            _object.Add(290, _data.Bit() ? 1 : 0);
            byte[] name = EdgeName();
            _object.Add(1, name);

            if (
                Is(name, "AcDbAssocSimplePersSubentId")
                || Is(name, "AcDbAssocEdgePersSubentId")
                || Is(name, "AcDbAssocAsmBasedEntityPersSubentId")
            )
            {
                _object.Add(90, _data.BitLong());
                _object.Add(90, _data.BitLong());
                _object.Add(90, _data.BitLong());
            }
            else if (!Is(name, "AcDbAssocSingleEdgePersSubentId"))
            {
                throw new FormatException("A dependency on geometry names an edge in a way the reader does not know.");
            }

            _object.Add(290, _data.Bit() ? 1 : 0);
        }

        /// <summary>
        /// The class of the way a dependency names an edge: its name as a text, and from R2013 a flag and a number of a short, 1
        /// for <c>AcDbAssocSingleEdgePersSubentId</c>, 2 for <c>AcDbAssocSimplePersSubentId</c> (the major axis of an ellipse under a
        /// constraint), 3 for <c>AcDbAssocEdgePersSubentId</c> and 5 for
        /// <c>AcDbAssocAsmBasedEntityPersSubentId</c> (a surface's), which names it as the second does.
        /// </summary>
        private byte[] EdgeName()
        {
            if (!R2013Plus)
            {
                return T();
            }

            if (_data.Bit())
            {
                throw new FormatException("A dependency on geometry names an edge in a way the reader does not know.");
            }

            switch (_data.BitShort())
            {
                case 1:
                    return Encoding.ASCII.GetBytes("AcDbAssocSingleEdgePersSubentId");
                case 2:
                    return Encoding.ASCII.GetBytes("AcDbAssocSimplePersSubentId");
                case 3:
                    return Encoding.ASCII.GetBytes("AcDbAssocEdgePersSubentId");
                case 5:
                    return Encoding.ASCII.GetBytes("AcDbAssocAsmBasedEntityPersSubentId");
                default:
                    throw new FormatException(
                        "A dependency on geometry names an edge in a way the reader does not know."
                    );
            }
        }

        private static bool Is(byte[] text, string name) => Encoding.ASCII.GetString(text) == name;

        /// <summary>A dependency on a value (AcDbAssocValueDependency): a number, a name and the value.</summary>
        private void ReadAssocValueDependency()
        {
            ReadAssocDependency();
            _object.Add(100, "AcDbAssocValueDependency");
            _object.Add(90, _data.BitLong());
            _object.Add(1, T());
            ReadAssocValue(1);
        }

        /// <summary>
        /// The body of a dependency that holds a dimension or a block parameter (AcDbAssocDependencyBody and the base of
        /// AcDbImpAssocDimDependencyBody): two versions and a text; <paramref name="last"/> is the marker of the last class,
        /// which holds a number.
        /// </summary>
        private void ReadAssocDependencyBody(string last)
        {
            int first = _data.BitLong();
            int second = _data.BitLong();
            byte[] text = T();
            _object.Add(100, "AcDbAssocDependencyBody");
            _object.Add(90, first);
            _object.Add(100, "AcDbImpAssocDimDependencyBodyBase");
            _object.Add(90, second);
            _object.Add(1, text);
            _object.Add(100, last);
            _object.Add(90, _data.BitLong());
        }

        /// <summary>
        /// A group of 2D constraints (AcDbAssoc2dConstraintGroup): a number and a flag, the plane it lies in (an origin and two
        /// axes), the actions it owns, two numbers (the next identifier and the count of its nodes) and the nodes, the
        /// geometry and constraints the solver keeps. A DWG of R2010 keeps the nodes in an order of its own, which DXF gives by
        /// identifier; a group of the version 2 (AutoCAD 2018) is read by <see cref="ReadAssocConstraintGroup2"/>.
        /// </summary>
        private void ReadAssocConstraintGroup()
        {
            int version = ReadAssocAction();
            _object.Add(90, _data.BitLong());
            _object.Add(70, _data.Bit() ? 1 : 0);

            for (int i = 0; i < 3; i++)
            {
                _object.AddPoint(10, _data.Point3());
            }

            _object.Add(360, H());
            int actions = Count(_data.BitLong());
            int next = _data.BitLong();

            if (version >= 2)
            {
                ReadAssocConstraintGroup2(actions, next);
                return;
            }

            int nodes = Count(_data.BitLong());
            _object.Add(90, actions);

            for (int i = 0; i < actions; i++)
            {
                _object.Add(360, H());
            }

            _object.Add(90, next);
            _object.Add(90, nodes);
            var kept = new List<KeyValuePair<int, List<DwgGroup>>>(InitialCapacity(nodes));

            for (int i = 0; i < nodes; i++)
            {
                int start = _object.Body.Count;
                int id = ReadConstraintNode();
                kept.Add(
                    new KeyValuePair<int, List<DwgGroup>>(id, _object.Body.GetRange(start, _object.Body.Count - start))
                );
                _object.Body.RemoveRange(start, _object.Body.Count - start);
            }

            kept.Sort((a, b) => a.Key.CompareTo(b.Key));

            foreach (KeyValuePair<int, List<DwgGroup>> node in kept)
            {
                _object.Body.AddRange(node.Value);
            }
        }

        /// <summary>The identifiers of the constraints a piece of geometry takes part in: a count and each number.</summary>
        private void ReadConstraintNumbers()
        {
            int count = Count(_data.BitLong());
            _object.Add(90, count);

            for (int i = 0; i < count; i++)
            {
                _object.Add(90, _data.BitLong());
            }
        }

        /// <summary>
        /// One node of a constraint group: its class (a text), the group (330, which the file does not repeat), its identifier and a byte, and what its class
        /// adds. Returns the identifier.
        /// </summary>
        private int ReadConstraintNode()
        {
            byte[] name = T();
            string kind = Encoding.ASCII.GetString(name);
            _object.Add(1, name);
            _object.Add(330, _object.Handle);
            int id = _data.BitLong();
            _object.Add(90, id);
            _object.Add(70, _data.RawChar());
            ReadConstraintNumbers();
            ReadConstraintFields(kind, false);
            return id;
        }

        /// <summary>
        /// What a node of a constraint group holds past its identifiers (and past its byte, in the layout of R2018), by its
        /// class: the pointer, numbers and points of a piece of geometry, or the flags and pointers of a constraint.
        /// </summary>
        private void ReadConstraintFields(string kind, bool version2)
        {
            switch (kind)
            {
                case "AcHelpParameter":
                    _object.Add(40, _data.BitDouble());
                    _object.Add(290, _data.Bit() ? 1 : 0);
                    break;
                case "AcConstrainedPoint":
                    _object.Add(330, H());
                    _object.Add(90, _data.BitLong());
                    _object.AddPoint(10, _data.Point3());
                    break;
                case "AcConstrainedImplicitPoint":
                    _object.Add(330, H());
                    _object.Add(90, _data.BitLong());
                    _object.Add(280, _data.RawChar());
                    _object.Add(90, _data.BitLong());
                    _object.Add(90, _data.BitLong());
                    break;
                case "AcConstrainedBoundedLine":
                    _object.Add(330, H());
                    _object.Add(90, _data.BitLong());
                    _object.AddPoint(10, _data.Point3());
                    _object.AddPoint(10, _data.Point3());
                    bool ray = _data.Bit();
                    _object.Add(290, ray ? 1 : 0);
                    _object.AddPoint(10, _data.Point3());

                    // A ray has its start alone.
                    if (!ray)
                    {
                        _object.AddPoint(11, _data.Point3());
                    }

                    break;
                case "AcConstrainedArc":
                    _object.Add(330, H());
                    _object.Add(90, _data.BitLong());

                    for (int i = 0; i < 3; i++)
                    {
                        _object.AddPoint(10, _data.Point3());
                    }

                    for (int i = 0; i < (version2 ? 4 : 3); i++)
                    {
                        _object.Add(40, _data.BitDouble());
                    }

                    _object.AddPoint(10, _data.Point3());
                    _object.AddPoint(11, _data.Point3());
                    break;
                case "AcConstrainedCircle":
                    _object.Add(330, H());
                    _object.Add(90, _data.BitLong());

                    for (int i = 0; i < 3; i++)
                    {
                        _object.AddPoint(10, _data.Point3());
                    }

                    for (int i = 0; i < (version2 ? 4 : 3); i++)
                    {
                        _object.Add(40, _data.BitDouble());
                    }

                    break;
                case "AcConstrainedEllipse":
                case "AcConstrainedBoundedEllipse":
                    _object.Add(330, H());
                    _object.Add(90, _data.BitLong());
                    _object.AddPoint(10, _data.Point3());
                    _object.AddPoint(11, _data.Point3());
                    _object.Add(40, _data.BitDouble());

                    if (kind == "AcConstrainedBoundedEllipse")
                    {
                        _object.AddPoint(10, _data.Point3());
                        _object.AddPoint(11, _data.Point3());
                    }

                    break;
                case "AcConstrainedSpline":
                    ReadConstrainedSpline();
                    break;
                case "AcConstrainedRigidSet":
                    _object.Add(330, H());
                    _object.Add(90, _data.BitLong());
                    _object.Add(290, _data.Bit() ? 1 : 0);

                    for (int i = 0; i < 16; i++)
                    {
                        _object.Add(40, _data.BitDouble());
                    }

                    ReadConstraintNumbers();
                    break;
                case "AcG2SmoothConstraint":
                    _object.Add(90, _data.BitLong());
                    _object.Add(290, _data.Bit() ? 1 : 0);
                    _object.Add(290, _data.Bit() ? 1 : 0);
                    ReadConstraintNumbers();
                    break;
                case "AcConstrainedLine":
                case "AcConstrainedDatumLine":
                case "AcConstrained2PointsConstructionLine":
                    _object.Add(330, H());
                    _object.Add(90, _data.BitLong());
                    _object.AddPoint(10, _data.Point3());
                    _object.AddPoint(10, _data.Point3());
                    break;
                case "AcPointCurveConstraint":
                case "AcPointCoincidenceConstraint":
                case "AcMidPointConstraint":
                case "AcCenterPointConstraint":
                case "AcConcentricConstraint":
                case "AcColinearConstraint":
                case "AcParallelConstraint":
                case "AcPerpendicularConstraint":
                case "AcTangentConstraint":
                case "AcEqualLengthConstraint":
                case "AcEqualRadiusConstraint":
                case "AcFixedConstraint":
                case "AcEqualCurvatureConstraint":
                case "AcHorizontalConstraint":
                case "AcVerticalConstraint":
                case "AcSymmetricConstraint":
                case "AcDistanceConstraint":
                case "AcAngleConstraint":
                case "Ac3PointAngleConstraint":
                case "AcRadiusDiameterConstraint":
                    _object.Add(90, _data.BitLong());
                    _object.Add(290, _data.Bit() ? 1 : 0);
                    _object.Add(290, _data.Bit() ? 1 : 0);

                    if (kind == "AcHorizontalConstraint" || kind == "AcVerticalConstraint")
                    {
                        _object.Add(90, _data.BitLong());
                    }
                    else if (
                        kind == "AcDistanceConstraint"
                        || kind == "AcAngleConstraint"
                        || kind == "Ac3PointAngleConstraint"
                        || kind == "AcRadiusDiameterConstraint"
                    )
                    {
                        _object.Add(340, H());
                        _object.Add(340, H());
                        var directed = _data.RawChar();
                        _object.Add(280, directed);

                        // A distance measured from point to point (0), an aligned one, has no direction.
                        if (kind == "AcDistanceConstraint" && directed != 0)
                        {
                            _object.AddPoint(10, _data.Point3());
                        }
                    }

                    break;
                default:
                    throw new FormatException("A constraint group holds a node of a class the reader does not know.");
            }
        }

        /// <summary>
        /// What a spline's node holds: the pointer, a number, two flags, the degree and the knot tolerance, then the knots,
        /// the weights and the control points, each with its length, its physical length and what it grows by, and the
        /// identifiers of its implicit points.
        /// </summary>
        private void ReadConstrainedSpline()
        {
            _object.Add(330, H());
            _object.Add(90, _data.BitLong());
            _object.Add(70, _data.Bit() ? 1 : 0);
            _object.Add(70, _data.Bit() ? 1 : 0);
            _object.Add(90, _data.BitLong());
            _object.Add(40, _data.BitDouble());

            for (int array = 0; array < 3; array++)
            {
                int length = Count(_data.BitLong());
                _object.Add(90, length);
                _object.Add(90, _data.BitLong());
                _object.Add(90, _data.BitLong());

                for (int i = 0; i < length; i++)
                {
                    if (array < 2)
                    {
                        _object.Add(40, _data.BitDouble());
                    }
                    else
                    {
                        _object.AddPoint(10, _data.Point3());
                    }
                }
            }

            ReadConstraintNumbers();
        }

        /// <summary>
        /// The rest of a group of the version 2 of AutoCAD 2018, past the next identifier: two numbers and a flag, then the
        /// table of the classes of its nodes (a count and the names, in the order the nodes first name them), the count of the
        /// nodes, a directory of every node (its class by the number of the table, from 1, and its identifier) and then the
        /// nodes themselves, each with its identifier first, then its identifiers, a byte, and what its class adds. DXF gives
        /// the same in that order: the numbers and the flag, the count, the directory as class name and identifier, and the
        /// nodes without their class.
        /// </summary>
        private void ReadAssocConstraintGroup2(int actions, int next)
        {
            int first = _data.BitLong();
            int second = _data.BitLong();

            if (_data.Bit())
            {
                throw new FormatException(
                    "A constraint group names the classes of its nodes in a way the reader does not know."
                );
            }

            int classes = Count(_data.BitShort());
            var names = new List<byte[]>(InitialCapacity(classes));

            for (int i = 0; i < classes; i++)
            {
                names.Add(T());
            }

            int nodes = Count(_data.BitLong());
            _object.Add(90, actions);

            for (int i = 0; i < actions; i++)
            {
                _object.Add(360, H());
            }

            _object.Add(90, next);
            _object.Add(90, first);
            _object.Add(90, second);
            _object.Add(290, 0);
            _object.Add(90, nodes);
            var ids = new List<int>(InitialCapacity(nodes));
            var kinds = new List<string>(InitialCapacity(nodes));

            for (int i = 0; i < nodes; i++)
            {
                if (_data.Bit())
                {
                    throw new FormatException(
                        "A constraint group names the class of a node in a way the reader does not know."
                    );
                }

                int number = _data.BitShort();

                if (number < 1 || number > classes)
                {
                    throw new FormatException("A constraint group names a class its table does not hold.");
                }

                ids.Add(_data.BitLong());
                kinds.Add(Encoding.ASCII.GetString(names[number - 1]));
                _object.Add(1, names[number - 1]);
                _object.Add(90, ids[i]);
            }

            for (int i = 0; i < nodes; i++)
            {
                int id = _data.BitLong();

                if (id != ids[i])
                {
                    throw new FormatException("A constraint group holds a node that its directory does not name.");
                }

                _object.Add(90, id);
                ReadConstraintNumbers();
                _object.Add(70, _data.RawChar());
                ReadConstraintFields(kinds[i], true);
            }
        }

        /// <summary>The first of a constraint parameter's classes past its two points: the dependency it is tied to and its value set.</summary>
        private void ReadBlockConstraintParameter(string marker)
        {
            ReadBlock2PtParameter();
            _object.Add(100, "AcDbBlockConstraintParameter");
            _object.Add(330, H());

            // A linear parameter (horizontal, vertical, aligned) has its class between this one and its own; the others none.
            bool linear =
                marker != "AcDbBlockRadialConstraintParameter"
                && marker != "AcDbBlockAngularConstraintParameter"
                && marker != "AcDbBlockDiametricConstraintParameter";
            bool angular = marker == "AcDbBlockAngularConstraintParameter";
            _object.Add(100, linear ? "AcDbBlockLinearConstraintParameter" : marker);
            _object.Add(305, T());
            _object.Add(306, T());

            if (angular)
            {
                _object.AddPoint(1011, _data.Point3());
                _object.AddPoint(1012, _data.Point3());
            }

            _object.Add(140, _data.BitDouble());

            if (angular)
            {
                _object.Add(280, _data.Bit() ? 1 : 0);
            }

            ReadParameterValueSet(307, 96, 141, 175);

            if (linear)
            {
                _object.Add(100, marker);
            }
        }

        /// <summary>
        /// Reads a standalone ACDBASSOCACTION (associative arrays): base action fields, dependencies with ownership bits,
        /// and from version 2 (R2013+) the owned action parameters and value action parameters.
        /// </summary>
        private void ReadAssocActionObject()
        {
            int version = _data.BitLong();
            int status = _data.BitLong();
            int actionIndex = _data.BitLong();
            int maxDepIndex = _data.BitLong();
            int depCount = Count(_data.BitLong());
            var depOwned = new List<bool>(InitialCapacity(depCount));

            for (int i = 0; i < depCount; i++)
            {
                depOwned.Add(_data.Bit());
            }

            _object.Add(100, "AcDbAssocAction");
            _object.Add(90, version);
            _object.Add(90, status);
            _object.Add(330, H());
            _object.Add(360, H());
            _object.Add(90, actionIndex);
            _object.Add(90, maxDepIndex);
            _object.Add(90, depCount);

            for (int i = 0; i < depCount; i++)
            {
                _object.Add(depOwned[i] ? 360 : 330, H());
            }

            if (version >= 2)
            {
                ReadAssocActionParams();
            }
        }

        private void ReadAssocActionParams()
        {
            _object.Add(90, _data.BitLong());
            int ownedCount = Count(_data.BitLong());
            _object.Add(90, ownedCount);

            for (int i = 0; i < ownedCount; i++)
            {
                _object.Add(360, H());
            }

            _object.Add(90, _data.BitLong());
            int valCount = Count(_data.BitLong());
            _object.Add(90, valCount);

            for (int i = 0; i < valCount; i++)
            {
                _object.Add(90, _data.BitLong());
                _object.Add(1, T());
                _object.Add(90, _data.BitLong());
                int nVals = Count(_data.BitLong());
                _object.Add(90, nVals);

                // Each value with the object it comes from, then the one dependency of the parameter: as the values of a
                // center line's two directions are written, 90 1 and 330, 90 1 and 330, 330.
                for (int k = 0; k < nVals; k++)
                {
                    ReadAssocValue(1);
                    _object.Add(330, H());
                }

                _object.Add(330, H());
            }
        }

        /// <summary>
        /// Reads the body of a center mark's or a center line's action (AcDbCenterMarkActionBody,
        /// AcDbCenterLineActionBody): its version, the parameters it holds before R2013, and a number.
        /// </summary>
        private void ReadAssocSmartCenterActionBody()
        {
            int bodyVersion = _data.BitLong();
            _object.Add(100, "AcDbAssocActionBody");
            _object.Add(90, bodyVersion);

            if (bodyVersion < 2)
            {
                _object.Add(100, "AcDbAssocParamBasedActionBody");
                _object.Add(90, _data.BitLong());
                ReadAssocActionParams();
            }

            _object.Add(100, "AcDbSmartCenterActionBody");
            _object.Add(90, _data.BitLong());
        }

        /// <summary>
        /// Reads an ACDBASSOCARRAYACTIONBODY (rectangular, polar, or path associative array), or the
        /// ACDBASSOCARRAYMODIFYACTIONBODY of items of one replaced one by one, which names their places after them. What an
        /// item holds its flags say: 4 a matrix instead of a point, 2 one more, by which it was moved by itself, 8 the INSERT
        /// that draws it (an item erased by itself, 1, has none), 16 the body of its replacement.
        /// </summary>
        private void ReadAssocArrayActionBody(bool modify)
        {
            int bodyVersion = _data.BitLong();
            _object.Add(100, "AcDbAssocActionBody");
            _object.Add(90, bodyVersion);

            if (bodyVersion < 2)
            {
                _object.Add(100, "AcDbAssocParamBasedActionBody");
                _object.Add(90, _data.BitLong());
                ReadAssocActionParams();
            }

            _object.Add(100, "AcDbAssocArrayActionBody");
            _object.Add(90, _data.BitLong());
            _object.Add(1, T());
            _object.Add(90, _data.BitLong());
            int itemCount = Count(_data.BitLong());
            _object.Add(90, itemCount);
            _object.Add(1, T());

            for (int i = 0; i < itemCount; i++)
            {
                _object.Add(100, "AcDbAssocArrayItem");
                _object.Add(90, _data.BitLong());
                _object.Add(90, _data.BitLong());
                _object.Add(90, _data.BitLong());
                _object.Add(90, _data.BitLong());
                int flags = _data.BitLong();
                _object.Add(90, flags);

                if ((flags & 4) != 0)
                {
                    ReadAssocMatrix();
                }
                else
                {
                    _object.AddPoint(11, _data.Point3());
                }

                if ((flags & 2) != 0)
                {
                    ReadAssocMatrix();
                }

                if ((flags & 8) != 0)
                {
                    _object.Add(330, H());
                }

                if ((flags & 16) != 0)
                {
                    _object.Add(330, H());
                }
            }

            ReadAssocMatrix();

            if (!modify)
            {
                return;
            }

            _object.Add(100, "AcDbAssocArrayModifyActionBody");
            _object.Add(90, _data.BitLong());
            int places = Count(_data.BitLong());
            _object.Add(90, places);

            for (int i = 0; i < places; i++)
            {
                _object.Add(90, _data.BitLong());
                _object.Add(90, _data.BitLong());
                _object.Add(90, _data.BitLong());
            }
        }

        private void ReadAssocMatrix()
        {
            for (int k = 0; k < 16; k++)
            {
                _object.Add(40, _data.BitDouble());
            }
        }

        private void ReadAssocActionParamHead()
        {
            _object.Add(100, "AcDbAssocActionParam");

            if (R2013Plus)
            {
                _object.Add(90, _data.BitLong());
            }

            _object.Add(90, _data.BitLong());
            _object.Add(1, T());
            _object.Add(100, "AcDbAssocSingleDependencyActionParam");
            _object.Add(90, _data.BitLong());
            _object.Add(330, H());
        }

        private void ReadAssocVertexActionParam()
        {
            ReadAssocActionParamHead();
            _object.Add(100, "AcDbAssocVertexActionParam");
            _object.Add(90, _data.BitLong());
            _object.AddPoint(10, _data.Point3());
        }

        private void ReadAssocEdgeActionParam()
        {
            ReadAssocActionParamHead();
            _object.Add(100, "AcDbAssocEdgeActionParam");
            _object.Add(90, _data.BitLong());
            _object.Add(330, H());
            bool hasGeometry = _data.Bit();
            _object.Add(290, hasGeometry ? 1 : 0);

            if (hasGeometry)
            {
                ReadAssocEdgeCurve(0);
            }
        }

        private void ReadAssocEdgeCurve(int depth)
        {
            if (depth > 8)
            {
                throw new FormatException("An associative edge action parameter curves too deeply.");
            }

            int curveType = _data.BitLong();
            _object.Add(90, curveType);

            if (curveType == 47)
            {
                int count = Count(_data.BitLong());
                _object.Add(90, count);

                for (int i = 0; i < count; i++)
                {
                    ReadAssocEdgeCurve(depth + 1);
                }
            }
            else if (curveType == 21 || curveType == 22 || curveType == 23)
            {
                _object.AddPoint(10, _data.Point3());
                _object.AddPoint(10, _data.Point3());
            }
            else if (curveType == 11 || curveType == 17)
            {
                // A circular arc: its centre, normal and reference direction, then radius, start and end angle. An elliptic
                // arc: its centre and two axis directions, then the two radii and the two angles.
                for (int i = 0; i < 3; i++)
                {
                    _object.AddPoint(10, _data.Point3());
                }

                for (int i = curveType == 11 ? 3 : 4; i > 0; i--)
                {
                    _object.Add(40, _data.BitDouble());
                }

                // AutoCAD 2013 and later write one real more after them.
                if (R2013Plus)
                {
                    _object.Add(40, _data.BitDouble());
                }
            }
            else if (curveType == 42)
            {
                ReadAssocEdgeSpline();
            }
            else
            {
                throw new FormatException(
                    "An associative edge action parameter holds an unsupported curve kind " + curveType + "."
                );
            }
        }

        /// <summary>
        /// A NURBS curve of an edge action parameter: two flags, the degree, the knot tolerance, then the knots, the weights
        /// and the control points, each with its count, the room made for it and the step it grows by.
        /// </summary>
        private void ReadAssocEdgeSpline()
        {
            _object.Add(70, _data.Bit() ? 1 : 0);
            _object.Add(70, _data.Bit() ? 1 : 0);
            _object.Add(90, _data.BitLong());
            _object.Add(40, _data.BitDouble());
            int knots = ReadAssocArraySize();

            for (int i = 0; i < knots; i++)
            {
                _object.Add(40, _data.BitDouble());
            }

            int weights = ReadAssocArraySize();

            for (int i = 0; i < weights; i++)
            {
                _object.Add(40, _data.BitDouble());
            }

            int points = ReadAssocArraySize();

            for (int i = 0; i < points; i++)
            {
                _object.AddPoint(10, _data.Point3());
            }
        }

        private int ReadAssocArraySize()
        {
            int count = Count(_data.BitLong());
            _object.Add(90, count);
            _object.Add(90, _data.BitLong());
            _object.Add(90, _data.BitLong());
            return count;
        }
    }
}
