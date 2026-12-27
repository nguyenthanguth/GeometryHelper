using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// A dimension of a DXF file, as AutoCAD's <c>Dimension</c>: the points it measures between, the text it writes, the style
    /// it is drawn in and the variables of that style it overrides; each kind a class of its own, a
    /// <see cref="DxfRotatedDimension"/> for a linear one, a <see cref="DxfRadialDimension"/> for a radius.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The points are in world coordinates, as AutoCAD gives them, though the file writes some in the system of the dimension's
    /// <see cref="Normal"/> (the text's place, group 11, and the place of its block, 12). The rotated dimension of 100 from
    /// (0, 0, 0) to (100, 0, 0), its dimension line 20 above, has <see cref="DxfRotatedDimension.XLine1Point"/> (0, 0, 0),
    /// <see cref="DxfRotatedDimension.XLine2Point"/> (100, 0, 0), <see cref="DxfRotatedDimension.DimLinePoint"/> on the line
    /// 20 above and a <see cref="Measurement"/> of 100, worked out from the points as AutoCAD works it out.
    /// </para>
    /// <para>
    /// What a dimension is drawn with, its lines, arrowheads and text, is the anonymous block <see cref="DimBlock"/>
    /// (<c>*D7</c>) that AutoCAD drew for it, placed at <see cref="DimBlockPosition"/>. The library does not draw a dimension:
    /// a point, a text or a variable set is written into the record, and the block is left as it was drawn, to be drawn anew by
    /// AutoCAD when it next draws the dimension, as its <c>RecomputeDimensionBlock</c> would; until then AutoCAD shows the old
    /// picture. <see cref="DxfEntity.TransformBy(GeoTransform3)"/> moves the points as ezdxf's <c>transform()</c> moves them, and
    /// the picture with them where AutoCAD gives the block to this dimension alone (flag 32 of group 70) and places it at no
    /// point of its own (no group 12): the block's entities moved by the same transformation, so that the dimension is drawn
    /// where it now stands.
    /// </para>
    /// <para>
    /// A variable of the style, as <see cref="Dimasz"/>, reads as the dimension draws with it: its own where it overrides the
    /// style (its extended data of ACAD, the list DSTYLE of a 1070 naming the variable's group and its value), else its
    /// style's, else AutoCAD's own. Set, it is written as an override, as AutoCAD's DIMOVERRIDE writes one; the style is left
    /// as it is. A block, linetype or text style set on a dimension of a drawing is one of that drawing; one set on a dimension
    /// in no drawing yet is held as the record it is, and taken to the record of its name in the drawing it is added to, as
    /// AutoCAD's deep clone maps one, the dimension refused where that drawing has none of that name. A copy added to another
    /// drawing keeps its overrides that point at a record, those it read and those set on it, each taken to the record of the
    /// same name there, which the drawing is given where it has none, as AutoCAD's deep clone between drawings does. An override
    /// of a variable a drawing of an older version has not is left out when the dimension is added to it, as AutoCAD's SAVEAS to
    /// that version leaves it out: DIMLTYPE and DIMFXLEN, which R2007 brought, in a drawing of R2000.
    /// </para>
    /// <para>
    /// A dimension made in code, <c>new DxfRotatedDimension(0, p1, p2, onLine, "", null)</c>, is drawn by no block until it is
    /// given one: <see cref="DimBlock"/>, a block of the drawing it is added to, is needed before
    /// <see cref="DxfBlockTableRecord.AppendEntity(DxfEntity)"/> takes it. Its picture is a block named <c>*D</c> added to the
    /// drawing, which the block table names as AutoCAD names it, <c>*D1</c> the first, and marks anonymous, with the lines and
    /// the text appended to it: <c>var picture = new DxfBlockTableRecord { Name = "*D" }; db.BlockTable.Add(picture);</c>,
    /// then a line and an MTEXT appended to <c>picture</c> and the dimension given <c>DimBlock = picture</c>, saved and read
    /// back as AutoCAD writes its own, the BLOCK <c>*D1</c> of flag 1. A copy added to another drawing brings a copy of its
    /// block where AutoCAD names the block itself (<c>*D1</c>), and needs one of the same name there where it does not. A copy
    /// added to the drawing it came from shares its original's block, and loses flag 32, so that moving the one leaves the
    /// other's picture where it is; one made in code is written with it once given an anonymous block. A copy of a dimension that names no block, as
    /// the dimensions of the constraints of AutoCAD's Parking sample name none in the block and in its anonymous copies,
    /// names none, so that an INSERT of such a dynamic block is set.
    /// </para>
    /// </remarks>
    public abstract class DxfDimension : DxfEntity
    {
        // The groups of AcDbDimension in the order ezdxf and AutoCAD write them.
        private static readonly IReadOnlyList<int> BaseOrder = Array.AsReadOnly(
            new[]
            {
                280,
                2,
                3,
                10,
                20,
                30,
                11,
                21,
                31,
                12,
                22,
                32,
                70,
                71,
                72,
                41,
                42,
                73,
                74,
                75,
                1,
                52,
                53,
                51,
                210,
                220,
                230,
            }
        );

        private static readonly GeoPoint3 Origin = new GeoPoint3(0.0, 0.0, 0.0);

        private const string Application = "ACAD";

        private const string Overrides = "DSTYLE";

        // The blocks, linetypes and text styles set while the dimension is in no drawing, taken to their namesakes on appending.
        private Dictionary<DxfDimVariable, DxfDBObject> _held;

        /// <summary>The object of a record of a file.</summary>
        private protected DxfDimension(DxfItem item)
            : base(item) { }

        /// <summary>
        /// A dimension made in code: its type, the marker AcDbDimension with its style's name, definition point, kind (without
        /// 32: the block it is given may be another's) and text, then the groups of its kind, which begin with its markers.
        /// </summary>
        private protected DxfDimension(
            string dxfName,
            int kind,
            GeoPoint3 definition,
            string dimensionText,
            DxfDimStyleTableRecord dimensionStyle,
            IEnumerable<DxfTypedValue> own
        )
            : base(dxfName, Groups(kind, definition, dimensionText, dimensionStyle, own)) { }

        #region What the subclass gives

        /// <summary>The codes of the groups of the kind's own subclasses, in the order AutoCAD writes them.</summary>
        private protected abstract IReadOnlyList<int> SubOrder { get; }

        /// <summary>
        /// The codes of the kind's own points (after its subclass marker) that the file writes in world coordinates, moved where
        /// the record has them, as ezdxf moves them: 13, 14 and 15 of a DIMENSION, which a file of R12 writes for every kind.
        /// </summary>
        private protected virtual IReadOnlyList<int> WorldPoints => DimensionWorldPoints;

        /// <summary>The codes of the kind's own points that the file writes in the system of the normal: the arc point (16) of a DIMENSION.</summary>
        private protected virtual IReadOnlyList<int> PlanePoints => DimensionPlanePoints;

        private static readonly IReadOnlyList<int> DimensionWorldPoints = Array.AsReadOnly(new[] { 13, 14, 15 });

        private static readonly IReadOnlyList<int> DimensionPlanePoints = Array.AsReadOnly(new[] { 16 });

        #endregion

        #region The points and the text

        /// <summary>
        /// Gets the measurement of the dimension, as AutoCAD's <c>Measurement</c>: worked out from its points, as AutoCAD works
        /// it out, a length or, for an angular dimension, an angle in radians; the 100 between (0, 0, 0) and (100, 0, 0) of a
        /// rotated dimension along x. The measurement AutoCAD wrote with the block it drew (group 42) agrees with it until a point
        /// is moved.
        /// </summary>
        public abstract double Measurement { get; }

        /// <summary>
        /// Writes the measurement the block was drawn for (group 42), as AutoCAD writes it with the block it draws: 100 for a
        /// rotated dimension of 100 along x.
        /// </summary>
        internal void WriteMeasurement(double value)
        {
            Guard.Finite(value, nameof(value), "A measurement has to be a finite number.");
            Write(g => g.Set(42, Numbers.Exact(value + 0.0), g.Base, BaseOrder));
        }

        /// <summary>
        /// The measurement as AutoCAD 2021 writes it in group 42 with the dimension's block: <see cref="Measurement"/> scaled by
        /// <see cref="Dimlfac"/> for a length (a negative factor taken as its magnitude in paper space and 1 in model space, not
        /// rounded by <see cref="Dimrnd"/>), and <see cref="Measurement"/> itself for an angular dimension.
        /// </summary>
        internal double RecordedMeasurement
        {
            get
            {
                double measured = Measurement;

                if (double.IsNaN(measured) || double.IsInfinity(measured) || IsAngular)
                {
                    return measured;
                }

                return DxfDimFormat.ScaleLength(measured, Dimlfac, InPaperSpace);
            }
        }

        private bool IsAngular => this is DxfLineAngularDimension2 || this is DxfPoint3AngularDimension;

        private bool InPaperSpace =>
            Owner is DxfBlockTableRecord owner
            && owner.IsLayout
            && !string.Equals(owner.Name, "*Model_Space", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Gets or sets the text the dimension writes (group 1), as AutoCAD's <c>DimensionText</c>: empty or <c>&lt;&gt;</c> for the
        /// measurement, <c>&lt;&gt; TYP</c> for the measurement and TYP after it, a single space for none; each escape of four
        /// digits read as the letter it stands for, as AutoCAD 2021 reads it, <c>&lt;&gt; \U+0110</c> giving &lt;&gt; Đ; empty
        /// where the record gives none.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when the text set is null.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public string DimensionText
        {
            get => DxfReader.Decode(DxfReader.Carets(Own().Text(1, Own().Base) ?? string.Empty));
            set
            {
                if (value == null)
                {
                    throw new ArgumentNullException(nameof(value));
                }

                if (!string.Equals(value, DimensionText, StringComparison.Ordinal))
                {
                    Write(g => g.Set(1, DxfReader.InCaretForm(value), g.Base, BaseOrder));
                }
            }
        }

        /// <summary>
        /// Gives the dimension's text the field of an MTEXT, as AutoCAD's <c>FieldFromMText</c>: a copy of the MTEXT's field of its
        /// words (<see cref="DxfDBObject.GetField()"/>) and its children, every group of them kept, given to the dimension's words
        /// as <see cref="DxfDBObject.SetField(DxfField)"/> gives one, in the place of the field it had; where the MTEXT has none,
        /// the dimension's is taken out, so that the two agree. The text the dimension writes (1) is not changed.
        /// </summary>
        /// <param name="dimMText">The MTEXT, of the dimension's drawing.</param>
        /// <exception cref="ArgumentNullException">Thrown when the MTEXT is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the MTEXT is not of the dimension's drawing, or is erased.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is in no file, or is erased.</exception>
        public void FieldFromMText(DxfMText dimMText)
        {
            SameDrawing(dimMText);
            CopyField(dimMText, this);
        }

        /// <summary>
        /// Gives an MTEXT the field of the dimension's text, as AutoCAD's <c>FieldToMText</c>: a copy of the dimension's field of
        /// its words and its children, every group of them kept, given to the MTEXT's words in the place of the field it had;
        /// where the dimension has none, the MTEXT's is taken out. The MTEXT's <see cref="DxfMText.Contents"/> are not changed.
        /// </summary>
        /// <param name="dimMText">The MTEXT, of the dimension's drawing.</param>
        /// <exception cref="ArgumentNullException">Thrown when the MTEXT is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the MTEXT is not of the dimension's drawing, or is erased.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is in no file, or is erased.</exception>
        public void FieldToMText(DxfMText dimMText)
        {
            SameDrawing(dimMText);
            CopyField(this, dimMText);
        }

        /// <summary>
        /// Takes out the field of the dimension's text, as AutoCAD's <c>RemoveTextField</c>: as <see cref="DxfDBObject.RemoveField()"/>
        /// takes it out, with its children, the text the dimension writes (1) kept. Nothing where it has none.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public void RemoveTextField() => RemoveField();

        /// <summary>Refuses an MTEXT that is not of the dimension's drawing, or is erased, and a dimension in no drawing.</summary>
        private void SameDrawing(DxfMText dimMText)
        {
            if (dimMText == null)
            {
                throw new ArgumentNullException(nameof(dimMText));
            }

            DxfFile file = InFile("share a field");

            if (!dimMText.IsResident || dimMText.IsErased || !ReferenceEquals(dimMText.Item.File, file))
            {
                throw new ArgumentException(
                    "The MTEXT is not of the dimension's drawing, or is erased: a field is copied between the dimension and an MTEXT of its own drawing.",
                    nameof(dimMText)
                );
            }
        }

        /// <summary>The field of one object's words copied to another's, in the place of its own; the other's taken out where the one has none.</summary>
        private static void CopyField(DxfDBObject from, DxfDBObject to)
        {
            DxfField field = from.GetField();

            if (field == null)
            {
                to.RemoveField();
                return;
            }

            DxfField.WriteCopy(to.FieldDictionary(true), "TEXT", field);
        }

        /// <summary>
        /// Gets or sets the middle of the text (group 11, written in the system of the normal), as AutoCAD's <c>TextPosition</c>:
        /// in world coordinates; the origin where the record gives none.
        /// </summary>
        /// <value>Set, the text moved there, the dimension then no longer at its default place (flag 128 of group 70 set), as AutoCAD
        /// sets it; the place the text has changes nothing.</value>
        /// <exception cref="ArgumentException">Thrown when a coordinate set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public GeoPoint3 TextPosition
        {
            get => OcsToWorld(Normal, Own().Point(11, Own().Base, Origin));
            set
            {
                CheckPoint(value);

                if (Same(value, TextPosition))
                {
                    return;
                }

                GeoPoint3 ocs = WorldToOcs(Normal, value);
                Write(g =>
                {
                    g.SetPoint(11, ocs, g.Base, BaseOrder, Origin);
                    SetFlag(g, 128, true);
                });
            }
        }

        /// <summary>
        /// Gets or sets whether the text stands where the style puts it (flag 128 of group 70 not set), as AutoCAD's
        /// <c>UsingDefaultTextPosition</c>.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public bool UsingDefaultTextPosition
        {
            get => (Kind & 128) == 0;
            set
            {
                if (value != UsingDefaultTextPosition)
                {
                    Write(g => SetFlag(g, 128, !value));
                }
            }
        }

        /// <summary>
        /// Gets or sets whether the first arrowhead is flipped (group 74), as the Flip Arrow of the dimension's grip menu in
        /// AutoCAD 2021 writes it: an arrowhead that stands inside the extension lines stands outside, one that stands outside
        /// stands inside. A dimension of 100 whose first arrowhead is flipped has it outside the first extension line, with a
        /// short line (an arrowhead long) beyond it, and the dimension line drawn between its tip and where it would have begun.
        /// Ticks and the arrowheads that take no room are not moved by it.
        /// </summary>
        internal bool FlipFirstArrow
        {
            get => Own().Whole(74, Own().Base, 0) != 0;
            set => SetFlipArrow(74, value);
        }

        /// <summary>Gets or sets whether the second arrowhead is flipped (group 75); see <see cref="FlipFirstArrow"/>.</summary>
        internal bool FlipSecondArrow
        {
            get => Own().Whole(75, Own().Base, 0) != 0;
            set => SetFlipArrow(75, value);
        }

        /// <summary>Writes a flip flag (74 or 75) with the 73 before it, as AutoCAD 2021 writes the three together; nothing where it is as it was.</summary>
        private void SetFlipArrow(int code, bool value)
        {
            if (value == (Own().Whole(code, Own().Base, 0) != 0))
            {
                return;
            }

            Write(g =>
            {
                foreach (int other in new[] { 73, 74, 75 })
                {
                    if (other == code || g.Find(other, g.Base) < 0)
                    {
                        g.Set(other, other == code && value ? "1" : "0", g.Base, BaseOrder);
                    }
                }
            });
        }

        /// <summary>
        /// Gets or sets the turn of the text from the direction of the dimension line (group 53, in degrees), as AutoCAD's
        /// <c>TextRotation</c>: in radians; nought where the record gives none.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the angle set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public double TextRotation
        {
            get => Own().Real(53, Own().Base, 0.0) * (Math.PI / 180.0);
            set => SetAngle(53, value, TextRotation, false);
        }

        /// <summary>
        /// Gets or sets the direction AutoCAD takes as level for the dimension (group 51, in degrees), as AutoCAD's
        /// <c>HorizontalRotation</c>: in radians, the negative of the angle from the x of the normal's system to that of the user's;
        /// nought where the record gives none.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the angle set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public double HorizontalRotation
        {
            get => Own().Real(51, Own().Base, 0.0) * (Math.PI / 180.0);
            set => SetAngle(51, value, HorizontalRotation, false);
        }

        /// <summary>
        /// Gets or sets the normal of the plane the dimension lies in (groups 210, 220, 230), as AutoCAD's <c>Normal</c>; of unit
        /// length, (0, 0, 1) where the record gives none.
        /// </summary>
        /// <value>Set, a direction of some length, written made of unit length; the points the file writes in the system of the
        /// normal (the text's, the block's, an arc point) stay where they are in the world, written anew in the new system, and so
        /// do the directions its angles 50 and 51 give, each as the angle of the same direction in the new system; the explicit
        /// text rotation (53) is kept as it is.</value>
        /// <exception cref="ArgumentException">Thrown when the direction set has no length or is not finite.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public GeoVector3 Normal
        {
            get => GetNormal();
            set
            {
                KeyValuePair<int, string>[] normal = NormalGroups(value);

                if (normal.Length == 0)
                {
                    return;
                }

                GeoVector3 now = Normal;
                GeoVector3 unit = DxfOcsTransform.Normalized(value);
                var turn = new DxfOcsTransform(now, unit, GeoTransform3.Identity);
                Write(g =>
                {
                    foreach (KeyValuePair<int, bool> point in OcsPoints(g))
                    {
                        DxfDimGroups.Range part = point.Value ? g.Sub : g.Base;

                        if (g.Find(point.Key, part) < 0)
                        {
                            continue;
                        }

                        g.SetPoint(
                            point.Key,
                            WorldToOcs(unit, OcsToWorld(now, g.Point(point.Key, part, Origin))),
                            part,
                            point.Value ? SubOrder : BaseOrder,
                            Origin
                        );
                    }

                    TurnAngles(g, turn, false);

                    foreach (KeyValuePair<int, string> group in normal)
                    {
                        g.Set(group.Key, group.Value, g.Base, BaseOrder);
                    }
                });
            }
        }

        /// <summary>
        /// Gets or sets how far the dimension stands along its normal, as AutoCAD's <c>Elevation</c>: the third coordinate of its
        /// text's place (group 31) in the system of the normal, where ezdxf takes it from too.
        /// </summary>
        /// <value>Set, the points the file writes in the system of the normal (the text's, the block's, an arc point) given that
        /// third coordinate.</value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the elevation set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public double Elevation
        {
            get => Own().Point(11, Own().Base, Origin).Z;
            set
            {
                if (Same(value, Elevation))
                {
                    return;
                }

                Guard.Finite(value, nameof(value), "An elevation has to be a finite number.");
                Write(g =>
                {
                    foreach (KeyValuePair<int, bool> point in OcsPoints(g))
                    {
                        DxfDimGroups.Range part = point.Value ? g.Sub : g.Base;
                        GeoPoint3 now = g.Point(point.Key, part, Origin);

                        if (g.Find(point.Key, part) >= 0 || point.Key == 11)
                        {
                            g.SetPoint(
                                point.Key,
                                new GeoPoint3(now.X, now.Y, value),
                                part,
                                point.Value ? SubOrder : BaseOrder,
                                Origin
                            );
                        }
                    }

                    // Group 12 is written in world coordinates in DXF, projected onto the elevation plane along the normal.
                    bool inSub = g.Find(12, g.Base) < 0 && g.Marked && g.Find(12, g.Sub) >= 0;
                    DxfDimGroups.Range placedPart = inSub ? g.Sub : g.Base;

                    if (g.Find(12, placedPart) >= 0)
                    {
                        GeoVector3 normal = Normal;
                        GeoPoint3 ocs = WorldToOcs(normal, g.Point(12, placedPart, Origin));
                        g.SetPoint(
                            12,
                            OcsToWorld(normal, new GeoPoint3(ocs.X, ocs.Y, value)),
                            placedPart,
                            inSub ? SubOrder : BaseOrder,
                            Origin
                        );
                    }
                });
            }
        }

        /// <summary>
        /// Gets or sets where the text is held by its point, as AutoCAD's <c>TextAttachment</c> (group 71, from R2000 on);
        /// <see cref="DxfAttachmentPoint.MiddleCenter"/> where the record gives none.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the attachment set is not one of 1 to 9.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public DxfAttachmentPoint TextAttachment
        {
            get => (DxfAttachmentPoint)Own().Whole(71, Own().Base, 5);
            set
            {
                // The attachment read changes nothing, whatever the file holds, as a 71 of 0 or 10.
                if (value == TextAttachment)
                {
                    return;
                }

                if (value < DxfAttachmentPoint.TopLeft || value > DxfAttachmentPoint.BottomRight)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        "A dimension's text is held by one of its nine points, 1 to 9."
                    );
                }

                SetWhole(71, (int)value, (int)TextAttachment);
            }
        }

        /// <summary>
        /// Gets or sets how the spacing of the text's lines is taken, as AutoCAD's <c>TextLineSpacingStyle</c> (group 72, from
        /// R2000 on); <see cref="DxfLineSpacingStyle.AtLeast"/> where the record gives none.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the style set is not one of <see cref="DxfLineSpacingStyle"/>.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public DxfLineSpacingStyle TextLineSpacingStyle
        {
            get => Own().Whole(72, Own().Base, 1) == 2 ? DxfLineSpacingStyle.Exactly : DxfLineSpacingStyle.AtLeast;
            set
            {
                if (value != DxfLineSpacingStyle.AtLeast && value != DxfLineSpacingStyle.Exactly)
                {
                    throw new ArgumentOutOfRangeException(nameof(value), value, "The spacing is at least or exactly.");
                }

                SetWhole(72, (int)value, (int)TextLineSpacingStyle);
            }
        }

        /// <summary>
        /// Gets or sets the spacing of the text's lines for AutoCAD's own, as AutoCAD's <c>TextLineSpacingFactor</c> (group 41 of
        /// AcDbDimension, from R2000 on): 1.5 spaces them half again as far; 1 where the record gives none.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the factor set is not from 0.25 to 4, as AutoCAD takes it.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public double TextLineSpacingFactor
        {
            get => Own().Real(41, Own().Base, 1.0);
            set
            {
                if (Same(value, TextLineSpacingFactor))
                {
                    return;
                }

                Guard.Finite(value, nameof(value), "A spacing has to be a finite number.");

                if (value < 0.25 || value > 4.0)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        "A dimension's lines are spaced from 0.25 to 4 times AutoCAD's own spacing."
                    );
                }

                Item.File.Requires(1015, "line spacing of a dimension's text", "R2000 (AC1015)");
                Write(g => g.Set(41, Numbers.Exact(value + 0.0), g.Base, BaseOrder));
            }
        }

        /// <summary>
        /// Gets or sets the anonymous block that draws the dimension (group 2), as AutoCAD's <c>DimBlockId</c> gives its id:
        /// <c>*D7</c>, drawn by AutoCAD; null where the record names none, as a dimensional constraint does, or the drawing has no
        /// block of its name. A dimension in no drawing yet, copied from one, gives the block of that drawing.
        /// </summary>
        /// <value>Set, a block of the drawing (of any drawing for a dimension made in code, whose drawing's block of the same name
        /// it then names), written as its name; the block is not drawn anew. An anonymous block set is marked as this dimension's
        /// own (flag 32 of group 70), as AutoCAD 2021 writes a DIMLINEAR's 70 as 32, so that a move takes the picture with it;
        /// give each dimension a block of its own.</value>
        /// <exception cref="ArgumentNullException">Thrown when the block set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the block set is a layout, in no drawing, or of another drawing than the
        /// dimension's.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public DxfBlockTableRecord DimBlock
        {
            get
            {
                string name = DxfReader.NameOf(Own().Text(2, Own().Base) ?? string.Empty);
                DxfDatabase database = (IsResident ? Item.File : Item.File.Origin)?.Database;
                return name.Length == 0 || database == null || !database.BlockTable.Has(name)
                    ? null
                    : database.BlockTable[name];
            }
            set
            {
                if (value == null)
                {
                    throw new ArgumentNullException(nameof(value));
                }

                if (value.File == null || value.IsLayout || (IsResident && value.File != Item.File))
                {
                    throw new ArgumentException(
                        "A dimension is drawn by a block of its own drawing, not a layout: "
                            + value.Name
                            + " is not one.",
                        nameof(value)
                    );
                }

                if (!string.Equals(value.Name, Own().Text(2, Own().Base), StringComparison.Ordinal))
                {
                    Write(g => g.Set(2, value.Name, g.Base, BaseOrder));
                }

                // An anonymous block given is the dimension's own (flag 32), as AutoCAD writes the block it draws for each.
                if (value.IsAnonymous && (Kind & 32) == 0)
                {
                    Write(g => SetFlag(g, 32, true));
                }
            }
        }

        /// <summary>
        /// Gets the point the block that draws the dimension is placed at (group 12, written in world coordinates in DXF and
        /// projected onto the dimension's elevation plane along <see cref="Normal"/>), as AutoCAD's <c>DimBlockPosition</c>:
        /// in world coordinates; at the dimension's elevation along its normal (the origin when elevation is zero) where the
        /// record gives no group 12.
        /// </summary>
        public GeoPoint3 DimBlockPosition
        {
            get
            {
                DxfDimGroups g = Own();
                GeoVector3 normal = Normal;
                double elevation = g.Point(11, g.Base, Origin).Z;
                bool hasBase = g.Find(12, g.Base) >= 0;
                bool hasSub = !hasBase && g.Find(12, g.Sub) >= 0;

                if (!hasBase && !hasSub)
                {
                    return elevation == 0.0 ? Origin : OcsToWorld(normal, new GeoPoint3(0.0, 0.0, elevation));
                }

                GeoPoint3 wcs = hasBase ? g.Point(12, g.Base, Origin) : g.Point(12, g.Sub, Origin);
                GeoPoint3 ocs = WorldToOcs(normal, wcs);
                return OcsToWorld(normal, new GeoPoint3(ocs.X, ocs.Y, elevation));
            }
        }

        /// <summary>Removes group 51 (the horizontal direction) from the record.</summary>
        internal void ClearHorizontalRotation()
        {
            DxfDimGroups now = Own();

            if (now.Find(51, now.Base) < 0)
            {
                return;
            }

            Write(g => g.Set(51, null, g.Base, BaseOrder));
        }

        /// <summary>Takes out the block's placement (groups 12, 22, 32) when the picture is drawn anew at the dimension's own points.</summary>
        internal void ClearDimBlockPosition()
        {
            DxfDimGroups now = Own();

            if (now.Find(12, now.All) < 0 && now.Find(22, now.All) < 0 && now.Find(32, now.All) < 0)
            {
                return;
            }

            Write(g =>
            {
                foreach (int code in new[] { 12, 22, 32 })
                {
                    g.Set(code, null, g.Base, BaseOrder);
                    g.Set(code, null, g.Sub, SubOrder);
                }
            });
        }

        /// <summary>
        /// Gets or sets the name of the style the dimension is drawn in (group 3), as AutoCAD's <c>DimensionStyleName</c>;
        /// <c>Standard</c> where the record gives none.
        /// </summary>
        /// <value>Set, the name of a style of the drawing's <see cref="DxfDatabase.DimStyleTable"/>, as the table spells it.</value>
        /// <exception cref="ArgumentNullException">Thrown when the name set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the drawing has no style of the name.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public string DimensionStyleName
        {
            get
            {
                string name = DxfReader.NameOf(Own().Text(3, Own().Base) ?? string.Empty);
                return name.Length == 0 ? "Standard" : name;
            }
            set
            {
                if (value == null)
                {
                    throw new ArgumentNullException(nameof(value));
                }

                if (string.Equals(value, DimensionStyleName, StringComparison.Ordinal))
                {
                    return;
                }

                DxfDatabase database = IsResident ? Item.File.Database : null;

                if (database != null)
                {
                    if (
                        !database.DimStyleTable.Has(value)
                        && !(database.Resolved(database.DimStyleTable, value) && database.DimStyleTable.Has(value))
                    )
                    {
                        throw new ArgumentException(
                            "The drawing has no dimension style named " + value + ".",
                            nameof(value)
                        );
                    }

                    value = database.DimStyleTable[value].Name;
                }

                Write(g => g.Set(3, value, g.Base, BaseOrder));
            }
        }

        /// <summary>
        /// Gets or sets the style the dimension is drawn in, as AutoCAD's <c>DimensionStyle</c> gives its id: the record of the
        /// drawing's <see cref="DxfDatabase.DimStyleTable"/> named by <see cref="DimensionStyleName"/>; null where the drawing has
        /// none of that name, or the dimension is in no drawing.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when the style set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the style set is of another drawing than the dimension's, or in none.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public DxfDimStyleTableRecord DimensionStyle
        {
            get
            {
                DxfDatabase database = IsResident ? Item.File.Database : null;
                return database != null && database.DimStyleTable.Has(DimensionStyleName)
                    ? database.DimStyleTable[DimensionStyleName]
                    : null;
            }
            set
            {
                if (value == null)
                {
                    throw new ArgumentNullException(nameof(value));
                }

                if (value.Item == null || (IsResident && value.Item.File != Item.File))
                {
                    throw new ArgumentException("A dimension is drawn in a style of its own drawing.", nameof(value));
                }

                DimensionStyleName = value.Name;
            }
        }

        #endregion

        #region The text's parts and zeros

        /// <summary>
        /// Gets or sets what is written before the measurement, as AutoCAD's <c>Prefix</c>: of <see cref="Dimpost"/>, what comes
        /// before its <c>&lt;&gt;</c>, Ø of <c>Ø&lt;&gt; mm</c>; empty where it has none.
        /// </summary>
        /// <value>Set, written into the override of <see cref="Dimpost"/>, its suffix kept.</value>
        /// <exception cref="ArgumentNullException">Thrown when the text set is null.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public string Prefix
        {
            get => Before(Dimpost, "<>");
            set
            {
                if (!string.Equals(value, Prefix, StringComparison.Ordinal))
                {
                    Dimpost = Joined(value, "<>", Suffix);
                }
            }
        }

        /// <summary>
        /// Gets or sets what is written after the measurement, as AutoCAD's <c>Suffix</c>: of <see cref="Dimpost"/>, what comes
        /// after its <c>&lt;&gt;</c>, " mm" of <c>Ø&lt;&gt; mm</c>, or the whole of one that has none.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when the text set is null.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public string Suffix
        {
            get => After(Dimpost, "<>");
            set
            {
                if (!string.Equals(value, Suffix, StringComparison.Ordinal))
                {
                    Dimpost = Joined(Prefix, "<>", value);
                }
            }
        }

        /// <summary>Gets or sets what is written before the measurement in alternate units, as AutoCAD's <c>AlternatePrefix</c>: of <see cref="Dimapost"/>, what comes before its <c>[]</c>.</summary>
        /// <exception cref="ArgumentNullException">Thrown when the text set is null.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public string AlternatePrefix
        {
            get => Before(Dimapost, "[]");
            set
            {
                if (!string.Equals(value, AlternatePrefix, StringComparison.Ordinal))
                {
                    Dimapost = Joined(value, "[]", AlternateSuffix);
                }
            }
        }

        /// <summary>Gets or sets what is written after the measurement in alternate units, as AutoCAD's <c>AlternateSuffix</c>: of <see cref="Dimapost"/>, what comes after its <c>[]</c>.</summary>
        /// <exception cref="ArgumentNullException">Thrown when the text set is null.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public string AlternateSuffix
        {
            get => After(Dimapost, "[]");
            set
            {
                if (!string.Equals(value, AlternateSuffix, StringComparison.Ordinal))
                {
                    Dimapost = Joined(AlternatePrefix, "[]", value);
                }
            }
        }

        /// <summary>Gets or sets whether leading zeros of decimal lengths are left out (flag 4 of <see cref="Dimzin"/>), as AutoCAD's <c>SuppressLeadingZeros</c>: .5 for 0.5.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public bool SuppressLeadingZeros
        {
            get => (Dimzin & 4) != 0;
            set => Dimzin = Bit(Dimzin, 4, value);
        }

        /// <summary>Gets or sets whether trailing zeros of decimal lengths are left out (flag 8 of <see cref="Dimzin"/>), as AutoCAD's <c>SuppressTrailingZeros</c>: 12.5 for 12.50.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public bool SuppressTrailingZeros
        {
            get => (Dimzin & 8) != 0;
            set => Dimzin = Bit(Dimzin, 8, value);
        }

        /// <summary>Gets or sets whether nought feet are left out (<see cref="Dimzin"/> of 0 or 3), as AutoCAD's <c>SuppressZeroFeet</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public bool SuppressZeroFeet
        {
            get => Feet(Dimzin);
            set => Dimzin = FeetAndInches(Dimzin, value, Inches(Dimzin));
        }

        /// <summary>Gets or sets whether nought inches are left out (<see cref="Dimzin"/> of 0 or 2), as AutoCAD's <c>SuppressZeroInches</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public bool SuppressZeroInches
        {
            get => Inches(Dimzin);
            set => Dimzin = FeetAndInches(Dimzin, Feet(Dimzin), value);
        }

        /// <summary>Gets or sets whether leading zeros of alternate units are left out (flag 4 of <see cref="Dimaltz"/>), as AutoCAD's <c>AltSuppressLeadingZeros</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public bool AltSuppressLeadingZeros
        {
            get => (Dimaltz & 4) != 0;
            set => Dimaltz = Bit(Dimaltz, 4, value);
        }

        /// <summary>Gets or sets whether trailing zeros of alternate units are left out (flag 8 of <see cref="Dimaltz"/>), as AutoCAD's <c>AltSuppressTrailingZeros</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public bool AltSuppressTrailingZeros
        {
            get => (Dimaltz & 8) != 0;
            set => Dimaltz = Bit(Dimaltz, 8, value);
        }

        /// <summary>Gets or sets whether nought feet of alternate units are left out, as AutoCAD's <c>AltSuppressZeroFeet</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public bool AltSuppressZeroFeet
        {
            get => Feet(Dimaltz);
            set => Dimaltz = FeetAndInches(Dimaltz, value, Inches(Dimaltz));
        }

        /// <summary>Gets or sets whether nought inches of alternate units are left out, as AutoCAD's <c>AltSuppressZeroInches</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public bool AltSuppressZeroInches
        {
            get => Inches(Dimaltz);
            set => Dimaltz = FeetAndInches(Dimaltz, Feet(Dimaltz), value);
        }

        /// <summary>Gets or sets whether leading zeros of tolerances are left out (flag 4 of <see cref="Dimtzin"/>), as AutoCAD's <c>ToleranceSuppressLeadingZeros</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public bool ToleranceSuppressLeadingZeros
        {
            get => (Dimtzin & 4) != 0;
            set => Dimtzin = Bit(Dimtzin, 4, value);
        }

        /// <summary>Gets or sets whether trailing zeros of tolerances are left out (flag 8 of <see cref="Dimtzin"/>), as AutoCAD's <c>ToleranceSuppressTrailingZeros</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public bool ToleranceSuppressTrailingZeros
        {
            get => (Dimtzin & 8) != 0;
            set => Dimtzin = Bit(Dimtzin, 8, value);
        }

        /// <summary>Gets or sets whether nought feet of tolerances are left out, as AutoCAD's <c>ToleranceSuppressZeroFeet</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public bool ToleranceSuppressZeroFeet
        {
            get => Feet(Dimtzin);
            set => Dimtzin = FeetAndInches(Dimtzin, value, Inches(Dimtzin));
        }

        /// <summary>Gets or sets whether nought inches of tolerances are left out, as AutoCAD's <c>ToleranceSuppressZeroInches</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public bool ToleranceSuppressZeroInches
        {
            get => Inches(Dimtzin);
            set => Dimtzin = FeetAndInches(Dimtzin, Feet(Dimtzin), value);
        }

        /// <summary>Gets or sets whether leading zeros of tolerances in alternate units are left out (flag 4 of <see cref="Dimalttz"/>), as AutoCAD's <c>AltToleranceSuppressLeadingZeros</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public bool AltToleranceSuppressLeadingZeros
        {
            get => (Dimalttz & 4) != 0;
            set => Dimalttz = Bit(Dimalttz, 4, value);
        }

        /// <summary>Gets or sets whether trailing zeros of tolerances in alternate units are left out (flag 8 of <see cref="Dimalttz"/>), as AutoCAD's <c>AltToleranceSuppressTrailingZeros</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public bool AltToleranceSuppressTrailingZeros
        {
            get => (Dimalttz & 8) != 0;
            set => Dimalttz = Bit(Dimalttz, 8, value);
        }

        /// <summary>Gets or sets whether nought feet of tolerances in alternate units are left out, as AutoCAD's <c>AltToleranceSuppressZeroFeet</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public bool AltToleranceSuppressZeroFeet
        {
            get => Feet(Dimalttz);
            set => Dimalttz = FeetAndInches(Dimalttz, value, Inches(Dimalttz));
        }

        /// <summary>Gets or sets whether nought inches of tolerances in alternate units are left out, as AutoCAD's <c>AltToleranceSuppressZeroInches</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public bool AltToleranceSuppressZeroInches
        {
            get => Inches(Dimalttz);
            set => Dimalttz = FeetAndInches(Dimalttz, Feet(Dimalttz), value);
        }

        /// <summary>Gets or sets whether leading zeros of angles are left out (flag 1 of <see cref="Dimazin"/>), as AutoCAD's <c>SuppressAngularLeadingZeros</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public bool SuppressAngularLeadingZeros
        {
            get => (Dimazin & 1) != 0;
            set => Dimazin = Bit(Dimazin, 1, value);
        }

        /// <summary>Gets or sets whether trailing zeros of angles are left out (flag 2 of <see cref="Dimazin"/>), as AutoCAD's <c>SuppressAngularTrailingZeros</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public bool SuppressAngularTrailingZeros
        {
            get => (Dimazin & 2) != 0;
            set => Dimazin = Bit(Dimazin, 2, value);
        }

        /// <summary>Gets the size of the centre mark, as AutoCAD's <c>CenterMarkSize</c>: the size of <see cref="Dimcen"/>, 2.5 for -2.5.</summary>
        public double CenterMarkSize => Math.Abs(Dimcen);

        /// <summary>Gets what the centre is marked with, as AutoCAD's <c>CenterMarkType</c>: by the sign of <see cref="Dimcen"/>, a mark above nought, a line below, none at nought.</summary>
        public DxfDimensionCenterMarkType CenterMarkType
        {
            get
            {
                double size = Dimcen;
                return size > 0.0 ? DxfDimensionCenterMarkType.Mark
                    : size < 0.0 ? DxfDimensionCenterMarkType.Line
                    : DxfDimensionCenterMarkType.None;
            }
        }

        #endregion

        #region The variables, overridden or the style's

        /// <summary>Gets or sets the text style of the text, as AutoCAD's <c>TextStyleId</c> gives its id: the style's <see cref="DxfDimStyleTableRecord.Dimtxsty"/> or the dimension's override of it (340); null where neither names one.</summary>
        /// <exception cref="ArgumentException">Thrown when the style set is of another drawing.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public DxfTextStyleTableRecord TextStyle
        {
            get => (DxfTextStyleTableRecord)Get(V("Dimtxsty"));
            set => Set(V("Dimtxsty"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimadec"/>, as AutoCAD's <c>Dimadec</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not from 0 to 8.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public int Dimadec
        {
            get => (int)Get(V("Dimadec"));
            set => Set(V("Dimadec"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimalt"/>, as AutoCAD's <c>Dimalt</c>: its override, else its style's.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public bool Dimalt
        {
            get => (bool)Get(V("Dimalt"));
            set => Set(V("Dimalt"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimaltd"/>, as AutoCAD's <c>Dimaltd</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not from 0 to 8.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public int Dimaltd
        {
            get => (int)Get(V("Dimaltd"));
            set => Set(V("Dimaltd"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimaltf"/>, as AutoCAD's <c>Dimaltf</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not a finite number above nought.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public double Dimaltf
        {
            get => (double)Get(V("Dimaltf"));
            set => Set(V("Dimaltf"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimaltrnd"/>, as AutoCAD's <c>Dimaltrnd</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not a finite number of nought or more.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public double Dimaltrnd
        {
            get => (double)Get(V("Dimaltrnd"));
            set => Set(V("Dimaltrnd"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimalttd"/>, as AutoCAD's <c>Dimalttd</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not from 0 to 8.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public int Dimalttd
        {
            get => (int)Get(V("Dimalttd"));
            set => Set(V("Dimalttd"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimalttz"/>, as AutoCAD's <c>Dimalttz</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not from 0 to 15.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public int Dimalttz
        {
            get => (int)Get(V("Dimalttz"));
            set => Set(V("Dimalttz"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimaltu"/>, as AutoCAD's <c>Dimaltu</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not from 1 to 8.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public int Dimaltu
        {
            get => (int)Get(V("Dimaltu"));
            set => Set(V("Dimaltu"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimaltz"/>, as AutoCAD's <c>Dimaltz</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not from 0 to 15.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public int Dimaltz
        {
            get => (int)Get(V("Dimaltz"));
            set => Set(V("Dimaltz"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimapost"/>, as AutoCAD's <c>Dimapost</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentNullException">Thrown when the text set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the text set has a line break in it.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public string Dimapost
        {
            get => (string)Get(V("Dimapost"));
            set => Set(V("Dimapost"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimarcsym"/>, as AutoCAD's <c>Dimarcsym</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not from 0 to 2.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public int Dimarcsym
        {
            get => (int)Get(V("Dimarcsym"));
            set => Set(V("Dimarcsym"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimasz"/>, as AutoCAD's <c>Dimasz</c>: its override, else its style's; 4.5 where it overrides the style's 2.5 with 4.5 (1070 41, 1040 4.5).</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not a finite number of nought or more.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public double Dimasz
        {
            get => (double)Get(V("Dimasz"));
            set => Set(V("Dimasz"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimatfit"/>, as AutoCAD's <c>Dimatfit</c>: its override, else its style's.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public int Dimatfit
        {
            get => (int)Get(V("Dimatfit"));
            set => Set(V("Dimatfit"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimaunit"/>, as AutoCAD's <c>Dimaunit</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not from 0 to 4.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public int Dimaunit
        {
            get => (int)Get(V("Dimaunit"));
            set => Set(V("Dimaunit"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimazin"/>, as AutoCAD's <c>Dimazin</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not from 0 to 15.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public int Dimazin
        {
            get => (int)Get(V("Dimazin"));
            set => Set(V("Dimazin"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimblk"/>, as AutoCAD's <c>Dimblk</c>: its override (1005 the block's handle, or 1000 its name in a file of R12), else its style's; null for the closed filled arrowhead.</summary>
        /// <exception cref="ArgumentException">Thrown when the block set is a layout, or of another drawing.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public DxfBlockTableRecord Dimblk
        {
            get => (DxfBlockTableRecord)Get(V("Dimblk"));
            set => Set(V("Dimblk"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimblk1"/>, as AutoCAD's <c>Dimblk1</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentException">Thrown when the block set is a layout, or of another drawing.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public DxfBlockTableRecord Dimblk1
        {
            get => (DxfBlockTableRecord)Get(V("Dimblk1"));
            set => Set(V("Dimblk1"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimblk2"/>, as AutoCAD's <c>Dimblk2</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentException">Thrown when the block set is a layout, or of another drawing.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public DxfBlockTableRecord Dimblk2
        {
            get => (DxfBlockTableRecord)Get(V("Dimblk2"));
            set => Set(V("Dimblk2"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimcen"/>, as AutoCAD's <c>Dimcen</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not finite.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public double Dimcen
        {
            get => (double)Get(V("Dimcen"));
            set => Set(V("Dimcen"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimclrd"/>, as AutoCAD's <c>Dimclrd</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentNullException">Thrown when the colour set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the colour set is a true colour.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public DxfColor Dimclrd
        {
            get => (DxfColor)Get(V("Dimclrd"));
            set => Set(V("Dimclrd"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimclre"/>, as AutoCAD's <c>Dimclre</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentNullException">Thrown when the colour set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the colour set is a true colour.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public DxfColor Dimclre
        {
            get => (DxfColor)Get(V("Dimclre"));
            set => Set(V("Dimclre"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimclrt"/>, as AutoCAD's <c>Dimclrt</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentNullException">Thrown when the colour set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the colour set is a true colour.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public DxfColor Dimclrt
        {
            get => (DxfColor)Get(V("Dimclrt"));
            set => Set(V("Dimclrt"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimdec"/>, as AutoCAD's <c>Dimdec</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not from 0 to 8.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public int Dimdec
        {
            get => (int)Get(V("Dimdec"));
            set => Set(V("Dimdec"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimdle"/>, as AutoCAD's <c>Dimdle</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not a finite number of nought or more.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public double Dimdle
        {
            get => (double)Get(V("Dimdle"));
            set => Set(V("Dimdle"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimdli"/>, as AutoCAD's <c>Dimdli</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not a finite number of nought or more.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public double Dimdli
        {
            get => (double)Get(V("Dimdli"));
            set => Set(V("Dimdli"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimdsep"/>, as AutoCAD's <c>Dimdsep</c>: its override, else its style's.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public char Dimdsep
        {
            get => (char)Get(V("Dimdsep"));
            set => Set(V("Dimdsep"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimexe"/>, as AutoCAD's <c>Dimexe</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not a finite number of nought or more.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public double Dimexe
        {
            get => (double)Get(V("Dimexe"));
            set => Set(V("Dimexe"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimexo"/>, as AutoCAD's <c>Dimexo</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not a finite number of nought or more.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public double Dimexo
        {
            get => (double)Get(V("Dimexo"));
            set => Set(V("Dimexo"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimfrac"/>, as AutoCAD's <c>Dimfrac</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not from 0 to 2.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public int Dimfrac
        {
            get => (int)Get(V("Dimfrac"));
            set => Set(V("Dimfrac"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimfxlen"/>, as AutoCAD's <c>Dimfxlen</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not finite.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2007.</exception>
        public double Dimfxlen
        {
            get => (double)Get(V("Dimfxlen"));
            set => Set(V("Dimfxlen"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.DimfxlenOn"/>, as AutoCAD's <c>DimfxlenOn</c>: its override, else its style's.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2007.</exception>
        public bool DimfxlenOn
        {
            get => (bool)Get(V("DimfxlenOn"));
            set => Set(V("DimfxlenOn"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimgap"/>, as AutoCAD's <c>Dimgap</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not finite.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public double Dimgap
        {
            get => (double)Get(V("Dimgap"));
            set => Set(V("Dimgap"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimjogang"/> in radians, as AutoCAD's <c>Dimjogang</c>: its override (in radians, as AutoCAD keeps it), else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the angle set is not finite.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2007.</exception>
        public double Dimjogang
        {
            get => (double)Get(V("Dimjogang"));
            set => Set(V("Dimjogang"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimjust"/>, as AutoCAD's <c>Dimjust</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not from 0 to 4.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public int Dimjust
        {
            get => (int)Get(V("Dimjust"));
            set => Set(V("Dimjust"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimldrblk"/>, as AutoCAD's <c>Dimldrblk</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentException">Thrown when the block set is a layout, or of another drawing.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public DxfBlockTableRecord Dimldrblk
        {
            get => (DxfBlockTableRecord)Get(V("Dimldrblk"));
            set => Set(V("Dimldrblk"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimlfac"/>, as AutoCAD's <c>Dimlfac</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is nought or not finite.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public double Dimlfac
        {
            get => (double)Get(V("Dimlfac"));
            set => Set(V("Dimlfac"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimlim"/>, as AutoCAD's <c>Dimlim</c>: its override, else its style's.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public bool Dimlim
        {
            get => (bool)Get(V("Dimlim"));
            set => Set(V("Dimlim"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimltex1"/>, as AutoCAD's <c>Dimltex1</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentException">Thrown when the linetype set is of another drawing.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2007.</exception>
        public DxfLinetypeTableRecord Dimltex1
        {
            get => (DxfLinetypeTableRecord)Get(V("Dimltex1"));
            set => Set(V("Dimltex1"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimltex2"/>, as AutoCAD's <c>Dimltex2</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentException">Thrown when the linetype set is of another drawing.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2007.</exception>
        public DxfLinetypeTableRecord Dimltex2
        {
            get => (DxfLinetypeTableRecord)Get(V("Dimltex2"));
            set => Set(V("Dimltex2"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimltype"/>, as AutoCAD's <c>Dimltype</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentException">Thrown when the linetype set is of another drawing.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2007.</exception>
        public DxfLinetypeTableRecord Dimltype
        {
            get => (DxfLinetypeTableRecord)Get(V("Dimltype"));
            set => Set(V("Dimltype"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimlunit"/>, as AutoCAD's <c>Dimlunit</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not from 1 to 6.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public int Dimlunit
        {
            get => (int)Get(V("Dimlunit"));
            set => Set(V("Dimlunit"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimlwd"/>, as AutoCAD's <c>Dimlwd</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the weight set is not one of AutoCAD's.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public DxfLineWeight Dimlwd
        {
            get => (DxfLineWeight)Get(V("Dimlwd"));
            set => Set(V("Dimlwd"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimlwe"/>, as AutoCAD's <c>Dimlwe</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the weight set is not one of AutoCAD's.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public DxfLineWeight Dimlwe
        {
            get => (DxfLineWeight)Get(V("Dimlwe"));
            set => Set(V("Dimlwe"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimpost"/>, as AutoCAD's <c>Dimpost</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentNullException">Thrown when the text set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the text set has a line break in it.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public string Dimpost
        {
            get => (string)Get(V("Dimpost"));
            set => Set(V("Dimpost"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimrnd"/>, as AutoCAD's <c>Dimrnd</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not a finite number of nought or more.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public double Dimrnd
        {
            get => (double)Get(V("Dimrnd"));
            set => Set(V("Dimrnd"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimsah"/>, as AutoCAD's <c>Dimsah</c>: its override, else its style's.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public bool Dimsah
        {
            get => (bool)Get(V("Dimsah"));
            set => Set(V("Dimsah"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimscale"/>, as AutoCAD's <c>Dimscale</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not a finite number of nought or more.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public double Dimscale
        {
            get => (double)Get(V("Dimscale"));
            set => Set(V("Dimscale"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimsd1"/>, as AutoCAD's <c>Dimsd1</c>: its override, else its style's.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public bool Dimsd1
        {
            get => (bool)Get(V("Dimsd1"));
            set => Set(V("Dimsd1"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimsd2"/>, as AutoCAD's <c>Dimsd2</c>: its override, else its style's.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public bool Dimsd2
        {
            get => (bool)Get(V("Dimsd2"));
            set => Set(V("Dimsd2"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimse1"/>, as AutoCAD's <c>Dimse1</c>: its override, else its style's.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public bool Dimse1
        {
            get => (bool)Get(V("Dimse1"));
            set => Set(V("Dimse1"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimse2"/>, as AutoCAD's <c>Dimse2</c>: its override, else its style's.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public bool Dimse2
        {
            get => (bool)Get(V("Dimse2"));
            set => Set(V("Dimse2"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimsoxd"/>, as AutoCAD's <c>Dimsoxd</c>: its override, else its style's.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public bool Dimsoxd
        {
            get => (bool)Get(V("Dimsoxd"));
            set => Set(V("Dimsoxd"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimtad"/>, as AutoCAD's <c>Dimtad</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not from 0 to 4.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public int Dimtad
        {
            get => (int)Get(V("Dimtad"));
            set => Set(V("Dimtad"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimtdec"/>, as AutoCAD's <c>Dimtdec</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not from 0 to 8.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public int Dimtdec
        {
            get => (int)Get(V("Dimtdec"));
            set => Set(V("Dimtdec"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimtfac"/>, as AutoCAD's <c>Dimtfac</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not a finite number above nought.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public double Dimtfac
        {
            get => (double)Get(V("Dimtfac"));
            set => Set(V("Dimtfac"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimtfill"/>, as AutoCAD's <c>Dimtfill</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not from 0 to 2.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2007.</exception>
        public int Dimtfill
        {
            get => (int)Get(V("Dimtfill"));
            set => Set(V("Dimtfill"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimtfillclr"/>, as AutoCAD's <c>Dimtfillclr</c>: its override (1070 70), else its style's.</summary>
        /// <exception cref="ArgumentNullException">Thrown when the colour set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the colour set is a true colour.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2007.</exception>
        public DxfColor Dimtfillclr
        {
            get => (DxfColor)Get(V("Dimtfillclr"));
            set => Set(V("Dimtfillclr"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimtih"/>, as AutoCAD's <c>Dimtih</c>: its override, else its style's.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public bool Dimtih
        {
            get => (bool)Get(V("Dimtih"));
            set => Set(V("Dimtih"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimtix"/>, as AutoCAD's <c>Dimtix</c>: its override, else its style's.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public bool Dimtix
        {
            get => (bool)Get(V("Dimtix"));
            set => Set(V("Dimtix"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimtm"/>, as AutoCAD's <c>Dimtm</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not finite.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public double Dimtm
        {
            get => (double)Get(V("Dimtm"));
            set => Set(V("Dimtm"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimtmove"/>, as AutoCAD's <c>Dimtmove</c>: its override, else its style's.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public int Dimtmove
        {
            get => (int)Get(V("Dimtmove"));
            set => Set(V("Dimtmove"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimtofl"/>, as AutoCAD's <c>Dimtofl</c>: its override, else its style's.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public bool Dimtofl
        {
            get => (bool)Get(V("Dimtofl"));
            set => Set(V("Dimtofl"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimtoh"/>, as AutoCAD's <c>Dimtoh</c>: its override, else its style's.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public bool Dimtoh
        {
            get => (bool)Get(V("Dimtoh"));
            set => Set(V("Dimtoh"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimtol"/>, as AutoCAD's <c>Dimtol</c>: its override, else its style's.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public bool Dimtol
        {
            get => (bool)Get(V("Dimtol"));
            set => Set(V("Dimtol"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimtolj"/>, as AutoCAD's <c>Dimtolj</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not from 0 to 2.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public int Dimtolj
        {
            get => (int)Get(V("Dimtolj"));
            set => Set(V("Dimtolj"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimtp"/>, as AutoCAD's <c>Dimtp</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not finite.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public double Dimtp
        {
            get => (double)Get(V("Dimtp"));
            set => Set(V("Dimtp"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimtsz"/>, as AutoCAD's <c>Dimtsz</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not a finite number of nought or more.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public double Dimtsz
        {
            get => (double)Get(V("Dimtsz"));
            set => Set(V("Dimtsz"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimtvp"/>, as AutoCAD's <c>Dimtvp</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not finite.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public double Dimtvp
        {
            get => (double)Get(V("Dimtvp"));
            set => Set(V("Dimtvp"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimtxt"/>, as AutoCAD's <c>Dimtxt</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not a finite number above nought.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public double Dimtxt
        {
            get => (double)Get(V("Dimtxt"));
            set => Set(V("Dimtxt"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimtxtdirection"/>, as AutoCAD's <c>Dimtxtdirection</c>: its override (1070 294), else its style's.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2010.</exception>
        public bool Dimtxtdirection
        {
            get => (bool)Get(V("Dimtxtdirection"));
            set => Set(V("Dimtxtdirection"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimaltmzf"/>, as AutoCAD's <c>Dimaltmzf</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not finite.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension's file is older than R2010 (AC1024), or the dimension is erased.</exception>
        public double Dimaltmzf
        {
            get => (double)Get(V("Dimaltmzf"));
            set => Set(V("Dimaltmzf"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimaltmzs"/>, as AutoCAD's <c>Dimaltmzs</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentNullException">Thrown when the text set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the text set has a line break in it.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension's file is older than R2010 (AC1024), or the dimension is erased.</exception>
        public string Dimaltmzs
        {
            get => (string)Get(V("Dimaltmzs"));
            set => Set(V("Dimaltmzs"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimmzf"/>, as AutoCAD's <c>Dimmzf</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not finite.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension's file is older than R2010 (AC1024), or the dimension is erased.</exception>
        public double Dimmzf
        {
            get => (double)Get(V("Dimmzf"));
            set => Set(V("Dimmzf"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimmzs"/>, as AutoCAD's <c>Dimmzs</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentNullException">Thrown when the text set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the text set has a line break in it.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension's file is older than R2010 (AC1024), or the dimension is erased.</exception>
        public string Dimmzs
        {
            get => (string)Get(V("Dimmzs"));
            set => Set(V("Dimmzs"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimtaln"/>, DIMTALN, how tolerances are lined up, as AutoCAD's <c>ToleranceAlignment</c>: 0 at their signs, 1 at their decimal separators (<c>\S+0.2~.-0.1;</c> where 0 writes <c>\S+0.2^ -0.1;</c>): its own, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not 0 or 1.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public int Dimtaln
        {
            get => (int)Get(DxfDimVariable.Alignment);
            set => Set(DxfDimVariable.Alignment, value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimtzin"/>, as AutoCAD's <c>Dimtzin</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not from 0 to 15.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public int Dimtzin
        {
            get => (int)Get(V("Dimtzin"));
            set => Set(V("Dimtzin"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimupt"/>, as AutoCAD's <c>Dimupt</c>: its override, else its style's.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or its file is older than R2000.</exception>
        public bool Dimupt
        {
            get => (bool)Get(V("Dimupt"));
            set => Set(V("Dimupt"), value);
        }

        /// <summary>Gets or sets the dimension's <see cref="DxfDimStyleTableRecord.Dimzin"/>, as AutoCAD's <c>Dimzin</c>: its override, else its style's.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not from 0 to 15.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public int Dimzin
        {
            get => (int)Get(V("Dimzin"));
            set => Set(V("Dimzin"), value);
        }

        /// <summary>
        /// Gets the variables the dimension is drawn with, as AutoCAD's <c>GetDimstyleData</c>: a new
        /// <see cref="DxfDimStyleTableRecord"/> in no table, named as the dimension's style, each variable as the dimension reads
        /// it, its override or its style's.
        /// </summary>
        /// <returns>The record, to be read, or given to another dimension by <see cref="SetDimstyleData"/>.</returns>
        public DxfDimStyleTableRecord GetDimstyleData()
        {
            var data = new DxfDimStyleTableRecord { Name = DimensionStyleName };

            foreach (DxfDimVariable variable in DxfDimVariable.All)
            {
                data.Keep(variable, Get(variable));
            }

            data.Keep(DxfDimVariable.Alignment, Get(DxfDimVariable.Alignment));
            return data;
        }

        /// <summary>
        /// Gives the dimension the variables of a record, as AutoCAD 2021's .NET <c>Dimension.SetDimstyleData</c>: each that
        /// differs from what the dimension reads written as an override; those the dimension reads already change nothing.
        /// A variable its file's version has not is passed over where the record holds AutoCAD's own value of it, and refused
        /// where it holds another; a record that names no text style leaves the dimension's as it is. Finite real and whole
        /// number values stored in the record are taken as written (including out-of-range values such as a <c>DIMTXT</c> of
        /// nought or a <c>DIMDEC</c> of 12), matching AutoCAD 2021's <c>Dimension.SetDimstyleData</c>, while direct property
        /// setters on the dimension enforce AutoCAD 2021's .NET entity bounds. Every value is checked for finiteness, validity,
        /// version support and drawing ownership before any is written.
        /// </summary>
        /// <param name="style">The record: of a table, or made in code, as <see cref="GetDimstyleData"/> gives one.</param>
        /// <exception cref="ArgumentNullException">Thrown when the record is null, or holds a null text or colour.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when a value of the record is not finite or not a valid lineweight.</exception>
        /// <exception cref="ArgumentException">Thrown when a block, linetype or text style of the record is of another drawing.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased, or the record holds a value other than
        /// AutoCAD's own of a variable the dimension's file is too old to hold.</exception>
        public void SetDimstyleData(DxfDimStyleTableRecord style)
        {
            foreach (
                KeyValuePair<DxfDimVariable, object> change in DxfDimStyleTableRecord.CollectEntityOverrides(
                    this,
                    style,
                    Get,
                    allowNonResidentReference: true,
                    ownerNoun: "dimension"
                )
            )
            {
                Set(change.Key, change.Value, checkRange: false);
            }
        }

        /// <summary>
        /// Takes away the dimension's overrides of its dimension style, as AutoCAD's <c>SetFromStyle</c>: the list DSTYLE of its
        /// extended data of ACAD, the rest of that data kept, and the data of ACAD with it where nothing else is left; each
        /// variable then reads as its style has it, a dimension of <c>Dimasz</c> 4.5 of its own over a style of 3.5 reading 3.5. A
        /// dimension of no overrides changes nothing. The block AutoCAD drew the dimension with is not drawn anew.
        /// </summary>
        /// <returns>Whether the dimension's drawing (for a copy in no file, the drawing it was copied from) has the dimension
        /// style it names (<see cref="DimensionStyleName"/>); false, and nothing changed, where it has not, or the dimension is
        /// in none.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the dimension has overrides and is erased.</exception>
        public override bool SetFromStyle()
        {
            DxfDatabase database = (IsResident || Item.File.IsDetached ? Item.File.NamingDrawing : null)?.Database;

            if (database == null || !database.DimStyleTable.Has(DimensionStyleName))
            {
                return false;
            }

            List<DxfTypedValue> data = AcadData();

            if (data != null && Bounds(data, out int open, out int close))
            {
                // The 1000 DSTYLE before the opening brace, the brace and what it holds, and the closing brace.
                data.RemoveRange(open - 1, close - open + 2);
                WriteXData(data, false);
            }

            if (AlignmentOf(this) != null)
            {
                // An application's 1001 alone takes its data away.
                WriteXData(new[] { new DxfTypedValue(1001, DxfDimVariable.AlignmentApplication) }, false);
            }

            // The blocks, linetypes and text styles set while the dimension is in no drawing are overrides too.
            _held = null;
            return true;
        }

        /// <summary>
        /// Gets the text the dimension writes for a measurement, as AutoCAD's <c>FormatMeasurement</c>: the measurement in the
        /// units and to the places of the variables it reads, put into a text as its own text is. A length is multiplied by
        /// <see cref="Dimlfac"/> (a negative one taken as its size in paper space and as 1 elsewhere, as AutoCAD takes it),
        /// rounded by <see cref="Dimrnd"/> (half to even, as AutoCAD 2021 rounds DIMRND and DIMALTRND) and written in <see cref="Dimlunit"/>: 1 scientific, 2 decimal, 3 engineering,
        /// 4 architectural, 5 fractional, 6 as the Windows desktop writes it under the culture of the thread; to
        /// <see cref="Dimdec"/> places, or in architectural and fractional units to a fraction of 2 to the power of them, stacked
        /// as <see cref="Dimfrac"/> says in AutoCAD's codes of an MTEXT; its zeros left out as <see cref="Dimzin"/> says,
        /// <see cref="Dimdsep"/> its decimal separator, <see cref="Dimpost"/> about it; tolerances (<see cref="Dimtol"/>) or
        /// limits (<see cref="Dimlim"/>) formatted with <see cref="Dimtp"/>, <see cref="Dimtm"/>, <see cref="Dimtdec"/>,
        /// <see cref="Dimtzin"/>, <see cref="Dimtolj"/> (a leading <c>\A1;</c> or <c>\A2;</c> is written only with tolerances
        /// or limits; plain measurements have no <c>\A</c> code) and <see cref="Dimtfac"/> (as absolute text height, scaled from
        /// the text style's fixed <see cref="DxfTextStyleTableRecord.TextSize"/> when positive, else <see cref="Dimtxt"/> times
        /// <see cref="Dimscale"/>); and where <see cref="Dimalt"/> is on, its alternate units after a space in brackets (with
        /// <see cref="Dimalttd"/> and <see cref="Dimalttz"/> for alternate tolerances and limits, and scaled brackets when
        /// stacked), or replacing the first <c>[]</c> with the same bracketed text when <paramref name="dimensionText"/> also
        /// contains <c>&lt;&gt;</c> (a <c>[]</c> without <c>&lt;&gt;</c> is left literal). An angle, of a
        /// <see cref="DxfLineAngularDimension2"/> or a <see cref="DxfPoint3AngularDimension"/>, is given in radians and written
        /// in <see cref="Dimaunit"/> (0 decimal degrees, 1 degrees, minutes and seconds, 2 grads, 3 radians) to
        /// <see cref="Dimadec"/> places (those of <see cref="Dimdec"/> at -1), its zeros left out as <see cref="Dimazin"/> says,
        /// with angular tolerances and limits in the same unit. In the style ISO-25, two places, a
        /// comma and trailing zeros left out, 1234.5 is <c>1234,5</c> and 60 is <c>60</c>; in architectural units to a sixteenth,
        /// not stacked, 15.5 is <c>1'-3 1/2"</c>; to two decimal places 2.675 is <c>2.68</c>, a number being rounded as its 15
        /// significant figures (a .NET decimal), half away from nought; pi / 4 of an angular dimension is <c>45°</c>. The arc
        /// symbol and the R or diameter sign before a radius are not part of it.
        /// </summary>
        /// <param name="measurement">The measurement: a length in drawing units, or an angle in radians; <see cref="Measurement"/> for the one the dimension shows.</param>
        /// <param name="dimensionText">The text to put it in, as <see cref="DimensionText"/>: empty or null for the measurement alone, <c>&lt;&gt; TYP</c> for it and TYP after it, <c>&lt;&gt; ([])</c> with the bracketed alternate measurement in the brackets' place, a single space for no text.</param>
        /// <returns>The text: <c>60</c>, or <c>60 TYP</c>.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the measurement is not a finite number.</exception>
        public string FormatMeasurement(double measurement, string dimensionText) =>
            FormatMeasurement(measurement, dimensionText, null);

        /// <summary>
        /// Formats a measurement with an optional dimension-kind prefix (<c>R</c>, <c>∅</c>) placed after any leading
        /// vertical-alignment code (<c>\A1;</c>, <c>\A2;</c>) and suppressed when <see cref="Dimpost"/> contains <c>&lt;&gt;</c>.
        /// </summary>
        internal string FormatMeasurement(double measurement, string dimensionText, string prefix)
        {
            Guard.Finite(measurement, nameof(measurement), "The measurement has to be a finite number.");
            return DxfDimFormat.Text(dimensionText, measurement, IsAngular, InPaperSpace, name => Get(V(name)), prefix);
        }

        #endregion

        #region Moving

        /// <summary>
        /// Moves, turns, scales or mirrors the dimension, as AutoCAD's <c>TransformBy</c> moves its points and as ezdxf's
        /// <c>transform()</c> carries them: the points the file writes in world coordinates (10, 13, 14, 15 and those of the
        /// kind) moved by the transformation, those it writes in the system of the normal (11, 12, the arc point 16) carried into
        /// the system of the new normal, the direction measured along (50) turned with it, the horizontal direction (51) updated
        /// for an ordinate or a non-uniform transformation (left as it is under a uniform transformation of any other kind), the
        /// explicit text rotation (53) kept as it is as AutoCAD 2021 keeps it, and the normal turned; the record written once.
        /// The block that draws the dimension is moved with it where it is the dimension's alone (flag 32 of group 70) and the
        /// record places it at no point of its own (12); one that another dimension draws by too is first copied, so that the
        /// other keeps its picture; one an INSERT places too is moved where it is, as AutoCAD 2021 draws it anew there: each of its entities moved by the transformation, seen from the system
        /// of the normal, as <see cref="DxfEntity.TransformBy(GeoTransform3)"/> moves one; an entity of a type the library keeps
        /// as it is, or one that cannot hold the move, is left, as ezdxf leaves it.
        /// </summary>
        /// <param name="transform">The transformation.</param>
        /// <exception cref="ArgumentNullException">Thrown when the transformation is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the transformation takes the plane of the dimension to no plane.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        private protected override void TransformEntity(GeoTransform3 transform)
        {
            if (transform == null)
            {
                throw new ArgumentNullException(nameof(transform));
            }

            if (DxfOcsTransform.IsIdentity(transform))
            {
                return;
            }

            GeoVector3 normal = Normal;
            var ocs = new DxfOcsTransform(normal, transform);
            bool placed = Own().Find(12, Own().All) >= 0;
            bool own = (Kind & 32) != 0;
            DxfBlockTableRecord block = IsResident && own && !placed ? DimBlock : null;

            // A block another dimension draws by too, as a file can say, is left to it: this one is given a copy to move. One an
            // INSERT places too is moved where it is, as AutoCAD 2021 draws it anew there.
            if (block != null && Item.File.DrawnByAnotherDimension(block.Name, Handle))
            {
                DxfFile.OwnPicture(this);
                block = DimBlock;
            }

            DxfDimGroups g = Edit();

            foreach (KeyValuePair<int, bool> point in OcsPoints(g))
            {
                DxfDimGroups.Range part = point.Value ? g.Sub : g.Base;

                if (g.Find(point.Key, part) >= 0)
                {
                    g.SetPoint(
                        point.Key,
                        ocs.TransformVertex(g.Point(point.Key, part, Origin)),
                        part,
                        point.Value ? SubOrder : BaseOrder,
                        Origin
                    );
                }
            }

            foreach (KeyValuePair<int, bool> point in WcsPoints(g))
            {
                DxfDimGroups.Range part = point.Value ? g.Sub : g.Base;

                if (g.Find(point.Key, part) >= 0)
                {
                    g.SetPoint(
                        point.Key,
                        transform.Transform(g.Point(point.Key, part, Origin)),
                        part,
                        point.Value ? SubOrder : BaseOrder,
                        Origin
                    );
                }
            }

            TurnAngles(g, ocs, true);
            GeoVector3 turned = ocs.NewExtrusion;
            KeyValuePair<int, string>[] normalGroups = NormalGroups(turned);

            foreach (KeyValuePair<int, string> group in normalGroups)
            {
                g.Set(group.Key, group.Value, g.Base, BaseOrder);
            }

            g.Write(BaseOrder);

            // An annotative dimension holds a picture for each scale, and points in each context: the pictures move where the
            // record's does, and the points with the record's, a shared picture or a copy in no file alike.
            bool scaled =
                (Item.CopiedContexts != null || Item.File.ExtensionDictionaryOf(Item) != null)
                && Annotative == DxfAnnotativeStates.True;

            if (block != null)
            {
                MovePicture(block, normal, turned, transform);

                foreach (DimensionPicture picture in scaled ? DimensionPictures() : new List<DimensionPicture>())
                {
                    if (picture.Block != null && picture.Block != block)
                    {
                        MovePicture(picture.Block, normal, turned, transform);
                    }
                }
            }

            if (scaled)
            {
                MoveDimensionContexts(transform, ocs);
            }
        }

        /// <summary>
        /// Turns the angles of the dimension as a change of its system turns them: the direction measured along (50) as the
        /// angle of the same direction in the new system, as ezdxf turns it; the explicit text rotation (53) is kept as it
        /// is, as AutoCAD 2021 keeps it through ROTATE, SCALE, MIRROR and EXPLODE. The horizontal direction (51), the
        /// negative of the angle from the system's x to the user's, is turned as the negative of the new angle of that x
        /// for an ordinate (written where it was nought too when moving, so that the ordinate measures along the same axes),
        /// for any other dimension under a 3D non-uniform transformation (written in [0, 360), as AutoCAD 2021 writes 51
        /// on a non-uniform EXPLODE, including when |sx| == |sy| != |sz|), and when changing normal on a record that holds
        /// 51; a 3D-uniform transformation of a non-ordinate leaves 51 as it is, as AutoCAD 2021's ROTATE, SCALE and
        /// MIRROR leave it.
        /// </summary>
        private void TurnAngles(DxfDimGroups g, DxfOcsTransform ocs, bool moving)
        {
            bool ordinate = this is DxfOrdinateDimension;

            foreach (
                KeyValuePair<int, bool> angle in new[]
                {
                    new KeyValuePair<int, bool>(51, false),
                    new KeyValuePair<int, bool>(50, true),
                }
            )
            {
                DxfDimGroups.Range part = angle.Value ? g.Sub : g.Base;
                int at = g.Find(angle.Key, part);
                double degrees = g.Real(angle.Key, part, 0.0);

                if (angle.Key == 51)
                {
                    if (ordinate)
                    {
                        double level = -ocs.TransformDegrees(-degrees) + 0.0;

                        if (at >= 0)
                        {
                            g.List[at] = new KeyValuePair<int, string>(51, Numbers.Exact(level));
                        }
                        else if (moving || !Same(level, 0.0))
                        {
                            g.Set(51, Numbers.Exact(level), g.Base, BaseOrder);
                        }
                    }
                    else if (moving ? !ocs.ScaleUniform3D : at >= 0)
                    {
                        double level = DxfOcsTransform.WholeTurn(-ocs.TransformDegrees(-degrees));

                        if (at >= 0)
                        {
                            g.List[at] = new KeyValuePair<int, string>(51, Numbers.Exact(level));
                        }
                        else
                        {
                            g.Set(51, Numbers.Exact(level), g.Base, BaseOrder);
                        }
                    }

                    continue;
                }

                if (at >= 0)
                {
                    g.List[at] = new KeyValuePair<int, string>(
                        angle.Key,
                        Numbers.Exact(ocs.TransformDegrees(degrees) + 0.0)
                    );
                }
                else if (angle.Key == 50 && this is DxfRotatedDimension)
                {
                    // AutoCAD leaves the rotation out of a linear dimension drawn level: turned, it has to be written.
                    double turned = ocs.TransformDegrees(degrees) + 0.0;

                    if (!Same(turned, 0.0))
                    {
                        g.Set(50, Numbers.Exact(turned), g.Sub, SubOrder);
                    }
                }
            }
        }

        /// <summary>
        /// Moves the entities of the block that draws the dimension by a transformation seen from the dimension's system: taken
        /// from the system of the old normal into the world, moved, and taken into the system of the new, as the block's entities
        /// stand in the system of the dimension's normal. The move along the normal is left out: the block stands at no height of
        /// its own, the dimension's elevation (the z of its group 11) lifting it where it is drawn, as AutoCAD 2021 keeps a
        /// block's lines at z 0 when the dimension is moved up 7.
        /// </summary>
        private static void MovePicture(
            DxfBlockTableRecord block,
            GeoVector3 before,
            GeoVector3 after,
            GeoTransform3 transform
        )
        {
            GeoTransform3 into = Frame(before, false);
            GeoTransform3 outOf = Frame(after, true);
            GeoTransform3 move = outOf * transform * into;
            double lift = move.Transform(new GeoPoint3(0.0, 0.0, 0.0)).Z;

            if (lift != 0.0)
            {
                move = GeoTransform3.Translation(new GeoVector3(0.0, 0.0, -lift)) * move;
            }

            int left = 0;

            foreach (DxfEntity entity in block)
            {
                try
                {
                    entity.TransformBy(move);
                }
                catch (Exception e) when (e is NotSupportedException || e is ArgumentException)
                {
                    left++;
                }
            }

            if (left > 0)
            {
                GeometryHelperLog.Debug(
                    "DxfDimension: "
                        + left.ToString(CultureInfo.InvariantCulture)
                        + " entities of the block "
                        + block.Name
                        + " could not be moved with the dimension, and were left where they stand."
                );
            }
        }

        /// <summary>The transformation from the system of a normal to the world, or from the world to it.</summary>
        internal static GeoTransform3 Frame(GeoVector3 normal, bool fromWorld)
        {
            OcsAxes(normal, out GeoVector3 u, out GeoVector3 v);
            GeoVector3 n = normal;

            return fromWorld
                ? new GeoTransform3(
                    new double[,]
                    {
                        { u.X, u.Y, u.Z, 0.0 },
                        { v.X, v.Y, v.Z, 0.0 },
                        { n.X, n.Y, n.Z, 0.0 },
                        { 0.0, 0.0, 0.0, 1.0 },
                    }
                )
                : new GeoTransform3(
                    new double[,]
                    {
                        { u.X, v.X, n.X, 0.0 },
                        { u.Y, v.Y, n.Y, 0.0 },
                        { u.Z, v.Z, n.Z, 0.0 },
                        { 0.0, 0.0, 0.0, 1.0 },
                    }
                );
        }

        /// <summary>
        /// Refuses a dimension whose drawing has no block of the name of the one that draws it, as one made in code and given
        /// none: AutoCAD has nothing to draw it with until it draws it anew, and ezdxf's audit takes such a dimension out. A copy
        /// of another drawing whose block is one AutoCAD names itself (<c>*D7</c>) brings a copy of it, as the file's adopting
        /// makes one, and needs none here; a copy of one of a drawing that names no block, as the dimensions of the constraints
        /// of AutoCAD's Parking sample name none, names none. The blocks, linetypes and text styles set as overrides while the
        /// dimension was in no drawing are written as the records of their names: in this drawing for one made in code or copied
        /// in it, refused where it has none of a name; in the drawing a copy comes from for a copy of another, whose overrides the
        /// copying takes to the records of their names here, as AutoCAD's deep clone maps them, refused where that drawing has none.
        /// </summary>
        internal override void Appending(DxfBlockTableRecord owner)
        {
            string name = DxfReader.NameOf(Own().Text(2, Own().Base) ?? string.Empty);
            DxfDatabase database = owner.File?.Database;
            DxfFile origin = Item.File.IsDetached ? Item.File.Origin : null;
            bool otherDrawing = origin != null && origin != owner.File && origin.Database != null;
            bool brought =
                otherDrawing && name.StartsWith("*", StringComparison.Ordinal) && origin.Database.BlockTable.Has(name);

            // A copy of a dimension of a drawing that names no block names none, as AutoCAD keeps the dimensions of the
            // constraints of its Parking sample in the block and in each anonymous copy of it.
            bool none = name.Length == 0 && origin != null && origin.Database != null;

            if (database == null || (!none && (name.Length == 0 || (!brought && !database.BlockTable.Has(name)))))
            {
                throw new ArgumentException(
                    "The drawing has no block "
                        + (name.Length == 0 ? "named by the dimension" : name)
                        + " to draw the dimension with: give it its DimBlock, a block of the drawing.",
                    "entity"
                );
            }

            bool r12 = !owner.File.HasMarkers;
            DxfDatabase names = otherDrawing ? origin.Database : database;

            // The overrides of a copy of another drawing are written in the forms of the record it was, which the copying takes
            // to this drawing; the others in this drawing's.
            bool form = otherDrawing ? !Item.File.HasMarkers : r12;
            var held = new List<KeyValuePair<DxfDimVariable, string>>();

            // Every held record taken to its namesake before anything is written, in the order of the variables.
            foreach (DxfDimVariable variable in DxfDimVariable.All)
            {
                if (_held == null || !_held.TryGetValue(variable, out DxfDBObject value))
                {
                    continue;
                }

                if (!owner.File.Supports(variable.Since) || (r12 && variable.R12Code == 0))
                {
                    throw new ArgumentException(
                        "A DXF of version "
                            + (owner.File.Version ?? "R12")
                            + " has no "
                            + variable.Name.ToUpperInvariant()
                            + ", which came with "
                            + variable.SinceSaid
                            + ".",
                        "entity"
                    );
                }

                string text =
                    value == null
                        ? (form ? string.Empty : "0")
                        : Namesake(names, variable, (DxfSymbolTableRecord)value, form);
                held.Add(new KeyValuePair<DxfDimVariable, string>(variable, text));
            }

            // A copy added to the drawing it came from shares its original's block: the block is no longer the copy's alone
            // (flag 32), so that moving the copy leaves the original's picture where it is.
            if (Item.File.IsDetached && origin == owner.File && (Kind & 32) != 0)
            {
                Write(g => SetFlag(g, 32, false));
            }

            foreach (KeyValuePair<DxfDimVariable, string> pair in held)
            {
                WriteOverride(pair.Key, pair.Value, form);
            }

            _held = null;
        }

        /// <summary>Gives a copy the records set on this dimension while it is in no drawing, to be taken to their namesakes when the copy is appended.</summary>
        private protected override void Copied(DxfEntity original)
        {
            if (original is DxfDimension dimension && dimension._held != null)
            {
                _held = new Dictionary<DxfDimVariable, DxfDBObject>(dimension._held);
            }
        }

        /// <summary>
        /// The handle (the name in a drawing of R12) of the record of a drawing of the same name as one held: a block, a linetype
        /// or a text style.
        /// </summary>
        /// <exception cref="ArgumentException">Thrown when the drawing has no record of that name.</exception>
        private static string Namesake(
            DxfDatabase database,
            DxfDimVariable variable,
            DxfSymbolTableRecord record,
            bool r12
        )
        {
            string name = record.Name;
            DxfSymbolTable table =
                variable.Kind == DxfDimKind.Block ? database.BlockTable
                : variable.Kind == DxfDimKind.Linetype ? (DxfSymbolTable)database.LinetypeTable
                : database.TextStyleTable;

            if (!table.Has(name))
            {
                throw new ArgumentException(
                    "The drawing has no "
                        + (
                            variable.Kind == DxfDimKind.Block ? "block"
                            : variable.Kind == DxfDimKind.Linetype ? "linetype"
                            : "text style"
                        )
                        + " named "
                        + name
                        + " for the dimension's "
                        + variable.Name
                        + ".",
                    "entity"
                );
            }

            DxfSymbolTableRecord found = table[name];
            return r12 ? found.Name : found.Handle;
        }

        #endregion

        #region Reading and writing

        /// <summary>
        /// Gets the entities the dimension is drawn with, as AutoCAD's <c>Explode</c>: those of its block
        /// (<see cref="DimBlock"/>, <c>*D7</c>) placed where the dimension draws them, as ezdxf's <c>virtual_entities()</c> places
        /// them, each a copy of its own look; moved by <see cref="DimBlockPosition"/>, and carried from the system of the
        /// dimension's <see cref="Normal"/> to the world at the height of its text where that is not the world's. The points
        /// of its block on the layer Defpoints, which mark where it measures, are left out, as AutoCAD 2021's <c>Explode</c>
        /// leaves them: a dimension whose block holds two lines, two arrows, a text and three such points explodes into five
        /// entities. The block is the picture AutoCAD drew last: a point set on the dimension since is not in it.
        /// </summary>
        /// <returns>The entities, in no file, to be added to a drawing by <see cref="DxfBlockTableRecord.AppendEntity(DxfEntity)"/>.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the drawing has no block of the name the dimension is drawn by.</exception>
        public override IReadOnlyList<DxfEntity> Explode()
        {
            DxfBlockTableRecord block = DimBlock
                ?? throw new InvalidOperationException(
                    "The drawing has no block " + PictureName + " the dimension is drawn with, to explode it into."
                );
            return PlacedCopies(block, PicturePlacing(block))
                .Where(e =>
                    !(e is DxfDBPoint && string.Equals(e.Layer, "Defpoints", StringComparison.OrdinalIgnoreCase))
                )
                .ToList()
                .AsReadOnly();
        }

        /// <summary>Whether the dimension lies in the world XY plane (<see cref="Normal"/> is (0, 0, 1) within <see cref="Tolerance.EqualVector"/>).</summary>
        internal bool HasFlatNormal => IsFlatNormal(Normal);

        private static bool IsFlatNormal(GeoVector3 normal)
        {
            double slack = Tolerance.Default.EqualVector;
            return Math.Abs(normal.X) <= slack && Math.Abs(normal.Y) <= slack && Math.Abs(normal.Z - 1.0) <= slack;
        }

        /// <summary>The transformation that places the entities of the block that draws the dimension where the dimension draws them (<see cref="Explode"/>, <see cref="GeometricExtents"/>).</summary>
        internal GeoTransform3 PicturePlacing(DxfBlockTableRecord block)
        {
            GeoVector3 normal = Normal;
            GeoPoint3 at = DimBlockPosition;
            GeoVector3 origin = block.Origin.ToVector();

            if (IsFlatNormal(normal))
            {
                return GeoTransform3.Translation(at.ToVector().Subtract(origin));
            }

            return GeoTransform3.Translation(at.ToVector())
                * Frame(normal, false)
                * GeoTransform3.Translation(origin.Negate());
        }

        /// <summary>
        /// Gets the box the dimension's picture fills where it stands, as AutoCAD 2021's <c>GeometricExtents</c> of a
        /// dimension: that of every entity of its block (<see cref="DimBlock"/>) placed as <see cref="Explode"/> places them,
        /// the points on the layer Defpoints that mark where it measures among them, which <see cref="Explode"/> leaves out. A
        /// level dimension from (0, 0, 0) to (100, 0, 0) with its line at y 20 fills (0, 0, 0) to (100, 20.18, 0): the points
        /// at its ends reach down to y 0, its extension lines up to 20.18. The words of the picture are measured as
        /// <see cref="DxfEntity.GeometricExtents"/> measures a text; one the drawing's fonts do not measure adds nothing.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the drawing has no block of the name the dimension is drawn
        /// with, or its block holds nothing with extents, as AutoCAD throws for an entity with none.</exception>
        public override GeoAabb3 GeometricExtents
        {
            get
            {
                DxfBlockTableRecord block = DimBlock
                    ?? throw new InvalidOperationException(
                        "The drawing has no block " + PictureName + " the dimension is drawn with: it has no extents."
                    );
                DxfDatabase database = (IsResident ? Item.File : Item.File.Origin)?.Database;
                int pdmode = database?.Pdmode ?? 0;
                double pdsize = database?.Pdsize ?? 0.0;
                GeoAabb3 box = GeoAabb3.Empty;

                foreach (DxfEntity part in PlacedCopies(block, PicturePlacing(block)))
                {
                    if (part is DxfDBPoint point)
                    {
                        if (point.TryExtents(pdmode, pdsize, null, out GeoAabb3 one))
                        {
                            box = box.IsEmpty ? one : box.Union(one);
                        }

                        continue;
                    }

                    try
                    {
                        GeoAabb3 one = part.GeometricExtents;
                        box = box.IsEmpty ? one : box.Union(one);
                    }
                    catch (InvalidOperationException)
                    {
                        // A part with no shape the library reads, or words no font measures, adds nothing to the box.
                    }
                }

                if (box.IsEmpty)
                {
                    throw new InvalidOperationException(
                        "The block " + block.Name + " the dimension is drawn with holds nothing with extents."
                    );
                }

                return box;
            }
        }

        [DxfType("DIMENSION")]
        internal static DxfEntity Create(DxfItem item)
        {
            // A dimension written without its 70, as AutoCAD 2021's DxfOut writes a rotated one on a named block, is rotated.
            string written = item.File.ValueOf(item, 70);
            int kind = 0;

            if (
                written != null
                && !int.TryParse(written.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out kind)
            )
            {
                return null;
            }

            switch (kind & 15)
            {
                case 0:
                    return new DxfRotatedDimension(item);
                case 1:
                    return new DxfAlignedDimension(item);
                case 2:
                    return new DxfLineAngularDimension2(item);
                case 3:
                    return new DxfDiametricDimension(item);
                case 4:
                    return new DxfRadialDimension(item);
                case 5:
                    return new DxfPoint3AngularDimension(item);
                case 6:
                    return new DxfOrdinateDimension(item);
                default:
                    return null;
            }
        }

        /// <summary>Takes the name of the block that draws the dimension out of it, and the flag that the block is its own.</summary>
        internal void DropPicture() =>
            Write(g =>
            {
                int at = g.Find(2, g.Base);

                if (at >= 0)
                {
                    g.RemoveAt(at);
                }

                SetFlag(g, 32, false);
            });

        /// <summary>The name of the block that draws the dimension (its 2); empty where it names none.</summary>
        internal string PictureName => DxfReader.NameOf(Own().Text(2, Own().Base) ?? string.Empty);

        /// <summary>The flags of group 70 of AcDbDimension: the kind in its four low bits, 32, 64 and 128.</summary>
        private protected int Kind => Own().Whole(70, Own().Base, 0);

        /// <summary>
        /// The own groups of the record, to be read: parsed once and kept while the record stands, since a dimension's every
        /// property reads them (a ROTATE of 2 000 dimensions parsed their records for 0.35 s of its 0.9 s). Every change of a
        /// record writes it anew, into bytes of its own, so that the bytes and the place in them tell. Not to be changed:
        /// <see cref="Edit"/> gives a list that is.
        /// </summary>
        private protected DxfDimGroups Own()
        {
            DxfItem item = Item;
            DxfFile.Rec record = item.File.RecordAt(item, 0);
            KeptGroups kept = _kept;

            if (kept == null || !kept.Stands(item, record))
            {
                _kept = kept = new KeptGroups(item, record);
            }

            return kept.Groups;
        }

        /// <summary>The own groups of the record, read anew, to be changed and written back.</summary>
        private protected DxfDimGroups Edit() => new DxfDimGroups(Item);

        private KeptGroups _kept;

        // The groups read of one record, and which record that was.
        private sealed class KeptGroups
        {
            private readonly DxfItem _item;
            private readonly byte[] _bytes;
            private readonly int _start;
            private readonly int _end;

            internal KeptGroups(DxfItem item, DxfFile.Rec record)
            {
                _item = item;
                _bytes = record.Bytes;
                _start = record.Start;
                _end = record.End;
                Groups = new DxfDimGroups(item, true);
            }

            internal DxfDimGroups Groups { get; }

            internal bool Stands(DxfItem item, DxfFile.Rec record) =>
                item == _item && record.Bytes == _bytes && record.Start == _start && record.End == _end;
        }

        /// <summary>Changes the own groups and writes them in one writing, where they differ.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        private protected void Write(Action<DxfDimGroups> change)
        {
            if (IsErased)
            {
                throw new InvalidOperationException(
                    "The " + Item.Type + " " + (Handle ?? string.Empty) + " is erased, and is not changed."
                );
            }

            DxfDimGroups g = Edit();
            change(g);
            g.Write(BaseOrder);
        }

        /// <summary>A point of the kind's own part in world coordinates, as the file writes it there; the origin where it gives none.</summary>
        private protected GeoPoint3 SubPoint(int code) => Own().Point(code, Own().Sub, Origin);

        /// <summary>The definition point (10), in world coordinates; the origin where the record gives none.</summary>
        private protected GeoPoint3 DefinitionPoint => Own().Point(10, Own().Base, Origin);

        /// <summary>A point of the kind's own part written in the system of the normal, in world coordinates.</summary>
        private protected GeoPoint3 SubPlanePoint(int code) => OcsToWorld(Normal, Own().Point(code, Own().Sub, Origin));

        /// <summary>Sets a point of the kind's own part, in world coordinates; nothing where it is as it was.</summary>
        private protected void SetSubPoint(int code, GeoPoint3 value)
        {
            CheckPoint(value);
            Write(g => g.SetPoint(code, value, g.Sub, SubOrder, Origin));
        }

        /// <summary>Sets a point of the kind's own part written in the system of the normal, given in world coordinates.</summary>
        private protected void SetSubPlanePoint(int code, GeoPoint3 value)
        {
            CheckPoint(value);

            if (!Same(value, SubPlanePoint(code)))
            {
                GeoPoint3 ocs = WorldToOcs(Normal, value);
                Write(g => g.SetPoint(code, ocs, g.Sub, SubOrder, Origin));
            }
        }

        /// <summary>Sets the definition point (10), in world coordinates.</summary>
        private protected void SetDefinitionPoint(GeoPoint3 value)
        {
            CheckPoint(value);
            Write(g => g.SetPoint(10, value, g.Base, BaseOrder, Origin));
        }

        /// <summary>A number of the kind's own part; the fallback where it gives none.</summary>
        private protected double SubReal(int code, double fallback) => Own().Real(code, Own().Sub, fallback);

        /// <summary>Sets a number of the kind's own part; nothing where it is the one read, to the bit.</summary>
        private protected void SetSubReal(int code, double value, double now)
        {
            Guard.Finite(value, nameof(value), "The number has to be a finite number.");

            if (!Same(value, now))
            {
                Write(g => g.Set(code, Numbers.Exact(value + 0.0), g.Sub, SubOrder));
            }
        }

        /// <summary>A whole number of the kind's own part; the fallback where it gives none.</summary>
        private protected int SubWhole(int code, int fallback) => Own().Whole(code, Own().Sub, fallback);

        /// <summary>Sets a whole number of the kind's own part; nothing where it is the one read.</summary>
        private protected void SetSubWhole(int code, int value, int now)
        {
            if (value != now)
            {
                Write(g => g.Set(code, value.ToString(CultureInfo.InvariantCulture), g.Sub, SubOrder));
            }
        }

        /// <summary>Sets an angle in radians, written in degrees in the base part or the kind's own; nothing where it reads back as the angle it is.</summary>
        private protected void SetAngle(int code, double value, double now, bool sub)
        {
            Guard.Finite(value, nameof(value), "An angle has to be a finite number.");

            if (!Same(value, now))
            {
                Write(g =>
                    g.Set(
                        code,
                        Numbers.Exact(DxfOcsTransform.Degrees(value)),
                        sub ? g.Sub : g.Base,
                        sub ? SubOrder : BaseOrder
                    )
                );
            }
        }

        /// <summary>
        /// The angle of the extension lines from the dimension line (52, in degrees), in radians: of AcDbDimension,
        /// where ezdxf writes it, else of the kind's part, where the DXF reference puts it; nought where the record gives none.
        /// </summary>
        private protected double ObliqueAngle()
        {
            DxfDimGroups g = Own();
            return g.Real(52, g.Find(52, g.Base) >= 0 ? g.Base : g.Sub, 0.0) * (Math.PI / 180.0);
        }

        /// <summary>Sets the oblique angle in radians, where the record has its 52, else in AcDbDimension.</summary>
        private protected void SetOblique(double value)
        {
            DxfDimGroups g = Own();
            bool sub = g.Marked && g.Find(52, g.Base) < 0 && g.Find(52, g.Sub) >= 0;
            SetAngle(52, value, ObliqueAngle(), sub);
        }

        /// <summary>Sets or clears a flag of group 70 of AcDbDimension.</summary>
        private protected void SetFlag(DxfDimGroups g, int flag, bool on)
        {
            int kind = g.Whole(70, g.Base, 0);
            int now = on ? kind | flag : kind & ~flag;

            if (now != kind)
            {
                g.Set(70, now.ToString(CultureInfo.InvariantCulture), g.Base, BaseOrder);
            }
        }

        /// <summary>The angle of a direction about the normal, seen in the system of the normal, in radians from 0 to two pi.</summary>
        private protected double AngleOf(GeoVector3 direction)
        {
            OcsAxes(Normal, out GeoVector3 u, out GeoVector3 v);
            double angle = Math.Atan2(direction.DotProduct(v), direction.DotProduct(u));
            return angle < 0.0 ? angle + 2.0 * Math.PI : angle;
        }

        /// <summary>
        /// The angle swept counter-clockwise about the normal from one direction to another, from 0 to two pi; that from the
        /// other to the one where a third direction, that of the arc point, does not lie within it.
        /// </summary>
        private protected double Sweep(GeoVector3 from, GeoVector3 to, GeoVector3 through)
        {
            double start = AngleOf(from);
            double sweep = AngleOf(to) - start;
            sweep = sweep < 0.0 ? sweep + 2.0 * Math.PI : sweep;
            double at = AngleOf(through) - start;
            at = at < 0.0 ? at + 2.0 * Math.PI : at;
            return at <= sweep ? sweep : 2.0 * Math.PI - sweep;
        }

        /// <summary>The kind's own points written in the system of the normal, each with whether it is of the kind's part: the text's (11) and the kind's own.</summary>
        private IEnumerable<KeyValuePair<int, bool>> OcsPoints(DxfDimGroups g)
        {
            yield return new KeyValuePair<int, bool>(11, false);

            foreach (int code in PlanePoints)
            {
                yield return new KeyValuePair<int, bool>(code, true);
            }
        }

        /// <summary>The points written in world coordinates: the definition point (10), the block's placement (12) where it stands, and the kind's own.</summary>
        private IEnumerable<KeyValuePair<int, bool>> WcsPoints(DxfDimGroups g)
        {
            yield return new KeyValuePair<int, bool>(10, false);
            yield return new KeyValuePair<int, bool>(12, g.Find(12, g.Base) < 0 && g.Marked && g.Find(12, g.Sub) >= 0);

            foreach (int code in WorldPoints)
            {
                yield return new KeyValuePair<int, bool>(code, true);
            }
        }

        private void SetWhole(int code, int value, int now)
        {
            if (value == now)
            {
                return;
            }

            Item.File.Requires(
                1015,
                "group " + code.ToString(CultureInfo.InvariantCulture) + " of a dimension",
                "R2000 (AC1015)"
            );
            Write(g => g.Set(code, value.ToString(CultureInfo.InvariantCulture), g.Base, BaseOrder));
        }

        /// <summary>The groups of a dimension made in code.</summary>
        private static IEnumerable<DxfTypedValue> Groups(
            int kind,
            GeoPoint3 definition,
            string dimensionText,
            DxfDimStyleTableRecord dimensionStyle,
            IEnumerable<DxfTypedValue> own
        )
        {
            CheckPoint(definition);

            var groups = new List<DxfTypedValue>
            {
                new DxfTypedValue(100, "AcDbDimension"),
                new DxfTypedValue(3, dimensionStyle?.Name ?? "Standard"),
                new DxfTypedValue(10, Numbers.Exact(definition.X + 0.0)),
                new DxfTypedValue(20, Numbers.Exact(definition.Y + 0.0)),
                new DxfTypedValue(30, Numbers.Exact(definition.Z + 0.0)),
                new DxfTypedValue(70, kind.ToString(CultureInfo.InvariantCulture)),
            };

            if (!string.IsNullOrEmpty(dimensionText))
            {
                groups.Add(new DxfTypedValue(1, DxfReader.InCaretForm(dimensionText)));
            }

            groups.AddRange(own);
            return groups;
        }

        /// <summary>The groups of a point of a dimension made in code.</summary>
        private protected static IEnumerable<DxfTypedValue> PointGroups(int code, GeoPoint3 point)
        {
            CheckPoint(point);
            return new[]
            {
                new DxfTypedValue(code, Numbers.Exact(point.X + 0.0)),
                new DxfTypedValue(code + 10, Numbers.Exact(point.Y + 0.0)),
                new DxfTypedValue(code + 20, Numbers.Exact(point.Z + 0.0)),
            };
        }

        private protected static void CheckPoint(GeoPoint3 value)
        {
            if (!value.IsValid)
            {
                throw new ArgumentException(
                    "A point has to be of finite numbers: " + value + " is not.",
                    nameof(value)
                );
            }
        }

        private protected static bool Same(GeoPoint3 a, GeoPoint3 b) =>
            Same(a.X, b.X) && Same(a.Y, b.Y) && Same(a.Z, b.Z);

        #endregion

        #region Overrides

        /// <summary>The value of a variable as the dimension draws with it: its override, else its style's, else AutoCAD's own.</summary>
        internal object Get(DxfDimVariable variable)
        {
            if (_held != null && _held.TryGetValue(variable, out DxfDBObject held))
            {
                return held;
            }

            StyleReading read = ReadStyle();

            if (variable.IsAlignment)
            {
                string aligned = AlignmentOf(this);
                return aligned != null ? variable.Read(aligned)
                    : read.Style != null ? read.Style.Get(variable)
                    : variable.Read(null);
            }

            if (read.Override(variable.CodeIn(!Item.File.HasMarkers), out string text))
            {
                return variable.IsReference
                    ? DxfDimStyleTableRecord.Resolve(Item.File, variable, text)
                    : variable.FromOverride(text);
            }

            DxfDimStyleTableRecord style = read.Style;

            if (style != null)
            {
                return style.Get(variable);
            }

            return variable.IsReference ? null : variable.Read(null);
        }

        /// <summary>
        /// The variables the dimension overrides of its style, each with the value of its override as <see cref="Get"/> reads
        /// it, as AutoCAD's LIST lists them under "dimension style overrides:": every one its list DSTYLE names that the library
        /// knows, the first where two name one, whether or not it is the style's own value; a block, a linetype or a text style
        /// as its record, null where the override names none. A text style of none, and any record of a handle that is no
        /// record of the kind (nor, for a linetype, an object at all) is left out, as AutoCAD 2021's LIST leaves it out: a
        /// linetype of handle 0 or of the handle of a layer is listed (as BYBLOCK), a linetype of a handle no object has is not.
        /// In the order of the variables' groups.
        /// </summary>
        internal List<KeyValuePair<DxfDimVariable, object>> OverriddenVariables()
        {
            var overridden = new List<KeyValuePair<DxfDimVariable, object>>();
            bool r12 = !Item.File.HasMarkers;
            StyleReading read = ReadStyle();

            foreach (int code in read.Codes)
            {
                DxfDimVariable variable = DxfDimVariable.OfCode(code, r12);

                if (variable != null && read.Override(code, out string text))
                {
                    object value = variable.IsReference
                        ? DxfDimStyleTableRecord.Resolve(Item.File, variable, text)
                        : variable.FromOverride(text);

                    if (variable.IsReference && value == null && !r12 && !NamesNoRecord(variable, text))
                    {
                        continue;
                    }

                    overridden.Add(new KeyValuePair<DxfDimVariable, object>(variable, value));
                }
            }

            return overridden;
        }

        /// <summary>
        /// Whether an override of a block, a linetype or a text style that reads as no record is still listed: a block of none
        /// (handle 0) and a linetype of none or of the handle of an object that is no linetype are, a text style never, and no
        /// override of a handle that names no object at all.
        /// </summary>
        private bool NamesNoRecord(DxfDimVariable variable, string text)
        {
            string handle = text?.Trim();
            bool none = string.IsNullOrEmpty(handle) || handle == "0";

            switch (variable.Kind)
            {
                case DxfDimKind.Block:
                    return none;
                case DxfDimKind.Linetype:
                    return none || (Item.File.Database != null && Item.File.Database.TryGetObject(handle, out _));
                default:
                    return false;
            }
        }

        /// <summary>
        /// Sets a variable as an override, as AutoCAD 2021's property does: written whether or not it is what the style gives
        /// (DIMASZ of 0.18 on a dimension of a style of 0.18 is an override of 0.18). A variable the dimension overrides already
        /// with the value changes nothing, whatever the file holds; another is checked before it is written. A block,
        /// linetype or text style set while the dimension is in no drawing is held as the record it is, and taken to the record
        /// of its name in the drawing it is added to.
        /// </summary>
        private void Set(DxfDimVariable variable, object value) => Set(variable, value, checkRange: true);

        private void Set(DxfDimVariable variable, object value, bool checkRange)
        {
            if (checkRange)
            {
                DxfDatabase.CheckEntityDimRange(variable, value, nameof(value));
            }

            if (variable.SameValue(value, Get(variable)) && !WritesAnew(variable))
            {
                return;
            }

            variable.Check(value, nameof(value));

            if (IsErased)
            {
                throw new InvalidOperationException(
                    "The " + Item.Type + " " + (Handle ?? string.Empty) + " is erased, and is not changed."
                );
            }

            DxfFile file = Item.File;
            bool r12 = !file.HasMarkers;
            file.Requires(variable.Since, variable.Name.ToUpperInvariant(), variable.SinceSaid);
            string text;

            if (variable.IsReference)
            {
                if (r12 && variable.R12Code == 0)
                {
                    throw new InvalidOperationException(
                        "A DXF of R12 names no " + variable.Name.ToUpperInvariant() + " of a dimension."
                    );
                }

                if (!IsResident)
                {
                    if (
                        value != null
                        && (
                            ((DxfDBObject)value).IsErased
                            || !(value is DxfSymbolTableRecord record)
                            || record.Item == null
                        )
                    )
                    {
                        throw new ArgumentException(
                            "The "
                                + variable.Name
                                + " is a record of a drawing, not erased: it is taken to the record of its name in the drawing the dimension is added to.",
                            nameof(value)
                        );
                    }

                    _held = _held ?? new Dictionary<DxfDimVariable, DxfDBObject>();
                    _held[variable] = (DxfDBObject)value;
                    return;
                }

                text =
                    value == null
                        ? (r12 ? string.Empty : "0")
                        : DxfDimStyleTableRecord.Reference(file, variable, (DxfDBObject)value, r12, nameof(value));
            }
            else
            {
                text = variable.ToOverride(value);
            }

            WriteOverride(variable, text, r12);
        }

        /// <summary>
        /// Whether setting a variable to the value the dimension reads still writes it: where the dimension does not override it
        /// yet and its file can hold it, as AutoCAD 2021's property writes the style's own value; not where a variable the file's
        /// version has not, or the dimension holds the very override.
        /// </summary>
        private bool WritesAnew(DxfDimVariable variable)
        {
            DxfFile file = Item.File;
            bool r12 = !file.HasMarkers;

            if (!file.Supports(variable.Since) || (r12 && variable.IsReference && variable.R12Code == 0))
            {
                return false;
            }

            return variable.IsReference && !IsResident ? _held == null || !_held.ContainsKey(variable)
                : variable.IsAlignment ? AlignmentOf(this) == null
                : !ReadStyle().Override(variable.CodeIn(r12), out _);
        }

        // The overrides and the style as they were last read, kept until the records of the dimension's file next change, as a
        // leader keeps its curve: each variable read the extended data, the style's name and the style table anew, 74 times for
        // one GetDimstyleData.
        private StyleReading _style;

        /// <summary>The dimension's overrides and style as its record has them now: those read last where its file has not changed since.</summary>
        private StyleReading ReadStyle()
        {
            DxfItem item = Item;
            int edits = item.File.EditCount;
            StyleReading read = Volatile.Read(ref _style);

            if (read != null && ReferenceEquals(read.Item, item) && read.Edits == edits)
            {
                return read;
            }

            // The text of each override (in the list DSTYLE of the data of ACAD) by the group it names, the first where two name one.
            var overrides = new Dictionary<int, string>();
            List<DxfTypedValue> data = AcadData();

            if (data != null && Bounds(data, out int open, out int close))
            {
                for (int i = open + 1; i + 1 < close; i += 2)
                {
                    if (
                        data[i].TypeCode == 1070
                        && int.TryParse(
                            data[i].Value.Trim(),
                            NumberStyles.Integer,
                            CultureInfo.InvariantCulture,
                            out int named
                        )
                        && !overrides.ContainsKey(named)
                    )
                    {
                        overrides.Add(named, data[i + 1].Value);
                    }
                }
            }

            // The style is read when a variable the dimension does not override first asks for it, as it was before, so that an
            // override set and read back reads no style.
            read = new StyleReading(
                item,
                edits,
                overrides,
                new Lazy<DxfDimStyleTableRecord>(() => DimensionStyle, LazyThreadSafetyMode.PublicationOnly)
            );
            Volatile.Write(ref _style, read);
            return read;
        }

        /// <summary>What <see cref="ReadStyle"/> keeps of the dimension: its overrides, its style, and the item and count of changes they were read at.</summary>
        private sealed class StyleReading
        {
            private readonly Dictionary<int, string> _overrides;
            private readonly Lazy<DxfDimStyleTableRecord> _style;

            internal StyleReading(
                DxfItem item,
                int edits,
                Dictionary<int, string> overrides,
                Lazy<DxfDimStyleTableRecord> style
            )
            {
                Item = item;
                Edits = edits;
                _overrides = overrides;
                _style = style;
            }

            internal DxfItem Item { get; }

            internal int Edits { get; }

            /// <summary>The style the dimension is drawn in, as <see cref="DimensionStyle"/> gives it.</summary>
            internal DxfDimStyleTableRecord Style => _style.Value;

            /// <summary>The text of the dimension's override of the variable of a group; false where it overrides none.</summary>
            internal bool Override(int code, out string text) => _overrides.TryGetValue(code, out text);

            /// <summary>The groups the dimension overrides, in their order.</summary>
            internal List<int> Codes
            {
                get
                {
                    var codes = new List<int>(_overrides.Keys);
                    codes.Sort();
                    return codes;
                }
            }
        }

        /// <summary>
        /// Writes an override of a variable that is no block, linetype or text style whether or not it is the style's own, as
        /// AutoCAD 2021's DIMJOGGED writes DIMJOGANG on every dimension it makes: <c>1070 50, 1040 0.7853981633974483</c>, 45 degrees in
        /// the style too. In place where the dimension has one of the variable, else last.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the value is one AutoCAD does not take.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension's file is of a version without the variable.</exception>
        internal void WriteOverride(DxfDimVariable variable, object value)
        {
            variable.Check(value, nameof(value));
            DxfFile file = Item.File;
            file.Requires(variable.Since, variable.Name.ToUpperInvariant(), variable.SinceSaid);
            WriteOverride(variable, variable.ToOverride(value), !file.HasMarkers);
        }

        /// <summary>
        /// Writes an override into the list DSTYLE of the extended data of ACAD, in place where the dimension has one of the
        /// variable, else last in the list; the list and the data of ACAD made where there are none, the rest of ACAD's data
        /// kept.
        /// </summary>
        private void WriteOverride(DxfDimVariable variable, string text, bool r12)
        {
            if (variable.IsAlignment)
            {
                WriteAlignment(this, text);
                return;
            }

            WriteListed(this, variable, text, r12);
        }

        /// <summary>
        /// Writes a variable into the list DSTYLE of the data of ACAD of a dimension, or of a dimension style, which keeps its
        /// sub-units there.
        /// </summary>
        internal static void WriteListed(DxfDBObject owner, DxfDimVariable variable, string text, bool r12)
        {
            List<DxfTypedValue> data = AcadData(owner)
                ?? new List<DxfTypedValue> { new DxfTypedValue(1001, Application) };
            int code = variable.CodeIn(r12);
            var pair = new[]
            {
                new DxfTypedValue(1070, code.ToString(CultureInfo.InvariantCulture)),
                new DxfTypedValue(variable.DataCode(r12), text),
            };

            if (!Bounds(data, out int open, out int close))
            {
                data.Add(new DxfTypedValue(1000, Overrides));
                data.Add(new DxfTypedValue(1002, "{"));
                data.AddRange(pair);
                data.Add(new DxfTypedValue(1002, "}"));
            }
            else
            {
                int at = -1;

                for (int i = open + 1; i + 1 < close && at < 0; i += 2)
                {
                    if (
                        data[i].TypeCode == 1070
                        && int.TryParse(
                            data[i].Value.Trim(),
                            NumberStyles.Integer,
                            CultureInfo.InvariantCulture,
                            out int named
                        )
                        && named == code
                    )
                    {
                        at = i;
                    }
                }

                if (at >= 0)
                {
                    data[at + 1] = pair[1];
                }
                else
                {
                    data.InsertRange(close, pair);
                }
            }

            owner.WriteXData(data, false);
        }

        /// <summary>The text of a variable in the list DSTYLE of the data of ACAD of an object; null where it has none.</summary>
        internal static string Listed(DxfDBObject owner, int code)
        {
            List<DxfTypedValue> data = AcadData(owner);

            if (data != null && Bounds(data, out int open, out int close))
            {
                for (int i = open + 1; i + 1 < close; i += 2)
                {
                    if (
                        data[i].TypeCode == 1070
                        && int.TryParse(
                            data[i].Value.Trim(),
                            NumberStyles.Integer,
                            CultureInfo.InvariantCulture,
                            out int named
                        )
                        && named == code
                    )
                    {
                        return data[i + 1].Value;
                    }
                }
            }

            return null;
        }

        /// <summary>The DIMTALN an object holds in the data of its application, the 1070 after the 1070 that names it; null for none.</summary>
        internal static string AlignmentOf(DxfDBObject owner)
        {
            IReadOnlyList<DxfTypedValue> data = owner.GetXDataForApplication(DxfDimVariable.AlignmentApplication);

            if (data != null)
            {
                for (int i = 1; i + 1 < data.Count; i++)
                {
                    if (
                        data[i].TypeCode == 1070
                        && int.TryParse(
                            data[i].Value.Trim(),
                            NumberStyles.Integer,
                            CultureInfo.InvariantCulture,
                            out int named
                        )
                        && named == DxfDimVariable.AlignmentCode
                    )
                    {
                        return data[i + 1].Value;
                    }
                }
            }

            return null;
        }

        /// <summary>Writes DIMTALN into the data of its application, as AutoCAD 2021 writes it.</summary>
        internal static void WriteAlignment(DxfDBObject owner, string text)
        {
            owner.WriteXData(
                new[]
                {
                    new DxfTypedValue(1001, DxfDimVariable.AlignmentApplication),
                    new DxfTypedValue(1070, DxfDimVariable.AlignmentCode.ToString(CultureInfo.InvariantCulture)),
                    new DxfTypedValue(1070, text),
                },
                false
            );
        }

        /// <summary>The extended data of ACAD, its 1001 first, as a list to be changed; null where the dimension has none.</summary>
        private List<DxfTypedValue> AcadData() => AcadData(this);

        private static List<DxfTypedValue> AcadData(DxfDBObject owner)
        {
            IReadOnlyList<DxfTypedValue> data = owner.GetXDataForApplication(Application);
            return data == null ? null : new List<DxfTypedValue>(data);
        }

        /// <summary>Where the list DSTYLE opens (its 1002 {) and closes (its 1002 }) in the data of ACAD; false where it has none.</summary>
        private static bool Bounds(List<DxfTypedValue> data, out int open, out int close)
        {
            open = -1;
            close = -1;

            for (int i = 1; i + 1 < data.Count; i++)
            {
                if (
                    data[i].TypeCode == 1000
                    && string.Equals(data[i].Value?.Trim(), Overrides, StringComparison.OrdinalIgnoreCase)
                    && data[i + 1].TypeCode == 1002
                    && data[i + 1].Value?.Trim() == "{"
                )
                {
                    open = i + 1;
                    break;
                }
            }

            for (int i = open + 1; open >= 0 && i < data.Count; i++)
            {
                if (data[i].TypeCode == 1002 && data[i].Value?.Trim() == "}")
                {
                    close = i;
                    return true;
                }
            }

            return false;
        }

        private static DxfDimVariable V(string name) => DxfDimVariable.Named(name);

        private static string Before(string text, string mark)
        {
            int at = text.IndexOf(mark, StringComparison.Ordinal);
            return at < 0 ? string.Empty : text.Substring(0, at);
        }

        private static string After(string text, string mark)
        {
            int at = text.IndexOf(mark, StringComparison.Ordinal);
            return at < 0 ? text : text.Substring(at + mark.Length);
        }

        private static string Joined(string prefix, string mark, string suffix)
        {
            if (prefix == null || suffix == null)
            {
                throw new ArgumentNullException(prefix == null ? "prefix" : "suffix");
            }

            return prefix.Length == 0 && suffix.Length == 0 ? string.Empty : prefix + mark + suffix;
        }

        private static int Bit(int value, int bit, bool on) => on ? value | bit : value & ~bit;

        // The low two bits of a DIMZIN: 0 leaves out nought feet and nought inches, 1 shows both, 2 shows feet and leaves out
        // inches, 3 shows inches and leaves out feet.
        private static bool Feet(int zin) => (zin & 3) == 0 || (zin & 3) == 3;

        private static bool Inches(int zin) => (zin & 3) == 0 || (zin & 3) == 2;

        private static int FeetAndInches(int zin, bool feet, bool inches) =>
            (zin & ~3) | (feet ? (inches ? 0 : 3) : (inches ? 2 : 1));

        #endregion

        #region Association

        // The application AutoCAD 2021 lists the class DIMASSOC under.
        private const string DimAssocApplication =
            "\"AcDbDimAssoc|Product Desc:     AcDim ARX App For Dimension|Company:          Autodesk, Inc.|WEB Address:      www.autodesk.com\"";

        /// <summary>
        /// Gets the DIMASSOC that ties the dimension's points to objects, as AutoCAD keeps it under ACAD_DIMASSOC in the
        /// dimension's extension dictionary; null for a dimension tied to nothing, as one AutoCAD has disassociated.
        /// </summary>
        public DxfDimAssoc DimAssoc => AssocOf(this);

        /// <summary>The DIMASSOC of a dimension or a leader; null for one tied to nothing.</summary>
        internal static DxfDimAssoc AssocOf(DxfEntity owner)
        {
            DxfDBDictionary dictionary = owner.IsErased ? null : owner.ExtensionDictionary;
            return dictionary != null && dictionary.Contains(DxfDimAssoc.Key)
                ? dictionary.GetAt(DxfDimAssoc.Key) as DxfDimAssoc
                : null;
        }

        /// <summary>
        /// Ties the dimension's points to objects, as AutoCAD 2021 ties a dimension made with DIMASSOC 2 by object snaps: a
        /// DIMASSOC under ACAD_DIMASSOC in the dimension's extension dictionary (made where it has none), owned by the dictionary,
        /// naming the dimension and each reference, and listed among the reactors of the dimension and of every object it names,
        /// of an object in a block the INSERT in the space in its stead;
        /// the class DIMASSOC listed. A dimension tied already has its DIMASSOC written anew, the same handle, an object it no
        /// longer names losing the reactor. A DIMLINEAR from the start of the line 2A to its end is tied by
        /// <c>dimension.SetDimAssoc(new[] { new DxfOsnapPointRef(0, DxfOsnapType.StartPoint, "2A", 0, 0, start, null), new DxfOsnapPointRef(1, DxfOsnapType.Endpoint, "2A", 0, 1, end, null) })</c>.
        /// The dimension's points are not moved: they are where the references say already.
        /// </summary>
        /// <param name="references">The references, one for each point tied, in any order.</param>
        /// <returns>The DIMASSOC.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the references are null.</exception>
        /// <exception cref="ArgumentException">Thrown when there are none, one is null, two tie the same point, or one names an
        /// object the drawing has not.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is in no file, is erased, or its file has no
        /// OBJECTS section (R12).</exception>
        public DxfDimAssoc SetDimAssoc(IEnumerable<DxfOsnapPointRef> references)
        {
            if (references == null)
            {
                throw new ArgumentNullException(nameof(references));
            }

            var list = new List<DxfOsnapPointRef>();

            foreach (DxfOsnapPointRef reference in references)
            {
                if (reference == null)
                {
                    throw new ArgumentException("A point reference is null.", nameof(references));
                }

                if (list.Exists(r => r.PointIndex == reference.PointIndex))
                {
                    throw new ArgumentException(
                        "Two point references tie the point "
                            + reference.PointIndex.ToString(CultureInfo.InvariantCulture)
                            + ".",
                        nameof(references)
                    );
                }

                list.Add(reference);
            }

            if (list.Count == 0)
            {
                throw new ArgumentException("A dimension is tied by one point reference at least.", nameof(references));
            }

            list.Sort((a, b) => a.PointIndex.CompareTo(b.PointIndex));
            DxfFile file = InFile("be tied to objects");
            var now = new List<string>();

            foreach (DxfOsnapPointRef reference in list)
            {
                foreach (string handle in ReferencedHandles(reference))
                {
                    if (!file.Database.TryGetObject(handle, out DxfDBObject tied) || tied.Item == null)
                    {
                        throw new ArgumentException(
                            "The drawing has no object " + handle + " to tie the dimension to.",
                            nameof(references)
                        );
                    }

                    if (!now.Exists(h => DxfDatabase.SameHandle(h, tied.Handle)))
                    {
                        now.Add(tied.Handle);
                    }
                }
            }

            return Tie(this, list);
        }

        /// <summary>
        /// Writes the DIMASSOC of a dimension or a leader with references checked already, sorted by their points, and puts
        /// it among the reactors of the objects they name.
        /// </summary>
        internal static DxfDimAssoc Tie(DxfEntity owner, List<DxfOsnapPointRef> list)
        {
            DxfFile file = owner.Item.File;
            var now = new List<string>();

            foreach (DxfOsnapPointRef reference in list)
            {
                foreach (string handle in ReactorHandles(reference))
                {
                    if (
                        file.Database.TryGetObject(handle, out DxfDBObject tied)
                        && !now.Exists(h => DxfDatabase.SameHandle(h, tied.Handle))
                    )
                    {
                        now.Add(tied.Handle);
                    }
                }
            }

            DxfDBDictionary held = owner.ExtensionDictionary;
            DxfDimAssoc kept =
                held != null && held.Contains(DxfDimAssoc.Key) ? held.GetAt(DxfDimAssoc.Key) as DxfDimAssoc : null;
            List<string> before = kept == null ? new List<string>() : TiedObjects(kept);
            List<KeyValuePair<int, string>> body = DxfDimAssoc.Body(owner.Handle, list);

            if (kept == null)
            {
                owner.CreateExtensionDictionary();
                DxfItem made = owner.ExtensionDictionary.Add(DxfDimAssoc.Key, "DIMASSOC", b =>
                {
                    foreach (KeyValuePair<int, string> group in body)
                    {
                        b.Group(group.Key, group.Value);
                    }
                });

                kept = (DxfDimAssoc)OfObject(made);
                file.SetReactor(owner.Item, kept.Handle, true);
                file.AddClass("DIMASSOC", "AcDbDimAssoc", 0, DimAssocApplication, 1);
                file.CountClass("DIMASSOC");
            }
            else
            {
                kept.Rewrite(body);
            }

            // An object in a block, or an INSERT on the way to it, is named but does not name the DIMASSOC back.
            foreach (string handle in before.Concat(DxfFile.ObjectsOf(list)))
            {
                if (!now.Exists(h => DxfDatabase.SameHandle(h, handle)))
                {
                    React(file, handle, kept.Handle, false);
                }
            }

            foreach (string handle in now)
            {
                React(file, handle, kept.Handle, true);
            }

            return kept;
        }

        /// <summary>
        /// Moves the points the DIMASSOC keeps (the places its objects were snapped at) by a transformation the dimension or
        /// leader itself was moved by after it was copied; the DIMASSOC, its handle and its reactors stay as they are. Nothing
        /// for one tied to nothing.
        /// </summary>
        internal static void TransformDimAssoc(DxfEntity owner, GeoTransform3 transform)
        {
            DxfDimAssoc assoc = AssocOf(owner);

            if (assoc == null)
            {
                return;
            }

            var moved = new List<DxfOsnapPointRef>();

            foreach (DxfOsnapPointRef reference in assoc.PointReferences)
            {
                moved.Add(reference.Transformed(transform));
            }

            assoc.Rewrite(DxfDimAssoc.Body(owner.Handle, moved));
        }

        /// <summary>
        /// Unties the dimension from the objects its points were tied to, as AutoCAD disassociates it (DIMDISASSOCIATE, or the
        /// last object it was tied to erased): the DIMASSOC taken out of the reactors of each object and of the dimension and
        /// erased, and the extension dictionary released where it is left empty, as AutoCAD leaves a dimension with none. The
        /// dimension keeps its points and its picture. Nothing for a dimension tied to nothing.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the dimension is erased.</exception>
        public void ReleaseDimAssoc()
        {
            if (IsErased)
            {
                throw new InvalidOperationException("The dimension is erased.");
            }

            DxfDimAssoc kept = DimAssoc;

            if (kept == null)
            {
                return;
            }

            InFile("be untied");
            Release(this, kept);
        }

        /// <summary>Takes the DIMASSOC of a dimension or a leader out, as <see cref="ReleaseDimAssoc"/> does.</summary>
        internal static void Release(DxfEntity owner, DxfDimAssoc kept)
        {
            DxfFile file = owner.Item.File;
            string handle = kept.Handle;

            foreach (string tied in TiedObjects(kept))
            {
                React(file, tied, handle, false);
            }

            file.SetReactor(owner.Item, handle, false);
            DxfDBDictionary dictionary = owner.ExtensionDictionary;
            dictionary.Remove(DxfDimAssoc.Key);

            if (dictionary.Count == 0)
            {
                owner.ReleaseExtensionDictionary();
            }
        }

        /// <summary>The handles of the objects a DIMASSOC names, the INSERTs on the way into blocks among them, each once.</summary>
        private static List<string> TiedObjects(DxfDimAssoc assoc)
        {
            var handles = new List<string>();

            foreach (string handle in DxfFile.ObjectsOf(assoc.PointReferences))
            {
                if (!handles.Exists(h => DxfDatabase.SameHandle(h, handle)))
                {
                    handles.Add(handle);
                }
            }

            return handles;
        }

        /// <summary>
        /// The handles of the objects that list the DIMASSOC among their reactors: of a snap into a block the INSERT in the
        /// space, not the object in the block, as AutoCAD 2021 writes it; else the object, and the viewport snapped through.
        /// </summary>
        private static IEnumerable<string> ReactorHandles(DxfOsnapPointRef reference)
        {
            for (DxfOsnapPointRef current = reference; current != null; current = current.LastPointReference)
            {
                if (current.ViewportHandle != null)
                {
                    yield return current.ViewportHandle;
                }

                if (current.ObjectHandle != null)
                {
                    yield return current.PathHandles.Count > 0 ? current.PathHandles[0] : current.ObjectHandle;
                }

                if (current.IntersectionObjectHandle != null)
                {
                    yield return current.IntersectionPathHandles.Count > 0
                        ? current.IntersectionPathHandles[0]
                        : current.IntersectionObjectHandle;
                }
            }
        }

        /// <summary>The non-null handles named by a point reference and any chained last-point reference.</summary>
        private static IEnumerable<string> ReferencedHandles(DxfOsnapPointRef reference)
        {
            for (DxfOsnapPointRef current = reference; current != null; current = current.LastPointReference)
            {
                if (current.ViewportHandle != null)
                {
                    yield return current.ViewportHandle;
                }

                if (current.ObjectHandle != null)
                {
                    yield return current.ObjectHandle;
                }

                if (current.IntersectionObjectHandle != null)
                {
                    yield return current.IntersectionObjectHandle;
                }
            }
        }

        /// <summary>Puts a DIMASSOC among the reactors of an object of the drawing, or takes it out; nothing for an object the drawing has not, or has erased.</summary>
        private static void React(DxfFile file, string objectHandle, string assoc, bool present)
        {
            if (
                !file.WasRemoved(objectHandle)
                && file.Database.TryGetObject(objectHandle, out DxfDBObject tied)
                && tied.Item != null
                && !tied.IsErased
            )
            {
                file.SetReactor(tied.Item, assoc, present);
            }
        }

        #endregion
    }
}
