using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// Sets the value of a dynamic property of an INSERT as AutoCAD's <c>DynamicBlockReferenceProperty.Value</c> sets it, for a
    /// dynamic block of linear, XY, polar, point, rotation, flip, visibility and lookup parameters with the stretch, polar
    /// stretch, move, scale, rotate, flip, array and lookup actions the library writes, and the stretches and moves of a base grip, the moves
    /// carrying linear parameters and the attribute definitions in a stretch, a move, a scale and a rotate that AutoCAD's Block
    /// Editor writes: the value taken to its value set, the block worked out at the values of all its properties into an
    /// anonymous block of AutoCAD's (*U) the INSERT places, the INSERT's ATTRIBs changed as their ATTDEFs' places change, and the INSERT's representation data and
    /// cache (ACAD_ENHANCEDBLOCKDATA) written as AutoCAD 2021 wrote them when it set a value (plugins v17, v18), a history of
    /// grip edits the INSERT keeps given the value set after it and none made where it keeps none (plugin D26). A block
    /// properties table sets its row, its user parameters and the INSERT's attributes of its columns. A horizontal, a vertical
    /// or a radial constraint parameter AutoCAD's Block Editor wrote is set by solving the block's constraints
    /// (<see cref="DxfBlockConstraints"/>) before the actions work, as AutoCAD 2021 solved its samples (plugin D27).
    /// </summary>
    internal static partial class DxfDynamicBlockRepresentation
    {
        private const double Turn = 2.0 * Math.PI;

        // What the last bits of two angles as far from a third may differ by.
        private const double RoundOff = 1E-12;

        // The two numbers each record of AutoCAD's cache opens with, by the kind of its node (the same in every file seen).
        private static readonly string[] LinearKey = { "18597260", "25303744" };
        private static readonly string[] StretchKey = { "6895636", "9291323" };
        private static readonly string[] VisibilityKey = { "135625452", "184556386" };
        private static readonly string[] XYKey = { "2550941", "3467982" };
        private static readonly string[] PointKey = { "11324608", "15407465" };
        private static readonly string[] RotationKey = { "50242585", "68333042" };
        private static readonly string[] FlipKey = { "6887019", "9372877" };
        private static readonly string[] FlipGripKey = { "575085", "763560" };
        private static readonly string[] MoveKey = { "1553528", "2094574" };
        private static readonly string[] ScaleKey = { "2551693", "3435815" };
        private static readonly string[] RotateKey = { "4195796", "5656503" };
        private static readonly string[] LookupKey = { "18605567", "25317787" };
        private static readonly string[] PolarKey = { "11323277", "15401870" };
        private static readonly string[] PolarStretchKey = { "82519608", "111249311" };
        private static readonly string[] UserKey = { "6894073", "9375021" };
        private static readonly string[] HorizontalKey = { "105960582", "676247459" };
        private static readonly string[] VerticalKey = { "758938381", "1206874891" };
        private static readonly string[] RadialKey = { "517989848", "1481701003" };
        private static readonly string[] AlignedKey = { "82586766", "1667780381" };
        private static readonly string[] AngularKey = { "83505859", "1667804191" };
        private static readonly string[] DiametricKey = { "1080052318", "1063778050" };

        // A tolerance of nought: two transformations agree only to the bit.
        private static readonly Tolerance Exactly = new Tolerance(0.0, 0.0);

        /// <summary>
        /// Sets the value of a property of a node of the INSERT's dynamic block (its part: 0, else 1 for the y of a point or of
        /// an XY parameter), as <see cref="DxfDynamicBlockReferenceProperty.Value"/> says, and gives back the value read back.
        /// </summary>
        internal static object Set(DxfBlockReference insert, string node, int part, object value) =>
            Apply(insert, node, part, value, null, null);

        /// <summary>
        /// Moves the base point of the linear, XY or polar parameter a node of the INSERT's dynamic block is, as a grip of AutoCAD's
        /// moves it: by the vector given, in the coordinates of the file, the end point staying, and gives back the value the
        /// property of the node reads afterwards. A linear parameter's base point moves along its line alone.
        /// </summary>
        internal static object MoveBase(DxfBlockReference insert, string node, int part, GeoVector3 by) =>
            Apply(insert, node, part, 0.0, by, null);

        /// <summary>
        /// Drags the end grip of the polar parameter a node of the INSERT's dynamic block is to a point in the coordinates of the
        /// file, as AutoCAD's does: the distance and the angle from the base point taken to their value sets, and gives back the
        /// value the property of the node reads afterwards.
        /// </summary>
        internal static object MoveEnd(DxfBlockReference insert, string node, int part, GeoPoint3 to) =>
            Apply(insert, node, part, 0.0, null, to);

        /// <summary>
        /// Drags a corner of the XY parameter a node of the INSERT's dynamic block is, other than its end corner, to a point in
        /// the coordinates of the file, as AutoCAD's grip of it does: the corner takes the distance of one axis from the end
        /// point (the corner of base x and end y takes the distance along y; the corner of end x and base y, the one along x)
        /// and moves the base point along the other, and gives back the value the property of the node reads afterwards.
        /// </summary>
        internal static object MoveCorner(
            DxfBlockReference insert,
            string node,
            int part,
            GeoPoint3 to,
            bool takesXFromEnd
        ) => Apply(insert, node, part, 0.0, null, to, takesXFromEnd ? 3 : 2);

        /// <summary>
        /// Sets the Origin of the linear, XY or polar parameter a node of the INSERT's dynamic block is, as AutoCAD's property
        /// does: the point given is a point of the file's coordinates, worked into the block's, and the base point and the end
        /// point move together by what takes the base point there, the distances kept; gives back the Origin the property reads
        /// afterwards.
        /// </summary>
        internal static object MoveOrigin(DxfBlockReference insert, string node, int part, object value)
        {
            if (value == null)
            {
                throw new ArgumentNullException(nameof(value));
            }

            if (!(value is GeoPoint3 point))
            {
                throw new ArgumentException(
                    "The Origin of a parameter is set to a point, a GeoPoint3; a "
                        + value.GetType().Name
                        + " is not one.",
                    nameof(value)
                );
            }

            Guard.Argument(
                Guard.IsFinite(point.X) && Guard.IsFinite(point.Y) && Guard.IsFinite(point.Z),
                nameof(value),
                "A coordinate of the point is not a finite number."
            );
            return Apply(insert, node, part, point, null, null);
        }

        private static object Apply(
            DxfBlockReference insert,
            string node,
            int part,
            object value,
            GeoVector3? by,
            GeoPoint3? to,
            int corner = 0
        )
        {
            if (value == null)
            {
                throw new ArgumentNullException(nameof(value));
            }

            if (!insert.IsResident || insert.IsErased || insert.Item.File.Database == null)
            {
                throw new InvalidOperationException(
                    "The INSERT of "
                        + insert.Name
                        + " is in no drawing, or is erased, and its dynamic properties are not set."
                );
            }

            DxfBlockTableRecord dynamic = insert.DynamicBlockTableRecord;

            if (!dynamic.IsDynamicBlock)
            {
                throw new InvalidOperationException("The INSERT " + insert.Handle + " places no dynamic block.");
            }

            // AutoCAD 2021 does not take an INSERT scaled unlike along its axes as a dynamic block's, and yet sets its
            // properties, a distance by the largest factor; a grip or an Origin of one is not worked out.
            bool unlike = !insert.IsDynamicBlock;

            if (unlike && (by.HasValue || to.HasValue || value is GeoPoint3))
            {
                throw new NotSupportedException(
                    "The INSERT "
                        + insert.Handle
                        + " is scaled unlike along its axes, and a grip or an Origin of such an INSERT is not worked out."
                );
            }

            Block block = Block.Of(dynamic);
            GeoVector3 factors = insert.ScaleFactors;
            double scale = Math.Max(Math.Abs(factors.X), Math.Max(Math.Abs(factors.Y), Math.Abs(factors.Z)));
            var values = new Dictionary<string, double[]>(StringComparer.Ordinal);
            var labels = new Dictionary<string, string>(StringComparer.Ordinal);
            var users = new Dictionary<string, object>(StringComparer.Ordinal);
            string state = ReadNow(insert, dynamic, block, scale, values, labels, users);

            if ((by.HasValue || to.HasValue || value is GeoPoint3) && !Still(Anchor(block, values)))
            {
                throw new NotSupportedException(
                    "A flip or a stretch of the block "
                        + dynamic.Name
                        + " has moved its base point, and a grip or an Origin of such an INSERT is not worked out: set it back first."
                );
            }

            ReadShifts(insert, dynamic, block, values);
            var walks = new Dictionary<string, Walked>(StringComparer.Ordinal);
            Trails(insert, dynamic, block, scale, values, values, walks);

            var before = new Dictionary<string, double[]>(StringComparer.Ordinal);

            foreach (KeyValuePair<string, double[]> now in values)
            {
                before.Add(now.Key, (double[])now.Value.Clone());
            }

            string shownBefore = state;
            var usersBefore = new Dictionary<string, object>(users, StringComparer.Ordinal);
            Param asked = block.Parameters.Find(p => p.Id == node);
            Looked lookup = block.Lookups.Find(l => l.Id == node);
            User given = block.Users.Find(u => u.Id == node);
            bool row = block.Sheet != null && block.Sheet.Id == node;
            var texts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            // A table to match takes a parameter, a user parameter or the visibility state set to a row, as Sheet.Match says; a
            // lookup set is not worked out so.
            bool matched = block.Sheet != null && block.Sheet.MustMatch && !row;

            if (matched && lookup != null)
            {
                throw new NotSupportedException(
                    "The block "
                        + dynamic.Name
                        + " has a block properties table its properties must match: the library sets its row, the parameters of its columns and its visibility state, not a lookup of it, whose working the library was not shown."
                );
            }

            // What is given where a flip mirrors the parameter is taken back to the block's unflipped shape, which is worked.
            GeoTransform3 flip = asked == null ? null : Mirrors(block, values, asked.Id);

            if (
                flip != null
                && flip.TryGetInverse(out GeoTransform3 unflip, Tolerance.Default)
                && insert.BlockTransform.TryGetInverse(out GeoTransform3 local, Tolerance.Default)
            )
            {
                GeoTransform3 back = insert.BlockTransform.Multiply(unflip).Multiply(local);

                if (by.HasValue)
                {
                    by = back.Transform(by.Value);
                }

                if (to.HasValue)
                {
                    to = back.Transform(to.Value);
                }

                if (value is GeoPoint3 asGiven)
                {
                    value = back.Transform(asGiven);
                }
            }

            if (by.HasValue)
            {
                ShiftBase(insert, block, asked, values, by.Value);
            }
            else if (to.HasValue && corner != 0)
            {
                DragCorner(insert, block, asked, values, to.Value, corner);
            }
            else if (to.HasValue)
            {
                DragEnd(insert, asked, values, to.Value);
            }
            else if (value is GeoPoint3 origin)
            {
                Slide(insert, block, asked, values, origin);
            }
            else if (row)
            {
                long index = Whole(value);

                if (index < 0 || index >= block.Sheet.Count)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        "A block properties table is set to the index of one of its rows, from 0 up to "
                            + (block.Sheet.Count - 1).ToString(CultureInfo.InvariantCulture)
                            + ", as AutoCAD 2021 refused any other (eInvalidInput)."
                    );
                }

                block.Sheet.Choose((int)index, values, users, texts, block.Visibility, ref state);
            }
            else if (given != null)
            {
                users[node] = given.IsText
                    ? value as string
                        ?? throw new ArgumentException(
                            "A user parameter of text is set by a string; a " + value.GetType().Name + " is not one.",
                            nameof(value)
                        )
                    : (object)(Number(value) / DxfDynamicProperties.UserFactor(given.Type, scale));
            }
            else if (lookup != null)
            {
                string label =
                    value as string
                    ?? throw new ArgumentException(
                        "A lookup property is set by the label of a row, a string; a "
                            + value.GetType().Name
                            + " is not one.",
                        nameof(value)
                    );
                lookup.Choose(label, values, labels, ref state, dynamic.Name);
            }
            else if (asked is Linear linear)
            {
                double distance = Number(value);

                // AutoCAD 2021 refused a distance below nought (eInvalidInput), whatever the value set.
                if (distance < 0.0)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        "A distance of a linear parameter is not below nought."
                    );
                }

                double taken = linear.Take(distance, scale);

                // AutoCAD 2021 takes nought; what a scale then draws hangs on the values before, which is not worked out.
                bool nought =
                    taken >= 0.0
                    && taken / scale <= Tolerance.Default.EqualPoint
                    && !block.Actions.Exists(a => a.Kind == ActionKind.Scale && a.Parameter == node);

                if (nought)
                {
                    taken = 0.0;
                }

                if (!nought && !(taken / scale > Tolerance.Default.EqualPoint))
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        "A distance of a linear parameter is above the point tolerance once taken to its value set."
                    );
                }

                // At nought the way a flip had turned what the actions work on is lost: AutoCAD 2021 then grew a flipped array
                // and its stretched line the other way.
                if (
                    !nought
                    && values[node][0] <= Tolerance.Default.EqualPoint
                    && block.Actions.Exists(a => a.Parameter == node && Mirrors(block, values, a.Id) != null)
                )
                {
                    throw new NotSupportedException(
                        "The parameter of the block "
                            + dynamic.Name
                            + " stands at nought with what its actions work on flipped: AutoCAD 2021 grows it the other way from there, which the library does not work out; flip it back first."
                    );
                }

                values[node][0] = taken / scale;
            }
            else if (asked is Planar planar)
            {
                // AutoCAD 2021 left an XY distance as it was at a value below nought; one that was nought it set by a value
                // below nought alone, taken without its sign.
                double wanted = values[node][part] > Tolerance.Default.EqualPoint ? Number(value) : -Number(value);

                if (wanted >= 0.0)
                {
                    double distance = planar.Take(part, wanted, scale);
                    bool nought = distance >= 0.0 && distance / scale <= Tolerance.Default.EqualPoint;
                    values[node][part] = nought ? 0.0 : distance / scale;
                }
            }
            else if (asked is Polar polar)
            {
                if (part == 0)
                {
                    double wanted = Number(value);

                    // AutoCAD 2021 left a polar parameter as it was at a distance of nought, and turned it by half a turn at one
                    // below nought, taking the distance without its sign.
                    if (Math.Abs(wanted) / scale > Tolerance.Default.EqualPoint)
                    {
                        double distance = polar.Take(0, Math.Abs(wanted), scale);

                        if (!(distance / scale > Tolerance.Default.EqualPoint))
                        {
                            throw new ArgumentOutOfRangeException(
                                nameof(value),
                                value,
                                "A distance of a polar parameter is above the point tolerance once taken to its value set."
                            );
                        }

                        values[node][0] = distance / scale;

                        if (wanted < 0.0)
                        {
                            values[node][1] = polar.Take(1, Normal(values[node][1] + Math.PI), scale);
                        }
                    }
                }
                else
                {
                    values[node][1] = polar.Take(1, Normal(Number(value)), scale);
                }
            }
            else if (asked is Dimensional { Angular: true } angular)
            {
                values[node][0] = angular.TakeAngle(Number(value), dynamic.Name);
            }
            else if (asked is Dimensional dimensional)
            {
                double wanted = Number(value);

                // AutoCAD 2021 takes a distance below nought without a word and leaves the parameter as it was, whatever its
                // value set lists.
                if (wanted >= 0.0)
                {
                    double distance = dimensional.Take(wanted, scale);
                    bool nought = distance >= 0.0 && distance / scale <= Tolerance.Default.EqualPoint;

                    // It takes nought too; a circle of no radius is no circle, and is refused.
                    if (nought ? dimensional.Round : !(distance / scale > Tolerance.Default.EqualPoint))
                    {
                        throw new ArgumentOutOfRangeException(
                            nameof(value),
                            value,
                            "A distance of a constraint parameter is above the point tolerance once taken to its value set; a radius or a diameter is above nought."
                        );
                    }

                    values[node][0] = nought ? 0.0 : distance / scale;
                }
            }
            else if (asked is Spot)
            {
                // The position is given where a flip holding the parameter shows it, about the base point where the flips have
                // it: the door of a real drawing, flipped, read its point 0 at its base point, not the 15 the flip had
                // taken both.
                GeoVector3 about =
                    Mirrors(block, values, node) == null ? new GeoVector3(0.0, 0.0, 0.0) : Anchor(block, values);
                Show(block, values, asked, about);
                values[node][part] = Number(value) / scale;
                Unshow(block, values, asked, about);
            }
            else if (asked is Turning turning)
            {
                values[node][0] = turning.Take(Normal(Number(value)));
            }
            else if (asked is Mirror)
            {
                values[node][0] = Flag(value);
            }
            else if (block.Visibility != null && block.Visibility.Id == node)
            {
                string named =
                    value as string
                    ?? throw new ArgumentException(
                        "A visibility state is set by its name, a string; a " + value.GetType().Name + " is not one.",
                        nameof(value)
                    );
                State found = block.Visibility.States.Find(s =>
                    string.Equals(s.Name, named.Trim(), StringComparison.OrdinalIgnoreCase)
                );
                state = found?.Name
                    ?? throw new ArgumentException(
                        "The visibility parameter " + block.Visibility.Name + " has no state named " + named + ".",
                        nameof(value)
                    );
            }
            else
            {
                throw new NotSupportedException("The property's parameter is not one the library works out.");
            }

            if (matched)
            {
                double raw = asked is Polar && part == 1 ? Number(value) : 0.0;
                block.Sheet.Match(asked, node, part, raw, values, users, block, ref state);
            }

            // A property set runs the tables a chained lookup joins, a grip or a row only where it changes a value.
            bool asProperty = !by.HasValue && !to.HasValue && !(value is GeoPoint3) && !row;
            Chain(
                block,
                asProperty ? node : null,
                lookup,
                before,
                values,
                labels,
                shownBefore,
                ref state,
                dynamic.Name
            );

            // A property set leaving no row of the table matched gives each column of another parameter its value of no match, as
            // AutoCAD 2021 read Spaces Custom once Width was set off the rows of its Parking sample (plugin D26); a user parameter
            // set keeps the value given. A constraint parameter of no column leaves them, as AutoCAD 2021 kept Size 1 of its Hex
            // Head Bolt sample at Length 80, and read Size Custom at DIA 12, DIA a column (plugin D27).
            if (
                block.Sheet != null
                && !row
                && !matched
                && !((given != null || asked is Dimensional) && !block.Sheet.Holds(node))
            )
            {
                block.Sheet.Unmatch(values, users, node, ref state);
            }

            Push(block, before, values, dynamic.Name, value);
            block.Clashes(before, dynamic.Name);
            block.Stands(values, dynamic.Name);
            block.KeepsLines(before, values, dynamic.Name);
            block.KeepsTurns(before, values, dynamic.Name);
            block.KeepsPivots(values, dynamic);
            GeoVector3 whole = MoveInsert(block, before, values, asked?.Id);

            // Each lookup shows the label of the first row of the values now, or its label of no match, the lookup set too, as
            // AutoCAD 2021 read Small after setting Twin, a row of Small's values further down, and South after setting Down, a
            // row of -pi / 2 (plugin D25b); a lookup set of a table of no input keeps its row, and so does a lookup an action is
            // tied to by the graph, whatever is set (check df4).
            foreach (Looked other in block.Lookups)
            {
                if (
                    !other.KeepsLabel
                    && other.Chained.Count == 0
                    && (lookup == null || other.Table != lookup.Table || other.Table.HasInputs)
                )
                {
                    labels[other.Id] = other.Table.Label(other.Id, values, state);
                }
            }

            Trails(insert, dynamic, block, scale, before, values, walks);

            List<KeyValuePair<DxfAttributeReference, GeoTransform3>> follow = Followed(
                insert,
                dynamic,
                block,
                before,
                values
            );

            if (unlike && follow.Exists(attribute => !KeepsShape(attribute.Value)))
            {
                throw new NotSupportedException(
                    "The INSERT "
                        + insert.Handle
                        + " is scaled unlike along its axes, and the turn this would give its ATTRIBs would skew them: not worked out."
                );
            }

            Work(block, values, users);

            KeepsShown(dynamic, block, state, shownBefore);

            // What is set, a row's and a label's parameters in the order of its columns.
            var set = new List<string>();

            if (asked != null)
            {
                set.Add(asked.Id);
            }

            if (lookup != null)
            {
                set.AddRange(lookup.Table.Inputs);
            }
            else if (block.Sheet != null)
            {
                set.AddRange(block.Sheet.Nodes);
            }

            DxfBlockConstraints.Solution solution = Solve(
                block,
                values,
                users,
                dynamic,
                set,
                StandsAt(insert, dynamic, block)
            );

            // Where the values now put the base point, the flips as they were: the INSERT moves by what the flips set take it
            // from there (see Anchor), and what the values alone move stays about the INSERT.
            // A base point a stretch moves takes the INSERT with it too, as AutoCAD 2021 moved that of a stair down by half what
            // its width grew, its block drawn about the point; the way the flips before have it (check dyn2).
            GeoVector3 carriedBase = BaseShift(block, values) - BaseShift(block, before);
            GeoTransform3 flipped = block.BasePointId == null ? null : Mirrors(block, before, block.BasePointId);
            GeoVector3 moved = insert.BlockTransform.Transform(
                Anchor(block, values)
                    - Standing(block, before, values)
                    + (flipped?.Transform(carriedBase) ?? carriedBase)
            );
            List<OwnOffset> own = OwnState(insert, dynamic, block, before, values, usersBefore);
            Write(insert, dynamic, block, values, state, labels, users, solution, false, node, own);
            KeepOwnState(insert, dynamic, own);

            if (block.Visibility != null && !string.Equals(state, shownBefore, StringComparison.Ordinal))
            {
                ShowAttributes(insert, dynamic, block, state);
            }

            foreach (KeyValuePair<DxfAttributeReference, GeoTransform3> attribute in follow)
            {
                attribute.Key.TransformBy(attribute.Value);
            }

            // A move of the whole block moves the INSERT, its ATTRIBs with it.
            if (!Still(whole))
            {
                insert.Position += insert.BlockTransform.Transform(whole);
            }

            // The ATTRIBs stay where they were in the drawing but for what the actions took them, as AutoCAD 2021 left those of a
            // door flipped and then widened, locked in the block or not (check df4): the position set takes them along.
            if (!Still(moved))
            {
                insert.Position += moved;

                foreach (DxfAttributeReference attribute in insert.AttributeCollection)
                {
                    attribute.TransformBy(GeoTransform3.Translation(moved.Negate()));
                }
            }

            // A row sets the attribute of each attribute definition of a column to its text, as AutoCAD 2021 gave MARK P200.
            foreach (DxfAttributeReference attribute in insert.AttributeCollection)
            {
                if (texts.TryGetValue(attribute.Tag ?? string.Empty, out string text))
                {
                    attribute.TextString = text;
                }
            }

            foreach (DxfDynamicBlockReferenceProperty property in DxfDynamicProperties.Of(insert, dynamic))
            {
                if (property.Node == node && property.Part == part)
                {
                    if (by.HasValue || to.HasValue || value is GeoPoint3)
                    {
                        // A grip dragged leaves how far it went this time: the move of the base point or of the end point from
                        // where it stood before, in the block's coordinates, under the node of the grip (plugin GhDy3a, and GhDb4a
                        // for the base grip of a linear and an XY parameter). The Origin set leaves its point instead.
                        if (value is GeoPoint3)
                        {
                            Remember(insert, block, property.Node, property.PropertyName, KeptValue(property.Value));
                        }
                        else
                        {
                            GeoVector3 gone;

                            if (by.HasValue)
                            {
                                double[] after = asked.ShiftOf(values[node]);
                                double[] was = asked.ShiftOf(before[node]);
                                gone = new GeoVector3(
                                    (after == null ? 0.0 : after[0]) - (was == null ? 0.0 : was[0]),
                                    (after == null ? 0.0 : after[1]) - (was == null ? 0.0 : was[1]),
                                    (after == null ? 0.0 : after[2]) - (was == null ? 0.0 : was[2])
                                );
                            }
                            else if (corner != 0)
                            {
                                // The corner of base x and end y, or of end x and base y: the grip stands at the point the two give.
                                GeoPoint3 cornerBefore = CornerOf(asked, before[node], corner);
                                gone = cornerBefore.GetVectorTo(CornerOf(asked, values[node], corner));
                            }
                            else
                            {
                                gone = asked.EndOf(before[node]).GetVectorTo(asked.EndOf(values[node]));
                            }

                            string grip =
                                by.HasValue ? asked.BaseGrip
                                : corner != 0 ? asked.CornerGrips[corner - 2]
                                : asked.EndGrip;

                            if (grip != null)
                            {
                                Remember(
                                    insert,
                                    block,
                                    grip,
                                    "GRIPLOC",
                                    new[]
                                    {
                                        new DxfTypedValue(11, Real(gone.X)),
                                        new DxfTypedValue(21, Real(gone.Y)),
                                        new DxfTypedValue(31, Real(gone.Z)),
                                    }
                                );
                            }
                        }
                    }
                    else
                    {
                        // A distance is kept in the block's own units, as AutoCAD 2021 kept Width 150 of Width 300 on an INSERT scaled by 2
                        // (plugin GhDb4a).
                        object kept =
                            property.Value is double length
                            && property.UnitsType == DxfDynamicBlockReferencePropertyUnitsType.Distance
                                ? length / scale
                                : property.Value;
                        Remember(insert, block, property.Node, property.PropertyName, KeptValue(kept));
                    }

                    return property.Value;
                }
            }

            return value;
        }

        /// <summary>
        /// Refuses a set that leaves the visibility state as it was where the block is drawn with other entities shown than
        /// the state shows: AutoCAD 2021 applies a state only where its graph reaches it, and drew the block's own.
        /// </summary>
        private static void KeepsShown(DxfBlockTableRecord dynamic, Block block, string state, string before)
        {
            if (
                block.Visibility == null
                || block.Clashing.Count == 0
                || !string.Equals(state, before, StringComparison.Ordinal)
            )
            {
                return;
            }

            State shown = block.Visibility.States.Find(s => s.Name == state) ?? block.Visibility.States[0];

            foreach (DxfEntity entity in dynamic)
            {
                if (
                    block.Visibility.Governed.Contains(entity.Handle)
                    && entity.Visible
                        != (shown.Shown.Contains(entity.Handle) && !DxfBlockVisibility.IsConstruction(entity))
                )
                {
                    throw new NotSupportedException(
                        "The block "
                            + dynamic.Name
                            + " is drawn with other entities shown than its visibility state shows, and AutoCAD 2021 applies the state only where its graph reaches it: the library does not work it out. Set the visibility state."
                    );
                }
            }
        }

        /// <summary>
        /// Shows and hides the INSERT's ATTRIBs as a visibility state does: those whose ATTDEF of the dynamic block the
        /// parameter governs and holds locked, as AutoCAD 2021 did; one not locked it left as it was.
        /// </summary>
        private static void ShowAttributes(
            DxfBlockReference insert,
            DxfBlockTableRecord dynamic,
            Block block,
            string state
        )
        {
            State shown = block.Visibility.States.Find(s => s.Name == state) ?? block.Visibility.States[0];

            foreach (DxfAttributeDefinition definition in dynamic.OfType<DxfAttributeDefinition>())
            {
                if (!definition.LockPositionInBlock || !block.Visibility.Governed.Contains(definition.Handle))
                {
                    continue;
                }

                foreach (DxfAttributeReference attribute in insert.AttributeCollection)
                {
                    if (string.Equals(attribute.Tag, definition.Tag, StringComparison.OrdinalIgnoreCase))
                    {
                        attribute.Visible = shown.Shown.Contains(definition.Handle);
                    }
                }
            }
        }

        /// <summary>
        /// The move the values set give the INSERT where a move carries the base point (<see cref="Block.MoveWhole"/>), in the
        /// block's coordinates, their parameters given back the values they had: about the base point nothing has moved.
        /// </summary>
        private static GeoVector3 MoveInsert(
            Block block,
            Dictionary<string, double[]> before,
            Dictionary<string, double[]> values,
            string asked
        )
        {
            var moved = new GeoVector3(0.0, 0.0, 0.0);

            foreach (BlockAction action in block.Actions)
            {
                // A point a stretch pushed moves nothing of its own, as it does not chain (check df4b).
                if (
                    action.MovesInsert
                    && (
                        action.Parameter == asked
                        || !block.Actions.Exists(a => a.Pushed.Exists(p => p.Id == action.Parameter))
                    )
                )
                {
                    double[] was = Change(block, action, before);
                    double[] now = Change(block, action, values);

                    // The INSERT goes the way the move is drawn: mirrored by the flips that hold its parameter. A flip set
                    // afterwards mirrors the base point where it stands then, so the order of the two does not tell.
                    moved += OrIdentity(Mirrors(block, before, action.Parameter))
                        .Transform(new GeoVector3(now[0] - was[0], now[1] - was[1], 0.0));
                    values[action.Parameter] = (double[])before[action.Parameter].Clone();
                }
            }

            return moved;
        }

        /// <summary>
        /// Takes to the other parameters what the values set do to them (see <see cref="Block.HoldPoints"/>): the parameters of
        /// a tie read the change of the one set, and a parameter whose one point a stretch holds goes by what the stretch moves
        /// it more than before.
        /// </summary>
        private static void Push(
            Block block,
            Dictionary<string, double[]> before,
            Dictionary<string, double[]> values,
            string name,
            object value
        )
        {
            double slack = Tolerance.Default.EqualPoint;

            foreach (List<Param> tie in block.Ties)
            {
                if (tie.Exists(p => p.ShiftOf(values[p.Id]) != null))
                {
                    throw Block.TieMoved(name);
                }

                List<Param> set = tie.FindAll(p => values[p.Id][0] != before[p.Id][0]);

                if (set.Count == 0)
                {
                    continue;
                }

                double change = values[set[0].Id][0] - set[0].Own[0];

                if (set.Exists(p => Math.Abs(values[p.Id][0] - p.Own[0] - change) > slack))
                {
                    throw new NotSupportedException(
                        "A row of the block "
                            + name
                            + " sets parameters tied to one value apart, which the library does not work out."
                    );
                }

                foreach (Param member in tie)
                {
                    if (!(member.Own[0] + change > slack))
                    {
                        throw new ArgumentOutOfRangeException(
                            nameof(value),
                            value,
                            "A distance of a parameter tied to the one set would not be above the point tolerance."
                        );
                    }

                    values[member.Id][0] = member.Own[0] + change;
                }
            }

            foreach (BlockAction stretch in block.Actions)
            {
                foreach (Param point in stretch.Based)
                {
                    double[] was = Change(block, stretch, before);
                    double[] now = Change(block, stretch, values);
                    double dx = now[0] - was[0],
                        dy = now[1] - was[1];
                    var linear = (Linear)point;

                    if (Math.Abs(dx * linear.UnitY - dy * linear.UnitX) > slack)
                    {
                        throw Block.OffLine(name);
                    }

                    double distance = values[point.Id][0] - (dx * linear.UnitX + dy * linear.UnitY);

                    if (!(distance > slack))
                    {
                        throw new ArgumentOutOfRangeException(
                            nameof(value),
                            value,
                            "A distance of a parameter whose base point the stretch moves would not be above the point tolerance."
                        );
                    }

                    values[point.Id][0] = distance;
                    values[point.Id][point.Own.Length] += dx;
                    values[point.Id][point.Own.Length + 1] += dy;
                }
            }

            foreach (BlockAction stretch in block.Pushers)
            {
                foreach (Param point in stretch.Pushed)
                {
                    if (block.Tied(stretch, point))
                    {
                        continue;
                    }

                    double[] was = Change(block, stretch, before);
                    double[] now = Change(block, stretch, values);
                    double dx = now[0] - was[0],
                        dy = now[1] - was[1];

                    if (point is Spot)
                    {
                        values[point.Id][0] += dx;
                        values[point.Id][1] += dy;
                        continue;
                    }

                    GeoVector3 along = point.Base.GetVectorTo(point.End);

                    if (Math.Abs(dx * along.Y - dy * along.X) > slack * along.Length)
                    {
                        throw Block.OffLine(name);
                    }

                    if (point is Linear linear)
                    {
                        double distance = values[point.Id][0] + dx * linear.UnitX + dy * linear.UnitY;

                        if (!(distance > slack))
                        {
                            throw new ArgumentOutOfRangeException(
                                nameof(value),
                                value,
                                "A distance of a parameter whose end point the stretch moves would not be above the point tolerance."
                            );
                        }

                        values[point.Id][0] = distance;
                    }
                }
            }
        }

        // What a grip does to a polar parameter measured from its middle was not measured: AutoCAD 2021's console gives no
        // grip of a dynamic block to move.
        private static void UndraggedPolar(Param parameter)
        {
            if (parameter is Polar { Middle: true })
            {
                throw new NotSupportedException(
                    "The grips and the Origin of a polar parameter measured from its middle are not ones the library moves."
                );
            }
        }

        /// <summary>
        /// Drags the end grip of a polar parameter to a point in the coordinates of the file, as a grip of AutoCAD's does: the
        /// point worked into the block's coordinates, the distance and the angle from the base point (where the INSERT keeps
        /// it) taken to their value sets, as AutoCAD 2021 took them (plugin GhDy3a); of a linear parameter the distance along
        /// its line, of an XY parameter each distance along its axis, each taken to its value set.
        /// </summary>
        private static void DragEnd(
            DxfBlockReference insert,
            Param parameter,
            Dictionary<string, double[]> values,
            GeoPoint3 to
        )
        {
            UndraggedPolar(parameter);

            if (parameter is Linear { Middle: true })
            {
                throw new NotSupportedException(
                    "The grips of a linear parameter whose distance is measured from its middle are not ones the library moves."
                );
            }

            if (
                !(parameter is Polar)
                && !(parameter is Linear)
                && !(parameter is Planar)
                && !(parameter is Spot)
                && !(parameter is Turning)
            )
            {
                throw new ArgumentException(
                    "The property is not a distance, an angle or a position of a linear, an XY, a polar, a rotation or a point parameter, whose end grip is dragged.",
                    nameof(to)
                );
            }

            if (!insert.BlockTransform.TryGetInverse(out GeoTransform3 inverse, Tolerance.Default))
            {
                throw new InvalidOperationException(
                    "The block reference cannot be worked back to its block's coordinates."
                );
            }

            GeoVector3 factors = insert.ScaleFactors;
            double scale = Math.Max(Math.Abs(factors.X), Math.Max(Math.Abs(factors.Y), Math.Abs(factors.Z)));
            GeoPoint3 local = inverse.Transform(to);
            double[] now = values[parameter.Id];
            double slack = Tolerance.Default.EqualPoint;
            GeoPoint3 from = parameter.BaseOf(now);

            if (parameter is Linear linear)
            {
                // The distance from the base point along the line, as the end grip of AutoCAD's linear parameter takes it.
                double along = (local.X - from.X) * linear.UnitX + (local.Y - from.Y) * linear.UnitY;

                if (!(along > slack))
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(to),
                        to,
                        "The distance of a linear parameter is above the point tolerance once its end point is moved."
                    );
                }

                along = linear.Take(along * scale, scale) / scale;

                if (!(along > slack))
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(to),
                        to,
                        "The distance of a linear parameter is above the point tolerance once taken to its value set."
                    );
                }

                now[0] = along;
                return;
            }

            if (parameter is Planar planar)
            {
                for (int axis = 0; axis < 2; axis++)
                {
                    double distance = Math.Abs(axis == 0 ? local.X - from.X : local.Y - from.Y);

                    if (!(distance > slack))
                    {
                        throw new ArgumentOutOfRangeException(
                            nameof(to),
                            to,
                            "A distance of an XY parameter is above the point tolerance once its end point is moved."
                        );
                    }

                    distance = planar.Take(axis, distance * scale, scale) / scale;

                    if (!(distance > slack))
                    {
                        throw new ArgumentOutOfRangeException(
                            nameof(to),
                            to,
                            "A distance of an XY parameter is above the point tolerance once taken to its value set."
                        );
                    }

                    now[axis] = distance;
                }

                return;
            }

            if (parameter is Spot)
            {
                // The position goes to the point, in the block's own units.
                now[0] = local.X;
                now[1] = local.Y;
                return;
            }

            if (parameter is Turning turning)
            {
                double turnX = local.X - from.X,
                    turnY = local.Y - from.Y;

                if (!(Math.Sqrt(turnX * turnX + turnY * turnY) > slack))
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(to),
                        to,
                        "The point of a rotation parameter's end grip is above the point tolerance from its base point."
                    );
                }

                now[0] = turning.Take(turning.AngleOf(turnX, turnY));
                return;
            }

            var polar = (Polar)parameter;
            double dx = local.X - from.X,
                dy = local.Y - from.Y;
            double length = Math.Sqrt(dx * dx + dy * dy);

            if (!(length > slack))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(to),
                    to,
                    "The distance of a polar parameter is above the point tolerance once its end point is moved."
                );
            }

            length = polar.Take(0, length * scale, scale) / scale;

            if (!(length > slack))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(to),
                    to,
                    "The distance of a polar parameter is above the point tolerance once taken to its value set."
                );
            }

            now[0] = length;
            now[1] = polar.Take(1, Normal(Math.Atan2(dy, dx)), scale);
        }

        /// <summary>
        /// Drags a corner of an XY parameter other than its end corner to a point in the coordinates of the file: the corner of
        /// base x and end y (<paramref name="corner"/> 2) takes the distance along y from the base point, the corner of end x and
        /// base y (3) the one along x, each taken to its value set, and the base point moves along the other axis to the point,
        /// the end point staying, as the corner of AutoCAD 2021 did (plugins GhDb1 and GhDy2a).
        /// </summary>
        private static void DragCorner(
            DxfBlockReference insert,
            Block block,
            Param parameter,
            Dictionary<string, double[]> values,
            GeoPoint3 to,
            int corner
        )
        {
            if (!(parameter is Planar planar))
            {
                throw new ArgumentException(
                    "The property is not a distance of an XY parameter, whose corner grip is dragged.",
                    nameof(to)
                );
            }

            if (!insert.BlockTransform.TryGetInverse(out GeoTransform3 inverse, Tolerance.Default))
            {
                throw new InvalidOperationException(
                    "The block reference cannot be worked back to its block's coordinates."
                );
            }

            GeoVector3 factors = insert.ScaleFactors;
            double scale = Math.Max(Math.Abs(factors.X), Math.Max(Math.Abs(factors.Y), Math.Abs(factors.Z)));
            GeoPoint3 local = inverse.Transform(to);
            double[] now = values[parameter.Id];
            GeoPoint3 from = parameter.BaseOf(now);
            int axis = corner == 2 ? 1 : 0;
            double distance = Math.Abs(axis == 0 ? local.X - from.X : local.Y - from.Y);

            if (!(distance > Tolerance.Default.EqualPoint))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(to),
                    to,
                    "A distance of an XY parameter is above the point tolerance once its corner is moved."
                );
            }

            distance = planar.Take(axis, distance * scale, scale) / scale;

            if (!(distance > Tolerance.Default.EqualPoint))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(to),
                    to,
                    "A distance of an XY parameter is above the point tolerance once taken to its value set."
                );
            }

            now[axis] = distance;
            ShiftBase(
                insert,
                block,
                parameter,
                values,
                insert.BlockTransform.Transform(
                    new GeoVector3(axis == 0 ? 0.0 : local.X - from.X, axis == 1 ? 0.0 : local.Y - from.Y, 0.0)
                )
            );
        }

        /// <summary>The corner of an XY parameter at the values given: base x with end y (<paramref name="corner"/> 2), or end x with base y (3).</summary>
        private static GeoPoint3 CornerOf(Param parameter, double[] now, int corner)
        {
            GeoPoint3 from = parameter.BaseOf(now);
            GeoPoint3 end = parameter.EndOf(now);
            return corner == 2 ? new GeoPoint3(from.X, end.Y, end.Z) : new GeoPoint3(end.X, from.Y, end.Z);
        }

        /// <summary>
        /// Works the grip edits of a polar parameter the INSERT's history keeps (ACAD_ENHANCEDBLOCKHISTORY) out one after the
        /// other, from the block's own base point and end point: the states the base point and the end point stood at, the
        /// block's own first and one after each record of the parameter's grips (GRIPLOC: the end point or the base point moved
        /// by the record's vector, in the block's coordinates) and of its distance and its angle (the distance or the angle set,
        /// the other and the base point kept, the Origin set: both points moved together), as AutoCAD 2021 did (plugin
        /// GhDb4a). Null where the edits (none where the INSERT keeps no history) end elsewhere than where the INSERT has the
        /// parameter now (<paramref name="prior"/>): the library does not know how the INSERT came to stand there.
        /// </summary>
        private static List<GeoPoint3[]> Replay(
            DxfBlockReference insert,
            DxfBlockTableRecord dynamic,
            Polar polar,
            double scale,
            double[] prior,
            Dictionary<string, Walked> walks = null
        )
        {
            // The edits are the history's alone, so a call that goes on with the same history takes the walk of the one before.
            if (walks == null || !walks.TryGetValue(polar.Id, out Walked walked))
            {
                walked = Walk(insert, polar);

                if (walks != null)
                {
                    walks[polar.Id] = walked;
                }
            }

            GeoPoint3 standing = polar.BaseAt(prior);
            return
                standing.IsEqualTo(walked.From, Tolerance.Default)
                && polar.EndNow(prior).IsEqualTo(walked.To, Tolerance.Default)
                ? new List<GeoPoint3[]>(walked.States)
                : null;
        }

        /// <summary>The states a polar parameter's edits in the INSERT's history lead through, as <see cref="Replay"/> says, and the base point and the end point they end at.</summary>
        private sealed class Walked
        {
            internal List<GeoPoint3[]> States;
            internal GeoPoint3 From;
            internal GeoPoint3 To;
        }

        /// <summary>The refusal of a set where the reflection line of a flip that is on moves, or has moved.</summary>
        private static NotSupportedException LineMoved(string name, string first) =>
            new NotSupportedException(
                "The reflection line of a flip of the block "
                    + name
                    + " moves while the flip is on, and AutoCAD 2021 then draws by the order the values were set in, which the library does not work out: "
                    + first
                    + "."
            );

        /// <summary>
        /// Whether the history the INSERT keeps tells a move or a stretch that carries the reflection line of a flip taken to
        /// another value while the flip was on (see <see cref="Block.KeepsLines"/>): AutoCAD 2021 drew A 130, Flip 1 and A 80
        /// otherwise than A 80 and Flip 1, and what was flipped back after the move stayed off as well.
        /// </summary>
        private static bool LineMovedWhileFlipped(DxfBlockReference insert, Block block)
        {
            List<BlockAction> flips = block.Actions.FindAll(a => block.FlipsAboutCarried(a));

            if (flips.Count == 0)
            {
                return false;
            }

            IReadOnlyList<DxfTypedValue> data = History(insert)?.Data ?? new DxfTypedValue[0];

            foreach (BlockAction flip in flips)
            {
                List<Param> carriers = block.Parameters.FindAll(p =>
                    block.Actions.Exists(a => a.Parameter == p.Id && a.Carried.Contains(flip.Parameter))
                );
                Dictionary<string, string> now = carriers.ToDictionary(
                    p => p.Id,
                    p => p is Linear ? Real(p.Own[0]) : string.Empty,
                    StringComparer.Ordinal
                );
                Dictionary<string, string> flipped = null;

                bool Moved() => flipped != null && carriers.Exists(p => now[p.Id] != flipped[p.Id]);

                for (int i = 0; i + 2 < data.Count; i++)
                {
                    string node = data[i].TypeCode == 1071 ? data[i].Value?.Trim() : null;

                    if (node == flip.Parameter)
                    {
                        if (Moved())
                        {
                            return true;
                        }

                        flipped =
                            data[i + 2].Value?.Trim() == "1"
                                ? new Dictionary<string, string>(now, StringComparer.Ordinal)
                                : null;
                    }
                    else if (node != null && now.ContainsKey(node))
                    {
                        now[node] = string.Join(
                            " ",
                            data.Skip(i + 1)
                                .TakeWhile(g => g.TypeCode != 1071)
                                .Where(g => g.TypeCode != 300)
                                .Select(g => Numbers.TryRead(g.Value, out double number) ? Real(number) : g.Value)
                        );
                    }
                }

                if (Moved())
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>The history of the values set and the grips dragged an INSERT keeps (ACAD_ENHANCEDBLOCKHISTORY); null where it keeps none.</summary>
        private static DxfXrecord History(DxfBlockReference insert) =>
            DxfDynamicProperties.Entry(
                DxfDynamicProperties.Entry(
                    DxfDynamicProperties.Entry(insert.ExtensionDictionary, "AcDbBlockRepresentation")
                        as DxfDBDictionary,
                    "AppDataCache"
                ) as DxfDBDictionary,
                "ACAD_ENHANCEDBLOCKHISTORY"
            ) as DxfXrecord;

        private static Walked Walk(DxfBlockReference insert, Polar polar)
        {
            // An INSERT of no history has had no edit the library does not know, if it stands where the block has it.
            DxfXrecord history = History(insert);
            var names = new Dictionary<string, int>(StringComparer.Ordinal);
            names[polar.AngleName] = 1;
            names[polar.DistanceName] = 0;

            var states = new List<GeoPoint3[]>();
            GeoPoint3 from = polar.Base,
                to = polar.End;
            states.Add(new[] { from, to });
            IReadOnlyList<DxfTypedValue> data = history == null ? new DxfTypedValue[0] : history.Data;

            for (int i = 0; i < data.Count; i++)
            {
                if (data[i].TypeCode != 1071 || i + 1 >= data.Count || data[i + 1].TypeCode != 300)
                {
                    continue;
                }

                string node = data[i].Value?.Trim();
                string name = data[i + 1].Value?.Trim();
                var numbers = new List<double>();

                for (int j = i + 2; j < data.Count && data[j].TypeCode != 1071; j++)
                {
                    if (DxfDynamicProperties.Number(data[j].Value, out double number))
                    {
                        numbers.Add(number);
                    }
                }

                if (name == "GRIPLOC" && numbers.Count >= 3 && node != null)
                {
                    if (node == polar.EndGrip)
                    {
                        to = new GeoPoint3(to.X + numbers[0], to.Y + numbers[1], to.Z + numbers[2]);
                    }
                    else if (node == polar.BaseGrip)
                    {
                        from = new GeoPoint3(from.X + numbers[0], from.Y + numbers[1], from.Z + numbers[2]);
                    }
                    else
                    {
                        continue;
                    }
                }
                else if (node == polar.Id && name == "Origin" && numbers.Count >= 3)
                {
                    // The Origin set takes the base point to the point and the end point with it.
                    to = new GeoPoint3(
                        to.X + numbers[0] - from.X,
                        to.Y + numbers[1] - from.Y,
                        to.Z + numbers[2] - from.Z
                    );
                    from = new GeoPoint3(numbers[0], numbers[1], numbers[2]);
                }
                else if (
                    node == polar.Id
                    && numbers.Count >= 1
                    && names.TryGetValue(name ?? string.Empty, out int part)
                )
                {
                    double dx = to.X - from.X,
                        dy = to.Y - from.Y;
                    double length = part == 0 ? numbers[0] : Math.Sqrt(dx * dx + dy * dy);
                    double angle = part == 0 ? Math.Atan2(dy, dx) : numbers[0];
                    to = new GeoPoint3(from.X + length * Math.Cos(angle), from.Y + length * Math.Sin(angle), to.Z);
                }
                else
                {
                    continue;
                }

                states.Add(new[] { from, to });
            }

            return new Walked
            {
                States = states,
                From = from,
                To = to,
            };
        }

        /// <summary>
        /// Gives each polar parameter of the block the trail of the grip edits the INSERT's history keeps, in the values of the
        /// parameter (<see cref="Polar.WithTrail"/>), where those edits, worked out one after the other, put the entities of
        /// its polar stretches elsewhere than the end point worked from the block's own does (a base grip dragged after an
        /// end grip: AutoCAD 2021 turned the lines about the base point as it stood at each edit, plugin GhDb4a); a parameter
        /// whose edits give what the block's own end point does keeps none, so that it works out as it always did. The
        /// values may stand after an edit (<paramref name="values"/>) the INSERT does not keep yet, its state before it
        /// <paramref name="prior"/>; the same dictionary for the state the INSERT keeps.
        /// </summary>
        private static void Trails(
            DxfBlockReference insert,
            DxfBlockTableRecord dynamic,
            Block block,
            double scale,
            Dictionary<string, double[]> prior,
            Dictionary<string, double[]> values,
            Dictionary<string, Walked> walks = null
        )
        {
            foreach (Param parameter in block.Parameters)
            {
                if (!(parameter is Polar polar))
                {
                    continue;
                }

                double[] now = values[polar.Id];
                List<GeoPoint3[]> states = Replay(insert, dynamic, polar, scale, prior[polar.Id], walks);

                if (states != null)
                {
                    GeoPoint3 end = polar.EndNow(now);
                    GeoPoint3 start = polar.BaseAt(now);
                    GeoPoint3[] last = states[states.Count - 1];

                    if (!last[0].IsEqualTo(start, Exactly) || !last[1].IsEqualTo(end, Exactly))
                    {
                        states.Add(new[] { start, end });
                    }

                    double[] without = polar.WithTrail(now, null);
                    double[] with = polar.WithTrail(now, states);

                    // The trail is kept where it gives something else than the end point worked from the block's own does.
                    if (
                        !Agree(OrIdentity(polar.TurnedFromOwn(without, false)), OrIdentity(polar.Turned(with, false)))
                        || !Agree(OrIdentity(polar.TurnedFromOwn(without, true)), OrIdentity(polar.Turned(with, true)))
                    )
                    {
                        values[polar.Id] = with;
                        continue;
                    }
                }

                values[polar.Id] = polar.WithTrail(now, null);
            }
        }

        /// <summary>The transformation given, or the identity where it is null.</summary>
        private static GeoTransform3 OrIdentity(GeoTransform3 transform) => transform ?? GeoTransform3.Identity;

        /// <summary>
        /// The ATTRIBs of a dynamic INSERT that follow their ATTDEF, with what each is given in the world to go from where the
        /// dynamic block's own values put it to where the INSERT's values put it, as <see cref="Followed"/> works it out: an
        /// ATTRIB placed afresh from the dynamic block's definition, as ATTSYNC places one, is taken so where the actions take
        /// its definition (TAG locked at (95, 20) in a stretch of Width set from 100 to 150 by 50 along x). Empty where the INSERT
        /// places no dynamic block. Refused with <see cref="NotSupportedException"/> where the block is one the library does not
        /// work out, or the INSERT keeps a base point a grip moved that <see cref="Set"/> refuses (<see cref="ReadShifts"/>).
        /// </summary>
        internal static List<KeyValuePair<DxfAttributeReference, GeoTransform3>> FollowedFromOwn(
            DxfBlockReference insert
        )
        {
            if (!insert.IsDynamicBlock)
            {
                return new List<KeyValuePair<DxfAttributeReference, GeoTransform3>>();
            }

            DxfBlockTableRecord dynamic = insert.DynamicBlockTableRecord;
            Block block = Block.Of(dynamic);
            GeoVector3 factors = insert.ScaleFactors;
            double scale = Math.Max(Math.Abs(factors.X), Math.Max(Math.Abs(factors.Y), Math.Abs(factors.Z)));
            var own = new Dictionary<string, double[]>(StringComparer.Ordinal);
            var values = new Dictionary<string, double[]>(StringComparer.Ordinal);

            foreach (Param parameter in block.Parameters)
            {
                own[parameter.Id] = parameter.Fresh();
                values[parameter.Id] = parameter.Fresh();
            }

            // The values the INSERT has now, read as Set reads them: lengths in the block's own units.
            foreach (DxfDynamicBlockReferenceProperty property in DxfDynamicProperties.Of(insert, dynamic))
            {
                if (
                    property.Node != null
                    && values.TryGetValue(property.Node, out double[] now)
                    && property.Part < now.Length
                )
                {
                    double read =
                        property.Value is short flag ? flag
                        : property.Value is double number ? number
                        : double.NaN;

                    if (!double.IsNaN(read))
                    {
                        now[property.Part] =
                            property.UnitsType == DxfDynamicBlockReferencePropertyUnitsType.Distance
                                ? read / scale
                                : read;
                    }
                }
            }

            ReadShifts(insert, dynamic, block, values);
            Trails(insert, dynamic, block, scale, values, values);
            List<KeyValuePair<DxfAttributeReference, GeoTransform3>> followed = Followed(
                insert,
                dynamic,
                block,
                own,
                values
            );
            GeoVector3 anchor = insert.BlockTransform.Transform(Anchor(block, values));

            if (!Still(anchor))
            {
                var all = new List<KeyValuePair<DxfAttributeReference, GeoTransform3>>();

                foreach (DxfAttributeReference attribute in insert.AttributeCollection)
                {
                    GeoTransform3 change = followed.Find(f => f.Key == attribute).Value ?? GeoTransform3.Identity;
                    all.Add(
                        new KeyValuePair<DxfAttributeReference, GeoTransform3>(
                            attribute,
                            GeoTransform3.Translation(anchor.Negate()).Multiply(change)
                        )
                    );
                }

                followed = all;
            }

            return followed;
        }

        /// <summary>
        /// Works out anew, as AutoCAD's <c>UpdateAnonymousBlocks</c> does once a dynamic block is defined anew, each anonymous
        /// block of it that an INSERT places: a new *U block made from the block as it is now, at the values of the first
        /// INSERT that places the old one, every INSERT of the old one turned to it with its representation data and cache
        /// written anew, and the old one left in the table placed by none. A panel whose INSERTs of Width 150 and 200 placed
        /// *U1 and *U2 has them placed by *U3 and *U4 once a circle is added to it, each holding the circle, as AutoCAD 2021
        /// made them (plugin GhAn1); an anonymous block no INSERT places is passed over, as AutoCAD passed over *U1 and *U2 when
        /// it updated the panel again. One whose INSERT the library does not work out (<see cref="Set"/> refuses it) is left as
        /// it was, and so are its INSERTs. The ATTRIBs of each INSERT that follow their ATTDEF (the ATTDEFs locked in the block
        /// and held by an action) are made anew from it as the new block holds it, their words kept: their place, height,
        /// rotation, colour and the rest are the definition's again, whatever the user gave them, and an ATTDEF added or erased
        /// makes or takes away none; the others are left as they were (plugin GhFm2f, a panel whose TAG ATTDEF was taller, turned
        /// and moved, and whose NOTE ATTDEF was moved and made oblique). The entities added since the block was made dynamic
        /// are tagged first, as AutoCAD's Block Editor tags them when it saves: AutoCAD 2021 opens a block with an entity left
        /// untagged, but a property set there then no longer draws it anew.
        /// </summary>
        /// <returns>The names of the anonymous blocks made, in the order of the table of those they take the place of.</returns>
        /// <exception cref="NotSupportedException">Thrown when the block is one the library does not work out.</exception>
        internal static List<string> UpdateAnonymous(DxfBlockTableRecord dynamic)
        {
            if (dynamic.IsDynamicBlock)
            {
                DxfDynamicBlockWriter.Tag(dynamic);
            }

            var made = new List<string>();
            IReadOnlyList<DxfBlockTableRecord> anonymousBlocks = dynamic.GetAnonymousBlocks();
            var placing = new Dictionary<string, List<DxfBlockReference>>(StringComparer.OrdinalIgnoreCase);

            foreach (DxfBlockTableRecord anonymous in anonymousBlocks)
            {
                placing[anonymous.Name] = new List<DxfBlockReference>();
            }

            // The INSERTs of each, found in one walk of the drawing, in the order of the block table and of each block.
            if (placing.Count > 0)
            {
                foreach (DxfBlockTableRecord block in dynamic.Item.File.Database.BlockTable)
                {
                    foreach (DxfEntity entity in block)
                    {
                        if (
                            entity is DxfBlockReference insert
                            && !insert.IsErased
                            && placing.TryGetValue(insert.Name, out List<DxfBlockReference> found)
                            // One scaled unlike along its axes is updated too, though it reads as not dynamic.
                            && !(insert is DxfMInsertBlock)
                            && dynamic.IsDynamicBlock
                            && DxfDatabase.SameHandle(insert.DynamicBlockTableRecord?.Handle, dynamic.Handle)
                        )
                        {
                            found.Add(insert);
                        }
                    }
                }
            }

            foreach (DxfBlockTableRecord anonymous in anonymousBlocks)
            {
                List<DxfBlockReference> inserts = placing[anonymous.Name];

                if (inserts.Count == 0)
                {
                    continue;
                }

                // Each INSERT read before any is written, so that one the library does not work out leaves them all alone.
                var blocks = new List<Block>();
                var values = new List<Dictionary<string, double[]>>();
                var labels = new List<Dictionary<string, string>>();
                var users = new List<Dictionary<string, object>>();
                var states = new List<string>();

                try
                {
                    foreach (DxfBlockReference insert in inserts)
                    {
                        Block block = Block.Of(dynamic);
                        GeoVector3 factors = insert.ScaleFactors;
                        double scale = Math.Max(
                            Math.Abs(factors.X),
                            Math.Max(Math.Abs(factors.Y), Math.Abs(factors.Z))
                        );
                        var now = new Dictionary<string, double[]>(StringComparer.Ordinal);
                        var labelled = new Dictionary<string, string>(StringComparer.Ordinal);
                        var held = new Dictionary<string, object>(StringComparer.Ordinal);
                        states.Add(ReadNow(insert, dynamic, block, scale, now, labelled, held));
                        ReadShifts(insert, dynamic, block, now);
                        Trails(insert, dynamic, block, scale, now, now);

                        // The labels of the rows as the block holds them now, not those the INSERT saved. A table of no input
                        // keeps the label set while a row of it has it, and shows an empty text once none has, as AutoCAD 2021's
                        // UpdateAnonymousBlocks left Second of a row renamed or taken out.
                        foreach (Looked lookup in block.Lookups)
                        {
                            // A chained lookup keeps the label its driving table gave.
                            if (lookup.KeepsLabel || lookup.Chained.Count > 0)
                            {
                                continue;
                            }

                            if (lookup.Table.HasInputs)
                            {
                                labelled[lookup.Id] = lookup.Table.Label(lookup.Id, now, states[states.Count - 1]);
                            }
                            else if (
                                labelled.TryGetValue(lookup.Id, out string set) && !lookup.Table.Holds(lookup.Id, set)
                            )
                            {
                                labelled[lookup.Id] = string.Empty;
                            }
                        }

                        blocks.Add(block);
                        values.Add(now);
                        labels.Add(labelled);
                        users.Add(held);
                    }
                }
                catch (NotSupportedException exception)
                {
                    GeometryHelperLog.Debug(
                        "DxfDynamicBlockRepresentation: the anonymous block "
                            + anonymous.Name
                            + " of "
                            + dynamic.Name
                            + " is left as it was: "
                            + exception.Message
                    );
                    continue;
                }

                Work(blocks[0], values[0], users[0]);
                DxfBlockConstraints.Solution solution = Solve(blocks[0], values[0], users[0], dynamic);
                Write(inserts[0], dynamic, blocks[0], values[0], states[0], labels[0], users[0], solution, true, null);
                DxfBlockTableRecord fresh = inserts[0].AnonymousBlockTableRecord;
                made.Add(fresh.Name);

                for (int i = 1; i < inserts.Count; i++)
                {
                    inserts[i].BlockTableRecord = fresh;
                    Cache(inserts[i], dynamic, blocks[i], values[i], states[i], labels[i], users[i]);
                }

                foreach (DxfBlockReference insert in inserts)
                {
                    AttributesFromDefinitions(insert, dynamic, blocks[0]);
                }
            }

            return made;
        }

        /// <summary>
        /// Gives the INSERTs of a block that is dynamic no more the block itself again: every INSERT that places one of its
        /// anonymous *U blocks places it, and each INSERT of it gives up the values it saved; its attributes are kept. They
        /// follow the block from then on, as the INSERTs of a plain block do.
        /// </summary>
        /// <param name="block">The block, its evaluation graph taken out.</param>
        internal static void Release(DxfBlockTableRecord block)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { block.Name };

            foreach (DxfBlockTableRecord anonymous in block.GetAnonymousBlocks())
            {
                names.Add(anonymous.Name);
            }

            foreach (DxfBlockTableRecord owner in block.Item.File.Database.BlockTable)
            {
                foreach (DxfEntity entity in owner)
                {
                    if (!(entity is DxfBlockReference insert) || insert.IsErased || !names.Contains(insert.Name))
                    {
                        continue;
                    }

                    if (!string.Equals(insert.Name, block.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        insert.BlockTableRecord = block;
                    }

                    DxfDBDictionary extension = insert.ExtensionDictionary;

                    if (extension != null && extension.Contains("AcDbBlockRepresentation"))
                    {
                        extension.Remove("AcDbBlockRepresentation");
                    }
                }
            }
        }

        /// <summary>
        /// Makes anew from the definitions of the block the INSERT places now the ATTRIBs whose tag an ATTDEF of the dynamic block
        /// holds locked and an action works on, as <see cref="DxfAttributeReference.SetAttributeFromBlock(GeoTransform3)"/>
        /// does, their words kept.
        /// </summary>
        internal static void AttributesFromDefinitions(
            DxfBlockReference insert,
            DxfBlockTableRecord dynamic,
            object worked = null
        )
        {
            var block = (Block)worked;
            var bound = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (DxfEntity entity in dynamic)
            {
                if (
                    entity is DxfAttributeDefinition definition
                    && definition.LockPositionInBlock
                    && (
                        block == null
                        || block.Actions.Exists(a =>
                            Holds(a, entity.Handle)
                            || (
                                a.Kind == ActionKind.PolarStretch
                                && a.Turned.Exists(h => DxfDatabase.SameHandle(h, entity.Handle))
                            )
                        )
                    )
                )
                {
                    bound.Add(definition.Tag ?? string.Empty);
                }
            }

            foreach (DxfAttributeReference attribute in insert.AttributeCollection)
            {
                if (!bound.Contains(attribute.Tag ?? string.Empty))
                {
                    continue;
                }

                string words = attribute.TextString;

                try
                {
                    attribute.SetAttributeFromBlock(insert.BlockTransform);
                    attribute.TextString = words;
                }
                catch (ArgumentException exception)
                {
                    GeometryHelperLog.Debug(
                        "DxfDynamicBlockRepresentation: the attribute "
                            + attribute.Tag
                            + " of the INSERT "
                            + insert.Handle
                            + " is left as it was: "
                            + exception.Message
                    );
                }
                catch (InvalidOperationException exception)
                {
                    GeometryHelperLog.Debug(
                        "DxfDynamicBlockRepresentation: the attribute "
                            + attribute.Tag
                            + " of the INSERT "
                            + insert.Handle
                            + " is left as it was: "
                            + exception.Message
                    );
                }
            }
        }

        /// <summary>
        /// Whether a row of columns and rows holds the values the block itself has, its parameters where the block has them,
        /// its user parameters' own values and its first visibility state; attribute definitions' columns are not matched.
        /// Null where the block is not one the library works out.
        /// </summary>
        internal static bool? HoldsOwnValues(
            DxfBlockTableRecord dynamic,
            List<DxfBlockPropertiesTableColumn> columns,
            List<DxfBlockPropertiesTableRow> rows
        )
        {
            Block block;

            try
            {
                block = Block.Of(dynamic);
            }
            catch (NotSupportedException)
            {
                return null;
            }

            var own = new object[columns.Count];

            for (int c = 0; c < columns.Count; c++)
            {
                DxfBlockPropertiesTableColumn column = columns[c];
                string id = column.Node.ToString(CultureInfo.InvariantCulture);

                switch (column.Kind)
                {
                    case DxfBlockPropertiesTableColumnKind.Attribute:
                        continue;
                    case DxfBlockPropertiesTableColumnKind.Visibility:
                        own[c] = block.Visibility?.States.FirstOrDefault()?.Name;
                        break;
                    case DxfBlockPropertiesTableColumnKind.UserParameter:
                        User held = block.Users.Find(u => u.Id == id);
                        own[c] =
                            held?.Type == "4" && held.Own is double degrees ? degrees * Math.PI / 180.0 : held?.Own;
                        break;
                    default:
                        Param parameter = block.Parameters.Find(p => p.Id == id);
                        double[] values = parameter?.Fresh();
                        own[c] = values != null && column.Part < values.Length ? (object)values[column.Part] : null;
                        break;
                }

                if (own[c] == null)
                {
                    return null;
                }
            }

            return rows.Exists(row =>
                row.Values.Count == columns.Count
                && Enumerable
                    .Range(0, columns.Count)
                    .All(c =>
                        columns[c].Kind == DxfBlockPropertiesTableColumnKind.Attribute
                        || DxfPropertiesTable.Same(row.Values[c], own[c], columns[c].IsAngle)
                    )
            );
        }

        /// <summary>
        /// Runs the tables a chained lookup joins, after the values are set, as AutoCAD 2021 ran them: the table an input of
        /// which was set or changed gives the label, and each other table of the lookup is set to its row of that label, the
        /// visibility state or the distances it holds. A label another table has no row of is refused: AutoCAD 2021 put back the
        /// state set, or set the distance alone and kept the label. A lookup set itself has set its own table, and sets the others.
        /// What is set of no input of them leaves the label as it is, and so do values that are no row of a table the state.
        /// </summary>
        /// <param name="block">The block's parameters, lookups and state.</param>
        /// <param name="node">The node of the property set; null of a grip or a row.</param>
        /// <param name="lookup">The lookup set; null where another property is.</param>
        /// <param name="before">The values before the set.</param>
        /// <param name="values">The values now, which a table's row sets.</param>
        /// <param name="labels">The label of each lookup.</param>
        /// <param name="shownBefore">The visibility state before the set.</param>
        /// <param name="state">The visibility state now, which a table's row sets.</param>
        /// <param name="name">The block's name.</param>
        private static void Chain(
            Block block,
            string node,
            Looked lookup,
            Dictionary<string, double[]> before,
            Dictionary<string, double[]> values,
            Dictionary<string, string> labels,
            string shownBefore,
            ref string state,
            string name
        )
        {
            List<Looked> chains = block.Lookups.FindAll(l => l.Chained.Count > 0);

            if (chains.Count == 0)
            {
                return;
            }

            var taken = new List<string>();

            foreach (Looked chain in chains)
            {
                var own = new List<string>(chain.Table.Inputs);
                chain.Chained.ForEach(t => own.AddRange(t.Inputs));

                if (own.Exists(taken.Contains))
                {
                    throw new NotSupportedException(
                        "The block "
                            + name
                            + " chains two lookup properties that read one parameter, whose working the library was not shown."
                    );
                }

                taken.AddRange(own);
            }

            var touched = new List<string>();

            foreach (Param parameter in block.Parameters)
            {
                double[] was = before[parameter.Id];
                double[] now = values[parameter.Id];

                for (int i = 0; i < now.Length; i++)
                {
                    if (Math.Abs(now[i] - was[i]) > Tolerance.Default.EqualPoint)
                    {
                        touched.Add(parameter.Id);
                        break;
                    }
                }
            }

            if (block.Visibility != null && !string.Equals(state, shownBefore, StringComparison.Ordinal))
            {
                touched.Add(block.Visibility.Id);
            }

            // A lookup of one table sets that table's inputs, which run whether or not their values change.
            if (lookup != null && lookup.Chained.Count == 0)
            {
                touched.AddRange(lookup.Table.Inputs);
            }

            foreach (Looked chain in chains)
            {
                var tables = new List<Table> { chain.Table };
                tables.AddRange(chain.Chained);
                Table driver = null;
                string label;

                if (chain == lookup)
                {
                    driver = chain.Table;

                    if (!labels.TryGetValue(chain.Id, out label))
                    {
                        continue;
                    }
                }
                else
                {
                    driver = tables.Find(t => t.Inputs.Contains(node))
                        ?? tables.Find(t => t.Inputs.Any(touched.Contains));

                    if (driver == null)
                    {
                        continue;
                    }

                    label = driver.Label(chain.Id, values, state);
                    labels[chain.Id] = label;
                }

                foreach (Table other in tables)
                {
                    if (other == driver || !driver.Holds(chain.Id, label))
                    {
                        continue;
                    }

                    if (!other.Holds(chain.Id, label))
                    {
                        throw new NotSupportedException(
                            "Two lookup tables of the block "
                                + name
                                + " write one property, and one of them has no row labelled "
                                + label
                                + ", which the values lead to: the visibility state and the sizes would not belong together."
                        );
                    }

                    other.Choose(chain, label, values, labels, ref state, name);
                }
            }
        }

        /// <summary>
        /// Reads the values an INSERT has now, by the node of each parameter, into the values of its block's own: lengths and
        /// positions in the block's own units (the INSERT's divided by its scale), angles and flip states; the labels of its
        /// lookups and the values of its user parameters too.
        /// </summary>
        /// <returns>The name of the visibility state it shows; null where it names none.</returns>
        private static string ReadNow(
            DxfBlockReference insert,
            DxfBlockTableRecord dynamic,
            Block block,
            double scale,
            Dictionary<string, double[]> values,
            Dictionary<string, string> labels,
            Dictionary<string, object> users
        )
        {
            string state = null;

            foreach (Param parameter in block.Parameters)
            {
                values[parameter.Id] = parameter.Fresh();
            }

            foreach (User user in block.Users)
            {
                users[user.Id] = user.Own;
            }

            foreach (DxfDynamicBlockReferenceProperty property in DxfDynamicProperties.Of(insert, dynamic))
            {
                if (property.Node == null)
                {
                    continue;
                }

                if (users.ContainsKey(property.Node))
                {
                    users[property.Node] = property.Value is double shown
                        ? shown / property.UserFactor
                        : property.Value;
                }
                else if (property.Value is string name)
                {
                    if (block.Lookups.Exists(l => l.Id == property.Node))
                    {
                        labels[property.Node] = name;
                    }
                    else if (property.Node == block.Visibility?.Id)
                    {
                        // A lookup parameter of no action is no lookup of the block, and its empty text no state.
                        state = name;
                    }
                }
                else if (values.TryGetValue(property.Node, out double[] now) && property.Part < now.Length)
                {
                    double read =
                        property.Value is short flag ? flag
                        : property.Value is double number ? number
                        : double.NaN;

                    if (!double.IsNaN(read))
                    {
                        now[property.Part] =
                            property.UnitsType == DxfDynamicBlockReferencePropertyUnitsType.Distance
                                ? read / scale
                                : read;
                    }
                }
            }

            GeoVector3 anchor = Anchor(block, values);

            foreach (Param parameter in block.Parameters)
            {
                if (parameter is Spot)
                {
                    values[parameter.Id][0] += anchor.X;
                    values[parameter.Id][1] += anchor.Y;
                    Unshow(block, values, parameter, new GeoVector3(0.0, 0.0, 0.0));
                }
            }

            return state;
        }

        /// <summary>
        /// Reads where the INSERT keeps the base point of each linear and XY parameter, against where the block has it (moved, as
        /// <see cref="Carried"/> says, where a move carries the parameter), into the three values <see cref="Param.Fresh"/> made
        /// after its distances: AutoCAD keeps a base point a grip moved where the INSERT saved it and works the actions from
        /// there, drawing the array of its XY sample's INSERT 2AE, whose base point a grip took from (0, 5) to (0, 104.30), at y
        /// 99.30 down to 19.30, and read Width 80 where a corner of a plate 100 by 50 was dragged by (20, 10) and kept its right
        /// edge at x 100 (plugin GhDy2a). A constraint parameter's base point is where the block's constraints put it, which a
        /// value set may move, and is not read. A stretch, a move or an array that follows the base point follows the base
        /// point where the INSERT keeps it, a value set after the move too: AutoCAD 2021 kept the left edge of a panel whose base
        /// point a grip took 10 along at x 10 when Width was set next, in memory and after the drawing was written to DXF or DWG and
        /// read back (plugin GhDb4a). Refused with
        /// <see cref="NotSupportedException"/> where another kind of parameter
        /// keeps its base point away from the block's, a move carries the parameter that does, or a scale or a rotate follows it:
        /// the library works those out from the block's own base points. A linear parameter's base point may stand off its
        /// line, as AutoCAD 2021 left one whose Origin was set to a point beside it (plugin GhDb4a). A linear parameter one of
        /// whose points a stretch took past the other is refused too: with its base point at 230 and its end point at 220
        /// AutoCAD 2021 read 10, and 70 once the base point was back at 150 (review of dyn2).
        /// </summary>
        private static void ReadShifts(
            DxfBlockReference insert,
            DxfBlockTableRecord dynamic,
            Block block,
            Dictionary<string, double[]> values
        )
        {
            if (LineMovedWhileFlipped(insert, block))
            {
                throw LineMoved(dynamic.Name, "reset the INSERT first");
            }

            Dictionary<string, double[]> bases = DxfDynamicProperties.SavedBases(insert);
            Dictionary<string, double[]> carried = Carried(block, values);

            // A base point a stretch took stands where the stretch's parameter now puts it, not where the INSERT keeps it.
            var pushed = new Dictionary<string, double[]>(StringComparer.Ordinal);

            foreach (BlockAction stretch in block.Actions)
            {
                foreach (Param point in stretch.Based)
                {
                    double[] change = Change(block, stretch, values);

                    if (!pushed.TryGetValue(point.Id, out double[] sum))
                    {
                        sum = new double[2];
                        pushed.Add(point.Id, sum);
                    }

                    sum[0] += change[0];
                    sum[1] += change[1];
                }
            }

            foreach (Param parameter in block.Parameters)
            {
                if (
                    parameter is Spot
                    || parameter is Dimensional
                    || !bases.TryGetValue(parameter.Id, out double[] saved)
                )
                {
                    continue;
                }

                GeoPoint3 now = parameter.BaseNow(carried);
                double[] back = parameter.BaseMoved(values[parameter.Id]);
                now = new GeoPoint3(now.X + back[0], now.Y + back[1], now.Z);
                GeoPoint3 kept = new GeoPoint3(saved[0], saved[1], saved[2]) + Anchor(block, values);
                GeoTransform3 mirrored = Mirrors(block, values, parameter.Id);

                var along = new GeoVector3(saved[3] - saved[0], saved[4] - saved[1], saved[5] - saved[2]);

                if (mirrored != null && mirrored.TryGetInverse(out GeoTransform3 unflipped, Tolerance.Default))
                {
                    kept = unflipped.Transform(kept);
                    along = unflipped.Transform(along);
                }

                if (
                    parameter is Linear run
                    && along.X * run.UnitX + along.Y * run.UnitY < 0.0
                    && block.Actions.Exists(a => a.Based.Contains(parameter) || a.Pushed.Contains(parameter))
                )
                {
                    throw new NotSupportedException(
                        "The INSERT "
                            + insert.Handle
                            + " keeps the end point of a parameter of the block "
                            + dynamic.Name
                            + " behind its base point, a stretch having taken one past the other, and AutoCAD 2021 reads the distance between them without its sign, which the library does not work out: reset the INSERT first."
                    );
                }

                if (pushed.TryGetValue(parameter.Id, out double[] push))
                {
                    now = new GeoPoint3(now.X + push[0], now.Y + push[1], now.Z);
                }

                if (kept.IsEqualTo(now, Tolerance.Default))
                {
                    continue;
                }

                double dx = kept.X - now.X,
                    dy = kept.Y - now.Y,
                    dz = kept.Z - now.Z;

                if (
                    !parameter.Takes
                    || pushed.ContainsKey(parameter.Id)
                    || carried.ContainsKey(parameter.Id)
                    || block.Actions.Exists(a =>
                        a.Parameter == parameter.Id && (a.Kind == ActionKind.Scale || a.Kind == ActionKind.Rotate)
                    )
                )
                {
                    throw new NotSupportedException(
                        "The INSERT "
                            + insert.Handle
                            + " keeps a base point of a parameter of the block "
                            + dynamic.Name
                            + " away from the block's own, as a grip moved it, which the library does not work out: it works out a linear, an XY or a polar parameter's that no move carries and no scale or rotate follows."
                    );
                }

                double[] tail = values[parameter.Id];
                int at = parameter.Own.Length;
                tail[at] = dx;
                tail[at + 1] = dy;
                tail[at + 2] = dz;
                tail[at + 3] = dx;
                tail[at + 4] = dy;
                tail[at + 5] = dz;
            }

            foreach (KeyValuePair<string, double[]> push in pushed)
            {
                Param point = block.Parameters.Find(p => p.Id == push.Key);
                values[push.Key][point.Own.Length] += push.Value[0];
                values[push.Key][point.Own.Length + 1] += push.Value[1];
            }

            block.Stands(values, dynamic.Name);
        }

        /// <summary>
        /// Moves the base point of a linear, an XY or a polar parameter by a vector in the coordinates of the file, as a grip of
        /// AutoCAD's does: the end point stays, so a distance of the parameter shrinks as the base point goes towards the end
        /// point (the vector worked into the block's coordinates, an XY parameter's along x and along y, a linear parameter's
        /// along its line alone, a polar parameter's anywhere). The distances the base point leaves are taken to the parameter's
        /// value set, and the base point stands where they put it, the end point staying: AutoCAD 2021 read Width 70 and the
        /// base point 30 of a panel of Width 50 to 300 by 10 whose base grip was dragged by 33, Width 50 and the base point 50
        /// by 60, and of a polar parameter of Length 50 to 300 by 10 and angles every 15 degrees Length 80 and Angle 345
        /// degrees by (20, 15) (plugin GhDy3a). An axis of an XY parameter the move leaves alone is not taken.
        /// </summary>
        private static void ShiftBase(
            DxfBlockReference insert,
            Block block,
            Param parameter,
            Dictionary<string, double[]> values,
            GeoVector3 by
        )
        {
            UndraggedPolar(parameter);

            if (parameter is Linear { Middle: true })
            {
                throw new NotSupportedException(
                    "The grips of a linear parameter whose distance is measured from its middle are not ones the library moves."
                );
            }

            if (parameter == null || !parameter.Takes)
            {
                throw new ArgumentException(
                    "The property is not a distance of a linear, an XY or a polar parameter, whose base point a grip moves.",
                    nameof(by)
                );
            }

            if (Held(block, values, parameter))
            {
                throw new NotSupportedException(
                    "The base point of the parameter is not one the library moves: the block has a block properties table, a move carries the parameter or other parameters along with it, or a scale or a rotate follows it."
                );
            }

            if (!insert.BlockTransform.TryGetInverse(out GeoTransform3 inverse, Tolerance.Default))
            {
                throw new InvalidOperationException(
                    "The block reference cannot be worked back to its block's coordinates."
                );
            }

            GeoVector3 factors = insert.ScaleFactors;
            double scale = Math.Max(Math.Abs(factors.X), Math.Max(Math.Abs(factors.Y), Math.Abs(factors.Z)));
            GeoVector3 local = inverse.Transform(by);
            double[] now = values[parameter.Id];
            int at = parameter.Own.Length;
            double slack = Tolerance.Default.EqualPoint;

            if (parameter is Planar planar)
            {
                double[] signs = planar.Signs;
                double x = now[0] - signs[0] * local.X,
                    y = now[1] - signs[1] * local.Y;

                double moveX = local.X,
                    moveY = local.Y;

                if (Math.Abs(local.X) > slack && !planar.Free(0))
                {
                    x = planar.Take(0, x * scale, scale) / scale;
                    moveX = signs[0] * (now[0] - x);
                }

                if (Math.Abs(local.Y) > slack && !planar.Free(1))
                {
                    y = planar.Take(1, y * scale, scale) / scale;
                    moveY = signs[1] * (now[1] - y);
                }

                if (!(x > slack) || !(y > slack))
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(by),
                        by,
                        "A distance of an XY parameter is above the point tolerance once its base point is moved and the distance taken to its value set."
                    );
                }

                now[0] = x;
                now[1] = y;
                now[at] += moveX;
                now[at + 1] += moveY;
                now[at + 3] += moveX;
                now[at + 4] += moveY;
            }
            else if (parameter is Polar polar)
            {
                GeoPoint3 from = polar.BaseAt(now);
                GeoPoint3 end = polar.EndNow(now);

                // AutoCAD 2021 worked a base grip dragged after the end grip out from the grip edits one after the other (plugin
                // GhDb4a: the end grip to (0, 50), the base grip by 30, the end grip to (35, 0) left the first line at (45.43, 25.72)
                // where the block worked out at those values has (0, 0)). The library works them out so from the INSERT's history
                // (Replay); where the INSERT keeps none that leads to where it stands, the distance and the angle off what the
                // block's own end point has from the base point, it does not know the edits and refuses.
                double[] standing = polar.OwnFrom(now);

                if (
                    (
                        Math.Abs(now[0] - standing[0]) > Tolerance.Default.EqualPoint
                        || Math.Abs(Normal(now[1] - standing[1] + Math.PI) - Math.PI) > Tolerance.Default.EqualVector
                    )
                    && Replay(insert, insert.DynamicBlockTableRecord, polar, scale, now) == null
                )
                {
                    throw new NotSupportedException(
                        "The base point of a polar parameter is not one the library moves once its distance or its angle was set and the INSERT keeps no history of the grip edits that led there: AutoCAD 2021 worked the grip edits out one after the other."
                    );
                }

                double bx = from.X + local.X,
                    by2 = from.Y + local.Y;
                double dx = end.X - bx,
                    dy = end.Y - by2;
                double distance = Math.Sqrt(dx * dx + dy * dy);

                if (!(distance > slack))
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(by),
                        by,
                        "The distance of a polar parameter is above the point tolerance once its base point is moved."
                    );
                }

                double angle = Normal(Math.Atan2(dy, dx));

                if (!polar.Free(0) || !polar.Free(1))
                {
                    distance = polar.Free(0) ? distance : polar.Take(0, distance * scale, scale) / scale;
                    angle = polar.Free(1) ? angle : polar.Take(1, angle, scale);

                    if (!(distance > slack))
                    {
                        throw new ArgumentOutOfRangeException(
                            nameof(by),
                            by,
                            "The distance of a polar parameter is above the point tolerance once its base point is moved and the distance taken to its value set."
                        );
                    }

                    // The base point goes to where the end point, staying, and the distance and angle taken make it.
                    bx = end.X - distance * Math.Cos(angle);
                    by2 = end.Y - distance * Math.Sin(angle);
                }

                now[0] = distance;
                now[1] = angle;
                now[at] += bx - from.X;
                now[at + 1] += by2 - from.Y;
                now[at + 3] += bx - from.X;
                now[at + 4] += by2 - from.Y;
            }
            else
            {
                var linear = (Linear)parameter;
                double along = local.X * linear.UnitX + local.Y * linear.UnitY;
                double distance = now[0] - along;

                if (!linear.Free)
                {
                    distance = linear.Take(distance * scale, scale) / scale;
                    along = now[0] - distance;
                }

                if (!(distance > slack))
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(by),
                        by,
                        "The distance of a linear parameter is above the point tolerance once its base point is moved and taken to its value set."
                    );
                }
                now[0] = distance;
                now[at] += linear.UnitX * along;
                now[at + 1] += linear.UnitY * along;
                now[at + 2] += linear.UnitZ * along;
                now[at + 3] += linear.UnitX * along;
                now[at + 4] += linear.UnitY * along;
                now[at + 5] += linear.UnitZ * along;
            }
        }

        /// <summary>
        /// Takes the base point of a linear, an XY or a polar parameter to a point of the file's coordinates, the end point going
        /// with it, as AutoCAD 2021 set the Origin of each (plugin GhDb4a): the point worked into the block's coordinates, the
        /// base point's move from where the INSERT keeps it added to the move the INSERT keeps and to the one the actions that
        /// follow the base point follow, the distances kept, so that a stretch tied to the end point moves by the same: a panel
        /// 100 wide from (0, 100) whose Origin is set to (30, 120) runs from (30, 120) to (130, 120) and its edges, a stretch
        /// of the base point and a stretch of the end point, move by (30, 20). A linear parameter's moves off its line too.
        /// </summary>
        private static void Slide(
            DxfBlockReference insert,
            Block block,
            Param parameter,
            Dictionary<string, double[]> values,
            GeoPoint3 to
        )
        {
            UndraggedPolar(parameter);

            if (parameter is Linear { Middle: true })
            {
                throw new NotSupportedException(
                    "The Origin of a linear parameter whose distance is measured from its middle is not one the library sets."
                );
            }

            if (parameter == null || !parameter.Takes)
            {
                throw new ArgumentException(
                    "The property is not the Origin of a linear, an XY or a polar parameter, whose base point is set.",
                    nameof(to)
                );
            }

            if (Held(block, values, parameter))
            {
                throw new NotSupportedException(
                    "The Origin of the parameter is not one the library sets: the block has a block properties table, a move carries the parameter or other parameters along with it, or a scale or a rotate follows it."
                );
            }

            if (!insert.BlockTransform.TryGetInverse(out GeoTransform3 inverse, Tolerance.Default))
            {
                throw new InvalidOperationException(
                    "The block reference cannot be worked back to its block's coordinates."
                );
            }

            GeoPoint3 local = inverse.Transform(to);
            double[] now = values[parameter.Id];
            double[] shift = parameter.ShiftOf(now);
            double dx = local.X - parameter.Base.X - (shift == null ? 0.0 : shift[0]),
                dy = local.Y - parameter.Base.Y - (shift == null ? 0.0 : shift[1]),
                dz = local.Z - parameter.Base.Z - (shift == null ? 0.0 : shift[2]);
            int at = parameter.Own.Length;
            now[at] += dx;
            now[at + 1] += dy;
            now[at + 2] += dz;
            now[at + 3] += dx;
            now[at + 4] += dy;
            now[at + 5] += dz;
        }

        /// <summary>
        /// Whether the base point of the parameter is held where it is: the block has a block properties table, a move carries
        /// the parameter or other parameters along with it, or a scale or a rotate follows it.
        /// </summary>
        private static bool Held(Block block, Dictionary<string, double[]> values, Param parameter) =>
            block.Sheet != null
            || Carried(block, values).ContainsKey(parameter.Id)
            || block.Actions.Exists(a =>
                a.Parameter == parameter.Id
                && (a.Kind == ActionKind.Scale || a.Kind == ActionKind.Rotate || a.Carried.Count > 0)
            );

        /// <summary>
        /// The parameters whose arrays the INSERT draws. AutoCAD 2021 draws the copies only once the array's own parameter has
        /// been set: a LINE arrayed 5 apart along a distance of 10 stays one after a move or a visibility state, or a flip of
        /// other entities, even a flip or a rotate that takes the parameter along, and is two once the distance is set, to 10
        /// too (check dyn4), or once a flip of the LINE itself is set, to either state (plugin G40OPS). Its
        /// history (ACAD_ENHANCEDBLOCKHISTORY) tells: a record of the parameter or of a grip of it, or of a table that ties it to
        /// other parameters, a lookup or the block properties table, or of one of those: of a lookup of Side and Mid and one of
        /// Mid and Run, a Side set draws the copies along Run. A parameter that stands elsewhere than the block's own counts too.
        /// </summary>
        private static HashSet<string> Arrayed(
            DxfBlockReference insert,
            Block block,
            Dictionary<string, double[]> values,
            string set
        )
        {
            var arrayed = new HashSet<string>(StringComparer.Ordinal);

            if (!block.Actions.Exists(a => a.Kind == ActionKind.Array))
            {
                return arrayed;
            }

            var nodes = new HashSet<string>(StringComparer.Ordinal) { set ?? string.Empty };

            foreach (DxfTypedValue group in History(insert)?.Data ?? new DxfTypedValue[0])
            {
                if (group.TypeCode == 1071)
                {
                    nodes.Add(group.Value.Trim());
                }
            }

            foreach (Param parameter in block.Parameters)
            {
                if (
                    nodes.Contains(parameter.BaseGrip ?? string.Empty)
                    || nodes.Contains(parameter.EndGrip ?? string.Empty)
                    || parameter.CornerGrips.Any(g => g != null && nodes.Contains(g))
                )
                {
                    nodes.Add(parameter.Id);
                }
            }

            // What one table looks up or sets, and another with it, is set together.
            var tables = block
                .Lookups.Select(l => (l.Id, Nodes: l.Table.Inputs))
                .Concat(
                    block.Sheet == null
                        ? new (string, IEnumerable<string>)[0]
                        : new[] { (block.Sheet.Id, block.Sheet.Nodes) }
                )
                .ToList();

            for (int before = 0; before < nodes.Count; )
            {
                before = nodes.Count;

                foreach ((string id, IEnumerable<string> tied) in tables)
                {
                    if (nodes.Contains(id) || tied.Any(nodes.Contains))
                    {
                        nodes.Add(id);
                        nodes.UnionWith(tied);
                    }
                }
            }

            foreach (Param parameter in block.Parameters)
            {
                if (
                    nodes.Contains(parameter.Id)
                    || !parameter.Own.Zip(values[parameter.Id], Dimensional.Same).All(same => same)
                )
                {
                    arrayed.Add(parameter.Id);
                }
            }

            // A flip set, to either state, of an entity an array copies draws that array too, at the value its parameter has,
            // as AutoCAD 2021 drew two copies along a width of 100 never set once Hand was set, to 0 as well (plugin G40OPS).
            foreach (BlockAction flip in block.Actions)
            {
                if (flip.Kind != ActionKind.Flip || !arrayed.Contains(flip.Parameter))
                {
                    continue;
                }

                foreach (BlockAction array in block.Actions)
                {
                    if (array.Kind == ActionKind.Array && array.Entities.Exists(handle => Holds(flip, handle)))
                    {
                        arrayed.Add(array.Parameter);
                    }
                }
            }

            return arrayed;
        }

        /// <summary>
        /// Adds a record to the history of grip edits the INSERT keeps (ACAD_ENHANCEDBLOCKHISTORY): the node's id (1071), a name
        /// (300, the property's, or GRIPLOC for a grip dragged) and the value, a real (40), a whole number (70), a text (1) or a
        /// point (11), as AutoCAD 2021 added Block Table1 2, Spaces 5 Spaces and Width 5400 to its Parking sample's (plugin D26).
        /// A record of the node and the name of the last one replaces it, as AutoCAD 2021 kept Width 120 alone of Width 140 and
        /// then 120, in one session or two, and one GRIPLOC of one grip dragged twice in a row, the two moves added. An INSERT
        /// of no history is
        /// given none, as AutoCAD gave none to the library's INSERTs it set, unless its block has a polar parameter or an
        /// array or a scale action: AutoCAD 2021 started the history (1070 3) at the first value set or grip dragged of a
        /// pointer, of a pointer with a linear parameter beside it, of a panel with an array and of a grid, and of a bar a scale
        /// action scales, and of no block of stretches, moves, rotates or flips alone (plugins GhDy3a and GhDb4a). A record of
        /// a grip dragged nowhere (a move of no more than 1E-12) is not kept, nor is one a grip's two drags bring back.
        /// </summary>
        private static void Remember(
            DxfBlockReference insert,
            Block block,
            string node,
            string name,
            DxfTypedValue[] value
        )
        {
            DxfDBDictionary cache =
                DxfDynamicProperties.Entry(
                    DxfDynamicProperties.Entry(insert.ExtensionDictionary, "AcDbBlockRepresentation")
                        as DxfDBDictionary,
                    "AppDataCache"
                ) as DxfDBDictionary;

            if (cache == null)
            {
                return;
            }

            if (!(DxfDynamicProperties.Entry(cache, "ACAD_ENHANCEDBLOCKHISTORY") is DxfXrecord history))
            {
                if (
                    (
                        !block.Parameters.Exists(p => p is Polar)
                        && !block.Actions.Exists(a => a.Kind == ActionKind.Array || a.Kind == ActionKind.Scale)
                    ) || (name == "GRIPLOC" && NoMove(value))
                )
                {
                    return;
                }

                cache.Add("ACAD_ENHANCEDBLOCKHISTORY", "XRECORD", b =>
                {
                    b.Group(100, "AcDbXrecord");
                    b.Group(280, "1");
                    b.Group(1070, "3");
                });
                history = (DxfXrecord)DxfDynamicProperties.Entry(cache, "ACAD_ENHANCEDBLOCKHISTORY");
            }

            var kept = new List<DxfTypedValue>(history.Data);
            int last = kept.FindLastIndex(g => g.TypeCode == 1071);

            if (
                last >= 0
                && last + 1 < kept.Count
                && string.Equals(kept[last].Value?.Trim(), node, StringComparison.Ordinal)
                && kept[last + 1].TypeCode == 300
                && string.Equals(kept[last + 1].Value?.Trim(), name, StringComparison.Ordinal)
            )
            {
                // Two drags of one grip in a row are one record, how far the grip went in all: AutoCAD 2021 kept (-90, 0, 0) of
                // the end grip taken to (0, 50) and then to (10, 0), and (40, 0, 0) of the base grip moved by 30 and then by 10.
                if (name == "GRIPLOC" && kept.Count >= last + 5)
                {
                    for (int i = 0; i < 3; i++)
                    {
                        if (
                            kept[last + 2 + i].TypeCode == value[i].TypeCode
                            && Numbers.TryRead(kept[last + 2 + i].Value, out double earlier)
                            && Numbers.TryRead(value[i].Value, out double now)
                        )
                        {
                            value[i] = new DxfTypedValue(value[i].TypeCode, Real(earlier + now));
                        }
                    }
                }

                kept.RemoveRange(last, kept.Count - last);

                // Two drags of one grip that bring it back leave no record at all: AutoCAD 2021 kept none of the base grip moved by
                // 30 and then by -30 (plugin GhDb4a).
                if (name == "GRIPLOC" && NoMove(value))
                {
                    history.SetKept(kept);
                    return;
                }
            }
            else if (name == "GRIPLOC" && NoMove(value))
            {
                // A grip dragged nowhere leaves no record: a drag of 1E-11 left one, of 9E-13 none.
                return;
            }

            kept.Add(new DxfTypedValue(1071, node));
            kept.Add(new DxfTypedValue(300, name));
            kept.AddRange(value);
            history.SetKept(kept);
        }

        /// <summary>Whether the move a GRIPLOC record keeps (its three reals) is no move: no longer than 1E-12, as AutoCAD 2021 left none of one that long (plugin GhDb4a).</summary>
        private static bool NoMove(DxfTypedValue[] value)
        {
            double sum = 0.0;

            foreach (DxfTypedValue group in value)
            {
                if (!Numbers.TryRead(group.Value, out double part))
                {
                    return false;
                }

                sum += part * part;
            }

            return Math.Sqrt(sum) <= 1E-12;
        }

        /// <summary>The value of a property the history keeps: a real (40), a whole number (70), a text (1) or a point (11, 21, 31).</summary>
        private static DxfTypedValue[] KeptValue(object value)
        {
            switch (value)
            {
                case double number:
                    return new[] { new DxfTypedValue(40, Real(number)) };
                case GeoPoint3 point:
                    return new[]
                    {
                        new DxfTypedValue(11, Real(point.X)),
                        new DxfTypedValue(21, Real(point.Y)),
                        new DxfTypedValue(31, Real(point.Z)),
                    };
                case short flag:
                    return new[] { new DxfTypedValue(70, flag.ToString(CultureInfo.InvariantCulture)) };
                default:
                    return new[] { new DxfTypedValue(1, Convert.ToString(value, CultureInfo.InvariantCulture)) };
            }
        }

        /// <summary>A whole number given as a row's index: a <see cref="short"/>, an <see cref="int"/>, a <see cref="long"/> or a <see cref="byte"/>.</summary>
        private static long Whole(object value)
        {
            switch (value)
            {
                case short s:
                    return s;
                case int i:
                    return i;
                case long l:
                    return l;
                case byte b:
                    return b;
                default:
                    throw new ArgumentException(
                        "A block properties table is set by the index of a row, a whole number; a "
                            + value.GetType().Name
                            + " is not one.",
                        nameof(value)
                    );
            }
        }

        /// <summary>A number given as a distance or an angle: a <see cref="double"/>, or a whole or other number taken as one; finite.</summary>
        private static double Number(object value)
        {
            double number;

            switch (value)
            {
                case double d:
                    number = d;
                    break;
                case float f:
                    number = f;
                    break;
                case int i:
                    number = i;
                    break;
                case long l:
                    number = l;
                    break;
                case short s:
                    number = s;
                    break;
                case decimal m:
                    number = (double)m;
                    break;
                default:
                    throw new ArgumentException(
                        "A distance or an angle is set as a number; a " + value.GetType().Name + " is not one.",
                        nameof(value)
                    );
            }

            if (!Guard.IsFinite(number))
            {
                throw new ArgumentException(
                    "A distance or an angle is set as a finite number; "
                        + number.ToString("R", CultureInfo.InvariantCulture)
                        + " is not.",
                    nameof(value)
                );
            }

            return number;
        }

        /// <summary>The state of a flip given: a whole number of 0 (not flipped) or 1 (flipped).</summary>
        private static double Flag(object value)
        {
            long flag;

            switch (value)
            {
                case short s:
                    flag = s;
                    break;
                case int i:
                    flag = i;
                    break;
                case long l:
                    flag = l;
                    break;
                case byte b:
                    flag = b;
                    break;
                default:
                    throw new ArgumentException(
                        "A flip state is set as a whole number, 0 or 1; a " + value.GetType().Name + " is not one.",
                        nameof(value)
                    );
            }

            if (flag != 0 && flag != 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(value),
                    value,
                    "A flip state is 0, not flipped, or 1, flipped."
                );
            }

            return flag;
        }

        /// <summary>An angle taken into a turn: from nought up to, not including, 2 pi.</summary>
        private static double Normal(double angle) => DxfDynamicProperties.Normal(angle);

        /// <summary>
        /// The move, in x and y, an action of a stretch or a move gives at the values given: the change of the point it follows
        /// times its distance multiplier and turned by its angle offset; for one following a base point, the move a grip gave the
        /// base point, none where the INSERT keeps it where the block has it, as a value set does not move it.
        /// </summary>
        private static double[] Change(Block block, BlockAction action, Dictionary<string, double[]> values)
        {
            if (action.Idle)
            {
                return new double[2];
            }

            Param parameter = block.Parameters.Find(p => p.Id == action.Parameter);
            return Along(block, action, values, Moves(parameter, action, values[parameter.Id]));
        }

        /// <summary>The move, in x and y, of the point an action follows, its parameter's values given: see <see cref="Change"/>.</summary>
        private static double[] Moves(Param parameter, BlockAction action, double[] now)
        {
            if (action.ByBaseX || action.ByBaseY)
            {
                // A corner of an XY parameter takes one of x and y from the base point and the other from the end point.
                double[] delta = parameter.DeltaOf(now);
                double[] back = parameter.BaseMoved(now);
                double[] end = action.ByBaseX && action.ByBaseY ? null : parameter.Moved(now);
                double x = action.ByBaseX ? back[0] + (delta == null ? 0.0 : delta[0]) : end[0];
                double y = action.ByBaseY ? back[1] + (delta == null ? 0.0 : delta[1]) : end[1];
                return x == 0.0 && y == 0.0
                    ? new double[2]
                    : action.Factored(action.Followed(parameter, new[] { x, y }));
            }

            return action.Factored(action.Followed(parameter, parameter.Moved(now)));
        }

        /// <summary>
        /// The move, in x and y, each parameter a move carries is given at the values given, by the parameter's id: the sum of
        /// the moves of the actions carrying it, each as <see cref="Change"/> gives it. A parameter carried keeps its distance,
        /// and its own actions do not follow its being carried (it does not chain them).
        /// </summary>
        private static Dictionary<string, double[]> Carried(
            Block block,
            Dictionary<string, double[]> values,
            string only = null
        )
        {
            var carried = new Dictionary<string, double[]>(StringComparer.Ordinal);

            foreach (BlockAction action in block.Actions)
            {
                if (
                    action.Carried.Count == 0
                    || (action.Kind != ActionKind.Move && action.Kind != ActionKind.Stretch)
                    || (only != null && !action.Carried.Contains(only))
                )
                {
                    continue;
                }

                double[] change = Change(block, action, values);

                foreach (string id in action.Carried)
                {
                    if (!carried.TryGetValue(id, out double[] sum))
                    {
                        sum = new double[2];
                        carried.Add(id, sum);
                    }

                    sum[0] += change[0];
                    sum[1] += change[1];
                }
            }

            return carried;
        }

        /// <summary>Whether a transform moves, turns or mirrors what it takes without stretching or skewing it.</summary>
        private static bool KeepsShape(GeoTransform3 transform)
        {
            GeoVector3 x = transform.Transform(GeoVector3.XAxis),
                y = transform.Transform(GeoVector3.YAxis),
                z = transform.Transform(GeoVector3.ZAxis);
            double slack = Tolerance.Default.EqualVector;
            return Math.Abs(x.Length - 1.0) <= slack
                && Math.Abs(y.Length - 1.0) <= slack
                && Math.Abs(z.Length - 1.0) <= slack
                && Math.Abs(x.DotProduct(y)) <= slack;
        }

        /// <summary>
        /// The ATTRIBs of the INSERT that follow their ATTDEF, told by its tag, as the actions take it from where the values
        /// before put it to where the values now put it, with what each is given in the world: the change of the ATTDEF's place
        /// in the block carried by the INSERT's placing. A move or a stretch moves it; a scale or a rotate scales or turns it
        /// about the parameter's base point, as AutoCAD 2021 scaled and turned the ATTRIBs of the library's (plugin D30, x2); a
        /// polar stretch turns it and moves it, or turns it only, as it does the ATTDEF (plugin D34, e5). An
        /// ATTRIB keeps a place the user gave it and changes by the change only. An ATTDEF not locked in the block takes no ATTRIB
        /// along, as AutoCAD 2021 left them (x1). Refused with <see cref="NotSupportedException"/> where ATTDEFs of one tag the
        /// INSERT has an ATTRIB of change apart.
        /// </summary>
        private static List<KeyValuePair<DxfAttributeReference, GeoTransform3>> Followed(
            DxfBlockReference insert,
            DxfBlockTableRecord dynamic,
            Block block,
            Dictionary<string, double[]> before,
            Dictionary<string, double[]> values
        )
        {
            var follow = new List<KeyValuePair<DxfAttributeReference, GeoTransform3>>();

            if (insert.AttributeCollection.Count == 0)
            {
                return follow;
            }

            // The change of each tag's ATTDEF, in the block: a move along x and y, or, where a scale or a rotate holds it, a
            // transformation (turned); a tag of ATTDEFs that change apart holds neither.
            var changes = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase);
            var turns = new Dictionary<string, GeoTransform3>(StringComparer.OrdinalIgnoreCase);
            var apart = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // The definitions a flip alone holds, whose ATTRIB of other words is kept readable by its own.
            var flipped = new Dictionary<string, KeyValuePair<BlockAction, DxfAttributeDefinition>>(
                StringComparer.OrdinalIgnoreCase
            );
            double slack = Tolerance.Default.EqualPoint;

            // The definitions moved and flipped whose flip changed, whose ATTRIB of other words, or reading against the
            // definition's, is kept readable by its own.
            var moved = new Dictionary<string, (List<BlockAction>, BlockAction, DxfAttributeDefinition)>(
                StringComparer.OrdinalIgnoreCase
            );

            foreach (DxfEntity entity in dynamic)
            {
                if (!(entity is DxfAttributeDefinition definition))
                {
                    continue;
                }

                var change = new double[2];
                GeoTransform3 turned = null;
                bool locked = definition.LockPositionInBlock,
                    flips = false;

                // A flip that turns the words turns the ATTRIB with them, as AutoCAD 2021 does.
                BlockAction turning = locked
                    ? block.Actions.Find(a =>
                        a.Kind == ActionKind.Flip
                        && Holds(a, entity.Handle)
                        && (Turns(Kept(block, a, before, definition)) || Turns(Kept(block, a, values, definition)))
                    )
                    : null;

                // Moved and flipped: where the moves put the words, then where the flips keep them readable from there.
                List<BlockAction> over = locked
                    ? block.Actions.FindAll(a => a.Kind == ActionKind.Flip && Holds(a, entity.Handle))
                    : null;
                List<BlockAction> under = locked
                    ? block.Actions.FindAll(a =>
                        (a.Kind == ActionKind.Move || a.Kind == ActionKind.Stretch) && Holds(a, entity.Handle)
                    )
                    : null;
                bool both =
                    locked
                    && over.Count > 0
                    && under.Count > 0
                    && over.Count + under.Count == block.Actions.Count(a => Holds(a, entity.Handle))
                    && !over.Exists(a => a.Carried.Contains(block.BasePointId));

                if (both)
                {
                    turned = MovedThenFlipped(block, under, over, values, definition)
                        .Multiply(MovedThenFlipped(block, under, over, before, definition).Inverse(Tolerance.Default));
                    bool mirrored = over.Exists(a =>
                        Transform(block, block.Parameters.Find(p => p.Id == a.Parameter), a, before) == null
                        != (Transform(block, block.Parameters.Find(p => p.Id == a.Parameter), a, values) == null)
                    );

                    if (mirrored && over.Count == 1 && !moved.ContainsKey(definition.Tag ?? string.Empty))
                    {
                        moved.Add(definition.Tag ?? string.Empty, (under, over[0], definition));
                    }
                }
                else if (turning != null)
                {
                    if (block.Actions.Exists(a => a != turning && Holds(a, entity.Handle)))
                    {
                        apart.Add(definition.Tag ?? string.Empty);
                        continue;
                    }

                    turned = Kept(block, turning, values, definition)
                        .Multiply(Kept(block, turning, before, definition).Inverse(Tolerance.Default));
                }
                else if (
                    locked
                    && block.Actions.Exists(a =>
                        ((a.Kind == ActionKind.Scale || a.Kind == ActionKind.Rotate) && Holds(a, entity.Handle))
                        || (
                            a.Kind == ActionKind.PolarStretch
                            && (
                                Holds(a, entity.Handle)
                                || a.Turned.Exists(h => DxfDatabase.SameHandle(h, entity.Handle))
                            )
                        )
                    )
                )
                {
                    GeoTransform3 now = Placed(block, entity.Handle, values);
                    GeoTransform3 then = Placed(block, entity.Handle, before);
                    turned = now.IsEqualTo(then, Exactly)
                        ? GeoTransform3.Identity
                        : now.Multiply(then.Inverse(Tolerance.Default));

                    // The ATTRIB goes by what the change does from where it stands, which where two actions do not commute
                    // is not from one set of values to the other (see OwnState). Under a polar stretch of its own definition,
                    // and in a block with an action that takes a parameter along, it is taken by the values.
                    if (
                        !turned.IsIdentity(Exactly)
                        && !block.Actions.Exists(a =>
                            a.Kind == ActionKind.PolarStretch
                                ? Holds(a, entity.Handle)
                                    || a.Turned.Exists(h => DxfDatabase.SameHandle(h, entity.Handle))
                                : a.Kind != ActionKind.Flip && a.Carried.Count > 0
                        )
                    )
                    {
                        GeoTransform3 done = Changes(block, entity.Handle, before, values);

                        if (!done.IsEqualTo(turned, Tolerance.Default))
                        {
                            turned = done;
                        }
                    }
                }
                else if (locked)
                {
                    foreach (BlockAction action in block.Actions)
                    {
                        if (
                            (action.Kind == ActionKind.Move || action.Kind == ActionKind.Stretch)
                            && Holds(action, entity.Handle)
                        )
                        {
                            double[] from = Change(block, action, before);
                            double[] to = Change(block, action, values);
                            change[0] += to[0] - from[0];
                            change[1] += to[1] - from[1];
                        }
                        else if (action.Kind == ActionKind.Flip && Holds(action, entity.Handle))
                        {
                            // A flip moves the definition where it keeps it readable (plugin D34, e5): its ATTRIB by as much.
                            GeoVector3 from = Flipped(block, action, before, definition);
                            GeoVector3 to = Flipped(block, action, values, definition);
                            change[0] += to.X - from.X;
                            change[1] += to.Y - from.Y;
                            flips |= action.Carried.Contains(block.BasePointId);
                        }
                    }

                    // What the flips hold stays about the INSERT as their lines move with the base point (check df4).
                    if (flips)
                    {
                        GeoVector3 about = Anchor(block, before) - Standing(block, before, values);
                        change[0] += about.X;
                        change[1] += about.Y;
                    }
                }

                string tag = definition.Tag ?? string.Empty;
                List<BlockAction> holding = block.Actions.FindAll(a => Holds(a, entity.Handle));

                if (
                    locked
                    && !flips
                    && holding.Count == 1
                    && holding[0].Kind == ActionKind.Flip
                    && !flipped.ContainsKey(tag)
                )
                {
                    flipped.Add(tag, new KeyValuePair<BlockAction, DxfAttributeDefinition>(holding[0], definition));
                }

                if (!changes.ContainsKey(tag) && !turns.ContainsKey(tag) && !apart.Contains(tag))
                {
                    if (turned != null)
                    {
                        turns.Add(tag, turned);
                    }
                    else
                    {
                        changes.Add(tag, change);
                    }
                }
                else if (!apart.Contains(tag))
                {
                    GeoTransform3 seen = turns.TryGetValue(tag, out GeoTransform3 kept) ? kept : null;
                    bool agree =
                        turned == null && seen == null
                            ? Math.Abs(changes[tag][0] - change[0]) <= slack
                                && Math.Abs(changes[tag][1] - change[1]) <= slack
                            : Agree(
                                seen
                                    ?? GeoTransform3.Translation(new GeoVector3(changes[tag][0], changes[tag][1], 0.0)),
                                turned ?? GeoTransform3.Translation(new GeoVector3(change[0], change[1], 0.0))
                            );

                    if (!agree)
                    {
                        changes.Remove(tag);
                        turns.Remove(tag);
                        apart.Add(tag);
                    }
                }
            }

            // A flip that moved the INSERT left the block's own place where it was: a turn is about its point there (check df4).
            GeoTransform3 placing = insert.BlockTransform.Multiply(
                GeoTransform3.Translation(Anchor(block, before).Negate())
            );
            GeoPoint3 origin = placing.Transform(new GeoPoint3(0, 0, 0));

            foreach (DxfAttributeReference attribute in insert.AttributeCollection)
            {
                string tag = attribute.Tag ?? string.Empty;

                if (apart.Contains(tag))
                {
                    throw new NotSupportedException(
                        "The block "
                            + dynamic.Name
                            + " has attribute definitions of the tag "
                            + attribute.Tag
                            + " that its actions move apart: the INSERT's attribute of that tag has no one move to follow, and is not set."
                    );
                }

                if (
                    moved.TryGetValue(tag, out (List<BlockAction>, BlockAction, DxfAttributeDefinition) over)
                    && (
                        !string.Equals(attribute.TextString, over.Item3.TextString, StringComparison.Ordinal)
                        || ReadsBack(attribute, over.Item3, placing)
                    )
                    && OwnMovedFlip(block, over.Item1, over.Item2, before, values, attribute, placing)
                        is GeoTransform3 carried
                )
                {
                    follow.Add(new KeyValuePair<DxfAttributeReference, GeoTransform3>(attribute, carried));
                }
                else if (
                    flipped.TryGetValue(tag, out KeyValuePair<BlockAction, DxfAttributeDefinition> by)
                    && (
                        !string.Equals(attribute.TextString, by.Value.TextString, StringComparison.Ordinal)
                        || ReadsBack(attribute, by.Value, placing)
                    )
                    && OwnFlip(block, by.Key, before, values, attribute, placing) is GeoTransform3 own
                )
                {
                    follow.Add(new KeyValuePair<DxfAttributeReference, GeoTransform3>(attribute, own));
                }
                else if (turns.TryGetValue(tag, out GeoTransform3 turned))
                {
                    if (!turned.IsIdentity(Exactly))
                    {
                        follow.Add(
                            new KeyValuePair<DxfAttributeReference, GeoTransform3>(
                                attribute,
                                placing.Multiply(turned).Multiply(placing.Inverse(Tolerance.Default))
                            )
                        );
                    }
                }
                else if (changes.TryGetValue(tag, out double[] change) && (change[0] != 0.0 || change[1] != 0.0))
                {
                    follow.Add(
                        new KeyValuePair<DxfAttributeReference, GeoTransform3>(
                            attribute,
                            GeoTransform3.Translation(
                                origin.GetVectorTo(placing.Transform(new GeoPoint3(change[0], change[1], 0.0)))
                            )
                        )
                    );
                }
            }

            return follow;
        }

        /// <summary>
        /// What a flip turned on or off gives an ATTRIB of an INSERT by its own words, as AutoCAD 2021 keeps it readable
        /// (check df4 and G6): "ABCDABCDAB" of a definition "ABCD" mirrored about its own ink. Null where the flip did not
        /// change, the line moved while flipped, or the library does not say where the ATTRIB stands.
        /// </summary>
        private static GeoTransform3 OwnFlip(
            Block block,
            BlockAction flip,
            Dictionary<string, double[]> before,
            Dictionary<string, double[]> values,
            DxfAttributeReference attribute,
            GeoTransform3 placing
        )
        {
            Param line = block.Parameters.Find(p => p.Id == flip.Parameter);
            GeoTransform3 was = Transform(block, line, flip, before);
            GeoTransform3 now = Transform(block, line, flip, values);

            if ((was == null) == (now == null))
            {
                return null;
            }

            GeoTransform3 world = placing.Multiply(now ?? was).Multiply(placing.Inverse(Tolerance.Default));
            return attribute.Readable(world);
        }

        /// <summary>
        /// Whether an ATTRIB reads against the way its INSERT carries the baseline of its definition, as AutoCAD 2021 makes
        /// one of an INSERT scaled by (1, -1): a flip keeps it readable about its own words, not the definition's.
        /// </summary>
        private static bool ReadsBack(
            DxfAttributeReference attribute,
            DxfAttributeDefinition definition,
            GeoTransform3 placing
        )
        {
            GeoVector3 carried = placing.Transform(definition.Baseline());
            return carried.DotProduct(attribute.Baseline()) < -(1.0 - Tolerance.Default.EqualVector) * carried.Length;
        }

        /// <summary>The move of the block's moves and stretches of an attribute definition at the values given.</summary>
        private static GeoTransform3 MovedBy(Block block, List<BlockAction> moves, Dictionary<string, double[]> values)
        {
            double x = 0.0,
                y = 0.0;

            foreach (BlockAction action in moves)
            {
                double[] change = Change(block, action, values);
                x += change[0];
                y += change[1];
            }

            return GeoTransform3.Translation(new GeoVector3(x, y, 0.0));
        }

        /// <summary>
        /// Where the values given put an attribute definition its moves and stretches take and its flips then mirror, each
        /// keeping the words readable where the moves put them, as <see cref="Act"/> works the anonymous block.
        /// </summary>
        private static GeoTransform3 MovedThenFlipped(
            Block block,
            List<BlockAction> moves,
            List<BlockAction> flips,
            Dictionary<string, double[]> values,
            DxfAttributeDefinition definition
        )
        {
            GeoTransform3 by = MovedBy(block, moves, values);
            var copy = (DxfAttributeDefinition)definition.Clone();
            copy.TransformBy(by);

            foreach (BlockAction flip in flips)
            {
                GeoTransform3 kept = Kept(block, flip, values, copy);
                copy.TransformBy(kept);
                by = kept.Multiply(by);
            }

            return by;
        }

        /// <summary>
        /// What a flip turned on or off and the moves before it give an ATTRIB of an INSERT by its own words: moved as the
        /// moves take the words, flipped or unflipped where it then stands, as <see cref="OwnFlip"/> does.
        /// </summary>
        private static GeoTransform3 OwnMovedFlip(
            Block block,
            List<BlockAction> moves,
            BlockAction flip,
            Dictionary<string, double[]> before,
            Dictionary<string, double[]> values,
            DxfAttributeReference attribute,
            GeoTransform3 placing
        )
        {
            Param line = block.Parameters.Find(p => p.Id == flip.Parameter);
            GeoTransform3 was = Transform(block, line, flip, before);
            GeoTransform3 now = Transform(block, line, flip, values);
            GeoTransform3 unplacing = placing.Inverse(Tolerance.Default);
            GeoTransform3 World(GeoTransform3 local) => placing.Multiply(local).Multiply(unplacing);
            GeoTransform3 move = World(
                MovedBy(block, moves, values).Multiply(MovedBy(block, moves, before).Inverse(Tolerance.Default))
            );
            var copy = (DxfAttributeReference)attribute.Clone();

            // Turned off, it is flipped back where it stands and then moved; turned on, moved and then flipped.
            if (now == null)
            {
                GeoTransform3 back = copy.Readable(World(was));
                return back == null ? null : move.Multiply(back);
            }

            copy.TransformBy(move);
            GeoTransform3 flipped = copy.Readable(World(now));
            return flipped == null ? null : flipped.Multiply(move);
        }

        /// <summary>Whether an action works on an entity of the block: among its entities, or, of a stretch, among those it holds.</summary>
        private static bool Holds(BlockAction action, string handle) =>
            action.Entities.Exists(h => DxfDatabase.SameHandle(h, handle))
            || (action.Kind == ActionKind.Stretch && action.Held.Exists(h => DxfDatabase.SameHandle(h.Key, handle)));

        /// <summary>
        /// What the actions of the block give an entity of one point at the values given, in the order of the graph, as
        /// <see cref="Act"/> works them out: a stretch and a move move it, a scale scales it and a rotate turns it about the
        /// parameter's base point, and a polar stretch turns it about the parameter's base point and moves it along the
        /// parameter's line where it holds it, and turns it alone where it turns it only (<see cref="PolarStretch"/>).
        /// </summary>
        private static GeoTransform3 Placed(Block block, string handle, Dictionary<string, double[]> values)
        {
            GeoTransform3 placed = GeoTransform3.Identity;

            foreach (BlockAction action in block.Actions)
            {
                bool turnedOnly =
                    action.Kind == ActionKind.PolarStretch
                    && !Holds(action, handle)
                    && action.Turned.Exists(h => DxfDatabase.SameHandle(h, handle));

                if (!Holds(action, handle) && !turnedOnly)
                {
                    continue;
                }

                GeoTransform3 step;

                if (action.Kind == ActionKind.PolarStretch)
                {
                    step = ((Polar)block.Parameters.Find(p => p.Id == action.Parameter)).Turned(
                        values[action.Parameter],
                        turnedOnly
                    );
                }
                else if (action.Kind == ActionKind.Stretch)
                {
                    double[] change = Change(block, action, values);
                    step = GeoTransform3.Translation(new GeoVector3(change[0], change[1], 0.0));
                }
                else if (
                    action.Kind == ActionKind.Move
                    || action.Kind == ActionKind.Scale
                    || action.Kind == ActionKind.Rotate
                )
                {
                    step = Transform(block, block.Parameters.Find(p => p.Id == action.Parameter), action, values);
                }
                else
                {
                    step = null;
                }

                if (step != null)
                {
                    placed = step.Multiply(placed);
                }
            }

            return placed;
        }

        /// <summary>Whether two transformations agree: the origin carried within the point tolerance, the axes within the vector tolerance of <see cref="Tolerance.Default"/>.</summary>
        private static bool Agree(GeoTransform3 a, GeoTransform3 b)
        {
            var origin = new GeoPoint3(0, 0, 0);

            if (!a.Transform(origin).IsEqualTo(b.Transform(origin), Tolerance.Default))
            {
                return false;
            }

            foreach (GeoVector3 axis in new[] { GeoVector3.XAxis, GeoVector3.YAxis, GeoVector3.ZAxis })
            {
                if (!a.Transform(axis).IsEqualTo(b.Transform(axis), Tolerance.Default))
                {
                    return false;
                }
            }

            return true;
        }

        private static void NameUnreadOf(DxfBlockTableRecord dynamic)
        {
            List<string> names = dynamic.File.UnreadEntityNames(dynamic.Handle);

            if (names == null)
            {
                return;
            }

            var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);

            foreach (string name in names)
            {
                counts.TryGetValue(name, out int count);
                counts[name] = count + 1;
            }

            GeometryHelperLog.Warn(
                "Entities of the DWG that are not read are not in the reshaped block "
                    + dynamic.Name
                    + ": "
                    + string.Join(
                        ", ",
                        counts.Select(pair => pair.Key + " " + pair.Value.ToString(CultureInfo.InvariantCulture))
                    )
                    + "."
            );
        }

        /// <summary>
        /// Makes the INSERT place the block worked out at the values given: its anonymous block filled anew where no other INSERT
        /// places it, else a new one (always a new one where asked, as <see cref="UpdateAnonymous"/> asks), the solution of its
        /// constraints written into it where there is one; then its representation data and cache written. The node set, which
        /// the history keeps only after this, counts for its arrays (see <see cref="Arrayed"/>); null where none is.
        /// </summary>
        private static void Write(
            DxfBlockReference insert,
            DxfBlockTableRecord dynamic,
            Block block,
            Dictionary<string, double[]> values,
            string state,
            Dictionary<string, string> labels,
            Dictionary<string, object> users,
            DxfBlockConstraints.Solution solution,
            bool fresh,
            string set,
            List<OwnOffset> offsets = null
        )
        {
            DxfFile file = insert.Item.File;
            DxfDatabase database = file.Database;
            DxfBlockTableRecord anonymous = insert.AnonymousBlockTableRecord;

            RefuseByOrder(dynamic, block, values, state);

            // A HATCH that cannot follow its reshaped boundary is refused before anything is written.
            TryBoundaries(dynamic, block, values, state, solution);

            // The anonymous block is the INSERT's own where no other INSERT places it.
            bool own = anonymous != null && !fresh && file.PlacedOnlyBy(anonymous, insert);
            Queue<DxfBlockTableRecord> spare = null;

            if (own)
            {
                HashSet<string> pictures = file.OwnPicturesOf(anonymous, dynamic);

                foreach (DxfEntity entity in new List<DxfEntity>(anonymous))
                {
                    entity.Erase();
                }

                // A copy of a network the anonymous block held names the entities just erased.
                DxfBlockConstraints.Release(anonymous);
                spare = file.SparePictures(pictures);
            }
            else
            {
                anonymous = new DxfBlockTableRecord
                {
                    Name = database.BlockTable.FreeAnonymousName("*U"),
                    MadeFlags = 1,
                    Origin = dynamic.Origin,
                };

                if (file.Supports(1015))
                {
                    anonymous.Units = dynamic.Units;
                }

                database.BlockTable.AddAnonymous(anonymous);
                anonymous.XData = new[]
                {
                    new DxfTypedValue(1001, "AcDbBlockRepBTag"),
                    new DxfTypedValue(1070, "1"),
                    new DxfTypedValue(1005, dynamic.Handle),
                };

                // What a DWG holds of the definition and is not read cannot be copied into the new block.
                NameUnreadOf(dynamic);
            }

            var sources = new List<DxfEntity>(dynamic);
            IReadOnlyList<DxfEntity> copies = database.WblockCloneObjects(sources, anonymous);
            var copyOf = new Dictionary<string, DxfEntity>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < sources.Count && i < copies.Count; i++)
            {
                copyOf[sources[i].Handle] = copies[i];
            }

            // Before anything moves a copy: an action moves the picture of the dimension it moves.
            DxfFile.SettlePictures(dynamic, anonymous, spare);

            // AutoCAD 2021 places each attribute definition of its copy anew, by its default value as a block's are placed,
            // where the block's own may still stand by its tag: its Elevation sample's VIEWNUMBER, centred, stands at -10.848
            // in the block and at -0.939 in the copy.
            foreach (DxfEntity copy in copies)
            {
                (copy as DxfAttributeDefinition)?.Realign();
            }

            // The constraints are solved first and the actions worked on what they give, as AutoCAD 2021 gave its Window sample
            // the same lines for DoorWidth 1200 set before Flip Window and after it (plugin D27).
            solution?.Write(Own(dynamic), copyOf);
            Act(block, values, copyOf);

            foreach (OwnOffset off in offsets ?? Enumerable.Empty<OwnOffset>())
            {
                if (off.Added == null && !off.Erased)
                {
                    Keep(copies[off.Index], off);
                }
            }

            // A dimension that names no block is a dimension of the block's constraints, which AutoCAD keeps hidden in its own
            // anonymous copies (Parking's six read as hidden, plugin D26b): its copy, which keeps no tie to the constraint, is
            // hidden, as AutoCAD 2021 then read it, where it drew one left shown.
            foreach (DxfEntity copy in copies)
            {
                if (copy is DxfDimension dimension && dimension.PictureName.Length == 0)
                {
                    copy.Visible = false;
                }
            }

            if (block.Visibility != null)
            {
                State shown = block.Visibility.States.Find(s => s.Name == state) ?? block.Visibility.States[0];

                foreach (string handle in block.Visibility.Governed)
                {
                    if (copyOf.TryGetValue(handle, out DxfEntity copy))
                    {
                        copy.Visible = shown.Shown.Contains(handle) && !DxfBlockVisibility.IsConstruction(copy);
                    }
                }
            }

            FollowBoundaries(block, state, sources, copyOf, dynamic.Name);
            Copy(block, values, Arrayed(insert, block, values, set), copyOf, database, anonymous, spare);

            // What the anonymous block held that the definition does not give, and what it had erased.
            foreach (OwnOffset off in offsets ?? Enumerable.Empty<OwnOffset>())
            {
                if (off.Erased)
                {
                    copies[off.Index].Erase();
                }
                else if (off.Added != null)
                {
                    if (off.Index >= 0 && block.Visibility?.Governed.Contains(sources[off.Index].Handle) == true)
                    {
                        off.Added.Visible = copies[off.Index].Visible;
                    }

                    anonymous.AppendEntity(off.Added);
                }
            }

            // Those no dimension copied took, as of the columns an array no longer draws.
            foreach (DxfBlockTableRecord picture in spare ?? Enumerable.Empty<DxfBlockTableRecord>())
            {
                picture.Remove();
            }
            GeoVector3 anchor = Anchor(block, values);

            if (!Still(anchor))
            {
                GeoTransform3 to = GeoTransform3.Translation(anchor.Negate());

                foreach (DxfEntity entity in anonymous)
                {
                    entity.TransformBy(to);
                }
            }

            // The anonymous block holds a copy of the block's network at the values set, as AutoCAD 2021 gives its own, through
            // which alone it solves the constraints again at a value set later (plugin D27b).
            block.Constraints?.Copy(anonymous, Own(dynamic), copyOf, Drawn(block, values, users), Held(block, users));

            if (!ReferenceEquals(insert.BlockTableRecord, anonymous))
            {
                insert.BlockTableRecord = anonymous;
            }

            Cache(insert, dynamic, block, values, state, labels, users);

            // The block the INSERT keeps was written anew, its own record maybe not: the extents grow by it all the same.
            file.GrowLater(insert.Item);
        }

        /// <summary>
        /// The values of the variables the constraint parameters drive, by the variables' names: each parameter's distance
        /// as AutoCAD 2021 takes a value into a variable (<see cref="DxfBlockConstraints.Rounded"/>), as it solved Height
        /// 612.3456789012345 of its Fluorescent sample at 612.345678901 (plugin D27b).
        /// </summary>
        private static Dictionary<string, double> Given(
            Block block,
            Dictionary<string, double[]> values,
            Dictionary<string, object> users
        )
        {
            var given = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

            foreach (Param parameter in block.Parameters)
            {
                if (parameter is Dimensional dimensional && dimensional.Dimension != null)
                {
                    double now = values[parameter.Id][0];
                    given[dimensional.Dimension.Variable] = DxfBlockConstraints.Rounded(
                        dimensional.Angular ? now * 180.0 / Math.PI : now
                    );
                }
            }

            // The numbers of the user parameters, which only an expression reads.
            if (block.Constraints?.HasExpressions == true)
            {
                foreach (User user in block.Users)
                {
                    string name = block.Constraints.NameOf(user.Variable);

                    if (
                        name != null
                        && !block.Constraints.Expressed(name)
                        && (users.TryGetValue(user.Id, out object now) ? now : user.Own) is double number
                    )
                    {
                        given[name] = DxfBlockConstraints.Rounded(number);
                    }
                }
            }

            return given;
        }

        /// <summary>
        /// <see cref="Given"/> for the network a representation keeps, each length as its geometry has it where that is not
        /// the twelve digits: a line 176.2980430974774 long that nothing moved, or that the solver left 3.3E-10 off them,
        /// had a variable of 176.298043097, which AutoCAD 2021 dropped with its dependencies as it read the drawing.
        /// </summary>
        private static Dictionary<string, double> Drawn(
            Block block,
            Dictionary<string, double[]> values,
            Dictionary<string, object> users
        )
        {
            Dictionary<string, double> given = Given(block, values, users);

            foreach (Param parameter in block.Parameters)
            {
                if (parameter is Dimensional dimensional && dimensional.Dimension != null && !dimensional.Angular)
                {
                    double drawn = dimensional.Measured;
                    double off = Math.Abs(drawn - given[dimensional.Dimension.Variable]);

                    // Within rounding the value set stands, as 121; farther, the value is not met by the geometry at all.
                    if (off > 1E-11 && off <= 1E-8 * Math.Max(1.0, drawn))
                    {
                        given[dimensional.Dimension.Variable] = drawn;
                    }
                }
            }

            return given;
        }

        /// <summary>
        /// Works out again, at the values now, the constraint parameters and the user parameters whose variables are expressions:
        /// AutoCAD 2021 kept each read only and followed it, Height of <c>Width*0.5</c> going to 80 with Width set to 160.
        /// </summary>
        private static void Work(Block block, Dictionary<string, double[]> values, Dictionary<string, object> users)
        {
            if (block.Constraints?.HasExpressions != true)
            {
                return;
            }

            Dictionary<string, double> given = Given(block, values, users);

            foreach (string name in given.Keys.Where(block.Constraints.Expressed).ToList())
            {
                given.Remove(name);
            }

            Dictionary<string, double> worked = block.Constraints.Work(given);

            foreach (Param parameter in block.Parameters)
            {
                if (
                    parameter is Dimensional dimensional
                    && dimensional.Dimension != null
                    && block.Constraints.Expressed(dimensional.Dimension.Variable)
                )
                {
                    var now = (double[])values[parameter.Id].Clone();
                    double value = worked[dimensional.Dimension.Variable];
                    now[0] = dimensional.Angular ? Normal(value * Math.PI / 180.0) : value;
                    values[parameter.Id] = now;
                }
            }

            foreach (User user in block.Users)
            {
                string name = block.Constraints.NameOf(user.Variable);

                if (name != null && !user.IsText && block.Constraints.Expressed(name))
                {
                    users[user.Id] = worked[name];
                }
            }
        }

        /// <summary>The values of the user parameters, by the handles of their variables: each the value set, else the block's own.</summary>
        private static Dictionary<string, object> Held(Block block, Dictionary<string, object> users)
        {
            var held = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

            foreach (User user in block.Users)
            {
                if (user.Variable != null)
                {
                    held[user.Variable] = users.TryGetValue(user.Id, out object given) ? given : user.Own;
                }
            }

            return held;
        }

        /// <summary>The block's own entities, by their handles.</summary>
        private static Dictionary<string, DxfEntity> Own(DxfBlockTableRecord dynamic)
        {
            var own = new Dictionary<string, DxfEntity>(StringComparer.OrdinalIgnoreCase);

            foreach (DxfEntity entity in dynamic)
            {
                own[entity.Handle] = entity;
            }

            return own;
        }

        /// <summary>
        /// The constraints an INSERT stands at, those of the block it places, from where AutoCAD 2021 solves a value set next;
        /// null where they are not its own any more, or an action takes what they tie, as a flip's mirrors them.
        /// </summary>
        private static DxfBlockConstraints StandsAt(
            DxfBlockReference insert,
            DxfBlockTableRecord dynamic,
            Block block
        ) =>
            block.Constraints == null
            || block.Actions.Exists(a => block.Constraints.Ties(a.Entities.Concat(a.Held.Select(h => h.Key))))
                ? null
            : insert.BlockTableRecord == null || ReferenceEquals(insert.BlockTableRecord, dynamic) ? block.Constraints
            : DxfBlockConstraints.Of(insert.BlockTableRecord);

        /// <summary>
        /// Solves the block's constraints at the distances its constraint parameters have now, as
        /// <see cref="DxfBlockConstraints.Solve"/> says, before anything is written, its ties to the block's entities checked;
        /// each parameter given its two points as the solution places them. Null where every constraint parameter keeps the
        /// block's own distance, the copies then left as the block has them. The parameters being set are given by their
        /// nodes, in their order (<paramref name="set"/>), and the constraints the INSERT stands at as <see cref="StandsAt"/>
        /// gives them (<paramref name="from"/>), null where they are not known.
        /// </summary>
        private static DxfBlockConstraints.Solution Solve(
            Block block,
            Dictionary<string, double[]> values,
            Dictionary<string, object> users,
            DxfBlockTableRecord dynamic,
            List<string> set = null,
            DxfBlockConstraints from = null
        )
        {
            List<Param> dimensions = block.Parameters.FindAll(p => p is Dimensional);

            // An action that takes some of what a constraint ties: AutoCAD 2021 works the constraints out again after it, as a
            // circle 30 from the end of the line of its Tag sample went with that end.
            foreach (BlockAction action in block.Actions)
            {
                Param parameter = block.Parameters.Find(p => p.Id == action.Parameter);

                if (
                    block.Constraints != null
                    && action.Kind != ActionKind.Flip
                    && action.Kind != ActionKind.Array
                    && parameter != null
                    && !parameter.Own.Zip(values[parameter.Id], Dimensional.Same).All(same => same)
                    && block.Constraints.Parts(action.Entities.Concat(action.Held.Select(h => h.Key)))
                )
                {
                    throw new NotSupportedException(
                        "An action of the block "
                            + dynamic.Name
                            + " moves some of what a constraint ties and leaves the rest, and AutoCAD 2021 works the constraints out again after it, which the library does not."
                    );
                }
            }

            // A user parameter an expression reads may move a dimensional constraint that no constraint parameter drives.
            bool typed =
                block.Constraints?.HasExpressions == true
                && block.Users.Exists(u => users.TryGetValue(u.Id, out object now) && !Equals(now, u.Own));

            if (from == null && !typed && !dimensions.Exists(p => !Dimensional.Same(p.Own[0], values[p.Id][0])))
            {
                return null;
            }

            // A parameter that drives nothing the constraints hold, as one whose geometry was erased, keeps no other from its value.
            if (
                block.Constraints == null
                || dimensions.Exists(p =>
                    ((Dimensional)p).Dimension == null && !Dimensional.Same(p.Own[0], values[p.Id][0])
                )
            )
            {
                throw new NotSupportedException(
                    "A constraint parameter of the block "
                        + dynamic.Name
                        + " drives no dimensional constraint the library reads in the block's associative network."
                );
            }

            dimensions.RemoveAll(p => ((Dimensional)p).Dimension == null);
            var bases = new Dictionary<string, GeoPoint3>(StringComparer.OrdinalIgnoreCase);

            foreach (Param parameter in dimensions)
            {
                bases[((Dimensional)parameter).Dimension.Variable] = parameter.Base;
            }

            DxfBlockConstraints.Solution solution = block.Constraints.Solve(
                Given(block, values, users),
                bases,
                set?.ConvertAll(id => (dimensions.Find(p => p.Id == id) as Dimensional)?.Dimension.Variable)
                    .FindAll(name => name != null),
                from,
                dimensions
                    .FindAll(p => Dimensional.Same(p.Own[0], values[p.Id][0]))
                    .ConvertAll(p => ((Dimensional)p).Dimension.Variable),
                placed: true
            );

            if (solution == null)
            {
                return null;
            }

            solution.Write(Own(dynamic), null);

            foreach (Param parameter in dimensions)
            {
                var dimensional = (Dimensional)parameter;
                GeoPoint3 basePoint,
                    endPoint;

                if (dimensional.Angular)
                {
                    block.Constraints.PlacesAngle(
                        dimensional.Dimension,
                        solution,
                        dimensional.Vertex,
                        dimensional.Base,
                        dimensional.End,
                        out GeoPoint3 vertex,
                        out basePoint,
                        out endPoint
                    );
                    dimensional.PlacedVertex = vertex;
                }
                else
                {
                    block.Constraints.Places(
                        dimensional.Dimension,
                        solution,
                        dimensional.Base,
                        dimensional.End,
                        out basePoint,
                        out endPoint
                    );
                }

                dimensional.PlacedBase = basePoint;
                dimensional.PlacedEnd = endPoint;
            }

            return solution;
        }

        /// <summary>
        /// Works the actions out on the copies, in the order of the graph: the stretches in a row first summed point by point
        /// and then applied, as <see cref="Stretch"/> says; a move, a scale, a rotation and a flip applied to each entity whole,
        /// but an attribute definition not locked in the block, which a stretch alone moves. An action whose parameter keeps
        /// the block's own value leaves its entities as they are. Arrays are worked out after them all (<see cref="Copy"/>).
        /// </summary>
        /// <summary>The actions of the block in the order they work on its entities.</summary>
        private static List<BlockAction> Ordered(Block block)
        {
            // The flips after the rest, which they mirror: each action they hold works on the block's own shape first.
            var ordered = new List<BlockAction>(block.Actions.FindAll(a => a.Kind != ActionKind.Flip));
            ordered.AddRange(block.Actions.FindAll(a => a.Kind == ActionKind.Flip));

            // A rotate or a scale that takes a parameter along works after that parameter's own actions, on what they made.
            foreach (BlockAction turn in block.Actions)
            {
                if (turn.Kind == ActionKind.Rotate || turn.Kind == ActionKind.Scale)
                {
                    int last = ordered.FindLastIndex(a => turn.Carried.Contains(a.Parameter));

                    if (last > ordered.IndexOf(turn))
                    {
                        ordered.Insert(last + 1, turn);
                        ordered.Remove(turn);
                    }
                }
            }

            return ordered;
        }

        private static void Act(Block block, Dictionary<string, double[]> values, Dictionary<string, DxfEntity> copyOf)
        {
            var stretches = new List<BlockAction>();

            foreach (BlockAction action in Ordered(block))
            {
                if (action.Kind == ActionKind.Array)
                {
                    continue;
                }

                if (action.Kind == ActionKind.Stretch)
                {
                    stretches.Add(action);
                    continue;
                }

                Stretch(block, stretches, values, copyOf);
                stretches.Clear();

                if (action.Kind == ActionKind.PolarStretch)
                {
                    PolarStretch((Polar)block.Parameters.Find(p => p.Id == action.Parameter), action, values, copyOf);
                    continue;
                }

                GeoTransform3 transform = Transform(
                    block,
                    block.Parameters.Find(p => p.Id == action.Parameter),
                    action,
                    values
                );

                if (transform == null)
                {
                    continue;
                }

                // An attribute definition not locked in the block stays, as AutoCAD 2021 left one of a move, a scale and a rotate
                // (plugin D30, x1).
                foreach (string handle in action.Entities)
                {
                    if (
                        copyOf.TryGetValue(handle, out DxfEntity copy)
                        && !(copy is DxfAttributeDefinition definition && !definition.LockPositionInBlock)
                    )
                    {
                        copy.TransformBy(
                            action.Kind == ActionKind.Flip && copy is DxfAttributeDefinition flipped
                                ? Readable(flipped, transform)
                                : transform
                        );
                    }
                }
            }

            Stretch(block, stretches, values, copyOf);
        }

        /// <summary>
        /// Works the constraints and the actions out on loose copies where the block has a HATCH that follows other entities, so
        /// that one <see cref="FollowBoundaries"/> refuses is refused before the drawing is touched.
        /// </summary>
        private static void TryBoundaries(
            DxfBlockTableRecord dynamic,
            Block block,
            Dictionary<string, double[]> values,
            string state,
            DxfBlockConstraints.Solution solution
        )
        {
            var own = new List<DxfEntity>(dynamic);
            var followed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (DxfEntity entity in own)
            {
                if (entity is DxfHatch hatch && hatch.Associative)
                {
                    foreach (List<string> loop in hatch.LoopSources())
                    {
                        if (loop.Count > 0)
                        {
                            followed.Add(hatch.Handle);
                            followed.UnionWith(loop);
                        }
                    }
                }
            }

            if (followed.Count == 0)
            {
                return;
            }

            var copyOf = new Dictionary<string, DxfEntity>(StringComparer.OrdinalIgnoreCase);

            foreach (DxfEntity entity in own)
            {
                // A solution of constraints writes every entity they hold, none of which is an attribute definition.
                if (followed.Contains(entity.Handle) || (solution != null && !(entity is DxfAttributeDefinition)))
                {
                    copyOf[entity.Handle] = entity.Clone();
                }
            }

            solution?.Write(Own(dynamic), copyOf);
            Act(block, values, copyOf);
            FollowBoundaries(block, state, own, copyOf, dynamic.Name);
        }

        /// <summary>
        /// Makes each associative HATCH follow the objects its loops follow, as AutoCAD 2021 made its loops anew of them whatever
        /// the actions did to the HATCH: a SOLID hatch of a rectangle 100 by 50 whose left edge is stretched 50 fills 150 by 50,
        /// and one moved without its rectangle, or without its island, stays on it. Each loop by itself: one that moved, turned,
        /// mirrored or scaled as one figure with what it follows stays as the actions left it, one whose objects stand still is
        /// that of the block, and of any other each point goes where the point of the LINEs and polylines went that it stood on
        /// and each arc is the polyline's; a loop with an edge that is none of theirs is refused.
        /// </summary>
        private static void FollowBoundaries(
            Block block,
            string state,
            IReadOnlyList<DxfEntity> own,
            IReadOnlyDictionary<string, DxfEntity> copyOf,
            string name
        )
        {
            var originals = new Dictionary<string, DxfEntity>(StringComparer.OrdinalIgnoreCase);

            foreach (DxfEntity entity in own)
            {
                originals[entity.Handle] = entity;
            }

            foreach (DxfEntity entity in own)
            {
                if (
                    !(entity is DxfHatch hatch && hatch.Associative)
                    || !copyOf.TryGetValue(hatch.Handle, out DxfEntity made)
                    || !(made is DxfHatch copy)
                )
                {
                    continue;
                }

                List<List<string>> loops = hatch.LoopSources();

                for (int i = 0; i < loops.Count; i++)
                {
                    var before = new Figure();
                    var after = new Figure();

                    foreach (string handle in loops[i])
                    {
                        if (
                            originals.TryGetValue(handle, out DxfEntity source)
                            && copyOf.TryGetValue(handle, out DxfEntity now)
                        )
                        {
                            before.Add(source);
                            after.Add(now);
                        }
                    }

                    if (before.Points.Count == 0)
                    {
                        continue;
                    }

                    bool still = before.IsAt(after);
                    int points = before.Points.Count;
                    before.Add(hatch, i);
                    after.Add(copy, i);

                    if (still ? before.IsAt(after) : before.MovedTo(after))
                    {
                        continue;
                    }

                    GeoVector3 up = hatch.Normal;
                    bool taken =
                        up.X == 0.0
                        && up.Y == 0.0
                        && up.Z > 0.0
                        && copy.Normal.IsEqualTo(up, Tolerance.Default)
                        && (
                            still
                                ? copy.TakeLoop(i, hatch, null, null)
                                : before.Outlines(points)
                                    && copy.TakeLoop(
                                        i,
                                        hatch,
                                        point => before.Went(after, points, point),
                                        (from, to, bulge) => before.Bent(after, from, to, bulge)
                                    )
                        );

                    // A HATCH the visibility state hides is drawn by none: left as it is where it cannot follow.
                    if (!taken && !Hides(block, state, hatch.Handle))
                    {
                        throw new NotSupportedException(
                            "A HATCH of the block "
                                + name
                                + " follows entities the values reshape, and its loop is not one the library makes anew: it makes anew a loop of lines or a polyline whose points are those of the LINEs and polylines it follows."
                        );
                    }
                }
            }
        }

        /// <summary>Whether the visibility state hides an entity of the block.</summary>
        private static bool Hides(Block block, string state, string handle) =>
            block.Visibility != null
            && block.Visibility.Governed.Contains(handle)
            && !(block.Visibility.States.Find(s => s.Name == state) ?? block.Visibility.States[0]).Shown.Contains(
                handle
            );

        /// <summary>
        /// Refuses values at which AutoCAD 2021 draws an entity the state shows from where the INSERT's earlier sets left it,
        /// which the values do not tell (review of dyn2). An entity a polar stretch turns and a move takes: an arrow turned by
        /// 0.6 and then moved 30 down stands 30 down, and one moved first turns with the 30, its start 16.94 aside; a polar
        /// stretch that lengthens alone gives one result in either order. A HATCH moved without the rectangle it follows, which a
        /// stretch takes: on the rectangle where it was moved first, 30 above it where it was moved last. And a leader whose note an action takes without it, or
        /// a stretch takes at all: AutoCAD lays its end by the note anew, at 161.91 for 131.91 where a stretch took both by 30.
        /// </summary>
        private static void RefuseByOrder(
            DxfBlockTableRecord dynamic,
            Block block,
            Dictionary<string, double[]> values,
            string state
        )
        {
            bool Takes(BlockAction action, string handle) =>
                Holds(action, handle)
                || (
                    action.Kind == ActionKind.PolarStretch
                    && (
                        action.Turned.Exists(h => DxfDatabase.SameHandle(h, handle))
                        || action.Held.Exists(h => DxfDatabase.SameHandle(h.Key, handle))
                    )
                );

            Param Of(BlockAction action) => block.Parameters.Find(p => p.Id == action.Parameter);

            // What the actions do at the values, but for the arrays: they copy what the others made.
            List<BlockAction> working = block.Actions.FindAll(a =>
            {
                switch (a.Kind)
                {
                    case ActionKind.Array:
                        return false;
                    case ActionKind.Stretch:
                        return Change(block, a, values).Any(d => d != 0.0);
                    case ActionKind.PolarStretch:
                        return ((Polar)Of(a)).Turned(values[a.Parameter], false) != null;
                    default:
                        return Transform(block, Of(a), a, values) != null;
                }
            });

            foreach (BlockAction polar in working)
            {
                if (
                    polar.Kind != ActionKind.PolarStretch
                    || ((Polar)Of(polar)).Turned(values[polar.Parameter], true) == null
                )
                {
                    continue;
                }

                if (
                    working.Exists(a =>
                        a.Kind == ActionKind.Move
                        && dynamic.Any(e =>
                            Takes(a, e.Handle) && Takes(polar, e.Handle) && !Hides(block, state, e.Handle)
                        )
                    )
                )
                {
                    throw new NotSupportedException(
                        "The block "
                            + dynamic.Name
                            + " turns by the polar parameter "
                            + ((Polar)Of(polar)).AngleName
                            + " an entity a move takes too, and AutoCAD 2021 draws it by which of the two was set first, which the INSERT does not tell: set one of them back to the block's own value first."
                    );
                }
            }

            if (working.Count == 0)
            {
                return;
            }

            foreach (DxfHatch hatch in dynamic.OfType<DxfHatch>())
            {
                List<string> followed = hatch.Associative
                    ? hatch.LoopSources().SelectMany(l => l).ToList()
                    : new List<string>();
                List<BlockAction> on = working.FindAll(a =>
                    followed.Count > 0 && (Takes(a, hatch.Handle) || followed.Exists(h => Takes(a, h)))
                );

                if (
                    on.Count > 1
                    && on.Exists(a =>
                        a.Kind != ActionKind.Stretch && Takes(a, hatch.Handle) && !followed.TrueForAll(h => Takes(a, h))
                    )
                    && !Hides(block, state, hatch.Handle)
                )
                {
                    throw new NotSupportedException(
                        "An action of the block "
                            + dynamic.Name
                            + " takes a HATCH without the entities it follows while another acts on either, and AutoCAD 2021 draws it by which of the two was set first, which the INSERT does not tell: set one of them back to the block's own value first."
                    );
                }
            }

            foreach (DxfEntity entity in dynamic)
            {
                if (
                    !(entity is DxfLeader leader)
                    || string.IsNullOrEmpty(leader.AnnotationHandle)
                    || Hides(block, state, leader.Handle)
                )
                {
                    continue;
                }

                string note = leader.AnnotationHandle;

                if (
                    working.Exists(a =>
                        a.Kind == ActionKind.Stretch
                            ? Takes(a, note)
                            : Takes(a, note) != Takes(a, leader.Handle)
                                && dynamic.Any(e => DxfDatabase.SameHandle(e.Handle, note))
                    )
                )
                {
                    throw new NotSupportedException(
                        "An action of the block "
                            + dynamic.Name
                            + " takes a leader or its note without the other, or stretches them both, and AutoCAD 2021 lays the end of the leader by the note anew, which the library does not work out."
                    );
                }
            }
        }

        /// <summary>What tells the shape and the place of the objects a loop of a HATCH follows, and of the loop.</summary>
        private sealed class Figure
        {
            /// <summary>The segments of the LINEs and polylines: the indices of their two points and their bulge.</summary>
            private readonly List<(int From, int To, double Bulge)> _segments = new List<(int, int, double)>();

            // The radii, and the bulges as they are seen from above.
            private readonly List<double> _radii = new List<double>();
            private readonly List<double> _bulges = new List<double>();

            // Whether every object is a LINE or a polyline lying flat.
            private bool _outlined = true;

            internal List<GeoPoint3> Points { get; } = new List<GeoPoint3>();

            internal void Add(DxfEntity entity)
            {
                _outlined &= entity is DxfLine || entity is DxfPolyline;
                int first = Points.Count;

                switch (entity)
                {
                    case DxfLine line:
                        Points.Add(line.StartPoint);
                        Points.Add(line.EndPoint);
                        _segments.Add((first, first + 1, 0.0));
                        break;
                    case DxfPolyline polyline:
                        int count = polyline.NumberOfVertices;
                        _outlined &= DxfBlockTableRecord.Flat(polyline.Normal);

                        for (int i = 0; i < count; i++)
                        {
                            double bulge = polyline.GetBulgeAt(i) * (polyline.Normal.Z < 0.0 ? -1.0 : 1.0);
                            Points.Add(polyline.GetPoint3dAt(i));
                            _bulges.Add(bulge);

                            if (polyline.Closed || i + 1 < count)
                            {
                                _segments.Add((first + i, first + (i + 1) % count, bulge));
                            }
                        }

                        break;
                    case DxfArc arc:
                        Points.Add(arc.StartPoint);
                        Points.Add(arc.GetPointAtParameter((arc.StartParam + arc.EndParam) / 2.0));
                        Points.Add(arc.EndPoint);
                        _radii.Add(arc.Radius);
                        break;
                    case DxfCircle circle:
                        Points.Add(circle.Center);
                        _radii.Add(circle.Radius);
                        break;
                    case DxfEllipse ellipse:
                        Points.Add(ellipse.Center);
                        Points.Add(ellipse.Center + ellipse.MajorAxis);
                        break;
                    case DxfSpline spline:
                        for (int i = 0; i < spline.NumControlPoints; i++)
                        {
                            Points.Add(spline.GetControlPointAt(i));
                        }

                        break;
                    case DxfBlockReference insert:
                        GeoTransform3 placed = insert.BlockTransform;
                        Points.Add(placed.Transform(new GeoPoint3(0, 0, 0)));
                        Points.Add(placed.Transform(new GeoPoint3(1, 0, 0)));
                        Points.Add(placed.Transform(new GeoPoint3(0, 1, 0)));
                        break;
                    default:
                        Points.AddRange(DxfBlockTableRecord.StretchPoints(entity, false) ?? new List<GeoPoint3>());
                        break;
                }
            }

            /// <summary>Adds a loop of a HATCH, in world coordinates.</summary>
            internal void Add(DxfHatch hatch, int loop)
            {
                GeoVector3 normal = hatch.Normal;
                var bulges = new List<double>();
                Points.AddRange(
                    hatch
                        .LoopPoints(loop, _radii, bulges)
                        .Select(p => DxfEntity.OcsToWorld(normal, new GeoPoint3(p.X, p.Y, 0.0)))
                );
                _bulges.AddRange(bulges.Select(b => normal.Z < 0.0 ? -b : b));
            }

            /// <summary>Whether another figure of the same objects stands where this one does.</summary>
            internal bool IsAt(Figure other) =>
                Alike(other)
                && Same(_radii, other._radii, 1.0, Tolerance.Default.EqualPoint)
                && Same(_bulges, other._bulges, 1.0, Tolerance.Default.EqualVector)
                && Points.Zip(other.Points, (a, b) => a.IsEqualTo(b, Tolerance.Default)).All(same => same);

            /// <summary>
            /// Whether another figure of the same objects is this one moved, turned, mirrored or scaled: each point as far from
            /// three of them, taken far apart, as before, by one factor, which the radii keep too, and the bulges all as they were
            /// or all to the other side.
            /// </summary>
            internal bool MovedTo(Figure other)
            {
                if (
                    !Alike(other)
                    || !(
                        Same(_bulges, other._bulges, 1.0, Tolerance.Default.EqualVector)
                        || Same(_bulges, other._bulges, -1.0, Tolerance.Default.EqualVector)
                    )
                )
                {
                    return false;
                }

                int b = 0,
                    c = 0;

                for (int i = 1; i < Points.Count; i++)
                {
                    b = Points[0].DistanceTo(Points[i]) > Points[0].DistanceTo(Points[b]) ? i : b;
                }

                double Off(int i) => (Points[i] - Points[0]).CrossProduct(Points[b] - Points[0]).Length;

                for (int i = 1; i < Points.Count; i++)
                {
                    c = Off(i) > Off(c) ? i : c;
                }

                double span = Points[0].DistanceTo(Points[b]);
                double scale =
                    span > Tolerance.Default.EqualPoint ? other.Points[0].DistanceTo(other.Points[b]) / span : 1.0;

                for (int i = 0; i < Points.Count; i++)
                {
                    foreach (int anchor in new[] { 0, b, c })
                    {
                        if (
                            Math.Abs(
                                other.Points[i].DistanceTo(other.Points[anchor])
                                    - scale * Points[i].DistanceTo(Points[anchor])
                            ) > Tolerance.Default.EqualPoint
                        )
                        {
                            return false;
                        }
                    }
                }

                return Same(_radii, other._radii, scale, Tolerance.Default.EqualPoint);
            }

            /// <summary>
            /// Whether the loop, its points those from <paramref name="loop"/> on, may be the outline of the objects: they are
            /// LINEs and polylines lying flat, each of whose points is one of the loop's.
            /// </summary>
            internal bool Outlines(int loop) =>
                _outlined && Points.Take(loop).All(p => Points.Skip(loop).Any(q => At(p, new GeoPoint2(q.X, q.Y))));

            /// <summary>
            /// Where a point of the loop goes: where the point of the objects went that it stands on; null where it stands on
            /// none, or on two that part.
            /// </summary>
            internal GeoPoint2? Went(Figure after, int count, GeoPoint2 point)
            {
                GeoPoint2? found = null;

                for (int i = 0; i < count; i++)
                {
                    if (At(Points[i], point))
                    {
                        var to = new GeoPoint2(after.Points[i].X, after.Points[i].Y);

                        if (found != null && !found.Value.IsEqualTo(to, Tolerance.Default))
                        {
                            return null;
                        }

                        found = to;
                    }
                }

                return found;
            }

            /// <summary>
            /// The bulge an edge of the loop takes: that of the segment of the objects it runs along, either way; null where
            /// one between its points has another bulge and none its own, or it is an arc and runs along none.
            /// </summary>
            internal double? Bent(Figure after, GeoPoint2 from, GeoPoint2 to, double bulge)
            {
                bool other = Math.Abs(bulge) > Tolerance.Default.EqualVector;

                for (int i = 0; i < _segments.Count; i++)
                {
                    (int a, int b, double own) = _segments[i];

                    for (double way = 1.0; way > -2.0; way -= 2.0)
                    {
                        if (At(Points[way > 0.0 ? a : b], from) && At(Points[way > 0.0 ? b : a], to))
                        {
                            if (Math.Abs(way * own - bulge) <= Tolerance.Default.EqualVector)
                            {
                                return way * after._segments[i].Bulge;
                            }

                            other = true;
                        }
                    }
                }

                return other ? (double?)null : bulge;
            }

            private bool Alike(Figure other) =>
                Points.Count == other.Points.Count
                && _radii.Count == other._radii.Count
                && _bulges.Count == other._bulges.Count;

            private static bool Same(List<double> a, List<double> b, double scale, double tolerance) =>
                a.Zip(b, (x, y) => Math.Abs(scale * x - y) <= tolerance).All(same => same);

            private static bool At(GeoPoint3 point, GeoPoint2 at) =>
                Math.Abs(point.X - at.X) <= Tolerance.Default.EqualPoint
                && Math.Abs(point.Y - at.Y) <= Tolerance.Default.EqualPoint;
        }

        /// <summary>Whether a flip and another action give one result in either order, at any values.</summary>
        private static bool Commutes(Param line, BlockAction flip, Block block, BlockAction action)
        {
            if (line == null)
            {
                return false;
            }

            Param parameter = block.Parameters.Find(p => p.Id == action.Parameter);
            string what =
                action.Kind == ActionKind.Move ? "move"
                : action.Kind == ActionKind.Stretch ? "stretch"
                : action.Kind == ActionKind.Scale ? "scale"
                : action.Kind == ActionKind.Rotate ? "turn"
                : null;

            return parameter != null
                && DxfDynamicBlockWriter.Commutes(
                    DxfDynamicBlockWriter.Mirror(line.Base, line.End),
                    what,
                    action.Pivot(parameter),
                    parameter is Linear linear ? new GeoVector3(linear.UnitX, linear.UnitY, 0.0) : (GeoVector3?)null,
                    action.Offset
                );
        }

        /// <summary>
        /// Whether a move or a stretch carries the reflection line of a flip across itself: one along the line leaves it where it
        /// is, as a move by the width carries a flip about a line along the width.
        /// </summary>
        private static bool MovesLine(Block block, BlockAction flip, BlockAction action) =>
            (action.Kind == ActionKind.Move || action.Kind == ActionKind.Stretch)
            && action.Carried.Contains(flip.Parameter)
            && !Commutes(block.Parameters.Find(p => p.Id == flip.Parameter), flip, block, action);

        /// <summary>
        /// How far the stretches and the flips that hold the block's base point parameter take the block's origin at the values
        /// given, nought where none holds it. AutoCAD 2021 keeps that point at the INSERT: it draws the anonymous block and the saved records
        /// that far back, and moves the INSERT by what a flip set takes the point, as it did with its Door sample, whose INSERT
        /// of width 750 stands at x 750 once Hinge is flipped, and stays there when its width is set to 900. It is the origin
        /// wherever the parameter stands: a door of a Base Point at (100, 50) moved by 750 too. Refused with
        /// <see cref="NotSupportedException"/> where the parameter holds a point of its own (1012) or the block an origin other
        /// than nought, for which AutoCAD moved the INSERT otherwise, and where the flip's line moves and the flip leaves an
        /// entity: AutoCAD drew what the flip leaves where the INSERT's earlier sets had put it, not from its values (check df4).
        /// </summary>
        private static GeoVector3 Anchor(Block block, Dictionary<string, double[]> values)
        {
            GeoTransform3 mirrored = block.BasePointId == null ? null : Mirrors(block, values, block.BasePointId);
            GeoVector3 shift = BaseShift(block, values);

            if (mirrored == null && shift.X == 0.0 && shift.Y == 0.0)
            {
                return new GeoVector3(0.0, 0.0, 0.0);
            }

            if (block.BaseRefused != null)
            {
                throw new NotSupportedException(block.BaseRefused);
            }

            // With the line where the block has it, the INSERT goes by what the flip takes the base point, and what the flip
            // leaves stays where it was: the door of a real drawing, flipped.
            foreach (BlockAction flip in block.LineRefused)
            {
                bool moved =
                    mirrored != null
                    && block.Actions.Exists(a =>
                        MovesLine(block, flip, a)
                        && Array.Exists(Change(block, a, values), by => Math.Abs(by) > Tolerance.Default.EqualPoint)
                    );

                if (moved)
                {
                    throw new NotSupportedException(
                        "A flip of the block "
                            + block.Name
                            + " moves its base point about a line another parameter has moved, and leaves an entity of the block, which AutoCAD 2021 drew where the INSERT's earlier sets had put it: the library does not work it out. Set that parameter back first."
                    );
                }
            }

            var origin = new GeoPoint3(0.0, 0.0, 0.0);
            GeoPoint3 at = origin + shift;
            return origin.GetVectorTo(mirrored?.Transform(at) ?? at);
        }

        /// <summary>
        /// How far the stretches that hold the block's base point move it at the values given, the block unflipped. Refused with
        /// <see cref="NotSupportedException"/> where a flip set mirrors the stretch's parameter and not the point, or the point
        /// and not the parameter, across the move: AutoCAD 2021 then moved the INSERT and drew the block by which of the two was
        /// set first (review of dyn2).
        /// </summary>
        private static GeoVector3 BaseShift(Block block, Dictionary<string, double[]> values)
        {
            double x = 0.0,
                y = 0.0;
            GeoTransform3 mirrored = null;

            foreach (BlockAction stretch in block.Actions)
            {
                if (stretch.MovesBase)
                {
                    double[] change = Change(block, stretch, values);
                    var by = new GeoVector3(change[0], change[1], 0.0);
                    mirrored = mirrored ?? OrIdentity(Mirrors(block, values, block.BasePointId));

                    if (
                        !mirrored
                            .Transform(by)
                            .IsEqualTo(
                                OrIdentity(Mirrors(block, values, stretch.Parameter)).Transform(by),
                                Tolerance.Default
                            )
                    )
                    {
                        throw new NotSupportedException(
                            "A flip of the block "
                                + block.Name
                                + " mirrors the base point or the parameter of the stretch that moves it, without the other, and AutoCAD 2021 then places the INSERT by which of the two was set first: the library does not work it out. Set the flip or the stretch's parameter back first."
                        );
                    }

                    x += change[0];
                    y += change[1];
                }
            }

            return new GeoVector3(x, y, 0.0);
        }

        /// <summary>The <see cref="Anchor"/> of values set, the flips as they were before.</summary>
        private static GeoVector3 Standing(
            Block block,
            Dictionary<string, double[]> before,
            Dictionary<string, double[]> values
        )
        {
            var unflipped = new Dictionary<string, double[]>(values, StringComparer.Ordinal);

            foreach (Param parameter in block.Parameters)
            {
                if (parameter is Mirror)
                {
                    unflipped[parameter.Id] = before[parameter.Id];
                }
            }

            return Anchor(block, unflipped);
        }

        /// <summary>Whether a vector moves nothing, within the point tolerance.</summary>
        private static bool Still(GeoVector3 by) => by.Length <= Tolerance.Default.EqualPoint;

        /// <summary>What the rotates and the scales that take the parameter of a node along do to it at the values given; null where none does.</summary>
        private static GeoTransform3 Turns(
            Block block,
            Dictionary<string, double[]> values,
            string node,
            Predicate<BlockAction> of = null
        )
        {
            GeoTransform3 turned = null;

            foreach (BlockAction turn in block.Actions)
            {
                if (
                    (turn.Kind == ActionKind.Rotate || turn.Kind == ActionKind.Scale)
                    && turn.Carried.Contains(node)
                    && block.Parameters.Exists(p => p.Id == node)
                    && (of == null || of(turn))
                )
                {
                    GeoTransform3 by = Transform(
                        block,
                        block.Parameters.Find(p => p.Id == turn.Parameter),
                        turn,
                        values
                    );

                    if (by != null)
                    {
                        turned = turned == null ? by : by.Multiply(turned);
                    }
                }
            }

            return turned;
        }

        /// <summary>
        /// The third point of a rotation parameter's record, its plane's normal, as long as the scales that take the
        /// parameter along make it: AutoCAD 2021 kept, of an arrow scaled by 1.5, the plane (0, 0, -1.5).
        /// </summary>
        private static void LengthenPlane(List<KeyValuePair<int, string>> groups, GeoTransform3 turned)
        {
            double factor = turned
                .Transform(new GeoPoint3(0, 0, 0))
                .GetVectorTo(turned.Transform(new GeoPoint3(1, 0, 0)))
                .Length;
            int z = -1;

            for (int i = 0, points = 0; points < 3 && i < groups.Count; i++)
            {
                if (groups[i].Key == 30)
                {
                    z = ++points == 3 ? i : -1;
                }
            }

            if (z >= 0)
            {
                groups[z] = new KeyValuePair<int, string>(30, Real(factor * Numbers.Parse(groups[z].Value)));
            }
        }

        /// <summary>
        /// The move of the point a move follows where a rotate or a scale takes its parameter along and the parameter chains
        /// its actions (see <see cref="BlockAction.Fires"/>): the turn then runs the move, which goes from the block's own point
        /// to where the turned one shows, as AutoCAD 2021 moved the symbol of its Elevation sample, its attributes upright. A
        /// point that does not chain them leaves the move as its value gives it (see <see cref="Block.KeepsTurns"/>).
        /// </summary>
        private static double[] Along(
            Block block,
            BlockAction action,
            Dictionary<string, double[]> values,
            double[] move
        )
        {
            Param parameter = block.Parameters.Find(p => p.Id == action.Parameter);
            GeoTransform3 turned =
                action.Kind == ActionKind.Move && parameter is Spot
                    ? Turns(block, values, parameter.Id, turn => turn.Fires.Contains(parameter.Id))
                    : null;

            if (turned == null)
            {
                return move;
            }

            GeoPoint3 at = turned.Transform(
                new GeoPoint3(parameter.Base.X + move[0], parameter.Base.Y + move[1], parameter.Base.Z)
            );
            return new[] { at.X - parameter.Base.X, at.Y - parameter.Base.Y };
        }

        /// <summary>
        /// The transformation the values given give the parameter or the action of a node by the flips that hold it, and a
        /// parameter by the rotates and the scales that take it along (see <see cref="Block.TurnsAlong"/>); null where none
        /// moves it. The block's actions work from where the node is without it, and an INSERT shows it, saves it and takes a
        /// value of it where it puts it.
        /// </summary>
        private static GeoTransform3 Mirrors(Block block, Dictionary<string, double[]> values, string node)
        {
            GeoTransform3 mirrored = Turns(block, values, node);

            // A point a move carries goes by the move before it is turned or mirrored; other parameters are saved moved by
            // their own records (see Carried).
            if (
                block.Parameters.Find(p => p.Id == node) is Spot spot
                && !block.Actions.Exists(a => a.Pushed.Contains(spot))
                && Carried(block, values).TryGetValue(node, out double[] shift)
                && (shift[0] != 0.0 || shift[1] != 0.0)
            )
            {
                GeoTransform3 moved = GeoTransform3.Translation(new GeoVector3(shift[0], shift[1], 0.0));
                mirrored = mirrored == null ? moved : mirrored.Multiply(moved);
            }

            foreach (BlockAction flip in block.Actions)
            {
                if (flip.Kind == ActionKind.Flip && flip.Carried.Contains(node))
                {
                    GeoTransform3 mirror = Transform(
                        block,
                        block.Parameters.Find(p => p.Id == flip.Parameter),
                        flip,
                        values
                    );

                    if (mirror != null)
                    {
                        mirrored = mirrored == null ? mirror : mirror.Multiply(mirrored);
                    }
                }
            }

            return mirrored;
        }

        /// <summary>
        /// A position in the block's coordinates as a flip or a turn holding the parameter shows it: an INSERT shows, and takes,
        /// the position of a point parameter a flip holds where the flip mirrors it, while the block's actions work from where
        /// it is unflipped.
        /// </summary>
        private static void Show(Block block, Dictionary<string, double[]> values, Param spot, GeoVector3 about)
        {
            GeoTransform3 mirrored = Mirrors(block, values, spot.Id);

            if (mirrored == null)
            {
                return;
            }

            double[] now = values[spot.Id];
            GeoPoint3 at = mirrored.Transform(new GeoPoint3(now[0], now[1], spot.Base.Z));
            now[0] = at.X - about.X;
            now[1] = at.Y - about.Y;
        }

        /// <summary>
        /// Back from where a position is shown (see <see cref="Show"/>) to where the block's actions work from. What shows it
        /// may itself go by the position, as where the point's move takes along the parameter a scale that takes the point
        /// along works about: a bubble 0.2025 from that base point, scaled by 1.5, read 0.4465 for 0.4802. It goes by it in a
        /// straight line, so the position that shows as given is solved for.
        /// </summary>
        private static void Unshow(Block block, Dictionary<string, double[]> values, Param spot, GeoVector3 about)
        {
            double[] now = values[spot.Id];
            double x = now[0],
                y = now[1];
            GeoTransform3 mirrored = Mirrors(block, values, spot.Id);

            if (mirrored == null || !mirrored.TryGetInverse(out GeoTransform3 back, Tolerance.Default))
            {
                return;
            }

            GeoPoint3 at = back.Transform(new GeoPoint3(x + about.X, y + about.Y, spot.Base.Z));
            now[0] = at.X;
            now[1] = at.Y;

            // How far from the given position the values of a point unshown are shown.
            GeoVector3 Off(double px, double py)
            {
                now[0] = px;
                now[1] = py;
                GeoTransform3 by = Mirrors(block, values, spot.Id);
                GeoPoint3 shown = new GeoPoint3(px, py, spot.Base.Z);
                shown = by?.Transform(shown) ?? shown;
                return new GeoVector3(shown.X - about.X - x, shown.Y - about.Y - y, 0.0);
            }

            GeoVector3 off = Off(at.X, at.Y);

            if (Still(off))
            {
                return;
            }

            GeoVector3 u = Off(at.X + 1.0, at.Y) - off,
                v = Off(at.X, at.Y + 1.0) - off;
            double det = u.X * v.Y - u.Y * v.X;

            if (Math.Abs(det) <= Tolerance.Default.EqualVector)
            {
                throw new NotSupportedException(
                    "The block "
                        + block.Name
                        + " is set so that where a point parameter is shown does not tell where it stands, what turns it going by it: the library does not work it out. Reset the INSERT."
                );
            }

            now[0] = at.X - (off.X * v.Y - off.Y * v.X) / det;
            now[1] = at.Y - (u.X * off.Y - u.Y * off.X) / det;
        }

        /// <summary>
        /// The records of a parameter a flip holds, mirrored as AutoCAD 2021 wrote them: every point, and the direction after
        /// the two points of a parameter turned up where one mirror or three have mirrored it.
        /// </summary>
        private static KeyValuePair<string, List<KeyValuePair<int, string>>> Mirrored(
            KeyValuePair<string, List<KeyValuePair<int, string>>> record,
            GeoTransform3 mirrored
        )
        {
            var groups = new List<KeyValuePair<int, string>>(record.Value);
            bool reflects = mirrored.GetDeterminant() < 0.0;
            int point = 0;

            for (int i = 0; i + 2 < groups.Count; i++)
            {
                if (groups[i].Key != 10)
                {
                    continue;
                }

                double x = Numbers.Parse(groups[i].Value),
                    y = Numbers.Parse(groups[i + 1].Value),
                    z = Numbers.Parse(groups[i + 2].Value);

                if (point++ == 2)
                {
                    groups[i + 2] = new KeyValuePair<int, string>(30, Real(reflects ? -z : z));
                    continue;
                }

                GeoPoint3 at = mirrored.Transform(new GeoPoint3(x, y, z));
                groups[i] = new KeyValuePair<int, string>(10, Real(at.X));
                groups[i + 1] = new KeyValuePair<int, string>(20, Real(at.Y));
                groups[i + 2] = new KeyValuePair<int, string>(30, Real(at.Z));
            }

            // The record of a flip parameter's grip, of no point, says before the state (its last) whether the grip is mirrored.
            if (point == 0 && reflects)
            {
                groups[groups.Count - 2] = new KeyValuePair<int, string>(70, "1");
            }

            return new KeyValuePair<string, List<KeyValuePair<int, string>>>(record.Key, groups);
        }

        /// <summary>How far a flip at the values given moves an attribute definition of the block, as <see cref="Readable"/> moves it; nought where it is not flipped.</summary>
        private static GeoVector3 Flipped(
            Block block,
            BlockAction flip,
            Dictionary<string, double[]> values,
            DxfAttributeDefinition definition
        )
        {
            GeoTransform3 mirror = Transform(block, block.Parameters.Find(p => p.Id == flip.Parameter), flip, values);
            return mirror == null
                ? new GeoVector3(0.0, 0.0, 0.0)
                : Readable(definition, mirror).Transform(new GeoPoint3(0.0, 0.0, 0.0)).ToVector();
        }

        /// <summary>Why a flip does not work out the words of an attribute definition they cannot be measured of.</summary>
        internal static string Unmeasured(DxfAttributeDefinition definition) =>
            definition.IsMTextAttributeDefinition
                ? "is of several lines, which the library does not flip, though AutoCAD does: it does not measure the words of one, by which a flip keeps them readable."
                : "has words the drawing's fonts do not measure, by which a flip keeps them readable: the font of its text style is not found where DxfDatabase.FontSearchPath says, or the words are written backwards or upside down.";

        /// <summary>
        /// The move a flip gives an attribute definition, which AutoCAD 2021 keeps readable, the box of its words mirrored
        /// (<see cref="DxfDBText.Readable"/>); refused where the drawing's fonts do not measure it or the flip does not mirror
        /// it across its baseline.
        /// </summary>
        private static GeoTransform3 Readable(DxfAttributeDefinition definition, GeoTransform3 mirror)
        {
            GeoTransform3 by = definition.Readable(mirror);

            if (by == null)
            {
                throw new NotSupportedException(
                    "A flip mirrors the attribute definition "
                        + definition.Tag
                        + ", whose words the drawing's fonts do not measure, or in a way the library does not work out: it does not say where AutoCAD keeps it readable."
                );
            }

            return by;
        }

        /// <summary>The move, or the turn and move, a flip at the values given gives an attribute definition of the block; none where it is not flipped.</summary>
        private static GeoTransform3 Kept(
            Block block,
            BlockAction flip,
            Dictionary<string, double[]> values,
            DxfAttributeDefinition definition
        )
        {
            GeoTransform3 mirror = Transform(block, block.Parameters.Find(p => p.Id == flip.Parameter), flip, values);
            return mirror == null ? GeoTransform3.Identity : Readable(definition, mirror);
        }

        /// <summary>Whether a transformation turns what it moves.</summary>
        private static bool Turns(GeoTransform3 transform) =>
            !transform.Transform(new GeoVector3(1.0, 0.0, 0.0)).IsEqualTo(new GeoVector3(1.0, 0.0, 0.0), Exactly);

        /// <summary>
        /// What an action of a kind does to its entities at the parameter's value: a move by the change of the point it follows,
        /// times its distance multiplier and turned by its angle offset; a scale about the base point by the distance over the
        /// block's own; a turn about the base point by the angle less the block's own; a mirror about the reflection line where
        /// flipped; null where it changes nothing.
        /// </summary>
        /// <summary>
        /// The point a scale or a rotate works about: the parameter's base point, or its independent one moved by the moves that
        /// carry the action, those before it in the graph only unless all are asked, as they have moved what it works on by then.
        /// </summary>
        private static GeoPoint3 PivotNow(
            Block block,
            BlockAction action,
            Param parameter,
            Dictionary<string, double[]> values,
            bool all
        )
        {
            GeoPoint3 pivot = action.Pivot(parameter);

            // The base point of a linear measured from its middle goes back by half as its distance grows.
            if (MovesPivot(action, parameter))
            {
                double[] back = parameter.BaseMoved(values[parameter.Id]);
                pivot = new GeoPoint3(pivot.X + back[0], pivot.Y + back[1], pivot.Z);
            }

            // The base point of a parameter a move carries goes with it, and the pivot with the base point.
            if (
                action.Independent == null
                && Carried(block, values, parameter.Id).TryGetValue(parameter.Id, out double[] shift)
            )
            {
                pivot = new GeoPoint3(pivot.X + shift[0], pivot.Y + shift[1], pivot.Z);
            }

            foreach (BlockAction move in block.Actions)
            {
                if (move == action && !all)
                {
                    break;
                }

                if (move.Pivots.Contains(action.Id))
                {
                    double[] change = Change(block, move, values);
                    pivot = new GeoPoint3(pivot.X + change[0], pivot.Y + change[1], pivot.Z);
                }
            }

            return pivot;
        }

        /// <summary>Whether the point a scale works about goes with its parameter's value: the base point of a linear measured from its middle, the scale's base point dependent.</summary>
        private static bool MovesPivot(BlockAction action, Param parameter) =>
            action.Kind == ActionKind.Scale && action.Independent == null && parameter is Linear { Middle: true };

        private static GeoTransform3 Transform(
            Block block,
            Param parameter,
            BlockAction action,
            Dictionary<string, double[]> values
        )
        {
            double[] now = values[parameter.Id];

            switch (action.Kind)
            {
                case ActionKind.Move:
                    double[] move = Moves(parameter, action, now);

                    // A move that follows its point goes by where the flip shows the point, turned and factored as any move.
                    if (action.FollowsFlip && Mirrors(block, values, parameter.Id) is GeoTransform3 flipped)
                    {
                        double[] raw = parameter.Moved(now);
                        GeoPoint3 point = flipped.Transform(parameter.Base + new GeoVector3(raw[0], raw[1], 0.0));
                        move = action.Factored(new[] { point.X - parameter.Base.X, point.Y - parameter.Base.Y });
                    }

                    move = Along(block, action, values, move);
                    return move[0] == 0.0 && move[1] == 0.0
                        ? null
                        : GeoTransform3.Translation(new GeoVector3(move[0], move[1], 0.0));
                case ActionKind.Scale:
                    double factor = now[0] / parameter.Own[0];
                    return factor == 1.0
                        ? null
                        : GeoTransform3.Scaling(PivotNow(block, action, parameter, values, false), factor);
                case ActionKind.Rotate:
                    double angle = now[0] - parameter.Own[0];

                    // A turn that takes the flip's line along is worked after the flip, the other way round where the flip
                    // mirrors its parameter: the two give what the flip after the turn gives, and AutoCAD 2021 turned what
                    // the flip leaves the other way (Elevation sample).
                    if (
                        block.Actions.Exists(flip =>
                            flip.Kind == ActionKind.Flip
                            && flip.Carried.Contains(action.Parameter)
                            && action.Carried.Contains(flip.Parameter)
                            && values[flip.Parameter][0] == 1.0
                        )
                    )
                    {
                        angle = -angle;
                    }

                    // A turn a hair off none, as an angle read back from its saved points is, turns nothing: an attribute
                    // turned by it is placed anew.
                    return Math.Abs(angle) <= Tolerance.Default.EqualVector
                        ? null
                        : GeoTransform3.RotationAxis(
                            PivotNow(block, action, parameter, values, false),
                            new GeoVector3(0, 0, 1),
                            angle
                        );
                default:
                    if (now[0] != 1.0)
                    {
                        return null;
                    }

                    // A move that carries the flip parameter carries its reflection line, as AutoCAD 2021 moved the lines of its
                    // Door sample with Width (check df4).
                    GeoPoint3 on = Carried(block, values).TryGetValue(parameter.Id, out double[] shift)
                        ? new GeoPoint3(parameter.Base.X + shift[0], parameter.Base.Y + shift[1], parameter.Base.Z)
                        : parameter.Base;
                    GeoVector3 along = parameter.Base.GetVectorTo(parameter.End);
                    return GeoTransform3.Mirror(new GeoPlane3(on, new GeoVector3(-along.Y, along.X, 0.0)));
            }
        }

        /// <summary>
        /// Moves the points of the copies each stretch holds by its parameter's change: the end point now less the block's own,
        /// in x and y, times the stretch's distance multiplier and turned by its angle offset; a point held by several stretches
        /// moves by them all. A line moves its start or end, a polyline its vertex; an entity of one point moves whole; an arc
        /// held by both ends moves whole, by one end has that end moved, as <see cref="Bend"/> says. An entity a stretch lists
        /// and names no point of moves whole too, but for an attribute definition not locked in the block: so AutoCAD's Block
        /// Editor lists a HATCH whose boundary alone is in the frame, and AutoCAD 2021 moved its pattern and seed points with
        /// the edge, and a line, a circle and a text listed so by 30 with W 130 (review of dyn2).
        /// </summary>
        private static void Stretch(
            Block block,
            List<BlockAction> stretches,
            Dictionary<string, double[]> values,
            Dictionary<string, DxfEntity> copyOf,
            Dictionary<string, double[]> from = null,
            GeoTransform3 over = null
        )
        {
            // The moves of each entity's points, by the entity's handle and the point's index; summed in the order of the graph.
            var moves = new Dictionary<string, SortedDictionary<int, double[]>>(StringComparer.OrdinalIgnoreCase);
            var order = new List<string>();

            foreach (BlockAction stretch in stretches)
            {
                double[] change = Change(block, stretch, values);
                double dx = change[0];
                double dy = change[1];

                // From values given, only what the stretch's own parameter changed since them.
                if (from != null)
                {
                    var was = new Dictionary<string, double[]>(values, StringComparer.Ordinal)
                    {
                        [stretch.Parameter] = from[stretch.Parameter],
                    };
                    double[] done = Change(block, stretch, was);
                    dx -= done[0];
                    dy -= done[1];

                    // The move of a flipped entity is flipped with it.
                    GeoVector3 gone = over.Transform(new GeoVector3(dx, dy, 0.0));
                    dx = gone.X;
                    dy = gone.Y;
                }

                foreach (KeyValuePair<string, List<int>> held in stretch.Held)
                {
                    if (!moves.TryGetValue(held.Key, out SortedDictionary<int, double[]> points))
                    {
                        points = new SortedDictionary<int, double[]>();
                        moves.Add(held.Key, points);
                        order.Add(held.Key);
                    }

                    foreach (int index in held.Value)
                    {
                        if (!points.TryGetValue(index, out double[] move))
                        {
                            move = new double[2];
                            points.Add(index, move);
                        }

                        move[0] += dx;
                        move[1] += dy;
                    }
                }

                foreach (string handle in stretch.Entities)
                {
                    if ((dx != 0.0 || dy != 0.0) && copyOf.TryGetValue(handle, out DxfEntity listed))
                    {
                        listed.TransformBy(GeoTransform3.Translation(new GeoVector3(dx, dy, 0.0)));
                    }
                }
            }

            foreach (string handle in order)
            {
                if (!copyOf.TryGetValue(handle, out DxfEntity copy))
                {
                    continue;
                }

                List<double> chords = copy is DxfPolyline bowed ? Chords(bowed) : null;

                if (copy is DxfArc arc)
                {
                    moves[handle].TryGetValue(0, out double[] start);
                    moves[handle].TryGetValue(1, out double[] end);

                    Bend(arc, start ?? new double[2], end ?? new double[2]);
                    continue;
                }

                if (copy is DxfWipeout wipeout)
                {
                    Reshape(wipeout, moves[handle]);
                    continue;
                }

                foreach (KeyValuePair<int, double[]> move in moves[handle])
                {
                    if (copy is DxfLeader leader)
                    {
                        GeoPoint3 at = leader.VertexAt(move.Key);
                        leader.SetVertexAt(move.Key, new GeoPoint3(at.X + move.Value[0], at.Y + move.Value[1], at.Z));
                    }
                    else if (copy is DxfPolyline2d heavy)
                    {
                        // In the plane of a polyline whose normal points down, x runs along the world's -x.
                        DxfVertex2d vertex = heavy.ElementAt(move.Key);
                        GeoPoint3 at = vertex.Position;
                        double across = heavy.Normal.Z < 0.0 ? -move.Value[0] : move.Value[0];
                        vertex.Position = new GeoPoint3(at.X + across, at.Y + move.Value[1], at.Z);
                    }
                    else if (copy is DxfLine line)
                    {
                        GeoPoint3 at = move.Key == 0 ? line.StartPoint : line.EndPoint;
                        var moved = new GeoPoint3(at.X + move.Value[0], at.Y + move.Value[1], at.Z);

                        if (move.Key == 0)
                        {
                            line.StartPoint = moved;
                        }
                        else
                        {
                            line.EndPoint = moved;
                        }
                    }
                    else if (copy is DxfPolyline polyline)
                    {
                        GeoPoint3 at = polyline.GetPoint3dAt(move.Key);
                        GeoPoint3 inPlane = DxfEntity.WorldToOcs(
                            polyline.Normal,
                            new GeoPoint3(at.X + move.Value[0], at.Y + move.Value[1], at.Z)
                        );
                        polyline.SetPointAt(move.Key, new GeoPoint2(inPlane.X, inPlane.Y));
                    }
                    else
                    {
                        // An entity moved whole: every point it has is held, and moves alike, so the first tells the move.
                        if (move.Value[0] != 0.0 || move.Value[1] != 0.0)
                        {
                            copy.TransformBy(
                                GeoTransform3.Translation(new GeoVector3(move.Value[0], move.Value[1], 0.0))
                            );
                        }

                        break;
                    }
                }

                KeepHeights(copy as DxfPolyline, chords);
            }
        }

        /// <summary>
        /// Moves the corners of a wipeout's polygon a stretch holds and lays its frame anew about them (<see cref="DxfWipeout.Lay"/>):
        /// AutoCAD 2021 lays a tighter frame about the same corners. Corners brought onto one line hide nothing, and AutoCAD
        /// draws that line. Left as it is where nothing moves it.
        /// </summary>
        private static void Reshape(DxfWipeout wipeout, SortedDictionary<int, double[]> moves)
        {
            if (moves.Values.All(m => m[0] == 0.0 && m[1] == 0.0))
            {
                return;
            }

            List<GeoPoint2> corners = wipeout.GetVertices().Select(p => new GeoPoint2(p.X, p.Y)).ToList();
            corners.RemoveAt(corners.Count - 1);

            foreach (KeyValuePair<int, double[]> move in moves)
            {
                corners[move.Key] = new GeoPoint2(
                    corners[move.Key].X + move.Value[0],
                    corners[move.Key].Y + move.Value[1]
                );
            }

            corners.Add(corners[0]);
            wipeout.Lay(corners, new GeoVector3(0.0, 0.0, 1.0));
        }

        /// <summary>The length of the chord of each arc of a polyline, by the vertex it leaves; nought for a straight segment.</summary>
        private static List<double> Chords(DxfPolyline polyline)
        {
            int count = polyline.NumberOfVertices;
            var chords = new List<double>(count);

            for (int i = 0; i < count; i++)
            {
                chords.Add(
                    polyline.GetBulgeAt(i) != 0.0 && (polyline.Closed || i + 1 < count)
                        ? polyline.GetPoint3dAt(i).DistanceTo(polyline.GetPoint3dAt((i + 1) % count))
                        : 0.0
                );
            }

            return chords;
        }

        /// <summary>
        /// Gives each arc of a polyline whose chord is another than before the height off it it had, as AutoCAD 2021 kept the
        /// 25 of the bulge 0.5 over a chord of 100 stretched to 130, 60 and 200: the bulges 0.3846, 0.8333 and 0.25;
        /// <see cref="Bend"/> keeps an ARC's so too.
        /// </summary>
        private static void KeepHeights(DxfPolyline polyline, List<double> chords)
        {
            for (int i = 0; polyline != null && i < chords.Count; i++)
            {
                if (chords[i] > 0.0)
                {
                    double now = polyline
                        .GetPoint3dAt(i)
                        .DistanceTo(polyline.GetPoint3dAt((i + 1) % polyline.NumberOfVertices));

                    if (
                        now > Tolerance.Default.EqualPoint
                        && Math.Abs(now - chords[i]) > Tolerance.Default.EqualVector * chords[i]
                    )
                    {
                        polyline.SetBulgeAt(i, polyline.GetBulgeAt(i) * chords[i] / now);
                    }
                }
            }
        }

        /// <summary>
        /// Works a polar stretch out on the copies at the values given, as AutoCAD 2021 worked out the library's (plugin D25):
        /// each point the stretch holds (a line's start or end, a polyline's vertex) turns about the parameter's base point by
        /// the angle less the block's own and then moves along the parameter's line by the distance less the block's own, as
        /// the end point does; the other points of the entities it holds turn alone, so a line from the base point to the end
        /// point keeps its start and follows with its end. An entity of one point held, or an arc held by both ends, and an
        /// entity of its selection holding no point (a grip of AutoCAD's own sample) are turned and moved whole; an entity it
        /// turns only (331) and does not select is turned whole: AutoCAD 2021 turned a tick it named so about the base point,
        /// and turned and moved it too when the selection named it besides. An attribute definition locked in the block is
        /// turned and moved, or turned only, so; one not locked stays where it is, as AutoCAD 2021 worked them out (plugin
        /// D34, e7 and e8).
        /// </summary>
        private static void PolarStretch(
            Polar parameter,
            BlockAction action,
            Dictionary<string, double[]> values,
            Dictionary<string, DxfEntity> copyOf
        )
        {
            double[] now = values[parameter.Id];
            GeoTransform3 full = parameter.Turned(now, false);
            GeoTransform3 turn = parameter.Turned(now, true);

            if (full == null)
            {
                return;
            }

            var held = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // An attribute definition not locked in the block stays, as AutoCAD 2021 left one it held and one it turned only
            // (plugin D34, e8), as it leaves one of a move, a scale and a rotate.
            foreach (KeyValuePair<string, DxfEntity> pair in copyOf)
            {
                if (pair.Value is DxfAttributeDefinition definition && !definition.LockPositionInBlock)
                {
                    held.Add(pair.Key);
                }
            }

            var stays = new HashSet<string>(held, StringComparer.OrdinalIgnoreCase);

            foreach (KeyValuePair<string, List<int>> entity in action.Held)
            {
                held.Add(entity.Key);

                if (stays.Contains(entity.Key) || !copyOf.TryGetValue(entity.Key, out DxfEntity copy))
                {
                    continue;
                }

                if (copy is DxfLine line)
                {
                    GeoTransform3 start = entity.Value.Contains(0) ? full : turn;
                    GeoTransform3 end = entity.Value.Contains(1) ? full : turn;
                    GeoPoint3 from = line.StartPoint,
                        to = line.EndPoint;
                    line.StartPoint = start == null ? from : start.Transform(from);
                    line.EndPoint = end == null ? to : end.Transform(to);
                }
                else if (copy is DxfPolyline polyline)
                {
                    List<double> chords = Chords(polyline);

                    for (int i = 0; i < polyline.NumberOfVertices; i++)
                    {
                        GeoTransform3 move = entity.Value.Contains(i) ? full : turn;

                        if (move != null)
                        {
                            GeoPoint3 inPlane = DxfEntity.WorldToOcs(
                                polyline.Normal,
                                move.Transform(polyline.GetPoint3dAt(i))
                            );
                            polyline.SetPointAt(i, new GeoPoint2(inPlane.X, inPlane.Y));
                        }
                    }

                    KeepHeights(polyline, chords);
                }
                else
                {
                    copy.TransformBy(full);
                }
            }

            foreach (string handle in action.Entities)
            {
                if (!held.Contains(handle) && copyOf.TryGetValue(handle, out DxfEntity copy))
                {
                    copy.TransformBy(full);
                    held.Add(handle);
                }
            }

            foreach (string handle in action.Turned)
            {
                if (turn != null && !held.Contains(handle) && copyOf.TryGetValue(handle, out DxfEntity copy))
                {
                    copy.TransformBy(turn);
                }
            }
        }

        /// <summary>
        /// Moves the ends of an arc by the moves given, in x and y: both alike, the arc moves whole; else the arc is drawn anew
        /// through its ends moved, in its plane and its sense, keeping the height of its middle off its chord, as AutoCAD 2021
        /// kept 2.929 for the arc of the radius 10 from (100, 25) to (90, 35) whose start went to (150, 25) and then to (200, 25),
        /// its radius becoming 159.37 and then 522.13 (plugin v20, 24d-k). An arc whose ends would meet within the point
        /// tolerance of <see cref="Tolerance.Default"/> moves whole by the move of its start.
        /// </summary>
        private static void Bend(DxfArc arc, double[] start, double[] end)
        {
            if (start[0] == end[0] && start[1] == end[1])
            {
                if (start[0] != 0.0 || start[1] != 0.0)
                {
                    arc.TransformBy(GeoTransform3.Translation(new GeoVector3(start[0], start[1], 0.0)));
                }

                return;
            }

            GeoPoint3 from = arc.StartPoint;
            GeoPoint3 to = arc.EndPoint;
            GeoPoint3 middle = arc.GetPointAtParameter((arc.StartParam + arc.EndParam) / 2.0);
            double cx = to.X - from.X,
                cy = to.Y - from.Y;
            double chord = Math.Sqrt(cx * cx + cy * cy);
            var a = new GeoPoint3(from.X + start[0], from.Y + start[1], from.Z);
            var b = new GeoPoint3(to.X + end[0], to.Y + end[1], to.Z);
            double nx = b.X - a.X,
                ny = b.Y - a.Y;
            double reach = Math.Sqrt(nx * nx + ny * ny);

            if (!(chord > 0.0) || !(reach > Tolerance.Default.EqualPoint))
            {
                arc.TransformBy(GeoTransform3.Translation(new GeoVector3(start[0], start[1], 0.0)));
                return;
            }

            // The height of the middle off the chord, signed to the left of the chord from the start to the end, kept.
            double height =
                ((middle.X - (from.X + to.X) / 2.0) * -cy + (middle.Y - (from.Y + to.Y) / 2.0) * cx) / chord;
            double half = reach / 2.0;
            double radius = (half * half + height * height) / (2.0 * Math.Abs(height));
            double lx = -ny / reach,
                ly = nx / reach;
            double off = height - Math.Sign(height) * radius;
            var centre = new GeoPoint3((a.X + b.X) / 2.0 + lx * off, (a.Y + b.Y) / 2.0 + ly * off, from.Z);
            GeoVector3 normal = arc.Normal;
            GeoPoint3 c = DxfEntity.WorldToOcs(normal, centre);
            GeoPoint3 s = DxfEntity.WorldToOcs(normal, a);
            GeoPoint3 e = DxfEntity.WorldToOcs(normal, b);
            arc.Center = centre;
            arc.Radius = radius;
            arc.StartAngle = Math.Atan2(s.Y - c.Y, s.X - c.X);
            arc.EndAngle = Math.Atan2(e.Y - c.Y, e.X - c.X);
        }

        /// <summary>
        /// Copies the entities of each array of the block, after the other actions and the visibility are worked out, into the
        /// anonymous block: along a linear parameter, a copy at each column spacing from the entity along the line from the
        /// base point to the end point, as many in all as the spacing goes whole into the distance, one at least; of an XY
        /// parameter, in rows and columns the way the end point lies, each count the distance along its axis over its spacing,
        /// rounded down, as AutoCAD's save of ACadSharp's XY sample shows (four columns of 25 in 100.59, five rows of 20 in
        /// 104.30), and none copied where a count is nought, as AutoCAD 2021 drew the one circle of that sample set to 80 by 5
        /// (plugin v21, 24e-s2). The entity itself is the first copy; the others follow the block's entities cell by cell, row
        /// by row, each cell's in the order of the action's selection, and the arrays in the order of the graph, as AutoCAD 2021
        /// drew them (C0 L0 C60 L60 ..., not C0 L0 C60 C120 ... L60, plugin D30), each tagged as AutoCAD tags a copy of its
        /// arrays (AcDbBlockArrayActionTag, 1070 1, after the entity's own tag), without which AutoCAD 2021 refused to set the
        /// INSERT again (eInvalidInput, plugin v21, 24e-c and 24e-d).
        /// </summary>
        private static void Copy(
            Block block,
            Dictionary<string, double[]> values,
            HashSet<string> arrayed,
            Dictionary<string, DxfEntity> copyOf,
            DxfDatabase database,
            DxfBlockTableRecord anonymous,
            Queue<DxfBlockTableRecord> spare
        )
        {
            double slack = Tolerance.Default.EqualPoint;

            foreach (BlockAction action in block.Actions)
            {
                if (action.Kind != ActionKind.Array || !arrayed.Contains(action.Parameter))
                {
                    continue;
                }

                Param parameter = block.Parameters.Find(p => p.Id == action.Parameter);
                double[] now = values[parameter.Id];
                var offsets = new List<GeoVector3>();

                if (parameter is Linear linear)
                {
                    int count = Math.Max(1, (int)Math.Floor((now[0] + slack) / action.Columns));

                    for (int i = 1; i < count; i++)
                    {
                        offsets.Add(
                            new GeoVector3(
                                linear.UnitX * i * action.Columns,
                                linear.UnitY * i * action.Columns,
                                linear.UnitZ * i * action.Columns
                            )
                        );
                    }
                }
                else
                {
                    double[] signs = ((Planar)parameter).Signs;
                    int columns = (int)Math.Floor((now[0] + slack) / action.Columns);
                    int rows = (int)Math.Floor((now[1] + slack) / action.Rows);

                    for (int j = 0; j < rows; j++)
                    {
                        for (int i = 0; i < columns; i++)
                        {
                            if (i > 0 || j > 0)
                            {
                                offsets.Add(
                                    new GeoVector3(signs[0] * i * action.Columns, signs[1] * j * action.Rows, 0.0)
                                );
                            }
                        }
                    }
                }

                // A flip that holds the array, or its parameter and all it copies, has mirrored the entities: the copies go the
                // mirrored way from them, as AutoCAD 2021 drew the treads of a stair whose flip lists the tread's parameter alone.
                // Those of the array where a flip holds it, else those of its parameter; a rotate that takes the parameter
                // along turns the way the copies go too, before or after the flips as it works on the entities (see Ordered).
                string held = block.Actions.Exists(a => a.Kind == ActionKind.Flip && a.Carried.Contains(action.Id))
                    ? action.Id
                    : action.Parameter;
                GeoTransform3 mirrored = null;

                foreach (BlockAction other in Ordered(block))
                {
                    bool takes =
                        other.Kind == ActionKind.Flip
                            ? other.Carried.Contains(held)
                            : other.Kind == ActionKind.Rotate && other.Carried.Contains(action.Parameter);

                    if (
                        takes
                        && Transform(block, block.Parameters.Find(p => p.Id == other.Parameter), other, values)
                            is GeoTransform3 by
                    )
                    {
                        mirrored = mirrored == null ? by : by.Multiply(mirrored);
                    }
                }

                if (mirrored != null)
                {
                    for (int i = 0; i < offsets.Count; i++)
                    {
                        offsets[i] = mirrored.Transform(offsets[i]);
                    }
                }

                // An array follows its parameter's base point: the entity, the first copy, goes where a grip is taking the base point.
                double[] delta = parameter.DeltaOf(now);

                // Measured from its middle, the entities and their copies go back by half of what the distance grew, as
                // AutoCAD 2021 drew four copies of a distance of 160 from 30 behind where one of 100 has its one.
                if (parameter is Linear { Middle: true })
                {
                    double[] back = parameter.BaseMoved(now);
                    delta = new[] { (delta?[0] ?? 0.0) + back[0], (delta?[1] ?? 0.0) + back[1], delta?[2] ?? 0.0 };
                }

                if (delta != null)
                {
                    foreach (string handle in action.Entities)
                    {
                        if (copyOf.TryGetValue(handle, out DxfEntity first))
                        {
                            var moved = new GeoVector3(delta[0], delta[1], delta[2]);
                            first.TransformBy(GeoTransform3.Translation(mirrored?.Transform(moved) ?? moved));
                        }
                    }
                }

                foreach (GeoVector3 offset in offsets)
                {
                    foreach (string handle in action.Entities)
                    {
                        if (!copyOf.TryGetValue(handle, out DxfEntity copy))
                        {
                            continue;
                        }

                        DxfEntity copied = database.WblockCloneObjects(new[] { copy }, anonymous)[0];

                        // Before it is moved: a copy of a dimension shares the picture of what it was copied from.
                        if (copied is DxfDimension dimension)
                        {
                            DxfFile.OwnPicture(dimension, spare);
                        }

                        copied.TransformBy(GeoTransform3.Translation(offset));
                        copied.XData = new[]
                        {
                            new DxfTypedValue(1001, "AcDbBlockArrayActionTag"),
                            new DxfTypedValue(1070, "1"),
                        };
                    }
                }
            }
        }

        /// <summary>
        /// Moves the end point of a flip parameter's record, the second of its points, by what the stretches that hold it move
        /// it, as AutoCAD 2021 kept the end of Swing's line of its Door sample at (-6, -2.5) with Door Size 24.
        /// </summary>
        private static void MoveEndPoint(
            Block block,
            List<KeyValuePair<int, string>> groups,
            Param parameter,
            Dictionary<string, double[]> values
        )
        {
            double dx = 0.0,
                dy = 0.0;

            foreach (BlockAction stretch in block.Actions)
            {
                if (stretch.Pushed.Contains(parameter))
                {
                    double[] change = Change(block, stretch, values);
                    dx += change[0];
                    dy += change[1];
                }
            }

            if (dx == 0.0 && dy == 0.0)
            {
                return;
            }

            int x = groups.FindIndex(groups.FindIndex(g => g.Key == 10) + 1, g => g.Key == 10);

            if (
                x >= 0
                && Numbers.TryRead(groups[x].Value, out double atX)
                && Numbers.TryRead(groups[x + 1].Value, out double atY)
            )
            {
                groups[x] = new KeyValuePair<int, string>(10, Real(atX + dx));
                groups[x + 1] = new KeyValuePair<int, string>(20, Real(atY + dy));
            }
        }

        /// <summary>
        /// The INSERT's extension dictionary as AutoCAD writes it for an INSERT whose value it set: AcDbBlockRepresentation with
        /// the representation data (AcDbRepData) naming the dynamic block, and AppDataCache with a record for each parameter and
        /// action of the graph (ACAD_ENHANCEDBLOCKDATA, by the node's id, in the order of the ids as text), and for a flip
        /// parameter's grip as AutoCAD keeps one, and for each lookup parameter its label; none for an array or a lookup action,
        /// as AutoCAD's samples keep none; a record for each user parameter, its location and its value (1 a text, 40 a real),
        /// as AutoCAD 2021 kept Spaces of its Parking sample (plugin D26), and none for a block properties table, whose row is
        /// read from the values; the history of grip edits and its data kept as they are, as AutoCAD 2021 kept them (checks
        /// v22, D26). The record of a stretch or a move holds its angle
        /// offset (40), as AutoCAD 2021 kept 1.5707963267948966 for a move of a quarter turn, and moved along x, unturned, the
        /// circle of an INSERT whose record held nought (plugin v21, 24e-b).
        /// </summary>
        private static void Cache(
            DxfBlockReference insert,
            DxfBlockTableRecord dynamic,
            Block block,
            Dictionary<string, double[]> values,
            string state,
            Dictionary<string, string> labels,
            Dictionary<string, object> users
        )
        {
            DxfFile file = insert.Item.File;
            insert.CreateExtensionDictionary();
            DxfDBDictionary representation = Child(insert.ExtensionDictionary, "AcDbBlockRepresentation");
            DxfDBObject data = DxfDynamicProperties.Entry(representation, "AcDbRepData");

            if (
                data?.Item == null
                || data.Item.Type != "ACDB_BLOCKREPRESENTATION_DATA"
                || !DxfDatabase.SameHandle(file.ValueOf(data.Item, 340)?.Trim(), dynamic.Handle)
            )
            {
                representation.Add("AcDbRepData", "ACDB_BLOCKREPRESENTATION_DATA", b =>
                {
                    b.Group(100, "AcDbBlockRepresentationData");
                    b.Group(70, "1");
                    b.Group(340, dynamic.Handle);
                });
            }

            file.AddClass("ACDB_BLOCKREPRESENTATION_DATA", "AcDbBlockRepresentationData", 1153);
            DxfDBDictionary cache = Child(representation, "AppDataCache");
            DxfDBDictionary records = Child(cache, "ACAD_ENHANCEDBLOCKDATA");
            var written = new List<KeyValuePair<string, List<KeyValuePair<int, string>>>>();
            Dictionary<string, double[]> carried = Carried(block, values);
            GeoPoint3 Held(BlockAction action, GeoPoint3 at) => Mirrors(block, values, action.Id)?.Transform(at) ?? at;

            // Where the actions that take a lookup or a visibility parameter along put it, its grip with it: AutoCAD 2021
            // showed the lookup of its Road Intersection sample 120 further out once the road was 240 wider (check df4b).
            GeoPoint3 Along(string id, GeoPoint3 at)
            {
                foreach (BlockAction action in block.Actions)
                {
                    if (action.Kind == ActionKind.Move ? action.Carried.Contains(id) : action.Along.Contains(id))
                    {
                        double[] change = Change(block, action, values);
                        at = new GeoPoint3(at.X + change[0], at.Y + change[1], at.Z);
                    }
                    else if (
                        (action.Kind == ActionKind.Scale || action.Kind == ActionKind.Rotate)
                        && action.Carried.Contains(id)
                    )
                    {
                        Param parameter = block.Parameters.Find(p => p.Id == action.Parameter);
                        at = Transform(block, parameter, action, values)?.Transform(at) ?? at;
                    }
                }

                return Mirrors(block, values, id)?.Transform(at) ?? at;
            }

            // The angle offset of a move or a stretch is written the other way round while an odd number of flips mirrors it,
            // as AutoCAD 2021 turns it then.
            double Turn(BlockAction action) =>
                Mirrors(block, values, action.Id)?.GetDeterminant() < 0.0 ? -action.Offset : action.Offset;

            // A constraint parameter a flip carries is mirrored with what it mirrors.
            foreach (Param parameter in block.Parameters)
            {
                if (parameter is Dimensional dimensional)
                {
                    foreach (BlockAction flip in dimensional.Flips)
                    {
                        GeoTransform3 mirror = Transform(
                            block,
                            block.Parameters.Find(p => p.Id == flip.Parameter),
                            flip,
                            values
                        );

                        if (mirror != null)
                        {
                            dimensional.PlacedBase = (dimensional.PlacedBase ?? dimensional.Base).TransformBy(mirror);
                            dimensional.PlacedEnd = (dimensional.PlacedEnd ?? dimensional.End).TransformBy(mirror);
                            dimensional.PlacedVertex = (dimensional.PlacedVertex ?? dimensional.Vertex).TransformBy(
                                mirror
                            );
                            dimensional.Mirrored = !dimensional.Mirrored;
                        }
                    }
                }
            }

            foreach (Param parameter in block.Parameters)
            {
                GeoTransform3 mirrored = parameter is Dimensional ? null : Mirrors(block, values, parameter.Id);

                foreach (
                    KeyValuePair<string, List<KeyValuePair<int, string>>> record in parameter.Records(
                        values[parameter.Id],
                        carried.TryGetValue(parameter.Id, out double[] shift) ? shift : null
                    )
                )
                {
                    if (parameter is Mirror && record.Key == parameter.Id)
                    {
                        MoveEndPoint(block, record.Value, parameter, values);
                    }

                    // The grip's record beside a flip parameter's holds no point.
                    KeyValuePair<string, List<KeyValuePair<int, string>>> placed =
                        mirrored == null ? record : Mirrored(record, mirrored);

                    if (parameter is Turning && Turns(block, values, parameter.Id) is GeoTransform3 turned)
                    {
                        LengthenPlane(placed.Value, turned);
                    }

                    written.Add(placed);
                }
            }

            foreach (BlockAction action in block.Actions)
            {
                List<KeyValuePair<int, string>> groups;
                Param parameter = block.Parameters.Find(p => p.Id == action.Parameter);

                switch (action.Kind)
                {
                    case ActionKind.Stretch:
                        groups = Head(StretchKey);
                        groups.Add(new KeyValuePair<int, string>(40, Real(Turn(action))));
                        break;
                    case ActionKind.Move:
                        groups = Head(MoveKey);
                        groups.Add(new KeyValuePair<int, string>(40, Real(Turn(action))));
                        break;
                    case ActionKind.Scale:
                        groups = Head(ScaleKey);
                        Point(groups, Held(action, PivotNow(block, action, parameter, values, true)));
                        break;
                    case ActionKind.Rotate:
                        groups = Head(RotateKey);
                        Point(groups, Held(action, PivotNow(block, action, parameter, values, true)));
                        break;
                    case ActionKind.PolarStretch:
                        groups = Head(PolarStretchKey);
                        groups.Add(new KeyValuePair<int, string>(40, Real(Turn(action))));
                        break;
                    default:
                        continue;
                }

                written.Add(new KeyValuePair<string, List<KeyValuePair<int, string>>>(action.Id, groups));
            }

            foreach (Looked lookup in block.Lookups)
            {
                List<KeyValuePair<int, string>> groups = Head(LookupKey);
                Point(groups, Along(lookup.Id, lookup.Location));
                groups.Add(
                    new KeyValuePair<int, string>(
                        1,
                        labels.TryGetValue(lookup.Id, out string label)
                            ? label
                            : lookup.Table.Label(lookup.Id, values, state)
                    )
                );
                written.Add(new KeyValuePair<string, List<KeyValuePair<int, string>>>(lookup.Id, groups));
            }

            if (block.Visibility != null)
            {
                List<KeyValuePair<int, string>> groups = Head(VisibilityKey);
                Point(groups, Along(block.Visibility.Id, block.Visibility.Location));
                groups.Add(new KeyValuePair<int, string>(1, state ?? block.Visibility.States[0].Name));
                written.Add(new KeyValuePair<string, List<KeyValuePair<int, string>>>(block.Visibility.Id, groups));
            }

            foreach (User user in block.Users)
            {
                List<KeyValuePair<int, string>> groups = Head(UserKey);
                Point(groups, user.Location);
                object now = users.TryGetValue(user.Id, out object given) ? given : user.Own;
                groups.Add(
                    now is double real
                        ? new KeyValuePair<int, string>(40, Real(real))
                        : new KeyValuePair<int, string>(1, DxfReader.InCaretForm((string)now))
                );
                written.Add(new KeyValuePair<string, List<KeyValuePair<int, string>>>(user.Id, groups));
            }

            GeoVector3 anchor = Anchor(block, values);

            if (!Still(anchor))
            {
                GeoTransform3 to = GeoTransform3.Translation(anchor.Negate());

                for (int i = 0; i < written.Count; i++)
                {
                    written[i] = Mirrored(written[i], to);
                }
            }

            written.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
            var writtenKeys = new HashSet<string>(StringComparer.Ordinal);

            foreach (KeyValuePair<string, List<KeyValuePair<int, string>>> record in written)
            {
                writtenKeys.Add(record.Key);
            }

            var stale = new List<string>();

            foreach (DxfDBDictionaryEntry entry in records)
            {
                if (!writtenKeys.Contains(entry.Key) && !block.NodeIds.Contains(entry.Key))
                {
                    stale.Add(entry.Key);
                }
            }

            stale.Sort(StringComparer.Ordinal);

            foreach (string key in stale)
            {
                records.Remove(key);
            }

            foreach (KeyValuePair<string, List<KeyValuePair<int, string>>> record in written)
            {
                records.Add(record.Key, "XRECORD", b =>
                {
                    b.Group(100, "AcDbXrecord");
                    b.Group(280, "1");
                    record.Value.ForEach(g => b.Group(g.Key, g.Value));
                });
            }
        }

        /// <summary>The dictionary of an entry of a dictionary, made where it has none: owning its entries hard, as AutoCAD writes those of an INSERT's representation.</summary>
        private static DxfDBDictionary Child(DxfDBDictionary owner, string name)
        {
            if (DxfDynamicProperties.Entry(owner, name) is DxfDBDictionary found)
            {
                return found;
            }

            DxfItem made = owner.Add(name, "DICTIONARY", b =>
            {
                b.Group(100, "AcDbDictionary");
                b.Group(280, "1");
                b.Group(281, "1");
            });

            return (DxfDBDictionary)DxfDBObject.OfObject(made);
        }

        /// <summary>The head of a record of the cache: the two numbers of its kind, then 25 and 104, as AutoCAD writes them.</summary>
        private static List<KeyValuePair<int, string>> Head(string[] key) =>
            new List<KeyValuePair<int, string>>
            {
                new KeyValuePair<int, string>(1071, key[0]),
                new KeyValuePair<int, string>(1071, key[1]),
                new KeyValuePair<int, string>(70, "25"),
                new KeyValuePair<int, string>(70, "104"),
            };

        private static void Point(List<KeyValuePair<int, string>> groups, GeoPoint3 point)
        {
            groups.Add(new KeyValuePair<int, string>(10, Real(point.X)));
            groups.Add(new KeyValuePair<int, string>(20, Real(point.Y)));
            groups.Add(new KeyValuePair<int, string>(30, Real(point.Z)));
        }

        private static string Real(double value) => Numbers.Exact(value + 0.0);

        /// <summary>A record of the cache, by the node's id.</summary>
        private static KeyValuePair<string, List<KeyValuePair<int, string>>> Record(
            string id,
            List<KeyValuePair<int, string>> groups
        ) => new KeyValuePair<string, List<KeyValuePair<int, string>>>(id, groups);

        /// <summary>A record of a parameter of two points: its key, the base point, the end point and the normal down (0, 0, -1), as AutoCAD writes them.</summary>
        private static List<KeyValuePair<int, string>> PointsRecord(
            string[] key,
            GeoPoint3 basePoint,
            GeoPoint3 endPoint
        )
        {
            List<KeyValuePair<int, string>> groups = Head(key);
            Point(groups, basePoint);
            Point(groups, endPoint);
            Point(groups, new GeoPoint3(0, 0, -1));
            return groups;
        }

        /// <summary>The kinds of action the library works out.</summary>
        private enum ActionKind
        {
            Stretch,
            Move,
            Scale,
            Rotate,
            Flip,
            Array,
            PolarStretch,
        }

        /// <summary>
        /// The parameters and actions of a dynamic block's evaluation graph that the library works out, read from its nodes in
        /// their order; any other node refused with <see cref="NotSupportedException"/>, as is an action it does not work out.
        /// </summary>
        private sealed class Block
        {
            /// <summary>The name of the dynamic block, for what is refused.</summary>
            internal string Name { get; private set; }

            /// <summary>The node id of the block's base point parameter; null where it has none.</summary>
            internal string BasePointId { get; set; }

            /// <summary>Why the library does not work out a flip that moves the base point, as <see cref="Anchor"/> says; null where it does.</summary>
            internal string BaseRefused { get; set; }

            /// <summary>
            /// The flips that move the base point about a line another parameter can move, leaving an entity: refused once the
            /// line has moved (<see cref="Anchor"/>).
            /// </summary>
            internal List<BlockAction> LineRefused { get; } = new List<BlockAction>();

            /// <summary>Whether a flip of the block may be refused for what it does to the base point.</summary>
            internal bool HasBaseRefusal => BaseRefused != null || LineRefused.Count > 0;

            internal List<Param> Parameters { get; } = new List<Param>();

            internal List<BlockAction> Actions { get; } = new List<BlockAction>();

            /// <summary>The linear parameters tied to one value, as <see cref="Tie"/> finds them.</summary>
            internal List<List<Param>> Ties { get; } = new List<List<Param>>();

            /// <summary>
            /// The actions that push a point of another parameter, each after those that push its own, whatever their order in
            /// the graph, as AutoCAD 2021 moved a chain of two points.
            /// </summary>
            internal List<BlockAction> Pushers { get; } = new List<BlockAction>();

            /// <summary>Whether a stretch and a point it holds are of one tie, which goes by one value (see <see cref="Tie"/>).</summary>
            internal bool Tied(BlockAction stretch, Param point) =>
                Ties.Exists(t => t.Contains(point) && t.Exists(p => p.Id == stretch.Parameter));

            /// <summary>Whether values have a turn off the block's own and the point of a move away from the block's own.</summary>
            private bool Stuck(Dictionary<string, double[]> values, BlockAction move, Param turn)
            {
                double[] by = Change(this, move, values);
                return !Dimensional.Same(values[turn.Id][0], turn.Own[0]) && !Still(new GeoVector3(by[0], by[1], 0.0));
            }

            /// <summary>
            /// Refuses a flip set or set back while a rotate that takes its reflection line along has turned: AutoCAD 2021 then
            /// gave a shape that depends on which of the two was set first (Elevation and Callout Bubble samples), which the
            /// values do not tell.
            /// </summary>
            internal void KeepsTurns(
                Dictionary<string, double[]> before,
                Dictionary<string, double[]> values,
                string name
            )
            {
                foreach (BlockAction turn in Actions)
                {
                    if (turn.Kind != ActionKind.Rotate && turn.Kind != ActionKind.Scale)
                    {
                        continue;
                    }

                    // A move of a point taken along that does not chain is run by a set of the point alone: what it moves and
                    // the turn does not hold stays where the point stood then.
                    Param angle = Parameters.Find(p => p.Id == turn.Parameter);

                    if (
                        Actions.Exists(move =>
                            move.Kind == ActionKind.Move
                            && turn.Carried.Contains(move.Parameter)
                            && !turn.Fires.Contains(move.Parameter)
                            && Parameters.Find(p => p.Id == move.Parameter) is Spot
                            && !move.Entities.TrueForAll(h =>
                                turn.Entities.Contains(h, StringComparer.OrdinalIgnoreCase)
                            )
                            && (Stuck(before, move, angle) || Stuck(values, move, angle))
                        )
                    )
                    {
                        throw new NotSupportedException(
                            "A rotation or a scale of the block "
                                + name
                                + " is off the block's own while a point it takes along is moved, whose move holds an entity the rotation or scale does not, and AutoCAD 2021 then gives a shape that depends on the order of the sets: the library does not work it out. Set one of the two back first, or reset the INSERT."
                        );
                    }

                    if (turn.Kind != ActionKind.Rotate)
                    {
                        continue;
                    }

                    if (
                        (
                            !Dimensional.Same(before[angle.Id][0], angle.Own[0])
                            || !Dimensional.Same(values[angle.Id][0], angle.Own[0])
                        )
                        && turn.Carried.Exists(id =>
                            Parameters.Find(p => p.Id == id) is Mirror && before[id][0] != values[id][0]
                        )
                    )
                    {
                        throw new NotSupportedException(
                            "A flip of the block "
                                + name
                                + " is set while a rotation that turns its reflection line is off the block's own, and AutoCAD 2021 then gives a shape that depends on which of the two was set first: the library does not work it out. Set the flip first, or set the rotation back."
                        );
                    }
                }
            }

            /// <summary>
            /// Refuses values that leave a rotate or a scale off the block's own while the point it works about is itself
            /// taken along by another turn, or by a move of a point the turn takes along from elsewhere: AutoCAD 2021 turned
            /// a window's symbol and then scaled it otherwise than the two give from the block alone.
            /// </summary>
            internal void KeepsPivots(Dictionary<string, double[]> values, DxfBlockTableRecord record)
            {
                foreach (BlockAction turn in Actions)
                {
                    if ((turn.Kind != ActionKind.Rotate && turn.Kind != ActionKind.Scale) || turn.Independent != null)
                    {
                        continue;
                    }

                    Param about = Parameters.Find(p => p.Id == turn.Parameter);

                    if (Dimensional.Same(values[about.Id][0], about.Own[0]))
                    {
                        continue;
                    }

                    // A move carries the parameter, and the point with it. AutoCAD 2021 worked about where the point stood when
                    // the value was set: one shape in either order only where the move takes all the rotate or scale works on,
                    // and works first.
                    if (
                        Carried(this, values, about.Id).TryGetValue(about.Id, out double[] shift)
                        && !Still(new GeoVector3(shift[0], shift[1], 0.0))
                        && Actions.Exists(move =>
                            move.Kind == ActionKind.Move
                            && move.Carried.Contains(about.Id)
                            && (
                                Actions.IndexOf(turn) < Actions.IndexOf(move)
                                || !turn.Entities.TrueForAll(h =>
                                    move.Entities.Contains(h, StringComparer.OrdinalIgnoreCase)
                                )
                            )
                        )
                    )
                    {
                        DxfBlockElement element = DxfBlockAuthoring
                            .Elements(record)
                            .Find(e => e.Node.ToString(CultureInfo.InvariantCulture) == about.Id);
                        throw new NotSupportedException(
                            "The block "
                                + record.Name
                                + " is set so that a move takes the parameter "
                                + (element?.Labels.Count > 0 ? element.Labels[0] : about.Id)
                                + ", which a rotation or a scale follows, but not all it works on, or works after it: AutoCAD 2021 then gives a shape that depends on the order of the sets, which the library does not work out. Set one of the two back."
                        );
                    }

                    bool pushedAway = Actions.Exists(move =>
                        move.Kind == ActionKind.Move
                        && move.Carried.Contains(about.Id)
                        && turn.Carried.Contains(move.Parameter)
                        && Parameters.Find(p => p.Id == move.Parameter) is Spot spot
                        && !spot.Base.IsEqualTo(about.Base, Tolerance.Default)
                        && !Still(new GeoVector3(Change(this, move, values)[0], Change(this, move, values)[1], 0.0))
                    );

                    GeoPoint3 at = about.Base;
                    bool taken =
                        Turns(this, values, about.Id) is GeoTransform3 by
                        && !by.Transform(at).IsEqualTo(at, Tolerance.Default);

                    if (pushedAway || taken)
                    {
                        throw new NotSupportedException(
                            "The block "
                                + record.Name
                                + " is set so that a rotation or a scale works about a point another one, or a move of a point it takes along, has moved, and AutoCAD 2021 then gives a shape that depends on the order of the sets: the library does not work it out. Set one of the two back."
                        );
                    }
                }
            }

            internal bool FlipsAboutCarried(BlockAction action) =>
                action.Kind == ActionKind.Flip
                && (!action.Carried.Contains(BasePointId) || HasBaseRefusal)
                && Actions.Exists(a =>
                    (a.Kind == ActionKind.Move || a.Kind == ActionKind.Stretch) && a.Carried.Contains(action.Parameter)
                );

            /// <summary>
            /// Refuses values that take the line of a flip that is on off itself, by the move or the stretch that carries it:
            /// AutoCAD 2021 then leaves what the flip mirrored where it stood and flips it back about the new line, so the drawing
            /// depends on the order of the sets (check df4b). A flip that mirrors the block's base point draws about that
            /// point's image, wherever the line stands, as its Door sample does.
            /// </summary>
            internal void KeepsLines(
                Dictionary<string, double[]> before,
                Dictionary<string, double[]> values,
                string name
            )
            {
                Dictionary<string, double[]> was = null,
                    now = null;

                foreach (BlockAction flip in Actions)
                {
                    if (!FlipsAboutCarried(flip) || before[flip.Parameter][0] != 1.0)
                    {
                        continue;
                    }

                    was = was ?? Carried(this, before);
                    now = now ?? Carried(this, values);

                    if (!was.TryGetValue(flip.Parameter, out double[] from))
                    {
                        continue;
                    }

                    double[] to = now[flip.Parameter];
                    Param line = Parameters.Find(p => p.Id == flip.Parameter);
                    GeoVector3 along = line.Base.GetVectorTo(line.End);
                    double across = (to[0] - from[0]) * along.Y - (to[1] - from[1]) * along.X;

                    if (Math.Abs(across) > Tolerance.Default.EqualPoint * along.Length)
                    {
                        throw LineMoved(name, "set the flip back first");
                    }
                }
            }

            /// <summary>
            /// Refuses values at which AutoCAD 2021 draws, or places, an INSERT otherwise than the library works out (check
            /// df4b), whether they are being set or an INSERT of AutoCAD's keeps them: the base point of a tied parameter moved,
            /// a point a stretch took off its parameter's line, and the block's base point taken along by a stretch, which moved
            /// the INSERT.
            /// </summary>
            internal void Stands(Dictionary<string, double[]> values, string name)
            {
                double slack = Tolerance.Default.EqualPoint;
                Clashes(values, name);

                if (Ties.Exists(tie => tie.Exists(p => p.ShiftOf(values[p.Id]) != null)))
                {
                    throw TieMoved(name);
                }

                foreach (BlockAction stretch in Pushers)
                {
                    double[] now = Change(this, stretch, values);

                    foreach (Param point in stretch.Pushed.Where(p => !(p is Spot) && !Tied(stretch, p)))
                    {
                        GeoVector3 along = point.Base.GetVectorTo(point.End);

                        if (Math.Abs(now[0] * along.Y - now[1] * along.X) > slack * along.Length)
                        {
                            throw OffLine(name);
                        }
                    }
                }

                foreach (BlockAction stretch in Actions.Where(a => a.HoldsMirrorBase))
                {
                    double[] now = Change(this, stretch, values);

                    if (Math.Abs(now[0]) > slack || Math.Abs(now[1]) > slack)
                    {
                        throw new NotSupportedException(
                            "A stretch of the block "
                                + name
                                + " holds the base point of a flip parameter's line alone and would turn the line, which the library does not work out."
                        );
                    }
                }

                foreach (BlockAction stretch in Actions.Where(a => a.HoldsBase))
                {
                    double[] now = Change(this, stretch, values);

                    if (Math.Abs(now[0]) > slack || Math.Abs(now[1]) > slack)
                    {
                        throw new NotSupportedException(
                            "A stretch of the block "
                                + name
                                + " holds the base point parameter and would move it, and the block reference with it, which the library does not work out."
                        );
                    }
                }
            }

            /// <summary>The flips and the moves or stretches of one entity whose results differ by the order of the two.</summary>
            internal List<KeyValuePair<BlockAction, BlockAction>> Clashing { get; } =
                new List<KeyValuePair<BlockAction, BlockAction>>();

            /// <summary>
            /// Refuses values that flip and move an entity whose result depends on the order of the two (<see cref="Clashing"/>).
            /// </summary>
            internal void Clashes(Dictionary<string, double[]> values, string name)
            {
                double slack = Tolerance.Default.EqualPoint;

                foreach (KeyValuePair<BlockAction, BlockAction> pair in Clashing)
                {
                    double[] now = Change(this, pair.Value, values);

                    if (values[pair.Key.Parameter][0] > 0.5 && (Math.Abs(now[0]) > slack || Math.Abs(now[1]) > slack))
                    {
                        throw Clash(name);
                    }
                }
            }

            /// <summary>The refusal of a flip and a move of one entity whose results differ by their order.</summary>
            internal static NotSupportedException Clash(string name) =>
                new NotSupportedException(
                    "The block "
                        + name
                        + " flips an entity another action moves without holding that action, its parameter and all it moves, and the two give different results in either order, which AutoCAD 2021 worked out from the INSERT's last state rather than from the block: the library does not work it out. Flip the frame too, or put the reflection line along the move."
                );

            /// <summary>The refusal of a tied parameter whose base point is moved.</summary>
            internal static NotSupportedException TieMoved(string name) =>
                new NotSupportedException(
                    "The base point of a parameter tied to others of the block "
                        + name
                        + " is moved, by its grip or its Origin, which the library does not work out."
                );

            /// <summary>The refusal of a stretch that takes one point of a parameter off its line.</summary>
            internal static NotSupportedException OffLine(string name) =>
                new NotSupportedException(
                    "A stretch of the block "
                        + name
                        + " moves the end of a parameter off its line, which the library does not work out."
                );

            internal Visible Visibility { get; private set; }

            internal List<Looked> Lookups { get; } = new List<Looked>();

            /// <summary>The user parameters a block properties table made.</summary>
            internal List<User> Users { get; } = new List<User>();

            /// <summary>The block properties table; null where the block has none.</summary>
            internal Sheet Sheet { get; private set; }

            /// <summary>The constraints of the block's associative network, where it has constraint parameters and a network; else null.</summary>
            internal DxfBlockConstraints Constraints { get; private set; }

            /// <summary>The node ids present in the block's evaluation graph.</summary>
            internal HashSet<string> NodeIds { get; } = new HashSet<string>(StringComparer.Ordinal);

            internal static Block Of(DxfBlockTableRecord dynamic)
            {
                var block = new Block { Name = dynamic.Name };

                // The node id of each grip by its object's handle, the lookup tables by their action's node id, and the block
                // properties tables by their node id.
                var grips = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                // The nodes a move, a scale or a rotate may carry with nothing to work out: each id and the handle of its object.
                var inert = new Dictionary<string, string>(StringComparer.Ordinal);
                // The handle of the base point parameter's object.
                string basis = null;
                var tables = new List<KeyValuePair<string, IReadOnlyList<DxfTypedValue>>>();
                var sheets = new List<KeyValuePair<string, IReadOnlyList<DxfTypedValue>>>();
                DxfDBObject graph = DxfDynamicProperties.Entry(dynamic.ExtensionDictionary, "ACAD_ENHANCEDBLOCK");

                if (graph?.Item == null || graph.Item.Type != "ACAD_EVALUATION_GRAPH")
                {
                    throw new NotSupportedException(
                        "The block " + dynamic.Name + " has no evaluation graph to work out."
                    );
                }

                DxfFile file = graph.Item.File;

                foreach (DxfTypedValue group in graph.Item.Groups)
                {
                    if (group.TypeCode != 360 || !(file.ObjectItem(group.Value) is DxfItem node))
                    {
                        continue;
                    }

                    IReadOnlyList<DxfTypedValue> groups = node.SubclassGroups;
                    string id = DxfDynamicProperties
                        .Text(DxfDynamicProperties.Section(groups, "AcDbEvalExpr"), 90)
                        ?.Trim();

                    if (id != null)
                    {
                        block.NodeIds.Add(id);
                    }

                    int before = block.Parameters.Count;

                    switch (node.Type)
                    {
                        case "BLOCKLINEARPARAMETER":
                            block.Parameters.Add(Linear.Of(groups, id, dynamic.Name));
                            break;
                        case "BLOCKXYPARAMETER":
                            block.Parameters.Add(Planar.Of(groups, id, dynamic.Name));
                            break;
                        case "BLOCKPOINTPARAMETER":
                            block.Parameters.Add(Spot.Of(groups, id, dynamic.Name));
                            break;
                        case "BLOCKROTATIONPARAMETER":
                            block.Parameters.Add(Turning.Of(groups, id, dynamic.Name));
                            break;
                        case "BLOCKFLIPPARAMETER":
                            block.Parameters.Add(Mirror.Of(groups, id, dynamic.Name));
                            break;
                        case "BLOCKPOLARPARAMETER":
                            block.Parameters.Add(Polar.Of(groups, id, dynamic.Name));
                            break;
                        case "BLOCKHORIZONTALCONSTRAINTPARAMETER":
                        case "BLOCKVERTICALCONSTRAINTPARAMETER":
                        case "BLOCKRADIALCONSTRAINTPARAMETER":
                        case "BLOCKALIGNEDCONSTRAINTPARAMETER":
                        case "BLOCKANGULARCONSTRAINTPARAMETER":
                        case "BLOCKDIAMETRICCONSTRAINTPARAMETER":
                            block.Parameters.Add(Dimensional.Of(node.Type, groups, id, dynamic.Name));
                            break;
                        case "BLOCKSTRETCHACTION":
                            block.Actions.Add(BlockAction.Stretched(groups, id, dynamic.Name));
                            block.Actions[block.Actions.Count - 1].Handle = node.Handle;
                            break;
                        case "BLOCKPOLARSTRETCHACTION":
                            block.Actions.Add(BlockAction.PolarStretched(groups, id, dynamic.Name));
                            block.Actions[block.Actions.Count - 1].Handle = node.Handle;
                            break;
                        case "BLOCKMOVEACTION":
                        case "BLOCKSCALEACTION":
                        case "BLOCKROTATEACTION":
                        case "BLOCKFLIPACTION":
                        case "BLOCKARRAYACTION":
                            block.Actions.Add(BlockAction.Of(node.Type, groups, id, dynamic.Name));
                            block.Actions[block.Actions.Count - 1].Handle = node.Handle;
                            break;
                        case "BLOCKVISIBILITYPARAMETER":
                            block.Visibility = Visible.Of(groups, id);
                            inert[id] = node.Handle;
                            break;
                        case "BLOCKLOOKUPPARAMETER":
                            block.Lookups.Add(Looked.Of(groups, id, dynamic.Name));
                            block.Lookups[block.Lookups.Count - 1].KeepsLabel = DxfDynamicProperties.KeepsLabel(
                                graph.Item,
                                id
                            );
                            inert[id] = node.Handle;
                            break;
                        case "BLOCKLOOKUPACTION":
                            tables.Add(new KeyValuePair<string, IReadOnlyList<DxfTypedValue>>(id, groups));
                            break;
                        case "BLOCKPROPERTIESTABLE":
                            sheets.Add(new KeyValuePair<string, IReadOnlyList<DxfTypedValue>>(id, groups));
                            break;
                        case "BLOCKUSERPARAMETER":
                            block.Users.Add(User.Of(groups, id, file, dynamic.Name));
                            break;
                        case "BLOCKLINEARGRIP":
                        case "BLOCKXYGRIP":
                        case "BLOCKROTATIONGRIP":
                        case "BLOCKFLIPGRIP":
                        case "BLOCKVISIBILITYGRIP":
                        case "BLOCKLOOKUPGRIP":
                        case "BLOCKALIGNMENTGRIP":
                        case "BLOCKPOLARGRIP":
                            if (id != null)
                            {
                                grips[node.Handle] = id;
                            }

                            break;
                        case "BLOCKALIGNMENTPARAMETER":
                            if (id != null)
                            {
                                inert[id] = node.Handle;
                            }

                            break;
                        case "BLOCKBASEPOINTPARAMETER":
                            double[] own = DxfDynamicProperties.PointOf(
                                DxfDynamicProperties.Section(groups, "AcDbBlockBasepointParameter"),
                                1012
                            ) ?? new double[3];
                            var nought = new GeoPoint3(0.0, 0.0, 0.0);
                            block.BasePointId = id;
                            basis = node.Handle;

                            if (
                                !dynamic.Origin.IsEqualTo(nought, Tolerance.Default)
                                || !new GeoPoint3(own[0], own[1], own[2]).IsEqualTo(nought, Tolerance.Default)
                            )
                            {
                                block.BaseRefused =
                                    "A flip of the block "
                                    + dynamic.Name
                                    + " moves its base point, and the block's origin or the base point parameter's own point is not nought, which the library does not work out.";
                            }

                            break;
                        case "BLOCKGRIPLOCATIONCOMPONENT":
                        case "BLOCKPROPERTIESTABLEGRIP":
                        case "ACDB_DYNAMICBLOCKPROXYNODE":
                            break;
                        default:
                            throw new NotSupportedException(
                                "The block "
                                    + dynamic.Name
                                    + " holds a "
                                    + node.Type
                                    + ", which the library does not work out: it works out linear, XY, polar, point, rotation, flip, visibility and lookup parameters with stretch, polar stretch, move, scale, rotate, flip, array and lookup actions, alignment and base point parameters, horizontal, vertical, aligned and radial constraint parameters, and a block properties table with the user parameters it makes."
                            );
                    }

                    if (block.Parameters.Count > before)
                    {
                        block.Parameters[before].Grips = Param.GripsOf(groups);
                        block.Parameters[before].Handle = node.Handle;
                        block.Parameters[before].Chains =
                            Param.FlagsOf(DxfDynamicProperties.Section(groups, "AcDbBlockParameter"), 281) != 0;
                    }
                }

                // The constraint parameters drive dimensional constraints of the block's associative network, which the
                // anonymous block is given a copy of (plugin D27b) whether or not the block has any.
                block.Constraints = DxfBlockConstraints.Of(dynamic);

                foreach (Param parameter in block.Parameters)
                {
                    if (parameter is Dimensional dimensional)
                    {
                        dimensional.Dimension = block.Constraints?.DimensionOf(parameter.Handle);

                        // The way round an angle is read off its arc; one whose constraint holds another value is not guessed at.
                        if (
                            dimensional.Angular
                            && dimensional.Dimension != null
                            && block
                                .Constraints.Work(new Dictionary<string, double>())
                                .TryGetValue(dimensional.Dimension.Variable, out double held)
                            && Math.Abs(Math.IEEERemainder(held * Math.PI / 180.0 - dimensional.Own[0], Turn)) > 1E-6
                        )
                        {
                            throw new NotSupportedException(
                                "An angular constraint parameter of the block "
                                    + dynamic.Name
                                    + " shows another angle than its constraint holds."
                            );
                        }
                    }
                }

                // A parameter no lookup action is added to does nothing, and saves no value.
                block.Lookups.RemoveAll(l => !tables.Exists(t => t.Key == l.Action));

                foreach (Looked lookup in block.Lookups)
                {
                    KeyValuePair<string, IReadOnlyList<DxfTypedValue>> table = tables.Find(t => t.Key == lookup.Action);
                    lookup.Table = block.Lookups.Find(l => l.Action == lookup.Action && l.Table != null)?.Table
                        ?? Table.Of(
                            table.Value
                                ?? throw new NotSupportedException(
                                    "A lookup parameter of the block " + dynamic.Name + " names no lookup action of it."
                                ),
                            block,
                            dynamic.Name
                        );
                }

                // A lookup action no parameter names writes the lookups its table looks up beside their own tables, as AutoCAD 2021
                // ran the table of a size and a view that chooses the visibility state.
                foreach (KeyValuePair<string, IReadOnlyList<DxfTypedValue>> table in tables)
                {
                    if (block.Lookups.Exists(l => l.Action == table.Key))
                    {
                        continue;
                    }

                    List<Looked> written = block.Lookups.FindAll(l => DxfDynamicProperties.LooksUp(table.Value, l.Id));

                    if (written.Count > 0)
                    {
                        Table chained = Table.Of(table.Value, block, dynamic.Name);
                        written.ForEach(l => l.Chained.Add(chained));
                    }
                }

                // A move or a polar stretch may list its own parameter's grips among what it moves, as AutoCAD's point sample and
                // its Annotation sample's polar stretch do: the grips follow the parameter anyway, and are left out.
                foreach (BlockAction action in block.Actions)
                {
                    HashSet<string> own = block.Parameters.Find(p => p.Id == action.Parameter)?.Grips;

                    if ((action.Kind == ActionKind.Move || action.Kind == ActionKind.PolarStretch) && own != null)
                    {
                        action.Entities.RemoveAll(h => grips.TryGetValue(h, out string grip) && own.Contains(grip));
                    }
                }

                // A move may carry other parameters, as a move drawn in AutoCAD's Block Editor over a parameter does: each a linear
                // parameter other than its own, listed among what it moves, its grips following it and left out with it; a
                // parameter that chains its actions (its own following its being carried), or that a scale follows, is
                // not worked out, as no sample of AutoCAD shows the order it takes.
                // A flip holds the parameters and the actions it lists (91), their objects and the grips among what it flips, as
                // AutoCAD 2021 wrote the flips of its Door sample: each parameter's points are mirrored with what the flip
                // mirrors, and each action is worked before the flip, on the block's own shape, which the flip then mirrors. The
                // other objects it lists (a visibility, an alignment, a base point parameter) have nothing to work out.
                foreach (BlockAction action in block.Actions)
                {
                    if (action.Kind == ActionKind.Flip)
                    {
                        // With no edge to the base point the flip leaves the INSERT where it is, as AutoCAD 2021 did (check df4b).
                        if (action.Carried.Contains(block.BasePointId) && !block.LeadsToBase(action, graph.Item))
                        {
                            action.Carried.Remove(block.BasePointId);
                        }

                        foreach (string id in action.Carried)
                        {
                            block.Parameters.Find(p => p.Id == id)?.Flips.Add(action);
                        }

                        action.Entities.RemoveAll(h => file.ObjectItem(h) != null);
                        continue;
                    }

                    // A scale and a rotate of AutoCAD's samples list the lookup, the alignment or the visibility parameter among
                    // what they work on, with its grips, which have nothing to work out (check df4).
                    if (action.Kind == ActionKind.Scale || action.Kind == ActionKind.Rotate)
                    {
                        action.Entities.RemoveAll(h => file.ObjectItem(h) != null);
                    }

                    // A move may list the grip of a parameter it does not carry, as the move of a stair's arrow lists the grip of
                    // its polar parameter: the grip has nothing to work out.
                    if (action.Kind == ActionKind.Move)
                    {
                        action.Entities.RemoveAll(h => grips.ContainsKey(h));
                    }

                    if (action.Kind == ActionKind.Move && action.Carried.Contains(block.BasePointId))
                    {
                        if (block.LeadsToBase(action, graph.Item))
                        {
                            // A move of the base point alone by a distance, as that of a stretch that holds it: the INSERT
                            // goes with the point and the block is drawn about it. That of a point parameter is left to the
                            // move of the whole block, what such a point then reads not being measured.
                            if (
                                action.Carried.Count == 1
                                && action.Entities.TrueForAll(h => DxfDatabase.SameHandle(h, basis))
                                && !block.Parameters.Exists(p => p.Id == action.Parameter && p is Spot)
                            )
                            {
                                action.MovesBase = true;
                                action.Carried.Clear();
                                action.Entities.Clear();
                                continue;
                            }

                            block.MoveWhole(action, dynamic);
                            continue;
                        }

                        // With no edge to it the base point stays and the move moves the block, as AutoCAD 2021 did (check df4b).
                        action.Carried.Remove(block.BasePointId);
                        action.Entities.RemoveAll(h => DxfDatabase.SameHandle(h, basis));
                    }

                    foreach (string id in action.Carried.ToList())
                    {
                        if (inert.TryGetValue(id, out string node))
                        {
                            // Its grip goes with it, as the Road samples' moves list the visibility grip.
                            var of = DxfDynamicProperties.EdgesInto(graph.Item, id);
                            action.Entities.RemoveAll(h =>
                                DxfDatabase.SameHandle(h, node)
                                || (grips.TryGetValue(h, out string grip) && of.Exists(e => e.Id == grip))
                            );
                            continue;
                        }

                        Param carried = block.Parameters.Find(p => p.Id == id);
                        BlockAction taken = block.Actions.Find(a => a.Id == id);

                        // A move may carry an action too, its stretch frame or its points, which have nothing to work out, as the
                        // moves of a stair drawn in AutoCAD's Block Editor do; a scale or a rotate of an independent point goes
                        // with it (see CarriesPivot).
                        if (action.Kind == ActionKind.Move && taken != null && taken.Independent == null)
                        {
                            action.Entities.RemoveAll(h => DxfDatabase.SameHandle(h, taken.Handle));
                            continue;
                        }

                        if (action.Kind == ActionKind.Move && block.CarriesPivot(action, id, file))
                        {
                            continue;
                        }

                        if (action.Kind == ActionKind.Move && carried is Spot && carried.Id != action.Parameter)
                        {
                            action.Entities.RemoveAll(h =>
                                DxfDatabase.SameHandle(h, carried.Handle)
                                || (grips.TryGetValue(h, out string grip) && carried.Grips.Contains(grip))
                            );

                            // A move that takes along a point and all the point's own moves move, the point not chaining
                            // them: the point keeps its value in its own frame, and is shown, saved and read where the move
                            // takes it (see Mirrors), as AutoCAD 2021 took a symbol along with a window's width. Any other
                            // point is pushed.
                            List<BlockAction> own = block.Actions.FindAll(a => a.Parameter == id && !a.MovesInsert);

                            if (
                                carried.Chains
                                || own.Count == 0
                                || !own.TrueForAll(a =>
                                    a.Kind == ActionKind.Move
                                    && a.Entities.TrueForAll(h =>
                                        file.ObjectItem(h) != null
                                        || action.Entities.Contains(h, StringComparer.OrdinalIgnoreCase)
                                    )
                                )
                            )
                            {
                                action.Pushed.Add(carried);
                            }

                            continue;
                        }

                        if (
                            (action.Kind == ActionKind.Rotate || action.Kind == ActionKind.Scale)
                            && block.TurnsAlong(action, carried, file, graph.Item)
                        )
                        {
                            continue;
                        }

                        if (
                            action.Kind != ActionKind.Move
                            || !(carried is Linear || carried is Mirror || carried is Turning)
                            || carried.Id == action.Parameter
                            || carried.Chains
                            || !action.Entities.Exists(h => DxfDatabase.SameHandle(h, carried.Handle))
                            || block.Actions.Exists(a =>
                                a.Parameter == id
                                && (
                                    carried is Mirror
                                        ? a.Kind != ActionKind.Flip
                                        : a.Kind != ActionKind.Stretch
                                            && a.Kind != ActionKind.Move
                                            && a.Kind != ActionKind.Array
                                            // The pivot of a scale or a rotate goes with the parameter carried.
                                            && a.Kind != ActionKind.Scale
                                            && !(a.Kind == ActionKind.Rotate && a.Independent == null)
                                )
                            )
                            // A flip that holds the move that carries its own reflection line has no order to work in.
                            || (
                                carried is Mirror
                                && block.Actions.Exists(a => a.Kind == ActionKind.Flip && a.Carried.Contains(action.Id))
                            )
                        )
                        {
                            throw new NotSupportedException(
                                "A "
                                    + action.Kind.ToString().ToLowerInvariant()
                                    + " of the block "
                                    + dynamic.Name
                                    + " carries a parameter the library does not work out carried: it works out a linear parameter, other than the move's own, held by a move, of no chained actions, followed by stretches, moves and arrays only, or a flip parameter, held by a move that no flip holds."
                            );
                        }

                        action.Entities.RemoveAll(h =>
                            DxfDatabase.SameHandle(h, carried.Handle)
                            || (grips.TryGetValue(h, out string grip) && carried.Grips.Contains(grip))
                        );
                    }
                }

                block.HoldPoints(inert, graph.Item, dynamic.Name);

                var entities = new Dictionary<string, DxfEntity>(StringComparer.OrdinalIgnoreCase);

                foreach (DxfEntity entity in dynamic)
                {
                    entities[entity.Handle] = entity;
                }

                // An entity an action holds that the block no longer has, erased in the Block Editor, drops out of the action
                // and the action goes on with the rest, as AutoCAD 2021's UpdateAnonymousBlocks worked a panel whose acted
                // lines were erased (plugin GhAs1): every value kept, the erased entity gone from each anonymous block, an
                // action left holding nothing doing nothing. An array that loses one is not worked out: AutoCAD 2021 drew no
                // copies of the rest, and reset the width of a panel whose only action it was.
                foreach (BlockAction action in block.Actions)
                {
                    action.Entities.AddRange(
                        action.Listed.FindAll(h =>
                            h != null
                            && entities.TryGetValue(h, out DxfEntity listed)
                            && !(listed is DxfAttributeDefinition definition && !definition.LockPositionInBlock)
                            && !action.Held.Exists(e => DxfDatabase.SameHandle(e.Key, h))
                        )
                    );

                    bool Gone(string handle) =>
                        handle != null && !entities.ContainsKey(handle) && file.ObjectItem(handle) == null;

                    int gone =
                        action.Entities.RemoveAll(Gone)
                        + action.Turned.RemoveAll(Gone)
                        + action.Held.RemoveAll(h => Gone(h.Key));

                    if (gone > 0 && action.Kind == ActionKind.Array)
                    {
                        throw new NotSupportedException(
                            "An array action of the block "
                                + dynamic.Name
                                + " works on an entity the block no longer has, which AutoCAD 2021 answered with no copies and, for a block of that one action, a reset value: the library does not work it out."
                        );
                    }
                }

                if (sheets.Count > 1)
                {
                    throw new NotSupportedException(
                        "The block "
                            + dynamic.Name
                            + " has two block properties tables, where AutoCAD's Block Editor gives a block one."
                    );
                }

                if (sheets.Count == 1)
                {
                    block.Sheet = Sheet.Of(sheets[0].Key, sheets[0].Value, block, entities, dynamic.Name);
                }

                foreach (BlockAction action in block.Actions)
                {
                    action.Check(block, entities, dynamic.Name);
                }

                // What a flip leaves stood where the sets before had put it once the flip's line had moved with the base point.
                foreach (BlockAction flip in block.Actions)
                {
                    if (
                        flip.Kind == ActionKind.Flip
                        && block.BasePointId != null
                        && flip.Carried.Contains(block.BasePointId)
                        && block.Actions.Exists(a => MovesLine(block, flip, a))
                        && dynamic.Any(e =>
                            !Holds(flip, e.Handle)
                            && (!(e is DxfAttributeDefinition) || block.Actions.Exists(a => Holds(a, e.Handle)))
                        )
                    )
                    {
                        // In a block whose move takes all of it the refusal waits until the line has moved (Anchor): the sliding
                        // door of a real drawing flips as AutoCAD 2021 where it has not. Elsewhere it stands as it was.
                        if (block.Actions.Exists(a => a.MovesInsert))
                        {
                            block.LineRefused.Add(flip);
                        }
                        else
                        {
                            block.BaseRefused = block.BaseRefused
                                ?? "A flip of the block "
                                    + dynamic.Name
                                    + " moves its base point about a line another parameter moves, and leaves an entity of the block, which AutoCAD 2021 drew where the INSERT's earlier sets had put it: the library does not work it out.";
                        }
                    }
                }

                // An entity a flip mirrors and another action moves is worked out where the flip holds the action and its
                // parameter, and all the action works on: AutoCAD 2021 then works the action first and flips what it made (check
                // df1), where it stretched a flipped panel of a flip that held neither from where its last flip left it (plugin
                // v20, 24d-i). Without them it is worked out where the mirror and the action commute, so that the order does not
                // tell (a move along the reflection line, a scale about a point on it). Else it is refused, as is an attribute
                // definition so shared, a polar stretch, and an action a flip holds that the flip does not mirror the entities
                // of, none of which the library was shown.
                foreach (BlockAction flip in block.Actions.FindAll(a => a.Kind == ActionKind.Flip))
                {
                    var flipped = new HashSet<string>(flip.Entities, StringComparer.OrdinalIgnoreCase);

                    // Each flip set ran the actions of a chaining parameter it holds again (check df1), by how far the flip took
                    // the parameter's points. Geometry the flip mirrors keeps that move on top of the mirror, and every flip
                    // adds to it: a panel 0 to 100 flipped and flipped back ran from 0 to 420. What the flip leaves alone goes
                    // with a point parameter's value either way, as the two lines of the Position parameter of AutoCAD's Weld
                    // Symbols sample, and is worked out as any other. Not so where the flip holds the move action too and
                    // the move has an angle offset, which AutoCAD 2021 then mirrored; nor was a rule found for a linear, XY
                    // or polar parameter.
                    bool Unknown(BlockAction a) =>
                        a.Carried.Count > 0
                        || a.Points.Count > 0
                        || a.Offset != 0.0 && flip.Carried.Contains(a.Id)
                        || a.Entities.Concat(a.Turned).Concat(a.Held.Select(h => h.Key)).Any(flipped.Contains);

                    if (
                        block.Parameters.Exists(p =>
                            p.Chains
                            && !(p is Mirror)
                            && flip.Carried.Contains(p.Id)
                            && (!(p is Spot) || block.Actions.Exists(a => a.Parameter == p.Id && Unknown(a)))
                        )
                    )
                    {
                        throw new NotSupportedException(
                            "A flip of the block "
                                + dynamic.Name
                                + " holds a parameter whose Chain actions is on, and AutoCAD 2021 then gives a shape that depends on the order the values are set in, which the library does not work out: turn Chain actions off, or leave the parameter out of the flip."
                        );
                    }

                    foreach (BlockAction action in block.Actions)
                    {
                        if (action.Kind == ActionKind.Flip)
                        {
                            continue;
                        }

                        var acted = new List<string>(action.Entities);
                        acted.AddRange(action.Turned);
                        acted.AddRange(action.Held.ConvertAll(h => h.Key));
                        bool held = flip.Carried.Contains(action.Id);
                        bool shares = acted.Exists(flipped.Contains);
                        bool parameter = flip.Carried.Contains(action.Parameter);

                        if (!shares && !held && !parameter)
                        {
                            continue;
                        }

                        // The mirror swaps an arc's ends, and AutoCAD 2021 stretched the other one after a flip (check df1).
                        if (
                            action.Held.Exists(h =>
                                h.Value.Count == 1
                                && flipped.Contains(h.Key)
                                && entities.TryGetValue(h.Key, out DxfEntity e)
                                && e is DxfArc
                            )
                        )
                        {
                            throw new NotSupportedException(
                                "The block "
                                    + dynamic.Name
                                    + " flips an arc a stretch holds by one end, whose ends the flip swaps: AutoCAD 2021 stretched the other one after a flip, and the library does not work it out."
                            );
                        }

                        // An attribute definition the flip mirrors is worked out with a move or a stretch of it the flip holds
                        // whole, which works first; with another action on it, it is not. One of the other action that the flip
                        // leaves is, as that action works it.
                        bool moved =
                            (action.Kind == ActionKind.Move || action.Kind == ActionKind.Stretch)
                            && flip.Carried.Contains(action.Parameter)
                            && acted.TrueForAll(flipped.Contains);
                        string both = acted.Find(h =>
                            flipped.Contains(h)
                            && entities.TryGetValue(h, out DxfEntity e)
                            && e is DxfAttributeDefinition
                        );

                        if (both != null && !moved)
                        {
                            throw new NotSupportedException(
                                "The block "
                                    + dynamic.Name
                                    + " flips the attribute definition "
                                    + ((DxfAttributeDefinition)entities[both]).Tag
                                    + ", which another action works on too: the library does not work it out."
                            );
                        }

                        bool all = acted.TrueForAll(flipped.Contains);
                        bool either =
                            shares
                            && !block.Actions.Exists(a => MovesLine(block, flip, a))
                            && Commutes(block.Parameters.Find(p => p.Id == flip.Parameter), flip, block, action);

                        // Holding the parameter and all the action works on is enough, the action held or not, as AutoCAD 2021 sets
                        // its Door sample, whose flips do not list its scale and one of its stretches (check df4).
                        // A rotate that takes the flip's line along, its parameter held by the flip, is worked first and
                        // mirrored (Elevation and Section Callout samples).
                        bool along = parameter && action.Carried.Contains(flip.Parameter);

                        // A move of a chaining point parameter the flip holds, of nothing the flip mirrors, goes with where the
                        // flip takes the point (see BlockAction.FollowsFlip), whichever of the two was set first.
                        action.FollowsFlip =
                            action.FollowsFlip
                            || parameter
                                && !shares
                                && action.Kind == ActionKind.Move
                                && action.Carried.Count == 0
                                && block.Parameters.Find(p => p.Id == action.Parameter) is Spot { Chains: true };

                        if (
                            !either
                            && !along
                            && !action.FollowsFlip
                            && !(parameter && all && (held || action.Kind != ActionKind.PolarStretch))
                        )
                        {
                            // A move and a stretch are worked out while the flip or the other is as the block has it, where
                            // either order gives one result: refused once both are set (see Clashes).
                            if (action.Kind == ActionKind.Move || action.Kind == ActionKind.Stretch)
                            {
                                block.Clashing.Add(new KeyValuePair<BlockAction, BlockAction>(flip, action));
                                continue;
                            }

                            throw Block.Clash(dynamic.Name);
                        }
                    }
                }

                // An entity a rotate or a scale works on and a stretch or a move holds is not worked out: AutoCAD 2021 stretched
                // such an entity from where its last set left it (plugin v21, 24e-g). A move that carries the scale's or the
                // rotate's point is another matter: the two give one result in either order.
                bool Together(BlockAction move, string handle) =>
                    block.Actions.TrueForAll(a =>
                        (a.Kind != ActionKind.Rotate && a.Kind != ActionKind.Scale)
                        || !a.Entities.Contains(handle, StringComparer.OrdinalIgnoreCase)
                        || a.Carried.Contains(move.Parameter)
                        || (move.Kind == ActionKind.Move && move.Pivots.Contains(a.Id))
                        || (move.Kind == ActionKind.Move && a.Independent == null && move.Carried.Contains(a.Parameter))
                    );

                var turned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                block
                    .Actions.FindAll(a => a.Kind == ActionKind.Rotate || a.Kind == ActionKind.Scale)
                    .ForEach(a => turned.UnionWith(a.Entities));

                foreach (BlockAction action in block.Actions)
                {
                    if (
                        (action.Kind == ActionKind.Stretch || action.Kind == ActionKind.Move)
                        && (
                            action.Entities.Exists(h => turned.Contains(h) && !Together(action, h))
                            || action.Held.Exists(h => turned.Contains(h.Key) && !Together(action, h.Key))
                        )
                    )
                    {
                        throw new NotSupportedException(
                            "The block "
                                + dynamic.Name
                                + " turns or scales an entity a stretch or a move holds, which AutoCAD 2021 worked out from the INSERT's last state rather than from the block: the library does not work it out."
                        );
                    }
                }

                // An entity an array copies and a stretch of another parameter holds is stretched first and copied then, as AutoCAD
                // 2021 did with the Stud of its samples (check df4). A flip or a rotate that takes the array along turns the entity
                // and its copies alike. Another action on it is not worked out: no sample shows the order they take.
                foreach (BlockAction array in block.Actions.FindAll(a => a.Kind == ActionKind.Array))
                {
                    foreach (BlockAction action in block.Actions)
                    {
                        if (
                            action != array
                            && !(action.Kind == ActionKind.Stretch && action.Parameter != array.Parameter)
                            && !(
                                (action.Kind == ActionKind.Flip || action.Kind == ActionKind.Rotate)
                                && (
                                    action.Carried.Contains(array.Id)
                                    || (
                                        action.Carried.Contains(array.Parameter)
                                        && array.Entities.TrueForAll(h =>
                                            action.Entities.Contains(h, StringComparer.OrdinalIgnoreCase)
                                        )
                                    )
                                )
                            )
                            && (
                                action.Entities.Exists(array.Entities.Contains)
                                || action.Held.Exists(h => array.Entities.Contains(h.Key))
                            )
                        )
                        {
                            throw new NotSupportedException(
                                "The block "
                                    + dynamic.Name
                                    + " copies by an array an entity another action works on, an order no sample of AutoCAD shows: the library does not work it out."
                            );
                        }
                    }
                }

                // An entity a polar stretch turns and another action works on is not worked out: no sample shows the order they
                // take. A move is worked after it, in the graph's order, as AutoCAD 2021 moved the arrow of a stair (check dyn2), and
                // a flip is checked above.
                foreach (BlockAction polar in block.Actions.FindAll(a => a.Kind == ActionKind.PolarStretch))
                {
                    var own = new HashSet<string>(polar.Entities, StringComparer.OrdinalIgnoreCase);
                    own.UnionWith(polar.Turned);
                    polar.Held.ForEach(h => own.Add(h.Key));

                    foreach (BlockAction action in block.Actions)
                    {
                        if (
                            action != polar
                            && action.Kind != ActionKind.Move
                            && action.Kind != ActionKind.Flip
                            && (
                                action.Entities.Exists(own.Contains)
                                || action.Turned.Exists(own.Contains)
                                || action.Held.Exists(h => own.Contains(h.Key))
                            )
                        )
                        {
                            throw new NotSupportedException(
                                "The block "
                                    + dynamic.Name
                                    + " turns by a polar stretch an entity another action works on, an order no sample of AutoCAD shows: the library does not work it out."
                            );
                        }
                    }
                }

                // A turn that takes a parameter along takes a HATCH it does not list with the entities it follows, all of them
                // turned: its loop of an arc is not one that can be made anew (Section Callout sample).
                foreach (BlockAction turn in block.Actions)
                {
                    if (turn.Kind == ActionKind.Rotate && turn.Carried.Count > 0)
                    {
                        turn.Entities.AddRange(
                            dynamic
                                .OfType<DxfHatch>()
                                .Where(hatch =>
                                    hatch.Associative
                                    && !turn.Entities.Contains(hatch.Handle, StringComparer.OrdinalIgnoreCase)
                                    && hatch.LoopSources().Any(l => l.Count > 0)
                                    && hatch
                                        .LoopSources()
                                        .TrueForAll(l =>
                                            l.TrueForAll(h =>
                                                turn.Entities.Contains(h, StringComparer.OrdinalIgnoreCase)
                                            )
                                        )
                                )
                                .Select(hatch => hatch.Handle)
                                .ToList()
                        );
                    }
                }

                return block;
            }

            /// <summary>
            /// Takes the node of a scale or a rotate of an independent base point a move carries, as the moves of AutoCAD's Roller
            /// Bearing sample carry the scales of its balls: the point goes with the move, which must move all the action works on
            /// (else refused, as AutoCAD was not shown it). False where the node is no such action.
            /// </summary>
            private bool CarriesPivot(BlockAction move, string id, DxfFile file)
            {
                BlockAction carried = Actions.Find(a => a.Id == id);

                if (
                    carried == null
                    || (carried.Kind != ActionKind.Scale && carried.Kind != ActionKind.Rotate)
                    || carried.Independent == null
                    || !carried.Entities.TrueForAll(h =>
                        file.ObjectItem(h) != null || move.Entities.Contains(h, StringComparer.OrdinalIgnoreCase)
                    )
                )
                {
                    return false;
                }

                move.Pivots.Add(id);
                move.Entities.RemoveAll(h =>
                    file.ObjectItem(h)?.Type == "BLOCK" + carried.Kind.ToString().ToUpperInvariant() + "ACTION"
                );
                return true;
            }

            /// <summary>
            /// Whether a rotate or a scale takes a parameter it lists along with the entities: a rotate a linear parameter
            /// measured from its base point, a point parameter or a flip parameter, as AutoCAD 2021 turned those of its
            /// Arrows, Elevation and Section Callout samples, every entity the parameter's own actions work on turned with it
            /// (the moves of a point parameter apart, whose entities AutoCAD left unturned); a scale a rotation parameter,
            /// whose angle it leaves, as AutoCAD 2021 scaled the grip of its Arrows sample with Length. A parameter that
            /// chains its actions is not.
            /// </summary>
            private bool TurnsAlong(BlockAction turn, Param carried, DxfFile file, DxfItem graph)
            {
                if (carried == null || carried.Id == turn.Parameter || (carried.Chains && !(carried is Spot)))
                {
                    return false;
                }

                if (turn.Kind == ActionKind.Scale && carried is Turning)
                {
                    return true;
                }

                if (
                    turn.Kind == ActionKind.Scale
                        ? !(carried is Spot)
                        : !(carried is Linear || carried is Spot || carried is Mirror)
                )
                {
                    return false;
                }

                bool Turned(string handle) =>
                    file.ObjectItem(handle) != null || turn.Entities.Contains(handle, StringComparer.OrdinalIgnoreCase);

                // A point that chains its actions, the graph leading from the turn to it, has its moves run by the turn: on an
                // entity the turn holds too, AutoCAD 2021 then drew by the sets before. A move that itself takes what a turn
                // of a point works about would be run by what it runs.
                if (
                    carried is Spot
                    && carried.Chains
                    && DxfDynamicProperties.EdgesInto(graph, carried.Id).Exists(e => e.Id == turn.Id)
                )
                {
                    List<BlockAction> pointed = Actions.FindAll(a =>
                        (a.Kind == ActionKind.Rotate || a.Kind == ActionKind.Scale)
                        && a.Carried.Exists(id => Parameters.Find(p => p.Id == id) is Spot)
                    );

                    if (
                        Actions.Exists(a =>
                            a.Parameter == carried.Id
                            && (
                                a.Entities.Exists(h =>
                                    file.ObjectItem(h) == null
                                    && turn.Entities.Contains(h, StringComparer.OrdinalIgnoreCase)
                                ) || pointed.Exists(t => a.Carried.Contains(t.Parameter) || a.Pivots.Contains(t.Id))
                            )
                        )
                    )
                    {
                        return false;
                    }

                    turn.Fires.Add(carried.Id);
                }

                return Actions.TrueForAll(a =>
                    a.Parameter != carried.Id
                    || (carried is Spot && a.Kind == ActionKind.Move && a.Multiplier == 1.0 && a.Offset == 0.0)
                    || a.Kind == ActionKind.Flip && a.Carried.Contains(turn.Parameter)
                    || (
                        a.Entities.TrueForAll(Turned)
                        && a.Turned.TrueForAll(Turned)
                        && a.Listed.TrueForAll(h => h == null || Turned(h))
                    )
                );
            }

            /// <summary>Whether an edge of the graph leads from an action to the base point parameter: without one AutoCAD 2021 left the INSERT where it was.</summary>
            private bool LeadsToBase(BlockAction action, DxfItem graph) =>
                DxfDynamicProperties.EdgesInto(graph, BasePointId).Exists(e => e.Id == action.Id);

            /// <summary>
            /// Takes a move that carries the base point parameter as one that moves the INSERT: it moves every entity and every
            /// other parameter of the block, so that nothing changes about the base point, and AutoCAD 2021 moved the INSERT of
            /// its Limit Switch sample by what Connector 1 was set off where it was and read Connector 1 where it had been.
            /// Refused where it leaves an entity or a parameter, which AutoCAD 2021 then moved against the base point set after
            /// set, out of what the values hold, as it did an attribute definition not locked in the block and what a second
            /// action of the parameter moves; where it follows another parameter than a point, whose base point then stays behind;
            /// or where its origin is not nought. A flip of the block may be set before or after: the door of a real
            /// drawing moved by 50 and flipped about x 7.5 stands at x 65 either way, as AutoCAD 2021 had it.
            /// </summary>
            private void MoveWhole(BlockAction action, DxfBlockTableRecord dynamic)
            {
                var acted = new HashSet<string>(action.Entities, StringComparer.OrdinalIgnoreCase);

                if (
                    BaseRefused != null
                    || action.Multiplier != 1.0
                    || action.Offset != 0.0
                    || action.ByBaseX
                    || action.ByBaseY
                    || !dynamic.Origin.IsEqualTo(new GeoPoint3(0.0, 0.0, 0.0), Tolerance.Default)
                    || Actions.Exists(a => a != action && a.Parameter == action.Parameter)
                    || !Parameters.Exists(p => p.Id == action.Parameter && p is Spot)
                    || dynamic.Any(e =>
                        !acted.Contains(e.Handle) || e is DxfAttributeDefinition { LockPositionInBlock: false }
                    )
                    || Parameters.Exists(p => p.Id != action.Parameter && !action.Carried.Contains(p.Id))
                )
                {
                    throw new NotSupportedException(
                        "A move of the block "
                            + dynamic.Name
                            + " carries the base point parameter, which the library works out for a move that moves that point alone, and for one that is the one action of a point parameter and moves all the block holds, its attribute definitions locked in it, in a block of the origin nought."
                    );
                }

                action.MovesInsert = true;
                action.Carried.Clear();

                // The INSERT goes and the block stays as it is, as AutoCAD 2021 left it.
                action.Entities.Clear();
            }

            /// <summary>
            /// Sorts the parameter points each stretch holds, as AutoCAD 2021 works them: both points of a linear or a flip
            /// parameter carry it, as a move does (the Tail Width of its Arrows sample goes along with Length); the end point of a
            /// linear parameter changes its distance by what goes along its line, the end point of a flip parameter moves along
            /// its reflection line (Door Size of its Door sample moved the end of Swing's by -6), and a point parameter goes with
            /// its one point (Position Y of its Elevation sample went from 2.125 to 2.875 with Ref Line Length 2.25). A point of
            /// a parameter that does nothing (an alignment) is left. Any other is refused, as is a parameter moved so whose own
            /// actions the library cannot tell whether to work: one with actions and Chain actions off, but those of a tie
            /// (<see cref="Tie"/>). A point parameter's actions go with it where it chains them and the graph leads from the
            /// stretch to it, as AutoCAD 2021 moved the circle of its Elevation sample with the line, and left it where no edge
            /// led there.
            /// </summary>
            private void HoldPoints(Dictionary<string, string> inert, DxfItem graph, string name)
            {
                NotSupportedException Refused() =>
                    new NotSupportedException(
                        "A stretch of the block "
                            + name
                            + " holds a parameter point the library does not work out: it works out both points of a linear or a flip parameter, the end point of one, and a point parameter's position, moving no parameter that has actions of its own unless it chains them, is tied to the others by the same stretch, or is a point whose moves move the block reference."
                    );

                foreach (BlockAction action in Actions)
                {
                    foreach (KeyValuePair<string, List<int>> held in action.Points)
                    {
                        Param point = Parameters.Find(p => p.Id == held.Key);

                        if (point == null)
                        {
                            // A stretch by its parameter's base point deltas may hold the base point, as the Road samples of
                            // AutoCAD 2021 do: refused once a value moves it (see Stands).
                            bool stays =
                                held.Key == BasePointId
                                && action.ByBaseX
                                && action.ByBaseY
                                && held.Value.TrueForAll(i => i == 0);

                            bool moves =
                                held.Key == BasePointId
                                && !action.ByBaseX
                                && !action.ByBaseY
                                && held.Value.TrueForAll(i => i == 0)
                                && !HasBaseRefusal
                                && LeadsToBase(action, graph);

                            if (!inert.ContainsKey(held.Key) && !stays && !moves)
                            {
                                throw Refused();
                            }

                            action.MovesBase |= moves;

                            action.HoldsBase |= stays && LeadsToBase(action, graph);

                            if (held.Value.Contains(0) && !moves)
                            {
                                action.Along.Add(held.Key);
                            }

                            continue;
                        }

                        bool start = held.Value.Contains(0),
                            end = held.Value.Contains(1);

                        if (held.Key == action.Parameter || held.Value.Exists(i => i != 0 && i != 1))
                        {
                            throw Refused();
                        }

                        if (start && end && (point is Linear || point is Mirror))
                        {
                            if (
                                point.Chains
                                || Actions.Exists(a =>
                                    a.Parameter == point.Id
                                    && (
                                        point is Mirror
                                            ? a.Kind != ActionKind.Flip
                                            : a.Kind != ActionKind.Stretch
                                                && a.Kind != ActionKind.Move
                                                && a.Kind != ActionKind.Array
                                    )
                                )
                                || (point is Mirror && HeldByFlip(action))
                            )
                            {
                                throw Refused();
                            }

                            action.Carried.Add(point.Id);
                        }
                        else if (point is Linear { Middle: true })
                        {
                            throw Refused();
                        }
                        else if (point is Linear && start && !end && BasedBy(action, point))
                        {
                            action.Based.Add(point);
                        }
                        else if (
                            (point is Spot && start && !end) || ((point is Linear || point is Mirror) && end && !start)
                        )
                        {
                            action.Pushed.Add(point);
                        }
                        else if (point is Mirror && start && !end)
                        {
                            // The base point of a flip's line moved alone would turn the line: refused once a value moves
                            // the stretch (see Stands).
                            action.HoldsMirrorBase = true;
                        }
                        else
                        {
                            throw Refused();
                        }
                    }
                }

                Tie();

                foreach (BlockAction action in Actions)
                {
                    foreach (Param point in action.Pushed)
                    {
                        // A flip's actions follow its state alone, whatever its end point does.
                        if (
                            !(point is Mirror)
                            && !Tied(action, point)
                            && Actions.Exists(a => a.Parameter == point.Id)
                            && !(
                                point is Spot
                                && (
                                    point.Chains
                                        ? DxfDynamicProperties.EdgesInto(graph, point.Id).Exists(e => e.Id == action.Id)
                                        : Actions.TrueForAll(a => a.Parameter != point.Id || a.MovesInsert)
                                )
                            )
                        )
                        {
                            throw Refused();
                        }
                    }
                }

                // A base point pushed is worked from the values the stretch's parameter is set to: not where another moves it.
                if (
                    Actions.Exists(a =>
                        a.Based.Count > 0 && Actions.Exists(b => b.Pushed.Concat(b.Based).Any(p => p.Id == a.Parameter))
                    )
                )
                {
                    throw Refused();
                }

                List<BlockAction> left = Actions.FindAll(a => a.Pushed.Count > 0);

                while (left.Count > 0)
                {
                    BlockAction next = left.Find(a =>
                        !left.Exists(b => b.Pushed.Exists(p => p.Id == a.Parameter && !Tied(b, p)))
                    );

                    if (next == null)
                    {
                        throw new NotSupportedException(
                            "Moves of the block "
                                + name
                                + " push each other's points, which the library does not work out."
                        );
                    }

                    Pushers.Add(next);
                    left.Remove(next);
                }
            }

            /// <summary>
            /// Whether a flip holds an action and leaves the block's base point where it is: a move or a stretch of its own
            /// reflection line held so has no order to work in. A flip that mirrors the base point draws about the point's
            /// image wherever its line stands, as AutoCAD 2021 drew a stair's (check dyn2).
            /// </summary>
            private bool HeldByFlip(BlockAction action) =>
                Actions.Exists(a =>
                    a.Kind == ActionKind.Flip
                    && a.Carried.Contains(action.Id)
                    && (!a.Carried.Contains(BasePointId) || HasBaseRefusal)
                );

            /// <summary>
            /// Whether a stretch may take the base point of a linear parameter with it: a stretch of an end point, the parameter
            /// of no chained actions, followed by stretches by its end point and moves alone, whose change is nought as long as
            /// the end stays. AutoCAD 2021 so lengthened the third flight of a stair with the first (check dyn2).
            /// </summary>
            private bool BasedBy(BlockAction stretch, Param point) =>
                !point.Chains
                && !stretch.ByBaseX
                && !stretch.ByBaseY
                && Actions.TrueForAll(a =>
                    a.Parameter != point.Id
                    || ((a.Kind == ActionKind.Stretch || a.Kind == ActionKind.Move) && !a.ByBaseX && !a.ByBaseY)
                );

            /// <summary>
            /// Finds the linear parameters tied to one value: each of them with one action, a stretch that holds the end points of
            /// all the others and the same points of the same entities and parameters as theirs, their lines the same way. Set
            /// any one and the others read the same change, as AutoCAD 2021 read all eight Shoulder Length properties of its
            /// Shoulder Screw sample 0.1255 with any one of them set so; one stretch of the tie then makes the one move.
            /// </summary>
            private void Tie()
            {
                string Shape(BlockAction a) =>
                    string.Join(
                        ";",
                        a.Held.Select(h => h.Key.ToUpperInvariant() + ":" + string.Join(",", h.Value.OrderBy(i => i)))
                            .OrderBy(t => t, StringComparer.Ordinal)
                    )
                    + "|"
                    + string.Join(",", a.Carried.OrderBy(t => t, StringComparer.Ordinal))
                    + "|"
                    + string.Join(
                        ",",
                        a.Pushed.Where(q => !(q is Linear)).Select(q => q.Id).OrderBy(t => t, StringComparer.Ordinal)
                    )
                    + "|"
                    + a.ByBaseX
                    + a.ByBaseY;

                foreach (BlockAction first in Actions)
                {
                    if (first.Kind != ActionKind.Stretch || first.Pushed.Count == 0 || first.Idle)
                    {
                        continue;
                    }

                    var tie = new List<Param> { Parameters.Find(p => p.Id == first.Parameter) };
                    tie.AddRange(first.Pushed.Where(p => p is Linear));

                    if (
                        tie.Count < 2
                        || tie.Exists(p => !(p is Linear) || p.Chains || p is Linear { Middle: true })
                        || Ties.Exists(t => t.Exists(tie.Contains))
                    )
                    {
                        continue;
                    }

                    var one = (Linear)tie[0];
                    var stretches = new List<BlockAction>();

                    foreach (Linear member in tie.Cast<Linear>())
                    {
                        List<BlockAction> own = Actions.FindAll(a => a.Parameter == member.Id);
                        BlockAction stretch = own.Count == 1 ? own[0] : null;

                        if (
                            stretch == null
                            || stretch.Kind != ActionKind.Stretch
                            || stretch.ByBaseX
                            || stretch.ByBaseY
                            || stretch.Multiplier != 1.0
                            || stretch.Offset != 0.0
                            || stretch.Pushed.Count(p => p is Linear) != tie.Count - 1
                            || !stretch.Pushed.TrueForAll(p => !(p is Linear) || (p != member && tie.Contains(p)))
                            || Shape(stretch) != Shape(first)
                            || new GeoVector3(member.UnitX, member.UnitY, member.UnitZ)
                                .Subtract(new GeoVector3(one.UnitX, one.UnitY, one.UnitZ))
                                .Length > Tolerance.Default.EqualVector
                        )
                        {
                            stretches = null;
                            break;
                        }

                        stretches.Add(stretch);
                    }

                    if (stretches != null)
                    {
                        Ties.Add(tie);
                        stretches.ForEach(a => a.Idle = a != first);
                    }
                }
            }
        }

        /// <summary>
        /// A parameter the library works out: its node's id, its points in the block's coordinates, and its own value (the
        /// block's), part by part.
        /// </summary>
        private abstract class Param
        {
            internal string Id { get; set; }

            internal GeoPoint3 Base { get; set; }

            internal GeoPoint3 End { get; set; }

            internal double[] Own { get; set; }

            /// <summary>The node ids of the parameter's grips.</summary>
            internal HashSet<string> Grips { get; set; }

            /// <summary>The node id of the parameter's base grip (the first 91 of its two points); null where it lists none.</summary>
            internal string BaseGrip { get; private set; }

            /// <summary>The node id of the parameter's end grip (the second 91); null where it lists none.</summary>
            internal string EndGrip { get; private set; }

            /// <summary>The node ids of the two corner grips of an XY parameter after its end grip, base x with end y and end x with base y; null where it lists none.</summary>
            internal string[] CornerGrips { get; private set; } = new string[2];

            /// <summary>Reads the ids of the base grip and the end grip of a parameter of two points from its groups, and of an XY parameter's two corners.</summary>
            protected void ReadGrips(IReadOnlyList<DxfTypedValue> groups)
            {
                List<DxfTypedValue> grips = DxfDynamicProperties
                    .Section(groups, "AcDbBlock2PtParameter")
                    .FindAll(g => g.TypeCode == 91);
                BaseGrip = grips.Count > 0 ? grips[0].Value?.Trim() : null;
                EndGrip = grips.Count > 1 ? grips[1].Value?.Trim() : null;
                CornerGrips[0] = grips.Count > 2 ? grips[2].Value?.Trim() : null;
                CornerGrips[1] = grips.Count > 3 ? grips[3].Value?.Trim() : null;
            }

            /// <summary>Reads the id of the grip of a parameter of one point (its 93) as its end grip.</summary>
            protected void ReadGrip(IReadOnlyList<DxfTypedValue> groups)
            {
                string grip = DxfDynamicProperties
                    .Text(DxfDynamicProperties.Section(groups, "AcDbBlock1PtParameter"), 93)
                    ?.Trim();
                EndGrip = string.IsNullOrEmpty(grip) || grip == "0" ? null : grip;
            }

            /// <summary>The handle of the parameter's node.</summary>
            internal string Handle { get; set; }

            /// <summary>Whether the parameter chains its actions (281 of AcDbBlockParameter): moved by another action, its own follow.</summary>
            internal bool Chains { get; set; }

            /// <summary>The flips that hold the parameter: its points are mirrored with what they mirror.</summary>
            internal List<BlockAction> Flips { get; } = new List<BlockAction>();

            /// <summary>The base point now: the block's own, moved by what the moves carrying the parameter give it.</summary>
            internal GeoPoint3 BaseNow(Dictionary<string, double[]> carried) =>
                carried.TryGetValue(Id, out double[] shift)
                    ? new GeoPoint3(Base.X + shift[0], Base.Y + shift[1], Base.Z)
                    : Base;

            /// <summary>Whether a grip may take the parameter's base point from the block's own, the INSERT keeping where it stands: a linear and an XY parameter's may.</summary>
            internal virtual bool Takes => false;

            /// <summary>
            /// The parameter's values as the evaluation keeps them, at the block's own: its distances or angle, and, where a grip
            /// may move the parameter's base point (<see cref="Takes"/>), six more, nought here: the base point's move from where
            /// the block has it, which the INSERT keeps (x, y and z), and the move the actions that follow the base point follow
            /// (x, y and z), which is that same move as the INSERT keeps it, and a grip that moves the base point adds its own:
            /// AutoCAD 2021 moved a stretch of the base point by the drag from where the base point stood, and kept it there at
            /// the next value set (plugins GhDy2a and GhDb4a).
            /// </summary>
            internal double[] Fresh()
            {
                var fresh = new double[Own.Length + (Takes ? 6 : 0)];
                Array.Copy(Own, fresh, Own.Length);
                return fresh;
            }

            /// <summary>The base point's move the INSERT keeps, in values <see cref="Fresh"/> made (x, y and z); null where the parameter keeps none or it is nought, so that a parameter whose base point stays works out as it always did.</summary>
            internal double[] ShiftOf(double[] now) => TailOf(now, 0);

            /// <summary>The move a grip is giving the base point now, in values <see cref="Fresh"/> made (x, y and z); null where there is none.</summary>
            internal double[] DeltaOf(double[] now) => TailOf(now, 3);

            private double[] TailOf(double[] now, int from)
            {
                if (!Takes || now.Length < Own.Length + 6)
                {
                    return null;
                }

                int at = Own.Length + from;
                return now[at] == 0.0 && now[at + 1] == 0.0 && now[at + 2] == 0.0
                    ? null
                    : new[] { now[at], now[at + 1], now[at + 2] };
            }

            /// <summary>The node ids of the grips a parameter lists: the 91s of a parameter of two points, the 93 of one of one point; nought left out.</summary>
            internal static HashSet<string> GripsOf(IReadOnlyList<DxfTypedValue> groups)
            {
                var grips = new HashSet<string>(StringComparer.Ordinal);
                DxfDynamicProperties
                    .Section(groups, "AcDbBlock2PtParameter")
                    .FindAll(g => g.TypeCode == 91)
                    .ForEach(g => grips.Add(g.Value?.Trim()));
                DxfDynamicProperties
                    .Section(groups, "AcDbBlock1PtParameter")
                    .FindAll(g => g.TypeCode == 93)
                    .ForEach(g => grips.Add(g.Value?.Trim()));
                grips.Remove("0");
                grips.Remove(null);
                return grips;
            }

            /// <summary>The base point now: the block's own, moved by the move the INSERT keeps of it (a grip moved it, or its Origin was set).</summary>
            internal GeoPoint3 BaseOf(double[] now)
            {
                double[] shift = ShiftOf(now);
                return shift == null ? Base : new GeoPoint3(Base.X + shift[0], Base.Y + shift[1], Base.Z + shift[2]);
            }

            /// <summary>The end point at the values given: the block's own for a parameter that has no end point to drag.</summary>
            internal virtual GeoPoint3 EndOf(double[] now) => End;

            /// <summary>The move, in x and y, of the point a stretch or a move follows, at the value given; none for a parameter no stretch or move follows.</summary>
            internal virtual double[] Moved(double[] now) => new double[2];

            /// <summary>The move, in x and y, of the base point at the value given; none but of a linear parameter measured from its middle.</summary>
            internal virtual double[] BaseMoved(double[] now) => new double[2];

            /// <summary>The records of the cache the parameter gives, at the value given, carried by the move given (in x and y), or by none where it is null.</summary>
            internal abstract IEnumerable<KeyValuePair<string, List<KeyValuePair<int, string>>>> Records(
                double[] now,
                double[] carried
            );

            /// <summary>The base point and the end point of a parameter of two points, read; refused where they cannot be read or its distance is measured from its middle.</summary>
            protected static void TwoPoints(
                Param parameter,
                IReadOnlyList<DxfTypedValue> groups,
                string id,
                string kind,
                string block,
                string across = "0"
            )
            {
                List<DxfTypedValue> two = DxfDynamicProperties.Section(groups, "AcDbBlock2PtParameter");
                double[] from = DxfDynamicProperties.PointOf(two, 1010);
                double[] to = DxfDynamicProperties.PointOf(two, 1011);
                string location = DxfDynamicProperties.Text(two, 177)?.Trim();

                if (
                    id == null
                    || from == null
                    || to == null
                    || (location != null && location != "0" && location != across)
                )
                {
                    throw new NotSupportedException(
                        "A "
                            + kind
                            + " parameter of the block "
                            + block
                            + " is not one the library works out: its points cannot be read, or its distance is measured from its middle."
                    );
                }

                parameter.Id = id;
                parameter.ReadGrips(groups);
                parameter.Base = new GeoPoint3(from[0], from[1], from[2]);
                parameter.End = new GeoPoint3(to[0], to[1], to[2]);
            }

            /// <summary>A whole number of a code of a subclass; nought where there is none.</summary>
            internal static int FlagsOf(List<DxfTypedValue> own, int code) =>
                int.TryParse(
                    DxfDynamicProperties.Text(own, code)?.Trim(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int flags
                )
                    ? flags
                    : 0;

            /// <summary>A real of a code of a subclass; the value given where there is none.</summary>
            internal static double RealOf(List<DxfTypedValue> own, int code, double none) =>
                DxfDynamicProperties.Number(DxfDynamicProperties.Text(own, code), out double number) ? number : none;
        }

        /// <summary>A linear parameter: its node's id, its base point, the unit direction to its end point, its distance and its value set.</summary>
        private sealed class Linear : Param
        {
            private Allowed _set;

            internal double Distance { get; private set; }

            internal double UnitX { get; private set; }

            internal double UnitY { get; private set; }

            internal double UnitZ { get; private set; }

            /// <summary>
            /// Whether the distance is measured from the middle (177 1): a value set moves the base point back and the end point
            /// on, each by half, as AutoCAD 2021 set the Tail Width of its Arrows sample.
            /// </summary>
            internal bool Middle { get; private set; }

            /// <summary>The move, in x and y, of the base point at the value given: none, but back by half where the distance is measured from the middle.</summary>
            internal override double[] BaseMoved(double[] now)
            {
                if (!Middle)
                {
                    return new double[2];
                }

                double half = (now[0] - Distance) / 2.0;
                return new[] { -UnitX * half, -UnitY * half };
            }

            internal static Linear Of(IReadOnlyList<DxfTypedValue> groups, string id, string block)
            {
                List<DxfTypedValue> two = DxfDynamicProperties.Section(groups, "AcDbBlock2PtParameter");
                double[] from = DxfDynamicProperties.PointOf(two, 1010);
                double[] to = DxfDynamicProperties.PointOf(two, 1011);
                string location = DxfDynamicProperties.Text(two, 177)?.Trim();

                if (
                    id == null
                    || from == null
                    || to == null
                    || (location != null && location != "0" && location != "1")
                )
                {
                    throw new NotSupportedException(
                        "A linear parameter of the block "
                            + block
                            + " is not one the library works out: its points cannot be read."
                    );
                }

                double dx = to[0] - from[0],
                    dy = to[1] - from[1],
                    dz = to[2] - from[2];
                double length = Math.Sqrt(dx * dx + dy * dy + dz * dz);

                if (!(length > 0.0))
                {
                    throw new NotSupportedException(
                        "A linear parameter of the block " + block + " has its end point on its base point."
                    );
                }

                var linear = new Linear
                {
                    Id = id,
                    Base = new GeoPoint3(from[0], from[1], from[2]),
                    End = new GeoPoint3(to[0], to[1], to[2]),
                    Distance = length,
                    UnitX = dx / length,
                    UnitY = dy / length,
                    UnitZ = dz / length,
                    Own = new[] { length },
                    Middle = location == "1",
                };
                linear.ReadGrips(groups);
                linear._set = Allowed.Of(
                    DxfDynamicProperties.Section(groups, "AcDbBlockLinearParameter"),
                    96,
                    141,
                    175
                );
                return linear;
            }

            internal override bool Takes => true;

            /// <summary>The end point at the values given: the base point now, and along the line the distance.</summary>
            internal override GeoPoint3 EndOf(double[] now)
            {
                GeoPoint3 from = BaseOf(now);
                double[] back = BaseMoved(now);
                from = new GeoPoint3(from.X + back[0], from.Y + back[1], from.Z);
                return new GeoPoint3(from.X + UnitX * now[0], from.Y + UnitY * now[0], from.Z + UnitZ * now[0]);
            }

            /// <summary>The move of the end point: the base point's move, and along the line the distance now less the block's own.</summary>
            internal override double[] Moved(double[] now)
            {
                double change = (now[0] - Distance) * (Middle ? 0.5 : 1.0);
                double[] shift = ShiftOf(now);
                return shift == null
                    ? new[] { UnitX * change, UnitY * change }
                    : new[] { shift[0] + UnitX * change, shift[1] + UnitY * change };
            }

            internal override IEnumerable<KeyValuePair<string, List<KeyValuePair<int, string>>>> Records(
                double[] now,
                double[] carried
            )
            {
                double distance = now[0];
                GeoPoint3 from =
                    carried == null ? Base : new GeoPoint3(Base.X + carried[0], Base.Y + carried[1], Base.Z);
                double[] shift = ShiftOf(now);

                if (shift != null)
                {
                    from = new GeoPoint3(from.X + shift[0], from.Y + shift[1], from.Z + shift[2]);
                }

                double[] back = BaseMoved(now);
                from = new GeoPoint3(from.X + back[0], from.Y + back[1], from.Z);
                var end = new GeoPoint3(
                    from.X + UnitX * distance,
                    from.Y + UnitY * distance,
                    from.Z + UnitZ * distance
                );
                yield return Record(Id, PointsRecord(LinearKey, from, end));
            }

            /// <summary>A value, in the INSERT's units (the block's scaled), taken to the value set, as <see cref="Allowed.Distance"/> says.</summary>
            internal double Take(double value, double scale) => _set.Distance(value, scale, Own[0] * scale);

            /// <summary>Whether the parameter's value set holds nothing, so that a distance is taken to itself.</summary>
            internal bool Free => _set.Free;
        }

        /// <summary>
        /// A horizontal, a vertical or a radial constraint parameter: its node's id, its two points, its distance (along x, along
        /// y, or the radius from its base point, the centre) and its value set; the dimensional constraint of the block's
        /// network it drives; and its two points as the last solution of the constraints placed them, where one did.
        /// </summary>
        private sealed class Dimensional : Param
        {
            private Allowed _set;
            private string[] _key;

            internal DxfBlockConstraints.Dimension Dimension { get; set; }

            internal GeoPoint3? PlacedBase { get; set; }

            internal GeoPoint3? PlacedEnd { get; set; }

            /// <summary>The length the parameter shows between its two points as they are placed now; none of an angle.</summary>
            internal double Measured => Between(PlacedBase ?? Base, PlacedEnd ?? End);

            private double Between(GeoPoint3 from, GeoPoint3 to) =>
                _key == HorizontalKey ? Math.Abs(to.X - from.X)
                : _key == VerticalKey ? Math.Abs(to.Y - from.Y)
                : from.DistanceTo(to);

            /// <summary>Whether it is an angular parameter, its value an angle in radians from its base point round its vertex to its end point, the way its arc goes.</summary>
            internal bool Angular => _key == AngularKey;

            /// <summary>Whether it is a radial or a diameter parameter, its distance that of a circle or an arc.</summary>
            internal bool Round => _key == RadialKey || _key == DiametricKey;

            /// <summary>Whether it is an angular parameter the library sets: of no value set.</summary>
            internal bool Turns => Angular && _set.AllTurn;

            /// <summary>The vertex of an angular parameter, the block's own.</summary>
            internal GeoPoint3 Vertex { get; private set; }

            /// <summary>The vertex of an angular parameter as the last solution placed it, where one did.</summary>
            internal GeoPoint3? PlacedVertex { get; set; }

            /// <summary>Whether a flip has mirrored the parameter's points: its record's normal is then up (0, 0, 1), as AutoCAD 2021 wrote DoorWidth's flipped.</summary>
            internal bool Mirrored { get; set; }

            internal static Dimensional Of(string type, IReadOnlyList<DxfTypedValue> groups, string id, string block)
            {
                var dimensional = new Dimensional();
                bool diametric = type == "BLOCKDIAMETRICCONSTRAINTPARAMETER";
                TwoPoints(dimensional, groups, id, "constraint", block, diametric ? "1" : "0");
                GeoPoint3 from = dimensional.Base;
                GeoPoint3 to = dimensional.End;
                bool radial = type == "BLOCKRADIALCONSTRAINTPARAMETER";
                bool angular = type == "BLOCKANGULARCONSTRAINTPARAMETER";
                List<DxfTypedValue> subclass = DxfDynamicProperties.Section(
                    groups,
                    DxfDynamicProperties.ConstraintSubclass(type)
                );
                dimensional._key =
                    angular ? AngularKey
                    : diametric ? DiametricKey
                    : radial ? RadialKey
                    : type == "BLOCKALIGNEDCONSTRAINTPARAMETER" ? AlignedKey
                    : type == "BLOCKHORIZONTALCONSTRAINTPARAMETER" ? HorizontalKey
                    : VerticalKey;
                dimensional.Own = new[] { dimensional.Between(from, to) };
                dimensional._set = Allowed.Of(subclass, 96, 141, 175);

                if (angular)
                {
                    double[] vertex = DxfDynamicProperties.PointOf(subclass, 1011)
                        ?? throw new NotSupportedException(
                            "A constraint parameter of the block " + block + " has no vertex that can be read."
                        );
                    dimensional.Vertex = new GeoPoint3(vertex[0], vertex[1], vertex[2]);
                    double[] line = { vertex[0], vertex[1], vertex[2] };
                    double[] first = { from.X, from.Y, from.Z };
                    double[] second = { to.X, to.Y, to.Z };
                    dimensional.Own = new[]
                    {
                        DxfDynamicProperties.Clockwise(subclass, line, first, second)
                            ? DxfDynamicProperties.Sweep(line, second, first)
                            : DxfDynamicProperties.Sweep(line, first, second),
                    };
                }

                return dimensional;
            }

            /// <summary>Whether two distances are the same, to 1E-12 of the larger or of 1: a constraint parameter at such a distance keeps the block's own geometry.</summary>
            internal static bool Same(double a, double b) =>
                Math.Abs(a - b) <= 1E-12 * Math.Max(1.0, Math.Max(Math.Abs(a), Math.Abs(b)));

            internal override IEnumerable<KeyValuePair<string, List<KeyValuePair<int, string>>>> Records(
                double[] now,
                double[] carried
            )
            {
                List<KeyValuePair<int, string>> groups = PointsRecord(_key, PlacedBase ?? Base, PlacedEnd ?? End);

                if (Mirrored)
                {
                    groups[groups.Count - 1] = new KeyValuePair<int, string>(30, Real(1.0));
                }

                if (Angular)
                {
                    Point(groups, PlacedVertex ?? Vertex);
                }

                yield return Record(Id, groups);
            }

            /// <summary>A value, in the INSERT's units (the block's scaled), taken to the value set, as <see cref="Allowed.Distance"/> says.</summary>
            internal double Take(double value, double scale) => _set.Distance(value, scale, Own[0] * scale);

            /// <summary>
            /// An angle in radians, taken into a turn and to the value set, as <see cref="Allowed.AngleOfConstraint"/> says:
            /// AutoCAD 2021 read 5.283185 of an angular constraint parameter set to -1 and 0.216815 of one set to 6.5.
            /// </summary>
            internal double TakeAngle(double value, string block)
            {
                if (!_set.Admits(Own[0]))
                {
                    throw new NotSupportedException(
                        "An angular constraint parameter of the block "
                            + block
                            + " is not one the library sets: its own angle is outside its value set."
                    );
                }

                return _set.AngleOfConstraint(Normal(value), Own[0]);
            }
        }

        /// <summary>
        /// A value set of a parameter, as AutoCAD keeps one: its flags (1 a minimum, 2 a maximum, 4 an increment, 8 a list), its
        /// minimum, maximum and increment (three codes in a row) and its list (counted by a code of its own, each of the code
        /// after the increment's), kept from the least up and as it is written.
        /// </summary>
        private sealed class Allowed
        {
            private int _flags;
            private double _minimum;
            private double _maximum;
            private double _increment;
            private readonly List<double> _list = new List<double>();
            private readonly List<double> _written = new List<double>();

            /// <summary>Whether the set holds no minimum, maximum, increment or list: a value is taken to itself.</summary>
            internal bool Free => (_flags & 15) == 0;

            /// <summary>The set of a subclass of a parameter, of the codes of its flags, its minimum and its count.</summary>
            internal static Allowed Of(List<DxfTypedValue> own, int flags, int first, int count)
            {
                var set = new Allowed();
                int listed = -1;

                foreach (DxfTypedValue group in own)
                {
                    double number;

                    if (group.TypeCode == flags)
                    {
                        int.TryParse(
                            group.Value?.Trim(),
                            NumberStyles.Integer,
                            CultureInfo.InvariantCulture,
                            out set._flags
                        );
                    }
                    else if (group.TypeCode == first)
                    {
                        set._minimum = DxfDynamicProperties.Number(group.Value, out number) ? number : 0.0;
                    }
                    else if (group.TypeCode == first + 1)
                    {
                        set._maximum = DxfDynamicProperties.Number(group.Value, out number) ? number : 0.0;
                    }
                    else if (group.TypeCode == first + 2)
                    {
                        set._increment = DxfDynamicProperties.Number(group.Value, out number) ? number : 0.0;
                    }
                    else if (group.TypeCode == count)
                    {
                        int.TryParse(
                            group.Value?.Trim(),
                            NumberStyles.Integer,
                            CultureInfo.InvariantCulture,
                            out listed
                        );
                    }
                    else if (
                        group.TypeCode == first + 3
                        && listed > set._list.Count
                        && DxfDynamicProperties.Number(group.Value, out number)
                    )
                    {
                        set._list.Add(number);
                    }
                }

                set._written.AddRange(set._list);
                set._list.Sort();
                return set;
            }

            /// <summary>Whether the set bounds no angle of a turn: no list, no increment, no minimum above nought, and no maximum below a turn, as AutoCAD 2021 keeps the angular parameters it makes, from 0 to 6.283185.</summary>
            internal bool AllTurn =>
                (_flags & ~3) == 0
                && ((_flags & 1) == 0 || _minimum <= 0.0)
                && ((_flags & 2) == 0 || _maximum >= 2.0 * Math.PI - Tolerance.Default.EqualVector);

            /// <summary>
            /// A distance of a linear, an XY or a polar parameter, in the INSERT's units (the block's scaled), taken to the value
            /// set as AutoCAD 2021 took it, from the block's own distance (in the INSERT's units) whatever the value before: a list
            /// (flags 8) to its nearest value, a tie to the block's own where it is one of the two, else to the one written first,
            /// the lesser of a list written from the least up, as AutoCAD 2021 took all 358 ties of lists of 3 to 6 values of
            /// plugin D25b (278 of linear parameters, 47 of an XY and 33 of polar ones), from every value before and in two
            /// sessions alike: 75 to 100, 125 to 100 and 175 to 150 of 50, 100 ... 300 for an own 100, 125 to 100 and 225 to 250
            /// for an own 250, and 125 to 150 of the same list written from 300 down for an own 200; the block's own value is
            /// one of the list where the list was written without it, as AutoCAD 2021 took 120, 125 and 75 to the own 100 of the
            /// list 50, 150, 200, and 250 to 300 of the list written 300, 200, 50 (plugin D26b); else to the nearest step of
            /// the increment (flags 4) from the block's own distance, a tie to the step below, 95 to 90 for an own 100 as
            /// AutoCAD took all 100 such ties, within the minimum (flags 1) and the maximum (flags 2) as the body says, a
            /// constraint parameter's as the others' (check C47: 1 800 values of 300 blocks at random). Ties within the point
            /// tolerance of <see cref="Tolerance.Default"/>.
            /// </summary>
            internal double Distance(double value, double scale, double own)
            {
                double slack = Tolerance.Default.EqualPoint;

                if ((_flags & 8) != 0 && _written.Count > 0)
                {
                    // AutoCAD starts from the block's own value, listed or not, and takes a value of the list, in the order it is
                    // written, only where it is nearer the value asked.
                    int start = _written.FindIndex(v => Math.Abs(v * scale - own) <= slack);
                    double best = start < 0 ? own : _written[start] * scale;

                    foreach (double listed in _written)
                    {
                        double candidate = listed * scale;

                        if (Math.Abs(value - best) - Math.Abs(value - candidate) > slack)
                        {
                            best = candidate;
                        }
                    }

                    return best;
                }

                double taken = value;
                double step = _increment * scale;
                double minimum = _minimum * scale;

                if ((_flags & 4) != 0 && step > 0.0)
                {
                    // AutoCAD 2021 counts the steps of these from the block's own distance (plugin G40OPS), a tie to the step
                    // below, as it took 85 to 80, 65 to 60 and 75 to 70 (plugin v19).
                    double from = (value - own) / step;
                    double whole = Math.Floor(from);
                    double count = (from - whole) * step <= step - (from - whole) * step + slack ? whole : whole + 1.0;

                    // Below the minimum: the least step within it. Above the maximum: the greatest within it, though a value up
                    // to the maximum goes to the nearest step past it too, 200 to 207.01 of 102.01 to 200 by 15.
                    if ((_flags & 1) != 0 && value < minimum)
                    {
                        count = Math.Ceiling((minimum - slack - own) / step);
                    }
                    else if ((_flags & 2) != 0 && value > _maximum * scale)
                    {
                        count = Math.Floor((_maximum * scale + slack - own) / step);
                    }
                    else if ((_flags & 1) != 0 && own + count * step < minimum)
                    {
                        // Compared without the tolerance, as AutoCAD: of an own 132.01 the step 132.01 - 2 * 15 is
                        // 102.00999999999999, below a minimum of 102.01, and the first half step goes to 117.01.
                        count += 1.0;
                    }

                    return own + count * step;
                }

                if ((_flags & 1) != 0 && taken < minimum)
                {
                    taken = minimum;
                }

                if ((_flags & 2) != 0 && taken > _maximum * scale)
                {
                    taken = _maximum * scale;
                }

                return taken;
            }

            /// <summary>
            /// An angle, taken into a turn, taken to the value set round the circle, as AutoCAD 2021 took the angles of a rotation
            /// and a polar parameter (plugin D25, check dyn4): a list (flags 8) to the value nearest round the circle, 338 degrees
            /// to 0 of 0, 90, 180 and 270; else by the increment (flags 4, see <see cref="Stepped"/>), or without one an angle
            /// outside the minimum (flags 1) and the maximum (flags 2) to the one of them nearer round the circle (see
            /// <see cref="Bounded"/>), 300 degrees to 0 and 200 to 90 of 0 to 90. A tie, within the vector tolerance of
            /// <see cref="Tolerance.Default"/>, goes to the one behind the angle asked, clockwise, as <see cref="Tie"/> says. The
            /// block's own angle is one of a list written without it, as AutoCAD 2021 took 0.3 and 315 degrees to the own 0 of the
            /// list 90, 180 (plugin D26b). Read into a turn.
            /// </summary>
            internal double Angle(double value, double own)
            {
                double slack = Tolerance.Default.EqualVector;

                if ((_flags & 8) != 0 && _list.Count > 0)
                {
                    List<double> list = _list;

                    if (!_list.Exists(v => Round(v, own) <= slack))
                    {
                        list = new List<double>(_list) { own };
                        list.Sort();
                    }

                    double best = list[0];

                    for (int i = 1; i < list.Count; i++)
                    {
                        double nearer = Round(value, best) - Round(value, list[i]);

                        if (nearer > slack || (Math.Abs(nearer) <= slack && Tie(best, list[i], value) == list[i]))
                        {
                            best = list[i];
                        }
                    }

                    return Normal(best);
                }

                return (_flags & 4) != 0 && _increment > 0.0 ? Stepped(value, own) : Bounded(value, own);
            }

            /// <summary>
            /// An angle of a value set of no increment. AutoCAD 2021 bounds it only where the block's own angle stands from the
            /// minimum (nought where there is none) to the maximum (a turn): of a maximum of 100 and an own 250 it took every
            /// angle as asked, so too of 30 to 200 and an own 350, and of 300 to 60, which runs through nought. Both bounds with
            /// the own angle below them take from the own angle to the maximum: 30 to 200 and an own 10 took 290 to 10.
            /// </summary>
            private double Bounded(double value, double own)
            {
                double slack = Tolerance.Default.EqualVector;
                double low = (_flags & 1) != 0 ? _minimum : 0.0;
                double high = (_flags & 2) != 0 ? _maximum : Turn;

                if (low > high + slack || own > high + slack)
                {
                    return Normal(value);
                }

                if (own < low - slack)
                {
                    if ((_flags & 3) != 3)
                    {
                        return Normal(value);
                    }

                    low = own;
                }

                if (value < low - slack || value > high + slack)
                {
                    double off = Round(value, low) - Round(value, high);
                    return Normal(
                        off < -slack ? low
                        : off > slack ? high
                        : Tie(low, high, value)
                    );
                }

                return Normal(Math.Min(Math.Max(value, low), high));
            }

            /// <summary>
            /// An angle of a value set of an increment: to the nearest round the circle of the block's own angle and whole
            /// increments from it, as AutoCAD 2021 took 2 to 2.0954 of an own 0.0010 and steps of 15 degrees (Elevation sample).
            /// Without a minimum and a maximum the steps are those of the turn from nought to 2 pi: of an own 33 degrees and
            /// steps of 100 it took 0 to 333. With either, they are those from the minimum counterclockwise to the maximum, the
            /// missing one a whole turn's, or the block's own angle where that stands outside: a maximum of 100 with an own 250
            /// leaves 250 to 100, a minimum of 40 with an own 10 leaves 40 to 10. Both given and the own angle outside them, the
            /// bound nearer the own angle moves to it: 30 to 200 takes from 10 with an own 10 and to 250 with an own 250. An
            /// angle within that is a whole number of increments from the own one as plain numbers and not round the circle is
            /// refused: AutoCAD 2021 kept 310 degrees of steps of 25 from 10, between 300 and 60, whose steps run 320, 345, 10,
            /// 35 and 60, and took 330 of an own 180 to 340, by its rounding of 5.999999999999999 steps (check dyn4).
            /// </summary>
            private double Stepped(double value, double own)
            {
                double slack = Tolerance.Default.EqualVector;

                if ((_flags & 3) == 0)
                {
                    double first = own - Math.Floor((own + slack) / _increment) * _increment;
                    double last = first + Math.Floor((Turn - first + slack) / _increment) * _increment;
                    double below =
                        value < first ? last - Turn
                        : value >= last ? last
                        : own + Math.Floor((value - own) / _increment) * _increment;
                    double above =
                        value < first ? first
                        : value >= last ? first + Turn
                        : below + _increment;
                    double gap = (value - below) - (above - value);
                    return Normal(
                        gap < -slack ? below
                        : gap > slack ? above
                        : Tie(below, above, value)
                    );
                }

                bool least = (_flags & 1) != 0,
                    most = (_flags & 2) != 0;
                double low = least ? _minimum : 0.0;
                double high = most ? _maximum : Turn;

                // Twice for bounds written more than a turn apart, a maximum of -215 degrees below a minimum of 195.
                while (high < low - slack)
                {
                    high += Turn;
                }

                // The own angle within a turn from the low bound.
                double at = own < low - slack ? own + Turn : own;

                if (at > high + slack)
                {
                    bool raise = least && most ? at - high <= low + Turn - at : !most;

                    if (raise)
                    {
                        high = at;
                    }
                    else
                    {
                        at -= Turn;
                        low = at;
                    }
                }

                double taken = Nearest(value, at, low, high);
                double whole = (value - own) / _increment;

                if (
                    Math.Abs(whole - Math.Round(whole)) * _increment <= slack
                    && Normal(value - low) <= high - low + slack
                    && Round(value, taken) > slack
                )
                {
                    throw new NotSupportedException(
                        "The angle "
                            + (value * 180.0 / Math.PI).ToString("0.######", CultureInfo.InvariantCulture)
                            + " is a whole number of the steps from the block's own angle as a number and not round the circle, the steps not dividing a turn: AutoCAD 2021 keeps some such angles and steps others by its rounding, which the library does not work out."
                    );
                }

                return taken;
            }

            /// <summary>The nearest round the circle of the angle anchored at and whole increments from it that stand from the low to the high angle.</summary>
            private double Nearest(double value, double anchor, double low, double high)
            {
                double slack = Tolerance.Default.EqualVector;
                double first = Math.Ceiling((low - anchor - slack) / _increment);
                double last = Math.Floor((high - anchor + slack) / _increment);
                double best = anchor;

                foreach (double asked in new[] { value - Turn, value, value + Turn })
                {
                    double below = Math.Floor((asked - anchor) / _increment);

                    foreach (double step in new[] { below, below + 1.0 })
                    {
                        double angle = anchor + Math.Min(Math.Max(step, first), last) * _increment;
                        double nearer = Round(value, best) - Round(value, angle);

                        if (nearer > slack || (Math.Abs(nearer) <= slack && Tie(best, angle, value) == angle))
                        {
                            best = angle;
                        }
                    }
                }

                return Normal(best);
            }

            /// <summary>Whether the minimum and the maximum, where the set has them, hold the block's own angle.</summary>
            internal bool Admits(double own) =>
                (_flags & 8) != 0
                || (
                    own >= ((_flags & 1) != 0 ? _minimum : 0.0) - Tolerance.Default.EqualVector
                    && own <= ((_flags & 2) != 0 ? _maximum : Turn) + Tolerance.Default.EqualVector
                );

            /// <summary>
            /// An angle of an angular constraint parameter, taken into a turn, taken to the value set: as <see cref="Angle"/>,
            /// but the steps of an increment (flags 4) count from the block's own angle, not from the minimum, and the nearest
            /// round the circle of those within the minimum and the maximum is taken. Of steps of 20 degrees from 30 to 120 and
            /// an own 45, AutoCAD 2021 took 100 to 105 and 25 to 45; it took 359 of 360 values, of 30 lists, ranges and steps at
            /// random, as this does, the other one a tie, which it takes by its rounding (185 of 360 ties to the step nearer the
            /// own angle).
            /// </summary>
            internal double AngleOfConstraint(double value, double own)
            {
                if ((_flags & 8) != 0 || (_flags & 4) == 0 || !(_increment > 0.0))
                {
                    return Angle(value, own);
                }

                return Nearest(value, own, (_flags & 1) != 0 ? _minimum : 0.0, (_flags & 2) != 0 ? _maximum : Turn);
            }

            /// <summary>
            /// Of two angles as near to the angle asked round the circle, the one behind it, clockwise, as the step below a
            /// distance is taken; of two half a turn away either way, the lesser. AutoCAD 2021's own choice followed its rounding
            /// rather than a rule (plugin D25): of 58 ties of steps of 15 degrees, from nought and from 180, it took the step behind
            /// in 26 and the one ahead in 32, 52.5 to 45 and 7.5 to 15; of 32 ties of the list 0, 90, 180 and 270 it took the one
            /// behind in 23, 45 to 0, 225 to 180 and 315 to 270, and 135 to 180 each time, the list's 180 read a bit below pi.
            /// </summary>
            private static double Tie(double first, double second, double value)
            {
                double behind = Normal(value - first),
                    other = Normal(value - second);

                if (Math.Abs(behind - other) <= Tolerance.Default.EqualVector)
                {
                    return Math.Min(first, second);
                }

                return behind <= Math.PI ? first : second;
            }

            /// <summary>How far apart two angles are round the circle, from nought to pi.</summary>
            private static double Round(double a, double b)
            {
                double apart = Math.Abs(a - b) % Turn;
                return apart > Math.PI ? Turn - apart : apart;
            }
        }

        /// <summary>An XY parameter: its distances along x and along y, each measured from the base point the way the end point lies.</summary>
        private sealed class Planar : Param
        {
            private double _signX;
            private double _signY;
            private Allowed _x;
            private Allowed _y;

            internal static Planar Of(IReadOnlyList<DxfTypedValue> groups, string id, string block)
            {
                var planar = new Planar();
                TwoPoints(planar, groups, id, "XY", block);
                List<DxfTypedValue> own = DxfDynamicProperties.Section(groups, "AcDbBlockXYParameter");
                double dx = planar.End.X - planar.Base.X,
                    dy = planar.End.Y - planar.Base.Y;
                planar._x = Allowed.Of(own, 96, 142, 175);
                planar._y = Allowed.Of(own, 97, 146, 176);

                if (!(Math.Abs(dx) > 0.0) || !(Math.Abs(dy) > 0.0))
                {
                    throw new NotSupportedException(
                        "An XY parameter of the block "
                            + block
                            + " has its end point level with its base point along x or along y."
                    );
                }

                planar._signX = dx > 0.0 ? 1.0 : -1.0;
                planar._signY = dy > 0.0 ? 1.0 : -1.0;
                planar.Own = new[] { Math.Abs(dx), Math.Abs(dy) };
                return planar;
            }

            /// <summary>The way the end point lies from the base point along x and along y, 1 or -1 each.</summary>
            internal double[] Signs => new[] { _signX, _signY };

            /// <summary>A distance along x (part 0) or y (part 1), in the INSERT's units, taken to its value set, as <see cref="Allowed.Distance"/> says.</summary>
            internal double Take(int part, double value, double scale) =>
                (part == 0 ? _x : _y).Distance(value, scale, Own[part] * scale);

            /// <summary>Whether the value set of a distance (along x, part 0, or along y) holds nothing, so that a distance is taken to itself.</summary>
            internal bool Free(int part) => (part == 0 ? _x : _y).Free;

            internal override bool Takes => true;

            /// <summary>The end point at the values given: the base point now, and each distance along its axis, the way the end point lies.</summary>
            internal override GeoPoint3 EndOf(double[] now)
            {
                GeoPoint3 from = BaseOf(now);
                return new GeoPoint3(from.X + _signX * now[0], from.Y + _signY * now[1], from.Z);
            }

            /// <summary>The move of the end point: the base point's move, and each distance now less the block's own, the way the end point lies.</summary>
            internal override double[] Moved(double[] now)
            {
                double[] shift = ShiftOf(now);
                return shift == null
                    ? new[] { _signX * (now[0] - Own[0]), _signY * (now[1] - Own[1]) }
                    : new[] { shift[0] + _signX * (now[0] - Own[0]), shift[1] + _signY * (now[1] - Own[1]) };
            }

            internal override IEnumerable<KeyValuePair<string, List<KeyValuePair<int, string>>>> Records(
                double[] now,
                double[] carried
            )
            {
                double[] shift = ShiftOf(now);
                GeoPoint3 from =
                    shift == null ? Base : new GeoPoint3(Base.X + shift[0], Base.Y + shift[1], Base.Z + shift[2]);
                var end = new GeoPoint3(from.X + _signX * now[0], from.Y + _signY * now[1], End.Z + (from.Z - Base.Z));
                yield return Record(Id, PointsRecord(XYKey, from, end));
            }
        }

        /// <summary>A point parameter: its position's x and y.</summary>
        private sealed class Spot : Param
        {
            internal static Spot Of(IReadOnlyList<DxfTypedValue> groups, string id, string block)
            {
                double[] at = DxfDynamicProperties.PointOf(
                    DxfDynamicProperties.Section(groups, "AcDbBlock1PtParameter"),
                    1010
                );

                if (id == null || at == null)
                {
                    throw new NotSupportedException(
                        "A point parameter of the block "
                            + block
                            + " is not one the library works out: its position cannot be read."
                    );
                }

                var point = new GeoPoint3(at[0], at[1], at[2]);
                var spot = new Spot
                {
                    Id = id,
                    Base = point,
                    End = point,
                    Own = new[] { at[0], at[1] },
                };
                spot.ReadGrip(groups);
                return spot;
            }

            /// <summary>The position at the values given, level with the block's own along z.</summary>
            internal override GeoPoint3 EndOf(double[] now) => new GeoPoint3(now[0], now[1], Base.Z);

            /// <summary>The move of the position: where it is now less the block's own.</summary>
            internal override double[] Moved(double[] now) => new[] { now[0] - Own[0], now[1] - Own[1] };

            internal override IEnumerable<KeyValuePair<string, List<KeyValuePair<int, string>>>> Records(
                double[] now,
                double[] carried
            )
            {
                List<KeyValuePair<int, string>> groups = Head(PointKey);
                Point(groups, new GeoPoint3(now[0], now[1], Base.Z));
                yield return Record(Id, groups);
            }
        }

        /// <summary>A rotation parameter: the angle of its end point about its base point, from its base angle point.</summary>
        private sealed class Turning : Param
        {
            private double _radius;
            private double _from;
            private GeoPoint3 _baseAngle;
            private Allowed _set;

            internal static Turning Of(IReadOnlyList<DxfTypedValue> groups, string id, string block)
            {
                var turning = new Turning();
                TwoPoints(turning, groups, id, "rotation", block);
                List<DxfTypedValue> own = DxfDynamicProperties.Section(groups, "AcDbBlockRotationParameter");
                double[] basis = DxfDynamicProperties.PointOf(own, 1011);
                turning._set = Allowed.Of(own, 96, 141, 175);

                if (basis == null)
                {
                    throw new NotSupportedException(
                        "A rotation parameter of the block "
                            + block
                            + " is not one the library works out: its base angle cannot be read."
                    );
                }

                double dx = turning.End.X - turning.Base.X,
                    dy = turning.End.Y - turning.Base.Y;
                turning._radius = Math.Sqrt(dx * dx + dy * dy);

                if (!(turning._radius > 0.0))
                {
                    throw new NotSupportedException(
                        "A rotation parameter of the block " + block + " has its end point on its base point."
                    );
                }

                turning._baseAngle = new GeoPoint3(basis[0], basis[1], basis[2]);
                turning._from = Math.Atan2(basis[1] - turning.Base.Y, basis[0] - turning.Base.X);
                turning.Own = new[] { Normal(Math.Atan2(dy, dx) - turning._from) };
                return turning;
            }

            /// <summary>An angle taken to the value set, as <see cref="Allowed.Angle"/> says.</summary>
            internal double Take(double value) => _set.Angle(value, Own[0]);

            /// <summary>The angle of a point at the offset given from the base point, from the base angle, as the value set takes it.</summary>
            internal double AngleOf(double dx, double dy) => Normal(Math.Atan2(dy, dx) - _from);

            /// <summary>The end point at the values given: on the circle about the base point, the angle from the base angle.</summary>
            internal override GeoPoint3 EndOf(double[] now) =>
                new GeoPoint3(
                    Base.X + _radius * Math.Cos(_from + now[0]),
                    Base.Y + _radius * Math.Sin(_from + now[0]),
                    End.Z
                );

            internal override IEnumerable<KeyValuePair<string, List<KeyValuePair<int, string>>>> Records(
                double[] now,
                double[] carried
            )
            {
                double angle = _from + now[0];
                var from = carried == null ? Base : new GeoPoint3(Base.X + carried[0], Base.Y + carried[1], Base.Z);
                var end = new GeoPoint3(from.X + _radius * Math.Cos(angle), from.Y + _radius * Math.Sin(angle), End.Z);
                List<KeyValuePair<int, string>> groups = PointsRecord(RotationKey, from, end);
                // The base angle point goes with the base point, as AutoCAD 2021 kept that of a symbol a move carried.
                Point(
                    groups,
                    carried == null
                        ? _baseAngle
                        : new GeoPoint3(_baseAngle.X + carried[0], _baseAngle.Y + carried[1], _baseAngle.Z)
                );
                yield return Record(Id, groups);
            }
        }

        /// <summary>
        /// A polar parameter: the distance from its base point to its end point and the angle of that line from the block's x
        /// axis, each with its value set.
        /// </summary>
        private sealed class Polar : Param
        {
            private Allowed _distance;
            private Allowed _angle;

            /// <summary>Whether the distance is measured from the middle (177 1), whose grips are not moved.</summary>
            internal bool Middle { get; private set; }

            internal static Polar Of(IReadOnlyList<DxfTypedValue> groups, string id, string block)
            {
                var polar = new Polar();
                // A polar parameter measured from its middle (177 1) is set and drawn as one measured from its start: AutoCAD
                // 2021 moved and scaled by both alike.
                TwoPoints(polar, groups, id, "polar", block, "1");
                polar.Middle =
                    DxfDynamicProperties
                        .Text(DxfDynamicProperties.Section(groups, "AcDbBlock2PtParameter"), 177)
                        ?.Trim() == "1";
                List<DxfTypedValue> own = DxfDynamicProperties.Section(groups, "AcDbBlockPolarParameter");
                double dx = polar.End.X - polar.Base.X,
                    dy = polar.End.Y - polar.Base.Y;

                if (!(Math.Abs(dx) + Math.Abs(dy) > 0.0))
                {
                    throw new NotSupportedException(
                        "A polar parameter of the block " + block + " has its end point over its base point."
                    );
                }

                polar.DistanceName = DxfReader.Decode(DxfDynamicProperties.Text(own, 305) ?? string.Empty);
                polar.AngleName = DxfReader.Decode(DxfDynamicProperties.Text(own, 307) ?? string.Empty);
                polar._distance = Allowed.Of(own, 96, 141, 175);
                polar._angle = Allowed.Of(own, 97, 145, 176);
                polar.Own = new[] { polar.Base.GetVectorTo(polar.End).Length, Normal(Math.Atan2(dy, dx)) };
                return polar;
            }

            /// <summary>A distance (part 0), in the INSERT's units, or an angle (part 1), taken to its value set, as <see cref="Allowed"/> says.</summary>
            internal double Take(int part, double value, double scale) =>
                part == 0 ? _distance.Distance(value, scale, Own[0] * scale) : _angle.Angle(value, Own[1]);

            /// <summary>Whether the value set of the distance (part 0) or of the angle holds nothing, so that a value is taken to itself.</summary>
            internal bool Free(int part) => (part == 0 ? _distance : _angle).Free;

            internal override bool Takes => true;

            /// <summary>The base point now: the block's own, moved by the move the INSERT keeps of it (a grip moved it).</summary>
            internal GeoPoint3 BaseAt(double[] now)
            {
                double[] shift = ShiftOf(now);
                return shift == null ? Base : new GeoPoint3(Base.X + shift[0], Base.Y + shift[1], Base.Z + shift[2]);
            }

            /// <summary>
            /// The distance and the angle the block's own end point has from the base point now: the block's own values where
            /// the base point stays, else those of the line from the base point moved to the block's own end point, which the
            /// polar stretch measures its turn and its move from, as AutoCAD 2021 worked it after a base grip took the base
            /// point (plugin GhDy3a).
            /// </summary>
            internal double[] OwnFrom(double[] now)
            {
                double[] shift = ShiftOf(now);

                if (shift == null)
                {
                    return Own;
                }

                double dx = End.X - (Base.X + shift[0]),
                    dy = End.Y - (Base.Y + shift[1]),
                    dz = End.Z - (Base.Z + shift[2]);
                return new[] { Math.Sqrt(dx * dx + dy * dy + dz * dz), Normal(Math.Atan2(dy, dx)) };
            }

            /// <summary>The end point at the distance and the angle given from the base point now, level with the block's own along z.</summary>
            internal GeoPoint3 EndAt(double[] now)
            {
                GeoPoint3 from = BaseAt(now);
                return new GeoPoint3(
                    from.X + now[0] * Math.Cos(now[1]),
                    from.Y + now[0] * Math.Sin(now[1]),
                    End.Z + (from.Z - Base.Z)
                );
            }

            /// <summary>The end point now: the block's own at the values it has from the base point now, else at the distance and the angle given.</summary>
            internal GeoPoint3 EndNow(double[] now)
            {
                double[] own = OwnFrom(now);
                return now[0] == own[0] && now[1] == own[1] ? End : EndAt(now);
            }

            internal override GeoPoint3 EndOf(double[] now) => EndNow(now);

            /// <summary>The move of the end point, which a stretch or a move tied to it follows: where it is now less the block's own; none at the block's own values.</summary>
            internal override double[] Moved(double[] now)
            {
                GeoPoint3 end = EndNow(now);
                return new[] { end.X - End.X, end.Y - End.Y };
            }

            /// <summary>
            /// What a polar stretch does at the values given: to a point it holds, the turn about the base point (where the INSERT
            /// keeps it, the one a grip moved it to) by the angle less the block's own end point's from there, then the move along
            /// the line by the distance less its own (<paramref name="turnOnly"/> false); to a point it does not hold and an
            /// entity it turns only, the turn alone. Null where it changes nothing.
            /// </summary>
            internal GeoTransform3 Turned(double[] now, bool turnOnly)
            {
                double[] trail = TrailOf(now);
                return trail == null ? TurnedFromOwn(now, turnOnly) : Walked(trail, turnOnly);
            }

            // How far two moves, of the base point and of the end point, may differ and still be one move of both.
            private const double SlideTolerance = 1E-9;

            /// <summary>The names of the properties of the distance and of the angle, as the INSERT's history keeps them.</summary>
            internal string DistanceName { get; private set; }

            /// <summary>The name of the property of the angle: see <see cref="DistanceName"/>.</summary>
            internal string AngleName { get; private set; }

            /// <summary>
            /// The number of values <see cref="Param.Fresh"/> makes for a polar parameter before a trail: its distance and angle,
            /// and the six of the base point's move.
            /// </summary>
            private int TrailAt => Own.Length + 6;

            /// <summary>
            /// The trail kept after the values <see cref="Param.Fresh"/> made, if any: the base point and the end point (x, y, z
            /// each) the parameter stood at after each grip edit the INSERT's history keeps, the block's own first; null where
            /// there is none, which is where the edits give what the block's own end point, turned and moved from the base point
            /// now, gives.
            /// </summary>
            internal double[] TrailOf(double[] now)
            {
                int at = TrailAt;

                if (now.Length <= at || !(now[at] >= 2.0))
                {
                    return null;
                }

                var trail = new double[(int)now[at] * 6];
                Array.Copy(now, at + 1, trail, 0, trail.Length);
                return trail;
            }

            /// <summary>The values given with the trail given kept after them, the states as three-point pairs; none kept where it is null.</summary>
            internal double[] WithTrail(double[] now, List<GeoPoint3[]> states)
            {
                int at = TrailAt;
                int count = states == null ? 0 : states.Count;
                var kept = new double[count == 0 ? Math.Min(now.Length, at) : at + 1 + count * 6];
                Array.Copy(now, kept, Math.Min(now.Length, at));

                if (count == 0)
                {
                    return kept;
                }

                kept[at] = count;

                for (int i = 0; i < count; i++)
                {
                    GeoPoint3 from = states[i][0],
                        to = states[i][1];
                    int p = at + 1 + i * 6;
                    kept[p] = from.X;
                    kept[p + 1] = from.Y;
                    kept[p + 2] = from.Z;
                    kept[p + 3] = to.X;
                    kept[p + 4] = to.Y;
                    kept[p + 5] = to.Z;
                }

                return kept;
            }

            /// <summary>
            /// What the grip edits of a trail give an entity, one after the other as AutoCAD 2021 worked them (plugin GhDb4a):
            /// each edit turns the entities as they stand about the base point as it stands then, by the angle the end point
            /// goes through from there, and moves the points the stretch holds along the new direction by the distance it
            /// gains; an edit that leaves the end point where it was (a base grip dragged) does nothing. Null where nothing is
            /// turned or moved.
            /// </summary>
            private static GeoTransform3 Walked(double[] trail, bool turnOnly)
            {
                GeoTransform3 total = null;

                for (int i = 6; i + 5 < trail.Length; i += 6)
                {
                    // An edit that took the base point and the end point by the same move (an Origin set) changes nothing: the
                    // stretch measures the distance and the angle of the end point from the base point, and AutoCAD 2021 left
                    // the lines where they were (plugin GhDb4a).
                    if (
                        Math.Abs(trail[i] - trail[i - 6] - (trail[i + 3] - trail[i - 3])) <= SlideTolerance
                        && Math.Abs(trail[i + 1] - trail[i - 5] - (trail[i + 4] - trail[i - 2])) <= SlideTolerance
                    )
                    {
                        continue;
                    }

                    var from = new GeoPoint3(trail[i], trail[i + 1], trail[i + 2]);
                    double ox = trail[i - 3] - from.X,
                        oy = trail[i - 2] - from.Y,
                        nx = trail[i + 3] - from.X,
                        ny = trail[i + 4] - from.Y;
                    double was = Math.Atan2(oy, ox),
                        now = Math.Atan2(ny, nx);
                    double angle = now - was;
                    double change = turnOnly ? 0.0 : Math.Sqrt(nx * nx + ny * ny) - Math.Sqrt(ox * ox + oy * oy);

                    if (angle == 0.0 && change == 0.0)
                    {
                        continue;
                    }

                    GeoTransform3 turn = GeoTransform3.RotationAxis(from, new GeoVector3(0, 0, 1), angle);
                    GeoTransform3 step =
                        change == 0.0
                            ? turn
                            : GeoTransform3
                                .Translation(new GeoVector3(change * Math.Cos(now), change * Math.Sin(now), 0.0))
                                .Multiply(turn);
                    total = total == null ? step : step.Multiply(total);
                }

                return total;
            }

            /// <summary>What a polar stretch does at the values given, the end point worked from the block's own: see <see cref="Turned"/>.</summary>
            internal GeoTransform3 TurnedFromOwn(double[] now, bool turnOnly)
            {
                double[] own = OwnFrom(now);
                double angle = now[1] - own[1];
                double change = turnOnly ? 0.0 : now[0] - own[0];

                if (angle == 0.0 && change == 0.0)
                {
                    return null;
                }

                GeoTransform3 turn = GeoTransform3.RotationAxis(BaseAt(now), new GeoVector3(0, 0, 1), angle);
                return change == 0.0
                    ? turn
                    : GeoTransform3
                        .Translation(new GeoVector3(change * Math.Cos(now[1]), change * Math.Sin(now[1]), 0.0))
                        .Multiply(turn);
            }

            internal override IEnumerable<KeyValuePair<string, List<KeyValuePair<int, string>>>> Records(
                double[] now,
                double[] carried
            )
            {
                GeoPoint3 from = BaseAt(now);
                List<KeyValuePair<int, string>> groups = PointsRecord(PolarKey, from, EndAt(now));
                Point(groups, new GeoPoint3(from.X + 10.0, from.Y, from.Z));
                yield return Record(Id, groups);
            }
        }

        /// <summary>A flip parameter: its reflection line, and the id of its grip, whose state AutoCAD keeps in the cache too.</summary>
        private sealed class Mirror : Param
        {
            private string _grip;

            internal static Mirror Of(IReadOnlyList<DxfTypedValue> groups, string id, string block)
            {
                var mirror = new Mirror();
                TwoPoints(mirror, groups, id, "flip", block);
                mirror._grip = DxfDynamicProperties
                    .Text(DxfDynamicProperties.Section(groups, "AcDbBlock2PtParameter"), 91)
                    ?.Trim();

                if (!(Math.Abs(mirror.End.X - mirror.Base.X) + Math.Abs(mirror.End.Y - mirror.Base.Y) > 0.0))
                {
                    throw new NotSupportedException(
                        "A flip parameter of the block "
                            + block
                            + " has its reflection line of no length along x and y."
                    );
                }

                mirror.Own = new[] { 0.0 };
                return mirror;
            }

            internal override IEnumerable<KeyValuePair<string, List<KeyValuePair<int, string>>>> Records(
                double[] now,
                double[] carried
            )
            {
                string state = now[0] == 1.0 ? "1" : "0";
                GeoVector3 by =
                    carried == null ? new GeoVector3(0.0, 0.0, 0.0) : new GeoVector3(carried[0], carried[1], 0.0);
                List<KeyValuePair<int, string>> groups = PointsRecord(FlipKey, Base + by, End + by);
                groups.Add(new KeyValuePair<int, string>(70, state));
                yield return Record(Id, groups);

                if (_grip != null && _grip != "0")
                {
                    List<KeyValuePair<int, string>> grip = Head(FlipGripKey);
                    grip.Add(new KeyValuePair<int, string>(70, "0"));
                    grip.Add(new KeyValuePair<int, string>(70, state));
                    yield return Record(_grip, grip);
                }
            }
        }

        /// <summary>
        /// An action: its node's id, its kind, the parameter it follows, and what it works on: the points a stretch holds, by
        /// the entity's handle, or the entities another action moves whole.
        /// </summary>
        private sealed class BlockAction
        {
            internal string Id { get; private set; }

            internal ActionKind Kind { get; private set; }

            internal string Parameter { get; private set; }

            internal List<KeyValuePair<string, List<int>>> Held { get; } = new List<KeyValuePair<string, List<int>>>();

            /// <summary>
            /// The entities the action works on whole: for a stretch those it lists and names no point of (<see cref="Listed"/>),
            /// but for an attribute definition not locked in the block.
            /// </summary>
            internal List<string> Entities { get; } = new List<string>();

            /// <summary>All a stretch lists (330): entities, nodes and grips; empty for the others.</summary>
            internal List<string> Listed { get; } = new List<string>();

            /// <summary>The distance multiplier of a stretch or a move (140); 1 for the others.</summary>
            internal double Multiplier { get; private set; } = 1.0;

            /// <summary>The angle offset of a stretch or a move (141), in radians; nought for the others.</summary>
            internal double Offset { get; private set; }

            /// <summary>The column offset of an array (141).</summary>
            internal double Columns { get; private set; }

            /// <summary>The row offset of an array (140).</summary>
            internal double Rows { get; private set; }

            /// <summary>Whether a stretch or a move takes its x from its parameter's base point (BaseXDelta) rather than its end point.</summary>
            internal bool ByBaseX { get; private set; }

            /// <summary>The same for y (BaseYDelta).</summary>
            internal bool ByBaseY { get; private set; }

            /// <summary>
            /// Whether a move follows its point where a flip takes it: the action of a point parameter with Chain actions on,
            /// held by a flip that mirrors nothing the move works on. AutoCAD 2021 ran it again at the flip: a point at (10, 8)
            /// flipped about the x axis took a circle at (30, 8) to (30, -8). Without Chain actions the circle stays.
            /// </summary>
            internal bool FollowsFlip { get; set; }

            /// <summary>The handle of the action's node, which a move that takes the action along lists among what it moves.</summary>
            internal string Handle { get; set; }

            /// <summary>The node ids of the parameters a move carries (the 91s its 70 counts), in their order; none for the others.</summary>
            internal List<string> Carried { get; } = new List<string>();

            /// <summary>The points a rotate or a scale takes along whose moves it runs (see <see cref="Block"/>'s <c>TurnsAlong</c>).</summary>
            internal HashSet<string> Fires { get; } = new HashSet<string>(StringComparer.Ordinal);

            /// <summary>
            /// The point a scale or a rotate of an independent base point works about, 1011 and 1012 together, as AutoCAD 2021
            /// scaled and turned lines about (9, 4) of 1011 (7, 3) and 1012 (2, 1) (check df4); null for the others, which work
            /// about their parameter's base point.
            /// </summary>
            internal GeoPoint3? Independent { get; private set; }

            /// <summary>The point a scale or a rotate following a parameter works about.</summary>
            internal GeoPoint3 Pivot(Param parameter) => Independent ?? parameter.Base;

            /// <summary>
            /// The points of other parameters a stretch holds (the 95s its 75 counts, each with its 94s): 0 the base point and 1
            /// the end point, and 0 the position of a point parameter; none for the others.
            /// </summary>
            internal List<KeyValuePair<string, List<int>>> Points { get; } =
                new List<KeyValuePair<string, List<int>>>();

            /// <summary>The parameters of which a stretch moves one point, their other staying, as <see cref="Block.HoldPoints"/> tells.</summary>
            internal List<Param> Pushed { get; } = new List<Param>();

            /// <summary>
            /// The linear parameters whose base point alone a stretch holds, the end staying: the base point moves with the
            /// stretch and the distance takes it up (<see cref="Block.HoldPoints"/>).
            /// </summary>
            internal List<Param> Based { get; } = new List<Param>();

            /// <summary>The ids of the scales and rotates of an independent base point a move carries, their points going with it.</summary>
            internal List<string> Pivots { get; } = new List<string>();

            /// <summary>Whether a move carries the base point with all the block, and so moves the INSERT (<see cref="Block.MoveWhole"/>).</summary>
            internal bool MovesInsert { get; set; }

            /// <summary>Whether a stretch holds the base point of a flip parameter's line alone (<see cref="Block.Stands"/>).</summary>
            internal bool HoldsMirrorBase { get; set; }

            /// <summary>Whether a stretch holds the block's base point, an edge of the graph leading to it (<see cref="Block.Stands"/>).</summary>
            internal bool HoldsBase { get; set; }

            /// <summary>Whether a stretch by an end point holds the block's base point, an edge of the graph leading to it: the point, and the INSERT, go with the stretch.</summary>
            internal bool MovesBase { get; set; }

            /// <summary>The nodes a stretch takes along that have nothing to work out: a lookup, a visibility or an alignment parameter.</summary>
            internal List<string> Along { get; } = new List<string>();

            /// <summary>
            /// Whether the stretch is one of a tie's that another stretch of the tie works for (<see cref="Block.Tie"/>): it
            /// moves nothing, so the tie's one move is made once.
            /// </summary>
            internal bool Idle { get; set; }

            /// <summary>The handles of the entities a polar stretch turns only (its 331s); none for the others.</summary>
            internal List<string> Turned { get; } = new List<string>();

            /// <summary>
            /// A polar stretch action: the polar parameter it follows by its end point (the six connections EndXDelta,
            /// EndYDelta, Base, End, UpdatedBase and UpdatedEnd of one node), its selection (330), the entities it turns only
            /// (331 counted by 72), each entity it stretches with the indices of its points in the frame (332, the count 75 and
            /// the indices 76, counted by 74), as AutoCAD saved those of ACadSharp's sample and of its Annotation sample;
            /// refused where it follows the base point, has codes (78) or a distance multiplier or an angle offset other than 1
            /// and nought, whose working AutoCAD's samples do not show.
            /// </summary>
            internal static BlockAction PolarStretched(IReadOnlyList<DxfTypedValue> groups, string id, string block)
            {
                var stretch = new BlockAction { Id = id, Kind = ActionKind.PolarStretch };
                DxfDynamicProperties
                    .Section(groups, "AcDbBlockAction")
                    .FindAll(g => g.TypeCode == 330)
                    .ForEach(g => stretch.Entities.Add(g.Value?.Trim()));
                List<DxfTypedValue> own = DxfDynamicProperties.Section(groups, "AcDbBlockPolarStretchAction");
                var nodes = new List<string>();
                var connections = new List<string>();
                int codes = 0;
                double multiplier = 1.0,
                    angle = 0.0;
                bool held = false;

                foreach (DxfTypedValue group in own)
                {
                    string text = group.Value?.Trim();

                    switch (group.TypeCode)
                    {
                        case 92:
                        case 93:
                        case 94:
                        case 95:
                        case 96:
                        case 97:
                            nodes.Add(text);
                            break;
                        case 301:
                        case 302:
                        case 303:
                        case 304:
                        case 305:
                        case 306:
                            connections.Add(text);
                            break;
                        case 331:
                            stretch.Turned.Add(text);
                            break;
                        case 74:
                            held = true;
                            break;
                        case 332:
                            stretch.Held.Add(new KeyValuePair<string, List<int>>(text, new List<int>()));
                            break;
                        case 76:
                            if (
                                held
                                && stretch.Held.Count > 0
                                && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int index)
                            )
                            {
                                stretch.Held[stretch.Held.Count - 1].Value.Add(index);
                            }

                            break;
                        case 78:
                            int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out codes);
                            held = false;
                            break;
                        case 141:
                            DxfDynamicProperties.Number(text, out multiplier);
                            break;
                        case 140:
                            DxfDynamicProperties.Number(text, out angle);
                            break;
                    }
                }

                double slack = Tolerance.Default.EqualVector;

                if (
                    id == null
                    || nodes.Count != 6
                    || nodes.Exists(n => n == null || n != nodes[0])
                    || connections.Count != 6
                    || connections[0] != "EndXDelta"
                    || connections[1] != "EndYDelta"
                    || codes != 0
                    || Math.Abs(multiplier - 1.0) > slack
                    || Math.Abs(angle) > slack
                )
                {
                    throw new NotSupportedException(
                        "A polar stretch of the block "
                            + block
                            + " is not one the library works out: it works out a polar stretch by the end point of a polar parameter, of the distance multiplier 1 and the angle offset nought."
                    );
                }

                stretch.Parameter = nodes[0];
                stretch._x = nodes[0];
                stretch._y = nodes[0];
                return stretch;
            }

            /// <summary>A move in x and y times the multiplier and turned by the offset, counter-clockwise.</summary>
            internal double[] Factored(double[] move)
            {
                if (Multiplier == 1.0 && Offset == 0.0)
                {
                    return move;
                }

                double cos = Math.Cos(Offset),
                    sin = Math.Sin(Offset);
                return new[]
                {
                    Multiplier * (cos * move[0] - sin * move[1]),
                    Multiplier * (sin * move[0] + cos * move[1]),
                };
            }

            // The connections and the numbers read, checked against the parameter once the graph is read.
            private string _x;
            private string _y;
            private string _xBy;
            private string _yBy;
            private int _xyType;

            // The part of a move of an XY parameter's point the action follows: its distance type (280), 1 along x alone, 2
            // along y alone, as AutoCAD 2021 moved by each.
            internal double[] Followed(Param parameter, double[] move) =>
                !(parameter is Planar) || (_xyType != 1 && _xyType != 2) ? move
                : _xyType == 1 ? new[] { move[0], 0.0 }
                : new[] { 0.0, move[1] };

            internal static BlockAction Stretched(IReadOnlyList<DxfTypedValue> groups, string id, string block)
            {
                var stretch = new BlockAction { Id = id, Kind = ActionKind.Stretch };
                DxfDynamicProperties
                    .Section(groups, "AcDbBlockAction")
                    .FindAll(g => g.TypeCode == 330)
                    .ForEach(g => stretch.Listed.Add(g.Value?.Trim()));
                List<DxfTypedValue> own = DxfDynamicProperties.Section(groups, "AcDbBlockStretchAction");
                bool entities = false;
                double multiplier = 1.0,
                    angle = 0.0;
                int parameters = 0;

                foreach (DxfTypedValue group in own)
                {
                    string text = group.Value?.Trim();

                    switch (group.TypeCode)
                    {
                        case 92:
                            stretch._x = text;
                            break;
                        case 93:
                            stretch._y = text;
                            break;
                        case 301:
                            stretch._xBy = text;
                            break;
                        case 302:
                            stretch._yBy = text;
                            break;
                        case 73:
                            entities = true;
                            break;
                        case 331:
                            stretch.Held.Add(new KeyValuePair<string, List<int>>(text, new List<int>()));
                            break;
                        case 94:
                            if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int index))
                            {
                                if (entities && stretch.Held.Count > 0)
                                {
                                    stretch.Held[stretch.Held.Count - 1].Value.Add(index);
                                }
                                else if (!entities && stretch.Points.Count > 0)
                                {
                                    stretch.Points[stretch.Points.Count - 1].Value.Add(index);
                                }
                            }

                            break;
                        case 75:
                            int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out parameters);
                            entities = false;
                            break;
                        case 95:
                            stretch.Points.Add(new KeyValuePair<string, List<int>>(text, new List<int>()));
                            break;
                        case 140:
                            DxfDynamicProperties.Number(text, out multiplier);
                            break;
                        case 141:
                            DxfDynamicProperties.Number(text, out angle);
                            break;
                        case 280:
                            int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out stretch._xyType);
                            break;
                    }
                }

                double slack = Tolerance.Default.EqualVector;
                stretch.ByBaseX = stretch._xBy == "BaseXDelta";
                stretch.ByBaseY = stretch._yBy == "BaseYDelta";

                if (
                    id == null
                    || stretch._x == null
                    || stretch._x != stretch._y
                    || !(stretch.ByBaseX || stretch._xBy == "EndXDelta")
                    || !(stretch.ByBaseY || stretch._yBy == "EndYDelta")
                    || parameters != stretch.Points.Count
                )
                {
                    throw new NotSupportedException(
                        "A stretch of the block "
                            + block
                            + " is not one the library works out: it works out a stretch by the end point or the base point of a linear, an XY or a polar parameter."
                    );
                }

                stretch.Parameter = stretch._x;
                stretch.Multiplier = Math.Abs(multiplier - 1.0) <= slack ? 1.0 : multiplier;
                stretch.Offset = Math.Abs(angle) <= slack ? 0.0 : angle;
                return stretch;
            }

            /// <summary>
            /// A move, a scale, a rotate or a flip action: the parameter it follows, its connections, the entities it works on,
            /// and the parameters a move carries: the node ids (91) the count of its head (70) gives, as LibreDWG reads them,
            /// each a parameter its entities (330) hold too, as AutoCAD's Block Editor writes a move whose selection holds one.
            /// </summary>
            internal static BlockAction Of(string type, IReadOnlyList<DxfTypedValue> groups, string id, string block)
            {
                var action = new BlockAction { Id = id };
                List<DxfTypedValue> head = DxfDynamicProperties.Section(groups, "AcDbBlockAction");
                int carried = Param.FlagsOf(head, 70);

                foreach (DxfTypedValue group in head)
                {
                    if (group.TypeCode == 330)
                    {
                        action.Entities.Add(group.Value?.Trim());
                    }
                    else if (group.TypeCode == 91)
                    {
                        action.Carried.Add(group.Value?.Trim());
                    }
                }

                double slack = Tolerance.Default.EqualVector;
                bool known;

                if (type == "BLOCKMOVEACTION")
                {
                    action.Kind = ActionKind.Move;
                    List<DxfTypedValue> own = DxfDynamicProperties.Section(groups, "AcDbBlockMoveAction");
                    action._x = DxfDynamicProperties.Text(own, 92)?.Trim();
                    action._y = DxfDynamicProperties.Text(own, 93)?.Trim();
                    action._xBy = DxfDynamicProperties.Text(own, 301)?.Trim();
                    action._yBy = DxfDynamicProperties.Text(own, 302)?.Trim();
                    action._xyType = Param.FlagsOf(own, 280);
                    action.ByBaseX = action._xBy == "BaseXDelta";
                    action.ByBaseY = action._yBy == "BaseYDelta";
                    double multiplier = Param.RealOf(own, 140, 1.0),
                        angle = Param.RealOf(own, 141, 0.0);
                    action.Multiplier = Math.Abs(multiplier - 1.0) <= slack ? 1.0 : multiplier;
                    action.Offset = Math.Abs(angle) <= slack ? 0.0 : angle;
                    known = carried == action.Carried.Count && !action.Carried.Contains(null);
                }
                else if (type == "BLOCKARRAYACTION")
                {
                    action.Kind = ActionKind.Array;
                    List<DxfTypedValue> own = DxfDynamicProperties.Section(groups, "AcDbBlockArrayAction");
                    action._x = DxfDynamicProperties.Text(own, 92)?.Trim();
                    action._y = DxfDynamicProperties.Text(own, 93)?.Trim();
                    action._xBy = DxfDynamicProperties.Text(own, 301)?.Trim();
                    action._yBy = DxfDynamicProperties.Text(own, 302)?.Trim();
                    action.Rows = Param.RealOf(own, 140, 0.0);
                    action.Columns = Param.RealOf(own, 141, 0.0);
                    known =
                        action._xBy == "Base"
                        && action._yBy == "End"
                        && action.Columns > Tolerance.Default.EqualPoint
                        && DxfDynamicProperties.Text(own, 94)?.Trim() == action._x
                        && DxfDynamicProperties.Text(own, 95)?.Trim() == action._x;
                }
                else if (type == "BLOCKFLIPACTION")
                {
                    action.Kind = ActionKind.Flip;
                    List<DxfTypedValue> own = DxfDynamicProperties.Section(groups, "AcDbBlockFlipAction");
                    action._x = DxfDynamicProperties.Text(own, 92)?.Trim();
                    action._y = DxfDynamicProperties.Text(own, 93)?.Trim();
                    action._xBy = DxfDynamicProperties.Text(own, 301)?.Trim();
                    known = action._xBy == "Flip" && carried == action.Carried.Count && !action.Carried.Contains(null);
                }
                else
                {
                    // A scale or a rotate: its base the parameter's base point, dependent on it, and 1012 nought, as AutoCAD 2021
                    // adds 1012 to the parameter's base point (plugin v20). A dependent scale works about that point whatever
                    // offset (1011) it holds: blocks holding (30, 12) and (-20, 7) AutoCAD 2021 scaled about (20, 5), their base
                    // point. A dependent rotate is worked out of no offset only.
                    bool scale = type == "BLOCKSCALEACTION";
                    action.Kind = scale ? ActionKind.Scale : ActionKind.Rotate;
                    List<DxfTypedValue> basis = DxfDynamicProperties.Section(groups, "AcDbBlockActionWithBasePt");
                    List<DxfTypedValue> own = DxfDynamicProperties.Section(
                        groups,
                        scale ? "AcDbBlockScaleAction" : "AcDbBlockRotationAction"
                    );
                    double[] offset = DxfDynamicProperties.PointOf(basis, 1011);
                    double[] added = DxfDynamicProperties.PointOf(basis, 1012) ?? new double[3];
                    bool dependent = Param.FlagsOf(basis, 280) == 1;

                    if (!dependent && offset != null)
                    {
                        action.Independent = new GeoPoint3(
                            offset[0] + added[0],
                            offset[1] + added[1],
                            offset[2] + added[2]
                        );
                    }
                    action._x = DxfDynamicProperties.Text(basis, 92)?.Trim();
                    action._y = DxfDynamicProperties.Text(own, 94)?.Trim();
                    action._xBy = DxfDynamicProperties.Text(basis, 301)?.Trim();
                    action._yBy = DxfDynamicProperties.Text(own, 303)?.Trim();
                    known =
                        DxfDynamicProperties.Text(basis, 93)?.Trim() == action._x
                        && action._xBy == "UpdatedBaseX"
                        && action._yBy == (scale ? "Scale" : "AngleDelta")
                        && offset != null
                        && (
                            !dependent
                            || (scale ? 0.0 : Math.Abs(offset[0]) + Math.Abs(offset[1]) + Math.Abs(offset[2]))
                                + Math.Abs(added[0])
                                + Math.Abs(added[1])
                                + Math.Abs(added[2])
                                <= slack
                        );
                }

                if (
                    id == null
                    || action._x == null
                    || action._x != action._y
                    || (action.Kind == ActionKind.Array && (carried != 0 || action.Carried.Count != 0))
                    || (
                        (action.Kind == ActionKind.Scale || action.Kind == ActionKind.Rotate)
                        && (carried != action.Carried.Count || action.Carried.Contains(null))
                    )
                    || !known
                )
                {
                    throw new NotSupportedException(
                        "A "
                            + type
                            + " of the block "
                            + block
                            + " is not one the library works out: it works out a move, a scale and a rotate about the parameter's base point or an independent one, a flip and an array of a column offset, each of entities, a move carrying linear parameters, a move, a scale and a rotate carrying a lookup, a visibility, an alignment or a base point parameter, and a flip carrying the parameters and actions it mirrors."
                    );
                }

                action.Parameter = action._x;
                return action;
            }

            /// <summary>
            /// Refuses an action whose parameter is not of the kind it follows, or that works on what is not an entity of the
            /// block the library works out: a stretch of a linear, an XY or a polar parameter, of lines, polylines and entities of
            /// one point by their points, and of arcs by both ends or, lying flat, by one; a move of a linear, an XY or a polar
            /// parameter by its end point or its base point, of a point parameter by its position, the attribute definitions a
            /// stretch, a move, a scale, a rotate and a polar stretch alone may hold; a scale of a linear parameter, a rotate of a rotation parameter, a flip of a flip parameter, an array
            /// of a linear parameter or of an XY parameter of a row offset; a polar stretch of a polar parameter, of the points
            /// a stretch holds but an arc by one end, and of entities to turn only.
            /// </summary>
            internal void Check(Block block, Dictionary<string, DxfEntity> entities, string name)
            {
                Param parameter = block.Parameters.Find(p => p.Id == Parameter);
                bool end = parameter is Linear || parameter is Planar || parameter is Polar;
                bool fits;

                switch (Kind)
                {
                    case ActionKind.Stretch:
                        fits =
                            end
                            && (_xyType == 0 || !(parameter is Planar))
                            && (ByBaseX == ByBaseY || parameter is Planar);
                        break;
                    case ActionKind.Move:
                        fits =
                            (_xyType == 0 || parameter is Planar)
                            && (
                                (
                                    end
                                    && (ByBaseX || _xBy == "EndXDelta")
                                    && (ByBaseY || _yBy == "EndYDelta")
                                    && (ByBaseX == ByBaseY || parameter is Planar)
                                ) || (parameter is Spot && _xBy == "XDelta" && _yBy == "YDelta")
                            );
                        break;
                    case ActionKind.Scale:
                        fits = parameter is Linear || parameter is Polar;
                        break;
                    case ActionKind.Rotate:
                        fits = parameter is Turning;
                        break;
                    case ActionKind.Array:
                        fits = parameter is Linear || (parameter is Planar && Rows > Tolerance.Default.EqualPoint);
                        break;
                    case ActionKind.PolarStretch:
                        fits = parameter is Polar;
                        break;
                    default:
                        fits = parameter is Mirror;
                        break;
                }

                if (!fits)
                {
                    throw new NotSupportedException(
                        "A "
                            + Kind.ToString().ToLowerInvariant()
                            + " action of the block "
                            + name
                            + " follows a parameter or a connection the library does not work out for it."
                    );
                }

                var acted = new List<string>(Entities);
                acted.AddRange(Turned);

                foreach (string handle in acted)
                {
                    // An attribute definition a flip mirrors is worked out where the drawing's fonts measure its words.
                    if (
                        !entities.TryGetValue(handle, out DxfEntity entity)
                        // A stretch moves a solid, a region or a surface it holds whole, as AutoCAD 2021 does.
                        || (
                            entity is DxfUnknownEntity body
                            && !(Kind == ActionKind.Stretch && DxfBlockTableRecord.StretchedWhole(body.DxfName))
                        )
                        || entity is DxfOle2Frame
                        || (
                            entity is DxfAttributeDefinition definition
                            && Kind != ActionKind.Move
                            && Kind != ActionKind.Stretch
                            && Kind != ActionKind.Scale
                            && Kind != ActionKind.Rotate
                            && Kind != ActionKind.PolarStretch
                            && !(Kind == ActionKind.Flip && definition.IsMeasured)
                        )
                    )
                    {
                        throw new NotSupportedException(
                            "A "
                                + Kind.ToString().ToLowerInvariant()
                                + " action of the block "
                                + name
                                + " works on "
                                + (
                                    Kind == ActionKind.Flip && entity is DxfAttributeDefinition words
                                        ? "the attribute definition " + words.Tag + ", which " + Unmeasured(words)
                                        : handle
                                            + ", which is not an entity of the block the library works out: it may be another parameter or a grip, moved with it."
                                )
                        );
                    }
                }

                foreach (KeyValuePair<string, List<int>> held in Held)
                {
                    entities.TryGetValue(held.Key, out DxfEntity entity);
                    // A point entity goes by its one point, as AutoCAD 2021 moved that of its Road Section sample.
                    List<GeoPoint3> points =
                        entity is DxfDBPoint point ? new List<GeoPoint3> { point.Position }
                        : entity == null
                        || (Kind == ActionKind.PolarStretch && DxfBlockTableRecord.MovedByItsPoints(entity))
                            ? null
                        : DxfBlockTableRecord.StretchPoints(entity, true);
                    int count = points?.Count ?? 0;
                    bool whole =
                        entity is DxfLine
                        || entity is DxfPolyline
                        || entity is DxfLeader
                        || entity is DxfPolyline2d
                        || entity is DxfWipeout
                        || held.Value.Count == count
                        || (Kind == ActionKind.Stretch && entity is DxfArc arc && DxfBlockTableRecord.Flat(arc.Normal));

                    if (count == 0 || held.Value.Exists(i => i < 0 || i >= count) || !whole)
                    {
                        throw new NotSupportedException(
                            "A "
                                + (Kind == ActionKind.Stretch ? "stretch" : "polar stretch")
                                + " of the block "
                                + name
                                + " holds the entity "
                                + held.Key
                                + ", which is not one the library works out with the points it names: lines and polylines by their points, arcs by both ends"
                                + (Kind == ActionKind.Stretch ? " or, lying flat, by one" : string.Empty)
                                + ", points, circles, texts, multiline texts and INSERTs by their one point."
                        );
                    }
                }
            }
        }

        /// <summary>A lookup parameter: its node's id, its location, the id of its lookup action, and the table of that action.</summary>
        private sealed class Looked
        {
            internal string Id { get; private set; }

            internal GeoPoint3 Location { get; private set; }

            internal string Action { get; private set; }

            internal Table Table { get; set; }

            /// <summary>The tables of the lookup actions no parameter names that look this lookup up too, in the graph's order.</summary>
            internal List<Table> Chained { get; } = new List<Table>();

            /// <summary>Whether its label stays as last set, as <see cref="DxfDynamicProperties.KeepsLabel"/> says.</summary>
            internal bool KeepsLabel { get; set; }

            internal static Looked Of(IReadOnlyList<DxfTypedValue> groups, string id, string block)
            {
                double[] at = DxfDynamicProperties.PointOf(
                    DxfDynamicProperties.Section(groups, "AcDbBlock1PtParameter"),
                    1010
                );
                string action = DxfDynamicProperties
                    .Text(DxfDynamicProperties.Section(groups, "AcDbBlockLookUpParameter"), 94)
                    ?.Trim();

                if (id == null || at == null || action == null)
                {
                    throw new NotSupportedException(
                        "A lookup parameter of the block "
                            + block
                            + " is not one the library works out: its location or its action cannot be read."
                    );
                }

                return new Looked
                {
                    Id = id,
                    Location = new GeoPoint3(at[0], at[1], at[2]),
                    Action = action,
                };
            }

            /// <summary>Sets the inputs and the lookups of the table to the row of a label of this lookup's column, as <see cref="Table.Choose"/> says.</summary>
            internal void Choose(
                string label,
                Dictionary<string, double[]> values,
                Dictionary<string, string> labels,
                ref string state,
                string block
            ) => Table.Choose(this, label, values, labels, ref state, block);
        }

        /// <summary>
        /// The table of a lookup action, as AutoCAD writes it: its cells row by row, kept exactly as the file holds them
        /// (AutoCAD's lookup sample labels a row "Size 6 ", which AutoCAD 2021 read back so, plugin v21), and its columns, each
        /// of a parameter's node, looked up (282 of 1) or an input, its label of no match (305) and its connection (304). The
        /// library works out input columns of a linear or a polar parameter's distance (UpdatedDistance), a point parameter's x
        /// and y (UpdatedX, UpdatedY) and an XY parameter's distances (UpdatedDistanceX, UpdatedDistanceY), of reals in the
        /// block's units, and of a polar or a rotation parameter's angle (UpdatedAngle), of radians, as AutoCAD 2021 set them
        /// (plugin D25b); and looked-up columns of a lookup parameter (lookupString).
        /// </summary>
        private sealed class Table
        {
            private readonly List<string[]> _rows = new List<string[]>();
            private readonly List<Column> _columns = new List<Column>();
            private Visible _visibility;

            /// <summary>The nodes of the input columns, in their order.</summary>
            internal IEnumerable<string> Inputs => _columns.FindAll(c => !c.LookedUp).ConvertAll(c => c.Node);

            internal static Table Of(IReadOnlyList<DxfTypedValue> groups, Block block, string name)
            {
                var table = new Table { _visibility = block.Visibility };
                DxfDynamicProperties.LookupTableRead read = DxfDynamicProperties.LookupTable(
                    DxfDynamicProperties.Section(groups, "AcDbBlockLookupAction")
                );
                int rows = read.Rows,
                    width = read.Width;

                foreach (DxfDynamicProperties.LookupColumn described in read.Columns)
                {
                    table._columns.Add(
                        new Column
                        {
                            Node = described.Node,
                            LookedUp = described.LookedUp,
                            Unmatched = described.Unmatched,
                            Connection = described.Connection,
                        }
                    );
                }

                if (!read.IsWhole)
                {
                    throw new NotSupportedException("A lookup table of the block " + name + " cannot be read whole.");
                }

                for (int r = 0; r < rows; r++)
                {
                    table._rows.Add(read.Cells.GetRange(r * width, width).ToArray());
                }

                for (int c = 0; c < width; c++)
                {
                    Column column = table._columns[c];
                    Param parameter = block.Parameters.Find(p => p.Id == column.Node);
                    string connection = column.Connection;
                    column.IsState = connection == "VisibilityState" && block.Visibility?.Id == column.Node;
                    bool known = column.LookedUp
                        ? connection == "lookupString" && block.Lookups.Exists(l => l.Id == column.Node)
                        : column.IsState
                            || (parameter is Mirror && connection == "UpdatedFlip")
                            || (
                                (
                                    parameter is Linear
                                    || parameter is Polar
                                    || parameter is Dimensional { Angular: false }
                                )
                                && connection == "UpdatedDistance"
                            )
                            || (parameter is Spot && (connection == "UpdatedX" || connection == "UpdatedY"))
                            || (
                                parameter is Planar
                                && (connection == "UpdatedDistanceX" || connection == "UpdatedDistanceY")
                            )
                            || (
                                (parameter is Polar || parameter is Turning || parameter is Dimensional { Turns: true })
                                && connection == "UpdatedAngle"
                            );

                    if (
                        !known
                        || (
                            !column.LookedUp
                            && !column.IsState
                            && table._rows.Exists(r => !DxfBlockLookupGridColumn.Numbers(r[c], out _))
                        )
                    )
                    {
                        throw new NotSupportedException(
                            "A lookup table of the block "
                                + name
                                + " has a column the library does not work out: it works out inputs of a linear or a polar parameter's distance, a point parameter's x and y, an XY parameter's distances and a polar, a rotation or an angular constraint parameter's angle, of numbers or lists of numbers, a flip and the visibility state, and lookup parameters looked up."
                        );
                    }

                    column.IsAngle = connection == "UpdatedAngle";
                    column.Part =
                        connection == "UpdatedY"
                        || connection == "UpdatedDistanceY"
                        || (parameter is Polar && column.IsAngle)
                            ? 1
                            : 0;
                }

                return table;
            }

            /// <summary>
            /// The label a lookup, by its node's id, shows at the values given: its cell of the first row whose inputs are the values, within the
            /// point tolerance of <see cref="Tolerance.Default"/>, an angle (taken into a turn) within its vector tolerance, not
            /// round the circle, as AutoCAD 2021 read Custom at nought for a row of 2 pi (plugin D25b); else its column's label of
            /// no match.
            /// </summary>
            internal string Label(string lookup, Dictionary<string, double[]> values, string state)
            {
                int column = _columns.FindIndex(c => c.LookedUp && c.Node == lookup);

                if (column < 0)
                {
                    return string.Empty;
                }

                foreach (string[] row in _rows)
                {
                    bool all = true;

                    for (int c = 0; c < _columns.Count && all; c++)
                    {
                        if (_columns[c].IsState)
                        {
                            all = string.Equals(row[c], state, StringComparison.OrdinalIgnoreCase);
                        }
                        else if (!_columns[c].LookedUp)
                        {
                            all = DxfBlockLookupGridColumn.Holds(
                                row[c],
                                values[_columns[c].Node][_columns[c].Part],
                                _columns[c].IsAngle ? Tolerance.Default.EqualVector : Tolerance.Default.EqualPoint
                            );
                        }
                    }

                    if (all)
                    {
                        return row[column];
                    }
                }

                return _columns[column].Unmatched;
            }

            /// <summary>Whether a row of the table gives a lookup, by its node's id, a label.</summary>
            internal bool Holds(string lookup, string label)
            {
                int column = _columns.FindIndex(c => c.LookedUp && c.Node == lookup);
                return column >= 0 && _rows.Exists(r => r[column] == label);
            }

            /// <summary>Whether the table has an input column, which a row sets.</summary>
            internal bool HasInputs => _columns.Exists(c => !c.LookedUp);

            /// <summary>Gives each lookup of the table the label of the values given.</summary>
            internal void Relabel(Dictionary<string, double[]> values, Dictionary<string, string> labels, string state)
            {
                foreach (Column column in _columns)
                {
                    if (column.LookedUp)
                    {
                        labels[column.Node] = Label(column.Node, values, state);
                    }
                }
            }

            /// <summary>
            /// Sets each input of the table to its cell of the first row whose cell of the lookup's column is the label given, else
            /// of the first whose cell is the label, both trimmed and letters of either case the same, and each lookup of the
            /// table to its cell of that row, as the table holds it; refuses a label of no row.
            /// </summary>
            internal void Choose(
                Looked lookup,
                string label,
                Dictionary<string, double[]> values,
                Dictionary<string, string> labels,
                ref string state,
                string block
            )
            {
                int column = _columns.FindIndex(c => c.LookedUp && c.Node == lookup.Id);
                string[] chosen =
                    column < 0
                        ? null
                        : _rows.Find(r => string.Equals(r[column], label, StringComparison.Ordinal))
                            ?? _rows.Find(r =>
                                string.Equals(r[column].Trim(), label.Trim(), StringComparison.OrdinalIgnoreCase)
                            );

                if (chosen == null)
                {
                    throw new ArgumentException(
                        "The lookup table of the block " + block + " has no row labelled " + label + ".",
                        "value"
                    );
                }

                bool missing = false;

                for (int c = 0; c < _columns.Count; c++)
                {
                    if (_columns[c].LookedUp)
                    {
                        labels[_columns[c].Node] = chosen[c];
                    }
                    else if (_columns[c].IsState)
                    {
                        State named = _visibility.States.Find(s =>
                            string.Equals(s.Name, chosen[c].Trim(), StringComparison.OrdinalIgnoreCase)
                        );
                        missing |= named == null;
                        state = named?.Name ?? state;
                    }
                    else
                    {
                        // A list of numbers sets the first, as AutoCAD 2021 set 250 by a row of "250,200".
                        DxfBlockLookupGridColumn.Numbers(chosen[c], out List<double> cells);
                        values[_columns[c].Node][_columns[c].Part] = _columns[c].IsAngle ? Normal(cells[0]) : cells[0];
                    }
                }

                // A row that names a state the block no longer has sets its other inputs and keeps the state, as AutoCAD
                // 2021 did: the labels are then those of the values, so a row of the state alone changes nothing.
                if (missing)
                {
                    Relabel(values, labels, state);
                }
            }

            /// <summary>A column of the table.</summary>
            private sealed class Column
            {
                internal string Node { get; set; }

                internal bool LookedUp { get; set; }

                internal string Unmatched { get; set; } = string.Empty;

                internal string Connection { get; set; }

                internal int Part { get; set; }

                /// <summary>Whether the column gives an angle (UpdatedAngle), in radians, matched within the vector tolerance.</summary>
                internal bool IsAngle { get; set; }

                /// <summary>Whether the column is the visibility state, its cells the states' names.</summary>
                internal bool IsState { get; set; }
            }
        }

        /// <summary>
        /// A user parameter a block properties table made: its node's id, its location, whether it holds a text (170 of 5) or a
        /// real (170 of 3), and the block's own value, the one its ACDBASSOCVARIABLE keeps; refused where it is of another kind,
        /// or its variable is worked out from an expression, which the library does not evaluate.
        /// </summary>
        private sealed class User
        {
            internal string Id { get; private set; }

            internal GeoPoint3 Location { get; private set; }

            internal bool IsText { get; private set; }

            /// <summary>The type the node gives (170).</summary>
            internal string Type { get; private set; }

            internal object Own { get; private set; }

            /// <summary>The handle of the variable of the block's network that holds the parameter's value.</summary>
            internal string Variable { get; private set; }

            internal static User Of(IReadOnlyList<DxfTypedValue> groups, string id, DxfFile file, string block)
            {
                List<DxfTypedValue> own = DxfDynamicProperties.Section(groups, "AcDbBlockUserParameter");
                string type = DxfDynamicProperties.Text(own, 170)?.Trim();
                double[] at = DxfDynamicProperties.PointOf(
                    DxfDynamicProperties.Section(groups, "AcDbBlock1PtParameter"),
                    1010
                ) ?? new double[3];
                DxfItem variable = file.ObjectItem(DxfDynamicProperties.Text(own, 330));
                List<DxfTypedValue> held =
                    variable?.Type == "ACDBASSOCVARIABLE"
                        ? DxfDynamicProperties.Section(variable.Groups, "AcDbAssocVariable")
                        : new List<DxfTypedValue>();
                int code = DxfDynamicProperties.UserValueCode(type);

                if (
                    id == null
                    || code == 0
                    || held.Count < 6
                    || (held[5].TypeCode != code && !(code == 40 && held[5].TypeCode == 90))
                    || (held[2].Value ?? string.Empty).Trim().Length > 0 && code == 1
                )
                {
                    throw new NotSupportedException(
                        "A user parameter of the block "
                            + block
                            + " is not one the library works out: it works out one of a number, or of a text of no expression."
                    );
                }

                object value;

                if (code == 1)
                {
                    value = DxfConstraintSheet.ReadText(held[5]);
                }
                else if (DxfDynamicProperties.Number(held[5].Value, out double real))
                {
                    value = real;
                }
                else
                {
                    throw new NotSupportedException(
                        "A user parameter of the block " + block + " keeps a value the library cannot read."
                    );
                }

                return new User
                {
                    Id = id,
                    Location = new GeoPoint3(at[0], at[1], at[2]),
                    IsText = code == 1,
                    Type = type,
                    Own = value,
                    Variable = variable.Handle,
                };
            }
        }

        /// <summary>
        /// A block properties table: its node's id and its table (<see cref="DxfPropertiesTable"/>), each column of a parameter
        /// the library works out (a linear, a polar or a constraint parameter's distance, an XY parameter's distances, a polar,
        /// a rotation or an angular constraint parameter's angle, a point parameter's x and y), of a user parameter (UserVariable), of the visibility state
        /// (VisibilityState, plugin D26b) or of an attribute definition of the block, as AutoCAD 2021 set them (plugin D26); a
        /// row that changes a constraint parameter's distance has the constraints solved at it.
        /// </summary>
        private sealed class Sheet
        {
            private DxfPropertiesTable _table;

            // For each column: the node of its parameter or user parameter, which value of it, whether an angle; the tag of an
            // attribute definition's.
            private readonly List<string> _nodes = new List<string>();
            private readonly List<int> _parts = new List<int>();
            private readonly List<bool> _angles = new List<bool>();
            private readonly List<string> _tags = new List<string>();
            private readonly List<bool> _users = new List<bool>();
            private readonly List<bool> _states = new List<bool>();

            internal string Id { get; private set; }

            /// <summary>The number of rows.</summary>
            internal int Count => _table.Rows.Count;

            internal bool MustMatch => _table.MustMatch;

            /// <summary>The nodes of the columns, in their order.</summary>
            internal IEnumerable<string> Nodes => _nodes;

            internal static Sheet Of(
                string id,
                IReadOnlyList<DxfTypedValue> groups,
                Block block,
                Dictionary<string, DxfEntity> entities,
                string name
            )
            {
                var sheet = new Sheet { Id = id, _table = DxfPropertiesTable.Of(groups) };

                if (id == null || sheet._table == null)
                {
                    throw new NotSupportedException(
                        "The block properties table of the block " + name + " cannot be read whole."
                    );
                }

                foreach (DxfPropertiesTable.Column column in sheet._table.Columns)
                {
                    Param parameter = block.Parameters.Find(p => p.Id == column.Node);
                    string connection = column.Connection;
                    string tag = null;
                    bool user = false;
                    bool shown =
                        !column.IsAttribute
                        && connection == "VisibilityState"
                        && block.Visibility != null
                        && block.Visibility.Id == column.Node;

                    if (column.IsAttribute)
                    {
                        // One erased since gives nothing: its column's tag is empty, and the rows are worked out by the other
                        // columns, as AutoCAD 2021 works them out.
                        tag =
                            entities.TryGetValue(column.Handle, out DxfEntity entity)
                            && entity is DxfAttributeDefinition definition
                                ? definition.Tag ?? string.Empty
                                : string.Empty;
                    }
                    else if (connection == "UserVariable")
                    {
                        user = block.Users.Exists(u => u.Id == column.Node);
                    }

                    bool known =
                        column.IsAttribute
                        || user
                        || shown
                        || (
                            (parameter is Linear || parameter is Polar || parameter is Dimensional { Angular: false })
                            && connection == "UpdatedDistance"
                        )
                        || (parameter is Spot && (connection == "UpdatedX" || connection == "UpdatedY"))
                        || (
                            parameter is Planar
                            && (connection == "UpdatedDistanceX" || connection == "UpdatedDistanceY")
                        )
                        || ((parameter is Polar || parameter is Turning) && connection == "UpdatedAngle")
                        // AutoCAD 2021 set an angular constraint parameter by a column of either connection, though a lookup
                        // by UpdatedAngle only.
                        || (
                            parameter is Dimensional { Turns: true }
                            && (connection == "UpdatedAngle" || connection == "UpdatedDistance")
                        );

                    if (!known)
                    {
                        throw new NotSupportedException(
                            "The block properties table of the block "
                                + name
                                + " has a column the library does not work out: it works out a linear, a polar or a constraint parameter's distance, an XY parameter's distances, a polar, a rotation or an angular constraint parameter's angle, a point parameter's x and y, user parameters, the visibility state and attribute definitions."
                        );
                    }

                    bool angle = connection == "UpdatedAngle" || parameter is Dimensional { Angular: true };

                    // A column of a user parameter of an angle holds radians, the block's parameter degrees.
                    if (user && block.Users.Find(u => u.Id == column.Node).Type == "4")
                    {
                        int at = sheet._nodes.Count;

                        foreach (object[] cells in sheet._table.Rows)
                        {
                            cells[at] = cells[at] is double radians ? radians * 180.0 / Math.PI : cells[at];
                        }

                        column.Unmatched = column.Unmatched is double other
                            ? other * 180.0 / Math.PI
                            : column.Unmatched;
                    }

                    sheet._nodes.Add(column.Node);
                    sheet._parts.Add(
                        connection == "UpdatedY" || connection == "UpdatedDistanceY" || (parameter is Polar && angle)
                            ? 1
                            : 0
                    );
                    sheet._angles.Add(angle);
                    sheet._tags.Add(tag);
                    sheet._users.Add(user);
                    sheet._states.Add(shown);
                }

                return sheet;
            }

            /// <summary>The index of the first row of the values and the visibility state given, as <see cref="DxfPropertiesTable.Row"/> says; -1 where none holds them.</summary>
            internal int Row(Dictionary<string, double[]> values, Dictionary<string, object> users, string state) =>
                _table.Row(column =>
                {
                    int c = _table.Columns.IndexOf(column);
                    return _states[c] ? state
                        : _users[c] ? (users.TryGetValue(_nodes[c], out object user) ? user : null)
                        : (object)values[_nodes[c]][_parts[c]];
                });

            /// <summary>
            /// Sets each column to its cell of a row, as AutoCAD 2021 set the library's table and its Parking sample's (plugin
            /// D26): a parameter's value (an angle taken into a turn), a user parameter's value, the visibility state the cell
            /// names (letters of either case the same), and the text of the attribute of an attribute definition's tag; an empty
            /// cell of an attribute definition's column gives its attribute an empty text, as AutoCAD 2021 gave MARK (plugin
            /// D26b); another empty cell leaves its column as it is, and so does a cell not of its column's kind.
            /// </summary>
            internal void Choose(
                int row,
                Dictionary<string, double[]> values,
                Dictionary<string, object> users,
                Dictionary<string, string> texts,
                Visible visibility,
                ref string state
            )
            {
                object[] cells = _table.Rows[row];

                for (int c = 0; c < cells.Length; c++)
                {
                    object cell = cells[c];

                    if (cell == null)
                    {
                        if (_tags[c] != null)
                        {
                            texts[_tags[c]] = string.Empty;
                        }

                        continue;
                    }

                    if (_states[c])
                    {
                        State named = cell is string text
                            ? visibility.States.Find(s =>
                                string.Equals(s.Name, text.Trim(), StringComparison.OrdinalIgnoreCase)
                            )
                            : null;
                        state = named?.Name ?? state;
                    }
                    else if (_tags[c] != null)
                    {
                        texts[_tags[c]] = cell as string ?? Convert.ToString(cell, CultureInfo.InvariantCulture);
                    }
                    else if (_users[c])
                    {
                        if (users.TryGetValue(_nodes[c], out object now) && now?.GetType() == cell.GetType())
                        {
                            users[_nodes[c]] = cell;
                        }
                    }
                    else if (cell is double number)
                    {
                        values[_nodes[c]][_parts[c]] = _angles[c] ? Normal(number) : number;
                    }
                }
            }

            /// <summary>
            /// Takes the values of a table whose properties must match a row to a row after the property of a column, by its
            /// node and part, was set, as AutoCAD 2021 took them (plugin D26b, check df4): where the column holds no value twice,
            /// to the row whose value is nearest the one set, the smaller of two as near, the other columns not counted; an angle
            /// of a rotation parameter is measured the shorter way round, a polar parameter's as the number given. Else the value
            /// set stands beside the values of the row that holds the block's own, the first row where none does; an XY, a
            /// polar or a point parameter both of whose values are columns goes then to the nearest point of the rows, its other
            /// value where it stood, the first row of two as near, and a point parameter of one column to that column's nearest
            /// value. A visibility state and a user parameter are taken to the row that holds
            /// them in the same way, a user parameter's number to none but its own. Of the rows 100 x 50, 200 x 80 and
            /// 150 x 60, Width 200 took the row 1, Width 130 and Width 126 the row of 150, Width 125 the row of 100, and Width 500
            /// the row of 200; of the rows 100 x 50, 200 x 80, 200 x 50 and 150 x 60, Width 200 took 200 x 50, Width 190 stood
            /// beside Height 50, and Height 60 beside Width 100, in whatever order the rows are. Values are compared within
            /// <see cref="DxfPropertiesTable.Held"/>; a column of an attribute definition is left as it is, as AutoCAD left the
            /// attribute; a property of no column changes nothing here.
            /// </summary>
            internal void Match(
                Param set,
                string node,
                int part,
                double given,
                Dictionary<string, double[]> values,
                Dictionary<string, object> users,
                Block block,
                ref string state
            )
            {
                int column = _nodes.FindIndex(n => n == node);

                while (column >= 0 && (_tags[column] != null || _parts[column] != part))
                {
                    column = _nodes.FindIndex(column + 1, n => n == node);
                }

                if (column < 0)
                {
                    return;
                }

                int chosen = -1;

                if (_table.Twice(column))
                {
                    chosen = -1;
                }
                else if (_states[column] || _users[column])
                {
                    object asked = _states[column] ? state : users[node];
                    chosen = _table.Rows.FindIndex(cells => DxfPropertiesTable.Same(cells[column], asked, false));
                }
                else
                {
                    chosen = Nearest(column, set is Polar && _angles[column] ? given : values[node][part]);
                }

                if (chosen < 0)
                {
                    if (set is Planar || set is Polar || set is Spot)
                    {
                        Snap(set, column, values[node]);
                    }

                    var own = new Dictionary<string, double[]>(StringComparer.Ordinal);
                    block.Parameters.ForEach(p => own[p.Id] = p.Fresh());
                    var kept = new Dictionary<string, object>(StringComparer.Ordinal);
                    block.Users.ForEach(u => kept[u.Id] = u.Own);
                    string first = block.Visibility?.States[0].Name;
                    Take(
                        _table.Rows.Find(cells => Holds(cells, own, kept, first)) ?? _table.Rows[0],
                        node,
                        values,
                        users,
                        ref state
                    );
                    string shown = state;
                    chosen = _table.Rows.FindIndex(cells => Holds(cells, values, users, shown));
                }

                if (chosen >= 0)
                {
                    Take(_table.Rows[chosen], null, values, users, ref state);
                }
            }

            /// <summary>Takes the values and the visibility state to the cells of a row, but those of a node.</summary>
            private void Take(
                object[] cells,
                string but,
                Dictionary<string, double[]> values,
                Dictionary<string, object> users,
                ref string state
            )
            {
                for (int c = 0; c < _nodes.Count; c++)
                {
                    if (_tags[c] != null || _nodes[c] == but)
                    {
                        continue;
                    }

                    if (_states[c])
                    {
                        state = cells[c] as string ?? state;
                    }
                    else if (_users[c])
                    {
                        users[_nodes[c]] =
                            cells[c]?.GetType() == users[_nodes[c]]?.GetType() ? cells[c] : users[_nodes[c]];
                    }
                    else if (cells[c] is double cell)
                    {
                        values[_nodes[c]][_parts[c]] = _angles[c] ? Normal(cell) : cell;
                    }
                }
            }

            /// <summary>Whether a row holds the values, the columns of attribute definitions not counted.</summary>
            private bool Holds(
                object[] cells,
                Dictionary<string, double[]> values,
                Dictionary<string, object> users,
                string state
            )
            {
                for (int c = 0; c < _nodes.Count; c++)
                {
                    if (
                        _tags[c] == null
                        && cells[c] != null
                        && !DxfPropertiesTable.Same(
                            cells[c],
                            _states[c] ? state
                                : _users[c] ? users[_nodes[c]]
                                : (object)values[_nodes[c]][_parts[c]],
                            _angles[c]
                        )
                    )
                    {
                        return false;
                    }
                }

                return true;
            }

            /// <summary>
            /// Takes the two values of a parameter, both columns of the table, to the nearest point of its rows, the first of two
            /// as near, a distance and an angle as the point they reach; a point parameter's one column to its nearest value.
            /// </summary>
            private void Snap(Param set, int column, double[] now)
            {
                int other = -1;

                for (int c = 0; c < _nodes.Count; c++)
                {
                    other = _tags[c] == null && _nodes[c] == set.Id && c != column ? c : other;
                }

                if (other < 0 && !(set is Spot))
                {
                    return;
                }

                double[] At(double first, double second) =>
                    set is Polar
                        ? new[] { first * Math.Cos(second), first * Math.Sin(second) }
                        : new[] { first, second };

                double[] here = At(now[0], now[1]);
                double[] nearest = null;
                double apart = double.MaxValue;

                foreach (object[] cells in _table.Rows)
                {
                    var row = new[] { now[0], now[1] };

                    foreach (int c in new[] { column, other })
                    {
                        if (c >= 0 && cells[c] is double cell)
                        {
                            row[_parts[c]] = _angles[c] ? Normal(cell) : cell;
                        }
                    }

                    double[] there = At(row[0], row[1]);
                    double dx = there[0] - here[0],
                        dy = there[1] - here[1];
                    double away = Math.Sqrt(dx * dx + dy * dy);

                    if (away < apart)
                    {
                        nearest = row;
                        apart = away;
                    }
                }

                now[0] = nearest[0];
                now[1] = nearest[1];
            }

            /// <summary>
            /// The row whose number in a column is nearest a value, the smaller number of two as near; a rotation parameter's angle
            /// the shorter way round, two ways alike within the last bits, so that 3 pi / 2 between pi and 0 takes 0. A polar
            /// parameter's is the plain difference: of the rows 0, 1 and 5.5, AutoCAD 2021 took 5.5 for 6.28 and for 7, and 0 for -1.
            /// </summary>
            private int Nearest(int column, double value)
            {
                int nearest = -1;
                double apart = double.MaxValue,
                    held = double.MaxValue;
                bool round = _angles[column] && _parts[column] == 0;
                // 3 pi / 2 is as near to pi as to nought but for the last bits; AutoCAD 2021 told pi / 4 + 5E-9 from pi / 4.
                double alike = round ? RoundOff : 0.0;

                for (int r = 0; r < _table.Rows.Count; r++)
                {
                    if (_table.Rows[r][column] is double cell)
                    {
                        double number = _angles[column] ? Normal(cell) : cell;
                        double away = round ? DxfDynamicProperties.Round(number, value) : Math.Abs(number - value);

                        if (away < apart - alike || (away <= apart + alike && number < held))
                        {
                            nearest = r;
                            apart = away;
                            held = number;
                        }
                    }
                }

                return nearest;
            }

            /// <summary>Whether a column of the table is of the node given.</summary>
            internal bool Holds(string node) => _nodes.Contains(node);

            /// <summary>
            /// Gives each column of a table that need not match its value of no match where no row holds the values given: a
            /// user parameter's, a parameter's and the visibility state's, but for those of the one set, and where the one set
            /// has no column the user parameters' alone. DX set to 11, off the rows, AutoCAD 2021 took Width to its 130 and left DY, the same
            /// parameter's, though it had a value of no match.
            /// </summary>
            internal void Unmatch(
                Dictionary<string, double[]> values,
                Dictionary<string, object> users,
                string node,
                ref string state
            )
            {
                if (Row(values, users, state) >= 0)
                {
                    return;
                }

                for (int c = 0; c < _table.Columns.Count; c++)
                {
                    object unmatched = _table.Columns[c].Unmatched;

                    if (_nodes[c] == node)
                    {
                        continue;
                    }

                    if (
                        _users[c]
                        && unmatched != null
                        && users.TryGetValue(_nodes[c], out object now)
                        && now?.GetType() == unmatched.GetType()
                    )
                    {
                        users[_nodes[c]] = unmatched;
                    }
                    else if (!Holds(node))
                    {
                        continue;
                    }
                    else if (_states[c])
                    {
                        state = unmatched as string ?? state;
                    }
                    else if (!_users[c] && _tags[c] == null && unmatched is double number)
                    {
                        values[_nodes[c]][_parts[c]] = _angles[c] ? Normal(number) : number;
                    }
                }
            }
        }

        /// <summary>A visibility parameter: its node's id, its label, its location, the entities it governs and its states.</summary>
        private sealed class Visible
        {
            internal string Id { get; private set; }

            internal string Name { get; private set; }

            internal GeoPoint3 Location { get; private set; }

            internal List<string> Governed { get; } = new List<string>();

            internal List<State> States { get; } = new List<State>();

            internal static Visible Of(IReadOnlyList<DxfTypedValue> groups, string id)
            {
                double[] at = DxfDynamicProperties.PointOf(
                    DxfDynamicProperties.Section(groups, "AcDbBlock1PtParameter"),
                    1010
                ) ?? new double[3];
                var visible = new Visible { Id = id, Location = new GeoPoint3(at[0], at[1], at[2]) };

                foreach (DxfTypedValue group in DxfDynamicProperties.Section(groups, "AcDbBlockVisibilityParameter"))
                {
                    switch (group.TypeCode)
                    {
                        case 301:
                            visible.Name = DxfReader.NameOf(group.Value ?? string.Empty);
                            break;
                        case 331:
                            visible.Governed.Add(group.Value?.Trim());
                            break;
                        case 303:
                            visible.States.Add(new State(DxfReader.Decode(group.Value ?? string.Empty)));
                            break;
                        case 332:
                            if (visible.States.Count > 0)
                            {
                                visible.States[visible.States.Count - 1].Shown.Add(group.Value?.Trim());
                            }

                            break;
                    }
                }

                if (id == null || visible.States.Count == 0)
                {
                    throw new NotSupportedException(
                        "A visibility parameter of no state, or of no id, is not worked out."
                    );
                }

                return visible;
            }
        }

        /// <summary>A visibility state: its name and the handles of the entities it shows.</summary>
        private sealed class State
        {
            internal State(string name)
            {
                Name = name;
            }

            internal string Name { get; }

            internal HashSet<string> Shown { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }
}
