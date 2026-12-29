using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// An ATTRIB of a DXF file, as AutoCAD's <c>AttributeReference</c>: the value an INSERT gives one of its block's
    /// attributes, a text of the INSERT's own named by its <see cref="Tag"/>, reached through
    /// <see cref="DxfBlockReference.AttributeCollection"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The INSERT of the block BOLT whose attribute TAG1 reads M24 has one with <see cref="Tag"/> TAG1 and
    /// <see cref="DxfDBText.TextString"/> M24; every member of <see cref="DxfDBText"/> reads and sets its text as it does a
    /// TEXT's, its points in world coordinates. Setting one writes the ATTRIB's record in its place among the INSERT's, every
    /// other record keeping its bytes.
    /// </para>
    /// <para>
    /// The ATTRIB belongs to its INSERT, its <see cref="DxfEntity.Owner"/>: it is moved with it, erased with it, or erased
    /// alone, the INSERT's other ATTRIBs keeping their handles. One made in code, <c>new DxfAttributeReference(position,
    /// "M24", "TAG1", null)</c> or filled from its definition by
    /// <see cref="SetAttributeFromBlock(DxfAttributeDefinition, GeoTransform3)"/>, is added to an INSERT by
    /// <see cref="DxfAttributeCollection.AppendAttribute"/>, not to a block. Its groups are read as ezdxf reads them: those of
    /// the text from its part AcDbText, the tag, flags, field length and vertical mode (group 74) from its part AcDbAttribute.
    /// </para>
    /// </remarks>
    public sealed class DxfAttributeReference : DxfDBText
    {
        // The groups of an ATTRIB in the order AutoCAD writes them: AcDbText, then AcDbAttribute.
        private static readonly IReadOnlyList<int> Order = Array.AsReadOnly(
            new[] { 100, 39, 10, 20, 30, 40, 1, 50, 41, 51, 7, 71, 72, 11, 21, 31, 210, 220, 230, 100, 2, 70, 73, 74 }
        );

        // The codes of the text's part of an attribute or its definition.
        private static readonly HashSet<int> TextCodes = new HashSet<int>
        {
            39,
            10,
            20,
            30,
            40,
            1,
            50,
            41,
            51,
            7,
            71,
            72,
            11,
            21,
            31,
            210,
            220,
            230,
        };

        /// <summary>
        /// Initializes an attribute with no tag or value at the origin, 2.5 high, as AutoCAD's <c>new AttributeReference()</c>,
        /// in no file; give it its tag, or fill it from its definition, before it is added to an INSERT.
        /// </summary>
        public DxfAttributeReference()
            : base("ATTRIB", Groups(new GeoPoint3(0.0, 0.0, 0.0), string.Empty, string.Empty, null, false)) { }

        /// <summary>
        /// Initializes an attribute, as AutoCAD's <c>new AttributeReference(position, value, tag, style)</c>: at a point, with
        /// its value and tag, 2.5 high, in a text style, in no file until it is added to an INSERT.
        /// </summary>
        /// <param name="position">Where it stands, in world coordinates.</param>
        /// <param name="value">Its value, one line.</param>
        /// <param name="tag">Its tag, a word with no space in it.</param>
        /// <param name="style">Its text style, of the file it is to be added to; null for Standard.</param>
        /// <exception cref="ArgumentNullException">Thrown when the value or tag is null.</exception>
        /// <exception cref="ArgumentException">Thrown when a coordinate is not a finite number, the value has a line break in
        /// it, or the tag is empty or has a space in it.</exception>
        public DxfAttributeReference(GeoPoint3 position, string value, string tag, DxfTextStyleTableRecord style)
            : base("ATTRIB", Groups(position, value, tag, style?.Name, true)) { }

        internal DxfAttributeReference(DxfItem item)
            : base(item) { }

        /// <summary>Gets or sets the tag of the attribute (group 2), as AutoCAD's <c>Tag</c>: the name its block's definition gives it, such as <c>TAG1</c>.</summary>
        /// <exception cref="ArgumentNullException">Thrown when the tag set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the tag set is empty or has a line break in it.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the attribute was erased on its own.</exception>
        public string Tag
        {
            get => TagValue;
            set => SetTag(value);
        }

        /// <summary>Gets or sets whether the attribute is not drawn (flag 1 of group 70), as AutoCAD's <c>Invisible</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the attribute was erased on its own.</exception>
        public bool Invisible
        {
            get => Flag(1);
            set => SetFlag(1, value);
        }

        /// <summary>Gets whether the attribute's value is fixed by its definition (flag 2 of group 70), as AutoCAD's <c>IsConstant</c>.</summary>
        public bool IsConstant => Flag(2);

        /// <summary>Gets whether the attribute's value is checked when it is given (flag 4 of group 70), as AutoCAD's <c>IsVerifiable</c>.</summary>
        public bool IsVerifiable => Flag(4);

        /// <summary>Gets whether the attribute takes its default value without asking (flag 8 of group 70), as AutoCAD's <c>IsPreset</c>.</summary>
        public bool IsPreset => Flag(8);

        /// <summary>Gets or sets the length of the attribute's field (group 73), as AutoCAD's <c>FieldLength</c>; nought where the record gives none.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the length set is below nought.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the attribute was erased on its own.</exception>
        public int FieldLength
        {
            get => TextInt(73, 0);
            set => SetFieldLength(value);
        }

        /// <summary>
        /// Gets or sets whether the attribute keeps its place in the block when the block is edited (the group 280 after its tag),
        /// as AutoCAD's <c>LockPositionInBlock</c>; false where the record gives none, as in a file older than R2007, which keeps
        /// it in the extended data of <c>AcDbAttr</c>: saved as a later version, the attribute has its group.
        /// </summary>
        /// <exception cref="InvalidOperationException">
        /// Thrown when set in a file older than R2007 (AC1021), or the attribute was erased on its own.</exception>
        public bool LockPositionInBlock
        {
            get => Locked;
            set => SetLocked(value);
        }

        /// <summary>Gets or sets whether the attribute is a text of several lines, an MTEXT embedded in its record (group 101), as AutoCAD's <c>IsMTextAttribute</c>.</summary>
        /// <value>
        /// Set true, an MTEXT made of its value embedded where its text stands, as <see cref="MTextAttribute"/> embeds one, its
        /// backslashes and braces written as the codes <c>\\</c>, <c>\{</c> and <c>\}</c>. A text left, centred or right on its
        /// baseline is held by the top left, centre or right of the MTEXT one text height above its point, or second point where
        /// it is not left, as AutoCAD 2021 makes it whatever the font: the value B-12 of letters 2.5 high at (50, 59, 0) becomes
        /// the MTEXT B-12 2.5 high held by its top left at (50, 61.5, 0) (check D35c). Any other is held by the point of its
        /// justification at its second point. The text's first point is kept, its second point made the MTEXT's location. Its
        /// width factor is kept, and the MTEXT's words open with it, as AutoCAD 2021 writes them: an attribute 0.7 wide keeps
        /// its 41 of 0.7, its MTEXT reading <c>\W0.7000;</c> and the value (check D35d). Set false, the MTEXT taken out, the
        /// text keeping its first
        /// line, as an attribute of one line (71 of 1). An annotative attribute made of several lines is given its MTEXT in every
        /// context too, as <see cref="MTextAttribute"/> says; made of one, its contexts are left as they are, as AutoCAD 2021
        /// leaves them (check D35b).
        /// </value>
        /// <exception cref="InvalidOperationException">
        /// Thrown when set true in a file older than R2000 (AC1015), or the attribute was erased on its own.</exception>
        public bool IsMTextAttribute
        {
            get => Embedded;
            set => SetSeveral(value);
        }

        /// <summary>
        /// Gets or sets the MTEXT the attribute is made of where it is of several lines, as AutoCAD's <c>MTextAttribute</c>.
        /// </summary>
        /// <value>
        /// <para>
        /// Get, a new MTEXT in no file of the groups embedded in the attribute's record after its 101, with the attribute's
        /// look; null for an attribute of one line. Changing it changes nothing in the drawing until it is set back. An
        /// annotative one's is held, turned and attached as the MTEXT of the context it is read at says
        /// (<see cref="DxfDBText.Position"/>), as tall as the attribute: AutoCAD 2021 gave the MTEXT of an attribute 2.5 high
        /// at the default 1:2 the height 1.25 (check D35b).
        /// </para>
        /// <para>
        /// Set, as AutoCAD sets it and ezdxf's <c>set_mtext</c> writes it: the MTEXT's own groups embedded after a 101, those
        /// AutoCAD always writes put in where it has none (its location, height 2.5, width and box height nought, held at its top
        /// left, flowing by its style, the style Standard, single spacing at least); the text's part made to agree, its value
        /// the words of every line joined by spaces, as AutoCAD 2021 writes it (three lines <c>LINE ONE</c>, <c>LINE TWO</c> and
        /// <c>LINE THREE</c> give <c>LINE ONE LINE TWO LINE THREE</c>, where ezdxf writes the first line), its two points the
        /// MTEXT's location, its rotation the MTEXT's direction, its
        /// justification the MTEXT's attachment, its style and height the MTEXT's, its width factor, lean and mirroring taken
        /// out; its type (71) 2, of several lines. The attribute keeps its own look. The MTEXT it is made of, given back,
        /// changes nothing, and so does null given to an attribute of one line, which reads null.
        /// </para>
        /// <para>
        /// An annotative attribute is given the MTEXT in every context as AutoCAD 2021 gives it: each context's second point
        /// the MTEXT's location, its 290 made 1 and the MTEXT's own context embedded after it, of the context's default flag and
        /// scale, its attachment, direction, location, width and box, its extents nought; its record, where the context it is
        /// read at is not the default, keeping the default's point and angle and given the height at the default's scale
        /// (check D35b).
        /// </para>
        /// </value>
        /// <exception cref="ArgumentNullException">Thrown when null is set on an attribute of several lines: set
        /// <see cref="IsMTextAttribute"/> false to make it one of one line.</exception>
        /// <exception cref="ArgumentException">Thrown when the MTEXT's text style is not in the file's text style table.</exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when set in a file older than R2000 (AC1015), or the attribute was erased on its own.</exception>
        public DxfMText MTextAttribute
        {
            get => MTextOf();
            set => SetMText(value);
        }

        /// <summary>
        /// Places the attribute's MTEXT where its text stands, as AutoCAD's <c>UpdateMTextAttribute</c>, called after the
        /// attribute is moved or filled by <see cref="SetAttributeFromBlock(DxfAttributeDefinition, GeoTransform3)"/>: the
        /// MTEXT's location the text's second point where it is not aligned left on its baseline, else its first; its height,
        /// direction, normal and style the text's; its attachment the text's justification, a baseline taken as the bottom;
        /// its words and width kept. Nothing changes for an attribute of one line, or one whose MTEXT agrees.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the attribute was erased on its own.</exception>
        public void UpdateMTextAttribute() => UpdateMText();

        /// <summary>
        /// Fills the attribute from its definition in a block, as AutoCAD's <c>SetAttributeFromBlock</c>: the definition's text
        /// (its words as the default value, its height, rotation, alignment, style and the rest), tag, flags, field length and
        /// lock, and its look, then placed by the transformation that places the block, an INSERT's
        /// <see cref="DxfBlockReference.BlockTransform"/>. Its prompt is not an attribute's and is left out. A definition of
        /// several lines gives its embedded MTEXT and makes the attribute one of several lines, its type (71) 2 where the
        /// definition's is 4, as ezdxf writes them, its value the words of every line of that MTEXT joined by spaces, as
        /// AutoCAD 2021 writes it. A definition not aligned left on its baseline gives its alignment point placed, the origin
        /// where its record has none: centred on (0, 0) in a block an INSERT places at (6000, 1000), it gives an attribute held
        /// by (6000, 1000), written 11 6000 21 1000, as AutoCAD 2021 gave it (check D30). An annotative attribute is placed so
        /// in the context it is shown at (<see cref="DxfDBText.Position"/>), its other contexts left as they were, and its
        /// record where that context is the default: AutoCAD 2021 put ATT_DVSUP of its sample at (5.278, 265.33) in its context
        /// of 1:1 alone where 1:2 was the default, its record keeping the default's point and given the height 6, at 1:2, of the
        /// definition 3 high (check D35).
        /// <para>
        /// A mirroring INSERT keeps the words readable, as AutoCAD 2021 kept them, which is not how
        /// <see cref="DxfEntity.TransformBy(GeoTransform3)"/> mirrors a text: the points are mirrored and the justification
        /// kept, the words read from the left, or downwards where they stand straight up, and top and bottom change places where
        /// that turns the letters over. On an INSERT scaled by (-1, 1) at (0, 0), words turned by 30 degrees are written 330, and
        /// those justified right still end at their mirrored point.
        /// </para>
        /// </summary>
        /// <param name="definition">The definition, of the block the INSERT places.</param>
        /// <param name="blockTransform">The transformation that places the block.</param>
        /// <exception cref="ArgumentNullException">Thrown when the definition or the transformation is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the transformation flattens the text.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the attribute was erased on its own.</exception>
        public void SetAttributeFromBlock(DxfAttributeDefinition definition, GeoTransform3 blockTransform)
        {
            if (definition == null)
            {
                throw new ArgumentNullException(nameof(definition));
            }

            if (blockTransform == null)
            {
                throw new ArgumentNullException(nameof(blockTransform));
            }

            ShownContexts contexts = TextContexts();
            string[] placing = contexts == null || contexts.ShownIsDefault ? null : RecordPlacing();

            List<DxfTypedValue> theirs = Before101(definition.Item.File.OwnGroupsOf(definition.Item, 0));
            List<DxfTypedValue> own = Before101(GetOwnGroups(0));
            bool markers = own.Count > 0 && own[0].TypeCode == 100;
            var run = new List<KeyValuePair<int, string>>();
            int segment = theirs.Count > 0 && theirs[0].TypeCode == 100 ? -1 : 0;
            bool tagged = false;
            string locked = null;
            var attribute = new List<KeyValuePair<int, string>>();

            foreach (DxfTypedValue group in theirs)
            {
                if (group.TypeCode == 100)
                {
                    segment++;
                    continue;
                }

                bool inText = segment <= 0 && TextCodes.Contains(group.TypeCode);

                if (inText)
                {
                    run.Add(new KeyValuePair<int, string>(group.TypeCode, group.Value));
                }
                else if (group.TypeCode == 2 || group.TypeCode == 70 || group.TypeCode == 73 || group.TypeCode == 74)
                {
                    tagged |= group.TypeCode == 2;
                    attribute.Add(new KeyValuePair<int, string>(group.TypeCode, group.Value));
                }
                else if (segment > 0 && (group.TypeCode == 71 || group.TypeCode == 72) && Item.File.Supports(1015))
                {
                    // The type from R2018 and the 72 after it: a definition of several lines (4) makes an attribute of several (2).
                    bool several =
                        group.TypeCode == 71
                        && int.TryParse(
                            group.Value.Trim(),
                            NumberStyles.Integer,
                            CultureInfo.InvariantCulture,
                            out int type
                        )
                        && (type == 4 || type == 2);
                    attribute.Add(
                        new KeyValuePair<int, string>(
                            group.TypeCode,
                            several ? SeveralLines.ToString(CultureInfo.InvariantCulture) : group.Value
                        )
                    );
                }
                else if (group.TypeCode == 280 && tagged && locked == null)
                {
                    locked = group.Value;
                }
            }

            // A definition of several lines gives the words of every line, joined by spaces, as AutoCAD 2021 writes the ATTRIB.
            DxfMText lines = definition.MTextAttributeDefinition;
            int value = run.FindIndex(g => g.Key == 1);

            if (lines != null && value >= 0 && lines.Text.Length > 0)
            {
                run[value] = new KeyValuePair<int, string>(1, ValueOfLines(lines));
            }

            if (markers)
            {
                run.Add(new KeyValuePair<int, string>(100, "AcDbAttribute"));
            }

            run.AddRange(attribute);

            if (locked != null && Item.File.Supports(1021))
            {
                run.Add(new KeyValuePair<int, string>(280, locked));
            }

            var codes = new HashSet<int>(TextCodes) { 2, 3, 70, 73, 74, 280 };

            if (markers)
            {
                for (int i = 1; i < own.Count; i++)
                {
                    codes.Add(own[i].TypeCode);
                }
            }

            // The attribute's embedded MTEXT (101 on) goes; the definition's, where it has one, takes its place, to be placed
            // with the rest by the block's placing.
            IReadOnlyList<DxfTypedValue> all = GetOwnGroups(0);

            for (int i = own.Count; i < all.Count; i++)
            {
                codes.Add(all[i].TypeCode);
            }

            IReadOnlyList<DxfTypedValue> defined = definition.Item.File.OwnGroupsOf(definition.Item, 0);

            if (markers && Item.File.Supports(1015))
            {
                for (int i = theirs.Count; i < defined.Count; i++)
                {
                    run.Add(new KeyValuePair<int, string>(defined[i].TypeCode, defined[i].Value));
                }
            }

            ReplaceGroups(0, codes, run.ToArray());
            SetPropertiesFrom(definition);

            // A justified definition of no second point is held by the origin, as AutoCAD reads it; its attribute is held by
            // the origin placed, written as AutoCAD 2021 wrote the 11 of the ATTRIB of one centred on (0, 0) (check D30).
            if (!OwnDefaultAlignment && !TextPoint(11).HasValue)
            {
                SetText(AlignmentGroups(new GeoPoint3(0.0, 0.0, 0.0)));
            }

            // The MTEXT of several lines has no lean; an INSERT scaled unlike along two axes and turned leans the text alone.
            _linesMayNotLean = true;

            try
            {
                if (contexts == null)
                {
                    PlaceBy(blockTransform, definition.IsResident ? definition.Item.File.Database : null);
                }
                else
                {
                    TransformRecordOnly(blockTransform);
                    FillShown(contexts, placing);
                }
            }
            finally
            {
                _linesMayNotLean = false;
            }

            KeepLineWidth(defined);
        }

        /// <summary>
        /// Places the attribute, filled and still where the block has it, by the block's transformation. A mirror places it not as
        /// <see cref="DxfEntity.TransformBy(GeoTransform3)"/> does but as AutoCAD 2021's <c>SetAttributeFromBlock</c> did in the
        /// attribute's plane: its points mirrored, its justification kept, its words turned to read from the left or upwards from
        /// the top down (an angle of 90 up to 270 degrees turned by 180), its normal carried as a direction, a tilted one too, and
        /// top and bottom changed where that leaves the letters' upright the other way. An aligned or fitted one goes from its
        /// first point to its second, whichever way that reads. One of several lines keeps its top and bottom, and its MTEXT is
        /// placed again where its text then stands. Scaled unlike along two axes, a justified attribute is measured anew.
        /// </summary>
        private void PlaceBy(GeoTransform3 blockTransform, DxfDatabase measuredIn)
        {
            bool several = IsMTextAttribute;
            DxfTextHorizontalMode horizontal = HorizontalMode;
            DxfTextVerticalMode vertical = VerticalMode;
            bool held = horizontal != DxfTextHorizontalMode.TextLeft || vertical != DxfTextVerticalMode.TextBase;
            bool alongItsPoints =
                horizontal == DxfTextHorizontalMode.TextAlign || horizontal == DxfTextHorizontalMode.TextFit;

            if (blockTransform.GetDeterminant() >= 0.0)
            {
                TransformBy(blockTransform);

                // The point carried is where the words stood; scaled unlike along two axes and leaning, they stand elsewhere.
                bool unlike = !DxfOcsTransform.IsUniform3D(blockTransform);

                if (several && unlike)
                {
                    UpdateMText();
                }

                if (held && !alongItsPoints && (several || unlike))
                {
                    Measure(measuredIn);
                }

                return;
            }

            double turn = Rotation;

            // The normal goes as a direction, as AutoCAD 2021 gave it: +Z still on an INSERT scaled by (-1, 1, 1), -Z on one
            // scaled by (1, 1, -1). Angles are those of the plane of the normal, whose x axis is -X under a normal of -Z.
            var was = new DxfOcsTransform.Axes(Normal);
            var side = new DxfOcsTransform.Axes(blockTransform.Transform(Normal));

            GeoVector3 along = was.ToWorld(new GeoVector3(Math.Cos(turn), Math.Sin(turn), 0.0));
            GeoVector3 raised = was.ToWorld(new GeoVector3(-Math.Sin(turn), Math.Cos(turn), 0.0));
            GeoVector3 carried = side.FromWorld(blockTransform.Transform(along));
            var mirrored = new GeoVector3(carried.X, carried.Y, 0.0);
            carried = side.FromWorld(blockTransform.Transform(raised));
            var upright = new GeoVector3(carried.X, carried.Y, 0.0);
            GeoPoint3 first = blockTransform.Transform(Position);
            GeoPoint3 second = blockTransform.Transform(AlignmentPoint);

            // Where the first point of a text held by its second stands from it, along the words and across them.
            GeoVector3 offset = AlignmentPoint.GetVectorTo(Position);
            double ahead = offset.DotProduct(along);
            double above = offset.DotProduct(raised);

            // The lean is that of the letters along the mirrored baseline, as AutoCAD 2021 gave an INSERT scaled by (-2, 1) the
            // lean of one scaled by (2, 1).
            GeoVector3 slanted = upright + mirrored * Math.Tan(Oblique);
            double lean = Math.Atan2(
                slanted.DotProduct(mirrored),
                Math.Abs(mirrored.X * slanted.Y - mirrored.Y * slanted.X)
            );

            TransformBy(blockTransform);
            Normal = side.Z;
            Oblique = Math.Abs(lean) <= Tolerance.Default.EqualVector ? 0.0 : Turn(lean);

            if (alongItsPoints)
            {
                Position = first;
                AlignmentPoint = second;
                GeoVector3 to = side.FromWorld(first.GetVectorTo(second));
                Rotation = Turn(Math.Atan2(to.Y, to.X));

                if (several)
                {
                    UpdateMText();
                }

                return;
            }

            double angle = Math.Atan2(mirrored.Y, mirrored.X);
            double aslant = Tolerance.Default.EqualVector * mirrored.Length;

            // Straight up reads downwards once turned over, as AutoCAD 2021 wrote 270 for it, and straight down stays.
            if (mirrored.X < -aslant || (mirrored.X <= aslant && mirrored.Y > 0.0))
            {
                angle += Math.PI;
            }

            // The top and bottom of several lines stay, as AutoCAD 2021 kept them.
            bool over = !several && upright.Y * Math.Cos(angle) - upright.X * Math.Sin(angle) < 0.0;

            if (over)
            {
                VerticalMode =
                    vertical == DxfTextVerticalMode.TextTop ? DxfTextVerticalMode.TextBottom
                    : vertical == DxfTextVerticalMode.TextBottom ? DxfTextVerticalMode.TextTop
                    : vertical;
            }

            Rotation = Turn(angle);

            if (held)
            {
                // As measured here where no font places it anew: the words' length along them, their height above or below as
                // it was, or from the baseline where top and bottom changed.
                double wide = mirrored.Length;
                double tall = Math.Abs(mirrored.X * upright.Y - mirrored.Y * upright.X) / wide;
                bool swapped =
                    over && (vertical == DxfTextVerticalMode.TextTop || vertical == DxfTextVerticalMode.TextBottom);
                AlignmentPoint = second;
                Position =
                    second
                    + side.ToWorld(new GeoVector3(Math.Cos(angle), Math.Sin(angle), 0.0)) * (ahead * wide)
                    + side.ToWorld(new GeoVector3(-Math.Sin(angle), Math.Cos(angle), 0.0))
                        * (swapped ? 0.0 : above * tall);

                Measure(measuredIn);
            }
            else
            {
                Position = first;
            }

            if (several)
            {
                UpdateMText();
            }
        }

        // An attribute on no INSERT yet is measured in the drawing of its definition.
        private void Measure(DxfDatabase measuredIn)
        {
            if (IsResident)
            {
                Realign();
            }
            else
            {
                MeasureIn(measuredIn);
            }
        }

        // An angle in radians from nought to a whole turn, a whole turn being nought.
        private static double Turn(double angle)
        {
            angle = angle < 0.0 ? angle + 2.0 * Math.PI : angle;
            return angle >= 2.0 * Math.PI - Tolerance.Default.EqualVector ? angle - 2.0 * Math.PI : angle;
        }

        /// <summary>
        /// Places the attribute again from its definition, as AutoCAD's <c>SetAttributeFromBlock</c> of one transformation does:
        /// the definition of its tag in the block its INSERT places, by <see cref="SetAttributeFromBlock(DxfAttributeDefinition, GeoTransform3)"/>.
        /// </summary>
        /// <param name="blockTransform">The transformation that places the block.</param>
        /// <exception cref="ArgumentNullException">Thrown when the transformation is null.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the attribute is of no INSERT, or its block has no definition of its tag.</exception>
        public void SetAttributeFromBlock(GeoTransform3 blockTransform)
        {
            if (blockTransform == null)
            {
                throw new ArgumentNullException(nameof(blockTransform));
            }

            string tag = Tag;
            DxfAttributeDefinition definition = (FollowedEntity as DxfBlockReference)
                ?.BlockTableRecord?.OfType<DxfAttributeDefinition>()
                .FirstOrDefault(d => string.Equals(d.Tag, tag, StringComparison.OrdinalIgnoreCase));

            if (definition == null)
            {
                throw new InvalidOperationException("The ATTRIB " + tag + " is of no INSERT whose block defines it.");
            }

            SetAttributeFromBlock(definition, blockTransform);
        }

        [DxfType("ATTRIB")]
        internal static DxfEntity CreateReference(DxfItem item) => new DxfAttributeReference(item);

        /// <summary>The order of an ATTRIB's groups, for its INSERT to write those of all its attributes at once.</summary>
        internal static IReadOnlyList<int> AttributeOrder => Order;

        /// <summary>Which record of its INSERT the attribute is; 0 for one of no INSERT.</summary>
        internal int Record => FollowerIndex;

        /// <summary>Refuses: an attribute is added to an INSERT by <see cref="DxfAttributeCollection.AppendAttribute"/>, not to a block.</summary>
        internal override void Appending(DxfBlockTableRecord owner) =>
            throw new ArgumentException(
                "An ATTRIB belongs to an INSERT: add it by the INSERT's AttributeCollection.AppendAttribute.",
                "entity"
            );

        /// <inheritdoc/>
        private protected override IReadOnlyList<int> GroupOrder => Order;

        /// <inheritdoc/>
        private protected override bool IsAttribute => true;

        /// <inheritdoc/>
        private protected override int VerticalCode => 74;

        private static List<DxfTypedValue> Before101(IReadOnlyList<DxfTypedValue> groups)
        {
            var before = new List<DxfTypedValue>();

            foreach (DxfTypedValue group in groups)
            {
                if (group.TypeCode == 101)
                {
                    break;
                }

                before.Add(group);
            }

            return before;
        }

        private static IEnumerable<DxfTypedValue> Groups(
            GeoPoint3 position,
            string value,
            string tag,
            string style,
            bool check
        )
        {
            if (!position.IsValid)
            {
                throw new ArgumentException(
                    "A point has to be of finite numbers: " + position + " is not.",
                    nameof(position)
                );
            }

            if (value == null)
            {
                throw new ArgumentNullException(nameof(value));
            }

            if (value.IndexOf('\n') >= 0 || value.IndexOf('\r') >= 0)
            {
                throw new ArgumentException(
                    "The value of an attribute is one line, with no line break in it.",
                    nameof(value)
                );
            }

            if (check)
            {
                CheckTag(tag, nameof(tag));
            }

            var groups = new List<DxfTypedValue>
            {
                new DxfTypedValue(100, "AcDbText"),
                new DxfTypedValue(10, Numbers.Exact(position.X + 0.0)),
                new DxfTypedValue(20, Numbers.Exact(position.Y + 0.0)),
                new DxfTypedValue(30, Numbers.Exact(position.Z + 0.0)),
                new DxfTypedValue(40, "2.5"),
                new DxfTypedValue(1, DxfReader.InCaretForm(value)),
            };

            if (style != null)
            {
                groups.Add(new DxfTypedValue(7, style));
            }

            groups.Add(new DxfTypedValue(100, "AcDbAttribute"));
            groups.Add(new DxfTypedValue(2, DxfReader.InCaretForm(tag)));
            groups.Add(new DxfTypedValue(70, "0"));
            return groups;
        }
    }
}
