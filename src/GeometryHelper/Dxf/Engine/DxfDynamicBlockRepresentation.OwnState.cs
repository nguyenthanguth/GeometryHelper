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

        /// <summary>How an entity of an anonymous block differs from the one the values it was read with give.</summary>
        private sealed class OwnOffset
        {
            /// <summary>The index of the entity among the block's, and its copy's among the anonymous block's.</summary>
            internal int Index;

            /// <summary>One vector for an entity moved whole, one for each end of a line or vertex of a polyline else.</summary>
            internal GeoVector3[] By;

            /// <summary>How much greater the radius of a circle is.</summary>
            internal double Radius;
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
            Dictionary<string, double[]> values
        )
        {
            var found = new List<OwnOffset>();
            DxfBlockTableRecord anonymous = insert.AnonymousBlockTableRecord;

            // A block of constraints is solved from its entities as they are drawn: left to the solver. An INSERT that keeps no
            // values of its own, as a clone made without its dictionaries, says nothing the block could be told against. A base
            // point moved by its grip, and a flip or a stretch that moves it, are not told either.
            if (
                anonymous == null
                || block.Constraints != null
                || DxfDynamicProperties.Saved(insert).Count == 0
                || !Still(Anchor(block, before))
                || block.Parameters.Exists(parameter =>
                    parameter.ShiftOf(before[parameter.Id]) is double[] shift
                    && Array.Exists(shift, by => Math.Abs(by) > Tolerance.Default.EqualPoint)
                )
            )
            {
                return found;
            }

            var sources = new List<DxfEntity>(dynamic);
            var drawn = new List<DxfEntity>(anonymous);
            bool arrayed = block.Actions.Exists(action => action.Kind == ActionKind.Array);

            // A block that holds other entities than the definition, as one made before the definition was edited, is not
            // one the values can be told against. An array adds copies among them.
            if (!arrayed)
            {
                if (drawn.Count != sources.Count)
                {
                    return found;
                }

                for (int i = 0; i < sources.Count; i++)
                {
                    if (drawn[i].GetType() != sources[i].GetType())
                    {
                        return found;
                    }
                }
            }

            // Only a block as the file holds it is one AutoCAD can have left otherwise, or one written here with what it was
            // left by: another written since the file was read was drawn from values, or put under the INSERT by the caller,
            // and is drawn anew as it always was.
            if (
                !insert.Item.File.BlocksLeftOtherwise.Contains(anonymous.Handle)
                && drawn.Exists(entity => entity.Item.First < 0 || entity.Item.Piece != null)
            )
            {
                return found;
            }

            var copyOf = new Dictionary<string, DxfEntity>(StringComparer.OrdinalIgnoreCase);
            var expected = new List<DxfEntity>(sources.Count);

            foreach (DxfEntity source in sources)
            {
                DxfEntity copy = source.Clone() as DxfEntity;
                expected.Add(copy);
                copyOf[source.Handle] = copy;
            }

            Act(block, before, copyOf);

            // Asked only where something is drawn otherwise: a block other INSERTs place too, as AutoCAD's COPY leaves them,
            // is told where they all keep the same values; one of another's values is drawn from those, not from these.
            bool? told = null;
            bool Told() =>
                (told ?? (told = insert.Item.File.PlacedOnlyBy(anonymous, insert) || AllKeep(anonymous, insert))).Value;

            bool unmeasured = false;

            for (int i = 0; i < sources.Count; i++)
            {
                // An attribute definition is placed by its words anew, a dimension by its picture and a HATCH by what it
                // follows: none is told.
                if (expected[i] is DxfAttributeDefinition || expected[i] is DxfDimension || expected[i] is DxfHatch)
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

                if (arrayed)
                {
                    DxfEntity wanted = expected[i];

                    if (drawn.Exists(one => one.GetType() == wanted.GetType() && !Differs(one, wanted, out _)))
                    {
                        continue;
                    }

                    if (!Told())
                    {
                        return new List<OwnOffset>();
                    }

                    throw Unworked(insert, "the block has an array, whose copies follow what is drawn");
                }

                if (!Differs(drawn[i], expected[i], out OwnOffset off))
                {
                    continue;
                }

                if (!Told())
                {
                    return new List<OwnOffset>();
                }

                if (off == null)
                {
                    throw Unworked(insert, "its " + drawn[i].GetType().Name + " is not the shape the values give");
                }

                off.Index = i;
                found.Add(off);
            }

            if (found.Count == 0)
            {
                return found;
            }

            if (unmeasured)
            {
                throw Unworked(insert, "its flipped words are not measured by the drawing's fonts");
            }

            if (!Still(Anchor(block, values)))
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

            foreach (OwnOffset off in found)
            {
                LayOn(insert, block, sources[off.Index].Handle, before, values, off);
            }

            return found;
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
        private static void KeepOwnState(DxfBlockReference insert, List<OwnOffset> offsets)
        {
            HashSet<string> kept = insert.Item.File.BlocksLeftOtherwise;
            string handle = insert.BlockTableRecord.Handle;

            if (offsets.Count > 0)
            {
                kept.Add(handle);
            }
            else
            {
                kept.Remove(handle);
            }
        }

        /// <summary>Turns, mirrors or scales a difference as the change does the entity it is on.</summary>
        private static void LayOn(
            DxfBlockReference insert,
            Block block,
            string handle,
            Dictionary<string, double[]> before,
            Dictionary<string, double[]> values,
            OwnOffset off
        )
        {
            GeoTransform3 turned = null;
            int moved = 0;

            foreach (BlockAction action in block.Actions)
            {
                if (action.Kind == ActionKind.Array || !Holds(action, handle))
                {
                    continue;
                }

                Param parameter = block.Parameters.Find(p => p.Id == action.Parameter);
                double[] was = before[parameter.Id];
                double[] now = values[parameter.Id];
                bool changed = false;

                for (int k = 0; k < was.Length && k < now.Length; k++)
                {
                    changed |= was[k] != now[k];
                }

                if (!changed)
                {
                    continue;
                }

                if (action.Kind == ActionKind.Stretch || action.Kind == ActionKind.Move)
                {
                    moved++;
                    continue;
                }

                if (action.Kind == ActionKind.PolarStretch || turned != null)
                {
                    throw Unworked(insert, "two actions, or a polar stretch, change one of its entities");
                }

                GeoTransform3 old = Transform(block, parameter, action, before) ?? GeoTransform3.Identity;
                GeoTransform3 fresh = Transform(block, parameter, action, values) ?? GeoTransform3.Identity;

                if (!old.TryGetInverse(out GeoTransform3 back, Tolerance.Default))
                {
                    throw Unworked(insert, "a scale to nothing changes one of its entities");
                }

                turned = fresh.Multiply(back);
            }

            if (turned == null)
            {
                return;
            }

            if (moved > 0)
            {
                throw Unworked(insert, "a stretch or a move changes an entity a turn, a flip or a scale changes too");
            }

            for (int k = 0; k < off.By.Length; k++)
            {
                off.By[k] = turned.Transform(off.By[k]);
            }

            off.Radius *= turned.Transform(new GeoVector3(1.0, 0.0, 0.0)).Length;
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

        /// <summary>The angle the words of a TEXT or an MTEXT are turned to; null of any other entity.</summary>
        private static double? Angle(DxfEntity entity) =>
            entity is DxfDBText text ? text.Rotation
            : entity is DxfMText lines ? lines.Rotation
            : (double?)null;

        /// <summary>Lays on a copy what the entity it stands for differed by.</summary>
        private static void Keep(DxfEntity copy, OwnOffset off)
        {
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
