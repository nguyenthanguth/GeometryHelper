using System;
using System.Collections.Generic;

namespace GeometryHelper.Dxf
{
    internal sealed partial class DxfVersionConverter
    {
        #region The associative network of a dynamic block going down

        /// <summary>
        /// The groups of an action of a block's constraints (its type, and what follows it) in the layout a drawing of
        /// <paramref name="target"/> holds (see <see cref="ActionDown"/> and <see cref="ActionUp"/>).
        /// </summary>
        internal static List<KeyValuePair<int, string>> ActionForm(
            string type,
            List<KeyValuePair<int, string>> groups,
            int target
        )
        {
            var record = new Record();
            record.Groups.Add(new Group(0, type));
            groups.ForEach(g => record.Groups.Add(new Group(g.Key, g.Value)));
            var converter = new DxfVersionConverter(target, false);

            if (target < 1027)
            {
                converter.ActionDown(record);
            }
            else
            {
                converter.ActionUp(record);
            }

            return record
                .Groups.GetRange(1, record.Groups.Count - 1)
                .ConvertAll(g => new KeyValuePair<int, string>(g.Code, g.Value));
        }

        /// <summary>
        /// Gives an action of the associative network of a dynamic block (ACDBASSOCNETWORK, ACDBASSOCVARIABLE,
        /// ACDBASSOC2DCONSTRAINTGROUP) the layout of AutoCAD 2010 and 2007 when it goes to a version before R2013, as AutoCAD
        /// 2021 writes it there: the action at version 1, without the four numbers the version 2 of R2013 and R2018 adds after
        /// its three, and a constraint group in its first layout (see <see cref="GroupDown"/>). The parameters and values an
        /// action of a surface or of an array holds there go into its body (see <see cref="ParametersDown"/>). An action that
        /// is not at the version 2 is left as it is.
        /// </summary>
        private void ActionDown(Record record)
        {
            List<Group> groups = record.Groups;
            int at = groups.FindIndex(g => g.Code == 100 && g.Value == "AcDbAssocAction") + 1;

            // The version, the status, the network and the body, three numbers (the third is the dependency count),
            // any dependency pointers (360/330), then the four 90 groups added in version 2.
            if (
                at <= 0
                || at + 7 > groups.Count
                || !Number(groups[at].Value, out int version)
                || version < 2
                || groups[at + 6].Code != 90
                || !Number(groups[at + 6].Value, out int deps)
                || deps < 0
            )
            {
                return;
            }

            int tail = at + 7;

            if (tail + deps + 4 > groups.Count)
            {
                return;
            }

            for (int i = 0; i < deps; i++)
            {
                if (groups[tail + i].Code != 360 && groups[tail + i].Code != 330)
                {
                    return;
                }
            }

            tail += deps;

            if (ParametersDown(record, at, tail))
            {
                return;
            }

            for (int i = tail; i < tail + 4; i++)
            {
                if (groups[i].Code != 90)
                {
                    return;
                }
            }

            List<Group> own = null;

            if (record.Type == "ACDBASSOC2DCONSTRAINTGROUP")
            {
                own = GroupDown(record, tail + 4);

                if (own == null)
                {
                    return;
                }
            }

            groups[at] = Whole(90, 1);

            if (own == null)
            {
                groups.RemoveRange(tail, 4);
            }
            else
            {
                groups.RemoveRange(tail, groups.Count - tail);
                groups.AddRange(own);
            }
        }

        /// <summary>A node of a constraint group of the version 2: its class, identifier, byte, the identifiers it names and what its class holds.</summary>
        private sealed class ConstraintNode
        {
            internal string Kind;
            internal Group Id;
            internal Group Byte;
            internal readonly List<Group> Numbers = new List<Group>();
            internal readonly List<Group> Fields = new List<Group>();
        }

        /// <summary>
        /// Gives the groups of a constraint group of the version 2 (AutoCAD 2018: past the plane, the actions it owns and the next identifier,
        /// two numbers and a flag, a directory of every node as class and identifier, then the nodes by identifier without
        /// their class) the layout of the version 1 that AutoCAD 2010 and 2007 write: the count of the nodes, then each node by
        /// identifier with its class (1), its group (330, this record's handle), its identifier, byte and the identifiers it
        /// names, and what its class holds, a circle and an arc with three reals where the version 2 has four (the fourth is
        /// not kept). A group that does not read as the version 2, or holds a node of a class the library does not know, is left
        /// as it is (null). <paramref name="start"/> is where the group's own groups begin, past the action; the groups from there on come back.
        /// </summary>
        private List<Group> GroupDown(Record record, int start)
        {
            List<Group> groups = record.Groups;
            int at = start;

            // The number, the flag, the plane (three points), the owner of the actions, their count and each, the next identifier.
            if (
                !Skip(groups, ref at, 90, 70, 10, 20, 30, 10, 20, 30, 10, 20, 30, 360)
                || !Count(groups, ref at, out int actions)
            )
            {
                return null;
            }

            for (int i = 0; i < actions; i++)
            {
                if (!Skip(groups, ref at, 360))
                {
                    return null;
                }
            }

            if (!Skip(groups, ref at, 90))
            {
                return null;
            }

            int head = at;

            // Two numbers and a flag the first layout has no place for, then the count of the nodes and the directory.
            if (
                !Skip(groups, ref at, 90, 90, 290)
                || !Count(groups, ref at, out int count)
                || count > (groups.Count - at) / 2
            )
            {
                return null;
            }

            var nodes = new List<ConstraintNode>(count);

            for (int i = 0; i < count; i++)
            {
                if (at + 1 >= groups.Count || groups[at].Code != 1 || groups[at + 1].Code != 90)
                {
                    return null;
                }

                string kind = groups[at].Value.Trim();

                if (!DxfConstraintNodes.IsKnown(kind))
                {
                    return null;
                }

                nodes.Add(new ConstraintNode { Kind = kind, Id = groups[at + 1] });
                at += 2;
            }

            foreach (ConstraintNode node in nodes)
            {
                // Its identifier again, the count of the identifiers it names and each, its byte, and what its class holds.
                if (!Skip(groups, ref at, 90) || !Count(groups, ref at, out int named))
                {
                    return null;
                }

                for (int i = 0; i < named; i++)
                {
                    if (at >= groups.Count || groups[at].Code != 90)
                    {
                        return null;
                    }

                    node.Numbers.Add(groups[at++]);
                }

                if (at >= groups.Count || groups[at].Code != 70)
                {
                    return null;
                }

                node.Byte = groups[at++];

                foreach (int code in DxfConstraintNodes.FieldCodes(node.Kind, true))
                {
                    if (
                        DxfConstraintNodes.Ends(
                            node.Kind,
                            code,
                            node.Fields.Count > 0 ? node.Fields[node.Fields.Count - 1].Code : 0,
                            node.Fields.Count > 0 ? node.Fields[node.Fields.Count - 1].Value : null
                        )
                    )
                    {
                        break;
                    }

                    if (at >= groups.Count || groups[at].Code != code)
                    {
                        return null;
                    }

                    node.Fields.Add(groups[at++]);
                }
            }

            // The nodes by identifier, each in the order the directory gave them where identifiers are alike.
            var ordered = new List<KeyValuePair<int, ConstraintNode>>(count);

            for (int i = 0; i < count; i++)
            {
                ordered.Add(new KeyValuePair<int, ConstraintNode>(i, nodes[i]));
            }

            ordered.Sort(
                (a, b) =>
                {
                    int byId = WholeValue(a.Value.Id.Value).CompareTo(WholeValue(b.Value.Id.Value));
                    return byId != 0 ? byId : a.Key.CompareTo(b.Key);
                }
            );

            string handle = HandleOf(record);
            var made = new List<Group>(groups.Count);
            made.AddRange(groups.GetRange(start, head - start));
            made.Add(Whole(90, count));

            foreach (KeyValuePair<int, ConstraintNode> pair in ordered)
            {
                ConstraintNode node = pair.Value;
                made.Add(new Group(1, node.Kind));
                made.Add(new Group(330, handle ?? "0"));
                made.Add(node.Id);
                made.Add(node.Byte);
                made.Add(Whole(90, node.Numbers.Count));
                made.AddRange(node.Numbers);

                for (int i = 0; i < node.Fields.Count; i++)
                {
                    // The pointer, a number and three points of three groups come first, then the four reals; the fourth goes.
                    bool fourth = i == 14 && (node.Kind == "AcConstrainedArc" || node.Kind == "AcConstrainedCircle");

                    if (!fourth)
                    {
                        made.Add(node.Fields[i]);
                    }
                }
            }

            made.AddRange(groups.GetRange(at, groups.Count - at));
            return made;
        }

        /// <summary>Whether the groups from <paramref name="at"/> have the codes given, in order; <paramref name="at"/> moves past them.</summary>
        private static bool Skip(List<Group> groups, ref int at, params int[] codes)
        {
            if (at + codes.Length > groups.Count)
            {
                return false;
            }

            for (int i = 0; i < codes.Length; i++)
            {
                if (groups[at + i].Code != codes[i])
                {
                    return false;
                }
            }

            at += codes.Length;
            return true;
        }

        /// <summary>Reads the whole number of the group (90) at <paramref name="at"/>, which moves past it; false where it is not one or is negative.</summary>
        private static bool Count(List<Group> groups, ref int at, out int count)
        {
            count = 0;

            if (at >= groups.Count || groups[at].Code != 90 || !Number(groups[at].Value, out count) || count < 0)
            {
                return false;
            }

            at++;
            return true;
        }

        #endregion

        #region The actions of surfaces and arrays

        // The bodies of actions whose parameters AutoCAD 2013 and later keeps in the action, and 2010 and before in the body.
        private static readonly HashSet<string> ParameterBodies = new HashSet<string>(StringComparer.Ordinal)
        {
            "ACDBASSOCARRAYACTIONBODY",
            "ACDBASSOCARRAYMODIFYACTIONBODY",
            "ACDBASSOCEXTRUDEDSURFACEACTIONBODY",
            "ACDBASSOCLOFTEDSURFACEACTIONBODY",
            "ACDBASSOCREVOLVEDSURFACEACTIONBODY",
            "ACDBASSOCSWEPTSURFACEACTIONBODY",
            "AcDbCenterMarkActionBody",
            "AcDbCenterLineActionBody",
        };

        private const string ParameterSubclass = "AcDbAssocParamBasedActionBody";

        private Dictionary<string, Record> _actionRecords;

        /// <summary>The body of an action (the 360 after its version, status and network) where it is one of those that hold parameters.</summary>
        private Record ParameterBody(Record action, int version)
        {
            Group body = action.Groups[version + 3];
            Record found = body.Code == 360 ? ActionRecord(body.Value) : null;
            return found != null && ParameterBodies.Contains(found.Type) ? found : null;
        }

        /// <summary>The body or the argument of an action of a handle; null where there is none.</summary>
        private Record ActionRecord(string handle)
        {
            if (_actionRecords == null)
            {
                _actionRecords = new Dictionary<string, Record>(StringComparer.OrdinalIgnoreCase);

                foreach (Record record in Find("OBJECTS")?.Records ?? new List<Record>())
                {
                    string own =
                        record.Type.StartsWith("ACDBASSOC", StringComparison.Ordinal)
                        || ParameterBodies.Contains(record.Type)
                            ? HandleOf(record)
                            : null;

                    if (own != null)
                    {
                        _actionRecords[own] = record;
                    }
                }
            }

            return _actionRecords.TryGetValue(handle.Trim(), out Record found) ? found : null;
        }

        /// <summary>
        /// Gives the parameters an action or a body owns (360) the owner given: the body owns them before R2013, the action
        /// from R2013, as their owner (330, and the 330 of the reactors) says.
        /// </summary>
        private void HandOver(List<Group> owned, string from, string to)
        {
            foreach (Group pointer in owned)
            {
                Record record = pointer.Code == 360 ? ActionRecord(pointer.Value) : null;

                if (record == null)
                {
                    continue;
                }

                for (int i = 1; i < record.Groups.Count && record.Groups[i].Code != 100; i++)
                {
                    if (
                        record.Groups[i].Code == 330
                        && string.Equals(record.Groups[i].Value.Trim(), from, StringComparison.OrdinalIgnoreCase)
                    )
                    {
                        record.Groups[i] = new Group(330, to);
                    }
                }
            }
        }

        /// <summary>Where the version of an action body (90) stands, after its subclass; -1 where it is not the number given.</summary>
        private static int BodyVersion(Record body, int version)
        {
            int at = body.Groups.FindIndex(g => g.Code == 100 && g.Value == "AcDbAssocActionBody") + 1;

            return
                at > 0
                && at + 1 < body.Groups.Count
                && body.Groups[at].Code == 90
                && Number(body.Groups[at].Value, out int found)
                && found == version
                ? at
                : -1;
        }

        /// <summary>
        /// Moves what an action of the version 2 holds after its dependencies (a number, the parameters it owns and the values,
        /// each with its name, as an extrusion of 40.5 high) into its body, under AcDbAssocParamBasedActionBody after a number
        /// 0, the body and the action at the version 1, as AutoCAD 2021 writes a surface or an array of R2010. False where the
        /// action has no such body, and nothing is changed.
        /// </summary>
        private bool ParametersDown(Record action, int version, int tail)
        {
            Record body = ParameterBody(action, version);
            int at = body == null ? -1 : BodyVersion(body, 2);

            if (at < 0 || body.Groups[at + 1].Value == ParameterSubclass)
            {
                return false;
            }

            List<Group> groups = action.Groups;
            int end = groups.FindIndex(tail, g => g.Code >= 1000);
            end = end < 0 ? groups.Count : end;

            var moved = new List<Group> { new Group(100, ParameterSubclass), Whole(90, 0) };
            moved.AddRange(groups.GetRange(tail, end - tail));
            body.Groups[at] = Whole(90, 1);
            body.Groups.InsertRange(at + 1, moved);
            HandOver(moved, HandleOf(action), HandleOf(body));
            groups.RemoveRange(tail, end - tail);
            groups[version] = Whole(90, 1);
            return true;
        }

        /// <summary>The other way of <see cref="ParametersDown"/>, for a surface or an array going to R2013 or later.</summary>
        private bool ParametersUp(Record action, int version, int tail)
        {
            Record body = ParameterBody(action, version);
            int at = body == null ? -1 : BodyVersion(body, 1);

            if (at < 0 || at + 2 >= body.Groups.Count || body.Groups[at + 1].Value != ParameterSubclass)
            {
                return false;
            }

            // Past the subclass, its number 0; what follows up to the next subclass goes into the action.
            int end = body.Groups.FindIndex(at + 2, g => g.Code == 100 || g.Code >= 1000);
            end = end < 0 ? body.Groups.Count : end;

            if (end < at + 3)
            {
                return false;
            }

            List<Group> moved = body.Groups.GetRange(at + 3, end - at - 3);
            HandOver(moved, HandleOf(body), HandleOf(action));
            action.Groups.InsertRange(tail, moved);
            action.Groups[version] = Whole(90, 2);
            body.Groups.RemoveRange(at + 1, end - at - 1);
            body.Groups[at] = Whole(90, 2);
            return true;
        }

        /// <summary>
        /// Gives an argument of an action (an edge, a path or a point it works from) the layout of the version: before R2013
        /// without the number 1 that AutoCAD 2013 and 2018 write at the head of AcDbAssocActionParam, and without the real 0
        /// they write after a circle's, an arc's or an ellipse's (AutoCAD 2021 refuses a drawing of R2010 that has it:
        /// "Premature end of object").
        /// </summary>
        private void ActionParameter(Record record, bool down)
        {
            List<Group> groups = record.Groups;
            int at = groups.FindIndex(g => g.Code == 100 && g.Value == "AcDbAssocActionParam") + 1;

            if (at <= 0 || at + 2 >= groups.Count || groups[at].Code != 90)
            {
                return;
            }

            bool later = groups[at + 1].Code == 90;

            if (down && later && groups[at + 2].Code == 1)
            {
                groups.RemoveAt(at);
            }
            else if (!down && !later && groups[at + 1].Code == 1)
            {
                groups.Insert(at, Whole(90, 1));
            }

            int edge = groups.FindIndex(g => g.Code == 100 && g.Value == "AcDbAssocEdgeActionParam");

            // A circle or an arc (11) has three reals after its three points, an ellipse (17) four; a composite of several
            // curves has them one after another.
            for (int i = edge + 1; edge >= 0 && i + 9 < groups.Count; i++)
            {
                if (groups[i].Code != 90 || !Number(groups[i].Value, out int curve) || (curve != 11 && curve != 17))
                {
                    continue;
                }

                int reals = i + 1;

                if (!Skip(groups, ref reals, 10, 20, 30, 10, 20, 30, 10, 20, 30))
                {
                    continue;
                }

                int expected = curve == 11 ? 3 : 4;
                int count = 0;

                while (reals + count < groups.Count && groups[reals + count].Code == 40)
                {
                    count++;
                }

                if (down && count == expected + 1)
                {
                    groups.RemoveAt(reals + expected);
                }
                else if (!down && count == expected)
                {
                    groups.Insert(reals + expected, new Group(40, "0.0"));
                }
            }
        }

        #endregion

        #region The associative network of a dynamic block going up

        /// <summary>
        /// Gives an action of the associative network of a dynamic block (ACDBASSOCNETWORK, ACDBASSOCVARIABLE,
        /// ACDBASSOC2DCONSTRAINTGROUP) the layout of AutoCAD 2013 and 2018 when it goes to R2013 or later, as AutoCAD 2021 writes it
        /// there from a drawing of R2010 or R2007: the action at version 2, with four numbers (0) after its three, and a
        /// constraint group in its second layout (see <see cref="GroupUp"/>). An action that is not at the version 1 is left as it is.
        /// </summary>
        private void ActionUp(Record record)
        {
            List<Group> groups = record.Groups;
            int at = groups.FindIndex(g => g.Code == 100 && g.Value == "AcDbAssocAction") + 1;

            // The version, the status, the network and the body, then three numbers and any dependency pointers (360/330).
            if (at <= 0 || at + 7 > groups.Count || !Number(groups[at].Value, out int version) || version != 1)
            {
                return;
            }

            for (int i = at + 4; i < at + 7; i++)
            {
                if (groups[i].Code != 90)
                {
                    return;
                }
            }

            if (!Number(groups[at + 6].Value, out int deps) || deps < 0 || at + 7 + deps > groups.Count)
            {
                return;
            }

            int tail = at + 7;

            for (int i = 0; i < deps; i++)
            {
                if (groups[tail + i].Code != 360 && groups[tail + i].Code != 330)
                {
                    return;
                }
            }

            tail += deps;

            if (ParametersUp(record, at, tail))
            {
                return;
            }

            List<Group> own = null;

            if (record.Type == "ACDBASSOC2DCONSTRAINTGROUP")
            {
                own = GroupUp(record, tail);

                if (own == null)
                {
                    return;
                }
            }

            groups[at] = Whole(90, 2);
            var more = new List<Group>(4);

            for (int i = 0; i < 4; i++)
            {
                more.Add(Whole(90, 0));
            }

            if (own == null)
            {
                groups.InsertRange(tail, more);
            }
            else
            {
                groups.RemoveRange(tail, groups.Count - tail);
                groups.AddRange(more);
                groups.AddRange(own);
            }
        }

        /// <summary>
        /// Gives the groups of a constraint group of the version 1 (AutoCAD 2010 and 2007: past the plane, the actions it owns and
        /// the next identifier, the count of the nodes, then each node by identifier with its class, its group, identifier and
        /// byte, the identifiers it names and what its class holds) the layout of the version 2 that AutoCAD 2013 and 2018 write:
        /// two numbers and a flag (0), the count of the nodes, a directory of every node as class and identifier, then the
        /// nodes in that order without their class, each with its identifier, the identifiers it names, its byte and what its
        /// class holds, a circle and an arc with a fourth real (0) after their three. A group that does not read as the version
        /// 1, or holds a node of a class the library does not know, is left as it is (null). <paramref name="start"/> is
        /// where the group's own groups begin, past the action's three numbers; the groups from there on come back, without the
        /// four numbers the version 2 of an action adds, which the caller puts first.
        /// </summary>
        private List<Group> GroupUp(Record record, int start)
        {
            List<Group> groups = record.Groups;
            int at = start;

            // The number, the flag, the plane (three points), the owner of the actions, their count and each, the next identifier.
            if (
                !Skip(groups, ref at, 90, 70, 10, 20, 30, 10, 20, 30, 10, 20, 30, 360)
                || !Count(groups, ref at, out int actions)
            )
            {
                return null;
            }

            for (int i = 0; i < actions; i++)
            {
                if (!Skip(groups, ref at, 360))
                {
                    return null;
                }
            }

            if (!Skip(groups, ref at, 90))
            {
                return null;
            }

            int head = at;

            if (!Count(groups, ref at, out int count) || count > (groups.Count - at) / 5)
            {
                return null;
            }

            var nodes = new List<ConstraintNode>(count);

            for (int i = 0; i < count; i++)
            {
                // Its class, group, identifier and byte, the count of the identifiers it names and each, and what its class holds.
                if (at >= groups.Count || groups[at].Code != 1)
                {
                    return null;
                }

                string kind = groups[at].Value.Trim();

                if (!DxfConstraintNodes.IsKnown(kind))
                {
                    return null;
                }

                var node = new ConstraintNode { Kind = kind };
                at++;

                if (
                    !Skip(groups, ref at, 330)
                    || at + 1 >= groups.Count
                    || groups[at].Code != 90
                    || groups[at + 1].Code != 70
                )
                {
                    return null;
                }

                node.Id = groups[at++];
                node.Byte = groups[at++];

                if (!Count(groups, ref at, out int named))
                {
                    return null;
                }

                for (int j = 0; j < named; j++)
                {
                    if (at >= groups.Count || groups[at].Code != 90)
                    {
                        return null;
                    }

                    node.Numbers.Add(groups[at++]);
                }

                foreach (int code in DxfConstraintNodes.FieldCodes(kind, false))
                {
                    if (
                        DxfConstraintNodes.Ends(
                            kind,
                            code,
                            node.Fields.Count > 0 ? node.Fields[node.Fields.Count - 1].Code : 0,
                            node.Fields.Count > 0 ? node.Fields[node.Fields.Count - 1].Value : null
                        )
                    )
                    {
                        break;
                    }

                    if (at >= groups.Count || groups[at].Code != code)
                    {
                        return null;
                    }

                    node.Fields.Add(groups[at++]);
                }

                nodes.Add(node);
            }

            // The nodes by identifier, each in the order the groups gave them where identifiers are alike.
            var ordered = new List<KeyValuePair<int, ConstraintNode>>(count);

            for (int i = 0; i < count; i++)
            {
                ordered.Add(new KeyValuePair<int, ConstraintNode>(i, nodes[i]));
            }

            ordered.Sort(
                (a, b) =>
                {
                    int byId = WholeValue(a.Value.Id.Value).CompareTo(WholeValue(b.Value.Id.Value));
                    return byId != 0 ? byId : a.Key.CompareTo(b.Key);
                }
            );

            int capacity = (int)Math.Min(int.MaxValue, (long)groups.Count + 2L * count);
            var made = new List<Group>(capacity);
            made.AddRange(groups.GetRange(start, head - start));

            // Two numbers and a flag the second layout holds, all 0, then the count of the nodes and the directory.
            made.Add(Whole(90, 0));
            made.Add(Whole(90, 0));
            made.Add(Whole(290, 0));
            made.Add(Whole(90, count));

            foreach (KeyValuePair<int, ConstraintNode> pair in ordered)
            {
                made.Add(new Group(1, pair.Value.Kind));
                made.Add(pair.Value.Id);
            }

            foreach (KeyValuePair<int, ConstraintNode> pair in ordered)
            {
                ConstraintNode node = pair.Value;
                made.Add(node.Id);
                made.Add(Whole(90, node.Numbers.Count));
                made.AddRange(node.Numbers);
                made.Add(node.Byte);

                for (int i = 0; i < node.Fields.Count; i++)
                {
                    made.Add(node.Fields[i]);

                    // The pointer, a number and three points of three groups come first, then the three reals; a fourth follows.
                    if (i == 13 && (node.Kind == "AcConstrainedArc" || node.Kind == "AcConstrainedCircle"))
                    {
                        made.Add(new Group(40, "0.0"));
                    }
                }
            }

            made.AddRange(groups.GetRange(at, groups.Count - at));
            return made;
        }

        #endregion
    }
}
