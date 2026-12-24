using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    // What AutoCAD 2021 does to an associative array that MOVE, ROTATE, SCALE, MIRROR or ALIGN transforms, measured in the
    // records it writes after each. With the INSERT at I, the transformation T of scale s and S the scaling by s about the
    // origin, the INSERT ends at I' = T I S^-1, which has no scale of its own, and everything in the array's own
    // coordinates is scaled by S: the source objects, the places of the items, the spacings, the radius, the parameters'
    // points. An array moved, turned or mirrored so keeps everything and only its INSERT and the transformation its body
    // ends with change. A path array moved or scaled with its path, and not turned, keeps its INSERT where it was instead,
    // the items taking the change. One transformed without its path lets it go and keeps the curve, in its own coordinates.
    internal sealed partial class DxfFile
    {
        /// <summary>See <see cref="DxfDatabase.TransformAssociativeArrays"/>.</summary>
        internal IReadOnlyList<DxfBlockReference> TransformArrays(
            IReadOnlyList<DxfEntity> entities,
            GeoTransform3 transform
        )
        {
            var kept = new List<DxfBlockReference>();

            if (Database == null || !HoldsObjects || !IsSimilarity(transform, out double scale))
            {
                return kept;
            }

            var plans = new List<ArrayPlan>();
            HashSet<string> moved = null;

            foreach (DxfEntity entity in entities)
            {
                if (!(entity is DxfBlockReference insert) || insert.IsErased)
                {
                    continue;
                }

                foreach (string reactor in ReactorsOf(insert.Item))
                {
                    DxfItem action = ArrayActionOf(reactor);

                    if (action == null || !DxfDatabase.SameHandle(DependedOn(ObjectItem(reactor)), insert.Handle))
                    {
                        continue;
                    }

                    moved = moved
                        ?? new HashSet<string>(
                            entities.Where(e => e != null && e.Handle != null).Select(e => e.Handle),
                            StringComparer.OrdinalIgnoreCase
                        );

                    ArrayPlan plan = PlanArray(insert, action, transform, scale, moved);

                    if (plan != null)
                    {
                        plans.Add(plan);
                    }

                    break;
                }
            }

            HashSet<ArrayPlan> shared = SharedBlocks(plans);

            foreach (ArrayPlan plan in plans)
            {
                if (!shared.Contains(plan))
                {
                    Apply(plan, scale);
                    kept.Add(plan.Insert);
                }
            }

            return kept;
        }

        // One array and what is to be done with it.
        private sealed class ArrayPlan
        {
            internal DxfBlockReference Insert;
            internal DxfItem Action;
            internal DxfItem Body;
            internal DxfBlockTableRecord Source;
            internal DxfItem PathDependency;
            internal DxfEntity Path;
            internal bool Tied;

            // Where the INSERT ends, and what takes the old places of the items to the new ones.
            internal GeoTransform3 Placed;
            internal GeoTransform3 Within;

            // What takes the curve the edge parameter holds to the new one.
            internal GeoTransform3 Edge;

            // Whether the INSERT of the items or the source objects change, which no other INSERT may draw then.
            internal bool ChangesBlocks;
        }

        // Whether a transformation moves, turns, mirrors and scales alike along every axis, and by what.
        private static bool IsSimilarity(GeoTransform3 transform, out double scale)
        {
            GeoVector3 x = transform.Transform(new GeoVector3(1, 0, 0));
            GeoVector3 y = transform.Transform(new GeoVector3(0, 1, 0));
            GeoVector3 z = transform.Transform(new GeoVector3(0, 0, 1));
            double length = x.Length;
            scale = length;
            double tolerance = Tolerance.Default.EqualVector;

            return length > tolerance
                && Math.Abs(y.Length - length) <= tolerance * length
                && Math.Abs(z.Length - length) <= tolerance * length
                && Math.Abs(x.DotProduct(y)) <= tolerance * length * length
                && Math.Abs(y.DotProduct(z)) <= tolerance * length * length
                && Math.Abs(z.DotProduct(x)) <= tolerance * length * length;
        }

        // Whether two transformations turn, mirror and scale alike, wherever they move to.
        private static bool SameLinear(GeoTransform3 one, GeoTransform3 other)
        {
            for (int row = 0; row < 3; row++)
            {
                for (int column = 0; column < 3; column++)
                {
                    if (Math.Abs(one[row, column] - other[row, column]) > Tolerance.Default.EqualVector)
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private ArrayPlan PlanArray(
            DxfBlockReference insert,
            DxfItem action,
            GeoTransform3 transform,
            double scale,
            HashSet<string> moved
        )
        {
            DxfBlockTableRecord items = insert.BlockTableRecord;

            if (items == null)
            {
                return null;
            }

            var plan = new ArrayPlan { Insert = insert, Action = action };

            foreach (DxfTypedValue owned in TailOf(action, 0))
            {
                if (owned.TypeCode != 360 || !(ObjectItem(owned.Value.Trim()) is DxfItem item))
                {
                    continue;
                }

                if (item.Type == "ACDBASSOCARRAYACTIONBODY")
                {
                    plan.Body = item;
                }
                else if (item.Type == "ACDBASSOCDEPENDENCY")
                {
                    string on = DependedOn(item);

                    if (DxfDatabase.SameHandle(on, insert.Handle))
                    {
                        continue;
                    }

                    // The blocks the array is drawn from, or the path: the one entity depended on beside the INSERT.
                    if (TryHex(on, out ulong handle) && Database.BlockTable.ByHandle(on) is DxfBlockTableRecord block)
                    {
                        if (!ReferenceEquals(block, items))
                        {
                            plan.Source = block;
                        }
                    }
                    else if (Database.TryGetObject(on, out DxfDBObject found) && found is DxfEntity path)
                    {
                        plan.PathDependency = item;
                        plan.Path = path;
                    }
                }
            }

            if (plan.Body == null || plan.Source == null)
            {
                return null;
            }

            GeoTransform3 now = insert.BlockTransform;
            GeoTransform3 scaling = GeoTransform3.Scaling(scale);
            GeoTransform3 before = transform.Inverse(Tolerance.Default) * now;
            plan.Tied = plan.Path != null && moved.Contains(plan.Path.Handle);

            // A path array and its path moved or scaled without a turn: the INSERT stays, the items take the change.
            bool stays = plan.Tied && SameLinear(transform, scaling);
            plan.Placed = stays ? before : now * GeoTransform3.Scaling(1.0 / scale);
            plan.Within = stays ? before.Inverse(Tolerance.Default) * transform * before : scaling;
            plan.Edge =
                plan.Tied ? transform
                : plan.Path != null ? plan.Placed.Inverse(Tolerance.Default) * transform
                : scaling;
            plan.ChangesBlocks =
                Math.Abs(scale - 1.0) > Tolerance.Default.EqualVector || !plan.Within.IsIdentity(Tolerance.Default);
            return plan;
        }

        // The arrays whose blocks another INSERT draws too: theirs cannot be changed in place. One walk of every block.
        private HashSet<ArrayPlan> SharedBlocks(List<ArrayPlan> plans)
        {
            var shared = new HashSet<ArrayPlan>();
            var items = new Dictionary<string, ArrayPlan>(StringComparer.OrdinalIgnoreCase);
            var sources = new Dictionary<string, List<ArrayPlan>>(StringComparer.OrdinalIgnoreCase);

            foreach (ArrayPlan plan in plans.Where(p => p.ChangesBlocks))
            {
                if (items.TryGetValue(plan.Insert.Name, out ArrayPlan other))
                {
                    shared.Add(plan);
                    shared.Add(other);
                }
                else
                {
                    items.Add(plan.Insert.Name, plan);
                }

                if (!sources.TryGetValue(plan.Source.Name, out List<ArrayPlan> of))
                {
                    sources.Add(plan.Source.Name, of = new List<ArrayPlan>());
                }

                of.Add(plan);
            }

            if (items.Count == 0)
            {
                return shared;
            }

            foreach (DxfBlockTableRecord block in Database.BlockTable)
            {
                foreach (DxfEntity entity in block)
                {
                    if (!(entity is DxfBlockReference reference))
                    {
                        continue;
                    }

                    string name = reference.Name;

                    if (items.TryGetValue(name, out ArrayPlan own) && reference.Handle != own.Insert.Handle)
                    {
                        shared.Add(own);
                    }

                    // The source objects are drawn by the items of their own array and nothing else.
                    if (
                        sources.TryGetValue(name, out List<ArrayPlan> of)
                        && (
                            of.Count > 1
                            || !string.Equals(block.Name, of[0].Insert.Name, StringComparison.OrdinalIgnoreCase)
                        )
                    )
                    {
                        shared.UnionWith(of);
                    }
                }
            }

            return shared;
        }

        private void Apply(ArrayPlan plan, double scale)
        {
            GeoTransform3 scaling = GeoTransform3.Scaling(scale);
            bool scaled = Math.Abs(scale - 1.0) > Tolerance.Default.EqualVector;
            GeoTransform3 unscaling = GeoTransform3.Scaling(1.0 / scale);

            // The source objects first: one that cannot be transformed leaves the records as they are.
            if (scaled)
            {
                foreach (DxfEntity entity in plan.Source.ToList())
                {
                    entity.TransformBy(scaling);
                }
            }

            if (plan.ChangesBlocks)
            {
                foreach (DxfBlockReference item in plan.Insert.BlockTableRecord.OfType<DxfBlockReference>().ToList())
                {
                    item.BlockTransform = plan.Within * item.BlockTransform * unscaling;
                }
            }

            if (!plan.Insert.BlockTransform.IsEqualTo(plan.Placed, Tolerance.Default))
            {
                plan.Insert.BlockTransform = plan.Placed;
            }

            TransformBody(plan.Body, plan, scale, true);

            foreach (DxfItem action in ModifyActionsOf(plan.Action))
            {
                foreach (DxfTypedValue owned in TailOf(action, 0))
                {
                    if (
                        owned.TypeCode == 360
                        && ObjectItem(owned.Value.Trim()) is DxfItem changes
                        && changes.Type == "ACDBASSOCARRAYMODIFYACTIONBODY"
                    )
                    {
                        TransformBody(changes, plan, scale, false);
                    }
                }
            }

            // The parameters and the values are the body's before R2013, and the action's own from then on.
            List<DxfTypedValue> body = TailOf(plan.Body, 0);
            DxfItem holder = After(body, "AcDbAssocParamBasedActionBody") >= 0 ? plan.Body : plan.Action;
            int kind = After(body, "AcDbAssocArrayActionBody") + 1;
            string parameters = kind > 0 && kind < body.Count ? body[kind].Value.Trim() : string.Empty;

            if (scaled)
            {
                ScaleValues(holder, parameters == "AcDbAssocArrayPolarParameters", scale);
            }

            bool reversed = false;

            foreach (DxfTypedValue owned in TailOf(holder, 0))
            {
                if (owned.TypeCode != 360 || !(ObjectItem(owned.Value.Trim()) is DxfItem parameter))
                {
                    continue;
                }

                if (parameter.Type == "ACDBASSOCEDGEACTIONPARAM")
                {
                    reversed = TransformEdge(parameter, plan.Edge, plan.Tied ? plan.Path : null);
                }
                else if (parameter.Type == "ACDBASSOCVERTEXACTIONPARAM" && scaled)
                {
                    ScaleVertex(parameter, scale);
                }
            }

            bool turned =
                plan.Tied
                && !plan.Placed.IsIdentity(Tolerance.Default)
                && !SameLinear(plan.Placed, GeoTransform3.Identity);

            if (parameters == "AcDbAssocArrayPathParameters")
            {
                SetPathDirection(holder, plan, reversed, turned);
            }

            if (plan.PathDependency != null && !plan.Tied)
            {
                SetReactor(plan.Path.Item, HandleOfObject(plan.PathDependency), false);
                DropDependency(plan.Action, plan.PathDependency);
            }
        }

        // The places of the items and, for the body of the array itself, the transformation of the INSERT that ends it.
        private void TransformBody(DxfItem body, ArrayPlan plan, double scale, bool main)
        {
            List<DxfTypedValue> tail = TailOf(body, 0);
            List<KeyValuePair<int, string>> groups = Pairs(tail);
            int start = After(tail, "AcDbAssocArrayActionBody");

            if (start < 0)
            {
                return;
            }

            GeoTransform3 scaling = GeoTransform3.Scaling(scale);
            GeoTransform3 unscaling = GeoTransform3.Scaling(1.0 / scale);
            int end = start;

            for (int i = start; i + 5 < groups.Count; i++)
            {
                if (groups[i].Key != 100 || groups[i].Value.Trim() != "AcDbAssocArrayItem")
                {
                    continue;
                }

                // Past the marker: four numbers that place the item among the others, then what it holds.
                int.TryParse(groups[i + 5].Value.Trim(), out int flags);
                int at = i + 6;

                if ((flags & 4) != 0)
                {
                    SetMatrix(groups, at, m => plan.Within * m * unscaling);
                    at += 16;
                }
                else
                {
                    SetPoint(groups, at, plan.Within);
                    at += 3;
                }

                // An item moved by itself: by how much, in the array's own coordinates.
                if ((flags & 2) != 0)
                {
                    SetMatrix(groups, at, m => scaling * m * unscaling);
                    at += 16;
                }

                end = at;
            }

            if (main)
            {
                int last = groups.FindIndex(end, g => g.Key == 40);

                if (last >= 0 && last + 16 <= groups.Count)
                {
                    SetMatrix(groups, last, m => plan.Placed);
                }
            }

            ReplaceTail(body, 0, groups);
        }

        // Scales the values that are distances: each value is its name (1), its kind and unit (90) and the number.
        private void ScaleValues(DxfItem holder, bool polar, double scale)
        {
            List<KeyValuePair<int, string>> groups = Pairs(TailOf(holder, 0));

            for (int i = 0; i + 3 < groups.Count; i++)
            {
                if (
                    groups[i].Key == 1
                    && groups[i + 3].Key == 40
                    && IsLength(groups[i].Value.Trim(), polar)
                    && Numbers.TryRead(groups[i + 3].Value, out double value)
                )
                {
                    SetNumber(groups, i + 3, value * scale);
                }
            }

            ReplaceTail(holder, 0, groups);
        }

        // The values of an array that are distances. The spacing of the items of a polar array is an angle.
        private static bool IsLength(string name, bool polar) =>
            name == "RowSpacing"
            || name == "LevelSpacing"
            || name == "RowElevation"
            || name == "Radius"
            || (name == "ItemSpacing" && !polar);

        // Sets a number of a list, its text kept where the number is the one it holds.
        private static void SetNumber(List<KeyValuePair<int, string>> groups, int at, double value)
        {
            if (
                !Numbers.TryRead(groups[at].Value, out double was)
                || Math.Abs(was - value) > 1E-12 * Math.Max(1.0, Math.Abs(value))
            )
            {
                groups[at] = new KeyValuePair<int, string>(groups[at].Key, Numbers.Exact(value + 0.0));
            }
        }

        private static double NumberAt(List<KeyValuePair<int, string>> groups, int at) =>
            Numbers.TryRead(groups[at].Value, out double value) ? value : 0.0;

        private static GeoVector3 VectorAt(List<KeyValuePair<int, string>> groups, int at) =>
            new GeoVector3(NumberAt(groups, at), NumberAt(groups, at + 1), NumberAt(groups, at + 2));

        private static void SetVector(List<KeyValuePair<int, string>> groups, int at, GeoVector3 value)
        {
            SetNumber(groups, at, value.X);
            SetNumber(groups, at + 1, value.Y);
            SetNumber(groups, at + 2, value.Z);
        }

        private static void SetPoint(List<KeyValuePair<int, string>> groups, int at, GeoTransform3 by)
        {
            GeoVector3 v = VectorAt(groups, at);
            GeoPoint3 p = by.Transform(new GeoPoint3(v.X, v.Y, v.Z));
            SetVector(groups, at, new GeoVector3(p.X, p.Y, p.Z));
        }

        // A matrix of 16 numbers by rows.
        private static void SetMatrix(
            List<KeyValuePair<int, string>> groups,
            int at,
            Func<GeoTransform3, GeoTransform3> change
        )
        {
            var m = new double[4, 4];

            for (int n = 0; n < 16; n++)
            {
                m[n / 4, n % 4] = NumberAt(groups, at + n);
            }

            GeoTransform3 made = change(new GeoTransform3(m));

            for (int n = 0; n < 16; n++)
            {
                SetNumber(groups, at + n, made[n / 4, n % 4]);
            }
        }

        // The points of a parameter at a point: the plane's normal, the origin and the base point of the source objects,
        // all scaled with them.
        private void ScaleVertex(DxfItem parameter, double scale)
        {
            List<DxfTypedValue> tail = TailOf(parameter, 0);
            int at = After(tail, "AcDbAssocVertexActionParam");

            if (at < 0 || at + 3 >= tail.Count)
            {
                return;
            }

            List<KeyValuePair<int, string>> groups = Pairs(tail);
            SetVector(groups, at + 1, VectorAt(groups, at + 1) * scale);
            ReplaceTail(parameter, 0, groups);
        }

        // Transforms the curve an edge parameter holds, as it is written there. An arc or an ellipse is mirrored with its
        // normal turned over: where the path it stands for, given where the array stays tied, has the other normal, the
        // curve is written running the other way, and true is returned.
        private bool TransformEdge(DxfItem parameter, GeoTransform3 by, DxfEntity path)
        {
            List<DxfTypedValue> tail = TailOf(parameter, 0);
            int at = After(tail, "AcDbAssocEdgeActionParam");

            // A version, a pointer and whether a curve follows, then the curve.
            if (at < 0 || at + 3 >= tail.Count || tail[at + 2].Value.Trim() != "1")
            {
                return false;
            }

            List<KeyValuePair<int, string>> groups = Pairs(tail);
            int next = at + 3;
            GeoVector3? normal =
                path is DxfArc arc ? arc.Normal
                : path is DxfCircle circle ? circle.Normal
                : path is DxfEllipse ellipse ? ellipse.Normal
                : (GeoVector3?)null;
            bool reversed = false;
            TransformCurve(groups, ref next, by, normal, ref reversed, 0);
            ReplaceTail(parameter, 0, groups);
            return reversed;
        }

        private static void TransformCurve(
            List<KeyValuePair<int, string>> groups,
            ref int at,
            GeoTransform3 by,
            GeoVector3? path,
            ref bool reversed,
            int depth
        )
        {
            if (depth > 8 || at >= groups.Count || !int.TryParse(groups[at].Value.Trim(), out int kind))
            {
                at = groups.Count;
                return;
            }

            double scale = by.Transform(new GeoVector3(1, 0, 0)).Length;
            double hand = by.Transform(new GeoVector3(1, 0, 0))
                .CrossProduct(by.Transform(new GeoVector3(0, 1, 0)))
                .DotProduct(by.Transform(new GeoVector3(0, 0, 1)));
            at++;

            if (kind == 47)
            {
                int count = (int)NumberAt(groups, at++);

                for (int i = 0; i < count && at < groups.Count; i++)
                {
                    TransformCurve(groups, ref at, by, null, ref reversed, depth + 1);
                }
            }
            else if ((kind == 21 || kind == 22 || kind == 23) && at + 6 <= groups.Count)
            {
                // A point and a direction, its length that of a segment.
                SetPoint(groups, at, by);
                SetVector(groups, at + 3, by.Transform(VectorAt(groups, at + 3)));
                at += 6;
            }
            else if (kind == 11 && at + 12 <= groups.Count)
            {
                // A circular arc: centre, normal, the direction angles are measured from, radius and two angles.
                SetPoint(groups, at, by);
                GeoVector3 normal = by.Transform(VectorAt(groups, at + 3)) * ((hand < 0 ? -1.0 : 1.0) / scale);
                GeoVector3 from = VectorAt(groups, at + 6);
                GeoVector3 turned = by.Transform(from) * (1.0 / scale);
                double start = NumberAt(groups, at + 10);
                double end = NumberAt(groups, at + 11);
                double turn = 2.0 * Math.PI;

                // AutoCAD 2021 keeps the direction the angles are measured from while it stays in the plane of the arc, and
                // turns the angles; an arc turned out of that plane takes the direction with it.
                if (Math.Abs(from.DotProduct(normal)) <= Tolerance.Default.EqualVector)
                {
                    double by0 = Math.Atan2(from.CrossProduct(turned).DotProduct(normal), from.DotProduct(turned));

                    if (Math.Abs(by0) > Tolerance.Default.EqualVector)
                    {
                        double first = (start + by0) % turn;
                        first += first < -Tolerance.Default.EqualVector ? turn : 0.0;
                        end = first + (end - start);
                        start = first;
                    }
                }
                else
                {
                    from = turned;
                }

                if (path is GeoVector3 own && normal.DotProduct(own) < 0.0)
                {
                    normal = normal * -1.0;
                    double was = start;
                    start = turn - end;
                    end = turn - was;
                    reversed = true;
                }

                SetVector(groups, at + 3, normal);
                SetVector(groups, at + 6, from);
                SetNumber(groups, at + 9, NumberAt(groups, at + 9) * scale);
                SetNumber(groups, at + 10, start);
                SetNumber(groups, at + 11, end);
                at += 12;
                at += at < groups.Count && groups[at].Key == 40 ? 1 : 0;
            }
            else if (kind == 17 && at + 13 <= groups.Count)
            {
                // An elliptic arc: centre, the two axis directions, the two radii and two angles.
                SetPoint(groups, at, by);
                GeoVector3 major = by.Transform(VectorAt(groups, at + 3)) * (1.0 / scale);
                GeoVector3 minor = by.Transform(VectorAt(groups, at + 6)) * (1.0 / scale);

                if (path is GeoVector3 own && major.CrossProduct(minor).DotProduct(own) < 0.0)
                {
                    minor = minor * -1.0;
                    double turn = 2.0 * Math.PI;
                    double start = NumberAt(groups, at + 11);
                    double end = NumberAt(groups, at + 12);
                    SetNumber(groups, at + 11, turn - end);
                    SetNumber(groups, at + 12, turn - start);
                    reversed = true;
                }

                SetVector(groups, at + 3, major);
                SetVector(groups, at + 6, minor);
                SetNumber(groups, at + 9, NumberAt(groups, at + 9) * scale);
                SetNumber(groups, at + 10, NumberAt(groups, at + 10) * scale);
                at += 13;
                at += at < groups.Count && groups[at].Key == 40 ? 1 : 0;
            }
            else if (kind == 42)
            {
                // A spline: two flags, the degree and the knot tolerance, then knots, weights and control points, each with
                // its count and the two numbers of the room made for it. The knots are kept, as AutoCAD 2021 keeps them.
                at += 4;

                for (int list = 0; list < 2 && at + 3 <= groups.Count; list++)
                {
                    at += 3 + (int)NumberAt(groups, at);
                }

                if (at + 3 <= groups.Count)
                {
                    int count = (int)NumberAt(groups, at);
                    at += 3;

                    for (int i = 0; i < count && at + 3 <= groups.Count; i++, at += 3)
                    {
                        SetPoint(groups, at, by);
                    }
                }
            }
            else
            {
                at = groups.Count;
            }
        }

        // PathDirection of a path array: bit 1 the way along the curve, bit 2 that the INSERT is turned or mirrored with the
        // path it is tied to. AutoCAD 2021 writes it where it is not 1, and where a path is let go.
        private void SetPathDirection(DxfItem holder, ArrayPlan plan, bool reversed, bool turned)
        {
            List<KeyValuePair<int, string>> groups = Pairs(TailOf(holder, 0));
            int name = groups.FindIndex(g => g.Key == 1 && g.Value.Trim() == "PathDirection");
            int was = name < 0 || name + 3 >= groups.Count ? 1 : (int)NumberAt(groups, name + 3);
            int now = ((was & 1) ^ (reversed ? 1 : 0)) | (turned ? 2 : 0);

            if (name >= 0)
            {
                if (now == was)
                {
                    return;
                }

                groups[name + 3] = Number(90, now);
            }
            else
            {
                int first = groups.FindIndex(g => g.Key == 1 && g.Value.Trim() == "ItemSpacing");
                int count = groups.FindIndex(g => g.Key == 1) - 2;

                if ((now == 1 && (plan.Tied || plan.PathDependency == null)) || first < 0 || count < 0)
                {
                    return;
                }

                // The values end the action from R2013, and stand before the body's array subclass before it.
                int end = groups.FindIndex(g => g.Key == 100 && g.Value.Trim() == "AcDbAssocArrayActionBody");
                groups[count] = Number(90, (int)NumberAt(groups, count) + 1);
                groups.InsertRange(
                    end < 0 ? groups.Count : end,
                    new[]
                    {
                        Number(90, 0),
                        new KeyValuePair<int, string>(1, "PathDirection"),
                        Number(90, 0),
                        Number(90, 1),
                        Number(90, now),
                        new KeyValuePair<int, string>(330, "0"),
                        new KeyValuePair<int, string>(330, "0"),
                    }
                );
            }

            ReplaceTail(holder, 0, groups);
        }
    }
}
