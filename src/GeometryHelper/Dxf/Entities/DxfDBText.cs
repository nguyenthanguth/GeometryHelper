using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// A TEXT of a DXF file, as AutoCAD's <c>DBText</c>: one line of words at <see cref="Position"/>, <see cref="Height"/>
    /// high, turned by <see cref="Rotation"/> in the plane of its <see cref="Normal"/>, held by its point as
    /// <see cref="HorizontalMode"/> and <see cref="VerticalMode"/> say.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The text "Left base 30" at (2, 3, 0), 2.5 high, turned by 30 degrees, is <see cref="Rotation"/> 0.5236 radians,
    /// <see cref="Justify"/> <see cref="DxfAttachmentPoint.BaseLeft"/> and <see cref="IsDefaultAlignment"/>. Its points are
    /// given in world coordinates, as AutoCAD gives them, though the file writes them in the system of the normal's plane: a
    /// text on the normal (0, 0, -1) whose file says (3, 4, 5) stands at (-3, 4, -5).
    /// </para>
    /// <para>
    /// A property set writes its groups as <see cref="DxfWriter"/> writes a number, the angles in degrees as the file holds
    /// them, every other group of the record kept as it was; a property given the value it has changes nothing.
    /// <c>new DxfDBText { TextString = "B-12", Position = new GeoPoint3(10, 20, 0), Height = 3.5 }</c> makes one in code, to be
    /// added to a drawing by <see cref="DxfBlockTableRecord.AppendEntity(DxfEntity)"/>. <see cref="DxfEntity.GetGeometry"/>
    /// gives the <see cref="DxfText"/> <see cref="DxfReader"/> reads of it.
    /// </para>
    /// <para>
    /// Where the drawing's <see cref="DxfDatabase.FontSearchPath"/> finds the SHX or TrueType font of the text's style, a text justified
    /// other than left on its baseline is put where its words stand about its <see cref="AlignmentPoint"/>, as AutoCAD 2021's
    /// <c>AdjustAlignment</c> puts it (check F1a), whenever its words, second point, height, width factor, turn, justification
    /// or style are set, and when one made in code is added to the drawing: "ABC" of txt.shx 4 high centred on (100, 50, 0)
    /// stands at (94.667, 50, 0), the ink of its letters 10.667 wide; an aligned text takes the height, and a fitted one the
    /// width factor, its two points give it, "ABC" aligned on two points 30 apart 11.25 high. A first point set on a text of
    /// another justification is kept as set. A TrueType font is measured as AutoCAD 2021 measures it (check F2): the box from
    /// the start of the baseline to the last pen, the ink past it counted, "ABC" of arial.ttf so centred on (100, 50, 0) at
    /// (94.259, 50, 0). With no fonts, or a font not measured (a big font's letters, a letter a TrueType font has not, the
    /// lines of %%u, %%o and %%k of an SHX font and of %%k of a TrueType one), the text stays as it is set.
    /// </para>
    /// </remarks>
    public partial class DxfDBText : DxfEntity
    {
        // The groups of a TEXT in the order AutoCAD writes them: AcDbText twice, the second holding the vertical mode.
        private static readonly IReadOnlyList<int> Order = Array.AsReadOnly(
            new[] { 100, 39, 10, 20, 30, 40, 1, 50, 41, 51, 7, 71, 72, 11, 21, 31, 210, 220, 230, 100, 73 }
        );

        // The groups of the MTEXT an ATTRIB or ATTDEF embeds (101 on), in the order ezdxf writes them.
        private static readonly int[] EmbeddedOrder =
        {
            101,
            10,
            20,
            30,
            40,
            41,
            46,
            71,
            72,
            3,
            1,
            7,
            210,
            220,
            230,
            11,
            21,
            31,
            42,
            43,
            50,
            73,
            44,
        };

        // The codes an ATTRIB or ATTDEF holds in its second subclass, AcDbAttribute or AcDbAttributeDefinition.
        private static readonly HashSet<int> AttributeCodes = new HashSet<int> { 2, 3, 70, 73, 74, 280 };

        // AutoCAD's justification of a text, by its groups 72 and 73 (74 of an attribute).
        private static readonly int[,] Justifications =
        {
            { 10, 7, 4, 1 },
            { 11, 8, 5, 2 },
            { 12, 9, 6, 3 },
            { 13, 14, 15, 16 },
            { 21, 22, 23, 24 },
            { 17, 18, 19, 20 },
        };

        private static readonly GeoPoint3 Origin = new GeoPoint3(0.0, 0.0, 0.0);

        // The records of the contexts of an annotative TEXT, and of an ATTRIB or ATTDEF, as AutoCAD 2021 writes them (check D35).
        internal const string TextContextType = "ACDB_TEXTOBJECTCONTEXTDATA_CLASS";
        internal const string AttributeContextType = "ACDB_MTEXTATTRIBUTEOBJECTCONTEXTDATA_CLASS";

        // Whether a transformation moves the record alone, its contexts left as they are (TransformRecordOnly).
        private bool _contextsStay;

        // Whether a transformation moves the context shown alone, and the record where it is the default (MoveCopy).
        private bool _shownAlone;

        // Whether a transformation places the text as EXPLODE of an INSERT not scaled alike, or mirrored, places it (ExplodeBy).
        private bool _exploding;

        // Set while an attribute of several lines is filled from its definition: its MTEXT takes no lean and is placed again.
        private protected bool _linesMayNotLean;

        // The contexts of an annotative text and the groups of its shown one as last read, kept until the records of its file
        // next change (TextContexts).
        private Tuple<DxfItem, int, ShownContexts, ContextGroups> _contexts;

        /// <summary>
        /// Initializes a text with no words at the origin, 2.5 high, as AutoCAD's <c>new DBText()</c>, on layer 0 in the text
        /// style Standard, in no file; give it its words and place before it is drawn.
        /// </summary>
        public DxfDBText()
            : base(
                "TEXT",
                new[]
                {
                    new DxfTypedValue(100, "AcDbText"),
                    new DxfTypedValue(10, "0"),
                    new DxfTypedValue(20, "0"),
                    new DxfTypedValue(30, "0"),
                    new DxfTypedValue(40, "2.5"),
                    new DxfTypedValue(1, string.Empty),
                    new DxfTypedValue(100, "AcDbText"),
                }
            ) { }

        /// <summary>The object of a record of a file.</summary>
        private protected DxfDBText(DxfItem item)
            : base(item) { }

        /// <summary>A text made in code from its groups, as <see cref="DxfEntity"/> makes one.</summary>
        private protected DxfDBText(string dxfName, IEnumerable<DxfTypedValue> groups)
            : base(dxfName, groups) { }

        /// <summary>
        /// Gets or sets the words of the text (group 1), as AutoCAD's <c>TextString</c>: as the file writes them, its special
        /// characters such as <c>%%d</c> kept, but a letter written as its escape, <c>\U+00E9</c>, read as the letter, and a
        /// caret and the character after it as AutoCAD reads them, <c>a^Ib</c> a, a tab and b, <c>a^ b</c> a^b, <c>a^@b</c>
        /// ending at a; empty where the record gives none. Those of an ATTRIB or ATTDEF of several lines are the words of the
        /// lines of its MTEXT joined by spaces, as AutoCAD 2021 reads both whatever their group 1 holds: the definition whose MTEXT reads
        /// <c>LINE ONE\PLINE TWO\PLINE THREE</c> gives <c>LINE ONE LINE TWO LINE THREE</c>.
        /// </summary>
        /// <value>Set, one line of words; a letter the file's code page lacks is written as its escape, a caret as ^ and a space
        /// and a tab as ^I, as AutoCAD writes them, so that m^2 reads back as m^2. Set on an attribute of
        /// several lines, the words of its MTEXT, which keeps its place and look, its backslashes and braces written as the codes
        /// <c>\\</c>, <c>\{</c> and <c>\}</c>, its group 1 made to agree as <see cref="DxfAttributeReference.MTextAttribute"/>
        /// and <see cref="DxfAttributeDefinition.MTextAttributeDefinition"/> make it.</value>
        /// <exception cref="ArgumentNullException">Thrown when the words set are null.</exception>
        /// <exception cref="ArgumentException">Thrown when the words set have a line break in them.</exception>
        /// <exception cref="InvalidOperationException">Thrown for an attribute that was erased on its own.</exception>
        public string TextString
        {
            get
            {
                if (!IsAttribute)
                {
                    return DxfReader.Decode(DxfReader.Carets(GetString(1) ?? string.Empty));
                }

                // An attribute of several lines reads the words of its MTEXT (101 on), whatever its group 1 holds.
                IReadOnlyList<DxfTypedValue> own = GetOwnGroups(0);

                for (int i = 0; i < own.Count; i++)
                {
                    if (own[i].TypeCode == 101)
                    {
                        return Joined(DxfMText.OfEmbedded(own.Skip(i + 1)));
                    }
                }

                return DxfReader.Decode(DxfReader.Carets(TextValue(own, 1) ?? string.Empty));
            }
            set
            {
                if (value == null)
                {
                    throw new ArgumentNullException(nameof(value));
                }

                // The words it has, a line break read from an escape among them, change nothing.
                if (string.Equals(value, TextString, StringComparison.Ordinal))
                {
                    return;
                }

                if (value.IndexOf('\n') >= 0 || value.IndexOf('\r') >= 0)
                {
                    throw new ArgumentException(
                        "A text is one line: its words have no line break in them.",
                        nameof(value)
                    );
                }

                if (!IsAttribute || !Embedded)
                {
                    SetText(Pair(1, DxfReader.InCaretForm(value)));
                    Realign();
                    return;
                }

                // An attribute of several lines: the words of its MTEXT, and its group 1 made to agree with them.
                DxfMText words = DxfMText.OfEmbedded(EmbeddedTail());
                words.Contents = AsContents(value);
                var embedded = new List<DxfTypedValue> { DxfTypedValue.Read(101, "Embedded Object") };
                embedded.AddRange(DxfMText.OwnOf(words));
                Rewrite(Pair(1, ValueOfLines(words)), null, embedded);
            }
        }

        /// <summary>
        /// Sets the words of a text of one line (group 1) as the file writes them, carets and all; those of an attribute of
        /// several lines as <see cref="TextString"/> sets them.
        /// </summary>
        internal void SetWrittenText(string written)
        {
            if (IsAttribute && Embedded)
            {
                TextString = written;
                return;
            }

            SetText(Pair(1, written));
        }

        /// <summary>
        /// Gets the words of the text with the codes of its fields in their places, as AutoCAD's <c>getTextWithFieldCodes</c>:
        /// the code of its field (<see cref="DxfDBObject.GetField()"/>), each field it holds standing as its code in its markers,
        /// at every depth. The TEXT that reads Drawn 27/10/2026, the date a field, gives
        /// <c>Drawn %&lt;\AcVar Date \f "dd/MM/yyyy"&gt;%</c>; one with no field gives its <see cref="TextString"/>. Once the
        /// words are 1 000 000 characters long, the placeholders that follow are kept as written.
        /// </summary>
        /// <returns>The words with the codes of their fields.</returns>
        public string GetTextWithFieldCodes()
        {
            DxfField field = GetField();
            return field == null ? TextString : DxfField.WithCodes(field);
        }

        /// <summary>
        /// Makes the text's fields words, as AutoCAD's <c>ConvertFieldToText</c>: the field of its words taken out with its
        /// children, as <see cref="DxfDBObject.RemoveField()"/> takes it out, and its words (1) kept as they are, the values AutoCAD
        /// last gave the fields among them. Nothing where it has no field.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the text is erased.</exception>
        public void ConvertFieldToText() => RemoveField();

        /// <summary>
        /// Gets or sets where the text stands (groups 10, 20, 30), as AutoCAD's <c>Position</c>: in world coordinates, the file's
        /// point taken from the system of the <see cref="Normal"/>'s plane; the origin where the record gives none. An annotative
        /// text, attribute or definition stands where its context of the scale 1:1 says, else its default context, as AutoCAD
        /// 2021 reads one whatever CANNOSCALE says: the attribute ATT_DVSUP of AutoCAD's sample Mechanical - Metric, whose
        /// record says (0.678, 265.33) and whose context of 1:1 says (-6.151, 265.33), stands at (-6.151, 265.33), its
        /// elevation the record's, which no context holds (check D35).
        /// </summary>
        /// <value>Set, the point; an annotative one's written into the context it is read at, and into its record where that
        /// context is the default, whose data the record holds, as AutoCAD 2021 writes it.</value>
        /// <exception cref="ArgumentException">Thrown when a coordinate set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown for an attribute that was erased on its own.</exception>
        public GeoPoint3 Position
        {
            get
            {
                if (TextContexts(out ContextGroups shown) == null)
                {
                    return OcsToWorld(Normal, TextPoint(10) ?? Origin);
                }

                GeoPoint3 point =
                    shown.Has(ContextText.X) && shown.Has(ContextText.Y)
                        ? new GeoPoint3(0.0, 0.0, Elevation())
                        : TextPoint(10) ?? Origin;
                return OcsToWorld(
                    Normal,
                    new GeoPoint3(shown.Value(ContextText.X, point.X), shown.Value(ContextText.Y, point.Y), point.Z)
                );
            }
            set
            {
                CheckPoint(value);

                if (SamePoint(value, Position))
                {
                    return;
                }

                GeoPoint3 point = WorldToOcs(Normal, value);
                ShownContexts contexts = TextContexts();

                if (contexts == null)
                {
                    SetText(TextPointGroups(10, point));
                    Refit();
                    return;
                }

                GeoPoint3 own = TextPoint(10) ?? Origin;
                SetText(TextPointGroups(10, contexts.ShownIsDefault ? point : new GeoPoint3(own.X, own.Y, point.Z)));
                ContextText.Read(contexts.Shown).Write(ContextText.X, point.X, ContextText.Y, point.Y);
                Refit();
            }
        }

        /// <summary>
        /// Gets or sets the second point of the text (groups 11, 21, 31), as AutoCAD's <c>AlignmentPoint</c>: in world
        /// coordinates, the point a text not aligned left on its baseline is held by; the origin where the record gives none,
        /// as for such a text. An annotative one's is that of the context it is read at, as <see cref="Position"/> says, at the
        /// elevation of its record.
        /// </summary>
        /// <value>Set, the point; a text not aligned left on its baseline writes it always, the origin as 11 0 21 0 31 0, as
        /// AutoCAD 2021 wrote one centred on (0, 0) (check D30). An annotative one's written as <see cref="Position"/> writes
        /// it.</value>
        /// <exception cref="ArgumentException">Thrown when a coordinate set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown for an attribute that was erased on its own.</exception>
        public GeoPoint3 AlignmentPoint
        {
            get
            {
                if (TextContexts(out ContextGroups shown) == null)
                {
                    return OcsToWorld(Normal, TextPoint(11) ?? Origin);
                }

                GeoPoint3 point =
                    shown.Has(ContextText.AlignedX) && shown.Has(ContextText.AlignedY)
                        ? Origin
                        : TextPoint(11) ?? Origin;
                return OcsToWorld(
                    Normal,
                    new GeoPoint3(
                        shown.Value(ContextText.AlignedX, point.X),
                        shown.Value(ContextText.AlignedY, point.Y),
                        Elevation()
                    )
                );
            }
            set
            {
                CheckPoint(value);
                bool moved = !SamePoint(value, AlignmentPoint);
                ShownContexts contexts = TextContexts();

                if (
                    (contexts == null || contexts.ShownIsDefault)
                    && (moved || (!IsDefaultAlignment && TextPoint(11) == null))
                )
                {
                    SetText(AlignmentGroups(WorldToOcs(Normal, value)));
                }

                if (contexts != null && moved)
                {
                    GeoPoint3 point = WorldToOcs(Normal, value);
                    ContextText
                        .Read(contexts.Shown)
                        .Write(ContextText.AlignedX, point.X, ContextText.AlignedY, point.Y);
                }

                if (moved)
                {
                    Realign();
                }
            }
        }

        /// <summary>
        /// Gets or sets how high the text is (group 40), as AutoCAD's <c>Height</c>; 2.5 where the record gives none. An
        /// annotative one's is as high as the scale it is read at makes it (<see cref="Position"/>): its record holds the height
        /// at its default scale, so that one 3 high at the default 1:2 is 1.5 high at 1:1, as AutoCAD 2021 reads it (check D35).
        /// </summary>
        /// <value>Set, the height; an annotative one's record given the height at its default scale, 10 for 5 at 1:1 where 1:2
        /// is the default, as AutoCAD 2021 writes it.</value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the height set is not a finite number above nought.</exception>
        /// <exception cref="InvalidOperationException">Thrown for an attribute that was erased on its own.</exception>
        public double Height
        {
            get
            {
                ShownContexts contexts = TextContexts();
                return contexts == null ? TextDouble(40, 2.5) : TextDouble(40, 2.5) * contexts.HeightFactor;
            }
            set
            {
                if (!Same(value, Height))
                {
                    Guard.Positive(
                        value,
                        nameof(value),
                        "The height of a text has to be a finite number above nought."
                    );
                    ShownContexts contexts = TextContexts();
                    SetText(
                        NumberGroup(40, contexts == null ? value : value / contexts.HeightFactor, TextDouble(40, 2.5))
                    );
                    Realign();
                }
            }
        }

        /// <summary>
        /// Gets or sets how far the text is turned (group 50, in degrees), as AutoCAD's <c>Rotation</c>: in radians,
        /// counter-clockwise from the x axis of the system of its normal's plane; nought where the record gives none. An
        /// annotative one's is that of the context it is read at, as <see cref="Position"/> says.
        /// </summary>
        /// <value>Set, the angle; an annotative one's written as <see cref="Position"/> writes it.</value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the angle set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown for an attribute that was erased on its own.</exception>
        public double Rotation
        {
            get
            {
                bool held = TextContexts(out ContextGroups shown) != null && shown.Has(ContextText.Degrees);
                return (held ? shown.Value(ContextText.Degrees, 0.0) : TextDegrees()) * (Math.PI / 180.0);
            }
            set
            {
                Guard.Finite(value, nameof(value), "An angle has to be a finite number.");

                if (!Same(value, Rotation))
                {
                    ShownContexts contexts = TextContexts();

                    if (contexts == null || contexts.ShownIsDefault)
                    {
                        SetText(Pair(50, Numbers.Exact(DxfOcsTransform.Degrees(value))));
                    }

                    if (contexts != null)
                    {
                        ContextText.Read(contexts.Shown).Write(ContextText.Degrees, DxfOcsTransform.Degrees(value));
                    }

                    Realign();
                }
            }
        }

        /// <summary>Gets or sets how wide the letters are against their height (group 41), as AutoCAD's <c>WidthFactor</c>; 1 where the record gives none.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the factor set is not a finite number above nought.</exception>
        /// <exception cref="InvalidOperationException">Thrown for an attribute that was erased on its own.</exception>
        public double WidthFactor
        {
            get => TextDouble(41, 1.0);
            set
            {
                if (!Same(value, WidthFactor))
                {
                    Guard.Positive(value, nameof(value), "A width factor has to be a finite number above nought.");
                    SetText(NumberGroup(41, value, WidthFactor));
                    Realign();
                }
            }
        }

        /// <summary>
        /// Gets or sets how far the letters lean (group 51, in degrees), as AutoCAD's <c>Oblique</c>: in radians, clockwise
        /// from upright; nought where the record gives none.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the angle set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown for an attribute that was erased on its own.</exception>
        public double Oblique
        {
            get => TextDouble(51, 0.0) * (Math.PI / 180.0);
            set
            {
                Guard.Finite(value, nameof(value), "An angle has to be a finite number.");

                if (!Same(value, Oblique))
                {
                    SetText(Pair(51, Numbers.Exact(DxfOcsTransform.Degrees(value))));
                }
            }
        }

        /// <summary>
        /// Gets or sets how the text stands across its point (group 72), as AutoCAD's <c>HorizontalMode</c>;
        /// <see cref="DxfTextHorizontalMode.TextLeft"/> where the record gives none. An annotative one's is that of the context
        /// it is read at (<see cref="Position"/>), its 70, where it holds one: AutoCAD 2021 read an attribute whose record is
        /// aligned left, and whose context of 1:1 says 2, as aligned right (check D35b).
        /// </summary>
        /// <value>Set, the mode; a text made other than left on its baseline is given the origin as its second point where it
        /// has none, as <see cref="Justify"/> says. An annotative one's written into the context it is read at, and into its
        /// record where that context is the default, as AutoCAD 2021 writes it.</value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the mode set is not one of AutoCAD's.</exception>
        /// <exception cref="InvalidOperationException">Thrown for an attribute that was erased on its own.</exception>
        public DxfTextHorizontalMode HorizontalMode
        {
            get => (DxfTextHorizontalMode)Horizontal();
            set
            {
                if (value == HorizontalMode)
                {
                    return;
                }

                if (value < DxfTextHorizontalMode.TextLeft || value > DxfTextHorizontalMode.TextFit)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        "A horizontal mode is one of AutoCAD's, 0 to 5."
                    );
                }

                ShownContexts contexts = TextContexts(out ContextGroups shown);

                if (contexts == null || contexts.ShownIsDefault)
                {
                    SetText(
                        Join(WholeGroup(72, (int)value, TextInt(72, 0)), Aligned((int)value, TextInt(VerticalCode, 0)))
                    );
                }

                shown?.Write(ContextText.Horizontal, (int)value);
                Realign();
            }
        }

        /// <summary>
        /// Gets or sets how the text stands up and down from its point (group 73 of a TEXT, 74 of an ATTRIB or ATTDEF), as
        /// AutoCAD's <c>VerticalMode</c>; <see cref="DxfTextVerticalMode.TextBase"/> where the record gives none.
        /// </summary>
        /// <value>Set, the mode; a text made other than left on its baseline is given the origin as its second point where it
        /// has none, as <see cref="Justify"/> says.</value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the mode set is not one of AutoCAD's.</exception>
        /// <exception cref="InvalidOperationException">Thrown for an attribute that was erased on its own.</exception>
        public DxfTextVerticalMode VerticalMode
        {
            get => (DxfTextVerticalMode)TextInt(VerticalCode, 0);
            set
            {
                if (value == VerticalMode)
                {
                    return;
                }

                if (value < DxfTextVerticalMode.TextBase || value > DxfTextVerticalMode.TextTop)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        "A vertical mode is one of AutoCAD's, 0 to 3."
                    );
                }

                SetText(
                    Join(WholeGroup(VerticalCode, (int)value, (int)VerticalMode), Aligned(TextInt(72, 0), (int)value))
                );
                Realign();
            }
        }

        /// <summary>
        /// Gets or sets the justification of the text, as AutoCAD's <c>Justify</c>: its <see cref="HorizontalMode"/> and
        /// <see cref="VerticalMode"/> taken together, a text centred on its middle <see cref="DxfAttachmentPoint.MiddleCenter"/>;
        /// <see cref="DxfAttachmentPoint.BaseLeft"/> where the record gives neither.
        /// </summary>
        /// <value>Set, the modes; a text made other than left on its baseline whose record has no <see cref="AlignmentPoint"/>
        /// is given the origin as one, written 11 0 21 0 31 0, as AutoCAD 2021 wrote the TEXT at (500, 500) it made centred on
        /// its middle (check D30). <see cref="HorizontalMode"/> and <see cref="VerticalMode"/> set write it so too.</value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the justification set is not one a text has, 1 to 24.</exception>
        /// <exception cref="InvalidOperationException">Thrown for an attribute that was erased on its own.</exception>
        public DxfAttachmentPoint Justify
        {
            get
            {
                int horizontal = Horizontal();
                int vertical = TextInt(VerticalCode, 0);
                return horizontal >= 0 && horizontal <= 5 && vertical >= 0 && vertical <= 3
                    ? (DxfAttachmentPoint)Justifications[horizontal, vertical]
                    : DxfAttachmentPoint.BaseLeft;
            }
            set
            {
                // The justification it reads as changes nothing, a pair of modes AutoCAD has none for among them.
                if (value == Justify)
                {
                    return;
                }

                for (int horizontal = 0; horizontal <= 5; horizontal++)
                {
                    for (int vertical = 0; vertical <= 3; vertical++)
                    {
                        if (Justifications[horizontal, vertical] == (int)value)
                        {
                            // An annotative one's horizontal mode goes into the context it is read at, and into its record
                            // where that is the default, as HorizontalMode writes it.
                            ShownContexts contexts = TextContexts(out ContextGroups shown);
                            bool record = contexts == null || contexts.ShownIsDefault;
                            SetText(
                                Join(
                                    record
                                        ? WholeGroup(72, horizontal, TextInt(72, 0))
                                        : new KeyValuePair<int, string>[0],
                                    WholeGroup(VerticalCode, vertical, TextInt(VerticalCode, 0)),
                                    Aligned(horizontal, vertical)
                                )
                            );
                            shown?.Write(ContextText.Horizontal, horizontal);
                            Realign();
                            return;
                        }
                    }
                }

                throw new ArgumentOutOfRangeException(
                    nameof(value),
                    value,
                    "A text is justified by one of AutoCAD's points, 1 to 24."
                );
            }
        }

        /// <summary>Gets whether the text is aligned left on its baseline, its modes both nought, as AutoCAD's <c>IsDefaultAlignment</c>.</summary>
        public bool IsDefaultAlignment => Horizontal() == 0 && TextInt(VerticalCode, 0) == 0;

        /// <summary>Whether the record itself is aligned left on its baseline, its own modes (72 and the vertical) both nought, whatever a context says.</summary>
        private protected bool OwnDefaultAlignment => TextInt(72, 0) == 0 && TextInt(VerticalCode, 0) == 0;

        /// <summary>The horizontal mode the text is read with: that of the context it is shown at where it holds one (70), else its record's (72).</summary>
        private int Horizontal() =>
            TextContexts(out ContextGroups shown) != null && shown.Has(ContextText.Horizontal)
                ? (int)shown.Value(ContextText.Horizontal, 0.0)
                : TextInt(72, 0);

        /// <summary>Gets or sets whether the text is written backwards (flag 2 of group 71), as AutoCAD's <c>IsMirroredInX</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown for an attribute that was erased on its own.</exception>
        public bool IsMirroredInX
        {
            get => (TextInt(71, 0) & 2) != 0;
            set
            {
                SetText(WholeGroup(71, value ? TextInt(71, 0) | 2 : TextInt(71, 0) & ~2, TextInt(71, 0)));

                // An aligned or fitted text written backwards is turned half round, so that a DWG written keeps the angle too.
                if (IsResident)
                {
                    TurnAlongPoints();
                }
            }
        }

        /// <summary>Gets or sets whether the text is written upside down (flag 4 of group 71), as AutoCAD's <c>IsMirroredInY</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown for an attribute that was erased on its own.</exception>
        public bool IsMirroredInY
        {
            get => (TextInt(71, 0) & 4) != 0;
            set => SetText(WholeGroup(71, value ? TextInt(71, 0) | 4 : TextInt(71, 0) & ~4, TextInt(71, 0)));
        }

        /// <summary>
        /// Gets or sets the name of the text style of the text (group 7), as AutoCAD's <c>TextStyleName</c>: as the style table
        /// names it, its escapes read as letters; <c>Standard</c> where the record gives none.
        /// </summary>
        /// <value>Set, the name of a style of the drawing's text style table, letters of either case the same, written as the
        /// table names it; any name for a text in no drawing, which <see cref="DxfBlockTableRecord.AppendEntity"/> checks. The
        /// style the text has changes nothing.</value>
        /// <exception cref="ArgumentNullException">Thrown when the name set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the name is one AutoCAD does not take, or the drawing has no text style
        /// of it.</exception>
        /// <exception cref="InvalidOperationException">Thrown for an attribute that was erased on its own.</exception>
        public string TextStyleName
        {
            get
            {
                string name = DxfReader.NameOf(TextValue(7) ?? string.Empty);
                return name.Length == 0 ? "Standard" : name;
            }
            set
            {
                if (value == null)
                {
                    throw new ArgumentNullException(nameof(value));
                }

                if (!string.Equals(value, TextStyleName, StringComparison.OrdinalIgnoreCase))
                {
                    SetText(Pair(7, TextStyleToWrite(value, nameof(value))));
                    Realign();
                }
            }
        }

        /// <summary>
        /// Gets or sets the text style of the text, as AutoCAD's <c>TextStyleId</c> gives its id: the record of
        /// <see cref="TextStyleName"/> in the text style table of the text's drawing; null where it has none of that name, or the
        /// text is in no drawing and was made in code. <c>text.TextStyle = db.TextStyleTable["GH_TXT"]</c> writes 7 GH_TXT.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when the style set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the style set is erased, in no drawing, or of another drawing than the
        /// text's.</exception>
        /// <exception cref="InvalidOperationException">Thrown for an attribute that was erased on its own.</exception>
        public DxfTextStyleTableRecord TextStyle
        {
            get => TextStyleNamed(TextStyleName);
            set => TextStyleName = TextStyleOf(value, nameof(value));
        }

        /// <summary>
        /// Gets or sets the normal of the plane the text stands in (groups 210, 220, 230), as AutoCAD's <c>Normal</c>; of unit
        /// length, (0, 0, 1) where the record gives none.
        /// </summary>
        /// <value>Set, a direction of some length, written made of unit length, alone: the text's two points, its turn and every
        /// context of an annotative one keep their coordinates in the system of the plane, which is the new one's, as AutoCAD
        /// 2021 writes them, so the text turns with the plane. A TEXT at (11, 12, 0) turned 0.3, given the normal (0, 0.6,
        /// 0.8), stands at (-11, -9.6, 7.2), still turned 0.3; an ATTDEF or an ATTRIB the same (check D35d).</value>
        /// <exception cref="ArgumentException">Thrown when the direction set has no length or is not finite.</exception>
        /// <exception cref="InvalidOperationException">Thrown for an attribute that was erased on its own.</exception>
        public GeoVector3 Normal
        {
            get => TextNormal();
            set
            {
                GeoVector3 unit = UnitNormal(value, nameof(value));
                GeoVector3 now = Normal;

                if (Same(unit.X, now.X) && Same(unit.Y, now.Y) && Same(unit.Z, now.Z))
                {
                    return;
                }

                SetText(TextNormalGroups(unit));
            }
        }

        // A normal given, made of unit length.
        private static GeoVector3 UnitNormal(GeoVector3 value, string parameter)
        {
            double length = value.Length;

            if (!value.IsValid || !(length > 0.0) || double.IsInfinity(length))
            {
                throw new ArgumentException(
                    "A normal has to be a direction of finite numbers and some length: " + value + " is not.",
                    parameter
                );
            }

            return Math.Abs(length - 1.0) <= 1E-12 ? value : value.Divide(length);
        }

        /// <summary>
        /// Gives the text its normal, turn, lean, writing flags and both points at once, its words measured once: the values
        /// it has after setting <see cref="Normal"/>, <see cref="Oblique"/>, <see cref="IsMirroredInX"/>,
        /// <see cref="IsMirroredInY"/>, <see cref="Rotation"/>, <see cref="Position"/> and <see cref="AlignmentPoint"/> one by
        /// one in that order, to the bit, each of which measures the words again where the text is held by a second point.
        /// </summary>
        /// <param name="normal">The normal of the text's plane, as <see cref="Normal"/> takes it.</param>
        /// <param name="rotation">How far the text is turned, in radians, as <see cref="Rotation"/> takes it.</param>
        /// <param name="oblique">How far its letters lean, in radians, as <see cref="Oblique"/> takes it.</param>
        /// <param name="mirroredInX">Whether the text is written backwards.</param>
        /// <param name="mirroredInY">Whether the text is written upside down.</param>
        /// <param name="position">Where the text stands, as <see cref="Position"/> takes it; one held by a second point that
        /// moves stands where its words measured from that point say.</param>
        /// <param name="alignmentPoint">The second point, as <see cref="AlignmentPoint"/> takes it; null leaves it as it is.</param>
        /// <exception cref="ArgumentException">Thrown when the normal has no length, or a coordinate is not a finite number.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when an angle is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown for an attribute that was erased on its own.</exception>
        public void SetPlacement(
            GeoVector3 normal,
            double rotation,
            double oblique,
            bool mirroredInX,
            bool mirroredInY,
            GeoPoint3 position,
            GeoPoint3? alignmentPoint
        )
        {
            GeoVector3 unit = UnitNormal(normal, nameof(normal));
            Guard.Finite(rotation, nameof(rotation), "An angle has to be a finite number.");
            Guard.Finite(oblique, nameof(oblique), "An angle has to be a finite number.");
            CheckPoint(position);

            if (alignmentPoint is GeoPoint3 given)
            {
                CheckPoint(given);
            }

            int horizontal = TextInt(72, 0);
            bool held = horizontal != 0 || TextInt(VerticalCode, 0) != 0;

            // Written one by one: an annotative text's contexts, the lines of an MTEXT of its own, a height or width factor
            // fitted between the two points, a tilted plane, whose coordinates do not come back to the bit, and a held text
            // whose second point stays, which is measured once at most.
            if (
                TextContexts() != null
                || (IsAttribute && Embedded)
                || horizontal == 3
                || horizontal == 5
                || unit.X != 0.0
                || unit.Y != 0.0
                || (held && !Moves(unit, alignmentPoint))
            )
            {
                Normal = unit;
                Oblique = oblique;
                IsMirroredInX = mirroredInX;
                IsMirroredInY = mirroredInY;
                Rotation = rotation;
                Position = position;

                if (alignmentPoint is GeoPoint3 aligned)
                {
                    AlignmentPoint = aligned;
                }

                return;
            }

            // In one writing of the record, each group as the property writes it, then the words measured once.
            var groups = new List<KeyValuePair<int, string>>();
            GeoVector3 now = Normal;

            if (!Same(unit.X, now.X) || !Same(unit.Y, now.Y) || !Same(unit.Z, now.Z))
            {
                groups.AddRange(TextNormalGroups(unit));
            }

            if (!Same(oblique, Oblique))
            {
                groups.AddRange(Pair(51, Numbers.Exact(DxfOcsTransform.Degrees(oblique))));
            }

            int flags = TextInt(71, 0);
            int written = (flags & ~6) | (mirroredInX ? 2 : 0) | (mirroredInY ? 4 : 0);
            groups.AddRange(WholeGroup(71, written, flags));

            if (!Same(rotation, Rotation))
            {
                groups.AddRange(Pair(50, Numbers.Exact(DxfOcsTransform.Degrees(rotation))));
            }

            if (!SamePoint(position, OcsToWorld(unit, TextPoint(10) ?? Origin)))
            {
                groups.AddRange(TextPointGroups(10, WorldToOcs(unit, position)));
            }

            if (Moves(unit, alignmentPoint))
            {
                groups.AddRange(AlignmentGroups(WorldToOcs(unit, alignmentPoint.Value)));
            }
            else if (alignmentPoint is GeoPoint3 kept && !IsDefaultAlignment && TextPoint(11) == null)
            {
                groups.AddRange(AlignmentGroups(WorldToOcs(unit, kept)));
            }

            SetText(groups.ToArray());

            // A text aligned left on its baseline stands where it is told: there is nothing to measure it for.
            if (held)
            {
                Realign();
            }
        }

        // Whether a second point given is another than the one the text has, in the plane of a normal.
        private bool Moves(GeoVector3 unit, GeoPoint3? alignmentPoint) =>
            alignmentPoint is GeoPoint3 value && !SamePoint(value, OcsToWorld(unit, TextPoint(11) ?? Origin));

        /// <summary>
        /// Gets or sets how far the text stands up along its <see cref="Normal"/> (group 39), as AutoCAD's <c>Thickness</c>;
        /// nought where the record gives none.
        /// </summary>
        /// <value>Set, a finite number; nought takes the group out.</value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the thickness set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown for an attribute that was erased on its own.</exception>
        public double Thickness
        {
            get => GetThickness();
            set
            {
                if (!IsAttribute)
                {
                    SetThickness(value);
                    return;
                }

                Guard.Finite(value, nameof(value), "A thickness has to be a finite number.");

                if (!Same(value, Thickness))
                {
                    SetText(Pair(39, value == 0.0 ? null : Numbers.Exact(value + 0.0)));
                }
            }
        }

        /// <summary>
        /// Moves, turns, scales or mirrors the text, as AutoCAD's <c>TransformBy</c> does, and as ezdxf's <c>transform()</c>
        /// carries a text: its points carried through the system of its plane, its rotation turned, its height and width factor
        /// stretched as its upright and its baseline are, its lean changed where the plane is scaled unlike along its two axes,
        /// its thickness and normal carried. Turned in its own plane it is written as AutoCAD 2021's ROTATE writes it: its angle
        /// from nought to a whole turn, "ABC" turned by -30 degrees written 330; its width and height as they were where it is
        /// not scaled; its normal left out where it is the drawing's own. The record is written once. An annotative one's
        /// contexts are carried with it, each its point, its angle and, for a text not aligned left on its baseline, its second
        /// point, as AutoCAD 2021 carries them: the context of 1:2 of ATT_DVSUP of its sample, at (-100, 265.33), went to (-90, 270.33) with the INSERT moved
        /// by (10, 5) (check D35).
        /// </summary>
        /// <param name="transform">The transformation.</param>
        /// <exception cref="ArgumentNullException">Thrown when the transformation is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the transformation flattens the plane of the text, or shears an attribute
        /// of several lines, whose MTEXT cannot lean.</exception>
        /// <exception cref="InvalidOperationException">Thrown for an attribute that was erased on its own.</exception>
        private protected override void TransformEntity(GeoTransform3 transform)
        {
            if (transform == null)
            {
                throw new ArgumentNullException(nameof(transform));
            }

            // The identity leaves the text as it is: no angle is taken through degrees and back.
            if (DxfOcsTransform.IsIdentity(transform))
            {
                return;
            }

            // Exploded out of an INSERT not scaled alike, the text is shaped and placed as AutoCAD's EXPLODE shapes it; one that
            // has contexts, or lines of MTEXT of its own, is moved as any other.
            if (
                _exploding
                && !DxfOcsTransform.IsUniform3D(transform)
                && !(IsAttribute && Embedded)
                && TextContexts() == null
            )
            {
                SetText(ExplodedGroups(transform));
                return;
            }

            // A mirror keeps the words readable, as AutoCAD 2021's TransformBy keeps them, where the drawing's fonts measure them:
            // the text is turned over in its own plane first, so that what is mirrored is a turn and a move (TurnedOver).
            GeoTransform3 given = transform;
            GeoPoint3? first = null;
            GeoTransform3 turned = transform.GetDeterminant() < 0.0 ? TurnedOver(transform, out first) : null;

            // An attribute of several lines exploded out of a mirrored INSERT is turned over in its own plane about its point,
            // across the upright of its words or across their baseline, and its attachment with it, as AutoCAD 2021's EXPLODE
            // keeps it readable: one held by its top left is then held by its top right, or by its bottom left.
            bool several = _exploding && IsAttribute && Embedded && TextContexts() == null;
            bool? upright = null;

            bool upsideDown = false;

            if (several && transform.GetDeterminant() < 0.0)
            {
                GeoVector3 along = Baseline();

                // One scaled unevenly besides is turned across its baseline and then written upside down (flag 4 of group
                // 71), its attachment kept, as AutoCAD 2021 writes one (measured out of an INSERT scaled (2, 2, 0.5)).
                upsideDown = !DxfOcsTransform.IsUniform3D(transform);
                bool across = !upsideDown && DxfOcsTransform.AcrossUpright(along, Normal, transform);
                upright = upsideDown ? (bool?)null : across;

                // About the point the words are held by, which the attachment turns over about: a box of words held by its
                // top left stays where it was when it is named by its bottom left.
                turned = GeoTransform3.Mirror(
                    new GeoPlane3(EmbeddedPoint() ?? Position, across ? along : Normal.CrossProduct(along))
                );
            }

            if (turned != null)
            {
                transform = transform.Multiply(turned);
            }

            KeyValuePair<int, string>[] groups = TransformGroups(transform);
            List<DxfTypedValue> embedded = IsAttribute ? EmbeddedMoved(transform) : null;

            // The contexts are worked out from the record as it is, and written after it, each turned over as the mirror turns it
            // (ContextsMoved); an attribute's of several lines with the MTEXT each holds, as AutoCAD 2021 carries them (check D35b).
            List<KeyValuePair<ContextGroups, double[]>> contexts = _contextsStay ? null : ContextsMoved(given, true);
            List<KeyValuePair<ContextGroups, double[]>> lines =
                _contextsStay || embedded == null || !Embedded
                    ? null
                    : MTextContext.Moved(TextContexts()?.All, true, transform, Normal);

            // A copy GetTransformedCopy moves has the context it is shown at moved alone, and the placing of its record only where
            // that is the default: its height, width factor and lean, which the record holds for every context, are moved
            // whichever it is, as AutoCAD 2021 moved its copy (check D35c).
            ShownContexts shown = _shownAlone ? TextContexts() : null;
            bool unplaced = shown != null && !shown.ShownIsDefault;

            if (shown != null)
            {
                contexts = contexts?.FindAll(c => ReferenceEquals(c.Key.Item, shown.Shown));
                lines = lines?.FindAll(c => ReferenceEquals(c.Key.Item, shown.Shown));
            }

            if (unplaced)
            {
                groups = Array.FindAll(groups, g =>
                    g.Key != 10
                    && g.Key != 20
                    && g.Key != 30
                    && g.Key != 11
                    && g.Key != 21
                    && g.Key != 31
                    && g.Key != 50
                );
            }

            if (several && embedded != null)
            {
                groups = Join(groups, Attach(embedded, upright));
            }

            if (embedded != null)
            {
                Rewrite(groups, null, unplaced ? null : embedded);
            }
            else
            {
                SetText(groups);
            }

            // A text held by its middle, turned across its upright, is given the first point TurnedOver names; an attribute
            // definition of model or paper space has it worked out about its second point, by its tag.
            if (first.HasValue)
            {
                if (this is DxfAttributeDefinition { PlacedInSpace: true })
                {
                    Realign(true);
                }
                else
                {
                    SetText(TextPointGroups(10, WorldToOcs(Normal, first.Value)));
                }
            }

            if (upsideDown || upright.HasValue)
            {
                TurnFirstPoint(upright);
            }

            if (upsideDown)
            {
                IsMirroredInY = !IsMirroredInY;
            }

            if (_exploding && turned != null && !several && TextContexts() == null)
            {
                ExplodedByUnscaledWords(given);
            }

            WriteContexts(contexts);
            WriteMoved(lines);
        }

        // The attachment of the MTEXT of an attribute of several lines, turned over with it (left for right, or top for
        // bottom), and the justification (72 and 74) that says it, which AutoCAD 2021 writes of one it explodes.
        private KeyValuePair<int, string>[] Attach(List<DxfTypedValue> embedded, bool? upright)
        {
            int at = embedded.FindIndex(g => g.TypeCode == 71);

            if (at < 0 || !int.TryParse(embedded[at].Value, out int attachment) || attachment < 1 || attachment > 9)
            {
                return new KeyValuePair<int, string>[0];
            }

            int row = (attachment - 1) / 3;
            int column = (attachment - 1) % 3;
            column = upright == true ? 2 - column : column;
            row = upright == false ? 2 - row : row;
            embedded[at] = DxfTypedValue.Read(71, ((row * 3) + column + 1).ToString(CultureInfo.InvariantCulture));
            return Join(
                WholeGroup(72, column, TextInt(72, 0)),
                WholeGroup(VerticalCode, 3 - row, TextInt(VerticalCode, 0))
            );
        }

        /// <summary>
        /// Moves a copy just made as AutoCAD 2021's <c>GetTransformedCopy</c> moves a text, attribute or definition: an annotative
        /// one's context it is shown at alone, its record's placing where that is the default (check D35c).
        /// </summary>
        private protected override void MoveCopy(GeoTransform3 transform)
        {
            _shownAlone = true;

            try
            {
                TransformBy(transform);
            }
            finally
            {
                _shownAlone = false;
            }
        }

        /// <summary>
        /// Gives a copy that carries contexts, added to a drawing that holds no list of scales, the placing it is read at, as
        /// AutoCAD 2021's copy reads (check D35b): its horizontal mode, point, second point, angle and height, its contexts left
        /// behind.
        /// </summary>
        private protected override void LeaveContexts()
        {
            if (TextContexts() == null)
            {
                base.LeaveContexts();
                return;
            }

            DxfTextHorizontalMode mode = HorizontalMode;
            GeoPoint3 position = Position;
            GeoPoint3 alignment = AlignmentPoint;
            double rotation = Rotation;
            double height = Height;
            base.LeaveContexts();
            _contexts = null;
            HorizontalMode = mode;
            Position = position;
            AlignmentPoint = alignment;
            Rotation = rotation;
            Height = height;
        }

        [DxfType("TEXT")]
        internal static DxfEntity Create(DxfItem item) => new DxfDBText(item);

        /// <summary>
        /// The groups a transformation gives the text, for its INSERT to write with those of its other attributes at once; none
        /// for the identity; null where one of them would land in the wrong part of the record, which <see cref="DxfEntity.TransformBy(GeoTransform3)"/>
        /// then writes alone.
        /// </summary>
        internal KeyValuePair<int, string>[] CarriedGroups(GeoTransform3 transform)
        {
            if (DxfOcsTransform.IsIdentity(transform))
            {
                return new KeyValuePair<int, string>[0];
            }

            KeyValuePair<int, string>[] groups = TransformGroups(transform);
            return IsAttribute && (Embedded || Misplaced(groups)) ? null : groups;
        }

        /// <summary>
        /// Carries the contexts of an annotative attribute whose record its INSERT writes with those of its other attributes, by
        /// <see cref="CarriedGroups"/>: worked out from the record as it is, before that writing, and written into their own
        /// records at once.
        /// </summary>
        internal void CarryContexts(GeoTransform3 transform)
        {
            if (!DxfOcsTransform.IsIdentity(transform))
            {
                WriteContexts(ContextsMoved(transform, false));
            }
        }

        /// <summary>
        /// Refuses a text style the file of the block has not, unless the entity is a copy of another drawing that has it, which
        /// is copied with it; and leaves out the embedded MTEXT (101) of an attribute added to
        /// a drawing older than R2000 (AC1015), which has no such object, its text's part keeping the words of its group 1.
        /// </summary>
        internal override void NameStyleWhereStandardIsGone()
        {
            if (CurrentStyleInPlaceOfStandard(TextValue(7)) is string current)
            {
                SetText(Pair(7, current));
            }
        }

        internal override void Appending(DxfBlockTableRecord owner)
        {
            if (owner.File != null && !owner.File.Supports(1015))
            {
                DropEmbedded();
            }

            CheckTextStyle(owner.File, Item.File.Origin, TextValue(7), "entity");
        }

        /// <summary>The text style the record names (group 7), as the file writes it; null where it names none.</summary>
        internal string WrittenTextStyle => TextValue(7);

        /// <inheritdoc/>
        private protected override IReadOnlyList<int> GroupOrder => Order;

        /// <summary>Whether the record is an ATTRIB or ATTDEF, whose own groups after the text's are those of the attribute.</summary>
        private protected virtual bool IsAttribute => false;

        /// <summary>The code of the vertical mode: 73 on a TEXT, 74 on an ATTRIB or ATTDEF, where 73 is the field length.</summary>
        private protected virtual int VerticalCode => 73;

        /// <summary>
        /// The text of the first group of a code in the part of the record a text's groups are in: the type's own part of a TEXT;
        /// of an ATTRIB or ATTDEF, its AcDbText part for a text's code and the part after it for an attribute's (2, 3, 70, 73,
        /// 74 and 280), as ezdxf reads them; the whole record in a file of R12. Null where it has none.
        /// </summary>
        private protected string TextValue(int code) =>
            IsAttribute ? TextValue(GetOwnGroups(0), code) : GetString(code);

        /// <summary>The text of the first group of a code in the part of the own groups of an ATTRIB or ATTDEF it belongs to, as <see cref="TextValue(int)"/> reads it.</summary>
        private static string TextValue(IReadOnlyList<DxfTypedValue> own, int code)
        {
            bool later = AttributeCodes.Contains(code);
            int segment = -1;

            foreach (DxfTypedValue group in own)
            {
                // An embedded MTEXT (101) repeats the groups of a text: they are its own.
                if (group.TypeCode == 101)
                {
                    break;
                }

                if (group.TypeCode == 100)
                {
                    segment++;
                    continue;
                }

                if (segment >= 0 && (later ? segment == 0 : segment > 0))
                {
                    continue;
                }

                if (group.TypeCode == code)
                {
                    return group.Value;
                }
            }

            return null;
        }

        /// <summary>The number of a group of the text's part, as the reader reads it; the fallback where it has none.</summary>
        private protected double TextDouble(int code, double fallback) =>
            Numbers.TryRead(TextValue(code), out double value) && Guard.IsFinite(value) ? value : fallback;

        /// <summary>The whole number of a group of the text's part; the fallback where it has none.</summary>
        private protected int TextInt(int code, int fallback) =>
            int.TryParse(TextValue(code)?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
                ? value
                : fallback;

        /// <summary>Sets groups of the text's part in one writing of the record, as <see cref="SetText(KeyValuePair{int, string}[])"/> does.</summary>
        private protected void SetText(params KeyValuePair<int, string>[] groups)
        {
            if (groups.Length == 0)
            {
                return;
            }

            if (!IsAttribute || !(Misplaced(groups) || (Embedded && Array.Exists(groups, g => g.Key == 41))))
            {
                SetGroups(groups);
                return;
            }

            Rewrite(groups, null);
        }

        /// <summary>
        /// Takes the point the attribute's part of an attribute of several lines holds after its 72 (11, 21, 31, in the world)
        /// along to where its MTEXT is: AutoCAD 2021 reads the attribute at that point, and left behind it kept the
        /// attribute at (110, 110) where its MTEXT went to (110, -90). Nothing where there is no point.
        /// </summary>
        private static void MovePointOfSeveral(List<DxfTypedValue> rest, List<DxfTypedValue> lines)
        {
            foreach (int code in new[] { 10, 20, 30 })
            {
                string now = lines.Find(g => g.TypeCode == code).Value;
                int at = rest.FindIndex(g => g.TypeCode == code + 1);

                if (at >= 0 && now != null)
                {
                    rest[at] = DxfTypedValue.Read(code + 1, now);
                }
            }
        }

        /// <summary>
        /// Writes the own part of an ATTRIB or ATTDEF anew in one writing: the groups given set in the part their code belongs
        /// to, and the lock of its position (the 280 after the tag) set where one is given; every other group kept as it was.
        /// For a record whose text's part lacks a code the attribute's part has, as ezdxf's of R2018 repeats 71, 72 and 11.
        /// Given a type, the attribute's part has it as its 71 (1 one line, 2 an ATTRIB of several, 4 an ATTDEF of several),
        /// and a 72 of nought after it where it has none, as AutoCAD and ezdxf write them from R2018.
        /// </summary>
        private protected void Rewrite(
            KeyValuePair<int, string>[] groups,
            string locked,
            IReadOnlyList<DxfTypedValue> newEmbedded = null,
            int? type = null,
            int? reallyLocked = null
        )
        {
            List<DxfTypedValue> own = new List<DxfTypedValue>(GetOwnGroups(0));

            if (own.Count == 0 || own[0].TypeCode != 100)
            {
                SetGroups(groups);
                return;
            }

            // The text's part, the attribute's, and an embedded MTEXT (101 on), which is kept as it is.
            int embedded = own.FindIndex(1, g => g.TypeCode == 101);
            int end = embedded < 0 ? own.Count : embedded;
            int split = own.FindIndex(1, end - 1, g => g.TypeCode == 100);
            List<DxfTypedValue> text = own.GetRange(1, (split < 0 ? end : split) - 1);
            List<DxfTypedValue> rest = split < 0 ? new List<DxfTypedValue>() : own.GetRange(split, end - split);
            List<DxfTypedValue> tail =
                newEmbedded != null ? new List<DxfTypedValue>(newEmbedded) : own.GetRange(end, own.Count - end);

            if (newEmbedded != null)
            {
                MovePointOfSeveral(rest, tail);
            }

            foreach (KeyValuePair<int, string> group in groups)
            {
                if (AttributeCodes.Contains(group.Key))
                {
                    Put(rest, group, true);
                }
                else
                {
                    Put(text, group, false);
                }
            }

            bool widened = Array.Exists(groups, g => g.Key == 41);

            if (tail.Count > 1 && (newEmbedded != null || widened))
            {
                OpenWithWidth(text, tail, widened);
            }

            if (locked != null)
            {
                int tag = rest.FindIndex(g => g.TypeCode == 2);
                int at = tag < 0 ? -1 : rest.FindIndex(tag, g => g.TypeCode == 280);

                if (at >= 0)
                {
                    rest[at] = DxfTypedValue.Read(280, locked);
                }
                else
                {
                    int after = rest.FindLastIndex(g =>
                        g.TypeCode == 2 || g.TypeCode == 70 || g.TypeCode == 73 || g.TypeCode == 74
                    );
                    rest.Insert(after < 0 ? rest.Count : after + 1, DxfTypedValue.Read(280, locked));
                }
            }

            if (type.HasValue && rest.Count > 0)
            {
                string typed = type.Value.ToString(CultureInfo.InvariantCulture);
                int at = rest.FindIndex(1, g => g.TypeCode == 71);

                if (at >= 0)
                {
                    rest[at] =
                        int.TryParse(
                            rest[at].Value.Trim(),
                            NumberStyles.Integer,
                            CultureInfo.InvariantCulture,
                            out int now
                        )
                        && now == type.Value
                            ? rest[at]
                            : DxfTypedValue.Read(71, typed);
                }
                else
                {
                    int after = rest.FindLastIndex(g =>
                        g.TypeCode == 2
                        || g.TypeCode == 3
                        || g.TypeCode == 70
                        || g.TypeCode == 73
                        || g.TypeCode == 74
                        || g.TypeCode == 280
                    );
                    rest.Insert(after < 0 ? rest.Count : after + 1, DxfTypedValue.Read(71, typed));
                    at = after < 0 ? rest.Count - 1 : after + 1;

                    int lockedAt = rest.FindIndex(1, g => g.TypeCode == 72);
                    string lockText = (reallyLocked ?? 0).ToString(CultureInfo.InvariantCulture);

                    if (lockedAt < 0)
                    {
                        rest.Insert(at + 1, DxfTypedValue.Read(72, lockText));
                    }
                    else if (reallyLocked.HasValue)
                    {
                        rest[lockedAt] = DxfTypedValue.Read(72, lockText);
                    }
                }
            }

            var codes = new HashSet<int>();
            var run = new List<KeyValuePair<int, string>>();

            for (int i = 1; i < own.Count; i++)
            {
                codes.Add(own[i].TypeCode);
            }

            foreach (DxfTypedValue group in text)
            {
                run.Add(new KeyValuePair<int, string>(group.TypeCode, group.Value));
            }

            foreach (DxfTypedValue group in rest)
            {
                run.Add(new KeyValuePair<int, string>(group.TypeCode, group.Value));
            }

            foreach (DxfTypedValue group in tail)
            {
                run.Add(new KeyValuePair<int, string>(group.TypeCode, group.Value));
            }

            ReplaceGroups(0, codes, run.ToArray());
        }

        /// <summary>Leaves out the embedded MTEXT (group 101 on) of an attribute, its text's part keeping the words of its group 1 and resetting group 71 to 1; nothing where it has none.</summary>
        internal void DropEmbedded()
        {
            if (!IsAttribute || !Embedded)
            {
                return;
            }

            IReadOnlyList<DxfTypedValue> own = GetOwnGroups(0);

            if (own.Count > 0 && own[0].TypeCode == 100)
            {
                Rewrite(new KeyValuePair<int, string>[0], null, new DxfTypedValue[0], 1);
                return;
            }

            // R12 records have no 100 subclass markers: strip group 101 onward (and any 71/72 immediately before it).
            int embedded = -1;

            for (int i = 0; i < own.Count; i++)
            {
                if (own[i].TypeCode == 101)
                {
                    embedded = i;
                    break;
                }
            }

            if (embedded < 0)
            {
                return;
            }

            int cut = embedded;

            if (cut >= 2 && own[cut - 2].TypeCode == 71 && own[cut - 1].TypeCode == 72)
            {
                cut -= 2;
            }
            else if (cut >= 1 && own[cut - 1].TypeCode == 71)
            {
                cut -= 1;
            }

            var codes = new HashSet<int>();
            var kept = new List<KeyValuePair<int, string>>(cut);

            for (int i = 0; i < own.Count; i++)
            {
                codes.Add(own[i].TypeCode);

                if (i < cut)
                {
                    kept.Add(new KeyValuePair<int, string>(own[i].TypeCode, own[i].Value));
                }
            }

            ReplaceGroups(0, codes, kept.ToArray());
        }

        /// <summary>The 71 an ATTRIB or ATTDEF of several lines writes in its attribute's part from R2018: 2 for an ATTRIB, 4 for an ATTDEF, as ezdxf writes them.</summary>
        private protected virtual int SeveralLines => 2;

        /// <summary>
        /// The value (group 1) of an attribute of several lines of the MTEXT it is made of: of an ATTRIB the words of every line
        /// joined by spaces, which AutoCAD 2021 reads as its own and other readers take for the attribute's words.
        /// </summary>
        private protected virtual string ValueOfLines(DxfMText value) => DxfReader.InCaretForm(Joined(value));

        /// <summary>The words of every line of an MTEXT joined by spaces, as AutoCAD 2021 gives the <c>TextString</c> of an attribute of several lines.</summary>
        private static string Joined(DxfMText value) => value.Text.Replace('\n', ' ');

        /// <summary>Words written as the contents of an MTEXT that reads them: their backslashes and braces as the codes <c>\\</c>, <c>\{</c> and <c>\}</c>.</summary>
        internal static string AsContents(string words) =>
            words.Replace("\\", "\\\\").Replace("{", "\\{").Replace("}", "\\}");

        /// <summary>
        /// What the text's part of an attribute of several lines is given when it is made one of one line: nothing for an
        /// ATTRIB, whose value is its words already.
        /// </summary>
        private protected virtual KeyValuePair<int, string>[] ValueOfOneLine() => new KeyValuePair<int, string>[0];

        /// <summary>
        /// The MTEXT an attribute is made of, as AutoCAD's <c>MTextAttribute</c> gives it: a new MTEXT in no file of the groups
        /// of its embedded object, with the attribute's look; null for an attribute of one line.
        /// </summary>
        private protected DxfMText MTextOf()
        {
            List<DxfTypedValue> tail = EmbeddedTail();

            if (tail == null)
            {
                return null;
            }

            DxfMText mtext = DxfMText.OfEmbedded(tail);
            mtext.SetPropertiesFrom(this);
            ShownContexts contexts = TextContexts();

            if (contexts == null)
            {
                return mtext;
            }

            // An annotative one's MTEXT is that of the context it is shown at, as tall as its scale makes it (check D35b).
            ContextGroups lines = ContextGroups.Read(contexts.Shown, MTextContext.Codes, true);

            if (lines.Has(MTextContext.AtX) && lines.Has(MTextContext.AtY))
            {
                mtext.Location = new GeoPoint3(
                    lines.Value(MTextContext.AtX, 0.0),
                    lines.Value(MTextContext.AtY, 0.0),
                    lines.Value(MTextContext.AtZ, 0.0)
                );
            }

            if (lines.Has(MTextContext.AlongX) && lines.Has(MTextContext.AlongY))
            {
                mtext.Direction = new GeoVector3(
                    lines.Value(MTextContext.AlongX, 0.0),
                    lines.Value(MTextContext.AlongY, 0.0),
                    lines.Value(MTextContext.AlongZ, 0.0)
                );
            }

            if (
                lines.Has(MTextContext.Attached)
                && lines.Value(MTextContext.Attached, 1.0) >= 1.0
                && lines.Value(MTextContext.Attached, 1.0) <= 9.0
            )
            {
                mtext.Attachment = (DxfAttachmentPoint)(int)lines.Value(MTextContext.Attached, 1.0);
            }

            mtext.TextHeight = Height;
            return mtext;
        }

        /// <summary>Restores the embedded MTEXT read from an <c>ACAD_MLATT</c> round-trip record on opening.</summary>
        internal void RestoreEmbeddedMText(IReadOnlyList<DxfTypedValue> mtextGroups, int reallyLocked)
        {
            SetMText(DxfMText.OfEmbedded(mtextGroups), keepPoint: false, checkStyle: false, reallyLocked: reallyLocked);
        }

        /// <summary>
        /// Makes the attribute of several lines, of an MTEXT, as AutoCAD's <c>MTextAttribute</c> setter and ezdxf's
        /// <c>set_mtext</c> do: the MTEXT's own groups embedded after a 101, those AutoCAD always writes put in where it lacks
        /// them; its text's part made to agree, its value as <see cref="ValueOfLines"/> gives it, the MTEXT's location its two points
        /// in the system of its plane, its direction its rotation, its attachment its justification, its style and height its
        /// own, its width factor, lean and mirroring taken out; its 71 the type of an attribute of several lines. Its first point
        /// (10) and its width factor (41) are kept where <paramref name="keepPoint"/> is true, as AutoCAD's
        /// <c>IsMTextAttribute</c> setter keeps them.
        /// </summary>
        private protected void SetMText(
            DxfMText value,
            bool keepPoint = false,
            bool checkStyle = true,
            int? reallyLocked = null,
            bool converted = false
        )
        {
            // Null, what an attribute of one line reads, changes nothing on one.
            if (value == null && !Embedded)
            {
                return;
            }

            if (value == null)
            {
                throw new ArgumentNullException(nameof(value));
            }

            List<DxfTypedValue> theirs = DxfMText.OwnOf(value);
            List<DxfTypedValue> tail = EmbeddedTail();

            // The MTEXT it is made of, given back, changes nothing.
            if (
                tail != null
                && tail.Count == theirs.Count
                && tail.Zip(theirs, (a, b) =>
                        a.TypeCode == b.TypeCode && string.Equals(a.Value, b.Value, StringComparison.Ordinal)
                    )
                    .All(s => s)
            )
            {
                return;
            }

            Several();
            string style = DxfMText.StyleOf(value);

            if (checkStyle)
            {
                CheckStyle(style, nameof(value));
            }
            GeoVector3 normal = value.Normal;
            GeoPoint3 location = WorldToOcs(normal, value.Location);
            GeoPoint3 along = WorldToOcs(
                normal,
                new GeoPoint3(value.Direction.X, value.Direction.Y, value.Direction.Z)
            );
            double degrees = Math.Atan2(along.Y, along.X) * (180.0 / Math.PI) + 0.0;
            int attachment = (int)value.Attachment;
            int horizontal = attachment >= 1 && attachment <= 9 ? (attachment - 1) % 3 : 0;
            int vertical = attachment >= 1 && attachment <= 9 ? 3 - (attachment - 1) / 3 : 3;
            string text = value.Text;
            // Made of the attribute's own text, the MTEXT of one written backwards is turned over, the text's part left as it
            // was: its angle, normal, slant and mirroring, as AutoCAD 2021 keeps them.
            if (converted)
            {
                TurnAsMirrored(value);
            }

            var embedded = new List<DxfTypedValue> { DxfTypedValue.Read(101, "Embedded Object") };
            embedded.AddRange(DxfMText.EmbeddedOf(value));
            ShownContexts contexts = TextContexts();
            string[] placing = contexts == null || contexts.ShownIsDefault ? null : RecordPlacing();
            double height = contexts == null ? value.TextHeight : value.TextHeight / contexts.HeightFactor;

            // An annotative one's record, its MTEXT's among it, holds the height at its default scale.
            int high = contexts == null ? -1 : embedded.FindIndex(g => g.TypeCode == 40);

            if (high > 0 && !Same(height, value.TextHeight))
            {
                embedded[high] = DxfTypedValue.Read(40, Numbers.Exact(height + 0.0));
            }

            Rewrite(
                Join(
                    text.Length > 0 ? Pair(1, ValueOfLines(value)) : new KeyValuePair<int, string>[0],
                    keepPoint ? new KeyValuePair<int, string>[0] : TextPointGroups(10, location),
                    AlignmentGroups(location),
                    NumberGroup(50, degrees, TextDouble(50, 0.0)),
                    TextNormalGroups(normal),
                    WholeGroup(72, horizontal, TextInt(72, 0)),
                    WholeGroup(VerticalCode, vertical, TextInt(VerticalCode, 0)),
                    string.Equals(style, TextValue(7), StringComparison.Ordinal)
                        ? new KeyValuePair<int, string>[0]
                        : Pair(7, style),
                    NumberGroup(40, height, contexts == null ? Height : TextDouble(40, 2.5)),
                    keepPoint ? new KeyValuePair<int, string>[0] : OpeningWidth(value),
                    !converted && TextValue(51) != null ? Pair(51, null) : new KeyValuePair<int, string>[0],
                    !converted && TextValue(71) != null ? Pair(71, null) : new KeyValuePair<int, string>[0]
                ),
                null,
                embedded,
                SeveralLines,
                reallyLocked
            );

            if (contexts != null)
            {
                LinesIntoContexts(contexts, placing, value);
            }
        }

        // The width factor (41) of the text's part: the one the words of its MTEXT open with, else none. AutoCAD 2021 takes the \W
        // out of the words where the text has no 41 of its own.
        private KeyValuePair<int, string>[] OpeningWidth(DxfMText lines)
        {
            double width = lines.OpeningWidthFactor;
            return Math.Abs(TextDouble(41, 1.0) - width) < 5E-5 && (width != 1.0 || TextValue(41) == null)
                ? new KeyValuePair<int, string>[0]
                : Pair(41, width == 1.0 ? null : Numbers.Exact(width));
        }

        /// <summary>
        /// Writes the MTEXT an annotative attribute is made of into its contexts, as AutoCAD 2021 wrote them (check D35b): in
        /// each, its second point (11, 21) the MTEXT's location, as the record's, its 290 made 1 and the MTEXT's own context
        /// after it, embedded as in the record, of the context's default flag and scale, its attachment, direction, location,
        /// width and box, its extents nought, in no columns; a context that held one already given it anew. Where the context
        /// shown is not the default, the record, which holds the default's, is given back the point and angle it had.
        /// </summary>
        private void LinesIntoContexts(ShownContexts contexts, string[] before, DxfMText lines)
        {
            GeoPoint3 aligned = TextPoint(11) ?? Origin;
            GeoVector3 along = DxfOcsTransform.Normalized(lines.Direction);
            GeoPoint3 at = lines.Location;

            foreach (DxfItem item in contexts.All)
            {
                IReadOnlyList<DxfTypedValue> groups = item.File.GroupsOf(item);
                string marker = null;
                string scale = null;
                bool isDefault = false;
                int flag = -1;

                for (int i = 0; i < groups.Count && flag < 0; i++)
                {
                    int code = groups[i].TypeCode;

                    if (code == 100)
                    {
                        marker = groups[i].Value.Trim();
                    }
                    else if (code == 290 && marker == "AcDbObjectContextData")
                    {
                        isDefault = groups[i].Value.Trim() == "1";
                    }
                    else if (code == 340 && marker == "AcDbAnnotScaleObjectContextData" && scale == null)
                    {
                        scale = groups[i].Value;
                    }
                    else if (code == 290 && marker == "AcDbAnnotScaleObjectContextData")
                    {
                        flag = i;
                    }
                }

                if (flag < 0 || scale == null)
                {
                    continue;
                }

                ContextText.Read(item).Write(ContextText.AlignedX, aligned.X, ContextText.AlignedY, aligned.Y);
                item.File.ReplaceTail(
                    item,
                    flag,
                    new[]
                    {
                        G(290, "1"),
                        G(101, "Embedded Object"),
                        G(100, "AcDbObjectContextData"),
                        G(70, "4"),
                        G(290, isDefault ? "1" : "0"),
                        G(100, "AcDbAnnotScaleObjectContextData"),
                        G(340, scale),
                        G(70, ((int)lines.Attachment).ToString(CultureInfo.InvariantCulture)),
                        G(10, Numbers.Exact(along.X + 0.0)),
                        G(20, Numbers.Exact(along.Y + 0.0)),
                        G(30, Numbers.Exact(along.Z + 0.0)),
                        G(11, Numbers.Exact(at.X + 0.0)),
                        G(21, Numbers.Exact(at.Y + 0.0)),
                        G(31, Numbers.Exact(at.Z + 0.0)),
                        G(40, Numbers.Exact(lines.Width + 0.0)),
                        G(41, Numbers.Exact(lines.Height + 0.0)),
                        G(42, "0.0"),
                        G(43, "0.0"),
                        G(71, "0"),
                    }
                );
            }

            if (before == null)
            {
                return;
            }

            int[] codes = { 10, 20, 30, 50 };
            var back = new List<KeyValuePair<int, string>>();

            for (int i = 0; i < codes.Length; i++)
            {
                string was = before[i < 3 ? i : 6];
                string now = TextValue(codes[i]);

                if (!string.Equals(was, now, StringComparison.Ordinal))
                {
                    back.Add(new KeyValuePair<int, string>(codes[i], was));
                }
            }

            if (back.Count > 0)
            {
                SetText(back.ToArray());
            }
        }

        private static KeyValuePair<int, string> G(int code, string value) =>
            new KeyValuePair<int, string>(code, value);

        /// <summary>
        /// Makes the attribute of several lines or of one, as AutoCAD's <c>IsMTextAttribute</c> setter does: of several, an MTEXT
        /// made of its value where its text stands, as <see cref="SetMText"/> embeds one; of one, its embedded MTEXT taken out,
        /// its text's part keeping the words of its group 1 (a definition the first line of its MTEXT's words), its 71 the type
        /// of one line. Nothing where it is as asked.
        /// </summary>
        private protected void SetSeveral(bool value)
        {
            if (value == Embedded)
            {
                return;
            }

            if (!value)
            {
                Rewrite(ValueOfOneLine(), null, new DxfTypedValue[0], AttributeValue(71) != null ? 1 : (int?)null);
                return;
            }

            Several();

            // Letters of another width keep it, the MTEXT's words opening with it, \W0.7000; for 0.7 (check D35d).
            double width = WidthFactor;
            string narrowed = Same(width, 1.0) ? string.Empty : Narrowed(width);
            DxfMText made = Placed(new DxfMText { Contents = narrowed + AsContents(TextString) });
            HoldAsSeveral(made);
            SetMText(made, true, converted: true);
        }

        // Where AutoCAD 2021 holds the MTEXT it makes of a text on its baseline, and of one aligned, fitted or justified to
        // its middle; its text's first point is kept whatever its justification (check D35c). On the baseline, left, centred or
        // right, it is held by its top one height above the first point, moved along the baseline by nought, half or the whole
        // of the MTEXT's width: of an attribute definition, drawn as its tag, that need not be the width of the text drawn.
        // Aligned, fitted and justified to the middle are held centred, half the width along, by their top a height above the
        // first point, by their middle half a height, or by their bottom on it. Where no font measures the words, the second
        // point stands for where the width would put it: itself where the text is justified about it, else halfway between
        // the two points it is stretched over.
        private void HoldAsSeveral(DxfMText made)
        {
            int horizontal = TextInt(72, 0);
            int vertical = TextInt(VerticalCode, 0);
            bool stretched = horizontal >= 3;

            if (!stretched && vertical != 0)
            {
                return;
            }

            double share =
                horizontal == 0 ? 0.0
                : horizontal == 2 ? 1.0
                : 0.5;
            double wide = 0.0;

            // Left needs no width: its words are not laid out for it. They are measured in the style's font at the width factor
            // their code gives them alone, whatever the style's own width and slant, as AutoCAD 2021 measures them.
            if (share > 0.0)
            {
                made.MeasuredIn = IsResident ? Item.File.Database : null;
                wide = made.PlainWidth;
                made.MeasuredIn = null;

                // Letters that lean reach further by their height times the tangent, either way, as AutoCAD 2021 counts them.
                double lean = Oblique;

                if (wide > 0.0 && !Same(lean, 0.0))
                {
                    wide += Height * Math.Abs(Math.Tan(lean));
                }
            }

            double high =
                vertical == 1 ? 0.0
                : vertical == 2 ? 0.5
                : 1.0;
            GeoPoint3 at = Position;

            if (share > 0.0 && wide > 0.0)
            {
                GeoVector3 along = made.Direction;
                at = at.Add(along.Multiply(share * wide));
            }
            else if (share > 0.0)
            {
                GeoPoint3 second = AlignmentPoint;
                at =
                    horizontal == 3 || horizontal == 5
                        ? new GeoPoint3((at.X + second.X) / 2.0, (at.Y + second.Y) / 2.0, (at.Z + second.Z) / 2.0)
                        : second;

                // The second point of a text justified to its middle is in the middle of it already.
                high -= horizontal == 4 ? 0.5 : 0.0;
            }

            GeoVector3 up = DxfOcsTransform.Cross(made.Normal, made.Direction);
            made.Location = at.Add(up.Multiply(high * Height));
            made.Attachment =
                !stretched ? (DxfAttachmentPoint)(horizontal + 1)
                : vertical == 1 ? DxfAttachmentPoint.BottomCenter
                : vertical == 2 ? DxfAttachmentPoint.MiddleCenter
                : DxfAttachmentPoint.TopCenter;
        }

        // The MTEXT AutoCAD 2021 holds for an attribute written backwards (IsMirroredInX): turned over, on the normal opposite to
        // the attribute's and along the opposite of its direction, so that its letters run backwards from the same location with
        // the same up.
        private void TurnAsMirrored(DxfMText made)
        {
            if (!IsMirroredInX)
            {
                return;
            }

            GeoVector3 along = made.Direction;
            made.Normal = made.Normal.Negate();
            made.Direction = along.Negate();
        }

        /// <summary>
        /// Places the attribute's embedded MTEXT again where its text stands, as AutoCAD's <c>UpdateMTextAttribute</c> does after
        /// the attribute is moved or set from its definition: its location, height, direction, normal, style and attachment
        /// those of the text's part, its words and width kept; nothing for an attribute of one line, or one that agrees.
        /// </summary>
        private protected void UpdateMText()
        {
            List<DxfTypedValue> tail = EmbeddedTail();

            if (tail == null)
            {
                return;
            }

            DxfMText placed = Placed(DxfMText.OfEmbedded(tail));
            TurnAsMirrored(placed);
            var moved = new List<DxfTypedValue> { DxfTypedValue.Read(101, "Embedded Object") };
            moved.AddRange(DxfMText.OwnOf(placed));
            List<DxfTypedValue> now = new List<DxfTypedValue> { DxfTypedValue.Read(101, "Embedded Object") };
            now.AddRange(tail);

            if (
                moved.Count == now.Count
                && moved
                    .Zip(now, (a, b) =>
                        a.TypeCode == b.TypeCode && string.Equals(a.Value, b.Value, StringComparison.Ordinal)
                    )
                    .All(s => s)
            )
            {
                return;
            }

            Rewrite(new KeyValuePair<int, string>[0], null, moved);
        }

        /// <summary>
        /// Gives the MTEXT of an attribute filled from a definition the width the definition's has against the height of its
        /// letters, as AutoCAD 2021's <c>SetAttributeFromBlock</c> did, however the INSERT is scaled or mirrored: 30 wide and 5
        /// high is 30 wide on an INSERT scaled (2, 1, 1), and 90 wide on one scaled (1, 3, 1).
        /// </summary>
        private protected void KeepLineWidth(IReadOnlyList<DxfTypedValue> definition)
        {
            List<DxfTypedValue> tail = EmbeddedTail();
            int from = 0;

            while (from < definition.Count && definition[from].TypeCode != 101)
            {
                from++;
            }

            double Number(IEnumerable<DxfTypedValue> groups, int code) =>
                Numbers.TryRead(groups.FirstOrDefault(g => g.TypeCode == code).Value, out double value)
                && Guard.IsFinite(value)
                    ? value
                    : 0.0;

            if (tail == null || from == definition.Count)
            {
                return;
            }

            double width = Number(definition.Skip(from), 41);
            double height = Number(definition.Skip(from), 40);
            double now = Number(tail, 40);

            if (!(width > 0.0 && height > 0.0 && now > 0.0))
            {
                return;
            }

            // Heights alike but for the arithmetic of the transformation keep the definition's width to the bit.
            double made = Math.Abs(now - height) <= 1E-9 * height ? width : width * (now / height);
            var moved = new List<DxfTypedValue> { DxfTypedValue.Read(101, "Embedded Object") };
            moved.AddRange(tail);

            if (Numbers.Exact(made) != Numbers.Exact(Number(tail, 41)))
            {
                PutEmbedded(moved, new KeyValuePair<int, string>(41, Numbers.Exact(made)));
                Rewrite(new KeyValuePair<int, string>[0], null, moved);
            }
        }

        /// <summary>
        /// An MTEXT in no file placed where the attribute's text stands: at its second point where it is not aligned left on
        /// its baseline, else its first, in the world; its letters as high, along its rotation, on its normal, in its style,
        /// held by the point of its justification, a baseline taken as the bottom.
        /// </summary>
        private DxfMText Placed(DxfMText mtext)
        {
            int horizontal = TextInt(72, 0);
            int vertical = TextInt(VerticalCode, 0);
            int across =
                horizontal == 1 || horizontal == 4 ? 1
                : horizontal == 2 ? 2
                : 0;
            int down =
                vertical == 3 ? 0
                : vertical == 2 || (horizontal == 4 && vertical == 0) ? 1
                : 2;
            GeoVector3 normal = Normal;
            double angle = Rotation;
            GeoPoint3 along = OcsToWorld(normal, new GeoPoint3(Math.Cos(angle), Math.Sin(angle), 0.0));
            mtext.Normal = normal;
            mtext.Location = horizontal != 0 || vertical != 0 ? AlignmentPoint : Position;
            mtext.Direction = new GeoVector3(along.X, along.Y, along.Z);
            mtext.TextHeight = Height;
            mtext.Attachment = (DxfAttachmentPoint)(down * 3 + across + 1);
            DxfMText.SetStyleOf(mtext, TextValue(7) ?? "Standard");
            return mtext;
        }

        /// <summary>Refuses an attribute of several lines in a file older than R2000 (AC1015), which has no MTEXT or OBJECTS section to hold one.</summary>
        private void Several()
        {
            if (!Item.File.Supports(1015))
            {
                throw new InvalidOperationException(
                    "A DXF older than R2000 (AC1015) has no attribute of several lines: an MTEXT embedded in an ATTRIB or ATTDEF needs R2000 (AC1015) or later."
                );
            }
        }

        /// <summary>The groups of the attribute's embedded MTEXT, after its 101; null where it has none.</summary>
        private List<DxfTypedValue> EmbeddedTail()
        {
            List<DxfTypedValue> own = new List<DxfTypedValue>(GetOwnGroups(0));
            int at = own.FindIndex(g => g.TypeCode == 101);
            return at < 0 ? null : own.GetRange(at + 1, own.Count - at - 1);
        }

        // The first point (10) of an attribute of several lines turned over. AutoCAD 2021's EXPLODE mirrors it with the words:
        // the record has been turned and moved, so the image is its offset from the second point (11) with the turned axis
        // taken back. Words turned readable then cover the place of the image: they start back by the box of their ink where
        // left is turned for right (however they are held, the centre too), and down by it where top is turned for bottom,
        // their height where no font measures them; written upside down (upright null) they stay on the image.
        private void TurnFirstPoint(bool? upright)
        {
            GeoPoint3 first = TextPoint(10) ?? Origin;
            GeoPoint3 second = TextPoint(11) ?? Origin;
            double turn = TextDouble(50, 0.0) * Math.PI / 180.0;
            double cos = Math.Cos(turn);
            double sin = Math.Sin(turn);
            double along = (first.X - second.X) * cos + (first.Y - second.Y) * sin;
            double up = (first.Y - second.Y) * cos - (first.X - second.X) * sin;
            DxfTextLine words = Words(
                Height,
                WidthFactor,
                out _,
                out _,
                out bool vertical,
                FittedWords,
                turned: true,
                ofSeveral: true
            );
            double left = 0.0;
            double right = 0.0;
            double bottom = 0.0;
            double top = TextDouble(40, 2.5);

            if (
                words != null
                && !vertical
                && words.AlignmentBox(out double l, out double r, out double d, out double t)
            )
            {
                (left, right, bottom, top) = (l, r, d, t);
            }

            if (upright == true)
            {
                along = -along - (left + right) * (IsMirroredInX ? -1.0 : 1.0);
            }
            else
            {
                up = -up - (upright == false ? (bottom + top) * (IsMirroredInY ? -1.0 : 1.0) : 0.0);
            }

            SetText(
                TextPointGroups(
                    10,
                    new GeoPoint3(second.X + along * cos - up * sin, second.Y + along * sin + up * cos, first.Z)
                )
            );
        }

        // The point the MTEXT of an attribute of several lines is held by (10 of the embedded object), in world coordinates.
        private GeoPoint3? EmbeddedPoint()
        {
            List<DxfTypedValue> tail = EmbeddedTail();
            double? Read(int code) =>
                tail != null
                && tail.FindIndex(g => g.TypeCode == code) is int at
                && at >= 0
                && Numbers.TryRead(tail[at].Value.Trim(), out double value)
                    ? value
                    : (double?)null;

            return Read(10) is double x && Read(20) is double y && Read(30) is double z
                ? new GeoPoint3(x, y, z)
                : (GeoPoint3?)null;
        }

        /// <summary>The text of the first group of a code in the attribute's part of an ATTRIB or ATTDEF, as its type (71) from R2018; null where it has none.</summary>
        private string AttributeValue(int code)
        {
            int segment = -1;

            foreach (DxfTypedValue group in GetOwnGroups(0))
            {
                if (group.TypeCode == 101)
                {
                    break;
                }

                if (group.TypeCode == 100)
                {
                    segment++;
                }
                else if (segment > 0 && group.TypeCode == code)
                {
                    return group.Value;
                }
            }

            return null;
        }

        /// <summary>Refuses a text style of a name the file's text style table does not list, as <see cref="Appending"/> does.</summary>
        private void CheckStyle(string style, string parameter)
        {
            if (!IsResident || style == null)
            {
                return;
            }

            string name = DxfReader.NameOf(style);

            foreach (DxfItem item in Item.File.TableItems("STYLE"))
            {
                if (
                    string.Equals(
                        DxfReader.NameOf(item.File.ValueOf(item, 2) ?? string.Empty),
                        name,
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    return;
                }
            }

            throw new ArgumentException(
                "The text style " + name + " is not in the file's text style table.",
                parameter
            );
        }

        /// <summary>
        /// The groups of an attribute's embedded MTEXT (101 on) moved by a transformation, as ezdxf moves the MTEXT it stands
        /// for: its insertion point (10) and direction (11, its angle 50 given up for it) carried, its extrusion (210) made anew,
        /// its height (40) and width (41) stretched and the heights <c>\H</c> of its words with them; null where the attribute
        /// has none.
        /// </summary>
        private List<DxfTypedValue> EmbeddedMoved(GeoTransform3 transform)
        {
            List<DxfTypedValue> tail = new List<DxfTypedValue>();
            bool inside = false;

            foreach (DxfTypedValue group in GetOwnGroups(0))
            {
                inside |= group.TypeCode == 101;

                if (inside)
                {
                    tail.Add(group);
                }
            }

            if (tail.Count == 0)
            {
                return null;
            }

            string Value(int code)
            {
                for (int i = 1; i < tail.Count; i++)
                {
                    if (tail[i].TypeCode == code)
                    {
                        return tail[i].Value;
                    }
                }

                return null;
            }

            double Number(int code, double fallback) =>
                Numbers.TryRead(Value(code), out double value) && Guard.IsFinite(value) ? value : fallback;

            GeoVector3 Vector(int code, GeoVector3 fallback) =>
                Value(code) == null && Value(code + 10) == null && Value(code + 20) == null
                    ? fallback
                    : new GeoVector3(Number(code, 0.0), Number(code + 10, 0.0), Number(code + 20, 0.0));

            GeoVector3 extrusion = Vector(210, new GeoVector3(0.0, 0.0, 1.0));
            var ocs = new DxfOcsTransform(extrusion, transform);
            GeoVector3 direction;

            if (Value(11) != null || Value(21) != null || Value(31) != null)
            {
                direction = Vector(11, new GeoVector3(1.0, 0.0, 0.0));
            }
            else if (Value(50) != null)
            {
                double angle = Number(50, 0.0) * (Math.PI / 180.0);
                direction = new DxfOcsTransform.Axes(extrusion).ToWorld(
                    new GeoVector3(Math.Cos(angle), Math.Sin(angle), 0.0)
                );
            }
            else
            {
                direction = new GeoVector3(1.0, 0.0, 0.0);
            }

            // The MTEXT of a multiline attribute has no lean: one that would lean it is refused, before anything is written.
            if (!_linesMayNotLean && DxfOcsTransform.Shears(transform, extrusion, direction))
            {
                throw new ArgumentException(
                    "The transformation shears the attribute's lines of MTEXT, which cannot lean.",
                    nameof(transform)
                );
            }

            GeoVector3 insert = Vector(10, new GeoVector3(0.0, 0.0, 0.0));
            GeoPoint3 moved = transform.Transform(new GeoPoint3(insert.X, insert.Y, insert.Z));
            GeoVector3 newDirection = DxfOcsTransform.Normalized(transform.Transform(direction));
            double oldHeight = Number(40, 0.0);
            var groups = new List<KeyValuePair<int, string>>
            {
                new KeyValuePair<int, string>(10, Numbers.Exact(moved.X + 0.0)),
                new KeyValuePair<int, string>(20, Numbers.Exact(moved.Y + 0.0)),
                new KeyValuePair<int, string>(30, Numbers.Exact(moved.Z + 0.0)),
                new KeyValuePair<int, string>(11, Numbers.Exact(newDirection.X + 0.0)),
                new KeyValuePair<int, string>(21, Numbers.Exact(newDirection.Y + 0.0)),
                new KeyValuePair<int, string>(31, Numbers.Exact(newDirection.Z + 0.0)),
                new KeyValuePair<int, string>(50, null),
            };

            GeoVector3 newExtrusion = ocs.NewExtrusion;

            if (Value(210) != null || newExtrusion.X != 0.0 || newExtrusion.Y != 0.0 || newExtrusion.Z != 1.0)
            {
                groups.Add(new KeyValuePair<int, string>(210, Numbers.Exact(newExtrusion.X + 0.0)));
                groups.Add(new KeyValuePair<int, string>(220, Numbers.Exact(newExtrusion.Y + 0.0)));
                groups.Add(new KeyValuePair<int, string>(230, Numbers.Exact(newExtrusion.Z + 0.0)));
            }

            double factor = 1.0;

            if (oldHeight > 0.0)
            {
                GeoVector3 upright = DxfOcsTransform.Cross(extrusion, direction);
                GeoVector3 newUpright = transform.Transform(upright.Multiply(oldHeight / upright.Length));
                double cos = newDirection.DotProduct(newUpright) / (newDirection.Length * newUpright.Length);
                double newHeight = newUpright.Length * Math.Sin(Math.Acos(Math.Max(-1.0, Math.Min(1.0, cos))));
                groups.Add(new KeyValuePair<int, string>(40, Numbers.Exact(newHeight + 0.0)));
                factor =
                    Math.Abs(newHeight - oldHeight) <= 1E-9 * Math.Max(Math.Abs(newHeight), Math.Abs(oldHeight))
                        ? 1.0
                        : newHeight / oldHeight;
            }

            if (Value(41) != null)
            {
                double width = transform.Transform(direction.Multiply(Number(41, 0.0) / direction.Length)).Length;
                groups.Add(new KeyValuePair<int, string>(41, Numbers.Exact(width + 0.0)));
            }

            foreach (KeyValuePair<int, string> group in groups)
            {
                PutEmbedded(tail, group);
            }

            if (factor != 1.0)
            {
                SetWords(tail, words => DxfMText.ScaledHeights(words, factor));
            }

            return tail;
        }

        /// <summary>Gives an embedded MTEXT (its 101 first) the words made of its own, in the place of its first; nothing where it has none.</summary>
        private static void SetWords(List<DxfTypedValue> tail, Func<string, string> made)
        {
            bool IsWords(DxfTypedValue group) => group.TypeCode == 1 || group.TypeCode == 3;
            int first = tail.FindIndex(1, IsWords);

            if (first < 0)
            {
                return;
            }

            string words = made(string.Concat(tail.Skip(1).Where(IsWords).Select(g => g.Value)));
            tail.RemoveAll(IsWords);
            tail.InsertRange(first, DxfMText.TextChunks(words).Select(c => DxfTypedValue.Read(c.Key, c.Value)));
        }

        /// <summary>
        /// Makes the words of an attribute of several lines open with the width factor (41) of its text, <c>\W2.0000;</c>, as
        /// AutoCAD 2021 writes and reads them; a text with no factor takes the one the words open with.
        /// </summary>
        private void OpenWithWidth(List<DxfTypedValue> text, List<DxfTypedValue> tail, bool given)
        {
            int at = text.FindIndex(g => g.TypeCode == 41);
            double width = at >= 0 && Numbers.TryRead(text[at].Value, out double read) && read > 0.0 ? read : 1.0;

            SetWords(tail, words =>
            {
                double opening = DxfMText.OpeningWidthOf(words, out int after);

                if (Math.Abs(opening - width) < 5E-5)
                {
                    return words;
                }

                if (at < 0 && !given)
                {
                    Put(text, new KeyValuePair<int, string>(41, Numbers.Exact(opening)), false);
                    return words;
                }

                return (Same(width, 1.0) ? string.Empty : Narrowed(width)) + words.Substring(after);
            });
        }

        private static string Narrowed(double width) =>
            "\\W" + width.ToString("0.0000", CultureInfo.InvariantCulture) + ";";

        /// <summary>Puts a group in an embedded MTEXT: in the place of its first, or where ezdxf writes it; out where its value is null.</summary>
        private static void PutEmbedded(List<DxfTypedValue> tail, KeyValuePair<int, string> group)
        {
            int at = tail.FindIndex(1, g => g.TypeCode == group.Key);

            if (at >= 0)
            {
                if (group.Value == null)
                {
                    tail.RemoveAt(at);
                }
                else
                {
                    tail[at] = DxfTypedValue.Read(group.Key, group.Value);
                }

                return;
            }

            if (group.Value == null)
            {
                return;
            }

            int rank = Array.IndexOf(EmbeddedOrder, group.Key);
            int put = 1;

            for (int i = 1; i < tail.Count; i++)
            {
                int their = Array.IndexOf(EmbeddedOrder, tail[i].TypeCode);

                if (their >= 0 && their < rank)
                {
                    put = i + 1;
                }
            }

            tail.Insert(put, DxfTypedValue.Read(group.Key, group.Value));
        }

        /// <summary>Whether a flag of an attribute's group 70 is set.</summary>
        private protected bool Flag(int mask) => (TextInt(70, 0) & mask) != 0;

        /// <summary>Sets or clears a flag of an attribute's group 70; nothing where it is as it was.</summary>
        private protected void SetFlag(int mask, bool on)
        {
            int now = TextInt(70, 0);
            SetText(WholeGroup(70, on ? now | mask : now & ~mask, now));
        }

        /// <summary>Gets the tag of an attribute (group 2) decoded from DXF caret and Unicode escapes.</summary>
        private protected string TagValue => DxfReader.Decode(DxfReader.Carets(TextValue(2) ?? string.Empty));

        /// <summary>Sets the tag of an attribute (group 2), checked as AutoCAD checks one.</summary>
        private protected void SetTag(string value)
        {
            // The tag it has changes nothing, though AutoCAD would not take it.
            if (value != null && string.Equals(value, TagValue, StringComparison.Ordinal))
            {
                return;
            }

            CheckTag(value, nameof(value));
            SetText(Pair(2, DxfReader.InCaretForm(value)));
        }

        /// <summary>
        /// Refuses a tag AutoCAD does not take: null, empty, or with a line break in it; one with a space, as <c>PART NO</c>,
        /// AutoCAD 2021's <c>Tag</c> takes.
        /// </summary>
        private protected static void CheckTag(string value, string parameter)
        {
            if (value == null)
            {
                throw new ArgumentNullException(parameter);
            }

            if (value.Length == 0 || value.IndexOf('\n') >= 0 || value.IndexOf('\r') >= 0)
            {
                throw new ArgumentException(
                    "A tag is a line of text, with no line break in it and not empty: '" + value + "' is not one.",
                    parameter
                );
            }
        }

        /// <summary>Sets the field length of an attribute (group 73).</summary>
        private protected void SetFieldLength(int value)
        {
            if (value == TextInt(73, 0))
            {
                return;
            }

            if (value < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "A field length is nought or more.");
            }

            SetText(WholeGroup(73, value, TextInt(73, 0)));
        }

        /// <summary>
        /// Whether the position of an attribute is locked in its block: the group 280 after its tag, as ezdxf writes it from
        /// R2007 and AutoCAD from R2010, where AutoCAD's 280 before the tag is the version of the attribute; in a file older
        /// than R2007 the second number (1070) of its extended data of <c>AcDbAttr</c>.
        /// </summary>
        private protected bool Locked
        {
            get
            {
                IReadOnlyList<DxfTypedValue> own = GetOwnGroups(0);
                bool tagged = false;
                int segment = -1;

                foreach (DxfTypedValue group in own)
                {
                    if (group.TypeCode == 101)
                    {
                        break;
                    }

                    if (group.TypeCode == 100)
                    {
                        segment++;
                    }
                    else if (segment > 0 && group.TypeCode == 2)
                    {
                        tagged = true;
                    }
                    else if (tagged && group.TypeCode == 280)
                    {
                        return int.TryParse(
                                group.Value.Trim(),
                                NumberStyles.Integer,
                                CultureInfo.InvariantCulture,
                                out int locked
                            )
                            && locked != 0;
                    }
                }

                // Written without its lock by a file older than R2007, which keeps it in its extended data.
                return !Item.File.Supports(1021)
                    && int.TryParse(
                        GetXDataForApplication(DxfVersionConverter.AttributeXDataApp)
                            ?.Where(g => g.TypeCode == 1070)
                            .Skip(1)
                            .Select(g => g.Value.Trim())
                            .FirstOrDefault(),
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out int kept
                    )
                    && kept != 0;
            }
        }

        /// <summary>Sets whether the position of an attribute is locked in its block, refused before R2007, which has no such group.</summary>
        private protected void SetLocked(bool value)
        {
            if (value == Locked)
            {
                return;
            }

            if (!Item.File.Supports(1021))
            {
                throw new InvalidOperationException(
                    "A DXF older than R2007 (AC1021) has no lock of an attribute's position."
                );
            }

            Rewrite(new KeyValuePair<int, string>[0], value ? "1" : "0");
        }

        /// <summary>Whether the attribute is made of an MTEXT: its record holds an embedded object (group 101).</summary>
        private protected bool Embedded
        {
            get
            {
                foreach (DxfTypedValue group in GetOwnGroups(0))
                {
                    if (group.TypeCode == 101)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        /// <summary>The point of a code of the text's part, a coordinate the record leaves out nought; null where it has none of the three.</summary>
        private protected GeoPoint3? TextPoint(int code)
        {
            bool x = TryNumber(code, out double px);
            bool y = TryNumber(code + 10, out double py);
            bool z = TryNumber(code + 20, out double pz);
            return x || y || z ? new GeoPoint3(px, py, pz) : (GeoPoint3?)null;
        }

        /// <summary>The elevation of the text's point (group 30), as <see cref="TextPoint"/> reads it: nought where the record gives none.</summary>
        private double Elevation()
        {
            TryNumber(30, out double z);
            return z;
        }

        /// <summary>The groups that set a point of the text's part: the coordinates that differ, to the bit, and those it leaves out with them.</summary>
        private protected KeyValuePair<int, string>[] TextPointGroups(int code, GeoPoint3 value)
        {
            CheckPoint(value);
            GeoPoint3 now = TextPoint(code) ?? Origin;
            return Changes(code, new[] { value.X, value.Y, value.Z }, new[] { now.X, now.Y, now.Z });
        }

        /// <summary>
        /// The groups that set the second point of the text's part, in the system of its plane: as <see cref="TextPointGroups"/>
        /// gives them where the record has the point, all three where it has none, the origin among them, as AutoCAD writes the
        /// 11 of every text not aligned left on its baseline (11 0 21 0 31 0 for one centred on the origin, check D30).
        /// </summary>
        private protected KeyValuePair<int, string>[] AlignmentGroups(GeoPoint3 value)
        {
            if (TextPoint(11).HasValue)
            {
                return TextPointGroups(11, value);
            }

            CheckPoint(value);
            return Join(
                Pair(11, Numbers.Exact(value.X + 0.0)),
                Pair(21, Numbers.Exact(value.Y + 0.0)),
                Pair(31, Numbers.Exact(value.Z + 0.0))
            );
        }

        /// <summary>
        /// The second point a text given the modes is written with where its record has none: the origin, which AutoCAD reads
        /// for it, where the modes are not both nought; none for a text aligned left on its baseline, of which AutoCAD writes
        /// none, or one that has the point.
        /// </summary>
        private KeyValuePair<int, string>[] Aligned(int horizontal, int vertical) =>
            (horizontal != 0 || vertical != 0) && !TextPoint(11).HasValue
                ? AlignmentGroups(Origin)
                : new KeyValuePair<int, string>[0];

        /// <summary>
        /// The groups that set the normal of the text's part: none where it is the normal read, to the bit, a nought below
        /// nought taken as nought; the groups taken out where it is the drawing's own, (0, 0, 1), as AutoCAD 2021 leaves them
        /// out; else each group that differs from the number the record holds, as one not of unit length, (1, 2, 3), is read
        /// made so.
        /// </summary>
        private protected KeyValuePair<int, string>[] TextNormalGroups(GeoVector3 unit)
        {
            unit = new GeoVector3(unit.X + 0.0, unit.Y + 0.0, unit.Z + 0.0);
            GeoVector3 now = TextNormal();

            if (Same(unit.X, now.X) && Same(unit.Y, now.Y) && Same(unit.Z, now.Z))
            {
                return new KeyValuePair<int, string>[0];
            }

            if (unit.X == 0.0 && unit.Y == 0.0 && unit.Z == 1.0)
            {
                return Join(Pair(210, null), Pair(220, null), Pair(230, null));
            }

            TryNumber(210, out double x);
            TryNumber(220, out double y);
            TryNumber(230, out double z);
            return Changes(210, new[] { unit.X, unit.Y, unit.Z }, new[] { x, y, z });
        }

        /// <summary>The group that sets a number, none where it is the one read, to the bit.</summary>
        private protected static KeyValuePair<int, string>[] NumberGroup(int code, double value, double now) =>
            Same(value, now) ? new KeyValuePair<int, string>[0] : Pair(code, Numbers.Exact(value + 0.0));

        /// <summary>The group that sets a whole number, none where it is the one read.</summary>
        private protected static KeyValuePair<int, string>[] WholeGroup(int code, int value, int now) =>
            value == now ? new KeyValuePair<int, string>[0] : Pair(code, value.ToString(CultureInfo.InvariantCulture));

        /// <summary>One group to be set.</summary>
        private protected static KeyValuePair<int, string>[] Pair(int code, string value) =>
            new[] { new KeyValuePair<int, string>(code, value) };

        /// <summary>
        /// The groups a transformation gives the text, as ezdxf's <c>Text.transform()</c> gives them: through the system of its
        /// plane, the second point carried where the record has one or the text is not aligned left on its baseline, the origin
        /// then, as AutoCAD reads it.
        /// </summary>
        private protected KeyValuePair<int, string>[] TransformGroups(GeoTransform3 transform)
        {
            GeoVector3 normal = Normal;
            var ocs = new DxfOcsTransform(normal, transform);

            if (!ocs.NewExtrusion.IsValid)
            {
                throw new ArgumentException(
                    "The transformation flattens the plane of the " + Item.Type + ".",
                    nameof(transform)
                );
            }

            GeoPoint3 insert = ocs.TransformVertex(TextPoint(10) ?? Origin);

            // A text not aligned left on its baseline is held by the origin where its record gives no second point, as AutoCAD
            // reads it, and carries it (check D30).
            GeoPoint3? aligned = TextPoint(11) ?? (OwnDefaultAlignment ? (GeoPoint3?)null : Origin);
            double oldRotation = TextDegrees();
            double newRotation = ocs.TransformDegrees(oldRotation);

            // Turned in its own plane, its angle is written from nought to a whole turn, as AutoCAD 2021's ROTATE writes it; one
            // turned out of its plane keeps the angle ezdxf gives it.
            if (DxfOcsTransform.Cross(normal, ocs.NewExtrusion).Length <= 1E-12)
            {
                newRotation = DxfOcsTransform.WholeTurn(newRotation);
            }
            double xScale = ocs.TransformLength(FromDegrees(oldRotation));
            double yScale = ocs.TransformLength(FromDegrees(oldRotation + 90.0));
            double oblique = TextDouble(51, 0.0);

            if (!ocs.ScaleUniform)
            {
                GeoVector3 leaning = ocs.TransformDirection(FromDegrees(oldRotation + 90.0 - oblique));
                oblique = newRotation + 90.0 - Math.Atan2(leaning.Y, leaning.X) * (180.0 / Math.PI);

                if (oblique > 180.0 || oblique <= -180.0)
                {
                    oblique = ((oblique + 180.0) % 360.0 + 360.0) % 360.0 - 180.0;

                    if (oblique <= -180.0)
                    {
                        oblique += 360.0;
                    }
                }

                yScale *= Math.Cos(oblique * (Math.PI / 180.0));

                // A text that leans keeps the shape the scale makes of it, as AutoCAD 2021 worked it (plugin GhAs1): its height is
                // the slanted upright's across the new baseline, the area its two axes span over the length of the baseline. The
                // product above is that for a text that does not lean, and is left as it is.
                if (TextDouble(51, 0.0) != 0.0)
                {
                    GeoVector3 along = ocs.TransformDirection(FromDegrees(oldRotation));
                    GeoVector3 up = ocs.TransformDirection(FromDegrees(oldRotation + 90.0));
                    yScale = Math.Abs(along.X * up.Y - along.Y * up.X) / xScale;
                }
            }

            // Scaled alike along its two axes, as by a turn or a mirror, its width is left as it is, as AutoCAD 2021 leaves it,
            // rather than written 0.9999999999999999 of it, and its height too where it is not scaled.
            if (ocs.ScaleUniform && Math.Abs(yScale - 1.0) <= 1E-12)
            {
                yScale = 1.0;
            }

            double width = ocs.ScaleUniform ? TextDouble(41, 1.0) : TextDouble(41, 1.0) * (xScale / yScale);
            double height = TextDouble(40, 2.5) * yScale;
            double thickness = Thickness;

            if (!Guard.IsFinite(width) || !Guard.IsFinite(height) || !(height > 0.0) || !(width > 0.0))
            {
                throw new ArgumentException("The transformation flattens the " + Item.Type + ".", nameof(transform));
            }

            return Join(
                TextPointGroups(10, insert),
                aligned.HasValue
                    ? AlignmentGroups(ocs.TransformVertex(aligned.Value))
                    : new KeyValuePair<int, string>[0],
                NumberGroup(40, height, TextDouble(40, 2.5)),
                newRotation == 0.0 && TextValue(50) != null
                    ? Pair(50, null)
                    : NumberGroup(50, newRotation, oldRotation),
                NumberGroup(41, width, TextDouble(41, 1.0)),
                NumberGroup(51, oblique, TextDouble(51, 0.0)),
                thickness != 0.0
                    ? NumberGroup(39, ocs.TransformThickness(thickness), thickness)
                    : new KeyValuePair<int, string>[0],
                TextNormalGroups(ocs.NewExtrusion)
            );
        }

        /// <summary>
        /// Moves the text out of an INSERT whose three axes are not scaled alike, or that is mirrored, as AutoCAD 2021's EXPLODE
        /// does, which is not as <see cref="DxfEntity.TransformBy(GeoTransform3)"/> moves it.
        /// </summary>
        internal void ExplodeBy(GeoTransform3 transform)
        {
            _exploding = true;

            try
            {
                TransformBy(transform);
            }
            finally
            {
                _exploding = false;
            }
        }

        /// <summary>
        /// Gives the second point of an annotative block's attribute, held by its first point alone, the elevation of
        /// that one, as AutoCAD 2021 writes it: (0, 0, 25) for words at Z 25.
        /// </summary>
        internal void HoldElevation()
        {
            if (TextInt(72, 0) != 0 || TextInt(VerticalCode, 0) != 0)
            {
                return;
            }

            var second = new GeoPoint3(0.0, 0.0, (TextPoint(10) ?? Origin).Z);

            // One already so, as at elevation nought, is not written again.
            if (!(TextPoint(11) is GeoPoint3 held) || !held.Equals(second))
            {
                SetText(AlignmentGroups(second));
            }
        }

        /// <summary>
        /// Shifts a text a mirrored INSERT scaled alike has turned over, as AutoCAD 2021's EXPLODE leaves it: the second point
        /// of one centred, right or not on its baseline is worked out from its first by the words before the scale. Words 28.72
        /// wide, justified right, out of an INSERT scaled (-2, 2, 2) end 28.72 short of where their mirror image ends. A text
        /// held by its middle or by one point on its left is not shifted. One aligned or fitted keeps its first point, and its
        /// second stands as far from it as before the scale, its height or width factor worked out from the two: aligned on
        /// points 41.23 apart out of the same INSERT, its points are 41.23 apart still.
        /// </summary>
        private void ExplodedByUnscaledWords(GeoTransform3 transform)
        {
            double scale = transform.Transform(new GeoVector3(1.0, 0.0, 0.0)).Length;
            int horizontal = TextInt(72, 0);

            bool ends = (horizontal == 3 || horizontal == 5) && TextInt(VerticalCode, 0) == 0;

            if (
                Math.Abs(scale - 1.0) <= 1E-9
                || (horizontal > 2 && !ends)
                || (horizontal == 0 && TextInt(VerticalCode, 0) == 0)
                || !(TextPoint(10) is GeoPoint3 first)
                || !(TextPoint(11) is GeoPoint3 second)
            )
            {
                return;
            }

            if (ends)
            {
                // With no fonts to work the height or width factor out anew, the two points stay as the mirror carries them.
                if (IsPlaceable)
                {
                    double along = first.X + ((second.X - first.X) / scale);
                    double up = first.Y + ((second.Y - first.Y) / scale);
                    SetText(AlignmentGroups(new GeoPoint3(along, up, second.Z)));
                    Realign(true);
                }

                return;
            }

            double back = 1.0 - 1.0 / scale;
            double x = (first.X - second.X) * back;
            double y = (first.Y - second.Y) * back;
            SetText(TextPointGroups(10, new GeoPoint3(first.X + x, first.Y + y, first.Z)));
            SetText(AlignmentGroups(new GeoPoint3(second.X + x, second.Y + y, second.Z)));
        }

        /// <summary>
        /// The groups EXPLODE gives a text of an INSERT not scaled alike, as AutoCAD 2021 wrote them. Its height is that of its
        /// leaning upright across the new baseline: a text 10 high leaning 15 degrees, scaled (2, 1, 1), is 9.659258 high, 2.070552
        /// wide and leans 0.491952 rad, and one scaled (2, 2, 1), which does not stretch the letters, 19.318517 high and 1.035276
        /// wide, the cosine of its lean taken off its height. The second point of a justified text is carried, and the first worked
        /// out from it by the new width and height. A mirrored one keeps its normal, is written upside down instead (flag 4 of
        /// group 71 turned), and keeps the lean it had; none is turned over to be read.
        /// </summary>
        private KeyValuePair<int, string>[] ExplodedGroups(GeoTransform3 transform)
        {
            GeoVector3 normal = Normal;
            var old = new DxfOcsTransform.Axes(normal);
            double oldRotation = TextDegrees();
            double oldOblique = TextDouble(51, 0.0);
            GeoVector3 Image(double degrees) => transform.Transform(old.ToWorld(FromDegrees(degrees)));

            // The baseline and the leaning upright, each of unit length before the transformation.
            GeoVector3 along = Image(oldRotation);
            GeoVector3 slant = Image(oldRotation + 90.0 - oldOblique);
            double xScale = along.Length;
            GeoVector3 across =
                xScale > 0.0 ? slant.Subtract(along.Multiply(slant.DotProduct(along) / (xScale * xScale))) : slant;
            double yScale = across.Length;
            double height = TextDouble(40, 2.5) * yScale;
            double width = TextDouble(41, 1.0) * (xScale / yScale);

            if (!Guard.IsFinite(width) || !Guard.IsFinite(height) || !(height > 0.0) || !(width > 0.0))
            {
                throw new ArgumentException("The transformation flattens the " + Item.Type + ".", nameof(transform));
            }

            GeoVector3 image = DxfOcsTransform.Normalized(DxfOcsTransform.Cross(along, across));
            bool mirrored = image.DotProduct(transform.Transform(normal)) < 0.0;

            if (mirrored)
            {
                image = image.Multiply(-1.0);
            }

            var ocs = new DxfOcsTransform(normal, image, transform);
            var axes = new DxfOcsTransform.Axes(image);
            GeoVector3 baseline = axes.FromWorld(along.Divide(xScale));
            GeoVector3 upright = axes.FromWorld(across.Divide(yScale));
            double rotation = DxfOcsTransform.WholeTurn(Math.Atan2(baseline.Y, baseline.X) * (180.0 / Math.PI));
            double oblique = Math.Atan2(slant.DotProduct(along) / xScale, yScale) * (180.0 / Math.PI);

            // AutoCAD takes no lean past 85 degrees: a text leaning 80 stretched to 88 keeps its 80.
            if (mirrored || Math.Abs(oblique) > 85.0)
            {
                oblique = oldOblique;
            }

            GeoPoint3 first = TextPoint(10) ?? Origin;
            GeoPoint3? second = TextPoint(11) ?? (OwnDefaultAlignment ? (GeoPoint3?)null : Origin);
            GeoPoint3 insert = ocs.TransformVertex(first);
            GeoPoint3? aligned = second.HasValue ? ocs.TransformVertex(second.Value) : (GeoPoint3?)null;
            int horizontal = TextInt(72, 0);

            // A text held by one point has its first where that point, its width and its height put it; one aligned or fitted
            // between two has both carried.
            if (!OwnDefaultAlignment && horizontal != 3 && horizontal != 5)
            {
                double cos = Math.Cos(oldRotation * (Math.PI / 180.0));
                double sin = Math.Sin(oldRotation * (Math.PI / 180.0));
                double dx = first.X - second.Value.X;
                double dy = first.Y - second.Value.Y;
                double u = ((dx * cos) + (dy * sin)) * xScale;
                double v = ((dy * cos) - (dx * sin)) * yScale;
                insert = new GeoPoint3(
                    aligned.Value.X + (u * baseline.X) + (v * upright.X),
                    aligned.Value.Y + (u * baseline.Y) + (v * upright.Y),
                    insert.Z
                );
            }

            double thickness = Thickness;
            int flags = TextInt(71, 0);

            return Join(
                TextPointGroups(10, insert),
                aligned.HasValue ? AlignmentGroups(aligned.Value) : new KeyValuePair<int, string>[0],
                NumberGroup(40, height, TextDouble(40, 2.5)),
                rotation == 0.0 && TextValue(50) != null ? Pair(50, null) : NumberGroup(50, rotation, oldRotation),
                NumberGroup(41, width, TextDouble(41, 1.0)),
                NumberGroup(51, oblique, oldOblique),
                mirrored ? WholeGroup(71, flags ^ 4, flags) : new KeyValuePair<int, string>[0],
                thickness != 0.0
                    ? NumberGroup(39, ocs.TransformThickness(thickness), thickness)
                    : new KeyValuePair<int, string>[0],
                TextNormalGroups(image)
            );
        }

        /// <summary>The contexts of an annotative text, attribute or definition, as AutoCAD 2021 reads it; null for one of none.</summary>
        private protected ShownContexts TextContexts() => TextContexts(out _);

        /// <summary>
        /// The contexts of an annotative text, attribute or definition, as <see cref="TextContexts()"/> gives them, and the groups
        /// of the one it is shown at, read once until the records of its file next change; null and null for one of none.
        /// </summary>
        private ShownContexts TextContexts(out ContextGroups shown)
        {
            DxfItem item = Item;
            int edits = item.File.EditCount;
            Tuple<DxfItem, int, ShownContexts, ContextGroups> kept = Volatile.Read(ref _contexts);

            if (kept != null && ReferenceEquals(kept.Item1, item) && kept.Item2 == edits)
            {
                shown = kept.Item4;
                return kept.Item3;
            }

            ShownContexts contexts = ContextsOfType(TextContextType, AttributeContextType);
            shown = contexts == null ? null : ContextText.Read(contexts.Shown);
            Volatile.Write(ref _contexts, Tuple.Create(item, edits, contexts, shown));
            return contexts;
        }

        /// <summary>
        /// Moves the record alone by a transformation, its contexts left as they are, for a record just filled from a definition,
        /// whose contexts <see cref="FillShown"/> then writes.
        /// </summary>
        private protected void TransformRecordOnly(GeoTransform3 transform)
        {
            _contextsStay = true;

            try
            {
                TransformBy(transform);
            }
            finally
            {
                _contextsStay = false;
            }
        }

        /// <summary>The point, second point and angle of the record (10, 11, 50) as it stands, for <see cref="FillShown"/> to give back.</summary>
        private protected string[] RecordPlacing()
        {
            var placing = new string[7];
            int[] codes = { 10, 20, 30, 11, 21, 31, 50 };

            for (int i = 0; i < codes.Length; i++)
            {
                placing[i] = TextValue(codes[i]);
            }

            return placing;
        }

        /// <summary>
        /// Writes the placing just filled into the record, from a definition, into the context the text is shown at, as AutoCAD
        /// 2021's <c>SetAttributeFromBlock</c> wrote it (check D35): its point, its angle and, for a text not aligned left on
        /// its baseline, its second point; every other context left as it was. Where the context shown is not the default, the
        /// record, which holds the default's, is given back the point, second point and angle it had, and the height at the
        /// default's scale: the definition 3 high filled where 1:2 is the default writes 40 6.
        /// </summary>
        private protected void FillShown(ShownContexts contexts, string[] before)
        {
            GeoPoint3 point = TextPoint(10) ?? Origin;
            GeoPoint3 aligned = TextPoint(11) ?? Origin;
            ContextGroups shown = ContextText.Read(contexts.Shown);
            shown.Write(ContextText.X, point.X, ContextText.Y, point.Y);

            if (!IsDefaultAlignment)
            {
                shown.Write(ContextText.AlignedX, aligned.X, ContextText.AlignedY, aligned.Y);
            }

            shown.Write(ContextText.Degrees, TextDouble(50, 0.0));

            if (contexts.ShownIsDefault)
            {
                return;
            }

            int[] codes = { 10, 20, 30, 11, 21, 31, 50 };
            var groups = new List<KeyValuePair<int, string>>();

            for (int i = 0; i < codes.Length; i++)
            {
                string now = TextValue(codes[i]);

                // A group the record lacked stays as the definition gave it, the second point of a justified one among them.
                if (before[i] != null && !string.Equals(before[i], now, StringComparison.Ordinal))
                {
                    groups.Add(new KeyValuePair<int, string>(codes[i], before[i]));
                }
                else if (before[i] == null && codes[i] == 50 && now != null)
                {
                    groups.Add(new KeyValuePair<int, string>(50, null));
                }
            }

            groups.AddRange(NumberGroup(40, TextDouble(40, 2.5) / contexts.HeightFactor, TextDouble(40, 2.5)));
            SetText(groups.ToArray());
        }

        /// <summary>
        /// What gives the record the point, the second point, the angle and the height of the context given, whose height is
        /// the record's multiplied by the factor: the context is read now, the record written when the action is called, once
        /// the text is out of annotation.
        /// </summary>
        internal Action KeptOfContext(DxfItem context, double factor)
        {
            ContextGroups held = ContextText.Read(context);
            double[] numbers = held.Copy();

            return () =>
            {
                var groups = new List<KeyValuePair<int, string>>();

                if (held.Has(ContextText.X) && held.Has(ContextText.Y))
                {
                    double elevation = (TextPoint(10) ?? Origin).Z;
                    groups.AddRange(
                        TextPointGroups(10, new GeoPoint3(numbers[ContextText.X], numbers[ContextText.Y], elevation))
                    );
                }

                if (!IsDefaultAlignment && held.Has(ContextText.AlignedX) && held.Has(ContextText.AlignedY))
                {
                    double elevation = (TextPoint(11) ?? Origin).Z;
                    var second = new GeoPoint3(numbers[ContextText.AlignedX], numbers[ContextText.AlignedY], elevation);
                    groups.AddRange(TextPointGroups(11, second));
                }

                if (held.Has(ContextText.Degrees))
                {
                    groups.AddRange(NumberGroup(50, numbers[ContextText.Degrees], TextDouble(50, 0.0)));
                }

                double height = TextDouble(40, 2.5);
                groups.AddRange(NumberGroup(40, height * factor, height));
                SetText(groups.ToArray());
            };
        }

        /// <summary>
        /// The contexts as a transformation carries them, each with its new numbers, as <see cref="ContextText"/> numbers them,
        /// worked out from the record as it is: its point and second point at the elevation of the record, through the system
        /// of its plane, the second point only for a text not aligned left on its baseline, whose context AutoCAD 2021 leaves at
        /// (0, 0); its angle turned. A mirror, where the contexts are to be turned over (<paramref name="turning"/>), turns each
        /// over before it, as <see cref="TurnedContexts"/> works it out: "ABC" of 1:1 and of 1:2, 3 and 6 high, at (20, 40),
        /// across x = 40 stand at 51.555 and 43.109, their ink 8.445 and 16.89 wide. Null for a text of no context.
        /// </summary>
        private List<KeyValuePair<ContextGroups, double[]>> ContextsMoved(GeoTransform3 given, bool turning)
        {
            ShownContexts contexts = TextContexts();

            if (contexts == null)
            {
                return null;
            }

            List<KeyValuePair<GeoTransform3, GeoPoint3?>> turns =
                turning && given.GetDeterminant() < 0.0 ? TurnedContexts(given) : null;
            double elevation = (TextPoint(10) ?? Origin).Z;
            bool aligned = !IsDefaultAlignment;
            var moved = new List<KeyValuePair<ContextGroups, double[]>>(contexts.All.Count);

            for (int i = 0; i < contexts.All.Count; i++)
            {
                DxfItem item = contexts.All[i];
                GeoTransform3 transform = turns == null || turns[i].Key == null ? given : given.Multiply(turns[i].Key);
                var ocs = new DxfOcsTransform(Normal, transform);
                ContextGroups context = ContextText.Read(item);
                double[] numbers = context.Copy();

                if (context.Has(ContextText.X) && context.Has(ContextText.Y))
                {
                    GeoPoint3 point = ocs.TransformVertex(
                        new GeoPoint3(numbers[ContextText.X], numbers[ContextText.Y], elevation)
                    );

                    // A text held by its middle, turned across its upright, keeps the first point the mirror alone gives it.
                    if (turns != null && turns[i].Value.HasValue)
                    {
                        point = WorldToOcs(ocs.NewExtrusion, turns[i].Value.Value);
                    }

                    numbers[ContextText.X] = point.X;
                    numbers[ContextText.Y] = point.Y;
                }

                if (aligned && context.Has(ContextText.AlignedX) && context.Has(ContextText.AlignedY))
                {
                    GeoPoint3 point = ocs.TransformVertex(
                        new GeoPoint3(numbers[ContextText.AlignedX], numbers[ContextText.AlignedY], elevation)
                    );
                    numbers[ContextText.AlignedX] = point.X;
                    numbers[ContextText.AlignedY] = point.Y;
                }

                if (context.Has(ContextText.Degrees))
                {
                    numbers[ContextText.Degrees] = ocs.TransformDegrees(numbers[ContextText.Degrees]);
                }

                moved.Add(new KeyValuePair<ContextGroups, double[]>(context, numbers));
            }

            return moved;
        }

        /// <summary>Writes the numbers <see cref="ContextsMoved"/> worked out into their contexts; nothing for none.</summary>
        private static void WriteContexts(List<KeyValuePair<ContextGroups, double[]>> contexts)
        {
            if (contexts == null)
            {
                return;
            }

            foreach (KeyValuePair<ContextGroups, double[]> context in contexts)
            {
                context.Key.Write(context.Value);
            }
        }

        /// <summary>
        /// The slots of the groups of a context of a text that the library reads and writes, as AutoCAD 2021 writes them after
        /// the marker AcDbAnnotScaleObjectContextData and its scale (340): the angle in degrees (50), the point (10, 20), the
        /// second point (11, 21) and the horizontal mode (70), the first of each before the 290 that says whether an attribute's
        /// MTEXT follows.
        /// </summary>
        private static class ContextText
        {
            internal const int Degrees = 0;
            internal const int X = 1;
            internal const int Y = 2;
            internal const int AlignedX = 3;
            internal const int AlignedY = 4;
            internal const int Horizontal = 5;

            private static readonly int[] Codes = { 50, 10, 20, 11, 21, 70 };

            /// <summary>The groups of a context as its record holds them now.</summary>
            internal static ContextGroups Read(DxfItem item) => ContextGroups.Read(item, Codes);
        }

        private static GeoVector3 FromDegrees(double degrees)
        {
            double radians = degrees * (Math.PI / 180.0);
            return new GeoVector3(Math.Cos(radians), Math.Sin(radians), 0.0);
        }

        private static void CheckPoint(GeoPoint3 value)
        {
            if (!value.IsValid)
            {
                throw new ArgumentException(
                    "A point has to be of finite numbers: " + value + " is not.",
                    nameof(value)
                );
            }
        }

        private static bool SamePoint(GeoPoint3 a, GeoPoint3 b) => Same(a.X, b.X) && Same(a.Y, b.Y) && Same(a.Z, b.Z);

        /// <summary>Puts a group in a part: in the place of the first of its code, or where the order puts it; taken out where its value is null.</summary>
        private void Put(List<DxfTypedValue> part, KeyValuePair<int, string> group, bool attribute)
        {
            int at = part.FindIndex(g => g.TypeCode == group.Key);

            if (at >= 0)
            {
                if (group.Value == null)
                {
                    part.RemoveAt(at);
                }
                else
                {
                    part[at] = DxfTypedValue.Read(group.Key, group.Value);
                }

                return;
            }

            if (group.Value == null)
            {
                return;
            }

            IReadOnlyList<int> order = GroupOrder;
            int second = -1;

            for (int k = 1; k < order.Count && second < 0; k++)
            {
                second = order[k] == 100 ? k : -1;
            }

            int rank = -1;

            for (
                int k = attribute ? second + 1 : 1;
                k < (attribute || second < 0 ? order.Count : second) && rank < 0;
                k++
            )
            {
                rank = order[k] == group.Key ? k : -1;
            }

            int put = attribute && part.Count > 0 && part[0].TypeCode == 100 ? 1 : 0;

            for (int i = 0; i < part.Count; i++)
            {
                int their = -1;

                for (
                    int k = attribute ? second + 1 : 1;
                    k < (attribute || second < 0 ? order.Count : second) && their < 0;
                    k++
                )
                {
                    their = order[k] == part[i].TypeCode ? k : -1;
                }

                if (their >= 0 && their < rank)
                {
                    put = i + 1;
                }
            }

            part.Insert(put, DxfTypedValue.Read(group.Key, group.Value));
        }

        /// <summary>Whether a group to be set of an ATTRIB or ATTDEF would land in the wrong part: its code missing from its own part and found in the other.</summary>
        private bool Misplaced(KeyValuePair<int, string>[] groups)
        {
            IReadOnlyList<DxfTypedValue> own = GetOwnGroups(0);
            var text = new HashSet<int>();
            var rest = new HashSet<int>();
            var tail = new HashSet<int>();
            int segment = -1;
            bool embedded = false;

            foreach (DxfTypedValue group in own)
            {
                embedded |= group.TypeCode == 101;

                if (embedded)
                {
                    tail.Add(group.TypeCode);
                }
                else if (group.TypeCode == 100)
                {
                    segment++;
                }
                else if (segment > 0)
                {
                    rest.Add(group.TypeCode);
                }
                else if (segment == 0)
                {
                    text.Add(group.TypeCode);
                }
            }

            if (segment < 0)
            {
                return false;
            }

            foreach (KeyValuePair<int, string> group in groups)
            {
                bool attribute = AttributeCodes.Contains(group.Key);
                bool home = attribute ? rest.Contains(group.Key) : text.Contains(group.Key);
                bool away =
                    (attribute ? text.Contains(group.Key) : rest.Contains(group.Key)) || tail.Contains(group.Key);

                if (!home && away)
                {
                    return true;
                }
            }

            return false;
        }

        private GeoVector3 TextNormal()
        {
            bool any = TryNumber(210, out double x) | TryNumber(220, out double y) | TryNumber(230, out double z);
            return NormalOf(any, x, y, z);
        }

        /// <summary>The normal of a text from the numbers of its groups 210, 220 and 230 (nought where it has none), (0, 0, 1) where it has none of them or they have no length.</summary>
        private static GeoVector3 NormalOf(bool any, double x, double y, double z)
        {
            double length = Math.Sqrt(x * x + y * y + z * z);

            if (!any || !(length > 0.0) || double.IsInfinity(length))
            {
                return new GeoVector3(0.0, 0.0, 1.0);
            }

            return Math.Abs(length - 1.0) <= 1E-12
                ? new GeoVector3(x, y, z)
                : new GeoVector3(x / length, y / length, z / length);
        }

        private bool TryNumber(int code, out double value)
        {
            if (Numbers.TryRead(TextValue(code), out value) && Guard.IsFinite(value))
            {
                return true;
            }

            value = 0.0;
            return false;
        }

        /// <summary>The groups of a code and those 10 and 20 above it whose numbers differ, to the bit, and those the part leaves out with them.</summary>
        private KeyValuePair<int, string>[] Changes(int code, double[] values, double[] now)
        {
            bool differs = false;

            for (int i = 0; i < values.Length; i++)
            {
                differs |= !Same(values[i], now[i]);
            }

            if (!differs)
            {
                return new KeyValuePair<int, string>[0];
            }

            var changes = new List<KeyValuePair<int, string>>();

            for (int i = 0; i < values.Length; i++)
            {
                int at = code + 10 * i;

                if (!Same(values[i], now[i]) || TextValue(at) == null)
                {
                    changes.Add(new KeyValuePair<int, string>(at, Numbers.Exact(values[i] + 0.0)));
                }
            }

            return changes.ToArray();
        }
    }
}
