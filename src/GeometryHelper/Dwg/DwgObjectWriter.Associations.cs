using System;
using System.Collections.Generic;
using GeometryHelper.Dxf;

namespace GeometryHelper.Dwg
{
    /// <content>
    /// The objects of the associative network of a dynamic block (<c>DwgObjectReader.Associations</c>): each is written from
    /// the groups of its DXF in their order, its pointers in the handle stream in the order DXF gives them, a soft pointer
    /// (330) as code 4 and a hard owned one (360) as code 3.
    /// </content>
    internal sealed partial class DwgObjectWriter
    {
        /// <summary>
        /// The start of an action: its numbers in the data and its two pointers (the network and the body) after them.
        /// <paramref name="written"/> is the version to write where it is not the one the groups give (the four numbers of the
        /// version 2 are taken from the groups where they have them and are 0 where they do not); 0 writes the groups'.
        /// </summary>
        private void WriteAssocAction(
            List<KeyValuePair<int, string>> groups,
            ref int at,
            out ulong network,
            out ulong body,
            int written = 0
        )
        {
            int version = Whole(groups, ref at, 90);
            int status = Whole(groups, ref at, 90);
            network = DwgRecord.Hex(Take(groups, ref at, 330, "0"));
            body = DwgRecord.Hex(Take(groups, ref at, 360, "0"));
            _data.BitLong(written == 0 ? version : written);
            _data.BitLong(status);
            _data.BitLong(Whole(groups, ref at, 90));
            _data.BitLong(Whole(groups, ref at, 90));
            _data.BitLong(Whole(groups, ref at, 90));

            // The version 2 of an action, which AutoCAD 2018 writes, holds four numbers more (taken out of the groups of a
            // version 2 even where an older one is written, which does not keep them).
            for (int i = 0; i < 4; i++)
            {
                int number = version >= 2 ? Whole(groups, ref at, 90) : 0;

                if ((written == 0 ? version : written) >= 2)
                {
                    _data.BitLong(number);
                }
            }
        }

        /// <summary>
        /// The version of an action in a network or a variable that AutoCAD writes into a DWG of this writer's version: the 2
        /// from R2013, the 1 before, whichever the groups give (a drawing of R2010 brought up to R2018 and one of R2018 taken
        /// down to R2010 were each written by AutoCAD 2021 so).
        /// </summary>
        private int ActionVersion => R2013Plus ? 2 : 1;

        private void WriteAssocAction(List<KeyValuePair<int, string>> groups, ref int at, int written = 0)
        {
            WriteAssocAction(groups, ref at, out ulong network, out ulong body, written);
            H(4, network);
            H(3, body);
        }

        /// <summary>A value of an association: the kind from the group that follows (a text of <paramref name="textCode"/>, a real or a whole number), none where it is another.</summary>
        private void WriteAssocValue(List<KeyValuePair<int, string>> groups, ref int at, int textCode)
        {
            int code = at < groups.Count ? groups[at].Key : 0;

            if (code == textCode)
            {
                _data.BitShort(1);
                T(Take(groups, ref at, textCode));
            }
            else if (code == 40)
            {
                _data.BitShort(40);
                _data.BitDouble(Real(groups, ref at, 40));
            }
            else if (code == 90)
            {
                _data.BitShort(90);
                _data.BitLong(Whole(groups, ref at, 90));
            }
            else if (code == 70)
            {
                _data.BitShort(70);
                _data.BitShort(Whole(groups, ref at, 70));
            }
            else
            {
                _data.BitShort(-9999);
            }
        }

        private void WriteAssocVariable()
        {
            List<KeyValuePair<int, string>> groups = Sequence();
            int at = 0;
            WriteAssocAction(groups, ref at, ActionVersion);
            _data.BitLong(Whole(groups, ref at, 90));

            for (int i = 0; i < 4; i++)
            {
                T(Take(groups, ref at, 1));
            }

            WriteAssocValue(groups, ref at, 1);
            _data.Bit(Whole(groups, ref at, 290) != 0);
            _data.Bit(Whole(groups, ref at, 290) != 0);
            int count = Math.Max(0, Whole(groups, ref at, 90));
            var owned = new List<KeyValuePair<ulong, int>>();

            for (int i = 0; i < count && at < groups.Count; i++)
            {
                ulong handle = DwgRecord.Hex(Take(groups, ref at, 360, "0"));
                int flag = Whole(groups, ref at, 90);

                if (_written.Contains(handle))
                {
                    owned.Add(new KeyValuePair<ulong, int>(handle, flag));
                }
            }

            _data.BitLong(owned.Count);

            foreach (KeyValuePair<ulong, int> item in owned)
            {
                H(3, item.Key);
                _data.BitLong(item.Value);
            }
        }

        /// <summary>A network: its two numbers, the actions that are written with a bit each (set for a hard owned one), then the second list of soft pointers.</summary>
        private void WriteAssocNetwork()
        {
            List<KeyValuePair<int, string>> groups = Sequence();
            int at = 0;
            WriteAssocAction(groups, ref at, ActionVersion);
            _data.BitLong(Whole(groups, ref at, 90));
            _data.BitLong(Whole(groups, ref at, 90));
            int count = Whole(groups, ref at, 90);
            var actions = new List<KeyValuePair<bool, ulong>>();

            for (int i = 0; i < count && at < groups.Count; i++)
            {
                bool owned = groups[at].Key == 360;
                ulong action = DwgRecord.Hex(groups[at++].Value);

                if (_written.Contains(action))
                {
                    actions.Add(new KeyValuePair<bool, ulong>(owned, action));
                }
            }

            _data.BitLong(actions.Count);

            foreach (KeyValuePair<bool, ulong> action in actions)
            {
                _data.Bit(action.Key);
            }

            int pending = Whole(groups, ref at, 90);
            var waiting = new List<ulong>();

            for (int i = 0; i < pending && at < groups.Count; i++)
            {
                ulong action = DwgRecord.Hex(Take(groups, ref at, 330, "0"));

                if (_written.Contains(action))
                {
                    waiting.Add(action);
                }
            }

            _data.BitLong(waiting.Count);

            foreach (KeyValuePair<bool, ulong> action in actions)
            {
                H(action.Key ? 3 : 4, action.Value);
            }

            foreach (ulong action in waiting)
            {
                H(4, action);
            }
        }

        /// <summary>The numbers, flags and pointers every dependency carries.</summary>
        private void WriteAssocDependency(List<KeyValuePair<int, string>> groups, ref int at)
        {
            _data.BitLong(Whole(groups, ref at, 90));
            _data.BitLong(Whole(groups, ref at, 90));

            for (int i = 0; i < 4; i++)
            {
                _data.Bit(Whole(groups, ref at, 290) != 0);
            }

            _data.BitLong(Whole(groups, ref at, 90));
            ulong first = DwgRecord.Hex(Take(groups, ref at, 330, "0"));
            bool path = Whole(groups, ref at, 290) != 0;
            _data.Bit(path);
            List<ulong> way = path ? WriteDependentPath(groups, ref at) : null;
            ulong second = DwgRecord.Hex(Take(groups, ref at, 330, "0"));
            ulong third = DwgRecord.Hex(Take(groups, ref at, 330, "0"));
            ulong body = DwgRecord.Hex(Take(groups, ref at, 360, "0"));
            _data.BitLong(Whole(groups, ref at, 90));
            H(4, first);

            foreach (ulong step in way ?? new List<ulong>())
            {
                H(4, step);
            }

            H(4, second);
            H(4, third);
            H(3, body);
        }

        /// <summary>
        /// The data of the path of a dependency on an object in a block (<c>DwgObjectReader.ReadDependentPath</c>); the pointers
        /// of the objects on the way come back, which go into the handle stream after that of the object depended on.
        /// </summary>
        private List<ulong> WriteDependentPath(List<KeyValuePair<int, string>> groups, ref int at)
        {
            T(Take(groups, ref at, 1));
            _data.BitLong(Whole(groups, ref at, 90));
            int count = WholeCount(groups, ref at, 91);
            _data.BitLong(count);

            var way = new List<ulong>();

            for (int i = 0; i < count && at < groups.Count; i++)
            {
                _data.RawChar(Whole(groups, ref at, 281));
                _data.RawChar(Whole(groups, ref at, 280));
                way.Add(DwgRecord.Hex(Take(groups, ref at, 332, "0")));
            }

            return way;
        }

        /// <summary>
        /// Whether the dependency <paramref name="record"/> names what it depends on in a way the writer knows: by itself, or
        /// by the path to an object in a block.
        /// </summary>
        private static bool DependentPathIsKnown(DwgRecord record)
        {
            int at = record.Body.FindIndex(group => group.Key == 100 && group.Value.Trim() == "AcDbAssocDependency");

            for (int i = at + 1; at >= 0 && i + 2 < record.Body.Count; i++)
            {
                // The pointer to the object, the flag of a path and its class where there is one.
                if (record.Body[i].Key == 330)
                {
                    return record.Body[i + 1].Key != 290
                        || record.Body[i + 1].Value.Trim() == "0"
                        || record.Body[i + 2].Value.Trim() == "AcDbImpBlockRefPathObjectId";
                }
            }

            return true;
        }

        private void WriteAssocDependency()
        {
            List<KeyValuePair<int, string>> groups = Sequence();
            int at = 0;
            WriteAssocDependency(groups, ref at);
        }

        private void WriteAssocGeomDependency()
        {
            List<KeyValuePair<int, string>> groups = Sequence();
            int at = 0;
            WriteAssocDependency(groups, ref at);
            _data.BitLong(Whole(groups, ref at, 90));
            _data.Bit(Whole(groups, ref at, 290) != 0);
            string name = Take(groups, ref at, 1);

            if (R2013Plus)
            {
                // From R2013 the class of the way an edge is named is a flag and a number of a short.
                _data.Bit(false);
                _data.BitShort(
                    name == "AcDbAssocSimplePersSubentId" ? 2
                    : name == "AcDbAssocEdgePersSubentId" ? 3
                    : name == "AcDbAssocAsmBasedEntityPersSubentId" ? 5
                    : 1
                );
            }
            else
            {
                T(name);
            }

            if (
                name == "AcDbAssocSimplePersSubentId"
                || name == "AcDbAssocEdgePersSubentId"
                || name == "AcDbAssocAsmBasedEntityPersSubentId"
            )
            {
                for (int i = 0; i < 3; i++)
                {
                    int number = Whole(groups, ref at, 90);

                    // Before R2013 AutoCAD 2021 saves nought as the first number of a simple one, and does not open a drawing
                    // that holds the 1 of R2013 there.
                    _data.BitLong(i == 0 && !R2013Plus && name == "AcDbAssocSimplePersSubentId" ? 0 : number);
                }
            }

            _data.Bit(Whole(groups, ref at, 290) != 0);
        }

        private void WriteAssocValueDependency()
        {
            List<KeyValuePair<int, string>> groups = Sequence();
            int at = 0;
            WriteAssocDependency(groups, ref at);
            _data.BitLong(Whole(groups, ref at, 90));
            T(Take(groups, ref at, 1));
            WriteAssocValue(groups, ref at, 1);
        }

        private void WriteAssocDependencyBody()
        {
            List<KeyValuePair<int, string>> groups = Sequence();
            int at = 0;
            _data.BitLong(Whole(groups, ref at, 90));
            _data.BitLong(Whole(groups, ref at, 90));
            T(Take(groups, ref at, 1));
            _data.BitLong(Whole(groups, ref at, 90));
        }

        /// <summary>Whether every node of the constraint group <paramref name="record"/> is of a class the writer knows.</summary>
        private static bool NodesAreKnown(DwgRecord record) =>
            !record.Body.Exists(group => group.Key == 1 && !DxfConstraintNodes.IsKnown(group.Value.Trim()));

        /// <summary>
        /// Whether every node of the constraint group <paramref name="record"/> holds, group for group, what the layout of its
        /// class says. One with a group missing or a length past its values would be written as a drawing AutoCAD refuses, or,
        /// with a spline said to have 2 147 483 647 knots, not at all: all the memory there is was taken.
        /// </summary>
        private static bool NodesRead(DwgRecord record)
        {
            List<KeyValuePair<int, string>> groups = record.Body.FindAll(group => group.Key != 100);
            bool version2 = groups.Count > 0 && DwgRecord.Int(groups[0].Value) >= 2;
            int first = groups.FindIndex(group => group.Key == 1);

            if (first < 1 || groups[first - 1].Key != 90)
            {
                // No nodes at all.
                return first < 0;
            }

            int count = DwgRecord.Int(groups[first - 1].Value);
            int at = first;
            var kinds = new List<string>();

            if (version2)
            {
                // The directory: class and identifier of every node, which then follow without their class.
                for (; at + 1 < groups.Count && groups[at].Key == 1 && groups[at + 1].Key == 90; at += 2)
                {
                    kinds.Add(groups[at].Value.Trim());
                }

                if (kinds.Count != count)
                {
                    return false;
                }
            }

            for (int i = 0; i < count; i++)
            {
                string kind;

                if (version2)
                {
                    kind = kinds[i];

                    if (!Next(90))
                    {
                        return false;
                    }
                }
                else
                {
                    if (at >= groups.Count || groups[at].Key != 1)
                    {
                        return false;
                    }

                    kind = groups[at++].Value.Trim();

                    if (!Next(330) || !Next(90) || !Next(70))
                    {
                        return false;
                    }
                }

                // The identifiers it names; the version 2 has its byte after them, the version 1 before.
                if (!Next(90))
                {
                    return false;
                }

                for (int named = DwgRecord.Int(groups[at - 1].Value); named > 0; named--)
                {
                    if (!Next(90))
                    {
                        return false;
                    }
                }

                if (version2 && !Next(70))
                {
                    return false;
                }

                foreach (int code in DxfConstraintNodes.FieldCodes(kind, version2, () => groups[at - 1].Value))
                {
                    if (!Next(code))
                    {
                        return false;
                    }
                }
            }

            return version2 || at >= groups.Count || groups[at].Key != 1;

            bool Next(int code)
            {
                if (at >= groups.Count || groups[at].Key != code)
                {
                    return false;
                }

                at++;
                return true;
            }
        }

        /// <summary>
        /// A group of constraints: its number and flag, its plane, the actions it owns that are written, in the order the groups
        /// give (AutoCAD keeps them in an order of its own, no rule of their handles: a group read from a DWG and written again is
        /// AutoCAD's own bytes, which the ascending order this once wrote was not), and its nodes. Before R2013 the
        /// layout is the first one, whichever the groups give: a group of the version 2 (the DXF of AutoCAD 2018) is taken
        /// down to it as AutoCAD does when it saves such a drawing as R2010 or R2007 (<see cref="Dxf.DxfVersionConverter"/>
        /// has done so already in the text <c>DwgWriter</c> gives; a drawing parsed from the text of AC1032 and written
        /// directly, as the tests do, comes here as it is).
        /// </summary>
        private void WriteAssocConstraintGroup()
        {
            if (R2013Plus)
            {
                WriteAssocConstraintGroup2();
                return;
            }

            List<KeyValuePair<int, string>> groups = Sequence();
            int at = 0;
            bool version2 = groups.Count > 0 && DwgRecord.Int(groups[0].Value) >= 2;
            WriteAssocAction(groups, ref at, version2 ? 1 : 0);
            _data.BitLong(Whole(groups, ref at, 90));
            _data.Bit(Whole(groups, ref at, 70) != 0);

            for (int i = 0; i < 3; i++)
            {
                _data.Point3(Point(groups, ref at, 10));
            }

            ulong own = DwgRecord.Hex(Take(groups, ref at, 360, "0"));
            int count = WholeCount(groups, ref at, 90);
            var actions = new List<ulong>();

            for (int i = 0; i < count; i++)
            {
                actions.Add(DwgRecord.Hex(Take(groups, ref at, 360, "0")));
            }

            actions = Written(actions);
            int next = Whole(groups, ref at, 90);

            if (version2)
            {
                // Two numbers and a flag the first layout has no place for.
                Whole(groups, ref at, 90);
                Whole(groups, ref at, 90);
                Take(groups, ref at, 290);
            }

            int nodes = WholeCount(groups, ref at, 90);
            List<ConstraintNodeData> taken = version2 ? TakeConstraintNodes(groups, ref at, nodes, true) : null;
            _data.BitLong(actions.Count);
            _data.BitLong(next);
            _data.BitLong(version2 ? taken.Count : nodes);
            H(3, own);

            foreach (ulong action in actions)
            {
                H(3, action);
            }

            if (version2)
            {
                WriteConstraintNodes1(taken);
                return;
            }

            for (int i = 0; i < nodes; i++)
            {
                WriteConstraintNode(groups, ref at);
            }
        }

        /// <summary>
        /// The nodes of a group of the version 2 in the first layout, by identifier as the groups of that layout come: each
        /// with its class as a text, its identifier, its byte and its numbers, and what its class holds. The fourth real of a
        /// circle and an arc, which the first layout has no place for, is left out.
        /// </summary>
        private void WriteConstraintNodes1(List<ConstraintNodeData> nodes)
        {
            nodes.Sort((a, b) => a.Id != b.Id ? a.Id.CompareTo(b.Id) : a.Order.CompareTo(b.Order));

            foreach (ConstraintNodeData node in nodes)
            {
                T(node.Kind);
                _data.BitLong(node.Id);
                _data.RawChar(node.Byte);
                _data.BitLong(node.Numbers.Count);

                foreach (int number in node.Numbers)
                {
                    _data.BitLong(number);
                }

                if (node.Kind == "AcConstrainedArc" || node.Kind == "AcConstrainedCircle")
                {
                    // The pointer, a number and three points of three groups come first, then the four reals.
                    node.Fields.RemoveAt(14);
                }

                int field = 0;
                WriteConstraintFields(node.Kind, node.Fields, ref field, false);
            }
        }

        /// <summary>The identifiers of the constraints a piece of geometry takes part in: a count and each number.</summary>
        private void WriteConstraintNumbers(List<KeyValuePair<int, string>> groups, ref int at)
        {
            int count = WholeCount(groups, ref at, 90);
            _data.BitLong(count);

            for (int i = 0; i < count; i++)
            {
                _data.BitLong(Whole(groups, ref at, 90));
            }
        }

        private void WriteConstraintNode(List<KeyValuePair<int, string>> groups, ref int at)
        {
            string kind = Take(groups, ref at, 1);
            T(kind);
            Take(groups, ref at, 330);
            _data.BitLong(Whole(groups, ref at, 90));
            _data.RawChar(Whole(groups, ref at, 70));
            WriteConstraintNumbers(groups, ref at);
            WriteConstraintFields(kind, groups, ref at, false);
        }

        /// <summary>
        /// What a node holds past its identifiers (and past its byte, in the layout of R2018), by its class; the arcs and
        /// circles of the version 2 have a fourth real, which is 0 where the groups do not have it.
        /// </summary>
        private void WriteConstraintFields(
            string kind,
            List<KeyValuePair<int, string>> groups,
            ref int at,
            bool version2
        )
        {
            switch (kind)
            {
                case "AcHelpParameter":
                    _data.BitDouble(Real(groups, ref at, 40));
                    _data.Bit(Whole(groups, ref at, 290) != 0);
                    break;
                case "AcConstrainedPoint":
                    H(4, DwgRecord.Hex(Take(groups, ref at, 330, "0")));
                    _data.BitLong(Whole(groups, ref at, 90));
                    _data.Point3(Point(groups, ref at, 10));
                    break;
                case "AcConstrainedImplicitPoint":
                    H(4, DwgRecord.Hex(Take(groups, ref at, 330, "0")));
                    _data.BitLong(Whole(groups, ref at, 90));
                    _data.RawChar(Whole(groups, ref at, 280));
                    _data.BitLong(Whole(groups, ref at, 90));
                    _data.BitLong(Whole(groups, ref at, 90));
                    break;
                case "AcConstrainedBoundedLine":
                    H(4, DwgRecord.Hex(Take(groups, ref at, 330, "0")));
                    _data.BitLong(Whole(groups, ref at, 90));
                    _data.Point3(Point(groups, ref at, 10));
                    _data.Point3(Point(groups, ref at, 10));
                    bool ray = Whole(groups, ref at, 290) != 0;
                    _data.Bit(ray);
                    _data.Point3(Point(groups, ref at, 10));

                    // A ray has its start alone.
                    if (!ray)
                    {
                        _data.Point3(Point(groups, ref at, 11));
                    }

                    break;
                case "AcConstrainedArc":
                case "AcConstrainedCircle":
                    H(4, DwgRecord.Hex(Take(groups, ref at, 330, "0")));
                    _data.BitLong(Whole(groups, ref at, 90));

                    for (int i = 0; i < 3; i++)
                    {
                        _data.Point3(Point(groups, ref at, 10));
                    }

                    for (int i = 0; i < (version2 ? 4 : 3); i++)
                    {
                        _data.BitDouble(Real(groups, ref at, 40));
                    }

                    if (kind == "AcConstrainedArc")
                    {
                        _data.Point3(Point(groups, ref at, 10));
                        _data.Point3(Point(groups, ref at, 11));
                    }

                    break;
                case "AcConstrainedEllipse":
                case "AcConstrainedBoundedEllipse":
                    H(4, DwgRecord.Hex(Take(groups, ref at, 330, "0")));
                    _data.BitLong(Whole(groups, ref at, 90));
                    _data.Point3(Point(groups, ref at, 10));
                    _data.Point3(Point(groups, ref at, 11));
                    _data.BitDouble(Real(groups, ref at, 40));

                    if (kind == "AcConstrainedBoundedEllipse")
                    {
                        _data.Point3(Point(groups, ref at, 10));
                        _data.Point3(Point(groups, ref at, 11));
                    }

                    break;
                case "AcConstrainedSpline":
                    WriteConstrainedSpline(groups, ref at);
                    break;
                case "AcConstrainedRigidSet":
                    H(4, DwgRecord.Hex(Take(groups, ref at, 330, "0")));
                    _data.BitLong(Whole(groups, ref at, 90));
                    _data.Bit(Whole(groups, ref at, 290) != 0);

                    for (int i = 0; i < 16; i++)
                    {
                        _data.BitDouble(Real(groups, ref at, 40));
                    }

                    WriteConstraintNumbers(groups, ref at);
                    break;
                case "AcG2SmoothConstraint":
                    _data.BitLong(Whole(groups, ref at, 90));
                    _data.Bit(Whole(groups, ref at, 290) != 0);
                    _data.Bit(Whole(groups, ref at, 290) != 0);
                    WriteConstraintNumbers(groups, ref at);
                    break;
                case "AcConstrainedLine":
                case "AcConstrainedDatumLine":
                case "AcConstrained2PointsConstructionLine":
                    H(4, DwgRecord.Hex(Take(groups, ref at, 330, "0")));
                    _data.BitLong(Whole(groups, ref at, 90));
                    _data.Point3(Point(groups, ref at, 10));
                    _data.Point3(Point(groups, ref at, 10));
                    break;
                default:
                    _data.BitLong(Whole(groups, ref at, 90));
                    _data.Bit(Whole(groups, ref at, 290) != 0);
                    _data.Bit(Whole(groups, ref at, 290) != 0);

                    if (kind == "AcHorizontalConstraint" || kind == "AcVerticalConstraint")
                    {
                        _data.BitLong(Whole(groups, ref at, 90));
                    }
                    else if (
                        kind == "AcDistanceConstraint"
                        || kind == "AcAngleConstraint"
                        || kind == "Ac3PointAngleConstraint"
                        || kind == "AcRadiusDiameterConstraint"
                    )
                    {
                        H(5, DwgRecord.Hex(Take(groups, ref at, 340, "0")));
                        H(5, DwgRecord.Hex(Take(groups, ref at, 340, "0")));
                        int directed = Whole(groups, ref at, 280);
                        _data.RawChar(directed);

                        if (kind == "AcDistanceConstraint" && directed != 0)
                        {
                            _data.Point3(Point(groups, ref at, 10));
                        }
                    }

                    break;
            }
        }

        /// <summary>
        /// The groups of a spline's node: the pointer, a number, two flags, the degree and the knot tolerance, then the
        /// knots, the weights and the control points, each with its length, its physical length and what it grows by, and the
        /// identifiers of its implicit points.
        /// </summary>
        private void WriteConstrainedSpline(List<KeyValuePair<int, string>> groups, ref int at)
        {
            H(4, DwgRecord.Hex(Take(groups, ref at, 330, "0")));
            _data.BitLong(Whole(groups, ref at, 90));
            _data.Bit(Whole(groups, ref at, 70) != 0);
            _data.Bit(Whole(groups, ref at, 70) != 0);
            _data.BitLong(Whole(groups, ref at, 90));
            _data.BitDouble(Real(groups, ref at, 40));

            for (int array = 0; array < 3; array++)
            {
                int length = WholeCount(groups, ref at, 90);
                _data.BitLong(length);
                _data.BitLong(Whole(groups, ref at, 90));
                _data.BitLong(Whole(groups, ref at, 90));

                for (int i = 0; i < length; i++)
                {
                    if (array < 2)
                    {
                        _data.BitDouble(Real(groups, ref at, 40));
                    }
                    else
                    {
                        _data.Point3(Point(groups, ref at, 10));
                    }
                }
            }

            WriteConstraintNumbers(groups, ref at);
        }

        /// <summary>A node of a constraint group, taken from the groups of either layout of its DXF.</summary>
        private sealed class ConstraintNodeData
        {
            public string Kind;
            public int Id;
            public int Order;
            public int Byte;
            public readonly List<int> Numbers = new List<int>();
            public readonly List<KeyValuePair<int, string>> Fields = new List<KeyValuePair<int, string>>();
        }

        /// <summary>
        /// The nodes of a constraint group from its groups: where the groups are of the version 2 (the layout of AutoCAD 2018,
        /// <c>DwgObjectReader.ReadAssocConstraintGroup2</c>) a directory of class and identifier and then each node by its
        /// identifier; where they are not, each node from its class on.
        /// </summary>
        private static List<ConstraintNodeData> TakeConstraintNodes(
            List<KeyValuePair<int, string>> groups,
            ref int at,
            int count,
            bool version2
        )
        {
            var nodes = new List<ConstraintNodeData>();

            for (int i = 0; i < count && at < groups.Count; i++)
            {
                var node = new ConstraintNodeData { Order = i, Kind = Take(groups, ref at, 1) };
                nodes.Add(node);

                if (version2)
                {
                    node.Id = Whole(groups, ref at, 90);
                    continue;
                }

                Take(groups, ref at, 330);
                node.Id = Whole(groups, ref at, 90);
                node.Byte = Whole(groups, ref at, 70);
                TakeConstraintNumbers(node, groups, ref at);

                while (at < groups.Count && groups[at].Key != 1)
                {
                    node.Fields.Add(groups[at++]);
                }
            }

            if (version2)
            {
                foreach (ConstraintNodeData node in nodes)
                {
                    Take(groups, ref at, 90);
                    TakeConstraintNumbers(node, groups, ref at);
                    node.Byte = Whole(groups, ref at, 70);

                    foreach (
                        int code in DxfConstraintNodes.FieldCodes(node.Kind, true, () =>
                            node.Fields[node.Fields.Count - 1].Value
                        )
                    )
                    {
                        // A length read from broken groups stops where they do.
                        if (at >= groups.Count)
                        {
                            break;
                        }

                        node.Fields.Add(new KeyValuePair<int, string>(code, Take(groups, ref at, code, "0")));
                    }
                }
            }

            return nodes;
        }

        private static void TakeConstraintNumbers(
            ConstraintNodeData node,
            List<KeyValuePair<int, string>> groups,
            ref int at
        )
        {
            int numbers = WholeCount(groups, ref at, 90);

            for (int i = 0; i < numbers; i++)
            {
                node.Numbers.Add(Whole(groups, ref at, 90));
            }
        }

        /// <summary>
        /// A group of constraints in the layout of R2018, from the groups of either layout of its DXF (a group of the version
        /// 1 is brought up to the version 2, as AutoCAD does when it saves one): the action, the number and flag, the plane,
        /// the actions it owns, two numbers and a flag that are 0, the table of the classes of its nodes in the order they are
        /// first named by identifier, the directory of the nodes (the table's number of the class, from 1, and the
        /// identifier), and the nodes in the order of the directory.
        /// </summary>
        private void WriteAssocConstraintGroup2()
        {
            List<KeyValuePair<int, string>> groups = Sequence();
            int at = 0;
            bool version2 = groups.Count > 0 && DwgRecord.Int(groups[0].Value) >= 2;
            WriteAssocAction(groups, ref at, 2);
            _data.BitLong(Whole(groups, ref at, 90));
            _data.Bit(Whole(groups, ref at, 70) != 0);

            for (int i = 0; i < 3; i++)
            {
                _data.Point3(Point(groups, ref at, 10));
            }

            ulong own = DwgRecord.Hex(Take(groups, ref at, 360, "0"));
            int count = WholeCount(groups, ref at, 90);
            var actions = new List<ulong>();

            for (int i = 0; i < count; i++)
            {
                actions.Add(DwgRecord.Hex(Take(groups, ref at, 360, "0")));
            }

            actions = Written(actions);
            int next = Whole(groups, ref at, 90);
            int first = 0;
            int second = 0;

            if (version2)
            {
                first = Whole(groups, ref at, 90);
                second = Whole(groups, ref at, 90);
                Take(groups, ref at, 290);
            }

            int nodeCount = WholeCount(groups, ref at, 90);
            List<ConstraintNodeData> nodes = TakeConstraintNodes(groups, ref at, nodeCount, version2);
            nodes.Sort((a, b) => a.Id != b.Id ? a.Id.CompareTo(b.Id) : a.Order.CompareTo(b.Order));
            var classes = new List<string>();

            foreach (ConstraintNodeData node in nodes)
            {
                if (!classes.Contains(node.Kind))
                {
                    classes.Add(node.Kind);
                }
            }

            _data.BitLong(actions.Count);
            _data.BitLong(next);
            _data.BitLong(first);
            _data.BitLong(second);
            _data.Bit(false);
            _data.BitShort(classes.Count);

            foreach (string kind in classes)
            {
                T(kind);
            }

            _data.BitLong(nodes.Count);
            H(3, own);

            foreach (ulong action in actions)
            {
                H(3, action);
            }

            foreach (ConstraintNodeData node in nodes)
            {
                _data.Bit(false);
                _data.BitShort(classes.IndexOf(node.Kind) + 1);
                _data.BitLong(node.Id);
            }

            foreach (ConstraintNodeData node in nodes)
            {
                _data.BitLong(node.Id);
                _data.BitLong(node.Numbers.Count);

                foreach (int number in node.Numbers)
                {
                    _data.BitLong(number);
                }

                _data.RawChar(node.Byte);
                int field = 0;
                WriteConstraintFields(node.Kind, node.Fields, ref field, true);
            }
        }

        /// <summary>A constraint parameter: a parameter of two points, the dependency it is tied to, its labels and its values.</summary>
        private void WriteBlockConstraintParameter()
        {
            List<KeyValuePair<int, string>> groups = Sequence();
            int at = 0;
            WriteBlock2PtParameter(groups, ref at);
            ulong dependency = DwgRecord.Hex(Take(groups, ref at, 330, "0"));
            T(Take(groups, ref at, 305));
            T(Take(groups, ref at, 306));
            // An angular one keeps its vertex and a point of its arc before its value, and a flag after it.
            bool angular = at < groups.Count && groups[at].Key == 1011;

            if (angular)
            {
                _data.Point3(Point(groups, ref at, 1011));
                _data.Point3(Point(groups, ref at, 1012));
            }

            _data.BitDouble(Real(groups, ref at, 140));

            if (angular)
            {
                _data.Bit(Whole(groups, ref at, 280) != 0);
            }

            WriteParameterValueSet(groups, ref at, 307, 96, 141, 175);
            H(4, dependency);
        }

        /// <summary>
        /// Writes a standalone ACDBASSOCACTION (used by associative arrays): base action fields, dependencies with ownership
        /// flags, and from R2013 the owned action parameters and value action parameters (before R2013 those live on the
        /// action body's AcDbAssocParamBasedActionBody).
        /// </summary>
        private void WriteAssocActionObject()
        {
            List<KeyValuePair<int, string>> groups = Sequence();
            int at = 0;
            int sourceVersion = Whole(groups, ref at, 90);
            int status = Whole(groups, ref at, 90);
            ulong network = DwgRecord.Hex(Take(groups, ref at, 330, "0"));
            ulong body = DwgRecord.Hex(Take(groups, ref at, 360, "0"));
            int actionIndex = Whole(groups, ref at, 90);
            int maxDepIndex = Whole(groups, ref at, 90);
            int depCount = Math.Max(0, Whole(groups, ref at, 90));
            var deps = new List<KeyValuePair<bool, ulong>>(depCount);

            for (int i = 0; i < depCount && at < groups.Count; i++)
            {
                bool owned = groups[at].Key == 360;
                ulong handle = DwgRecord.Hex(groups[at++].Value);

                if (_written.Contains(handle))
                {
                    deps.Add(new KeyValuePair<bool, ulong>(owned, handle));
                }
            }

            int targetVersion = ActionVersion;
            _data.BitLong(targetVersion);
            _data.BitLong(status);
            _data.BitLong(actionIndex);
            _data.BitLong(maxDepIndex);
            _data.BitLong(deps.Count);

            foreach (KeyValuePair<bool, ulong> dep in deps)
            {
                _data.Bit(dep.Key);
            }

            H(4, network);
            H(3, body);

            foreach (KeyValuePair<bool, ulong> dep in deps)
            {
                H(dep.Key ? 3 : 4, dep.Value);
            }

            if (targetVersion >= 2)
            {
                if (sourceVersion >= 2)
                {
                    WriteAssocActionParams(groups, ref at);
                }
                else
                {
                    DwgRecord bodyRecord = _drawing.Find(body);
                    List<KeyValuePair<int, string>> bodyParams =
                        bodyRecord != null ? SequenceOf(bodyRecord, "AcDbAssocParamBasedActionBody") : null;

                    if (bodyParams != null && bodyParams.Count > 0)
                    {
                        int bAt = 0;
                        Whole(bodyParams, ref bAt, 90);
                        WriteAssocActionParams(bodyParams, ref bAt);
                    }
                    else
                    {
                        _data.BitLong(0);
                        _data.BitLong(0);
                        _data.BitLong(0);
                        _data.BitLong(0);
                    }
                }
            }
        }

        /// <summary>
        /// Writes the owned action parameter list and value action parameter list shared between ACDBASSOCACTION (R2013+)
        /// and ACDBASSOCARRAYACTIONBODY's AcDbAssocParamBasedActionBody (pre-R2013).
        /// </summary>
        private void WriteAssocActionParams(List<KeyValuePair<int, string>> groups, ref int at)
        {
            _data.BitLong(Whole(groups, ref at, 90));
            int ownedCount = Math.Max(0, Whole(groups, ref at, 90));
            var rawOwned = new List<ulong>(ownedCount);

            for (int i = 0; i < ownedCount && at < groups.Count; i++)
            {
                rawOwned.Add(DwgRecord.Hex(Take(groups, ref at, 360, "0")));
            }

            List<ulong> ownedParams = Written(rawOwned);
            _data.BitLong(ownedParams.Count);

            foreach (ulong handle in ownedParams)
            {
                H(3, handle);
            }

            _data.BitLong(Whole(groups, ref at, 90));
            int valCount = Math.Max(0, Whole(groups, ref at, 90));
            _data.BitLong(valCount);

            for (int i = 0; i < valCount && at < groups.Count; i++)
            {
                _data.BitLong(Whole(groups, ref at, 90));
                T(Take(groups, ref at, 1));
                _data.BitLong(Whole(groups, ref at, 90));
                int nVals = Math.Max(0, Whole(groups, ref at, 90));
                _data.BitLong(nVals);

                for (int k = 0; k < nVals; k++)
                {
                    if (IsObjectValue(groups, at, k == nVals - 1))
                    {
                        _data.BitShort(330);
                        H(4, DwgRecord.Hex(Take(groups, ref at, 330, "0")));
                    }
                    else
                    {
                        WriteAssocValue(groups, ref at, 1);
                    }

                    H(4, DwgRecord.Hex(Take(groups, ref at, 330, "0")));
                }

                H(4, DwgRecord.Hex(Take(groups, ref at, 330, "0")));
            }
        }

        /// <summary>
        /// Whether the value of a parameter at <paramref name="at"/> is an object (a center mark's CenterDepId), and not the
        /// object a value of none comes from: another pointer follows it, and after the last value one more after that.
        /// </summary>
        private static bool IsObjectValue(List<KeyValuePair<int, string>> groups, int at, bool last)
        {
            int pointers = 0;

            while (at + pointers < groups.Count && groups[at + pointers].Key == 330)
            {
                pointers++;
            }

            return pointers >= (last ? 3 : 2);
        }

        /// <summary>
        /// Writes the body of a center mark's or a center line's action: its version, before R2013 the parameters it holds
        /// (those of its record, or of its action where the record is of a later form), and its number.
        /// </summary>
        private void WriteAssocSmartCenterActionBody()
        {
            WriteActionBodyHead();
            List<KeyValuePair<int, string>> groups = SequenceFrom(_record, "AcDbSmartCenterActionBody");
            int at = 0;
            _data.BitLong(Whole(groups, ref at, 90));
        }

        /// <summary>
        /// Writes the version of an action body that holds parameters before R2013, and there the parameters: those of its own
        /// record, or those of the action that owns it.
        /// </summary>
        private void WriteActionBodyHead()
        {
            _data.BitLong(R2013Plus ? 2 : 1);

            if (R2013Plus)
            {
                return;
            }

            List<KeyValuePair<int, string>> paramBody = SequenceOf(_record, "AcDbAssocParamBasedActionBody");

            if (paramBody.Count > 0)
            {
                int pAt = 0;
                _data.BitLong(Whole(paramBody, ref pAt, 90));
                WriteAssocActionParams(paramBody, ref pAt);
                return;
            }

            _data.BitLong(0);
            DwgRecord owner = _drawing.Find(_record.Owner);
            List<KeyValuePair<int, string>> ownerGroups = owner != null ? SequenceOf(owner, "AcDbAssocAction") : null;

            if (ownerGroups != null && ownerGroups.Count > 0 && TryAdvancePastActionDeps(ownerGroups, out int oAt))
            {
                WriteAssocActionParams(ownerGroups, ref oAt);
            }
            else
            {
                _data.BitLong(0);
                _data.BitLong(0);
                _data.BitLong(0);
                _data.BitLong(0);
            }
        }

        /// <summary>
        /// Writes an ACDBASSOCARRAYACTIONBODY (rectangular, polar, or path associative array): action body version, pre-R2013
        /// param-based section (taken from its own record or from its owner ACDBASSOCACTION), array parameters class, item
        /// transforms and entity handles as the flags of each item say, and the 4x4 base transform matrix; and an
        /// ACDBASSOCARRAYMODIFYACTIONBODY, which has the places of its items after them.
        /// </summary>
        private void WriteAssocArrayActionBody()
        {
            WriteActionBodyHead();

            List<KeyValuePair<int, string>> groups = SequenceFrom(_record, "AcDbAssocArrayActionBody");
            int at = 0;
            _data.BitLong(Whole(groups, ref at, 90));
            T(Take(groups, ref at, 1));
            _data.BitLong(Whole(groups, ref at, 90));
            int itemCount = Math.Max(0, Whole(groups, ref at, 90));
            _data.BitLong(itemCount);
            T(Take(groups, ref at, 1));

            for (int i = 0; i < itemCount && at < groups.Count; i++)
            {
                _data.BitLong(Whole(groups, ref at, 90));
                _data.BitLong(Whole(groups, ref at, 90));
                _data.BitLong(Whole(groups, ref at, 90));
                _data.BitLong(Whole(groups, ref at, 90));
                int flags = Whole(groups, ref at, 90);
                _data.BitLong(flags);

                if ((flags & 4) != 0)
                {
                    WriteAssocMatrix(groups, ref at);
                }
                else
                {
                    _data.Point3(Point(groups, ref at, 11));
                }

                if ((flags & 2) != 0)
                {
                    WriteAssocMatrix(groups, ref at);
                }

                if ((flags & 8) != 0)
                {
                    H(4, DwgRecord.Hex(Take(groups, ref at, 330, "0")));
                }

                if ((flags & 16) != 0)
                {
                    H(4, DwgRecord.Hex(Take(groups, ref at, 330, "0")));
                }
            }

            WriteAssocMatrix(groups, ref at);

            if (_record.Type != "ACDBASSOCARRAYMODIFYACTIONBODY")
            {
                return;
            }

            _data.BitLong(Whole(groups, ref at, 90));
            int places = Math.Max(0, Whole(groups, ref at, 90));
            _data.BitLong(places);

            for (int i = 0; i < 3 * places; i++)
            {
                _data.BitLong(Whole(groups, ref at, 90));
            }
        }

        private void WriteAssocMatrix(List<KeyValuePair<int, string>> groups, ref int at)
        {
            for (int k = 0; k < 16; k++)
            {
                _data.BitDouble(Real(groups, ref at, 40));
            }
        }

        private void WriteAssocActionParamHead(List<KeyValuePair<int, string>> groups, ref int at)
        {
            int first = Whole(groups, ref at, 90);
            int flags = at < groups.Count && groups[at].Key == 90 ? Whole(groups, ref at, 90) : first;
            string name = Take(groups, ref at, 1);

            if (R2013Plus)
            {
                _data.BitLong(1);
                _data.BitLong(flags);
            }
            else
            {
                _data.BitLong(flags);
            }

            T(name);
            _data.BitLong(Whole(groups, ref at, 90));
            H(4, DwgRecord.Hex(Take(groups, ref at, 330, "0")));
        }

        /// <summary>Writes an ACDBASSOCVERTEXACTIONPARAM: param header, version, and 3D point.</summary>
        private void WriteAssocVertexActionParam()
        {
            List<KeyValuePair<int, string>> groups = Sequence();
            int at = 0;
            WriteAssocActionParamHead(groups, ref at);
            _data.BitLong(Whole(groups, ref at, 90));
            _data.Point3(Point(groups, ref at, 10));
        }

        /// <summary>Writes an ACDBASSOCEDGEACTIONPARAM: param header, version, subent handle, and optional AcGeCurve3d path.</summary>
        private void WriteAssocEdgeActionParam()
        {
            List<KeyValuePair<int, string>> groups = Sequence();
            int at = 0;
            WriteAssocActionParamHead(groups, ref at);
            _data.BitLong(Whole(groups, ref at, 90));
            H(4, DwgRecord.Hex(Take(groups, ref at, 330, "0")));
            bool hasGeometry = Whole(groups, ref at, 290) != 0;
            _data.Bit(hasGeometry);

            if (hasGeometry)
            {
                WriteAssocEdgeCurve(groups, ref at);
            }
        }

        private void WriteAssocEdgeCurve(List<KeyValuePair<int, string>> groups, ref int at)
        {
            int curveType = Whole(groups, ref at, 90);
            _data.BitLong(curveType);

            if (curveType == 47)
            {
                int count = Math.Max(0, Whole(groups, ref at, 90));
                _data.BitLong(count);

                for (int i = 0; i < count; i++)
                {
                    WriteAssocEdgeCurve(groups, ref at);
                }
            }
            else if (curveType == 11 || curveType == 17)
            {
                for (int i = 0; i < 3; i++)
                {
                    _data.Point3(Point(groups, ref at, 10));
                }

                for (int i = curveType == 11 ? 3 : 4; i > 0; i--)
                {
                    _data.BitDouble(Real(groups, ref at, 40));
                }

                // The real AutoCAD 2013 and later write after them: a DXF of an older version has none, and one before
                // AutoCAD 2013 has no room for it.
                double last = at < groups.Count && groups[at].Key == 40 ? Real(groups, ref at, 40) : 0.0;

                if (R2013Plus)
                {
                    _data.BitDouble(last);
                }
            }
            else if (curveType == 42)
            {
                _data.Bit(Whole(groups, ref at, 70) != 0);
                _data.Bit(Whole(groups, ref at, 70) != 0);
                _data.BitLong(Whole(groups, ref at, 90));
                _data.BitDouble(Real(groups, ref at, 40));

                // Knots, weights and control points.
                for (int array = 0; array < 3; array++)
                {
                    int count = Math.Max(0, Whole(groups, ref at, 90));
                    _data.BitLong(count);
                    _data.BitLong(Whole(groups, ref at, 90));
                    _data.BitLong(Whole(groups, ref at, 90));

                    for (int i = 0; i < count && at < groups.Count; i++)
                    {
                        if (array < 2)
                        {
                            _data.BitDouble(Real(groups, ref at, 40));
                        }
                        else
                        {
                            _data.Point3(Point(groups, ref at, 10));
                        }
                    }
                }
            }
            else
            {
                _data.Point3(Point(groups, ref at, 10));
                _data.Point3(Point(groups, ref at, 10));
            }
        }

        /// <summary>
        /// Whether a dependency on geometry names its edge by one of the classes a DWG of R2013 or later has a number for; one
        /// of another name, written as the number of another class, would name another edge, and is left out.
        /// </summary>
        private static bool EdgeNameIsKnown(DwgRecord record)
        {
            string name = SequenceOf(record, "AcDbAssocGeomDependency").Find(g => g.Key == 1).Value;
            return name == null
                || name == "AcDbAssocSingleEdgePersSubentId"
                || name == "AcDbAssocSimplePersSubentId"
                || name == "AcDbAssocEdgePersSubentId"
                || name == "AcDbAssocAsmBasedEntityPersSubentId";
        }

        /// <summary>Whether every AcGeCurve3d embedded in an ACDBASSOCEDGEACTIONPARAM is of a supported curve kind.</summary>
        private static bool EdgeCurvesAreKnown(DwgRecord record)
        {
            List<KeyValuePair<int, string>> edge = SequenceOf(record, "AcDbAssocEdgeActionParam");
            int at = 0;

            if (edge.Count == 0)
            {
                return true;
            }

            Whole(edge, ref at, 90);
            Take(edge, ref at, 330, "0");

            if (at >= edge.Count || edge[at].Key != 290 || Whole(edge, ref at, 290) == 0)
            {
                return true;
            }

            return CheckEdgeCurveKnown(edge, ref at, 0);
        }

        private static bool CheckEdgeCurveKnown(List<KeyValuePair<int, string>> groups, ref int at, int depth)
        {
            if (depth > 8 || at >= groups.Count || groups[at].Key != 90)
            {
                return false;
            }

            int curveType = Whole(groups, ref at, 90);

            if (curveType == 47)
            {
                if (at >= groups.Count || groups[at].Key != 90)
                {
                    return false;
                }

                int count = Whole(groups, ref at, 90);

                if (count < 0)
                {
                    return false;
                }

                for (int i = 0; i < count; i++)
                {
                    if (!CheckEdgeCurveKnown(groups, ref at, depth + 1))
                    {
                        return false;
                    }
                }

                return true;
            }

            if (curveType == 21 || curveType == 22 || curveType == 23)
            {
                Point(groups, ref at, 10);
                Point(groups, ref at, 10);
                return true;
            }

            if (curveType == 11 || curveType == 17)
            {
                for (int i = 0; i < 3; i++)
                {
                    Point(groups, ref at, 10);
                }

                for (int i = curveType == 11 ? 3 : 4; i > 0; i--)
                {
                    Real(groups, ref at, 40);
                }

                if (at < groups.Count && groups[at].Key == 40)
                {
                    at++;
                }

                return true;
            }

            if (curveType == 42)
            {
                Whole(groups, ref at, 70);
                Whole(groups, ref at, 70);
                Whole(groups, ref at, 90);
                Real(groups, ref at, 40);

                for (int array = 0; array < 3; array++)
                {
                    int count = Whole(groups, ref at, 90);
                    Whole(groups, ref at, 90);
                    Whole(groups, ref at, 90);

                    if (count < 0 || count > groups.Count - at)
                    {
                        return false;
                    }

                    for (int i = 0; i < count; i++)
                    {
                        if (array < 2)
                        {
                            Real(groups, ref at, 40);
                        }
                        else
                        {
                            Point(groups, ref at, 10);
                        }
                    }
                }

                return true;
            }

            return false;
        }

        private static List<KeyValuePair<int, string>> SequenceOf(DwgRecord record, string subclass)
        {
            var result = new List<KeyValuePair<int, string>>();
            bool inside = false;

            foreach (KeyValuePair<int, string> group in record.Body)
            {
                if (group.Key == 100)
                {
                    inside = group.Value.Trim() == subclass;
                    continue;
                }

                if (inside)
                {
                    result.Add(group);
                }
            }

            return result;
        }

        private static List<KeyValuePair<int, string>> SequenceFrom(DwgRecord record, string subclass)
        {
            var result = new List<KeyValuePair<int, string>>();
            bool started = false;

            foreach (KeyValuePair<int, string> group in record.Body)
            {
                if (group.Key == 100)
                {
                    if (!started && group.Value.Trim() == subclass)
                    {
                        started = true;
                    }

                    continue;
                }

                if (started)
                {
                    result.Add(group);
                }
            }

            return result;
        }

        private static bool TryAdvancePastActionDeps(List<KeyValuePair<int, string>> groups, out int at)
        {
            at = 0;
            int version = Whole(groups, ref at, 90);

            if (version < 2)
            {
                return false;
            }

            Whole(groups, ref at, 90);
            Take(groups, ref at, 330, "0");
            Take(groups, ref at, 360, "0");
            Whole(groups, ref at, 90);
            Whole(groups, ref at, 90);
            int depCount = Math.Max(0, Whole(groups, ref at, 90));

            for (int i = 0; i < depCount && at < groups.Count; i++)
            {
                at++;
            }

            return at < groups.Count;
        }
    }
}
