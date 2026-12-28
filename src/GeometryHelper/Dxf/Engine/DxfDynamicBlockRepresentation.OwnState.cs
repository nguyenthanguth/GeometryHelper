using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    internal static partial class DxfDynamicBlockRepresentation
    {
        // AutoCAD 2021 does not draw an INSERT's anonymous block anew from its values: it lays what the change does on the
        // block it drew before. Where that block is what the values give, the two come to the same; where it is not, as an
        // INSERT whose values say 130 and whose block is drawn 70, a set of Width 80 draws 20, a set of another property
        // leaves the width drawn 70, and every entity of a block drawn (1, 2) off stays off, turned, mirrored or scaled by
        // what the change turns, mirrors or scales. The same is done here: the difference of each entity drawn from the one
        // the values before give is kept on the one the values now give.
        //
        // So of a block drawn as its values say too, where two actions of an entity do not commute: a circle scaled about one
        // point and turned about another stands, after Width 130 and then 90 degrees, elsewhere than after the two in the
        // other order, and AutoCAD 2021 changed what was drawn. Each entity drawn is taken by what the change does to it, and
        // what that differs by from the block drawn anew is kept on the latter.

        /// <summary>How an entity of an anonymous block differs from the one the values it was read with give.</summary>
        private sealed class OwnOffset
        {
            /// <summary>The index of the entity among the block's, and its copy's among the anonymous block's.</summary>
            internal int Index;

            /// <summary>One vector for an entity moved whole, one for each end of a line or vertex of a polyline else.</summary>
            internal GeoVector3[] By;

            /// <summary>How much greater the radius of a circle is.</summary>
            internal double Radius;

            /// <summary>The turn and move of words turned from how the values give them.</summary>
            internal GeoTransform3 Turned;

            /// <summary>Whether no entity is drawn for this one of the block: erased from the anonymous block, it stays so.</summary>
            internal bool Erased;

            /// <summary>
            /// An entity drawn that stands for none alone: one added to the anonymous block, as it is, or a second of an entity
            /// of the block, changed as that one is. <see cref="Index"/> is then that one's, or -1.
            /// </summary>
            internal DxfEntity Added;
        }

        // The number AutoCAD tags an entity of a dynamic block with (AcDbBlockRepETag), which its copy in an anonymous block
        // keeps: by it AutoCAD 2021 tells what each entity drawn is, one erased staying erased, one added staying as it is and
        // a second of one tag changed as the first. Null where the entity has none.
        private static string TagOf(DxfEntity entity)
        {
            foreach (
                DxfTypedValue group in entity.GetXDataForApplication("AcDbBlockRepETag")
                    ?? (IReadOnlyList<DxfTypedValue>)new DxfTypedValue[0]
            )
            {
                if (group.TypeCode == 1071)
                {
                    return group.Value?.Trim();
                }
            }

            return null;
        }

        // The entity drawn for each of the block's, null where none is; the others drawn, each with the index of the one whose
        // tag it holds, or -1. By their places where the block's entities are not each tagged apart, then null where the block
        // drawn holds another number or other kinds than the block.
        private static DxfEntity[] Matched(
            List<DxfEntity> sources,
            List<DxfEntity> drawn,
            List<KeyValuePair<int, DxfEntity>> others
        )
        {
            var tags = new Dictionary<string, int>(StringComparer.Ordinal);

            for (int i = 0; i < sources.Count && tags != null; i++)
            {
                string tag = TagOf(sources[i]);

                if (tag == null || tags.ContainsKey(tag))
                {
                    tags = null;
                }
                else
                {
                    tags.Add(tag, i);
                }
            }

            var matched = new DxfEntity[sources.Count];

            if (tags == null)
            {
                if (drawn.Count != sources.Count)
                {
                    return null;
                }

                for (int i = 0; i < sources.Count; i++)
                {
                    if (drawn[i].GetType() != sources[i].GetType())
                    {
                        return null;
                    }

                    matched[i] = drawn[i];
                }

                return matched;
            }

            foreach (DxfEntity entity in drawn)
            {
                string tag = TagOf(entity);
                int at = tag != null && tags.TryGetValue(tag, out int found) ? found : -1;

                if (at >= 0 && entity.GetType() != sources[at].GetType())
                {
                    return null;
                }

                if (at >= 0 && matched[at] == null)
                {
                    matched[at] = entity;
                }
                else
                {
                    others.Add(new KeyValuePair<int, DxfEntity>(at, entity));
                }
            }

            // None of the block's tags drawn says nothing of what the entities drawn are.
            return Array.TrueForAll(matched, one => one == null) && sources.Count > 0 ? null : matched;
        }

        /// <summary>
        /// What the entities of the anonymous block an INSERT places differ by from the block its values before the change
        /// give, as each is to stand after the change: none where the block is drawn as its values say, which is then drawn
        /// anew from the values as it always was. Refuses, by name, where the INSERT is drawn otherwise and what AutoCAD would
        /// draw after the change is not worked out.
        /// </summary>
        private static List<OwnOffset> OwnState(
            DxfBlockReference insert,
            DxfBlockTableRecord dynamic,
            Block block,
            Dictionary<string, double[]> before,
            Dictionary<string, double[]> values,
            Dictionary<string, object> users
        )
        {
            var found = new List<OwnOffset>();
            DxfBlockTableRecord anonymous = insert.AnonymousBlockTableRecord;

            if (anonymous == null)
            {
                return found;
            }

            var sources = new List<DxfEntity>(dynamic);
            var drawn = new List<DxfEntity>(anonymous);
            bool arrayed = block.Actions.Exists(action => action.Kind == ActionKind.Array);

            // Only a block as the file holds it is one AutoCAD can have left otherwise, or one written here with what it was
            // left by: another written since the file was read was drawn from values, or put under the INSERT by the caller,
            // and is taken as drawn from them. So is every block of a definition changed since the file was read, which
            // UpdateAnonymousBlocks draws them anew of.
            bool held = insert.Item.File.BlocksLeftOtherwise.TryGetValue(anonymous.Handle, out long shape)
                ? shape == ShapeOf(dynamic)
                : !drawn.Exists(Written) && !sources.Exists(Written);

            // Asked only where something is drawn otherwise: a block other INSERTs place too, as AutoCAD's COPY leaves them,
            // is told where they all keep the same values; one of another's values is drawn from those, not from these.
            bool? told = null;
            bool Told() =>
                (told ?? (told = insert.Item.File.PlacedOnlyBy(anonymous, insert) || AllKeep(anonymous, insert))).Value;

            // A block that holds other entities than the definition, one added to the anonymous block or erased from it, is
            // one AutoCAD 2021 changes as it stands: the entity added stays, the one erased stays erased. An array adds
            // copies among them.
            var others = new List<KeyValuePair<int, DxfEntity>>();
            DxfEntity[] matched = arrayed ? null : Matched(sources, drawn, others);
            bool changed = !arrayed && (matched == null || others.Count > 0 || Array.IndexOf(matched, null) >= 0);

            // Beside an array, an entity none arrays is told by its tag, as AutoCAD 2021 scaled such a line on from where
            // the set before left it; the copies are those of the entities arrayed.
            DxfEntity[] beside = arrayed ? Matched(sources, drawn, new List<KeyValuePair<int, DxfEntity>>()) : null;
            bool Arrays(string handle) =>
                block.Actions.Exists(action => action.Kind == ActionKind.Array && Holds(action, handle));

            if (changed)
            {
                if (!held || !Told())
                {
                    return found;
                }

                // A dimension's picture goes with the entities written anew.
                if (
                    matched == null
                    || block.Constraints != null
                    || others.Exists(other => other.Value is DxfDimension || other.Value is DxfHatch)
                )
                {
                    throw Unworked(insert, "its anonymous block holds other entities than the definition of the block");
                }
            }

            // A block of constraints is solved from its entities as they are drawn: told against what the values before give,
            // and refused where one the constraints hold stands otherwise. One they hold nothing of stays as it is drawn, as
            // AutoCAD 2021 left a circle moved by (3, 7) beside a box whose width was then set.
            if (block.Constraints != null)
            {
                List<int> otherwise = held
                    ? ConstrainedOtherwise(dynamic, matched?.ToList() ?? drawn, before, users, found)
                    : null;

                if (otherwise == null || !Told())
                {
                    return new List<OwnOffset>();
                }

                if (arrayed || changed || block.Actions.Count > 0 || found.Count < otherwise.Count || Tied())
                {
                    throw Unworked(
                        insert,
                        "the block has constraints, which are solved from the entities as they are drawn"
                    );
                }

                return found;

                bool Tied()
                {
                    var sources = new List<DxfEntity>(dynamic);
                    return block.Constraints.Ties(otherwise.Select(i => sources[i].Handle));
                }
            }

            var copyOf = new Dictionary<string, DxfEntity>(StringComparer.OrdinalIgnoreCase);
            var expected = new List<DxfEntity>(sources.Count);

            foreach (DxfEntity source in sources)
            {
                DxfEntity copy = Copied(source);
                expected.Add(copy);
                copyOf[source.Handle] = copy;
            }

            Act(block, before, copyOf);

            // An array of a linear measured from its middle draws its entities, the first copy, back by half of the growth.
            foreach (BlockAction array in block.Actions)
            {
                if (
                    array.Kind == ActionKind.Array
                    && block.Parameters.Find(p => p.Id == array.Parameter) is Linear { Middle: true } middle
                )
                {
                    double[] back = middle.BaseMoved(before[middle.Id]);

                    foreach (string handle in array.Entities)
                    {
                        if (copyOf.TryGetValue(handle, out DxfEntity first))
                        {
                            // Over the line of each flip of the entity, as the array of a flipped one goes.
                            GeoVector3 by = FlipsOf(block, handle, before)
                                .Transform(new GeoVector3(back[0], back[1], 0.0));
                            first.TransformBy(GeoTransform3.Translation(by));
                        }
                    }
                }
            }

            // The anonymous block of a base point moved, or flipped, is drawn about it: told in the definition's own place.
            GeoVector3 anchor = Anchor(block, before);
            bool shifted =
                !Still(anchor)
                || block.Parameters.Exists(parameter =>
                    parameter.ShiftOf(before[parameter.Id]) is double[] shift
                    && Array.Exists(shift, by => Math.Abs(by) > Tolerance.Default.EqualPoint)
                );

            // The copies of an array about a base point moved are not told.
            if (arrayed && shifted)
            {
                return found;
            }

            if (!Still(anchor) && !arrayed)
            {
                DxfEntity There(DxfEntity entity)
                {
                    if (entity == null)
                    {
                        return null;
                    }

                    DxfEntity copy = Copied(entity);
                    copy.TransformBy(GeoTransform3.Translation(anchor));
                    return copy;
                }

                matched = Array.ConvertAll(matched, There);
                others = others.ConvertAll(other => new KeyValuePair<int, DxfEntity>(other.Key, There(other.Value)));
            }

            bool unmeasured = false;

            // What the values now give, to tell what the change does to what is drawn against: of the entities an action
            // works on, as none of the others is changed.
            var anew = new DxfEntity[sources.Count];
            var anewOf = new Dictionary<string, DxfEntity>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < sources.Count; i++)
            {
                string handle = sources[i].Handle;

                if (
                    block.Actions.Exists(action =>
                        Holds(action, handle)
                        || (
                            action.Kind == ActionKind.PolarStretch
                            && action.Turned.Exists(h => DxfDatabase.SameHandle(h, handle))
                        )
                    )
                )
                {
                    anew[i] = Copied(sources[i]);
                    anewOf[handle] = anew[i];
                }
            }

            Act(block, values, anewOf);
            bool off = changed;

            // Where an action takes a parameter along, or a polar parameter is set, what the values give turns and moves in
            // ways a change of the entity alone does not tell: there only what the drawn block differs by is taken along. An
            // entity scales alone hold is told by its changes, which AutoCAD 2021 laid one set after another.
            bool carried = block.Actions.Exists(action => action.Kind != ActionKind.Flip && action.Carried.Count > 0);
            bool turned = block.Parameters.Exists(parameter =>
                parameter is Polar && !before[parameter.Id].SequenceEqual(values[parameter.Id])
            );
            bool ScaledAlone(string handle) =>
                block.Actions.Exists(action => action.Kind == ActionKind.Scale && Holds(action, handle))
                && !block.Actions.Exists(action =>
                    action.Kind != ActionKind.Scale
                    && (Holds(action, handle) || action.Turned.Exists(h => DxfDatabase.SameHandle(h, handle)))
                );

            for (int i = 0; i < sources.Count; i++)
            {
                DxfEntity drawnAs = arrayed
                    ? Arrays(sources[i].Handle)
                        ? null
                        : beside?[i]
                    : matched[i];

                if (!arrayed && drawnAs == null)
                {
                    found.Add(new OwnOffset { Index = i, Erased = true });
                    continue;
                }

                // A dimension is placed by its picture and a HATCH by what it follows, an attribute definition that a flip
                // takes by its words anew and one not locked in the block stays: none is told.
                if (
                    expected[i] is DxfDimension
                    || expected[i] is DxfHatch
                    || (
                        expected[i] is DxfAttributeDefinition definition
                        && (
                            !definition.LockPositionInBlock
                            || block.Actions.Exists(a => a.Kind == ActionKind.Flip && Holds(a, sources[i].Handle))
                        )
                    )
                )
                {
                    continue;
                }

                // Flipped words are kept readable by where their ink is: where no font measures them, AutoCAD's place is
                // not the one worked out here, so they are not told against it.
                if (expected[i] is DxfDBText words && !words.IsMeasured && Flipped(block, sources[i].Handle, before))
                {
                    unmeasured = true;
                    continue;
                }

                DxfEntity stands = expected[i];

                if (arrayed && drawnAs == null)
                {
                    DxfEntity wanted = expected[i];

                    if (!held || drawn.Exists(one => one.GetType() == wanted.GetType() && !Differs(one, wanted, out _)))
                    {
                        continue;
                    }

                    if (!Told())
                    {
                        return new List<OwnOffset>();
                    }

                    throw Unworked(insert, "the block has an array, whose copies follow what is drawn");
                }

                if (held && Differs(drawnAs, expected[i], out _))
                {
                    if (!Told())
                    {
                        return new List<OwnOffset>();
                    }

                    stands = drawnAs;
                    off = true;

                    if (PolarStretched(block, sources[i].Handle, before, values))
                    {
                        throw Unworked(insert, "a polar stretch changes one of its entities");
                    }
                }
                else if (anew[i] == null || PolarStretched(block, sources[i].Handle, before, values))
                {
                    continue;
                }

                var moved = stands.Clone() as DxfEntity;
                ChangeDrawn(block, sources[i].Handle, before, values, moved);
                DxfEntity against = anew[i] ?? Copied(sources[i]);

                if (carried || (turned && !ScaledAlone(sources[i].Handle)))
                {
                    against = expected[i].Clone() as DxfEntity;
                    ChangeDrawn(block, sources[i].Handle, before, values, against);
                }

                if (!Differs(moved, against, out OwnOffset by))
                {
                    continue;
                }

                // Words that a flip takes are read the other way round after a turn than the values give them.
                if (by == null && Flips(block, sources[i].Handle))
                {
                    by = TurnedWords(moved, against);
                }

                if (by == null)
                {
                    throw Unworked(insert, "its " + expected[i].GetType().Name + " is not the shape the values give");
                }

                by.Index = i;
                found.Add(by);
            }

            // The others drawn, in their order: a second of an entity of the block is changed as that one is.
            foreach (KeyValuePair<int, DxfEntity> other in others)
            {
                var added = other.Value.Clone() as DxfEntity;

                if (other.Key >= 0)
                {
                    if (PolarStretched(block, sources[other.Key].Handle, before, values))
                    {
                        throw Unworked(insert, "a polar stretch changes one of its entities");
                    }

                    ChangeDrawn(block, sources[other.Key].Handle, before, values, added);
                }

                found.Add(new OwnOffset { Index = other.Key, Added = added });
            }

            if (found.Count == 0)
            {
                return found;
            }

            if (unmeasured)
            {
                throw Unworked(insert, "its flipped words are not measured by the drawing's fonts");
            }

            // What AutoCAD 2021 draws of these was not measured.
            if (off && (shifted || !Still(Anchor(block, values))))
            {
                throw Unworked(insert, "the base point of the block moves");
            }

            foreach (DxfEntity source in sources)
            {
                if (source is DxfHatch)
                {
                    throw Unworked(
                        insert,
                        "the block has a HATCH, which follows what is drawn or what the values give"
                    );
                }
            }

            return found;
        }

        /// <summary>A number of the records of a block's entities, which another number says were changed.</summary>
        internal static long ShapeOf(DxfBlockTableRecord block)
        {
            unchecked
            {
                long shape = 1469598103934665603L;

                foreach (DxfEntity entity in block)
                {
                    foreach (DxfTypedValue group in entity.Item.File.GroupsOf(entity.Item))
                    {
                        shape = (shape ^ group.TypeCode) * 1099511628211L;

                        foreach (char letter in group.Value ?? string.Empty)
                        {
                            shape = (shape ^ letter) * 1099511628211L;
                        }
                    }
                }

                return shape;
            }
        }

        /// <summary>Whether an entity is one written since the file was read, or made in code.</summary>
        private static bool Written(DxfEntity entity) => entity.Item.First < 0 || entity.Item.Piece != null;

        /// <summary>
        /// The places of the entities of a constrained block's anonymous block that stand other than what the values give
        /// them, solved as a set solves them, each that can be told as a change of its own added to <paramref name="found"/>;
        /// null where none does or the values are not solved.
        /// </summary>
        private static List<int> ConstrainedOtherwise(
            DxfBlockTableRecord dynamic,
            List<DxfEntity> drawn,
            Dictionary<string, double[]> before,
            Dictionary<string, object> users,
            List<OwnOffset> found
        )
        {
            // A block of its own: a solution places the points of the parameters it is solved on.
            Block block = Block.Of(dynamic);
            DxfBlockConstraints.Solution solution;

            try
            {
                solution = Solve(block, before, users, dynamic);
            }
            catch (NotSupportedException)
            {
                return null;
            }

            var sources = new List<DxfEntity>(dynamic);
            var copyOf = new Dictionary<string, DxfEntity>(StringComparer.OrdinalIgnoreCase);
            var expected = new List<DxfEntity>(sources.Count);

            foreach (DxfEntity source in sources)
            {
                DxfEntity copy = Copied(source);
                expected.Add(copy);
                copyOf[source.Handle] = copy;
            }

            solution?.Write(Own(dynamic), copyOf);
            Act(block, before, copyOf);
            var otherwise = new List<int>();

            for (int i = 0; i < sources.Count; i++)
            {
                if (
                    !(expected[i] is DxfDimension || expected[i] is DxfHatch || expected[i] is DxfAttributeDefinition)
                    && Differs(drawn[i], expected[i], out OwnOffset by)
                )
                {
                    otherwise.Add(i);

                    if (by != null)
                    {
                        by.Index = i;
                        found.Add(by);
                    }
                }
            }

            return otherwise.Count > 0 ? otherwise : null;
        }

        /// <summary>A loose copy of an entity of the definition, as the anonymous block's stands before the actions work.</summary>
        private static DxfEntity Copied(DxfEntity source)
        {
            var copy = source.Clone() as DxfEntity;
            (copy as DxfAttributeDefinition)?.Realign();
            return copy;
        }

        /// <summary>
        /// What the change does to a point an entity holds, as <see cref="ChangeDrawn"/> does it to the entity: the turn, scale and
        /// move of an entity its actions take whole.
        /// </summary>
        private static GeoTransform3 Changes(
            Block block,
            string handle,
            Dictionary<string, double[]> before,
            Dictionary<string, double[]> values
        )
        {
            GeoPoint3 At(double x, double y)
            {
                var point = new DxfDBPoint { Position = new GeoPoint3(x, y, 0.0) };
                ChangeDrawn(block, handle, before, values, point);
                return point.Position;
            }

            GeoPoint3 origin = At(0.0, 0.0);
            GeoVector3 x = origin.GetVectorTo(At(1.0, 0.0));
            GeoVector3 y = origin.GetVectorTo(At(0.0, 1.0));
            double size = x.Length;

            // Turned by the angle x went to and scaled alike along both, as every action but a flip takes a block's plane.
            return GeoTransform3
                .Translation(origin.ToVector())
                .Multiply(
                    GeoTransform3.RotationAxis(
                        new GeoPoint3(0.0, 0.0, 0.0),
                        new GeoVector3(0.0, 0.0, 1.0),
                        Math.Atan2(x.Y, x.X)
                    )
                )
                .Multiply(GeoTransform3.Scaling(new GeoPoint3(0.0, 0.0, 0.0), size))
                .Multiply(
                    x.X * y.Y - x.Y * y.X < 0.0
                        ? GeoTransform3.Mirror(
                            new GeoPlane3(new GeoPoint3(0.0, 0.0, 0.0), new GeoVector3(0.0, 1.0, 0.0))
                        )
                        : GeoTransform3.Identity
                );
        }

        /// <summary>Whether a flip of the block takes an entity.</summary>
        private static bool Flips(Block block, string handle) =>
            block.Actions.Exists(action => action.Kind == ActionKind.Flip && Holds(action, handle));

        /// <summary>Whether a polar stretch of an entity follows a parameter the change sets.</summary>
        private static bool PolarStretched(
            Block block,
            string handle,
            Dictionary<string, double[]> before,
            Dictionary<string, double[]> values
        ) =>
            block.Actions.Exists(action =>
                action.Kind == ActionKind.PolarStretch
                && Holds(action, handle)
                && !before[action.Parameter].SequenceEqual(values[action.Parameter])
            );

        /// <summary>
        /// Does to an entity drawn what the change does to it, as AutoCAD 2021 does: each action whose parameter is set moves,
        /// turns or scales it by no more than the parameter changed, in the order of the actions, from where it stands. A flip
        /// stays the last of them, so what is done to a flipped entity is done over the line: a circle flipped over y = x and
        /// then moved 35 up by the block's own reckoning goes 35 along x, and words kept readable turn from how they stand.
        /// </summary>
        private static void ChangeDrawn(
            Block block,
            string handle,
            Dictionary<string, double[]> before,
            Dictionary<string, double[]> values,
            DxfEntity entity
        )
        {
            var one = new Dictionary<string, DxfEntity>(StringComparer.OrdinalIgnoreCase) { [handle] = entity };
            var stretches = new List<BlockAction>();
            GeoTransform3 over = FlipsOf(block, handle, before);

            if (!over.TryGetInverse(out GeoTransform3 under, Tolerance.Default))
            {
                return;
            }

            foreach (BlockAction action in Ordered(block))
            {
                if (
                    action.Kind == ActionKind.Array
                    || action.Kind == ActionKind.PolarStretch
                    || action.Kind == ActionKind.Flip
                )
                {
                    continue;
                }

                if (action.Kind == ActionKind.Stretch)
                {
                    stretches.Add(action);
                    continue;
                }

                Stretch(block, stretches, values, one, before, over);
                stretches.Clear();

                // A move that follows its point goes by a flip of the point as well as by its value.
                if (
                    !Holds(action, handle)
                    || !action.FollowsFlip && before[action.Parameter].SequenceEqual(values[action.Parameter])
                )
                {
                    continue;
                }

                Param parameter = block.Parameters.Find(p => p.Id == action.Parameter);
                Dictionary<string, double[]> was = action.FollowsFlip
                    ? before
                    : new Dictionary<string, double[]>(values, StringComparer.Ordinal)
                    {
                        [action.Parameter] = before[action.Parameter],
                    };
                GeoTransform3 old = Transform(block, parameter, action, was) ?? GeoTransform3.Identity;
                GeoTransform3 fresh = Transform(block, parameter, action, values) ?? GeoTransform3.Identity;

                // About the base point of a linear measured from its middle, which goes with the value, AutoCAD 2021 scaled what
                // it had drawn by the change about where the point goes: a line at (50, 28) of a distance 140, set to 60 about
                // (20, 0), stands at (32.857, 12), where the block's own values give (26, 12).
                if (MovesPivot(action, parameter))
                {
                    double ratio = values[parameter.Id][0] / before[parameter.Id][0];
                    var about = GeoTransform3.Scaling(PivotNow(block, action, parameter, values, false), ratio);
                    entity.TransformBy(over.Multiply(about).Multiply(under));
                }
                // Scaled to nothing, what is drawn cannot be taken back.
                else if (old.TryGetInverse(out GeoTransform3 back, Tolerance.Default))
                {
                    entity.TransformBy(over.Multiply(fresh.Multiply(back)).Multiply(under));
                }
            }

            Stretch(block, stretches, values, one, before, over);

            if (
                block.Actions.Exists(flip =>
                    flip.Kind == ActionKind.Flip
                    && Holds(flip, handle)
                    && values[flip.Parameter][0] != before[flip.Parameter][0]
                )
            )
            {
                entity.TransformBy(FlipsOf(block, handle, values).Multiply(under));
            }
        }

        // What the flips that take an entity make of it, one after another, at the values given.
        private static GeoTransform3 FlipsOf(Block block, string handle, Dictionary<string, double[]> values)
        {
            GeoTransform3 all = GeoTransform3.Identity;

            foreach (BlockAction flip in block.Actions)
            {
                if (flip.Kind != ActionKind.Flip || !Holds(flip, handle))
                {
                    continue;
                }

                Param line = block.Parameters.Find(p => p.Id == flip.Parameter);

                if (Transform(block, line, flip, values) is GeoTransform3 mirror)
                {
                    all = mirror.Multiply(all);
                }
            }

            return all;
        }

        /// <summary>Whether every INSERT that places a block keeps the values the one given keeps.</summary>
        private static bool AllKeep(DxfBlockTableRecord anonymous, DxfBlockReference insert)
        {
            Dictionary<string, DxfXrecord> saved = DxfDynamicProperties.Saved(insert);

            foreach (DxfBlockReference other in anonymous.GetBlockReferences(true))
            {
                Dictionary<string, DxfXrecord> kept = DxfDynamicProperties.Saved(other);

                if (
                    kept.Count != saved.Count
                    || !saved.All(pair =>
                        kept.TryGetValue(pair.Key, out DxfXrecord record)
                        && record.Data.Count == pair.Value.Data.Count
                        && record
                            .Data.Zip(pair.Value.Data, (a, b) => a.TypeCode == b.TypeCode && a.Value == b.Value)
                            .All(same => same)
                    )
                )
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Whether a flip the values turn on takes an entity of the block.</summary>
        private static bool Flipped(Block block, string handle, Dictionary<string, double[]> values) =>
            block.Actions.Exists(action =>
                action.Kind == ActionKind.Flip && Holds(action, handle) && values[action.Parameter][0] == 1.0
            );

        /// <summary>
        /// Keeps that the block an INSERT now places was written drawn otherwise than its values give, so that the next set
        /// lays its change on it too.
        /// </summary>
        private static void KeepOwnState(DxfBlockReference insert, DxfBlockTableRecord dynamic, List<OwnOffset> offsets)
        {
            Dictionary<string, long> kept = insert.Item.File.BlocksLeftOtherwise;
            string handle = insert.BlockTableRecord.Handle;

            if (offsets.Count > 0)
            {
                kept[handle] = ShapeOf(dynamic);
            }
            else
            {
                kept.Remove(handle);
            }
        }

        private static NotSupportedException Unworked(DxfBlockReference insert, string why) =>
            new NotSupportedException(
                "The INSERT "
                    + insert.Handle
                    + " is drawn otherwise than its values give, and AutoCAD lays the change on what is drawn, which is not "
                    + "worked out here: "
                    + why
                    + "."
            );

        /// <summary>
        /// Whether an entity drawn stands other than the one expected, and by what: <paramref name="off"/> null where the two
        /// are not one shape moved, as far as they are told.
        /// </summary>
        private static bool Differs(DxfEntity drawn, DxfEntity expected, out OwnOffset off)
        {
            off = null;
            double near = Tolerance.Default.EqualPoint;

            switch (drawn)
            {
                case DxfLine line:
                    var other = (DxfLine)expected;
                    GeoVector3[] ends =
                    {
                        other.StartPoint.GetVectorTo(line.StartPoint),
                        other.EndPoint.GetVectorTo(line.EndPoint),
                    };
                    off = new OwnOffset { By = ends };
                    return ends[0].Length > near || ends[1].Length > near;

                case DxfCircle circle:
                    var round = (DxfCircle)expected;
                    var centre = new OwnOffset
                    {
                        By = new[] { round.Center.GetVectorTo(circle.Center) },
                        Radius = circle.Radius - round.Radius,
                    };
                    off = centre;
                    return centre.By[0].Length > near || Math.Abs(centre.Radius) > near;

                // An arc is told by its ends: the box of one nearly closed does not show how far it is turned.
                case DxfArc arc:
                    var bow = (DxfArc)expected;
                    GeoVector3 gone = bow.Center.GetVectorTo(arc.Center);
                    off = new OwnOffset { By = new[] { gone } };

                    if (
                        Math.Abs(arc.Radius - bow.Radius) > near
                        || (bow.StartPoint + gone).DistanceTo(arc.StartPoint) > near
                        || (bow.EndPoint + gone).DistanceTo(arc.EndPoint) > near
                    )
                    {
                        off = null;
                        return true;
                    }

                    return gone.Length > near;

                case DxfPolyline polyline:
                    var shape = (DxfPolyline)expected;

                    if (polyline.NumberOfVertices != shape.NumberOfVertices)
                    {
                        return true;
                    }

                    var vertices = new GeoVector3[polyline.NumberOfVertices];
                    bool differs = false;

                    for (int i = 0; i < vertices.Length; i++)
                    {
                        GeoPoint2 p = polyline.GetPoint2dAt(i);
                        GeoPoint2 q = shape.GetPoint2dAt(i);
                        vertices[i] = new GeoVector3(p.X - q.X, p.Y - q.Y, 0.0);
                        differs |= vertices[i].Length > near;

                        if (Math.Abs(polyline.GetBulgeAt(i) - shape.GetBulgeAt(i)) > 1E-6)
                        {
                            return true;
                        }
                    }

                    off = new OwnOffset { By = vertices };
                    return differs;

                // An attribute definition has no box: it is told by its point and its angle.
                case DxfAttributeDefinition definition:
                    var defined = (DxfAttributeDefinition)expected;
                    GeoVector3 away = defined.Position.GetVectorTo(definition.Position);
                    bool turnedFrom = Math.Abs(Math.IEEERemainder(definition.Rotation - defined.Rotation, Turn)) > 1E-6;
                    off = turnedFrom ? null : new OwnOffset { By = new[] { away } };
                    return turnedFrom || away.Length > near;

                default:
                    // Words turned are told by their angle: a box need not show it, and none does where no font measures them.
                    if (
                        Angle(drawn) is double angle
                        && Math.Abs(Math.IEEERemainder(angle - Angle(expected).Value, Turn)) > 1E-6
                    )
                    {
                        return true;
                    }

                    // Any other is told by its box: moved whole, or not the shape the values give.
                    GeoAabb3 a = drawn.GeometricExtents;
                    GeoAabb3 b = expected.GeometricExtents;
                    GeoVector3 low = b.Min.GetVectorTo(a.Min);
                    GeoVector3 high = b.Max.GetVectorTo(a.Max);

                    if (low.Length <= near && high.Length <= near)
                    {
                        return false;
                    }

                    if (new GeoVector3(high.X - low.X, high.Y - low.Y, high.Z - low.Z).Length <= near)
                    {
                        off = new OwnOffset { By = new[] { low } };
                    }

                    return true;
            }
        }

        /// <summary>
        /// Words standing where the expected ones turned about their point and moved would: null where they are not those.
        /// </summary>
        private static OwnOffset TurnedWords(DxfEntity drawn, DxfEntity expected)
        {
            if (!(Point(expected) is GeoPoint3 at))
            {
                return null;
            }

            GeoTransform3 turned = GeoTransform3
                .Translation(at.GetVectorTo(Point(drawn).Value))
                .Multiply(
                    GeoTransform3.RotationAxis(
                        at,
                        new GeoVector3(0.0, 0.0, 1.0),
                        Angle(drawn).Value - Angle(expected).Value
                    )
                );
            var tried = expected.Clone() as DxfEntity;
            tried.TransformBy(turned);
            return Differs(tried, drawn, out _) ? null : new OwnOffset { Turned = turned };
        }

        /// <summary>The point a TEXT or an MTEXT stands at; null of any other entity.</summary>
        private static GeoPoint3? Point(DxfEntity entity) =>
            entity is DxfDBText text ? text.Position
            : entity is DxfMText lines ? lines.Location
            : (GeoPoint3?)null;

        /// <summary>The angle the words of a TEXT or an MTEXT are turned to; null of any other entity.</summary>
        private static double? Angle(DxfEntity entity) =>
            entity is DxfDBText text ? text.Rotation
            : entity is DxfMText lines ? lines.Rotation
            : (double?)null;

        /// <summary>Lays on a copy what the entity it stands for differed by.</summary>
        private static void Keep(DxfEntity copy, OwnOffset off)
        {
            if (off.Turned != null)
            {
                copy.TransformBy(off.Turned);
                return;
            }

            switch (copy)
            {
                case DxfLine line:
                    line.StartPoint += off.By[0];
                    line.EndPoint += off.By[1];
                    break;

                case DxfCircle circle:
                    circle.Center += off.By[0];
                    circle.Radius += off.Radius;
                    break;

                case DxfPolyline polyline:
                    for (int i = 0; i < off.By.Length; i++)
                    {
                        GeoPoint2 p = polyline.GetPoint2dAt(i);
                        polyline.SetPointAt(i, new GeoPoint2(p.X + off.By[i].X, p.Y + off.By[i].Y));
                    }

                    break;

                default:
                    copy.TransformBy(GeoTransform3.Translation(off.By[0]));
                    break;
            }
        }
    }
}
